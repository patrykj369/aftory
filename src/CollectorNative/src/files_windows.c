/* SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0 */
/*
 * What the release consists of, and what of it this process runs, on Windows (docs/88 §8). A program that runs cannot be
 * overwritten or deleted there, but it can be renamed, and so can the directory around it. After that Windows still gives
 * the old name, where another file may be by now. So a name is only where to look: a file counts as the one that runs
 * when the kernel says that this very file is mapped. No file stays open, for that would keep an update from renaming its
 * directory.
 *
 * Paths are those of the kernel, \Device\HarddiskVolume3\..., the same for every letter, link and short name.
 */
#include "internal.h"

#include <psapi.h>
#include <stdlib.h>
#include <string.h>
#include <winternl.h>

/** Files written later than this after the start may not be what the process loaded. */
#define SLACK_MS 1000
#define MAX_FILES 200000
/** The longest path of Windows. */
#define MAX_LONG_PATH 32768
#define SHARE_ALL (FILE_SHARE_READ | FILE_SHARE_WRITE | FILE_SHARE_DELETE)
static const wchar_t KERNEL[] = L"\\\\?\\GLOBALROOT";
static const char OUT_OF_MEMORY[] = "out of memory";
static const char STOPPED[] = "stopped";
static const char NO_DIRECTORY[] = "applicationDirectory cannot be read";

/* --- Paths ---------------------------------------------------------------------------------------------------------- */

static wchar_t *joined(const wchar_t *a, const wchar_t *b, const wchar_t *c) {
    size_t x = wcslen(a), y = wcslen(b), z = wcslen(c);
    wchar_t *out = malloc((x + y + z + 1) * sizeof *out);
    if (!out) return NULL;
    memcpy(out, a, x * sizeof *out);
    memcpy(out + x, b, y * sizeof *out);
    memcpy(out + x + y, c, (z + 1) * sizeof *out);
    return out;
}

/** 0 for the same path: Windows does not tell upper from lower case, in any language. */
static int compare_paths(const wchar_t *a, const wchar_t *b) { return CompareStringOrdinal(a, -1, b, -1, TRUE) - CSTR_EQUAL; }

static bool under(const wchar_t *path, const wchar_t *root) {
    size_t length = root ? wcslen(root) : 0;
    if (length == 0 || wcslen(path) <= length) return false;
    return CompareStringOrdinal(path, (int)length, root, (int)length, TRUE) == CSTR_EQUAL && (path[length] == L'\\' || root[length - 1] == L'\\');
}

static const wchar_t *last_part(const wchar_t *path) {
    const wchar_t *slash = wcsrchr(path, L'\\');
    return slash ? slash + 1 : path;
}

/** A path of the kernel, opened for reading. INVALID_HANDLE_VALUE when that is not possible. */
static HANDLE open_path(const wchar_t *path) {
    wchar_t *full = joined(KERNEL, path, L"");
    HANDLE h = full ? CreateFileW(full, GENERIC_READ, SHARE_ALL, NULL, OPEN_EXISTING, FILE_FLAG_BACKUP_SEMANTICS, NULL) : INVALID_HANDLE_VALUE;
    free(full);
    return h;
}

/** Where an open file or directory is now, whatever name it was opened by. */
static wchar_t *path_of(HANDLE h) {
    DWORD size = GetFinalPathNameByHandleW(h, NULL, 0, VOLUME_NAME_NT);
    wchar_t *path = size > 0 ? malloc((size + 1) * sizeof *path) : NULL;
    if (!path) return NULL;
    DWORD length = GetFinalPathNameByHandleW(h, path, size + 1, VOLUME_NAME_NT);
    if (length > 0 && length <= size) return path;
    free(path);
    return NULL;
}

/** An ordinary path, C:\shop\shop.exe, as Windows takes it when it is longer than 260 characters. */
static wchar_t *long_form(const wchar_t *path) {
    if (wcsncmp(path, L"\\\\?\\", 4) == 0 || wcsncmp(path, L"\\\\.\\", 4) == 0) return joined(path, L"", L"");
    if (wcsncmp(path, L"\\\\", 2) == 0) return joined(L"\\\\?\\UNC\\", path + 2, L"");
    return joined(L"\\\\?\\", path, L"");
}

/** The path of the kernel for an ordinary one. When nothing is there any more, its directory tells. NULL when neither is there. */
static wchar_t *kernel_path(const wchar_t *ordinary) {
    wchar_t *full = long_form(ordinary), *out = NULL;
    if (!full) return NULL;
    HANDLE h = CreateFileW(full, FILE_READ_ATTRIBUTES, SHARE_ALL, NULL, OPEN_EXISTING, FILE_FLAG_BACKUP_SEMANTICS, NULL);
    if (h != INVALID_HANDLE_VALUE) {
        out = path_of(h);
        CloseHandle(h);
    } else {
        wchar_t *slash = wcsrchr(full, L'\\');
        if (slash) {
            *slash = L'\0';
            h = CreateFileW(full, FILE_READ_ATTRIBUTES, SHARE_ALL, NULL, OPEN_EXISTING, FILE_FLAG_BACKUP_SEMANTICS, NULL);
            wchar_t *directory = h != INVALID_HANDLE_VALUE ? path_of(h) : NULL;
            if (h != INVALID_HANDLE_VALUE) CloseHandle(h);
            if (directory) out = joined(directory, L"\\", slash + 1);
            free(directory);
        }
    }
    free(full);
    return out;
}

/** The directory of the release, now. */
static wchar_t *real_root(const char *directory) {
    wchar_t *wide = to_wide(directory), *full = wide ? long_form(wide) : NULL, *root = NULL;
    HANDLE h = full ? CreateFileW(full, FILE_LIST_DIRECTORY, SHARE_ALL, NULL, OPEN_EXISTING, FILE_FLAG_BACKUP_SEMANTICS, NULL) : INVALID_HANDLE_VALUE;
    if (h != INVALID_HANDLE_VALUE) {
        root = path_of(h);
        CloseHandle(h);
    }
    free(full);
    free(wide);
    return root;
}

/* --- Files ---------------------------------------------------------------------------------------------------------- */

static bool stamp_of(HANDLE h, stamp *s) {
    BY_HANDLE_FILE_INFORMATION about;
    FILE_BASIC_INFO times;
    FILE_ID_INFO id;
    *s = (stamp){0};
    if (!GetFileInformationByHandle(h, &about) || !GetFileInformationByHandleEx(h, FileBasicInfo, &times, sizeof times)) return false;
    if (GetFileInformationByHandleEx(h, FileIdInfo, &id, sizeof id)) {
        s->device = id.VolumeSerialNumber;
        memcpy(s->id, &id.FileId, sizeof s->id);
    } else {
        /* A file system without the longer number, for example of a network drive. */
        s->device = about.dwVolumeSerialNumber;
        memcpy(s->id, &about.nFileIndexLow, 4);
        memcpy(s->id + 4, &about.nFileIndexHigh, 4);
    }
    s->size = (int64_t)about.nFileSizeHigh << 32 | about.nFileSizeLow;
    s->modified = times.LastWriteTime.QuadPart;
    s->changed = times.ChangeTime.QuadPart;
    return true;
}
static bool same_file(const stamp *a, const stamp *b) { return a->device == b->device && memcmp(a->id, b->id, sizeof a->id) == 0; }
static bool same_stamp(const stamp *a, const stamp *b) {
    return same_file(a, b) && a->size == b->size && a->modified == b->modified && a->changed == b->changed;
}
/** From milliseconds since 1970 to tenths of microseconds since 1601. */
static bool after(int64_t time, int64_t milliseconds) { return time > (milliseconds + SLACK_MS + 11644473600000) * 10000; }

static bool read_at(HANDLE h, int64_t at, void *to, DWORD length, DWORD *read) {
    OVERLAPPED where = {0};
    where.Offset = (DWORD)at;
    where.OffsetHigh = (DWORD)((uint64_t)at >> 32);
    *read = 0;
    return ReadFile(h, to, length, read, &where) || GetLastError() == ERROR_HANDLE_EOF;
}

/** A program or a library, by its header: .exe, .dll, .node, .pyd and whatever else Windows can load. */
static bool is_native(HANDLE h) {
    unsigned char dos[64], pe[24];
    DWORD n;
    if (!read_at(h, 0, dos, sizeof dos, &n) || n != sizeof dos || dos[0] != 'M' || dos[1] != 'Z') return false;
    uint32_t at = (uint32_t)dos[60] | (uint32_t)dos[61] << 8 | (uint32_t)dos[62] << 16 | (uint32_t)dos[63] << 24;
    if (!read_at(h, at, pe, sizeof pe, &n) || n != sizeof pe || memcmp(pe, "PE\0\0", 4) != 0) return false;
    return (pe[22] & IMAGE_FILE_EXECUTABLE_IMAGE) != 0;
}

/** The digest of a file that did not change while it was read; empty otherwise. */
static void read_digest(HANDLE h, stamp *seen, char digest[DIGEST_SIZE], const stop_flag *stop) {
    digest[0] = '\0';
    if (!stamp_of(h, seen)) return;
    unsigned char *chunk = malloc(65536);
    if (!chunk) return;
    sha256 sha;
    sha256_init(&sha);
    int64_t at = 0;
    DWORD n = 0;
    bool complete;
    while ((complete = read_at(h, at, chunk, 65536, &n)) && n > 0 && !is_stopped(stop)) {
        sha256_update(&sha, chunk, n);
        at += n;
    }
    free(chunk);
    stamp now;
    /* The change time may move meanwhile: a virus scanner notes on a new file that it has seen it. */
    if (complete && n == 0 && stamp_of(h, &now) && same_file(seen, &now) && now.size == seen->size && now.modified == seen->modified) sha256_hex(&sha, digest);
}

static file *find(const release *r, const wchar_t *path) {
    for (size_t i = 0; i < r->count; i++) if (compare_paths(r->files[i].path, path) == 0) return &r->files[i];
    return NULL;
}

/** Takes over `path`. */
static file *add(release *r, wchar_t *path) {
    if (path && r->count == r->capacity) {
        size_t capacity = r->capacity ? r->capacity * 2 : 32;
        file *files = realloc(r->files, capacity * sizeof *files);
        if (files) r->files = files, r->capacity = capacity;
    }
    if (!path || r->count == r->capacity) {
        free(path);
        return NULL;
    }
    file *f = &r->files[r->count++];
    *f = (file){.path = path};
    /* A name that is no text has none that Aftory accepts. */
    f->name = to_utf8(last_part(path));
    f->valid_name = f->name && valid_artifact_name(f->name);
    return f;
}

static void drop(release *r, file *f) {
    free(f->path);
    free(f->name);
    memmove(f, f + 1, (size_t)(r->files + r->count - (f + 1)) * sizeof *f);
    r->count--;
}

static int by_path(const void *a, const void *b) {
    const wchar_t *x = ((const file *)a)->path, *y = ((const file *)b)->path;
    int order = compare_paths(x, y);
    return order ? order : wcscmp(x, y);
}

/** Every native file under a directory, by its real path. Links to directories are not followed, links to files are. */
static const char *collect(release *r, const wchar_t *directory, size_t *visited, const stop_flag *stop) {
    WIN32_FIND_DATAW e;
    const char *problem = NULL;
    wchar_t *base = joined(KERNEL, directory, directory[wcslen(directory) - 1] == L'\\' ? L"*" : L"\\*");
    if (!base) return OUT_OF_MEMORY;
    HANDLE search = FindFirstFileExW(base, FindExInfoBasic, &e, FindExSearchNameMatch, NULL, FIND_FIRST_EX_LARGE_FETCH);
    free(base);
    /* A directory nobody may read holds nothing this process could have loaded by itself. */
    if (search == INVALID_HANDLE_VALUE) return compare_paths(directory, r->root) == 0 ? NO_DIRECTORY : NULL;
    do {
        if (wcscmp(e.cFileName, L".") == 0 || wcscmp(e.cFileName, L"..") == 0) continue;
        if (is_stopped(stop)) problem = STOPPED;
        else if (++*visited > MAX_FILES) problem = "too many files; is applicationDirectory the right directory?";
        if (problem) break;
        /* Not every mark is a link: a file that is stored compressed, or in a cloud, has one too. */
        bool link = (e.dwFileAttributes & FILE_ATTRIBUTE_REPARSE_POINT) != 0 && IsReparseTagNameSurrogate(e.dwReserved0);
        wchar_t *path = joined(directory, directory[wcslen(directory) - 1] == L'\\' ? L"" : L"\\", e.cFileName);
        if (!path) {
            problem = OUT_OF_MEMORY;
        } else if (e.dwFileAttributes & FILE_ATTRIBUTE_DIRECTORY) {
            if (!link) problem = collect(r, path, visited, stop);
        } else {
            HANDLE h = open_path(path);
            if (h != INVALID_HANDLE_VALUE) {
                if (is_native(h) && !add(r, link ? path_of(h) : joined(path, L"", L""))) problem = OUT_OF_MEMORY;
                CloseHandle(h);
            }
        }
        free(path);
    } while (!problem && FindNextFileW(search, &e));
    if (!problem && GetLastError() != ERROR_NO_MORE_FILES) problem = NO_DIRECTORY;
    FindClose(search);
    return problem;
}

const char *release_scan(release *r, const char *directory, const stop_flag *stop) {
    *r = (release){0};
    if (!directory) return NULL;
    r->root = real_root(directory);
    if (!r->root) return NO_DIRECTORY;
    size_t visited = 0;
    const char *problem = collect(r, r->root, &visited, stop);
    if (problem) return problem;
    /* A file and the links to it are one file. */
    if (r->count > 0) qsort(r->files, r->count, sizeof *r->files, by_path);
    for (size_t i = r->count; i > 1; i--) if (wcscmp(r->files[i - 1].path, r->files[i - 2].path) == 0) drop(r, &r->files[i - 1]);
    for (size_t i = 0; i < r->count; i++) {
        file *f = &r->files[i];
        if (is_stopped(stop)) return STOPPED;
        HANDLE h = open_path(f->path);
        if (h == INVALID_HANDLE_VALUE) continue;
        read_digest(h, &f->seen, f->digest, stop);
        CloseHandle(h);
    }
    return is_stopped(stop) ? STOPPED : NULL;
}

void release_free(release *r) {
    for (size_t i = 0; i < r->count; i++) {
        free(r->files[i].path);
        free(r->files[i].name);
    }
    free(r->files);
    free(r->root);
    *r = (release){0};
}

/* --- What is loaded -------------------------------------------------------------------------------------------------- */

bool same_module(const void *module, HANDLE h) {
    /* Not in the documentation of Windows, but there since Windows 2000 and in the headers of the driver kit. */
    typedef LONG(NTAPI * are_the_same)(const void *, const void *);
    HMODULE ntdll = GetModuleHandleW(L"ntdll.dll");
    are_the_same compare = ntdll ? (are_the_same)(void (*)(void))GetProcAddress(ntdll, "NtAreMappedFilesTheSame") : NULL;
    HANDLE section = compare ? CreateFileMappingW(h, NULL, PAGE_READONLY | SEC_IMAGE, 0, 0, NULL) : NULL;
    const void *view = section ? MapViewOfFile(section, FILE_MAP_READ, 0, 0, 0) : NULL;
    bool same = view && compare(module, view) == 0;
    if (view) UnmapViewOfFile(view);
    if (section) CloseHandle(section);
    return same;
}

static bool still_loaded(HMODULE module) {
    HMODULE now = NULL;
    return GetModuleHandleExW(GET_MODULE_HANDLE_EX_FLAG_FROM_ADDRESS | GET_MODULE_HANDLE_EX_FLAG_UNCHANGED_REFCOUNT, (LPCWSTR)module, &now) && now == module;
}

/** Everything loaded, the executable first; to be freed. */
static HMODULE *read_modules(size_t *count) {
    DWORD size = 256 * sizeof(HMODULE), needed = 0;
    /* Again when a library came in between. */
    for (int attempt = 0; attempt < 10; attempt++) {
        HMODULE *all = malloc(size);
        if (!all) return NULL;
        if (EnumProcessModules(GetCurrentProcess(), all, size, &needed) && needed <= size) {
            *count = needed / sizeof *all;
            return all;
        }
        free(all);
        size = (needed > size ? needed : size) + 64 * sizeof(HMODULE);
    }
    return NULL;
}

/** One module: under which path of the release it counts, and the file that runs, when it can be found. */
typedef struct loaded {
    /** NULL when it is not of the release. */
    wchar_t *path;
    HANDLE running;
    /** It runs from another place than `path`: it was renamed after it was loaded. */
    wchar_t *moved_to;
} loaded;

static void loaded_free(loaded *l) {
    if (l->running != INVALID_HANDLE_VALUE) CloseHandle(l->running);
    free(l->path);
    free(l->moved_to);
}

static bool in_release(const release *r, const wchar_t *path, bool executable) { return path && (r->root ? under(path, r->root) : executable); }

/** The path by which Windows loaded a module: that of the file which counts, even when another one is there now. */
static wchar_t *loader_path(HMODULE module, wchar_t *room) {
    DWORD length = GetModuleFileNameW(module, room, MAX_LONG_PATH);
    return length > 0 && length < MAX_LONG_PATH ? kernel_path(room) : NULL;
}

/** Opens a file when it is the one that runs. */
static HANDLE open_running(HMODULE module, const wchar_t *path) {
    HANDLE h = path ? open_path(path) : INVALID_HANDLE_VALUE;
    if (h == INVALID_HANDLE_VALUE || same_module(module, h)) return h;
    CloseHandle(h);
    return INVALID_HANDLE_VALUE;
}

static loaded find_loaded(const release *r, HMODULE module, bool executable, wchar_t *room) {
    loaded l = {NULL, INVALID_HANDLE_VALUE, NULL};
    wchar_t *by_name = loader_path(module, room);
    DWORD length = GetMappedFileNameW(GetCurrentProcess(), module, room, MAX_LONG_PATH);
    wchar_t *by_kernel = length > 0 && length < MAX_LONG_PATH ? joined(room, L"", L"") : NULL;
    bool name_counts = in_release(r, by_name, executable);
    if (name_counts || in_release(r, by_kernel, executable)) {
        l.running = open_running(module, by_name);
        if (l.running == INVALID_HANDLE_VALUE) {
            l.running = open_running(module, by_kernel);
            if (l.running != INVALID_HANDLE_VALUE) {
                /* The kernel may know it by a short name or by the one of a link. */
                wchar_t *real = path_of(l.running);
                if (real) free(by_kernel), by_kernel = real;
            }
            if (name_counts && l.running != INVALID_HANDLE_VALUE) l.moved_to = joined(by_kernel, L"", L"");
        }
        wchar_t **counts = name_counts ? &by_name : &by_kernel;
        /* Its real path may lead out of the release after all. */
        if (in_release(r, *counts, executable)) l.path = *counts, *counts = NULL;
    }
    free(by_name);
    free(by_kernel);
    return l;
}

static void say(observer *o, const char *name, const char *what) {
    text message = {0};
    text_addf(&message, "%s %s", name, what);
    if (!message.failed && o->note) o->note(o->note_context, message.data);
    text_free(&message);
}

static void unknown(file *f) {
    f->digest[0] = '\0';
    f->changed = true;
}

/** Whether another content is there now. Touched, or copied over with the same bytes, is no change. */
static bool differs(file *f, const stop_flag *stop) {
    HANDLE h = open_path(f->path);
    if (h == INVALID_HANDLE_VALUE) return true;
    stamp now;
    char digest[DIGEST_SIZE];
    bool known = stamp_of(h, &now), same = known && same_stamp(&now, &f->seen);
    if (known && !same) {
        read_digest(h, &now, digest, stop);
        same = is_stopped(stop) || (digest[0] && strcmp(digest, f->digest) == 0);
        if (same && !is_stopped(stop)) f->seen = now;
    }
    CloseHandle(h);
    return !same;
}

/** The file was renamed after it was loaded, and what is under its name now is something else, or nothing. */
static void take_from_elsewhere(observer *o, file *f, const loaded *l) {
    char there[DIGEST_SIZE];
    stamp other = f->seen, running;
    memcpy(there, f->digest, DIGEST_SIZE);
    read_digest(l->running, &running, f->digest, o->stop);
    if (f->digest[0] && strcmp(f->digest, there) == 0) {
        f->seen = other;
        return;
    }
    if (after(running.modified, o->started)) f->digest[0] = '\0';
    f->seen = running;
    f->changed = true;
    /* Kept by the update under another name, it is not a second part of the release. */
    file *kept = o->release.root ? find(&o->release, l->moved_to) : NULL;
    if (kept && kept != f && !kept->loaded) drop(&o->release, kept);
}

/** A file of the release that is loaded, for the first time that this is seen. */
static void take(observer *o, file *f, const loaded *l, bool scanned) {
    stamp now;
    f->loaded = true;
    if (l->running == INVALID_HANDLE_VALUE) {
        unknown(f);
    } else if (l->moved_to && !o->looked) {
        take_from_elsewhere(o, f, l);
    } else {
        if (!scanned) read_digest(l->running, &f->seen, f->digest, o->stop);
        /* Nobody can write over a program that runs, only add to its end; what was there before is the date's to tell. */
        int64_t since = scanned || !o->looked ? o->started : o->last_look;
        bool same = !l->moved_to && !f->changed && stamp_of(l->running, &now) && same_file(&now, &f->seen);
        if (!same || ((!o->looked || !scanned) && after(f->seen.modified, since))) unknown(f);
    }
}

static const char *look_at_modules(observer *o) {
    size_t count = 0;
    HMODULE *modules = read_modules(&count);
    wchar_t *room = malloc(MAX_LONG_PATH * sizeof *room);
    const char *problem = modules && room ? NULL : "the list of loaded files cannot be read";
    for (size_t i = 0; i < count && !problem && !is_stopped(o->stop); i++) {
        bool executable = modules[i] == GetModuleHandleW(NULL);
        loaded l = find_loaded(&o->release, modules[i], executable, room);
        if (!still_loaded(modules[i])) {
            /* Unloaded meanwhile: what was found out about it may be about nothing. */
        } else if (l.path) {
            file *f = find(&o->release, l.path);
            bool scanned = f != NULL;
            if (!f) f = add(&o->release, l.path), l.path = NULL;
            if (!f) problem = OUT_OF_MEMORY;
            else if (!f->loaded) take(o, f, &l, scanned);
        } else if (GetModuleFileNameW(modules[i], room, MAX_LONG_PATH) > 0) {
            /* What belongs to the system is no news, unless the release brings something of that name. */
            char *name = to_utf8(last_part(room));
            for (size_t k = 0; name && k < o->release.count; k++) {
                file *own = &o->release.files[k];
                if (!own->name || _stricmp(own->name, name) != 0 || own->digest[0] == '\0') continue;
                own->digest[0] = '\0';
                say(o, own->name, "is loaded from another directory than applicationDirectory");
            }
            free(name);
        }
        loaded_free(&l);
    }
    free(room);
    free(modules);
    return problem;
}

const char *observer_look(observer *o) {
    int64_t now = now_ms();
    const char *problem = NULL;
    if (!o->looked) {
        release_free(&o->release);
        problem = release_scan(&o->release, o->directory, o->stop);
        for (size_t i = 0; !problem && i < o->release.count; i++) {
            if (!o->release.files[i].valid_name) say(o, "a file", "has a name that Aftory does not accept, and is not reported");
        }
    } else {
        wchar_t *root = o->directory ? real_root(o->directory) : NULL;
        /* The directory now is another one: a link to the current release was switched. */
        bool moved = o->directory && (!root || compare_paths(root, o->release.root) != 0);
        free(root);
        for (size_t i = 0; i < o->release.count; i++) {
            file *f = &o->release.files[i];
            if (!f->changed) f->changed = moved || differs(f, o->stop);
        }
    }
    if (!problem) problem = look_at_modules(o);
    /* What is there but not loaded rests on the dates of the files. */
    for (size_t i = 0; !problem && !o->looked && i < o->release.count; i++) {
        file *f = &o->release.files[i];
        if (!f->loaded && (after(f->seen.modified, o->started) || after(f->seen.changed, o->started))) unknown(f);
    }
    if (!problem && is_stopped(o->stop)) problem = STOPPED;
    if (problem) return problem;
    o->looked = true;
    o->last_look = now;
    for (size_t i = 0; i < o->release.count; i++) if (o->release.files[i].loaded) return NULL;
    return "nothing under applicationDirectory is loaded; check that setting";
}

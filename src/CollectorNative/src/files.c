/* SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0 */
/*
 * What the release consists of, and what of it this process runs (docs/88 §2 and §3). The kernel says which files are
 * mapped as code, by device and inode, so a file that was replaced is not taken for the one that runs. The executable
 * is read through /proc/self/exe, which stays the running one whatever happens to its name.
 */
#define _GNU_SOURCE
#include <dirent.h>
#include <errno.h>
#include <fcntl.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <strings.h>
#include <sys/stat.h>
#include <sys/sysmacros.h>
#include <sys/uio.h>
#include <unistd.h>

#include "internal.h"

/** Files written later than this after the start may not be what the process loaded. File systems round their times. */
#define SLACK_MS 1000
#define MAX_FILES 200000
static const char OUT_OF_MEMORY[] = "out of memory";
static const char STOPPED[] = "stopped";
static const char DELETED[] = " (deleted)";

static bool stopped(const atomic_bool *stop) { return stop && atomic_load(stop); }

static stamp stamp_of(const struct stat *s) {
    return (stamp){s->st_dev, s->st_ino, s->st_size, (int64_t)s->st_mtim.tv_sec * 1000000000 + s->st_mtim.tv_nsec,
                   (int64_t)s->st_ctim.tv_sec * 1000000000 + s->st_ctim.tv_nsec};
}
static bool same_stamp(const stamp *a, const stamp *b) {
    return a->device == b->device && a->inode == b->inode && a->size == b->size && a->modified == b->modified && a->changed == b->changed;
}
static bool written_after(const stamp *s, int64_t milliseconds) {
    int64_t limit = (milliseconds + SLACK_MS) * 1000000;
    return s->modified > limit || s->changed > limit;
}

/** An executable or a shared library, by its header; not an object file or a core dump. */
static bool is_native(int fd) {
    unsigned char h[18];
    if (pread(fd, h, sizeof h, 0) != (ssize_t)sizeof h || memcmp(h, "\177ELF", 4) != 0) return false;
    int type = h[5] == 2 ? h[16] << 8 | h[17] : h[17] << 8 | h[16];
    return type == 2 || type == 3;
}

/** The digest of a file that did not change while it was read; empty otherwise. */
static void read_digest(int fd, stamp *seen, char digest[DIGEST_SIZE], const atomic_bool *stop) {
    struct stat before, after;
    digest[0] = '\0';
    *seen = (stamp){0};
    if (fstat(fd, &before) != 0) return;
    *seen = stamp_of(&before);
    unsigned char *chunk = malloc(65536);
    if (!chunk) return;
    sha256 sha;
    sha256_init(&sha);
    off_t at = 0;
    ssize_t n;
    while ((n = pread(fd, chunk, 65536, at)) > 0 && !stopped(stop)) {
        sha256_update(&sha, chunk, (size_t)n);
        at += n;
    }
    free(chunk);
    if (n != 0 || fstat(fd, &after) != 0) return;
    stamp now = stamp_of(&after);
    if (same_stamp(seen, &now)) sha256_hex(&sha, digest);
}

static int open_file(const char *path) { return open(path, O_RDONLY | O_CLOEXEC | O_NONBLOCK | O_NOCTTY); }

static file *find(const release *r, const char *path) {
    for (size_t i = 0; i < r->count; i++) if (strcmp(r->files[i].path, path) == 0) return &r->files[i];
    return NULL;
}

/** Takes over `path`. */
static file *add(release *r, char *path) {
    if (r->count == r->capacity) {
        size_t capacity = r->capacity ? r->capacity * 2 : 32;
        file *files = realloc(r->files, capacity * sizeof *files);
        if (!files) {
            free(path);
            return NULL;
        }
        r->files = files, r->capacity = capacity;
    }
    file *f = &r->files[r->count++];
    *f = (file){.path = path};
    const char *slash = strrchr(path, '/');
    f->name = slash ? slash + 1 : path;
    f->valid_name = valid_artifact_name(f->name);
    return f;
}

static int by_path(const void *a, const void *b) { return strcmp(((const file *)a)->path, ((const file *)b)->path); }

/** Every native file under a directory, by its real path. Links to directories are not followed, links to files are. */
static const char *collect(release *r, const char *directory, size_t *visited, const atomic_bool *stop) {
    DIR *d = opendir(directory);
    /* A directory nobody may read holds nothing this process could have loaded by itself. */
    if (!d) return strcmp(directory, r->root) == 0 ? "applicationDirectory cannot be read" : NULL;
    const char *problem = NULL;
    for (struct dirent *e; !problem && (e = readdir(d));) {
        if (strcmp(e->d_name, ".") == 0 || strcmp(e->d_name, "..") == 0) continue;
        if (stopped(stop)) problem = STOPPED;
        else if (++*visited > MAX_FILES) problem = "too many files; is applicationDirectory the right directory?";
        if (problem) break;
        text path = {0};
        struct stat link, target;
        text_addf(&path, "%s/%s", strcmp(directory, "/") == 0 ? "" : directory, e->d_name);
        if (path.failed) {
            problem = OUT_OF_MEMORY;
        } else if (lstat(path.data, &link) == 0) {
            if (S_ISDIR(link.st_mode)) {
                problem = collect(r, path.data, visited, stop);
            } else if (S_ISREG(link.st_mode) || (S_ISLNK(link.st_mode) && stat(path.data, &target) == 0 && S_ISREG(target.st_mode))) {
                int fd = open_file(path.data);
                if (fd >= 0) {
                    if (is_native(fd)) {
                        char *real = S_ISLNK(link.st_mode) ? realpath(path.data, NULL) : strdup(path.data);
                        if (!real || !add(r, real)) problem = OUT_OF_MEMORY;
                    }
                    close(fd);
                }
            }
        }
        text_free(&path);
    }
    closedir(d);
    return problem;
}

const char *release_scan(release *r, const char *directory, const atomic_bool *stop) {
    *r = (release){0};
    if (!directory) return NULL;
    r->root = realpath(directory, NULL);
    if (!r->root) return "applicationDirectory cannot be read";
    size_t visited = 0;
    const char *problem = collect(r, r->root, &visited, stop);
    if (problem) return problem;
    /* libshop.so, libshop.so.3 and libshop.so.3.0.1 are one file with links to it. */
    if (r->count > 0) qsort(r->files, r->count, sizeof *r->files, by_path);
    size_t kept = 0;
    for (size_t i = 0; i < r->count; i++) {
        if (kept > 0 && strcmp(r->files[i].path, r->files[kept - 1].path) == 0) free(r->files[i].path);
        else r->files[kept++] = r->files[i];
    }
    r->count = kept;
    for (size_t i = 0; i < r->count; i++) {
        file *f = &r->files[i];
        if (stopped(stop)) return STOPPED;
        int fd = open_file(f->path);
        if (fd < 0) continue;
        read_digest(fd, &f->seen, f->digest, stop);
        close(fd);
    }
    return stopped(stop) ? STOPPED : NULL;
}

void release_free(release *r) {
    for (size_t i = 0; i < r->count; i++) free(r->files[i].path);
    free(r->files);
    free(r->root);
    *r = (release){0};
}

static int by_name(const void *a, const void *b) {
    const artifact *x = a, *y = b;
    int order = strcasecmp(x->name, y->name);
    return order ? order : strcmp(x->name, y->name);
}

artifact *release_artifacts(const release *r, size_t *count) {
    artifact *all = calloc(r->count + 1, sizeof *all);
    size_t n = 0, kept = 0;
    *count = 0;
    if (!all) return NULL;
    for (size_t i = 0; i < r->count; i++) {
        const file *f = &r->files[i];
        if (!f->valid_name) continue;
        all[n].name = f->name, all[n].loaded = f->loaded, all[n].changed = f->changed;
        memcpy(all[n++].digest, f->digest, DIGEST_SIZE);
    }
    qsort(all, n, sizeof *all, by_name);
    /* Aftory matches by name: the same name in several places is one artifact, and has no digest when they differ. */
    for (size_t i = 0; i < n; i++) {
        if (kept > 0 && strcasecmp(all[i].name, all[kept - 1].name) == 0) {
            artifact *known = &all[kept - 1];
            if (strcmp(known->digest, all[i].digest) != 0) known->digest[0] = '\0';
            known->loaded |= all[i].loaded;
            known->changed |= all[i].changed;
        } else {
            all[kept++] = all[i];
        }
    }
    *count = kept;
    return all;
}

/* --- What is loaded ---------------------------------------------------------------------------------------------------- */

/** One file mapped as code. */
typedef struct mapping {
    char *path;
    bool deleted;
    dev_t device;
    ino_t inode;
    uintptr_t start, end;
    off_t offset;
} mapping;

typedef struct mappings {
    mapping *all;
    size_t count;
} mappings;

static void mappings_free(mappings *m) {
    for (size_t i = 0; i < m->count; i++) free(m->all[i].path);
    free(m->all);
    *m = (mappings){0};
}

/** The kernel adds this to the name of a file that is no longer there under it. */
static bool cut_deleted(char *path) {
    size_t length = strlen(path), suffix = sizeof DELETED - 1;
    if (length <= suffix || strcmp(path + length - suffix, DELETED) != 0) return false;
    path[length - suffix] = '\0';
    return true;
}

static bool read_mappings(mappings *m) {
    *m = (mappings){0};
    FILE *f = fopen("/proc/self/maps", "re");
    if (!f) return false;
    char *line = NULL;
    size_t size = 0, capacity = 0;
    bool complete = true;
    while (complete && getline(&line, &size, f) > 0) {
        unsigned long start, end, offset, inode;
        unsigned int device_major, device_minor;
        char rights[5];
        int name = 0;
        if (sscanf(line, "%lx-%lx %4s %lx %x:%x %lu %n", &start, &end, rights, &offset, &device_major, &device_minor, &inode, &name) < 7) continue;
        if (name == 0 || line[name] != '/' || rights[2] != 'x') continue;
        line[strcspn(line, "\n")] = '\0';
        mapping next = {strdup(line + name), false, makedev(device_major, device_minor), (ino_t)inode, start, end, (off_t)offset};
        if (next.path) next.deleted = cut_deleted(next.path);
        bool known = false;
        for (size_t i = 0; next.path && i < m->count && !known; i++) {
            const mapping *old = &m->all[i];
            known = old->inode == next.inode && old->device == next.device && old->deleted == next.deleted && strcmp(old->path, next.path) == 0;
        }
        if (known) {
            free(next.path);
            continue;
        }
        if (next.path && m->count == capacity) {
            size_t more = capacity ? capacity * 2 : 64;
            mapping *all = realloc(m->all, more * sizeof *all);
            if (all) m->all = all, capacity = more;
        }
        complete = next.path && m->count < capacity;
        if (complete) m->all[m->count++] = next;
        else free(next.path);
    }
    complete = complete && !ferror(f);
    free(line);
    fclose(f);
    if (!complete) mappings_free(m);
    return complete;
}

bool same_code(const char *path, uintptr_t start, uintptr_t end, off_t offset) {
    int fd = open_file(path);
    if (fd < 0) return false;
    char *memory = malloc(2 * 65536), *disk = memory ? memory + 65536 : NULL;
    bool same = memory != NULL, compared = false;
    while (same && start < end) {
        ssize_t n = pread(fd, disk, end - start < 65536 ? end - start : 65536, offset);
        /* The last page goes on after the end of the file. */
        if (n <= 0) break;
        /* Through the kernel: another thread may unload this library at any moment, and that must not be a crash. */
        struct iovec to = {memory, (size_t)n}, from = {(void *)start, (size_t)n};
        same = process_vm_readv(getpid(), &to, 1, &from, 1, 0) == n && memcmp(memory, disk, (size_t)n) == 0;
        compared = true;
        start += (uintptr_t)n;
        offset += n;
    }
    free(memory);
    close(fd);
    return same && compared;
}

/** Whether the file as it was read is the one that is mapped. */
static bool is_mapped(const file *f, const mapping *m) {
    if (m->deleted) return false;
    if (m->device == f->seen.device && m->inode == f->seen.inode) return true;
    /* btrfs, and overlayfs on older kernels, give other numbers here than stat() does. */
    struct stat now;
    if (stat(f->path, &now) != 0) return false;
    stamp current = stamp_of(&now);
    return same_stamp(&current, &f->seen) && same_code(f->path, m->start, m->end, m->offset);
}

static bool under(const char *path, const char *root) {
    if (!root) return false;
    size_t length = strlen(root);
    return strncmp(path, root, length) == 0 && (path[length] == '/' || strcmp(root, "/") == 0);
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

/** The running executable: read through its handle, so its digest is right even after the file was replaced. */
static const char *look_at_executable(observer *o, char **executable) {
    char target[4096 + sizeof DELETED];
    ssize_t length = readlink("/proc/self/exe", target, sizeof target - 1);
    int fd = open_file("/proc/self/exe");
    struct stat link;
    if (length <= 0 || fd < 0) {
        if (fd >= 0) close(fd);
        return "the running executable cannot be read";
    }
    target[length] = '\0';
    if (lstat(target, &link) != 0) cut_deleted(target);
    *executable = strdup(target);
    const char *problem = *executable ? NULL : OUT_OF_MEMORY;
    if (!problem && !o->looked) {
        file *f = find(&o->release, target);
        if (!f && (!o->release.root || under(target, o->release.root))) {
            char *path = strdup(target);
            f = path ? add(&o->release, path) : NULL;
            if (!f) problem = OUT_OF_MEMORY;
            /* Without a directory nobody has read it yet; it is still the one that runs when this handle leads to it. */
            struct stat running;
            if (f && stat(target, &link) == 0 && fstat(fd, &running) == 0 && link.st_dev == running.st_dev && link.st_ino == running.st_ino) {
                read_digest(fd, &f->seen, f->digest, o->stop);
            }
        }
        if (f) {
            stamp on_disk = f->seen;
            char now_there[DIGEST_SIZE];
            memcpy(now_there, f->digest, DIGEST_SIZE);
            f->loaded = true;
            read_digest(fd, &f->seen, f->digest, o->stop);
            if (f->digest[0] == '\0' || strcmp(f->digest, now_there) != 0) f->changed = true;
            else f->seen = on_disk;
        }
    }
    close(fd);
    return problem;
}

/** Whether another content is there now. Touched, or copied over with the same bytes, is no change. */
static bool differs(file *f, const atomic_bool *stop) {
    struct stat found;
    if (stat(f->path, &found) != 0) return true;
    stamp now = stamp_of(&found);
    if (same_stamp(&now, &f->seen)) return false;
    char digest[DIGEST_SIZE];
    int fd = open_file(f->path);
    if (fd < 0) return true;
    read_digest(fd, &now, digest, stop);
    close(fd);
    if (stopped(stop)) return false;
    if (digest[0] == '\0' || strcmp(digest, f->digest) != 0) return true;
    f->seen = now;
    return false;
}

static const char *look_at_libraries(observer *o, const char *executable) {
    mappings m;
    if (!read_mappings(&m)) return "the list of loaded files cannot be read";
    const char *problem = NULL;
    /* What is there but not loaded rests on the dates of the files. */
    for (size_t i = 0; !o->looked && i < o->release.count; i++) {
        file *f = &o->release.files[i];
        if (strcmp(f->path, executable) != 0 && written_after(&f->seen, o->started)) unknown(f);
    }
    for (size_t i = 0; i < m.count && !problem; i++) {
        const mapping *l = &m.all[i];
        file *f = find(&o->release, l->path);
        if (f && strcmp(l->path, executable) == 0) continue;
        if (f) {
            bool first = !f->loaded;
            f->loaded = true;
            /* Loaded since the last look: replaced before that, or rewritten in place, it is not the file that was read. */
            if (first && f->digest[0] && (f->changed || !is_mapped(f, l))) unknown(f);
        } else if (under(l->path, o->release.root)) {
            /* Came after the first look, or was gone before it. */
            char *path = strdup(l->path);
            f = path ? add(&o->release, path) : NULL;
            if (!f) {
                problem = OUT_OF_MEMORY;
                break;
            }
            f->loaded = true;
            int fd = l->deleted ? -1 : open_file(f->path);
            if (fd >= 0) {
                read_digest(fd, &f->seen, f->digest, o->stop);
                close(fd);
            }
            if (fd < 0 || !is_mapped(f, l) || written_after(&f->seen, o->looked ? o->last_look : o->started)) unknown(f);
        } else {
            /* What belongs to the system is no news, unless the release brings something of that name. */
            const char *name = strrchr(l->path, '/') + 1;
            for (size_t k = 0; k < o->release.count; k++) {
                file *own = &o->release.files[k];
                if (strcasecmp(own->name, name) != 0 || own->digest[0] == '\0') continue;
                own->digest[0] = '\0';
                say(o, own->name, "is loaded from another directory than applicationDirectory");
            }
        }
    }
    mappings_free(&m);
    return problem;
}

const char *observer_look(observer *o) {
    int64_t now = now_ms();
    char *executable = NULL;
    const char *problem = NULL;
    if (!o->looked) {
        release_free(&o->release);
        problem = release_scan(&o->release, o->directory, o->stop);
        for (size_t i = 0; !problem && i < o->release.count; i++) {
            if (!o->release.files[i].valid_name) say(o, "a file", "has a name that Aftory does not accept, and is not reported");
        }
    } else {
        char *root = o->directory ? realpath(o->directory, NULL) : NULL;
        /* The directory now is another one: a link to the current release was switched. */
        bool moved = o->directory && (!root || strcmp(root, o->release.root) != 0);
        free(root);
        for (size_t i = 0; i < o->release.count; i++) {
            file *f = &o->release.files[i];
            if (!f->changed) f->changed = moved || differs(f, o->stop);
        }
    }
    if (!problem) problem = look_at_executable(o, &executable);
    if (!problem) problem = look_at_libraries(o, executable);
    free(executable);
    if (!problem && stopped(o->stop)) problem = STOPPED;
    if (problem) return problem;
    o->looked = true;
    o->last_look = now;
    for (size_t i = 0; i < o->release.count; i++) if (o->release.files[i].loaded) return NULL;
    return "nothing under applicationDirectory is loaded; check that setting";
}

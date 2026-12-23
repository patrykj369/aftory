/* SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0 */
/* When the application started, and which of its processes reports (docs/88 §4). */
#include "internal.h"

#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <tlhelp32.h>

/** Longer than any path that Windows starts a program from. */
#define MAX_IMAGE 32768

typedef struct process {
    DWORD pid, parent;
    uint64_t started;
    wchar_t name[MAX_PATH];
} process;

static int64_t to_ms(uint64_t file_time) { return (int64_t)(file_time / 10000) - 11644473600000; }

/** When a process started and where its executable is; false when this user may not know. */
static bool look_at(DWORD pid, uint64_t *started, wchar_t *image) {
    FILETIME created, ignored[3];
    HANDLE h = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, FALSE, pid);
    if (!h) return false;
    DWORD size = MAX_IMAGE;
    bool known = GetProcessTimes(h, &created, &ignored[0], &ignored[1], &ignored[2]) && QueryFullProcessImageNameW(h, PROCESS_NAME_NATIVE, image, &size);
    CloseHandle(h);
    if (known) *started = (uint64_t)created.dwHighDateTime << 32 | created.dwLowDateTime;
    return known;
}

static bool in_list(HANDLE processes, DWORD pid, process *p) {
    PROCESSENTRY32W e = {.dwSize = sizeof e};
    for (BOOL more = Process32FirstW(processes, &e); more; more = Process32NextW(processes, &e)) {
        if (e.th32ProcessID != pid) continue;
        *p = (process){.pid = pid, .parent = e.th32ParentProcessID};
        memcpy(p->name, e.szExeFile, sizeof p->name);
        return true;
    }
    return false;
}

/**
 * A worker that reported its own start would look like a restart of everything, while older workers may still run the old
 * code. So the start is the one of the first process that ran this executable and started the others. Windows keeps the
 * number of a parent that has ended and gives it to a new process; that one is younger than its supposed child.
 */
void read_start_times(start_times *t) {
    wchar_t *images = malloc(2 * MAX_IMAGE * sizeof *images), *mine = images, *theirs = images ? images + MAX_IMAGE : NULL;
    HANDLE processes = CreateToolhelp32Snapshot(TH32CS_SNAPPROCESS, 0);
    process first = {0};
    uint64_t own = 0;
    bool certain = images && processes != INVALID_HANDLE_VALUE && look_at(GetCurrentProcessId(), &own, mine) && in_list(processes, GetCurrentProcessId(), &first);
    first.started = own;
    while (certain) {
        process parent;
        if (!in_list(processes, first.parent, &parent)) break;
        if (look_at(parent.pid, &parent.started, theirs)) {
            if (parent.started > first.started || CompareStringOrdinal(mine, -1, theirs, -1, TRUE) != CSTR_EQUAL) break;
            first = parent;
        } else {
            /* Of another user. Under another name it is another program; under the same one it may be this one. */
            certain = CompareStringOrdinal(first.name, -1, parent.name, -1, TRUE) != CSTR_EQUAL;
            break;
        }
    }
    if (processes != INVALID_HANDLE_VALUE) CloseHandle(processes);
    free(images);
    t->own = own ? to_ms(own) : now_ms();
    t->application = certain ? to_ms(first.started) : 0;
    snprintf(t->key, sizeof t->key, "%lu/%llu", first.pid ? first.pid : GetCurrentProcessId(), (unsigned long long)first.started);
}

/** Whether the object was made by a process with the rights of this one; true too when that cannot be found out. */
static bool of_this_user(HANDLE object) {
    HANDLE token = NULL;
    bool same = true;
    union {
        TOKEN_OWNER owner;
        BYTE room[sizeof(TOKEN_OWNER) + SECURITY_MAX_SID_SIZE];
    } mine;
    union {
        SECURITY_DESCRIPTOR descriptor;
        BYTE room[512];
    } theirs;
    PSID owner;
    BOOL ignored;
    DWORD size;
    if (OpenProcessToken(GetCurrentProcess(), TOKEN_QUERY, &token) && GetTokenInformation(token, TokenOwner, &mine, sizeof mine, &size) &&
        GetKernelObjectSecurity(object, OWNER_SECURITY_INFORMATION, &theirs.descriptor, sizeof theirs, &size) &&
        GetSecurityDescriptorOwner(&theirs.descriptor, &owner, &ignored) && owner) {
        same = EqualSid(owner, mine.owner.Owner) != 0;
    }
    if (token) CloseHandle(token);
    return same;
}

/**
 * Workers of one server run the same code, and one event says the same as eight. Those that see the same code share the
 * name of an object, and only the one that made it reports. The object is gone when that process ends.
 */
bool turn_take(turn *t, const char *key) {
    wchar_t name[80];
    if (t->handle && strcmp(t->key, key) == 0) return true;
    turn_give_up(t);
    swprintf(name, sizeof name / sizeof *name, L"Local\\aftory-collector-%.32hs", key);
    HANDLE made = CreateMutexW(NULL, FALSE, name);
    bool first = GetLastError() != ERROR_ALREADY_EXISTS;
    if (!made) return true;
    if (!first) {
        /* Somebody else's object must not silence this process. */
        bool theirs = !of_this_user(made);
        CloseHandle(made);
        return theirs;
    }
    t->handle = made;
    snprintf(t->key, sizeof t->key, "%s", key);
    return true;
}

void turn_give_up(turn *t) {
    if (t->handle) CloseHandle(t->handle);
    t->handle = NULL;
}

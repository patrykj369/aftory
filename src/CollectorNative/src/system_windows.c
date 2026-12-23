/* SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0 */
/* Threads, clocks and the machine, on Windows. */
#include "internal.h"

#include <process.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>

#define STACK_SIZE (512 * 1024)

wchar_t *to_wide(const char *utf8) {
    int length = MultiByteToWideChar(CP_UTF8, MB_ERR_INVALID_CHARS, utf8, -1, NULL, 0);
    wchar_t *out = length > 0 ? malloc((size_t)length * sizeof *out) : NULL;
    if (out) MultiByteToWideChar(CP_UTF8, MB_ERR_INVALID_CHARS, utf8, -1, out, length);
    return out;
}

char *to_utf8(const wchar_t *wide) {
    int length = WideCharToMultiByte(CP_UTF8, WC_ERR_INVALID_CHARS, wide, -1, NULL, 0, NULL, NULL);
    char *out = length > 0 ? malloc((size_t)length) : NULL;
    if (out) WideCharToMultiByte(CP_UTF8, WC_ERR_INVALID_CHARS, wide, -1, out, length, NULL, NULL);
    return out;
}

wchar_t *long_path(const wchar_t *path) {
    const wchar_t *prefix = L"\\\\?\\";
    if (wcsncmp(path, L"\\\\?\\", 4) == 0 || wcsncmp(path, L"\\\\.\\", 4) == 0) prefix = L"";
    else if (wcsncmp(path, L"\\\\", 2) == 0) prefix = L"\\\\?\\UNC\\", path += 2;
    size_t before = wcslen(prefix), length = wcslen(path) + 1;
    wchar_t *out = malloc((before + length) * sizeof *out);
    if (!out) return NULL;
    memcpy(out, prefix, before * sizeof *out);
    memcpy(out + before, path, length * sizeof *out);
    return out;
}

/* A read that sees what another thread wrote before; the flag only ever goes from 0 to 1. */
bool is_stopped(const stop_flag *stop) { return stop && InterlockedCompareExchange((stop_flag *)stop, 0, 0) != 0; }
void set_stopped(stop_flag *stop) { InterlockedExchange(stop, 1); }
void mutex_lock(mutex *m) { AcquireSRWLockExclusive(m); }
void mutex_unlock(mutex *m) { ReleaseSRWLockExclusive(m); }

typedef struct job {
    void (*run)(void *);
    void *context;
} job;

static unsigned __stdcall begin(void *given) {
    job j = *(job *)given;
    free(given);
    j.run(j.context);
    return 0;
}

bool thread_start(thread *t, void (*run)(void *), void *context) {
    job *j = malloc(sizeof *j);
    if (!j) return false;
    *j = (job){run, context};
    /* Of the runtime library, which has something to clean up after each of its threads. */
    *t = (HANDLE)_beginthreadex(NULL, STACK_SIZE, begin, j, CREATE_SUSPENDED | STACK_SIZE_PARAM_IS_A_RESERVATION, NULL);
    if (!*t) {
        free(j);
        return false;
    }
    SetThreadPriority(*t, THREAD_PRIORITY_BELOW_NORMAL);
    ResumeThread(*t);
    return true;
}

void thread_join(thread t) {
    WaitForSingleObject(t, INFINITE);
    CloseHandle(t);
}

bool wake_open(wake_handle *w) { return (*w = CreateEventW(NULL, TRUE, FALSE, NULL)) != NULL; }
void wake_set(wake_handle w) { SetEvent(w); }
void wake_wait(wake_handle w, int64_t milliseconds) { WaitForSingleObject(w, (DWORD)milliseconds); }
void wake_close(wake_handle w) { CloseHandle(w); }

int64_t now_ms(void) {
    FILETIME t;
    GetSystemTimePreciseAsFileTime(&t);
    /* From tenths of microseconds since 1601. */
    return (int64_t)(((uint64_t)t.dwHighDateTime << 32 | t.dwLowDateTime) / 10000) - 11644473600000;
}
int64_t monotonic_ms(void) { return (int64_t)GetTickCount64(); }
int process_id(void) { return (int)GetCurrentProcessId(); }

/**
 * An executable ends the collector in order. A DLL is told only after Windows has ended the other threads, whatever they
 * held, so there the collector ends with the process; and since its thread runs code of that DLL, it is never unloaded.
 */
void at_end(void (*end)(void), void (*in_child)(void)) {
    static volatile LONG prepared;
    HMODULE own;
    (void)in_child;
    if (InterlockedExchange(&prepared, 1)) return;
    if (GetModuleHandleExW(GET_MODULE_HANDLE_EX_FLAG_FROM_ADDRESS | GET_MODULE_HANDLE_EX_FLAG_PIN, (LPCWSTR)&prepared, &own) && own == GetModuleHandleW(NULL)) atexit(end);
}

void wipe(char *secret, size_t length) { SecureZeroMemory(secret, length); }

char *environment(const char *name) {
    wchar_t wide_name[64], *value = NULL;
    size_t i = 0;
    for (; name[i] && i < 63; i++) wide_name[i] = (wchar_t)name[i];
    wide_name[i] = L'\0';
    DWORD size = GetEnvironmentVariableW(wide_name, NULL, 0);
    if (size > 0) value = malloc(size * sizeof *value);
    if (!value) return NULL;
    DWORD length = GetEnvironmentVariableW(wide_name, value, size);
    char *out = length > 0 && length < size ? to_utf8(value) : NULL;
    wipe((char *)value, size * sizeof *value);
    free(value);
    return out;
}

void machine_name(char *out, size_t size) {
    wchar_t wide[256];
    DWORD length = 256;
    *out = '\0';
    char *name = GetComputerNameExW(ComputerNameDnsHostname, wide, &length) ? to_utf8(wide) : NULL;
    if (name) snprintf(out, size, "%s", name);
    free(name);
}

char *directory_of(const char *path) {
    wchar_t *given = to_wide(path), *full = NULL;
    DWORD size = given ? GetFullPathNameW(given, 0, NULL, NULL) : 0;
    if (size > 0) full = malloc(size * sizeof *full);
    wchar_t *checked = full && GetFullPathNameW(given, size, full, NULL) < size ? long_path(full) : NULL;
    DWORD kind = checked ? GetFileAttributesW(checked) : INVALID_FILE_ATTRIBUTES;
    char *out = kind != INVALID_FILE_ATTRIBUTES && (kind & FILE_ATTRIBUTE_DIRECTORY) ? to_utf8(full) : NULL;
    free(given);
    free(full);
    free(checked);
    return out;
}

void describe_system(char *out, size_t size) {
#if defined(_M_ARM64) || defined(__aarch64__)
    const char *hardware = "arm64";
#elif defined(_WIN64)
    const char *hardware = "x86_64";
#else
    const char *hardware = "x86";
#endif
    /* GetVersionEx answers with an older version, unless the manifest of the application names the newer one. */
    typedef LONG(WINAPI * get_version)(OSVERSIONINFOW *);
    OSVERSIONINFOW version = {.dwOSVersionInfoSize = sizeof version};
    HMODULE ntdll = GetModuleHandleW(L"ntdll.dll");
    get_version get = ntdll ? (get_version)(void (*)(void))GetProcAddress(ntdll, "RtlGetVersion") : NULL;
    if (get && get(&version) == 0) snprintf(out, size, "windows %s %lu.%lu.%lu", hardware, version.dwMajorVersion, version.dwMinorVersion, version.dwBuildNumber);
    else snprintf(out, size, "windows %s", hardware);
}

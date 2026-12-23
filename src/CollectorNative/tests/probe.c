/* SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0 */
/* A process that looks at itself when it is told to: probe <application directory, or nothing for the executable alone>, then commands on standard input. */
#define _GNU_SOURCE
#include "internal.h"

#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#ifndef _WIN32
#include <dlfcn.h>
#include <sys/wait.h>
#include <unistd.h>
#endif

static void on_note(void *context, const char *message) {
    text *notes = context;
    text_addf(notes, "%s%s", notes->length ? " | " : "", message);
}

static void print_look(observer *o, const text *notes) {
    text out = {0};
    size_t count = 0;
    const char *problem = observer_look(o);
    artifact *all = release_artifacts(&o->release, &count);
    text_addf(&out, "{\"problem\":");
    text_add_json(&out, problem ? problem : "");
    text_addf(&out, ",\"notes\":");
    text_add_json(&out, notes->data ? notes->data : "");
    for (size_t i = 0; i < count; i++) {
        text_addf(&out, ",");
        text_add_json(&out, all[i].name);
        text_addf(&out, ":{\"digest\":\"%s\",\"changed\":%s,\"loaded\":%s}", all[i].digest, all[i].changed ? "true" : "false", all[i].loaded ? "true" : "false");
    }
    text_addf(&out, "}");
    puts(out.data);
    free(all);
    text_free(&out);
}

#ifdef _WIN32
static void *open_library(const char *path) {
    wchar_t *wide = to_wide(path);
    HMODULE library = wide ? LoadLibraryW(wide) : NULL;
    free(wide);
    return library;
}
static int ask_library(void *library) {
    int (*answer)(void) = library ? (int (*)(void))(void (*)(void))GetProcAddress(library, "answer") : NULL;
    return answer ? answer() : -1;
}
static int close_library(void *library) { return FreeLibrary(library) ? 0 : -1; }

/** The code of a library in memory against a file. */
static bool compare(const char *library, const char *with) {
    wchar_t *name = to_wide(library), *path = to_wide(with);
    HMODULE module = name ? GetModuleHandleW(name) : NULL;
    HANDLE h = path ? CreateFileW(path, GENERIC_READ, FILE_SHARE_READ | FILE_SHARE_WRITE | FILE_SHARE_DELETE, NULL, OPEN_EXISTING, 0, NULL) : INVALID_HANDLE_VALUE;
    bool same = module && h != INVALID_HANDLE_VALUE && same_module(module, h);
    if (h != INVALID_HANDLE_VALUE) CloseHandle(h);
    free(name);
    free(path);
    return same;
}

/** A worker of the same executable, which goes on with the commands; this process ends with it. */
static bool run_worker(void) {
    wchar_t path[1024], line[1100];
    STARTUPINFOW start = {.cb = sizeof start, .dwFlags = STARTF_USESTDHANDLES};
    PROCESS_INFORMATION child;
    start.hStdInput = GetStdHandle(STD_INPUT_HANDLE), start.hStdOutput = GetStdHandle(STD_OUTPUT_HANDLE), start.hStdError = GetStdHandle(STD_ERROR_HANDLE);
    GetModuleFileNameW(NULL, path, 1024);
    swprintf(line, 1100, L"\"%ls\" \"\" worker", path);
    if (!CreateProcessW(path, line, NULL, NULL, TRUE, 0, NULL, NULL, &start, &child)) return false;
    WaitForSingleObject(child.hProcess, INFINITE);
    CloseHandle(child.hProcess);
    CloseHandle(child.hThread);
    return true;
}
#else
static void *open_library(const char *path) { return dlopen(path, RTLD_NOW); }
static int ask_library(void *library) {
    int (*answer)(void) = library ? (int (*)(void))(uintptr_t)dlsym(library, "answer") : NULL;
    return answer ? answer() : -1;
}
static int close_library(void *library) { return dlclose(library); }

/** The code of a library in memory against a file. */
static bool compare(const char *library, const char *with) {
    char line[4096], rights[5];
    bool same = false;
    FILE *f = fopen("/proc/self/maps", "re");
    while (f && fgets(line, sizeof line, f)) {
        unsigned long start, end, offset;
        if (strstr(line, library) && sscanf(line, "%lx-%lx %4s %lx", &start, &end, rights, &offset) == 4 && rights[2] == 'x') same = same_code(with, start, end, (off_t)offset);
    }
    if (f) fclose(f);
    return same;
}
#endif

int main(int argc, char **argv) {
    if (argc < 2) return 2;
    text notes = {0};
    start_times started;
    read_start_times(&started);
    observer o = {.directory = *argv[1] ? argv[1] : NULL, .started = started.own, .note = on_note, .note_context = &notes};
    turn t = NO_TURN;
    void *library = NULL;
    char line[4096];
    setvbuf(stdin, NULL, _IONBF, 0);
    if (argc > 2) {
        puts("true");
        fflush(stdout);
    }
    while (fgets(line, sizeof line, stdin)) {
        line[strcspn(line, "\n")] = '\0';
        char *argument = strchr(line, ' ');
        if (argument) *argument++ = '\0';
        if (strcmp(line, "look") == 0) {
            print_look(&o, &notes);
        } else if (strcmp(line, "load") == 0) {
            library = open_library(argument);
            printf("%d\n", ask_library(library));
        } else if (strcmp(line, "unload") == 0) {
            printf("%d\n", close_library(library));
        } else if (strcmp(line, "compare") == 0) {
            char *with = strchr(argument, ' ');
            *with++ = '\0';
            printf("%s\n", compare(argument, with) ? "true" : "false");
        } else if (strcmp(line, "started") == 0) {
            read_start_times(&started);
            printf("{\"application\":%lld,\"own\":%lld,\"key\":\"%s\",\"pid\":%d,\"now\":%lld}\n", (long long)started.application, (long long)started.own, started.key,
                   process_id(), (long long)now_ms());
        } else if (strcmp(line, "take") == 0) {
            printf("%s\n", turn_take(&t, argument) ? "true" : "false");
        } else if (strcmp(line, "give") == 0) {
            turn_give_up(&t);
            puts("true");
        } else if (strcmp(line, "fork") == 0) {
#ifdef _WIN32
            if (run_worker()) break;
            puts("false");
#else
            /* The child goes on with the commands; the parent ends with it. */
            pid_t child = fork();
            if (child > 0) {
                waitpid(child, NULL, 0);
                break;
            }
            read_start_times(&started);
            o.started = started.own;
            puts("true");
#endif
        }
        fflush(stdout);
    }
    release_free(&o.release);
    text_free(&notes);
    return 0;
}

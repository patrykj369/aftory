/* SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0 */
/* A process that looks at itself when it is told to: probe <application directory, or nothing for the executable alone>, then commands on standard input. */
#define _GNU_SOURCE
#include <dlfcn.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <sys/wait.h>
#include <unistd.h>

#include "internal.h"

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

int main(int argc, char **argv) {
    if (argc != 2) return 2;
    text notes = {0};
    start_times started;
    read_start_times(&started);
    observer o = {.directory = *argv[1] ? argv[1] : NULL, .started = started.own, .note = on_note, .note_context = &notes};
    turn t = {.fd = -1};
    void *library = NULL;
    char line[4096];
    setvbuf(stdin, NULL, _IONBF, 0);
    while (fgets(line, sizeof line, stdin)) {
        line[strcspn(line, "\n")] = '\0';
        char *argument = strchr(line, ' ');
        if (argument) *argument++ = '\0';
        if (strcmp(line, "look") == 0) {
            print_look(&o, &notes);
        } else if (strcmp(line, "load") == 0) {
            library = dlopen(argument, RTLD_NOW);
            int (*answer)(void) = library ? (int (*)(void))(uintptr_t)dlsym(library, "answer") : NULL;
            printf("%d\n", answer ? answer() : -1);
        } else if (strcmp(line, "unload") == 0) {
            printf("%d\n", dlclose(library));
        } else if (strcmp(line, "compare") == 0) {
            char *with = strchr(argument, ' ');
            *with++ = '\0';
            printf("%s\n", compare(argument, with) ? "true" : "false");
        } else if (strcmp(line, "started") == 0) {
            read_start_times(&started);
            printf("{\"application\":%lld,\"own\":%lld,\"key\":\"%s\",\"pid\":%d,\"now\":%lld}\n", (long long)started.application, (long long)started.own, started.key,
                   (int)getpid(), (long long)now_ms());
        } else if (strcmp(line, "take") == 0) {
            printf("%s\n", turn_take(&t, argument) ? "true" : "false");
        } else if (strcmp(line, "give") == 0) {
            turn_give_up(&t);
            puts("true");
        } else if (strcmp(line, "fork") == 0) {
            /* The child goes on with the commands; the parent ends with it. */
            pid_t child = fork();
            if (child > 0) {
                waitpid(child, NULL, 0);
                break;
            }
            read_start_times(&started);
            o.started = started.own;
            puts("true");
        }
        fflush(stdout);
    }
    release_free(&o.release);
    text_free(&notes);
    return 0;
}

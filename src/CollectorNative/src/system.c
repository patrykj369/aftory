/* SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0 */
/* Threads, clocks and the machine, on Linux. */
#define _GNU_SOURCE
#include <poll.h>
#include <signal.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <sys/eventfd.h>
#include <sys/resource.h>
#include <sys/stat.h>
#include <sys/syscall.h>
#include <sys/utsname.h>
#include <time.h>
#include <unistd.h>
#ifdef __GLIBC__
#include <gnu/libc-version.h>
#endif

#include "internal.h"

#define STACK_SIZE (512 * 1024)

bool is_stopped(const stop_flag *stop) { return stop && atomic_load(stop); }
void set_stopped(stop_flag *stop) { atomic_store(stop, true); }
void mutex_lock(mutex *m) { pthread_mutex_lock(m); }
void mutex_unlock(mutex *m) { pthread_mutex_unlock(m); }

typedef struct job {
    void (*run)(void *);
    void *context;
} job;

static void *begin(void *given) {
    job j = *(job *)given;
    free(given);
    pthread_setname_np(pthread_self(), "aftory");
    /* For one thread, on Linux. */
    setpriority(PRIO_PROCESS, (id_t)syscall(SYS_gettid), 10);
    j.run(j.context);
    return NULL;
}

bool thread_start(thread *t, void (*run)(void *), void *context) {
    pthread_attr_t attributes;
    sigset_t all, before;
    job *j = malloc(sizeof *j);
    if (!j || pthread_attr_init(&attributes) != 0) {
        free(j);
        return false;
    }
    *j = (job){run, context};
    pthread_attr_setstacksize(&attributes, STACK_SIZE);
    /* Signals are for the threads of the application. */
    sigfillset(&all);
    pthread_sigmask(SIG_SETMASK, &all, &before);
    bool running = pthread_create(t, &attributes, begin, j) == 0;
    pthread_sigmask(SIG_SETMASK, &before, NULL);
    pthread_attr_destroy(&attributes);
    if (!running) free(j);
    return running;
}

void thread_join(thread t) { pthread_join(t, NULL); }

bool wake_open(wake_handle *w) { return (*w = eventfd(0, EFD_CLOEXEC | EFD_NONBLOCK)) >= 0; }
void wake_set(wake_handle w) {
    uint64_t one = 1;
    ssize_t written = write(w, &one, sizeof one);
    (void)written;
}
void wake_wait(wake_handle w, int64_t milliseconds) {
    struct pollfd ending = {.fd = w, .events = POLLIN};
    poll(&ending, 1, (int)milliseconds);
}
void wake_close(wake_handle w) { close(w); }

static int64_t clock_ms(clockid_t clock) {
    struct timespec t;
    clock_gettime(clock, &t);
    return (int64_t)t.tv_sec * 1000 + t.tv_nsec / 1000000;
}
int64_t now_ms(void) { return clock_ms(CLOCK_REALTIME); }
int64_t monotonic_ms(void) { return clock_ms(CLOCK_MONOTONIC); }
int process_id(void) { return (int)getpid(); }

static void (*ending)(void), (*forked)(void);
static void once(void) {
    pthread_atfork(NULL, NULL, forked);
    atexit(ending);
}
void at_end(void (*end)(void), void (*in_child)(void)) {
    static pthread_once_t prepared = PTHREAD_ONCE_INIT;
    ending = end, forked = in_child;
    pthread_once(&prepared, once);
}

void wipe(char *secret, size_t length) { explicit_bzero(secret, length); }

char *environment(const char *name) {
    const char *value = getenv(name);
    return value ? strdup(value) : NULL;
}

void machine_name(char *out, size_t size) {
    *out = '\0';
    gethostname(out, size - 1);
    out[size - 1] = '\0';
}

char *directory_of(const char *path) {
    struct stat found;
    if (stat(path, &found) != 0 || !S_ISDIR(found.st_mode)) return NULL;
    /* An absolute one stays as it was given: a link to the current release may be switched later. */
    return *path == '/' ? strdup(path) : realpath(path, NULL);
}

void describe_system(char *out, size_t size) {
    struct utsname machine;
    const char *hardware = uname(&machine) == 0 ? machine.machine : "unknown";
#ifdef __GLIBC__
    snprintf(out, size, "linux %.20s, glibc %.20s", hardware, gnu_get_libc_version());
#else
    snprintf(out, size, "linux %.20s", hardware);
#endif
}

/* SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0 */
/* When the application started, and which of its processes reports (docs/88 §4). */
#define _GNU_SOURCE
#include <errno.h>
#include <fcntl.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <sys/stat.h>
#include <time.h>
#include <unistd.h>

#include "internal.h"

static int64_t since_boot_ms(void) {
    struct timespec t;
    clock_gettime(CLOCK_BOOTTIME, &t);
    return (int64_t)t.tv_sec * 1000 + t.tv_nsec / 1000000;
}

typedef struct process {
    int pid, parent;
    unsigned flags;
    unsigned long long started;
    char name[32];
} process;

/** /proc/<pid>/stat, which every user may read. */
static bool read_process(int pid, process *p) {
    char path[32], line[1024];
    snprintf(path, sizeof path, "/proc/%d/stat", pid);
    int fd = open(path, O_RDONLY | O_CLOEXEC);
    ssize_t n = fd < 0 ? -1 : read(fd, line, sizeof line - 1);
    if (fd >= 0) close(fd);
    if (n <= 0) return false;
    line[n] = '\0';
    char *open_ = strchr(line, '('), *close_ = strrchr(line, ')');
    if (!open_ || !close_) return false;
    *p = (process){.pid = pid};
    snprintf(p->name, sizeof p->name, "%.*s", (int)(close_ - open_ - 1), open_ + 1);
    /* After the name: state, ppid, pgrp, session, tty, tpgid, flags, 12 more, starttime. */
    return sscanf(close_ + 1, " %*c %d %*d %*d %*d %*d %u %*u %*u %*u %*u %*u %*u %*d %*d %*d %*d %*d %*d %llu", &p->parent, &p->flags, &p->started) == 3;
}

/** Whether a process runs the same executable: 1, 0, or -1 when this user may not know. */
static int same_executable(const process *me, const process *other) {
    char path[32];
    struct stat mine, theirs;
    snprintf(path, sizeof path, "/proc/%d/exe", other->pid);
    if (stat("/proc/self/exe", &mine) != 0) return -1;
    if (stat(path, &theirs) == 0) return mine.st_dev == theirs.st_dev && mine.st_ino == theirs.st_ino;
    if (errno != EACCES && errno != EPERM) return 0;
    /* A server that gave up its rights in its workers: the name is still there to compare. */
    return strcmp(me->name, other->name) == 0 ? 1 : -1;
}

/* Linux marks a process that was forked and has run no other program since (PF_FORKNOEXEC). */
#define FORKED_ONLY 0x40u

/**
 * A worker that reported its own start would look like a restart of everything, while older workers may still run the old
 * code. So the start is the one of the first process that ran this executable and forked the others.
 */
void read_start_times(start_times *t) {
    process me, first;
    long ticks = sysconf(_SC_CLK_TCK);
    int64_t booted = now_ms() - since_boot_ms();
    if (!read_process(getpid(), &me) || ticks <= 0) {
        t->application = 0;
        t->own = booted;
        snprintf(t->key, sizeof t->key, "%d", (int)getpid());
        return;
    }
    first = me;
    bool certain = true;
    while (first.flags & FORKED_ONLY && first.parent > 0) {
        process parent;
        if (!read_process(first.parent, &parent)) break;
        int same = same_executable(&me, &parent);
        if (same == 0) break;
        first = parent;
        if (same < 0) {
            certain = false;
            break;
        }
    }
    t->own = booted + (int64_t)(me.started * 1000 / (unsigned long long)ticks);
    t->application = certain ? booted + (int64_t)(first.started * 1000 / (unsigned long long)ticks) : 0;
    snprintf(t->key, sizeof t->key, "%d/%llu", first.pid, first.started);
}

/**
 * Workers of one server run the same code, and one event says the same as eight. Those that see the same code share a
 * lock, and only the one that holds it reports. The system frees it when that process ends. A lock of this kind is not
 * inherited over fork().
 */
bool turn_take(turn *t, const char *key) {
    if (t->fd >= 0 && strcmp(t->key, key) == 0) return true;
    turn_give_up(t);
    const char *temporary = getenv("TMPDIR");
    if (!temporary || *temporary != '/') temporary = "/tmp";
    char folder[128];
    struct stat found;
    int length = snprintf(folder, sizeof folder, "%s/aftory-collector-%u", temporary, (unsigned)geteuid());
    if (length < 0 || (size_t)length >= sizeof folder) return true;
    if (mkdir(folder, 0700) != 0 && errno != EEXIST) return true;
    /* In a directory everybody can write to, somebody else may have been first. */
    if (lstat(folder, &found) != 0 || !S_ISDIR(found.st_mode) || found.st_uid != geteuid() || (found.st_mode & 022) != 0) return true;
    length = snprintf(t->path, sizeof t->path, "%s/%.32s.lock", folder, key);
    if (length < 0 || (size_t)length >= sizeof t->path) return true;
    int fd = open(t->path, O_RDWR | O_CREAT | O_NOFOLLOW | O_CLOEXEC, 0600);
    if (fd < 0) return true;
    struct flock lock = {.l_type = F_WRLCK, .l_whence = SEEK_SET};
    if (fcntl(fd, F_SETLK, &lock) != 0) {
        bool taken = errno == EACCES || errno == EAGAIN;
        close(fd);
        return !taken;
    }
    t->fd = fd;
    snprintf(t->key, sizeof t->key, "%s", key);
    return true;
}

void turn_forget(turn *t) {
    if (t->fd >= 0) close(t->fd);
    t->fd = -1;
}

void turn_give_up(turn *t) {
    if (t->fd < 0) return;
    /* Whoever opened the file just before this gets a lock of its own: one event more, never a wrong one. */
    unlink(t->path);
    close(t->fd);
    t->fd = -1;
}

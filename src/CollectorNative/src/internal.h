/* SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0 */
/* What the parts of the collector share. Nothing here is exported. */
#ifndef AFTORY_INTERNAL_H
#define AFTORY_INTERNAL_H

#include <stdatomic.h>
#include <stdbool.h>
#include <stddef.h>
#include <stdint.h>
#include <sys/types.h>

#include "aftory_collector.h"

#define AFTORY_VERSION "0.1"
#define MAX_EVENT_BYTES (1024 * 1024)
#define MAX_ARTIFACTS 5000
#define DIGEST_SIZE 65

/* --- text.c: growing text, JSON and checks ------------------------------------------------------------------------- */

typedef struct text {
    char *data;
    size_t length, capacity;
    /** Out of memory: whatever was added since is missing. */
    bool failed;
} text;

void text_add(text *t, const char *data, size_t length);
void text_addf(text *t, const char *format, ...) __attribute__((format(printf, 2, 3)));
/** A JSON string, quotes included. */
void text_add_json(text *t, const char *value);
void text_free(text *t);

/** A name the contract accepts: UTF-8, no control characters, no slash or backslash, at most 260 bytes. */
bool valid_artifact_name(const char *name);
/** 2026-12-23T18:00:00.000Z; needs 32 bytes. */
void format_time(int64_t milliseconds, char *out);
/** Whether a receipt says "quarantined"; its reasons, safe for a log, go to `reasons`. Anything unreadable is false. */
bool receipt_quarantined(const char *json, size_t length, char *reasons, size_t size);

/* --- sha256.c ------------------------------------------------------------------------------------------------------- */

typedef struct sha256 {
    uint32_t state[8];
    uint64_t length;
    unsigned char block[64];
} sha256;

void sha256_init(sha256 *s);
void sha256_update(sha256 *s, const void *data, size_t length);
void sha256_hex(sha256 *s, char out[DIGEST_SIZE]);

/* --- settings.c ----------------------------------------------------------------------------------------------------- */

typedef struct settings {
    /** NULL when the collector may run, otherwise why not (docs/85 §2). */
    const char *disabled_reason;
    char *url, *origin, *token, *installation, *node, *claimed_release, *directory;
    int heartbeat, max_queued, timeout, max_retry_delay;
} settings;

void settings_read(settings *s, const aftory_collector_options *options);
void settings_free(settings *s);

/* --- files.c: what the release consists of, and what of it this process runs ---------------------------------------- */

/** How a file looks without reading it. The change time also moves when a file with an old date is put in place. */
typedef struct stamp {
    dev_t device;
    ino_t inode;
    off_t size;
    int64_t modified, changed;
} stamp;

typedef struct file {
    /** The real path, and the part of it after the last slash. */
    char *path;
    const char *name;
    stamp seen;
    /** Empty when it cannot be known what runs. */
    char digest[DIGEST_SIZE];
    bool loaded, changed, valid_name;
} file;

typedef struct release {
    char *root;
    file *files;
    size_t count, capacity;
} release;

typedef struct observer {
    const char *directory;
    /**
     * The start of this process, ms since 1970: a file written after it may not be what was loaded. A library that a worker
     * inherited is older, but then a new file has another inode, and one rewritten in place is what the worker runs.
     */
    int64_t started;
    int64_t last_look;
    bool looked;
    release release;
    const atomic_bool *stop;
    void (*note)(void *context, const char *message);
    void *note_context;
} observer;

typedef struct artifact {
    const char *name;
    /** Empty for none. */
    char digest[DIGEST_SIZE];
    bool loaded, changed;
} artifact;

/** Finds and reads every ELF executable and shared library under a directory. An error message, or NULL. */
const char *release_scan(release *r, const char *directory, const atomic_bool *stop);
void release_free(release *r);
/** One artifact for each name, ordered by name; to be freed. NULL when out of memory. */
artifact *release_artifacts(const release *r, size_t *count);

/** Looks at the process; the state is in `release`. An error message without paths, or NULL. */
const char *observer_look(observer *o);

/** Whether the code mapped here is the code in the file, compared byte by byte. */
bool same_code(const char *path, uintptr_t start, uintptr_t end, off_t offset);

/* --- process.c ------------------------------------------------------------------------------------------------------ */

typedef struct start_times {
    /** When the first process that ran this executable started, following fork(); 0 when that cannot be known. */
    int64_t application;
    int64_t own;
    /** The same for all processes of one application start. */
    char key[64];
} start_times;

int64_t now_ms(void);
void read_start_times(start_times *t);

/** One reporter among the processes that see the same code. */
typedef struct turn {
    int fd;
    char key[DIGEST_SIZE];
    char path[256];
} turn;

/** Whether this process reports for everybody with this key. True too where no lock can be had: twice is harmless. */
bool turn_take(turn *t, const char *key);
void turn_give_up(turn *t);

/* --- http.c --------------------------------------------------------------------------------------------------------- */

typedef enum { HTTP_ANSWERED, HTTP_TIMEOUT, HTTP_UNREACHABLE, HTTP_STOPPED } http_outcome;

typedef struct http_answer {
    int status;
    /** Seconds; -1 without a readable Retry-After. */
    long retry_after;
    /** The start of the body, at most 64 KiB. */
    text body;
    /** A constant text for HTTP_UNREACHABLE. */
    const char *problem;
} http_answer;

/** On the application's thread, before the collector's own thread runs. */
bool http_prepare(void);
/** `wake` is a descriptor that becomes readable when the collector has to end. */
http_outcome http_post(const settings *s, const char *body, size_t length, int wake, const atomic_bool *stop, http_answer *answer);

#endif

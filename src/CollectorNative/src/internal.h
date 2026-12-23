/* SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0 */
/* What the parts of the collector share. Nothing here is exported. */
#ifndef AFTORY_INTERNAL_H
#define AFTORY_INTERNAL_H

#include <stdbool.h>
#include <stddef.h>
#include <stdint.h>
#ifdef _WIN32
#define WIN32_LEAN_AND_MEAN
#define NOMINMAX
#include <windows.h>
#else
#include <pthread.h>
#include <stdatomic.h>
#include <sys/types.h>
#endif

#include "aftory_collector.h"

/* In a static library these names meet those of the application and of its other libraries. */
#define at_end aftory_at_end
#define describe_system aftory_describe_system
#define directory_of aftory_directory_of
#define environment aftory_environment
#define format_time aftory_format_time
#define http_post aftory_http_post
#define http_prepare aftory_http_prepare
#define is_stopped aftory_is_stopped
#define long_path aftory_long_path
#define machine_name aftory_machine_name
#define monotonic_ms aftory_monotonic_ms
#define mutex_lock aftory_mutex_lock
#define mutex_unlock aftory_mutex_unlock
#define now_ms aftory_now_ms
#define observer_look aftory_observer_look
#define process_id aftory_process_id
#define read_start_times aftory_read_start_times
#define receipt_quarantined aftory_receipt_quarantined
#define release_artifacts aftory_release_artifacts
#define release_free aftory_release_free
#define release_scan aftory_release_scan
#define same_code aftory_same_code
#define same_module aftory_same_module
#define set_stopped aftory_set_stopped
#define settings_free aftory_settings_free
#define settings_read aftory_settings_read
#define sha256_hex aftory_sha256_hex
#define sha256_init aftory_sha256_init
#define sha256_update aftory_sha256_update
#define text_add aftory_text_add
#define text_add_json aftory_text_add_json
#define text_addf aftory_text_addf
#define text_free aftory_text_free
#define thread_join aftory_thread_join
#define thread_start aftory_thread_start
#define to_utf8 aftory_to_utf8
#define to_wide aftory_to_wide
#define turn_forget aftory_turn_forget
#define turn_give_up aftory_turn_give_up
#define turn_take aftory_turn_take
#define valid_artifact_name aftory_valid_artifact_name
#define wake_close aftory_wake_close
#define wake_open aftory_wake_open
#define wake_set aftory_wake_set
#define wake_wait aftory_wake_wait
#define wipe aftory_wipe

#ifdef __GNUC__
#define PRINTF_LIKE(format_at, first) __attribute__((format(printf, format_at, first)))
#else
#define PRINTF_LIKE(format_at, first)
#endif

#define AFTORY_VERSION "0.1"
/** What the event says the application is written in; the crate for Rust sets it. */
#ifndef AFTORY_LANGUAGE
#define AFTORY_LANGUAGE "native"
#endif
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
void text_addf(text *t, const char *format, ...) PRINTF_LIKE(2, 3);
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

/* --- system.c, system_windows.c: what the systems do differently ------------------------------------------------------ */

#ifdef _WIN32
typedef volatile LONG stop_flag;
typedef SRWLOCK mutex;
typedef HANDLE thread, wake_handle;
#define MUTEX_INITIAL SRWLOCK_INIT
#define NO_WAKE NULL
#else
typedef atomic_bool stop_flag;
typedef pthread_mutex_t mutex;
typedef pthread_t thread;
/** A descriptor that becomes readable. */
typedef int wake_handle;
#define MUTEX_INITIAL PTHREAD_MUTEX_INITIALIZER
#define NO_WAKE (-1)
#endif

/** NULL is never stopped. */
bool is_stopped(const stop_flag *stop);
void set_stopped(stop_flag *stop);
void mutex_lock(mutex *m);
void mutex_unlock(mutex *m);
/** The collector's thread: behind those of the application, and without their signals. */
bool thread_start(thread *t, void (*run)(void *context), void *context);
void thread_join(thread t);

/** What ends a wait of the collector's thread. */
bool wake_open(wake_handle *w);
void wake_set(wake_handle w);
void wake_wait(wake_handle w, int64_t milliseconds);
void wake_close(wake_handle w);

int64_t now_ms(void);
int64_t monotonic_ms(void);
int process_id(void);
/** Once in a process: `end` before it ends, `in_child` in a child after fork(). */
void at_end(void (*end)(void), void (*in_child)(void));
void wipe(char *secret, size_t length);
/** A copy to be freed, or NULL. */
char *environment(const char *name);
void machine_name(char *out, size_t size);
/** The absolute path of a directory, to be freed; NULL when it is none. */
char *directory_of(const char *path);
/** For example "linux x86_64, glibc 2.39". */
void describe_system(char *out, size_t size);
#ifdef _WIN32
/** Between UTF-8, which the collector speaks, and what Windows does. To be freed; NULL for what is not valid text. */
wchar_t *to_wide(const char *utf8);
char *to_utf8(const wchar_t *wide);
/** An absolute path, C:\shop\shop.exe, as Windows takes it when it is longer than 260 characters. To be freed. */
wchar_t *long_path(const wchar_t *path);
#endif

/* --- files.c, files_windows.c: what the release consists of, and what of it this process runs ----------------------------- */

#ifdef _WIN32
typedef wchar_t path_char;
#else
typedef char path_char;
#endif

/** How a file looks without reading it. The change time also moves when a file with an old date is put in place. */
typedef struct stamp {
#ifdef _WIN32
    uint64_t device;
    unsigned char id[16];
    int64_t size;
#else
    dev_t device;
    ino_t inode;
    off_t size;
#endif
    int64_t modified, changed;
} stamp;

typedef struct file {
    /** The real path, and its last part. On Windows the path of the kernel, \Device\HarddiskVolume3\..., and the name a copy. */
    path_char *path;
#ifdef _WIN32
    char *name;
#else
    const char *name;
#endif
    stamp seen;
    /** Empty when it cannot be known what runs. */
    char digest[DIGEST_SIZE];
    bool loaded, changed, valid_name;
} file;

typedef struct release {
    path_char *root;
    file *files;
    size_t count, capacity;
} release;

typedef struct observer {
    /** NULL when the release is the running executable and nothing else. */
    const char *directory;
    /**
     * The start of this process, ms since 1970: a file written after it may not be what was loaded. A library that a worker
     * inherited is older, but then a new file has another inode, and one rewritten in place is what the worker runs.
     */
    int64_t started;
    int64_t last_look;
    bool looked;
    release release;
    const stop_flag *stop;
    void (*note)(void *context, const char *message);
    void *note_context;
} observer;

typedef struct artifact {
    const char *name;
    /** Empty for none. */
    char digest[DIGEST_SIZE];
    bool loaded, changed;
} artifact;

/** Finds and reads every executable and shared library under a directory, or nothing yet for NULL. An error message, or NULL. */
const char *release_scan(release *r, const char *directory, const stop_flag *stop);
void release_free(release *r);

/** Looks at the process; the state is in `release`. An error message without paths, or NULL. */
const char *observer_look(observer *o);

#ifdef _WIN32
/** Whether the module at this address was loaded from this very file, whatever it is called now. `file` was opened for reading. */
bool same_module(const void *module, HANDLE file);
#else
/** Whether the code mapped here is the code in the file, compared byte by byte. */
bool same_code(const char *path, uintptr_t start, uintptr_t end, off_t offset);
#endif

/* --- artifacts.c ----------------------------------------------------------------------------------------------------- */

/** One artifact for each name, ordered by name; to be freed. NULL when out of memory. */
artifact *release_artifacts(const release *r, size_t *count);

/* --- process.c, process_windows.c ------------------------------------------------------------------------------------- */

typedef struct start_times {
    /** When the first process that ran this executable started, following its workers back; 0 when that cannot be known. */
    int64_t application;
    int64_t own;
    /** The same for all processes of one application start. */
    char key[64];
} start_times;

void read_start_times(start_times *t);

/** One reporter among the processes that see the same code. */
typedef struct turn {
#ifdef _WIN32
    HANDLE handle;
#else
    int fd;
    char path[256];
#endif
    char key[DIGEST_SIZE];
} turn;
#ifdef _WIN32
#define NO_TURN {0}
#else
#define NO_TURN {.fd = -1}
/** In a child after fork(): the turn stays with the parent. */
void turn_forget(turn *t);
#endif

/** Whether this process reports for everybody with this key. True too where no lock can be had: twice is harmless. */
bool turn_take(turn *t, const char *key);
void turn_give_up(turn *t);

/* --- http.c, http_windows.c ------------------------------------------------------------------------------------------- */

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
http_outcome http_post(const settings *s, const char *body, size_t length, wake_handle wake, const stop_flag *stop, http_answer *answer);

#endif

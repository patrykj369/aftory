/* SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0 */
/*
 * The Aftory Collector SDK for C and C++, on Linux and Windows (PSCP-108, PSCP-111, docs/88).
 *
 *   aftory_collector_options options = AFTORY_COLLECTOR_OPTIONS_INIT;
 *   options.enabled = 1;
 *   options.endpoint = "https://aftory.customer.example";
 *   options.installation_external_id = "hospital-north-prod";
 *   options.application_directory = "/opt/shop";
 *   aftory_collector_start(&options);
 *
 * It observes its own process at start-up and on a heartbeat and pushes each observation to the operator's Aftory. It
 * opens no port, works on one thread of its own, and nothing it does can block or fail the application.
 *
 * Texts are UTF-8, on Windows too. The options are copied; they need not outlive start().
 */
#ifndef AFTORY_COLLECTOR_H
#define AFTORY_COLLECTOR_H

#include <stddef.h>
#include <stdint.h>

#if defined(_WIN32) && defined(AFTORY_COLLECTOR_EXPORTS)
#define AFTORY_COLLECTOR_API __declspec(dllexport)
#elif defined(_WIN32) && defined(AFTORY_COLLECTOR_DLL)
/* Define AFTORY_COLLECTOR_DLL when you link to the DLL without CMake. */
#define AFTORY_COLLECTOR_API __declspec(dllimport)
#elif defined(__GNUC__) && !defined(_WIN32)
#define AFTORY_COLLECTOR_API __attribute__((visibility("default")))
#else
#define AFTORY_COLLECTOR_API
#endif

#ifdef __cplusplus
extern "C" {
#endif

#define AFTORY_COLLECTOR_METHOD "collector-sdk-native-v1"

/** Levels of log messages. */
enum { AFTORY_COLLECTOR_LOG_INFO = 0, AFTORY_COLLECTOR_LOG_WARNING = 1 };

/** Called from the collector's thread, or from start(). The message holds neither the token nor a path. */
typedef void (*aftory_collector_log)(int level, const char *message, void *context);

/** Start from AFTORY_COLLECTOR_OPTIONS_INIT. A text that is NULL and a number that is 0 mean the default. */
typedef struct aftory_collector_options {
    size_t size;
    /** Nothing is sent without it. AFTORY_COLLECTOR_DISABLED=true on the machine wins over it. */
    int enabled;
    /** Address of the customer's Aftory: https, or http to this machine. The token comes from AFTORY_COLLECTOR_TOKEN only. */
    const char *endpoint;
    const char *installation_external_id;
    /** Default: the name of the machine, in lower case. */
    const char *node_external_id;
    /** Only a claim; Aftory never recognises a release by it. */
    const char *claimed_release_external_id;
    /** The directory that ships, with the executable and its libraries. NULL when the release is the executable alone. */
    const char *application_directory;
    /** Seconds between observations, 10 to 86400. Default 900. */
    int heartbeat_interval;
    /** Default 10. */
    int max_queued_events;
    /** Seconds. Default 10. */
    int request_timeout;
    /** Seconds. Default 300. */
    int max_retry_delay;
    /** Default: warnings go to standard error. */
    aftory_collector_log log;
    void *log_context;
} aftory_collector_options;

#define AFTORY_COLLECTOR_OPTIONS_INIT { sizeof(aftory_collector_options), 0, NULL, NULL, NULL, NULL, NULL, 0, 0, 0, 0, NULL, NULL }

/** What the collector did last, for the application's own health page. Times are milliseconds since 1970, 0 for never. */
typedef struct aftory_collector_state {
    int enabled;
    /** A constant text, or NULL. */
    const char *disabled_reason;
    int64_t last_observed_at;
    int64_t last_delivered_at;
    /** A constant text, or NULL. */
    const char *last_failure;
    int64_t last_failure_at;
    int consecutive_failures;
    int queued;
    int dropped;
    /** Another process of this application runs the same code and reports it. */
    int standby;
} aftory_collector_state;

/**
 * Starts the collector of this process and returns whether it is on. While it is on, another call changes nothing. In a
 * program that becomes a daemon or forks workers, call it afterwards, in each process: threads do not survive fork().
 */
AFTORY_COLLECTOR_API int aftory_collector_start(const aftory_collector_options *options);

AFTORY_COLLECTOR_API void aftory_collector_status(aftory_collector_state *state);

/** Ends the reports of this process. Not needed at exit. */
AFTORY_COLLECTOR_API void aftory_collector_stop(void);

#ifdef __cplusplus
}
#endif

#endif

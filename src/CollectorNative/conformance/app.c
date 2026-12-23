/* SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0 */
/* The application the conformance kit talks to (PSCP-108, docs/85 §4): conformance-app [name=value]... */
#define _GNU_SOURCE
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <time.h>

#include "aftory_collector.h"

#ifdef _WIN32
#define gmtime_r(seconds, utc) gmtime_s(utc, seconds)
#endif

int conformance_ready(void);

static const char *word(const char *value) {
    static char quoted[4][64];
    static int n;
    char *out = quoted[n++ % 4];
    if (value) snprintf(out, sizeof quoted[0], "\"%s\"", value);
    else strcpy(out, "null");
    return out;
}

static const char *moment(int64_t ms) {
    static char texts[4][40];
    static int n;
    char *out = texts[n++ % 4];
    time_t seconds = (time_t)(ms / 1000);
    struct tm utc;
    if (ms == 0) return strcpy(out, "null");
    gmtime_r(&seconds, &utc);
    size_t length = strftime(out, 40, "\"%Y-%m-%dT%H:%M:%S", &utc);
    snprintf(out + length, 40 - length, ".%03dZ\"", (int)(ms % 1000));
    return out;
}

int main(int argc, char **argv) {
    aftory_collector_options o = AFTORY_COLLECTOR_OPTIONS_INIT;
    for (int i = 1; i < argc; i++) {
        char *value = strchr(argv[i], '=');
        if (!value) return 2;
        *value++ = '\0';
        const char *name = argv[i];
        if (strcmp(name, "enabled") == 0) o.enabled = strcmp(value, "true") == 0;
        else if (strcmp(name, "endpoint") == 0) o.endpoint = value;
        else if (strcmp(name, "installation") == 0) o.installation_external_id = value;
        else if (strcmp(name, "node") == 0) o.node_external_id = value;
        else if (strcmp(name, "claimed") == 0) o.claimed_release_external_id = value;
        else if (strcmp(name, "directory") == 0) o.application_directory = value;
        else if (strcmp(name, "heartbeat") == 0) o.heartbeat_interval = atoi(value);
        else if (strcmp(name, "queue") == 0) o.max_queued_events = atoi(value);
        else if (strcmp(name, "timeout") == 0) o.request_timeout = atoi(value);
        else if (strcmp(name, "retry") == 0) o.max_retry_delay = atoi(value);
        else return 2;
    }
    aftory_collector_start(&o);
    printf("{\"ready\":%s}\n", conformance_ready() ? "true" : "false");
    fflush(stdout);
    for (char line[64]; fgets(line, sizeof line, stdin) && strcmp(line, "stop\n") != 0;) {
        if (strcmp(line, "status\n") != 0) continue;
        aftory_collector_state s;
        aftory_collector_status(&s);
        printf("{\"status\":{\"enabled\":%s,\"disabledReason\":%s,\"lastObservedAt\":%s,\"lastDeliveredAt\":%s,\"lastFailure\":%s,\"lastFailureAt\":%s,"
               "\"consecutiveFailures\":%d,\"queued\":%d,\"dropped\":%d}}\n",
               s.enabled ? "true" : "false", word(s.disabled_reason), moment(s.last_observed_at), moment(s.last_delivered_at), word(s.last_failure),
               moment(s.last_failure_at), s.consecutive_failures, s.queued, s.dropped);
        fflush(stdout);
    }
    return 0;
}

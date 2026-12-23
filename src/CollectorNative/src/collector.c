/* SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0 */
/* Observes on a heartbeat and delivers (docs/85 §3), on one thread that the application never waits for. */
#include <stdarg.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>

#include "internal.h"

typedef struct collector {
    settings settings;
    aftory_collector_log log;
    void *log_context;
    thread thread;
    bool running;
    wake_handle wake;
    stop_flag stop;
    observer observer;
    start_times started;
    turn turn;
    char runtime[100];
    char **queue;
    unsigned random;
} collector;

/** Guards `state` and `current`; held for moments only. */
static mutex lock = MUTEX_INITIAL;
/** One start or stop at a time. */
static mutex changing = MUTEX_INITIAL;
static aftory_collector_state state;
static collector *current;

/* --- Log and status ------------------------------------------------------------------------------------------------- */

static void say(const collector *c, int level, const char *format, ...) PRINTF_LIKE(3, 4);
static void say(const collector *c, int level, const char *format, ...) {
    char message[512];
    va_list args;
    va_start(args, format);
    vsnprintf(message, sizeof message, format, args);
    va_end(args);
    if (c->log) c->log(level, message, c->log_context);
    else if (level == AFTORY_COLLECTOR_LOG_WARNING) fprintf(stderr, "Aftory collector: %s\n", message);
}

static void on_note(void *context, const char *message) { say(context, AFTORY_COLLECTOR_LOG_WARNING, "%s", message); }

static void failed(const collector *c, const char *code, int level, const char *message) {
    mutex_lock(&lock);
    state.last_failure = code;
    state.last_failure_at = now_ms();
    state.consecutive_failures++;
    mutex_unlock(&lock);
    say(c, level, "%s [%s]", message, code);
}

/** With the lock held. */
static void drop_oldest(collector *c) {
    free(c->queue[0]);
    memmove(c->queue, c->queue + 1, (size_t)(--state.queued) * sizeof *c->queue);
    c->queue[state.queued] = NULL;
}

static int queued(void) {
    mutex_lock(&lock);
    int n = state.queued;
    mutex_unlock(&lock);
    return n;
}

/* --- Observation ---------------------------------------------------------------------------------------------------- */

static void digest_text(const text *t, char out[DIGEST_SIZE]) {
    sha256 sha;
    sha256_init(&sha);
    if (t->data) sha256_update(&sha, t->data, t->length);
    sha256_hex(&sha, out);
}

/** The same for processes that would say the same. Which files are loaded differs between them and does not count. */
static void same_view(const collector *c, const artifact *all, size_t count, char out[DIGEST_SIZE]) {
    const settings *s = &c->settings;
    text t = {0};
    text_addf(&t, "%s\n%s\n%s\n%s\n%s\n%s\n", s->url, s->installation, s->node, s->directory ? s->directory : "", s->claimed_release ? s->claimed_release : "", c->started.key);
    for (size_t i = 0; i < count; i++) text_addf(&t, "%s\n%s\n%d\n", all[i].name, all[i].digest, all[i].changed);
    digest_text(&t, out);
    text_free(&t);
}

static void write_event(const collector *c, const artifact *all, size_t count, int64_t now, text *event) {
    const settings *s = &c->settings;
    char id[DIGEST_SIZE], observed[32], started[32];
    text event_id = {0};
    text_addf(&event_id, "native-%s-%lld-%lld-%d", s->node, (long long)c->started.application, (long long)now, process_id());
    if (event_id.length > 128) {
        digest_text(&event_id, id);
        text_free(&event_id);
        text_addf(&event_id, "native-%.40s", id);
    }
    format_time(now, observed);
    text_addf(event, "{\"schemaVersion\":1,\"eventId\":\"%s\",\"kind\":\"runtime\",\"installationExternalId\":\"%s\",\"nodeExternalId\":\"%s\",\"observedAt\":\"%s\",",
              event_id.data ? event_id.data : "", s->installation, s->node, observed);
    if (c->started.application > 0) {
        /* The clock may have been set back since the start. */
        format_time(c->started.application < now ? c->started.application : now, started);
        text_addf(event, "\"processStartedAt\":\"%s\",", started);
    }
    text_addf(event, "\"method\":\"%s\",\"runtime\":", AFTORY_COLLECTOR_METHOD);
    text_add_json(event, c->runtime);
    if (s->claimed_release) text_addf(event, ",\"claimedReleaseExternalId\":\"%s\"", s->claimed_release);
    text_addf(event, ",\"artifacts\":[");
    for (size_t i = 0; i < count; i++) {
        const artifact *a = &all[i];
        text_addf(event, "%s{\"name\":", i ? "," : "");
        text_add_json(event, a->name);
        text_addf(event, ",\"algorithm\":\"sha256\",\"digest\":");
        if (a->digest[0]) text_add_json(event, a->digest);
        else text_addf(event, "null");
        text_addf(event, ",\"diskChangedSinceStartup\":%s%s}", a->changed ? "true" : "false", a->loaded ? "" : ",\"loaded\":false");
    }
    text_addf(event, "]}");
    event->failed |= event_id.failed;
    text_free(&event_id);
}

/** Looks at the process once and queues the event, unless there is nothing to send or another process sends it. */
static void observe(collector *c) {
    char problem[256], key[DIGEST_SIZE];
    const char *why = observer_look(&c->observer);
    size_t count = 0;
    artifact *all = why ? NULL : release_artifacts(&c->observer.release, &count);
    if (is_stopped(&c->stop)) {
        free(all);
        return;
    }
    if (!all) {
        /* No event: Aftory keeps what it knew and freshness shows the gap. */
        snprintf(problem, sizeof problem, "the process could not be observed: %s", why ? why : "out of memory");
        failed(c, "not_observed", AFTORY_COLLECTOR_LOG_WARNING, problem);
        return;
    }
    int64_t now = now_ms();
    same_view(c, all, count, key);
    bool mine = turn_take(&c->turn, key);
    mutex_lock(&lock);
    state.last_observed_at = now;
    state.standby = !mine;
    mutex_unlock(&lock);
    text event = {0};
    if (mine) write_event(c, all, count, now, &event);
    free(all);
    if (!mine) return;
    if (event.failed || event.length > MAX_EVENT_BYTES || count > MAX_ARTIFACTS) {
        failed(c, event.failed ? "not_observed" : "too_large", AFTORY_COLLECTOR_LOG_WARNING,
               event.failed ? "the process could not be observed: out of memory" : "the observation is larger than the event limit and was not sent");
        text_free(&event);
        return;
    }
    mutex_lock(&lock);
    if (state.queued == c->settings.max_queued) {
        drop_oldest(c);
        state.dropped++;
    }
    c->queue[state.queued++] = event.data;
    mutex_unlock(&lock);
}

/* --- Delivery ------------------------------------------------------------------------------------------------------- */

/** 2 s, 4 s, 8 s ... up to the maximum, give or take 20%. In milliseconds. */
static int64_t backoff(collector *c) {
    mutex_lock(&lock);
    int failures = state.consecutive_failures;
    mutex_unlock(&lock);
    int64_t seconds = (int64_t)1 << (failures < 1 ? 1 : failures > 20 ? 20 : failures);
    if (seconds > c->settings.max_retry_delay) seconds = c->settings.max_retry_delay;
    c->random = c->random * 1103515245u + 12345u;
    return seconds * (800 + (int64_t)(c->random >> 16) % 401);
}

/** Sends what is queued, oldest first. How long to wait before trying again (ms); -1 when there is nothing to retry. */
static int64_t deliver(collector *c) {
    while (queued() > 0 && !is_stopped(&c->stop)) {
        http_answer answer;
        char message[256], reasons[1100];
        int64_t retry = -1;
        bool delivered = false;
        http_outcome outcome = http_post(&c->settings, c->queue[0], strlen(c->queue[0]), c->wake, &c->stop, &answer);
        int status = answer.status;
        if (outcome == HTTP_STOPPED) {
            text_free(&answer.body);
            return -1;
        }
        if (outcome == HTTP_TIMEOUT) {
            failed(c, "timeout", AFTORY_COLLECTOR_LOG_INFO, "Aftory did not answer in time");
            retry = backoff(c);
        } else if (outcome == HTTP_UNREACHABLE) {
            snprintf(message, sizeof message, "Aftory could not be reached: %s", answer.problem);
            failed(c, "unreachable", AFTORY_COLLECTOR_LOG_INFO, message);
            retry = backoff(c);
        } else if (status == 200 || status == 201 || status == 202) {
            delivered = true;
            mutex_lock(&lock);
            state.last_delivered_at = now_ms();
            state.last_failure = NULL;
            state.consecutive_failures = 0;
            mutex_unlock(&lock);
            /* Accepted, but it does not count: the log says why, so that the vendor can fix the identity. */
            if (receipt_quarantined(answer.body.data, answer.body.length, reasons, sizeof reasons)) {
                say(c, AFTORY_COLLECTOR_LOG_WARNING, "Aftory quarantined the observation of node %s: %.300s", c->settings.node, reasons);
            }
        } else if (status == 429) {
            failed(c, "rate_limited", AFTORY_COLLECTOR_LOG_INFO, "Aftory asked to slow down");
            long most = c->settings.max_retry_delay;
            retry = answer.retry_after < 0 ? backoff(c) : (answer.retry_after < most ? answer.retry_after : most) * 1000;
        } else if (status >= 500) {
            snprintf(message, sizeof message, "Aftory answered %d", status);
            failed(c, "server_error", AFTORY_COLLECTOR_LOG_INFO, message);
            retry = backoff(c);
        } else {
            snprintf(message, sizeof message, "Aftory refused the observation (%d); it is not sent again", status);
            failed(c, status == 401 ? "unauthorized" : status == 403 ? "forbidden" : "rejected", AFTORY_COLLECTOR_LOG_WARNING, message);
        }
        text_free(&answer.body);
        if (retry >= 0) return retry;
        mutex_lock(&lock);
        drop_oldest(c);
        if (!delivered) state.dropped++;
        mutex_unlock(&lock);
    }
    return -1;
}

static void run(void *context) {
    collector *c = context;
    say(c, AFTORY_COLLECTOR_LOG_INFO, "reports node %s of installation %s to %s every %d s", c->settings.node, c->settings.installation, c->settings.origin,
        c->settings.heartbeat);
    int64_t next = monotonic_ms();
    while (!is_stopped(&c->stop)) {
        if (monotonic_ms() >= next) {
            next = monotonic_ms() + c->settings.heartbeat * 1000LL;
            observe(c);
        }
        int64_t retry = deliver(c), wait = next - monotonic_ms();
        if (retry >= 0 && retry < wait) wait = retry;
        if (wait > 0 && !is_stopped(&c->stop)) wake_wait(c->wake, wait);
    }
}

/* --- Start and stop ------------------------------------------------------------------------------------------------- */

static void discard(collector *c) {
    if (c->wake != NO_WAKE) wake_close(c->wake);
    for (int i = 0; c->queue && i < c->settings.max_queued; i++) free(c->queue[i]);
    free(c->queue);
    turn_give_up(&c->turn);
    release_free(&c->observer.release);
    if (c->settings.token) wipe(c->settings.token, strlen(c->settings.token));
    settings_free(&c->settings);
    free(c);
}

static void end(void) {
    mutex_lock(&changing);
    collector *c = current;
    if (c && c->running) {
        set_stopped(&c->stop);
        wake_set(c->wake);
        thread_join(c->thread);
    }
    mutex_lock(&lock);
    current = NULL;
    state.enabled = 0;
    state.queued = 0;
    mutex_unlock(&lock);
    if (c) discard(c);
    mutex_unlock(&changing);
}

#ifndef _WIN32
/** A forked child has no collector: its thread stayed with the parent. What belonged to it is left alone. */
static void in_child(void) {
    lock = (mutex)MUTEX_INITIAL;
    changing = (mutex)MUTEX_INITIAL;
    if (current) {
        if (current->wake != NO_WAKE) wake_close(current->wake);
        turn_forget(&current->turn);
    }
    current = NULL;
    state = (aftory_collector_state){.disabled_reason = "not_enabled"};
}
#else
#define in_child NULL
#endif

static const char *launch(collector *c) {
    c->queue = calloc((size_t)c->settings.max_queued, sizeof *c->queue);
    if (!c->queue || !wake_open(&c->wake) || !http_prepare()) return "setting_invalid";
    /* After libcurl was prepared, so it runs before what libcurl and its TLS library do at the end. */
    at_end(end, in_child);
    snprintf(c->runtime, sizeof c->runtime, "%s ", AFTORY_LANGUAGE);
    describe_system(c->runtime + strlen(c->runtime), sizeof c->runtime - strlen(c->runtime));
    read_start_times(&c->started);
    c->random = (unsigned)now_ms() ^ (unsigned)process_id();
    c->observer = (observer){.directory = c->settings.directory, .started = c->started.own, .stop = &c->stop, .note = on_note, .note_context = c};
    c->running = thread_start(&c->thread, run, c);
    return c->running ? NULL : "setting_invalid";
}

int aftory_collector_start(const aftory_collector_options *options) {
    mutex_lock(&changing);
    if (current) {
        mutex_unlock(&changing);
        return 1;
    }
    const char *reason = "setting_invalid";
    collector *c = calloc(1, sizeof *c);
    if (c) {
        c->wake = NO_WAKE;
        c->turn = (turn)NO_TURN;
        settings_read(&c->settings, options);
        reason = c->settings.disabled_reason;
        if (options && options->size >= sizeof *options) c->log = options->log, c->log_context = options->log_context;
        mutex_lock(&lock);
        state = (aftory_collector_state){.enabled = !reason, .disabled_reason = reason};
        mutex_unlock(&lock);
        if (!reason) reason = launch(c);
        /* Not asking for it, or asking it not to run, is no problem to report. */
        if (reason) say(c, strcmp(reason, "not_enabled") == 0 || strcmp(reason, "opted_out") == 0 ? AFTORY_COLLECTOR_LOG_INFO : AFTORY_COLLECTOR_LOG_WARNING, "off (%s)", reason);
    }
    mutex_lock(&lock);
    if (reason) state = (aftory_collector_state){.disabled_reason = reason};
    else current = c;
    mutex_unlock(&lock);
    if (reason && c) discard(c);
    mutex_unlock(&changing);
    return !reason;
}

void aftory_collector_status(aftory_collector_state *out) {
    if (!out) return;
    mutex_lock(&lock);
    *out = state;
    mutex_unlock(&lock);
    if (!out->enabled && !out->disabled_reason) out->disabled_reason = "not_enabled";
}

void aftory_collector_stop(void) { end(); }

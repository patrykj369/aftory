/* SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0 */
/* The delivery of the library in C, done by src/http.rs. Only plain values pass between the two languages. */
#include "internal.h"

/** The outcome in the order of http_outcome. The body is given to `keep`, once at most. */
int aftory_rust_post(const char *url, const char *token, uint32_t timeout_seconds, const char *event, size_t length, const stop_flag *stop,
                     int *status, long *retry_after, const char **problem, void (*keep)(void *context, const char *data, size_t length), void *context);

bool http_prepare(void) { return true; }

static void keep(void *context, const char *data, size_t length) { text_add(context, data, length); }

http_outcome http_post(const settings *s, const char *body, size_t length, wake_handle wake, const stop_flag *stop, http_answer *answer) {
    (void)wake;
    *answer = (http_answer){.retry_after = -1};
    return (http_outcome)aftory_rust_post(s->url, s->token, (uint32_t)s->timeout, body, length, stop, &answer->status, &answer->retry_after, &answer->problem, keep,
                                          &answer->body);
}

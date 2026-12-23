/* SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0 */
/* Delivery over libcurl: no redirects, no proxy, no cookies, and it ends at once when the application does. */
#define _DEFAULT_SOURCE
#include <curl/curl.h>
#include <fcntl.h>
#include <stdlib.h>
#include <string.h>
#include <strings.h>

#include "internal.h"

#define MAX_ANSWER 65536

bool http_prepare(void) { return curl_global_init(CURL_GLOBAL_DEFAULT) == CURLE_OK; }

static size_t on_body(char *data, size_t size, size_t count, void *context) {
    text *body = context;
    size_t length = size * count, room = MAX_ANSWER - body->length;
    text_add(body, data, length < room ? length : room);
    /* Less than was given ends the transfer: nobody needs the rest. */
    return length < room ? length : 0;
}

static size_t on_header(char *data, size_t size, size_t count, void *context) {
    http_answer *answer = context;
    size_t length = size * count;
    if (length > 12 && strncasecmp(data, "retry-after:", 12) == 0) {
        char value[16] = "";
        size_t n = 0;
        for (size_t i = 12; i < length && data[i] != '\r' && data[i] != '\n'; i++) {
            if (data[i] == ' ' || data[i] == '\t') continue;
            /* A date is allowed too; the collector then uses its own pause. */
            if (data[i] < '0' || data[i] > '9' || n == 9) return length;
            value[n++] = data[i];
        }
        if (n > 0) answer->retry_after = atol(value);
    }
    return length;
}

static int on_socket(void *context, curl_socket_t socket, curlsocktype purpose) {
    (void)context, (void)purpose;
    fcntl(socket, F_SETFD, FD_CLOEXEC);
    return CURL_SOCKOPT_OK;
}

static bool configure(CURL *easy, const settings *s, const char *body, size_t length, struct curl_slist *headers, http_answer *answer) {
    CURLcode bad = CURLE_OK;
#define SET(option, value) if (bad == CURLE_OK) bad = curl_easy_setopt(easy, option, value)
    SET(CURLOPT_URL, s->url);
    SET(CURLOPT_POST, 1L);
    SET(CURLOPT_POSTFIELDSIZE_LARGE, (curl_off_t)length);
    SET(CURLOPT_POSTFIELDS, body);
    SET(CURLOPT_HTTPHEADER, headers);
    SET(CURLOPT_USERAGENT, "aftory-collector-native/" AFTORY_VERSION);
    SET(CURLOPT_FOLLOWLOCATION, 0L);
    /* Without this libcurl takes a proxy from the environment, and the token would pass through it. */
    SET(CURLOPT_PROXY, "");
    SET(CURLOPT_HTTP_VERSION, (long)CURL_HTTP_VERSION_1_1);
    SET(CURLOPT_SSLVERSION, (long)CURL_SSLVERSION_TLSv1_2);
    SET(CURLOPT_FORBID_REUSE, 1L);
    SET(CURLOPT_NOSIGNAL, 1L);
    SET(CURLOPT_TIMEOUT_MS, s->timeout * 1000L);
    SET(CURLOPT_WRITEFUNCTION, on_body);
    SET(CURLOPT_WRITEDATA, &answer->body);
    SET(CURLOPT_HEADERFUNCTION, on_header);
    SET(CURLOPT_HEADERDATA, answer);
    SET(CURLOPT_SOCKOPTFUNCTION, on_socket);
#if LIBCURL_VERSION_NUM >= 0x075500
    SET(CURLOPT_PROTOCOLS_STR, "http,https");
#else
    SET(CURLOPT_PROTOCOLS, (long)(CURLPROTO_HTTP | CURLPROTO_HTTPS));
#endif
#undef SET
#if LIBCURL_VERSION_NUM >= 0x075700
    /* Otherwise the end of the application would wait for a name that does not resolve. Not every build has it. */
    curl_easy_setopt(easy, CURLOPT_QUICK_EXIT, 1L);
#endif
    return bad == CURLE_OK;
}

http_outcome http_post(const settings *s, const char *body, size_t length, int wake, const atomic_bool *stop, http_answer *answer) {
    *answer = (http_answer){.retry_after = -1, .problem = "out of memory"};
    http_outcome outcome = HTTP_UNREACHABLE;
    CURL *easy = curl_easy_init();
    CURLM *multi = curl_multi_init();
    text token = {0};
    text_addf(&token, "Authorization: Bearer %s", s->token);
    struct curl_slist *headers = NULL, *more = NULL;
    /* The empty one: libcurl would ask the server first whether it wants a large body. */
    const char *const lines[] = {"Content-Type: application/json", "Expect:", token.failed ? NULL : token.data};
    bool ready = easy && multi;
    for (size_t i = 0; ready && i < sizeof lines / sizeof *lines; i++) {
        more = lines[i] ? curl_slist_append(headers, lines[i]) : NULL;
        if (more) headers = more;
        else ready = false;
    }
    if (ready && configure(easy, s, body, length, headers, answer) && curl_multi_add_handle(multi, easy) == CURLM_OK) {
        int running = 1;
        CURLMcode state = CURLM_OK;
        while (state == CURLM_OK && !atomic_load(stop)) {
            state = curl_multi_perform(multi, &running);
            if (state != CURLM_OK || running == 0) break;
            struct curl_waitfd ending = {.fd = wake, .events = CURL_WAIT_POLLIN};
            state = curl_multi_wait(multi, &ending, 1, 500, NULL);
        }
        int left;
        CURLMsg *message = curl_multi_info_read(multi, &left);
        long status = 0;
        curl_easy_getinfo(easy, CURLINFO_RESPONSE_CODE, &status);
        if (message && message->msg == CURLMSG_DONE) {
            CURLcode result = message->data.result;
            /* An answer that was cut off here, or by the server, still has its status. */
            bool answered = result == CURLE_OK || (status >= 200 && (result == CURLE_WRITE_ERROR || result == CURLE_PARTIAL_FILE));
            if (answered) outcome = HTTP_ANSWERED;
            else if (result == CURLE_OPERATION_TIMEDOUT) outcome = HTTP_TIMEOUT;
            else answer->problem = curl_easy_strerror(result);
            answer->status = (int)status;
        } else if (atomic_load(stop)) {
            outcome = HTTP_STOPPED;
        } else {
            answer->problem = curl_multi_strerror(state);
        }
        curl_multi_remove_handle(multi, easy);
    }
    curl_easy_cleanup(easy);
    curl_multi_cleanup(multi);
    curl_slist_free_all(headers);
    if (token.data) explicit_bzero(token.data, token.length);
    text_free(&token);
    return outcome;
}

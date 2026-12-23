/* SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0 */
/*
 * Delivery over WinHTTP, with the certificates of Windows: no redirects, no proxy, no cookies, and it ends at once when
 * the application does. For that it runs asynchronously: WinHTTP calls back when a step is done, the collector's thread
 * waits for that or for the end, and takes the next step.
 */
#include "internal.h"

#include <stdlib.h>
#include <string.h>
#include <winhttp.h>

#ifndef WINHTTP_FLAG_SECURE_PROTOCOL_TLS1_3
#define WINHTTP_FLAG_SECURE_PROTOCOL_TLS1_3 0x00002000
#endif
#define MAX_ANSWER 65536

/** What WinHTTP may still use after the collector gave up: freed by whoever lets go of it last. */
typedef struct exchange {
    volatile LONG holders;
    HANDLE step;
    /** Of the step that was done: ERROR_SUCCESS, and how much was read. */
    DWORD error, read;
    char *body;
    char chunk[8192];
} exchange;

bool http_prepare(void) { return true; }

static void let_go(exchange *x) {
    if (InterlockedDecrement(&x->holders) > 0) return;
    CloseHandle(x->step);
    free(x->body);
    free(x);
}

static void CALLBACK on_step(HINTERNET handle, DWORD_PTR context, DWORD status, LPVOID information, DWORD length) {
    exchange *x = (exchange *)context;
    (void)handle;
    if (!x) return;
    if (status == WINHTTP_CALLBACK_STATUS_HANDLE_CLOSING) {
        let_go(x);
        return;
    }
    switch (status) {
        case WINHTTP_CALLBACK_STATUS_REQUEST_ERROR: x->error = ((const WINHTTP_ASYNC_RESULT *)information)->dwError; break;
        case WINHTTP_CALLBACK_STATUS_READ_COMPLETE: x->error = ERROR_SUCCESS, x->read = length; break;
        case WINHTTP_CALLBACK_STATUS_SENDREQUEST_COMPLETE:
        case WINHTTP_CALLBACK_STATUS_HEADERS_AVAILABLE: x->error = ERROR_SUCCESS; break;
        default: return;
    }
    SetEvent(x->step);
}

static const char *describe(DWORD error) {
    switch (error) {
        case ERROR_WINHTTP_NAME_NOT_RESOLVED: return "the name of the server could not be resolved";
        case ERROR_WINHTTP_CANNOT_CONNECT: return "the server does not accept connections";
        case ERROR_WINHTTP_CONNECTION_ERROR: return "the connection was closed";
        case ERROR_WINHTTP_SECURE_FAILURE:
        case ERROR_WINHTTP_SECURE_CHANNEL_ERROR:
        case ERROR_WINHTTP_SECURE_INVALID_CA:
        case ERROR_WINHTTP_SECURE_CERT_CN_INVALID:
        case ERROR_WINHTTP_SECURE_CERT_DATE_INVALID:
        case ERROR_WINHTTP_SECURE_CERT_REVOKED:
        case ERROR_WINHTTP_SECURE_CERT_REV_FAILED: return "the certificate of the server is not accepted, or there is no common version of TLS";
        case ERROR_WINHTTP_CLIENT_AUTH_CERT_NEEDED: return "the server asks for a certificate of the client";
        case ERROR_WINHTTP_INVALID_SERVER_RESPONSE: return "the answer is not HTTP";
        case ERROR_NOT_ENOUGH_MEMORY: return "out of memory";
        default: return "the request failed";
    }
}

/** Waits until the step is done: its error, or ERROR_WINHTTP_TIMEOUT, or ERROR_CANCELLED at the end of the application. */
static DWORD finish(exchange *x, wake_handle wake, int64_t deadline) {
    HANDLE either[] = {wake, x->step};
    int64_t left = deadline - monotonic_ms();
    DWORD result = WaitForMultipleObjects(2, either, FALSE, left > 0 ? (DWORD)left : 0);
    if (result == WAIT_OBJECT_0) return ERROR_CANCELLED;
    if (result == WAIT_OBJECT_0 + 1) return x->error;
    return result == WAIT_TIMEOUT ? ERROR_WINHTTP_TIMEOUT : GetLastError();
}

static bool configure(HINTERNET request) {
    /* Closed after the answer: one request in fifteen minutes needs no open connection. */
    DWORD off = WINHTTP_DISABLE_COOKIES | WINHTTP_DISABLE_REDIRECTS | WINHTTP_DISABLE_AUTHENTICATION | WINHTTP_DISABLE_KEEP_ALIVE;
    /* A server that only offers to take a certificate gets none. */
    WinHttpSetOption(request, WINHTTP_OPTION_CLIENT_CERT_CONTEXT, WINHTTP_NO_CLIENT_CERT_CONTEXT, 0);
    return WinHttpSetOption(request, WINHTTP_OPTION_DISABLE_FEATURE, &off, sizeof off);
}

static bool add_headers(HINTERNET request, const settings *s) {
    text lines = {0};
    text_addf(&lines, "Content-Type: application/json\r\nAuthorization: Bearer %s", s->token);
    wchar_t *wide = lines.failed ? NULL : to_wide(lines.data);
    bool added = wide && WinHttpAddRequestHeaders(request, wide, (DWORD)-1, WINHTTP_ADDREQ_FLAG_ADD);
    if (wide) wipe((char *)wide, wcslen(wide) * sizeof *wide);
    if (lines.data) wipe(lines.data, lines.length);
    free(wide);
    text_free(&lines);
    return added;
}

static void read_head(HINTERNET request, http_answer *answer) {
    DWORD status = 0, size = sizeof status;
    wchar_t value[16];
    WinHttpQueryHeaders(request, WINHTTP_QUERY_STATUS_CODE | WINHTTP_QUERY_FLAG_NUMBER, WINHTTP_HEADER_NAME_BY_INDEX, &status, &size, WINHTTP_NO_HEADER_INDEX);
    answer->status = (int)status;
    size = sizeof value;
    if (!WinHttpQueryHeaders(request, WINHTTP_QUERY_RETRY_AFTER, WINHTTP_HEADER_NAME_BY_INDEX, value, &size, WINHTTP_NO_HEADER_INDEX)) return;
    /* A date is allowed too; the collector then uses its own pause. */
    size_t length = wcslen(value);
    if (length > 0 && length <= 9 && wcsspn(value, L"0123456789") == length) answer->retry_after = wcstol(value, NULL, 10);
}

/** The steps of one request. ERROR_SUCCESS once the answer is there. */
static DWORD talk(HINTERNET request, exchange *x, size_t length, wake_handle wake, int64_t deadline, http_answer *answer) {
    DWORD error;
    if (!WinHttpSendRequest(request, WINHTTP_NO_ADDITIONAL_HEADERS, 0, x->body, (DWORD)length, (DWORD)length, (DWORD_PTR)x)) return GetLastError();
    if ((error = finish(x, wake, deadline)) != ERROR_SUCCESS) return error;
    if (!WinHttpReceiveResponse(request, NULL)) return GetLastError();
    if ((error = finish(x, wake, deadline)) != ERROR_SUCCESS) return error;
    read_head(request, answer);
    while (answer->body.length < MAX_ANSWER) {
        if (!WinHttpReadData(request, x->chunk, sizeof x->chunk, NULL)) return GetLastError();
        if ((error = finish(x, wake, deadline)) != ERROR_SUCCESS) return error;
        if (x->read == 0) break;
        size_t room = MAX_ANSWER - answer->body.length;
        text_add(&answer->body, x->chunk, x->read < room ? x->read : room);
    }
    return ERROR_SUCCESS;
}

static HINTERNET open_session(const settings *s) {
    HINTERNET session = WinHttpOpen(L"aftory-collector-native/" AFTORY_VERSION, WINHTTP_ACCESS_TYPE_NO_PROXY, WINHTTP_NO_PROXY_NAME, WINHTTP_NO_PROXY_BYPASS, WINHTTP_FLAG_ASYNC);
    DWORD newest = WINHTTP_FLAG_SECURE_PROTOCOL_TLS1_2 | WINHTTP_FLAG_SECURE_PROTOCOL_TLS1_3, enough = WINHTTP_FLAG_SECURE_PROTOCOL_TLS1_2;
    int limit = s->timeout * 1000;
    if (!session) return NULL;
    /* Windows before 11 and Server 2022 do not know TLS 1.3 here. */
    bool safe = WinHttpSetOption(session, WINHTTP_OPTION_SECURE_PROTOCOLS, &newest, sizeof newest) || WinHttpSetOption(session, WINHTTP_OPTION_SECURE_PROTOCOLS, &enough, sizeof enough);
    if (safe && WinHttpSetTimeouts(session, limit, limit, limit, limit)) return session;
    WinHttpCloseHandle(session);
    return NULL;
}

http_outcome http_post(const settings *s, const char *body, size_t length, wake_handle wake, const stop_flag *stop, http_answer *answer) {
    *answer = (http_answer){.retry_after = -1, .problem = "out of memory"};
    int64_t deadline = monotonic_ms() + s->timeout * 1000LL;
    wchar_t *url = to_wide(s->url), *host = NULL;
    URL_COMPONENTS parts = {.dwStructSize = sizeof parts, .dwSchemeLength = (DWORD)-1, .dwHostNameLength = (DWORD)-1, .dwUrlPathLength = (DWORD)-1};
    exchange *x = calloc(1, sizeof *x);
    HINTERNET session = NULL, connection = NULL, request = NULL;
    DWORD error = ERROR_NOT_ENOUGH_MEMORY;
    if (x) {
        x->holders = 1;
        x->step = CreateEventW(NULL, FALSE, FALSE, NULL);
        x->body = malloc(length);
        if (x->body) memcpy(x->body, body, length);
    }
    if (url && x && x->step && x->body) {
        error = ERROR_WINHTTP_INVALID_URL;
        if (WinHttpCrackUrl(url, 0, 0, &parts) && (host = calloc(parts.dwHostNameLength + 1, sizeof *host)) != NULL) {
            memcpy(host, parts.lpszHostName, parts.dwHostNameLength * sizeof *host);
            session = open_session(s);
            connection = session ? WinHttpConnect(session, host, parts.nPort, 0) : NULL;
            /* The path goes on to the end of the address. */
            request = connection ? WinHttpOpenRequest(connection, L"POST", parts.lpszUrlPath, NULL, WINHTTP_NO_REFERER, WINHTTP_DEFAULT_ACCEPT_TYPES,
                                                      parts.nScheme == INTERNET_SCHEME_HTTPS ? WINHTTP_FLAG_SECURE : 0) : NULL;
            error = request ? ERROR_SUCCESS : GetLastError();
        }
    }
    if (request) {
        DWORD_PTR context = (DWORD_PTR)x;
        bool followed = WinHttpSetOption(request, WINHTTP_OPTION_CONTEXT_VALUE, &context, sizeof context) &&
                        WinHttpSetStatusCallback(request, on_step, WINHTTP_CALLBACK_FLAG_ALL_COMPLETIONS | WINHTTP_CALLBACK_FLAG_HANDLES, 0) != WINHTTP_INVALID_STATUS_CALLBACK;
        if (followed) InterlockedIncrement(&x->holders);
        error = followed && configure(request) && add_headers(request, s) ? talk(request, x, length, wake, deadline, answer) : GetLastError();
        /* This also ends a step that is not done. */
        WinHttpCloseHandle(request);
    }
    if (connection) WinHttpCloseHandle(connection);
    if (session) WinHttpCloseHandle(session);
    if (x) let_go(x);
    free(host);
    free(url);
    if (error == ERROR_CANCELLED || is_stopped(stop)) return HTTP_STOPPED;
    if (error == ERROR_WINHTTP_TIMEOUT) return HTTP_TIMEOUT;
    /* An answer that was cut off by the server still has its status. */
    if (answer->status >= 200 || error == ERROR_SUCCESS) return HTTP_ANSWERED;
    answer->problem = describe(error);
    return HTTP_UNREACHABLE;
}

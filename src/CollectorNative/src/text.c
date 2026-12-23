/* SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0 */
#include <stdarg.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <time.h>

#include "internal.h"

static bool reserve(text *t, size_t more) {
    if (t->failed) return false;
    size_t need = t->length + more + 1;
    if (need > t->capacity) {
        size_t capacity = t->capacity < 256 ? 256 : t->capacity * 2;
        if (capacity < need) capacity = need;
        char *data = realloc(t->data, capacity);
        if (!data) {
            t->failed = true;
            return false;
        }
        t->data = data, t->capacity = capacity;
    }
    return true;
}

void text_add(text *t, const char *data, size_t length) {
    if (!reserve(t, length)) return;
    memcpy(t->data + t->length, data, length);
    t->length += length;
    t->data[t->length] = '\0';
}

void text_addf(text *t, const char *format, ...) {
    va_list args, again;
    va_start(args, format);
    va_copy(again, args);
    int length = vsnprintf(NULL, 0, format, args);
    va_end(args);
    if (length < 0) t->failed = true;
    else if (reserve(t, (size_t)length)) {
        vsnprintf(t->data + t->length, (size_t)length + 1, format, again);
        t->length += (size_t)length;
    }
    va_end(again);
}

void text_add_json(text *t, const char *value) {
    text_add(t, "\"", 1);
    for (const char *from = value;; value++) {
        unsigned char c = (unsigned char)*value;
        if (c >= 0x20 && c != '"' && c != '\\') continue;
        text_add(t, from, (size_t)(value - from));
        if (c == '\0') break;
        text_addf(t, "\\u%04x", c);
        from = value + 1;
    }
    text_add(t, "\"", 1);
}

void text_free(text *t) {
    free(t->data);
    *t = (text){0};
}

bool valid_artifact_name(const char *name) {
    size_t length = strlen(name);
    if (length == 0 || length > 260) return false;
    for (const unsigned char *p = (const unsigned char *)name; *p;) {
        if (*p < 0x20 || *p == '/' || *p == '\\') return false;
        int more = *p < 0x80 ? 0 : *p >= 0xc2 && *p < 0xe0 ? 1 : *p >= 0xe0 && *p < 0xf0 ? 2 : *p >= 0xf0 && *p < 0xf5 ? 3 : -1;
        if (more < 0) return false;
        /* Too long a form, half of a surrogate pair, or beyond the last character. */
        if ((*p == 0xe0 && p[1] < 0xa0) || (*p == 0xed && p[1] > 0x9f) || (*p == 0xf0 && p[1] < 0x90) || (*p == 0xf4 && p[1] > 0x8f)) return false;
        for (p++; more > 0; more--, p++) if ((*p & 0xc0) != 0x80) return false;
    }
    return true;
}

void format_time(int64_t milliseconds, char *out) {
    time_t seconds = (time_t)(milliseconds / 1000);
    struct tm utc;
    char seconds_text[24];
#ifdef _WIN32
    bool valid = gmtime_s(&utc, &seconds) == 0;
#else
    bool valid = gmtime_r(&seconds, &utc) != NULL;
#endif
    if (!valid || strftime(seconds_text, sizeof seconds_text, "%Y-%m-%dT%H:%M:%S", &utc) == 0) strcpy(seconds_text, "1970-01-01T00:00:00");
    snprintf(out, 32, "%s.%03dZ", seconds_text, (int)(milliseconds % 1000));
}

/* --- Just enough JSON to read a receipt -------------------------------------------------------------------------------- */

typedef struct reader {
    const char *at, *end;
} reader;

static void space(reader *r) {
    while (r->at < r->end && strchr(" \t\r\n", *r->at) && *r->at) r->at++;
}

static bool take(reader *r, char c) {
    space(r);
    if (r->at >= r->end || *r->at != c) return false;
    r->at++;
    return true;
}

/** A string; what is not a plain character becomes '?'. */
static bool string(reader *r, char *out, size_t size) {
    size_t n = 0;
    if (!take(r, '"')) return false;
    for (; r->at < r->end; r->at++) {
        char c = *r->at;
        if (c == '"') {
            r->at++;
            out[n] = '\0';
            return true;
        }
        if (c == '\\' && ++r->at >= r->end) return false;
        bool plain = (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9') || strchr("_.:-", c);
        if (n + 1 < size) out[n++] = plain && c ? c : '?';
    }
    return false;
}

static bool skip(reader *r, int depth) {
    char ignored[2];
    space(r);
    if (r->at >= r->end || depth > 32) return false;
    if (*r->at == '"') return string(r, ignored, sizeof ignored);
    bool object = *r->at == '{';
    if (object || *r->at == '[') {
        char close = object ? '}' : ']';
        r->at++;
        if (take(r, close)) return true;
        do {
            if (object && !(string(r, ignored, sizeof ignored) && take(r, ':'))) return false;
            if (!skip(r, depth + 1)) return false;
        } while (take(r, ','));
        return take(r, close);
    }
    const char *from = r->at;
    while (r->at < r->end && *r->at && !strchr(",]} \t\r\n", *r->at)) r->at++;
    return r->at > from;
}

bool receipt_quarantined(const char *json, size_t length, char *reasons, size_t size) {
    reader r = {json, json + length};
    bool quarantined = false;
    char key[32], value[101];
    text list = {0};
    if (!json || !take(&r, '{')) return false;
    do {
        if (!string(&r, key, sizeof key) || !take(&r, ':')) break;
        space(&r);
        if (strcmp(key, "validation") == 0 && r.at < r.end && *r.at == '"') {
            if (!string(&r, value, sizeof value)) break;
            quarantined = strcmp(value, "quarantined") == 0;
        } else if (strcmp(key, "validationReasons") == 0 && r.at < r.end && *r.at == '[') {
            reader reason = {r.at + 1, r.end};
            for (int i = 0; i < 10 && string(&reason, value, sizeof value); i++) {
                text_addf(&list, "%s%s", list.length ? ", " : "", value);
                if (!take(&reason, ',')) break;
            }
            if (!skip(&r, 0)) break;
        } else if (!skip(&r, 0)) {
            break;
        }
    } while (take(&r, ','));
    snprintf(reasons, size, "%s", list.data ? list.data : "");
    text_free(&list);
    return quarantined;
}

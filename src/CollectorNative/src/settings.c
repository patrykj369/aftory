/* SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0 */
/* Settings after opt-in, opt-out and validation (docs/85 §2): either usable, or the reason the collector stays off. */
#include "internal.h"

#include <stdlib.h>
#include <string.h>
#ifdef _WIN32
#include <winsock2.h>
#include <ws2tcpip.h>
#define strcasecmp _stricmp
#define strncasecmp _strnicmp
#else
#include <arpa/inet.h>
#include <strings.h>
#endif

static bool is_space(char c) { return c == ' ' || (c >= '\t' && c <= '\r'); }
static bool is_letter_or_digit(char c) { return (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9'); }

static char *copy(const char *value, size_t length) {
    char *out = malloc(length + 1);
    if (!out) return NULL;
    memcpy(out, value, length);
    out[length] = '\0';
    return out;
}

/** A copy without the spaces around it; NULL for nothing, and when out of memory. */
static char *trimmed(const char *value) {
    if (!value) return NULL;
    while (is_space(*value)) value++;
    size_t length = strlen(value);
    while (length > 0 && is_space(value[length - 1])) length--;
    return length > 0 ? copy(value, length) : NULL;
}

static char *trimmed_environment(const char *name) {
    char *value = environment(name), *out = trimmed(value);
    if (value) wipe(value, strlen(value));
    free(value);
    return out;
}

/** Visible ASCII only: the text goes into a header or an address. */
static bool visible(const char *value) {
    for (; *value; value++) if (*value < 0x21 || *value > 0x7e) return false;
    return true;
}

static bool external_id(const char *id) {
    if (!id || !is_letter_or_digit(*id) || strlen(id) > 128) return false;
    for (; *id; id++) if (!is_letter_or_digit(*id) && !strchr("._:/-", *id)) return false;
    return true;
}

static bool this_machine(const char *host) {
    struct in_addr v4;
    struct in6_addr v6;
    if (strcasecmp(host, "localhost") == 0) return true;
    if (inet_pton(AF_INET, host, &v4) == 1) return ntohl(v4.s_addr) >> 24 == 127;
    return inet_pton(AF_INET6, host, &v6) == 1 && IN6_IS_ADDR_LOOPBACK(&v6);
}

/** https, or http to this machine; no credentials, query or fragment. Fills in the ingest address and its origin (for the log). */
static bool endpoint(settings *s, const char *address) {
    if (!visible(address) || strpbrk(address, "\\?#@\"<>^`{|}")) return false;
    bool https = strncasecmp(address, "https://", 8) == 0;
    if (!https && strncasecmp(address, "http://", 7) != 0) return false;
    const char *host = address + (https ? 8 : 7);
    size_t authority = strcspn(host, "/");
    char name[256];
    if (authority == 0 || authority >= sizeof name) return false;
    memcpy(name, host, authority);
    name[authority] = '\0';

    char *inside = name, *port;
    if (*name == '[') {
        char *close = strchr(name, ']');
        if (!close || (close[1] != '\0' && close[1] != ':')) return false;
        port = close[1] ? close + 1 : NULL;
        *close = '\0';
        inside++;
        struct in6_addr v6;
        if (inet_pton(AF_INET6, inside, &v6) != 1) return false;
    } else {
        port = strchr(name, ':');
        for (const char *p = name; *p && p != port; p++) if (!is_letter_or_digit(*p) && *p != '-' && *p != '.' && *p != '_') return false;
    }
    if (port) {
        *port++ = '\0';
        if (strlen(port) == 0 || strlen(port) > 5 || strspn(port, "0123456789") != strlen(port) || atoi(port) < 1 || atoi(port) > 65535) return false;
    }
    if (*inside == '\0' || (!https && !this_machine(inside))) return false;

    size_t length = strlen(address), origin = (size_t)(host - address) + authority;
    while (length > origin && address[length - 1] == '/') length--;
    text url = {0};
    text_add(&url, address, length);
    text_add(&url, "/api/v1/ingest/events", 21);
    s->origin = copy(address, origin);
    s->url = url.failed ? NULL : url.data;
    return true;
}

/** Opt-out first, then opt-in, then everything a request needs. */
static const char *read_all(settings *s, const aftory_collector_options *given) {
    const char *off = "setting_invalid";
    char *disabled = trimmed_environment("AFTORY_COLLECTOR_DISABLED");
    bool opted_out = disabled && (strcmp(disabled, "1") == 0 || strcasecmp(disabled, "true") == 0 || strcasecmp(disabled, "yes") == 0);
    free(disabled);
    if (opted_out) return "opted_out";
    if (!given) return "not_enabled";
    /* An application built with an older header knows fewer settings. */
    if (given->size < offsetof(aftory_collector_options, log) || given->size > 4096) return off;
    aftory_collector_options o = AFTORY_COLLECTOR_OPTIONS_INIT;
    memcpy(&o, given, given->size < sizeof o ? given->size : sizeof o);
    if (!o.enabled) return "not_enabled";

    char *address = trimmed(o.endpoint);
    bool valid = address && endpoint(s, address);
    free(address);
    if (!valid) return "endpoint_invalid";
    s->token = trimmed_environment("AFTORY_COLLECTOR_TOKEN");
    if (!s->token || !visible(s->token)) return "token_missing";
    s->installation = trimmed(o.installation_external_id);
    s->node = trimmed(o.node_external_id);
    s->claimed_release = trimmed(o.claimed_release_external_id);
    if (!s->node) {
        char host[256] = "";
        machine_name(host, sizeof host);
        for (char *p = host; *p; p++) if (*p >= 'A' && *p <= 'Z') *p = (char)(*p + 32);
        s->node = copy(host, strlen(host));
    }
    if (!external_id(s->installation) || !external_id(s->node) || (s->claimed_release && !external_id(s->claimed_release))) return "identity_invalid";

    s->heartbeat = o.heartbeat_interval ? o.heartbeat_interval : 900;
    if (s->heartbeat < 10 || s->heartbeat > 86400) return "heartbeat_invalid";
    s->max_queued = o.max_queued_events ? o.max_queued_events : 10;
    s->timeout = o.request_timeout ? o.request_timeout : 10;
    s->max_retry_delay = o.max_retry_delay ? o.max_retry_delay : 300;
    if (s->max_queued < 1 || s->max_queued > 1000 || s->timeout < 1 || s->timeout > 3600 || s->max_retry_delay < 2 || s->max_retry_delay > 86400) return off;
    if (!o.application_directory) return s->url && s->origin ? NULL : off;
    /* A relative path would mean another directory once the application changes its own. */
    s->directory = directory_of(o.application_directory);
    return s->url && s->origin && s->directory ? NULL : off;
}

void settings_read(settings *s, const aftory_collector_options *options) {
    *s = (settings){0};
    s->disabled_reason = read_all(s, options);
}

void settings_free(settings *s) {
    char *const all[] = {s->url, s->origin, s->token, s->installation, s->node, s->claimed_release, s->directory};
    for (size_t i = 0; i < sizeof all / sizeof *all; i++) free(all[i]);
    *s = (settings){0};
}

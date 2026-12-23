/* SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0 */
#include "internal.h"

#include <stdio.h>
#include <stdlib.h>
#include <string.h>

#ifdef _WIN32
#define DIRECTORY "C:\\Windows"
#define NO_DIRECTORY "C:\\Windows\\System32\\kernel32.dll"
#define setenv(name, value, overwrite) SetEnvironmentVariableA(name, value)
#define unsetenv(name) SetEnvironmentVariableA(name, NULL)
#else
#define DIRECTORY "/tmp"
#define NO_DIRECTORY "/etc/passwd"
#endif

static int failures;
#define CHECK(condition) do { if (!(condition)) { failures++; fprintf(stderr, "%s:%d: %s\n", __FILE__, __LINE__, #condition); } } while (0)
#define SAME(actual, expected) do { const char *a_ = (actual), *e_ = (expected); if (!a_ || strcmp(a_, e_) != 0) { failures++; \
    fprintf(stderr, "%s:%d: got %s, expected %s\n", __FILE__, __LINE__, a_ ? a_ : "NULL", e_); } } while (0)

static const char *hash_of(char c, size_t count, size_t step) {
    static char out[DIGEST_SIZE];
    char chunk[200];
    sha256 s;
    memset(chunk, c, sizeof chunk);
    sha256_init(&s);
    for (size_t n; count > 0; count -= n) sha256_update(&s, chunk, n = count < step ? count : step);
    sha256_hex(&s, out);
    return out;
}

static void digests(void) {
    char out[DIGEST_SIZE];
    sha256 s;
    SAME(hash_of('a', 0, 1), "e3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b855");
    /* FIPS 180-4 examples. */
    sha256_init(&s), sha256_update(&s, "abc", 3), sha256_hex(&s, out);
    SAME(out, "ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad");
    sha256_init(&s), sha256_update(&s, "abcdbcdecdefdefgefghfghighijhijkijkljklmklmnlmnomnopnopq", 56), sha256_hex(&s, out);
    SAME(out, "248d6a61d20638b8e5c026930c3e6039a33ce45964ff2167f6ecedd419db06c1");
    SAME(hash_of('a', 1000000, 200), "cdc76e5c9914fb9281a1c7e284d73e67f1809a48a497200e046d39ccc7112cd0");
    /* Around the end of a block, whatever the pieces are. */
    SAME(hash_of('a', 55, 7), "9f4390f8d30c2dd92ec9f095b65e2b9ae9b0a925a5258e241c9f1e910f734318");
    SAME(hash_of('a', 56, 56), "b35439a4ac6f0948b6d6f9e3c6af0f5f590ce20f1bde7090ef7970686ec6738a");
    SAME(hash_of('a', 64, 63), "ffe054fe7ae0cb6dc65c3af9b61d5209f439851db43d0ba5997337df154668eb");
}

static void names(void) {
    static const char *const good[] = {"libshop.so.3", "sh op", "za\xc5\xbc\xc3\xb3\xc5\x82\xc4\x87.so", "\xf0\x9f\x98\x80"};
    static const char *const bad[] = {"", "a/b", "a\\b", "a\nb", "\xff", "a\xc5", "\xc0\xaf", "\xed\xa0\x80", "\xe0\x80\x80", "\xf5\x80\x80\x80"};
    char longest[262];
    for (size_t i = 0; i < sizeof good / sizeof *good; i++) CHECK(valid_artifact_name(good[i]));
    for (size_t i = 0; i < sizeof bad / sizeof *bad; i++) CHECK(!valid_artifact_name(bad[i]));
    memset(longest, 'x', 261), longest[261] = '\0';
    CHECK(!valid_artifact_name(longest));
    CHECK(valid_artifact_name(longest + 1));
}

static void texts(void) {
    text t = {0};
    char when[32];
    text_add_json(&t, "a\"b\\c\td");
    SAME(t.data, "\"a\\u0022b\\u005cc\\u0009d\"");
    text_free(&t);
    format_time(1798048073497, when);
    SAME(when, "2026-12-23T17:47:53.497Z");
}

static bool quarantined(const char *receipt, const char *expected) {
    char reasons[400];
    /* An exact copy: reading past the end shows under the address sanitizer. */
    size_t length = strlen(receipt);
    char *copy = malloc(length ? length : 1);
    memcpy(copy, receipt, length);
    bool result = receipt_quarantined(copy, length, reasons, sizeof reasons);
    free(copy);
    if (result) SAME(reasons, expected);
    return result;
}

static void receipts(void) {
    CHECK(quarantined("{\"validation\":\"quarantined\",\"validationReasons\":[\"node_unknown\",\"method_not_in_policy\"]}", "node_unknown, method_not_in_policy"));
    CHECK(quarantined(" { \"id\" : 1.5e3, \"x\":{\"validation\":[\"accepted\",null]} , \"validation\" : \"quarantined\" } ", ""));
    CHECK(quarantined("{\"validationReasons\":[\"a\\nb\\u0007<x>\"],\"validation\":\"quarantined\"}", "a?b?0007?x?"));
    static const char *const others[] = {"", "{", "[]", "null", "{\"validation\":\"accepted\"}", "{\"x\":\"validation\",\"y\":\"quarantined\"}", "{\"x\":{\"validation\":\"quarantined\"}}",
        "{\"validation\":", "{\"validation\":\"quaran", "<html>", "{\"a\\", "{\"validation\":null}"};
    for (size_t i = 0; i < sizeof others / sizeof *others; i++) CHECK(!quarantined(others[i], ""));
    char deep[2000];
    memset(deep, '[', sizeof deep);
    memcpy(deep, "{\"a\":", 5);
    deep[sizeof deep - 1] = '\0';
    CHECK(!quarantined(deep, ""));
}

static aftory_collector_options valid(void) {
    aftory_collector_options o = AFTORY_COLLECTOR_OPTIONS_INIT;
    o.enabled = 1, o.endpoint = "https://aftory.example", o.installation_external_id = "prod", o.application_directory = DIRECTORY;
    return o;
}

static const char *reason(const aftory_collector_options *o) {
    settings s;
    settings_read(&s, o);
    const char *why = s.disabled_reason;
    settings_free(&s);
    return why ? why : "on";
}

static void address(const char *endpoint, const char *url) {
    aftory_collector_options o = valid();
    settings s;
    o.endpoint = endpoint;
    settings_read(&s, &o);
    if (url) SAME(s.disabled_reason ? s.disabled_reason : s.url, url);
    else SAME(s.disabled_reason ? s.disabled_reason : s.url, "endpoint_invalid");
    settings_free(&s);
}

static void settings_and_reasons(void) {
    aftory_collector_options o = valid();
    unsetenv("AFTORY_COLLECTOR_DISABLED");
    setenv("AFTORY_COLLECTOR_TOKEN", " test-token \n", 1);
    settings s;
    settings_read(&s, &o);
    CHECK(!s.disabled_reason && s.heartbeat == 900 && s.max_queued == 10 && s.timeout == 10 && s.max_retry_delay == 300);
    SAME(s.token, "test-token");
    settings_free(&s);

    address("https://aftory.example/", "https://aftory.example/api/v1/ingest/events");
    address(" https://aftory.example:8443/base// ", "https://aftory.example:8443/base/api/v1/ingest/events");
    address("HTTP://LocalHost:80", "HTTP://LocalHost:80/api/v1/ingest/events");
    address("http://127.8.9.1", "http://127.8.9.1/api/v1/ingest/events");
    address("http://[::1]:9", "http://[::1]:9/api/v1/ingest/events");
    static const char *const refused[] = {"", "aftory.example", "ftp://localhost", "http://aftory.example", "http://127.0.0.1.example", "http://127.1", "http://localhost@evil.example",
        "https://user:x@aftory.example", "https://", "https:///x", "https://a b", "https://aftory.example?x", "https://aftory.example#x", "https://aftory.example\\@evil.example",
        "https://aftory.example:0", "https://aftory.example:99999", "https://aftory.example:", "https://aftory.example:8a", "https://[::1", "https://[zz]", "http://[::2]", "https://a\nb",
        "https://za\xc5\xbc.example", "https://%31", "http://0.0.0.0"};
    for (size_t i = 0; i < sizeof refused / sizeof *refused; i++) address(refused[i], NULL);

    SAME(reason(NULL), "not_enabled");
#define WITH(change, expected) do { o = valid(); change; SAME(reason(&o), expected); } while (0)
    WITH(o.enabled = 0, "not_enabled");
    WITH(o.size = 0, "setting_invalid");
    WITH(o.size = sizeof o + 8, "on");
    WITH(o.size = offsetof(aftory_collector_options, log), "on");
    WITH(o.installation_external_id = "-x", "identity_invalid");
    WITH(o.installation_external_id = "a b", "identity_invalid");
    WITH(o.installation_external_id = "\"", "identity_invalid");
    WITH(o.node_external_id = "ws/01:a_b.c-d", "on");
    WITH(o.claimed_release_external_id = "a\"b", "identity_invalid");
    WITH(o.heartbeat_interval = 10, "on");
    WITH(o.heartbeat_interval = 9, "heartbeat_invalid");
    WITH(o.heartbeat_interval = -1, "heartbeat_invalid");
    WITH(o.heartbeat_interval = 86401, "heartbeat_invalid");
    WITH(o.max_queued_events = -1, "setting_invalid");
    WITH(o.request_timeout = 3601, "setting_invalid");
    WITH(o.max_retry_delay = 1, "setting_invalid");
    WITH(o.application_directory = NULL, "on");
    WITH(o.application_directory = NO_DIRECTORY, "setting_invalid");
    WITH(o.application_directory = "\xff", "setting_invalid");
    setenv("AFTORY_COLLECTOR_TOKEN", "a\tb", 1);
    WITH((void)0, "token_missing");
    unsetenv("AFTORY_COLLECTOR_TOKEN");
    WITH((void)0, "token_missing");
    static const char *const out[] = {"1", "true", " Yes\n"};
    for (size_t i = 0; i < 3; i++) {
        setenv("AFTORY_COLLECTOR_DISABLED", out[i], 1);
        WITH(o.enabled = 0, "opted_out");
    }
    setenv("AFTORY_COLLECTOR_DISABLED", "0", 1);
    WITH((void)0, "token_missing");
}

int main(void) {
    digests();
    names();
    texts();
    receipts();
    settings_and_reasons();
    if (failures == 0) puts("all unit checks passed");
    return failures ? 1 : 0;
}

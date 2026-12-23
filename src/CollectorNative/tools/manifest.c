/* SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0 */
/* The manifest of a release (docs/88 §5), from the directory that ships. It chooses the files with the collector's code. */
#define _GNU_SOURCE
#include "internal.h"

#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#ifdef _WIN32
#include <fcntl.h>
#include <io.h>
#define strcasecmp _stricmp
#else
#include <strings.h>
#endif

/* The crate for Rust has this tool under another name. */
#ifndef AFTORY_MANIFEST_TOOL
#define AFTORY_MANIFEST_TOOL "aftory-native-manifest"
#ifdef _WIN32
#define AFTORY_MANIFEST_MAIN manifest_main
#else
#define AFTORY_MANIFEST_MAIN main
#endif
#endif

static const char USAGE[] =
    AFTORY_MANIFEST_TOOL " --release <id> --version <label> --application-directory <dir>\n"
    "                       [--exclude <file name>]... [--published-at <RFC 3339 time>] [--out <file>]\n"
    "\n"
    "Writes the manifest of a release: every executable and shared library in the directory that ships. The application\n"
    "directory is the one the application gives to the collector.\n";

static int usage(const char *problem) {
    if (problem) fprintf(stderr, "%s\n\n", problem);
    fputs(USAGE, stderr);
    return 2;
}

static bool identifier(const char *id) {
    static const char first[] = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789";
    size_t length = strlen(id);
    return length > 0 && length <= 128 && strchr(first, *id) && strspn(id, "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789._:/-") == length;
}

/** 2026-12-23T18:00:00Z, with a fraction or another offset. */
static bool timestamp(const char *value) {
    static const char pattern[] = "dddd-dd-ddTdd:dd:dd";
    size_t i = 0;
    for (; pattern[i]; i++) if (pattern[i] == 'd' ? value[i] < '0' || value[i] > '9' : value[i] != pattern[i]) return false;
    value += i;
    if (*value == '.') {
        size_t digits = strspn(++value, "0123456789");
        if (digits == 0) return false;
        value += digits;
    }
    if (strcmp(value, "Z") == 0) return true;
    return (*value == '+' || *value == '-') && strlen(value) == 6 && strspn(value + 1, "0123456789") == 2 && value[3] == ':' && strspn(value + 4, "0123456789") == 2;
}

/** The value of `--name value` or `--name=value` at argv[*i], which then moves on; NULL when that is another option. */
static const char *option(char **argv, int argc, int *i, const char *name) {
    const char *given = argv[*i];
    size_t length = strlen(name);
    if (strncmp(given, "--", 2) != 0 || strncmp(given + 2, name, length) != 0) return NULL;
    if (given[2 + length] == '=') return given + 3 + length;
    return given[2 + length] == '\0' && *i + 1 < argc ? argv[++*i] : NULL;
}

static FILE *open_output(const char *path) {
#ifdef _WIN32
    wchar_t *wide = to_wide(path);
    FILE *f = wide ? _wfopen(wide, L"wb") : NULL;
    free(wide);
    return f;
#else
    return fopen(path, "we");
#endif
}

int AFTORY_MANIFEST_MAIN(int argc, char **argv);
int AFTORY_MANIFEST_MAIN(int argc, char **argv) {
    const char *id = NULL, *label = NULL, *directory = NULL, *published = NULL, *out = NULL;
    const char **excluded = calloc((size_t)argc, sizeof *excluded);
    size_t exclusions = 0;
    if (!excluded) return 1;
    for (int i = 1; i < argc; i++) {
        const char *value;
        if ((value = option(argv, argc, &i, "release"))) id = value;
        else if ((value = option(argv, argc, &i, "version"))) label = value;
        else if ((value = option(argv, argc, &i, "application-directory"))) directory = value;
        else if ((value = option(argv, argc, &i, "exclude"))) excluded[exclusions++] = value;
        else if ((value = option(argv, argc, &i, "published-at"))) published = value;
        else if ((value = option(argv, argc, &i, "out"))) out = value;
        else {
            bool help = strcmp(argv[i], "--help") == 0;
            free(excluded);
            return usage(help ? NULL : "An option is not known, or has no value.");
        }
    }
    const char *wrong = !directory ? "--application-directory is missing." : NULL;
    if (!wrong && (!id || !identifier(id) || !label || !*label || strlen(label) > 64 || strlen(label) != strcspn(label, "\n\r\t"))) wrong = "--release or --version is not valid.";
    if (!wrong && published && !timestamp(published)) wrong = "--published-at needs a time with an offset.";
    if (wrong) {
        free(excluded);
        return usage(wrong);
    }

    release r;
    size_t count = 0, written = 0;
    text json = {0};
    const char *problem = release_scan(&r, directory, NULL), *about = "";
    for (size_t i = 0; !problem && i < r.count; i++) if (!r.files[i].valid_name) problem = "A file has a name that Aftory does not accept.";
    artifact *all = problem ? NULL : release_artifacts(&r, &count);
    if (!problem && !all) problem = "Out of memory.";
    text_addf(&json, "{\n  \"schemaVersion\": 1,\n  \"releaseExternalId\": ");
    text_add_json(&json, id ? id : "");
    text_addf(&json, ",\n  \"versionLabel\": ");
    text_add_json(&json, label ? label : "");
    text_addf(&json, ",\n  \"identity\": \"sha256 of each executable and shared library\",\n");
    if (published) text_addf(&json, "  \"publishedAt\": \"%s\",\n", published);
    text_addf(&json, "  \"artifacts\": [");
    for (size_t i = 0; !problem && i < count; i++) {
        bool skip = false;
        for (size_t k = 0; k < exclusions; k++) skip |= strcasecmp(excluded[k], all[i].name) == 0;
        if (skip) continue;
        if (!all[i].digest[0]) problem = "It cannot be read, or two different files have this name: ", about = all[i].name;
        text_addf(&json, "%s\n    { \"name\": ", written++ ? "," : "");
        text_add_json(&json, all[i].name);
        text_addf(&json, ", \"algorithm\": \"sha256\", \"digest\": \"%s\" }", all[i].digest);
    }
    text_addf(&json, "\n  ]\n}\n");
    if (!problem && written == 0) problem = "No executable or shared library in the application directory.";
    if (!problem && json.failed) problem = "Out of memory.";
    if (!problem) {
        FILE *to = out ? open_output(out) : stdout;
        bool complete = to && fwrite(json.data, 1, json.length, to) == json.length && fflush(to) == 0;
        if (to && to != stdout && fclose(to) != 0) complete = false;
        if (!complete) problem = "The manifest cannot be written.";
        else if (out) printf("%zu files -> %s\n", written, out);
    }
    if (problem) fprintf(stderr, "%s%s\n", problem, about);
    free(all);
    free(excluded);
    text_free(&json);
    release_free(&r);
    return problem ? 1 : 0;
}

#ifdef _WIN32
/* The arguments of main() lose every letter that the code page of the machine does not have. */
int wmain(int argc, wchar_t **wide) {
    char **argv = calloc((size_t)argc + 1, sizeof *argv);
    bool complete = argv != NULL;
    for (int i = 0; complete && i < argc; i++) complete = (argv[i] = to_utf8(wide[i])) != NULL;
    _setmode(_fileno(stdout), _O_BINARY);
    int result = complete ? manifest_main(argc, argv) : usage("An argument is not valid text.");
    for (int i = 0; argv && i < argc; i++) free(argv[i]);
    free(argv);
    return result;
}
#endif

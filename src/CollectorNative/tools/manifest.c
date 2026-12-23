/* SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0 */
/* The manifest of a release (docs/88 §5), from the directory that ships. It chooses the files with the collector's code. */
#define _GNU_SOURCE
#include <getopt.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <strings.h>

#include "internal.h"

/* The crate for Rust has this tool under another name. */
#ifndef AFTORY_MANIFEST_TOOL
#define AFTORY_MANIFEST_TOOL "aftory-native-manifest"
#define AFTORY_MANIFEST_MAIN main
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

int AFTORY_MANIFEST_MAIN(int argc, char **argv);
int AFTORY_MANIFEST_MAIN(int argc, char **argv) {
    static const struct option known[] = {{"release", required_argument, NULL, 'r'}, {"version", required_argument, NULL, 'v'},
        {"application-directory", required_argument, NULL, 'd'}, {"exclude", required_argument, NULL, 'x'}, {"published-at", required_argument, NULL, 'p'},
        {"out", required_argument, NULL, 'o'}, {"help", no_argument, NULL, 'h'}, {0}};
    const char *id = NULL, *label = NULL, *directory = NULL, *published = NULL, *out = NULL;
    const char **excluded = calloc((size_t)argc, sizeof *excluded);
    size_t exclusions = 0;
    if (!excluded) return 1;
    for (int option; (option = getopt_long(argc, argv, "", known, NULL)) != -1;) {
        switch (option) {
            case 'r': id = optarg; break;
            case 'v': label = optarg; break;
            case 'd': directory = optarg; break;
            case 'x': excluded[exclusions++] = optarg; break;
            case 'p': published = optarg; break;
            case 'o': out = optarg; break;
            default: free(excluded); return usage(NULL);
        }
    }
    const char *wrong = optind < argc || !directory ? "--application-directory is missing, or there is an argument too many." : NULL;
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
        FILE *to = out ? fopen(out, "we") : stdout;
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

/* SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0 */
/* From files to what Aftory compares: one artifact for each name. */
#include <stdlib.h>
#include <string.h>
#ifdef _WIN32
#define strcasecmp _stricmp
#else
#include <strings.h>
#endif

#include "internal.h"

static int by_name(const void *a, const void *b) {
    const artifact *x = a, *y = b;
    int order = strcasecmp(x->name, y->name);
    return order ? order : strcmp(x->name, y->name);
}

artifact *release_artifacts(const release *r, size_t *count) {
    artifact *all = calloc(r->count + 1, sizeof *all);
    size_t n = 0, kept = 0;
    *count = 0;
    if (!all) return NULL;
    for (size_t i = 0; i < r->count; i++) {
        const file *f = &r->files[i];
        if (!f->valid_name) continue;
        all[n].name = f->name, all[n].loaded = f->loaded, all[n].changed = f->changed;
        memcpy(all[n++].digest, f->digest, DIGEST_SIZE);
    }
    qsort(all, n, sizeof *all, by_name);
    /* Aftory matches by name: the same name in several places is one artifact, and has no digest when they differ. */
    for (size_t i = 0; i < n; i++) {
        if (kept > 0 && strcasecmp(all[i].name, all[kept - 1].name) == 0) {
            artifact *known = &all[kept - 1];
            if (strcmp(known->digest, all[i].digest) != 0) known->digest[0] = '\0';
            known->loaded |= all[i].loaded;
            known->changed |= all[i].changed;
        } else {
            all[kept++] = all[i];
        }
    }
    *count = kept;
    return all;
}

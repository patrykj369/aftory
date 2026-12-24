#!/usr/bin/env bash
# SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
# Text of a GitHub Release (PSCP-126, docs/49 §7): how to install and check the package, the licence, and the section of
# CHANGELOG.md for the version in English and Polish. A version without a section (a trial build) gets "## Unreleased".
#
#   scripts/release-notes.sh <version> > release-notes.md
set -euo pipefail
version="${1:?Usage: scripts/release-notes.sh <version>}"
cd "$(dirname "${BASH_SOURCE[0]}")/.."
repo="${GITHUB_REPOSITORY:-patrykj369/aftory}"

changes() { # changes <en|pl>
  awk -v wanted="## $version (" -v language="### $1" '
    /^## / { if (index($0, wanted) == 1) { inside = 1; found = 1; delete lines; n = 0 }
             else inside = (!found && $0 == "## Unreleased"); on = 0; next }
    /^### / { on = ($0 == language); next }
    inside && on && NF { lines[++n] = $0 }
    END { for (i = 1; i <= n; i++) print lines[i]; exit n == 0 }' CHANGELOG.md ||
    { echo "CHANGELOG.md has no $1 items for $version." >&2; return 1; }
}
en="$(changes en)"
pl="$(changes pl)"

cat <<TEXT
Aftory runs on your own Linux server (x86-64) with Docker. **Free for noncommercial use only**: companies need a commercial or Community licence, see [NOTICE.md](https://github.com/$repo/blob/main/NOTICE.md).

Aftory działa na Twoim serwerze z Linuksem (x86-64) i Dockerem. **Bezpłatnie tylko do użytku niekomercyjnego**: firma potrzebuje licencji komercyjnej albo Community, zobacz [NOTICE.md](https://github.com/$repo/blob/main/NOTICE.md).

| File / Plik | |
|---|---|
| \`aftory-$version.tar.gz\` | Aftory: images, configuration, guides in English and Polish / obrazy, konfiguracja, instrukcje po polsku i angielsku |
| \`aftory-portal-$version.tar.gz\` | Optional customer portal for a separate server / opcjonalny portal klienta na osobny serwer |
| \`*.sha256\` | Checksums / sumy kontrolne |

\`\`\`bash
sha256sum -c aftory-$version.tar.gz.sha256
# optional, needs GitHub CLI: proves that the package was built from this repository
gh attestation verify aftory-$version.tar.gz --repo $repo --signer-workflow $repo/.github/workflows/release.yml
tar -xzf aftory-$version.tar.gz && cd aftory-$version
\`\`\`

Then follow \`INSTALL.md\`. Dalej według \`INSTALL.pl.md\`.

## What's new

$en

## Co nowego

$pl
TEXT

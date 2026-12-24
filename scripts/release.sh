#!/usr/bin/env bash
# SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
# Builds a self-hosted release bundle (PSCP-056, docs/49 §7). The workflow .github/workflows/release.yml runs it for the
# packages on GitHub Releases (PSCP-126); it works the same on any machine. The script itself publishes nothing.
#
#   scripts/release.sh <version>            e.g. 0.1.0; tags aftory/{api,worker,web,portal}:<version>
#   scripts/release.sh <version> --check    only checks that this version may be built
#
# Output: dist/aftory-<version>/ (the installation directory an operator unpacks) and dist/aftory-<version>.tar.gz;
# dist/aftory-portal-<version>/ and its .tar.gz for the server of the customer portal.
# The bundle carries the four images (api, worker, web, db) for offline installation, compose.yaml, nginx configuration,
# aftoryctl, backup/restore, the install guide, the security policy and information for users, licence files, the SBOMs of
# the images and those from artifacts/sbom when scripts/check.sh made them, and SHA256SUMS over all of it.
# Every image is scanned (scripts/image-scan.sh); a High or Critical vulnerability that already has a fix stops the release.
# Behind a TLS-inspecting proxy: AFTORY_BUILD_CA_FILE=<its CA in PEM> (used during the build only).
# CHANGELOG.md must have a dated section for the version, and a final version (without -rc.1 and the like) also needs what
# only the owner can give: the support period, the maker's address and the public licence key (docs/49 §7).
# AFTORY_TRIAL_BUILD=1 builds a pre-release without its section in CHANGELOG.md, with everything else as in a release.
# AFTORY_TEST_BUNDLE=1 skips these checks and the scan, for bundles that never leave this machine (scripts/host-test.sh).
set -euo pipefail

version="${1:?Usage: scripts/release.sh <version> [--check]}"
[ $# -eq 1 ] || { [ $# -eq 2 ] && [ "$2" = --check ]; } || { echo "Usage: scripts/release.sh <version> [--check]" >&2; exit 2; }
[[ "$version" =~ ^[0-9]+\.[0-9]+\.[0-9]+([-.][0-9A-Za-z.]+)?$ ]] || { echo "Version like 0.1.0 or 0.1.0-rc.1." >&2; exit 2; }
root="$(cd "$(dirname "$0")/.." && pwd)"
cd "$root"
revision="$(git rev-parse --short HEAD 2>/dev/null || echo unknown)"
if [ -n "$(git status --porcelain 2>/dev/null)" ]; then
  echo "warning: the working tree has uncommitted changes; the bundle will not match commit $revision." >&2
  revision="$revision-dirty"
fi
# Release notes are part of the bundle and of the application (PSCP-081): the version needs its dated section.
test_bundle="${AFTORY_TEST_BUNDLE:-}"
trial="${AFTORY_TRIAL_BUILD:-}"
[ -z "$trial" ] || [[ "$version" == *-* ]] || { echo "A trial build needs a pre-release version like 0.0.0-trial.1." >&2; exit 2; }
[ -n "$test_bundle$trial" ] || grep -qE "^## ${version//./\\.} \([0-9]{4}-[0-9]{2}-[0-9]{2}\)\$" CHANGELOG.md ||
  { echo "CHANGELOG.md has no section \"## $version (YYYY-MM-DD)\"; write the release notes first (docs/49 §6a)." >&2; exit 2; }
# What the owner still has to decide before a final version (PSCP-104). A pre-release only gets the list.
if [ -z "$test_bundle" ]; then
  missing=()
  if grep -qE "DO USTALENIA|DO UZUPEŁNIENIA|TO BE DECIDED|TO BE ADDED" docs/94_SECURITY_INFORMATION.md; then
    missing+=("docs/94_SECURITY_INFORMATION.md: support period, postal address or website")
  fi
  if grep -q "There is no public release yet" SECURITY.md; then missing+=("SECURITY.md: supported versions and support period"); fi
  if grep -q "ThisBuild = new(\[\]," src/Infrastructure/Licensing/LicenseTrust.cs; then
    missing+=("src/Infrastructure/Licensing/LicenseTrust.cs: the owner's public licence key")
  fi
  if [ ${#missing[@]} -gt 0 ]; then
    echo "Not ready for a final release:" >&2
    printf '  %s\n' "${missing[@]}" >&2
    [[ "$version" == *-* ]] || exit 2
  fi
fi
if [ "${2:-}" = --check ]; then echo "Version $version may be built from $revision."; exit 0; fi
out="$root/dist/aftory-$version"
rm -rf "$out" "$out.tar.gz"
mkdir -p "$out/images" "$out/nginx" "$out/tls/ca"

# Fresh base images and package fixes every time: a cached layer would bring back old vulnerabilities.
build=(docker buildx build --load --pull --no-cache-filter runtime
  --build-arg "AFTORY_VERSION=$version" --build-arg "AFTORY_REVISION=$revision"
  --label "org.opencontainers.image.version=$version"
  --label "org.opencontainers.image.revision=$revision"
  --label "org.opencontainers.image.licenses=PolyForm-Noncommercial-1.0.0")
if [ -n "${AFTORY_BUILD_CA_FILE:-}" ]; then build+=(--secret "id=build_ca,src=$AFTORY_BUILD_CA_FILE"); fi
if [ -n "${HTTPS_PROXY:-}" ]; then build+=(--network host --build-arg "HTTPS_PROXY=$HTTPS_PROXY"); fi

echo "==> images $version ($revision)"
"${build[@]}" --build-arg PROJECT=Api -f infra/docker/dotnet.Dockerfile -t "aftory/api:$version" .
"${build[@]}" --build-arg PROJECT=Worker -f infra/docker/dotnet.Dockerfile -t "aftory/worker:$version" .
"${build[@]}" -f infra/docker/web.Dockerfile -t "aftory/web:$version" .
"${build[@]}" -f infra/docker/portal.Dockerfile -t "aftory/portal:$version" .
"${build[@]}" -f infra/docker/db.Dockerfile -t "aftory/db:$version" .

if [ -z "$test_bundle" ]; then
  echo "==> image SBOMs and known vulnerabilities"
  rm -rf artifacts/image-scan
  scripts/image-scan.sh artifacts/image-scan "aftory/api:$version" "aftory/worker:$version" "aftory/web:$version" "aftory/db:$version" "aftory/portal:$version"
fi

echo "==> image archive"
docker save -o "$out/images/aftory-images-$version.tar" "aftory/api:$version" "aftory/worker:$version" "aftory/web:$version" "aftory/db:$version"

echo "==> files"
cp deploy/compose.yaml deploy/.env.example deploy/aftoryctl "$out/"
cp -r deploy/demo "$out/demo"
cp deploy/nginx/*.conf "$out/nginx/"
mkdir -p "$out/postgres" && cp deploy/postgres/aftory.conf "$out/postgres/"
cp scripts/backup.sh scripts/restore.sh "$out/"
cp deploy/guide/*.md "$out/"
cp LICENSE.md NOTICE.md CHANGELOG.md SECURITY.md legal/AFTORY_COMMUNITY.md legal/AFTORY_COMMUNITY.en.md "$out/"
# Without the line that leads to documents outside the bundle.
sed '/^\[← /,+1d' docs/94_SECURITY_INFORMATION.md > "$out/SECURITY_INFORMATION.md"
printf '%s\n' "$version" > "$out/VERSION"
printf 'Put your certificate here as tls.crt (full chain) and its key as tls.key (mode 600). See INSTALL.md §3.\n' > "$out/tls/README.txt"
printf 'Certificates of your own certificate authorities (PEM, *.crt) that Aftory should trust when it connects to your servers. See INSTALL.md §3.\n' > "$out/tls/ca/README.txt"
mkdir -p "$out/sbom"
if [ -d artifacts/sbom ]; then cp artifacts/sbom/* "$out/sbom/"; fi
if [ -z "$test_bundle" ]; then for name in api worker web db; do cp "artifacts/image-scan/$name-$version.cdx.json" "$out/sbom/image-$name.cdx.json"; done; fi
chmod 755 "$out/aftoryctl" "$out/backup.sh" "$out/restore.sh"

echo "==> checksums"
(cd "$out" && find . -type f ! -name SHA256SUMS -print0 | sort -z | xargs -0 sha256sum > SHA256SUMS)
tar -C "$root/dist" -czf "$out.tar.gz" "aftory-$version"
sha256sum "$out.tar.gz" | sed "s|$root/dist/||" > "$out.tar.gz.sha256"
du -sh "$out.tar.gz"

# The customer portal (PSCP-103, docs/84 §6) goes to another server, so it is a bundle of its own.
echo "==> customer portal"
portal="$root/dist/aftory-portal-$version"
rm -rf "$portal" "$portal.tar.gz"
mkdir -p "$portal/images"
docker save -o "$portal/images/aftory-portal-image-$version.tar" "aftory/portal:$version"
cp deploy/portal/compose.yaml deploy/portal/.env.example LICENSE.md NOTICE.md SECURITY.md "$portal/"
cp deploy/portal/INSTALL.md deploy/portal/INSTALL.pl.md "$portal/"
if [ -z "$test_bundle" ]; then mkdir -p "$portal/sbom" && cp "artifacts/image-scan/portal-$version.cdx.json" "$portal/sbom/image-portal.cdx.json"; fi
sed -i "s/^AFTORY_VERSION=.*/AFTORY_VERSION=$version/" "$portal/.env.example"
(cd "$portal" && find . -type f ! -name SHA256SUMS -print0 | sort -z | xargs -0 sha256sum > SHA256SUMS)
tar -C "$root/dist" -czf "$portal.tar.gz" "aftory-portal-$version"
sha256sum "$portal.tar.gz" | sed "s|$root/dist/||" > "$portal.tar.gz.sha256"
echo "Bundles: $out.tar.gz and $portal.tar.gz (not published; see docs/49 §7)"

#!/usr/bin/env bash
# SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
# SBOM and known vulnerabilities of the container images a release ships (PSCP-104, docs/92 §5). scripts/check.sh covers
# the packages Aftory itself pulls in; this covers what comes with the base images: the OS packages, .NET, nginx, PostgreSQL.
#
#   scripts/image-scan.sh <output directory> <image>...
#
# Writes <image>.cdx.json (CycloneDX) and <image>.vulnerabilities.json for each image. Exits 1 when an image has a High or
# Critical vulnerability that a newer package already fixes: rebuild on fresh base images, then scan again. Findings without
# a fix are listed and do not fail, because nothing here can fix them; read them before a release.
# The scanners run in containers pinned by digest, without the Docker socket. Syft gets no network at all. Grype downloads
# its public database (about 4 GB, kept in AFTORY_SCAN_DB_DIR, by default ~/.cache/aftory-image-scan) and sends nothing
# about the images. Behind a TLS-inspecting proxy: AFTORY_BUILD_CA_FILE=<its CA in PEM>.
set -euo pipefail

SYFT="anchore/syft:v1.57.2@sha256:e97e20b6e6d1699c60296b66ab337941724f9bd06ac279d893eda89601fc4b2a"
GRYPE="anchore/grype:v0.124.0@sha256:4a04a5aa499cf7b31034a7a64adc098d642ab35b76535db878503dfacf8e9a77"

[ $# -ge 2 ] || { echo "Usage: scripts/image-scan.sh <output directory> <image>..." >&2; exit 2; }
mkdir -p "$1"
out="$(cd "$1" && pwd)"
shift
work="$(mktemp -d /tmp/aftory-image-scan.XXXXXX)"
trap 'rm -rf "$work"' EXIT
db="${AFTORY_SCAN_DB_DIR:-$HOME/.cache/aftory-image-scan}"
mkdir -p "$db" "$work/tmp"
db="$(cd "$db" && pwd)"

as_me=(--rm --user "$(id -u):$(id -g)" --read-only --cap-drop ALL --security-opt no-new-privileges)
grype_net=()
if [ -n "${HTTPS_PROXY:-}" ]; then grype_net+=(--network host -e "HTTPS_PROXY=$HTTPS_PROXY"); fi
if [ -n "${AFTORY_BUILD_CA_FILE:-}" ]; then
  grype_net+=(-v "$(realpath "$AFTORY_BUILD_CA_FILE"):/ca.pem:ro" -e SSL_CERT_FILE=/ca.pem)
fi

failed=0
for image in "$@"; do
  name="$(tr '/:' '--' <<<"${image#*/}")"
  docker save -o "$work/image.tar" "$image"
  docker run "${as_me[@]}" --network none -v "$work/image.tar:/image.tar:ro" -v "$work/tmp:/tmp" \
    -e HOME=/tmp -e SYFT_CHECK_FOR_APP_UPDATE=false "$SYFT" scan -q docker-archive:/image.tar \
    --source-name "$image" -o cyclonedx-json > "$out/$name.cdx.json"
  rm -f "$work/image.tar"
  docker run "${as_me[@]}" "${grype_net[@]}" -v "$out/$name.cdx.json:/sbom.json:ro" -v "$db:/db" -v "$work/tmp:/tmp" \
    -e HOME=/tmp -e GRYPE_DB_CACHE_DIR=/db -e GRYPE_CHECK_FOR_APP_UPDATE=false "$GRYPE" -q sbom:/sbom.json -o json \
    > "$out/$name.vulnerabilities.json"
  summary="$(jq -r '
    [.matches[] | {id: .vulnerability.id, severity: .vulnerability.severity, fixed: (.vulnerability.fix.state == "fixed"),
      package: "\(.artifact.name) \(.artifact.version)", fix: ((.vulnerability.fix.versions // []) | join(", "))}] | unique
    | (map(select(.fixed and (.severity == "High" or .severity == "Critical")))) as $must
    | "\($must | length) \(length) \(map(select(.fixed | not)) | length)",
      ($must[] | "  \(.severity) \(.id): \(.package), fixed in \(.fix)")' "$out/$name.vulnerabilities.json")"
  read -r must all unfixed <<<"$(head -1 <<<"$summary")"
  echo "$image: $all known vulnerabilities, $unfixed without a fix, $must High or Critical with a fix"
  tail -n +2 <<<"$summary"
  if [ "$must" -ne 0 ]; then failed=1; fi
done
if [ "$failed" -ne 0 ]; then echo "Rebuild on fresh base images (docker pull) and scan again." >&2; fi
exit "$failed"

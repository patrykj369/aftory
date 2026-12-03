#!/usr/bin/env bash
# SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
# Dependency-Track in the lab (PSCP-040). A real Dependency-Track API server, bound to 127.0.0.1, fed with the
# CycloneDX SBOMs of the three lab builds, so the Aftory adapter is tested against the vendor's own API.
#
#   lab/dtrack.sh up        start Dependency-Track (Docker image, embedded H2 database, about 3 GB RAM)
#   lab/dtrack.sh setup     admin password, read-only team and API key, three projects from fixtures/sbom
#   lab/dtrack.sh findings  print the findings Dependency-Track reports per project (fixtures/dtrack/*.json)
#   lab/dtrack.sh down      stop and remove the container and its data
#
# Secrets (admin password, API key) are generated here and written only to lab/out/dtrack.env, which git ignores.
set -euo pipefail

LAB="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
OUT="$LAB/out"
FIX="$LAB/fixtures"
IMAGE="dependencytrack/apiserver:4.14.1"
NAME="aftory-lab-dtrack"
PORT="${DTRACK_PORT:-8091}"
BASE="http://127.0.0.1:$PORT"
ENV_FILE="$OUT/dtrack.env"

json() { node -e "const d=JSON.parse(require('fs').readFileSync(0,'utf8')); console.log($1)"; }

up() {
  docker run -d --name "$NAME" -m 5g -p "127.0.0.1:$PORT:8080" "$IMAGE" >/dev/null
  # Behind a TLS-inspecting proxy, Java must trust its CA to mirror vulnerability data: DTRACK_EXTRA_CA=/path/ca.pem.
  if [[ -n "${DTRACK_EXTRA_CA:-}" ]]; then
    # keytool imports one certificate per call, so a bundle is split first.
    local dir n=0
    dir="$(mktemp -d)"
    awk -v d="$dir" '/BEGIN CERT/{n++} n{print > (d "/" n ".pem")}' "$DTRACK_EXTRA_CA"
    for pem in "$dir"/*.pem; do
      n=$((n + 1))
      docker cp "$pem" "$NAME:/tmp/extra-ca-$n.pem"
      docker exec -u 0 "$NAME" keytool -importcert -noprompt -cacerts -storepass changeit -alias "extra-ca-$n" -file "/tmp/extra-ca-$n.pem" >/dev/null
    done
    rm -rf "$dir"
    docker restart "$NAME" >/dev/null
  fi
  echo "waiting for $BASE ..."
  for _ in $(seq 1 100); do curl -sf "$BASE/api/version" >/dev/null && break; sleep 3; done
  curl -sf "$BASE/api/version" | json 'd.application + " " + d.version'
}

setup() {
  mkdir -p "$OUT" "$FIX/dtrack"
  local password key jwt team
  password="lab-$(node -e 'console.log(require("crypto").randomBytes(12).toString("hex"))')"
  curl -sf -X POST "$BASE/api/v1/user/forceChangePassword" \
    --data-urlencode username=admin --data-urlencode password=admin \
    --data-urlencode "newPassword=$password" --data-urlencode "confirmPassword=$password" >/dev/null
  jwt="$(curl -sf -X POST "$BASE/api/v1/user/login" --data-urlencode username=admin --data-urlencode "password=$password")"
  local auth=(-H "Authorization: Bearer $jwt")
  # The adapter reads only: portfolio and vulnerabilities, nothing else.
  team="$(curl -sf -X PUT "${auth[@]}" -H 'Content-Type: application/json' "$BASE/api/v1/team" -d '{"name":"Aftory read-only"}' | json 'd.uuid')"
  for p in VIEW_PORTFOLIO VIEW_VULNERABILITY; do curl -sf -X POST "${auth[@]}" "$BASE/api/v1/permission/$p/team/$team" >/dev/null; done
  # Vulnerability data: the OSV mirror for NuGet (no account needed). It is downloaded on the next start.
  curl -sf -X POST "${auth[@]}" -H 'Content-Type: application/json' "$BASE/api/v1/configProperty" \
    -d '{"groupName":"vuln-source","propertyName":"google.osv.enabled","propertyValue":"NuGet"}' >/dev/null
  key="$(curl -sf -X PUT "${auth[@]}" "$BASE/api/v1/team/$team/key" | json 'd.key')"
  umask 077
  printf 'DTRACK_URL=%s\nDTRACK_ADMIN_PASSWORD=%s\nDTRACK_API_KEY=%s\n' "$BASE" "$password" "$key" > "$ENV_FILE"

  # Restart once so the mirror runs, and wait for it before any BOM is uploaded: an upload processed during a
  # shutdown is lost, and a BOM analysed before the mirror has no findings.
  echo "restarting to mirror OSV NuGet data ..."
  docker restart "$NAME" >/dev/null
  for _ in $(seq 1 100); do curl -sf "$BASE/api/version" >/dev/null && break; sleep 3; done
  for _ in $(seq 1 120); do docker logs "$NAME" 2>&1 | grep -q 'Full mirror completed for NuGet' && break; sleep 5; done
  docker logs "$NAME" 2>&1 | grep 'Full mirror completed for NuGet' | tail -1
  jwt="$(curl -sf -X POST "$BASE/api/v1/user/login" --data-urlencode username=admin --data-urlencode "password=$password")"
  auth=(-H "Authorization: Bearer $jwt")

  # One project per build; the project version is the build id, because two builds share the label 1.4.1.
  for id in lab-app-b101 lab-app-b102 lab-app-b103; do
    node -e '
      const fs = require("fs");
      const [id, file] = process.argv.slice(1);
      console.log(JSON.stringify({ projectName: "lab-app", projectVersion: id, autoCreate: true, bom: fs.readFileSync(file).toString("base64") }));
    ' "$id" "$FIX/sbom/$id.cdx16.json" > "$OUT/dtrack-bom-$id.json"
    curl -sf -X PUT "${auth[@]}" -H 'Content-Type: application/json' "$BASE/api/v1/bom" --data "@$OUT/dtrack-bom-$id.json" | json '"uploaded '"$id"', token " + d.token'
  done
  echo "credentials: $ENV_FILE"
}

findings() {
  # shellcheck disable=SC1090
  source "$ENV_FILE"
  local key=(-H "X-Api-Key: $DTRACK_API_KEY")
  # Recorded responses of the real API: the adapter's tests replay them (tests/IntegrationTests/DependencyTrackTests.cs).
  curl -sf "${key[@]}" "$BASE/api/version" > "$FIX/dtrack/version.json"
  curl -sf "${key[@]}" "$BASE/api/v1/project?pageSize=100&pageNumber=1" > "$FIX/dtrack/projects.json"
  curl -sf "${key[@]}" "$BASE/api/v1/project?name=lab-app&pageSize=50" | json 'd.map(p => p.uuid + " " + p.version).join("\n")' |
  while read -r uuid version; do
    curl -sf "${key[@]}" "$BASE/api/v1/finding/project/$uuid?suppressed=true" > "$FIX/dtrack/$version.findings.json"
    printf '%s %s findings\n' "$version" "$(json 'd.length' < "$FIX/dtrack/$version.findings.json")"
  done
}

down() { docker rm -f "$NAME" >/dev/null && echo removed; }

case "${1:-}" in
  up) up ;;
  setup) setup ;;
  findings) findings ;;
  down) down ;;
  *) sed -n '3,10p' "$0"; exit 2 ;;
esac

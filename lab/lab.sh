#!/usr/bin/env bash
# SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
# Aftory lab (PSCP-002). Everything runs locally on synthetic data; no customer system is touched.
#
#   lab/lab.sh build     publish 3 builds, write release manifests, CycloneDX SBOMs and SCA results
#   lab/lab.sh up        start the 4 synthetic installations (Docker Compose)
#   lab/lab.sh observe   read runtime manifests of all nodes -> fixtures/events, recognise releases
#   lab/lab.sh swap      replace a file on node a1 without restart, observe, restart, observe again
#   lab/lab.sh down      stop and remove the installations
#   lab/lab.sh all       build, up, observe, swap, down
set -euo pipefail

LAB="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
ROOT="$(cd "$LAB/.." && pwd)"
OUT="$LAB/out"
FIX="$LAB/fixtures"
COMPOSE=(docker compose -f "$LAB/compose.yaml")
export DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1

labtool() { dotnet run --project "$LAB/LabTool" -c Release -- "$@"; }

build() {
  mkdir -p "$OUT" "$FIX/releases" "$FIX/sbom" "$FIX/sca"
  (cd "$ROOT" && dotnet tool restore >/dev/null)
  # id label jsonVersion variant, one per line, from builds.json
  node -e 'for (const b of require(process.argv[1]).builds) console.log([b.id, b.label, b.jsonVersion, b.variant].join(" "))' "$LAB/builds.json" |
  while read -r id label json variant; do
    echo "==> $id (label $label, Newtonsoft.Json $json, $variant)"
    # MSBuild reads environment variables as properties, so publish, SBOM and SCA all see the
    # same build variant (dotnet list package has no -p option).
    export LabVersion="$label" JsonVersion="$json" LabVariant="$variant"
    rm -rf "$OUT/$id"
    dotnet publish "$LAB/LabApp" -c Release -o "$OUT/$id/publish" --nologo -v quiet
    labtool release-manifest "$id" "$label" "$OUT/$id/publish" "$FIX/releases/$id.json"
    # SBOM and SCA read the restore result of the build just published (same properties).
    (cd "$ROOT" && dotnet CycloneDX "$LAB/LabApp/LabApp.csproj" --disable-package-restore --output-format Json \
      -o "$FIX/sbom" -fn "$id.cdx.json" --set-name "lab-app" --set-version "$label" --no-serial-number >/dev/null)
    # Dependency-Track 4.14 accepts CycloneDX up to 1.6 (PSCP-040, lab/dtrack.sh): same restore, older spec.
    (cd "$ROOT" && dotnet CycloneDX "$LAB/LabApp/LabApp.csproj" --disable-package-restore --output-format Json --spec-version 1.6 \
      -o "$FIX/sbom" -fn "$id.cdx16.json" --set-name "lab-app" --set-version "$label" --no-serial-number >/dev/null)
    dotnet list "$LAB/LabApp/LabApp.csproj" package --vulnerable --include-transitive --format json |
      sed "s#$ROOT#.#g" > "$FIX/sca/$id.vulnerable.json"
    unset LabVersion JsonVersion LabVariant
  done
}

up() { "${COMPOSE[@]}" build && "${COMPOSE[@]}" up -d && wait_nodes; }

wait_nodes() {
  for port in 9101 9102 9103 9104 9105; do
    for _ in $(seq 1 30); do curl -fs "http://127.0.0.1:$port/" >/dev/null && break; sleep 1; done
  done
}

observe() {
  local dir="${1:-$FIX/events}" report="${2:-$FIX/recognition.md}"
  rm -rf "$dir" && mkdir -p "$dir"
  local node port inst
  for entry in a1:9101:lab-cust-a-prod b1:9102:lab-cust-b-prod b2:9103:lab-cust-b-prod c1:9104:lab-cust-c-test d1:9105:lab-cust-d-prod; do
    IFS=: read -r node port inst <<<"$entry"
    # No observation is recorded as a gap for the report, never as a result.
    labtool observe "http://127.0.0.1:$port" "$dir/$node.json" || echo "$inst|no runtime observation (source not agreed or unreachable)" > "$dir/$node.missing"
  done
  labtool match "$FIX/releases" "$dir" "$report"
}

swap() {
  # A file replaced on disk while the process keeps running must not change the recognised release,
  # and must be reported. After a restart the new mix of files is no registered release -> unknown.
  local c
  c="$("${COMPOSE[@]}" ps -q a1)"
  docker cp "$OUT/lab-app-b101/publish/LabApp.dll" "$c:/tmp/LabApp.dll"
  docker exec -u root "$c" cp /tmp/LabApp.dll /app/LabApp.dll
  observe "$FIX/swap/1-no-restart" "$FIX/swap/1-no-restart.md"
  "${COMPOSE[@]}" restart a1 >/dev/null && wait_nodes
  observe "$FIX/swap/2-after-restart" "$FIX/swap/2-after-restart.md"
  # put the node back to its release image
  "${COMPOSE[@]}" up -d --force-recreate a1 >/dev/null && wait_nodes
}

down() { "${COMPOSE[@]}" down; }

case "${1:-}" in
  build) build ;;
  up) up ;;
  observe) observe ;;
  swap) swap ;;
  down) down ;;
  all) build && up && observe && swap && down ;;
  *) sed -n '3,12p' "$0"; exit 2 ;;
esac

#!/usr/bin/env bash
# SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
# Demo kit of the closed pilot (PSCP-052, docs/50 §4): synthetic data only, the lab application from lab/ (three builds of
# "Lab App", four customers, five nodes). It plays the producer's side of onboarding (WF-01) against a running Aftory;
# everything an administrator does is done in the web interface, as in a real pilot.
#
#   demo.sh prepare <dir>    writes customers.csv, installations.csv, nodes.csv into <dir> (topology confirmed an hour ago)
#   demo.sh send             registers the three releases with their SBOMs (pipeline source), reports the deployments,
#                            and sends one runtime observation for a1, b1, b2 and c1 (collector source). d1 gets nothing.
#
# send reads AFTORY_URL (default: AFTORY_PUBLIC_URL from ./.env) and the two source tokens from AFTORY_DEMO_PIPELINE_TOKEN
# and AFTORY_DEMO_COLLECTOR_TOKEN, asking for them when unset; tokens are never written anywhere. A self-signed
# certificate: AFTORY_DEMO_CACERT=tls/aftory.crt. Needs bash, curl and sed. Sending twice is safe: everything is idempotent
# except the runtime observations, which are new observations of the same processes.
set -euo pipefail

kit="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
die() { printf 'demo: %s\n' "$*" >&2; exit 1; }
utc() { date -u -d "@$1" +%Y-%m-%dT%H:%M:%SZ 2>/dev/null || date -u -r "$1" +%Y-%m-%dT%H:%M:%SZ; }

prepare() {
  local out="${1:?Usage: demo.sh prepare <dir>}" confirmed
  mkdir -p "$out"
  confirmed="$(utc $(( $(date +%s) - 3600 )))"
  printf 'customer_external_id,customer_name,crm_ref\nlab-cust-a,Demo customer A,\nlab-cust-b,Demo customer B,\nlab-cust-c,Demo customer C,\nlab-cust-d,Demo customer D,\n' \
    > "$out/customers.csv"
  {
    echo "installation_external_id,customer_external_id,product_external_id,environment,process_owner_ref,topology_confirmed_at,topology_source"
    echo "lab-cust-a-prod,lab-cust-a,lab-app,production,demo-ops,$confirmed,customer-confirmation"
    echo "lab-cust-b-prod,lab-cust-b,lab-app,production,demo-ops,$confirmed,customer-confirmation"
    echo "lab-cust-c-test,lab-cust-c,lab-app,test,demo-ops,$confirmed,customer-confirmation"
    echo "lab-cust-d-prod,lab-cust-d,lab-app,production,demo-ops,$confirmed,customer-confirmation"
  } > "$out/installations.csv"
  printf 'node_external_id,installation_external_id,node_type,role,status\na1,lab-cust-a-prod,server,app,active\nb1,lab-cust-b-prod,server,app,active\nb2,lab-cust-b-prod,server,app,active\nc1,lab-cust-c-test,server,app,active\nd1,lab-cust-d-prod,server,app,active\n' \
    > "$out/nodes.csv"
  echo "Wrote $out/customers.csv, installations.csv, nodes.csv (synthetic). Import them under Installations > Import."
}

post() { # post <token> <path> <content type> <file> <what>
  local code body
  body="$(mktemp)"
  code="$(curl -sS ${cacert:+--cacert "$cacert"} -o "$body" -w '%{http_code}' -X POST "$url$2" \
    -H "Authorization: Bearer $1" -H "Content-Type: $3" --data-binary "@$4")" || { rm -f "$body"; die "$5: no connection to $url"; }
  case "$code" in
    200) echo "  $5: already known" ;;
    201|202) echo "  $5: accepted" ;;
    *) echo "  $5: HTTP $code" >&2; head -c 600 "$body" >&2; echo >&2; rm -f "$body"; die "stopped at $5" ;;
  esac
  rm -f "$body"
}

send() {
  url="${AFTORY_URL:-}"
  if [ -z "$url" ] && [ -f ./.env ]; then url="$(grep -E '^AFTORY_PUBLIC_URL=' ./.env | tail -1 | cut -d= -f2-)"; fi
  [ -n "$url" ] || die "set AFTORY_URL (the Aftory web address)"
  url="${url%/}"
  cacert="${AFTORY_DEMO_CACERT:-}"
  local pipeline="${AFTORY_DEMO_PIPELINE_TOKEN:-}" collector="${AFTORY_DEMO_COLLECTOR_TOKEN:-}"
  [ -n "$pipeline" ] || { read -rsp "Token of the demo pipeline source: " pipeline; echo; }
  [ -n "$collector" ] || { read -rsp "Token of the demo collector source: " collector; echo; }
  [ -n "$pipeline" ] && [ -n "$collector" ] || die "both source tokens are needed"

  local now run
  tmp="$(mktemp -d)"
  trap 'rm -rf "${tmp:-}"' EXIT
  now="$(date +%s)"
  run="$(date -u +%Y%m%d%H%M%S)"

  echo "Releases and SBOMs (pipeline source):"
  for b in b101 b102 b103; do
    post "$pipeline" "/api/v1/integration/products/lab-app/releases" application/json "$kit/releases/lab-app-$b.json" "release lab-app-$b"
    post "$pipeline" "/api/v1/integration/products/lab-app/releases/lab-app-$b/sbom-imports" application/vnd.cyclonedx+json \
      "$kit/sbom/lab-app-$b.cdx.json" "SBOM lab-app-$b"
  done

  echo "Deployments (pipeline source; a deployment is a claim, never proof of what runs):"
  while read -r installation node release; do
    cat > "$tmp/deploy.json" <<JSON
{"schemaVersion":1,"eventId":"demo-pipeline-$run-1-deployment-$node","kind":"pipeline","installationExternalId":"$installation","nodeExternalId":"$node","observedAt":"$(utc $(( now - 900 )))","claimedReleaseExternalId":"$release","pipeline":{"system":"demo-pipeline","runId":"$run","stage":"deployment","result":"succeeded"}}
JSON
    post "$pipeline" /api/v1/ingest/events application/json "$tmp/deploy.json" "deployment $release on $node"
  done <<'NODES'
lab-cust-a-prod a1 lab-app-b102
lab-cust-b-prod b1 lab-app-b102
lab-cust-b-prod b2 lab-app-b101
lab-cust-c-test c1 lab-app-b103
NODES

  echo "Runtime observations (collector source; d1 has no source and stays unknown):"
  for node in a1 b1 b2 c1; do
    sed -e "s/__RUN__/$run/" -e "s/__OBSERVED__/$(utc $(( now - 5 )))/" -e "s/__STARTED__/$(utc $(( now - 600 )))/" \
      "$kit/runtime/$node.json" > "$tmp/$node.json"
    post "$collector" /api/v1/ingest/events application/json "$tmp/$node.json" "runtime $node"
  done

  echo "Done. Next in the web interface: import findings/lab-app-b101.json and lab-app-b103.json, assess GHSA-5crp-9r3c-p9vr (docs/50 §4)."
}

case "${1:-}" in
  prepare) shift; prepare "$@" ;;
  send) send ;;
  *) sed -n '2,15p' "$0"; exit 2 ;;
esac

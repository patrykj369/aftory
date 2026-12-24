#!/usr/bin/env bash
# SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
# The comparison scenario (README.md) in a running Dependency-Track 5; raw answers go to results/dependency-track/.
# DTRACK_URL and DTRACK_TOKEN (a session or API key with portfolio rights) come from the environment and are not written.
set -euo pipefail
here="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
sbom="${LAB_SBOM_DIR:-$here/../../deploy/demo/sbom}"
out="${1:-$here/results/dependency-track}"
api="${DTRACK_URL:-http://127.0.0.1:8080}/api"
auth=(-H "Authorization: Bearer ${DTRACK_TOKEN:?}")
mkdir -p "$out"

upload() { # name version sbom tags(comma) is-latest
  local token state
  token="$(jq -n --arg n "$1" --arg v "$2" --rawfile b <(base64 -w0 "$sbom/$3.cdx.json") --arg t "$4" \
    '{projectName:$n,projectVersion:$v,autoCreate:true,bom:$b,projectTags:($t|split(",")|map(select(.!="")|{name:.}))}' |
    curl -sf -X PUT "${auth[@]}" -H 'Content-Type: application/json' "$api/v1/bom" --data-binary @- | jq -r .token)"
  for _ in $(seq 1 60); do
    state="$(curl -sf "${auth[@]}" "$api/v1/event/token/$token" | jq -r .processing)"
    [ "$state" = false ] && return 0
    sleep 1
  done
  echo "upload of $1 $2 did not finish" >&2; return 1
}
findings() { # name version -> [ids]
  local id
  id="$(curl -sf -G "${auth[@]}" "$api/v1/project/lookup" --data-urlencode "name=$1" --data-urlencode "version=$2" | jq -r .uuid)"
  curl -sf "${auth[@]}" "$api/v1/finding/project/$id" |
    jq -c --arg p "$1 $2" '{project:$p, findings:[.[]|{component:"\(.component.name) \(.component.version)",vulnerability:.vulnerability.vulnId,severity:.vulnerability.severity}]}'
}

# P1: one project version per build, named after the build.
for b in b101 b102 b103; do upload lab-app "$b" "lab-app-$b" ""; done
for b in b101 b102 b103; do findings lab-app "$b"; done > "$out/p1-releases.jsonl"

# P2: the producer uses the version customers see. b102 and b103 are both 1.4.1.
upload lab-app-by-label 1.4.1 lab-app-b102 ""; findings lab-app-by-label 1.4.1 > "$out/p2-same-label.jsonl"
upload lab-app-by-label 1.4.1 lab-app-b103 ""; findings lab-app-by-label 1.4.1 >> "$out/p2-same-label.jsonl"

# P3 to P5, workaround: one project per node with the SBOM of the version reported for it, tagged with the customer.
# c1 reports 1.4.1, so the producer attaches the SBOM of 1.4.1 (b102). Nothing is known about d1, so it has no SBOM.
upload "customer A node a1" 1.4.1 lab-app-b102 customer-a
upload "customer B node b1" 1.4.1 lab-app-b102 customer-b
upload "customer B node b2" 1.4.0 lab-app-b101 customer-b
upload "customer C node c1" 1.4.1 lab-app-b102 customer-c
curl -s -o /dev/null -X PUT "${auth[@]}" -H 'Content-Type: application/json' "$api/v1/project" \
  -d '{"name":"customer D node d1","version":"unknown","classifier":"APPLICATION","tags":[{"name":"customer-d"}]}'
vuln="$(jq -r '.findings[0].vulnerability' "$out/p1-releases.jsonl" | head -1)"
curl -sf "${auth[@]}" "$api/v1/project?limit=100" |
  jq '[.[]|select(.name|startswith("customer"))|{name,version,tags:[.tags[]?.name],lastBomImport,vulnerabilities:.metrics.vulnerabilities}]|sort_by(.name)' > "$out/p3-portfolio.json"
for n in "customer A node a1:1.4.1" "customer B node b1:1.4.1" "customer B node b2:1.4.0" "customer C node c1:1.4.1" "customer D node d1:unknown"; do
  findings "${n%:*}" "${n##*:}"; done > "$out/p3-nodes.jsonl"
curl -s "${auth[@]}" "$api/v1/vulnerability/source/GITHUB/vuln/$vuln/projects" | jq '[.[]?|{name,version}]|sort_by(.name,.version)' > "$out/p3-affected-projects.json"
curl -sf "${auth[@]}" "$api/version" | jq '{application,version}' > "$out/version.json"
echo "vulnerability: $vuln"

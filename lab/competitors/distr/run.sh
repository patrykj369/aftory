#!/usr/bin/env bash
# SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
# The comparison scenario (README.md) in a running Distr Community Edition; raw answers go to results/distr/.
# DISTR_URL and DISTR_TOKEN (the session token of a local test user) come from the environment and are not written.
# The agents deploy the lab application on this machine's Docker, as they would on a customer's server.
set -euo pipefail
here="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
out="${1:-$here/results/distr}"
work="$(mktemp -d)"
trap 'rm -rf "$work"' EXIT
api="${DISTR_URL:-http://127.0.0.1:8092}/api/v1"
auth=(-H "Authorization: Bearer ${DISTR_TOKEN:?}")
mkdir -p "$out"

call() { # method path [json] -> body, with the status on stderr when it is an error
  local code
  code="$(curl -s -o "$work/body" -w '%{http_code}' -X "$1" "${auth[@]}" ${3:+-H 'Content-Type: application/json' -d "$3"} "$api/$2")"
  if [[ "$code" != 2* ]]; then printf '{"request":"%s %s","status":%s,"answer":%s}\n' "$1" "$2" "$code" "$(jq -Rs 'rtrimstr("\n")' < "$work/body")" | tee -a "$out/refused.jsonl" >&2; return 1; fi
  cat "$work/body"
}
: > "$out/refused.jsonl"

app="$(call POST applications '{"name":"lab-app","type":"docker"}' | jq -r .id)"
version() { # label build -> id
  printf 'services:\n  app:\n    image: aftory-compare/app:%s\n    pull_policy: never\n' "$1" > "$work/compose.yaml"
  curl -s "${auth[@]}" -w '\n%{http_code}' -F "applicationversion={\"name\":\"$1\"};type=application/json" -F "composefile=@$work/compose.yaml;type=application/yaml" "$api/applications/$app/versions" > "$work/version"
  if [[ "$(tail -1 "$work/version")" != 2* ]]; then jq -nc --arg v "$1 ($2)" --arg a "$(head -n -1 "$work/version")" --arg s "$(tail -1 "$work/version")" '{request:("create version "+$v),status:$s,answer:$a}' | tee -a "$out/refused.jsonl" >&2; return 0; fi
  head -n -1 "$work/version" | jq -r .id
}
# Images carry the label customers see, as in most registries: 1.4.1 is b102 until the rebuild moves the tag to b103.
docker tag aftory-compare/app:b101 aftory-compare/app:1.4.0
docker tag aftory-compare/app:b102 aftory-compare/app:1.4.1
v140="$(version 1.4.0 b101)"
v141="$(version 1.4.1 b102)"
# P2: the rebuilt b103 carries the label 1.4.1 again.
v141b="$(version 1.4.1 b103)"
call GET "applications/$app" | jq '[.versions[]|{name,id,createdAt}]' > "$out/p2-versions.json"

target() { # customer node -> "customer target connect-url"
  local customer t
  customer="$(call GET customer-organizations | jq -r --arg n "$1" '.[]|select(.name==$n)|.id')"
  [ -n "$customer" ] || customer="$(call POST customer-organizations "$(jq -nc --arg n "$1" '{name:$n,features:["deployment_targets"]}')" | jq -r .id)"
  t="$(call POST deployment-targets "$(jq -nc --arg n "$2" --arg c "$customer" '{name:$n,type:"docker",customerOrganizationId:$c,metricsEnabled:false}')")" || return 1
  jq -r .id <<<"$t"
}
declare -A ids
for pair in "Customer A:a1" "Customer B:b1" "Customer B:b2" "Customer C:c1" "Customer D:d1"; do
  ids[${pair#*:}]="$(target "${pair%:*}" "${pair#*:}" || true)"
done
printf 'v140=%s\nv141=%s\nv141b=%s\n' "$v140" "$v141" "$v141b"

# Distr Community allows one deployment target per customer, so the second node of customer B becomes a customer of its own.
if [ -z "${ids[b2]}" ]; then ids[b2]="$(target "Customer B, node 2" b2)"; fi

# The agent, installed the way the vendor describes it; every node gets its own Compose project. d1 never gets one.
connect() { # node
  call POST "deployment-targets/${ids[$1]}/access-request" | jq -r .connectUrl | xargs curl -fsS > "$work/agent-$1.yaml"
  mkdir -p "$work/docker"
  HOST_DOCKER_CONFIG_DIR="$work/docker" docker compose -p "aftory-compare-agent-$1" -f "$work/agent-$1.yaml" up -d >/dev/null 2>&1
}
deploy() { # node version-id
  call PUT deployments "$(jq -nc --arg t "${ids[$1]}" --arg v "$2" '{deploymentTargetId:$t,applicationVersionId:$v,dockerType:"compose"}')" >/dev/null
}

snapshot() { # file
  call GET deployment-targets | jq '[.[]|{node:.name,customer:.customerOrganization.name,agentConnected:(.reportedControllerVersionId != null),
    deployments:[.deployments[]?|{version:.applicationVersionName,status:.latestStatus.type,message:(.latestStatus.message // "" | .[0:160])}]}]|sort_by(.node)' > "$out/$1"
}

# What the nodes really run, read by us from the containers and not by the product: the hash of the vulnerable library.
declare -A container
start() { # node version-id: connect, deploy, wait for the new application container
  local before now
  before="$(docker ps -q --filter label=com.docker.compose.service=app | sort)"
  connect "$1"; deploy "$1" "$2"
  for _ in $(seq 1 30); do
    now="$(comm -13 <(echo "$before") <(docker ps -q --filter label=com.docker.compose.service=app | sort) | head -1)"
    if [ -n "$now" ]; then container[$1]="$now"; return 0; fi
    sleep 1
  done
  echo "node $1 did not start" >&2; docker logs --tail 20 "aftory-compare-agent-$1-controller-1" >&2; return 1
}
truth() {
  for n in a1 b1 b2 c1; do
    docker exec "${container[$n]}" sha256sum Newtonsoft.Json.dll LabApp.dll | awk -v n="$n" '{print n, $2, substr($1,1,12)}'
  done > "$out/$1"
}

start a1 "$v141"; start b1 "$v141"; start b2 "$v140"
docker tag aftory-compare/app:b103 aftory-compare/app:1.4.1
start c1 "$v141"
sleep 12
snapshot p3-deployments.json; truth p3-truth.txt

# P5: on a1 somebody puts the old files back and restarts the program.
for f in LabApp.dll Newtonsoft.Json.dll; do
  docker run --rm --entrypoint cat aftory-compare/app:b101 "/app/$f" > "$work/$f"
  docker cp -q "$work/$f" "${container[a1]}:/app/$f"
done
docker restart -t 2 "${container[a1]}" >/dev/null
sleep 12
snapshot p5-after-swap.json; truth p5-truth.txt

# Advisories and their impact on customers are a paid feature.
call GET advisories >/dev/null || true
curl -s "${DISTR_URL:-http://127.0.0.1:8092}/docs/openapi.json" | jq '{version:.info.version}' > "$out/version.json"
docker ps --format '{{.Image}}' | grep distr-ce | head -1 > "$out/image.txt"

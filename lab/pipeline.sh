#!/usr/bin/env bash
# SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
# A local run of the reference CI/CD contract (PSCP-041, docs/38): what an Azure DevOps pipeline using
# contracts/azure-devops/*.steps.yml would send for the three lab builds, sent with aftory-emit to a running Aftory.
#
#   AFTORY_URL=http://localhost:8080 AFTORY_TOKEN=... lab/pipeline.sh
#
# Needs `lab/lab.sh build` first (publish output and SBOMs), a product with external id lab-app, and a source of kind
# 'pipeline' scoped to the lab installations. The token stays in the environment; nothing is written to disk.
set -euo pipefail

LAB="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
ROOT="$(dirname "$LAB")"
: "${AFTORY_URL:?set AFTORY_URL}" "${AFTORY_TOKEN:?set AFTORY_TOKEN}"
emit() { dotnet run --project "$ROOT/src/Emitter" --verbosity quiet -- "$@"; }
tmp="$(mktemp -d)"
trap 'rm -rf "$tmp"' EXIT

# Build stage: one manifest and one SBOM per build, each its own step.
for build in b101:1.4.0 b102:1.4.1 b103:1.4.1; do
  id="lab-app-${build%%:*}"
  emit manifest --release "$id" --version "${build##*:}" --publish-dir "$LAB/out/$id/publish" --out "$tmp/$id.json"
  # Without "components": a hint of aftory-emit that is not part of the identity and that the lab tool does not write (docs/108).
  cmp -s <(node -e 'console.log(JSON.stringify(JSON.parse(require("fs").readFileSync(process.argv[1])), (k, v) => (k === "components" ? undefined : v)))' "$tmp/$id.json") \
         <(node -e 'console.log(JSON.stringify(JSON.parse(require("fs").readFileSync(process.argv[1]))))' "$LAB/fixtures/releases/$id.json") \
    && echo "$id: manifest identical to fixtures/releases" || echo "$id: manifest differs from fixtures/releases (other SDK?)"
  emit release --product lab-app --manifest "$tmp/$id.json"
  emit sbom --product lab-app --release "$id" --file "$LAB/fixtures/sbom/$id.cdx.json"
done

# Deployment stage: what was deployed where (EXPECTED.md). Recorded as changes, never as runtime.
run="local-$(date -u +%Y%m%d%H%M%S)"
while read -r installation node release; do
  emit deployment --installation "$installation" --node "$node" --release "$release" --run "$run" --system lab-pipeline
done <<'NODES'
lab-cust-a-prod a1 lab-app-b102
lab-cust-b-prod b1 lab-app-b102
lab-cust-b-prod b2 lab-app-b101
lab-cust-c-test c1 lab-app-b103
NODES

#!/usr/bin/env bash
# SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
# Records the data of the browser demo again (PSCP-127, docs/96): the invented company lives through three months on the
# real API, engine and database, then every answer the interface asks for is written to src/Web/src/demo/recording.json.
# Run it after a change of the API contract or of the evidence engine. Needs Docker and the .NET SDK; about two minutes.
set -euo pipefail
cd "$(dirname "$0")/.."

out="$PWD/src/Web/src/demo/recording.json"
new="$(mktemp)"
trap 'rm -f "$new"' EXIT
AFTORY_DEMO_OUT="$new" dotnet test tests/IntegrationTests --filter FullyQualifiedName~DemoRecording --nologo
mkdir -p "$(dirname "$out")"
cp "$new" "$out"
chmod 644 "$out"
echo "Recorded: $out ($(du -h "$out" | cut -f1))"

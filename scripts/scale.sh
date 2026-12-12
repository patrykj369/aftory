#!/usr/bin/env bash
# SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
# Scale test of the pilot (T-NFR-01, NFR-03–06, PSCP-051, docs/48 §6). Needs Docker for the PostgreSQL container.
# Full scale by default: 5 organisations × 500 installations × 3 nodes, 50 releases, 100 000 runtime events each.
# Smaller runs: AFTORY_SCALE_TENANTS, AFTORY_SCALE_INSTALLATIONS, AFTORY_SCALE_NODES_PER_INSTALLATION, AFTORY_SCALE_RELEASES,
# AFTORY_SCALE_EVENTS, AFTORY_SCALE_SENDERS, AFTORY_SCALE_READ_SECONDS, AFTORY_SCALE_READ_INGEST_RATE.
# Worker loops side by side: AFTORY_SCALE_WORKERS (default 1). Database settings: AFTORY_SCALE_PG unset (test defaults,
# fsync off), durable (production durability, image defaults) or tuned (deploy/postgres/aftory.conf, as in Compose).
# Results: artifacts/scale/results.md (or the directory in AFTORY_SCALE).
set -euo pipefail

root="$(cd "$(dirname "$0")/.." && pwd)"
export AFTORY_SCALE="${AFTORY_SCALE:-$root/artifacts/scale}"
mkdir -p "$AFTORY_SCALE"
dotnet build "$root/tests/IntegrationTests" -c Release --nologo -v quiet
dotnet test "$root/tests/IntegrationTests" -c Release --no-build --nologo --filter "FullyQualifiedName~ScaleTests"
echo "Results: $AFTORY_SCALE/results.md"

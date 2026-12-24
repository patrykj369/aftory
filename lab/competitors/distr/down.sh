#!/usr/bin/env bash
# SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
# Removes everything the Distr part of the comparison started: agents, the deployed lab applications and Distr itself.
set -euo pipefail
for n in a1 b1 b2 c1; do docker compose -p "aftory-compare-agent-$n" down -v >/dev/null 2>&1 || true; done
for image in b101 b102 b103 1.4.0 1.4.1; do
  docker ps -aq --filter "ancestor=aftory-compare/app:$image" | xargs -r docker rm -f >/dev/null
done
docker compose -p distr-quickstart down -v >/dev/null 2>&1 || true

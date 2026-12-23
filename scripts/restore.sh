#!/usr/bin/env bash
# SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
# Restore of an Aftory Compose stack from scripts/backup.sh (NFR-07, T-NFR-02, PSCP-051, docs/48).
# Replaces the database and the raw-data volume with the backup, then runs "Aftory.Api verify" and compares
# its counts with the ones recorded at backup time.
# Usage: scripts/restore.sh <backup-dir> --yes [--no-start]   (--yes: the current data is replaced; there is no undo)
set -euo pipefail

root="$(cd "$(dirname "$0")/.." && pwd)"
# The development stack by default; the self-hosted distribution (deploy/aftoryctl) points these at its own files.
compose=(docker compose -f "${AFTORY_COMPOSE_FILE:-$root/infra/compose/compose.yaml}")
if [ -n "${AFTORY_ENV_FILE:-}" ]; then compose+=(--env-file "$AFTORY_ENV_FILE"); fi
dir="${1:?Usage: scripts/restore.sh <backup-dir> --yes [--no-start]}"
[ "${2:-}" = "--yes" ] || { echo "This replaces the current database and documents. Run again with --yes." >&2; exit 2; }
# --no-start: leave api, worker and web stopped (aftoryctl rollback starts the previous version itself).
start=1
[ "${3:-}" = "--no-start" ] && start=0
dir="$(cd "$dir" && pwd)"

started=$(date +%s)
echo "==> check the backup against its manifest"
for f in db.dump raw-data.tar; do
  if [ -f "$dir/$f.gpg" ] && [ ! -f "$dir/$f" ]; then
    gpg --batch --yes --decrypt --output "$dir/$f" "$dir/$f.gpg"
  fi
done
(cd "$dir" && grep -E '^[0-9a-f]{64}  ' manifest.txt | grep -v '\.gpg$' | sha256sum -c -) || {
  # Encrypted backups record the hash of the .gpg files; check those instead.
  (cd "$dir" && grep -E '^[0-9a-f]{64}  ' manifest.txt | sha256sum -c -)
}

db_user="$("${compose[@]}" exec -T db printenv POSTGRES_USER)"
db_name="$("${compose[@]}" exec -T db printenv POSTGRES_DB)"

echo "==> stop api and worker"
"${compose[@]}" stop api worker web

echo "==> database"
"${compose[@]}" exec -T db psql -U "$db_user" -d postgres -v ON_ERROR_STOP=1 \
  -c "DROP DATABASE IF EXISTS \"$db_name\" WITH (FORCE)" -c "CREATE DATABASE \"$db_name\" OWNER \"$db_user\""
# Without the grants: roles are not part of a dump, and "migrate" grants the runtime roles again (PSCP-059).
"${compose[@]}" exec -T db pg_restore -U "$db_user" -d "$db_name" --no-owner --no-acl --exit-on-error < "$dir/db.dump"

echo "==> raw documents"
api="$("${compose[@]}" ps -aq api)"
db_image="$(docker inspect -f '{{.Config.Image}}' "$("${compose[@]}" ps -q db)")"
docker run --rm --user 0 --entrypoint sh --volumes-from "$api" -v "$dir:/backup:ro" "$db_image" \
  -c 'find /data -mindepth 1 -delete && tar -C /data -xpf /backup/raw-data.tar'

if [ "$start" = 0 ]; then
  echo "Data restored from $dir in $(( $(date +%s) - started )) s; services left stopped."
  exit 0
fi

echo "==> runtime roles and grants (migrate)"
"${compose[@]}" run --rm migrate

echo "==> start and verify"
"${compose[@]}" start api worker web
for _ in $(seq 1 60); do
  "${compose[@]}" exec -T api dotnet Aftory.Api.dll healthcheck >/dev/null 2>&1 && break
  sleep 2
done
"${compose[@]}" exec -T api dotnet Aftory.Api.dll verify | tee "$dir/verify-after.txt"
finished=$(date +%s)

if [ -f "$dir/verify-before.txt" ]; then
  if diff <(grep -E '^(rows|documents|history)' "$dir/verify-before.txt") <(grep -E '^(rows|documents|history)' "$dir/verify-after.txt"); then
    echo "Counts match the backup."
  else
    echo "Counts differ from the backup (see above)." >&2
    exit 1
  fi
fi
echo "Restored from $dir in $((finished - started)) s"

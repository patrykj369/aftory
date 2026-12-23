#!/usr/bin/env bash
# SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
# Backup of a running Aftory Compose stack (NFR-07, PSCP-051, docs/48):
#   PostgreSQL dump (custom format) + the raw-data volume (original SBOMs, finding reports, import files)
#   + a manifest with SHA-256 of both and the counts printed by "Aftory.Api verify".
# Usage: scripts/backup.sh [target-dir]        (default: ./backups)
# Optional: AFTORY_BACKUP_GPG_RECIPIENT=<key id>  encrypts both files with gpg for that recipient.
# The dump holds the data protection keys (they live in the database), so keep backups as private as the database.
set -euo pipefail

root="$(cd "$(dirname "$0")/.." && pwd)"
# The development stack by default; the self-hosted distribution (deploy/aftoryctl) points these at its own files.
compose=(docker compose -f "${AFTORY_COMPOSE_FILE:-$root/infra/compose/compose.yaml}")
if [ -n "${AFTORY_ENV_FILE:-}" ]; then compose+=(--env-file "$AFTORY_ENV_FILE"); fi
target="${1:-$root/backups}"
stamp="$(date -u +%Y%m%dT%H%M%SZ)"
dir="$target/aftory-$stamp"
mkdir -p "$dir"
chmod 700 "$dir"

db_user="$("${compose[@]}" exec -T db printenv POSTGRES_USER)"
db_name="$("${compose[@]}" exec -T db printenv POSTGRES_DB)"
api="$("${compose[@]}" ps -q api)"
[ -n "$api" ] || { echo "The api service is not running." >&2; exit 1; }

started=$(date +%s)
echo "==> verify before backup"
"${compose[@]}" exec -T api dotnet Aftory.Api.dll verify | tee "$dir/verify-before.txt"

echo "==> database dump"
"${compose[@]}" exec -T db pg_dump -U "$db_user" -d "$db_name" -Fc --no-owner > "$dir/db.dump"

echo "==> raw documents"
# The image of the db service has tar and is already on the machine; no other image is pulled.
db_image="$(docker inspect -f '{{.Config.Image}}' "$("${compose[@]}" ps -q db)")"
docker run --rm --user 0 --entrypoint tar --volumes-from "$api" -v "$dir:/backup" "$db_image" -C /data -cf /backup/raw-data.tar .

if [ -n "${AFTORY_BACKUP_GPG_RECIPIENT:-}" ]; then
  for f in db.dump raw-data.tar; do
    gpg --batch --yes --encrypt --recipient "$AFTORY_BACKUP_GPG_RECIPIENT" --output "$dir/$f.gpg" "$dir/$f"
    rm -f "$dir/$f"
  done
fi

finished=$(date +%s)
{
  echo "created_utc=$stamp"
  echo "seconds=$((finished - started))"
  echo "migration=$("${compose[@]}" exec -T db psql -U "$db_user" -d "$db_name" -tAc 'SELECT max("MigrationId") FROM aftory.__ef_migrations_history' 2>/dev/null || echo unknown)"
  (cd "$dir" && sha256sum db.dump* raw-data.tar*)
} > "$dir/manifest.txt"
chmod 600 "$dir"/*
echo "Backup written to $dir in $((finished - started)) s"

#!/usr/bin/env bash
# SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
# T-HOST-01 (PSCP-056, docs/49 §8): the self-hosted distribution end to end on this machine, from release bundles,
# the way an operator runs it. Clean installation with TLS, a new organisation, backup and restore, an upgrade,
# a failed upgrade that rolls back by itself, a killed worker, a database restart and a full stop and start.
#
#   scripts/host-test.sh               builds two bundles (two versions of this tree) and runs everything
#   AFTORY_HOST_TEST_SKIP_BUILD=1      reuse dist/ bundles from an earlier run
#
# Run as root (sudo), as INSTALL.md §4 says. Needs Docker with Compose and buildx, openssl and curl. Uses its own Compose project (aftory-hosttest), ports
# 127.0.0.1:18080/18443 and a scratch directory; removes its containers and volumes at the end. Writes
# artifacts/host-test/results.md. Login through a real identity provider is not part of it (docs/49 §8).
set -euo pipefail

root="$(cd "$(dirname "$0")/.." && pwd)"
v1="0.0.1-hosttest.1"
v2="0.0.1-hosttest.2"
broken="0.0.1-hosttest.3-broken"
work="$(mktemp -d /tmp/aftory-host-test.XXXXXX)"
out="$root/artifacts/host-test"
mkdir -p "$out"
results="$out/results.md"
export COMPOSE_PROJECT_NAME=aftory-hosttest
https="https://127.0.0.1:18443"
failed=0
started=$(date +%s)

{
  echo "# T-HOST-01 self-hosted distribution ($(date -u +%Y-%m-%dT%H:%MZ))"
  echo
  echo "- Machine: $(nproc) CPUs, $(awk '/MemTotal/ {printf "%.0f GB", $2/1048576}' /proc/meminfo) RAM, $(. /etc/os-release && echo "$PRETTY_NAME")"
  echo "- $(docker --version); $(docker compose version)"
  echo "- Source: $(git -C "$root" rev-parse --short HEAD)$(git -C "$root" diff --quiet || echo ' + uncommitted changes')"
  echo
  echo "| Step | Expected | Result |"
  echo "|---|---|---|"
} > "$results"

check() {
  local step="$1" expected="$2" actual="$3" ok="$4"
  local mark=PASS
  [ "$ok" = 1 ] || { mark=FAIL; failed=1; }
  printf '| %s | %s | %s: %s |\n' "$step" "$expected" "$mark" "$actual" >> "$results"
  printf '[%s] %s: %s\n' "$mark" "$step" "$actual"
}

cleanup() {
  docker rm -f aftory-hosttest-idp aftory-hosttest-squatter >/dev/null 2>&1 || true
  for dir in "$work"/install; do
    [ -f "$dir/compose.yaml" ] && (cd "$dir" && docker compose -f compose.yaml --env-file .env down -v --remove-orphans >/dev/null 2>&1 || true)
  done
  rm -rf "$work"
}
trap cleanup EXIT

if [ -z "${AFTORY_HOST_TEST_SKIP_BUILD:-}" ]; then
  # Test versions have no section in CHANGELOG.md; the checks and the image scan are for real releases only.
  AFTORY_TEST_BUNDLE=1 "$root/scripts/release.sh" "$v1"
  AFTORY_TEST_BUNDLE=1 "$root/scripts/release.sh" "$v2"
fi

# With AFTORY_HOST_TEST_SKIP_BUILD the images of an earlier run are gone from Docker; take them from the bundle.
docker image inspect "aftory/api:$v2" >/dev/null 2>&1 || docker load -q -i "$root/dist/aftory-$v2/images/aftory-images-$v2.tar" >/dev/null

# A third bundle whose migration fails, to see the upgrade roll back by itself.
cp -a "$root/dist/aftory-$v2" "$work/aftory-$broken"
printf '%s\n' "$broken" > "$work/aftory-$broken/VERSION"
echo "- A change of the broken version" >> "$work/aftory-$broken/CHANGELOG.md"
rm "$work/aftory-$broken"/images/*.tar
printf 'FROM aftory/api:%s\nENTRYPOINT ["sh", "-c", "echo simulated migration failure >&2; exit 3"]\n' "$v2" |
  docker build -q -t "aftory/api:$broken" - >/dev/null
docker tag "aftory/worker:$v2" "aftory/worker:$broken"
docker tag "aftory/web:$v2" "aftory/web:$broken"
docker tag "aftory/db:$v2" "aftory/db:$broken"
docker save -o "$work/aftory-$broken/images/aftory-images-$broken.tar" "aftory/api:$broken" "aftory/worker:$broken" "aftory/web:$broken" "aftory/db:$broken"
(cd "$work/aftory-$broken" && find . -type f ! -name SHA256SUMS -print0 | sort -z | xargs -0 sha256sum > SHA256SUMS)
# The images must come from the bundles, not from the build cache of this machine.
docker image rm "aftory/api:$broken" "aftory/worker:$broken" "aftory/web:$broken" "aftory/db:$broken" \
  "aftory/api:$v1" "aftory/worker:$v1" "aftory/web:$v1" "aftory/db:$v1" \
  "aftory/api:$v2" "aftory/worker:$v2" "aftory/web:$v2" "aftory/db:$v2" >/dev/null 2>&1 || true

# ---- 1. clean installation --------------------------------------------------------------------------------------------
tar -C "$work" -xzf "$root/dist/aftory-$v1.tar.gz"
mv "$work/aftory-$v1" "$work/install"
cd "$work/install"
ctl="$work/install/aftoryctl"

if "$ctl" install >/dev/null 2>"$work/err"; then refused=0; else refused=1; fi
check "1 install before .env is filled in" "refused with instructions" "$(tail -1 "$work/err" | cut -c1-90)" "$refused"
[ "$(stat -c %a .env)" = 600 ] && mode=1 || mode=0
secrets=$(grep -cE '^(POSTGRES_PASSWORD|AFTORY_DB_API_PASSWORD|AFTORY_DB_WORKER_PASSWORD|AFTORY_DATA_PROTECTION_KEY)=.{20,}' .env)
check "1 .env" "written with mode 600, generated database passwords and data-protection key" "mode $(stat -c %a .env), $secrets of 4 secrets set" "$([ "$mode" = 1 ] && [ "$secrets" = 4 ] && echo 1 || echo 0)"

sed -i 's|^AFTORY_PUBLIC_URL=.*|AFTORY_PUBLIC_URL=https://localhost:18443|; s|^AFTORY_HTTP_PORT=.*|AFTORY_HTTP_PORT=18080|; s|^AFTORY_HTTPS_PORT=.*|AFTORY_HTTPS_PORT=18443|; s|^AFTORY_BIND_ADDRESS=.*|AFTORY_BIND_ADDRESS=127.0.0.1|' .env
openssl req -x509 -newkey rsa:2048 -nodes -days 2 -subj "/CN=localhost" -keyout tls/tls.key -out tls/tls.crt >/dev/null 2>&1
chmod 600 tls/tls.key
t0=$(date +%s)
"$ctl" install > "$work/install.log" 2>&1 && ok=1 || ok=0
check "1 install $v1" "images from the bundle, all services healthy" "$(( $(date +%s) - t0 )) s, $(docker compose -f compose.yaml --env-file .env ps --format '{{.Service}}={{.Health}}' | grep -v '^migrate' | tr '\n' ' ')" "$ok"
[ "$ok" = 1 ] || { cat "$work/install.log"; exit 1; }

code=$(curl -sk -o /dev/null -w '%{http_code}' "$https/health/ready")
hsts=$(curl -skI "$https/" | grep -ci '^strict-transport-security')
check "1 HTTPS" "health 200, HSTS on the page" "health $code, HSTS header $hsts" "$([ "$code" = 200 ] && [ "$hsts" = 1 ] && echo 1 || echo 0)"
redirect=$(curl -s -o /dev/null -w '%{http_code} %{redirect_url}' "http://127.0.0.1:18080/campaigns")
check "1 HTTP" "308 to https" "$redirect" "$([[ "$redirect" == 308\ https://* ]] && echo 1 || echo 0)"
ops=$(curl -sk -o /dev/null -w '%{http_code}' "$https/health/operations")
check "1 operations endpoint from outside" "404" "$ops" "$([ "$ops" = 404 ] && echo 1 || echo 0)"
dbport=$(docker compose -f compose.yaml --env-file .env port db 5432 2>/dev/null || true)
[ "$dbport" = ":0" ] && dbport=""
check "1 database port" "not published" "${dbport:-none}" "$([ -z "$dbport" ] && echo 1 || echo 0)"
envmode=$(docker compose -f compose.yaml --env-file .env exec -T api printenv ASPNETCORE_ENVIRONMENT)
check "1 production mode" "ASPNETCORE_ENVIRONMENT=Production (no development endpoints)" "$envmode" "$([ "$envmode" = Production ] && echo 1 || echo 0)"
me=$(curl -sk -o /dev/null -w '%{http_code}' "$https/api/v1/me")
check "1 API without a session" "401" "$me" "$([ "$me" = 401 ] && echo 1 || echo 0)"

# PSCP-155: without an identity provider people have accounts in Aftory; with one, passwords go away by themselves.
methods() { curl -sk "$https/api/v1/auth/methods"; }
check "1 no identity provider" "accounts in Aftory are the way to sign in" "$(methods)" "$([[ "$(methods)" == *'"provider":false,"password":true'* ]] && echo 1 || echo 0)"

# PSCP-115: an identity provider whose certificate comes from the company's own authority. Signing in starts with a
# request to it, so the redirect to its sign-in page proves that the connection was accepted.
dc() { docker compose -f "$work/install/compose.yaml" --env-file "$work/install/.env" "$@"; }
idp="$work/idp"; mkdir -p "$idp"
openssl req -x509 -newkey rsa:2048 -nodes -days 2 -subj "/CN=Host Test Internal CA" -keyout "$idp/ca.key" -out "$idp/ca.crt" >/dev/null 2>&1
openssl req -newkey rsa:2048 -nodes -subj "/CN=idp.hosttest" -keyout "$idp/idp.key" -out "$idp/idp.csr" >/dev/null 2>&1
printf 'subjectAltName=DNS:idp.hosttest\n' > "$idp/san"
openssl x509 -req -in "$idp/idp.csr" -CA "$idp/ca.crt" -CAkey "$idp/ca.key" -CAcreateserial -days 2 -extfile "$idp/san" -out "$idp/idp.crt" >/dev/null 2>&1
cat > "$idp/default.conf" <<'CONF'
server {
  listen 8443 ssl;
  ssl_certificate /idp/idp.crt;
  ssl_certificate_key /idp/idp.key;
  location = /.well-known/openid-configuration {
    default_type application/json;
    return 200 '{"issuer":"https://idp.hosttest:8443","authorization_endpoint":"https://idp.hosttest:8443/authorize","token_endpoint":"https://idp.hosttest:8443/token"}';
  }
}
CONF
chmod 755 "$work" "$idp"; chmod 644 "$idp"/*
docker run -d --name aftory-hosttest-idp --network "${COMPOSE_PROJECT_NAME}_default" --network-alias idp.hosttest \
  -v "$idp:/idp:ro" -v "$idp/default.conf:/etc/nginx/conf.d/default.conf:ro" "aftory/web:$v1" >/dev/null
sed -i 's|^AFTORY_OIDC_AUTHORITY=.*|AFTORY_OIDC_AUTHORITY=https://idp.hosttest:8443|; s|^AFTORY_OIDC_CLIENT_SECRET=.*|AFTORY_OIDC_CLIENT_SECRET=host-test-not-a-secret|; s|^AFTORY_DEPENDENCY_TRACK_URL_1=.*|AFTORY_DEPENDENCY_TRACK_URL_1=https://dtrack.hosttest|; s|^AFTORY_JIRA_URL_2=.*|AFTORY_JIRA_URL_2=https://jira.hosttest|' .env
(umask 077; echo 'Operations__OutboxLag=00:07:00' > advanced.env)
"$ctl" up >/dev/null 2>&1
login() { curl -sk -o /dev/null -w '%{http_code} %{redirect_url}' "$https/api/v1/auth/login" | cut -c1-60; }
without=$(login)
cp "$idp/ca.crt" tls/ca/company.crt
dc restart api worker >/dev/null 2>&1
for _ in $(seq 1 60); do [ "$(curl -sk -o /dev/null -w '%{http_code}' "$https/health/ready")" = 200 ] && break; sleep 2; done
with=$(login)
check "1 own certificate authority" "sign-in refused while the identity provider's authority is unknown, works with it in tls/ca" "without: $without; with: $with" \
  "$([[ "$without" != 302* ]] && [[ "$with" == 302\ https://idp.hosttest:8443/authorize* ]] && echo 1 || echo 0)"
check "1 identity provider alone" "with a provider set, passwords are off until AFTORY_LOCAL_ACCOUNTS=true" "$(methods)" \
  "$([[ "$(methods)" == *'"password":false'* ]] && echo 1 || echo 0)"
# Another container takes the address of the stopped API: the web server must find the API at its new one by itself.
address() { docker inspect -f '{{range .NetworkSettings.Networks}}{{.IPAddress}}{{end}}' "$(dc ps -q api)"; }
was="$(address)"
dc stop api >/dev/null 2>&1
docker run -d --rm --name aftory-hosttest-squatter --network "${COMPOSE_PROJECT_NAME}_default" --entrypoint sleep "aftory/web:$v1" 300 >/dev/null
dc start api >/dev/null 2>&1
moved="$(address)"
for _ in $(seq 1 45); do [ "$(curl -sk -o /dev/null -w '%{http_code}' "$https/health/ready")" = 200 ] && break; sleep 2; done
code=$(curl -sk -o /dev/null -w '%{http_code}' "$https/health/ready")
check "1 API with another address" "the web server finds it by itself" "API $was -> $moved, health $code" "$([ "$was" != "$moved" ] && [ "$code" = 200 ] && echo 1 || echo 0)"
settings() { dc exec -T "$1" printenv DependencyTrack__AllowedBaseUrls__0 Jira__AllowedBaseUrls__1 Operations__OutboxLag | tr '\n' ' '; }
wanted="https://dtrack.hosttest https://jira.hosttest 00:07:00 "
check "1 integration addresses and advanced.env" "Dependency-Track, Jira and a setting from advanced.env reach the API and the worker" "api: $(settings api); worker: $(settings worker)" \
  "$([ "$(settings api)" = "$wanted" ] && [ "$(settings worker)" = "$wanted" ] && echo 1 || echo 0)"

# PSCP-059: runtime roles, row-level security, encrypted data-protection keys.
sql() { docker compose -f "$work/install/compose.yaml" --env-file "$work/install/.env" exec -T db psql -U aftory -d aftory -tAc "$1"; }
# A forged session cookie makes the API open its key ring, which creates the first key.
curl -sk -o /dev/null -H 'Cookie: __Host-aftory=forged' "$https/api/v1/me"
roles=$(sql "SELECT string_agg(DISTINCT usename, ',' ORDER BY usename) FROM pg_stat_activity WHERE usename IN ('aftory_api', 'aftory_worker', 'aftory') AND backend_type = 'client backend' AND pid <> pg_backend_pid()")
check "1 database roles" "API as aftory_api, worker as aftory_worker, owner only for migrate" "connected: $roles" "$([ "$roles" = aftory_api,aftory_worker ] && echo 1 || echo 0)"
# PSCP-082: the database runs with postgres/aftory.conf (docs/48 §5a), durable writes untouched.
pgset=$(sql "SELECT current_setting('shared_buffers') || ' jit=' || current_setting('jit') || ' fsync=' || current_setting('fsync') || ' synchronous_commit=' || current_setting('synchronous_commit')")
check "1 PostgreSQL settings" "postgres/aftory.conf applied: shared_buffers 1GB, jit off, fsync and synchronous_commit on" "$pgset" \
  "$([ "$pgset" = "1GB jit=off fsync=on synchronous_commit=on" ] && echo 1 || echo 0)"
dbuser=$(docker compose -f compose.yaml --env-file .env exec -T db sh -c 'id -un; grep -o " / [a-z0-9]* r[ow]," /proc/mounts; command -v gosu || true' | tr '\n' ' ')
check "1 database container" "postgres user, read-only file system, no gosu" "$dbuser" "$([[ "$dbuser" == postgres*" ro, " ]] && echo 1 || echo 0)"
policies=$(sql "SELECT count(*) FROM pg_policies WHERE schemaname = 'aftory' AND policyname = 'tenant_isolation'")
open_tables=$(sql "SELECT count(*) FROM pg_class c JOIN pg_namespace n ON n.oid = c.relnamespace JOIN pg_attribute a ON a.attrelid = c.oid AND a.attname = 'tenant_id' WHERE n.nspname = 'aftory' AND c.relkind = 'r' AND NOT c.relrowsecurity")
check "1 row-level security" "a policy on every table with tenant_id" "$policies policies, $open_tables tables without" "$([ "$policies" -ge 50 ] && [ "$open_tables" = 0 ] && echo 1 || echo 0)"
keys=$(sql "SELECT count(*) FROM aftory.data_protection_keys")
plain=$(sql "SELECT count(*) FROM aftory.data_protection_keys WHERE xml NOT LIKE '%aftoryEncryptedKey%' OR xml LIKE '%<masterKey%'")
check "1 data-protection keys" "stored encrypted with the key from .env" "$keys keys, $plain readable without it" "$([ "$keys" -ge 1 ] && [ "$plain" = 0 ] && echo 1 || echo 0)"

# ---- 2. organisation, status --------------------------------------------------------------------------------------------
"$ctl" create-tenant acme "Acme Software" Olga Owner owner@hosttest.example > "$work/tenant.txt"
noise=$(grep -c '"LogLevel"\|^Error' "$work/tenant.txt" || true)
check "2 create-tenant" "organisation and a one-time invitation with the whole address, nothing else on the screen" "$(grep -c 'https://.*/invite#token=' "$work/tenant.txt") invitation printed, $noise log lines" \
  "$(grep -q 'https://.*/invite#token=' "$work/tenant.txt" && [ "$noise" = 0 ] && echo 1 || echo 0)"
# PSCP-155 and 157: both ways to sign in at once, and the whole way of a first administrator, who only sets a password.
sed -i 's|^AFTORY_LOCAL_ACCOUNTS=.*|AFTORY_LOCAL_ACCOUNTS=true|' .env
"$ctl" up >/dev/null 2>&1
jar="$work/cookies"; login_as="owner@hosttest.example"; phrase="$(openssl rand -hex 12)"; other="$(openssl rand -hex 12)"
post() { curl -sk -o /dev/null -w '%{http_code}' -c "$jar" -H 'Content-Type: application/json' -d "$2" "$https/api/v1/auth/password/$1"; }
token=$(grep -o 'token=[^[:space:]]*' "$work/tenant.txt" | cut -d= -f2)
joined=$(post register "{\"token\":\"$token\",\"password\":\"$phrase\"}")
session=$(curl -sk -o /dev/null -w '%{http_code}' -b "$jar" "$https/api/v1/me")
reset=$("$ctl" password-link "$login_as" | grep -o 'token=[^[:space:]]*' | cut -d= -f2)
renewed=$(post reset "{\"token\":\"$reset\",\"newPassword\":\"$other\"}")
old=$(post sign-in "{\"login\":\"$login_as\",\"password\":\"$phrase\"}")
new=$(post sign-in "{\"login\":\"$login_as\",\"password\":\"$other\"}")
check "2 account in Aftory" "invitation, session, operator's link for a new password, old password refused" "register $joined, me $session, reset $renewed, old $old, new $new" \
  "$([ "$joined $session $renewed $old $new" = "204 200 204 401 204" ] && echo 1 || echo 0)"
sleep 35
"$ctl" status > "$work/status.txt" 2>&1 && st=0 || st=$?
check "2 status" "all healthy, operations ok (exit 0)" "exit $st, $(grep -o '"status": *"[a-z]*"' "$work/status.txt" | head -1)" "$([ "$st" = 0 ] && echo 1 || echo 0)"

# Upgrade history as migrate records it (PSCP-081), oldest first.
upgrade_history() { docker compose -f "$work/install/compose.yaml" --env-file "$work/install/.env" exec -T db sh -c 'psql -U "$POSTGRES_USER" -d "$POSTGRES_DB" -Atc "SELECT string_agg(version, chr(44) ORDER BY installed_at) FROM aftory.instance_versions"'; }
running() { curl -sk "$https/api/v1/system/info" | sed -n 's/.*"version":"\([^"]*\)".*/\1/p'; }
tenants() { docker compose -f "$work/install/compose.yaml" --env-file "$work/install/.env" exec -T api dotnet Aftory.Api.dll verify | awk '/^rows tenants:/ {print $3}'; }

# ---- 3. backup and restore -----------------------------------------------------------------------------------------------
t0=$(date +%s)
"$ctl" backup > "$work/backup.log" 2>&1 && ok=1 || ok=0
backup="$(ls -dt backups/aftory-* | head -1)"
check "3 backup" "dump, documents and manifest, mode 700" "$(( $(date +%s) - t0 )) s, $(ls "$backup" | tr '\n' ' '), dir $(stat -c %a "$backup")" "$ok"
"$ctl" create-tenant beta "Beta Systems" >/dev/null
before=$(tenants)
t0=$(date +%s)
"$ctl" restore "$backup" --yes > "$work/restore.log" 2>&1 && ok=1 || ok=0
after=$(tenants)
check "3 restore" "data as at the backup (the later organisation is gone), counts match" "$(( $(date +%s) - t0 )) s, tenants $before -> $after, $(grep -c 'Counts match' "$work/restore.log") match" \
  "$([ "$ok" = 1 ] && [ "$before" = 2 ] && [ "$after" = 1 ] && echo 1 || echo 0)"

# PSCP-052 (docs/50 §3, §5): the smoke test, and the purge of an organisation on the production stack.
"$ctl" smoke > "$work/smoke.log" 2>&1 && st=0 || st=$?
fails=$(grep -c '^  FAIL' "$work/smoke.log" || true)
check "3 smoke" "every check passes except the 2-day test certificate (expires within 14 days)" "exit $st, $fails failed: $(grep '^  FAIL' "$work/smoke.log" | sed 's/^  FAIL  //' | tr '\n' ';')" \
  "$([ "$st" = 1 ] && [ "$fails" = 1 ] && grep -q '^  FAIL  certificate' "$work/smoke.log" && echo 1 || echo 0)"
"$ctl" create-tenant omega "Omega Pilot" >/dev/null
printf 'wrong\n' | "$ctl" purge-tenant omega > "$work/purge-refused.log" 2>&1 && refused=0 || refused=1
printf 'omega\n' | "$ctl" purge-tenant omega > "$work/purge.log" 2>&1 && ok=1 || ok=0
purged=$(sql "SELECT count(*) FROM aftory.audit_events WHERE tenant_id IS NULL AND action = 'tenant.purged'")
left=$(sql "SELECT count(*) FROM aftory.tenants WHERE slug = 'omega'")
check "3 purge-tenant" "refused without the slug typed again; then backup, organisation removed, one platform audit row" \
  "refused $refused, exit $([ "$ok" = 1 ] && echo 0 || echo 'non-zero'), omega rows $left, audit $purged, tenants $(tenants), $(grep -c 'Purged tenant' "$work/purge.log") purged" \
  "$([ "$refused" = 1 ] && [ "$ok" = 1 ] && [ "$left" = 0 ] && [ "$purged" = 1 ] && [ "$(tenants)" = 1 ] && echo 1 || echo 0)"

# ---- 4. upgrade -------------------------------------------------------------------------------------------------------------
tar -C "$work" -xzf "$root/dist/aftory-$v2.tar.gz"
echo "an older version" | tee CHANGELOG.md > INSTALL.md
# An older .env without the runtime role passwords: upgrade generates them and migrate gives the roles the new ones.
sed -i 's|^AFTORY_DB_API_PASSWORD=.*|AFTORY_DB_API_PASSWORD=|; s|^AFTORY_DB_WORKER_PASSWORD=.*|AFTORY_DB_WORKER_PASSWORD=|' .env
t0=$(date +%s)
"$ctl" upgrade "$work/aftory-$v2" > "$work/upgrade.log" 2>&1 && ok=1 || ok=0
version=$(grep '^AFTORY_VERSION=' .env | cut -d= -f2)
image=$(docker inspect -f '{{.Config.Image}}' "$(docker compose -f compose.yaml --env-file .env ps -q api)")
check "4 upgrade $v1 -> $v2" "missing role passwords generated, backup first, new images, healthy, verify consistent, data kept, the application reports $v2 and records the upgrade history" "$(( $(date +%s) - t0 )) s, .env $version, api $image, tenants $(tenants), $(grep -c '^consistent' "$work/upgrade.log") consistent, running $(running), history $(upgrade_history)" \
  "$([ "$ok" = 1 ] && [ "$version" = "$v2" ] && [ "$image" = "aftory/api:$v2" ] && [ "$(tenants)" = 1 ] && [ "$(running)" = "$v2" ] && [ "$(upgrade_history)" = "$v1,$v2" ] && echo 1 || echo 0)"

documents() { local n=0 f; for f in INSTALL.md INSTALL.pl.md RUNBOOK.md RUNBOOK.pl.md SECURITY.md SECURITY_INFORMATION.md CHANGELOG.md LICENSE.md NOTICE.md AFTORY_COMMUNITY.md AFTORY_COMMUNITY.en.md; do
  cmp -s "$f" "$work/aftory-$v2/$f" && n=$((n + 1)); done; echo "$n"; }
check "4 documents and own settings" "guides and changes of $v2, advanced.env and tls/ca kept" "$(documents) of 11 documents, advanced.env $(cat advanced.env), $(ls tls/ca | tr '\n' ' ')" \
  "$([ "$(documents)" = 11 ] && [ "$(cat advanced.env)" = Operations__OutboxLag=00:07:00 ] && [ -f tls/ca/company.crt ] && echo 1 || echo 0)"

# PSCP-082: a second worker from .env (docs/48 §5), then back to one for the failure tests below.
workers_healthy() { local n=0 id; for id in $(docker compose -f compose.yaml --env-file .env ps -q worker); do
  [ "$(docker inspect -f '{{.State.Health.Status}}' "$id")" = healthy ] && n=$((n + 1)); done; echo "$n"; }
grep -q '^AFTORY_WORKERS=' .env || echo 'AFTORY_WORKERS=1' >> .env
sed -i 's|^AFTORY_WORKERS=.*|AFTORY_WORKERS=2|' .env
docker compose -f compose.yaml --env-file .env up -d worker >/dev/null 2>&1
for _ in $(seq 1 60); do [ "$(workers_healthy)" = 2 ] && break; sleep 3; done
two=$(workers_healthy)
"$ctl" status > "$work/status2.txt" 2>&1 && st=0 || st=$?
check "4 two workers" "AFTORY_WORKERS=2 starts a second worker, both healthy, status ok" "$two healthy, status exit $st" "$([ "$two" = 2 ] && [ "$st" = 0 ] && echo 1 || echo 0)"
sed -i 's|^AFTORY_WORKERS=.*|AFTORY_WORKERS=1|' .env
docker compose -f compose.yaml --env-file .env up -d worker >/dev/null 2>&1

# ---- 5. failed upgrade rolls back --------------------------------------------------------------------------------------------
"$ctl" create-tenant gamma "Gamma Labs" >/dev/null
t0=$(date +%s)
"$ctl" upgrade "$work/aftory-$broken" > "$work/broken.log" 2>&1 && ok=0 || ok=1
version=$(grep '^AFTORY_VERSION=' .env | cut -d= -f2)
image=$(docker inspect -f '{{.Config.Image}}' "$(docker compose -f compose.yaml --env-file .env ps -q api)")
health=$(docker inspect -f '{{.State.Health.Status}}' "$(docker compose -f compose.yaml --env-file .env ps -q api)")
check "5 failing upgrade to $broken" "refused, rolled back to $v2 with its documents and the data from just before" "$(( $(date +%s) - t0 )) s, exit $([ "$ok" = 1 ] && echo non-zero || echo 0), .env $version, api $image $health, tenants $(tenants), $(documents) of 11 documents" \
  "$([ "$ok" = 1 ] && [ "$version" = "$v2" ] && [ "$image" = "aftory/api:$v2" ] && [ "$health" = healthy ] && [ "$(tenants)" = 2 ] && [ "$(documents)" = 11 ] && echo 1 || echo 0)"

# ---- 6. failures ---------------------------------------------------------------------------------------------------------------
# A crash, not "docker kill": Docker treats kill as a deliberate stop and does not restart.
worker=$(docker compose -f compose.yaml --env-file .env ps -q worker)
kill -9 "$(docker inspect -f '{{.State.Pid}}' "$worker")"
sleep 5
for _ in $(seq 1 60); do
  [ "$(docker inspect -f '{{.State.Health.Status}}' "$worker")" = healthy ] && break
  sleep 2
done
check "6 worker crashed (SIGKILL)" "restarted by Docker, healthy again" "restarts $(docker inspect -f '{{.RestartCount}}' "$worker"), $(docker inspect -f '{{.State.Health.Status}}' "$worker")" \
  "$([ "$(docker inspect -f '{{.State.Health.Status}}' "$worker")" = healthy ] && echo 1 || echo 0)"

docker compose -f compose.yaml --env-file .env stop worker >/dev/null
docker compose -f compose.yaml --env-file .env exec -T api dotnet Aftory.Api.dll operations > "$work/silent.txt" 2>&1 && st=0 || st=$?
sleep 125
docker compose -f compose.yaml --env-file .env exec -T api dotnet Aftory.Api.dll operations > "$work/silent.txt" 2>&1 && st=0 || st=$?
check "6 worker stopped 2 min" "alarm worker_silent, critical (exit 2)" "exit $st, $(grep -o 'worker_silent' "$work/silent.txt" | head -1)" "$([ "$st" = 2 ] && grep -q worker_silent "$work/silent.txt" && echo 1 || echo 0)"
docker compose -f compose.yaml --env-file .env start worker >/dev/null

docker compose -f compose.yaml --env-file .env restart db >/dev/null
for _ in $(seq 1 60); do
  [ "$(curl -sk -o /dev/null -w '%{http_code}' "$https/health/ready")" = 200 ] && break
  sleep 2
done
code=$(curl -sk -o /dev/null -w '%{http_code}' "$https/health/ready")
check "6 database restarted" "API ready again without a restart" "health $code" "$([ "$code" = 200 ] && echo 1 || echo 0)"

"$ctl" down >/dev/null 2>&1
"$ctl" up >/dev/null 2>&1 && ok=1 || ok=0
check "6 full stop and start (reboot)" "data kept in the volumes" "tenants $(tenants), $(curl -sk -o /dev/null -w '%{http_code}' "$https/health/ready")" "$([ "$ok" = 1 ] && [ "$(tenants)" = 2 ] && echo 1 || echo 0)"

{
  echo
  echo "Total $(( $(date +%s) - started )) s. Bundle $v1: $(du -h "$root/dist/aftory-$v1.tar.gz" | cut -f1)."
} >> "$results"
echo "Results: $results"
exit "$failed"

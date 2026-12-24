#!/usr/bin/env bash
# SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
# T-HOST-02 (docs/49 §8a, PSCP-116): the first day of a customer. Installs a bundle as INSTALL.md says, next to a real
# identity provider (Keycloak) whose certificate comes from a private authority, and walks through INSTALL.md §7 in a
# browser: sign in, accept the invitation, take the approver's role, import, connect sources, send the demo, assess,
# read the result. Synthetic data, own Compose project, 127.0.0.1 only. Everything is removed at the end.
#
#   scripts/first-day/run.sh [bundle.tar.gz]     without an argument it builds 0.0.1-firstday.1 first
#
# Run as root (sudo), as INSTALL.md §4 says. Needs Docker, openssl, curl and Node.js with Playwright and its Chromium (npm install --global playwright). Screenshots
# and the result: artifacts/first-day/. AFTORY_FIRST_DAY_KEEP=1 leaves the installation running.
set -euo pipefail
cd "$(dirname "${BASH_SOURCE[0]}")/../.."
root="$PWD"
bundle="${1:-}"
if [ -z "$bundle" ]; then
  # The images are kept out of Docker so that they come from the bundle, as at a customer.
  AFTORY_TEST_BUNDLE=1 scripts/release.sh 0.0.1-firstday.1 >/dev/null
  docker rmi aftory/{api,worker,web,db,portal}:0.0.1-firstday.1 >/dev/null 2>&1 || true
  bundle="dist/aftory-0.0.1-firstday.1.tar.gz"
fi
bundle="$(realpath "$bundle")"
out="$root/artifacts/first-day"
work="$(mktemp -d)"
export COMPOSE_PROJECT_NAME=aftory-firstday
idp=aftory-firstday-idp

cleanup() {
  [ "${AFTORY_FIRST_DAY_KEEP:-}" = 1 ] && { echo "Kept: $work/install, container $idp"; return; }
  docker rm -f "$idp" >/dev/null 2>&1 || true
  [ -f "$work/install/compose.yaml" ] && (cd "$work/install" && docker compose down --volumes --remove-orphans >/dev/null 2>&1) || true
  rm -rf "$work" 2>/dev/null || sudo rm -rf "$work"
}
trap cleanup EXIT
rm -rf "$out"; mkdir -p "$out" "$work/idp"
chmod 755 "$work"

echo "==> a private certificate authority, certificates for Aftory and the identity provider"
openssl req -x509 -newkey rsa:2048 -nodes -days 30 -subj "/CN=First Day Internal CA" -keyout "$work/ca.key" -out "$work/ca.crt" 2>/dev/null
certificate() { # certificate <host> <file>
  openssl req -newkey rsa:2048 -nodes -subj "/CN=$1" -keyout "$2.key" -out "$2.csr" 2>/dev/null
  openssl x509 -req -in "$2.csr" -CA "$work/ca.crt" -CAkey "$work/ca.key" -CAcreateserial -days 30 \
    -extfile <(printf 'subjectAltName=DNS:%s' "$1") -out "$2.crt" 2>/dev/null
}
certificate localhost "$work/web"
certificate idp.firstday "$work/idp/idp"

echo "==> install $(basename "$bundle")"
tar -xzf "$bundle" -C "$work"
mv "$work"/aftory-* "$work/install"
cd "$work/install"
./aftoryctl install >/dev/null 2>&1 || true # writes .env and says what is missing
client_secret="$(openssl rand -hex 24)"
FIRST_DAY_PASSWORD="$(openssl rand -hex 12)"
export FIRST_DAY_PASSWORD
setting() { sed -i "s|^$1=.*|$1=$2|" .env; }
setting AFTORY_PUBLIC_URL https://localhost:28443
setting AFTORY_BIND_ADDRESS 127.0.0.1
setting AFTORY_HTTP_PORT 28080
setting AFTORY_HTTPS_PORT 28443
setting AFTORY_OIDC_AUTHORITY https://idp.firstday:28444/realms/aftory
setting AFTORY_OIDC_CLIENT_ID aftory-web
setting AFTORY_OIDC_CLIENT_SECRET "$client_secret"
cp "$work/web.crt" tls/tls.crt
cp "$work/web.key" tls/tls.key
cp "$work/ca.crt" tls/ca/company.crt
./aftoryctl install >"$out/install.log" 2>&1

echo "==> identity provider"
# shellcheck disable=SC2016
sed 's|http://localhost:${AFTORY_HTTP_PORT:8080}|https://localhost:28443|g' "$root/infra/compose/keycloak/aftory-realm.json" >"$work/idp/realm.json"
chmod 755 "$work/idp"; chmod 644 "$work/idp"/*
image="$(sed -n 's/^ *image: *\(keycloak\/keycloak:[^ ]*\).*/\1/p' "$root/infra/compose/compose.yaml" | head -1)"
docker run -d --name "$idp" --network "${COMPOSE_PROJECT_NAME}_default" --network-alias idp.firstday -p 127.0.0.1:28444:28444 \
  -e KC_HOSTNAME=https://idp.firstday:28444 -e AFTORY_OIDC_CLIENT_SECRET="$client_secret" -e AFTORY_DEV_USER_PASSWORD="$FIRST_DAY_PASSWORD" \
  -v "$work/idp:/idp:ro" -v "$work/idp/realm.json:/opt/keycloak/data/import/aftory-realm.json:ro" "$image" \
  start-dev --import-realm --https-port=28444 --https-certificate-file=/idp/idp.crt --https-certificate-key-file=/idp/idp.key >/dev/null
for _ in $(seq 1 60); do
  curl -fs -m 3 -o /dev/null --noproxy '*' --cacert "$work/ca.crt" --resolve idp.firstday:28444:127.0.0.1 \
    https://idp.firstday:28444/realms/aftory/.well-known/openid-configuration && break
  sleep 2
done

echo "==> INSTALL.md §7"
(umask 077; ./aftoryctl create-tenant demo "Demo" >"$work/invitation.txt")
./aftoryctl demo prepare "$work/demo-out" >/dev/null
# Everything is on this machine: a proxy for the internet must not get in between.
env -u HTTPS_PROXY -u https_proxy NODE_PATH="$(npm root -g)" FIRST_DAY_INSTALL="$work/install" FIRST_DAY_WORK="$work" FIRST_DAY_OUT="$out" node "$root/scripts/first-day/walk.cjs"

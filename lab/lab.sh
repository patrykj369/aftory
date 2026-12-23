#!/usr/bin/env bash
# SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
# Aftory lab (PSCP-002). Everything runs locally on synthetic data; no customer system is touched.
#
#   lab/lab.sh build     publish 3 builds, write release manifests, CycloneDX SBOMs and SCA results
#   lab/lab.sh up        start the 4 synthetic installations (Docker Compose)
#   lab/lab.sh observe   read runtime manifests of all nodes -> fixtures/events, recognise releases
#   lab/lab.sh swap      replace a file on node a1 without restart, observe, restart, observe again
#   lab/lab.sh measure   run b102 on this machine, measure the process with aftory-measure, swap a file, restart (PSCP-042)
#   lab/lab.sh collector run b102 with the Collector SDK inside: start-up, heartbeat after a file swap, restart (PSCP-045)
#   lab/lab.sh e2e       the whole workflow against a real Aftory: pipeline, Dependency-Track, runtime, update, rollback (PSCP-044)
#   lab/lab.sh java-build build the 3 Java lab builds and the JVM collector agent; manifests, SBOMs, SCA (PSCP-089; JDK 11+, Maven)
#   lab/lab.sh java      run the Java builds with the JVM collector against a real Aftory: start, heartbeat, swap, restart (PSCP-089)
#   lab/lab.sh python-build build the 3 Python lab builds (a virtual environment each) and their manifests (PSCP-106; Python 3.11+, PyPI)
#   lab/lab.sh python    run them under Gunicorn with the Python collector against a real Aftory: start, heartbeat, swap, restart, reload (PSCP-106)
#   lab/lab.sh node-build build the 4 Node.js lab builds, one of them a bundle, and their manifests (PSCP-107; Node.js 22+, npm registry)
#   lab/lab.sh node      run them as a cluster with the Node.js collector against a real Aftory: start, heartbeat, swap, reload, rollback (PSCP-107)
#   lab/lab.sh native-build build the 4 C++ lab builds, one of them static, and their manifests (PSCP-108; Linux, CMake, a C++17 compiler, libcurl headers; fetches lz4)
#   lab/lab.sh native    run them with the collector for C and C++ against a real Aftory: start, heartbeat, swap, new workers, rollback (PSCP-108)
#   lab/lab.sh php-build  build the 3 PHP lab builds with Composer and their manifests (PSCP-109; PHP 8.2+, Composer, Packagist)
#   lab/lab.sh php       run them under PHP-FPM with the collector for PHP against a real Aftory: start, heartbeat, swap, reload, a forgotten worker, rollback (PSCP-109)
#   lab/lab.sh go-build  build the 3 Go lab builds, one static file each, and their manifests (PSCP-110; Linux, Go 1.24+, module proxy)
#   lab/lab.sh go        run them with the collector for Go against a real Aftory: start, heartbeat, swap, restart, rollback (PSCP-110)
#   lab/lab.sh rust-build and rust: the same for Rust (Linux, Rust 1.85+ with the target <machine>-unknown-linux-musl, musl-gcc, crates.io)
#   lab/lab.sh sbom-formats SPDX JSON/tag-value and CycloneDX XML of Java build b101 from Syft and Trivy (PSCP-060; after java-build)
#   lab/lab.sh ollama    a small local model on this CPU (Ollama in Docker) through the AI gateway and both local adapters;
#                        writes lab/fixtures/ai/results.md (PSCP-094, T-AI-10). Models: AFTORY_LAB_OLLAMA_MODELS
#   lab/lab.sh down      stop and remove the installations
#   lab/lab.sh all       build, up, observe, swap, down
set -euo pipefail

LAB="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
ROOT="$(cd "$LAB/.." && pwd)"
OUT="$LAB/out"
FIX="$LAB/fixtures"
COMPOSE=(docker compose -f "$LAB/compose.yaml")
export DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1

labtool() { dotnet run --project "$LAB/LabTool" -c Release -- "$@"; }

build() {
  mkdir -p "$OUT" "$FIX/releases" "$FIX/sbom" "$FIX/sca"
  (cd "$ROOT" && dotnet tool restore >/dev/null)
  # id label jsonVersion variant, one per line, from builds.json
  node -e 'for (const b of require(process.argv[1]).builds) console.log([b.id, b.label, b.jsonVersion, b.variant].join(" "))' "$LAB/builds.json" |
  while read -r id label json variant; do
    echo "==> $id (label $label, Newtonsoft.Json $json, $variant)"
    # MSBuild reads environment variables as properties, so publish, SBOM and SCA all see the
    # same build variant (dotnet list package has no -p option).
    export LabVersion="$label" JsonVersion="$json" LabVariant="$variant"
    rm -rf "$OUT/$id"
    dotnet publish "$LAB/LabApp" -c Release -o "$OUT/$id/publish" --nologo -v quiet
    labtool release-manifest "$id" "$label" "$OUT/$id/publish" "$FIX/releases/$id.json"
    # SBOM and SCA read the restore result of the build just published (same properties).
    (cd "$ROOT" && dotnet CycloneDX "$LAB/LabApp/LabApp.csproj" --disable-package-restore --output-format Json \
      -o "$FIX/sbom" -fn "$id.cdx.json" --set-name "lab-app" --set-version "$label" --no-serial-number >/dev/null)
    # Dependency-Track 4.14 accepts CycloneDX up to 1.6 (PSCP-040, lab/dtrack.sh): same restore, older spec.
    (cd "$ROOT" && dotnet CycloneDX "$LAB/LabApp/LabApp.csproj" --disable-package-restore --output-format Json --spec-version 1.6 \
      -o "$FIX/sbom" -fn "$id.cdx16.json" --set-name "lab-app" --set-version "$label" --no-serial-number >/dev/null)
    dotnet list "$LAB/LabApp/LabApp.csproj" package --vulnerable --include-transitive --format json |
      sed "s#$ROOT#.#g" > "$FIX/sca/$id.vulnerable.json"
    unset LabVersion JsonVersion LabVariant
  done
}

up() { "${COMPOSE[@]}" build && "${COMPOSE[@]}" up -d && wait_nodes; }

wait_nodes() {
  for port in 9101 9102 9103 9104 9105; do
    for _ in $(seq 1 30); do curl -fs "http://127.0.0.1:$port/" >/dev/null && break; sleep 1; done
  done
}

observe() {
  local dir="${1:-$FIX/events}" report="${2:-$FIX/recognition.md}"
  rm -rf "$dir" && mkdir -p "$dir"
  local node port inst
  for entry in a1:9101:lab-cust-a-prod b1:9102:lab-cust-b-prod b2:9103:lab-cust-b-prod c1:9104:lab-cust-c-test d1:9105:lab-cust-d-prod; do
    IFS=: read -r node port inst <<<"$entry"
    # No observation is recorded as a gap for the report, never as a result.
    labtool observe "http://127.0.0.1:$port" "$dir/$node.json" || echo "$inst|no runtime observation (source not agreed or unreachable)" > "$dir/$node.missing"
  done
  labtool match "$FIX/releases" "$dir" "$report"
}

swap() {
  # A file replaced on disk while the process keeps running must not change the recognised release,
  # and must be reported. After a restart the new mix of files is no registered release -> unknown.
  local c
  c="$("${COMPOSE[@]}" ps -q a1)"
  docker cp "$OUT/lab-app-b101/publish/LabApp.dll" "$c:/tmp/LabApp.dll"
  docker exec -u root "$c" cp /tmp/LabApp.dll /app/LabApp.dll
  observe "$FIX/swap/1-no-restart" "$FIX/swap/1-no-restart.md"
  "${COMPOSE[@]}" restart a1 >/dev/null && wait_nodes
  observe "$FIX/swap/2-after-restart" "$FIX/swap/2-after-restart.md"
  # put the node back to its release image
  "${COMPOSE[@]}" up -d --force-recreate a1 >/dev/null && wait_nodes
}

down() { "${COMPOSE[@]}" down; }

# FR-073 (PSCP-042): the operator measurement on a real process of this machine, no container and no agent. The process
# is measured from outside, once per step; it must keep its pid and start time across a measurement.
measure() {
  local dir="$OUT/measure" res="$FIX/measure" pid
  rm -rf "$dir" "$res" && mkdir -p "$dir/app" "$res"
  cp -r "$OUT/lab-app-b102/publish/." "$dir/app/"
  dotnet build "$ROOT/src/Measure" -c Release -o "$dir/tool" --nologo -v quiet
  start_app() {
    ASPNETCORE_URLS=http://127.0.0.1:9110 dotnet "$dir/app/LabApp.dll" >"$dir/app.log" 2>&1 &
    pid=$!
    for _ in $(seq 1 30); do curl -fs http://127.0.0.1:9110/ >/dev/null && return; sleep 1; done
    echo "LabApp did not start" >&2; return 1
  }
  measure_once() {
    dotnet "$dir/tool/aftory-measure.dll" --installation lab-cust-a-prod --node a1 --pid "$pid" --out "$res/$1.json"
    echo "$1: pid $pid, started $(ps -o lstart= -p "$pid")" >> "$res/process.txt"
  }
  start_app
  measure_once 1-running
  # A deployment without a restart: the loaded file is renamed away, the b101 file put in its place.
  mv "$dir/app/LabApp.dll" "$dir/app/LabApp.dll.old"
  cp "$OUT/lab-app-b101/publish/LabApp.dll" "$dir/app/LabApp.dll"
  measure_once 2-no-restart
  curl -fs http://127.0.0.1:9110/ >/dev/null && echo "2-no-restart: still answering after two measurements" >> "$res/process.txt"
  node -e 'const [a, b] = process.argv.slice(1).map(f => require(f).processStartedAt);
    console.log(a === b ? `same process across measurements (started ${a})` : `PROCESS RESTARTED: ${a} -> ${b}`)' \
    "$res/1-running.json" "$res/2-no-restart.json" >> "$res/process.txt"
  kill "$pid" && wait "$pid" 2>/dev/null || true
  start_app
  measure_once 3-after-restart
  kill "$pid" && wait "$pid" 2>/dev/null || true
  labtool match "$FIX/releases" "$res" "$res/recognition.md"
}

# FR-076–079 (PSCP-045): the Collector SDK inside a real, unmodified LabApp process (startup hook, lab only). The SDK
# observes at start-up and every 10 s; its "Aftory" is a directory, so every observation it sends lands in a file.
collector() {
  local dir="$OUT/collector" res="$FIX/collector" pid
  rm -rf "$dir" "$res" && mkdir -p "$dir/app" "$res"
  cp -r "$OUT/lab-app-b102/publish/." "$dir/app/"
  dotnet build "$LAB/CollectorHook" -c Release -o "$dir/hook" --nologo -v quiet
  start_app() {
    AFTORY_LAB_COLLECTOR_OUT="$dir/sent" DOTNET_STARTUP_HOOKS="$dir/hook/Aftory.Lab.CollectorHook.dll" ASPNETCORE_URLS=http://127.0.0.1:9111 \
      dotnet "$dir/app/LabApp.dll" >"$dir/app.log" 2>&1 &
    pid=$!
    for _ in $(seq 1 30); do curl -fs http://127.0.0.1:9111/ >/dev/null && return; sleep 1; done
    echo "LabApp did not start" >&2; return 1
  }
  # The newest observation the SDK sent, once one newer than the given count exists.
  take() {
    local before="$1" name="$2"
    for _ in $(seq 1 30); do
      [ "$(ls "$dir/sent" 2>/dev/null | wc -l)" -gt "$before" ] && break; sleep 1
    done
    cp "$(ls -t "$dir/sent"/*.json | head -1)" "$res/$name.json"
  }
  local start
  start=$(date +%s%3N)
  start_app
  take 0 1-startup
  echo "1-startup: first observation $(( $(date +%s%3N) - start )) ms after launch (includes the app's own start)" >> "$res/process.txt"
  curl -fs http://127.0.0.1:9111/ >/dev/null && echo "1-startup: app answering" >> "$res/process.txt"
  # A deployment without a restart, as in the measure step; the next heartbeat must still say b102, flagged.
  mv "$dir/app/LabApp.dll" "$dir/app/LabApp.dll.old"
  cp "$OUT/lab-app-b101/publish/LabApp.dll" "$dir/app/LabApp.dll"
  take "$(ls "$dir/sent" | wc -l)" 2-heartbeat-after-swap
  echo "2-heartbeat-after-swap: pid $pid, rss $(ps -o rss= -p "$pid" | tr -d ' ') KiB" >> "$res/process.txt"
  kill "$pid" && wait "$pid" 2>/dev/null || true
  start_app
  take "$(ls "$dir/sent" | wc -l)" 3-after-restart
  kill "$pid" && wait "$pid" 2>/dev/null || true
  echo "observations sent in total: $(ls "$dir/sent" | wc -l)" >> "$res/process.txt"
  labtool match "$FIX/releases" "$res" "$res/recognition.md"
}

# T-INT-01 (PSCP-044): the whole workflow on the lab. The integration test hosts a real Aftory on 127.0.0.1 with a throw-away
# PostgreSQL (Docker), runs the three builds as processes with the Collector SDK, aftory-emit and aftory-measure as their own
# processes, and writes the comparison with EXPECTED.md to fixtures/e2e/. Needs `build` first. For the live Dependency-Track:
# source lab/out/dtrack.env and export AFTORY_LAB_DTRACK_URL / AFTORY_LAB_DTRACK_KEY before running.
e2e() {
  local dir="$OUT/e2e"
  rm -rf "$dir" && mkdir -p "$dir"
  dotnet build "$ROOT/src/Emitter" -c Release -o "$dir/tools/emit" --nologo -v quiet
  dotnet build "$ROOT/src/Measure" -c Release -o "$dir/tools/measure" --nologo -v quiet
  dotnet build "$LAB/CollectorHook" -c Release -o "$dir/hook" --nologo -v quiet
  AFTORY_LAB_E2E="$LAB" dotnet test "$ROOT/tests/IntegrationTests" --nologo --filter "FullyQualifiedName~LabE2ETests" \
    --logger "console;verbosity=normal"
  echo "result: $FIX/e2e/*/results.md"
}

java_build() {
  local dir="$OUT/java" fix="$FIX/java"
  command -v mvn >/dev/null && command -v java >/dev/null || { echo "java-build needs a JDK (11+) and Maven on PATH" >&2; return 1; }
  rm -rf "$dir" && mkdir -p "$dir" "$fix/releases" "$fix/sbom" "$fix/sca"
  (cd "$ROOT/src/CollectorJava" && mvn -q -B package -DskipTests) && cp "$ROOT/src/CollectorJava/target/aftory-collector.jar" "$dir/"
  dotnet build "$ROOT/src/Emitter" -c Release -o "$dir/tools/emit" --nologo -v quiet
  node -e 'for (const b of require(process.argv[1]).builds) console.log([b.id, b.label, b.commonsText, b.variant].join(" "))' "$LAB/java/builds.json" |
  while read -r id label text variant; do
    echo "==> $id (label $label, Commons Text $text, $variant)"
    (cd "$LAB/java/app" && mvn -q -B clean package -Dlab.label="$label" -Dlab.commonsText="$text" -Dlab.variant="$variant")
    mkdir -p "$dir/$id"
    cp "$LAB/java/app/target/lab-java-app.jar" "$dir/$id/" && cp -r "$LAB/java/app/target/lib" "$dir/$id/"
    dotnet "$dir/tools/emit/aftory-emit.dll" manifest --kind jvm --release "$id" --version "$label" --publish-dir "$dir/$id" --out "$fix/releases/$id.json"
    # The SBOM names the build; its serial number and time change on every build, so they are dropped.
    node -e 'const f=require("fs"),b=JSON.parse(f.readFileSync(process.argv[1]));delete b.serialNumber;delete b.metadata.timestamp;b.metadata.component.name="lab-java-app";f.writeFileSync(process.argv[2],JSON.stringify(b,null,2)+"\n")' \
      "$LAB/java/app/target/bom.json" "$fix/sbom/$id.cdx.json"
    if command -v trivy >/dev/null; then
      trivy sbom --quiet --format json "$fix/sbom/$id.cdx.json" | node -e 'let s="";process.stdin.on("data",d=>s+=d).on("end",()=>{const r=JSON.parse(s);delete r.CreatedAt;process.stdout.write(JSON.stringify(r,null,2)+"\n")})' > "$fix/sca/$id.trivy.json"
    else
      echo "trivy not on PATH: SCA of $id skipped (fixtures/java/sca keeps the last run)" >&2
    fi
  done
}

java_run() {
  [ -f "$OUT/java/aftory-collector.jar" ] || java_build
  rm -rf "$FIX/java/collector" && mkdir -p "$FIX/java/collector"
  AFTORY_LAB_JAVA="$LAB" dotnet test "$ROOT/tests/IntegrationTests" --nologo --filter "FullyQualifiedName~JavaCollectorTests" \
    --logger "console;verbosity=normal"
  echo "result: $FIX/java/collector/results.md"
}

python_build() {
  local dir="$OUT/python" fix="$FIX/python" python="${AFTORY_PYTHON:-python3}"
  "$python" -c 'import sys; sys.exit(sys.version_info < (3, 11))' || { echo "python-build needs Python 3.11+ (AFTORY_PYTHON names another one)" >&2; return 1; }
  rm -rf "$dir" && mkdir -p "$dir" "$fix/releases"
  cp -r "$ROOT/src/CollectorPython" "$dir/collector" && rm -rf "$dir/collector/build"
  node -e 'for (const b of require(process.argv[1]).builds) console.log([b.id, b.label, b.jinja2, b.variant].join(" "))' "$LAB/python/builds.json" |
  while read -r id label jinja2 variant; do
    echo "==> $id (label $label, Jinja2 $jinja2, $variant)"
    "$python" -m venv "$dir/$id/venv"
    "$dir/$id/venv/bin/python" -m pip install -q --disable-pip-version-check "jinja2==$jinja2" markupsafe==3.0.3 gunicorn==23.0.0 packaging==25.0 "$dir/collector"
    cp -r "$LAB/python/app" "$dir/$id/app" && find "$dir/$id/app" -name __pycache__ -prune -exec rm -r {} +
    echo "VARIANT = \"$variant\"" > "$dir/$id/app/shop/build.py"
    "$dir/$id/venv/bin/python" -m aftory_collector manifest --release "$id" --version "$label" --application-directory "$dir/$id/app" --out "$fix/releases/$id.json"
  done
}

python_run() {
  [ -d "$OUT/python/lab-python-b103/app" ] || python_build
  rm -rf "$FIX/python/collector" && mkdir -p "$FIX/python/collector"
  AFTORY_LAB_PYTHON="$LAB" dotnet test "$ROOT/tests/IntegrationTests" --nologo --filter "FullyQualifiedName~PythonCollectorTests" \
    --logger "console;verbosity=normal"
  echo "result: $FIX/python/collector/results.md"
}

node_build() {
  local dir="$OUT/node" fix="$FIX/node" package
  node -e 'process.exit(process.versions.node.split(".")[0] < 22 ? 1 : 0)' || { echo "node-build needs Node.js 22 or newer" >&2; return 1; }
  rm -rf "$dir" && mkdir -p "$dir/tools" "$fix/releases"
  package="$dir/tools/$(npm pack "$ROOT/src/CollectorNode" --pack-destination "$dir/tools" --silent)"
  npm install --prefix "$dir/tools" --no-audit --no-fund --silent esbuild@0.28.2
  node -e 'for (const b of require(process.argv[1]).builds) console.log([b.id, b.label, b.lodash, b.variant, b.layout].join(" "))' "$LAB/node/builds.json" |
  while read -r id label lodash variant layout; do
    echo "==> $id (label $label, lodash $lodash, $variant, $layout)"
    cp -r "$LAB/node/app" "$dir/$id"
    sed "s/variant: '[a-z]*'/variant: '$variant'/" "$LAB/node/app/shop/build.cjs" > "$dir/$id/shop/build.cjs"
    (cd "$dir/$id" && npm version "$label" --no-git-tag-version --allow-same-version --silent >/dev/null </dev/null &&
      npm install --save-exact --no-audit --no-fund --no-package-lock --silent "lodash@$lodash" nanoid@5.1.16 </dev/null &&
      npm install --no-save --no-audit --no-fund --no-package-lock --silent "$package" </dev/null)
    if [ "$layout" = bundle ]; then
      mv "$dir/$id" "$dir/tools/$id"
      "$dir/tools/node_modules/.bin/esbuild" "$dir/tools/$id/main.cjs" --bundle --platform=node --target=node22 --minify --log-level=warning --outfile="$dir/$id/main.cjs"
    fi
    node "$ROOT/src/CollectorNode/bin/aftory-collector.js" manifest --release "$id" --version "$label" --application-directory "$dir/$id" --out "$fix/releases/$id.json"
  done
}

node_run() {
  [ -d "$OUT/node/lab-node-b104" ] || node_build
  rm -rf "$FIX/node/collector" && mkdir -p "$FIX/node/collector"
  AFTORY_LAB_NODE="$LAB" dotnet test "$ROOT/tests/IntegrationTests" --nologo --filter "FullyQualifiedName~NodeCollectorTests" \
    --logger "console;verbosity=normal"
  echo "result: $FIX/node/collector/results.md"
}

native_build() {
  local dir="$OUT/native" fix="$FIX/native" version url sum
  rm -rf "$dir" && mkdir -p "$dir/work" "$fix/releases"
  node -e 'for (const [v, s] of Object.entries(require(process.argv[1]).sources)) console.log(v, s.url, s.sha256)' "$LAB/native/builds.json" |
  while read -r version url sum; do
    curl -fsSL "$url" -o "$dir/work/lz4-$version.tar.gz" </dev/null
    echo "$sum  $dir/work/lz4-$version.tar.gz" | sha256sum --check --quiet
    tar -xzf "$dir/work/lz4-$version.tar.gz" -C "$dir/work"
  done
  node -e 'for (const b of require(process.argv[1]).builds) console.log([b.id, b.label, b.lz4, b.variant, b.layout].join(" "))' "$LAB/native/builds.json" |
  while read -r id label lz4 variant layout; do
    echo "==> $id (label $label, lz4 $lz4, $variant, $layout)"
    # Every build in a directory of the same length: the compiler may write the path into a file.
    cmake -S "$LAB/native/app" -B "$dir/work/$id" -DCMAKE_BUILD_TYPE=Release -DCOLLECTOR="$ROOT/src/CollectorNative" -DLZ4_SOURCE="$dir/work/lz4-$lz4" \
      -DLAB_LABEL="$label" -DLAB_VARIANT="$variant" -DLAB_LAYOUT="$layout" </dev/null >/dev/null
    cmake --build "$dir/work/$id" --parallel --target all aftory-native-manifest </dev/null >/dev/null
    cmake --install "$dir/work/$id" --prefix "$dir/$id" </dev/null >/dev/null
    "$dir/work/$id/collector/aftory-native-manifest" --release "$id" --version "$label" --application-directory "$dir/$id" --out "$fix/releases/$id.json"
  done
}

native_run() {
  [ -d "$OUT/native/lab-native-b104" ] || native_build
  rm -rf "$FIX/native/collector" && mkdir -p "$FIX/native/collector"
  AFTORY_LAB_NATIVE="$LAB" dotnet test "$ROOT/tests/IntegrationTests" --nologo --filter "FullyQualifiedName~NativeCollectorTests" \
    --logger "console;verbosity=normal"
  echo "result: $FIX/native/collector/results.md"
}

# id label library variant, one build a line
single_builds() { node -e 'for (const b of require(process.argv[1]).builds) console.log([b.id, b.label, b.library, b.variant].join(" "))' "$LAB/$1/builds.json"; }

go_build() {
  local dir="$OUT/go" fix="$FIX/go" id label library variant
  rm -rf "$dir" && mkdir -p "$dir/work" "$fix/releases"
  (cd "$ROOT/src/CollectorGo" && CGO_ENABLED=0 go build -trimpath -o "$dir/work/manifest" ./cmd/aftory-go-manifest)
  single_builds go | while read -r id label library variant; do
    echo "==> $id (label $label, golang.org/x/text $library, $variant)"
    mkdir -p "$dir/work/$id" && cp "$LAB/go/app/main.go" "$dir/work/$id/"
    (cd "$dir/work/$id" && export GOFLAGS=-mod=mod CGO_ENABLED=0 &&
      go mod init aftory.lab/shopd && go mod edit -replace "github.com/patrykj369/aftory/src/CollectorGo=$ROOT/src/CollectorGo" &&
      go get "golang.org/x/text@v$library" github.com/patrykj369/aftory/src/CollectorGo &&
      go build -trimpath -ldflags="-X=main.label=$label -X=main.variant=$variant" -o "$dir/$id/shopd" .) </dev/null 2>"$dir/work/$id.log" || { cat "$dir/work/$id.log"; return 1; }
    "$dir/work/manifest" --release "$id" --version "$label" --application-directory "$dir/$id" --out "$fix/releases/$id.json"
  done
}

rust_build() {
  local dir="$OUT/rust" fix="$FIX/rust" target id label library variant
  target="$(uname -m)-unknown-linux-musl"
  rm -rf "$dir" && mkdir -p "$dir/work" "$fix/releases"
  (cd "$ROOT/src/CollectorRust" && cargo build --locked --quiet --release --bin aftory-rust-manifest --target-dir "$dir/work/tool") </dev/null
  cp "$dir/work/tool/release/aftory-rust-manifest" "$dir/work/manifest"
  single_builds rust | while read -r id label library variant; do
    echo "==> $id (label $label, regex $library, $variant)"
    mkdir -p "$dir/work/$id" "$dir/$id" && cp -r "$LAB/rust/app/src" "$dir/work/$id/"
    printf '[package]\nname = "shopd"\nversion = "%s"\nedition = "2021"\n\n[dependencies]\naftory-collector = { path = "%s" }\nregex = "=%s"\n' \
      "$label" "$ROOT/src/CollectorRust" "$library" > "$dir/work/$id/Cargo.toml"
    (cd "$dir/work/$id" && LAB_LABEL="$label" LAB_VARIANT="$variant" LAB_LIBRARY="$library" cargo build --quiet --release --target "$target" --target-dir "$dir/work/target") </dev/null
    cp "$dir/work/target/$target/release/shopd" "$dir/$id/shopd"
    "$dir/work/manifest" --release "$id" --version "$label" --application-directory "$dir/$id" --out "$fix/releases/$id.json"
  done
}

# single_run <directory> <name of the test class without CollectorTests>
single_run() {
  [ -x "$OUT/$1/lab-$1-b103/shopd" ] || { echo "run: lab/lab.sh $1-build"; exit 1; }
  local variable="AFTORY_LAB_${1^^}"
  env "$variable=$LAB" dotnet test "$ROOT/tests/IntegrationTests" --nologo --filter "FullyQualifiedName~$2CollectorTests" --logger "console;verbosity=normal"
  echo "result: $FIX/$1/collector/results.md"
}

php_build() {
  local dir="$OUT/php" fix="$FIX/php" php="${AFTORY_PHP:-php}"
  rm -rf "$dir" && mkdir -p "$dir" "$fix/releases"
  node -e 'for (const b of require(process.argv[1]).builds) console.log([b.id, b.label, b.twig, b.variant].join(" "))' "$LAB/php/builds.json" |
  while read -r id label twig variant; do
    echo "==> $id (label $label, Twig $twig, $variant)"
    cp -r "$LAB/php/app" "$dir/$id"
    sed "s/VARIANT = '[a-z]*'/VARIANT = '$variant'/" "$LAB/php/app/src/Shop.php" > "$dir/$id/src/Shop.php"
    # The version keeps Composer from asking git, and its answer out of vendor/composer/installed.php.
    node -e '
      const [, file, collector, label, twig] = process.argv;
      const { packages } = require(file);
      console.log(JSON.stringify({ name: "lab/shop", version: label, autoload: { "psr-4": { "Lab\\": "src/" } }, "minimum-stability": "dev", "prefer-stable": true,
        repositories: [{ type: "path", url: collector, options: { symlink: false, versions: { "aftory/collector": "0.1.0" } } }],
        require: { "aftory/collector": "0.1.0", "twig/twig": twig, ...packages } }, null, 2));' \
      "$LAB/php/builds.json" "$ROOT/src/CollectorPhp" "$label" "$twig" > "$dir/$id/composer.json"
    COMPOSER_ALLOW_SUPERUSER=1 "$php" "$(command -v composer)" install --working-dir "$dir/$id" --no-dev --no-interaction --no-progress --prefer-dist --quiet </dev/null
    "$php" "$ROOT/src/CollectorPhp/bin/aftory-collector" manifest --release "$id" --version "$label" --application-directory "$dir/$id" --out "$fix/releases/$id.json"
  done
}

php_run() {
  [ -d "$OUT/php/lab-php-b103" ] || php_build
  rm -rf "$FIX/php/collector" && mkdir -p "$FIX/php/collector"
  AFTORY_LAB_PHP="$LAB" dotnet test "$ROOT/tests/IntegrationTests" --nologo --filter "FullyQualifiedName~PhpCollectorTests" \
    --logger "console;verbosity=normal"
  echo "result: $FIX/php/collector/results.md"
}

sbom_formats() {
  local dir="$OUT/java/lab-java-b101" fix="$FIX/sbom-formats"
  [ -d "$dir" ] || java_build
  command -v syft >/dev/null && command -v trivy >/dev/null || { echo "sbom-formats needs syft and trivy on PATH" >&2; return 1; }
  mkdir -p "$fix"
  # Scanned from inside the build folder so no local path ends up in a document.
  (cd "$dir" && SYFT_CHECK_FOR_APP_UPDATE=false syft scan dir:. -q \
    -o spdx-json="$fix/lab-java-b101.syft.spdx.json" -o spdx-json@2.2="$fix/lab-java-b101.syft-2.2.spdx.json" \
    -o spdx-tag-value="$fix/lab-java-b101.syft.spdx" -o cyclonedx-xml="$fix/lab-java-b101.syft.cdx.xml")
  (cd "$dir" && trivy rootfs --quiet --format spdx-json -o "$fix/lab-java-b101.trivy.spdx.json" . \
    && trivy rootfs --quiet --format spdx -o "$fix/lab-java-b101.trivy.spdx" .)
  # SCA of the SPDX document itself: findings name the same purls as the SPDX packages.
  trivy sbom --quiet --format json "$fix/lab-java-b101.syft.spdx.json" | node -e 'let s="";process.stdin.on("data",d=>s+=d).on("end",()=>{const r=JSON.parse(s);delete r.CreatedAt;process.stdout.write(JSON.stringify(r,null,2)+"\n")})' \
    > "$fix/lab-java-b101.trivy-scan-of-spdx.json"
  echo "versions: $(syft version | sed -n 's/^Version: *//p') syft, $(trivy version | sed -n 's/^Version: //p') trivy" > "$fix/TOOLS.txt"
  ls -l "$fix"
}

# PSCP-094 (docs/72 §6): Ollama in a container on 127.0.0.1:11434, the models pulled into a named volume (never into
# the repository), then LabOllamaTests. Weights: Qwen2.5 0.5B/1.5B Instruct are Apache-2.0. AFTORY_BUILD_CA_FILE is
# passed to the container when a proxy re-signs TLS (as in cloud sessions).
OLLAMA_IMAGE="${AFTORY_LAB_OLLAMA_IMAGE:-ollama/ollama:0.40.25}"
ollama_run() {
  local models="${AFTORY_LAB_OLLAMA_MODELS:-qwen2.5:0.5b,qwen2.5:1.5b}" url="http://127.0.0.1:11434" ca=()
  if ! docker ps --format '{{.Names}}' | grep -qx aftory-lab-ollama; then
    docker rm -f aftory-lab-ollama >/dev/null 2>&1 || true
    [ -n "${AFTORY_BUILD_CA_FILE:-}" ] && ca=(-e SSL_CERT_FILE=/ca.crt -v "$AFTORY_BUILD_CA_FILE:/ca.crt:ro")
    docker run -d --name aftory-lab-ollama --network host -e OLLAMA_HOST=127.0.0.1:11434 \
      ${HTTPS_PROXY:+-e HTTPS_PROXY="$HTTPS_PROXY"} -e NO_PROXY=localhost,127.0.0.1 "${ca[@]}" \
      -v aftory-ollama:/root/.ollama "$OLLAMA_IMAGE" >/dev/null
  fi
  for _ in $(seq 1 60); do curl -sf --noproxy '*' "$url/api/version" >/dev/null && break; sleep 1; done
  for m in ${models//,/ }; do docker exec aftory-lab-ollama ollama pull "$m" >/dev/null; done
  mkdir -p "$FIX/ai"
  AFTORY_LAB_OLLAMA_URL="$url" AFTORY_LAB_OLLAMA_MODELS="$models" AFTORY_LAB_OLLAMA_OUT="$FIX/ai" NO_PROXY="localhost,127.0.0.1" \
    dotnet test "$ROOT/tests/IntegrationTests" --nologo --filter "FullyQualifiedName~LabOllamaTests" --logger "console;verbosity=normal"
  echo "result: $FIX/ai/results.md"
}

case "${1:-}" in
  build) build ;;
  up) up ;;
  observe) observe ;;
  swap) swap ;;
  measure) measure ;;
  collector) collector ;;
  e2e) e2e ;;
  java-build) java_build ;;
  java) java_run ;;
  python-build) python_build ;;
  python) python_run ;;
  node-build) node_build ;;
  node) node_run ;;
  native-build) native_build ;;
  native) native_run ;;
  php-build) php_build ;;
  php) php_run ;;
  go-build) go_build ;;
  go) single_run go Go ;;
  rust-build) rust_build ;;
  rust) single_run rust Rust ;;
  sbom-formats) sbom_formats ;;
  ollama) ollama_run ;;
  down) down ;;
  all) build && up && observe && swap && down ;;
  *) sed -n '3,29p' "$0"; exit 2 ;;
esac

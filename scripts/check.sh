#!/usr/bin/env bash
# SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
# Quality gate for the Aftory platform. Runs locally for every PR (ADR-013) and in the release workflow (ADR-037).
# Exit code is non-zero when any step fails. Paste the summary into the PR.
#
# Usage: scripts/check.sh [--skip-integration] [--skip-secrets] [--skip-java] [--skip-python] [--skip-native] [--skip-php] [--skip-go] [--skip-rust]
#   --skip-integration  skip tests that need Docker (Testcontainers PostgreSQL)
#   --skip-secrets      skip the gitleaks secret scan
#   --skip-java         skip the Collector SDK for the JVM (needs a JDK 11+ and Maven)
#   --skip-python       skip the Collector SDK for Python (needs Python 3.11+; AFTORY_PYTHON names another interpreter)
#   --skip-native       skip the Collector SDK for C and C++ (Linux; needs CMake 3.20+, a C and C++ compiler and the headers of libcurl)
#   --skip-php          skip the Collector SDK for PHP (Linux; needs PHP 8.2+ with curl, pcntl and posix, and PHP-FPM; AFTORY_PHP and AFTORY_PHP_FPM name others)
#   --skip-go           skip the Collector SDK for Go (Linux; needs Go 1.24+ and a C compiler, and the step for C and C++ for the shared tests)
#   --skip-rust         skip the Collector SDK for Rust (Linux; needs Rust 1.85+ with rustfmt and clippy, a C compiler, crates.io and api.osv.dev)
set -uo pipefail

ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
OUT="$ROOT/artifacts"
GITLEAKS_IMAGE="zricethezav/gitleaks:v8.28.0"
SKIP_INTEGRATION=0
SKIP_SECRETS=0
SKIP_JAVA=0
SKIP_PYTHON=0
SKIP_NATIVE=0
SKIP_PHP=0
SKIP_GO=0
SKIP_RUST=0
for arg in "$@"; do
  case "$arg" in
    --skip-integration) SKIP_INTEGRATION=1 ;;
    --skip-secrets) SKIP_SECRETS=1 ;;
    --skip-java) SKIP_JAVA=1 ;;
    --skip-python) SKIP_PYTHON=1 ;;
    --skip-native) SKIP_NATIVE=1 ;;
    --skip-php) SKIP_PHP=1 ;;
    --skip-go) SKIP_GO=1 ;;
    --skip-rust) SKIP_RUST=1 ;;
    *) echo "Unknown option: $arg" >&2; exit 2 ;;
  esac
done

mkdir -p "$OUT/sbom" "$OUT/test-results"
export DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1
declare -a RESULTS=()
FAILED=0

step() {
  local name="$1"; shift
  echo
  echo "==> $name"
  local start=$SECONDS
  if "$@"; then
    RESULTS+=("PASS  $name ($((SECONDS - start))s)")
  else
    RESULTS+=("FAIL  $name ($((SECONDS - start))s)")
    FAILED=1
  fi
}
skip() { RESULTS+=("SKIP  $1 ($2)"); }

cd "$ROOT"

# --- .NET -------------------------------------------------------------------
step "dotnet tool restore" dotnet tool restore
step "dotnet restore (locked)" dotnet restore Aftory.slnx --locked-mode
step "dotnet format (verify)" dotnet format Aftory.slnx --verify-no-changes --no-restore
step "dotnet build (Release, warnings as errors)" dotnet build Aftory.slnx -c Release --no-restore

dotnet_vulnerable() {
  local report
  report="$(dotnet list Aftory.slnx package --vulnerable --include-transitive 2>&1)" || { echo "$report"; return 1; }
  echo "$report" > "$OUT/dotnet-vulnerable.txt"
  if grep -q "has the following vulnerable packages" <<<"$report"; then echo "$report"; return 1; fi
  echo "No vulnerable NuGet packages."
}
step "NuGet SCA (vulnerable packages)" dotnet_vulnerable

step "unit tests" dotnet test tests/UnitTests -c Release --no-build \
  --logger "trx;LogFileName=unit.trx" --results-directory "$OUT/test-results"
if [[ $SKIP_INTEGRATION -eq 1 ]]; then
  skip "integration tests (PostgreSQL)" "--skip-integration"
else
  step "integration tests (PostgreSQL via Docker)" dotnet test tests/IntegrationTests -c Release --no-build \
    --logger "trx;LogFileName=integration.trx" --results-directory "$OUT/test-results"
fi

# --- Web --------------------------------------------------------------------
web() { (cd "$ROOT/src/Web" && "$@"); }
step "npm ci" web npm ci --no-fund --no-audit
step "web lint, typecheck, test, build" web npm run check
step "npm audit (SCA)" web npm audit --audit-level=low

# --- Contracts ----------------------------------------------------------------
contracts() { (cd "$ROOT/contracts" && "$@"); }
step "contracts npm ci" contracts npm ci --no-fund --no-audit
step "contract tests (schemas, fixtures, CSV, OpenAPI)" contracts npm test
step "npm audit contracts (SCA)" contracts npm audit --audit-level=low

# --- Collector SDK for the JVM (PSCP-089) ---------------------------------------
# Compiles for Java 11 with warnings as errors, runs its tests, packages the agent and writes its SBOM. It has no
# runtime dependencies (JUnit is test scope), so there is nothing for an SCA or licence step to report.
java_sdk() {
  if ! command -v mvn >/dev/null 2>&1 || ! command -v java >/dev/null 2>&1; then
    echo "A JDK (11+) and Maven are needed for src/CollectorJava; install them or pass --skip-java."
    return 1
  fi
  (cd "$ROOT/src/CollectorJava" && mvn -B -q verify org.cyclonedx:cyclonedx-maven-plugin:2.9.1:makeBom) &&
    cp "$ROOT/src/CollectorJava/target/aftory-collector-java.cdx.json" "$OUT/sbom/java.cdx.json"
}
if [[ $SKIP_JAVA -eq 1 ]]; then skip "Collector SDK for the JVM (Maven)" "--skip-java"; else step "Collector SDK for the JVM (build, tests, SBOM)" java_sdk; fi

# --- Collector SDK for Python (PSCP-106) -----------------------------------------
# Standard library only, tests included: nothing to install, and nothing for an SBOM, SCA or licence step to report.
python_sdk() {
  local python="${AFTORY_PYTHON:-python3}"
  if ! "$python" -c 'import sys; sys.exit(sys.version_info < (3, 11))' 2>/dev/null; then
    echo "Python 3.11 or newer is needed for src/CollectorPython; install it, name it in AFTORY_PYTHON or pass --skip-python."
    return 1
  fi
  (cd "$ROOT/src/CollectorPython" && PYTHONDONTWRITEBYTECODE=1 PYTHONPATH=src "$python" -W error::DeprecationWarning -m unittest discover -t . -s tests)
}
if [[ $SKIP_PYTHON -eq 1 ]]; then skip "Collector SDK for Python" "--skip-python"; else step "Collector SDK for Python (tests)" python_sdk; fi

# --- Collector SDK for Node.js (PSCP-107) ----------------------------------------
# No dependencies, tests included: nothing to install, and nothing for an SBOM, SCA or licence step to report.
node_sdk() {
  if ! node -e 'process.exit(process.versions.node.split(".")[0] < 22 ? 1 : 0)'; then
    echo "Node.js 22 or newer is needed for src/CollectorNode."
    return 1
  fi
  (cd "$ROOT/src/CollectorNode" && npm test --silent)
}
step "Collector SDK for Node.js (tests)" node_sdk

# --- Collector SDK for C and C++ (PSCP-108) --------------------------------------
# Linux only (docs/88). Warnings are errors; the tests run real processes. libcurl comes from the system and is not
# shipped with the library, so it is not in an SBOM of ours; its licence is in docs/88 §1.
native_sdk() {
  if ! command -v cmake >/dev/null 2>&1 || ! command -v cc >/dev/null 2>&1 || ! command -v c++ >/dev/null 2>&1; then
    echo "CMake 3.20+, a C and C++ compiler and the headers of libcurl are needed for src/CollectorNative; install them or pass --skip-native."
    return 1
  fi
  local build="$ROOT/src/CollectorNative/build"
  cmake -S "$ROOT/src/CollectorNative" -B "$build" -DCMAKE_BUILD_TYPE=Release -DAFTORY_COLLECTOR_TESTS=ON >/dev/null &&
    cmake --build "$build" --parallel && ctest --test-dir "$build" --output-on-failure
}
if [[ $SKIP_NATIVE -eq 1 ]]; then skip "Collector SDK for C and C++" "--skip-native"; else step "Collector SDK for C and C++ (build, tests)" native_sdk; fi

# --- Collector SDK for PHP (PSCP-109) ---------------------------------------------
# No packages, tests included: nothing to install, and nothing for an SBOM, SCA or licence step to report.
php_sdk() {
  if ! "${AFTORY_PHP:-php}" -r 'exit(PHP_VERSION_ID >= 80200 && extension_loaded("curl") && extension_loaded("pcntl") && extension_loaded("posix") ? 0 : 1);' 2>/dev/null; then
    echo "PHP 8.2 or newer with curl, pcntl and posix, and PHP-FPM are needed for src/CollectorPhp; install them, name them in AFTORY_PHP and AFTORY_PHP_FPM or pass --skip-php."
    return 1
  fi
  local file
  while read -r file; do "${AFTORY_PHP:-php}" -l "$ROOT/$file" >/dev/null || return 1; done < <(git ls-files --cached --others --exclude-standard -- 'src/CollectorPhp/**/*.php')
  node --test "$ROOT/src/CollectorPhp/tests/collector.test.mjs"
}
if [[ $SKIP_PHP -eq 1 ]]; then skip "Collector SDK for PHP" "--skip-php"; else step "Collector SDK for PHP (tests)" php_sdk; fi

# --- Collector SDK for Go (PSCP-110) ------------------------------------------------
# Only the standard library, which comes with the Go of whoever builds the application: nothing for an SBOM or a scan of
# ours, and the step fails when that changes. The tests on real processes are the ones of the library in C.
go_sdk() {
  if ! command -v go >/dev/null 2>&1; then
    echo "Go 1.24+ is needed for src/CollectorGo; install it or pass --skip-go."
    return 1
  fi
  local native="$ROOT/src/CollectorNative/build"
  if [[ ! -f "$native/tests/libone.so" ]]; then
    echo "The tests use libraries that the step for C and C++ builds; run it too or pass --skip-go."
    return 1
  fi
  (cd "$ROOT/src/CollectorGo" || return 1
    local unformatted modules
    unformatted="$(gofmt -l .)" && modules="$(go list -m all)" || return 1
    if [[ -n "$unformatted" ]]; then echo "gofmt: $unformatted"; return 1; fi
    if [[ "$modules" != "$(go list -m)" ]]; then echo "New dependencies need an SBOM, a licence check and a scan here: $modules"; return 1; fi
    go vet ./... && GOOS=windows go vet . && go test -race -count=1 . &&
      go build -o build/probe ./internal/probe && CGO_ENABLED=0 go build -trimpath -o build/aftory-go-manifest ./cmd/aftory-go-manifest &&
      BUILD="$native" PROBE="$PWD/build/probe" MANIFEST="$PWD/build/aftory-go-manifest" node --test "$ROOT/src/CollectorNative/tests/process.test.mjs")
}
if [[ $SKIP_GO -eq 1 ]]; then skip "Collector SDK for Go" "--skip-go"; else step "Collector SDK for Go (vet, tests)" go_sdk; fi

# --- Collector SDK for Rust (PSCP-110) ----------------------------------------------
rust_sdk() {
  if ! command -v cargo >/dev/null 2>&1; then
    echo "Rust 1.85+ is needed for src/CollectorRust; install it or pass --skip-rust."
    return 1
  fi
  (cd "$ROOT/src/CollectorRust" && cargo fmt --check && cargo clippy --locked --quiet --all-targets -- -D warnings && cargo test --locked --quiet) &&
    node "$ROOT/scripts/cargo-sbom.mjs" "$ROOT/src/CollectorRust" "$OUT/sbom/rust.cdx.json" --scan
}
rm -f "$OUT/sbom/rust.cdx.json"
if [[ $SKIP_RUST -eq 1 ]]; then skip "Collector SDK for Rust" "--skip-rust"; else step "Collector SDK for Rust (clippy, tests, SBOM, SCA)" rust_sdk; fi

# --- Collector SDK conformance (PSCP-105, docs/85 §4) ----------------------------
# The same scenarios on a real process of every SDK; needs only Node besides the SDK's own tools.
SDKS=(dotnet node)
if [[ $SKIP_JAVA -eq 1 ]]; then skip "Collector SDK conformance (JVM)" "--skip-java"; else SDKS+=(jvm); fi
if [[ $SKIP_PYTHON -eq 1 ]]; then skip "Collector SDK conformance (Python)" "--skip-python"; else SDKS+=(python); fi
if [[ $SKIP_NATIVE -eq 1 ]]; then skip "Collector SDK conformance (C)" "--skip-native"; else SDKS+=(native); fi
if [[ $SKIP_PHP -eq 1 ]]; then skip "Collector SDK conformance (PHP)" "--skip-php"; else SDKS+=(php php-fpm); fi
if [[ $SKIP_GO -eq 1 ]]; then skip "Collector SDK conformance (Go)" "--skip-go"; else SDKS+=(go); fi
if [[ $SKIP_RUST -eq 1 ]]; then skip "Collector SDK conformance (Rust)" "--skip-rust"; else SDKS+=(rust); fi
step "Collector SDK conformance (${SDKS[*]})" node contracts/collector/run.mjs "${SDKS[@]}"

# --- Brand assets -------------------------------------------------------------
step "Afi assets match assets/mascot/afi.json (PSCP-074)" node scripts/afi.mjs --check

# --- SBOM and licences --------------------------------------------------------
step "SBOM .NET (CycloneDX)" dotnet CycloneDX Aftory.slnx --exclude-test-projects --output-format Json \
  -o "$OUT/sbom" -fn dotnet.cdx.json --set-name Aftory --set-version 0.1.0 --disable-package-restore
step "SBOM web (CycloneDX)" bash -c "cd '$ROOT/src/Web' && npm sbom --sbom-format cyclonedx --omit dev > '$OUT/sbom/web.cdx.json'"
step "third-party licence report" node scripts/license-report.mjs "$OUT/licenses.md" "$OUT/sbom/dotnet.cdx.json" "$OUT/sbom/web.cdx.json" $([[ -f "$OUT/sbom/rust.cdx.json" ]] && echo "$OUT/sbom/rust.cdx.json")

# --- Secrets ------------------------------------------------------------------
# Scans the committed history plus src/ and tests/ in the working tree. Git-ignored local files such
# as infra/compose/.env hold real local passwords by design and are not scanned; run the check after
# committing so new files are covered by the history scan.
secrets() {
  local run=(gitleaks)
  local root="$ROOT"
  if ! command -v gitleaks >/dev/null 2>&1; then
    run=(docker run --rm -v "$ROOT:/repo:ro" "$GITLEAKS_IMAGE")
    root=/repo
  fi
  "${run[@]}" git --config "$root/.gitleaks.toml" --redact --no-banner "$root" &&
    "${run[@]}" dir --config "$root/.gitleaks.toml" --redact --no-banner "$root/src" &&
    "${run[@]}" dir --config "$root/.gitleaks.toml" --redact --no-banner "$root/tests"
}
if [[ $SKIP_SECRETS -eq 1 ]]; then skip "secret scan (gitleaks)" "--skip-secrets"; else step "secret scan (gitleaks: history, src, tests)" secrets; fi

# --- Guard rails --------------------------------------------------------------
# The release workflow is the only one, on free standard runners, with every action pinned to a commit.
only_release_workflow() {
  local dir="$ROOT/.github/workflows" other bad
  other="$(find "$dir" -type f ! -name release.yml 2>/dev/null)"
  if [[ -n "$other" ]]; then echo "Only .github/workflows/release.yml is allowed (ADR-037): $other"; return 1; fi
  bad="$(grep -nE '^[[:space:]-]*uses:' "$dir/release.yml" | grep -vE 'uses: [A-Za-z0-9_./-]+@[0-9a-f]{40} # v[0-9]')"
  if [[ -n "$bad" ]]; then echo "Actions must be pinned to a commit:"; echo "$bad"; return 1; fi
  bad="$(grep -nE '^[[:space:]]*runs-on:' "$dir/release.yml" | grep -vE 'runs-on: ubuntu-24\.04$')"
  if [[ -n "$bad" ]]; then echo "Only the standard runner ubuntu-24.04 is allowed:"; echo "$bad"; return 1; fi
  echo "Only the release workflow, standard runners, pinned actions."
}
step "only the release workflow (ADR-037)" only_release_workflow
step "what may be released from which branch (PSCP-135)" scripts/release-source.test.sh

spdx_headers() {
  local missing
  missing="$(git ls-files --cached --others --exclude-standard -- 'src/**/*.cs' 'src/**/*.ts' 'src/**/*.tsx' 'tests/**/*.cs' 'scripts/*' 'contracts/test/*' 'contracts/collector/*' 'contracts/openapi/*' 'lab/**/*.cs' 'src/**/*.java' 'src/**/pom.xml' 'lab/**/*.java' 'lab/**/pom.xml' 'src/**/*.py' 'src/**/pyproject.toml' 'lab/**/*.py' 'src/**/*.js' 'src/**/*.mjs' 'lab/**/*.mjs' 'lab/**/*.cjs' 'src/**/*.php' 'src/CollectorPhp/bin/*' 'lab/**/*.php' 'src/**/*.c' 'src/**/*.h' 'src/**/*.cpp' 'src/**/CMakeLists.txt' 'lab/**/*.cpp' 'lab/**/CMakeLists.txt' 'src/**/*.go' 'src/**/go.mod' 'lab/**/*.go' 'src/**/*.rs' 'src/**/Cargo.toml' 'lab/**/*.rs' 'deploy/aftoryctl' 'deploy/nginx/*' 'deploy/.env.example' 'deploy/demo/*.sh' 'deploy/portal/*' 'deploy/shop/*' 'src/Web/*.html' 'src/Web/*.ts' 'infra/docker/*.Dockerfile' \
    | grep -v '/Migrations/.*Designer.cs$' | while read -r f; do grep -q 'SPDX-License-Identifier' "$f" || echo "$f"; done)"
  if [[ -n "$missing" ]]; then echo "Missing SPDX header:"; echo "$missing"; return 1; fi
  echo "All source files carry the SPDX header."
}
step "SPDX headers" spdx_headers

echo
echo "================ Aftory local check summary ================"
echo "date:    $(date -u +%Y-%m-%dT%H:%M:%SZ)"
echo "commit:  $(git rev-parse --short HEAD 2>/dev/null)$(git diff --quiet 2>/dev/null || echo ' (+ uncommitted changes)')"
echo "dotnet:  $(dotnet --version)   node: $(node --version)   npm: $(npm --version)   java: $(java -version 2>&1 | grep -m1 version | cut -d'"' -f2)"
printf '%s\n' "${RESULTS[@]}"
echo "reports: artifacts/ (test-results, sbom, licenses.md)"
exit $FAILED

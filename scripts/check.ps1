# SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
# Local quality gate for the Aftory platform on Windows (ADR-013: every check runs locally).
# Same steps as scripts/check.sh. Works in Windows PowerShell 5.1 and PowerShell 7.
# Exit code is non-zero when any step fails. Paste the summary into the PR.
#
# Usage: powershell -ExecutionPolicy Bypass -File scripts\check.ps1 [-SkipIntegration] [-SkipSecrets] [-SkipJava] [-SkipPython]
#   -SkipIntegration  skip tests that need Docker Desktop (Testcontainers PostgreSQL)
#   -SkipSecrets      skip the gitleaks secret scan
#   -SkipJava         skip the Collector SDK for the JVM (needs a JDK 11+ and Maven)
#   -SkipPython       skip the Collector SDK for Python (needs Python 3.11+; AFTORY_PYTHON names another interpreter)
[CmdletBinding()]
param(
    [switch]$SkipIntegration,
    [switch]$SkipSecrets,
    [switch]$SkipJava,
    [switch]$SkipPython
)

$ErrorActionPreference = 'Continue'
$Root = Split-Path -Parent $PSScriptRoot
$Out = Join-Path $Root 'artifacts'
$GitleaksImage = 'zricethezav/gitleaks:v8.28.0'
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$env:DOTNET_NOLOGO = '1'

New-Item -ItemType Directory -Force -Path (Join-Path $Out 'sbom'), (Join-Path $Out 'test-results') | Out-Null
$script:Results = New-Object System.Collections.Generic.List[string]
$script:Failed = $false

function Invoke-Step([string]$Name, [scriptblock]$Action) {
    Write-Host ''
    Write-Host "==> $Name" -ForegroundColor Cyan
    $watch = [Diagnostics.Stopwatch]::StartNew()
    $global:LASTEXITCODE = 0
    $ok = $true
    try {
        $result = & $Action
        if ($result -is [bool] -and -not $result) { $ok = $false }
        if ($LASTEXITCODE -ne 0) { $ok = $false }
    }
    catch {
        Write-Host $_ -ForegroundColor Red
        $ok = $false
    }
    $secs = [int]$watch.Elapsed.TotalSeconds
    if ($ok) { $script:Results.Add("PASS  $Name (${secs}s)") }
    else { $script:Results.Add("FAIL  $Name (${secs}s)"); $script:Failed = $true }
}

function Skip-Step([string]$Name, [string]$Why) { $script:Results.Add("SKIP  $Name ($Why)") }

Push-Location $Root
try {
    # --- .NET -----------------------------------------------------------------
    Invoke-Step 'dotnet tool restore' { dotnet tool restore | Out-Host }
    Invoke-Step 'dotnet restore (locked)' { dotnet restore Aftory.slnx --locked-mode | Out-Host }
    Invoke-Step 'dotnet format (verify)' { dotnet format Aftory.slnx --verify-no-changes --no-restore | Out-Host }
    Invoke-Step 'dotnet build (Release, warnings as errors)' { dotnet build Aftory.slnx -c Release --no-restore | Out-Host }

    Invoke-Step 'NuGet SCA (vulnerable packages)' {
        $report = dotnet list Aftory.slnx package --vulnerable --include-transitive 2>&1 | Out-String
        if ($LASTEXITCODE -ne 0) { Write-Host $report; return $false }
        Set-Content -Path (Join-Path $Out 'dotnet-vulnerable.txt') -Value $report
        if ($report -match 'has the following vulnerable packages') { Write-Host $report; return $false }
        Write-Host 'No vulnerable NuGet packages.'
        return $true
    }

    Invoke-Step 'unit tests' {
        dotnet test tests/UnitTests -c Release --no-build --logger 'trx;LogFileName=unit.trx' --results-directory (Join-Path $Out 'test-results') | Out-Host
    }
    if ($SkipIntegration) { Skip-Step 'integration tests (PostgreSQL)' '-SkipIntegration' }
    else {
        Invoke-Step 'integration tests (PostgreSQL via Docker)' {
            dotnet test tests/IntegrationTests -c Release --no-build --logger 'trx;LogFileName=integration.trx' --results-directory (Join-Path $Out 'test-results') | Out-Host
        }
    }

    # --- Web ------------------------------------------------------------------
    $web = Join-Path $Root 'src/Web'
    Invoke-Step 'npm ci' { Push-Location $web; try { npm ci --no-fund --no-audit | Out-Host } finally { Pop-Location } }
    Invoke-Step 'web lint, typecheck, test, build' { Push-Location $web; try { npm run check | Out-Host } finally { Pop-Location } }
    Invoke-Step 'npm audit (SCA)' { Push-Location $web; try { npm audit --audit-level=low | Out-Host } finally { Pop-Location } }

    # --- Contracts --------------------------------------------------------------
    $contracts = Join-Path $Root 'contracts'
    Invoke-Step 'contracts npm ci' { Push-Location $contracts; try { npm ci --no-fund --no-audit | Out-Host } finally { Pop-Location } }
    Invoke-Step 'contract tests (schemas, fixtures, CSV, OpenAPI)' { Push-Location $contracts; try { npm test | Out-Host } finally { Pop-Location } }
    Invoke-Step 'npm audit contracts (SCA)' { Push-Location $contracts; try { npm audit --audit-level=low | Out-Host } finally { Pop-Location } }

    # --- Collector SDK for the JVM (PSCP-089) ---------------------------------
    if ($SkipJava) { Skip-Step 'Collector SDK for the JVM (Maven)' '-SkipJava' }
    else {
        Invoke-Step 'Collector SDK for the JVM (build, tests, SBOM)' {
            if (-not (Get-Command mvn -ErrorAction SilentlyContinue) -or -not (Get-Command java -ErrorAction SilentlyContinue)) {
                Write-Host 'A JDK (11+) and Maven are needed for src/CollectorJava; install them or pass -SkipJava.'
                return $false
            }
            Push-Location (Join-Path $Root 'src/CollectorJava')
            try {
                mvn -B -q verify org.cyclonedx:cyclonedx-maven-plugin:2.9.1:makeBom | Out-Host
                if ($LASTEXITCODE -ne 0) { return $false }
                Copy-Item 'target/aftory-collector-java.cdx.json' (Join-Path $Out 'sbom/java.cdx.json')
            }
            finally { Pop-Location }
        }
    }

    # --- Collector SDK for Python (PSCP-106) ----------------------------------
    if ($SkipPython) { Skip-Step 'Collector SDK for Python' '-SkipPython' }
    else {
        Invoke-Step 'Collector SDK for Python (tests)' {
            $python = if ($env:AFTORY_PYTHON) { $env:AFTORY_PYTHON } else { 'python' }
            if (-not (Get-Command $python -ErrorAction SilentlyContinue)) {
                Write-Host 'Python 3.11 or newer is needed for src/CollectorPython; install it, name it in AFTORY_PYTHON or pass -SkipPython.'
                return $false
            }
            $before = $env:PYTHONPATH, $env:PYTHONDONTWRITEBYTECODE
            Push-Location (Join-Path $Root 'src/CollectorPython')
            try {
                $env:PYTHONPATH = 'src'; $env:PYTHONDONTWRITEBYTECODE = '1'
                & $python -W error::DeprecationWarning -m unittest discover -t . -s tests | Out-Host
            }
            finally { Pop-Location; $env:PYTHONPATH, $env:PYTHONDONTWRITEBYTECODE = $before }
        }
    }

    # --- Collector SDK for Node.js (PSCP-107) ---------------------------------
    Invoke-Step 'Collector SDK for Node.js (tests)' {
        Push-Location (Join-Path $Root 'src/CollectorNode')
        try { npm test --silent | Out-Host }
        finally { Pop-Location }
    }

    # --- Collector SDK for C and C++ (PSCP-108) --------------------------------
    Skip-Step 'Collector SDK for C and C++' 'Linux only'

    # --- Collector SDK for PHP (PSCP-109) ---------------------------------------
    Skip-Step 'Collector SDK for PHP' 'Linux only'

    # --- Collector SDKs for Go and Rust (PSCP-110) ------------------------------
    Skip-Step 'Collector SDK for Go' 'Linux only'
    Skip-Step 'Collector SDK for Rust' 'Linux only'

    # --- Collector SDK conformance (PSCP-105, docs/85 section 4) ---------------
    $sdks = @('dotnet', 'node')
    if ($SkipJava) { Skip-Step 'Collector SDK conformance (JVM)' '-SkipJava' } else { $sdks += 'jvm' }
    if ($SkipPython) { Skip-Step 'Collector SDK conformance (Python)' '-SkipPython' } else { $sdks += 'python' }
    Invoke-Step "Collector SDK conformance ($($sdks -join ', '))" { node contracts/collector/run.mjs @sdks | Out-Host }

    # --- Brand assets ----------------------------------------------------------
    Invoke-Step 'Afi assets match assets/mascot/afi.json (PSCP-074)' {
        node scripts/afi.mjs --check | Out-Host
    }

    # --- SBOM and licences ----------------------------------------------------
    Invoke-Step 'SBOM .NET (CycloneDX)' {
        dotnet CycloneDX Aftory.slnx --exclude-test-projects --output-format Json -o (Join-Path $Out 'sbom') -fn dotnet.cdx.json --set-name Aftory --set-version 0.1.0 --disable-package-restore | Out-Host
    }
    Invoke-Step 'SBOM web (CycloneDX)' {
        Push-Location $web
        try {
            $sbom = npm sbom --sbom-format cyclonedx --omit dev | Out-String
            if ($LASTEXITCODE -ne 0) { return $false }
            [IO.File]::WriteAllText((Join-Path $Out 'sbom/web.cdx.json'), $sbom)
        }
        finally { Pop-Location }
    }
    Invoke-Step 'third-party licence report' {
        node scripts/license-report.mjs (Join-Path $Out 'licenses.md') (Join-Path $Out 'sbom/dotnet.cdx.json') (Join-Path $Out 'sbom/web.cdx.json') | Out-Host
    }

    # --- Secrets --------------------------------------------------------------
    # History plus src/ and tests/ in the working tree. Git-ignored local files such as
    # infra/compose/.env are not scanned; run after committing so new files are covered.
    if ($SkipSecrets) { Skip-Step 'secret scan (gitleaks)' '-SkipSecrets' }
    else {
        Invoke-Step 'secret scan (gitleaks: history, src, tests)' {
            if (Get-Command gitleaks -ErrorAction SilentlyContinue) {
                gitleaks git --redact --no-banner $Root | Out-Host; if ($LASTEXITCODE -ne 0) { return $false }
                gitleaks dir --redact --no-banner (Join-Path $Root 'src') | Out-Host; if ($LASTEXITCODE -ne 0) { return $false }
                gitleaks dir --redact --no-banner (Join-Path $Root 'tests') | Out-Host
            }
            else {
                $mount = "${Root}:/repo:ro"
                docker run --rm -v $mount $GitleaksImage git --redact --no-banner /repo | Out-Host; if ($LASTEXITCODE -ne 0) { return $false }
                docker run --rm -v $mount $GitleaksImage dir --redact --no-banner /repo/src | Out-Host; if ($LASTEXITCODE -ne 0) { return $false }
                docker run --rm -v $mount $GitleaksImage dir --redact --no-banner /repo/tests | Out-Host
            }
        }
    }

    # --- Guard rails ----------------------------------------------------------
    Invoke-Step 'only the release workflow (ADR-037)' {
        $dir = Join-Path $Root '.github/workflows'
        $other = @(Get-ChildItem $dir -File -Recurse | Where-Object Name -ne 'release.yml')
        if ($other) { Write-Host "Only .github/workflows/release.yml is allowed (ADR-037): $other"; return $false }
        $lines = Get-Content (Join-Path $dir 'release.yml')
        $bad = @($lines | Where-Object { $_ -match '^[\s-]*uses:' -and $_ -notmatch 'uses: [\w./-]+@[0-9a-f]{40} # v\d' }) +
            @($lines | Where-Object { $_ -match '^\s*runs-on:' -and $_ -notmatch 'runs-on: ubuntu-24\.04$' })
        if ($bad) { Write-Host "Actions must be pinned to a commit and run on ubuntu-24.04: $bad"; return $false }
        Write-Host 'Only the release workflow, standard runners, pinned actions.'
        return $true
    }
    Skip-Step 'what may be released from which branch (PSCP-135)' 'Linux only'
    Invoke-Step 'SPDX headers' {
        $files = git ls-files --cached --others --exclude-standard -- 'src/**/*.cs' 'src/**/*.ts' 'src/**/*.tsx' 'tests/**/*.cs' 'scripts/*' 'contracts/test/*' 'contracts/collector/*' 'contracts/openapi/*' 'lab/**/*.cs' 'src/**/*.java' 'src/**/pom.xml' 'lab/**/*.java' 'lab/**/pom.xml' 'src/**/*.py' 'src/**/pyproject.toml' 'lab/**/*.py' 'src/**/*.js' 'src/**/*.mjs' 'lab/**/*.mjs' 'lab/**/*.cjs' 'src/**/*.php' 'src/CollectorPhp/bin/*' 'lab/**/*.php' 'src/**/*.c' 'src/**/*.h' 'src/**/*.cpp' 'src/**/CMakeLists.txt' 'lab/**/*.cpp' 'lab/**/CMakeLists.txt' 'src/**/*.go' 'src/**/go.mod' 'lab/**/*.go' 'src/**/*.rs' 'src/**/Cargo.toml' 'lab/**/*.rs' 'deploy/portal/*' 'deploy/shop/*' 'src/Web/*.html' 'src/Web/*.ts' 'infra/docker/*.Dockerfile' |
            Where-Object { $_ -notmatch '/Migrations/.*Designer\.cs$' }
        $missing = @($files | Where-Object { -not (Select-String -Path $_ -Pattern 'SPDX-License-Identifier' -Quiet) })
        if ($missing.Count -gt 0) { Write-Host 'Missing SPDX header:'; $missing | ForEach-Object { Write-Host "  $_" }; return $false }
        Write-Host 'All source files carry the SPDX header.'
        return $true
    }

    Write-Host ''
    Write-Host '================ Aftory local check summary ================'
    Write-Host ("date:    {0}" -f (Get-Date).ToUniversalTime().ToString('yyyy-MM-ddTHH:mm:ssZ'))
    $commit = git rev-parse --short HEAD
    git diff --quiet; if ($LASTEXITCODE -ne 0) { $commit = "$commit (+ uncommitted changes)" }
    Write-Host "commit:  $commit"
    Write-Host ("dotnet:  {0}   node: {1}   npm: {2}" -f (dotnet --version), (node --version), (npm --version))
    $script:Results | ForEach-Object { Write-Host $_ }
    Write-Host 'reports: artifacts\ (test-results, sbom, licenses.md)'
}
finally {
    Pop-Location
}

if ($script:Failed) { exit 1 } else { exit 0 }

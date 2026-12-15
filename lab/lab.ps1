# SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
# Aftory lab (PSCP-002) for Windows. Same steps as lab.sh. Synthetic data only.
#
#   powershell -ExecutionPolicy Bypass -File lab\lab.ps1 build|up|observe|swap|measure|collector|e2e|java-build|java|down|all
[CmdletBinding()]
param([Parameter(Position = 0)][ValidateSet('build', 'up', 'observe', 'swap', 'measure', 'collector', 'e2e', 'java-build', 'java', 'down', 'all')][string]$Command = 'all')

$ErrorActionPreference = 'Stop'
$Lab = $PSScriptRoot
$Root = Split-Path -Parent $Lab
$Out = Join-Path $Lab 'out'
$Fix = Join-Path $Lab 'fixtures'
$ComposeFile = Join-Path $Lab 'compose.yaml'
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$env:DOTNET_NOLOGO = '1'

$Nodes = @(
    @{ Node = 'a1'; Port = 9101; Installation = 'lab-cust-a-prod' },
    @{ Node = 'b1'; Port = 9102; Installation = 'lab-cust-b-prod' },
    @{ Node = 'b2'; Port = 9103; Installation = 'lab-cust-b-prod' },
    @{ Node = 'c1'; Port = 9104; Installation = 'lab-cust-c-test' },
    @{ Node = 'd1'; Port = 9105; Installation = 'lab-cust-d-prod' }
)

function Assert-Exit([string]$What) { if ($LASTEXITCODE -ne 0) { throw "$What failed (exit $LASTEXITCODE)" } }
function Invoke-LabTool { dotnet run --project (Join-Path $Lab 'LabTool') -c Release -- @args }
function Invoke-Compose { docker compose -f $ComposeFile @args }

function Invoke-Build {
    foreach ($d in 'releases', 'sbom', 'sca') { New-Item -ItemType Directory -Force -Path (Join-Path $Fix $d) | Out-Null }
    Push-Location $Root; try { dotnet tool restore | Out-Null; Assert-Exit 'dotnet tool restore' } finally { Pop-Location }
    $builds = (Get-Content (Join-Path $Lab 'builds.json') -Raw | ConvertFrom-Json).builds
    foreach ($b in $builds) {
        Write-Host "==> $($b.id) (label $($b.label), Newtonsoft.Json $($b.jsonVersion), $($b.variant))"
        # MSBuild reads environment variables as properties, so publish, SBOM and SCA see the same variant.
        $env:LabVersion = $b.label; $env:JsonVersion = $b.jsonVersion; $env:LabVariant = $b.variant
        try {
            $publish = Join-Path $Out "$($b.id)/publish"
            if (Test-Path (Join-Path $Out $b.id)) { Remove-Item -Recurse -Force (Join-Path $Out $b.id) }
            dotnet publish (Join-Path $Lab 'LabApp') -c Release -o $publish --nologo -v quiet; Assert-Exit 'publish'
            Invoke-LabTool release-manifest $b.id $b.label $publish (Join-Path $Fix "releases/$($b.id).json"); Assert-Exit 'release-manifest'
            Push-Location $Root
            try {
                dotnet CycloneDX (Join-Path $Lab 'LabApp/LabApp.csproj') --disable-package-restore --output-format Json -o (Join-Path $Fix 'sbom') -fn "$($b.id).cdx.json" --set-name 'lab-app' --set-version $b.label --no-serial-number | Out-Null
                Assert-Exit 'CycloneDX'
            }
            finally { Pop-Location }
            $sca = dotnet list (Join-Path $Lab 'LabApp/LabApp.csproj') package --vulnerable --include-transitive --format json | Out-String
            Assert-Exit 'dotnet list package --vulnerable'
            $sca = $sca.Replace(($Root -replace '\\', '/'), '.').Replace($Root.Replace('\', '\\'), '.')
            [IO.File]::WriteAllText((Join-Path $Fix "sca/$($b.id).vulnerable.json"), $sca)
        }
        finally { Remove-Item Env:LabVersion, Env:JsonVersion, Env:LabVariant -ErrorAction SilentlyContinue }
    }
}

function Wait-Nodes {
    foreach ($n in $Nodes) {
        for ($i = 0; $i -lt 30; $i++) {
            try { Invoke-WebRequest -UseBasicParsing -TimeoutSec 2 "http://127.0.0.1:$($n.Port)/" | Out-Null; break } catch { Start-Sleep -Seconds 1 }
        }
    }
}

function Invoke-Up { Invoke-Compose build; Assert-Exit 'compose build'; Invoke-Compose up -d; Assert-Exit 'compose up'; Wait-Nodes }

function Invoke-Observe([string]$Dir = (Join-Path $Fix 'events'), [string]$Report = (Join-Path $Fix 'recognition.md')) {
    if (Test-Path $Dir) { Remove-Item -Recurse -Force $Dir }
    New-Item -ItemType Directory -Force -Path $Dir | Out-Null
    foreach ($n in $Nodes) {
        Invoke-LabTool observe "http://127.0.0.1:$($n.Port)" (Join-Path $Dir "$($n.Node).json")
        # No observation is recorded as a gap for the report, never as a result.
        if ($LASTEXITCODE -ne 0) { Set-Content -Path (Join-Path $Dir "$($n.Node).missing") -Value "$($n.Installation)|no runtime observation (source not agreed or unreachable)" }
    }
    Invoke-LabTool match (Join-Path $Fix 'releases') $Dir $Report; Assert-Exit 'match'
}

function Invoke-Swap {
    $c = (Invoke-Compose ps -q a1 | Out-String).Trim()
    docker cp (Join-Path $Out 'lab-app-b101/publish/LabApp.dll') "${c}:/tmp/LabApp.dll"; Assert-Exit 'docker cp'
    docker exec -u root $c cp /tmp/LabApp.dll /app/LabApp.dll; Assert-Exit 'docker exec'
    Invoke-Observe (Join-Path $Fix 'swap/1-no-restart') (Join-Path $Fix 'swap/1-no-restart.md')
    Invoke-Compose restart a1 | Out-Null; Wait-Nodes
    Invoke-Observe (Join-Path $Fix 'swap/2-after-restart') (Join-Path $Fix 'swap/2-after-restart.md')
    Invoke-Compose up -d --force-recreate a1 | Out-Null; Wait-Nodes
}

# FR-073 (PSCP-042): the operator measurement on a real process of this machine (on Windows: a real Windows process),
# no container and no agent. The process must keep its pid and start time across a measurement.
function Invoke-Measure {
    $dir = Join-Path $Out 'measure'; $res = Join-Path $Fix 'measure'; $app = Join-Path $dir 'app'
    foreach ($d in $dir, $res) { if (Test-Path $d) { Remove-Item -Recurse -Force $d } }
    New-Item -ItemType Directory -Force -Path $app, $res | Out-Null
    Copy-Item -Recurse (Join-Path $Out 'lab-app-b102/publish/*') $app
    dotnet build (Join-Path $Root 'src/Measure') -c Release -o (Join-Path $dir 'tool') --nologo -v quiet; Assert-Exit 'build aftory-measure'
    $tool = Join-Path $dir 'tool/aftory-measure.dll'
    $log = Join-Path $res 'process.txt'

    function Start-LabApp {
        $env:ASPNETCORE_URLS = 'http://127.0.0.1:9110'
        $p = Start-Process dotnet -ArgumentList "`"$(Join-Path $app 'LabApp.dll')`"" -PassThru -NoNewWindow `
            -RedirectStandardOutput (Join-Path $dir 'app.log') -RedirectStandardError (Join-Path $dir 'app.err')
        Remove-Item Env:ASPNETCORE_URLS
        for ($i = 0; $i -lt 30; $i++) {
            try { Invoke-WebRequest -UseBasicParsing -TimeoutSec 2 'http://127.0.0.1:9110/' | Out-Null; return $p } catch { Start-Sleep -Seconds 1 }
        }
        throw 'LabApp did not start'
    }
    function Measure-Once($p, [string]$Name) {
        dotnet $tool --installation lab-cust-a-prod --node a1 --pid $p.Id --out (Join-Path $res "$Name.json"); Assert-Exit "measure $Name"
        Add-Content $log "${Name}: pid $($p.Id), started $($p.StartTime.ToUniversalTime().ToString('o'))"
    }

    $p = Start-LabApp
    Measure-Once $p '1-running'
    # A deployment without a restart: Windows keeps the loaded file in use, so it is renamed away and b101's put in its place.
    Rename-Item (Join-Path $app 'LabApp.dll') 'LabApp.dll.old'
    Copy-Item (Join-Path $Out 'lab-app-b101/publish/LabApp.dll') (Join-Path $app 'LabApp.dll')
    Measure-Once $p '2-no-restart'
    Invoke-WebRequest -UseBasicParsing -TimeoutSec 2 'http://127.0.0.1:9110/' | Out-Null
    Add-Content $log '2-no-restart: still answering after two measurements'
    $a = (Get-Content -Raw (Join-Path $res '1-running.json') | ConvertFrom-Json).processStartedAt
    $b = (Get-Content -Raw (Join-Path $res '2-no-restart.json') | ConvertFrom-Json).processStartedAt
    Add-Content $log $(if ("$a" -eq "$b") { "same process across measurements (started $a)" } else { "PROCESS RESTARTED: $a -> $b" })
    Stop-Process -Id $p.Id; $p.WaitForExit()
    $p = Start-LabApp
    Measure-Once $p '3-after-restart'
    Stop-Process -Id $p.Id; $p.WaitForExit()
    Invoke-LabTool match (Join-Path $Fix 'releases') $res (Join-Path $res 'recognition.md'); Assert-Exit 'match'
    Get-Content $log, (Join-Path $res 'recognition.md')
}

# FR-076–079 (PSCP-045): the Collector SDK inside a real, unmodified LabApp process (startup hook, lab only). The SDK
# observes at start-up and every 10 s; its "Aftory" is a directory, so every observation it sends lands in a file.
function Invoke-Collector {
    $dir = Join-Path $Out 'collector'; $res = Join-Path $Fix 'collector'; $app = Join-Path $dir 'app'; $sent = Join-Path $dir 'sent'
    foreach ($d in $dir, $res) { if (Test-Path $d) { Remove-Item -Recurse -Force $d } }
    New-Item -ItemType Directory -Force -Path $app, $res, $sent | Out-Null
    Copy-Item -Recurse (Join-Path $Out 'lab-app-b102/publish/*') $app
    dotnet build (Join-Path $Lab 'CollectorHook') -c Release -o (Join-Path $dir 'hook') --nologo -v quiet; Assert-Exit 'build collector hook'
    $log = Join-Path $res 'process.txt'

    function Start-LabApp {
        $env:ASPNETCORE_URLS = 'http://127.0.0.1:9111'
        $env:AFTORY_LAB_COLLECTOR_OUT = $sent
        $env:DOTNET_STARTUP_HOOKS = Join-Path $dir 'hook/Aftory.Lab.CollectorHook.dll'
        $p = Start-Process dotnet -ArgumentList "`"$(Join-Path $app 'LabApp.dll')`"" -PassThru -NoNewWindow `
            -RedirectStandardOutput (Join-Path $dir 'app.log') -RedirectStandardError (Join-Path $dir 'app.err')
        Remove-Item Env:ASPNETCORE_URLS, Env:AFTORY_LAB_COLLECTOR_OUT, Env:DOTNET_STARTUP_HOOKS
        for ($i = 0; $i -lt 30; $i++) {
            try { Invoke-WebRequest -UseBasicParsing -TimeoutSec 2 'http://127.0.0.1:9111/' | Out-Null; return $p } catch { Start-Sleep -Seconds 1 }
        }
        throw 'LabApp did not start'
    }
    function Take-Observation([int]$Before, [string]$Name) {
        for ($i = 0; $i -lt 30 -and @(Get-ChildItem $sent -Filter *.json).Count -le $Before; $i++) { Start-Sleep -Seconds 1 }
        Copy-Item (Get-ChildItem $sent -Filter *.json | Sort-Object LastWriteTime | Select-Object -Last 1).FullName (Join-Path $res "$Name.json")
    }

    $p = Start-LabApp
    Take-Observation 0 '1-startup'
    # A deployment without a restart: Windows keeps the loaded file in use, so it is renamed away and b101's put in its place.
    Rename-Item (Join-Path $app 'LabApp.dll') 'LabApp.dll.old'
    Copy-Item (Join-Path $Out 'lab-app-b101/publish/LabApp.dll') (Join-Path $app 'LabApp.dll')
    Take-Observation @(Get-ChildItem $sent -Filter *.json).Count '2-heartbeat-after-swap'
    $p.Refresh(); Add-Content $log "2-heartbeat-after-swap: pid $($p.Id), working set $([int]($p.WorkingSet64 / 1KB)) KiB"
    Stop-Process -Id $p.Id; $p.WaitForExit()
    $p = Start-LabApp
    Take-Observation @(Get-ChildItem $sent -Filter *.json).Count '3-after-restart'
    Stop-Process -Id $p.Id; $p.WaitForExit()
    Add-Content $log "observations sent in total: $(@(Get-ChildItem $sent -Filter *.json).Count)"
    Invoke-LabTool match (Join-Path $Fix 'releases') $res (Join-Path $res 'recognition.md'); Assert-Exit 'match'
    Get-Content $log, (Join-Path $res 'recognition.md')
}

# T-INT-01 (PSCP-044): the whole workflow against a real Aftory, as lab.sh e2e. Needs build first and Docker for PostgreSQL.
function Invoke-E2E {
    $dir = Join-Path $Out 'e2e'
    if (Test-Path $dir) { Remove-Item -Recurse -Force $dir }
    New-Item -ItemType Directory -Force $dir | Out-Null
    dotnet build (Join-Path $Root 'src/Emitter') -c Release -o (Join-Path $dir 'tools/emit') --nologo -v quiet; Assert-Exit 'build aftory-emit'
    dotnet build (Join-Path $Root 'src/Measure') -c Release -o (Join-Path $dir 'tools/measure') --nologo -v quiet; Assert-Exit 'build aftory-measure'
    dotnet build (Join-Path $Lab 'CollectorHook') -c Release -o (Join-Path $dir 'hook') --nologo -v quiet; Assert-Exit 'build collector hook'
    $env:AFTORY_LAB_E2E = $Lab
    try {
        dotnet test (Join-Path $Root 'tests/IntegrationTests') --nologo --filter 'FullyQualifiedName~LabE2ETests' --logger 'console;verbosity=normal'
        Assert-Exit 'e2e'
    }
    finally { Remove-Item Env:AFTORY_LAB_E2E }
    Write-Host "result: $(Join-Path $Fix 'e2e')"
}

# PSCP-089: the three Java lab builds, the JVM collector agent, manifests, SBOMs and (with trivy on PATH) SCA, as lab.sh java-build.
function Invoke-JavaBuild {
    if (-not (Get-Command mvn -ErrorAction SilentlyContinue) -or -not (Get-Command java -ErrorAction SilentlyContinue)) { throw 'java-build needs a JDK (11+) and Maven on PATH' }
    $dir = Join-Path $Out 'java'; $fix = Join-Path $Fix 'java'
    if (Test-Path $dir) { Remove-Item -Recurse -Force $dir }
    foreach ($d in 'releases', 'sbom', 'sca') { New-Item -ItemType Directory -Force -Path (Join-Path $fix $d) | Out-Null }
    Push-Location (Join-Path $Root 'src/CollectorJava'); try { mvn -q -B package -DskipTests; Assert-Exit 'collector agent' } finally { Pop-Location }
    New-Item -ItemType Directory -Force $dir | Out-Null
    Copy-Item (Join-Path $Root 'src/CollectorJava/target/aftory-collector.jar') $dir
    dotnet build (Join-Path $Root 'src/Emitter') -c Release -o (Join-Path $dir 'tools/emit') --nologo -v quiet; Assert-Exit 'build aftory-emit'
    $builds = (Get-Content (Join-Path $Lab 'java/builds.json') -Raw | ConvertFrom-Json).builds
    foreach ($b in $builds) {
        Write-Host "==> $($b.id) (label $($b.label), Commons Text $($b.commonsText), $($b.variant))"
        Push-Location (Join-Path $Lab 'java/app')
        try { mvn -q -B clean package "-Dlab.label=$($b.label)" "-Dlab.commonsText=$($b.commonsText)" "-Dlab.variant=$($b.variant)"; Assert-Exit 'java build' } finally { Pop-Location }
        $target = Join-Path $dir $b.id
        New-Item -ItemType Directory -Force $target | Out-Null
        Copy-Item (Join-Path $Lab 'java/app/target/lab-java-app.jar') $target
        Copy-Item -Recurse (Join-Path $Lab 'java/app/target/lib') $target
        dotnet (Join-Path $dir 'tools/emit/aftory-emit.dll') manifest --kind jvm --release $b.id --version $b.label --publish-dir $target --out (Join-Path $fix "releases/$($b.id).json")
        Assert-Exit 'manifest'
        $bom = Get-Content (Join-Path $Lab 'java/app/target/bom.json') -Raw | ConvertFrom-Json
        $bom.PSObject.Properties.Remove('serialNumber'); $bom.metadata.PSObject.Properties.Remove('timestamp'); $bom.metadata.component.name = 'lab-java-app'
        [IO.File]::WriteAllText((Join-Path $fix "sbom/$($b.id).cdx.json"), ($bom | ConvertTo-Json -Depth 50) + "`n")
        if (Get-Command trivy -ErrorAction SilentlyContinue) {
            $sca = trivy sbom --quiet --format json (Join-Path $fix "sbom/$($b.id).cdx.json") | Out-String | ConvertFrom-Json
            $sca.PSObject.Properties.Remove('CreatedAt')
            [IO.File]::WriteAllText((Join-Path $fix "sca/$($b.id).trivy.json"), ($sca | ConvertTo-Json -Depth 50) + "`n")
        }
        else { Write-Host "trivy not on PATH: SCA of $($b.id) skipped (fixtures/java/sca keeps the last run)" }
    }
}

# PSCP-089: the Java builds with the JVM collector against a real Aftory, as lab.sh java. Needs Docker for PostgreSQL.
function Invoke-Java {
    if (-not (Test-Path (Join-Path $Out 'java/aftory-collector.jar'))) { Invoke-JavaBuild }
    $res = Join-Path $Fix 'java/collector'
    if (Test-Path $res) { Remove-Item -Recurse -Force $res }
    New-Item -ItemType Directory -Force $res | Out-Null
    $env:AFTORY_LAB_JAVA = $Lab
    try {
        dotnet test (Join-Path $Root 'tests/IntegrationTests') --nologo --filter 'FullyQualifiedName~JavaCollectorTests' --logger 'console;verbosity=normal'
        Assert-Exit 'java'
    }
    finally { Remove-Item Env:AFTORY_LAB_JAVA }
    Write-Host "result: $(Join-Path $res 'results.md')"
}

switch ($Command) {
    'build' { Invoke-Build }
    'up' { Invoke-Up }
    'observe' { Invoke-Observe }
    'swap' { Invoke-Swap }
    'measure' { Invoke-Measure }
    'collector' { Invoke-Collector }
    'e2e' { Invoke-E2E }
    'java-build' { Invoke-JavaBuild }
    'java' { Invoke-Java }
    'down' { Invoke-Compose down }
    'all' { Invoke-Build; Invoke-Up; Invoke-Observe; Invoke-Swap; Invoke-Compose down }
}

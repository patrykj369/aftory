# SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
# Aftory lab (PSCP-002) for Windows. Same steps as lab.sh. Synthetic data only.
#
#   powershell -ExecutionPolicy Bypass -File lab\lab.ps1 build|up|observe|swap|down|all
[CmdletBinding()]
param([Parameter(Position = 0)][ValidateSet('build', 'up', 'observe', 'swap', 'down', 'all')][string]$Command = 'all')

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

switch ($Command) {
    'build' { Invoke-Build }
    'up' { Invoke-Up }
    'observe' { Invoke-Observe }
    'swap' { Invoke-Swap }
    'down' { Invoke-Compose down }
    'all' { Invoke-Build; Invoke-Up; Invoke-Observe; Invoke-Swap; Invoke-Compose down }
}

# SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
# aftory-measure on a real Windows (PSCP-164, docs/39): the files customers download, run against real processes. Needs no
# administrator, installs nothing, uses no network but 127.0.0.1 and works in its own folder under %TEMP%.
#
#   powershell -ExecutionPolicy Bypass -File lab\measure-windows.ps1 -Tools <folder> [-Apps <folder>]
#
# -Tools holds aftory-measure.exe and aftory-measure-x86.exe. -Apps holds published copies of tests/MeasureTarget:
# self-contained in win-x64 and win-x86, framework-dependent in win-x64-shared (measured when .NET 10 is installed).
# The .NET Framework programs and the ASP.NET site are compiled here with the compiler that is part of Windows.
[CmdletBinding()]
param([Parameter(Mandatory)][string]$Tools, [string]$Apps)

$ErrorActionPreference = 'Stop'
$x64 = Join-Path (Resolve-Path $Tools) 'aftory-measure.exe'
$x86 = Join-Path (Resolve-Path $Tools) 'aftory-measure-x86.exe'
$work = Join-Path $env:TEMP "aftory-measure-$PID"
New-Item -ItemType Directory -Path $work | Out-Null
$started = New-Object System.Collections.ArrayList
$script:failed = 0

function Check([string]$What, [bool]$Ok, [string]$Detail = '') {
    if (-not $Ok) { $script:failed++ }
    Write-Host ("{0}  {1}{2}" -f $(if ($Ok) { 'ok  ' } else { 'FAIL' }), $What, $(if ($Detail) { "  [$Detail]" } else { '' }))
}
function Skip([string]$What) { Write-Host "skip  $What" }

function Start-Target([string]$File, [string]$Arguments = '') {
    $info = New-Object System.Diagnostics.ProcessStartInfo $File, $Arguments
    $info.UseShellExecute = $false; $info.RedirectStandardInput = $true; $info.RedirectStandardOutput = $true; $info.CreateNoWindow = $true
    $p = [System.Diagnostics.Process]::Start($info); [void]$started.Add($p)
    $script:said = $p.StandardOutput.ReadLine()
    $p
}

function Measure-Process([string]$Tool, [int]$Id) {
    $file = Join-Path $work ([guid]::NewGuid().ToString('N') + '.json')
    $ErrorActionPreference = 'Continue'
    $text = ((& $Tool --installation lab-win --node win-1 --pid $Id --out $file 2>&1 | ForEach-Object { "$_" }) -join ' ').Trim()
    $exit = $LASTEXITCODE
    $ErrorActionPreference = 'Stop'
    $event = if (Test-Path $file) { Get-Content $file -Raw | ConvertFrom-Json } else { $null }
    [pscustomobject]@{ Exit = $exit; Text = $text; Event = $event }
}

# The identity the compiler wrote into the file; read in a process of its own, so nothing stays locked.
function Get-Mvid([string]$File) {
    $code = "[Reflection.Assembly]::ReflectionOnlyLoad([IO.File]::ReadAllBytes('$File')).ManifestModule.ModuleVersionId.ToString()"
    (powershell -NoProfile -Command $code | Out-String).Trim()
}

function Test-Measured([string]$What, [string]$Tool, $Process, [string]$Folder, [string[]]$Files) {
    $start = $Process.StartTime
    $m = Measure-Process $Tool $Process.Id
    Check "${What}: measured" ($m.Exit -eq 0) $m.Text
    if ($m.Exit -ne 0) { return }
    foreach ($name in $Files) {
        $a = @($m.Event.artifacts | Where-Object { $_.name -eq $name })
        $path = Join-Path $Folder $name
        Check "${What}: $name has the identity and hash of its file" ($a.Count -eq 1 -and $a[0].mvid -eq (Get-Mvid $path) -and
            $a[0].digest -eq (Get-FileHash $path -Algorithm SHA256).Hash.ToLowerInvariant() -and $a[0].diskChangedSinceStartup -eq $false)
    }
    $Process.Refresh()
    Check "${What}: the process still runs, not restarted" (-not $Process.HasExited -and $Process.StartTime -eq $start)
}

try {
    Write-Host "$((Get-CimInstance Win32_OperatingSystem).Caption) $([Environment]::OSVersion.Version), PowerShell $($PSVersionTable.PSVersion)"

    foreach ($kind in 'win-x64', 'win-x86', 'win-x64-shared') {
        $folder = if ($Apps) { Join-Path (Resolve-Path $Apps) $kind } else { $null }
        if (-not $folder -or -not (Test-Path $folder)) { Skip ".NET $kind (no published copy given)"; continue }
        if ($kind -eq 'win-x64-shared') {
            $runtimes = if (Get-Command dotnet -ErrorAction SilentlyContinue) { dotnet --list-runtimes | Out-String } else { '' }
            if ($runtimes -notmatch 'Microsoft\.NETCore\.App 10\.') { Skip '.NET with the shared runtime (.NET 10 is not installed)'; continue }
        }
        $copy = Join-Path $work $kind; Copy-Item $folder $copy -Recurse
        $p = Start-Target (Join-Path $copy 'Aftory.MeasureTarget.exe')
        $right, $wrong, $advice = if ($kind -eq 'win-x86') { $x86, $x64, 'aftory-measure-x86.exe' } else { $x64, $x86, 'aftory-measure.exe' }
        Test-Measured ".NET $kind" $right $p $copy @('Aftory.MeasureTarget.dll')
        $m = Measure-Process $wrong $p.Id
        Check ".NET ${kind}: the other file refuses and names the right one" ($m.Exit -eq 3 -and $null -eq $m.Event -and $m.Text.Contains($advice)) $m.Text
    }

    $source = 'public static class Lib { public static string Name() { return "%"; } }'
    $program = 'public static class Program { public static void Main() { System.Console.WriteLine("ready " + Lib.Name()); System.Console.ReadLine(); } }'
    foreach ($bits in 'x64', 'x86') {
        $what = ".NET Framework $bits"
        $csc = Join-Path $env:WINDIR ('Microsoft.NET\Framework{0}\v4.0.30319\csc.exe' -f $(if ($bits -eq 'x64') { '64' } else { '' }))
        if (-not (Test-Path $csc)) { Skip $what; continue }
        $folder = Join-Path $work "framework $bits #1"; New-Item -ItemType Directory -Path $folder, "$folder-new" | Out-Null
        [IO.File]::WriteAllText("$folder\Lib.cs", $source.Replace('%', 'one')); [IO.File]::WriteAllText("$folder-new\Lib.cs", $source.Replace('%', 'two'))
        [IO.File]::WriteAllText("$folder\App.cs", $program)
        & $csc /nologo /target:library "/out:$folder\Vendor.Lib.dll" "$folder\Lib.cs"
        & $csc /nologo /target:library "/out:$folder-new\Vendor.Lib.dll" "$folder-new\Lib.cs"
        & $csc /nologo "/platform:$bits" "/reference:$folder\Vendor.Lib.dll" "/out:$folder\Vendor.App.exe" "$folder\App.cs"
        $tool = if ($bits -eq 'x64') { $x64 } else { $x86 }
        $p = Start-Target "$folder\Vendor.App.exe"
        Test-Measured $what $tool $p $folder @('Vendor.App.exe', 'Vendor.Lib.dll')

        # A deployment that forgot the restart: memory still holds the old file.
        $old = Get-Mvid "$folder\Vendor.Lib.dll"
        Move-Item "$folder\Vendor.Lib.dll" "$folder\Vendor.Lib.old"; Copy-Item "$folder-new\Vendor.Lib.dll" "$folder\Vendor.Lib.dll"
        $a = @((Measure-Process $tool $p.Id).Event.artifacts | Where-Object { $_.name -eq 'Vendor.Lib.dll' })
        Check "${what}: a file replaced without a restart is reported, the old code still counts as running" ($a.Count -eq 1 -and $a[0].mvid -eq $old -and
            $a[0].diskChangedSinceStartup -eq $true -and $null -eq $a[0].digest)
    }

    # ASP.NET the way IIS runs it: an application domain of its own, and bin copied to "Temporary ASP.NET Files" before it is loaded.
    $csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
    if (Test-Path $csc) {
        $site = Join-Path $work 'site #1'; New-Item -ItemType Directory -Path "$site\bin" | Out-Null
        [IO.File]::WriteAllText("$work\SiteLib.cs", $source.Replace('%', 'site'))
        [IO.File]::WriteAllText("$work\Host.cs", 'public class Host : System.MarshalByRefObject { public string Get(string page) { var text = new System.IO.StringWriter(); ' +
            'System.Web.HttpRuntime.ProcessRequest(new System.Web.Hosting.SimpleWorkerRequest(page, "", text)); return text.ToString().Trim(); } ' +
            'public static void Main(string[] args) { var host = (Host)System.Web.Hosting.ApplicationHost.CreateApplicationHost(typeof(Host), "/", args[0]); ' +
            'System.Console.WriteLine(host.Get("default.aspx")); System.Console.ReadLine(); } }')
        & $csc /nologo /target:library "/out:$site\bin\Vendor.Site.dll" "$work\SiteLib.cs"
        & $csc /nologo /platform:x64 /reference:System.Web.dll "/out:$work\SiteHost.exe" "$work\Host.cs"
        Copy-Item "$work\SiteHost.exe" "$site\bin"
        [IO.File]::WriteAllText("$site\default.aspx", '<%@ Page Language="C#" %><%= Lib.Name() %>')
        [IO.File]::WriteAllText("$site\web.config", '<configuration><system.web><compilation targetFramework="4.5" /></system.web></configuration>')
        $p = Start-Target "$work\SiteHost.exe" "`"$site`""
        Check 'ASP.NET: the page answers' ($script:said -eq 'site') $script:said
        Test-Measured 'ASP.NET' $x64 $p "$site\bin" @('Vendor.Site.dll')
    }
    else { Skip 'ASP.NET' }

    $m = Measure-Process $x64 ([int](Get-Process lsass).Id)
    Check 'a process this account may not read gives no event' ($m.Exit -eq 3 -and $null -eq $m.Event) $m.Text
}
finally {
    foreach ($p in $started) { if (-not $p.HasExited) { $p.Kill(); [void]$p.WaitForExit(5000) } }
    Remove-Item $work -Recurse -Force -ErrorAction SilentlyContinue
}
if ($script:failed) { Write-Host "$($script:failed) checks failed"; exit 1 }
Write-Host 'all checks passed'

#requires -Version 5.1
<#
.SYNOPSIS
Round 61 C# fast loop: dotnet-only build + managed probe/harness run using the
prebuilt Rust host artifacts. This script never invokes cargo.

.DESCRIPTION
fast-csharp.ps1 is the C# iteration companion to build-and-test.ps1. Editing C#
packs, samples, SDK sources, generators or managed test harnesses only needs
`dotnet`; the Rust client host and the native CoreCLR bridge are NOT rebuilt
here. The full Rust/ABI/client validation remains build-and-test.ps1 and
test-engine.ps1.

Stages, in order:
  1. preflight  - verify prebuilt native artifacts exist (and report staleness
                  against the ABI definition / ext_native.rs). Missing required
                  artifacts fail; stale artifacts warn unless -RequireFreshHost.
  2. sdk        - dotnet build extensions\src\Oreo.Extensions.Sdk (brings Raw +
                  Generators + the incremental generator).
  3. packs      - selected NativeAOT packs (dotnet publish -c Release -r win-x64)
                  and selected CoreCLR packs (dotnet build -c Release).
  4. probes     - build and run selected managed probes/harnesses and check
                  their pass/fail summary lines.

Every native stage (dotnet/cargo) is logged to <OutDir>\<Tag>-<stage>.log;
console output is one concise line per stage. A machine-readable
<Tag>-results.json and text <Tag>-summary.txt are written to <OutDir>.

Cargo is never invoked by this script: there is no cargo call in this file.
The managed probes/harnesses below use in-process fake hosts and do not load
vera20k.exe or the CoreCLR bridge; the preflight exists so a fast-loop run is
never mistaken for runtime/ABI validation when the prebuilt host is missing or
older than the ABI. Use -RequireFreshHost in any gate that follows with a real
host run; on a fresh checkout run build-and-test.ps1 once first.

.PARAMETER Packs
Pack names to build, e.g. -Packs Pack.Round47,Pack.UiOverlay or
-Packs 'Pack.TypedIni','Pack.CoreClr.ObjectExt'. NativeAOT packs are published
with `-c Release -r win-x64`; Pack.CoreClr* packs are built with `dotnet build`.
Use `-Packs none` to build no packs. Default when omitted: the key packs
Pack.Round47, Pack.TypedIni, Pack.ObjectExt, Pack.UiOverlay (NativeAOT) and
Pack.CoreClr.ObjectExt, Pack.CoreClr.UiOverlay (CoreCLR). -AllPacks selects
every registered pack. -Quick selects no packs.

.PARAMETER Probes
Probe/harness names: TypedIni, UiHeadless, QaF1, QaMinor, ObjExt, UiAbi
(alias TypedIniProbe -> TypedIni). Default: all six. With -Quick the default is
TypedIni, UiHeadless. Use `-Probes none` to run none.

.PARAMETER Quick
No NativeAOT/CoreCLR pack publish; SDK build + TypedIni + UiHeadless only
(unless -Packs/-Probes are given explicitly, which then win).

.PARAMETER AllPacks
Build every registered NativeAOT and CoreCLR pack (still no CoreClrHost, no
cargo/ext-native/ext_probe, no client).

.PARAMETER SkipBuild
Do not run SDK/pack/probe dotnet builds; run only selected probes from their
existing built DLLs. Useful for re-running harnesses/logs. Probe DLLs missing
is an error.

.PARAMETER SkipProbes
Build SDK/packs/probes but do not run probes.

.PARAMETER RequireFreshHost
Treat a stale prebuilt host (older than the ABI schema/lock, generated Abi.g.cs
or Oreo\src\sim\ext_native.rs) as a failure (exit 2). Without this switch a
stale host is reported loudly as HOST STALE but managed-only checks continue.

.PARAMETER SkipHostCheck
Do not require the prebuilt host artifacts (pure managed sandbox). Not for
normal use.

.PARAMETER OutDir
Log/summary directory. Default: <root>\artifacts\fastloop-r61.

.PARAMETER Tag
Prefix for log names (default `run`). Use e.g. -Tag hot for a second run.

.PARAMETER List
Print pack/probe registries and defaults, then exit without building or
checking the host.

.EXAMPLE
powershell -NoProfile -ExecutionPolicy Bypass -File fast-csharp.ps1 -Quick

.EXAMPLE
powershell -NoProfile -ExecutionPolicy Bypass -File fast-csharp.ps1 -Packs Pack.UiOverlay,Pack.CoreClr.UiOverlay -Probes UiAbi,TypedIni -Tag ui

.EXAMPLE
powershell -NoProfile -ExecutionPolicy Bypass -File fast-csharp.ps1 -AllPacks -RequireFreshHost -Tag full-csharp
#>
[CmdletBinding()]
param(
    [string[]]$Packs,
    [string[]]$Probes,
    [switch]$Quick,
    [switch]$AllPacks,
    [switch]$SkipBuild,
    [switch]$SkipProbes,
    [switch]$RequireFreshHost,
    [switch]$SkipHostCheck,
    [switch]$List,
    [string]$OutDir,
    [string]$Tag = 'run',
    [string]$TypedIniProbeProj,
    [string]$UiHeadlessProj,
    [string]$QaF1Proj,
    [string]$QaMinorProj,
    [string]$ObjExtProj,
    [string]$UiAbiProj,
    [string]$HostExe,
    [string]$BridgeDll
)

$ErrorActionPreference = 'Continue'
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
if ([string]::IsNullOrWhiteSpace($OutDir)) { $OutDir = Join-Path $root 'artifacts\fastloop-r61' }
if (-not [System.IO.Path]::IsPathRooted($OutDir)) { $OutDir = Join-Path $root $OutDir }
$script:OutDir = $OutDir
$script:Tag = $Tag
New-Item -ItemType Directory -Force -Path $OutDir | Out-Null

$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$env:DOTNET_NOLOGO = '1'
$env:DOTNET_CLI_UI_LANGUAGE = 'en'
$env:Path = "$env:USERPROFILE\.cargo\bin;$env:Path"

function Split-Selection([string[]]$values) {
    $out = New-Object System.Collections.Generic.List[string]
    if ($null -ne $values) {
        foreach ($v in $values) {
            if ($null -eq $v) { continue }
            foreach ($piece in ($v -split '[,;\s]+')) {
                $p = $piece.Trim()
                if ($p.Length -gt 0) { $out.Add($p) }
            }
        }
    }
    return $out.ToArray()
}

# ---------------------------------------------------------------------------
# Registries (paths relative to the repository root).
# ---------------------------------------------------------------------------
$nativePackRegistry = [ordered]@{
    'Pack.All'            = 'extensions\samples\Pack.All\Pack.All.csproj'
    'Pack.Damage'         = 'extensions\samples\Pack.Damage\Pack.Damage.csproj'
    'Pack.Projectile'     = 'extensions\samples\Pack.Projectile\Pack.Projectile.csproj'
    'Pack.ActionProbe'    = 'extensions\samples\Pack.ActionProbe\Pack.ActionProbe.csproj'
    'Pack.FrameOnly'      = 'extensions\samples\Pack.FrameOnly\Pack.FrameOnly.csproj'
    'Pack.Scripts'        = 'extensions\samples\Pack.Scripts\Pack.Scripts.csproj'
    'Pack.TechnoOnly'     = 'extensions\samples\Pack.TechnoOnly\Pack.TechnoOnly.csproj'
    'Pack.TypeBindingOnly'= 'extensions\samples\Pack.TypeBindingOnly\Pack.TypeBindingOnly.csproj'
    'Pack.ChainA'         = 'extensions\samples\Pack.ChainA\Pack.ChainA.csproj'
    'Pack.ChainB'         = 'extensions\samples\Pack.ChainB\Pack.ChainB.csproj'
    'Pack.Round47'        = 'extensions\samples\Pack.Round47\Pack.Round47.csproj'
    'Pack.TypedMatrix'    = 'extensions\samples\Pack.TypedMatrix\Pack.TypedMatrix.csproj'
    'Pack.ScriptsCategories' = 'extensions\samples\Pack.ScriptsCategories\Pack.ScriptsCategories.csproj'
    'Pack.E2EProbe'       = 'extensions\samples\Pack.E2EProbe\Pack.E2EProbe.csproj'
    'Pack.ObjectExt'      = 'extensions\samples\Pack.ObjectExt\Pack.ObjectExt.csproj'
    'Pack.TypedIni'       = 'extensions\samples\Pack.TypedIni\Pack.TypedIni.csproj'
    'Pack.ClientProbe'    = 'extensions\samples\Pack.ClientProbe\Pack.ClientProbe.csproj'
    'Pack.UiOverlay'      = 'extensions\samples\Pack.UiOverlay\Pack.UiOverlay.csproj'
}
$coreClrPackRegistry = [ordered]@{
    'Pack.CoreClr'             = 'extensions\samples\Pack.CoreClr\Pack.CoreClr.csproj'
    'Pack.CoreClr.Damage'      = 'extensions\samples\Pack.CoreClr.Damage\Pack.CoreClr.Damage.csproj'
    'Pack.CoreClr.Projectile'  = 'extensions\samples\Pack.CoreClr.Projectile\Pack.CoreClr.Projectile.csproj'
    'Pack.CoreClr.ChainA'      = 'extensions\samples\Pack.CoreClr.ChainA\Pack.CoreClr.ChainA.csproj'
    'Pack.CoreClr.ChainB'      = 'extensions\samples\Pack.CoreClr.ChainB\Pack.CoreClr.ChainB.csproj'
    'Pack.CoreClr.Round47'     = 'extensions\samples\Pack.CoreClr.Round47\Pack.CoreClr.Round47.csproj'
    'Pack.CoreClr.ObjectExt'   = 'extensions\samples\Pack.CoreClr.ObjectExt\Pack.CoreClr.ObjectExt.csproj'
    'Pack.CoreClr.TypedIni'    = 'extensions\samples\Pack.CoreClr.TypedIni\Pack.CoreClr.TypedIni.csproj'
    'Pack.CoreClr.E2EProbe'    = 'extensions\samples\Pack.CoreClr.E2EProbe\Pack.CoreClr.E2EProbe.csproj'
    'Pack.CoreClr.ClientProbe' = 'extensions\samples\Pack.CoreClr.ClientProbe\Pack.CoreClr.ClientProbe.csproj'
    'Pack.CoreClr.UiOverlay'   = 'extensions\samples\Pack.CoreClr.UiOverlay\Pack.CoreClr.UiOverlay.csproj'
}
$defaultNativePacks = @('Pack.Round47', 'Pack.TypedIni', 'Pack.ObjectExt', 'Pack.UiOverlay')
$defaultCoreClrPacks = @('Pack.CoreClr.ObjectExt', 'Pack.CoreClr.UiOverlay')

function Find-UiAbiProject {
    $found = @()
    $arts = Join-Path $root 'artifacts'
    if (Test-Path -LiteralPath $arts) {
        foreach ($d in (Get-ChildItem -LiteralPath $arts -Directory -Filter 'ui-abi-r*' -ErrorAction SilentlyContinue)) {
            $m = [regex]::Match($d.Name, '^ui-abi-r(\d+)$')
            if (-not $m.Success) { continue }
            $tests = Join-Path $d.FullName 'csharp-tests'
            if (-not (Test-Path -LiteralPath $tests)) { continue }
            $proj = Get-ChildItem -LiteralPath $tests -Filter '*.csproj' -File -ErrorAction SilentlyContinue | Select-Object -First 1
            if ($null -ne $proj) {
                $found += [pscustomobject]@{ Round = [int]$m.Groups[1].Value; Project = $proj.FullName }
            }
        }
    }
    if ($found.Count -eq 0) { return (Join-Path $root 'artifacts\ui-abi-r60\csharp-tests\UiAbiR60Tests.csproj') }
    return (($found | Sort-Object Round -Descending | Select-Object -First 1).Project)
}

# Probe registry. Pattern/AlsoPattern are matched against the probe log text;
# the probe passes only if exit code is 0 and every listed pattern matches.
$sdkProj = Join-Path $root 'extensions\src\Oreo.Extensions.Sdk\Oreo.Extensions.Sdk.csproj'
$probeRegistry = [ordered]@{}
$probeRegistry['TypedIni'] = @{
    Label = 'TypedIniProbe (managed typed INI probe)'
    Project = $(if ($TypedIniProbeProj) { $TypedIniProbeProj } else { Join-Path $root 'extensions\samples\TypedIniProbe\TypedIniProbe.csproj' })
    Dll = 'bin\Release\net10.0\TypedIniProbe.dll'
    Args = @()
    Pattern = '(?m)^typed ini probe: (?<count>\d+) passed, 0 failed\s*$'
    AlsoPattern = '(?m)^TYPED INI PROBE OK\s*$'
}
$probeRegistry['UiHeadless'] = @{
    Label = 'UiHeadless (Phase A headless bridge + PPM/PaintCmd probe)'
    Project = $(if ($UiHeadlessProj) { $UiHeadlessProj } else { Join-Path $root 'extensions\samples\UiHeadless\UiHeadless.csproj' })
    Dll = 'bin\Release\net10.0\Oreo.UiHeadless.dll'
    Args = @('--out', (Join-Path $OutDir 'ui-headless'))
    Pattern = '(?m)^ui headless: (?<count>\d+) passed, 0 failed\s*$'
    AlsoPattern = '(?m)^ui headless: OK\s*$'
}
$probeRegistry['QaF1'] = @{
    Label = 'QaF1R59 harness (ABI guards / typed facade / AutoScript sweep)'
    Project = $(if ($QaF1Proj) { $QaF1Proj } else { Join-Path $root 'artifacts\qa-f1-r59\csharp-tests\QaF1R59Tests.csproj' })
    Dll = 'bin\Release\net10.0\QaF1R59Tests.dll'
    Args = @()
    Pattern = '(?m)^TOTAL PASSED (?<count>\d+), FAILED 0\s*$'
    AlsoPattern = ''
}
$probeRegistry['QaMinor'] = @{
    Label = 'QaMinorR58 harness (legacy host / object-extension guards)'
    Project = $(if ($QaMinorProj) { $QaMinorProj } else { Join-Path $root 'artifacts\qa-minor-r58\csharp-tests\QaMinorR58Tests.csproj' })
    Dll = 'bin\Release\net10.0\QaMinorR58Tests.dll'
    Args = @()
    Pattern = '(?m)^TOTAL PASSED (?<count>\d+), FAILED 0\s*$'
    AlsoPattern = ''
}
$probeRegistry['ObjExt'] = @{
    Label = 'ObjExtHostTests harness (OEXT atomicity + hook trace)'
    Project = $(if ($ObjExtProj) { $ObjExtProj } else { Join-Path $root 'artifacts\objext-fix-r57\csharp-host-tests\ObjExtHostTests.csproj' })
    Dll = 'bin\Release\net10.0\ObjExtHostTests.dll'
    Args = @()
    Pattern = '(?m)^TOTAL PASSED (?<count>\d+), FAILED 0\s*$'
    AlsoPattern = ''
}
$probeRegistry['UiAbi'] = @{
    Label = 'UiAbi harness (fake-host VUI1/UI SDK checks; newest artifacts\ui-abi-r*)'
    Project = $(if ($UiAbiProj) { $UiAbiProj } else { Find-UiAbiProject })
    Dll = ''
    Args = @()
    Pattern = '(?m)^.*harness: (?<count>\d+) passed, 0 failed\s*$'
    AlsoPattern = ''
}
$probeAliases = @{ 'TypedIniProbe' = 'TypedIni'; 'ObjectExt' = 'ObjExt' }
$defaultProbes = @('TypedIni', 'UiHeadless', 'QaF1', 'QaMinor', 'ObjExt', 'UiAbi')
$quickProbes = @('TypedIni', 'UiHeadless')

# Prebuilt Rust artifacts. The fast loop never builds or runs cargo, and the
# managed probes do not P/Invoke these; they are the host hand-off contract.
if ([string]::IsNullOrWhiteSpace($HostExe)) { $HostExe = Join-Path $root 'Oreo\target\debug\vera20k.exe' }
elseif (-not [System.IO.Path]::IsPathRooted($HostExe)) { $HostExe = Join-Path $root $HostExe }
if ([string]::IsNullOrWhiteSpace($BridgeDll)) { $BridgeDll = Join-Path $root 'ext-coreclr-bridge\target\release\oreo_coreclr_bridge.dll' }
elseif (-not [System.IO.Path]::IsPathRooted($BridgeDll)) { $BridgeDll = Join-Path $root $BridgeDll }
$hostExe = $HostExe
$bridgeDll = $BridgeDll
$hostRefs = @(
    (Join-Path $root 'specs\api\oreo-ext-api-v0.json'),
    (Join-Path $root 'specs\abi\native-abi.lock.json'),
    (Join-Path $root 'extensions\src\Oreo.Extensions.Sdk.Raw\Raw\Abi.g.cs'),
    (Join-Path $root 'ext-native\src\lib.rs')
)
$hostExeRefs = @($hostRefs + @((Join-Path $root 'Oreo\src\sim\ext_native.rs')))

# ---------------------------------------------------------------------------
# -List: show registries, no side effects.
# ---------------------------------------------------------------------------
if ($List) {
    Write-Host 'fast-csharp.ps1 (Round 61) - dotnet-only C# fast loop; never invokes cargo'
    Write-Host ''
    Write-Host 'NativeAOT packs (dotnet publish -c Release -r win-x64):'
    foreach ($k in $nativePackRegistry.Keys) {
        $mark = ''
        if ($defaultNativePacks -contains $k) { $mark = '  [default]' }
        Write-Host ("  {0,-24} {1}{2}" -f $k, $nativePackRegistry[$k], $mark)
    }
    Write-Host ''
    Write-Host 'CoreCLR packs (dotnet build -c Release):'
    foreach ($k in $coreClrPackRegistry.Keys) {
        $mark = ''
        if ($defaultCoreClrPacks -contains $k) { $mark = '  [default]' }
        Write-Host ("  {0,-26} {1}{2}" -f $k, $coreClrPackRegistry[$k], $mark)
    }
    Write-Host ''
    Write-Host 'Managed probes/harnesses:'
    foreach ($k in $probeRegistry.Keys) {
        $p = $probeRegistry[$k]
        $mark = ''
        if ($defaultProbes -contains $k) { $mark = '  [default]' }
        if ($quickProbes -contains $k) { $mark += '  [Quick]' }
        Write-Host ("  {0,-11} {1}{2}" -f $k, $p.Project, $mark)
    }
    Write-Host ''
    Write-Host ("Default -Packs : {0} | {1}" -f ($defaultNativePacks -join ', '), ($defaultCoreClrPacks -join ', '))
    Write-Host ("Default -Probes: {0}" -f ($defaultProbes -join ', '))
    Write-Host ("-Quick         : no packs; probes {0}" -f ($quickProbes -join ', '))
    Write-Host ("Prebuilt host  : {0}" -f $hostExe)
    Write-Host ("Bridge DLL     : {0}" -f $bridgeDll)
    Write-Host ("Logs/summary   : {0}" -f $OutDir)
    exit 0
}

# ---------------------------------------------------------------------------
# Selection resolution.
# ---------------------------------------------------------------------------
$packsGiven = $PSBoundParameters.ContainsKey('Packs')
$probesGiven = $PSBoundParameters.ContainsKey('Probes')
$nativeSelection = New-Object System.Collections.Generic.List[string]
$coreClrSelection = New-Object System.Collections.Generic.List[string]
$probeSelection = New-Object System.Collections.Generic.List[string]

if ($packsGiven) {
    $raw = @(Split-Selection $Packs)
    foreach ($name in $raw) {
        if ($name -ieq 'none') { continue }
        if ($nativePackRegistry.Contains($name)) { if (-not $nativeSelection.Contains($name)) { $nativeSelection.Add($name) }; continue }
        if ($coreClrPackRegistry.Contains($name)) { if (-not $coreClrSelection.Contains($name)) { $coreClrSelection.Add($name) }; continue }
        Write-Host ("fast-csharp: unknown pack '{0}'. Use -List to see registered packs." -f $name)
        exit 2
    }
} elseif ($AllPacks) {
    foreach ($k in $nativePackRegistry.Keys) { $nativeSelection.Add($k) }
    foreach ($k in $coreClrPackRegistry.Keys) { $coreClrSelection.Add($k) }
} elseif ($Quick) {
    # no packs
} else {
    foreach ($k in $defaultNativePacks) { $nativeSelection.Add($k) }
    foreach ($k in $defaultCoreClrPacks) { $coreClrSelection.Add($k) }
}

if ($probesGiven) {
    foreach ($name in @(Split-Selection $Probes)) {
        if ($name -ieq 'none') { continue }
        $resolved = $name
        if ($probeAliases.ContainsKey($name)) { $resolved = $probeAliases[$name] }
        if (-not $probeRegistry.Contains($resolved)) {
            Write-Host ("fast-csharp: unknown probe '{0}'. Use -List to see registered probes." -f $name)
            exit 2
        }
        if (-not $probeSelection.Contains($resolved)) { $probeSelection.Add($resolved) }
    }
} elseif ($Quick) {
    foreach ($k in $quickProbes) { $probeSelection.Add($k) }
} else {
    foreach ($k in $defaultProbes) { $probeSelection.Add($k) }
}

# ---------------------------------------------------------------------------
# Result bookkeeping.
# ---------------------------------------------------------------------------
$script:Results = New-Object System.Collections.Generic.List[object]
$script:Failed = $false
$script:StartedAt = Get-Date
$script:Clock = [System.Diagnostics.Stopwatch]::StartNew()

function Add-Result {
    param([string]$Stage, [string]$Name, [string]$Status, [int]$ExitCode, [double]$Seconds, [string]$Detail, [string]$LogName)
    $logRel = ''
    if ($LogName) {
        $full = Join-Path $script:OutDir $LogName
        if ($full.StartsWith($root, [System.StringComparison]::OrdinalIgnoreCase)) {
            $logRel = $full.Substring($root.Length).TrimStart('\', '/')
        } else {
            $logRel = $full
        }
    }
    $r = [pscustomobject]@{
        stage   = $Stage
        name    = $Name
        status  = $Status
        exit    = $ExitCode
        seconds = [math]::Round($Seconds, 2)
        detail  = $Detail
        log     = $logRel
    }
    $script:Results.Add($r)
    $color = 'Green'
    if ($Status -ne 'PASS') { $color = 'Red' }
    Write-Host ("[{0}] {1,-9} {2,-30} {3,7:N2}s  {4}" -f $Status, $Stage, $Name, $Seconds, $Detail) -ForegroundColor $color
}

function Write-Summary {
    param([string]$HostStatus, [string]$HostDetail, [int]$ExitCode)
    $total = [math]::Round($script:Clock.Elapsed.TotalSeconds, 2)
    $passed = @($script:Results | Where-Object { $_.status -eq 'PASS' }).Count
    $failed = @($script:Results | Where-Object { $_.status -ne 'PASS' }).Count
    $lines = New-Object System.Collections.Generic.List[string]
    $lines.Add('fast-csharp.ps1 (Round 61) - dotnet-only C# fast loop; cargo invocations: 0')
    $lines.Add(("tag: {0}  started: {1}  finished: {2}" -f $Tag, $script:StartedAt.ToString('yyyy-MM-dd HH:mm:ss'), (Get-Date).ToString('yyyy-MM-dd HH:mm:ss')))
    $lines.Add(("host: {0} - {1}" -f $HostStatus, $HostDetail))
    $lines.Add(("host exe: {0}" -f $hostExe))
    $lines.Add(("bridge dll: {0}" -f $bridgeDll))
    $lines.Add(("selected native packs: {0}" -f $(if ($nativeSelection.Count) { $nativeSelection -join ', ' } else { '(none)' })))
    $lines.Add(("selected coreclr packs: {0}" -f $(if ($coreClrSelection.Count) { $coreClrSelection -join ', ' } else { '(none)' })))
    $lines.Add(("selected probes: {0}" -f $(if ($probeSelection.Count) { $probeSelection -join ', ' } else { '(none)' })))
    $lines.Add('')
    foreach ($r in $script:Results) {
        $lines.Add(("  {0,-4} {1,-9} {2,-30} {3,7:N2}s  exit={4}  {5}  [{6}]" -f $r.status, $r.stage, $r.name, $r.seconds, $r.exit, $r.detail, $r.log))
    }
    $lines.Add('')
    $lines.Add(("TOTAL stages={0} passed={1} failed={2} wall={3}s exit={4}" -f $script:Results.Count, $passed, $failed, $total, $ExitCode))
    if ($HostStatus -ne 'FRESH' -and $HostStatus -ne 'SKIPPED') {
        $lines.Add(("NOTE: host is {0}. Managed probes use in-process fake hosts; this run is NOT runtime/ABI validation against the native host." -f $HostStatus))
    }
    $lines.Add('NOTE: no cargo/ext-native/ext_probe/client/test-engine checks were run by this script; use build-and-test.ps1 / test-engine.ps1 for those.')
    $summaryPath = Join-Path $OutDir ($Tag + '-summary.txt')
    Set-Content -Path $summaryPath -Value $lines -Encoding UTF8

    $json = [pscustomobject]@{
        script = 'fast-csharp.ps1'
        round = 61
        tag = $Tag
        started = $script:StartedAt.ToString('o')
        finished = (Get-Date).ToString('o')
        wallSeconds = $total
        exitCode = $ExitCode
        cargoInvocations = 0
        hostStatus = $HostStatus
        hostDetail = $HostDetail
        hostExe = $hostExe
        bridgeDll = $bridgeDll
        nativePacks = @($nativeSelection.ToArray())
        coreClrPacks = @($coreClrSelection.ToArray())
        probes = @($probeSelection.ToArray())
        results = @($script:Results.ToArray())
    }
    $jsonPath = Join-Path $OutDir ($Tag + '-results.json')
    ($json | ConvertTo-Json -Depth 6) | Set-Content -Path $jsonPath -Encoding UTF8
    Write-Host ''
    Write-Host ("TOTAL stages={0} passed={1} failed={2} wall={3}s exit={4}  host={5}" -f $script:Results.Count, $passed, $failed, $total, $ExitCode, $HostStatus)
    Write-Host ("summary: {0}" -f $summaryPath)
    Write-Host ("json   : {0}" -f $jsonPath)
}

# ---------------------------------------------------------------------------
# 1. Preflight: required prebuilt native artifacts + freshness.
# ---------------------------------------------------------------------------
Write-Host '=== fast-csharp.ps1 (Round 61): dotnet-only C# fast loop (no cargo) ==='
$hostStatus = 'FRESH'
$hostDetail = ''

function Get-StaleAgainst([string]$artifact, [string[]]$refs) {
    if (-not (Test-Path -LiteralPath $artifact)) { return $null }
    $artifactTime = (Get-Item -LiteralPath $artifact).LastWriteTimeUtc
    $newer = @()
    foreach ($ref in $refs) {
        if (Test-Path -LiteralPath $ref) {
            $t = (Get-Item -LiteralPath $ref).LastWriteTimeUtc
            if ($t -gt $artifactTime) {
                $newer += ("{0} ({1:yyyy-MM-dd HH:mm:ss} UTC)" -f (Split-Path -Leaf $ref), $t)
            }
        }
    }
    return $newer
}

if ($SkipHostCheck) {
    $hostStatus = 'SKIPPED'
    $hostDetail = 'prebuilt host check skipped by -SkipHostCheck (managed-only sandbox)'
    Write-Host ("[HOST] SKIPPED  {0}" -f $hostDetail) -ForegroundColor Yellow
} else {
    $missing = @()
    foreach ($a in @($hostExe, $bridgeDll)) {
        if (-not (Test-Path -LiteralPath $a)) { $missing += $a }
    }
    if ($missing.Count -gt 0) {
        Write-Host '[HOST] MISSING required prebuilt native artifact(s):' -ForegroundColor Red
        foreach ($m in $missing) { Write-Host ("    {0}" -f $m) -ForegroundColor Red }
        Write-Host 'fast-csharp.ps1 never invokes cargo. Build the Rust host once with build-and-test.ps1' -ForegroundColor Red
        Write-Host '(or: in Oreo run "cargo build --bin vera20k --offline", and in ext-coreclr-bridge run' -ForegroundColor Red
        Write-Host '"cargo build --release --offline"), then re-run this fast loop.' -ForegroundColor Red
        $hostStatus = 'MISSING'
        $hostDetail = 'missing: ' + ($missing -join '; ')
        Add-Result 'host' 'preflight' 'FAIL' 2 0 $hostDetail ''
        Write-Summary -HostStatus $hostStatus -HostDetail $hostDetail -ExitCode 2
        exit 2
    }
    $exeTime = (Get-Item -LiteralPath $hostExe).LastWriteTime
    $bridgeTime = (Get-Item -LiteralPath $bridgeDll).LastWriteTime
    $exeStale = @(Get-StaleAgainst $hostExe $hostExeRefs)
    $bridgeStale = @(Get-StaleAgainst $bridgeDll $hostRefs)
    $hostDetail = ("vera20k.exe {0:yyyy-MM-dd HH:mm:ss} ({1:N0} B); oreo_coreclr_bridge.dll {2:yyyy-MM-dd HH:mm:ss} ({3:N0} B)" -f $exeTime, (Get-Item -LiteralPath $hostExe).Length, $bridgeTime, (Get-Item -LiteralPath $bridgeDll).Length)
    if ($exeStale.Count -gt 0 -or $bridgeStale.Count -gt 0) {
        $hostStatus = 'STALE'
        Write-Host ("[HOST] STALE    {0}" -f $hostDetail) -ForegroundColor Yellow
        if ($exeStale.Count -gt 0) { Write-Host ("       vera20k.exe is older than: {0}" -f ($exeStale -join ', ')) -ForegroundColor Yellow }
        if ($bridgeStale.Count -gt 0) { Write-Host ("       oreo_coreclr_bridge.dll is older than: {0}" -f ($bridgeStale -join ', ')) -ForegroundColor Yellow }
        if ($RequireFreshHost) {
            Write-Host '       -RequireFreshHost set: rebuild the host before running this fast loop.' -ForegroundColor Red
            Add-Result 'host' 'preflight' 'FAIL' 2 0 ("stale: exe=[" + ($exeStale -join ', ') + "] bridge=[" + ($bridgeStale -join ', ') + "]") ''
            Write-Summary -HostStatus $hostStatus -HostDetail $hostDetail -ExitCode 2
            exit 2
        }
        Write-Host '       Continuing: managed probes use in-process fake hosts and do not load these binaries; do not cite this run as native-host/ABI/runtime validation.' -ForegroundColor Yellow
    } else {
        Write-Host ("[HOST] FRESH    {0}" -f $hostDetail) -ForegroundColor Green
    }
}
if ($RequireFreshHost -and $hostStatus -eq 'SKIPPED') {
    Write-Host 'fast-csharp: -RequireFreshHost cannot be combined with -SkipHostCheck.' -ForegroundColor Red
    Add-Result 'host' 'preflight' 'FAIL' 2 0 '-RequireFreshHost with -SkipHostCheck' ''
    Write-Summary -HostStatus $hostStatus -HostDetail $hostDetail -ExitCode 2
    exit 2
}
$dotnetVersion = & dotnet --version
$dotnetCode = $LASTEXITCODE
if ($dotnetCode -ne 0) {
    Write-Host 'fast-csharp: dotnet SDK not found on PATH.' -ForegroundColor Red
    exit 2
}
$dotnetVersion = @($dotnetVersion)[0]
Write-Host ("[TOOL] dotnet {0}  root={1}  out={2}  tag={3}" -f $dotnetVersion, $root, $OutDir, $Tag)
Write-Host ("[SEL ] native=[{0}] coreclr=[{1}] probes=[{2}]" -f ($nativeSelection -join ', '), ($coreClrSelection -join ', '), ($probeSelection -join ', '))

# ---------------------------------------------------------------------------
# Stage runners.
# ---------------------------------------------------------------------------
function Invoke-DotnetBuild {
    param([string]$Stage, [string]$Name, [string[]]$DotnetArgs, [string]$LogSuffix, [string]$DisplayName)
    if ($script:Failed) { return }
    $logName = ("{0}-{1}.log" -f $Tag, $LogSuffix)
    $logPath = Join-Path $OutDir $logName
    $sw = [System.Diagnostics.Stopwatch]::StartNew()
    & dotnet @DotnetArgs *> $logPath
    $code = $LASTEXITCODE
    $sw.Stop()
    if ($null -eq $code) { $code = 1 }
    if ($code -eq 0) {
        $warn = ''
        $text = Get-Content -LiteralPath $logPath -Raw -Encoding UTF8 -ErrorAction SilentlyContinue
        if ($text -match '(?m)(\d+) Warning\(s\)') {
            $n = [int]$Matches[1]
            if ($n -gt 0) { $warn = ("warnings={0}" -f $n) }
        }
        Add-Result $Stage $DisplayName 'PASS' $code $sw.Elapsed.TotalSeconds $warn $logName
    } else {
        Add-Result $Stage $DisplayName 'FAIL' $code $sw.Elapsed.TotalSeconds ("dotnet exit {0}; see log" -f $code) $logName
        Write-Host ("    --- tail of {0} ---" -f $logName) -ForegroundColor DarkYellow
        Get-Content -LiteralPath $logPath -Tail 25 -ErrorAction SilentlyContinue | ForEach-Object { Write-Host ("    {0}" -f $_) }
        $script:Failed = $true
    }
}

function Invoke-ProbeRun {
    param([string]$Name, [hashtable]$Def)
    if ($script:Failed) { return }
    $proj = $Def.Project
    if (-not [System.IO.Path]::IsPathRooted($proj)) { $proj = Join-Path $root $proj }
    $projDir = Split-Path -Parent $proj
    $dllRel = $Def.Dll
    if ([string]::IsNullOrEmpty($dllRel)) {
        # Resolve the probe's own output assembly from its csproj (AssemblyName
        # or the project file stem), never from "newest dll in bin" (library
        # dependencies such as UiOverlayDemo.dll can be newer).
        $projText = Get-Content -LiteralPath $proj -Raw -ErrorAction SilentlyContinue
        $asm = [System.IO.Path]::GetFileNameWithoutExtension($proj)
        $asmMatch = [regex]::Match([string]$projText, '<AssemblyName>([^<]+)</AssemblyName>')
        if ($asmMatch.Success) { $asm = $asmMatch.Groups[1].Value.Trim() }
        $dllRel = 'bin\Release\net10.0\' + $asm + '.dll'
    }
    $dll = Join-Path $projDir $dllRel
    if (-not (Test-Path -LiteralPath $dll)) {
        Add-Result 'probe' $Name 'FAIL' 1 0 ("built dll missing: {0} (run without -SkipBuild)" -f $dllRel) ''
        $script:Failed = $true
        return
    }
    $runArgs = @()
    foreach ($a in $Def.Args) { $runArgs += $a }
    $logName = ("{0}-probe-{1}.log" -f $Tag, ($Name.ToLower()))
    $logPath = Join-Path $OutDir $logName
    if ($Name -eq 'UiHeadless') {
        $uiOut = Join-Path $OutDir 'ui-headless'
        if (Test-Path -LiteralPath $uiOut) { Remove-Item -Recurse -Force -LiteralPath $uiOut }
    }
    $sw = [System.Diagnostics.Stopwatch]::StartNew()
    & dotnet $dll @runArgs *> $logPath
    $code = $LASTEXITCODE
    $sw.Stop()
    if ($null -eq $code) { $code = 1 }
    $text = Get-Content -LiteralPath $logPath -Raw -Encoding UTF8 -ErrorAction SilentlyContinue
    $count = ''
    $ok = $false
    if ($code -eq 0 -and $null -ne $text) {
        $m = [regex]::Match($text, $Def.Pattern)
        if ($m.Success) {
            $count = $m.Groups['count'].Value
            $ok = $true
            if ($Def.AlsoPattern) {
                if (-not [regex]::IsMatch($text, $Def.AlsoPattern)) { $ok = $false }
            }
        }
    }
    if ($ok) {
        if ($Name -eq 'UiHeadless') {
            foreach ($uiArtifact in @('ui-headless-normal.ppm', 'ui-headless-clicked.ppm', 'ui-headless-submit-initial.vui')) {
                if (-not (Test-Path -LiteralPath (Join-Path (Join-Path $OutDir 'ui-headless') $uiArtifact))) {
                    $ok = $false
                    $detail = "UI artifact missing: $uiArtifact"
                }
            }
            if (-not $ok) {
                Add-Result 'probe' $Name 'FAIL' $code $sw.Elapsed.TotalSeconds $detail $logName
                $script:Failed = $true
                return
            }
        }
        Add-Result 'probe' $Name 'PASS' $code $sw.Elapsed.TotalSeconds ("checks={0}" -f $count) $logName
    } else {
        $detail = ("exit={0}; summary line not matched or failures reported; see log" -f $code)
        if ($code -eq 0 -and $m.Success) { $detail = ("exit=0; summary matched {0} but required finish marker missing" -f $count) }
        Add-Result 'probe' $Name 'FAIL' $code $sw.Elapsed.TotalSeconds $detail $logName
        Write-Host ("    --- tail of {0} ---" -f $logName) -ForegroundColor DarkYellow
        Get-Content -LiteralPath $logPath -Tail 20 -ErrorAction SilentlyContinue | ForEach-Object { Write-Host ("    {0}" -f $_) }
        $script:Failed = $true
    }
}

# ---------------------------------------------------------------------------
# 2. SDK build (Raw + Generators + SDK).
# ---------------------------------------------------------------------------
if (-not $SkipBuild) {
    Invoke-DotnetBuild -Stage 'sdk' -Name 'SDK+Raw+Generators' -DotnetArgs @('build', $sdkProj, '-c', 'Release', '--nologo') -LogSuffix 'sdk-build' -DisplayName 'Oreo.Extensions.Sdk'
} else {
    Write-Host '[SKIP] sdk build (-SkipBuild)'
}

# ---------------------------------------------------------------------------
# 3. Pack builds.
# ---------------------------------------------------------------------------
foreach ($name in $nativeSelection) {
    if ($script:Failed) { break }
    if ($SkipBuild) { Write-Host ("[SKIP] pack {0} (-SkipBuild)" -f $name); continue }
    if ($name -notmatch '^Pack\.[A-Za-z0-9]+$') { Add-Result 'pack' $name 'FAIL' 1 0 'invalid pack name' ''; $script:Failed = $true; break }
    $proj = Join-Path $root $nativePackRegistry[$name]
    Invoke-DotnetBuild -Stage 'pack' -Name $name -DotnetArgs @('publish', $proj, '-c', 'Release', '-r', 'win-x64', '--nologo') -LogSuffix ("publish-{0}" -f $name) -DisplayName $name
}
foreach ($name in $coreClrSelection) {
    if ($script:Failed) { break }
    if ($SkipBuild) { Write-Host ("[SKIP] pack {0} (-SkipBuild)" -f $name); continue }
    if ($name -notmatch '^Pack\.CoreClr(\.[A-Za-z0-9]+)?$') { Add-Result 'pack' $name 'FAIL' 1 0 'invalid pack name' ''; $script:Failed = $true; break }
    $proj = Join-Path $root $coreClrPackRegistry[$name]
    Invoke-DotnetBuild -Stage 'pack' -Name $name -DotnetArgs @('build', $proj, '-c', 'Release', '--nologo') -LogSuffix ("build-{0}" -f $name) -DisplayName $name
}

# ---------------------------------------------------------------------------
# 4. Probe builds + runs.
# ---------------------------------------------------------------------------
foreach ($name in $probeSelection) {
    if ($script:Failed) { break }
    $def = $probeRegistry[$name]
    $proj = $def.Project
    if (-not [System.IO.Path]::IsPathRooted($proj)) { $proj = Join-Path $root $proj }
    if (-not (Test-Path -LiteralPath $proj)) {
        Add-Result 'probe' $name 'FAIL' 1 0 ("probe project missing: {0} (see -{1}Proj override)" -f $proj, $name) ''
        $script:Failed = $true
        break
    }
    if (-not $SkipBuild) {
        Invoke-DotnetBuild -Stage 'probe' -Name ($name + ' build') -DotnetArgs @('build', $proj, '-c', 'Release', '--nologo') -LogSuffix ("build-{0}" -f $name) -DisplayName ($name + ' build')
    } else {
        Write-Host ("[SKIP] probe build {0} (-SkipBuild)" -f $name)
    }
    if ($script:Failed) { break }
    if ($SkipProbes) { Write-Host ("[SKIP] probe run {0} (-SkipProbes)" -f $name); continue }
    Invoke-ProbeRun -Name $name -Def $def
}

$exitCode = 0
if ($script:Failed) { $exitCode = 1 }
Write-Summary -HostStatus $hostStatus -HostDetail $hostDetail -ExitCode $exitCode
if ($exitCode -eq 0) {
    if ($hostStatus -eq 'STALE') {
        Write-Host 'FAST C# LOOP PASSED (managed checks only; prebuilt host is STALE - rebuild host before native/runtime validation)' -ForegroundColor Yellow
    } else {
        Write-Host 'FAST C# LOOP PASSED (dotnet-only; no cargo; managed probes + selected packs)' -ForegroundColor Green
    }
} else {
    Write-Host 'FAST C# LOOP FAILED' -ForegroundColor Red
}
exit $exitCode

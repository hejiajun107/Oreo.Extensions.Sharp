#requires -Version 5.1
<#
.SYNOPSIS
  Round 76/77 real-client ObjectExtStructured E2E: hidden muted -SPAWN skirmish in
  vera20k.exe with the canonical NativeAOT Pack.ObjectExtStructured (custom struct
  flattening + sorted dictionaries [SaveField] sample), replay verification,
  deterministic repeated mod-run comparison and optional opt-in diagnostic trace.

.DESCRIPTION
  Dedicated script (does not modify client-ext-e2e.ps1). It only writes below
  WorkDir or the explicit -WorkDir path; it never modifies the retail installation,
  the checkout, the pack publish output or any source. It launches only the
  processes it started and stops them on timeout. Always hidden muted
  "-SPAWN -NOAUDIO" with VERA20K_SPAWN_HIDDEN_WINDOW=1 and
  VERA20K_SPAWN_LEAVE_AT_FRAME=$Ticks; no CUA/foreground/global input.

  Runs on a deterministic generated offline map (Seed=4242, sha256 pinned by the
  evidence): control (no pack), mod run 1 and mod run 2. The pack is staged by
  auto-discovery only (<workdir>\mod\Mods\ObjectExtStructured\extensions\{manifest.json,DLL});
  no OREO_NATIVE_EXTENSIONS* variables are set. The log aggregator reads rotated
  ra2-*.log.gz archives plus the live ra2.log, checks audio fail-closed markers on
  the complete text, and writes logs\ra2.aggregated.log.

  Round 77: StructuredStateExt.TraceEnabled now initializes from
  OREO_OBJEXT_STRUCTURED_TRACE == "1" (default false; exact Round 64
  ObjectExtAdvancedDemo static-initializer pattern; no such attribute as
  [OreoExtensionInitializer] exists in this SDK). The canonical pack pin below is
  the Round 77 publish bb14268b...5030 (supersedes R71/R76 944bed2c...4c06).

  Modes:
   * default (no -TraceMode): OREO_OBJEXT_STRUCTURED_TRACE is explicitly cleared
     for the GUI runs. This is the negative control proving the opt-in is inert:
     control/mod1/mod2 must have zero STRUCT lines, final state hashes must equal
     the pinned pre-R77 values (control 10455157698139575519, mod
     5198962761967784482 for the default map at 180 ticks) and mod1/mod2 replays
     stay identical.
   * -TraceMode: OREO_OBJEXT_STRUCTURED_TRACE=1 is set for GUI runs only and is
     cleared before CLI replay verification. Asserts deterministic `STRUCT put
     handle=<h> ticks=0;...` and `STRUCT update handle=<h> ticks=<n>;...` lines with
     real structured field text (Lane/Position/Loadout/Payload/dictionaries/
     OreoRandom/flags/bytes/shorts/signed), per-handle ticks contiguous 1..N,
     mod1 vs mod2 trace text byte-identical (trace-mod1.txt/trace-mod2.txt and
     sha256), control (no pack) zero STRUCT lines, final state hashes still the
     pinned pre-R77 values, and the same six replay-verify cases. Trace lines are
     emitted through ctx.Log to the oreo_ext target ("INFO oreo_ext] STRUCT ...").

  Common assertions in both modes: canonical source DLL hash equals
  -ExpectedPackSha256; manifest sha256 verified line; loaded oreo-pack line
  (backend 1, zero components); preflight 1 planned / 1 loaded / capabilities
  (active); shutdown 1 runtime(s) unloaded; no ERROR oreo_ext or contained
  callback failure; clean shutdown; audio markers absent; control vs mod final
  state hash differs; mod1/mod2 final and sampled replay hashes identical; common
  sampled control-vs-mod replay hashes differ; six --replay-verify cases (control
  replay stock-only; mod1/mod2 replays with pack only, reproducing recorded hash).

  Honest scope: the structured trace is the sample's own deterministic Describe()
  formatting used as an opt-in diagnostic, not an independent byte oracle or an
  exhaustive field-by-field real-client checker; default runs emit no per-field
  logs. No save/load, CoreCLR, LAN/multi, Anim/Bullet or UI claim from this pack.

.EXAMPLE
  powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\client-objext-structured-e2e.ps1 -WorkDir I:\vera\artifacts\round77\structured-trace\debug-default
  powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\client-objext-structured-e2e.ps1 -TraceMode -WorkDir I:\vera\artifacts\round77\structured-trace\debug-trace
  powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\client-objext-structured-e2e.ps1 -ExePath I:\vera\Oreo\target\release\vera20k.exe -WorkDir I:\vera\artifacts\round77\structured-trace\release-default
  powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\client-objext-structured-e2e.ps1 -ExePath I:\vera\Oreo\target\release\vera20k.exe -TraceMode -WorkDir I:\vera\artifacts\round77\structured-trace\release-trace

  Round 80: -Backend NativeAOT (default; R76/R77 behavior unchanged) or CoreCLR.
  CoreCLR stages the rebuilt Pack.CoreClr.ObjectExtStructured output dir under
  Mods\ObjectExtStructured\extensions\packs\ObjectExtStructured\ (pack,
  runtimeconfig, deps, Demo, Sdk, Sdk.Raw) plus
  bridge\oreo_coreclr_bridge.dll copied from ext-coreclr-bridge\target\release,
  with a legacy CoreCLR manifest: runtimes.coreclr { kind="coreclr", bridge,
  packs, runtimeconfig, hashes{ bridge, pack } } (same layout/manifest as the D6
  strict script's legacy non-strict CoreCLR path). Expected loaded line is
  backend 2: "loaded oreo-pack:OreoPack.CoreClr.ObjectExtStructured 0.1.0 (abi
  1.0, backend 2, components )". Pins: CoreCLR pack
  a1e1bf3cec5c757f811d4fcff2a8f25b6ea251b358e24ef9ea357fd345adeb49, bridge
  885f740a3d9f11c9b3c5bd5b55c477979fee0a0a1d19e10b64fcd81c4c8780c8. CLI
  replay-verify sets OREO_NATIVE_EXTENSIONS_MANIFEST to the staged manifest for
  CoreCLR (and OREO_NATIVE_EXTENSIONS to the staged DLL for NativeAOT); all
  extension env vars are cleared for no-ext cases and restored at exit. All
  trace/default/negative-control/state-hash assertions apply to both backends.
#>
[CmdletBinding()]
param(
    [string]$WorkDir = '',
    [string]$Map = '',
    [int]$Ticks = 180,
    [ValidateSet('ObjectExtStructured')]
    [string]$Pack = 'ObjectExtStructured',
    [string]$Ra2Dir = 'I:\Oreo-CnCNet-V2-Fix2-Full-Win64\Oreo\Game\Data',
    [string]$ExePath = '',
    [int]$TimeoutSeconds = 180,
    [string]$ExpectedPackSha256 = 'bb14268b93dff74f76c27ceb3fc6d87faa107dfd8a07fbbc61833b08ac1d5030',
    [ValidateSet('NativeAOT', 'CoreCLR')]
    [string]$Backend = 'NativeAOT',
    [string]$ExpectedCoreClrPackSha256 = 'a1e1bf3cec5c757f811d4fcff2a8f25b6ea251b358e24ef9ea357fd345adeb49',
    [string]$ExpectedBridgeSha256 = '885f740a3d9f11c9b3c5bd5b55c477979fee0a0a1d19e10b64fcd81c4c8780c8',
    [switch]$TraceMode,
    # Pins for the default generated map at 180 ticks (R64/R76 baseline; unchanged by R77 default-off
    # initializer and by trace-only logging). Pass '' to disable when using a custom -Map/-Ticks.
    [string]$ExpectedControlStateHash = '10455157698139575519',
    [string]$ExpectedModStateHash = '5198962761967784482'
)

$ErrorActionPreference = 'Stop'
$RepoRoot = $PSScriptRoot
if ([string]::IsNullOrEmpty($RepoRoot)) { $RepoRoot = Split-Path -Parent $MyInvocation.MyCommand.Path }
if ([string]::IsNullOrEmpty($ExePath)) { $ExePath = Join-Path $RepoRoot 'Oreo\target\debug\vera20k.exe' }
if ([string]::IsNullOrEmpty($WorkDir)) { $WorkDir = Join-Path $RepoRoot 'artifacts\round77\structured-trace\work' }
if (-not [IO.Path]::IsPathRooted($WorkDir)) { $WorkDir = Join-Path (Get-Location).Path $WorkDir }
$WorkDir = [IO.Path]::GetFullPath($WorkDir)
if ($Ticks -lt 1) { throw '-Ticks must be positive' }
if ($TimeoutSeconds -lt 10) { throw '-TimeoutSeconds must be at least 10' }

$utf8 = New-Object System.Text.UTF8Encoding($false)
$envNames = @('VERA20K_SPAWN_HIDDEN_WINDOW', 'VERA20K_SPAWN_LEAVE_AT_FRAME', 'OREO_NATIVE_EXTENSIONS',
    'OREO_NATIVE_EXTENSIONS_MANIFEST', 'OREO_NATIVE_EXTENSIONS_MODS_DIR', 'OREO_EXT_BACKEND', 'OREO_OBJEXT_ADV_TRACE', 'OREO_OBJEXT_STRUCTURED_TRACE', 'OREO_CORECLR_PACK', 'OREO_CORECLR_RUNTIMECONFIG', 'OREO_HOSTFXR')
$savedEnv = @{}
foreach ($name in $envNames) { $savedEnv[$name] = [Environment]::GetEnvironmentVariable($name, 'Process') }

$PackTable = @{
    ObjectExtStructured = @{
        PublishRel = 'extensions\samples\Pack.ObjectExtStructured\bin\Release\net10.0\win-x64\publish'
        Dll = 'OreoPack.ObjectExtStructured.dll'
        ModName = 'ObjectExtStructured'
        Components = @()
        LoadedLine = 'loaded oreo-pack:OreoPack.ObjectExtStructured 0.1.0 (abi 1.0, backend 1, components )'
        CoreClrOutputRel = 'extensions\samples\Pack.CoreClr.ObjectExtStructured\bin\Release\net10.0'
        CoreClrDll = 'OreoPack.CoreClr.ObjectExtStructured.dll'
        CoreClrLoadedLine = 'loaded oreo-pack:OreoPack.CoreClr.ObjectExtStructured 0.1.0 (abi 1.0, backend 2, components )'
        BridgeSourceRel = 'ext-coreclr-bridge\target\release\oreo_coreclr_bridge.dll'
    }
}
$spec = $PackTable[$Pack]
$isCoreClr = ($Backend -eq 'CoreCLR')
$loadedLine = if ($isCoreClr) { $spec.CoreClrLoadedLine } else { $spec.LoadedLine }
if ($isCoreClr) {
    $coreClrOutDir = Join-Path $RepoRoot $spec.CoreClrOutputRel
    $packSource = Join-Path $coreClrOutDir $spec.CoreClrDll
    $expectedPackSha = $ExpectedCoreClrPackSha256.Trim().ToLowerInvariant()
    $expectedBridgeSha = $ExpectedBridgeSha256.Trim().ToLowerInvariant()
    $bridgeSource = Join-Path $RepoRoot $spec.BridgeSourceRel
} else {
    $packSource = Join-Path $RepoRoot (Join-Path $spec.PublishRel $spec.Dll)
    $expectedPackSha = $ExpectedPackSha256.Trim().ToLowerInvariant()
}

function Write-TextFile([string]$Path, [string]$Text) {
    [IO.File]::WriteAllText($Path, $Text, $utf8)
}

function Quote-Arg([string]$Arg) {
    if ($Arg.Length -eq 0) { return '""' }
    if ($Arg -notmatch '[\s"]') { return $Arg }
    $s = $Arg -replace '(\\*)"', '$1$1\"'
    $s = $s -replace '(\\+)$', '$1$1'
    return '"' + $s + '"'
}

function Assert-Contains([string]$Text, [string]$Needle, [string]$What) {
    if (-not $Text.Contains($Needle)) { throw "$What is missing expected evidence: $Needle" }
}

function Invoke-ClientCli([string]$Label, [string[]]$ClientArgs, [string]$WorkingDir) {
    $outPath = Join-Path $cliDir ($Label + '.stdout.txt')
    $errPath = Join-Path $cliDir ($Label + '.stderr.txt')
    $argLine = ($ClientArgs | ForEach-Object { Quote-Arg $_ }) -join ' '
    $sw = [Diagnostics.Stopwatch]::StartNew()
    # ProcessStartInfo (not Start-Process -PassThru) is used here because Windows
    # PowerShell 5.1 can return an empty ExitCode from a redirected Start-Process.
    $psi = New-Object System.Diagnostics.ProcessStartInfo
    $psi.FileName = $ExePath
    $psi.Arguments = $argLine
    $psi.WorkingDirectory = $WorkingDir
    $psi.UseShellExecute = $false
    $psi.RedirectStandardOutput = $true
    $psi.RedirectStandardError = $true
    $psi.CreateNoWindow = $true
    $proc = [System.Diagnostics.Process]::Start($psi)
    $stdout = $proc.StandardOutput.ReadToEnd()
    $stderr = $proc.StandardError.ReadToEnd()
    if (-not $proc.WaitForExit(60000)) {
        try { Stop-Process -Id $proc.Id -Force -ErrorAction SilentlyContinue } catch { }
        throw "CLI '$Label' timed out (PID $($proc.Id))"
    }
    $sw.Stop()
    Write-TextFile $outPath $stdout
    Write-TextFile $errPath $stderr
    return [pscustomobject]@{
        Label = $Label; ExitCode = $proc.ExitCode; Stdout = $stdout.Trim(); Stderr = $stderr.Trim()
        Seconds = [math]::Round($sw.Elapsed.TotalSeconds, 2)
    }
}

function Invoke-ClientGame([string]$Dir, [string]$Label) {
    $outPath = Join-Path $runDir ($Label + '.stdout.txt')
    $errPath = Join-Path $runDir ($Label + '.stderr.txt')
    $sw = [Diagnostics.Stopwatch]::StartNew()
    # ProcessStartInfo keeps a reliable ExitCode on both Windows PowerShell 5.1
    # and PowerShell 7 (Start-Process -PassThru can return an empty ExitCode on 5.1).
    $psi = New-Object System.Diagnostics.ProcessStartInfo
    $psi.FileName = $ExePath
    # Always mute the automated GUI run: this is a headless test and must not
    # initialize music or SFX output (user request, Round 60).
    $psi.Arguments = '-SPAWN -NOAUDIO'
    $psi.WorkingDirectory = $Dir
    $psi.UseShellExecute = $false
    $psi.RedirectStandardOutput = $true
    $psi.RedirectStandardError = $true
    $proc = [System.Diagnostics.Process]::Start($psi)
    $pidStarted = $proc.Id
    $deadlineMs = $TimeoutSeconds * 1000
    while ($sw.ElapsedMilliseconds -lt $deadlineMs) {
        Start-Sleep -Milliseconds 250
        $proc.Refresh()
        if ($proc.HasExited) { break }
    }
    $exited = $proc.HasExited
    $code = $null
    if ($exited) {
        $code = $proc.ExitCode
    } else {
        # Only the process started by this invocation is stopped.
        try { Stop-Process -Id $pidStarted -Force -ErrorAction SilentlyContinue } catch { }
        try { [void]$proc.WaitForExit(5000) } catch { }
    }
    $sw.Stop()
    $stdout = $proc.StandardOutput.ReadToEnd()
    $stderr = $proc.StandardError.ReadToEnd()
    Write-TextFile $outPath $stdout
    Write-TextFile $errPath $stderr
    return [pscustomobject]@{
        Label = $Label; Pid = $pidStarted; Exited = $exited; ExitCode = $code
        TimedOut = (-not $exited); Seconds = [math]::Round($sw.Elapsed.TotalSeconds, 1); Stderr = $stderr
    }
}

function Read-GzipText([string]$Path) {
    # Round 64/76: verbose real-client output can rotate ra2.log; read rotated
    # gzip archives with .NET GZipStream (Windows PowerShell 5.1 safe).
    Add-Type -AssemblyName System.IO.Compression -ErrorAction SilentlyContinue
    $fs = [IO.File]::OpenRead($Path)
    try {
        $gz = New-Object System.IO.Compression.GZipStream($fs, [System.IO.Compression.CompressionMode]::Decompress)
        try {
            $sr = New-Object System.IO.StreamReader($gz, [System.Text.Encoding]::UTF8, $true)
            try { return $sr.ReadToEnd() } finally { $sr.Dispose() }
        } finally { $gz.Dispose() }
    } finally { $fs.Dispose() }
}

function Read-GameEvidence([string]$Dir, [string]$Label, $Run) {
    Write-Host "[$Label] pid=$($Run.Pid) exited=$($Run.Exited) exit_code=$($Run.ExitCode) elapsed=$($Run.Seconds)s"
    if (-not $Run.Exited) { throw "[$Label] real client did not exit within $TimeoutSeconds s and was stopped" }
    if ($Run.ExitCode -ne 0) { throw "[$Label] real client exit code $($Run.ExitCode) (expected 0)" }
    $logDir = Join-Path $Dir 'logs'
    $logPath = Join-Path $logDir 'ra2.log'
    if (-not (Test-Path -LiteralPath $logPath)) { throw "[$Label] missing client log $logPath" }
    # Round 64: aggregate the complete session log: rotated ra2-*.log.gz archives
    # (chronological by name) followed by the live tail ra2.log. Startup,
    # manifest/load and early callback evidence may live only in rotated files.
    $rotated = @(Get-ChildItem -LiteralPath $logDir -Filter 'ra2-*.log.gz' -File -ErrorAction SilentlyContinue | Sort-Object Name)
    $logParts = New-Object System.Collections.Generic.List[string]
    $rotatedInfo = @()
    foreach ($arch in $rotated) {
        $part = Read-GzipText $arch.FullName
        $logParts.Add($part)
        $rotatedInfo += [ordered]@{ name = $arch.Name; gzipBytes = $arch.Length; textChars = $part.Length }
    }
    $logParts.Add([IO.File]::ReadAllText($logPath))
    $log = $logParts -join "`n"
    $aggregatedPath = Join-Path $logDir 'ra2.aggregated.log'
    [IO.File]::WriteAllText($aggregatedPath, $log, $utf8)
    Write-Host "[$Label] log aggregate: rotated=$($rotated.Count) gzip archives, live=$((Get-Item -LiteralPath $logPath).Length)B, combined=$($log.Length) chars -> $aggregatedPath"
    # Headless/GUI automation must never initialize playback. The launch is
    # always "-SPAWN -NOAUDIO"; fail closed if an audio backend ever started in
    # ANY part of the aggregated session (rotated archives + live tail).
    foreach ($audioMarker in @('AudioIndex: loaded', 'SFX output buffer:', 'Music track not found:')) {
        if ($log.Contains($audioMarker)) {
            throw "[$Label] audio output was initialized during muted headless run (missing -NOAUDIO?): $audioMarker"
        }
    }
    $resultPath = Join-Path $Dir 'spawn_result.json'
    if (-not (Test-Path -LiteralPath $resultPath)) { throw "[$Label] missing spawn_result.json" }
    $result = [IO.File]::ReadAllText($resultPath) | ConvertFrom-Json
    $replayDir = Join-Path $Dir 'replays'
    $replay = Get-ChildItem -LiteralPath $replayDir -Filter 'replay_tick*.json' | Sort-Object LastWriteTime -Descending | Select-Object -First 1
    if ($null -eq $replay) { throw "[$Label] no diagnostic replay was written to $replayDir" }
    $raw = [IO.File]::ReadAllText($replay.FullName)
    $ending = [regex]::Match($raw, '"ending"\s*:\s*\{\s*"state_hash"\s*:\s*(\d+)')
    if (-not $ending.Success) { throw "[$Label] replay has no numeric ending.state_hash" }
    $tickMatches = [regex]::Matches($raw, '"tick"\s*:\s*(\d+)')
    if ($tickMatches.Count -lt 1) { throw "[$Label] replay has no ticks" }
    $lastTick = [int]$tickMatches[$tickMatches.Count - 1].Groups[1].Value
    return [pscustomobject]@{
        Label = $Label; Log = $log; LogPath = $logPath; AggregatedLogPath = $aggregatedPath
        RotatedLogs = $rotatedInfo; AggregatedLogChars = $log.Length; Result = $result; ExitCode = $Run.ExitCode
        Seconds = $Run.Seconds; ReplayPath = $replay.FullName; ReplayName = $replay.Name
        ReplayBytes = $replay.Length
        ReplaySha256 = (Get-FileHash -LiteralPath $replay.FullName -Algorithm SHA256).Hash.ToLowerInvariant()
        FinalStateHash = [string]$ending.Groups[1].Value; LastTick = $lastTick; RawReplay = $raw
    }
}

$finalSummary = [ordered]@{ started = (Get-Date).ToString('o'); pack = $Pack; ticks = $Ticks; checks = @() }
$exitCode = 0
try {
    if (-not (Test-Path -LiteralPath $ExePath)) { throw "real client executable not found: $ExePath" }
    if (-not (Test-Path -LiteralPath (Join-Path $Ra2Dir 'ra2md.mix'))) { throw "retail Data directory not found or missing ra2md.mix: $Ra2Dir" }
    if (-not (Test-Path -LiteralPath $packSource)) { throw "published pack not found: $packSource (build the extension samples first)" }
    $ExePath = (Resolve-Path -LiteralPath $ExePath).Path
    $Ra2Dir = (Resolve-Path -LiteralPath $Ra2Dir).Path
    $exeInfo = Get-Item -LiteralPath $ExePath
    $exeSha = (Get-FileHash -LiteralPath $ExePath -Algorithm SHA256).Hash.ToLowerInvariant()
    Write-Output "== real client ObjectExtStructured E2E: pack=$Pack ticks=$Ticks =="
    Write-Output "client: $ExePath"
    Write-Output "client bytes=$($exeInfo.Length) mtime=$($exeInfo.LastWriteTime.ToString('o')) sha256=$exeSha"
    Write-Output "pack source: $packSource"
    $sourcePackSha = (Get-FileHash -LiteralPath $packSource -Algorithm SHA256).Hash.ToLowerInvariant()
    Write-Output "pack source sha256=$sourcePackSha (expected canonical $expectedPackSha)"
    if ($sourcePackSha -ne $expectedPackSha) { throw "canonical structured pack hash mismatch: actual=$sourcePackSha expected=$expectedPackSha; the canonical publish must not be rebuilt/modified for this test. Pass -ExpectedPackSha256 only to intentionally test a different canonical publish." }
    $closureHashes = $null
    if ($isCoreClr) {
        if (-not (Test-Path -LiteralPath $bridgeSource)) { throw "CoreCLR bridge not found: $bridgeSource" }
        $sourceBridgeSha = (Get-FileHash -LiteralPath $bridgeSource -Algorithm SHA256).Hash.ToLowerInvariant()
        Write-Output "bridge source: $bridgeSource sha256=$sourceBridgeSha (expected canonical $expectedBridgeSha)"
        if ($sourceBridgeSha -ne $expectedBridgeSha) { throw "CoreCLR bridge hash mismatch: actual=$sourceBridgeSha expected=$expectedBridgeSha" }
        $requiredClosure = @($spec.CoreClrDll, 'OreoPack.CoreClr.ObjectExtStructured.runtimeconfig.json', 'OreoPack.CoreClr.ObjectExtStructured.deps.json', 'ObjectExtStructuredDemo.dll', 'Oreo.Extensions.Sdk.dll', 'Oreo.Extensions.Sdk.Raw.dll')
        $closureHashes = [ordered]@{}
        foreach ($name in $requiredClosure) {
            $full = Join-Path $coreClrOutDir $name
            if (-not (Test-Path -LiteralPath $full)) { throw "CoreCLR closure file missing: $full" }
            $closureHashes[$name] = (Get-FileHash -LiteralPath $full -Algorithm SHA256).Hash.ToLowerInvariant()
        }
        Write-Output ("CoreCLR closure: " + (($closureHashes.Keys | ForEach-Object { "$_=$($closureHashes[$_])" }) -join ' '))
    }

    New-Item -ItemType Directory -Force -Path $WorkDir | Out-Null
    $controlDir = Join-Path $WorkDir 'control'
    $modDir = Join-Path $WorkDir 'mod'
    $mod2Dir = Join-Path $WorkDir 'mod2'
    $mapGenDir = Join-Path $WorkDir 'mapgen'
    $cliDir = Join-Path $WorkDir 'cli'
    $runDir = Join-Path $WorkDir 'runs'
    foreach ($owned in @($controlDir, $modDir, $mod2Dir, $mapGenDir, $cliDir, $runDir)) {
        if (Test-Path -LiteralPath $owned) { Remove-Item -LiteralPath $owned -Recurse -Force }
    }
    foreach ($owned in @($mapGenDir, $cliDir, $runDir)) { New-Item -ItemType Directory -Force -Path $owned | Out-Null }

    $spawnIni = @"
[Settings]
Name=OreoClientE2E
Scenario=spawnmap.map
PlayerCount=1
Side=0
Color=2
AIPlayers=1
Seed=-2147483648
GameSpeed=1
SpecialHouseIsAlly=No
Credits=5000
Superweapons=No
AlliesAllowed=Yes
[HouseHandicaps]
Multi2=0
[HouseCountries]
Multi2=8
[HouseColors]
Multi2=1
[SpawnLocations]
Multi1=0
Multi2=1
[Multi1_Alliances]
HouseAllyOne=1
[Multi2_Alliances]
HouseAllyOne=0
"@ -replace "`r?`n", "`r`n"
    $configText = "[paths]`r`nra2_dir = `"$($Ra2Dir.Replace('\', '\\'))`"`r`nsettings_dir = `".`"`r`n"

    Write-Output "--- map ---"
    if (-not [string]::IsNullOrEmpty($Map)) {
        if (-not (Test-Path -LiteralPath $Map)) { throw "-Map file not found: $Map" }
        $mapSource = (Resolve-Path -LiteralPath $Map).Path
        Write-Output "using caller map: $mapSource"
    } else {
        # Generate a real 2-player random map with the real client CLI (no UI).
        Write-TextFile (Join-Path $mapGenDir 'config.toml') $configText
        $sed = "[RandomMap]`r`nWidth=0`r`nHeight=0`r`nNumPlayers=2`r`nSeed=4242`r`nMapType=1`r`nTheater=0`r`nVeraFair=yes`r`n"
        Write-TextFile (Join-Path $mapGenDir 'input.sed') $sed
        $mapOut = Join-Path $WorkDir 'generated-spawnmap.yrm'
        if (Test-Path -LiteralPath $mapOut) { Remove-Item -LiteralPath $mapOut -Force }
        $gen = Invoke-ClientCli 'generate-map' @('--generate-map', '--sed', (Join-Path $mapGenDir 'input.sed'), '--output', $mapOut, '--no-mod') $mapGenDir
        if ($gen.ExitCode -ne 0) { throw "--generate-map failed ($($gen.ExitCode)): $($gen.Stderr)" }
        if (-not (Test-Path -LiteralPath $mapOut)) { throw '--generate-map reported success but wrote no file' }
        Write-Output "generated map: $mapOut bytes=$((Get-Item -LiteralPath $mapOut).Length) sha256=$((Get-FileHash -LiteralPath $mapOut -Algorithm SHA256).Hash.ToLowerInvariant())"
        Write-Output "generate-map receipt: $($gen.Stdout)"
        $mapSource = $mapOut
    }
    $finalSummary['mapSha256'] = (Get-FileHash -LiteralPath $mapSource -Algorithm SHA256).Hash.ToLowerInvariant()
    $finalSummary['clientSha256'] = $exeSha

    function Initialize-PlayerDir([string]$Dir) {
        New-Item -ItemType Directory -Force -Path $Dir | Out-Null
        Write-TextFile (Join-Path $Dir 'config.toml') $configText
        Write-TextFile (Join-Path $Dir 'VERA.INI') "[Intro]`r`nPlay=no`r`n"
        Write-TextFile (Join-Path $Dir 'spawn.ini') $spawnIni
        Copy-Item -LiteralPath $mapSource -Destination (Join-Path $Dir 'spawnmap.map') -Force
    }
    Initialize-PlayerDir $controlDir
    Initialize-PlayerDir $modDir
    Initialize-PlayerDir $mod2Dir

    # Auto-discovery layout under each mod player dir: Mods\<Mod>\extensions\manifest.json + closure
    if ($isCoreClr) {
        $relBridge = 'bridge/oreo_coreclr_bridge.dll'
        $relPackDir = 'packs/ObjectExtStructured'
        $relPack = $relPackDir + '/' + $spec.CoreClrDll
        $relRc = $relPackDir + '/OreoPack.CoreClr.ObjectExtStructured.runtimeconfig.json'
        foreach ($player in @($modDir, $mod2Dir)) {
            $pExtDir = Join-Path $player ('Mods\' + $spec.ModName + '\extensions')
            $bridgeDst = Join-Path $pExtDir ($relBridge -replace '/', '\')
            $packsDir = Join-Path $pExtDir ($relPackDir -replace '/', '\')
            New-Item -ItemType Directory -Force -Path (Split-Path -Parent $bridgeDst), $packsDir | Out-Null
            Copy-Item -LiteralPath $bridgeSource -Destination $bridgeDst -Force
            Get-ChildItem -LiteralPath $coreClrOutDir -File | ForEach-Object { Copy-Item -LiteralPath $_.FullName -Destination (Join-Path $packsDir $_.Name) -Force }
            $pInstalled = Join-Path $packsDir $spec.CoreClrDll
            $pPackSha = (Get-FileHash -LiteralPath $pInstalled -Algorithm SHA256).Hash.ToLowerInvariant()
            $pBridgeSha = (Get-FileHash -LiteralPath $bridgeDst -Algorithm SHA256).Hash.ToLowerInvariant()
            if ($pPackSha -ne $expectedPackSha) { throw "installed CoreCLR pack sha256 $pPackSha differs from expected canonical $expectedPackSha" }
            if ($pBridgeSha -ne $expectedBridgeSha) { throw "installed bridge sha256 $pBridgeSha differs from expected canonical $expectedBridgeSha" }
            $legacyHashes = [ordered]@{}
            $legacyHashes[$relBridge] = $pBridgeSha
            $legacyHashes[$relPack] = $pPackSha
            $coreclrRuntime = [ordered]@{ kind = 'coreclr'; bridge = $relBridge; packs = @($relPack); runtimeconfig = $relRc; hashes = $legacyHashes }
            $man = [ordered]@{
                schema = 1; id = 'com.example.oreo-samples.objectextstructured.r80.coreclr'
                name = 'Oreo Round 80 real-client ObjectExtStructured CoreCLR pack'; version = '0.1.0'
                components = @(); runtimes = [ordered]@{ coreclr = $coreclrRuntime }
                trust = 'trusted'; permissions = @()
            }
            $pManifestPath = Join-Path $pExtDir 'manifest.json'
            Write-TextFile $pManifestPath (($man | ConvertTo-Json -Depth 10) + "`n")
            if ($player -eq $modDir) { $extDir = $pExtDir; $installedDll = $pInstalled; $packSha = $pPackSha; $bridgeSha = $pBridgeSha; $manifestPath = $pManifestPath }
            Write-Output "CoreCLR mod (auto-discovery): player=$player pack=$pInstalled bytes=$((Get-Item -LiteralPath $pInstalled).Length) sha256=$pPackSha bridge=$pBridgeSha manifest=$pManifestPath"
        }
    } else {
        $extDir = Join-Path $modDir ('Mods\' + $spec.ModName + '\extensions')
        New-Item -ItemType Directory -Force -Path $extDir | Out-Null
        $installedDll = Join-Path $extDir $spec.Dll
        Copy-Item -LiteralPath $packSource -Destination $installedDll -Force
        $packSha = (Get-FileHash -LiteralPath $installedDll -Algorithm SHA256).Hash.ToLowerInvariant()
        $componentRows = @()
        foreach ($id in $spec.Components) { $componentRows += [ordered]@{ id = $id; version = '1.0.0'; schema = 1 } }
        $manifest = [ordered]@{
            schema = 1; id = 'com.example.oreo-samples.' + $spec.ModName.ToLowerInvariant()
            name = 'Oreo real-client E2E ' + $spec.ModName + ' pack'; version = '0.1.0'
            components = $componentRows
            runtimes = @([ordered]@{ kind = 'nativeaot-pack'; path = $spec.Dll; components = $componentRows; sha256 = $packSha })
            trust = 'trusted'; permissions = @()
        }
        $manifestPath = Join-Path $extDir 'manifest.json'
        Write-TextFile $manifestPath ($manifest | ConvertTo-Json -Depth 8)
        Write-Output "mod (auto-discovery): $installedDll bytes=$((Get-Item -LiteralPath $installedDll).Length) sha256=$packSha"
        if ($packSha -ne $expectedPackSha) { throw "installed pack sha256 $packSha differs from expected canonical $expectedPackSha" }
        # Second independent mod run uses its own directory/copy of the same staged pack + manifest.
        $mod2ExtDir = Join-Path $mod2Dir ('Mods\' + $spec.ModName + '\extensions')
        New-Item -ItemType Directory -Force -Path $mod2ExtDir | Out-Null
        Copy-Item -LiteralPath $installedDll -Destination (Join-Path $mod2ExtDir $spec.Dll) -Force
        Copy-Item -LiteralPath $manifestPath -Destination (Join-Path $mod2ExtDir 'manifest.json') -Force
    }

    # Real GUI client, auto-discovery only: no OREO_NATIVE_EXTENSIONS* variables.
    [Environment]::SetEnvironmentVariable('VERA20K_SPAWN_HIDDEN_WINDOW', '1', 'Process')
    [Environment]::SetEnvironmentVariable('VERA20K_SPAWN_LEAVE_AT_FRAME', [string]$Ticks, 'Process')
    foreach ($name in @('OREO_NATIVE_EXTENSIONS', 'OREO_NATIVE_EXTENSIONS_MANIFEST', 'OREO_NATIVE_EXTENSIONS_MODS_DIR', 'OREO_EXT_BACKEND', 'OREO_OBJEXT_ADV_TRACE', 'OREO_CORECLR_PACK', 'OREO_CORECLR_RUNTIMECONFIG', 'OREO_HOSTFXR')) {
        [Environment]::SetEnvironmentVariable($name, $null, 'Process')
    }
    if ($TraceMode) {
        [Environment]::SetEnvironmentVariable('OREO_OBJEXT_STRUCTURED_TRACE', '1', 'Process')
        Write-Output "trace mode: OREO_OBJEXT_STRUCTURED_TRACE=1 set for GUI runs only (opt-in diagnostic STRUCT put/update trace; cleared before CLI replay-verify)"
    } else {
        [Environment]::SetEnvironmentVariable('OREO_OBJEXT_STRUCTURED_TRACE', $null, 'Process')
        Write-Output "default mode: OREO_OBJEXT_STRUCTURED_TRACE cleared for GUI runs (negative control: expect zero STRUCT lines, pre-R77 baseline state hashes)"
    }
    Write-Output "--- real GUI client: -SPAWN (offline skirmish, hidden automated window, auto-leave at frame $Ticks) ---"
    $controlRun = Invoke-ClientGame $controlDir 'control'
    $control = Read-GameEvidence $controlDir 'control' $controlRun
    Write-Output "control: result=$($control.Result.result) frames=$($control.Result.frames) replay=$($control.ReplayName) final_state_hash=$($control.FinalStateHash)"

    $modRun = Invoke-ClientGame $modDir 'mod'
    $mod = Read-GameEvidence $modDir 'mod' $modRun
    Write-Output "mod1: result=$($mod.Result.result) frames=$($mod.Result.frames) replay=$($mod.ReplayName) final_state_hash=$($mod.FinalStateHash)"

    $mod2Run = Invoke-ClientGame $mod2Dir 'mod2'
    $mod2 = Read-GameEvidence $mod2Dir 'mod2' $mod2Run
    Write-Output "mod2: result=$($mod2.Result.result) frames=$($mod2.Result.frames) replay=$($mod2.ReplayName) final_state_hash=$($mod2.FinalStateHash)"

    # ---- common client/run checks ----
    foreach ($run in @($control, $mod, $mod2)) {
        Assert-Contains $run.Log 'GPU initialized:' ($run.Label + ' client log')
        Assert-Contains $run.Log 'CnCNet offline skirmish:' ($run.Label + ' client log')
        Assert-Contains $run.Log 'VERA20k shut down cleanly' ($run.Label + ' client log')
        if ($run.Result.result -ne 'quit' -or [int]$run.Result.frames -ne $Ticks) { throw "[$($run.Label)] run did not complete the bounded match: result=$($run.Result.result) frames=$($run.Result.frames) expected=$Ticks" }
        if ($run.LastTick -ne $Ticks) { throw "[$($run.Label)] replay last tick $($run.LastTick) != $Ticks" }
        if ($run.Log -match 'ERROR\s+oreo_ext') { throw "[$($run.Label)] oreo_ext reported an error" }
        if ($run.Log -match 'callback failed and was contained') { throw "[$($run.Label)] unexpected contained callback failure in structured pack run" }
    }
    if ($control.Log -match 'oreo_ext|loaded oreo-pack|native extension manifest') { throw 'control log unexpectedly mentions extension loading' }

    function Get-StructTraceLines([string]$Text) {
        $found = New-Object System.Collections.Generic.List[string]
        foreach ($line in ($Text -split "`r?`n")) {
            $idx = $line.IndexOf('STRUCT ')
            if ($idx -ge 0) { $found.Add($line.Substring($idx)) }
        }
        return $found
    }
    $controlStructLines = @(Get-StructTraceLines $control.Log)
    $modStructLines = @(Get-StructTraceLines $mod.Log)
    $mod2StructLines = @(Get-StructTraceLines $mod2.Log)
    if ($controlStructLines.Count -ne 0) { throw "control run (no pack) unexpectedly emitted $($controlStructLines.Count) STRUCT trace line(s)" }
    if (-not $TraceMode) {
        if ($modStructLines.Count -ne 0 -or $mod2StructLines.Count -ne 0) { throw "negative control failed: STRUCT lines emitted without OREO_OBJEXT_STRUCTURED_TRACE=1 (mod=$($modStructLines.Count) mod2=$($mod2StructLines.Count)); opt-in is not inert" }
        Write-Output "PASS negative control: zero STRUCT lines in control, mod1 and mod2 without OREO_OBJEXT_STRUCTURED_TRACE"
    }

    # ---- mod pack load / manifest / preflight evidence (aggregated full log) ----
    $extPrefix = 'Mods\' + $spec.ModName + '\extensions\'
    $preflightPattern = 'native extensions preflight: 1 runtime\(s\) planned, 1 loaded, capabilities 0x[0-9a-f]+ \(active\)'
    $preflightLines = @()
    $coreClrVerifiedLines = @()
    $coreClrSummaryLines = @()
    $coreClrLayoutLines = @()
    $manifestInfo = ''
    if ($isCoreClr) {
        $bridgeVerifiedRegex = 'manifest sha256 verified for ' + [regex]::Escape($extPrefix) + 'bridge[\\/]oreo_coreclr_bridge\.dll: ' + [regex]::Escape($bridgeSha)
        $packVerifiedRegex = 'manifest sha256 verified for ' + [regex]::Escape($extPrefix) + 'packs[\\/]ObjectExtStructured[\\/]OreoPack\.CoreClr\.ObjectExtStructured\.dll: ' + [regex]::Escape($packSha)
        $manifestInfo = 'bridge=' + $relBridge + ' sha256=' + $bridgeSha + '; pack=' + $relPack + ' sha256=' + $packSha + '; manifest=' + $manifestPath
    } else {
        $manifestNeedle = 'manifest sha256 verified for ' + $extPrefix + $spec.Dll + ': ' + $packSha
        $manifestInfo = $manifestNeedle
    }
    foreach ($run in @($mod, $mod2)) {
        if ($isCoreClr) {
            if ($run.Log -notmatch $bridgeVerifiedRegex) { throw "[$($run.Label)] missing CoreCLR bridge manifest sha256 verified line (expected path under $extPrefix bridge/) for $bridgeSha" }
            if ($run.Log -notmatch $packVerifiedRegex) { throw "[$($run.Label)] missing CoreCLR pack manifest sha256 verified line (expected packs/ObjectExtStructured/) for $packSha" }
            if ($run.Log -notmatch 'manifest hashes verified for .*: 2 artifact\(s\) \(bridge \+ all packs\)') { throw "[$($run.Label)] missing legacy CoreCLR manifest hashes summary (2 artifacts: bridge + all packs)" }
            $coreClrVerifiedLines += @($run.Log -split "`r?`n" | Where-Object { $_ -match 'manifest sha256 verified for ' } | ForEach-Object { $_.Substring($_.IndexOf('manifest sha256 verified for ')) })
            $coreClrSummaryLines += @([regex]::Matches($run.Log, 'manifest hashes verified for [^\r\n]+') | ForEach-Object { $_.Value })
            $coreClrLayoutLines += @([regex]::Matches($run.Log, 'coreclr layout=[^\r\n]+') | ForEach-Object { $_.Value })
        } else {
            Assert-Contains $run.Log $manifestNeedle ($run.Label + ' client log')
        }
        Assert-Contains $run.Log $loadedLine ($run.Label + ' client log')
        if ($run.Log -notmatch $preflightPattern) { throw "[$($run.Label)] missing active native runtime preflight line (expected 1 planned, 1 loaded, capabilities ... (active))" }
        Assert-Contains $run.Log 'native extensions shutdown: 1 runtime(s) unloaded' ($run.Label + ' client log')
        $pfm = [regex]::Match($run.Log, $preflightPattern)
        $preflightLines += $pfm.Value
    }
    Write-Output "mod preflight (both runs): $($preflightLines[0])"
    if ($isCoreClr) { Write-Output "CoreCLR verified/summary/layout lines: verified=$($coreClrVerifiedLines.Count) summary=$($coreClrSummaryLines.Count) layout=$($coreClrLayoutLines.Count) summary0=$($coreClrSummaryLines[0])" }

    # ---- state hash / deterministic evolution ----
    if ($control.FinalStateHash -eq $mod.FinalStateHash) { throw "extension loaded but did not change the real simulation's final state hash ($($mod.FinalStateHash))" }
    if ($mod.FinalStateHash -ne $mod2.FinalStateHash) { throw "mod run1 final hash $($mod.FinalStateHash) != mod run2 final hash $($mod2.FinalStateHash); deterministic mod evolution not observed" }
    if (-not [string]::IsNullOrEmpty($ExpectedControlStateHash) -and $control.FinalStateHash -ne $ExpectedControlStateHash) { throw "control final state hash $($control.FinalStateHash) != pinned pre-R77 baseline $ExpectedControlStateHash" }
    if (-not [string]::IsNullOrEmpty($ExpectedModStateHash) -and $mod.FinalStateHash -ne $ExpectedModStateHash) { throw "mod final state hash $($mod.FinalStateHash) != pinned pre-R77 baseline $ExpectedModStateHash (default behavior changed?)" }
    Write-Output "PASS load+simulation effect: auto-discovered manifest verified, runtime active, final state hash changed and equals pinned pre-R77 baselines (control=$($control.FinalStateHash) mod=$($mod.FinalStateHash) mod2=$($mod2.FinalStateHash))"

    function Get-ReplayHashSamples($Evidence) {
        $obj = $Evidence.RawReplay | ConvertFrom-Json
        $map = [ordered]@{}
        foreach ($t in $obj.ticks) {
            $prop = $t.PSObject.Properties['state_hash']
            if ($null -ne $prop -and $null -ne $prop.Value) { $map[[string]$t.tick] = [string]$prop.Value }
        }
        return $map
    }
    $ctlSamples = Get-ReplayHashSamples $control
    $modSamples = Get-ReplayHashSamples $mod
    $mod2Samples = Get-ReplayHashSamples $mod2
    $ctlVsModCommon = 0; $ctlVsModDiff = @()
    foreach ($k in $modSamples.Keys) {
        if ($ctlSamples.Contains($k)) {
            $ctlVsModCommon++
            if ([string]$ctlSamples[$k] -ne [string]$modSamples[$k]) { $ctlVsModDiff += [int]$k }
        }
    }
    $ctlVsModDiff = @($ctlVsModDiff | Sort-Object)
    $modVsMod2Common = 0; $modVsMod2Diff = @()
    foreach ($k in $modSamples.Keys) {
        if ($mod2Samples.Contains($k)) {
            $modVsMod2Common++
            if ([string]$modSamples[$k] -ne [string]$mod2Samples[$k]) { $modVsMod2Diff += [int]$k }
        }
    }
    $modVsMod2Diff = @($modVsMod2Diff | Sort-Object)
    Write-Output "replay sampled state hashes: control=$($ctlSamples.Count) mod1=$($modSamples.Count) mod2=$($mod2Samples.Count); common(control,mod1)=$ctlVsModCommon diff=$($ctlVsModDiff.Count) ticks=[$($ctlVsModDiff -join ',')]; common(mod1,mod2)=$modVsMod2Common diff=$($modVsMod2Diff.Count)"
    if ($ctlVsModCommon -lt 1) { throw 'replay has no common sampled state_hash to compare control vs mod' }
    if ($ctlVsModDiff.Count -lt 1) { throw 'control and mod replay sampled state hashes are identical although final hashes differ; structured state evolution evidence missing' }
    if ($modVsMod2Common -ne $modSamples.Count -or $modVsMod2Diff.Count -ne 0) { throw "mod run1 and run2 sampled replay state hashes differ or are incomplete (common=$modVsMod2Common diff=$($modVsMod2Diff.Count))" }
    Write-Output "PASS deterministic mod evolution: mod1 and mod2 sampled state hashes identical on $modVsMod2Common ticks; control vs mod differ on $($ctlVsModDiff.Count)/$ctlVsModCommon sampled ticks (first differing tick $($ctlVsModDiff[0]))"

    # ---- Round 77: opt-in diagnostic STRUCT trace evidence (trace mode) / zero lines (default mode) ----
    $structTraceEvidence = [ordered]@{
        traceMode = [bool]$TraceMode
        traceEnv = if ($TraceMode) { 'OREO_OBJEXT_STRUCTURED_TRACE=1 (GUI runs only; cleared before CLI replay-verify)' } else { 'cleared/unset (negative control)' }
        controlStructLines = $controlStructLines.Count
        mod1StructLines = $modStructLines.Count
        mod2StructLines = $mod2StructLines.Count
        mod1PutLines = 0
        mod1UpdateLines = 0
        mod2PutLines = 0
        mod2UpdateLines = 0
        putHandles = @()
        handleUpdateCounts = [ordered]@{}
        perHandleTicksContiguous = $false
        mod1VsMod2TraceIdentical = $null
        traceSha256Mod1 = ''
        traceSha256Mod2 = ''
        traceMod1Path = ''
        traceMod2Path = ''
        fieldEvidenceChecks = @()
        structLineObserved = $false
        realClientStructuredFieldTraceObserved = $false
    }
    if ($TraceMode) {
        if ($modStructLines.Count -lt 1) { throw 'trace mode: mod1 emitted no STRUCT lines although OREO_OBJEXT_STRUCTURED_TRACE=1 was set' }
        if ($mod2StructLines.Count -lt 1) { throw 'trace mode: mod2 emitted no STRUCT lines although OREO_OBJEXT_STRUCTURED_TRACE=1 was set' }
        $putPattern = '^STRUCT put handle=(\d+) ticks=0;'
        $updatePattern = '^STRUCT update handle=(\d+) ticks=(\d+);'
        $putLines = @($modStructLines | Where-Object { $_ -match $putPattern })
        $updateLines = @($modStructLines | Where-Object { $_ -match $updatePattern })
        $otherStructLines = @($modStructLines | Where-Object { $_ -notmatch $putPattern -and $_ -notmatch $updatePattern })
        if ($otherStructLines.Count -ne 0) { throw "trace mode: unexpected STRUCT line shape: $($otherStructLines[0])" }
        if ($putLines.Count -lt 1) { throw 'trace mode: no STRUCT put handle=... ticks=0 lines observed' }
        if ($updateLines.Count -lt 1) { throw 'trace mode: no STRUCT update handle=... lines observed' }
        $putHandles = @(); $byHandle = @{}
        foreach ($line in $putLines) {
            $m = [regex]::Match($line, $putPattern); if (-not $m.Success) { throw "trace mode: malformed put line: $line" }
            $h = $m.Groups[1].Value
            if ($putHandles -notcontains $h) { $putHandles += $h }
        }
        foreach ($line in $updateLines) {
            $m = [regex]::Match($line, $updatePattern); if (-not $m.Success) { throw "trace mode: malformed update line: $line" }
            $h = $m.Groups[1].Value; $tk = [int]$m.Groups[2].Value
            if (-not $byHandle.ContainsKey($h)) { $byHandle[$h] = New-Object System.Collections.Generic.List[int] }
            $byHandle[$h].Add($tk)
        }
        $handleSummary = [ordered]@{}
        $contiguous = $true
        foreach ($h in ($byHandle.Keys | Sort-Object { [int]$_ })) {
            $tickSeq = $byHandle[$h]
            for ($i = 0; $i -lt $tickSeq.Count; $i++) { if ($tickSeq[$i] -ne ($i + 1)) { $contiguous = $false } }
            $handleSummary[[string]$h] = [ordered]@{ updateLines = $tickSeq.Count; firstTick = $tickSeq[0]; lastTick = $tickSeq[$tickSeq.Count - 1]; contiguousFrom1 = $true }
        }
        if (-not $contiguous) { throw 'trace mode: per-handle STRUCT update ticks are not contiguous 1..N in emitted order' }
        if ($putHandles.Count -lt 1) { throw 'trace mode: zero put handles' }
        $updateHandles = @($byHandle.Keys)
        $overlap = @($putHandles | Where-Object { $updateHandles -contains $_ })
        if ($overlap.Count -lt 1) { throw 'trace mode: no handle has both STRUCT put and STRUCT update lines' }

        # mod1 vs mod2 trace text must be byte-identical (deterministic handles/values).
        $traceText1 = ($modStructLines -join "`n")
        $traceText2 = ($mod2StructLines -join "`n")
        $tracePath1 = Join-Path $WorkDir 'trace-mod1.txt'
        $tracePath2 = Join-Path $WorkDir 'trace-mod2.txt'
        Write-TextFile $tracePath1 $traceText1
        Write-TextFile $tracePath2 $traceText2
        $traceSha1 = (Get-FileHash -LiteralPath $tracePath1 -Algorithm SHA256).Hash.ToLowerInvariant()
        $traceSha2 = (Get-FileHash -LiteralPath $tracePath2 -Algorithm SHA256).Hash.ToLowerInvariant()
        if ($traceText1 -ne $traceText2 -or $traceSha1 -ne $traceSha2) { throw "trace mode: mod1 and mod2 STRUCT trace text differ (sha1=$traceSha1 sha2=$traceSha2 lines $($modStructLines.Count) vs $($mod2StructLines.Count))" }
        $mod2PutLines = @($mod2StructLines | Where-Object { $_ -match $putPattern })
        $mod2UpdateLines = @($mod2StructLines | Where-Object { $_ -match $updatePattern })

        # Real structured field evidence from the sample's deterministic Describe() output.
        $checks = New-Object System.Collections.Generic.List[string]
        function Assert-TraceFragment([string]$Line, [string]$Fragment, [string]$What) {
            if (-not $Line.Contains($Fragment)) { throw "trace field evidence missing ($What): expected fragment '$Fragment' in line: $($Line.Substring(0, [Math]::Min(240, $Line.Length)))" }
            $script:__traceCheckCount++
        }
        $script:__traceCheckCount = 0
        # Put line: values depend on handle (Position = 100+h,-50-h; Callsign put-h; Ammo 1000+h).
        $put0 = $putLines[0]
        $put0HandleMatch = [regex]::Match($put0, '^STRUCT put handle=(\d+) ticks=0;')
        $h0 = [int]$put0HandleMatch.Groups[1].Value
        Assert-TraceFragment $put0 ("STRUCT put handle=$h0 ticks=0;lane=1;pos=" + (100 + $h0) + "," + (-50 - $h0) + ";") 'Put Lane/Position'
        Assert-TraceFragment $put0 ("loadout=lane=2,ammo=" + (1000 + $h0) + ",ready=1,anchor=7,8,opt=42,callsign=put-" + $h0 + ",checks=[-9223372036854775808,0,9223372036854775807],marks={a=1,b=2,c=3},mags=[1,2,3];") 'Put flattened UnitLoadout (nested GridPoint/enum/string/array/dictionary/List)'
        Assert-TraceFragment $put0 'payload=flags=3,seed=' 'Put RichPayload flags/random'
        Assert-TraceFragment $put0 ',drift=3FF8000000000000;' 'Put RichPayload double'
        Assert-TraceFragment $put0 'counters={=0,Alpha=1,alpha=2,beta=-1,zeta=3,ä=9,😀=4};' 'Put string-keyed Counters sorted ordinal'
        Assert-TraceFragment $put0 'labels={-2147483648=min,-1=neg,0=zero,7=seven,2147483647=max};' 'Put int-keyed Labels sorted numeric'
        Assert-TraceFragment $put0 'stances={l=1,n=200,r=2};' 'Put enum-valued Stances'
        Assert-TraceFragment $put0 'totals={-10=-9223372036854775808,0=0,10=9223372036854775807};' 'Put long-valued Totals'
        Assert-TraceFragment $put0 'streams={a=0,b=18446744073709551615,c=42};' 'Put OreoRandom-state Streams'
        Assert-TraceFragment $put0 'notes={empty=,nul=x\0y,quote=a"b\\c,unicode=漢字-üñíçødé};' 'Put string-valued Notes with NUL/quote/unicode'
        Assert-TraceFragment $put0 'flags={no=0,unsure=1,yes=1};' 'Put bool-valued Flags'
        Assert-TraceFragment $put0 'weights={-2=BFE0000000000000,1=0000000000000001,2=4004000000000000,3=7FEFFFFFFFFFFFFF,4=FFF8000000000000,5=FFF0000000000000,6=8000000000000000};' 'Put double-valued Weights bit patterns (incl NaN/Inf/-0.0)'
        Assert-TraceFragment $put0 'bytes={ff=255,mid=128,zero=0};' 'Put byte-valued Bytes'
        Assert-TraceFragment $put0 'shorts={-2=0,0=32768,2=65535};' 'Put ushort-valued Shorts'
        Assert-TraceFragment $put0 'signed={max=32767,min=-32768,zero=0}' 'Put short-valued Signed'
        $checks.Add('Put: Lane/Position/Loadout(flattened nested struct)/Payload/dictionaries (string,int keys; int,string,enum,long,OreoRandom,bool,double,byte,ushort,short values)')
        # Tick 1 update line: handle-independent structured extremes (compare with R64 harness transcript).
        $tick1Lines = @($updateLines | Where-Object { $_ -match ' ticks=1;lane=255;pos=-2147483648,2147483647;' })
        if ($tick1Lines.Count -lt 1) { throw 'trace mode: no handle reached ticks=1 with expected structured extremes' }
        $u1 = $tick1Lines[0]
        Assert-TraceFragment $u1 'loadout=lane=254,ammo=65535,ready=0,anchor=-2147483648,2147483647,opt=-42,callsign=üñíçødé-漢字-😀,checks=[],marks={=0,a=1,m=13,z=26},mags=[65535,0,7];' 'Update tick1 flattened UnitLoadout extremes/unicode/empty array/nested map/list'
        Assert-TraceFragment $u1 'payload=flags=2147483653,seed=16045690984503111693,drift=FFF0000000000000;' 'Update tick1 Payload flags/RNG state/negative-infinity bits'
        Assert-TraceFragment $u1 'counters={=5,A=11,Z=99,a=1,a\0=1111,aa=111,é=6,漢字=9,😀=7,=8};' 'Update tick1 Counters ordinal ordering incl empty/case/NUL/emoji/private-use/CJK'
        Assert-TraceFragment $u1 'labels={-2147483648=min,-2147483647=min+1,-1=neg,0=zero,1=one,2147483647=max};' 'Update tick1 Labels int extremes'
        Assert-TraceFragment $u1 'stances={l=1,m=0,n=200,r=2};' 'Update tick1 undefined enum 200 and empty key'
        Assert-TraceFragment $u1 'totals={-10=-9223372036854775808,0=0,10=9223372036854775807,123456789=123456789012345};' 'Update tick1 Totals long extremes'
        Assert-TraceFragment $u1 'streams={0=0,a=1,m=18446744073709551615};' 'Update tick1 Streams OreoRandom 0/1/max'
        Assert-TraceFragment $u1 'notes={empty=,long=' 'Update tick1 Notes 300-char value present'
        Assert-TraceFragment $u1 'nul=x\0y,quote=a"b\\c,unicode=漢字-üñíçødé😀};' 'Update tick1 Notes NUL/quote/emoji unicode values'
        Assert-TraceFragment $u1 'flags={no=0,yes=1};' 'Update tick1 Flags'
        Assert-TraceFragment $u1 'weights={-2147483648=FFEFFFFFFFFFFFFF,-1=8000000000000000,0=0000000000000001,7=7FF0000000000000,8=FFF8000000000000,2147483647=7FEFFFFFFFFFFFFF};' 'Update tick1 Weights extremes/negative zero/positive infinity/NaN bits'
        Assert-TraceFragment $u1 'bytes={a=0,b=1,c=255};' 'Update tick1 Bytes'
        Assert-TraceFragment $u1 'shorts={-1=65535,0=65534,1=1};' 'Update tick1 Shorts'
        Assert-TraceFragment $u1 'signed={a=1,b=-1}' 'Update tick1 Signed'
        $checks.Add('Update tick1: flattened struct extremes/unicode/nullable -42/flags/RNG/NaN/Infinity/-0.0 and all 11 dictionaries with sorted keys')
        # Tick 4 large reverse-inserted map evidence (some handle must reach tick4 within 180 ticks).
        $tick4Lines = @($updateLines | Where-Object { $_ -match ' ticks=4;lane=1;pos=300,-300;' })
        if ($tick4Lines.Count -lt 1) { throw 'trace mode: no handle reached ticks=4 with expected structured 300-entry map state' }
        $u4 = $tick4Lines[0]
        Assert-TraceFragment $u4 'counters={key-000=-150000,key-001=-142081,key-002=-134162,key-003=-126243,key-004=-118324,' 'Update tick4 300-entry Counters sorted ordinal (start)'
        Assert-TraceFragment $u4 'key-299=' 'Update tick4 Counters key-299 present'
        Assert-TraceFragment $u4 'labels={-5550=label-0,-5513=label-1,-5476=label-2,' 'Update tick4 300-entry Labels sorted numeric (start)'
        Assert-TraceFragment $u4 '5513=label-299}' 'Update tick4 Labels key 5513=label-299'
        Assert-TraceFragment $u4 'payload=flags=0,seed=0,drift=C0934A0000000000;' 'Update tick4 Payload drift -1234.5 bits'
        $checks.Add('Update tick4: 300-entry reverse-inserted Counters/Labels/Totals ordered deterministically, payload drift bits')
        $structTraceEvidence.mod1PutLines = $putLines.Count
        $structTraceEvidence.mod1UpdateLines = $updateLines.Count
        $structTraceEvidence.mod2PutLines = $mod2PutLines.Count
        $structTraceEvidence.mod2UpdateLines = $mod2UpdateLines.Count
        $structTraceEvidence.putHandles = @($putHandles | Sort-Object { [int]$_ })
        $structTraceEvidence.handleUpdateCounts = $handleSummary
        $structTraceEvidence.perHandleTicksContiguous = $true
        $structTraceEvidence.mod1VsMod2TraceIdentical = $true
        $structTraceEvidence.traceSha256Mod1 = $traceSha1
        $structTraceEvidence.traceSha256Mod2 = $traceSha2
        $structTraceEvidence.traceMod1Path = $tracePath1
        $structTraceEvidence.traceMod2Path = $tracePath2
        $structTraceEvidence.fieldEvidenceChecks = $checks
        $structTraceEvidence.structLineObserved = $true
        $structTraceEvidence.realClientStructuredFieldTraceObserved = $true
        Write-Output "STRUCT trace evidence: mod1 put=$($putLines.Count) update=$($updateLines.Count); mod2 put=$($mod2PutLines.Count) update=$($mod2UpdateLines.Count); control=$($controlStructLines.Count); handles=$($putHandles.Count) put / $($byHandle.Count) update; per-handle update ticks contiguous 1..N; mod1==mod2 trace sha256=$traceSha1; fragments checked=$($script:__traceCheckCount)"
        Write-Output "PASS opt-in STRUCT trace: deterministic real structured put/update lines on both mod runs, identical trace text mod1==mod2, control zero lines, newly pinned pack hash and pre-R77 baseline state hashes preserved"
    } else {
        Write-Output "PASS opt-in inert: default run emitted zero STRUCT lines in control/mod1/mod2; pre-R77 state hashes preserved"
    }

    # ---- real client CLI: --replay-verify cross-checks ----
    Write-Output "--- real client CLI: --replay-verify cross-checks ---"
    $verifyResults = [ordered]@{}
    function Invoke-VerifyCase([string]$Label, [string]$ReplayPath, [bool]$WithExt, [int]$ExpectExit, [string]$ExpectHash) {
        foreach ($name in @('OREO_NATIVE_EXTENSIONS', 'OREO_NATIVE_EXTENSIONS_MANIFEST', 'OREO_NATIVE_EXTENSIONS_MODS_DIR', 'OREO_EXT_BACKEND', 'OREO_CORECLR_PACK', 'OREO_CORECLR_RUNTIMECONFIG', 'OREO_HOSTFXR')) {
            [Environment]::SetEnvironmentVariable($name, $null, 'Process')
        }
        $extensionEnvDesc = ''
        if ($WithExt) {
            if ($isCoreClr) {
                [Environment]::SetEnvironmentVariable('OREO_NATIVE_EXTENSIONS_MANIFEST', $manifestPath, 'Process')
                $extensionEnvDesc = 'OREO_NATIVE_EXTENSIONS_MANIFEST=' + $manifestPath
            } else {
                [Environment]::SetEnvironmentVariable('OREO_NATIVE_EXTENSIONS', $installedDll, 'Process')
                $extensionEnvDesc = 'OREO_NATIVE_EXTENSIONS=' + $installedDll
            }
        }
        $res = Invoke-ClientCli $Label @('--replay-verify', $ReplayPath, '--ra2-dir', $Ra2Dir) $WorkDir
        $hash = ''
        if ($res.ExitCode -eq 0) {
            $m = [regex]::Match($res.Stdout, '"final_state_hash"\s*:\s*(\d+)')
            if ($m.Success) { $hash = $m.Groups[1].Value }
        }
        $shown = if ($res.ExitCode -eq 0) { "final_state_hash=$hash" } else { "stderr=$($res.Stderr)" }
        Write-Host "[$Label] exit=$($res.ExitCode) elapsed=$($res.Seconds)s $shown"
        if ($res.ExitCode -ne $ExpectExit) { throw "[$Label] replay-verify exit $($res.ExitCode), expected $ExpectExit" }
        if ($ExpectExit -eq 0) {
            if ($hash -ne $ExpectHash) { throw "[$Label] replay-verify hash $hash != recorded $ExpectHash" }
        } else {
            if ($res.Stderr -notmatch 'differs|mismatch') { throw "[$Label] replay-verify failed for an unexpected reason: $($res.Stderr)" }
        }
        $verifyResults[$Label] = [ordered]@{ exit = $res.ExitCode; final_state_hash = $hash; stderr = $res.Stderr; stdout = $res.Stdout; withExtension = $WithExt; extensionEnv = $extensionEnvDesc }
        return $res
    }
    [void](Invoke-VerifyCase 'control-noext' $control.ReplayPath $false 0 $control.FinalStateHash)
    [void](Invoke-VerifyCase 'control-with-ext' $control.ReplayPath $true 1 '')
    [void](Invoke-VerifyCase 'mod-with-ext' $mod.ReplayPath $true 0 $mod.FinalStateHash)
    [void](Invoke-VerifyCase 'mod-noext' $mod.ReplayPath $false 1 '')
    [void](Invoke-VerifyCase 'mod2-with-ext' $mod2.ReplayPath $true 0 $mod2.FinalStateHash)
    [void](Invoke-VerifyCase 'mod2-noext' $mod2.ReplayPath $false 1 '')
    Write-Output "PASS replay verification: stock replay passes stock / rejects extension; both mod replays pass with extension / reject stock; reproduced hashes=$($mod.FinalStateHash) and $($mod2.FinalStateHash)"

    $structuredEvidence = [ordered]@{
        packSource = $packSource
        packSourceSha256 = $sourcePackSha
        expectedCanonicalPackSha256 = $expectedPackSha
        installedPackSha256 = $packSha
        backend = $Backend
        isCoreClr = $isCoreClr
        loadedLine = $loadedLine
        preflightLine = $preflightLines[0]
        manifestVerifiedLine = $manifestInfo
        coreClrClosure = $closureHashes
        coreClrBridgeSha256 = if ($isCoreClr) { $bridgeSha } else { '' }
        coreClrVerifiedLines = @($coreClrVerifiedLines)
        coreClrSummaryLine = if ($coreClrSummaryLines.Count -gt 0) { $coreClrSummaryLines[0] } else { '' }
        coreClrLayoutLines = @($coreClrLayoutLines)
        shutdownUnloadLine = 'native extensions shutdown: 1 runtime(s) unloaded'
        controlFinalStateHash = $control.FinalStateHash
        mod1FinalStateHash = $mod.FinalStateHash
        mod2FinalStateHash = $mod2.FinalStateHash
        modFinalHashDiffersControl = ($mod.FinalStateHash -ne $control.FinalStateHash)
        mod1Mod2FinalHashEqual = ($mod.FinalStateHash -eq $mod2.FinalStateHash)
        replayHashSamples = [ordered]@{ control = $ctlSamples.Count; mod1 = $modSamples.Count; mod2 = $mod2Samples.Count }
        controlVsMod1CommonHashTicks = $ctlVsModCommon
        controlVsMod1DifferingHashTicks = @($ctlVsModDiff)
        mod1VsMod2CommonHashTicks = $modVsMod2Common
        mod1VsMod2DifferingHashTicks = @($modVsMod2Diff)
        realClientStructuredFieldTraceObserved = [bool]$TraceMode
        traceMode = [bool]$TraceMode
        expectedControlStateHash = $ExpectedControlStateHash
        expectedModStateHash = $ExpectedModStateHash
        boundary = if ($TraceMode) { 'R77/R80 opt-in diagnostic trace (OREO_OBJEXT_STRUCTURED_TRACE=1) only; sample TraceEnabled defaults false and is inert without the env var. Trace text is the sample own deterministic Describe() formatting, not an independent byte oracle or exhaustive field-by-field checker. R80 adds CoreCLR backend real-client load/trace/replay via legacy coreclr manifest; no save/load/LAN/Anim/Bullet claim; single Techno [OreoObjectExtension].' } else { 'R77/R80 default (no OREO_OBJEXT_STRUCTURED_TRACE): zero STRUCT lines in control/mod1/mod2 (opt-in inert); state/replay hashes equal pinned pre-R77 baselines. Evidence proves real-client load + deterministic state evolution/replay; per-field logs require -TraceMode. Per-field correctness also remains the R64 352-check harness. Single Techno [OreoObjectExtension]; no Anim/Bullet claim.' }
    }

    $finalSummary['ok'] = $true
    $finalSummary['exePath'] = $ExePath
    $finalSummary['exeBytes'] = $exeInfo.Length
    $finalSummary['exeMtime'] = $exeInfo.LastWriteTime.ToString('o')
    $finalSummary['exeSha256'] = $exeSha
    $finalSummary['pack'] = $Pack
    $finalSummary['packDllSha256'] = $packSha
    $finalSummary['ticks'] = $Ticks
    $finalSummary['backend'] = $Backend
    $finalSummary['control'] = [ordered]@{
        exitCode = $control.ExitCode; seconds = $control.Seconds; result = $control.Result.result; frames = $control.Result.frames
        replay = $control.ReplayName; replaySha256 = $control.ReplaySha256; finalStateHash = $control.FinalStateHash
        extensionLogLines = 0; rotatedLogs = $control.RotatedLogs; aggregatedLogChars = $control.AggregatedLogChars
    }
    $finalSummary['mod'] = [ordered]@{
        exitCode = $mod.ExitCode; seconds = $mod.Seconds; result = $mod.Result.result; frames = $mod.Result.frames
        replay = $mod.ReplayName; replaySha256 = $mod.ReplaySha256; finalStateHash = $mod.FinalStateHash
        loadedLine = $loadedLine; rotatedLogs = $mod.RotatedLogs; aggregatedLogPath = $mod.AggregatedLogPath; aggregatedLogChars = $mod.AggregatedLogChars
    }
    $finalSummary['mod2'] = [ordered]@{
        exitCode = $mod2.ExitCode; seconds = $mod2.Seconds; result = $mod2.Result.result; frames = $mod2.Result.frames
        replay = $mod2.ReplayName; replaySha256 = $mod2.ReplaySha256; finalStateHash = $mod2.FinalStateHash
        loadedLine = $loadedLine; rotatedLogs = $mod2.RotatedLogs; aggregatedLogPath = $mod2.AggregatedLogPath; aggregatedLogChars = $mod2.AggregatedLogChars
    }
    $finalSummary['logAggregation'] = 'live logs\ra2.log + chronological rotated logs\ra2-*.log.gz (GZipStream); full text also written to logs\ra2.aggregated.log; audio fail-closed markers checked on full aggregate'
    $finalSummary['replayVerify'] = $verifyResults
    $finalSummary['structured'] = $structuredEvidence
    $finalSummary['trace'] = $structTraceEvidence
    $finalSummary['traceMode'] = [bool]$TraceMode
    $finalSummary['workDir'] = $WorkDir
    Write-Output "RESULT: PASS real client ObjectExtStructured E2E (backend=$Backend, pack=$Pack, ticks=$Ticks; canonicalPack=$packSha; traceMode=$([bool]$TraceMode); structLines=$($modStructLines.Count); modHashesEqual=$($mod.FinalStateHash -eq $mod2.FinalStateHash); controlVsModReplayHashDiffs=$($ctlVsModDiff.Count)/$ctlVsModCommon)"
} catch {
    $exitCode = 1
    $finalSummary['ok'] = $false
    $finalSummary['error'] = $_.Exception.Message
    Write-Output "RESULT: FAIL $($_.Exception.Message)"
} finally {
    foreach ($name in $envNames) {
        $prior = $savedEnv[$name]
        if ($null -eq $prior) { [Environment]::SetEnvironmentVariable($name, $null, 'Process') }
        else { [Environment]::SetEnvironmentVariable($name, $prior, 'Process') }
    }
    if (Test-Path -LiteralPath $WorkDir) {
        try { Write-TextFile (Join-Path $WorkDir 'summary.json') ($finalSummary | ConvertTo-Json -Depth 10) } catch { }
    }
}
exit $exitCode

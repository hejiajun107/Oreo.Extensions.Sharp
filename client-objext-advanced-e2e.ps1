#requires -Version 5.1
<#
.SYNOPSIS
  Round 64 real-client ObjectExt E2E: muted -SPAWN skirmish in target\debug\vera20k.exe
  with the NativeAOT Pack.ObjectExtAdvanced (exceptions contained, Techno/Anim/Bullet
  automatic relays), replay hash comparison and replay verification.

.DESCRIPTION
  Defaults to the Round 47 NativeAOT pack. The script only writes below WorkDir
  (plus nothing else); it never modifies the retail installation or the checkout.
  It launches only the process it started and stops that PID on timeout.

The real GUI path is the documented external launch: the client is started with
"-SPAWN -NOAUDIO" (muted headless run; plus the documented VERA20K_SPAWN_HIDDEN_WINDOW=1 test switch),
  reads ./spawn.ini and the map beside it, plays an offline single-player match
  against one AI, and the documented VERA20K_SPAWN_LEAVE_AT_FRAME switch makes it
  leave and shut down by itself. No desktop/UI automation is used.

Round 64 additions (opt-in script, existing client-ext-e2e.ps1 untouched):
  * RUNS ONLY Pack.ObjectExtAdvanced when its published DLL exists (zero components,
    five [OreoObjectExtension] classes: AdvancedStateExt/AlphaThrowingExt/ZetaSurvivorExt
    for Techno, AnimPulseExt for Anim, BulletTrailExt for Bullet).
  * sets OREO_OBJEXT_ADV_TRACE=1 for the two real game runs only (control has no pack);
    the sample's static TraceEnabled defaults to that env var, so relay/containment logs
    are emitted through ctx.Log ("INFO oreo_ext: ..." in logs\ra2.log).
  * asserts: manifest sha verified + pack loaded line; at least one contained
    AlphaThrowingExt OnTechnoUpdate failure and later `ALPHA ok` recovery; ZetaSurvivorExt
    still runs (`SURVIVOR`); AdvancedStateExt logs (`ADV put`/`ADV update`); at least one
    `ANIM update` and `BULLET update` relay line (unless -RequireAnimBullet $false);
    final state hash differs from the no-extension control; replay-verify matches only
    with the same extension. Audio fail-closed markers abort the run exactly as in
    client-ext-e2e.ps1. -Ticks 600 default gives the skirmish time to fire projectiles
    and spawn/retire Anim objects; raise it (e.g. 900/1200) if this map does not.

.EXAMPLE
  powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\client-objext-advanced-e2e.ps1
  powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\client-objext-advanced-e2e.ps1 -WorkDir I:\vera\artifacts\objext-r64\client-advanced-e2e -Ticks 600
#>
[CmdletBinding()]
param(
    [string]$WorkDir = '',
    [string]$Map = '',
    [int]$Ticks = 600,
    [ValidateSet('ObjectExtAdvanced')]
    [string]$Pack = 'ObjectExtAdvanced',
    [string]$Ra2Dir = 'I:\Oreo-CnCNet-V2-Fix2-Full-Win64\Oreo\Game\Data',
    [string]$ExePath = '',
    [int]$TimeoutSeconds = 240,
    [bool]$RequireAnimBullet = $true,
    # Round 65 (bullet-e2e-r65), opt-in spawn.ini passthrough for authored test maps:
    # -NoBases writes "Bases=no"; -UnitCount N (N >= 0) writes "UnitCount=N".
    # Both are omitted by default, so the default spawn.ini is unchanged.
    [switch]$NoBases,
    [int]$UnitCount = -1
)

$ErrorActionPreference = 'Stop'
$RepoRoot = $PSScriptRoot
if ([string]::IsNullOrEmpty($RepoRoot)) { $RepoRoot = Split-Path -Parent $MyInvocation.MyCommand.Path }
if ([string]::IsNullOrEmpty($ExePath)) { $ExePath = Join-Path $RepoRoot 'Oreo\target\debug\vera20k.exe' }
if ([string]::IsNullOrEmpty($WorkDir)) { $WorkDir = Join-Path $RepoRoot 'artifacts\objext-r64\client-advanced-e2e' }
if (-not [IO.Path]::IsPathRooted($WorkDir)) { $WorkDir = Join-Path (Get-Location).Path $WorkDir }
$WorkDir = [IO.Path]::GetFullPath($WorkDir)
if ($Ticks -lt 1) { throw '-Ticks must be positive' }
if ($TimeoutSeconds -lt 10) { throw '-TimeoutSeconds must be at least 10' }

$utf8 = New-Object System.Text.UTF8Encoding($false)
$envNames = @('VERA20K_SPAWN_HIDDEN_WINDOW', 'VERA20K_SPAWN_LEAVE_AT_FRAME', 'OREO_NATIVE_EXTENSIONS',
    'OREO_NATIVE_EXTENSIONS_MANIFEST', 'OREO_NATIVE_EXTENSIONS_MODS_DIR', 'OREO_EXT_BACKEND', 'OREO_OBJEXT_ADV_TRACE')
$savedEnv = @{}
foreach ($name in $envNames) { $savedEnv[$name] = [Environment]::GetEnvironmentVariable($name, 'Process') }

$PackTable = @{
    ObjectExtAdvanced = @{
        PublishRel = 'extensions\samples\Pack.ObjectExtAdvanced\bin\Release\net10.0\win-x64\publish'
        Dll = 'OreoPack.ObjectExtAdvanced.dll'
        ModName = 'ObjectExtAdvanced'
        Components = @()
        LoadedLine = 'loaded oreo-pack:OreoPack.ObjectExtAdvanced 0.1.0 (abi 1.0, backend 1, components )'
    }
}
$spec = $PackTable[$Pack]
$packSource = Join-Path $RepoRoot (Join-Path $spec.PublishRel $spec.Dll)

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
    # Round 64: verbose OREO_OBJEXT_ADV_TRACE output rotates ra2.log; read
    # rotated gzip archives with .NET GZipStream (Windows PowerShell 5.1 safe).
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
    Write-Output "== real client extension E2E: pack=$Pack ticks=$Ticks =="
    Write-Output "client: $ExePath"
    Write-Output "client bytes=$($exeInfo.Length) mtime=$($exeInfo.LastWriteTime.ToString('o')) sha256=$exeSha"
    Write-Output "pack source: $packSource"

    New-Item -ItemType Directory -Force -Path $WorkDir | Out-Null
    $controlDir = Join-Path $WorkDir 'control'
    $modDir = Join-Path $WorkDir 'mod'
    $mapGenDir = Join-Path $WorkDir 'mapgen'
    $cliDir = Join-Path $WorkDir 'cli'
    $runDir = Join-Path $WorkDir 'runs'
    foreach ($owned in @($controlDir, $modDir, $mapGenDir, $cliDir, $runDir)) {
        if (Test-Path -LiteralPath $owned) { Remove-Item -LiteralPath $owned -Recurse -Force }
    }
    foreach ($owned in @($mapGenDir, $cliDir, $runDir)) { New-Item -ItemType Directory -Force -Path $owned | Out-Null }

    $spawnExtra = ''
    if ($NoBases) { $spawnExtra += "Bases=no`r`n" }
    if ($UnitCount -ge 0) { $spawnExtra += "UnitCount=$UnitCount`r`n" }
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
$($spawnExtra)[HouseHandicaps]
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

    # Auto-discovery layout: <workdir>/Mods/<Mod>/extensions/{manifest.json,OreoPack.*.dll}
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

    # Real GUI client, auto-discovery only: no OREO_NATIVE_EXTENSIONS* variables.
    [Environment]::SetEnvironmentVariable('VERA20K_SPAWN_HIDDEN_WINDOW', '1', 'Process')
    [Environment]::SetEnvironmentVariable('VERA20K_SPAWN_LEAVE_AT_FRAME', [string]$Ticks, 'Process')
    foreach ($name in @('OREO_NATIVE_EXTENSIONS', 'OREO_NATIVE_EXTENSIONS_MANIFEST', 'OREO_NATIVE_EXTENSIONS_MODS_DIR', 'OREO_EXT_BACKEND')) {
        [Environment]::SetEnvironmentVariable($name, $null, 'Process')
    }
    # Round 64: opt-in trace for the real game runs only (sample statics default false).
    [Environment]::SetEnvironmentVariable('OREO_OBJEXT_ADV_TRACE', '1', 'Process')
    Write-Output "--- real GUI client: -SPAWN (offline skirmish, hidden automated window, auto-leave at frame $Ticks) ---"
    $controlRun = Invoke-ClientGame $controlDir 'control'
    $control = Read-GameEvidence $controlDir 'control' $controlRun
    Write-Output "control: result=$($control.Result.result) frames=$($control.Result.frames) replay=$($control.ReplayName) final_state_hash=$($control.FinalStateHash)"
    Assert-Contains $control.Log 'GPU initialized:' 'control client log'
    Assert-Contains $control.Log 'CnCNet offline skirmish:' 'control client log'
    Assert-Contains $control.Log 'VERA20k shut down cleanly' 'control client log'
    if ($control.Log -match 'oreo_ext|loaded oreo-pack|native extension manifest') { throw 'control log unexpectedly mentions extension loading' }

    $modRun = Invoke-ClientGame $modDir 'mod'
    $mod = Read-GameEvidence $modDir 'mod' $modRun
    Write-Output "mod: result=$($mod.Result.result) frames=$($mod.Result.frames) replay=$($mod.ReplayName) final_state_hash=$($mod.FinalStateHash)"
    Assert-Contains $mod.Log 'GPU initialized:' 'extension client log'
    Assert-Contains $mod.Log 'CnCNet offline skirmish:' 'extension client log'
    Assert-Contains $mod.Log 'VERA20k shut down cleanly' 'extension client log'
    Assert-Contains $mod.Log ('manifest sha256 verified for Mods\' + $spec.ModName + '\extensions\' + $spec.Dll + ': ' + $packSha) 'extension client log'
    Assert-Contains $mod.Log $spec.LoadedLine 'extension client log'
    if ($mod.Log -match 'ERROR\s+oreo_ext') { throw 'oreo_ext reported an error in the extension run' }
    if ($mod.Result.result -ne 'quit' -or [int]$mod.Result.frames -ne $Ticks) { throw "extension run did not complete the bounded match: result=$($mod.Result.result) frames=$($mod.Result.frames)" }
    if ($control.Result.result -ne 'quit' -or [int]$control.Result.frames -ne $Ticks) { throw "control run did not complete the bounded match: result=$($control.Result.result) frames=$($control.Result.frames)" }
    if ($mod.LastTick -ne $Ticks -or $control.LastTick -ne $Ticks) { throw "replay last tick differs from $Ticks (control=$($control.LastTick), mod=$($mod.LastTick))" }
    if ($mod.FinalStateHash -eq $control.FinalStateHash) { throw "extension loaded but did not change the real simulation's final state hash ($($mod.FinalStateHash))" }
    Write-Output "PASS load+simulation effect: auto-discovered manifest verified, runtime loaded on a simulation hook, final state hash changed"

    # ---- Round 64: ObjectExtAdvanced relay / exception-isolation evidence in the real client log ----
    function Get-LogLines([string]$Text, [string]$Needle) {
        $found = New-Object System.Collections.Generic.List[string]
        foreach ($line in ($Text -split "`r?`n")) { if ($line.Contains($Needle)) { $found.Add($line) } }
        return $found
    }
    function Get-HandleCount($Lines, [string]$Pattern) {
        $seen = @{}
        foreach ($line in $Lines) { $m = [regex]::Match($line, $Pattern); if ($m.Success) { $seen[$m.Groups[1].Value] = $true } }
        return $seen.Count
    }
    $alphaFailureLines = @(Get-LogLines $mod.Log "[OreoObjectExtension] callback failed and was contained: type='ObjectExtAdvanced.AlphaThrowingExt'")
    $alphaRecoveredLines = @(Get-LogLines $mod.Log 'ALPHA ok handle=')
    $survivorLines = @(Get-LogLines $mod.Log 'SURVIVOR handle=')
    $advPutLines = @(Get-LogLines $mod.Log 'ADV put handle=')
    $advUpdateLines = @(Get-LogLines $mod.Log 'ADV update handle=')
    $animUpdateLines = @(Get-LogLines $mod.Log 'ANIM update handle=')
    $animLateLines = @(Get-LogLines $mod.Log 'ANIM late handle=')
    $animRemoveLines = @(Get-LogLines $mod.Log 'ANIM remove handle=')
    $bulletUpdateLines = @(Get-LogLines $mod.Log 'BULLET update handle=')
    $bulletLateLines = @(Get-LogLines $mod.Log 'BULLET late handle=')
    $bulletDetonateLines = @(Get-LogLines $mod.Log 'BULLET detonate handle=')
    $bulletRemoveLines = @(Get-LogLines $mod.Log 'BULLET remove handle=')
    $animHandles = Get-HandleCount $animUpdateLines 'ANIM update handle=(\d+)'
    $bulletHandles = Get-HandleCount $bulletUpdateLines 'BULLET update handle=(\d+)'
    $survivorHandles = Get-HandleCount $survivorLines 'SURVIVOR handle=(\d+)'
    $advancedEvidence = [ordered]@{
        traceEnv = 'OREO_OBJEXT_ADV_TRACE=1'
        requireAnim = $true
        requireBullet = $RequireAnimBullet
        alphaContainedFailures = $alphaFailureLines.Count
        alphaRecoveredLogs = $alphaRecoveredLines.Count
        survivorLogs = $survivorLines.Count
        survivorHandles = $survivorHandles
        advPutLogs = $advPutLines.Count
        advUpdateLogs = $advUpdateLines.Count
        animUpdateLogs = $animUpdateLines.Count
        animLateLogs = $animLateLines.Count
        animRemoveLogs = $animRemoveLines.Count
        animHandles = $animHandles
        bulletUpdateLogs = $bulletUpdateLines.Count
        bulletLateLogs = $bulletLateLines.Count
        bulletDetonateLogs = $bulletDetonateLines.Count
        bulletRemoveLogs = $bulletRemoveLines.Count
        bulletHandles = $bulletHandles
        bulletRelayRealClientObserved = ($bulletUpdateLines.Count -gt 0)
    }
    Write-Output ("advanced evidence: " + (($advancedEvidence.Keys | ForEach-Object { "$_=$($advancedEvidence[$_])" }) -join ' '))
    if ($advancedEvidence.alphaContainedFailures -lt 1) { throw 'no contained AlphaThrowingExt OnTechnoUpdate failure was logged; exception-isolation evidence missing' }
    $badFailure = @($alphaFailureLines | Where-Object { $_ -notmatch 'category=Techno' -or $_ -notmatch 'hook=OnTechnoUpdate' -or $_ -notmatch 'error=System\.InvalidOperationException' -or $_ -notmatch 'AlphaThrowingExt injected update failure handle=' })
    if ($badFailure.Count -gt 0) { throw "contained failure log line missing expected category/hook/error fields: $($badFailure[0])" }
    if ($advancedEvidence.alphaRecoveredLogs -lt 1) { throw 'AlphaThrowingExt never logged recovery (`ALPHA ok`) after its contained first-update failure' }
    if ($advancedEvidence.survivorLogs -lt 1) { throw 'ZetaSurvivorExt (registered after the throwing extension) produced no SURVIVOR logs; per-instance isolation not observed' }
    if ($advancedEvidence.advPutLogs -lt 1 -or $advancedEvidence.advUpdateLogs -lt 1) { throw 'AdvancedStateExt produced no ADV put/update relay logs' }
    if ($advancedEvidence.animUpdateLogs -lt 1) { throw "no ANIM update relay log in $Ticks ticks; raise -Ticks / choose a map with live Anim objects" }
    if ($RequireAnimBullet -and $advancedEvidence.bulletUpdateLogs -lt 1) {
        throw "no BULLET update relay log in $Ticks ticks (no projectile was fired/detonated in this bounded match); raise -Ticks / choose a map that fires projectiles, or pass -RequireAnimBullet `$false to record real-client Bullet as NOT OBSERVED (partial run)"
    }
    if ($advancedEvidence.bulletUpdateLogs -gt 0) {
        Write-Output "PASS advanced evidence: contained AlphaThrowingExt failures + recovery, survivor extension ran, Anim and Bullet auto-relays logged (animHandles=$animHandles bulletHandles=$bulletHandles)"
    } else {
        Write-Output "PASS advanced evidence (PARTIAL): contained AlphaThrowingExt failures + recovery, survivor extension ran, Anim auto-relay logged (animHandles=$animHandles); real-client Bullet relay NOT OBSERVED (bulletUpdateLogs=0) -- recorded boundary, not a Bullet claim"
    }

    # CLI replay verification below is not a GUI run; do not emit sample trace there.
    [Environment]::SetEnvironmentVariable('OREO_OBJEXT_ADV_TRACE', $null, 'Process')
    Write-Output "--- real client CLI: --replay-verify cross-checks ---"
    $verifyResults = [ordered]@{}
    function Invoke-VerifyCase([string]$Label, [string]$ReplayPath, [string]$ExtensionEnv, [int]$ExpectExit, [string]$ExpectHash) {
        [Environment]::SetEnvironmentVariable('OREO_NATIVE_EXTENSIONS', $ExtensionEnv, 'Process')
        foreach ($name in @('OREO_NATIVE_EXTENSIONS_MANIFEST', 'OREO_NATIVE_EXTENSIONS_MODS_DIR', 'OREO_EXT_BACKEND')) {
            [Environment]::SetEnvironmentVariable($name, $null, 'Process')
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
        $verifyResults[$Label] = [ordered]@{ exit = $res.ExitCode; final_state_hash = $hash; stderr = $res.Stderr; stdout = $res.Stdout }
        return $res
    }
    # Control replay: passes stock, differs when the extension is enabled in the verifier.
    [void](Invoke-VerifyCase 'control-noext' $control.ReplayPath $null 0 $control.FinalStateHash)
    [void](Invoke-VerifyCase 'control-with-ext' $control.ReplayPath $installedDll 1 '')
    # Extension-recorded replay: passes only with the same extension enabled, reproducing its final hash.
    [void](Invoke-VerifyCase 'mod-with-ext' $mod.ReplayPath $installedDll 0 $mod.FinalStateHash)
    [void](Invoke-VerifyCase 'mod-noext' $mod.ReplayPath $null 1 '')
    Write-Output "PASS replay verification: stock replay passes stock / rejects extension; extension replay passes with extension / rejects stock; reproduced hash=$($mod.FinalStateHash)"

    $finalSummary['ok'] = $true
    $finalSummary['exePath'] = $ExePath
    $finalSummary['exeSha256'] = $exeSha
    $finalSummary['pack'] = $Pack
    $finalSummary['packDllSha256'] = $packSha
    $finalSummary['ticks'] = $Ticks
    $finalSummary['control'] = [ordered]@{
        exitCode = $control.ExitCode; seconds = $control.Seconds; result = $control.Result.result; frames = $control.Result.frames
        replay = $control.ReplayName; replaySha256 = $control.ReplaySha256; finalStateHash = $control.FinalStateHash
        extensionLogLines = 0
    }
    $finalSummary['mod'] = [ordered]@{
        exitCode = $mod.ExitCode; seconds = $mod.Seconds; result = $mod.Result.result; frames = $mod.Result.frames
        replay = $mod.ReplayName; replaySha256 = $mod.ReplaySha256; finalStateHash = $mod.FinalStateHash
        loadedLine = $spec.LoadedLine
        rotatedLogs = $mod.RotatedLogs; aggregatedLogPath = $mod.AggregatedLogPath; aggregatedLogChars = $mod.AggregatedLogChars
    }
    $finalSummary['control']['rotatedLogs'] = $control.RotatedLogs
    $finalSummary['control']['aggregatedLogChars'] = $control.AggregatedLogChars
    $finalSummary['logAggregation'] = 'live logs\ra2.log + chronological rotated logs\ra2-*.log.gz (GZipStream); full text also written to logs\ra2.aggregated.log'
    if ($advancedEvidence.bulletUpdateLogs -lt 1) {
        $finalSummary['boundary'] = 'Real-client Bullet relay NOT observed in this bounded run (bulletUpdateLogs=0). Engine-level Bullet coverage is R63 real-engine Anim/Bullet tests and R64 39a/39b; no real-client Bullet claim from this run.'
    }
    $finalSummary['replayVerify'] = $verifyResults
    $finalSummary['advanced'] = $advancedEvidence
    $finalSummary['workDir'] = $WorkDir
    Write-Output "RESULT: PASS real client ObjectExtAdvanced E2E (pack=$Pack, ticks=$Ticks; bulletsObserved=$($advancedEvidence.bulletRelayRealClientObserved); fullLogChars=$($mod.AggregatedLogChars))"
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

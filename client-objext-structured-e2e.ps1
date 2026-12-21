#requires -Version 5.1
<#
.SYNOPSIS
  Round 76 real-client ObjectExtStructured E2E: hidden muted -SPAWN skirmish in
  vera20k.exe with the canonical NativeAOT Pack.ObjectExtStructured (custom struct
  flattening + sorted dictionaries [SaveField] sample), replay verification and
  deterministic repeated mod-run comparison.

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

  What is asserted: canonical source DLL hash equals -ExpectedPackSha256 (default
  the Round 71/76 canonical publish 944bed2c...4c06); manifest sha256 verified log
  line; loaded oreo-pack line (backend 1, zero components); native extensions
  preflight line 1 planned / 1 loaded / capabilities (active); no ERROR oreo_ext or
  contained-callback-failure lines; clean shutdown; audio markers absent; control
  vs mod final state hash differs; mod run 1 and run 2 final state hashes and all
  sampled replay per-tick state hashes are identical (deterministic mod evolution);
  all common sampled control-vs-mod replay state hashes differ; replay-verify:
  control replay passes stock only, mod1/mod2 replays pass with the pack only and
  reproduce the recorded final hash.

  Honest scope: StructuredStateExt.TraceEnabled is false by default and the
  canonical pack has no trace environment switch; this script does NOT rebuild or
  modify the pack. Therefore it proves real-client load + deterministic state
  evolution + replay, not a per-field structured-value log trace (per-field
  coverage is the R64 352-check generated-runtime/direct-host harness). No Bullet
  or Anim evidence is claimed from this pack; it is a single Techno extension.

.EXAMPLE
  powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\client-objext-structured-e2e.ps1
  powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\client-objext-structured-e2e.ps1 -WorkDir I:\vera\artifacts\round76\structured-e2e\work-debug -Ticks 180
  powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\client-objext-structured-e2e.ps1 -ExePath I:\vera\Oreo\target\release\vera20k.exe -WorkDir I:\vera\artifacts\round76\structured-e2e\work-release -Ticks 180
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
    [string]$ExpectedPackSha256 = '944bed2c76777f4c9e960d666ec9ea6cd62ad06a1118a50a39b6ff3e56cc4c06'
)

$ErrorActionPreference = 'Stop'
$RepoRoot = $PSScriptRoot
if ([string]::IsNullOrEmpty($RepoRoot)) { $RepoRoot = Split-Path -Parent $MyInvocation.MyCommand.Path }
if ([string]::IsNullOrEmpty($ExePath)) { $ExePath = Join-Path $RepoRoot 'Oreo\target\debug\vera20k.exe' }
if ([string]::IsNullOrEmpty($WorkDir)) { $WorkDir = Join-Path $RepoRoot 'artifacts\round76\structured-e2e\work' }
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
    ObjectExtStructured = @{
        PublishRel = 'extensions\samples\Pack.ObjectExtStructured\bin\Release\net10.0\win-x64\publish'
        Dll = 'OreoPack.ObjectExtStructured.dll'
        ModName = 'ObjectExtStructured'
        Components = @()
        LoadedLine = 'loaded oreo-pack:OreoPack.ObjectExtStructured 0.1.0 (abi 1.0, backend 1, components )'
    }
}
$spec = $PackTable[$Pack]
$packSource = Join-Path $RepoRoot (Join-Path $spec.PublishRel $spec.Dll)
$expectedPackSha = $ExpectedPackSha256.Trim().ToLowerInvariant()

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
    if ($packSha -ne $expectedPackSha) { throw "installed pack sha256 $packSha differs from expected canonical $expectedPackSha" }
    # Second independent mod run uses its own directory/copy of the same staged pack + manifest.
    $mod2ExtDir = Join-Path $mod2Dir ('Mods\' + $spec.ModName + '\extensions')
    New-Item -ItemType Directory -Force -Path $mod2ExtDir | Out-Null
    Copy-Item -LiteralPath $installedDll -Destination (Join-Path $mod2ExtDir $spec.Dll) -Force
    Copy-Item -LiteralPath $manifestPath -Destination (Join-Path $mod2ExtDir 'manifest.json') -Force

    # Real GUI client, auto-discovery only: no OREO_NATIVE_EXTENSIONS* variables.
    [Environment]::SetEnvironmentVariable('VERA20K_SPAWN_HIDDEN_WINDOW', '1', 'Process')
    [Environment]::SetEnvironmentVariable('VERA20K_SPAWN_LEAVE_AT_FRAME', [string]$Ticks, 'Process')
    foreach ($name in @('OREO_NATIVE_EXTENSIONS', 'OREO_NATIVE_EXTENSIONS_MANIFEST', 'OREO_NATIVE_EXTENSIONS_MODS_DIR', 'OREO_EXT_BACKEND', 'OREO_OBJEXT_ADV_TRACE')) {
        [Environment]::SetEnvironmentVariable($name, $null, 'Process')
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

    # ---- mod pack load / manifest / preflight evidence (aggregated full log) ----
    $manifestNeedle = 'manifest sha256 verified for Mods\' + $spec.ModName + '\extensions\' + $spec.Dll + ': ' + $packSha
    $preflightPattern = 'native extensions preflight: 1 runtime\(s\) planned, 1 loaded, capabilities 0x[0-9a-f]+ \(active\)'
    $preflightLines = @()
    foreach ($run in @($mod, $mod2)) {
        Assert-Contains $run.Log $manifestNeedle ($run.Label + ' client log')
        Assert-Contains $run.Log $spec.LoadedLine ($run.Label + ' client log')
        if ($run.Log -notmatch $preflightPattern) { throw "[$($run.Label)] missing active native runtime preflight line (expected 1 planned, 1 loaded, capabilities ... (active))" }
        Assert-Contains $run.Log 'native extensions shutdown: 1 runtime(s) unloaded' ($run.Label + ' client log')
        $pfm = [regex]::Match($run.Log, $preflightPattern)
        $preflightLines += $pfm.Value
    }
    Write-Output "mod preflight (both runs): $($preflightLines[0])"

    # ---- state hash / deterministic evolution ----
    if ($control.FinalStateHash -eq $mod.FinalStateHash) { throw "extension loaded but did not change the real simulation's final state hash ($($mod.FinalStateHash))" }
    if ($mod.FinalStateHash -ne $mod2.FinalStateHash) { throw "mod run1 final hash $($mod.FinalStateHash) != mod run2 final hash $($mod2.FinalStateHash); deterministic mod evolution not observed" }
    Write-Output "PASS load+simulation effect: auto-discovered manifest verified, runtime active, final state hash changed (control=$($control.FinalStateHash) mod=$($mod.FinalStateHash) mod2=$($mod2.FinalStateHash))"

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

    # ---- real client CLI: --replay-verify cross-checks ----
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
    [void](Invoke-VerifyCase 'control-noext' $control.ReplayPath $null 0 $control.FinalStateHash)
    [void](Invoke-VerifyCase 'control-with-ext' $control.ReplayPath $installedDll 1 '')
    [void](Invoke-VerifyCase 'mod-with-ext' $mod.ReplayPath $installedDll 0 $mod.FinalStateHash)
    [void](Invoke-VerifyCase 'mod-noext' $mod.ReplayPath $null 1 '')
    [void](Invoke-VerifyCase 'mod2-with-ext' $mod2.ReplayPath $installedDll 0 $mod2.FinalStateHash)
    [void](Invoke-VerifyCase 'mod2-noext' $mod2.ReplayPath $null 1 '')
    Write-Output "PASS replay verification: stock replay passes stock / rejects extension; both mod replays pass with extension / reject stock; reproduced hashes=$($mod.FinalStateHash) and $($mod2.FinalStateHash)"

    $structuredEvidence = [ordered]@{
        packSource = $packSource
        packSourceSha256 = $sourcePackSha
        expectedCanonicalPackSha256 = $expectedPackSha
        installedPackSha256 = $packSha
        loadedLine = $spec.LoadedLine
        preflightLine = $preflightLines[0]
        manifestVerifiedLine = $manifestNeedle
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
        realClientStructuredFieldTraceObserved = $false
        boundary = 'StructuredStateExt.TraceEnabled is false by default and the canonical pack has no trace env switch; pack not rebuilt/modified. Evidence proves real-client auto-discovery/load, deterministic state evolution (mod1==mod2 sampled state hashes; control!=mod) and replay, not per-field structured-value logs. Per-field coverage: R64 352-check generated-runtime/direct-host harness. This pack is a single Techno [OreoObjectExtension]; no Anim/Bullet claim.'
    }

    $finalSummary['ok'] = $true
    $finalSummary['exePath'] = $ExePath
    $finalSummary['exeBytes'] = $exeInfo.Length
    $finalSummary['exeMtime'] = $exeInfo.LastWriteTime.ToString('o')
    $finalSummary['exeSha256'] = $exeSha
    $finalSummary['pack'] = $Pack
    $finalSummary['packDllSha256'] = $packSha
    $finalSummary['ticks'] = $Ticks
    $finalSummary['control'] = [ordered]@{
        exitCode = $control.ExitCode; seconds = $control.Seconds; result = $control.Result.result; frames = $control.Result.frames
        replay = $control.ReplayName; replaySha256 = $control.ReplaySha256; finalStateHash = $control.FinalStateHash
        extensionLogLines = 0; rotatedLogs = $control.RotatedLogs; aggregatedLogChars = $control.AggregatedLogChars
    }
    $finalSummary['mod'] = [ordered]@{
        exitCode = $mod.ExitCode; seconds = $mod.Seconds; result = $mod.Result.result; frames = $mod.Result.frames
        replay = $mod.ReplayName; replaySha256 = $mod.ReplaySha256; finalStateHash = $mod.FinalStateHash
        loadedLine = $spec.LoadedLine; rotatedLogs = $mod.RotatedLogs; aggregatedLogPath = $mod.AggregatedLogPath; aggregatedLogChars = $mod.AggregatedLogChars
    }
    $finalSummary['mod2'] = [ordered]@{
        exitCode = $mod2.ExitCode; seconds = $mod2.Seconds; result = $mod2.Result.result; frames = $mod2.Result.frames
        replay = $mod2.ReplayName; replaySha256 = $mod2.ReplaySha256; finalStateHash = $mod2.FinalStateHash
        loadedLine = $spec.LoadedLine; rotatedLogs = $mod2.RotatedLogs; aggregatedLogPath = $mod2.AggregatedLogPath; aggregatedLogChars = $mod2.AggregatedLogChars
    }
    $finalSummary['logAggregation'] = 'live logs\ra2.log + chronological rotated logs\ra2-*.log.gz (GZipStream); full text also written to logs\ra2.aggregated.log; audio fail-closed markers checked on full aggregate'
    $finalSummary['replayVerify'] = $verifyResults
    $finalSummary['structured'] = $structuredEvidence
    $finalSummary['workDir'] = $WorkDir
    Write-Output "RESULT: PASS real client ObjectExtStructured E2E (pack=$Pack, ticks=$Ticks; canonicalPack=$packSha; modHashesEqual=$($mod.FinalStateHash -eq $mod2.FinalStateHash); controlVsModReplayHashDiffs=$($ctlVsModDiff.Count)/$ctlVsModCommon)"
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

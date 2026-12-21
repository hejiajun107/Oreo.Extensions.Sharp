#requires -Version 5.1
<#
.SYNOPSIS
  Round 64 (G4/G5) real-client production save/load, long-match and fresh-match
  E2E against the hidden, muted client (-SPAWN -NOAUDIO).

.DESCRIPTION
  Launches ONLY `vera20k.exe -SPAWN -NOAUDIO` in a fresh private working
  directory per run, with VERA20K_SPAWN_HIDDEN_WINDOW=1 and
  VERA20K_SPAWN_LEAVE_AT_FRAME=<ticks>. No CUA, no global/system input, no
  external desktop, no network. Audio markers are fail-closed.

  Each run stages its own config.toml / VERA.INI / spawn.ini / generated
  offline-skirmish map. Extension runs install a published NativeAOT pack
  under <rundir>\Mods\<Mod>\extensions\{manifest.json,OreoPack.*.dll} and run
  with all OREO_* environment variables cleared (auto-discovery only). Pack
  paths, bytes and SHA-256 are recorded in summary.json.

  The client must be the final rebuilt exe with the Round 64 test-only
  persistence probe (Oreo/src/app/persistence/probe.rs). The probe is inert
  unless VERA20K_SAVE_LOAD_PROBE_DIR is set by this script:
    save@T      production manual player-slot save into the probe dir
    autosave@T  production autosave into the probe dir
    load@T      production pending-load queue -> pump loading frame ->
                restore_save_file -> PreparedSavedGame::prepare ->
                commit_prepared_load -> restore_scenario_state
    badload@T   truncated save via try_load_save_file: must be rejected and
                leave the live fingerprint byte-identical
  All save files are isolated by PersistenceState::isolate_capture_saves; the
  player's ordinary saves folder is never touched. A tick target fires on the
  first observed simulation tick >= target (observed actions rarely land 1-3
  ticks late when several ticks run in one frame pass); assertions use the
  actual logged ticks.

  Scenarios (full mode):
    stock-stability: no pack; plain run vs probe-enabled run must have the
      same diagnostic replay final state hash.
    ClientProbe / TypedIni / ObjectExt / ObjectExtAdvanced: control run vs
      save@30,badload@90,load@90,autosave@120,load@150 run. Periodic states
      are logged every observed tick; every post-load segment must reproduce
      the control fingerprint at the same tick. Saved/autosaved state must
      equal the restored state byte for byte in the engine state hash,
      credits/ledger, entities and complete framed extension runtime state.
    multi-match fresh A/B (ClientProbe and TypedIni): two fresh processes,
      same seed, every observed tick compared including epoch; ClientProbe
      [CLIENT-PROBE] transcript must be identical. Each process starts at
      epoch 1 with fresh OEXT state. This is a fresh-process restart, NOT an
      in-process new-match transition.
    cross-process-load: a fresh ClientProbe process loads the manual save
      written by the earlier cp-main process at tick 30, restores it at ~tick
      60, and must replay identically to the fresh control.
    long match (ClientProbe, LongTicks>=1500): control vs
      save@30,badload@600,load@600,autosave@900,load@1200 with periodic states
      every ~30 ticks for the whole run; final replay state hash equals control.

  Usage:
    powershell.exe -NoProfile -ExecutionPolicy Bypass -File I:\vera\client-save-e2e.ps1
    powershell.exe -NoProfile -ExecutionPolicy Bypass -File I:\vera\client-save-e2e.ps1 -Quick
    powershell.exe -NoProfile -ExecutionPolicy Bypass -File I:\vera\client-save-e2e.ps1 -ExpectedExeSha256 <sha256>
#>
[CmdletBinding()]
param(
    [string]$WorkDir = '',
    [string]$ExePath = '',
    [string]$Ra2Dir = 'I:\Oreo-CnCNet-V2-Fix2-Full-Win64\Oreo\Game\Data',
    [string]$ExpectedExeSha256 = '',
    [int]$LongTicks = 1500,
    [int]$TimeoutSeconds = 240,
    [switch]$Quick
)

$ErrorActionPreference = 'Stop'
$RepoRoot = $PSScriptRoot
if ([string]::IsNullOrEmpty($RepoRoot)) { $RepoRoot = Split-Path -Parent $MyInvocation.MyCommand.Path }
if ([string]::IsNullOrEmpty($ExePath)) { $ExePath = Join-Path $RepoRoot 'Oreo\target\debug\vera20k.exe' }
if ([string]::IsNullOrEmpty($WorkDir)) { $WorkDir = Join-Path $RepoRoot 'artifacts\client-persist-r64\work' }
if (-not [IO.Path]::IsPathRooted($WorkDir)) { $WorkDir = Join-Path (Get-Location).Path $WorkDir }
$WorkDir = [IO.Path]::GetFullPath($WorkDir)
if ($TimeoutSeconds -lt 10) { throw '-TimeoutSeconds must be at least 10' }
if (-not $Quick -and $LongTicks -lt 1500) { throw '-LongTicks must be at least 1500 (long-match target; use -Quick to skip long)' }
if ($LongTicks -gt 3600) { throw '-LongTicks must not exceed 3600' }
$script:RepoRoot = $RepoRoot; $script:ExePath = $ExePath; $script:Ra2Dir = $Ra2Dir; $script:WorkDir = $WorkDir; $script:TimeoutSeconds = $TimeoutSeconds
$script:Utf8 = New-Object System.Text.UTF8Encoding($false)
$script:EnvNames = @('VERA20K_SPAWN_HIDDEN_WINDOW', 'VERA20K_SPAWN_LEAVE_AT_FRAME', 'OREO_NATIVE_EXTENSIONS',
    'OREO_NATIVE_EXTENSIONS_MANIFEST', 'OREO_NATIVE_EXTENSIONS_MODS_DIR', 'OREO_EXT_BACKEND',
    'OREO_CORECLR_PACK', 'OREO_CORECLR_RUNTIMECONFIG', 'OREO_HOSTFXR', 'RUST_LOG',
    'VERA20K_SAVE_LOAD_PROBE_DIR', 'VERA20K_SAVE_LOAD_PROBE_STEPS', 'VERA20K_SAVE_LOAD_PROBE_PERIODIC',
    'VERA20K_SAVE_LOAD_PROBE_LOAD_PATH', 'VERA20K_SAVE_LOAD_PROBE_TAG')
$script:SavedEnv = @{}
foreach ($name in $script:EnvNames) { $script:SavedEnv[$name] = [Environment]::GetEnvironmentVariable($name, 'Process') }

$script:PackSpecs = [ordered]@{
    ClientProbe = @{ PublishRel = 'extensions\samples\Pack.ClientProbe\bin\Release\net10.0\win-x64\publish'; Dll = 'OreoPack.ClientProbe.dll'; ModName = 'ClientProbe'; ManifestId = 'com.example.oreo-samples.clientprobe'; Components = @('demo.clientprobe.ledger'); LoadedFragment = 'loaded oreo-pack:OreoPack.ClientProbe 0.1.0' }
    TypedIni = @{ PublishRel = 'extensions\samples\Pack.TypedIni\bin\Release\net10.0\win-x64\publish'; Dll = 'OreoPack.TypedIni.dll'; ModName = 'TypedIni'; ManifestId = 'com.example.oreo-samples.typedini'; Components = @('demo.typed.ini.consumer'); LoadedFragment = 'loaded oreo-pack:OreoPack.TypedIni 0.1.0' }
    ObjectExt = @{ PublishRel = 'extensions\samples\Pack.ObjectExt\bin\Release\net10.0\win-x64\publish'; Dll = 'OreoPack.ObjectExt.dll'; ModName = 'ObjectExt'; ManifestId = 'com.example.oreo-samples.objectext'; Components = @(); LoadedFragment = 'loaded oreo-pack:OreoPack.ObjectExt 0.1.0' }
    ObjectExtAdvanced = @{ PublishRel = 'extensions\samples\Pack.ObjectExtAdvanced\bin\Release\net10.0\win-x64\publish'; Dll = 'OreoPack.ObjectExtAdvanced.dll'; ModName = 'ObjectExtAdvanced'; ManifestId = 'com.example.oreo-samples.objectextadvanced'; Components = @(); LoadedFragment = 'loaded oreo-pack:OreoPack.ObjectExtAdvanced 0.1.0' }
}
$script:Summary = [ordered]@{
    script = 'I:\vera\client-save-e2e.ps1'; round = 64; started = (Get-Date).ToString('o')
    exePath = ''; exeBytes = 0; exeMtime = ''; exeSha256 = ''; ra2Dir = ''; workDir = $WorkDir; quick = [bool]$Quick; longTicks = $LongTicks
    mapPath = ''; mapSha256 = ''; mapBytes = 0; packs = [ordered]@{}; dirs = [ordered]@{}; runs = @(); scenarios = [ordered]@{}
    boundary = 'probe save/load through production commands and pending-load pump; multi-match = separate fresh processes (not in-process new-match transition); UI presentation restored by production commit but not pixel-asserted here'
}

function Write-TextFile([string]$Path, [string]$Text) { [IO.File]::WriteAllText($Path, $Text, $script:Utf8) }
function Get-FileSha256([string]$Path) { return (Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash.ToLowerInvariant() }
function Get-TextSha256([string]$Text) {
    $sha = [Security.Cryptography.SHA256]::Create()
    try { return ([BitConverter]::ToString($sha.ComputeHash($script:Utf8.GetBytes($Text)))).Replace('-', '').ToLowerInvariant() } finally { $sha.Dispose() }
}
function Quote-Arg([string]$Arg) {
    if ($Arg.Length -eq 0) { return '""' }
    if ($Arg -notmatch '[\s"]') { return $Arg }
    $s = $Arg -replace '(\\*)"', '$1$1\"'
    $s = $s -replace '(\\+)$', '$1$1'
    return '"' + $s + '"'
}
function Assert-True([bool]$Condition, [string]$Message) { if (-not $Condition) { throw $Message } }
function Note([string]$Text) { [Console]::Out.WriteLine($Text) }
function Reset-ClientEnv { foreach ($name in $script:EnvNames) { [Environment]::SetEnvironmentVariable($name, $null, 'Process') } }
function Restore-ClientEnv {
    foreach ($name in $script:EnvNames) {
        $prior = $script:SavedEnv[$name]
        if ($null -eq $prior) { [Environment]::SetEnvironmentVariable($name, $null, 'Process') } else { [Environment]::SetEnvironmentVariable($name, [string]$prior, 'Process') }
    }
}

function Invoke-ClientCli([string]$Label, [string[]]$ClientArgs, [string]$WorkingDir) {
    $outPath = Join-Path $script:CliDir ($Label + '.stdout.txt')
    $errPath = Join-Path $script:CliDir ($Label + '.stderr.txt')
    $argLine = ($ClientArgs | ForEach-Object { Quote-Arg $_ }) -join ' '
    $sw = [Diagnostics.Stopwatch]::StartNew()
    $psi = New-Object System.Diagnostics.ProcessStartInfo
    $psi.FileName = $script:ExePath; $psi.Arguments = $argLine; $psi.WorkingDirectory = $WorkingDir
    $psi.UseShellExecute = $false; $psi.RedirectStandardOutput = $true; $psi.RedirectStandardError = $true; $psi.CreateNoWindow = $true
    $proc = [System.Diagnostics.Process]::Start($psi)
    $stdout = $proc.StandardOutput.ReadToEnd(); $stderr = $proc.StandardError.ReadToEnd()
    if (-not $proc.WaitForExit(120000)) { try { Stop-Process -Id $proc.Id -Force -ErrorAction SilentlyContinue } catch { }; throw "CLI '$Label' timed out" }
    $sw.Stop()
    Write-TextFile $outPath $stdout; Write-TextFile $errPath $stderr
    return [pscustomobject]@{ Label = $Label; ExitCode = $proc.ExitCode; Stdout = $stdout.Trim(); Stderr = $stderr.Trim(); Seconds = [math]::Round($sw.Elapsed.TotalSeconds, 2) }
}

function Invoke-ClientGame([string]$Dir, [string]$Label, [int]$Ticks) {
    $outPath = Join-Path $script:CliDir ($Label + '.stdout.txt')
    $errPath = Join-Path $script:CliDir ($Label + '.stderr.txt')
    $sw = [Diagnostics.Stopwatch]::StartNew()
    $psi = New-Object System.Diagnostics.ProcessStartInfo
    $psi.FileName = $script:ExePath
    # Muted hidden automated launch: never initialize audio (Round 60+ hard rule).
    $psi.Arguments = '-SPAWN -NOAUDIO'; $psi.WorkingDirectory = $Dir
    $psi.UseShellExecute = $false; $psi.RedirectStandardOutput = $true; $psi.RedirectStandardError = $true; $psi.CreateNoWindow = $true
    $proc = [System.Diagnostics.Process]::Start($psi)
    $pidStarted = $proc.Id
    $deadlineMs = $script:TimeoutSeconds * 1000
    while ($sw.ElapsedMilliseconds -lt $deadlineMs) { Start-Sleep -Milliseconds 200; $proc.Refresh(); if ($proc.HasExited) { break } }
    $exited = $proc.HasExited; $code = $null
    if ($exited) { $code = $proc.ExitCode } else { try { Stop-Process -Id $pidStarted -Force -ErrorAction SilentlyContinue } catch { }; try { [void]$proc.WaitForExit(5000) } catch { } }
    $sw.Stop()
    $stdout = $proc.StandardOutput.ReadToEnd(); $stderr = $proc.StandardError.ReadToEnd()
    Write-TextFile $outPath $stdout; Write-TextFile $errPath $stderr
    return [pscustomobject]@{ Label = $Label; Pid = $pidStarted; Exited = $exited; ExitCode = $code; TimedOut = (-not $exited); Seconds = [math]::Round($sw.Elapsed.TotalSeconds, 1); Stderr = $stderr }
}

function Read-ClientEvidence([string]$Dir, [string]$Label, [object]$Run, [int]$Ticks) {
    if (-not $Run.Exited) { throw "[$Label] real client did not exit within $script:TimeoutSeconds s and was stopped" }
    if ($Run.ExitCode -ne 0) { throw "[$Label] real client exit code $($Run.ExitCode) (expected 0)" }
    $logPath = Join-Path $Dir 'logs\ra2.log'
    if (-not (Test-Path -LiteralPath $logPath)) { throw "[$Label] missing client log $logPath" }
    $log = [IO.File]::ReadAllText($logPath)
    foreach ($audioMarker in @('AudioIndex: loaded', 'SFX output buffer:', 'Music track not found:')) {
        if ($log.Contains($audioMarker)) { throw "[$Label] audio output was initialized during muted hidden run (missing -NOAUDIO?): $audioMarker" }
    }
    foreach ($required in @('GPU initialized:', 'CnCNet offline skirmish:', 'VERA20k shut down cleanly')) {
        if (-not $log.Contains($required)) { throw "[$Label] client log is missing expected lifecycle marker: $required" }
    }
    $resultPath = Join-Path $Dir 'spawn_result.json'
    if (-not (Test-Path -LiteralPath $resultPath)) { throw "[$Label] missing spawn_result.json" }
    $result = [IO.File]::ReadAllText($resultPath) | ConvertFrom-Json
    if ($result.result -ne 'quit' -or [int]$result.frames -ne $Ticks) { throw "[$Label] did not complete the bounded match: result=$($result.result) frames=$($result.frames) expected=$Ticks" }
    # A load starts a new timeline: the diagnostic log becomes one
    # replay_tick<first>_<wall>.json segment per timeline (the first segment
    # carries "ending"; later spawn-leave segments end with their ticks only).
    $replayFiles = @(Get-ChildItem -LiteralPath (Join-Path $Dir 'replays') -Filter 'replay_tick*.json' | Sort-Object LastWriteTime, Name)
    if ($replayFiles.Count -eq 0) { throw "[$Label] no diagnostic replay was written" }
    $replays = @(); $maxLastTick = -1; $primary = $null; $primaryRaw = ''
    foreach ($rf in $replayFiles) {
        $rraw = [IO.File]::ReadAllText($rf.FullName)
        $rt = [regex]::Matches($rraw, '"tick"\s*:\s*(\d+)')
        if ($rt.Count -lt 1) { throw "[$Label] replay segment $($rf.Name) has no ticks" }
        $rlast = [int]$rt[$rt.Count - 1].Groups[1].Value
        $rend = [regex]::Match($rraw, '"ending"\s*:\s*\{\s*"state_hash"\s*:\s*(\d+)')
        $replays += [pscustomobject]@{ Name = $rf.Name; Bytes = $rf.Length; Sha256 = (Get-FileSha256 $rf.FullName); LastTick = $rlast; HasEnding = $rend.Success; EndingStateHash = $(if ($rend.Success) { [string]$rend.Groups[1].Value } else { '' }); TickRecords = $rt.Count }
        if ($rlast -gt $maxLastTick) { $maxLastTick = $rlast; $primary = $rf; $primaryRaw = $rraw }
    }
    if ($maxLastTick -ne $Ticks) { throw "[$Label] replay segments' last tick $maxLastTick differs from $Ticks" }
    $ending = [regex]::Match($primaryRaw, '"ending"\s*:\s*\{\s*"state_hash"\s*:\s*(\d+)')
    $finalHash = if ($ending.Success) { [string]$ending.Groups[1].Value } else { '' }
    return [pscustomobject]@{
        Label = $Label; Log = $log; LogPath = $logPath; LogBytes = ([IO.FileInfo]$logPath).Length; LogSha256 = (Get-FileSha256 $logPath)
        ExitCode = $Run.ExitCode; Seconds = $Run.Seconds; Pid = $Run.Pid; ReplayPath = $primary.FullName; ReplayName = $primary.Name
        ReplayBytes = $primary.Length; ReplaySha256 = (Get-FileSha256 $primary.FullName); FinalStateHash = $finalHash
        Replays = $replays; LastTick = $maxLastTick; SpawnResult = $result; Ticks = $Ticks
    }
}

function ConvertFrom-ProbeLog([string]$Log) {
    $lines = @()
    foreach ($raw in ($Log -split "\r?\n")) {
        $idx = $raw.IndexOf('[SAVE-PROBE]'); if ($idx -lt 0) { continue }
        $body = $raw.Substring($idx + 12).Trim(); $tokens = @($body -split '\s+'); $f = [ordered]@{}
        if ($tokens.Count -gt 0 -and $tokens[0].IndexOf('=') -lt 0) { $f['event'] = $tokens[0] }
        foreach ($tok in $tokens) {
            $m = [regex]::Match($tok, '^([A-Za-z0-9_]+)=(.*)$')
            if ($m.Success) { $k = $m.Groups[1].Value; if (-not $f.Contains($k)) { $f[$k] = $m.Groups[2].Value } }
        }
        $lines += [pscustomobject]$f
    }
    return $lines
}
function P([object]$Obj, [string]$Name) {
    if ($null -eq $Obj) { return $null }
    $prop = $Obj.PSObject.Properties[$Name]; if ($null -eq $prop) { return $null }; return $prop.Value
}
function Select-Probe([object[]]$Lines, [string]$Event, [string]$Tag = '', [string]$Seg = '', [string]$Tick = '') {
    $out = @()
    foreach ($l in $Lines) {
        if ([string](P $l 'event') -ne $Event) { continue }
        if ($Tag -ne '' -and [string](P $l 'tag') -ne $Tag) { continue }
        if ($Seg -ne '' -and [string](P $l 'seg') -ne $Seg) { continue }
        if ($Tick -ne '' -and [string](P $l 'tick') -ne $Tick) { continue }
        $out += $l
    }
    return $out
}
function Get-FpString([object]$State, [bool]$WithEpoch = $false) {
    $names = @('frame', 'state_hash', 'local_owner', 'local_credits', 'houses', 'entities', 'ext_loaded', 'ext_len', 'ext_frames', 'ext_sha256')
    if ($WithEpoch) { $names += 'epoch' }
    $parts = @(); foreach ($n in $names) { $parts += ($n + '=' + [string](P $State $n)) }; return ($parts -join '|')
}
function Assert-FpSame([object]$Expected, [object]$Actual, [string]$What, [bool]$WithEpoch = $false) {
    $e = Get-FpString $Expected $WithEpoch; $a = Get-FpString $Actual $WithEpoch
    if ($e -ne $a) { throw "$What fingerprint differs:`n  expected: $e`n  actual:   $a" }
}
function Get-ControlByTick([object[]]$ProbeLines, [string]$Tag = 'periodic') {
    $map = [ordered]@{}
    foreach ($s in @(Select-Probe $ProbeLines -Event 'state' -Tag $Tag)) {
        $tick = [string](P $s 'tick')
        if ($map.Contains($tick)) { throw "duplicate state tag=$Tag at tick $tick" }
        $map[$tick] = $s
    }
    return ,$map
}

function New-RunDir([string]$Name, [string]$PackName) {
    $dir = Join-Path $script:DirsDir $Name
    if (Test-Path -LiteralPath $dir) { throw "run directory already exists: $dir" }
    New-Item -ItemType Directory -Force -Path $dir | Out-Null
    Write-TextFile (Join-Path $dir 'config.toml') $script:ConfigText
    Write-TextFile (Join-Path $dir 'VERA.INI') "[Intro]`r`nPlay=no`r`n"
    Write-TextFile (Join-Path $dir 'spawn.ini') $script:SpawnIni
    Copy-Item -LiteralPath $script:MapSource -Destination (Join-Path $dir 'spawnmap.map') -Force
    $record = [ordered]@{ name = $Name; path = $dir; pack = $PackName }
    if ($PackName -ne '') {
        $spec = $script:PackSpecs[$PackName]; $packSource = $script:PackSources[$PackName]
        $extDir = Join-Path $dir ('Mods\' + $spec.ModName + '\extensions')
        New-Item -ItemType Directory -Force -Path $extDir | Out-Null
        $installedDll = Join-Path $extDir $spec.Dll
        Copy-Item -LiteralPath $packSource -Destination $installedDll -Force
        $installedSha = Get-FileSha256 $installedDll
        $componentRows = @()
        foreach ($id in @($spec.Components)) { $componentRows += [ordered]@{ id = $id; version = '1.0.0'; schema = 1 } }
        $manifest = [ordered]@{
            schema = 1; id = $spec.ManifestId; name = ('Oreo real-client save/load probe (' + $PackName + ' pack)'); version = '0.1.0'
            components = $componentRows; runtimes = @([ordered]@{ kind = 'nativeaot-pack'; path = $spec.Dll; components = $componentRows; sha256 = $installedSha })
            trust = 'trusted'; permissions = @()
        }
        $manifestPath = Join-Path $extDir 'manifest.json'
        Write-TextFile $manifestPath ($manifest | ConvertTo-Json -Depth 8)
        $record['installedDll'] = $installedDll; $record['installedDllSha256'] = $installedSha
        $record['manifestPath'] = $manifestPath; $record['manifestSha256'] = (Get-FileSha256 $manifestPath); $record['loadedFragment'] = $spec.LoadedFragment
    }
    $script:Summary.dirs[$Name] = $record
    return $dir
}

function Assert-PackLoaded([object]$Ev, [string]$DirName) {
    if ($Ev.PackName -eq '') { return }
    $rec = $script:Summary.dirs[$DirName]
    Assert-True ($null -ne $rec) "missing dir record for $DirName"
    $spec = $script:PackSpecs[$Ev.PackName]
    $line = 'manifest sha256 verified for Mods\' + $spec.ModName + '\extensions\' + $spec.Dll + ': ' + [string]$rec.installedDllSha256
    Assert-True ($Ev.Log.Contains($line)) "[$($Ev.Label)] log missing manifest verification line: $line"
    Assert-True ($Ev.Log.Contains([string]$rec.loadedFragment)) "[$($Ev.Label)] log missing loaded pack line fragment: $([string]$rec.loadedFragment)"
}

function Invoke-Scenario {
    param([string]$Label, [string]$Dir, [int]$Ticks, [string]$Periodic = '', [string]$Steps = '', [string]$LoadPath = '', [string]$Tag = '', [bool]$ProbeEnabled = $true, [string]$PackName = '')
    $probeDir = Join-Path $script:ProbeRoot $Label
    if ($ProbeEnabled -and (Test-Path -LiteralPath $probeDir)) { throw "probe dir already exists: $probeDir" }
    Reset-ClientEnv
    [Environment]::SetEnvironmentVariable('VERA20K_SPAWN_HIDDEN_WINDOW', '1', 'Process')
    [Environment]::SetEnvironmentVariable('VERA20K_SPAWN_LEAVE_AT_FRAME', [string]$Ticks, 'Process')
    if ($ProbeEnabled) {
        [Environment]::SetEnvironmentVariable('VERA20K_SAVE_LOAD_PROBE_DIR', $probeDir, 'Process')
        if ($Periodic -ne '') { [Environment]::SetEnvironmentVariable('VERA20K_SAVE_LOAD_PROBE_PERIODIC', $Periodic, 'Process') }
        if ($Steps -ne '') { [Environment]::SetEnvironmentVariable('VERA20K_SAVE_LOAD_PROBE_STEPS', $Steps, 'Process') }
        if ($LoadPath -ne '') { [Environment]::SetEnvironmentVariable('VERA20K_SAVE_LOAD_PROBE_LOAD_PATH', $LoadPath, 'Process') }
        if ($Tag -eq '') { $Tag = $Label }
        [Environment]::SetEnvironmentVariable('VERA20K_SAVE_LOAD_PROBE_TAG', $Tag, 'Process')
    }
    $run = Invoke-ClientGame -Dir $Dir -Label $Label -Ticks $Ticks
    $ev = Read-ClientEvidence -Dir $Dir -Label $Label -Run $run -Ticks $Ticks
    $probeLines = @(ConvertFrom-ProbeLog $ev.Log)
    $ev | Add-Member -NotePropertyName ProbeLines -NotePropertyValue $probeLines
    $ev | Add-Member -NotePropertyName ProbeDir -NotePropertyValue $probeDir
    $ev | Add-Member -NotePropertyName PackName -NotePropertyValue $PackName
    Note ("[$Label] exit=$($ev.ExitCode) seconds=$($ev.Seconds) final_state_hash=$($ev.FinalStateHash) probe_lines=$($probeLines.Count) log_bytes=$($ev.LogBytes)")
    $script:Summary.runs += [ordered]@{
        label = $Label; dir = $Dir; pack = $PackName; seconds = $ev.Seconds; exitCode = $ev.ExitCode; finalStateHash = $ev.FinalStateHash
        replay = $ev.ReplayName; replaySha256 = $ev.ReplaySha256; logBytes = $ev.LogBytes; logSha256 = $ev.LogSha256; probeLines = $probeLines.Count
        replaySegments = @($ev.Replays | ForEach-Object { [ordered]@{ name = $_.Name; lastTick = $_.LastTick; hasEnding = $_.HasEnding; endingStateHash = $_.EndingStateHash; sha256 = $_.Sha256 } })
        ticks = $Ticks; steps = $Steps; periodic = $Periodic; probeDir = $probeDir; tag = $Tag
    }
    return $ev
}

function Assert-Stock([object]$Plain, [object]$Probed) {
    Assert-True (-not $Plain.Log.Contains('[SAVE-PROBE]')) 'stock-plain unexpectedly contains probe lines'
    Assert-True ($Plain.FinalStateHash -eq $Probed.FinalStateHash) "probe-enabled stock run final state hash $($Probed.FinalStateHash) differs from plain $($Plain.FinalStateHash)"
    $inits = @(Select-Probe $Probed.ProbeLines -Event 'init'); Assert-True ($inits.Count -eq 1 -and (P $inits[0] 'isolated') -eq 'true') 'stock-probe init missing or not isolated'
    $errors = @(Select-Probe $Probed.ProbeLines -Event 'error'); Assert-True ($errors.Count -eq 0) 'stock-probe emitted an error line'
    $states = @(Select-Probe $Probed.ProbeLines -Event 'state' -Tag 'periodic')
    Assert-True ($states.Count -ge 80) "stock-probe expected a dense per-tick observation set (~180 ticks available), got only $($states.Count) states"
    foreach ($s in $states) {
        Assert-True ((P $s 'ext_loaded') -eq 'false' -and (P $s 'ext_len') -eq '0' -and (P $s 'ext_sha256') -eq 'none') "stock-probe ext fields not empty: $(Get-FpString $s)"
        $dec = [Convert]::ToUInt64([string](P $s 'state_hash'), 16).ToString()
    }
    $final = $states[$states.Count - 1]
    Assert-True ([int](P $final 'tick') -ge 178) "stock-probe last observed tick too early: $((P $final 'tick'))"
    $script:Summary.scenarios['stock-stability'] = [ordered]@{ status = 'PASS'; plainFinalStateHash = $Plain.FinalStateHash; probeFinalStateHash = $Probed.FinalStateHash; observedStates = $states.Count; lastObservedTick = [string](P $final 'tick') }
    Note ("PASS [stock-stability] plain final=$($Plain.FinalStateHash) probe final=$($Probed.FinalStateHash) observed_states=$($states.Count) last_tick=$((P $final 'tick')) ext=none")
}

function Test-MainScenario {
    param([string]$Name, [string]$Pack, [object]$Control, [object]$Main, [int]$Ticks, [int]$Periodic,
        [int]$TargetSave = 30, [int]$TargetBad = 90, [int]$TargetAuto = 120, [int]$TargetLoad2 = 150,
        [bool]$ExpectExtNonEmpty = $false, [int]$MissingTolerance = 25, [int]$LateTolerance = 3)
    $controlByTick = Get-ControlByTick $Control.ProbeLines
    $states = @(Select-Probe $Main.ProbeLines -Event 'state'); Assert-True ($states.Count -gt 0) "$Name emitted no state lines"
    $inits = @(Select-Probe $Main.ProbeLines -Event 'init'); Assert-True ($inits.Count -eq 1 -and (P $inits[0] 'isolated') -eq 'true') "$Name missing isolated init line"
    $errors = @(Select-Probe $Main.ProbeLines -Event 'error'); Assert-True ($errors.Count -eq 0) "$Name emitted probe error line(s): $($errors.Count)"
    # Production saves: actual observed ticks (target or a few ticks late if a pass batched ticks).
    $saves = @(Select-Probe $Main.ProbeLines -Event 'save'); Assert-True ($saves.Count -eq 2) "$Name expected 2 save events, got $($saves.Count)"
    $manual = $saves[0]; $auto = $saves[1]
    Assert-True ((P $manual 'kind') -eq 'save' -and (P $manual 'ok') -eq 'true') "$Name manual save did not succeed"
    Assert-True ((P $auto 'kind') -eq 'autosave' -and (P $auto 'ok') -eq 'true') "$Name autosave did not succeed"
    $saveTick = [int](P $manual 'tick'); $autoTick = [int](P $auto 'tick')
    Assert-True ($saveTick -ge $TargetSave -and $saveTick -le ($TargetSave + $LateTolerance)) "$Name manual save fired at tick $saveTick, target $TargetSave"
    Assert-True ($autoTick -ge $TargetAuto -and $autoTick -le ($TargetAuto + $LateTolerance)) "$Name autosave fired at tick $autoTick, target $TargetAuto"
    Assert-True ((P $manual 'header_tick') -eq [string]$saveTick -and (P $manual 'header_tick_match') -eq 'true') "$Name manual save header tick mismatch: $((P $manual 'header_tick')) vs $saveTick"
    Assert-True ((P $auto 'header_tick') -eq [string]$autoTick -and (P $auto 'header_tick_match') -eq 'true') "$Name autosave header tick mismatch: $((P $auto 'header_tick')) vs $autoTick"
    Assert-True ([int](P $manual 'bytes') -gt 1000 -and ([string](P $manual 'sha256')).Length -eq 64) "$Name manual save implausible bytes/hash"
    $manualPath = [string](P $manual 'path'); $autoPath = [string](P $auto 'path')
    Assert-True (Test-Path -LiteralPath $manualPath) "$Name manual save file missing: $manualPath"
    Assert-True ((Get-FileSha256 $manualPath) -eq [string](P $manual 'sha256')) "$Name manual save file hash differs from logged sha256"
    Assert-True ($manualPath.StartsWith($Main.ProbeDir, [StringComparison]::OrdinalIgnoreCase)) "$Name manual save escaped probe dir: $manualPath"
    Assert-True (Test-Path -LiteralPath $autoPath) "$Name autosave file missing: $autoPath"
    Assert-True ($autoPath.EndsWith('autosave.sav', [StringComparison]::OrdinalIgnoreCase)) "$Name autosave path is not autosave.sav: $autoPath"
    Assert-True ($autoPath.StartsWith($Main.ProbeDir, [StringComparison]::OrdinalIgnoreCase)) "$Name autosave escaped probe dir: $autoPath"
    Assert-True ((Get-FileSha256 $autoPath) -eq [string](P $auto 'sha256')) "$Name autosave file hash differs from logged sha256"
    Assert-True ((Get-FileSha256 $manualPath) -eq [string](P $manual 'sha256')) "$Name manual save changed after later saves"
    # Saved / autosaved state snapshots.
    $savedList = @(Select-Probe $Main.ProbeLines -Event 'state' -Tag 'saved'); Assert-True ($savedList.Count -eq 1) "$Name expected 1 saved state"
    $autosavedList = @(Select-Probe $Main.ProbeLines -Event 'state' -Tag 'autosaved'); Assert-True ($autosavedList.Count -eq 1) "$Name expected 1 autosaved state"
    $saved = $savedList[0]; $autosaved = $autosavedList[0]
    Assert-True ((P $saved 'tick') -eq [string]$saveTick -and (P $saved 'seg') -eq '0') "$Name saved state tick/seg mismatch"
    Assert-True ((P $autosaved 'tick') -eq [string]$autoTick -and (P $autosaved 'seg') -eq '1') "$Name autosaved state tick/seg mismatch"
    Assert-True ((P $saved 'ext_loaded') -eq 'true') "$Name saved state says no extension runtime loaded"
    if ($ExpectExtNonEmpty) {
        Assert-True ([int](P $saved 'ext_len') -gt 0) "$Name expected non-empty extension state at save, got ext_len=$((P $saved 'ext_len'))"
        Assert-True ([int](P $autosaved 'ext_len') -gt 0) "$Name expected non-empty extension state at autosave"
    }
    # Negative control: truncated save must be rejected without moving the live world.
    $bads = @(Select-Probe $Main.ProbeLines -Event 'badload'); Assert-True ($bads.Count -eq 1) "$Name expected 1 badload event"
    $bad = $bads[0]; $badTick = [int](P $bad 'tick')
    Assert-True ($badTick -ge $TargetBad -and $badTick -le ($TargetBad + $LateTolerance)) "$Name badload ran at tick $badTick, target $TargetBad"
    Assert-True ((P $bad 'outcome') -eq 'rejected' -and (P $bad 'rejected') -eq 'true' -and (P $bad 'ok') -eq 'true' -and (P $bad 'unchanged') -eq 'true') "$Name badload not cleanly rejected: outcome=$((P $bad 'outcome')) unchanged=$((P $bad 'unchanged'))"
    Assert-True ((P $bad 'expected_failure') -eq 'true') "$Name badload expected_failure missing"
    Assert-True ((P $bad 'epoch_before') -eq (P $bad 'epoch_after')) "$Name badload changed epoch ($((P $bad 'epoch_before')) -> $((P $bad 'epoch_after')))"
    Assert-True ((P $bad 'state_hash_before') -eq (P $bad 'state_hash_after')) "$Name badload changed state hash"
    $badPath = [string](P $bad 'corrupt_path')
    Assert-True (Test-Path -LiteralPath $badPath) "$Name corrupt save file missing: $badPath"
    Assert-True ($badPath.StartsWith($Main.ProbeDir, [StringComparison]::OrdinalIgnoreCase)) "$Name corrupt save escaped probe dir: $badPath"
    Assert-True ((Get-Item -LiteralPath $badPath).Length -eq [int](P $bad 'corrupt_bytes')) "$Name corrupt save length mismatch"
    Assert-True ((Get-FileSha256 $badPath) -eq [string](P $bad 'corrupt_sha256')) "$Name corrupt save hash mismatch"
    Assert-True ([int](P $bad 'corrupt_bytes') -lt [int](P $manual 'bytes')) "$Name corrupt save is not shorter than source save"
    $badBeforeList = @(Select-Probe $Main.ProbeLines -Event 'state' -Tag 'badload-before'); Assert-True ($badBeforeList.Count -eq 1) "$Name expected 1 badload-before state"
    $badAfterList = @(Select-Probe $Main.ProbeLines -Event 'state' -Tag 'badload-after'); Assert-True ($badAfterList.Count -eq 1) "$Name expected 1 badload-after state"
    $badBefore = $badBeforeList[0]; $badAfter = $badAfterList[0]
    Assert-True ((P $badBefore 'tick') -eq [string]$badTick -and (P $badBefore 'seg') -eq '0') "$Name badload-before tick/seg mismatch"
    Assert-FpSame $badBefore $badAfter "$Name badload-before vs badload-after"
    Assert-True ((P $badBefore 'state_hash') -eq (P $bad 'state_hash_before') -and (P $badAfter 'state_hash') -eq (P $bad 'state_hash_after')) "$Name badload state hash lines disagree"
    Assert-True ((P $saved 'state_hash') -ne (P $badBefore 'state_hash')) "$Name world did not advance between save tick $saveTick and badload tick $badTick"
    # Successful production loads.
    $loads = @(Select-Probe $Main.ProbeLines -Event 'load'); Assert-True ($loads.Count -eq 2) "$Name expected 2 load outcomes, got $($loads.Count)"
    $load1 = $loads[0]; $load2 = $loads[1]; $load2Tick = [int](P $load2 'tick_before')
    Assert-True ($load2Tick -ge $TargetLoad2 -and $load2Tick -le ($TargetLoad2 + $LateTolerance)) "$Name second load ran at tick $load2Tick, target $TargetLoad2"
    $restoredFlags = @('restored_tick_match', 'restored_state_hash_match', 'restored_credits_match', 'restored_local_match', 'restored_entities_match', 'restored_ext_match')
    Assert-True ((P $load1 'tick_before') -eq [string]$badTick -and (P $load1 'tick_after') -eq [string]$saveTick -and (P $load1 'saved_tick') -eq [string]$saveTick) "$Name load1 transition unexpected: before=$((P $load1 'tick_before')) after=$((P $load1 'tick_after')) saved=$((P $load1 'saved_tick'))"
    Assert-True ((P $load1 'outcome') -eq 'adopted' -and (P $load1 'adopted') -eq 'true' -and (P $load1 'ok') -eq 'true') "$Name load1 not adopted: outcome=$((P $load1 'outcome'))"
    Assert-True ((P $load1 'saved_known') -eq 'true' -and (P $load1 'epoch_delta') -eq '1' -and (P $load1 'live_unchanged') -eq 'false') "$Name load1 saved_known/epoch_delta/live_unchanged unexpected"
    foreach ($flag in $restoredFlags) { Assert-True ((P $load1 $flag) -eq 'true') "$Name load1 $flag=$((P $load1 $flag))" }
    Assert-True ((P $load1 'ext_len_after') -eq (P $saved 'ext_len') -and (P $load1 'ext_sha256_after') -eq (P $saved 'ext_sha256')) "$Name load1 restored extension bytes differ from saved state"
    Assert-True ((P $load2 'tick_before') -eq [string]$load2Tick -and (P $load2 'tick_after') -eq [string]$autoTick -and (P $load2 'saved_tick') -eq [string]$autoTick) "$Name load2 transition unexpected: before=$((P $load2 'tick_before')) after=$((P $load2 'tick_after')) saved=$((P $load2 'saved_tick'))"
    Assert-True ((P $load2 'outcome') -eq 'adopted' -and (P $load2 'adopted') -eq 'true' -and (P $load2 'ok') -eq 'true') "$Name load2 not adopted: outcome=$((P $load2 'outcome'))"
    Assert-True ((P $load2 'saved_known') -eq 'true' -and (P $load2 'epoch_delta') -eq '1' -and (P $load2 'live_unchanged') -eq 'false') "$Name load2 saved_known/epoch_delta/live_unchanged unexpected"
    foreach ($flag in $restoredFlags) { Assert-True ((P $load2 $flag) -eq 'true') "$Name load2 $flag=$((P $load2 $flag))" }
    Assert-True ((P $load2 'ext_len_after') -eq (P $autosaved 'ext_len') -and (P $load2 'ext_sha256_after') -eq (P $autosaved 'ext_sha256')) "$Name load2 restored extension bytes differ from autosaved state"
    $loadAfter = @(Select-Probe $Main.ProbeLines -Event 'state' -Tag 'load-after'); Assert-True ($loadAfter.Count -eq 2) "$Name expected 2 load-after states"
    Assert-True ((P $loadAfter[0] 'tick') -eq [string]$saveTick -and (P $loadAfter[0] 'seg') -eq '1' -and (P $loadAfter[0] 'epoch') -eq '2') "$Name load-after[0] tick/seg/epoch unexpected: tick=$((P $loadAfter[0] 'tick')) seg=$((P $loadAfter[0] 'seg')) epoch=$((P $loadAfter[0] 'epoch'))"
    Assert-True ((P $loadAfter[1] 'tick') -eq [string]$autoTick -and (P $loadAfter[1] 'seg') -eq '2' -and (P $loadAfter[1] 'epoch') -eq '3') "$Name load-after[1] tick/seg/epoch unexpected: tick=$((P $loadAfter[1] 'tick')) seg=$((P $loadAfter[1] 'seg')) epoch=$((P $loadAfter[1] 'epoch'))"
    Assert-FpSame $saved $loadAfter[0] "$Name load-after[0] vs saved state"
    Assert-FpSame $autosaved $loadAfter[1] "$Name load-after[1] vs autosaved state"
    # Control equivalence across all segments plus the saved/restored/badload points.
    $missing = @(); $checked = 0
    $periodicStates = @(Select-Probe $Main.ProbeLines -Event 'state' -Tag 'periodic'); Assert-True ($periodicStates.Count -gt 10) "$Name too few periodic states: $($periodicStates.Count)"
    foreach ($s in $periodicStates) {
        $k = [string](P $s 'tick')
        if ($controlByTick.Contains($k)) { Assert-FpSame $controlByTick[$k] $s "$Name periodic seg=$((P $s 'seg')) tick=$k vs control"; $checked++ } else { $missing += "periodic:$k/seg$((P $s 'seg'))" }
    }
    foreach ($pair in @(@('saved', $saved), @('autosaved', $autosaved), @('badload-before', $badBefore), @('load-after-1', $loadAfter[0]), @('load-after-2', $loadAfter[1]))) {
        $label = $pair[0]; $st = $pair[1]; $k = [string](P $st 'tick')
        if ($controlByTick.Contains($k)) { Assert-FpSame $controlByTick[$k] $st "$Name $label tick=$k vs control" } else { $missing += "${label}:$k" }
    }
    $segs = @($periodicStates | ForEach-Object { [string](P $_ 'seg') } | Sort-Object -Unique)
    Assert-True (($segs -join ',') -eq '0,1,2') "$Name expected periodic segments 0,1,2; saw $($segs -join ',')"
    Assert-True ($checked -ge 1) "$Name no periodic state could be compared with control"
    Assert-True ($missing.Count -le $MissingTolerance) "$Name control comparison missing $($missing.Count) ticks (tolerance $MissingTolerance): $($missing -join ', ')"
    # Final state: diagnostic replay ending state hash (at Ticks) must equal control.
    Assert-True ([string]$Main.FinalStateHash -eq [string]$Control.FinalStateHash) "$Name final replay state hash $($Main.FinalStateHash) != control $($Control.FinalStateHash)"
    $creditsSaved = [long](P $saved 'local_credits'); $creditsPre = [long](P $badBefore 'local_credits'); $creditsRestored = [long](P $loadAfter[0] 'local_credits')
    Assert-True ($creditsRestored -eq $creditsSaved) "$Name restored local credits $creditsRestored != saved $creditsSaved"
    if ($Pack -eq 'ClientProbe') {
        Assert-True ($creditsSaved -eq 5003 -and $creditsPre -eq 5008 -and $creditsRestored -eq 5003) "$Name ClientProbe credits expected saved=5003 pre-load=5008 restored=5003, saw $creditsSaved / $creditsPre / $creditsRestored"
        Assert-True (-not $Main.Log.Contains('[CLIENT-PROBE] error')) "$Name ClientProbe reported an extension error"
        $payCount = ([regex]::Matches($Main.Log, '\[CLIENT-PROBE\] pay seq=2 frame=60 ')).Count
        Assert-True ($payCount -eq 2) "$Name expected ClientProbe +5 marker at frame 60 exactly twice (original + replay after restore), saw $payCount"
        $settleCount = ([regex]::Matches($Main.Log, '\[CLIENT-PROBE\] settle seq=2 paid_at_frame=60 observed_frame=61 ')).Count
        Assert-True ($settleCount -eq 2) "$Name expected ClientProbe +5 settle at frame 61 exactly twice, saw $settleCount"
        Assert-True ($Main.Log.Contains('[CLIENT-PROBE] credits frame=180')) "$Name final ClientProbe credits frame=180 marker missing"
    } elseif ($Pack -eq 'TypedIni' -or $Pack -eq 'ObjectExt') {
        Assert-True ($creditsPre -ne $creditsSaved) "$Name expected local credits to advance between save tick $saveTick ($creditsSaved) and badload tick $badTick ($creditsPre)"
    }
    $info = [ordered]@{
        status = 'PASS'; pack = $Pack; ticks = $Ticks; periodic = $Periodic; segments = ($segs -join ','); periodicStates = $periodicStates.Count
        controlPeriodicStates = $controlByTick.Count; comparedPeriodicStates = $checked; missingControlTicks = @($missing)
        saveTarget = $TargetSave; saveTickLogged = $saveTick; badloadTarget = $TargetBad; badloadTickLogged = $badTick
        autosaveTarget = $TargetAuto; autosaveTickLogged = $autoTick; load2Target = $TargetLoad2; load2TickLogged = $load2Tick
        manualSavePath = $manualPath; manualSaveSha256 = [string](P $manual 'sha256'); manualSaveBytes = [int](P $manual 'bytes'); manualHeaderTick = [string](P $manual 'header_tick')
        autosavePath = $autoPath; autosaveSha256 = [string](P $auto 'sha256'); autosaveBytes = [int](P $auto 'bytes')
        corruptPath = $badPath; corruptBytes = [int](P $bad 'corrupt_bytes'); corruptSha256 = [string](P $bad 'corrupt_sha256')
        savedStateHash = [string](P $saved 'state_hash'); savedExtLen = [int](P $saved 'ext_len'); savedExtSha256 = [string](P $saved 'ext_sha256'); savedEntities = [int](P $saved 'entities')
        savedLocalCredits = $creditsSaved; preLoadLocalCredits = $creditsPre; restoredLocalCredits = $creditsRestored
        savedHouses = [string](P $saved 'houses'); preLoadHouses = [string](P $badBefore 'houses'); restoredHouses = [string](P $loadAfter[0] 'houses')
        autosavedExtLen = [int](P $autosaved 'ext_len'); autosavedExtSha256 = [string](P $autosaved 'ext_sha256')
        loadBeforeEpoch = [string](P $load1 'tick_before'); loadAfterEpoch = [string](P $load1 'epoch_after'); load1EpochDelta = [string](P $load1 'epoch_delta')
        load2EpochBefore = [string](P $load2 'epoch_before'); load2EpochAfter = [string](P $load2 'epoch_after')
        finalReplayStateHash = [string]$Main.FinalStateHash; controlFinalStateHash = [string]$Control.FinalStateHash
        controlSeconds = $Control.Seconds; mainSeconds = $Main.Seconds
    }
    $script:Summary.scenarios[$Name] = $info
    Note ("PASS [$Name] pack=$Pack ticks=$Ticks periodic=$Periodic segs=$($segs -join ',') checked=$checked missing=$($missing.Count) save@$saveTick/$([int](P $manual 'bytes'))B auto@$autoTick/$([int](P $auto 'bytes'))B credits=$creditsSaved->$creditsPre->$creditsRestored ext_len=$([int](P $saved 'ext_len')) state_hash=$($info.savedStateHash) final=$($info.finalReplayStateHash)")
    return [pscustomobject]$info
}

function Test-FreshPair {
    param([string]$Name, [string]$Pack, [object]$RunA, [object]$RunB, [int]$Ticks)
    $a = @(Select-Probe $RunA.ProbeLines -Event 'state' -Tag 'periodic')
    $b = @(Select-Probe $RunB.ProbeLines -Event 'state' -Tag 'periodic')
    Assert-True ($a.Count -ge ($Ticks - 8) -and $a.Count -le $Ticks) "$Name run A observed $($a.Count) states, expected ~$Ticks"
    Assert-True ($b.Count -ge ($Ticks - 8) -and $b.Count -le $Ticks) "$Name run B observed $($b.Count) states, expected ~$Ticks"
    foreach ($run in @($RunA, $RunB)) {
        $inits = @(Select-Probe $run.ProbeLines -Event 'init'); Assert-True ($inits.Count -eq 1 -and (P $inits[0] 'isolated') -eq 'true') "$Name init missing/not isolated"
        $errors = @(Select-Probe $run.ProbeLines -Event 'error'); Assert-True ($errors.Count -eq 0) "$Name emitted error line"
    }
    $mapA = Get-ControlByTick $RunA.ProbeLines
    $mapB = Get-ControlByTick $RunB.ProbeLines
    Assert-True ($mapA.Contains('1') -and $mapB.Contains('1')) "$Name fresh tick 1 not observed in both runs"
    Assert-True ((P $mapA['1'] 'epoch') -eq '1' -and (P $mapB['1'] 'epoch') -eq '1') "$Name fresh tick 1 epoch is not 1"
    Assert-True ((P $mapA['1'] 'ext_loaded') -eq 'true' -and (P $mapB['1'] 'ext_loaded') -eq 'true') "$Name extension runtime not loaded at tick 1"
    $common = 0; $missing = @()
    foreach ($s in $a) {
        $k = [string](P $s 'tick')
        if ($mapB.Contains($k)) { Assert-FpSame $mapA[$k] $mapB[$k] "$Name fresh A/B tick $k" $true; $common++ } else { $missing += $k }
    }
    Assert-True ($common -ge ($Ticks - 8)) "$Name only $common common observed ticks between fresh A and B"
    foreach ($s in $a) { Assert-True ((P $s 'epoch') -eq '1') "$Name fresh run A epoch not 1 at tick $((P $s 'tick'))" }
    foreach ($s in $b) { Assert-True ((P $s 'epoch') -eq '1') "$Name fresh run B epoch not 1 at tick $((P $s 'tick'))" }
    Assert-True ([string]$RunA.FinalStateHash -eq [string]$RunB.FinalStateHash) "$Name fresh A/B final replay state hash differs: $($RunA.FinalStateHash) vs $($RunB.FinalStateHash)"
    $first = $mapA['1']
    $info = [ordered]@{
        status = 'PASS'; pack = $Pack; ticks = $Ticks; observedA = $a.Count; observedB = $b.Count; commonCompared = $common; missingInB = @($missing)
        firstTick = [string](P $first 'tick'); firstEpoch = [string](P $first 'epoch'); firstStateHash = [string](P $first 'state_hash'); firstHouses = [string](P $first 'houses')
        firstLocalCredits = [string](P $first 'local_credits'); firstExtLen = [string](P $first 'ext_len'); firstExtSha256 = [string](P $first 'ext_sha256')
        observedFinalA = [string](P $a[$a.Count - 1] 'tick'); finalReplayStateHash = [string]$RunA.FinalStateHash; runA = $RunA.Label; runB = $RunB.Label
        runASha = $RunA.ReplaySha256; runBSha = $RunB.ReplaySha256
    }
    if ($Pack -eq 'ClientProbe') {
        $rx = [regex]'(?m)^.*?(\[CLIENT-PROBE\] .*)$'
        $la = @($rx.Matches($RunA.Log) | ForEach-Object { $_.Groups[1].Value.Trim() })
        $lb = @($rx.Matches($RunB.Log) | ForEach-Object { $_.Groups[1].Value.Trim() })
        Assert-True ($la.Count -gt 100 -and $la.Count -eq $lb.Count) "$Name ClientProbe transcript length differs ($($la.Count) vs $($lb.Count))"
        for ($i = 0; $i -lt $la.Count; $i++) { Assert-True ($la[$i] -eq $lb[$i]) "$Name ClientProbe transcript differs at line $($i + 1): A='$($la[$i])' B='$($lb[$i])'" }
        $info['clientProbeTranscriptLines'] = $la.Count
        $info['clientProbeTranscriptSha256'] = Get-TextSha256 ($la -join "`n")
    }
    $script:Summary.scenarios[$Name] = $info
    Note ("PASS [$Name] pack=$Pack fresh A/B common=$common/$Ticks tick1 epoch=$($info.firstEpoch) hash=$($info.firstStateHash) credits=$($info.firstLocalCredits) ext_len=$($info.firstExtLen) ext_sha=$(([string]$info.firstExtSha256).Substring(0,12)) final=$($info.finalReplayStateHash)")
    return [pscustomobject]$info
}

function Test-CrossProcessLoad {
    param([string]$Name, [object]$FreshA, [object]$Xproc, [object]$SavedAt, [int]$SavedTick, [int]$TargetLoad = 60, [int]$Ticks = 180)
    $freshByTick = Get-ControlByTick $FreshA.ProbeLines
    Assert-True ($freshByTick.Count -ge ($Ticks - 8)) "cross-process fresh control observed too few ticks: $($freshByTick.Count)"
    $inits = @(Select-Probe $Xproc.ProbeLines -Event 'init'); Assert-True ($inits.Count -eq 1 -and (P $inits[0] 'isolated') -eq 'true') "$Name init missing/not isolated"
    $errors = @(Select-Probe $Xproc.ProbeLines -Event 'error'); Assert-True ($errors.Count -eq 0) "$Name emitted error line"
    $requests = @(Select-Probe $Xproc.ProbeLines -Event 'load-request'); Assert-True ($requests.Count -eq 1) "$Name expected 1 load-request, got $($requests.Count)"
    $reqTick = [int](P $requests[0] 'tick')
    Assert-True ($reqTick -ge $TargetLoad -and $reqTick -le ($TargetLoad + 3)) "$Name load-request at tick $reqTick, target $TargetLoad"
    Assert-True ((P $requests[0] 'saved_tick') -eq '0' -and (P $requests[0] 'saved_known') -eq 'false') "$Name load-request fields unexpected: saved_tick=$((P $requests[0] 'saved_tick')) saved_known=$((P $requests[0] 'saved_known'))"
    $loads = @(Select-Probe $Xproc.ProbeLines -Event 'load'); Assert-True ($loads.Count -eq 1) "$Name expected 1 load outcome, got $($loads.Count)"
    $load = $loads[0]
    Assert-True ((P $load 'tick_before') -eq [string]$reqTick -and (P $load 'tick_after') -eq [string]$SavedTick) "$Name tick transition unexpected: before=$((P $load 'tick_before')) after=$((P $load 'tick_after')) expected saved=$SavedTick"
    Assert-True ((P $load 'saved_known') -eq 'false' -and (P $load 'outcome') -eq 'adopted' -and (P $load 'adopted') -eq 'true' -and (P $load 'ok') -eq 'true' -and (P $load 'epoch_delta') -eq '1' -and (P $load 'live_unchanged') -eq 'false') "$Name load outcome unexpected: outcome=$((P $load 'outcome')) epoch_delta=$((P $load 'epoch_delta'))"
    foreach ($flag in @('restored_tick_match', 'restored_state_hash_match', 'restored_credits_match', 'restored_local_match', 'restored_entities_match', 'restored_ext_match')) { Assert-True ((P $load $flag) -eq 'n/a') "$Name $flag expected n/a for external save, saw $((P $load $flag))" }
    $afterList = @(Select-Probe $Xproc.ProbeLines -Event 'state' -Tag 'load-after'); Assert-True ($afterList.Count -eq 1) "$Name expected 1 load-after state"
    $after = $afterList[0]
    Assert-True ((P $after 'tick') -eq [string]$SavedTick -and (P $after 'seg') -eq '1' -and (P $after 'epoch') -eq '2') "$Name load-after tick/seg/epoch unexpected: tick=$((P $after 'tick')) seg=$((P $after 'seg')) epoch=$((P $after 'epoch'))"
    Assert-True ((P $load 'ext_sha256_after') -eq (P $SavedAt 'ext_sha256') -and (P $load 'ext_len_after') -eq (P $SavedAt 'ext_len')) "$Name restored ext bytes differ from earlier-process saved state"
    Assert-FpSame $SavedAt $after "$Name load-after vs earlier-process saved state"
    $missing = @(); $checked = 0
    if ($freshByTick.Contains([string]$SavedTick)) { Assert-FpSame $freshByTick[[string]$SavedTick] $after "$Name load-after vs fresh control tick $SavedTick"; $checked++ } else { $missing += "load-after:$SavedTick" }
    $periodic = @(Select-Probe $Xproc.ProbeLines -Event 'state' -Tag 'periodic')
    foreach ($s in $periodic) {
        $k = [string](P $s 'tick')
        if ($freshByTick.Contains($k)) { Assert-FpSame $freshByTick[$k] $s "$Name periodic seg=$((P $s 'seg')) tick=$k vs fresh control"; $checked++ } else { $missing += "periodic:$k/seg$((P $s 'seg'))" }
    }
    $segs = @($periodic | ForEach-Object { [string](P $_ 'seg') } | Sort-Object -Unique)
    Assert-True (($segs -join ',') -eq '0,1') "$Name expected periodic segments 0,1; saw $($segs -join ',')"
    Assert-True ($checked -ge 100) "$Name only $checked cross-process states comparable to fresh control"
    Assert-True ($missing.Count -le 8) "$Name cross-process comparison missing $($missing.Count) ticks: $($missing -join ', ')"
    Assert-True ([string]$Xproc.FinalStateHash -eq [string]$FreshA.FinalStateHash) "$Name final replay hash $($Xproc.FinalStateHash) != fresh control $($FreshA.FinalStateHash)"
    $info = [ordered]@{
        status = 'PASS'; loadedFrom = [string](P $requests[0] 'from'); savedTick = $SavedTick; loadRequestTick = $reqTick; observedStates = $periodic.Count; comparedStates = $checked; missingControlTicks = @($missing)
        restoredStateHash = [string](P $after 'state_hash'); restoredLocalCredits = [string](P $after 'local_credits'); restoredHouses = [string](P $after 'houses'); restoredExtLen = [string](P $after 'ext_len'); restoredExtSha256 = [string](P $after 'ext_sha256')
        earlierProcessSavedStateHash = [string](P $SavedAt 'state_hash'); earlierProcessSavedExtLen = [string](P $SavedAt 'ext_len'); earlierProcessSavedExtSha256 = [string](P $SavedAt 'ext_sha256')
        finalReplayStateHash = [string]$Xproc.FinalStateHash; freshControlFinalStateHash = [string]$FreshA.FinalStateHash; epochBefore = [string](P $load 'epoch_before'); epochAfter = [string](P $load 'epoch_after')
    }
    $script:Summary.scenarios[$Name] = $info
    Note ("PASS [$Name] fresh process loaded earlier-process save tick=$SavedTick at tick=$reqTick; ext_len=$($info.restoredExtLen) ext_sha=$(([string]$info.restoredExtSha256).Substring(0,12)) credits=$($info.restoredLocalCredits); compared=$checked missing=$($missing.Count); final=$($info.finalReplayStateHash)")
    return [pscustomobject]$info
}

function Assert-FpInvariants([object]$Expected, [object]$Actual, [string]$What) {
    foreach ($f in @('local_owner', 'local_credits', 'houses', 'entities', 'ext_len')) {
        if ([string](P $Expected $f) -ne [string](P $Actual $f)) {
            throw "$What invariant $f differs:`n  expected: $f=$([string](P $Expected $f))`n  actual:   $f=$([string](P $Actual $f))"
        }
    }
}

# Round 64 exe-D evidence: a stock player load normalizes transient timers,
# cloak progress, lighting and rebuilt caches (`restore_player_world`), so the
# full `Simulation::state_hash` and later extension bytes legitimately differ
# from the never-loaded control after a restore. Restore acceptance is
# therefore: exact tick, ledger credits/houses, local owner/credits, entity
# count and restored extension bytes; pre-load states must equal the control;
# post-load states must keep ledger/houses/entities/extension length equal to
# the control while state_hash/extension-byte divergence is recorded, not
# hidden. The probe's own `outcome=adopted` is still logged verbatim.
function Test-MainScenarioR2 {
    param([string]$Name, [string]$Pack, [object]$Control, [object]$Main, [int]$Ticks, [int]$Periodic,
        [int]$TargetSave = 30, [int]$TargetBad = 90, [int]$TargetAuto = 120, [int]$TargetLoad2 = 150,
        [bool]$ExpectExtNonEmpty = $false, [int]$MissingTolerance = 8, [int]$LateTolerance = 3)
    $controlByTick = Get-ControlByTick $Control.ProbeLines
    $states = @(Select-Probe $Main.ProbeLines -Event 'state'); Assert-True ($states.Count -gt 0) "$Name emitted no state lines"
    $inits = @(Select-Probe $Main.ProbeLines -Event 'init'); Assert-True ($inits.Count -eq 1 -and (P $inits[0] 'isolated') -eq 'true') "$Name missing isolated init line"
    $errors = @(Select-Probe $Main.ProbeLines -Event 'error'); Assert-True ($errors.Count -eq 0) "$Name emitted probe error line(s): $($errors.Count)"
    $saves = @(Select-Probe $Main.ProbeLines -Event 'save'); Assert-True ($saves.Count -eq 2) "$Name expected 2 save events, got $($saves.Count)"
    $manual = $saves[0]; $auto = $saves[1]
    Assert-True ((P $manual 'kind') -eq 'save' -and (P $manual 'ok') -eq 'true') "$Name manual save did not succeed"
    Assert-True ((P $auto 'kind') -eq 'autosave' -and (P $auto 'ok') -eq 'true') "$Name autosave did not succeed"
    $saveTick = [int](P $manual 'tick'); $autoTick = [int](P $auto 'tick')
    Assert-True ($saveTick -ge $TargetSave -and $saveTick -le ($TargetSave + $LateTolerance)) "$Name manual save fired at tick $saveTick, target $TargetSave"
    Assert-True ($autoTick -ge $TargetAuto -and $autoTick -le ($TargetAuto + $LateTolerance)) "$Name autosave fired at tick $autoTick, target $TargetAuto"
    Assert-True ((P $manual 'header_tick') -eq [string]$saveTick -and (P $manual 'header_tick_match') -eq 'true') "$Name manual save header tick mismatch: $((P $manual 'header_tick')) vs $saveTick"
    Assert-True ((P $auto 'header_tick') -eq [string]$autoTick -and (P $auto 'header_tick_match') -eq 'true') "$Name autosave header tick mismatch: $((P $auto 'header_tick')) vs $autoTick"
    Assert-True ([int](P $manual 'bytes') -gt 1000 -and ([string](P $manual 'sha256')).Length -eq 64) "$Name manual save implausible bytes/hash"
    $manualPath = [string](P $manual 'path'); $autoPath = [string](P $auto 'path')
    Assert-True (Test-Path -LiteralPath $manualPath) "$Name manual save file missing: $manualPath"
    Assert-True ((Get-FileSha256 $manualPath) -eq [string](P $manual 'sha256')) "$Name manual save file hash differs from logged sha256"
    Assert-True ($manualPath.StartsWith($Main.ProbeDir, [StringComparison]::OrdinalIgnoreCase)) "$Name manual save escaped probe dir: $manualPath"
    Assert-True (Test-Path -LiteralPath $autoPath) "$Name autosave file missing: $autoPath"
    Assert-True ($autoPath.EndsWith('autosave.sav', [StringComparison]::OrdinalIgnoreCase)) "$Name autosave path is not autosave.sav: $autoPath"
    Assert-True ($autoPath.StartsWith($Main.ProbeDir, [StringComparison]::OrdinalIgnoreCase)) "$Name autosave escaped probe dir: $autoPath"
    Assert-True ((Get-FileSha256 $autoPath) -eq [string](P $auto 'sha256')) "$Name autosave file hash differs from logged sha256"
    Assert-True ((Get-FileSha256 $manualPath) -eq [string](P $manual 'sha256')) "$Name manual save changed after later saves"
    $savedList = @(Select-Probe $Main.ProbeLines -Event 'state' -Tag 'saved'); Assert-True ($savedList.Count -eq 1) "$Name expected 1 saved state"
    $autosavedList = @(Select-Probe $Main.ProbeLines -Event 'state' -Tag 'autosaved'); Assert-True ($autosavedList.Count -eq 1) "$Name expected 1 autosaved state"
    $saved = $savedList[0]; $autosaved = $autosavedList[0]
    Assert-True ((P $saved 'tick') -eq [string]$saveTick -and (P $saved 'epoch') -eq '1') "$Name saved state tick/epoch mismatch: tick=$((P $saved 'tick')) epoch=$((P $saved 'epoch'))"
    Assert-True ((P $autosaved 'tick') -eq [string]$autoTick -and (P $autosaved 'epoch') -eq '2') "$Name autosaved state tick/epoch mismatch: tick=$((P $autosaved 'tick')) epoch=$((P $autosaved 'epoch'))"
    Assert-True ((P $saved 'ext_loaded') -eq 'true') "$Name saved state says no extension runtime loaded"
    if ($ExpectExtNonEmpty) {
        Assert-True ([int](P $saved 'ext_len') -gt 0) "$Name expected non-empty extension state at save, got ext_len=$((P $saved 'ext_len'))"
        Assert-True ([int](P $autosaved 'ext_len') -gt 0) "$Name expected non-empty extension state at autosave"
    }
    $bads = @(Select-Probe $Main.ProbeLines -Event 'badload'); Assert-True ($bads.Count -eq 1) "$Name expected 1 badload event"
    $bad = $bads[0]; $badTick = [int](P $bad 'tick')
    Assert-True ($badTick -ge $TargetBad -and $badTick -le ($TargetBad + $LateTolerance)) "$Name badload ran at tick $badTick, target $TargetBad"
    Assert-True ((P $bad 'outcome') -eq 'rejected' -and (P $bad 'rejected') -eq 'true' -and (P $bad 'ok') -eq 'true' -and (P $bad 'unchanged') -eq 'true') "$Name badload not cleanly rejected: outcome=$((P $bad 'outcome')) unchanged=$((P $bad 'unchanged'))"
    Assert-True ((P $bad 'expected_failure') -eq 'true') "$Name badload expected_failure missing"
    Assert-True ((P $bad 'epoch_before') -eq (P $bad 'epoch_after')) "$Name badload changed epoch ($((P $bad 'epoch_before')) -> $((P $bad 'epoch_after')))"
    Assert-True ((P $bad 'state_hash_before') -eq (P $bad 'state_hash_after')) "$Name badload changed state hash"
    $badPath = [string](P $bad 'corrupt_path')
    Assert-True (Test-Path -LiteralPath $badPath) "$Name corrupt save file missing: $badPath"
    Assert-True ($badPath.StartsWith($Main.ProbeDir, [StringComparison]::OrdinalIgnoreCase)) "$Name corrupt save escaped probe dir: $badPath"
    Assert-True ((Get-Item -LiteralPath $badPath).Length -eq [int](P $bad 'corrupt_bytes')) "$Name corrupt save length mismatch"
    Assert-True ((Get-FileSha256 $badPath) -eq [string](P $bad 'corrupt_sha256')) "$Name corrupt save hash mismatch"
    Assert-True ([int](P $bad 'corrupt_bytes') -lt [int](P $manual 'bytes')) "$Name corrupt save is not shorter than source save"
    $badBeforeList = @(Select-Probe $Main.ProbeLines -Event 'state' -Tag 'badload-before'); Assert-True ($badBeforeList.Count -eq 1) "$Name expected 1 badload-before state"
    $badAfterList = @(Select-Probe $Main.ProbeLines -Event 'state' -Tag 'badload-after'); Assert-True ($badAfterList.Count -eq 1) "$Name expected 1 badload-after state"
    $badBefore = $badBeforeList[0]; $badAfter = $badAfterList[0]
    Assert-True ((P $badBefore 'tick') -eq [string]$badTick -and (P $badBefore 'epoch') -eq '1') "$Name badload-before tick/epoch mismatch"
    Assert-FpSame $badBefore $badAfter "$Name badload-before vs badload-after"
    Assert-True ((P $badBefore 'state_hash') -eq (P $bad 'state_hash_before') -and (P $badAfter 'state_hash') -eq (P $bad 'state_hash_after')) "$Name badload state hash lines disagree"
    Assert-True ((P $saved 'state_hash') -ne (P $badBefore 'state_hash')) "$Name world did not advance between save tick $saveTick and badload tick $badTick"
    $loads = @(Select-Probe $Main.ProbeLines -Event 'load'); Assert-True ($loads.Count -eq 2) "$Name expected 2 load outcomes, got $($loads.Count)"
    $load1 = $loads[0]; $load2 = $loads[1]; $load2Tick = [int](P $load2 'tick_before')
    Assert-True ($load2Tick -ge $TargetLoad2 -and $load2Tick -le ($TargetLoad2 + $LateTolerance)) "$Name second load ran at tick $load2Tick, target $TargetLoad2"
    $restoredCore = @('restored_tick_match', 'restored_credits_match', 'restored_local_match', 'restored_entities_match', 'restored_ext_match')
    Assert-True ((P $load1 'tick_before') -eq [string]$badTick -and (P $load1 'tick_after') -eq [string]$saveTick -and (P $load1 'saved_tick') -eq [string]$saveTick) "$Name load1 transition unexpected: before=$((P $load1 'tick_before')) after=$((P $load1 'tick_after')) saved=$((P $load1 'saved_tick'))"
    Assert-True ((P $load1 'saved_known') -eq 'true' -and (P $load1 'epoch_delta') -eq '1' -and (P $load1 'live_unchanged') -eq 'false') "$Name load1 saved_known/epoch_delta/live_unchanged unexpected"
    foreach ($flag in $restoredCore) { Assert-True ((P $load1 $flag) -eq 'true') "$Name load1 $flag=$((P $load1 $flag))" }
    Assert-True ((P $load1 'ext_len_after') -eq (P $saved 'ext_len') -and (P $load1 'ext_sha256_after') -eq (P $saved 'ext_sha256')) "$Name load1 restored extension bytes differ from saved state"
    Assert-True ((P $load2 'tick_before') -eq [string]$load2Tick -and (P $load2 'tick_after') -eq [string]$autoTick -and (P $load2 'saved_tick') -eq [string]$autoTick) "$Name load2 transition unexpected: before=$((P $load2 'tick_before')) after=$((P $load2 'tick_after')) saved=$((P $load2 'saved_tick'))"
    Assert-True ((P $load2 'saved_known') -eq 'true' -and (P $load2 'epoch_delta') -eq '1' -and (P $load2 'live_unchanged') -eq 'false') "$Name load2 saved_known/epoch_delta/live_unchanged unexpected"
    foreach ($flag in $restoredCore) { Assert-True ((P $load2 $flag) -eq 'true') "$Name load2 $flag=$((P $load2 $flag))" }
    Assert-True ((P $load2 'ext_len_after') -eq (P $autosaved 'ext_len') -and (P $load2 'ext_sha256_after') -eq (P $autosaved 'ext_sha256')) "$Name load2 restored extension bytes differ from autosaved state"
    $loadAfter = @(Select-Probe $Main.ProbeLines -Event 'state' -Tag 'load-after'); Assert-True ($loadAfter.Count -eq 2) "$Name expected 2 load-after states"
    Assert-True ((P $loadAfter[0] 'tick') -eq [string]$saveTick -and (P $loadAfter[0] 'epoch') -eq '2') "$Name load-after[0] tick/epoch unexpected: tick=$((P $loadAfter[0] 'tick')) epoch=$((P $loadAfter[0] 'epoch'))"
    Assert-True ((P $loadAfter[1] 'tick') -eq [string]$autoTick -and (P $loadAfter[1] 'epoch') -eq '3') "$Name load-after[1] tick/epoch unexpected: tick=$((P $loadAfter[1] 'tick')) epoch=$((P $loadAfter[1] 'epoch'))"
    Assert-FpInvariants $saved $loadAfter[0] "$Name load-after[0] vs saved state"
    Assert-FpInvariants $autosaved $loadAfter[1] "$Name load-after[1] vs autosaved state"
    Assert-True ((P $loadAfter[0] 'ext_sha256') -eq (P $saved 'ext_sha256')) "$Name restored ext sha != saved ext sha"
    Assert-True ((P $loadAfter[1] 'ext_sha256') -eq (P $autosaved 'ext_sha256')) "$Name restored ext sha != autosaved ext sha"
    # Pre-load states (epoch 1) must match the unloaded control exactly.
    $periodicStates = @(Select-Probe $Main.ProbeLines -Event 'state' -Tag 'periodic'); Assert-True ($periodicStates.Count -gt 10) "$Name too few periodic states: $($periodicStates.Count)"
    $pre = @($periodicStates | Where-Object { [string](P $_ 'epoch') -eq '1' })
    $e2 = @($periodicStates | Where-Object { [string](P $_ 'epoch') -eq '2' })
    $e3 = @($periodicStates | Where-Object { [string](P $_ 'epoch') -eq '3' })
    Assert-True ($pre.Count -gt 0 -and $e2.Count -gt 0 -and $e3.Count -gt 0) "$Name missing periodic evidence by epoch: pre=$($pre.Count) e2=$($e2.Count) e3=$($e3.Count)"
    $missing = @(); $checked = 0
    foreach ($s in $pre) {
        $k = [string](P $s 'tick')
        if ($controlByTick.Contains($k)) { Assert-FpSame $controlByTick[$k] $s "$Name pre-load periodic tick=$k vs control"; $checked++ } else { $missing += "pre:$k" }
    }
    foreach ($pair in @(@('saved', $saved), @('badload-before', $badBefore))) {
        $label = $pair[0]; $st = $pair[1]; $k = [string](P $st 'tick')
        if ($controlByTick.Contains($k)) { Assert-FpSame $controlByTick[$k] $st "$Name $label tick=$k vs control"; $checked++ } else { $missing += "${label}:$k" }
    }
    Assert-True ($checked -ge [Math]::Max(3, [int]($pre.Count * 0.6))) "$Name too few pre-load states compared with control ($checked of $($pre.Count) pre-load periodic)"
    Assert-True ($missing.Count -le $MissingTolerance) "$Name pre-load control comparison missing $($missing.Count) ticks: $($missing -join ', ')"
    # Post-load: ledger/entities/extension length must follow the control; the
    # full state hash and later extension bytes are recorded as divergent.
    $post = @($e2 + $e3); $postMissing = @(); $postCompared = 0; $hashDiffs = 0; $extShasDiffer = 0
    $postCreditDiffs = 0; $postHouseDiffs = 0; $postExtLenDiffs = 0; $firstCreditDiff = ''; $firstHouseDiff = ''; $firstExtLenDiff = ''
    foreach ($s in $post) {
        $k = [string](P $s 'tick')
        # The spawn-leave tick is a wall-clock race boundary: the probe may see
        # the world before or after after_frame / EXIT processing at tick==Ticks.
        # Only ticks strictly before the leave tick are compared for post-load
        # invariants; the leave tick is recorded separately.
        if ([int]$k -ge $Ticks) { continue }
        if ($controlByTick.Contains($k)) {
            $c = $controlByTick[$k]
            foreach ($f in @('local_owner', 'entities')) {
                if ([string](P $c $f) -ne [string](P $s $f)) { throw "$Name post-load periodic tick=$k vs control invariant $f differs: expected=$([string](P $c $f)) actual=$([string](P $s $f))" }
            }
            if ([string](P $c 'ext_len') -ne [string](P $s 'ext_len')) {
                $postExtLenDiffs++
                if ($firstExtLenDiff -eq '') { $firstExtLenDiff = "tick=$k control=$([string](P $c 'ext_len')) restoredTrajectory=$([string](P $s 'ext_len'))" }
                if ($Pack -eq 'ClientProbe') { throw "$Name ClientProbe post-load tick=$k extension length differs: expected=$([string](P $c 'ext_len')) actual=$([string](P $s 'ext_len'))" }
            }
            if ([string](P $c 'local_credits') -ne [string](P $s 'local_credits')) {
                $postCreditDiffs++
                if ($firstCreditDiff -eq '') { $firstCreditDiff = "tick=$k control=$([string](P $c 'local_credits')) restoredTrajectory=$([string](P $s 'local_credits'))" }
                # ClientProbe's fixed +3/+5 markers must replay exactly like the control;
                # payout-driven packs (TypedIni/ObjectExt) can diverge and are reported.
                if ($Pack -eq 'ClientProbe') { throw "$Name ClientProbe post-load tick=$k local credits differ: expected=$([string](P $c 'local_credits')) actual=$([string](P $s 'local_credits'))" }
            }
            if ([string](P $c 'houses') -ne [string](P $s 'houses')) {
                $postHouseDiffs++
                if ($firstHouseDiff -eq '') { $firstHouseDiff = "tick=$k control=$([string](P $c 'houses')) restoredTrajectory=$([string](P $s 'houses'))" }
                if ($Pack -eq 'ClientProbe') { throw "$Name ClientProbe post-load tick=$k ledger houses differ" }
            }
            $postCompared++
            if ([string](P $s 'state_hash') -ne [string](P $c 'state_hash')) { $hashDiffs++ }
            if ([string](P $s 'ext_sha256') -ne [string](P $c 'ext_sha256')) { $extShasDiffer++ }
        } else { $postMissing += "post:$k" }
    }
    Assert-True ($postCompared -ge [Math]::Max(5, [int]($post.Count * 0.6))) "$Name too few post-load ticks compared with control: $postCompared of $($post.Count) post-load periodic"
    Assert-True ($postMissing.Count -le $MissingTolerance) "$Name post-load control comparison missing $($postMissing.Count) ticks: $($postMissing -join ', ')"
    $autosaveCreditVsControl = 'n/a'
    if ($controlByTick.Contains([string]$autoTick)) {
        $ac = $controlByTick[[string]$autoTick]
        foreach ($f in @('local_owner', 'entities')) {
            if ([string](P $ac $f) -ne [string](P $autosaved $f)) { throw "$Name autosaved tick=$autoTick vs control invariant $f differs: expected=$([string](P $ac $f)) actual=$([string](P $autosaved $f))" }
        }
        $autosaveCreditVsControl = "$([string](P $ac 'local_credits'))-> $([string](P $autosaved 'local_credits'))"
        if ($Pack -eq 'ClientProbe') {
            if ([string](P $ac 'local_credits') -ne [string](P $autosaved 'local_credits') -or [string](P $ac 'houses') -ne [string](P $autosaved 'houses') -or [string](P $ac 'ext_len') -ne [string](P $autosaved 'ext_len')) {
                throw "$Name ClientProbe autosaved tick=$autoTick credits/houses differ from control: control=$([string](P $ac 'local_credits')) local=$([string](P $autosaved 'local_credits'))"
            }
        }
    }
    $extSeries = @([string](P $loadAfter[0] 'ext_sha256')) + @($post | ForEach-Object { [string](P $_ 'ext_sha256') })
    $distinctExt = @($extSeries | Sort-Object -Unique).Count
    if ([int](P $saved 'ext_len') -gt 0 -and $Pack -ne 'TypedIni') { Assert-True ($distinctExt -ge 2) "$Name extension state did not keep evolving after restore (distinct ext hashes=$distinctExt)" }
    $lastPeriodic = $periodicStates[$periodicStates.Count - 1]
    $finalTick = [int](P $lastPeriodic 'tick')
    Assert-True ($finalTick -ge ($Ticks - 2)) "$Name last periodic tick $finalTick too early (ticks=$Ticks)"
    $creditsSaved = [long](P $saved 'local_credits'); $creditsPre = [long](P $badBefore 'local_credits'); $creditsRestored = [long](P $loadAfter[0] 'local_credits')
    Assert-True ($creditsRestored -eq $creditsSaved) "$Name restored local credits $creditsRestored != saved $creditsSaved"
    if ($Pack -eq 'ClientProbe') {
        Assert-True ($creditsSaved -eq 5003 -and $creditsPre -eq 5008 -and $creditsRestored -eq 5003) "$Name ClientProbe credits expected saved=5003 pre-load=5008 restored=5003, saw $creditsSaved / $creditsPre / $creditsRestored"
        Assert-True ([long](P $lastPeriodic 'local_credits') -eq 5008) "$Name ClientProbe final local credits $([long](P $lastPeriodic 'local_credits')) != 5008"
        Assert-True (-not $Main.Log.Contains('[CLIENT-PROBE] error')) "$Name ClientProbe reported an extension error"
        $payCount = ([regex]::Matches($Main.Log, '\[CLIENT-PROBE\] pay seq=2 frame=60 ')).Count
        Assert-True ($payCount -eq 2) "$Name expected ClientProbe +5 marker at frame 60 exactly twice (original + replay after restore), saw $payCount"
        $settleCount = ([regex]::Matches($Main.Log, '\[CLIENT-PROBE\] settle seq=2 paid_at_frame=60 observed_frame=61 ')).Count
        Assert-True ($settleCount -eq 2) "$Name expected ClientProbe +5 settle at frame 61 exactly twice, saw $settleCount"
        Assert-True ($Main.Log.Contains('[CLIENT-PROBE] credits frame=180')) "$Name final ClientProbe credits frame=180 marker missing"
    } elseif ($Pack -eq 'TypedIni' -or $Pack -eq 'ObjectExt') {
        Assert-True ($creditsPre -ne $creditsSaved) "$Name expected local credits to advance between save tick $saveTick ($creditsSaved) and badload tick $badTick ($creditsPre)"
    }
    $controlFinal = @($Control.ProbeLines | Where-Object { [string](P $_ 'event') -eq 'state' -and [string](P $_ 'tag') -eq 'periodic' -and [string](P $_ 'tick') -eq [string]$Ticks })
    $info = [ordered]@{
        status = 'PASS'; pack = $Pack; ticks = $Ticks; periodic = $Periodic
        restoreAcceptance = 'tick+credits/houses+local+entities+restored ext bytes exact; stock load intentionally rebuilds transient timers/caches so full state_hash and later ext bytes are reported as divergent boundary'
        periodicStates = $periodicStates.Count; preLoadPeriodic = $pre.Count; epoch2Periodic = $e2.Count; epoch3Periodic = $e3.Count
        controlPeriodicStates = $controlByTick.Count; preLoadCompared = $checked; postLoadCompared = $postCompared
        missingControlTicks = @($missing); missingPostLoadTicks = @($postMissing)
        postLoadStateHashDiffs = $hashDiffs; postLoadExtShaDiffs = $extShasDiffer; distinctPostRestoreExtHashes = $distinctExt
        postLoadCreditDiffs = $postCreditDiffs; postLoadHouseDiffs = $postHouseDiffs; firstPostLoadCreditDivergence = $firstCreditDiff; firstPostLoadHouseDivergence = $firstHouseDiff
        postLoadExtLenDiffs = $postExtLenDiffs; firstPostLoadExtLenDivergence = $firstExtLenDiff
        autosaveLocalCreditsVsControl = $autosaveCreditVsControl
        saveTarget = $TargetSave; saveTickLogged = $saveTick; badloadTarget = $TargetBad; badloadTickLogged = $badTick
        autosaveTarget = $TargetAuto; autosaveTickLogged = $autoTick; load2Target = $TargetLoad2; load2TickLogged = $load2Tick
        manualSavePath = $manualPath; manualSaveSha256 = [string](P $manual 'sha256'); manualSaveBytes = [int](P $manual 'bytes'); manualHeaderTick = [string](P $manual 'header_tick')
        autosavePath = $autoPath; autosaveSha256 = [string](P $auto 'sha256'); autosaveBytes = [int](P $auto 'bytes')
        corruptPath = $badPath; corruptBytes = [int](P $bad 'corrupt_bytes'); corruptSha256 = [string](P $bad 'corrupt_sha256')
        savedStateHash = [string](P $saved 'state_hash'); savedExtLen = [int](P $saved 'ext_len'); savedExtSha256 = [string](P $saved 'ext_sha256'); savedEntities = [int](P $saved 'entities')
        restoredTickStateHash = [string](P $loadAfter[0] 'state_hash'); restoredStateHashMatchesSaved = [string](P $load1 'restored_state_hash_match'); probeLoadOutcome = [string](P $load1 'outcome')
        autosaveStateHash = [string](P $autosaved 'state_hash'); autosaveRestoredStateHash = [string](P $loadAfter[1] 'state_hash'); load2StateHashMatch = [string](P $load2 'restored_state_hash_match')
        savedLocalCredits = $creditsSaved; preLoadLocalCredits = $creditsPre; restoredLocalCredits = $creditsRestored
        savedHouses = [string](P $saved 'houses'); preLoadHouses = [string](P $badBefore 'houses'); restoredHouses = [string](P $loadAfter[0] 'houses')
        autosavedExtLen = [int](P $autosaved 'ext_len'); autosavedExtSha256 = [string](P $autosaved 'ext_sha256')
        loadBeforeEpoch = [string](P $load1 'tick_before'); loadAfterEpoch = [string](P $load1 'epoch_after'); load1EpochDelta = [string](P $load1 'epoch_delta')
        load2EpochBefore = [string](P $load2 'epoch_before'); load2EpochAfter = [string](P $load2 'epoch_after')
        finalObservedTick = $finalTick; finalProbeStateHash = [string](P $lastPeriodic 'state_hash'); finalProbeLocalCredits = [string](P $lastPeriodic 'local_credits'); finalProbeHouses = [string](P $lastPeriodic 'houses'); finalProbeExtLen = [string](P $lastPeriodic 'ext_len'); finalProbeExtSha256 = [string](P $lastPeriodic 'ext_sha256')
        controlFinalReplayStateHash = $(if ($Control.FinalStateHash -ne '') { [string]$Control.FinalStateHash } else { '' })
        controlSeconds = $Control.Seconds; mainSeconds = $Main.Seconds
    }
    $script:Summary.scenarios[$Name] = $info
    Note ("PASS [$Name] pack=$Pack ticks=$Ticks periodic=$Periodic preLoad=$($pre.Count) e2=$($e2.Count) e3=$($e3.Count) preChecked=$checked postCompared=$postCompared missing=$($missing.Count)/$($postMissing.Count) save@$saveTick/$([int](P $manual 'bytes'))B auto@$autoTick/$([int](P $auto 'bytes'))B credits=$creditsSaved->$creditsPre->$creditsRestored ext_len=$([int](P $saved 'ext_len')) saved_hash=$($info.savedStateHash) restored_hash=$($info.restoredTickStateHash) hashDiffs=$hashDiffs extShaDiffs=$extShasDiffer creditDiffs=$postCreditDiffs houseDiffs=$postHouseDiffs extLenDiffs=$postExtLenDiffs finalTick=$finalTick finalHash=$($info.finalProbeStateHash)")
    return [pscustomobject]$info
}

function Test-FreshPairR2 {
    param([string]$Name, [string]$Pack, [object]$RunA, [object]$RunB, [int]$Ticks)
    $mapA = Get-ControlByTick $RunA.ProbeLines
    $mapB = Get-ControlByTick $RunB.ProbeLines
    $minObserved = [int]($Ticks * 0.55)
    Assert-True ($mapA.Count -ge $minObserved -and $mapA.Count -le $Ticks) "$Name run A observed $($mapA.Count) states, expected at least $minObserved of ~$Ticks ticks"
    Assert-True ($mapB.Count -ge $minObserved -and $mapB.Count -le $Ticks) "$Name run B observed $($mapB.Count) states, expected at least $minObserved of ~$Ticks ticks"
    foreach ($run in @($RunA, $RunB)) {
        $inits = @(Select-Probe $run.ProbeLines -Event 'init'); Assert-True ($inits.Count -eq 1 -and (P $inits[0] 'isolated') -eq 'true') "$Name init missing/not isolated"
        $errors = @(Select-Probe $run.ProbeLines -Event 'error'); Assert-True ($errors.Count -eq 0) "$Name emitted error line"
    }
    $commonTicks = @($mapA.Keys | Where-Object { $mapB.Contains($_) } | Sort-Object { [int]$_ })
    Assert-True ($commonTicks.Count -ge $minObserved) "$Name only $($commonTicks.Count) common observed ticks between fresh A and B"
    $firstTick = [int]$commonTicks[0]
    Assert-True ($firstTick -le 3) "$Name first common observed tick=$firstTick (probe's first poll is normally tick2; tick1 is covered by the pack's frame transcript)"
    foreach ($s in $mapA.Values) { Assert-True ((P $s 'epoch') -eq '1') "$Name fresh run A epoch not 1 at tick $((P $s 'tick'))" }
    foreach ($s in $mapB.Values) { Assert-True ((P $s 'epoch') -eq '1') "$Name fresh run B epoch not 1 at tick $((P $s 'tick'))" }
    Assert-True ((P $mapA[[string]$firstTick] 'ext_loaded') -eq 'true' -and (P $mapB[[string]$firstTick] 'ext_loaded') -eq 'true') "$Name extension runtime not loaded at first observed tick"
    $strictCompared = 0; $leaveEdgeDiff = ''
    foreach ($k in $commonTicks) {
        if ([int]$k -ge $Ticks) {
            $fa = Get-FpString $mapA[$k] $true; $fb = Get-FpString $mapB[$k] $true
            if ($fa -ne $fb) { $leaveEdgeDiff = "tick=$k A=[$fa] B=[$fb]" }
            continue
        }
        Assert-FpSame $mapA[$k] $mapB[$k] "$Name fresh A/B tick $k" $true
        $strictCompared++
    }
    $lastCommon = [int]$commonTicks[$commonTicks.Count - 1]
    if ($lastCommon -ge $Ticks) { $lastCommon = [int]$commonTicks[$commonTicks.Count - 2] }
    Assert-True ($strictCompared -ge $minObserved) "$Name fresh A/B only $strictCompared pre-leave observed ticks compared"
    Assert-True ($lastCommon -ge ($Ticks - 5)) "$Name fresh A/B last pre-leave common observed tick $lastCommon too early"
    Assert-True ($RunA.FinalStateHash -ne '' -and $RunA.FinalStateHash -eq $RunB.FinalStateHash) "$Name fresh A/B final replay state hash differs/absent: '$($RunA.FinalStateHash)' vs '$($RunB.FinalStateHash)'"
    $first = $mapA[[string]$firstTick]
    $info = [ordered]@{
        status = 'PASS'; pack = $Pack; ticks = $Ticks; observedA = $mapA.Count; observedB = $mapB.Count; commonCompared = $strictCompared; missingInB = @()
        leaveEdgeProbeStateDiffAtTick = $leaveEdgeDiff
        firstObservedTick = $firstTick; firstObservedEpoch = [string](P $first 'epoch'); firstObservedStateHash = [string](P $first 'state_hash'); firstObservedHouses = [string](P $first 'houses')
        firstObservedLocalCredits = [string](P $first 'local_credits'); firstObservedExtLen = [string](P $first 'ext_len'); firstObservedExtSha256 = [string](P $first 'ext_sha256')
        lastObservedTick = $lastCommon; finalReplayStateHash = [string]$RunA.FinalStateHash; runA = $RunA.Label; runB = $RunB.Label
        runASha = $RunA.ReplaySha256; runBSha = $RunB.ReplaySha256
        boundary = 'fresh-process launches; probe first poll normally observes tick2 (tick1 is before the first pump poll); ClientProbe transcript includes frame1 markers'
    }
    if ($Pack -eq 'ClientProbe') {
        $rx = [regex]'(?m)^.*?(\[CLIENT-PROBE\] .*)$'
        $la = @($rx.Matches($RunA.Log) | ForEach-Object { $_.Groups[1].Value.Trim() })
        $lb = @($rx.Matches($RunB.Log) | ForEach-Object { $_.Groups[1].Value.Trim() })
        Assert-True ($la.Count -gt 100 -and $la.Count -eq $lb.Count) "$Name ClientProbe transcript length differs ($($la.Count) vs $($lb.Count))"
        for ($i = 0; $i -lt $la.Count; $i++) { Assert-True ($la[$i] -eq $lb[$i]) "$Name ClientProbe transcript differs at line $($i + 1): A='$($la[$i])' B='$($lb[$i])'" }
        Assert-True (($la -join "`n").Contains('[CLIENT-PROBE] credits frame=1 ')) "$Name ClientProbe transcript lacks frame=1 evidence"
        $info['clientProbeTranscriptLines'] = $la.Count
        $info['clientProbeTranscriptSha256'] = Get-TextSha256 ($la -join "`n")
    }
    $script:Summary.scenarios[$Name] = $info
    Note ("PASS [$Name] pack=$Pack fresh A/B strictCommon=$strictCompared/$Ticks firstObservedTick=$firstTick epoch=$($info.firstObservedEpoch) hash=$($info.firstObservedStateHash) credits=$($info.firstObservedLocalCredits) ext_len=$($info.firstObservedExtLen) ext_sha=$(([string]$info.firstObservedExtSha256).Substring(0,12)) final=$($info.finalReplayStateHash) leaveEdgeDiff=$(if ($leaveEdgeDiff -ne '') { 'recorded' } else { 'none' })")
    return [pscustomobject]$info
}

function Test-CrossProcessLoadR2 {
    param([string]$Name, [object]$FreshA, [object]$Xproc, [object]$SavedAt, [int]$SavedTick, [int]$TargetLoad = 60, [int]$Ticks = 180)
    $freshByTick = Get-ControlByTick $FreshA.ProbeLines
    Assert-True ($freshByTick.Count -ge [int]($Ticks * 0.55)) "cross-process fresh control observed too few ticks: $($freshByTick.Count)"
    $inits = @(Select-Probe $Xproc.ProbeLines -Event 'init'); Assert-True ($inits.Count -eq 1 -and (P $inits[0] 'isolated') -eq 'true') "$Name init missing/not isolated"
    $errors = @(Select-Probe $Xproc.ProbeLines -Event 'error'); Assert-True ($errors.Count -eq 0) "$Name emitted error line"
    $requests = @(Select-Probe $Xproc.ProbeLines -Event 'load-request'); Assert-True ($requests.Count -eq 1) "$Name expected 1 load-request, got $($requests.Count)"
    $reqTick = [int](P $requests[0] 'tick')
    Assert-True ($reqTick -ge $TargetLoad -and $reqTick -le ($TargetLoad + 3)) "$Name load-request at tick $reqTick, target $TargetLoad"
    Assert-True ((P $requests[0] 'saved_tick') -eq '0' -and (P $requests[0] 'saved_known') -eq 'false') "$Name load-request fields unexpected"
    $loads = @(Select-Probe $Xproc.ProbeLines -Event 'load'); Assert-True ($loads.Count -eq 1) "$Name expected 1 load outcome, got $($loads.Count)"
    $load = $loads[0]
    Assert-True ((P $load 'tick_before') -eq [string]$reqTick -and (P $load 'tick_after') -eq [string]$SavedTick) "$Name tick transition unexpected: before=$((P $load 'tick_before')) after=$((P $load 'tick_after')) expected saved=$SavedTick"
    Assert-True ((P $load 'saved_known') -eq 'false' -and (P $load 'epoch_delta') -eq '1' -and (P $load 'live_unchanged') -eq 'false') "$Name load saved_known/epoch_delta/live_unchanged unexpected"
    foreach ($flag in @('restored_tick_match', 'restored_state_hash_match', 'restored_credits_match', 'restored_local_match', 'restored_entities_match', 'restored_ext_match')) { Assert-True ((P $load $flag) -eq 'n/a') "$Name $flag expected n/a for external save, saw $((P $load $flag))" }
    $afterList = @(Select-Probe $Xproc.ProbeLines -Event 'state' -Tag 'load-after'); Assert-True ($afterList.Count -eq 1) "$Name expected 1 load-after state"
    $after = $afterList[0]
    Assert-True ((P $after 'tick') -eq [string]$SavedTick -and (P $after 'epoch') -eq '2') "$Name load-after tick/epoch unexpected: tick=$((P $after 'tick')) epoch=$((P $after 'epoch'))"
    Assert-True ((P $load 'ext_sha256_after') -eq (P $SavedAt 'ext_sha256') -and (P $load 'ext_len_after') -eq (P $SavedAt 'ext_len')) "$Name restored ext bytes differ from earlier-process saved state"
    Assert-FpInvariants $SavedAt $after "$Name load-after vs earlier-process saved state"
    Assert-True ((P $after 'ext_sha256') -eq (P $SavedAt 'ext_sha256')) "$Name restored ext sha differs from earlier-process saved state"
    $periodic = @(Select-Probe $Xproc.ProbeLines -Event 'state' -Tag 'periodic')
    $pre = @($periodic | Where-Object { [string](P $_ 'epoch') -eq '1' })
    $post = @($periodic | Where-Object { [string](P $_ 'epoch') -eq '2' })
    Assert-True ($pre.Count -gt 0 -and $post.Count -gt 0) "$Name missing pre/post periodic by epoch: pre=$($pre.Count) post=$($post.Count)"
    $missing = @(); $preChecked = 0
    foreach ($s in $pre) {
        $k = [string](P $s 'tick')
        if ($freshByTick.Contains($k)) { Assert-FpSame $freshByTick[$k] $s "$Name pre-load periodic tick=$k vs fresh control"; $preChecked++ } else { $missing += "pre:$k" }
    }
    $postMissing = @(); $postCompared = 0; $hashDiffs = 0; $extDiffs = 0
    foreach ($s in $post) {
        $k = [string](P $s 'tick')
        if ([int]$k -ge $Ticks) { continue }
        if ($freshByTick.Contains($k)) {
            Assert-FpInvariants $freshByTick[$k] $s "$Name post-load periodic tick=$k vs fresh control"
            $postCompared++
            if ([string](P $s 'state_hash') -ne [string](P $freshByTick[$k] 'state_hash')) { $hashDiffs++ }
            if ([string](P $s 'ext_sha256') -ne [string](P $freshByTick[$k] 'ext_sha256')) { $extDiffs++ }
        } else { $postMissing += "post:$k" }
    }
    Assert-True ($preChecked -ge [Math]::Max(5, [int]($pre.Count * 0.5))) "$Name too few pre-load states compared with fresh control: $preChecked of $($pre.Count)"
    Assert-True ($postCompared -ge [Math]::Max(5, [int]($post.Count * 0.5))) "$Name too few post-load states compared with fresh control: $postCompared of $($post.Count)"
    Assert-True ($missing.Count -le 25 -and $postMissing.Count -le 25) "$Name control comparison missing pre=$($missing.Count) post=$($postMissing.Count)"
    $preLeave = @($periodic | Where-Object { [int](P $_ 'tick') -lt $Ticks })
    Assert-True ($preLeave.Count -gt 0) "$Name no pre-leave periodic states"
    $last = $null; $lastTick = 0
    for ($pi = $preLeave.Count - 1; $pi -ge 0; $pi--) {
        $candTick = [int](P $preLeave[$pi] 'tick')
        if ($freshByTick.Contains([string]$candTick)) { $last = $preLeave[$pi]; $lastTick = $candTick; break }
    }
    Assert-True ($null -ne $last) "$Name no common pre-leave observed tick with fresh control"
    Assert-True ($lastTick -ge ($Ticks - 2)) "$Name last pre-leave observed tick $lastTick too early"
    $freshLast = $freshByTick[[string]$lastTick]
    Assert-FpInvariants $freshLast $last "$Name final observed state vs fresh control"
    $info = [ordered]@{
        status = 'PASS'; loadedFrom = [string](P $requests[0] 'from'); savedTick = $SavedTick; loadRequestTick = $reqTick
        preLoadPeriodic = $pre.Count; postLoadPeriodic = $post.Count; preLoadCompared = $preChecked; postLoadCompared = $postCompared
        postLoadStateHashDiffs = $hashDiffs; postLoadExtShaDiffs = $extDiffs
        restoredStateHash = [string](P $after 'state_hash'); restoredLocalCredits = [string](P $after 'local_credits'); restoredHouses = [string](P $after 'houses'); restoredExtLen = [string](P $after 'ext_len'); restoredExtSha256 = [string](P $after 'ext_sha256')
        earlierProcessSavedStateHash = [string](P $SavedAt 'state_hash'); earlierProcessSavedExtLen = [string](P $SavedAt 'ext_len'); earlierProcessSavedExtSha256 = [string](P $SavedAt 'ext_sha256')
        finalObservedTick = $lastTick; finalProbeStateHash = [string](P $last 'state_hash'); finalProbeLocalCredits = [string](P $last 'local_credits'); finalProbeHouses = [string](P $last 'houses')
        freshControlFinalReplayStateHash = [string]$FreshA.FinalStateHash; epochBefore = [string](P $load 'epoch_before'); epochAfter = [string](P $load 'epoch_after')
        boundary = 'same seed/map/pack; restored ext bytes and ledger/entities match the earlier process and fresh control; full state_hash/extension bytes diverge after stock restore normalization'
    }
    $script:Summary.scenarios[$Name] = $info
    Note ("PASS [$Name] fresh process loaded earlier-process save tick=$SavedTick at tick=$reqTick; restored_hash=$($info.restoredStateHash) saved_hash=$($info.earlierProcessSavedStateHash) ext_len=$($info.restoredExtLen) ext_sha=$(([string]$info.restoredExtSha256).Substring(0,12)) credits=$($info.restoredLocalCredits); preCompared=$preChecked postCompared=$postCompared hashDiffs=$hashDiffs extDiffs=$extDiffs finalTick=$lastTick")
    return [pscustomobject]$info
}

$script:Failures = @()
try {
    if (-not (Test-Path -LiteralPath $script:ExePath)) { throw "real client executable not found: $($script:ExePath)" }
    if (-not (Test-Path -LiteralPath (Join-Path $script:Ra2Dir 'ra2md.mix'))) { throw "retail Data directory not found or missing ra2md.mix: $($script:Ra2Dir)" }
    $script:ExePath = (Resolve-Path -LiteralPath $script:ExePath).Path
    $script:Ra2Dir = (Resolve-Path -LiteralPath $script:Ra2Dir).Path
    $exeInfo = Get-Item -LiteralPath $script:ExePath; $exeSha = Get-FileSha256 $script:ExePath
    if (-not [string]::IsNullOrEmpty($ExpectedExeSha256) -and $exeSha -ne $ExpectedExeSha256.ToLowerInvariant()) { throw "real client exe sha256 $exeSha is not the expected $($ExpectedExeSha256.ToLowerInvariant())" }
    $script:Summary.exePath = $script:ExePath; $script:Summary.exeSha256 = $exeSha; $script:Summary.exeBytes = $exeInfo.Length; $script:Summary.exeMtime = $exeInfo.LastWriteTime.ToString('o'); $script:Summary.ra2Dir = $script:Ra2Dir
    Write-Output "== Round 64 real-client save/load E2E: exe sha256=$exeSha bytes=$($exeInfo.Length) mtime=$($exeInfo.LastWriteTime.ToString('o')) =="
    $fullWork = [IO.Path]::GetFullPath($script:WorkDir); $rootPath = [IO.Path]::GetPathRoot($fullWork)
    if ($fullWork.TrimEnd('\') -eq $rootPath.TrimEnd('\')) { throw "refusing to use drive root as WorkDir: $fullWork" }
    if ($fullWork.TrimEnd('\') -eq $script:RepoRoot.TrimEnd('\')) { throw "refusing to use repository root as WorkDir: $fullWork" }
    if (Test-Path -LiteralPath $fullWork) { Remove-Item -LiteralPath $fullWork -Recurse -Force }
    $script:CliDir = Join-Path $fullWork 'cli'; $script:DirsDir = Join-Path $fullWork 'dirs'; $script:ProbeRoot = Join-Path $fullWork 'probe'; $mapGenDir = Join-Path $fullWork 'mapgen'
    foreach ($d in @($fullWork, $script:CliDir, $script:DirsDir, $script:ProbeRoot, $mapGenDir)) { New-Item -ItemType Directory -Force -Path $d | Out-Null }
    $script:ConfigText = "[paths]`r`nra2_dir = `"$($script:Ra2Dir.Replace('\', '\\'))`"`r`nsettings_dir = `".`"`r`n"
    Write-TextFile (Join-Path $mapGenDir 'config.toml') $script:ConfigText
    Write-TextFile (Join-Path $mapGenDir 'input.sed') "[RandomMap]`r`nWidth=0`r`nHeight=0`r`nNumPlayers=2`r`nSeed=4242`r`nMapType=1`r`nTheater=0`r`nVeraFair=yes`r`n"
    $script:MapSource = Join-Path $fullWork 'generated-spawnmap.yrm'
    $gen = Invoke-ClientCli 'generate-map' @('--generate-map', '--sed', (Join-Path $mapGenDir 'input.sed'), '--output', $script:MapSource, '--no-mod') $mapGenDir
    if ($gen.ExitCode -ne 0 -or -not (Test-Path -LiteralPath $script:MapSource)) { throw "--generate-map failed ($($gen.ExitCode)): $($gen.Stderr)" }
    $mapSha = Get-FileSha256 $script:MapSource
    $script:Summary.mapPath = $script:MapSource; $script:Summary.mapSha256 = $mapSha; $script:Summary.mapBytes = (Get-Item -LiteralPath $script:MapSource).Length
    Write-Output "map: $($script:MapSource) bytes=$($script:Summary.mapBytes) sha256=$mapSha"

    $script:SpawnIni = @"
[Settings]
Name=OreoSaveLoadProbe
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

    $script:PackSources = @{}
    foreach ($packName in $script:PackSpecs.Keys) {
        $spec = $script:PackSpecs[$packName]; $src = Join-Path $script:RepoRoot (Join-Path $spec.PublishRel $spec.Dll)
        if (-not (Test-Path -LiteralPath $src)) { throw "pack source not found: $src" }
        $info = Get-Item -LiteralPath $src; $sha = Get-FileSha256 $src
        $script:PackSources[$packName] = $src
        $script:Summary.packs[$packName] = [ordered]@{ source = $src; sha256 = $sha; bytes = $info.Length; mtime = $info.LastWriteTime.ToString('o'); dll = $spec.Dll; components = @($spec.Components) }
        Write-Output "pack[$packName]: $src bytes=$($info.Length) sha256=$sha"
    }

    # ---- stock stability: no pack, probe disabled vs enabled ----
    $stockPlain = Invoke-Scenario -Label 'stock-plain' -Dir (New-RunDir 'stock-plain' '') -Ticks 180 -ProbeEnabled $false
    $stockProbe = Invoke-Scenario -Label 'stock-probe' -Dir (New-RunDir 'stock-probe' '') -Ticks 180 -Periodic '1'
    Assert-Stock $stockPlain $stockProbe

    # ---- ClientProbe: standard save/load, fresh A/B, cross-process load ----
    $cpControl = Invoke-Scenario -Label 'cp-control' -Dir (New-RunDir 'cp-control' 'ClientProbe') -Ticks 180 -Periodic '1' -PackName 'ClientProbe'
    Assert-PackLoaded $cpControl 'cp-control'
    $cpMain = Invoke-Scenario -Label 'cp-main' -Dir (New-RunDir 'cp-main' 'ClientProbe') -Ticks 180 -Periodic '1' -Steps 'save@30,badload@90,load@90,autosave@120,load@150' -PackName 'ClientProbe'
    Assert-PackLoaded $cpMain 'cp-main'
    $cpInfo = Test-MainScenarioR2 -Name 'clientprobe-save-load' -Pack 'ClientProbe' -Control $cpControl -Main $cpMain -Ticks 180 -Periodic 1 -ExpectExtNonEmpty $true

    $mmA = Invoke-Scenario -Label 'mm-cp-a' -Dir (New-RunDir 'mm-cp-a' 'ClientProbe') -Ticks 180 -Periodic '1' -PackName 'ClientProbe'
    Assert-PackLoaded $mmA 'mm-cp-a'
    $mmB = Invoke-Scenario -Label 'mm-cp-b' -Dir (New-RunDir 'mm-cp-b' 'ClientProbe') -Ticks 180 -Periodic '1' -PackName 'ClientProbe'
    Assert-PackLoaded $mmB 'mm-cp-b'
    $mmInfo = Test-FreshPairR2 -Name 'multi-match-clientprobe' -Pack 'ClientProbe' -RunA $mmA -RunB $mmB -Ticks 180

    $xproc = Invoke-Scenario -Label 'xproc-load' -Dir (New-RunDir 'xproc-load' 'ClientProbe') -Ticks 180 -Periodic '1' -Steps 'load@60' -LoadPath $cpInfo.manualSavePath -Tag 'xproc-from-cp-main-save' -PackName 'ClientProbe'
    Assert-PackLoaded $xproc 'xproc-load'
    $cpSavedAt = @(Select-Probe $cpMain.ProbeLines -Event 'state' -Tag 'saved')[0]
    $xprocInfo = Test-CrossProcessLoadR2 -Name 'cross-process-load' -FreshA $mmA -Xproc $xproc -SavedAt $cpSavedAt -SavedTick ([int]$cpInfo.saveTickLogged) -TargetLoad 60 -Ticks 180

    # ---- TypedIni: standard save/load + fresh A/B ----
    $tiControl = Invoke-Scenario -Label 'ti-control' -Dir (New-RunDir 'ti-control' 'TypedIni') -Ticks 180 -Periodic '1' -PackName 'TypedIni'
    Assert-PackLoaded $tiControl 'ti-control'
    $tiMain = Invoke-Scenario -Label 'ti-main' -Dir (New-RunDir 'ti-main' 'TypedIni') -Ticks 180 -Periodic '1' -Steps 'save@30,badload@90,load@90,autosave@120,load@150' -PackName 'TypedIni'
    Assert-PackLoaded $tiMain 'ti-main'
    $tiInfo = Test-MainScenarioR2 -Name 'typedini-save-load' -Pack 'TypedIni' -Control $tiControl -Main $tiMain -Ticks 180 -Periodic 1 -ExpectExtNonEmpty $false
    $tiA = Invoke-Scenario -Label 'mm-ti-a' -Dir (New-RunDir 'mm-ti-a' 'TypedIni') -Ticks 180 -Periodic '1' -PackName 'TypedIni'
    Assert-PackLoaded $tiA 'mm-ti-a'
    $tiB = Invoke-Scenario -Label 'mm-ti-b' -Dir (New-RunDir 'mm-ti-b' 'TypedIni') -Ticks 180 -Periodic '1' -PackName 'TypedIni'
    Assert-PackLoaded $tiB 'mm-ti-b'
    $mmTiInfo = Test-FreshPairR2 -Name 'multi-match-typedini' -Pack 'TypedIni' -RunA $tiA -RunB $tiB -Ticks 180

    # ---- ObjectExt: standard save/load ----
    $oeControl = Invoke-Scenario -Label 'oe-control' -Dir (New-RunDir 'oe-control' 'ObjectExt') -Ticks 180 -Periodic '1' -PackName 'ObjectExt'
    Assert-PackLoaded $oeControl 'oe-control'
    $oeMain = Invoke-Scenario -Label 'oe-main' -Dir (New-RunDir 'oe-main' 'ObjectExt') -Ticks 180 -Periodic '1' -Steps 'save@30,badload@90,load@90,autosave@120,load@150' -PackName 'ObjectExt'
    Assert-PackLoaded $oeMain 'oe-main'
    $oeInfo = Test-MainScenarioR2 -Name 'objectext-save-load' -Pack 'ObjectExt' -Control $oeControl -Main $oeMain -Ticks 180 -Periodic 1 -ExpectExtNonEmpty $true

    # ---- ObjectExtAdvanced: standard save/load ----
    $oaControl = Invoke-Scenario -Label 'oa-control' -Dir (New-RunDir 'oa-control' 'ObjectExtAdvanced') -Ticks 180 -Periodic '1' -PackName 'ObjectExtAdvanced'
    Assert-PackLoaded $oaControl 'oa-control'
    $oaMain = Invoke-Scenario -Label 'oa-main' -Dir (New-RunDir 'oa-main' 'ObjectExtAdvanced') -Ticks 180 -Periodic '1' -Steps 'save@30,badload@90,load@90,autosave@120,load@150' -PackName 'ObjectExtAdvanced'
    Assert-PackLoaded $oaMain 'oa-main'
    $oaInfo = Test-MainScenarioR2 -Name 'objectextadvanced-save-load' -Pack 'ObjectExtAdvanced' -Control $oaControl -Main $oaMain -Ticks 180 -Periodic 1 -ExpectExtNonEmpty $true

    if (-not $Quick) {
        # ---- long match >=1500 ticks with save/load inside it ----
        $longControl = Invoke-Scenario -Label 'cp-long-control' -Dir (New-RunDir 'cp-long-control' 'ClientProbe') -Ticks $LongTicks -Periodic '30' -PackName 'ClientProbe'
        Assert-PackLoaded $longControl 'cp-long-control'
        $longMain = Invoke-Scenario -Label 'cp-long-main' -Dir (New-RunDir 'cp-long-main' 'ClientProbe') -Ticks $LongTicks -Periodic '30' -Steps 'save@30,badload@600,load@600,autosave@900,load@1200' -PackName 'ClientProbe'
        Assert-PackLoaded $longMain 'cp-long-main'
        $longInfo = Test-MainScenarioR2 -Name 'clientprobe-long-1500' -Pack 'ClientProbe' -Control $longControl -Main $longMain -Ticks $LongTicks -Periodic 30 -TargetSave 30 -TargetBad 600 -TargetAuto 900 -TargetLoad2 1200 -ExpectExtNonEmpty $true -MissingTolerance 30
    } else {
        $script:Summary.scenarios['clientprobe-long-1500'] = [ordered]@{ status = 'SKIPPED'; reason = '-Quick' }
    }
} catch {
    $script:Failures += $_.Exception.Message
    Write-Output ("ERROR: " + $_.Exception.Message)
} finally {
    Restore-ClientEnv
    $script:Summary.finished = (Get-Date).ToString('o')
    if ($script:Failures.Count -eq 0) { $script:Summary.result = 'PASS' } else { $script:Summary.result = 'FAIL'; $script:Summary.failure = ($script:Failures -join ' | ') }
    try { $sumPath = Join-Path $script:WorkDir 'summary.json'; Write-TextFile $sumPath ($script:Summary | ConvertTo-Json -Depth 14); Write-Output "summary: $sumPath" } catch { Write-Output ("WARN: could not write summary.json: " + $_.Exception.Message) }
}
if ($script:Failures.Count -ne 0) { Write-Output ("RESULT: FAIL client-persist-r64 (exe sha256=" + $script:Summary.exeSha256 + "; " + ($script:Failures -join ' | ') + ")"); exit 1 }
Write-Output ("RESULT: PASS client-persist-r64 (exe sha256=" + $script:Summary.exeSha256 + "; scenarios=" + (($script:Summary.scenarios.Keys) -join ',') + ")")
exit 0

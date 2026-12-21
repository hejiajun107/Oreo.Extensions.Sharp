#requires -Version 5.1
<#
.SYNOPSIS
  Round 62 real-client per-value strongly typed INI probe: launches the muted
  hidden real client (-SPAWN -NOAUDIO) with an auto-discovered NativeAOT
  TypedIniClientProbe pack and asserts every typed value from its ra2.log.

.DESCRIPTION
  The probe pack (new Round 62 samples only):
    extensions\samples\TypedIniClientProbe       extension + FrameEnd component
    extensions\samples\Pack.TypedIniClientProbe  NativeAOT runtime

  The component reads [OreoTypeExtension] RealClientTypeExt for the real rules
  [MTNK] section through the Host IniValue callback and logs one structured
  "[TYPEDINI-PROBE] value" line per typed property at frames 1, 60, 120, 180:
  missing-key defaults (int, int?, string[], int[], string[]), authored retail
  overrides (int, bool, bool?, enum, enum?, string, [Flags], string[], int[],
  int?) plus a deliberate fail-closed parse error (Armor=heavy as Int32).
  It is observational: no credits, host writes or save fields.

  The script stages a generated offline skirmish map and player directories
  under -WorkDir, runs a control launch without the Mods folder and two fresh
  launches with the pack auto-discovered from ./Mods/<Mod>/extensions, then
  runs the CLI --replay-verify matrix. Every GUI launch is exactly
  "-SPAWN -NOAUDIO" with VERA20K_SPAWN_HIDDEN_WINDOW=1 and
  VERA20K_SPAWN_LEAVE_AT_FRAME=<Ticks>, and fails closed on any audio marker.

  Usage:
    powershell.exe -NoProfile -ExecutionPolicy Bypass -File I:\vera\typed-ini-client-probe.ps1
    powershell.exe -NoProfile -ExecutionPolicy Bypass -File I:\vera\typed-ini-client-probe.ps1 -Build
  Round 64: the default -WorkDir is artifacts\typedini-r64\work-client. The
  -ExpectedExeSha256 default below is the historical Round 62 pin; pass the
  final reviewed Round 64 exe sha256 explicitly (for example
  -ExpectedExeSha256 <sha256>) so a stale exe fails closed. The probe pack was
  rebuilt for Round 64 from the updated SDK/generator; its register/value
  contract (16 properties, 64 value assertions, 70 normalized lines) is
  unchanged.
#>
[CmdletBinding()]
param(
    [string]$WorkDir = '',
    [int]$Ticks = 180,
    [string]$Ra2Dir = 'I:\Oreo-CnCNet-V2-Fix2-Full-Win64\Oreo\Game\Data',
    [string]$ExePath = '',
    [string]$ExpectedExeSha256 = '6fc4d374fe3be2ae3600cc4744314b350a22d88134055a2d0f00802988bcc235',
    [int]$TimeoutSeconds = 180,
    [switch]$Build
)

$ErrorActionPreference = 'Stop'
$RepoRoot = $PSScriptRoot
if ([string]::IsNullOrEmpty($RepoRoot)) { $RepoRoot = Split-Path -Parent $MyInvocation.MyCommand.Path }
if ([string]::IsNullOrEmpty($ExePath)) { $ExePath = Join-Path $RepoRoot 'Oreo\target\debug\vera20k.exe' }
if ([string]::IsNullOrEmpty($WorkDir)) { $WorkDir = Join-Path $RepoRoot 'artifacts\typedini-r64\work-client' }
if (-not [IO.Path]::IsPathRooted($WorkDir)) { $WorkDir = Join-Path (Get-Location).Path $WorkDir }
$WorkDir = [IO.Path]::GetFullPath($WorkDir)
if ($Ticks -lt 180) { throw '-Ticks must be at least 180 so the frame 180 summary is emitted' }
if ($TimeoutSeconds -lt 10) { throw '-TimeoutSeconds must be at least 10' }

$packProjectRel = 'extensions\samples\Pack.TypedIniClientProbe\Pack.TypedIniClientProbe.csproj'
$packOutputRel = 'extensions\samples\Pack.TypedIniClientProbe\bin\Release\net10.0\win-x64\publish'
$packDllName = 'OreoPack.TypedIniClientProbe.dll'
$modName = 'TypedIniClientProbe'
$manifestId = 'com.example.oreo-samples.typedini.clientprobe'
$componentId = 'demo.typedini.clientprobe'
$loadedLine = 'loaded oreo-pack:OreoPack.TypedIniClientProbe 0.1.0 (abi 1.0, backend 1, components demo.typedini.clientprobe@1.0.0#1)'
$marker = '[TYPEDINI-PROBE]'

$utf8 = New-Object System.Text.UTF8Encoding($false)
$envNames = @('VERA20K_SPAWN_HIDDEN_WINDOW', 'VERA20K_SPAWN_LEAVE_AT_FRAME', 'OREO_NATIVE_EXTENSIONS',
    'OREO_NATIVE_EXTENSIONS_MANIFEST', 'OREO_NATIVE_EXTENSIONS_MODS_DIR', 'OREO_EXT_BACKEND',
    'OREO_CORECLR_PACK', 'OREO_CORECLR_RUNTIMECONFIG', 'OREO_HOSTFXR')
$savedEnv = @{}
foreach ($name in $envNames) { $savedEnv[$name] = [Environment]::GetEnvironmentVariable($name, 'Process') }

function Write-TextFile([string]$Path, [string]$Text) {
    [IO.File]::WriteAllText($Path, $Text, $utf8)
}
function Get-FileSha256([string]$Path) {
    return (Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash.ToLowerInvariant()
}
function Get-TextSha256([string]$Text) {
    $sha = [Security.Cryptography.SHA256]::Create()
    try {
        return ([BitConverter]::ToString($sha.ComputeHash($utf8.GetBytes($Text)))).Replace('-', '').ToLowerInvariant()
    } finally { $sha.Dispose() }
}
function Quote-Arg([string]$Arg) {
    if ($Arg.Length -eq 0) { return '""' }
    if ($Arg -notmatch '[\s"]') { return $Arg }
    $s = $Arg -replace '(\\*)"', '$1$1\"'
    $s = $s -replace '(\\+)$', '$1$1'
    return '"' + $s + '"'
}
function Assert-True([bool]$Condition, [string]$Message) {
    if (-not $Condition) { throw $Message }
}

function Invoke-ClientCli([string]$Label, [string[]]$ClientArgs, [string]$WorkingDir) {
    $outPath = Join-Path $cliDir ($Label + '.stdout.txt')
    $errPath = Join-Path $cliDir ($Label + '.stderr.txt')
    $argLine = ($ClientArgs | ForEach-Object { Quote-Arg $_ }) -join ' '
    $sw = [Diagnostics.Stopwatch]::StartNew()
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
    if (-not $proc.WaitForExit(120000)) {
        try { Stop-Process -Id $proc.Id -Force -ErrorAction SilentlyContinue } catch { }
        throw "CLI '$Label' timed out"
    }
    $sw.Stop()
    Write-TextFile $outPath $stdout
    Write-TextFile $errPath $stderr
    return [pscustomobject]@{ Label = $Label; ExitCode = $proc.ExitCode; Stdout = $stdout.Trim(); Stderr = $stderr.Trim(); Seconds = [math]::Round($sw.Elapsed.TotalSeconds, 2) }
}

function Invoke-ClientGame([string]$Dir, [string]$Label) {
    $outPath = Join-Path $runDir ($Label + '.stdout.txt')
    $errPath = Join-Path $runDir ($Label + '.stderr.txt')
    $sw = [Diagnostics.Stopwatch]::StartNew()
    $psi = New-Object System.Diagnostics.ProcessStartInfo
    $psi.FileName = $ExePath
    # Muted hidden automated launch: never initialize audio (Round 60+ hard rule).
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
        try { Stop-Process -Id $pidStarted -Force -ErrorAction SilentlyContinue } catch { }
        try { [void]$proc.WaitForExit(5000) } catch { }
    }
    $sw.Stop()
    $stdout = $proc.StandardOutput.ReadToEnd()
    $stderr = $proc.StandardError.ReadToEnd()
    Write-TextFile $outPath $stdout
    Write-TextFile $errPath $stderr
    return [pscustomobject]@{ Label = $Label; Pid = $pidStarted; Exited = $exited; ExitCode = $code; TimedOut = (-not $exited); Seconds = [math]::Round($sw.Elapsed.TotalSeconds, 1); Stderr = $stderr }
}

function Read-GameEvidence([string]$Dir, [string]$Label, $Run) {
    Write-Output "[$Label] pid=$($Run.Pid) exited=$($Run.Exited) exit_code=$($Run.ExitCode) elapsed=$($Run.Seconds)s"
    if (-not $Run.Exited) { throw "[$Label] real client did not exit within $TimeoutSeconds s and was stopped" }
    if ($Run.ExitCode -ne 0) { throw "[$Label] real client exit code $($Run.ExitCode) (expected 0)" }
    $logPath = Join-Path $Dir 'logs\ra2.log'
    if (-not (Test-Path -LiteralPath $logPath)) { throw "[$Label] missing client log $logPath" }
    $log = [IO.File]::ReadAllText($logPath)
    foreach ($audioMarker in @('AudioIndex: loaded', 'SFX output buffer:', 'Music track not found:')) {
        if ($log.Contains($audioMarker)) { throw "[$Label] audio output was initialized during muted headless run (missing -NOAUDIO?): $audioMarker" }
    }
    foreach ($required in @('GPU initialized:', 'CnCNet offline skirmish:', 'VERA20k shut down cleanly')) {
        if (-not $log.Contains($required)) { throw "[$Label] client log is missing expected lifecycle marker: $required" }
    }
    $resultPath = Join-Path $Dir 'spawn_result.json'
    if (-not (Test-Path -LiteralPath $resultPath)) { throw "[$Label] missing spawn_result.json" }
    $result = [IO.File]::ReadAllText($resultPath) | ConvertFrom-Json
    if ($result.result -ne 'quit' -or [int]$result.frames -ne $Ticks) { throw "[$Label] did not complete the bounded match: result=$($result.result) frames=$($result.frames)" }
    $replay = Get-ChildItem -LiteralPath (Join-Path $Dir 'replays') -Filter 'replay_tick*.json' | Sort-Object LastWriteTime -Descending | Select-Object -First 1
    if ($null -eq $replay) { throw "[$Label] no diagnostic replay was written" }
    $raw = [IO.File]::ReadAllText($replay.FullName)
    $ending = [regex]::Match($raw, '"ending"\s*:\s*\{\s*"state_hash"\s*:\s*(\d+)')
    if (-not $ending.Success) { throw "[$Label] replay has no numeric ending.state_hash" }
    $tickMatches = [regex]::Matches($raw, '"tick"\s*:\s*(\d+)')
    if ($tickMatches.Count -lt 1) { throw "[$Label] replay has no ticks" }
    $lastTick = [int]$tickMatches[$tickMatches.Count - 1].Groups[1].Value
    if ($lastTick -ne $Ticks) { throw "[$Label] replay last tick $lastTick differs from $Ticks" }
    return [pscustomobject]@{
        Label = $Label; Log = $log; LogPath = $logPath; LogBytes = ([IO.FileInfo]$logPath).Length; ExitCode = $Run.ExitCode
        Seconds = $Run.Seconds; ReplayPath = $replay.FullName; ReplayName = $replay.Name; ReplayBytes = $replay.Length
        ReplaySha256 = Get-FileSha256 $replay.FullName; FinalStateHash = [string]$ending.Groups[1].Value; LastTick = $lastTick; RawReplay = $raw
    }
}

function Get-ProbeLines([string]$Log) {
    $out = @()
    foreach ($line in ($Log -split "\r?\n")) {
        $idx = $line.IndexOf($marker)
        if ($idx -ge 0) { $out += $line.Substring($idx) }
    }
    return $out
}

function Set-VerifyEnv([bool]$WithExtension) {
    foreach ($name in @('OREO_NATIVE_EXTENSIONS', 'OREO_NATIVE_EXTENSIONS_MANIFEST', 'OREO_NATIVE_EXTENSIONS_MODS_DIR', 'OREO_EXT_BACKEND', 'OREO_CORECLR_PACK', 'OREO_CORECLR_RUNTIMECONFIG', 'OREO_HOSTFXR')) {
        [Environment]::SetEnvironmentVariable($name, $null, 'Process')
    }
    if ($WithExtension) { [Environment]::SetEnvironmentVariable('OREO_NATIVE_EXTENSIONS', $installedDll, 'Process') }
}

$finalSummary = [ordered]@{ started = (Get-Date).ToString('o'); ticks = $Ticks; checks = @() }
$exitCode = 0
try {
    if (-not (Test-Path -LiteralPath $ExePath)) { throw "real client executable not found: $ExePath" }
    if (-not (Test-Path -LiteralPath (Join-Path $Ra2Dir 'ra2md.mix'))) { throw "retail Data directory not found or missing ra2md.mix: $Ra2Dir" }
    if ($Build) {
        Write-Output "--- building $packProjectRel (-Build) ---"
        & dotnet publish (Join-Path $RepoRoot $packProjectRel) -c Release -r win-x64 --nologo
        if ($LASTEXITCODE -ne 0) { throw "pack publish failed ($LASTEXITCODE)" }
    }
    $packOutput = Join-Path $RepoRoot $packOutputRel
    $packSource = Join-Path $packOutput $packDllName
    if (-not (Test-Path -LiteralPath $packSource)) { throw "pack output not found: $packSource (build it or pass -Build)" }
    $ExePath = (Resolve-Path -LiteralPath $ExePath).Path
    $Ra2Dir = (Resolve-Path -LiteralPath $Ra2Dir).Path
    $exeInfo = Get-Item -LiteralPath $ExePath
    $exeSha = Get-FileSha256 $ExePath
    Write-Output "== real client per-value typed INI probe: ticks=$Ticks =="
    Write-Output "client: $ExePath bytes=$($exeInfo.Length) mtime=$($exeInfo.LastWriteTime.ToString('o')) sha256=$exeSha"
    if (-not [string]::IsNullOrEmpty($ExpectedExeSha256) -and $exeSha -ne $ExpectedExeSha256.ToLowerInvariant()) {
        throw "real client exe sha256 $exeSha is not the pinned $($ExpectedExeSha256.ToLowerInvariant()) (pass -ExpectedExeSha256 <newhash> for a reviewed newer exe)"
    }
    $packSha = Get-FileSha256 $packSource
    Write-Output "pack: $packSource bytes=$((Get-Item -LiteralPath $packSource).Length) sha256=$packSha"
    $finalSummary['exePath'] = $ExePath; $finalSummary['exeSha256'] = $exeSha; $finalSummary['exeBytes'] = $exeInfo.Length; $finalSummary['exeMtime'] = $exeInfo.LastWriteTime.ToString('o')
    $finalSummary['packSource'] = $packSource; $finalSummary['packSourceSha256'] = $packSha; $finalSummary['packSourceBytes'] = (Get-Item -LiteralPath $packSource).Length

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
Name=OreoTypedIniClientProbe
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
    Write-TextFile (Join-Path $mapGenDir 'config.toml') $configText
    $sed = "[RandomMap]`r`nWidth=0`r`nHeight=0`r`nNumPlayers=2`r`nSeed=4242`r`nMapType=1`r`nTheater=0`r`nVeraFair=yes`r`n"
    Write-TextFile (Join-Path $mapGenDir 'input.sed') $sed
    $mapSource = Join-Path $WorkDir 'generated-spawnmap.yrm'
    if (Test-Path -LiteralPath $mapSource) { Remove-Item -LiteralPath $mapSource -Force }
    $gen = Invoke-ClientCli 'generate-map' @('--generate-map', '--sed', (Join-Path $mapGenDir 'input.sed'), '--output', $mapSource, '--no-mod') $mapGenDir
    if ($gen.ExitCode -ne 0 -or -not (Test-Path -LiteralPath $mapSource)) { throw "--generate-map failed ($($gen.ExitCode)): $($gen.Stderr)" }
    $mapSha = Get-FileSha256 $mapSource
    Write-Output "map: $mapSource bytes=$((Get-Item -LiteralPath $mapSource).Length) sha256=$mapSha"
    $finalSummary['mapSha256'] = $mapSha

    foreach ($dir in @($controlDir, $modDir, $mod2Dir)) {
        New-Item -ItemType Directory -Force -Path $dir | Out-Null
        Write-TextFile (Join-Path $dir 'config.toml') $configText
        Write-TextFile (Join-Path $dir 'VERA.INI') "[Intro]`r`nPlay=no`r`n"
        Write-TextFile (Join-Path $dir 'spawn.ini') $spawnIni
        Copy-Item -LiteralPath $mapSource -Destination (Join-Path $dir 'spawnmap.map') -Force
    }

    # Install the probe pack under <playerdir>/Mods/<Mod>/extensions for auto-discovery.
    $componentRows = @([ordered]@{ id = $componentId; version = '1.0.0'; schema = 1 })
    $extDir = Join-Path $modDir ('Mods\' + $modName + '\extensions')
    New-Item -ItemType Directory -Force -Path $extDir | Out-Null
    $installedDll = Join-Path $extDir $packDllName
    Copy-Item -LiteralPath $packSource -Destination $installedDll -Force
    $installedSha = Get-FileSha256 $installedDll
    $manifest = [ordered]@{
        schema = 1; id = $manifestId; name = 'Oreo real-client per-value typed INI probe (NativeAOT pack)'; version = '0.1.0'
        components = $componentRows
        runtimes = @([ordered]@{ kind = 'nativeaot-pack'; path = $packDllName; components = $componentRows; sha256 = $installedSha })
        trust = 'trusted'; permissions = @()
    }
    $manifestPath = Join-Path $extDir 'manifest.json'
    Write-TextFile $manifestPath ($manifest | ConvertTo-Json -Depth 8)
    $manifestSha = Get-FileSha256 $manifestPath
    $hashEvidenceLine = 'manifest sha256 verified for Mods\' + $modName + '\extensions\' + $packDllName + ': ' + $installedSha
    $ext2Dir = Join-Path $mod2Dir ('Mods\' + $modName + '\extensions')
    New-Item -ItemType Directory -Force -Path (Split-Path -Parent $ext2Dir) | Out-Null
    Copy-Item -LiteralPath $extDir -Destination $ext2Dir -Recurse -Force
    Write-Output "installed pack: $installedDll sha256=$installedSha manifest sha256=$manifestSha"
    $finalSummary['installedDll'] = $installedDll; $finalSummary['installedDllSha256'] = $installedSha; $finalSummary['manifestSha256'] = $manifestSha
    $finalSummary['hashEvidenceLine'] = $hashEvidenceLine

    # Real GUI launches: hidden, muted, auto-leave at Ticks, auto-discovery only.
    [Environment]::SetEnvironmentVariable('VERA20K_SPAWN_HIDDEN_WINDOW', '1', 'Process')
    [Environment]::SetEnvironmentVariable('VERA20K_SPAWN_LEAVE_AT_FRAME', [string]$Ticks, 'Process')
    foreach ($name in @('OREO_NATIVE_EXTENSIONS', 'OREO_NATIVE_EXTENSIONS_MANIFEST', 'OREO_NATIVE_EXTENSIONS_MODS_DIR', 'OREO_EXT_BACKEND', 'OREO_CORECLR_PACK', 'OREO_CORECLR_RUNTIMECONFIG', 'OREO_HOSTFXR')) {
        [Environment]::SetEnvironmentVariable($name, $null, 'Process')
    }
    Write-Output "--- real GUI client: -SPAWN -NOAUDIO hidden auto-leave@$Ticks (control, mod, mod2) ---"
    $control = Read-GameEvidence $controlDir 'control' (Invoke-ClientGame $controlDir 'control')
    Write-Output "control: final_state_hash=$($control.FinalStateHash) log_bytes=$($control.LogBytes)"
    if ($control.Log -match 'oreo_ext|loaded oreo-pack|native extension manifest|\[TYPEDINI-PROBE\]') { throw 'control log unexpectedly mentions extension loading or typed probe lines' }
    $controlLines = Get-ProbeLines $control.Log
    if ($controlLines.Count -ne 0) { throw "control without pack emitted $($controlLines.Count) typed probe lines" }

    $mod = Read-GameEvidence $modDir 'mod' (Invoke-ClientGame $modDir 'mod')
    Write-Output "mod: final_state_hash=$($mod.FinalStateHash) log_bytes=$($mod.LogBytes)"
    $mod2 = Read-GameEvidence $mod2Dir 'mod2' (Invoke-ClientGame $mod2Dir 'mod2')
    Write-Output "mod2: final_state_hash=$($mod2.FinalStateHash) log_bytes=$($mod2.LogBytes)"

    foreach ($evidence in @($mod, $mod2)) {
        if ($evidence.Log -match 'ERROR\s+oreo_ext') { throw "[$($evidence.Label)] oreo_ext reported an error in the probe run" }
        if (-not $evidence.Log.Contains($hashEvidenceLine)) { throw "[$($evidence.Label)] log is missing manifest sha256 evidence line" }
        if (-not $evidence.Log.Contains($loadedLine)) { throw "[$($evidence.Label)] log is missing loaded pack line: $loadedLine" }
    }
    if ($mod.FinalStateHash -ne $mod2.FinalStateHash) { throw "probe pack final state hash is not repeatable: $($mod.FinalStateHash) vs $($mod2.FinalStateHash)" }
    if ($mod.LastTick -ne $Ticks -or $mod2.LastTick -ne $Ticks) { throw 'probe replay last tick differs from Ticks' }

    $probe = @(Get-ProbeLines $mod.Log)
    $probe2 = @(Get-ProbeLines $mod2.Log)
    Write-Output "PASS load: auto-discovered manifest verified and runtime loaded in both fresh launches; typed probe lines run1=$($probe.Count) run2=$($probe2.Count); control typed lines=0"
    if ($probe.Count -ne $probe2.Count) { throw "probe transcript length differs between fresh runs ($($probe.Count) vs $($probe2.Count))" }
    for ($i = 0; $i -lt $probe.Count; $i++) {
        if ($probe[$i] -ne $probe2[$i]) { throw "probe transcript differs at line $($i + 1): run1='$($probe[$i])' run2='$($probe2[$i])'" }
    }
    $transcript = ($probe -join "`n")
    $transcriptSha = Get-TextSha256 $transcript
    Write-Output "PASS deterministic: $($probe.Count) normalized probe lines byte-identical across two fresh launches; sha256=$transcriptSha"

    # ---------- parse register / value / expected-error / summary lines ----------
    $rxRegister = '^\[TYPEDINI-PROBE\] register component=demo\.typedini\.clientprobe type=RealClientTypeExt mtnk_hash=0x(?<hash>[0-9a-f]{16}) properties=(?<n>\d+) invalid_probe=InvalidValueProbeExt\.Armor$'
    $rxValue = '^\[TYPEDINI-PROBE\] value frame=(?<frame>\d+) type=RealClientTypeExt property=(?<property>\w+) kind=(?<kind>[\w?-]+) expected=\[(?<expected>.*?)\] actual=\[(?<actual>.*?)\] ok=(?<ok>true|false)$'
    $rxExpectedError = '^\[TYPEDINI-PROBE\] expected-error frame=(?<frame>\d+) extension=InvalidValueProbeExt property=Armor key=\[Armor\] raw=\[heavy\] reason=\[(?<reason>[^\]]*)\] repeat_same=(?<repeat>true|false) ok=(?<ok>true|false)$'
    $rxSummary = '^\[TYPEDINI-PROBE\] summary frame=(?<frame>\d+) observed_frames=(?<frames>\d+) value_checks=(?<checks>\d+) value_failures=(?<failures>\d+) cache_identity_ok=(?<identity>true|false) invalid_reads=(?<invalid>\d+) invalid_ok=(?<invalidok>true|false)$'
    $rxControl = '^\[TYPEDINI-PROBE\] control '

    $expectedValues = [ordered]@{
        AuraRange = @('int', '5'); Strength = @('int', '300'); Sight = @('int', '8')
        Crusher = @('bool', 'true'); Accelerates = @('bool', 'false'); ImmuneToVeins = @('nullable-bool', 'true')
        MovementZone = @('enum', 'Normal'); VehicleCategory = @('nullable-enum', 'AFV')
        Name = @('string', 'Grizzly Battle Tank'); VeteranAbilities = @('flags', '15')
        Owners = @('string-array', 'British|French|Germans|Americans|Alliance'); AuraTags = @('string-array', 'alpha|beta')
        Costs = @('int-array', '700'); AuraLevels = @('int-array', '(empty)')
        AuraShield = @('nullable-int', 'null'); TechLevel = @('nullable-int', '2')
    }
    $logFrames = @(1, 60, 120, 180)
    $registers = @(); $values = @{}; $expectedErrors = @(); $summaries = @(); $unparsed = @()
    foreach ($line in $probe) {
        $m = [regex]::Match($line, $rxRegister)
        if ($m.Success) { $registers += [pscustomobject]@{ Line = $line; Hash = $m.Groups['hash'].Value; Properties = [int]$m.Groups['n'].Value }; continue }
        $m = [regex]::Match($line, $rxValue)
        if ($m.Success) {
            $frame = [int]$m.Groups['frame'].Value; $prop = $m.Groups['property'].Value
            if (-not $values.ContainsKey($frame)) { $values[$frame] = @{} }
            if ($values[$frame].ContainsKey($prop)) { throw "duplicate value line at frame $frame for $prop" }
            $values[$frame][$prop] = [pscustomobject]@{ Kind = $m.Groups['kind'].Value; Expected = $m.Groups['expected'].Value; Actual = $m.Groups['actual'].Value; Ok = $m.Groups['ok'].Value; Line = $line }
            continue
        }
        $m = [regex]::Match($line, $rxExpectedError)
        if ($m.Success) { $expectedErrors += [pscustomobject]@{ Frame = [int]$m.Groups['frame'].Value; Reason = $m.Groups['reason'].Value; Repeat = $m.Groups['repeat'].Value; Ok = $m.Groups['ok'].Value; Line = $line }; continue }
        $m = [regex]::Match($line, $rxSummary)
        if ($m.Success) { $summaries += [pscustomobject]@{ Line = $line; Frame = [int]$m.Groups['frame'].Value; FramesObserved = [int]$m.Groups['frames'].Value; Checks = [int]$m.Groups['checks'].Value; Failures = [int]$m.Groups['failures'].Value; Identity = $m.Groups['identity'].Value; InvalidReads = [int]$m.Groups['invalid'].Value; InvalidOk = $m.Groups['invalidok'].Value }; continue }
        $unparsed += $line
    }
    if ($unparsed.Count -ne 0) { throw ("unrecognized [TYPEDINI-PROBE] lines: " + ($unparsed -join ' | ')) }
    if ($registers.Count -ne 1) { throw "expected exactly one register line, found $($registers.Count)" }
    if ($registers[0].Hash -ne 'ef1b93af2dc8a34f' -or $registers[0].Properties -ne 16) { throw "register line unexpected: $($registers[0].Line)" }

    $valueRows = @()
    foreach ($frame in $logFrames) {
        if (-not $values.ContainsKey($frame)) { throw "missing typed value lines for frame $frame" }
        $frameValues = $values[$frame]
        if ($frameValues.Count -ne $expectedValues.Count) { throw "frame $frame has $($frameValues.Count) value lines, expected $($expectedValues.Count)" }
        foreach ($prop in $expectedValues.Keys) {
            if (-not $frameValues.ContainsKey($prop)) { throw "frame $frame is missing value line for $prop" }
            $row = $frameValues[$prop]
            $expKind = $expectedValues[$prop][0]; $expValue = $expectedValues[$prop][1]
            if ($row.Kind -ne $expKind) { throw "frame $frame property $prop kind '$($row.Kind)' != expected '$expKind'" }
            if ($row.Expected -ne $expValue) { throw "frame $frame property $prop expected field '$($row.Expected)' != script expectation '$expValue'" }
            if ($row.Actual -ne $expValue) { throw "REAL CLIENT VALUE MISMATCH frame $frame property ${prop}: actual '$($row.Actual)' != expected '$expValue' (line: $($row.Line))" }
            if ($row.Ok -ne 'true') { throw "frame $frame property $prop reported ok=$($row.Ok)" }
            $valueRows += [ordered]@{ frame = $frame; property = $prop; kind = $row.Kind; expected = $row.Expected; actual = $row.Actual; ok = $row.Ok }
        }
    }
    Write-Output "PASS per-value typed reads: $($valueRows.Count) value assertions over frames $($logFrames -join ',') (16 properties x 4 frames); real-client int/bool/bool?/enum/enum?/string/[Flags]/string[]/int[]/int? (missing defaults + authored retail overrides) all matched authoritative typed values"

    $expectedErrFrames = @($expectedErrors | ForEach-Object { $_.Frame })
    if ($expectedErrors.Count -ne 4 -or (($expectedErrFrames -join ',') -ne '1,60,120,180')) { throw "expected 4 fail-closed error lines at frames 1,60,120,180, found $($expectedErrors.Count): $($expectedErrFrames -join ',')" }
    foreach ($e in $expectedErrors) {
        if ($e.Reason -ne 'expected a decimal Int32 (invariant culture)' -or $e.Repeat -ne 'true' -or $e.Ok -ne 'true') { throw "unexpected expected-error line: $($e.Line)" }
    }
    Write-Output "PASS fail-closed: retail MTNK Armor=heavy read as Int32 threw identical deterministic OreoTypeExtensionException at frames 1,60,120,180 (reason='expected a decimal Int32 (invariant culture)'; no default fallback)"

    if ($summaries.Count -ne 1 -or $summaries[0].Frame -ne 180) { throw "expected exactly one summary line at frame 180, found $($summaries.Count)" }
    $sum = $summaries[0]
    if ($sum.FramesObserved -ne 180 -or $sum.Checks -ne 64 -or $sum.Failures -ne 0 -or $sum.Identity -ne 'true' -or $sum.InvalidReads -ne 180 -or $sum.InvalidOk -ne 'true') { throw "summary line unexpected: $($sum.Line)" }
    Write-Output "PASS cache+repeat: $($sum.Line)"
    Write-Output "PASS summary counters: observed_frames=180 cache_identity_ok=true value_checks=64 value_failures=0 invalid_reads=180 invalid_ok=true"

    # ---------- CLI --replay-verify matrix ----------
    Write-Output "--- CLI --replay-verify matrix ---"
    $verifyResults = [ordered]@{}
    function Invoke-VerifyCase([string]$Label, [string]$ReplayPath, [bool]$WithExtension, [int]$ExpectExit, [string]$ExpectHash) {
        Set-VerifyEnv $WithExtension
        $res = Invoke-ClientCli $Label @('--replay-verify', $ReplayPath, '--ra2-dir', $Ra2Dir) $WorkDir
        $hash = ''
        if ($res.ExitCode -eq 0) {
            $m = [regex]::Match($res.Stdout, '"final_state_hash"\s*:\s*(\d+)')
            if ($m.Success) { $hash = $m.Groups[1].Value }
        }
        $shown = if ($res.ExitCode -eq 0) { "final_state_hash=$hash" } else { "stderr=$($res.Stderr)" }
        Write-Host "[$Label] exit=$($res.ExitCode) elapsed=$($res.Seconds)s $shown"
        if ($res.ExitCode -ne $ExpectExit) { throw "[$Label] replay-verify exit $($res.ExitCode), expected $ExpectExit ($shown)" }
        if ($ExpectExit -eq 0) {
            if ($hash -ne $ExpectHash) { throw "[$Label] replay-verify hash $hash != recorded $ExpectHash" }
        } elseif ($res.Stderr -notmatch 'differs|mismatch') { throw "[$Label] replay-verify failed for an unexpected reason: $($res.Stderr)" }
        $verifyResults[$Label] = [ordered]@{ withExtension = $WithExtension; exit = $res.ExitCode; final_state_hash = $hash; stderr = $res.Stderr; seconds = $res.Seconds }
        return $res
    }
    $hashChangedByPack = ($mod.FinalStateHash -ne $control.FinalStateHash)
    [void](Invoke-VerifyCase 'control-noext' $control.ReplayPath $false 0 $control.FinalStateHash)
    [void](Invoke-VerifyCase 'control-with-ext' $control.ReplayPath $true $(if ($hashChangedByPack) { 1 } else { 0 }) $(if ($hashChangedByPack) { '' } else { $control.FinalStateHash }))
    [void](Invoke-VerifyCase 'mod-with-ext' $mod.ReplayPath $true 0 $mod.FinalStateHash)
    [void](Invoke-VerifyCase 'mod-noext' $mod.ReplayPath $false $(if ($hashChangedByPack) { 1 } else { 0 }) $(if ($hashChangedByPack) { '' } else { $mod.FinalStateHash }))
    [void](Invoke-VerifyCase 'mod2-with-ext' $mod2.ReplayPath $true 0 $mod2.FinalStateHash)
    $replayMode = if ($hashChangedByPack) { 'pack-changes-state-hash: cross pack replays rejected' } else { 'observational: state hash equal to control, so replay-verify cannot distinguish pack presence; matching replays pass with and without pack' }
    Write-Output "PASS replay-verify matrix: control+mod replays reproduce recorded hash; $replayMode"

    $finalSummary['ok'] = $true
    $finalSummary['transcript'] = [ordered]@{ lines = $probe.Count; sha256 = $transcriptSha; byteIdenticalAcrossTwoRuns = $true; repeatedTypedLines = 0 }
    $finalSummary['control'] = [ordered]@{ finalStateHash = $control.FinalStateHash; logBytes = $control.LogBytes; typedLines = 0; seconds = $control.Seconds; replay = $control.ReplayName; replayBytes = $control.ReplayBytes; replaySha256 = $control.ReplaySha256 }
    $finalSummary['mod'] = [ordered]@{ finalStateHash = $mod.FinalStateHash; logBytes = $mod.LogBytes; typedLines = $probe.Count; seconds = $mod.Seconds; replay = $mod.ReplayName; replayBytes = $mod.ReplayBytes; replaySha256 = $mod.ReplaySha256; loadedLine = $loadedLine }
    $finalSummary['mod2'] = [ordered]@{ finalStateHash = $mod2.FinalStateHash; logBytes = $mod2.LogBytes; typedLines = $probe2.Count; seconds = $mod2.Seconds; replay = $mod2.ReplayName; replayBytes = $mod2.ReplayBytes; replaySha256 = $mod2.ReplaySha256 }
    $finalSummary['hashChangedByProbePack'] = $hashChangedByPack
    $finalSummary['values'] = $valueRows
    $finalSummary['expectedErrors'] = @($expectedErrors | ForEach-Object { [ordered]@{ frame = $_.Frame; reason = $_.Reason; repeatSame = $_.Repeat; ok = $_.Ok } })
    $finalSummary['summaryLine'] = $sum.Line
    $finalSummary['replayVerify'] = $verifyResults
    $finalSummary['workDir'] = $WorkDir
    Write-Output "PASS observability: control typed lines=0; probe pack typed lines=$($probe.Count); final_state_hash control=$($control.FinalStateHash) mod=$($mod.FinalStateHash) mod2=$($mod2.FinalStateHash); hashChangedByProbePack=$hashChangedByPack"
    Write-Output "RESULT: PASS real client per-value typed INI probe (ticks=$Ticks)"
} catch {
    $exitCode = 1
    $finalSummary['ok'] = $false
    $finalSummary['error'] = $_.Exception.Message
    Write-Output "RESULT: FAIL $($_.Exception.Message)"
} finally {
    foreach ($name in $envNames) {
        $prior = $savedEnv[$name]
        if ($null -eq $prior) { [Environment]::SetEnvironmentVariable($name, $null, 'Process') } else { [Environment]::SetEnvironmentVariable($name, $prior, 'Process') }
    }
    if (-not [string]::IsNullOrEmpty($WorkDir) -and (Test-Path -LiteralPath $WorkDir)) {
        try { Write-TextFile (Join-Path $WorkDir 'summary.json') ($finalSummary | ConvertTo-Json -Depth 14) } catch { }
    }
}
exit $exitCode

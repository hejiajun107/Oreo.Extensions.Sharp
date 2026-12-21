#requires -Version 5.1
<#
.SYNOPSIS
  Round 71 (G validation; first written Round 65, extended R66/R71) D6
  strict-integrity real-client E2E on the frozen muted client (exe G):
  positive strict CoreCLR loads,
  fail-closed tamper/missing controls, legacy manifest compatibility, the
  Round 66/71 explicit entry teardown lines, and foreground-change retry.

.DESCRIPTION
  Every GUI launch is exactly `vera20k.exe -SPAWN -NOAUDIO` in its own private
  working directory below -WorkDir, with VERA20K_SPAWN_HIDDEN_WINDOW=1 and
  VERA20K_SPAWN_LEAVE_AT_FRAME=180.  Audio output is fail-closed: the log,
  stdout and stderr must never contain an audio-backend marker.

  The script only writes below -WorkDir / -EvidenceDir.  It never edits the
  checkout sources, never commits and is Windows PowerShell 5.1 compatible.

  Cases (each a fresh launch):
    control                       stock client, no pack; baseline hash
    strict-overlay                CoreCLR UiOverlay pack under
                                  "integrity":"strict" with the complete
                                  closure: bridge + pack + effective
                                  runtimeconfig + deps.json + every runtime
                                  assembly listed by deps.json.  Directed
                                  PostMessageW messages to this process's own
                                  hidden HWND (helper client-ui-os-input-helper
                                  .ps1; no CUA/foreground/global input) hover
                                  and click the overlay toggle; the C# pack
                                  must apply/draw the toggled picture and
                                  consume Tab/Escape; replay-verify must pass
                                  only with the pack.
    strict-objectext-advanced     CoreCLR ObjectExtAdvanced pack under strict
                                  closure; C# ANIM/ADV/ALPHA/SURVIVOR hook
                                  callbacks must execute, final hash differs
                                  from control, replay-verify passes only
                                  with the pack.
    legacy-overlay                same UiOverlay files with the historical
                                  manifest (bridge+pack hashes, no integrity
                                  policy): must still load with the historical
                                  "2 artifact(s) (bridge + all packs)" line and
                                  behave exactly like the strict run.
    strict-tamper-runtimeconfig   strict manifest computed from pristine files,
                                  then the installed runtimeconfig.json is
                                  modified: hash mismatch before load, runtime
                                  skipped, diagnostic logged, no C#/overlay
                                  trace, stock final hash, clean exit.
    strict-tamper-dependency      same, but the deps-listed managed assembly
                                  UiOverlayDemo.dll is modified: mismatch at
                                  that artifact, runtime skipped.
    strict-missing-hash           strict manifest with the runtimeconfig hash
                                  entry removed: manifest preflight rejects the
                                  incomplete closure before any DLL load.
    strict-missing-dependency     strict manifest computed while the deps-listed
                                  UiOverlayDemo.dll exists, then the file is
                                  deleted: strict closure discovery fails before
                                  any DLL load.

.EXAMPLE
  powershell.exe -NoProfile -ExecutionPolicy Bypass -File I:\vera\client-d6-strict-e2e.ps1 -WorkDir I:\vera\artifacts\round71\d6-strict-G\work -EvidenceDir I:\vera\artifacts\round71\d6-strict-G -ExePath I:\vera\Oreo\target\debug\vera20k.exe -ExpectedExeSha256 09d11c8d76189f1c4a0f3c9c957083a4f7627601605a6c05f8c6998ea6ea2f13
#>
[CmdletBinding()]
param(
    [string]$WorkDir = '',
    [string]$EvidenceDir = '',
    [string]$ExePath = '',
    [string]$Ra2Dir = 'I:\Oreo-CnCNet-V2-Fix2-Full-Win64\Oreo\Game\Data',
    [int]$Ticks = 180,
    [int]$TimeoutSeconds = 180,
    [int]$StartupTimeoutSeconds = 100,
    [int]$ExclusiveWaitSeconds = 150,
    [int]$ExclusiveQuietMs = 3000,
    [int]$ForegroundAttempts = 3,
    # Round 71 exe G (R66 exe E was 55faf7ea…d0afd; R65 exe D was ee5a38aa…d664f2).
    [string]$ExpectedExeSha256 = '09d11c8d76189f1c4a0f3c9c957083a4f7627601605a6c05f8c6998ea6ea2f13',
    [string]$ExpectedBridgeSha256 = '885f740a3d9f11c9b3c5bd5b55c477979fee0a0a1d19e10b64fcd81c4c8780c8',
    # Round 71 final CoreCLR UiOverlay pack (R66 was eb104cbf…e3e8; R65 was e3ab5869…6dc18).
    [string]$ExpectedUiOverlayPackSha256 = 'f60f02bb7c67ed5fff3a4dd3a9c79fc0c88a497ab40962f2b9b16fe0ba616d46',
    [string]$ExpectedObjectExtAdvancedPackSha256 = '0c7ce868dc2bba4362a7873fc2c3cf09654d08d9941b08bcce4cdfcca178b31b',
    [string[]]$Cases = @(),
    [switch]$SkipReplayVerify
)

$ErrorActionPreference = 'Stop'
$RepoRoot = $PSScriptRoot
if ([string]::IsNullOrEmpty($RepoRoot)) { $RepoRoot = Split-Path -Parent $MyInvocation.MyCommand.Path }
if ([string]::IsNullOrEmpty($ExePath)) { $ExePath = Join-Path $RepoRoot 'Oreo\target\debug\vera20k.exe' }
if ([string]::IsNullOrEmpty($WorkDir)) { $WorkDir = Join-Path $RepoRoot 'artifacts\round71\d6-strict-G\work' }
if ([string]::IsNullOrEmpty($EvidenceDir)) { $EvidenceDir = Join-Path $RepoRoot 'artifacts\round71\d6-strict-G' }
if (-not [IO.Path]::IsPathRooted($WorkDir)) { $WorkDir = Join-Path (Get-Location).Path $WorkDir }
if (-not [IO.Path]::IsPathRooted($EvidenceDir)) { $EvidenceDir = Join-Path (Get-Location).Path $EvidenceDir }
$WorkDir = [IO.Path]::GetFullPath($WorkDir)
$EvidenceDir = [IO.Path]::GetFullPath($EvidenceDir)
if ($Ticks -lt 61) { throw '-Ticks must be at least 61 so the overlay toggle and cleanup are inside the bounded match' }
if ($Ticks -ne 180) { throw '-Ticks must stay 180 for this Round 71 evidence matrix' }

$utf8 = New-Object System.Text.UTF8Encoding($false)
$helperPath = Join-Path $RepoRoot 'client-ui-os-input-helper.ps1'
if (-not (Test-Path -LiteralPath $helperPath)) { throw "missing Win32 helper: $helperPath" }
. $helperPath

# ---------------------------------------------------------------- constants
$envNames = @('VERA20K_SPAWN_HIDDEN_WINDOW', 'VERA20K_SPAWN_LEAVE_AT_FRAME', 'VERA20K_UI_OVERLAY_TRACE', 'RUST_LOG',
    'VERA20K_UI_PROBE_HOVER_AT_FRAME', 'VERA20K_UI_PROBE_CLICK_AT_FRAME',
    'VERA20K_UI_PROBE_HOVER_X', 'VERA20K_UI_PROBE_HOVER_Y', 'VERA20K_UI_PROBE_CLICK_X', 'VERA20K_UI_PROBE_CLICK_Y',
    'OREO_NATIVE_EXTENSIONS', 'OREO_NATIVE_EXTENSIONS_MANIFEST', 'OREO_NATIVE_EXTENSIONS_MODS_DIR', 'OREO_EXT_BACKEND',
    'OREO_CORECLR_PACK', 'OREO_CORECLR_RUNTIMECONFIG', 'OREO_HOSTFXR', 'OREO_OBJEXT_ADV_TRACE')
$probeEnvNames = @('VERA20K_UI_PROBE_HOVER_AT_FRAME', 'VERA20K_UI_PROBE_CLICK_AT_FRAME',
    'VERA20K_UI_PROBE_HOVER_X', 'VERA20K_UI_PROBE_HOVER_Y', 'VERA20K_UI_PROBE_CLICK_X', 'VERA20K_UI_PROBE_CLICK_Y')
$savedEnv = @{}
foreach ($name in $envNames) { $savedEnv[$name] = [Environment]::GetEnvironmentVariable($name, 'Process') }
$audioMarkers = @('AudioIndex: loaded', 'SFX output buffer:', 'Music track not found:')
$bannedApis = @('SendInput', 'keybd_event', 'mouse_event', 'SetCursorPos', 'SetForegroundWindow', 'SetActiveWindow',
    'SetFocus', 'SetWindowPos', 'ShowWindow', 'BringWindowToTop', 'SwitchToThisWindow', 'AttachThreadInput',
    'SetCapture', 'ReleaseCapture', 'SetWindowLongPtrW', 'SetWindowLongW', 'PostThreadMessageW', 'PostThreadMessage')

$specOverlay = @{
    Key = 'UiOverlay'
    SrcRel = 'extensions\samples\Pack.CoreClr.UiOverlay\bin\Release\net10.0'
    Dll = 'OreoPack.CoreClr.UiOverlay.dll'
    Slot = 'ui-overlay'
    Mod = 'UiOverlay'
    ManifestId = 'com.example.oreo-samples-ui-overlay-r71'
    ManifestName = 'Oreo C# extension sample (Round 61 UI overlay, CoreCLR pack, R71 strict integrity and teardown validation)'
    ExpectedDllSha = $ExpectedUiOverlayPackSha256
    Components = @([ordered]@{ id = 'demo.ui.overlay'; version = '1.0.0'; schema = 1 })
    LoadedLine = 'loaded oreo-pack:OreoPack.CoreClr.UiOverlay 0.1.0 (abi 1.0, backend 2, components demo.ui.overlay@1.0.0#1)'
    PreflightLine = 'native extensions preflight: 1 runtime(s) planned, 1 loaded, capabilities 0x0000000000000002 (active)'
}
$specAdvanced = @{
    Key = 'ObjectExtAdvanced'
    SrcRel = 'extensions\samples\Pack.CoreClr.ObjectExtAdvanced\bin\Release\net10.0'
    Dll = 'OreoPack.CoreClr.ObjectExtAdvanced.dll'
    Slot = 'objectext-advanced'
    Mod = 'ObjectExtAdvanced'
    ManifestId = 'com.example.oreo-samples-objectext-advanced-r71'
    ManifestName = 'Oreo C# extension sample (Round 64 ObjectExtAdvanced, CoreCLR pack, R71 strict integrity and teardown validation)'
    ExpectedDllSha = $ExpectedObjectExtAdvancedPackSha256
    Components = @()
    LoadedLine = 'loaded oreo-pack:OreoPack.CoreClr.ObjectExtAdvanced 0.1.0 (abi 1.0, backend 2, components )'
    PreflightLine = ''
}

# Overlay trace grammars (message only, timestamp/target stripped).
$rxRegister = '^\[UI-OVERLAY\] register component=demo\.ui\.overlay version=1\.0\.0 schema=1 hook=frameend savefields=0 pure=1 trace=1$'
$rxToggle = '^\[UI-OVERLAY\] toggle node=overlay\.toggle from=Toggle to=Toggled clicks=1 generation=1 frame=\d+$'
$rxApplied = '^ui overlay applied gen=(?<gen>\d+) applied=(?<applied>\d+) nodes=(?<nodes>\d+) runs=(?<runs>\d+) instances=(?<instances>\d+) frame=(?<fw>\d+)x(?<fh>\d+)$'
$rxDrawn = '^ui overlay drawn runs=(?<runs>\d+) instances=(?<instances>\d+)$'
$rxCleared = '^ui overlay cleared gen=(?<gen>\d+) reason=(?<reason>[A-Za-z0-9_-]+) nodes=(?<nodes>\d+)$'

# ---------------------------------------------------------------- utilities
function Write-TextFile([string]$Path, [string]$Text) { [IO.File]::WriteAllText($Path, $Text, $utf8) }
function Get-TextSha256([string]$Text) {
    $sha = [Security.Cryptography.SHA256]::Create()
    try { return ([BitConverter]::ToString($sha.ComputeHash($utf8.GetBytes($Text)))).Replace('-', '').ToLowerInvariant() }
    finally { $sha.Dispose() }
}
function Get-FileSha256([string]$Path) { return (Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash.ToLowerInvariant() }
function Quote-Arg([string]$Arg) {
    if ($Arg.Length -eq 0) { return '""' }
    if ($Arg -notmatch '[\s"]') { return $Arg }
    $s = $Arg -replace '(\\*)"', '$1$1\"'
    $s = $s -replace '(\\+)$', '$1$1'
    return '"' + $s + '"'
}
function Assert-True([bool]$Condition, [string]$Message) { if (-not $Condition) { throw $Message } }
function Assert-Contains([string]$Text, [string]$Needle, [string]$What) { if (-not $Text.Contains($Needle)) { throw "$What is missing expected evidence: $Needle" } }
function Clear-AllNamedEnv { foreach ($name in $envNames) { [Environment]::SetEnvironmentVariable($name, $null, 'Process') } }
function Read-GzipText([string]$Path) {
    $fs = [IO.File]::OpenRead($Path)
    try {
        $gz = New-Object System.IO.Compression.GZipStream($fs, [System.IO.Compression.CompressionMode]::Decompress)
        try {
            $sr = New-Object System.IO.StreamReader($gz, [Text.Encoding]::UTF8)
            try { return $sr.ReadToEnd() } finally { $sr.Dispose() }
        } finally { $gz.Dispose() }
    } finally { $fs.Dispose() }
}
# The client rotates large logs into ra2-*.log.gz.  Evidence assertions read
# every rotated segment plus the live ra2.log so a busy C# pack cannot hide
# loader lines in an earlier segment.
function Read-AllClientLogs([string]$Dir) {
    $logsDir = Join-Path $Dir 'logs'
    if (-not (Test-Path -LiteralPath $logsDir)) { return '' }
    $sb = New-Object System.Text.StringBuilder
    foreach ($g in @(Get-ChildItem -LiteralPath $logsDir -Filter '*.gz' -File | Sort-Object Name)) {
        try { [void]$sb.Append((Read-GzipText $g.FullName)); [void]$sb.Append("`n") } catch { }
    }
    $live = Join-Path $logsDir 'ra2.log'
    if (Test-Path -LiteralPath $live) { [void]$sb.Append([IO.File]::ReadAllText($live)) }
    return $sb.ToString()
}
function Get-ExtLines([string]$Text) {
    $out = @()
    foreach ($line in ($Text -split "\r?\n")) {
        $m = [regex]::Match($line, '\b(?:TRACE|DEBUG|INFO|WARN|ERROR)\s+oreo_ext\]\s+(.*)$')
        if ($m.Success) { $out += $m.Groups[1].Value.TrimEnd() }
    }
    return $out
}
function Get-UiLines([string]$Text) {
    $out = @()
    foreach ($line in ($Text -split "\r?\n")) {
        $m = [regex]::Match($line, '\b(?:TRACE|DEBUG|INFO|WARN|ERROR)\s+oreo_ext_ui\]\s+(.*)$')
        if ($m.Success) { $out += $m.Groups[1].Value.TrimEnd() }
    }
    return $out
}
function Wait-VeraLogRegex {
    param([string]$Path, [string]$Pattern, [int]$Count = 1, [int]$TimeoutMs = 1500)
    $sw = [Diagnostics.Stopwatch]::StartNew()
    while ($true) {
        $lines = @(Read-VeraOsSharedLogLines -Path $Path)
        $hits = @()
        for ($i = 0; $i -lt $lines.Count; $i++) {
            $raw = $lines[$i]
            $message = $raw -replace '^\[[^\]]+\]\s+', ''
            if ($raw -match $Pattern -or $message -match $Pattern) { $hits += [pscustomobject]@{ index = $i; raw = $raw } }
        }
        if ($hits.Count -ge $Count) { return [pscustomobject]@{ found = $true; count = $hits.Count; elapsedMs = [math]::Round($sw.Elapsed.TotalMilliseconds, 1); hits = $hits } }
        if ($sw.ElapsedMilliseconds -ge $TimeoutMs) { return [pscustomobject]@{ found = $false; count = $hits.Count; elapsedMs = [math]::Round($sw.Elapsed.TotalMilliseconds, 1); hits = $hits } }
        Start-Sleep -Milliseconds 12
    }
}
function Wait-LogGate {
    param($Ctx, [string]$Name, [string]$Pattern, [int]$Count = 1, [int]$TimeoutMs = 8000)
    $g = Wait-VeraLogRegex -Path $Ctx.LogPath -Pattern $Pattern -Count $Count -TimeoutMs $TimeoutMs
    $shown = @($g.hits | ForEach-Object { $_.raw -replace '^\[[^\]]+\]\s+', '' } | Select-Object -Last 3)
    [void]$Ctx.Events.Add([ordered]@{ seq = $Ctx.Events.Count; tMs = [math]::Round($Ctx.Clock.Elapsed.TotalMilliseconds, 1); kind = 'trace-gate'; name = $Name; found = [bool]$g.found; count = [int]$g.count; waitedMs = $g.elapsedMs; lines = $shown })
    if (-not $g.found) { throw "[$($Ctx.Label)] trace gate '$Name' not observed within ${TimeoutMs}ms (pattern $Pattern, count $($g.count)/$Count)" }
    return $g
}
function Send-KeyEdge {
    param($Ctx, [int]$VirtualKey, [int]$ScanCode, [int]$HoldMs = 30)
    $down = Send-VeraOsKeyMessage -Handle $Ctx.Handle -VirtualKey $VirtualKey -ScanCode $ScanCode -Action Down
    [void]$Ctx.Events.Add([ordered]@{ seq = $Ctx.Events.Count; tMs = [math]::Round($Ctx.Clock.Elapsed.TotalMilliseconds, 1); kind = 'post'; data = $down })
    if (-not $down.ok) { throw "[$($Ctx.Label)] PostMessage key-down failed vk=0x$('{0:X2}' -f $VirtualKey): win32=$($down.win32Error)" }
    Start-Sleep -Milliseconds $HoldMs
    $up = Send-VeraOsKeyMessage -Handle $Ctx.Handle -VirtualKey $VirtualKey -ScanCode $ScanCode -Action Up
    [void]$Ctx.Events.Add([ordered]@{ seq = $Ctx.Events.Count; tMs = [math]::Round($Ctx.Clock.Elapsed.TotalMilliseconds, 1); kind = 'post'; data = $up })
    if (-not $up.ok) { throw "[$($Ctx.Label)] PostMessage key-up failed vk=0x$('{0:X2}' -f $VirtualKey): win32=$($up.win32Error)" }
}

# ---------------------------------------------------------------- client CLI / GUI
function Invoke-ClientCli([string]$Label, [string[]]$ClientArgs, [string]$WorkingDir) {
    $outPath = Join-Path $script:CliDir ($Label + '.stdout.txt')
    $errPath = Join-Path $script:CliDir ($Label + '.stderr.txt')
    $argLine = ($ClientArgs | ForEach-Object { Quote-Arg $_ }) -join ' '
    $sw = [Diagnostics.Stopwatch]::StartNew()
    $psi = New-Object System.Diagnostics.ProcessStartInfo
    $psi.FileName = $ExePath; $psi.Arguments = $argLine; $psi.WorkingDirectory = $WorkingDir
    $psi.UseShellExecute = $false; $psi.RedirectStandardOutput = $true; $psi.RedirectStandardError = $true; $psi.CreateNoWindow = $true
    $proc = [System.Diagnostics.Process]::Start($psi)
    $outTask = $proc.StandardOutput.ReadToEndAsync(); $errTask = $proc.StandardError.ReadToEndAsync()
    if (-not $proc.WaitForExit(120000)) {
        try { Stop-Process -Id $proc.Id -Force -ErrorAction SilentlyContinue } catch { }
        throw "CLI '$Label' timed out (PID $($proc.Id))"
    }
    $stdout = $outTask.GetAwaiter().GetResult(); $stderr = $errTask.GetAwaiter().GetResult(); $sw.Stop()
    Write-TextFile $outPath $stdout; Write-TextFile $errPath $stderr
    return [pscustomobject]@{ Label = $Label; ExitCode = $proc.ExitCode; Stdout = $stdout.Trim(); Stderr = $stderr.Trim(); Seconds = [math]::Round($sw.Elapsed.TotalSeconds, 2) }
}

function Invoke-ClientRun {
    param([string]$Label, [string]$Dir, [bool]$Trace = $false, [bool]$AdvTrace = $false, [scriptblock]$Injector = $null)
    Clear-AllNamedEnv
    [Environment]::SetEnvironmentVariable('VERA20K_SPAWN_HIDDEN_WINDOW', '1', 'Process')
    [Environment]::SetEnvironmentVariable('VERA20K_SPAWN_LEAVE_AT_FRAME', [string]$Ticks, 'Process')
    if ($Trace) { [Environment]::SetEnvironmentVariable('VERA20K_UI_OVERLAY_TRACE', '1', 'Process') }
    if ($AdvTrace) { [Environment]::SetEnvironmentVariable('OREO_OBJEXT_ADV_TRACE', '1', 'Process') }
    $probeLeft = @($probeEnvNames | Where-Object { $null -ne [Environment]::GetEnvironmentVariable($_, 'Process') })
    if ($probeLeft.Count -ne 0) { throw "[$Label] synthetic probe envs unexpectedly present: $($probeLeft -join ', ')" }
    # VERA20k allows one external -SPAWN session at a time.  Wait for a quiet
    # gap; never touch a process this invocation did not start.
    $exclusiveSw = [Diagnostics.Stopwatch]::StartNew()
    $quietSince = $null
    while ($exclusiveSw.Elapsed.TotalSeconds -lt $ExclusiveWaitSeconds) {
        $others = @(Get-Process -Name 'vera20k' -ErrorAction SilentlyContinue)
        if ($others.Count -eq 0) {
            if ($null -eq $quietSince) { $quietSince = Get-Date }
            if (((Get-Date) - $quietSince).TotalMilliseconds -ge $ExclusiveQuietMs) { break }
        } else { $quietSince = $null }
        Start-Sleep -Milliseconds 200
    }
    $exclusiveWaitMs = [math]::Round($exclusiveSw.Elapsed.TotalMilliseconds, 1)
    if ($exclusiveWaitMs -gt 1500) { Write-Output "[$Label] waited $([math]::Round($exclusiveWaitMs / 1000, 1))s for exclusive -SPAWN window" }
    $foregroundBefore = (Get-VeraOsPointerState).foregroundHandle
    $psi = New-Object System.Diagnostics.ProcessStartInfo
    $psi.FileName = $ExePath; $psi.Arguments = '-SPAWN -NOAUDIO'; $psi.WorkingDirectory = $Dir
    $psi.UseShellExecute = $false; $psi.RedirectStandardOutput = $true; $psi.RedirectStandardError = $true; $psi.CreateNoWindow = $true
    $sw = [Diagnostics.Stopwatch]::StartNew()
    $proc = [System.Diagnostics.Process]::Start($psi)
    $procId = $proc.Id
    $othersNow = @(Get-Process -Name 'vera20k' -ErrorAction SilentlyContinue | Where-Object { $_.Id -ne $procId })
    if ($othersNow.Count -gt 0) {
        try { Stop-Process -Id $procId -Force -ErrorAction SilentlyContinue } catch { }
        throw "[$Label] launch-lock race: another vera20k process (PID $($othersNow.Id -join ', ')) is running alongside the new client; refused to record contested evidence"
    }
    $outTask = $proc.StandardOutput.ReadToEndAsync(); $errTask = $proc.StandardError.ReadToEndAsync()
    $logPath = Join-Path $Dir 'logs\ra2.log'
    $events = New-Object System.Collections.ArrayList
    $run = [ordered]@{
        label = $Label; pid = $procId; startedLocal = (Get-Date).ToString('o'); arguments = '-SPAWN -NOAUDIO'; workingDirectory = $Dir
        exclusiveWaitMs = $exclusiveWaitMs
        hiddenEnv = 'VERA20K_SPAWN_HIDDEN_WINDOW=1'; leaveAtFrameEnv = "VERA20K_SPAWN_LEAVE_AT_FRAME=$Ticks"; traceEnv = $(if ($Trace) { 'VERA20K_UI_OVERLAY_TRACE=1' } else { '(absent)' })
        advTraceEnv = $(if ($AdvTrace) { 'OREO_OBJEXT_ADV_TRACE=1' } else { '(absent)' })
        probeEnvAbsent = $true; probeEnvNamesChecked = $probeEnvNames; foregroundBefore = $foregroundBefore
    }
    $failure = $null
    $cmdLine = $null; $cmdSource = 'unavailable'
    $win = $null; $allWindows = @()
    try {
        for ($attempt = 0; $attempt -lt 40 -and [string]::IsNullOrEmpty($cmdLine); $attempt++) {
            try {
                $ci = Get-CimInstance -ClassName Win32_Process -Filter ('ProcessId=' + $procId) -ErrorAction Stop
                if ($null -ne $ci -and -not [string]::IsNullOrEmpty([string]$ci.CommandLine)) { $cmdLine = [string]$ci.CommandLine; $cmdSource = 'Win32_Process.CommandLine' }
            } catch { }
            if ([string]::IsNullOrEmpty($cmdLine)) {
                $proc.Refresh(); if ($proc.HasExited) { break }
                Start-Sleep -Milliseconds 60
            }
        }
        # Locate this invocation's own hidden top-level window by PID.
        while ($sw.Elapsed.TotalSeconds -lt $StartupTimeoutSeconds) {
            $proc.Refresh(); if ($proc.HasExited) { break }
            $wins = @(Get-VeraOsTopLevelWindows -ProcessId $procId)
            if ($wins.Count -gt 0) {
                $allWindows = $wins
                $win = $wins | Where-Object { $_.className -ne 'IME' -and $_.clientWidth -gt 0 -and $_.clientHeight -gt 0 } | Sort-Object -Property @{ Expression = { $_.clientWidth * $_.clientHeight }; Descending = $true } | Select-Object -First 1
                if ($null -ne $win) { break }
            }
            Start-Sleep -Milliseconds 40
        }
        $othersNow = @(Get-Process -Name 'vera20k' -ErrorAction SilentlyContinue | Where-Object { $_.Id -ne $procId })
        if ($othersNow.Count -gt 0) { throw "[$Label] launch-lock race: another vera20k process (PID $($othersNow.Id -join ', ')) appeared before input/readiness; refusing contested evidence" }
        if ($null -ne $Injector) {
            if ($null -eq $win) { throw "[$Label] client window was not found for PID $procId (exited=$($proc.HasExited))" }
            $run['window'] = $win
            $run['windowsSeen'] = @($allWindows)
            $run['windowAppearedMs'] = [math]::Round($sw.Elapsed.TotalMilliseconds, 1)
            $readyGate = Wait-VeraLogRegex -Path $logPath -Pattern '^.*\] ui overlay drawn runs=4 instances=21$' -Count 1 -TimeoutMs ($StartupTimeoutSeconds * 1000)
            if (-not $readyGate.found) { throw "[$Label] overlay readiness (drawn runs=4 instances=21) was not logged within ${StartupTimeoutSeconds}s" }
            $run['readyMs'] = [math]::Round($sw.Elapsed.TotalMilliseconds, 1)
            $run['pumpDiagnostic'] = Test-VeraOsPumpResponsive -Handle ([long]$win.handleValue) -TimeoutMs 2000
            if (-not $run['pumpDiagnostic'].ok) { throw "[$Label] client pump did not answer WM_NULL diagnostic" }
            $run['windowAtInput'] = Get-VeraOsWindowInfo -Handle ([long]$win.handleValue)
            if ($run['windowAtInput'].visible) { throw "[$Label] client window is visible; hidden -SPAWN window expected" }
            $ctx = @{ Handle = [long]$win.handleValue; LogPath = $logPath; Dir = $Dir; Label = $Label; Events = $events; Clock = $sw; Window = $win }
            & $Injector $ctx
        } elseif ($null -ne $win) {
            $run['window'] = $win
            $run['windowsSeen'] = @($allWindows)
            $run['windowAppearedMs'] = [math]::Round($sw.Elapsed.TotalMilliseconds, 1)
            $run['windowAtInput'] = Get-VeraOsWindowInfo -Handle ([long]$win.handleValue)
        }
    } catch {
        $failure = $_.Exception.Message
    }
    $forcedStop = $false
    try {
        if ($null -eq $failure) {
            $remaining = [Math]::Max(1000, $TimeoutSeconds * 1000 - [int]$sw.ElapsedMilliseconds)
            if (-not $proc.WaitForExit($remaining)) { $failure = "[$Label] real client did not exit within $TimeoutSeconds s" }
        }
        if ($null -ne $failure) { try { if (-not $proc.HasExited) { Stop-Process -Id $procId -Force -ErrorAction SilentlyContinue; $forcedStop = $true } } catch { } }
        try { [void]$proc.WaitForExit(8000) } catch { }
    } finally {
        $sw.Stop()
        $stdout = ''; $stderr = ''
        try { $stdout = $outTask.GetAwaiter().GetResult() } catch { }
        try { $stderr = $errTask.GetAwaiter().GetResult() } catch { }
    }
    $proc.Refresh()
    $exited = $proc.HasExited
    $exitCode = $null
    if ($exited) { try { $exitCode = $proc.ExitCode } catch { } }
    $runDir = Join-Path $WorkDir 'runs'
    New-Item -ItemType Directory -Force -Path $runDir | Out-Null
    $outPath = Join-Path $runDir ($Label + '.stdout.txt')
    $errPath = Join-Path $runDir ($Label + '.stderr.txt')
    Write-TextFile $outPath $stdout; Write-TextFile $errPath $stderr
    $foregroundAfter = (Get-VeraOsPointerState).foregroundHandle
    $othersAtExit = @(Get-Process -Name 'vera20k' -ErrorAction SilentlyContinue | Where-Object { $_.Id -ne $procId })
    $run['exited'] = $exited; $run['exitCode'] = $exitCode; $run['forcedStop'] = $forcedStop
    $run['concurrentOtherClientsAtExit'] = @($othersAtExit | ForEach-Object { $_.Id })
    $run['elapsedSeconds'] = [math]::Round($sw.Elapsed.TotalSeconds, 1); $run['timedOut'] = ($null -eq $failure -and -not $exited)
    $run['observedCommandLine'] = $cmdLine; $run['commandLineSource'] = $cmdSource
    $run['stdoutPath'] = $outPath; $run['stderrPath'] = $errPath; $run['failure'] = $failure
    $run['foregroundAfter'] = $foregroundAfter; $run['foregroundUnchanged'] = ($foregroundBefore -eq $foregroundAfter)
    $run['events'] = @($events)
    Write-Output ("[{0}] pid={1} exited={2} exit_code={3} elapsed={4}s cmd=[{5}] source={6} foregroundUnchanged={7}" -f $Label, $procId, $exited, $exitCode, $run['elapsedSeconds'], $cmdLine, $cmdSource, $run['foregroundUnchanged'])
    if ($null -ne $failure) { throw "[$Label] $failure" }
    if ($othersAtExit.Count -gt 0) { throw "[$Label] launch-lock race: another vera20k process (PID $($othersAtExit.Id -join ', ')) was running when the client exited; contested evidence discarded" }
    return [pscustomobject]@{ Run = $run; Stdout = $stdout; Stderr = $stderr; Failure = $failure }
}

# Round 66: the implicit foreground-unchanged guard is valuable (it proves the
# hidden PostMessageW input did not need foreground activation), but an
# unrelated external window may take the foreground while our hidden client
# runs.  That invalidates only the foreground evidence, not the run itself.
# Retry on a fresh quiet window when -- and only when -- the foreground handle
# changed; any process/audio/parse assertion failure propagates immediately.
function Invoke-ClientRunWithForegroundRetry {
    param([string]$Label, [string]$Dir, [bool]$Trace = $false, [bool]$AdvTrace = $false, [scriptblock]$Injector = $null, [int]$MaxAttempts = 3)
    if ($MaxAttempts -lt 1) { $MaxAttempts = 1 }
    if ($null -eq $script:ForegroundRetryNotes) { $script:ForegroundRetryNotes = New-Object System.Collections.ArrayList }
    $last = $null
    for ($attempt = 1; $attempt -le $MaxAttempts; $attempt++) {
        if ($attempt -gt 1) {
            Write-Output "[$Label] foreground handle changed externally on attempt $($attempt - 1) ($($last.Run.foregroundBefore) -> $($last.Run.foregroundAfter)); waiting for a stable foreground window before attempt $attempt/$MaxAttempts"
            Clear-AllNamedEnv
            # Wait until the foreground HWND has been stable for 1.2s (at most 20s).
            $waitSw = [Diagnostics.Stopwatch]::StartNew()
            $prevFg = (Get-VeraOsPointerState).foregroundHandle
            $stableSince = Get-Date
            while ($waitSw.Elapsed.TotalSeconds -lt 20) {
                Start-Sleep -Milliseconds 150
                $curFg = (Get-VeraOsPointerState).foregroundHandle
                if ($curFg -ne $prevFg) { $prevFg = $curFg; $stableSince = Get-Date }
                elseif (((Get-Date) - $stableSince).TotalMilliseconds -ge 1200) { break }
            }
        }
        $rr = Invoke-ClientRun -Label $Label -Dir $Dir -Trace $Trace -AdvTrace $AdvTrace -Injector $Injector
        $last = $rr
        if ($rr.Run.foregroundUnchanged) {
            if ($attempt -gt 1) {
                $rr.Run['foregroundRetryAttempt'] = $attempt
                [void]$script:ForegroundRetryNotes.Add([ordered]@{ case = $Label; attempts = $attempt; invalidAttempts = ($attempt - 1); note = 'earlier attempt(s) discarded only because the foreground HWND changed externally; the final attempt has foreground unchanged' })
            }
            return $rr
        }
        # Archive the foreground-invalid attempt for disclosure, then clear only
        # this case's transient outputs before retrying.  Mods staging stays put.
        $archiveDir = Join-Path $WorkDir 'foreground-retries'
        New-Item -ItemType Directory -Force -Path $archiveDir | Out-Null
        $srcLog = Join-Path $Dir 'logs\ra2.log'
        if (Test-Path -LiteralPath $srcLog) { Copy-Item -LiteralPath $srcLog -Destination (Join-Path $archiveDir ($Label + '.attempt' + $attempt + '.ra2.log')) -Force }
        [void]$script:ForegroundRetryNotes.Add([ordered]@{ case = $Label; attempt = $attempt; valid = $false; foregroundBefore = $rr.Run.foregroundBefore; foregroundAfter = $rr.Run.foregroundAfter; note = 'foreground HWND changed externally during hidden run; attempt discarded and retried' })
        if ($attempt -lt $MaxAttempts) {
            foreach ($transient in @('logs', 'replays', 'spawn_result.json')) {
                $tp = Join-Path $Dir $transient
                if (Test-Path -LiteralPath $tp) { Remove-Item -LiteralPath $tp -Recurse -Force }
            }
        }
    }
    return $last
}

function Read-RunEvidence {
    param([string]$Label, [string]$Dir, $RunResult)
    $run = $RunResult.Run
    if ($null -ne $RunResult.Failure) { throw "[$Label] $($RunResult.Failure)" }
    if (-not $run.exited) { throw "[$Label] real client did not exit within $TimeoutSeconds s" }
    if ($run.forcedStop) { throw "[$Label] client was force-stopped; a clean bounded exit is required" }
    if ($run.exitCode -ne 0) { throw "[$Label] real client exit code $($run.exitCode) (expected 0)" }
    if (-not $run.foregroundUnchanged) { throw "[$Label] foreground window changed during hidden run ($($run.foregroundBefore) -> $($run.foregroundAfter))" }
    if ($run.commandLineSource -ne 'Win32_Process.CommandLine') { throw "[$Label] could not observe the real OS command line (source=$($run.commandLineSource))" }
    if ($run.observedCommandLine -notmatch '(?i)(^|\s)-SPAWN(\s|$)') { throw "[$Label] observed client command line lacks -SPAWN: $($run.observedCommandLine)" }
    if ($run.observedCommandLine -notmatch '(?i)(^|\s)-NOAUDIO(\s|$)') { throw "[$Label] observed client command line lacks -NOAUDIO: $($run.observedCommandLine)" }
    if ($run.observedCommandLine -match '(?i)(^|\s)-NOSOUND(\s|$)') { throw "[$Label] unexpected -NOSOUND in observed command line" }
    $raw = Read-AllClientLogs -Dir $Dir
    if ([string]::IsNullOrEmpty($raw)) { throw "[$Label] client log is missing or empty under $Dir\logs" }
    $combined = $raw + "`n" + $RunResult.Stderr + "`n" + $RunResult.Stdout
    foreach ($marker in $audioMarkers) {
        if ($combined.Contains($marker)) { throw "[$Label] audio output was initialized during muted run: $marker" }
    }
    if ($combined -match '(?im)panicked at|thread ''[^'']+'' panicked') { throw "[$Label] Rust panic text present in client output" }
    if ($combined -match '(?im)Validation Error|wgpu[^\r\n]{0,120}validation error|wgpu_core::[^\r\n]*[Vv]alidation') { throw "[$Label] wgpu validation error present in client output" }
    Assert-Contains $raw 'GPU initialized:' "[$Label] client log"
    Assert-Contains $raw 'CnCNet offline skirmish:' "[$Label] client log"
    Assert-Contains $raw 'VERA20k shut down cleanly' "[$Label] client log"
    $resultPath = Join-Path $Dir 'spawn_result.json'
    if (-not (Test-Path -LiteralPath $resultPath)) { throw "[$Label] missing spawn_result.json" }
    $spawnResult = [IO.File]::ReadAllText($resultPath) | ConvertFrom-Json
    if ([string]$spawnResult.result -ne 'quit' -or [int]$spawnResult.frames -ne $Ticks) { throw "[$Label] bounded run did not complete: result=$($spawnResult.result) frames=$($spawnResult.frames)" }
    $replayDir = Join-Path $Dir 'replays'
    $replay = Get-ChildItem -LiteralPath $replayDir -Filter 'replay_tick*.json' | Sort-Object LastWriteTime -Descending | Select-Object -First 1
    if ($null -eq $replay) { throw "[$Label] no diagnostic replay was written to $replayDir" }
    $replayRaw = [IO.File]::ReadAllText($replay.FullName)
    $ending = [regex]::Match($replayRaw, '"ending"\s*:\s*\{\s*"state_hash"\s*:\s*(\d+)')
    if (-not $ending.Success) { throw "[$Label] replay has no numeric ending.state_hash" }
    $tickMatches = [regex]::Matches($replayRaw, '"tick"\s*:\s*(\d+)')
    if ($tickMatches.Count -lt 1) { throw "[$Label] replay has no ticks" }
    $lastTick = [int]$tickMatches[$tickMatches.Count - 1].Groups[1].Value
    if ($lastTick -ne $Ticks) { throw "[$Label] replay last tick $lastTick differs from $Ticks" }
    $norm = [regex]::Replace($replayRaw, '"(initial_hash|state_hash)"\s*:\s*\d+', '"$1":0')
    $extLines = @(Get-ExtLines $raw)
    $uiLines = @(Get-UiLines $raw)
    # Round 66 (D6): entry.rs always logs the explicit extension teardown count
    # exactly once just before the clean-shutdown line.  Stock/negative runs
    # report 0 (shutdown_runtimes is not invoked when the hook capability mask
    # is zero); runs with a loaded runtime report the number unloaded.
    $entryShutdownMatches = @([regex]::Matches($raw, '(?m)INFO\s+vera20k::entry\]\s+VERA20k extension runtimes shut down:\s+(\d+)\s*$'))
    Assert-True ($entryShutdownMatches.Count -eq 1) "[$Label] expected exactly one 'VERA20k extension runtimes shut down: N' entry line, got $($entryShutdownMatches.Count)"
    $entryShutdownCount = [int]$entryShutdownMatches[0].Groups[1].Value
    $entryShutdownLine = 'VERA20k extension runtimes shut down: ' + $entryShutdownCount
    $entryShutdownIdx = $raw.LastIndexOf('VERA20k extension runtimes shut down:')
    $cleanIdx = $raw.LastIndexOf('VERA20k shut down cleanly')
    $entryShutdownBeforeClean = ($entryShutdownIdx -ge 0 -and $cleanIdx -gt $entryShutdownIdx)
    Assert-True ($entryShutdownBeforeClean) "[$Label] entry shutdown line is not logged before 'VERA20k shut down cleanly'"
    $run['entryShutdownCount'] = $entryShutdownCount
    $run['entryShutdownLine'] = $entryShutdownLine
    $run['entryShutdownBeforeClean'] = $entryShutdownBeforeClean
    return [pscustomobject]@{
        Label = $Label; Raw = $raw; Combined = $combined; Result = $spawnResult; ExitCode = $run.exitCode; Run = $run
        LogPath = [IO.Path]::GetFullPath((Join-Path $Dir 'logs\ra2.log')); LogBytes = ([IO.FileInfo](Join-Path $Dir 'logs\ra2.log')).Length
        ReplayPath = $replay.FullName; ReplayName = $replay.Name; ReplayBytes = $replay.Length; ReplaySha256 = Get-FileSha256 $replay.FullName
        NormalizedReplaySha256 = Get-TextSha256 $norm; FinalStateHash = [string]$ending.Groups[1].Value; LastTick = $lastTick
        ExtLines = $extLines; UiLines = $uiLines
        EntryShutdownCount = $entryShutdownCount; EntryShutdownLine = $entryShutdownLine; EntryShutdownBeforeClean = $entryShutdownBeforeClean
    }
}

function Get-LoaderFacts($Evidence) {
    $ext = @($Evidence.ExtLines)
    return [ordered]@{
        verifiedLines = @($ext | Where-Object { $_ -match '^manifest sha256 verified for ' })
        mismatchLines = @($ext | Where-Object { $_ -match '^manifest sha256 mismatch for ' })
        failedLines = @($ext | Where-Object { $_ -match '^manifest sha256 failed for ' })
        loadedLines = @($ext | Where-Object { $_ -match '^loaded oreo-pack:' })
        preflightLines = @($ext | Where-Object { $_ -match '^native extensions preflight: ' })
        shutdownLines = @($ext | Where-Object { $_ -match '^native extensions shutdown: ' })
        layoutLines = @($ext | Where-Object { $_ -match '^coreclr layout=' })
        summaryLines = @($ext | Where-Object { $_ -match '^manifest hashes verified for ' })
        manifestErrors = @($ext | Where-Object { $_ -match '^native extension manifest .* failed: |^integrity strict:|^manifest hashes incomplete' })
        errorLines = @($ext | Where-Object { $_ -match '^manifest sha256 mismatch for |^manifest sha256 failed for |^native extension manifest .* failed: |^integrity strict:|^manifest hashes incomplete|^load .* failed|^initialize .* failed|^FrameEnd dispatch .* failed|^manifest components mismatch|^shutdown_runtimes refused' })
        csharpOverlayLines = @($ext | Where-Object { $_ -match '^\[UI-OVERLAY\]' })
        csharpAdvancedLines = @($ext | Where-Object { $_ -match '^(?:ANIM|ADV|ALPHA|SURVIVOR|BULLET|DETONATE|REMOVE)\b|^\[OreoObjectExtension\] ' })
    }
}

function Invoke-ReplayCheck {
    param([string]$Label, [string]$ReplayPath, [bool]$WithExt, [int]$ExpectExit, [string]$ExpectHash, [string]$ManifestPath = '', [string]$SidecarPath = '')
    Clear-AllNamedEnv
    if ($WithExt) {
        if ($ManifestPath -ne '') { [Environment]::SetEnvironmentVariable('OREO_NATIVE_EXTENSIONS_MANIFEST', $ManifestPath, 'Process') }
        elseif ($SidecarPath -ne '') { [Environment]::SetEnvironmentVariable('OREO_NATIVE_EXTENSIONS', $SidecarPath, 'Process') }
        else { throw "[$Label] WithExt requested without a manifest or sidecar path" }
    }
    $res = Invoke-ClientCli $Label @('--replay-verify', $ReplayPath, '--ra2-dir', $Ra2Dir) $WorkDir
    $hash = ''
    if ($res.ExitCode -eq 0) {
        $m = [regex]::Match($res.Stdout, '"final_state_hash"\s*:\s*(\d+)')
        if ($m.Success) { $hash = $m.Groups[1].Value }
    }
    $shown = if ($res.ExitCode -eq 0) { "final_state_hash=$hash" } else { "stderr=$($res.Stderr)" }
    Write-Output "[$Label] exit=$($res.ExitCode) elapsed=$($res.Seconds)s $shown"
    if ($res.ExitCode -ne $ExpectExit) { throw "[$Label] replay-verify exit $($res.ExitCode), expected $ExpectExit ($shown)" }
    if ($ExpectExit -eq 0) {
        if ($hash -ne $ExpectHash) { throw "[$Label] replay-verify hash $hash != recorded $ExpectHash" }
    } else {
        if ($res.Stderr -notmatch 'differs|mismatch') { throw "[$Label] replay-verify failed for an unexpected reason: $($res.Stderr)" }
    }
    Clear-AllNamedEnv
    return [ordered]@{ label = $Label; withExtension = $WithExt; exit = $res.ExitCode; final_state_hash = $hash; stderr = $res.Stderr; stdout = $res.Stdout; seconds = $res.Seconds; manifest = $ManifestPath; sidecar = $SidecarPath }
}

# ---------------------------------------------------------------- staging
function Initialize-PlayerDir([string]$Dir) {
    New-Item -ItemType Directory -Force -Path $Dir | Out-Null
    Write-TextFile (Join-Path $Dir 'config.toml') $script:configText
    Write-TextFile (Join-Path $Dir 'VERA.INI') "[Intro]`r`nPlay=no`r`n[VERA]`r`nGameResolution=2560x1440`r`n"
    Write-TextFile (Join-Path $Dir 'spawn.ini') $script:spawnIni
    Copy-Item -LiteralPath $script:mapSource -Destination (Join-Path $Dir 'spawnmap.map') -Force
}

function Install-CoreClrPack {
    param([string]$Dir, $Spec)
    $packOutput = Join-Path $RepoRoot $Spec.SrcRel
    $packSource = Join-Path $packOutput $Spec.Dll
    $bridgeSrc = Join-Path $RepoRoot 'ext-coreclr-bridge\target\release\oreo_coreclr_bridge.dll'
    if (-not (Test-Path -LiteralPath $packSource)) { throw "CoreCLR pack not found: $packSource (build the samples first)" }
    if (-not (Test-Path -LiteralPath $bridgeSrc)) { throw "CoreCLR bridge not found: $bridgeSrc" }
    $srcPackSha = Get-FileSha256 $packSource
    if ($srcPackSha -ne $Spec.ExpectedDllSha) { throw "pack source SHA-256 $srcPackSha differs from canonical pin $($Spec.ExpectedDllSha): $packSource" }
    $srcBridgeSha = Get-FileSha256 $bridgeSrc
    if ($srcBridgeSha -ne $ExpectedBridgeSha256) { throw "bridge SHA-256 $srcBridgeSha differs from canonical pin $ExpectedBridgeSha256" }
    $extDir = Join-Path $Dir ('Mods\' + $Spec.Mod + '\extensions')
    $bridgeRel = 'bridge/oreo_coreclr_bridge.dll'
    $packRel = 'packs/' + $Spec.Slot + '/' + $Spec.Dll
    $bridgeDst = Join-Path $extDir ($bridgeRel -replace '/', '\')
    $packsDir = Join-Path $extDir ('packs\' + $Spec.Slot)
    New-Item -ItemType Directory -Force -Path (Split-Path -Parent $bridgeDst), $packsDir | Out-Null
    Copy-Item -LiteralPath $bridgeSrc -Destination $bridgeDst -Force
    Get-ChildItem -LiteralPath $packOutput -File | ForEach-Object { Copy-Item -LiteralPath $_.FullName -Destination (Join-Path $packsDir $_.Name) -Force }
    $installed = Join-Path $packsDir $Spec.Dll
    $packSha = Get-FileSha256 $installed
    $bridgeSha = Get-FileSha256 $bridgeDst
    if ($packSha -ne $Spec.ExpectedDllSha) { throw "installed pack hash $packSha != canonical pin $($Spec.ExpectedDllSha)" }
    if ($bridgeSha -ne $ExpectedBridgeSha256) { throw "installed bridge hash $bridgeSha != canonical pin $ExpectedBridgeSha256" }
    $rcRel = 'packs/' + $Spec.Slot + '/' + ([IO.Path]::ChangeExtension($Spec.Dll, 'runtimeconfig.json'))
    $depsRel = 'packs/' + $Spec.Slot + '/' + ([IO.Path]::ChangeExtension($Spec.Dll, 'deps.json'))
    return [pscustomobject]@{
        Spec = $Spec; ExtDir = $extDir; Mod = $Spec.Mod; Prefix = 'Mods\' + $Spec.Mod + '\extensions\'
        BridgeRel = $bridgeRel; BridgeSha256 = $bridgeSha; PackRel = $packRel; PackSha256 = $packSha
        RuntimeConfigRel = $rcRel; DepsRel = $depsRel; RuntimeConfigPath = (Join-Path $extDir ($rcRel -replace '/', '\')); DepsPath = (Join-Path $extDir ($depsRel -replace '/', '\'))
        ManifestPath = (Join-Path $extDir 'manifest.json'); PacksDir = $packsDir
    }
}

# Engine order: serde_json stores JSON objects in BTreeMap order, so the
# targets/target/libraries/runtime keys are visited in ordinal string order.
function Get-OrdinalSortedNames($Object) {
    $list = New-Object System.Collections.Generic.List[string]
    foreach ($p in $Object.PSObject.Properties) { $list.Add([string]$p.Name) }
    $arr = $list.ToArray()
    [Array]::Sort($arr, [StringComparer]::Ordinal)
    return $arr
}

# Closure in engine verification order: bridge, every pack, runtimeconfig,
# each pack's deps.json, then the managed runtime assemblies listed by that
# deps.json for the selected target (pack itself de-duplicated).  `path` is
# the manifest-relative hashes key; `display` is the path suffix the engine
# prints in per-artifact log lines (dependency assets are joined to the pack
# directory with a backslash).
function Get-StrictClosure($Install) {
    $rels = New-Object System.Collections.Generic.List[string]
    $display = @{}
    foreach ($initial in @($Install.BridgeRel, $Install.PackRel, $Install.RuntimeConfigRel, $Install.DepsRel)) { $rels.Add($initial); $display[$initial] = $initial }
    if (-not (Test-Path -LiteralPath $Install.RuntimeConfigPath)) { throw "runtimeconfig missing: $($Install.RuntimeConfigPath)" }
    if (-not (Test-Path -LiteralPath $Install.DepsPath)) { throw "deps.json missing: $($Install.DepsPath)" }
    $dj = Get-Content -LiteralPath $Install.DepsPath -Raw | ConvertFrom-Json
    $tn = [string]$dj.runtimeTarget.name
    $targets = @()
    if ($tn -ne '' -and $null -ne $dj.targets.PSObject.Properties[$tn]) { $targets += $dj.targets.$tn }
    else { foreach ($targetName in @(Get-OrdinalSortedNames $dj.targets)) { $targets += $dj.targets.PSObject.Properties[$targetName].Value } }
    $packFull = (Resolve-Path -LiteralPath (Join-Path $Install.ExtDir ($Install.PackRel -replace '/', '\'))).Path
    foreach ($target in $targets) {
        foreach ($libName in @(Get-OrdinalSortedNames $target)) {
            $lib = $target.PSObject.Properties[$libName].Value
            foreach ($tbl in @('runtime', 'runtimeTargets')) {
                $t = $lib.Value.$tbl
                if ($null -eq $t) { $t = $lib.$tbl }
                if ($null -eq $t) { continue }
                foreach ($asset in @(Get-OrdinalSortedNames $t)) {
                    $assetNorm = $asset -replace '\\', '/'
                    $full = Join-Path $Install.PacksDir ($assetNorm -replace '/', '\')
                    if (-not (Test-Path -LiteralPath $full -PathType Leaf)) { throw "deps asset missing: $assetNorm listed by $($Install.DepsRel)" }
                    $resolved = (Resolve-Path -LiteralPath $full).Path
                    if ($resolved -ieq $packFull) { continue }
                    $rel = 'packs/' + $Install.Spec.Slot + '/' + $assetNorm
                    if (-not $rels.Contains($rel)) {
                        $rels.Add($rel)
                        $display[$rel] = 'packs/' + $Install.Spec.Slot + '\' + $assetNorm
                    }
                }
            }
        }
    }
    $out = @()
    foreach ($rel in $rels) {
        $full = Join-Path $Install.ExtDir ($rel -replace '/', '\')
        if (-not (Test-Path -LiteralPath $full -PathType Leaf)) { throw "closure artifact missing: $rel" }
        $out += [ordered]@{ path = $rel; display = $display[$rel]; fullPath = $full; bytes = ([IO.FileInfo]$full).Length; sha256 = (Get-FileSha256 $full) }
    }
    return $out
}

function New-ManifestDocument {
    param($Install, $Spec, [bool]$Strict, $Hashes)
    $coreclr = [ordered]@{ kind = 'coreclr'; bridge = $Install.BridgeRel; packs = @($Install.PackRel); runtimeconfig = $Install.RuntimeConfigRel }
    if ($Strict) { $coreclr['integrity'] = 'strict' }
    $coreclr['hashes'] = $Hashes
    return [ordered]@{
        schema = 1; id = $Spec.ManifestId; name = $Spec.ManifestName; version = '0.1.0'; trust = 'trusted'; permissions = @()
        components = @($Spec.Components)
        runtimes = [ordered]@{ coreclr = $coreclr }
    }
}

function Write-Manifest($Install, $Doc) {
    Write-TextFile $Install.ManifestPath (($Doc | ConvertTo-Json -Depth 12) + "`n")
    return (Get-FileSha256 $Install.ManifestPath)
}

function Assert-StrictPositive {
    param([string]$Label, $Evidence, $Facts, $Install, $Closure, [bool]$Strict)
    Assert-True ($Facts.errorLines.Count -eq 0) "[$Label] unexpected ERROR oreo_ext line: $($Facts.errorLines -join ' | ')"
    # Round 66 explicit teardown: exactly one loaded runtime is unloaded at exit.
    Assert-True ($Evidence.Run.entryShutdownCount -eq 1) "[$Label] entry teardown count $($Evidence.Run.entryShutdownCount) != 1 for a run with one loaded runtime"
    Assert-True ($Facts.shutdownLines.Count -eq 1) "[$Label] expected exactly one oreo_ext shutdown line, got $($Facts.shutdownLines.Count): $($Facts.shutdownLines -join ' | ')"
    Assert-True ($Facts.shutdownLines[0] -eq 'native extensions shutdown: 1 runtime(s) unloaded') "[$Label] unexpected oreo_ext shutdown line: $($Facts.shutdownLines[0])"
    Assert-True ($Facts.loadedLines.Count -eq 1) "[$Label] expected exactly 1 loaded oreo-pack line, got $($Facts.loadedLines.Count)"
    Assert-True ($Facts.loadedLines[0] -eq $Install.Spec.LoadedLine) "[$Label] loaded line mismatch: $($Facts.loadedLines[0])"
    $expectedVerified = @($Closure | ForEach-Object { 'manifest sha256 verified for ' + $Install.Prefix + $_.display + ': ' + $_.sha256 })
    Assert-True ($Facts.verifiedLines.Count -eq $expectedVerified.Count) "[$Label] verified line count $($Facts.verifiedLines.Count) != closure $($expectedVerified.Count)"
    for ($i = 0; $i -lt $expectedVerified.Count; $i++) {
        if ($Facts.verifiedLines[$i] -ne $expectedVerified[$i]) { throw "[$Label] verified line $($i + 1) mismatch: got '$($Facts.verifiedLines[$i])', expected '$($expectedVerified[$i])'" }
    }
    $bridgeArg = $Install.Prefix + $Install.BridgeRel
    $summary = if ($Strict) { "manifest hashes verified for ${bridgeArg}: $($Closure.Count) artifact(s) (strict integrity closure: bridge + packs + runtimeconfig + deps + dependencies)" }
               else { "manifest hashes verified for ${bridgeArg}: 2 artifact(s) (bridge + all packs)" }
    Assert-True ($Facts.summaryLines.Count -eq 1) "[$Label] expected 1 manifest hashes verified summary line, got $($Facts.summaryLines.Count)"
    Assert-True ($Facts.summaryLines[0] -eq $summary) "[$Label] summary line mismatch: got '$($Facts.summaryLines[0])', expected '$summary'"
    Assert-True ($Facts.preflightLines.Count -eq 1) "[$Label] expected 1 preflight line, got $($Facts.preflightLines.Count)"
    if ($Install.Spec.PreflightLine -ne '') {
        Assert-True ($Facts.preflightLines[0] -eq $Install.Spec.PreflightLine) "[$Label] preflight line mismatch: got '$($Facts.preflightLines[0])'"
    } else {
        Assert-True ($Facts.preflightLines[0] -match '^native extensions preflight: 1 runtime\(s\) planned, 1 loaded, capabilities 0x[0-9a-f]{16} \(active\)$') "[$Label] unexpected preflight line: $($Facts.preflightLines[0])"
    }
    Assert-True ($Facts.layoutLines.Count -eq 1) "[$Label] expected one coreclr layout line, got $($Facts.layoutLines.Count)"
    Assert-True ($Facts.mismatchLines.Count -eq 0 -and $Facts.failedLines.Count -eq 0 -and $Facts.manifestErrors.Count -eq 0) "[$Label] unexpected loader diagnostic lines"
}

function Assert-OverlayBehavior {
    param([string]$Label, $Evidence)
    $csharp = @($Evidence.ExtLines | Where-Object { $_ -match '^\[UI-OVERLAY\]' })
    $rust = @($Evidence.UiLines)
    $registers = @($csharp | Where-Object { $_ -match $rxRegister })
    Assert-True ($registers.Count -eq 1) "[$Label] C# register count $($registers.Count) != 1"
    $toggles = @($csharp | Where-Object { $_ -match $rxToggle })
    Assert-True ($toggles.Count -eq 1) "[$Label] expected 1 C# toggle Toggle->Toggled clicks=1, got $($toggles.Count): $($toggles -join ' | ')"
    Assert-True ($rust -contains 'ui pointer hover serial=3 enter=1 x=96 y=125') "[$Label] missing hover enter serial=3"
    Assert-True ($rust -contains 'ui pointer press serial=3 x=96 y=125') "[$Label] missing pointer press serial=3"
    Assert-True ($rust -contains 'ui focus serial=3') "[$Label] missing ui focus serial=3"
    Assert-True ($rust -contains 'ui click serial=3 x=96 y=125') "[$Label] missing ui click serial=3"
    Assert-True ($rust -contains 'ui key key=Tab consumed=1 focus=3') "[$Label] missing Tab consumed"
    Assert-True ($rust -contains 'ui key key=Escape consumed=1 focus=none') "[$Label] missing Escape consumed"
    Assert-True (@($rust | Where-Object { $_ -eq 'ui focus serial=none' }).Count -eq 1) "[$Label] expected one ui focus serial=none"
    $applied = @($rust | Where-Object { $_ -match $rxApplied })
    $drawn = @($rust | Where-Object { $_ -match $rxDrawn })
    Assert-True ($applied.Count -eq 2) "[$Label] expected 2 applied lines, got $($applied.Count): $($applied -join ' | ')"
    Assert-True ($applied[0] -eq 'ui overlay applied gen=1 applied=1 nodes=3 runs=4 instances=21 frame=2560x1440') "[$Label] applied[0] '$($applied[0])'"
    Assert-True ($applied[1] -eq 'ui overlay applied gen=1 applied=1 nodes=3 runs=4 instances=22 frame=2560x1440') "[$Label] applied[1] '$($applied[1])'"
    Assert-True (@($drawn | Where-Object { $_ -eq 'ui overlay drawn runs=4 instances=22' }).Count -ge 1) "[$Label] toggled picture drawn instances=22 never logged"
    $cleared = @($rust | Where-Object { $_ -match $rxCleared })
    Assert-True ($cleared.Count -eq 1 -and $cleared[0] -eq 'ui overlay cleared gen=2 reason=inactive nodes=0') "[$Label] expected single inactive clear gen=2, got $($cleared -join ' | ')"
    Assert-True ($Evidence.Raw -notmatch '\[UI-OVERLAY\] error') "[$Label] C# overlay reported an error"
    return [ordered]@{
        registerLines = @($registers); toggleLines = @($toggles); extApplied = @($applied | ForEach-Object { $_ }); extDrawn = @($drawn | Where-Object { $_ -eq 'ui overlay drawn runs=4 instances=22' }); extCleared = @($cleared)
        rustLines = $rust; csharpLines = $csharp
        csharpSha256 = (Get-TextSha256 ($csharp -join "`n")); rustSha256 = (Get-TextSha256 ($rust -join "`n"))
    }
}

# ---------------------------------------------------------------- main
$finalSummary = [ordered]@{
    round = 'Round 71'; task = 'R71 G validation: D6 opt-in strict integrity closure + explicit teardown logs on the real muted client (exe G, no source rebuild)'
    started = (Get-Date).ToString('o'); ticks = $Ticks; casesRequested = @(); cases = @(); replayVerify = [ordered]@{}; checks = @()
}
$exitCode = 0
$script:ForegroundRetryNotes = New-Object System.Collections.ArrayList
$allCases = @('control', 'strict-overlay', 'strict-objectext-advanced', 'legacy-overlay', 'strict-tamper-runtimeconfig', 'strict-tamper-dependency', 'strict-missing-hash', 'strict-missing-dependency')
if ($Cases.Count -eq 0) { $Cases = $allCases }
foreach ($c in $Cases) { if ($allCases -notcontains $c) { throw "unknown case '$c' (known: $($allCases -join ', '))" } }
$finalSummary.casesRequested = @($Cases)
$script:CliDir = Join-Path $WorkDir 'cli'
$script:RunDir = Join-Path $WorkDir 'runs'
$script:spawnIni = @"
[Settings]
Name=OreoD6Strict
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
$script:configText = ''
$script:mapSource = $null

try {
    if (-not (Test-Path -LiteralPath $ExePath)) { throw "real client executable not found: $ExePath" }
    if (-not (Test-Path -LiteralPath (Join-Path $Ra2Dir 'ra2md.mix'))) { throw "retail Data directory not found or missing ra2md.mix: $Ra2Dir" }
    $ExePath = (Resolve-Path -LiteralPath $ExePath).Path
    $Ra2Dir = (Resolve-Path -LiteralPath $Ra2Dir).Path
    $exeInfo = Get-Item -LiteralPath $ExePath
    $exeSha = Get-FileSha256 $ExePath
    if ($exeSha -ne $ExpectedExeSha256) { throw "exe SHA-256 $exeSha differs from pinned final exe $ExpectedExeSha256; refusing to run" }
    # Static audit of the helper's P/Invoke imports: only targeted window-message
    # and read-only query APIs may be imported; no CUA/global input anywhere.
    $helperText = [IO.File]::ReadAllText($helperPath)
    $imports = @([regex]::Matches($helperText, 'static extern\s+[A-Za-z0-9_<>\[\]]+\s+([A-Za-z0-9_]+)\s*\(') | ForEach-Object { $_.Groups[1].Value } | Sort-Object -Unique)
    $entryPoints = @([regex]::Matches($helperText, 'EntryPoint\s*=\s*"([^"]+)"') | ForEach-Object { $_.Groups[1].Value })
    $allImports = @($imports + $entryPoints | Sort-Object -Unique)
    $bannedFound = @($allImports | Where-Object { $bannedApis -contains $_ })
    if ($bannedFound.Count -ne 0) { throw "helper imports banned global-input/activation API(s): $($bannedFound -join ', ')" }
    if ($allImports -notcontains 'PostMessageW') { throw 'helper does not import PostMessageW' }
    $finalSummary['exePath'] = $ExePath; $finalSummary['exeBytes'] = $exeInfo.Length; $finalSummary['exeMtime'] = $exeInfo.LastWriteTime.ToString('o'); $finalSummary['exeSha256'] = $exeSha
    $finalSummary['helper'] = [ordered]@{ path = $helperPath; sha256 = (Get-FileSha256 $helperPath); importedApis = @($allImports); bannedApisChecked = $bannedApis; bannedFound = @(); usesSendInput = $false; usesSetForegroundWindow = $false }
    $script:cryptoText = $null
    Write-Output '== R71 d6-strict-G: D6 strict integrity closure + explicit teardown on the real muted client (exe G) =='
    Write-Output ("client: {0} bytes={1} mtime={2} sha256={3}" -f $ExePath, $exeInfo.Length, $exeInfo.LastWriteTime.ToString('o'), $exeSha)
    Write-Output ("helper imports: {0}" -f ($allImports -join ', '))
    Write-Output ("canonical pins: bridge={0} uiOverlayPack={1} objectExtAdvancedPack={2}" -f $ExpectedBridgeSha256, $ExpectedUiOverlayPackSha256, $ExpectedObjectExtAdvancedPackSha256)

    foreach ($d in @($WorkDir, $EvidenceDir, $script:CliDir, $script:RunDir, (Join-Path $EvidenceDir 'logs'))) { New-Item -ItemType Directory -Force -Path $d | Out-Null }
    $mapGenDir = Join-Path $WorkDir 'mapgen'
    if (Test-Path -LiteralPath $mapGenDir) { Remove-Item -LiteralPath $mapGenDir -Recurse -Force }
    New-Item -ItemType Directory -Force -Path $mapGenDir | Out-Null
    $script:configText = "[paths]`r`nra2_dir = `"$($Ra2Dir.Replace('\', '\\'))`"`r`nsettings_dir = `".`"`r`n"
    Write-TextFile (Join-Path $mapGenDir 'config.toml') $script:configText
    Write-TextFile (Join-Path $mapGenDir 'input.sed') "[RandomMap]`r`nWidth=0`r`nHeight=0`r`nNumPlayers=2`r`nSeed=4242`r`nMapType=1`r`nTheater=0`r`nVeraFair=yes`r`n"
    $mapOut = Join-Path $WorkDir 'generated-spawnmap.yrm'
    if (Test-Path -LiteralPath $mapOut) { Remove-Item -LiteralPath $mapOut -Force }
    Write-Output '--- map ---'
    $gen = Invoke-ClientCli 'generate-map' @('--generate-map', '--sed', (Join-Path $mapGenDir 'input.sed'), '--output', $mapOut, '--no-mod') $mapGenDir
    if ($gen.ExitCode -ne 0) { throw "--generate-map failed ($($gen.ExitCode)): $($gen.Stderr)" }
    if (-not (Test-Path -LiteralPath $mapOut)) { throw '--generate-map reported success but wrote no file' }
    $script:mapSource = $mapOut
    $mapSha = Get-FileSha256 $mapSource
    Write-Output "generated map: $mapOut bytes=$((Get-Item -LiteralPath $mapOut).Length) sha256=$mapSha"
    Write-Output "generate-map receipt: $($gen.Stdout)"
    $finalSummary['map'] = [ordered]@{ sha256 = $mapSha; bytes = (Get-Item -LiteralPath $mapSource).Length; seed = 4242 }
    $finalSummary['packSources'] = [ordered]@{
        uiOverlay = [ordered]@{ path = (Join-Path $RepoRoot $specOverlay.SrcRel); dllSha256 = (Get-FileSha256 (Join-Path $RepoRoot ($specOverlay.SrcRel + '\' + $specOverlay.Dll))) }
        objectExtAdvanced = [ordered]@{ path = (Join-Path $RepoRoot $specAdvanced.SrcRel); dllSha256 = (Get-FileSha256 (Join-Path $RepoRoot ($specAdvanced.SrcRel + '\' + $specAdvanced.Dll))) }
        bridge = [ordered]@{ path = (Join-Path $RepoRoot 'ext-coreclr-bridge\target\release\oreo_coreclr_bridge.dll'); dllSha256 = (Get-FileSha256 (Join-Path $RepoRoot 'ext-coreclr-bridge\target\release\oreo_coreclr_bridge.dll')) }
    }

    $controlHash = ''
    $controlNorm = ''
    $tamperSkippedHash = ''
    $overlayStrictHash = ''
    $advancedStrictHash = ''

    foreach ($case in $Cases) {
        Write-Output ''
        Write-Output "================ case: $case ================"
        $dir = Join-Path $WorkDir $case
        if (Test-Path -LiteralPath $dir) { Remove-Item -LiteralPath $dir -Recurse -Force }
        Initialize-PlayerDir $dir
        $entry = [ordered]@{ id = $case; ok = $false; kind = '' }
        $finalSummary.cases += $entry

        if ($case -eq 'control') {
            $entry.kind = 'stock-control'
            $rr = Invoke-ClientRunWithForegroundRetry -Label 'control' -Dir $dir -Trace $false -MaxAttempts $ForegroundAttempts
            $ev = Read-RunEvidence -Label 'control' -Dir $dir -RunResult $rr
            $facts = Get-LoaderFacts $ev
            Assert-True ($ev.ExtLines.Count -eq 0) "control log unexpectedly mentions oreo_ext: $($ev.ExtLines -join ' | ')"
            Assert-True ($ev.UiLines.Count -eq 0) 'control log unexpectedly mentions oreo_ext_ui'
            Assert-True ($rr.Run.entryShutdownCount -eq 0) "control entry teardown count $($rr.Run.entryShutdownCount) != 0 for stock run"
            Assert-True ($facts.shutdownLines.Count -eq 0) "control log unexpectedly has oreo_ext shutdown line(s): $($facts.shutdownLines -join ' | ')"
            if ($ev.Raw -match '\[UI-OVERLAY\]|\[CLIENT-PROBE\]') { throw 'control log unexpectedly contains managed overlay/probe lines' }
            $controlHash = $ev.FinalStateHash
            $controlNorm = $ev.NormalizedReplaySha256
            $entry.ok = $true
            $entry.finalStateHash = $controlHash
            $entry.logBytes = $ev.LogBytes
            $entry.replaySha256 = $ev.ReplaySha256; $entry.normalizedReplaySha256 = $ev.NormalizedReplaySha256
            $entry.run = [ordered]@{ pid = $rr.Run.pid; exitCode = $ev.ExitCode; frames = [int]$ev.Result.frames; seconds = $rr.Run.elapsedSeconds; logBytes = $ev.LogBytes; finalStateHash = $controlHash; replaySha256 = $ev.ReplaySha256; normalizedReplaySha256 = $ev.NormalizedReplaySha256; oreoExtLines = 0; uiLines = 0; foregroundUnchanged = $rr.Run.foregroundUnchanged; windowHidden = $(if ($null -ne $rr.Run['windowAtInput']) { -not $rr.Run['windowAtInput'].visible } else { $false }) }
            Write-Output "PASS control: stock client exit=0 frames=$($ev.Result.frames) final_state_hash=$controlHash log_bytes=$($ev.LogBytes) no oreo_ext lines; entry_shutdown=[$($rr.Run.entryShutdownLine)] oreo_ext_shutdown_lines=0; muted clean"
        }
        elseif ($case -eq 'strict-overlay' -or $case -eq 'legacy-overlay') {
            $strict = ($case -eq 'strict-overlay')
            $entry.kind = if ($strict) { 'coreclr-strict-positive-overlay' } else { 'coreclr-legacy-compat-overlay' }
            $inst = Install-CoreClrPack -Dir $dir -Spec $specOverlay
            $closure = @(Get-StrictClosure $inst)
            $hashes = [ordered]@{}
            foreach ($a in $closure) { $hashes[$a.path] = $a.sha256 }
            if ($strict) {
                $doc = New-ManifestDocument -Install $inst -Spec $specOverlay -Strict $true -Hashes $hashes
                $expectHashes = @($closure)
            } else {
                # Historical staged manifest shape: bridge + pack only, no policy.
                $legacyHashes = [ordered]@{}
                $legacyHashes[$inst.BridgeRel] = $inst.BridgeSha256
                $legacyHashes[$inst.PackRel] = $inst.PackSha256
                $doc = New-ManifestDocument -Install $inst -Spec $specOverlay -Strict $false -Hashes $legacyHashes
                $expectHashes = @($closure[0], $closure[1])
            }
            $manifestSha = Write-Manifest -Install $inst -Doc $doc
            $entry.manifestSha256 = $manifestSha; $entry.manifestPath = $inst.ManifestPath; $entry.integrity = $(if ($strict) { 'strict' } else { 'legacy (omitted)' })
            $entry.closure = @($closure | ForEach-Object { [ordered]@{ path = $_.path; display = $_.display; bytes = $_.bytes; sha256 = $_.sha256; hashed = ($hashes.Contains($_.path)) } })
            Write-Output ("manifest: {0} sha256={1} policy={2} hashed={3}/{4} closure artifacts" -f $inst.ManifestPath, $manifestSha, $entry.integrity, $hashes.Count, $closure.Count)
            foreach ($a in $closure) { Write-Output ("  closure {0}  {1}  {2}  hashed={3}" -f $a.sha256, $a.bytes, $a.display, $hashes.Contains($a.path)) }
            $injector = {
                param($ctx)
                $h = $ctx.Handle; $log = $ctx.LogPath
                $m = Send-VeraOsMouseMessage -Handle $h -Action Move -X 96 -Y 125 -Buttons None
                [void]$ctx.Events.Add([ordered]@{ seq = $ctx.Events.Count; tMs = [math]::Round($ctx.Clock.Elapsed.TotalMilliseconds, 1); kind = 'post'; data = $m })
                if (-not $m.ok) { throw 'hover move post failed' }
                [void](Wait-LogGate $ctx 'hover-enter-center' '^ui pointer hover serial=3 enter=1 x=96 y=125$' 1 8000)
                $d = Send-VeraOsMouseMessage -Handle $h -Action LeftDown -X 96 -Y 125 -Buttons Left
                [void]$ctx.Events.Add([ordered]@{ seq = $ctx.Events.Count; tMs = [math]::Round($ctx.Clock.Elapsed.TotalMilliseconds, 1); kind = 'post'; data = $d })
                if (-not $d.ok) { throw 'left down post failed' }
                $u = Send-VeraOsMouseMessage -Handle $h -Action LeftUp -X 96 -Y 125 -Buttons None
                [void]$ctx.Events.Add([ordered]@{ seq = $ctx.Events.Count; tMs = [math]::Round($ctx.Clock.Elapsed.TotalMilliseconds, 1); kind = 'post'; data = $u })
                if (-not $u.ok) { throw 'left up post failed' }
                [void](Wait-LogGate $ctx 'toggle-1' '^\[UI-OVERLAY\] toggle node=overlay\.toggle from=Toggle to=Toggled clicks=1 generation=1 frame=\d+$' 1 9000)
                [void](Wait-LogGate $ctx 'applied-toggled-22' '^ui overlay applied gen=1 applied=1 nodes=3 runs=4 instances=22 frame=2560x1440$' 1 9000)
                Send-KeyEdge -Ctx $ctx -VirtualKey 0x09 -ScanCode 0x0F -HoldMs 30
                [void](Wait-LogGate $ctx 'key-tab' '^ui key key=Tab consumed=1 focus=3$' 1 8000)
                Start-Sleep -Milliseconds 80
                Send-KeyEdge -Ctx $ctx -VirtualKey 0x1B -ScanCode 0x01 -HoldMs 30
                [void](Wait-LogGate $ctx 'key-escape-clears-focus' '^ui key key=Escape consumed=1 focus=none$' 1 8000)
                Start-Sleep -Milliseconds 180
            }
            $rr = Invoke-ClientRunWithForegroundRetry -Label $case -Dir $dir -Trace $true -Injector $injector -MaxAttempts $ForegroundAttempts
            $ev = Read-RunEvidence -Label $case -Dir $dir -RunResult $rr
            $facts = Get-LoaderFacts $ev
            Assert-StrictPositive -Label $case -Evidence $ev -Facts $facts -Install $inst -Closure $expectHashes -Strict $strict
            $behavior = Assert-OverlayBehavior -Label $case -Evidence $ev
            Assert-True ($ev.FinalStateHash -ne $controlHash) "[$case] extension loaded but final state hash equals stock control ($controlHash)"
            Assert-True ($rr.Run['windowAtInput'].visible -eq $false) "[$case] client window unexpectedly visible"
            $entry.finalStateHash = $ev.FinalStateHash
            $entry.loader = [ordered]@{ verifiedLines = @($facts.verifiedLines); summaryLines = @($facts.summaryLines); loadedLines = @($facts.loadedLines); preflightLines = @($facts.preflightLines); layoutLines = @($facts.layoutLines); errorLines = @($facts.errorLines) }
            $entry.behavior = [ordered]@{ register = $behavior.registerLines; toggle = $behavior.toggleLines; extApplied = $behavior.extApplied; extDrawn = $behavior.extDrawn; extCleared = $behavior.extCleared; rustLineCount = $behavior.rustLines.Count; csharpLineCount = $behavior.csharpLines.Count; rusticSha256 = $behavior.rustSha256; csharpSha256 = $behavior.csharpSha256 }
            $entry.run = [ordered]@{ pid = $rr.Run.pid; exitCode = $ev.ExitCode; frames = [int]$ev.Result.frames; seconds = $rr.Run.elapsedSeconds; logBytes = $ev.LogBytes; finalStateHash = $ev.FinalStateHash; replaySha256 = $ev.ReplaySha256; normalizedReplaySha256 = $ev.NormalizedReplaySha256; windowHidden = (-not $rr.Run['windowAtInput'].visible); foregroundUnchanged = $rr.Run.foregroundUnchanged; pumpDiagnostic = $rr.Run['pumpDiagnostic']; events = $rr.Run.events }
            if ($strict) { $overlayStrictHash = $ev.FinalStateHash } else { Assert-True ($ev.FinalStateHash -eq $overlayStrictHash) "[$case] legacy run final hash $($ev.FinalStateHash) differs from strict overlay run $overlayStrictHash" }
            Write-Output "PASS $case load: strict=$strict verified=$($facts.verifiedLines.Count) summary=[$($facts.summaryLines[0])] loaded=[$($facts.loadedLines[0])] entry_shutdown=[$($rr.Run.entryShutdownLine)] oreo_ext_shutdown=[$($facts.shutdownLines[0])]"
            Write-Output "PASS $case overlay behavior: C# Toggle->Toggled -> applied/drawn instances=22 -> Tab/Escape consumed -> cleared inactive; final_state_hash=$($ev.FinalStateHash) (control=$controlHash)"
            foreach ($ln in $behavior.csharpLines) { Write-Output ("  CSHARP " + $ln) }
            if (-not $SkipReplayVerify) {
                $r1 = Invoke-ReplayCheck -Label ($case + '-with-ext') -ReplayPath $ev.ReplayPath -WithExt $true -ExpectExit 0 -ExpectHash $ev.FinalStateHash -ManifestPath $inst.ManifestPath
                $r2 = Invoke-ReplayCheck -Label ($case + '-noext') -ReplayPath $ev.ReplayPath -WithExt $false -ExpectExit 1 -ExpectHash ''
                $finalSummary.replayVerify[$case + '-with-ext'] = $r1; $finalSummary.replayVerify[$case + '-noext'] = $r2
                $entry.replayVerify = [ordered]@{ withExt = $r1; noext = $r2 }
                Write-Output "PASS $case replay-verify: replay passes with the manifest ($($ev.FinalStateHash)) and is rejected without the pack"
            }
            $entry.ok = $true
        }
        elseif ($case -eq 'strict-objectext-advanced') {
            $entry.kind = 'coreclr-strict-positive-objectext-advanced'
            $inst = Install-CoreClrPack -Dir $dir -Spec $specAdvanced
            $closure = @(Get-StrictClosure $inst)
            $hashes = [ordered]@{}
            foreach ($a in $closure) { $hashes[$a.path] = $a.sha256 }
            $doc = New-ManifestDocument -Install $inst -Spec $specAdvanced -Strict $true -Hashes $hashes
            $manifestSha = Write-Manifest -Install $inst -Doc $doc
            $entry.manifestSha256 = $manifestSha; $entry.manifestPath = $inst.ManifestPath; $entry.integrity = 'strict'
            $entry.closure = @($closure | ForEach-Object { [ordered]@{ path = $_.path; display = $_.display; bytes = $_.bytes; sha256 = $_.sha256; hashed = $true } })
            Write-Output ("manifest: {0} sha256={1} policy=strict hashed={2}/{3} closure artifacts" -f $inst.ManifestPath, $manifestSha, $hashes.Count, $closure.Count)
            foreach ($a in $closure) { Write-Output ("  closure {0}  {1}  {2}" -f $a.sha256, $a.bytes, $a.display) }
            # The sample's verbose ANIM/ADV/ALPHA/SURVIVOR trace is opt-in behind
            # OREO_OBJEXT_ADV_TRACE=1 (same knob the R64 advanced E2E uses).
            $rr = Invoke-ClientRunWithForegroundRetry -Label $case -Dir $dir -Trace $false -AdvTrace $true -MaxAttempts $ForegroundAttempts
            $ev = Read-RunEvidence -Label $case -Dir $dir -RunResult $rr
            $facts = Get-LoaderFacts $ev
            Assert-StrictPositive -Label $case -Evidence $ev -Facts $facts -Install $inst -Closure $closure -Strict $true
            $anim = @($facts.csharpAdvancedLines | Where-Object { $_ -match '^ANIM update handle=\d+ ' })
            $adv = @($facts.csharpAdvancedLines | Where-Object { $_ -match '^ADV update handle=\d+ ticks=' })
            $alpha = @($facts.csharpAdvancedLines | Where-Object { $_ -match '^ALPHA ok handle=\d+ ' })
            $survivor = @($facts.csharpAdvancedLines | Where-Object { $_ -match '^SURVIVOR handle=\d+ ' })
            # Verbose traces are opt-in (OREO_OBJEXT_ADV_TRACE=1, default off).
            # With it enabled at 180 ticks the large log rotates into *.log.gz,
            # and Read-AllClientLogs aggregates every rotated segment.  The
            # generated relay's contained-exception line for AlphaThrowingExt is
            # logged independently of the trace knob.
            $containedAlpha = @($facts.csharpAdvancedLines | Where-Object { $_ -match "^\[OreoObjectExtension\] callback failed and was contained: type='ObjectExtAdvanced\.AlphaThrowingExt' category=Techno handle=\d+ hook=OnTechnoUpdate frame=\d+ error=System\.InvalidOperationException" })
            Assert-True ($containedAlpha.Count -ge 1) "[$case] no contained C# AlphaThrowingExt OnTechnoUpdate callback lines (managed object-extension hooks did not execute)"
            Assert-True ($anim.Count -ge 1) "[$case] no C# ANIM update callback lines with OREO_OBJEXT_ADV_TRACE=1"
            Assert-True ($adv.Count -ge 1) "[$case] no C# ADV update callback lines with OREO_OBJEXT_ADV_TRACE=1"
            Assert-True ($alpha.Count -ge 1) "[$case] no C# ALPHA ok callback lines with OREO_OBJEXT_ADV_TRACE=1"
            Assert-True ($survivor.Count -ge 1) "[$case] no C# SURVIVOR callback lines with OREO_OBJEXT_ADV_TRACE=1"
            Assert-True ($ev.FinalStateHash -ne $controlHash) "[$case] extension loaded but final state hash equals stock control ($controlHash)"
            $advancedStrictHash = $ev.FinalStateHash
            $entry.finalStateHash = $ev.FinalStateHash
            $entry.loader = [ordered]@{ verifiedLines = @($facts.verifiedLines); summaryLines = @($facts.summaryLines); loadedLines = @($facts.loadedLines); preflightLines = @($facts.preflightLines); layoutLines = @($facts.layoutLines); errorLines = @($facts.errorLines) }
            $entry.behavior = [ordered]@{ containedAlphaExceptionLines = $containedAlpha.Count; verboseTraceEnv = 'OREO_OBJEXT_ADV_TRACE=1'; verboseTraceLines = [ordered]@{ animUpdate = $anim.Count; advUpdate = $adv.Count; alphaOk = $alpha.Count; survivor = $survivor.Count }; samples = @($containedAlpha | Select-Object -First 3); animSample = $anim[0]; advSample = $adv[0]; alphaSample = $alpha[0]; survivorSample = $survivor[0]; csharpAdvancedLineCount = $facts.csharpAdvancedLines.Count; rotatedLogSegmentsRead = @(Get-ChildItem -LiteralPath (Join-Path $dir 'logs') -Filter '*.gz' -File | ForEach-Object { $_.Name }) }
            $entry.run = [ordered]@{ pid = $rr.Run.pid; exitCode = $ev.ExitCode; frames = [int]$ev.Result.frames; seconds = $rr.Run.elapsedSeconds; logBytes = $ev.LogBytes; finalStateHash = $ev.FinalStateHash; replaySha256 = $ev.ReplaySha256; normalizedReplaySha256 = $ev.NormalizedReplaySha256; windowHidden = $(if ($null -ne $rr.Run['windowAtInput']) { -not $rr.Run['windowAtInput'].visible } else { $true }); foregroundUnchanged = $rr.Run.foregroundUnchanged; events = $rr.Run.events }
            Write-Output "PASS $case load: strict=True verified=$($facts.verifiedLines.Count) summary=[$($facts.summaryLines[0])] loaded=[$($facts.loadedLines[0])] preflight=[$($facts.preflightLines[0])] entry_shutdown=[$($rr.Run.entryShutdownLine)] oreo_ext_shutdown=[$($facts.shutdownLines[0])]"
            Write-Output "PASS $case C# behavior: ANIM update=$($anim.Count) ADV update=$($adv.Count) ALPHA ok=$($alpha.Count) SURVIVOR=$($survivor.Count) contained AlphaThrowingExt exception callbacks=$($containedAlpha.Count) (OREO_OBJEXT_ADV_TRACE=1; rotated log segments included); final_state_hash=$($ev.FinalStateHash) (control=$controlHash)"
            Write-Output ("  sample " + $anim[0]); Write-Output ("  sample " + $adv[0]); Write-Output ("  sample " + $alpha[0]); Write-Output ("  sample " + $survivor[0])
            foreach ($cl in @($containedAlpha | Select-Object -First 3)) { Write-Output ("  CSHARP " + $cl) }
            if (-not $SkipReplayVerify) {
                $r1 = Invoke-ReplayCheck -Label ($case + '-with-ext') -ReplayPath $ev.ReplayPath -WithExt $true -ExpectExit 0 -ExpectHash $ev.FinalStateHash -ManifestPath $inst.ManifestPath
                $r2 = Invoke-ReplayCheck -Label ($case + '-noext') -ReplayPath $ev.ReplayPath -WithExt $false -ExpectExit 1 -ExpectHash ''
                $finalSummary.replayVerify[$case + '-with-ext'] = $r1; $finalSummary.replayVerify[$case + '-noext'] = $r2
                $entry.replayVerify = [ordered]@{ withExt = $r1; noext = $r2 }
                Write-Output "PASS $case replay-verify: replay passes with the strict manifest ($($ev.FinalStateHash)) and is rejected without the pack"
            }
            $entry.ok = $true
        }
        elseif ($case -in @('strict-tamper-runtimeconfig', 'strict-tamper-dependency')) {
            $isRuntimeConfig = ($case -eq 'strict-tamper-runtimeconfig')
            $entry.kind = if ($isRuntimeConfig) { 'coreclr-strict-negative-tampered-runtimeconfig' } else { 'coreclr-strict-negative-tampered-dependency-dll' }
            $inst = Install-CoreClrPack -Dir $dir -Spec $specOverlay
            $closure = @(Get-StrictClosure $inst)
            $hashes = [ordered]@{}
            foreach ($a in $closure) { $hashes[$a.path] = $a.sha256 }
            $doc = New-ManifestDocument -Install $inst -Spec $specOverlay -Strict $true -Hashes $hashes
            $manifestSha = Write-Manifest -Install $inst -Doc $doc
            $targetRel = if ($isRuntimeConfig) { $inst.RuntimeConfigRel } else { 'packs/ui-overlay/UiOverlayDemo.dll' }
            $targetFull = Join-Path $inst.ExtDir ($targetRel -replace '/', '\')
            $expectedSha = $hashes[$targetRel]
            $index = -1
            for ($i = 0; $i -lt $closure.Count; $i++) { if ($closure[$i].path -eq $targetRel) { $index = $i } }
            Assert-True ($index -ge 0) "[$case] internal: target $targetRel not in closure"
            # Tamper AFTER the manifest was computed from pristine files.
            [IO.File]::AppendAllText($targetFull, "`n; tampered after manifest generation for $case`n", $utf8)
            $tamperedSha = Get-FileSha256 $targetFull
            Assert-True ($tamperedSha -ne $expectedSha) "[$case] tamper did not change the file hash"
            $entry.manifestSha256 = $manifestSha; $entry.manifestPath = $inst.ManifestPath; $entry.integrity = 'strict'
            $entry.tamper = [ordered]@{ path = $targetRel; expectedSha256 = $expectedSha; tamperedSha256 = $tamperedSha; changedBytes = (([IO.FileInfo]$targetFull).Length - $closure[$index].bytes); mismatchAtVerifiedCount = $index }
            $entry.closure = @($closure | ForEach-Object { [ordered]@{ path = $_.path; display = $_.display; sha256 = $_.sha256 } })
            Write-Output ("manifest: {0} sha256={1} policy=strict; tampered {2}: expected={3} actual={4} (closure index {5})" -f $inst.ManifestPath, $manifestSha, $targetRel, $expectedSha, $tamperedSha, $index)
            $rr = Invoke-ClientRunWithForegroundRetry -Label $case -Dir $dir -Trace $true -MaxAttempts $ForegroundAttempts
            $ev = Read-RunEvidence -Label $case -Dir $dir -RunResult $rr
            $facts = Get-LoaderFacts $ev
            Assert-True ($facts.loadedLines.Count -eq 0) "[$case] a runtime was reported loaded despite the tamper: $($facts.loadedLines -join ' | ')"
            Assert-True ($facts.mismatchLines.Count -eq 1) "[$case] expected exactly one manifest sha256 mismatch line, got $($facts.mismatchLines.Count)"
            $expectMismatch = "manifest sha256 mismatch for $($inst.Prefix)$($closure[$index].display)" + ": expected $expectedSha, actual $tamperedSha"
            Assert-True ($facts.mismatchLines[0] -eq $expectMismatch) "[$case] mismatch line mismatch: got '$($facts.mismatchLines[0])', expected '$expectMismatch'"
            Assert-True ($facts.failedLines.Count -eq 0 -and $facts.manifestErrors.Count -eq 0) "[$case] unexpected other loader diagnostic: $($facts.manifestErrors -join ' | ')"
            Assert-True ($facts.verifiedLines.Count -eq $index) "[$case] expected $index verified lines before mismatch, got $($facts.verifiedLines.Count)"
            $expectedVerified = @($closure[0..($index - 1)] | ForEach-Object { 'manifest sha256 verified for ' + $inst.Prefix + $_.display + ': ' + $_.sha256 })
            for ($i = 0; $i -lt $expectedVerified.Count; $i++) { if ($facts.verifiedLines[$i] -ne $expectedVerified[$i]) { throw "[$case] verified line $($i + 1) mismatch: '$($facts.verifiedLines[$i])' vs '$($expectedVerified[$i])'" } }
            Assert-True ($facts.summaryLines.Count -eq 0) "[$case] manifest hashes verified summary must not be logged after a mismatch"
            Assert-True ($facts.preflightLines.Count -eq 1) "[$case] expected exactly one preflight line, got $($facts.preflightLines.Count)"
            Assert-True ($facts.preflightLines[0] -eq 'native extensions preflight: 1 runtime(s) planned, 0 loaded, capabilities 0x0000000000000000 (fail-open: no runtime active)') "[$case] unexpected preflight line: $($facts.preflightLines[0])"
            Assert-True ($facts.layoutLines.Count -eq 1) "[$case] expected the coreclr layout preflight line before verification, got $($facts.layoutLines.Count)"
            Assert-True ($facts.csharpOverlayLines.Count -eq 0) "[$case] C# [UI-OVERLAY] lines executed despite tamper: $($facts.csharpOverlayLines -join ' | ')"
            Assert-True ($facts.csharpAdvancedLines.Count -eq 0) "[$case] managed callback lines executed despite tamper"
            Assert-True ($ev.UiLines.Count -eq 0) "[$case] oreo_ext_ui overlay lines present despite tamper: $($ev.UiLines -join ' | ')"
            Assert-True ($rr.Run.entryShutdownCount -eq 0) "[$case] entry teardown count $($rr.Run.entryShutdownCount) != 0 for a skipped runtime"
            Assert-True ($facts.shutdownLines.Count -eq 0) "[$case] unexpected oreo_ext shutdown line for a skipped runtime: $($facts.shutdownLines -join ' | ')"
            # Runtime was planned (so the extension session identity enters the
            # startup hash) but skipped before any DLL load.  Prove the simulation
            # itself is stock by comparing the normalized replay (state hashes
            # zeroed) with the stock control; the raw final hash legitimately
            # differs from the no-manifest control and is identical across both
            # tampered variants.
            Assert-True ($ev.NormalizedReplaySha256 -eq $controlNorm) "[$case] normalized replay $($ev.NormalizedReplaySha256) differs from stock control $controlNorm (simulation trajectory was not stock)"
            if ($tamperSkippedHash -eq '') { $tamperSkippedHash = $ev.FinalStateHash }
            else { Assert-True ($ev.FinalStateHash -eq $tamperSkippedHash) "[$case] skipped-runtime final hash $($ev.FinalStateHash) differs from the other tampered strict run $tamperSkippedHash" }
            $entry.finalStateHash = $ev.FinalStateHash
            $entry.loader = [ordered]@{ verifiedLines = @($facts.verifiedLines); mismatchLines = @($facts.mismatchLines); summaryLines = @($facts.summaryLines); loadedLines = @($facts.loadedLines); preflightLines = @($facts.preflightLines); layoutLines = @($facts.layoutLines); errorLines = @($facts.errorLines); csharpOverlayLines = @($facts.csharpOverlayLines); oreoExtUiLines = @($ev.UiLines) }
            $entry.run = [ordered]@{ pid = $rr.Run.pid; exitCode = $ev.ExitCode; frames = [int]$ev.Result.frames; seconds = $rr.Run.elapsedSeconds; logBytes = $ev.LogBytes; finalStateHash = $ev.FinalStateHash; normalizedReplayMatchesControl = ($ev.NormalizedReplaySha256 -eq $controlNorm); stockControlFinalStateHash = $controlHash; rawFinalHashEqualsControl = ($ev.FinalStateHash -eq $controlHash); note = 'planned-but-skipped extension identity enters the replay startup hash; normalized replay is byte-identical to the stock control and the raw final hash is identical across both tampered variants'; replaySha256 = $ev.ReplaySha256; normalizedReplaySha256 = $ev.NormalizedReplaySha256; windowHidden = $(if ($null -ne $rr.Run['windowAtInput']) { -not $rr.Run['windowAtInput'].visible } else { $true }); foregroundUnchanged = $rr.Run.foregroundUnchanged; events = $rr.Run.events }
            Write-Output "PASS $case fail-closed: verified=$($facts.verifiedLines.Count) then ERROR [$($facts.mismatchLines[0])]"
            Write-Output "PASS $case no runtime load: loadedLines=0 csharpOverlayLines=0 oreo_ext_ui=0 preflight=[$($facts.preflightLines[0])] entry_shutdown=[$($rr.Run.entryShutdownLine)] oreo_ext_shutdown_lines=0 normalized_replay=$($ev.NormalizedReplaySha256) (byte-identical to stock control beyond state hashes); final_state_hash=$($ev.FinalStateHash) (planned-but-skipped startup identity; stock control hash=$controlHash); client exit=0 frames=$($ev.Result.frames) muted clean"
            $entry.ok = $true
        }
        elseif ($case -eq 'strict-missing-hash' -or $case -eq 'strict-missing-dependency') {
            $isMissingFile = ($case -eq 'strict-missing-dependency')
            $entry.kind = if ($isMissingFile) { 'coreclr-strict-negative-missing-dependency-file' } else { 'coreclr-strict-negative-missing-hash-entry' }
            $inst = Install-CoreClrPack -Dir $dir -Spec $specOverlay
            $closure = @(Get-StrictClosure $inst)
            $hashes = [ordered]@{}
            foreach ($a in $closure) { $hashes[$a.path] = $a.sha256 }
            if (-not $isMissingFile) {
                # Manifest-level preflight: strict requires every closure hash.
                $removedRel = $inst.RuntimeConfigRel
                $removedSha = $hashes[$removedRel]
                $ordered = [ordered]@{}
                foreach ($k in @($hashes.Keys)) { if ($k -ne $removedRel) { $ordered[$k] = $hashes[$k] } }
                $doc = New-ManifestDocument -Install $inst -Spec $specOverlay -Strict $true -Hashes $ordered
                $manifestSha = Write-Manifest -Install $inst -Doc $doc
                $entry.mutation = [ordered]@{ kind = 'hash entry removed from strict manifest'; removedPath = $removedRel; removedSha256 = $removedSha; remainingHashes = $ordered.Count }
            } else {
                $doc = New-ManifestDocument -Install $inst -Spec $specOverlay -Strict $true -Hashes $hashes
                $manifestSha = Write-Manifest -Install $inst -Doc $doc
                $removedRel = 'packs/ui-overlay/UiOverlayDemo.dll'
                $removedFull = Join-Path $inst.ExtDir ($removedRel -replace '/', '\')
                $removedSha = $hashes[$removedRel]
                Remove-Item -LiteralPath $removedFull -Force
                Assert-True (-not (Test-Path -LiteralPath $removedFull)) "[$case] failed to remove $removedFull"
                $entry.mutation = [ordered]@{ kind = 'deps-listed managed assembly deleted from disk after manifest generation'; removedPath = $removedRel; removedSha256 = $removedSha; manifestStillDeclaresHash = $true }
            }
            $entry.manifestSha256 = $manifestSha; $entry.manifestPath = $inst.ManifestPath; $entry.integrity = 'strict'
            $entry.closure = @($closure | ForEach-Object { [ordered]@{ path = $_.path; display = $_.display; sha256 = $_.sha256 } })
            Write-Output ("manifest: {0} sha256={1} policy=strict; mutation={2} ({3})" -f $inst.ManifestPath, $manifestSha, $entry.mutation.kind, $removedRel)
            $rr = Invoke-ClientRunWithForegroundRetry -Label $case -Dir $dir -Trace $true -MaxAttempts $ForegroundAttempts
            $ev = Read-RunEvidence -Label $case -Dir $dir -RunResult $rr
            $facts = Get-LoaderFacts $ev
            Assert-True ($facts.loadedLines.Count -eq 0) "[$case] a runtime was reported loaded despite the invalid strict manifest: $($facts.loadedLines -join ' | ')"
            Assert-True ($facts.verifiedLines.Count -eq 0) "[$case] hash verification started despite manifest preflight rejection: $($facts.verifiedLines -join ' | ')"
            Assert-True ($facts.layoutLines.Count -eq 0) "[$case] coreclr layout line present; load_state must not run for an empty plan"
            Assert-True ($facts.preflightLines.Count -eq 0) "[$case] preflight summary present; load_state must not run for an empty plan"
            Assert-True ($facts.mismatchLines.Count -eq 0 -and $facts.failedLines.Count -eq 0) "[$case] unexpected hash mismatch lines"
            # Auto-discovery scans "Mods" and then "mods"; on a case-insensitive
            # Windows volume both name the same rejected directory, so the
            # manifest preflight error is logged twice (once per spelling).
            Assert-True ($facts.manifestErrors.Count -eq 2) "[$case] expected two manifest preflight error lines (Mods/mods alias), got $($facts.manifestErrors.Count): $($facts.manifestErrors -join ' | ')"
            foreach ($candidateErr in $facts.manifestErrors) {
                $err = $candidateErr
                Assert-True ($err -match '^native extension manifest .*manifest\.json failed: ') "[$case] unexpected manifest error shape: $err"
                if ($isMissingFile) {
                    Assert-True ($err.Contains('integrity strict: dependency asset "UiOverlayDemo.dll" listed by ')) "[$case] missing dependency-asset diagnostic: $err"
                    Assert-True ($err.Contains('not found at ') -and $err.Contains('UiOverlayDemo.dll')) "[$case] missing resolved-path diagnostic: $err"
                } else {
                    Assert-True ($err.Contains('manifest hashes incomplete: missing sha256 for runtimeconfig ')) "[$case] missing incomplete-coverage diagnostic: $err"
                    Assert-True ($err.Contains('OreoPack.CoreClr.UiOverlay.runtimeconfig.json')) "[$case] error does not name the runtimeconfig: $err"
                    Assert-True ($err.Contains('(strict integrity requires the bridge, every pack, runtimeconfig, dependency manifests and dependency assemblies to be covered)')) "[$case] missing strict requirement suffix: $err"
                }
            }
            $err = $facts.manifestErrors[0]
            Assert-True ($facts.csharpOverlayLines.Count -eq 0) "[$case] C# [UI-OVERLAY] lines executed despite invalid strict manifest"
            Assert-True ($facts.csharpAdvancedLines.Count -eq 0) "[$case] managed callback lines executed despite invalid strict manifest"
            Assert-True ($ev.UiLines.Count -eq 0) "[$case] oreo_ext_ui overlay lines present despite invalid strict manifest"
            Assert-True ($rr.Run.entryShutdownCount -eq 0) "[$case] entry teardown count $($rr.Run.entryShutdownCount) != 0 for a rejected manifest"
            Assert-True ($facts.shutdownLines.Count -eq 0) "[$case] unexpected oreo_ext shutdown line for a rejected manifest: $($facts.shutdownLines -join ' | ')"
            Assert-True ($ev.ExtLines.Count -eq $facts.manifestErrors.Count) "[$case] expected only the manifest error lines from oreo_ext, got $($ev.ExtLines.Count): $($ev.ExtLines -join ' | ')"
            Assert-True ($ev.FinalStateHash -eq $controlHash) "[$case] rejected-manifest run final hash $($ev.FinalStateHash) differs from stock control $controlHash"
            Assert-True ($ev.NormalizedReplaySha256 -eq $controlNorm) "[$case] rejected-manifest normalized replay $($ev.NormalizedReplaySha256) differs from stock control $controlNorm"
            $entry.finalStateHash = $ev.FinalStateHash
            $entry.loader = [ordered]@{ verifiedLines = @(); manifestErrors = @($facts.manifestErrors); summaryLines = @(); loadedLines = @(); preflightLines = @(); layoutLines = @(); errorLines = @($facts.errorLines); csharpOverlayLines = @(); oreoExtUiLines = @() }
            $entry.run = [ordered]@{ pid = $rr.Run.pid; exitCode = $ev.ExitCode; frames = [int]$ev.Result.frames; seconds = $rr.Run.elapsedSeconds; logBytes = $ev.LogBytes; finalStateHash = $ev.FinalStateHash; matchesControl = ($ev.FinalStateHash -eq $controlHash); normalizedReplayMatchesControl = ($ev.NormalizedReplaySha256 -eq $controlNorm); replaySha256 = $ev.ReplaySha256; normalizedReplaySha256 = $ev.NormalizedReplaySha256; windowHidden = $(if ($null -ne $rr.Run['windowAtInput']) { -not $rr.Run['windowAtInput'].visible } else { $true }); foregroundUnchanged = $rr.Run.foregroundUnchanged; events = $rr.Run.events }
            Write-Output "PASS $case fail-closed at manifest preflight: ERROR [$err]"
            Write-Output "PASS $case no DLL load/verification: verified=0 layoutLines=0 preflightLines=0 loadedLines=0 csharpOverlayLines=0 oreo_ext_ui=0 entry_shutdown=[$($rr.Run.entryShutdownLine)] oreo_ext_shutdown_lines=0 final_state_hash=$($ev.FinalStateHash) == control; client exit=0 frames=$($ev.Result.frames) muted clean"
            $entry.ok = $true
        }

        if ($entry.ok) {
            $entry.run['entryShutdownCount'] = $ev.Run.entryShutdownCount
            $entry.run['entryShutdownLine'] = $ev.Run.entryShutdownLine
            $entry.run['entryShutdownBeforeClean'] = $ev.Run.entryShutdownBeforeClean
            $entry.run['loaderShutdownLines'] = @($facts.shutdownLines)
            if ($null -ne $rr.Run['foregroundRetryAttempt']) { $entry.run['foregroundRetryAttempt'] = $rr.Run['foregroundRetryAttempt'] }
        }

        # Copy this case's client logs next to the report.
        $copyDir = Join-Path $EvidenceDir 'logs'
        New-Item -ItemType Directory -Force -Path $copyDir | Out-Null
        $logsDir = Join-Path $dir 'logs'
        if (Test-Path -LiteralPath $logsDir) {
            foreach ($f in @(Get-ChildItem -LiteralPath $logsDir -File)) {
                if ($f.Name -eq 'ra2.log') { Copy-Item -LiteralPath $f.FullName -Destination (Join-Path $copyDir ($case + '.ra2.log')) -Force }
                elseif ($f.Extension -eq '.gz') { Copy-Item -LiteralPath $f.FullName -Destination (Join-Path $copyDir ($case + '.' + $f.Name)) -Force }
            }
        }
    }

    # Cross-case consistency.
    Assert-True ($controlHash -ne '') 'control baseline hash missing'
    if (@($Cases) -contains 'strict-overlay' -and @($Cases) -contains 'legacy-overlay') {
        Assert-True ($overlayStrictHash -ne '') 'strict overlay hash missing'
        $finalSummary['checks'] += 'legacy overlay run reproduces the strict overlay final state hash'
    }
    if (@($Cases) -contains 'strict-objectext-advanced') {
        Assert-True ($advancedStrictHash -ne '' -and $advancedStrictHash -ne $controlHash) 'advanced strict run hash missing or unchanged'
        $finalSummary['checks'] += 'ObjectExtAdvanced strict run changes the real simulation final state hash vs stock control'
    }
    $finalSummary['ok'] = $true
    $finalSummary['controlFinalStateHash'] = $controlHash
    $finalSummary['controlNormalizedReplaySha256'] = $controlNorm
    $finalSummary['tamperSkippedRuntimeFinalStateHash'] = $tamperSkippedHash
    $finalSummary['strictOverlayFinalStateHash'] = $overlayStrictHash
    $finalSummary['strictObjectExtAdvancedFinalStateHash'] = $advancedStrictHash
    $finalSummary['workDir'] = $WorkDir
    Write-Output ''
    Write-Output "RESULT: PASS D6 strict integrity real-client suite (R71 G validation; cases: $($Cases -join ', '))"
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
    try {
        New-Item -ItemType Directory -Force -Path $WorkDir | Out-Null
        $finalSummary['foregroundRetries'] = @($script:ForegroundRetryNotes)
        Write-TextFile (Join-Path $WorkDir 'summary.json') (($finalSummary | ConvertTo-Json -Depth 16) + "`n")
        Write-TextFile (Join-Path $EvidenceDir 'summary.json') (($finalSummary | ConvertTo-Json -Depth 16) + "`n")
    } catch { }
}
exit $exitCode

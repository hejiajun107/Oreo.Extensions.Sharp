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
    [string]$Ra2Dir = 'I:\Oreo-CnCNet-V2-Fix2-Full-Win64\Oreo\Game\Data',
    [int]$Ticks = 180,
    [int]$TimeoutSeconds = 180,
    [int]$StartupTimeoutSeconds = 100,
    [int]$ExclusiveWaitSeconds = 150,
    [int]$ExclusiveQuietMs = 3000,
    [int]$ForegroundAttempts = 3,
    [string]$ExeDebugPath = '',
    [string]$ExeReleasePath = '',
    # Round 82 frozen clients: debug G and release R72.
    [string]$ExpectedDebugExeSha256 = '09d11c8d76189f1c4a0f3c9c957083a4f7627601605a6c05f8c6998ea6ea2f13',
    [string]$ExpectedReleaseExeSha256 = '413f9860b426dc46fe2c17a9e79bb3efc231f3a6d4981b1ec21962bf3de09402',
    [string]$ExpectedBridgeSha256 = '885f740a3d9f11c9b3c5bd5b55c477979fee0a0a1d19e10b64fcd81c4c8780c8',
    # R79 CoreCLR ObjectExtStructured output closure (pinned 2026-12-22 03:43:23-25).
    [string]$ExpectedPackSha256 = 'a1e1bf3cec5c757f811d4fcff2a8f25b6ea251b358e24ef9ea357fd345adeb49',
    [string]$ExpectedDemoSha256 = 'da7253f01e820f8da7f0c61ebe392b6f2a5de55b1c7da43fba1664fba8a7c004',
    [string]$ExpectedSdkSha256 = '74470b8ece2294ed42f9e3a97611a35656bed7bbece4cd237efdf111306b2185',
    [string]$ExpectedSdkRawSha256 = '374d7498e268878f36ef9a8f6f52d0a323c715bd275939452f100daf5ec3c02e',
    [string]$ExpectedRuntimeConfigSha256 = 'a21fa8082327a968c5f9c320a6cd9c6b068a2c9862cc717acc7ac83df8d9d3bb',
    [string]$ExpectedDepsSha256 = '590dbfadbf331853a07f4ee9204e6e3964e864500665f5a7971a2997ccd530e8',
    [string]$ExpectedControlStateHash = '10455157698139575519',
    [string]$ExpectedModStateHash = '5198962761967784482',
    [int]$ExpectedStructLines = 378,
    [int]$ExpectedStructPut = 4,
    [int]$ExpectedStructUpdate = 374,
    [string]$ExpectedTraceSha256 = 'eb496f684aa96daeeaa284ef9c21094ed84d902fab9e9aedf56dc8be6dd2b9bb',
    [switch]$SkipReplayVerify
)

$ErrorActionPreference = 'Stop'
$RepoRoot = $PSScriptRoot
if ([string]::IsNullOrEmpty($RepoRoot)) { $RepoRoot = Split-Path -Parent $MyInvocation.MyCommand.Path }
if ([string]::IsNullOrEmpty($ExeDebugPath)) { $ExeDebugPath = Join-Path $RepoRoot 'Oreo\target\debug\vera20k.exe' }
if ([string]::IsNullOrEmpty($ExeReleasePath)) { $ExeReleasePath = Join-Path $RepoRoot 'Oreo\target\release\vera20k.exe' }
if ([string]::IsNullOrEmpty($WorkDir)) { $WorkDir = Join-Path $RepoRoot 'artifacts\round82\structured-strict\work' }
if ([string]::IsNullOrEmpty($EvidenceDir)) { $EvidenceDir = Join-Path $RepoRoot 'artifacts\round82\structured-strict' }
if (-not [IO.Path]::IsPathRooted($WorkDir)) { $WorkDir = Join-Path (Get-Location).Path $WorkDir }
if (-not [IO.Path]::IsPathRooted($EvidenceDir)) { $EvidenceDir = Join-Path (Get-Location).Path $EvidenceDir }
$WorkDir = [IO.Path]::GetFullPath($WorkDir)
$EvidenceDir = [IO.Path]::GetFullPath($EvidenceDir)
if ($Ticks -lt 61) { throw '-Ticks must be at least 61 so the overlay toggle and cleanup are inside the bounded match' }
if ($Ticks -ne 180) { throw '-Ticks must stay 180 for this Round 82 evidence matrix' }

$utf8 = New-Object System.Text.UTF8Encoding($false)
$helperPath = Join-Path $RepoRoot 'client-ui-os-input-helper.ps1'
if (-not (Test-Path -LiteralPath $helperPath)) { throw "missing Win32 helper: $helperPath" }
. $helperPath

# ---------------------------------------------------------------- constants
$envNames = @('VERA20K_SPAWN_HIDDEN_WINDOW', 'VERA20K_SPAWN_LEAVE_AT_FRAME', 'VERA20K_UI_OVERLAY_TRACE', 'RUST_LOG',
    'VERA20K_UI_PROBE_HOVER_AT_FRAME', 'VERA20K_UI_PROBE_CLICK_AT_FRAME',
    'VERA20K_UI_PROBE_HOVER_X', 'VERA20K_UI_PROBE_HOVER_Y', 'VERA20K_UI_PROBE_CLICK_X', 'VERA20K_UI_PROBE_CLICK_Y',
    'OREO_NATIVE_EXTENSIONS', 'OREO_NATIVE_EXTENSIONS_MANIFEST', 'OREO_NATIVE_EXTENSIONS_MODS_DIR', 'OREO_EXT_BACKEND',
    'OREO_CORECLR_PACK', 'OREO_CORECLR_RUNTIMECONFIG', 'OREO_HOSTFXR', 'OREO_OBJEXT_ADV_TRACE', 'OREO_OBJEXT_STRUCTURED_TRACE')
$probeEnvNames = @('VERA20K_UI_PROBE_HOVER_AT_FRAME', 'VERA20K_UI_PROBE_CLICK_AT_FRAME',
    'VERA20K_UI_PROBE_HOVER_X', 'VERA20K_UI_PROBE_HOVER_Y', 'VERA20K_UI_PROBE_CLICK_X', 'VERA20K_UI_PROBE_CLICK_Y')
$savedEnv = @{}
foreach ($name in $envNames) { $savedEnv[$name] = [Environment]::GetEnvironmentVariable($name, 'Process') }
$audioMarkers = @('AudioIndex: loaded', 'SFX output buffer:', 'Music track not found:')
$bannedApis = @('SendInput', 'keybd_event', 'mouse_event', 'SetCursorPos', 'SetForegroundWindow', 'SetActiveWindow',
    'SetFocus', 'SetWindowPos', 'ShowWindow', 'BringWindowToTop', 'SwitchToThisWindow', 'AttachThreadInput',
    'SetCapture', 'ReleaseCapture', 'SetWindowLongPtrW', 'SetWindowLongW', 'PostThreadMessageW', 'PostThreadMessage')

$specStructured = @{
    Key = 'ObjectExtStructured'
    SrcRel = 'extensions\samples\Pack.CoreClr.ObjectExtStructured\bin\Release\net10.0'
    Dll = 'OreoPack.CoreClr.ObjectExtStructured.dll'
    Slot = 'ObjectExtStructured'
    Mod = 'ObjectExtStructured'
    ManifestId = 'com.example.oreo-samples.objectextstructured.r82.coreclr.strict'
    ManifestName = 'Oreo Round 82 real-client ObjectExtStructured CoreCLR strict integrity closure'
    ExpectedDllSha = $ExpectedPackSha256
    Components = @()
    LoadedLine = 'loaded oreo-pack:OreoPack.CoreClr.ObjectExtStructured 0.1.0 (abi 1.0, backend 2, components )'
    PreflightLine = 'native extensions preflight: 1 runtime(s) planned, 1 loaded, capabilities 0x000000000000c0f2 (active)'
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
    param([string]$Label, [string]$Dir, [bool]$Trace = $false, [bool]$AdvTrace = $false, [bool]$StructuredTrace = $false, [scriptblock]$Injector = $null)
    Clear-AllNamedEnv
    [Environment]::SetEnvironmentVariable('VERA20K_SPAWN_HIDDEN_WINDOW', '1', 'Process')
    [Environment]::SetEnvironmentVariable('VERA20K_SPAWN_LEAVE_AT_FRAME', [string]$Ticks, 'Process')
    if ($Trace) { [Environment]::SetEnvironmentVariable('VERA20K_UI_OVERLAY_TRACE', '1', 'Process') }
    if ($AdvTrace) { [Environment]::SetEnvironmentVariable('OREO_OBJEXT_ADV_TRACE', '1', 'Process') }
    if ($StructuredTrace) { [Environment]::SetEnvironmentVariable('OREO_OBJEXT_STRUCTURED_TRACE', '1', 'Process') }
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
        structuredTraceEnv = $(if ($StructuredTrace) { 'OREO_OBJEXT_STRUCTURED_TRACE=1' } else { '(absent)' })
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
    param([string]$Label, [string]$Dir, [bool]$Trace = $false, [bool]$AdvTrace = $false, [bool]$StructuredTrace = $false, [scriptblock]$Injector = $null, [int]$MaxAttempts = 3)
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
        $rr = Invoke-ClientRun -Label $Label -Dir $Dir -Trace $Trace -AdvTrace $AdvTrace -StructuredTrace $StructuredTrace -Injector $Injector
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
    Write-TextFile (Join-Path $Dir 'VERA.INI') "[Intro]`r`nPlay=no`r`n"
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
function Get-StructTraceLines([string]$Text) {
    $found = New-Object System.Collections.Generic.List[string]
    foreach ($line in ($Text -split "`r?`n")) {
        $idx = $line.IndexOf('STRUCT ')
        if ($idx -ge 0) { $found.Add($line.Substring($idx)) }
    }
    return $found
}

$finalSummary = [ordered]@{
    round = 'Round 82'; task = 'R82 ObjectExtStructured CoreCLR strict integrity closure on real muted debug G and release R72 (no rebuild)'
    started = (Get-Date).ToString('o'); ticks = $Ticks; targets = @(); cases = @(); replayVerify = [ordered]@{}; checks = @()
    expected = [ordered]@{
        bridge = $ExpectedBridgeSha256; pack = $ExpectedPackSha256; demo = $ExpectedDemoSha256; sdk = $ExpectedSdkSha256; sdkRaw = $ExpectedSdkRawSha256
        runtimeConfig = $ExpectedRuntimeConfigSha256; deps = $ExpectedDepsSha256; controlStateHash = $ExpectedControlStateHash; modStateHash = $ExpectedModStateHash
        structLines = $ExpectedStructLines; structPut = $ExpectedStructPut; structUpdate = $ExpectedStructUpdate; traceSha256 = $ExpectedTraceSha256
    }
}
$exitCode = 0
$script:ForegroundRetryNotes = New-Object System.Collections.ArrayList
$script:CliDir = Join-Path $WorkDir 'cli'
$script:RunDir = Join-Path $WorkDir 'runs'
$script:spawnIni = @"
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
$script:configText = ''
$script:mapSource = $null

# Expected strict closure in engine verification order (bridge -> pack -> runtimeconfig -> deps -> deps runtime assets sorted ordinal: Demo, Sdk.Raw, Sdk).
$expectedClosurePins = [ordered]@{
    'bridge/oreo_coreclr_bridge.dll' = $ExpectedBridgeSha256
    'packs/ObjectExtStructured/OreoPack.CoreClr.ObjectExtStructured.dll' = $ExpectedPackSha256
    'packs/ObjectExtStructured/OreoPack.CoreClr.ObjectExtStructured.runtimeconfig.json' = $ExpectedRuntimeConfigSha256
    'packs/ObjectExtStructured/OreoPack.CoreClr.ObjectExtStructured.deps.json' = $ExpectedDepsSha256
    'packs/ObjectExtStructured/ObjectExtStructuredDemo.dll' = $ExpectedDemoSha256
    'packs/ObjectExtStructured/Oreo.Extensions.Sdk.Raw.dll' = $ExpectedSdkRawSha256
    'packs/ObjectExtStructured/Oreo.Extensions.Sdk.dll' = $ExpectedSdkSha256
}

function Assert-StructuredClosurePins($Closure) {
    $expectedNames = @($expectedClosurePins.Keys)
    Assert-True ($Closure.Count -eq $expectedNames.Count) "structured closure count $($Closure.Count) != expected $($expectedNames.Count)"
    for ($i = 0; $i -lt $expectedNames.Count; $i++) {
        $name = $expectedNames[$i]
        $actual = $Closure[$i]
        Assert-True ($actual.path -eq $name) "closure[$i] path '$($actual.path)' != expected '$name'"
        $pin = $expectedClosurePins[$name]
        Assert-True ($actual.sha256 -eq $pin) "closure[$i] $name sha256 $($actual.sha256) != pinned $pin"
    }
}

try {
    if (-not (Test-Path -LiteralPath (Join-Path $Ra2Dir 'ra2md.mix'))) { throw "retail Data directory not found or missing ra2md.mix: $Ra2Dir" }
    $helperText = [IO.File]::ReadAllText($helperPath)
    $imports = @([regex]::Matches($helperText, 'static extern\s+[A-Za-z0-9_<>\[\]]+\s+([A-Za-z0-9_]+)\s*\(') | ForEach-Object { $_.Groups[1].Value } | Sort-Object -Unique)
    $entryPoints = @([regex]::Matches($helperText, 'EntryPoint\s*=\s*"([^"]+)"') | ForEach-Object { $_.Groups[1].Value })
    $allImports = @($imports + $entryPoints | Sort-Object -Unique)
    $bannedFound = @($allImports | Where-Object { $bannedApis -contains $_ })
    if ($bannedFound.Count -ne 0) { throw "helper imports banned global-input/activation API(s): $($bannedFound -join ', ')" }
    if ($allImports -notcontains 'PostMessageW') { throw 'helper does not import PostMessageW' }
    $finalSummary['helper'] = [ordered]@{ path = $helperPath; sha256 = (Get-FileSha256 $helperPath); importedApis = @($allImports); bannedApisChecked = $bannedApis; bannedFound = @(); usesSendInput = $false; usesSetForegroundWindow = $false }

    $debugPath = (Resolve-Path -LiteralPath $ExeDebugPath).Path
    $releasePath = (Resolve-Path -LiteralPath $ExeReleasePath).Path
    $debugInfo = Get-Item -LiteralPath $debugPath; $releaseInfo = Get-Item -LiteralPath $releasePath
    $debugSha = Get-FileSha256 $debugPath; $releaseSha = Get-FileSha256 $releasePath
    if ($debugSha -ne $ExpectedDebugExeSha256) { throw "debug exe SHA-256 $debugSha differs from pinned debug G $ExpectedDebugExeSha256; refusing to run" }
    if ($releaseSha -ne $ExpectedReleaseExeSha256) { throw "release exe SHA-256 $releaseSha differs from pinned release R72 $ExpectedReleaseExeSha256; refusing to run" }
    $targets = @(
        [ordered]@{ Tag = 'debug-G'; Name = 'debug G'; Path = $debugPath; Sha = $debugSha; Bytes = $debugInfo.Length; Mtime = $debugInfo.LastWriteTime.ToString('o') },
        [ordered]@{ Tag = 'release-R72'; Name = 'release R72'; Path = $releasePath; Sha = $releaseSha; Bytes = $releaseInfo.Length; Mtime = $releaseInfo.LastWriteTime.ToString('o') }
    )
    $finalSummary['targets'] = @($targets | ForEach-Object { [ordered]@{ tag = $_.Tag; name = $_.Name; path = $_.Path; sha256 = $_.Sha; bytes = $_.Bytes; mtime = $_.Mtime } })
    $Ra2Dir = (Resolve-Path -LiteralPath $Ra2Dir).Path
    $script:configText = "[paths]`r`nra2_dir = `"$($Ra2Dir.Replace('\', '\\'))`"`r`nsettings_dir = `".`"`r`n"
    Write-Output '== R82 ObjectExtStructured CoreCLR strict integrity closure: real muted debug G + release R72 =='
    Write-Output ("helper imports: {0}" -f ($allImports -join ', '))
    Write-Output ("canonical pins: bridge={0} pack={1} demo={2} sdk={3} sdkRaw={4} runtimeconfig={5} deps={6}" -f $ExpectedBridgeSha256, $ExpectedPackSha256, $ExpectedDemoSha256, $ExpectedSdkSha256, $ExpectedSdkRawSha256, $ExpectedRuntimeConfigSha256, $ExpectedDepsSha256)
    foreach ($t in $targets) { Write-Output ("client {0}: {1} bytes={2} mtime={3} sha256={4}" -f $t.Name, $t.Path, $t.Bytes, $t.Mtime, $t.Sha) }

    foreach ($d in @($WorkDir, $EvidenceDir, $script:CliDir, $script:RunDir, (Join-Path $EvidenceDir 'logs'))) { New-Item -ItemType Directory -Force -Path $d | Out-Null }
    $mapGenDir = Join-Path $WorkDir 'mapgen'
    if (Test-Path -LiteralPath $mapGenDir) { Remove-Item -LiteralPath $mapGenDir -Recurse -Force }
    New-Item -ItemType Directory -Force -Path $mapGenDir | Out-Null
    Write-TextFile (Join-Path $mapGenDir 'config.toml') $script:configText
    Write-TextFile (Join-Path $mapGenDir 'input.sed') "[RandomMap]`r`nWidth=0`r`nHeight=0`r`nNumPlayers=2`r`nSeed=4242`r`nMapType=1`r`nTheater=0`r`nVeraFair=yes`r`n"
    $mapOut = Join-Path $WorkDir 'generated-spawnmap.yrm'
    if (Test-Path -LiteralPath $mapOut) { Remove-Item -LiteralPath $mapOut -Force }
    Write-Output '--- map ---'
    $ExePath = $debugPath
    $gen = Invoke-ClientCli 'generate-map' @('--generate-map', '--sed', (Join-Path $mapGenDir 'input.sed'), '--output', $mapOut, '--no-mod') $mapGenDir
    if ($gen.ExitCode -ne 0) { throw "--generate-map failed ($($gen.ExitCode)): $($gen.Stderr)" }
    if (-not (Test-Path -LiteralPath $mapOut)) { throw '--generate-map reported success but wrote no file' }
    $script:mapSource = $mapOut
    $mapSha = Get-FileSha256 $mapSource
    Write-Output "generated map: $mapOut bytes=$((Get-Item -LiteralPath $mapOut).Length) sha256=$mapSha"
    Write-Output "generate-map receipt: $($gen.Stdout)"
    $finalSummary['map'] = [ordered]@{ sha256 = $mapSha; bytes = (Get-Item -LiteralPath $mapSource).Length; seed = 4242 }

    foreach ($t in $targets) {
        $tag = $t.Tag
        $ExePath = $t.Path
        Write-Output ''
        Write-Output "################ target $tag ($($t.Name)) sha256=$($t.Sha) ################"
        $controlHashForExe = ''
        $controlNormForExe = ''
        $tamperSkippedHashForExe = ''
        $matrix = @('control', 'strict-trace', 'strict-tamper-demo', 'strict-tamper-runtimeconfig', 'strict-missing-hash', 'strict-missing-dependency')
        foreach ($case in $matrix) {
            $label = $tag + '-' + $case
            Write-Output ''
            Write-Output "================ case: $label ================"
            $dir = Join-Path (Join-Path $WorkDir $tag) $case
            if (Test-Path -LiteralPath $dir) { Remove-Item -LiteralPath $dir -Recurse -Force }
            Initialize-PlayerDir $dir
            $entry = [ordered]@{ id = $label; target = $tag; case = $case; exePath = $t.Path; exeSha256 = $t.Sha; ok = $false; kind = '' }
            $finalSummary.cases += $entry

            if ($case -eq 'control') {
                $entry.kind = 'stock-control-with-structured-trace-env'
                $rr = Invoke-ClientRunWithForegroundRetry -Label $label -Dir $dir -StructuredTrace $true -MaxAttempts $ForegroundAttempts
                $ev = Read-RunEvidence -Label $label -Dir $dir -RunResult $rr
                $facts = Get-LoaderFacts $ev
                $struct = @(Get-StructTraceLines $ev.Raw)
                Assert-True ($ev.ExtLines.Count -eq 0) "control log unexpectedly mentions oreo_ext: $($ev.ExtLines -join ' | ')"
                Assert-True ($ev.UiLines.Count -eq 0) 'control log unexpectedly mentions oreo_ext_ui'
                Assert-True ($struct.Count -eq 0) "control run unexpectedly emitted $($struct.Count) STRUCT trace line(s)"
                if ($ev.Raw -match '\[UI-OVERLAY\]|\[CLIENT-PROBE\]|callback failed and was contained') { throw 'control log unexpectedly contains managed overlay/probe/contained-failure lines' }
                Assert-True ($rr.Run.entryShutdownCount -eq 0) "control entry teardown count $($rr.Run.entryShutdownCount) != 0 for stock run"
                Assert-True ($facts.shutdownLines.Count -eq 0) "control log unexpectedly has oreo_ext shutdown line(s): $($facts.shutdownLines -join ' | ')"
                Assert-True ($ev.FinalStateHash -eq $ExpectedControlStateHash) "control final state hash $($ev.FinalStateHash) != expected $ExpectedControlStateHash"
                $controlHashForExe = $ev.FinalStateHash
                $controlNormForExe = $ev.NormalizedReplaySha256
                $entry.ok = $true
                $entry.finalStateHash = $controlHashForExe
                $entry.loader = [ordered]@{ oreoExtLines = 0; structLines = 0; entryShutdownLine = $rr.Run.entryShutdownLine; loaderShutdownLines = @() }
                $entry.run = [ordered]@{ pid = $rr.Run.pid; exitCode = $ev.ExitCode; frames = [int]$ev.Result.frames; seconds = $rr.Run.elapsedSeconds; logBytes = $ev.LogBytes; finalStateHash = $controlHashForExe; replaySha256 = $ev.ReplaySha256; normalizedReplaySha256 = $ev.NormalizedReplaySha256; windowHidden = $(if ($null -ne $rr.Run['windowAtInput']) { -not $rr.Run['windowAtInput'].visible } else { $false }); foregroundUnchanged = $rr.Run.foregroundUnchanged }
                Write-Output "PASS ${label}: stock control (no pack, OREO_OBJEXT_STRUCTURED_TRACE=1) exit=0 frames=$($ev.Result.frames) final_state_hash=$controlHashForExe expected=$ExpectedControlStateHash STRUCT_lines=0 oreo_ext_lines=0 entry_shutdown=[$($rr.Run.entryShutdownLine)] oreo_ext_shutdown_lines=0; muted clean"
            }
            elseif ($case -eq 'strict-trace') {
                $entry.kind = 'coreclr-strict-positive-trace'
                $inst = Install-CoreClrPack -Dir $dir -Spec $specStructured
                $closure = @(Get-StrictClosure $inst)
                Assert-StructuredClosurePins $closure
                $hashes = [ordered]@{}
                foreach ($a in $closure) { $hashes[$a.path] = $a.sha256 }
                $doc = New-ManifestDocument -Install $inst -Spec $specStructured -Strict $true -Hashes $hashes
                $manifestSha = Write-Manifest -Install $inst -Doc $doc
                $entry.manifestSha256 = $manifestSha; $entry.manifestPath = $inst.ManifestPath; $entry.integrity = 'strict'
                $entry.closure = @($closure | ForEach-Object { [ordered]@{ path = $_.path; display = $_.display; bytes = $_.bytes; sha256 = $_.sha256; hashed = $true } })
                Write-Output ("manifest: {0} sha256={1} policy=strict hashed={2}/{3} closure artifacts" -f $inst.ManifestPath, $manifestSha, $hashes.Count, $closure.Count)
                foreach ($a in $closure) { Write-Output ("  closure {0}  {1,7}  {2}" -f $a.sha256, $a.bytes, $a.display) }
                $rr = Invoke-ClientRunWithForegroundRetry -Label $label -Dir $dir -StructuredTrace $true -MaxAttempts $ForegroundAttempts
                $ev = Read-RunEvidence -Label $label -Dir $dir -RunResult $rr
                $facts = Get-LoaderFacts $ev
                Assert-StrictPositive -Label $label -Evidence $ev -Facts $facts -Install $inst -Closure $closure -Strict $true
                Assert-True ($ev.Raw -notmatch 'callback failed and was contained') "[$label] unexpected contained callback failure in structured pack run"
                $struct = @(Get-StructTraceLines $ev.Raw)
                $putLines = @($struct | Where-Object { $_ -match '^STRUCT put handle=(\d+) ticks=0;' })
                $updateLines = @($struct | Where-Object { $_ -match '^STRUCT update handle=(\d+) ticks=(\d+);' })
                $otherStruct = @($struct | Where-Object { $_ -notmatch '^STRUCT put handle=\d+ ticks=0;' -and $_ -notmatch '^STRUCT update handle=\d+ ticks=\d+;' })
                Assert-True ($otherStruct.Count -eq 0) "[$label] unexpected STRUCT line shape: $($otherStruct[0])"
                Assert-True ($struct.Count -eq $ExpectedStructLines) "[$label] STRUCT line count $($struct.Count) != expected $ExpectedStructLines"
                Assert-True ($putLines.Count -eq $ExpectedStructPut) "[$label] STRUCT put count $($putLines.Count) != expected $ExpectedStructPut"
                Assert-True ($updateLines.Count -eq $ExpectedStructUpdate) "[$label] STRUCT update count $($updateLines.Count) != expected $ExpectedStructUpdate"
                $putHandles = @(); $byHandle = @{}
                foreach ($line in $putLines) { $m = [regex]::Match($line, '^STRUCT put handle=(\d+) ticks=0;'); $h = $m.Groups[1].Value; if ($putHandles -notcontains $h) { $putHandles += $h } }
                foreach ($line in $updateLines) {
                    $m = [regex]::Match($line, '^STRUCT update handle=(\d+) ticks=(\d+);'); $h = $m.Groups[1].Value; $tk = [int]$m.Groups[2].Value
                    if (-not $byHandle.ContainsKey($h)) { $byHandle[$h] = New-Object System.Collections.Generic.List[int] }
                    $byHandle[$h].Add($tk)
                }
                $handleSummary = [ordered]@{}; $contiguous = $true
                foreach ($h in @($byHandle.Keys | Sort-Object { [int]$_ })) {
                    $seq = $byHandle[$h]
                    for ($i = 0; $i -lt $seq.Count; $i++) { if ($seq[$i] -ne ($i + 1)) { $contiguous = $false } }
                    $handleSummary[[string]$h] = [ordered]@{ updateLines = $seq.Count; firstTick = $seq[0]; lastTick = $seq[$seq.Count - 1]; contiguousFrom1 = $true }
                }
                Assert-True $contiguous "[$label] per-handle STRUCT update ticks are not contiguous 1..N in emitted order"
                $traceText = ($struct -join "`n")
                $tracePath = Join-Path $dir 'trace-struct.txt'
                Write-TextFile $tracePath $traceText
                $traceSha = (Get-FileSha256 $tracePath)
                Assert-True ($traceSha -eq $ExpectedTraceSha256) "[$label] STRUCT trace sha256 $traceSha != expected $ExpectedTraceSha256"
                Assert-True ($ev.FinalStateHash -eq $ExpectedModStateHash) "[$label] mod final state hash $($ev.FinalStateHash) != expected $ExpectedModStateHash"
                Assert-True ($ev.FinalStateHash -ne $controlHashForExe) "[$label] mod final hash equals control hash $controlHashForExe"
                $entry.finalStateHash = $ev.FinalStateHash
                $entry.loader = [ordered]@{ verifiedLines = @($facts.verifiedLines); summaryLines = @($facts.summaryLines); loadedLines = @($facts.loadedLines); preflightLines = @($facts.preflightLines); layoutLines = @($facts.layoutLines); shutdownLines = @($facts.shutdownLines); errorLines = @($facts.errorLines) }
                $entry.behavior = [ordered]@{ structLines = $struct.Count; putLines = $putLines.Count; updateLines = $updateLines.Count; putHandles = @($putHandles); handles = $handleSummary; traceTextBytes = ([IO.FileInfo]$tracePath).Length; traceSha256 = $traceSha; putSample = $putLines[0]; updateTick1Sample = @($updateLines | Where-Object { $_ -match '^STRUCT update handle=358 ticks=1;' })[0]; updateTick4Sample = @($updateLines | Where-Object { $_ -match '^STRUCT update handle=359 ticks=4;' })[0] }
                $entry.run = [ordered]@{ pid = $rr.Run.pid; exitCode = $ev.ExitCode; frames = [int]$ev.Result.frames; seconds = $rr.Run.elapsedSeconds; logBytes = $ev.LogBytes; finalStateHash = $ev.FinalStateHash; replaySha256 = $ev.ReplaySha256; normalizedReplaySha256 = $ev.NormalizedReplaySha256; windowHidden = $(if ($null -ne $rr.Run['windowAtInput']) { -not $rr.Run['windowAtInput'].visible } else { $true }); foregroundUnchanged = $rr.Run.foregroundUnchanged }
                Write-Output "PASS $label load: strict=True verified=$($facts.verifiedLines.Count) summary=[$($facts.summaryLines[0])] loaded=[$($facts.loadedLines[0])] preflight=[$($facts.preflightLines[0])] entry_shutdown=[$($rr.Run.entryShutdownLine)] oreo_ext_shutdown=[$($facts.shutdownLines[0])]"
                Write-Output "PASS $label trace: STRUCT lines=$($struct.Count) (put=$($putLines.Count), update=$($updateLines.Count)) handles=[$($putHandles -join ',')] each contiguous 1..N; traceTextBytes=$(([IO.FileInfo]$tracePath).Length) traceSha256=$traceSha (expected $ExpectedTraceSha256); final_state_hash=$($ev.FinalStateHash) (expected $ExpectedModStateHash; control=$controlHashForExe)"
                Write-Output ("  sample " + $putLines[0]); Write-Output ("  sample " + $entry.behavior.updateTick1Sample); Write-Output ("  sample " + $entry.behavior.updateTick4Sample)
                if (-not $SkipReplayVerify) {
                    $r1 = Invoke-ReplayCheck -Label ($label + '-with-ext') -ReplayPath $ev.ReplayPath -WithExt $true -ExpectExit 0 -ExpectHash $ev.FinalStateHash -ManifestPath $inst.ManifestPath
                    $r2 = Invoke-ReplayCheck -Label ($label + '-noext') -ReplayPath $ev.ReplayPath -WithExt $false -ExpectExit 1 -ExpectHash ''
                    $finalSummary.replayVerify[$label + '-with-ext'] = $r1; $finalSummary.replayVerify[$label + '-noext'] = $r2
                    $entry.replayVerify = [ordered]@{ withExt = $r1; noext = $r2 }
                    Write-Output "PASS $label replay-verify: replay passes with the strict manifest ($($ev.FinalStateHash)) and is rejected without the pack"
                }
                $entry.ok = $true
            }
            elseif ($case -eq 'strict-tamper-demo' -or $case -eq 'strict-tamper-runtimeconfig') {
                $isRuntimeConfig = ($case -eq 'strict-tamper-runtimeconfig')
                $entry.kind = if ($isRuntimeConfig) { 'coreclr-strict-negative-tampered-runtimeconfig' } else { 'coreclr-strict-negative-tampered-demo-dependency' }
                $inst = Install-CoreClrPack -Dir $dir -Spec $specStructured
                $closure = @(Get-StrictClosure $inst)
                Assert-StructuredClosurePins $closure
                $hashes = [ordered]@{}
                foreach ($a in $closure) { $hashes[$a.path] = $a.sha256 }
                $doc = New-ManifestDocument -Install $inst -Spec $specStructured -Strict $true -Hashes $hashes
                $manifestSha = Write-Manifest -Install $inst -Doc $doc
                $targetRel = if ($isRuntimeConfig) { $inst.RuntimeConfigRel } else { 'packs/ObjectExtStructured/ObjectExtStructuredDemo.dll' }
                $targetFull = Join-Path $inst.ExtDir ($targetRel -replace '/', '\')
                $expectedSha = $hashes[$targetRel]
                $index = -1
                for ($i = 0; $i -lt $closure.Count; $i++) { if ($closure[$i].path -eq $targetRel) { $index = $i } }
                Assert-True ($index -ge 0) "[$label] internal: target $targetRel not in closure"
                [IO.File]::AppendAllText($targetFull, "`n; tampered after manifest generation for $label`n", $utf8)
                $tamperedSha = Get-FileSha256 $targetFull
                Assert-True ($tamperedSha -ne $expectedSha) "[$label] tamper did not change the file hash"
                $entry.manifestSha256 = $manifestSha; $entry.manifestPath = $inst.ManifestPath; $entry.integrity = 'strict'
                $entry.tamper = [ordered]@{ path = $targetRel; display = $closure[$index].display; expectedSha256 = $expectedSha; tamperedSha256 = $tamperedSha; mismatchAtVerifiedCount = $index }
                $entry.closure = @($closure | ForEach-Object { [ordered]@{ path = $_.path; display = $_.display; bytes = $_.bytes; sha256 = $_.sha256 } })
                Write-Output ("manifest: {0} sha256={1} policy=strict; tampered {2}: expected={3} actual={4} (closure index {5})" -f $inst.ManifestPath, $manifestSha, $targetRel, $expectedSha, $tamperedSha, $index)
                $rr = Invoke-ClientRunWithForegroundRetry -Label $label -Dir $dir -StructuredTrace $true -MaxAttempts $ForegroundAttempts
                $ev = Read-RunEvidence -Label $label -Dir $dir -RunResult $rr
                $facts = Get-LoaderFacts $ev
                $struct = @(Get-StructTraceLines $ev.Raw)
                Assert-True ($facts.loadedLines.Count -eq 0) "[$label] runtime reported loaded despite tamper: $($facts.loadedLines -join ' | ')"
                Assert-True ($facts.mismatchLines.Count -eq 1) "[$label] expected exactly one manifest sha256 mismatch line, got $($facts.mismatchLines.Count)"
                $expectMismatch = "manifest sha256 mismatch for $($inst.Prefix)$($closure[$index].display)" + ": expected $expectedSha, actual $tamperedSha"
                Assert-True ($facts.mismatchLines[0] -eq $expectMismatch) "[$label] mismatch line mismatch: got '$($facts.mismatchLines[0])', expected '$expectMismatch'"
                Assert-True ($facts.failedLines.Count -eq 0 -and $facts.manifestErrors.Count -eq 0) "[$label] unexpected other loader diagnostic: $($facts.manifestErrors -join ' | ')"
                Assert-True ($facts.verifiedLines.Count -eq $index) "[$label] expected $index verified lines before mismatch, got $($facts.verifiedLines.Count)"
                $expectedVerified = @($closure[0..($index - 1)] | ForEach-Object { 'manifest sha256 verified for ' + $inst.Prefix + $_.display + ': ' + $_.sha256 })
                for ($i = 0; $i -lt $expectedVerified.Count; $i++) { if ($facts.verifiedLines[$i] -ne $expectedVerified[$i]) { throw "[$label] verified line $($i + 1) mismatch: '$($facts.verifiedLines[$i])' vs '$($expectedVerified[$i])'" } }
                Assert-True ($facts.summaryLines.Count -eq 0) "[$label] manifest hashes verified summary must not be logged after a mismatch"
                Assert-True ($facts.preflightLines.Count -eq 1) "[$label] expected exactly one preflight line, got $($facts.preflightLines.Count)"
                Assert-True ($facts.preflightLines[0] -eq 'native extensions preflight: 1 runtime(s) planned, 0 loaded, capabilities 0x0000000000000000 (fail-open: no runtime active)') "[$label] unexpected preflight line: $($facts.preflightLines[0])"
                Assert-True ($facts.layoutLines.Count -eq 1) "[$label] expected the coreclr layout line before verification, got $($facts.layoutLines.Count)"
                Assert-True ($facts.errorLines.Count -eq 1) "[$label] expected exactly one ERROR oreo_ext line (mismatch), got $($facts.errorLines.Count): $($facts.errorLines -join ' | ')"
                Assert-True ($struct.Count -eq 0) "[$label] STRUCT trace lines executed despite tamper: $($struct.Count)"
                Assert-True ($ev.Raw -notmatch 'callback failed and was contained|\[OreoObjectExtension\]') "[$label] managed object-extension callback lines executed despite tamper"
                Assert-True ($facts.csharpOverlayLines.Count -eq 0 -and $facts.csharpAdvancedLines.Count -eq 0) "[$label] managed callback lines executed despite tamper"
                Assert-True ($ev.UiLines.Count -eq 0) "[$label] oreo_ext_ui lines present despite tamper"
                Assert-True ($rr.Run.entryShutdownCount -eq 0) "[$label] entry teardown count $($rr.Run.entryShutdownCount) != 0 for a skipped runtime"
                Assert-True ($facts.shutdownLines.Count -eq 0) "[$label] unexpected oreo_ext shutdown line for a skipped runtime: $($facts.shutdownLines -join ' | ')"
                Assert-True ($ev.NormalizedReplaySha256 -eq $controlNormForExe) "[$label] normalized replay $($ev.NormalizedReplaySha256) differs from stock control $controlNormForExe"
                Assert-True ($ev.FinalStateHash -ne $ExpectedModStateHash) "[$label] skipped-runtime hash equals mod hash $ExpectedModStateHash"
                if ($tamperSkippedHashForExe -eq '') { $tamperSkippedHashForExe = $ev.FinalStateHash }
                else { Assert-True ($ev.FinalStateHash -eq $tamperSkippedHashForExe) "[$label] skipped-runtime raw hash $($ev.FinalStateHash) differs from other tamper run $tamperSkippedHashForExe" }
                $entry.finalStateHash = $ev.FinalStateHash
                $entry.loader = [ordered]@{ verifiedLines = @($facts.verifiedLines); mismatchLines = @($facts.mismatchLines); summaryLines = @($facts.summaryLines); loadedLines = @($facts.loadedLines); preflightLines = @($facts.preflightLines); layoutLines = @($facts.layoutLines); shutdownLines = @($facts.shutdownLines); errorLines = @($facts.errorLines); structLines = 0; csharpLines = 0 }
                $entry.run = [ordered]@{ pid = $rr.Run.pid; exitCode = $ev.ExitCode; frames = [int]$ev.Result.frames; seconds = $rr.Run.elapsedSeconds; logBytes = $ev.LogBytes; finalStateHash = $ev.FinalStateHash; normalizedReplayMatchesControl = ($ev.NormalizedReplaySha256 -eq $controlNormForExe); rawFinalHashEqualsControl = ($ev.FinalStateHash -eq $controlHashForExe); rawFinalHashEqualsMod = ($ev.FinalStateHash -eq $ExpectedModStateHash); controlFinalStateHash = $controlHashForExe; replaySha256 = $ev.ReplaySha256; normalizedReplaySha256 = $ev.NormalizedReplaySha256; windowHidden = $(if ($null -ne $rr.Run['windowAtInput']) { -not $rr.Run['windowAtInput'].visible } else { $true }); foregroundUnchanged = $rr.Run.foregroundUnchanged }
                Write-Output "PASS $label fail-closed: verified=$($facts.verifiedLines.Count) then ERROR [$($facts.mismatchLines[0])]"
                Write-Output "PASS $label no runtime load: loadedLines=0 STRUCT_lines=0 managedCallbackLines=0 preflight=[$($facts.preflightLines[0])] entry_shutdown=[$($rr.Run.entryShutdownLine)] oreo_ext_shutdown_lines=0 normalized_replay=$($ev.NormalizedReplaySha256) (byte-identical to stock control); raw_final_hash=$($ev.FinalStateHash) (planned-but-skipped startup identity; raw==control:$($ev.FinalStateHash -eq $controlHashForExe); stock control=$controlHashForExe; mod hash=$ExpectedModStateHash); exit=0 frames=$($ev.Result.frames) muted clean"
                $entry.ok = $true
            }
            elseif ($case -eq 'strict-missing-hash' -or $case -eq 'strict-missing-dependency') {
                $isMissingFile = ($case -eq 'strict-missing-dependency')
                $entry.kind = if ($isMissingFile) { 'coreclr-strict-negative-missing-dependency-file' } else { 'coreclr-strict-negative-missing-hash-entry' }
                $inst = Install-CoreClrPack -Dir $dir -Spec $specStructured
                $closure = @(Get-StrictClosure $inst)
                Assert-StructuredClosurePins $closure
                $hashes = [ordered]@{}
                foreach ($a in $closure) { $hashes[$a.path] = $a.sha256 }
                if (-not $isMissingFile) {
                    $removedRel = $inst.RuntimeConfigRel
                    $removedSha = $hashes[$removedRel]
                    $ordered = [ordered]@{}
                    foreach ($k in @($hashes.Keys)) { if ($k -ne $removedRel) { $ordered[$k] = $hashes[$k] } }
                    $doc = New-ManifestDocument -Install $inst -Spec $specStructured -Strict $true -Hashes $ordered
                    $manifestSha = Write-Manifest -Install $inst -Doc $doc
                    $entry.mutation = [ordered]@{ kind = 'hash entry removed from strict manifest'; removedPath = $removedRel; removedSha256 = $removedSha; remainingHashes = $ordered.Count }
                } else {
                    $doc = New-ManifestDocument -Install $inst -Spec $specStructured -Strict $true -Hashes $hashes
                    $manifestSha = Write-Manifest -Install $inst -Doc $doc
                    $removedRel = 'packs/ObjectExtStructured/ObjectExtStructuredDemo.dll'
                    $removedFull = Join-Path $inst.ExtDir ($removedRel -replace '/', '\')
                    $removedSha = $hashes[$removedRel]
                    Remove-Item -LiteralPath $removedFull -Force
                    Assert-True (-not (Test-Path -LiteralPath $removedFull)) "[$label] failed to remove $removedFull"
                    $entry.mutation = [ordered]@{ kind = 'deps-listed managed assembly deleted from disk after manifest generation'; removedPath = $removedRel; removedSha256 = $removedSha; manifestStillDeclaresHash = $true }
                }
                $entry.manifestSha256 = $manifestSha; $entry.manifestPath = $inst.ManifestPath; $entry.integrity = 'strict'
                $entry.closure = @($closure | ForEach-Object { [ordered]@{ path = $_.path; display = $_.display; bytes = $_.bytes; sha256 = $_.sha256 } })
                Write-Output ("manifest: {0} sha256={1} policy=strict; mutation={2} ({3})" -f $inst.ManifestPath, $manifestSha, $entry.mutation.kind, $removedRel)
                $rr = Invoke-ClientRunWithForegroundRetry -Label $label -Dir $dir -StructuredTrace $true -MaxAttempts $ForegroundAttempts
                $ev = Read-RunEvidence -Label $label -Dir $dir -RunResult $rr
                $facts = Get-LoaderFacts $ev
                $struct = @(Get-StructTraceLines $ev.Raw)
                Assert-True ($facts.loadedLines.Count -eq 0) "[$label] a runtime was reported loaded despite invalid strict manifest: $($facts.loadedLines -join ' | ')"
                Assert-True ($facts.verifiedLines.Count -eq 0) "[$label] hash verification started despite manifest preflight rejection: $($facts.verifiedLines -join ' | ')"
                Assert-True ($facts.layoutLines.Count -eq 0) "[$label] coreclr layout line present; load_state must not run for an empty plan"
                Assert-True ($facts.preflightLines.Count -eq 0) "[$label] preflight summary present; load_state must not run for an empty plan"
                Assert-True ($facts.mismatchLines.Count -eq 0 -and $facts.failedLines.Count -eq 0) "[$label] unexpected hash mismatch lines"
                Assert-True ($facts.manifestErrors.Count -eq 2) "[$label] expected two manifest preflight error lines (Mods/mods alias), got $($facts.manifestErrors.Count): $($facts.manifestErrors -join ' | ')"
                foreach ($candidateErr in $facts.manifestErrors) {
                    $err = $candidateErr
                    Assert-True ($err -match '^native extension manifest .*manifest\.json failed: ') "[$label] unexpected manifest error shape: $err"
                    if ($isMissingFile) {
                        Assert-True ($err.Contains('integrity strict: dependency asset "ObjectExtStructuredDemo.dll" listed by ')) "[$label] missing dependency-asset diagnostic: $err"
                        Assert-True ($err.Contains('not found at ') -and $err.Contains('ObjectExtStructuredDemo.dll')) "[$label] missing resolved-path diagnostic: $err"
                    } else {
                        Assert-True ($err.Contains('manifest hashes incomplete: missing sha256 for runtimeconfig ')) "[$label] missing incomplete-coverage diagnostic: $err"
                        Assert-True ($err.Contains('OreoPack.CoreClr.ObjectExtStructured.runtimeconfig.json')) "[$label] error does not name the runtimeconfig: $err"
                        Assert-True ($err.Contains('(strict integrity requires the bridge, every pack, runtimeconfig, dependency manifests and dependency assemblies to be covered)')) "[$label] missing strict requirement suffix: $err"
                    }
                }
                $err = $facts.manifestErrors[0]
                Assert-True ($struct.Count -eq 0) "[$label] STRUCT trace lines executed despite invalid strict manifest: $($struct.Count)"
                Assert-True ($ev.Raw -notmatch 'callback failed and was contained|\[OreoObjectExtension\]') "[$label] managed object-extension callback lines executed despite invalid strict manifest"
                Assert-True ($facts.csharpOverlayLines.Count -eq 0 -and $facts.csharpAdvancedLines.Count -eq 0) "[$label] managed callback lines executed despite invalid strict manifest"
                Assert-True ($ev.UiLines.Count -eq 0) "[$label] oreo_ext_ui lines present despite invalid strict manifest"
                Assert-True ($rr.Run.entryShutdownCount -eq 0) "[$label] entry teardown count $($rr.Run.entryShutdownCount) != 0 for a rejected manifest"
                Assert-True ($facts.shutdownLines.Count -eq 0) "[$label] unexpected oreo_ext shutdown line for a rejected manifest: $($facts.shutdownLines -join ' | ')"
                Assert-True ($ev.ExtLines.Count -eq $facts.manifestErrors.Count) "[$label] expected only the manifest error lines from oreo_ext, got $($ev.ExtLines.Count): $($ev.ExtLines -join ' | ')"
                Assert-True ($ev.FinalStateHash -eq $controlHashForExe) "[$label] rejected-manifest run final hash $($ev.FinalStateHash) differs from stock control $controlHashForExe"
                Assert-True ($ev.NormalizedReplaySha256 -eq $controlNormForExe) "[$label] rejected-manifest normalized replay $($ev.NormalizedReplaySha256) differs from stock control $controlNormForExe"
                Assert-True ($ev.FinalStateHash -ne $ExpectedModStateHash) "[$label] rejected-manifest hash equals mod hash $ExpectedModStateHash"
                $entry.finalStateHash = $ev.FinalStateHash
                $entry.loader = [ordered]@{ verifiedLines = @(); manifestErrors = @($facts.manifestErrors); summaryLines = @(); loadedLines = @(); preflightLines = @(); layoutLines = @(); shutdownLines = @(); errorLines = @($facts.errorLines); structLines = 0; csharpLines = 0 }
                $entry.run = [ordered]@{ pid = $rr.Run.pid; exitCode = $ev.ExitCode; frames = [int]$ev.Result.frames; seconds = $rr.Run.elapsedSeconds; logBytes = $ev.LogBytes; finalStateHash = $ev.FinalStateHash; matchesControl = ($ev.FinalStateHash -eq $controlHashForExe); normalizedReplayMatchesControl = ($ev.NormalizedReplaySha256 -eq $controlNormForExe); controlFinalStateHash = $controlHashForExe; replaySha256 = $ev.ReplaySha256; normalizedReplaySha256 = $ev.NormalizedReplaySha256; windowHidden = $(if ($null -ne $rr.Run['windowAtInput']) { -not $rr.Run['windowAtInput'].visible } else { $true }); foregroundUnchanged = $rr.Run.foregroundUnchanged }
                Write-Output "PASS $label fail-closed at manifest preflight: ERROR [$err]"
                Write-Output "PASS $label no DLL load/verification: verified=0 layoutLines=0 preflightLines=0 loadedLines=0 STRUCT_lines=0 managedCallbackLines=0 entry_shutdown=[$($rr.Run.entryShutdownLine)] oreo_ext_shutdown_lines=0 final_state_hash=$($ev.FinalStateHash) == control $controlHashForExe; normalized_replay=$($ev.NormalizedReplaySha256); exit=0 frames=$($ev.Result.frames) muted clean"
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
                    if ($f.Name -eq 'ra2.log') { Copy-Item -LiteralPath $f.FullName -Destination (Join-Path $copyDir ($label + '.ra2.log')) -Force }
                    elseif ($f.Extension -eq '.gz') { Copy-Item -LiteralPath $f.FullName -Destination (Join-Path $copyDir ($label + '.' + $f.Name)) -Force }
                }
            }
        }

        Assert-True ($controlHashForExe -ne '') "[$tag] control baseline missing"
        if (@($matrix) -contains 'strict-tamper-demo' -and @($matrix) -contains 'strict-tamper-runtimeconfig') {
            Assert-True ($tamperSkippedHashForExe -ne '') "[$tag] tamper skipped hash missing"
        }
        $finalSummary['checks'] += "$tag completed: control + strict trace + 2 tamper + 2 manifest-preflight negatives"
    }

    $finalSummary['ok'] = $true
    $finalSummary['workDir'] = $WorkDir
    Write-Output ''
    Write-Output "RESULT: PASS ObjectExtStructured CoreCLR strict integrity closure real-client suite (R82 debug G + release R72; targets=$($targets.Count), cases=$($finalSummary.cases.Count))"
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
        Write-TextFile (Join-Path $WorkDir 'summary.json') (($finalSummary | ConvertTo-Json -Depth 18) + "`n")
        Write-TextFile (Join-Path $EvidenceDir 'summary.json') (($finalSummary | ConvertTo-Json -Depth 18) + "`n")
    } catch { }
}
exit $exitCode

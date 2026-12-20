#requires -Version 5.1
<#
.SYNOPSIS
  Round 61 real-client UI overlay probe: bounded -SPAWN -NOAUDIO skirmish
  in Oreo\target\debug\vera20k.exe with the auto-discovered Pack.UiOverlay
  sample, proving the C# UI component -> VUI1 mailbox -> real app overlay
  apply/paint trace and clean bounded shutdown, with stock controls and
  replay verification.

.DESCRIPTION
  Evidence levels (kept explicit; nothing here is a desktop/CUA or pixel claim):
    * Trace-level: logs\ra2.log lines from target oreo_ext_ui (real app
      ExtUiHost applied/drawn/cleared) and from the C# component target
      oreo_ext ([UI-OVERLAY] register/state/toggle lines through context.Log).
    * Simulation: spawn_result.json, recorded replay ticks/final state hash,
      replay --replay-verify cross-checks.
    * No GPU readback / screenshot is taken by this script. The stock client
      does not expose an offscreen capture for this probe, and the overlay's
      pixels are therefore not independently pixel-verified here. The script
      does assert both host HUD paint runs/instances and the draw-pass trace
      reported by the client itself.
    * No CUA / desktop input automation is used. The launch is always
      "-SPAWN -NOAUDIO"; the script clears RUST_LOG and OREO_* overrides,
      sets VERA20K_SPAWN_HIDDEN_WINDOW=1, VERA20K_SPAWN_LEAVE_AT_FRAME=<Ticks>
      and VERA20K_UI_OVERLAY_TRACE=1, and fails closed if any audio marker
      appears in the client log.
    * Real pointer input: by default two extra mod runs enable the client's
      documented -SPAWN-only synthetic pointer driver
      (VERA20K_UI_PROBE_HOVER_AT_FRAME=30, VERA20K_UI_PROBE_CLICK_AT_FRAME=60,
      default 96,125 = center of the 120x30 toggle at 36,110). That driver
      injects through the same app input functions the window event handler
      calls (handle_cursor_moved_in_game / handle_mouse_input), so the real
      routing, hit test, press capture, focus, Click event, C# OnClick,
      label-diff submit, re-apply and repaint are exercised without CUA or
      desktop input. If those env vars are absent (or -NoInputProbe is
      passed), no click is delivered: the toggle stays "Toggle", no
      [UI-OVERLAY] toggle line appears and the summary records clicks=0.
      Toggle lines are emitted only from the button OnClick invoked by
      UiBridge.Dispatch for a host-delivered Click; the component never
      synthesizes input.

  Pack (C# sample, extensions/samples/UiOverlayDemo/UiOverlayComponent.cs):
    component demo.ui.overlay v1.0.0 schema 1, pure FrameEnd, no [SaveField],
    no simulation reads/writes; submits one 3-node tree (panel + title +
    focusable Toggle button) through context.Ui.Pump(BuildRoot).
    Default runtime: NativeAOT Pack.UiOverlay; -Runtime CoreCLR uses
    Pack.CoreClr.UiOverlay + ext-coreclr-bridge\target\release\oreo_coreclr_bridge.dll.

  The script writes only below -WorkDir (plus nothing else), never modifies the
  retail installation or the checkout, launches only the client processes it
  starts, and on timeout stops only that PID. It is PowerShell 5.1 compatible.

.EXAMPLE
  powershell.exe -NoProfile -ExecutionPolicy Bypass -File I:\vera\client-ui-e2e.ps1
  powershell.exe -NoProfile -ExecutionPolicy Bypass -File I:\vera\client-ui-e2e.ps1 -Ticks 180 -WorkDir I:\vera\artifacts\ui-probe-r61\work
  powershell.exe -NoProfile -ExecutionPolicy Bypass -File I:\vera\client-ui-e2e.ps1 -Runtime CoreCLR -WorkDir I:\vera\artifacts\ui-probe-r61\work-coreclr
#>
[CmdletBinding()]
param(
    [ValidateSet('NativeAOT', 'CoreCLR')]
    [string]$Runtime = 'NativeAOT',
    [ValidateSet('UiOverlay')]
    [string]$Pack = 'UiOverlay',
    [string]$WorkDir = '',
    [string]$Map = '',
    [int]$Ticks = 180,
    [string]$Ra2Dir = 'I:\Oreo-CnCNet-V2-Fix2-Full-Win64\Oreo\Game\Data',
    [string]$ExePath = '',
    [int]$TimeoutSeconds = 180,
    [int]$HoverFrame = 30,
    [int]$ClickFrame = 60,
    [switch]$NoInputProbe,
    [switch]$Build
)

$ErrorActionPreference = 'Stop'
$RepoRoot = $PSScriptRoot
if ([string]::IsNullOrEmpty($RepoRoot)) { $RepoRoot = Split-Path -Parent $MyInvocation.MyCommand.Path }
if ([string]::IsNullOrEmpty($ExePath)) { $ExePath = Join-Path $RepoRoot 'Oreo\target\debug\vera20k.exe' }
if ([string]::IsNullOrEmpty($WorkDir)) { $WorkDir = Join-Path $RepoRoot 'artifacts\ui-probe-r61\work' }
if (-not [IO.Path]::IsPathRooted($WorkDir)) { $WorkDir = Join-Path (Get-Location).Path $WorkDir }
$WorkDir = [IO.Path]::GetFullPath($WorkDir)
if ($Ticks -lt 1) { throw '-Ticks must be positive' }
if ($TimeoutSeconds -lt 10) { throw '-TimeoutSeconds must be at least 10' }
if ($HoverFrame -lt 1 -or $ClickFrame -lt 1) { throw '-HoverFrame and -ClickFrame must be positive' }
if (-not $NoInputProbe -and $ClickFrame -ge $Ticks) { throw "-ClickFrame $ClickFrame must be below -Ticks $Ticks so the toggle is clicked and repainted before the bounded leave; raise -Ticks or pass -NoInputProbe" }
if (-not $NoInputProbe -and $HoverFrame -ge $ClickFrame) { throw "-HoverFrame $HoverFrame must be below -ClickFrame $ClickFrame (hover first, then click)" }

$utf8 = New-Object System.Text.UTF8Encoding($false)
$envNames = @('VERA20K_SPAWN_HIDDEN_WINDOW', 'VERA20K_SPAWN_LEAVE_AT_FRAME', 'VERA20K_UI_OVERLAY_TRACE', 'RUST_LOG',
    'VERA20K_UI_PROBE_HOVER_AT_FRAME', 'VERA20K_UI_PROBE_CLICK_AT_FRAME',
    'VERA20K_UI_PROBE_HOVER_X', 'VERA20K_UI_PROBE_HOVER_Y', 'VERA20K_UI_PROBE_CLICK_X', 'VERA20K_UI_PROBE_CLICK_Y',
    'OREO_NATIVE_EXTENSIONS', 'OREO_NATIVE_EXTENSIONS_MANIFEST', 'OREO_NATIVE_EXTENSIONS_MODS_DIR', 'OREO_EXT_BACKEND',
    'OREO_CORECLR_PACK', 'OREO_CORECLR_RUNTIMECONFIG', 'OREO_HOSTFXR')
$savedEnv = @{}
foreach ($name in $envNames) { $savedEnv[$name] = [Environment]::GetEnvironmentVariable($name, 'Process') }

$specs = @{
    NativeAOT = @{
        Kind = 'nativeaot'; ProjectRel = 'extensions\samples\Pack.UiOverlay\Pack.UiOverlay.csproj'; BuildMode = 'publish'
        OutputRel = 'extensions\samples\Pack.UiOverlay\bin\Release\net10.0\win-x64\publish'
        Dll = 'OreoPack.UiOverlay.dll'; ModName = 'UiOverlay'
        ManifestId = 'com.example.oreo-samples-ui-overlay'
        ManifestName = 'Oreo C# extension sample (Round 61 UI overlay, NativeAOT pack)'
        LoadedLine = 'loaded oreo-pack:OreoPack.UiOverlay 0.1.0 (abi 1.0, backend 1, components demo.ui.overlay@1.0.0#1)'
    }
    CoreCLR = @{
        Kind = 'coreclr'; ProjectRel = 'extensions\samples\Pack.CoreClr.UiOverlay\Pack.CoreClr.UiOverlay.csproj'; BuildMode = 'build'
        OutputRel = 'extensions\samples\Pack.CoreClr.UiOverlay\bin\Release\net10.0'
        BridgeRel = 'ext-coreclr-bridge\target\release\oreo_coreclr_bridge.dll'
        Dll = 'OreoPack.CoreClr.UiOverlay.dll'; ModName = 'UiOverlay'
        ManifestId = 'com.example.oreo-samples-ui-overlay'
        ManifestName = 'Oreo C# extension sample (Round 61 UI overlay, CoreCLR pack)'
        LoadedLine = 'loaded oreo-pack:OreoPack.CoreClr.UiOverlay 0.1.0 (abi 1.0, backend 2, components demo.ui.overlay@1.0.0#1)'
    }
}
$spec = $specs[$Runtime]
$packOutput = Join-Path $RepoRoot $spec.OutputRel
$packSource = Join-Path $packOutput $spec.Dll

# Expected deterministic log grammars (kept in one place so they can be quoted
# verbatim in the report).
$rxRegister = '^\[UI-OVERLAY\] register component=demo\.ui\.overlay version=1\.0\.0 schema=1 hook=frameend savefields=0 pure=1 trace=1$'
$rxState = '^\[UI-OVERLAY\] state pump=(?<pump>ready|idle) status=(?<status>\d+) generation=(?<gen>\d+) screenGen=(?<sgen>\d+) screen=(?<sw>\d+)x(?<sh>\d+) flags=(?<flags>\d+) active=(?<active>[01]) screenKnown=(?<known>[01]) nodes=(?<nodes>\d+) buttons=(?<buttons>\d+) toggle=(?<toggle>\w+) clicks=(?<clicks>\d+) frame=(?<frame>\d+)$'
$rxToggle = '^\[UI-OVERLAY\] toggle node=overlay\.toggle from=(?<from>Toggle|Toggled) to=(?<to>Toggle|Toggled) clicks=(?<clicks>\d+) generation=(?<gen>\d+) frame=(?<frame>\d+)$'
$rxTransition = '^\[UI-OVERLAY\] pump=(?<pump>ready|idle) status=(?<status>\d+) generation=(?<gen>\d+)$'
# Rust target `oreo_ext_ui` lines emitted by the R61 app wiring.
$rxApplied = '^ui overlay applied gen=(?<gen>\d+) applied=(?<applied>\d+) nodes=(?<nodes>\d+) runs=(?<runs>\d+) instances=(?<instances>\d+) frame=(?<fw>\d+)x(?<fh>\d+)$'
$rxDrawn = '^ui overlay drawn runs=(?<runs>\d+) instances=(?<instances>\d+)$'
$rxCleared = '^ui overlay cleared gen=(?<gen>\d+) reason=(?<reason>[A-Za-z0-9_-]+) nodes=(?<nodes>\d+)$'
$rxUiClick = '^ui click serial=(?<serial>\d+) x=(?<x>-?\d+) y=(?<y>-?\d+)$'
$rxUiProbe = '^ui probe (?<kind>hover|click) scheduled=(?<scheduled>\d+) x=(?<x>-?\d+) y=(?<y>-?\d+)$'
$rxUiPointerHoverEnter = '^ui pointer hover serial=(?<serial>\d+) enter=1 x=(?<x>-?\d+) y=(?<y>-?\d+)$'
$rxUiPointerPress = '^ui pointer press serial=(?<serial>\d+) x=(?<x>-?\d+) y=(?<y>-?\d+)$'
$rxUiInput = '^ui (?:pointer|click|key|focus)\b'
$audioMarkers = @('AudioIndex: loaded', 'SFX output buffer:', 'Music track not found:')

function Write-TextFile([string]$Path, [string]$Text) {
    [IO.File]::WriteAllText($Path, $Text, $utf8)
}

function Get-TextSha256([string]$Text) {
    $sha = [Security.Cryptography.SHA256]::Create()
    try {
        $bytes = $utf8.GetBytes($Text)
        return ([BitConverter]::ToString($sha.ComputeHash($bytes))).Replace('-', '').ToLowerInvariant()
    } finally { $sha.Dispose() }
}

function Get-FileSha256([string]$Path) {
    return (Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash.ToLowerInvariant()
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

function Clear-AllNamedEnv {
    foreach ($name in $envNames) { [Environment]::SetEnvironmentVariable($name, $null, 'Process') }
}

function Invoke-ClientCli([string]$Label, [string[]]$ClientArgs, [string]$WorkingDir) {
    $outPath = Join-Path $cliDir ($Label + '.stdout.txt')
    $errPath = Join-Path $cliDir ($Label + '.stderr.txt')
    $argLine = ($ClientArgs | ForEach-Object { Quote-Arg $_ }) -join ' '
    $sw = [Diagnostics.Stopwatch]::StartNew()
    # ProcessStartInfo is used because Windows PowerShell 5.1 can return an
    # empty ExitCode from a redirected Start-Process.
    $psi = New-Object System.Diagnostics.ProcessStartInfo
    $psi.FileName = $ExePath
    $psi.Arguments = $argLine
    $psi.WorkingDirectory = $WorkingDir
    $psi.UseShellExecute = $false
    $psi.RedirectStandardOutput = $true
    $psi.RedirectStandardError = $true
    $psi.CreateNoWindow = $true
    $proc = [System.Diagnostics.Process]::Start($psi)
    $outTask = $proc.StandardOutput.ReadToEndAsync()
    $errTask = $proc.StandardError.ReadToEndAsync()
    if (-not $proc.WaitForExit(120000)) {
        try { Stop-Process -Id $proc.Id -Force -ErrorAction SilentlyContinue } catch { }
        throw "CLI '$Label' timed out (PID $($proc.Id))"
    }
    $stdout = $outTask.GetAwaiter().GetResult()
    $stderr = $errTask.GetAwaiter().GetResult()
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
    $psi = New-Object System.Diagnostics.ProcessStartInfo
    $psi.FileName = $ExePath
    # Always mute the automated GUI run: this is a hidden headless test and
    # must never initialize music or SFX output (user complaint, Round 60).
    $psi.Arguments = '-SPAWN -NOAUDIO'
    $psi.WorkingDirectory = $Dir
    $psi.UseShellExecute = $false
    $psi.RedirectStandardOutput = $true
    $psi.RedirectStandardError = $true
    $psi.CreateNoWindow = $true
    $proc = [System.Diagnostics.Process]::Start($psi)
    $procId = $proc.Id
    $outTask = $proc.StandardOutput.ReadToEndAsync()
    $errTask = $proc.StandardError.ReadToEndAsync()
    # Observe the actual OS command line while the process is alive (read-only
    # process metadata; no desktop/input automation).
    $cmdLine = $null
    $cmdSource = 'unavailable'
    for ($attempt = 0; $attempt -lt 20 -and [string]::IsNullOrEmpty($cmdLine); $attempt++) {
        try {
            $ci = Get-CimInstance -ClassName Win32_Process -Filter ('ProcessId=' + $procId) -ErrorAction Stop
            if ($null -ne $ci -and -not [string]::IsNullOrEmpty([string]$ci.CommandLine)) {
                $cmdLine = [string]$ci.CommandLine
                $cmdSource = 'Win32_Process.CommandLine'
            }
        } catch { }
        if ([string]::IsNullOrEmpty($cmdLine)) {
            $proc.Refresh()
            if ($proc.HasExited) { break }
            Start-Sleep -Milliseconds 100
        }
    }
    if ([string]::IsNullOrEmpty($cmdLine)) {
        $cmdLine = (Quote-Arg $ExePath) + ' ' + $psi.Arguments
        $cmdSource = 'ProcessStartInfo-fallback'
    }
    $deadlineMs = $TimeoutSeconds * 1000
    while ($sw.ElapsedMilliseconds -lt $deadlineMs) {
        Start-Sleep -Milliseconds 250
        $proc.Refresh()
        if ($proc.HasExited) { break }
    }
    $proc.Refresh()
    $exited = $proc.HasExited
    $code = $null
    if ($exited) {
        $code = $proc.ExitCode
    } else {
        # Only the process started by this invocation is stopped.
        try { Stop-Process -Id $procId -Force -ErrorAction SilentlyContinue } catch { }
        try { [void]$proc.WaitForExit(5000) } catch { }
    }
    $sw.Stop()
    $stdout = $outTask.GetAwaiter().GetResult()
    $stderr = $errTask.GetAwaiter().GetResult()
    Write-TextFile $outPath $stdout
    Write-TextFile $errPath $stderr
    return [pscustomobject]@{
        Label = $Label; Pid = $procId; Exited = $exited; ExitCode = $code; TimedOut = (-not $exited)
        Seconds = [math]::Round($sw.Elapsed.TotalSeconds, 1); Stdout = $stdout; Stderr = $stderr
        ObservedCommandLine = $cmdLine; CommandLineSource = $cmdSource
    }
}

function Read-GameEvidence([string]$Dir, [string]$Label, $Run) {
    Write-Host "[$Label] pid=$($Run.Pid) exited=$($Run.Exited) exit_code=$($Run.ExitCode) elapsed=$($Run.Seconds)s cmd=[$($Run.ObservedCommandLine)] source=$($Run.CommandLineSource)"
    if (-not $Run.Exited) { throw "[$Label] real client did not exit within $TimeoutSeconds s and was stopped" }
    if ($Run.ExitCode -ne 0) { throw "[$Label] real client exit code $($Run.ExitCode) (expected 0)" }
    # Verify the muted launch on the actual OS command line, not only on our
    # StartInfo intent. Both switches are mandatory for every real launch.
    if ($Run.CommandLineSource -ne 'Win32_Process.CommandLine') {
        throw "[$Label] could not observe the real process command line (source=$($Run.CommandLineSource)); refusing to claim -SPAWN -NOAUDIO from StartInfo alone"
    }
    if ($Run.ObservedCommandLine -notmatch '(?i)(^|\s)-SPAWN(\s|$)') { throw "[$Label] observed client command line lacks -SPAWN: $($Run.ObservedCommandLine)" }
    if ($Run.ObservedCommandLine -notmatch '(?i)(^|\s)-NOAUDIO(\s|$)') { throw "[$Label] observed client command line lacks -NOAUDIO: $($Run.ObservedCommandLine)" }
    if ($Run.ObservedCommandLine -match '(?i)(^|\s)-NOSOUND(\s|$)') { throw "[$Label] unexpected -NOSOUND in observed command line" }
    $logPath = Join-Path $Dir 'logs\ra2.log'
    if (-not (Test-Path -LiteralPath $logPath)) { throw "[$Label] missing client log $logPath" }
    $log = [IO.File]::ReadAllText($logPath)
    $combined = $log + "`n" + $Run.Stderr + "`n" + $Run.Stdout
    # Fail closed: automated GUI runs must never initialize playback (the R60
    # user audio complaint; the launch is always -SPAWN -NOAUDIO).
    foreach ($audioMarker in $audioMarkers) {
        if ($combined.Contains($audioMarker)) {
            throw "[$Label] audio output was initialized during muted headless run (missing -NOAUDIO?): $audioMarker"
        }
    }
    # Forbidden failure markers in ANY real launch (control or mod).
    $forbidden = @(
        @{ Pattern = '(?im)panicked at|thread ''[^'']+'' panicked'; What = 'Rust panic' },
        @{ Pattern = '(?im)ERROR\s+oreo_ext(?:_ui)?\b'; What = 'oreo_ext error log' },
        @{ Pattern = '(?im)Validation Error|wgpu[^\r\n]{0,120}validation error|wgpu_core::[^\r\n]*[Vv]alidation'; What = 'wgpu validation error' }
    )
    foreach ($rule in $forbidden) {
        $hit = [regex]::Match($combined, $rule.Pattern)
        if ($hit.Success) { throw "[$Label] forbidden $($rule.What) in client log: $($hit.Value)" }
    }
    Assert-Contains $log 'GPU initialized:' "[$Label] client log"
    Assert-Contains $log 'CnCNet offline skirmish:' "[$Label] client log"
    Assert-Contains $log 'VERA20k shut down cleanly' "[$Label] client log"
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
        Label = $Label; Log = $log; LogPath = $logPath; LogBytes = ([IO.FileInfo]$logPath).Length; Result = $result; ExitCode = $Run.ExitCode
        Seconds = $Run.Seconds; ReplayPath = $replay.FullName; ReplayName = $replay.Name; ReplayBytes = $replay.Length
        ReplaySha256 = Get-FileSha256 $replay.FullName; FinalStateHash = [string]$ending.Groups[1].Value; LastTick = $lastTick; RawReplay = $raw
        ObservedCommandLine = $Run.ObservedCommandLine; CommandLineSource = $Run.CommandLineSource; Stderr = $Run.Stderr; Stdout = $Run.Stdout
    }
}

function Get-UiOverlayLines([string]$Log) {
    $out = @()
    foreach ($line in ($Log -split "\r?\n")) {
        $idx = $line.IndexOf('[UI-OVERLAY]')
        if ($idx -ge 0) { $out += $line.Substring($idx).TrimEnd() }
    }
    return $out
}

function Get-UiTargetLines([string]$Log) {
    # Every line logged by the Rust target `oreo_ext_ui`, message only
    # (timestamp and target stripped so repeated runs compare exactly).
    $out = @()
    foreach ($line in ($Log -split "\r?\n")) {
        $m = [regex]::Match($line, '\b(?:TRACE|DEBUG|INFO|WARN|ERROR)\s+oreo_ext_ui\]\s+(.*)$')
        if ($m.Success) { $out += $m.Groups[1].Value.TrimEnd() }
    }
    return $out
}

function Parse-CsharpTrace([string[]]$Lines) {
    $registers = @(); $states = @(); $toggles = @(); $transitions = @(); $unknown = @()
    foreach ($line in $Lines) {
        if ($line -match $rxRegister) { $registers += $line; continue }
        if ($line -match $rxToggle) {
            $toggles += [pscustomobject]@{ Raw = $line; From = $Matches['from']; To = $Matches['to']; Clicks = [long]$Matches['clicks']; Generation = [long]$Matches['gen']; Frame = [long]$Matches['frame'] }
            continue
        }
        if ($line -match $rxState) {
            $states += [pscustomobject]@{ Raw = $line; Pump = $Matches['pump']; Status = [int]$Matches['status']; Generation = [long]$Matches['gen']; ScreenGen = [long]$Matches['sgen']; ScreenW = [long]$Matches['sw']; ScreenH = [long]$Matches['sh']; Flags = [long]$Matches['flags']; Active = $Matches['active']; ScreenKnown = $Matches['known']; Nodes = [int]$Matches['nodes']; Buttons = [int]$Matches['buttons']; Toggle = $Matches['toggle']; Clicks = [long]$Matches['clicks']; Frame = [long]$Matches['frame'] }
            continue
        }
        if ($line -match $rxTransition) {
            $transitions += [pscustomobject]@{ Raw = $line; Pump = $Matches['pump']; Status = [int]$Matches['status']; Generation = [long]$Matches['gen'] }
            continue
        }
        $unknown += $line
    }
    return [pscustomobject]@{ Lines = $Lines; Registers = $registers; States = $states; Toggles = $toggles; Transitions = $transitions; Unknown = $unknown }
}

function Parse-RustTrace([string[]]$Lines) {
    $applied = @(); $drawn = @(); $cleared = @(); $clicks = @(); $probes = @(); $inputLines = @(); $other = @()
    foreach ($line in $Lines) {
        if ($line -match $rxApplied) {
            $applied += [pscustomobject]@{ Raw = $line; Generation = [long]$Matches['gen']; Applied = [long]$Matches['applied']; Nodes = [int]$Matches['nodes']; Runs = [int]$Matches['runs']; Instances = [int]$Matches['instances']; Width = [int]$Matches['fw']; Height = [int]$Matches['fh'] }
            continue
        }
        if ($line -match $rxDrawn) {
            $drawn += [pscustomobject]@{ Raw = $line; Runs = [int]$Matches['runs']; Instances = [int]$Matches['instances'] }
            continue
        }
        if ($line -match $rxCleared) {
            $cleared += [pscustomobject]@{ Raw = $line; Generation = [long]$Matches['gen']; Reason = $Matches['reason']; Nodes = [int]$Matches['nodes'] }
            continue
        }
        if ($line -match $rxUiClick) {
            $clicks += [pscustomobject]@{ Raw = $line; Serial = [long]$Matches['serial']; X = [long]$Matches['x']; Y = [long]$Matches['y'] }
            $inputLines += $line
            continue
        }
        if ($line -match $rxUiProbe) {
            $probes += [pscustomobject]@{ Raw = $line; Kind = $Matches['kind']; Scheduled = [int]$Matches['scheduled']; X = [long]$Matches['x']; Y = [long]$Matches['y'] }
            $inputLines += $line
            continue
        }
        if ($line -match $rxUiInput) { $inputLines += $line; continue }
        $other += $line
    }
    return [pscustomobject]@{ Lines = $Lines; Applied = $applied; Drawn = $drawn; Cleared = $cleared; Clicks = $clicks; Probes = $probes; InputLines = $inputLines; Other = $other }
}

function Assert-CsharpTrace($Trace, [string]$Label) {
    if ($Trace.Registers.Count -ne 1) { throw "[$Label] expected exactly 1 [UI-OVERLAY] register line, found $($Trace.Registers.Count)" }
    if ($Trace.Unknown.Count -ne 0) { throw "[$Label] unrecognized [UI-OVERLAY] lines: $($Trace.Unknown -join ' | ')" }
    if ($Trace.Transitions.Count -lt 1) { throw "[$Label] no [UI-OVERLAY] pump transition line" }
    foreach ($tr in $Trace.Transitions) {
        if ($tr.Status -ne 0) { throw "[$Label] component reported failed Pump status=$($tr.Status): $($tr.Raw)" }
    }
    $readyTransitions = @($Trace.Transitions | Where-Object { $_.Pump -eq 'ready' -and $_.Generation -ge 1 })
    if ($readyTransitions.Count -lt 1) { throw "[$Label] component never logged a ready Pump transition for generation >= 1" }
    if ($Trace.States.Count -lt 1) { throw "[$Label] no [UI-OVERLAY] state line (the component never observed the active overlay surface)" }
    $activeStates = @($Trace.States | Where-Object { $_.Active -eq '1' })
    if ($activeStates.Count -lt 1) { throw "[$Label] no [UI-OVERLAY] state line with active=1 (host screen never reported the overlay surface active)" }
    $previousClicks = 0
    foreach ($st in $Trace.States) {
        if ($st.Active -eq '1') {
            if ($st.Pump -ne 'ready') { throw "[$Label] active state line is not pump=ready: $($st.Raw)" }
            if ($st.Status -ne 0) { throw "[$Label] active state line has non-zero status: $($st.Raw)" }
            if ($st.ScreenKnown -ne '1' -or $st.ScreenW -le 0 -or $st.ScreenH -le 0) { throw "[$Label] active state line lacks a real host screen size: $($st.Raw)" }
            if (($st.Flags -band 1) -ne 1) { throw "[$Label] active state line flags lack the Active bit: $($st.Raw)" }
            if ($st.Generation -lt 1) { throw "[$Label] active state line generation is not >= 1: $($st.Raw)" }
            if ($st.Nodes -ne 3 -or $st.Buttons -ne 1) { throw "[$Label] active state tree is not 3 nodes / 1 button: $($st.Raw)" }
            if ($st.Toggle -notin @('Toggle', 'Toggled')) { throw "[$Label] active state toggle label unexpected: $($st.Raw)" }
        } else {
            if ($st.Pump -ne 'idle') { throw "[$Label] inactive state line is not pump=idle: $($st.Raw)" }
            if ($st.Nodes -notin @(0, 3) -or $st.Buttons -notin @(0, 1)) { throw "[$Label] inactive state tree count unexpected: $($st.Raw)" }
            if ($st.Toggle -notin @('absent', 'Toggle', 'Toggled')) { throw "[$Label] inactive state toggle label unexpected: $($st.Raw)" }
        }
        if ($st.Clicks -lt $previousClicks) { throw "[$Label] state clicks counter went backwards: $previousClicks -> $($st.Clicks) at $($st.Raw)" }
        if ($st.Clicks -gt $Trace.Toggles.Count) { throw "[$Label] state clicks=$($st.Clicks) exceeds observed toggle events $($Trace.Toggles.Count)" }
        $previousClicks = $st.Clicks
    }
    # Every toggle line must be an alternating real Click observation with a
    # contiguous cumulative counter; the component cannot synthesize these.
    for ($i = 0; $i -lt $Trace.Toggles.Count; $i++) {
        $t = $Trace.Toggles[$i]
        $expectedFrom = if (($i % 2) -eq 0) { 'Toggle' } else { 'Toggled' }
        $expectedTo = if (($i % 2) -eq 0) { 'Toggled' } else { 'Toggle' }
        if ($t.From -ne $expectedFrom -or $t.To -ne $expectedTo) { throw "[$Label] toggle #$($i + 1) has unexpected label transition $($t.From)->$($t.To): $($t.Raw)" }
        if ($t.Clicks -ne ($i + 1)) { throw "[$Label] toggle #$($i + 1) clicks counter is $($t.Clicks), expected $($i + 1): $($t.Raw)" }
        if ($t.Generation -lt 1) { throw "[$Label] toggle line has generation < 1: $($t.Raw)" }
        if ($t.Frame -lt 0) { throw "[$Label] toggle line has negative frame: $($t.Raw)" }
    }
    if ($Trace.Toggles.Count -eq 0) {
        foreach ($st in $Trace.States) {
            if ($st.Clicks -ne 0) { throw "[$Label] no toggle lines but state reports clicks=$($st.Clicks): $($st.Raw)" }
        }
    }
    # A state line is logged after Pump in its frame, so its cumulative clicks
    # counter must equal the number of toggle observations logged at frames
    # <= that state's frame.
    foreach ($st in $Trace.States) {
        $expectedClicks = @($Trace.Toggles | Where-Object { $_.Frame -le $st.Frame }).Count
        if ($st.Clicks -ne $expectedClicks) { throw "[$Label] state clicks=$($st.Clicks) at frame $($st.Frame) disagrees with $expectedClicks toggle event(s) observed at or before that frame" }
    }
    $firstActive = $activeStates[0]
    if ($firstActive.Clicks -ne 0) { throw "[$Label] first active state already reports clicks=$($firstActive.Clicks) before any toggle event" }
    return [pscustomobject]@{ FirstActive = $firstActive; ActiveStates = $activeStates }
}

function Assert-RustTrace($Trace, $Csharp, $CsharpInfo, [string]$Label) {
    if ($Trace.Other.Count -gt 0) {
        throw "[$Label] unrecognized oreo_ext_ui trace lines (update grammar if the Rust side added lines): $($Trace.Other -join ' | ')"
    }
    if ($Trace.Applied.Count -lt 1) { throw "[$Label] no 'ui overlay applied' trace from target oreo_ext_ui (is the R61 app wiring built into the exe?)" }
    if ($Trace.Drawn.Count -lt 1) { throw "[$Label] no 'ui overlay drawn' trace from target oreo_ext_ui (draw pass did not record extension runs)" }
    foreach ($ap in $Trace.Applied) {
        if ($ap.Applied -lt 1) { throw "[$Label] applied line reports applied=$($ap.Applied): $($ap.Raw)" }
        if ($ap.Nodes -ne 3) { throw "[$Label] applied line reports nodes=$($ap.Nodes), expected the sample's 3 nodes: $($ap.Raw)" }
        if ($ap.Runs -lt 2 -or $ap.Instances -lt 2) { throw "[$Label] applied line reports too few HUD paint runs/instances: $($ap.Raw)" }
        if ($ap.Width -le 0 -or $ap.Height -le 0) { throw "[$Label] applied line lacks a real frame size: $($ap.Raw)" }
    }
    foreach ($dr in $Trace.Drawn) {
        if ($dr.Runs -lt 2 -or $dr.Instances -lt 2) { throw "[$Label] drawn line reports too few runs/instances: $($dr.Raw)" }
        $matched = $false
        foreach ($ap in $Trace.Applied) { if ($ap.Runs -eq $dr.Runs -and $ap.Instances -eq $dr.Instances) { $matched = $true; break } }
        if (-not $matched) { throw "[$Label] drawn run/instance counts do not match any host HUD apply: $($dr.Raw)" }
    }
    foreach ($cl in $Trace.Cleared) {
        if ($cl.Reason -eq 'apply-failed') { throw "[$Label] host reported an overlay apply failure: $($cl.Raw)" }
    }
    # Cross-check the sample's observed host screen against the host's own
    # applied frame report, and the generation reported to C#.
    $firstActive = $CsharpInfo.FirstActive
    $genMatch = @($Trace.Applied | Where-Object { $_.Generation -eq $firstActive.Generation })
    if ($genMatch.Count -eq 0) { throw "[$Label] C# active generation $($firstActive.Generation) has no matching host applied gen in trace: $((@($Trace.Applied | ForEach-Object { $_.Raw })) -join ' | ')" }
    $screenMatch = @($Trace.Applied | Where-Object { $_.Width -eq $firstActive.ScreenW -and $_.Height -eq $firstActive.ScreenH })
    if ($screenMatch.Count -eq 0) { throw "[$Label] C# observed screen $($firstActive.ScreenW)x$($firstActive.ScreenH) does not match any host applied frame size" }
    # If the sample really toggled, the host must have emitted Click events and
    # re-applied the label diff (instances changes with the caption length).
    if ($Csharp.Toggles.Count -gt 0 -and $Trace.Clicks.Count -lt 1) { throw "[$Label] C# logged $($Csharp.Toggles.Count) toggle(s) but Rust trace shows no ui click event" }
    $runsSet = @($Trace.Applied | ForEach-Object { $_.Runs } | Sort-Object -Unique)
    $instanceSet = @($Trace.Applied | ForEach-Object { $_.Instances } | Sort-Object -Unique)
    return [pscustomobject]@{
        AppliedCount = $Trace.Applied.Count; DrawnCount = $Trace.Drawn.Count; ClearedCount = $Trace.Cleared.Count
        InitialApplied = $Trace.Applied[0]; RunsValues = $runsSet; InstancesValues = $instanceSet
        ClickEvents = $Trace.Clicks.Count; InputLines = $Trace.InputLines
        ProbeLines = @($Trace.Probes | ForEach-Object { $_.Raw })
        ProbeEvents = $Trace.Probes.Count
        ClearedLines = @($Trace.Cleared | ForEach-Object { $_.Raw })
    }
}

function Get-ResultSummary($Evidence) {
    return [ordered]@{
        result = [string]$Evidence.Result.result; exitCode = [int]$Evidence.ExitCode; frames = [int]$Evidence.Result.frames
        seconds = $Evidence.Seconds; logBytes = $Evidence.LogBytes; replay = $Evidence.ReplayName; replayBytes = $Evidence.ReplayBytes
        replaySha256 = $Evidence.ReplaySha256; finalStateHash = $Evidence.FinalStateHash; lastTick = $Evidence.LastTick
        observedCommandLine = $Evidence.ObservedCommandLine; commandLineSource = $Evidence.CommandLineSource
        audioMarkersAbsent = $true
    }
}

function Initialize-PlayerDir([string]$Dir) {
    New-Item -ItemType Directory -Force -Path $Dir | Out-Null
    Write-TextFile (Join-Path $Dir 'config.toml') $configText
    Write-TextFile (Join-Path $Dir 'VERA.INI') "[Intro]`r`nPlay=no`r`n"
    Write-TextFile (Join-Path $Dir 'spawn.ini') $spawnIni
    Copy-Item -LiteralPath $mapSource -Destination (Join-Path $Dir 'spawnmap.map') -Force
}

$finalSummary = [ordered]@{ started = (Get-Date).ToString('o'); pack = $Pack; runtime = $Runtime; ticks = $Ticks; checks = @() }
$exitCode = 0
try {
    if (-not (Test-Path -LiteralPath $ExePath)) { throw "real client executable not found: $ExePath" }
    if (-not (Test-Path -LiteralPath (Join-Path $Ra2Dir 'ra2md.mix'))) { throw "retail Data directory not found or missing ra2md.mix: $Ra2Dir" }
    if ($Build) {
        Write-Output "--- building $Runtime pack (-Build) ---"
        $proj = Join-Path $RepoRoot $spec.ProjectRel
        if ($spec.BuildMode -eq 'publish') {
            & dotnet publish $proj -c Release -r win-x64 --nologo
        } else {
            & dotnet build $proj -c Release --nologo
        }
        if ($LASTEXITCODE -ne 0) { throw "pack build failed for $Runtime ($LASTEXITCODE)" }
    }
    if (-not (Test-Path -LiteralPath $packSource)) { throw "pack output not found: $packSource (build it with -Build or publish it first)" }
    if ($Runtime -eq 'CoreCLR' -and -not (Test-Path -LiteralPath (Join-Path $RepoRoot $spec.BridgeRel))) { throw "CoreCLR bridge not found: $(Join-Path $RepoRoot $spec.BridgeRel)" }
    $ExePath = (Resolve-Path -LiteralPath $ExePath).Path
    $Ra2Dir = (Resolve-Path -LiteralPath $Ra2Dir).Path
    $exeInfo = Get-Item -LiteralPath $ExePath
    $exeSha = Get-FileSha256 $ExePath
    Write-Output "== real client UI overlay E2E: runtime=$Runtime ticks=$Ticks =="
    Write-Output "client: $ExePath"
    Write-Output "client bytes=$($exeInfo.Length) mtime=$($exeInfo.LastWriteTime.ToString('o')) sha256=$exeSha"
    Write-Output "pack source: $packSource sha256=$(Get-FileSha256 $packSource)"
    $finalSummary['exePath'] = $ExePath
    $finalSummary['exeSha256'] = $exeSha
    $finalSummary['exeBytes'] = $exeInfo.Length
    $finalSummary['exeMtime'] = $exeInfo.LastWriteTime.ToString('o')
    $finalSummary['packSource'] = $packSource
    $finalSummary['packSourceSha256'] = Get-FileSha256 $packSource
    $finalSummary['evidenceLevel'] = [ordered]@{
        traceLevel = 'client-own logs: oreo_ext_ui host apply/draw trace + oreo_ext [UI-OVERLAY] component lines'
        simulationLevel = 'spawn_result.json + diagnostic replay + --replay-verify final_state_hash'
        pixelLevel = 'not captured: no GPU readback/screenshot performed by this script; draw-pass trace only'
        inputLevel = 'no CUA/desktop input; real host Click events only if a client-side input hook delivered them (see trace.toggleEvents/clicks)'
    }

    New-Item -ItemType Directory -Force -Path $WorkDir | Out-Null
    $controlDir = Join-Path $WorkDir 'control'
    $control2Dir = Join-Path $WorkDir 'control2'
    $modDir = Join-Path $WorkDir 'mod'
    $mod2Dir = Join-Path $WorkDir 'mod2'
    $inputDir = Join-Path $WorkDir 'mod-input'
    $input2Dir = Join-Path $WorkDir 'mod-input2'
    $mapGenDir = Join-Path $WorkDir 'mapgen'
    $cliDir = Join-Path $WorkDir 'cli'
    $runDir = Join-Path $WorkDir 'runs'
    foreach ($owned in @($controlDir, $control2Dir, $modDir, $mod2Dir, $inputDir, $input2Dir, $mapGenDir, $cliDir, $runDir)) {
        if (Test-Path -LiteralPath $owned) { Remove-Item -LiteralPath $owned -Recurse -Force }
    }
    foreach ($owned in @($mapGenDir, $cliDir, $runDir)) { New-Item -ItemType Directory -Force -Path $owned | Out-Null }

    $spawnIni = @"
[Settings]
Name=OreoUiProbe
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
        Write-TextFile (Join-Path $mapGenDir 'config.toml') $configText
        $sed = "[RandomMap]`r`nWidth=0`r`nHeight=0`r`nNumPlayers=2`r`nSeed=4242`r`nMapType=1`r`nTheater=0`r`nVeraFair=yes`r`n"
        Write-TextFile (Join-Path $mapGenDir 'input.sed') $sed
        $mapOut = Join-Path $WorkDir 'generated-spawnmap.yrm'
        if (Test-Path -LiteralPath $mapOut) { Remove-Item -LiteralPath $mapOut -Force }
        # The map generator is a CLI invocation, not a GUI client run.
        Clear-AllNamedEnv
        $gen = Invoke-ClientCli 'generate-map' @('--generate-map', '--sed', (Join-Path $mapGenDir 'input.sed'), '--output', $mapOut, '--no-mod') $mapGenDir
        if ($gen.ExitCode -ne 0) { throw "--generate-map failed ($($gen.ExitCode)): $($gen.Stderr)" }
        if (-not (Test-Path -LiteralPath $mapOut)) { throw '--generate-map reported success but wrote no file' }
        Write-Output "generated map: $mapOut bytes=$((Get-Item -LiteralPath $mapOut).Length) sha256=$(Get-FileSha256 $mapOut)"
        Write-Output "generate-map receipt: $($gen.Stdout)"
        $mapSource = $mapOut
    }
    $mapSha = Get-FileSha256 $mapSource
    $finalSummary['mapSha256'] = $mapSha
    $finalSummary['mapBytes'] = (Get-Item -LiteralPath $mapSource).Length
    $finalSummary['spawnIni'] = [ordered]@{ name = 'OreoUiProbe'; playerCount = 1; aiPlayers = 1; seed = '-2147483648'; credits = 5000; gameSpeed = 1 }

    foreach ($dir in @($controlDir, $control2Dir, $modDir, $mod2Dir, $inputDir, $input2Dir)) { Initialize-PlayerDir $dir }

    # Install the pack under <playerdir>/Mods/UiOverlay/extensions for auto-discovery.
    $extDir = Join-Path $modDir ('Mods\' + $spec.ModName + '\extensions')
    New-Item -ItemType Directory -Force -Path $extDir | Out-Null
    $componentRows = @([ordered]@{ id = 'demo.ui.overlay'; version = '1.0.0'; schema = 1 })
    if ($Runtime -eq 'NativeAOT') {
        $installedDll = Join-Path $extDir $spec.Dll
        Copy-Item -LiteralPath $packSource -Destination $installedDll -Force
        $packSha = Get-FileSha256 $installedDll
        $manifest = [ordered]@{
            schema = 1; id = $spec.ManifestId; name = $spec.ManifestName; version = '0.1.0'
            components = $componentRows
            runtimes = @([ordered]@{ kind = 'nativeaot-pack'; path = $spec.Dll; components = $componentRows; sha256 = $packSha })
            trust = 'trusted'; permissions = @()
        }
        $manifestPath = Join-Path $extDir 'manifest.json'
        Write-TextFile $manifestPath ($manifest | ConvertTo-Json -Depth 8)
        Write-Output "mod (NativeAOT auto-discovery): $installedDll bytes=$((Get-Item -LiteralPath $installedDll).Length) sha256=$packSha"
        $finalSummary['packDllSha256'] = $packSha
        $finalSummary['packDllBytes'] = (Get-Item -LiteralPath $installedDll).Length
        $finalSummary['installedDll'] = $installedDll
    } else {
        $bridgeSrc = Join-Path $RepoRoot $spec.BridgeRel
        $bridgeDst = Join-Path $extDir 'bridge\oreo_coreclr_bridge.dll'
        $packsDir = Join-Path $extDir 'packs\ui-overlay'
        New-Item -ItemType Directory -Force -Path (Split-Path -Parent $bridgeDst) | Out-Null
        New-Item -ItemType Directory -Force -Path $packsDir | Out-Null
        Copy-Item -LiteralPath $bridgeSrc -Destination $bridgeDst -Force
        # Render the whole pack output (pack + UiOverlayDemo + fixed SDK/Raw
        # dependencies + deps.json/runtimeconfig.json) beside the pack DLL so
        # the CoreCLR bridge resolves the fixed managed SDK at runtime.
        Get-ChildItem -LiteralPath $packOutput -File | ForEach-Object { Copy-Item -LiteralPath $_.FullName -Destination (Join-Path $packsDir $_.Name) -Force }
        $installedDll = Join-Path $packsDir $spec.Dll
        $packSha = Get-FileSha256 $installedDll
        $bridgeSha = Get-FileSha256 $bridgeDst
        $manifest = [ordered]@{
            schema = 1; id = $spec.ManifestId; name = $spec.ManifestName; version = '0.1.0'
            components = $componentRows
            runtimes = [ordered]@{
                coreclr = [ordered]@{
                    kind = 'coreclr'; bridge = 'bridge/oreo_coreclr_bridge.dll'; packs = @('packs/ui-overlay/' + $spec.Dll)
                    hashes = [ordered]@{ 'bridge/oreo_coreclr_bridge.dll' = $bridgeSha; ('packs/ui-overlay/' + $spec.Dll) = $packSha }
                }
            }
            trust = 'trusted'; permissions = @()
        }
        $manifestPath = Join-Path $extDir 'manifest.json'
        Write-TextFile $manifestPath ($manifest | ConvertTo-Json -Depth 10)
        Write-Output "mod (CoreCLR auto-discovery): pack=$installedDll sha256=$packSha bridge=$bridgeDst sha256=$bridgeSha"
        $finalSummary['packDllSha256'] = $packSha
        $finalSummary['packDllBytes'] = (Get-Item -LiteralPath $installedDll).Length
        $finalSummary['bridgeSha256'] = $bridgeSha
        $finalSummary['bridgeBytes'] = (Get-Item -LiteralPath $bridgeDst).Length
        $finalSummary['installedDll'] = $installedDll
    }
    $finalSummary['manifestPath'] = $manifestPath
    $finalSummary['manifestSha256'] = Get-FileSha256 $manifestPath
    $modPrefix = 'Mods\' + $spec.ModName + '\extensions\'
    if ($Runtime -eq 'NativeAOT') {
        $hashEvidenceLines = @('manifest sha256 verified for ' + $modPrefix + $spec.Dll + ': ' + $packSha)
    } else {
        # CoreCLR entries verify and log every artifact declared in hashes.
        $hashEvidenceLines = @(
            ('manifest sha256 verified for ' + $modPrefix + 'bridge/oreo_coreclr_bridge.dll: ' + $bridgeSha),
            ('manifest sha256 verified for ' + $modPrefix + 'packs/ui-overlay/' + $spec.Dll + ': ' + $packSha),
            ('manifest hashes verified for ' + $modPrefix + 'bridge/oreo_coreclr_bridge.dll: 2 artifact(s) (bridge + all packs)')
        )
    }
    $finalSummary['hashEvidenceLines'] = @($hashEvidenceLines)

    # Second fresh launch: identical installed layout under mod2 so the repeat
    # run also auto-discovers the pack from its own working directory.
    $ext2Dir = Join-Path $mod2Dir ('Mods\' + $spec.ModName + '\extensions')
    New-Item -ItemType Directory -Force -Path (Split-Path -Parent $ext2Dir) | Out-Null
    Copy-Item -LiteralPath $extDir -Destination $ext2Dir -Recurse -Force
    foreach ($probeDir in @($inputDir, $input2Dir)) {
        $probeExtDir = Join-Path $probeDir ('Mods\' + $spec.ModName + '\extensions')
        New-Item -ItemType Directory -Force -Path (Split-Path -Parent $probeExtDir) | Out-Null
        Copy-Item -LiteralPath $extDir -Destination $probeExtDir -Recurse -Force
    }

    # Real hidden GUI runs, auto-discovery only: clear every OREO_* override
    # and RUST_LOG (default file filter `info,wgpu_hal=error` shows the
    # oreo_ext_ui target at info); always -SPAWN -NOAUDIO.
    Clear-AllNamedEnv
    [Environment]::SetEnvironmentVariable('VERA20K_SPAWN_HIDDEN_WINDOW', '1', 'Process')
    [Environment]::SetEnvironmentVariable('VERA20K_SPAWN_LEAVE_AT_FRAME', [string]$Ticks, 'Process')
    [Environment]::SetEnvironmentVariable('VERA20K_UI_OVERLAY_TRACE', '1', 'Process')
    Write-Output "--- real GUI client: -SPAWN -NOAUDIO (offline skirmish, hidden automated window, auto-leave at frame $Ticks) ---"

    # ---------- stock controls (no pack installed) ----------
    $controlRun = Invoke-ClientGame $controlDir 'control'
    $control = Read-GameEvidence $controlDir 'control' $controlRun
    Write-Output "control: result=$($control.Result.result) frames=$($control.Result.frames) replay=$($control.ReplayName) final_state_hash=$($control.FinalStateHash) log_bytes=$($control.LogBytes)"
    if ($control.Log -match 'oreo_ext|loaded oreo-pack|native extension manifest|\[UI-OVERLAY\]|ui overlay (applied|drawn|cleared)') { throw 'control log unexpectedly mentions extension loading, UI overlay or component lines' }
    if ((Get-UiOverlayLines $control.Log).Count -ne 0) { throw 'control log unexpectedly has [UI-OVERLAY] lines' }
    if ((Get-UiTargetLines $control.Log).Count -ne 0) { throw 'control log unexpectedly has oreo_ext_ui target lines' }
    if ($control.Result.result -ne 'quit' -or [int]$control.Result.frames -ne $Ticks) { throw "control run did not complete the bounded match: result=$($control.Result.result) frames=$($control.Result.frames)" }
    if ($control.LastTick -ne $Ticks) { throw "control replay last tick $($control.LastTick) differs from $Ticks" }

    $control2Run = Invoke-ClientGame $control2Dir 'control2'
    $control2 = Read-GameEvidence $control2Dir 'control2' $control2Run
    Write-Output "control2: result=$($control2.Result.result) frames=$($control2.Result.frames) replay=$($control2.ReplayName) final_state_hash=$($control2.FinalStateHash)"
    if ($control2.Log -match 'oreo_ext|loaded oreo-pack|native extension manifest|\[UI-OVERLAY\]|ui overlay (applied|drawn|cleared)') { throw 'control2 log unexpectedly mentions extension loading, UI overlay or component lines' }
    if ($control2.Result.result -ne 'quit' -or [int]$control2.Result.frames -ne $Ticks -or $control2.LastTick -ne $Ticks) { throw 'control2 run did not complete the bounded match' }
    if ($control2.FinalStateHash -ne $control.FinalStateHash) { throw "control baseline is not repeatable: $($control.FinalStateHash) vs $($control2.FinalStateHash)" }

    # ---------- mod runs (auto-discovered Pack.UiOverlay) ----------
    $modRun = Invoke-ClientGame $modDir 'mod'
    $mod = Read-GameEvidence $modDir 'mod' $modRun
    Write-Output "mod: result=$($mod.Result.result) frames=$($mod.Result.frames) replay=$($mod.ReplayName) final_state_hash=$($mod.FinalStateHash) log_bytes=$($mod.LogBytes)"
    $mod2Run = Invoke-ClientGame $mod2Dir 'mod2'
    $mod2 = Read-GameEvidence $mod2Dir 'mod2' $mod2Run
    Write-Output "mod2: result=$($mod2.Result.result) frames=$($mod2.Result.frames) replay=$($mod2.ReplayName) final_state_hash=$($mod2.FinalStateHash) log_bytes=$($mod2.LogBytes)"

    foreach ($ev in @($mod, $mod2)) {
        $lbl = $ev.Label
        Assert-Contains $ev.Log 'GPU initialized:' "[$lbl] client log"
        Assert-Contains $ev.Log 'CnCNet offline skirmish:' "[$lbl] client log"
        Assert-Contains $ev.Log 'VERA20k shut down cleanly' "[$lbl] client log"
        foreach ($evidenceLine in $hashEvidenceLines) { Assert-Contains $ev.Log $evidenceLine "[$lbl] client log" }
        Assert-Contains $ev.Log $spec.LoadedLine "[$lbl] client log"
        Assert-Contains $ev.Log 'demo.ui.overlay@1.0.0#1' "[$lbl] client log"
        if ($ev.Result.result -ne 'quit' -or [int]$ev.Result.frames -ne $Ticks) { throw "[$lbl] run did not complete the bounded match: result=$($ev.Result.result) frames=$($ev.Result.frames)" }
        if ($ev.LastTick -ne $Ticks) { throw "[$lbl] replay last tick $($ev.LastTick) differs from $Ticks" }
    }
    if ($mod2.FinalStateHash -ne $mod.FinalStateHash) { throw "mod final state hash is not repeatable: $($mod.FinalStateHash) vs $($mod2.FinalStateHash)" }
    # Loading a native extension pack changes the session's replay identity
    # (startup initial_hash), so mod and control hashes are legitimately
    # distinct; the normalized replays must otherwise be identical and the
    # replay-verify matrix below proves each replay only verifies under its
    # own pack configuration.
    if ($mod.FinalStateHash -eq $control.FinalStateHash) { throw "overlay pack run unexpectedly shares the stock control final state hash ($($mod.FinalStateHash)); native extension presence is part of the session startup hash" }
    function Get-ReplayContentWithoutHashes([string]$Raw) {
        $s = [regex]::Replace($Raw, '"state_hash"\s*:\s*\d+', '"state_hash":<hash>')
        return [regex]::Replace($s, '"initial_hash"\s*:\s*\d+', '"initial_hash":<hash>')
    }
    $controlNormalized = Get-ReplayContentWithoutHashes $control.RawReplay
    $modNormalized = Get-ReplayContentWithoutHashes $mod.RawReplay
    if ($controlNormalized -ne $modNormalized) { throw 'control and mod replays differ in recorded simulation content beyond initial_hash/state_hash; overlay pack must not alter gameplay' }
    Write-Output "PASS load+isolation: auto-discovered manifest verified, runtime loaded; mod hash repeatable ($($mod.FinalStateHash)) and distinct from stock ($($control.FinalStateHash)) only by native-extension session identity; control/mod replays are byte-identical after normalizing initial_hash/state_hash"

    # ---------- C# component trace ----------
    $csharpLines1 = Get-UiOverlayLines $mod.Log
    $csharpLines2 = Get-UiOverlayLines $mod2.Log
    $csharp1 = Parse-CsharpTrace $csharpLines1
    $csharp2 = Parse-CsharpTrace $csharpLines2
    $info1 = Assert-CsharpTrace $csharp1 'mod'
    $info2 = Assert-CsharpTrace $csharp2 'mod2'
    $csharpTx1 = $csharpLines1 -join "`n"
    $csharpTx2 = $csharpLines2 -join "`n"
    $csharpSha1 = Get-TextSha256 $csharpTx1
    $csharpSha2 = Get-TextSha256 $csharpTx2
    if ($csharpLines1.Count -ne $csharpLines2.Count -or $csharpTx1 -ne $csharpTx2) {
        throw "C# [UI-OVERLAY] transcript differs between fresh mod runs (run1 lines=$($csharpLines1.Count) sha=$csharpSha1; run2 lines=$($csharpLines2.Count) sha=$csharpSha2)"
    }
    Write-Output "PASS C# component trace: $($csharpLines1.Count) [UI-OVERLAY] lines, sha256=$csharpSha1, byte-identical across two fresh real-client launches (timestamps excluded)"
    foreach ($ln in $csharpLines1) { Write-Output ("  LOG " + $ln) }

    # ---------- Rust host trace ----------
    $rustLines1 = Get-UiTargetLines $mod.Log
    $rustLines2 = Get-UiTargetLines $mod2.Log
    $rust1 = Parse-RustTrace $rustLines1
    $rust2 = Parse-RustTrace $rustLines2
    $rustInfo1 = Assert-RustTrace $rust1 $csharp1 $info1 'mod'
    $rustInfo2 = Assert-RustTrace $rust2 $csharp2 $info2 'mod2'
    $rustTx1 = $rustLines1 -join "`n"
    $rustTx2 = $rustLines2 -join "`n"
    $rustSha1 = Get-TextSha256 $rustTx1
    $rustSha2 = Get-TextSha256 $rustTx2
    if ($rustLines1.Count -ne $rustLines2.Count -or $rustTx1 -ne $rustTx2) {
        throw "Rust oreo_ext_ui trace differs between fresh mod runs (run1 lines=$($rustLines1.Count) sha=$rustSha1; run2 lines=$($rustLines2.Count) sha=$rustSha2)"
    }
    Write-Output "PASS Rust host trace: $($rustLines1.Count) oreo_ext_ui lines, sha256=$rustSha1, identical across two fresh real-client launches (timestamps/target stripped)"
    foreach ($ln in $rustLines1) { Write-Output ("  RUST " + $ln) }

    # The static mod runs have NO synthetic input env: they must show the
    # overlay applied and painted while every click/toggle/probe count is zero.
    if ($csharp1.Toggles.Count -ne 0) { throw "static mod run (no input probe env) unexpectedly logged $($csharp1.Toggles.Count) toggle event(s)" }
    if ($rust1.Clicks.Count -ne 0 -or $rustInfo1.ClickEvents -ne 0) { throw "static mod run unexpectedly had click events without probe env" }
    if ($rust1.Probes.Count -ne 0 -or $rust1.InputLines.Count -ne 0) { throw "static mod run unexpectedly had input/probe lines without probe env: $($rust1.InputLines -join ' | ')" }
    Write-Output "PASS static overlay trace: no probe env -> clicks=0, no pointer/click/probe lines, no [UI-OVERLAY] toggle lines; host applied & drew the static tree"

    $inputExercised = $false
    $inputToggleCount = 0
    $inputRuns = @()
    if (-not $NoInputProbe) {
        Clear-AllNamedEnv
        [Environment]::SetEnvironmentVariable('VERA20K_SPAWN_HIDDEN_WINDOW', '1', 'Process')
        [Environment]::SetEnvironmentVariable('VERA20K_SPAWN_LEAVE_AT_FRAME', [string]$Ticks, 'Process')
        [Environment]::SetEnvironmentVariable('VERA20K_UI_OVERLAY_TRACE', '1', 'Process')
        [Environment]::SetEnvironmentVariable('VERA20K_UI_PROBE_HOVER_AT_FRAME', [string]$HoverFrame, 'Process')
        [Environment]::SetEnvironmentVariable('VERA20K_UI_PROBE_CLICK_AT_FRAME', [string]$ClickFrame, 'Process')
        foreach ($axis in @('VERA20K_UI_PROBE_HOVER_X', 'VERA20K_UI_PROBE_CLICK_X')) { [Environment]::SetEnvironmentVariable($axis, '96', 'Process') }
        foreach ($axis in @('VERA20K_UI_PROBE_HOVER_Y', 'VERA20K_UI_PROBE_CLICK_Y')) { [Environment]::SetEnvironmentVariable($axis, '125', 'Process') }
        Write-Output "--- real GUI client with -SPAWN-only synthetic pointer driver: hover at frame $HoverFrame, left click at frame $ClickFrame, both at frame pixels (96,125) = toggle center ---"
        foreach ($case in @(@{ Dir = $inputDir; Label = 'mod-input' }, @{ Dir = $input2Dir; Label = 'mod-input2' })) {
            $caseDir = $case.Dir; $caseLabel = $case.Label
            $probeRun = Invoke-ClientGame $caseDir $caseLabel
            $probeEv = Read-GameEvidence $caseDir $caseLabel $probeRun
            Write-Output "$caseLabel (input probe): result=$($probeEv.Result.result) frames=$($probeEv.Result.frames) replay=$($probeEv.ReplayName) final_state_hash=$($probeEv.FinalStateHash) log_bytes=$($probeEv.LogBytes)"
            foreach ($evidenceLine in $hashEvidenceLines) { Assert-Contains $probeEv.Log $evidenceLine "[$caseLabel] client log" }
            Assert-Contains $probeEv.Log $spec.LoadedLine "[$caseLabel] client log"
            if ($probeEv.Result.result -ne 'quit' -or [int]$probeEv.Result.frames -ne $Ticks) { throw "[$caseLabel] run did not complete the bounded match: result=$($probeEv.Result.result) frames=$($probeEv.Result.frames)" }
            if ($probeEv.LastTick -ne $Ticks) { throw "[$caseLabel] replay last tick $($probeEv.LastTick) differs from $Ticks" }
            if ($probeEv.FinalStateHash -ne $mod.FinalStateHash) { throw "[$caseLabel] input run final hash $($probeEv.FinalStateHash) differs from the static mod run hash $($mod.FinalStateHash); hover/click on the overlay must not alter simulation state" }
            if ((Get-ReplayContentWithoutHashes $probeEv.RawReplay) -ne $modNormalized) { throw "[$caseLabel] input run replay differs from static mod replay beyond state hashes; pointer events/toggle must not alter simulation content" }
            $probeCsharpLines = @(Get-UiOverlayLines $probeEv.Log)
            $probeRustLines = @(Get-UiTargetLines $probeEv.Log)
            $probeCsharp = Parse-CsharpTrace $probeCsharpLines
            $probeRust = Parse-RustTrace $probeRustLines
            $probeCsharpInfo = Assert-CsharpTrace $probeCsharp $caseLabel
            $probeRustInfo = Assert-RustTrace $probeRust $probeCsharp $probeCsharpInfo $caseLabel
            if ($probeCsharp.Toggles.Count -ne 1) { throw "[$caseLabel] expected exactly 1 real toggle from one probe click, found $($probeCsharp.Toggles.Count); toggle lines: $((@($probeCsharp.Toggles | ForEach-Object { $_.Raw })) -join ' | ')" }
            $tog = $probeCsharp.Toggles[0]
            if ($tog.From -ne 'Toggle' -or $tog.To -ne 'Toggled' -or $tog.Clicks -ne 1) { throw "[$caseLabel] toggle line unexpected: $($tog.Raw)" }
            # Probe must have fired once with the configured frame and real toggle-center coordinates.
            $hoverProbes = @($probeRust.Probes | Where-Object { $_.Kind -eq 'hover' -and $_.Scheduled -eq $HoverFrame -and $_.X -eq 96 -and $_.Y -eq 125 })
            $clickProbes = @($probeRust.Probes | Where-Object { $_.Kind -eq 'click' -and $_.Scheduled -eq $ClickFrame -and $_.X -eq 96 -and $_.Y -eq 125 })
            if ($hoverProbes.Count -ne 1) { throw "[$caseLabel] expected exactly 1 'ui probe hover scheduled=$HoverFrame x=96 y=125' line, found $($hoverProbes.Count); probe lines: $((@($probeRust.Probes | ForEach-Object { $_.Raw })) -join ' | ')" }
            if ($clickProbes.Count -ne 1) { throw "[$caseLabel] expected exactly 1 'ui probe click scheduled=$ClickFrame x=96 y=125' line, found $($clickProbes.Count); probe lines: $((@($probeRust.Probes | ForEach-Object { $_.Raw })) -join ' | ')" }
            # The injected pointer must have traversed the real hover/press/click route at the toggle.
            $hoverEnters = @($probeRust.InputLines | Where-Object { $_ -match $rxUiPointerHoverEnter })
            if ($hoverEnters.Count -lt 1) { throw "[$caseLabel] probe hover produced no 'ui pointer hover serial=<s> enter=1' line; input lines: $($probeRust.InputLines -join ' | ')" }
            $presses = @($probeRust.InputLines | Where-Object { $_ -match $rxUiPointerPress })
            if ($presses.Count -lt 1) { throw "[$caseLabel] probe click produced no 'ui pointer press serial=<s>' line; input lines: $($probeRust.InputLines -join ' | ')" }
            $clickSerial3 = @($probeRust.Clicks | Where-Object { $_.Serial -eq 3 -and $_.X -eq 96 -and $_.Y -eq 125 })
            if ($clickSerial3.Count -lt 1) { throw "[$caseLabel] no 'ui click serial=3 x=96 y=125' line for the toggle button; click lines: $((@($probeRust.Clicks | ForEach-Object { $_.Raw })) -join ' | ')" }
            if ($probeRust.Clicks.Count -lt 1) { throw "[$caseLabel] Rust trace shows no click event for the probe click" }
            # The toggle label SetText diff must reach the host and be painted again.
            if ($probeRust.Applied.Count -lt 2) { throw "[$caseLabel] expected at least an initial apply and a post-click label re-apply, got $($probeRust.Applied.Count) applied line(s): $((@($probeRust.Applied | ForEach-Object { $_.Raw })) -join ' | ')" }
            $reapplies = @($probeRust.Applied | Where-Object { $_.Applied -eq 1 })
            if ($reapplies.Count -lt 1) { throw "[$caseLabel] no post-click applied=1 label-diff line: $((@($probeRust.Applied | ForEach-Object { $_.Raw })) -join ' | ')" }
            $paintPairs = @($probeRust.Applied | ForEach-Object { "$($_.Runs)/$($_.Instances)" } | Sort-Object -Unique)
            if ($paintPairs.Count -lt 2) { throw "[$caseLabel] host overlay paint counts did not change after the caption toggled: $(@($paintPairs) -join ', ')" }
            $lastApplied = $probeRust.Applied[$probeRust.Applied.Count - 1]
            $drawnForLast = @($probeRust.Drawn | Where-Object { $_.Runs -eq $lastApplied.Runs -and $_.Instances -eq $lastApplied.Instances })
            if ($drawnForLast.Count -lt 1) { throw "[$caseLabel] toggled picture (runs=$($lastApplied.Runs) instances=$($lastApplied.Instances)) never logged as drawn; drawn: $((@($probeRust.Drawn | ForEach-Object { $_.Raw })) -join ' | ')" }
            $inputRuns += [pscustomobject]@{ Label = $caseLabel; Evidence = $probeEv; Csharp = $probeCsharp; Rust = $probeRust; CsharpInfo = $probeCsharpInfo; RustInfo = $probeRustInfo; CsharpLines = $probeCsharpLines; RustLines = $probeRustLines }
        }
        $inCsharp1 = $inputRuns[0].CsharpLines -join "`n"; $inCsharp2 = $inputRuns[1].CsharpLines -join "`n"
        $inRust1 = $inputRuns[0].RustLines -join "`n"; $inRust2 = $inputRuns[1].RustLines -join "`n"
        $inCsharpSha1 = Get-TextSha256 $inCsharp1; $inCsharpSha2 = Get-TextSha256 $inCsharp2
        $inRustSha1 = Get-TextSha256 $inRust1; $inRustSha2 = Get-TextSha256 $inRust2
        if ($inputRuns[0].CsharpLines.Count -ne $inputRuns[1].CsharpLines.Count -or $inCsharp1 -ne $inCsharp2) { throw "C# [UI-OVERLAY] input-run transcript differs between two fresh real-client launches (sha $inCsharpSha1 vs $inCsharpSha2)" }
        if ($inputRuns[0].RustLines.Count -ne $inputRuns[1].RustLines.Count -or $inRust1 -ne $inRust2) { throw "Rust oreo_ext_ui input-run trace differs between two fresh real-client launches (sha $inRustSha1 vs $inRustSha2)" }
        $inputExercised = $true
        $inputToggleCount = $inputRuns[0].Csharp.Toggles.Count
        Write-Output "PASS real input route: probe hover(scheduled=$HoverFrame) + click(scheduled=$ClickFrame at 96,125) -> ui hover enter/press/click serial=3 -> C# toggle Toggle->Toggled clicks=1 -> host applied=1 re-apply and drawn picture; deterministic across 2 fresh runs (C# sha256=$inCsharpSha1, Rust sha256=$inRustSha1)"
        foreach ($ln in $inputRuns[0].CsharpLines) { Write-Output ("  INPUT-LOG " + $ln) }
        foreach ($ln in $inputRuns[0].RustLines) { Write-Output ("  INPUT-RUST " + $ln) }
    } else {
        Write-Output "NOTE -NoInputProbe: no click was delivered; the static overlay tree was applied/painted but click/toggle remains unexercised in the real client. No pixel claim is made."
    }

    # ---------- real client CLI --replay-verify matrix ----------
    Write-Output "--- real client CLI: --replay-verify cross-checks ---"
    $verifyResults = [ordered]@{}
    function Set-VerifyEnv([bool]$WithExtension) {
        Clear-AllNamedEnv
        if (-not $WithExtension) { return }
        if ($Runtime -eq 'NativeAOT') {
            [Environment]::SetEnvironmentVariable('OREO_NATIVE_EXTENSIONS', $installedDll, 'Process')
        } else {
            [Environment]::SetEnvironmentVariable('OREO_NATIVE_EXTENSIONS_MANIFEST', $manifestPath, 'Process')
        }
    }
    function Invoke-VerifyCase([string]$Label, [string]$ReplayPath, [bool]$WithExtension, [int]$ExpectExit, [string]$ExpectHash) {
        Set-VerifyEnv $WithExtension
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
        $verifyResults[$Label] = [ordered]@{ withExtension = $WithExtension; exit = $res.ExitCode; final_state_hash = $hash; stderr = $res.Stderr; stdout = $res.Stdout; seconds = $res.Seconds }
        return $res
    }
    # Stock control replay: passes without extension and reproduces the GUI hash.
    [void](Invoke-VerifyCase 'control-noext' $control.ReplayPath $false 0 $control.FinalStateHash)
    # The same stock replay under the pack environment is rejected: loading a
    # native extension changes the reconstructed session startup hash.
    [void](Invoke-VerifyCase 'control-with-ext' $control.ReplayPath $true 1 '')
    # Mod-recorded replay with the matching pack: passes and reproduces the GUI mod hash.
    [void](Invoke-VerifyCase 'mod-with-ext' $mod.ReplayPath $true 0 $mod.FinalStateHash)
    [void](Invoke-VerifyCase 'mod2-with-ext' $mod2.ReplayPath $true 0 $mod2.FinalStateHash)
    # Mod replay without the pack is rejected for the same startup-hash reason.
    [void](Invoke-VerifyCase 'mod-noext' $mod.ReplayPath $false 1 '')
    Write-Output "PASS replay verification: stock control replay passes stock / is rejected under pack (startup hash differs); mod replays pass only with the matching pack and reproduce final_state_hash=$($mod.FinalStateHash)"
    $realLaunchCount = 4 + $inputRuns.Count
    $finalSummary['checks'] += [ordered]@{ id = 'audio-fail-closed'; ok = $true; detail = "all $realLaunchCount real launches ran with observed OS cmdline -SPAWN -NOAUDIO; AudioIndex: loaded / SFX output buffer: / Music track not found: absent from logs+stderr+stdout" }
    $finalSummary['checks'] += [ordered]@{ id = 'control-isolation'; ok = $true; detail = 'control and control2 logs contain no oreo_ext / loaded oreo-pack / [UI-OVERLAY] / oreo_ext_ui lines; clean shutdown; repeatable hash' }
    $finalSummary['checks'] += [ordered]@{ id = 'pack-load'; ok = $true; detail = $spec.LoadedLine + '; ' + ($hashEvidenceLines -join '; ') }
    $finalSummary['checks'] += [ordered]@{ id = 'component-trace'; ok = $true; detail = "C# [UI-OVERLAY] lines=$($csharpLines1.Count) sha256=$csharpSha1 deterministic=true; register=1 states=$($csharp1.States.Count) transitions=$($csharp1.Transitions.Count) toggles=$($csharp1.Toggles.Count)" }
    $finalSummary['checks'] += [ordered]@{ id = 'host-trace'; ok = $true; detail = "oreo_ext_ui lines=$($rustLines1.Count) sha256=$rustSha1 deterministic=true; applied=$($rust1.Applied.Count) drawn=$($rust1.Drawn.Count) clicks=$($rust1.Clicks.Count)" }
    $finalSummary['checks'] += [ordered]@{ id = 'simulation-isolation'; ok = $true; detail = "control=control2=$($control.FinalStateHash); mod=mod2$(if ($inputExercised) { '/input runs' })=$($mod.FinalStateHash) (distinct only by native-extension session identity); control/mod/input replays are byte-identical after normalizing initial_hash/state_hash; ticks 1..$Ticks" }
    if ($inputExercised) {
        $finalSummary['checks'] += [ordered]@{ id = 'real-input-route'; ok = $true; detail = "probe hover(scheduled=$HoverFrame)+click(scheduled=$ClickFrame at 96,125) -> hover enter/press/click serial=3 -> C# toggle Toggle->Toggled clicks=1 -> host applied=1 and drawn new picture; 2 fresh runs byte-identical (C# sha256=$inCsharpSha1, Rust sha256=$inRustSha1)" }
    } else {
        $finalSummary['checks'] += [ordered]@{ id = 'real-input-route'; skipped = $true; detail = 'skipped by -NoInputProbe: clicks=0, toggle unexercised in real client' }
    }
    $finalSummary['checks'] += [ordered]@{ id = 'replay-verify'; ok = $true; detail = "control-noext pass (hash $($control.FinalStateHash)); control-with-ext rejected; mod-with-ext and mod2-with-ext pass reproducing GUI mod hash $($mod.FinalStateHash); mod-noext rejected" }

    $finalSummary['ok'] = $true
    $finalSummary['control'] = Get-ResultSummary $control
    $finalSummary['control']['probeLogLines'] = 0
    $finalSummary['control2'] = Get-ResultSummary $control2
    $finalSummary['mod'] = Get-ResultSummary $mod
    $finalSummary['mod']['loadedLine'] = $spec.LoadedLine
    $finalSummary['mod']['componentLogLines'] = $csharpLines1.Count
    $finalSummary['mod']['hostTraceLines'] = $rustLines1.Count
    $finalSummary['mod2'] = Get-ResultSummary $mod2
    $finalSummary['mod2']['componentLogLines'] = $csharpLines2.Count
    $finalSummary['mod2']['hostTraceLines'] = $rustLines2.Count
    if ($inputExercised) {
        $finalSummary['modInput'] = Get-ResultSummary $inputRuns[0].Evidence
        $finalSummary['modInput']['componentLogLines'] = $inputRuns[0].CsharpLines.Count
        $finalSummary['modInput']['hostTraceLines'] = $inputRuns[0].RustLines.Count
        $finalSummary['modInput']['toggleEvents'] = $inputRuns[0].Csharp.Toggles.Count
        $finalSummary['modInput2'] = Get-ResultSummary $inputRuns[1].Evidence
        $finalSummary['modInput2']['componentLogLines'] = $inputRuns[1].CsharpLines.Count
        $finalSummary['modInput2']['hostTraceLines'] = $inputRuns[1].RustLines.Count
        $finalSummary['modInput2']['toggleEvents'] = $inputRuns[1].Csharp.Toggles.Count
    }
    $finalSummary['trace'] = [ordered]@{
        component = [ordered]@{
            lineCount = $csharpLines1.Count; transcriptSha256Run1 = $csharpSha1; transcriptSha256Run2 = $csharpSha2; deterministicAcrossTwoFreshRuns = $true
            registerLine = $csharp1.Registers[0]
            stateLines = @($csharp1.States | ForEach-Object { $_.Raw })
            toggleLines = @($csharp1.Toggles | ForEach-Object { $_.Raw })
            transitionLines = @($csharp1.Transitions | ForEach-Object { $_.Raw })
            activeStateCount = $csharp1.States.Count
            activeStates = @($info1.ActiveStates | ForEach-Object { [ordered]@{ generation = $_.Generation; screenW = $_.ScreenW; screenH = $_.ScreenH; flags = $_.Flags; nodes = $_.Nodes; buttons = $_.Buttons; toggle = $_.Toggle; clicks = $_.Clicks; frame = $_.Frame } })
            toggleEvents = 0
            clicks = 0
        }
        host = [ordered]@{
            lineCount = $rustLines1.Count; transcriptSha256Run1 = $rustSha1; transcriptSha256Run2 = $rustSha2; deterministicAcrossTwoFreshRuns = $true
            appliedCount = $rust1.Applied.Count; drawnCount = $rust1.Drawn.Count; clearedCount = $rust1.Cleared.Count
            appliedLines = @($rust1.Applied | ForEach-Object { $_.Raw })
            drawnLines = @($rust1.Drawn | ForEach-Object { $_.Raw })
            clearedLines = @($rust1.Cleared | ForEach-Object { $_.Raw })
            clickEvents = $rust1.Clicks.Count; clickLines = @($rust1.Clicks | ForEach-Object { $_.Raw }); inputLines = @($rust1.InputLines)
            runsValues = @($rustInfo1.RunsValues); instancesValues = @($rustInfo1.InstancesValues)
            firstApplied = $rustInfo1.InitialApplied.Raw
        }
        inputExercised = $inputExercised
        toggleEventsFromRealInput = $inputToggleCount
        staticModInputProbeLines = $rust1.InputLines.Count
        inputProbe = [ordered]@{
            enabled = (-not $NoInputProbe); hoverFrame = $HoverFrame; clickFrame = $ClickFrame; x = 96; y = 125
            driver = 'client -SPAWN-only synthetic pointer driver via real handle_cursor_moved_in_game / handle_mouse_input'
        }
        evidenceLevel = 'trace-level (host ExtUiHost apply/draw logs + C# component logs); no GPU readback/pixel verification; no CUA/desktop input'
    }
    if ($inputExercised) {
        $input0 = $inputRuns[0]
        $finalSummary['trace']['input'] = [ordered]@{
            runLabel = $input0.Label
            componentLineCount = $input0.CsharpLines.Count; componentTranscriptSha256Run1 = $inCsharpSha1; componentTranscriptSha256Run2 = $inCsharpSha2; componentDeterministicAcrossTwoFreshRuns = $true
            componentLines = @($input0.CsharpLines)
            hostTraceLineCount = $input0.RustLines.Count; hostTranscriptSha256Run1 = $inRustSha1; hostTranscriptSha256Run2 = $inRustSha2; hostDeterministicAcrossTwoFreshRuns = $true
            hostTraceLines = @($input0.RustLines)
            toggleLines = @($input0.Csharp.Toggles | ForEach-Object { $_.Raw })
            probeLines = @($input0.Rust.Probes | ForEach-Object { $_.Raw })
            pointerLines = @($input0.Rust.InputLines)
            clickLines = @($input0.Rust.Clicks | ForEach-Object { $_.Raw })
            appliedLines = @($input0.Rust.Applied | ForEach-Object { $_.Raw })
            drawnLines = @($input0.Rust.Drawn | ForEach-Object { $_.Raw })
            clearedLines = @($input0.Rust.Cleared | ForEach-Object { $_.Raw })
            appliedCount = $input0.Rust.Applied.Count; drawnCount = $input0.Rust.Drawn.Count; clickEventCount = $input0.Rust.Clicks.Count; toggleEventCount = $input0.Csharp.Toggles.Count
            paintPairsAfterToggle = @($input0.Rust.Applied | ForEach-Object { "$($_.Runs)/$($_.Instances)" } | Sort-Object -Unique)
        }
    }
    $finalSummary['isolation'] = [ordered]@{
        controlFinalStateHash = $control.FinalStateHash; control2FinalStateHash = $control2.FinalStateHash
        modFinalStateHash = $mod.FinalStateHash; mod2FinalStateHash = $mod2.FinalStateHash
        modInputFinalStateHash = $(if ($inputExercised) { $inputRuns[0].Evidence.FinalStateHash } else { '' })
        modInput2FinalStateHash = $(if ($inputExercised) { $inputRuns[1].Evidence.FinalStateHash } else { '' })
        controlEqualsControl2 = ($control.FinalStateHash -eq $control2.FinalStateHash)
        modEqualsMod2 = ($mod.FinalStateHash -eq $mod2.FinalStateHash)
        inputRunsEqualMod = $(if ($inputExercised) { ($inputRuns[0].Evidence.FinalStateHash -eq $mod.FinalStateHash) -and ($inputRuns[1].Evidence.FinalStateHash -eq $mod.FinalStateHash) } else { $null })
        replaysIdenticalAfterNormalizingHashes = $true
        normalizedControlReplaySha256 = Get-TextSha256 $controlNormalized
        normalizedModReplaySha256 = Get-TextSha256 $modNormalized
        hashDifferenceCause = 'loading a native extension pack changes the session startup initial_hash (replay identity); recording content is otherwise identical'
    }
    $finalSummary['replayVerify'] = $verifyResults
    $finalSummary['workDir'] = $WorkDir
    $finalSummary['finished'] = (Get-Date).ToString('o')
    Write-Output "RESULT: PASS real client UI overlay E2E (runtime=$Runtime, ticks=$Ticks, evidence=trace-level, realInputToggles=$inputToggleCount, inputExercised=$inputExercised, pixelReadback=false)"
} catch {
    $exitCode = 1
    $finalSummary['ok'] = $false
    $finalSummary['error'] = $_.Exception.Message
    $finalSummary['finished'] = (Get-Date).ToString('o')
    Write-Output "RESULT: FAIL $($_.Exception.Message)"
} finally {
    foreach ($name in $envNames) {
        $prior = $savedEnv[$name]
        if ($null -eq $prior) { [Environment]::SetEnvironmentVariable($name, $null, 'Process') }
        else { [Environment]::SetEnvironmentVariable($name, $prior, 'Process') }
    }
    if (Test-Path -LiteralPath $WorkDir) {
        try { Write-TextFile (Join-Path $WorkDir 'summary.json') ($finalSummary | ConvertTo-Json -Depth 14) } catch { }
    }
}
exit $exitCode

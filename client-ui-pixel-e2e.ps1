#requires -Version 5.1
<#
.SYNOPSIS
  Round 62 real-client UI overlay PIXEL E2E: runs the real hidden, muted
  `vera20k.exe -SPAWN -NOAUDIO` skirmish with an incrementally built
  test-only swapchain capture hook (`VERA20K_UI_CAPTURE_DIR` /
  `VERA20K_UI_CAPTURE_FRAMES`), saves the PPM frames written from the actual
  presented GPU texture, and compares them as raw pixels without using the
  `oreo_ext_ui` / `[UI-OVERLAY]` traces as pixel evidence.

.DESCRIPTION
  Evidence levels (kept explicit):
    * Pixel-level (new in R62, independent): the client copies the finished
      swapchain texture (after every draw pass, including any colour-vision
      correction, and before present) into a mapped GPU buffer and writes a
      binary PPM. The analysis below reads only those image bytes to report
      control-vs-mod differences, panel/button/text colours and toggle deltas.
    * Auxiliary trace only: the script separately asserts the expected
      `oreo_ext_ui` host lines and C# `[UI-OVERLAY]` lines to prove the overlay
      was applied/drawn/painted at the captured state and that the toggle
      came from the real probe click. Those lines are NOT used to decide any
      pixel claim.
    * No CUA or desktop input. Every launch is `-SPAWN -NOAUDIO` with
      `VERA20K_SPAWN_HIDDEN_WINDOW=1`, `VERA20K_SPAWN_LEAVE_AT_FRAME=<Ticks>`,
      `VERA20K_UI_OVERLAY_TRACE=1`; all inherited `OREO_*`, `VERA20K_*` UI
      overrides and `RUST_LOG` are cleared first. Audio markers and failure
      markers fail closed. Only the processes this script starts are ever
      stopped, and only after the timeout. No pack/exe rebuild is done here:
      build `vera20k.exe` with `cargo build --bin vera20k --offline` (see the
      Round 62 report for the exact build log) and publish the pinned pack.
    * The synthetic pointer driver is the existing `-SPAWN`-only driver from
      `Oreo/src/app/ext_ui/mod.rs`: hover at `-HoverFrame` (default 30) and
      left press+release at `-ClickFrame` (default 60) at frame pixels
      (96,125), the centre of the sample's 120x30 toggle at (36,110). It
      injects through the real app input functions, not through CUA.
    * The sample geometry is `extensions/samples/UiOverlayDemo/
      UiOverlayComponent.cs`: panel (24,72) 248x108, title (36,82) 224x18,
      button (36,110) 120x30, all in frame pixels of the 2560x1440 render.
      The analysis verifies this declared geometry against the pixels rather
      than trusting it: diff bounding boxes, dominant-colour bounding boxes
      and ink/glyph bounding boxes are reported and checked.

  Default run matrix (all in private work directories below -WorkDir):
    control, control2       stock, no Mods directory; captures at -StaticFrames
    mod-static, mod-static2 auto-discovered pinned Pack.UiOverlay; same frames
    mod-input, mod-input2   same pack + synthetic probe env; captures at
                            -InputFrames (default before hover, during hover,
                            after click/toggle)
  Outputs below -OutDir: captures\<run>\*.ppm (raw swaps from the readback),
  logs\<run>.log, analysis\manifest.json + analyze_pixels.py +
  pixel_analysis.json + pixel_analysis.txt, previews\*.png (full frames and
  4x nearest-neighbour panel crops for human viewing).

.EXAMPLE
  powershell.exe -NoProfile -ExecutionPolicy Bypass -File I:\vera\client-ui-pixel-e2e.ps1
  powershell.exe -NoProfile -ExecutionPolicy Bypass -File I:\vera\client-ui-pixel-e2e.ps1 -WorkDir I:\vera\artifacts\ui-pixel-r62\work -StaticFrames 20,21,22 -InputFrames 20,21,45,46,79,80
#>
[CmdletBinding()]
param(
    [string]$WorkDir = '',
    [string]$OutDir = '',
    [string]$ExePath = '',
    [string]$Ra2Dir = 'I:\Oreo-CnCNet-V2-Fix2-Full-Win64\Oreo\Game\Data',
    [string]$PackDll = '',
    [string]$ExpectedPackSha256 = '2fd2611d3ce843707187e8fe4b03af47542a0a0d742cf97a96ecd0aff6151aed',
    [string]$ExpectedExeSha256 = '55faf7eaae3522ef99820451e71f84a264dfb0f4233022974c3d82c78b4d0afd',
    [int]$Ticks = 180,
    [int[]]$StaticFrames = @(20, 21, 22, 79, 80),
    [int[]]$InputFrames = @(20, 21, 45, 46, 79, 80),
    [int]$HoverFrame = 30,
    [int]$ClickFrame = 60,
    [int]$ProbeX = 96,
    [int]$ProbeY = 125,
    [int]$TimeoutSeconds = 180,
    [string]$Python = 'python',
    [switch]$SkipInputRuns
)

$ErrorActionPreference = 'Stop'
$RepoRoot = $PSScriptRoot
if ([string]::IsNullOrEmpty($RepoRoot)) { $RepoRoot = Split-Path -Parent $MyInvocation.MyCommand.Path }
if ([string]::IsNullOrEmpty($ExePath)) { $ExePath = Join-Path $RepoRoot 'Oreo\target\debug\vera20k.exe' }
if ([string]::IsNullOrEmpty($PackDll)) { $PackDll = Join-Path $RepoRoot 'extensions\samples\Pack.UiOverlay\bin\Release\net10.0\win-x64\publish\OreoPack.UiOverlay.dll' }
if ([string]::IsNullOrEmpty($OutDir)) { $OutDir = Join-Path $RepoRoot 'artifacts\ui-pixel-r62' }
if ([string]::IsNullOrEmpty($WorkDir)) { $WorkDir = Join-Path $OutDir 'work' }
if (-not [IO.Path]::IsPathRooted($OutDir)) { $OutDir = Join-Path (Get-Location).Path $OutDir }
if (-not [IO.Path]::IsPathRooted($WorkDir)) { $WorkDir = Join-Path (Get-Location).Path $WorkDir }
$OutDir = [IO.Path]::GetFullPath($OutDir)
$WorkDir = [IO.Path]::GetFullPath($WorkDir)
if ($Ticks -lt 1) { throw '-Ticks must be positive' }
if ($TimeoutSeconds -lt 10) { throw '-TimeoutSeconds must be at least 10' }
if ($HoverFrame -lt 1 -or $ClickFrame -lt 1) { throw '-HoverFrame and -ClickFrame must be positive' }
if ($HoverFrame -ge $ClickFrame) { throw "-HoverFrame $HoverFrame must be below -ClickFrame $ClickFrame (hover first, then click)" }
if ($ClickFrame -ge $Ticks) { throw "-ClickFrame $ClickFrame must be below -Ticks $Ticks so the toggle is clicked and repainted before leave" }
if ($StaticFrames.Count -lt 1) { throw '-StaticFrames needs at least one frame' }
if (-not $SkipInputRuns -and $InputFrames.Count -lt 1) { throw '-InputFrames needs at least one frame' }
foreach ($f in @($StaticFrames + $InputFrames)) { if ($f -lt 1 -or $f -ge $Ticks) { throw "capture frame $f must be in [1, $Ticks)" } }
$staticList = @($StaticFrames | Sort-Object -Unique)
$inputList = @($InputFrames | Sort-Object -Unique)
$ExpectedPackSha256 = $ExpectedPackSha256.ToLowerInvariant()

$utf8 = New-Object System.Text.UTF8Encoding($false)
# Everything that could change the client's rendering, input or logging from
# the caller's environment is saved and cleared before every real launch.
$envNames = @(
    'VERA20K_SPAWN_HIDDEN_WINDOW', 'VERA20K_SPAWN_LEAVE_AT_FRAME', 'VERA20K_UI_OVERLAY_TRACE', 'RUST_LOG',
    'VERA20K_UI_PROBE_HOVER_AT_FRAME', 'VERA20K_UI_PROBE_CLICK_AT_FRAME',
    'VERA20K_UI_PROBE_HOVER_X', 'VERA20K_UI_PROBE_HOVER_Y', 'VERA20K_UI_PROBE_CLICK_X', 'VERA20K_UI_PROBE_CLICK_Y',
    'VERA20K_UI_CAPTURE_DIR', 'VERA20K_UI_CAPTURE_FRAMES', 'VERA20K_UI_DRAW_AUDIT',
    'VERA20K_SPAWN_LEAVE_AFTER_SECONDS', 'VERA20K_SPAWN_RESIGN_AFTER_SECONDS',
    'VERA20K_SPAWN_SLOW_DRAW_MS', 'VERA20K_SPAWN_SLOW_TICK_MS', 'VERA20K_SPAWN_SLOW_PLAN', 'VERA20K_SPAWN_FRAME_COST',
    'VERA20K_REDRAW_GATE_AUDIT', 'VERA20K_TEXT_AUDIT',
    'OREO_NATIVE_EXTENSIONS', 'OREO_NATIVE_EXTENSIONS_MANIFEST', 'OREO_NATIVE_EXTENSIONS_MODS_DIR', 'OREO_EXT_BACKEND',
    'OREO_CORECLR_PACK', 'OREO_CORECLR_RUNTIMECONFIG', 'OREO_HOSTFXR', 'OREO_UI_PACK', 'OREO_MODS_DIR', 'OREO_RA2_DIR'
)
$savedEnv = @{}
foreach ($name in $envNames) { $savedEnv[$name] = [Environment]::GetEnvironmentVariable($name, 'Process') }

$audioMarkers = @('AudioIndex: loaded', 'SFX output buffer:', 'Music track not found:')
$capturesRoot = Join-Path $OutDir 'captures'
$logsRoot = Join-Path $OutDir 'logs'
$analysisDir = Join-Path $OutDir 'analysis'
$previewsRoot = Join-Path $OutDir 'previews'
$mapGenDir = Join-Path $WorkDir 'mapgen'
$cliDir = Join-Path $WorkDir 'cli'
$runDir = Join-Path $WorkDir 'runs'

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

function Set-BaseClientEnv {
    Clear-AllNamedEnv
    [Environment]::SetEnvironmentVariable('VERA20K_SPAWN_HIDDEN_WINDOW', '1', 'Process')
    [Environment]::SetEnvironmentVariable('VERA20K_SPAWN_LEAVE_AT_FRAME', [string]$Ticks, 'Process')
    [Environment]::SetEnvironmentVariable('VERA20K_UI_OVERLAY_TRACE', '1', 'Process')
}

function Wait-ForClientSlot {
    # Other agents share the real client's single-instance lock. Never stop
    # their process; simply wait for it to finish before launching ours.
    $deadline = (Get-Date).AddSeconds(120)
    while ($true) {
        $others = @(Get-Process -Name 'vera20k' -ErrorAction SilentlyContinue)
        if ($others.Count -eq 0) { return }
        if ((Get-Date) -gt $deadline) {
            throw "another vera20k process is still running (PIDs $($others.Id -join ',')); refusing to collide on the single-instance launch"
        }
        Start-Sleep -Milliseconds 500
    }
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
    $outTask = $proc.StandardOutput.ReadToEndAsync()
    $errTask = $proc.StandardError.ReadToEndAsync()
    if (-not $proc.WaitForExit(180000)) {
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
    Wait-ForClientSlot
    $sw = [Diagnostics.Stopwatch]::StartNew()
    $psi = New-Object System.Diagnostics.ProcessStartInfo
    $psi.FileName = $ExePath
    # Always muted: every real launch in this script is -SPAWN -NOAUDIO.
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

function Read-CaptureRecords([string]$Log, [string]$RunDir, [string]$Label) {
    $records = @()
    $expectedDir = [IO.Path]::GetFullPath($RunDir)
    foreach ($line in ($Log -split "\r?\n")) {
        $m = [regex]::Match($line, 'ui frame capture written target=(?<target>\d+) frame=(?<frame>\d+) width=(?<width>\d+) height=(?<height>\d+) bytes=(?<bytes>\d+) path=(?<path>.+)$')
        if (-not $m.Success) { continue }
        $path = $m.Groups['path'].Value.Trim()
        $full = [IO.Path]::GetFullPath($path)
        if (-not $full.StartsWith($expectedDir + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase)) {
            throw "[$Label] capture path escaped the expected directory ${expectedDir}: $full"
        }
        if (-not (Test-Path -LiteralPath $full)) { throw "[$Label] capture log names a missing file: $full" }
        $info = Get-Item -LiteralPath $full
        $loggedBytes = [long]$m.Groups['bytes'].Value
        if ($info.Length -ne $loggedBytes) { throw "[$Label] capture $full has $($info.Length) bytes on disk but the log says $loggedBytes" }
        $records += [pscustomobject]@{
            Target = [int]$m.Groups['target'].Value; Frame = [int]$m.Groups['frame'].Value
            Width = [int]$m.Groups['width'].Value; Height = [int]$m.Groups['height'].Value
            Bytes = $loggedBytes; Path = $full; Sha256 = (Get-FileSha256 $full)
        }
    }
    return @($records)
}

function Read-GameEvidence([string]$Dir, [string]$Label, $Run) {
    # Host-only progress line: this function returns the evidence object, so
    # it must not write to the success stream.
    Write-Host "[$Label] pid=$($Run.Pid) exited=$($Run.Exited) exit_code=$($Run.ExitCode) elapsed=$($Run.Seconds)s cmd=[$($Run.ObservedCommandLine)] source=$($Run.CommandLineSource)"
    if (-not $Run.Exited) { throw "[$Label] real client did not exit within $TimeoutSeconds s and was stopped" }
    if ($Run.ExitCode -ne 0) { throw "[$Label] real client exit code $($Run.ExitCode) (expected 0)" }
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
    foreach ($audioMarker in $audioMarkers) {
        if ($combined.Contains($audioMarker)) {
            throw "[$Label] audio output was initialized during muted headless run: $audioMarker"
        }
    }
    $forbidden = @(
        @{ Pattern = '(?im)panicked at|thread ''[^'']+'' panicked'; What = 'Rust panic' },
        @{ Pattern = '(?im)ERROR\s+oreo_ext(?:_ui)?\b'; What = 'oreo_ext error log' },
        @{ Pattern = '(?im)ERROR\s+oreo_ui_capture\b|ui frame capture failed'; What = 'UI frame capture error' },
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
    if ([string]$result.result -ne 'quit' -or [int]$result.frames -ne $Ticks) {
        throw "[$Label] run did not complete the bounded match: result=$($result.result) frames=$($result.frames) (expected quit/$Ticks)"
    }
    $replayDir = Join-Path $Dir 'replays'
    $replay = Get-ChildItem -LiteralPath $replayDir -Filter 'replay_tick*.json' | Sort-Object LastWriteTime -Descending | Select-Object -First 1
    if ($null -eq $replay) { throw "[$Label] no diagnostic replay was written to $replayDir" }
    $raw = [IO.File]::ReadAllText($replay.FullName)
    $ending = [regex]::Match($raw, '"ending"\s*:\s*\{\s*"state_hash"\s*:\s*(\d+)')
    if (-not $ending.Success) { throw "[$Label] replay has no numeric ending.state_hash" }
    $tickMatches = [regex]::Matches($raw, '"tick"\s*:\s*(\d+)')
    if ($tickMatches.Count -lt 1) { throw "[$Label] replay has no ticks" }
    $lastTick = [int]$tickMatches[$tickMatches.Count - 1].Groups[1].Value
    if ($lastTick -ne $Ticks) { throw "[$Label] replay last tick $lastTick differs from $Ticks" }
    $normalized = [regex]::Replace($raw, '"state_hash"\s*:\s*\d+', '"state_hash":<hash>')
    $normalized = [regex]::Replace($normalized, '"initial_hash"\s*:\s*\d+', '"initial_hash":<hash>')
    $captures = @(Read-CaptureRecords $log (Join-Path $capturesRoot $Label) $Label)
    $expectedTargets = if ($Label -like '*input*') { $inputList } else { $staticList }
    foreach ($target in $expectedTargets) {
        $hits = @($captures | Where-Object { $_.Target -eq $target })
        if ($hits.Count -ne 1) { throw "[$Label] expected exactly one capture for target frame $target, found $($hits.Count) (did a rendered pass skip this frame or is the test-only hook missing from the exe?)" }
        $cap = $hits[0]
        if ($cap.Frame -lt $target) { throw "[$Label] capture for target $target recorded earlier frame $($cap.Frame)" }
        if ($cap.Width -ne 2560 -or $cap.Height -ne 1440) { throw "[$Label] capture $($cap.Path) is $($cap.Width)x$($cap.Height), expected the real swapchain 2560x1440" }
    }
    return [pscustomobject]@{
        Label = $Label; Log = $log; LogPath = $logPath; LogBytes = ([IO.FileInfo]$logPath).Length; Result = $result; ExitCode = $Run.ExitCode
        Seconds = $Run.Seconds; ReplayName = $replay.Name; ReplaySha256 = (Get-FileSha256 $replay.FullName); FinalStateHash = [string]$ending.Groups[1].Value
        LastTick = $lastTick; NormalizedReplay = $normalized; ObservedCommandLine = $Run.ObservedCommandLine; CommandLineSource = $Run.CommandLineSource
        Stderr = $Run.Stderr; Stdout = $Run.Stdout; Captures = $captures
    }
}

function Get-NormalizedTrace([string]$Log) {
    $rust = New-Object System.Collections.Generic.List[string]
    $csharp = New-Object System.Collections.Generic.List[string]
    foreach ($line in ($Log -split "\r?\n")) {
        $mc = [regex]::Match($line, '\]\s+(?<t>\[UI-OVERLAY\].*)$')
        if ($mc.Success) { $csharp.Add($mc.Groups['t'].Value.TrimEnd()); continue }
        $mr = [regex]::Match($line, '\]\s+(?<t>ui (?:overlay|pointer|click|focus|probe|key)\b.*)$')
        if ($mr.Success) { $rust.Add($mr.Groups['t'].Value.TrimEnd()); continue }
        if ($line -match 'oreo_ext_ui\].*\bui\b') { throw "unrecognized oreo_ext_ui trace line: $line" }
    }
    $rustText = $rust -join "`n"
    $csharpText = $csharp -join "`n"
    return [pscustomobject]@{
        Rust = @($rust); Csharp = @($csharp); RustText = $rustText; CsharpText = $csharpText
        RustSha = (Get-TextSha256 $rustText); CsharpSha = (Get-TextSha256 $csharpText)
        RustCount = $rust.Count; CsharpCount = $csharp.Count
    }
}

function ConvertFrom-RustTrace([string[]]$Lines) {
    $applied = @(); $drawn = @(); $cleared = @(); $probes = @(); $pointerHover = @(); $presses = @(); $releases = @()
    $focus = @(); $clicks = @(); $keys = @(); $other = @()
    foreach ($ln in $Lines) {
        $m = [regex]::Match($ln, '^ui overlay applied gen=(?<gen>\d+) applied=(?<applied>\d+) nodes=(?<nodes>\d+) runs=(?<runs>\d+) instances=(?<instances>\d+) frame=(?<w>\d+)x(?<h>\d+)$')
        if ($m.Success) { $applied += [pscustomobject]@{ Gen = [int]$m.Groups['gen'].Value; Applied = [int]$m.Groups['applied'].Value; Nodes = [int]$m.Groups['nodes'].Value; Runs = [int]$m.Groups['runs'].Value; Instances = [int]$m.Groups['instances'].Value; Width = [int]$m.Groups['w'].Value; Height = [int]$m.Groups['h'].Value; Raw = $ln }; continue }
        $m = [regex]::Match($ln, '^ui overlay drawn runs=(?<runs>\d+) instances=(?<instances>\d+)$')
        if ($m.Success) { $drawn += [pscustomobject]@{ Runs = [int]$m.Groups['runs'].Value; Instances = [int]$m.Groups['instances'].Value; Raw = $ln }; continue }
        $m = [regex]::Match($ln, '^ui overlay cleared gen=(?<gen>\d+) reason=(?<reason>[A-Za-z0-9_-]+) nodes=(?<nodes>\d+)$')
        if ($m.Success) { $cleared += [pscustomobject]@{ Gen = [int]$m.Groups['gen'].Value; Reason = $m.Groups['reason'].Value; Nodes = [int]$m.Groups['nodes'].Value; Raw = $ln }; continue }
        $m = [regex]::Match($ln, '^ui probe (?<kind>hover|click) scheduled=(?<scheduled>\d+) x=(?<x>-?\d+) y=(?<y>-?\d+)$')
        if ($m.Success) { $probes += [pscustomobject]@{ Kind = $m.Groups['kind'].Value; Scheduled = [int]$m.Groups['scheduled'].Value; X = [int]$m.Groups['x'].Value; Y = [int]$m.Groups['y'].Value; Raw = $ln }; continue }
        $m = [regex]::Match($ln, '^ui pointer hover serial=(?<serial>\d+) enter=(?<enter>\d+) x=(?<x>-?\d+) y=(?<y>-?\d+)$')
        if ($m.Success) { $pointerHover += [pscustomobject]@{ Serial = [int]$m.Groups['serial'].Value; Enter = [int]$m.Groups['enter'].Value; X = [int]$m.Groups['x'].Value; Y = [int]$m.Groups['y'].Value; Raw = $ln }; continue }
        $m = [regex]::Match($ln, '^ui pointer press serial=(?<serial>\d+) x=(?<x>-?\d+) y=(?<y>-?\d+)$')
        if ($m.Success) { $presses += [pscustomobject]@{ Serial = [int]$m.Groups['serial'].Value; X = [int]$m.Groups['x'].Value; Y = [int]$m.Groups['y'].Value; Raw = $ln }; continue }
        $m = [regex]::Match($ln, '^ui pointer release serial=(?<serial>\d+) click=(?<click>[01]) x=(?<x>-?\d+) y=(?<y>-?\d+)$')
        if ($m.Success) { $releases += [pscustomobject]@{ Serial = [int]$m.Groups['serial'].Value; Click = [int]$m.Groups['click'].Value; X = [int]$m.Groups['x'].Value; Y = [int]$m.Groups['y'].Value; Raw = $ln }; continue }
        $m = [regex]::Match($ln, '^ui focus serial=(?<serial>\d+)$')
        if ($m.Success) { $focus += [pscustomobject]@{ Serial = [int]$m.Groups['serial'].Value; Raw = $ln }; continue }
        $m = [regex]::Match($ln, '^ui click serial=(?<serial>\d+) x=(?<x>-?\d+) y=(?<y>-?\d+)$')
        if ($m.Success) { $clicks += [pscustomobject]@{ Serial = [int]$m.Groups['serial'].Value; X = [int]$m.Groups['x'].Value; Y = [int]$m.Groups['y'].Value; Raw = $ln }; continue }
        $m = [regex]::Match($ln, '^ui key key=(?<key>[A-Za-z]+) consumed=(?<consumed>\d+) focus=(?<focus>[A-Za-z0-9]+)$')
        if ($m.Success) { $keys += [pscustomobject]@{ Key = $m.Groups['key'].Value; Raw = $ln }; continue }
        $other += $ln
    }
    return [pscustomobject]@{
        Applied = @($applied); Drawn = @($drawn); Cleared = @($cleared); Probes = @($probes); PointerHover = @($pointerHover)
        Presses = @($presses); Releases = @($releases); Focus = @($focus); Clicks = @($clicks); Keys = @($keys); Other = @($other)
    }
}

function ConvertFrom-CsharpTrace([string[]]$Lines) {
    $registers = @(); $pumps = @(); $states = @(); $toggles = @(); $other = @()
    foreach ($ln in $Lines) {
        $m = [regex]::Match($ln, '^\[UI-OVERLAY\] register component=(?<component>\S+) version=(?<version>\S+) schema=(?<schema>\d+) hook=(?<hook>\S+) savefields=(?<savefields>\d+) pure=(?<pure>\d+) trace=(?<trace>\d+)$')
        if ($m.Success) { $registers += [pscustomobject]@{ Component = $m.Groups['component'].Value; Trace = [int]$m.Groups['trace'].Value; Raw = $ln }; continue }
        $m = [regex]::Match($ln, '^\[UI-OVERLAY\] pump=(?<pump>ready|idle) status=(?<status>\d+) generation=(?<gen>\d+)$')
        if ($m.Success) { $pumps += [pscustomobject]@{ Pump = $m.Groups['pump'].Value; Status = [int]$m.Groups['status'].Value; Gen = [int]$m.Groups['gen'].Value; Raw = $ln }; continue }
        $m = [regex]::Match($ln, '^\[UI-OVERLAY\] state pump=(?<pump>ready|idle) status=(?<status>\d+) generation=(?<gen>\d+) screenGen=(?<sgen>\d+) screen=(?<sw>\d+)x(?<sh>\d+) flags=(?<flags>\d+) active=(?<active>[01]) screenKnown=(?<known>[01]) nodes=(?<nodes>\d+) buttons=(?<buttons>\d+) toggle=(?<toggle>\w+) clicks=(?<clicks>\d+) frame=(?<frame>\d+)$')
        if ($m.Success) { $states += [pscustomobject]@{ Gen = [int]$m.Groups['gen'].Value; Width = [int]$m.Groups['sw'].Value; Height = [int]$m.Groups['sh'].Value; Active = [int]$m.Groups['active'].Value; Nodes = [int]$m.Groups['nodes'].Value; Buttons = [int]$m.Groups['buttons'].Value; Toggle = $m.Groups['toggle'].Value; Clicks = [int]$m.Groups['clicks'].Value; Frame = [int]$m.Groups['frame'].Value; Raw = $ln }; continue }
        $m = [regex]::Match($ln, '^\[UI-OVERLAY\] toggle node=(?<node>\S+) from=(?<from>\w+) to=(?<to>\w+) clicks=(?<clicks>\d+) generation=(?<gen>\d+) frame=(?<frame>\d+)$')
        if ($m.Success) { $toggles += [pscustomobject]@{ Node = $m.Groups['node'].Value; From = $m.Groups['from'].Value; To = $m.Groups['to'].Value; Clicks = [int]$m.Groups['clicks'].Value; Gen = [int]$m.Groups['gen'].Value; Frame = [int]$m.Groups['frame'].Value; Raw = $ln }; continue }
        $other += $ln
    }
    return [pscustomobject]@{ Registers = @($registers); Pumps = @($pumps); States = @($states); Toggles = @($toggles); Other = @($other) }
}

function Assert-AuxTrace($Evidence, [string]$Kind) {
    $label = $Evidence.Label
    $nt = $Evidence.Trace
    $rust = ConvertFrom-RustTrace $nt.Rust
    $cs = ConvertFrom-CsharpTrace $nt.Csharp
    if ($rust.Other.Count -gt 0) { throw "[$label] unrecognized oreo_ext_ui trace lines: $($rust.Other -join ' | ')" }
    if ($cs.Other.Count -gt 0) { throw "[$label] unrecognized [UI-OVERLAY] trace lines: $($cs.Other -join ' | ')" }
    if ($Kind -eq 'control') {
        if ($nt.RustCount -ne 0 -or $nt.CsharpCount -ne 0) { throw "[$label] stock control unexpectedly emitted overlay trace lines" }
        return
    }
    if ($cs.Registers.Count -ne 1 -or $cs.Registers[0].Component -ne 'demo.ui.overlay' -or $cs.Registers[0].Trace -ne 1) { throw "[$label] C# register trace missing or unexpected" }
    if ($cs.Pumps.Count -lt 1 -or $cs.Pumps[0].Pump -ne 'ready') { throw "[$label] C# never reported pump=ready" }
    if ($cs.States.Count -lt 1) { throw "[$label] C# emitted no state line" }
    $s0 = $cs.States[0]
    if ($s0.Active -ne 1 -or $s0.Width -ne 2560 -or $s0.Height -ne 1440 -or $s0.Nodes -ne 3 -or $s0.Buttons -ne 1 -or $s0.Toggle -ne 'Toggle' -or $s0.Clicks -ne 0 -or $s0.Frame -ne 1) {
        throw "[$label] C# initial state unexpected: $($s0.Raw)"
    }
    if ($rust.Applied.Count -lt 1) { throw "[$label] no host 'ui overlay applied' line" }
    if ($rust.Drawn.Count -lt 1) { throw "[$label] no host 'ui overlay drawn' line" }
    foreach ($a in $rust.Applied) {
        if ($a.Applied -lt 1 -or $a.Nodes -ne 3 -or $a.Width -ne 2560 -or $a.Height -ne 1440) { throw "[$label] unexpected applied line: $($a.Raw)" }
    }
    $first = $rust.Applied[0]
    if ($first.Runs -ne 4 -or $first.Instances -ne 21) { throw "[$label] first applied line expected runs=4 instances=21, got $($first.Raw)" }
    $drawnSet = @($rust.Drawn | ForEach-Object { "$($_.Runs)/$($_.Instances)" } | Sort-Object -Unique)
    if ($drawnSet -notcontains '4/21') { throw "[$label] host never drew the initial 4-run/21-instance picture: $($rust.Drawn.Raw -join ' | ')" }
    if ($rust.Cleared.Count -lt 1 -or $rust.Cleared[$rust.Cleared.Count - 1].Reason -ne 'inactive') { throw "[$label] overlay was not cleared with reason=inactive at leave" }
    if ($Kind -eq 'static') {
        if ($cs.Toggles.Count -ne 0) { throw "[$label] static mod run unexpectedly logged a toggle" }
        $appliedPairs = @($rust.Applied | ForEach-Object { "$($_.Runs)/$($_.Instances)" } | Sort-Object -Unique)
        if ($appliedPairs.Count -ne 1) { throw "[$label] static run applied more than one picture: $($appliedPairs -join ', ')" }
        if ($rust.Probes.Count -ne 0 -or $rust.PointerHover.Count -ne 0 -or $rust.Presses.Count -ne 0 -or $rust.Releases.Count -ne 0 -or $rust.Focus.Count -ne 0 -or $rust.Clicks.Count -ne 0 -or $rust.Keys.Count -ne 0) {
            throw "[$label] static run (no probe env) unexpectedly emitted input/probe trace lines"
        }
        return
    }
    # Real probe input run.
    $hover = @($rust.Probes | Where-Object { $_.Kind -eq 'hover' -and $_.Scheduled -eq $HoverFrame -and $_.X -eq $ProbeX -and $_.Y -eq $ProbeY })
    $click = @($rust.Probes | Where-Object { $_.Kind -eq 'click' -and $_.Scheduled -eq $ClickFrame -and $_.X -eq $ProbeX -and $_.Y -eq $ProbeY })
    if ($hover.Count -ne 1) { throw "[$label] expected exactly one hover probe line at frame $HoverFrame ($ProbeX,$ProbeY), found $($hover.Count)" }
    if ($click.Count -ne 1) { throw "[$label] expected exactly one click probe line at frame $ClickFrame ($ProbeX,$ProbeY), found $($click.Count)" }
    if (@($rust.PointerHover | Where-Object { $_.Serial -eq 3 -and $_.Enter -eq 1 -and $_.X -eq $ProbeX -and $_.Y -eq $ProbeY }).Count -lt 1) { throw "[$label] no real hover-enter serial=3 at the toggle" }
    if (@($rust.Presses | Where-Object { $_.Serial -eq 3 -and $_.X -eq $ProbeX -and $_.Y -eq $ProbeY }).Count -lt 1) { throw "[$label] no real left press serial=3 at the toggle" }
    if (@($rust.Focus | Where-Object { $_.Serial -eq 3 }).Count -lt 1) { throw "[$label] press did not focus serial=3" }
    if (@($rust.Clicks | Where-Object { $_.Serial -eq 3 -and $_.X -eq $ProbeX -and $_.Y -eq $ProbeY }).Count -lt 1) { throw "[$label] no real click serial=3 at the toggle" }
    if ($cs.Toggles.Count -ne 1) { throw "[$label] expected exactly one C# toggle, got $($cs.Toggles.Count)" }
    $tg = $cs.Toggles[0]
    if ($tg.Node -ne 'overlay.toggle' -or $tg.From -ne 'Toggle' -or $tg.To -ne 'Toggled' -or $tg.Clicks -ne 1) { throw "[$label] unexpected C# toggle line: $($tg.Raw)" }
    if ($tg.Frame -lt $ClickFrame -or $tg.Frame -gt $Ticks) { throw "[$label] C# toggle frame $($tg.Frame) outside [$ClickFrame,$Ticks]" }
    $appliedPairs = @($rust.Applied | ForEach-Object { "$($_.Runs)/$($_.Instances)" } | Sort-Object -Unique)
    if ($appliedPairs -notcontains '4/21' -or $appliedPairs -notcontains '4/22') { throw "[$label] applied pictures never changed 21 -> 22 after the label diff: $($appliedPairs -join ', ')" }
    if ($drawnSet -notcontains '4/22') { throw "[$label] toggled 4-run/22-instance picture was never drawn: $($drawnSet -join ', ')" }
}

function Initialize-PlayerDir([string]$Dir) {
    New-Item -ItemType Directory -Force -Path $Dir | Out-Null
    Write-TextFile (Join-Path $Dir 'config.toml') $configText
    Write-TextFile (Join-Path $Dir 'VERA.INI') "[Intro]`r`nPlay=no`r`n[VERA]`r`nGameResolution=2560x1440`r`n"
    Write-TextFile (Join-Path $Dir 'spawn.ini') $spawnIni
    Copy-Item -LiteralPath $mapSource -Destination (Join-Path $Dir 'spawnmap.map') -Force
}

function Install-UiPack([string]$PlayerDir, [string]$DllPath) {
    $extDir = Join-Path $PlayerDir 'Mods\UiOverlay\extensions'
    New-Item -ItemType Directory -Force -Path $extDir | Out-Null
    $installedDll = Join-Path $extDir 'OreoPack.UiOverlay.dll'
    Copy-Item -LiteralPath $DllPath -Destination $installedDll -Force
    $packSha = Get-FileSha256 $installedDll
    if ($packSha -ne $ExpectedPackSha256) { throw "installed OreoPack.UiOverlay.dll sha256 $packSha != expected pinned $ExpectedPackSha256" }
    $componentRows = @([ordered]@{ id = 'demo.ui.overlay'; version = '1.0.0'; schema = 1 })
    $manifest = [ordered]@{
        schema = 1
        id = 'com.example.oreo-samples-ui-overlay'
        name = 'Oreo C# extension sample (Round 62 UI overlay pixel E2E)'
        version = '0.1.0'
        components = $componentRows
        runtimes = @([ordered]@{ kind = 'nativeaot-pack'; path = 'OreoPack.UiOverlay.dll'; components = $componentRows; sha256 = $packSha })
        trust = 'trusted'
        permissions = @()
    }
    $manifestPath = Join-Path $extDir 'manifest.json'
    Write-TextFile $manifestPath ($manifest | ConvertTo-Json -Depth 8)
    return [pscustomobject]@{ Dll = $installedDll; DllSha = $packSha; DllBytes = (Get-Item -LiteralPath $installedDll).Length; ManifestPath = $manifestPath; ManifestSha = (Get-FileSha256 $manifestPath) }
}

$startedAt = (Get-Date).ToString('o')
$finalSummary = [ordered]@{
    round = 62; kind = 'real-client UI overlay pixel E2E'; started = $startedAt
    evidence = [ordered]@{
        pixelLevel = 'independent PPM frames copied from the real swapchain texture before present; analysed without reading traces'
        traceLevel = 'auxiliary only: oreo_ext_ui host applied/drawn/input lines + C# [UI-OVERLAY] lines'
        noCua = $true; muted = '-SPAWN -NOAUDIO on every real launch; audio markers checked absent'
    }
}

try {
    if (-not (Test-Path -LiteralPath $ExePath)) { throw "real client executable not found: $ExePath" }
    if (-not (Test-Path -LiteralPath $PackDll)) { throw "published pack DLL not found: $PackDll" }
    if (-not (Test-Path -LiteralPath (Join-Path $Ra2Dir 'ra2md.mix'))) { throw "retail Data directory not found or missing ra2md.mix: $Ra2Dir" }
    $ExePath = (Resolve-Path -LiteralPath $ExePath).Path
    $PackDll = (Resolve-Path -LiteralPath $PackDll).Path
    $Ra2Dir = (Resolve-Path -LiteralPath $Ra2Dir).Path
    $exeInfo = Get-Item -LiteralPath $ExePath
    $exeSha = Get-FileSha256 $ExePath
    if (-not [string]::IsNullOrEmpty($ExpectedExeSha256) -and $exeSha -ne $ExpectedExeSha256.ToLowerInvariant()) { throw "exe sha256 $exeSha != expected pinned $ExpectedExeSha256" }
    $packSourceSha = Get-FileSha256 $PackDll
    if ($packSourceSha -ne $ExpectedPackSha256) { throw "published pack sha256 $packSourceSha != expected pinned $ExpectedPackSha256" }

    Write-Output '== Round 62 real-client UI overlay pixel E2E (hidden, muted, PPM readback from real swapchain) =='
    Write-Output "client: $ExePath"
    Write-Output "client bytes=$($exeInfo.Length) mtime=$($exeInfo.LastWriteTime.ToString('o')) sha256=$exeSha"
    Write-Output "pack source: $PackDll sha256=$packSourceSha"
    $finalSummary['exePath'] = $ExePath
    $finalSummary['exeSha256'] = $exeSha
    $finalSummary['exeBytes'] = $exeInfo.Length
    $finalSummary['exeMtime'] = $exeInfo.LastWriteTime.ToString('o')
    $finalSummary['packSource'] = $PackDll
    $finalSummary['packSourceSha256'] = $packSourceSha
    $finalSummary['packSourceMtime'] = (Get-Item -LiteralPath $PackDll).LastWriteTime.ToString('o')
    $finalSummary['ra2Dir'] = $Ra2Dir
    $finalSummary['ticks'] = $Ticks
    $finalSummary['probe'] = [ordered]@{ hoverFrame = $HoverFrame; clickFrame = $ClickFrame; x = $ProbeX; y = $ProbeY }

    # Owned output subdirectories only; never touch docs, build logs or work
    # directories outside the names below.
    foreach ($owned in @($capturesRoot, $logsRoot, $analysisDir, $previewsRoot)) {
        if (Test-Path -LiteralPath $owned) { Remove-Item -LiteralPath $owned -Recurse -Force }
        New-Item -ItemType Directory -Force -Path $owned | Out-Null
    }
    $runLabels = @('control', 'control2', 'mod-static', 'mod-static2')
    if (-not $SkipInputRuns) { $runLabels += @('mod-input', 'mod-input2') }
    foreach ($owned in (@('mapgen', 'cli', 'runs') + $runLabels)) {
        $p = Join-Path $WorkDir $owned
        if (Test-Path -LiteralPath $p) { Remove-Item -LiteralPath $p -Recurse -Force }
    }
    foreach ($owned in @($mapGenDir, $cliDir, $runDir)) { New-Item -ItemType Directory -Force -Path $owned | Out-Null }

    $spawnIni = @"
[Settings]
Name=OreoUiPixel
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

    # Deterministic generated skirmish map, same CLI generator as Round 61.
    New-Item -ItemType Directory -Force -Path $mapGenDir | Out-Null
    Write-TextFile (Join-Path $mapGenDir 'config.toml') $configText
    $sed = "[RandomMap]`r`nWidth=0`r`nHeight=0`r`nNumPlayers=2`r`nSeed=4242`r`nMapType=1`r`nTheater=0`r`nVeraFair=yes`r`n"
    Write-TextFile (Join-Path $mapGenDir 'input.sed') $sed
    $mapOut = Join-Path $WorkDir 'generated-spawnmap.yrm'
    if (Test-Path -LiteralPath $mapOut) { Remove-Item -LiteralPath $mapOut -Force }
    Clear-AllNamedEnv
    $gen = Invoke-ClientCli 'generate-map' @('--generate-map', '--sed', (Join-Path $mapGenDir 'input.sed'), '--output', $mapOut, '--no-mod') $mapGenDir
    if ($gen.ExitCode -ne 0) { throw "--generate-map failed ($($gen.ExitCode)): $($gen.Stderr)" }
    if (-not (Test-Path -LiteralPath $mapOut)) { throw '--generate-map reported success but wrote no file' }
    $mapSource = $mapOut
    $finalSummary['mapSha256'] = Get-FileSha256 $mapSource
    $finalSummary['mapBytes'] = (Get-Item -LiteralPath $mapSource).Length
    Write-Output "map: $mapOut bytes=$($finalSummary['mapBytes']) sha256=$($finalSummary['mapSha256'])"
    $finalSummary['buildCommand'] = 'cargo build --bin vera20k --offline (run separately by the operator; see build-debug.log)'
    $finalSummary['packDllBuiltSha256'] = $packSourceSha

    foreach ($label in $runLabels) {
        $dir = Join-Path $WorkDir $label
        Initialize-PlayerDir $dir
    }
    $pack = Install-UiPack (Join-Path $WorkDir 'mod-static') $PackDll
    foreach ($label in @('mod-static2', 'mod-input', 'mod-input2')) {
        if ($runLabels -notcontains $label) { continue }
        $dst = Join-Path $WorkDir ($label + '\Mods\UiOverlay\extensions')
        New-Item -ItemType Directory -Force -Path (Split-Path -Parent $dst) | Out-Null
        Copy-Item -LiteralPath (Split-Path -Parent $pack.Dll) -Destination $dst -Recurse -Force
    }
    $finalSummary['installedPack'] = [ordered]@{ dllSha256 = $pack.DllSha; dllBytes = $pack.DllBytes; manifestSha256 = $pack.ManifestSha }
    Write-Output "pack installed for mod runs (auto-discovery): sha256=$($pack.DllSha) bytes=$($pack.DllBytes) manifest_sha256=$($pack.ManifestSha)"

    $captureMap = [ordered]@{}
    $runEvidence = [ordered]@{}
    foreach ($label in $runLabels) {
        $isInput = $label -like '*input*'
        $isMod = $label -like 'mod-*'
        $dir = Join-Path $WorkDir $label
        $frames = if ($isInput) { $inputList } else { $staticList }
        $capDir = Join-Path $capturesRoot $label
        New-Item -ItemType Directory -Force -Path $capDir | Out-Null
        Set-BaseClientEnv
        [Environment]::SetEnvironmentVariable('VERA20K_UI_CAPTURE_DIR', $capDir, 'Process')
        [Environment]::SetEnvironmentVariable('VERA20K_UI_CAPTURE_FRAMES', (($frames | ForEach-Object { [string]$_ }) -join ','), 'Process')
        if ($isMod) { [Environment]::SetEnvironmentVariable('VERA20K_UI_DRAW_AUDIT', '1', 'Process') }
        if ($isInput) {
            [Environment]::SetEnvironmentVariable('VERA20K_UI_PROBE_HOVER_AT_FRAME', [string]$HoverFrame, 'Process')
            [Environment]::SetEnvironmentVariable('VERA20K_UI_PROBE_CLICK_AT_FRAME', [string]$ClickFrame, 'Process')
            [Environment]::SetEnvironmentVariable('VERA20K_UI_PROBE_HOVER_X', [string]$ProbeX, 'Process')
            [Environment]::SetEnvironmentVariable('VERA20K_UI_PROBE_HOVER_Y', [string]$ProbeY, 'Process')
            [Environment]::SetEnvironmentVariable('VERA20K_UI_PROBE_CLICK_X', [string]$ProbeX, 'Process')
            [Environment]::SetEnvironmentVariable('VERA20K_UI_PROBE_CLICK_Y', [string]$ProbeY, 'Process')
        }
        Write-Output "--- launch ${label}: -SPAWN -NOAUDIO hidden, tick leave at $Ticks, capture frames [$($frames -join ', ')] ---"
        $run = Invoke-ClientGame $dir $label
        Clear-AllNamedEnv
        $ev = Read-GameEvidence $dir $label $run
        $ev | Add-Member -NotePropertyName Trace -NotePropertyValue (Get-NormalizedTrace $ev.Log)
        $auditLines = @($ev.Log -split "\r?\n" | Where-Object { $_ -match 'oreo_ui_draw_audit\]' } | ForEach-Object { ($_ -replace '^.*oreo_ui_draw_audit\]\s*', '').Trim() })
        $ev | Add-Member -NotePropertyName Audit -NotePropertyValue $auditLines
        $kind = if (-not $isMod) { 'control' } elseif ($isInput) { 'input' } else { 'static' }
        Assert-AuxTrace $ev $kind
        $runEvidence[$label] = $ev
        Copy-Item -LiteralPath $ev.LogPath -Destination (Join-Path $logsRoot ($label + '.log')) -Force
        $capView = @()
        foreach ($c in $ev.Captures) {
            $capView += [ordered]@{ target = $c.Target; frame = $c.Frame; width = $c.Width; height = $c.Height; bytes = $c.Bytes; sha256 = $c.Sha256; path = $c.Path }
            Write-Output ("  capture {0}: target={1} frame={2} {3}x{4} bytes={5} sha256={6}" -f $label, $c.Target, $c.Frame, $c.Width, $c.Height, $c.Bytes, $c.Sha256)
        }
        $captureMap[$label] = $capView
        $finalSummary[$label] = [ordered]@{
            exitCode = $ev.ExitCode; result = [string]$ev.Result.result; frames = [int]$ev.Result.frames; lastTick = $ev.LastTick
            finalStateHash = $ev.FinalStateHash; replay = $ev.ReplayName; replaySha256 = $ev.ReplaySha256; seconds = $ev.Seconds
            observedCommandLine = $ev.ObservedCommandLine; commandLineSource = $ev.CommandLineSource
            rustTraceLines = $ev.Trace.RustCount; rustTraceSha256 = $ev.Trace.RustSha
            csharpTraceLines = $ev.Trace.CsharpCount; csharpTraceSha256 = $ev.Trace.CsharpSha
            drawAuditLines = @($auditLines)
            captures = $capView
        }
        Write-Output ("  trace: oreo_ext_ui lines={0} sha256={1}; [UI-OVERLAY] lines={2} sha256={3}; final_state_hash={4}" -f $ev.Trace.RustCount, $ev.Trace.RustSha, $ev.Trace.CsharpCount, $ev.Trace.CsharpSha, $ev.FinalStateHash)
        foreach ($auditLine in $auditLines) { Write-Output ("  draw-audit: " + $auditLine) }
    }

    # ---------- auxiliary simulation/trace assertions ----------
    $control = $runEvidence['control']; $control2 = $runEvidence['control2']
    $modStatic = $runEvidence['mod-static']; $modStatic2 = $runEvidence['mod-static2']
    if ($control.Log -match 'oreo_ext|loaded oreo-pack|native extension manifest|\[UI-OVERLAY\]|ui overlay (applied|drawn|cleared)') { throw 'control log unexpectedly mentions extension loading, UI overlay or component lines' }
    if ($control2.Log -match 'oreo_ext|loaded oreo-pack|native extension manifest|\[UI-OVERLAY\]|ui overlay (applied|drawn|cleared)') { throw 'control2 log unexpectedly mentions extension loading, UI overlay or component lines' }
    if ($control.FinalStateHash -ne $control2.FinalStateHash) { throw "control baseline not repeatable: $($control.FinalStateHash) vs $($control2.FinalStateHash)" }
    if ($control.NormalizedReplay -ne $control2.NormalizedReplay) { throw 'control/control2 replays differ beyond state hashes' }
    if ($modStatic.FinalStateHash -ne $modStatic2.FinalStateHash) { throw "mod static hash not repeatable: $($modStatic.FinalStateHash) vs $($modStatic2.FinalStateHash)" }
    if ($modStatic.FinalStateHash -eq $control.FinalStateHash) { throw 'mod run unexpectedly shares stock control final state hash' }
    if ($control.NormalizedReplay -ne $modStatic.NormalizedReplay) { throw 'control and mod-static replays differ beyond extension session identity hashes' }
    if ($modStatic.Trace.RustText -ne $modStatic2.Trace.RustText -or $modStatic.Trace.CsharpText -ne $modStatic2.Trace.CsharpText) { throw 'static mod overlay traces differ between two fresh launches' }
    if (-not $SkipInputRuns) {
        $modInput = $runEvidence['mod-input']; $modInput2 = $runEvidence['mod-input2']
        foreach ($ev in @($modInput, $modInput2)) {
            if ($ev.FinalStateHash -ne $modStatic.FinalStateHash) { throw "[$($ev.Label)] input run final hash $($ev.FinalStateHash) differs from static mod hash $($modStatic.FinalStateHash)" }
            if ($ev.NormalizedReplay -ne $modStatic.NormalizedReplay) { throw "[$($ev.Label)] input run replay differs from static mod replay beyond state hashes" }
        }
        # The host's change-only `ui overlay drawn runs=4 instances=21` line
        # after the click is timing-dependent: if the C# toggle's label diff is
        # applied before the post-press redraw logs its evidence, that one
        # optional line is absent (R61 also noted this log-scheduling race).
        # The essential event transcript (initial apply/drawn21, hover, click,
        # press, focus, applied21->22, drawn22, inactive clear) must match
        # across fresh launches; the optional 4/21 redraw line is excluded
        # from the cross-run comparison only.
        $essentialInput = {
            param($trace)
            @($trace.Rust | Where-Object { $_ -ne 'ui overlay drawn runs=4 instances=21' }) -join "`n"
        }
        $inCanon1 = & $essentialInput $modInput.Trace
        $inCanon2 = & $essentialInput $modInput2.Trace
        if ($inCanon1 -ne $inCanon2 -or $modInput.Trace.CsharpText -ne $modInput2.Trace.CsharpText) {
            throw "input mod overlay essential traces differ between two fresh launches (raw Rust lines $($modInput.Trace.RustCount) vs $($modInput2.Trace.RustCount); canonical sha $(Get-TextSha256 $inCanon1) vs $(Get-TextSha256 $inCanon2))"
        }
        Write-Output "PASS input trace essential determinism: excluding the optional post-click 'drawn runs=4 instances=21' redraw line, both input runs have identical Rust event transcript (sha256=$(Get-TextSha256 $inCanon1)) and identical C# trace (sha256=$($modInput.Trace.CsharpSha)); raw line counts $($modInput.Trace.RustCount) vs $($modInput2.Trace.RustCount) (hashes $($modInput.Trace.RustSha) vs $($modInput2.Trace.RustSha)) differ only by that log-scheduling-optional redraw evidence line."
    }
    Write-Output 'PASS auxiliary simulation/isolation: each run exited 0 (-SPAWN -NOAUDIO observed via Win32_Process), completed quit/180 ticks, audio markers absent; control repeatable, static/input mod replay content identical to control beyond extension session hash and input hash repeatable.'
    Write-Output 'PASS auxiliary overlay trace: initial apply runs=4/instances=21 -> drawn; real probe hover/click -> C# Toggle->Toggled clicks=1 -> applied instances=22 -> drawn; inactive clear at leave; static transcript identical across fresh launches and input essential transcript identical (optional post-click drawn21 line may be omitted by log scheduling).'

    # ---------- manifest for independent pixel analysis ----------
    $manifest = [ordered]@{
        round = 62
        exe = [ordered]@{ path = $ExePath; sha256 = $exeSha; bytes = $exeInfo.Length; mtime = $exeInfo.LastWriteTime.ToString('o') }
        pack = [ordered]@{ path = $PackDll; sha256 = $packSourceSha; installedDllSha256 = $pack.DllSha }
        capture = [ordered]@{ frameCounter = 'simulation binary_frame'; surfaceFormat = 'Bgra8UnormSrgb'; ppm = 'P6 top-down 8-bit RGB (sRGB-encoded stored bytes); alpha dropped' }
        probe = [ordered]@{ hoverFrame = $HoverFrame; clickFrame = $ClickFrame; x = $ProbeX; y = $ProbeY }
        geometry = [ordered]@{
            width = 2560; height = 1440
            panel = @(24, 72, 248, 108); title = @(36, 82, 224, 18); button = @(36, 110, 120, 30)
        }
        outDir = $OutDir; previewsDir = $previewsRoot
        runs = $captureMap
    }
    $manifestPath = Join-Path $analysisDir 'manifest.json'
    Write-TextFile $manifestPath ($manifest | ConvertTo-Json -Depth 12)

    # ---------- independent pixel analysis (no traces are passed to Python) ----------
    $pythonSource = @'
#!/usr/bin/env python3
"""Independent pixel analysis for Round 62 real-client UI overlay evidence.

Reads the PPM frames copied from the real swapchain by the test-only hook
(VERA20K_UI_CAPTURE_DIR / VERA20K_UI_CAPTURE_FRAMES) and compares raw RGB
bytes. This file never reads a client log, the oreo_ext_ui / [UI-OVERLAY]
traces, or any renderer counter: every PASS below comes from image pixels.
The manifest only supplies file paths, the capture frame numbers and the
sample's declared frame-pixel rectangles, which are then checked against the
pixels themselves.
"""
import hashlib
import json
import sys
from collections import deque
from pathlib import Path

import numpy as np
from PIL import Image, ImageDraw, ImageFont

FAILS = []


def check(cond, msg):
    print(("PASS " if cond else "FAIL ") + msg)
    if not cond:
        FAILS.append(msg)


def info(msg):
    print("INFO " + msg)


def rgb_hex(rgb):
    return "#%02x%02x%02x" % tuple(int(v) for v in rgb)


def read_ppm(path):
    data = Path(path).read_bytes()
    parts = data.split(b"\n", 3)
    if len(parts) != 4 or parts[0].strip() != b"P6":
        raise ValueError("%s: not a binary P6 PPM" % path)
    w, h = map(int, parts[1].split())
    if parts[2].strip() != b"255":
        raise ValueError("%s: PPM maxval is not 255" % path)
    payload = parts[3]
    if len(payload) != w * h * 3:
        raise ValueError("%s: PPM payload %d != %d" % (path, len(payload), w * h * 3))
    arr = np.frombuffer(payload, dtype=np.uint8).reshape(h, w, 3)
    return arr, hashlib.sha256(data).hexdigest(), len(data)


def rect_mask(shape, rect):
    x, y, w, h = rect
    m = np.zeros(shape, dtype=bool)
    m[y:y + h, x:x + w] = True
    return m


def bbox(mask, ox=0, oy=0):
    ys, xs = np.nonzero(mask)
    if xs.size == 0:
        return None
    return [int(xs.min()) + ox, int(ys.min()) + oy, int(xs.max()) + ox + 1, int(ys.max()) + oy + 1]


def crop(arr, rect):
    x, y, w, h = rect
    return arr[y:y + h, x:x + w]


def top_colors(arr, rect, top=8):
    reg = crop(arr, rect)
    h, w = reg.shape[:2]
    packed = ((reg[..., 0].astype(np.uint32) << 16) | (reg[..., 1].astype(np.uint32) << 8)
              | reg[..., 2].astype(np.uint32))
    vals, counts = np.unique(packed, return_counts=True)
    order = np.argsort(-counts, kind="stable")[:top]
    out = []
    for i in order:
        v = int(vals[i])
        rgb = [(v >> 16) & 255, (v >> 8) & 255, v & 255]
        m = (packed == v).reshape(h, w)
        out.append({"rgb": rgb, "hex": rgb_hex(rgb), "count": int(counts[i]), "bbox": bbox(m, rect[0], rect[1])})
    return out


def diff(a, b):
    m = np.any(a != b, axis=2)
    return m, int(m.sum()), bbox(m)


def diff_stats(mask):
    return {"changed": int(mask.sum()), "bbox": bbox(mask)}


def components(mask, ox=0, oy=0):
    """8-connected components of a boolean mask, left-to-right."""
    h, w = mask.shape
    seen = np.zeros_like(mask, dtype=bool)
    comps = []
    for y, x in zip(*np.nonzero(mask)):
        if seen[y, x]:
            continue
        q = deque([(int(y), int(x))])
        seen[y, x] = True
        pts = []
        while q:
            cy, cx = q.popleft()
            pts.append((cy, cx))
            for dy in (-1, 0, 1):
                for dx in (-1, 0, 1):
                    if dy == 0 and dx == 0:
                        continue
                    ny, nx = cy + dy, cx + dx
                    if 0 <= ny < h and 0 <= nx < w and mask[ny, nx] and not seen[ny, nx]:
                        seen[ny, nx] = True
                        q.append((ny, nx))
        ys = [p[0] for p in pts]
        xs = [p[1] for p in pts]
        comps.append({"pixels": len(pts), "bbox": [min(xs) + ox, min(ys) + oy, max(xs) + ox + 1, max(ys) + oy + 1]})
    comps.sort(key=lambda c: (c["bbox"][0], c["bbox"][1]))
    return comps


def ink_analysis(arr, rect, tol=24, bg_rgb=None):
    """Pixels that differ from the region's dominant (background) colour.

    For the title rectangle the background is the panel fill; for the button
    interior it is the button fill. The differing pixels are the glyph ink
    (including antialiased edges above `tol`). Components give the glyph
    shapes; no trace or font metadata is consulted.
    """
    if bg_rgb is None:
        bg_rgb = top_colors(arr, rect, 1)[0]["rgb"]
    reg = crop(arr, rect)
    delta = np.max(np.abs(reg.astype(np.int16) - np.array(bg_rgb, dtype=np.int16)), axis=2)
    mask = delta >= tol
    comps = components(mask, rect[0], rect[1])
    if mask.any():
        ink = reg[mask]
        packed = ((ink[:, 0].astype(np.uint32) << 16) | (ink[:, 1].astype(np.uint32) << 8)
                  | ink[:, 2].astype(np.uint32))
        vals, counts = np.unique(packed, return_counts=True)
        order = np.argsort(-counts, kind="stable")[:4]
        ink_top = ["#%06x x%d" % (int(vals[i]), int(counts[i])) for i in order]
        brightest = rgb_hex(ink[np.argmax(ink.astype(np.int16).sum(axis=1))])
    else:
        ink_top = []
        brightest = None
    return {
        "rect": list(rect), "background": rgb_hex(bg_rgb), "background_rgb": list(map(int, bg_rgb)),
        "tolerance": tol, "ink_pixels": int(mask.sum()), "ink_bbox": bbox(mask, rect[0], rect[1]),
        "component_count": len(comps), "components": comps, "top_ink_colors": ink_top,
        "brightest_ink": brightest, "mask": mask,
    }


def ink_summary(ink):
    out = dict(ink)
    out.pop("mask", None)
    out.pop("components", None)
    out["component_bboxes"] = [c["bbox"] for c in ink["components"]]
    out["component_pixels"] = [c["pixels"] for c in ink["components"]]
    return out


def save_previews(manifest, chosen):
    pdir = Path(manifest["previewsDir"])
    pdir.mkdir(parents=True, exist_ok=True)
    x, y, w, h = PANEL
    margin = 16
    x0 = max(0, x - margin)
    y0 = max(0, y - margin)
    x1 = min(W, x + w + margin)
    y1 = min(H, y + h + margin)
    scale = 4
    tiles = []
    for name, arr in chosen:
        Image.fromarray(arr).save(pdir / (name + "_full.png"), optimize=True)
        tile = Image.fromarray(arr[y0:y1, x0:x1]).resize(((x1 - x0) * scale, (y1 - y0) * scale), Image.NEAREST)
        tile.save(pdir / (name + "_panel_%dx.png" % scale))
        tiles.append((name, tile))
    pad = 12
    label_h = 28
    strip_w = pad + len(tiles) * (tiles[0][1].width + pad)
    strip_h = label_h + tiles[0][1].height + pad
    strip = Image.new("RGB", (strip_w, strip_h), (24, 24, 24))
    draw = ImageDraw.Draw(strip)
    try:
        font = ImageFont.truetype("arial.ttf", 18)
    except Exception:
        font = ImageFont.load_default()
    xoff = pad
    for name, tile in tiles:
        draw.text((xoff, 6), name, fill=(255, 255, 0), font=font)
        strip.paste(tile, (xoff, label_h))
        xoff += tile.width + pad
    strip.save(pdir / "panel_comparison_strip.png")
    return sorted(p.name for p in pdir.glob("*.png"))


manifest_path = Path(sys.argv[1])
manifest = json.loads(manifest_path.read_text(encoding="utf-8"))
geom = manifest["geometry"]
W, H = int(geom["width"]), int(geom["height"])
PANEL = tuple(int(v) for v in geom["panel"])
TITLE = tuple(int(v) for v in geom["title"])
BUTTON = tuple(int(v) for v in geom["button"])
PROBE = manifest["probe"]
HOVER_FRAME = int(PROBE["hoverFrame"])
CLICK_FRAME = int(PROBE["clickFrame"])
# The button's 120x30 rectangle includes its border; label ink is measured in
# a 3-px-inset interior so the border does not count as glyph pixels.
BUTTON_INTERIOR = (BUTTON[0] + 3, BUTTON[1] + 3, BUTTON[2] - 6, BUTTON[3] - 6)

print("== independent pixel analysis (image bytes only; no traces) ==")
print("manifest: %s" % manifest_path)
print("frame: %dx%d RGB (PPM P6, sRGB-encoded bytes as stored by the GPU); declared panel=%s title=%s button=%s"
      % (W, H, PANEL, TITLE, BUTTON))

frames_by_label = {}
all_records = []
for label, run in manifest["runs"].items():
    caps = run["captures"] if isinstance(run, dict) else run
    for cap in caps:
        arr, sha, nbytes = read_ppm(cap["path"])
        rec = {"label": label, "target": int(cap["target"]), "frame": int(cap["frame"]), "path": cap["path"],
               "sha256": sha, "bytes": nbytes, "arr": arr, "manifest_sha256": cap["sha256"]}
        all_records.append(rec)
        frames_by_label.setdefault(label, {})
        # The first capture for an actual frame is representative; duplicate
        # targets hitting the same held frame must decode to identical bytes.
        if rec["frame"] in frames_by_label[label]:
            prev = frames_by_label[label][rec["frame"]]
            check(prev["sha256"] == rec["sha256"],
                  "%s: repeated captures at actual frame %d are byte-identical" % (label, rec["frame"]))
        else:
            frames_by_label[label][rec["frame"]] = rec

size_ok = True
for rec in all_records:
    if rec["arr"].shape != (H, W, 3):
        size_ok = False
        info("unexpected size for %s: %s" % (rec["path"], rec["arr"].shape))
check(size_ok, "all %d readback PPMs decode to %dx%d RGB (payload %d bytes)" % (len(all_records), W, H, W * H * 3))
for label in manifest["runs"]:
    for frame in sorted(frames_by_label.get(label, {})):
        rec = frames_by_label[label][frame]
        info("%-12s target=%3d actual=%3d sha256=%s bytes=%d" % (label, rec["target"], frame, rec["sha256"], rec["bytes"]))

CONTROL = manifest["runs"].get("control") is not None
MOD_STATIC = manifest["runs"].get("mod-static") is not None
MOD_INPUT = manifest["runs"].get("mod-input") is not None


def frames(label):
    return frames_by_label.get(label, {})


def common(a, b):
    return sorted(set(frames(a)) & set(frames(b)))


def whole_diff(a, b):
    _, n, bb = diff(a["arr"], b["arr"])
    return n, bb


results = {"round": 62, "frame": {"width": W, "height": H}, "geometry": {"panel": list(PANEL), "title": list(TITLE), "button": list(BUTTON), "button_interior": list(BUTTON_INTERIOR)},
           "captures": [{"label": r["label"], "target": r["target"], "frame": r["frame"], "sha256": r["sha256"], "bytes": r["bytes"], "path": r["path"]} for r in all_records]}
panel_mask = rect_mask((H, W), PANEL)
title_mask = rect_mask((H, W), TITLE)
button_mask = rect_mask((H, W), BUTTON)
outside_panel = ~panel_mask
panel_rect_px = [PANEL[0], PANEL[1], PANEL[0] + PANEL[2], PANEL[1] + PANEL[3]]

# ---------------------------------------------------------------- repeatability
# The stock battlefield is mostly deterministic at the same binary frame, but
# its bottom command-bar status text can differ by 60 pixels on early frames
# between fresh launches (measured below in stock control vs stock control2).
# Overlay pixels inside the declared panel must be byte-identical across
# fresh launches at every shared frame; the whole frame must be identical at
# least at deterministic frames (79/80 here).
repeat = {}
for a, b in (("control", "control2"), ("mod-static", "mod-static2"), ("mod-input", "mod-input2")):
    if a not in manifest["runs"] or b not in manifest["runs"]:
        continue
    rows = []
    shared = common(a, b)
    check(len(shared) >= 1, "fresh-launch repeatability %s vs %s: captures share actual frame(s) %s" % (a, b, shared))
    for f in shared:
        m, n, bb = diff(frames(a)[f]["arr"], frames(b)[f]["arr"])
        inside = int((m & panel_mask).sum())
        outside = int((m & outside_panel).sum())
        rows.append({"frame": f, "changed": n, "inside_panel_changed": inside, "outside_panel_changed": outside, "bbox": bb, "whole_frame_identical": n == 0})
        check(inside == 0, "fresh-launch repeatability %s vs %s at actual frame %d: overlay panel pixels byte-identical (%d changed inside panel; %d stock pixels differ outside, bbox %s)" % (a, b, f, inside, outside, bb))
    identical_frames = [r["frame"] for r in rows if r["whole_frame_identical"]]
    check(len(identical_frames) >= 1, "fresh-launch repeatability %s vs %s: whole 2560x1440 frame byte-identical at deterministic frame(s) %s; early-frame stock-only deltas: %s" % (a, b, identical_frames, [(r["frame"], r["outside_panel_changed"]) for r in rows if r["changed"]]))
    repeat["%s_vs_%s" % (a, b)] = rows
results["repeatability"] = repeat

if not (CONTROL and MOD_STATIC):
    info("control or mod-static captures absent; baseline pixel comparison skipped")
    Path(manifest["outDir"], "analysis", "pixel_analysis.json").write_text(json.dumps(results, indent=2), encoding="utf-8")
    sys.exit(1 if FAILS else 0)

# ---------------------------------------------------------------- baseline: stock control vs static overlay
base_frames = common("control", "mod-static")
if not base_frames:
    check(False, "control and mod-static share no actual captured frame")
    sys.exit(1)
# Prefer a frame where both fresh stock launches and both fresh mod launches
# are whole-frame deterministic (79/80 in this run); early frames have a
# 60-pixel bottom-bar stock animation delta and are reported separately.
strict_frames = []
for f in base_frames:
    c2 = frames("control2").get(f)
    m2 = frames("mod-static2").get(f)
    if c2 is not None and m2 is not None and np.array_equal(frames("control")[f]["arr"], c2["arr"]) and np.array_equal(frames("mod-static")[f]["arr"], m2["arr"]):
        strict_frames.append(f)
base_frame = max(strict_frames) if strict_frames else max(base_frames)
control = frames("control")[base_frame]
mod = frames("mod-static")[base_frame]
info("baseline actual frame %d (strict deterministic frames=%s): control target=%d, mod-static target=%d" % (base_frame, strict_frames, control["target"], mod["target"]))
panel_mask = rect_mask((H, W), PANEL)
title_mask = rect_mask((H, W), TITLE)
button_mask = rect_mask((H, W), BUTTON)
outside_panel = ~panel_mask
panel_rect_px = [PANEL[0], PANEL[1], PANEL[0] + PANEL[2], PANEL[1] + PANEL[3]]

base_mask, base_changed, base_bbox = diff(control["arr"], mod["arr"])
inside_changed = int((base_mask & panel_mask).sum())
outside_changed = int((base_mask & outside_panel).sum())
check(inside_changed > 0, "baseline frame %d: stock control and static-overlay frames differ inside the declared panel (%d changed pixels)" % (base_frame, inside_changed))
if base_frame in strict_frames:
    check(outside_changed == 0, "baseline frame %d: outside the declared panel rect (24,72)-(272,180), stock control and static overlay are pixel-identical (%d differing pixels outside, %d whole-frame)" % (base_frame, outside_changed, base_changed))
    check(base_bbox == panel_rect_px, "baseline frame %d: full-frame diff bounding box %s equals the declared overlay panel rect %s" % (base_frame, base_bbox, panel_rect_px))
else:
    c2 = frames("control2").get(base_frame)
    noise = diff(control["arr"], c2["arr"])[0] & outside_panel if c2 is not None else np.zeros_like(base_mask)
    unexplained = int((base_mask & outside_panel & ~noise).sum())
    check(unexplained == 0, "baseline frame %d (no whole-frame deterministic frame shared): overlay changes inside panel; all %d outside pixels lie in stock repeatability noise (%d noise pixels)" % (base_frame, outside_changed, int(noise.sum())))
early_baseline = []
for f in base_frames:
    if f == base_frame:
        continue
    c = frames("control")[f]["arr"]
    ms = frames("mod-static")[f]["arr"]
    m, n, bb = diff(c, ms)
    inside = int((m & panel_mask).sum())
    outside_mask = m & outside_panel
    outside = int(outside_mask.sum())
    row = {"frame": f, "inside_panel_changed": inside, "outside_panel_changed": outside, "bbox": bb, "outside_bbox": bbox(outside_mask)}
    c2 = frames("control2").get(f)
    if c2 is not None:
        noise_mask = diff(c, c2["arr"])[0] & outside_panel
        row["stock_repeatability_noise_pixels"] = int(noise_mask.sum())
        row["stock_repeatability_noise_bbox"] = bbox(noise_mask)
        if outside == 0:
            row["outside_is_stock_animation"] = True
        elif noise_mask.any():
            nb = bbox(noise_mask)
            ob = row["outside_bbox"]
            contained = ob is not None and ob[0] >= nb[0] and ob[1] >= nb[1] and ob[2] <= nb[2] and ob[3] <= nb[3]
            row["outside_is_stock_animation"] = bool(contained)
            check(contained, "early baseline frame %d: overlay changes %d pixels inside the panel; the %d differing pixels outside (bbox %s) lie inside the stock control-vs-control2 repeatability-noise region %s (%d px)" % (f, inside, outside, ob, nb, int(noise_mask.sum())))
    check(inside > 0, "early baseline frame %d: stock control vs static overlay differ inside the panel (%d pixels; %d outside)" % (f, inside, outside))
    early_baseline.append(row)
baseline = {
    "actual_frame": base_frame, "control_target": control["target"], "mod_target": mod["target"],
    "strict_frames": strict_frames, "early_frames": early_baseline,
    "control_sha256": control["sha256"], "mod_sha256": mod["sha256"],
    "whole_frame_changed": base_changed, "whole_frame_changed_bbox": base_bbox,
    "inside_panel_changed": inside_changed, "inside_panel_area": PANEL[2] * PANEL[3],
    "inside_panel_changed_fraction": round(inside_changed / float(PANEL[2] * PANEL[3]), 6),
    "outside_panel_changed": outside_changed,
    "outside_panel_changed_bbox": bbox(base_mask & outside_panel),
    "title_region_changed": int((base_mask & title_mask).sum()),
    "button_region_changed": int((base_mask & button_mask).sum()),
}
results["baseline_control_vs_mod_static"] = baseline
print("BASELINE frame=%d inside_changed=%d/%d (%.2f%%) outside_changed=%d bbox=%s"
      % (base_frame, inside_changed, PANEL[2] * PANEL[3], 100.0 * inside_changed / (PANEL[2] * PANEL[3]), outside_changed, base_bbox))
for row in early_baseline:
    print("EARLY-BASELINE frame=%d inside_changed=%d outside_changed=%d outside_bbox=%s stock_noise_px=%s outside_is_stock_animation=%s"
          % (row["frame"], row["inside_panel_changed"], row["outside_panel_changed"], row.get("outside_bbox"), row.get("stock_repeatability_noise_pixels"), row.get("outside_is_stock_animation")))

# ---------------------------------------------------------------- palette/layout in the overlay pixels
panel_cols = top_colors(mod["arr"], PANEL, 12)
button_cols = top_colors(mod["arr"], BUTTON, 10)
title_ink = ink_analysis(mod["arr"], TITLE, tol=24)
button_ink = ink_analysis(mod["arr"], BUTTON_INTERIOR, tol=24)
panel_area = PANEL[2] * PANEL[3]
button_area = BUTTON[2] * BUTTON[3]
print("PANEL top colours (rect %s, area %d):" % (PANEL, panel_area))
for c in panel_cols:
    print("  %s count=%d (%.2f%% of panel) bbox=%s" % (c["hex"], c["count"], 100.0 * c["count"] / panel_area, c["bbox"]))
print("BUTTON top colours (rect %s, area %d):" % (BUTTON, button_area))
for c in button_cols:
    print("  %s count=%d (%.2f%% of button) bbox=%s" % (c["hex"], c["count"], 100.0 * c["count"] / button_area, c["bbox"]))
print("TITLE ink relative to %s in %s: pixels=%d bbox=%s components=%d brightest=%s"
      % (title_ink["background"], TITLE, title_ink["ink_pixels"], title_ink["ink_bbox"], title_ink["component_count"], title_ink["brightest_ink"]))
print("  title component bboxes: %s" % [c["bbox"] for c in title_ink["components"]])
print("BUTTON label ink relative to %s in interior %s: pixels=%d bbox=%s components=%d brightest=%s"
      % (button_ink["background"], BUTTON_INTERIOR, button_ink["ink_pixels"], button_ink["ink_bbox"], button_ink["component_count"], button_ink["brightest_ink"]))
print("  button component bboxes: %s" % [c["bbox"] for c in button_ink["components"]])

panel_fill = panel_cols[0]
button_fill = button_cols[0]
button_rect_px = [BUTTON[0], BUTTON[1], BUTTON[0] + BUTTON[2], BUTTON[1] + BUTTON[3]]
check(panel_fill["count"] >= int(0.5 * panel_area), "static overlay panel fill %s covers %d/%d (%.1f%%) of the declared panel rect" % (panel_fill["hex"], panel_fill["count"], panel_area, 100.0 * panel_fill["count"] / panel_area))
check(panel_fill["bbox"] == panel_rect_px or panel_fill["bbox"] == [PANEL[0] + 1, PANEL[1] + 1, PANEL[0] + PANEL[2] - 1, PANEL[1] + PANEL[3] - 1],
      "static overlay dominant panel colour %s spans %s, matching the declared panel rect %s (or its 1px-inset fill)" % (panel_fill["hex"], panel_fill["bbox"], panel_rect_px))
check(panel_fill["hex"] != "#000000", "static overlay panel fill %s is non-black, replacing the black stock shroud with the host theme colour" % panel_fill["hex"])
check(button_fill["count"] >= int(0.5 * button_area), "static overlay button fill %s covers %d/%d (%.1f%%) of the declared button rect" % (button_fill["hex"], button_fill["count"], button_area, 100.0 * button_fill["count"] / button_area))
check(button_fill["bbox"] == button_rect_px or button_fill["bbox"] == [BUTTON[0] + 1, BUTTON[1] + 1, BUTTON[0] + BUTTON[2] - 1, BUTTON[1] + BUTTON[3] - 1],
      "static overlay dominant button colour %s spans %s, matching the declared button rect %s (or its 1px-inset fill)" % (button_fill["hex"], button_fill["bbox"], button_rect_px))
info("static normal look: panel fill %s, button fill %s (%s; the R61 theme gives both the same normal background)"
     % (panel_fill["hex"], button_fill["hex"], "same" if button_fill["hex"] == panel_fill["hex"] else "different"))
check(title_ink["ink_pixels"] >= 80 and title_ink["component_count"] >= 10,
      "static overlay title rect %s contains painted glyph ink: %d ink pixels, %d connected glyph components, bbox %s inside the declared title rect" % (TITLE, title_ink["ink_pixels"], title_ink["component_count"], title_ink["ink_bbox"]))
check(title_ink["ink_bbox"] is not None and title_ink["ink_bbox"][0] >= TITLE[0] and title_ink["ink_bbox"][1] >= TITLE[1] and title_ink["ink_bbox"][2] <= TITLE[0] + TITLE[2] and title_ink["ink_bbox"][3] <= TITLE[1] + TITLE[3],
      "static overlay title glyph ink bbox %s lies inside the declared title rect %s" % (title_ink["ink_bbox"], [TITLE[0], TITLE[1], TITLE[0] + TITLE[2], TITLE[1] + TITLE[3]]))
check(button_ink["ink_pixels"] >= 40 and button_ink["component_count"] >= 5,
      "static overlay button interior %s contains painted label glyph ink: %d ink pixels, %d connected glyph components, bbox %s" % (BUTTON_INTERIOR, button_ink["ink_pixels"], button_ink["component_count"], button_ink["ink_bbox"]))

overlay_static = {
    "actual_frame": base_frame,
    "panel_top_colors": panel_cols, "button_top_colors": button_cols,
    "panel_fill": panel_fill, "button_fill": button_fill,
    "title_ink": ink_summary(title_ink), "button_label_ink": ink_summary(button_ink),
}
results["mod_static_colors_and_ink"] = overlay_static

# ---------------------------------------------------------------- input run: initial, hover, toggled
input_analysis = {}
if MOD_INPUT:
    inp = frames("mod-input")
    input_frames_sorted = sorted(inp)
    info("mod-input actual captured frames: %s" % input_frames_sorted)
    initial_frames = [f for f in input_frames_sorted if f < HOVER_FRAME]
    hover_frames = [f for f in input_frames_sorted if HOVER_FRAME <= f < CLICK_FRAME]
    toggled_frames = [f for f in input_frames_sorted if f > CLICK_FRAME + 1]
    info("phase buckets: initial(<hover %d)=%s hover([%d,%d))=%s toggled(>%d)=%s"
         % (HOVER_FRAME, initial_frames, HOVER_FRAME, CLICK_FRAME, hover_frames, CLICK_FRAME + 1, toggled_frames))
    if not (initial_frames and hover_frames and toggled_frames):
        check(False, "mod-input captures do not cover initial, hover and post-toggle phases: frames=%s" % input_frames_sorted)

    if initial_frames:
        init_f = initial_frames[0]
        initial = inp[init_f]
        initial_ink_title = ink_analysis(initial["arr"], TITLE, tol=24)
        initial_ink_button = ink_analysis(initial["arr"], BUTTON_INTERIOR, tol=24)
        input_analysis["initial"] = {"frame": init_f, "sha256": initial["sha256"], "title_ink": ink_summary(initial_ink_title), "button_label_ink": ink_summary(initial_ink_button)}
        check(initial_ink_button["component_count"] == button_ink["component_count"] and initial_ink_title["component_count"] == title_ink["component_count"],
              "input initial frame %d: title glyph components=%d and label glyph components=%d match the static frame %d (%d/%d)"
              % (init_f, initial_ink_title["component_count"], initial_ink_button["component_count"], base_frame, title_ink["component_count"], button_ink["component_count"]))
        # Same actual frame, untouched static overlay vs input run before the
        # probe's hover frame: the overlay's panel pixels must be identical.
        if init_f in frames("mod-static"):
            st = frames("mod-static")[init_f]
            m, n, bb = diff(initial["arr"], st["arr"])
            in_p = int((m & panel_mask).sum())
            out_p = int((m & outside_panel).sum())
            check(in_p == 0, "input run before probe hover (actual frame %d): overlay panel pixels are identical to the untouched static mod run at the same frame (%d changed inside; %d stock pixels differ outside)" % (init_f, in_p, out_p))
            input_analysis["initial_vs_static"] = {"frame": init_f, "changed": n, "inside_panel_changed": in_p, "outside_panel_changed": out_p, "bbox": bb}
        # Same actual frame, stock control vs input run's initial state: the
        # overlay is already visible before any probe input is delivered.
        if init_f in frames("control"):
            ctl = frames("control")[init_f]
            m, n, bb = diff(initial["arr"], ctl["arr"])
            in_p = int((m & panel_mask).sum())
            out_p = int((m & outside_panel).sum())
            check(in_p > 0, "input run initial frame %d already differs from stock control at the same frame inside the panel (%d changed pixels; %d stock pixels outside differ)" % (init_f, in_p, out_p))
            input_analysis["initial_vs_control"] = {"frame": init_f, "changed": n, "inside_panel_changed": in_p, "outside_panel_changed": out_p, "bbox": bb}

    if initial_frames and hover_frames:
        init_f = initial_frames[0]
        hov_f = hover_frames[0]
        a = inp[init_f]["arr"]
        b = inp[hov_f]["arr"]
        m, n, bb = diff(a, b)
        inside = int((m & panel_mask).sum())
        outside = int((m & outside_panel).sum())
        title_changed = int((m & title_mask).sum())
        button_changed = int((m & button_mask).sum())
        panel_outside_button = int((m & panel_mask & ~button_mask).sum())
        check(inside > 0, "hover (actual frame %d) vs initial (actual frame %d): button hover look changes %d pixels inside the panel" % (hov_f, init_f, inside))
        check(title_changed == 0, "hover vs initial: title rect pixels are unchanged (%d changed)" % title_changed)
        check(panel_outside_button == 0, "hover vs initial: panel pixels outside the declared button rect are unchanged (%d changed); the %d changed pixels outside the opaque panel are animated stock battlefield between frames %d and %d" % (panel_outside_button, outside, init_f, hov_f))
        info("hover vs initial: whole-frame changed=%d bbox=%s inside_panel=%d button_rect_changed=%d title_changed=%d outside_panel_changed=%d"
             % (n, bb, inside, button_changed, title_changed, outside))
        hov_ink_button = ink_analysis(b, BUTTON_INTERIOR, tol=24)
        hov_ink_title = ink_analysis(b, TITLE, tol=24)
        check(hov_ink_button["component_count"] == button_ink["component_count"],
              "hover look keeps the same %d label glyph components as the static Toggle label (bboxes initial=%s hover=%s)"
              % (button_ink["component_count"], [c["bbox"] for c in button_ink["components"]], [c["bbox"] for c in hov_ink_button["components"]]))
        check(hov_ink_title["component_count"] == title_ink["component_count"] and [c["bbox"] for c in hov_ink_title["components"]] == [c["bbox"] for c in title_ink["components"]],
              "hover look keeps the title glyph geometry identical (%d components, same bboxes)" % title_ink["component_count"])
        hov_btn_cols = top_colors(b, BUTTON, 10)
        hov_fill = hov_btn_cols[0]
        check(hov_fill["hex"] != button_fill["hex"], "hover button fill %s differs from the static normal button fill %s (host theme hover look is painted into real pixels)" % (hov_fill["hex"], button_fill["hex"]))
        check(hov_fill["count"] >= int(0.5 * button_area), "hover button dominant fill %s covers %d/%d (%.1f%%) of the declared button rect" % (hov_fill["hex"], hov_fill["count"], button_area, 100.0 * hov_fill["count"] / button_area))
        input_analysis["hover"] = {
            "frame": hov_f, "sha256": inp[hov_f]["sha256"], "vs_initial": {"changed": n, "bbox": bb, "inside_panel": inside, "outside_panel": outside, "title_changed": title_changed, "button_rect_changed": button_changed, "panel_outside_button_changed": panel_outside_button},
            "title_ink": ink_summary(hov_ink_title), "button_label_ink": ink_summary(hov_ink_button),
            "button_fill": hov_fill, "button_top_colors": hov_btn_cols,
        }

    if hover_frames and toggled_frames:
        hov_f = hover_frames[0]
        tog_f = toggled_frames[0]
        a = inp[hov_f]["arr"]
        b = inp[tog_f]["arr"]
        m, n, bb = diff(a, b)
        inside = int((m & panel_mask).sum())
        outside = int((m & outside_panel).sum())
        title_changed = int((m & title_mask).sum())
        button_changed = int((m & button_mask).sum())
        outside_button_in_panel = int((m & panel_mask & ~button_mask).sum())
        check(inside > 0, "post-click toggled frame %d vs hover frame %d: the overlay changes %d pixels inside the panel" % (tog_f, hov_f, inside))
        check(title_changed == 0, "toggled vs hover: title rect pixels are unchanged (%d changed)" % title_changed)
        check(outside_button_in_panel == 0, "toggled vs hover: panel pixels outside the declared button rect are unchanged (%d changed); the %d changed pixels outside the opaque panel are animated stock battlefield between frames %d and %d" % (outside_button_in_panel, outside, hov_f, tog_f))
        check(button_changed > 0, "toggled vs hover: button rect pixels change (%d changed pixels, diff bbox %s)" % (button_changed, bb))
        hov_ink_button = ink_analysis(a, BUTTON_INTERIOR, tol=24)
        tog_ink_button = ink_analysis(b, BUTTON_INTERIOR, tol=24)
        hov_bbox = hov_ink_button["ink_bbox"]
        tog_bbox = tog_ink_button["ink_bbox"]
        info("toggled vs hover: whole-frame changed=%d bbox=%s inside_panel=%d button_changed=%d title_changed=%d outside_panel_changed=%d"
             % (n, bb, inside, button_changed, title_changed, outside))
        info("label ink components hover: count=%d pixels=%d bbox=%s -> toggled: count=%d pixels=%d bbox=%s"
             % (hov_ink_button["component_count"], hov_ink_button["ink_pixels"], hov_bbox, tog_ink_button["component_count"], tog_ink_button["ink_pixels"], tog_bbox))
        info("label ink hover bboxes: %s" % [c["bbox"] for c in hov_ink_button["components"]])
        info("label ink toggled bboxes: %s" % [c["bbox"] for c in tog_ink_button["components"]])
        check(tog_ink_button["component_count"] == hov_ink_button["component_count"] + 1,
              "toggled button label paints one more glyph component than hovered Toggle (%d -> %d)" % (hov_ink_button["component_count"], tog_ink_button["component_count"]))
        check(hov_bbox is not None and tog_bbox is not None and tog_bbox[2] > hov_bbox[2],
              "toggled label ink extends further right than Toggle (hover ink x1=%s, toggled ink x1=%s)" % (hov_bbox[2] if hov_bbox else None, tog_bbox[2] if tog_bbox else None))
        # The first N glyph components should be identical pixels (prefix
        # "Toggle"), with the extra component(s) only to the right of it.
        hov_comps = hov_ink_button["components"]
        tog_comps = tog_ink_button["components"]
        prefix_count = min(len(hov_comps), len(tog_comps))
        same_prefix = all(hov_comps[i]["bbox"] == tog_comps[i]["bbox"] and hov_comps[i]["pixels"] == tog_comps[i]["pixels"] for i in range(prefix_count))
        check(same_prefix and len(tog_comps) > len(hov_comps), "toggled label preserves the Toggle glyph component boxes/pixel counts as a prefix and adds %d component(s) on the right" % (len(tog_comps) - len(hov_comps)))
        input_analysis["toggled"] = {
            "frame": tog_f, "sha256": inp[tog_f]["sha256"],
            "vs_hover": {"changed": n, "bbox": bb, "inside_panel": inside, "outside_panel": outside, "title_changed": title_changed, "button_rect_changed": button_changed, "outside_button_in_panel_changed": outside_button_in_panel},
            "title_ink": ink_summary(ink_analysis(b, TITLE, tol=24)),
            "button_label_ink": ink_summary(tog_ink_button),
            "button_top_colors": top_colors(b, BUTTON, 10),
        }

    # Compare the toggled frame against the untouched static overlay at the
    # same actual simulation frame (both run lists include 79/80 by default),
    # isolating the complete visible toggle delta from the untouched sample
    # and leaving the animated stock battlefield outside the panel as a
    # same-frame control.
    if toggled_frames and frames("mod-static"):
        shared_toggled = [f for f in toggled_frames if f in frames("mod-static")]
        if shared_toggled:
            tog_f = shared_toggled[0]
            st_f = tog_f
            a = frames("mod-static")[st_f]["arr"]
            b = inp[tog_f]["arr"]
            m, n, bb = diff(a, b)
            inside = int((m & panel_mask).sum())
            outside = int((m & outside_panel).sum())
            title_changed = int((m & title_mask).sum())
            button_changed = int((m & button_mask).sum())
            info("static frame %d vs input toggled frame %d: changed=%d inside_panel=%d outside_panel=%d title_changed=%d button_changed=%d bbox=%s"
                 % (st_f, tog_f, n, inside, outside, title_changed, button_changed, bb))
            input_analysis["toggled_vs_static"] = {"static_frame": st_f, "toggled_frame": tog_f, "same_actual_frame": True, "changed": n, "inside_panel": inside, "outside_panel": outside, "title_changed": title_changed, "button_changed": button_changed, "bbox": bb}
            check(title_changed == 0, "toggled vs untouched static at frame %d: the title pixels are unchanged (%d changed)" % (tog_f, title_changed))
            check(inside > 0 and button_changed == inside,
                  "toggled vs untouched static at frame %d: all %d changed pixels inside the panel lie in the declared button rect %s; diff bbox %s; %d pixels differ outside the panel (probe-run stock animation)" % (tog_f, inside, list(BUTTON), bb, outside))
        else:
            info("no shared actual toggled frame between mod-static %s and mod-input %s; toggled-vs-static same-frame check skipped"
                 % (sorted(frames("mod-static")), sorted(toggled_frames)))

# Overlay persistence: the untouched static overlay's panel pixels must be
# identical at every captured frame while the animated battlefield outside
# the opaque panel changes.
ms_frames = sorted(frames("mod-static"))
if len(ms_frames) >= 2:
    ef = ms_frames[0]
    lf = ms_frames[-1]
    a = frames("mod-static")[ef]["arr"]
    b = frames("mod-static")[lf]["arr"]
    m, n, bb = diff(a, b)
    panel_diff = int((m & panel_mask).sum())
    outside_diff = int((m & outside_panel).sum())
    info("static overlay persistence f%d vs f%d: whole-frame changed=%d inside_panel_changed=%d outside_panel_changed=%d"
         % (ef, lf, n, panel_diff, outside_diff))
    check(panel_diff == 0, "untouched static overlay: panel pixels at actual frame %d are identical to frame %d (%d changed inside the opaque panel; %d stock pixels outside differ)" % (lf, ef, panel_diff, outside_diff))
    all_same = all(int((diff(frames("mod-static")[f]["arr"], a)[0] & panel_mask).sum()) == 0 for f in ms_frames[1:])
    check(all_same, "untouched static overlay: panel pixels are identical across every captured frame %s" % ms_frames)
    results["static_overlay_persistence"] = {"frames": ms_frames, "whole_changed_first_last": n, "inside_panel_changed_first_last": panel_diff, "outside_panel_changed_first_last": outside_diff}

results["input_analysis"] = input_analysis

# ---------------------------------------------------------------- previews
chosen = []
if CONTROL and MOD_STATIC:
    chosen.append(("control_f%d" % base_frame, frames("control")[base_frame]["arr"]))
    chosen.append(("mod_static_f%d" % base_frame, mod["arr"]))
    if MOD_INPUT:
        inp = frames("mod-input")
        preview_phases = set()
        for f in sorted(inp):
            if f < HOVER_FRAME:
                phase, name = "initial", "mod_input_initial_f%d" % f
            elif HOVER_FRAME <= f < CLICK_FRAME:
                phase, name = "hover", "mod_input_hover_f%d" % f
            elif f > CLICK_FRAME + 1:
                phase, name = "toggled", "mod_input_toggled_f%d" % f
            else:
                continue
            if phase in preview_phases:
                continue
            preview_phases.add(phase)
            chosen.append((name, inp[f]["arr"]))
try:
    preview_files = save_previews(manifest, chosen)
    results["preview_files"] = preview_files
    info("previews written: %s" % ", ".join(preview_files))
except Exception as exc:
    info("preview generation failed (non-evidence): %s" % exc)

out_json = Path(manifest["outDir"]) / "analysis" / "pixel_analysis.json"
out_json.write_text(json.dumps(results, indent=2), encoding="utf-8")
if FAILS:
    print("PIXEL ANALYSIS RESULT: FAIL (%d failed checks)" % len(FAILS))
    for f in FAILS:
        print("  FAILED: " + f)
    sys.exit(1)
print("PIXEL ANALYSIS RESULT: PASS (all independent pixel checks passed)")
sys.exit(0)
'@
    $pyPath = Join-Path $analysisDir 'analyze_pixels.py'
    Write-TextFile $pyPath $pythonSource
    Write-Output '--- independent pixel analysis (reads only PPM bytes + declared geometry) ---'
    $savedEap = $ErrorActionPreference
    $ErrorActionPreference = 'Continue'
    try {
        $pixelOutput = & $Python $pyPath $manifestPath 2>&1
        $pyExit = $LASTEXITCODE
    } finally { $ErrorActionPreference = $savedEap }
    $pixelText = (@($pixelOutput) | ForEach-Object { [string]$_ }) -join "`n"
    Write-Output $pixelText
    Write-TextFile (Join-Path $analysisDir 'pixel_analysis.txt') ($pixelText + "`n")
    if ($pyExit -ne 0) { throw "independent pixel analysis failed (exit $pyExit); see $analysisDir\pixel_analysis.txt" }
    $pixelJson = [IO.File]::ReadAllText((Join-Path $analysisDir 'pixel_analysis.json')) | ConvertFrom-Json
    $finalSummary['pixelAnalysis'] = $pixelJson
    $finalSummary['pixelVerdict'] = 'PASS'
    $finalSummary['finished'] = (Get-Date).ToString('o')
    $finalSummary['status'] = 'PASS'
    Write-Output "RESULT: PASS real-client UI overlay PIXEL E2E (ticks=$Ticks, staticFrames=$($staticList -join ','), inputFrames=$($inputList -join ','), realPpmCapture=true, independentPixelAnalysis=true, noCua=true)"
}
finally {
    foreach ($name in $envNames) { [Environment]::SetEnvironmentVariable($name, $savedEnv[$name], 'Process') }
    if ($null -eq $finalSummary['finished']) { $finalSummary['finished'] = (Get-Date).ToString('o') }
    if ($null -eq $finalSummary['status']) { $finalSummary['status'] = 'FAIL' }
    if (Test-Path -LiteralPath $OutDir) {
        $summaryPath = Join-Path $OutDir 'summary.json'
        try { Write-TextFile $summaryPath ($finalSummary | ConvertTo-Json -Depth 16) } catch { }
    }
}

#requires -Version 5.1
<#
.SYNOPSIS
  Round 62 ui-input-r62: real OS window-message pointer/keyboard input, extended
  cases and lifecycle against the hidden, muted -SPAWN -NOAUDIO VERA20k client
  with the C# UI overlay (NativeAOT and CoreCLR packs).

.DESCRIPTION
  Every GUI launch in this script is exactly `vera20k.exe -SPAWN -NOAUDIO` in its
  own private working directory, with VERA20K_SPAWN_HIDDEN_WINDOW=1,
  VERA20K_SPAWN_LEAVE_AT_FRAME=180 and VERA20K_UI_OVERLAY_TRACE=1.  RUST_LOG,
  all OREO_* overrides and every VERA20K_UI_PROBE_* synthetic-driver variable
  are cleared before each launch and asserted absent, so the only pointer and
  keyboard input reaching the overlay comes from real Win32 window messages.

  Input provenance (no CUA, no foreground activation, no global desktop input):
    * client-ui-os-input-helper.ps1 (root) discovers the client's own window by
      PID (EnumWindows/GetWindowThreadProcessId) and calls PostMessageW with
      ordinary WM_MOUSEMOVE / WM_LBUTTONDOWN / WM_LBUTTONUP / WM_KEYDOWN /
      WM_KEYUP messages aimed at that hidden HWND only;
    * no SendInput / keybd_event / mouse_event / SetCursorPos /
      SetForegroundWindow / SetActiveWindow / SetFocus is imported by the helper
      (the script audits the helper's DllImport names); the foreground HWND is
      sampled before and after input and must be unchanged;
    * messages are injected on the trace timeline: the script waits for the
      client's own shared log lines between steps.

  Cases (each a fresh launch):
    control-nopack        stock client, no pack: OS mouse click causes zero
                          extension/overlay trace; clean bounded exit
    mouse-nativeaot       hover at toggle centre (96,125), left down/up,
                          outside move+click at (10,10), hover back, second
                          click (toggle back), rapid double down/up pairs
    keyboard-nativeaot    real click establishes extension keyboard focus,
                          then real Tab, Shift+Tab (BackTab), Escape (releases
                          extension focus without pausing), Escape (stock pause
                          -> overlay cleared inactive), Escape (resume ->
                          overlay reactivated new generation)
    enter-shadow          Enter with no pointer focus opens in-game chat before
                          the overlay sees it (IME InGameChat, no ext Enter);
                          Escape closes chat, clean exit
    coreclr-ui            Pack.CoreClr.UiOverlay auto-discovered (backend 2):
                          OS hover/click -> Toggle->Toggled, applied/drawn,
                          then Tab and Escape clear focus; clean exit
    resolution-1600x900   explicit VERA.INI GameResolution=1600x900: hidden
                          client is 1600x900, overlay frame/screen is 1600x900,
                          OS click at client (96,125) hits the same toggle

  Optional -IncludeStockTabProbe adds an EXPLORATORY, non-clean run: initial Tab
  with no extension focus reaches stock input (not the overlay), opens a
  skirmish shell dialog, clears the overlay inactive and stalls the bounded
  leave, so the script stops only its own PID after observing that.  It is
  reported separately and is not part of the clean-exit PASS matrix.

  Optional -IncludeEnterFocusProbe (Round 63; expectation updated Round 64)
  adds an exploratory, clean-exit run reported under `exploratory`: a real OS
  pointer click first toggles Toggle->Toggled and sets ext keyboard focus
  serial=3, then a real OS Enter press/release is posted while that focus is
  held.  Since Round 64, Enter with ext focus held and chat not editing must
  be consumed by the overlay (`ui key key=Enter consumed=1 focus=3`,
  `ui click serial=3 key=Enter`), activating the focused button a second time
  (C# Toggled->Toggle clicks=2) with no in-game chat/IME opened, extension
  focus still held, and the overlay applied back at 21 instances.  The probe
  records the observed finding and FAILS honestly if Enter is still
  intercepted by chat or does not activate the button; Escape is sent by the
  harness only if stock chat did intercept Enter, so that run can still leave
  cleanly.  It is not part of the six-case matrix.

  The script writes only below -WorkDir / -EvidenceDir.  It never edits sources,
  never commits and is Windows PowerShell 5.1 compatible.

.EXAMPLE
  powershell.exe -NoProfile -ExecutionPolicy Bypass -File I:\vera\client-ui-os-input-e2e.ps1
#>
[CmdletBinding()]
param(
    [string]$WorkDir = '',
    [string]$EvidenceDir = '',
    [string]$ExePath = '',
    [string]$Ra2Dir = 'I:\Oreo-CnCNet-V2-Fix2-Full-Win64\Oreo\Game\Data',
    [int]$Ticks = 180,
    [int]$TimeoutSeconds = 150,
    [int]$StartupTimeoutSeconds = 100,
    [int]$ExclusiveWaitSeconds = 150,
    [string]$Resolution = '1600x900',
    [string]$Map = '',
    [switch]$SkipCoreClr,
    [switch]$SkipExtended,
    [switch]$IncludeStockTabProbe,
    [switch]$IncludeEnterFocusProbe
)

$ErrorActionPreference = 'Stop'
$RepoRoot = $PSScriptRoot
if ([string]::IsNullOrEmpty($RepoRoot)) { $RepoRoot = Split-Path -Parent $MyInvocation.MyCommand.Path }
if ([string]::IsNullOrEmpty($ExePath)) { $ExePath = Join-Path $RepoRoot 'Oreo\target\debug\vera20k.exe' }
if ([string]::IsNullOrEmpty($WorkDir)) { $WorkDir = Join-Path $RepoRoot 'artifacts\ui-input-r62\work' }
if ([string]::IsNullOrEmpty($EvidenceDir)) { $EvidenceDir = Join-Path $RepoRoot 'artifacts\ui-input-r62' }
if (-not [IO.Path]::IsPathRooted($WorkDir)) { $WorkDir = Join-Path (Get-Location).Path $WorkDir }
if (-not [IO.Path]::IsPathRooted($EvidenceDir)) { $EvidenceDir = Join-Path (Get-Location).Path $EvidenceDir }
$WorkDir = [IO.Path]::GetFullPath($WorkDir)
$EvidenceDir = [IO.Path]::GetFullPath($EvidenceDir)
if ($Ticks -ne 180) { throw "-Ticks must stay 180 for this evidence matrix (got $Ticks)" }
if ($Resolution -notmatch '^\d{3,4}x\d{3,4}$') { throw "-Resolution must look like 1600x900 (got '$Resolution')" }

$utf8 = New-Object System.Text.UTF8Encoding($false)
$helperPath = Join-Path $RepoRoot 'client-ui-os-input-helper.ps1'
if (-not (Test-Path -LiteralPath $helperPath)) { throw "missing Win32 helper: $helperPath" }
. $helperPath

# ---------------------------------------------------------------- constants
$envNames = @('VERA20K_SPAWN_HIDDEN_WINDOW', 'VERA20K_SPAWN_LEAVE_AT_FRAME', 'VERA20K_UI_OVERLAY_TRACE', 'RUST_LOG',
    'VERA20K_UI_PROBE_HOVER_AT_FRAME', 'VERA20K_UI_PROBE_CLICK_AT_FRAME',
    'VERA20K_UI_PROBE_HOVER_X', 'VERA20K_UI_PROBE_HOVER_Y', 'VERA20K_UI_PROBE_CLICK_X', 'VERA20K_UI_PROBE_CLICK_Y',
    'OREO_NATIVE_EXTENSIONS', 'OREO_NATIVE_EXTENSIONS_MANIFEST', 'OREO_NATIVE_EXTENSIONS_MODS_DIR', 'OREO_EXT_BACKEND',
    'OREO_CORECLR_PACK', 'OREO_CORECLR_RUNTIMECONFIG', 'OREO_HOSTFXR')
$probeEnvNames = @('VERA20K_UI_PROBE_HOVER_AT_FRAME', 'VERA20K_UI_PROBE_CLICK_AT_FRAME',
    'VERA20K_UI_PROBE_HOVER_X', 'VERA20K_UI_PROBE_HOVER_Y', 'VERA20K_UI_PROBE_CLICK_X', 'VERA20K_UI_PROBE_CLICK_Y')
$audioMarkers = @('AudioIndex: loaded', 'SFX output buffer:', 'Music track not found:')
$bannedApis = @('SendInput', 'keybd_event', 'mouse_event', 'SetCursorPos', 'SetForegroundWindow', 'SetActiveWindow',
    'SetFocus', 'SetWindowPos', 'ShowWindow', 'BringWindowToTop', 'SwitchToThisWindow', 'AttachThreadInput',
    'SetCapture', 'ReleaseCapture', 'SetWindowLongPtrW', 'SetWindowLongW', 'PostThreadMessageW', 'PostThreadMessage')

$specNative = @{
    Kind = 'nativeaot'
    OutputRel = 'extensions\samples\Pack.UiOverlay\bin\Release\net10.0\win-x64\publish'
    Dll = 'OreoPack.UiOverlay.dll'; ModName = 'UiOverlay'
    ManifestId = 'com.example.oreo-samples-ui-overlay'
    ManifestName = 'Oreo C# extension sample (Round 61 UI overlay, NativeAOT pack)'
    LoadedLine = 'loaded oreo-pack:OreoPack.UiOverlay 0.1.0 (abi 1.0, backend 1, components demo.ui.overlay@1.0.0#1)'
}
$specCoreClr = @{
    Kind = 'coreclr'
    OutputRel = 'extensions\samples\Pack.CoreClr.UiOverlay\bin\Release\net10.0'
    BridgeRel = 'ext-coreclr-bridge\target\release\oreo_coreclr_bridge.dll'
    Dll = 'OreoPack.CoreClr.UiOverlay.dll'; ModName = 'UiOverlay'
    ManifestId = 'com.example.oreo-samples-ui-overlay'
    ManifestName = 'Oreo C# extension sample (Round 61 UI overlay, CoreCLR pack)'
    LoadedLine = 'loaded oreo-pack:OreoPack.CoreClr.UiOverlay 0.1.0 (abi 1.0, backend 2, components demo.ui.overlay@1.0.0#1)'
}

# Deterministic trace grammars (message only, timestamp/target stripped).
$rxRegister = '^\[UI-OVERLAY\] register component=demo\.ui\.overlay version=1\.0\.0 schema=1 hook=frameend savefields=0 pure=1 trace=1$'
$rxState = '^\[UI-OVERLAY\] state pump=(?<pump>ready|idle) status=(?<status>\d+) generation=(?<gen>\d+) screenGen=(?<sgen>\d+) screen=(?<sw>\d+)x(?<sh>\d+) flags=(?<flags>\d+) active=(?<active>[01]) screenKnown=(?<known>[01]) nodes=(?<nodes>\d+) buttons=(?<buttons>\d+) toggle=(?<toggle>\w+) clicks=(?<clicks>\d+) frame=(?<frame>\d+)$'
$rxToggle = '^\[UI-OVERLAY\] toggle node=overlay\.toggle from=(?<from>Toggle|Toggled) to=(?<to>Toggle|Toggled) clicks=(?<clicks>\d+) generation=(?<gen>\d+) frame=(?<frame>\d+)$'
$rxTransition = '^\[UI-OVERLAY\] pump=(?<pump>ready|idle) status=(?<status>\d+) generation=(?<gen>\d+)$'
$rxApplied = '^ui overlay applied gen=(?<gen>\d+) applied=(?<applied>\d+) nodes=(?<nodes>\d+) runs=(?<runs>\d+) instances=(?<instances>\d+) frame=(?<fw>\d+)x(?<fh>\d+)$'
$rxDrawn = '^ui overlay drawn runs=(?<runs>\d+) instances=(?<instances>\d+)$'
$rxCleared = '^ui overlay cleared gen=(?<gen>\d+) reason=(?<reason>[A-Za-z0-9_-]+) nodes=(?<nodes>\d+)$'
$rxHoverEnter = '^ui pointer hover serial=(?<serial>\d+) enter=1 x=(?<x>-?\d+) y=(?<y>-?\d+)$'
$rxHoverLeave = '^ui pointer hover serial=(?<serial>\d+) enter=0 x=(?<x>-?\d+) y=(?<y>-?\d+)$'
$rxPress = '^ui pointer press serial=(?<serial>\d+) x=(?<x>-?\d+) y=(?<y>-?\d+)$'
$rxFocus = '^ui focus serial=(?<serial>3|none)$'
$rxClick = '^ui click serial=(?<serial>\d+)(?: x=(?<x>-?\d+) y=(?<y>-?\d+)| key=(?<key>Enter))$'
$rxKey = '^ui key key=(?<key>Tab|BackTab|Enter|Escape) consumed=1 focus=(?<focus>3|none)$'
$rxUiInput = '^ui (?:pointer|click|key|focus)\b'
$rxProbe = '^ui probe '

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

function Get-UiOverlayLines([string]$Log) {
    $out = @()
    foreach ($line in ($Log -split "\r?\n")) {
        $idx = $line.IndexOf('[UI-OVERLAY]')
        if ($idx -ge 0) { $out += $line.Substring($idx).TrimEnd() }
    }
    return $out
}
function Get-RustUiLines([string]$Log) {
    $out = @()
    foreach ($line in ($Log -split "\r?\n")) {
        $m = [regex]::Match($line, '\b(?:TRACE|DEBUG|INFO|WARN|ERROR)\s+oreo_ext_ui\]\s+(.*)$')
        if ($m.Success) { $out += $m.Groups[1].Value.TrimEnd() }
    }
    return $out
}
function Get-CsharpTargetLines([string]$Log) {
    $out = @()
    foreach ($line in ($Log -split "\r?\n")) {
        if ($line.IndexOf('[UI-OVERLAY]') -ge 0) {
            $m = [regex]::Match($line, '\b(?:TRACE|DEBUG|INFO|WARN|ERROR)\s+oreo_ext\]\s+(.*)$')
            if ($m.Success) { $out += $m.Groups[1].Value.TrimEnd() } else { $out += $line.TrimEnd() }
        }
    }
    return $out
}
# All lines of one trace target, message only.
function Get-TargetLines([string]$Log, [string]$Target) {
    $out = @()
    $pattern = '\b(?:TRACE|DEBUG|INFO|WARN|ERROR)\s+' + [regex]::Escape($Target) + '\]\s+(.*)$'
    foreach ($line in ($Log -split "\r?\n")) {
        $m = [regex]::Match($line, $pattern)
        if ($m.Success) { $out += $m.Groups[1].Value.TrimEnd() }
    }
    return $out
}
function Select-Trace([string[]]$Lines, [string]$Pattern) { return @($Lines | Where-Object { $_ -match $Pattern }) }

function Add-VeraEvent {
    param($Ctx, [string]$Kind, $Data)
    [void]$Ctx.Events.Add([ordered]@{ seq = $Ctx.Events.Count; tMs = [math]::Round($Ctx.Clock.Elapsed.TotalMilliseconds, 1); kind = $Kind; data = $Data })
}
function Add-VeraGate {
    param($Ctx, [string]$Name, $Gate)
    $lines = @($Gate.hits | ForEach-Object { $_.raw -replace '^\[[^\]]+\]\s+', '' } | Select-Object -Last 3)
    [void]$Ctx.Events.Add([ordered]@{ seq = $Ctx.Events.Count; tMs = [math]::Round($Ctx.Clock.Elapsed.TotalMilliseconds, 1); kind = 'trace-gate'; name = $Name; found = [bool]$Gate.found; count = [int]$Gate.count; waitedMs = $Gate.elapsedMs; lines = $lines })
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
            # Patterns may target either the raw log line (readiness lines) or
            # the message-only trace grammar (same text as the transcripts).
            if ($raw -match $Pattern -or $message -match $Pattern) { $hits += [pscustomobject]@{ index = $i; raw = $raw } }
        }
        if ($hits.Count -ge $Count) { return [pscustomobject]@{ found = $true; count = $hits.Count; elapsedMs = [math]::Round($sw.Elapsed.TotalMilliseconds, 1); hits = $hits } }
        if ($sw.ElapsedMilliseconds -ge $TimeoutMs) { return [pscustomobject]@{ found = $false; count = $hits.Count; elapsedMs = [math]::Round($sw.Elapsed.TotalMilliseconds, 1); hits = $hits } }
        Start-Sleep -Milliseconds 12
    }
}
# Post one key edge as down, optional hold, up; returns nothing (events recorded).
function Send-VeraKeyEdge {
    param($Ctx, [int]$VirtualKey, [int]$ScanCode = -1, [int]$HoldMs = 25, [switch]$Extended)
    $down = Send-VeraOsKeyMessage -Handle $Ctx.Handle -VirtualKey $VirtualKey -ScanCode $ScanCode -Action Down -Extended:$Extended
    Add-VeraEvent $Ctx 'post' $down
    if (-not $down.ok) { throw "PostMessage key-down failed vk=0x$('{0:X2}' -f $VirtualKey): win32=$($down.win32Error)" }
    Start-Sleep -Milliseconds $HoldMs
    $up = Send-VeraOsKeyMessage -Handle $Ctx.Handle -VirtualKey $VirtualKey -ScanCode $ScanCode -Action Up -Extended:$Extended
    Add-VeraEvent $Ctx 'post' $up
    if (-not $up.ok) { throw "PostMessage key-up failed vk=0x$('{0:X2}' -f $VirtualKey): win32=$($up.win32Error)" }
}

# ---------------------------------------------------------------- setup helpers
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

$script:spawnIni = @"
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
$script:configText = "[paths]`r`nra2_dir = `"$($Ra2Dir.Replace('\', '\\'))`"`r`nsettings_dir = `".`"`r`n"
$script:mapSource = $null
$script:CliDir = Join-Path $WorkDir 'cli'
$script:RunDir = Join-Path $WorkDir 'runs'

function Initialize-PlayerDir([string]$Dir, [string]$VeraIni) {
    New-Item -ItemType Directory -Force -Path $Dir | Out-Null
    Write-TextFile (Join-Path $Dir 'config.toml') $script:configText
    if ([string]::IsNullOrEmpty($VeraIni)) { $VeraIni = "[Intro]`r`nPlay=no`r`n[VERA]`r`nGameResolution=2560x1440`r`n" }
    Write-TextFile (Join-Path $Dir 'VERA.INI') $VeraIni
    Write-TextFile (Join-Path $Dir 'spawn.ini') $script:spawnIni
    Copy-Item -LiteralPath $script:mapSource -Destination (Join-Path $Dir 'spawnmap.map') -Force
}

function Install-NativeAotPack([string]$Dir) {
    $spec = $specNative
    $src = Join-Path $RepoRoot (Join-Path $spec.OutputRel $spec.Dll)
    if (-not (Test-Path -LiteralPath $src)) { throw "NativeAOT pack not found: $src (publish it first)" }
    $extDir = Join-Path $Dir ('Mods\' + $spec.ModName + '\extensions')
    New-Item -ItemType Directory -Force -Path $extDir | Out-Null
    $installed = Join-Path $extDir $spec.Dll
    Copy-Item -LiteralPath $src -Destination $installed -Force
    $packSha = Get-FileSha256 $installed
    $componentRows = @([ordered]@{ id = 'demo.ui.overlay'; version = '1.0.0'; schema = 1 })
    $manifest = [ordered]@{
        schema = 1; id = $spec.ManifestId; name = $spec.ManifestName; version = '0.1.0'
        components = $componentRows
        runtimes = @([ordered]@{ kind = 'nativeaot-pack'; path = $spec.Dll; components = $componentRows; sha256 = $packSha })
        trust = 'trusted'; permissions = @()
    }
    $manifestPath = Join-Path $extDir 'manifest.json'
    Write-TextFile $manifestPath ($manifest | ConvertTo-Json -Depth 8)
    return [pscustomobject]@{ Kind = 'nativeaot'; DllPath = $installed; DllSha256 = $packSha; ManifestPath = $manifestPath; ManifestSha256 = (Get-FileSha256 $manifestPath); BridgeSha256 = ''; HashEvidenceLines = @('manifest sha256 verified for Mods\' + $spec.ModName + '\extensions\' + $spec.Dll + ': ' + $packSha) }
}

function Install-CoreClrPack([string]$Dir) {
    $spec = $specCoreClr
    $packOutput = Join-Path $RepoRoot $spec.OutputRel
    $packSource = Join-Path $packOutput $spec.Dll
    $bridgeSrc = Join-Path $RepoRoot $spec.BridgeRel
    if (-not (Test-Path -LiteralPath $packSource)) { throw "CoreCLR pack not found: $packSource (build it first)" }
    if (-not (Test-Path -LiteralPath $bridgeSrc)) { throw "CoreCLR bridge not found: $bridgeSrc" }
    $extDir = Join-Path $Dir ('Mods\' + $spec.ModName + '\extensions')
    $bridgeDst = Join-Path $extDir 'bridge\oreo_coreclr_bridge.dll'
    $packsDir = Join-Path $extDir 'packs\ui-overlay'
    New-Item -ItemType Directory -Force -Path (Split-Path -Parent $bridgeDst) | Out-Null
    New-Item -ItemType Directory -Force -Path $packsDir | Out-Null
    Copy-Item -LiteralPath $bridgeSrc -Destination $bridgeDst -Force
    Get-ChildItem -LiteralPath $packOutput -File | ForEach-Object { Copy-Item -LiteralPath $_.FullName -Destination (Join-Path $packsDir $_.Name) -Force }
    $installed = Join-Path $packsDir $spec.Dll
    $packSha = Get-FileSha256 $installed
    $bridgeSha = Get-FileSha256 $bridgeDst
    $componentRows = @([ordered]@{ id = 'demo.ui.overlay'; version = '1.0.0'; schema = 1 })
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
    $prefix = 'Mods\' + $spec.ModName + '\extensions\'
    $hashLines = @(
        ('manifest sha256 verified for ' + $prefix + 'bridge/oreo_coreclr_bridge.dll: ' + $bridgeSha),
        ('manifest sha256 verified for ' + $prefix + 'packs/ui-overlay/' + $spec.Dll + ': ' + $packSha),
        ('manifest hashes verified for ' + $prefix + 'bridge/oreo_coreclr_bridge.dll: 2 artifact(s) (bridge + all packs)')
    )
    return [pscustomobject]@{
        Kind = 'coreclr'; DllPath = $installed; DllSha256 = $packSha; ManifestPath = $manifestPath; ManifestSha256 = (Get-FileSha256 $manifestPath); BridgeSha256 = $bridgeSha; BridgePath = $bridgeDst
        RuntimeConfigPath = (Join-Path $packsDir 'OreoPack.CoreClr.UiOverlay.runtimeconfig.json'); DepsPath = (Join-Path $packsDir 'OreoPack.CoreClr.UiOverlay.deps.json'); HashEvidenceLines = $hashLines
    }
}

# ---------------------------------------------------------------- client run
function Invoke-OsRun {
    param([string]$Label, [string]$Dir, [scriptblock]$Injector, [switch]$AbortIfStillRunning, [string]$ReadyPattern = '^.*\] ui overlay drawn runs=4 instances=21$')
    Clear-AllNamedEnv
    [Environment]::SetEnvironmentVariable('VERA20K_SPAWN_HIDDEN_WINDOW', '1', 'Process')
    [Environment]::SetEnvironmentVariable('VERA20K_SPAWN_LEAVE_AT_FRAME', [string]$Ticks, 'Process')
    [Environment]::SetEnvironmentVariable('VERA20K_UI_OVERLAY_TRACE', '1', 'Process')
    $probeLeft = @($probeEnvNames | Where-Object { $null -ne [Environment]::GetEnvironmentVariable($_, 'Process') })
    if ($probeLeft.Count -ne 0) { throw "[$Label] synthetic probe envs unexpectedly present: $($probeLeft -join ', ')" }
    # VERA20k allows one external -SPAWN session at a time. Other agents may
    # be running their own muted clients; wait for a quiet gap instead of
    # colliding, and never touch any process we did not start.
    $exclusiveSw = [Diagnostics.Stopwatch]::StartNew()
    $quietSince = $null
    while ($exclusiveSw.Elapsed.TotalSeconds -lt $ExclusiveWaitSeconds) {
        $others = @(Get-Process -Name 'vera20k' -ErrorAction SilentlyContinue)
        if ($others.Count -eq 0) {
            if ($null -eq $quietSince) { $quietSince = Get-Date }
            if (((Get-Date) - $quietSince).TotalMilliseconds -ge 1200) { break }
        } else { $quietSince = $null }
        Start-Sleep -Milliseconds 200
    }
    $exclusiveWaitMs = [math]::Round($exclusiveSw.Elapsed.TotalMilliseconds, 1)
    if ($exclusiveWaitMs -gt 50) { Write-Output "[$Label] waited $([math]::Round($exclusiveWaitMs / 1000, 1))s for exclusive -SPAWN window" }
    $psi = New-Object System.Diagnostics.ProcessStartInfo
    $psi.FileName = $ExePath; $psi.Arguments = '-SPAWN -NOAUDIO'; $psi.WorkingDirectory = $Dir
    $psi.UseShellExecute = $false; $psi.RedirectStandardOutput = $true; $psi.RedirectStandardError = $true; $psi.CreateNoWindow = $true
    $sw = [Diagnostics.Stopwatch]::StartNew()
    $proc = [System.Diagnostics.Process]::Start($psi)
    $procId = $proc.Id
    $outTask = $proc.StandardOutput.ReadToEndAsync(); $errTask = $proc.StandardError.ReadToEndAsync()
    $logPath = Join-Path $Dir 'logs\ra2.log'
    $run = [ordered]@{
        label = $Label; pid = $procId; startedLocal = (Get-Date).ToString('o'); arguments = '-SPAWN -NOAUDIO'; workingDirectory = $Dir
        exclusiveWaitMs = $exclusiveWaitMs
        hiddenEnv = 'VERA20K_SPAWN_HIDDEN_WINDOW=1'; leaveAtFrameEnv = "VERA20K_SPAWN_LEAVE_AT_FRAME=$Ticks"; traceEnv = 'VERA20K_UI_OVERLAY_TRACE=1'
        probeEnvAbsent = $true; probeEnvNamesChecked = $probeEnvNames
    }
    $events = New-Object System.Collections.ArrayList
    $failure = $null
    $cmdLine = $null; $cmdSource = 'unavailable'
    try {
        # Observe the actual OS command line while the process is alive.
        for ($attempt = 0; $attempt -lt 30 -and [string]::IsNullOrEmpty($cmdLine); $attempt++) {
            try {
                $ci = Get-CimInstance -ClassName Win32_Process -Filter ('ProcessId=' + $procId) -ErrorAction Stop
                if ($null -ne $ci -and -not [string]::IsNullOrEmpty([string]$ci.CommandLine)) { $cmdLine = [string]$ci.CommandLine; $cmdSource = 'Win32_Process.CommandLine' }
            } catch { }
            if ([string]::IsNullOrEmpty($cmdLine)) {
                $proc.Refresh(); if ($proc.HasExited) { break }
                Start-Sleep -Milliseconds 60
            }
        }
        # Locate our own client's hidden top-level window by PID.
        $win = $null; $allWindows = @()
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
        if ($null -eq $win) { throw "[$Label] client window was not found for PID $procId (exited=$($proc.HasExited))" }
        $run['window'] = $win
        $run['windowsSeen'] = @($allWindows)
        $run['windowAppearedMs'] = [math]::Round($sw.Elapsed.TotalMilliseconds, 1)
        # Wait until the client is ready for the case: mod runs wait for the
        # first real overlay apply+draw; the stock control waits for its first
        # in-match render frame instead (it has no overlay trace by design).
        $readyGate = Wait-VeraLogRegex -Path $logPath -Pattern $ReadyPattern -Count 1 -TimeoutMs ($StartupTimeoutSeconds * 1000)
        if (-not $readyGate.found) { throw "[$Label] readiness pattern '$ReadyPattern' was not logged within ${StartupTimeoutSeconds}s" }
        $run['readyPattern'] = $ReadyPattern
        $run['readyMs'] = [math]::Round($sw.Elapsed.TotalMilliseconds, 1)
        $run['overlayDrawnMs'] = $run['readyMs']
        $run['pumpDiagnostic'] = Test-VeraOsPumpResponsive -Handle ([long]$win.handleValue) -TimeoutMs 2000
        if (-not $run['pumpDiagnostic'].ok) { throw "[$Label] client pump did not answer WM_NULL diagnostic" }
        $run['windowAtInput'] = Get-VeraOsWindowInfo -Handle ([long]$win.handleValue)
        $run['foregroundBefore'] = (Get-VeraOsPointerState).foregroundHandle
        $run['cursorSampleBefore'] = Get-VeraOsPointerState
        $ctx = @{ Handle = [long]$win.handleValue; LogPath = $logPath; Dir = $Dir; Label = $Label; Events = $events; Clock = $sw; Window = $win; Resolution = $Resolution }
        & $Injector $ctx
        $run['foregroundAfter'] = (Get-VeraOsPointerState).foregroundHandle
        $run['cursorSampleAfter'] = Get-VeraOsPointerState
        $run['windowAfterInput'] = Get-VeraOsWindowInfo -Handle ([long]$win.handleValue)
    } catch {
        $failure = $_.Exception.Message
    }
    $forcedStop = $false
    try {
        if ($null -eq $failure) {
            if ($AbortIfStillRunning) {
                # Exploratory stock probe only: give the stalled client a short
                # grace period, then stop ONLY the PID this run started.
                Start-Sleep -Milliseconds 1200
                $proc.Refresh()
                if (-not $proc.HasExited) {
                    try { Stop-Process -Id $procId -Force -ErrorAction SilentlyContinue } catch { }
                    $forcedStop = $true
                }
            } else {
                $remaining = [Math]::Max(1000, $TimeoutSeconds * 1000 - [int]$sw.ElapsedMilliseconds)
                if (-not $proc.WaitForExit($remaining)) { $failure = "[$Label] real client did not exit within $TimeoutSeconds s" }
            }
        }
        if ($null -ne $failure) { try { if (-not $proc.HasExited) { Stop-Process -Id $procId -Force -ErrorAction SilentlyContinue } } catch { } }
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
    $outPath = Join-Path $script:RunDir ($Label + '.stdout.txt')
    $errPath = Join-Path $script:RunDir ($Label + '.stderr.txt')
    Write-TextFile $outPath $stdout; Write-TextFile $errPath $stderr
    $run['exited'] = $exited; $run['exitCode'] = $exitCode; $run['forcedStop'] = $forcedStop
    $run['elapsedSeconds'] = [math]::Round($sw.Elapsed.TotalSeconds, 1); $run['timedOut'] = ($null -eq $failure -and -not $exited)
    $run['observedCommandLine'] = $cmdLine; $run['commandLineSource'] = $cmdSource
    $run['stdoutPath'] = $outPath; $run['stderrPath'] = $errPath; $run['stdoutBytes'] = $stdout.Length; $run['stderrBytes'] = $stderr.Length
    $run['foregroundUnchanged'] = ($run['foregroundBefore'] -eq $run['foregroundAfter'])
    $run['events'] = @($events)
    if ($null -eq $cmdLine) { $cmdLine = (Quote-Arg $ExePath) + ' -SPAWN -NOAUDIO'; $cmdSource = 'unavailable'; $run['observedCommandLine'] = $cmdLine; $run['commandLineSource'] = $cmdSource }
    # Keep Run as an ordered dictionary: Windows PowerShell 5.1 does not
    # support string indexing on PSCustomObject, and the case code reads the
    # per-run observations by key. Dot access and ConvertTo-Json work too.
    $result = [pscustomobject]@{ Run = $run; Stdout = $stdout; Stderr = $stderr; Failure = $failure }
    return $result
}

function Read-OsEvidence {
    param($RunResult)
    $run = $RunResult.Run; $label = $run.label; $dir = $run.workingDirectory
    Write-Output ("[{0}] pid={1} exited={2} exit_code={3} elapsed={4}s cmd=[{5}] source={6}" -f $label, $run.pid, $run.exited, $run.exitCode, $run.elapsedSeconds, $run.observedCommandLine, $run.commandLineSource)
    if ($null -ne $RunResult.Failure) { throw "[$label] $($RunResult.Failure)" }
    if (-not $run.exited) { throw "[$label] real client did not exit within $TimeoutSeconds s and was stopped" }
    if ($run.forcedStop) { throw "[$label] client was force-stopped; a clean bounded exit is required for this case" }
    if ($run.exitCode -ne 0) { throw "[$label] real client exit code $($run.exitCode) (expected 0)" }
    if ($run.commandLineSource -ne 'Win32_Process.CommandLine') { throw "[$label] could not observe the real OS command line (source=$($run.commandLineSource))" }
    if ($run.observedCommandLine -notmatch '(?i)(^|\s)-SPAWN(\s|$)') { throw "[$label] observed client command line lacks -SPAWN: $($run.observedCommandLine)" }
    if ($run.observedCommandLine -notmatch '(?i)(^|\s)-NOAUDIO(\s|$)') { throw "[$label] observed client command line lacks -NOAUDIO: $($run.observedCommandLine)" }
    if ($run.observedCommandLine -match '(?i)(^|\s)-NOSOUND(\s|$)') { throw "[$label] unexpected -NOSOUND in observed command line" }
    $logPath = Join-Path $dir 'logs\ra2.log'
    if (-not (Test-Path -LiteralPath $logPath)) { throw "[$label] missing client log $logPath" }
    $log = [IO.File]::ReadAllText($logPath)
    $combined = $log + "`n" + $RunResult.Stderr + "`n" + $RunResult.Stdout
    foreach ($audioMarker in $audioMarkers) {
        if ($combined.Contains($audioMarker)) { throw "[$label] audio output was initialized during muted run: $audioMarker" }
    }
    $forbidden = @(
        @{ Pattern = '(?im)panicked at|thread ''[^'']+'' panicked'; What = 'Rust panic' },
        @{ Pattern = '(?im)ERROR\s+oreo_ext(?:_ui)?\b'; What = 'oreo_ext error log' },
        @{ Pattern = '(?im)Validation Error|wgpu[^\r\n]{0,120}validation error|wgpu_core::[^\r\n]*[Vv]alidation'; What = 'wgpu validation error' }
    )
    foreach ($rule in $forbidden) {
        $hit = [regex]::Match($combined, $rule.Pattern)
        if ($hit.Success) { throw "[$label] forbidden $($rule.What) in client log: $($hit.Value)" }
    }
    Assert-Contains $log 'GPU initialized:' "[$label] client log"
    Assert-Contains $log 'CnCNet offline skirmish:' "[$label] client log"
    Assert-Contains $log 'VERA20k shut down cleanly' "[$label] client log"
    $resultPath = Join-Path $dir 'spawn_result.json'
    if (-not (Test-Path -LiteralPath $resultPath)) { throw "[$label] missing spawn_result.json" }
    $spawnResult = [IO.File]::ReadAllText($resultPath) | ConvertFrom-Json
    if ([string]$spawnResult.result -ne 'quit' -or [int]$spawnResult.frames -ne $Ticks) { throw "[$label] bounded run did not complete: result=$($spawnResult.result) frames=$($spawnResult.frames)" }
    $replayDir = Join-Path $dir 'replays'
    $replay = Get-ChildItem -LiteralPath $replayDir -Filter 'replay_tick*.json' | Sort-Object LastWriteTime -Descending | Select-Object -First 1
    if ($null -eq $replay) { throw "[$label] no diagnostic replay written" }
    $raw = [IO.File]::ReadAllText($replay.FullName)
    $ending = [regex]::Match($raw, '"ending"\s*:\s*\{\s*"state_hash"\s*:\s*(\d+)')
    if (-not $ending.Success) { throw "[$label] replay has no numeric ending.state_hash" }
    $tickMatches = [regex]::Matches($raw, '"tick"\s*:\s*(\d+)')
    if ($tickMatches.Count -lt 1) { throw "[$label] replay has no ticks" }
    $lastTick = [int]$tickMatches[$tickMatches.Count - 1].Groups[1].Value
    if ($lastTick -ne $Ticks) { throw "[$label] replay last tick $lastTick differs from $Ticks" }
    $norm = [regex]::Replace($raw, '"(initial_hash|state_hash)"\s*:\s*\d+', '"$1":0')
    return [pscustomobject]@{
        Label = $label; Log = $log; LogPath = $logPath; LogBytes = ([IO.FileInfo]$logPath).Length; Result = $spawnResult
        ExitCode = $run.exitCode; ReplayPath = $replay.FullName; ReplayName = $replay.Name; ReplayBytes = $replay.Length; ReplaySha256 = Get-FileSha256 $replay.FullName
        NormalizedReplaySha256 = Get-TextSha256 $norm; FinalStateHash = [string]$ending.Groups[1].Value; LastTick = $lastTick
        Csharp = @(Get-CsharpTargetLines $log); Rust = @(Get-TargetLines $log 'oreo_ext_ui'); Ext = @(Get-TargetLines $log 'oreo_ext')
        Stderr = $RunResult.Stderr; Stdout = $RunResult.Stdout; Run = $run
    }
}

function Assert-MutedAndClean($RunResult) {
    $run = $RunResult.Run; $label = $run.label
    if ($null -ne $RunResult.Failure) { throw "[$label] $($RunResult.Failure)" }
    if (-not $run.exited) { throw "[$label] did not exit" }
    if ($run.forcedStop) { throw "[$label] forced stop" }
    if ($run.exitCode -ne 0) { throw "[$label] exit code $($run.exitCode)" }
    $combined = '' 
    $logPath = Join-Path $run.workingDirectory 'logs\ra2.log'
    if (Test-Path -LiteralPath $logPath) { $combined += [IO.File]::ReadAllText($logPath) }
    $combined += "`n" + $RunResult.Stderr + "`n" + $RunResult.Stdout
    foreach ($m in $audioMarkers) { if ($combined.Contains($m)) { throw "[$label] audio marker present: $m" } }
}
# Write a per-case transcript (dispatch log + trace lines) under EvidenceDir\transcripts.
function Write-CaseTranscript([string]$Name, $RunResult, $Evidence, $Extra) {
    $dir = Join-Path $EvidenceDir 'transcripts'
    New-Item -ItemType Directory -Force -Path $dir | Out-Null
    $runDoc = $null; $failDoc = $null
    if ($null -ne $RunResult) { $runDoc = $RunResult.Run; $failDoc = $RunResult.Failure }
    $doc = [ordered]@{ case = $Name; run = $runDoc; failure = $failDoc }
    if ($null -ne $Evidence) {
        $doc['spawnResult'] = $Evidence.Result
        $doc['replay'] = [ordered]@{ name = $Evidence.ReplayName; bytes = $Evidence.ReplayBytes; sha256 = $Evidence.ReplaySha256; normalizedSha256 = $Evidence.NormalizedReplaySha256; finalStateHash = $Evidence.FinalStateHash; lastTick = $Evidence.LastTick }
        $doc['logPath'] = $Evidence.LogPath; $doc['logBytes'] = $Evidence.LogBytes
        $doc['csharpUiOverlayLines'] = @($Evidence.Csharp); $doc['rustOreoExtUiLines'] = @($Evidence.Rust); $doc['rustOreoExtLines'] = @($Evidence.Ext)
    }
    if ($null -ne $Extra) { foreach ($k in $Extra.Keys) { $doc[$k] = $Extra[$k] } }
    $path = Join-Path $dir ($Name + '.json')
    Write-TextFile $path ($doc | ConvertTo-Json -Depth 12)
    if ($null -ne $Evidence -and (Test-Path -LiteralPath $Evidence.LogPath)) {
        $logDir = Join-Path $EvidenceDir 'logs'; New-Item -ItemType Directory -Force -Path $logDir | Out-Null
        Copy-Item -LiteralPath $Evidence.LogPath -Destination (Join-Path $logDir ($Name + '.ra2.log')) -Force
    }
    return $path
}

function Get-InstanceCount([string]$line) { return [int]([regex]::Match($line, 'instances=(\d+)').Groups[1].Value) }
function Get-Gen([string]$line) { return [int]([regex]::Match($line, 'gen=(\d+)').Groups[1].Value) }

# ================================================================ main
$finalSummary = [ordered]@{
    round = 'Night Sprint Round 62'; task = 'ui-input-r62 real OS window-message input, extended cases, lifecycle, CoreCLR UI pack real-client E2E'
    started = (Get-Date).ToString('o'); ticks = $Ticks; evidenceLevel = [ordered]@{
        input = 'real Win32 window messages: PostMessageW(WM_MOUSEMOVE/WM_LBUTTONDOWN/WM_LBUTTONUP/WM_KEYDOWN/WM_KEYUP) to the hidden client HWND discovered by PID; no CUA/global input/probe env'
        trace = 'client-own logs: oreo_ext_ui host input/hover/press/focus/key/click/apply/draw/clear + oreo_ext [UI-OVERLAY] C# lines'
        simulation = 'spawn_result.json + diagnostic replay + --replay-verify cross-checks'
        pixel = 'not measured by this task (see ui-capture-r62 / artifacts/ui-pixel-r62)'
    }; cases = @(); exploratory = @(); replayVerify = [ordered]@{}; checks = @()
}
$exitCode = 0
$failures = 0
try {
    if (-not (Test-Path -LiteralPath $ExePath)) { throw "real client executable not found: $ExePath" }
    if (-not (Test-Path -LiteralPath (Join-Path $Ra2Dir 'ra2md.mix'))) { throw "retail Data directory not found or missing ra2md.mix: $Ra2Dir" }
    $ExePath = (Resolve-Path -LiteralPath $ExePath).Path
    $Ra2Dir = (Resolve-Path -LiteralPath $Ra2Dir).Path
    $exeInfo = Get-Item -LiteralPath $ExePath
    $exeSha = Get-FileSha256 $ExePath
    # Static audit of the helper's P/Invoke imports: only targeted window-message
    # and read-only query APIs may be imported.
    $helperText = [IO.File]::ReadAllText($helperPath)
    $imports = @([regex]::Matches($helperText, 'static extern\s+[A-Za-z0-9_<>\[\]]+\s+([A-Za-z0-9_]+)\s*\(') | ForEach-Object { $_.Groups[1].Value } | Sort-Object -Unique)
    $entryPoints = @([regex]::Matches($helperText, 'EntryPoint\s*=\s*"([^"]+)"') | ForEach-Object { $_.Groups[1].Value })
    $allImports = @($imports + $entryPoints | Sort-Object -Unique)
    $bannedFound = @($allImports | Where-Object { $bannedApis -contains $_ })
    if ($bannedFound.Count -ne 0) { throw "helper imports banned global-input/activation API(s): $($bannedFound -join ', ')" }
    if ($allImports -notcontains 'PostMessageW') { throw 'helper does not import PostMessageW' }
    if ($allImports -notcontains 'SendMessageTimeoutW') { throw 'helper does not import SendMessageTimeoutW' }
    $finalSummary['exePath'] = $ExePath; $finalSummary['exeBytes'] = $exeInfo.Length; $finalSummary['exeMtime'] = $exeInfo.LastWriteTime.ToString('o'); $finalSummary['exeSha256'] = $exeSha
    $finalSummary['helper'] = [ordered]@{ path = $helperPath; sha256 = (Get-FileSha256 $helperPath); importedApis = @($allImports); bannedApisChecked = $bannedApis; bannedFound = @(); usesSendInput = $false; usesSetForegroundWindow = $false }
    Write-Output '== R62 ui-input-r62: real OS window-message input E2E for the C# UI overlay =='
    Write-Output ("client: {0} bytes={1} mtime={2} sha256={3}" -f $ExePath, $exeInfo.Length, $exeInfo.LastWriteTime.ToString('o'), $exeSha)
    Write-Output ("helper imports: {0}" -f ($allImports -join ', '))

    # Output / work directories.
    foreach ($d in @($WorkDir, $EvidenceDir, $script:CliDir, $script:RunDir)) { New-Item -ItemType Directory -Force -Path $d | Out-Null }
    $ownedCases = @('control-nopack', 'mouse-nativeaot', 'keyboard-nativeaot', 'enter-shadow', 'enter-focus-probe', 'coreclr-ui', 'resolution-' + $Resolution, 'stock-tab-probe', 'mapgen')
    foreach ($name in $ownedCases) { $p = Join-Path $WorkDir $name; if (Test-Path -LiteralPath $p) { Remove-Item -LiteralPath $p -Recurse -Force } }
    $mapGenDir = Join-Path $WorkDir 'mapgen'; New-Item -ItemType Directory -Force -Path $mapGenDir | Out-Null

    # Pack source hashes.
    $nativeSource = Join-Path $RepoRoot (Join-Path $specNative.OutputRel $specNative.Dll)
    $coreClrSource = Join-Path $RepoRoot (Join-Path $specCoreClr.OutputRel $specCoreClr.Dll)
    $bridgeSource = Join-Path $RepoRoot $specCoreClr.BridgeRel
    $finalSummary['packSources'] = [ordered]@{
        nativeAot = [ordered]@{ path = $nativeSource; exists = (Test-Path -LiteralPath $nativeSource); bytes = $(if (Test-Path -LiteralPath $nativeSource) { (Get-Item -LiteralPath $nativeSource).Length } else { 0 }); mtime = $(if (Test-Path -LiteralPath $nativeSource) { (Get-Item -LiteralPath $nativeSource).LastWriteTime.ToString('o') } else { '' }); sha256 = $(if (Test-Path -LiteralPath $nativeSource) { Get-FileSha256 $nativeSource } else { '' }) }
        coreClr = [ordered]@{ path = $coreClrSource; exists = (Test-Path -LiteralPath $coreClrSource); bytes = $(if (Test-Path -LiteralPath $coreClrSource) { (Get-Item -LiteralPath $coreClrSource).Length } else { 0 }); mtime = $(if (Test-Path -LiteralPath $coreClrSource) { (Get-Item -LiteralPath $coreClrSource).LastWriteTime.ToString('o') } else { '' }); sha256 = $(if (Test-Path -LiteralPath $coreClrSource) { Get-FileSha256 $coreClrSource } else { '' }) }
        coreClrBridge = [ordered]@{ path = $bridgeSource; exists = (Test-Path -LiteralPath $bridgeSource); bytes = $(if (Test-Path -LiteralPath $bridgeSource) { (Get-Item -LiteralPath $bridgeSource).Length } else { 0 }); mtime = $(if (Test-Path -LiteralPath $bridgeSource) { (Get-Item -LiteralPath $bridgeSource).LastWriteTime.ToString('o') } else { '' }); sha256 = $(if (Test-Path -LiteralPath $bridgeSource) { Get-FileSha256 $bridgeSource } else { '' }) }
    }
    $hostfxrCandidates = @(Get-ChildItem -LiteralPath 'C:\Program Files\dotnet\host\fxr' -Directory -ErrorAction SilentlyContinue | ForEach-Object { Join-Path $_.FullName 'hostfxr.dll' } | Where-Object { Test-Path -LiteralPath $_ })
    $finalSummary['hostfxr'] = [ordered]@{ discovered = $hostfxrCandidates; note = 'CoreCLR bridge locates hostfxr under DOTNET_ROOT or C:\Program Files\dotnet\host\fxr (latest version); runtimeconfig/deps are installed beside the pack' }

    # ---- map (same deterministic CLI generation as R61) ----
    Write-Output '--- map ---'
    if (-not [string]::IsNullOrEmpty($Map)) {
        if (-not (Test-Path -LiteralPath $Map)) { throw "-Map file not found: $Map" }
        $script:mapSource = (Resolve-Path -LiteralPath $Map).Path
        Write-Output "using caller map: $($script:mapSource)"
    } else {
        Write-TextFile (Join-Path $mapGenDir 'config.toml') $script:configText
        Write-TextFile (Join-Path $mapGenDir 'input.sed') "[RandomMap]`r`nWidth=0`r`nHeight=0`r`nNumPlayers=2`r`nSeed=4242`r`nMapType=1`r`nTheater=0`r`nVeraFair=yes`r`n"
        $mapOut = Join-Path $WorkDir 'generated-spawnmap.yrm'
        if (Test-Path -LiteralPath $mapOut) { Remove-Item -LiteralPath $mapOut -Force }
        Clear-AllNamedEnv
        $gen = Invoke-ClientCli 'generate-map' @('--generate-map', '--sed', (Join-Path $mapGenDir 'input.sed'), '--output', $mapOut, '--no-mod') $mapGenDir
        if ($gen.ExitCode -ne 0) { throw "--generate-map failed ($($gen.ExitCode)): $($gen.Stderr)" }
        if (-not (Test-Path -LiteralPath $mapOut)) { throw '--generate-map wrote no file' }
        $script:mapSource = $mapOut
        Write-Output "generated map: $mapOut bytes=$((Get-Item -LiteralPath $mapOut).Length) sha256=$(Get-FileSha256 $mapOut)"
    }
    $finalSummary['mapSha256'] = Get-FileSha256 $script:mapSource
    $finalSummary['mapBytes'] = (Get-Item -LiteralPath $script:mapSource).Length

    # ============================================================ case: control-nopack
    $entry = [ordered]@{ id = 'control-nopack'; kind = 'stock-control'; ok = $false }
    $finalSummary.cases += $entry
    $rr = $null
    try {
        $dir = Join-Path $WorkDir 'control-nopack'; Initialize-PlayerDir $dir
        $rr = Invoke-OsRun -Label 'control-nopack' -Dir $dir -ReadyPattern '\] Frame [12]: \d+ render passes' -Injector {
            param($ctx)
            $h = $ctx.Handle; $log = $ctx.LogPath
            $m = Send-VeraOsMouseMessage -Handle $h -Action Move -X 96 -Y 125 -Buttons None; Add-VeraEvent $ctx 'post' $m; if (-not $m.ok) { throw 'control mouse move post failed' }
            Start-Sleep -Milliseconds 120
            $d = Send-VeraOsMouseMessage -Handle $h -Action LeftDown -X 96 -Y 125 -Buttons Left; Add-VeraEvent $ctx 'post' $d; if (-not $d.ok) { throw 'control mouse down post failed' }
            $u = Send-VeraOsMouseMessage -Handle $h -Action LeftUp -X 96 -Y 125 -Buttons None; Add-VeraEvent $ctx 'post' $u; if (-not $u.ok) { throw 'control mouse up post failed' }
            Start-Sleep -Milliseconds 250
            $m2 = Send-VeraOsMouseMessage -Handle $h -Action Move -X 300 -Y 300 -Buttons None; Add-VeraEvent $ctx 'post' $m2
            Start-Sleep -Milliseconds 150
        }
        $ev = Read-OsEvidence $rr
        if ($ev.Log -match 'oreo_ext|loaded oreo-pack|\[UI-OVERLAY\]|ui overlay (applied|drawn|cleared)') { throw 'control log unexpectedly mentions extension loading/UI overlay' }
        if ($ev.Csharp.Count -ne 0 -or $ev.Rust.Count -ne 0 -or $ev.Ext.Count -ne 0) { throw 'control log has extension trace lines without a pack' }
        $entry.ok = $true
        $entry.detail = 'stock client, no pack: observed OS cmdline -SPAWN -NOAUDIO; foreground unchanged; zero oreo_ext/oreo_ext_ui/[UI-OVERLAY] lines after real OS mouse move/down/up; clean quit at frame 180; audio markers absent'
        $entry.run = [ordered]@{ pid = $rr.Run.pid; exitCode = $ev.ExitCode; frames = [int]$ev.Result.frames; finalStateHash = $ev.FinalStateHash; replaySha256 = $ev.ReplaySha256; normalizedReplaySha256 = $ev.NormalizedReplaySha256; logBytes = $ev.LogBytes; window = $rr.Run['window']; foregroundBefore = $rr.Run['foregroundBefore']; foregroundAfter = $rr.Run['foregroundAfter']; foregroundUnchanged = $rr.Run['foregroundUnchanged']; cursorBefore = $rr.Run['cursorSampleBefore']; cursorAfter = $rr.Run['cursorSampleAfter'] }
        Write-Output "PASS control-nopack: exit=0 frames=180 foreground unchanged; zero extension/overlay trace after real OS mouse at (96,125)"
        $null = Write-CaseTranscript 'control-nopack' $rr $ev @{ assertion = $entry.detail }
    } catch { $failures++; $entry.error = $_.Exception.Message; Write-Output "FAIL control-nopack: $($entry.error)"; $null = Write-CaseTranscript 'control-nopack' $rr $null @{ error = $entry.error } }

    # ============================================================ case: mouse-nativeaot
    $entry = [ordered]@{ id = 'mouse-nativeaot'; kind = 'os-mouse'; ok = $false }
    $finalSummary.cases += $entry
    $rr = $null
    try {
        $dir = Join-Path $WorkDir 'mouse-nativeaot'; Initialize-PlayerDir $dir
        $pack = Install-NativeAotPack $dir
        $rr = Invoke-OsRun -Label 'mouse-nativeaot' -Dir $dir -Injector {
            param($ctx)
            $h = $ctx.Handle; $log = $ctx.LogPath
            # 1) real WM_MOUSEMOVE to toggle centre -> hover enter serial 3
            $m = Send-VeraOsMouseMessage -Handle $h -Action Move -X 96 -Y 125 -Buttons None; Add-VeraEvent $ctx 'post' $m; if (-not $m.ok) { throw 'hover move post failed' }
            $g = Wait-VeraLogRegex -Path $log -Pattern $script:rxHoverEnter -Count 1 -TimeoutMs 8000; Add-VeraGate $ctx 'hover-enter-center' $g; if (-not $g.found) { throw 'no ui pointer hover enter=1 after WM_MOUSEMOVE(96,125)' }
            # 2) left down / left up -> press, focus, click, C# Toggle->Toggled, applied 22, drawn 22
            $d = Send-VeraOsMouseMessage -Handle $h -Action LeftDown -X 96 -Y 125 -Buttons Left; Add-VeraEvent $ctx 'post' $d; if (-not $d.ok) { throw 'left down post failed' }
            $u = Send-VeraOsMouseMessage -Handle $h -Action LeftUp -X 96 -Y 125 -Buttons None; Add-VeraEvent $ctx 'post' $u; if (-not $u.ok) { throw 'left up post failed' }
            $g = Wait-VeraLogRegex -Path $log -Pattern $script:rxClick -Count 1 -TimeoutMs 8000; Add-VeraGate $ctx 'click-1' $g; if (-not $g.found) { throw 'no ui click for first left down/up' }
            $g = Wait-VeraLogRegex -Path $log -Pattern '^ui overlay applied gen=1 applied=1 nodes=3 runs=4 instances=22 frame=2560x1440$' -Count 1 -TimeoutMs 8000; Add-VeraGate $ctx 'applied-toggled-22' $g; if (-not $g.found) { throw 'no applied instances=22 after first toggle' }
            $g = Wait-VeraLogRegex -Path $log -Pattern $script:rxToggle -Count 1 -TimeoutMs 8000; Add-VeraGate $ctx 'toggle-1' $g; if (-not $g.found) { throw 'no C# toggle line for first click' }
            # 3) outside move + click at (10,10): hover leaves serial 3, no overlay click/press
            $m = Send-VeraOsMouseMessage -Handle $h -Action Move -X 10 -Y 10 -Buttons None; Add-VeraEvent $ctx 'post' $m; if (-not $m.ok) { throw 'outside move post failed' }
            $g = Wait-VeraLogRegex -Path $log -Pattern $script:rxHoverLeave -Count 1 -TimeoutMs 8000; Add-VeraGate $ctx 'hover-leave-outside' $g; if (-not $g.found) { throw 'no hover enter=0 after moving outside toggle' }
            $d = Send-VeraOsMouseMessage -Handle $h -Action LeftDown -X 10 -Y 10 -Buttons Left; Add-VeraEvent $ctx 'post' $d; if (-not $d.ok) { throw 'outside down post failed' }
            $u = Send-VeraOsMouseMessage -Handle $h -Action LeftUp -X 10 -Y 10 -Buttons None; Add-VeraEvent $ctx 'post' $u; if (-not $u.ok) { throw 'outside up post failed' }
            Start-Sleep -Milliseconds 140
            $nowUi = @(Get-TargetLines ([string](Read-VeraOsSharedText -Path $log)) 'oreo_ext_ui')
            $clicksNow = @(Select-Trace $nowUi $script:rxClick)
            Add-VeraEvent $ctx 'observe' @{ afterOutsideClick = $true; extClickLines = $clicksNow.Count }
            if (@($clicksNow | Where-Object { $_ -match '^ui click serial=3 x=' }).Count -ne 1) { throw 'outside click produced an unexpected overlay click' }
            # 4) hover back to toggle centre, second click -> Toggled->Toggle, applied/drawn back to 21 instances
            $m = Send-VeraOsMouseMessage -Handle $h -Action Move -X 96 -Y 125 -Buttons None; Add-VeraEvent $ctx 'post' $m; if (-not $m.ok) { throw 'hover-back move post failed' }
            $g = Wait-VeraLogRegex -Path $log -Pattern $script:rxHoverEnter -Count 2 -TimeoutMs 8000; Add-VeraGate $ctx 'hover-enter-again' $g; if (-not $g.found) { throw 'no second hover enter=1 after moving back' }
            $d = Send-VeraOsMouseMessage -Handle $h -Action LeftDown -X 96 -Y 125 -Buttons Left; Add-VeraEvent $ctx 'post' $d; if (-not $d.ok) { throw 'second down post failed' }
            $u = Send-VeraOsMouseMessage -Handle $h -Action LeftUp -X 96 -Y 125 -Buttons None; Add-VeraEvent $ctx 'post' $u; if (-not $u.ok) { throw 'second up post failed' }
            $g = Wait-VeraLogRegex -Path $log -Pattern $script:rxToggle -Count 2 -TimeoutMs 8000; Add-VeraGate $ctx 'toggle-2' $g; if (-not $g.found) { throw 'no second C# toggle line' }
            $g = Wait-VeraLogRegex -Path $log -Pattern '^ui overlay applied gen=1 applied=1 nodes=3 runs=4 instances=21 frame=2560x1440$' -Count 2 -TimeoutMs 8000; Add-VeraGate $ctx 'applied-back-21' $g; if (-not $g.found) { throw 'no applied instances=21 after second toggle' }
            # 5) rapid double click: two consecutive down/up pairs at the toggle centre
            foreach ($i in 1..2) {
                $d = Send-VeraOsMouseMessage -Handle $h -Action LeftDown -X 96 -Y 125 -Buttons Left; Add-VeraEvent $ctx 'post' $d; if (-not $d.ok) { throw "rapid down $i post failed" }
                $u = Send-VeraOsMouseMessage -Handle $h -Action LeftUp -X 96 -Y 125 -Buttons None; Add-VeraEvent $ctx 'post' $u; if (-not $u.ok) { throw "rapid up $i post failed" }
            }
            $g = Wait-VeraLogRegex -Path $log -Pattern $script:rxToggle -Count 4 -TimeoutMs 9000; Add-VeraGate $ctx 'toggle-3-4-rapid' $g; if (-not $g.found) { throw "rapid double click did not produce two further C# toggle lines (got $($g.count))" }
            Start-Sleep -Milliseconds 260
            $lines = @(Read-VeraOsSharedLogLines -Path $log)
            Add-VeraEvent $ctx 'observe' @{ afterRapidDouble = $true; extClicks = @(Select-Trace $lines $script:rxClick).Count; csharpToggles = @(Select-Trace $lines $script:rxToggle).Count; extApplied = @(Select-Trace $lines $script:rxApplied); extDrawn = @(Select-Trace $lines $script:rxDrawn) }
        }
        $ev = Read-OsEvidence $rr
        $run = $rr.Run
        $w = $run['windowAtInput']
        Assert-True (-not $w.visible) 'mouse run: client window unexpectedly visible'
        Assert-True ($w.clientWidth -eq 2560 -and $w.clientHeight -eq 1440) "mouse run: unexpected client size $($w.clientWidth)x$($w.clientHeight)"
        Assert-Contains $ev.Log 'manifest sha256 verified for Mods\UiOverlay\extensions\OreoPack.UiOverlay.dll: ' 'mouse run log'
        Assert-Contains $ev.Log ('manifest sha256 verified for Mods\UiOverlay\extensions\OreoPack.UiOverlay.dll: ' + $pack.DllSha256) 'mouse run log (installed pack sha)'
        Assert-Contains $ev.Log $specNative.LoadedLine 'mouse run log'
        Assert-True (@($ev.Csharp | Where-Object { $_ -match $rxRegister }).Count -eq 1) 'mouse run: C# register count != 1'
        $toggles = @($ev.Csharp | Where-Object { $_ -match $rxToggle })
        Assert-True ($toggles.Count -eq 4) "mouse run: expected 4 C# toggle lines, got $($toggles.Count)"
        $expected = @(@('Toggle', 'Toggled', '1'), @('Toggled', 'Toggle', '2'), @('Toggle', 'Toggled', '3'), @('Toggled', 'Toggle', '4'))
        for ($i = 0; $i -lt 4; $i++) {
            $null = $toggles[$i] -match $rxToggle
            Assert-True ($Matches['from'] -eq $expected[$i][0] -and $Matches['to'] -eq $expected[$i][1] -and $Matches['clicks'] -eq $expected[$i][2]) "mouse run: toggle line $($i + 1) unexpected: $($toggles[$i])"
        }
        $clicks = @($ev.Rust | Where-Object { $_ -match $rxClick })
        Assert-True ($clicks.Count -eq 4) "mouse run: expected 4 real-pointer ui click lines, got $($clicks.Count)"
        foreach ($c in $clicks) { Assert-True ($c -eq 'ui click serial=3 x=96 y=125') "mouse run: unexpected click line '$c'" }
        $hoversEnter = @($ev.Rust | Where-Object { $_ -match $rxHoverEnter })
        Assert-True ($hoversEnter.Count -eq 2) "mouse run: expected 2 hover enter lines, got $($hoversEnter.Count)"
        Assert-True (@($hoversEnter | Where-Object { $_ -eq 'ui pointer hover serial=3 enter=1 x=96 y=125' }).Count -eq 2) 'mouse run: hover enter lines are not serial=3 at (96,125)'
        $hoversLeave = @($ev.Rust | Where-Object { $_ -match $rxHoverLeave })
        Assert-True ($hoversLeave.Count -eq 1 -and $hoversLeave[0] -eq 'ui pointer hover serial=3 enter=0 x=10 y=10') "mouse run: unexpected hover leave lines: $($hoversLeave -join ' | ')"
        Assert-True ($ev.Rust -contains 'ui pointer press serial=3 x=96 y=125') 'mouse run: missing pointer press serial=3'
        Assert-True ($ev.Rust -contains 'ui focus serial=3') 'mouse run: missing ui focus serial=3'
        $presses = @($ev.Rust | Where-Object { $_ -match '^ui pointer press' })
        Assert-True ($presses.Count -eq 4) "mouse run: expected exactly 4 ext presses (click 1, click 2, two rapid clicks; outside press must not reach the overlay), got $($presses.Count)"
        Assert-True (@($presses | Where-Object { $_ -eq 'ui pointer press serial=3 x=96 y=125' }).Count -eq 4) 'mouse run: unexpected pointer press line'
        Assert-True (@($ev.Rust | Where-Object { $_ -match $rxProbe }).Count -eq 0) 'mouse run: synthetic ui probe lines unexpectedly present'
        $applied = @($ev.Rust | Where-Object { $_ -match $rxApplied })
        $drawn = @($ev.Rust | Where-Object { $_ -match $rxDrawn })
        Assert-True ($applied.Count -ge 3) "mouse run: expected >=3 applied lines, got $($applied.Count)"
        Assert-True ($applied[0] -eq 'ui overlay applied gen=1 applied=1 nodes=3 runs=4 instances=21 frame=2560x1440') "mouse run: first applied unexpected: $($applied[0])"
        Assert-True ($applied[1] -eq 'ui overlay applied gen=1 applied=1 nodes=3 runs=4 instances=22 frame=2560x1440') "mouse run: second applied unexpected: $($applied[1])"
        Assert-True ($applied -contains 'ui overlay applied gen=1 applied=1 nodes=3 runs=4 instances=21 frame=2560x1440') 'mouse run: no re-apply back to 21 instances'
        $instancesApplied = @($applied | ForEach-Object { Get-InstanceCount $_ })
        $instancesDrawn = @($drawn | ForEach-Object { Get-InstanceCount $_ })
        Assert-True ($instancesDrawn -contains 22) 'mouse run: toggled picture instances=22 never drawn'
        Assert-True ($instancesDrawn -contains 21) 'mouse run: original picture instances=21 never drawn'
        $lastDrawn = $drawn[$drawn.Count - 1]
        $lastApplied = $applied[$applied.Count - 1]
        Assert-True ((Get-InstanceCount $lastDrawn) -eq (Get-InstanceCount $lastApplied)) "mouse run: last drawn '$lastDrawn' does not match last applied '$lastApplied'"
        $cleared = @($ev.Rust | Where-Object { $_ -match $rxCleared })
        Assert-True ($cleared.Count -eq 1 -and $cleared[0] -match '^ui overlay cleared gen=2 reason=inactive nodes=0$') "mouse run: expected one inactive clear at gen=2, got: $($cleared -join ' | ')"
        $entry.ok = $true
        $entry.detail = 'real OS messages: WM_MOUSEMOVE(96,125) -> hover enter serial3; WM_LBUTTONDOWN/UP -> press/focus/click serial3 -> C# Toggle->Toggled clicks=1 -> applied instances=22 -> drawn 22; outside move/click (10,10) -> hover leave, no ext press/click/toggle; move back + second click -> Toggled->Toggle clicks=2 -> applied/drawn 21; rapid two down/up pairs -> clicks 3 (Toggle->Toggled) and 4 (Toggled->Toggle); clean quit frame 180; foreground unchanged; no probe envs'
        $entry.run = [ordered]@{ pid = $run.pid; exitCode = $ev.ExitCode; frames = [int]$ev.Result.frames; finalStateHash = $ev.FinalStateHash; replaySha256 = $ev.ReplaySha256; normalizedReplaySha256 = $ev.NormalizedReplaySha256; logBytes = $ev.LogBytes; window = $w; foregroundBefore = $run['foregroundBefore']; foregroundAfter = $run['foregroundAfter']; foregroundUnchanged = $run['foregroundUnchanged']; cursorBefore = $run['cursorSampleBefore']; cursorAfter = $run['cursorSampleAfter']; pumpDiagnostic = $run['pumpDiagnostic']; events = $run['events']; toggles = @($toggles); extApplied = @($applied); extDrawn = @($drawn); extCleared = @($cleared) }
        $entry.trace = [ordered]@{ csharpSha256 = (Get-TextSha256 ($ev.Csharp -join "`n")); rustSha256 = (Get-TextSha256 ($ev.Rust -join "`n")); csharpLines = $ev.Csharp.Count; rustLines = $ev.Rust.Count }
        $finalSummary['nativeMouseFinalStateHash'] = $ev.FinalStateHash
        Write-Output "PASS mouse-nativeaot: pid=$($run.pid) exit=0 frames=180; hover(96,125)->press/focus/click->C# 4 toggles Toggle<->Toggled->applied/drawn 21<->22; outside click ignored; clean exit"
        foreach ($t in $toggles) { Write-Output ("  CSHARP " + $t) }
        foreach ($ln in $ev.Rust) { Write-Output ("  RUST   " + $ln) }
        $null = Write-CaseTranscript 'mouse-nativeaot' $rr $ev @{ assertion = $entry.detail; pack = $pack; trace = $entry.trace }
    } catch { $failures++; $entry.error = $_.Exception.Message; Write-Output "FAIL mouse-nativeaot: $($entry.error)"; $extra = @{ error = $entry.error }; if ($null -ne $rr) { $extra['events'] = $rr.Run['events'] }; $null = Write-CaseTranscript 'mouse-nativeaot' $rr $null $extra }

    # ============================================================ case: keyboard-nativeaot
    $entry = [ordered]@{ id = 'keyboard-nativeaot'; kind = 'os-keyboard-lifecycle'; ok = $false }
    $finalSummary.cases += $entry
    $rr = $null
    try {
        $dir = Join-Path $WorkDir 'keyboard-nativeaot'; Initialize-PlayerDir $dir
        $pack = Install-NativeAotPack $dir
        $rr = Invoke-OsRun -Label 'keyboard-nativeaot' -Dir $dir -Injector {
            param($ctx)
            $h = $ctx.Handle; $log = $ctx.LogPath
            # Pointer press on focusable Toggle enters extension keyboard mode + focus serial 3, and clicks (Toggle->Toggled).
            $m = Send-VeraOsMouseMessage -Handle $h -Action Move -X 96 -Y 125 -Buttons None; Add-VeraEvent $ctx 'post' $m; if (-not $m.ok) { throw 'kbd hover move post failed' }
            $g = Wait-VeraLogRegex -Path $log -Pattern $script:rxHoverEnter -Count 1 -TimeoutMs 8000; Add-VeraGate $ctx 'hover-enter-center' $g; if (-not $g.found) { throw 'kbd: no hover enter' }
            $d = Send-VeraOsMouseMessage -Handle $h -Action LeftDown -X 96 -Y 125 -Buttons Left; Add-VeraEvent $ctx 'post' $d; if (-not $d.ok) { throw 'kbd down post failed' }
            $u = Send-VeraOsMouseMessage -Handle $h -Action LeftUp -X 96 -Y 125 -Buttons None; Add-VeraEvent $ctx 'post' $u; if (-not $u.ok) { throw 'kbd up post failed' }
            $g = Wait-VeraLogRegex -Path $log -Pattern $script:rxFocus -Count 1 -TimeoutMs 8000; Add-VeraGate $ctx 'focus-3-after-click' $g; if (-not $g.found) { throw 'kbd: no ui focus serial=3 after click' }
            $g = Wait-VeraLogRegex -Path $log -Pattern '^ui overlay applied gen=1 applied=1 nodes=3 runs=4 instances=22 frame=2560x1440$' -Count 1 -TimeoutMs 8000; Add-VeraGate $ctx 'applied-toggled-22' $g; if (-not $g.found) { throw 'kbd: no applied instances=22 after focus click' }
            # Real Tab press/release while extension keyboard focus is held.
            Send-VeraKeyEdge $ctx -VirtualKey 0x09 -ScanCode 0x0F -HoldMs 30
            $g = Wait-VeraLogRegex -Path $log -Pattern '^ui key key=Tab consumed=1 focus=3$' -Count 1 -TimeoutMs 8000; Add-VeraGate $ctx 'key-tab' $g; if (-not $g.found) { throw 'kbd: real Tab was not consumed by overlay (no ui key key=Tab consumed=1 focus=3)' }
            Start-Sleep -Milliseconds 90
            # Real Shift down + Tab + Tab up + Shift up -> BackTab.
            $sd = Send-VeraOsKeyMessage -Handle $h -VirtualKey 0x10 -ScanCode 0x2A -Action Down; Add-VeraEvent $ctx 'post' $sd; if (-not $sd.ok) { throw 'Shift down post failed' }
            Start-Sleep -Milliseconds 35
            $td = Send-VeraOsKeyMessage -Handle $h -VirtualKey 0x09 -ScanCode 0x0F -Action Down; Add-VeraEvent $ctx 'post' $td; if (-not $td.ok) { throw 'Shift+Tab down post failed' }
            Start-Sleep -Milliseconds 30
            $tu = Send-VeraOsKeyMessage -Handle $h -VirtualKey 0x09 -ScanCode 0x0F -Action Up; Add-VeraEvent $ctx 'post' $tu; if (-not $tu.ok) { throw 'Shift+Tab up post failed' }
            Start-Sleep -Milliseconds 30
            $su = Send-VeraOsKeyMessage -Handle $h -VirtualKey 0x10 -ScanCode 0x2A -Action Up; Add-VeraEvent $ctx 'post' $su; if (-not $su.ok) { throw 'Shift up post failed' }
            $g = Wait-VeraLogRegex -Path $log -Pattern '^ui key key=BackTab consumed=1 focus=3$' -Count 1 -TimeoutMs 8000; Add-VeraGate $ctx 'key-shift-tab-backtab' $g; if (-not $g.found) { throw 'kbd: real Shift+Tab was not consumed as BackTab' }
            Start-Sleep -Milliseconds 100
            # Escape #1: extension focus held -> overlay consumes it, clears focus, does NOT pause.
            Send-VeraKeyEdge $ctx -VirtualKey 0x1B -ScanCode 0x01 -HoldMs 30
            $g = Wait-VeraLogRegex -Path $log -Pattern '^ui key key=Escape consumed=1 focus=none$' -Count 1 -TimeoutMs 8000; Add-VeraGate $ctx 'key-escape-clears-focus' $g; if (-not $g.found) { throw 'kbd: Escape with ext focus active was not consumed' }
            $g = Wait-VeraLogRegex -Path $log -Pattern '^ui focus serial=none$' -Count 1 -TimeoutMs 8000; Add-VeraGate $ctx 'focus-none-after-escape' $g; if (-not $g.found) { throw 'kbd: Escape did not log ui focus serial=none' }
            Start-Sleep -Milliseconds 220
            $midText = [string](Read-VeraOsSharedText -Path $log)
            $midUi = @(Get-TargetLines $midText 'oreo_ext_ui')
            $midCleared = @(Select-Trace $midUi $script:rxCleared)
            Add-VeraEvent $ctx 'observe' @{ afterExtEscape = $true; clearedLines = $midCleared; rustInput = @(Select-Trace $midUi $script:rxUiInput); applied = @(Select-Trace $midUi $script:rxApplied) }
            if ($midCleared.Count -ne 0) { throw "kbd: Escape consumed by overlay unexpectedly paused/cleared the overlay: $($midCleared -join ' | ')" }
            # Escape #2: no extension focus now -> stock pause menu opens; overlay goes inactive.
            # Native pause menu (B5 offline) has no Escape-resume: InGameMenuState::Menu.on_escape() == Menu
            # ("Resume is an explicit button action"). Resume is the lower-right button above SIDE3:
            # rect (width-147, side3.y-25, 125, 25). At 2560x1440 allied shell geometry (native fixture
            # in_game_shell_geometry.json: side2.y=227, side2.h=50, side3.h=26 => side3.y=227+23*50=1377)
            # that is (2413,1352)-(2538,1377), centre (2475,1364).
            Send-VeraKeyEdge $ctx -VirtualKey 0x1B -ScanCode 0x01 -HoldMs 30
            $g = Wait-VeraLogRegex -Path $log -Pattern $script:rxCleared -Count 1 -TimeoutMs 8000; Add-VeraGate $ctx 'stock-escape-pause-clears-overlay' $g; if (-not $g.found) { throw 'kbd: second Escape did not clear the overlay (pause not observed)' }
            Start-Sleep -Milliseconds 220
            $pauseText = [string](Read-VeraOsSharedText -Path $log)
            $pauseUi = @(Get-TargetLines $pauseText 'oreo_ext_ui')
            $midPause = $pauseUi
            Add-VeraEvent $ctx 'observe' @{ paused = $true; clearedLines = @(Select-Trace $midPause $script:rxCleared); extInputDuringPause = @(Select-Trace $midPause $script:rxUiInput | Select-Object -Last 5) }
            # Real OS mouse click on the pause menu's explicit Resume button: window physical pixels (2475,1364).
            $rm = Send-VeraOsMouseMessage -Handle $h -Action Move -X 2475 -Y 1364 -Buttons None; Add-VeraEvent $ctx 'post' $rm; if (-not $rm.ok) { throw 'Resume hover move post failed' }
            Start-Sleep -Milliseconds 110
            $rd = Send-VeraOsMouseMessage -Handle $h -Action LeftDown -X 2475 -Y 1364 -Buttons Left; Add-VeraEvent $ctx 'post' $rd; if (-not $rd.ok) { throw 'Resume down post failed' }
            Start-Sleep -Milliseconds 45
            $ru = Send-VeraOsMouseMessage -Handle $h -Action LeftUp -X 2475 -Y 1364 -Buttons None; Add-VeraEvent $ctx 'post' $ru; if (-not $ru.ok) { throw 'Resume up post failed' }
            # Resume closes the modal and the overlay reactivates on a new generation.
            $g = Wait-VeraLogRegex -Path $log -Pattern '^ui overlay applied gen=3 applied=1 nodes=3 runs=4 instances=21 frame=2560x1440$' -Count 1 -TimeoutMs 10000; Add-VeraGate $ctx 'resume-button-reactivate-gen3' $g; if (-not $g.found) { throw 'kbd: real mouse click on pause Resume button did not reactivate overlay at gen=3' }
            Start-Sleep -Milliseconds 260
            $lines = @(Read-VeraOsSharedLogLines -Path $log)
            Add-VeraEvent $ctx 'observe' @{ afterResume = $true; csharpUiLines = @(Get-CsharpTargetLines (([string](Read-VeraOsSharedText -Path $log)))); rustUiLines = @(Get-TargetLines (([string](Read-VeraOsSharedText -Path $log))) 'oreo_ext_ui') }
        }
        $ev = Read-OsEvidence $rr
        $run = $rr.Run
        $w = $run['windowAtInput']
        Assert-True (-not $w.visible) 'keyboard run: client window unexpectedly visible'
        Assert-Contains $ev.Log ('manifest sha256 verified for Mods\UiOverlay\extensions\OreoPack.UiOverlay.dll: ' + $pack.DllSha256) 'keyboard run log (installed pack sha)'
        Assert-Contains $ev.Log $specNative.LoadedLine 'keyboard run log'
        $keys = @($ev.Rust | Where-Object { $_ -match $rxKey })
        Assert-True ($keys.Count -eq 3) "keyboard run: expected 3 ext ui key lines (Tab, BackTab, ext Escape; stock pause/resume Escapes must not reach ext key_edge), got $($keys.Count): $($keys -join ' | ')"
        Assert-True ($keys[0] -eq 'ui key key=Tab consumed=1 focus=3') "keyboard run: key[0] '$($keys[0])'"
        Assert-True ($keys[1] -eq 'ui key key=BackTab consumed=1 focus=3') "keyboard run: key[1] '$($keys[1])'"
        # Extension Escape (focus release) logs key Escape focus=none; stock Escapes (pause open and resume) must NOT log ui key.
        $extEsc = @($keys | Where-Object { $_ -eq 'ui key key=Escape consumed=1 focus=none' })
        Assert-True ($extEsc.Count -eq 1) "keyboard run: expected exactly one ext-consumed Escape, got $($extEsc.Count)"
        # Ordering: Tab, BackTab, ext-Escape are consecutive in the ext trace (no stock key consumed line in between).
        Assert-True ($keys[2] -eq 'ui key key=Escape consumed=1 focus=none') "keyboard run: key[2] '$($keys[2])'"
        $focusNone = @($ev.Rust | Where-Object { $_ -eq 'ui focus serial=none' })
        Assert-True ($focusNone.Count -eq 1) "keyboard run: expected exactly one ui focus serial=none (ext Escape), got $($focusNone.Count)"
        $focus3 = @($ev.Rust | Where-Object { $_ -eq 'ui focus serial=3' })
        Assert-True ($focus3.Count -eq 1) 'keyboard run: expected exactly one ui focus serial=3 (pointer click)'
        $cleared = @($ev.Rust | Where-Object { $_ -match $rxCleared })
        Assert-True ($cleared.Count -eq 2) "keyboard run: expected 2 inactive clears (stock pause gen=2, bounded leave gen=4), got $($cleared.Count): $($cleared -join ' | ')"
        Assert-True ($cleared[0] -eq 'ui overlay cleared gen=2 reason=inactive nodes=0') "keyboard run: pause clear unexpected: $($cleared[0])"
        Assert-True ($cleared[1] -eq 'ui overlay cleared gen=4 reason=inactive nodes=0') "keyboard run: final leave clear unexpected: $($cleared[1])"
        $applied = @($ev.Rust | Where-Object { $_ -match $rxApplied })
        Assert-True ($applied.Count -eq 3) "keyboard run: expected 3 applied lines (gen1 21, gen1 22, gen3 21), got $($applied.Count): $($applied -join ' | ')"
        Assert-True ($applied[0] -eq 'ui overlay applied gen=1 applied=1 nodes=3 runs=4 instances=21 frame=2560x1440') "keyboard run: applied[0] '$($applied[0])'"
        Assert-True ($applied[1] -eq 'ui overlay applied gen=1 applied=1 nodes=3 runs=4 instances=22 frame=2560x1440') "keyboard run: applied[1] '$($applied[1])'"
        Assert-True ($applied[2] -eq 'ui overlay applied gen=3 applied=1 nodes=3 runs=4 instances=21 frame=2560x1440') "keyboard run: applied[2] '$($applied[2])'"
        $states = @($ev.Csharp | Where-Object { $_ -match $rxState })
        # The sample emits a state line on the first frame and on each host
        # generation change; while the overlay is inactive (paused) it has no
        # state line of its own. Expected: gen=1 active, then gen=3 active.
        Assert-True ($states.Count -ge 2) "keyboard run: expected >=2 C# state lines (gen1 active, gen3 reactivated), got $($states.Count)"
        $stateGens = @($states | ForEach-Object { $null = $_ -match $rxState; [int]$Matches['gen'] })
        Assert-True ($stateGens -contains 3) "keyboard run: C# never reported reactivated generation 3 (gens: $($stateGens -join ','))"
        $gen3States = @($states | Where-Object { $_ -match '^\[UI-OVERLAY\] state .* generation=3 ' })
        Assert-True ($gen3States.Count -ge 1) 'keyboard run: no C# state line for generation=3'
        $lastState = $states[$states.Count - 1]; $null = $lastState -match $rxState
        Assert-True ($Matches['toggle'] -eq 'Toggle' -and $Matches['nodes'] -eq '3' -and $Matches['active'] -eq '1') "keyboard run: reactivated C# state not fresh Toggle/3 nodes/active: $lastState"
        $toggles = @($ev.Csharp | Where-Object { $_ -match $rxToggle })
        Assert-True ($toggles.Count -eq 1) "keyboard run: expected exactly 1 C# toggle line (pointer click only; keyboard Tab/BackTab/Escape must not click), got $($toggles.Count)"
        Assert-True (@($ev.Rust | Where-Object { $_ -match '^ui click' }).Count -eq 1) 'keyboard run: expected exactly 1 ui click (pointer); Tab/BackTab/Escape must not emit ui click'
        $clicksKeyEnter = @($ev.Rust | Where-Object { $_ -match '^ui click .*key=Enter' })
        Assert-True ($clicksKeyEnter.Count -eq 0) 'keyboard run: unexpected Enter-key click'
        $pausedFrames = @([regex]::Matches($ev.Log, 'Spawn test switch: requesting Leave at frame 180')).Count
        Assert-True ($pausedFrames -ge 1) 'keyboard run: bounded leave request not observed'
        $entry.ok = $true
        $entry.detail = 'real OS mouse click enters ext keyboard mode focus serial=3 (Toggle->Toggled clicks=1); real WM_KEYDOWN/UP Tab -> ui key key=Tab consumed=1 focus=3 (stock did not receive it: no pause/clear); real Shift+Tab -> ui key key=BackTab consumed=1 focus=3; first real Escape consumed by overlay -> ui key key=Escape consumed=1 focus=none + ui focus serial=none and NO clear/pause; second real Escape (ext focus gone) -> stock pause menu -> ui overlay cleared gen=2 reason=inactive; real OS mouse click at window (2475,1364) on the pause menu explicit Resume button (rect 2413,1352-2538,1377 from native shell geometry) -> resume -> applied gen=3 instances=21, C# state generation=3 fresh Toggle; clean quit frame 180; foreground unchanged. Initial Tab with no ext focus is covered by exploratory stock-tab probe (not consumed by overlay). A third Escape while paused does not resume (InGameMenuState::Menu.on_escape() == Menu; Resume is an explicit button action).'
        $entry.run = [ordered]@{ pid = $run.pid; exitCode = $ev.ExitCode; frames = [int]$ev.Result.frames; finalStateHash = $ev.FinalStateHash; replaySha256 = $ev.ReplaySha256; normalizedReplaySha256 = $ev.NormalizedReplaySha256; logBytes = $ev.LogBytes; window = $w; foregroundBefore = $run['foregroundBefore']; foregroundAfter = $run['foregroundAfter']; foregroundUnchanged = $run['foregroundUnchanged']; pumpDiagnostic = $run['pumpDiagnostic']; events = $run['events']; extApplied = @($applied); extCleared = @($cleared); keys = @($keys); csharpStates = @($states); toggles = @($toggles) }
        $entry.trace = [ordered]@{ csharpSha256 = (Get-TextSha256 ($ev.Csharp -join "`n")); rustSha256 = (Get-TextSha256 ($ev.Rust -join "`n")); csharpLines = $ev.Csharp.Count; rustLines = $ev.Rust.Count }
        $finalSummary['nativeKeyboardFinalStateHash'] = $ev.FinalStateHash
        Write-Output "PASS keyboard-nativeaot: pid=$($run.pid) exit=0 frames=180; Tab/BackTab consumed focus=3; Escape(ext) consumes+clears focus, no pause; Escape(stock) pauses -> cleared gen2 inactive; real OS click on pause Resume button (2475,1364) -> applied gen3, C# state gen3 fresh Toggle; clean exit"
        foreach ($ln in $ev.Csharp) { Write-Output ("  CSHARP " + $ln) }
        foreach ($ln in $ev.Rust) { Write-Output ("  RUST   " + $ln) }
        $null = Write-CaseTranscript 'keyboard-nativeaot' $rr $ev @{ assertion = $entry.detail; pack = $pack; trace = $entry.trace }
    } catch { $failures++; $entry.error = $_.Exception.Message; Write-Output "FAIL keyboard-nativeaot: $($entry.error)"; $extra = @{ error = $entry.error }; if ($null -ne $rr) { $extra['events'] = $rr.Run['events'] }; $null = Write-CaseTranscript 'keyboard-nativeaot' $rr $null $extra }

    # ============================================================ case: enter-shadow
    $entry = [ordered]@{ id = 'enter-shadow'; kind = 'os-keyboard-enter'; ok = $false }
    $finalSummary.cases += $entry
    $rr = $null
    try {
        $dir = Join-Path $WorkDir 'enter-shadow'; Initialize-PlayerDir $dir
        $pack = Install-NativeAotPack $dir
        $rr = Invoke-OsRun -Label 'enter-shadow' -Dir $dir -Injector {
            param($ctx)
            $h = $ctx.Handle; $log = $ctx.LogPath
            # No pointer input first: initial focus is none. Real Enter press/release.
            Send-VeraKeyEdge $ctx -VirtualKey 0x0D -ScanCode 0x1C -HoldMs 30
            $g = Wait-VeraLogRegex -Path $log -Pattern 'IME target Some\(InGameChat\)' -Count 1 -TimeoutMs 8000; Add-VeraGate $ctx 'enter-opens-ingame-chat' $g; if (-not $g.found) { throw 'enter-shadow: Enter did not open InGameChat' }
            Start-Sleep -Milliseconds 160
            $enterText = [string](Read-VeraOsSharedText -Path $log)
            $midUi = @(Get-TargetLines $enterText 'oreo_ext_ui')
            Add-VeraEvent $ctx 'observe' @{ afterEnter = $true; rustInput = @(Select-Trace $midUi $script:rxUiInput); csharpToggles = @(Select-Trace @(Get-CsharpTargetLines $enterText) $script:rxToggle); cleared = @(Select-Trace $midUi $script:rxCleared) }
            # Real Escape closes the chat edit (stock IME), restoring input.
            Send-VeraKeyEdge $ctx -VirtualKey 0x1B -ScanCode 0x01 -HoldMs 30
            $g = Wait-VeraLogRegex -Path $log -Pattern 'IME target None' -Count 1 -TimeoutMs 9000; Add-VeraGate $ctx 'escape-closes-chat' $g; if (-not $g.found) { throw 'enter-shadow: Escape did not close InGameChat' }
            Start-Sleep -Milliseconds 220
        }
        $ev = Read-OsEvidence $rr
        $run = $rr.Run
        Assert-Contains $ev.Log ('manifest sha256 verified for Mods\UiOverlay\extensions\OreoPack.UiOverlay.dll: ' + $pack.DllSha256) 'enter-shadow run log (installed pack sha)'
        Assert-Contains $ev.Log $specNative.LoadedLine 'enter-shadow run log'
        Assert-Contains $ev.Log 'IME target Some(InGameChat)' 'enter-shadow run log'
        Assert-Contains $ev.Log 'IME target None' 'enter-shadow run log'
        $inputLines = @($ev.Rust | Where-Object { $_ -match $rxUiInput })
        Assert-True ($inputLines.Count -eq 0) "enter-shadow: Enter/Escape unexpectedly reached the overlay: $($inputLines -join ' | ')"
        $toggles = @($ev.Csharp | Where-Object { $_ -match $rxToggle })
        Assert-True ($toggles.Count -eq 0) "enter-shadow: Enter unexpectedly activated the Toggle: $($toggles -join ' | ')"
        Assert-True (@($ev.Rust | Where-Object { $_ -match $rxApplied }).Count -eq 1) 'enter-shadow: overlay should stay applied exactly once (no clear/reactivate)'
        Assert-True (@($ev.Rust | Where-Object { $_ -match $rxCleared }).Count -eq 1) 'enter-shadow: only the final leave clear expected'
        $cleared = @($ev.Rust | Where-Object { $_ -match $rxCleared })
        Assert-True ($cleared[0] -eq 'ui overlay cleared gen=2 reason=inactive nodes=0') "enter-shadow: final clear unexpected: $($cleared[0])"
        $entry.ok = $true
        $entry.detail = 'real Enter with initial ext focus none is intercepted by in-game chat before ext_ui: log IME target Some(InGameChat), zero ui key/ui click/ui focus lines, zero C# toggle lines, overlay stays gen=1 applied=1; real Escape closes chat (IME target None); clean quit frame 180. Therefore Enter keyboard activation of the focused overlay button is NOT reachable through stock offline skirmish input in this build; Tab/BackTab/Escape work once pointer press establishes ext focus.'
        $entry.run = [ordered]@{ pid = $run.pid; exitCode = $ev.ExitCode; frames = [int]$ev.Result.frames; finalStateHash = $ev.FinalStateHash; replaySha256 = $ev.ReplaySha256; normalizedReplaySha256 = $ev.NormalizedReplaySha256; logBytes = $ev.LogBytes; foregroundBefore = $run['foregroundBefore']; foregroundAfter = $run['foregroundAfter']; foregroundUnchanged = $run['foregroundUnchanged']; events = $run['events']; extApplied = @($ev.Rust | Where-Object { $_ -match $rxApplied }); extCleared = @($cleared) }
        $entry.trace = [ordered]@{ csharpSha256 = (Get-TextSha256 ($ev.Csharp -join "`n")); rustSha256 = (Get-TextSha256 ($ev.Rust -join "`n")); csharpLines = $ev.Csharp.Count; rustLines = $ev.Rust.Count }
        Write-Output "PASS enter-shadow (negative finding documented): real Enter -> InGameChat before overlay; no ext Enter/click/toggle; Escape closes chat; clean exit"
        foreach ($ln in $ev.Rust) { Write-Output ("  RUST   " + $ln) }
        $null = Write-CaseTranscript 'enter-shadow' $rr $ev @{ assertion = $entry.detail; pack = $pack; trace = $entry.trace }
    } catch { $failures++; $entry.error = $_.Exception.Message; Write-Output "FAIL enter-shadow: $($entry.error)"; $extra = @{ error = $entry.error }; if ($null -ne $rr) { $extra['events'] = $rr.Run['events'] }; $null = Write-CaseTranscript 'enter-shadow' $rr $null $extra }

    # ============================================================ exploratory: real Enter with ext focus from a pointer click (Round 63; Round 64 expects activation)
    if ($IncludeEnterFocusProbe) {
        $entry = [ordered]@{ id = 'enter-focus-probe'; kind = 'exploratory-enter-with-pointer-focus'; cleanExit = $false; ok = $false }
        $finalSummary.exploratory += $entry
        $rr = $null; $pack = $null; $ev = $null
        try {
            $dir = Join-Path $WorkDir 'enter-focus-probe'; Initialize-PlayerDir $dir
            $pack = Install-NativeAotPack $dir
            $rr = Invoke-OsRun -Label 'enter-focus-probe' -Dir $dir -Injector {
                param($ctx)
                $h = $ctx.Handle; $log = $ctx.LogPath
                # 1) Real OS pointer hover + left click on the Toggle centre:
                #    press/focus serial=3/click x=96 y=125, C# Toggle->Toggled clicks=1, applied instances=22.
                $m = Send-VeraOsMouseMessage -Handle $h -Action Move -X 96 -Y 125 -Buttons None; Add-VeraEvent $ctx 'post' $m; if (-not $m.ok) { throw 'enter-focus: hover move post failed' }
                $g = Wait-VeraLogRegex -Path $log -Pattern $script:rxHoverEnter -Count 1 -TimeoutMs 8000; Add-VeraGate $ctx 'hover-enter-center' $g; if (-not $g.found) { throw 'enter-focus: no hover enter serial=3' }
                $d = Send-VeraOsMouseMessage -Handle $h -Action LeftDown -X 96 -Y 125 -Buttons Left; Add-VeraEvent $ctx 'post' $d; if (-not $d.ok) { throw 'enter-focus: left down post failed' }
                $u = Send-VeraOsMouseMessage -Handle $h -Action LeftUp -X 96 -Y 125 -Buttons None; Add-VeraEvent $ctx 'post' $u; if (-not $u.ok) { throw 'enter-focus: left up post failed' }
                $g = Wait-VeraLogRegex -Path $log -Pattern '^ui focus serial=3$' -Count 1 -TimeoutMs 8000; Add-VeraGate $ctx 'focus-3-after-click' $g; if (-not $g.found) { throw 'enter-focus: no ui focus serial=3 after real pointer click' }
                $g = Wait-VeraLogRegex -Path $log -Pattern $script:rxToggle -Count 1 -TimeoutMs 8000; Add-VeraGate $ctx 'toggle-1' $g; if (-not $g.found) { throw 'enter-focus: pointer click produced no C# toggle' }
                $g = Wait-VeraLogRegex -Path $log -Pattern '^ui overlay applied gen=1 applied=1 nodes=3 runs=4 instances=22 frame=2560x1440$' -Count 1 -TimeoutMs 8000; Add-VeraGate $ctx 'applied-toggled-22' $g; if (-not $g.found) { throw 'enter-focus: no applied instances=22 after first pointer toggle' }
                Start-Sleep -Milliseconds 180
                $beforeText = [string](Read-VeraOsSharedText -Path $log)
                $beforeUi = @(Get-TargetLines $beforeText 'oreo_ext_ui')
                Add-VeraEvent $ctx 'observe' @{ beforeEnter = $true; extFocus = @(Select-Trace $beforeUi $script:rxFocus); extInput = @(Select-Trace $beforeUi $script:rxUiInput); csharpToggles = @(Select-Trace @(Get-CsharpTargetLines $beforeText) $script:rxToggle); imeTargets = @([regex]::Matches($beforeText, 'IME target [^\r\n]+') | ForEach-Object { $_.Value.Trim() }) }
                # 2) Real OS Enter press/release while ext keyboard focus serial=3 is held.
                Send-VeraKeyEdge $ctx -VirtualKey 0x0D -ScanCode 0x1C -HoldMs 30
                # Round 64: the overlay should consume Enter and activate the focused
                # Toggle a second time (C# Toggled->Toggle clicks=2), then repaint the
                # overlaid picture back at 21 instances.  Wait for those trace lines
                # without throwing: a still-shadowed build is recorded honestly and
                # the harness sends Escape only to close the chat it opened, so that
                # run can still leave cleanly; the assertion below then fails.
                $g = Wait-VeraLogRegex -Path $log -Pattern 'from=Toggled to=Toggle clicks=2 generation=1' -Count 1 -TimeoutMs 1800; Add-VeraGate $ctx 'enter-activates-toggle-2' $g
                if ($g.found) {
                    $g2 = Wait-VeraLogRegex -Path $log -Pattern '^ui overlay applied gen=1 applied=1 nodes=3 runs=4 instances=21 frame=2560x1440$' -Count 2 -TimeoutMs 2500; Add-VeraGate $ctx 'applied-back-21-after-enter' $g2
                } else {
                    Add-VeraGate $ctx 'applied-back-21-after-enter' ([pscustomobject]@{ found = $false; count = 0; elapsedMs = 0; hits = @() })
                }
                Start-Sleep -Milliseconds 160
                $afterText = [string](Read-VeraOsSharedText -Path $log)
                $afterUi = @(Get-TargetLines $afterText 'oreo_ext_ui')
                $afterCsharp = @(Get-CsharpTargetLines $afterText)
                $chatOpened = [bool]($afterText -match 'IME target Some\(InGameChat\)')
                Add-VeraEvent $ctx 'observe' @{ afterEnter = $true; chatOpened = $chatOpened; extInput = @(Select-Trace $afterUi $script:rxUiInput); csharpToggles = @(Select-Trace $afterCsharp $script:rxToggle); states = @(Select-Trace $afterCsharp $script:rxState | Select-Object -Last 3); cleared = @(Select-Trace $afterUi $script:rxCleared); imeTargets = @([regex]::Matches($afterText, 'IME target [^\r\n]+') | ForEach-Object { $_.Value.Trim() }) }
                # Only if stock in-game chat intercepted the Enter: real Escape closes
                # that chat edit so the bounded run can still leave cleanly.  When the
                # overlay consumed Enter, no Escape is sent (nothing would clear focus).
                if ($chatOpened) {
                    Send-VeraKeyEdge $ctx -VirtualKey 0x1B -ScanCode 0x01 -HoldMs 30
                    $g = Wait-VeraLogRegex -Path $log -Pattern 'IME target None' -Count 1 -TimeoutMs 9000; Add-VeraGate $ctx 'escape-closes-chat' $g; if (-not $g.found) { throw 'enter-focus: Escape did not close InGameChat after Enter opened it' }
                    Start-Sleep -Milliseconds 250
                }
            }
            $ev = Read-OsEvidence $rr
            $run = $rr.Run
            $w = $run['windowAtInput']
            Assert-True (-not $w.visible) 'enter-focus: client window unexpectedly visible'
            Assert-Contains $ev.Log ('manifest sha256 verified for Mods\UiOverlay\extensions\OreoPack.UiOverlay.dll: ' + $pack.DllSha256) 'enter-focus run log (installed pack sha)'
            Assert-Contains $ev.Log $specNative.LoadedLine 'enter-focus run log'
            Assert-True ($ev.Rust -contains 'ui pointer hover serial=3 enter=1 x=96 y=125') 'enter-focus: missing hover enter serial=3'
            Assert-True ($ev.Rust -contains 'ui pointer press serial=3 x=96 y=125') 'enter-focus: missing pointer press serial=3'
            Assert-True ($ev.Rust -contains 'ui click serial=3 x=96 y=125') 'enter-focus: missing pointer click serial=3'
            Assert-True ($ev.Rust -contains 'ui focus serial=3') 'enter-focus: missing ui focus serial=3'
            $toggles = @($ev.Csharp | Where-Object { $_ -match $rxToggle })
            Assert-True ($toggles.Count -ge 1 -and $toggles[0] -match '^\[UI-OVERLAY\] toggle node=overlay\.toggle from=Toggle to=Toggled clicks=1 generation=1 frame=\d+$') "enter-focus: first pointer click did not produce the expected Toggle->Toggled clicks=1 line: $($toggles -join ' | ')"
            $stateLines = @($ev.Csharp | Where-Object { $_ -match $rxState })
            $enterKeyLines = @($ev.Rust | Where-Object { $_ -match '^ui key .*key=Enter' })
            $enterClickLines = @($ev.Rust | Where-Object { $_ -match '^ui click .*key=Enter' })
            $imeTargets = @([regex]::Matches($ev.Log, 'IME target [^\r\n]+') | ForEach-Object { $_.Value.Trim() } | Select-Object -Unique)
            $chatIntercept = [bool]($ev.Log -match 'IME target Some\(InGameChat\)')
            $secondToggle = @($toggles | Where-Object { $_ -match 'from=Toggled to=Toggle clicks=2 generation=1' })
            $applied = @($ev.Rust | Where-Object { $_ -match $rxApplied })
            $cleared = @($ev.Rust | Where-Object { $_ -match $rxCleared })
            $focusNone = @($ev.Rust | Where-Object { $_ -match '^ui focus serial=none$' })
            $finding = 'other'
            if ($secondToggle.Count -ge 1 -and -not $chatIntercept) { $finding = 'enter-activates-focused-toggle' }
            elseif ($chatIntercept -and $enterKeyLines.Count -eq 0 -and $enterClickLines.Count -eq 0 -and $secondToggle.Count -eq 0) { $finding = 'enter-still-shadowed-by-chat' }
            $entry.cleanExit = $true; $entry.finding = $finding
            $entry.observed = [ordered]@{
                pointerClickToggle = $toggles[0]
                csharpToggles = @($toggles)
                extEnterKeyLines = @($enterKeyLines)
                extEnterClickLines = @($enterClickLines)
                extFocusLines = @($ev.Rust | Where-Object { $_ -match '^ui focus ' })
                extFocusCleared = @($focusNone)
                extInputLines = @($ev.Rust | Where-Object { $_ -match $rxUiInput })
                imeTargets = @($imeTargets)
                chatInterceptAfterEnter = $chatIntercept
                extApplied = @($applied)
                extCleared = @($cleared)
                csharpStates = @($stateLines)
                escapeSentByHarnessToCloseChat = $chatIntercept
                expectedFinding = 'enter-activates-focused-toggle'
            }
            # Round 64: this opt-in probe now expects the real OS Enter to activate
            # the focused overlay button.  A build that still routes Enter to chat
            # first (or any mixed trace) is reported as a failure, not a PASS.
            if ($finding -ne 'enter-activates-focused-toggle') {
                $entry.ok = $false
                if ($finding -eq 'enter-still-shadowed-by-chat') {
                    $entry.detail = 'real OS pointer click at (96,125) established ext focus serial=3 and toggled Toggle->Toggled clicks=1; then real OS Enter with ext focus serial=3 was still intercepted by stock in-game chat before ext_ui: log IME target Some(InGameChat), zero ui key/ui click key=Enter lines, no second C# toggle; harness sent real Escape only to close that chat; clean bounded exit. Expected: overlay consumes Enter and activates the focused Toggle.'
                    throw 'enter-focus: Enter is still shadowed by in-game chat (expected the overlay to consume real OS Enter and activate the focused Toggle; finding=enter-still-shadowed-by-chat)'
                }
                $entry.detail = 'real OS pointer click baseline Toggle->Toggled clicks=1 established; real OS Enter then produced an unclassified/mixed trace (see observed extEnterKeyLines/extEnterClickLines/csharpToggles/imeTargets); bounded run exited cleanly.'
                throw "enter-focus: unclassified Enter trace (finding=$finding; expected enter-activates-focused-toggle)"
            }
            Assert-True (-not $chatIntercept) 'enter-focus: real OS Enter opened in-game chat (IME target Some(InGameChat)); expected none'
            Assert-True (-not ($imeTargets -contains 'IME target Some(InGameChat)')) "enter-focus: IME target InGameChat present: $($imeTargets -join ', ')"
            Assert-True ($enterKeyLines.Count -eq 1 -and $enterKeyLines[0] -eq 'ui key key=Enter consumed=1 focus=3') "enter-focus: expected exactly one overlay Enter key line 'ui key key=Enter consumed=1 focus=3'; got $($enterKeyLines.Count): $($enterKeyLines -join ' | ')"
            Assert-True ($enterClickLines.Count -eq 1 -and $enterClickLines[0] -eq 'ui click serial=3 key=Enter') "enter-focus: expected exactly one overlay Enter click line 'ui click serial=3 key=Enter'; got $($enterClickLines.Count): $($enterClickLines -join ' | ')"
            Assert-True ($toggles.Count -eq 2) "enter-focus: expected exactly two C# toggle lines (pointer click then Enter activation); got $($toggles.Count): $($toggles -join ' | ')"
            Assert-True ($secondToggle.Count -eq 1 -and $secondToggle[0] -match '^\[UI-OVERLAY\] toggle node=overlay\.toggle from=Toggled to=Toggle clicks=2 generation=1 frame=\d+$') "enter-focus: Enter did not produce the expected second C# activation Toggled->Toggle clicks=2 generation=1: $($toggles -join ' | ')"
            Assert-True ($focusNone.Count -eq 0) "enter-focus: extension focus was unexpectedly cleared before bounded leave: $($focusNone -join ' | ')"
            # The sample logs its `state` line at pump/registration, not after
            # each OnClick; the second activation is proven by the C# `toggle`
            # line (Toggled->Toggle clicks=2) and the applied-back-21 picture,
            # not by inventing a final-state log line the sample never emits.
            # Parse the initial state with the shared `$rxState` grammar instead
            # of assuming field order in a substring: the line reads
            # `... generation=1 ... active=1 ... toggle=Toggle clicks=0 frame=1`
            # (generation precedes toggle/clicks; no generation follows clicks).
            # Round 64 exe D first run self-failure: a substring check expected
            # `toggle=Toggle clicks=0 generation=1`; this grammar-based check is
            # the corrected assertion.
            $initialState = if ($stateLines.Count -ge 1) { [regex]::Match([string]$stateLines[0], $rxState) } else { $null }
            Assert-True ($null -ne $initialState -and $initialState.Success -and $initialState.Groups['gen'].Value -eq '1' -and $initialState.Groups['active'].Value -eq '1' -and $initialState.Groups['toggle'].Value -eq 'Toggle' -and $initialState.Groups['clicks'].Value -eq '0' -and $initialState.Groups['frame'].Value -match '^\d+$') "enter-focus: missing initial C# state line parsed by rxState (expected generation=1 active=1 toggle=Toggle clicks=0 frame=<n>): $($stateLines -join ' | ')"
            $applied22 = @($applied | Where-Object { $_ -eq 'ui overlay applied gen=1 applied=1 nodes=3 runs=4 instances=22 frame=2560x1440' })
            Assert-True ($applied22.Count -eq 1) "enter-focus: expected exactly one applied instances=22 line after the pointer toggle; got $($applied22.Count): $($applied -join ' | ')"
            Assert-True ($applied.Count -ge 3 -and $applied[-1] -eq 'ui overlay applied gen=1 applied=1 nodes=3 runs=4 instances=21 frame=2560x1440') "enter-focus: overlay did not apply back to instances=21 after Enter activation; applied lines: $($applied -join ' | ')"
            $drawnLines = @($ev.Rust | Where-Object { $_ -match '^ui overlay drawn ' })
            Assert-True ($drawnLines.Count -ge 2 -and $drawnLines[-1] -eq 'ui overlay drawn runs=4 instances=21') "enter-focus: expected the last drawn overlay picture after Enter to be runs=4 instances=21; drawn lines: $($drawnLines -join ' | ')"
            Assert-True ($cleared.Count -eq 1 -and $cleared[0] -eq 'ui overlay cleared gen=2 reason=inactive nodes=0') "enter-focus: expected only the final bounded-leave clear gen=2 inactive nodes=0; got: $($cleared -join ' | ')"
            $entry.ok = $true
            $entry.detail = 'real OS pointer click at (96,125) -> hover/press/focus serial=3/click x=96 y=125 -> C# Toggle->Toggled clicks=1 -> applied gen=1 instances=22; then real OS Enter (WM_KEYDOWN/WM_KEYUP VK_RETURN 0x0D, scancode 0x1C) with ext keyboard focus serial=3 held was consumed by the overlay: ui key key=Enter consumed=1 focus=3 and ui click serial=3 key=Enter, C# activated the focused Toggle a second time Toggled->Toggle clicks=2 generation=1, overlay applied back at gen=1 instances=21 and drawn instances=21 again; no in-game chat opened (no IME target InGameChat; IME targets observed: see observed.imeTargets), extension focus never cleared before the bounded-leave clear, clean exit frame 180. Enter activates the focused overlay Toggle when extension keyboard focus is held and chat is not editing; the harness sent no Escape after Enter.'
            $entry.run = [ordered]@{ pid = $run.pid; exitCode = $ev.ExitCode; frames = [int]$ev.Result.frames; finalStateHash = $ev.FinalStateHash; replaySha256 = $ev.ReplaySha256; normalizedReplaySha256 = $ev.NormalizedReplaySha256; logBytes = $ev.LogBytes; window = $w; foregroundBefore = $run['foregroundBefore']; foregroundAfter = $run['foregroundAfter']; foregroundUnchanged = $run['foregroundUnchanged']; events = $run['events']; extApplied = @($applied); extCleared = @($cleared); extInput = @($ev.Rust | Where-Object { $_ -match $rxUiInput }); csharpStates = @($stateLines); toggles = @($toggles) }
            $entry.trace = [ordered]@{ csharpSha256 = (Get-TextSha256 ($ev.Csharp -join "`n")); rustSha256 = (Get-TextSha256 ($ev.Rust -join "`n")); csharpLines = $ev.Csharp.Count; rustLines = $ev.Rust.Count }
            Write-Output "EXPLORATORY enter-focus-probe: PASS finding=$finding; clean exit=$($ev.ExitCode) frames=$([int]$ev.Result.frames); toggles=$($toggles.Count); extEnterKeys=$($enterKeyLines.Count); extEnterClicks=$($enterClickLines.Count); chatIntercept=$chatIntercept; appliedLast=$($applied[-1])"
            foreach ($ln in $ev.Csharp) { Write-Output ("  CSHARP " + $ln) }
            foreach ($ln in $ev.Rust) { Write-Output ("  RUST   " + $ln) }
            $null = Write-CaseTranscript 'enter-focus-probe' $rr $ev @{ exploratory = $entry; pack = $pack; trace = $entry.trace }
        } catch { $failures++; $entry.error = $_.Exception.Message; $entry.ok = $false; Write-Output "FAIL enter-focus-probe: $($entry.error)"; $extra = @{ error = $entry.error; expectedFinding = 'enter-activates-focused-toggle'; finding = $entry.finding; observed = $entry.observed }; if ($null -ne $rr) { $extra['events'] = $rr.Run['events'] }; $null = Write-CaseTranscript 'enter-focus-probe' $rr $ev $extra }
    }

    # ============================================================ case: coreclr-ui
    if (-not $SkipCoreClr) {
        $entry = [ordered]@{ id = 'coreclr-ui'; kind = 'coreclr-pack-os-input'; ok = $false }
        $finalSummary.cases += $entry
        $rr = $null
        try {
            $dir = Join-Path $WorkDir 'coreclr-ui'; Initialize-PlayerDir $dir
            $pack = Install-CoreClrPack $dir
            Assert-True (Test-Path -LiteralPath $pack.RuntimeConfigPath) "coreclr: runtimeconfig not installed beside pack: $($pack.RuntimeConfigPath)"
            Assert-True (Test-Path -LiteralPath $pack.DepsPath) "coreclr: deps.json not installed beside pack: $($pack.DepsPath)"
            $rr = Invoke-OsRun -Label 'coreclr-ui' -Dir $dir -Injector {
                param($ctx)
                $h = $ctx.Handle; $log = $ctx.LogPath
                $m = Send-VeraOsMouseMessage -Handle $h -Action Move -X 96 -Y 125 -Buttons None; Add-VeraEvent $ctx 'post' $m; if (-not $m.ok) { throw 'coreclr hover move post failed' }
                $g = Wait-VeraLogRegex -Path $log -Pattern $script:rxHoverEnter -Count 1 -TimeoutMs 8000; Add-VeraGate $ctx 'hover-enter-center' $g; if (-not $g.found) { throw 'coreclr: no hover enter trace' }
                $d = Send-VeraOsMouseMessage -Handle $h -Action LeftDown -X 96 -Y 125 -Buttons Left; Add-VeraEvent $ctx 'post' $d; if (-not $d.ok) { throw 'coreclr down post failed' }
                $u = Send-VeraOsMouseMessage -Handle $h -Action LeftUp -X 96 -Y 125 -Buttons None; Add-VeraEvent $ctx 'post' $u; if (-not $u.ok) { throw 'coreclr up post failed' }
                $g = Wait-VeraLogRegex -Path $log -Pattern $script:rxToggle -Count 1 -TimeoutMs 9000; Add-VeraGate $ctx 'toggle-1' $g; if (-not $g.found) { throw 'coreclr: no C# toggle line' }
                $g = Wait-VeraLogRegex -Path $log -Pattern '^ui overlay applied gen=1 applied=1 nodes=3 runs=4 instances=22 frame=2560x1440$' -Count 1 -TimeoutMs 9000; Add-VeraGate $ctx 'applied-toggled-22' $g; if (-not $g.found) { throw 'coreclr: no applied instances=22 after toggle' }
                # Tab while ext keyboard focus active, then Escape releases ext focus without pausing.
                Send-VeraKeyEdge $ctx -VirtualKey 0x09 -ScanCode 0x0F -HoldMs 30
                $g = Wait-VeraLogRegex -Path $log -Pattern '^ui key key=Tab consumed=1 focus=3$' -Count 1 -TimeoutMs 8000; Add-VeraGate $ctx 'key-tab' $g; if (-not $g.found) { throw 'coreclr: Tab not consumed by overlay' }
                Start-Sleep -Milliseconds 80
                Send-VeraKeyEdge $ctx -VirtualKey 0x1B -ScanCode 0x01 -HoldMs 30
                $g = Wait-VeraLogRegex -Path $log -Pattern '^ui key key=Escape consumed=1 focus=none$' -Count 1 -TimeoutMs 8000; Add-VeraGate $ctx 'key-escape-clears-focus' $g; if (-not $g.found) { throw 'coreclr: Escape did not clear ext focus' }
                Start-Sleep -Milliseconds 180
            }
            $ev = Read-OsEvidence $rr
            $run = $rr.Run
            $w = $run['windowAtInput']
            Assert-True (-not $w.visible) 'coreclr run: client window unexpectedly visible'
            foreach ($h in $pack.HashEvidenceLines) { Assert-Contains $ev.Log $h 'coreclr run log' }
            Assert-Contains $ev.Log $specCoreClr.LoadedLine 'coreclr run log'
            if ($ev.Log -match 'loaded oreo-pack:OreoPack\.UiOverlay ') { throw 'coreclr run: NativeAOT pack name loaded instead of CoreCLR pack' }
            Assert-True (@($ev.Csharp | Where-Object { $_ -match $rxRegister }).Count -eq 1) 'coreclr run: C# register count != 1'
            $toggles = @($ev.Csharp | Where-Object { $_ -match $rxToggle })
            Assert-True ($toggles.Count -eq 1) "coreclr run: expected 1 C# toggle line, got $($toggles.Count)"
            Assert-True ($toggles[0] -match '^\[UI-OVERLAY\] toggle node=overlay\.toggle from=Toggle to=Toggled clicks=1 generation=1 frame=\d+$') "coreclr run: unexpected toggle line: $($toggles[0])"
            Assert-True ($ev.Rust -contains 'ui pointer hover serial=3 enter=1 x=96 y=125') 'coreclr run: missing hover enter serial=3'
            Assert-True ($ev.Rust -contains 'ui pointer press serial=3 x=96 y=125') 'coreclr run: missing pointer press serial=3'
            Assert-True ($ev.Rust -contains 'ui focus serial=3') 'coreclr run: missing ui focus serial=3'
            Assert-True ($ev.Rust -contains 'ui click serial=3 x=96 y=125') 'coreclr run: missing ui click serial=3'
            Assert-True ($ev.Rust -contains 'ui key key=Tab consumed=1 focus=3') 'coreclr run: missing Tab consumed'
            Assert-True ($ev.Rust -contains 'ui key key=Escape consumed=1 focus=none') 'coreclr run: missing Escape consumed'
            Assert-True (@($ev.Rust | Where-Object { $_ -eq 'ui focus serial=none' }).Count -eq 1) 'coreclr run: expected one ui focus serial=none'
            $applied = @($ev.Rust | Where-Object { $_ -match $rxApplied })
            $drawn = @($ev.Rust | Where-Object { $_ -match $rxDrawn })
            Assert-True ($applied.Count -eq 2) "coreclr run: expected 2 applied lines, got $($applied.Count): $($applied -join ' | ')"
            Assert-True ($applied[0] -eq 'ui overlay applied gen=1 applied=1 nodes=3 runs=4 instances=21 frame=2560x1440') "coreclr run: applied[0] '$($applied[0])'"
            Assert-True ($applied[1] -eq 'ui overlay applied gen=1 applied=1 nodes=3 runs=4 instances=22 frame=2560x1440') "coreclr run: applied[1] '$($applied[1])'"
            Assert-True (@($drawn | Where-Object { $_ -eq 'ui overlay drawn runs=4 instances=22' }).Count -ge 1) 'coreclr run: toggled picture drawn 22 never logged'
            $cleared = @($ev.Rust | Where-Object { $_ -match $rxCleared })
            Assert-True ($cleared.Count -eq 1 -and $cleared[0] -eq 'ui overlay cleared gen=2 reason=inactive nodes=0') "coreclr run: expected single inactive clear at gen=2, got $($cleared -join ' | ')"
            Assert-True (@($ev.Rust | Where-Object { $_ -match $rxProbe }).Count -eq 0) 'coreclr run: synthetic ui probe lines unexpectedly present'
            $entry.ok = $true
            $entry.detail = 'CoreCLR Pack.CoreClr.UiOverlay auto-discovered from Mods/UiOverlay/extensions/manifest.json (backend 2): bridge + pack SHA lines verified by the client; real OS hover/press/focus/click -> C# Toggle->Toggled clicks=1 -> applied gen1 instances22 -> drawn 22; real Tab consumed focus=3; real Escape consumed focus=none; clean quit frame 180; foreground unchanged; no probe envs; audio markers absent'
            $entry.pack = $pack
            $entry.run = [ordered]@{ pid = $run.pid; exitCode = $ev.ExitCode; frames = [int]$ev.Result.frames; finalStateHash = $ev.FinalStateHash; replaySha256 = $ev.ReplaySha256; normalizedReplaySha256 = $ev.NormalizedReplaySha256; logBytes = $ev.LogBytes; window = $w; foregroundBefore = $run['foregroundBefore']; foregroundAfter = $run['foregroundAfter']; foregroundUnchanged = $run['foregroundUnchanged']; pumpDiagnostic = $run['pumpDiagnostic']; events = $run['events']; toggles = @($toggles); extApplied = @($applied); extDrawn = @($drawn); extCleared = @($cleared) }
            $entry.trace = [ordered]@{ csharpSha256 = (Get-TextSha256 ($ev.Csharp -join "`n")); rustSha256 = (Get-TextSha256 ($ev.Rust -join "`n")); csharpLines = $ev.Csharp.Count; rustLines = $ev.Rust.Count }
            $finalSummary['coreClrFinalStateHash'] = $ev.FinalStateHash
            $finalSummary['coreClrReplayPath'] = $ev.ReplayPath
            Write-Output "PASS coreclr-ui: pid=$($run.pid) exit=0 frames=180; backend 2 CoreCLR pack loaded; OS hover/click -> Toggle->Toggled -> applied/drawn 22; Tab/Escape consumed; clean exit"
            foreach ($ln in $ev.Csharp) { Write-Output ("  CSHARP " + $ln) }
            foreach ($ln in $ev.Rust) { Write-Output ("  RUST   " + $ln) }
            $null = Write-CaseTranscript 'coreclr-ui' $rr $ev @{ assertion = $entry.detail; pack = $pack; trace = $entry.trace }
        } catch { $failures++; $entry.error = $_.Exception.Message; Write-Output "FAIL coreclr-ui: $($entry.error)"; $extra = @{ error = $entry.error }; if ($null -ne $rr) { $extra['events'] = $rr.Run['events'] }; $null = Write-CaseTranscript 'coreclr-ui' $rr $null $extra }
    } else { Write-Output 'SKIP coreclr-ui by -SkipCoreClr' }

    # ============================================================ case: resolution-1600x900 (or -Resolution)
    if (-not $SkipExtended) {
        $resLabel = 'resolution-' + $Resolution
        $entry = [ordered]@{ id = $resLabel; kind = 'extended-resolution'; ok = $false }
        $finalSummary.cases += $entry
        $rr = $null
        try {
            $dir = Join-Path $WorkDir $resLabel
            $veraIni = "[Intro]`r`nPlay=no`r`n[VERA]`r`nGameResolution=$Resolution`r`n"
            Initialize-PlayerDir $dir $veraIni
            $pack = Install-NativeAotPack $dir
            $rw = [int]($Resolution.Split('x')[0]); $rh = [int]($Resolution.Split('x')[1])
            $rr = Invoke-OsRun -Label $resLabel -Dir $dir -Injector {
                param($ctx)
                $h = $ctx.Handle; $log = $ctx.LogPath; $rw = [int]($ctx.Resolution.Split('x')[0]); $rh = [int]($ctx.Resolution.Split('x')[1])
                $m = Send-VeraOsMouseMessage -Handle $h -Action Move -X 96 -Y 125 -Buttons None; Add-VeraEvent $ctx 'post' $m; if (-not $m.ok) { throw 'resolution hover move post failed' }
                $g = Wait-VeraLogRegex -Path $log -Pattern $script:rxHoverEnter -Count 1 -TimeoutMs 8000; Add-VeraGate $ctx 'hover-enter-center' $g; if (-not $g.found) { throw 'resolution: no hover enter trace' }
                $d = Send-VeraOsMouseMessage -Handle $h -Action LeftDown -X 96 -Y 125 -Buttons Left; Add-VeraEvent $ctx 'post' $d; if (-not $d.ok) { throw 'resolution down post failed' }
                $u = Send-VeraOsMouseMessage -Handle $h -Action LeftUp -X 96 -Y 125 -Buttons None; Add-VeraEvent $ctx 'post' $u; if (-not $u.ok) { throw 'resolution up post failed' }
                $g = Wait-VeraLogRegex -Path $log -Pattern $script:rxToggle -Count 1 -TimeoutMs 9000; Add-VeraGate $ctx 'toggle-1' $g; if (-not $g.found) { throw 'resolution: no C# toggle' }
                $g = Wait-VeraLogRegex -Path $log -Pattern ('^ui overlay applied gen=1 applied=1 nodes=3 runs=4 instances=22 frame=' + $rw + 'x' + $rh + '$') -Count 1 -TimeoutMs 9000; Add-VeraGate $ctx 'applied-toggled-22-at-resolution' $g; if (-not $g.found) { throw "resolution: no applied instances=22 at frame ${rw}x${rh}" }
                Start-Sleep -Milliseconds 150
            }
            $ev = Read-OsEvidence $rr
            $run = $rr.Run
            $w = $run['windowAtInput']
            Assert-True (-not $w.visible) 'resolution run: client window unexpectedly visible'
            Assert-True ($w.clientWidth -eq $rw -and $w.clientHeight -eq $rh) "resolution run: hidden client rect is $($w.clientWidth)x$($w.clientHeight), expected ${rw}x${rh}"
            Assert-Contains $ev.Log $specNative.LoadedLine 'resolution run log'
            Assert-True ($ev.Log -match [regex]::Escape($Resolution)) "resolution run: client log never mentions $Resolution"
            Assert-Contains $ev.Log ('manifest sha256 verified for Mods\UiOverlay\extensions\OreoPack.UiOverlay.dll: ' + $pack.DllSha256) 'resolution run log (installed pack sha)'
            Assert-True ($ev.Rust -contains ('ui overlay applied gen=1 applied=1 nodes=3 runs=4 instances=21 frame=' + $rw + 'x' + $rh)) "resolution run: initial applied line not at ${rw}x${rh}"
            Assert-True ($ev.Rust -contains 'ui pointer hover serial=3 enter=1 x=96 y=125') 'resolution run: hover trace not at frame pixels (96,125)'
            Assert-True ($ev.Rust -contains 'ui pointer press serial=3 x=96 y=125') 'resolution run: press trace not at frame pixels (96,125)'
            Assert-True ($ev.Rust -contains 'ui click serial=3 x=96 y=125') 'resolution run: click trace not at frame pixels (96,125)'
            $toggles = @($ev.Csharp | Where-Object { $_ -match $rxToggle })
            Assert-True ($toggles.Count -eq 1 -and $toggles[0] -match 'from=Toggle to=Toggled clicks=1 generation=1') "resolution run: unexpected toggles: $($toggles -join ' | ')"
            $states = @($ev.Csharp | Where-Object { $_ -match $rxState })
            Assert-True ($states.Count -ge 1) 'resolution run: no C# state line'
            Assert-True ($states[0] -match ('screen=' + $rw + 'x' + $rh + ' ')) "resolution run: C# state screen is not ${rw}x${rh}: $($states[0])"
            $entry.ok = $true
            $entry.detail = "explicit VERA.INI [VERA] GameResolution=$($Resolution): hidden client window rect $($w.clientWidth)x$($w.clientHeight), C# screen=${rw}x${rh}, host applied/drawn frame=${rw}x${rh}; the same OS client coordinates (96,125) map 1:1 to frame pixels and hit toggle serial=3; Toggle->Toggled clicks=1; clean quit frame 180"
            $entry.run = [ordered]@{ pid = $run.pid; exitCode = $ev.ExitCode; frames = [int]$ev.Result.frames; finalStateHash = $ev.FinalStateHash; replaySha256 = $ev.ReplaySha256; normalizedReplaySha256 = $ev.NormalizedReplaySha256; logBytes = $ev.LogBytes; window = $w; foregroundBefore = $run['foregroundBefore']; foregroundAfter = $run['foregroundAfter']; foregroundUnchanged = $run['foregroundUnchanged']; events = $run['events']; extApplied = @($ev.Rust | Where-Object { $_ -match $rxApplied }); extDrawn = @($ev.Rust | Where-Object { $_ -match $rxDrawn }); csharpStates = @($states); toggles = @($toggles) }
            Write-Output "PASS ${resLabel}: hidden client $($w.clientWidth)x$($w.clientHeight); C# screen=${rw}x${rh}; OS (96,125) -> hover/press/click serial3 -> Toggle->Toggled -> applied/drawn frame=${rw}x${rh}; clean exit"
            foreach ($ln in $ev.Rust) { Write-Output ("  RUST   " + $ln) }
            $null = Write-CaseTranscript $resLabel $rr $ev @{ assertion = $entry.detail; pack = $pack }
        } catch { $failures++; $entry.error = $_.Exception.Message; Write-Output "FAIL $($resLabel): $($entry.error)"; $extra = @{ error = $entry.error }; if ($null -ne $rr) { $extra['events'] = $rr.Run['events'] }; $null = Write-CaseTranscript $resLabel $rr $null $extra }
    } else { Write-Output 'SKIP extended resolution case by -SkipExtended' }

    # ============================================================ exploratory stock initial-Tab probe
    if ($IncludeStockTabProbe) {
        $entry = [ordered]@{ id = 'stock-tab-probe'; kind = 'exploratory-stock-tab-no-ext-focus'; cleanExit = $false; ok = $false }
        $finalSummary.exploratory += $entry
        $rr = $null
        try {
            $dir = Join-Path $WorkDir 'stock-tab-probe'; Initialize-PlayerDir $dir
            $pack = Install-NativeAotPack $dir
            $rr = Invoke-OsRun -Label 'stock-tab-probe' -Dir $dir -AbortIfStillRunning -Injector {
                param($ctx)
                $h = $ctx.Handle; $log = $ctx.LogPath
                # Initial state: no pointer ever pressed, so ext keyboard mode is inactive. Real Tab only.
                Send-VeraKeyEdge $ctx -VirtualKey 0x09 -ScanCode 0x0F -HoldMs 30
                $g = Wait-VeraLogRegex -Path $log -Pattern $script:rxCleared -Count 1 -TimeoutMs 8000; Add-VeraGate $ctx 'initial-tab-stock-side-effect' $g
                if (-not $g.found) { throw 'stock-tab-probe: expected overlay cleared inactive after initial stock Tab (not observed)' }
                Start-Sleep -Milliseconds 350
                $txt = ([string](Read-VeraOsSharedText -Path $log))
                Add-VeraEvent $ctx 'observe' @{ afterInitialTab = $true; csharpUiLines = @(Get-CsharpTargetLines $txt); rustUiLines = @(Get-TargetLines $txt 'oreo_ext_ui'); csharpToggles = @(Select-Trace (Get-CsharpTargetLines $txt) $script:rxToggle); imeTargets = @([regex]::Matches($txt, 'IME target [^\r\n]+') | ForEach-Object { $_.Value }); skirmishChromeBuilt = [bool]($txt -match 'Skirmish shell chrome built') }
            }
            $out = $rr.Run
            $logPath = Join-Path $dir 'logs\ra2.log'; $txt = if (Test-Path -LiteralPath $logPath) { [IO.File]::ReadAllText($logPath) } else { '' }
            $csharp = @(Get-CsharpTargetLines $txt); $rust = @(Get-TargetLines $txt 'oreo_ext_ui')
            $okProbe = ($out.forcedStop -and ($txt -match 'Skirmish shell chrome built') -and ($rust -contains 'ui overlay cleared gen=2 reason=inactive nodes=0') -and (@($rust | Where-Object { $_ -match $rxUiInput }).Count -eq 0) -and (@($csharp | Where-Object { $_ -match $rxToggle }).Count -eq 0) -and ($txt -notmatch 'UI-OVERLAY\] toggle'))
            if (-not $okProbe) { throw "stock-tab-probe: unexpected outcome (forcedStop=$($out.forcedStop), cleared=$([bool]($rust -contains 'ui overlay cleared gen=2 reason=inactive nodes=0')), chrome=$([bool]($txt -match 'Skirmish shell chrome built')))" }
            $entry.ok = $true
            $entry.observed = [ordered]@{ forcedStop = $out.forcedStop; exited = $out.exited; exitCode = $out.exitCode; elapsedSeconds = $out.elapsedSeconds; extInputLines = @($rust | Where-Object { $_ -match $rxUiInput }); extOverlayLines = @($rust | Where-Object { $_ -match '^ui overlay ' }); csharpToggles = @($csharp | Where-Object { $_ -match $rxToggle }); skirmishShellChromeBuilt = [bool]($txt -match 'Skirmish shell chrome built'); imeTargets = @([regex]::Matches($txt, 'IME target [^\r\n]+') | ForEach-Object { $_.Value.Trim() }); spawnLeaveRequests = @([regex]::Matches($txt, 'Spawn test switch: requesting Leave at frame 180')).Count }
            $entry.detail = 'EXPLORATORY non-clean run: real Tab with initial extension focus none is NOT consumed by the overlay (zero ui key/ui click/ui focus lines, zero C# toggle). It reaches stock input, a skirmish shell dialog is built and the overlay is cleared gen=2 reason=inactive; simulation frames stop so the frame-180 auto-leave never fires; script stopped only its own spawned PID after the observation. This is a stock side effect of initial Tab in the hidden offline skirmish, not overlay activation.'
            Write-Output "EXPLORATORY stock-tab-probe: forcedStop=$($out.forcedStop); overlay cleared gen=2 inactive; no ext key/click/toggle; skirmish shell chrome built; clean bounded exit not reached"
            $null = Write-CaseTranscript 'stock-tab-probe' $rr $null @{ exploratory = $entry }
        } catch { $entry.error = $_.Exception.Message; $entry.ok = $false; Write-Output "EXPLORATORY stock-tab-probe could not be confirmed: $($entry.error)"; $extra = @{ error = $entry.error }; if ($null -ne $rr) { $extra['events'] = $rr.Run['events'] }; $null = Write-CaseTranscript 'stock-tab-probe' $rr $null $extra }
    }

    # ============================================================ replay verification matrix (CoreCLR)
    $corePassed = @($finalSummary.cases | Where-Object { $_.id -eq 'coreclr-ui' -and $_.ok })
    if (-not $SkipCoreClr -and $corePassed.Count -gt 0) {
        Write-Output '--- real client CLI: --replay-verify cross-checks (CoreCLR pack vs stock) ---'
        $coreEntry = $corePassed[0]
        $controlReplayPath = (Get-ChildItem -LiteralPath (Join-Path $WorkDir 'control-nopack\replays') -Filter 'replay_tick*.json' | Sort-Object LastWriteTime -Descending | Select-Object -First 1).FullName
        $coreReplayPath = (Get-ChildItem -LiteralPath (Join-Path $WorkDir 'coreclr-ui\replays') -Filter 'replay_tick*.json' | Sort-Object LastWriteTime -Descending | Select-Object -First 1).FullName
        $coreManifestPath = Join-Path $WorkDir 'coreclr-ui\Mods\UiOverlay\extensions\manifest.json'
        $controlHash = [string](@($finalSummary.cases | Where-Object { $_.id -eq 'control-nopack' })[0].run.finalStateHash)
        $coreHash = [string]$coreEntry.run.finalStateHash
        $verifyResults = [ordered]@{}
        function Set-VerifyEnv([bool]$WithCoreClr) {
            Clear-AllNamedEnv
            if ($WithCoreClr) { [Environment]::SetEnvironmentVariable('OREO_NATIVE_EXTENSIONS_MANIFEST', $coreManifestPath, 'Process') }
        }
        function Invoke-VerifyCase([string]$VLabel, [string]$ReplayPath, [bool]$WithCoreClr, [int]$ExpectExit, [string]$ExpectHash) {
            Set-VerifyEnv $WithCoreClr
            $res = Invoke-ClientCli $VLabel @('--replay-verify', $ReplayPath, '--ra2-dir', $Ra2Dir) $WorkDir
            $hash = ''
            if ($res.ExitCode -eq 0) { $m = [regex]::Match($res.Stdout, '"final_state_hash"\s*:\s*(\d+)'); if ($m.Success) { $hash = $m.Groups[1].Value } }
            $shown = if ($res.ExitCode -eq 0) { "final_state_hash=$hash" } else { "stderr=$($res.Stderr)" }
            Write-Output "[$VLabel] exit=$($res.ExitCode) elapsed=$($res.Seconds)s $shown"
            if ($res.ExitCode -ne $ExpectExit) { throw "[$VLabel] replay-verify exit $($res.ExitCode), expected $ExpectExit ($shown)" }
            if ($ExpectExit -eq 0) { if ($hash -ne $ExpectHash) { throw "[$VLabel] replay-verify hash $hash != recorded $ExpectHash" } }
            else { if ($res.Stderr -notmatch 'differs|mismatch') { throw "[$VLabel] replay-verify failed for unexpected reason: $($res.Stderr)" } }
            $verifyResults[$VLabel] = [ordered]@{ withCoreClrManifest = $WithCoreClr; exit = $res.ExitCode; final_state_hash = $hash; stderr = $res.Stderr; stdout = $res.Stdout; seconds = $res.Seconds }
            return $res
        }
        try {
            [void](Invoke-VerifyCase 'control-noext' $controlReplayPath $false 0 $controlHash)
            [void](Invoke-VerifyCase 'control-with-coreclr-pack' $controlReplayPath $true 1 '')
            [void](Invoke-VerifyCase 'coreclr-with-ext' $coreReplayPath $true 0 $coreHash)
            [void](Invoke-VerifyCase 'coreclr-noext' $coreReplayPath $false 1 '')
            $finalSummary.replayVerify = $verifyResults
            $finalSummary.checks += [ordered]@{ id = 'replay-verify-coreclr'; ok = $true; detail = "control-noext pass=hash $controlHash; control-with-coreclr-pack rejected (startup hash differs); coreclr-with-ext pass=hash $coreHash; coreclr-noext rejected" }
            Write-Output "PASS replay verification (CoreCLR): control replay passes stock / rejected under CoreCLR pack; CoreCLR pack replay passes only with the CoreCLR manifest and reproduces final_state_hash=$coreHash"
        } catch { $failures++; $finalSummary.replayVerify = $verifyResults; $finalSummary.checks += [ordered]@{ id = 'replay-verify-coreclr'; ok = $false; error = $_.Exception.Message }; Write-Output "FAIL replay-verify: $($_.Exception.Message)" }
    }

    # Cross-run normalized replay comparison.
    $replayEntries = @()
    foreach ($c in $finalSummary.cases) { if ($c.ok -and $null -ne $c.run -and $null -ne $c.run.normalizedReplaySha256) { $replayEntries += $c } }
    $normGroups = @($replayEntries | Group-Object -Property { $_.run.normalizedReplaySha256 })
    $finalSummary['normalizedReplayGroups'] = @($normGroups | ForEach-Object { [ordered]@{ normalizedSha256 = $_.Name; cases = @($_.Group | ForEach-Object { $_.id }); count = $_.Count } })
    if ($normGroups.Count -eq 1) {
        $finalSummary.checks += [ordered]@{ id = 'replay-content-isolation'; ok = $true; detail = "all $($replayEntries.Count) clean runs have identical replay content after normalizing only initial_hash/state_hash (normalized sha256=$($normGroups[0].Name)); simulation hash differences are native-extension session identity only" }
        Write-Output "PASS replay content isolation: $($replayEntries.Count) replays identical after normalizing initial_hash/state_hash (normalized sha256=$($normGroups[0].Name))"
    } else {
        Write-Output "NOTE normalized replay hashes differ across runs: $(@($normGroups | ForEach-Object { $_.Name + '=[' + (@($_.Group | ForEach-Object { $_.id }) -join ',') + ']' }) -join '; ')"
    }

    # Exe must not have changed while the matrix ran.
    $exeEnd = Get-Item -LiteralPath $ExePath
    $finalSummary['exeSha256AtEnd'] = Get-FileSha256 $ExePath
    $finalSummary['exeFrozenDuringRun'] = ($finalSummary['exeSha256AtEnd'] -eq $exeSha -and $exeEnd.LastWriteTime.ToString('o') -eq $finalSummary['exeMtime'])
    if (-not $finalSummary['exeFrozenDuringRun']) { $failures++; throw "exe changed during the evidence run: start $exeSha / $($finalSummary['exeMtime']), end $($finalSummary['exeSha256AtEnd']) / $($exeEnd.LastWriteTime.ToString('o'))" }
    # Pack outputs must also be frozen for the whole matrix; each case installs
    # its own copy from these sources and the client verifies the copied sha.
    $packEnd = [ordered]@{}
    $packChanged = @()
    foreach ($k in @('nativeAot', 'coreClr', 'coreClrBridge')) {
        $src = $finalSummary['packSources'][$k]
        $nowExists = Test-Path -LiteralPath $src.path
        $nowSha = if ($nowExists) { Get-FileSha256 $src.path } else { '' }
        $packEnd[$k] = [ordered]@{ sha256 = $nowSha; exists = $nowExists }
        if ($nowSha -ne $src.sha256) { $packChanged += $k }
    }
    $finalSummary['packSourcesAtEnd'] = $packEnd
    $finalSummary['packSourcesFrozen'] = ($packChanged.Count -eq 0)
    if ($packChanged.Count -ne 0) { $failures++; throw "pack source outputs changed during the evidence run: $($packChanged -join ', ')" }
    $finalSummary['cleanLaunchCount'] = @($finalSummary.cases | Where-Object { $_.ok }).Count
    $finalSummary['packRunCount'] = @($finalSummary.cases | Where-Object { $_.ok -and $_.kind -ne 'stock-control' }).Count
    $finalSummary['ok'] = ($failures -eq 0)
    $finalSummary['result'] = if ($failures -eq 0) { 'PASS' } else { 'FAIL' }
} catch {
    $failures++
    $finalSummary['ok'] = $false; $finalSummary['result'] = 'FAIL'; $finalSummary['fatal'] = $_.Exception.Message
    Write-Output "FATAL: $($_.Exception.Message)"
} finally {
    $finalSummary['finished'] = (Get-Date).ToString('o')
    $finalSummary['failureCount'] = $failures
    try {
        $json = $finalSummary | ConvertTo-Json -Depth 16
        Write-TextFile (Join-Path $WorkDir 'summary.json') $json
        if ($EvidenceDir -ne $WorkDir) { Write-TextFile (Join-Path $EvidenceDir 'summary.json') $json }
    } catch { Write-Output "WARN: could not write summary.json: $($_.Exception.Message)" }
    if ($finalSummary['ok']) {
        Write-Output ("RESULT: PASS ui-input-r62 real OS window-message UI input E2E (exe sha256={0}; clean cases={1}; failures=0)" -f $finalSummary['exeSha256'], $finalSummary['cleanLaunchCount'])
    } else {
        Write-Output ("RESULT: FAIL ui-input-r62 (exe sha256={0}; failures={1})" -f $finalSummary['exeSha256'], $failures)
        $exitCode = 1
    }
}
exit $exitCode

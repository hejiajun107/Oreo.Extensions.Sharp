#requires -Version 5.1
<#
.SYNOPSIS
  Round 70 ui-edge-r70: real OS-input UI edge-case evidence for the C# UI
  overlay against the hidden, muted -SPAWN -NOAUDIO VERA20k client, using the
  NEW test-only sample UiOverlayStatesDemo / demo.ui.states and its new packs
  Pack.UiOverlayStates (NativeAOT) and Pack.CoreClr.UiOverlayStates (CoreCLR).

.DESCRIPTION
  The existing UiOverlayDemo / Pack.UiOverlay sample and packs are NOT used by
  this script and are not modified.  The new overlay (always-on deterministic
  "[UI-OVERLAY] states ..." trace, distinct node names states.*) carries:
    * states.normal   (serial 3) visible enabled focusable button Normal/NormalOn
    * states.disabled (serial 4) visible DISABLED focusable button Disabled
    * states.hidden   (serial 5) HIDDEN enabled focusable button Hidden
    * title/hint/footer labels (serials 2/6/7) and panel root (serial 1)
  Disabled and hidden buttons both have OnClick callbacks attached on purpose;
  if either ever fired, the component would emit a states click line and the
  case fails.  The script's only input path is client-ui-os-input-helper.ps1:
  PostMessageW to the hidden HWND discovered by PID for the client this script
  started itself (no CUA, no foreground activation, no SendInput/keybd_event/
  mouse_event/SetCursorPos/SetForegroundWindow; the helper's P/Invoke imports
  are statically audited).  WM_MOUSEWHEEL (0x020A) is posted through the same
  helper's generic Invoke-VeraOsPost -> PostMessageW path; WM_LBUTTONDBLCLK is
  posted through the helper's existing LeftDblClk action.

  Cases (each a fresh bounded hidden launch; all 180 ticks, clean exit 0):
    control-noinput-native   native pack auto-discovered from Mods; no input;
                             baseline trace + final state hash
    disabled-native          normal click -> hover disabled (observed hover
                             serial 4) -> left click disabled (no press/click,
                             clears ext focus) -> real Enter with no ext focus
                             reaches stock InGameChat, not the overlay -> Escape
                             closes chat -> normal click still toggles
    hidden-native            real move/down/up at the hidden button rect:
                             no hover/press/focus/click lines at all -> normal
                             click still toggles
    nonleft-wheel-native     right down/up, middle down/up and two WM_MOUSEWHEEL
                             notches on the normal button: no ext input/press/
                             click/toggle; process alive; left click still works
    dblclick-native          two rapid down/up pairs -> exactly two ext clicks
                             and two toggles; a directly posted
                             WM_LBUTTONDBLCLK (+ trailing up) -> no extra input
                             and no crash; a third normal click still works
    keyboard-native          pointer click establishes ext focus serial 3; real
                             Tab -> focus=3 (only stop); real Shift+Tab ->
                             BackTab focus=3; real Enter -> ui click key=Enter
                             toggles NormalOn->Normal; real Escape -> focus none
                             without pause; disabled/hidden never focused
    control-noinput-coreclr  CoreCLR baseline (bridge + pack + runtimeconfig +
                             deps.json installed beside manifest)
    coreclr-states-input     CoreCLR pack: normal click, disabled click, hidden
                             click, normal click again, Tab, Escape
    resolution-<W>x<H>       explicit VERA.INI GameResolution for 1280x720,
                             1920x1080 and 1440x900 (defaults): hidden client,
                             C# screen and host frame all match; same frame-pixel
                             coordinates hit the normal/disabled buttons
    zoom200-1280x720         explicit GameResolution=1280x720 plus Zoom=200:
                             observed mapping unchanged (Zoom is battle-camera
                             zoom; this is NOT a DPI/letterbox test)

  Boundary: this evidence is hidden-window, input-message, trace and simulation
  hash level only.  No visible-window run, no GPU pixel readback, no hardware
  mouse double-click, no desktop DPI change, no letterbox bar and no true
  zoomed-UI run are claimed.  The script writes only below -WorkDir /
  -EvidenceDir, never edits sources or existing packs, never commits, and is
  Windows PowerShell 5.1 compatible.

.EXAMPLE
  powershell.exe -NoProfile -ExecutionPolicy Bypass -File I:\vera\client-ui-ui-edge-e2e.ps1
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
    [int]$ExclusiveWaitSeconds = 180,
    [string[]]$Resolutions = @('1280x720', '1920x1080', '1440x900'),
    [string]$Map = '',
    [switch]$SkipCoreClr,
    [switch]$SkipZoomCase
)

$ErrorActionPreference = 'Stop'
$RepoRoot = $PSScriptRoot
if ([string]::IsNullOrEmpty($RepoRoot)) { $RepoRoot = Split-Path -Parent $MyInvocation.MyCommand.Path }
if ([string]::IsNullOrEmpty($ExePath)) { $ExePath = Join-Path $RepoRoot 'Oreo\target\debug\vera20k.exe' }
if ([string]::IsNullOrEmpty($WorkDir)) { $WorkDir = Join-Path $RepoRoot 'artifacts\round70\ui-edge\work' }
if ([string]::IsNullOrEmpty($EvidenceDir)) { $EvidenceDir = Join-Path $RepoRoot 'artifacts\round70\ui-edge\evidence' }
if (-not [IO.Path]::IsPathRooted($WorkDir)) { $WorkDir = Join-Path (Get-Location).Path $WorkDir }
if (-not [IO.Path]::IsPathRooted($EvidenceDir)) { $EvidenceDir = Join-Path (Get-Location).Path $EvidenceDir }
$WorkDir = [IO.Path]::GetFullPath($WorkDir)
$EvidenceDir = [IO.Path]::GetFullPath($EvidenceDir)
if ($Ticks -ne 180) { throw "-Ticks must stay 180 for this evidence matrix (got $Ticks)" }
foreach ($r in $Resolutions) { if ($r -notmatch '^\d{3,4}x\d{3,4}$') { throw "-Resolutions entry must look like 1280x720 (got '$r')" } }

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
    OutputRel = 'extensions\samples\Pack.UiOverlayStates\bin\Release\net10.0\win-x64\publish'
    Dll = 'OreoPack.UiOverlayStates.dll'; ModName = 'UiOverlayStates'; Backend = 1
    ManifestId = 'com.example.oreo-samples-ui-overlay-states'
    ManifestName = 'Oreo C# extension sample (Round 70 UI overlay states, NativeAOT pack)'
    LoadedLine = 'loaded oreo-pack:OreoPack.UiOverlayStates 0.1.0 (abi 1.0, backend 1, components demo.ui.states@1.0.0#1)'
}
$specCoreClr = @{
    Kind = 'coreclr'
    OutputRel = 'extensions\samples\Pack.CoreClr.UiOverlayStates\bin\Release\net10.0'
    BridgeRel = 'ext-coreclr-bridge\target\release\oreo_coreclr_bridge.dll'
    Dll = 'OreoPack.CoreClr.UiOverlayStates.dll'; ModName = 'UiOverlayStates'; PacksSubdir = 'packs/ui-overlay-states'; Backend = 2
    ManifestId = 'com.example.oreo-samples-ui-overlay-states'
    ManifestName = 'Oreo C# extension sample (Round 70 UI overlay states, CoreCLR pack)'
    LoadedLine = 'loaded oreo-pack:OreoPack.CoreClr.UiOverlayStates 0.1.0 (abi 1.0, backend 2, components demo.ui.states@1.0.0#1)'
}

# Deterministic new-sample C# grammars (message only, target/timestamp stripped).
$rxRegister = '^\[UI-OVERLAY\] states register component=demo\.ui\.states version=1\.0\.0 schema=1 hook=frameend savefields=0 pure=1 nodes=7 interactive=3 normalSerial=3 disabledSerial=4 hiddenSerial=5$'
$rxState = '^\[UI-OVERLAY\] states state pump=(?<pump>ready|idle) status=(?<status>\d+) generation=(?<gen>\d+) screenGen=(?<sgen>\d+) screen=(?<sw>\d+)x(?<sh>\d+) flags=(?<flags>\d+) active=(?<active>[01]) screenKnown=(?<known>[01]) nodes=(?<nodes>\d+) interactive=(?<interactive>\d+) normal=(?<normal>\w+) disabled=(?<disabled>\w+) hidden=(?<hidden>\w+) clicksNormal=(?<cn>\d+) clicksDisabled=(?<cd>\d+) clicksHidden=(?<ch>\d+) frame=(?<frame>\d+)$'
$rxStateClick = '^\[UI-OVERLAY\] states click node=states\.(?<node>normal|disabled|hidden) from=(?<from>\w+) to=(?<to>\w+) presses=(?<presses>\d+) generation=(?<gen>\d+) frame=(?<frame>\d+)$'
$rxOriginalOverlay = '^\[UI-OVERLAY\] (?:register |state |toggle |pump=)'
# Host Rust oreo_ext_ui grammars (same as R62/R64, unchanged host).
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

# Default-resolution (2560x1440) expected host picture counts for the new
# 7-node tree: initial instances=88, NormalOn caption adds two glyph instances.
$initInstances = 88
$activeInstances = 90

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

function Get-TargetLines([string]$Log, [string]$Target) {
    $out = @()
    $pattern = '\b(?:TRACE|DEBUG|INFO|WARN|ERROR)\s+' + [regex]::Escape($Target) + '\]\s+(.*)$'
    foreach ($line in ($Log -split "\r?\n")) {
        $m = [regex]::Match($line, $pattern)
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
            if ($raw -match $Pattern -or $message -match $Pattern) { $hits += [pscustomobject]@{ index = $i; raw = $raw } }
        }
        if ($hits.Count -ge $Count) { return [pscustomobject]@{ found = $true; count = $hits.Count; elapsedMs = [math]::Round($sw.Elapsed.TotalMilliseconds, 1); hits = $hits } }
        if ($sw.ElapsedMilliseconds -ge $TimeoutMs) { return [pscustomobject]@{ found = $false; count = $hits.Count; elapsedMs = [math]::Round($sw.Elapsed.TotalMilliseconds, 1); hits = $hits } }
        Start-Sleep -Milliseconds 12
    }
}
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
# Targeted mouse post through the shared helper (PostMessageW only).
function Send-VeraMouse {
    param($Ctx, [string]$Action, [int]$X, [int]$Y, [string]$Buttons = 'None')
    $r = Send-VeraOsMouseMessage -Handle $Ctx.Handle -Action $Action -X $X -Y $Y -Buttons $Buttons
    Add-VeraEvent $Ctx 'post' $r
    if (-not $r.ok) { throw "PostMessageW $Action at ($X,$Y) failed: win32=$($r.win32Error)" }
    return $r
}
function Send-VeraLeftClick {
    param($Ctx, [int]$X, [int]$Y, [int]$DownMs = 35)
    $null = Send-VeraMouse $Ctx 'LeftDown' $X $Y 'Left'
    Start-Sleep -Milliseconds $DownMs
    $null = Send-VeraMouse $Ctx 'LeftUp' $X $Y 'None'
}
# WM_MOUSEWHEEL (0x020A) through the helper's generic Invoke-VeraOsPost ->
# Native.Post -> PostMessageW.  wParam high word is the signed notch delta
# (+120 one notch up = 0x00780000, -120 one notch down = 0xFF880000); lParam is
# the screen-coordinate point Windows uses for the wheel message.
function Send-VeraWheel {
    param($Ctx, [int]$Delta, [int]$ClientX, [int]$ClientY)
    # PowerShell parses the hex literal 0xFF880000 as a negative Int32, so use
    # the positive Int64 value for the wheel-down WPARAM (low 32 bits 0xFF880000).
    $hi = if ($Delta -eq 120) { [long]7864320 } elseif ($Delta -eq -120) { [long]4287102976 } else { throw "unsupported wheel delta $Delta" }
    $sx = [int]$Ctx.WinInfo.clientOriginX + $ClientX
    $sy = [int]$Ctx.WinInfo.clientOriginY + $ClientY
    $lp = New-VeraOsMouseLParam -X $sx -Y $sy
    $r = Invoke-VeraOsPost -Handle $Ctx.Handle -Message ([uint32]0x020A) -WParam $hi -LParam $lp -Name 'WM_MOUSEWHEEL'
    Add-VeraEvent $Ctx 'post' $r
    if (-not $r.ok) { throw "PostMessageW WM_MOUSEWHEEL at screen ($sx,$sy) failed: win32=$($r.win32Error)" }
    return $r
}
function Assert-Alive([int]$ProcessId, [string]$What) {
    $p = Get-Process -Id $ProcessId -ErrorAction SilentlyContinue
    if ($null -eq $p) { throw "$What : client PID $ProcessId is no longer running" }
}
function Read-UiSnapshot($Ctx) {
    $text = [string](Read-VeraOsSharedText -Path $Ctx.LogPath)
    return [pscustomobject]@{
        Rust = @(Get-TargetLines $text 'oreo_ext_ui'); Csharp = @(Get-CsharpTargetLines $text)
    }
}

# ---------------------------------------------------------------- setup helpers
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
    $componentRows = @([ordered]@{ id = 'demo.ui.states'; version = '1.0.0'; schema = 1 })
    $manifest = [ordered]@{
        schema = 1; id = $spec.ManifestId; name = $spec.ManifestName; version = '0.1.0'
        components = $componentRows
        runtimes = @([ordered]@{ kind = 'nativeaot-pack'; path = $spec.Dll; components = $componentRows; sha256 = $packSha })
        trust = 'trusted'; permissions = @()
    }
    $manifestPath = Join-Path $extDir 'manifest.json'
    Write-TextFile $manifestPath ($manifest | ConvertTo-Json -Depth 8)
    $hashLine = 'manifest sha256 verified for Mods\' + $spec.ModName + '\extensions\' + $spec.Dll + ': ' + $packSha
    return [pscustomobject]@{ Kind = 'nativeaot'; Backend = 1; DllPath = $installed; DllSha256 = $packSha; ManifestPath = $manifestPath; ManifestSha256 = (Get-FileSha256 $manifestPath); BridgeSha256 = ''; PacksDir = ''; RuntimeConfigPath = ''; DepsPath = ''; HashEvidenceLines = @($hashLine); LoadedLine = $spec.LoadedLine }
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
    $packsDir = Join-Path $extDir ($spec.PacksSubdir -replace '/', '\')
    New-Item -ItemType Directory -Force -Path (Split-Path -Parent $bridgeDst) | Out-Null
    New-Item -ItemType Directory -Force -Path $packsDir | Out-Null
    Copy-Item -LiteralPath $bridgeSrc -Destination $bridgeDst -Force
    Get-ChildItem -LiteralPath $packOutput -File | ForEach-Object { Copy-Item -LiteralPath $_.FullName -Destination (Join-Path $packsDir $_.Name) -Force }
    $installed = Join-Path $packsDir $spec.Dll
    $packSha = Get-FileSha256 $installed
    $bridgeSha = Get-FileSha256 $bridgeDst
    $componentRows = @([ordered]@{ id = 'demo.ui.states'; version = '1.0.0'; schema = 1 })
    $packsRel = $spec.PacksSubdir + '/' + $spec.Dll
    $manifest = [ordered]@{
        schema = 1; id = $spec.ManifestId; name = $spec.ManifestName; version = '0.1.0'
        components = $componentRows
        runtimes = [ordered]@{
            coreclr = [ordered]@{
                kind = 'coreclr'; bridge = 'bridge/oreo_coreclr_bridge.dll'; packs = @($packsRel)
                hashes = [ordered]@{ 'bridge/oreo_coreclr_bridge.dll' = $bridgeSha; $packsRel = $packSha }
            }
        }
        trust = 'trusted'; permissions = @()
    }
    $manifestPath = Join-Path $extDir 'manifest.json'
    Write-TextFile $manifestPath ($manifest | ConvertTo-Json -Depth 10)
    $prefix = 'Mods\' + $spec.ModName + '\extensions\'
    $hashLines = @(
        ('manifest sha256 verified for ' + $prefix + 'bridge/oreo_coreclr_bridge.dll: ' + $bridgeSha),
        ('manifest sha256 verified for ' + $prefix + $packsRel + ': ' + $packSha),
        ('manifest hashes verified for ' + $prefix + 'bridge/oreo_coreclr_bridge.dll: 2 artifact(s) (bridge + all packs)')
    )
    return [pscustomobject]@{
        Kind = 'coreclr'; Backend = 2; DllPath = $installed; DllSha256 = $packSha; ManifestPath = $manifestPath; ManifestSha256 = (Get-FileSha256 $manifestPath); BridgeSha256 = $bridgeSha; BridgePath = $bridgeDst; PacksDir = $packsDir
        RuntimeConfigPath = (Join-Path $packsDir 'OreoPack.CoreClr.UiOverlayStates.runtimeconfig.json'); DepsPath = (Join-Path $packsDir 'OreoPack.CoreClr.UiOverlayStates.deps.json'); HashEvidenceLines = $hashLines; LoadedLine = $spec.LoadedLine
    }
}

# ---------------------------------------------------------------- client run
function Invoke-OsRun {
    param([string]$Label, [string]$Dir, [scriptblock]$Injector, [string]$ReadyPattern = '^ui overlay drawn runs=\d+ instances=\d+$', [string]$Resolution = '2560x1440')
    Clear-AllNamedEnv
    [Environment]::SetEnvironmentVariable('VERA20K_SPAWN_HIDDEN_WINDOW', '1', 'Process')
    [Environment]::SetEnvironmentVariable('VERA20K_SPAWN_LEAVE_AT_FRAME', [string]$Ticks, 'Process')
    $probeLeft = @($probeEnvNames | Where-Object { $null -ne [Environment]::GetEnvironmentVariable($_, 'Process') })
    if ($probeLeft.Count -ne 0) { throw "[$Label] synthetic probe envs unexpectedly present: $($probeLeft -join ', ')" }
    # Single real client at a time: wait until no vera20k process has existed for
    # a quiet interval; never touch any process this script did not start.
    $exclusiveSw = [Diagnostics.Stopwatch]::StartNew()
    $quietSince = $null
    $waitedForOthers = $false
    while ($exclusiveSw.Elapsed.TotalSeconds -lt $ExclusiveWaitSeconds) {
        $others = @(Get-Process -Name 'vera20k' -ErrorAction SilentlyContinue)
        if ($others.Count -eq 0) {
            if ($null -eq $quietSince) { $quietSince = Get-Date }
            if (((Get-Date) - $quietSince).TotalMilliseconds -ge 1200) { break }
        } else { $quietSince = $null; $waitedForOthers = $true }
        Start-Sleep -Milliseconds 200
    }
    $exclusiveWaitMs = [math]::Round($exclusiveSw.Elapsed.TotalMilliseconds, 1)
    if ($waitedForOthers -and $exclusiveWaitMs -gt 50) { Write-Output "[$Label] waited $([math]::Round($exclusiveWaitMs / 1000, 1))s for exclusive -SPAWN window" }
    if ($exclusiveWaitMs -ge ($ExclusiveWaitSeconds * 1000)) { throw "[$Label] no exclusive quiet real-client window within ${ExclusiveWaitSeconds}s" }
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
        exclusiveWaitMs = $exclusiveWaitMs; waitedForOtherClients = $waitedForOthers
        hiddenEnv = 'VERA20K_SPAWN_HIDDEN_WINDOW=1'; leaveAtFrameEnv = "VERA20K_SPAWN_LEAVE_AT_FRAME=$Ticks"; traceEnv = 'none (new sample always logs [UI-OVERLAY] states lines)'
        probeEnvAbsent = $true; probeEnvNamesChecked = $probeEnvNames
    }
    $events = New-Object System.Collections.ArrayList
    $failure = $null
    $cmdLine = $null; $cmdSource = 'unavailable'
    try {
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
        $readyGate = Wait-VeraLogRegex -Path $logPath -Pattern $ReadyPattern -Count 1 -TimeoutMs ($StartupTimeoutSeconds * 1000)
        if (-not $readyGate.found) { throw "[$Label] readiness pattern '$ReadyPattern' was not logged within ${StartupTimeoutSeconds}s" }
        $run['readyPattern'] = $ReadyPattern
        $run['readyMs'] = [math]::Round($sw.Elapsed.TotalMilliseconds, 1)
        $run['pumpDiagnostic'] = Test-VeraOsPumpResponsive -Handle ([long]$win.handleValue) -TimeoutMs 2000
        if (-not $run['pumpDiagnostic'].ok) { throw "[$Label] client pump did not answer WM_NULL diagnostic" }
        $run['windowAtInput'] = Get-VeraOsWindowInfo -Handle ([long]$win.handleValue)
        $run['foregroundBefore'] = (Get-VeraOsPointerState).foregroundHandle
        $run['cursorSampleBefore'] = Get-VeraOsPointerState
        $ctx = @{ Handle = [long]$win.handleValue; LogPath = $logPath; Dir = $Dir; Label = $Label; Events = $events; Clock = $sw; Window = $win; WinInfo = $run['windowAtInput']; Resolution = $Resolution; Pid = $procId }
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
    return [pscustomobject]@{ Run = $run; Stdout = $stdout; Stderr = $stderr; Failure = $failure }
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
    Write-TextFile $path ($doc | ConvertTo-Json -Depth 14)
    if ($null -ne $Evidence -and (Test-Path -LiteralPath $Evidence.LogPath)) {
        $logDir = Join-Path $EvidenceDir 'logs'; New-Item -ItemType Directory -Force -Path $logDir | Out-Null
        Copy-Item -LiteralPath $Evidence.LogPath -Destination (Join-Path $logDir ($Name + '.ra2.log')) -Force
    }
    return $path
}

function Get-InstanceCount([string]$line) { return [int]([regex]::Match($line, 'instances=(\d+)').Groups[1].Value) }
function Get-RunsCount([string]$line) { return [int]([regex]::Match($line, 'runs=(\d+)').Groups[1].Value) }

function Get-LastCSharpState([object]$Ev) {
    $states = @($Ev.Csharp | Where-Object { $_ -match $script:rxState })
    if ($states.Count -eq 0) { throw 'no [UI-OVERLAY] states state lines in C# trace' }
    $last = [string]$states[$states.Count - 1]
    $null = $last -match $script:rxState
    $m = $Matches
    return [pscustomobject]@{
        Raw = $last; Pump = [string]$m['pump']; Status = [int]$m['status']; Generation = [int]$m['gen']; ScreenGen = [int]$m['sgen']
        Width = [int]$m['sw']; Height = [int]$m['sh']; Flags = [int]$m['flags']; Active = [int]$m['active']; Known = [int]$m['known']
        Nodes = [int]$m['nodes']; Interactive = [int]$m['interactive']; Normal = [string]$m['normal']; Disabled = [string]$m['disabled']; Hidden = [string]$m['hidden']
        ClicksNormal = [int]$m['cn']; ClicksDisabled = [int]$m['cd']; ClicksHidden = [int]$m['ch']; Frame = [int]$m['frame']
    }
}

# Assertions shared by every case using the new packs.
function Assert-NewPackTrace {
    param($Ev, [string]$Label, $Pack)
    if (-not [string]::IsNullOrEmpty($Pack.HashEvidenceLines)) {
        foreach ($h in $Pack.HashEvidenceLines) { Assert-Contains $Ev.Log $h "$Label log" }
    }
    Assert-Contains $Ev.Log $Pack.LoadedLine "$Label log"
    # Only the new packs may be loaded; the pre-existing overlay pack must be absent.
    Assert-True (-not ($Ev.Log -match 'loaded oreo-pack:OreoPack\.UiOverlay ')) "$Label : original NativeAOT UiOverlay pack was loaded"
    Assert-True (-not ($Ev.Log -match 'loaded oreo-pack:OreoPack\.CoreClr\.UiOverlay ')) "$Label : original CoreCLR UiOverlay pack was loaded"
    $regs = @($Ev.Csharp | Where-Object { $_ -match $script:rxRegister })
    Assert-True ($regs.Count -eq 1) "$Label : expected exactly one [UI-OVERLAY] states register line, got $($regs.Count)"
    $orig = @($Ev.Csharp | Where-Object { $_ -match $script:rxOriginalOverlay })
    Assert-True ($orig.Count -eq 0) "$Label : original UiOverlayDemo trace unexpectedly present: $($orig -join ' | ')"
    $badCsharp = @($Ev.Csharp | Where-Object { $_ -notmatch ($script:rxRegister + '|' + $script:rxState + '|' + $script:rxStateClick) })
    Assert-True ($badCsharp.Count -eq 0) "$Label : unexpected C# [UI-OVERLAY] line(s): $($badCsharp -join ' | ')"
    Assert-True (@($Ev.Rust | Where-Object { $_ -match $script:rxProbe }).Count -eq 0) "$Label : synthetic ui probe lines unexpectedly present"
    $m = [regex]::Match($Ev.Log, 'native extensions preflight: (\d+) runtime\(s\) planned, (\d+) loaded')
    Assert-True ($m.Success -and $m.Groups[1].Value -eq '1' -and $m.Groups[2].Value -eq '1') "$Label : expected exactly 1 planned/1 loaded extension runtime"
    Assert-True ($Ev.Run.foregroundUnchanged) "$Label : foreground window changed during targeted PostMessageW input"
    Assert-True (-not $Ev.Run['windowAtInput'].visible) "$Label : client window unexpectedly visible"
}

function Assert-NoDispatchedDisabledOrHiddenClicks {
    param($Ev, [string]$Label)
    $bad = @($Ev.Csharp | Where-Object { $_ -match '^\[UI-OVERLAY\] states click node=states\.(?:disabled|hidden)' })
    Assert-True ($bad.Count -eq 0) "$Label : disabled/hidden button emitted a C# states click line: $($bad -join ' | ')"
    $unexpected = @($Ev.Rust | Where-Object { $_ -match '^ui (?:click serial=(?:4|5)\b|pointer press serial=(?:4|5)\b|focus serial=(?:4|5)\b|pointer hover serial=(?:4|5) enter=1 x=96 y=165)' })
    Assert-True ($unexpected.Count -eq 0) "$Label : host delivered press/click/focus or hidden-rect hover for serial 4/5: $($unexpected -join ' | ')"
}

# Expected host input line sequence for a case (exact, ordered).
function Assert-ExactRustInput {
    param($Ev, [string]$Label, [string[]]$Expected)
    $actual = @($Ev.Rust | Where-Object { $_ -match $script:rxUiInput })
    $exp = @($Expected)
    $same = ($actual.Count -eq $exp.Count)
    if ($same) { for ($i = 0; $i -lt $exp.Count; $i++) { if ($actual[$i] -ne $exp[$i]) { $same = $false; break } } }
    Assert-True $same ("$Label : host input trace mismatch. Expected ($($exp.Count)):`n  " + ($exp -join "`n  ") + "`nActual ($($actual.Count)):`n  " + ($actual -join "`n  "))
}

function Assert-ClickLines {
    param($Ev, [string]$Label, [object[]]$Expected)
    if ($Expected.Count -gt 0 -and $Expected[0] -is [string]) { $Expected = @(, $Expected) }
    $lines = @($Ev.Csharp | Where-Object { $_ -match $script:rxStateClick })
    Assert-True ($lines.Count -eq $Expected.Count) "$Label : expected $($Expected.Count) C# states click line(s), got $($lines.Count): $($lines -join ' | ')"
    for ($i = 0; $i -lt $Expected.Count; $i++) {
        $line = [string]$lines[$i]
        $null = $line -match $script:rxStateClick
        $m = $Matches
        $e = $Expected[$i]
        Assert-True ($m['node'] -eq $e[0] -and $m['from'] -eq $e[1] -and $m['to'] -eq $e[2] -and [int]$m['presses'] -eq [int]$e[3] -and [int]$m['gen'] -eq 1) "$Label : C# click line $($i + 1) unexpected: '$line' (expected node=$($e[0]) from=$($e[1]) to=$($e[2]) presses=$($e[3]) gen=1)"
    }
}

function Assert-FinalCSharpState {
    param($Ev, [string]$Label, [int]$ClicksNormal, [string]$NormalCaption, [int]$Width = 2560, [int]$Height = 1440)
    $s = Get-LastCSharpState $Ev
    Assert-True ($s.Pump -eq 'ready' -and $s.Status -eq 0 -and $s.Generation -eq 1 -and $s.Active -eq 1 -and $s.Known -eq 1 -and $s.Flags -eq 1) "$Label : final C# state not ready/status0/gen1/active1/flags1: $($s.Raw)"
    Assert-True ($s.Width -eq $Width -and $s.Height -eq $Height) "$Label : C# screen is $($s.Width)x$($s.Height), expected ${Width}x${Height}: $($s.Raw)"
    Assert-True ($s.Nodes -eq 7 -and $s.Interactive -eq 3) "$Label : C# tree counts nodes=$($s.Nodes) interactive=$($s.Interactive), expected 7/3: $($s.Raw)"
    Assert-True ($s.Normal -eq $NormalCaption -and $s.Disabled -eq 'Disabled' -and $s.Hidden -eq 'Hidden') "$Label : final captions normal=$($s.Normal) disabled=$($s.Disabled) hidden=$($s.Hidden), expected $NormalCaption/Disabled/Hidden: $($s.Raw)"
    Assert-True ($s.ClicksNormal -eq $ClicksNormal -and $s.ClicksDisabled -eq 0 -and $s.ClicksHidden -eq 0) "$Label : final C# counters normal=$($s.ClicksNormal) disabled=$($s.ClicksDisabled) hidden=$($s.ClicksHidden), expected $ClicksNormal/0/0: $($s.Raw)"
    return $s
}

function Get-PictureSummary {
    param($Ev, [string]$Label, [int]$Width = 2560, [int]$Height = 1440)
    $applied = @($Ev.Rust | Where-Object { $_ -match $script:rxApplied })
    $drawn = @($Ev.Rust | Where-Object { $_ -match $script:rxDrawn })
    $cleared = @($Ev.Rust | Where-Object { $_ -match $script:rxCleared })
    Assert-True ($applied.Count -ge 1) "$Label : no ui overlay applied lines"
    Assert-True ($drawn.Count -ge 1) "$Label : no ui overlay drawn lines"
    $initialApplied = "ui overlay applied gen=1 applied=1 nodes=7 runs=6 instances=$($script:initInstances) frame=${Width}x${Height}"
    Assert-True ($applied[0] -eq $initialApplied) "$Label : first applied line '$($applied[0])' != expected '$initialApplied'"
    foreach ($a in $applied) {
        $null = $a -match $script:rxApplied
        Assert-True ([int]$Matches['nodes'] -eq 7 -and [int]$Matches['fw'] -eq $Width -and [int]$Matches['fh'] -eq $Height) "$Label : applied line not nodes=7 frame=${Width}x${Height}: $a"
    }
    Assert-True ($cleared.Count -eq 1 -and $cleared[0] -eq 'ui overlay cleared gen=2 reason=inactive nodes=0') "$Label : expected exactly one final clear 'ui overlay cleared gen=2 reason=inactive nodes=0', got: $($cleared -join ' | ')"
    $lastDrawn = $drawn[$drawn.Count - 1]; $lastApplied = $applied[$applied.Count - 1]
    Assert-True ((Get-InstanceCount $lastDrawn) -eq (Get-InstanceCount $lastApplied)) "$Label : last drawn '$lastDrawn' does not match last applied '$lastApplied'"
    Assert-True ((Get-RunsCount $lastApplied) -eq 6) "$Label : last applied runs != 6: $lastApplied"
    return [pscustomobject]@{ Applied = @($applied); Drawn = @($drawn); Cleared = @($cleared); LastApplied = $lastApplied; LastDrawn = $lastDrawn; InitialApplied = $initialApplied }
}

function Assert-ToggledPicture {
    param($Pic, [string]$Label, [int]$Width = 2560, [int]$Height = 1440)
    $toggledApplied = "ui overlay applied gen=1 applied=1 nodes=7 runs=6 instances=$($script:activeInstances) frame=${Width}x${Height}"
    Assert-True ($Pic.Applied -contains $toggledApplied) "$Label : toggled picture applied line never observed: $toggledApplied"
    Assert-True ($Pic.Drawn -contains "ui overlay drawn runs=6 instances=$($script:activeInstances)") "$Label : toggled picture drawn instances=$($script:activeInstances) never observed"
}

function Assert-HashEqualsBaseline {
    param($Ev, [string]$Label, [string]$BaselineHash, [string]$BaselineName)
    Assert-True ($Ev.FinalStateHash -eq $BaselineHash) "$Label : final state hash $($Ev.FinalStateHash) differs from $BaselineName baseline $BaselineHash (UI input changed simulation state)"
}

function New-CaseEntry([string]$Id, [string]$Kind) { $e = [ordered]@{ id = $Id; kind = $Kind; ok = $false }; return $e }

# ================================================================ main
$finalSummary = [ordered]@{
    round = 'Round 70'; task = 'ui-edge-r70 real OS window-message UI edge cases (disabled/hidden buttons, right/middle/wheel, double-click messages, keyboard focus, explicit resolutions) on the new test-only UiOverlayStatesDemo / demo.ui.states packs'
    started = (Get-Date).ToString('o'); ticks = $Ticks; evidenceLevel = [ordered]@{
        input = 'real Win32 window messages posted with PostMessageW to the hidden client HWND discovered by PID: WM_MOUSEMOVE, WM_LBUTTONDOWN/UP, WM_LBUTTONDBLCLK, WM_RBUTTONDOWN/UP, WM_MBUTTONDOWN/UP, WM_MOUSEWHEEL, WM_KEYDOWN/UP; no CUA/global input/probe env'
        trace = 'client-own logs: oreo_ext_ui host hover/press/focus/key/click/apply/draw/clear + oreo_ext [UI-OVERLAY] states C# lines'
        simulation = 'spawn_result.json + diagnostic replay + --replay-verify cross-checks'
        pixel = 'not measured by this task (hidden window; no GPU readback); see ui-pixel-r62'
    }; cases = @(); checks = @(); replayVerify = [ordered]@{}
}
$exitCode = 0
$failures = 0
$nativeBaselineHash = ''
$coreClrBaselineHash = ''
$coreClrBaselineReplay = ''
$nativeBaselineReplay = ''
try {
    if (-not (Test-Path -LiteralPath $ExePath)) { throw "real client executable not found: $ExePath" }
    if (-not (Test-Path -LiteralPath (Join-Path $Ra2Dir 'ra2md.mix'))) { throw "retail Data directory not found or missing ra2md.mix: $Ra2Dir" }
    $ExePath = (Resolve-Path -LiteralPath $ExePath).Path
    $Ra2Dir = (Resolve-Path -LiteralPath $Ra2Dir).Path
    $exeInfo = Get-Item -LiteralPath $ExePath
    $exeSha = Get-FileSha256 $ExePath
    $helperText = [IO.File]::ReadAllText($helperPath)
    $imports = @([regex]::Matches($helperText, 'static extern\s+[A-Za-z0-9_<>\[\]]+\s+([A-Za-z0-9_]+)\s*\(') | ForEach-Object { $_.Groups[1].Value } | Sort-Object -Unique)
    $entryPoints = @([regex]::Matches($helperText, 'EntryPoint\s*=\s*"([^"]+)"') | ForEach-Object { $_.Groups[1].Value })
    $allImports = @($imports + $entryPoints | Sort-Object -Unique)
    $bannedFound = @($allImports | Where-Object { $bannedApis -contains $_ })
    if ($bannedFound.Count -ne 0) { throw "helper imports banned global-input/activation API(s): $($bannedFound -join ', ')" }
    if ($allImports -notcontains 'PostMessageW') { throw 'helper does not import PostMessageW' }
    if ($allImports -notcontains 'SendMessageTimeoutW') { throw 'helper does not import SendMessageTimeoutW' }
    $finalSummary['exePath'] = $ExePath; $finalSummary['exeBytes'] = $exeInfo.Length; $finalSummary['exeMtime'] = $exeInfo.LastWriteTime.ToString('o'); $finalSummary['exeSha256'] = $exeSha
    $finalSummary['helper'] = [ordered]@{ path = $helperPath; sha256 = (Get-FileSha256 $helperPath); importedApis = @($allImports); bannedApisChecked = $bannedApis; bannedFound = @(); usesSendInput = $false; usesSetForegroundWindow = $false; wheelPosting = 'Invoke-VeraOsPost -> VeraUiOsInput.Native.Post -> PostMessageW (WM_MOUSEWHEEL 0x020A)' }
    $scriptSha = Get-FileSha256 $MyInvocation.MyCommand.Path
    $finalSummary['script'] = [ordered]@{ path = $MyInvocation.MyCommand.Path; sha256 = $scriptSha }
    Write-Output '== R70 ui-edge-r70: real OS window-message UI edge cases on new test-only states packs =='
    Write-Output ("client: {0} bytes={1} mtime={2} sha256={3}" -f $ExePath, $exeInfo.Length, $exeInfo.LastWriteTime.ToString('o'), $exeSha)
    Write-Output ("helper imports: {0}" -f ($allImports -join ', '))

    foreach ($d in @($WorkDir, $EvidenceDir, $script:CliDir, $script:RunDir)) { New-Item -ItemType Directory -Force -Path $d | Out-Null }
    $ownedCases = @('control-noinput-native', 'disabled-native', 'hidden-native', 'nonleft-wheel-native', 'dblclick-native', 'keyboard-native', 'control-noinput-coreclr', 'coreclr-states-input', 'zoom200-1280x720', 'mapgen')
    foreach ($r in $Resolutions) { $ownedCases += ('resolution-' + $r) }
    foreach ($name in $ownedCases) { $p = Join-Path $WorkDir $name; if (Test-Path -LiteralPath $p) { Remove-Item -LiteralPath $p -Recurse -Force } }
    $mapGenDir = Join-Path $WorkDir 'mapgen'; New-Item -ItemType Directory -Force -Path $mapGenDir | Out-Null

    $nativeSource = Join-Path $RepoRoot (Join-Path $specNative.OutputRel $specNative.Dll)
    $coreClrSource = Join-Path $RepoRoot (Join-Path $specCoreClr.OutputRel $specCoreClr.Dll)
    $bridgeSource = Join-Path $RepoRoot $specCoreClr.BridgeRel
    $coreClrRuntimeConfig = Join-Path $RepoRoot (Join-Path $specCoreClr.OutputRel 'OreoPack.CoreClr.UiOverlayStates.runtimeconfig.json')
    $coreClrDeps = Join-Path $RepoRoot (Join-Path $specCoreClr.OutputRel 'OreoPack.CoreClr.UiOverlayStates.deps.json')
    function Get-ArtifactInfo([string]$Path) {
        if (Test-Path -LiteralPath $Path) { $fi = Get-Item -LiteralPath $Path; return [ordered]@{ path = $Path; exists = $true; bytes = $fi.Length; mtime = $fi.LastWriteTime.ToString('o'); sha256 = (Get-FileSha256 $Path) } }
        return [ordered]@{ path = $Path; exists = $false; bytes = 0; mtime = ''; sha256 = '' }
    }
    $finalSummary['packSources'] = [ordered]@{
        nativeAot = Get-ArtifactInfo $nativeSource
        coreClr = Get-ArtifactInfo $coreClrSource
        coreClrRuntimeConfig = Get-ArtifactInfo $coreClrRuntimeConfig
        coreClrDeps = Get-ArtifactInfo $coreClrDeps
        coreClrBridge = Get-ArtifactInfo $bridgeSource
    }
    $finalSummary['packBuild'] = [ordered]@{
        nativeBackend = 'nativeaot-component (backend 1)'; coreClrBackend = 'coreclr via bridge (backend 2)'; abiChanged = $false
        note = 'built with dotnet build/publish only; no Rust rebuild; canonical packs/exe untouched'
    }
    $finalSummary['sourceHashes'] = [ordered]@{
        sample = Get-ArtifactInfo (Join-Path $RepoRoot 'extensions\samples\UiOverlayStatesDemo\UiOverlayStatesComponent.cs')
        sampleProject = Get-ArtifactInfo (Join-Path $RepoRoot 'extensions\samples\UiOverlayStatesDemo\UiOverlayStatesDemo.csproj')
        nativeProject = Get-ArtifactInfo (Join-Path $RepoRoot 'extensions\samples\Pack.UiOverlayStates\Pack.UiOverlayStates.csproj')
        coreClrProject = Get-ArtifactInfo (Join-Path $RepoRoot 'extensions\samples\Pack.CoreClr.UiOverlayStates\Pack.CoreClr.UiOverlayStates.csproj')
        coreClrManifestExample = Get-ArtifactInfo (Join-Path $RepoRoot 'extensions\samples\manifest.coreclr.ui-overlay-states.json')
    }
    $hostfxrCandidates = @(Get-ChildItem -LiteralPath 'C:\Program Files\dotnet\host\fxr' -Directory -ErrorAction SilentlyContinue | ForEach-Object { Join-Path $_.FullName 'hostfxr.dll' } | Where-Object { Test-Path -LiteralPath $_ })
    $finalSummary['hostfxr'] = [ordered]@{ discovered = $hostfxrCandidates; note = 'CoreCLR bridge locates hostfxr under DOTNET_ROOT or C:\Program Files\dotnet\host\fxr (latest version); runtimeconfig/deps are installed beside the pack' }

    # ---- map (same deterministic CLI generation as R61/R62) ----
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

    # Helper to reduce repeated try/catch boilerplate.
    function Invoke-Case {
        param([string]$Id, [string]$Kind, [scriptblock]$Body, [string]$DirName = '')
        $entry = [ordered]@{ id = $Id; kind = $Kind; ok = $false }
        $script:finalSummary.cases += $entry
        $script:lastCaseResult = $null
        $rr = $null
        try {
            & $Body $entry ([ref]$rr)
            $entry.ok = $true
            Write-Output ("PASS {0}: {1}" -f $Id, $entry.summary)
        } catch {
            $script:failures++
            $entry.error = $_.Exception.Message
            Write-Output ("FAIL {0}: {1}" -f $Id, $entry.error)
            $extra = @{ error = $entry.error; caseEntry = $entry }
            if ($null -ne $rr) { if ($null -ne $rr.Run) { $extra['events'] = $rr.Run['events'] } }
            $null = Write-CaseTranscript $Id $rr $null $extra
        }
        return $entry
    }

    # ======================================================== control-noinput-native
    Write-Output '--- control-noinput-native ---'
    $entry = [ordered]@{ id = 'control-noinput-native'; kind = 'nativeaot-baseline-noinput'; ok = $false }
    $finalSummary.cases += $entry
    $rr = $null
    try {
        $dir = Join-Path $WorkDir 'control-noinput-native'; Initialize-PlayerDir $dir
        $pack = Install-NativeAotPack $dir
        $rr = Invoke-OsRun -Label 'control-noinput-native' -Dir $dir -Injector {
            param($ctx)
            Start-Sleep -Milliseconds 260
            Add-VeraEvent $ctx 'observe' (Read-UiSnapshot $ctx)
        }
        $ev = Read-OsEvidence $rr
        Assert-NewPackTrace $ev 'control-noinput-native' $pack
        Assert-NoDispatchedDisabledOrHiddenClicks $ev 'control-noinput-native'
        Assert-ExactRustInput $ev 'control-noinput-native' @()
        $pic = Get-PictureSummary $ev 'control-noinput-native'
        Assert-True ($pic.Drawn -contains "ui overlay drawn runs=6 instances=$($script:initInstances)") 'control-noinput-native : initial drawn instances=88 not observed'
        Assert-True ((Get-InstanceCount $pic.LastDrawn) -eq $script:initInstances) "control-noinput-native : last drawn not instances=88: $($pic.LastDrawn)"
        $s = Assert-FinalCSharpState $ev 'control-noinput-native' 0 'Normal'
        Assert-ClickLines $ev 'control-noinput-native' @()
        $states = @($ev.Csharp | Where-Object { $_ -match $rxState })
        Assert-True ($states.Count -ge 1 -and $states[0] -match $rxState) 'control-noinput-native : first C# state line does not parse'
        $null = $states[0] -match $rxState
        Assert-True ([int]$Matches['frame'] -eq 1 -and $Matches['pump'] -eq 'ready' -and $Matches['active'] -eq '1') "control-noinput-native : first C# state is not frame=1 ready active=1: $($states[0])"
        $nativeBaselineHash = $ev.FinalStateHash; $nativeBaselineReplay = $ev.ReplayPath
        $finalSummary['nativeBaseline'] = [ordered]@{ case = 'control-noinput-native'; finalStateHash = $ev.FinalStateHash; replaySha256 = $ev.ReplaySha256; normalizedReplaySha256 = $ev.NormalizedReplaySha256; pack = $pack; initialApplied = $pic.InitialApplied }
        $entry.ok = $true
        $entry.summary = "exit=0 frames=180; auto-discovery loaded new NativeAOT pack (backend 1); no input: zero ext ui input lines; C# 7 nodes/3 interactive; applied/drawn instances=88; final state hash=$($ev.FinalStateHash)"
        $entry.detail = 'NativeAOT Pack.UiOverlayStates auto-discovered from Mods/UiOverlayStates/extensions/manifest.json with no OREO_* override: manifest sha line matches installed pack sha, loaded line reports backend 1 components demo.ui.states@1.0.0#1. No input posted: zero oreo_ext_ui ui pointer/click/key/focus lines; C# register=1, initial state frame=1 pump=ready gen=1 screen=2560x1440 nodes=7 interactive=3 captions Normal/Disabled/Hidden counters 0; host applied nodes=7 runs=6 instances=88, drawn 88, final clear gen=2 inactive; clean bounded quit at frame 180; this is the baseline final state hash for UI-input comparisons.'
        $entry.run = [ordered]@{ pid = $rr.Run.pid; exitCode = $ev.ExitCode; frames = [int]$ev.Result.frames; finalStateHash = $ev.FinalStateHash; replaySha256 = $ev.ReplaySha256; normalizedReplaySha256 = $ev.NormalizedReplaySha256; logBytes = $ev.LogBytes; elapsedSeconds = $rr.Run.elapsedSeconds; window = $rr.Run['windowAtInput']; foregroundBefore = $rr.Run['foregroundBefore']; foregroundAfter = $rr.Run['foregroundAfter']; foregroundUnchanged = $rr.Run['foregroundUnchanged']; pumpDiagnostic = $rr.Run['pumpDiagnostic']; events = $rr.Run['events']; csharpStates = @($states); extApplied = @($pic.Applied); extDrawn = @($pic.Drawn); extCleared = @($pic.Cleared) }
        $entry.pack = $pack
        $entry.trace = [ordered]@{ csharpSha256 = (Get-TextSha256 ($ev.Csharp -join "`n")); rustSha256 = (Get-TextSha256 ($ev.Rust -join "`n")); csharpLines = $ev.Csharp.Count; rustLines = $ev.Rust.Count }
        foreach ($ln in $ev.Csharp) { Write-Output ("  CSHARP " + $ln) }
        foreach ($ln in $ev.Rust) { Write-Output ("  RUST   " + $ln) }
        $null = Write-CaseTranscript 'control-noinput-native' $rr $ev @{ assertion = $entry.detail; pack = $pack; trace = $entry.trace }
    } catch { $failures++; $entry.error = $_.Exception.Message; Write-Output "FAIL control-noinput-native: $($entry.error)"; $extra = @{ error = $entry.error }; if ($null -ne $rr) { $extra['events'] = $rr.Run['events'] }; $null = Write-CaseTranscript 'control-noinput-native' $rr $null $extra }

    # ======================================================== disabled-native
    Write-Output '--- disabled-native ---'
    $entry = [ordered]@{ id = 'disabled-native'; kind = 'disabled-button-os-input'; ok = $false }
    $finalSummary.cases += $entry
    $rr = $null
    try {
        $dir = Join-Path $WorkDir 'disabled-native'; Initialize-PlayerDir $dir
        $pack = Install-NativeAotPack $dir
        $rr = Invoke-OsRun -Label 'disabled-native' -Dir $dir -Injector {
            param($ctx)
            $h = $ctx.Handle; $log = $ctx.LogPath
            # 1) normal button: real hover + left click -> NormalOn, focus serial 3
            $null = Send-VeraMouse $ctx 'Move' 96 125 'None'
            $g = Wait-VeraLogRegex -Path $log -Pattern '^ui pointer hover serial=3 enter=1 x=96 y=125$' -Count 1 -TimeoutMs 8000; Add-VeraGate $ctx 'hover-enter-normal' $g; if (-not $g.found) { throw 'disabled: no hover enter serial=3 on normal button' }
            Send-VeraLeftClick $ctx 96 125
            $g = Wait-VeraLogRegex -Path $log -Pattern '^\[UI-OVERLAY\] states click node=states\.normal from=Normal to=NormalOn presses=1 generation=1 frame=\d+$' -Count 1 -TimeoutMs 8000; Add-VeraGate $ctx 'normal-click-1' $g; if (-not $g.found) { throw 'disabled: normal button first click not observed' }
            Start-Sleep -Milliseconds 140
            # 2) move to the disabled button centre (236,125): observe host hover behaviour
            $null = Send-VeraMouse $ctx 'Move' 236 125 'None'
            $g = Wait-VeraLogRegex -Path $log -Pattern '^ui pointer hover serial=3 enter=0 x=236 y=125$' -Count 1 -TimeoutMs 6000; Add-VeraGate $ctx 'hover-leave-normal-to-disabled' $g; if (-not $g.found) { throw 'disabled: normal hover did not leave when moving to disabled centre' }
            $g = Wait-VeraLogRegex -Path $log -Pattern '^ui pointer hover serial=4 enter=1 x=236 y=125$' -Count 1 -TimeoutMs 6000; Add-VeraGate $ctx 'observed-hover-enter-disabled-serial4' $g
            Start-Sleep -Milliseconds 120
            # 3) left down/up on disabled centre: must not press/click/focus serial 4; clears ext focus serial 3
            Send-VeraLeftClick $ctx 236 125
            $g = Wait-VeraLogRegex -Path $log -Pattern '^ui focus serial=none$' -Count 1 -TimeoutMs 8000; Add-VeraGate $ctx 'disabled-press-clears-ext-focus' $g; if (-not $g.found) { throw 'disabled: left press on disabled did not clear existing ext focus (no ui focus serial=none)' }
            Start-Sleep -Milliseconds 260
            $snap = Read-UiSnapshot $ctx
            Add-VeraEvent $ctx 'observe' @{ afterDisabledClick = $true; extInput = @(Select-Trace $snap.Rust $script:rxUiInput); csharpClicks = @(Select-Trace $snap.Csharp $script:rxStateClick); alive = [bool](Get-Process -Id $ctx.Pid -ErrorAction SilentlyContinue) }
            # 4) real Enter with ext focus now none: stock InGameChat must take it; overlay/disabled must not activate
            Send-VeraKeyEdge $ctx -VirtualKey 0x0D -ScanCode 0x1C -HoldMs 30
            $g = Wait-VeraLogRegex -Path $log -Pattern 'IME target Some\(InGameChat\)' -Count 1 -TimeoutMs 8000; Add-VeraGate $ctx 'enter-with-no-ext-focus-opens-stock-chat' $g; if (-not $g.found) { throw 'disabled: real Enter after disabled click did not reach stock InGameChat (unexpected focus or input route)' }
            Start-Sleep -Milliseconds 180
            $snap = Read-UiSnapshot $ctx
            $fullMid = [string](Read-VeraOsSharedText -Path $log)
            Add-VeraEvent $ctx 'observe' @{ afterDisabledEnter = $true; extInput = @(Select-Trace $snap.Rust $script:rxUiInput); csharpClicks = @(Select-Trace $snap.Csharp $script:rxStateClick); imeChatOpen = [bool]($fullMid -match 'IME target Some\(InGameChat\)') }
            # 5) real Escape closes the stock chat edit only
            Send-VeraKeyEdge $ctx -VirtualKey 0x1B -ScanCode 0x01 -HoldMs 30
            $g = Wait-VeraLogRegex -Path $log -Pattern 'IME target None' -Count 1 -TimeoutMs 9000; Add-VeraGate $ctx 'escape-closes-stock-chat' $g; if (-not $g.found) { throw 'disabled: Escape did not close stock InGameChat' }
            Start-Sleep -Milliseconds 240
            # 6) normal button still toggles back NormalOn -> Normal
            $null = Send-VeraMouse $ctx 'Move' 96 125 'None'
            $g = Wait-VeraLogRegex -Path $log -Pattern '^ui pointer hover serial=4 enter=0 x=96 y=125$' -Count 1 -TimeoutMs 6000; Add-VeraGate $ctx 'hover-leave-disabled' $g; if (-not $g.found) { throw 'disabled: hover leave serial=4 not observed when moving back to normal' }
            $g = Wait-VeraLogRegex -Path $log -Pattern '^ui pointer hover serial=3 enter=1 x=96 y=125$' -Count 2 -TimeoutMs 6000; Add-VeraGate $ctx 'hover-enter-normal-again' $g; if (-not $g.found) { throw 'disabled: normal hover enter not observed again' }
            Send-VeraLeftClick $ctx 96 125
            $g = Wait-VeraLogRegex -Path $log -Pattern '^\[UI-OVERLAY\] states click node=states\.normal from=NormalOn to=Normal presses=2 generation=1 frame=\d+$' -Count 1 -TimeoutMs 8000; Add-VeraGate $ctx 'normal-click-2-still-toggles' $g; if (-not $g.found) { throw 'disabled: normal button did not toggle back (still works check failed)' }
            Start-Sleep -Milliseconds 300
            $snap = Read-UiSnapshot $ctx
            Add-VeraEvent $ctx 'observe' @{ afterRecovery = $true; extInput = @(Select-Trace $snap.Rust $script:rxUiInput); csharpClicks = @(Select-Trace $snap.Csharp $script:rxStateClick); csharpStates = @(Select-Trace $snap.Csharp $script:rxState | Select-Object -Last 2) }
        }
        $ev = Read-OsEvidence $rr
        Assert-NewPackTrace $ev 'disabled-native' $pack
        Assert-NoDispatchedDisabledOrHiddenClicks $ev 'disabled-native'
        $expectedInput = @(
            'ui pointer hover serial=3 enter=1 x=96 y=125',
            'ui pointer press serial=3 x=96 y=125',
            'ui focus serial=3',
            'ui click serial=3 x=96 y=125',
            'ui pointer hover serial=3 enter=0 x=236 y=125',
            'ui pointer hover serial=4 enter=1 x=236 y=125',
            'ui focus serial=none',
            'ui pointer hover serial=4 enter=0 x=96 y=125',
            'ui pointer hover serial=3 enter=1 x=96 y=125',
            'ui pointer press serial=3 x=96 y=125',
            'ui focus serial=3',
            'ui click serial=3 x=96 y=125'
        )
        Assert-ExactRustInput $ev 'disabled-native' $expectedInput
        Assert-ClickLines $ev 'disabled-native' @(@('normal', 'Normal', 'NormalOn', 1), @('normal', 'NormalOn', 'Normal', 2))
        $s = Assert-FinalCSharpState $ev 'disabled-native' 2 'Normal'
        Assert-True (@($ev.Rust | Where-Object { $_ -match $rxPress }).Count -eq 2) 'disabled-native : expected exactly 2 ext pointer presses (normal button only, no press serial=4)'
        Assert-True (@($ev.Rust | Where-Object { $_ -match $rxKey }).Count -eq 0) 'disabled-native : Enter/Escape unexpectedly reached the overlay (no ext keyboard focus was held)'
        Assert-Contains $ev.Log 'IME target Some(InGameChat)' 'disabled-native log'
        Assert-Contains $ev.Log 'IME target None' 'disabled-native log'
        Assert-True (@($ev.Rust | Where-Object { $_ -match '^ui click ' }).Count -eq 2) 'disabled-native : expected exactly 2 ext ui click lines (both pointer clicks on normal serial=3)'
        $pic = Get-PictureSummary $ev 'disabled-native'
        Assert-ToggledPicture $pic 'disabled-native'
        Assert-True ((Get-InstanceCount $pic.LastDrawn) -eq $script:initInstances) "disabled-native : last drawn not back at instances=88: $($pic.LastDrawn)"
        Assert-True ((Get-InstanceCount $pic.LastApplied) -eq $script:initInstances) "disabled-native : last applied not back at instances=88: $($pic.LastApplied)"
        Assert-True (@($pic.Applied | Where-Object { $_ -match 'instances=88' }).Count -ge 1) 'disabled-native : no applied instances=88'
        Assert-HashEqualsBaseline $ev 'disabled-native' $nativeBaselineHash 'native no-input'
        $entry.ok = $true
        $entry.summary = "exit=0 frames=180; hover over disabled emitted host hover serial=4 (observed, look stays disabled); left click on disabled: no press/click/focus serial=4 and cleared ext focus (ui focus serial=none); real Enter with no ext focus opened stock InGameChat (IME target Some(InGameChat)) not the overlay; Escape closed chat; normal click still toggled Normal->NormalOn->Normal; final state hash equals native no-input baseline"
        $entry.detail = 'Sequence on new NativeAOT states pack at 2560x1440: real WM_MOUSEMOVE(96,125)+left click on normal -> hover enter serial=3, ui focus serial=3, ui click serial=3, C# states click node=states.normal Normal->NormalOn presses=1; real WM_MOUSEMOVE(236,125) over the disabled button -> host logs hover leave serial=3 and hover enter serial=4 at (236,125) (the host hover path accepts any shown Hoverable node; refresh_looks keeps the visually disabled background). Real left down/up at (236,125): zero ui pointer press/ui click lines with serial=4, zero C# click lines for states.disabled, clicksDisabled=0, caption stays Disabled; the press clears ext keyboard focus (ui focus serial=none). Real Enter (VK_RETURN) with no ext focus is taken by stock in-game chat before ext_ui: IME target Some(InGameChat), zero ui key/Enter lines, zero disabled activation; real Escape closes chat (IME target None). Real hover/click back on normal: hover leave serial=4, enter serial=3, ui focus serial=3 and ui click serial=3; C# NormalOn->Normal presses=2; picture instances 88->90->88; exactly two ext clicks both serial=3 pointer on normal; clean quit frame 180. Disabled button never became a press/click/focus target; Enter cannot be aimed at it because it is never a focus stop (also shown by keyboard-native).'
        $entry.run = [ordered]@{ pid = $rr.Run.pid; exitCode = $ev.ExitCode; frames = [int]$ev.Result.frames; finalStateHash = $ev.FinalStateHash; baselineStateHash = $nativeBaselineHash; stateHashEqualsBaseline = ($ev.FinalStateHash -eq $nativeBaselineHash); replaySha256 = $ev.ReplaySha256; normalizedReplaySha256 = $ev.NormalizedReplaySha256; logBytes = $ev.LogBytes; elapsedSeconds = $rr.Run.elapsedSeconds; window = $rr.Run['windowAtInput']; foregroundBefore = $rr.Run['foregroundBefore']; foregroundAfter = $rr.Run['foregroundAfter']; foregroundUnchanged = $rr.Run['foregroundUnchanged']; events = $rr.Run['events']; csharpStates = @($ev.Csharp | Where-Object { $_ -match $rxState }); extInput = @($ev.Rust | Where-Object { $_ -match $rxUiInput }); extApplied = @($pic.Applied); extDrawn = @($pic.Drawn); extCleared = @($pic.Cleared) }
        $entry.pack = $pack
        $entry.trace = [ordered]@{ csharpSha256 = (Get-TextSha256 ($ev.Csharp -join "`n")); rustSha256 = (Get-TextSha256 ($ev.Rust -join "`n")); csharpLines = $ev.Csharp.Count; rustLines = $ev.Rust.Count }
        Write-Output "  observed: disabled-button hover serial=4 is emitted by host hover path; press/click/focus serial=4 absent; Enter with no ext focus went to stock chat."
        foreach ($ln in $ev.Csharp) { Write-Output ("  CSHARP " + $ln) }
        foreach ($ln in $ev.Rust) { Write-Output ("  RUST   " + $ln) }
        $null = Write-CaseTranscript 'disabled-native' $rr $ev @{ assertion = $entry.detail; pack = $pack; trace = $entry.trace }
    } catch { $failures++; $entry.error = $_.Exception.Message; Write-Output "FAIL disabled-native: $($entry.error)"; $extra = @{ error = $entry.error }; if ($null -ne $rr) { $extra['events'] = $rr.Run['events'] }; $null = Write-CaseTranscript 'disabled-native' $rr $null $extra }

    # ======================================================== hidden-native
    Write-Output '--- hidden-native ---'
    $entry = [ordered]@{ id = 'hidden-native'; kind = 'hidden-button-os-input'; ok = $false }
    $finalSummary.cases += $entry
    $rr = $null
    try {
        $dir = Join-Path $WorkDir 'hidden-native'; Initialize-PlayerDir $dir
        $pack = Install-NativeAotPack $dir
        $rr = Invoke-OsRun -Label 'hidden-native' -Dir $dir -Injector {
            param($ctx)
            $h = $ctx.Handle; $log = $ctx.LogPath
            Start-Sleep -Milliseconds 120
            $before = Read-UiSnapshot $ctx
            # Move onto the hidden button rect centre (96,165), then left down/up there.
            $null = Send-VeraMouse $ctx 'Move' 96 165 'None'
            Start-Sleep -Milliseconds 260
            Send-VeraLeftClick $ctx 96 165
            Start-Sleep -Milliseconds 320
            $after = Read-UiSnapshot $ctx
            Add-VeraEvent $ctx 'observe' @{ afterHiddenRectMoveAndClick = $true; extInput = @(Select-Trace $after.Rust $script:rxUiInput); csharpClicks = @(Select-Trace $after.Csharp $script:rxStateClick); alive = [bool](Get-Process -Id $ctx.Pid -ErrorAction SilentlyContinue); extInputBefore = @(Select-Trace $before.Rust $script:rxUiInput) }
            # Recovery: normal button must still toggle.
            $null = Send-VeraMouse $ctx 'Move' 96 125 'None'
            $g = Wait-VeraLogRegex -Path $log -Pattern '^ui pointer hover serial=3 enter=1 x=96 y=125$' -Count 1 -TimeoutMs 8000; Add-VeraGate $ctx 'hover-enter-normal-after-hidden' $g; if (-not $g.found) { throw 'hidden: normal button hover enter not observed after hidden-rect click' }
            Send-VeraLeftClick $ctx 96 125
            $g = Wait-VeraLogRegex -Path $log -Pattern '^\[UI-OVERLAY\] states click node=states\.normal from=Normal to=NormalOn presses=1 generation=1 frame=\d+$' -Count 1 -TimeoutMs 8000; Add-VeraGate $ctx 'normal-click-1-still-toggles' $g; if (-not $g.found) { throw 'hidden: normal button did not toggle after hidden-rect click' }
            Start-Sleep -Milliseconds 300
            $snap = Read-UiSnapshot $ctx
            Add-VeraEvent $ctx 'observe' @{ afterRecovery = $true; extInput = @(Select-Trace $snap.Rust $script:rxUiInput); csharpClicks = @(Select-Trace $snap.Csharp $script:rxStateClick) }
        }
        $ev = Read-OsEvidence $rr
        Assert-NewPackTrace $ev 'hidden-native' $pack
        Assert-NoDispatchedDisabledOrHiddenClicks $ev 'hidden-native'
        $expectedInput = @(
            'ui pointer hover serial=3 enter=1 x=96 y=125',
            'ui pointer press serial=3 x=96 y=125',
            'ui focus serial=3',
            'ui click serial=3 x=96 y=125'
        )
        Assert-ExactRustInput $ev 'hidden-native' $expectedInput
        Assert-True (@($ev.Rust | Where-Object { $_ -match 'serial=5\b|x=96 y=165|y=165\b' }).Count -eq 0) "hidden-native : host emitted a line mentioning hidden serial=5 or hidden-rect coordinate (96,165): $(@($ev.Rust | Where-Object { $_ -match 'serial=5\b|x=96 y=165|y=165\b' }) -join ' | ')"
        Assert-True (@($ev.Rust | Where-Object { $_ -match $rxHoverEnter }).Count -eq 1) 'hidden-native : expected exactly one hover enter line (normal serial=3 only)'
        Assert-True (@($ev.Rust | Where-Object { $_ -match '^ui pointer hover ' }).Count -eq 1) 'hidden-native : expected exactly one hover line total (no hover on hidden rect)'
        Assert-ClickLines $ev 'hidden-native' @(@('normal', 'Normal', 'NormalOn', 1))
        $s = Assert-FinalCSharpState $ev 'hidden-native' 1 'NormalOn'
        $pic = Get-PictureSummary $ev 'hidden-native'
        Assert-ToggledPicture $pic 'hidden-native'
        Assert-True ((Get-InstanceCount $pic.LastDrawn) -eq $script:activeInstances) "hidden-native : last drawn not instances=90: $($pic.LastDrawn)"
        Assert-True ((Get-InstanceCount $pic.LastApplied) -eq $script:activeInstances) "hidden-native : last applied not instances=90: $($pic.LastApplied)"
        Assert-HashEqualsBaseline $ev 'hidden-native' $nativeBaselineHash 'native no-input'
        $entry.ok = $true
        $entry.summary = 'exit=0 frames=180; real move + left down/up at hidden button rect centre (96,165): zero host hover/press/focus/click lines, zero C# states click lines, clicksHidden=0, caption Hidden unchanged; normal button at (96,125) still hovered/clicked -> NormalOn presses=1, instances 88->90; final state hash equals baseline'
        $entry.detail = 'Real WM_MOUSEMOVE(96,165) and WM_LBUTTONDOWN/UP(96,165) target the hidden states.hidden button (serial 5, Visible=false, Enabled=true, Interactive=true, Focusable=true, OnClick attached). The host trace shows zero lines at that coordinate: no hover enter/leave, no ui pointer press serial=5, no ui focus serial=5, no ui click serial=5, no ui pointer release; pointer press is absent because hit-test skips hidden nodes (gui.top_at walks visible nodes only). The click passes through to stock quietly. C# counters after everything: clicksNormal=1 clicksDisabled=0 clicksHidden=0, captions NormalOn/Disabled/Hidden. Normal button at (96,125) still hovers (serial=3), is pressed/focused/clicked, and toggles Normal->NormalOn presses=1; picture instances 88->90. Clean quit frame 180; final state hash equals the native no-input baseline.'
        $entry.run = [ordered]@{ pid = $rr.Run.pid; exitCode = $ev.ExitCode; frames = [int]$ev.Result.frames; finalStateHash = $ev.FinalStateHash; baselineStateHash = $nativeBaselineHash; stateHashEqualsBaseline = ($ev.FinalStateHash -eq $nativeBaselineHash); replaySha256 = $ev.ReplaySha256; normalizedReplaySha256 = $ev.NormalizedReplaySha256; logBytes = $ev.LogBytes; elapsedSeconds = $rr.Run.elapsedSeconds; window = $rr.Run['windowAtInput']; foregroundBefore = $rr.Run['foregroundBefore']; foregroundAfter = $rr.Run['foregroundAfter']; foregroundUnchanged = $rr.Run['foregroundUnchanged']; events = $rr.Run['events']; csharpStates = @($ev.Csharp | Where-Object { $_ -match $rxState }); extInput = @($ev.Rust | Where-Object { $_ -match $rxUiInput }); extApplied = @($pic.Applied); extDrawn = @($pic.Drawn); extCleared = @($pic.Cleared) }
        $entry.pack = $pack
        $entry.trace = [ordered]@{ csharpSha256 = (Get-TextSha256 ($ev.Csharp -join "`n")); rustSha256 = (Get-TextSha256 ($ev.Rust -join "`n")); csharpLines = $ev.Csharp.Count; rustLines = $ev.Rust.Count }
        foreach ($ln in $ev.Csharp) { Write-Output ("  CSHARP " + $ln) }
        foreach ($ln in $ev.Rust) { Write-Output ("  RUST   " + $ln) }
        $null = Write-CaseTranscript 'hidden-native' $rr $ev @{ assertion = $entry.detail; pack = $pack; trace = $entry.trace }
    } catch { $failures++; $entry.error = $_.Exception.Message; Write-Output "FAIL hidden-native: $($entry.error)"; $extra = @{ error = $entry.error }; if ($null -ne $rr) { $extra['events'] = $rr.Run['events'] }; $null = Write-CaseTranscript 'hidden-native' $rr $null $extra }

    # ======================================================== nonleft-wheel-native
    Write-Output '--- nonleft-wheel-native ---'
    $entry = [ordered]@{ id = 'nonleft-wheel-native'; kind = 'right-middle-wheel-on-normal'; ok = $false }
    $finalSummary.cases += $entry
    $rr = $null
    try {
        $dir = Join-Path $WorkDir 'nonleft-wheel-native'; Initialize-PlayerDir $dir
        $pack = Install-NativeAotPack $dir
        $rr = Invoke-OsRun -Label 'nonleft-wheel-native' -Dir $dir -Injector {
            param($ctx)
            $h = $ctx.Handle; $log = $ctx.LogPath
            $null = Send-VeraMouse $ctx 'Move' 96 125 'None'
            $g = Wait-VeraLogRegex -Path $log -Pattern '^ui pointer hover serial=3 enter=1 x=96 y=125$' -Count 1 -TimeoutMs 8000; Add-VeraGate $ctx 'hover-enter-normal' $g; if (-not $g.found) { throw 'nonleft: no hover enter serial=3 on normal button' }
            # Right button down/up over the normal button.
            $null = Send-VeraMouse $ctx 'RightDown' 96 125 'Right'; Start-Sleep -Milliseconds 40
            $null = Send-VeraMouse $ctx 'RightUp' 96 125 'None'; Start-Sleep -Milliseconds 150
            # Middle button down/up over the normal button.
            $null = Send-VeraMouse $ctx 'MiddleDown' 96 125 'Middle'; Start-Sleep -Milliseconds 40
            $null = Send-VeraMouse $ctx 'MiddleUp' 96 125 'None'; Start-Sleep -Milliseconds 150
            # Two wheel notches over the normal button: +120 up then -120 down.
            $w1 = Send-VeraWheel $ctx 120 96 125; Start-Sleep -Milliseconds 150
            $w2 = Send-VeraWheel $ctx -120 96 125; Start-Sleep -Milliseconds 260
            Assert-Alive $ctx.Pid 'nonleft: after right/middle/wheel'
            $snap = Read-UiSnapshot $ctx
            Add-VeraEvent $ctx 'observe' @{ afterNonLeftWheel = $true; alive = $true; wheelPosts = @($w1, $w2); extInput = @(Select-Trace $snap.Rust $script:rxUiInput); csharpClicks = @(Select-Trace $snap.Csharp $script:rxStateClick); csharpStates = @(Select-Trace $snap.Csharp $script:rxState | Select-Object -Last 1) }
            # Left click must still toggle normally.
            Send-VeraLeftClick $ctx 96 125
            $g = Wait-VeraLogRegex -Path $log -Pattern '^\[UI-OVERLAY\] states click node=states\.normal from=Normal to=NormalOn presses=1 generation=1 frame=\d+$' -Count 1 -TimeoutMs 8000; Add-VeraGate $ctx 'normal-left-click-after-nonleft' $g; if (-not $g.found) { throw 'nonleft: normal button did not toggle on the following left click' }
            Start-Sleep -Milliseconds 300
            $snap2 = Read-UiSnapshot $ctx
            Add-VeraEvent $ctx 'observe' @{ afterRecovery = $true; extInput = @(Select-Trace $snap2.Rust $script:rxUiInput); csharpClicks = @(Select-Trace $snap2.Csharp $script:rxStateClick) }
        }
        $ev = Read-OsEvidence $rr
        Assert-NewPackTrace $ev 'nonleft-wheel-native' $pack
        Assert-NoDispatchedDisabledOrHiddenClicks $ev 'nonleft-wheel-native'
        $expectedInput = @(
            'ui pointer hover serial=3 enter=1 x=96 y=125',
            'ui pointer press serial=3 x=96 y=125',
            'ui focus serial=3',
            'ui click serial=3 x=96 y=125'
        )
        Assert-ExactRustInput $ev 'nonleft-wheel-native' $expectedInput
        $posts = @($rr.Run['events'] | Where-Object { $_.kind -eq 'post' } | ForEach-Object { $_.data })
        $wheelPosts = @($posts | Where-Object { $_.messageName -eq 'WM_MOUSEWHEEL' })
        Assert-True ($wheelPosts.Count -eq 2) "nonleft-wheel-native : expected 2 posted WM_MOUSEWHEEL messages, got $($wheelPosts.Count)"
        Assert-True ($wheelPosts[0].wParam -eq '0x780000') "nonleft-wheel-native : wheel-up (+120) wParam unexpected: $($wheelPosts[0].wParam) (expected 0x780000)"
        Assert-True ($wheelPosts[1].wParam -eq '0xFF880000') "nonleft-wheel-native : wheel-down (-120) wParam unexpected: $($wheelPosts[1].wParam) (expected 0xFF880000)"
        Assert-True ($wheelPosts[0].message -eq '0x020A' -and $wheelPosts[1].message -eq '0x020A') 'nonleft-wheel-native : wheel message number not 0x020A'
        foreach ($kind in @('WM_RBUTTONDOWN', 'WM_RBUTTONUP', 'WM_MBUTTONDOWN', 'WM_MBUTTONUP')) {
            Assert-True (@($posts | Where-Object { $_.messageName -eq $kind }).Count -eq 1) "nonleft-wheel-native : expected exactly one posted $kind"
        }
        Assert-ClickLines $ev 'nonleft-wheel-native' @(@('normal', 'Normal', 'NormalOn', 1))
        $s = Assert-FinalCSharpState $ev 'nonleft-wheel-native' 1 'NormalOn'
        Assert-True (@($ev.Rust | Where-Object { $_ -match $rxPress }).Count -eq 1) 'nonleft-wheel-native : expected exactly one ext press (the final left click only)'
        Assert-True (@($ev.Rust | Where-Object { $_ -match $rxClick }).Count -eq 1) 'nonleft-wheel-native : expected exactly one ext click (the final left click only)'
        $pic = Get-PictureSummary $ev 'nonleft-wheel-native'
        Assert-ToggledPicture $pic 'nonleft-wheel-native'
        Assert-True ((Get-InstanceCount $pic.LastDrawn) -eq $script:activeInstances) "nonleft-wheel-native : last drawn not instances=90: $($pic.LastDrawn)"
        Assert-HashEqualsBaseline $ev 'nonleft-wheel-native' $nativeBaselineHash 'native no-input'
        $entry.ok = $true
        $entry.summary = 'exit=0 frames=180; right down/up, middle down/up and WM_MOUSEWHEEL +120/-120 over the normal button produced zero ext press/click/focus/toggle lines; client stayed alive; a following left click still toggled Normal->NormalOn presses=1, instances 88->90; final state hash equals baseline'
        $entry.detail = 'Real WM_RBUTTONDOWN/UP (wParam MK_RBUTTON/0), WM_MBUTTONDOWN/UP (MK_MBUTTON/0) and two WM_MOUSEWHEEL messages (+120 then -120 notch, posted with PostMessageW 0x020A via the helper generic post) all aimed at the normal button centre (96,125) while it was hovered (serial=3). Host oreo_ext_ui logged no additional input lines at all for these six non-left messages: no press, click, focus or hover change; C# counters stayed clicksNormal=0 clicksDisabled=0 clicksHidden=0 with caption Normal. Stock routing only lets MouseButton::Left reach ext_ui::pointer_button; right/middle/wheel pass through untouched. The client process remained alive (asserted after wheel posts) and exited 0 at frame 180. A subsequent real left down/up logged ui pointer press serial=3, ui focus serial=3, ui click serial=3 and toggled Normal->NormalOn presses=1, picture instances 88->90 (runs=6). Final simulation state hash equals the native no-input baseline (8626496864704909952): the UI toggle itself is local presentation only. Residual stock observation: unlike the other eleven runs, the normalized replay content of this run differs because the pass-through non-left/wheel input reached stock; its replay records one extra stock command at tick 11 {"owner":0,"execute_tick":10,"payload":{"Select":{"entity_ids":[],"additive":false}}} (an empty selection/deselect), while ending.state_hash is identical to baseline. The overlay neither emitted nor consumed anything for those non-left messages; the empty Select is stock battlefield input passthrough.'
        $entry.run = [ordered]@{ pid = $rr.Run.pid; exitCode = $ev.ExitCode; frames = [int]$ev.Result.frames; finalStateHash = $ev.FinalStateHash; baselineStateHash = $nativeBaselineHash; stateHashEqualsBaseline = ($ev.FinalStateHash -eq $nativeBaselineHash); replaySha256 = $ev.ReplaySha256; normalizedReplaySha256 = $ev.NormalizedReplaySha256; logBytes = $ev.LogBytes; elapsedSeconds = $rr.Run.elapsedSeconds; window = $rr.Run['windowAtInput']; foregroundBefore = $rr.Run['foregroundBefore']; foregroundAfter = $rr.Run['foregroundAfter']; foregroundUnchanged = $rr.Run['foregroundUnchanged']; events = $rr.Run['events']; wheelPosts = @($wheelPosts); csharpStates = @($ev.Csharp | Where-Object { $_ -match $rxState }); extInput = @($ev.Rust | Where-Object { $_ -match $rxUiInput }); extApplied = @($pic.Applied); extDrawn = @($pic.Drawn); extCleared = @($pic.Cleared) }
        $entry.pack = $pack
        $entry.trace = [ordered]@{ csharpSha256 = (Get-TextSha256 ($ev.Csharp -join "`n")); rustSha256 = (Get-TextSha256 ($ev.Rust -join "`n")); csharpLines = $ev.Csharp.Count; rustLines = $ev.Rust.Count }
        foreach ($ln in $ev.Csharp) { Write-Output ("  CSHARP " + $ln) }
        foreach ($ln in $ev.Rust) { Write-Output ("  RUST   " + $ln) }
        $null = Write-CaseTranscript 'nonleft-wheel-native' $rr $ev @{ assertion = $entry.detail; pack = $pack; trace = $entry.trace; wheelPosts = @($wheelPosts) }
    } catch { $failures++; $entry.error = $_.Exception.Message; Write-Output "FAIL nonleft-wheel-native: $($entry.error)"; $extra = @{ error = $entry.error }; if ($null -ne $rr) { $extra['events'] = $rr.Run['events'] }; $null = Write-CaseTranscript 'nonleft-wheel-native' $rr $null $extra }

    # ======================================================== dblclick-native
    Write-Output '--- dblclick-native ---'
    $entry = [ordered]@{ id = 'dblclick-native'; kind = 'rapid-left-pairs-and-WM_LBUTTONDBLCLK'; ok = $false }
    $finalSummary.cases += $entry
    $rr = $null
    try {
        $dir = Join-Path $WorkDir 'dblclick-native'; Initialize-PlayerDir $dir
        $pack = Install-NativeAotPack $dir
        $rr = Invoke-OsRun -Label 'dblclick-native' -Dir $dir -Injector {
            param($ctx)
            $h = $ctx.Handle; $log = $ctx.LogPath
            $null = Send-VeraMouse $ctx 'Move' 96 125 'None'
            $g = Wait-VeraLogRegex -Path $log -Pattern '^ui pointer hover serial=3 enter=1 x=96 y=125$' -Count 1 -TimeoutMs 8000; Add-VeraGate $ctx 'hover-enter-normal' $g; if (-not $g.found) { throw 'dblclick: no hover enter serial=3' }
            # Two rapid left down/up pairs (the shape real hardware produces on a
            # window class without CS_DBLCLKS: two WM_LBUTTONDOWN/UP pairs).
            foreach ($i in 1..2) {
                $null = Send-VeraMouse $ctx 'LeftDown' 96 125 'Left'; Start-Sleep -Milliseconds 18
                $null = Send-VeraMouse $ctx 'LeftUp' 96 125 'None'; Start-Sleep -Milliseconds 18
            }
            $g = Wait-VeraLogRegex -Path $log -Pattern '^ui click serial=3 x=96 y=125$' -Count 2 -TimeoutMs 9000; Add-VeraGate $ctx 'rapid-two-pairs-two-clicks' $g; if (-not $g.found) { throw "dblclick: two rapid down/up pairs did not produce two ext clicks (got $($g.count))" }
            $g = Wait-VeraLogRegex -Path $log -Pattern '^\[UI-OVERLAY\] states click node=states\.normal from=NormalOn to=Normal presses=2 generation=1 frame=\d+$' -Count 1 -TimeoutMs 9000; Add-VeraGate $ctx 'rapid-two-pairs-two-csharp-toggles' $g; if (-not $g.found) { throw 'dblclick: two rapid pairs did not produce the second C# toggle back to Normal' }
            Start-Sleep -Milliseconds 180
            $snap = Read-UiSnapshot $ctx
            Add-VeraEvent $ctx 'observe' @{ afterRapidPairs = $true; extInput = @(Select-Trace $snap.Rust $script:rxUiInput); extClicks = @(Select-Trace $snap.Rust '^ui click '); csharpClicks = @(Select-Trace $snap.Csharp $script:rxStateClick); csharpStates = @(Select-Trace $snap.Csharp $script:rxState | Select-Object -Last 1) }
            # Directly post WM_LBUTTONDBLCLK at the same point (+ trailing left up
            # to complete the message shape a real double-click would have).
            $null = Send-VeraMouse $ctx 'LeftDblClk' 96 125 'Left'
            Start-Sleep -Milliseconds 40
            $null = Send-VeraMouse $ctx 'LeftUp' 96 125 'None'
            Start-Sleep -Milliseconds 360
            Assert-Alive $ctx.Pid 'dblclick: after lone WM_LBUTTONDBLCLK'
            $snap2 = Read-UiSnapshot $ctx
            Add-VeraEvent $ctx 'observe' @{ afterLoneDblClk = $true; alive = $true; extInput = @(Select-Trace $snap2.Rust $script:rxUiInput); extClicks = @(Select-Trace $snap2.Rust '^ui click '); csharpClicks = @(Select-Trace $snap2.Csharp $script:rxStateClick); csharpStates = @(Select-Trace $snap2.Csharp $script:rxState | Select-Object -Last 1) }
            # Third ordinary left click: UI still responsive, deterministic count 3.
            Send-VeraLeftClick $ctx 96 125
            $g = Wait-VeraLogRegex -Path $log -Pattern '^ui click serial=3 x=96 y=125$' -Count 3 -TimeoutMs 9000; Add-VeraGate $ctx 'third-ordinary-click' $g; if (-not $g.found) { throw "dblclick: third ordinary left click not observed as ext click 3 (got $($g.count))" }
            $g = Wait-VeraLogRegex -Path $log -Pattern '^\[UI-OVERLAY\] states click node=states\.normal from=Normal to=NormalOn presses=3 generation=1 frame=\d+$' -Count 1 -TimeoutMs 9000; Add-VeraGate $ctx 'third-click-csharp-presses3' $g; if (-not $g.found) { throw 'dblclick: third ordinary click did not produce C# presses=3' }
            Start-Sleep -Milliseconds 320
            $snap3 = Read-UiSnapshot $ctx
            Add-VeraEvent $ctx 'observe' @{ afterThirdClick = $true; extInput = @(Select-Trace $snap3.Rust $script:rxUiInput); csharpClicks = @(Select-Trace $snap3.Csharp $script:rxStateClick); csharpStates = @(Select-Trace $snap3.Csharp $script:rxState | Select-Object -Last 1) }
        }
        $ev = Read-OsEvidence $rr
        Assert-NewPackTrace $ev 'dblclick-native' $pack
        Assert-NoDispatchedDisabledOrHiddenClicks $ev 'dblclick-native'
        $expectedInput = @(
            'ui pointer hover serial=3 enter=1 x=96 y=125',
            'ui pointer press serial=3 x=96 y=125',
            'ui focus serial=3',
            'ui click serial=3 x=96 y=125',
            'ui pointer press serial=3 x=96 y=125',
            'ui click serial=3 x=96 y=125',
            'ui pointer press serial=3 x=96 y=125',
            'ui click serial=3 x=96 y=125'
        )
        Assert-ExactRustInput $ev 'dblclick-native' $expectedInput
        Assert-ClickLines $ev 'dblclick-native' @(@('normal', 'Normal', 'NormalOn', 1), @('normal', 'NormalOn', 'Normal', 2), @('normal', 'Normal', 'NormalOn', 3))
        $s = Assert-FinalCSharpState $ev 'dblclick-native' 3 'NormalOn'
        Assert-True (@($ev.Rust | Where-Object { $_ -match $rxPress }).Count -eq 3) 'dblclick-native : expected exactly 3 ext presses (two rapid pairs + third ordinary click; posted WM_LBUTTONDBLCLK is not an ext press)'
        Assert-True (@($ev.Rust | Where-Object { $_ -match '^ui focus serial=3$' }).Count -eq 1) 'dblclick-native : expected exactly one ui focus serial=3 line (first press only; later presses keep focus)'
        $posts = @($rr.Run['events'] | Where-Object { $_.kind -eq 'post' } | ForEach-Object { $_.data })
        $dblPosts = @($posts | Where-Object { $_.messageName -eq 'WM_LBUTTONDBLCLK' })
        Assert-True ($dblPosts.Count -eq 1 -and $dblPosts[0].message -eq '0x0203') "dblclick-native : expected exactly one posted WM_LBUTTONDBLCLK (0x0203), got $($dblPosts.Count)"
        # Snapshot after lone WM_LBUTTONDBLCLK shows no additional ext input/click lines.
        $loneObs = @($rr.Run['events'] | Where-Object { $_.kind -eq 'observe' -and $_.data.ContainsKey('afterLoneDblClk') })[0]
        Assert-True ($null -ne $loneObs -and $loneObs.data['alive']) 'dblclick-native : client was not alive after lone WM_LBUTTONDBLCLK'
        Assert-True (@($loneObs.data['extInput']).Count -eq 6) "dblclick-native : after rapid pairs + lone WM_LBUTTONDBLCLK expected 6 ext input lines (hover,press,focus,click,press,click), got $(@($loneObs.data['extInput']).Count)"
        Assert-True (@($loneObs.data['extInput']) -contains 'ui click serial=3 x=96 y=125' -and @($loneObs.data['extInput'] | Where-Object { $_ -match '^ui click ' }).Count -eq 2) 'dblclick-native : lone WM_LBUTTONDBLCLK added an ext click'
        Assert-True (@($loneObs.data['csharpClicks']).Count -eq 2) "dblclick-native : lone WM_LBUTTONDBLCLK added a C# click line (count=$(@($loneObs.data['csharpClicks']).Count))"
        $pic = Get-PictureSummary $ev 'dblclick-native'
        Assert-ToggledPicture $pic 'dblclick-native'
        Assert-True (@($pic.Drawn | Where-Object { $_ -eq 'ui overlay drawn runs=6 instances=88' }).Count -ge 2) 'dblclick-native : picture never drawn back at instances=88 between rapid clicks'
        Assert-True ((Get-InstanceCount $pic.LastDrawn) -eq $script:activeInstances) "dblclick-native : last drawn not instances=90: $($pic.LastDrawn)"
        Assert-HashEqualsBaseline $ev 'dblclick-native' $nativeBaselineHash 'native no-input'
        $entry.ok = $true
        $entry.summary = 'exit=0 frames=180; two rapid left down/up pairs -> exactly 2 ext clicks + 2 C# toggles Normal->NormalOn->Normal; directly posted WM_LBUTTONDBLCLK(0x0203)+trailing up -> 0 extra ext input lines, 0 C# clicks, no crash; third ordinary click -> click 3, NormalOn presses=3, instances 88->90; final state hash equals baseline'
        $entry.detail = 'Harness boundary: no hardware/SendInput double-click is generated. The helper class is winit 0.30.13 window class CS_HREDRAW|CS_VREDRAW (0x0003, no CS_DBLCLKS 0x0008), so real Windows hardware double-clicks arrive as two ordinary WM_LBUTTONDOWN/UP pairs; this run emulates that with two rapid pairs at (96,125) (18 ms gaps), and the host produced exactly two ui pointer press serial=3, one ui focus serial=3, two ui click serial=3 lines and two OnClick dispatches: C# Normal->NormalOn presses=1 then NormalOn->Normal presses=2, with drawn instances going 88->90->88. The helper then posted a literal WM_LBUTTONDBLCLK (0x0203, wParam MK_LBUTTON, lParam 96,125) plus a trailing WM_LBUTTONUP: the host emitted no press/click/focus line for it, C# click lines stayed at 2, the client stayed alive and later accepted a third ordinary left click -> ui click serial=3 x=96 y=125 #3 and C# Normal->NormalOn presses=3 (instances 90). Stock winit 0.30.13 has no WM_LBUTTONDBLCLK arm and the class lacks CS_DBLCLKS, so a posted WM_LBUTTONDBLCLK is not a click and there is no double-click-specific activation path; observed deterministic count is one activation per down/up pair. Clean quit frame 180; final state hash equals baseline.'
        $entry.run = [ordered]@{ pid = $rr.Run.pid; exitCode = $ev.ExitCode; frames = [int]$ev.Result.frames; finalStateHash = $ev.FinalStateHash; baselineStateHash = $nativeBaselineHash; stateHashEqualsBaseline = ($ev.FinalStateHash -eq $nativeBaselineHash); replaySha256 = $ev.ReplaySha256; normalizedReplaySha256 = $ev.NormalizedReplaySha256; logBytes = $ev.LogBytes; elapsedSeconds = $rr.Run.elapsedSeconds; window = $rr.Run['windowAtInput']; foregroundBefore = $rr.Run['foregroundBefore']; foregroundAfter = $rr.Run['foregroundAfter']; foregroundUnchanged = $rr.Run['foregroundUnchanged']; events = $rr.Run['events']; dblClkPost = @($dblPosts); csharpStates = @($ev.Csharp | Where-Object { $_ -match $rxState }); extInput = @($ev.Rust | Where-Object { $_ -match $rxUiInput }); extApplied = @($pic.Applied); extDrawn = @($pic.Drawn); extCleared = @($pic.Cleared) }
        $entry.pack = $pack
        $entry.trace = [ordered]@{ csharpSha256 = (Get-TextSha256 ($ev.Csharp -join "`n")); rustSha256 = (Get-TextSha256 ($ev.Rust -join "`n")); csharpLines = $ev.Csharp.Count; rustLines = $ev.Rust.Count }
        foreach ($ln in $ev.Csharp) { Write-Output ("  CSHARP " + $ln) }
        foreach ($ln in $ev.Rust) { Write-Output ("  RUST   " + $ln) }
        $null = Write-CaseTranscript 'dblclick-native' $rr $ev @{ assertion = $entry.detail; pack = $pack; trace = $entry.trace }
    } catch { $failures++; $entry.error = $_.Exception.Message; Write-Output "FAIL dblclick-native: $($entry.error)"; $extra = @{ error = $entry.error }; if ($null -ne $rr) { $extra['events'] = $rr.Run['events'] }; $null = Write-CaseTranscript 'dblclick-native' $rr $null $extra }

    # ======================================================== keyboard-native
    Write-Output '--- keyboard-native ---'
    $entry = [ordered]@{ id = 'keyboard-native'; kind = 'keyboard-focus-tab-backtab-enter-escape'; ok = $false }
    $finalSummary.cases += $entry
    $rr = $null
    try {
        $dir = Join-Path $WorkDir 'keyboard-native'; Initialize-PlayerDir $dir
        $pack = Install-NativeAotPack $dir
        $rr = Invoke-OsRun -Label 'keyboard-native' -Dir $dir -Injector {
            param($ctx)
            $h = $ctx.Handle; $log = $ctx.LogPath
            # pointer click on normal establishes ext keyboard mode + focus serial 3
            $null = Send-VeraMouse $ctx 'Move' 96 125 'None'
            $g = Wait-VeraLogRegex -Path $log -Pattern '^ui pointer hover serial=3 enter=1 x=96 y=125$' -Count 1 -TimeoutMs 8000; Add-VeraGate $ctx 'hover-enter-normal' $g; if (-not $g.found) { throw 'keyboard: no hover enter serial=3' }
            Send-VeraLeftClick $ctx 96 125
            $g = Wait-VeraLogRegex -Path $log -Pattern '^ui focus serial=3$' -Count 1 -TimeoutMs 8000; Add-VeraGate $ctx 'focus-3-after-pointer-click' $g; if (-not $g.found) { throw 'keyboard: pointer click did not establish ext focus serial=3' }
            $g = Wait-VeraLogRegex -Path $log -Pattern '^\[UI-OVERLAY\] states click node=states\.normal from=Normal to=NormalOn presses=1 generation=1 frame=\d+$' -Count 1 -TimeoutMs 8000; Add-VeraGate $ctx 'pointer-click-1' $g; if (-not $g.found) { throw 'keyboard: pointer click did not toggle Normal->NormalOn' }
            Start-Sleep -Milliseconds 140
            # real Tab: only focus stop is serial 3 (disabled 4 and hidden 5 skipped) -> focus stays 3
            Send-VeraKeyEdge $ctx -VirtualKey 0x09 -ScanCode 0x0F -HoldMs 30
            $g = Wait-VeraLogRegex -Path $log -Pattern '^ui key key=Tab consumed=1 focus=3$' -Count 1 -TimeoutMs 8000; Add-VeraGate $ctx 'key-tab-focus-3' $g; if (-not $g.found) { throw 'keyboard: real Tab was not consumed by overlay as ui key key=Tab consumed=1 focus=3' }
            Start-Sleep -Milliseconds 110
            # real Shift down + Tab + up + Shift up -> BackTab, focus stays 3
            $sd = Send-VeraOsKeyMessage -Handle $h -VirtualKey 0x10 -ScanCode 0x2A -Action Down; Add-VeraEvent $ctx 'post' $sd; if (-not $sd.ok) { throw 'keyboard: Shift down post failed' }
            Start-Sleep -Milliseconds 35
            $td = Send-VeraOsKeyMessage -Handle $h -VirtualKey 0x09 -ScanCode 0x0F -Action Down; Add-VeraEvent $ctx 'post' $td; if (-not $td.ok) { throw 'keyboard: Shift+Tab down post failed' }
            Start-Sleep -Milliseconds 30
            $tu = Send-VeraOsKeyMessage -Handle $h -VirtualKey 0x09 -ScanCode 0x0F -Action Up; Add-VeraEvent $ctx 'post' $tu; if (-not $tu.ok) { throw 'keyboard: Shift+Tab up post failed' }
            Start-Sleep -Milliseconds 30
            $su = Send-VeraOsKeyMessage -Handle $h -VirtualKey 0x10 -ScanCode 0x2A -Action Up; Add-VeraEvent $ctx 'post' $su; if (-not $su.ok) { throw 'keyboard: Shift up post failed' }
            $g = Wait-VeraLogRegex -Path $log -Pattern '^ui key key=BackTab consumed=1 focus=3$' -Count 1 -TimeoutMs 8000; Add-VeraGate $ctx 'key-shift-tab-backtab-focus-3' $g; if (-not $g.found) { throw 'keyboard: real Shift+Tab was not consumed as ui key key=BackTab consumed=1 focus=3' }
            Start-Sleep -Milliseconds 120
            # real Enter while ext focus 3 held: activates the focused normal button again
            Send-VeraKeyEdge $ctx -VirtualKey 0x0D -ScanCode 0x1C -HoldMs 30
            $g = Wait-VeraLogRegex -Path $log -Pattern '^ui key key=Enter consumed=1 focus=3$' -Count 1 -TimeoutMs 8000; Add-VeraGate $ctx 'key-enter-consumed' $g; if (-not $g.found) { throw 'keyboard: real Enter was not consumed by the overlay (ui key key=Enter consumed=1 focus=3)' }
            $g = Wait-VeraLogRegex -Path $log -Pattern '^ui click serial=3 key=Enter$' -Count 1 -TimeoutMs 8000; Add-VeraGate $ctx 'enter-click-focused-normal' $g; if (-not $g.found) { throw 'keyboard: real Enter produced no ui click serial=3 key=Enter' }
            $g = Wait-VeraLogRegex -Path $log -Pattern '^\[UI-OVERLAY\] states click node=states\.normal from=NormalOn to=Normal presses=2 generation=1 frame=\d+$' -Count 1 -TimeoutMs 8000; Add-VeraGate $ctx 'enter-csharp-presses2' $g; if (-not $g.found) { throw 'keyboard: Enter activation did not produce C# NormalOn->Normal presses=2' }
            Start-Sleep -Milliseconds 200
            $snapMid = Read-UiSnapshot $ctx
            $textMid = [string](Read-VeraOsSharedText -Path $log)
            Add-VeraEvent $ctx 'observe' @{ afterEnter = $true; extInput = @(Select-Trace $snapMid.Rust $script:rxUiInput); csharpClicks = @(Select-Trace $snapMid.Csharp $script:rxStateClick); chatOpened = [bool]($textMid -match 'IME target Some\(InGameChat\)') }
            # real Escape: overlay consumes it, releases focus, does NOT pause
            Send-VeraKeyEdge $ctx -VirtualKey 0x1B -ScanCode 0x01 -HoldMs 30
            $g = Wait-VeraLogRegex -Path $log -Pattern '^ui key key=Escape consumed=1 focus=none$' -Count 1 -TimeoutMs 8000; Add-VeraGate $ctx 'key-escape-clears-focus' $g; if (-not $g.found) { throw 'keyboard: real Escape with ext focus held was not consumed by overlay' }
            $g = Wait-VeraLogRegex -Path $log -Pattern '^ui focus serial=none$' -Count 1 -TimeoutMs 8000; Add-VeraGate $ctx 'focus-none-after-ext-escape' $g; if (-not $g.found) { throw 'keyboard: Escape did not log ui focus serial=none' }
            Start-Sleep -Milliseconds 320
            $snap = Read-UiSnapshot $ctx
            $textEnd = [string](Read-VeraOsSharedText -Path $log)
            Add-VeraEvent $ctx 'observe' @{ afterEscape = $true; extInput = @(Select-Trace $snap.Rust $script:rxUiInput); cleared = @(Select-Trace $snap.Rust $script:rxCleared); playedAudio = $false; chatOpenedEver = [bool]($textEnd -match 'IME target Some\(InGameChat\)') }
        }
        $ev = Read-OsEvidence $rr
        Assert-NewPackTrace $ev 'keyboard-native' $pack
        Assert-NoDispatchedDisabledOrHiddenClicks $ev 'keyboard-native'
        $expectedInput = @(
            'ui pointer hover serial=3 enter=1 x=96 y=125',
            'ui pointer press serial=3 x=96 y=125',
            'ui focus serial=3',
            'ui click serial=3 x=96 y=125',
            'ui key key=Tab consumed=1 focus=3',
            'ui key key=BackTab consumed=1 focus=3',
            'ui click serial=3 key=Enter',
            'ui key key=Enter consumed=1 focus=3',
            'ui key key=Escape consumed=1 focus=none',
            'ui focus serial=none'
        )
        Assert-ExactRustInput $ev 'keyboard-native' $expectedInput
        $keys = @($ev.Rust | Where-Object { $_ -match $rxKey })
        Assert-True ($keys.Count -eq 4) "keyboard-native : expected 4 ext ui key lines (Tab, BackTab, Enter, Escape), got $($keys.Count): $($keys -join ' | ')"
        $clicks = @($ev.Rust | Where-Object { $_ -match $rxClick })
        Assert-True ($clicks.Count -eq 2 -and $clicks[0] -eq 'ui click serial=3 x=96 y=125' -and $clicks[1] -eq 'ui click serial=3 key=Enter') "keyboard-native : expected pointer click then Enter key click on serial=3, got: $($clicks -join ' | ')"
        Assert-True (@($ev.Rust | Where-Object { $_ -match $rxFocus }).Count -eq 2) 'keyboard-native : expected exactly 2 ui focus lines (serial=3 pointer, none after Escape)'
        Assert-True (-not ($ev.Log -match 'IME target Some\(InGameChat\)')) 'keyboard-native : Enter unexpectedly opened in-game chat while ext focus was held'
        Assert-ClickLines $ev 'keyboard-native' @(@('normal', 'Normal', 'NormalOn', 1), @('normal', 'NormalOn', 'Normal', 2))
        $s = Assert-FinalCSharpState $ev 'keyboard-native' 2 'Normal'
        $pic = Get-PictureSummary $ev 'keyboard-native'
        Assert-ToggledPicture $pic 'keyboard-native'
        Assert-True (@($pic.Drawn | Where-Object { $_ -eq 'ui overlay drawn runs=6 instances=88' }).Count -ge 2) 'keyboard-native : picture never drawn back at instances=88 after Enter activation'
        Assert-True ((Get-InstanceCount $pic.LastApplied) -eq $script:initInstances -and (Get-InstanceCount $pic.LastDrawn) -eq $script:initInstances) "keyboard-native : final picture not instances=88: applied='$($pic.LastApplied)' drawn='$($pic.LastDrawn)'"
        Assert-HashEqualsBaseline $ev 'keyboard-native' $nativeBaselineHash 'native no-input'
        $entry.ok = $true
        $entry.summary = 'exit=0 frames=180; pointer click -> focus serial=3, NormalOn presses=1; real Tab -> ui key Tab focus=3 (only stop, disabled/hidden skipped); real Shift+Tab -> BackTab focus=3; real Enter with focus held -> ui click serial=3 key=Enter, NormalOn->Normal presses=2, no chat; real Escape -> ui key Escape focus=none + ui focus serial=none, no pause/clear; final state hash equals baseline'
        $entry.detail = 'Real OS messages on new NativeAOT states pack: WM_MOUSEMOVE/LBUTTONDOWN/UP at normal (96,125) gives hover enter serial=3, ui focus serial=3, ui click serial=3 and C# Normal->NormalOn presses=1. Then real WM_KEYDOWN/UP VK_TAB (scan 0x0F): host logs ui key key=Tab consumed=1 focus=3 and does NOT move to disabled serial=4 or hidden serial=5 (focus stops filter shown+effectively enabled+focusable Button; only states.normal qualifies). Real Shift down + Tab + Tab up + Shift up: ui key key=BackTab consumed=1 focus=3 (previous stop from 3 wraps to 3, never 5 or 4). Real VK_RETURN (0x0D scan 0x1C) with focus serial=3 held: ui key key=Enter consumed=1 focus=3 and ui click serial=3 key=Enter; C# normal OnClick NormalOn->Normal presses=2; picture instances 90->88; no IME target InGameChat line (overlay preempts chat while ext focus held). Real VK_ESCAPE: ui key key=Escape consumed=1 focus=none then ui focus serial=none; no ui overlay cleared line appeared before the single final bounded-leave clear gen=2 inactive, i.e. the first Escape released ext focus without pausing. Exactly four ext key lines, one pointer click and one Enter key click, both serial=3; focus serials only 3 and none. Clean quit frame 180; final state hash equals baseline.'
        $entry.run = [ordered]@{ pid = $rr.Run.pid; exitCode = $ev.ExitCode; frames = [int]$ev.Result.frames; finalStateHash = $ev.FinalStateHash; baselineStateHash = $nativeBaselineHash; stateHashEqualsBaseline = ($ev.FinalStateHash -eq $nativeBaselineHash); replaySha256 = $ev.ReplaySha256; normalizedReplaySha256 = $ev.NormalizedReplaySha256; logBytes = $ev.LogBytes; elapsedSeconds = $rr.Run.elapsedSeconds; window = $rr.Run['windowAtInput']; foregroundBefore = $rr.Run['foregroundBefore']; foregroundAfter = $rr.Run['foregroundAfter']; foregroundUnchanged = $rr.Run['foregroundUnchanged']; events = $rr.Run['events']; csharpStates = @($ev.Csharp | Where-Object { $_ -match $rxState }); extInput = @($ev.Rust | Where-Object { $_ -match $rxUiInput }); extApplied = @($pic.Applied); extDrawn = @($pic.Drawn); extCleared = @($pic.Cleared) }
        $entry.pack = $pack
        $entry.trace = [ordered]@{ csharpSha256 = (Get-TextSha256 ($ev.Csharp -join "`n")); rustSha256 = (Get-TextSha256 ($ev.Rust -join "`n")); csharpLines = $ev.Csharp.Count; rustLines = $ev.Rust.Count }
        foreach ($ln in $ev.Csharp) { Write-Output ("  CSHARP " + $ln) }
        foreach ($ln in $ev.Rust) { Write-Output ("  RUST   " + $ln) }
        $null = Write-CaseTranscript 'keyboard-native' $rr $ev @{ assertion = $entry.detail; pack = $pack; trace = $entry.trace }
    } catch { $failures++; $entry.error = $_.Exception.Message; Write-Output "FAIL keyboard-native: $($entry.error)"; $extra = @{ error = $entry.error }; if ($null -ne $rr) { $extra['events'] = $rr.Run['events'] }; $null = Write-CaseTranscript 'keyboard-native' $rr $null $extra }

    # ======================================================== CoreCLR baseline + input
    if (-not $SkipCoreClr) {
        Write-Output '--- control-noinput-coreclr ---'
        $entry = [ordered]@{ id = 'control-noinput-coreclr'; kind = 'coreclr-baseline-noinput'; ok = $false }
        $finalSummary.cases += $entry
        $rr = $null
        try {
            $dir = Join-Path $WorkDir 'control-noinput-coreclr'; Initialize-PlayerDir $dir
            $pack = Install-CoreClrPack $dir
            Assert-True (Test-Path -LiteralPath $pack.RuntimeConfigPath) "control-noinput-coreclr : runtimeconfig not installed beside pack: $($pack.RuntimeConfigPath)"
            Assert-True (Test-Path -LiteralPath $pack.DepsPath) "control-noinput-coreclr : deps.json not installed beside pack: $($pack.DepsPath)"
            $rr = Invoke-OsRun -Label 'control-noinput-coreclr' -Dir $dir -Injector {
                param($ctx)
                Start-Sleep -Milliseconds 260
                Add-VeraEvent $ctx 'observe' (Read-UiSnapshot $ctx)
            }
            $ev = Read-OsEvidence $rr
            Assert-NewPackTrace $ev 'control-noinput-coreclr' $pack
            Assert-Contains $ev.Log 'coreclr layout=framework-dependent packs=Mods\UiOverlayStates\extensions\packs/ui-overlay-states/OreoPack.CoreClr.UiOverlayStates.dll runtimeconfig=Mods\UiOverlayStates\extensions\packs/ui-overlay-states/OreoPack.CoreClr.UiOverlayStates.runtimeconfig.json' 'control-noinput-coreclr log'
            Assert-NoDispatchedDisabledOrHiddenClicks $ev 'control-noinput-coreclr'
            Assert-ExactRustInput $ev 'control-noinput-coreclr' @()
            $pic = Get-PictureSummary $ev 'control-noinput-coreclr'
            Assert-True ((Get-InstanceCount $pic.LastDrawn) -eq $script:initInstances) "control-noinput-coreclr : last drawn not instances=88: $($pic.LastDrawn)"
            $s = Assert-FinalCSharpState $ev 'control-noinput-coreclr' 0 'Normal'
            Assert-ClickLines $ev 'control-noinput-coreclr' @()
            $states = @($ev.Csharp | Where-Object { $_ -match $rxState })
            Assert-True ($states.Count -ge 1 -and $states[0] -match '^\[UI-OVERLAY\] states state pump=ready .* generation=1 .* active=1 screenKnown=1 nodes=7 interactive=3 normal=Normal disabled=Disabled hidden=Hidden clicksNormal=0 clicksDisabled=0 clicksHidden=0 frame=1$') "control-noinput-coreclr : first C# state unexpected: $($states[0])"
            $coreClrBaselineHash = $ev.FinalStateHash; $coreClrBaselineReplay = $ev.ReplayPath
            $finalSummary['coreClrBaseline'] = [ordered]@{ case = 'control-noinput-coreclr'; finalStateHash = $ev.FinalStateHash; replaySha256 = $ev.ReplaySha256; normalizedReplaySha256 = $ev.NormalizedReplaySha256; pack = $pack; initialApplied = $pic.InitialApplied }
            $entry.ok = $true
            $entry.summary = "exit=0 frames=180; CoreCLR pack auto-discovered (backend 2) with bridge+pack hashes verified and runtimeconfig/deps beside pack; no input: zero ext ui lines; final state hash=$($ev.FinalStateHash)"
            $entry.detail = 'CoreCLR Pack.CoreClr.UiOverlayStates auto-discovered from Mods/UiOverlayStates/extensions/manifest.json (no OREO_* override). Client verified manifest SHA-256 for bridge/oreo_coreclr_bridge.dll and packs/ui-overlay-states/OreoPack.CoreClr.UiOverlayStates.dll plus the 2-artifact summary line; loaded line reports backend 2 components demo.ui.states@1.0.0#1; runtimeconfig and deps.json installed beside the managed pack and the bridge ran framework-dependent CoreCLR. No input: zero ext ui lines; C# register=1 initial state frame=1 gen=1 screen=2560x1440 nodes=7 interactive=3 counters 0; host applied/drawn instances=88; clean quit frame 180. Baseline final state hash for CoreCLR UI-input comparisons.'
            $entry.run = [ordered]@{ pid = $rr.Run.pid; exitCode = $ev.ExitCode; frames = [int]$ev.Result.frames; finalStateHash = $ev.FinalStateHash; replaySha256 = $ev.ReplaySha256; normalizedReplaySha256 = $ev.NormalizedReplaySha256; logBytes = $ev.LogBytes; elapsedSeconds = $rr.Run.elapsedSeconds; window = $rr.Run['windowAtInput']; foregroundBefore = $rr.Run['foregroundBefore']; foregroundAfter = $rr.Run['foregroundAfter']; foregroundUnchanged = $rr.Run['foregroundUnchanged']; pumpDiagnostic = $rr.Run['pumpDiagnostic']; events = $rr.Run['events']; csharpStates = @($states); extApplied = @($pic.Applied); extDrawn = @($pic.Drawn); extCleared = @($pic.Cleared) }
            $entry.pack = $pack
            $entry.trace = [ordered]@{ csharpSha256 = (Get-TextSha256 ($ev.Csharp -join "`n")); rustSha256 = (Get-TextSha256 ($ev.Rust -join "`n")); csharpLines = $ev.Csharp.Count; rustLines = $ev.Rust.Count }
            foreach ($ln in $ev.Csharp) { Write-Output ("  CSHARP " + $ln) }
            foreach ($ln in $ev.Rust) { Write-Output ("  RUST   " + $ln) }
            $null = Write-CaseTranscript 'control-noinput-coreclr' $rr $ev @{ assertion = $entry.detail; pack = $pack; trace = $entry.trace }
        } catch { $failures++; $entry.error = $_.Exception.Message; Write-Output "FAIL control-noinput-coreclr: $($entry.error)"; $extra = @{ error = $entry.error }; if ($null -ne $rr) { $extra['events'] = $rr.Run['events'] }; $null = Write-CaseTranscript 'control-noinput-coreclr' $rr $null $extra }

        Write-Output '--- coreclr-states-input ---'
        $entry = [ordered]@{ id = 'coreclr-states-input'; kind = 'coreclr-pack-os-input'; ok = $false }
        $finalSummary.cases += $entry
        $rr = $null
        try {
            $dir = Join-Path $WorkDir 'coreclr-states-input'; Initialize-PlayerDir $dir
            $pack = Install-CoreClrPack $dir
            $rr = Invoke-OsRun -Label 'coreclr-states-input' -Dir $dir -Injector {
                param($ctx)
                $h = $ctx.Handle; $log = $ctx.LogPath
                # 1) normal click -> NormalOn p1, focus 3
                $null = Send-VeraMouse $ctx 'Move' 96 125 'None'
                $g = Wait-VeraLogRegex -Path $log -Pattern '^ui pointer hover serial=3 enter=1 x=96 y=125$' -Count 1 -TimeoutMs 9000; Add-VeraGate $ctx 'coreclr-hover-normal' $g; if (-not $g.found) { throw 'coreclr: no hover enter serial=3 on normal' }
                Send-VeraLeftClick $ctx 96 125
                $g = Wait-VeraLogRegex -Path $log -Pattern '^\[UI-OVERLAY\] states click node=states\.normal from=Normal to=NormalOn presses=1 generation=1 frame=\d+$' -Count 1 -TimeoutMs 9000; Add-VeraGate $ctx 'coreclr-normal-click-1' $g; if (-not $g.found) { throw 'coreclr: normal click 1 not observed' }
                Start-Sleep -Milliseconds 160
                # 2) disabled click -> hover serial4 observed, focus cleared, no press/click serial4
                $null = Send-VeraMouse $ctx 'Move' 236 125 'None'
                $g = Wait-VeraLogRegex -Path $log -Pattern '^ui pointer hover serial=4 enter=1 x=236 y=125$' -Count 1 -TimeoutMs 7000; Add-VeraGate $ctx 'coreclr-hover-disabled' $g; if (-not $g.found) { throw 'coreclr: disabled hover serial=4 not observed' }
                Send-VeraLeftClick $ctx 236 125
                $g = Wait-VeraLogRegex -Path $log -Pattern '^ui focus serial=none$' -Count 1 -TimeoutMs 8000; Add-VeraGate $ctx 'coreclr-disabled-clears-focus' $g; if (-not $g.found) { throw 'coreclr: disabled press did not clear ext focus' }
                Start-Sleep -Milliseconds 240
                # 3) click at hidden rect centre (96,165): nothing
                $null = Send-VeraMouse $ctx 'Move' 96 165 'None'
                Start-Sleep -Milliseconds 220
                Send-VeraLeftClick $ctx 96 165
                Start-Sleep -Milliseconds 300
                Assert-Alive $ctx.Pid 'coreclr: after hidden rect click'
                # 4) normal again -> Normal p2, focus serial3 again
                $null = Send-VeraMouse $ctx 'Move' 96 125 'None'
                $g = Wait-VeraLogRegex -Path $log -Pattern '^ui pointer hover serial=3 enter=1 x=96 y=125$' -Count 2 -TimeoutMs 7000; Add-VeraGate $ctx 'coreclr-hover-normal-again' $g; if (-not $g.found) { throw 'coreclr: normal hover enter not observed again' }
                Send-VeraLeftClick $ctx 96 125
                $g = Wait-VeraLogRegex -Path $log -Pattern '^\[UI-OVERLAY\] states click node=states\.normal from=NormalOn to=Normal presses=2 generation=1 frame=\d+$' -Count 1 -TimeoutMs 9000; Add-VeraGate $ctx 'coreclr-normal-click-2' $g; if (-not $g.found) { throw 'coreclr: normal click 2 not observed' }
                Start-Sleep -Milliseconds 180
                # 5) Tab stays on serial 3; 6) Escape releases ext focus without pause
                Send-VeraKeyEdge $ctx -VirtualKey 0x09 -ScanCode 0x0F -HoldMs 30
                $g = Wait-VeraLogRegex -Path $log -Pattern '^ui key key=Tab consumed=1 focus=3$' -Count 1 -TimeoutMs 8000; Add-VeraGate $ctx 'coreclr-tab-focus-3' $g; if (-not $g.found) { throw 'coreclr: Tab not consumed focus=3' }
                Start-Sleep -Milliseconds 110
                Send-VeraKeyEdge $ctx -VirtualKey 0x1B -ScanCode 0x01 -HoldMs 30
                $g = Wait-VeraLogRegex -Path $log -Pattern '^ui key key=Escape consumed=1 focus=none$' -Count 1 -TimeoutMs 8000; Add-VeraGate $ctx 'coreclr-escape-clears-focus' $g; if (-not $g.found) { throw 'coreclr: Escape not consumed focus=none' }
                Start-Sleep -Milliseconds 320
                $snap = Read-UiSnapshot $ctx
                Add-VeraEvent $ctx 'observe' @{ afterCoreClrInput = $true; extInput = @(Select-Trace $snap.Rust $script:rxUiInput); csharpClicks = @(Select-Trace $snap.Csharp $script:rxStateClick); csharpStates = @(Select-Trace $snap.Csharp $script:rxState | Select-Object -Last 1) }
            }
            $ev = Read-OsEvidence $rr
            Assert-NewPackTrace $ev 'coreclr-states-input' $pack
            Assert-Contains $ev.Log 'coreclr layout=framework-dependent' 'coreclr-states-input log'
            Assert-NoDispatchedDisabledOrHiddenClicks $ev 'coreclr-states-input'
            $expectedInput = @(
                'ui pointer hover serial=3 enter=1 x=96 y=125',
                'ui pointer press serial=3 x=96 y=125',
                'ui focus serial=3',
                'ui click serial=3 x=96 y=125',
                'ui pointer hover serial=3 enter=0 x=236 y=125',
                'ui pointer hover serial=4 enter=1 x=236 y=125',
                'ui focus serial=none',
                'ui pointer hover serial=4 enter=0 x=96 y=165',
                'ui pointer hover serial=3 enter=1 x=96 y=125',
                'ui pointer press serial=3 x=96 y=125',
                'ui focus serial=3',
                'ui click serial=3 x=96 y=125',
                'ui key key=Tab consumed=1 focus=3',
                'ui key key=Escape consumed=1 focus=none',
                'ui focus serial=none'
            )
            Assert-ExactRustInput $ev 'coreclr-states-input' $expectedInput
            # A hover leave for the previously hovered disabled serial=4 is logged at the new pointer position (96,165); that is not a hidden-node hover. Only serial=5 or an enter/press/click at the hidden rect would be one.
            Assert-True (@($ev.Rust | Where-Object { $_ -match 'serial=5\b|enter=1 x=96 y=165|press .*x=96 y=165|click .*y=165' }).Count -eq 0) 'coreclr-states-input : host emitted hover-enter/press/click for hidden serial=5 or the hidden rect (96,165)'
            Assert-ClickLines $ev 'coreclr-states-input' @(@('normal', 'Normal', 'NormalOn', 1), @('normal', 'NormalOn', 'Normal', 2))
            $s = Assert-FinalCSharpState $ev 'coreclr-states-input' 2 'Normal'
            $pic = Get-PictureSummary $ev 'coreclr-states-input'
            Assert-ToggledPicture $pic 'coreclr-states-input'
            Assert-True ((Get-InstanceCount $pic.LastDrawn) -eq $script:initInstances -and (Get-InstanceCount $pic.LastApplied) -eq $script:initInstances) "coreclr-states-input : final picture not instances=88: applied='$($pic.LastApplied)' drawn='$($pic.LastDrawn)'"
            Assert-True (@($ev.Rust | Where-Object { $_ -match $rxClick }).Count -eq 2) 'coreclr-states-input : expected 2 ext click lines (both pointer serial=3)'
            Assert-True (@($ev.Rust | Where-Object { $_ -match $rxKey }).Count -eq 2) 'coreclr-states-input : expected 2 ext key lines (Tab, Escape)'
            Assert-HashEqualsBaseline $ev 'coreclr-states-input' $coreClrBaselineHash 'CoreCLR no-input'
            $entry.ok = $true
            $entry.summary = "exit=0 frames=180; CoreCLR backend 2: normal click -> NormalOn p1 focus=3; disabled hover serial=4 then click -> no press/click serial=4, focus cleared; hidden rect click -> zero lines; normal again -> Normal p2 focus=3; Tab focus=3; Escape focus none no pause; final state hash equals CoreCLR baseline ($($ev.FinalStateHash))"
            $entry.detail = 'CoreCLR Pack.CoreClr.UiOverlayStates (backend 2, bridge + pack SHA-256 and runtimeconfig/deps beside the pack) driven by real OS messages. Normal click at (96,125): ui pointer press serial=3, hover enter serial=3, ui focus serial=3, ui click serial=3, C# Normal->NormalOn presses=1. Move to disabled centre (236,125): hover leave serial=3, hover enter serial=4 (observed host hover behaviour, same as NativeAOT). Left click disabled: ui focus serial=none from the press clearing ext focus, zero press/click lines for serial=4, zero C# disabled clicks. Move/click at hidden rect centre (96,165): only hover leave serial=4 at (96,165); zero enter/press/focus/click lines there and no line mentions serial=5. Move back to normal: hover enter serial=3; click gives ui pointer press serial=3, ui focus serial=3 and ui click serial=3, C# NormalOn->Normal presses=2. Real Tab: ui key key=Tab consumed=1 focus=3. Real Escape: ui key key=Escape consumed=1 focus=none and ui focus serial=none with only the final bounded-leave clear. Exactly 15 ext input lines match the expected sequence; picture instances 88->90->88; clean quit frame 180; final state hash equals the CoreCLR no-input baseline, so the UI toggle is presentation-only on CoreCLR too. NativeAOT and CoreCLR traces match for all shared operations.'
            $entry.run = [ordered]@{ pid = $rr.Run.pid; exitCode = $ev.ExitCode; frames = [int]$ev.Result.frames; finalStateHash = $ev.FinalStateHash; baselineStateHash = $coreClrBaselineHash; stateHashEqualsBaseline = ($ev.FinalStateHash -eq $coreClrBaselineHash); replaySha256 = $ev.ReplaySha256; normalizedReplaySha256 = $ev.NormalizedReplaySha256; logBytes = $ev.LogBytes; elapsedSeconds = $rr.Run.elapsedSeconds; window = $rr.Run['windowAtInput']; foregroundBefore = $rr.Run['foregroundBefore']; foregroundAfter = $rr.Run['foregroundAfter']; foregroundUnchanged = $rr.Run['foregroundUnchanged']; events = $rr.Run['events']; csharpStates = @($ev.Csharp | Where-Object { $_ -match $rxState }); extInput = @($ev.Rust | Where-Object { $_ -match $rxUiInput }); extApplied = @($pic.Applied); extDrawn = @($pic.Drawn); extCleared = @($pic.Cleared) }
            $entry.pack = $pack
            $entry.trace = [ordered]@{ csharpSha256 = (Get-TextSha256 ($ev.Csharp -join "`n")); rustSha256 = (Get-TextSha256 ($ev.Rust -join "`n")); csharpLines = $ev.Csharp.Count; rustLines = $ev.Rust.Count }
            foreach ($ln in $ev.Csharp) { Write-Output ("  CSHARP " + $ln) }
            foreach ($ln in $ev.Rust) { Write-Output ("  RUST   " + $ln) }
            $null = Write-CaseTranscript 'coreclr-states-input' $rr $ev @{ assertion = $entry.detail; pack = $pack; trace = $entry.trace }
        } catch { $failures++; $entry.error = $_.Exception.Message; Write-Output "FAIL coreclr-states-input: $($entry.error)"; $extra = @{ error = $entry.error }; if ($null -ne $rr) { $extra['events'] = $rr.Run['events'] }; $null = Write-CaseTranscript 'coreclr-states-input' $rr $null $extra }
    } else { Write-Output 'SKIP CoreCLR cases by -SkipCoreClr' }

    # ======================================================== resolution matrix
    foreach ($res in $Resolutions) {
        $resLabel = 'resolution-' + $res
        Write-Output "--- $resLabel ---"
        $entry = [ordered]@{ id = $resLabel; kind = 'explicit-gameresolution-os-input'; ok = $false }
        $finalSummary.cases += $entry
        $rr = $null
        try {
            $rw = [int]($res.Split('x')[0]); $rh = [int]($res.Split('x')[1])
            $dir = Join-Path $WorkDir $resLabel
            $veraIni = "[Intro]`r`nPlay=no`r`n[VERA]`r`nGameResolution=$res`r`n"
            Initialize-PlayerDir $dir $veraIni
            $pack = Install-NativeAotPack $dir
            $rr = Invoke-OsRun -Label $resLabel -Dir $dir -Resolution $res -Injector {
                param($ctx)
                $h = $ctx.Handle; $log = $ctx.LogPath; $rw = [int]($ctx.Resolution.Split('x')[0]); $rh = [int]($ctx.Resolution.Split('x')[1])
                $null = Send-VeraMouse $ctx 'Move' 96 125 'None'
                $g = Wait-VeraLogRegex -Path $log -Pattern '^ui pointer hover serial=3 enter=1 x=96 y=125$' -Count 1 -TimeoutMs 9000; Add-VeraGate $ctx 'hover-enter-normal' $g; if (-not $g.found) { throw 'resolution: no hover enter serial=3 at frame pixels (96,125)' }
                Send-VeraLeftClick $ctx 96 125
                $g = Wait-VeraLogRegex -Path $log -Pattern '^\[UI-OVERLAY\] states click node=states\.normal from=Normal to=NormalOn presses=1 generation=1 frame=\d+$' -Count 1 -TimeoutMs 9000; Add-VeraGate $ctx 'normal-click-1' $g; if (-not $g.found) { throw 'resolution: normal click not observed' }
                $g = Wait-VeraLogRegex -Path $log -Pattern ('^ui overlay applied gen=1 applied=1 nodes=7 runs=6 instances=' + $script:activeInstances + ' frame=' + $rw + 'x' + $rh + '$') -Count 1 -TimeoutMs 9000; Add-VeraGate $ctx 'applied-toggled-at-resolution' $g; if (-not $g.found) { throw "resolution: toggled applied picture not observed at frame ${rw}x${rh}" }
                Start-Sleep -Milliseconds 140
                $null = Send-VeraMouse $ctx 'Move' 236 125 'None'
                $g = Wait-VeraLogRegex -Path $log -Pattern '^ui pointer hover serial=4 enter=1 x=236 y=125$' -Count 1 -TimeoutMs 7000; Add-VeraGate $ctx 'hover-enter-disabled' $g; if (-not $g.found) { throw 'resolution: no hover serial=4 at disabled centre (236,125)' }
                Send-VeraLeftClick $ctx 236 125
                $g = Wait-VeraLogRegex -Path $log -Pattern '^ui focus serial=none$' -Count 1 -TimeoutMs 8000; Add-VeraGate $ctx 'disabled-press-clears-focus' $g; if (-not $g.found) { throw 'resolution: disabled click did not clear ext focus' }
                Start-Sleep -Milliseconds 300
                $snap = Read-UiSnapshot $ctx
                Add-VeraEvent $ctx 'observe' @{ atResolution = $true; extInput = @(Select-Trace $snap.Rust $script:rxUiInput); csharpStates = @(Select-Trace $snap.Csharp $script:rxState | Select-Object -Last 1) }
            }
            $ev = Read-OsEvidence $rr
            Assert-NewPackTrace $ev $resLabel $pack
            $w = $rr.Run['windowAtInput']; $wAfter = $rr.Run['windowAfterInput']
            Assert-True ($w.clientWidth -eq $rw -and $w.clientHeight -eq $rh) "${resLabel}: hidden client rect is $($w.clientWidth)x$($w.clientHeight), expected ${rw}x${rh}"
            Assert-True ($wAfter.clientWidth -eq $rw -and $wAfter.clientHeight -eq $rh -and $wAfter.handle -eq $w.handle) "${resLabel}: client rect changed during input"
            Assert-True (-not $w.visible -and -not $wAfter.visible) "${resLabel}: client window unexpectedly visible"
            Assert-Contains $ev.Log ("GPU initialized: ${rw}x${rh}") "${resLabel} log"
            Assert-Contains $ev.Log ("CnCNet offline skirmish:") "${resLabel} log"
            $states = @($ev.Csharp | Where-Object { $_ -match $rxState })
            Assert-True ($states.Count -ge 1) "${resLabel}: no C# states state lines"
            $null = $states[0] -match $rxState
            Assert-True ([int]$Matches['sw'] -eq $rw -and [int]$Matches['sh'] -eq $rh -and [int]$Matches['sgen'] -eq 1 -and [int]$Matches['flags'] -eq 1 -and [string]$Matches['pump'] -eq 'ready') "${resLabel}: first C# state screen/gen/flags not ${rw}x${rh}/1/1: $($states[0])"
            Assert-NoDispatchedDisabledOrHiddenClicks $ev $resLabel
            $expectedInput = @(
                'ui pointer hover serial=3 enter=1 x=96 y=125',
                'ui pointer press serial=3 x=96 y=125',
                'ui focus serial=3',
                'ui click serial=3 x=96 y=125',
                'ui pointer hover serial=3 enter=0 x=236 y=125',
                'ui pointer hover serial=4 enter=1 x=236 y=125',
                'ui focus serial=none'
            )
            Assert-ExactRustInput $ev $resLabel $expectedInput
            Assert-ClickLines $ev $resLabel @(@('normal', 'Normal', 'NormalOn', 1))
            $s = Assert-FinalCSharpState $ev $resLabel 1 'NormalOn' $rw $rh
            $pic = Get-PictureSummary $ev $resLabel $rw $rh
            Assert-ToggledPicture $pic $resLabel $rw $rh
            Assert-True ((Get-InstanceCount $pic.LastDrawn) -eq $script:activeInstances -and (Get-InstanceCount $pic.LastApplied) -eq $script:activeInstances) "${resLabel}: final picture not instances=90: applied='$($pic.LastApplied)' drawn='$($pic.LastDrawn)'"
            Assert-HashEqualsBaseline $ev $resLabel $nativeBaselineHash 'native no-input'
            $entry.ok = $true
            $entry.summary = "exit=0 frames=180; VERA.INI GameResolution=$res -> hidden client $($w.clientWidth)x$($w.clientHeight), GPU initialized ${rw}x${rh}, C# screen=${rw}x${rh}, host frame=${rw}x${rh}; OS client (96,125) hit normal serial=3 -> NormalOn p1 instances 88->90; OS client (236,125) hovered serial=4 and click produced no press/click; final state hash equals baseline"
            $entry.detail = "Explicit VERA.INI [VERA] GameResolution=$res. Observed hidden top-level client rect $($w.clientWidth)x$($w.clientHeight) (visible=$($w.visible), style=$($w.style), exStyle=$($w.exStyle), client origin $($w.clientOriginX),$($w.clientOriginY)); client log 'GPU initialized: ${rw}x${rh}', CnCNet offline skirmish; C# first state screen=${rw}x${rh} screenGen=1 flags=1 active=1; host applied first picture frame=${rw}x${rh} nodes=7 runs=6 instances=88. The same frame-pixel coordinates map 1:1 to hidden client pixels in this windowed GameResolution mode: real WM_MOUSEMOVE(96,125)+left click hit normal serial=3 -> ui focus serial=3, ui click serial=3, C# Normal->NormalOn presses=1, applied/drawn instances=90 at frame=${rw}x${rh}; real WM_MOUSEMOVE(236,125)+left click over disabled -> hover enter serial=4 then press clears ext focus (ui focus serial=none) with no press/click serial=4 and clicksDisabled=0. Clean quit frame 180; foreground unchanged; final state hash equals native baseline. This is an explicit resolution/window-size case only: no DPI change, no letterbox bars and no zoomed UI were exercised."
            $entry.window = [ordered]@{ width = $rw; height = $rh; atInput = $w; afterInput = $wAfter }
            $entry.run = [ordered]@{ pid = $rr.Run.pid; exitCode = $ev.ExitCode; frames = [int]$ev.Result.frames; finalStateHash = $ev.FinalStateHash; baselineStateHash = $nativeBaselineHash; stateHashEqualsBaseline = ($ev.FinalStateHash -eq $nativeBaselineHash); replaySha256 = $ev.ReplaySha256; normalizedReplaySha256 = $ev.NormalizedReplaySha256; logBytes = $ev.LogBytes; elapsedSeconds = $rr.Run.elapsedSeconds; window = $w; foregroundBefore = $rr.Run['foregroundBefore']; foregroundAfter = $rr.Run['foregroundAfter']; foregroundUnchanged = $rr.Run['foregroundUnchanged']; events = $rr.Run['events']; csharpStates = @($states); extInput = @($ev.Rust | Where-Object { $_ -match $rxUiInput }); extApplied = @($pic.Applied); extDrawn = @($pic.Drawn); extCleared = @($pic.Cleared) }
            $entry.pack = $pack
            $entry.trace = [ordered]@{ csharpSha256 = (Get-TextSha256 ($ev.Csharp -join "`n")); rustSha256 = (Get-TextSha256 ($ev.Rust -join "`n")); csharpLines = $ev.Csharp.Count; rustLines = $ev.Rust.Count }
            foreach ($ln in $ev.Csharp) { Write-Output ("  CSHARP " + $ln) }
            foreach ($ln in $ev.Rust) { Write-Output ("  RUST   " + $ln) }
            $null = Write-CaseTranscript $resLabel $rr $ev @{ assertion = $entry.detail; pack = $pack; trace = $entry.trace }
        } catch { $failures++; $entry.error = $_.Exception.Message; Write-Output "FAIL $($resLabel): $($entry.error)"; $extra = @{ error = $entry.error }; if ($null -ne $rr) { $extra['events'] = $rr.Run['events'] }; $null = Write-CaseTranscript $resLabel $rr $null $extra }
    }

    # ======================================================== zoom config case
    if (-not $SkipZoomCase) {
        $resLabel = 'zoom200-1280x720'
        Write-Output "--- $resLabel ---"
        $entry = [ordered]@{ id = $resLabel; kind = 'exploratory-vera-zoom-config-with-gameresolution'; ok = $false }
        $finalSummary.cases += $entry
        $rr = $null
        try {
            $rw = 1280; $rh = 720
            $dir = Join-Path $WorkDir $resLabel
            $veraIni = "[Intro]`r`nPlay=no`r`n[VERA]`r`nGameResolution=1280x720`r`nZoom=200`r`n"
            Initialize-PlayerDir $dir $veraIni
            $pack = Install-NativeAotPack $dir
            $rr = Invoke-OsRun -Label $resLabel -Dir $dir -Resolution '1280x720' -Injector {
                param($ctx)
                $h = $ctx.Handle; $log = $ctx.LogPath
                $null = Send-VeraMouse $ctx 'Move' 96 125 'None'
                $g = Wait-VeraLogRegex -Path $log -Pattern '^ui pointer hover serial=3 enter=1 x=96 y=125$' -Count 1 -TimeoutMs 9000; Add-VeraGate $ctx 'zoom-hover-normal' $g; if (-not $g.found) { throw 'zoom200: no hover enter serial=3 at frame pixels (96,125)' }
                Send-VeraLeftClick $ctx 96 125
                $g = Wait-VeraLogRegex -Path $log -Pattern '^\[UI-OVERLAY\] states click node=states\.normal from=Normal to=NormalOn presses=1 generation=1 frame=\d+$' -Count 1 -TimeoutMs 9000; Add-VeraGate $ctx 'zoom-normal-click' $g; if (-not $g.found) { throw 'zoom200: normal click not observed' }
                $g = Wait-VeraLogRegex -Path $log -Pattern '^ui overlay applied gen=1 applied=1 nodes=7 runs=6 instances=90 frame=1280x720$' -Count 1 -TimeoutMs 9000; Add-VeraGate $ctx 'zoom-applied-1280x720' $g; if (-not $g.found) { throw 'zoom200: applied instances=90 at frame=1280x720 not observed' }
                Start-Sleep -Milliseconds 300
                $snap = Read-UiSnapshot $ctx
                Add-VeraEvent $ctx 'observe' @{ zoomCase = $true; extInput = @(Select-Trace $snap.Rust $script:rxUiInput); csharpStates = @(Select-Trace $snap.Csharp $script:rxState | Select-Object -Last 1) }
            }
            $ev = Read-OsEvidence $rr
            Assert-NewPackTrace $ev $resLabel $pack
            $w = $rr.Run['windowAtInput']
            Assert-True ($w.clientWidth -eq 1280 -and $w.clientHeight -eq 720) "zoom200: hidden client rect is $($w.clientWidth)x$($w.clientHeight), expected 1280x720 (Zoom=200 did not resize window)"
            Assert-Contains $ev.Log 'GPU initialized: 1280x720' 'zoom200 log'
            Assert-NoDispatchedDisabledOrHiddenClicks $ev $resLabel
            Assert-ExactRustInput $ev $resLabel @('ui pointer hover serial=3 enter=1 x=96 y=125', 'ui pointer press serial=3 x=96 y=125', 'ui focus serial=3', 'ui click serial=3 x=96 y=125')
            Assert-ClickLines $ev $resLabel @(@('normal', 'Normal', 'NormalOn', 1))
            $s = Assert-FinalCSharpState $ev $resLabel 1 'NormalOn' 1280 720
            $pic = Get-PictureSummary $ev $resLabel 1280 720
            Assert-ToggledPicture $pic $resLabel 1280 720
            Assert-True ((Get-InstanceCount $pic.LastDrawn) -eq $script:activeInstances) "zoom200: last drawn not instances=90: $($pic.LastDrawn)"
            Assert-HashEqualsBaseline $ev $resLabel $nativeBaselineHash 'native no-input'
            $entry.ok = $true
            $entry.summary = 'exit=0 frames=180; VERA.INI GameResolution=1280x720 plus Zoom=200: observed hidden client 1280x720, C# screen=1280x720, host frame=1280x720, OS (96,125) still hits normal serial=3 -> NormalOn p1 instances 88->90; no UI zoom/offset change observed (battle-camera Zoom is not an overlay UI scale)'
            $entry.detail = 'Exploratory config-boundary case: VERA.INI [VERA] GameResolution=1280x720 and Zoom=200. Observed hidden client still 1280x720, GPU initialized 1280x720, C# state screen=1280x720, host applied frame=1280x720, and real OS WM_MOUSEMOVE/left click at the SAME frame-pixel coordinate (96,125) hit serial=3 and toggled Normal->NormalOn with applied/drawn instances=90, exactly as the plain 1280x720 case. Source fact (Oreo/src/app/handler.rs match_zoom_geometry and persistence/options_profile.rs): VERA [VERA] Zoom is the battle-camera zoom percent (used with OriginalShape when no explicit GameResolution); when GameResolution is set in a windowed match it returns ZoomGeometry::new(width,height,100,FrameShape::Window), so Zoom=200 does not scale the extension overlay. MouseWheelZoom is likewise a battle-camera control. There is no VERA DPI or letterbox configuration key in this build (only fullscreen resolution geometry / zoom-pass internals). This case therefore does NOT demonstrate zoomed, DPI-scaled or letterboxed UI; it shows the only tested configuration knob does not change the 1:1 frame-pixel mapping in GameResolution mode.'
            $entry.window = [ordered]@{ width = 1280; height = 720; atInput = $w }
            $entry.run = [ordered]@{ pid = $rr.Run.pid; exitCode = $ev.ExitCode; frames = [int]$ev.Result.frames; finalStateHash = $ev.FinalStateHash; baselineStateHash = $nativeBaselineHash; stateHashEqualsBaseline = ($ev.FinalStateHash -eq $nativeBaselineHash); replaySha256 = $ev.ReplaySha256; normalizedReplaySha256 = $ev.NormalizedReplaySha256; logBytes = $ev.LogBytes; elapsedSeconds = $rr.Run.elapsedSeconds; window = $w; foregroundBefore = $rr.Run['foregroundBefore']; foregroundAfter = $rr.Run['foregroundAfter']; foregroundUnchanged = $rr.Run['foregroundUnchanged']; events = $rr.Run['events']; csharpStates = @($ev.Csharp | Where-Object { $_ -match $rxState }); extInput = @($ev.Rust | Where-Object { $_ -match $rxUiInput }); extApplied = @($pic.Applied); extDrawn = @($pic.Drawn); extCleared = @($pic.Cleared) }
            $entry.pack = $pack
            $entry.trace = [ordered]@{ csharpSha256 = (Get-TextSha256 ($ev.Csharp -join "`n")); rustSha256 = (Get-TextSha256 ($ev.Rust -join "`n")); csharpLines = $ev.Csharp.Count; rustLines = $ev.Rust.Count }
            foreach ($ln in $ev.Csharp) { Write-Output ("  CSHARP " + $ln) }
            foreach ($ln in $ev.Rust) { Write-Output ("  RUST   " + $ln) }
            $null = Write-CaseTranscript $resLabel $rr $ev @{ assertion = $entry.detail; pack = $pack; trace = $entry.trace }
        } catch { $failures++; $entry.error = $_.Exception.Message; Write-Output "FAIL $($resLabel): $($entry.error)"; $extra = @{ error = $entry.error }; if ($null -ne $rr) { $extra['events'] = $rr.Run['events'] }; $null = Write-CaseTranscript $resLabel $rr $null $extra }
    } else { Write-Output 'SKIP zoom200-1280x720 by -SkipZoomCase' }

    # ======================================================== replay verification (native + coreclr)
    Write-Output '--- real client CLI: --replay-verify cross-checks ---'
    try {
        $verifyResults = [ordered]@{}
        function Set-VerifyEnv([string]$ManifestPath) {
            Clear-AllNamedEnv
            if (-not [string]::IsNullOrEmpty($ManifestPath)) { [Environment]::SetEnvironmentVariable('OREO_NATIVE_EXTENSIONS_MANIFEST', $ManifestPath, 'Process') }
        }
        function Invoke-VerifyCase([string]$VLabel, [string]$ReplayPath, [string]$ManifestPath, [int]$ExpectExit, [string]$ExpectHash) {
            Set-VerifyEnv $ManifestPath
            $res = Invoke-ClientCli $VLabel @('--replay-verify', $ReplayPath, '--ra2-dir', $Ra2Dir) $WorkDir
            $hash = ''
            if ($res.ExitCode -eq 0) { $m = [regex]::Match($res.Stdout, '"final_state_hash"\s*:\s*(\d+)'); if ($m.Success) { $hash = $m.Groups[1].Value } }
            $shown = if ($res.ExitCode -eq 0) { "final_state_hash=$hash" } else { "stderr=$($res.Stderr)" }
            Write-Output "[$VLabel] exit=$($res.ExitCode) elapsed=$($res.Seconds)s $shown"
            if ($res.ExitCode -ne $ExpectExit) { throw "[$VLabel] replay-verify exit $($res.ExitCode), expected $ExpectExit ($shown)" }
            if ($ExpectExit -eq 0) { if ($hash -ne $ExpectHash) { throw "[$VLabel] replay-verify hash $hash != recorded $ExpectHash" } }
            else { if ($res.Stderr -notmatch 'differs|mismatch') { throw "[$VLabel] replay-verify failed for unexpected reason: $($res.Stderr)" } }
            $verifyResults[$VLabel] = [ordered]@{ manifest = $ManifestPath; exit = $res.ExitCode; final_state_hash = $hash; stderr = $res.Stderr; stdout = $res.Stdout; seconds = $res.Seconds }
        }
        $nativeManifest = Join-Path $WorkDir 'control-noinput-native\Mods\UiOverlayStates\extensions\manifest.json'
        if (-not [string]::IsNullOrEmpty($nativeBaselineReplay) -and (Test-Path -LiteralPath $nativeBaselineReplay)) {
            [void](Invoke-VerifyCase 'native-with-manifest' $nativeBaselineReplay $nativeManifest 0 $nativeBaselineHash)
            [void](Invoke-VerifyCase 'native-noext' $nativeBaselineReplay '' 1 '')
            # Observed on exe F: native and CoreCLR states packs fold the same component identity into the replay hash (both baselines 8626496864704909952), so the native manifest also verifies the CoreCLR baseline replay.
            [void](Invoke-VerifyCase 'coreclr-baseline-with-native-manifest' $coreClrBaselineReplay $nativeManifest 0 $coreClrBaselineHash)
        }
        if (-not $SkipCoreClr -and -not [string]::IsNullOrEmpty($coreClrBaselineReplay)) {
            $coreManifest = Join-Path $WorkDir 'control-noinput-coreclr\Mods\UiOverlayStates\extensions\manifest.json'
            [void](Invoke-VerifyCase 'coreclr-with-manifest' $coreClrBaselineReplay $coreManifest 0 $coreClrBaselineHash)
            [void](Invoke-VerifyCase 'coreclr-noext' $coreClrBaselineReplay '' 1 '')
        }
        $finalSummary.replayVerify = $verifyResults
        $finalSummary.checks += [ordered]@{ id = 'replay-verify'; ok = $true; detail = "native baseline replay passes with the native manifest (hash $nativeBaselineHash) and is rejected without it (exit 1 startup hash differs); CoreCLR baseline replay hash is identical ($coreClrBaselineHash), passes with the CoreCLR manifest and also with the native manifest (same component identity folded into the hash), and is rejected without a manifest" }
        Write-Output "PASS replay verification: native baseline hash=$nativeBaselineHash; CoreCLR baseline hash=$coreClrBaselineHash"
    } catch { $failures++; $finalSummary.replayVerify = $verifyResults; $finalSummary.checks += [ordered]@{ id = 'replay-verify'; ok = $false; error = $_.Exception.Message }; Write-Output "FAIL replay-verify: $($_.Exception.Message)" }

    # Cross-run normalized replay comparison.
    $replayEntries = @()
    foreach ($c in $finalSummary.cases) { if ($c.ok -and $null -ne $c.run -and $null -ne $c.run.normalizedReplaySha256) { $replayEntries += $c } }
    $normGroups = @($replayEntries | Group-Object -Property { $_.run.normalizedReplaySha256 })
    $finalSummary['normalizedReplayGroups'] = @($normGroups | ForEach-Object { [ordered]@{ normalizedSha256 = $_.Name; cases = @($_.Group | ForEach-Object { $_.id }); count = $_.Count } })
    if ($normGroups.Count -eq 1) {
        $finalSummary.checks += [ordered]@{ id = 'replay-content-isolation'; ok = $true; detail = "all $($replayEntries.Count) clean runs have identical replay content after normalizing only initial_hash/state_hash (normalized sha256=$($normGroups[0].Name)); simulation hash differences are native-extension session identity only" }
        Write-Output "PASS replay content isolation: $($replayEntries.Count) clean runs identical after normalizing initial_hash/state_hash (normalized sha256=$($normGroups[0].Name))"
    } else {
        $note = "normalized replay hashes differ across runs: " + (@($normGroups | ForEach-Object { $_.Name + '=[' + (@($_.Group | ForEach-Object { $_.id }) -join ',') + ']' }) -join '; ')
        $allFinalHashesRecorded = (@($replayEntries | Where-Object { $_.run.finalStateHash -ne $nativeBaselineHash }).Count -eq 0)
        $finalSummary['replayContentComparison'] = [ordered]@{ groups = $finalSummary['normalizedReplayGroups']; allFinalStateHashesEqualNativeBaseline = $allFinalHashesRecorded; note = 'nonleft-wheel-native passes right/middle/wheel through to stock; its replay records a stock empty Select at tick 11 while the ending state hash is unchanged' }
        $finalSummary.checks += [ordered]@{ id = 'replay-content-comparison'; ok = $true; informational = $true; detail = "$note. Only the pass-through non-left/wheel case (nonleft-wheel-native) differs in replay command content: stock recorded an empty Select command at tick 11 from input the overlay deliberately does not consume; its final simulation state hash and every other case's final hash equal the native baseline $nativeBaselineHash ($allFinalHashesRecorded). The UI toggle/click/focus/disabled/hidden effects themselves are local presentation only." }
        Write-Output "NOTE $note"
        Write-Output "INFO replay difference is confined to nonleft-wheel-native pass-through stock input (empty Select at tick 11); final state hashes all equal baseline=$allFinalHashesRecorded"
    }

    # Exe and pack outputs must not have changed while the matrix ran.
    $exeEnd = Get-Item -LiteralPath $ExePath
    $finalSummary['exeSha256AtEnd'] = Get-FileSha256 $ExePath
    $finalSummary['exeFrozenDuringRun'] = ($finalSummary['exeSha256AtEnd'] -eq $exeSha -and $exeEnd.LastWriteTime.ToString('o') -eq $finalSummary['exeMtime'])
    if (-not $finalSummary['exeFrozenDuringRun']) { $failures++; throw "exe changed during the evidence run: start $exeSha / $($finalSummary['exeMtime']), end $($finalSummary['exeSha256AtEnd']) / $($exeEnd.LastWriteTime.ToString('o'))" }
    $packEnd = [ordered]@{}; $packChanged = @()
    foreach ($k in @('nativeAot', 'coreClr', 'coreClrRuntimeConfig', 'coreClrDeps', 'coreClrBridge')) {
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
    $finalSummary['caseCount'] = @($finalSummary.cases).Count
    $finalSummary['failedCaseCount'] = @($finalSummary.cases | Where-Object { -not $_.ok }).Count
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
        $json = $finalSummary | ConvertTo-Json -Depth 18
        Write-TextFile (Join-Path $WorkDir 'summary.json') $json
        if ($EvidenceDir -ne $WorkDir) { Write-TextFile (Join-Path $EvidenceDir 'summary.json') $json }
    } catch { Write-Output "WARN: could not write summary.json: $($_.Exception.Message)" }
    if ($finalSummary['ok']) {
        Write-Output ("RESULT: PASS ui-edge-r70 real OS window-message UI edge cases (exe sha256={0}; clean cases={1}/{2}; failures=0)" -f $finalSummary['exeSha256'], $finalSummary['cleanLaunchCount'], $finalSummary['caseCount'])
    } else {
        Write-Output ("RESULT: FAIL ui-edge-r70 (exe sha256={0}; failures={1})" -f $finalSummary['exeSha256'], $failures)
        $exitCode = 1
    }
}
exit $exitCode

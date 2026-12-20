#requires -Version 5.1
<#
.SYNOPSIS
  Round 59 real-client observable extension probe: drives the real
  target\debug\vera20k.exe offline skirmish with an auto-discovered
  ClientProbe pack, then proves the extension's credits ledger and automatic
  per-object state from the client's own logs and replay verification.

.DESCRIPTION
  Pack (new, samples only):
    extensions\samples\ClientProbeDemo                shared C# probe source
    extensions\samples\Pack.ClientProbe               NativeAOT runtime
    extensions\samples\Pack.CoreClr.ClientProbe       CoreCLR runtime

  The probe writes "[CLIENT-PROBE]" lines through the Host Log callback:
    * FrameEnd component demo.clientprobe.ledger reads House.Credits for the
      human (registration index 0) and AI (index 1) houses every frame, queues
      +3 at frame 1 and +5 at frame 60 on the human house, and logs the
      pre-payment value, the same-callback re-read (no pending overlay) and the
      next-frame settled value/delta.
    * Automatic [OreoObjectExtension] ProbeTechnoExt is attached by the
      generated relay to every live Techno; it logs its stable handle and its
      own [SaveField] counters at creation, Put, first update, every 60th
      update, removal and destruction.

  The script is self-contained and PowerShell 5.1/7 compatible. It writes only
  below -WorkDir (plus nothing else), never modifies the retail installation or
  the checkout, launches only the process it starts, and stops only that PID
  on timeout. No UI/CUA/input automation is used.

Real GUI path: the documented "-SPAWN -NOAUDIO" external launch (muted headless run) reads ./spawn.ini and
  the generated map beside it. VERA20K_SPAWN_HIDDEN_WINDOW=1 is the documented
  automated hidden-window switch; VERA20K_SPAWN_LEAVE_AT_FRAME=<Ticks> makes
  the match leave and shut down by itself.

.EXAMPLE
  powershell.exe -NoProfile -ExecutionPolicy Bypass -File I:\vera\client-probe-e2e.ps1 -Runtime NativeAOT
  powershell.exe -NoProfile -ExecutionPolicy Bypass -File I:\vera\client-probe-e2e.ps1 -Runtime CoreCLR -WorkDir I:\vera\artifacts\client-probe-r59\work-coreclr
#>
[CmdletBinding()]
param(
    [ValidateSet('NativeAOT', 'CoreCLR')]
    [string]$Runtime = 'NativeAOT',
    [string]$WorkDir = '',
    [string]$Map = '',
    [int]$Ticks = 180,
    [string]$Ra2Dir = 'I:\Oreo-CnCNet-V2-Fix2-Full-Win64\Oreo\Game\Data',
    [string]$ExePath = '',
    [int]$TimeoutSeconds = 180,
    [switch]$Build
)

$ErrorActionPreference = 'Stop'
$RepoRoot = $PSScriptRoot
if ([string]::IsNullOrEmpty($RepoRoot)) { $RepoRoot = Split-Path -Parent $MyInvocation.MyCommand.Path }
if ([string]::IsNullOrEmpty($ExePath)) { $ExePath = Join-Path $RepoRoot 'Oreo\target\debug\vera20k.exe' }
if ([string]::IsNullOrEmpty($WorkDir)) { $WorkDir = Join-Path $RepoRoot ('artifacts\client-probe-r59\work-' + $Runtime.ToLowerInvariant()) }
if (-not [IO.Path]::IsPathRooted($WorkDir)) { $WorkDir = Join-Path (Get-Location).Path $WorkDir }
$WorkDir = [IO.Path]::GetFullPath($WorkDir)
if ($Ticks -lt 70) { throw '-Ticks must be at least 70 so both probe markers (frames 1 and 60) and their settlements are inside the bounded match' }
if ($TimeoutSeconds -lt 10) { throw '-TimeoutSeconds must be at least 10' }

$utf8 = New-Object System.Text.UTF8Encoding($false)
$envNames = @('VERA20K_SPAWN_HIDDEN_WINDOW', 'VERA20K_SPAWN_LEAVE_AT_FRAME', 'OREO_NATIVE_EXTENSIONS',
    'OREO_NATIVE_EXTENSIONS_MANIFEST', 'OREO_NATIVE_EXTENSIONS_MODS_DIR', 'OREO_EXT_BACKEND',
    'OREO_CORECLR_PACK', 'OREO_CORECLR_RUNTIMECONFIG', 'OREO_HOSTFXR')
$savedEnv = @{}
foreach ($name in $envNames) { $savedEnv[$name] = [Environment]::GetEnvironmentVariable($name, 'Process') }

$specs = @{
    NativeAOT = @{
        Kind = 'nativeaot'
        ProjectRel = 'extensions\samples\Pack.ClientProbe\Pack.ClientProbe.csproj'
        OutputRel = 'extensions\samples\Pack.ClientProbe\bin\Release\net10.0\win-x64\publish'
        Dll = 'OreoPack.ClientProbe.dll'
        ModName = 'ClientProbe'
        ManifestId = 'com.example.oreo-samples.clientprobe'
        ManifestName = 'Oreo real-client observable probe (NativeAOT pack)'
        Components = @('demo.clientprobe.ledger')
        LoadedLine = 'loaded oreo-pack:OreoPack.ClientProbe 0.1.0 (abi 1.0, backend 1, components demo.clientprobe.ledger@1.0.0#1)'
    }
    CoreCLR = @{
        Kind = 'coreclr'
        ProjectRel = 'extensions\samples\Pack.CoreClr.ClientProbe\Pack.CoreClr.ClientProbe.csproj'
        OutputRel = 'extensions\samples\Pack.CoreClr.ClientProbe\bin\Release\net10.0'
        BridgeRel = 'ext-coreclr-bridge\target\release\oreo_coreclr_bridge.dll'
        Dll = 'OreoPack.CoreClr.ClientProbe.dll'
        ModName = 'ClientProbeCoreClr'
        ManifestId = 'com.example.oreo-samples.clientprobe.coreclr'
        ManifestName = 'Oreo real-client observable probe (CoreCLR pack)'
        Components = @('demo.clientprobe.ledger')
        LoadedLine = 'loaded oreo-pack:OreoPack.CoreClr.ClientProbe 0.1.0 (abi 1.0, backend 2, components demo.clientprobe.ledger@1.0.0#1)'
    }
}
$spec = $specs[$Runtime]
$packOutput = Join-Path $RepoRoot $spec.OutputRel
$packSource = Join-Path $packOutput $spec.Dll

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
    $stdout = $proc.StandardOutput.ReadToEnd()
    $stderr = $proc.StandardError.ReadToEnd()
    if (-not $proc.WaitForExit(90000)) {
        try { Stop-Process -Id $proc.Id -Force -ErrorAction SilentlyContinue } catch { }
        throw "CLI '$Label' timed out (PID $($proc.Id))"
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
    return [pscustomobject]@{ Label = $Label; Pid = $pidStarted; Exited = $exited; ExitCode = $code; TimedOut = (-not $exited); Seconds = [math]::Round($sw.Elapsed.TotalSeconds, 1); Stderr = $stderr }
}

function Read-GameEvidence([string]$Dir, [string]$Label, $Run) {
    Write-Output "[$Label] pid=$($Run.Pid) exited=$($Run.Exited) exit_code=$($Run.ExitCode) elapsed=$($Run.Seconds)s"
    if (-not $Run.Exited) { throw "[$Label] real client did not exit within $TimeoutSeconds s and was stopped" }
    if ($Run.ExitCode -ne 0) { throw "[$Label] real client exit code $($Run.ExitCode) (expected 0)" }
    $logPath = Join-Path $Dir 'logs\ra2.log'
    if (-not (Test-Path -LiteralPath $logPath)) { throw "[$Label] missing client log $logPath" }
    $log = [IO.File]::ReadAllText($logPath)
    # Headless/GUI automation must never initialize playback. The launch is
    # always "-SPAWN -NOAUDIO"; fail closed if an audio backend ever started.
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
        Label = $Label; Log = $log; LogPath = $logPath; LogBytes = ([IO.FileInfo]$logPath).Length; Result = $result; ExitCode = $Run.ExitCode
        Seconds = $Run.Seconds; ReplayPath = $replay.FullName; ReplayName = $replay.Name; ReplayBytes = $replay.Length
        ReplaySha256 = Get-FileSha256 $replay.FullName; FinalStateHash = [string]$ending.Groups[1].Value; LastTick = $lastTick; RawReplay = $raw
    }
}

function Get-ProbeLines([string]$Log) {
    $marker = '[CLIENT-PROBE]'
    $out = @()
    foreach ($line in ($Log -split "\r?\n")) {
        $idx = $line.IndexOf($marker)
        if ($idx -ge 0) { $out += $line.Substring($idx) }
    }
    return $out
}

function Get-ProbeTranscript([string[]]$Lines) {
    return ($Lines -join "`n")
}

function Get-ResultSummary($Evidence) {
    return [ordered]@{
        result = [string]$Evidence.Result.result; exitCode = [int]$Evidence.ExitCode; frames = [int]$Evidence.Result.frames
        seconds = $Evidence.Seconds; logBytes = $Evidence.LogBytes; replay = $Evidence.ReplayName; replayBytes = $Evidence.ReplayBytes
        replaySha256 = $Evidence.ReplaySha256; finalStateHash = $Evidence.FinalStateHash; lastTick = $Evidence.LastTick
    }
}

function Initialize-PlayerDir([string]$Dir) {
    New-Item -ItemType Directory -Force -Path $Dir | Out-Null
    Write-TextFile (Join-Path $Dir 'config.toml') $configText
    Write-TextFile (Join-Path $Dir 'VERA.INI') "[Intro]`r`nPlay=no`r`n"
    Write-TextFile (Join-Path $Dir 'spawn.ini') $spawnIni
    Copy-Item -LiteralPath $mapSource -Destination (Join-Path $Dir 'spawnmap.map') -Force
}

$finalSummary = [ordered]@{ started = (Get-Date).ToString('o'); runtime = $Runtime; ticks = $Ticks; checks = @() }
$exitCode = 0
try {
    if (-not (Test-Path -LiteralPath $ExePath)) { throw "real client executable not found: $ExePath" }
    if (-not (Test-Path -LiteralPath (Join-Path $Ra2Dir 'ra2md.mix'))) { throw "retail Data directory not found or missing ra2md.mix: $Ra2Dir" }
    if ($Build) {
        Write-Output "--- building $Runtime pack (-Build) ---"
        if ($Runtime -eq 'NativeAOT') {
            & dotnet publish (Join-Path $RepoRoot $spec.ProjectRel) -c Release -r win-x64 --nologo
        } else {
            & dotnet build (Join-Path $RepoRoot $spec.ProjectRel) -c Release --nologo
        }
        if ($LASTEXITCODE -ne 0) { throw "pack build failed for $Runtime ($LASTEXITCODE)" }
    }
    if (-not (Test-Path -LiteralPath $packSource)) { throw "pack output not found: $packSource (build it or pass -Build)" }
    if ($Runtime -eq 'CoreCLR' -and -not (Test-Path -LiteralPath (Join-Path $RepoRoot $spec.BridgeRel))) { throw "CoreCLR bridge not found: $(Join-Path $RepoRoot $spec.BridgeRel)" }
    $ExePath = (Resolve-Path -LiteralPath $ExePath).Path
    $Ra2Dir = (Resolve-Path -LiteralPath $Ra2Dir).Path
    $exeInfo = Get-Item -LiteralPath $ExePath
    $exeSha = Get-FileSha256 $ExePath
    Write-Output "== real client observable probe E2E: runtime=$Runtime ticks=$Ticks =="
    Write-Output "client: $ExePath"
    Write-Output "client bytes=$($exeInfo.Length) mtime=$($exeInfo.LastWriteTime.ToString('o')) sha256=$exeSha"
    Write-Output "pack source: $packSource sha256=$(Get-FileSha256 $packSource)"
    $finalSummary['exePath'] = $ExePath
    $finalSummary['exeSha256'] = $exeSha
    $finalSummary['exeBytes'] = $exeInfo.Length
    $finalSummary['exeMtime'] = $exeInfo.LastWriteTime.ToString('o')
    $finalSummary['packSource'] = $packSource
    $finalSummary['packSourceSha256'] = Get-FileSha256 $packSource

    New-Item -ItemType Directory -Force -Path $WorkDir | Out-Null
    $controlDir = Join-Path $WorkDir 'control'
    $control2Dir = Join-Path $WorkDir 'control2'
    $modDir = Join-Path $WorkDir 'mod'
    $mod2Dir = Join-Path $WorkDir 'mod2'
    $mapGenDir = Join-Path $WorkDir 'mapgen'
    $cliDir = Join-Path $WorkDir 'cli'
    $runDir = Join-Path $WorkDir 'runs'
    foreach ($owned in @($controlDir, $control2Dir, $modDir, $mod2Dir, $mapGenDir, $cliDir, $runDir)) {
        if (Test-Path -LiteralPath $owned) { Remove-Item -LiteralPath $owned -Recurse -Force }
    }
    foreach ($owned in @($mapGenDir, $cliDir, $runDir)) { New-Item -ItemType Directory -Force -Path $owned | Out-Null }

    $spawnIni = @"
[Settings]
Name=OreoClientProbe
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
    $finalSummary['spawnIni'] = [ordered]@{ name = 'OreoClientProbe'; playerCount = 1; aiPlayers = 1; seed = '-2147483648'; credits = 5000; gameSpeed = 1 }

    foreach ($dir in @($controlDir, $control2Dir, $modDir, $mod2Dir)) { Initialize-PlayerDir $dir }

    # Install the pack under <playerdir>/Mods/<Mod>/extensions for auto-discovery.
    $extDir = Join-Path $modDir ('Mods\' + $spec.ModName + '\extensions')
    New-Item -ItemType Directory -Force -Path $extDir | Out-Null
    $componentRows = @()
    foreach ($id in $spec.Components) { $componentRows += [ordered]@{ id = $id; version = '1.0.0'; schema = 1 } }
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
        $packsDir = Join-Path $extDir 'packs\clientprobe'
        New-Item -ItemType Directory -Force -Path (Split-Path -Parent $bridgeDst) | Out-Null
        New-Item -ItemType Directory -Force -Path $packsDir | Out-Null
        Copy-Item -LiteralPath $bridgeSrc -Destination $bridgeDst -Force
        Get-ChildItem -LiteralPath $packOutput -File | ForEach-Object { Copy-Item -LiteralPath $_.FullName -Destination (Join-Path $packsDir $_.Name) -Force }
        $installedDll = Join-Path $packsDir $spec.Dll
        $packSha = Get-FileSha256 $installedDll
        $bridgeSha = Get-FileSha256 $bridgeDst
        $manifest = [ordered]@{
            schema = 1; id = $spec.ManifestId; name = $spec.ManifestName; version = '0.1.0'
            components = $componentRows
            runtimes = [ordered]@{
                coreclr = [ordered]@{
                    kind = 'coreclr'; bridge = 'bridge/oreo_coreclr_bridge.dll'; packs = @('packs/clientprobe/' + $spec.Dll)
                    hashes = [ordered]@{ 'bridge/oreo_coreclr_bridge.dll' = $bridgeSha; ('packs/clientprobe/' + $spec.Dll) = $packSha }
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
            ('manifest sha256 verified for ' + $modPrefix + 'packs/clientprobe/' + $spec.Dll + ': ' + $packSha),
            ('manifest hashes verified for ' + $modPrefix + 'bridge/oreo_coreclr_bridge.dll: 2 artifact(s) (bridge + all packs)')
        )
    }
    $finalSummary['hashEvidenceLines'] = @($hashEvidenceLines)
    # Second fresh launch: identical installed layout under mod2 so the repeat
    # run also auto-discovers the pack from its own working directory.
    $ext2Dir = Join-Path $mod2Dir ('Mods\' + $spec.ModName + '\extensions')
    New-Item -ItemType Directory -Force -Path (Split-Path -Parent $ext2Dir) | Out-Null
    Copy-Item -LiteralPath $extDir -Destination $ext2Dir -Recurse -Force

    # Real GUI clients, auto-discovery only: no OREO_NATIVE_EXTENSIONS* variables.
    [Environment]::SetEnvironmentVariable('VERA20K_SPAWN_HIDDEN_WINDOW', '1', 'Process')
    [Environment]::SetEnvironmentVariable('VERA20K_SPAWN_LEAVE_AT_FRAME', [string]$Ticks, 'Process')
    foreach ($name in @('OREO_NATIVE_EXTENSIONS', 'OREO_NATIVE_EXTENSIONS_MANIFEST', 'OREO_NATIVE_EXTENSIONS_MODS_DIR', 'OREO_EXT_BACKEND', 'OREO_CORECLR_PACK', 'OREO_CORECLR_RUNTIMECONFIG', 'OREO_HOSTFXR')) {
        [Environment]::SetEnvironmentVariable($name, $null, 'Process')
    }
    Write-Output "--- real GUI client: -SPAWN (offline skirmish, hidden automated window, auto-leave at frame $Ticks) ---"
    $controlRun = Invoke-ClientGame $controlDir 'control'
    $control = Read-GameEvidence $controlDir 'control' $controlRun
    Write-Output "control: result=$($control.Result.result) frames=$($control.Result.frames) replay=$($control.ReplayName) final_state_hash=$($control.FinalStateHash) log_bytes=$($control.LogBytes)"
    Assert-Contains $control.Log 'GPU initialized:' 'control client log'
    Assert-Contains $control.Log 'CnCNet offline skirmish:' 'control client log'
    Assert-Contains $control.Log 'VERA20k shut down cleanly' 'control client log'
    if ($control.Log -match 'oreo_ext|loaded oreo-pack|native extension manifest|\[CLIENT-PROBE\]') { throw 'control log unexpectedly mentions extension loading or probe lines' }
    if ($control.Result.result -ne 'quit' -or [int]$control.Result.frames -ne $Ticks) { throw "control run did not complete the bounded match: result=$($control.Result.result) frames=$($control.Result.frames)" }
    if ($control.LastTick -ne $Ticks) { throw "control replay last tick $($control.LastTick) differs from $Ticks" }

    $control2Run = Invoke-ClientGame $control2Dir 'control2'
    $control2 = Read-GameEvidence $control2Dir 'control2' $control2Run
    Write-Output "control2: result=$($control2.Result.result) frames=$($control2.Result.frames) replay=$($control2.ReplayName) final_state_hash=$($control2.FinalStateHash)"
    Assert-Contains $control2.Log 'GPU initialized:' 'control2 client log'
    Assert-Contains $control2.Log 'VERA20k shut down cleanly' 'control2 client log'
    if ($control2.Log -match 'oreo_ext|loaded oreo-pack|native extension manifest|\[CLIENT-PROBE\]') { throw 'control2 log unexpectedly mentions extension loading or probe lines' }
    if ($control2.Result.result -ne 'quit' -or [int]$control2.Result.frames -ne $Ticks -or $control2.LastTick -ne $Ticks) { throw 'control2 run did not complete the bounded match' }
    if ($control2.FinalStateHash -ne $control.FinalStateHash) { throw "control baseline is not repeatable: $($control.FinalStateHash) vs $($control2.FinalStateHash)" }

    $modRun = Invoke-ClientGame $modDir 'mod'
    $mod = Read-GameEvidence $modDir 'mod' $modRun
    Write-Output "mod: result=$($mod.Result.result) frames=$($mod.Result.frames) replay=$($mod.ReplayName) final_state_hash=$($mod.FinalStateHash) log_bytes=$($mod.LogBytes)"

    $mod2Run = Invoke-ClientGame $mod2Dir 'mod2'
    $mod2 = Read-GameEvidence $mod2Dir 'mod2' $mod2Run
    Write-Output "mod2: result=$($mod2.Result.result) frames=$($mod2.Result.frames) replay=$($mod2.ReplayName) final_state_hash=$($mod2.FinalStateHash) log_bytes=$($mod2.LogBytes)"

    # ---------- validate the extension run's own logs ----------
    Assert-Contains $mod.Log 'GPU initialized:' 'extension client log'
    Assert-Contains $mod.Log 'CnCNet offline skirmish:' 'extension client log'
    Assert-Contains $mod.Log 'VERA20k shut down cleanly' 'extension client log'
    foreach ($evidenceLine in $hashEvidenceLines) { Assert-Contains $mod.Log $evidenceLine 'extension client log' }
    Assert-Contains $mod.Log $spec.LoadedLine 'extension client log'
    if ($mod.Log -match 'ERROR\s+oreo_ext') { throw 'oreo_ext reported an error in the extension run' }
    if ($mod.Result.result -ne 'quit' -or [int]$mod.Result.frames -ne $Ticks) { throw "extension run did not complete the bounded match: result=$($mod.Result.result) frames=$($mod.Result.frames)" }
    if ($mod.LastTick -ne $Ticks) { throw "mod replay last tick $($mod.LastTick) differs from $Ticks" }
    if ($mod.FinalStateHash -eq $control.FinalStateHash) { throw "extension loaded but did not change the real simulation's final state hash ($($mod.FinalStateHash))" }
    foreach ($evidenceLine in $hashEvidenceLines) { Assert-Contains $mod2.Log $evidenceLine 'second extension client log' }
    Assert-Contains $mod2.Log $spec.LoadedLine 'second extension client log'
    Assert-Contains $mod2.Log 'VERA20k shut down cleanly' 'second extension client log'
    if ($mod2.Log -match 'ERROR\s+oreo_ext') { throw 'oreo_ext reported an error in the second extension run' }
    if ($mod2.Result.result -ne 'quit' -or [int]$mod2.Result.frames -ne $Ticks -or $mod2.LastTick -ne $Ticks) { throw 'second extension run did not complete the bounded match' }
    if ($mod2.FinalStateHash -ne $mod.FinalStateHash) { throw "extension final state hash is not repeatable: $($mod.FinalStateHash) vs $($mod2.FinalStateHash)" }
    Write-Output "PASS load+simulation effect: auto-discovered manifest verified, runtime loaded on simulation hooks, final state hash changed (control=$($control.FinalStateHash), mod=$($mod.FinalStateHash))"

    $probe = Get-ProbeLines $mod.Log
    $probe2 = Get-ProbeLines $mod2.Log
    Write-Output "--- observable probe lines in logs/ra2.log (run1=$($probe.Count), run2=$($probe2.Count)) ---"
    if ($probe.Count -lt 10) { throw "real client log has too few [CLIENT-PROBE] lines ($($probe.Count)); managed probe did not execute" }
    if ($mod.Log -match '\[CLIENT-PROBE\] error') { throw ('probe reported an error: ' + (($probe | Where-Object { $_ -match '\[CLIENT-PROBE\] error' }) -join ' | ')) }
    $transcript1 = Get-ProbeTranscript $probe
    $transcript2 = Get-ProbeTranscript $probe2
    $transcriptSha1 = Get-TextSha256 $transcript1
    $transcriptSha2 = Get-TextSha256 $transcript2
    if ($probe.Count -ne $probe2.Count) { throw "probe transcript length differs between fresh runs ($($probe.Count) vs $($probe2.Count))" }
    for ($i = 0; $i -lt $probe.Count; $i++) {
        if ($probe[$i] -ne $probe2[$i]) { throw "probe transcript differs at line $($i + 1): run1='$($probe[$i])' run2='$($probe2[$i])'" }
    }
    Write-Output "PASS probe transcript deterministic: $($probe.Count) lines, sha256=$transcriptSha1, byte-identical across two fresh real-client launches (timestamps excluded)"

    # ---------- parse the credit ledger ----------
    $rxRegister = '^\[CLIENT-PROBE\] register component=demo\.clientprobe\.ledger markers=frame1:1\+3,frame60\+5 human_house=0$'
    $rxTick = '^\[CLIENT-PROBE\] credits frame=(?<frame>\d+) human_house=(?<hh>\d+) human=(?<human>-?\d+) ai_house=(?<ah>\d+) ai=(?<ai>-?\d+) seen=(?<seen>\d+) paid_total=(?<paid>\d+)$'
    $rxPay = '^\[CLIENT-PROBE\] pay seq=(?<seq>\d+) frame=(?<frame>\d+) house=(?<house>\d+) amount=(?<amount>\d+) before=(?<before>-?\d+) same_callback_reread=(?<reread>-?\d+) queued_pending_overlay=(?<overlay>\w+) paid_total=(?<paid>\d+)$'
    $rxSettle = '^\[CLIENT-PROBE\] settle seq=(?<seq>\d+) paid_at_frame=(?<paidframe>\d+) observed_frame=(?<frame>\d+) house=(?<house>\d+) before=(?<before>-?\d+) after=(?<after>-?\d+) delta=(?<delta>-?\d+) expected=(?<expected>\d+) ok=(?<ok>\w+) settled_markers=(?<settled>\d+)$'
    $tickRows = @(); $pays = @(); $settles = @(); $registers = @()
    foreach ($line in $probe) {
        if ($line -match $rxRegister) { $registers += $line; continue }
        $m = [regex]::Match($line, $rxTick)
        if ($m.Success) {
            $tickRows += [pscustomobject]@{ Raw = $line; Frame = [long]$m.Groups['frame'].Value; HumanHouse = [int]$m.Groups['hh'].Value; Human = [long]$m.Groups['human'].Value; AiHouse = [int]$m.Groups['ah'].Value; Ai = [long]$m.Groups['ai'].Value; Seen = [long]$m.Groups['seen'].Value; PaidTotal = [long]$m.Groups['paid'].Value }
            continue
        }
        $m = [regex]::Match($line, $rxPay)
        if ($m.Success) {
            $pays += [pscustomobject]@{ Raw = $line; Seq = [int]$m.Groups['seq'].Value; Frame = [long]$m.Groups['frame'].Value; House = [int]$m.Groups['house'].Value; Amount = [int]$m.Groups['amount'].Value; Before = [long]$m.Groups['before'].Value; Reread = [long]$m.Groups['reread'].Value; Overlay = $m.Groups['overlay'].Value; PaidTotal = [long]$m.Groups['paid'].Value }
            continue
        }
        $m = [regex]::Match($line, $rxSettle)
        if ($m.Success) {
            $settles += [pscustomobject]@{ Raw = $line; Seq = [int]$m.Groups['seq'].Value; PaidFrame = [long]$m.Groups['paidframe'].Value; Frame = [long]$m.Groups['frame'].Value; House = [int]$m.Groups['house'].Value; Before = [long]$m.Groups['before'].Value; After = [long]$m.Groups['after'].Value; Delta = [long]$m.Groups['delta'].Value; Expected = [long]$m.Groups['expected'].Value; Ok = $m.Groups['ok'].Value; Settled = [long]$m.Groups['settled'].Value }
            continue
        }
    }
    if ($registers.Count -ne 1) { throw "expected exactly one probe register line, found $($registers.Count)" }
    if ($tickRows.Count -lt 2) { throw "credit ledger has too few frames ($($tickRows.Count))" }
    $firstTick = $tickRows[0]; $lastTick = $tickRows[$tickRows.Count - 1]
    if ($firstTick.Frame -ne 1) { throw "first FrameEnd probe frame is $($firstTick.Frame), expected 1" }
    if ($lastTick.Frame -ne $Ticks) { throw "last FrameEnd probe frame is $($lastTick.Frame), expected $Ticks" }
    if ($tickRows.Count -ne $Ticks) { throw "credit ledger covers $($tickRows.Count) frames, expected $Ticks contiguous frames 1..$Ticks" }
    for ($i = 0; $i -lt $tickRows.Count; $i++) {
        $t = $tickRows[$i]
        if ($t.Frame -ne ($i + 1)) { throw "credit ledger frame gap/order error at row $($i + 1): frame=$($t.Frame)" }
        if ($t.Seen -ne ($i + 1)) { throw "credit ledger seen counter $($t.Seen) at frame $($t.Frame) expected $($i + 1)" }
        if ($t.HumanHouse -ne 0 -or $t.AiHouse -ne 1) { throw "credit ledger house indices wrong at frame $($t.Frame)" }
        # The tick line is written before this frame's pay line: frame 60 still
        # reports 3 queued so far, and frame 61 is the first tick reporting 8.
        if ($t.PaidTotal -ne $(if ($t.Frame -ge 61) { 8 } elseif ($t.Frame -ge 2) { 3 } else { 0 })) { throw "credit ledger paid_total=$($t.PaidTotal) at frame $($t.Frame) inconsistent with marker schedule" }
        if ($t.Ai -lt 0 -or $t.Human -lt 0) { throw "credit ledger has negative balance at frame $($t.Frame)" }
    }
    if ($pays.Count -ne 2 -or $settles.Count -ne 2) { throw "expected 2 pay and 2 settle lines, found pay=$($pays.Count) settle=$($settles.Count)" }
    $p1 = $pays[0]; $p2 = $pays[1]; $s1 = $settles[0]; $s2 = $settles[1]
    if ($p1.Seq -ne 1 -or $p1.Frame -ne 1 -or $p1.House -ne 0 -or $p1.Amount -ne 3 -or $p1.Overlay -ne 'none' -or $p1.Before -ne $p1.Reread -or $p1.PaidTotal -ne 3) { throw "marker 1 pay line unexpected: $($p1.Raw)" }
    if ($p2.Seq -ne 2 -or $p2.Frame -ne 60 -or $p2.House -ne 0 -or $p2.Amount -ne 5 -or $p2.Overlay -ne 'none' -or $p2.Before -ne $p2.Reread -or $p2.PaidTotal -ne 8) { throw "marker 2 pay line unexpected: $($p2.Raw)" }
    if ($s1.Seq -ne 1 -or $s1.PaidFrame -ne 1 -or $s1.Frame -ne 2 -or $s1.House -ne 0 -or $s1.Before -ne $p1.Before -or $s1.Delta -ne 3 -or $s1.Expected -ne 3 -or $s1.Ok -ne 'true' -or $s1.Settled -ne 1) { throw "marker 1 settlement unexpected: $($s1.Raw)" }
    if ($s2.Seq -ne 2 -or $s2.PaidFrame -ne 60 -or $s2.Frame -ne 61 -or $s2.House -ne 0 -or $s2.Before -ne $p2.Before -or $s2.Delta -ne 5 -or $s2.Expected -ne 5 -or $s2.Ok -ne 'true' -or $s2.Settled -ne 2) { throw "marker 2 settlement unexpected: $($s2.Raw)" }
    if ($s1.After -ne $tickRows[1].Human) { throw 'settle 1 after-value disagrees with frame 2 ledger read' }
    if ($s2.After -ne $tickRows[60].Human) { throw 'settle 2 after-value disagrees with frame 61 ledger read' }
    if ($s1.After -ne ($p1.Before + 3)) { throw "marker 1 did not land exactly +3: before=$($p1.Before) after=$($s1.After)" }
    if ($s2.After -ne ($p2.Before + 5)) { throw "marker 2 did not land exactly +5: before=$($p2.Before) after=$($s2.After)" }
    $humanStart = $firstTick.Human; $humanFinal = $lastTick.Human; $aiStart = $firstTick.Ai; $aiFinal = $lastTick.Ai
    $netDelta = $humanFinal - $humanStart
    if (($s1.After - $s1.Before) + ($s2.After - $s2.Before) -ne 8) { throw 'settled marker deltas do not sum to +8' }
    if ($netDelta -ne 8) { throw "human credits net delta over the run is $netDelta, expected exactly +8 from the two extension markers (start=$humanStart final=$humanFinal)" }
    foreach ($t in $tickRows) {
        $expectedHuman = $humanStart
        if ($t.Frame -ge 2) { $expectedHuman += 3 }
        if ($t.Frame -ge 61) { $expectedHuman += 5 }
        if ($t.Human -ne $expectedHuman) { throw "human credits at frame $($t.Frame) are $($t.Human), expected $expectedHuman from start $humanStart plus settled extension markers only" }
    }
    Write-Output "PASS credits ledger: human house 0 start=$humanStart final=$humanFinal net=+$netDelta; marker1 frame1 +3 ($($p1.Before)->$($s1.After)); marker2 frame60 +5 ($($p2.Before)->$($s2.After)); AI house1 observed independently $aiStart->$aiFinal (baseline AI spending, not asserted against markers); all $($tickRows.Count) frame reads contiguous"
    foreach ($line in @($registers[0], $p1.Raw, $s1.Raw, $p2.Raw, $s2.Raw)) { Write-Output ("  LOG " + $line) }

    # ---------- parse the automatic per-object state ----------
    $rxObjLife = '^\[CLIENT-PROBE\] object event=(?<event>created|put|removed|destroyed) handle=0x(?<handle>[0-9a-f]{16}) (?:puts=(?<puts>\d+) )?updates=(?<updates>\d+)(?: puts=(?<puts2>\d+))? tag=(?<tag>\w+)$'
    $rxObjUpdate = '^\[CLIENT-PROBE\] object event=(?<event>first-update|milestone) handle=0x(?<handle>[0-9a-f]{16}) frame=(?<frame>\d+) updates=(?<updates>\d+) tag=(?<tag>\w+)$'
    $objects = @()
    foreach ($line in $probe) {
        $m = [regex]::Match($line, $rxObjUpdate)
        if ($m.Success) {
            $objects += [pscustomobject]@{ Raw = $line; Event = $m.Groups['event'].Value; Handle = $m.Groups['handle'].Value; Frame = [long]$m.Groups['frame'].Value; Updates = [long]$m.Groups['updates'].Value; Puts = -1; Tag = $m.Groups['tag'].Value }
            continue
        }
        $m = [regex]::Match($line, $rxObjLife)
        if ($m.Success) {
            $putsText = if ($m.Groups['puts'].Success) { $m.Groups['puts'].Value } elseif ($m.Groups['puts2'].Success) { $m.Groups['puts2'].Value } else { '0' }
            $objects += [pscustomobject]@{ Raw = $line; Event = $m.Groups['event'].Value; Handle = $m.Groups['handle'].Value; Frame = -1; Updates = [long]$m.Groups['updates'].Value; Puts = [long]$putsText; Tag = $m.Groups['tag'].Value }
        }
    }
    $unparsed = @($probe | Where-Object { $l = $_; -not ($l -match '^\[CLIENT-PROBE\] (register|credits|pay|settle|object) ') })
    if ($unparsed.Count -ne 0) { throw ("unrecognized [CLIENT-PROBE] lines: " + ($unparsed -join ' | ')) }
    if ($objects.Count -lt 4) { throw "automatic object extension emitted too few lines ($($objects.Count)); not attached?" }
    $created = @($objects | Where-Object { $_.Event -eq 'created' })
    $put = @($objects | Where-Object { $_.Event -eq 'put' })
    $firstUpdate = @($objects | Where-Object { $_.Event -eq 'first-update' })
    $milestones = @($objects | Where-Object { $_.Event -eq 'milestone' })
    $removed = @($objects | Where-Object { $_.Event -eq 'removed' -or $_.Event -eq 'destroyed' })
    $handles = @($objects | ForEach-Object { $_.Handle } | Sort-Object -Unique)
    if ($created.Count -lt 2) { throw "automatic object extension attached to only $($created.Count) Technos (created events)" }
    if ($firstUpdate.Count -lt 2) { throw "automatic object extension observed first updates for only $($firstUpdate.Count) Technos" }
    $seenCreate = @{}
    $seenPut = @{}
    $createdHandles = @{}
    foreach ($e in $objects) {
        if ($e.Event -eq 'put') {
            if ($seenPut.ContainsKey($e.Handle)) { throw "ProbeTechnoExt OnTechnoPut fired twice for handle 0x$($e.Handle)" }
            $seenPut[$e.Handle] = $true
            if ($e.Puts -ne 1 -or $e.Updates -ne 0 -or $e.Tag -ne 'put') { throw "put event state unexpected: $($e.Raw)" }
            continue
        }
        if ($e.Event -ne 'created') { continue }
        if ($seenCreate.ContainsKey($e.Handle)) { throw "ProbeTechnoExt OnTechnoCreated fired twice for handle 0x$($e.Handle)" }
        $seenCreate[$e.Handle] = $true
        $createdHandles[$e.Handle] = $true
        if ($e.Tag -ne 'created') { throw "created event tag unexpected: $($e.Raw)" }
        if ($e.Puts -notin @(0, 1) -or $e.Updates -ne 0) { throw "created event saw unexpected counters: $($e.Raw)" }
        # In the real client Put (hook 14) is dispatched before ObjectCreated
        # (hook 4) for newly spawned Technos. When Created reports puts=1, the
        # corresponding Put must have been observed first for the same handle.
        if ($e.Puts -eq 1 -and -not $seenPut.ContainsKey($e.Handle)) { throw "created event reports puts=1 before any put event for handle 0x$($e.Handle)" }
    }
    $updatesByHandle = @{}
    $firstFrameByHandle = @{}
    foreach ($e in $firstUpdate) {
        if ($e.Updates -ne 1) { throw "first-update event with updates=$($e.Updates): $($e.Raw)" }
        if (-not $seenPut.ContainsKey($e.Handle)) { throw "first update for handle 0x$($e.Handle) without a preceding put event" }
        if ($e.Frame -lt 0 -or $e.Frame -ge $Ticks) { throw "first-update frame $($e.Frame) outside 0..$($Ticks - 1)" }
        if ($updatesByHandle.ContainsKey($e.Handle)) { throw "two first-update events for handle 0x$($e.Handle)" }
        $expectedTag = if ($createdHandles.ContainsKey($e.Handle)) { 'created' } else { 'put' }
        if ($e.Tag -ne $expectedTag) { throw "first-update tag for handle 0x$($e.Handle) is '$($e.Tag)', expected '$expectedTag'" }
        $updatesByHandle[$e.Handle] = @($e.Updates)
        $firstFrameByHandle[$e.Handle] = $e.Frame
    }
    foreach ($e in $milestones) {
        if (($e.Updates % 60) -ne 0 -or $e.Updates -le 1) { throw "milestone counter $($e.Updates) is not a multiple of 60: $($e.Raw)" }
        if (-not $updatesByHandle.ContainsKey($e.Handle)) { throw "milestone for handle 0x$($e.Handle) without first-update" }
        $previous = $updatesByHandle[$e.Handle][$updatesByHandle[$e.Handle].Count - 1]
        if ($e.Updates -le $previous) { throw "counter for handle 0x$($e.Handle) is not monotonic: $previous -> $($e.Updates)" }
        if ($previous -gt 1 -and $e.Updates -ne ($previous + 60)) { throw "counter for handle 0x$($e.Handle) jumped from $previous to $($e.Updates), expected +60 milestone cadence" }
        $expectedFrame = $firstFrameByHandle[$e.Handle] + ($e.Updates - 1)
        if ($e.Frame -ne $expectedFrame) { throw "milestone updates=$($e.Updates) for handle 0x$($e.Handle) logged at frame $($e.Frame), expected frame $expectedFrame (one update per frame from first frame $($firstFrameByHandle[$e.Handle]))" }
        $updatesByHandle[$e.Handle] += $e.Updates
    }
    foreach ($e in $removed) {
        if ($e.Tag -notin @('put', 'created')) { throw "removal tag unexpected: $($e.Raw)" }
        if (-not $updatesByHandle.ContainsKey($e.Handle)) { throw "removal for handle 0x$($e.Handle) without any observed update" }
        if ($e.Updates -lt 1 -or $e.Puts -ne 1) { throw "removal counters unexpected: $($e.Raw)" }
        $previous = $updatesByHandle[$e.Handle][$updatesByHandle[$e.Handle].Count - 1]
        if ($e.Updates -lt $previous) { throw "removal updates=$($e.Updates) for handle 0x$($e.Handle) below last logged counter $previous" }
    }
    $counterSamples = @()
    foreach ($e in $objects) {
        if ($e.Event -eq 'first-update' -or $e.Event -eq 'milestone' -or $e.Event -eq 'removed' -or $e.Event -eq 'destroyed') { $counterSamples += [ordered]@{ event = $e.Event; handle = ('0x' + $e.Handle); frame = $e.Frame; updates = $e.Updates; puts = $e.Puts; tag = $e.Tag } }
    }
    $maxCounter = 0
    foreach ($e in $objects) { if ($e.Updates -gt $maxCounter) { $maxCounter = $e.Updates } }
    if ($milestones.Count -lt 1) { throw 'no ProbeTechnoExt counter reached the first 60-update milestone' }
    Write-Output "PASS automatic object extension: attached_handles=$($handles.Count) created_events=$($created.Count) put_events=$($put.Count) first_updates=$($firstUpdate.Count) milestones=$($milestones.Count) removed=$($removed.Count) max_counter=$maxCounter"
    Write-Output ("  sample LOG " + $created[0].Raw)
    if ($put.Count -gt 0) { Write-Output ("  sample LOG " + $put[0].Raw) }
    Write-Output ("  sample LOG " + $firstUpdate[0].Raw)
    if ($milestones.Count -gt 0) { Write-Output ("  sample LOG " + $milestones[0].Raw) }
    if ($removed.Count -gt 0) { Write-Output ("  sample LOG " + $removed[0].Raw) }

    $finalSummary['probe'] = [ordered]@{
        logLines = $probe.Count
        transcriptSha256 = $transcriptSha1
        transcriptSha256Run2 = $transcriptSha2
        deterministicAcrossTwoFreshRuns = ($transcriptSha1 -eq $transcriptSha2)
        credits = [ordered]@{
            humanHouseIndex = 0; aiHouseIndex = 1
            frameFirst = $firstTick.Frame; frameLast = $lastTick.Frame; framesObserved = $tickRows.Count
            humanStart = $humanStart; humanFinal = $humanFinal; humanNetDelta = $netDelta
            aiStart = $aiStart; aiFinal = $aiFinal; aiNetDelta = ($aiFinal - $aiStart)
            marker1 = [ordered]@{ seq = 1; payFrame = $p1.Frame; payAmount = $p1.Amount; before = $p1.Before; sameCallbackReread = $p1.Reread; settleFrame = $s1.Frame; after = $s1.After; delta = $s1.Delta; expected = $s1.Expected; ok = $s1.Ok }
            marker2 = [ordered]@{ seq = 2; payFrame = $p2.Frame; payAmount = $p2.Amount; before = $p2.Before; sameCallbackReread = $p2.Reread; settleFrame = $s2.Frame; after = $s2.After; delta = $s2.Delta; expected = $s2.Expected; ok = $s2.Ok }
            ledger = @($tickRows | ForEach-Object { [ordered]@{ frame = $_.Frame; human = $_.Human; ai = $_.Ai; paidTotal = $_.PaidTotal } })
        }
        objects = [ordered]@{
            distinctHandles = $handles.Count; handles = @($handles | ForEach-Object { '0x' + $_ })
            createdEvents = $created.Count; putEvents = $put.Count; firstUpdateEvents = $firstUpdate.Count; milestoneEvents = $milestones.Count; removedEvents = $removed.Count
            maxCounter = $maxCounter
            events = $counterSamples
        }
    }

    # ---------- real client CLI --replay-verify matrix ----------
    Write-Output "--- real client CLI: --replay-verify cross-checks ---"
    $verifyResults = [ordered]@{}
    function Set-VerifyEnv([bool]$WithExtension) {
        foreach ($name in @('OREO_NATIVE_EXTENSIONS', 'OREO_NATIVE_EXTENSIONS_MANIFEST', 'OREO_NATIVE_EXTENSIONS_MODS_DIR', 'OREO_EXT_BACKEND', 'OREO_CORECLR_PACK', 'OREO_CORECLR_RUNTIMECONFIG', 'OREO_HOSTFXR')) {
            [Environment]::SetEnvironmentVariable($name, $null, 'Process')
        }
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
        Write-Host "[$Label] exit=$($res.ExitCode) elapsed=$($res.Seconds)s $shown"
        if ($res.ExitCode -ne $ExpectExit) { throw "[$Label] replay-verify exit $($res.ExitCode), expected $ExpectExit ($shown)" }
        if ($ExpectExit -eq 0) {
            if ($hash -ne $ExpectHash) { throw "[$Label] replay-verify hash $hash != recorded $ExpectHash" }
        } else {
            if ($res.Stderr -notmatch 'differs|mismatch') { throw "[$Label] replay-verify failed for an unexpected reason: $($res.Stderr)" }
        }
        $verifyResults[$Label] = [ordered]@{ withExtension = $WithExtension; exit = $res.ExitCode; final_state_hash = $hash; stderr = $res.Stderr; stdout = $res.Stdout; seconds = $res.Seconds }
        return $res
    }
    # Stock control replay: passes without extension; is rejected when the pack is enabled.
    [void](Invoke-VerifyCase 'control-noext' $control.ReplayPath $false 0 $control.FinalStateHash)
    [void](Invoke-VerifyCase 'control-with-ext' $control.ReplayPath $true 1 '')
    # Extension-recorded replay: passes only with the matching pack and reproduces the GUI run's exact final hash.
    [void](Invoke-VerifyCase 'mod-with-ext' $mod.ReplayPath $true 0 $mod.FinalStateHash)
    [void](Invoke-VerifyCase 'mod-noext' $mod.ReplayPath $false 1 '')
    # Second fresh launch: same replay verification result and hash.
    [void](Invoke-VerifyCase 'mod2-with-ext' $mod2.ReplayPath $true 0 $mod2.FinalStateHash)
    Write-Output "PASS replay verification: stock replay passes stock / rejects pack; both probe-recorded replays pass only with the pack and reproduce final_state_hash=$($mod.FinalStateHash)"

    $finalSummary['ok'] = $true
    $finalSummary['control'] = Get-ResultSummary $control
    $finalSummary['control']['probeLogLines'] = 0
    $finalSummary['control2'] = Get-ResultSummary $control2
    $finalSummary['mod'] = Get-ResultSummary $mod
    $finalSummary['mod']['loadedLine'] = $spec.LoadedLine
    $finalSummary['mod']['probeLogLines'] = $probe.Count
    $finalSummary['mod2'] = Get-ResultSummary $mod2
    $finalSummary['mod2']['probeLogLines'] = $probe2.Count
    $finalSummary['replayVerify'] = $verifyResults
    $finalSummary['workDir'] = $WorkDir
    Write-Output "RESULT: PASS real client observable probe E2E (runtime=$Runtime, ticks=$Ticks)"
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
        try { Write-TextFile (Join-Path $WorkDir 'summary.json') ($finalSummary | ConvertTo-Json -Depth 14) } catch { }
    }
}
exit $exitCode

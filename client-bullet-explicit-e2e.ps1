#requires -Version 5.1
<#
Round 68 probe: real hidden/muted -SPAWN client on final exe F, authored clean
single-MTNK map, real per-window PostMessageW input through the existing
client-ui-os-input-helper.ps1 (no SendInput/global input/CUA).

Sequence after the match is on screen:
  mouse move to MTNK, left down/up (select), short wait,
  mouse move to stationary NAHAND, right down/up (attack order).
The cycle is repeated a few times on wall-clock timers. Every PostResult,
window/pump/focus/cursor sample, raw live log, gzip-rotated log aggregate,
replay and spawn_result stay under -WorkDir.
#>
param(
    [Parameter(Mandatory = $true)][string]$WorkDir,
    [Parameter(Mandatory = $true)][string]$Map,
    [string]$ExePath = 'I:\vera\Oreo\target\debug\vera20k.exe',
    [string]$PackPath = 'I:\vera\extensions\samples\Pack.ObjectExtAdvanced\bin\Release\net10.0\win-x64\publish\OreoPack.ObjectExtAdvanced.dll',
    [string]$Ra2Dir = 'I:\Oreo-CnCNet-V2-Fix2-Full-Win64\Oreo\Game\Data',
    [string]$HelperPath = 'I:\vera\client-ui-os-input-helper.ps1',
    [int]$Ticks = 600,
    [int]$TimeoutSeconds = 180,
    [int]$MtnkX = 820,
    [int]$MtnkY = 596,
    [int]$TargetX = 880,
    [int]$TargetY = 626,
    [string]$Targets = '',
    [int]$FirstDelayMs = 700,
    [int]$CycleSpacingMs = 1600,
    [int]$Cycles = 3,
    [switch]$AttackMove,
    [switch]$ForceFire,
    [switch]$NoPack,
    [switch]$NoCapture
)
$ErrorActionPreference = 'Stop'
$utf8 = New-Object System.Text.UTF8Encoding($false)
function Write-TextFile([string]$Path, [string]$Text) { [IO.File]::WriteAllText($Path, $Text, $utf8) }
function Read-SharedText([string]$Path) {
    if (-not (Test-Path -LiteralPath $Path)) { return '' }
    for ($attempt = 0; $attempt -lt 3; $attempt++) {
        try {
            $fs = [IO.File]::Open($Path, [IO.FileMode]::Open, [IO.FileAccess]::Read, ([IO.FileShare]::ReadWrite -bor [IO.FileShare]::Delete))
            try { $sr = New-Object System.IO.StreamReader($fs, [System.Text.Encoding]::UTF8, $true); try { return $sr.ReadToEnd() } finally { $sr.Dispose() } } finally { $fs.Dispose() }
        } catch { Start-Sleep -Milliseconds 20 }
    }
    return ''
}
function Read-GzipText([string]$Path) {
    Add-Type -AssemblyName System.IO.Compression -ErrorAction SilentlyContinue
    $fs = [IO.File]::OpenRead($Path)
    try { $gz = New-Object System.IO.Compression.GZipStream($fs, [System.IO.Compression.CompressionMode]::Decompress); try { $sr = New-Object System.IO.StreamReader($gz, [System.Text.Encoding]::UTF8, $true); try { return $sr.ReadToEnd() } finally { $sr.Dispose() } } finally { $gz.Dispose() } } finally { $fs.Dispose() }
}
function Aggregate-Log([string]$Dir) {
    $logDir = Join-Path $Dir 'logs'
    $live = Join-Path $logDir 'ra2.log'
    if (-not (Test-Path -LiteralPath $live)) { return $null }
    $rotated = @(Get-ChildItem -LiteralPath $logDir -Filter 'ra2-*.log.gz' -File -ErrorAction SilentlyContinue | Sort-Object Name)
    $parts = New-Object System.Collections.Generic.List[string]
    $info = @()
    foreach ($arch in $rotated) { $txt = Read-GzipText $arch.FullName; $parts.Add($txt); $info += [ordered]@{ name = $arch.Name; gzipBytes = $arch.Length; textChars = $txt.Length } }
    $parts.Add([IO.File]::ReadAllText($live))
    $all = $parts -join "`n"
    $aggPath = Join-Path $logDir 'ra2.aggregated.log'
    [IO.File]::WriteAllText($aggPath, $all, $utf8)
    return [pscustomobject]@{ Text = $all; AggregatedPath = $aggPath; Rotated = $info; LiveBytes = (Get-Item -LiteralPath $live).Length; Chars = $all.Length }
}

if (-not (Test-Path -LiteralPath $ExePath)) { throw "missing exe $ExePath" }
if (-not (Test-Path -LiteralPath $Map)) { throw "missing map $Map" }
if (-not (Test-Path -LiteralPath $PackPath)) { throw "missing pack $PackPath" }
if (-not (Test-Path -LiteralPath $HelperPath)) { throw "missing helper $HelperPath" }
if (-not (Test-Path -LiteralPath (Join-Path $Ra2Dir 'ra2md.mix'))) { throw "missing retail data at $Ra2Dir" }
$ExePath = (Resolve-Path -LiteralPath $ExePath).Path
$Map = (Resolve-Path -LiteralPath $Map).Path
$PackPath = (Resolve-Path -LiteralPath $PackPath).Path
if (-not [IO.Path]::IsPathRooted($WorkDir)) { $WorkDir = Join-Path (Get-Location).Path $WorkDir }
$WorkDir = [IO.Path]::GetFullPath($WorkDir)
if (Test-Path -LiteralPath $WorkDir) { Remove-Item -LiteralPath $WorkDir -Recurse -Force }
$runDir = Join-Path $WorkDir 'run'; $capDir = Join-Path $WorkDir 'capture'; $extDir = Join-Path $runDir 'Mods\ObjectExtAdvanced\extensions'
foreach ($d in @($WorkDir, $runDir, $capDir, $extDir)) { New-Item -ItemType Directory -Force -Path $d | Out-Null }

$exeInfo = Get-Item -LiteralPath $ExePath
$exeSha = (Get-FileHash -LiteralPath $ExePath -Algorithm SHA256).Hash.ToLowerInvariant()
$mapSha = (Get-FileHash -LiteralPath $Map -Algorithm SHA256).Hash.ToLowerInvariant()
$packSha = (Get-FileHash -LiteralPath $PackPath -Algorithm SHA256).Hash.ToLowerInvariant()
if (-not $NoPack) {
    Copy-Item -LiteralPath $PackPath -Destination (Join-Path $extDir 'OreoPack.ObjectExtAdvanced.dll') -Force
    $manifest = [ordered]@{
        schema = 1; id = 'com.example.oreo-samples.objectextadvanced'; name = 'Oreo real-client E2E ObjectExtAdvanced pack'; version = '0.1.0'; components = @()
        runtimes = @([ordered]@{ kind = 'nativeaot-pack'; path = 'OreoPack.ObjectExtAdvanced.dll'; components = @(); sha256 = $packSha }); trust = 'trusted'; permissions = @()
    }
    Write-TextFile (Join-Path $extDir 'manifest.json') ($manifest | ConvertTo-Json -Depth 8)
}
Write-TextFile (Join-Path $runDir 'config.toml') ("[paths]`r`nra2_dir = `"$($Ra2Dir.Replace('\', '\\'))`"`r`nsettings_dir = `".`"`r`n")
# Round 68: stock VERA default has [VERA] RightClickOrders=false (right-click
# unselects). Enable the documented option in this isolated work dir so the
# real right-button press is admitted as a context order (attack on a hostile).
Write-TextFile (Join-Path $runDir 'VERA.INI') "[Intro]`r`nPlay=no`r`n[VERA]`r`nRightClickOrders=yes`r`n"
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
Write-TextFile (Join-Path $runDir 'spawn.ini') $spawnIni
Copy-Item -LiteralPath $Map -Destination (Join-Path $runDir 'spawnmap.map') -Force

. $HelperPath
$envNames = @('VERA20K_SPAWN_HIDDEN_WINDOW', 'VERA20K_SPAWN_LEAVE_AT_FRAME', 'OREO_OBJEXT_ADV_TRACE', 'OREO_NATIVE_EXTENSIONS', 'OREO_NATIVE_EXTENSIONS_MANIFEST', 'OREO_NATIVE_EXTENSIONS_MODS_DIR', 'OREO_EXT_BACKEND', 'RUST_LOG', 'VERA20K_UI_CAPTURE_DIR', 'VERA20K_UI_CAPTURE_FRAMES')
$saved = @{}; foreach ($n in $envNames) { $saved[$n] = [Environment]::GetEnvironmentVariable($n, 'Process') }
$events = New-Object System.Collections.Generic.List[object]
function Add-Event([string]$Kind, $Data) { $script:events.Add([ordered]@{ t = (Get-Date).ToString('o'); kind = $Kind; data = $Data }) }
$targetPoints = @()
if ($Targets -ne '') { foreach ($tok in ($Targets -split ';')) { $xy = $tok.Trim() -split ','; if ($xy.Count -eq 2) { $targetPoints += ,@([int]$xy[0], [int]$xy[1]) } } } else { $targetPoints = @(,@($TargetX, $TargetY)) }
$sw = [Diagnostics.Stopwatch]::StartNew()
$result = [ordered]@{ started = (Get-Date).ToString('o'); workDir = $WorkDir; exePath = $ExePath; exeSha256 = $exeSha; exeBytes = $exeInfo.Length; exeMtime = $exeInfo.LastWriteTime.ToString('o'); packSha256 = $packSha; noPack = [bool]$NoPack; mapSha256 = $mapSha; ticks = $Ticks; mtnk = @($MtnkX, $MtnkY); target = @($TargetX, $TargetY); targets = $targetPoints; rightClickOrders = 'yes'; attackMove = [bool]$AttackMove; forceFire = [bool]$ForceFire; cycles = $Cycles; firstDelayMs = $FirstDelayMs; cycleSpacingMs = $CycleSpacingMs; events = $events }
$proc = $null; $exitCode = $null; $exited = $false; $logPath = Join-Path $runDir 'logs\ra2.log'
try {
    $env:VERA20K_SPAWN_HIDDEN_WINDOW = '1'
    $env:VERA20K_SPAWN_LEAVE_AT_FRAME = [string]$Ticks
    $env:OREO_OBJEXT_ADV_TRACE = '1'
    foreach ($n in @('OREO_NATIVE_EXTENSIONS', 'OREO_NATIVE_EXTENSIONS_MANIFEST', 'OREO_NATIVE_EXTENSIONS_MODS_DIR', 'OREO_EXT_BACKEND', 'RUST_LOG')) { [Environment]::SetEnvironmentVariable($n, $null, 'Process') }
    if (-not $NoCapture) { $env:VERA20K_UI_CAPTURE_DIR = $capDir; $env:VERA20K_UI_CAPTURE_FRAMES = '20,90,240' } else { [Environment]::SetEnvironmentVariable('VERA20K_UI_CAPTURE_DIR', $null, 'Process'); [Environment]::SetEnvironmentVariable('VERA20K_UI_CAPTURE_FRAMES', $null, 'Process') }
    $psi = New-Object System.Diagnostics.ProcessStartInfo
    $psi.FileName = $ExePath; $psi.Arguments = '-SPAWN -NOAUDIO'; $psi.WorkingDirectory = $runDir; $psi.UseShellExecute = $false; $psi.RedirectStandardOutput = $true; $psi.RedirectStandardError = $true
    $proc = [System.Diagnostics.Process]::Start($psi)
    $result.pid = $proc.Id
    Write-Host "[r68] launched pid=$($proc.Id) exe=$exeSha pack=$packSha map=$mapSha ticks=$Ticks"
    # Wait for the hidden client HWND and the on-screen marker.
    $matchAt = $null; $win = $null; $deadline = $sw.ElapsedMilliseconds + $TimeoutSeconds * 1000
    while ($sw.ElapsedMilliseconds -lt $deadline) {
        if ($null -eq $win) { try { $win = Find-VeraOsClientWindow -ProcessId $proc.Id } catch { $win = $null } }
        $live = Read-SharedText $logPath
        if ($null -eq $live) { $live = '' }
        if ($null -ne $matchAt -or $live.Contains('External launch: match on screen at frame 0')) { if ($null -eq $matchAt) { $matchAt = $sw.ElapsedMilliseconds } }
        $proc.Refresh()
        if ($proc.HasExited) { break }
        if ($null -ne $matchAt -and $null -ne $win) { break }
        Start-Sleep -Milliseconds 50
    }
    $result.window = $win; $result.matchOnScreenAfterMs = $matchAt
    Add-Event 'window' $win
    if ($null -eq $win) { throw 'client window was not discovered' }
    if ($null -eq $matchAt) { throw 'match on screen marker was not observed before timeout/exit' }
    $h = [long]$win.handleValue
    $result.pump = Test-VeraOsPumpResponsive -Handle $h -TimeoutMs 2000
    Add-Event 'pump' $result.pump
    $result.foregroundBefore = (Get-VeraOsPointerState).foregroundHandle
    $result.cursorBefore = Get-VeraOsPointerState
    $result.windowAtInput = Get-VeraOsWindowInfo -Handle $h
    Start-Sleep -Milliseconds $FirstDelayMs
    for ($cyc = 0; $cyc -lt $Cycles; $cyc++) {
        if ($proc.HasExited) { break }
        $tCycle = $sw.ElapsedMilliseconds
        Add-Event 'cycle' @{ index = $cyc; elapsedMs = $tCycle }
        # Select the human MTNK with real left press/release.
        $r = Send-VeraOsMouseMessage -Handle $h -Action Move -X $MtnkX -Y $MtnkY -Buttons None; Add-Event 'post' $r; Start-Sleep -Milliseconds 90
        $r = Send-VeraOsMouseMessage -Handle $h -Action LeftDown -X $MtnkX -Y $MtnkY -Buttons Left; Add-Event 'post' $r; Start-Sleep -Milliseconds 100
        $r = Send-VeraOsMouseMessage -Handle $h -Action LeftUp -X $MtnkX -Y $MtnkY -Buttons None; Add-Event 'post' $r; Start-Sleep -Milliseconds 350
        # Issue the attack order on the stationary NAHAND with real right press/release.
        # Several candidate pixels on the building may be tried while the tank stays selected;
        # the last admitted context order wins.
        foreach ($tp in $targetPoints) {
            $tx = [int]$tp[0]; $ty = [int]$tp[1]
            if ($ForceFire) {
                # Round 68 follow-up: Ctrl only = ForceFire. Over a ground cell the
                # context order path builds Command::ForceAttackCell (native Attack at cell).
                $r = Send-VeraOsKeyMessage -Handle $h -VirtualKey 0x11 -Action Down; Add-Event 'key' $r; Start-Sleep -Milliseconds 80
            } elseif ($AttackMove) {
                # Round 68: Ctrl+Shift = Attack Move (retail modifier map); real posted key downs.
                $r = Send-VeraOsKeyMessage -Handle $h -VirtualKey 0x11 -Action Down; Add-Event 'key' $r; Start-Sleep -Milliseconds 60
                $r = Send-VeraOsKeyMessage -Handle $h -VirtualKey 0x10 -Action Down; Add-Event 'key' $r; Start-Sleep -Milliseconds 80
            }
            $r = Send-VeraOsMouseMessage -Handle $h -Action Move -X $tx -Y $ty -Buttons None; Add-Event 'post' $r; Start-Sleep -Milliseconds 90
            $r = Send-VeraOsMouseMessage -Handle $h -Action RightDown -X $tx -Y $ty -Buttons Right; Add-Event 'post' $r; Start-Sleep -Milliseconds 100
            $r = Send-VeraOsMouseMessage -Handle $h -Action RightUp -X $tx -Y $ty -Buttons None; Add-Event 'post' $r; Start-Sleep -Milliseconds 220
            if ($AttackMove) {
                $r = Send-VeraOsKeyMessage -Handle $h -VirtualKey 0x10 -Action Up; Add-Event 'key' $r; Start-Sleep -Milliseconds 60
                $r = Send-VeraOsKeyMessage -Handle $h -VirtualKey 0x11 -Action Up; Add-Event 'key' $r; Start-Sleep -Milliseconds 80
            } elseif ($ForceFire) {
                $r = Send-VeraOsKeyMessage -Handle $h -VirtualKey 0x11 -Action Up; Add-Event 'key' $r; Start-Sleep -Milliseconds 80
            }
        }
        Start-Sleep -Milliseconds $CycleSpacingMs
    }
    $result.foregroundAfter = (Get-VeraOsPointerState).foregroundHandle
    $result.cursorAfter = Get-VeraOsPointerState
    $result.windowAfterInput = Get-VeraOsWindowInfo -Handle $h
    # Wait for clean self-exit.
    while ($sw.ElapsedMilliseconds -lt $deadline) { $proc.Refresh(); if ($proc.HasExited) { break }; Start-Sleep -Milliseconds 100 }
    $proc.Refresh(); $exited = $proc.HasExited
    $result.exited = $exited
    if ($exited) { $exitCode = $proc.ExitCode; $result.exitCode = $exitCode } else { try { Stop-Process -Id $proc.Id -Force -ErrorAction SilentlyContinue } catch { }; $result.timedOut = $true }
    $result.seconds = [Math]::Round($sw.Elapsed.TotalSeconds, 1)
} catch {
    $result.probeError = $_.Exception.Message; Add-Event 'error' $_.Exception.Message
    if ($null -ne $proc) { try { $proc.Refresh(); if (-not $proc.HasExited) { Stop-Process -Id $proc.Id -Force -ErrorAction SilentlyContinue } } catch { } }
} finally {
    foreach ($n in $envNames) { [Environment]::SetEnvironmentVariable($n, $saved[$n], 'Process') }
}
if ($null -ne $proc) {
    try { $stdout = $proc.StandardOutput.ReadToEnd(); $stderr = $proc.StandardError.ReadToEnd() } catch { $stdout = ''; $stderr = [string]$_ }
    Write-TextFile (Join-Path $WorkDir 'stdout.txt') $stdout; Write-TextFile (Join-Path $WorkDir 'stderr.txt') $stderr
    $result.stderr = $stderr
}
$agg = Aggregate-Log $runDir
if ($null -ne $agg) {
    $log = $agg.Text; $result.log = [ordered]@{ rotated = $agg.Rotated; aggregatedPath = $agg.AggregatedPath; chars = $agg.Chars }; $result.audioMarkers = @()
    foreach ($mk in @('AudioIndex: loaded', 'SFX output buffer:', 'Music track not found:')) { if ($log.Contains($mk)) { $result.audioMarkers += $mk } }
    $bul = @($log -split "`n" | Where-Object { $_ -match '\bBULLET (update|late|detonate|remove) handle=' })
    $result.bullets = [ordered]@{ total = $bul.Count; update = @($bul | Where-Object { $_ -match 'BULLET update handle=' }).Count; late = @($bul | Where-Object { $_ -match 'BULLET late handle=' }).Count; detonate = @($bul | Where-Object { $_ -match 'BULLET detonate handle=' }).Count; remove = @($bul | Where-Object { $_ -match 'BULLET remove handle=' }).Count }
    $result.bulletSamples = @($bul | Select-Object -First 6 | ForEach-Object { $_.Trim() })
    $result.commandLines = @($log -split "`n" | Where-Object { $_ -match 'Smart command:|Order mode armed|Build command queued|Ready building placement|selected|Selected|attack order|Attack order' } | Select-Object -First 20 | ForEach-Object { $_.Trim() })
    $result.loadedEvidence = @($log -split "`n" | Where-Object { $_ -match 'manifest sha256 verified|loaded oreo-pack|Parsed \d+ map entities|Spawned \d+ entities|Seeded \d+ session|GPU initialized|Entities ''|Abort Mission: the score|shut down cleanly' } | Select-Object -First 15 | ForEach-Object { $_.Trim() })
}
$resPath = Join-Path $runDir 'spawn_result.json'
if (Test-Path -LiteralPath $resPath) { $result.spawnResult = [IO.File]::ReadAllText($resPath) | ConvertFrom-Json }
$rep = Get-ChildItem -LiteralPath (Join-Path $runDir 'replays') -Filter 'replay_tick*.json' -ErrorAction SilentlyContinue | Sort-Object LastWriteTime -Descending | Select-Object -First 1
if ($null -ne $rep) {
    $raw = [IO.File]::ReadAllText($rep.FullName); $result.replay = [ordered]@{ name = $rep.Name; bytes = $rep.Length; sha256 = (Get-FileHash -LiteralPath $rep.FullName -Algorithm SHA256).Hash.ToLowerInvariant() }
    $m = [regex]::Match($raw, '"ending"\s*:\s*\{\s*"state_hash"\s*:\s*(\d+)'); if ($m.Success) { $result.finalStateHash = [string]$m.Groups[1].Value }
    $cmds = @(); $rj = $raw | ConvertFrom-Json
    foreach ($rt in @($rj.ticks)) { if ($rt.commands -and @($rt.commands).Count -gt 0) { foreach ($cmd in @($rt.commands)) { $cmds += [ordered]@{ tick = [int]$rt.tick; payload = ($cmd.payload | ConvertTo-Json -Depth 8 -Compress) } } } }
    $result.replayCommands = $cmds
}
$result.ok = ($exited -and $exitCode -eq 0 -and $result.audioMarkers.Count -eq 0)
$resultPath = Join-Path $WorkDir 'probe-result.json'
Write-TextFile $resultPath ($result | ConvertTo-Json -Depth 10)
Write-Host ("[r68] pid={0} exited={1} exit={2} seconds={3} audioMarkers={4} bullets={5} replayCommands={6}" -f $result.pid, $exited, $exitCode, $result.seconds, $result.audioMarkers.Count, ($result.bullets.total), @($result.replayCommands).Count)
if ($result.Contains('bullets')) { Write-Host ("[r68] bullets update={0} late={1} detonate={2} remove={3}" -f $result.bullets.update, $result.bullets.late, $result.bullets.detonate, $result.bullets.remove) }
Write-Host "[r68] result=$resultPath"
if ($result.probeError) { Write-Host "[r68] probeError=$($result.probeError)" }

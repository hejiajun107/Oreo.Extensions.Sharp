param(
    [string]$RetailDir = 'I:\Oreo-CnCNet-V2-Fix2-Full-Win64\Oreo\Game\Data',
    [string]$Map = '2peaks.map',
    [uint32]$Seed = 0x5EED0001,
    [int]$Ticks = 1500,
    [int]$NaturalTicks = 8000,
    [int]$Opponents = 3,
    [string]$NativePack = '',
    [string]$CoreClrManifest = '',
    [switch]$IncludeNatural,
    [switch]$Build
)

# Round 57: real-retail SuperWeapon `Scripts=` auto-host E2E.
#
# Uses vera20k-core's ext-e2e harness on real Full-Win64 retail MIX data
# (rulesmd.ini / artmd.ini / 2peaks.map). The generated overlays are test-only
# complete rulesmd.ini copies with:
#   - `Scripts=Alpha,Beta` appended to all 12 real [SuperWeaponTypes] sections;
#   - optionally RechargeTime=0.1 / IsPowered=false on those real SW types;
#   - optionally a real SuperWeapon grant added to a real building type
#     (construction yard) so a stock computer house has a charged, fireable
#     real superweapon without waiting for an AI to build a silo / lab first.
# artmd.ini is copied unchanged. The overlay never edits the retail archives.
# Every launch is the real engine HouseClass::Fire_SW -> SuperClass::Launch
# path: hook 13 fires, Round47's auto-host attaches Alpha/Beta, OnAttach pays
# +1/+2 to the Player house (real 1C AddMoney), and the pack OEX1 state trailer
# grows beyond the header-only 197 bytes.
#
# Default run (bounded, ~4x1500-tick scenarios; 25 real launches total):
#   retail control, unmodified -> no launch (Player delta 0, state 197B)
#   scripts-only overlay control -> no launch (Player delta 0, state 197B)
#   conyard NukeSpecial overlay, NativeAOT + CoreCLR -> 25 real AI launches
#     total across Computer1 12 / Computer3 12 / Computer2 1 (not 3 or per-AI 25)
#   conyard SpyPlaneSpecial overlay, NativeAOT + CoreCLR -> 25 real AI launches
#     total with the same 12/12/1 house distribution
# -IncludeNatural is opt-in and adds the unmodified-grant path at 8000 ticks
# where Computer1 naturally builds/fires SpyPlaneSpecial (28 launches at the
# default 8000 ticks); it is not part of the default 4-scenario run.
# Console log from the recorded Round 57 run: artifacts/round57-real-sw-e2e.log.

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
if ($NativePack -eq '') { $NativePack = Join-Path $root 'extensions\samples\Pack.Round47\bin\Release\net10.0\win-x64\publish\OreoPack.Round47.dll' }
if ($CoreClrManifest -eq '') { $CoreClrManifest = Join-Path $root 'extensions\samples\manifest.coreclr.round47.json' }
$exe = Join-Path $root 'Oreo\target\debug\ext-e2e.exe'
$outDir = Join-Path $root 'artifacts\real-sw-r57'
$logDir = Join-Path $outDir 'logs'
$modRoot = Join-Path $outDir 'mods'
New-Item -ItemType Directory -Force -Path $logDir, $modRoot | Out-Null

if (-not (Test-Path -LiteralPath $RetailDir)) { throw "missing retail Data directory: $RetailDir" }
foreach ($required in @($NativePack, $CoreClrManifest)) {
    if (-not (Test-Path -LiteralPath $required)) { throw "missing extension artifact: $required (run build-and-test.ps1 first)" }
}

if ($Build -or -not (Test-Path -LiteralPath $exe)) {
    Write-Host '=== building ext-e2e (vera20k-core headless harness) ==='
    Push-Location (Join-Path $root 'Oreo')
    try {
        cargo build -p vera20k-core --bin ext-e2e --offline
        if ($LASTEXITCODE -ne 0) { throw 'cargo build -p vera20k-core --bin ext-e2e failed' }
    } finally { Pop-Location }
}
if (-not (Test-Path -LiteralPath $exe)) { throw "ext-e2e binary missing: $exe" }

function Invoke-ExtE2e([string]$Name, [string]$ExtensionEnv, [string]$ExtensionPath, [string[]]$ExtraArgs = @()) {
    $keys = @('OREO_NATIVE_EXTENSIONS', 'OREO_NATIVE_EXTENSIONS_MANIFEST')
    $previous = @{}
    foreach ($key in $keys) { $previous[$key] = [Environment]::GetEnvironmentVariable($key, 'Process') }
    try {
        foreach ($key in $keys) { [Environment]::SetEnvironmentVariable($key, $null, 'Process') }
        if ($ExtensionEnv -ne '') { [Environment]::SetEnvironmentVariable($ExtensionEnv, $ExtensionPath, 'Process') }
        $lines = & $exe --ra2-dir $RetailDir --map $Map --seed $Seed --ticks $Ticks --opponents $Opponents @ExtraArgs 2>&1 | ForEach-Object { "$_" }
        $code = $LASTEXITCODE
        $logPath = Join-Path $logDir "$Name.json"
        $lines | Set-Content -LiteralPath $logPath -Encoding UTF8
        if ($code -ne 0) { $lines | Out-Host; throw "ext-e2e $Name failed with exit $code" }
        $jsonLine = $lines | Where-Object { $_ -match '^\{"tool":"ext-e2e"' } | Select-Object -Last 1
        if (-not $jsonLine) { $lines | Out-Host; throw "ext-e2e $Name emitted no JSON result" }
        $result = $jsonLine | ConvertFrom-Json
        if ($null -eq $result.PSObject.Properties['sw_probe'] -or $null -eq $result.PSObject.Properties['supers_end']) {
            throw "ext-e2e binary predates Round57 diagnostics (rebuild with -Build): $exe"
        }
        return $result
    } finally {
        foreach ($key in $keys) { [Environment]::SetEnvironmentVariable($key, $previous[$key], 'Process') }
    }
}

function Get-LaunchCount($result) {
    if ($null -eq $result.sw_probe -or $null -eq $result.sw_probe.launches) { return 0 }
    return @($result.sw_probe.launches).Count
}

function Assert-SameBackend($native, $coreclr, [string]$label) {
    if ($native.final_hash -ne $coreclr.final_hash) { throw "$label NativeAOT/CoreCLR final_hash differ: $($native.final_hash) vs $($coreclr.final_hash)" }
    if ($native.ext_state_len -ne $coreclr.ext_state_len -or $native.ext_state_fnv -ne $coreclr.ext_state_fnv) { throw "$label NativeAOT/CoreCLR extension state differ: $($native.ext_state_len)/$($native.ext_state_fnv) vs $($coreclr.ext_state_len)/$($coreclr.ext_state_fnv)" }
    foreach ($name in $native.house_credit_deltas.PSObject.Properties.Name) {
        if ([int64]$native.house_credit_deltas.$name -ne [int64]$coreclr.house_credit_deltas.$name) {
            throw "$label NativeAOT/CoreCLR credit delta differ for ${name}: $($native.house_credit_deltas.$name) vs $($coreclr.house_credit_deltas.$name)"
        }
    }
    if ((Get-LaunchCount $native) -ne (Get-LaunchCount $coreclr)) { throw "$label NativeAOT/CoreCLR SuperWeaponLaunched event counts differ: $(Get-LaunchCount $native) vs $(Get-LaunchCount $coreclr)" }
}

# ---- fresh retail rules/art extraction and test-only overlay generation ----
$extractDir = Join-Path $modRoot '_retail-extracted'
if (Test-Path -LiteralPath $extractDir) { Remove-Item -LiteralPath $extractDir -Recurse -Force }
New-Item -ItemType Directory -Force -Path $extractDir | Out-Null
$extractOut = & $exe --ra2-dir $RetailDir --extract-inis $extractDir 2>&1 | ForEach-Object { "$_" }
if ($LASTEXITCODE -ne 0) { $extractOut | Out-Host; throw 'ext-e2e --extract-inis failed' }
$extractOut | Set-Content -LiteralPath (Join-Path $logDir 'extract-inis.txt') -Encoding UTF8
$retailRulesPath = Join-Path $extractDir 'rulesmd.ini'
$retailArtPath = Join-Path $extractDir 'artmd.ini'
foreach ($f in @($retailRulesPath, $retailArtPath)) { if (-not (Test-Path -LiteralPath $f)) { throw "extraction missing $f" } }
$retailRules = Get-Content -LiteralPath $retailRulesPath
$swTypes = @(
    'NukeSpecial', 'IronCurtainSpecial', 'LightningStormSpecial', 'ChronoSphereSpecial',
    'ChronoWarpSpecial', 'ParaDropSpecial', 'AmericanParaDropSpecial', 'PsychicDominatorSpecial',
    'SpyPlaneSpecial', 'GeneticConverterSpecial', 'ForceShieldSpecial', 'PsychicRevealSpecial'
)

function New-SwOverlay([string]$Name, [bool]$FastSw, [hashtable]$ExtraSections = @{}) {
    $dir = Join-Path $modRoot $Name
    if (Test-Path -LiteralPath $dir) { Remove-Item -LiteralPath $dir -Recurse -Force }
    New-Item -ItemType Directory -Force -Path $dir | Out-Null
    Copy-Item -LiteralPath $retailArtPath -Destination (Join-Path $dir 'artmd.ini')
    $out = New-Object System.Collections.Generic.List[string]
    $section = ''
    $patched = 0
    $addedScripts = $false
    $fastPowered = 0
    $fastRecharge = 0
    $addedSections = New-Object System.Collections.Generic.HashSet[string]
    foreach ($line in $retailRules) {
        if ($line -match '^\s*\[([^\]]+)\]\s*(?:;.*)?$') {
            $section = $Matches[1].Trim()
            $out.Add($line)
            if ($swTypes -contains $section) {
                $out.Add('Scripts=Alpha,Beta')
                $patched += 1
            }
            if ($ExtraSections.ContainsKey($section) -and $addedSections.Add($section)) {
                foreach ($extra in @($ExtraSections[$section])) { $out.Add($extra) }
            }
            continue
        }
        if ($FastSw -and ($swTypes -contains $section)) {
            if ($line -match '^\s*IsPowered\s*=') { $out.Add('IsPowered=false'); $fastPowered += 1; continue }
            if ($line -match '^\s*RechargeTime\s*=') { $out.Add('RechargeTime=0.1'); $fastRecharge += 1; continue }
        }
        $out.Add($line)
    }
    if ($patched -ne 12) { throw "${Name}: expected 12 real [SuperWeaponTypes] sections, patched $patched" }
    if ($FastSw -and ($fastPowered -ne 12 -or $fastRecharge -ne 12)) { throw "${Name}: expected 12 IsPowered and 12 RechargeTime replacements, got $fastPowered/$fastRecharge" }
    foreach ($key in $ExtraSections.Keys) { if (-not $addedSections.Contains($key)) { throw "${Name}: addition section [$key] not found" } }
    [System.IO.File]::WriteAllLines((Join-Path $dir 'rulesmd.ini'), $out, [System.Text.UTF8Encoding]::new($false))
    return $dir
}

$scriptsOnly = New-SwOverlay 'mod-sw-scripts-only' $false
$fastAll = New-SwOverlay 'mod-sw-fast-all' $true
$conyardNuke = New-SwOverlay 'mod-sw-conyard-nuke' $true @{
    GACNST = @('SuperWeapon=NukeSpecial')
    NACNST = @('SuperWeapon=NukeSpecial')
    YACNST = @('SuperWeapon=NukeSpecial')
}
$conyardSpy = New-SwOverlay 'mod-sw-conyard-spyplane' $true @{
    GACNST = @('SuperWeapon=SpyPlaneSpecial')
    NACNST = @('SuperWeapon=SpyPlaneSpecial')
    YACNST = @('SuperWeapon=SpyPlaneSpecial')
}
Write-Host "=== real-retail SuperWeapon E2E: map=$Map seed=$Seed ticks=$Ticks opponents=$Opponents ==="

# 1. Unmodified retail control: no overlay, no extension-script effects.
$baseline = Invoke-ExtE2e 'retail-control' 'OREO_NATIVE_EXTENSIONS' $NativePack
if ([int64]$baseline.house_credit_deltas.Player -ne 0) { throw "retail control moved Player credits: $($baseline.house_credit_deltas.Player)" }
if ([int]$baseline.ext_state_len -ne 197 -or $baseline.ext_state_fnv -ne '88bad5e5f81bada5') { throw "retail control state is not header-only 197B: $($baseline.ext_state_len)/$($baseline.ext_state_fnv)" }
if ((Get-LaunchCount $baseline) -ne 0) { throw "retail control unexpectedly launched a SuperWeapon: $(Get-LaunchCount $baseline)" }

# 2. Scripts-only overlay control: real retail data + all 12 SW Scripts= lines,
#    but no charge/field/grant changes. Must not launch or move Player credits.
$scriptControl = Invoke-ExtE2e 'scripts-only-control' 'OREO_NATIVE_EXTENSIONS' $NativePack @('--mod-dir', $scriptsOnly)
if ([int64]$scriptControl.house_credit_deltas.Player -ne 0) { throw "scripts-only control moved Player credits: $($scriptControl.house_credit_deltas.Player)" }
if ([int]$scriptControl.ext_state_len -ne 197 -or $scriptControl.ext_state_fnv -ne '88bad5e5f81bada5') { throw "scripts-only control state is not header-only 197B: $($scriptControl.ext_state_len)/$($scriptControl.ext_state_fnv)" }
if ((Get-LaunchCount $scriptControl) -ne 0) { throw "scripts-only control unexpectedly launched a SuperWeapon: $(Get-LaunchCount $scriptControl)" }

# 3. Driven real-data scenario A: real construction yards grant the existing
#    real NukeSpecial with a 0.1-minute charge; the stock AI fires it via
#    HouseClass::AI_TryFireSW -> Fire_SW -> SuperClass::Launch.
$nukeArgs = @('--mod-dir', $conyardNuke)
$nukeNative = Invoke-ExtE2e 'conyard-nuke-native' 'OREO_NATIVE_EXTENSIONS' $NativePack $nukeArgs
$nukeCoreclr = Invoke-ExtE2e 'conyard-nuke-coreclr' 'OREO_NATIVE_EXTENSIONS_MANIFEST' $CoreClrManifest $nukeArgs
Assert-SameBackend $nukeNative $nukeCoreclr 'conyard-nuke'
if ((Get-LaunchCount $nukeNative) -lt 1) { throw 'conyard-nuke did not raise any SuperWeaponLaunched event' }
if ([int]$nukeNative.ext_state_len -le 197) { throw "conyard-nuke auto-host trailer stayed header-only: $($nukeNative.ext_state_len)B" }
$nukeLaunches = @($nukeNative.sw_probe.launches)
$nukeTypes = @($nukeLaunches | ForEach-Object { $_.type } | Sort-Object -Unique)
if ($nukeTypes -notcontains 'NukeSpecial') { throw "conyard-nuke launches did not include NukeSpecial: $($nukeTypes -join ',')" }
if ($Ticks -eq 1500 -and $Opponents -eq 3 -and $Seed -eq 0x5EED0001) {
    if ((Get-LaunchCount $nukeNative) -ne 25) { throw "conyard-nuke default-case observed launches=$((Get-LaunchCount $nukeNative)), expected 25" }
    if ([int64]$nukeNative.house_credit_deltas.Player -ne 9) { throw "conyard-nuke default-case Player delta=$($nukeNative.house_credit_deltas.Player), expected 9 (3 launches x Alpha/Beta OnAttach)" }
    if ([int]$nukeNative.ext_state_len -ne 326 -or $nukeNative.final_hash -ne '021c2777784d408a') { throw "conyard-nuke unexpected state at defaults: len=$($nukeNative.ext_state_len) hash=$($nukeNative.final_hash)" }
}

# 4. Driven real-data scenario B: a second real superweapon type and route
#    (SpyPlaneSpecial: GroundRallyPoint arm, SpyPlane launch spawning real
#    aircraft). Confirms the result is not specific to one SW type/arm.
$spyArgs = @('--mod-dir', $conyardSpy)
$spyNative = Invoke-ExtE2e 'conyard-spyplane-native' 'OREO_NATIVE_EXTENSIONS' $NativePack $spyArgs
$spyCoreclr = Invoke-ExtE2e 'conyard-spyplane-coreclr' 'OREO_NATIVE_EXTENSIONS_MANIFEST' $CoreClrManifest $spyArgs
Assert-SameBackend $spyNative $spyCoreclr 'conyard-spyplane'
if ((Get-LaunchCount $spyNative) -lt 1) { throw 'conyard-spyplane did not raise any SuperWeaponLaunched event' }
if ([int]$spyNative.ext_state_len -le 197) { throw "conyard-spyplane auto-host trailer stayed header-only: $($spyNative.ext_state_len)B" }
$spyTypes = @(@($spyNative.sw_probe.launches) | ForEach-Object { $_.type } | Sort-Object -Unique)
if ($spyTypes -notcontains 'SpyPlaneSpecial') { throw "conyard-spyplane launches did not include SpyPlaneSpecial: $($spyTypes -join ',')" }
if ($Ticks -eq 1500 -and $Opponents -eq 3 -and $Seed -eq 0x5EED0001) {
    if ((Get-LaunchCount $spyNative) -ne 25) { throw "conyard-spyplane default-case observed launches=$((Get-LaunchCount $spyNative)), expected 25" }
    if ([int64]$spyNative.house_credit_deltas.Player -ne 9) { throw "conyard-spyplane default-case Player delta=$($spyNative.house_credit_deltas.Player), expected 9" }
    if ([int]$spyNative.ext_state_len -ne 326 -or $spyNative.final_hash -ne '89697190b6df75c5') { throw "conyard-spyplane unexpected state at defaults: len=$($spyNative.ext_state_len) hash=$($spyNative.final_hash)" }
}

Write-Host ("real-sw-e2e: CONTROL PASS retail_state={0}B/{1} scripts_state={2}B/{3} launches={4}" -f $baseline.ext_state_len, $baseline.ext_state_fnv, $scriptControl.ext_state_len, $scriptControl.ext_state_fnv, (Get-LaunchCount $scriptControl))
Write-Host ("real-sw-e2e: NUKE AUTO-HOST PASS launches={0} types={1} player_delta={2} hash={3} ext_state_len={4} ext_state_fnv={5} native_equals_coreclr=true" -f (Get-LaunchCount $nukeNative), ($nukeTypes -join ','), $nukeNative.house_credit_deltas.Player, $nukeNative.final_hash, $nukeNative.ext_state_len, $nukeNative.ext_state_fnv)
Write-Host ("real-sw-e2e: SPYPLANE AUTO-HOST PASS launches={0} types={1} player_delta={2} hash={3} ext_state_len={4} ext_state_fnv={5} native_equals_coreclr=true entities={6}" -f (Get-LaunchCount $spyNative), ($spyTypes -join ','), $spyNative.house_credit_deltas.Player, $spyNative.final_hash, $spyNative.ext_state_len, $spyNative.ext_state_fnv, $spyNative.entities)

# 5. Optional natural-grant path: only recharge/IsPowered fields change; no
#    building is given a superweapon. An AI house must build a real SW
#    building and fire it through AI_TryFireSW within NaturalTicks.
if ($IncludeNatural) {
    $natArgs = @('--mod-dir', $fastAll)
    $prevTicks = $Ticks
    $Ticks = $NaturalTicks
    try {
        $natNative = Invoke-ExtE2e 'natural-fast-all-native' 'OREO_NATIVE_EXTENSIONS' $NativePack $natArgs
        $natCoreclr = Invoke-ExtE2e 'natural-fast-all-coreclr' 'OREO_NATIVE_EXTENSIONS_MANIFEST' $CoreClrManifest $natArgs
    } finally { $Ticks = $prevTicks }
    Assert-SameBackend $natNative $natCoreclr 'natural-fast-all'
    if ((Get-LaunchCount $natNative) -lt 1) { throw "natural-fast-all did not launch a SuperWeapon within $NaturalTicks ticks" }
    if ([int]$natNative.ext_state_len -le 197) { throw "natural-fast-all auto-host trailer stayed header-only: $($natNative.ext_state_len)B" }
    $natTypes = @(@($natNative.sw_probe.launches) | ForEach-Object { $_.type } | Sort-Object -Unique)
    if ($NaturalTicks -eq 8000 -and $Opponents -eq 3 -and $Seed -eq 0x5EED0001) {
        if ((Get-LaunchCount $natNative) -ne 28) { throw "natural-fast-all default-case observed launches=$((Get-LaunchCount $natNative)), expected 28" }
        if ([int64]$natNative.house_credit_deltas.Player -ne 3) { throw "natural-fast-all default-case Player delta=$($natNative.house_credit_deltas.Player), expected 3 (one AutoHost handle first attach)" }
        if ([int]$natNative.ext_state_len -ne 240 -or $natNative.final_hash -ne '4ced94675a47a516') { throw "natural-fast-all unexpected state at defaults: len=$($natNative.ext_state_len) hash=$($natNative.final_hash)" }
    }
    Write-Host ("real-sw-e2e: NATURAL AUTO-HOST PASS ticks={0} launches={1} types={2} houses={3} player_delta={4} hash={5} ext_state_len={6} ext_state_fnv={7} native_equals_coreclr=true" -f $NaturalTicks, (Get-LaunchCount $natNative), ($natTypes -join ','), ((@($natNative.sw_probe.launches) | ForEach-Object { $_.house } | Sort-Object -Unique) -join ','), $natNative.house_credit_deltas.Player, $natNative.final_hash, $natNative.ext_state_len, $natNative.ext_state_fnv)
    Write-Host ("real-sw-e2e: NATURAL LAUNCHES {0}" -f (($natNative.sw_probe.launches | ConvertTo-Json -Compress)))
    Write-Host ("real-sw-e2e: NATURAL STRUCTURES {0}" -f (($natNative.structures_end.PSObject.Properties | ForEach-Object { "$($_.Name)=$($_.Value)" }) -join ' '))
    Write-Host ("real-sw-e2e: NATURAL SUPERS {0}" -f (($natNative.supers_end | ConvertTo-Json -Compress)))
    # Same 8000 ticks with stock RechargeTime (scripts-only overlay, no fast
    # fields, no grants): the same real radar gains SpyPlaneSpecial but it is
    # still charging, so no launch/host attach happens. This is the precise
    # reason Round54's stock-recharge SuperWeapon overlay saw Player delta 0.
    $prevTicks = $Ticks
    $Ticks = $NaturalTicks
    try {
        $stock8000 = Invoke-ExtE2e 'scripts-only-control-8000' 'OREO_NATIVE_EXTENSIONS' $NativePack @('--mod-dir', $scriptsOnly)
    } finally { $Ticks = $prevTicks }
    if ((Get-LaunchCount $stock8000) -ne 0 -or [int64]$stock8000.house_credit_deltas.Player -ne 0 -or [int]$stock8000.ext_state_len -ne 197) { throw "stock-recharge 8000-tick control launched or moved state unexpectedly: launches=$((Get-LaunchCount $stock8000)) player=$($stock8000.house_credit_deltas.Player) state=$($stock8000.ext_state_len)" }
    if ($NaturalTicks -eq 8000 -and $Opponents -eq 3 -and $Seed -eq 0x5EED0001 -and $stock8000.final_hash -ne '3b46c331bca6af1f') { throw "stock-recharge 8000-tick control hash changed: $($stock8000.final_hash)" }
    Write-Host ("real-sw-e2e: NATURAL STOCK CONTROL PASS ticks={0} launches=0 player_delta=0 hash={1} ext_state_len={2}" -f $NaturalTicks, $stock8000.final_hash, $stock8000.ext_state_len)
}
Write-Host '=== REAL-DATA SUPERWEAPON E2E PASSED ==='

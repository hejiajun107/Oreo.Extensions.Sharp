param(
    [string]$RetailDir = 'I:\Oreo-CnCNet-V2-Fix2-Full-Win64\Oreo\Game\Data',
    [string]$Map = '2peaks.map',
    [int]$Ticks = 20,
    [string]$NativePack = '',
    [string]$CoreClrManifest = '',
    [switch]$Build
)

# Round 50: real-retail headless E2E for the Oreo C# extension layer.
# Runs vera20k-core's ext-e2e harness against real Full-Win64 Game\Data MIX
# archives / real map / real logic frames in three configurations:
#   baseline (no extension), NativeAOT Pack.E2EProbe, CoreCLR Pack.E2EProbe.
# Asserts the extension loads and executes on real-data frames (state hash
# changes, ext state is populated, 1C credits move), and that NativeAOT and
# CoreCLR produce identical final hash / extension state / credits.
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
if ($NativePack -eq '') { $NativePack = Join-Path $root 'extensions\samples\Pack.E2EProbe\bin\Release\net10.0\win-x64\publish\OreoPack.E2EProbe.dll' }
if ($CoreClrManifest -eq '') { $CoreClrManifest = Join-Path $root 'extensions\samples\manifest.coreclr.e2eprobe.json' }
$exe = Join-Path $root 'Oreo\target\debug\ext-e2e.exe'
$outDir = Join-Path $root 'artifacts\e2e-headless'
New-Item -ItemType Directory -Force -Path $outDir | Out-Null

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

function Invoke-ExtE2e([string]$Name, [string]$ExtensionEnv, [string]$ExtensionPath, [string]$LogName, [string[]]$ExtraArgs = @()) {
    $keys = @('OREO_NATIVE_EXTENSIONS', 'OREO_NATIVE_EXTENSIONS_MANIFEST')
    $previous = @{}
    foreach ($key in $keys) { $previous[$key] = [Environment]::GetEnvironmentVariable($key, 'Process') }
    try {
        foreach ($key in $keys) { [Environment]::SetEnvironmentVariable($key, $null, 'Process') }
        if ($ExtensionEnv -ne '') { [Environment]::SetEnvironmentVariable($ExtensionEnv, $ExtensionPath, 'Process') }
        $lines = & $exe --ra2-dir $RetailDir --map $Map --ticks $Ticks @ExtraArgs 2>&1 | ForEach-Object { "$_" }
        $code = $LASTEXITCODE
        $lines | Set-Content -Path (Join-Path $outDir $LogName) -Encoding UTF8
        if ($code -ne 0) { $lines | Out-Host; throw "ext-e2e $Name failed with exit $code" }
        $jsonLine = $lines | Where-Object { $_ -match '^\{"tool":"ext-e2e"' } | Select-Object -Last 1
        if (-not $jsonLine) { $lines | Out-Host; throw "ext-e2e $Name emitted no JSON result" }
        return ($jsonLine | ConvertFrom-Json)
    } finally {
        foreach ($key in $keys) { [Environment]::SetEnvironmentVariable($key, $previous[$key], 'Process') }
    }
}

Write-Host "=== real-retail headless E2E: map=$Map ticks=$Ticks ==="
$baseline = Invoke-ExtE2e 'baseline' '' '' 'baseline.txt'
$native = Invoke-ExtE2e 'native' 'OREO_NATIVE_EXTENSIONS' $NativePack 'nativeaot-e2eprobe.txt'
$coreclr = Invoke-ExtE2e 'coreclr' 'OREO_NATIVE_EXTENSIONS_MANIFEST' $CoreClrManifest 'coreclr-e2eprobe.txt'

if ($baseline.loaded_runtime) { throw 'baseline unexpectedly loaded an extension runtime' }
if ($baseline.ext_state_len -ne 0) { throw 'baseline unexpectedly has extension state' }
if (-not $native.loaded_runtime) { throw 'NativeAOT pack did not load on real retail data' }
if (-not $coreclr.loaded_runtime) { throw 'CoreCLR pack did not load on real retail data' }
if (-not $native.binds_frame_end -or -not $native.binds_techno_update) { throw 'NativeAOT E2E probe pack did not declare FrameEnd/TechnoUpdate hooks' }
if ($native.final_hash -eq $baseline.final_hash) { throw 'NativeAOT extension did not affect the real-data state hash' }
if ($native.ext_state_len -le 0) { throw 'NativeAOT extension state is empty' }
if ($native.final_hash -ne $coreclr.final_hash) { throw "NativeAOT/CoreCLR final_hash differ: $($native.final_hash) vs $($coreclr.final_hash)" }
if ($native.ext_state_len -ne $coreclr.ext_state_len -or $native.ext_state_fnv -ne $coreclr.ext_state_fnv) { throw 'NativeAOT/CoreCLR extension state bytes differ' }
foreach ($name in $baseline.house_credit_deltas.PSObject.Properties.Name) {
    $b = $baseline.house_credit_deltas.$name
    $n = $native.house_credit_deltas.$name
    $c = $coreclr.house_credit_deltas.$name
    if ($n -ne $c) { throw "NativeAOT/CoreCLR credit delta differ for ${name}: $n vs $c" }
}
$changed = $false
foreach ($name in $native.house_credit_deltas.PSObject.Properties.Name) {
    if ($native.house_credit_deltas.$name -ne $baseline.house_credit_deltas.$name) { $changed = $true }
}
if (-not $changed) { throw 'extension 1C AddMoney did not change any real house credits' }
# E2EProbe: FrameEnd pays +1/frame to real house index 1 (Neutral) and the
# first real TechnoUpdate pays a one-time +1000 marker. Exact Neutral delta
# ticks+1000 proves both real-data hook paths ran and 1C credits settled.
$expectedNeutral = $Ticks + 1000
$nativeNeutral = [int64]$native.house_credit_deltas.Neutral
$coreclrNeutral = [int64]$coreclr.house_credit_deltas.Neutral
if ($nativeNeutral -ne $expectedNeutral) { throw "E2EProbe real-data hooks did not both run: Neutral delta=$nativeNeutral expected=$expectedNeutral (FrameEnd ticks + TechnoUpdate marker)" }
if ($coreclrNeutral -ne $expectedNeutral) { throw "E2EProbe CoreCLR Neutral delta=$coreclrNeutral expected=$expectedNeutral" }

Write-Host ("e2e-headless: PASS map={0} ticks={1} entities={2} baseline_hash={3} native_hash={4} coreclr_hash={5} ext_state_len={6} ext_state_fnv={7}" -f $Map, $Ticks, $native.entities, $baseline.final_hash, $native.final_hash, $coreclr.final_hash, $native.ext_state_len, $native.ext_state_fnv)
Write-Host ("e2e-headless: credits baseline={0} native={1} coreclr={2}" -f ($baseline.house_credit_deltas | ConvertTo-Json -Compress), ($native.house_credit_deltas | ConvertTo-Json -Compress), ($coreclr.house_credit_deltas | ConvertTo-Json -Compress))

# Round 51: real-data auto-host Anim Scripts= via a temporary mod overlay.
# Extract retail rulesmd/artmd, append `Scripts=Alpha,Beta` to every ART
# section (real animations live in artmd.ini), leave rulesmd unmodified so the
# Round47 component has no Techno Scripts= to mount; Player credits then come
# only from the generated auto-host mounting Alpha/Beta on real animations.
$animMod = Join-Path $outDir 'mod-anim'
if (Test-Path -LiteralPath $animMod) { Remove-Item -LiteralPath $animMod -Recurse -Force }
New-Item -ItemType Directory -Force -Path $animMod | Out-Null
$extractOut = & $exe --ra2-dir $RetailDir --extract-inis $animMod 2>&1 | ForEach-Object { "$_" }
if ($LASTEXITCODE -ne 0) { $extractOut | Out-Host; throw 'ext-e2e --extract-inis failed' }
$round47Native = Join-Path $root 'extensions\samples\Pack.Round47\bin\Release\net10.0\win-x64\publish\OreoPack.Round47.dll'
$round47Manifest = Join-Path $root 'extensions\samples\manifest.coreclr.round47.json'
foreach ($required in @($round47Native, $round47Manifest)) {
    if (-not (Test-Path -LiteralPath $required)) { throw "missing Round47 artifact: $required (run build-and-test.ps1 first)" }
}
# Control: same mod-folder load path with unmodified retail rules/art. It must
# reproduce the no-mod Round47 result exactly (Player 0, Neutral 73, f6ca...).
$animControl = Invoke-ExtE2e 'anim-control' 'OREO_NATIVE_EXTENSIONS' $round47Native 'nativeaot-anim-control.txt' @('--mod-dir', $animMod)
if ([int64]$animControl.house_credit_deltas.Player -ne 0 -or [int64]$animControl.house_credit_deltas.Neutral -ne 73) { throw "unmodified retail mod control moved credits unexpectedly: $($animControl.house_credit_deltas | ConvertTo-Json -Compress)" }
if ($animControl.final_hash -ne 'f6ca533e158f78a3' -or [int]$animControl.ext_state_len -ne 197 -or $animControl.ext_state_fnv -ne 'cfcd13f09d123abb') { throw "unmodified retail mod control differs from expected Round47 baseline: hash=$($animControl.final_hash) state=$($animControl.ext_state_len)/$($animControl.ext_state_fnv)" }
$artPath = Join-Path $animMod 'artmd.ini'
$artLines = Get-Content -LiteralPath $artPath
$patchedArt = New-Object System.Collections.Generic.List[string]
$patchedSections = 0
foreach ($line in $artLines) {
    $patchedArt.Add($line)
    # Accept headers with trailing `;` comments (retail artmd has 154 such
    # headers, including 45 registered AnimTypes). Ignoring them was QA M2.
    if ($line -match '^\s*\[[^\]]+\]\s*(;.*)?$') {
        $patchedArt.Add('Scripts=Alpha,Beta')
        $patchedSections += 1
    }
}
[System.IO.File]::WriteAllLines($artPath, $patchedArt)
if ($patchedSections -ne 1582) { throw "expected all 1582 retail ART section headers (including trailing-comment headers) to be patched, got $patchedSections" }
$modArgs = @('--mod-dir', $animMod)
$animNative = Invoke-ExtE2e 'anim-native' 'OREO_NATIVE_EXTENSIONS' $round47Native 'nativeaot-anim-autohost.txt' $modArgs
$animCoreclr = Invoke-ExtE2e 'anim-coreclr' 'OREO_NATIVE_EXTENSIONS_MANIFEST' $round47Manifest 'coreclr-anim-autohost.txt' $modArgs
$animPlayerNative = [int64]$animNative.house_credit_deltas.Player
$animPlayerCoreclr = [int64]$animCoreclr.house_credit_deltas.Player
# Exact expected lifecycle for this fixed retail 2peaks.map 20-tick run:
# +10854 Player credits (QA Round51 verified this equals 18 attached scripts
# and no double counting). Assert exact values so a partial/doubled hook
# execution cannot pass as "PASS".
if ($animPlayerNative -ne 10854) { throw "unexpected real-data Anim auto-host Player delta: $animPlayerNative (expected 10854)" }
if ($animPlayerNative -ne $animPlayerCoreclr) { throw "Anim auto-host Player delta differs by backend: $animPlayerNative vs $animPlayerCoreclr" }
if ($animNative.final_hash -ne $animCoreclr.final_hash) { throw "Anim auto-host final_hash differs: $($animNative.final_hash) vs $($animCoreclr.final_hash)" }
if ($animNative.ext_state_len -ne $animCoreclr.ext_state_len -or $animNative.ext_state_fnv -ne $animCoreclr.ext_state_fnv) { throw 'Anim auto-host extension state differs by backend' }
if ($animNative.final_hash -ne '06979cd2b477ec0a' -or [int]$animNative.ext_state_len -ne 971 -or $animNative.ext_state_fnv -ne '6d20ad6c08b635b8') { throw "unexpected Anim auto-host state: hash=$($animNative.final_hash) state=$($animNative.ext_state_len)/$($animNative.ext_state_fnv)" }
if ($animNative.final_hash -eq $animControl.final_hash) { throw 'Anim auto-host overlay did not change the real-data state hash versus unmodified-retail control' }
$animNeutral = [int64]$animNative.house_credit_deltas.Neutral
if ($animNeutral -ne 73) { throw "Round47 RNG probe Neutral delta changed under the Anim overlay: $animNeutral (expected 73)" }
Write-Host ("e2e-headless: ANIM AUTO-HOST PASS patched_art_sections={0} player_delta={1} neutral_delta={2} anim_hash={3} anim_ext_state_len={4} anim_ext_state_fnv={5}" -f $patchedSections, $animPlayerNative, $animNeutral, $animNative.final_hash, $animNative.ext_state_len, $animNative.ext_state_fnv)

# Round 54: real-data Bullet auto-host in a real combat match (opponents=3,
# 1500 ticks). Extract retail rulesmd/artmd; append `Scripts=Alpha,Beta` to all
# 54 canonical weapon-referenced projectile sections (headers may carry a
# trailing `;` comment); leave artmd unmodified so no Anim scripts attach. The
# real AI battle fires real projectiles; Round47's auto-host mounts Alpha/Beta
# on them and pays real Player credits. At tick 1500 no bullet remains active,
# so the auto-host state trailer is back to header-only 197 bytes while Player
# credits encode the completed attach/update/remove lifecycles.
$bulletMod = Join-Path $outDir 'mod-bullet'
if (Test-Path -LiteralPath $bulletMod) { Remove-Item -LiteralPath $bulletMod -Recurse -Force }
New-Item -ItemType Directory -Force -Path $bulletMod | Out-Null
$extractBullet = & $exe --ra2-dir $RetailDir --extract-inis $bulletMod 2>&1 | ForEach-Object { "$_" }
if ($LASTEXITCODE -ne 0) { $extractBullet | Out-Host; throw 'ext-e2e --extract-inis (bullet) failed' }
$bulletRulesPath = Join-Path $bulletMod 'rulesmd.ini'
$bulletLines = Get-Content -LiteralPath $bulletRulesPath
$projectileRefs = New-Object System.Collections.Generic.HashSet[string] ([System.StringComparer]::OrdinalIgnoreCase)
foreach ($line in $bulletLines) {
    if ($line -match '^\s*Projectile\s*=\s*([^;\r\n]+)') {
        [void]$projectileRefs.Add($Matches[1].Trim())
    }
}
$bulletSections = New-Object System.Collections.Generic.HashSet[string] ([System.StringComparer]::OrdinalIgnoreCase)
foreach ($line in $bulletLines) {
    if ($line -match '^\s*\[([^\]]+)\]\s*(?:;.*)?$') {
        $sectionName = $Matches[1].Trim()
        if ($projectileRefs.Contains($sectionName)) { [void]$bulletSections.Add($sectionName) }
    }
}
$patchedBulletRules = New-Object System.Collections.Generic.List[string]
$patchedProjectiles = 0
foreach ($line in $bulletLines) {
    $patchedBulletRules.Add($line)
    if ($line -match '^\s*\[([^\]]+)\]\s*(?:;.*)?$') {
        if ($bulletSections.Contains($Matches[1].Trim())) {
            $patchedBulletRules.Add('Scripts=Alpha,Beta')
            $patchedProjectiles += 1
        }
    }
}
[System.IO.File]::WriteAllLines($bulletRulesPath, $patchedBulletRules)
if ($projectileRefs.Count -ne 54 -or $patchedProjectiles -ne 54) { throw "expected 54 canonical weapon-referenced projectile sections, refs=$($projectileRefs.Count) patched=$patchedProjectiles" }
$bulletControl = Invoke-ExtE2e 'bullet-control' 'OREO_NATIVE_EXTENSIONS' $round47Native 'nativeaot-bullet-control.txt' @('--opponents', '3', '--ticks', '1500')
if ([int64]$bulletControl.house_credit_deltas.Player -ne 0) { throw "Bullet control (no overlay) changed Player credits unexpectedly: $($bulletControl.house_credit_deltas.Player)" }
if ($bulletControl.final_hash -ne '2afb82bfaabb0a04') { throw "Bullet control hash changed: $($bulletControl.final_hash)" }
$bulletArgs = @('--mod-dir', $bulletMod, '--opponents', '3', '--ticks', '1500')
$bulletNative = Invoke-ExtE2e 'bullet-native' 'OREO_NATIVE_EXTENSIONS' $round47Native 'nativeaot-bullet-autohost.txt' $bulletArgs
$bulletCoreclr = Invoke-ExtE2e 'bullet-coreclr' 'OREO_NATIVE_EXTENSIONS_MANIFEST' $round47Manifest 'coreclr-bullet-autohost.txt' $bulletArgs
$bulletPlayerNative = [int64]$bulletNative.house_credit_deltas.Player
$bulletPlayerCoreclr = [int64]$bulletCoreclr.house_credit_deltas.Player
if ($bulletPlayerNative -ne 10752 -or $bulletPlayerCoreclr -ne 10752) { throw "unexpected real-data Bullet auto-host Player delta: native=$bulletPlayerNative coreclr=$bulletPlayerCoreclr (expected 10752)" }
if ($bulletNative.final_hash -ne $bulletCoreclr.final_hash -or $bulletNative.final_hash -ne '5161249cbe0bd82c') { throw "Bullet auto-host final_hash mismatch: native=$($bulletNative.final_hash) coreclr=$($bulletCoreclr.final_hash)" }
if ($bulletNative.final_hash -eq $bulletControl.final_hash) { throw 'Bullet overlay did not change the real-combat state hash versus control' }
if ([int]$bulletNative.ext_state_len -ne 197 -or $bulletNative.ext_state_fnv -ne '88bad5e5f81bada5' -or $bulletCoreclr.ext_state_len -ne [int]$bulletNative.ext_state_len -or $bulletCoreclr.ext_state_fnv -ne $bulletNative.ext_state_fnv) { throw "Bullet auto-host end-state mismatch: native=$($bulletNative.ext_state_len)/$($bulletNative.ext_state_fnv) coreclr=$($bulletCoreclr.ext_state_len)/$($bulletCoreclr.ext_state_fnv)" }
Write-Host ("e2e-headless: BULLET AUTO-HOST PASS projectile_sections={0} opponents=3 ticks=1500 player_delta={1} hash={2} end_state_len={3} end_state_fnv={4}" -f $patchedProjectiles, $bulletPlayerNative, $bulletNative.final_hash, $bulletNative.ext_state_len, $bulletNative.ext_state_fnv)
Write-Host '=== HEADLESS REAL-DATA E2E PASSED ==='

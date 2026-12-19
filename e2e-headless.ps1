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

function Invoke-ExtE2e([string]$Name, [string]$ExtensionEnv, [string]$ExtensionPath, [string]$LogName) {
    $keys = @('OREO_NATIVE_EXTENSIONS', 'OREO_NATIVE_EXTENSIONS_MANIFEST')
    $previous = @{}
    foreach ($key in $keys) { $previous[$key] = [Environment]::GetEnvironmentVariable($key, 'Process') }
    try {
        foreach ($key in $keys) { [Environment]::SetEnvironmentVariable($key, $null, 'Process') }
        if ($ExtensionEnv -ne '') { [Environment]::SetEnvironmentVariable($ExtensionEnv, $ExtensionPath, 'Process') }
        $lines = & $exe --ra2-dir $RetailDir --map $Map --ticks $Ticks 2>&1 | ForEach-Object { "$_" }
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
Write-Host '=== HEADLESS REAL-DATA E2E PASSED ==='

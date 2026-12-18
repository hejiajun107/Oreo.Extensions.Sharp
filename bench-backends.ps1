param(
    [int]$Units = 16,
    [int]$Ticks = 30,
    [int]$Warmup = 5,
    [int]$Rounds = 3,
    # no-extension has no workload implemented; it is only an empty-engine
    # reference for measuring fixed engine/extension overhead, never part of
    # the functional cross-backend comparison.
    [switch]$IncludeEmptyBaseline
)

# Scope: relative microbenchmark of one global-frame workload over 16 MTNKs
# (4 Host Gets + arithmetic + 1-frame FirepowerMultiplier modifier per object
# per frame). It is not a per-object Hook / script / 20k-unit gameplay result.
# `no-extension` has no workload and is only run with -IncludeEmptyBaseline as
# an empty-engine overhead reference.

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$artifacts = Join-Path $root 'artifacts'
New-Item -ItemType Directory -Force -Path $artifacts | Out-Null
$env:Path = "$env:USERPROFILE\.cargo\bin;$env:Path"

# --- Ensure benchmark packs/modules/runner exist -----------------------------
$packAot = Join-Path $root 'extensions\samples\Pack.Bench\bin\Release\net10.0\win-x64\publish\OreoPack.Bench.dll'
$packClr = Join-Path $root 'extensions\samples\Pack.CoreClr.Bench\bin\Release\net10.0\OreoPack.CoreClr.Bench.dll'
if (-not (Test-Path $packAot)) {
    dotnet publish (Join-Path $root 'extensions\samples\Pack.Bench\Pack.Bench.csproj') -c Release -r win-x64 --nologo | Out-Host
    if ($LASTEXITCODE -ne 0) { throw 'Pack.Bench publish failed' }
}
if (-not (Test-Path $packClr)) {
    dotnet build (Join-Path $root 'extensions\samples\Pack.CoreClr.Bench\Pack.CoreClr.Bench.csproj') -c Release --nologo | Out-Host
    if ($LASTEXITCODE -ne 0) { throw 'Pack.CoreClr.Bench build failed' }
}
$bridge = Join-Path $root 'extensions\samples\bridge\oreo_coreclr_bridge.dll'
Push-Location (Join-Path $root 'ext-coreclr-bridge')
try {
    cargo build --release --offline --quiet
    if ($LASTEXITCODE -ne 0) { throw 'CoreCLR bridge release build failed' }
    Copy-Item -Force (Join-Path $root 'ext-coreclr-bridge\target\release\oreo_coreclr_bridge.dll') $bridge
} finally { Pop-Location }
$manifestClr = Join-Path $root 'extensions\samples\manifest.coreclr.bench.json'
$luaModule = Join-Path $root 'artifacts\bench-modules\bench-aura.lua'
$tsModule = Join-Path $root 'artifacts\bench-modules\ts-bench\build\rules.wasm'
$rustWasmModule = Join-Path $root 'artifacts\bench-modules\rust-bench\target\wasm32-unknown-unknown\release\rust_bench.wasm'
$rustNative = Join-Path $root 'artifacts\bench-modules\rust-native-bench\target\release\rust_native_bench.dll'
$runner = Join-Path $root 'Oreo\target\release\bench-runner.exe'

foreach ($required in @($luaModule, $tsModule, $rustWasmModule, $rustNative)) {
    if (-not (Test-Path $required)) { throw "missing benchmark module $required (see artifacts/bench-modules)" }
}
if (-not (Test-Path $runner)) {
    $env:CARGO_TARGET_DIR = Join-Path $root 'Oreo\target'
    Push-Location (Join-Path $root 'artifacts\bench-runner')
    try {
        cargo build --release --offline | Out-Host
        if ($LASTEXITCODE -ne 0) { throw 'bench-runner release build failed' }
    } finally { Pop-Location; Remove-Item Env:CARGO_TARGET_DIR -ErrorAction SilentlyContinue }
    if (-not (Test-Path $runner)) { throw "bench-runner missing at $runner" }
}

$outFile = Join-Path $artifacts 'bench-backends.txt'
$rows = @()

function Invoke-BenchCase([string]$Label, [string]$Backend, [hashtable]$Extra) {
    foreach ($key in @('OREO_EXT_BENCH_BACKEND','OREO_EXT_BENCH_LABEL','OREO_EXT_BENCH_PATH','OREO_EXT_BENCH_MANIFEST','OREO_EXT_BENCH_MODULE','OREO_NATIVE_EXTENSIONS','OREO_NATIVE_EXTENSIONS_MANIFEST')) {
        Remove-Item "Env:$key" -ErrorAction SilentlyContinue
    }
    $env:OREO_EXT_BENCH_BACKEND = $Backend
    $env:OREO_EXT_BENCH_LABEL = $Label
    $env:OREO_EXT_BENCH_UNITS = "$Units"
    $env:OREO_EXT_BENCH_TICKS = "$Ticks"
    $env:OREO_EXT_BENCH_WARMUP = "$Warmup"
    $env:OREO_EXT_BENCH_ROUNDS = "$Rounds"
    foreach ($key in $Extra.Keys) { Set-Item "Env:$key" $Extra[$key] }
    $out = & $runner 2>&1
    $code = $LASTEXITCODE
    $line = ($out | Select-String -Pattern '^backend_bench:').Line | Select-Object -Last 1
    if ($code -ne 0 -or -not $line) {
        $out | Out-Host
        throw "benchmark backend $Label failed (exit $code)"
    }
    return $line
}

try {
    if ($IncludeEmptyBaseline) {
        $rows += Invoke-BenchCase 'engine-empty-baseline-no-workload' 'none' @{}
    }
    $rows += Invoke-BenchCase 'nativeaot' 'nativeaot' @{ OREO_EXT_BENCH_PATH = $packAot }
    $rows += Invoke-BenchCase 'coreclr' 'coreclr' @{ OREO_EXT_BENCH_MANIFEST = $manifestClr }
    $rows += Invoke-BenchCase 'lua' 'lua' @{ OREO_EXT_BENCH_MODULE = $luaModule }
    $rows += Invoke-BenchCase 'ts-wasm' 'wasm' @{ OREO_EXT_BENCH_MODULE = $tsModule }
    $rows += Invoke-BenchCase 'rust-wasm' 'wasm' @{ OREO_EXT_BENCH_MODULE = $rustWasmModule }
    $rows += Invoke-BenchCase 'rust-native' 'nativeaot' @{ OREO_EXT_BENCH_PATH = $rustNative }
} finally {
    foreach ($key in @('OREO_EXT_BENCH_BACKEND','OREO_EXT_BENCH_LABEL','OREO_EXT_BENCH_PATH','OREO_EXT_BENCH_MANIFEST','OREO_EXT_BENCH_MODULE','OREO_EXT_BENCH_UNITS','OREO_EXT_BENCH_TICKS','OREO_EXT_BENCH_WARMUP','OREO_EXT_BENCH_ROUNDS','OREO_NATIVE_EXTENSIONS','OREO_NATIVE_EXTENSIONS_MANIFEST')) {
        Remove-Item "Env:$key" -ErrorAction SilentlyContinue
    }
}

$rows | Set-Content $outFile
Write-Host "=== BACKEND BENCHMARK (functional backends; units=$Units ticks=$Ticks warmup=$Warmup rounds=$Rounds release) ==="
$rows | ForEach-Object { Write-Host $_ }
Write-Host '=== BACKEND BENCHMARK COMPLETED ==='

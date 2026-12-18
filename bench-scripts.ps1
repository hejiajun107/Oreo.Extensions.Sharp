param(
    [int[]]$Units = @(16, 48),
    [int]$Ticks = 30,
    [int]$Warmup = 5,
    [int]$Rounds = 3
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$artifacts = Join-Path $root 'artifacts'
New-Item -ItemType Directory -Force -Path $artifacts | Out-Null
$env:Path = "$env:USERPROFILE\.cargo\bin;$env:Path"

$pack = Join-Path $root 'extensions\samples\Pack.Scripts\bin\Release\net10.0\win-x64\publish\OreoPack.Scripts.dll'
if (-not (Test-Path $pack)) {
    dotnet publish (Join-Path $root 'extensions\samples\Pack.Scripts\Pack.Scripts.csproj') -c Release -r win-x64 --nologo | Out-Host
    if ($LASTEXITCODE -ne 0) { throw 'Pack.Scripts publish failed' }
}
$runner = Join-Path $root 'Oreo\target\release\bench-runner.exe'
if (-not (Test-Path $runner)) {
    $env:CARGO_TARGET_DIR = Join-Path $root 'Oreo\target'
    Push-Location (Join-Path $root 'artifacts\bench-runner')
    try {
        cargo build --release --offline | Out-Host
        if ($LASTEXITCODE -ne 0) { throw 'bench-runner release build failed' }
    } finally { Pop-Location; Remove-Item Env:CARGO_TARGET_DIR -ErrorAction SilentlyContinue }
    if (-not (Test-Path $runner)) { throw "bench-runner missing at $runner" }
}

$outFile = Join-Path $artifacts 'bench-scripts.txt'
$rows = @()
try {
    $env:OREO_BENCH_MODE = 'scripts'
    $env:OREO_EXT_BENCH_PATH = $pack
    $env:OREO_EXT_BENCH_TICKS = "$Ticks"
    $env:OREO_EXT_BENCH_WARMUP = "$Warmup"
    $env:OREO_EXT_BENCH_ROUNDS = "$Rounds"
    foreach ($count in $Units) {
        $env:OREO_EXT_BENCH_UNITS = "$count"
        $env:OREO_EXT_BENCH_LABEL = "scripts-$count"
        $out = & $runner 2>&1
        $code = $LASTEXITCODE
        $line = ($out | Select-String -Pattern '^script_bench:').Line | Select-Object -Last 1
        if ($code -ne 0 -or -not $line) {
            $out | Out-Host
            throw "script benchmark failed for units=$count (exit $code)"
        }
        $rows += $line
    }
} finally {
    foreach ($key in @('OREO_BENCH_MODE','OREO_EXT_BENCH_PATH','OREO_EXT_BENCH_UNITS','OREO_EXT_BENCH_LABEL','OREO_EXT_BENCH_TICKS','OREO_EXT_BENCH_WARMUP','OREO_EXT_BENCH_ROUNDS','OREO_NATIVE_EXTENSIONS','OREO_NATIVE_EXTENSIONS_MANIFEST')) {
        Remove-Item "Env:$key" -ErrorAction SilentlyContinue
    }
}

$rows | Set-Content $outFile
Write-Host "=== SCRIPT BENCHMARK (ScriptsDemo, ticks=$Ticks warmup=$Warmup rounds=$Rounds release) ==="
$rows | ForEach-Object { Write-Host $_ }
Write-Host '=== SCRIPT BENCHMARK COMPLETED ==='

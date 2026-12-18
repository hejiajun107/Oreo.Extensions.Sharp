# D15 gating validation: release test profile, 48 MTNK x 12 ticks, 2 rounds
# taking the minimum. It validates the D15 parallel/serial capability gating
# and is still a small synthetic gating probe, not a gameplay benchmark.
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$artifacts = Join-Path $root 'artifacts'
New-Item -ItemType Directory -Force -Path $artifacts | Out-Null
$packFrame = Join-Path $root 'extensions\samples\Pack.FrameOnly\bin\Release\net10.0\win-x64\publish\OreoPack.FrameOnly.dll'
$packTechno = Join-Path $root 'extensions\samples\Pack.TechnoOnly\bin\Release\net10.0\win-x64\publish\OreoPack.TechnoOnly.dll'
foreach ($required in @($packFrame, $packTechno)) {
    if (-not (Test-Path $required)) { throw "missing benchmark pack $required; run build-and-test.ps1 first" }
}
$env:Path = "$env:USERPROFILE\.cargo\bin;$env:Path"
$outFile = Join-Path $artifacts 'bench-gating.txt'
if (Test-Path $outFile) { Remove-Item $outFile }
$rows = @()
Push-Location (Join-Path $root 'Oreo')
try {
    foreach ($case in @(
        @{ Label = 'none'; Pack = $null },
        @{ Label = 'frame-only'; Pack = $packFrame },
        @{ Label = 'techno-update'; Pack = $packTechno }
    )) {
        Remove-Item Env:OREO_EXT_TEST_BENCH, Env:OREO_EXT_TEST_BENCH_LABEL, Env:OREO_NATIVE_EXTENSIONS -ErrorAction SilentlyContinue
        $env:OREO_EXT_TEST_BENCH = if ($null -eq $case.Pack) { 'none' } else { $case.Pack }
        $env:OREO_EXT_TEST_BENCH_LABEL = $case.Label
        $out = cargo test --release -p vera20k-core --lib -- --exact sim::ext_native::tests::gating_perf_probe --nocapture 2>&1
        $code = $LASTEXITCODE
        if ($code -ne 0) { $out | Out-Host; throw "gating benchmark failed for $($case.Label)" }
        $line = ($out | Select-String -Pattern '^gating_bench:').Line | Select-Object -Last 1
        if (-not $line) { $out | Out-Host; throw "gating benchmark produced no result for $($case.Label)" }
        $rows += $line
    }
} finally {
    Pop-Location
    Remove-Item Env:OREO_EXT_TEST_BENCH, Env:OREO_EXT_TEST_BENCH_LABEL, Env:OREO_NATIVE_EXTENSIONS -ErrorAction SilentlyContinue
}
$rows | Set-Content $outFile
Write-Host '=== GATING BENCHMARK (release test profile, 48 MTNK x 12 ticks, 2 rounds min; validation only) ==='
$rows | ForEach-Object { Write-Host $_ }
Write-Host '=== GATING BENCHMARK COMPLETED ==='

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$artifacts = Join-Path $root 'artifacts'
New-Item -ItemType Directory -Force -Path $artifacts | Out-Null

# Discover the installed .NET 10 runtime to bundle (Windows x64 prototype).
$dotnetHome = if ($env:DOTNET_ROOT -and (Test-Path (Join-Path $env:DOTNET_ROOT 'shared'))) { $env:DOTNET_ROOT } else { 'C:\Program Files\dotnet' }
$sharedRoot = Join-Path $dotnetHome 'shared\Microsoft.NETCore.App'
$fxrRoot = Join-Path $dotnetHome 'host\fxr'
$shared = Get-ChildItem $sharedRoot -Directory | Where-Object { $_.Name -like '10.*' } | Sort-Object Name | Select-Object -Last 1
$fxr = Get-ChildItem $fxrRoot -Directory | Where-Object { $_.Name -like '10.*' -and (Test-Path (Join-Path $_.FullName 'hostfxr.dll')) } | Sort-Object Name | Select-Object -Last 1
if (-not $shared -or -not $fxr) { throw "no .NET 10 runtime/jhostfxr found under $dotnetHome" }

$dist = Join-Path $artifacts 'dist\OreoSampleCoreClrSelfContained'
if (Test-Path $dist) { Remove-Item -Recurse -Force $dist }
$packSourceRoot = Join-Path $root 'extensions\samples'
$packDirs = @(
    @{ Name = 'damage'; Project = 'Pack.CoreClr.Damage'; Dll = 'OreoPack.CoreClr.Damage.dll' },
    @{ Name = 'projectile'; Project = 'Pack.CoreClr.Projectile'; Dll = 'OreoPack.CoreClr.Projectile.dll' }
)
$bridgeSource = Join-Path $packSourceRoot 'bridge\oreo_coreclr_bridge.dll'
if (-not (Test-Path $bridgeSource)) { $bridgeSource = Join-Path $root 'ext-coreclr-bridge\target\debug\oreo_coreclr_bridge.dll' }
foreach ($required in @($bridgeSource, (Join-Path $packSourceRoot 'Pack.CoreClr.Damage\bin\Release\net10.0\OreoPack.CoreClr.Damage.dll'), (Join-Path $packSourceRoot 'Pack.CoreClr.Projectile\bin\Release\net10.0\OreoPack.CoreClr.Projectile.dll'))) {
    if (-not (Test-Path $required)) { throw "missing build artifact $required; run build-and-test.ps1 first" }
}

Write-Host "=== Bundle runtime $($shared.Name) into $dist ==="
New-Item -ItemType Directory -Force -Path (Join-Path $dist "runtime\host\fxr\$($fxr.Name)"), (Join-Path $dist "runtime\shared\Microsoft.NETCore.App\$($shared.Name)"), (Join-Path $dist 'bridge') | Out-Null
Copy-Item -Recurse -Force (Join-Path $fxr.FullName '*') (Join-Path $dist "runtime\host\fxr\$($fxr.Name)")
Copy-Item -Recurse -Force (Join-Path $shared.FullName '*') (Join-Path $dist "runtime\shared\Microsoft.NETCore.App\$($shared.Name)")
Copy-Item -Force $bridgeSource (Join-Path $dist 'bridge\oreo_coreclr_bridge.dll')
foreach ($pack in $packDirs) {
    $dir = Join-Path $dist "packs\$($pack.Name)"
    New-Item -ItemType Directory -Force -Path $dir | Out-Null
    Copy-Item -Force (Join-Path $packSourceRoot "$($pack.Project)\bin\Release\net10.0\*") $dir
}

$manifest = @{
    schema = 1
    id = 'com.example.oreo-samples-selfcontained'
    name = 'Oreo C# extension samples (CoreCLR self-contained runtime bundle)'
    version = '0.1.0'
    components = @(
        @{ id = 'demo.damage.shield'; version = '1.0.0'; schema = 1 },
        @{ id = 'demo.projectile.behavior'; version = '1.0.0'; schema = 1 }
    )
    runtimes = @{
        coreclr = @{
            kind = 'coreclr'
            packs = @(
                'packs/damage/OreoPack.CoreClr.Damage.dll',
                'packs/projectile/OreoPack.CoreClr.Projectile.dll'
            )
            bridge = 'bridge/oreo_coreclr_bridge.dll'
        }
    }
    trust = 'trusted'
    permissions = @()
}
$manifestPath = Join-Path $dist 'manifest.json'
Set-Content -Path $manifestPath -Value ($manifest | ConvertTo-Json -Depth 10) -Encoding utf8

$out = Join-Path $artifacts 'probe-coreclr-selfcontained.txt'
Push-Location (Join-Path $root 'ext-native')
try {
    $env:Path = "$env:USERPROFILE\.cargo\bin;$env:Path"
    cargo run --offline --quiet --bin ext_probe -- --manifest $manifestPath *> $out
    $code = $LASTEXITCODE
} finally {
    Pop-Location
}
if ($code -ne 0) { Get-Content $out; throw 'self-contained CoreCLR layout probe failed' }
Get-Content $out
if (-not (Select-String -Path $out -Pattern 'components=2' -Quiet)) { throw 'self-contained layout did not expose both components' }
if (-not (Select-String -Path $out -Pattern 'coreclr layout=self-contained' -Quiet)) { throw 'self-contained layout was not auto-selected' }
if (-not (Select-String -Path $out -Pattern 'save/load determinism: PASS' -Quiet)) { throw 'self-contained layout state did not roundtrip' }
if (Select-String -Path $out -Pattern 'bound-filter-leak' -Quiet) { throw 'hook binding filter leaked through self-contained CoreCLR layout' }
Write-Host '=== SELF-CONTAINED CORECLR LAYOUT PASSED ==='

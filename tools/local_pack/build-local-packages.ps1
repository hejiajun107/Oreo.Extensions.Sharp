param(
    [string]$RepoRoot = '',
    [string]$OutDir = '',
    [ValidateSet('Release', 'Debug')][string]$Configuration = 'Release',
    [string]$PackageVersion = ''
)
# LOOP-0: build version-matched local NuGet packages from the current repo.
# No public feed and no publish. Outputs Oreo.Extensions.Sdk (with Sdk + Raw +
# Bindings DLLs bundled) and Oreo.Extensions.Generators (analyzer only).
$ErrorActionPreference = 'Stop'
if ([string]::IsNullOrEmpty($RepoRoot)) { $RepoRoot = Split-Path -Parent (Split-Path -Parent $PSScriptRoot) }
if ([string]::IsNullOrEmpty($OutDir)) { $OutDir = Join-Path $RepoRoot 'artifacts\round86\mars\loop0\packages' }
$logDir = Join-Path (Split-Path -Parent $OutDir) 'logs'
New-Item -ItemType Directory -Force -Path $OutDir, $logDir | Out-Null

$projects = @(
    @{ Name = 'sdk'; Project = Join-Path $RepoRoot 'extensions\src\Oreo.Extensions.Sdk\Oreo.Extensions.Sdk.csproj' },
    @{ Name = 'generators'; Project = Join-Path $RepoRoot 'extensions\src\Oreo.Extensions.Generators\Oreo.Extensions.Generators.csproj' }
)
$extra = @()
if (-not [string]::IsNullOrEmpty($PackageVersion)) { $extra += "-p:PackageVersion=$PackageVersion" }

foreach ($item in $projects) {
    $log = Join-Path $logDir ("pack-" + $item.Name + ".log")
    & dotnet pack $item.Project -c $Configuration --nologo -o $OutDir @extra *> $log
    $code = $LASTEXITCODE
    if ($code -ne 0) {
        Get-Content -LiteralPath $log -Tail 30
        throw ("dotnet pack failed for {0} (exit {1}); see {2}" -f $item.Name, $code, $log)
    }
    Write-Host ("pack {0}: exit 0 -> {1}" -f $item.Name, $OutDir)
}

Add-Type -AssemblyName System.IO.Compression.FileSystem
$required = @{
    'Oreo.Extensions.Sdk' = @(
        'lib/net10.0/Oreo.Extensions.Sdk.dll',
        'lib/net10.0/Oreo.Extensions.Sdk.Raw.dll',
        'lib/net10.0/Oreo.Extensions.Bindings.dll'
    )
    'Oreo.Extensions.Generators' = @(
        'analyzers/dotnet/cs/Oreo.Extensions.Generators.dll'
    )
}
$ok = $true
foreach ($pkg in Get-ChildItem -LiteralPath $OutDir -Filter '*.nupkg' -File | Sort-Object Name) {
    $zip = [System.IO.Compression.ZipFile]::OpenRead($pkg.FullName)
    try {
        $names = @($zip.Entries | ForEach-Object { $_.FullName })
        $base = @($required.Keys | Where-Object { $pkg.Name -like ($_ + '.*.nupkg') } | Select-Object -First 1)
        $missing = @()
        if ($base.Count -eq 1) { $missing = @($required[$base[0]] | Where-Object { $names -notcontains $_ }) }
        $sha = (Get-FileHash -LiteralPath $pkg.FullName -Algorithm SHA256).Hash.ToLowerInvariant()
        Write-Host ("{0} bytes={1} sha256={2} entries=[{3}]" -f $pkg.Name, $pkg.Length, $sha, ($names -join ', '))
        if ($missing.Count -gt 0) { Write-Host ("  MISSING: {0}" -f ($missing -join ', ')); $ok = $false }
    }
    finally { $zip.Dispose() }
}
if (-not $ok) { throw 'package content verification failed' }

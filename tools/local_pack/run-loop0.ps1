param(
    [string]$RepoRoot = '',
    [string]$RunRoot = '',
    [string]$HarnessRunner = '',
    [int]$Frames = 180,
    [int]$TimeoutSeconds = 90,
    [int]$MaxAttempts = 40,
    [switch]$SkipBuild
)
# LOOP-0 end-to-end local authoring loop (internal verification tooling):
#   packages -> clean external package-only consumer -> NativeAOT/CoreCLR packs
#   -> muted debug/release game runs for default / map override / invalid /
#   disabled configuration -> normalized marker parity.
# It does not publish to any feed and edits no platform source. A single muted
# game instance is required; if another process owns it, each attempt waits.
$ErrorActionPreference = 'Stop'
if ([string]::IsNullOrEmpty($RepoRoot)) { $RepoRoot = Split-Path -Parent (Split-Path -Parent $PSScriptRoot) }
if ([string]::IsNullOrEmpty($RunRoot)) { $RunRoot = Join-Path $RepoRoot 'artifacts\round86\mars\loop0' }
if ([string]::IsNullOrEmpty($HarnessRunner)) { $HarnessRunner = Join-Path $RepoRoot 'artifacts\round86\m1\verify\run-muted.ps1' }
$logDir = Join-Path $RunRoot 'logs'
$runsDir = Join-Path $RunRoot 'runs'
$external = Join-Path $RunRoot 'external'
$cleanCache = Join-Path $RunRoot 'clean-nuget-cache'
$packages = Join-Path $RunRoot 'packages'
New-Item -ItemType Directory -Force -Path $logDir, $runsDir | Out-Null

$sdkPkg = Join-Path $packages 'Oreo.Extensions.Sdk.0.1.0-preview.3.nupkg'
$genPkg = Join-Path $packages 'Oreo.Extensions.Generators.0.1.0-preview.3.nupkg'
foreach ($p in $sdkPkg, $genPkg) { if (-not (Test-Path -LiteralPath $p)) { throw "missing local package: $p (run tools/local_pack/build-local-packages.ps1 first)" } }

if (-not $SkipBuild) {
    if (Test-Path -LiteralPath $external) { Remove-Item -LiteralPath $external -Recurse -Force }
    if (Test-Path -LiteralPath $cleanCache) { Remove-Item -LiteralPath $cleanCache -Recurse -Force }
    New-Item -ItemType Directory -Force -Path (Join-Path $external 'LoopHudDemo'), (Join-Path $external 'Pack.LoopHud\CoreClr'), $cleanCache | Out-Null
    Copy-Item (Join-Path $RepoRoot 'extensions\samples\LoopHudDemo\*') -Destination (Join-Path $external 'LoopHudDemo') -Recurse
    Copy-Item (Join-Path $RepoRoot 'extensions\samples\Pack.LoopHud\Pack.LoopHud.csproj'), (Join-Path $RepoRoot 'extensions\samples\Pack.LoopHud\nuget.config') -Destination (Join-Path $external 'Pack.LoopHud')
    Copy-Item (Join-Path $RepoRoot 'extensions\samples\Pack.LoopHud\CoreClr\*') -Destination (Join-Path $external 'Pack.LoopHud\CoreClr')

    # 1) Clean isolated NuGet cache + local-only feed, package-only managed component.
    $oldCache = $env:NUGET_PACKAGES
    $env:NUGET_PACKAGES = $cleanCache
    try {
        & dotnet restore (Join-Path $external 'LoopHudDemo\LoopHudDemo.csproj') --configfile (Join-Path $external 'LoopHudDemo\nuget.config') --force *> (Join-Path $logDir 'clean-restore.log')
        if ($LASTEXITCODE -ne 0) { throw 'clean-cache local-only restore failed' }
        & dotnet build (Join-Path $external 'LoopHudDemo\LoopHudDemo.csproj') -c Release --no-restore --nologo *> (Join-Path $logDir 'clean-build.log')
        if ($LASTEXITCODE -ne 0) { throw 'clean-cache local-only build failed' }
    }
    finally { $env:NUGET_PACKAGES = $oldCache }

    # 2) Publish both pack forms from the same external package-only sources.
    $sw = [System.Diagnostics.Stopwatch]::StartNew()
    & dotnet publish (Join-Path $external 'Pack.LoopHud\Pack.LoopHud.csproj') -c Release -r win-x64 --nologo *> (Join-Path $logDir 'aot-publish.log')
    $sw.Stop()
    if ($LASTEXITCODE -ne 0) { throw 'NativeAOT publish failed' }
    Write-Host ("NativeAOT publish exit 0 wall={0}s" -f [math]::Round($sw.Elapsed.TotalSeconds, 1))
    & dotnet build (Join-Path $external 'Pack.LoopHud\CoreClr\Pack.LoopHud.CoreClr.csproj') -c Release --nologo *> (Join-Path $logDir 'coreclr-build.log')
    if ($LASTEXITCODE -ne 0) { throw 'CoreCLR pack build failed' }
    Write-Host 'CoreCLR pack build exit 0'
}
if (-not (Test-Path -LiteralPath $HarnessRunner)) { throw "missing muted harness runner: $HarnessRunner" }

$aotDir = Join-Path $external 'Pack.LoopHud\bin\Release\net10.0\win-x64\publish'
$ccDir = Join-Path $external 'Pack.LoopHud\CoreClr\bin\Release\net10.0'
$aotPack = Join-Path $aotDir 'OreoPack.LoopHud.dll'
$ccPack = Join-Path $ccDir 'OreoPack.LoopHud.CoreClr.dll'
$ccConfig = Join-Path $ccDir 'OreoPack.LoopHud.CoreClr.runtimeconfig.json'
$exe = @{
    debug = @((Join-Path $RepoRoot 'Oreo\target\debug\vera20k.exe'), '3ad66b7c88a5f81778364709f33b04849632358897b0e15cc8a7bf159e314458')
    release = @((Join-Path $RepoRoot 'Oreo\target\release\vera20k.exe'), '49c2344a16b314f3320e8a9eea9b43a3e06edf96e77c9518fc10f46ede8ff863')
}
$units = "[Units]`n0=<human player>,MTNK,256,20,20,64,Guard,None,0,-1,0,-1,1,1"
$section = "`n[Oreo.Extensions.LoopHud.StatusHud]"
$configs = [ordered]@{
    default = $units
    override = $units + $section + "`nEnabled=yes`nTitle=LoopHud Override Active`nX=320`nY=140`nWidth=520`nHeight=170"
    invalid = $units + $section + "`nEnabled=yes`nTitle=`nX=5000`nY=140`nWidth=520`nHeight=170"
    disabled = $units + $section + "`nEnabled=no`nTitle=LoopHud Disabled`nX=100`nY=100`nWidth=300`nHeight=140"
}
$matrix = @()
foreach ($backend in 'aot', 'coreclr') {
    foreach ($cfgName in 'debug', 'release') {
        foreach ($configName in 'default', 'override', 'invalid', 'disabled') {
            $tag = "$backend-$cfgName-$configName"
            $params = @{
                ExePath = $exe[$cfgName][0]; ExpectedExeSha = $exe[$cfgName][1]
                PackPath = $aotPack; OutDir = $runsDir; Tag = $tag; Backend = 'native'
                Frames = $Frames; TimeoutSeconds = $TimeoutSeconds
                AppendMapIni = $configs[$configName]; MarkerPattern = '\[LOOP0\]'
            }
            if ($backend -eq 'coreclr') {
                $params.PackPath = $ccPack; $params.RuntimeConfig = $ccConfig; $params.Backend = 'coreclr'
            }
            $resultFile = Join-Path $runsDir ($tag + '.result.json')
            $ok = $false
            $attempt = 0
            while (-not $ok -and $attempt -lt $MaxAttempts) {
                $attempt++
                if (Get-Process -Name vera20k -ErrorAction SilentlyContinue) { Start-Sleep -Milliseconds 1500; $attempt--; continue }
                if (Test-Path -LiteralPath $resultFile) { Remove-Item -LiteralPath $resultFile -Force }
                try { & $HarnessRunner @params *> (Join-Path $logDir ("run-" + $tag + ".log")) } catch { }
                if (-not (Test-Path -LiteralPath $resultFile)) { Start-Sleep -Milliseconds 1500; continue }
                $r = Get-Content -LiteralPath $resultFile -Raw | ConvertFrom-Json
                if ($r.exitCode -eq 0 -and $r.cleanUnload -and @($r.markerLines).Count -gt 0) { $ok = $true }
                else {
                    Write-Host ("{0} attempt {1} not usable (exit={2}); retrying for a quiet game instance" -f $tag, $attempt, $r.exitCode)
                    Remove-Item -LiteralPath $resultFile -Force
                    Start-Sleep -Milliseconds 1500
                }
            }
            if (-not $ok) { throw ("run failed after {0} attempts: {1}" -f $MaxAttempts, $tag) }
            $matrix += [pscustomobject]@{ tag = $tag; backend = $backend; configuration = $cfgName; configCase = $configName; attempts = $attempt; result = $r }
            Write-Host ("{0,-26} exit={1} wall={2,5}s markers={3,3} audio={4} clean={5}/{6}" -f $tag, $r.exitCode, $r.wallSeconds, @($r.markerLines).Count, $r.audioMarkerHits, $r.shutdownClean, $r.extUnloaded)
        }
    }
}

# 3) Normalize volatile log prefixes only and compare exact [LOOP0] payloads.
function Normalize-Markers($lines) { return @($lines | ForEach-Object { $_ -replace '^\[[^\]]+\]\s*', '' }) }
$groups = @{ active = @(); invalid = @(); disabled = @() }
foreach ($m in $matrix) {
    $kind = if ($m.configCase -eq 'invalid') { 'invalid' } elseif ($m.configCase -eq 'disabled') { 'disabled' } else { 'active' }
    $m | Add-Member -NotePropertyName normalized -NotePropertyValue (Normalize-Markers $m.result.markerLines)
    $m | Add-Member -NotePropertyName kind -NotePropertyValue $kind
    $groups[$kind] += $m
}
$parity = @()
foreach ($kind in 'active', 'invalid', 'disabled') {
    foreach ($sub in ($groups[$kind] | Group-Object configCase)) {
        $base = $sub.Group[0]
        foreach ($m in $sub.Group) {
            $diff = @(Compare-Object -ReferenceObject $base.normalized -DifferenceObject $m.normalized -SyncWindow 0)
            $parity += [pscustomobject]@{ kind = $kind; configCase = $sub.Name; base = $base.tag; tag = $m.tag; normalizedLines = $m.normalized.Count; diffLines = $diff.Count; firstDiffs = @($diff | Select-Object -First 6 | ForEach-Object { "$($_.SideIndicator) $($_.InputObject)" }) }
        }
    }
}
$evidence = Join-Path $RunRoot 'evidence'
New-Item -ItemType Directory -Force -Path $evidence | Out-Null
foreach ($m in $matrix) {
    $r = $m.result
    $r | ConvertTo-Json -Depth 8 | Set-Content -LiteralPath (Join-Path $evidence ($m.tag + '.result.json')) -Encoding utf8
    $m.normalized | Set-Content -LiteralPath (Join-Path $evidence ($m.tag + '.normalized.txt')) -Encoding utf8
}
$parity | ConvertTo-Json -Depth 6 | Set-Content -LiteralPath (Join-Path $evidence 'parity.json') -Encoding utf8
Write-Host ''
Write-Host '--- normalized [LOOP0] parity (diff vs first run of same config case) ---'
$parity | ForEach-Object { Write-Host ("{0,-24} {1,-26} lines={2,3} diff={3}" -f $_.tag, $_.base, $_.normalizedLines, $_.diffLines) }
$bad = @($parity | Where-Object diffLines -ne 0)
if ($bad.Count -gt 0) { throw ("normalized marker parity failed for {0} run(s)" -f $bad.Count) }
Write-Host 'LOOP-0 matrix complete: all runs exit 0, clean unload, normalized payload parity exact.'

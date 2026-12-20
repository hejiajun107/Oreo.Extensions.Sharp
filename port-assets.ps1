param(
    [ValidateSet('Apply', 'Restore', 'Status')]
    [string]$Action = 'Apply',
    [string]$RepoRoot = 'I:\vera\Oreo',
    [string]$ExternalAssetsRoot = 'I:\Oreo-CnCNet-V2-Fix2-Full-Win64\Oreo\Game',
    [string]$ManifestPath = 'I:\vera\artifacts\port-assets\manifest.json'
)

# Port-asset isolation overlay (local-only, never committed).
# Purpose: unblock compiling / integrating the root client while the original
# upstream asset files are unavailable.  This is NOT a release-asset source:
#   - external copies come from the locally installed build only for porting;
#   - placeholders are clearly marked and must never be shipped;
#   - real renderer/update/visual acceptance still requires the original assets.
# Apply writes only missing files and records them in a manifest; Restore removes
# exactly the files this script created (verified by SHA-256).
$ErrorActionPreference = 'Stop'
$repo = [System.IO.Path]::GetFullPath($RepoRoot)
$manifest = [System.IO.Path]::GetFullPath($ManifestPath)
$manifestDir = Split-Path -Parent $manifest
$excludePath = Join-Path $repo '.git\info\exclude'
$markerStart = '# >>> port-assets local overlay (generated; do not commit) >>>'
$markerEnd = '# <<< port-assets local overlay <<<'

function Get-Sha256([string]$Path) {
    return (Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash.ToLowerInvariant()
}

function Remove-ExcludeBlock {
    if (-not (Test-Path -LiteralPath $excludePath)) { return }
    $lines = Get-Content -LiteralPath $excludePath
    $out = New-Object System.Collections.Generic.List[string]
    $inside = $false
    foreach ($line in $lines) {
        if ($line -eq $markerStart) { $inside = $true; continue }
        if ($line -eq $markerEnd) { $inside = $false; continue }
        if (-not $inside) { $out.Add($line) }
    }
    [System.IO.File]::WriteAllLines($excludePath, $out)
}

if ($Action -eq 'Restore') {
    if (-not (Test-Path -LiteralPath $manifest)) {
        Write-Host 'port-assets: no manifest; nothing to restore.'
        exit 0
    }
    $m = Get-Content -LiteralPath $manifest -Raw | ConvertFrom-Json
    $removed = 0; $kept = 0
    foreach ($entry in $m.files) {
        $path = $entry.path
        if (-not (Test-Path -LiteralPath $path)) { continue }
        $now = Get-Sha256 $path
        if ($now -eq $entry.sha256) {
            Remove-Item -LiteralPath $path -Force
            $removed += 1
        } else {
            $kept += 1
            Write-Warning "port-assets: keeping changed file $path (hash no longer matches manifest)"
        }
    }
    Remove-ExcludeBlock
    Remove-Item -LiteralPath $manifest -Force
    Write-Host "port-assets: restored (removed=$removed kept-changed=$kept)"
    exit 0
}

if ($Action -eq 'Status') {
    if (-not (Test-Path -LiteralPath $manifest)) { Write-Host 'port-assets: not applied'; exit 0 }
    $m = Get-Content -LiteralPath $manifest -Raw | ConvertFrom-Json
    $present = 0; $missing = 0
    foreach ($entry in $m.files) {
        if (Test-Path -LiteralPath $entry.path) { $present += 1 } else { $missing += 1 }
    }
    Write-Host "port-assets: applied entries=$($m.files.Count) present=$present missing=$missing manifest=$manifest"
    exit 0
}

# Apply
if (Test-Path -LiteralPath $manifest) {
    throw "port-assets: manifest already exists ($manifest). Run -Action Restore first."
}
$utf8NoBom = New-Object System.Text.UTF8Encoding($false)
$entries = New-Object System.Collections.Generic.List[object]
$excludeEntries = New-Object System.Collections.Generic.List[string]

function Write-Placeholder([string]$RelPath, [string]$Kind, [byte[]]$Bytes) {
    $full = Join-Path $repo $RelPath
    if (Test-Path -LiteralPath $full) {
        Write-Host "port-assets: keep existing $RelPath"
        return
    }
    $dir = Split-Path -Parent $full
    if (-not (Test-Path -LiteralPath $dir)) { New-Item -ItemType Directory -Force -Path $dir | Out-Null }
    [System.IO.File]::WriteAllBytes($full, $Bytes)
    $sha = Get-Sha256 $full
    $entries.Add([pscustomobject]@{ path = $full; rel = $RelPath; kind = $Kind; sha256 = $sha })
    $excludeEntries.Add('/' + ($RelPath -replace '\\', '/'))
}

function Write-TextPlaceholder([string]$RelPath, [string]$Kind, [string]$Text) {
    Write-Placeholder $RelPath $Kind ($utf8NoBom.GetBytes($Text))
}

function Copy-External([string]$RelPath, [string]$SourcePath, [string]$Kind) {
    $full = Join-Path $repo $RelPath
    if (Test-Path -LiteralPath $full) {
        Write-Host "port-assets: keep existing $RelPath"
        return
    }
    if (-not (Test-Path -LiteralPath $SourcePath)) { throw "missing overlay source: $SourcePath" }
    $dir = Split-Path -Parent $full
    if (-not (Test-Path -LiteralPath $dir)) { New-Item -ItemType Directory -Force -Path $dir | Out-Null }
    Copy-Item -LiteralPath $SourcePath -Destination $full -Force
    $entries.Add([pscustomobject]@{ path = $full; rel = $RelPath; kind = $Kind; sha256 = (Get-Sha256 $full); source = $SourcePath })
    $excludeEntries.Add('/' + ($RelPath -replace '\\', '/'))
}

$png1x1 = [Convert]::FromBase64String('iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNkYPhfDwAChwGA60e6kgAAAABJRU5ErkJggg==')
$mark = "// PORT-ISOLATION PLACEHOLDER - NOT AN UPSTREAM ASSET. Local port build only; do not ship or use for renderer acceptance.`n// Replace with the original source asset before real render/UI validation.`n"
$mdMark = "<!-- PORT-ISOLATION PLACEHOLDER - NOT THE UPSTREAM DOCUMENT. Local port build only. -->`n# Port-isolation placeholder`n"

# 1. External local RenderFilters copies (7 present in the installed build);
#    LiveBuildingLight.wgsl is not in the installed build -> marked placeholder.
$filtersDir = Join-Path $ExternalAssetsRoot 'RenderFilters'
foreach ($name in @('battlefield-embers.wgsl', 'cherry-blossoms.wgsl', 'dappled-moonlight.wgsl', 'grayscale.wgsl', 'rain.wgsl', 'sandstorm.wgsl', 'volumetric-fog.wgsl')) {
    Copy-External (Join-Path 'RenderFilters' $name) (Join-Path $filtersDir $name) 'external-renderfilter-copy'
}
Write-TextPlaceholder 'RenderFilters\LiveBuildingLight.wgsl' 'placeholder-wgsl' ($mark + "// Missing LiveBuildingLight filter; keep ReShade/optional live filters disabled in port mode.`n")

# 2. Fonts: 20 of the 21 bundled Noto faces exist in the local installed build;
#    NotoSans-VF.ttf is absent there, so use a clearly tracked local Windows
#    font fallback for compile/port only (metrics differ from production Noto Sans).
$fonts = @(
    'NotoSans-VF.ttf', 'NotoSansCJKsc-Regular.otf', 'NotoSansArabicUI-VF.ttf',
    'NotoSansHebrew-VF.ttf', 'NotoSansDevanagari-VF.ttf', 'NotoSansBengali-VF.ttf',
    'NotoSansThai-VF.ttf', 'NotoSansTamil-VF.ttf', 'NotoSansTelugu-VF.ttf',
    'NotoSansKannada-VF.ttf', 'NotoSansMalayalam-VF.ttf', 'NotoSansGujarati-VF.ttf',
    'NotoSansGurmukhi-VF.ttf', 'NotoSansOriya-VF.ttf', 'NotoSansSinhala-VF.ttf',
    'NotoSansKhmer-VF.ttf', 'NotoSansLao-VF.ttf', 'NotoSansMyanmar-VF.ttf',
    'NotoSansArmenian-VF.ttf', 'NotoSansGeorgian-VF.ttf', 'NotoSansEthiopic-VF.ttf'
)
$langDir = Join-Path $ExternalAssetsRoot 'languages'
foreach ($font in $fonts) {
    $rel = Join-Path 'src\render\fonts' $font
    $ext = Join-Path $langDir $font
    if (Test-Path -LiteralPath $ext) {
        Copy-External $rel $ext 'external-font-copy'
    } elseif ($font -eq 'NotoSans-VF.ttf') {
        $fallback = $null
        foreach ($candidate in @((Join-Path $env:WINDIR 'Fonts\segoeui.ttf'), (Join-Path $env:WINDIR 'Fonts\arial.ttf'))) {
            if (Test-Path -LiteralPath $candidate) { $fallback = $candidate; break }
        }
        if ($null -eq $fallback) { throw 'no local Windows fallback font for NotoSans-VF.ttf (segoeui.ttf/arial.ttf)' }
        Copy-External $rel $fallback 'local-system-font-fallback'
        Write-Host "port-assets: NotoSans-VF.ttf fallback = $fallback (metrics/layout are port-only; replace with real Noto Sans VF)"
    } else {
        throw "missing external font $font in $langDir"
    }
}

# 3. Optional render shaders (FXAA/SMAA/ReShade/model-resolve).  Marked text is
#    enough for rustc include_str! and is not a working shader.
$wgslRel = @(
    'src\render\fxaa.wgsl',
    'src\render\smaa\blend.wgsl', 'src\render\smaa\edges.wgsl', 'src\render\smaa\weights.wgsl',
    'src\render\model_resolve.wgsl', 'src\render\animation_spill.wgsl',
    'src\render\reshade_cloud.wgsl', 'src\render\reshade_color.wgsl',
    'src\render\reshade_common.wgsl', 'src\render\reshade_filter.wgsl',
    'src\render\reshade_preset.wgsl', 'src\render\reshade_qgr.wgsl',
    'src\render\reshade_qgr_water.wgsl', 'src\render\reshade_quad.wgsl',
    'src\render\reshade_water.wgsl', 'src\render\reshade_water_mask.wgsl',
    'src\render\reshade_snow.wgsl', 'src\render\reshade_qgr\surface.wgsl'
)
foreach ($rel in $wgslRel) { Write-TextPlaceholder $rel 'placeholder-wgsl' ($mark + "// $rel`n") }

# 4. Optional textures: valid 1x1 PNG placeholder bytes (AA/live-light off).
foreach ($rel in @('src\render\smaa\area.png', 'src\render\smaa\search.png', 'src\render\live-buildings.png', 'src\app\title_bar_logo.png', 'src\app\title_bar_logo@2x.png')) {
    Write-Placeholder $rel 'placeholder-png-1x1' $png1x1
}

# 5. Docs/test/updater files: never fake a valid update signing key or version.
Write-TextPlaceholder 'docs\zh-CN\reshade-wgsl.md' 'placeholder-markdown' $mdMark
Write-TextPlaceholder '.github\release\update-key.pub' 'placeholder-updater-key-invalid' "PORT-ISOLATION-PLACEHOLDER-NOT-A-VALID-UPDATE-PUBLIC-KEY`n"
Write-TextPlaceholder '.github\release\updater-version' 'placeholder-updater-version' "0.0.0-port-isolation`n"
Write-Placeholder '.github\release\windows\test-language-german.csf' 'placeholder-test-fixture-empty' ([byte[]]@())

# 6. Manifest + local git exclude (keeps the working tree status clean while applied).
if (-not (Test-Path -LiteralPath $manifestDir)) { New-Item -ItemType Directory -Force -Path $manifestDir | Out-Null }
$doc = [pscustomobject]@{
    tool = 'port-assets.ps1'
    note = 'LOCAL PORT-ONLY overlay; not release assets. Run -Action Restore before commit/release.'
    createdUtc = [DateTime]::UtcNow.ToString('o')
    repo = $repo
    externalAssetsRoot = $ExternalAssetsRoot
    files = $entries
}
$json = $doc | ConvertTo-Json -Depth 5
[System.IO.File]::WriteAllText($manifest, $json, $utf8NoBom)
$exclDir = Split-Path -Parent $excludePath
if (-not (Test-Path -LiteralPath $exclDir)) { New-Item -ItemType Directory -Force -Path $exclDir | Out-Null }
$exclLines = New-Object System.Collections.Generic.List[string]
$exclLines.Add($markerStart)
foreach ($line in $excludeEntries) { $exclLines.Add($line) }
$exclLines.Add($markerEnd)
Add-Content -LiteralPath $excludePath -Value $exclLines -Encoding ASCII
$counts = $entries | Group-Object kind | ForEach-Object { "$($_.Name)=$($_.Count)" }
Write-Host "port-assets: applied entries=$($entries.Count) [$($counts -join ', ')] manifest=$manifest"
Write-Host 'port-assets: local port only. Run -Action Restore to remove; real renderer/font/updater acceptance still needs original assets.'

# Round 54/58: real Anim/Bullet `Scripts=` gating performance matrix for the
# Oreo extension layer. Round 58 runs the standalone release binary
# `ext-perf` (core `perf-probe` feature) once per cell instead of rebuilding
# and running the huge `--lib` test harness for every cell. It exercises the
# same real engine paths and emits the same `anim_perf:` lines and artifacts.
# One process per cell because the extension manifest/state is OnceLock-cached
# and the auto-host active sets are process-static. Requires a fresh published
# Pack.ScriptsCategories from build-and-test.ps1; refuses to run on a missing
# or stale publish rather than fabricating numbers.
#
# Usage (PowerShell 5.1+):
#   & 'I:\vera\bench-anim-scripts.ps1' *> artifacts\build-opt-r58\bench\bench.log
#
# Optional case-selection (for a quick pilot):
#   -Families anim,bullet,churn,tanks   (default all)
#   -OnlyNamePattern anim-scripts-n100-  (substring/regex filter on case name)
#   -Warmup 3 -Ticks 5 -Rounds 1        (short non-published pilot timings)
#   -ArtifactsDir <path>                 (default artifacts\build-opt-r58\bench)
#   -SkipBuild                           (reuse an already built ext-perf.exe)
param(
    [string[]]$Families = @('anim','bullet','churn','tanks'),
    [string]$OnlyNamePattern = '',
    [int]$Warmup = 12,
    [int]$Ticks = 60,
    [int]$Rounds = 5,
    [int]$ChurnWarmup = 15,
    [int]$ChurnTicks = 120,
    [int]$ChurnBirths = 100,
    [int]$TankWarmup = 10,
    [int]$TankTicks = 60,
    [int]$TankRounds = 5,
    [string]$ArtifactsDir = '',
    [switch]$SkipBuild
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$oreo = Join-Path $root 'Oreo'
$packageDir = Join-Path $oreo 'src'
if ([string]::IsNullOrWhiteSpace($ArtifactsDir)) {
    $artifacts = Join-Path $root 'artifacts\build-opt-r58\bench'
} elseif ([System.IO.Path]::IsPathRooted($ArtifactsDir)) {
    $artifacts = $ArtifactsDir
} else {
    $artifacts = Join-Path $root $ArtifactsDir
}
$logDir = Join-Path $artifacts 'logs'
$env:Path = "$env:USERPROFILE\.cargo\bin;$env:Path"
New-Item -ItemType Directory -Force -Path $artifacts | Out-Null
New-Item -ItemType Directory -Force -Path $logDir | Out-Null

$packScriptsCategories = Join-Path $root 'extensions\samples\Pack.ScriptsCategories\bin\Release\net10.0\win-x64\publish\OreoPack.ScriptsCategories.dll'
$packFrameOnly = Join-Path $root 'extensions\samples\Pack.FrameOnly\bin\Release\net10.0\win-x64\publish\OreoPack.FrameOnly.dll'
$packPermissive = Join-Path $root 'extensions\samples\Pack.Projectile\bin\Release\net10.0\win-x64\publish\OreoPack.Projectile.dll'

function Get-NewestSource {
    param([string[]]$Roots)
    $newest = $null
    foreach ($r in $Roots) {
        if (-not (Test-Path $r)) { continue }
        $files = Get-ChildItem -Path $r -Recurse -File -Include '*.cs','*.csproj','*.props','*.targets' -ErrorAction SilentlyContinue |
            Where-Object { $_.FullName -notmatch '\\(bin|obj)\\' }
        foreach ($f in $files) {
            if ($null -eq $newest -or $f.LastWriteTimeUtc -gt $newest.LastWriteTimeUtc) { $newest = $f }
        }
    }
    return $newest
}

function Assert-PackFresh {
    param([string]$PackPath, [string]$DisplayName, [string[]]$SourceRoots)
    if (-not (Test-Path $PackPath)) {
        throw "$DisplayName missing at $PackPath; run build-and-test.ps1 first (refusing to fabricate a pack)"
    }
    $packTime = (Get-Item $PackPath).LastWriteTimeUtc
    $newest = Get-NewestSource -Roots $SourceRoots
    if ($null -ne $newest -and $newest.LastWriteTimeUtc -gt $packTime.AddSeconds(2)) {
        throw "$DisplayName publish at $($packTime.ToString('s')) is older than source $($newest.FullName) at $($newest.LastWriteTimeUtc.ToString('s')); run build-and-test.ps1 first (refusing stale numbers)"
    }
    return [pscustomobject]@{ Path = $PackPath; LastWrite = $packTime; NewestSource = $newest; Sha256 = (Get-FileHash -Algorithm SHA256 $PackPath).Hash.ToLowerInvariant() }
}

$extensionSources = @(
    (Join-Path $root 'extensions\src'),
    (Join-Path $root 'extensions\samples\ScriptsCategoriesDemo'),
    (Join-Path $root 'extensions\samples\Pack.ScriptsCategories')
)
$scriptPack = Assert-PackFresh -PackPath $packScriptsCategories -DisplayName 'Pack.ScriptsCategories' -SourceRoots $extensionSources
$framePack = $null
if (Test-Path $packFrameOnly) {
    $framePack = [pscustomobject]@{ Path = $packFrameOnly; LastWrite = (Get-Item $packFrameOnly).LastWriteTimeUtc; Sha256 = (Get-FileHash -Algorithm SHA256 $packFrameOnly).Hash.ToLowerInvariant() }
}
$permissivePack = $null
if (Test-Path $packPermissive) {
    $permissivePack = [pscustomobject]@{ Path = $packPermissive; LastWrite = (Get-Item $packPermissive).LastWriteTimeUtc; Sha256 = (Get-FileHash -Algorithm SHA256 $packPermissive).Hash.ToLowerInvariant() }
}

$cargo = Get-Command cargo -ErrorAction SilentlyContinue
if ($null -eq $cargo) { throw 'cargo not found on PATH (expected %USERPROFILE%\.cargo\bin\cargo.exe)' }

# Resolve the Cargo target directory the same way Cargo does for this script:
# an explicit CARGO_TARGET_DIR wins (relative paths are relative to Oreo),
# otherwise the workspace-local target\release is used.
$targetDir = $env:CARGO_TARGET_DIR
if ([string]::IsNullOrWhiteSpace($targetDir)) {
    $targetDir = Join-Path $oreo 'target'
} elseif (-not [System.IO.Path]::IsPathRooted($targetDir)) {
    $targetDir = Join-Path $oreo $targetDir
}
$exePath = Join-Path $targetDir 'release\ext-perf.exe'
$buildLog = Join-Path $artifacts 'build.log'

$envKeys = @(
    'OREO_ANIM_PERF_CASE','OREO_ANIM_PERF_FAMILY','OREO_ANIM_PERF_MODE','OREO_ANIM_PERF_PACK','OREO_ANIM_PERF_LABEL',
    'OREO_ANIM_PERF_N','OREO_ANIM_PERF_PCT','OREO_ANIM_PERF_WARMUP','OREO_ANIM_PERF_TICKS','OREO_ANIM_PERF_ROUNDS',
    'OREO_NATIVE_EXTENSIONS','OREO_NATIVE_EXTENSIONS_MANIFEST','OREO_NATIVE_EXTENSIONS_MODS_DIR',
    'OREO_EXT_TEST_BENCH','OREO_EXT_TEST_BENCH_LABEL','OREO_EXT_TEST_SCRIPT_CATEGORIES','OREO_EXT_BACKEND'
)
foreach ($k in $envKeys) { Remove-Item "Env:$k" -ErrorAction SilentlyContinue }
Get-ChildItem -Path $logDir -Filter '*.log' -File -ErrorAction SilentlyContinue | Remove-Item -ErrorAction SilentlyContinue

if (-not $SkipBuild) {
    $cargoArgs = @('build','--release','--features','perf-probe','-p','vera20k-core','--bin','ext-perf','--offline')
    Write-Host "[build] cargo $($cargoArgs -join ' ')"
    $buildOut = @()
    $buildCode = -1
    Push-Location $oreo
    $previousEap = $ErrorActionPreference
    try {
        $ErrorActionPreference = 'Continue'
        $buildOut = @(& cargo @cargoArgs 2>&1)
        $buildCode = $LASTEXITCODE
    } finally {
        $ErrorActionPreference = $previousEap
        Pop-Location
    }
    $buildText = @($buildOut | ForEach-Object { $_.ToString() })
    $buildText | Set-Content -Path $buildLog -Encoding UTF8
    $buildText | ForEach-Object { Write-Host $_ }
    if ($buildCode -ne 0 -or -not (Test-Path $exePath)) {
        throw "ext-perf release build failed (exit $buildCode, exe '$exePath' exists=$(Test-Path $exePath)); see $buildLog"
    }
} elseif (-not (Test-Path $exePath)) {
    throw "-SkipBuild requested but '$exePath' does not exist; run without -SkipBuild once"
}
$exeInfo = Get-Item $exePath
$exeSha = (Get-FileHash -Algorithm SHA256 $exePath).Hash.ToLowerInvariant()
Write-Host "[exe] $exePath built=$($exeInfo.LastWriteTime.ToString('s')) sha256=$exeSha"

function ConvertFrom-PerfLine {
    param([string]$Line)
    $map = @{}
    $text = $Line -replace '^anim_perf:\s*', ''
    foreach ($token in ($text -split '\s+')) {
        if ($token -match '^([A-Za-z0-9_]+)=(.*)$') {
            $map[$Matches[1]] = $Matches[2]
        }
    }
    return $map
}

function Get-Field {
    param([hashtable]$Map, [string]$Key, [string]$Default = 'na')
    if ($Map.ContainsKey($Key)) { return [string]$Map[$Key] }
    return $Default
}

$script:results = New-Object System.Collections.Generic.List[object]

function Invoke-ProbeCase {
    param([string]$Name, [hashtable]$EnvVars)
    if ($OnlyNamePattern -ne '' -and ($Name -notmatch $OnlyNamePattern)) { return }
    foreach ($k in $envKeys) { Remove-Item "Env:$k" -ErrorAction SilentlyContinue }
    foreach ($k in $EnvVars.Keys) { Set-Item -Path "Env:$k" -Value ([string]$EnvVars[$k]) }
    $logPath = Join-Path $logDir (($Name -replace '[^A-Za-z0-9_.-]', '_') + '.log')
    $out = @()
    $code = -1
    Push-Location $packageDir
    $previousEap = $ErrorActionPreference
    try {
        # Windows PowerShell 5.1 turns native stderr lines into ErrorRecords
        # under 2>&1; keep them as data instead of terminating on a warning.
        $ErrorActionPreference = 'Continue'
        # Same cwd as a Cargo-run unit test of vera20k-core (the manifest dir).
        $out = @(& $exePath 2>&1)
        $code = $LASTEXITCODE
    } finally {
        $ErrorActionPreference = $previousEap
        Pop-Location
        foreach ($k in $envKeys) { Remove-Item "Env:$k" -ErrorAction SilentlyContinue }
    }
    $outText = @($out | ForEach-Object { $_.ToString() })
    $outText | Set-Content -Path $logPath -Encoding UTF8
    $lines = @($outText | Where-Object { $_ -match '^anim_perf:' })
    if ($code -ne 0 -or $lines.Count -ne 1) {
        Write-Host "--- FAILED case=$Name exit=$code anim_perf_lines=$($lines.Count) log=$logPath ---"
        $outText | Select-Object -Last 30 | ForEach-Object { Write-Host $_ }
        throw "probe case failed: $Name (exit $code, result lines $($lines.Count))"
    }
    $line = $lines[0]
    $fields = ConvertFrom-PerfLine -Line $line
    $fields['case'] = $Name
    $fields['log'] = $logPath
    $script:results.Add([pscustomobject]@{ Name = $Name; Fields = $fields; Line = $line })
    Write-Host "[ok] $Name :: $line"
}

$familySet = @($Families | ForEach-Object { $_ -split ',' } | ForEach-Object { $_.Trim().ToLowerInvariant() } | Where-Object { $_ -ne '' })

if ($familySet -contains 'anim') {
    foreach ($n in @(0, 100, 1000)) {
        Invoke-ProbeCase -Name "anim-none-n$n" -EnvVars @{
            OREO_ANIM_PERF_CASE = "anim-none-n$n"; OREO_ANIM_PERF_FAMILY = 'anim'; OREO_ANIM_PERF_MODE = 'none';
            OREO_ANIM_PERF_LABEL = "anim-none-n$n"; OREO_ANIM_PERF_N = "$n"; OREO_ANIM_PERF_PCT = '0';
            OREO_ANIM_PERF_WARMUP = "$Warmup"; OREO_ANIM_PERF_TICKS = "$Ticks"; OREO_ANIM_PERF_ROUNDS = "$Rounds"
        }
    }
    foreach ($n in @(0, 100, 1000)) {
        foreach ($pct in @(0, 10, 50, 100)) {
            if ($n -eq 0 -and $pct -ne 0) { continue }
            $name = "anim-scripts-n$n-p$pct"
            Invoke-ProbeCase -Name $name -EnvVars @{
                OREO_ANIM_PERF_CASE = $name; OREO_ANIM_PERF_FAMILY = 'anim'; OREO_ANIM_PERF_MODE = 'scripts';
                OREO_ANIM_PERF_PACK = $scriptPack.Path; OREO_ANIM_PERF_LABEL = $name; OREO_ANIM_PERF_N = "$n"; OREO_ANIM_PERF_PCT = "$pct";
                OREO_ANIM_PERF_WARMUP = "$Warmup"; OREO_ANIM_PERF_TICKS = "$Ticks"; OREO_ANIM_PERF_ROUNDS = "$Rounds"
            }
        }
    }
    foreach ($n in @(100, 1000)) {
        $name = "anim-naive-n$n"
        Invoke-ProbeCase -Name $name -EnvVars @{
            OREO_ANIM_PERF_CASE = $name; OREO_ANIM_PERF_FAMILY = 'anim'; OREO_ANIM_PERF_MODE = 'naive';
            OREO_ANIM_PERF_PACK = $scriptPack.Path; OREO_ANIM_PERF_LABEL = $name; OREO_ANIM_PERF_N = "$n"; OREO_ANIM_PERF_PCT = '0';
            OREO_ANIM_PERF_WARMUP = "$Warmup"; OREO_ANIM_PERF_TICKS = "$Ticks"; OREO_ANIM_PERF_ROUNDS = "$Rounds"
        }
    }
}

if ($familySet -contains 'bullet') {
    foreach ($n in @(0, 100, 1000)) {
        $name = "bullet-none-n$n"
        Invoke-ProbeCase -Name $name -EnvVars @{
            OREO_ANIM_PERF_CASE = $name; OREO_ANIM_PERF_FAMILY = 'bullet'; OREO_ANIM_PERF_MODE = 'none';
            OREO_ANIM_PERF_LABEL = $name; OREO_ANIM_PERF_N = "$n"; OREO_ANIM_PERF_PCT = '0';
            OREO_ANIM_PERF_WARMUP = "$Warmup"; OREO_ANIM_PERF_TICKS = "$Ticks"; OREO_ANIM_PERF_ROUNDS = "$Rounds"
        }
    }
    foreach ($n in @(0, 100, 1000)) {
        foreach ($pct in @(0, 10, 50, 100)) {
            if ($n -eq 0 -and $pct -ne 0) { continue }
            $name = "bullet-scripts-n$n-p$pct"
            Invoke-ProbeCase -Name $name -EnvVars @{
                OREO_ANIM_PERF_CASE = $name; OREO_ANIM_PERF_FAMILY = 'bullet'; OREO_ANIM_PERF_MODE = 'scripts';
                OREO_ANIM_PERF_PACK = $scriptPack.Path; OREO_ANIM_PERF_LABEL = $name; OREO_ANIM_PERF_N = "$n"; OREO_ANIM_PERF_PCT = "$pct";
                OREO_ANIM_PERF_WARMUP = "$Warmup"; OREO_ANIM_PERF_TICKS = "$Ticks"; OREO_ANIM_PERF_ROUNDS = "$Rounds"
            }
        }
    }
    foreach ($n in @(100, 1000)) {
        $name = "bullet-naive-n$n"
        Invoke-ProbeCase -Name $name -EnvVars @{
            OREO_ANIM_PERF_CASE = $name; OREO_ANIM_PERF_FAMILY = 'bullet'; OREO_ANIM_PERF_MODE = 'naive';
            OREO_ANIM_PERF_PACK = $scriptPack.Path; OREO_ANIM_PERF_LABEL = $name; OREO_ANIM_PERF_N = "$n"; OREO_ANIM_PERF_PCT = '0';
            OREO_ANIM_PERF_WARMUP = "$Warmup"; OREO_ANIM_PERF_TICKS = "$Ticks"; OREO_ANIM_PERF_ROUNDS = "$Rounds"
        }
    }
    # Optional existing permissive Pack.Projectile comparison is intentionally
    # not in the default matrix: its component-only OEX1 state has no
    # auto-host trailer, which the probe's state parser expects. See REPORT.md
    # (the naive test-local dispatch baseline covers accept-all for Bullet).
}

if ($familySet -contains 'churn') {
    foreach ($mode in @('none', 'scripts')) {
        $name = "churn-$mode-b$ChurnBirths"
        $vars = @{
            OREO_ANIM_PERF_CASE = $name; OREO_ANIM_PERF_FAMILY = 'churn'; OREO_ANIM_PERF_MODE = $mode;
            OREO_ANIM_PERF_LABEL = $name; OREO_ANIM_PERF_N = "$ChurnBirths";
            OREO_ANIM_PERF_WARMUP = "$ChurnWarmup"; OREO_ANIM_PERF_TICKS = "$ChurnTicks"
        }
        if ($mode -eq 'scripts') { $vars['OREO_ANIM_PERF_PACK'] = $scriptPack.Path }
        Invoke-ProbeCase -Name $name -EnvVars $vars
    }
}

if ($familySet -contains 'tanks') {
    $tankCases = @(
        @{ Name = 'tanks-none'; Mode = 'none'; Pack = $null },
        @{ Name = 'tanks-frameonly'; Mode = 'frameonly'; Pack = $framePack },
        @{ Name = 'tanks-scripts-categories'; Mode = 'scripts'; Pack = $scriptPack }
    )
    foreach ($tc in $tankCases) {
        if ($null -eq $tc.Pack -and $tc.Mode -ne 'none') { Write-Host "[skip] $($tc.Name): optional pack not available"; continue }
        $vars = @{
            OREO_ANIM_PERF_CASE = $tc.Name; OREO_ANIM_PERF_FAMILY = 'tanks'; OREO_ANIM_PERF_MODE = $tc.Mode;
            OREO_ANIM_PERF_LABEL = $tc.Name; OREO_ANIM_PERF_N = '48';
            OREO_ANIM_PERF_WARMUP = "$TankWarmup"; OREO_ANIM_PERF_TICKS = "$TankTicks"; OREO_ANIM_PERF_ROUNDS = "$TankRounds"
        }
        if ($null -ne $tc.Pack) { $vars['OREO_ANIM_PERF_PACK'] = $tc.Pack.Path }
        Invoke-ProbeCase -Name $tc.Name -EnvVars $vars
    }
}

$stamp = (Get-Date).ToString('yyyy-MM-dd HH:mm:ss zzz')
$headerLines = @(
    "=== ANIM/BULLET SCRIPTS= GATING BENCHMARK (Round 58, standalone release ext-perf binary) ===",
    "time=$stamp",
    "runner=ext-perf feature=perf-probe exe=$exePath built=$($exeInfo.LastWriteTime.ToString('s')) sha256=$exeSha build_log=$buildLog",
    "cargo_target_dir=$targetDir cargo_profile=release cwd=Oreo\src one_process_per_cell=true",
    "warmup=$Warmup ticks=$Ticks rounds=$Rounds churn_warmup=$ChurnWarmup churn_ticks=$ChurnTicks churn_births=$ChurnBirths tank_warmup=$TankWarmup tank_ticks=$TankTicks tank_rounds=$TankRounds",
    "pack.scripts_categories=$($scriptPack.Path) mtime=$($scriptPack.LastWrite.ToString('s')) sha256=$($scriptPack.Sha256)",
    "pack.scripts_categories.newest_source=$($scriptPack.NewestSource.FullName) mtime=$($scriptPack.NewestSource.LastWriteTimeUtc.ToString('s'))",
    "pack.frame_only=$($framePack.Path) sha256=$($framePack.Sha256)",
    "pack.projectile_permissive=not-run (optional accept-all pack comparison omitted; see REPORT.md)",
    "cores=$([Environment]::ProcessorCount) os=$([Environment]::OSVersion.VersionString)"
)

$rows = @()
foreach ($r in $script:results) {
    $f = $r.Fields
    $nDisplay = Get-Field $f 'n'
    if ($f.ContainsKey('births')) { $nDisplay = $f['births'] + '/tick' }
    $attach = (Get-Field $f 'attached_anim') + '/' + (Get-Field $f 'attached_bullet')
    $updates = Get-Field $f 'updates_observed'
    if ($f.ContainsKey('updates')) { $updates = $f['updates'] }
    $rows += [pscustomobject]@{
        case = $r.Name
        family = Get-Field $f 'family'
        mode = Get-Field $f 'mode'
        n = $nDisplay
        pct = Get-Field $f 'scripted_pct'
        min_round_ms = Get-Field $f 'min_ms'
        median_round_ms = Get-Field $f 'median_ms'
        max_round_ms = Get-Field $f 'max_ms'
        ms_per_tick = Get-Field $f 'ms_per_tick'
        us_per_obj_tick = Get-Field $f 'us_per_obj_tick'
        attached_anim_bullet = $attach
        updates_observed = $updates
        credits_delta = Get-Field $f 'credits_delta'
        live_or_peak = if ($f.ContainsKey('live_end')) { Get-Field $f 'live_end' } else { Get-Field $f 'peak_live' }
        loaded = Get-Field $f 'loaded'
    }
}

$rawLines = @($script:results | ForEach-Object { $_.Line })
$rawLines | Set-Content -Path (Join-Path $artifacts 'parsed-results.txt') -Encoding UTF8
$rows | Export-Csv -Path (Join-Path $artifacts 'parsed-results.csv') -NoTypeInformation -Encoding UTF8
$headerLines | Set-Content -Path (Join-Path $artifacts 'run-header.txt') -Encoding UTF8

$headerLines | ForEach-Object { Write-Host $_ }
Write-Host ''
Write-Host '=== PARSED TABLE ==='
$columns = @('case','family','mode','n','pct','min_round_ms','median_round_ms','max_round_ms','ms_per_tick','us_per_obj_tick','attached_anim_bullet','updates_observed','credits_delta','live_or_peak','loaded')
$widths = @{}
foreach ($c in $columns) { $widths[$c] = $c.Length }
foreach ($r in $rows) { foreach ($c in $columns) { $v = [string]$r.$c; if ($v.Length -gt $widths[$c]) { $widths[$c] = $v.Length } } }
$format = (($columns | ForEach-Object { '{0,-' + ($widths[$_] + 2) + '}' }) -join '')
Write-Host ($format -f $columns)
foreach ($r in $rows) {
    $values = @()
    foreach ($c in $columns) { $values += [string]$r.$c }
    Write-Host ($format -f $values)
}
Write-Host ''
Write-Host '=== RAW RESULT LINES ==='
$rawLines | ForEach-Object { Write-Host $_ }
Write-Host "=== ANIM/BULLET SCRIPTS= GATING BENCHMARK COMPLETED ($($rows.Count) cases) ==="

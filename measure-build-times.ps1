# Round 58/59/60 compile-time measurement and snapshot recorder (PowerShell 5.1+).
#
# Records what was actually measured and what is historical evidence:
#   baseline.json    - before-change reference timings from preserved Round 54/57 logs
#   post-change.json - Round 58 ext-perf build/incremental rebuild, checks, and any
#                      later measurements whose logs exist in the artifacts directory
# and prints a compact status table. Nothing is invented: a missing log is
# reported as "not-measured-this-round".
#
# Default mode is Record: it runs NO cargo commands and only reads logs. This is
# safe on a shared worktree and takes under a second.
#
# Measure mode (explicit opt-in; every switch runs one real cargo command):
#   -ExtPerfBuild        cargo build --release --features perf-probe -p vera20k-core --bin ext-perf --offline
#   -ExtPerfIncremental  touch only Oreo\src\sim\ext_native_perf_probe.rs, then rebuild ext-perf
#   -CoreCheck           cargo check -p vera20k-core --lib --tests --offline
#   -DevCoreTestRebuild  touch only Oreo\src\sim\ext_native.rs, then
#                        cargo test -p vera20k-core --lib --no-run --offline
#                        (Round 59: dev/test profile, warm shared target, expensive)
#   -ExtNativeHostContractBuild
#                        cargo test -p vera20k-core --test ext_native_host_contract
#                        --features test-support --no-run --offline
#                        (Round 60: first build of the extracted integration target)
#   -ExtNativeHostContractIncremental
#                        touch only Oreo\src\tests\ext_native_host_contract.rs, then
#                        rebuild that integration target (expected: seconds; does
#                        not rebuild the monolithic --lib test unit)
#   -ExtNativeTestSupportRebuild
#                        touch only Oreo\src\sim\ext_native_test_support.rs, then
#                        rebuild the integration target (rebuilds the library
#                        with test-support + relinks the small target, still not
#                        the monolithic --lib test unit)
#   -CoreTestRebuild     touch only Oreo\src\sim\ext_native.rs, then
#                        cargo test --release -p vera20k-core --lib --no-run --offline
#                        (EXPENSIVE: the old monolithic release test build, ~16-18 min)
#   -ExtE2eIncremental   touch only Oreo\src\bin\ext-e2e.rs, then
#                        cargo build -p vera20k-core --bin ext-e2e --offline
#   -ClientCheck         cargo check --bin vera20k --offline
#   -ClientBuild         cargo build --bin vera20k --offline
#
# Examples:
#   & 'I:\vera\measure-build-times.ps1'
#   & 'I:\vera\measure-build-times.ps1' -Mode Measure -ExtPerfIncremental -CoreCheck
#   & 'I:\vera\measure-build-times.ps1' -Mode Measure -CoreTestRebuild -ExtE2eIncremental
#   & 'I:\vera\measure-build-times.ps1' -Round 59 -ArtifactsDir artifacts\build-opt2-r59
#   & 'I:\vera\measure-build-times.ps1' -Round 59 -Mode Measure -DevCoreTestRebuild
#   & 'I:\vera\measure-build-times.ps1' -Round 60
#   & 'I:\vera\measure-build-times.ps1' -Round 60 -Mode Measure -ExtNativeHostContractIncremental
#
# Round 59 note: `-Round 59` defaults to artifacts\build-opt2-r59 and records
# the dev/test `--lib` rebuild. On the shared i5-9600KF host the warm baseline
# took 13m35s wall even with the incremental session warm; the `debug = 0`
# profile trial was interrupted at 18m55s still compiling and reverted.
#
# Round 60 note: `-Round 60` defaults to artifacts\build-split-r60. The first
# slice of the ext_native test split moved four pure host-contract tests into
# the `ext_native_host_contract` integration target. Baseline remains the
# Round 59 monolithic `--lib` rebuild (13m35s); Round 60 measures the new
# target's first build and its incremental rebuilds. `-DevCoreTestRebuild` can
# still be used with `-Round 60` for a post-split monolithic measurement.
#
# Shared-worktree / agent-parallelism notes:
#   * The default matrix must stay out of the monolithic `--lib` test harness:
#     `ext-perf` builds the core library plus one small binary with the additive
#     `perf-probe` feature; ordinary builds and `cargo test` do not compile it.
#   * For an independent, long-running cargo job set a private absolute target:
#       $env:CARGO_TARGET_DIR = 'I:\vera\artifacts\build-opt-r58\target-<agent>'
#     It avoids waiting on Oreo\target's lock, but pays for its own dependency
#     build and disk use. Do not set it globally for normal work; shared target
#     reuse is faster for short sequential checks. bench-anim-scripts.ps1 honors
#     CARGO_TARGET_DIR when locating/executing ext-perf.exe.
#   * NEVER run `cargo clean -p vera20k` (or a broad clean) in the shared target:
#     Round 57 showed it removed the shared dependency artifacts (~3.2 GiB / 607
#     files), forcing every agent to rebuild from cold. Clean only a private
#     target, and never hold the shared lock while doing unrelated work.
#   * Batch edits before compiling. Use `cargo check` for compile-only feedback,
#     and avoid scheduling full release test builds in parallel with the client.
#   * Future step (not implemented here): gate the heaviest env-gated regression
#     tests with #[ignore] so ordinary runs skip them without changing test count
#     of active regressions; keep explicit opt-in coverage in CI/test-engine.
#
[CmdletBinding()]
param(
    [ValidateSet('Record','Measure')]
    [string]$Mode = 'Record',
    [int]$Round = 58,
    [string]$ArtifactsDir = '',
    [switch]$ExtPerfBuild,
    [switch]$ExtPerfIncremental,
    [switch]$CoreCheck,
    [switch]$DevCoreTestRebuild,
    [switch]$ExtNativeHostContractBuild,
    [switch]$ExtNativeHostContractIncremental,
    [switch]$ExtNativeTestSupportRebuild,
    [switch]$CoreTestRebuild,
    [switch]$ExtE2eIncremental,
    [switch]$ClientCheck,
    [switch]$ClientBuild,
    [switch]$RefreshBaseline
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$oreo = Join-Path $root 'Oreo'
$packageDir = Join-Path $oreo 'src'
if ([string]::IsNullOrWhiteSpace($ArtifactsDir)) {
    $artifacts = if ($Round -eq 60) {
        Join-Path $root 'artifacts\build-split-r60'
    } elseif ($Round -eq 59) {
        Join-Path $root 'artifacts\build-opt2-r59'
    } else {
        Join-Path $root 'artifacts\build-opt-r58'
    }
} elseif ([System.IO.Path]::IsPathRooted($ArtifactsDir)) {
    $artifacts = $ArtifactsDir
} else {
    $artifacts = Join-Path $root $ArtifactsDir
}
New-Item -ItemType Directory -Force -Path $artifacts | Out-Null
$env:Path = "$env:USERPROFILE\.cargo\bin;$env:Path"

function ConvertFrom-CargoDuration {
    param([string]$Text)
    $value = $Text.Trim()
    if ($value -match '^(?:(\d+)h\s*)?(?:(\d+)m\s*)?(?:(\d+(?:\.\d+)?)s)?$') {
        $seconds = 0.0
        if ($Matches[1]) { $seconds += [double]$Matches[1] * 3600 }
        if ($Matches[2]) { $seconds += [double]$Matches[2] * 60 }
        if ($Matches[3]) { $seconds += [double]$Matches[3] }
        return [math]::Round($seconds, 3)
    }
    if ($value -match '^(\d+(?:\.\d+)?)ms$') { return [math]::Round([double]$Matches[1] / 1000.0, 3) }
    return $null
}

function Get-RelativeArtifactPath {
    param([string]$Path)
    $full = [System.IO.Path]::GetFullPath($Path)
    $rootFull = [System.IO.Path]::GetFullPath($root)
    if ($full.StartsWith($rootFull, [System.StringComparison]::OrdinalIgnoreCase)) {
        return ($full.Substring($rootFull.Length).TrimStart('\') -replace '\\','/')
    }
    return $full
}

function Read-CargoLog {
    param([string]$Path)
    $result = [ordered]@{
        exists = $false; finished_in = $null; cargo_seconds = $null; profile = $null
        exit_code = $null; wall_seconds = $null; started_local = $null; ended_local = $null
        executable = $null; error_count = 0
    }
    if (-not (Test-Path -LiteralPath $Path)) { return [pscustomobject]$result }
    $result.exists = $true
    $lines = @(Get-Content -LiteralPath $Path -ErrorAction Stop)
    foreach ($line in $lines) {
        if ($line -match '^started_local=(\S+)') { $result.started_local = $Matches[1] }
        if ($line -match '^ended_local=(\S+)') { $result.ended_local = $Matches[1] }
        if ($line -match '(?:^|\s)wall_seconds=([0-9.]+)') { $result.wall_seconds = [double]$Matches[1] }
        if ($line -match '(?:^|\s)exit=(-?\d+)') { $result.exit_code = [int]$Matches[1] }
        if ($line -match '^\s*Finished\s+`?([^`]+?)`?\s+profile.*\sin\s+((?:\d+h\s*)?(?:\d+m\s*)?\d+(?:\.\d+)?(?:ms|s))\s*$') {
            $result.profile = $Matches[1].Trim()
            $result.finished_in = $Matches[2].Trim()
            $result.cargo_seconds = ConvertFrom-CargoDuration -Text $Matches[2]
        }
        if ($line -match '^\s*Executable\s+(.+)$') { $result.executable = $Matches[1].Trim() }
    }
    $result.error_count = @($lines | Where-Object { $_ -match '^error(?:\[|:)' }).Count
    return [pscustomobject]$result
}

function New-Measurement {
    param(
        [string]$Id, [string]$Label, [string]$EvidencePath, [string]$Command,
        [string]$Kind, [string]$Note = '', [string]$Status = ''
    )
    $logPath = Join-Path $artifacts $EvidencePath
    $log = Read-CargoLog -Path $logPath
    if (-not $log.exists) {
        $m = [ordered]@{
            id = $Id; label = $Label; status = 'not-measured-this-round'; kind = $Kind
            command = $Command; evidence_log = (Get-RelativeArtifactPath $logPath); note = $Note
        }
        return $m
    }
    $ok = ($log.finished_in -ne $null -and $log.error_count -eq 0 -and ($null -eq $log.exit_code -or $log.exit_code -eq 0))
    $state = if ($Status -ne '') { $Status } elseif ($ok) { 'measured-pass' } else { 'measured-FAIL' }
    $m = [ordered]@{
        id = $Id; label = $Label; status = $state; kind = $Kind
        command = $Command
        evidence_log = (Get-RelativeArtifactPath $logPath)
        cargo_finished_in = $log.finished_in
        cargo_seconds = $log.cargo_seconds
        wall_seconds = $log.wall_seconds
        exit_code = $log.exit_code
        cargo_profile = $log.profile
        started_local = $log.started_local
        ended_local = $log.ended_local
        executable = $log.executable
        error_count = $log.error_count
        note = $Note
    }
    return $m
}

function New-BaselineSnapshot {

    if ($Round -eq 60) {
        return [ordered]@{
            schema = 1; round = 60; kind = 'baseline'; captured_at = (Get-Date).ToString('o')
            environment = [ordered]@{
                workspace = $root; host = $env:COMPUTERNAME; processor_count = [Environment]::ProcessorCount
                os = [Environment]::OSVersion.VersionString
                cargo = (& cargo --version 2>&1 | Out-String).Trim()
                rustc = (& rustc --version 2>&1 | Out-String).Trim()
            }
            context = 'Round 60 before-change reference. The measured baseline is the Round 59 monolithic `--lib` test-unit rebuild after touching Oreo/src/sim/ext_native.rs: touch-only rebuild took Cargo 13m35s / wall 815.6s on the loaded shared i5-9600KF host (193,400,320-byte exe + 701,501,440-byte PDB). Round 60 did not rerun that build as a before-change measurement; the Round 59 log is preserved under artifacts/build-opt2-r59.'
            measurements = [ordered]@{
                'dev-core-lib-test-rebuild' = (New-Measurement -Id 'dev-core-lib-test-rebuild' -Label 'Core --lib test target rebuild after touching ext_native.rs (Round 59 baseline, before the Round 60 split)' -EvidencePath '..\build-opt2-r59\baseline-touch-ext_native-test-rebuild.log' -Command 'touch Oreo\src\sim\ext_native.rs; cargo test -p vera20k-core --lib --no-run --offline' -Kind 'historical-baseline' -Status 'historical-baseline' -Note 'Round 59 warm shared target, single run on loaded host (external apps ~89% load); Cargo Finished 13m35s, wrapper wall 815.6s, exit 0. Artifacts: 193,400,320-byte exe + 701,501,440-byte PDB. Not a clean-machine timing and not rerun in Round 60.')
            }
        }
    }

    if ($Round -eq 59) {
        return [ordered]@{
            schema = 1; round = 59; kind = 'baseline'; captured_at = (Get-Date).ToString('o')
            environment = [ordered]@{
                workspace = $root; host = $env:COMPUTERNAME; processor_count = [Environment]::ProcessorCount
                os = [Environment]::OSVersion.VersionString
                cargo = (& cargo --version 2>&1 | Out-String).Trim()
                rustc = (& rustc --version 2>&1 | Out-String).Trim()
            }
            context = 'Round 59 before-change measurement of the current test profile ([profile.test] opt-level=0 inheriting dev opt-level=1 deps and line-tables-only debug, incremental). Run after touching only Oreo/src/sim/ext_native.rs on a warm shared target; the huge test crate still rebuilt its monolithic unit and linked a 193.4 MB exe + 701.5 MB PDB.'
            measurements = [ordered]@{
                'dev-core-lib-test-rebuild' = (New-Measurement -Id 'dev-core-lib-test-rebuild' -Label 'Core --lib test target, dev/test profile, rebuild after touching ext_native.rs (Round 59 baseline)' -EvidencePath 'baseline-touch-ext_native-test-rebuild.log' -Command 'touch Oreo\src\sim\ext_native.rs; cargo test -p vera20k-core --lib --no-run --offline' -Kind 'measured-baseline' -Status 'measured-baseline' -Note 'Warm shared target, single run on loaded host (external apps ~89% load); Cargo Finished 13m35s, wrapper wall 815.6s, exit 0. Artifacts: 193,400,320-byte exe + 701,501,440-byte PDB. Not a clean-machine timing.')
            }
        }
    }

    $snapshot = [ordered]@{
        schema = 1; round = 58; kind = 'baseline'; captured_at = (Get-Date).ToString('o')
        environment = [ordered]@{
            workspace = $root; host = $env:COMPUTERNAME; processor_count = [Environment]::ProcessorCount
            os = [Environment]::OSVersion.VersionString
            cargo = (& cargo --version 2>&1 | Out-String).Trim()
            rustc = (& rustc --version 2>&1 | Out-String).Trim()
        }
        context = 'Before-change evidence from preserved logs. Not re-run in Round 58: the shared Oreo/target release and debug caches had their deps/.fingerprint artifacts removed by Round 57 cleanup, so a fresh old-style release test rebuild is an expensive 16-18 minute build reserved for the lead/final validation.'
        measurements = [ordered]@{
            'release-core-lib-test-full' = (New-Measurement -Id 'release-core-lib-test-full' -Label 'Core --lib test target, release, full build (Round 54)' -EvidencePath '..\perf-anim-r54\release-test-build.log' -Command 'cargo test --release -p vera20k-core --lib --offline' -Kind 'historical-baseline' -Status 'historical-baseline' -Note 'Round 54 first successful release test binary build including the env-gated probe inside the monolithic harness. Cargo Finished in 17m 58s.')
            'release-core-lib-test-rebuild' = (New-Measurement -Id 'release-core-lib-test-rebuild' -Label 'Core --lib test target, release, incremental rebuild after test fixture edit (Round 54)' -EvidencePath '..\perf-anim-r54\release-test-build3.log' -Command 'cargo test --release -p vera20k-core --lib --offline' -Kind 'historical-baseline' -Status 'historical-baseline' -Note 'Round 54 final rebuild after a small fixture correction; Cargo Finished in 16m 37s. This is the comparable cost for the old workflow whenever a benchmark/test source under the lib test target changes.')
            'dev-ext-e2e-build' = (New-Measurement -Id 'dev-ext-e2e-build' -Label 'ext-e2e dev build (Round 57 log)' -EvidencePath '..\round57-ext-e2e-build.log' -Command 'cargo build -p vera20k-core --bin ext-e2e --offline (Round 57)' -Kind 'historical-baseline' -Status 'historical-baseline' -Note 'Round 57 dev-profile ext-e2e build log; Finished in 7m 25s. Concurrent agents and cache state affect wall time.')
            'dev-client-build' = (New-Measurement -Id 'dev-client-build' -Label 'Client vera20k debug build (Round 57 log)' -EvidencePath '..\port-client-r57\cargo-build-real.log' -Command 'cargo build --bin vera20k --offline' -Kind 'historical-baseline' -Status 'historical-baseline' -Note 'Round 57 real-asset debug client build; Cargo Finished in 28m 06s. Includes shared-target cache recovery after Round 57 cleanup and concurrent builds; not a clean isolated baseline.')
            'dev-client-check' = (New-Measurement -Id 'dev-client-check' -Label 'Client vera20k debug check (Round 57 log)' -EvidencePath '..\port-client-r57\cargo-check-client-final.log' -Command 'cargo check --bin vera20k --offline' -Kind 'historical-baseline' -Status 'historical-baseline' -Note 'Round 57 final client check; Cargo Finished in 7m 15s in the shared contended target.')
        }
    }
    return $snapshot
}

function Invoke-TimedCargo {
    param(
        [string]$Id, [string]$LogName, [string[]]$CargoArgs, [string]$WorkingDir,
        [string]$TouchPath = ''
    )
    if ($TouchPath -ne '') {
        if (-not (Test-Path -LiteralPath $TouchPath)) { throw "touch target missing: $TouchPath" }
        (Get-Item -LiteralPath $TouchPath).LastWriteTime = Get-Date
    }
    $cargo = Get-Command cargo -ErrorAction Stop
    $logPath = Join-Path $artifacts $LogName
    $started = Get-Date
    $sw = [System.Diagnostics.Stopwatch]::StartNew()
    Write-Host "[measure] $Id :: cargo $($CargoArgs -join ' ')"
    Push-Location $WorkingDir
    $previousEap = $ErrorActionPreference
    try {
        $ErrorActionPreference = 'Continue'
        $out = @(& cargo @CargoArgs 2>&1)
        $code = $LASTEXITCODE
    } finally {
        $ErrorActionPreference = $previousEap
        Pop-Location
    }
    $sw.Stop()
    $ended = Get-Date
    $outLines = @($out | ForEach-Object { $_.ToString() })
    $lines = @(
        "=== Round 58 compile measurement: $Id ===",
        "started_local=$($started.ToString('o'))",
        "command=cargo $($CargoArgs -join ' ')",
        "working_directory=$WorkingDir",
        "touched=$TouchPath"
    ) + $outLines + @(
        "exit=$code wall_seconds=$([math]::Round($sw.Elapsed.TotalSeconds, 1)) ended_local=$($ended.ToString('o'))"
    )
    $lines | Set-Content -Path $logPath -Encoding UTF8
    $parsed = Read-CargoLog -Path $logPath
    $statusText = if ($code -eq 0 -and $parsed.finished_in) { 'PASS' } else { 'FAIL' }
    Write-Host "[measure] $Id :: $statusText exit=$code wall=$([math]::Round($sw.Elapsed.TotalSeconds, 1))s cargo_finished=$($parsed.finished_in)"
    return [pscustomobject]@{ Id = $Id; ExitCode = $code; LogPath = $logPath; Passed = ($statusText -eq 'PASS') }
}

$script:measured = @()
if ($Mode -eq 'Measure') {
    $failures = @()
    if ($ExtPerfBuild) {
        $r = Invoke-TimedCargo -Id 'ext-perf-build' -LogName 'release-ext-perf-build.log' -CargoArgs @('build','--release','--features','perf-probe','-p','vera20k-core','--bin','ext-perf','--offline') -WorkingDir $oreo
        $script:measured += $r; if (-not $r.Passed) { $failures += $r.Id }
    }
    if ($ExtPerfIncremental) {
        $r = Invoke-TimedCargo -Id 'ext-perf-rebuild' -LogName 'release-ext-perf-rebuild.log' -CargoArgs @('build','--release','--features','perf-probe','-p','vera20k-core','--bin','ext-perf','--offline') -WorkingDir $oreo -TouchPath (Join-Path $oreo 'src\sim\ext_native_perf_probe.rs')
        $script:measured += $r; if (-not $r.Passed) { $failures += $r.Id }
    }
    if ($CoreCheck) {
        $r = Invoke-TimedCargo -Id 'core-check' -LogName 'check-core-lib-tests.log' -CargoArgs @('check','-p','vera20k-core','--lib','--tests','--offline') -WorkingDir $oreo
        $script:measured += $r; if (-not $r.Passed) { $failures += $r.Id }
    }
    if ($DevCoreTestRebuild) {
        Write-Host '[measure] warning: -DevCoreTestRebuild rebuilds the monolithic dev/test --lib test unit; Round 59 baseline took 13m35s under load.'
        $r = Invoke-TimedCargo -Id 'dev-core-lib-test-rebuild' -LogName 'dev-core-lib-test-rebuild.log' -CargoArgs @('test','-p','vera20k-core','--lib','--no-run','--offline') -WorkingDir $oreo -TouchPath (Join-Path $oreo 'src\sim\ext_native.rs')
        $script:measured += $r; if (-not $r.Passed) { $failures += $r.Id }
    }
    if ($ExtNativeHostContractBuild) {
        $r = Invoke-TimedCargo -Id 'ext-native-host-contract-build' -LogName 'ext-native-host-contract-build.log' -CargoArgs @('test','-p','vera20k-core','--test','ext_native_host_contract','--features','test-support','--no-run','--offline') -WorkingDir $oreo
        $script:measured += $r; if (-not $r.Passed) { $failures += $r.Id }
    }
    if ($ExtNativeHostContractIncremental) {
        $r = Invoke-TimedCargo -Id 'ext-native-host-contract-incremental' -LogName 'ext-native-host-contract-incremental.log' -CargoArgs @('test','-p','vera20k-core','--test','ext_native_host_contract','--features','test-support','--no-run','--offline') -WorkingDir $oreo -TouchPath (Join-Path $oreo 'src\tests\ext_native_host_contract.rs')
        $script:measured += $r; if (-not $r.Passed) { $failures += $r.Id }
    }
    if ($ExtNativeTestSupportRebuild) {
        $r = Invoke-TimedCargo -Id 'ext-native-test-support-rebuild' -LogName 'ext-native-test-support-rebuild.log' -CargoArgs @('test','-p','vera20k-core','--test','ext_native_host_contract','--features','test-support','--no-run','--offline') -WorkingDir $oreo -TouchPath (Join-Path $oreo 'src\sim\ext_native_test_support.rs')
        $script:measured += $r; if (-not $r.Passed) { $failures += $r.Id }
    }
    if ($CoreTestRebuild) {
        Write-Host '[measure] warning: -CoreTestRebuild runs the old monolithic release lib test target; expect ~16-18 minutes when cold.'
        $r = Invoke-TimedCargo -Id 'core-test-rebuild' -LogName 'release-core-lib-test-rebuild.log' -CargoArgs @('test','--release','-p','vera20k-core','--lib','--no-run','--offline') -WorkingDir $oreo -TouchPath (Join-Path $oreo 'src\sim\ext_native.rs')
        $script:measured += $r; if (-not $r.Passed) { $failures += $r.Id }
    }
    if ($ExtE2eIncremental) {
        $r = Invoke-TimedCargo -Id 'ext-e2e-rebuild' -LogName 'dev-ext-e2e-incremental.log' -CargoArgs @('build','-p','vera20k-core','--bin','ext-e2e','--offline') -WorkingDir $oreo -TouchPath (Join-Path $oreo 'src\bin\ext-e2e.rs')
        $script:measured += $r; if (-not $r.Passed) { $failures += $r.Id }
    }
    if ($ClientCheck) {
        $r = Invoke-TimedCargo -Id 'client-check' -LogName 'dev-client-check.log' -CargoArgs @('check','--bin','vera20k','--offline') -WorkingDir $oreo
        $script:measured += $r; if (-not $r.Passed) { $failures += $r.Id }
    }
    if ($ClientBuild) {
        $r = Invoke-TimedCargo -Id 'client-build' -LogName 'dev-client-build.log' -CargoArgs @('build','--bin','vera20k','--offline') -WorkingDir $oreo
        $script:measured += $r; if (-not $r.Passed) { $failures += $r.Id }
    }
} else {
    $failures = @()
}

$baselinePath = Join-Path $artifacts 'baseline.json'
if ($RefreshBaseline -or -not (Test-Path -LiteralPath $baselinePath)) {
    $baseline = New-BaselineSnapshot
    $baseline | ConvertTo-Json -Depth 10 | Set-Content -Path $baselinePath -Encoding UTF8
}

if ($Round -eq 60) {
    $post = [ordered]@{
        schema = 1; round = 60; kind = 'post-change'; captured_at = (Get-Date).ToString('o')
        environment = [ordered]@{
            workspace = $root; host = $env:COMPUTERNAME; processor_count = [Environment]::ProcessorCount
            os = [Environment]::OSVersion.VersionString
            cargo_target_dir = if ([string]::IsNullOrWhiteSpace($env:CARGO_TARGET_DIR)) { 'Oreo\target (shared)' } else { $env:CARGO_TARGET_DIR }
        }
        note = 'Round 60 split slice 1: four pure ext_native Host-contract tests moved to the explicit `ext_native_host_contract` integration target behind the `test-support` facade. Only logs actually present in this artifacts directory are measured; missing logs are reported as not-measured-this-round. Wall times are observed on the shared loaded host, not clean-machine constants.'
        measurements = [ordered]@{
            'ext-native-host-contract-build' = (New-Measurement -Id 'ext-native-host-contract-build' -Label 'New ext_native_host_contract integration target first build (Round 60)' -EvidencePath 'ext-native-host-contract-build.log' -Command 'cargo test -p vera20k-core --test ext_native_host_contract --features test-support --no-run --offline' -Kind 'post-change' -Note 'First build of the extracted target on the shared target: compiles the core library with `test-support` if that variant is cold, the small integration test crate, and links its exe/PDB - never the monolithic `--lib` test unit. Optional; only recorded if the log exists.')
            'ext-native-host-contract-incremental' = (New-Measurement -Id 'ext-native-host-contract-incremental' -Label 'ext_native_host_contract incremental rebuild after touching only tests/ext_native_host_contract.rs' -EvidencePath 'ext-native-host-contract-incremental.log' -Command 'touch Oreo\src\tests\ext_native_host_contract.rs; cargo test -p vera20k-core --test ext_native_host_contract --features test-support --no-run --offline' -Kind 'post-change' -Note 'The intended hot edit: changing a moved host-contract test rebuilds only the small integration target (plus relink); the core library and monolithic `--lib` test unit are untouched. Optional; only recorded if the log exists.')
            'ext-native-test-support-rebuild' = (New-Measurement -Id 'ext-native-test-support-rebuild' -Label 'ext_native_host_contract rebuild after touching only sim/ext_native_test_support.rs' -EvidencePath 'ext-native-test-support-rebuild.log' -Command 'touch Oreo\src\sim\ext_native_test_support.rs; cargo test -p vera20k-core --test ext_native_host_contract --features test-support --no-run --offline' -Kind 'post-change' -Note 'Facade edits belong to the library, so this rebuilds the core library with `test-support` and relinks the small target; it still does not compile the `#[test]` harness of the monolithic `--lib` target. Optional; only recorded if the log exists.')
            'dev-core-lib-test-rebuild-after-split' = (New-Measurement -Id 'dev-core-lib-test-rebuild-after-split' -Label 'Core --lib test target rebuild after touching ext_native.rs (Round 60, after split slice 1)' -EvidencePath 'dev-core-lib-test-rebuild.log' -Command 'touch Oreo\src\sim\ext_native.rs; cargo test -p vera20k-core --lib --no-run --offline' -Kind 'post-change' -Note 'Optional expensive post-split monolithic measurement; proves the remaining `--lib` tests still compile. Only recorded if a completed log is present.')
        }
    }
} elseif ($Round -eq 59) {
    $post = [ordered]@{
        schema = 1; round = 59; kind = 'post-change'; captured_at = (Get-Date).ToString('o')
        environment = [ordered]@{
            workspace = $root; host = $env:COMPUTERNAME; processor_count = [Environment]::ProcessorCount
            os = [Environment]::OSVersion.VersionString
            cargo_target_dir = if ([string]::IsNullOrWhiteSpace($env:CARGO_TARGET_DIR)) { 'Oreo\target (shared)' } else { $env:CARGO_TARGET_DIR }
        }
        note = 'Round 59 tried [profile.test.package.vera20k-core] debug = false on the shared loaded host. The trial build was terminated at 18m55s while still compiling (no gain vs the 13m35s warm baseline), the Cargo.toml profile override was reverted, and no post-change timing is claimed. Only logs actually present in this artifacts directory are measured.'
        measurements = [ordered]@{
            'dev-core-lib-test-post-debug0' = (New-Measurement -Id 'dev-core-lib-test-post-debug0' -Label 'Core --lib test rebuild after touching ext_native.rs with [profile.test.package.vera20k-core] debug = false (Round 59 trial, reverted)' -EvidencePath 'post-debug0-core-lib-test-build.log' -Command 'touch Oreo\src\sim\ext_native.rs; cargo test -p vera20k-core --lib --no-run --offline' -Kind 'post-change-trial' -Status 'interrupted-timebox-no-gain' -Note 'Started 14:14:53; rustc (debuginfo=0 verified on its command line) ran 14:15:17-14:34:35 and was terminated at 18m55s wall while still compiling; raw log has 483 lines of warnings and no Finished/Executable line and no exit code. Cargo.toml was reverted. Not a completed post-change measurement and not an improvement.')
            'dev-core-lib-test-rebuild' = (New-Measurement -Id 'dev-core-lib-test-rebuild' -Label 'Core --lib test rebuild after touching ext_native.rs (any later completed measurement)' -EvidencePath 'dev-core-lib-test-rebuild.log' -Command 'touch Oreo\src\sim\ext_native.rs; cargo test -p vera20k-core --lib --no-run --offline' -Kind 'post-change' -Note 'Optional; only recorded if a completed log is present.')
        }
    }
} else {
$post = [ordered]@{
    schema = 1; round = 58; kind = 'post-change'; captured_at = (Get-Date).ToString('o')
    environment = [ordered]@{
        workspace = $root; host = $env:COMPUTERNAME; processor_count = [Environment]::ProcessorCount
        os = [Environment]::OSVersion.VersionString
        cargo_target_dir = if ([string]::IsNullOrWhiteSpace($env:CARGO_TARGET_DIR)) { 'Oreo\target (shared)' } else { $env:CARGO_TARGET_DIR }
    }
    note = 'Release ext-perf build ran under contention with other agents; wall timings are observed on this shared machine, cargo_finished_in is Cargo own reported duration. Only logs present in artifacts/build-opt-r58 count as measured this round.'
    measurements = [ordered]@{
        'release-ext-perf-build' = (New-Measurement -Id 'release-ext-perf-build' -Label 'Release ext-perf build (feature perf-probe, bin only)' -EvidencePath 'release-ext-perf-build.log' -Command 'cargo build --release --features perf-probe -p vera20k-core --bin ext-perf --offline' -Kind 'post-change' -Note 'First Round 58 build of the new lean target. Shared target had no reusable release core/test artifacts at start; Cargo compiled dependencies plus the core lib with perf-probe and the small ext-perf bin, not the #[test] harness.')
        'release-ext-perf-rebuild' = (New-Measurement -Id 'release-ext-perf-rebuild' -Label 'Release ext-perf incremental rebuild after touching perf helper source' -EvidencePath 'release-ext-perf-rebuild.log' -Command 'touch Oreo\src\sim\ext_native_perf_probe.rs; cargo build --release --features perf-probe -p vera20k-core --bin ext-perf --offline' -Kind 'post-change' -Note 'Incremental rebuild with the dependency artifacts now warm; only the perf-probe core lib/bin is rebuilt.')
        'core-lib-tests-check' = (New-Measurement -Id 'core-lib-tests-check' -Label 'cargo check -p vera20k-core --lib --tests --offline' -EvidencePath 'check-core-lib-tests.log' -Command 'cargo check -p vera20k-core --lib --tests --offline' -Kind 'post-change' -Note 'Default features (perf-probe off): verifies probe removal leaves the normal library and all test modules type-checking. This is a check, not a release codegen or test run.')
        'release-core-lib-test-rebuild' = (New-Measurement -Id 'release-core-lib-test-rebuild' -Label 'Core --lib test target rebuild after touching ext_native.rs (old workflow, post-change)' -EvidencePath 'release-core-lib-test-rebuild.log' -Command 'touch Oreo\src\sim\ext_native.rs; cargo test --release -p vera20k-core --lib --no-run --offline' -Kind 'post-change' -Note 'Optional expensive comparison; only measured if a log from an actual run exists.')
        'dev-ext-e2e-incremental' = (New-Measurement -Id 'dev-ext-e2e-incremental' -Label 'ext-e2e dev incremental rebuild after touching ext-e2e.rs' -EvidencePath 'dev-ext-e2e-incremental.log' -Command 'touch Oreo\src\bin\ext-e2e.rs; cargo build -p vera20k-core --bin ext-e2e --offline' -Kind 'post-change' -Note 'Optional; only recorded if actually run.')
        'dev-client-check' = (New-Measurement -Id 'dev-client-check' -Label 'Client vera20k incremental check' -EvidencePath 'dev-client-check.log' -Command 'cargo check --bin vera20k --offline' -Kind 'post-change' -Note 'Optional; only recorded if actually run. Feature perf-probe is off by default and does not affect the client.')
        'dev-client-build' = (New-Measurement -Id 'dev-client-build' -Label 'Client vera20k incremental build' -EvidencePath 'dev-client-build.log' -Command 'cargo build --bin vera20k --offline' -Kind 'post-change' -Note 'Optional; only recorded if actually run. Feature perf-probe is off by default and does not affect the client.')
    }
}
}
$postPath = Join-Path $artifacts 'post-change.json'
$post | ConvertTo-Json -Depth 10 | Set-Content -Path $postPath -Encoding UTF8

$baseData = Get-Content -LiteralPath $baselinePath -Raw | ConvertFrom-Json
$postData = Get-Content -LiteralPath $postPath -Raw | ConvertFrom-Json
Write-Host ''
Write-Host "=== Round $Round build-time snapshot ==="
Write-Host ("{0,-31} {1,-24} {2,-15} {3}" -f 'measurement','status','cargo_finished','wall_s')
Write-Host ("{0,-31} {1,-24} {2,-15} {3}" -f ('-' * 31),('-' * 24),('-' * 15),('-' * 8))
foreach ($entry in @($baseData.measurements.PSObject.Properties) + @($postData.measurements.PSObject.Properties)) {
    $v = $entry.Value
    $fin = if ($v.cargo_finished_in) { [string]$v.cargo_finished_in } else { '-' }
    $wall = if ($null -ne $v.wall_seconds) { [string]$v.wall_seconds } else { '-' }
    Write-Host ("{0,-31} {1,-24} {2,-15} {3}" -f $entry.Name, $v.status, $fin, $wall)
}
Write-Host ''
Write-Host "baseline=$baselinePath"
Write-Host "post-change=$postPath"
if ($failures.Count -gt 0) {
    Write-Host "FAILED measurements: $($failures -join ', ')"
    exit 1
}
exit 0

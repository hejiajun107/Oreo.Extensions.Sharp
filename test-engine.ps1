param(
    [switch]$Full,
    [string]$AuditDir,
    [string]$RunId
)

# Round 62 validation-flow fix.
#
# Round 61 failure mode: the old flow invoked `cargo test -p vera20k-core --lib`
# once per environment-specific section (~30 Cargo invocations). Each invocation
# re-ran Cargo's freshness check on the monolithic core test unit; when that unit
# was considered dirty (for example because a source file changed while the
# previous section was running, or Cargo's per-invocation fingerprint state
# changed), the next section could start a second full ~20 minute test compile.
# The run was interrupted before it could finish naturally.
#
# Round 62 flow: compile each test unit ONCE with Cargo, record the executable's
# path/size/mtime/SHA-256 and whether Cargo rebuilt or reused it, then run that
# executable directly for every section. Environments are set only for the
# child process of the section that needs them, so Cargo is never re-invoked
# while per-section OREO_EXT_TEST_* / OREO_NATIVE_EXTENSIONS variables change.
# Cargo still performs its normal fresh check on each `--no-run` invocation; if
# sources changed, the unit is rebuilt exactly once, before any section runs.
#
# Direct test executables inherit RUST_MIN_STACK from this process. Cargo would
# normally set it from Oreo/.cargo/config.toml ([env] RUST_MIN_STACK=16777216)
# for `cargo test`; direct runs must set it explicitly (see $RustMinStack).
#
# Audit files (run.json, summary.txt, build logs, per-section stdout/stderr)
# Round 63 keeps the same flow and adds the two env-gated real-engine
# ObjectExtAdvanced sections (NativeAOT writes parity/state baselines; CoreCLR
# compares its per-tick bundle and final state byte-for-byte against them).
# Round 64 keeps the same single-build flow and the same 34 sections. The three
# new D6 manifest-integrity tests are ordinary core tests (they run inside the
# Pack.All filter and the full suite); the existing env-gated NativeAOT chain
# section (OREO_EXT_TEST_CHAIN_NATIVE) now also asserts one-way runtime shutdown.
# No new section or environment variable is needed for Round 64.
# Audit files are written under artifacts/testflow-r64/engine-runs/<RunId>/ by default.
# The full suite output is also copied to artifacts/engine-full-test.log for
# compatibility with earlier rounds.
#
# Windows PowerShell 5.1 turns redirected native stderr (cargo progress/warnings)
# into a terminating NativeCommandError while ErrorActionPreference is Stop.
# Keep Stop for cmdlet errors that terminate on their own (throw) and rely on
# the explicit $LASTEXITCODE check after every native invocation below.
$ErrorActionPreference = 'Continue'
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$env:Path = "$env:USERPROFILE\.cargo\bin;$env:Path"
$artifacts = Join-Path $root 'artifacts'
New-Item -ItemType Directory -Force -Path $artifacts | Out-Null

$KnownBaselineFailures = 11
$RustMinStack = '16777216'
$env:RUST_MIN_STACK = $RustMinStack

if ([string]::IsNullOrWhiteSpace($AuditDir)) { $AuditDir = Join-Path $artifacts 'testflow-r64\engine-runs' }
elseif (-not [System.IO.Path]::IsPathRooted($AuditDir)) { $AuditDir = Join-Path $root $AuditDir }
if ([string]::IsNullOrWhiteSpace($RunId)) { $RunId = (Get-Date -Format 'yyyyMMdd-HHmmss') + '-' + $PID }
$runDir = Join-Path $AuditDir $RunId
New-Item -ItemType Directory -Force -Path $runDir | Out-Null

$script:StartedAt = Get-Date
$script:Clock = [System.Diagnostics.Stopwatch]::StartNew()
$script:SectionResults = New-Object System.Collections.Generic.List[object]
$script:Audit = [ordered]@{
    script               = 'test-engine.ps1'
    round                = 64
    runId                = $RunId
    fullRequested        = [bool]$Full
    auditDir             = $runDir
    started              = $script:StartedAt.ToString('o')
    knownBaselineFailures = $KnownBaselineFailures
    rustMinStack         = $RustMinStack
    scriptSha256         = ''
    cargoVersion         = ''
    rustcVersion         = ''
    treeStart            = $null
    treeAfterBuild       = $null
    treeEnd              = $null
    cargoCheck           = $null
    integrationBinary    = $null
    coreTestBinary       = $null
    sections             = @()
    fullSuite            = $null
    status               = 'RUNNING'
    overallPass          = $false
    exitCode             = 1
    error                = ''
}
try { $script:Audit.scriptSha256 = (Get-FileHash -LiteralPath $MyInvocation.MyCommand.Path -Algorithm SHA256).Hash.ToLowerInvariant() } catch { }

function Get-Sha256([string]$path) {
    return (Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash.ToLowerInvariant()
}

function Clear-OreoTestEnv {
    Get-ChildItem Env: -ErrorAction SilentlyContinue | Where-Object { $_.Name -match '^OREO_EXT_TEST_' -or $_.Name -eq 'OREO_NATIVE_EXTENSIONS' } | ForEach-Object {
        Remove-Item -Path ("Env:" + $_.Name) -ErrorAction SilentlyContinue
    }
}

function Show-TestLines([string[]]$lines) {
    $lines | Where-Object { $_ -match '^test |^test result:|^running ' } | ForEach-Object { Write-Host $_ }
}

function Show-LogTail([string]$path, [int]$count = 25) {
    if (Test-Path -LiteralPath $path) {
        Get-Content -LiteralPath $path -Tail $count -ErrorAction SilentlyContinue | ForEach-Object {
            Write-Host ("    {0}" -f $_.Substring(0, [math]::Min(240, $_.Length)))
        }
    }
}

function Get-TreeStamp {
    $oreoDir = Join-Path $root 'Oreo'
    $head = ''
    $status = ''
    try { $head = @(& git -C $oreoDir rev-parse HEAD 2>$null)[0] } catch { }
    try { $status = ((@(& git -C $oreoDir status --porcelain 2>$null)) -join "`n") } catch { }
    $max = [datetime]::MinValue
    $count = 0
    # Only inputs of the GPU-free core crate (`vera20k-core`, root
    # src/core_lib.rs) and the integration-test target are stamped. The client
    # crate under src/app, src/render, src/ui, src/audio, src/bin, ... is a
    # separate package and may be rebuilt by another agent without changing
    # the core test binaries; stamping all of src would abort a valid run.
    $inputs = @(
        'src\Cargo.toml', 'src\core_build.rs', 'src\core_lib.rs',
        'src\assets', 'src\rules', 'src\rng_continuation.rs', 'src\sim', 'src\map', 'src\net', 'src\util',
        'src\headless_scenario.rs', 'src\skirmish_launch.rs', 'src\skirmish_modes.rs',
        'src\architecture_guards', 'src\architecture_guards.rs', 'src\test_fixture.rs', 'src\test_group_cfgs.rs',
        'src\tests', 'wasm-ext\Cargo.toml', 'wasm-ext\src', 'services\relay-protocol\Cargo.toml', 'services\relay-protocol\src',
        'build.rs', 'Cargo.toml', 'Cargo.lock', '.cargo\config.toml'
    )
    foreach ($rel in $inputs) {
        $p = Join-Path $oreoDir $rel
        if (-not (Test-Path -LiteralPath $p)) { continue }
        $item = Get-Item -LiteralPath $p -Force
        if ($item.PSIsContainer) { $files = Get-ChildItem -LiteralPath $p -Recurse -File -Force -ErrorAction SilentlyContinue }
        else { $files = @($item) }
        foreach ($f in $files) {
            $count++
            if ($f.LastWriteTimeUtc -gt $max) { $max = $f.LastWriteTimeUtc }
        }
    }
    $rootHead = ''
    try { $rootHead = @(& git -C $root rev-parse HEAD 2>$null)[0] } catch { }
    return [pscustomobject]@{
        rootHead            = $rootHead
        oreoHead            = $head
        oreoStatus          = $status
        sourceFiles         = $count
        sourceMaxMtimeUtc   = $max.ToString('o')
        stampedInputs       = @($inputs)
    }
}

function Test-TreeUnchanged($a, $b) {
    if ($null -eq $a -or $null -eq $b) { return $false }
    # oreoStatus is deliberately part of the equality: any new/dirty/untracked
    # source entry during the run aborts with a rerun request. The stamped
    # mtime/count covers repeated edits to already-dirty core files. Client-crate
    # files (src/app, src/render, ...) are outside the core binary inputs but
    # still included in status, so run this gate on a quiet/frozen worktree;
    # the Round 62 final run started after the client edits were already dirty.
    return ($a.rootHead -eq $b.rootHead -and $a.oreoHead -eq $b.oreoHead -and $a.oreoStatus -eq $b.oreoStatus -and $a.sourceMaxMtimeUtc -eq $b.sourceMaxMtimeUtc -and $a.sourceFiles -eq $b.sourceFiles)
}

function Write-RunArtifacts {
    param([string]$Status, [string]$ErrorText, [int]$ExitCode, [bool]$Passed)
    $script:Audit.status = $Status
    $script:Audit.error = $ErrorText
    $script:Audit.exitCode = $ExitCode
    $script:Audit.overallPass = $Passed
    $script:Audit.finished = (Get-Date).ToString('o')
    $script:Audit.wallSeconds = [math]::Round($script:Clock.Elapsed.TotalSeconds, 2)
    $script:Audit.sections = @($script:SectionResults.ToArray())
    $jsonPath = Join-Path $runDir 'run.json'
    try { ($script:Audit | ConvertTo-Json -Depth 10) | Set-Content -LiteralPath $jsonPath -Encoding UTF8 } catch { Write-Host ("[audit] WARNING could not write run.json: " + $_.Exception.Message) }
    $lines = New-Object System.Collections.Generic.List[string]
    $lines.Add('test-engine.ps1 (Round 64 direct-binary flow; Round 62 single-build design) - audit summary')
    $lines.Add(("run id   : {0}" -f $RunId))
    $lines.Add(("started  : {0}" -f $script:Audit.started))
    $lines.Add(("finished : {0}" -f $script:Audit.finished))
    $lines.Add(("wall     : {0:n2}s" -f $script:Audit.wallSeconds))
    $lines.Add(("status   : {0}  overallPass={1}  exitCode={2}" -f $Status, $Passed, $ExitCode))
    if ($ErrorText) { $lines.Add(("error    : {0}" -f $ErrorText)) }
    $lines.Add(("script   : sha256={0}" -f $script:Audit.scriptSha256))
    $lines.Add(("toolchain: {0} / {1}" -f $script:Audit.cargoVersion, $script:Audit.rustcVersion))
    $lines.Add(("RUST_MIN_STACK={0} (direct-run environment; Oreo/.cargo/config.toml sets the same for cargo test)" -f $RustMinStack))
    if ($script:Audit.treeStart) {
        $lines.Add(("tree start       : root={0} oreo={1} sourceFiles={2} sourceMaxMtimeUtc={3}" -f $script:Audit.treeStart.rootHead, $script:Audit.treeStart.oreoHead, $script:Audit.treeStart.sourceFiles, $script:Audit.treeStart.sourceMaxMtimeUtc))
        if ($script:Audit.treeStart.oreoStatus) { $lines.Add(("  oreo dirty entries: " + (($script:Audit.treeStart.oreoStatus -split "`n") -join '; '))) }
    }
    if ($script:Audit.cargoCheck) { $lines.Add(("cargo check      : exit={0} seconds={1} {2}" -f $script:Audit.cargoCheck.exitCode, $script:Audit.cargoCheck.seconds, $script:Audit.cargoCheck.resultLine)) }
    if ($script:Audit.integrationBinary) {
        $b = $script:Audit.integrationBinary
        $lines.Add(("integration exe  : fresh={0} rebuilt={1} seconds={2} size={3} mtime={4} sha256={5}" -f $b.fresh, (-not $b.fresh), $b.buildSeconds, $b.size, $b.mtime, $b.sha256))
        $lines.Add(("  path           : {0}" -f $b.executable))
    }
    if ($script:Audit.coreTestBinary) {
        $b = $script:Audit.coreTestBinary
        $lines.Add(("core test exe    : fresh={0} rebuilt={1} seconds={2} size={3} mtime={4} sha256={5}" -f $b.fresh, (-not $b.fresh), $b.buildSeconds, $b.size, $b.mtime, $b.sha256))
        $lines.Add(("  path           : {0}" -f $b.executable))
    }
    foreach ($s in $script:SectionResults) {
        $lines.Add(("  {0,-4} {1}  exit={2}  {3}" -f $s.status, $s.header, $s.exitCode, $s.resultLine))
        $lines.Add(("       args={0} log={1} sha256={2}" -f ($s.args -join ' '), $s.log, $s.binarySha256))
    }
    if ($script:Audit.fullSuite) {
        $f = $script:Audit.fullSuite
        $lines.Add(("full suite       : {0}" -f $f.resultLine))
        $lines.Add(("  engine summary : full suite: {0} passed / {1} failed (known baseline: {2})  ignored={3} wall={4:n2}s rawExit={5} withinBaseline={6}" -f $f.passed, $f.failed, $KnownBaselineFailures, $f.ignored, $f.seconds, $f.exitCode, $f.withinBaseline))
        $lines.Add(("  log            : {0}" -f $f.log))
    }
    $lines.Add(("RESULT: {0}" -f $Status))
    $summaryPath = Join-Path $runDir 'summary.txt'
    try { Set-Content -LiteralPath $summaryPath -Value $lines -Encoding UTF8 } catch { }
    Write-Host ("[audit] run dir : {0}" -f $runDir)
    Write-Host ("[audit] summary : {0}" -f $summaryPath)
    Write-Host ("[audit] json    : {0}" -f $jsonPath)
}

# Cargo build helper. Streams Cargo output to a log file and returns the
# compiler-artifact message for the requested test target (json-render-diagnostics
# keeps diagnostics human-readable on stderr while artifacts stay JSON on stdout).
function Invoke-CargoTestBuild {
    param([string]$TargetName, [string[]]$CargoArgs, [string]$LogName)
    $log = Join-Path $runDir $LogName
    Write-Host ("[build] cargo {0}" -f ($CargoArgs -join ' '))
    Write-Host ("[build] log: {0}" -f $log)
    $sw = [System.Diagnostics.Stopwatch]::StartNew()
    & cargo @CargoArgs *> $log
    $code = $LASTEXITCODE
    $sw.Stop()
    if ($code -ne 0) {
        Write-Host ("[build] FAILED exit={0} after {1:n1}s" -f $code, $sw.Elapsed.TotalSeconds)
        Show-LogTail $log 30
        throw ("cargo test build for {0} failed (exit {1}); see {2}" -f $TargetName, $code, $log)
    }
    $artifact = $null
    foreach ($line in [System.IO.File]::ReadLines($log)) {
        if (-not $line.StartsWith('{')) { continue }
        try { $msg = $line | ConvertFrom-Json } catch { continue }
        if ($null -eq $msg.reason -or $msg.reason -ne 'compiler-artifact') { continue }
        if ($null -eq $msg.executable -or [string]::IsNullOrWhiteSpace([string]$msg.executable)) { continue }
        if ($null -eq $msg.profile -or $msg.profile.test -ne $true) { continue }
        $leaf = Split-Path -Leaf ([string]$msg.executable)
        $nameMatch = ($msg.target -and $msg.target.name -eq $TargetName)
        $leafMatch = ($leaf -match ('^' + [regex]::Escape($TargetName) + '-[0-9a-f]+\.exe$'))
        if ($nameMatch -or $leafMatch) { $artifact = $msg }
    }
    if ($null -eq $artifact) { throw ("cargo test build for {0} succeeded but no test executable was found in {1}" -f $TargetName, $log) }
    $exe = [string]$artifact.executable
    if (-not [System.IO.Path]::IsPathRooted($exe)) { $exe = Join-Path (Join-Path $root 'Oreo') $exe }
    if (-not (Test-Path -LiteralPath $exe)) { throw ("cargo reported test executable {0} but it does not exist" -f $exe) }
    $fi = Get-Item -LiteralPath $exe
    $sha = Get-Sha256 $exe
    $fresh = [bool]$artifact.fresh
    Write-Host ("[build] {0}: exit=0 elapsed={1:n2}s fresh={2} rebuilt={3} size={4} mtime={5:yyyy-MM-dd HH:mm:ss} sha256={6}" -f $TargetName, $sw.Elapsed.TotalSeconds, $fresh, (-not $fresh), $fi.Length, $fi.LastWriteTime, $sha)
    Write-Host ("[build] exe: {0}" -f $exe)
    return [pscustomobject]@{
        targetName   = $TargetName
        executable   = $exe
        size         = $fi.Length
        mtime        = $fi.LastWriteTime.ToString('yyyy-MM-dd HH:mm:ss')
        mtimeUtc     = $fi.LastWriteTimeUtc.ToString('o')
        sha256       = $sha
        fresh        = $fresh
        buildSeconds = [math]::Round($sw.Elapsed.TotalSeconds, 2)
        log          = $LogName
        cargoArgs    = @($CargoArgs)
    }
}

function Parse-TestResult([string]$text) {
    $resultLine = ''
    $lines = $text -split "`r?`n"
    for ($i = $lines.Length - 1; $i -ge 0; $i--) {
        if ($lines[$i] -match '^test result:') { $resultLine = $lines[$i]; break }
    }
    $r = [ordered]@{
        resultLine = $resultLine
        matched    = $false
        status     = ''
        passed     = 0
        failed     = 0
        ignored    = 0
        measured   = 0
        filtered   = 0
    }
    if ($resultLine -match '^test result: (ok|FAILED)\. (\d+) passed; (\d+) failed; (\d+) ignored; (\d+) measured; (\d+) filtered out') {
        $r.matched = $true
        $r.status = $Matches[1]
        $r.passed = [int]$Matches[2]
        $r.failed = [int]$Matches[3]
        $r.ignored = [int]$Matches[4]
        $r.measured = [int]$Matches[5]
        $r.filtered = [int]$Matches[6]
    }
    return $r
}

function Invoke-DirectTest {
    param([string]$Exe, [string[]]$TestArgs, [string]$LogName, [hashtable]$EnvVars)
    $log = Join-Path $runDir $LogName
    $setKeys = @()
    if ($null -ne $EnvVars) {
        foreach ($k in $EnvVars.Keys) {
            [Environment]::SetEnvironmentVariable([string]$k, [string]$EnvVars[$k], 'Process')
            $setKeys += [string]$k
        }
    }
    $sw = [System.Diagnostics.Stopwatch]::StartNew()
    try {
        & $Exe @TestArgs *> $log
        $code = $LASTEXITCODE
    } finally {
        foreach ($k in $setKeys) { [Environment]::SetEnvironmentVariable($k, $null, 'Process') }
        $sw.Stop()
    }
    if ($null -eq $code) { $code = 1 }
    $text = ''
    try { $text = [System.IO.File]::ReadAllText($log) } catch { }
    $parsed = Parse-TestResult $text
    return [pscustomobject]@{
        exitCode   = [int]$code
        seconds    = [math]::Round($sw.Elapsed.TotalSeconds, 2)
        log        = $LogName
        text       = $text
        parsed     = $parsed
        env        = $EnvVars
        args       = @($TestArgs)
    }
}

Push-Location (Join-Path $root 'Oreo')
$failure = ''
$passed = $false
$exitCode = 1
try {
    Clear-OreoTestEnv
    $script:Audit.treeStart = Get-TreeStamp
    try { $script:Audit.cargoVersion = ((@(& cargo --version 2>$null)) -join ' ').Trim() } catch { }
    try { $script:Audit.rustcVersion = ((@(& rustc --version 2>$null)) -join ' ').Trim() } catch { }
    Write-Host ("=== test-engine.ps1 (Round 64 direct-binary flow) run {0} ===" -f $RunId)
    Write-Host ("[audit] dir: {0}" -f $runDir)
    Write-Host ("[tool] {0} / {1}; RUST_MIN_STACK={2}; Full={3}" -f $script:Audit.cargoVersion, $script:Audit.rustcVersion, $RustMinStack, [bool]$Full)
    if ($script:Audit.treeStart.oreoStatus) { Write-Host ("[tree] Oreo is dirty at run start (snapshot still valid if it stays unchanged during the run):`n{0}" -f $script:Audit.treeStart.oreoStatus) }

    Write-Host '=== cargo check -p vera20k-core ==='
    $checkLog = Join-Path $runDir '01-cargo-check.log'
    $checkSw = [System.Diagnostics.Stopwatch]::StartNew()
    & cargo check -p vera20k-core --offline *> $checkLog
    $checkCode = $LASTEXITCODE
    $checkSw.Stop()
    $checkFinished = ''
    $hit = Select-String -Path $checkLog -Pattern 'Finished' -ErrorAction SilentlyContinue | Select-Object -Last 1
    if ($hit) { $checkFinished = $hit.Line.Trim() }
    $script:Audit.cargoCheck = [ordered]@{ exitCode = [int]$checkCode; seconds = [math]::Round($checkSw.Elapsed.TotalSeconds, 2); resultLine = $checkFinished; log = '01-cargo-check.log' }
    if ($checkCode -ne 0) {
        Show-LogTail $checkLog 30
        throw ("cargo check -p vera20k-core failed (exit {0}); see {1}" -f $checkCode, $checkLog)
    }
    if ($checkFinished) { Write-Host ('cargo check: ' + $checkFinished) }

    $packAll = Join-Path $root 'extensions\samples\Pack.All\bin\Release\net10.0\win-x64\publish\OreoPack.All.dll'
    $manifest = Join-Path $root 'extensions\samples\manifest.coreclr.multipack.json'
    $actionProbe = Join-Path $root 'extensions\samples\Pack.ActionProbe\bin\Release\net10.0\win-x64\publish\OreoPack.ActionProbe.dll'
    $frameOnly = Join-Path $root 'extensions\samples\Pack.FrameOnly\bin\Release\net10.0\win-x64\publish\OreoPack.FrameOnly.dll'
    $scriptsPack = Join-Path $root 'extensions\samples\Pack.Scripts\bin\Release\net10.0\win-x64\publish\OreoPack.Scripts.dll'
    $technoOnly = Join-Path $root 'extensions\samples\Pack.TechnoOnly\bin\Release\net10.0\win-x64\publish\OreoPack.TechnoOnly.dll'
    $typeBindingOnly = Join-Path $root 'extensions\samples\Pack.TypeBindingOnly\bin\Release\net10.0\win-x64\publish\OreoPack.TypeBindingOnly.dll'
    $chainA = Join-Path $root 'extensions\samples\Pack.ChainA\bin\Release\net10.0\win-x64\publish\OreoPack.ChainA.dll'
    $chainB = Join-Path $root 'extensions\samples\Pack.ChainB\bin\Release\net10.0\win-x64\publish\OreoPack.ChainB.dll'
    $chainManifest = Join-Path $root 'extensions\samples\manifest.coreclr.chain.json'
    $round47Native = Join-Path $root 'extensions\samples\Pack.Round47\bin\Release\net10.0\win-x64\publish\OreoPack.Round47.dll'
    $round47Manifest = Join-Path $root 'extensions\samples\manifest.coreclr.round47.json'
    $typedMatrix = Join-Path $root 'extensions\samples\Pack.TypedMatrix\bin\Release\net10.0\win-x64\publish\OreoPack.TypedMatrix.dll'
    $scriptCategories = Join-Path $root 'extensions\samples\Pack.ScriptsCategories\bin\Release\net10.0\win-x64\publish\OreoPack.ScriptsCategories.dll'
    $objectExtNative = Join-Path $root 'extensions\samples\Pack.ObjectExt\bin\Release\net10.0\win-x64\publish\OreoPack.ObjectExt.dll'
    $objectExtManifest = Join-Path $root 'extensions\samples\manifest.coreclr.objectext.json'
    $typedIniNative = Join-Path $root 'extensions\samples\Pack.TypedIni\bin\Release\net10.0\win-x64\publish\OreoPack.TypedIni.dll'
    $typedIniManifest = Join-Path $root 'extensions\samples\manifest.coreclr.typedini.json'
    foreach ($required in @($packAll, $manifest, $actionProbe, $frameOnly, $scriptsPack, $technoOnly, $typeBindingOnly, $chainA, $chainB, $chainManifest, $round47Native, $round47Manifest, $typedMatrix, $scriptCategories, $objectExtNative, $objectExtManifest, $typedIniNative, $typedIniManifest)) {
        if (-not (Test-Path -LiteralPath $required)) { throw ("missing build artifact {0}; run build-and-test.ps1 first" -f $required) }
    }

    # Round 60: the pure native-extension Host-contract tests extracted from
    # `ext_native::tests` into their own `[[test]]` target. It needs no pack,
    # runtime or environment variable; `--features test-support` enables the
    # safe facade in `sim::ext_native::test_support`. Built once here, then the
    # executable is run directly.
    Write-Host '=== ext_native host-contract integration target (Round 60) ==='
    $intBinary = Invoke-CargoTestBuild -TargetName 'ext_native_host_contract' -LogName '02-host-contract-build.log' -CargoArgs @('test', '-p', 'vera20k-core', '--test', 'ext_native_host_contract', '--features', 'test-support', '--no-run', '--offline', '--message-format=json-render-diagnostics')
    $script:Audit.integrationBinary = $intBinary
    $intRun = Invoke-DirectTest -Exe $intBinary.executable -TestArgs @('--test-threads=1') -LogName '03-host-contract-run.log' -EnvVars @{}
    Show-TestLines ($intRun.text -split "`r?`n")
    $intOk = ($intRun.exitCode -eq 0 -and $intRun.parsed.matched -and $intRun.parsed.failed -eq 0 -and $intRun.parsed.passed -ge 1)
    $script:SectionResults.Add([ordered]@{
        kind = 'integration'; header = 'ext_native host-contract integration target (Round 60)'; status = $(if ($intOk) { 'PASS' } else { 'FAIL' })
        exitCode = $intRun.exitCode; seconds = $intRun.seconds; resultLine = $intRun.parsed.resultLine
        passed = $intRun.parsed.passed; failed = $intRun.parsed.failed; ignored = $intRun.parsed.ignored; filteredOut = $intRun.parsed.filtered
        args = @('--test-threads=1'); env = @{}; log = $intRun.log; binarySha256 = $intBinary.sha256; binaryFresh = $intBinary.fresh
    })
    if (-not $intOk) { throw ("ext_native host-contract integration target failed (exit {0}); see {1}" -f $intRun.exitCode, (Join-Path $runDir $intRun.log)) }

    # Compile the monolithic core test unit ONCE. Cargo's normal freshness check
    # runs here; a stale unit is rebuilt here and nowhere else in this script.
    Write-Host '=== build core lib test binary once (cargo test -p vera20k-core --lib --no-run --offline) ==='
    $coreBinary = Invoke-CargoTestBuild -TargetName 'vera20k_core' -LogName '04-core-test-build.log' -CargoArgs @('test', '-p', 'vera20k-core', '--lib', '--no-run', '--offline', '--message-format=json-render-diagnostics')
    $script:Audit.coreTestBinary = $coreBinary

    $stampAfterBuild = Get-TreeStamp
    $script:Audit.treeAfterBuild = $stampAfterBuild
    if (-not (Test-TreeUnchanged $script:Audit.treeStart $stampAfterBuild)) {
        throw 'source tree changed while the test binaries were being built; the binaries may not match the tree. No sections were run. Rerun on a quiet/frozen tree.'
    }

    # Section registry: header, environment for that direct child process only,
    # libtest args, log name, optional pre-remove/post-require baseline files.
    # Keep headers identical to earlier rounds so logs remain comparable.
    function New-ExactSection([string]$header, [string]$testName, [string]$envName, [string]$envValue, [string]$log, [string]$extraEnvName = '', [string]$extraEnvValue = '', [object]$preRemove = @(), [object]$postRequire = @(), [hashtable]$moreEnv = @{}) {
        $e = @{}
        if ($null -ne $moreEnv) { foreach ($k in $moreEnv.Keys) { $e[$k] = $moreEnv[$k] } }
        if ($extraEnvName) { $e[$extraEnvName] = $extraEnvValue }
        $e[$envName] = $envValue
        return [pscustomobject]@{ header = $header; env = $e; args = @('--exact', $testName); log = $log; preRemove = @($preRemove | Where-Object { $_ }); postRequire = @($postRequire | Where-Object { $_ }) }
    }
    $sections = @()
    $sections += [pscustomobject]@{
        header = 'ext_native opt-in engine tests (Pack.All)'
        env = @{ OREO_EXT_TEST_RUNTIME = $packAll; OREO_NATIVE_EXTENSIONS = $packAll }
        args = @('sim::ext_native::tests', '--test-threads=1')
        log = '10-packall.log'; preRemove = ''; postRequire = ''
    }
    # Round 62 epoch contract: the tests skip themselves unless their own env
    # var is present, so they get dedicated env-only sections in addition to
    # appearing (skipped) in the Pack.All filter above. The test itself sets
    # OREO_NATIVE_EXTENSIONS / OREO_NATIVE_EXTENSIONS_MANIFEST from these.
    $epochNative = Join-Path $artifacts 'epoch-r62\native\OreoPack.ObjectExt.dll'
    $epochCoreClr = Join-Path $artifacts 'epoch-r62\coreclr\manifest.json'
    foreach ($required in @($epochNative, $epochCoreClr)) {
        if (-not (Test-Path -LiteralPath $required)) { throw ("missing Round 62 epoch test artifact {0}; rebuild the epoch-r62 NativeAOT/CoreCLR pack+bridge before running test-engine" -f $required) }
    }
    $sections += New-ExactSection 'ext_native scenario epoch reset (NativeAOT Pack.ObjectExt, env OREO_EXT_TEST_EPOCH_NATIVE)' 'sim::ext_native::tests::scenario_epoch_resets_object_extensions_and_scripts' 'OREO_EXT_TEST_EPOCH_NATIVE' $epochNative '09-epoch-native.log'
    $sections += New-ExactSection 'ext_native scenario epoch reset (CoreCLR bridge + rebuilt pack, env OREO_EXT_TEST_EPOCH_CORECLR)' 'sim::ext_native::tests::scenario_epoch_resets_object_extensions_and_scripts_coreclr' 'OREO_EXT_TEST_EPOCH_CORECLR' $epochCoreClr '09-epoch-coreclr.log'
    $sections += New-ExactSection 'ext_native manifest multi-pack bridge test' 'sim::ext_native::tests::runs_real_frames_with_manifest_multipack_bridge' 'OREO_EXT_TEST_MANIFEST' $manifest '11-manifest-multipack.log'
    $sections += New-ExactSection 'ext_native ActionProbe Damage/Kill test' 'sim::ext_native::tests::runs_real_frames_with_action_probe_damage_and_kill' 'OREO_EXT_TEST_ACTION_PROBE' $actionProbe '12-actionprobe.log'
    $sections += New-ExactSection 'ext_native FrameOnly capability-mask test' 'sim::ext_native::tests::frame_only_pack_keeps_parallel_paths_enabled' 'OREO_EXT_TEST_FRAME_ONLY' $frameOnly '13-frameonly.log'
    $sections += New-ExactSection 'ext_native instance-script MVP test' 'sim::ext_native::tests::script_instance_state_persists_and_restores' 'OREO_EXT_TEST_SCRIPTS' $scriptsPack '14-script-instance.log'
    $sections += New-ExactSection 'ext_native script state reconcile test' 'sim::ext_native::tests::script_state_load_reconciles_stale_attached' 'OREO_EXT_TEST_SCRIPTS' $scriptsPack '15-script-reconcile.log'
    $sections += New-ExactSection 'ext_native script snapshot replay test' 'sim::ext_native::tests::script_snapshot_replay_with_type_binding' 'OREO_EXT_TEST_SCRIPTS' $scriptsPack '16-script-snapshot-replay.log'
    $sections += New-ExactSection 'ext_native projectile snapshot replay test' 'sim::ext_native::tests::script_snapshot_projectile_replay' 'OREO_EXT_TEST_SCRIPTS' $scriptsPack '17-projectile-snapshot-replay.log'
    $sections += New-ExactSection 'ext_native superweapon-script MVP test' 'sim::ext_native::tests::superweapon_script_instance_launch' 'OREO_EXT_TEST_SCRIPTS' $scriptsPack '18-superweapon-script.log'
    $sections += New-ExactSection 'ext_native projectile-script MVP test' 'sim::ext_native::tests::projectile_script_instance_frame' 'OREO_EXT_TEST_SCRIPTS' $scriptsPack '19-projectile-script.log'
    $sections += New-ExactSection 'ext_native projectile non-detonation cleanup test' 'sim::ext_native::tests::projectile_non_detonation_cleanup' 'OREO_EXT_TEST_SCRIPTS' $scriptsPack '20-projectile-non-detonation.log'
    $sections += New-ExactSection 'ext_native convert-script MVP test' 'sim::ext_native::tests::convert_script_instance_lifecycle' 'OREO_EXT_TEST_SCRIPTS' $scriptsPack '21-convert-script.log'
    $sections += New-ExactSection 'ext_native owner-script MVP test' 'sim::ext_native::tests::owner_script_instance_lifecycle' 'OREO_EXT_TEST_SCRIPTS' $scriptsPack '22-owner-script.log'
    $sections += New-ExactSection 'ext_native Mods auto-discovery test' 'sim::ext_native::tests::mods_dir_auto_discovery_loads_manifest' 'OREO_EXT_TEST_MODS_PACK' $frameOnly '23-mods-discovery.log'
    $sections += New-ExactSection 'ext_native safe-dispatch nested 1C deferred-commit test' 'sim::ext_native::tests::safe_dispatch_nested_deferred_commit' 'OREO_EXT_TEST_SAFE_DISPATCH' $technoOnly '24-safe-dispatch.log'
    $sections += New-ExactSection 'ext_native typed C# SDK facade test' 'sim::ext_native::tests::typed_csharp_facade_roundtrip' 'OREO_EXT_TEST_TYPED_API' $technoOnly '25-typed-facade.log'
    $sections += New-ExactSection 'ext_native Round47 deterministic RNG + Scripts= (NativeAOT)' 'sim::ext_native::tests::round47_rng_and_scripts_native' 'OREO_EXT_TEST_ROUND47_NATIVE' $round47Native '26-round47-native.log'
    $sections += New-ExactSection 'ext_native Round47 deterministic RNG + Scripts= (CoreCLR bridge)' 'sim::ext_native::tests::round47_rng_and_scripts_coreclr' 'OREO_EXT_TEST_ROUND47_CORECLR' $round47Manifest '27-round47-coreclr.log'
    $sections += New-ExactSection 'ext_native typed-action matrix' 'sim::ext_native::tests::typed_action_matrix' 'OREO_EXT_TEST_TYPED_MATRIX' $typedMatrix '28-typed-action-matrix.log'
    $sections += New-ExactSection 'ext_native auto-host Anim/Bullet/SuperWeapon Scripts= test' 'sim::ext_native::tests::script_categories_auto_host' 'OREO_EXT_TEST_SCRIPT_CATEGORIES' $scriptCategories '29-script-categories.log'
    $objectExtStateDir = Join-Path $artifacts 'object-extension-r55'
    New-Item -ItemType Directory -Force -Path $objectExtStateDir | Out-Null
    $objectExtStateFile = Join-Path $objectExtStateDir 'state-native.bin'
    $sections += New-ExactSection 'ext_native [OreoObjectExtension] automatic per-object extension (NativeAOT, writes state baseline)' 'sim::ext_native::tests::object_extension_roundtrip' 'OREO_EXT_TEST_OBJECT_EXT' $objectExtNative '30-objext-native.log' 'OREO_EXT_TEST_OBJECT_EXT_STATE_OUT' $objectExtStateFile $objectExtStateFile $objectExtStateFile
    $sections += New-ExactSection 'ext_native [OreoObjectExtension] automatic per-object extension (CoreCLR bridge, bytes == NativeAOT)' 'sim::ext_native::tests::object_extension_roundtrip_coreclr' 'OREO_EXT_TEST_OBJECT_EXT_CORECLR' $objectExtManifest '31-objext-coreclr.log' 'OREO_EXT_TEST_OBJECT_EXT_NATIVE_STATE' $objectExtStateFile
    $typedIniDir = Join-Path $artifacts 'typed-ini-r57'
    New-Item -ItemType Directory -Force -Path $typedIniDir | Out-Null
    $typedIniBaselineFile = Join-Path $typedIniDir 'baseline-native.txt'
    $sections += New-ExactSection 'ext_native [OreoTypeExtension]/[OreoIni] strongly typed INI (NativeAOT, writes credits/hash/state baseline)' 'sim::ext_native::tests::typed_ini_type_extensions_roundtrip' 'OREO_EXT_TEST_TYPED_INI' $typedIniNative '32-typedini-native.log' 'OREO_EXT_TEST_TYPED_INI_BASELINE_OUT' $typedIniBaselineFile $typedIniBaselineFile $typedIniBaselineFile
    $sections += New-ExactSection 'ext_native [OreoTypeExtension]/[OreoIni] strongly typed INI (CoreCLR bridge, credits/hash/bytes == NativeAOT)' 'sim::ext_native::tests::typed_ini_type_extensions_roundtrip_coreclr' 'OREO_EXT_TEST_TYPED_INI_CORECLR' $typedIniManifest '33-typedini-coreclr.log' 'OREO_EXT_TEST_TYPED_INI_NATIVE_BASELINE' $typedIniBaselineFile
    $sections += New-ExactSection 'ext_native decision hooks world-context test' 'sim::ext_native::tests::decision_hooks_have_world_context' 'OREO_EXT_TEST_DECISION_HOOKS' $technoOnly '34-decision-hooks.log'
    $sections += New-ExactSection 'ext_native D11 multi-pack sequential chain (native A;B)' 'sim::ext_native::tests::multi_pack_sequential_chain_native' 'OREO_EXT_TEST_CHAIN_NATIVE' ("{0};{1}" -f $chainA, $chainB) '35-chain-native.log'
    $sections += New-ExactSection 'ext_native D11 multi-pack sequential chain (CoreCLR bridge)' 'sim::ext_native::tests::multi_pack_sequential_chain_coreclr_bridge' 'OREO_EXT_TEST_CHAIN_MANIFEST' $chainManifest '36-chain-coreclr.log'
    $sections += New-ExactSection 'ext_native type-binding auto-attach test' 'sim::ext_native::tests::type_binding_auto_attach_by_type_name' 'OREO_EXT_TEST_TYPE_BINDING' $scriptsPack '37-type-binding.log'
    $sections += New-ExactSection 'ext_native runtime-skip type-only pack test' 'sim::ext_native::tests::runtime_skip_type_bound_pack' 'OREO_EXT_TEST_TYPE_ONLY' $typeBindingOnly '38-runtime-skip-type-only.log'
    # Round 63: real-engine ObjectExtAdvanced contract (five object extension
    # classes across real Techno/Anim/Bullet objects). NativeAOT writes the
    # per-tick [u64 len][state] parity bundle and final canonical OEXT state;
    # CoreCLR must match both byte-for-byte. Each backend runs in its own
    # process (the runtime store is process-global). Round 64 keeps the same
    # two sections/tests, but section 39b must compare against the R64-rebuilt
    # CoreCLR/SDK/generator closure (artifacts\objext-r64\coreclr, staged by
    # artifacts\objext-r64\stage-coreclr.ps1); the R63 stage is historical.
    $objextAdvNative = Join-Path $root 'extensions\samples\Pack.ObjectExtAdvanced\bin\Release\net10.0\win-x64\publish\OreoPack.ObjectExtAdvanced.dll'
    $objextAdvManifest = Join-Path $artifacts 'objext-r64\coreclr\manifest.json'
    foreach ($required in @($objextAdvNative, $objextAdvManifest)) {
        if (-not (Test-Path -LiteralPath $required)) { throw ("missing ObjectExtAdvanced real-engine artifact {0}; publish Pack.ObjectExtAdvanced (NativeAOT) and stage artifacts\objext-r64\coreclr first" -f $required) }
    }
    $objextAdvDir = Join-Path $artifacts 'testflow-r64\objext-advanced'
    New-Item -ItemType Directory -Force -Path $objextAdvDir | Out-Null
    $objextAdvParityFile = Join-Path $objextAdvDir 'parity-native.bin'
    $objextAdvStateFile = Join-Path $objextAdvDir 'state-native.bin'
    $sections += New-ExactSection 'ext_native Round63 ObjectExtAdvanced real-engine Anim/Bullet/multi-type (NativeAOT, writes parity+state baseline)' 'sim::ext_native::tests::object_extension_advanced_real_frames' 'OREO_EXT_TEST_OBJEXT_ADVANCED' $objextAdvNative '39a-objext-advanced-native.log' '' '' @($objextAdvParityFile, $objextAdvStateFile) @($objextAdvParityFile, $objextAdvStateFile) @{ OREO_EXT_TEST_OBJEXT_ADV_PARITY_OUT = $objextAdvParityFile; OREO_EXT_TEST_OBJEXT_ADV_STATE_OUT = $objextAdvStateFile }
    $sections += New-ExactSection 'ext_native Round63 ObjectExtAdvanced real-engine Anim/Bullet/multi-type (CoreCLR bridge, per-tick+final bytes == NativeAOT)' 'sim::ext_native::tests::object_extension_advanced_real_frames_coreclr' 'OREO_EXT_TEST_OBJEXT_ADVANCED_CORECLR' $objextAdvManifest '39b-objext-advanced-coreclr.log' '' '' @() @() @{ OREO_EXT_TEST_OBJEXT_ADV_PARITY_NATIVE = $objextAdvParityFile; OREO_EXT_TEST_OBJEXT_ADV_NATIVE_STATE = $objextAdvStateFile }

    foreach ($s in $sections) {
        Write-Host ("=== {0} ===" -f $s.header)
        if ($s.preRemove) { foreach ($pre in @($s.preRemove)) { if ($pre -and (Test-Path -LiteralPath $pre)) { Remove-Item -Force -LiteralPath $pre } } }
        $run = Invoke-DirectTest -Exe $coreBinary.executable -TestArgs $s.args -LogName $s.log -EnvVars $s.env
        Show-TestLines ($run.text -split "`r?`n")
        $ok = ($run.exitCode -eq 0 -and $run.parsed.matched -and $run.parsed.failed -eq 0 -and $run.parsed.passed -ge 1)
        $missingBaseline = ''
        if ($ok -and $s.postRequire) {
            foreach ($post in @($s.postRequire)) {
                if ($post -and -not (Test-Path -LiteralPath $post)) { $ok = $false; $missingBaseline = $post }
            }
        }
        $script:SectionResults.Add([ordered]@{
            kind = 'exact'; header = $s.header; status = $(if ($ok) { 'PASS' } else { 'FAIL' })
            exitCode = $run.exitCode; seconds = $run.seconds; resultLine = $run.parsed.resultLine
            passed = $run.parsed.passed; failed = $run.parsed.failed; ignored = $run.parsed.ignored; filteredOut = $run.parsed.filtered
            args = $run.args; env = $run.env; log = $run.log; binarySha256 = $coreBinary.sha256; binaryFresh = $coreBinary.fresh
            missingBaseline = $missingBaseline
        })
        if (-not $ok) {
            if ($missingBaseline) { Write-Host ("[section] required baseline file was not written: {0}" -f $missingBaseline) -ForegroundColor Red }
            Write-Host ("[section] FAILED exit={0} parsed={1} line='{2}'; see {3}" -f $run.exitCode, $run.parsed.matched, $run.parsed.resultLine, (Join-Path $runDir $run.log)) -ForegroundColor Red
            throw ("section '{0}' failed (exit {1}); see {2}" -f $s.header, $run.exitCode, (Join-Path $runDir $run.log))
        }
    }

    if ($Full) {
        Write-Host '=== full Oreo core lib test suite ==='
        # Full suite runs with no OREO_EXT_TEST_* / OREO_NATIVE_EXTENSIONS in the
        # environment (Invoke-DirectTest removed every key it set).
        $fullRun = Invoke-DirectTest -Exe $coreBinary.executable -TestArgs @() -LogName '40-full-suite.log' -EnvVars @{}
        $legacyFullLog = Join-Path $artifacts 'engine-full-test.log'
        try { Copy-Item -LiteralPath (Join-Path $runDir '40-full-suite.log') -Destination $legacyFullLog -Force } catch { Write-Host ("[full] warning: could not copy legacy log: " + $_.Exception.Message) }
        $p = $fullRun.parsed
        $resultLine = $p.resultLine
        Write-Host $resultLine
        if ($p.matched) {
            $withinBaseline = ($p.failed -le $KnownBaselineFailures)
            $script:Audit.fullSuite = [ordered]@{
                resultLine = $resultLine; passed = $p.passed; failed = $p.failed; ignored = $p.ignored; measured = $p.measured; filteredOut = $p.filtered
                total = ($p.passed + $p.failed + $p.ignored); seconds = $fullRun.seconds; exitCode = $fullRun.exitCode
                withinBaseline = $withinBaseline; knownBaselineFailures = $KnownBaselineFailures; log = '40-full-suite.log'; legacyLog = 'artifacts/engine-full-test.log'
                command = ("{0}  (direct, no arguments, env: RUST_MIN_STACK={1}, no OREO_EXT_TEST_*)" -f $coreBinary.executable, $RustMinStack)
            }
            Write-Host ("full suite: {0} passed / {1} failed (known baseline: {2})" -f $p.passed, $p.failed, $KnownBaselineFailures)
            if ($p.failed -gt $KnownBaselineFailures) { throw ("full suite has {0} failures, above the known baseline of {1}" -f $p.failed, $KnownBaselineFailures) }
            if ($fullRun.exitCode -ne 0 -and $p.failed -eq 0) { throw ("full core test suite exited {0} while reporting zero failed tests; refusing to treat it as a pass" -f $fullRun.exitCode) }
            if ($fullRun.exitCode -eq 0 -and $p.failed -ne 0) { throw ("full core test suite exited 0 but reported {0} failures; inconsistent result" -f $p.failed) }
            if ($p.passed -lt 1) { throw 'full core test suite reported zero passed tests' }
        } else {
            $script:Audit.fullSuite = [ordered]@{ resultLine = $resultLine; matched = $false; seconds = $fullRun.seconds; exitCode = $fullRun.exitCode; log = '40-full-suite.log' }
            if ($fullRun.exitCode -ne 0) { throw ("full core test suite failed without a parsable result line (exit {0}); see {1}" -f $fullRun.exitCode, (Join-Path $runDir '40-full-suite.log')) }
        }
    }

    $stampEnd = Get-TreeStamp
    $script:Audit.treeEnd = $stampEnd
    if (-not (Test-TreeUnchanged $stampAfterBuild $stampEnd)) {
        throw 'source tree changed during the test run; the direct-run results describe the binary built at the start of this run, not the current tree. Rerun on a frozen tree.'
    }

    $passed = $true
    $exitCode = 0
    $script:Audit.status = 'PASSED'
    Write-Host '=== ENGINE REGRESSION CHECKS PASSED ==='
} catch {
    $failure = $_.Exception.Message
    $passed = $false
    $exitCode = 1
    $script:Audit.status = 'FAILED'
    Write-Host ("ERROR: {0}" -f $failure) -ForegroundColor Red
} finally {
    Clear-OreoTestEnv
    Pop-Location
    try { Write-RunArtifacts -Status $(if ($passed) { 'PASSED' } else { 'FAILED' }) -ErrorText $failure -ExitCode $exitCode -Passed $passed } catch { Write-Host ("[audit] WARNING: " + $_.Exception.Message) }
}
exit $exitCode

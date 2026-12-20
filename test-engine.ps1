param([switch]$Full)

# Windows PowerShell 5.1 turns redirected native stderr (cargo progress/warnings)
# into a terminating NativeCommandError while ErrorActionPreference is Stop.
# Keep Stop for cmdlet errors that terminate on their own (throw) and rely on
# the explicit $LASTEXITCODE check after every cargo invocation below.
$ErrorActionPreference = 'Continue'
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$env:Path = "$env:USERPROFILE\.cargo\bin;$env:Path"
$artifacts = Join-Path $root 'artifacts'
New-Item -ItemType Directory -Force -Path $artifacts | Out-Null

function Show-TestLines([string]$text) {
    $text -split "`r?`n" | Where-Object { $_ -match '^test |^test result:|^running ' } | ForEach-Object { Write-Host $_ }
}

Push-Location (Join-Path $root 'Oreo')
try {
    Write-Host '=== cargo check -p vera20k-core ==='
    $out = cargo check -p vera20k-core 2>&1
    if ($LASTEXITCODE -ne 0) { $out | Out-Host; throw 'cargo check -p vera20k-core failed' }
    $out | Select-String -Pattern 'Finished' | Select-Object -Last 1 | ForEach-Object { Write-Host 'cargo check: ' + $_.Line.Trim() }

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
        if (-not (Test-Path $required)) { throw "missing build artifact $required; run build-and-test.ps1 first" }
    }

    # Round 60: the pure native-extension Host-contract tests extracted from
    # `ext_native::tests` into their own `[[test]]` target. It needs no pack,
    # runtime or environment variable; `--features test-support` enables the
    # safe facade in `sim::ext_native::test_support`. This is a separate Cargo
    # invocation on purpose, so editing the integration test never rebuilds
    # the monolithic `--lib` test unit.
    Write-Host '=== ext_native host-contract integration target (Round 60) ==='
    $out = cargo test -p vera20k-core --test ext_native_host_contract --features test-support --offline -- --test-threads=1 2>&1
    $code = $LASTEXITCODE
    if ($code -ne 0) { $out | Out-Host; throw 'ext_native host-contract integration target failed' }
    Show-TestLines ($out -join "`n")

Write-Host '=== ext_native opt-in engine tests (Pack.All) ==='
    $env:OREO_EXT_TEST_RUNTIME = $packAll
    $env:OREO_NATIVE_EXTENSIONS = $packAll
$out = cargo test -p vera20k-core --lib sim::ext_native::tests -- --test-threads=1 2>&1
$code = $LASTEXITCODE
Remove-Item Env:OREO_EXT_TEST_RUNTIME, Env:OREO_NATIVE_EXTENSIONS -ErrorAction SilentlyContinue
    if ($code -ne 0) { $out | Out-Host; throw 'ext_native Pack.All tests failed' }
    Show-TestLines ($out -join "`n")

    Write-Host '=== ext_native manifest multi-pack bridge test ==='
    $env:OREO_EXT_TEST_MANIFEST = $manifest
    $out = cargo test -p vera20k-core --lib -- --exact sim::ext_native::tests::runs_real_frames_with_manifest_multipack_bridge 2>&1
    $code = $LASTEXITCODE
    Remove-Item Env:OREO_EXT_TEST_MANIFEST -ErrorAction SilentlyContinue
    if ($code -ne 0) { $out | Out-Host; throw 'ext_native manifest multi-pack bridge test failed' }
    Show-TestLines ($out -join "`n")

    Write-Host '=== ext_native ActionProbe Damage/Kill test ==='
    $env:OREO_EXT_TEST_ACTION_PROBE = $actionProbe
    $out = cargo test -p vera20k-core --lib -- --exact sim::ext_native::tests::runs_real_frames_with_action_probe_damage_and_kill 2>&1
    $code = $LASTEXITCODE
    Remove-Item Env:OREO_EXT_TEST_ACTION_PROBE -ErrorAction SilentlyContinue
    if ($code -ne 0) { $out | Out-Host; throw 'ext_native ActionProbe Damage/Kill test failed' }
    Show-TestLines ($out -join "`n")

    Write-Host '=== ext_native FrameOnly capability-mask test ==='
    $env:OREO_EXT_TEST_FRAME_ONLY = $frameOnly
    $out = cargo test -p vera20k-core --lib -- --exact sim::ext_native::tests::frame_only_pack_keeps_parallel_paths_enabled 2>&1
    $code = $LASTEXITCODE
    Remove-Item Env:OREO_EXT_TEST_FRAME_ONLY -ErrorAction SilentlyContinue
    if ($code -ne 0) { $out | Out-Host; throw 'ext_native FrameOnly capability-mask test failed' }
    Show-TestLines ($out -join "`n")

    Write-Host '=== ext_native instance-script MVP test ==='
    $env:OREO_EXT_TEST_SCRIPTS = $scriptsPack
    $out = cargo test -p vera20k-core --lib -- --exact sim::ext_native::tests::script_instance_state_persists_and_restores 2>&1
    $code = $LASTEXITCODE
    Remove-Item Env:OREO_EXT_TEST_SCRIPTS -ErrorAction SilentlyContinue
    if ($code -ne 0) { $out | Out-Host; throw 'ext_native instance-script MVP test failed' }
    Show-TestLines ($out -join "`n")

    Write-Host '=== ext_native script state reconcile test ==='
    $env:OREO_EXT_TEST_SCRIPTS = $scriptsPack
    $out = cargo test -p vera20k-core --lib -- --exact sim::ext_native::tests::script_state_load_reconciles_stale_attached 2>&1
    $code = $LASTEXITCODE
    Remove-Item Env:OREO_EXT_TEST_SCRIPTS -ErrorAction SilentlyContinue
    if ($code -ne 0) { $out | Out-Host; throw 'ext_native script state reconcile test failed' }
    Show-TestLines ($out -join "`n")

    Write-Host '=== ext_native script snapshot replay test ==='
    $env:OREO_EXT_TEST_SCRIPTS = $scriptsPack
    $out = cargo test -p vera20k-core --lib -- --exact sim::ext_native::tests::script_snapshot_replay_with_type_binding 2>&1
    $code = $LASTEXITCODE
    Remove-Item Env:OREO_EXT_TEST_SCRIPTS -ErrorAction SilentlyContinue
    if ($code -ne 0) { $out | Out-Host; throw 'ext_native script snapshot replay test failed' }
    Show-TestLines ($out -join "`n")

    Write-Host '=== ext_native projectile snapshot replay test ==='
    $env:OREO_EXT_TEST_SCRIPTS = $scriptsPack
    $out = cargo test -p vera20k-core --lib -- --exact sim::ext_native::tests::script_snapshot_projectile_replay 2>&1
    $code = $LASTEXITCODE
    Remove-Item Env:OREO_EXT_TEST_SCRIPTS -ErrorAction SilentlyContinue
    if ($code -ne 0) { $out | Out-Host; throw 'ext_native projectile snapshot replay test failed' }
    Show-TestLines ($out -join "`n")

    Write-Host '=== ext_native superweapon-script MVP test ==='
    $env:OREO_EXT_TEST_SCRIPTS = $scriptsPack
    $out = cargo test -p vera20k-core --lib -- --exact sim::ext_native::tests::superweapon_script_instance_launch 2>&1
    $code = $LASTEXITCODE
    Remove-Item Env:OREO_EXT_TEST_SCRIPTS -ErrorAction SilentlyContinue
    if ($code -ne 0) { $out | Out-Host; throw 'ext_native superweapon-script MVP test failed' }
    Show-TestLines ($out -join "`n")

    Write-Host '=== ext_native projectile-script MVP test ==='
    $env:OREO_EXT_TEST_SCRIPTS = $scriptsPack
    $out = cargo test -p vera20k-core --lib -- --exact sim::ext_native::tests::projectile_script_instance_frame 2>&1
    $code = $LASTEXITCODE
    Remove-Item Env:OREO_EXT_TEST_SCRIPTS -ErrorAction SilentlyContinue
    if ($code -ne 0) { $out | Out-Host; throw 'ext_native projectile-script MVP test failed' }
    Show-TestLines ($out -join "`n")

    Write-Host '=== ext_native projectile non-detonation cleanup test ==='
    $env:OREO_EXT_TEST_SCRIPTS = $scriptsPack
    $out = cargo test -p vera20k-core --lib -- --exact sim::ext_native::tests::projectile_non_detonation_cleanup 2>&1
    $code = $LASTEXITCODE
    Remove-Item Env:OREO_EXT_TEST_SCRIPTS -ErrorAction SilentlyContinue
    if ($code -ne 0) { $out | Out-Host; throw 'ext_native projectile non-detonation cleanup test failed' }
    Show-TestLines ($out -join "`n")

    Write-Host '=== ext_native convert-script MVP test ==='
    $env:OREO_EXT_TEST_SCRIPTS = $scriptsPack
    $out = cargo test -p vera20k-core --lib -- --exact sim::ext_native::tests::convert_script_instance_lifecycle 2>&1
    $code = $LASTEXITCODE
    Remove-Item Env:OREO_EXT_TEST_SCRIPTS -ErrorAction SilentlyContinue
    if ($code -ne 0) { $out | Out-Host; throw 'ext_native convert-script MVP test failed' }
    Show-TestLines ($out -join "`n")

    Write-Host '=== ext_native owner-script MVP test ==='
    $env:OREO_EXT_TEST_SCRIPTS = $scriptsPack
    $out = cargo test -p vera20k-core --lib -- --exact sim::ext_native::tests::owner_script_instance_lifecycle 2>&1
    $code = $LASTEXITCODE
    Remove-Item Env:OREO_EXT_TEST_SCRIPTS -ErrorAction SilentlyContinue
    if ($code -ne 0) { $out | Out-Host; throw 'ext_native owner-script MVP test failed' }
    Show-TestLines ($out -join "`n")

    Write-Host '=== ext_native Mods auto-discovery test ==='
    $env:OREO_EXT_TEST_MODS_PACK = $frameOnly
    $out = cargo test -p vera20k-core --lib -- --exact sim::ext_native::tests::mods_dir_auto_discovery_loads_manifest 2>&1
    $code = $LASTEXITCODE
    Remove-Item Env:OREO_EXT_TEST_MODS_PACK -ErrorAction SilentlyContinue
    if ($code -ne 0) { $out | Out-Host; throw 'ext_native Mods auto-discovery test failed' }
    Show-TestLines ($out -join "`n")

    Write-Host '=== ext_native safe-dispatch nested 1C deferred-commit test ==='
    $env:OREO_EXT_TEST_SAFE_DISPATCH = $technoOnly
    $out = cargo test -p vera20k-core --lib -- --exact sim::ext_native::tests::safe_dispatch_nested_deferred_commit 2>&1
    $code = $LASTEXITCODE
    Remove-Item Env:OREO_EXT_TEST_SAFE_DISPATCH -ErrorAction SilentlyContinue
    if ($code -ne 0) { $out | Out-Host; throw 'ext_native safe-dispatch nested deferred-commit test failed' }
    Show-TestLines ($out -join "`n")

    Write-Host '=== ext_native typed C# SDK facade test ==='
    $env:OREO_EXT_TEST_TYPED_API = $technoOnly
    $out = cargo test -p vera20k-core --lib -- --exact sim::ext_native::tests::typed_csharp_facade_roundtrip 2>&1
    $code = $LASTEXITCODE
    Remove-Item Env:OREO_EXT_TEST_TYPED_API -ErrorAction SilentlyContinue
if ($code -ne 0) { $out | Out-Host; throw 'ext_native typed C# SDK facade test failed' }
Show-TestLines ($out -join "`n")

Write-Host '=== ext_native Round47 deterministic RNG + Scripts= (NativeAOT) ==='
$env:OREO_EXT_TEST_ROUND47_NATIVE = $round47Native
$out = cargo test -p vera20k-core --lib -- --exact sim::ext_native::tests::round47_rng_and_scripts_native 2>&1
$code = $LASTEXITCODE
Remove-Item Env:OREO_EXT_TEST_ROUND47_NATIVE -ErrorAction SilentlyContinue
if ($code -ne 0) { $out | Out-Host; throw 'ext_native Round47 NativeAOT RNG/Scripts test failed' }
Show-TestLines ($out -join "`n")

Write-Host '=== ext_native Round47 deterministic RNG + Scripts= (CoreCLR bridge) ==='
$env:OREO_EXT_TEST_ROUND47_CORECLR = $round47Manifest
$out = cargo test -p vera20k-core --lib -- --exact sim::ext_native::tests::round47_rng_and_scripts_coreclr 2>&1
$code = $LASTEXITCODE
Remove-Item Env:OREO_EXT_TEST_ROUND47_CORECLR -ErrorAction SilentlyContinue
if ($code -ne 0) { $out | Out-Host; throw 'ext_native Round47 CoreCLR RNG/Scripts test failed' }
Show-TestLines ($out -join "`n")

Write-Host '=== ext_native typed-action matrix ==='
$env:OREO_EXT_TEST_TYPED_MATRIX = $typedMatrix
$out = cargo test -p vera20k-core --lib -- --exact sim::ext_native::tests::typed_action_matrix 2>&1
$code = $LASTEXITCODE
Remove-Item Env:OREO_EXT_TEST_TYPED_MATRIX -ErrorAction SilentlyContinue
if ($code -ne 0) { $out | Out-Host; throw 'ext_native typed-action matrix test failed' }
Show-TestLines ($out -join "`n")

Write-Host '=== ext_native auto-host Anim/Bullet/SuperWeapon Scripts= test ==='
$env:OREO_EXT_TEST_SCRIPT_CATEGORIES = $scriptCategories
$out = cargo test -p vera20k-core --lib -- --exact sim::ext_native::tests::script_categories_auto_host 2>&1
$code = $LASTEXITCODE
Remove-Item Env:OREO_EXT_TEST_SCRIPT_CATEGORIES -ErrorAction SilentlyContinue
if ($code -ne 0) { $out | Out-Host; throw 'ext_native auto-host category scripts test failed' }
Show-TestLines ($out -join "`n")

    Write-Host '=== ext_native [OreoObjectExtension] automatic per-object extension (NativeAOT, writes state baseline) ==='
    $objectExtStateDir = Join-Path $artifacts 'object-extension-r55'
    New-Item -ItemType Directory -Force -Path $objectExtStateDir | Out-Null
    $objectExtStateFile = Join-Path $objectExtStateDir 'state-native.bin'
    if (Test-Path $objectExtStateFile) { Remove-Item -Force $objectExtStateFile }
    $env:OREO_EXT_TEST_OBJECT_EXT = $objectExtNative
    $env:OREO_EXT_TEST_OBJECT_EXT_STATE_OUT = $objectExtStateFile
    $out = cargo test -p vera20k-core --lib -- --exact sim::ext_native::tests::object_extension_roundtrip 2>&1
    $code = $LASTEXITCODE
    Remove-Item Env:OREO_EXT_TEST_OBJECT_EXT, Env:OREO_EXT_TEST_OBJECT_EXT_STATE_OUT -ErrorAction SilentlyContinue
    if ($code -ne 0) { $out | Out-Host; throw 'ext_native object extension NativeAOT test failed' }
    Show-TestLines ($out -join "`n")

    Write-Host '=== ext_native [OreoObjectExtension] automatic per-object extension (CoreCLR bridge, bytes == NativeAOT) ==='
    $env:OREO_EXT_TEST_OBJECT_EXT_CORECLR = $objectExtManifest
    $env:OREO_EXT_TEST_OBJECT_EXT_NATIVE_STATE = $objectExtStateFile
    $out = cargo test -p vera20k-core --lib -- --exact sim::ext_native::tests::object_extension_roundtrip_coreclr 2>&1
    $code = $LASTEXITCODE
    Remove-Item Env:OREO_EXT_TEST_OBJECT_EXT_CORECLR, Env:OREO_EXT_TEST_OBJECT_EXT_NATIVE_STATE -ErrorAction SilentlyContinue
    if ($code -ne 0) { $out | Out-Host; throw 'ext_native object extension CoreCLR test failed' }
    Show-TestLines ($out -join "`n")
    if (-not (Test-Path $objectExtStateFile)) { throw 'object extension NativeAOT state baseline was not written' }

    Write-Host '=== ext_native [OreoTypeExtension]/[OreoIni] strongly typed INI (NativeAOT, writes credits/hash/state baseline) ==='
    $typedIniDir = Join-Path $artifacts 'typed-ini-r57'
    New-Item -ItemType Directory -Force -Path $typedIniDir | Out-Null
    $typedIniBaselineFile = Join-Path $typedIniDir 'baseline-native.txt'
    if (Test-Path $typedIniBaselineFile) { Remove-Item -Force $typedIniBaselineFile }
    $env:OREO_EXT_TEST_TYPED_INI = $typedIniNative
    $env:OREO_EXT_TEST_TYPED_INI_BASELINE_OUT = $typedIniBaselineFile
    $out = cargo test -p vera20k-core --lib -- --exact sim::ext_native::tests::typed_ini_type_extensions_roundtrip 2>&1
    $code = $LASTEXITCODE
    Remove-Item Env:OREO_EXT_TEST_TYPED_INI, Env:OREO_EXT_TEST_TYPED_INI_BASELINE_OUT -ErrorAction SilentlyContinue
    if ($code -ne 0) { $out | Out-Host; throw 'ext_native typed INI NativeAOT test failed' }
    Show-TestLines ($out -join "`n")
    if (-not (Test-Path $typedIniBaselineFile)) { throw 'typed INI NativeAOT credits/hash/state baseline was not written' }

    Write-Host '=== ext_native [OreoTypeExtension]/[OreoIni] strongly typed INI (CoreCLR bridge, credits/hash/bytes == NativeAOT) ==='
    $env:OREO_EXT_TEST_TYPED_INI_CORECLR = $typedIniManifest
    $env:OREO_EXT_TEST_TYPED_INI_NATIVE_BASELINE = $typedIniBaselineFile
    $out = cargo test -p vera20k-core --lib -- --exact sim::ext_native::tests::typed_ini_type_extensions_roundtrip_coreclr 2>&1
    $code = $LASTEXITCODE
    Remove-Item Env:OREO_EXT_TEST_TYPED_INI_CORECLR, Env:OREO_EXT_TEST_TYPED_INI_NATIVE_BASELINE -ErrorAction SilentlyContinue
    if ($code -ne 0) { $out | Out-Host; throw 'ext_native typed INI CoreCLR test failed' }
    Show-TestLines ($out -join "`n")

    Write-Host '=== ext_native decision hooks world-context test ==='
    $env:OREO_EXT_TEST_DECISION_HOOKS = $technoOnly
    $out = cargo test -p vera20k-core --lib -- --exact sim::ext_native::tests::decision_hooks_have_world_context 2>&1
    $code = $LASTEXITCODE
    Remove-Item Env:OREO_EXT_TEST_DECISION_HOOKS -ErrorAction SilentlyContinue
    if ($code -ne 0) { $out | Out-Host; throw 'ext_native decision hooks world-context test failed' }
    Show-TestLines ($out -join "`n")

    Write-Host '=== ext_native D11 multi-pack sequential chain (native A;B) ==='
    $env:OREO_EXT_TEST_CHAIN_NATIVE = "$chainA;$chainB"
    $out = cargo test -p vera20k-core --lib -- --exact sim::ext_native::tests::multi_pack_sequential_chain_native 2>&1
    $code = $LASTEXITCODE
    Remove-Item Env:OREO_EXT_TEST_CHAIN_NATIVE -ErrorAction SilentlyContinue
    if ($code -ne 0) { $out | Out-Host; throw 'ext_native D11 native multi-pack chain test failed' }
    Show-TestLines ($out -join "`n")

    Write-Host '=== ext_native D11 multi-pack sequential chain (CoreCLR bridge) ==='
    $env:OREO_EXT_TEST_CHAIN_MANIFEST = $chainManifest
    $out = cargo test -p vera20k-core --lib -- --exact sim::ext_native::tests::multi_pack_sequential_chain_coreclr_bridge 2>&1
    $code = $LASTEXITCODE
    Remove-Item Env:OREO_EXT_TEST_CHAIN_MANIFEST -ErrorAction SilentlyContinue
    if ($code -ne 0) { $out | Out-Host; throw 'ext_native D11 CoreCLR bridge multi-pack chain test failed' }
    Show-TestLines ($out -join "`n")

    Write-Host '=== ext_native type-binding auto-attach test ==='
    $env:OREO_EXT_TEST_TYPE_BINDING = $scriptsPack
    $out = cargo test -p vera20k-core --lib -- --exact sim::ext_native::tests::type_binding_auto_attach_by_type_name 2>&1
    $code = $LASTEXITCODE
    Remove-Item Env:OREO_EXT_TEST_TYPE_BINDING -ErrorAction SilentlyContinue
    if ($code -ne 0) { $out | Out-Host; throw 'ext_native type-binding auto-attach test failed' }
    Show-TestLines ($out -join "`n")

    Write-Host '=== ext_native runtime-skip type-only pack test ==='
    $env:OREO_EXT_TEST_TYPE_ONLY = $typeBindingOnly
    $out = cargo test -p vera20k-core --lib -- --exact sim::ext_native::tests::runtime_skip_type_bound_pack 2>&1
    $code = $LASTEXITCODE
    Remove-Item Env:OREO_EXT_TEST_TYPE_ONLY -ErrorAction SilentlyContinue
    if ($code -ne 0) { $out | Out-Host; throw 'ext_native runtime-skip type-only pack test failed' }
    Show-TestLines ($out -join "`n")

    if ($Full) {
        Write-Host '=== full Oreo core lib test suite ==='
        $out = cargo test -p vera20k-core --lib 2>&1
        $code = $LASTEXITCODE
        $out | Set-Content (Join-Path $artifacts 'engine-full-test.log')
        $result = ($out | Select-String -Pattern '^test result:' | Select-Object -Last 1).Line
        Write-Host $result
        if ($result -match '(\d+) passed; (\d+) failed') {
            $passed = [int]$Matches[1]
            $failed = [int]$Matches[2]
            Write-Host ("full suite: {0} passed / {1} failed (known baseline: 11)" -f $passed, $failed)
            if ($failed -gt 11) { throw "full suite has $failed failures, above the known baseline of 11" }
        } elseif ($code -ne 0) {
            throw 'full core test suite failed without a parsable result line'
        }
    }
    Write-Host '=== ENGINE REGRESSION CHECKS PASSED ==='
    exit 0
} finally {
    Pop-Location
    Remove-Item Env:OREO_EXT_TEST_RUNTIME, Env:OREO_EXT_TEST_MANIFEST, Env:OREO_EXT_TEST_ACTION_PROBE, Env:OREO_EXT_TEST_FRAME_ONLY, Env:OREO_EXT_TEST_SCRIPTS, Env:OREO_EXT_TEST_MODS_PACK, Env:OREO_EXT_TEST_SAFE_DISPATCH, Env:OREO_EXT_TEST_TYPED_API, Env:OREO_EXT_TEST_ROUND47_NATIVE, Env:OREO_EXT_TEST_ROUND47_CORECLR, Env:OREO_EXT_TEST_TYPED_MATRIX, Env:OREO_EXT_TEST_SCRIPT_CATEGORIES, Env:OREO_EXT_TEST_OBJECT_EXT, Env:OREO_EXT_TEST_OBJECT_EXT_CORECLR, Env:OREO_EXT_TEST_OBJECT_EXT_STATE_OUT, Env:OREO_EXT_TEST_OBJECT_EXT_NATIVE_STATE, Env:OREO_EXT_TEST_TYPED_INI, Env:OREO_EXT_TEST_TYPED_INI_CORECLR, Env:OREO_EXT_TEST_TYPED_INI_BASELINE_OUT, Env:OREO_EXT_TEST_TYPED_INI_NATIVE_BASELINE, Env:OREO_EXT_TEST_DECISION_HOOKS, Env:OREO_EXT_TEST_TYPE_BINDING, Env:OREO_EXT_TEST_TYPE_ONLY, Env:OREO_EXT_TEST_CHAIN_NATIVE, Env:OREO_EXT_TEST_CHAIN_MANIFEST -ErrorAction SilentlyContinue
}

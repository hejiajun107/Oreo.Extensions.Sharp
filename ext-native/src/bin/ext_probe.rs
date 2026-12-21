//! M0 probe: loads one or more Oreo extension runtimes, exercises the
//! describe/initialize/dispatch/save/load/shutdown ABI, and checks that a
//! saved state restores deterministically.
//!
//! Discovery semantics (D6): unlike the engine, `ext_probe` never auto-scans
//! the current directory and ignores `OREO_NATIVE_EXTENSIONS*`; it only loads
//! what `--manifest <path>`, `--mods-dir <dir>` or an explicit DLL path list
//! selects. `--mods-dir` scans `<dir>/<Mod>/extensions/manifest.json` sorted
//! by path and skips broken manifests with a `manifest skipped:` diagnostic,
//! matching the engine's fail-open `Mods/` scan; if no valid manifest remains
//! the probe fails. `--manifest` stays strict: one bad manifest is an error.
//! A runtime that fails to load is reported as `load failed: ...` and makes
//! the probe exit non-zero instead of panicking or dereferencing NULL.
//!
//! Manifest hashes: `sha256` on a nativeaot runtime entry covers its `path`.
//! CoreCLR entries must not use a single `sha256` (which only covered the
//! first pack); instead they may declare `hashes`, a map of manifest-relative
//! bridge/pack path -> 64-hex SHA-256, which must cover the bridge and every
//! pack exactly. Omitting `hashes` keeps the prototype's "unverified" behavior
//! for existing manifests. Round 64 (D6) extends `hashes` additively: entries
//! may also name the effective `runtimeconfig.json`, each pack's
//! `<stem>.deps.json` and the managed runtime assets those manifests list
//! beside the pack (verified when declared), and runtime-level
//! `"integrity": "strict"` makes that whole closure mandatory.

use oreo_ext_native::{
    BulletDetonatePayload, LaunchPayload, LaunchResult, LoadedRuntime, LogicFramePayload,
    ObjectCreatedPayload, OreoHookCall, OreoHostApi, ProjectileFramePayload,
    ProjectileFrameResult, SubjectHookPayload, SuperWeaponLaunchPayload, TakeDamagePayload,
    TakeDamageResult, TechnoFireAtPayload, TechnoReceiveDamagePayload,
    TechnoReceiveDamageResult,
};
use serde::Deserialize;
use sha2::{Digest, Sha256};
use std::collections::BTreeMap;
use std::ffi::c_void;
use std::path::{Path, PathBuf};
use std::sync::atomic::{AtomicI32, AtomicI64, Ordering};

static FRAME: AtomicI32 = AtomicI32::new(0);
static FAKE_HEALTH: AtomicI64 = AtomicI64::new(123);
static FAKE_AMMO: AtomicI64 = AtomicI64::new(30);
static FAKE_MISSION: AtomicI64 = AtomicI64::new(2);
// Stored rank code (0/1/2); host_get exposes the engine's raw 0/100/200 form,
// matching the real host contract used by TypedApi.Techno.Rank.
static FAKE_RANK: AtomicI64 = AtomicI64::new(0);
static FAKE_OWNER: AtomicI64 = AtomicI64::new(140737488355329);

unsafe extern "C" fn host_frame(_ctx: *mut std::ffi::c_void) -> i32 {
    FRAME.fetch_add(1, Ordering::SeqCst) + 1
}

unsafe extern "C" fn host_random(_ctx: *mut std::ffi::c_void, lo: i32, hi: i32) -> i32 {
    if lo > hi {
        return lo;
    }
    // Deterministic smoke RNG, sufficient for the M0 probe.
    let span = (hi as i64 - lo as i64 + 1).max(1);
    lo.wrapping_add((FRAME.load(Ordering::SeqCst) as i64 % span) as i32)
}

unsafe extern "C" fn host_log(_ctx: *mut std::ffi::c_void, level: i32, utf8: *const u8, len: u32) {
    let bytes = unsafe { std::slice::from_raw_parts(utf8, len as usize) };
    println!("[host log level={level}] {}", String::from_utf8_lossy(bytes));
}

unsafe extern "C" fn host_get(
    _ctx: *mut std::ffi::c_void,
    subject: u64,
    property: i32,
    out: *mut i64,
) -> i32 {
    if out.is_null() {
        return 1;
    }
    // Prototype host property: report a stable fake health for the probe's
    // synthetic subject 42 so the C# Host API path is exercised.
    if subject == 42 {
        let value = match property {
            0 => 281474976710657i64,
            1 => FAKE_OWNER.load(Ordering::Relaxed),
            2 => 3,
            3 => FAKE_HEALTH.load(Ordering::Relaxed),
            4 => 500,
            5 => 40,
            6 => 1000,
            7 => 2000,
            8 => 300,
            9 => 3,
            12 => FAKE_MISSION.load(Ordering::Relaxed),
            13 => 42,
            14 => FAKE_RANK.load(Ordering::Relaxed) * 100,
            16 => FAKE_AMMO.load(Ordering::Relaxed),
            25 => 1,
            _ => return 1,
        };
        unsafe {
            *out = value;
        }
        return 0;
    }
    1
}

unsafe extern "C" fn host_set(
    _ctx: *mut std::ffi::c_void,
    subject: u64,
    property: i32,
    value: i64,
) -> i32 {
    if subject == 42 && property == 3 {
        FAKE_HEALTH.store(value, Ordering::Relaxed);
        return 0;
    }
    if subject == 42 && property == 16 {
        FAKE_AMMO.store(value, Ordering::Relaxed);
        return 0;
    }
    if subject == 42 && property == 5 {
        FAKE_HEALTH.store(value * 500 / 100, Ordering::Relaxed);
        return 0;
    }
    if subject == 42 && property == 12 {
        FAKE_MISSION.store(value, Ordering::Relaxed);
        return 0;
    }
    if subject == 42 && property == 14 {
        FAKE_RANK.store(value, Ordering::Relaxed);
        return 0;
    }
    if subject == 42 && property == 1 {
        FAKE_OWNER.store(value, Ordering::Relaxed);
        return 0;
    }
    1
}

unsafe extern "C" fn host_modify(
    _ctx: *mut std::ffi::c_void,
    subject: u64,
    property: i32,
    op: i32,
    _value: i64,
    _frames: i32,
    _source: u64,
    _group: i32,
    result: *mut i64,
) -> i32 {
    if subject == 42 && (38..=43).contains(&property) && (0..=2).contains(&op) {
        if !result.is_null() {
            unsafe {
                *result = 77;
            }
        }
        return 0;
    }
    3
}

unsafe extern "C" fn host_action(
    _ctx: *mut std::ffi::c_void,
    action: i32,
    target: u64,
    value: i64,
    result: *mut i64,
) -> i32 {
    if target == 42 && action == 1007 {
        let updated = FAKE_HEALTH.load(Ordering::Relaxed) + value;
        FAKE_HEALTH.store(updated, Ordering::Relaxed);
        if !result.is_null() {
            unsafe {
                *result = updated;
            }
        }
        return 0;
    }
    if action == 1015 && (target & (1 << 47)) != 0 {
        let updated = 5000 + value;
        if !result.is_null() {
            unsafe {
                *result = updated;
            }
        }
        return 0;
    }
    if action == 1009 && target == 42 {
        if !result.is_null() {
            unsafe {
                *result = value;
            }
        }
        return 0;
    }
    if action == 1004 && target == 42 {
        if !result.is_null() {
            unsafe {
                *result = 1;
            }
        }
        return 0;
    }
    if (action == 1005 || action == 1006) && target == 42 {
        if !result.is_null() {
            unsafe {
                *result = 1;
            }
        }
        return 0;
    }
    if action == 1010 && target == 42 {
        if !result.is_null() {
            unsafe {
                *result = 1;
            }
        }
        return 0;
    }
    if action == 1026 && target == 0x0002_0000_000A_000A {
        if !result.is_null() {
            unsafe {
                *result = 1;
            }
        }
        return 0;
    }
    if action == 1035 && target == 42 {
        if !result.is_null() {
            unsafe {
                *result = 1;
            }
        }
        return 0;
    }
    if action == 1000 && target == 42 {
        if !result.is_null() {
            unsafe {
                *result = 1;
            }
        }
        return 0;
    }
    if action == 1002 && target == 0x0002_0000_000A_000A {
        if !result.is_null() {
            unsafe {
                *result = 1;
            }
        }
        return 0;
    }
    if action == 1003 && target == 42 {
        if !result.is_null() {
            unsafe {
                *result = 1;
            }
        }
        return 0;
    }
    if action == 1001 && target == 0x0000_8000_0000_0000 {
        if !result.is_null() {
            unsafe {
                *result = 1;
            }
        }
        return 0;
    }
    if action == 1008 && target == 0x0002_0000_000A_000A {
        if !result.is_null() {
            unsafe {
                *result = 1;
            }
        }
        return 0;
    }
    if action == 1024 {
        if !result.is_null() {
            unsafe {
                *result = 1;
            }
        }
        return 0;
    }
    if action == 1022 && target == 42 {
        if !result.is_null() {
            unsafe {
                *result = 1;
            }
        }
        return 0;
    }
    if action == 1016 && target == 0x0000_8000_0000_0000 {
        if !result.is_null() {
            unsafe {
                *result = 1;
            }
        }
        return 0;
    }
    if action == 1017 && target == 42 {
        if !result.is_null() {
            unsafe {
                *result = 1;
            }
        }
        return 0;
    }
    if action == 1034 {
        if !result.is_null() {
            unsafe {
                *result = value;
            }
        }
        return 0;
    }
    1
}

fn hook(id: u32) -> OreoHookCall {
    OreoHookCall {
        hook_id: id,
        ..OreoHookCall::default()
    }
}

fn legacy_launch_payload(
    subject: u64,
    source: u64,
    target: u64,
    cell: u64,
    weapon_index: i32,
    warhead_index: i32,
    projectile_type_index: i32,
) -> LaunchPayload {
    LaunchPayload {
        subject,
        source,
        target,
        cell,
        weapon_index,
        warhead_index,
        projectile_type_index,
        padding: 0,
        data0: 0,
        data1: 0,
        flags: 0,
        origin_x: 0,
        origin_y: 0,
        origin_z: 0,
    }
}

fn empty_launch_result() -> LaunchResult {
    LaunchResult {
        kind: 0,
        point_count: 0,
        speed: 0,
        param0: 0,
        param1: 0,
        points: [0; 48],
        handled: 0,
        padding: 0,
    }
}

// D11 sequential-chain expectations. The sample chain packs contain the
// components Alpha (pack A), then Beta and Gamma (pack B, registration order).
// These helpers simulate the expected result in that order for whichever
// subset of components the loaded runtime exposes (single native pack or the
// two-pack CoreCLR bridge).
fn expected_chain_damage(
    hook_id: u32,
    mut damage: i64,
    alpha: bool,
    beta: bool,
    gamma: bool,
) -> (i64, u32) {
    let mut handled = false;
    if alpha {
        if hook_id == 16 {
            if damage == 100 {
                damage = 90;
                handled = true;
            } else if damage == 70 {
                damage = 60;
                handled = true;
            }
        } else if damage == 100 {
            damage = 80;
            handled = true;
        } else if damage == 70 {
            damage = 50;
            handled = true;
        }
    }
    if hook_id == 16 {
        if beta && handled && damage == 90 {
            damage = 85;
            handled = true;
        }
        if gamma && handled && damage == 85 {
            damage = 80;
            handled = true;
        }
    } else {
        if beta && handled && damage == 80 {
            damage = 75;
            handled = true;
        }
        if gamma && handled && damage == 75 {
            damage = 70;
            handled = true;
        }
    }
    (damage, u32::from(handled))
}

fn expected_chain_projectile(
    elapsed: i64,
    alpha: bool,
    beta: bool,
    gamma: bool,
) -> ProjectileFrameResult {
    let mut expected = ProjectileFrameResult::default();
    if alpha && expected.handled == 0 {
        if elapsed == 11 {
            expected.flags = 2;
            expected.velocity_x = 3 << 16;
            expected.velocity_y = 4 << 16;
            expected.velocity_z = 5 << 16;
            expected.position_x = 111;
            expected.position_y = 222;
            expected.position_z = 333;
            expected.data0 = 0x1234;
            expected.data1 = 0;
            expected.handled = 1;
        } else if elapsed == 12 {
            expected.flags = 1;
            expected.velocity_x = 7 << 16;
            expected.velocity_y = 8 << 16;
            expected.velocity_z = 9 << 16;
            expected.position_x = 10;
            expected.position_y = 20;
            expected.position_z = 30;
            expected.data0 = 0xAA;
            expected.data1 = 0xBB;
            expected.handled = 1;
        }
    }
    if beta && expected.handled != 0 && expected.flags == 2 {
        expected.flags |= 4;
        expected.velocity_y += 1 << 16;
        expected.position_x = 444;
        expected.data1 = 0xBEEF;
        expected.handled = 1;
    }
    if gamma && expected.handled != 0 && (expected.flags & 4) != 0 {
        expected.velocity_z += 1 << 16;
        expected.position_z = 555;
        expected.data0 = 0x5678;
        expected.handled = 1;
    }
    expected
}

fn expected_chain_launch(source: u64, alpha: bool, beta: bool, gamma: bool) -> LaunchResult {
    let mut expected = empty_launch_result();
    if alpha && expected.handled == 0 {
        if source == 101 {
            expected.kind = 3;
            expected.point_count = 2;
            expected.speed = 65536;
            expected.param0 = 11;
            expected.param1 = 22;
            expected.points[0] = 100;
            expected.points[1] = 200;
            expected.points[2] = 300;
            expected.points[3] = 400;
            expected.points[4] = 500;
            expected.points[5] = 600;
            expected.handled = 1;
        } else if source == 102 {
            expected.kind = 1;
            expected.point_count = 1;
            expected.speed = 0;
            expected.param0 = 7;
            expected.param1 = 8;
            expected.points[0] = 9;
            expected.points[1] = 10;
            expected.points[2] = 11;
            expected.handled = 1;
        }
    }
    if beta && expected.handled != 0 && expected.kind == 3 {
        expected.speed += 32768;
        expected.param1 = 33;
        expected.points[3] += 50;
        expected.handled = 1;
    }
    if gamma && expected.handled != 0 && expected.kind == 3 && expected.param1 == 33 {
        expected.points[4] += 25;
        expected.param0 = 12;
        expected.handled = 1;
    }
    expected
}

fn probe_damage(
    runtime: &LoadedRuntime,
    hook_id: u32,
    subject: u64,
    damage: i64,
) -> (i64, u32, i32) {
    if hook_id == 16 {
        let mut payload = TechnoReceiveDamagePayload {
            subject,
            attacker: 7,
            warhead: 0,
            damage,
            distance: 0,
            ignore_defenses: 0,
            prevent_passenger_escape: 0,
            attacking_house: 0,
        };
        let mut result = TechnoReceiveDamageResult {
            damage,
            ..Default::default()
        };
        let mut call = OreoHookCall {
            hook_id,
            payload_size: std::mem::size_of::<TechnoReceiveDamagePayload>() as u32,
            result_cap: std::mem::size_of::<TechnoReceiveDamageResult>() as u32,
            payload: (&mut payload as *mut TechnoReceiveDamagePayload).cast::<c_void>(),
            result: (&mut result as *mut TechnoReceiveDamageResult).cast::<c_void>(),
            ..OreoHookCall::default()
        };
        let status = runtime.dispatch(&mut call);
        (result.damage, result.handled, status)
    } else {
        let mut payload = TakeDamagePayload {
            subject,
            attacker: 7,
            warhead: 0,
            damage,
        };
        let mut result = TakeDamageResult {
            damage,
            ..Default::default()
        };
        let mut call = OreoHookCall {
            hook_id,
            payload_size: std::mem::size_of::<TakeDamagePayload>() as u32,
            result_cap: std::mem::size_of::<TakeDamageResult>() as u32,
            payload: (&mut payload as *mut TakeDamagePayload).cast::<c_void>(),
            result: (&mut result as *mut TakeDamageResult).cast::<c_void>(),
            ..OreoHookCall::default()
        };
        let status = runtime.dispatch(&mut call);
        (result.damage, result.handled, status)
    }
}

fn probe_chain_damage(runtime: &LoadedRuntime, hook_id: u32, damage: i64) -> (i64, u32, i32) {
    probe_damage(runtime, hook_id, 42, damage)
}

fn probe_projectile(
    runtime: &LoadedRuntime,
    subject: u64,
    elapsed: i64,
) -> (ProjectileFrameResult, i32) {
    let mut payload = ProjectileFramePayload {
        subject,
        elapsed,
        x: 100,
        y: 200,
        z: 300,
        padding: 0,
    };
    let mut result = ProjectileFrameResult::default();
    let mut call = OreoHookCall {
        hook_id: 22,
        payload_size: std::mem::size_of::<ProjectileFramePayload>() as u32,
        result_cap: std::mem::size_of::<ProjectileFrameResult>() as u32,
        payload: (&mut payload as *mut ProjectileFramePayload).cast::<c_void>(),
        result: (&mut result as *mut ProjectileFrameResult).cast::<c_void>(),
        ..OreoHookCall::default()
    };
    let status = runtime.dispatch(&mut call);
    (result, status)
}

fn probe_chain_projectile(runtime: &LoadedRuntime, elapsed: i64) -> (ProjectileFrameResult, i32) {
    probe_projectile(runtime, 7, elapsed)
}

fn probe_launch(runtime: &LoadedRuntime, mut payload: LaunchPayload) -> (LaunchResult, i32) {
    let mut result = empty_launch_result();
    let mut call = OreoHookCall {
        hook_id: 23,
        payload_size: std::mem::size_of::<LaunchPayload>() as u32,
        result_cap: std::mem::size_of::<LaunchResult>() as u32,
        payload: (&mut payload as *mut LaunchPayload).cast::<c_void>(),
        result: (&mut result as *mut LaunchResult).cast::<c_void>(),
        ..OreoHookCall::default()
    };
    let status = runtime.dispatch(&mut call);
    (result, status)
}

fn probe_chain_launch(runtime: &LoadedRuntime, source: u64) -> (LaunchResult, i32) {
    probe_launch(
        runtime,
        legacy_launch_payload(7, source, 9, 0, -1, -1, -1),
    )
}

fn sha256_file(path: &Path) -> Result<String, String> {
    let bytes = std::fs::read(path).map_err(|error| format!("read {}: {error}", path.display()))?;
    let mut hasher = Sha256::new();
    hasher.update(&bytes);
    Ok(format!("{:x}", hasher.finalize()))
}

#[derive(Debug, Clone)]
struct CoreClrPlan {
    packs: Vec<PathBuf>,
    runtimeconfig: PathBuf,
    /// Bundled `runtime/{host/fxr,shared}` beside the manifest, if present.
    bundled_runtime: Option<(PathBuf, PathBuf)>,
    /// Complete per-artifact hash coverage (bridge first, then every pack)
    /// from the manifest's `hashes` map. Empty means no hashes were declared.
    hashes: Vec<(PathBuf, String)>,
    /// Round 64 (D6): `"integrity": "strict"` was declared, so `hashes`
    /// covers the full load-time closure (runtimeconfig, deps manifests and
    /// their managed dependency assemblies included).
    strict: bool,
}

fn run_one(
    path: &PathBuf,
    expected: &[ManifestComponent],
    expected_sha256: Option<&str>,
    coreclr: Option<&CoreClrPlan>,
) -> bool {
    println!("== loading {} ==", path.display());
    if let Some(coreclr) = coreclr {
        // SAFETY: the probe runs one runtime at a time on one thread; the
        // bridge reads these variables while loading the managed pack.
        let layout = if std::env::var_os("OREO_HOSTFXR").is_some()
            || std::env::var_os("DOTNET_ROOT").is_some()
        {
            "explicit-env"
        } else if let Some((runtime, hostfxr)) = &coreclr.bundled_runtime {
            unsafe {
                std::env::set_var("DOTNET_ROOT", runtime);
                std::env::set_var("OREO_HOSTFXR", hostfxr);
            }
            "self-contained"
        } else {
            "framework-dependent"
        };
        unsafe {
            let packs = coreclr
                .packs
                .iter()
                .map(|pack| pack.to_string_lossy().into_owned())
                .collect::<Vec<_>>()
                .join(";");
            std::env::set_var("OREO_CORECLR_PACK", packs);
            std::env::set_var("OREO_CORECLR_RUNTIMECONFIG", &coreclr.runtimeconfig);
        }
        println!(
            "coreclr layout={} packs={} runtimeconfig={}",
            layout,
            coreclr
                .packs
                .iter()
                .map(|pack| pack.display().to_string())
                .collect::<Vec<_>>()
                .join(";"),
            coreclr.runtimeconfig.display()
        );
    }
    if let Some(expected_sha256) = expected_sha256 {
        // `sha256` on a CoreCLR entry is rejected while parsing the manifest:
        // it only ever covered the first pack. CoreCLR coverage comes from the
        // complete `hashes` map verified below.
        match sha256_file(path) {
            Ok(actual) if actual == expected_sha256 => {
                println!("manifest sha256 verified: {actual}");
            }
            Ok(actual) => {
                println!("manifest sha256 mismatch: expected={expected_sha256} actual={actual}");
                return false;
            }
            Err(error) => {
                println!("manifest sha256 failed: {error}");
                return false;
            }
        }
    }
    if let Some(coreclr) = coreclr {
        if !coreclr.hashes.is_empty() {
            for (artifact, expected) in &coreclr.hashes {
                match sha256_file(artifact) {
                    Ok(actual) if actual == *expected => {
                        println!("manifest sha256 verified for {}: {actual}", artifact.display());
                    }
                    Ok(actual) => {
                        println!(
                            "manifest sha256 mismatch for {}: expected={expected} actual={actual}",
                            artifact.display()
                        );
                        return false;
                    }
                    Err(error) => {
                        println!("manifest sha256 failed for {}: {error}", artifact.display());
                        return false;
                    }
                }
            }
            let required_artifacts = coreclr.packs.len() + 1;
            if !coreclr.strict && coreclr.hashes.len() == required_artifacts {
                // Legacy coverage: keep the historical probe line.
                println!(
                    "manifest hashes verified: {} artifact(s) (bridge + all packs)",
                    coreclr.hashes.len()
                );
            } else {
                println!(
                    "manifest hashes verified: {} artifact(s) ({})",
                    coreclr.hashes.len(),
                    if coreclr.strict {
                        "strict integrity closure: bridge + packs + runtimeconfig + deps + dependencies"
                    } else {
                        "bridge + packs + declared runtimeconfig/deps/dependencies"
                    }
                );
            }
        } else {
            println!("manifest hashes: none declared (artifacts not hash-verified)");
        }
    }
    let runtime = match unsafe { LoadedRuntime::load(path) } {
        Ok(runtime) => runtime,
        Err(error) => {
            println!("load failed: {error}");
            return false;
        }
    };
    let d = runtime.descriptor();
    println!(
        "runtime={} version={} abi={}.{} backend={} components={}",
        runtime.runtime_id(),
        runtime.runtime_version(),
        d.abi_major,
        d.abi_minor,
        d.backend_kind,
        d.component_count
    );
    let components = runtime.components();
    for (id, ver, flags, schema) in &components {
        println!("  component id={id} version={ver} schema={schema} flags={flags:#x}");
    }
    if !expected.is_empty() {
        let mut declared: Vec<(String, String, u32)> = expected
            .iter()
            .map(|component| {
                (
                    component.id.clone(),
                    component.version.clone(),
                    component.schema.max(0) as u32,
                )
            })
            .collect();
        let mut actual: Vec<(String, String, u32)> = components
            .iter()
            .map(|(id, version, _, schema)| (id.clone(), version.clone(), *schema))
            .collect();
        declared.sort();
        actual.sort();
        let matches = declared.len() == actual.len()
            && declared.iter().zip(actual.iter()).all(|(declared, actual)| {
                declared.0 == actual.0
                    && declared.1 == actual.1
                    && (declared.2 == 0 || declared.2 == actual.2)
            });
        if !matches {
            println!("manifest components mismatch: declared={declared:?} actual={actual:?}");
            return false;
        }
        println!("manifest components verified: {} component(s)", declared.len());
    }

    let mut host = OreoHostApi::new();
    host.frame = Some(host_frame);
    host.random = Some(host_random);
    host.log = Some(host_log);
    host.get = Some(host_get);
    host.set = Some(host_set);
    host.action = Some(host_action);
    host.modify = Some(host_modify);

    let init = runtime.initialize(&mut host);
    println!("initialize -> {init}");
    if init != 0 {
        return false;
    }

    for _ in 0..3 {
        let mut call = hook(1); // FrameEnd smoke hook
        let status = runtime.dispatch(&mut call);
        if status != 0 {
            println!("dispatch(FrameEnd) -> {status}");
            return false;
        }
    }
    // Hooks 2/3 (ScenarioStart/ScenarioEnd) are deferred: no engine callsite
    // exists, and they are not part of the schema hooks[] list (D19).

    // Decision hook 16: DP-style raw incoming damage at the receiver entry.
    let mut payload = TechnoReceiveDamagePayload {
        subject: 42,
        attacker: 7,
        warhead: 0,
        damage: 10,
        distance: 0,
        ignore_defenses: 0,
        prevent_passenger_escape: 0,
        attacking_house: 0,
    };
    let mut decision = TechnoReceiveDamageResult { damage: 10, ..Default::default() };
    let mut call = OreoHookCall {
        hook_id: 16,
        payload_size: std::mem::size_of::<TechnoReceiveDamagePayload>() as u32,
        result_cap: std::mem::size_of::<TechnoReceiveDamageResult>() as u32,
        payload: (&mut payload as *mut TechnoReceiveDamagePayload).cast::<c_void>(),
        result: (&mut decision as *mut TechnoReceiveDamageResult).cast::<c_void>(),
        ..OreoHookCall::default()
    };
    let decision_status = runtime.dispatch(&mut call);
    let has_shield = components
        .iter()
        .any(|(id, _, _, _)| id == "demo.damage.shield");
    println!(
        "TechnoReceiveDamage(10) -> status={decision_status} damage={} handled={}",
        decision.damage, decision.handled
    );
    if has_shield && (decision_status != 0 || decision.handled != 1 || decision.damage != 6) {
        println!("TechnoReceiveDamage decision: FAIL");
        return false;
    }
    if !has_shield && (decision_status != 0 || decision.handled != 0 || decision.damage != 10) {
        println!("TechnoReceiveDamage passthrough: FAIL");
        return false;
    }

    // Decision hook 17: final settled damage before Strength is written.
    let mut take_payload = TakeDamagePayload {
        subject: 42,
        attacker: 7,
        warhead: 0,
        damage: 10,
    };
    let mut take_result = TakeDamageResult { damage: 10, ..Default::default() };
    let mut take_call = OreoHookCall {
        hook_id: 17,
        payload_size: std::mem::size_of::<TakeDamagePayload>() as u32,
        result_cap: std::mem::size_of::<TakeDamageResult>() as u32,
        payload: (&mut take_payload as *mut TakeDamagePayload).cast::<c_void>(),
        result: (&mut take_result as *mut TakeDamageResult).cast::<c_void>(),
        ..OreoHookCall::default()
    };
    let take_status = runtime.dispatch(&mut take_call);
    println!(
        "TakeDamage(10) -> status={take_status} damage={} handled={}",
        take_result.damage, take_result.handled
    );
    if has_shield && (take_status != 0 || take_result.handled != 1 || take_result.damage != 8) {
        println!("TakeDamage decision: FAIL");
        return false;
    }
    if !has_shield && (take_status != 0 || take_result.handled != 0 || take_result.damage != 10) {
        println!("TakeDamage passthrough: FAIL");
        return false;
    }

    // Notification hook 18: pre-fire at the FireAt emission entry.
    let mut fire_payload = TechnoFireAtPayload {
        subject: 42,
        target: 99,
        weapon_index: 1,
        padding: 0,
    };
    let mut fire_call = OreoHookCall {
        hook_id: 18,
        payload_size: std::mem::size_of::<TechnoFireAtPayload>() as u32,
        payload: (&mut fire_payload as *mut TechnoFireAtPayload).cast::<c_void>(),
        ..OreoHookCall::default()
    };
    let fire_status = runtime.dispatch(&mut fire_call);
    println!("TechnoFireAt -> status={fire_status}");
    if fire_status != 0 {
        println!("TechnoFireAt notification: FAIL");
        return false;
    }

    // Per-Techno update / late-update notifications (hooks 6/7).
    let mut subject_payload = SubjectHookPayload { subject: 42 };
    for (id, label) in [
        (6u32, "TechnoUpdate"),
        (7u32, "TechnoLateUpdate"),
        (8u32, "AnimUpdate"),
        (9u32, "AnimLateUpdate"),
        (10u32, "BulletUpdate"),
        (11u32, "BulletLateUpdate"),
        (12u32, "HouseUpdate"),
        (14u32, "TechnoPut"),
        (15u32, "TechnoRemove"),
    ] {
        let mut update_call = OreoHookCall {
            hook_id: id,
            payload_size: std::mem::size_of::<SubjectHookPayload>() as u32,
            payload: (&mut subject_payload as *mut SubjectHookPayload).cast::<c_void>(),
            ..OreoHookCall::default()
        };
        let update_status = runtime.dispatch(&mut update_call);
        println!("{label} -> status={update_status}");
        if update_status != 0 {
            println!("{label} notification: FAIL");
            return false;
        }
    }

    // One more BulletUpdate advances the sample coroutine past WaitFrames(0).
    let mut extra_update_call = OreoHookCall {
        hook_id: 10,
        payload_size: std::mem::size_of::<SubjectHookPayload>() as u32,
        payload: (&mut subject_payload as *mut SubjectHookPayload).cast::<c_void>(),
        ..OreoHookCall::default()
    };
    let extra_update_status = runtime.dispatch(&mut extra_update_call);
    println!("BulletUpdate(+1) -> status={extra_update_status}");
    if extra_update_status != 0 {
        println!("BulletUpdate(+1): FAIL");
        return false;
    }

    let mut super_payload = SuperWeaponLaunchPayload {
        house: 1,
        super_type: 2,
        cell: 3,
        generation: 0,
    };
    let mut super_call = OreoHookCall {
        hook_id: 13,
        payload_size: std::mem::size_of::<SuperWeaponLaunchPayload>() as u32,
        payload: (&mut super_payload as *mut SuperWeaponLaunchPayload).cast::<c_void>(),
        ..OreoHookCall::default()
    };
    let super_status = runtime.dispatch(&mut super_call);
    println!("SuperWeaponLaunch -> status={super_status}");
    if super_status != 0 {
        println!("SuperWeaponLaunch notification: FAIL");
        return false;
    }

    let mut logic_payload = LogicFramePayload { frame: 7 };
    for (hook_id, label) in [(20u32, "LogicUpdate"), (21u32, "LogicLateUpdate")] {
        let mut call = OreoHookCall {
            hook_id,
            payload_size: std::mem::size_of::<LogicFramePayload>() as u32,
            payload: (&mut logic_payload as *mut LogicFramePayload).cast::<c_void>(),
            ..OreoHookCall::default()
        };
        let status = runtime.dispatch(&mut call);
        println!("{label} -> status={status}");
        if status != 0 {
            println!("{label} notification: FAIL");
            return false;
        }
    }

    let mut created_payload = ObjectCreatedPayload {
        subject: 42,
        category: 1,
        padding: 0,
        owner: 140737488355329,
    };
    let mut created_call = OreoHookCall {
        hook_id: 4,
        payload_size: std::mem::size_of::<ObjectCreatedPayload>() as u32,
        payload: (&mut created_payload as *mut ObjectCreatedPayload).cast::<c_void>(),
        ..OreoHookCall::default()
    };
    let created_status = runtime.dispatch(&mut created_call);
    println!("ObjectCreated -> status={created_status}");
    if created_status != 0 {
        println!("ObjectCreated notification: FAIL");
        return false;
    }
    let mut destroyed_call = OreoHookCall {
        hook_id: 5,
        payload_size: std::mem::size_of::<SubjectHookPayload>() as u32,
        payload: (&mut subject_payload as *mut SubjectHookPayload).cast::<c_void>(),
        ..OreoHookCall::default()
    };
    let destroyed_status = runtime.dispatch(&mut destroyed_call);
    println!("ObjectDestroyed -> status={destroyed_status}");
    if destroyed_status != 0 {
        println!("ObjectDestroyed notification: FAIL");
        return false;
    }
    let mut detonate_payload = BulletDetonatePayload {
        subject: 7,
        cell: 3,
        warhead: 5,
    };
    let mut detonate_call = OreoHookCall {
        hook_id: 19,
        payload_size: std::mem::size_of::<BulletDetonatePayload>() as u32,
        payload: (&mut detonate_payload as *mut BulletDetonatePayload).cast::<c_void>(),
        ..OreoHookCall::default()
    };
    let detonate_status = runtime.dispatch(&mut detonate_call);
    println!("BulletDetonate -> status={detonate_status}");
    if detonate_status != 0 {
        println!("BulletDetonate notification: FAIL");
        return false;
    }

    let mut projectile_payload = ProjectileFramePayload {
        subject: 7,
        elapsed: 1,
        x: 100,
        y: 200,
        z: 300,
        padding: 0,
    };
    let mut projectile_result = ProjectileFrameResult { ..Default::default() };
    let mut projectile_call = OreoHookCall {
        hook_id: 22,
        payload_size: std::mem::size_of::<ProjectileFramePayload>() as u32,
        result_cap: std::mem::size_of::<ProjectileFrameResult>() as u32,
        payload: (&mut projectile_payload as *mut ProjectileFramePayload).cast::<c_void>(),
        result: (&mut projectile_result as *mut ProjectileFrameResult).cast::<c_void>(),
        ..OreoHookCall::default()
    };
    let projectile_status = runtime.dispatch(&mut projectile_call);
    let has_projectile = components
        .iter()
        .any(|(id, _, _, _)| id == "demo.projectile.behavior");
    println!(
        "ProjectileFrame -> status={projectile_status} flags={} v=({},{},{}) handled={}",
        projectile_result.flags,
        projectile_result.velocity_x,
        projectile_result.velocity_y,
        projectile_result.velocity_z,
        projectile_result.handled
    );
    if has_projectile
        && (projectile_status != 0
            || projectile_result.handled != 1
            || projectile_result.flags != 2
            || projectile_result.velocity_x != 3 << 16
            || projectile_result.velocity_y != 4 << 16
            || projectile_result.velocity_z != 5 << 16
            || projectile_result.data0 != 0x1234)
    {
        println!("ProjectileFrame decision: FAIL");
        return false;
    }
    if !has_projectile && projectile_result.handled != 0 {
        println!("ProjectileFrame passthrough: FAIL");
        return false;
    }

    let mut launch_payload = legacy_launch_payload(7, 1, 9, 0, -1, -1, -1);
    let mut launch_result = empty_launch_result();
    let mut launch_call = OreoHookCall {
        hook_id: 23,
        payload_size: std::mem::size_of::<LaunchPayload>() as u32,
        result_cap: std::mem::size_of::<LaunchResult>() as u32,
        payload: (&mut launch_payload as *mut LaunchPayload).cast::<c_void>(),
        result: (&mut launch_result as *mut LaunchResult).cast::<c_void>(),
        ..OreoHookCall::default()
    };
    let launch_status = runtime.dispatch(&mut launch_call);
    println!(
        "Launch -> status={launch_status} kind={} points={} point0=({},{},{}) handled={}",
        launch_result.kind,
        launch_result.point_count,
        launch_result.points[0],
        launch_result.points[1],
        launch_result.points[2],
        launch_result.handled
    );
    if has_projectile
        && (launch_status != 0
            || launch_result.handled != 1
            || launch_result.kind != 3
            || launch_result.point_count != 1
            || launch_result.points[0] != 100
            || launch_result.points[1] != 200
            || launch_result.points[2] != 300)
    {
        println!("Launch decision: FAIL");
        return false;
    }
    if !has_projectile && launch_result.handled != 0 {
        println!("Launch passthrough: FAIL");
        return false;
    }

    // D11 sequential-chain probe: explicit payloads that trigger the sample
    // Alpha/Beta/Gamma rules. The default payloads above use values outside
    // those triggers, so the legacy generic expectations also hold for the
    // chain packs; here the chained results are checked exactly, both for a
    // single pack (Alpha only, or Beta+Gamma only) and for the two-pack
    // CoreCLR bridge (Alpha -> Beta -> Gamma in load order).
    let has_chain_alpha = components
        .iter()
        .any(|(id, _, _, _)| id == "demo.chain.alpha");
    let has_chain_beta = components
        .iter()
        .any(|(id, _, _, _)| id == "demo.chain.beta");
    let has_chain_gamma = components
        .iter()
        .any(|(id, _, _, _)| id == "demo.chain.gamma");
    if has_chain_alpha || has_chain_beta || has_chain_gamma {
        for &(hook_id, input) in &[
            (16u32, 100i64),
            (16, 70),
            (16, 90),
            (17, 100),
            (17, 70),
            (17, 80),
        ] {
            let (expected_damage, expected_handled) =
                expected_chain_damage(hook_id, input, has_chain_alpha, has_chain_beta, has_chain_gamma);
            let (actual_damage, actual_handled, status) =
                probe_chain_damage(&runtime, hook_id, input);
            let label = if hook_id == 16 {
                "TechnoReceiveDamage"
            } else {
                "TakeDamage"
            };
            println!(
                "chain {label} input={input} -> status={status} damage={actual_damage} handled={actual_handled} expected=({expected_damage},{expected_handled})"
            );
            if status != 0
                || actual_damage != expected_damage
                || actual_handled != expected_handled
            {
                println!("chain damage decision: FAIL");
                return false;
            }
        }
        for &elapsed in &[11i64, 12i64, 13i64] {
            let expected =
                expected_chain_projectile(elapsed, has_chain_alpha, has_chain_beta, has_chain_gamma);
            let (actual, status) = probe_chain_projectile(&runtime, elapsed);
            println!(
                "chain ProjectileFrame elapsed={elapsed} -> status={status} flags={} v=({},{},{}) p=({},{},{}) data=({:#x},{:#x}) handled={} expected_flags={} expected_v=({},{},{}) expected_p=({},{},{}) expected_data=({:#x},{:#x}) expected_handled={}",
                actual.flags,
                actual.velocity_x,
                actual.velocity_y,
                actual.velocity_z,
                actual.position_x,
                actual.position_y,
                actual.position_z,
                actual.data0,
                actual.data1,
                actual.handled,
                expected.flags,
                expected.velocity_x,
                expected.velocity_y,
                expected.velocity_z,
                expected.position_x,
                expected.position_y,
                expected.position_z,
                expected.data0,
                expected.data1,
                expected.handled
            );
            if status != 0
                || actual.flags != expected.flags
                || actual.velocity_x != expected.velocity_x
                || actual.velocity_y != expected.velocity_y
                || actual.velocity_z != expected.velocity_z
                || actual.position_x != expected.position_x
                || actual.position_y != expected.position_y
                || actual.position_z != expected.position_z
                || actual.data0 != expected.data0
                || actual.data1 != expected.data1
                || actual.handled != expected.handled
            {
                println!("chain ProjectileFrame proposal: FAIL");
                return false;
            }
        }
        for &source in &[101u64, 102u64, 103u64] {
            let expected =
                expected_chain_launch(source, has_chain_alpha, has_chain_beta, has_chain_gamma);
            let (actual, status) = probe_chain_launch(&runtime, source);
            println!(
                "chain Launch source={source} -> status={status} kind={} points={} speed={} p0={} p1={} pts0..6={:?} handled={} expected_kind={} expected_points={} expected_speed={} expected_p0={} expected_p1={} expected_pts0..6={:?} expected_handled={}",
                actual.kind,
                actual.point_count,
                actual.speed,
                actual.param0,
                actual.param1,
                &actual.points[..6],
                actual.handled,
                expected.kind,
                expected.point_count,
                expected.speed,
                expected.param0,
                expected.param1,
                &expected.points[..6],
                expected.handled
            );
            if status != 0
                || actual.kind != expected.kind
                || actual.point_count != expected.point_count
                || actual.speed != expected.speed
                || actual.param0 != expected.param0
                || actual.param1 != expected.param1
                || actual.handled != expected.handled
                || actual.points[..6] != expected.points[..6]
            {
                println!("chain Launch proposal: FAIL");
                return false;
            }
        }
        println!(
            "D11 chain probe alpha={has_chain_alpha} beta={has_chain_beta} gamma={has_chain_gamma}: PASS"
        );
    }

    // M1 same-pack handled latch: within Pack.ChainB, Beta (C1) handles and
    // Gamma (C2) clears its copy of Handled. Under the opaque probe subject
    // 0xBAD0_0000_0000_0001 the generated dispatch must still write Beta's
    // decision/proposal back. Raw cases start unhandled with or without a
    // prior pack; prior-handled cases start from Alpha's handling.
    if has_chain_beta && has_chain_gamma {
        const M1_SUBJECT: u64 = 0xBAD0_0000_0000_0001;
        let mut m1_ok = true;
        // Hooks 16/17 raw: Beta maps 50 -> 41 and handles; Gamma clears.
        for &(hook_id, label) in &[(16u32, "TechnoReceiveDamage"), (17u32, "TakeDamage")] {
            let (actual_damage, actual_handled, status) =
                probe_damage(&runtime, hook_id, M1_SUBJECT, 50);
            println!(
                "M1 same-pack {label} raw damage=50 (prior pack handled={has_chain_alpha}) -> status={status} damage={actual_damage} handled={actual_handled} expected=(41,1)"
            );
            m1_ok &= status == 0 && actual_damage == 41 && actual_handled == 1;
        }
        // Prior-handled: Alpha maps 100 -> 90/80, Beta continues 90 -> 85 /
        // 80 -> 75, Gamma clears; the written result is 85/75 handled.
        if has_chain_alpha {
            for &(hook_id, expected_damage, label) in &[
                (16u32, 85i64, "TechnoReceiveDamage"),
                (17u32, 75i64, "TakeDamage"),
            ] {
                let (actual_damage, actual_handled, status) =
                    probe_damage(&runtime, hook_id, M1_SUBJECT, 100);
                println!(
                    "M1 same-pack {label} prior handled input=100 -> status={status} damage={actual_damage} handled={actual_handled} expected=({expected_damage},1)"
                );
                m1_ok &= status == 0 && actual_damage == expected_damage && actual_handled == 1;
            }
        }
        // Hook 22 raw: Beta proposes flags 2, velocity (10,11,12), position
        // (7,8,9), data (0xD22,0xD23); Gamma clears.
        {
            let (actual, status) = probe_projectile(&runtime, M1_SUBJECT, 50);
            println!(
                "M1 same-pack ProjectileFrame raw elapsed=50 (prior pack handled={has_chain_alpha}) -> status={status} flags={} v=({},{},{}) p=({},{},{}) data=({:#x},{:#x}) handled={} expected_flags=2 v=({},{},{}) p=(7,8,9) data=(0xd22,0xd23) handled=1",
                actual.flags,
                actual.velocity_x,
                actual.velocity_y,
                actual.velocity_z,
                actual.position_x,
                actual.position_y,
                actual.position_z,
                actual.data0,
                actual.data1,
                actual.handled,
                10 << 16,
                11 << 16,
                12 << 16
            );
            m1_ok &= status == 0
                && actual.flags == 2
                && actual.velocity_x == 10 << 16
                && actual.velocity_y == 11 << 16
                && actual.velocity_z == 12 << 16
                && actual.position_x == 7
                && actual.position_y == 8
                && actual.position_z == 9
                && actual.data0 == 0xD22
                && actual.data1 == 0xD23
                && actual.handled == 1;
        }
        // Hook 22 prior-handled: Alpha (flags 2) then Beta chains (flags 6,
        // velocity_y 5, position_x 444, data1 0xBEEF); Gamma clears instead of bumping velocity_z/position_z/data0.
        if has_chain_alpha {
            let (actual, status) = probe_projectile(&runtime, M1_SUBJECT, 11);
            println!(
                "M1 same-pack ProjectileFrame prior handled elapsed=11 -> status={status} flags={} v=({},{},{}) p=({},{},{}) data=({:#x},{:#x}) handled={} expected_flags=6 v=({},{},{}) p=(444,222,333) data=(0x1234,0xbeef) handled=1",
                actual.flags,
                actual.velocity_x,
                actual.velocity_y,
                actual.velocity_z,
                actual.position_x,
                actual.position_y,
                actual.position_z,
                actual.data0,
                actual.data1,
                actual.handled,
                3 << 16,
                5 << 16,
                5 << 16
            );
            m1_ok &= status == 0
                && actual.flags == 6
                && actual.velocity_x == 3 << 16
                && actual.velocity_y == 5 << 16
                && actual.velocity_z == 5 << 16
                && actual.position_x == 444
                && actual.position_y == 222
                && actual.position_z == 333
                && actual.data0 == 0x1234
                && actual.data1 == 0xBEEF
                && actual.handled == 1;
        }
        // Hook 23 raw: Beta handles Source 150 with one waypoint (11,22,33)
        // at speed 65536; Gamma clears.
        {
            let (actual, status) = probe_launch(
                &runtime,
                legacy_launch_payload(M1_SUBJECT, 150, 0, 0, -1, -1, -1),
            );
            println!(
                "M1 same-pack Launch raw source=150 (prior pack handled={has_chain_alpha}) -> status={status} kind={} points={} speed={} p0={} p1={} pts0..3={:?} handled={} expected_kind=3 points=1 speed=65536 p0=0 p1=0 pts0..3=[11, 22, 33] handled=1",
                actual.kind,
                actual.point_count,
                actual.speed,
                actual.param0,
                actual.param1,
                &actual.points[..3],
                actual.handled
            );
            m1_ok &= status == 0
                && actual.kind == 3
                && actual.point_count == 1
                && actual.speed == 65536
                && actual.param0 == 0
                && actual.param1 == 0
                && actual.points[..3] == [11i64, 22, 33][..]
                && actual.handled == 1;
        }
        // Hook 23 prior-handled: Alpha Source 101 (speed 65536, Param1 22,
        // second waypoint X 400) -> Beta chains (speed 98304, Param1 33,
        // second waypoint X 450); Gamma clears instead of moving the third
        // waypoint and Param0.
        if has_chain_alpha {
            let (actual, status) = probe_launch(
                &runtime,
                legacy_launch_payload(M1_SUBJECT, 101, 9, 0, -1, -1, -1),
            );
            println!(
                "M1 same-pack Launch prior handled source=101 -> status={status} kind={} points={} speed={} p0={} p1={} pts0..6={:?} handled={} expected_kind=3 points=2 speed=98304 p0=11 p1=33 pts0..6=[100, 200, 300, 450, 500, 600] handled=1",
                actual.kind,
                actual.point_count,
                actual.speed,
                actual.param0,
                actual.param1,
                &actual.points[..6],
                actual.handled
            );
            m1_ok &= status == 0
                && actual.kind == 3
                && actual.point_count == 2
                && actual.speed == 98304
                && actual.param0 == 11
                && actual.param1 == 33
                && actual.points[..6] == [100i64, 200, 300, 450, 500, 600][..]
                && actual.handled == 1;
        }
        if !m1_ok {
            println!("M1 same-pack handled latch: FAIL");
            return false;
        }
        println!("M1 same-pack handled latch (prior pack handled={has_chain_alpha}): PASS");

        // QA M2: same-pack C1 (Beta) supplies Points; C2 (Gamma) sets
        // Points=null. Native Result->Handled is still 0 inside this pack, so
        // the generated dispatch must restore Beta's accumulated array before
        // validation/writeback instead of rejecting it.
        let mut m2_ok = true;
        {
            let (actual, status) = probe_launch(
                &runtime,
                legacy_launch_payload(M1_SUBJECT, 160, 0, 0, -1, -1, -1),
            );
            println!(
                "M2 same-pack Launch C1 points -> C2 Points=null + Handled=false source=160 -> status={status} kind={} points={} speed={} p0={} p1={} pts0..3={:?} handled={} expected_kind=3 points=1 speed=65536 p0=0 p1=0 pts0..3=[11, 22, 33] handled=1",
                actual.kind,
                actual.point_count,
                actual.speed,
                actual.param0,
                actual.param1,
                &actual.points[..3],
                actual.handled
            );
            m2_ok &= status == 0
                && actual.kind == 3
                && actual.point_count == 1
                && actual.speed == 65536
                && actual.param0 == 0
                && actual.param1 == 0
                && actual.points[..3] == [11i64, 22, 33][..]
                && actual.handled == 1;
        }
        {
            let (actual, status) = probe_launch(
                &runtime,
                legacy_launch_payload(M1_SUBJECT, 161, 0, 0, -1, -1, -1),
            );
            println!(
                "M2 same-pack Launch C1 points -> C2 keeps array, changes Speed source=161 -> status={status} kind={} points={} speed={} p0={} p1={} pts0..6={:?} handled={} expected_kind=3 points=2 speed=98304 p0=0 p1=0 pts0..6=[11, 22, 33, 44, 55, 66] handled=1",
                actual.kind,
                actual.point_count,
                actual.speed,
                actual.param0,
                actual.param1,
                &actual.points[..6],
                actual.handled
            );
            m2_ok &= status == 0
                && actual.kind == 3
                && actual.point_count == 2
                && actual.speed == 98304
                && actual.param0 == 0
                && actual.param1 == 0
                && actual.points[..6] == [11i64, 22, 33, 44, 55, 66][..]
                && actual.handled == 1;
        }
        if !m2_ok {
            println!("M2 same-pack Points=null retention: FAIL");
            return false;
        }
        println!("M2 same-pack Points=null retention: PASS");
    }

    // D8: the appended Launch payload tail (Data0/Data1/Flags/OriginX/Y/Z) is
    // filled by the engine and must reach managed LaunchCall fields through
    // the generated dispatch. AlphaSource 104 echoes every input field back as
    // a four-point Bezier proposal; Beta/Gamma decline Kind != 3, so the
    // result is exactly what Alpha observed.
    if has_chain_alpha {
        let d8_payload = LaunchPayload {
            subject: 7,
            source: 104,
            target: 9,
            cell: 0x0002_0003_0004,
            weapon_index: 2,
            warhead_index: 3,
            projectile_type_index: 4,
            padding: 0,
            data0: 0x1122_3344_5566_7788,
            data1: 0x99AA_BBCC_DDEE_FF00,
            flags: 1,
            origin_x: 0x0102_0304,
            origin_y: 0x0506_0708,
            origin_z: 0x0A0B_0C0D,
        };
        let (actual, status) = probe_launch(&runtime, d8_payload);
        let expected_speed = 0x1122_3344_5566_7788i64;
        let expected_param0 = 0x99AA_BBCC_DDEE_FF00u64 as i64;
        let expected_points: [i64; 12] = [
            0x0102_0304,
            0x0506_0708,
            0x0A0B_0C0D,
            9,
            0x0002_0003_0004,
            104,
            2,
            3,
            4,
            7,
            0x1122_3344,
            0x99AA_BBCC,
        ];
        println!(
            "D8 launch payload -> status={status} kind={} points={} speed={} p0={} p1={} pts0..12={:?} handled={} expected_kind=0 expected_points=4 expected_speed={expected_speed} expected_p0={expected_param0} expected_p1=1 expected_pts0..12={expected_points:?} expected_handled=1",
            actual.kind,
            actual.point_count,
            actual.speed,
            actual.param0,
            actual.param1,
            &actual.points[..12],
            actual.handled
        );
        if status != 0
            || actual.handled != 1
            || actual.kind != 0
            || actual.point_count != 4
            || actual.speed != expected_speed
            || actual.param0 != expected_param0
            || actual.param1 != 1
            || actual.points[..12] != expected_points
        {
            println!("D8 launch payload: FAIL");
            return false;
        }
        println!("D8 launch payload: PASS");

        // D8 managed/generator result validation: each deliberately invalid
        // proposal must be rejected with OreoStatus.InvalidArgument (1) and
        // leave the result buffer untouched (handled 0, no path fields).
        for &(magic, label) in &[
            (0xD8BA_D000_0000_0001u64, "short Points (2 points, 3 coords)"),
            (0xD8BA_D000_0000_0002, "empty Points array"),
            (0xD8BA_D000_0000_0003, "null Points from first handler"),
            (0xD8BA_D000_0000_0004, "unknown PathKind 9"),
            (0xD8BA_D000_0000_0005, "Spiral param1=0"),
            (0xD8BA_D000_0000_0006, "Parabola with 2 points"),
            (0xD8BA_D000_0000_0007, "negative PointCount -1"),
        ] {
            let mut payload = legacy_launch_payload(7, 103, 9, 0, -1, -1, -1);
            payload.data0 = magic;
            payload.flags = 1;
            let (result, status) = probe_launch(&runtime, payload);
            println!(
                "D8 launch invalid proposal [{label}] -> status={status} handled={} kind={} points={} speed={} p0={} p1={} (expected status=1 handled=0 kind=0 points=0)",
                result.handled, result.kind, result.point_count, result.speed, result.param0, result.param1
            );
            if status != 1
                || result.handled != 0
                || result.kind != 0
                || result.point_count != 0
                || result.speed != 0
                || result.param0 != 0
                || result.param1 != 0
            {
                println!("D8 launch invalid proposal: FAIL");
                return false;
            }
        }
        // Raw PointCount 17 with 48 coordinates: the managed writeback clamps
        // the count to 16 so the result area stays a consistent 16-point
        // Bezier; Beta/Gamma decline it because Kind != 3.
        let mut clamp_payload = legacy_launch_payload(7, 103, 9, 0, -1, -1, -1);
        clamp_payload.data0 = 0xD8BA_D000_0000_0008;
        clamp_payload.flags = 1;
        let (clamped, status) = probe_launch(&runtime, clamp_payload);
        let expected_clamped: Vec<i64> = (1..=48).collect();
        println!(
            "D8 launch clamped PointCount 17 -> status={status} kind={} points={} speed={} handled={} points0..12={:?} (expected status=0 kind=0 points=16 speed=65536 handled=1)",
            clamped.kind,
            clamped.point_count,
            clamped.speed,
            clamped.handled,
            &clamped.points[..12]
        );
        if status != 0
            || clamped.handled != 1
            || clamped.kind != 0
            || clamped.point_count != 16
            || clamped.speed != 65536
            || clamped.param0 != 0
            || clamped.param1 != 0
            || clamped.points[..] != expected_clamped[..]
        {
            println!("D8 launch clamped PointCount: FAIL");
            return false;
        }
        println!("D8 launch result validation: PASS");
    }

    let saved = match runtime.save_state() {
        Ok(bytes) => bytes,
        Err(status) => {
            println!("save_state -> {status}");
            return false;
        }
    };
    println!("save_state -> {} bytes", saved.len());

    // Change state, then restore and verify the saved bytes are reproduced.
    let _ = runtime.dispatch(&mut hook(1));
    let load = runtime.load_state(&saved);
    println!("load_state -> {load}");
    if load != 0 {
        return false;
    }
    let saved_again = match runtime.save_state() {
        Ok(bytes) => bytes,
        Err(status) => {
            println!("save_state(after load) -> {status}");
            return false;
        }
    };
    let deterministic = saved == saved_again;
    println!("save/load determinism: {}", if deterministic { "PASS" } else { "FAIL" });

    let shutdown = runtime.shutdown();
    println!("shutdown -> {shutdown}");
    deterministic && shutdown == 0
}

fn main() {
    let raw_args: Vec<String> = std::env::args().skip(1).collect();
    if raw_args.is_empty() {
        eprintln!(
            "usage: ext_probe [--manifest manifest.json | --mods-dir Mods] <runtime.dll> [runtime2.dll ...]"
        );
        std::process::exit(2);
    }
    let mut plan: Vec<(PathBuf, Vec<ManifestComponent>, Option<String>, Option<CoreClrPlan>)> =
        if raw_args[0] == "--manifest" || raw_args[0] == "--mods-dir" {
            if raw_args.len() < 2 {
            eprintln!("{} requires a path", raw_args[0]);
            std::process::exit(2);
        }
        let loaded = if raw_args[0] == "--manifest" {
            load_manifest(Path::new(&raw_args[1]))
        } else {
            load_mods_dir(Path::new(&raw_args[1]))
        };
        match loaded {
            Ok(plan) => plan,
            Err(error) => {
                eprintln!("manifest error: {error}");
                std::process::exit(2);
            }
        }
    } else {
        raw_args
            .iter()
            .map(|raw| (PathBuf::from(raw), Vec::new(), None, None))
            .collect()
    };
    let mut ok = true;
    for (path, expected, expected_sha256, coreclr) in plan.drain(..) {
        if !run_one(&path, &expected, expected_sha256.as_deref(), coreclr.as_ref()) {
            ok = false;
        }
    }
    if ok {
        println!("ALL PROBES PASSED");
    } else {
        println!("PROBE FAILED");
        std::process::exit(1);
    }
}

#[derive(Debug, Deserialize)]
struct ManifestFile {
    #[serde(default)]
    schema: u32,
    #[serde(default)]
    trust: String,
    #[serde(default)]
    components: Vec<ManifestComponent>,
    runtimes: ManifestRuntimes,
}

#[derive(Debug, Clone, Deserialize)]
struct ManifestComponent {
    id: String,
    #[serde(default)]
    version: String,
    #[serde(default)]
    schema: i32,
}

#[derive(Debug, Deserialize)]
#[serde(untagged)]
enum ManifestRuntimes {
    List(Vec<ManifestRuntime>),
    Map(BTreeMap<String, ManifestRuntime>),
}

#[derive(Debug, Deserialize)]
struct ManifestRuntime {
    #[serde(default)]
    kind: String,
    #[serde(default)]
    path: String,
    #[serde(default)]
    packs: Vec<String>,
    #[serde(default)]
    bridge: String,
    #[serde(default)]
    runtimeconfig: String,
    #[serde(default)]
    components: Vec<ManifestComponent>,
    #[serde(default)]
    sha256: String,
    /// D6 hash coverage for coreclr entries: manifest-relative bridge/pack
    /// path -> 64-hex SHA-256. Must cover the bridge and every pack.
    #[serde(default)]
    hashes: BTreeMap<String, String>,
    /// Round 64 (D6) integrity policy: empty/"legacy"/"declared" keeps the
    /// historical rules, "strict" requires the full CoreCLR load-time
    /// artifact closure (bridge, packs, runtimeconfig, deps.json manifests and
    /// the managed runtime assets those manifests list).
    #[serde(default)]
    integrity: String,
}

fn current_rid() -> String {
    let os = match std::env::consts::OS {
        "windows" => "win",
        other => other,
    };
    let arch = match std::env::consts::ARCH {
        "x86_64" => "x64",
        "aarch64" => "arm64",
        "x86" => "x86",
        other => other,
    };
    format!("{}-{}", os, arch)
}

fn normalize_manifest_hash(raw: &str) -> Result<String, String> {
    let normalized = raw.trim().to_ascii_lowercase();
    if normalized.len() != 64 || !normalized.bytes().all(|byte| byte.is_ascii_hexdigit()) {
        return Err(format!(
            "sha256 must be exactly 64 hexadecimal characters, got {raw:?}"
        ));
    }
    Ok(normalized)
}

/// Parse the optional Round 64 `integrity` policy. Empty, `legacy` and
/// `declared` keep the historical rules; `strict` requires the complete
/// load-time artifact closure.
fn parse_integrity_policy(raw: &str) -> Result<bool, String> {
    match raw.trim().to_ascii_lowercase().as_str() {
        "" | "legacy" | "declared" => Ok(false),
        "strict" => Ok(true),
        other => Err(format!(
            "unsupported integrity policy {other:?} (expected \"strict\" or \"legacy\")"
        )),
    }
}

/// One load-time artifact of a CoreCLR runtime entry (Round 64 D6 closure).
#[derive(Debug, Clone)]
struct CoreClrArtifact {
    label: &'static str,
    path: PathBuf,
    required: bool,
}

fn push_unique_artifact(
    artifacts: &mut Vec<CoreClrArtifact>,
    label: &'static str,
    path: PathBuf,
    required: bool,
) {
    if !artifacts
        .iter()
        .any(|artifact| same_coreclr_artifact(&artifact.path, &path))
    {
        artifacts.push(CoreClrArtifact {
            label,
            path,
            required,
        });
    }
}

/// Managed assembly names listed by one `.deps.json` (`runtime` and
/// `runtimeTargets` tables of the selected target, or every target when
/// `runtimeTarget.name` is absent/unmatched).
fn deps_runtime_assets(text: &str) -> Result<Vec<String>, String> {
    let parsed: serde_json::Value =
        serde_json::from_str(text).map_err(|error| format!("parse dependency manifest: {error}"))?;
    let targets = parsed
        .get("targets")
        .and_then(|value| value.as_object())
        .ok_or_else(|| "dependency manifest has no 'targets' object".to_string())?;
    let preferred = parsed
        .get("runtimeTarget")
        .and_then(|value| value.get("name"))
        .and_then(|value| value.as_str());
    let mut selected: Vec<&serde_json::Map<String, serde_json::Value>> = Vec::new();
    if let Some(name) = preferred {
        if let Some(target) = targets.get(name).and_then(|value| value.as_object()) {
            selected.push(target);
        }
    }
    if selected.is_empty() {
        for target in targets.values() {
            if let Some(object) = target.as_object() {
                selected.push(object);
            }
        }
    }
    let mut assets: Vec<String> = Vec::new();
    for target in selected {
        for library in target.values() {
            let Some(library) = library.as_object() else {
                continue;
            };
            for key in ["runtime", "runtimeTargets"] {
                let Some(entries) = library.get(key).and_then(|value| value.as_object()) else {
                    continue;
                };
                for asset in entries.keys() {
                    if !assets.iter().any(|existing| existing == asset) {
                        assets.push(asset.clone());
                    }
                }
            }
        }
    }
    Ok(assets)
}

/// Resolve one dependency-manifest asset key relative to its pack directory;
/// absolute paths and parent-directory escapes are rejected.
fn resolve_dependency_asset(pack_dir: &Path, asset: &str) -> Result<PathBuf, String> {
    let normalized = asset.replace('\\', "/");
    let relative = Path::new(&normalized);
    if relative.is_absolute()
        || relative.components().any(|part| {
            matches!(
                part,
                std::path::Component::ParentDir
                    | std::path::Component::RootDir
                    | std::path::Component::Prefix(_)
            )
        })
    {
        return Err(format!(
            "dependency manifest asset {asset:?} escapes its pack directory"
        ));
    }
    Ok(pack_dir.join(relative))
}

/// Round 64 (D6): CoreCLR load-time artifact closure in verification order:
/// bridge, every declared pack, effective runtimeconfig, each pack's
/// `<stem>.deps.json` manifest when present, then the managed runtime assets
/// those manifests list beside the pack. Strict mode fails on missing,
/// malformed or escaping dependencies; legacy mode only advertises artifacts
/// that exist so old manifests/fixtures are unaffected.
fn coreclr_integrity_closure(
    bridge: &Path,
    packs: &[PathBuf],
    runtimeconfig: &Path,
    strict: bool,
) -> Result<Vec<CoreClrArtifact>, String> {
    let mut artifacts: Vec<CoreClrArtifact> = Vec::new();
    push_unique_artifact(&mut artifacts, "bridge", bridge.to_path_buf(), true);
    for pack in packs {
        push_unique_artifact(&mut artifacts, "pack", pack.clone(), true);
    }
    push_unique_artifact(
        &mut artifacts,
        "runtimeconfig",
        runtimeconfig.to_path_buf(),
        strict,
    );
    if strict && !runtimeconfig.is_file() {
        return Err(format!(
            "integrity strict: runtimeconfig not found: {}",
            runtimeconfig.display()
        ));
    }
    let mut dependency_manifests: Vec<(PathBuf, PathBuf)> = Vec::new();
    for pack in packs {
        let deps = pack.with_extension("deps.json");
        if deps.is_file() {
            push_unique_artifact(&mut artifacts, "deps", deps.clone(), strict);
            dependency_manifests.push((pack.clone(), deps));
        } else if strict {
            return Err(format!(
                "integrity strict: dependency manifest not found for {}: {}",
                pack.display(),
                deps.display()
            ));
        }
    }
    for (pack, deps) in dependency_manifests {
        let text = match std::fs::read_to_string(&deps) {
            Ok(text) => text,
            Err(error) => {
                if strict {
                    return Err(format!(
                        "integrity strict: read dependency manifest {}: {error}",
                        deps.display()
                    ));
                }
                continue;
            }
        };
        let assets = match deps_runtime_assets(&text) {
            Ok(assets) => assets,
            Err(error) => {
                if strict {
                    return Err(format!(
                        "integrity strict: {}: {error}",
                        deps.display()
                    ));
                }
                continue;
            }
        };
        let pack_dir = pack.parent().unwrap_or_else(|| Path::new("."));
        for asset in assets {
            let resolved = match resolve_dependency_asset(pack_dir, &asset) {
                Ok(path) => path,
                Err(error) => {
                    if strict {
                        return Err(format!(
                            "integrity strict: {}: {error}",
                            deps.display()
                        ));
                    }
                    continue;
                }
            };
            if !resolved.is_file() {
                if strict {
                    return Err(format!(
                        "integrity strict: dependency asset {asset:?} listed by {} not found at {}",
                        deps.display(),
                        resolved.display()
                    ));
                }
                continue;
            }
            push_unique_artifact(&mut artifacts, "dependency", resolved, strict);
        }
    }
    Ok(artifacts)
}

/// Resolve the optional `hashes` map of a CoreCLR runtime entry into
/// per-artifact coverage (bridge first, then every pack, then any declared
/// optional closure artifact, in closure order).
///
/// Rules (D6 hardening + Round 64 closure):
/// * Every declared entry must name the bridge, one of the packs, or an
///   optional closure artifact (runtimeconfig, a deps.json manifest, or a
///   managed dependency assembly listed by one); typos and hashes for
///   unrelated files are rejected instead of silently ignored.
/// * Coverage is all-or-nothing for the required set: as soon as one hash is
///   declared, the bridge and every pack must have one, so a partially
///   covered multi-pack bundle cannot silently skip the remaining artifacts.
/// * With `strict` (`"integrity": "strict"`), runtimeconfig, dependency
///   manifests and their listed managed assemblies are required too, and
///   declaring no hashes is rejected. Legacy manifests may declare those
///   extras optionally; they are verified when present and never required.
/// * Paths that name the same existing file are compared canonically, so a
///   Windows manifest may spell a bridge/pack differently in `bridge`,
///   `packs` and the `hashes` keys (case or separator alias). Unknown and
///   merely similar paths are still rejected.
fn same_coreclr_artifact(left: &Path, right: &Path) -> bool {
    if left == right {
        return true;
    }
    match (std::fs::canonicalize(left), std::fs::canonicalize(right)) {
        (Ok(left), Ok(right)) => left == right,
        // Missing/unreadable paths are never treated as aliases: fail closed.
        _ => false,
    }
}

fn resolve_coreclr_hashes(
    base: &Path,
    artifacts: &[CoreClrArtifact],
    declared: &BTreeMap<String, String>,
    strict: bool,
) -> Result<Vec<(PathBuf, String)>, String> {
    if declared.is_empty() {
        if strict {
            return Err(
                "integrity strict requires 'hashes' covering the bridge, every pack, runtimeconfig, dependency manifests and dependency assemblies"
                    .to_string(),
            );
        }
        return Ok(Vec::new());
    }
    let mut normalized: Vec<(PathBuf, String)> = Vec::with_capacity(declared.len());
    for (raw_path, raw_hash) in declared {
        let resolved = resolve_manifest_path(base, raw_path).map_err(|error| {
            format!("manifest hashes entry {raw_path:?} is invalid: {error}")
        })?;
        let expected = normalize_manifest_hash(raw_hash)
            .map_err(|error| format!("manifest hash for {raw_path:?} is invalid: {error}"))?;
        if !artifacts
            .iter()
            .any(|artifact| same_coreclr_artifact(&artifact.path, &resolved))
        {
            return Err(format!(
                "manifest hashes entry {raw_path:?} does not match the bridge or any declared pack or integrity artifact of this runtime"
            ));
        }
        if normalized
            .iter()
            .any(|(path, _)| same_coreclr_artifact(path, &resolved))
        {
            return Err(format!(
                "manifest hashes declares duplicate entries for {raw_path:?}"
            ));
        }
        normalized.push((resolved, expected));
    }
    let mut coverage = Vec::with_capacity(artifacts.len());
    let mut missing = Vec::new();
    for artifact in artifacts {
        match normalized
            .iter()
            .find(|(path, _)| same_coreclr_artifact(path, &artifact.path))
        {
            Some((_, expected)) => coverage.push((artifact.path.clone(), expected.clone())),
            None if artifact.required || strict => {
                missing.push(format!("{} {}", artifact.label, artifact.path.display()))
            }
            None => {}
        }
    }
    if !missing.is_empty() {
        let suffix = if strict {
            "(strict integrity requires the bridge, every pack, runtimeconfig, dependency manifests and dependency assemblies to be covered)"
        } else {
            "(the bridge and every pack must be covered)"
        };
        return Err(format!(
            "manifest hashes incomplete: missing sha256 for {} {suffix}",
            missing.join(", ")
        ));
    }
    Ok(coverage)
}

fn load_manifest(
    path: &Path,
) -> Result<Vec<(PathBuf, Vec<ManifestComponent>, Option<String>, Option<CoreClrPlan>)>, String> {
    let text = std::fs::read_to_string(path)
        .map_err(|error| format!("read {}: {error}", path.display()))?;
    // Windows PowerShell 5.1 `Set-Content -Encoding utf8` writes a UTF-8 BOM,
    // and the negative-manifest checks in build-and-test.ps1 generate their
    // temporary manifests that way. Accept a leading BOM like other JSON tools.
    let text = text.strip_prefix('\u{feff}').unwrap_or(&text);
    let manifest: ManifestFile =
        serde_json::from_str(text).map_err(|error| format!("parse manifest: {error}"))?;
    if manifest.schema != 0 && manifest.schema != 1 {
        return Err(format!("unsupported manifest schema {}", manifest.schema));
    }
    if !manifest.trust.is_empty() && manifest.trust != "trusted" {
        return Err(format!("untrusted native extension does not load: {}", manifest.trust));
    }
    let base = path.parent().unwrap_or_else(|| Path::new("."));
    let backend = std::env::var("OREO_EXT_BACKEND")
        .unwrap_or_default()
        .trim()
        .to_ascii_lowercase();
    let entries: Vec<ManifestRuntime> = match manifest.runtimes {
        ManifestRuntimes::List(list) => list,
        ManifestRuntimes::Map(map) => {
            let rid = current_rid();
            let selected = if backend == "coreclr" {
                map.get("coreclr").or_else(|| map.get(&rid))
            } else {
                map.get(&rid)
                    .or_else(|| map.get("nativeaot"))
                    .or_else(|| map.get("coreclr"))
            }
                .ok_or_else(|| format!("manifest has no runtime entry for {rid}"))?;
            vec![ManifestRuntime {
                kind: selected.kind.clone(),
                path: selected.path.clone(),
                packs: selected.packs.clone(),
                bridge: selected.bridge.clone(),
                runtimeconfig: selected.runtimeconfig.clone(),
                components: selected.components.clone(),
                sha256: selected.sha256.clone(),
                hashes: selected.hashes.clone(),
                integrity: selected.integrity.clone(),
            }]
        }
    };
    let mut plan = Vec::new();
    for runtime in entries {
        let expected = if runtime.components.is_empty() {
            manifest.components.clone()
        } else {
            runtime.components.clone()
        };
        if runtime.kind == "coreclr" {
            if !runtime.sha256.trim().is_empty() {
                return Err(
                    "coreclr runtime entry must not use a single 'sha256' (it only covered the first pack); declare 'hashes' covering the bridge and every pack instead"
                        .to_string(),
                );
            }
            if runtime.bridge.trim().is_empty() {
                return Err("coreclr runtime requires a bridge path".to_string());
            }
            let packs: Vec<PathBuf> = if !runtime.packs.is_empty() {
                runtime
                    .packs
                    .iter()
                    .map(|pack| resolve_manifest_path(base, pack))
                    .collect::<Result<_, _>>()?
            } else if !runtime.path.trim().is_empty() {
                vec![resolve_manifest_path(base, &runtime.path)?]
            } else {
                return Err(
                    "coreclr runtime requires a path or a non-empty packs list".to_string(),
                );
            };
            for pack in &packs {
                if !pack.is_file() {
                    return Err(format!("coreclr pack not found: {}", pack.display()));
                }
            }
            let bridge = resolve_manifest_path(base, &runtime.bridge)?;
            let runtimeconfig = if runtime.runtimeconfig.trim().is_empty() {
                packs[0].with_extension("runtimeconfig.json")
            } else {
                resolve_manifest_path(base, &runtime.runtimeconfig)?
            };
            let strict = parse_integrity_policy(&runtime.integrity)?;
            let hashes = if runtime.hashes.is_empty() && !strict {
                // Legacy unverified CoreCLR bundle: keep loading it.
                Vec::new()
            } else {
                let closure =
                    coreclr_integrity_closure(&bridge, &packs, &runtimeconfig, strict)?;
                resolve_coreclr_hashes(base, &closure, &runtime.hashes, strict)?
            };
            plan.push((
                bridge,
                expected,
                None,
                Some(CoreClrPlan {
                    packs,
                    runtimeconfig,
                    bundled_runtime: find_bundled_runtime(base),
                    hashes,
                    strict,
                }),
            ));
            continue;
        }
        if !runtime.hashes.is_empty() {
            return Err(
                "manifest 'hashes' is only supported for coreclr runtime entries; use 'sha256' for nativeaot entries"
                    .to_string(),
            );
        }
        if !runtime.kind.is_empty()
            && runtime.kind != "nativeaot-pack"
            && runtime.kind != "nativeaot-component"
        {
            return Err(format!("unsupported runtime kind {}", runtime.kind));
        }
        if runtime.path.trim().is_empty() {
            return Err("runtime requires a path".to_string());
        }
        let resolved = resolve_manifest_path(base, &runtime.path)?;
        let strict = parse_integrity_policy(&runtime.integrity)?;
        let hash = if runtime.sha256.trim().is_empty() {
            None
        } else {
            Some(normalize_manifest_hash(&runtime.sha256)?)
        };
        if strict && hash.is_none() {
            return Err(format!(
                "integrity strict: runtime {} requires a sha256 digest",
                resolved.display()
            ));
        }
        plan.push((resolved, expected, hash, None));
    }
    Ok(plan)
}

#[cfg(test)]
mod tests {
    use super::*;

    struct TempDir(PathBuf);

    impl TempDir {
        fn new(name: &str) -> Self {
            let path = std::env::temp_dir().join(format!(
                "oreo-ext-probe-test-{}-{name}",
                std::process::id()
            ));
            let _ = std::fs::remove_dir_all(&path);
            std::fs::create_dir_all(&path).expect("create probe test directory");
            Self(path)
        }

        fn write(&self, relative: &str, content: &str) -> PathBuf {
            let path = self.0.join(relative);
            if let Some(parent) = path.parent() {
                std::fs::create_dir_all(parent).expect("create fixture parent directory");
            }
            std::fs::write(&path, content).expect("write fixture file");
            path
        }
    }

    impl Drop for TempDir {
        fn drop(&mut self) {
            let _ = std::fs::remove_dir_all(&self.0);
        }
    }

    /// 64-character lowercase hex digest filled with `digit` (`'a'`..`'f'`).
    fn digest(digit: char) -> String {
        std::iter::repeat(digit).take(64).collect()
    }

    fn coreclr_manifest(hashes: &str) -> String {
        format!(
            r#"{{
  "schema": 1,
  "trust": "trusted",
  "components": [{{ "id": "demo.a", "version": "1.0.0", "schema": 1 }}],
  "runtimes": {{
    "coreclr": {{
      "kind": "coreclr",
      "bridge": "bridge/oreo_coreclr_bridge.dll",
      "packs": ["packs/a/OreoPack.A.dll", "packs/b/OreoPack.B.dll"],
      "hashes": {{ {hashes} }}
    }}
  }}
}}"#
        )
    }

    fn write_coreclr_packs(dir: &TempDir) -> PathBuf {
        dir.write("bridge/oreo_coreclr_bridge.dll", "bridge-bytes");
        dir.write("packs/a/OreoPack.A.dll", "pack-a-bytes");
        dir.write("packs/b/OreoPack.B.dll", "pack-b-bytes");
        dir.write(
            "packs/a/OreoPack.A.runtimeconfig.json",
            r#"{"runtimeOptions":{}}"#,
        )
    }

    #[test]
    fn coreclr_hashes_must_cover_bridge_and_every_pack() {
        let dir = TempDir::new("coreclr-hash-coverage");
        write_coreclr_packs(&dir);
        let manifest = dir.write("manifest.json", "");

        // Partial coverage: bridge + first pack only. The second pack is
        // missing and must be reported, not silently skipped.
        let partial = coreclr_manifest(&format!(
            r#""bridge/oreo_coreclr_bridge.dll": "{}", "packs/a/OreoPack.A.dll": "{}""#,
            digest('a'),
            digest('b')
        ));
        std::fs::write(&manifest, &partial).unwrap();
        let error = load_manifest(&manifest).expect_err("partial hash coverage must be rejected");
        assert!(error.contains("manifest hashes incomplete"), "{error}");
        assert!(error.contains("missing sha256 for pack"), "{error}");
        assert!(error.contains("OreoPack.B.dll"), "{error}");

        // Complete coverage (bridge + both packs) is accepted and preserves
        // bridge-first order with normalized lowercase digests.
        let complete = coreclr_manifest(&format!(
            r#""bridge/oreo_coreclr_bridge.dll": "{}", "packs/a/OreoPack.A.dll": "{}", "packs/b/OreoPack.B.dll": "{}""#,
            digest('A'),
            digest('b'),
            digest('c')
        ));
        std::fs::write(&manifest, &complete).unwrap();
        let plan = load_manifest(&manifest).expect("complete hash coverage must load");
        assert_eq!(plan.len(), 1);
        assert_eq!(
            plan[0].0,
            dir.0.join("bridge").join("oreo_coreclr_bridge.dll")
        );
        assert!(plan[0].2.is_none(), "coreclr must use hashes, not legacy sha256");
        let coreclr = plan[0].3.as_ref().expect("coreclr plan");
        assert_eq!(
            coreclr.hashes,
            vec![
                (
                    dir.0.join("bridge").join("oreo_coreclr_bridge.dll"),
                    digest('a')
                ),
                (
                    dir.0.join("packs").join("a").join("OreoPack.A.dll"),
                    digest('b')
                ),
                (
                    dir.0.join("packs").join("b").join("OreoPack.B.dll"),
                    digest('c')
                ),
            ]
        );

        // Extra entries for files that are not the bridge or a declared pack
        // are rejected rather than ignored.
        let extra = coreclr_manifest(&format!(
            r#""bridge/oreo_coreclr_bridge.dll": "{}", "packs/a/OreoPack.A.dll": "{}", "packs/b/OreoPack.B.dll": "{}", "unrelated.dll": "{}""#,
            digest('a'),
            digest('b'),
            digest('c'),
            digest('d')
        ));
        std::fs::write(&manifest, &extra).unwrap();
        let error = load_manifest(&manifest).expect_err("unknown hash entry must be rejected");
        assert!(
            error.contains("does not match the bridge or any declared pack"),
            "{error}"
        );

        // Malformed digests and path-escaping hash keys fail during parsing.
        let malformed = coreclr_manifest(&format!(
            r#""bridge/oreo_coreclr_bridge.dll": "{}", "packs/a/OreoPack.A.dll": "{}", "packs/b/OreoPack.B.dll": "xyz""#,
            digest('a'),
            digest('b')
        ));
        std::fs::write(&manifest, &malformed).unwrap();
        let error = load_manifest(&manifest).expect_err("malformed hash must be rejected");
        assert!(error.contains("64 hexadecimal characters"), "{error}");

        let escaping = coreclr_manifest(&format!(
            r#""../outside.dll": "{}", "bridge/oreo_coreclr_bridge.dll": "{}", "packs/a/OreoPack.A.dll": "{}", "packs/b/OreoPack.B.dll": "{}""#,
            digest('a'),
            digest('a'),
            digest('b'),
            digest('c')
        ));
        std::fs::write(&manifest, &escaping).unwrap();
        let error = load_manifest(&manifest).expect_err("escaping hash key must be rejected");
        assert!(error.contains("escapes its directory"), "{error}");
    }

    /// QA n3: on Windows the manifest may spell the same existing bridge/pack
    /// with different separators or (on a case-insensitive volume) case in
    /// `bridge`, `packs` and the `hashes` keys. Canonical comparison must
    /// accept complete coverage while still rejecting unknown/missing entries.
    #[test]
    #[cfg(windows)]
    fn coreclr_hash_paths_accept_windows_separator_and_case_aliases() {
        let dir = TempDir::new("coreclr-hash-alias");
        write_coreclr_packs(&dir);
        let manifest = dir.write("manifest.json", "");
        let expected = [
            ("bridge/oreo_coreclr_bridge.dll", 'a'),
            ("packs/a/OreoPack.A.dll", 'b'),
            ("packs/b/OreoPack.B.dll", 'c'),
        ];
        let check = |text: &str, label: &str| {
            std::fs::write(&manifest, text).unwrap();
            let plan = load_manifest(&manifest)
                .unwrap_or_else(|error| panic!("{label} aliases must be accepted: {error}"));
            assert_eq!(plan.len(), 1, "{label}");
            let coreclr = plan[0].3.as_ref().expect("coreclr plan");
            assert_eq!(coreclr.packs.len(), 2, "{label}");
            assert_eq!(coreclr.hashes.len(), 3, "{label}");
            for ((resolved, actual_digest), (relative, digit)) in
                coreclr.hashes.iter().zip(expected)
            {
                assert_eq!(*actual_digest, digest(digit), "{label} hash for {relative}");
                assert_eq!(
                    std::fs::canonicalize(resolved).expect("hashed artifact exists"),
                    std::fs::canonicalize(dir.0.join(relative)).expect("expected artifact exists"),
                    "{label}: coverage maps alias {relative} to the actual on-disk file"
                );
            }
        };

        // Mixed `/`, `\` and `.` spellings resolve to the same files on every
        // Windows volume, including case-sensitive directories.
        let separators = format!(
            r#"{{
  "schema": 1,
  "trust": "trusted",
  "components": [{{ "id": "demo.a", "version": "1.0.0", "schema": 1 }}],
  "runtimes": {{
    "coreclr": {{
      "kind": "coreclr",
      "bridge": "bridge\\oreo_coreclr_bridge.dll",
      "packs": ["packs/a/./OreoPack.A.dll", "packs\\b\\OreoPack.B.dll"],
      "hashes": {{ "bridge/./oreo_coreclr_bridge.dll": "{}", "packs\\a\\OreoPack.A.dll": "{}", "packs/b/OreoPack.B.dll": "{}" }}
    }}
  }}
}}"#,
            digest('a'),
            digest('b'),
            digest('c')
        );
        check(&separators, "separator/dot");

        // Case aliases are the original qa-round44 n3 false rejection. They
        // are only valid when the volume really resolves them; on a
        // case-sensitive directory uppercase paths genuinely do not exist, so
        // fail-closed is the correct result there.
        let case_alias_supported =
            std::fs::canonicalize(dir.0.join("BRIDGE/OREOCORECLR_BRIDGE.DLL")).is_ok();
        if case_alias_supported {
            let case_aliased = format!(
                r#"{{
  "schema": 1,
  "trust": "trusted",
  "components": [{{ "id": "demo.a", "version": "1.0.0", "schema": 1 }}],
  "runtimes": {{
    "coreclr": {{
      "kind": "coreclr",
      "bridge": "BRIDGE/OreoCoreCLR_Bridge.DLL",
      "packs": ["PACKS/A/OreoPack.A.DLL", "Packs/B/oreopack.b.dll"],
      "hashes": {{ "bridge\\oreocoreclr_bridge.dll": "{}", "packs/a/oreopack.a.dll": "{}", "packs/b/OreoPack.B.DLL": "{}" }}
    }}
  }}
}}"#,
                digest('a'),
                digest('b'),
                digest('c')
            );
            check(&case_aliased, "case-insensitive volume");
        } else {
            eprintln!(
                "note: {} is case-sensitive; uppercase case-alias half not applicable",
                dir.0.display()
            );
        }
    }

    #[test]
    fn coreclr_rejects_legacy_single_sha256_coverage() {
        let dir = TempDir::new("coreclr-legacy-sha");
        write_coreclr_packs(&dir);
        let manifest = dir.write("manifest.json", "");

        // Legacy field on a multi-pack entry previously checked only the first
        // pack; it is now rejected as ambiguous/incomplete.
        let legacy = format!(
            r#"{{
  "schema": 1,
  "trust": "trusted",
  "runtimes": {{
    "coreclr": {{
      "kind": "coreclr",
      "bridge": "bridge/oreo_coreclr_bridge.dll",
      "packs": ["packs/a/OreoPack.A.dll", "packs/b/OreoPack.B.dll"],
      "sha256": "{}"
    }}
  }}
}}"#,
            digest('a')
        );
        std::fs::write(&manifest, &legacy).unwrap();
        let error = load_manifest(&manifest).expect_err("legacy coreclr sha256 must be rejected");
        assert!(error.contains("must not use a single 'sha256'"), "{error}");
        assert!(error.contains("hashes"), "{error}");

        // Same for the single-pack `path` form: the bridge would stay unhashed.
        let legacy_single = format!(
            r#"{{
  "schema": 1,
  "runtimes": [
    {{
      "kind": "coreclr",
      "path": "packs/a/OreoPack.A.dll",
      "bridge": "bridge/oreo_coreclr_bridge.dll",
      "sha256": "{}"
    }}
  ]
}}"#,
            digest('a')
        );
        std::fs::write(&manifest, &legacy_single).unwrap();
        let error = load_manifest(&manifest).expect_err("legacy single-pack sha256 must be rejected");
        assert!(error.contains("must not use a single 'sha256'"), "{error}");
    }

    #[test]
    fn nativeaot_sha256_still_covers_the_runtime_path() {
        let dir = TempDir::new("nativeaot-sha");
        let manifest = dir.write("manifest.json", "");

        let hashed = format!(
            r#"{{
  "schema": 1,
  "trust": "trusted",
  "runtimes": [
    {{ "kind": "nativeaot-pack", "path": "win-x64/Pack.dll", "sha256": "{}" }}
  ]
}}"#,
            digest('A')
        );
        std::fs::write(&manifest, &hashed).unwrap();
        let plan = load_manifest(&manifest).expect("nativeaot sha256 must keep working");
        assert_eq!(plan.len(), 1);
        assert_eq!(plan[0].0, dir.0.join("win-x64").join("Pack.dll"));
        assert_eq!(plan[0].2.as_deref(), Some(digest('a').as_str()));
        assert!(plan[0].3.is_none());

        let malformed = r#"{
  "schema": 1,
  "runtimes": [
    { "kind": "nativeaot-pack", "path": "win-x64/Pack.dll", "sha256": "not-a-digest" }
  ]
}"#;
        std::fs::write(&manifest, malformed).unwrap();
        let error = load_manifest(&manifest).expect_err("malformed nativeaot sha256 must be rejected");
        assert!(error.contains("64 hexadecimal characters"), "{error}");

        let unsupported = format!(
            r#"{{
  "schema": 1,
  "runtimes": [
    {{ "kind": "nativeaot-pack", "path": "win-x64/Pack.dll", "hashes": {{ "win-x64/Pack.dll": "{}" }} }}
  ]
}}"#,
            digest('a')
        );
        std::fs::write(&manifest, &unsupported).unwrap();
        let error = load_manifest(&manifest).expect_err("hashes on nativeaot must be rejected");
        assert!(error.contains("only supported for coreclr"), "{error}");
    }

    #[test]
    fn bad_manifests_and_missing_coreclr_packs_are_rejected() {
        let dir = TempDir::new("bad-manifests");
        let manifest = dir.write("manifest.json", "");

        for (name, content, needle) in [
            ("invalid-json", "{ this is not json", "parse manifest"),
            (
                "untrusted",
                r#"{"schema":1,"trust":"untrusted","runtimes":[]}"#,
                "untrusted native extension",
            ),
            (
                "bad-schema",
                r#"{"schema":2,"runtimes":[]}"#,
                "unsupported manifest schema",
            ),
            (
                "no-runtime",
                r#"{"schema":1,"runtimes":{"nonexistent-rid":{"kind":"nativeaot-pack","path":"x.dll"}}}"#,
                "manifest has no runtime entry",
            ),
            (
                "escape",
                r#"{"schema":1,"runtimes":[{"kind":"nativeaot-pack","path":"../x.dll"}]}"#,
                "escapes its directory",
            ),
            (
                "missing-coreclr-pack",
                r#"{"schema":1,"runtimes":{"coreclr":{"kind":"coreclr","bridge":"bridge.dll","packs":["packs/missing.dll"]}}}"#,
                "coreclr pack not found",
            ),
            (
                "coreclr-without-bridge",
                r#"{"schema":1,"runtimes":[{"kind":"coreclr","path":"packs/missing.dll"}]}"#,
                "coreclr runtime requires a bridge path",
            ),
        ] {
            std::fs::write(&manifest, content).unwrap();
            let error = load_manifest(&manifest)
                .expect_err(&format!("manifest case {name} should be rejected"));
            assert!(
                error.contains(needle),
                "manifest case {name}: expected {needle:?} in {error:?}"
            );
        }
    }

    #[test]
    fn mods_dir_skips_broken_manifests_and_keeps_valid_mods() {
        let dir = TempDir::new("mods-dir-skip");
        let mods = dir.0.join("Mods");
        dir.write(
            "Mods/GoodMod/extensions/manifest.json",
            r#"{"schema":1,"trust":"trusted","runtimes":[{"kind":"nativeaot-pack","path":"win-x64/Pack.dll"}]}"#,
        );
        dir.write("Mods/BrokenMod/extensions/manifest.json", "{ not json");
        dir.write(
            "Mods/UntrustedMod/extensions/manifest.json",
            r#"{"schema":1,"trust":"untrusted","runtimes":[]}"#,
        );

        let plan = load_mods_dir(&mods).expect("valid mods must still load when others are broken");
        assert_eq!(plan.len(), 1);
        assert!(plan[0].0.ends_with(
            Path::new("GoodMod")
                .join("extensions")
                .join("win-x64")
                .join("Pack.dll")
        ));

        // A directory with only broken manifests still fails clearly.
        let all_bad = TempDir::new("mods-dir-all-bad");
        all_bad.write("Mods/BrokenMod/extensions/manifest.json", "{ not json");
        let error = load_mods_dir(&all_bad.0.join("Mods"))
            .expect_err("a directory with no valid manifests must fail");
        assert!(error.contains("no valid mod manifests"), "{error}");
        assert!(error.contains("1 skipped"), "{error}");
    }

    #[test]
    fn run_one_reports_load_failure_instead_of_panicking() {
        let dir = TempDir::new("missing-runtime");
        let missing = dir.0.join("definitely-missing-runtime.dll");
        let ok = run_one(&missing, &[], None, None);
        assert!(!ok, "missing runtime must fail the probe without panicking");
    }

    /// Round 64 (D6) probe-side fixture: one framework-dependent pack with a
    /// deps.json graph (own DLL + one flat managed dependency).
    const R64_PROBE_DEPS: &str = r#"{
  "runtimeTarget": { "name": ".NETCoreApp,Version=v10.0" },
  "targets": {
    ".NETCoreApp,Version=v10.0": {
      "OreoPack.A/1.0.0": { "runtime": { "OreoPack.A.dll": {} } },
      "Oreo.Extensions.Sdk/1.0.0": { "runtime": { "Oreo.Extensions.Sdk.dll": {} } }
    }
  }
}"#;

    fn write_strict_bundle(dir: &TempDir) {
        dir.write("bridge/oreo_coreclr_bridge.dll", "bridge-bytes");
        dir.write("packs/a/OreoPack.A.dll", "pack-a-bytes");
        dir.write("packs/a/OreoPack.A.runtimeconfig.json", r#"{"runtimeOptions":{}}"#);
        dir.write("packs/a/OreoPack.A.deps.json", R64_PROBE_DEPS);
        dir.write("packs/a/Oreo.Extensions.Sdk.dll", "sdk-bytes");
    }

    fn strict_probe_manifest(integrity: &str, hashes: &[(&str, String)]) -> String {
        let entries = hashes
            .iter()
            .map(|(path, digest)| format!("\"{path}\": \"{digest}\""))
            .collect::<Vec<_>>()
            .join(", ");
        format!(
            r#"{{
  "schema": 1,
  "trust": "trusted",
  "components": [{{ "id": "demo.a", "version": "1.0.0", "schema": 1 }}],
  "runtimes": [
    {{
      "kind": "coreclr",
      "bridge": "bridge/oreo_coreclr_bridge.dll",
      "packs": ["packs/a/OreoPack.A.dll"],
      "runtimeconfig": "packs/a/OreoPack.A.runtimeconfig.json",
      "integrity": "{integrity}",
      "hashes": {{ {entries} }}
    }}
  ]
}}"#
        )
    }

    /// Round 64 (D6): strict probe manifests must cover bridge + pack +
    /// runtimeconfig + deps.json + every managed dependency asset it lists;
    /// legacy manifests keep their historical bridge+packs-only behavior.
    #[test]
    fn strict_integrity_requires_complete_coreclr_closure_in_the_probe() {
        let dir = TempDir::new("strict-closure");
        write_strict_bundle(&dir);
        let manifest = dir.write("manifest.json", "");
        let full = [
            ("bridge/oreo_coreclr_bridge.dll", 'a'),
            ("packs/a/OreoPack.A.dll", 'b'),
            ("packs/a/OreoPack.A.runtimeconfig.json", 'c'),
            ("packs/a/OreoPack.A.deps.json", 'd'),
            ("packs/a/Oreo.Extensions.Sdk.dll", 'e'),
        ];
        let all: Vec<(&str, String)> = full
            .iter()
            .map(|(path, digit)| (*path, digest(*digit)))
            .collect();
        // Complete strict closure: accepted, bridge-first then pack,
        // runtimeconfig, deps.json, and dependency in closure order.
        std::fs::write(&manifest, strict_probe_manifest("strict", &all)).unwrap();
        let plan = load_manifest(&manifest).expect("complete strict closure must load");
        assert_eq!(plan.len(), 1);
        let coreclr = plan[0].3.as_ref().expect("coreclr plan");
        assert!(coreclr.strict);
        let expected_digits = ['a', 'b', 'c', 'd', 'e'];
        assert_eq!(coreclr.hashes.len(), expected_digits.len());
        for (index, (path, actual)) in coreclr.hashes.iter().enumerate() {
            let (relative, digit) = full[index];
            assert_eq!(digit, expected_digits[index]);
            assert_eq!(path, &dir.0.join(relative), "closure order for {relative}");
            assert_eq!(actual, &digest(digit), "digest for {relative}");
        }

        // Missing runtimeconfig, deps.json or dependency coverage is rejected.
        for (label, digit, needle) in [
            ("runtimeconfig", 'c', "missing sha256 for runtimeconfig"),
            ("deps.json", 'd', "missing sha256 for deps"),
            ("dependency", 'e', "missing sha256 for dependency"),
        ] {
            let partial: Vec<_> = all
                .iter()
                .filter(|(_, value)| *value != digest(digit))
                .cloned()
                .collect();
            std::fs::write(&manifest, strict_probe_manifest("strict", &partial)).unwrap();
            let error = load_manifest(&manifest).expect_err(&format!("missing {label} coverage"));
            assert!(error.contains("manifest hashes incomplete"), "{error}");
            assert!(error.contains(needle), "{label}: {error}");
        }
        // Strict with no hashes at all is rejected.
        std::fs::write(&manifest, strict_probe_manifest("strict", &[])).unwrap();
        let error = load_manifest(&manifest).expect_err("strict requires hashes");
        assert!(error.contains("integrity strict requires 'hashes'"), "{error}");

        // Unknown artifacts stay rejected under strict.
        let mut extra = all.clone();
        extra.push(("unrelated.dll", digest('f')));
        std::fs::write(&manifest, strict_probe_manifest("strict", &extra)).unwrap();
        let error = load_manifest(&manifest).expect_err("unknown artifact");
        assert!(error.contains("does not match the bridge or any declared pack"), "{error}");

        // Unknown integrity policy is rejected.
        std::fs::write(&manifest, strict_probe_manifest("permissive", &all)).unwrap();
        let error = load_manifest(&manifest).expect_err("unknown policy");
        assert!(error.contains("unsupported integrity policy"), "{error}");

        // Legacy behavior: bridge+pack only stays valid even though
        // runtimeconfig/deps/dependency files exist; runtimeconfig may be
        // added optionally; no hashes stays accepted.
        let legacy: Vec<_> = all[..2].to_vec();
        std::fs::write(&manifest, strict_probe_manifest("legacy", &legacy)).unwrap();
        let plan = load_manifest(&manifest).expect("legacy bridge+pack coverage");
        let coreclr = plan[0].3.as_ref().expect("coreclr plan");
        assert!(!coreclr.strict);
        assert_eq!(coreclr.hashes.len(), 2, "legacy coverage stays bridge+pack only");
        let with_runtimeconfig: Vec<_> = all[..3].to_vec();
        std::fs::write(&manifest, strict_probe_manifest("declared", &with_runtimeconfig)).unwrap();
        let plan = load_manifest(&manifest).expect("optional runtimeconfig coverage");
        let coreclr = plan[0].3.as_ref().expect("coreclr plan");
        assert_eq!(coreclr.hashes.len(), 3);
        assert_eq!(coreclr.hashes[2].0, dir.0.join("packs/a/OreoPack.A.runtimeconfig.json"));

        // No-hash legacy manifest (empty hashes map).
        let empty = strict_probe_manifest("", &[]);
        std::fs::write(&manifest, empty).unwrap();
        let plan = load_manifest(&manifest).expect("unhashed legacy manifest");
        assert!(plan[0].3.as_ref().expect("coreclr plan").hashes.is_empty());
    }

    /// Round 64 (D6): strict probe preflight fails closed on missing,
    /// malformed or escaping runtimeconfig/deps/dependency inputs; legacy
    /// unhashed manifests ignore dependency problems as before. NativeAOT
    /// strict requires a sha256 digest.
    #[test]
    fn strict_integrity_rejects_bad_dependency_inputs_in_the_probe() {
        // Missing runtimeconfig file.
        let dir = TempDir::new("strict-missing-runtimeconfig");
        dir.write("bridge/oreo_coreclr_bridge.dll", "bridge-bytes");
        dir.write("packs/a/OreoPack.A.dll", "pack-a-bytes");
        dir.write("packs/a/OreoPack.A.deps.json", R64_PROBE_DEPS);
        dir.write("packs/a/Oreo.Extensions.Sdk.dll", "sdk-bytes");
        let manifest = dir.write("manifest.json", "");
        std::fs::write(&manifest, strict_probe_manifest("strict", &[])).unwrap();
        let error = load_manifest(&manifest).expect_err("missing runtimeconfig");
        assert!(error.contains("integrity strict: runtimeconfig not found"), "{error}");

        // Missing deps.json.
        let dir = TempDir::new("strict-missing-deps");
        dir.write("bridge/oreo_coreclr_bridge.dll", "bridge-bytes");
        dir.write("packs/a/OreoPack.A.dll", "pack-a-bytes");
        dir.write("packs/a/OreoPack.A.runtimeconfig.json", r#"{"runtimeOptions":{}}"#);
        let manifest = dir.write("manifest.json", "");
        std::fs::write(&manifest, strict_probe_manifest("strict", &[])).unwrap();
        let error = load_manifest(&manifest).expect_err("missing deps");
        assert!(error.contains("integrity strict: dependency manifest not found"), "{error}");

        // Malformed deps.json.
        let dir = TempDir::new("strict-malformed-deps");
        write_strict_bundle(&dir);
        std::fs::write(dir.0.join("packs/a/OreoPack.A.deps.json"), "{ not json").unwrap();
        let manifest = dir.write("manifest.json", "");
        std::fs::write(&manifest, strict_probe_manifest("strict", &[])).unwrap();
        let error = load_manifest(&manifest).expect_err("malformed deps");
        assert!(error.contains("integrity strict"), "{error}");
        assert!(error.contains("parse dependency manifest"), "{error}");

        // deps.json lists a missing dependency asset.
        let dir = TempDir::new("strict-missing-asset");
        write_strict_bundle(&dir);
        std::fs::remove_file(dir.0.join("packs/a/Oreo.Extensions.Sdk.dll")).unwrap();
        let manifest = dir.write("manifest.json", "");
        std::fs::write(&manifest, strict_probe_manifest("strict", &[])).unwrap();
        let error = load_manifest(&manifest).expect_err("missing dependency");
        assert!(error.contains("integrity strict: dependency asset"), "{error}");
        assert!(error.contains("Oreo.Extensions.Sdk.dll"), "{error}");

        // Escaping dependency asset path.
        let dir = TempDir::new("strict-escaping-asset");
        write_strict_bundle(&dir);
        std::fs::write(
            dir.0.join("packs/a/OreoPack.A.deps.json"),
            r#"{"runtimeTarget":{"name":"t"},"targets":{"t":{"Escape/1.0.0":{"runtime":{"../outside.dll":{}}}}}}"#,
        )
        .unwrap();
        let manifest = dir.write("manifest.json", "");
        std::fs::write(&manifest, strict_probe_manifest("strict", &[])).unwrap();
        let error = load_manifest(&manifest).expect_err("escaping asset");
        assert!(error.contains("escapes its pack directory"), "{error}");

        // Legacy unhashed manifest ignores a malformed deps.json.
        std::fs::write(dir.0.join("packs/a/OreoPack.A.deps.json"), "{ not json").unwrap();
        std::fs::write(&manifest, strict_probe_manifest("", &[])).unwrap();
        load_manifest(&manifest).expect("legacy unhashed manifest stays accepted");

        // Strict NativeAOT requires sha256; legacy NativeAOT without it works.
        let dir = TempDir::new("strict-nativeaot");
        let manifest = dir.write("manifest.json", "");
        std::fs::write(
            &manifest,
            r#"{"schema":1,"runtimes":[{"kind":"nativeaot-pack","path":"win-x64/Pack.dll","integrity":"strict"}]}"#,
        )
        .unwrap();
        let error = load_manifest(&manifest).expect_err("strict nativeaot without digest");
        assert!(error.contains("requires a sha256 digest"), "{error}");
        let with_digest = format!(
            r#"{{"schema":1,"runtimes":[{{"kind":"nativeaot-pack","path":"win-x64/Pack.dll","integrity":"strict","sha256":"{}"}}]}}"#,
            digest('a')
        );
        std::fs::write(&manifest, with_digest).unwrap();
        let plan = load_manifest(&manifest).expect("strict nativeaot with digest");
        assert_eq!(plan[0].2.as_deref(), Some(digest('a').as_str()));
        std::fs::write(
            &manifest,
            r#"{"schema":1,"runtimes":[{"kind":"nativeaot-pack","path":"win-x64/Pack.dll"}]}"#,
        )
        .unwrap();
        load_manifest(&manifest).expect("legacy nativeaot without digest");
    }
}

/// A self-contained distribution keeps `runtime/host/fxr/<ver>/hostfxr.dll`
/// and `runtime/shared/Microsoft.NETCore.App/<ver>` beside the manifest.
fn find_bundled_runtime(base: &Path) -> Option<(PathBuf, PathBuf)> {
    let runtime = base.join("runtime");
    let fxr_root = runtime.join("host").join("fxr");
    let mut versions: Vec<(Vec<u32>, PathBuf)> = std::fs::read_dir(&fxr_root)
        .ok()?
        .filter_map(|entry| {
            let entry = entry.ok()?;
            let path = entry.path();
            if !path.join("hostfxr.dll").is_file() {
                return None;
            }
            let version = entry
                .file_name()
                .to_string_lossy()
                .split('.')
                .filter_map(|part| part.parse::<u32>().ok())
                .collect();
            Some((version, path))
        })
        .collect();
    versions.sort_by(|a, b| a.0.cmp(&b.0));
    let (_, fxr_dir) = versions.pop()?;
    let root = std::fs::canonicalize(&runtime).ok().unwrap_or(runtime);
    let hostfxr = fxr_dir.join("hostfxr.dll");
    let hostfxr = std::fs::canonicalize(&hostfxr).ok().unwrap_or(hostfxr);
    Some((root, hostfxr))
}

fn resolve_manifest_path(base: &Path, raw: &str) -> Result<PathBuf, String> {
    let relative = Path::new(raw);
    if relative.is_absolute()
        || relative
            .components()
            .any(|part| matches!(part, std::path::Component::ParentDir))
    {
        return Err(format!("manifest runtime path escapes its directory: {raw}"));
    }
    Ok(base.join(relative))
}

fn load_mods_dir(
    dir: &Path,
) -> Result<Vec<(PathBuf, Vec<ManifestComponent>, Option<String>, Option<CoreClrPlan>)>, String> {
    let entries = std::fs::read_dir(dir).map_err(|error| format!("read {}: {error}", dir.display()))?;
    let mut manifests = Vec::new();
    for entry in entries {
        let entry = entry.map_err(|error| format!("read {}: {error}", dir.display()))?;
        let path = entry.path();
        if path.is_dir() {
            let candidate = path.join("extensions").join("manifest.json");
            if candidate.is_file() {
                manifests.push(candidate);
            }
        }
    }
    manifests.sort();
    let mut plan = Vec::new();
    let mut skipped = 0usize;
    for manifest in manifests {
        match load_manifest(&manifest) {
            Ok(entries) => plan.extend(entries),
            Err(error) => {
                // Mirror the engine's fail-open `Mods/` scan: report the broken
                // manifest and keep loading the remaining valid mods instead
                // of failing the whole directory on the first bad file.
                println!("manifest skipped: {}: {error}", manifest.display());
                skipped += 1;
            }
        }
    }
    if plan.is_empty() {
        return Err(format!(
            "no valid mod manifests under {} ({skipped} skipped)",
            dir.display()
        ));
    }
    Ok(plan)
}

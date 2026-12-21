//! Negative fixtures for `LoadedRuntime::load` (D6 hardening).
//!
//! Each test compiles a tiny `cdylib` with the same `oreo_ext_*` C ABI as a
//! real NativeAOT pack or the CoreCLR bridge, then loads it through the
//! public loader. The fixtures are plain Rust with no external crates, so the
//! tests run under `cargo test --offline`.
//!
//! The first test is the regression for the original defect: a runtime whose
//! `oreo_ext_describe()` returns NULL used to be dereferenced unconditionally.

use oreo_ext_native::{LoadedRuntime, OreoHostApi};
use std::path::PathBuf;
use std::process::Command;

#[cfg(target_os = "windows")]
const DLL_SUFFIX: &str = ".dll";
#[cfg(target_os = "macos")]
const DLL_SUFFIX: &str = ".dylib";
#[cfg(all(unix, not(target_os = "macos")))]
const DLL_SUFFIX: &str = ".so";

/// ABI definitions shared by every fixture. Layouts mirror the C# SDK.
const COMMON: &str = r#"
#![allow(non_snake_case)]
use std::ffi::{c_char, c_void};

/// Wrapper so immutable raw-pointer descriptors may live in `static`s.
pub struct Static<T>(pub T);
unsafe impl<T> Sync for Static<T> {}

#[repr(C)]
#[derive(Clone, Copy)]
pub struct OreoComponentInfo {
    pub id: *const c_char,
    pub version: *const c_char,
    pub flags: u64,
    pub schema: u32,
    pub padding: u32,
}

#[repr(C)]
#[derive(Clone, Copy)]
pub struct OreoRuntimeDescriptor {
    pub abi_major: u32,
    pub abi_minor: u32,
    pub backend_kind: u32,
    pub component_count: u32,
    pub runtime_id: *const c_char,
    pub runtime_version: *const c_char,
    pub components: *const OreoComponentInfo,
    pub capabilities: u64,
}

const _: () = {
    assert!(std::mem::size_of::<OreoRuntimeDescriptor>() == 48);
    assert!(std::mem::size_of::<OreoComponentInfo>() == 32);
};

#[unsafe(no_mangle)]
pub extern "C" fn oreo_ext_initialize(
    _host: *mut c_void,
    _config: *const u8,
    _config_len: usize,
) -> i32 {
    0
}

#[unsafe(no_mangle)]
pub extern "C" fn oreo_ext_dispatch(_call: *mut c_void) -> i32 {
    0
}

#[unsafe(no_mangle)]
pub extern "C" fn oreo_ext_save_state(_writer: *mut c_void) -> i32 {
    0
}

#[unsafe(no_mangle)]
pub extern "C" fn oreo_ext_load_state(_data: *const u8, _len: usize) -> i32 {
    0
}
"#;

/// Default shutdown export shared by the ordinary fixtures. The shutdown
/// lifecycle test supplies its own `oreo_ext_shutdown` instead.
const DEFAULT_SHUTDOWN: &str = r#"
#[unsafe(no_mangle)]
pub extern "C" fn oreo_ext_shutdown() -> i32 {
    0
}
"#;

/// Per-test fixture directory plus the compiled fake runtime. Dropping it
/// removes the directory, so the tests leave no `.rs`/DLL/PDB artefacts in the
/// system temp directory. `LoadedRuntime` values are declared after the
/// fixture, so on Windows the library handle is released before cleanup.
struct Fixture {
    dir: PathBuf,
    library: PathBuf,
}

impl Fixture {
    fn library(&self) -> &PathBuf {
        &self.library
    }
}

impl Drop for Fixture {
    fn drop(&mut self) {
        let _ = std::fs::remove_dir_all(&self.dir);
    }
}

fn build_fixture(crate_name: &str, body: &str) -> Fixture {
    build_fixture_with_shutdown(crate_name, body, true)
}

fn build_fixture_with_shutdown(crate_name: &str, body: &str, default_shutdown: bool) -> Fixture {
    let dir = std::env::temp_dir().join(format!(
        "oreo-ext-native-loader-{}-{crate_name}",
        std::process::id()
    ));
    // A previous crashed run may have reused this PID; start from a clean dir.
    let _ = std::fs::remove_dir_all(&dir);
    std::fs::create_dir_all(&dir).expect("create fixture directory");
    let source = dir.join(format!("{crate_name}.rs"));
    let library = dir.join(format!("{crate_name}{DLL_SUFFIX}"));
    let source_text = if default_shutdown {
        format!("{COMMON}\n{DEFAULT_SHUTDOWN}\n{body}\n")
    } else {
        format!("{COMMON}\n{body}\n")
    };
    std::fs::write(&source, source_text).expect("write fixture source");
    // Honor the toolchain cargo selected for this build; fall back to PATH.
    let rustc = std::env::var_os("RUSTC").unwrap_or_else(|| "rustc".into());
    let output = Command::new(&rustc)
        .args([
            "--edition",
            "2021",
            "--crate-type",
            "cdylib",
            "--crate-name",
            crate_name,
            "-C",
            "opt-level=0",
            "-o",
        ])
        .arg(&library)
        .arg(&source)
        .output()
        .unwrap_or_else(|error| {
            panic!(
                "run rustc to build the fake extension runtime (RUSTC or PATH, tried {}): {error}",
                rustc.to_string_lossy()
            )
        });
    assert!(
        output.status.success(),
        "rustc failed to build fixture {crate_name}:\n{}\n{}",
        String::from_utf8_lossy(&output.stdout),
        String::from_utf8_lossy(&output.stderr)
    );
    assert!(library.is_file(), "fixture library was not created");
    Fixture { dir, library }
}

fn load_error(library: &PathBuf) -> String {
    match unsafe { LoadedRuntime::load(library) } {
        Ok(_) => panic!(
            "fixture {} unexpectedly loaded; expected an Err",
            library.display()
        ),
        Err(error) => error,
    }
}

#[test]
fn null_describe_runtime_returns_error_instead_of_dereferencing_null() {
    let fixture = build_fixture(
        "oreo_fixture_null_describe",
        r#"
#[unsafe(no_mangle)]
pub extern "C" fn oreo_ext_describe() -> *const OreoRuntimeDescriptor {
    std::ptr::null()
}
"#,
    );
    let error = load_error(fixture.library());
    assert!(
        error.contains("oreo_ext_describe returned NULL"),
        "missing NULL diagnostic: {error}"
    );
    assert!(
        error.contains("oreo_fixture_null_describe"),
        "error should name the runtime path: {error}"
    );
}

#[test]
fn valid_fixture_runtime_loads_and_exposes_its_descriptor() {
    let fixture = build_fixture(
        "oreo_fixture_valid",
        r#"
static ID: &[u8] = b"fixture.runtime\0";
static VERSION: &[u8] = b"9.9.9\0";
static COMPONENT_ID: &[u8] = b"fixture.component\0";
static COMPONENT_VERSION: &[u8] = b"1.2.3\0";

static COMPONENT: Static<OreoComponentInfo> = Static(OreoComponentInfo {
    id: COMPONENT_ID.as_ptr() as *const c_char,
    version: COMPONENT_VERSION.as_ptr() as *const c_char,
    flags: 0,
    schema: 4,
    padding: 0,
});

static DESCRIPTOR: Static<OreoRuntimeDescriptor> = Static(OreoRuntimeDescriptor {
    abi_major: 1,
    abi_minor: 0,
    backend_kind: 2,
    component_count: 1,
    runtime_id: ID.as_ptr() as *const c_char,
    runtime_version: VERSION.as_ptr() as *const c_char,
    components: std::ptr::addr_of!(COMPONENT.0),
    capabilities: 0x14,
});

#[unsafe(no_mangle)]
pub extern "C" fn oreo_ext_describe() -> *const OreoRuntimeDescriptor {
    std::ptr::addr_of!(DESCRIPTOR.0)
}
"#,
    );
    let runtime = match unsafe { LoadedRuntime::load(fixture.library()) } {
        Ok(runtime) => runtime,
        Err(error) => panic!("valid fixture failed to load: {error}"),
    };
    let descriptor = runtime.descriptor();
    assert_eq!(descriptor.abi_major, 1);
    assert_eq!(descriptor.abi_minor, 0);
    assert_eq!(descriptor.backend_kind, 2);
    assert_eq!(descriptor.capabilities, 0x14);
    assert_eq!(runtime.runtime_id(), "fixture.runtime");
    assert_eq!(runtime.runtime_version(), "9.9.9");
    assert_eq!(
        runtime.components(),
        vec![("fixture.component".to_string(), "1.2.3".to_string(), 0, 4)]
    );
    let mut host = OreoHostApi::new();
    assert_eq!(runtime.initialize(&mut host), 0);
    assert_eq!(runtime.shutdown(), 0);
}

#[test]
fn descriptor_with_null_runtime_id_is_rejected_by_the_loader() {
    let fixture = build_fixture(
        "oreo_fixture_null_runtime_id",
        r#"
static VERSION: &[u8] = b"1.0.0\0";
static DESCRIPTOR: Static<OreoRuntimeDescriptor> = Static(OreoRuntimeDescriptor {
    abi_major: 1,
    abi_minor: 0,
    backend_kind: 1,
    component_count: 0,
    runtime_id: std::ptr::null(),
    runtime_version: VERSION.as_ptr() as *const c_char,
    components: std::ptr::null(),
    capabilities: 0,
});

#[unsafe(no_mangle)]
pub extern "C" fn oreo_ext_describe() -> *const OreoRuntimeDescriptor {
    std::ptr::addr_of!(DESCRIPTOR.0)
}
"#,
    );
    let error = load_error(fixture.library());
    assert!(
        error.contains("null runtime_id pointer"),
        "missing null runtime_id diagnostic: {error}"
    );
}

/// Mirrors a hardened CoreCLR bridge whose managed pack failed to load: the
/// descriptor export is a stable, non-null, ABI-incompatible empty sentinel and
/// the root cause is available through `oreo_ext_last_error()`.
#[test]
fn runtime_reported_last_error_is_surfaced_by_the_loader() {
    let fixture = build_fixture(
        "oreo_fixture_failed_bridge",
        r#"
static EMPTY_ID: &[u8] = b"oreo.coreclr.bridge\0";
static EMPTY_VERSION: &[u8] = b"failed\0";
static MESSAGE: &[u8] = b"managed pack not found: packs/missing.dll\0";

static FAILED: Static<OreoRuntimeDescriptor> = Static(OreoRuntimeDescriptor {
    abi_major: 0,
    abi_minor: 0,
    backend_kind: 0,
    component_count: 0,
    runtime_id: EMPTY_ID.as_ptr() as *const c_char,
    runtime_version: EMPTY_VERSION.as_ptr() as *const c_char,
    components: std::ptr::null(),
    capabilities: 0,
});

#[unsafe(no_mangle)]
pub extern "C" fn oreo_ext_describe() -> *const OreoRuntimeDescriptor {
    std::ptr::addr_of!(FAILED.0)
}

#[unsafe(no_mangle)]
pub extern "C" fn oreo_ext_last_error() -> *const c_char {
    MESSAGE.as_ptr() as *const c_char
}
"#,
    );
    let error = load_error(fixture.library());
    assert!(
        error.contains("failed to load"),
        "missing failed-to-load diagnostic: {error}"
    );
    assert!(
        error.contains("managed pack not found: packs/missing.dll"),
        "root cause from oreo_ext_last_error was not surfaced: {error}"
    );
}

/// D6/M2 regression: a healthy v1 descriptor must be accepted even when the
/// runtime still exports a non-empty `oreo_ext_last_error()` (for example a
/// stale message from an earlier failed load attempt). The old loader queried
/// last_error unconditionally before validating the descriptor and rejected
/// this runtime forever.
#[test]
fn valid_descriptor_with_stale_last_error_is_not_rejected() {
    let fixture = build_fixture(
        "oreo_fixture_valid_stale_last_error",
        r#"
static ID: &[u8] = b"fixture.recovered\0";
static VERSION: &[u8] = b"2.0.0\0";
static COMPONENT_ID: &[u8] = b"fixture.recovered.component\0";
static COMPONENT_VERSION: &[u8] = b"1.0.0\0";
static STALE_ERROR: &[u8] = b"stale failure from an earlier load attempt\0";

static COMPONENT: Static<OreoComponentInfo> = Static(OreoComponentInfo {
    id: COMPONENT_ID.as_ptr() as *const c_char,
    version: COMPONENT_VERSION.as_ptr() as *const c_char,
    flags: 0,
    schema: 1,
    padding: 0,
});

static DESCRIPTOR: Static<OreoRuntimeDescriptor> = Static(OreoRuntimeDescriptor {
    abi_major: 1,
    abi_minor: 0,
    backend_kind: 2,
    component_count: 1,
    runtime_id: ID.as_ptr() as *const c_char,
    runtime_version: VERSION.as_ptr() as *const c_char,
    components: std::ptr::addr_of!(COMPONENT.0),
    capabilities: 0x14,
});

#[unsafe(no_mangle)]
pub extern "C" fn oreo_ext_describe() -> *const OreoRuntimeDescriptor {
    std::ptr::addr_of!(DESCRIPTOR.0)
}

#[unsafe(no_mangle)]
pub extern "C" fn oreo_ext_last_error() -> *const c_char {
    STALE_ERROR.as_ptr() as *const c_char
}
"#,
    );
    let runtime = match unsafe { LoadedRuntime::load(fixture.library()) } {
        Ok(runtime) => runtime,
        Err(error) => panic!(
            "healthy descriptor must not be rejected because of a stale last_error: {error}"
        ),
    };
    assert_eq!(runtime.runtime_id(), "fixture.recovered");
    assert_eq!(runtime.runtime_version(), "2.0.0");
    let descriptor = runtime.descriptor();
    assert_eq!(descriptor.abi_major, 1);
    assert_eq!(descriptor.abi_minor, 0);
    assert_eq!(descriptor.backend_kind, 2);
    assert_eq!(descriptor.capabilities, 0x14);
    assert_eq!(
        runtime.components(),
        vec![(
            "fixture.recovered.component".to_string(),
            "1.0.0".to_string(),
            0,
            1
        )]
    );
    let mut host = OreoHostApi::new();
    assert_eq!(runtime.initialize(&mut host), 0);
    assert_eq!(runtime.shutdown(), 0);
}

/// Round 64 (D6): `Drop for LoadedRuntime` forwards the optional
/// `oreo_ext_shutdown` export exactly once while the library is still mapped;
/// an explicit `shutdown()` call is not repeated by the later drop. The
/// fixture appends one byte to a marker file each time its shutdown export
/// runs, so both paths are observable across the FFI boundary.
#[test]
fn drop_invokes_shutdown_once_and_explicit_shutdown_is_not_repeated() {
    let marker = std::env::temp_dir().join(format!(
        "oreo-ext-native-shutdown-marker-{}.txt",
        std::process::id()
    ));
    let _ = std::fs::remove_file(&marker);
    let marker_literal = format!("{:?}", marker.to_string_lossy());
    let body = [
        r#"use std::io::Write;
const SHUTDOWN_MARKER: &str = "#,
        marker_literal.as_str(),
        r#";
static ID: &[u8] = b"fixture.shutdown\0";
static VERSION: &[u8] = b"1.0.0\0";
static DESCRIPTOR: Static<OreoRuntimeDescriptor> = Static(OreoRuntimeDescriptor {
    abi_major: 1,
    abi_minor: 0,
    backend_kind: 2,
    component_count: 0,
    runtime_id: ID.as_ptr() as *const c_char,
    runtime_version: VERSION.as_ptr() as *const c_char,
    components: std::ptr::null(),
    capabilities: 0x2,
});

#[unsafe(no_mangle)]
pub extern "C" fn oreo_ext_describe() -> *const OreoRuntimeDescriptor {
    std::ptr::addr_of!(DESCRIPTOR.0)
}

#[unsafe(no_mangle)]
pub extern "C" fn oreo_ext_shutdown() -> i32 {
    let mut file = std::fs::OpenOptions::new()
        .create(true)
        .append(true)
        .open(SHUTDOWN_MARKER)
        .expect("open shutdown marker");
    file.write_all(b"x").expect("append shutdown marker");
    0
}
"#,
    ]
    .concat();
    let fixture = build_fixture_with_shutdown("oreo_fixture_shutdown_once", &body, false);

    // Implicit Drop path: the runtime was never explicitly shut down.
    let runtime = match unsafe { LoadedRuntime::load(fixture.library()) } {
        Ok(runtime) => runtime,
        Err(error) => panic!("shutdown fixture failed to load: {error}"),
    };
    drop(runtime);
    let calls_after_implicit_drop = std::fs::read_to_string(&marker)
        .expect("Drop must invoke oreo_ext_shutdown and write the marker")
        .len();
    assert_eq!(
        calls_after_implicit_drop, 1,
        "Drop invokes oreo_ext_shutdown exactly once"
    );

    // Explicit path: shutdown() runs the export once; the later Drop must not
    // invoke it a second time.
    std::fs::remove_file(&marker).expect("reset shutdown marker");
    let runtime = match unsafe { LoadedRuntime::load(fixture.library()) } {
        Ok(runtime) => runtime,
        Err(error) => panic!("shutdown fixture reload failed: {error}"),
    };
    assert_eq!(runtime.shutdown(), 0);
    assert_eq!(
        std::fs::read_to_string(&marker)
            .expect("explicit shutdown marker")
            .len(),
        1,
        "explicit shutdown invokes oreo_ext_shutdown once"
    );
    drop(runtime);
    assert_eq!(
        std::fs::read_to_string(&marker)
            .expect("marker after explicit shutdown + Drop")
            .len(),
        1,
        "Drop must not repeat an explicit shutdown"
    );
    let _ = std::fs::remove_file(&marker);
}

/// Minor m2: the fixture directory (source, DLL and any PDB) is removed when
/// the guard is dropped, so repeated test runs leave no temp leftovers.
#[test]
fn fixture_directory_is_removed_on_drop() {
    let fixture = build_fixture(
        "oreo_fixture_cleanup",
        r#"
#[unsafe(no_mangle)]
pub extern "C" fn oreo_ext_describe() -> *const OreoRuntimeDescriptor {
    std::ptr::null()
}
"#,
    );
    let dir = fixture.dir.clone();
    let library = fixture.library.clone();
    assert!(dir.is_dir(), "fixture directory exists while guard is alive");
    assert!(library.is_file(), "fixture library exists while guard is alive");
    drop(fixture);
    assert!(
        !dir.exists(),
        "fixture directory {} must be removed on drop",
        dir.display()
    );
}

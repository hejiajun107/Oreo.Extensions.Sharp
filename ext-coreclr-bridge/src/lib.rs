//! Native CoreCLR bridge prototype.
//!
//! Exports the same `oreo_ext_*` C ABI as a NativeAOT pack, but forwards every
//! call to the generated `OreoRuntimeExports` methods of a managed pack loaded
//! through hostfxr. The bridge reads the managed pack path from
//! `OREO_CORECLR_PACK` (and optionally `OREO_CORECLR_RUNTIMECONFIG`,
//! `OREO_HOSTFXR`) so the prototype can be exercised with `ext_probe` before
//! manifest-driven bridge configuration is finalized.
//!
//! # Failure handling (D6 hardening)
//!
//! A bridge DLL can be present while its managed pack, runtimeconfig, hostfxr
//! or a pack export is missing or broken. Loading is attempted lazily on the
//! first `oreo_ext_*` call and every failure is contained:
//!
//! * `oreo_ext_describe()` **never returns NULL**. When the bridge is not
//!   loaded, the healthy runtime is absent, or a managed pack's describe
//!   returned NULL, it returns a stable static sentinel descriptor with
//!   `abi_major == 0` (incompatible with every engine ABI), `abi_minor == 0`,
//!   `backend_kind == 0`, `component_count == 0`, `capabilities == 0` and
//!   non-null static `runtime_id`/`runtime_version` strings. New loaders reject
//!   it and report [`oreo_ext_last_error()`]; older loaders that only compare
//!   `abi_major != 1` report an ABI mismatch instead of dereferencing NULL.
//! * `oreo_ext_last_error() -> *const c_char` is an additive v1 export that
//!   returns the root cause of the most recent failed bridge load attempt as a
//!   NUL-terminated UTF-8 string valid for the process lifetime, or an empty
//!   string when no error is outstanding. A later failed attempt replaces the
//!   message; a successful load clears it. It never returns NULL. Runtimes
//!   that do not export it are unaffected.
//! * `oreo_ext_initialize`, `dispatch`, `save_state`, `load_state` and
//!   `shutdown` return the existing non-zero failure status `2` when no bridge
//!   is loaded; `oreo_ext_accepts_subject` keeps returning `1` (accept all)
//!   so the engine falls back to its per-component filter. No export panics
//!   or dereferences a NULL managed function pointer.
//! * `oreo_ext_on_scenario_epoch(epoch: u64) -> i32` is an additive optional
//!   v1 export (Round 62): the engine's scenario-epoch notification is
//!   forwarded to every managed pack that exports `OreoExtOnScenarioEpoch`.
//!   Packs that predate the export are skipped (old heuristic fallback), a
//!   bridge that is not loaded or has no exporting pack returns `0` (nothing
//!   to reset), and the first non-zero managed status is returned. No
//!   descriptor, Host API or Hook Call layout changes.

#![allow(clippy::missing_safety_doc)]
#![allow(unsafe_op_in_unsafe_fn)]

use std::ffi::{c_char, c_void, CString};
use std::path::{Path, PathBuf};
use std::cell::Cell;
use std::sync::{Mutex, OnceLock};









type DescribeFn = unsafe extern "C" fn() -> *const OreoRuntimeDescriptor;
type InitializeFn = unsafe extern "C" fn(*mut OreoHostApi, *const u8, usize) -> i32;
type ShutdownFn = unsafe extern "C" fn() -> i32;
type DispatchFn = unsafe extern "C" fn(*mut OreoHookCall) -> i32;
type SaveStateFn = unsafe extern "C" fn(*mut OreoStateWriter) -> i32;
type LoadStateFn = unsafe extern "C" fn(*const u8, usize) -> i32;
type AcceptsSubjectFn = unsafe extern "C" fn(u32, u64) -> i32;
/// Optional additive managed export (Round 62): `OreoExtOnScenarioEpoch(ulong)`.
type ScenarioEpochFn = unsafe extern "C" fn(u64) -> i32;

struct ManagedPack {
    describe: DescribeFn,
    initialize: InitializeFn,
    shutdown: ShutdownFn,
    dispatch: DispatchFn,
    save_state: SaveStateFn,
    load_state: LoadStateFn,
    /// Optional runtime-level subject filter (newer packs); `None` keeps the
    /// old per-component filtering behavior.
    accepts_subject: Option<AcceptsSubjectFn>,
    /// Optional scenario-epoch reset (Round 62); `None` for older managed
    /// packs, which keep their generated observed-heuristic fallback.
    scenario_epoch: Option<ScenarioEpochFn>,
    /// Optional D21 Gate 2 managed bind entry point
    /// (`OreoExtBindUiCommands(OreoUiCommandApi*)`). `None` for older managed
    /// packs and for non-UI packs generated before Round 83.
    bind_ui_commands: Option<BindUiCommandsFn>,
}

/// Wrapper that lets the immutable raw-pointer sentinel descriptor live in a
/// `static`. The descriptor is never mutated and only contains pointers to
/// static NUL-terminated byte strings (or NULL for the empty component table).
pub(crate) struct StaticDescriptor(pub(crate) OreoRuntimeDescriptor);
unsafe impl Sync for StaticDescriptor {}

static EMPTY_RUNTIME_ID: &[u8] = b"oreo.coreclr.bridge\0";
static EMPTY_RUNTIME_VERSION: &[u8] = b"failed\0";
static EMPTY_DESCRIPTOR: StaticDescriptor = StaticDescriptor(OreoRuntimeDescriptor {
    // Deliberately incompatible with every engine ABI so both old and new
    // loaders reject it cleanly instead of reading a NULL describe result.
    abi_major: 0,
    abi_minor: 0,
    backend_kind: 0,
    component_count: 0,
    runtime_id: EMPTY_RUNTIME_ID.as_ptr() as *const c_char,
    runtime_version: EMPTY_RUNTIME_VERSION.as_ptr() as *const c_char,
    components: std::ptr::null(),
    capabilities: 0,
});

/// Stable, non-null "bridge failed" descriptor returned by `oreo_ext_describe`.
fn empty_descriptor() -> *const OreoRuntimeDescriptor {
    &EMPTY_DESCRIPTOR.0 as *const OreoRuntimeDescriptor
}

/// Largest component table accepted from one managed pack descriptor. Real
/// packs declare a handful of components; this only bounds a corrupt counter.
const MAX_PACK_COMPONENTS: u32 = 65_536;

struct Bridge {
    _hostfxr: *mut c_void,
    _runtime: *mut c_void,
    close: unsafe extern "C" fn(*mut c_void) -> i32,
    packs: Vec<ManagedPack>,
    /// Aggregate descriptor for a multi-pack bridge; `None` for one pack.
    aggregate: Option<Box<OreoRuntimeDescriptor>>,
    components: Vec<OreoComponentInfo>,
    _runtime_id: CString,
    _runtime_version: CString,
}

// The bridge handle is only reached through the process-wide Mutex below; all
// CoreCLR calls are made under that lock.
unsafe impl Send for Bridge {}

impl Bridge {
    fn describe(&self) -> *const OreoRuntimeDescriptor {
        if let Some(aggregate) = &self.aggregate {
            return aggregate.as_ref() as *const OreoRuntimeDescriptor;
        }
        if let Some(pack) = self.packs.first() {
            let raw = unsafe { (pack.describe)() };
            if !raw.is_null() {
                return raw;
            }
        }
        // Never hand a NULL descriptor to a caller: a managed pack that
        // returned NULL is treated exactly like a failed bridge load.
        empty_descriptor()
    }

    fn initialize(&self, host: *mut OreoHostApi, config: *const u8, config_len: usize) -> i32 {
        let mut status = 0;
        for pack in &self.packs {
            let current = unsafe { (pack.initialize)(host, config, config_len) };
            if current != 0 && status == 0 {
                status = current;
            }
        }
        status
    }

    fn shutdown(&self) -> i32 {
        let mut status = 0;
        for pack in &self.packs {
            let current = unsafe { (pack.shutdown)() };
            if current != 0 && status == 0 {
                status = current;
            }
        }
        status
    }

    fn dispatch(&self, call: *mut OreoHookCall) -> i32 {
        let mut status = 0;
        for pack in &self.packs {
            let current = unsafe { (pack.dispatch)(call) };
            if current != 0 && status == 0 {
                status = current;
            }
        }
        status
    }

    fn save_state(&self, writer: *mut OreoStateWriter) -> i32 {
        if self.packs.len() == 1 {
            return unsafe { (self.packs[0].save_state)(writer) };
        }
        for pack in &self.packs {
            let mut buffer = Vec::new();
            let mut inner = OreoStateWriter {
                ctx: (&mut buffer as *mut Vec<u8>).cast::<c_void>(),
                write: Some(collect_state),
                max_size: usize::MAX,
            };
            let status = unsafe { (pack.save_state)(&mut inner) };
            if status != 0 {
                return status;
            }
            let len_bytes = (buffer.len() as u64).to_le_bytes();
            let status = unsafe { write_outer(writer, &len_bytes) };
            if status != 0 {
                return status;
            }
            let status = unsafe { write_outer(writer, &buffer) };
            if status != 0 {
                return status;
            }
        }
        0
    }

    fn load_state(&self, data: *const u8, len: usize) -> i32 {
        if self.packs.len() == 1 {
            return unsafe { (self.packs[0].load_state)(data, len) };
        }
        if len > 0 && data.is_null() {
            return 1;
        }
        let bytes = if len == 0 {
            &[][..]
        } else {
            unsafe { std::slice::from_raw_parts(data, len) }
        };
        let mut offset = 0usize;
        for pack in &self.packs {
            if offset + 8 > bytes.len() {
                return 1;
            }
            let length = u64::from_le_bytes(bytes[offset..offset + 8].try_into().unwrap()) as usize;
            offset += 8;
            if length == usize::MAX || offset + length > bytes.len() {
                return 1;
            }
            let status = unsafe { (pack.load_state)(bytes[offset..offset + length].as_ptr(), length) };
            if status != 0 {
                return status;
            }
            offset += length;
        }
        if offset != bytes.len() { 1 } else { 0 }
    }

    fn accepts_subject(&self, hook_id: u32, type_name_hash: u64) -> i32 {
        for pack in &self.packs {
            match pack.accepts_subject {
                Some(accepts) => {
                    if unsafe { accepts(hook_id, type_name_hash) } != 0 {
                        return 1;
                    }
                }
                None => return 1,
            }
        }
        0
    }

    /// Round 62: forward one scenario epoch to every managed pack that exports
    /// `OreoExtOnScenarioEpoch`. Older packs are skipped (heuristic fallback),
    /// never rejected. Returns the first non-zero managed status, or 0 when
    /// every exporting pack accepted the notification / none exported it.
    fn scenario_epoch(&self, epoch: u64) -> i32 {
        let mut status = 0;
        for pack in &self.packs {
            if let Some(notify) = pack.scenario_epoch {
                let current = unsafe { notify(epoch) };
                if current != 0 && status == 0 {
                    status = current;
                }
            }
        }
        status
    }

    /// D21 Gate 2 (experimental): forward the engine-owned optional UI command
    /// table to the single managed pack hosted by this bridge.
    ///
    /// Only the single-pack bridge is supported. With one pack its descriptor
    /// (including the generator runtime id used by the engine's namespace
    /// allowlist) is returned unchanged, and the engine's `ctx` is the HostApi
    /// pointer that the same pack already receives in `OreoExtInitialize`.
    /// Multi-pack bridges present the aggregate `oreo.coreclr.bridge` runtime
    /// id, whose namespace is intentionally not allowlisted, and share one
    /// table across several packs; fail closed with `Unsupported` rather than
    /// partially forwarding authority. A single old pack without the managed
    /// export is skipped with `Unsupported` too, so the engine stays fail-open.
    fn bind_ui_commands(&self, api: *const OreoUiCommandApi) -> i32 {
        if self.packs.len() != 1 {
            return 5;
        }
        let Some(bind) = self.packs[0].bind_ui_commands else {
            return 5;
        };
        unsafe { bind(api) }
    }
}

unsafe extern "C" fn collect_state(ctx: *mut c_void, data: *const u8, len: usize) -> i32 {
    if ctx.is_null() || (data.is_null() && len != 0) {
        return 1;
    }
    let out = unsafe { &mut *(ctx as *mut Vec<u8>) };
    if len > 0 {
        out.extend_from_slice(unsafe { std::slice::from_raw_parts(data, len) });
    }
    0
}

unsafe fn write_outer(writer: *mut OreoStateWriter, data: &[u8]) -> i32 {
    if writer.is_null() {
        return 1;
    }
    let writer = unsafe { &*writer };
    let Some(write) = writer.write else {
        return 1;
    };
    unsafe { write(writer.ctx, data.as_ptr(), data.len()) }
}

static BRIDGE: OnceLock<Mutex<Option<Bridge>>> = OnceLock::new();

thread_local! {
    static BRIDGE_DEPTH: Cell<usize> = const { Cell::new(0) };
    static BRIDGE_PTR: Cell<*const Bridge> = const { Cell::new(std::ptr::null()) };
}

#[cfg(target_os = "windows")]
mod platform {
    use super::*;
    use std::ffi::OsStr;
    use std::os::windows::ffi::OsStrExt;

    type Hmodule = *mut c_void;

    #[link(name = "kernel32")]
    unsafe extern "system" {
        fn LoadLibraryW(name: *const u16) -> Hmodule;
        fn GetProcAddress(module: Hmodule, name: *const c_char) -> *mut c_void;
    }

    pub fn wide(value: &OsStr) -> Vec<u16> {
        value.encode_wide().chain(std::iter::once(0)).collect()
    }

    pub unsafe fn load_library(path: &Path) -> Option<Hmodule> {
        let wide = wide(path.as_os_str());
        let module = LoadLibraryW(wide.as_ptr());
        (!module.is_null()).then_some(module)
    }

    pub unsafe fn symbol(module: Hmodule, name: &str) -> Option<*mut c_void> {
        let name = CString::new(name).ok()?;
        let symbol = GetProcAddress(module, name.as_ptr());
        (!symbol.is_null()).then_some(symbol)
    }

    pub fn find_hostfxr() -> Option<PathBuf> {
        if let Ok(path) = std::env::var("OREO_HOSTFXR") {
            let path = PathBuf::from(path);
            if path.is_file() {
                return Some(path);
            }
        }
        let root = std::env::var("DOTNET_ROOT")
            .map(PathBuf::from)
            .unwrap_or_else(|_| PathBuf::from(r"C:\Program Files\dotnet"));
        let fxr = root.join("host").join("fxr");
        let mut versions: Vec<(Vec<u32>, PathBuf)> = std::fs::read_dir(&fxr)
            .ok()?
            .flatten()
            .filter_map(|entry| {
                let path = entry.path();
                let candidate = path.join("hostfxr.dll");
                if !candidate.is_file() {
                    return None;
                }
                let version: Vec<u32> = entry
                    .file_name()
                    .to_string_lossy()
                    .split('.')
                    .map(|part| part.parse::<u32>().unwrap_or(0))
                    .collect();
                Some((version, candidate))
            })
            .collect();
        versions.sort_by(|a, b| a.0.cmp(&b.0));
        versions.pop().map(|(_, path)| path)
    }
}

fn load_bridge() -> Result<Bridge, String> {
    #[cfg(not(target_os = "windows"))]
    {
        return Err("CoreCLR bridge prototype currently supports Windows only".to_string());
    }
    #[cfg(target_os = "windows")]
    {
        use crate::platform::*;
        type HostfxrInitFn =
            unsafe extern "C" fn(*const u16, *const c_void, *mut *mut c_void) -> i32;
        type HostfxrGetDelegateFn = unsafe extern "C" fn(*mut c_void, i32, *mut *mut c_void) -> i32;
        type HostfxrCloseFn = unsafe extern "C" fn(*mut c_void) -> i32;
        type LoadAssemblyAndGetFn = unsafe extern "C" fn(
            *const u16,
            *const u16,
            *const u16,
            *const u16,
            *mut c_void,
            *mut *mut c_void,
        ) -> i32;

        let pack_spec = std::env::var("OREO_CORECLR_PACK")
            .map_err(|_| "OREO_CORECLR_PACK is not set".to_string())?;
        let packs: Vec<PathBuf> = pack_spec
            .split(';')
            .map(str::trim)
            .filter(|part| !part.is_empty())
            .map(PathBuf::from)
            .collect();
        if packs.is_empty() {
            return Err("OREO_CORECLR_PACK has no pack paths".to_string());
        }
        for pack in &packs {
            if !pack.is_file() {
                return Err(format!("managed pack not found: {}", pack.display()));
            }
        }
        // The prototype hosts all packs in one CoreCLR runtime context, so
        // they must share a compatible runtimeconfig (the first pack's, or
        // the explicit OREO_CORECLR_RUNTIMECONFIG).
        let runtimeconfig = std::env::var("OREO_CORECLR_RUNTIMECONFIG")
            .map(PathBuf::from)
            .unwrap_or_else(|_| packs[0].with_extension("runtimeconfig.json"));
        if !runtimeconfig.is_file() {
            return Err(format!("runtimeconfig not found: {}", runtimeconfig.display()));
        }
        let hostfxr_path = find_hostfxr().ok_or_else(|| "hostfxr.dll not found".to_string())?;
        let hostfxr = unsafe { load_library(&hostfxr_path) }
            .ok_or_else(|| format!("load {}", hostfxr_path.display()))?;

        let init: HostfxrInitFn = unsafe {
            std::mem::transmute(
                symbol(hostfxr, "hostfxr_initialize_for_runtime_config")
                    .ok_or_else(|| "hostfxr_initialize_for_runtime_config missing".to_string())?,
            )
        };
        let get_delegate: HostfxrGetDelegateFn = unsafe {
            std::mem::transmute(
                symbol(hostfxr, "hostfxr_get_runtime_delegate")
                    .ok_or_else(|| "hostfxr_get_runtime_delegate missing".to_string())?,
            )
        };
        let close: HostfxrCloseFn = unsafe {
            std::mem::transmute(
                symbol(hostfxr, "hostfxr_close")
                    .ok_or_else(|| "hostfxr_close missing".to_string())?,
            )
        };

        let runtimeconfig_wide = wide(runtimeconfig.as_os_str());
        let mut runtime: *mut c_void = std::ptr::null_mut();
        let status = unsafe { init(runtimeconfig_wide.as_ptr(), std::ptr::null(), &mut runtime) };
        if status != 0 || runtime.is_null() {
            return Err(format!("hostfxr_initialize_for_runtime_config failed: {status:#x}"));
        }
        let mut load_assembly_ptr: *mut c_void = std::ptr::null_mut();
        // hostfxr_delegate_type::hdt_load_assembly_and_get_function_pointer == 5
        let status = unsafe { get_delegate(runtime, 5, &mut load_assembly_ptr) };
        if status != 0 || load_assembly_ptr.is_null() {
            unsafe { close(runtime) };
            return Err(format!("hostfxr_get_runtime_delegate failed: {status:#x}"));
        }
        let load_assembly: LoadAssemblyAndGetFn = unsafe { std::mem::transmute(load_assembly_ptr) };

        let mut managed_packs = Vec::new();
        let mut components: Vec<OreoComponentInfo> = Vec::new();
        for pack in &packs {
            let pack_wide = wide(pack.as_os_str());
            let assembly_name = pack
                .file_stem()
                .map(|stem| stem.to_string_lossy().into_owned())
                .unwrap_or_default();
            let type_name = format!(
                "Oreo.Extensions.Generated.OreoRuntimeExports, {assembly_name}"
            );
            let type_wide = wide(std::ffi::OsStr::new(&type_name));
            let unmanaged_marker = usize::MAX as *const u16;
            let mut pointers: Vec<*mut c_void> = Vec::new();
            for method in [
                "OreoExtDescribe",
                "OreoExtInitialize",
                "OreoExtShutdown",
                "OreoExtDispatch",
                "OreoExtSaveState",
                "OreoExtLoadState",
            ] {
                let method_wide = wide(std::ffi::OsStr::new(method));
                let mut function: *mut c_void = std::ptr::null_mut();
                let status = unsafe {
                    load_assembly(
                        pack_wide.as_ptr(),
                        type_wide.as_ptr(),
                        method_wide.as_ptr(),
                        unmanaged_marker,
                        std::ptr::null_mut(),
                        &mut function,
                    )
                };
                if status != 0 || function.is_null() {
                    unsafe { close(runtime) };
                    return Err(format!(
                        "load_assembly_and_get_function_pointer {method} for {} failed: {status:#x}",
                        pack.display()
                    ));
                }
                pointers.push(function);
            }
            let optional_accepts_wide = wide(std::ffi::OsStr::new("OreoExtAcceptsSubject"));
            let mut optional_accepts_ptr: *mut c_void = std::ptr::null_mut();
            let optional_accepts_status = unsafe {
                load_assembly(
                    pack_wide.as_ptr(),
                    type_wide.as_ptr(),
                    optional_accepts_wide.as_ptr(),
                    unmanaged_marker,
                    std::ptr::null_mut(),
                    &mut optional_accepts_ptr,
                )
            };
            let accepts_subject = if optional_accepts_status == 0 && !optional_accepts_ptr.is_null() {
                Some(unsafe {
                    std::mem::transmute::<*mut c_void, AcceptsSubjectFn>(optional_accepts_ptr)
                })
            } else {
                None
            };
            // Round 62: optional additive epoch-reset export. Older managed
            // packs do not export it; the bridge still loads and the engine
            // keeps the historical heuristic behavior for them.
            let optional_epoch_wide = wide(std::ffi::OsStr::new("OreoExtOnScenarioEpoch"));
            let mut optional_epoch_ptr: *mut c_void = std::ptr::null_mut();
            let optional_epoch_status = unsafe {
                load_assembly(
                    pack_wide.as_ptr(),
                    type_wide.as_ptr(),
                    optional_epoch_wide.as_ptr(),
                    unmanaged_marker,
                    std::ptr::null_mut(),
                    &mut optional_epoch_ptr,
                )
            };
            let scenario_epoch = if optional_epoch_status == 0 && !optional_epoch_ptr.is_null() {
                Some(unsafe {
                    std::mem::transmute::<*mut c_void, ScenarioEpochFn>(optional_epoch_ptr)
                })
            } else {
                None
            };
            // D21 Gate 2: optional managed UI-command bind export. Packs
            // generated before Round 83 simply lack it and keep loading. The
            // generated method is `OreoExtBindUiCommands`; it is resolved by
            // the same unmanaged-marker hostfxr path as the epoch export.
            let optional_bind_wide = wide(std::ffi::OsStr::new("OreoExtBindUiCommands"));
            let mut optional_bind_ptr: *mut c_void = std::ptr::null_mut();
            let optional_bind_status = unsafe {
                load_assembly(
                    pack_wide.as_ptr(),
                    type_wide.as_ptr(),
                    optional_bind_wide.as_ptr(),
                    unmanaged_marker,
                    std::ptr::null_mut(),
                    &mut optional_bind_ptr,
                )
            };
            let bind_ui_commands =
                if optional_bind_status == 0 && !optional_bind_ptr.is_null() {
                    Some(unsafe {
                        std::mem::transmute::<*mut c_void, BindUiCommandsFn>(optional_bind_ptr)
                    })
                } else {
                    None
                };
            let managed = ManagedPack {
                describe: unsafe { std::mem::transmute(pointers[0]) },
                initialize: unsafe { std::mem::transmute(pointers[1]) },
                shutdown: unsafe { std::mem::transmute(pointers[2]) },
                dispatch: unsafe { std::mem::transmute(pointers[3]) },
                save_state: unsafe { std::mem::transmute(pointers[4]) },
                load_state: unsafe { std::mem::transmute(pointers[5]) },
                accepts_subject,
                scenario_epoch,
                bind_ui_commands,
            };
            let descriptor = unsafe { (managed.describe)() };
            if descriptor.is_null() {
                unsafe { close(runtime) };
                return Err(format!("describe for {} returned null", pack.display()));
            }
            let descriptor = unsafe { &*descriptor };
            if descriptor.abi_major != 1 || descriptor.abi_minor > 0 {
                unsafe { close(runtime) };
                return Err(format!(
                    "managed pack {} reported unsupported ABI {}.{} (bridge supports 1.0)",
                    pack.display(),
                    descriptor.abi_major,
                    descriptor.abi_minor
                ));
            }
            if descriptor.backend_kind > 2 {
                unsafe { close(runtime) };
                return Err(format!(
                    "managed pack {} reported unknown backend kind {}",
                    pack.display(),
                    descriptor.backend_kind
                ));
            }
            if descriptor.runtime_id.is_null() || descriptor.runtime_version.is_null() {
                unsafe { close(runtime) };
                return Err(format!(
                    "managed pack {} descriptor has a null runtime id/version pointer",
                    pack.display()
                ));
            }
            if descriptor.component_count > MAX_PACK_COMPONENTS {
                unsafe { close(runtime) };
                return Err(format!(
                    "managed pack {} declares too many components ({})",
                    pack.display(),
                    descriptor.component_count
                ));
            }
            if descriptor.component_count > 0 {
                if descriptor.components.is_null() {
                    unsafe { close(runtime) };
                    return Err(format!("components for {} are null", pack.display()));
                }
                let slice = unsafe {
                    std::slice::from_raw_parts(
                        descriptor.components,
                        descriptor.component_count as usize,
                    )
                };
                for (index, component) in slice.iter().enumerate() {
                    if component.id.is_null() || component.version.is_null() {
                        unsafe { close(runtime) };
                        return Err(format!(
                            "component {index} for {} has a null id/version pointer",
                            pack.display()
                        ));
                    }
                }
                let total = components.len().checked_add(slice.len());
                if total.is_none_or(|total| total > MAX_PACK_COMPONENTS as usize) {
                    unsafe { close(runtime) };
                    return Err(format!(
                        "total component count across packs exceeds {MAX_PACK_COMPONENTS}"
                    ));
                }
                components.extend_from_slice(slice);
            }
            managed_packs.push(managed);
        }
        let mut bridge = Bridge {
            _hostfxr: hostfxr,
            _runtime: runtime,
            close,
            packs: managed_packs,
            aggregate: None,
            components,
            _runtime_id: CString::new("oreo.coreclr.bridge").unwrap(),
            _runtime_version: CString::new("multi-pack").unwrap(),
        };
        if bridge.packs.len() > 1 {
            let first = unsafe { (bridge.packs[0].describe)() };
            if first.is_null() {
                unsafe { close(runtime) };
                return Err("first pack describe returned null".to_string());
            }
            let mut descriptor = unsafe { *first };
            // Hook capability bits: bit `hook_id` (1..=23); a legacy pack
            // reporting 0 binds every hook, so the aggregate must do the same.
            const ALL_HOOKS: u64 = 0x00FF_FFFE;
            let mut capabilities = 0u64;
            let mut legacy_all = false;
            for pack in &bridge.packs {
                let current = unsafe { (pack.describe)() };
                if current.is_null() {
                    unsafe { close(runtime) };
                    return Err(
                        "a managed pack describe returned null while aggregating capabilities"
                            .to_string(),
                    );
                }
                let caps = unsafe { (*current).capabilities };
                if caps == 0 {
                    legacy_all = true;
                } else {
                    capabilities |= caps;
                }
            }
            if legacy_all {
                capabilities = ALL_HOOKS;
            }
            descriptor.capabilities = capabilities;
            descriptor.component_count = bridge.components.len() as u32;
            descriptor.components = if bridge.components.is_empty() {
                std::ptr::null()
            } else {
                bridge.components.as_ptr()
            };
            descriptor.runtime_id = bridge._runtime_id.as_ptr();
            descriptor.runtime_version = bridge._runtime_version.as_ptr();
            bridge.aggregate = Some(Box::new(descriptor));
        }
        Ok(bridge)
    }
}

/// Root cause of the most recent failed bridge load attempt. Unlike the
/// previous write-once `OnceLock`, a later attempt replaces the message and a
/// successful load clears it, so a recovered bridge is not rejected by stale
/// state and diagnostics always describe the latest failure.
///
/// `oreo_ext_last_error()` hands out a raw pointer. To keep every pointer it
/// ever returned valid for the process lifetime, replaced/cleared messages are
/// moved to `retired` instead of being dropped. The history is bounded by the
/// number of *distinct* messages ever observed: repeated failures with the
/// same message reuse the existing `CString` without allocating or growing
/// `retired`, and revisiting a retired message swaps its existing allocation
/// back into `current` (preserving every pointer already handed out).
struct LastErrorState {
    current: Option<CString>,
    retired: Vec<CString>,
}

static LAST_ERROR: Mutex<LastErrorState> = Mutex::new(LastErrorState {
    current: None,
    retired: Vec::new(),
});
static LAST_ERROR_POISONED: &[u8] = b"oreo coreclr bridge last_error state is poisoned\0";

/// The exported message is a C string; replace any embedded NUL instead of
/// panicking or truncating unexpectedly. Borrows unchanged messages so a
/// repeated failure performs no allocation before the equality checks.
fn sanitize_error(error: &str) -> std::borrow::Cow<'_, str> {
    if error.contains('\0') {
        std::borrow::Cow::Owned(error.replace('\0', " "))
    } else {
        std::borrow::Cow::Borrowed(error)
    }
}

fn normalize_error(error: &str) -> CString {
    CString::new(sanitize_error(error).as_ref())
        .unwrap_or_else(|_| CString::new("oreo coreclr bridge failed to load").unwrap())
}

fn record_last_error(error: &str) {
    let sanitized = sanitize_error(error);
    let bytes = sanitized.as_bytes();
    // Recover the data from a poisoned lock: reporting the newest load error
    // must keep working even after an unrelated panic poisoned the mutex.
    let mut state = match LAST_ERROR.lock() {
        Ok(state) => state,
        Err(poisoned) => poisoned.into_inner(),
    };
    // Same as the current message: reuse it. Repeated retries of one failure
    // (the common case) allocate nothing and never touch `retired`.
    if state
        .current
        .as_ref()
        .is_some_and(|current| current.as_bytes() == bytes)
    {
        return;
    }
    // A message that was current before (or was replaced/cleared) already has
    // a stable allocation: move it back instead of creating a duplicate. Any
    // pointer returned for it keeps pointing at the same live buffer.
    if let Some(index) = state
        .retired
        .iter()
        .position(|retired| retired.as_bytes() == bytes)
    {
        let reused = state.retired.swap_remove(index);
        if let Some(previous) = state.current.replace(reused) {
            state.retired.push(previous);
        }
        return;
    }
    // A genuinely new message: allocate once and retire the previous one.
    let message = normalize_error(error);
    if let Some(previous) = state.current.replace(message) {
        state.retired.push(previous);
    }
}

/// A successful load (or a successful retry) leaves no outstanding error.
fn clear_last_error() {
    let mut state = match LAST_ERROR.lock() {
        Ok(state) => state,
        Err(poisoned) => poisoned.into_inner(),
    };
    if let Some(previous) = state.current.take() {
        state.retired.push(previous);
    }
}

/// NUL-terminated UTF-8 error message, or an empty string when no error is
/// outstanding. Never NULL. If the error state mutex is poisoned, returns a
/// safe static diagnostic instead of panicking across the FFI boundary.
fn last_error_pointer() -> *const c_char {
    match LAST_ERROR.lock() {
        Ok(state) => match state.current.as_ref() {
            Some(message) => message.as_ptr(),
            None => c"".as_ptr(),
        },
        Err(_) => LAST_ERROR_POISONED.as_ptr().cast::<c_char>(),
    }
}

/// Publish one bridge load attempt into the observable last-error state.
/// Success clears any previous error; failure replaces it with this attempt's
/// message. Kept separate from `ensure_bridge` so the lifecycle is testable
/// without depending on hostfxr or process-global environment variables.
fn settle_bridge_load(result: Result<Bridge, String>) -> Result<Bridge, String> {
    match result {
        Ok(bridge) => {
            clear_last_error();
            Ok(bridge)
        }
        Err(error) => {
            record_last_error(&error);
            Err(error)
        }
    }
}

fn ensure_bridge() -> &'static Mutex<Option<Bridge>> {
    let cell = BRIDGE.get_or_init(|| Mutex::new(None));
    match cell.lock() {
        Ok(mut guard) => {
            if guard.is_none() {
                match settle_bridge_load(load_bridge()) {
                    Ok(bridge) => *guard = Some(bridge),
                    Err(error) => {
                        eprintln!("oreo coreclr bridge: {error}");
                    }
                }
            }
        }
        Err(_) => {
            // A previous panic while the state lock was held must not turn
            // every later call into a silent crash: report it and let callers
            // use the fail-open fallbacks.
            record_last_error("bridge state mutex is poisoned");
        }
    }
    cell
}

/// Run `f` against the loaded bridge. A Hook dispatch can call a Host API
/// action that re-enters the engine and dispatches a nested Hook on the same
/// thread; the outer call already holds the bridge Mutex, so nested calls
/// reuse its stable pointer instead of locking again.
fn with_bridge<R>(f: impl FnOnce(&Bridge) -> R, fallback: R) -> R {
    let depth = BRIDGE_DEPTH.with(Cell::get);
    if depth > 0 {
        let pointer = BRIDGE_PTR.with(Cell::get);
        if pointer.is_null() {
            return fallback;
        }
        BRIDGE_DEPTH.with(|cell| cell.set(depth + 1));
        // SAFETY: the outer call holds the MutexGuard and the bridge is not
        // mutated after loading.
        let result = f(unsafe { &*pointer });
        BRIDGE_DEPTH.with(|cell| cell.set(depth));
        return result;
    }
    let cell = ensure_bridge();
    let Ok(guard) = cell.lock() else {
        return fallback;
    };
    let Some(bridge) = guard.as_ref() else {
        return fallback;
    };
    let pointer: *const Bridge = bridge as *const Bridge;
    BRIDGE_PTR.with(|cell| cell.set(pointer));
    BRIDGE_DEPTH.with(|cell| cell.set(1));
    // SAFETY: the guard stays held until f returns; nested calls reuse this
    // pointer while the bridge cannot move.
    let result = f(unsafe { &*pointer });
    BRIDGE_DEPTH.with(|cell| cell.set(0));
    BRIDGE_PTR.with(|cell| cell.set(std::ptr::null()));
    result
}

/// Describe the hosted runtime.
///
/// Never returns NULL. On any bridge load failure (missing/invalid managed
/// pack, runtimeconfig or hostfxr; missing pack export; failed or null pack
/// descriptor) this returns a stable static sentinel descriptor with
/// `abi_major == 0`, `component_count == 0`, static non-null runtime id/version
/// strings and `capabilities == 0`. Query [`oreo_ext_last_error`] for the
/// diagnostic. Older loaders that only check `abi_major != 1` reject the
/// sentinel as an ABI mismatch instead of dereferencing NULL.
#[unsafe(no_mangle)]
pub extern "C" fn oreo_ext_describe() -> *const OreoRuntimeDescriptor {
    with_bridge(|bridge| bridge.describe(), empty_descriptor())
}

/// Additive v1 export (D6): root cause of the most recent failed bridge load
/// attempt. A successful load clears it and a later failure replaces it.
///
/// Returns a NUL-terminated UTF-8 string valid for the process lifetime, or
/// an empty string when no error is outstanding. Never NULL.
#[unsafe(no_mangle)]
pub extern "C" fn oreo_ext_last_error() -> *const c_char {
    last_error_pointer()
}

#[unsafe(no_mangle)]
pub extern "C" fn oreo_ext_initialize(
    host: *mut OreoHostApi,
    config: *const u8,
    config_len: usize,
) -> i32 {
    with_bridge(|bridge| bridge.initialize(host, config, config_len), 2)
}

#[unsafe(no_mangle)]
pub extern "C" fn oreo_ext_shutdown() -> i32 {
    with_bridge(|bridge| bridge.shutdown(), 2)
}

#[unsafe(no_mangle)]
pub extern "C" fn oreo_ext_dispatch(call: *mut OreoHookCall) -> i32 {
    with_bridge(|bridge| bridge.dispatch(call), 2)
}

#[unsafe(no_mangle)]
pub extern "C" fn oreo_ext_save_state(writer: *mut OreoStateWriter) -> i32 {
    with_bridge(|bridge| bridge.save_state(writer), 2)
}

#[unsafe(no_mangle)]
pub extern "C" fn oreo_ext_load_state(data: *const u8, len: usize) -> i32 {
    with_bridge(|bridge| bridge.load_state(data, len), 2)
}

#[unsafe(no_mangle)]
pub extern "C" fn oreo_ext_accepts_subject(hook_id: u32, type_name_hash: u64) -> i32 {
    // No bridge or old packs accept everything so the engine's per-component
    // filter remains the fallback.
    with_bridge(|bridge| bridge.accepts_subject(hook_id, type_name_hash), 1)
}

/// Additive optional v1 export (Round 62, QA F6): forward the engine's
/// monotonic scenario epoch to the managed packs that export
/// `OreoExtOnScenarioEpoch`. Returns 0 when the bridge is not loaded, when no
/// managed pack exports the handler (older packs keep the observed-heuristic
/// fallback) or when every exporting pack accepted it; returns the first
/// non-zero managed status otherwise. Never panics or dereferences NULL.
#[unsafe(no_mangle)]
pub extern "C" fn oreo_ext_on_scenario_epoch(epoch: u64) -> i32 {
    with_bridge(|bridge| bridge.scenario_epoch(epoch), 0)
}

/// Experimental optional D21 Gate 2 export: `oreo_ext_bind_ui_commands(const
/// OreoUiCommandApi*) -> i32`.
///
/// For a single managed pack that exports `OreoExtBindUiCommands`, forwards
/// the engine-owned 32-byte table pointer unchanged and returns the managed
/// bind status (0 = attached). Returns `5` (`Unsupported`) when no bridge is
/// loaded, when the host is a multi-pack bridge, or when the single managed
/// pack predates the UI command export. It never panics, never dereferences
/// `api`, and never changes the frozen 144-byte HostApi layout.
#[unsafe(no_mangle)]
pub extern "C" fn oreo_ext_bind_ui_commands(api: *const OreoUiCommandApi) -> i32 {
    with_bridge(|bridge| bridge.bind_ui_commands(api), 2)
}

#[allow(dead_code)]
fn _keep_close_referenced(bridge: &Bridge) -> i32 {
    unsafe { (bridge.close)(std::ptr::null_mut()) }
}

#[cfg(test)]
mod tests {
    use super::*;
    use std::ffi::CStr;

    static TEST_RUNTIME_ID: &[u8] = b"test.pack\0";
    static TEST_RUNTIME_VERSION: &[u8] = b"1.0.0\0";
    static TEST_DESCRIPTOR: StaticDescriptor = StaticDescriptor(OreoRuntimeDescriptor {
        abi_major: 1,
        abi_minor: 0,
        backend_kind: 1,
        component_count: 0,
        runtime_id: TEST_RUNTIME_ID.as_ptr() as *const c_char,
        runtime_version: TEST_RUNTIME_VERSION.as_ptr() as *const c_char,
        components: std::ptr::null(),
        capabilities: 0x2,
    });

    unsafe extern "C" fn dummy_describe() -> *const OreoRuntimeDescriptor {
        &TEST_DESCRIPTOR.0 as *const OreoRuntimeDescriptor
    }
    unsafe extern "C" fn null_describe() -> *const OreoRuntimeDescriptor {
        std::ptr::null()
    }
    unsafe extern "C" fn dummy_initialize(
        _host: *mut OreoHostApi,
        _config: *const u8,
        _len: usize,
    ) -> i32 {
        0
    }
    unsafe extern "C" fn dummy_shutdown() -> i32 {
        0
    }
    unsafe extern "C" fn dummy_dispatch(_call: *mut OreoHookCall) -> i32 {
        0
    }
    unsafe extern "C" fn dummy_save_state(_writer: *mut OreoStateWriter) -> i32 {
        0
    }
    unsafe extern "C" fn dummy_load_state(_data: *const u8, _len: usize) -> i32 {
        0
    }
    unsafe extern "C" fn dummy_close(_runtime: *mut c_void) -> i32 {
        0
    }

    unsafe extern "C" fn accept_none(_hook: u32, _hash: u64) -> i32 {
        0
    }
    unsafe extern "C" fn accept_all(_hook: u32, _hash: u64) -> i32 {
        1
    }
    unsafe extern "C" fn accept_hook6_hash42(hook: u32, hash: u64) -> i32 {
        i32::from(hook == 6 && hash == 42)
    }

    fn pack(accepts: Option<AcceptsSubjectFn>) -> ManagedPack {
        ManagedPack {
            describe: dummy_describe,
            initialize: dummy_initialize,
            shutdown: dummy_shutdown,
            dispatch: dummy_dispatch,
            save_state: dummy_save_state,
            load_state: dummy_load_state,
            accepts_subject: accepts,
            scenario_epoch: None,
            bind_ui_commands: None,
        }
    }

    fn pack_with_epoch(epoch: Option<ScenarioEpochFn>) -> ManagedPack {
        ManagedPack {
            scenario_epoch: epoch,
            ..pack(None)
        }
    }

    unsafe extern "C" fn bind_accept(api: *const OreoUiCommandApi) -> i32 {
        if api.is_null() { 1 } else { 0 }
    }

    unsafe extern "C" fn bind_reject(_api: *const OreoUiCommandApi) -> i32 {
        7
    }

    fn pack_with_bind(bind: Option<BindUiCommandsFn>) -> ManagedPack {
        ManagedPack {
            bind_ui_commands: bind,
            ..pack(None)
        }
    }

    fn bridge(packs: Vec<ManagedPack>) -> Bridge {
        Bridge {
            _hostfxr: std::ptr::null_mut(),
            _runtime: std::ptr::null_mut(),
            close: dummy_close,
            packs,
            aggregate: None,
            components: Vec::new(),
            _runtime_id: CString::new("test").unwrap(),
            _runtime_version: CString::new("test").unwrap(),
        }
    }

    #[test]
    fn ui_command_bind_forwards_only_single_exporting_pack() {
        let api = 0x1234usize as *const OreoUiCommandApi;
        let accepting = bridge(vec![pack_with_bind(Some(bind_accept))]);
        assert_eq!(accepting.bind_ui_commands(api), 0);

        let rejecting = bridge(vec![pack_with_bind(Some(bind_reject))]);
        assert_eq!(rejecting.bind_ui_commands(api), 7);

        let legacy = bridge(vec![pack(None)]);
        assert_eq!(legacy.bind_ui_commands(api), 5);

        let multi = bridge(vec![pack_with_bind(Some(bind_accept)), pack(None)]);
        assert_eq!(
            multi.bind_ui_commands(api),
            5,
            "multi-pack aggregate identity/shared table is intentionally unsupported"
        );

        let empty = bridge(Vec::new());
        assert_eq!(empty.bind_ui_commands(api), 5);
    }

    #[test]
    fn old_pack_without_optional_accepts_all_as_fallback() {
        let b = bridge(vec![pack(None)]);
        assert_eq!(b.accepts_subject(6, 0), 1);
        assert_eq!(b.accepts_subject(10, 42), 1);
    }

    #[test]
    fn typed_pack_forwards_hook_and_type_hash() {
        let b = bridge(vec![pack(Some(accept_hook6_hash42))]);
        assert_eq!(b.accepts_subject(6, 42), 1);
        assert_eq!(b.accepts_subject(6, 7), 0);
        assert_eq!(b.accepts_subject(10, 42), 0);
        let rejecting = bridge(vec![pack(Some(accept_none))]);
        assert_eq!(rejecting.accepts_subject(6, 42), 0);
        let accepting = bridge(vec![pack(Some(accept_all))]);
        assert_eq!(accepting.accepts_subject(11, 0), 1);
    }

    #[test]
    fn multi_pack_acceptance_is_a_union_and_old_pack_accepts_all() {
        let union = bridge(vec![
            pack(Some(accept_hook6_hash42)),
            pack(Some(accept_all)),
        ]);
        assert_eq!(union.accepts_subject(6, 7), 1);
        let all_reject = bridge(vec![
            pack(Some(accept_none)),
            pack(Some(accept_hook6_hash42)),
        ]);
        assert_eq!(all_reject.accepts_subject(6, 42), 1);
        assert_eq!(all_reject.accepts_subject(6, 7), 0);
        let legacy = bridge(vec![
            pack(Some(accept_none)),
            pack(None),
        ]);
        assert_eq!(legacy.accepts_subject(6, 7), 1);
    }

    /// Round 62: `oreo_ext_on_scenario_epoch` forwards to every managed pack
    /// that exports the handler, skips legacy packs without it, and reports
    /// the first non-zero managed status without affecting the other packs.
    #[test]
    fn scenario_epoch_forwards_to_exporting_packs_and_skips_legacy_packs() {
        static SEEN: Mutex<Vec<u64>> = Mutex::new(Vec::new());
        unsafe extern "C" fn record_epoch(epoch: u64) -> i32 {
            SEEN.lock().unwrap().push(epoch);
            0
        }
        unsafe extern "C" fn reject_epoch(_epoch: u64) -> i32 {
            // Any non-zero managed status (8 = OreoStatus.Internal).
            8
        }
        // Older managed packs behind the new bridge: nothing exported, the
        // notification is a silent no-op (their heuristic remains).
        let legacy = bridge(vec![pack(None), pack(None)]);
        assert_eq!(legacy.scenario_epoch(41), 0);
        // Mixed packs: only the exporting pack is called; older packs skipped.
        SEEN.lock().unwrap().clear();
        let mixed = bridge(vec![pack(None), pack_with_epoch(Some(record_epoch))]);
        assert_eq!(mixed.scenario_epoch(42), 0);
        assert_eq!(*SEEN.lock().unwrap(), vec![42]);
        // Multi-pack: every exporting pack receives the same epoch in load
        // order; a failing handler is reported while later packs still run.
        SEEN.lock().unwrap().clear();
        let both = bridge(vec![
            pack_with_epoch(Some(record_epoch)),
            pack_with_epoch(Some(record_epoch)),
        ]);
        assert_eq!(both.scenario_epoch(43), 0);
        assert_eq!(*SEEN.lock().unwrap(), vec![43, 43]);
        SEEN.lock().unwrap().clear();
        let one_fails = bridge(vec![
            pack_with_epoch(Some(reject_epoch)),
            pack_with_epoch(Some(record_epoch)),
        ]);
        let status = one_fails.scenario_epoch(44);
        assert_ne!(status, 0, "managed handler failure is surfaced");
        assert_eq!(*SEEN.lock().unwrap(), vec![44], "later packs still notified");
    }

    #[test]
    fn describe_never_returns_null_for_missing_or_failing_pack() {
        let empty_bridge = bridge(Vec::new());
        let sentinel = empty_bridge.describe();
        assert!(!sentinel.is_null());
        assert_eq!(sentinel, empty_descriptor());
        let d = unsafe { &*sentinel };
        assert_eq!(
            (
                d.abi_major,
                d.abi_minor,
                d.backend_kind,
                d.component_count,
                d.capabilities
            ),
            (0, 0, 0, 0, 0)
        );
        assert_eq!(d.runtime_id, EMPTY_RUNTIME_ID.as_ptr() as *const c_char);
        assert_eq!(
            d.runtime_version,
            EMPTY_RUNTIME_VERSION.as_ptr() as *const c_char
        );
        assert_eq!(d.components, std::ptr::null());

        // A managed pack whose describe export returns NULL is treated like a
        // failed bridge load: the sentinel is returned, never NULL.
        let null_pack = Bridge {
            packs: vec![ManagedPack {
                describe: null_describe,
                ..pack(None)
            }],
            ..bridge(Vec::new())
        };
        let sentinel = null_pack.describe();
        assert!(!sentinel.is_null());
        assert_eq!(sentinel, empty_descriptor());
        assert_eq!(
            unsafe { CStr::from_ptr((*sentinel).runtime_id) }
                .to_str()
                .unwrap(),
            "oreo.coreclr.bridge"
        );

        // A healthy single pack keeps returning its own descriptor unchanged.
        let healthy = bridge(vec![pack(None)]);
        let healthy_descriptor = healthy.describe();
        assert!(!healthy_descriptor.is_null());
        assert_eq!(
            healthy_descriptor,
            &TEST_DESCRIPTOR.0 as *const OreoRuntimeDescriptor
        );
        assert_eq!(unsafe { (*healthy_descriptor).abi_major }, 1);
    }

    // Environment variables are process-global: every test that mutates them
    // takes this lock and restores the previous values with `EnvGuard`.
    static ENV_LOCK: Mutex<()> = Mutex::new(());
    const ENV_NAMES: &[&str] = &[
        "OREO_CORECLR_PACK",
        "OREO_CORECLR_RUNTIMECONFIG",
        "OREO_HOSTFXR",
        "DOTNET_ROOT",
    ];

    fn lock_env() -> std::sync::MutexGuard<'static, ()> {
        ENV_LOCK
            .lock()
            .unwrap_or_else(|poisoned| poisoned.into_inner())
    }

    struct EnvGuard {
        saved: Vec<(&'static str, Option<std::ffi::OsString>)>,
    }

    impl EnvGuard {
        fn new() -> Self {
            Self {
                saved: ENV_NAMES
                    .iter()
                    .map(|name| (*name, std::env::var_os(name)))
                    .collect(),
            }
        }

        fn set(&self, name: &str, value: impl AsRef<std::ffi::OsStr>) {
            unsafe { std::env::set_var(name, value) };
        }

        fn remove(&self, name: &str) {
            unsafe { std::env::remove_var(name) };
        }
    }

    impl Drop for EnvGuard {
        fn drop(&mut self) {
            for (name, value) in &self.saved {
                unsafe {
                    match value {
                        Some(value) => std::env::set_var(name, value),
                        None => std::env::remove_var(name),
                    }
                }
            }
        }
    }

    /// The exported ABI with a failing bridge: `oreo_ext_describe` must return
    /// a stable non-null sentinel, `oreo_ext_last_error` must expose the root
    /// cause, and no forwarding export may panic or dispatch.
    #[test]
    fn exported_describe_is_non_null_and_last_error_reports_failure() {
        let _lock = lock_env();
        let env = EnvGuard::new();
        env.set(
            "OREO_CORECLR_PACK",
            "C:\\oreo-d6-missing\\DefinitelyMissingPack.dll",
        );
        env.remove("OREO_CORECLR_RUNTIMECONFIG");
        env.remove("OREO_HOSTFXR");
        env.remove("DOTNET_ROOT");

        let first = oreo_ext_describe();
        let second = oreo_ext_describe();
        assert!(
            !first.is_null(),
            "failed bridge must return a non-null sentinel descriptor"
        );
        assert_eq!(first, second, "sentinel descriptor must be stable");
        let d = unsafe { &*first };
        assert_eq!(
            (
                d.abi_major,
                d.abi_minor,
                d.backend_kind,
                d.component_count,
                d.capabilities
            ),
            (0, 0, 0, 0, 0)
        );
        assert!(!d.runtime_id.is_null());
        assert!(!d.runtime_version.is_null());
        assert_eq!(
            unsafe { CStr::from_ptr(d.runtime_id) }.to_str().unwrap(),
            "oreo.coreclr.bridge"
        );
        assert_eq!(
            unsafe { CStr::from_ptr(d.runtime_version) }.to_str().unwrap(),
            "failed"
        );
        assert!(d.components.is_null());

        let error_pointer = oreo_ext_last_error();
        assert!(!error_pointer.is_null());
        let error = unsafe { CStr::from_ptr(error_pointer) }
            .to_str()
            .expect("bridge error message must be valid UTF-8");
        #[cfg(target_os = "windows")]
        assert!(error.contains("managed pack not found"), "{error}");
        #[cfg(not(target_os = "windows"))]
        assert!(!error.is_empty());

        // Failure statuses for every forwarding export: no panic, no dispatch.
        assert_eq!(
            oreo_ext_initialize(std::ptr::null_mut(), std::ptr::null(), 0),
            2
        );
        assert_eq!(oreo_ext_shutdown(), 2);
        assert_eq!(oreo_ext_dispatch(std::ptr::null_mut()), 2);
        assert_eq!(oreo_ext_save_state(std::ptr::null_mut()), 2);
        assert_eq!(oreo_ext_load_state(std::ptr::null(), 0), 2);
        assert_eq!(oreo_ext_accepts_subject(6, 42), 1);
    }

    /// Read the process-global error through the exported FFI function.
    fn exported_last_error_string() -> String {
        let pointer = oreo_ext_last_error();
        assert!(!pointer.is_null(), "oreo_ext_last_error must never return NULL");
        unsafe { CStr::from_ptr(pointer) }
            .to_str()
            .expect("bridge last_error must be valid UTF-8")
            .to_owned()
    }

    /// Reset the process-global error state between lifecycle tests (callers
    /// hold `ENV_LOCK`, which serializes every test that touches it).
    fn reset_last_error_state() {
        let mut state = LAST_ERROR
            .lock()
            .unwrap_or_else(|poisoned| poisoned.into_inner());
        state.current = None;
        state.retired.clear();
    }

    /// `(current message, retired messages)` used to assert storage bounds.
    fn last_error_state_snapshot() -> (Option<String>, Vec<String>) {
        let state = LAST_ERROR
            .lock()
            .unwrap_or_else(|poisoned| poisoned.into_inner());
        (
            state
                .current
                .as_ref()
                .map(|message| message.to_string_lossy().into_owned()),
            state
                .retired
                .iter()
                .map(|message| message.to_string_lossy().into_owned())
                .collect(),
        )
    }

    /// QA m2: retrying the same failing load 1000 times must reuse the existing
    /// message allocation and leave `retired` empty. Clearing and observing the
    /// same failure again reuses that stable allocation too, so every pointer
    /// previously returned through `oreo_ext_last_error()` remains valid.
    #[test]
    fn identical_repeated_failures_reuse_message_without_growing_history() {
        let _lock = lock_env();
        reset_last_error_state();
        let error = "repeated failure: managed pack is still missing";

        assert!(settle_bridge_load(Err(error.to_string())).is_err());
        let pointer = oreo_ext_last_error();
        assert_eq!(exported_last_error_string(), error);
        assert_eq!(
            last_error_state_snapshot(),
            (Some(error.to_string()), Vec::new())
        );

        for attempt in 0..1000 {
            assert!(
                settle_bridge_load(Err(error.to_string())).is_err(),
                "retry {attempt} reports failure"
            );
        }
        assert_eq!(
            oreo_ext_last_error(),
            pointer,
            "identical repeated failures must reuse the same CString allocation"
        );
        assert_eq!(exported_last_error_string(), error);
        assert_eq!(
            last_error_state_snapshot(),
            (Some(error.to_string()), Vec::new()),
            "repeated identical failures must not grow the retired history"
        );

        // clear -> same failure again moves the one existing allocation back
        // from retired into current instead of allocating a second copy.
        clear_last_error();
        assert_eq!(exported_last_error_string(), "");
        assert_eq!(
            last_error_state_snapshot(),
            (None, vec![error.to_string()])
        );
        record_last_error(error);
        assert_eq!(
            oreo_ext_last_error(),
            pointer,
            "the previously returned pointer is reused, hence still valid"
        );
        assert_eq!(exported_last_error_string(), error);
        assert_eq!(
            last_error_state_snapshot(),
            (Some(error.to_string()), Vec::new()),
            "a single distinct message needs no retired storage once current"
        );
    }

    /// QA m2: alternating between two distinct failures allocates each message
    /// once. Thousands of A/B retries keep `retired.len() == 1` and every
    /// pointer handed out for A or B stays valid and stable.
    #[test]
    fn alternating_failures_are_bounded_and_reuse_stable_pointers() {
        let _lock = lock_env();
        reset_last_error_state();
        let error_a = "failure A: bridge hostfxr missing";
        let error_b = "failure B: managed pack runtimeconfig missing";

        record_last_error(error_a);
        let pointer_a = oreo_ext_last_error();
        assert_eq!(exported_last_error_string(), error_a);
        record_last_error(error_b);
        let pointer_b = oreo_ext_last_error();
        assert_ne!(pointer_a, pointer_b);
        assert_eq!(exported_last_error_string(), error_b);
        assert_eq!(
            last_error_state_snapshot(),
            (Some(error_b.to_string()), vec![error_a.to_string()])
        );

        for _ in 0..500 {
            record_last_error(error_a);
            assert_eq!(
                oreo_ext_last_error(),
                pointer_a,
                "A reuses the allocation already handed out for A"
            );
            assert_eq!(
                last_error_state_snapshot(),
                (Some(error_a.to_string()), vec![error_b.to_string()]),
                "A/B cycling must not grow retired"
            );
            record_last_error(error_b);
            assert_eq!(
                oreo_ext_last_error(),
                pointer_b,
                "B reuses the allocation already handed out for B"
            );
            assert_eq!(
                last_error_state_snapshot(),
                (Some(error_b.to_string()), vec![error_a.to_string()]),
                "retired holds exactly the one other distinct message"
            );
        }
        // Both pointers returned before the 1000 alternating retries still
        // resolve to their original messages.
        assert_eq!(
            unsafe { CStr::from_ptr(pointer_a) }.to_str().unwrap(),
            error_a
        );
        assert_eq!(
            unsafe { CStr::from_ptr(pointer_b) }.to_str().unwrap(),
            error_b
        );

        // A successful load clears current while keeping the stable allocations
        // valid; a later failure still exposes the newest (B) message.
        clear_last_error();
        assert_eq!(exported_last_error_string(), "");
        assert_eq!(
            unsafe { CStr::from_ptr(pointer_a) }.to_str().unwrap(),
            error_a
        );
        assert_eq!(
            unsafe { CStr::from_ptr(pointer_b) }.to_str().unwrap(),
            error_b
        );
        record_last_error(error_b);
        assert_eq!(oreo_ext_last_error(), pointer_b);
    }

    /// D6/M2: a failed load followed by a different failure must expose the
    /// newest diagnostic, not the first one; pointers already handed out stay
    /// valid for the process lifetime.
    #[test]
    fn last_error_replaces_previous_failure_and_keeps_old_pointer_valid() {
        let _lock = lock_env();
        clear_last_error();
        assert_eq!(exported_last_error_string(), "");

        let first_error = "first failure: managed pack A missing";
        assert!(settle_bridge_load(Err(first_error.to_string())).is_err());
        let first_pointer = oreo_ext_last_error();
        assert!(!first_pointer.is_null());
        assert_eq!(
            unsafe { CStr::from_ptr(first_pointer) }.to_str().unwrap(),
            first_error
        );

        // A second, different failure replaces the visible message.
        let second_error = "second failure: runtimeconfig B missing";
        assert!(settle_bridge_load(Err(second_error.to_string())).is_err());
        let second_pointer = oreo_ext_last_error();
        assert!(!second_pointer.is_null());
        assert_eq!(exported_last_error_string(), second_error);
        // The earlier pointer was not freed/reused when the message changed.
        assert_eq!(
            unsafe { CStr::from_ptr(first_pointer) }.to_str().unwrap(),
            first_error,
            "a previously returned last_error pointer must stay valid"
        );
        clear_last_error();
        assert_eq!(exported_last_error_string(), "");
    }

    /// D6/M2 regression: after a failure, a successful retry in the same
    /// process clears the stale error and yields a healthy descriptor.
    #[test]
    fn successful_retry_clears_previous_last_error_and_returns_healthy_bridge() {
        let _lock = lock_env();
        clear_last_error();
        let transient = "transient failure: pack not found on first attempt";
        assert!(settle_bridge_load(Err(transient.to_string())).is_err());
        assert_eq!(exported_last_error_string(), transient);

        // Simulates ensure_bridge retrying load_bridge after the environment
        // or pack files were repaired: the retry succeeds.
        let recovered = match settle_bridge_load(Ok(bridge(vec![pack(None)]))) {
            Ok(bridge) => bridge,
            Err(error) => panic!("simulated repaired retry unexpectedly failed: {error}"),
        };
        assert_eq!(
            exported_last_error_string(),
            "",
            "a successful reload must clear the previous failure"
        );
        let descriptor = recovered.describe();
        assert!(!descriptor.is_null());
        assert_eq!(unsafe { (*descriptor).abi_major }, 1);
        assert_eq!(unsafe { (*descriptor).abi_minor }, 0);
        assert_eq!(unsafe { (*descriptor).backend_kind }, 1);
        assert_eq!(
            unsafe { CStr::from_ptr((*descriptor).runtime_id) }
                .to_str()
                .unwrap(),
            "test.pack"
        );
    }

    #[cfg(target_os = "windows")]
    struct TestDir(PathBuf);

    #[cfg(target_os = "windows")]
    impl TestDir {
        fn new(name: &str) -> Self {
            let path = std::env::temp_dir().join(format!(
                "oreo-coreclr-bridge-test-{}-{name}",
                std::process::id()
            ));
            let _ = std::fs::remove_dir_all(&path);
            std::fs::create_dir_all(&path).expect("create bridge test directory");
            Self(path)
        }
    }

    #[cfg(target_os = "windows")]
    impl Drop for TestDir {
        fn drop(&mut self) {
            let _ = std::fs::remove_dir_all(&self.0);
        }
    }

    #[cfg(target_os = "windows")]
    fn load_bridge_error() -> String {
        match load_bridge() {
            Ok(_) => panic!("load_bridge unexpectedly succeeded"),
            Err(error) => error,
        }
    }

    #[test]
    #[cfg(target_os = "windows")]
    fn unset_empty_or_missing_pack_is_reported() {
        let _lock = lock_env();
        let env = EnvGuard::new();
        env.remove("OREO_CORECLR_PACK");
        env.remove("OREO_CORECLR_RUNTIMECONFIG");
        let error = load_bridge_error();
        assert!(error.contains("OREO_CORECLR_PACK is not set"), "{error}");

        env.set("OREO_CORECLR_PACK", " ; ; ");
        let error = load_bridge_error();
        assert!(error.contains("has no pack paths"), "{error}");

        env.set(
            "OREO_CORECLR_PACK",
            "C:\\oreo-d6-missing\\DefinitelyMissingPack.dll",
        );
        let error = load_bridge_error();
        assert!(error.contains("managed pack not found"), "{error}");
        assert!(error.contains("DefinitelyMissingPack.dll"), "{error}");
    }

    #[test]
    #[cfg(target_os = "windows")]
    fn missing_runtimeconfig_is_reported() {
        let _lock = lock_env();
        let env = EnvGuard::new();
        let dir = TestDir::new("missing-runtimeconfig");
        let pack = dir.0.join("DummyPack.dll");
        std::fs::write(&pack, b"not a managed assembly").unwrap();
        env.set("OREO_CORECLR_PACK", &pack);
        env.remove("OREO_CORECLR_RUNTIMECONFIG");
        env.remove("OREO_HOSTFXR");
        let error = load_bridge_error();
        assert!(error.contains("runtimeconfig not found"), "{error}");
        assert!(error.contains("DummyPack.runtimeconfig.json"), "{error}");

        let explicit = dir.0.join("explicit-missing.runtimeconfig.json");
        env.set("OREO_CORECLR_RUNTIMECONFIG", &explicit);
        let error = load_bridge_error();
        assert!(error.contains("runtimeconfig not found"), "{error}");
        assert!(error.contains("explicit-missing.runtimeconfig.json"), "{error}");
    }

    #[test]
    #[cfg(target_os = "windows")]
    fn missing_or_invalid_hostfxr_is_reported() {
        let _lock = lock_env();
        let env = EnvGuard::new();
        let dir = TestDir::new("hostfxr");
        let pack = dir.0.join("DummyPack.dll");
        let runtimeconfig = dir.0.join("DummyPack.runtimeconfig.json");
        std::fs::write(&pack, b"not a managed assembly").unwrap();
        std::fs::write(&runtimeconfig, b"{}").unwrap();
        env.set("OREO_CORECLR_PACK", &pack);
        env.set("OREO_CORECLR_RUNTIMECONFIG", &runtimeconfig);
        let missing_hostfxr = dir.0.join("missing-hostfxr.dll");
        env.set("OREO_HOSTFXR", &missing_hostfxr);
        env.set("DOTNET_ROOT", &dir.0);
        let error = load_bridge_error();
        assert!(error.contains("hostfxr.dll not found"), "{error}");

        // A file that exists but is not a loadable DLL must also produce an
        // error instead of crashing inside the bridge.
        let bogus_hostfxr = dir.0.join("bogus-hostfxr.dll");
        std::fs::write(&bogus_hostfxr, b"this is not a portable executable").unwrap();
        env.set("OREO_HOSTFXR", &bogus_hostfxr);
        let error = load_bridge_error();
        assert!(error.contains("load "), "{error}");
        assert!(error.contains("bogus-hostfxr.dll"), "{error}");
    }

    #[test]
    #[cfg(target_os = "windows")]
    fn malformed_runtimeconfig_fails_without_crashing() {
        let _lock = lock_env();
        let env = EnvGuard::new();
        let dir = TestDir::new("bad-runtimeconfig");
        let pack = dir.0.join("DummyPack.dll");
        let runtimeconfig = dir.0.join("Bad.runtimeconfig.json");
        std::fs::write(&pack, b"not a managed assembly").unwrap();
        std::fs::write(&runtimeconfig, b"{ this is not valid runtimeconfig json").unwrap();
        env.set("OREO_CORECLR_PACK", &pack);
        env.set("OREO_CORECLR_RUNTIMECONFIG", &runtimeconfig);
        env.remove("OREO_HOSTFXR");
        env.remove("DOTNET_ROOT");
        let Some(hostfxr) = crate::platform::find_hostfxr() else {
            eprintln!("skipping malformed_runtimeconfig test: no installed hostfxr.dll found");
            return;
        };
        env.set("OREO_HOSTFXR", hostfxr);
        let error = load_bridge_error();
        assert!(
            error.contains("hostfxr_initialize_for_runtime_config failed"),
            "unexpected malformed-runtimeconfig error: {error}"
        );
        // The failed load must not leave a bridge behind.
        let cell = BRIDGE.get_or_init(|| Mutex::new(None));
        assert!(cell.lock().map(|guard| guard.is_none()).unwrap_or(false));
    }
}

// Round 52: generated ABI size/offset assertions (source specs/abi/native-abi.v1.json).
include!("abi_layout_generated.rs");
// D21 Gate 2 experimental optional table (not part of native-abi schema).
include!("ui_commands_abi.rs");

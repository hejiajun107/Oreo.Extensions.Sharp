//! M0 prototype of the Oreo C# native extension ABI and loader.
//!
//! This crate intentionally has no external dependencies: it is a small,
//! self-contained reference for the `oreo_ext_*` C ABI and for loading native
//! extension runtimes (NativeAOT packs or independent component DLLs).
//!
//! # Failure handling (D6 hardening)
//!
//! Environment variables (`OREO_NATIVE_EXTENSIONS*`) are interpreted by the
//! engine and by `ext_probe`, not by this library. [`LoadedRuntime::load`]
//! never panics or dereferences a null descriptor:
//!
//! * `oreo_ext_describe()` returning NULL is reported as an `Err` before any
//!   field is read. This is the documented result of a failed CoreCLR bridge
//!   load in older bridges.
//! * Incompatible ABI major/minor, an unknown `backend_kind`, a null
//!   `runtime_id`/`runtime_version`/`components` pointer, an absurd
//!   `component_count`, or a null component `id`/`version` pointer is reported
//!   as an `Err` that names the runtime and the offending field.
//! * A runtime may export the optional `oreo_ext_last_error() -> *const c_char`
//!   hook (the CoreCLR bridge does). It reports the most recent failed load
//!   attempt (for example a missing managed pack, runtimeconfig or hostfxr);
//!   the hardened bridge clears it on a successful reload. `load` consults it
//!   only as the root-cause diagnostic when `oreo_ext_describe()` is NULL or
//!   returns a descriptor that validation rejects (such as the ABI-0 failure
//!   sentinel); a healthy descriptor is never rejected because of a stale
//!   error message. Runtimes without the export are unaffected.
//!
//! Callers (the engine's `load_state` and `ext_probe`) treat `Err` as "skip
//! this runtime" and continue fail-open without that extension. The engine
//! itself is responsible for manifest discovery, trust/schema/hash checks and
//! for logging; those policies are not part of this crate.

#![allow(clippy::missing_safety_doc)]
#![allow(unsafe_op_in_unsafe_fn)]

use std::ffi::{c_char, c_void, CStr, CString};
use std::path::Path;
use std::cell::Cell;




impl Default for OreoHookCall {
    fn default() -> Self {
        Self {
            hook_id: 0,
            flags: 0,
            payload_size: 0,
            result_cap: 0,
            payload: std::ptr::null_mut(),
            result: std::ptr::null_mut(),
            result_len: 0,
            _padding: 0,
            reserved0: 0,
            reserved1: 0,
            reserved2: 0,
        }
    }
}





impl OreoHostApi {
    pub fn new() -> Self {
        Self {
            abi_version: (1 << 16) | 0,
            struct_size: std::mem::size_of::<Self>() as u32,
            capabilities: 0,
            ctx: std::ptr::null_mut(),
            frame: None,
            random: None,
            log: None,
            get: None,
            set: None,
            action: None,
            modify: None,
            scenario_seed: None,
            type_scripts: None,
            subject_exists: None,
            ini_value: None,
            ui_submit: None,
            ui_poll_input: None,
            ui_reset: None,
            ui_screen_info: None,
            read_model: None,
            local_selection_read: None,
            local_selection_apply: None,
            local_selection_outcomes: None,
            local_presentation_apply: None,
            local_presentation_read: None,
            local_gesture_subscribe: None,
            local_gesture_unsubscribe: None,
            local_gesture_poll: None,
            local_gesture_try_capture: None,
            local_gesture_release: None,
            player_command_submit: None,
            player_command_poll: None,
        }
    }
}

impl Default for OreoHostApi {
    fn default() -> Self {
        Self::new()
    }
}

/// Function pointers of one loaded extension runtime.
type DescribeFn = unsafe extern "C" fn() -> *const OreoRuntimeDescriptor;
/// Optional additive export: last fatal runtime/bridge load error as a
/// NUL-terminated UTF-8 string (NULL or an empty string means "no error").
type LastErrorFn = unsafe extern "C" fn() -> *const c_char;
type InitializeFn = unsafe extern "C" fn(*mut OreoHostApi, *const u8, usize) -> i32;
type ShutdownFn = unsafe extern "C" fn() -> i32;
type DispatchFn = unsafe extern "C" fn(*mut OreoHookCall) -> i32;
type SaveStateFn = unsafe extern "C" fn(*mut OreoStateWriter) -> i32;
type LoadStateFn = unsafe extern "C" fn(*const u8, usize) -> i32;

pub struct DynamicLibrary {
    handle: *mut c_void,
}

impl DynamicLibrary {
    pub unsafe fn open(path: &Path) -> Result<Self, String> {
        #[cfg(windows)]
        {
            use std::os::windows::ffi::OsStrExt;
            let wide: Vec<u16> = path.as_os_str().encode_wide().chain(Some(0)).collect();
            let handle = LoadLibraryW(wide.as_ptr());
            if handle.is_null() {
                return Err(format!("LoadLibraryW failed for {}", path.display()));
            }
            Ok(Self { handle })
        }
        #[cfg(not(windows))]
        {
            let c = CString::new(path.to_string_lossy().as_bytes())
                .map_err(|_| "path contains NUL".to_string())?;
            let handle = dlopen(c.as_ptr(), RTLD_NOW | RTLD_LOCAL);
            if handle.is_null() {
                return Err(format!("dlopen failed for {}", path.display()));
            }
            Ok(Self { handle })
        }
    }

    pub unsafe fn symbol(&self, name: &str) -> Result<*mut c_void, String> {
        let c = CString::new(name).map_err(|_| "symbol contains NUL".to_string())?;
        #[cfg(windows)]
        let ptr = GetProcAddress(self.handle, c.as_ptr());
        #[cfg(not(windows))]
        let ptr = dlsym(self.handle, c.as_ptr());
        if ptr.is_null() {
            Err(format!("symbol {name} not found"))
        } else {
            Ok(ptr)
        }
    }
}

impl Drop for DynamicLibrary {
    fn drop(&mut self) {
        unsafe {
            #[cfg(windows)]
            {
                FreeLibrary(self.handle);
            }
            #[cfg(not(windows))]
            {
                dlclose(self.handle);
            }
        }
    }
}

#[cfg(windows)]
#[link(name = "kernel32")]
unsafe extern "system" {
    fn LoadLibraryW(name: *const u16) -> *mut c_void;
    fn GetProcAddress(module: *mut c_void, name: *const c_char) -> *mut c_void;
    fn FreeLibrary(module: *mut c_void) -> i32;
}

#[cfg(not(windows))]
#[link(name = "dl")]
unsafe extern "C" {
    fn dlopen(filename: *const c_char, flags: i32) -> *mut c_void;
    fn dlsym(handle: *mut c_void, symbol: *const c_char) -> *mut c_void;
    fn dlclose(handle: *mut c_void) -> i32;
}

#[cfg(not(windows))]
const RTLD_NOW: i32 = 2;
#[cfg(not(windows))]
const RTLD_LOCAL: i32 = 0;

pub struct LoadedRuntime {
    lib: DynamicLibrary,
    /// Non-null descriptor validated at load time. It is kept for the
    /// lifetime of `lib`; accessors never re-enter `oreo_ext_describe()`.
    descriptor: *const OreoRuntimeDescriptor,
    initialize: InitializeFn,
    shutdown: ShutdownFn,
    dispatch: DispatchFn,
    save_state: SaveStateFn,
    load_state: LoadStateFn,
    /// Round 64 (D6): `oreo_ext_shutdown` is invoked at most once — either by
    /// an explicit [`LoadedRuntime::shutdown`] call or by `Drop` (whichever
    /// comes first), while the dynamic library is still mapped.
    shutdown_called: Cell<bool>,
}

unsafe impl Send for LoadedRuntime {}

pub const ENGINE_ABI_MAJOR: u32 = 1;
pub const ENGINE_ABI_MINOR: u32 = 0;
pub const MAX_SUPPORTED_MINOR: u32 = 0;
/// Largest component table accepted from one runtime descriptor. Real packs
/// declare a handful of components; this only bounds a corrupt counter so it
/// cannot drive an unbounded walk over `components` or an unbounded `Vec`.
pub const MAX_RUNTIME_COMPONENTS: u32 = 65_536;

/// Read the optional `oreo_ext_last_error()` export.
///
/// Returns `None` when the runtime does not export the hook, returns NULL, or
/// reports an empty message. Any other value is trimmed and used only as the
/// root-cause diagnostic when the descriptor is NULL or fails validation; a
/// healthy descriptor is never rejected because of it. The runtime must keep
/// the string valid for the lifetime of the process.
unsafe fn query_last_error(last_error: Option<LastErrorFn>) -> Option<String> {
    let function = last_error?;
    let pointer = function();
    if pointer.is_null() {
        return None;
    }
    let message = CStr::from_ptr(pointer).to_string_lossy();
    let message = message.trim();
    if message.is_empty() {
        None
    } else {
        Some(message.to_owned())
    }
}

impl LoadedRuntime {
    /// Validate the raw pointer returned by `oreo_ext_describe()`.
    ///
    /// The null check happens before any dereference: a bridge or runtime that
    /// fails to initialize may return NULL, and that must surface as an `Err`
    /// instead of undefined behavior. Every field the accessors rely on is
    /// checked here as well: ABI version, backend kind, the runtime id/version
    /// string pointers, and the component table (`components` itself plus each
    /// component's `id`/`version` pointers).
    ///
    /// # Safety
    ///
    /// `raw` must be null or point to a readable `OreoRuntimeDescriptor` whose
    /// `components` pointer is null or points to `component_count` readable
    /// entries. Memory reachable through non-null pointers cannot be proven
    /// valid here; this is the same trust boundary as the `oreo_ext_*` ABI.
    unsafe fn validate_descriptor(
        raw: *const OreoRuntimeDescriptor,
    ) -> Result<*const OreoRuntimeDescriptor, String> {
        if raw.is_null() {
            return Err(
                "oreo_ext_describe returned NULL (runtime failed to initialize)".to_string(),
            );
        }
        let d = &*raw;
        if d.abi_major != ENGINE_ABI_MAJOR {
            return Err(format!(
                "ABI major mismatch: runtime {}.{} engine {}.{}",
                d.abi_major, d.abi_minor, ENGINE_ABI_MAJOR, ENGINE_ABI_MINOR
            ));
        }
        if d.abi_minor > MAX_SUPPORTED_MINOR {
            return Err(format!(
                "ABI minor mismatch: runtime {}.{} engine supports at most {}.{}",
                d.abi_major, d.abi_minor, ENGINE_ABI_MAJOR, MAX_SUPPORTED_MINOR
            ));
        }
        if d.backend_kind > 2 {
            return Err(format!("unknown backend kind {}", d.backend_kind));
        }
        if d.runtime_id.is_null() {
            return Err("runtime descriptor has a null runtime_id pointer".to_string());
        }
        if d.runtime_version.is_null() {
            return Err("runtime descriptor has a null runtime_version pointer".to_string());
        }
        if d.component_count > MAX_RUNTIME_COMPONENTS {
            return Err(format!(
                "runtime descriptor component_count {} exceeds supported maximum {}",
                d.component_count, MAX_RUNTIME_COMPONENTS
            ));
        }
        if d.component_count > 0 && d.components.is_null() {
            return Err(format!(
                "runtime descriptor has a null components pointer for {} component(s)",
                d.component_count
            ));
        }
        for index in 0..d.component_count as usize {
            let component = &*d.components.add(index);
            if component.id.is_null() {
                return Err(format!(
                    "runtime descriptor component {index} has a null id pointer"
                ));
            }
            if component.version.is_null() {
                return Err(format!(
                    "runtime descriptor component {index} has a null version pointer"
                ));
            }
        }
        Ok(raw)
    }

    pub unsafe fn load(path: &Path) -> Result<Self, String> {
        let lib = DynamicLibrary::open(path)?;
        let describe = std::mem::transmute::<*mut c_void, DescribeFn>(lib.symbol("oreo_ext_describe")?);
        let initialize = std::mem::transmute::<*mut c_void, InitializeFn>(lib.symbol("oreo_ext_initialize")?);
        let shutdown = std::mem::transmute::<*mut c_void, ShutdownFn>(lib.symbol("oreo_ext_shutdown")?);
        let dispatch = std::mem::transmute::<*mut c_void, DispatchFn>(lib.symbol("oreo_ext_dispatch")?);
        let save_state = std::mem::transmute::<*mut c_void, SaveStateFn>(lib.symbol("oreo_ext_save_state")?);
        let load_state = std::mem::transmute::<*mut c_void, LoadStateFn>(lib.symbol("oreo_ext_load_state")?);
        let last_error = lib
            .symbol("oreo_ext_last_error")
            .ok()
            .map(|pointer| std::mem::transmute::<*mut c_void, LastErrorFn>(pointer));
        let raw_descriptor = (describe)();
        let descriptor = match Self::validate_descriptor(raw_descriptor) {
            Ok(descriptor) => descriptor,
            Err(error) => {
                // D6/M2: `last_error` explains this failed/invalid descriptor
                // (NULL describe or the bridge's ABI-0 sentinel), but a stale
                // message from an earlier attempt must never veto a healthy
                // descriptor that validated above.
                if let Some(message) = query_last_error(last_error) {
                    return Err(format!(
                        "runtime {} failed to load: {message}",
                        path.display()
                    ));
                }
                return Err(format!("invalid runtime {}: {error}", path.display()));
            }
        };
        Ok(Self {
            lib,
            descriptor,
            initialize,
            shutdown,
            dispatch,
            save_state,
            load_state,
            shutdown_called: Cell::new(false),
        })
    }

    /// The descriptor validated by [`LoadedRuntime::load`].
    ///
    /// This never returns NULL and never calls back into the runtime's
    /// `oreo_ext_describe()` export: the pointer captured at load time is
    /// stable for the lifetime of the loaded runtime.
    pub fn descriptor(&self) -> &OreoRuntimeDescriptor {
        unsafe { &*self.descriptor }
    }

    pub fn runtime_id(&self) -> String {
        unsafe { CStr::from_ptr(self.descriptor().runtime_id).to_string_lossy().into_owned() }
    }

    pub fn runtime_version(&self) -> String {
        unsafe { CStr::from_ptr(self.descriptor().runtime_version).to_string_lossy().into_owned() }
    }

    pub fn components(&self) -> Vec<(String, String, u64, u32)> {
        let d = self.descriptor();
        let mut out = Vec::new();
        unsafe {
            for i in 0..d.component_count as usize {
                let c = &*d.components.add(i);
                out.push((
                CStr::from_ptr(c.id).to_string_lossy().into_owned(),
                CStr::from_ptr(c.version).to_string_lossy().into_owned(),
                c.flags,
                c.schema,
                ));
            }
        }
        out
    }

    pub fn initialize(&self, host: *mut OreoHostApi) -> i32 {
        unsafe { (self.initialize)(host, std::ptr::null(), 0) }
    }

    pub fn shutdown(&self) -> i32 {
        self.shutdown_called.set(true);
        unsafe { (self.shutdown)() }
    }

    pub fn dispatch(&self, call: &mut OreoHookCall) -> i32 {
        unsafe { (self.dispatch)(call as *mut _) }
    }

    pub fn save_state(&self) -> Result<Vec<u8>, i32> {
        unsafe extern "C" fn write_vec(ctx: *mut c_void, data: *const u8, len: usize) -> i32 {
            let out = &mut *(ctx as *mut Vec<u8>);
            let bytes = std::slice::from_raw_parts(data, len);
            out.extend_from_slice(bytes);
            0
        }
        let mut out = Vec::new();
        let mut writer = OreoStateWriter {
            ctx: (&mut out as *mut Vec<u8>).cast(),
            write: Some(write_vec),
            max_size: 0,
        };
        let status = unsafe { (self.save_state)(&mut writer) };
        if status == 0 {
            Ok(out)
        } else {
            Err(status)
        }
    }

    pub fn load_state(&self, bytes: &[u8]) -> i32 {
        unsafe { (self.load_state)(bytes.as_ptr(), bytes.len()) }
    }

    /// Keeps the dynamic library alive; expose it for callers that need it.
    pub fn library(&self) -> &DynamicLibrary {
        &self.lib
    }
}

/// Round 64 (D6): a runtime dropped without an explicit
/// [`LoadedRuntime::shutdown`] call still receives its `oreo_ext_shutdown`
/// export once before the library is released. An explicit call is never
/// repeated by `Drop` (older runtimes may not be idempotent). Failures are
/// ignored here because `Drop` cannot report a status; callers that care use
/// the explicit method.
impl Drop for LoadedRuntime {
    fn drop(&mut self) {
        if !self.shutdown_called.replace(true) {
            let _ = unsafe { (self.shutdown)() };
        }
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn abi_struct_sizes_match_the_csharp_sdk() {
        assert_eq!(std::mem::size_of::<OreoRuntimeDescriptor>(), 48);
        assert_eq!(std::mem::size_of::<OreoComponentInfo>(), 32);
        assert_eq!(std::mem::size_of::<OreoHookCall>(), 64);
        assert_eq!(std::mem::size_of::<OreoStateWriter>(), 24);
        // Round 47 appended scenario_seed + type_scripts; Round 49 appended
        // subject_exists; Round 57 appended ini_value: 80 -> 96 -> 104 -> 112.
        // Round 60 appended ui_submit + ui_poll_input + ui_reset +
        // ui_screen_info: 112 -> 144, plus the 16-byte OreoUiScreenInfo
        // out-struct for ui_screen_info. S1 appends read_model at 144:
        // 144 -> 152 bytes (ABI 1.0, existing prefix unchanged). C2/C3 append
        // local_selection_read at 152, local_selection_apply at 160 and
        // local_selection_outcomes at 168: 152 -> 176 bytes (append-only,
        // existing prefix unchanged).
        // C5 appends local_presentation_apply at 176 and local_presentation_read
        // at 184: 176 -> 192 bytes (append-only, existing prefix unchanged).
        // C6 appends local_gesture_subscribe@192, local_gesture_unsubscribe@200,
        // local_gesture_poll@208, local_gesture_try_capture@216 and
        // local_gesture_release@224: 192 -> 232 bytes (append-only, existing
        // prefix unchanged), plus the 48-byte OreoLocalGestureEvent out-struct.
        // C8 appends player_command_submit@232 and player_command_poll@240:
        // 232 -> 248 bytes (append-only, existing prefix unchanged), plus the
        // 16-byte OreoPlayerCommandReceipt and 24-byte OreoPlayerCommandOutcome.
        assert_eq!(std::mem::size_of::<OreoHostApi>(), 248);
        assert_eq!(std::mem::size_of::<OreoUiScreenInfo>(), 16);
        assert_eq!(std::mem::size_of::<OreoLocalSelectionInfo>(), 24);
        assert_eq!(std::mem::size_of::<OreoLocalSelectionReceipt>(), 32);
        assert_eq!(std::mem::size_of::<OreoLocalPresentationEntry>(), 24);
        assert_eq!(std::mem::size_of::<OreoLocalPresentationReceipt>(), 24);
        assert_eq!(std::mem::size_of::<OreoLocalPresentationInfo>(), 24);
        assert_eq!(std::mem::size_of::<OreoLocalGestureEvent>(), 48);
        assert_eq!(std::mem::size_of::<OreoPlayerCommandReceipt>(), 16);
        assert_eq!(std::mem::size_of::<OreoPlayerCommandOutcome>(), 24);
        let host = OreoHostApi::new();
        assert_eq!(host.struct_size, 248);
        assert_eq!(host.abi_version, (1 << 16) | 0);
        assert!(host.ui_submit.is_none());
        assert!(host.ui_poll_input.is_none());
        assert!(host.ui_reset.is_none());
        assert!(host.ui_screen_info.is_none());
        assert!(host.read_model.is_none());
        assert!(host.local_selection_read.is_none());
        assert!(host.local_selection_apply.is_none());
        assert!(host.local_selection_outcomes.is_none());
        assert!(host.local_presentation_apply.is_none());
        assert!(host.local_presentation_read.is_none());
        assert!(host.local_gesture_subscribe.is_none());
        assert!(host.local_gesture_unsubscribe.is_none());
        assert!(host.local_gesture_poll.is_none());
        assert!(host.local_gesture_try_capture.is_none());
        assert!(host.local_gesture_release.is_none());
        assert!(host.player_command_submit.is_none());
        assert!(host.player_command_poll.is_none());
        let gesture = OreoLocalGestureEvent::default();
        assert_eq!(
            (gesture.token, gesture.timestamp_us, gesture.frame, gesture.x, gesture.y,
             gesture.kind, gesture.button, gesture.modifiers, gesture.pointer_id),
            (0, 0, 0, 0, 0, 0, 0, 0, 0)
        );
        let screen = OreoUiScreenInfo::default();
        assert_eq!((screen.width, screen.height, screen.generation, screen.flags), (0, 0, 0, 0));
        let info = OreoLocalSelectionInfo::default();
        assert_eq!((info.revision, info.epoch, info.count, info.flags), (0, 0, 0, 0));
        let receipt = OreoLocalSelectionReceipt::default();
        assert_eq!((receipt.status, receipt.reason, receipt.sequence), (0, 0, 0));
    }

    struct DescriptorFixture {
        // Kept alive so the raw string pointers in `valid` stay valid.
        _runtime_id: CString,
        _runtime_version: CString,
        _component_id: CString,
        _component_version: CString,
        /// Heap-allocated so the `components` pointer stored in `valid` stays
        /// valid when the fixture itself is moved (tests return it by value).
        component: Box<OreoComponentInfo>,
        valid: OreoRuntimeDescriptor,
    }

    impl DescriptorFixture {
        fn new() -> Self {
            let runtime_id = CString::new("test.runtime").unwrap();
            let runtime_version = CString::new("1.2.3").unwrap();
            let component_id = CString::new("test.component").unwrap();
            let component_version = CString::new("1.0.0").unwrap();
            let component = Box::new(OreoComponentInfo {
                id: component_id.as_ptr(),
                version: component_version.as_ptr(),
                flags: 0,
                schema: 1,
                _padding: 0,
            });
            let valid = OreoRuntimeDescriptor {
                abi_major: ENGINE_ABI_MAJOR,
                abi_minor: ENGINE_ABI_MINOR,
                backend_kind: 2,
                component_count: 1,
                runtime_id: runtime_id.as_ptr(),
                runtime_version: runtime_version.as_ptr(),
                components: std::ptr::null(),
                capabilities: 0x10,
            };
            let mut fixture = Self {
                _runtime_id: runtime_id,
                _runtime_version: runtime_version,
                _component_id: component_id,
                _component_version: component_version,
                component,
                valid,
            };
            fixture.valid.components = &*fixture.component;
            fixture
        }

        fn raw(&self) -> *const OreoRuntimeDescriptor {
            &self.valid
        }
    }

    fn expect_invalid(
        descriptor: &OreoRuntimeDescriptor,
        needle: &str,
    ) {
        let error = unsafe { LoadedRuntime::validate_descriptor(descriptor) }
            .expect_err(&format!("descriptor should be rejected with {needle:?}"));
        assert!(
            error.contains(needle),
            "expected error containing {needle:?}, got {error:?}"
        );
    }

    #[test]
    fn null_describe_result_is_rejected_before_any_deref() {
        let error = unsafe { LoadedRuntime::validate_descriptor(std::ptr::null()) }
            .expect_err("NULL descriptor must be rejected");
        assert!(error.contains("oreo_ext_describe returned NULL"), "{error}");
    }

    #[test]
    fn valid_descriptor_is_accepted_unchanged() {
        let fixture = DescriptorFixture::new();
        let pointer = fixture.raw();
        let validated = unsafe { LoadedRuntime::validate_descriptor(pointer) }.unwrap();
        assert_eq!(validated, pointer);
        let d = unsafe { &*validated };
        assert_eq!(d.abi_major, 1);
        assert_eq!(d.backend_kind, 2);
        assert_eq!(d.component_count, 1);
        assert_eq!(d.capabilities, 0x10);
        // A runtime with zero components may leave `components` null.
        let empty = OreoRuntimeDescriptor {
            component_count: 0,
            components: std::ptr::null(),
            ..fixture.valid
        };
        assert!(unsafe { LoadedRuntime::validate_descriptor(&empty) }.is_ok());
    }

    #[test]
    fn incompatible_abi_and_backend_are_rejected() {
        let fixture = DescriptorFixture::new();
        let mut d = fixture.valid;
        d.abi_major = 2;
        expect_invalid(&d, "ABI major mismatch");
        let mut d = fixture.valid;
        d.abi_minor = MAX_SUPPORTED_MINOR + 1;
        expect_invalid(&d, "ABI minor mismatch");
        let mut d = fixture.valid;
        d.backend_kind = 3;
        expect_invalid(&d, "unknown backend kind 3");
    }

    #[test]
    fn null_runtime_string_pointers_are_rejected() {
        let fixture = DescriptorFixture::new();
        let mut d = fixture.valid;
        d.runtime_id = std::ptr::null();
        expect_invalid(&d, "null runtime_id pointer");
        let mut d = fixture.valid;
        d.runtime_version = std::ptr::null();
        expect_invalid(&d, "null runtime_version pointer");
    }

    #[test]
    fn null_or_absurd_component_table_is_rejected() {
        let fixture = DescriptorFixture::new();
        let mut d = fixture.valid;
        d.components = std::ptr::null();
        expect_invalid(&d, "null components pointer");
        let mut d = fixture.valid;
        d.component_count = MAX_RUNTIME_COMPONENTS + 1;
        expect_invalid(&d, "exceeds supported maximum");

        let mut bad_id = *fixture.component;
        bad_id.id = std::ptr::null();
        let mut d = fixture.valid;
        d.components = &bad_id;
        expect_invalid(&d, "component 0 has a null id pointer");

        let mut bad_version = *fixture.component;
        bad_version.version = std::ptr::null();
        let mut d = fixture.valid;
        d.components = &bad_version;
        expect_invalid(&d, "component 0 has a null version pointer");
    }

    #[test]
    fn optional_last_error_export_contract() {
        unsafe extern "C" fn no_export() -> *const c_char {
            std::ptr::null()
        }
        unsafe extern "C" fn null_error() -> *const c_char {
            std::ptr::null()
        }
        unsafe extern "C" fn empty_error() -> *const c_char {
            b"\0".as_ptr().cast::<c_char>()
        }
        unsafe extern "C" fn whitespace_error() -> *const c_char {
            b"  \t\n\0".as_ptr().cast::<c_char>()
        }
        unsafe extern "C" fn real_error() -> *const c_char {
            b"managed pack not found: packs/missing.dll\0"
                .as_ptr()
                .cast::<c_char>()
        }
        unsafe {
            assert_eq!(query_last_error(None), None);
            assert_eq!(query_last_error(Some(no_export)), None);
            assert_eq!(query_last_error(Some(null_error)), None);
            assert_eq!(query_last_error(Some(empty_error)), None);
            assert_eq!(query_last_error(Some(whitespace_error)), None);
            assert_eq!(
                query_last_error(Some(real_error)).as_deref(),
                Some("managed pack not found: packs/missing.dll")
            );
        }
    }
}

// Round 52: generated ABI size/offset assertions (source specs/abi/native-abi.v1.json).
include!("abi_layout_generated.rs");

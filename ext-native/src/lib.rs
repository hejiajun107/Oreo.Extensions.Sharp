//! M0 prototype of the Oreo C# native extension ABI and loader.
//!
//! This crate intentionally has no external dependencies: it is a small,
//! self-contained reference for the `oreo_ext_*` C ABI and for loading native
//! extension runtimes (NativeAOT packs or independent component DLLs).

#![allow(clippy::missing_safety_doc)]
#![allow(unsafe_op_in_unsafe_fn)]

use std::ffi::{c_char, c_void, CStr, CString};
use std::path::Path;

#[repr(C)]
#[derive(Debug, Clone, Copy)]
pub struct OreoComponentInfo {
    pub id: *const c_char,
    pub version: *const c_char,
    pub flags: u64,
    pub schema: u32,
    pub _padding: u32,
}

#[repr(C)]
#[derive(Debug, Clone, Copy)]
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

#[repr(C)]
#[derive(Debug, Clone, Copy)]
pub struct OreoHookCall {
    pub hook_id: u32,
    pub flags: u32,
    pub payload_size: u32,
    pub result_cap: u32,
    pub payload: *mut c_void,
    pub result: *mut c_void,
    pub result_len: u32,
    pub _padding: u32,
    pub reserved0: u64,
    pub reserved1: u64,
    pub reserved2: u64,
}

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

pub type OreoStateWriteFn =
    Option<unsafe extern "C" fn(ctx: *mut c_void, data: *const u8, len: usize) -> i32>;

#[repr(C)]
#[derive(Debug, Clone, Copy)]
pub struct OreoStateWriter {
    pub ctx: *mut c_void,
    pub write: OreoStateWriteFn,
    pub max_size: usize,
}

pub type OreoFrameFn = Option<unsafe extern "C" fn(ctx: *mut c_void) -> i32>;
pub type OreoRandomFn = Option<unsafe extern "C" fn(ctx: *mut c_void, lo: i32, hi: i32) -> i32>;
pub type OreoLogFn =
    Option<unsafe extern "C" fn(ctx: *mut c_void, level: i32, utf8: *const u8, len: u32)>;
pub type OreoGetFn =
    Option<unsafe extern "C" fn(ctx: *mut c_void, subject: u64, property: i32, out: *mut i64) -> i32>;
pub type OreoSetFn =
    Option<unsafe extern "C" fn(ctx: *mut c_void, subject: u64, property: i32, value: i64) -> i32>;
pub type OreoActionFn =
    Option<unsafe extern "C" fn(ctx: *mut c_void, action: i32, target: u64, value: i64, result: *mut i64) -> i32>;
pub type OreoModifyFn = Option<
    unsafe extern "C" fn(
        ctx: *mut c_void,
        subject: u64,
        property: i32,
        op: i32,
        value: i64,
        frames: i32,
        source: u64,
        group: i32,
        result: *mut i64,
    ) -> i32,
>;

#[repr(C)]
#[derive(Debug, Clone, Copy)]
pub struct OreoHostApi {
    pub abi_version: u32,
    pub struct_size: u32,
    pub capabilities: u64,
    pub ctx: *mut c_void,
    pub frame: OreoFrameFn,
    pub random: OreoRandomFn,
    pub log: OreoLogFn,
    pub get: OreoGetFn,
    pub set: OreoSetFn,
    pub action: OreoActionFn,
    pub modify: OreoModifyFn,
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
    describe: DescribeFn,
    initialize: InitializeFn,
    shutdown: ShutdownFn,
    dispatch: DispatchFn,
    save_state: SaveStateFn,
    load_state: LoadStateFn,
}

unsafe impl Send for LoadedRuntime {}

pub const ENGINE_ABI_MAJOR: u32 = 1;
pub const ENGINE_ABI_MINOR: u32 = 0;
pub const MAX_SUPPORTED_MINOR: u32 = 0;

impl LoadedRuntime {
    pub unsafe fn load(path: &Path) -> Result<Self, String> {
        let lib = DynamicLibrary::open(path)?;
        let describe = std::mem::transmute::<*mut c_void, DescribeFn>(lib.symbol("oreo_ext_describe")?);
        let initialize = std::mem::transmute::<*mut c_void, InitializeFn>(lib.symbol("oreo_ext_initialize")?);
        let shutdown = std::mem::transmute::<*mut c_void, ShutdownFn>(lib.symbol("oreo_ext_shutdown")?);
        let dispatch = std::mem::transmute::<*mut c_void, DispatchFn>(lib.symbol("oreo_ext_dispatch")?);
        let save_state = std::mem::transmute::<*mut c_void, SaveStateFn>(lib.symbol("oreo_ext_save_state")?);
        let load_state = std::mem::transmute::<*mut c_void, LoadStateFn>(lib.symbol("oreo_ext_load_state")?);
        let runtime = Self {
            lib,
            describe,
            initialize,
            shutdown,
            dispatch,
            save_state,
            load_state,
        };
        let d = runtime.descriptor();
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
        if d.runtime_id.is_null() || d.runtime_version.is_null()
            || (d.component_count > 0 && d.components.is_null())
        {
            return Err("runtime descriptor contains null pointers".into());
        }
        Ok(runtime)
    }

    pub fn descriptor(&self) -> &OreoRuntimeDescriptor {
        unsafe { &*((self.describe)()) }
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

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn abi_struct_sizes_match_the_csharp_sdk() {
        assert_eq!(std::mem::size_of::<OreoRuntimeDescriptor>(), 48);
        assert_eq!(std::mem::size_of::<OreoComponentInfo>(), 32);
        assert_eq!(std::mem::size_of::<OreoHookCall>(), 64);
        assert_eq!(std::mem::size_of::<OreoStateWriter>(), 24);
        assert_eq!(std::mem::size_of::<OreoHostApi>(), 80);
    }
}

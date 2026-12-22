// Hand-authored mirror of the experimental D21 optional UI gameplay command
// table (Round 83/84). It is deliberately separate from `abi_layout_generated.rs`
// because `specs/abi/native-abi.v1.json` does not model this optional bind table
// and the frozen 144-byte HostApi/descriptor/hook layouts must stay unchanged.
//
// The CoreCLR bridge never calls `submit` and never inspects a table except to
// pass the engine-owned pointer through to a managed pack's
// `OreoExtBindUiCommands` export. The complete field layout is mirrored here
// only for size/offset safety and to keep the function-pointer type explicit.

/// Pack-facing optional bind entry point:
/// `int32_t oreo_ext_bind_ui_commands(const OreoUiCommandApi*)`.
pub(crate) type BindUiCommandsFn =
    unsafe extern "C" fn(*const OreoUiCommandApi) -> i32;

/// `int32_t (*)(void* ctx, uint32_t action_id, uint32_t schema_version,
///              uint32_t arg0, uint32_t flags, OreoUiCommandReceipt* out)`.
pub(crate) type UiCommandSubmitFn = unsafe extern "C" fn(
    *mut c_void,
    u32,
    u32,
    u32,
    u32,
    *mut OreoUiCommandReceipt,
) -> i32;

/// 16-byte receipt populated by the engine-owned submit callback.
#[repr(C)]
#[derive(Clone, Copy, Default)]
#[allow(dead_code)]
pub(crate) struct OreoUiCommandReceipt {
    pub(crate) sequence: u32,
    pub(crate) status: i32,
    pub(crate) detail: i32,
    pub(crate) reserved: u32,
}

/// 32-byte engine-owned table offered to a pack that exports
/// `oreo_ext_bind_ui_commands`. The bridge passes this pointer through
/// unchanged; `ctx` is the engine's per-runtime HostApi table address, which
/// the managed generated context already receives as its HostApi pointer.
#[repr(C)]
#[allow(dead_code)]
pub struct OreoUiCommandApi {
    pub(crate) abi_version: u32,
    pub(crate) struct_size: u32,
    pub(crate) capabilities: u64,
    pub(crate) ctx: *mut c_void,
    pub(crate) submit: Option<UiCommandSubmitFn>,
}

const _: () = {
    assert!(core::mem::size_of::<OreoUiCommandReceipt>() == 16);
    assert!(core::mem::offset_of!(OreoUiCommandReceipt, sequence) == 0);
    assert!(core::mem::offset_of!(OreoUiCommandReceipt, status) == 4);
    assert!(core::mem::offset_of!(OreoUiCommandReceipt, detail) == 8);
    assert!(core::mem::offset_of!(OreoUiCommandReceipt, reserved) == 12);
    assert!(core::mem::size_of::<OreoUiCommandApi>() == 32);
    assert!(core::mem::offset_of!(OreoUiCommandApi, abi_version) == 0);
    assert!(core::mem::offset_of!(OreoUiCommandApi, struct_size) == 4);
    assert!(core::mem::offset_of!(OreoUiCommandApi, capabilities) == 8);
    assert!(core::mem::offset_of!(OreoUiCommandApi, ctx) == 16);
    assert!(core::mem::offset_of!(OreoUiCommandApi, submit) == 24);
};

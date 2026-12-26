# Oreo Native ABI — single source and generated outputs (Round 52/53)

`native-abi.v1.json` is the **only** source of truth for the Rust↔C# native
extension ABI. Do not add hand-written copies of these structs/constants to the
SDK, the Rust engine crates, or samples.

> **Round 86 S1 append (user-approved):** ABI 1.0 remains the version. The
> current `OreoHostApi` is **152 bytes**: the Round 60 144-byte baseline is
> unchanged at offsets 0–143, and one tail callback `ReadModel@144` was
> appended. Capability bit 1 is `HostCapabilityReadModelV1` /
> `OreoHostCapabilities.ReadModelV1 = 2UL`. Any further change is append-only
> under explicit review; see
> [`abi-1.x-compatibility-matrix.md`](abi-1.x-compatibility-matrix.md).

## Contents of the schema

- `version` / ABI 1.0 metadata and target assembly namespace.
- `enums` (`OreoStatus` plus the Round 86 read-model family/conversion/kind/
  call-status enums), `constants` (`OreoAbi`, `OreoHostCapabilities`,
  `OreoProperty`, `OreoAction`, `OreoReadModelLimits`) → 141 numeric IDs.
- `structs`: all 44 C# ABI declarations — 24 wire structs (`[StructLayout]`,
  exact Rust↔C# layout) and 20 managed-only Hook Call views.
- `rust_layout`: for the 22 Rust-present wire structs: Rust field names, sizes,
  offsets and which crates define them (`oreo`, `ext-native`, `bridge`,
  `readmodel-host`).
- `rust_codegen`: per-struct derives, whether the five core ABI structs are
  public in the loader/bridge crates, and public derives.
- `bit_encoding` / `bitpack_helpers`: reference/modify/create-object packing
  and the generated encode/decode helper list.
- `native-abi.lock.json`: append-only baseline of every enum/constant ID/value.

## Generator

```powershell
python tools/abi_gen/abi_gen.py            # regenerate all outputs
python tools/abi_gen/abi_gen.py --check    # verify outputs match + append-only lock
# Only after a reviewed append-only ABI change:
python tools/abi_gen/abi_gen.py --update-lock
```

`build-and-test.ps1` runs `--check` before anything else and fails if a
hand-written `extensions/src/Oreo.Extensions.Sdk/Abi.cs` is present.

### Generated outputs (DO NOT EDIT)

| Output | Contents |
|---|---|
| `extensions/src/Oreo.Extensions.Sdk.Raw/Raw/Abi.g.cs` | C# Raw assembly: enum, 4 constant classes, 42 structs, `OreoRawEncoding` bit-pack/encode/decode helpers, `OreoRawAbiLayout.Verify()` size/offset self-check |
| `ext-native/src/abi_layout_generated.rs` | Rust wire definitions for all 20 Rust-present ABI structs (public fields in the standalone loader crate; reused by `ext_probe` for its 14 payload/result views) + 147 compile-time size/offset assertions |
| `ext-coreclr-bridge/src/abi_layout_generated.rs` | The 6 core generated Rust wire definitions (`OreoRuntimeDescriptor`, `OreoHookCall`, `OreoStateWriter`, `OreoHostApi`, `OreoUiScreenInfo`, `OreoComponentInfo`) + their 56 assertions for the CoreCLR bridge |
| `extensions/readmodel-host/src/abi_wire_generated.rs` | Standalone generated adapter wire module: read-model enums, `OreoReadModelRequest`/`OreoReadModelResult`, limits and 72/16 layout assertions |
| `Oreo/src/sim/abi_layout_generated.rs` | All 20 generated Rust wire definitions (engine-side private fields, core derives) + 147 compile-time size/offset assertions |

Generated Rust function-pointer aliases (Round 54, extended in Round 57 and
Round 60): 16 public aliases per loader/bridge crate (`OreoStateWriteFn`,
`OreoFrameFn`, ..., `OreoIniValueFn`, `OreoUiSubmitFn`, `OreoUiPollInputFn`,
`OreoUiResetFn`, `OreoUiScreenInfoFn` from `schema.rust_aliases`) and 16
engine-side private aliases (`StateWriteFn`, `FrameFn`, ..., `IniValueFn`,
`UiSubmitFn`, `UiPollInputFn`, `UiResetFn`, `UiScreenInfoFn`). No hand-written
cross-ABI type aliases remain in the three crates.

Total Rust assertions: **350** (46 sizes + 304 field offsets) across the three
crates: ext-native 147, Oreo 147, bridge 56. All are evaluated at compile time
when each generated file is `include!`d at module scope. `OreoUiScreenInfo` is
listed in `rust_codegen.core_structs` so the bridge (which only emits core
structs) also defines the out-struct referenced by `OreoUiScreenInfoFn`.

Round 57 appended `IniValue` to `OreoHostApi` (104 → 112 bytes): a
`ctx, category:u32, type_name_hash:u64, key_ptr, key_len:u32, out_buf,
out_cap:u32 -> i32` callback that returns the required UTF-8 byte length (>0)
for a retained extension INI value and copies it when the buffer fits, `0` when
the key is missing, and negative on invalid argument/refused/unavailable rules.
The C# generated reader (`[OreoTypeExtension]`/`[OreoIni]`) is its only
intended consumer; see `specs/api/oreo-ext-api-v0.json` and
`docs/acceptance-history/typed-ini-r57-2026-12-20.md`.

## Round 60 append: UI v1 callbacks (`OreoUiScreenInfo`, `UiSubmit`/`UiPollInput`/`UiReset`/`UiScreenInfo`)

Round 60 appends the headless UI transport designed in
`artifacts/ui-phaseb-r59/DESIGN.md` §3.2. ABI major/minor stay **1.0**; no
existing enum value, constant, struct field or offset changed, and no hook id,
payload or runtime descriptor changed.

- `constants.OreoAbi.HostCapabilityUiV1 = 1UL` (appended to `OreoAbi`) and the
  new `constants.OreoHostCapabilities.UiV1 = 1UL` both name capability **bit 0**
  of `OreoHostApi.Capabilities`. A host sets that bit only when all four UI
  callbacks are present. Existing capability bits are unchanged (this is the
  first defined host capability bit).
- New wire struct `OreoUiScreenInfo` (16 bytes, `#[repr(C)]`, derives
  `Debug, Clone, Copy, Default` in the public crates and `Default` in the
  engine): `width: u32` @0 (match frame/source-pixel viewport width),
  `height: u32` @4, `generation: u32` @8 (host-owned reset/viewport/match
  generation), `flags: u32` @12 (`bit 0 = Active`; inactive reports
  `flags = 0`, `width = height = 0`, current generation). C# names are
  `Width`, `Height`, `Generation`, `Flags`.
- `OreoHostApi` grows **112 → 144 bytes** by appending after `ini_value`
  (`@104`): `ui_submit: UiSubmitFn` @112, `ui_poll_input: UiPollInputFn` @120,
  `ui_reset: UiResetFn` @128, `ui_screen_info: UiScreenInfoFn` @136. C# names
  are `UiSubmit`, `UiPollInput`, `UiReset`, `UiScreenInfo`.
- Rust signatures: `UiSubmitFn = Option<unsafe extern "C" fn(*mut c_void, *const u8, u32) -> i32>`,
  `UiPollInputFn = Option<unsafe extern "C" fn(*mut c_void, *mut u8, u32) -> i32>`,
  `UiResetFn = Option<unsafe extern "C" fn(*mut c_void) -> i32>`,
  `UiScreenInfoFn = Option<unsafe extern "C" fn(*mut c_void, *mut OreoUiScreenInfo) -> i32>`.
- Callback contract (`int32_t`, see `specs/api/oreo-ext-api-v0.json` and the
  C# XML docs in `Oreo.Extensions.Sdk/UiHost.cs`):
  - `ui_submit(ctx, frame, len)`: one complete VUI1 Submit frame. `0` Ok
    (queued), `1` InvalidArgument (malformed wire), `4` Refused (not the UI
    owner / closing / inactive), `6` Limit (pending frame/byte budget), `7`
    VersionMismatch, `9` Disabled (quarantined). The host copies anything it
    keeps; the managed pointer is never retained. Acceptance means queued;
    semantic validation against the live tree happens when the app applies it
    at the next render boundary.
  - `ui_poll_input(ctx, out, cap)`: non-negative return is
    `required = 20 + 32*n` bytes of a VUI1 Events frame for the front of the
    queue (`0` = empty queue), with `n <= 64`; when `cap >= required` and
    `out != NULL` the host copies exactly that frame and dequeues those events;
    otherwise it copies/dequeues nothing and returns `required`. Negative
    returns are `-code` using the status codes above (`-1`, `-4`, `-6`, `-7`,
    `-9`; `-6` when the queue/byte bound is hit). `out == NULL, cap == 0` is a
    valid size query.
  - `ui_reset(ctx)`: `0` Ok (clears pending submits/events, asks the app to
    remove the owner's nodes and bump generation at the next render boundary),
    `4` Refused for a non-owner/closing host, `7` VersionMismatch, `9` Disabled.
  - `ui_screen_info(ctx, out)`: `0` fills all 16 bytes of `out` (inactive still
    returns `flags = 0, width = height = 0` and the current generation); `1`
    for a null/invalid `out`.
- C# guard (Round 59 F3 pattern, implemented in
  `extensions/src/Oreo.Extensions.Sdk/UiHost.cs`): before any byte at offset
  `>= 112` is read, require `_host != null`, `StructSize >= 144`, ABI major
  (`AbiVersion >> 16`) `== 1`, the `UiV1` capability bit in `Capabilities`, and
  non-null `UiSubmit`/`UiPollInput`/`UiReset`/`UiScreenInfo`. Failure answers
  `OreoStatus.Unsupported` without calling any callback; 112-byte legacy hosts
  keep working through legacy callbacks. The public surface is
  `ExtensionContext.Ui` (`ExtensionUi`) with `IsAvailable`,
  `TryGetScreenInfo`/`GetUiScreenInfo`, `TryUiSubmit`/`UiSubmit`,
  `TryPollUiInput`/`PollUiInput`, `TryUiReset`/`UiReset`, and the high-level
  generation-aware `Pump(Func<UiNode> buildRoot)`.
- Host initializers: `ext-native/src/lib.rs` `OreoHostApi::new()` leaves the
  four slots `None`; the engine's real host (`Oreo/src/sim/ext_native.rs`
  `new_runtime_host_api`, owned by the UI host work) sets all four `Some(...)`
  and `capabilities: 1`; `ext-coreclr-bridge` forwards the engine-built host
  unchanged and only needs the regenerated layout.
- Sample: `extensions/samples/UiOverlayDemo` + `Pack.UiOverlay` (NativeAOT)
  and `Pack.CoreClr.UiOverlay` call `context.Ui.Pump(BuildRoot)` from a pure
  `FrameEnd` component (`demo.ui.overlay`, panel + title Text + Toggle Button);
  see `extensions/samples/Pack.UiOverlay/README.md` for the opt-in
  `Mods/UiOverlay/extensions/manifest.json` layout.
- Evidence: `python tools/abi_gen/abi_gen.py --check` PASS; `cargo check
  --manifest-path ext-native/Cargo.toml --all-targets`, `cargo check
  --manifest-path ext-coreclr-bridge/Cargo.toml --all-targets`, `cargo test
  --manifest-path ext-native/Cargo.toml --lib` (7/7) PASS; C# harness
  `artifacts/ui-abi-r60/csharp-tests` (452 checks, including the real
  `UiOverlayDemo` component against a fake host) PASS; all 52 sample projects
  build, `Pack.UiOverlay` NativeAOT publish succeeds; existing QA harnesses
  qa-f1 94/94, qa-minor 98/98, object 305/305 and UiHeadless 116/116 still
  PASS. Round 61 QA follow-up: `ExtensionUi.Pump` now tolerates the mailbox's
  unowned-token poll returning 0 before the first Submit claims ownership,
  requests `UiReset` on a `Disabled` poll (quarantine), and gates rebuilds on
  a generation sampled before `UiReset` (`IsResetPending`) so a Reset is
  processed by the render boundary before the fresh full tree is sent. A
  reentrant `TryUiReset`/`UiReset` from an `OnClick` handler during Pump halts
  dispatch immediately without `Sync`/submit on the dead bridge and recovers
  once after the boundary bump (F4 Minor). See
  `docs/acceptance-history/ui-phaseb-abi-r60-2026-12-20.md` and
  `artifacts/ui-abi-r60/REPORT.md`.

## Hand-written semantic layer

Only these stay hand-written:

- `OreoScript`/component business classes and generated-runtime policy
  (dispatch, 1C queue, script registry, deterministic RNG, auto-host);
- `TypedApi` parameter validation and business verbs (`Techno`, `House`,
  `MapCell`, `ObjectType`, ...), which call generated `OreoRawEncoding`;
- Rust loader/host/bridge logic, Hook call sites/timing and tests.

Only small `impl Default for OreoHookCall` / `impl OreoHostApi` methods and
loader/host/bridge/test logic remain hand-written; struct layouts, function
pointer aliases, constants and `ext_probe`'s payload/result views all come from
the schema. `ext-native/tests/loader_fixtures.rs` intentionally embeds a tiny
ABI mirror in an independently compiled cdylib fixture string (test-only,
self-contained with its own size assertions).

## Round 86 S1 append: canonical read-model batch callback (`ReadModel`)

User-approved append-only extension of ABI 1.0 (`OreoHostApi` 144 → 152 bytes).
No existing field, offset, enum value, constant, hook id, payload, struct or
callback signature changed.

- **Callback at offset 144:** `ReadModel`:
  `int32_t (*)(void* ctx, const OreoReadModelRequest* requests, uint32_t
  request_count, OreoReadModelResult* results, uint32_t result_capacity)`.
  Rust alias `ReadModelFn = Option<unsafe extern "C" fn(*mut c_void, *const
  OreoReadModelRequest, u32, *mut OreoReadModelResult, u32) -> i32>` (public
  loader alias `OreoReadModelFn`).
- **Capability bit 1:** `OreoAbi.HostCapabilityReadModelV1 = 2UL` /
  `OreoHostCapabilities.ReadModelV1 = 2UL`; bit 0 (`UiV1`) is unchanged. The
  native host sets bit 1 on a runtime's table only when the extension-layer
  provider was installed before that table was built. The callback slot is
  present on new hosts; consumers must still check `StructSize >= 152`, major
  `1`, bit 1 and a non-null slot before calling. A 144-byte host never exposes
  offset 144; 144-byte packs never read it.
- **`OreoReadModelRequest` — 72 bytes, `#[repr(C)]`/`StructLayout.Sequential`:**

  | Offset | Field | Type |
  |---:|---|---|
  | 0 | `subject` | `u64` |
  | 8 | `type_name_hash` | `u64` |
  | 16 | `house_id` | `u64` |
  | 24 | `section_name_hash` | `u64` |
  | 32 | `cell_x` | `u32` (must fit `u16`) |
  | 36 | `cell_y` | `u32` (must fit `u16`) |
  | 40 | `family` | `u32` (`OreoReadSourceFamily`) |
  | 44 | `field_id` | `u32` (family-local id / Reader id / constant / custom id) |
  | 48 | `aux_index` | `u32` (RosterSlot index; 0 otherwise) |
  | 52 | `conversion` | `u32` (`OreoReadConversion`) |
  | 56 | `arg_len` | `u32` (Custom UTF-8 bytes; ≤ 1024) |
  | 60 | `flags` | `u32` (must be 0 in v1) |
  | 64 | `arg_utf8` | `const byte*` (`*const u8`; synchronous-only) |

- **`OreoReadModelResult` — 16 bytes:** `status: i32` @0 (`ReadStatus` 0..7 =
  Present, Missing, Unsupported, InvalidArgument, Gone, Overflow,
  AccessRefused, HostUnavailable); `kind: u32` @4 (`OreoReadValueKind`: None=0,
  I64=1, U64=2, F64=3, Bool=4); `payload: u64` @8 (raw bits: I64 two's
  complement, U64 bits, F64 IEEE-754 bits, Bool 0/1; 0 for failed results).
- **Closed numeric vocabulary matching generated Bindings S0:**
  `OreoReadSourceFamily` None=0, Reader=1, TypeField=2, WeaponField=3,
  WarheadField=4, ProjectileField=5, AnimField=6, MapCellField=7,
  ArtPresence=8, HouseCredits=9, Constant=10, RosterSlot=11, Custom=12;
  `OreoReadConversion` None=0, Identity=1, RawI64=2, RawU64=3, HandleU64=4,
  F64Bits=5, BoolNonzero=6, NarrowU8=7, NarrowU16=8, NarrowU32=9, NarrowI32=10;
  `OreoReadValueKind` as above; `OreoReadModelCallStatus` Ok=0,
  InvalidArgument=1, HostUnavailable=2, Limit=6, AccessRefused=7.
  Target/Deferred/Computed are never sent; target/computed/deferred fields are
  resolved locally by generated fillers. `OreoReadModelLimits` fixes
  `MaxRequestsPerCall = 4096` and `MaxCustomArgBytes = 1024`.
- **Return/callback contract:** `0` batch processed (per-result statuses
  authoritative; zero requests is a valid no-op); `1` invalid batch/structural
  arguments (count > 4096, capacity < count, null buffers, flags != 0,
  arg_len > 1024, null arg pointer with nonzero length, cell > 65535), no
  results promised; `2` host/world/rules/provider unavailable; `7` world access
  refused. The provider applies conversion exactly once; results are final
  typed slots. Invalid family/field/conversion is a per-result
  `InvalidArgument` (Custom currently `Unsupported`), never a zero success.
  Arguments are synchronous-only and never retained; no mutation is performed.
- **S2 provider seam:** `Oreo/src/sim/ext_native.rs` adds only
  `host_read_model` (buffer/count checks, `CURRENT_WORLD`/`CURRENT_RULES`,
  `WorldGuard`/access guard, forward pointers) plus set-once
  `install_read_model_provider`; it has no per-field reads. The
  extension-layer `extensions/readmodel-host` crate decodes these descriptors
  and calls the existing `OreoPort`/`Adapter`. It is statically linked and
  installed from the top-level `vera20k` executable startup. The generated
  CoreCLR bridge and `ext-native` layouts are regenerated; no semantic bridge
  edit is required.
- **S3 live cutover:** the managed SDK (`HostReadModelBridge`) now installs
  `HostReadModelRouter` once into `ReadModelBatchRuntime.BatchPort` and never
  installs the legacy per-field `IReadModelPort`. `HostBatchReadModelPort`
  guards `StructSize >= 152`/major/capability/slot and encodes the generated
  numeric `ReadSlotRequest` span into `OreoReadModelRequest`/`Result` calls to
  `ReadModel`; `ReadBatchResult.FromWire` decodes final results fail-closed.
  Canonical live handles (`ReadModelRuntime.Read*`) issue a one-target batch
  and public `ReadModelBatch` uses the same port, so legacy `Get`/`IniValue`
  maps are no longer live-routed. Old 144-byte/null-callback hosts fail closed
  `HostUnavailable` without legacy fallback; the router/scope/lease lifecycle
  is preserved. Legacy generated per-field `IReadModelPort`/fillers remain only
  as internal test scaffolding.

## Round 86 C2/C3 append: generic local selection read/observe + authorized local mutation

Append-only extension of ABI 1.0: `OreoHostApi` 152 → **176 bytes** (offsets
0–151 unchanged; existing 152-byte hosts keep working). No existing field,
offset, enum value, constant, hook id, payload, struct or callback signature
changed.

- **Callbacks appended:**
  - `LocalSelectionRead` @152: `int32_t (*)(void* ctx, OreoLocalSelectionInfo* out_info, uint64_t* ids, uint32_t id_capacity)`.
    Fills the 24-byte info header (`Revision` u64 @0, `Epoch` u64 @8,
    `Count` u32 @16, `Flags` u32 @20) from the latest published local
    selection snapshot and returns the required subject count: `0` when empty
    or when all `Count` IDs were copied into a non-null `ids` of
    `id_capacity >= Count`; a positive count when the buffer is null/short
    (nothing copied; retry with that capacity); negative `-OreoStatus` on
    refusal (`-4` zero/unknown runtime token, `-1` null `out_info`, `-6`
    snapshot exceeds the 65,536-subject read bound).
  - `LocalSelectionApply` @160: `int32_t (*)(void* ctx, uint32_t operation, const uint64_t* ids, uint32_t id_count, OreoLocalSelectionReceipt* out_receipt)`.
    Operation codes `OreoLocalSelection.OpReplace=0`, `OpAdd=1`, `OpRemove=2`,
    `OpClear=3`. Fills the 32-byte receipt (`Status` u32 @0, `Reason` u32 @4,
    `Sequence` u64 @8, `Epoch` u64 @16, `Revision` u64 @24) and returns `0`
    whenever the receipt was written (including `Refused`), `1` for null
    receipt, `4` for unknown token without a receipt. Status
    `Accepted=0` means authorized and queued FIFO (monotonic non-zero
    `Sequence`); `Refused=2` carries the typed reason: `InvalidArgument=1`,
    `NotAuthorized=2`, `Inactive=3`, `Replay=4`, `Watcher=5`,
    `InputLocked=6`, `NoLocalPlayer=7`, `QueueLimit=8`, `NoChange=9`,
    `Limit=10`. `StatusApplied=1`, `NoChange=9` are terminal outcome values.
  - `LocalSelectionOutcomes` @168: `int32_t (*)(void* ctx, uint64_t after_sequence, OreoLocalSelectionReceipt* out, uint32_t capacity)`.
    Returns the count of retained terminal outcomes (`Applied` with
    `ReasonNone` when ordered membership changed, `Applied` with `NoChange`
    when stock admission left it unchanged, or `Refused`) with
    `sequence > after_sequence`, oldest first. Copies exactly that many
    32-byte receipts when `out` is non-null and `capacity >= count` (also
    returning `count`); nothing is consumed; newest 128 retained. Negative
    `-4` for zero/unknown token.
- **Capability bit 2:** `OreoAbi.HostCapabilityLocalSelectionV1 = 4UL` /
  `OreoHostCapabilities.LocalSelectionV1 = 4UL`; set on the engine host table
  because all three appended callbacks are wired. Consumers must check
  `StructSize >= 176`, ABI major 1, the capability bit and non-null slots
  before reading offsets ≥152 (SDK `ExtensionLocalSelection` does).
- **Constants class `OreoLocalSelection`:** ops above; snapshot flags
  `FlagActive=1`, `FlagPending=2`, `FlagCommitted=4`; status and reason codes
  above; `MaxRequestSubjects=4096`, `MaxSnapshotSubjects=65536`,
  `MaxPendingRequests=32`. Additional host-side bounds: 16,384 subjects
  across all pending requests, 128 retained outcomes.
- **Bridge/loader:** `ext-native` `OreoHostApi::new()` leaves the three slots
  `None`; the CoreCLR bridge forwards the engine-built host pointer unchanged
  and only needs the regenerated layout; `OreoHostApi` generated Rust is
  reused by `ext_native.rs` via `include!("abi_layout_generated.rs")`.
- **Semantics:** local-only; the snapshot lists local selected subject stable
  IDs in native order from the existing app selection ledger
  (`selected_in_order` / `selected_stable_ids_in_order`, pending or committed)
  with monotonic `Revision` for content changes and `Epoch` for
  activation/deactivation/world replacement/teardown. Accepted mutations are
  applied on the app main thread through the existing stock selection path
  (`apply_selection_mutation`, local `Command::Select` frame ingress); no
  network packet is produced and no direct simulation bit write exists. The
  service is refused in replay/watcher/observer/input-locked/off-battlefield
  states.
- **Regenerated files:** `Raw/Abi.g.cs`, `ext-native/src/abi_layout_generated.rs`,
  `Oreo/src/sim/abi_layout_generated.rs`, `ext-coreclr-bridge/src/abi_layout_generated.rs`;
  `native-abi.lock.json` updated append-only.

## Round 86 C5 append: generic local presentation contributions + redraw generation

Append-only extension of ABI 1.0: `OreoHostApi` 176 → **192 bytes** (offsets
0–175 unchanged; existing 176-byte hosts keep working). No existing field,
offset, enum value, constant, hook id, payload, struct or callback signature
changed. ABI stays 1.0; `specs/api/oreo-ext-api-v0.json` records
`host_struct_size = 192` and the two appended functions.

- **Callbacks appended:**
  - `LocalPresentationApply` @176:
    `int32_t (*)(void* ctx, const OreoLocalPresentationEntry* entries, uint32_t entry_count, OreoLocalPresentationReceipt* out_receipt)`.
    Replaces the calling runtime's complete local contribution set in one call
    (an empty list clears). Each 24-byte entry is `Subject` u64 @0,
    `TintRgb` u32 @8 (`0x00RRGGBB`; high byte must be zero),
    `IntensityMilli` i32 @12 (signed additive thousandths, `|x| <= 10000`),
    `Flags` u32 @16 (bit 0 `Hidden`; other bits reserved, must be zero) and
    `Reserved` u32 @20 (must be zero). Subjects must be non-zero, strictly
    ascending (duplicates/unsorted are `InvalidArgument`) and at most 4096
    entries; the typed SDK sorts the author's list before calling. Entries
    with no RGB, zero intensity and `Hidden == false` are neutral and not
    retained. Writes the 24-byte receipt `Status` u32 @0 (`Accepted=0`,
    `Refused=2`), `Reason` u32 @4 (`None=0`, `InvalidArgument=1`,
    `NotAuthorized=2`, `Inactive=3`, `Limit=4`, `Unavailable=5` SDK-local
    only), `Generation` u64 @8, `Epoch` u64 @16 and returns `0` whenever the
    receipt was written (including `Refused`), `1` for a null receipt or
    structural argument error, `4` for a zero/unknown runtime token without a
    receipt. A non-empty set is refused `Inactive` while no local active
    battlefield scope is live; a clear is always accepted for an authorized
    runtime. Refusals leave the previous set and generation untouched.
  - `LocalPresentationRead` @184:
    `int32_t (*)(void* ctx, OreoLocalPresentationInfo* out_info, OreoLocalPresentationEntry* out_entries, uint32_t entry_capacity)`.
    Fills the 24-byte info header (`Generation` u64 @0, `Epoch` u64 @8,
    `Count` u32 @16 of this runtime's accepted entries, `Flags` u32 @20 with
    bit 0 = local battlefield scope active) and returns the required entry
    count: `0` when empty or when all `Count` 24-byte entries were copied into
    a non-null `out_entries` of `entry_capacity >= Count`; a positive count
    when the buffer is null/short (nothing copied; retry with that capacity);
    negative `-OreoStatus` (`-4` zero/unknown token, `-1` null `out_info`,
    `-6` set exceeds 4096). Entries are ascending by subject.
- **Capability bit 3:** `OreoAbi.HostCapabilityLocalPresentationV1 = 8UL` /
  `OreoHostCapabilities.LocalPresentationV1 = 8UL`; set on the engine host
  table because both appended callbacks are wired. Consumers must check
  `StructSize >= 192`, ABI major 1, the capability bit and non-null slots
  before reading offsets ≥176 (SDK `ExtensionLocalPresentation` does).
- **Constants class `OreoLocalPresentation`:** statuses, reasons, entry flag
  `FlagHidden=1`, info flag `InfoFlagActive=1`, `MaxSubjects=4096`,
  `MaxIntensityMilli=10000`, `TintRgbMask=16777215`.
- **Semantics:** local-only. `Oreo/src/util/ext_local_presentation.rs` is a
  bounded mailbox: per-runtime subject sets merge by ORing RGB words, adding
  signed thousandths (clamped to ±10000 in the effective view) and ORing
  hidden. `app::local_presentation::sync` publishes scope, prunes subjects
  that are dead or no longer on the home world, and converts the effective
  entries into client-only `LocalLook.tint`/`LocalLook.hidden`
  (`SimHost::set_managed_local_looks`); frames fold them with WASM client
  module decorations at capture (`presentation::frame::merge_managed_local_looks`).
  `custom_tint` therefore ORs the managed RGB565 word and adds its intensity
  after the simulation module and WASM decoration tints. Nothing reaches
  `GameEntity::module_tint`, the simulation, its hash, saves, replays or the
  network. Every effective change advances a monotonic `Generation`; the app
  exposes it as `StillFrame::Battlefield.local_presentation =
  Some(generation)` only while contributions are active and `None` otherwise.
  Teardown (`ext_ui`/`local_selection` retirement and world replacement),
  scenario epoch change and runtime unload clear contributions; object
  death/despawn advances the generation and drops the entry.
- **Bridge/loader:** `ext-native` `OreoHostApi::new()` leaves both slots
  `None`; `ext-coreclr-bridge` forwards the engine-built host pointer and
  only needs the regenerated layout. `OreoHostApi` generated Rust is reused by
  `ext_native.rs` via `include!("abi_layout_generated.rs")`.
- **Regenerated files:** `Raw/Abi.g.cs`, `ext-native/src/abi_layout_generated.rs`,
  `Oreo/src/sim/abi_layout_generated.rs`, `ext-coreclr-bridge/src/abi_layout_generated.rs`;
  `native-abi.lock.json` updated append-only (49 wire/Rust structs, 183 IDs).

## Round 86 C6 append: generic local pointer gesture routing/capture (GP-B07)

Append-only extension of ABI 1.0: `OreoHostApi` 192 → **232 bytes** (offsets
0–191 unchanged; existing 144/152/176/192-byte hosts keep working). No existing
field, offset, enum value, constant, hook id, payload, struct or callback
signature changed. ABI stays 1.0; `specs/api/oreo-ext-api-v0.json` records
`host_struct_size = 232` and the five appended functions.

- **Wire struct appended:** `OreoLocalGestureEvent` (48 bytes, `[StructLayout(LayoutKind.Sequential)]`):
  `Token` u64 @0 (the recipient's subscription/capture token), `TimestampUs`
  u64 @8 (local monotonic microseconds since the gesture service's first use;
  never wall-clock), `Frame` u64 @16 (simulation frame the pointer event
  belonged to), `X` i32 @24 and `Y` i32 @28 (frame-pixel cursor coordinates,
  rounded like the overlay hit test), `Kind` u32 @32 (`Down=1`, `Move=2`,
  `Up=3`, `Cancel=4`), `Button` u32 @36 (`None=0`, `Left=1`, `Right=2`,
  `Middle=3`), `Modifiers` u32 @40 (optional held modifiers: `Shift=1`,
  `Ctrl=2`, `Alt=4`, `Super=8`), `PointerId` u32 @44 (`PointerMouse=1`).
  For `Move`, `Button` is the most recently pressed button still held, or
  `None` for hover. For `Cancel`, `Button` is the captured button if capture
  was active, else the last held button, else `None`.
- **Callbacks appended:**
  - `LocalGestureSubscribe` @192:
    `int64_t (*)(void* ctx, uint32_t flags)`. `flags` reserved, must be zero.
    Registers the runtime as an observer and returns a nonzero subscription
    token (`>0`) or negative `-OreoStatus` (`-1` nonzero flags, `-4`
    zero/unregistered runtime, `-6` 32 subscriptions already active).
    Idempotent per runtime: repeating returns the existing token, never a
    second queue. Observer mode never consumes/delays/reorders stock input.
  - `LocalGestureUnsubscribe` @200: `int32_t (*)(void* ctx, uint64_t token)`.
    Removes this runtime's subscription, queued events and any capture it
    owned; terminal `Cancel` is still owed only to remaining observers for
    their own in-flight gestures. `0` ok, `1` zero token, `2` unknown token,
    `4` unauthorized/another runtime's token. Runtime unload unregisters
    automatically.
  - `LocalGesturePoll` @208:
    `int32_t (*)(void* ctx, uint64_t token, OreoLocalGestureEvent* out_events, uint32_t capacity)`.
    Copies up to `min(capacity, pending)` events for this runtime's
    subscription in FIFO order and dequeues exactly those; returns the count
    copied (`0` when empty or `capacity == 0`), or `-OreoStatus` (`-1` null
    buffer with nonzero capacity or zero token, `-2` unknown token, `-4`
    unauthorized/foreign runtime, `-6` `capacity > 128`). `capacity == 0`
    validates authorization and dequeues nothing. The managed buffer is
    written only for this synchronous call and never retained.
  - `LocalGestureTryCapture` @216: `int32_t (*)(void* ctx, uint64_t token)`.
    Explicit capture after observation. Binds the active observed gesture
    (this subscription saw its `Down` and a button is still held; the most
    recently pressed held button is bound) to `token`. `0` ok (idempotent for
    the current owner), `1` zero token, `2` no observed active gesture
    (`NotFound`), `4` unauthorized/foreign token or another subscription owns
    capture (`Refused`). On success observers still in flight immediately get
    a terminal `Cancel`; the engine sets a stock-suppression flag and a
    one-shot stock-cancel request drained by `app::local_gesture::sync`; stock
    is suppressed from the next pointer event until every held button is up;
    following pointer events route only to the capturing subscription.
    Capture ends automatically after the captured button's `Up` is delivered
    or on `Cancel`; calling `TryCapture` again is required for a new gesture.
  - `LocalGestureRelease` @224: `int32_t (*)(void* ctx, uint64_t token)`.
    Releases capture owned by `token` early. `0` also when no capture is
    active (idempotent), `1` zero token, `2` unknown token, `4` unauthorized
    or owned by another subscription. The held remainder stays suppressed
    from stock and hidden from observers (they already received `Cancel`)
    until every held button is up.
- **Capability bit 4:** `OreoAbi.HostCapabilityLocalGestureV1 = 16UL` /
  `OreoHostCapabilities.LocalGestureV1 = 16UL`; set on the engine host table
  because all five appended callbacks are wired. Consumers must check
  `StructSize >= 232`, ABI major 1, the capability bit and non-null slots
  before reading offsets ≥192 (SDK `ExtensionLocalGestures` does; a legacy
  192/224/231-byte host is never read there).
- **Constants class `OreoLocalGesture`:** kinds, buttons, modifier bits,
  `PointerMouse=1`, `MaxQueueEvents=128`, `MaxSubscriptions=32`.
- **Semantics:** `Oreo/src/util/ext_local_gesture.rs` is a bounded per-runtime
  FIFO service; `app::local_gesture` feeds it from the central input dispatch
  (`handle_mouse_input_inner` / `handle_cursor_moved_in_game`, after modal,
  pause, layout-edit and input-lock gates, before `ext_ui`, WASM modules and
  stock handling). Observer mode returns `consume == false`, so ext overlay
  hover/click, WASM module hover/`MapClick` capture, chrome/cameo, tactical
  click/selection/move/attack/right-click, minimap, placement/targeting,
  camera pan/edge scroll and band-box are unchanged and never wait for the
  extension. On capture the app cancels pending stock gesture state once via
  the existing owners (`App::release_in_game_pointer_state`,
  `MatchInputState::cancel_pointer_mode`, beacon/ferry/guard-zone disarm,
  `ui_modules::cancel_pointer`, `ext_ui::cancel_pointer`); see
  `app/local_gesture.rs` for the exact list. Terminal `Cancel` is delivered
  on blur/focus loss and the HouseOutcomeWait release (`on_pointer_reset` at
  the two `release_in_game_pointer_state` call sites in `handler.rs`, before
  that stock reset runs), pause/menu/modal
  opening (`enter_in_game_menu_state`, per-pass scope sync), chat edit
  (`open_edit`), layout edit/campaign input lock, replay/watcher/outcome/load
  (the `ext_ui::overlay_active` gate), scenario change/teardown
  (`local_gesture::teardown` beside `ext_ui::teardown`) and runtime unload
  (`unregister_runtime`). `app::local_gesture::sync` runs once per rendered
  pass beside `local_presentation::sync`.
- **Bounded FIFO/coalescing:** 128 events per subscription. `Down`/`Up`/
  `Cancel` are never coalesced. When a queue is full, an incoming `Move`
  whose tail predecessor is a `Move` replaces that tail (newest coordinates/
  timestamp win); a `Move` behind a non-move tail is dropped. An incoming
  `Down`/`Up`/`Cancel` evicts the oldest queued `Move` if any; only a queue
  containing nothing but edge events evicts its oldest edge. Retained events
  stay in order and terminal edges are always enqueued.
- **Out of scope:** wheel, keyboard, touch/pen/IME input, gamepad, multiple
  pointers (desktop mouse only), a per-button capture binding other than the
  most recently pressed held button, and a public input-injection API.
  Gestures are input-only: no simulation state, hash/save/replay or network
  bytes are touched. A click already emitted on the observed `Down` by the
  stock path (for example an ext overlay node or WASM `Click`/`MapClick`) is
  not undone; capture suppresses the pending gesture and every subsequent
  event.
- **Bridge/loader:** `ext-native` `OreoHostApi::new()` leaves all five slots
  `None`; `ext-coreclr-bridge` forwards the engine-built host pointer and only
  needs the regenerated layout. `OreoHostApi` and `OreoLocalGestureEvent`
  generated Rust are reused by `ext_native.rs` via
  `include!("abi_layout_generated.rs")`.
- **Regenerated files:** `Raw/Abi.g.cs`, `ext-native/src/abi_layout_generated.rs`,
  `Oreo/src/sim/abi_layout_generated.rs`, `ext-coreclr-bridge/src/abi_layout_generated.rs`;
  `native-abi.lock.json` updated append-only (50 wire/Rust structs, 200 IDs).

## C8 / GP-B08 append: generic authoritative replicated player commands

- **Appended fields (232 -> 248 bytes):** `OreoHostApi.PlayerCommandSubmit`
  (`delegate* unmanaged[Cdecl]<IntPtr, uint, uint, ulong, ulong, uint,
  OreoPlayerCommandReceipt*, int>`) at offset 232 and
  `OreoHostApi.PlayerCommandPoll` (`delegate* unmanaged[Cdecl]<IntPtr,
  OreoPlayerCommandOutcome*, uint, int>`) at offset 240. Capability bit 5
  (`OreoHostCapabilities.ReplicatedPlayerCommandV1` /
  `OreoAbi.HostCapabilityReplicatedPlayerCommandV1` = 32) is advertised only
  when both callbacks are wired (always on the engine host table).
- **Wire structs:** `OreoPlayerCommandReceipt` 16 bytes (`Sequence` u32@0,
  `Status` i32@4, `Detail` i32@8, `Reserved` u32@12);
  `OreoPlayerCommandOutcome` 24 bytes (`Sequence` u32@0, `Status` i32@4,
  `Detail` i32@8, `ActionId` u32@12, `Frame` u32@16, `Reserved` u32@20).
- **Constants (`OreoPlayerCommand`):** `SchemaVersion=1`, `PayloadBytes=32`,
  `ActionEnterTarget=1`, `ActionMoveToObject=2`, `ActionStop=3`,
  `MaxPendingPerFrameEnd=16`, `MaxOutcomes=64`, `MaxPerOwnerPerMatch=1024`,
  `DedupeWindow=64`, `ReceiptSize=16`, `OutcomeSize=24`, and terminal detail
  codes `DetailNone=0 .. DetailMatchCapReached=13`.
- **Semantics:** the engine-owned versioned stock-command table
  (`Oreo/src/sim/player_commands.rs`, VERA-private opcode `0x38`, 32-byte
  canonical body on the existing `Command::SynchronizedRecord` carrier) maps
  only `EnterTarget` (stock MegaMission `MissionType::Enter` with the target
  entity as destination; the stock boarding/garrison order), `MoveToObject`
  (stock MoveToObject) and `Stop` (stock Stop). Each mapped order is
  re-dispatched through the ordinary receiver (`apply_command_with_overlays`);
  packs cannot register handlers, write raw records, choose a House/source,
  or use `AddPassenger`. Submission is accepted only from the local live
  player's FrameEnd window (engine-derived issuer, source, frame, sequence),
  refuses replay/watcher/observer/input-locked/foreign contexts, and is
  re-authorized per actor on every peer. `Submit` `Ok` with nonzero sequence
  is a **tentative** receipt only; one terminal `Executed` (`status=0`) or
  `Refused` (`status=4`, typed `Detail`) outcome per accepted submission is
  drained from the bounded per-runtime `PlayerCommandPoll` queue. Caps: 16
  pending intents per FrameEnd, 64 outstanding terminal outcomes per runtime
  (reserved at submit; Limit when full), 1024 executed commands per owning
  House per match, per-source monotonic `u32` sequence and 64-wide sliding
  dedupe window. Pending/in-flight/receipt state is local-only; serialized
  cursor + dedupe window + committed counts live in the serde-default
  `player` sub-state of the trailing `ExtensionCommandState`, like D21. No new
  checksum domain is added; executed orders affect existing hashed simulation
  state. See `artifacts/round86/mars/c8/ADR.md` for the full authority/security
  decision record.
- **Bridge/loader:** `ext-native` `OreoHostApi::new()` leaves both new slots
  `None`; `ext-native` and `ext-coreclr-bridge` consume the regenerated layout;
  the CoreCLR bridge forwards the engine-built host pointer. SDK guardian
  reads offsets >= 232 only for a non-null host with `StructSize >= 248`, ABI
  major 1, capability bit 5 and both callbacks non-null.
- **Regenerated files:** `Raw/Abi.g.cs`, `ext-native/src/abi_layout_generated.rs`,
  `Oreo/src/sim/abi_layout_generated.rs`, `ext-coreclr-bridge/src/abi_layout_generated.rs`;
  `native-abi.lock.json` updated append-only (52 structs, 227 IDs).

## Raw isolation (review #12)

- The generated ABI lives in its own assembly **`Oreo.Extensions.Sdk.Raw`**;
  the typed SDK references it and exposes the strongly typed facade as the
  normal surface for mods.
- Raw `ExtensionContext` host methods (`TryGetProperty`, `TrySetProperty`,
  `TryAction`, `TryModify`, `TryGetScenarioSeed`, `TryGetTypeScripts`,
  `TrySubjectExists`, legacy `Random`) are `internal`; only explicit raw
  probe/test samples are listed in `Oreo.Extensions.Sdk/AssemblyInfo.cs`
  `InternalsVisibleTo`.
- Business samples use `MapCell.At`, `House`, `ObjectType`, typed properties
  and verbs. Raw probe samples remain isolated as ABI test harnesses; see
  Round 53 report for remaining raw samples.

## Workflow for adding/changing a cross-ABI field

1. Edit `specs/abi/native-abi.v1.json` (and update `rust_layout`/`rust_codegen`
   if a Rust struct changes).
2. `python tools/abi_gen/abi_gen.py --update-lock` only for reviewed
   append-only additions; never reuse/change an old ID.
3. Regenerate with `python tools/abi_gen/abi_gen.py`.
4. `build-and-test.ps1` (generation diff + append-only lock + builds) and
   `test-engine.ps1 -Full` (Rust runtime tests) must pass.

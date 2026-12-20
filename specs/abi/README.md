# Oreo Native ABI — single source and generated outputs (Round 52/53)

`native-abi.v1.json` is the **only** source of truth for the Rust↔C# native
extension ABI. Do not add hand-written copies of these structs/constants to the
SDK, the Rust engine crates, or samples.

> **Round 61 freeze policy:** ABI 1.x is frozen at the Round 60 144-byte
> `OreoHostApi` baseline; further change is append-only under explicit review.
> See [`abi-1.x-compatibility-matrix.md`](abi-1.x-compatibility-matrix.md) for
> the 104/112/144-byte host matrix, legacy pack behavior and rules for new
> fields.

## Contents of the schema

- `version` / ABI 1.0 metadata and target assembly namespace.
- `enums` (`OreoStatus`), `constants` (`OreoAbi`, `OreoHostCapabilities`,
  `OreoProperty`, `OreoAction`) → 85 numeric IDs.
- `structs`: all 42 C# ABI declarations — 22 wire structs (`[StructLayout]`,
  exact Rust↔C# layout) and 20 managed-only Hook Call views.
- `rust_layout`: for the 20 Rust-present wire structs: Rust field names, sizes,
  offsets and which crates define them (`oreo`, `ext-native`, `bridge`).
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

# Round 60 UI Phase B1 (part 1/2) — append-only ABI + guarded C# SDK bridge

Date: 2026-12-20. Scope: the ABI/generator append, C# SDK guarded transport
facade and headless verification for the real-client extension UI overlay
designed in `artifacts/ui-phaseb-r59/DESIGN.md` §3.2/§3.6. This part is
headless only: no Oreo client was launched, no GPU/audio path was exercised,
and no render/input/lifecycle wiring is claimed. The native mailbox, VUI1
decoder, `ExtUiHost`, host callback bodies and `Oreo/src/sim/ext_native.rs`
wiring are owned by `ui-host-r60`; the real-client probe/R61 integration is
still ahead.

## 1. Result

| Deliverable | State |
|---|---|
| `specs/abi/native-abi.v1.json` append-only extension | done — ABI stays 1.0; HostApi 112 → 144 bytes; `OreoUiScreenInfo` 16 bytes; capability bit 0; 4 new Rust aliases |
| `tools/abi_gen/abi_gen.py` | minimal change: maps the four new C# host fields to the new `rust_aliases` keys |
| Generated `Abi.g.cs`, ext-native / bridge / Oreo `abi_layout_generated.rs` | regenerated; `--check` PASS; append-only lock updated |
| `ext-native/src/lib.rs`, `ext-coreclr-bridge/src/lib.rs` | ext-native `OreoHostApi::new()` sets the four new slots to `None`; size/layout test updated 112 → 144 and 16-byte `OreoUiScreenInfo`; bridge needed no initializer change |
| `Oreo/src/sim/ext_native.rs` initializer | **not edited by this part** (owned by `ui-host-r60`); the exact delta was sent and the file now already wires all four `Some(...)` callbacks + `capabilities: HOST_CAPABILITY_UI_V1` (`= 1`) |
| `extensions/src/Oreo.Extensions.Sdk/UiHost.cs` (new, ~23.7 KB) | guarded `ExtensionContext.Ui` → `ExtensionUi` transport/session facade |
| `Component.cs` / `TypedApi.cs` | unchanged (the partial `ExtensionContext` lives in `UiHost.cs`; no existing API was altered) |
| C# harness `artifacts/ui-abi-r60/csharp-tests` | 452 checks, 0 failed, 0 build warnings (after the Round 61 QA Pump/reset/reentrancy fixes below) |
| Docs/specs | `specs/abi/README.md`, `specs/api/README.md`, `specs/api/oreo-ext-api-v0.json` (host_struct_size 144 + four function entries), `build-and-test.ps1` host_struct_size check 112 → 144 and `Pack.UiOverlay` added to the publish list |
| Sample (`UiOverlayDemo`, `Pack.UiOverlay`, `Pack.CoreClr.UiOverlay`, `manifest.coreclr.ui-overlay.json`) | added after `ui-host-r60` asked this part to own it; 0 warnings, NativeAOT publish succeeds, sample component exercised by the harness against the fake host |

No commits were made; no `cargo clean`; no full engine build or real client
run was performed.

## 2. Exact append-only ABI changes

Schema (`specs/abi/native-abi.v1.json`, SHA-256 `910C32975A8B0215D5878724540603EA8A9AD60F2617FDA6EDA4600436C9D52A`):

- `constants.OreoAbi`: appended `HostCapabilityUiV1` (`ulong`, `1UL`).
- `constants`: new class `OreoHostCapabilities` with `UiV1` (`ulong`, `1UL`).
  Both name capability **bit 0** of `OreoHostApi.Capabilities`; this is the
  first defined host capability bit, so existing bits are unchanged.
- `structs.OreoHostApi` (already `layout: wire`, `unsafe: true`): ABI major/minor
  stay `1`/`0`; the 15 existing fields are byte-for-byte unchanged at offsets
  0/4/8/16/24/32/40/48/56/64/72/80/88/96/104. Appended after `IniValue`:

  | C# field | Rust field | Offset | C# type | Rust alias / type |
  |---|---|---|---|---|
  | `UiSubmit` | `ui_submit` | 112 | `delegate* unmanaged[Cdecl]<IntPtr, byte*, uint, int>` | `UiSubmitFn` / `OreoUiSubmitFn` = `Option<unsafe extern "C" fn(*mut c_void, *const u8, u32) -> i32>` |
  | `UiPollInput` | `ui_poll_input` | 120 | `delegate* unmanaged[Cdecl]<IntPtr, byte*, uint, int>` | `UiPollInputFn` / `OreoUiPollInputFn` = `Option<unsafe extern "C" fn(*mut c_void, *mut u8, u32) -> i32>` |
  | `UiReset` | `ui_reset` | 128 | `delegate* unmanaged[Cdecl]<IntPtr, int>` | `UiResetFn` / `OreoUiResetFn` = `Option<unsafe extern "C" fn(*mut c_void) -> i32>` |
  | `UiScreenInfo` | `ui_screen_info` | 136 | `delegate* unmanaged[Cdecl]<IntPtr, OreoUiScreenInfo*, int>` | `UiScreenInfoFn` / `OreoUiScreenInfoFn` = `Option<unsafe extern "C" fn(*mut c_void, *mut OreoUiScreenInfo) -> i32>` |

- New `structs.OreoUiScreenInfo` (`layout: wire`, 16 bytes, natural alignment):
  `Width`/`width: u32` @0 = match frame/source-pixel viewport width,
  `Height`/`height: u32` @4, `Generation`/`generation: u32` @8 (host-owned
  reset/viewport/match generation), `Flags`/`flags: u32` @12 (bit 0 =
  `Active`). Inactive still returns the current generation with
  `Flags = 0`, `Width = Height = 0`. C# type is public struct
  `OreoUiScreenInfo`; SDK record is `UiScreenInfo(Width, Height, Generation, Flags)`
  with `ActiveFlag = 1u`, `Active`, `IsEmpty`.
- `rust_layout.OreoHostApi.size` 112 → 144 and the four appended field entries;
  new `rust_layout.OreoUiScreenInfo` (size 16, crates ext-native/oreo/bridge).
- `rust_aliases`: appended `ui_submit`, `ui_poll_input`, `ui_reset`,
  `ui_screen_info` (16 aliases total).
- `rust_codegen.derives.OreoUiScreenInfo = ["Default"]`; added
  `OreoUiScreenInfo` to `rust_codegen.core_structs` so the bridge crate (which
  only emits core structs) also defines the type referenced by its public
  `OreoUiScreenInfoFn` alias.
- `native-abi.lock.json`: only two appended IDs —
  `const:OreoAbi.HostCapabilityUiV1 = "1UL"` and
  `const:OreoHostCapabilities.UiV1 = "1UL"`; no existing ID changed or removed.

Generator (`tools/abi_gen/abi_gen.py`): only `alias_for_host_field` gained
`UiSubmit/UiPollInput/UiReset/UiScreenInfo → ui_submit/ui_poll_input/ui_reset/ui_screen_info`.

Generated (SHA-256):
`Abi.g.cs` `F2ADFA53CB63C09E05288D9BDB43416EBE7874A38CB05798B84CD865990AFFED`;
`ext-native/src/abi_layout_generated.rs` `DEB93B76CFE83EAF0C62CAB4BEA1E61E9D180B1832FC1775410DACBD339E26F2`;
`ext-coreclr-bridge/src/abi_layout_generated.rs` `6621065DBAC0CD6197EC40A8F631D98BFC2BDDD002CCD5127C046ED8800B0507`;
`Oreo/src/sim/abi_layout_generated.rs` (gitignored with the Oreo tree)
`F4AD0EC063DB8BD49A01CE25674C0C8817464F9DB4560FD90F82BE6BF9C374A6`.
Counts: 4 constant classes, 85 IDs, 42 C# structs (22 wire + 20 managed-only),
20 Rust-present wire structs, 16 aliases per crate, 350 Rust assertions across
the three crates (ext-native 147, Oreo 147, bridge 56; 46 sizes + 304 offsets).
The generated C# `Verify()` checks HostApi size 144 and offsets 112/120/128/136
plus `OreoUiScreenInfo` size 16 and offsets 0/4/8/12.

## 3. Rust initialization delta (for the record)

`ext-native/src/lib.rs` (done here): `OreoHostApi::new()` now initializes
`ui_submit: None, ui_poll_input: None, ui_reset: None, ui_screen_info: None`;
the size test asserts HostApi 144 / `OreoUiScreenInfo` 16 / default zeroes and
null UI slots. `ext-coreclr-bridge/src/lib.rs` never constructs a HostApi; it
forwards the engine's pointer unchanged and only includes the regenerated
layout. `Oreo/src/sim/ext_native.rs` (owned by `ui-host-r60`) was sent this
exact initializer delta and now has `new_runtime_host_api()` setting all four
`Some(host_ui_*)` slots at offsets 112..136 and
`capabilities: HOST_CAPABILITY_UI_V1` where `HOST_CAPABILITY_UI_V1: u64 = 1`.
No other `OreoHostApi { ... }` initializer exists in non-test source; the
remaining test fixture crates are owned by `build-split-r60`.

## 4. C# SDK guarded bridge (`extensions/src/Oreo.Extensions.Sdk/UiHost.cs`)

Public surface, namespace `Oreo.Extensions`:

- `ExtensionContext.Ui` → cached `ExtensionUi` (non-null even on old hosts).
- `ExtensionUi.IsAvailable`, `Generation`, `IsReady`, `IsResetPending`, `LastStatus`.
- `bool TryGetScreenInfo(out UiScreenInfo)` / `UiScreenInfo GetUiScreenInfo()`.
- `OreoStatus TryUiSubmit(ReadOnlySpan<byte>)` / `void UiSubmit(ReadOnlySpan<byte>)` (throws `UiHostException` unless `Ok`).
- `OreoStatus TryPollUiInput(Span<byte>, out int required)` / `byte[]? PollUiInput()`.
- `OreoStatus TryUiReset()` / `void UiReset()`.
- `bool Pump(Func<UiNode> buildRoot)` — generation-aware session driver for `OnFrame`/hooks.
- `UiScreenInfo(Width, Height, Generation, Flags)` with `ActiveFlag`, `Active`, `IsEmpty`; `UiHostException.Status` carries the classified `OreoStatus`.
- Constants: `MinimumHostStructSize=144`, `UiSubmitOffset=112`, `UiPollInputOffset=120`, `UiResetOffset=128`, `UiScreenInfoOffset=136`, `MaxPolledEventsPerBatch=64`, `MaxEventsFrameBytes=2068`, `MaxEventBatchesPerPump=8`.

Guard (Round 59 F3 pattern), evaluated before reading any byte at offset ≥112:
`_host != null`, `_host->StructSize >= 144`, `(_host->AbiVersion >> 16) == OreoAbi.AbiMajor (1)`,
`(_host->Capabilities & OreoHostCapabilities.UiV1) != 0`, and all four slots
non-null. Legacy reads only touch AbiVersion@0/StructSize@4/Capabilities@8.
On rejection no callback is called: `Try*` answer false/`OreoStatus.Unsupported`,
`TryPollUiInput` sets `required = 0`, throwing methods raise
`UiHostException(Unsupported)` with a message naming the 144-byte/ABI/capability/
slot requirements. ABI minor is not over-restricted (major 1, minor 9 accepted).

Status mapping (`FromHostStatus`): `0→Ok`, `1→InvalidArgument`, `2→NotFound`,
`3→Gone`, `4→Refused`, `5→Unsupported`, `6→Limit`, `7→VersionMismatch`,
`8→Internal`, `9→Disabled`; negative host returns are `-code` (so `-4→Refused`,
`-9→Disabled`, etc.), other values/`int.MinValue` → `Internal`. Guard failure
also reports `Unsupported` but never came from a callback.

Transport contracts:

- `TryUiSubmit`: empty span is rejected locally as `InvalidArgument` without
  calling the host; otherwise the span is pinned for the synchronous
  `UiSubmit(ctx, ptr, len)` call and the classified host status returned.
  Non-empty frames up to any size are passed intact; the host enforces the
  64 KiB/budget bounds (`Limit`). `UiSubmit` throws `UiHostException` on non-Ok.
- `TryPollUiInput(buffer, out required)`: empty span calls with `out = null,
  cap = 0` (valid size query). Non-negative host result is `required`
  (`20 + 32*n`, 0 = empty). If the host follows the contract, a short buffer
  leaves it untouched and does not dequeue; `required` tells the caller how
  much to allocate. Negative results map through `FromHostStatus(-raw)`.
- `PollUiInput()`: queries size (null/0), validates `required` is `20+32*n`
  for `1..64` events (`20..2068`), allocates once and copies in a second call;
  retries up to 3 attempts if the queue grew between query and copy; returns
  the exact bytes (slice if the host reports a smaller valid length), null when
  empty/drained, and throws `UiHostException` with `Unsupported`/classified
  status/`Internal` for bad sizes. Never allocates beyond 2068 bytes from a
  host-reported size.
- `TryUiReset`/`UiReset`: samples the pre-reset generation from `UiScreenInfo`
  (one extra screen call), invokes `UiReset(ctx)`, maps status; on `Ok`
  discards the managed session (`IsReady=false`, `Generation=0`, bridge
  dropped) and arms the generation-wait gate (`IsResetPending=true`). Non-Ok
  queues no reset and leaves the gate/session unchanged.
- `Pump(buildRoot)`: `UiScreenInfo` → if unavailable/inactive returns false
  (`LastStatus` `Unsupported`/`Ok`), dropping readiness and clearing any
  reset-pending gate on deactivation; while `IsResetPending` and the reported
  generation still equals the pre-reset baseline it returns false immediately
  **without rebuilding, polling, resetting or submitting**; once a newer
  generation is reported it clears the gate and proceeds. On first call for a
  generation or any generation change constructs a fresh `UiBridge(buildRoot())`
  (full tree from frame 1/serial 1); drains Events frames via `PollUiInput`
  (up to 8 full batches per Pump; a short batch ends draining) and
  `UiWire.TryDecode` → `UiBridge.Dispatch` (OnClick handlers run now); calls
  `Sync()`; if ops exist encodes VUI1 Submit and calls `TryUiSubmit`. Zero ops
  returns true without submitting. Three failures discard the local bridge,
  call `TryUiReset()` and arm the generation-wait gate, set `LastStatus` to the
  failure and return false: a poll returning `Disabled` (quarantine; `UiReset`
  clears quarantine), a polled frame that is not a decodable VUI1 Events frame
  (`Internal`), and any rejected submit (e.g. `Limit`/`Refused`/`Disabled`).
  The next Pumps return false until the generation advances past the baseline
  sampled immediately before `UiReset` (the render boundary removed the old
  overlay and bumped generation); only then does Pump rebuild from root and
  submit one fresh full tree. This holds even when the failed Submit itself
  already bumped generation for quarantine/overflow: the baseline is the
  post-quarantine/pre-reset generation, so the next boundary's bump is awaited.
  If `TryUiReset` itself is refused/unavailable, no reset is queued and no
  generation wait is armed; the local session is dropped and a later Pump may
  retry. User callback/Sync exceptions propagate (Sync remains transactional).

`Component.cs` and `TypedApi.cs` were left untouched; `ExtensionContext` is
partial already so the new file adds `Ui` and the private guard only.

## 5. Verification evidence (all headless)

| Check | Result | Log |
|---|---|---|
| `python tools/abi_gen/abi_gen.py --check` | PASS — generated C#/Rust match schema; append-only lock OK | console |
| `cargo check --manifest-path ext-native/Cargo.toml --all-targets` | PASS | `artifacts/ui-abi-r60/ext-native-check.log` |
| `cargo check --manifest-path ext-coreclr-bridge/Cargo.toml --all-targets` | PASS | `artifacts/ui-abi-r60/bridge-check.log` |
| `cargo test --manifest-path ext-native/Cargo.toml --lib` | 7 passed, 0 failed (includes 144/16 size test) | `artifacts/ui-abi-r60/ext-native-tests.log` |
| `dotnet build extensions/src/Oreo.Extensions.Sdk/Oreo.Extensions.Sdk.csproj -c Release` | 0 warnings, 0 errors | console |
| `dotnet build artifacts/ui-abi-r60/csharp-tests/UiAbiR60Tests.csproj -c Release` + run | **452 passed, 0 failed**; 0 warnings | `artifacts/ui-abi-r60/harness-build.log`, `harness-run.log` |
| All `extensions/samples/**/*.csproj` Release builds (52 projects, incl. the 3 new UI overlay projects) | 52 OK, 0 failed | `artifacts/ui-abi-r60/samples-build.log` |
| `dotnet publish extensions/samples/Pack.UiOverlay/Pack.UiOverlay.csproj -c Release -r win-x64` | PASS; `OreoPack.UiOverlay.dll` 1,391,104 bytes SHA-256 `38C3E9172F82A9F0587C104109B9C065FF0B0CB966C0204B374FF5C51D965933` | `artifacts/ui-abi-r60/sample-publish-Pack.UiOverlay.log` |
| `Oreo.UiHeadless.exe` regression | 116 passed, 0 failed | `artifacts/ui-abi-r60/ui-headless-run.log` |
| qa-f1 harness (rebuilt against new SDK) | TOTAL PASSED 94, FAILED 0 | `artifacts/ui-abi-r60/regression-qa-f1.log` |
| qa-minor harness (rebuilt) | TOTAL PASSED 98, FAILED 0 | `artifacts/ui-abi-r60/regression-qa-minor.log` |
| object-extension harness (rebuilt) | TOTAL PASSED 305, FAILED 0 | `artifacts/ui-abi-r60/regression-object.log` |

Harness coverage (`artifacts/ui-abi-r60/csharp-tests/Program.cs`, `FakeUiHost.cs`):
generated layout/offsets/capabilities + `OreoRawAbiLayout.Verify()`; null
host/context; 112-byte legacy host whose bytes 112..143 hold real valid
function pointers and bytes 144..159 a 0xA5 canary (all UI callbacks stay
uncalled, canary intact, legacy `Frame` still returns 1234); `StructSize`
boundaries 0/104/111/112/128/143 on an otherwise valid 144-byte host; ABI
majors 0/2/3 with minor bits rejected and major 1 minor 9 accepted; missing
UiV1 capability bit (0, 2, all-but-bit0) rejected; each null slot rejected;
**guard-page test**: old 112-byte host placed at the end of a readable 4 KiB
page with the next page `PAGE_NOACCESS` — all guard probes returned
deterministically with no access violation. Fake callbacks are real
`[UnmanagedCallersOnly(CallConvCdecl)]` entry points recording the Ctx token,
pinned pointer, length and cap. Transport tests cover exact frame bytes/args,
status mapping, empty-frame local rejection, >64 KiB pass-through/Limit,
empty/short/exact/oversized poll buffers, 64-event max batch, queue growth
retry, drain-between-calls, shorter-written slicing, invalid required lengths
(4/21/36/2100), negative statuses, reset mapping. `Pump` tests cover initial
8-op full tree (root Panel serial 1 → title Text serial 2 → Button serial 3
with Clickable/Hoverable/Focusable=1 and rect 18,44,90x24), no-op Sync not
resubmitting, Click → OnClick → single `SetText(title=Toggled)` frame 3, a full
64-event Hover batch followed by a Click batch drained before one Sync,
submit `Limit` rejection discarding state + `UiReset` + rebuild/full tree,
generation change rebuild, inactive/reactivate, explicit reset, malformed
Events → Internal + reset, and degraded `StructSize=112` returning
`Unsupported` without callbacks. The same harness references the real
`UiOverlayDemo` project: `UiOverlayComponent.OnRegister/OnFrame` calls
`ExtensionContext.Ui.Pump(BuildRoot)`; against the fake active host it submits
the 8-op initial tree (panel `(24,72) 248x108`, title `(36,82) 224x18`
"Oreo UI Overlay", interactive/focusable Button `(36,110) 120x30` "Toggle"),
logs one ready transition, emits exactly `SetText(button, Label, "Toggled")`
on Click and back to `"Toggle"` on a second Click, resends the full tree on a
generation change, and on a legacy 112-byte host makes zero UI callback calls
and logs one idle/Unsupported transition.

### Round 61 QA addendum (Pump/mailbox integration blockers)

QA found three blockers between `ExtensionUi.Pump` and the Rust mailbox; all
three are fixed in `UiHost.cs` and covered by the expanded 431-check harness:

1. **Fresh pump polled before submit while `owner=None`.** Rust now returns
   `0` for an allowed, unquarantined token polling before any owner is claimed
   (the C# pump order stays ScreenInfo → poll → first Submit, which claims
   ownership). The fake host now models the mailbox's single-owner rules
   (`EnforceOwner`): fresh active Pump yields call order `screen,poll,submit`,
   the first poll returns 0 without claiming, the non-empty Submit claims
   owner, and the next Pump polls normally and delivers a Click.
2. **Quarantine recovery.** Poll returning `Disabled` (9) after an apply
   failure/queue overflow no longer just returns false (which left the sample
   stuck forever). Pump now calls `TryUiReset()` (owner reset clears
   quarantine), sets `LastStatus=Disabled`, arms the reset gate with baseline
   generation G, and returns false. Pumps before the boundary (still G) are
   no-ops; after the boundary bumps to G+1 the next Pump rebuilds once,
   submits one fresh full tree at frame 1, and the following unchanged Pump
   emits nothing.
3. **Reset-ordering / duplicate Create hazard.** `TryUiReset()` samples the
   generation before queuing `UiReset`; successful resets arm
   `IsResetPending` with that baseline. Pump refuses to rebuild/poll/submit
   while the reported generation equals the baseline and clears the gate on a
   newer generation or observed deactivation. The submit-rejection test makes
   the failed Submit itself bump generation (Limit + quarantine, old bound
   gen1 → gen2): the baseline is sampled as gen2, so a Pump at gen2 still
   waits and only gen3 (after the boundary processed Reset) submits the fresh
   full tree once — no duplicate Create against populated serials. Explicit
   `TryUiReset` also waits for the boundary; deactivation clears the gate.

The new harness sections are
`Round 61 QA: fresh active host polls before submit`,
`Round 61 QA: quarantine poll Disabled(-9)`, `Round 61 QA: submit rejection
reset ordering`, and `Round 61 QA: explicit TryUiReset also waits...`
(36 additional checks; 431 at that point). The previous 395 checks still pass
without expectation changes. `IsResetPending` is a new read-only property; no
other public signature changed.

### Round 61 QA F4 Minor addendum (reentrant reset from `OnClick`)

`UiBridge.Dispatch` invokes `UiNode.OnClick` handlers synchronously inside
`Pump`. If a handler called `UiReset()`/`TryUiReset()`, the successful reset
dropped `_bridge`, and Pump then dereferenced it for `Sync()`/submit → NRE.
Fixed in `UiHost.cs` (SHA-256 `CC8AEEBF41B4AA41B9FAD67CC5EE3E19B6A7845152625CB4CEF34166FFB971CE`;
rebuilt SDK dll `477B4E39…`):

- Pump holds the bound session in a local `bridge` and dispatches through it.
- After every `bridge.Dispatch(ev)` it checks `_resetPending`,
  `ReferenceEquals(_bridge, bridge)` and `_ready`. If a handler reset the
  session, Pump stops immediately: remaining events in the dequeued batch are
  abandoned (the reset invalidated them), no `Sync`/`Submit` is called for the
  dead session, `LastStatus=Ok` (an explicit reset is not a transport error),
  `IsResetPending=true`, and Pump returns false. The same defensive check runs
  just before `Sync`.
- The existing generation-wait gate then applies: Pumps before the boundary
  bump do nothing; after the bump the next Pump rebuilds from root and sends
  one fresh full tree at frame 1. A refused `TryUiReset` inside a handler
  leaves the session bound, so Pump continues normally and Syncs/submits the
  handler's mutations.

Harness sections (`Round 61 F4: ...`, +21 checks, total **452**):

- `TryUiReset` inside OnClick with a 2-Click Events batch: no exception, Pump
  returns false, only the first Click ran (`clicks==1`), one `UiReset` queued,
  `SubmitCalls` unchanged (no stale diff), pending gate armed; pre-boundary
  Pump no-ops; gen2 Pump rebuilds once and submits the fresh 3-node tree at
  frame 1; next unchanged Pump emits nothing.
- `UiReset()` throwing wrapper inside OnClick: returns normally on Ok, no
  exception/NRE, no stale Submit, pending gate, gen2 recovery once.
- Refused `TryUiReset()` inside OnClick (`ResetStatus=4`): handler returns
  Refused, gate not armed, session stays ready, handler's
  `button.Text="AfterRefusedReset"` is Sync'd/submitted as one SetText.

Re-verified after the fix: qa-f1 94/94, qa-minor 98/98, object 305/305,
UiHeadless 116/116; no ABI/schema/cargo/real-client changes this turn.

Note: the harness is a fake-host/unit harness. It does not prove the real
Rust `ExtUiHost`/mailbox/GPU overlay; that evidence belongs to `ui-host-r60`
and the later real-client integration. No audio or GUI was started here.

## 6. Sample (`extensions/samples/UiOverlayDemo`, `Pack.UiOverlay`, `Pack.CoreClr.UiOverlay`)

Added after coordinating with `ui-host-r60` (they asked this part to own the
sample while they finish the Rust host tests):

- `UiOverlayDemo/UiOverlayComponent.cs`: `[OreoExtension(Id = "demo.ui.overlay",
  Version = "1.0.0", Schema = 1)]`, `[OreoHookBinding(OreoAbi.HookFrameEnd)]`,
  `[OreoGlobal(OreoAbi.HookFrameEnd)]`; no `[SaveField]`, no world access, no
  simulation mutation. `OnFrame` calls `context.Ui.Pump(BuildRoot)`; a single
  transition log line `[UI-OVERLAY] pump=ready status=0 generation=N` (or
  `pump=idle status=5 generation=0` on an old host) is emitted only when
  ready/status changes. The root Panel `overlay.panel` is at frame pixels
  `(24, 72) 248x108`; title Text `overlay.title` at `(36, 82) 224x18`
  "Oreo UI Overlay"; Button `overlay.toggle` at `(36, 110) 120x30` "Toggle"
  with `Interactive=true, Focusable=true`; `OnClick` flips its own label
  between "Toggle" and "Toggled" (same transition as the Phase A fixture).
- `Pack.UiOverlay`: NativeAOT pack, assembly `OreoPack.UiOverlay`, same
  registration pattern as `Pack.Round47`/`Pack.ClientProbe`. NativeAOT
  publish verified (see evidence table). Added to the `build-and-test.ps1`
  publish list next to `Pack.ClientProbe`.
- `Pack.CoreClr.UiOverlay` + `OreoPack.CoreClr.UiOverlay.runtimeconfig.json`:
  managed CoreCLR variant for bridge-based headless tests;
  `extensions/samples/manifest.coreclr.ui-overlay.json` points at it (same
  shape as `manifest.coreclr.round47.json`).
- `Pack.UiOverlay/README.md` documents the opt-in real-client layout:
  `<workdir>/Mods/UiOverlay/extensions/{manifest.json, OreoPack.UiOverlay.dll}`
  with `components: [{schema:1,id:"demo.ui.overlay",version:"1.0.0"}]` and the
  published DLL's SHA-256. The pack is not auto-loaded without that manifest;
  a real-client launch/probe remains R61/`ui-host` work and was not run here.

## 7. Remaining / handoff

1. `ui-host-r60`: finish/verify Oreo-side `ExtUiHost`, mailbox and host
   callbacks against the regenerated layout (their `ext_native.rs` initializer
   already matches); run their Rust tests/root build.
2. `ui-host-r60`: wire the published `OreoPack.UiOverlay.dll` +
   `Mods/UiOverlay/extensions/manifest.json` (SHA-256 above) when running the
   headless host tests or the later real-client probe. The sample's public
   geometry constants/README give the click target: Button `(36,110) 120x30`
   in frame pixels, title `(36,82) 224x18`, panel `(24,72) 248x108`.
3. R61 real-client wiring (render/input/lifecycle/redraw gate/probe) is out of
   scope for this part.
4. `build-and-test.ps1` now requires API schema `host_struct_size == 144`; the
   script was not executed end-to-end here (it builds/publishes all packs),
   only the edited check and `abi_gen --check` were verified.

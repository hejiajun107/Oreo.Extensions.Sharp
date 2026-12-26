# Mars prerequisite closed-loop status (2026-12-26)

Read-only Mars repo untouched (`I:\Oreo.Extensions.Mars`); no per-feature
`Mars*` engine hooks added. Full evidence: `artifacts/round86/mars/**`
(reports `loop0/REPORT.md`, `c7/REPORT.md`, `PRIMITIVES-AUDIT.md`).

## Closed / real muted evidence

### LOOP-0 — package-only authoring loop, config-driven read-only HUD (GREEN)
- Local packages built from current sources (`tools/local_pack/build-local-packages.ps1`):
  - Final repack after `3f3cdc6`: `Oreo.Extensions.Sdk.0.1.0-preview.3.nupkg`
    (3,391,983 B, sha `a3c3ea20…`) contains Sdk + Raw + **Bindings** plus the
    C1 epoch, C7 query, C2/C3/C4, C5, C6 and C8 generic APIs; analyzer-only
    `Oreo.Extensions.Generators.0.1.0-preview.3.nupkg` (54,104 B,
    `64e54622…`). The LOOP-0 muted evidence below was collected on the
    earlier b697d60 package (3,368,121 B / `4951f3ea…`, Generators 54,009 B /
    `f000b65a…`); it was not rerun after adding C1/C7.
- Clean local-only-cache external source (no ProjectReferences/private paths)
  restores from preview.3 packages and builds **0 warnings/0 errors**; AOT and
  CoreCLR packs publish. Native `OreoPack.LoopHud.dll` `b18053d5…`; CoreCLR
  `db2bcebb…` (bridge039).
- **16/16 muted runs exit0/audio0/clean unload**, covering debug3 `3ad66b7c…`
  and release3 `49c2344a…` × NativeAOT/CoreCLR × default/override/invalid+
  empty/Enabled=no. Same pack binary; normalized `[LOOP0]` markers diff0 per
  case. Config final-merged `[Oreo.Extensions.LoopHud.StatusHud]`:
  default Title="LoopHud Status"/panel(24,72,460,150); override changes
  title/panel; invalid/empty reports `config-rejected` with no HUD; disabled
  reports active0.
- Live HUD `Ui.Pump` ready generation1 nodes6; reads real values via
  `using Oreo.Extensions;` only incl. FullSurface `Techno.HealthCurrent=300`,
  `IsAlive=true`, raw `TechnoAmmoCurrent/Max=-1`, `ObjectType.AbsorbsPassengers=false`,
  `World.ParityDigest` changing; deliberately invalid read throws and is
  displayed/logged as exception, never fake zero. Author edit proof: changing
  only `DefaultTitle` rebuilds all packs and muted run emits edited title.
- Limits: no independent pixel/screenshot capture (pack markers + accepted
  Ui.Pump only); one fixture/subset of accessors; no epoch/hot-reload; Mars
  `[Mars.UI.*]` still needs pack-side adapter mapping; no LOOP-0.5 write/action
  proof; AOT publish uses machine's existing ILCompiler packs cache.

### C7 — read-only passenger/capacity/CanEnter relation (GREEN for empty-carrier slice)
- New `MarsPrereqProbe`/`Pack.MarsPrereqProbe` (only `using Oreo.Extensions;`,
  pack sha `1156f444…`) muted debug3+release3: **1123 markers each, 1057
  Value reads, 0 exceptions**, normalized diff0, exit0/audio0/clean.
- `World.Global().CanEnterTransport(passenger,transport)`: **169 ordered real
  pairs all Value** → 12 true /157 false; true pairs only house-0
  E1/E1/E2 → FV/HTK/SHAD/BFRT carriers; MTNK(Passengers=0) false both ways;
  Neutral E1 rejected; 8 invalid-ID controls Value false no exception.
- Type facts: FV passengers1/sizeLimit1; HTK/SHAD/BFRT 5/2; others0/0.
  Cargo views: carriers Capacity/Count/TotalSize/IsEmpty e.g. FV1/0/0/true,
  HTK/SHAD/BFRT5/0/0/true, empty stable list; non-carriers HasValue=false;
  primary `PassengerCapacity/TransportSpaceLeft/PassengerCount/SizeLimit/
  GetPassengers` agree with FullSurface and `World.EntityStoreGet(id).PassengerRole`.
  `CanAccept`: FV true for0/1 false2; 5-seat carriers true0/1/2.
- Remaining C7: loaded/non-empty roster states (`Count>0`, passenger IDs,
  InsideTransport/OpenTransport active, spaceLeft<capacity) not exercised;
  typed C1/ART not here; C7 reasons/status-rich rejection and authoritative
  boarding command are C8 separate.

### C1 — generic feature-config epoch/revalidation (SDK GREEN; Mars adapter remains in Mars)
- New generic SDK API `OreoFeatureConfigEpoch` / `OreoFeatureConfigSnapshot` /
  `OreoFeatureConfigCache<T>` / `OreoFeatureConfigChangeKind`; pull-based
  process-wide generation increments on initialized/reinitialized/
  ScenarioChanged/ScenarioRestored/Invalidated/Shutdown. Missing/Empty/Value,
  explicit-empty persistence and raw feature reads unchanged.
- Minimal generic generator wiring in `OreoExtensionGenerator`: all component
  packs (not only `hasTypeExtensions`) receive runtime init/reinit/shutdown
  and scenario-epoch calls; no engine/ABI/Raw/INI code changed.
- Verification: `FeatureConfigEpochTests` **53/53** via real generated CoreCLR
  runtime + fake host (multi-epoch/restore/reinit/shutdown/zero epoch/cache
  concurrency/exceptions); fast-csharp FeatureEpoch3/3; real muted NativeAOT
  debug3/release3 pack sha `4cbefd93…`: override/default/invalid/empty 60
  markers each, exit0/audio0/clean, debug/release normalized diff0. New guide:
  `docs/feature-config-revalidation.md`.
- Remaining C1: Mars-side `IMarsIniSource` adapter mapping `Mars.UI.*` →
  `Oreo.Extensions.Mars.UI.*` belongs in Mars repo; real in-engine rematch/save
  restore multi-epoch is harness-proven only; no hot reload of loaded rules
  (explicit `Invalidate()` only); old prebuilt packs keep generation0 until
  rebuilt; local preview.3 packages need repack before package-only consumers
  use this new API.

### C7 — production generic ReadQuery bridge (SDK GREEN; real muted debug/release)
- New `HostReadQueryBridge` exposed as `ExtensionContext.ReadQueryHost`:
  production `IReadQueryHost` evaluating `CanEnter` through existing generic
  Custom full-surface route (two `World.EntityStoreContains` checks + relation
  `World.CanEnterTransport`); no new ABI/exe rebuild/Rust edit.
- Generic emitted member `Techno.CanEnter(Techno transport)` →
  `CanEnterOpResult`: `Ok`+`Value=true/false` for live subjects;
  `InvalidArgument` for zero/unbound/foreign/nonexistent handles (detail
  distinguishes handle role); `Unavailable` for released/closed/host failures;
  never collapses invalid into `Ok(false)`. New generated
  `ReadQueryOperations.g.cs` (total outputs95).
- Verification: `QueryProbe` only `using Oreo.Extensions;` pack sha
  `72871227…`, muted debug3/release3 **201 markers each,169/169 real pairs Ok**
  (12 true/157 false),9 invalid nonzero+2 direct-zero `InvalidArgument`,0
  exceptions, normalized parity diff0; DomainHandleApiTests119/119,
  OpsOaHarness91/91, PrimaryHandleCompileProbe28/28, Python82/82,
  `--check`95 files OK.
- Remaining C7: engine/OperationStatus has no `Gone`; never-existed and
  destroyed both `InvalidArgument`; no per-pair refusal reasons yet; probe
  fixture empty-carrier only; CoreCLR not run for this slice.

### C2/C3 — generic local selection read/observe + authorized local mutation (GREEN debug dual-backend slice)
- Generic engine/SDK primitive (Oreo `84bf47a`, public `3252799`); no Mars names.
  New `LocalSelection.cs`: ordered snapshot of stable subject IDs with
  revision/epoch/pending/committed flags, poll-based change coalescing, and
  authorized generic operations Replace/Add/Remove/Clear returning
  accepted/receipt + terminal outcomes (Applied/Refused with reason:
  NotAuthorized/InvalidArgument/Inactive/Replay/Watcher/InputLocked/NoLocalPlayer/
  QueueLimit/Limit/NoChange etc).
- Append-only ABI: `OreoHostApi` 152→176 with
  `LocalSelectionRead@152`, `LocalSelectionApply@160`, `LocalSelectionOutcomes@168`,
  capability bit2 `LocalSelectionV1=4`; schema/lock/Raw/abi_layout regenerated,
  `abi_gen --check` OK. Engine `ext_local_selection` mailbox + app
  `local_selection` pump calls existing `apply_selection_mutation` under ordinary
  voice policy; local-only (never network), reuses app selection order and
  terminal teardown; no second selection store, no sim/network changes.
- Verification: LocalSelectionTests **67/67**; FeatureConfigEpoch53/53,
  OpsOaHarness91/91 regressions pass; Rust mailbox tests3/3; clean labeled
  debug exe `target/owned-worktrees/f377…/debug/vera20k.exe` (sha `c95e52db…`
  mtime12:04:00) + `SelectionDemo` pack released via NativeAOT and CoreCLR
  (pack sha `464a0835…` CoreCLR): muted debug both backends **32 markers each**,
  exit0/audio0/clean unload, normalized parity diff0 (only volatile frame
  ordinals 4/5 and22/23 normalized). Real behavior: initial Inactive→Committed
  rev1; Replace[166,16c,16d] accepted seq1→Pending [16d,16c,166]→Committed rev3;
  Add[167]→[167,16d,16c,166]; Remove[16c]→[167,16d,166]; Clear→empty; invalid
  Replace[0] Refused InvalidArgument; neutral foreign Add[16f] Accepted→Applied
  NoChange (stock admission refused), membership unchanged.
- Release parity also green: clean release exe
  `Oreo/.git/owned-builds/artifacts/r86-c2c3-release/0/vera20k.exe` sha
  `1b3a6c88…` (built13m57s) muted NativeAOT + CoreCLR release runs each32
  markers, normalized parity diff0 vs each other; release AOT vs CoreCLR and
  debug AOT/CoreCLR all consistent. Remaining C2/C3: Mars UI still not wired to
  this API; local selection can raise local sim Selected effects (documented,
  not pure presentation); order is native front-insert; tests fixture only;
  no observer/replay matrices proven. Report
  `artifacts/round86/mars/c2c3/REPORT.md`.

### C4 — managed overlay generic local pictures (PARTIAL GREEN: PNG/WebP pipeline, no real GPU pixels yet)
- Additive VUI1 wire: `UiNodeKind.Image` materialized, `UiProp.Art=12`,
  SourceX/Y/Width/Height=13..16, Tint=17 packed RGBA, `ImageStatus` event kind17;
  non-image frames remain byte-identical (UiHeadless116/116, goldens unchanged).
- SDK `UiImage.cs` (+`UiNode.Image/SourceRect/Tint`, status invalid/pending/
  missing/failed/limit/ready, FNV name hash) and `UiBridge` create/diff/status
  events. Engine `ExtUiImages` cache over existing `UiPictures` (local-only
  PNG/APNG/WebP; name validation; per-epoch clear/teardown; device-loss retry);
  `HudPaint` picture_size/picture_alpha; `draw_ext_ui` maps `Material::Sheet` to
  host picture sheet. No ext_native/OreoHostApi/ABI edits.
- Verification: Rust `cargo test app::ext_ui::` **26/26**; Rust builds/check OK;
  SDK build0warn; new `UiImageDemo` **123/123** checks; UiHeadless116/116;
  UiOverlayDemo/Pack.CoreClr.UiOverlay build clean.
- Honest limits: **no real GPU frame/screenshot/muted real-client picture run
  yet**; evidence is CPU real Gui/HudPaint draw-list rect/UV/tint/alpha/run and
  compiling GPU loader/draw branch; draw_ext_ui sheet texture binding not
  executed. Only local PNG/APNG/WebP (no PCX/SHP/palette/cameo yet); stretch to
  rect only, no nine-slice/atlas controls; no animation clock; no generic
  asset resolver/opaque asset handles yet. Report
  `artifacts/round86/mars/c4/REPORT.md`.

### C5 — generic local presentation contribution + bounded redraw (GREEN muted debug AOT slice)
- Oreo `562d2df` + public `170214b`; no Mars names. New
  `ext_local_presentation` bounded mailbox (per-runtime subject → RGB +
  signed int32 milli intensity + hidden; merged across runtimes; generation/
  epoch/scope; prune/dead-subject cleanup; unload/teardown).
- App pump merges managed contributions into existing `LocalLook`/
  `custom_tint` path (preserving WASM module tint/model_frame); hidden-only
  and additive tint fold exact (module red 0.5 + managed green 750m →
  0xFFE0C850 etc); `StillFrame::Battlefield.local_presentation` generation token
  drives bounded redraw on pulse changes while simulation stays still.
- Append-only ABI: `OreoHostApi 176→192`, `LocalPresentationApply@176`,
  `LocalPresentationRead@184`, capability bit3; schema/lock/Raw/Rust regen,
  `abi_gen --check` OK (49 structs/183 ids).
- SDK `LocalPresentation.cs` typed API: set per-subject RGB + signed milli
  intensity + hidden, per-runtime source merge, readback generation/epoch/
  active/count, clear; fake-host `LocalPresentationTests` **123/123** pass;
  SDK build0warn.
- Verification: standalone Rust mailbox unit **7/7**; targeted real-crate app
  tests **5/5** (tint fold, frame merge preserves WASM model_frame, redraw
  gate None→Some1 draws→stands→Some2 draws→None once→stands, local_presentation
  2); ext-native7/7, ext-coreclr-bridge check OK. Muted NativeAOT debug
  `LocalPresentationDemo` pack sha `ecb93674…`, rebuilt debug exe
  `7d1cbe07…`: **15 `[LOCAL-PRES]` markers**, exit0/audio0/clean unload;
  intensities300/700/1100/700/300/700 Accepted generations1→2→3→4→5→6, each
  readback generation=N epoch1 active=true count4; frame140 clear Accepted
  generation7 then count0 through180.
- Limits: **trace/state proof only, no GPU pixel readback**, no two-viewer
  test; CoreCLR pack built but not muted-run; release not built;
  draw-class coverage inherited from existing custom_tint/LocalLook.hidden
  (not extended to Anim/public voxel); managed supports RGB + signed intensity
  milli + hidden only (no model_frame); local-only by construction/diff, no
  explicit sim hash/save/replay assertion. Exe build wrapper reported source-
  changed warning because lead fixed C4's test-only `.unwrap()` in
  `ext_ui_wire.rs:1224` after build started; binary produced and probe ran,
  source frozen afterwards. Report `artifacts/round86/mars/c5/REPORT.md`.

### C6 — generic local pointer gesture stream + capture/passthrough (GREEN debug NativeAOT muted slice)
- Oreo `4366068` + public `9e2fa00`; no Mars names. New
  `ext_local_gesture` bounded 128-event per-subscription FIFO and
  `app/local_gesture` central input pump: observers receive ordered
  Down/Move/Up/Cancel with button/modifiers/coords/monotonic-microsecond/frame/
  pointer/subscription token; observer mode returns false so existing
  ext_ui/WASM/chrome/tactical/minimap/camera input is unchanged; explicit
  TryCapture/Release, auto-release on captured Up/Cancel, observers terminated
  with Cancel, capture performs one-shot stock cancel and suppresses remainder.
  Terminal Cancel on blur/HouseOutcomeWait/menu/modal/chat/scope loss/teardown/
  unload; `-SPAWN`-only synthetic pointer probe driver.
- Append-only ABI: `OreoHostApi 192→232`, LocalGestureSubscribe@192/
  Unsubscribe@200/Poll@208/TryCapture@216/Release@224, 48-byte
  `OreoLocalGestureEvent`, capability bit4=16; schema/lock/abi_gen/
  Raw/ext-native/bridge/Oreo generated updated; `abi_gen --check` OK
  (50 structs/200 ids).
- SDK `LocalGestures.cs`: `ExtensionContext.LocalGestures` subscription +
  poll loop, typed `GestureEvent`/`GestureCapture`/button/modifiers/event kind;
  guards `StructSize>=232`/bit4/5 callbacks so legacy hosts never read past191.
  Fake-host `LocalGestureTests` **237/237** pass, 0 warnings; SDK0warn.
- Verification: Rust mailbox unit **19/19**; ext-native7/7; bridge check OK;
  final cargo check exit0 (3m01). Debug engine build finished35m46 (wrapper
  exit2 only because a doc comment was edited mid-build; final clean check
  passed). Muted NativeAOT debug `LocalGestureDemo` pack sha `fc41906d…` on
  exe sha `7e5acecf…`: exit0/audio0/hiddenSpawn0/clean unload, **24 markers**
  run-20261226-144024: observer hover/Down/Move delivered uncaptured;
  capture status Ok at frame35, stock cancel logged once; captured moves
  x228/240 consumed=true captured=true; captured Up consumed=true; subsequent
  short click Down/Up delivered observer uncaptured.
- Limits: synthetic probe covers left long-press + short click only; right/
  middle/modifiers/Release/Cancel lifecycle covered by Rust/SDK unit tests and
  hooks, not all real-client/OS hardware parity; capture cannot recall a click
  already emitted on Down by ext_ui/WASM; desktop mouse only; planning-mode
  drag not separately reset; no release/CoreCLR muted run; no sim-hash/LAN
  test. Report `artifacts/round86/mars/c6/REPORT.md`.

### C4 remaining — generic PCX/SHP/CAMEO local assets + real GPU pixel proof (FUNCTIONAL SLICE GREEN)
- Oreo `7ac5566` + public `3f3cdc6`. Reuses existing PCX/SHP decoders/palette/
  cameo atlas through a generic local image path; no Mars-specific camera/
  cameo/nine-slice APIs. `UiImage` grammar accepts `.pcx`/`.shp` with optional
  `#frame=N&pal=NAME.pal` (defaults frame0 / CAMEO.PAL); `ImageInfo` event kind18
  reports decoded dims/frames; `Unsupported=6` for unsupported formats (e.g.
  VXL); missing assets remain Missing. Local PNG/APNG/WebP still through
  UiPictures; PCX/SHP decoded into the same atlas/picture sheet path.
- Real muted debug exe `ed78e3d8…` (combined C4+C8 build, 146,126,336B,
  16:53:34) with NativeAOT pack `d5161a37…` (1,507,840B) and CoreCLR pack
  `0da6989a…`: both exit0/audio0/clean unload, each wrote 3×2560×1440 P6 PPM
  (all six identical sha `f093fafc…`). Both backends: **22 Ready labels**:
  probe.png+tint, **12/12 retail PCX**, **8/8 retail SHP** (frames/palettes
  incl pips2 19f, place38f, bombcurs13f); probe.vxl Unsupported6;
  missing_probe Missing2; semantic transitions identical AOT/CoreCLR.
- Independent Python PCX/SHP/PAL oracle: per capture PNG quadrants/tint exact;
  PCX+SHP opaque **104,947/104,947 exact**, transparent/background
  **67,085/67,085 exact**, zero mismatches → six captures
  **629,682 opaque +402,510 transparency checks exact**. Oracle also matches
  engine-selected retail copies (uparrowp/dnarrowp copy1 etc); visuals under
  `artifacts/round86/mars/c4/r2-evidence/`.
- Tests: Rust `app::ext_ui::` **27/27**, `render::ui_pictures::` **12/12**;
  SDK UiImageDemo **171/171**, UiHeadless116/116; check/build warnings only,
  no errors. Report `artifacts/round86/mars/c4/REPORT.md`.
- Remaining non-blocking gaps: still pictures only (first/selected frame; no
  SHP/APNG animation clock); nearest non-uniform stretch, no aspect-fit/
  tiling/nine-slice; real PCX candidates all 8-bit indexed (direct 3-plane RGB
  branch compiled not live-exercised); 8 retail SHP shapes tested, no claim
  for every SHP variant/house remap; failed/invalid/limit/atlas-full/bad-palette
  GPU-free only; GPU tint proof covers PNG only; no standalone decoder unit
  tests (proof is real muted pixel-exact runs).

### C8 — generic authoritative replicated player command channel (REAL TRUSTED SLICE GREEN; limits below)
- Oreo `7ac5566` + public `3f3cdc6`; ADR `artifacts/round86/mars/c8/ADR.md`.
  Engine-owned versioned stock-command table on VERA-private opcode `0x38`
  (32B canonical body) over existing `Command::SynchronizedRecord` carrier:
  `EnterTarget=1` (byte-identical stock MegaMission MissionType::Enter/dest
  Entity used by stock boarding order), `MoveToObject=2`, `Stop=3`; all
  re-dispatched through existing stock `apply_command_with_overlays` so stock
  admission/effects own gameplay; no arbitrary pack handlers, no WASM
  AddPassenger, no new checksum domain (same D21 policy).
- Authority/limits: issuer bound to local owner/control in handler (non-
  lockstep too); Enter prechecks `can_enter_transport`; replay/watcher/observer/
  input-lock refused via D21 preflight; bounded per-call/caps/pending16/
  outcomes64/owner cap1024/dedupe window64; sequence/epoch; tentative receipt
  then terminal Executed only on stock handler Ok, else Refused deterministic
  reason; state serde-default tail; drain failures terminal.
- Append-only ABI: `OreoHostApi 248`, `PlayerCommandSubmit@232`,
  `PlayerCommandPoll@240`, cap bit5=32, 16B receipt +24B terminal outcome;
  schema/lock/Raw/abi_gen/ext-native/bridge/Oreo regenerated; `abi_gen --check`
  OK (52 structs/227 ids). SDK `PlayerCommands.cs` typed API + receipts/
  outcomes/refusal reasons (`TargetNotEnterable`, `TargetNotFound`,
  `ActorNotFound`, `ActorNotControlled`, …); fake-host tests **105/105**.
- Verification: C8 focused Rust tests **11/11** (7 sim::player_commands +
  4 ext_native), fresh `cargo check -p vera20k-core --lib` exit0. Debug exe
  `ed78e3d8…` + NativeAOT pack `0da59cf6…` (8 acceptance muted runs) and
  CoreCLR pack `f282b3e7…` (4 parity runs): all exit0/audio0/hidden0/clean
  unload. NativeAOT: EnterTarget executed seq1→mission Guard→Enter at frame60;
  MoveToObject executed seq1→mission Move at frames62/63; Stop executed seq1
  (idle Guard unchanged); invalid self → sync InvalidArgument no outcome;
  non-enterable → accepted then Refused TargetNotEnterable; target missing→
  TargetNotFound; actor missing→ActorNotFound; foreign neutral E1 Enter+Stop→
  Refused ActorNotControlled, no effect. CoreCLR normalized marker parity
  with NativeAOT: enter17/17, move17/17, stop9/9, foreign17/17.
- Honest remaining C8 gaps: dedupe/caps/owner cap/admission failures only
  Rust-unit (demo cannot flood/replay); **no LAN/relay/replay/full save-load
  round-trip or in-process two-world test**; Stop visible cancellation
  unproven (Mission stayed Enter/Move through frame63); TargetReference stayed0,
  no passenger-roster/boarding-arrival observation; after-receipt snapshot not
  tentative-only; live refusal coverage partial (codes6/5/3/4, invalid self);
  schema/flags/unknown-action/outside-window/poll/null-ctx/cap/drop cases
  unit-only; dead/limbo Enter targets map TargetNotFound. Report
  `artifacts/round86/mars/c8/REPORT.md`.

## Not yet closed (general primitives, no Mars-specific hooks)

- **C1 Mars integration**: generic epoch/revalidation is SDK-green; the
  Mars-side `IMarsIniSource` adapter and feature wiring remain in Mars itself.
- **C2/C3** follow-ups: Mars UI integration; observer/replay/input-locked real
  matrix; per-subject admission refusal status refinement.
- **C4** follow-ups: optional SHP/APNG animation clock, aspect-fit/tiling/
  nine-slice primitive, more SHP/house-remap variants, GPU-free decoder tests.
- **C6** follow-ups: real-client/OS matrix (right/middle/modifiers/release/
  cancel), release/CoreCLR muted parity, planning-mode drag reset; synthetic
  debug NativeAOT probe passed.
- **C8** follow-ups: LAN/relay/replay/full save-load two-world verification,
  visible Stop/cancellation and passenger-roster/boarding-arrival readback,
  broader real-client refusal matrix; generic trusted local replicated slice
  EnterTarget/MoveToObject/Stop is landed and muted AOT/CoreCLR parity proven.
- Mars repo still not wired/published to NuGet; no nuget.org action taken.

The complete dependency-ordered engineering audit (APIs/files/risks/M0–M8) is
in `artifacts/round86/mars/PRIMITIVES-AUDIT.md`. Mars three features remain
NOT usable end-to-end; this closes the authoring-package loop, C1 generic
epoch/revalidation, C7 read/query slices, C2/C3 four-way dual-backend selection
slice, C4 PNG/WebP overlay pipeline slice and C5 debug muted local
presentation/redraw slice, C6 debug muted pointer gesture/capture slice,
C4 PCX/SHP/CAMEO pixel-exact local asset slice, and C8 trusted stock-command
EnterTarget/MoveToObject/Stop slice — not Mars product parity or G15.

# RFC 0002 day-2 progress — 2026-12-24 evening swarm

This is a checkpoint of the second implementation window (started 18:00 +08).
It follows the user's updated RFC 0002 direction (**R26/G12
extensibility-first**): the priorities are a canonical cross-language provider
and batch path, generic operation/hook runtime boundaries, generic
config/extension state, and an explicit general-primitives backlog. Scoped
AttachEffect/Mars evidence remains pressure-test evidence, not an exit
criterion for full product UI parity.

Baseline entering the window: Public `95ff5af` (single-provider/lifecycle fix
`60edc30`), Oreo `08a8a64`, candidates debug `89026bbd…`, release `9b8424ef…`,
bridge `521e6f93…`.

## Landed and independently rechecked

### Generic typed config (pack-owned)
- `8d6218d`: SDK preview attributes `[OreoFeatureIni]` / `[OreoFeatureIniKey]`
  and standalone `FeatureConfigGenerator` emit pack-local typed schema/key/
  `Bind` members over the existing `FeatureIniSchema`; diagnostics OREO014–017;
  no platform per-mod class. Positive/negative producer-consumer builds;
  parity with handwritten `AttachEffectConfig` **408/408** checks.
- `1990650`: typed C1 lists (`StringList`, `IntList`, `EnumList`) with a
  deterministic quoted/comma grammar, per-element ranges, caps, explicit-Empty
  policies and defensive defaults; attributes/generator support
  `string[]`/`int[]`/enum lists with compile-time diagnostics. Independence:
  SDK build 0 warnings, **556/556** list-harness checks, scalar parity
  **408/408** unchanged.

### Canonical cross-language provider + batch (foundation and ABI slice)
- `a311482` (S0, safe non-ABI foundation): generator emits numeric wire
  vocabulary (`ReadSourceFamily`, `ReadConversion`, `ReadValueKind`, target/
  field descriptors) and an additive generated `ReadModelBatch.g.cs` with
  `IBatchReadModelPort.ReadBatch`, `FakeBatchReadModelPort`, separate
  `ReadModelBatchRuntime.BatchPort` slot, and public one-call point-in-time
  `ReadModelBatch.Read*` APIs for all 13 models. Exact request counts per
  record (Techno 32, ObjectType 10, Weapon 12, Warhead 12, Projectile 16,
  Anim 16, MapCell 21, Art 6, House 1, Transport 5, PassengerRoster 3+128=131,
  SuperWeapon/ConfigSection 0 deferred), `MaxRequestsPerCall=4096` chunking,
  missing port → `HostUnavailable` with zero callbacks. Existing generated
  files, `IReadModelPort`, canonical handles and live bridge were unchanged.
  Independence: generator check 46 files OK, **40/40** Python tests, batch
  harness **103/103**, lifecycle harness **194/194**, hooks **126/126**,
  Bindings/SDK 0 warnings.
- **S1/S2 in progress under explicit user approval** (`ask_user_question`
  answer: approve generic ABI append + Rust host bridge): append one generic
  tail `OreoHostApi.ReadModel` callback (StructSize 144→152, ABI 1.0 prefix
  unchanged, capability `ReadModelV1=2`), request/result C structs and closed
  enums; new extension-layer crate `extensions/readmodel-host` (wire decode,
  batching, FFI glue only; semantic reads stay in the real public-API
  `OreoPort`); generic seam in Oreo `ext_native` with no per-field logic;
  ext-coreclr bridge/whole ABI layouts regenerated. The live C# cutover
  (replacing legacy `HostReadModelPort` routing with a single batch port) is
  **not yet landed/verified** at this checkpoint; until it is, `ReadModelBatch`
  on live hosts returns `HostUnavailable` and C# numeric families remain
  legacy-Unsupported. Do not cite S0/S1 as a live canonical provider yet.

### Generic operation runtime boundary (O-A pilot)
- `ac10266`: OperationModel appends `SetMission` (raw action 1009) and
  `SetOwner` (raw 1017) with declarative `@mechanism DirectHostAction` /
  `@rawAction` / operand encodings; generator emits typed proxies, requests,
  receipts, results, guards and reusable codecs. A single generic handwritten
  `HostDirectActionBridge.Enqueue(DirectHostActionInvocation)` over existing
  `ExtensionContext.TryAction`/Host.Action is the only transport; no per-op
  SDK methods; original 16 operation bridges untouched. Independence:
  generator check OK, **43/43** Python tests, `OpsOaHarness` **61/61** PASS.
- **Real engine semantic proof** (artifact-only NativeAOT probe pack
  `253e19c1…`, debug `89026bbd…`, hidden muted SPAWN, 120 frames): generated
  `SetMission(11)` on `0x167` AMCV receipt Accepted/queued-only; canonical
  `Bindings.Techno.ReadState()` mission **5→11 at frame 1**, persisted, health/
  owner unchanged. Invalid `SetOwner(0x1)` on `0x166` CAPOWR refused with no
  change; valid packed house reference `0x0000800000000000` accepted, owner
  **`0000800000000002→0000800000000000` first observed frame 27**, persisted,
  health unchanged. Clean exit0/audio0/unload. Limits: single debug exe,
  NativeAOT, SPAWN fixture; not release/CoreCLR/LAN/other maps/save;
  `SetOwner` can affect victory conditions (an SMCV diagnostic destabilized
  the match and is preserved as diagnostic, not claimed clean).

### Generic typed event runtime boundary (H-A pilot)
- `d97bb72`: EventModel grows 5→9 hooks with declarative generic pilots
  `HouseUpdate(12)`, `TechnoFireAt(18)`, `LogicUpdate(20)`,
  `LogicLateUpdate(21)` and wire/legacy metadata. Generator emits typed
  callbacks, legacy mirror bridges and table-driven `OreoGeneratedHookEvents`
  in a generated SDK partial; the four pilot handwritten switch arms were
  replaced by one generic model-driven branch; existing five modeled hooks and
  other legacy handlers untouched. Combined main: **20 operations / 9 hooks**,
  47 generated files, **50/50** Python guards, hook harness **43/43** pilot and
  **126/126** legacy regression, SDK/Bindings 0 warnings, 70/70 samples build
  on the branch. Limits: pilot only, flat primitive payloads; no decisions
  16/17/22/23 migration, no auto/object relay for these pilots, no arrays/
  nested codecs; managed fake-host evidence, no real client smoke yet.

### D21 GrantCredits real revalidation (after Phase 2 migration)
- Current artifacts (release `9b8424ef…`, bridge `521e6f93…`, NativeAOT pack
  `871f5ad6…`, CoreCLR pack `1e51ac84…`/runtimeconfig `a21fa808…`): **12/12
  real runs PASS**, zero failures/retries/kills: both NativeAOT and CoreCLR —
  T1 28/28, T2 38/38, T4 30/30 (natural exits 13/13), T3 rapid 41/41, cap
  42/42 (10 accepted/2 callback-limit), both 35/35; credits/grant limits, LAN
  replay/sync parity and clean shutdown observed. D21 remains **PARTIAL** as a
  status label for the wider matrix (debug/wire-proxy/other scenarios not in
  this rerun); evidence under `artifacts/round86/swarm-d21-w1/`.

### General-primitives backlog
- Published [general-primitives-backlog.md](general-primitives-backlog.md)
  (`118f767`): 19 items — GP-A01 canonical provider+batch, GP-A02 schema value
  expressiveness (strings/arrays/nullable/composites), GP-A03 typed coverage
  of existing mechanisms (hooks/setters/CanEnter/D21 evidence), GP-A04 C1
  breadth/epoch/config-section/WASM/fixture, GP-A05 state-codec edge cases,
  GP-A06 ext_native modularization/legacy retirement; GP-B01..B09 genuinely
  new general primitives needing engine API/ABI review (generic engine read
  view, stable indexed handles/SuperWeapon, owned animation lifecycle,
  selection observation+control, asset/drawing, brightness/tint, pointer/input
  gestures, generic replicated player command, managed deterministic sim
  modules); Class C non-exit product items. G2–G12 are **not yet closed**.

## Still open at this checkpoint
- S1/S2 review + commit, live S3 C# cutover to the single batch port, exe
  rebuild (new ABI 152), real muted NativeAOT/CoreCLR canonical-provider
  parity/batch callback-count evidence, natural full + strict FRESH fastloop,
  removing/superseding legacy `HostReadModelPort` per-field/string routes.
- Remaining engine-supported hooks/decisions beyond the 4+5 modeled; setters
  outside OperationModel; `CanEnter` production host; new operation mechanisms
  beyond DirectHostAction; D21 optional deeper matrix.
- ReadModel schema string/array/nullable/composite breadth; C1 epoch/
  revalidation/numeric breadth beyond bool/int/long/enum/string/lists;
  WASM build/new-target frozen fixture; `ext_native.rs` modularization.
- GP-B general primitives require separate engine API/ABI review; full Mars
  UI/Kratos/preview.3 are follow-up product work per R26/G12.

## Final update — canonical provider live + G13/G14 first slice (21:08)

The S1–S3 notes above are now superseded by landed, real-client-verified work:

- **ABI append approved by user and implemented:** Oreo `fb3da55`, public
  `477ff58`. `OreoHostApi` grew only by the tail `ReadModel` callback at offset
  144 (StructSize 144→152, ABI 1.0 prefix unchanged; capability `ReadModelV1`);
  `OreoReadModelRequest` 72 B / result 16 B; generated C# Raw, ext-native,
  ext-coreclr-bridge and readmodel-host wire layouts; append-only ABI lock.
- **One cross-language provider + batch live:** `extensions/readmodel-host`
  (extension-layer glue only; semantic reads stay in real public-API
  `OreoPort`) linked into `vera20k.exe` at startup; generic `host_read_model`
  seam in Oreo (no per-field logic); public **`41e2246`** S3 cutover:
  SDK `HostReadModelBatchPort` calls the appended callback once per generated
  chunk; generated canonical live handles and `ReadModelBatch.Read*` share the
  same batch port. Legacy `HostReadModelPort` per-field/string/money/roster
  maps were removed from the live SDK; stale/closed scopes fail closed with
  zero callbacks; old hosts without the callback return `HostUnavailable`.
  S3 harness: Techno live handle 1 callback/32 requests; 100-Techno batch 1
  callback/3200 requests; 129 Technos 2 callbacks/4128 requests; roster 131
  requests; old 144-byte host fail-closed without reading past offset 143.
- **Final exes/bridge:** debug
  `62ae76657d32cded25927cca0df104687251514ebf93474abf1c209ab4e97181`
  (143,080,960 B @20:21:48); release
  `87daf6cbe764f8cf3c909b8bc1597b225d933e74256682c9a8bb54513bbab227`
  (133,219,840 B @20:26:14); bridge
  `039221f905fc257865d69da3468663248d862430c85659e3af26cce58538c075`
  (200,704 B @20:04:12).
- **Real muted canonical-provider probes:** republished final BindingsProbe
  `d566dc30…` and AttachEffectDemo `d89eb814…`. Release `87daf6cb…`:
  BindingsProbe run-20261224-202714 exit0/180 frames/audio0/clean unload,
  `Found HelloMars`, `Count=7`, `Empty`, `Missing` plus real canonical object
  values (CAPOWR/AMCV/SMCV/NACNST type metadata/armor/health/capacity); the
  same probe passed on debug `baa72a41…` (earlier final rebuild hash
  `62ae7665…` built afterwards). AttachEffectDemo release run-20261224-202725
  exit0/120/audio0/clean unload; canonical `Techno` snapshot/live + `Transport`
  + `House` lines **16/16 Present** through the new ABI callback.
- **Category parity finding:** comparing legacy-Host-provider and Rust-provider
  canonical output showed only `category` differed (legacy EntityCategory
  Unit0/Structure2 vs canonical spec ObjectCategory Vehicle1/Building3; all
  other canonical/live/transport/house fields identical). Canonical
  `Bindings.Techno.Category` keeps the spec/ObjectType codes (`d5d120d`);
  legacy `TypedApi.Techno.Category` maps back (XOR 1) to preserve pre-RFC0002
  observable behavior. OreoPort tests still expect Vehicle=1.
- **R27/G13 + R28/G14 first slice (`feffdf2`, merged main `7cdb6cc`):**
  generator emits SDK `DomainOperations.g.cs`; normal mod code uses
  `tank.SetMission(MissionType)` / `tank.SetOwner(HouseId|House)` /
  `house.GrantCredits(100)` over the canonical `Oreo.Extensions.Techno`/`House`
  handles with **no host/proxy argument**, ambient scope resolved by the same
  router/lifecycle and typed receipts; `SetMission` uses semantic
  `MissionType` (Generate enum validation rejects None/undefined/out-of-range),
  no raw byte in public signatures; low-level Bindings handles and
  LocalActionProxy/ReplicatedCommandProxy/ReadQueryProxy are marked
  `[EditorBrowsable(Never)]` advanced plumbing. `DomainHandleApiTests`
  **45/45** (compile probes import only `Oreo.Extensions`, reflection shape,
  semantic enum signature/rejections, raw fake host receipt parity, ambient
  unique/nested/ambiguous/closed/foreign/unbound lifecycle); `OpsOaHarness`
  updated to **63/63**. Limits: legacy handwritten `Techno.Heal/Damage/Kill/
  Remove/Teleport/FireWeapon/ConvertTo/PlayAnimation/AttachAnimation/Modify`,
  `House.AddMoney/LaunchSuperWeapon/AllowType`, `ExtensionContext.SetVariable/
  CreateObject/DetonateWarhead` remain compatibility wrappers; `CanEnter` has
  no primary-handle method; `Modify.stat/op` and some enum-like read fields
  still raw in generated layers; `GrantCredits` primary-handle path tested
  against a host lacking the UI table (typed refusal) not a new real muted
  probe.
- **Gate evidence:** natural `r86-canonical-final` on frozen root `58f4168` /
  Oreo `fb3da55`: **PASS**, 34/34, wall1514.34s; core **6591/11/605=7207**
  unchanged; integration **11/11** (new
  `host_read_model_forwards_to_installed_provider_only_inside_world_guard`);
  merged **6602/11/605=7218**; Pack.All **55/0/7152**; failed-name diff0,
  removed0, parity identical; stamps clean. G13 is managed-only on top of that
  root. Strict `-RequireFreshHost` full fastloop with final release
  `87daf6cb…` + bridge `039221f9…`: default **19/19 FRESH**, AllPacks
  **42/42 FRESH**, 0 warning/error diagnostic lines on lead's final AllPacks
  run; probe checks 27/116/94/98/305/**452**. An initial default failure was
  only the stale artifact UiAbi harness asserting `sizeof(OreoHostApi)==144`;
  updating that artifact harness to assert the approved 152-byte layout made
  UiAbi **452/452** and both strict fastloop modes green. This harness edit
  is in ignored `artifacts/ui-abi-r60/csharp-tests/Program.cs`, not product
  source.
- **Still open:** remaining R27/G14 handwritten method/enum debt above; all
  GP-B general primitives (selection/drawing/input/replicated command/generic
  read/SuperWeapon handle/anim lifecycle); GP-A02 ReadModel string/array/
  nullable/composite schema breadth; C1 epoch/revalidation; WASM build/new
  target fixture; `ext_native.rs` modularization; remaining auto-relay events
  8–11/13 and decisions 22/23; D21 wider matrix; preview.3/nuget/history
  decisions. G2–G14 are **not yet declared fully closed** by this checkpoint.

## Closing pins after G13/G14 integration (21:30)

- **CI fix:** G13's generated Rust contract failed CI on `7cdb6cc` because
  `extensions/readmodel/src/operation_model/actions.rs` lacked the
  `super::common::MissionType` import. Added it in **`f5d236f`**; `cargo check`
  for the readmodel crate exit0, Rust readmodel tests **19/19**, and CI on
  `f5d236f` **success**.
- **Final exes rebuilt after that fix and revalidated:**
  - debug **`86ee09e4c94f722bc73c1dd821fd65e43c5c72f13566c31d875f5c512998ec94`**
    (143,080,960 B @21:18:06), release
    **`1366804882331445c81819789f81bb7c064aa1b21bdee68902fd1e002993e6b0`**
    (133,219,840 B @21:25:01); bridge `039221f9…` unchanged.
  - Final republished packs: BindingsProbe
    `177fa11c844833255a65b13234c1c6eb91f6593c9b156029f387030c4904f120`,
    AttachEffectDemo
    `4473d2512189ec287f86ac836c3c5f7a9e06b4c9eb40aff40c20c94be76c8fd0`.
    Real muted probes on both final exes: BP debug run-20261224-212046 /
    release run-20261224-212521 exit0/180/audio0/clean unload,
    `Found/HelloMars/Count7/Empty/Missing`; AE debug run-20261224-211957 /
    release run-20261224-212532 exit0/120/audio0/clean unload,
    **canonical 16/16 Present**.
  - Lead strict `-RequireFreshHost` fastloop on final HEAD `f5d236f` with final
    release `13668048…` + bridge `039221f9…`: default **19/19 FRESH**
    (37.16s), AllPacks **42/42 FRESH** (127.09s), **0 warning/error diagnostic
    lines**; probe checks 27/116/94/98/305/452.
- **Real R27/G13 + R28/G14 primary-handle proof (artifact-only, debug
  `86ee09e4…`):** the probe component used only `using Oreo.Extensions;` and
  normal handles — `Techno tank = context.Techno(subject);
  tank.SetMission(MissionType.AreaGuard)` and
  `building.SetOwner(context.Houses[0])` — with zero references to
  LocalActionProxy/DirectHostActionHost/host/bridge/raw ids in source.
  Observed in a real hidden muted 120-frame SPAWN run (`run-20261224-212513`,
  pack `67c66c30…`, exit0/audio0/clean unload):
  - invalid `(MissionType)32` → typed `SetMissionOpReceipt` Refused/
    InvalidArgument, sequence0, no host callback;
  - `MissionType.AreaGuard` → Accepted/Ok/sequence1/queuedOnly; canonical
    mission stays old in same callback; **frame1 mission 11 / AreaGuard**
    persisted, one transition in 121 readings (health1000 unchanged); before
    was mission5/Guard;
  - unbound/default `House` → typed Refused/InvalidArgument/no host callback;
    `context.Houses[0]` → Accepted/queuedOnly; same-callback owner old, first
    observed frame27 owner packed index **2→0**, persisted (health800
    unchanged), one transition.
  This proves generated ambient host resolution works in a live hook, semantic
  enum validation occurs before transport, typed receipts are queued-only,
  and authoritative engine state changes later. Limits: one debug exe/SPAWN
  NativeAOT fixture, two operations; not release/CoreCLR/LAN/save-reload/other
  maps; invalid enum/unbound House controls rejected locally by generated
  guards (do not exercise native refusal); `GrantCredits` on primary handle
  remains only refusal-path harness tested.
- **Gate scope:** natural `r86-canonical-final` PASS binds root `58f4168` /
  Oreo `fb3da55`; G13/G14 and the one-line readmodel import fix are managed/
  contract-only after that root and are covered by CI success, Rust readmodel
  tests19, generator/Python51, DomainHandleApiTests45, OpsOaHarness63,
  final-exe real muted probes and final strict FRESH fastloop19/19+42/42.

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

## 22:00–22:30 user review closure — primary handles, semantic enums, both backends

The 21:31 review required more than the first G13 slice and real CoreCLR
evidence. Landed after that review (`2ac6114`, `fd0c339`; CI success on both
and on user-docs `4f280d5`):

### R27/G13 primary-handle surface
- `Oreo.Extensions.Techno`, `House`, `ObjectType` are SDK `partial` primary
  handles. Generator emits `extensions/src/Oreo.Extensions.Sdk/Generated/Operations/DomainOperations.g.cs`
  into the SDK assembly; there are no parallel extension-class APIs.
- **Generated read-only properties (33):** 32 Techno fields (`Health`,
  `HealthPercent`, `Strength`, `Category`, `X/Y/Z`, `Cloaked`,
  `TargetReference`, `TypeReference`, `TypeNameHash`, `Experience`, `Storage`,
  `TransportSubject`, `PassengerCount`, `TransportSpaceLeft`,
  `DisguiseTypeReference`, `DisguiseOwner`, `Facing`, `TurretFacing`,
  `ArmorType`, `DoorOpen`, `Animating`, `PassengerCapacity`, `SizeLimit`,
  `TypeInsignificant`, `TypeDontScore`, `Cell`, `Owner`, `Mission`, `Rank`,
  `Ammo`) plus `House.Credits`. Handwritten duplicate getters were removed
  from `TypedApi.cs`; generated getters use the same canonical binding read
  helpers and status/refusal behavior.
- **Generated typed-receipt instance operations (16):** Techno
  `FireWeapon`, `PlayAnimation`, `AttachAnimation`, `Remove`, `Kill`,
  `Damage`, `Heal`, `Teleport`, `ConvertTo`, `Modify`, `SetMission`,
  `SetOwner(HouseId|House)`; House `AddMoney`, `LaunchSuperWeapon`,
  `AllowType`, `GrantCredits`. No host/port/proxy parameters; ambient
  resolution shares the provider lifecycle and fails closed with typed
  receipts. Legacy void verb methods are gone; callers ignoring a receipt
  still compile. Writable sample assignments use documented legacy setter
  shims.
- **Low-level plumbing hidden:** generated `Bindings.*` handles and
  `LocalActionProxy`/`ReplicatedCommandProxy`/`ReadQueryProxy`/host
  interfaces are `[EditorBrowsable(EditorBrowsableState.Never)]` advanced
  plumbing. They remain public CLR types for binary/test/runtime compatibility
  (not `internal`); the sole advertised mod surface is `Oreo.Extensions` and
  the generated sample imports only that namespace.
- **Compile shape:** `extensions/tests/DomainHandleApiTests/ConsumerCompileProbe.cs`
  imports only `using Oreo.Extensions;` and compiles `int health=tank.Health`,
  `var heal=tank.Heal(50)`, `var money=house.AddMoney(100)` plus all other
  generated properties/verbs and semantic enum calls without host/proxy.
  `DomainHandleApiTests` **95/95**, `OpsOaHarness` **91/91**, 72 sample/test
  projects build.

### R28/G14 semantic enums
- Shared canonical enums (`MissionType`, `VeterancyRank`, `ModifierStat`,
  `ModifierOp`) are declared once in the ReadModel contract and emitted once
  into generated Bindings under namespace `Oreo.Extensions`
  (`Generated/Types/SemanticEnums.g.cs`); handwritten SDK duplicates and
  `Bindings.Operations.MissionType` were removed, so one CLR type serves
  records, proxies and primary handles.
- `TechnoRecord`/canonical `Techno` expose `Mission` as `MissionType`, `Rank`
  as `VeterancyRank`, with optional `MissionStatus`/`RankStatus`; raw integers
  are validated against defined members, unknown raw values become typed
  `InvalidArgument` + default rather than a cast; SDK primary getters throw on
  non-Present status. `SetMission` request/param and `Modify` stat/op use the
  shared enums; `Modify` guards reject undefined/out-of-range enum casts before
  any host call; generated docs/coverage show enum names and list remaining
  raw-debt fields honestly (e.g. Category/ArmorType/Facing still numeric
  quantities/codes; ObjectType live ReadModel properties, Transport/Weapon
  primary handles and context-level SetVariable/CreateObject/DetonateWarhead
  remain legacy/outside this slice).
- Tests: compile probe covers `tank.Mission`, `tank.Rank`,
  `tank.Modify(ModifierStat, ModifierOp, ...)` and shared `TechnoRecord` types;
  reflection asserts shared enum identity/values; `MissionType.None`/32/100/254
  typed-rejected with zero host callbacks; undefined ModifierStat/Op casts
  rejected; fake batch port/Rust provider cover unknown raw reads. Rust
  readmodel **20/20**, readmodel-host **8/8**, readmodel-oreo **17/17**,
  Python51, generator49 outputs.

### Real muted primary-handle proof (both final exes)
- Final Wave4 exes built from code `fd0c339`: debug
  **`4997683ab073d0ed2202bb74fb312f272761581e4b8ed356b9294758ed67e64f`**
  (143,080,960 B @22:17:28), release
  **`95fa0f72ac58f57bd7a72bf95dc23dc3d10079b87ef8048667b7bfa09e718b8e`**
  (133,219,840 B @22:24:28); bridge `039221f9…` unchanged. Final NativeAOT
  packs rebuilt on final SDK: BindingsProbe `da2f897d…`, AttachEffectDemo
  `296c5615…`.
- Artifact-only `OreoPack.Wave4Probe.dll` (`78293f3b…`) source imports only
  `System`, `System.Globalization`, `using Oreo.Extensions;`; forbidden-token
  scan for Bindings/proxies/host/bridge/raw ids = 0. Real hidden muted
  120-frame SPAWN runs on **both** final debug (`run-20261224-221803`) and
  release (`run-20261224-222443`), exit0/audio0/clean unload:
  - typed primary reads on AMCV `0x167`: `Health=1000`, `Mission=Guard`,
    `Rank=Rookie`, etc.; `House.Credits=5000`;
  - `tank.SetMission((MissionType)32)` → typed `Refused/InvalidArgument/seq0`,
    no host callback; `tank.SetMission(MissionType.AreaGuard)` →
    `Accepted/Ok/seq1/QueuedOnly`; authoritative `Guard→AreaGuard` at frame1;
  - `tank.Modify((ModifierStat)999, ...)` rejected locally with
    `ArgumentOutOfRangeException`; valid
    `Modify(ModifierStat.FirepowerMultiplier, ModifierOp.Multiply, 131072,
    frames:8, group:65, source:tank)` → `Accepted/Ok/seq1` (accepted receipt
    only; effective multiplier/expiry not independently read back);
  - `tank.Damage(10)` → Accepted; authoritative health `1000→990` at frame1;
    `tank.Heal(50)` at frame1 → Accepted; health `990→1040` at frame2
    (observed verbatim; engine did not clamp to Strength1000);
  - `house.AddMoney(100)` → Accepted; credits `5000→5100` at frame1;
  - `building.SetOwner(context.Houses[0])` → Accepted; owner index `2→0`
    first observed frame27; `SetOwner(default(House))` → typed Refused
    `InvalidArgument` no host callback. Same-callback reads stayed old;
    exactly one transition per field in subsequent observations.

### S3 real muted evidence on NativeAOT **and CoreCLR**
- **NativeAOT final:** debug `4997683a…` BindingsProbe `run-20261224-221852`
  (pack `da2f897d…`), release `95fa0f72…` `run-20261224-222557`; 180 frames,
  exit0/audio0/clean unload; `Found/HelloMars/Count7/Empty/Missing`; 20/20
  canonical lines Present incl AMCV `capacity=9 sizeLimit=3.5 spaceLeft=9`;
  AttachEffectDemo final release `run-20261224-222608` canonical16/16 Present
  (debug `run-20261224-221904` likewise).
- **CoreCLR final:** artifact pack rebuilt directly against final main outputs
  (`OreoPack.BindingsProbe.dll` `5b0efaba…`, backend2). Release
  `run-20261224-222505` and debug `run-20261224-222122`, 180 frames hidden
  muted, exit0/audio0/clean unload; **20/20 canonical lines Present**; AMCV
  `spaceLeft=9 capacity=9 sizeLimit=3.5`; feature hook `Found/HelloMars/Count7/
  Empty/Missing`; canonical Mission/Rank lines are typed `Guard`/`Sleep`/
  `Rookie`. **CoreCLR vs NativeAOT payload lines 34/34 identical, diff0** on
  both release and debug pairs (10 `[R86-BIND]` + 4 each CANON/LIVE/ART/
  TRANSPORT/HOUSE/PHASE2-LEGACY). An earlier apparent AMCV/C1 CoreCLR gap was
  disproved by controls: the NativeAOT baseline had a test-only `spawnmap.map`
  override appended while the initial CoreCLR runner copied only the base
  template; with identical override both backends match. No bridge/product
  defect; bridge `039221f9…` unchanged, host passes raw 152-byte table to both.
- Limits: live logs prove values/statuses, not callback counts (batch-count
  proof is managed S3 harness79/79 and Rust seam tests); single-client
  sandbox, release bridge only, BindingsProbe path for CoreCLR (AttachEffect
  typed-config CoreCLR run not repeated), empty roster only, no multiplayer.

### R29/G15 status (new user direction)
- User added **R29/G15 source-extracted bulk model mandatory** (no hand
  enumeration of existing public engine data; frozen legacy domain `.rs`
  files must eventually be replaced by extractor+overlay after parity).
  **Not implemented in this round**; no new fields were added to frozen
  handwritten domain `.rs` files (G14 only changed semantic types of existing
  Mission/Rank fields and Modify params). Extractor/bulk inventory/parity,
  deleting hand-authored domain models, GP-A02 schema breadth, remaining
  auto-relay hooks/decisions, WASM verification and ext_native split remain
  open. G2–G15 are **not** declared closed.

## 01:18 final natural gate PASS after real-pack SDK calibrations

- **Natural `r86-wave4-final8` PASS exit0, 34/34 sections** on frozen root
  `1b0509b` clean / Oreo `bf7c89f` clean (wall57.19s, fresh test binaries):
  integration **11/11** (`cb24efe3…`), core **6591 passed / 11 known WAIVED /
  605 ignored = 7207** (`e2a8f2f2…`, raw exit101 accepted baseline11 only),
  Pack.All **55/0/7152**, 35 1/1, 39a/39b 1/1 (native/CoreCLR byte parity),
  failed-name diff0 vs all prior baselines, parity identical
  `00990811…`/`036d98ef…`, stamps start=afterBuild=end clean.
- **Real-pack regressions found by this gate were test/tooling integration
  issues, not engine semantic regressions**, and were fixed green:
  1. Core unit-test host lacked the S3 canonical ReadModel capability that the
     game exe installs at startup, so Wave4 packs' generated property reads
     (ActionProbe tank.Owner/Cell, ScriptsDemo tank.Owner) failed. Added a
     **cfg(test)-only generic test provider** in Oreo `ext_native`
     (`action_probe_test_read_model`, installed automatically in
     `new_runtime_host_api` for core unit-test hosts only; production never
     compiles it): Reader family via legacy host_get + closed conversions,
     plus HouseCredits family9 normalizing raw registration index to packed
     Money reference. Oreo commits `88f7274`,`1050589`,`bf7c89f`.
  2. SafeDispatchProbeComponent still caught legacy Remove exception; Wave4
     returns typed `Refused` receipt. Public `cac7414` inspects typed
     Accepted/Refused receipts; nested AddMoney7 path restored (targeted test +
     natural section24 PASS).
  3. Generated primary operations from component context and auto-script/
     object-extension sibling contexts of the same runtime were rejected by
     strict `ReferenceEquals` handle binding. Public `1b0509b` adds
     `ExtensionContext.IsSameRuntime` (live lease same runtime entry) for
     Techno/House handles; foreign runtimes/closed/hostless still rejected.
     ScriptsCategories auto-host payments and ObjectExt heartbeat ledgers now
     pass (sections29/30/31).
- **Final managed rebuild/probe parity:** after these public SDK/Oreo
  test-only changes the strict `-RequireFreshHost` preflight mechanically
  reports the older exe mtime vs cfg(test)-only `ext_native.rs` edits
  (`exe=[ext_native.rs]`, `bridge=[]`; production Oreo source unchanged since
  `fb3da55`; exes `4997683a…`/`95fa0f72…` intentionally not rebuilt). FULL
  AllPacks without RequireFreshHost/SkipBuild therefore ran as
  **`host=STALE` managed rebuild/probe parity only**: **42/42 PASS**, SDK +18
  native +11 CoreCLR +6 probes rebuilt/ran (checks 27/116/94/98/305/452),
  **0 diagnostic warning/error lines across 36 logs**. Earlier strict-FRESH
  full fastloop on `a8091b3`/exes95fa/bridge039 remains green (default19/19,
  AllPacks42/42). Real muted evidence remains pinned to exes
  `4997683a…`/`95fa0f72…` and the packs at those runs.

## 02:47 R29/G15 S1 foundation — extractor → inventory → generated inventory models (NOT G15 complete)

Per user 01:19 direction all Wave5/hooks/C1/sample/feature expansion stopped;
only R29/G15 is being worked. Landed on top of `4c4d0b3` in **`0eb6fab`**:
handwritten domain `.rs` models untouched; legacy generated ReadModel/
OperationModel outputs byte-identical.

- **Source extractor** `tools/readmodel_extract/` (Rust `syn 2.0.117`,
  deterministic sorted JSON, no timestamps/abs paths, fail-closed parse):
  real run against Oreo `bf7c89f` reads 47 hashed inputs / 3,257 Oreo source
  files in ~4.7s; `--check` detects drift; `cargo test` **7/7**.
  - Registry facts (surfaces never merged by numeric ID; 23 explicit
    conflicts): wasm `PROPERTIES` **251** (158 readable / 28 modifiable);
    native host_get **161** accepted IDs = 148 direct +12 Reader +1 Money
    special; ABI `OreoProperty` **41** (34 accepted by current host_get, 7
    null); wasm actions **194** = 146 named stock +48 atomic; native
    `OreoAction` **19**; ext_modules exec allowlist **36**; ABI hooks **23**;
    readmodel hooks **14**; readmodel operations **20**. Collisions recorded
    (e.g. wasm26 Moving vs native TypeNameHash; wasm128 Sight vs native
    PassengerSlotCount; Money82 house-special vs wasm reader; wasm Log1033/
    Convert1034 vs native Log1034/Convert1035).
  - Public Rust AST inventory (6 selected roots + companion inherent impls):
    **55 types** (42 structs+13 enums), **1,572 public members** = 1,463
    auto-eligible +109 deferred-by-eligibility (991 fields,58 variants,487
    getters,36 methods); private/restricted/cfg(test)/mutating/unsafe/trait-impl
    exclusions counted. Explicit syntactic scope (`scope.complete=false`).
  - Checked-in [inventory.v1.json](specs/readmodel/inventory.v1.json)
    (1.60 MB, sha `483d2833…`) reproducible byte-identically.
- **Inventory generator** `tools/readmodel_gen/inventory_gen.py` + thin
  [inventory-overlay.v1.json](specs/readmodel/inventory-overlay.v1.json)
  (model roots + reviewed Reader conversions only; guard rejects member-level
  overlay enumeration). Integrated into `readmodel_gen.py --inventory/--overlay`
  (defaults repo paths; external fixture roots stay legacy-only); one run
  writes/checks legacy + inventory suites: **61 generated files** in sync.
  Legacy outputs byte-identical; only `generated/mod.rs` gains
  `pub mod inventory_model;`.
  - Auto-generated new namespaces (no handwritten field/provider/C# map):
    Rust `oreo_ext_readmodel::generated::inventory_model`;
    C# `Oreo.Extensions.Bindings.Inventory.*` records/enums + internal
    `Generated.Inventory` descriptors/routes/batch; machine schema
    `inventory-model.v1.json`. **5 models** (Techno/ObjectType/WeaponType/
    WarheadType/ArtEntry), **557 fields** all optional + per-field status +
    aggregate, **4 fieldless extracted enums** (16 variants), **4 raw ID
    enums** (236 members), **759 raw registry rows** emitted as C#+Rust data.
  - **Honest executable coverage:** only **7 Reader routes** currently bind
    through the existing Reader batch port (Techno Health3/Owner1/Category2/
    Mission12/Ammo16/Facing27/Cloaked25); **550 generated fields are unbound
    (`Unsupported`)** pending approved generic read/accessor primitives.
    Typed actions/hooks/native properties are **0**; raw ID enums/rows only.
    Coverage report [readmodel-inventory-coverage.md](docs/generated/readmodel-inventory-coverage.md):
    raw **2,386** = auto **587** + overlay **2** + deferred **1,797**, arithmetic
    guarded, explicit scope `complete=false`; **not complete G15 coverage**.
- **Zero-hand-edit additive proof:** artifact `artifacts/round86/r29-g15/e2e_proof.py`
  copies the synthetic Oreo fixture, mutates only that copy (registers new
  Reader property at id12 + new atomic action + adds public `shield_regen`
  getter), reruns extractor + generator with unchanged tool/generator/overlay/
  C#/tests: baseline reader rows10→aug13, new action row id1004, generated
  TechnoInventoryRecord gains `long ShieldRegen`+`ShieldRegenStatus`, descriptor
  and batch route `ReadSourceFamily.Reader,12,RawI64`, Rust snapshot/filler/
  status field; E2E PASS. Extractor unit test separately proves additive
  provider/action/public getter extraction on fixture rerun; generator
  Python test proves augmented inventory compiles generated C#.
- **Verification:** extractor check/tests7 OK; `readmodel_gen --check`61 OK;
  Python **58/58** tests OK (51 prior +7 InventoryGeneratorTests); Rust
  readmodel **20/20**; Bindings and SDK Release build 0 warnings/0 errors.
  Extractor `syn` is a local dev tool (target gitignored); public CI consumes
  checked-in inventory; an integrated job still needs to rerun extractor for
  drift protection.
- **Remaining before G15 can be claimed:** generic executable path for real
  arbitrary Reader IDs/typed public getters (current OreoPort allowlist/engine
  `Reader` is crate-private); typed self-describing action/hook signatures
  (registry alone only names/IDs; typed methods/callbacks deferred);
  auto-generated coverage of the 37 unscoped types/9 enums/1,797 deferred
  facets; broader runtime-generated accessors and tests; eventually delete/
  replace legacy handwritten domain models after parity. Until then **G15 is
  not complete and the platform is not claimed usable under G2–G15**; no
  further hand-written model expansion.

## 03:48 R29/G15 Wave2 — all extracted structs/enums structurally generated + generic engine Reader export (G15 still open)

Committed public **`b1b6a4e`** (structural generator), **`a3df4ca`** (generic
OreoPort fallback + generator allowlist); Oreo **`a6b4367`** (generic read
export). Only R29/G15 work; no Wave5/hooks/C1/sample/feature expansion; hand-
written domain models and legacy generated outputs still untouched.

- **Generator 1.1 structural layer (all extracted public types, overlay never
  consulted):** **42/42 extracted structs** get optional typed contracts with
  per-field statuses; **12/13 enums /57 variants** generated; 1 generic
  lifetime enum (`SoundReferenceSource<'a>`) deferred
  `generic-enum-deferred`; **700 optional typed properties** (566 fields +134
  getters; 694 primitive incl. 6 `usize` widened structurally to u64/ulong,6
  extracted-enum refs), **812 struct-member deferrals** with explicit reasons
  (complex named/reference/array/tuple/generic wrappers, methods, mutating/
  unsafe/cfg-conditional). New C# namespace
  `Oreo.Extensions.Bindings.Inventory.Extracted` (`InventoryExtracted.g.cs`);
  Rust `...::inventory_model::extracted`; collision allocator deterministic,
  0 current collisions.
  - **These 700 are structural contracts only: 0 runtime routes, unbound.**
    Coverage report separates structural vs executable. Arithmetic now
    **raw 2,386 = auto 823 + overlay 2 + deferred 1,561** (runtime-only auto
    587 unchanged; structural auto adds236); explicit `scope.complete=false`.
  - Overlay-selected layer unchanged:5 records/557 fields,7 executable Reader
    routes/550 unbound,4 overlay enums,4 raw ID enums/236 members,759 raw rows.
    Legacy 49 outputs byte-identical; old 9 inventory C# files and Rust prefix
    hash preserved. `inventory_gen 1.1.0`; `readmodel_gen --check` **62 files**;
    Python **62/62**; Rust readmodel **20/20**; Bindings/SDK **0 warnings**.
  - Fixture proof: adding only public `widget_count: i32` getter to unscoped
    `Widget` yields generated `int? WidgetCount`/`WidgetCountStatus` and Rust
    `pub widget_count: Option<i32>` + status with unchanged overlay layer and
    tools.
- **Generic engine read export (one-time primitive, not per-field logic):**
  Oreo `ext_native::read_registered_property(sim,rules,subject,property)
  -> (status,raw)` installs read-only world/rules/depth guard (same WorldGuard,
  now borrows `&Simulation`), invokes existing `host_get` unchanged, restores
  previous state on all returns; no `&mut Simulation`, no unsafe added to
  extension crate. `OreoPort::read_reader_property` retains 31 explicit fast
  paths and routes every other non-negative id through this export with honest
  status mapping (0 Present i64;1 invalid;2 unavailable;3 gone;4 unsupported;
  5 missing;7 AccessRefused; others fail closed unavailable).
  - **OreoPort now covers all161 host_get accepted IDs** = `0..=9,12..=20,
    23..=29,36,37,82,251..=254,300..=427`: newly generically served **130**
    (`36` DoorOpen where door-capable, house-only `82` Money, `300..=427`
    roster slots). Byte-for-byte semantics of the 31 fast paths kept.
  - Wasm-readable ∩ host_get = **29 IDs** (incl.36/82); other129 wasm-readable
    names (Layer/Team/…/rules fields) have no native host_get arm and remain
    `Unsupported` for live subjects. Generator `EXECUTABLE_READER_IDS` updated
    to all161 with house-only82 excluded for entity-subject inventory targets;
    current generated routes still7 because no current overlay/auto member
    maps to36/82/300+, so executable coverage is not inflated.
  - Verification: `cargo test -p oreo-ext-readmodel-oreo --offline` **20/20**;
    core targeted `read_registered_property` test **1 passed/0 failed**
    (Health3,Strength4,HealthPercent5,X/Y/Z,TypeNameHash26,Owner1,roster
    300–302/absent slots,Money82,statuses/restore). Real port tests exercise
    new generic IDs36/82/roster; **not yet re-run through rebuilt native
    exes/full natural gate** (those remain pinned to pre-W2 exes
    `4997683a…`/`95fa0f72…` and Oreo production source before `a6b4367`).
  - E2E zero-hand-edit fixture proof updated to executable Reader id15
    (`shield_regen` getter on synthetic GameEntity + registered property/atomic
    action): baseline rows10→aug16, new generated `long ShieldRegen`/status,
    `ReadSourceFamily.Reader,15u,RawI64` descriptor+batch route, Rust filler;
    **E2E PASS**.
- **G15 still open:** large majority of structural contracts unbound; complex
  named/reference/tuple/generic returns and all methods deferred; enums
  structural only; typed actions/hooks still0 (raw registry/ID enums only);
  generated public-getter runtime accessors and broader wire routes not yet;
  handwritten domain models still frozen/present. Do not claim G15 complete or
  platform usability under G2–G15.

## 04:25 R29/G15 Wave3 — existing typed wire families auto-bound: executable routes 7 → 40 (G15 still open)

Committed **`94d9faf`** (`inventory_gen 1.2.0` / model schema1.2.0). No Oreo,
provider, readmodel-host or overlay edits; no new wire family; handwritten
models and legacy outputs untouched.

- **自动绑定已有 typed wire families**：从 reviewed static wire vocabulary（由现有
  provider/OreoPort/legacy descriptors核对 exact numeric ids/conversions）
  自动匹配 overlay-selected extracted roots 的真实成员，仅在 extracted 类型
  兼容时绑定；产生真实可执行新增 **33** 条 typed-wire routes：
  - **TypeField 10**（ObjectType）：`passengers,size_limit,cost,strength,speed,
    sight,tech_level,points,insignificant,dont_score`；
  - **WeaponField 10**（WeaponType）：`damage,range_leptons,rof,burst,speed,
    minimum_range_leptons,ambient_damage,rad_level,no_money_no_talk,
    dont_need_money`；
  - **WarheadField 11**（WarheadType）：`cell_spread_f64,percent_at_max_f64,
    inf_death,wall,wood,fire,rocker,direct_rocker,conventional,
    penetrates_bunker,prone_damage_f64`；
  - **ArtPresence 2**（ArtEntry）：`cameo,alt_cameo` 仅存在性 bool（新增这两个
    可选 presence 字段，记录557→559）。
  - 拒绝1条不兼容映射：`WarheadType.cell_inset_f32` — 现有 `WarheadField` id1
    返回 f64 bits/extracted 为 f32，无现有 narrowing conversion，保持 deferred/
    unbound 并在 `coverage.typed_wire_runtime.rejected_mappings` 记录。
- **真实可执行覆盖**：Reader routes **7** + typed-wire routes **33** = **40
  executable runtime routes**（此前7）；已绑定字段由7→40（31个已有模型字段
  新绑定 +2 ArtEntry presence）；unbound record fields **519**（此前550）。
  仍远非全部557/559或structural700可执行。
- 生成物：overlay runtime C# descriptors 使用真实
  `ReadFieldRoute(Provider, TypeNameHash, ReadSourceFamily.<Family>, id, Conversion)`，
  batch fillers 用 `ReadSlotRequest.Provider(target, ...)` 经现有 batch port；
  生成 Rust fillers 用现有 `SourceSpec::type_field/weapon_field/warhead_field/
  art_presence` + `Adapter::read_slot`；type-target models 新增
  `Read…Inventory(ReadOnlySpan<ulong> typeNameHashes)` 入口。
  `coverage.execution` 分列 `executable_reader_routes:7`,
  `executable_typed_wire_routes:33`, `executable_runtime_routes:40`。
- 覆盖更新：**raw 2,386 = auto 825 + overlay 2 + deferred 1,559**（structural
  layer不变42/700/812，0 routes）；gen `--check` **62 files**；Python **63/63**
  （新增 ObjectType.cost→TypeField id2/NarrowI32 非deferred并编译实际生成C#）；
  Rust readmodel **20/20**；`readmodel-oreo` **20/20**（仅既有依赖警告）；
  Bindings Release **0 warnings/0 errors**。
- **G15 仍开放**：519 runtime fields unbound；structural700全部unbound；复杂
  返回/方法/typed actions/hooks未生成可执行；W2/W3 尚未重建 native exes 或重跑
  full natural gate（真实 muted 证据仍固定旧 exes/旧 Oreo 生产源码）；不得宣称
  G15 完成或平台可用。

## 12:30 M1 中午轮结论：**FAILED（未完成；不是“基础进展”）**

按用户 08:38 硬口径，本轮唯一交付 M1；M1 未全部完成即失败。详细逐项报告见
`artifacts/round86/m1/REPORT.md`（ignored evidence）。中午实际完成且已推动的
只有两项绿色切片，**不等同 M1**；用户未提交 README/ROADMAP/RFC/migration
review 编辑原样保留、未纳入提交。

- **已完成切片 `2b9bbe7`（部分 req2）**：把生成 Inventory 层隔离为内部 plumbing：
  72 个生成 C# 类型 `public→internal`（10个 `.g.cs` 顶层0个 public Inventory
  类型）；Rust `inventory_model.rs` 全部 item `pub(crate)`、零 public item；
  `inventory_gen1.3` schema/coverage 标 `visibility=internal`、
  `progress_counted=false`，明确无第二套公共 `Oreo.Extensions.Bindings.Inventory.*`
  用户层，unbound structural/auto 不计进展。该切片没有新增任何可用主句柄 API/
  executable routes。验证：gen `--check`62；Python**64/64**；Bindings+SDK
  Release 0 warnings/0 errors；Rust readmodel20/20；外部临时 consumer 引用
  `TechnoInventoryRecord` 得到 CS0122 证明不可公共访问。
- **已完成切片 `621c120`（req1 提取完成）**：extractor 删除6-root限制，真实
  full-scope 解析 Oreo `Oreo/src`3,257 + `wasm-ext/src`23 = **3,280个 `.rs`**
  （83,772,466B，syn parse_fail=0；live2,049/cfg-test-only1,231 经module graph
  传播；3,282 hashed inputs）。checked-in `specs/readmodel/inventory.full.v1.json`
  **16,902,800B sha256 `1c283834…e0db26`**，`scope.complete=true`；**2,424 public
  types**（1,785 struct、593 enum、46 alias）、**17,255 members**（15,310 auto
  +1,945 deferred；7,836 fields、3,341 variants、4,289 getters、1,789 methods）；
  private/restricted/cfg-test/traits/unresolved impls/function-local 等排除数
  全部记录，宏未展开限制明确（1个 macro-generated `ObjectKind` impl unresolved、
  44 trait impl unresolved）；注册表计数/23 conflicts 不变。extractor tests
  **8/8**、`--check` exit0（lead 独立重跑同结果）。旧 `inventory.v1.json` 保留。
- **M1 未完成/失败项：**
  1. generator 仍读取旧55-type `inventory.v1.json`，**未适配/消费 full
     inventory**，未实现“一次生成全部声明”；没有把任何新生成声明投影到唯一
     `Oreo.Extensions.Techno/House/ObjectType/Weapon/Warhead/Art/MapCell/...`
     主句柄（仅把内部Inventory层改成internal）；没有新增可用主句柄 API。
  2. 现有 runtime 机制**远未接满**：只有此前内部5-model40 routes（Reader7+
     typed-wire33）；Reader161未全量绑定到生成主句柄；Projectile/Anim/MapCell/
     ArtField全部family未接；`cell_inset_f32` conversion缺口未修仍deferred；
     actions/context ops/引擎已支持hooks的typed主句柄/回调未生成；full inventory
     private/unsafe/无路径 deferral catalog未产出。
  3. R28新M1主句柄语义enum/handles/typed receipts未生成；旧手写void/wrapper
     主句柄未删除/替换。
  4. **未重建最终debug/release exe**；无T1 muted debug、无T2 NativeAOT+CoreCLR
     muted parity、无T3 natural/fastloop（现有exes仍为早期`4997683a…`/
     `95fa0f72…`，早于Oreo `a6b4367`）。
  5. 未编译运行新的 `using Oreo.Extensions;`-only M1 user consumer；未完成M1
     full-inventory fixture新增公开字段/动作零手改 proof；parity未达，legacy
     handwritten models未删除/替换。
  6. req7：代码切片已commit/push；本状态/报告已更新；用户未提交ROADMAP/review
     文档保持原样未覆盖；CI见最终检查。
- **结论：中午 M1 轮 FAILED。** 不能把上述两个绿色切片改称完成；未宣称G15/M2/
  平台可用。18:00 继续轮已排程（schedule-d802f47d-8f79-4d37-a416-c791cf98f30a，
  prompt已更新为从 full-inventory generator适配/主句柄投影开始继续全部M1）。

### 12:49 追加半轮进展（用户要求用剩余半小时再试一轮）— `b51121e`，**M1 仍 FAILED**

- `inventory_gen 1.4.0` 已改为默认消费 `specs/readmodel/inventory.full.v1.json`
  （scope.complete=true，Oreo a6b4367），真实一次运行生成全部内部声明：
  **1,785/1,785 internal struct records、5,318 optional typed properties+statuses、
  564 enums/3,219 variants**、29 deferred enums、46 alias deferrals、39
  deterministic name disambiguations；输出17,848,473B（Rust3.89MB/C#2.27MB/
  schema10.87MB/coverage409KB）；全部仍为 `internal` C#/`pub(crate)` Rust，零公共
  Inventory API，**不是可用主句柄输出，不计进展**。
- runtime internal层仍5 models/**567 fields**（+8 unbound）、**40 routes**
  （Reader7+typed-wire33）、**527 unbound**；没有新增可用
  `Oreo.Extensions.Techno/House/ObjectType/Weapon/Warhead/Art/MapCell/...`
  主句柄 API；`cell_inset_f32`仍明确deferred；Projectile/Anim/MapCell/Art families、
  actions/context/hooks、typed primary未接。
- Lead独立验证：`readmodel_gen --check`62 files OK；Python**64/64** OK（41.79s）；
  Bindings Release0warnings/0errors；Rust readmodel20/20、cargo check0warnings；
  agent强制Rebuild Bindings+SDK Release0warn。Pushed **`b51121e`**；用户未提交
  review docs保留。
- **M1 verdict不变：FAILED。** 尚缺唯一主句柄可用API投影、全runtime机制接满、
  R28新语义/去重、合批exe重建+T1/T2/一次T3、仅Oreo.Extensions consumer与
  full-scope fixture proof、parity后legacy替换。18:00继续（prompt已含full
  inventory已适配的更新起点与剩余清单）；不宣称G15/M2/平台完成。

## 20:00 M1 晚间继续轮（18:00起）：真实主句柄API/runtime/T1/T2已绿，T3进行中

用户中午判定 **FAILED 不追认**；晚间基于冻结 public **`a1668df`** / Oreo
**`a6b4367`** 完成主句柄投影与runtime修复，最终验证结果如下（详细证据
`artifacts/round86/m1/REPORT.md`、`artifacts/round86/m1/verify/**`）。

- **生成/API**：`inventory_gen 1.5.0` 内部9 models/640 fields/**71 executable
  routes**（Reader7 + typed-wire64：TypeField10/10、WeaponField10/12、
  WarheadField12/12（`cell_inset_f32`以lossless f32→f64 widening接满）、
  ProjectileField4/16、AnimField5/16、MapCellField21/21=MapCell19+内部Terrain2、
  ArtPresence2/6）；未映射的composite/derived字段明确deferred。结构层仍
  internal-only（1785 structs/5318 props/564 enums/3219 variants/0 routes），
  不计进展；没有第二套public Inventory类型。
  新增 `primary_handles_gen.py` 自动生成唯一公开主句柄：**8 handles/64 live
  properties**（Techno +2 BodyFacing/Cloak；ObjectType 10 + FromTypeNameHash；
  Weapon10；Warhead12；Art2；Projectile4 FromSubject；Anim5 FromSubject；
  MapCell19 terrain props）。Terrain模型仍无public handle。
- **关键runtime修复 `a1668df`**：生成C#/Rust填充分配的aggregate Status原会被
  任意unbound/deferred可选字段毒化为Unsupported，导致全部新投影读取在真实exe
  抛拒绝；修复为aggregate仅反映可执行字段。修复前真实debug/release为
  4 Value/89 Exception；修复后恢复真实值。
- **最终exe（frozen代码重建）**：
  - Debug `e980d3d2a652da35b798f98568d3333e69923697ea9834b39e6cbd3904b50968`
    143,081,984B @19:43:42.536 +08, exit0；
  - Release `5d05ded1574891cb6fa7c917489ccec423190225082d3cff51e6d00c9cb71ec9`
    133,157,376B @19:47:47.321 +08, exit0；bridge039不变，无新ABI改动。
    较早d85da53d/188568e8为修复前中间构建，不引用为最终证据。
- **M1 consumer 样例**（`extensions/samples/M1ConsumerDemo`+
  `Pack.M1Consumer`，源码只 `using Oreo.Extensions;`；clean NativeAOT pack
  `7e4c161b…` 1,687,552B）：真实hidden muted `-SPAWN -NOAUDIO`，MTNK override
  在(20,20) owner0 health300。**T1 debug+release final2独立验证均PASS**：
  各111 markers = registered1+sight4+target1+handles8+reads93+terrain cell1+
  action1+check1+receipt-verify1；**93/93 reads为Value，0 EXCEPTION**，
  exit0/audio0/clean unload/0 errorLines；Debug vs Release normalized payload
  **111/111 diff0**。真实值含Techno.BodyFacing64/Cloakfalse；ObjectType
  Cost700/Points25/Strength300/Speed7/Sight8/TechLevel2/SizeLimit0；
  Weapon M60 Damage15/Range1024/Rof20/Speed85；105mm Damage65/Range1280/
  Rof60/Speed95；Warhead AP/SA/HE 12字段真实值（CellInsetF32=0等）；
  Art Cameo/AltCameo true/true。MapCell：fixture gameplay坐标(20,20)没有已分配
  ResolvedTerrain record，诚实Missing；consumer用真实FinalTileIndex探测选取
  首个已分配fixture terrain cell **(73,81)**，19/19 MapCell属性全部真实Value
  （FinalTileIndex0/FinalSubTile0/Level4/LandType0/Slope0/Height0/
  GroundBlockedfalse/BridgeDeckLevel4/BridgeFlags0等）。Typed receipt：
  Techno.Heal(5) Accepted/Ok/seq1，same-callback Health300，下一callback305
  delta5 verified1。Debug/Release与Native/CoreCLR值一致。
- **T2 NativeAOT+CoreCLR muted parity（final2 release exe）**：BP
  Native`1b940da7…` vs CoreCLR`49de93e2…` **34/34 diff0**（CANON20/20）；
  AE Native`de6c82a7…` vs CoreCLR`09af0ea4…` **23/23 diff0**（CANON16/16）；
  M1Consumer Native clean`7e4c161b…` vs CoreCLR clean`90c212e6…`
  **111/111 diff0**（双方93 Value/0 Exception；MapCell19值与Heal receipt一致）。
- **严格 `-RequireFreshHost` fastloop on final2 exes**：default **19/19 PASS**
  （13条既有RS2008 Round47 publish，0 error）；AllPacks **42/42 PASS**，
  36构建日志0 diagnostic warning/error；host FRESH release final2+bridge039。
- **Fixture零手改证明 PASS**（`fixture_proof_m1.result.json`）：只改复制后的
  synthetic Oreo源码；重跑真实extractor+full generator，新增public
  `Weapon.Burst`与新增注册Reader id15的`Techno.ShieldRegen`、注册action id1004
  自动出现；零工具/C#/provider/测试/产品手改。
- **T3 natural（唯一最终）PASS**：`r86-m1-final` 在冻结a1668df/Oreo a6b4367+
  final2 exes上 **exit0，34/34 sections PASS**，`=== ENGINE REGRESSION CHECKS
  PASSED ===`；wrapper wall **1097.04s（18m17s）**，run.json PASSED wall1096.47s。
  两个Rust测试单元均真实重建：integration 420.86s→`a66697cd…` 11/11；core
  565.09s→`a6069412…`。唯一新增测试是新的
  `read_registered_property_exports_registered_host_reads_and_restores_state`
  (+1)：**Pack.All 56 passed/0 failed/7152 filtered**；core raw 6592 passed/
  11基线failed/605ignored（rawExit101仅接受基线11，withinBaseline=true）；
  core total **7208**，merged **6603 passed/11 waived/605 ignored=7219**；
  失败名单与10个历史基线 **diff0**、removed0；parity重生成完全一致
  `00990811…cf33`(198646B)/`036d98ef…ddd28`(7428B)；stamps
  start=afterBuild=end：root `a1668df9036…` clean、Oreo `a6b43674b6…` clean、
  inputs2191、maxMtimeUtc `2026-12-24T19:36:35.8929075Z`。Artifacts
  `artifacts/round86/m1/verify/t3/engine-runs/r86-m1-final`。
- **晚间 M1 验证批结论**：唯一最终 T3 natural PASS + 严格 FRESH fastloop
  (`default19/19`,`AllPacks42/42`) + T1 debug/release PASS + T2双后端 parity
  PASS + consumer/fixture PASS；**M1可执行交付/验证项全部绿灯（本轮验收口径）**。
  不追认中午FAILED；不宣称G15/M2/平台完成。残余缺口照列：legacy手写domain
  models保留未替换；Terrain内部2 routes无public主句柄；复合/派生wire字段与
  大量unbound structural显式deferred；无新增hooks调用点/新动作面。
- **仍未完成/剩余缺口（不宣称G15/M2/平台完成）**：Terrain内部2条可执行route
  无public主句柄；Projectile12/Anim11/Weapon2/Art4复合或派生wire字段与
  结构层大量未绑定字段仍显式deferred；既有Wave4 actions/context ops/hooks
  保留，但本轮未新增hooks调用点或新动作面；手写legacy domain models仍保留
  未删除/替换；M2任意public getter/method/非标量完全未混入。

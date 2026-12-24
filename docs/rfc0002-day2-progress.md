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

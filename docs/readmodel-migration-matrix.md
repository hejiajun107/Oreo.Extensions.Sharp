# RFC 0002 Phase 0 — read-only binding freeze and migration matrix

Status: **Phase 0 inventory complete (2026-12-23)**. RFC 0002 (including its
Operation/EventModel, canonical R21/R22 naming, R23/R24 extension-layer
adapter-owned contract with zero engine-core intrusion, and R25/G11 lightweight
source-routed generic adapter constraints)
is accepted as the mandatory P0 direction. This
document is an inventory of the read-only and operation/event surface that
existed at the freeze; it does **not** claim any item has migrated yet.

- Freeze commit: `0f9828e` (RFC 0002 + README/ROADMAP/RFC 0001/preview notes).
- Canonical direction: [RFC 0002](rfcs/0002-generated-read-models-and-binding-library.md).
- Rule in force: **no new hand-written read-only property, metadata key,
  passenger slot, ABI property id, fake-host mapping, contract-test stub,
  public operation/method wrapper, raw request/result packing or hook/event
  signature** may be added outside the generated ReadModel +
  Operation/EventModel chain. Existing surface is frozen bootstrap/experimental
  and may only be fixed (preserving surface), migrated, or forwarded to
  generated bindings.

## 1. Inventory of hand-written read-only surface at freeze

### 1.1 `OreoProperty` constants (41 total in `specs/abi/native-abi.v1.json`)

| Group | Count | IDs / names | Current engine/read path | Current public consumer | Migration target | Owner |
|---|---:|---|---|---|---|---|
| Legacy core object/scalar ids | 23 | `Type=0`, `Owner=1`, `Category=2`, `Health=3`, `Strength=4`, `HealthPercent=5`, `X=6`, `Y=7`, `Z=8`, `Cell=9`, `Mission=12`, `Target=13`, `Rank=14`, `Ammo=16`, `Cloaked=25`, `TypeNameHash=26`, `Money=82`, `ArmorMultiplier=38`, `FirepowerMultiplier=39`, `SpeedMultiplier=40`, `ROFMultiplier=41`, `WeaponRangeMultiplier=42`, `WeaponRangeExtra=43` | `host_get` hand match arms + `ext_modules` Reader / House economy | `TypedApi.Techno` (Strength/Category/X/Y/Z/Cloaked/TargetReference/TypeReference/TypeNameHash/Cell etc), `House.Credits`, generated Raw constants | ReadModel `TechnoSnapshot` / `HouseSnapshot`; generated bindings; SDK thin compat forwarding | ReadModel + engine provider (platform/engine) |
| R86 generic read-only object properties | 12 | `Experience=15`, `Storage=17`, `Transport=18`, `PassengerCount=19`, `TransportSpaceLeft=20`, `DisguiseType=23`, `DisguiseOwner=24`, `Facing=27`, `TurretFacing=28`, `Armor=29`, `DoorOpen=36`, `Animating=37` | `host_get` IDs 15/17–20/23–24/27–29/36–37 → `ext_modules::read_sim_property` (existing `Reader`); non-OK Reader status → host 4 | `TypedApi.Techno` 12 hand accessors; artifact probes; Rust host contract test `host_get_generic_object_properties_reuse_the_module_reader` | ReadModel Techno/Transport snapshots; provider fills semantic values/status once; generated C# binding + descriptors; remove hand accessors/arms | ReadModel + engine provider (platform/engine) |
| R86 type numeric metadata | 4 | `PassengerCapacity=251`, `SizeLimitBits=252`, `TypeInsignificant=253`, `TypeDontScore=254` | `host_get` arms 251–254 read resolved `ObjectType.passengers/size_limit/insignificant/dont_score` | `TypedApi.Techno.PassengerCapacity/SizeLimit/TypeInsignificant/TypeDontScore`; probes; Rust test `host_get_type_level_techno_metadata_uses_the_resolved_object_type` | ReadModel `ObjectTypeSnapshot` + Techno summary fields; generated binding; replace arms/accessors | ReadModel + engine provider (platform/engine) |
| R86 passenger roster window | 2 constants describing 128 ids | `PassengerSlotFirst=300`, `PassengerSlotCount=128` (ids 300–427) | `host_get` arm 300–427 reads cargo passengers then garrison occupants; absent/zero → status 3 | `TypedApi.Techno.TryGetPassenger`, `GetPassengers`; fake-host harness 45 checks; Rust roster test | ReadModel transport/roster snapshot + batch query (explicit length/capacity/overflow status); generated binding; no manual slot range | ReadModel + engine provider (platform/engine) |

Legacy property ids that are present in the enum but not exposed as a
hand-written `Techno` convenience accessor are still part of the frozen
property/ABI surface (for example modifier stat identifiers) and must be
mapped or explicitly retired in Phase 2.

### 1.2 WASM appendix-7 reader-backed properties (existing, not hand-expanded here)

The existing `ext_modules::Reader` supplies the appendix-7 properties
(including e.g. `Layer`, `LandType`, `Experience`, `Storage`, `Transport`,
`PassengerCount`, `TransportSpaceLeft`, `Disguise*`, `Facing`, `TurretFacing`,
`Armor`, `DoorOpen`, `Animating`). They are already engine semantics and are
the preferred provider source for ReadModel fields. They are **not** a license
to append further `host_get` arms: new fields enter the ReadModel and its
provider instead.

### 1.3 Category-5 resolved type/ART text keys (13 keys)

Engine constant: `EXTENSION_INI_CATEGORY_TYPE_TEXT = 5`;
`EXTENSION_INI_TYPE_TEXT_KEYS` in `Oreo/src/rules/extension_ini.rs`; computed
on read via `RuleSet::type_text_metadata` / `type_text_value` from the resolved
`ObjectType` and bound `ArtRegistry` (`host_ini_value` category-5 branch).

| # | Key | Source | Missing semantics | Migration target | Owner |
|---:|---|---|---|---|---|
| 1 | `Id` | `ObjectType.id` | always present for resolved type | `ObjectTypeSnapshot.id` text view | ReadModel + engine provider |
| 2 | `GroupAs` | `ObjectType::type_selection_key()` (Ares override or id) | resolved fallback | `ObjectTypeSnapshot.group_as` | same |
| 3 | `Name` | `ObjectType.name: Option<String>` raw CSF id | `Missing` when None | `ObjectTypeSnapshot.name` text view + status | same |
| 4 | `UiName` | `ObjectType.ui_name: Option<String>` raw CSF id | `Missing` when None | `ObjectTypeSnapshot.ui_name` | same |
| 5 | `Image` | `ObjectType.image` rules image key | always present | `ObjectTypeSnapshot.image` | same |
| 6 | `Armor` | `ObjectType.armor` | `Armor=none` default present | `ObjectTypeSnapshot.armor` | same |
| 7 | `ArtImage` | `ArtEntry.image: Option<String>` | `Missing` when None/empty/absent ART | `ArtSnapshot.art_image` | same |
| 8 | `Cameo` | `ArtEntry.cameo` | `Missing` when None | `ArtSnapshot.cameo` | same |
| 9 | `AltCameo` | `ArtEntry.alt_cameo` | `Missing` when None | `ArtSnapshot.alt_cameo` | same |
| 10 | `CameoPCX` | `ArtEntry.cameo_pcx` | `Missing` when None | `ArtSnapshot.cameo_pcx` | same |
| 11 | `AltCameoPCX` | `ArtEntry.alt_cameo_pcx` | `Missing` when None | `ArtSnapshot.alt_cameo_pcx` | same |
| 12 | `CameoPicture` | `ArtEntry.cameo_picture` | `Missing` when None | `ArtSnapshot.cameo_picture` | same |
| 13 | `AltCameoPicture` | `ArtEntry.alt_cameo_picture` | `Missing` when None | `ArtSnapshot.alt_cameo_picture` | same |

Current public wrapper: `OreoTypeTextStatus`, `ExtensionContext.TryReadTypeText
(ulong, string, out string)`, `Techno.TryReadTypeText(string, out string)` in
`TypedApi.cs`. These are frozen bootstrap; Phase 2/3 moves strings to
generated ABI-safe views with explicit present/missing/empty status, and
removes the manual key/provider mapping from `extension_ini.rs`.

### 1.4 C1 functional INI alpha (category 4)

| Surface | Current implementation | Gap / migration target | Owner |
|---|---|---|---|
| Category 4 raw feature sections | `EXTENSION_INI_CATEGORY_FEATURE=4`; `retain_feature_sections` stores raw non-empty strings for `[Oreo.Extensions.*]`; `RuleSet::extension_ini_value`; `host_ini_value` category 4 | Typed C1 config ReadModel: declared schema/defaults/ranges/enums, missing-vs-explicit-empty, reload/epoch. Freeze allows bug fixes only within current surface. | ReadModel config module + engine provider (platform/engine) |
| SDK alpha wrappers | `OreoFeatureIniStatus`, `ExtensionContext.FeatureSectionHash`, `TryReadFeatureIni`; `AttachEffectDemo` lazy config read | Replace manual status enum/method mapping with generated config bindings once typed C1 model exists; keep alpha only as experimental bootstrap until then. | SDK facade → generated config bindings |

### 1.5 Other read-only surfaces outside the property/INI matrix

- `Techno.TypeReference` / `TypeNameHash` / `Owner` (legacy properties above).
- `TypeReference`/`ObjectType`/`AnimType` opaque handles and action helpers;
  verbs/actions are **not** read-only bindings and stay in handwritten SDK.
- `House.Index`/`House.Credits` (credits is legacy property 82).
- Generated Raw wire constants/structs (`Oreo.Extensions.Sdk.Raw`,
  `specs/abi/native-abi.v1.json`, `Oreo.Extensions.Sdk.Raw/Raw/Abi.g.cs`) stay
  for existing ABI/wire needs; read-only property descriptors/ids move under
  ReadModel generator ownership in Phase 2.
- Managed fake-host/probe harnesses under ignored artifacts and SDK tests are
  discovery/verification only; they are not a second binding definition and
  must not be extended by hand for new read fields.

### 1.6 Frozen operation, event and hook surface (Operation/EventModel seeds)

| Surface | Count / seeds | Current implementation | Migration target | Owner |
|---|---:|---|---|---|
| `OreoAction` raw action ids | 19 | `specs/abi/native-abi.v1.json` `OreoAction`: `FireWeapon=1000`, `LaunchSuperWeapon=1001`, `SpawnAnim=1002`, `AttachAnim=1003`, `Remove=1004`, `Kill=1005`, `Damage=1006`, `Heal=1007`, `CreateObject=1008`, `SetMission=1009`, `Teleport=1010`, `AddMoney=1015`, `AllowType=1016`, `SetOwner=1017`, `Modify=1022`, `SetVar=1024`, `DetonateWarhead=1026`, `Log=1034`, `Convert=1035` | Operation/EventModel `LocalDeferredAction` descriptors (typed request/result/receipt, generated ids/packing/guards); handwritten engine effect/queue stays | ReadModel/OperationModel + engine effect handler |
| Public `TypedApi` verbs (bootstrap) | Techno: `Heal`, `Damage`, `Kill`, `Remove`, `Teleport`, `FireWeapon`, `ConvertTo`, `PlayAnimation`, `AttachAnimation`, `Modify`; House: `AddMoney`, `LaunchSuperWeapon`, `AllowType`; Context: `SetVariable`, `CreateObject`, `DetonateWarhead` (plus facade indexers/UI submit as separate local/presentation surfaces) | Hand-written signatures/packing in `TypedApi.cs`, forwarding to `QueueAction`/Modify raw paths | Operation/EventModel declarations → generated C# typed methods/requests/results/receipts; SDK may keep thin ergonomic forwarding only (no duplicated ids/packing) | OperationModel + SDK facade |
| D21 GrantCredits | 1 seed `ReplicatedPlayerCommand` (D21 remains **PARTIAL**, UI→copy→authoritative credit grant only; not a general boarding command) | Existing auth/OutList/transport/DoList/dedupe/cap hand-written; public D21 UI submit/probe surface frozen | OperationModel `ReplicatedPlayerCommand` descriptor/proxy with schema/version/issuer/ordering/dedupe/cap and accepted-vs-executed receipt types; engine policy remains handwritten | OperationModel + engine command/auth provider |
| Hook/event/decision ids | 23 hook ids (`HookFrameEnd=1` … `HookProjectileFrame=22`, `HookLaunch=23`; decisions include `HookTechnoReceiveDamage=16`, `HookTakeDamage=17`, `HookTechnoFireAt=18`, `HookBulletDetonate=19`, `HookLogicUpdate=20`, `HookLogicLateUpdate=21`) plus generator-exported typed callbacks | `OreoAbi.Hook*` constants, `[OreoHookBinding]`/`[OreoGlobal]`, generator-emitted `OreoExtensionBase` callbacks and hand-written payload structs | EventModel descriptors plus generated typed payload/result/callback signatures; hooks' engine callsite/timing/chain semantics stay handwritten and tested | Operation/EventModel + engine hook callsite provider |
| UI command surface | existing D21 UI/local command seed (`ui_submit` etc.; presentation/local) | Host `UiSubmit`/typed facade; frozen bootstrap | PresentationOnly operations declared in model where public/typed; engine local UI policy stays handwritten; new **replicated** commands must be modelled, never hand-added | OperationModel + UI handler |

The machine-readable freeze baseline is `specs/readmodel/freeze-baseline.json`;
Run `python tools/readmodel_freeze/check_freeze.py`. It guards the 41
`OreoProperty` ids, 19 `OreoAction` ids, 23 hook ids, 13 category-5 keys and
the roster window against manual additions/changes. Deliberate Phase 2
migration updates the baseline only together with parity evidence.

## 2. Consumer dependency snapshot

| Consumer | Needed semantic data | Current status | RFC 0002 path |
|---|---|---|---|
| Mars `UnitFilterBar` | Own objects' `GroupAs`/type id/image/armor/cameo/PCX/picture presence, insignificance/dont-score, selection/ownership/type grouping | Pure kernel + strict text INI loader (Mars repo, independent); runtime read via bootstrap 251–254/category5 only in probes, not wired into Mars | Generated `ObjectTypeSnapshot`/`ArtSnapshot`/`TechnoSnapshot` bindings; Mars real component consumes generated bindings; no new point APIs |
| Mars `SelectionHighlight` | Selection state, lifecycle/visibility, generic world draw brightness/repaint hook | Pure tracker/formula; host selection/brightness hooks not available | ReadModel selection/relations + future handwritten render hook boundary; not a manual read-only property |
| Mars `BatchBoarding` | Passenger capacity/space/SizeLimit, per-pair `CanEnter` acceptance/reasons, generic replicated player command for boarding | Pure allocator/gesture/session; bootstrap capacity/roster in probes; `CanEnter`/generic UI-originated command not bound | ReadModel transport/relations snapshot + generated binding; handwritten engine relation provider (`Simulation::can_enter_transport`) and generic command channel |
| `AttachEffectDemo` / Kratos-style tracer | Per-object state, damage event, timed modifier, animation lifecycle, C1 typed settings, type/weapon/warhead references | Compile-verified tracer + NativeAOT pack loads and reads C1 override in muted probe; damage-trigger/expiry/parity not exercised | Generated Techno/ObjectType/weapon/warhead/anim models + typed config; handwritten sim contribution/lifecycle backend |

## 3. Migration phases and acceptance evidence

| Gate | Requirement | Current evidence / next action |
|---|---|---|
| G1 Freeze | RFC merged; docs mark R86 read bindings, manual public verbs and D21 GrantCredits bootstrap/frozen; inventory complete; no new manual read fields/ids or public operation wrappers | RFC 0002 (including Operation/EventModel, R21/R22 naming and R23/R24 ownership) accepted; README/ROADMAP/RFC0001/preview.2 notes updated; this matrix + `specs/readmodel/freeze-baseline.json` + `tools/readmodel_freeze/check_freeze.py` committed (`b0cf6ca`; initial freeze `0f9828e`). Freeze baseline covers 41 properties, 19 actions, 23 hooks, 13 category-5 keys, roster 300–427 and categories 0–5; no further manual additions. |
| G2 Generator | Extension-layer adapter-owned Rust ReadModel + Operation/EventModel (R23/R24/R25; outside engine core, zero engine-core edits) + generator producing `Oreo.Extensions.Bindings`, descriptors/assertions/docs/stubs/schema; `--check` in CI; fixture proves add-one-field and add-one-operation only model/adapter+handler+regen | **Provisional scaffold only** (12:00–13:00): `extensions/readmodel/` is the **intended extension-layer canonical home** (do NOT move it into Oreo); 11 read models/75 fields + 18 operations/5 hooks; generator emits 37 checked outputs; 16 tests pass incl both fixtures; `Oreo.Extensions.Bindings` builds 0 warnings with R21 canonical live handles + secondary `*Record` DTOs/internal helpers. **Not yet implemented:** the adapter's provider/source-router module and **R25/G11 `source` descriptor table/generic slot router/snapshot fillers/batching**. Engine core must remain untouched; unreachable fields are deferred or need separately reviewed generic engine API, never per-field engine edits. |
| G3 Migration parity | All existing read-only props/keys/roster/C1 status migrated; 0 behavior/status regression; hand maps removed; fixture field flow proven | Pending Phase 2 (after Phase 1); existing Rust/SDK/probe gates remain baseline. |
| G4 Semantic breadth | Domains audited/covered; batch snapshots; missing/unsupported/overflow/large/zero handles; C1 typed incl missing-vs-empty/epoch | Pending Phase 3; domain modules skeleton exists in Phase 1. |
| G5 Consumer proof | Mars UI + AttachEffect use generated bindings end-to-end without per-feature manual binding | Pending Phase 4; only then new preview advertises generated read-only surface. |

**Evening update (18:00+):** R25/G11 generic source routing is implemented in
the extension-layer adapter: 75 fields carry closed `@source` descriptors
(24 reader, 12 target, 10 type_field, 6 art_presence, 1 house_credits,
2 constant, 9 deferred, 11 computed); generated Rust source tables/fillers/
batch collectors and C# generic-port fillers prove that an existing-source
field adds zero provider code and one custom gap adds one handler. 41
generated outputs pass `--check`; 18 Python tests, 10 Rust router tests and
C# Bindings build pass with zero Oreo edits. **Still open:** a real Oreo
`EngineReadPort` cannot be linked until the existing generic `Reader` read
entry points (currently `pub(crate)` in `sim/ext_modules.rs`) are exported as
a separately reviewed one-time generic engine read API (R24/G10); no
per-field engine accessor may be added. Phase 1/2 acceptance, legacy
migration, real host wiring, G3–G10 and preview.3 remain open.

**Real Oreo port update (20:00+):** `extensions/readmodel-oreo` now implements
`EngineReadPort` for `OreoPort<'a>` over existing public `vera20k-core` APIs
only (integrated checkout; zero Oreo edits); 9 real-fixture tests pass offline.
`ObjectTypeSnapshot`, `ArtSnapshot`, `TransportSnapshot` and `HouseSnapshot`
are fully `Present` on real rules/sim/ART fixtures; 20 Techno Reader fields
read correctly individually. `TechnoSnapshot` remains fallback `Unsupported`
because `door_open` (id 36) has no public accessor and generated fillers abort
on first failed field; per-field optional status (or an approved generic door
read export) and alignment of turret-facing/animating docs are still open.
Host/C# wiring to invoke the Rust port, Phase 2 migration, preview.3 remain
open; no host-facing public surface is claimed generated/complete yet.

**Optional-status update (20:50+):** R7 per-field presence is now generated
for optional Techno fields (`turret_facing`, `door_open`, `animating`):
schema `optional: true`, companions in Rust/C# records/live handles, local
optional failure without aborting aggregate Present, explicit non-Present
status before trusting default values. Real Oreo port tests now report
`TechnoSnapshot` Present with required fields real and optional statuses
explicit (DoorOpen Unsupported, non-turret/non-structure Unsupported, turreted
carrier Present). 20 Python + 11 Rust router + 10 real port tests pass;
Bindings build/freeze OK. Host/C# bridge and migration remain open.

**First host/C# bridge update (21:49):** SDK references generated
`Oreo.Extensions.Bindings`; thin handwritten `HostReadModelPort` forwards
generic Host Get/category-5/Money/constants to generated canonical handles.
Fake-host harness 87/87; managed SDK package bundles Bindings; real muted
NativeAOT probes on debug/release **137/137 checks PASS each** (canonical
Techno/Art/Transport/House values/statuses equal legacy). TypeField/custom in
C# remain Unsupported; old TypedApi/verbs/hooks/D21 still handwritten and
not migrated. Phase 2–4 and preview.3 remain open.

**Phase 2 first read-only migration (22:24):** 22 legacy getters (21 Techno +
House.Credits) forward to generated canonical bindings; 24 duplicate
`OreoProperty` refs removed from TypedApi (residual distinct22 asserted).
Tests 21/21, fake-host273/273, real muted debug/release228/228 each. Residual:
disguise fields, Cell/X/Y/Z/Target/TypeReference, Mission/Rank/Ammo, roster
slots, all handwritten verbs/hooks/D21; frozen engine `host_get` branches
remain as data sources. Not full Phase 2/G3 yet.

**Phase 2 residual scalar migration (23:03):** 11 more legacy getters
(X/Y/Z, Cell, TypeReference, TargetReference, DisguiseTypeReference/Owner,
Mission, Rank, Ammo) moved to appended ReadModel ids23–33, real OreoPort
(public APIs only) and generated forwarding with prior enum/checked/exception
semantics; TypedApi OreoProperty refs 32→21 (distinct22→15). Verification:
21/21 generator tests, real port11/11, fake-host361/361, real muted
debug/release284/284 each. Only roster TryGetPassenger/GetPassengers remains
as deferred read-only; handwritten verbs/hooks/D21/writes and frozen engine
host_get branches remain. Phase2 partial; Phase3/4/preview.3 open.

**Phase 2 typed verbs migration (23:34):** all 16 public typed verbs forward
through generated LocalActionProxy/request/receipts to thin handwritten
HostActionBridge over existing Host Action/Modify; legacy validation/errors/
queued-only semantics preserved; OreoAction refs in TypedApi 15→0 and
QueueAction helper removed. CreateObject/Modify OperationModel parity fields
added (ids/count unchanged). Tests: 22/22 generator, readmodel11/11,
OreoPort11/11, fake-host verb harness239/239, SDK/Bindings builds 0 warnings,
real muted debug/release regression clean. Residual: setters, roster
TryGetPassenger/GetPassengers, D21 GrantCredits, hooks; IReplicatedCommandHost/
IReadQueryHost not bridged; live probe no gameplay verb invocation. Phase2
remains partial; Phase3/4/preview.3 open.

**Phase 2 D21 GrantCredits migration (23:50):** `UiCommands.TryGrantCredits` +
throw wrapper forward through generated ReplicatedCommandProxy/request/
receipt; thin internal HostReplicatedCommandBridge keeps exact legacy native
callback/table guard/fail-closed receipt projection; duplicated raw D21 path
removed from UiCommands. 23/23 generator/guard tests, fake-host94/94,
SDK/Bindings 0 warnings, UiGrantDemo builds; D21 remains PARTIAL and real
T1–T4 smokes not rerun this slice. Residual: roster TryGetPassenger/
GetPassengers, setters, hooks/decisions, IReadQueryHost; Phase3/4/preview.3 open.

**Phase 3 Weapon/Warhead (00:13):** added weapon_field/warhead_field closed
source families and real public-API port resolution; WeaponSnapshot expanded
to14 fields and new WarheadSnapshot14 fields (12 domains/109 fields/43
generated outputs). Real fixture tests prove 105mm/M60 and AP/SA values;
25/25 generator tests, readmodel13/13, OreoPort13/13, Bindings0warn,
freeze/ABI untouched. Arrays/strings/cost/cfg-gated rules remain deferred.

**Phase 3 Projectile/Anim/MapCell (00:40):** closed projectile_field/anim_field/
map_cell_field families with real public-API port reads; Projectile19,
Anim18, MapCell24 fields; total 12 domains/160 fields/5 optional/43 outputs.
27/27 generator tests, readmodel16/16, real OreoPort16/16, Bindings0warn.
SuperWeapon stays deferred (no public stable instance subject handle); other
nullable/array/string fields deferred. Phase2 residual roster/hooks/setters/
read-query, C1 typed, consumer proof/preview.3 remain open.

**Phase 2 roster migration (01:10):** PassengerRoster bounded list model
(subject/slot_first300/slot_count128/passenger_count/[ObjectId;128] +
per-slot statuses) and closed roster_slot generic family; real OreoPort
cargo-then-garrison; SDK TryGetPassenger/GetPassengers forward generated;
manual slot ids removed from TypedApi. 30/30 generator tests, readmodel19/19,
real OreoPort17/17, roster fake-host68/68, Bindings/SDK0warn. No live muted
probe this slice. Remaining handwritten: setters, hooks/decisions, and
C# bridge for weapon/warhead/projectile/anim/mapcell families (Unsupported);
C1 typed, Phase3/4, preview.3 open.

**Phase 2 modeled hook/EventModel migration (01:31):** 5 modeled hooks
(FrameEnd/ObjectCreated/TechnoUpdate/TechnoReceiveDamage/TakeDamage) migrate
to generated Bindings Events payloads/results/delegates/HookIds; generator
dispatch uses generated records; SDK keeps legacy *Call overrides via bounded
LegacyHookBridge; frozen ABI schema/Raw unchanged. 34/34 tests, 70/70
sample/pack builds, fake hook harness126/126 PASS. Unmodeled hooks, setters,
new-family C# bridges, C1 typed, Phase3/4/preview.3 remain open.

**Phase 3 C1 typed (02:50):** feature INI missing-vs-explicit-empty engine
side channel + `ExtensionIniState`; Host category4 NUL Empty marker (ABI
unchanged); SDK typed FeatureIni schema/range/enum/default/empty policies
and additive OreoFeatureIniStatus.Empty. Tests extension_ini20/20, real Host
contract3/3, ini regressions104/104, save_codec10/10, managed harness111/111,
generator34/34, freeze/ABI OK. Not yet rebuilt into exe or real muted tested;
explicit-Empty save/reload persistence, epoch reload API and generator-emitted
typed schemas remain open.

**C1 typed validated (03:42):** real muted debug+release probes prove
Found/Empty/Missing; natural r86-c1-final PASS (core6589/integration10/merged
6599/Pack.All55 filtered7150, diff0, parity same); strict FRESH full fastloop
default19/19 and AllPacks42/42, 0 warnings/errors, new pack pins. Pending:
explicit-Empty binary persistence, epoch reload API, generator-emitted typed
schemas, Phase4 consumer proof/preview.3.

**C1 explicit-Empty persistence (05:00):** trailing IniFile.feature_state +
layout id 0xE621A2A9; new saves preserve Empty/Value/order, old saves values
intact/cleared keys Missing; tests extension_ini21, save_codec10, roundtrip1,
migration13 pass + same3 known baseline failures as clean HEAD. WASM layout
pin/new-target fixture/epoch reload test and rebuilt-exe gates pending.

**C1 persistence gates (05:45):** debug89026bbd/release9b8424ef built+real
muted probes PASS; natural r86-c1-persist-final PASS (core6591/11/605=7207,
integration10, merged6601/11/605=7217, Pack.All55/0/7152, failed diff0,
parity same); strict FRESH full fastloop default19/19 (59.55s) AllPacks42/42
(137.35s). WASM pin/new-target fixture/epoch reload/Phase4/preview remain.

**Phase 4 AttachEffect generated/typed consumer proof (06:04):** sample uses
typed FeatureIniSchema + canonical generated hooks/canonical Techno/Transport/
House reads; pack cbcdd5b0; 8 real muted probes PASS (4 config variants ×
debug89026bbd/release9b8424ef), 128/128 canonical lines Present; managed
config harness201/201. No damaging hit → actual attach/modify/anim/expire and
LAN/save/replay/CoreCLR parity still unproven; Mars UI unwired; Weapon/
Warhead/Projectile/Anim/MapCell C# host bridges Unsupported; preview pending.

**Real damage-triggered AttachEffect lifecycle (06:10):** artifact trigger
using typed generated Damage(1) on debug89026bbd+release9b8424ef proves real
Health800→799, queued, accepted Modify+AttachAnimation, ticks, expire/Stacks0
in muted 120-frame clients; typed config overrides Valid. Limits: no
independent readback of effective multiplier/animation; single-client only;
no LAN/save/replay/CoreCLR parity; minimal tracer not full Kratos/Mars UI.

**Phase4 Mars UnitFilterBar pure-core generated-binding proof (06:23, scoped):**
artifact pack dd60a7d4 compiles unmodified Mars UnitFilterBarCore/Presenter/
CameoResolver/UiPalette read-only + probe reads generated Bindings.Techno/Art
live; debug89026bbd/release9b8424ef exit0/audio0/clean, 62/62 identical tagged
lines, four Techno/Art Present; Mars grouping/filtering/layout/cameo-priority/
presenter cache/pure deselect intent output real. Not proven: rendered or
click-driven UI, local-player identity binding, GroupAs merging, real cameo
assets/draw, engine Deselect/selection/highlight/brightness/commands; adapter
supplied local owner, opaque keys/cameo names, viewport. Partial G5 only.

**Single read-model provider + lifecycle (12:25):** one `HostReadModelRouter`
installed once in generated `ReadModelRuntime.Port`; per-context leases shared
per runtime/port; ambient scope routing; unique-active fallback; closed/
ambiguous fail closed; generated shutdown/reinit/partial-init release-before-
null; stale scopes never fall through. Verified 36/36 guards, SDK 0 warnings,
real generated-runtime fake-host lifecycle harness194/194, hook regression
126/126, all70 sample/pack builds; real muted spots BindingsProbe16165508 C1
Found/Empty/Missing and AttachEffectDemo cdd5d597 canonical16/16 Present.
Strict FRESH fastloop on fix: default19/19 (42.05s), AllPacks42/42 (118.23s),
0 errors; AllPacks build logs 0 warnings, default 13 pre-existing RS2008 only;
CI on60edc30 success.
Limits: unscoped direct reads with >1 active runtime fail closed; abandoned
non-null context without Release remains active; Rust OreoPort not sole
cross-language provider; numeric new-family C# routing still Unsupported.

No Phase 1/2/3/4 item is claimed complete until its evidence exists in the
repository and the generator/tests pass.

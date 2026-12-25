# Roadmap

This roadmap follows [RFC 0001](rfcs/0001-generic-extension-bindings.md) and is
driven by two demanding consumers: the Mars UI suite and a Kratos-style
`AttachEffect` extension. Dates are intentionally omitted; each slice is
finished when it builds, is tested and unblocks its consumer.

> **2026-12-23 architecture direction — RFC 0002 is now the P0 gate for all
> read-only bindings AND public operation/method bindings.** The
> `0.1.0-preview.2` point bindings (12 extra `Techno` properties, type numeric
> ids 251–254, category-5 metadata keys, the passenger roster and C1 alpha),
> the hand-written public verbs/actions in `TypedApi`/Host and the D21
> GrantCredits prototype are **bootstrap/experimental and frozen for
> expansion**. Do not add another hand-written read-only property, key,
> roster slot, ABI property id, fake-host mapping, public method wrapper, raw
> request/result packing or hook/event signature. Both read data and
> operations MUST move to the generated chain: Rust semantic **ReadModel +
> Operation/EventModel** → generated, domain-module-aligned C# binding library
> **`Oreo.Extensions.Bindings`** → thin handwritten `Oreo.Extensions.Sdk`
> ergonomics. Slice 1–4 consumer work below is gated on this P0 migration.
> Public names follow RFC 0002 R21: generated read-only properties/methods
> live on canonical engine/SDK domain types (`Techno`, `House`, `ObjectType`,
> `MapCell`, ...); blanket `*Snapshot` names are not the primary mod API.
> Point-in-time/batch DTOs use explicit secondary `*Record`/`*Data` names,
> and generator `*Fields`/`Fake*Host`/descriptor helpers stay internal/test-only.
> Per RFC 0002 R23/R24, the canonical ReadModel/OperationModel declarations
> and provider live together in an **extension-layer adapter crate/module**
> (for example `extensions/readmodel` + its provider module), OUTSIDE the Oreo
> engine core. They may depend on engine-exported generic APIs; engine core
> MUST NOT contain/depend on this binding layer or be annotated/edited per
> field. Do not move `extensions/readmodel` into the engine: it is the intended
> extension-layer home and gains the provider/source-router there.
> R25: the provider is a small generic extension adapter over engine-exported
> Reader/rules/ART/config APIs plus a `source` descriptor table, not a
> hand-written per-field trait/class. Existing-source fields need zero
> provider code; only genuinely new adapter-derivable semantics register one
> custom source function inside the adapter (never engine core).
> See [RFC 0002 — Generated read models and dedicated binding library](rfcs/0002-generated-read-models-and-binding-library.md).

### Primary success measure — extensibility, not sample completion (RFC 0002 R26 / G12)

The deliverable of this P0 is **not** complete AttachEffect, complete Mars UI
or preview.3; those are pressure tests/follow-up product work. The deliverable
is that, inside already-supported semantic domains, operations, hooks/events/
decisions, config/state schema and general primitives, **new features can be
implemented by changing only the extension pack**, with zero edits to Oreo
engine core, native/CoreCLR bridge, SDK, Bindings, generators or public
ABI/ID tables. The measurable flows are:

- new feature composed from supported primitives → extension pack C#/INI only;
- new read field backed by an existing public/registered source → extracted
  automatically from Oreo source/API/registry; rerun extractor+generator.
  Do NOT hand-copy it into `readmodel/src/techno.rs`/`anim.rs`/etc. Only true
  semantic differences/new non-public data go into a thin overlay/provider.
- new operation using an existing effect/queue/network mechanism →
  OperationModel declaration + existing generic handler/registration +
  regenerate (no C# wrapper/ID/packing edits);
- new consumer of any engine-supported hook/event/decision → generated typed
  callback, no SDK patch;
- mod-specific config keys/schemas and `[SaveField]` state belong in mod code;
  SDK supplies generic typed frameworks, not a per-mod generated class;
- missing platform capability → report a reusable **general primitive** gap
  (selection, drawing/brightness, input gestures, generic replicated command,
  generic read API, etc.), never add a named AttachEffect/Mars/feature binding.
- **instance API shape**: the SDK domain handles `Oreo.Extensions.Techno`,
  `Oreo.Extensions.House`, `Oreo.Extensions.ObjectType` (and approved siblings
  returned by `ExtensionContext`) are the **single mod-facing primary types**;
  they expose generated read-only live properties and generated instance
  methods returning typed receipts/results (`tank.Heal(50)`,
  `tank.SetMission(MissionType.AreaGuard)`, `house.AddMoney(100)`). Generated
  `Bindings.Techno`/`House` handles and static proxy classes with explicit host
  parameters are internal/hidden low-level plumbing, never the normal
  mod-author API or a second public `Techno` (R27/G13).
- **semantic types**: enum/flag/handle-backed properties and methods use
  semantic C# types (`MissionType`/`VeterancyRank`/`ModifierStat`/
  `ModifierOp`/`ObjectId`/`HouseId`/`MapCell`/`AnimTypeId`), never raw wire
  bytes/ints/longs; normal API/docs show `MissionType.AreaGuard`, not `11`
  (R28/G14). Raw integers belong only in generated Raw ABI/wire codecs.
- **no hand-enumerated model (R29/G15)**: source extractor + bulk generation
  must populate all automatically discoverable public classes/fields/getters/
  methods/enums/actions/hooks in one run; hand-written annotated domain `.rs`
  files (the current 13 models/166 fields) are frozen legacy transition debt
  and must be deleted/replaced after extractor parity. Handwriting is allowed
  only for a thin non-replicating overlay, genuinely new non-public
  providers/effects, complex handlers and tests.

Review tracks `platform_changes_per_feature = 0` inside covered surface and
checks that missing gaps are general primitives. Scoped AttachEffect/Mars
evidence is useful only insofar as it demonstrates this; do not keep a sprint
open for full sample feature parity or preview packaging.

## P0 — Generated ReadModel + Operation/EventModel + dedicated binding library (RFC 0002, mandatory)

- [x] **Phase 0 — Freeze the wrong growth path (immediate):** no new manual
      read-only bindings/ids or hand-written public operation/method wrappers;
      mark R86 point bindings, C1 alpha, existing TypedApi verbs and D21
      GrantCredits as bootstrap/experimental in docs; inventory existing read
      and operation/event surfaces and consumers. D21/release fixes may
      continue only within the frozen surface (new replicated operations must
      be declared in OperationModel or get a written waiver).
- [ ] **Phase 1 — Contract + generator:** create the module-aligned Rust
      ReadModel and Operation/EventModel contract/provider boundaries in the
      **extension-layer adapter crate/module as single source of truth
      (R23, outside engine core)**; build the generator over that
      source/exported schema; create generated `Oreo.Extensions.Bindings`
      (domain-split files, no hand-written read or method mappings); generator
      `--check` in CI; fixture field AND fixture operation regenerate fully.
      Establish the canonical R21 public naming map and generated members on
      domain types; no `*Snapshot` primary names; helper/fake-host types
      internal/test-only. Complete the extension-layer
      `extensions/readmodel/` home with the provider/source-router adapter;
      do NOT relocate it into Oreo and do not keep a second copy in engine/SDK.
      Keep the adapter/provider separate from engine core types (R24); zero
      per-field annotations/accessors in engine internals; implement a generic
      source-routed provider inside the adapter (R25), not per-field trait
      methods.

> **Phase 1 provisional scaffold status (12:00–13:00 iteration):** a working
> generator chain and provisional public scaffold landed: 11-domain Rust
> `extensions/readmodel` contract + 18-operation/5-hook Operation/EventModel,
> generator `--check`, 16 fixture/validation tests (add-field + add-operation),
> generated `Oreo.Extensions.Bindings` with R21 canonical live-handle names
> (`Techno`/`House`/`ObjectType`/`MapCell`/…), secondary `*Record` DTOs,
> internal helpers, generated schemas/docs, and CI checks. Per **R23/R24/G9**
> this `extensions/readmodel/` is the **intended extension-layer canonical
> home**, not something to relocate into engine core; it still lacks the wired
> provider/source-router adapter, so Phase 1/2 acceptance remains open. No
> engine provider/edit is required or allowed for per-field exposure; these
> generated types are not yet the public mod API.
>
> **Evening update (18:00+): R25/G11 generic source-routed adapter landed
> inside the extension layer.** Every ReadModel field now declares one closed
> `@source` descriptor (`reader`, `type_field`, `art_presence`,
> `house_credits`, `constant`, `target`, `custom`, `deferred`, `computed`)
> and the generator emits Rust source tables + snapshot fillers/batch
> collectors and C# generic-port fillers (41 checked outputs; 75 fields; 9
> genuinely unreachable fields explicit `deferred`→`Unsupported`, never
> zero). The handwritten adapter is one small generic `Adapter` over a closed
> `EngineReadPort` family plus a custom-source registry—no per-field provider
> trait/class. Verified: generator `--check`, 18 Python fixture/validation
> tests (existing-source field adds zero provider code; one custom gap adds
> one handler; operation fixture), 10 Rust router/batch/status tests, C#
> Bindings build 0 warnings/errors; no Oreo engine edit. **Still open:** a
> real Oreo `EngineReadPort` is not linked because the generic `Reader` read
> entry points are `pub(crate)` in `Oreo/src/sim/ext_modules.rs`; per R24
> fields not reachable through exported APIs remain deferred until a
> separately reviewed generic engine read export is approved, and no
> per-field engine accessor may be added. Phase 1/2, Phase 2 legacy
> migration, real host wiring and preview.3 remain open.
>
> **Real Oreo public-API port (extension layer, 20:00+):** companion crate
> `extensions/readmodel-oreo` implements `OreoPort` over **existing public
> `vera20k-core` APIs only** (integrated checkout build, not default public
> CI; zero Oreo edits). Offline `cargo test`: **9/9 PASS** against real
> rules/simulation/ART/house fixtures. Real snapshots are **Present** for
> `ObjectType` (all 10 fields), `Art` (all 6 cameo-family presence fields via
> public resolvers), `Transport` (counts/capacity/space/roster constants) and
> `House` credits; real `Techno` reads pass individually for 20 fields
> (owner/category/health/strength/health%/experience%/storage/transport/
> passengers/capacity/SizeLimit/flags/cloak/facings/armor/animating/type hash).
> **Exact remaining blockers:** `TechnoSnapshot` still falls back because
> `door_open` (Reader 36) has no public accessor (`GameEntity::door_phase` is
> `pub(crate)`), and the all-or-nothing filler aborts on that first failed
> field; per-field optional status is needed or a separately reviewed generic
> door read export. Also docs for turret-facing/animating say `0`/`false`
> where real Reader returns `Unsupported` on non-turret/non-structures (must
> align semantics, no fake defaults). No host/C# wiring invokes `OreoPort`
> yet; existing Host Get/SDK/ABI/generator untouched. Phase 2 migration,
> Operation wiring, C1 typed, consumer proof and preview.3 remain open.
>
> **Optional per-field status landed (20:50+):** ReadModel syntax now supports
> `@optional` + explicit `@status_of` companion storage; Techno
> `turret_facing`, `door_open`, `animating` are optional with generated
> `TurretFacingStatus`/`DoorOpenStatus`/`AnimatingStatus` on Rust snapshots,
> C# records and live handles. Optional read failures stay local (default
> value only when status != Present), required fields keep all-or-nothing
> fallback, and aggregate `Present` means all required fields succeeded.
> Real `OreoPort` fixture now yields **TechnoSnapshot Present** (e.g. health
> 150, required fields populated; turreted carrier TurretFacingStatus Present,
> DoorOpenStatus Unsupported; non-structure AnimatingStatus Unsupported;
> structure AnimatingStatus Present). Verified: generator 41 outputs
> `--check`, **20 Python tests**, **11 Rust router tests**, **10 real Oreo
> port tests**, Bindings build 0 warnings, freeze OK. Remaining: real
> host/C# bridge invoking the Rust port, Phase 2 migration, active-structure
> animating=true path, Operation wiring/C1 typed, consumer proof, preview.3.
>
> **First real generated C# host bridge (21:49):** SDK now references
> `Oreo.Extensions.Bindings` and binds a handwritten thin `HostReadModelPort`
> over existing Host callbacks (no engine edits): generic Reader Get,
> category-5 ART presence, House Money/credits, roster constants; arbitrary
> type-hash numeric fields remain honest `Unsupported`. Managed fake-host
> harness **87/87 PASS**; generation-fixed SDK nupkg bundles Bindings DLL;
> all 28 non-pack samples build. Real muted NativeAOT probe on both existing
> debug `cc9e23c7…` and release `8a35982d…`: canonical
> `Oreo.Extensions.Bindings.Techno/Art/Transport/House` values match legacy
> Host reads and statuses exactly (**137/137 checks PASS each**, exit0/180
> frames/audio0/clean unload), including CAPOWR armor8/insignificant Present,
> AMCV capacity9/SizeLimit3.5/spaceLeft9/Door Present0/Animating Unsupported,
> Art cameo flags and credits 5000. Still handwritten legacy APIs remain
> untouched; TypeField/custom C# sources Unsupported; last-wins process-wide
> port binding; Phase 2 migration, Rust-port invocation from C#, Operation
> wiring, C1 typed, consumer proof and preview.3 remain open.
>
> **Phase 2 first read-only migration slice (22:24):** **22 legacy getters**
> (21 `Techno` read-only properties + `House.Credits`) now forward through
> generated canonical `Bindings.Techno`/`Bindings.House`, preserving legacy
> signatures, unbound failures, exact frozen error messages, optional
> `*Status` gating (Unsupported throws, never defaults), aggregate failure
> propagation and overflow behavior. 24 duplicated `OreoProperty` references
> removed from `TypedApi.cs` (56→32; distinct 41→22). Generator/fixture tests
> **21/21 PASS** incl. forwarding/residual architecture guard; SDK/Bindings
> builds 0 warnings; all 42 `Pack.*` + non-pack samples build; fake-host
> **273/273**; real muted probes debug+release **228/228 checks PASS each**
> (exit0/180 audio0 clean unload). Residual manual read-only surface: disguise
> fields, Cell/X/Y/Z/Target/TypeReference, Mission/Rank/Ammo, roster 300–427,
> and handwritten verbs/hooks/D21 remain for later Phase 2 slices; engine
> `host_get` branches still frozen data sources. Process-wide last-wins port
> and required aggregate all-or-nothing caveats documented; Phase 3/4 and
> preview.3 remain open.
>
> **Phase 2 residual scalar migration (23:03):** appended `TechnoSnapshot`
> ids 23–33 (no reorder): disguise type(reference optional)/owner, packed
> cell ref, X/Y/Z leptons/exact-Z, TargetReference, Mission raw, Rank, Ammo,
> TypeReference; **all 11 now read from real OreoPort via existing public
> APIs** (no engine edits). `TypedApi` getters forward to generated bindings
> preserving exact enum validation/messages, checked casts, raw values,
> optional disguise status gating and House/Cell wrappers; residual
> `OreoProperty` refs 32→21 (distinct 22→15). Verified: generator 41 outputs
> `--check`, 21/21 tests, readmodel 11/11, real OreoPort **11/11**, SDK build
> 0 warnings; fake-host **361/361**, real muted debug/release probes
> **284/284 PASS each** (exit0/180/audio0/clean). Deferred read-only residual:
> only `TryGetPassenger/GetPassengers` roster accessors; handwritten verbs,
> hooks/D21, writes, and frozen engine `host_get` branches remain. Phase 2
> not yet fully closed; Phase 3/4/preview.3 open.
>
> **Phase 2 typed verbs migration (23:34):** all **16 public typed verbs**
> (House AddMoney/LaunchSuperWeapon/AllowType; Techno Heal/Damage/Kill/Remove/
> Teleport/FireWeapon/ConvertTo/PlayAnimation/AttachAnimation/Modify; Context
> SetVariable/CreateObject/DetonateWarhead) now forward through generated
> `LocalActionProxy` request/receipt types to a thin handwritten
> `HostActionBridge` over existing Host Action/Modify callbacks. Old public
> signatures, validation, foreign/unbound failures, exact rejection messages
> and queued-only Accepted/Refused receipts preserved; all 15
> `OreoAction.<...>` references and legacy `QueueAction` helper removed from
> TypedApi. OperationModel parity extensions only: CreateObject adds required
> house param; Modify adds optional source and accepts any frames/group
> (ids/names/count unchanged). Verified: generator 41 outputs `--check`,
> 22/22 generator tests, readmodel 11/11, real OreoPort 11/11, SDK/Bindings/
> probe builds 0 warnings, freeze OK; fake-host verb harness **239/239 PASS**
> (raw Action/Modify tuples + edge/rejection/queued-only cases); real muted
> debug+release regression exit0/180/audio0/clean. Residual handwritten:
> property setters, roster TryGetPassenger/GetPassengers, D21 GrantCredits,
> hook callbacks; IReplicatedCommandHost/IReadQueryHost not bridged yet;
> live probe does not invoke gameplay verbs (parity via fake-host harness).
> Frozen engine `host_get` branches remain data sources; Phase 2 still partial.
>
> **Phase 2 D21 GrantCredits generated proxy (23:50):** `UiCommands.
> TryGrantCredits`/throw wrapper now forward through generated
> `ReplicatedCommandProxy.SubmitGrantCredits` + `GrantCreditsOpRequest/
> Receipt` (tentative Accepted/Refused, never sync Executed), bridged by thin
> internal `HostReplicatedCommandBridge` to the unchanged native D21 submit
> callback; duplicated D21 raw packing/table guard removed from UiCommands.
> Legacy public receipt fields/Detail/Reserved/fail-closed classification,
> local amount 1..500 precedence and exact throw message preserved; target
> house is semantic-only (legacy callback no target slot). Verified: generator
> 41 outputs `--check`, **23/23** generator/guard tests, SDK/Bindings 0
> warnings, UiGrantDemo builds; fake-host callback/receipt parity harness
> **94/94 PASS**. D21 remains **PARTIAL**; existing real CoreCLR/NativeAOT
> T1–T4 smokes not rerun in this slice; roster accessors, setters, hooks,
> IReadQueryHost, Phase 3/4 and preview.3 remain open.
>
> **Phase 3 Weapon + Warhead semantic breadth (00:13):** new closed generic
> source families `weapon_field`/`warhead_field` with `WeaponField`/
> `WarheadField` enums and generic `EngineReadPort::read_weapon_field`/
> `read_warhead_field` (mirrored in C# internal port/router; no per-field
> methods). `WeaponSnapshot` 14 fields (real damage/range-leptons/rof/burst/
> speed/minimum-range/ambient/rad/warhead+projectile FNV refs/no-money flags;
> ids0–4 preserved), new `WarheadSnapshot` domain 14 fields (spread/inset/
> percent/InfDeath/6 flags/prone). Real OreoPort resolves by public
> `RuleSet::weapons_iter()/warheads_iter()` and public fields only; real
> fixture tests verify 105mm/M60 and AP/SA values, unknown→Missing. ReadModel
> now **12 domains / 12 models / 109 fields / 4 optional**, **43 generated
> outputs**; verification `--check`, **25/25** generator tests, readmodel
> **13/13**, real OreoPort **13/13**, Bindings build 0 warnings, freeze/ABI
> untouched, zero Oreo edits. Deferred: strings/lists/Ammo cost/Phobos
> cfg-gated rules, Warhead `Verses[11]` array/house masks; Phase3/4,
> remaining Phase2 roster/hooks/setters/read-query and preview.3 open.
>
> **Phase 3 Projectile/Anim/MapCell breadth (00:40):** added closed generic
> `projectile_field`(16)/`anim_field`(16)/`map_cell_field`(21) families and
> real public-API OreoPort reads: ProjectileSnapshot 19 fields
> (type/position/velocity/speed/damage/warhead hash/timers/source/bridge/
> track; owner optional Unsupported never inferred), AnimSnapshot 18 fields
> (type/absolute world coords/frame/step/delay/rate/loop/end/z/draw flags/
> inactive/paused/completed), MapCellSnapshot 24 fields (dimensions/land/
> slope/template height/level/zone/walk/build/overlay/bridge/final tile).
> Model now **12 domains / 160 fields / 5 optional / 43 generated outputs**,
> schema `d79b5c02…`. Verified: `--check`, **27/27** generator tests,
> readmodel **16/16**, real OreoPort **16/16** incl real projectile/anim/
> terrain fixtures, Bindings build 0 warnings, freeze/ABI untouched, zero
> Oreo edits. **SuperWeapon remains deferred** (no public stable per-instance
> subject handle; filtered identity-less views only). Other deferred:
> nullable/array/string fields; Phase2 roster/hooks/setters/read-query,
> C1 typed, consumer proof/preview.3 remain open.
>
> **Phase 2 roster migration (01:10):** final read-only residual migrated:
> bounded list ReadModel `PassengerRosterSnapshot` (6 fields incl fixed
> `[ObjectId;128]` + per-slot status array; new `roster_slot` closed generic
> source family) → canonical `PassengerRoster`/Record; real OreoPort reads
> public cargo-then-garrison order (absent/out-of-range/zero→Gone); SDK
> `TryGetPassenger/GetPassengers` forward to generated binding with public
> signatures/cap128/negative-index/zero/failure semantics preserved and all
> manual slot constants/arithmetic removed. Model now **13 models / 166
> fields / 45 generated outputs**, schema `90b8f041…`. Verified `--check`,
> **30/30** generator tests, readmodel **19/19**, real OreoPort **17/17**
> (incl. real cargo+garrison + garrison-only fixtures), fake-host roster
> harness **68/68**, Bindings/SDK builds 0 warnings, freeze/ABI untouched,
> zero Oreo edits. HostReadModelPort additions for weapon/warhead/projectile/
> anim/mapcell families are honest Unsupported (C# TypeField/native bridge
> still open); no live muted probe this slice (nonempty roster covered by
> real OreoPort/fake-host). Hooks/decision callbacks, setters, C1 typed,
> Phase3/4 and preview.3 remain open.
>
> **Phase 2 modeled hook/EventModel migration (01:31):** all 5 modeled hooks
> (FrameEnd, ObjectCreated, TechnoUpdate, TechnoReceiveDamage, TakeDamage)
> now use generated `Oreo.Extensions.Bindings.Events` payload/result/delegate
> and `HookIds` in `OreoExtensionGenerator` dispatch (native ABI decode →
> generated records → generated result writeback). SDK keeps legacy
> `ref *Call` overrides + `OnFrame(long)` plus adds canonical record
> overloads; one bounded internal `LegacyHookBridge` translates records ↔
> frozen Raw `*Call` fields. Decision baselines/Handled/HasResult/chain/D11
> latch preserved. **ABI schema/Raw restored unchanged** (no struct removed);
> freeze/abi_gen checks OK. Verified: 45 generated outputs `--check`, **34/34**
> generator/architecture tests, Bindings/SDK/Generators builds (0 errors),
> **70/70** sample/pack projects build, managed fake-host hook harness
> **126/126 PASS**. Unmodeled hooks remain handwritten residual; C1 typed,
> setters, C# bridges for new field families, Phase3/4, natural/fastloop and
> preview.3 remain open.
>
> **Nightly consolidated gates (02:00):** natural `r86-rfc2-night-final`
> **PASS** on frozen root `cecebe5` / Oreo `9511da1` (exit0, 34/34, wall
> 1089.24s): core **6585/11/605=7201**, integration rebuilt **9/9**
> (incl. roster), merged **6594/11/605=7210**, Pack.All **55/0/7146**,
> failed-name diff0, parity identical, stamps clean. Full managed fastloop
> from frozen source (no SkipBuild): default **19/19 PASS** (55.43s),
> AllPacks **42/42 PASS** (126.58s), rebuild 18 native +11 CoreCLR packs +
> SDK/Raw/Generators/Bindings +6 probes; only warning diagnostics were 13
> pre-existing analyzer RS2008 in Generators. Strict `-RequireFreshHost`
> remains a mechanical exe-mtime STALE vs regenerated `Raw Abi.g.cs`
> (Oreo/ABI content unchanged; exes untouched), so fastloop is recorded as
> **managed compile/probe parity only, host=STALE**, not native ABI/runtime
> revalidation. Rebuilt packs/assemblies have new hashes (see internal
> nightly evidence); old CoreCLR pins are superseded. C1 typed, Phase4
> consumer proof, preview.3 and remaining residuals are still open.
>
> **Phase 3 C1 typed functional config (02:50):** engine now distinguishes
> extension feature-key **Missing / Empty(explicit `Key=`) / Value(raw)**
> through normal/Ares parsing, `$Include`, `$Inherits`, child sections,
> rules/lang/mode/map overlays and processed projection via a feature-only
> side channel; native entries/CRC/SaveToPipe layout unchanged, categories
> 0–3 keep native empty-dropping. New `ExtensionIniState`/
> `RuleSet::extension_ini_state`; Host IniValue category4 encodes explicit
> Empty as one-byte NUL marker (missing=0, values raw UTF-8) with no ABI
> change. SDK adds additive `OreoFeatureIniStatus.Empty` + `FeatureIni.cs`
> typed schema/key helpers (`Bool/Int/Long/Enum/String`, defaults/required/
> ranges/enums/empty policies, explicit `Empty/Invalid/Host*` statuses;
> invalid/host failures never fall back to defaults). Verified: extension_ini
> **20/20**, real Host contract **3/3**, ini parser regressions **104/104**,
> save_codec **10/10**, check lib+tests exit0, managed harness **111/111**,
> generator 34/34, freeze/ABI unchanged, SDK build 0 warnings. **Not yet
> rebuilt into exe/clients or tested on real muted client**; save/reload of
> explicit Empty marker and scenario/epoch reload API remain pending; typed
> schemas are handwritten SDK descriptors not yet generator-emitted.
>
> **C1 typed rebuilt and validated (03:42):** debug `dac7aacd…` &
> release `848ba2f0…` rebuilt from clean Oreo `ee50f36`; real muted hidden
> probes on both (map override `Label=HelloMars, Count=7, EmptyKey=`) return
> `Found HelloMars/7`, **`Empty empty_len=0`**, **`Missing`**, exit0/180
> frames/audio0/clean unload. Natural `r86-c1-final` **PASS** (34/34;
> core **6589/11/605=7205** +4 rules tests → extension_ini20; integration
> rebuilt **10/10**; merged **6599/11/605=7215**; Pack.All **55/0/7150
> filtered**; failed diff0; parity identical). Strict `-RequireFreshHost`
> full fastloop default **19/19 FRESH** (55.02s) and AllPacks **42/42 FRESH**
> (140.67s), 0 warnings/errors, 18 native +11 CoreCLR packs +6 probes rebuilt
> & passing (checks 27/116/94/98/305/452); new pins recorded (Pack.All native
> `78a7464c…` 1,547,264B; CoreCLR Pack.CoreClr `c2053f77…`; UiGrantDemo
> `300b5d6e…` unregistered). Still pending: explicit-Empty binary save/reload
> persistence, epoch reload API, generator-emitted typed schemas, Phase4
> Mars/AttachEffect consumer proof, `ext_native.rs` split, next preview.
>
> **C1 explicit-Empty binary persistence (05:00):** Oreo snapshot serialization
> now carries a trailing `IniFile.feature_state` for feature-authored key
> order + explicit-empty keys; decoder validates/reattaches it and older saves
> decode through previous layouts with values intact (cleared keys read
> `Missing`). Traced layout id bumped to `0xE621_A2A9`; native entries/CRC/
> SaveToPipe payload untouched. Verified: extension_ini **21/21**, save_codec
> **10/10**, ini roundtrip **1/1**, `snapshot::migration` **13 passed / 3
> baseline WAIVED failures identical to clean HEAD** (those 3 are in the known
> 11-test baseline; clean HEAD probe reproduced identically). Follow-ups:
> regenerate browser/WASM `VERA20K_SNAPSHOT_LAYOUT`, add a new-target frozen
> fixture, scenario/epoch reload test; **rebuild exe and rerun natural/full
> fastloop for persistence source** is pending (current `dac7aacd…`/
> `848ba2f0…` are pre-persistence C1 candidate).
>
> **C1 persistence gates PASS (05:45):** rebuilt debug `89026bbd…` @05:12:01
> and release `9b8424ef…` @05:21:48 from clean Oreo `08a8a64`; real muted
> probes on both PASS (Found/HelloMars/Count7, Empty len0, Missing len0,
> exit0/180/audio0/clean). Natural `r86-c1-persist-final` **PASS** (34/34;
> core **6591/11/605=7207** (+2: ini roundtrip + extension_ini authored
> order/revival; extension_ini21); integration **10/10**; merged
> **6601/11/605=7217**; Pack.All **55/0/7152 filtered**; failed names same
> baseline11 incl. the 3 known migration failures, diff0; parity identical;
> stamps clean). Strict `-RequireFreshHost` full fastloop on release
> `9b8424ef…` + bridge `521e6f93…`: default **19/19 FRESH** (59.55s),
> AllPacks **42/42 FRESH** (137.35s), SDK/packs/probes rebuilt, checks
> 27/116/94/98/305/452. WASM layout pin/new-target frozen fixture/epoch
> reload test remain; Phase4 consumer proof, ext_native split, next preview
> still open.
>
> **Phase 4 AttachEffect generated/typed consumer proof (06:04):** public
> `AttachEffectDemo` now reads config through typed `FeatureIniSchema`
> (`AttachEffectConfig.cs`: Enabled/DurationFrames/FirepowerFixedPoint/
> AnimationIndex/EmptyPolicy; Missing+UsedDefault, explicit-empty policy,
> Invalid/host failures never typed defaults) and overrides canonical
> generated hook payloads; `OnTechnoUpdate` reads generated canonical
> `Bindings.Techno` snapshot/live, `Transport`, `House` and logs truthful
> statuses. NativeAOT pack `cbcdd5b0…`; **8 real muted probes PASS** (4
> config variants × debug `89026bbd…`/release `9b8424ef…`, 120 frames/audio0/
> clean exit): missing defaults, valid override 123/131072/0, UseDefault
> explicit-empty defaults vs Invalid never defaulting, Enabled=no;
> **128/128 canonical lines Present**; managed config harness **201/201**.
> **Still unproven:** no damaging hit occurred, so real queue→Modify→
> AttachAnimation→tick→expire and LAN/save/replay/CoreCLR parity are not
> exercised; canonical Weapon/Warhead/Projectile/Anim/MapCell reads on C#
> host bridge remain Unsupported (Rust port supports them); Mars UI unwired;
> new-family C# bridges, ext_native split, next preview open.
>
> **Real damage-triggered AttachEffect lifecycle proof (06:10):** artifact
> trigger pack (`7349c9df…`, byte-identical public AttachEffect sample/config
> + one-shot typed `context.Techno(0x166).Damage(1)`) on debug `89026bbd…`
> and release `9b8424ef…`: authoritative Health **800→799**, ReceiveDamage
> `queued damage=1 frames=8`; next update `attach … frames=8
> firepower=131072 anim=0` after accepted typed Modify/AttachAnimation
> receipts; observer ticks remaining7..1/stacks1, frameEnd8 remaining0/stacks0/
> pending0/totalAttached1 + `expire`; exit0/120/audio0/clean unload; typed
> config four overrides Valid, EmptyPolicy Missing→Reject. Limits: effective
> multiplier/animation handle not independently read back; single-client
> NativeAOT only (no LAN/save/replay/CoreCLR parity); minimal tracer, not
> full Kratos AttachEffect. Mars UI, new-family C# bridges, ext_native split,
> preview still open.
>
> **Phase 4 Mars UnitFilterBar pure-core generated-binding proof (06:23,
> scoped):** artifact-only NativeAOT pack `dd60a7d4…` compiled unmodified
> Mars `UnitFilterBarCore/Presenter/CameoResolver/UiPalette` read-only with a
> probe component using generated `Bindings.Techno`/`Art` on live objects;
> debug `89026bbd…` + release `9b8424ef…` both exit0/audio0/clean, **62/62
> tagged lines identical**, all four Techno/Art records `Present`. Real Mars
> code produced validated defaults (3×3, 60×48, gap2, border8), layout
> (`184×148` panel `(0,1276,200,164)`, cells), grouping/filtering
> (ownerCase0002→0 groups because canonical insignificant1 hidden;
> ownerCase0000→1 group/cell cameo CameoShp; ownerCase0001→2 groups in
> first-seen order with cells/CameoShp/BlackFill), presenter refresh/reset
> cache counts1/0/1, and pure `SelectDeselectHandles` intent `[0x17d]`/
> `[0x168]` with executed0/engineSelectionChanged0. **Not proven:** rendered
> or click-driven UI, actual selection/local-player ownership binding,
> GroupAs merging, real cameo files/draw, DontScore true-hide path, engine
> Deselect/highlight/brightness/commands; adapter supplied local owner,
> opaque key/cameo names, viewport. Mars repo untouched. This is a partial
> G5 consumer proof, not full Mars feature delivery.
>
> **Single read-model provider + lifecycle fix (12:25, 12:00–13:00 slice):**
> removed process-wide last-wins port binding. `HostReadModelBridge` now
> installs exactly one `HostReadModelRouter` into generated
> `ReadModelRuntime.Port`; each context registers a lease and all contexts of
> one runtime (same host pointer) share one `HostReadModelPort`. Reads resolve
> innermost `ReadModelBridgeScope` (linked `[ThreadStatic]` stack, emitted
> around `OreoExtDispatch`, `OnRegister`, `OnDestroy`, scenario-epoch and
> save/load callbacks) → else unique active runtime → else `HostUnavailable`
> with zero host calls; closed/stale scopes never fall through. Generated
> shutdown releases leases before nulling contexts/host with `finally`
> safety; repeated init releases old generation before rebinding; partial-init
> failure releases all leases and allows clean retry; same-pointer reinit
> gets fresh generation/port. Verified: generator `--check` 45 OK; **36/36**
> tests (2 new lifecycle guards); ABI/freeze OK; SDK build 0 warnings; real
> generated CoreCLR packs A/B fake-host lifecycle harness **194/194 PASS**
> (multi-runtime scope routing with B created last, ambiguity fail-closed
> zero calls, shutdown A while B works, all-closed, idempotence, reinit/
> pointer reuse, partial-init retry, exceptions/nesting, parallel threads);
> existing hook harness **126/126**; **70/70** sample/pack builds OK. Real
> muted spot-check on existing debug exe `89026bbd…`: republished
> BindingsProbe `16165508…` C1 Found/Empty/Missing PASS; republished
> AttachEffectDemo `cdd5d597…` canonical 16/16 Present through new router,
> exit0/audio0/clean. Strict `-RequireFreshHost` fastloop on the committed
> fix: default **19/19 FRESH** (42.05s), AllPacks **42/42 FRESH** (118.23s);
> AllPacks build logs 0 warning diagnostics, default only 13 pre-existing
> RS2008 analyzer warnings in Round47 publish log, 0 errors; CI on `60edc30`
> success. Limits: unscoped direct reads with >1 active runtime
> fail closed; abandoned non-null context that never calls
> `ReadModelBridge.Release` stays active; Rust `OreoPort` is still not the
> sole cross-language provider and numeric Weapon/Warhead/Projectile/Anim/
> MapCell C# routing remains Unsupported.
- [ ] **Phase 2 — Migrate all existing read-only bindings and public verbs/
      events:** move the 41 `OreoProperty` ids, R86 additions, type numeric
      metadata, category-5 text keys, passenger roster, C1 status surface,
      all public TypedApi/Host verbs (Damage/Heal/Modify/Teleport/Attach.../
      AddMoney/etc.), generator-exported hook/decision signatures and D21
      GrantCredits into ReadModel/OperationEventModel; generated C# proxies/
      request/result/receipts replace hand-written signatures/packing while
      actual engine effects/queues/auth/replication stay handwritten; parity
      0 regression; delete duplicate hand maps/signatures; verify normal mod
      API uses canonical domain names and no `*Snapshot` primary DTO; verify
      generated SDK artifacts trace to the extension-layer adapter-owned model
      only and engine core remains untouched.
- [ ] **Phase 3 — Complete semantic breadth + split host modules:** audit and
      cover Techno/House/Type/ART/Weapon/Warhead/Projectile/Bullet/Anim/SuperWeapon/
      Map/Cell/relations (`CanEnter`, transport, weapons, warheads, etc.),
      typed C1 and semantic operations/events; batch snapshot reads primary;
      split the ~578 KB `ext_native.rs` into `ext_host/` domain modules and
      move tests out.
- [ ] **Phase 4 — Extensibility consumer evidence:** Mars
      `UnitFilterBar`/`SelectionHighlight` and AttachEffect pressure-test that
      a nontrivial feature can be built from generated read/operation/event/
      config bindings without per-feature platform changes; reproducible
      extension-only examples/extensions suffice as evidence. Future
      replicated BatchBoarding uses a generated `ReplicatedPlayerCommand`
      proxy over handwritten engine transport. Completing full sample
      variants/UI or cutting a preview.3 is follow-up release/product work,
      not a stop condition for this P0.

**Acceptance gates (RFC 0002 §8, G1–G15):** no new manual read fields or manual
public operation wrappers since freeze; generator diff-check + dedicated
binding assembly; 0 parity regression for all legacy read bindings, typed
verbs and hook/decision signatures; adding a simple fixture field or fixture
operation requires only model/provider/handler + regenerate; D21
GrantCredits is a generated `ReplicatedPlayerCommand` proxy with handwritten
engine authorization/replication; C1 typed meets Mars H1; consumer proof
passes; naming/read-only semantics gate G8 passes (canonical domain names,
live read-only properties vs engine mutation, point-in-time DTOs secondary,
generator helpers hidden); G9 single extension-layer adapter-owned canonical
source passes (declarations + provider/source-router live together as one
authored source outside engine core; no second hand-maintained model in engine
or SDK; generated artifacts trace to it). Until these gates pass, preview.2 read-only APIs
and handwritten verbs are experimental bootstrap surface, not the complete
general model; G10 zero engine-core intrusion passes (no dependency,
annotations, layout changes or per-field accessors in Oreo engine `src`;
adapter lives outside engine core; existing Reader/rules/ART/config fields
need no new core code; unreachable fields deferred or require separately
reviewed generic engine API); G11 lightweight generic extension adapter passes
(no handwritten per-field provider trait/class; closed source-kind routing;
zero provider code for existing Reader/rules/ART/config fields; at most one
custom source function inside the adapter for a genuinely new derivable
semantic; engine untouched). G12 extensibility outcome passes: new features
within covered surface need zero platform changes (extension pack only), new
fields/operations use declaration+regenerate paths, supported hooks have
generated typed callbacks, and every remaining gap is recorded as a reusable
general primitive—not a per-consumer binding/API. Full Mars UI, full Kratos
AttachEffect and preview.3 are explicitly not G12 exit criteria.
G13 unified domain instance API passes: SDK `Oreo.Extensions.Techno`/`House`/
`ObjectType` (and approved siblings) are the sole mod-facing primary handles
with generated read properties and generated instance methods returning typed
receipts/results; `Bindings` handles/proxies are internal/hidden plumbing; no
second public `Techno` and no mod-visible proxy+host plumbing; compiled
API-shape samples verify instance discoverability and fail-closed binding.
G14 semantic enum/typed-reference fidelity passes: enum/flag/handle-backed
fields and operation parameters/results use semantic types (`MissionType`,
`VeterancyRank`, `ModifierStat`, `ModifierOp`, handles/`MapCell`/`AnimTypeId`),
not raw wire integers; docs/examples compile with
`tank.SetMission(MissionType.AreaGuard)` and never `SetMission(11)`; unknown/
None values are typed-rejected; Raw wire codecs are the only raw layer.
G15 source-extracted bulk coverage passes: extractor reads Oreo public
source/API/registry metadata and generates all auto-discoverable public
types/fields/getters/methods/enums/actions/hooks in one run; coverage report
quantifies discovered/generated/overlay/deferred; adding an existing public
field/action requires only rerun (no hand edit in domain `.rs`, C#, provider
field maps, test tables, docs); handwritten domain model `.rs` reduces to zero
or a tiny overlay after parity; private/unsafe internals stay excluded. Until
G15 passes, new fields must not be added to the legacy handwritten model files;
they go to extractor/overlay/backlog instead.

## Now — public foundation

- [x] Public GitHub repository and MIT license for project code.
- [x] Public README, contributing, security and code-of-conduct documents.
- [x] Public architecture RFC and roadmap.
- [x] Preview GitHub releases `v0.1.0-preview.1` (public foundation) and
      `v0.1.0-preview.2` (first read-only bindings + C1 alpha) with SDK and
      Generators `.nupkg` assets.
- [ ] Preview NuGet packages built from source and verified from a clean
      `PackageReference` consumer (no project references, no private paths).
      *Verified locally from an isolated cache; public package feed still
      pending.*
- [x] Public CI: managed build + pack + package-layout checks; bridge unit
      tests/build on GitHub Actions.
- [ ] Separate curated public history/seed if maintainers decide internal
      development ledgers should not remain in repository history.

## Slice 1 — configuration + read-only data for extensions

> **Gated by P0 above.** The checked R86 items below and the existing
> hand-written public TypedApi/Host verbs/actions are bootstrap
> consumer-discovery prototypes, not evidence that point-by-point binding or
> manual method wrappers are the platform growth path. They are frozen under
> RFC 0002 and must migrate to the generated ReadModel + Operation/EventModel
> binding chain; do not extend them manually.

- [ ] C1: official functional INI reader from final merged rules with
      missing-vs-empty distinction, typed validation and reload/epoch rules.
      *Alpha partial (Round 86): read-only raw-string functional feature
      sections `[Oreo.Extensions.<...>]` are readable from the final merged
      rules under extension INI category 4 through the existing Host
      `IniValue` callback (no Host API/ABI layout change) and the SDK
      `ExtensionContext.TryReadFeatureIni` surface. Missing-vs-explicit-empty
      distinction, typed schema validation and scenario/epoch reload rules
      remain pending; this is not complete C1.*
- [x] First generated/declared read-only object-property slice: SDK `Techno`
      now exposes Experience, Storage, TransportSubject, PassengerCount,
      TransportSpaceLeft, DisguiseTypeReference, DisguiseOwner, Facing,
      TurretFacing, ArmorType, DoorOpen and Animating; Host `Get` reuses the
      existing ext_modules `Reader` (focused Rust contract test passes;
      non-OK Reader statuses remain host status 4).
- [x] Type-level metadata slice for selection filters and boarding:
      `PassengerCapacity` (raw signed `Passengers=`), `SizeLimit` (binary64
      bits), `TypeInsignificant`, `TypeDontScore`, declared as custom
      append-only IDs 251–254 above the wasm property range 0–250; real rules
      fixture test passes (positive/negative capacity, SizeLimit=2.5 bits,
      flags, unflagged defaults). Rebuilt debug/release muted probes confirm
      them against a live rules/map override: `AMCV` with `Passengers=9`,
      `SizeLimit=3.5` reads capacity 9, size_limit 3.5, space_left 9;
      `CAPOWR` reads `insignificant=1`, `dont_score=0`; other objects read
      their resolved zeros/nonzeros consistently.
- [x] Passenger roster slice: `OreoProperty.PassengerSlotFirst=300` /
      `PassengerSlotCount=128`; Host `Get` 300–427 returns passenger subject
      IDs in cargo-then-garrison order (out-of-range/empty → status 3);
      SDK `Techno.TryGetPassenger(index, out passenger)` and
      `Techno.GetPassengers()` (documented 128-slot cap; host failures
   propagate, never a silent empty roster). Real-rules Host contract target
   **9/9 PASS** incl. new mixed cargo/garrison test; SDK Release build
   0 warnings/errors; fake-host harness 45 checks PASS. Evening validation:
   debug `cc9e23c7…` / release `8a35982d…` rebuilt from clean Oreo `9511da1`;
   real muted probes on both PASS (C1 Found/type/capacity metadata intact;
   roster API returns empty `count=0 first8=[]` on the map's unloaded objects,
   while the non-empty mixed cargo+garrison roster is covered by the Rust
   contract test); CoreCLR T1 28/28 + T2 PASS on release with rebuilt bridge
   `a1762cd9…`; natural `r86-roster-rfc2-final` **PASS** (core 6585/11/605 =
   7201 unchanged, integration 9/9 incl. roster test, merged 6594/11/605 =
   7210, Pack.All 55/0/7146, failed-name diff 0, parity unchanged); SkipBuild
   default+AllPacks FRESH 6/6 probe stages, 43/43 artifacts unchanged.
- [x] Read-only resolved type/ART **string metadata** slice for selection and
      filter UI: the existing Host `IniValue` callback now answers
      extension INI category 5 with final parsed values computed on read from
      the resolved `ObjectType` and bound ART registry (`Id`, `GroupAs`,
      `Name`, `UiName`, `Image`, `Armor`, and ART `ArtImage`, `Cameo`,
      `AltCameo`, `CameoPCX`, `AltCameoPCX`, `CameoPicture`,
      `AltCameoPicture`). `GroupAs` is the final selection grouping key (Ares
      override when active, otherwise `Id`); `Name`/`UiName` are raw stored
      strings (often CSF IDs, not localized here); `Image` is the rules
      `Image=` while `ArtImage` is the ART `Image=` override. No HostApi/ABI
      struct or layout change, no Raw ABI schema change and no stored entries
      for category 5 (it never appears in `extension_ini_entries`); keys are
      ASCII case-insensitive and unknown type/key or `None`/empty fields
      answer missing, without asset probing. SDK adds `OreoTypeTextStatus`,
      `ExtensionContext.TryReadTypeText` and `Techno.TryReadTypeText`.
      Focused rules tests (default/Ares `GroupAs`, ART fields and missing
      cases, no store pollution) and the real Host `IniValue` contract test
      pass; SDK Release build and `abi_gen --check` unaffected. Rebuilt
      debug/release muted probes read live type text for map objects:
      `CAPOWR Id/GroupAs/Image=CAPOWR Armor=concrete`, `AMCV Id=AMCV
      Image=MCV Armor=heavy Cameo=MCVICON` (ArtImage/AltCameo/PCX/Picture
      missing), `SMCV Cameo=SMCVICON`, and unknown key→Missing.
- [x] Real muted hidden probe on rebuilt debug exe validated the new read-only
      properties and C1 alpha: absent feature section reads `Missing` in a
      simulation hook; a `[Oreo.Extensions.*]` section in a map-layer INI
      reads `Found` with final values; `RulesUnavailable` before rules in
      `OnRegister` (read settings lazily in hooks); clean exit/audio0. The
      same probe passed on the rebuilt release exe.
- [x] Freshness/regression gates for this slice: natural engine suite PASS
      (core 6582 passed / 11 known baseline / 605 ignored, +3 new rules tests;
      integration 6/6 incl. new Host Get contract test); NativeAOT D21 smoke
      and CoreCLR T1/T2 re-validated on the rebuilt release; CoreCLR bridge
      rebuilt and SkipBuild fastloop FRESH with 6/6 probe stages.
- [x] Freshness/regression gates for the type numeric + ART text metadata
      iteration: natural suite PASS (core 6585 passed / 11 known baseline /
      605 ignored, +3 rules tests → extension_ini 16; integration 8/8 incl.
      the new category-5 Host contract test; Pack.All 55; merged 6593 / 11 /
      605 = 7209; failed-name diff 0; parity unchanged); debug/release
      metadata probes PASS; D21 NativeAOT six probes and CoreCLR T1/T2 PASS
      on the rebuilt release; bridge rebuilt for ABI freshness and SkipBuild
      default/AllPacks FRESH with 6/6 probe stages and no republish.
- [ ] General object/type model backed by one declared schema: type IDs, final
      rules and ART metadata strings/values.
- [ ] Passenger/transport read-only model: roster, count, capacity,
      `SizeLimit`, remaining space and `CanEnter` relation.
- [ ] Generated C# proxies + Rust glue + ABI/layout tests where mechanical.
- [ ] Consumer proof: Mars strict settings loader and read-only feature data
      work without private engine access.

## Slice 2 — local presentation enablement

> **Gated by P0 + generated operation/event bindings.** No per-feature manual
> public methods or selection/image/brightness APIs outside the generated
> model.

- [ ] Local selection enumeration/observation and retain/cancel-selection
      operations for own objects.
- [ ] General image/asset access and drawing primitives (solid, bitmap/texture,
      text) with missing-asset fallback.
- [ ] Per-object brightness/tint contribution and redraw request hooks.
- [ ] Consumer proof: Mars `UnitFilterBar` and `SelectionHighlight` render and
      interact as real extension packs without engine changes.

## Slice 3 — input + authoritative commands

> **Gated by P0 + generated OperationModel.** D21 GrantCredits is the seed
> `ReplicatedPlayerCommand`; future boarding/commands must be declared and
> generated, with handwritten engine transport/authorization behind them.

- [ ] Raw pointer/keyboard gesture stream with capture/cancel semantics.
- [ ] General authoritative command submission for stock player commands
      (including transport boarding) with receipts, ordering, dedupe,
      capacity/backpressure, replay/save and replication.
- [ ] Consumer proof: Mars `BatchBoarding` submits real commands in muted twin
      LAN and replay/save runs.

## Slice 4 — simulation extension runtime (AttachEffect)

> **Gated by P0 + generated read/operation/hook bindings.** No AttachEffect-
> specific engine/host methods; use generated general typed surfaces.

- [x] First compile-verified tracer (`extensions/samples/AttachEffectDemo`)
      composing per-object state, damage notification, timed firepower
      modifier, attached animation and C1 alpha raw feature settings from
      existing public primitives.
- [x] `Pack.AttachEffectDemo` NativeAOT test pack loaded in a real muted
      hidden client: registered, applied C1 map-layer overrides
      (`frames=123`, `firepower=131072`), ran 120 frames and shut down cleanly.
      Damage-triggered attach/tick/expire and LAN/save/replay/CoreCLR parity
      remain unverified.
- [ ] Runtime-validate the tracer through NativeAOT/CoreCLR packs and muted
      twins, save/load and replay; record gaps.
- [ ] General simulation extension modules and deterministic phase callbacks.
- [ ] Persistent namespaced extension state in simulation hash/save/replay.
- [ ] Generic simulation event fan-in.
- [ ] Generic calculation stage contribution/interception pipeline.
- [ ] Animation/asset lifecycle hooks needed by attached effects.
- [ ] Consumer proof: Kratos-style `AttachEffect` implemented without Oreo
      feature-specific changes, NativeAOT + CoreCLR, twin LAN/save/replay.

## Ongoing engineering

- ABI/version compatibility, internal ABI lock and compatibility matrix.
- Clean NuGet release process (package IDs, versioning, symbols, publishing
  credentials and feed decisions).
- Public CI that does not depend on retail game assets or a private engine
  worktree; real-runtime validation remains a separate release gate.
- Documentation, samples and migration notes for extension authors.

### Verification cadence — consolidated, tiered gates

Validation is batched by risk and milestone; it is NOT re-run in full after
every edit, generator regeneration, docs change or sample push.

| Tier | When | Runs |
|---|---|---|
| **T0 — inner loop (seconds–minutes)** | every edit | generator `--check` + Python generator tests for changed fixtures; targeted Rust adapter/unit tests (not full engine); Bindings/SDK/Generators Release build; managed fake-host/harness tests; docs/link check for docs-only changes. No Rust exe rebuild, no natural full run. |
| **T1 — debug host integration** | only after a batch of ABI/host/provider/native changes | one debug exe rebuild; targeted muted SPAWN probes (BindingsProbe, AttachEffect pilot, new family/query evidence); CoreCLR bridge rebuild only if bridge/ABI changed. No release rebuild or full matrix per slice. |
| **T2 — release + dual backend** | at integration freeze before claiming a milestone | one release exe rebuild; NativeAOT + CoreCLR muted probes/parity; strict FRESH managed fastloop default/AllPacks (`~42s`/`~118s`, excluding native Rust build); targeted contract/host tests. |
| **T3 — consolidated full gate** | once at a frozen milestone/release candidate, not every sub-slice | natural `test-engine.ps1 -Full` (core+integration+Pack.All), strict `-RequireFreshHost` full fastloop default+AllPacks, complete muted probe set and hash/package pins; compare failed-name diff to waived baseline. |

Rules:

- Freeze ABI/host layout between milestones; batch engine-side changes so Rust
  core/exe rebuilds happen once, not once per field/operation/C# change.
- T0 failures block immediately. T1/T2/T3 run on the frozen batch; if a higher
  tier fails, fix and rerun only affected tiers, then one final T3 at the end.
- Avoid parallel cargo jobs sharing one target directory (target-lock wait has
  consumed ~11 minutes); isolate target dirs or serialize native builds.
- Evidence reports must name the tier, exact commit, host/bridge hashes and
  scope; scoped T1/T2 proof is valid but must not be described as T3/full pass.
- Docs-only changes require no native/C# full rebuild; generated-file changes
  require T0 `--check` and only the affected build/tests.
- T3 is a release/milestone gate, not the per-iteration default; C#/generator
  work should stay on T0 with existing pinned host until an ABI/native batch
  is ready.

### 2026-12-24 evening swarm — actual status against R26–R29/G12–G15

- **Canonical provider + batch path (R25/S3) — live-proven on both backends.**
  Approved append-only ABI152 (`fb3da55`/`477ff58`) + S3 cutover `41e2246`:
  generated canonical handles and `ReadModelBatch` share one
  `HostReadModelBatchPort` → Raw `ReadModel` callback → extension-layer
  `readmodel-host` → real public-API `OreoPort`; legacy per-field C# host
  maps removed. Final exes debug `4997683a…` @22:17:28 / release
  `95fa0f72…` @22:24:28, bridge `039221f9…`. Real muted NativeAOT
  (BindingsProbe `run-20261224-221852`/`222557`, AttachEffectDemo `221904`/
  `222608`, canonical16/16 Present) **and** real muted CoreCLR (BindingsProbe
  final pack `5b0efaba…`, release `run-20261224-222505`, debug
  `run-20261224-222122`, canonical20/20 Present, feature Found) pass with
  **34/34 payload lines identical CoreCLR↔NativeAOT, diff0**. Earlier
  apparent CoreCLR AMCV/C1 gap was a harness map-override asymmetry, disproved
  by controls; no bridge defect. Managed S3 harness79/79 proves callback
  counts (1 callback/32 requests per Techno, 100 Techno=1/3200,129=2/4128).
- **R27/G13 primary handles — Wave4 slice landed (`fd0c339`), not all domains.**
  SDK `Techno`/`House` partials now carry **generated** read-only properties
  (32 Techno + House.Credits) and **generated typed-receipt instance methods**
  for all 16 Techno/House operations; handwritten duplicate getters/void verbs
  removed. `using Oreo.Extensions;`-only compile probe covers `tank.Health`,
  `tank.Heal(50)`, `house.AddMoney(100)` etc; DomainHandleApiTests95/95,
  OpsOaHarness91/91. Real muted Wave4 probe (`78293f3b…`, both final exes):
  reads Mission/Rank/Health/Credits; SetMission invalid enum refused no host
  call, AreaGuard Guard→AreaGuard frame1; Damage 1000→990 frame1; Heal(50)
  990→1040 frame2; AddMoney credits5000→5100 frame1; SetOwner owner2→0
  frame27; Modify semantic enum receipt Accepted (effective multiplier not
  independently read back). **Remaining G13 debt:** `ObjectType` live
  ReadModel-generated properties not yet emitted; Transport/Weapon etc primary
  handles future; context-level SetVariable/CreateObject/DetonateWarhead remain
  handwritten wrappers; Bindings/proxies are `[EditorBrowsable(Never)]` hidden
  **but still public CLR types** (not internal); legacy setter shims remain.
- **R28/G14 semantic enums — named requirements landed (`2ac6114` + merged).**
  Shared `Oreo.Extensions.MissionType/VeterancyRank/ModifierStat/ModifierOp`
  emitted once in generated Bindings; SDK duplicates removed. `SetMission`
  param and `TechnoRecord`/primary `Mission` use `MissionType`, `Rank` uses
  `VeterancyRank` with checked optional statuses (unknown raw → typed
  InvalidArgument, never cast), `Modify` uses `ModifierStat/ModifierOp` with
  typed guards; compile/reflection tests + None/unknown rejections pass
  (Rust readmodel20, readmodel-host8, readmodel-oreo17, Python51, generator
  49 outputs). **Remaining G14 debt:** other enum/flag-like fields still raw
  numeric in generated surface (Category, ArmorType, Facing, etc.);
  ObjectType/Weapon/Transport semantic breadth incomplete; see generated
  operation-model semantic audit.
- **Other landed slices:** pack-owned typed C1 schema generator + scalar/list
  support (`8d6218d`, `1990650`; parity408, list556/556); declarative
  DirectHostAction pilots SetMission/SetOwner + real engine proof (`ac10266`);
  model-driven typed events 5→14 modeled/9 generic incl protected object
  relays (`d97bb72`,`11c170f`; harness69/69); D21 real rerun 12/12 both
  backends. General-primitives backlog published (`118f767`,19 items).
- **Not done / no completion claim:** **R29/G15 source-extracted bulk model
  is not started** (no extractor/inventory; frozen hand-authored domain `.rs`
  files remain; no new fields were added to them this round). GP-A02 schema
  strings/arrays/nullable/composites, GP-B general primitives (selection,
  drawing, input, replicated command, generic read, SuperWeapon handle, anim
  lifecycle), auto-relay events8–11/13, decisions22/23, C1 epoch/revalidation,
  WASM/new-target fixture, `ext_native.rs` split, preview.3/nuget/history
  decisions remain open. **G2–G15 are not closed by this round.**

## Explicitly out of scope for the extension platform

- Direct arbitrary mutation of authoritative simulation fields or private
  engine memory from UI/extension code.
- Feature-named engine APIs for one extension (e.g. batch-boarding-specific or
  AttachEffect-specific host functions).
- Distribution of retail game assets or engine binaries through this repository.

### Final Wave4 natural gate and post-review calibration (01:18, 2026-12-25)

- **Natural `r86-wave4-final8` PASS exit0, 34/34 sections** on frozen root
  `1b0509b` / Oreo `bf7c89f`: integration **11/11**, core **6591/11 known
  baseline/605 = 7207**, Pack.All **55/0/7152**, 35/39a/39b pass, failed-name
  diff0, parity identical, stamps clean. This closes the real-pack gate after
  calibrating sample/tests to Wave4 typed receipts and same-runtime context
  semantics; earlier sections24/25/29/30 failures were diagnostic test/probe
  integration issues, not engine regressions (fixes `cac7414`,`1b0509b`,
  Oreo cfg(test)-only test provider `88f7274`,`1050589`,`bf7c89f`).
- **Gate B scope on final HEAD:** earlier strict `-RequireFreshHost` fastloop
  was green on `a8091b3`/exes95fa/bridge039 (default19/19, AllPacks42/42).
  After cfg(test)-only Oreo edits and managed SDK `1b0509b`, strict preflight
  reports mechanical `exe=[ext_native.rs]` STALE (exes intentionally not
  rebuilt; production source unchanged since `fb3da55`). Full AllPacks was
  rerun without SkipBuild as **host=STALE managed rebuild/probe parity only:
  42/42 PASS, 0 warnings/errors across 36 logs**, explicitly not native-host
  revalidation. Real muted evidence remains pinned to exes
  `4997683a…`/`95fa0f72…` and packs at those runs.
- Named R27/G13/R28/G14 requirements are landed and real-muted proven as
  described above; full G13 (ObjectType live ReadModel properties, other
  primary siblings/context-level legacy verbs, Bindings still public CLR
  hidden types), full G14 (remaining raw enum-like fields), and **R29/G15
  source-extracted bulk model (not started)** remain open. Do not mark
  G2–G15 closed.

### R29/G15 S1 source-extraction foundation (02:47, `0eb6fab`) — NOT G15 complete

- `tools/readmodel_extract` (Rust syn) extracts real Oreo registries/public AST
  into checked-in `specs/readmodel/inventory.v1.json` (251 Reader props/158
  readable; native host_get161; ABI props41; wasm actions194; native actions19;
  hooks23/readmodel hooks14/operations20; 23 surface conflicts retained; 55
  selected public types/1,572 members with private/test/unsafe/mutating
  exclusions counted; scope.complete=false). Deterministic `--check`; 7 tests.
- `inventory_gen.py` + thin `inventory-overlay.v1.json` auto-generate new
  collision-proof Rust/C# inventory namespaces: 5 models/557 optional fields
  with statuses, 4 extracted enums, 4 raw ID enums, 759 raw registry rows;
  legacy handwritten models/generated outputs untouched. Coverage report:
  raw2386 = auto587 + overlay2 + deferred1797; **only 7 executable Reader
  routes**, 550 generated fields unbound/Unsupported; typed actions/hooks 0.
- Additive proof (`artifacts/round86/r29-g15/e2e_proof.py`): mutating only a
  copied synthetic fixture adds Reader property/action/public getter; rerun
  extractor+generator yields new generated field/status/route/filler with no
  tool/generator/overlay/C#/test edits.
- G15 remains **open**: generic public read seam/generated accessors for real
  arbitrary Reader/getters, self-describing typed action/hook descriptors,
  broader auto coverage and eventual replacement of frozen handwritten domain
  models are pending. No Wave5/hooks/C1/sample/feature expansion while R29/G15
  is the sole mainline; platform usability under G2–G15 not claimed.

### R29/G15 Wave2 (03:48, `b1b6a4e` + `a3df4ca`; Oreo `a6b4367`) — G15 still open

- Structural contracts now auto-generated for **all extracted public types**:
  42/42 structs with 700 optional typed fields/getters (+per-field statuses,
  structural-only/unbound), 12/13 fieldless enums (57 variants), 812 explicit
  member deferrals; coverage raw2386=auto823+overlay2+deferred1561; runtime
  layer unchanged (5 models/557 fields,7 executable Reader routes/550 unbound).
  Python62/gen62/Rust20/Bindings0warn; additive fixture getter proof and E2E
  Reader id15 proof pass; handwritten models/legacy outputs untouched.
- One-time generic engine read export `ext_native::read_registered_property`
  + OreoPort generic fallback covers all **161** host_get IDs (new130:
  DoorOpen36, house Money82, roster300–427) with honest host status mapping;
  readmodel-oreo20/20 + core targeted helper test1/1. Wasm-readable∩host_get29
  only; other129 readable ids+named getters/methods remain deferred/unbound.
  Current generated executable routes still7 (not inflated). Not yet rebuilt
  exes/full natural gate for W2; earlier muted evidence remains pinned.
- G15 remains open: most structural fields unbound, complex types/methods/
  typed actions/hooks not executable, eventual replacement of frozen hand
  models pending. No Wave5/hooks/C1/sample/feature expansion; no platform
  usability claim.

### R29/G15 Wave3 (04:25, `94d9faf`, inventory_gen1.2) — executable routes 7 → 40, G15 still open

- Auto-bound existing typed wire families to extracted overlay-selected roots:
  TypeField10 + WeaponField10 + WarheadField11 + ArtPresence2 = **33 new
  executable routes**; total **40 executable runtime routes** (Reader7 + typed-
  wire33), bound fields40, unbound519, records559. Incompatible
  `WarheadType.cell_inset_f32` (f64-bits provider vs f32 extracted, no existing
  narrowing) explicitly rejected/deferred. Coverage raw2386=auto825+overlay2+
  deferred1559; structural layer unchanged (700 unbound contracts). Python63,
  gen62, Rust readmodel20, readmodel-oreo20, Bindings0 warnings. No Oreo/
  provider/new-wire edits; legacy/handwritten untouched.
- G15 remains open: 519 runtime fields + all structural contracts unbound,
  typed actions/hooks/complex returns/methods not executable, handwritten
  models not replaced; W2/W3 not yet rebuilt exe/full natural. No extras; no
  platform-usability claim.

### M1 execution result (2026-12-25 evening; frozen `a1668df` + Oreo `a6b4367`)

- **Full-scope extraction/generation:** extractor parses all3,280 Oreo Rust
  files, `scope.complete=true`,2,424 public types/17,255 members; generator
  `1.5.0` consumes full inventory in one run; internal structural layer
  (1,785 records/5,318 optional props/564 enums) and Inventory types are
  `internal`/`pub(crate)` plumbing only, never public API/progress.
- **Executable primary-handle surface:** generated public `Oreo.Extensions`
  handles **8/64 live properties** from **71 executable internal routes**
  (Reader7 + typed-wire64: Type10, Weapon10, Warhead12 incl lossless
  CellInset f32→f64, Projectile4, Anim5, MapCell19, Art2); unmapped
  composite/derived/nested fields and internal-only Terrain2 are explicitly
  deferred. No second public `Inventory.*` layer; no new ABI; Wave4 R28
  semantic handles/enums/typed receipts retained.
- **Validation batch (all green on frozen code):** final exes debug
  `e980d3d2…` / release `5d05ded1…` rebuilt from Oreo a6b4367; T1 muted
  debug+release both93/93 projected reads Value/0 exception,111 markers
  diff0; T2 NativeAOT↔CoreCLR BindingsProbe34/34, AttachEffect23/23,
  M1Consumer111/111 identical; strict `-RequireFreshHost` final2 fastloop
  default19/19 + AllPacks42/42 FRESH; single final T3 natural
  `r86-m1-final` PASS exit0 **34/34**, Pack.All56/0/7152, merged
  6603/11waived/605=7219, diff0, parity identical, stamps clean.
- **Consumer/fixture:** committed `M1ConsumerDemo`/`Pack.M1Consumer` imports
  only `using Oreo.Extensions;`, reads live values across all8 handles +
  typed `Techno.Heal(5)` receipt Accepted/Ok/seq1 with authoritative
  300→305 verification; fixture proof mutates only copied synthetic Oreo
  source and reruns extractor+generator to auto-add `Weapon.Burst` and
  `Techno.ShieldRegen`, zero hand edits.
- **Remaining gaps (not G15/M2/platform claims):** legacy handwritten domain
  models remain frozen/unremoved; Terrain internal model has no public
  primary handle; composite/derived typed-wire fields and unbound structural
  facets are explicit deferred; existing Wave4 actions/context ops/hooks are
  retained without new hook callsites or new action surfaces; M2 arbitrary
  getter/method/non-scalar codec is out of scope. Details/evidence in
  `docs/rfc0002-day2-progress.md` and `artifacts/round86/m1/REPORT.md`.

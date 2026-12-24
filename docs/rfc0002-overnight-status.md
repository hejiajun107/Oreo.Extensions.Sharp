# RFC 0002 overnight implementation status (2026-12-24)

This is a factual checkpoint after the overnight iteration window. It is not a
claim that RFC 0002 is fully done; the remaining gaps are listed explicitly.

## Accepted direction

- RFC 0002 is the binding architecture: extension-layer adapter-owned Rust
  ReadModel + Operation/EventModel → generator → dedicated generated
  `Oreo.Extensions.Bindings` → thin handwritten SDK.
- `extensions/readmodel` is the intended extension-layer canonical home; the
  Oreo engine core is not annotated or edited per field for bindings.
- Manual read/operation expansion is frozen by `specs/readmodel/freeze-baseline.json`
  and `tools/readmodel_freeze/check_freeze.py`.

## What is working and evidenced

### Generator and generated bindings
- ReadModel: **13 models / 166 fields / 5 optional** across Techno, Transport
  (incl. bounded `PassengerRoster` `[ObjectId;128]` + per-slot statuses),
  ObjectType, Art, House, Weapon, Warhead, Projectile, Anim, SuperWeapon,
  MapCell and ConfigSection. SuperWeapon stays explicit `deferred → Unsupported`
  because no stable public per-instance subject handle exists.
- Operation/EventModel: **18 operations** (16 LocalDeferredAction, D21
  `GrantCredits` ReplicatedPlayerCommand seed, `CanEnter` ReadQuery) and
  **5 modeled hooks** (FrameEnd/ObjectCreated/TechnoUpdate/TechnoReceiveDamage/
  TakeDamage).
- Closed generic source families: reader/type field/art presence/house credits/
  constants/custom/roster slots + weapon/warhead/projectile/anim/map-cell field
  families; `source` descriptors live on the Rust model declarations.
- Generator emits schemas/docs/Rust tables+fillers/batch collectors and the
  generated C# library with R21 canonical live handles (`Techno`, `House`,
  `ObjectType`, `MapCell`, `Weapon`, `Warhead`, …), secondary `*Record` DTOs
  and internal helpers/fake hosts.

### Real Oreo port and C# host bridge
- `extensions/readmodel-oreo` implements `OreoPort` over existing public
  `vera20k-core` APIs only (integrated-checkout crate, zero Oreo engine edits).
- Real fixtures prove ObjectType/Art/Transport/House/Weapon/Warhead/Projectile/
  Anim/MapCell and Techno (with explicit optional `TurretFacingStatus`,
  `DoorOpenStatus`, `AnimatingStatus`; DoorOpen without public export reads
  `Unsupported`, never a fake false).
- SDK references generated Bindings; the thin handwritten `HostReadModelPort`
  forwards existing Host Get / category-5 / Money / roster-slot callbacks to
  generated handles. Real muted debug+release probes matched canonical values
  with legacy reads (137/137 checks each, later expanded by Phase 2 tests).
- C# host bridge currently returns honest `Unsupported` for Weapon/Warhead/
  Projectile/Anim/MapCell numeric families and has no direct C#→Rust-port
  invocation or host-side batch coalescing yet.

### Phase 2 migrations landed
- 33 legacy read-only getters now forward through generated Bindings: the first
  22 (21 Techno + House.Credits) and 11 scalar residuals (X/Y/Z/Cell/
  TypeReference/TargetReference/Disguise*/Mission/Rank/Ammo). Old signatures,
  messages/validation/overflow/optional-status gating preserved.
- Roster `TryGetPassenger/GetPassengers` forward through generated
  `PassengerRoster`; manual slot constants/arithmetic removed.
- All 16 public typed verbs forward through generated `LocalActionProxy`/
  receipts with a thin `HostActionBridge` over existing Host Action/Modify
  callbacks; `OreoAction` references in TypedApi went 15→0 and legacy
  QueueAction helper removed.
- D21 `UiCommands.TryGrantCredits` forwards through generated
  `ReplicatedCommandProxy`/receipt via `HostReplicatedCommandBridge`; exact
  native callback/table-guard/fail-closed receipt behavior preserved. **D21
  stays PARTIAL**; real T1–T4 smokes were not rerun for this migration slice.
- 5 modeled hooks use generated Events payload/result/delegates/HookIds in
  generator dispatch; legacy `*Call` overrides remain through bounded
  `LegacyHookBridge`. Frozen ABI structs were restored unchanged.
- Residual handwritten: property setters, unmodeled hooks/decisions, Host Get
  frozen data-source branches. (The earlier HostReadModelPort last-wins static
  binding with no shutdown unbind was fixed in the 12:00–13:00 single-provider
  lifecycle slice below.)

### C1 typed functional config
- Feature-only side channel distinguishes **Missing / explicit Empty / Value**
  through parser, Ares syntax, `$Include`, `$Inherits`, `[Child]:[Base]`,
  rules/lang/mode/map layers and projection. Categories 0–3 keep native
  behavior; native entries/CRC/SaveToPipe payload untouched.
- Host `IniValue` category-4 explicit Empty is a one-byte NUL marker (ABI
  unchanged); SDK adds additive `OreoFeatureIniStatus.Empty` and handwritten
  typed `FeatureIni.cs` schema (Bool/Int/Long/Enum/String, defaults/required/
  ranges/enums, EmptyPolicy, Invalid/host failures never default).
- Binary snapshot persistence: trailing `IniFile.feature_state` carries
  feature-authored order + explicit empties; layout id `0xE621_A2A9`; older
  saves decode with values intact (cleared keys Missing). Extension tests 21,
  save_codec 10, ini roundtrip 1, migration 13 pass + same 3 known baseline
  failures as clean HEAD.
- Remaining: typed schemas not yet generator-emitted/ReadModel; no scenario/
  epoch reload API; WASM build not run for new layout; no new-target frozen
  fixture yet.

### Phase 4 consumer proofs (scoped)
- **AttachEffect:** public sample uses typed C1 config + canonical generated
  hooks; `OnTechnoUpdate` reads generated Bindings.Techno/Transport/House and
  logs truthful statuses. Eight muted probes (4 config variants × debug+release)
  passed with 128/128 canonical lines Present. A later artifact-only trigger
  pack proved the real lifecycle in both exes: typed `Techno.Damage(1)` →
  authoritative Health 800→799 → ReceiveDamage `queued frames=8` → accepted
  typed Modify(FirepowerMultiplier) + AttachAnimation receipts → ticks
  remaining 7..1 → frameEnd8 remaining0/stacks0/pending0/totalAttached1 with
  `expire`; exit0/120 frames/audio0/clean unload.
  Limits: effective multiplier and animation handle were not independently
  read back; single-client NativeAOT only; no LAN/save/replay/CoreCLR parity;
  minimal tracer, not full Kratos AttachEffect.
- **Mars UnitFilterBar pure core (partial):** artifact-only NativeAOT pack
  compiled unmodified Mars UnitFilterBarCore/Presenter/CameoResolver/UiPalette
  read-only with a probe reading generated Bindings.Techno/Art on live
  objects. Debug+release muted runs were identical (62/62 tagged lines):
  real Mars settings/layout/grouping/insignificance hide/presenter cache/pure
  select-deselect intent ran from canonical data.
  Limits: no rendered/click-driven UI, no real local selection/local-player
  binding, no GroupAs merging/assets drawing, no engine Deselect/highlight/
  brightness/commands. This is a partial G5 proof only; Mars repo untouched.

## Verified gates
- Latest frozen natural run for C1 persistence: exit0 34/34; core **6591
  passed / 11 known WAIVED / 605 ignored = 7207**; integration **10/10**;
  merged **6601/11/605=7217**; Pack.All **55/0/7152 filtered**; failed-name
  diff0; parity identical; stamps clean.
- Strict `-RequireFreshHost` full managed fastloop from frozen source: default
  **19/19 FRESH**, AllPacks **42/42 FRESH**, SDK/packs/probes rebuilt, checks
  27/116/94/98/305/452; only pre-existing analyzer RS2008 warnings on rounds
  where Generators rebuilt. These are managed compile/probe gates; real host
  evidence comes from the muted probes above.
- Phase 4 sample/consumer changes landed after the last full natural/fastloop
  run; they are samples/artifacts only (no engine or SDK binding-source
  change), verified by Release builds and muted probes listed above.

## Still open before calling the RFC complete
- Phase 3/4 full breadth: rendered selection/drawing/brightness/input/commands;
  Mars SelectionHighlight/BatchBoarding; full Kratos AttachEffect stages and
  LAN/save/replay/CoreCLR parity; SuperWeapon stable handle; arrays/strings/
  nullable views; new-family C# host bridge/direct Rust port/batch host.
- Phase 2 residual: property setters, unmodeled hooks, frozen host_get data
  sources, D21 real T1–T4 revalidation; generator-emitted typed C1 schemas.
- Split `ext_native.rs`, regenerate/verify WASM layout, add new-target frozen
  fixture and epoch reload API/tests.
- Next preview packaging (only after G2–G11 material progress), nuget.org
  publication and history rewrite require explicit user decisions/credentials.

## 12:00–13:00 follow-up: single read-model provider + lifecycle fix (landed)

- **One provider boundary:** `HostReadModelBridge` installs exactly one
  `HostReadModelRouter` into generated `ReadModelRuntime.Port` (static ctor).
  Context construction no longer overwrites the static with
  `new HostReadModelPort(this)`; each `ExtensionContext` with a host receives
  a lease and all contexts of one runtime (same host identity) share one
  `HostReadModelPort`. A runtime entry is `(host identity, generation, port)`.
- **Resolution:** innermost ambient `ReadModelBridgeScope` lease (generated
  dispatch and user lifecycle callbacks enter it; linked `[ThreadStatic]`
  stack, nested/exception restore, idempotent Dispose) → else exactly one
  active runtime → else fail closed as `HostUnavailable` with **no host
  callback**. Closed/stale scopes never fall through to another runtime.
- **Lifecycle:** generated `OreoExtShutdown` releases each
  `_componentCtx/_autoCtx/_objectCtx` lease before nulling fields/host, with
  `finally` safety; `OnDestroy` runs scoped while its host is still valid.
  Repeated `OreoExtInitialize` releases old-generation leases before replacing
  contexts; partial-init failure releases all leases and resets `_components`
  for a clean retry; `OnRegister` is scoped to the new runtime context.
  `OreoExtOnScenarioEpoch`, `OreoExtSaveState`, `OreoExtLoadState` callbacks
  are scoped too. Release is idempotent; same-pointer reinit gets a fresh
  generation/port; old contexts/scopes cannot read or revive.
- **Verified:** generator `--check` 45 files OK; **36/36** generator/guards
  tests (34 prior + 2 new lifecycle guards); ABI/freeze OK; SDK Release build
  0 warnings/0 errors. Real generated-runtime fake-host harness (packs A/B
  compiled from actual CoreCLR packs with component + object extension + auto
  script ⇒ all three context kinds): **194/194 checks PASS**, covering
  multi-runtime A/B routing when B was created last, unscoped ambiguity
  fail-closed with zero host calls, shutdown A while B keeps working, full
  shutdown, idle/release idempotence, reinit/reused pointer, partial-init
  retry, exception unwinding, nested scopes and parallel threads. Existing
  hook harness regression **126/126 PASS**; all **70/70** sample/pack
  projects build Release OK.
- **Real muted spot-check after the change:** newly published debug
  `BindingsProbe` (`16165508…`) with existing debug exe `89026bbd…` (map
  override `Label=HelloMars, Count=7, EmptyKey=`) → exit0/180 frames/audio0/
  clean unload, `Found/HelloMars`, `Count=7`, `Empty`, `Missing`. Republished
  AttachEffectDemo (`cdd5d597…`) on the same exe → exit0/120/audio0/clean
  unload, 4 distinct subjects canonical `Techno` snapshot/live + `Transport` +
  `House` lines **16/16 Present** through the new router; typed config
  override Valid. This is a runtime spot-check, not a real multi-client
  shutdown/reinit probe (managed harness covers those transitions).
- **Managed gates on the committed fix:** CI on `60edc30` **success**; strict
  `-RequireFreshHost` fastloop against existing debug exe `89026bbd…` +
  bridge `521e6f93…`: default **19/19 FRESH** (42.05s), AllPacks **42/42
  FRESH** (118.23s), SDK/packs/probes rebuilt and passing. AllPacks build
  logs had 0 warning diagnostics; default had 13 pre-existing RS2008 analyzer
  release-tracking warnings in the Round47 publish log only, 0 errors.
- **Limits:** direct canonical reads outside any generated scope with more
  than one active runtime intentionally fail closed; an abandoned non-null
  host context that never calls `ReadModelBridge.Release` keeps its entry
  active by design. This converges the C# host-bound provider boundary; it
  does not make Rust `OreoPort` the sole cross-language implementation nor
  add numeric Weapon/Warhead/Projectile/Anim/MapCell C# routing.

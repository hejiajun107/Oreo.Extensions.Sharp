# General primitives backlog — RFC 0002 R26/G12

> **Published architecture backlog.** Baseline: public HEAD `95ff5af` plus the
> user-owned edits to `README.md`, `docs/ROADMAP.md`,
> `docs/rfcs/0001-generic-extension-bindings.md` and
> `docs/rfcs/0002-generated-read-models-and-binding-library.md` (read as
> normative direction; not modified by this review), with Oreo `08a8a64`.
> Source and generated-artifact facts are as inspected at 18:11 on
> 2026-12-24. This is a live backlog; closing evidence is tracked separately.

## 0. Bottom line

- RFC 0002's **direction is implemented** (single Rust ReadModel/OperationEventModel
  source → Python generator → domain-split generated `Oreo.Extensions.Bindings` →
  thin SDK; real read-only Rust `OreoPort`; single C# read-model provider with
  lifecycle leases). That part should not be rebuilt.
- **G2–G12 cannot honestly be recorded as closed today.** Four direct blockers
  are extension-platform gaps that do **not** need a new engine gameplay
  mechanic: (A01) C# has no canonical cross-language provider or public batch
  read path, (A02) the ReadModel schema/value carrier is scalar-only and cannot
  declare strings, general arrays/lists or nullable payloads, (A03) several
  already-existing Host mechanisms are still outside the generated typed
  surface (most engine hooks/decisions, six property setters, `CanEnter` host
  bridge, D21 real revalidation), and (A04) numeric typed C1 breadth plus
  epoch/revalidation is missing. Two further platform items (A05 state edge
  cases, A06 host split/legacy retirement/WASM+fixture evidence) are required
  for RFC compliance and robustness though not every one is a G12 exit gate.
- The genuinely missing **new general primitives** are the B items: a generic
  engine read view for unexported state; stable handles for engine-indexed
  instances (SuperWeapon is the first consumer, not the API name); owned
  animation lifecycle; local selection read/observe/authorized modify; local
  asset resolution/drawing; per-object local brightness/tint contribution and
  redraw; raw pointer/keyboard gesture routing; generic authoritative replicated
  player commands; and, beyond the current scoped proof, a managed deterministic
  simulation-module runtime. Each needs engine API/ABI review, not a feature-
  named binding. They are recorded here so G12 can be reviewed honestly; they
  are not permission to add `Mars*`/`AttachEffect*` host methods.
- Per R26/G12, full Mars UI, full Kratos AttachEffect, BatchBoarding product
  parity and preview.3/NuGet publishing are **not** exit criteria. They are
  pressure tests/follow-up product work. Completing them must not displace the
  A-item platform fixes, and their remaining work must not be mislabeled as
  required platform primitives.

## 1. Current state that is already real (do not rebuild)

| Area | Evidence (source / status) |
|---|---|
| Canonical adapter-owned Rust contracts | `extensions/readmodel/src/lib.rs:1-45`; `extensions/readmodel/src/operation_model/mod.rs`; extension-layer `extensions/readmodel-oreo` only depends on public `vera20k-core` (`extensions/readmodel-oreo/Cargo.toml`; `README.md:1-33`). Zero per-field Oreo engine edits. |
| ReadModel size | Schema dump `specs/readmodel/readmodel.v1.json`: **13 models / 166 fields / 5 optional fields**. `docs/rfc0002-overnight-status.md:19-23`; 45 generated outputs recorded in `docs/ROADMAP.md:301-315`. |
| Generator + freeze | `tools/readmodel_gen/readmodel_gen.py`; `specs/readmodel/freeze-baseline.json`; `tools/readmodel_freeze/check_freeze.py`. Generated assembly: `extensions/src/Oreo.Extensions.Bindings/Generated/`. |
| Operation/EventModel size | `specs/readmodel/operation-model.v1.json`: **18 operations** = 16 `LocalDeferredAction`, 1 `ReplicatedPlayerCommand` (`GrantCredits`), 1 `ReadQuery` (`CanEnter`); **5 hooks** = `FrameEnd`, `ObjectCreated`, `TechnoUpdate`, `TechnoReceiveDamage`, `TakeDamage`. |
| Real Rust read provider | `extensions/readmodel-oreo/src/lib.rs` (`OreoPort`, no per-field methods) reads public engine APIs for Techno/ObjectType/Art/House/Transport/Weapon/Warhead/Projectile/Anim/MapCell; 17/17 real fixture tests per `docs/readmodel-migration-matrix.md:285-290`. It is **not linked into the host** and is not part of default public CI (`extensions/readmodel-oreo/README.md:16-29`). |
| C# provider boundary + lifecycle | `HostReadModelBridge.cs`, `HostReadModelRouter.cs`: one router installed once, per-context leases, innermost ambient scope, fail-closed; generated lifecycle hooks release leases. Verified by 36/36 generator/lifecycle guards and 194/194 real-runtime fake-host lifecycle checks (`docs/ROADMAP.md:448-479`). Preserve this while changing the provider. |
| C# read handles | Generated canonical handles (`Techno`, `House`, `ObjectType`, `Art`, `Transport`, `Weapon`, `Warhead`, `Projectile`, `Anim`, `SuperWeapon`, `MapCell`, `ConfigSection`) and `PassengerRoster` expose live read-only properties and explicit point-in-time `ReadState()`/`*Record` copies; R21 naming and R22 live-vs-copy docs are generated (`extensions/src/Oreo.Extensions.Bindings/Generated/techno/Techno.g.cs:9-14,143-147`). |
| C# host read bridge as shipped | `HostReadModelPort` is one handwritten closed adapter using Host `Get` (Reader + Money), category-5 `IniValue` (ART presence), documented roster window constants; it returns honest `Unsupported` for TypeField, WeaponField, WarheadField, ProjectileField, AnimField, MapCellField and Custom (`HostReadModelBridge.cs:108-270`). Default CI/managed tests cover the legacy-backed subset. |
| Phase 2 operation migration | All 16 public typed verbs forward through generated `LocalActionProxy`/receipts via `HostActionBridge`; roster/read-only getters forward through generated bindings; D21 `GrantCredits` forwards through generated `ReplicatedCommandProxy` via `HostReplicatedCommandBridge`; five hooks use generated payload/result/delegate types with a bounded legacy `*Call` bridge (`docs/rfc0002-overnight-status.md:51-73`; `docs/ROADMAP.md:181-315`). |
| C1 typed scalar config | Three-way Missing / explicit Empty / Value in engine (`Oreo/src/rules/extension_ini.rs:20-64`), NUL-marker Host category-4 contract, binary snapshot persistence; SDK `FeatureIniSchema`/`TypedFeatureSection` supports bool/int/long/string-enum/string with defaults, ranges, empty policy and non-defaulting invalid statuses (`extensions/src/Oreo.Extensions.Sdk/FeatureIni.cs:1-7,21-111,264-330,528-635`). |
| Per-object extension state | `[OreoObjectExtension]` + `[SaveField]` generated OEXT codec/state, transactional save/load; broad shapes include scalars/enums/OreoRandom/string, `Nullable<T>` primitives/enums/random, 1-D arrays/`List<T>` of supported scalars/string, dictionaries with string/int keys, flattened custom structs (`ObjectExtensionGenerator.cs:225-253`; `ObjectExtension.cs:38-41,1375-1390`). |
| Scoped pressure-test evidence | AttachEffectDemo uses typed C1 config + generated hook payloads + generated Techno/Transport/House reads; real damage-triggered attach→Modify→AttachAnimation→expire ran on debug/release muted clients (`docs/rfc0002-overnight-status.md:92-113`; `docs/ROADMAP.md:415-427`). Mars UnitFilterBarCore/Presenter/CameoResolver pure-core uses generated Techno/Art reads for layout/grouping/filter/presenter cache/select-deselect **intent**; no rendered/click-driven UI (`docs/ROADMAP.md:429-446`). These are partial consumer evidence, not full feature delivery. |

## 2. Classification and exit interpretation

- **A — platform gaps fixable with existing engine mechanisms.** Work belongs in
  the extension adapter/generator/bridge/SDK, host plumbing, or verification;
  no new authoritative gameplay mechanic. These are the direct gates to close
  before claiming G2–G12.
- **B — missing general primitives requiring engine API/ABI review.** They
  expand the covered surface. R26/G12 requires that they be *recorded here and
  reviewed as general primitives*, not implemented as feature-named bindings.
  A feature whose essential behavior needs an unimplemented B primitive is
  outside the currently covered surface and cannot be used to claim G12 for that
  behavior. Implementing all B items is not a stop condition for closing the
  present P0, but each is a real prerequisite for the corresponding reusable
  capability and for full Slice 2–4 coverage.
- **C — explicitly not exit criteria.** Full sample features/productization,
  preview packaging/publication and private-engine mirrors. Track separately.

**G12 exit test this backlog supports:** for a feature composed only of the
already-modeled domains/operations/hooks/config/state and any delivered general
primitives, the feature changes only extension-pack C#/INI/schema/scripts; every
remaining gap is a named reusable primitive with acceptance criteria, not a
manual read/verb/id/bridge edit. Today A01/A02/A03/A04 fail under that test;
B01–B09 are the explicit general backlog.

## 3. Summary

| ID | Gap (generic name) | Class | Gate impact | Size / risk | Primary dependency / review |
|---|---|---|---|---|---|
| **GP-A01** | Canonical cross-language read provider + public snapshot/batch path | A | Direct: R25, G11, G12, G4 batch; Phase 4 real consumers | XL / High | Generator+provider owner; host/bridge ABI review if new generic read callback; preserve current router lifecycle |
| **GP-A02** | ReadModel value-schema expressiveness (strings, bounded/dynamic arrays, nullable, composites) | A (some sources need B01) | Direct: G4, R7, R26 declaration+regenerate | L / Medium-High | Python generator + schema/versioning; ABI-safe string/list view review |
| **GP-A03** | Generated typed coverage for existing mechanisms: remaining hooks/decisions, property setters, `CanEnter`, D21 real evidence | A | Direct: G6, R19, G12, R22 | L / Medium | OPS + runtime owner; hook bridge; engine callsite review for typed results; no new authority mechanism |
| **GP-A04** | Numeric C1 breadth + epoch/revalidation + generated config-section read/evidence | A | Direct: G4 (C1 H1), R26 config; A02 for list values | M–L / Medium | CFG + generator/runtime; engine-verifier for WASM/fixture; no per-mod platform schema |
| **GP-A05** | State codec edge shapes + codec diagnostics/evolution | A | Conditional: R26 state breadth; not every item blocks G12 | M / Medium | CFG + generator; additive format policy; B02 for SuperWeapon state |
| **GP-A06** | Host modularization, legacy-path retirement, WASM/new-target compatibility evidence | A | Direct: R11 MUST, Phase 3; release hygiene | M–L / Medium | Engine+platform split; staged no-behavior-change; WASM/fixture owner |
| **GP-B01** | Generic engine read view for unexported read-only state | B | Expands G4 coverage; prerequisite for some A02 fields | XL / Medium-High | Engine maintainers + one-time generic API review; no per-field accessors |
| **GP-B02** | Stable handle for engine-indexed instances (SuperWeapon first) | B | Needed for SuperWeapon model; G4 breadth | M / High | Engine API/save-migration review; A01 for C# delivery |
| **GP-B03** | Owned animation lifecycle (create/attach handle, hold/detach, expiry/ended) | B | Needed for full Kratos-style/visual lifecycle; not full-sample exit | L / High | Engine + ABI/OperationModel review; A03 typed anim events |
| **GP-B04** | Local selection read/observe + engine-authorized local select/retain/cancel | B | Needed for Mars selection/interaction; not full Mars exit | L / High | App input/engine + UI/hook runtime review; new local event/callback |
| **GP-B05** | Local asset resolution + drawing primitives | B | Needed for rendered Mars/filter UI; not full Mars exit | L–XL / High | Renderer/UI/asset-cache + protocol/ABI review; A02 for string metadata |
| **GP-B06** | Per-object local presentation contribution (brightness/tint) + redraw | B | Needed for SelectionHighlight/local effect visuals; not full-sample exit | L / High | Presentation/engine + client runtime/ABI review; B04 for Mars selection; reuse `LocalLook` if possible |
| **GP-B07** | Raw local pointer/keyboard gesture stream with capture/cancel | B | Needed for BatchBoarding/drag interactions; not full Mars exit | L / High | Input/UI + ABI review; B08 for command submit |
| **GP-B08** | Generic authoritative replicated player-command channel | B | Needed for BatchBoarding/future replicated UI commands; not current P0 exit | XL / Very High | Engine/net + ADR/policy + ABI review; requires user/security decision; A03 operation runtime |
| **GP-B09** | Managed deterministic simulation-module runtime (phases/contributions/events) | B | Beyond current G12 covered surface; required only for arbitrary simulation extensions/full Kratos variants | XL / Very High | Architecture + engine runtime + ABI/performance review; reuse WASM `SimModule` concepts |
| **GP-C01…C06** | Full Mars UI, BatchBoarding productization, full Kratos variants, preview.3/NuGet, per-mod generated config classes, exhaustive private mirrors | C | **Not exit criteria** per R26/G12 | — | Product/release decisions; do not turn into feature-named bindings |

---

## 4. Class A — existing-mechanism platform gaps

### GP-A01 — Canonical cross-language read provider and public snapshot/batch path

**What general capability is missing.**
One canonical read-model provider path that every managed extension uses for
every modeled family, with snapshot/batch access as the primary public read
path. Today C# reads go through `HostReadModelPort` over the legacy per-field
Host `Get` callback/category-5/Money/roster constants; that port answers
`Unsupported` for the closed numeric families `TypeField`, `WeaponField`,
`WarheadField`, `ProjectileField`, `AnimField`, `MapCellField` and `Custom`
(`HostReadModelBridge.cs:145-177,268-270`). The real Rust `OreoPort` already
reads those families over public `vera20k-core` APIs, but C# never invokes it
(`extensions/readmodel-oreo/Cargo.toml`; `README.md:16-29,67-72`). C# has no
public batch API across handles: generated `ReadModelRuntime` exposes internal
single-fill functions and each generated live property calls `ReadState()`
again (`Generated/ReadModelProvider.g.cs:405-449`; `Generated/techno/Techno.g.cs:42-143`).
R25 explicitly requires one batch/snapshot API from C# with no per-field host
round-trip for a snapshot; R26 says a new field from an existing exported source
must need only an adapter declaration/source + regenerate, with no hand-written
C#/host route map.

**Why it is not derivable from existing exported sources, and why not add fields.**
The provider mismatch is in the extension platform boundary, not in engine data:
the Rust port and C# host live on opposite sides of the host ABI and are not
wired. Adding one new-family field in C# today would require a manual arm in
`HostReadModelPort` (and possibly a new Host callback/ABI), which is precisely
the per-feature platform edit R26 forbids. The existing C# router fixes
single-provider lifecycle; it does not make the Rust port reachable or batch
fields. A `ReadState()` per property also multiplies host callbacks by the
number of declared fields and repeated property accesses.

**Current workaround / defer status.**
Legacy Host `Get`/`IniValue`/Money/roster paths serve legacy fields; Rust
`OreoPort` serves real fixtures only in its own integrated-checkout crate; C#
tests and managed samples cover the legacy subset. New numeric families are
honest `Unsupported` in C#. `docs/rfc0002-overnight-status.md:47-49,129-139`
and `docs/ROADMAP.md:448-479,492-505` record this as open; the 12:00–13:00
single-provider fix explicitly does not make Rust `OreoPort` the
cross-language provider or add the missing C# numeric routing.

**Consumers enabled (multiple).**
Mars UnitFilterBar/SelectionHighlight/BatchBoarding (Weapon/Projectile/
TypeField/Art values, per-frame per-object reads); Kratos AttachEffect
(Weapon/Warhead/Projectile/Anim reads and type metadata); generic UI/inspection
HUDs; any mod enumerating or batch-reading many objects/cells; performance of
all generated handles.

**Acceptance criteria / closing evidence.**
1. Exactly one canonical generated provider path is used by real C# extensions
   in both NativeAOT and CoreCLR packs; no parallel legacy stub supplies the
   same modeled fields. The existing single-provider lifecycle/scope tests stay
   green (36/36 generator guards and the 194/194 real-runtime lifecycle harness,
   plus hook regression), or are replaced by equal/better evidence.
2. On real muted debug and release hosts, a C# probe reads every family that
   `OreoPort` marks Present for real fixtures (Techno including optional field
   statuses, ObjectType, Art, House, Transport, Weapon, Warhead, Projectile,
   Anim, MapCell, PassengerRoster) and obtains the same values/statuses as the
   Rust port/legacy reads where they overlap. Missing/Gone/Unsupported/
   InvalidArgument/Overflow/HostUnavailable cases are tested, never zeroed.
3. A generated public batch API returns explicit per-item status/values in
   caller order for N targets (mixed present/gone/invalid included). Snapshot
   reads do not dispatch one host callback per field: instrument the host
   callback/batch count and prove a bounded call count per snapshot/batch
   (target: one provider/batch entry per batch; at most one per target if the
   approved ABI is per-target, never `N_fields × N_targets`). Record the exact
   measured counts for a single target and a multi-target batch.
4. C# generated per-property reads no longer silently cause repeated full
   refetch loops in documented primary usage; the primary docs/examples use a
   batch/record read once per callback/frame, and performance evidence covers a
   realistic Mars/Kratos read set.
5. Adding a fixture field backed by an existing exported source requires only
   an adapter model/source declaration plus regeneration; a C# host fixture test
   reads it on the real provider without editing `HostReadModelPort` or adding
   a C# per-field switch. Adding a new fixture family uses the generic closed
   source/provider mechanism, not a named feature callback.
6. ABI/compatibility story is explicit. If a new generic read/batch callback or
   host table is required, it is additive, versioned, guarded and checked with
   the ABI/layout tools; frozen public structures are not silently repurposed.
   `ext_native.rs` does not grow another per-family match arm.
7. Legacy `Host Get` branches are either served by the canonical provider or
   explicitly marked frozen legacy-only with a removal path; no per-field
   binding annotations/accessors are added to Oreo core.

**Rough size/risk, dependencies, review.**
XL (roughly 8–15 engineer-days), high risk: touches provider adapter, generated
C# runtime, host/native bridge and C#/CoreCLR invocation, real probes and
performance evidence. Depends on GP-A02 for non-scalar values and on an agreed
provider transport (link the extension-layer Rust provider into the host versus
extend one generic host read callback; ARCH owns the decision). Preserve
GP-A01's single-provider lifecycle semantics. Review: extension-platform
provider owner + ARCH, native/CoreCLR bridge, engine maintainers for any generic
read export, ABI review. Do not solve by adding per-field `HostGet` cases.

### GP-A02 — ReadModel value-schema expressiveness: strings, arrays/lists, nullable and composites

**What general capability is missing.**
The generated schema and value carrier cannot express general semantic strings,
variable/bounded arrays or lists, nullable/optional values, or composed records.
The generator's primitive map is only integer/float/bool primitives
(`tools/readmodel_gen/readmodel_gen.py:54-68`); the C# internal generic slot has
only `Empty/I64/U64/F64/Bool` (`Generated/ReadModelProvider.g.cs:10-23,51-60`).
The only non-scalar special case is the fixed `[ObjectId; 128]` passenger roster
with per-slot `ReadStatus` (`tools/readmodel_gen/readmodel_gen.py:214,1268-1287,1841-1852`;
`extensions/readmodel/src/transport.rs`). `@optional` is scalar default+status;
it is not a general nullable value. Consequently many real semantic fields are
not declarable and were simply left out of the 166 fields: warhead armor
`Verses[11]`/debris/AnimList/strings/bitmask house rules (`warhead.rs:8-13`),
weapon reports/anim names/colors/strings/Ammo cost (`weapon.rs:8-11`),
ObjectType string/image/armor/record metadata (`object_type.rs:4-6`), anim
optional slots (`anim.rs:8-10`), projectile `Option<u16>` timers
(`projectile.rs:11-14`), and config entries. The four explicitly deferred
fields are projectile owner, SuperWeapon type/owner and config entry count.

**Why it is not derivable from existing exported sources, and why not just add fields.**
Some of these values are in exported Rust views/strings/arrays, and others are
not (GP-B01). Even where exported, the ReadModel has no declared type, wire
encoding, generated C# type, status rule or length bound for them. A new manual
`TryReadTypeText`-style getter would violate R1/R21/R26 and could not preserve
Missing vs empty, per-element status, or overflow.

**Current workaround / defer status.**
Scalar fields are copied into 64-bit slots; roster uses a fixed special case;
some text lookups remain legacy handwritten `TypeText` helpers; array/string/
nullable fields are omitted/deferred (status `docs/rfc0002-overnight-status.md:129-135`;
matrix updates `docs/readmodel-migration-matrix.md:216-229`).

**Consumers enabled (multiple).**
Mars UnitFilterBar cameo keys/art strings/armor/visibility metadata and grouped
filter records; Kratos weapon/warhead lists, `Verses`/armor and targeting data;
generic type/asset metadata browsers; config lists; any future model field
whose natural domain value is text/list/optional.

**Acceptance criteria / closing evidence.**
1. The schema/generator supports at least: bounded length-prefixed strings with
   explicit missing-vs-empty; fixed/bounded lists with element count and
   per-element or aggregate overflow/missing status; a general nullable/optional
   encoding distinct from failure; and generated enum/newtype/list/record
   composition. ABI-safe owned/copied views are defined (no raw pointers/UTF-8
   interior references exposed to mod code).
2. `ValueSlot`/port/generated C# and Rust readers represent those types with
   defined ownership/lifetime and conversion rules; failures never become
   successful defaults. Unit tests cover empty string vs Missing, null/None vs
   Unsupported, zero-length list vs Missing, max-length boundary and overflow.
3. Fixture fields of each shape regenerate mechanically and are read from the
   real cross-language provider on both backends (coordinated with A01).
4. At least the real model gaps needed by the covered Mars/Kratos consumers are
   declared and read with real fixtures; deferred reason comments are updated
   only when a real source exists.
5. Schema/version/freeze policy is stated: additive within model major; generated
   descriptor/assertions/schema hash update; no hand-edit to generated files.
6. A new field of a supported shape still needs only model/source declaration +
   regeneration (no new C# switch/provider method).

**Rough size/risk, dependencies, review.**
L (roughly 5–8 engineer-days) for schema + scalar/list/string/nullable core;
larger if arbitrary nested composites or shared views are required. Medium-high
risk: value layout/ABI crossing, string lifetime, versioning. Depends on GP-B01
for fields with no exported source; on GP-A01 for end-to-end C# evidence.
Review: generator owner, ABI/schema reviewer, extension adapter. Follow the
incremental pattern: add shapes only with fixtures; do not turn this into a
generic reflection mirror of engine structs.

### GP-A03 — Generated typed coverage for existing mechanisms (hooks/decisions, property setters, `CanEnter`, D21 real evidence)

**What general capability is missing.**
Generated typed callbacks/proxies for mechanisms the engine **already** exports
or dispatches:
- **Hooks/decisions.** The engine ABI declares Hook IDs 1–23, with
  `ScenarioStart=2`/`ScenarioEnd=3` still D19-deferred, and dispatches at actual
  callsites/export functions for hooks 1, 4–21 plus prototype ProjectileFrame=22
  and Launch=23 (`Oreo/src/sim/ext_native.rs:5261-5620,5740-5777`;
  `specs/hook-callsite-mapping.md:80-120`). The Operation/EventModel currently
  declares only five: `FrameEnd`, `ObjectCreated`, `TechnoUpdate`,
  `TechnoReceiveDamage`, `TakeDamage` (`specs/readmodel/operation-model.v1.json:1010-1235`).
  `Component.cs:72-93` still exposes handwritten raw `*Call` callbacks for
  Anim/Bullet/House/SuperWeapon/TechnoPut/Remove/ObjectDestroyed/
  BulletDetonate/TechnoFireAt/ProjectileFrame/Launch/Logic hooks; the generator
  only bridges typed payloads for the five modeled hooks. R19 says hook/event/
  decision signatures MUST be generated where mechanical; G12 says any
  engine-supported hook used by extensions MUST have generated typed callbacks
  without an SDK patch.
- **Typed setters.** Six public legacy property setters remain handwritten:
  `Techno.Health`, `HealthPercent`, `Owner`, `Mission`, `Rank`, `Ammo`
  (`TypedApi.cs:367-395,700-765`). They call SDK-internal `SetRaw` →
  `ExtensionContext.TrySetProperty` → Host `Set` (`TypedApi.cs:328-329,1407-1410`;
  `Component.cs:433-437`), whose engine half already exists in
  `apply_host_set` for properties 1, 3, 5, 12, 14, 16 (`ext_native.rs:3096-3194`).
  There is no OperationModel declaration/typed proxy/receipt for these writes,
  so R2/R3/R22 ("writes through generated operations/commands") is only partly
  met and each new write still risks a manual SDK path.
- **`CanEnter` ReadQuery host.** `CanEnter` is declared and generated as op
  2001 with `IReadQueryHost`/`ReadQueryProxy` (`Generated/Operations/Queries.g.cs:28-70`),
  but the SDK has no real `IReadQueryHost` implementation; only generated
  `FakeReadQueryHost` exists. The engine relation already exists as public
  `Simulation::can_enter_transport` / transport query code referenced by
  `app/input/ferry.rs:22,856` and `docs/readmodel-migration-matrix.md:119`.
  The generated contract is not usable from a real pack.
- **D21/G6 evidence.** D21 `GrantCredits` is a generated proxy + thin
  `HostReplicatedCommandBridge` over the unchanged legacy native callback; the
  status explicitly says D21 remains PARTIAL and real T1–T4 smokes were not
  rerun for this slice (`docs/rfc0002-overnight-status.md:62-66`). Fake-host
  parity is not full G6 evidence.

**Why it is not derivable from existing exported sources, and why not add fields.**
The engine callbacks/actions/setter mechanism already exist; the missing thing
is a single generated semantic contract and typed C# boundary that every
consumer reuses. Exposing raw `*Call` structs or handwritten setters as the
public future grows a second manual surface, the exact regression R1/R13/R19
freeze.

**Current workaround / defer status.**
Legacy raw `*Call` overrides plus `LegacyHookBridge`; handwritten setters using
internal Host `Set`; `CanEnter` reachable only through fake host/legacy engine
code; D21 through the D21 bridge. All are listed as residual in
`docs/rfc0002-overnight-status.md:66-72,134-135` and roadmap Phase 2 status.

**Consumers enabled (multiple).**
Kratos AttachEffect lifecycle (AnimUpdate/AnimLateUpdate, SuperWeaponLaunch,
TechnoPut/TechnoRemove/ObjectDestroyed/TechnoFireAt/etc.); Mars feedback/input
policy (House/Bullet/Anim hooks, `CanEnter`, property writes for own selection
or UI-driven actions); existing scripts/sample packs; any extension that needs
stock callbacks or writes without an SDK patch.

**Acceptance criteria / closing evidence.**
1. **Hooks:** every engine-supported hook/decision currently dispatched (all
   except the explicitly D19-open ScenarioStart/End, and with 22/23 marked
   prototype until their callsites are approved) is declared in the
   EventModel with typed payload/result/callback kinds and generated C#
   delegates; legacy raw `*Call` bridge remains only as compatibility
   translation. Generated typed callbacks are exercised in a real pack on at
   least one previously unmodeled subject hook (for example AnimUpdate),
   one decision hook with result baseline/Handled/HasResult chain semantics,
   and SuperWeaponLaunch. Hook order/timing/reentrancy tests remain green; no
   new handwritten payload struct or public callback signature in samples.
2. **Setters:** the six property writes are declared as generated write
   operations over the existing Host `Set` mechanism with typed request/result,
   range/clamping/queued-only semantics, read-back rules and generated guards;
   public setters forward through generated proxies (or are removed in favor of
   them while preserving legacy behavior until the migration baseline permits
   removal). No public path uses `SetRaw`/raw property ids; fake-host and real
   muted probes cover accepted, invalid, wrong-owner/refused and
   read-before-drain behavior.
3. **`CanEnter`:** a real SDK host implementation of `IReadQueryHost` calls the
   existing engine relation through the approved generic read/query boundary
   (not fake host), with stable target pair handling and explicit
   Ok/Unavailable/Unsupported/InvalidArgument/Refused statuses; generated
   proxy is callable from a real pack and results match engine fixtures,
   including non-transport/invalid/gone subjects. If the relation needs a new
   generic provider callback, keep it declared once and shared with other read
   queries.
4. **D21:** rerun real T1–T4 (and record debug/release, NativeAOT/CoreCLR if
   available) against the generated-proxy path; capture exact receipts/credits
   and confirmation that authorization/issuer/replication/checksum/replay stay
   handwritten. Do not describe fake-host parity as real D21 validation.
5. No frozen ABI struct/layout changes for existing callbacks unless separately
   reviewed and versioned; Operation/EventModel descriptors/schema/docs/tests
   regenerate mechanically; freeze check accounts for deliberate migration only.

**Rough size/risk, dependencies, review.**
L (roughly 5–8 engineer-days) for hooks + setters + CanEnter bridge + D21
revalidation, assuming existing raw ABI fields can be copied into generated
typed contracts. Medium risk: hook timing/decision chain and D21 validation have
engine/network dependencies. Depends on GP-A01 for the generic provider boundary
where read queries use it; GP-A02 only if hook payloads need new string/list
types. Review: OPS/operation-runtime owner, engine callsite owner for each hook,
network/D21 verifier. No new authoritative gameplay mechanism is needed.

### GP-A04 — Functional config C1: numeric breadth, epoch/revalidation and config-section read/evidence

**What general capability is missing.**
1. **Value breadth in the generic typed config framework.** `FeatureIniSchema`
   currently supports bool, int, long, enum-from-string-list and string; no
   `float`/`double`, unsigned/short types, flags, or lists/arrays
   (`FeatureIni.cs:264-330,520-526`; `artifacts/round86/swarm-cfg/DESIGN.md:57-66`).
   Pack schemas are handwritten declarations in pack code (e.g.
   `extensions/samples/AttachEffectDemo/AttachEffectConfig.cs`), which is
   correct ownership under R26; a pack-attribute generator (if wanted) would be
   a one-time generic enhancement whose output lives in the pack assembly, not
   a platform key table.
2. **Epoch/reload contract.** Engine has a scenario epoch and epoch callback
   (`begin_scenario_epoch`/notification), and C1 persists explicit-empty state;
   but there is no SDK `FeatureIniSchema` cache/holder/invalidation primitive
   and no documented reload policy tested across a fresh scenario/rules
   reload. The sample caches config once. `Oreo/src/rules/extension_ini.rs:34-37,160`
   states scenario/epoch reload rules are not provided; CFG design confirms no
   config epoch registry and that the current sample violates read-per-epoch
   policy (`artifacts/round86/swarm-cfg/DESIGN.md:642-663`).
3. **Config-section summary/entries.** `ConfigSectionSnapshot` declares only
   section-name hash + status with `entry_count` deferred because no exported
   config-section iteration API exists (`extensions/readmodel/src/config.rs`;
   `source_table.rs:225`). C1 reads individual keys only via one Host
   `IniValue` call per key; there is no generated section/entries view.
4. **Verification/compatibility.** New `FEATURE_EMPTY_STATE` snapshot layout has
   not been built for the browser/WASM target; there is no checked-in frozen
   fixture written by the new writer, and no explicit C1 epoch-reload test
   (`docs/rfc0002-overnight-status.md:83-90,136-137`; CFG design §5).

**Why it is not derivable from existing exported sources, and why not add per-mod classes.**
Scalar validation can already be done by generic SDK code, but lists/floats and
reload semantics need generic framework work, not one class per mod. The
engine exposes typed config via raw key lookup; a section model needs an
exported read view or adapter source (GP-B01) and schema support (GP-A02).
R26 puts mod-specific schema declarations in extension code, so generating a
platform-owned class per mod would be the wrong fix.

**Current workaround / defer status.**
Pack-local scalar `FeatureIniSchema`; raw `TryReadFeatureIni` for keys outside
it; cached sample values not refreshed on new epoch; `ConfigSectionSnapshot`
returns status only; WASM/fixture/epoch tests pending.

**Consumers enabled (multiple).**
Mars feature settings (H1 loading/overrides/empty policies), Kratos
AttachEffect config, any multi-key mod feature, config inspection UI, future
per-mod typed list settings.

**Acceptance criteria / closing evidence.**
1. Generic typed config supports the agreed minimum additional value shapes
   (at least bounded `String[]`/`int[]`/enum-list and floating/unsigned scalar
   where consumers need them), with explicit delimiter/empty-element rules,
   defaults, range validation, and Missing/Empty/Invalid/host-error statuses
   never collapsing into silent defaults. Tests cover malformed, empty, too
   long, out-of-range and valid list values.
2. A documented epoch/revalidation contract exists: either reads remain
   per-call/per-epoch and generated runtime invalidates any SDK cache/holder on
   scenario epoch (with restore policy stated), or an explicit read API returns
   a cache/generation token. The sample no longer serves stale cached config
   across a fresh scenario/epoch. Evidence: real or harness epoch change shows
   old cached scalar/list values replaced by new-epoch values; save/load retains
   explicit empties and authored order as documented.
3. Generated config-section summary/entries become real and tested:
   section status and entries read without engine-private access; Missing vs
   present-empty vs explicit-empty values distinct; count/overflow bounded;
   C#/Rust statuses match real fixtures. If a generic config read export is
   needed, it is one reusable engine API (GP-B01), not a config-key accessor.
4. WASM browser-target build is run for the current snapshot layout (or an
   explicitly recorded environment limitation); a frozen fixture is written by
   the current writer at the new layout and checked in with provenance; an
   explicit epoch-reload test/artifact is recorded. Do not hand-edit a reported
   layout constant; use the host-generated layout path.
5. No mod-specific keys are added to `extensions/readmodel/src/config.rs`,
   generated Bindings, engine core or a shared ABI table. Pack-local schema
   generator emission, if provided, stays in the pack assembly and is optional
   to gate closure.

**Rough size/risk, dependencies, review.**
M–L (roughly 4–8 engineer-days) depending on list shape and whether a generic
config read view is needed. Medium risk: config format/versioning and epoch/
restore interactions. Depends on GP-A02 for list/nullable schema; GP-B01 for
section entry export if not already public; engine-verifier/CFG for WASM,
fixture and epoch evidence. Review: CFG/config-state owner, generator/runtime
owner, engine verifier. Do not conflate C1 pack schema with ReadModel config
metadata gen.

### GP-A05 — Typed persisted state edge shapes, diagnostics and evolution

**What general capability is missing.**
Per-object extension state is already a general framework, not a blank slate.
The remaining reusable gaps exposed by CFG's inventory are:
1. Type/shape edge cases in the OEXT codec/generator: nested
   collections/dictionaries, nullable collections/dictionaries/structs,
   collections/dictionaries of custom structs, non-string/int dictionary keys,
   BCL/generic structs are unsupported (`ObjectExtensionGenerator.cs:247-252`;
   `artifacts/round86/swarm-cfg/DESIGN.md:538-565`).
2. No field-level schema evolution/defaults: only whole-type
   `Version`/`Schema` exact match with fail-closed `VersionMismatch` and full
   rollback; additions/removals require bumping schema; no per-field migration
   or field-level optional status.
3. Component `[SaveField]` (serialized by `OnSaveState`/`OnLoadState`) silently
   skips unsupported shapes instead of issuing a generator diagnostic; only
   direct scalars/OreoRandom/string are supported
   (`artifacts/round86/swarm-cfg/DESIGN.md:554-559`).
4. No per-object SuperWeapon state: `ObjectCategory.SuperWeapon` is rejected
   for `[OreoObjectExtension]`; only type-level extension state exists
   (`Attributes.cs:110-125`; CFG design §4.4 item 7). Workaround is type-level
   state; per-instance state depends on GP-B02.
5. Top-level string bounds hardening if untrusted mod-authored state strings
   need a uniform failure bound (existing valid bytes must stay identical; CFG
   design §4.4 item 6).

**Why it is not derivable / why not add ad hoc fields.**
These are codec/generator capability limits, not missing per-object fields.
Flattening records into parallel arrays/dictionaries works only until nested
collections are needed; silently skipping an unsupported component field can
lose state. Additive encodings/diagnostics must be designed once for all
extensions, never per feature.

**Current workaround / defer status.**
Use supported scalar/flat records/1-D arrays/dictionaries; custom manual
`OnSaveState`/`OnLoadState` for components; bump schema/version for any change;
type-level state for SuperWeapon. No failure has been reported for the scoped
AttachEffect/Client probes, which use scalar `[SaveField]` values.

**Consumers enabled (multiple).**
Kratos richer effect instances/sources/timers/modifier handles; Mars per-feature
object state; any extension persisting lists of records or optional sub-records;
state migration across mod versions.

**Acceptance criteria / closing evidence.**
1. For each missing shape adopted, define an additive encoding with explicit
   bounds/order and generator tests; existing R55/R62/R64 bytes remain
   byte-identical for supported shapes. Do not add shapes merely to mirror
   arbitrary CLR object graphs.
2. Component `[SaveField]` unsupported/invalid declarations produce a
   deterministic generator diagnostic (no silent field omission), or the
   framework explicitly routes them through documented manual state; tests
   assert the diagnostic.
3. Schema evolution policy is documented and tested for at least additive
   field defaults or an explicit per-field version mechanism; mismatch remains
   fail-closed and rollback atomic. Older saves with the supported policy
   restore after schema bump.
4. OEXT round-trip/hash/save/load/replay tests include null/empty/boundary list,
   dictionary and nested-record cases; malformed/truncated input fails closed
   with no partial state commit.
5. SuperWeapon per-object state is available only together with GP-B02's stable
   handle (or explicitly documented as type-level-only until then), with tests
   across grant/regrant/save/load.

**Rough size/risk, dependencies, review.**
M (roughly 3–5 engineer-days) for diagnostics + state tests and selected
additive shapes; more if many shapes are pursued. Medium risk: persisted-binary
format and migration; do not change existing layouts casually. Dependencies:
CFG/state codec owner; B02 for SuperWeapon per-object state. This item is a
quality/coverage improvement; it is not the main G2–G12 blocker unless a
covered feature needs a missing shape.

### GP-A06 — Host modularization, legacy-path retirement and WASM/new-target compatibility evidence

**What general capability is missing (platform hygiene and compliance).**
- R11 says `ext_native.rs` MUST be split into domain host modules before more
  bulk read code is added (`docs/rfcs/0002-generated-read-models-and-binding-library.md:271-274`).
  The file is still a monolith: 593,007 bytes / 13,454 lines, containing
  discovery, ABI, host `Get/Set/Action/Modify`, all hook dispatch, UI callbacks,
  state hash/save/load and a large embedded test module (`ext_native.rs:1-55,5780-13454`).
- Legacy per-field `host_get` branches remain a second data source alongside
  the generated ReadModel. Long-term there must be one canonical provider path;
  otherwise semantics drift (for example legacy `Reader 36` absent, defaults,
  optional status distinctions). A01 supplies the replacement; A06 tracks the
  retirement and modular ownership so no new read family lands in the legacy
  switch.
- Compatibility evidence pending: browser/WASM build with the new snapshot
  layout, a frozen fixture written by the current snapshot writer, and an
  explicit C1 epoch reload test (see A04). These are verification gates, not
  new gameplay mechanics.

**Why it is not derivable / why not defer indefinitely.**
R11 is a normative RFC MUST and Phase 3 is on the roadmap; adding more
per-field branches/hook cases to the monolith makes each future general
primitive riskier and keeps the forbidden second model alive. The split and
legacy retirement can be staged behind the A01/A03 boundaries with no behavior
change.

**Current workaround / defer status.**
Domain model modules exist separately (`extensions/readmodel/src/*`), generated
C# is split by domain, but the engine-side host adapter is monolithic. Legacy
`Host Get` still serves many scoped probes. WASM/fixture/epoch pending are
recorded in status (`docs/rfc0002-overnight-status.md:129-139`; CFG §5).

**Consumers enabled (multiple).**
Every extension and future general primitive: maintainable host boundaries,
less ABI/behavior risk, predictable replay/save compatibility; real browser
support for C1 persistence.

**Acceptance criteria / closing evidence.**
1. `ext_native.rs` is split into domain modules under a clear host module
   layout (loader/ABI, generic read, host writes/actions, hooks/events,
   UI/commands, state persistence, tests); no behavior/ABI/schema change;
   existing tests are moved with equivalent coverage; per-module ownership is
   documented. Land in reviewable mechanical slices, not one unverifiable move.
2. No new per-field read branch or manual hook case is added to the monolith
   after this backlog is published; new fields/hooks follow A01–A03.
3. Legacy host `Get`/manual SDK branches are removed or reduced to explicitly
   documented frozen compatibility shims once generated/canonical coverage
   passes parity; a search/architecture guard fails if a new manual property
   id/accessor/anchor is introduced.
4. WASM target builds for the current snapshot layout; a checked-in frozen
   new-target save fixture with provenance and a current explicit epoch-reload
   test/artifact exist (coordinate with A04).
5. ABI freeze/layout checks and real debug/release probes remain green after
   each mechanical split; runtime performance regression is bounded and
   measured.

**Rough size/risk, dependencies, review.**
M–L (roughly 4–8 engineer-days) for split + retirement + compatibility evidence,
medium risk (large mechanical refactor with many callsites; host/UI/state
ownership). Depends on A01/A03 for retirement order; no new engine chemistry
except the separately reviewed generic exports already counted in B01/A01.
Review: engine/platform maintainer, bridge owner, CFG/state owner for
WASM/fixture/epoch.

---

## 5. Class B — missing general primitives requiring engine API/ABI review

Each item below is a reusable capability, not an AttachEffect/Mars-named
binding. Sizes are rough engineer-days and assume a reviewed design; all need a
second generic consumer or contract tests proving generality beyond the seed
consumer (RFC 0001 §4/5).

### GP-B01 — Generic engine read view for unexported read-only semantic state

**Capability missing.** A separately reviewed, generic engine-owned read view
that exposes semantic read-only state not reachable through existing public
`Reader`/rules/ART/config APIs. It must be target/view based and typed-slot/
status based, not a per-field accessor registry inside engine core. It exists
because exported Rust APIs are incomplete, not because extension bindings are
allowed to add fields inside Oreo.

**Evidence of need.**
- Techno `DoorOpen` uses Reader 36, whose engine accessor `GameEntity::door_phase`
  is not public; `OreoPort` honestly returns `Unsupported`
  (`docs/ROADMAP.md:138-146`; `extensions/readmodel/src/generated/source_table.rs:65-66`;
  `docs/rfc0002-overnight-status.md:47-49`).
- Projectile `owner` has no authoritative public getter (only firer palette
  house), deferred (`extensions/readmodel/src/projectile.rs:5-14,27-35`).
- Config section `entry_count`/entries has no exported iteration API
  (`extensions/readmodel/src/config.rs`; `source_table.rs:225`).
- Warhead/weapon/ObjectType strings/lists and optional runtime slots are not
  all publicly reachable, on top of GP-A02's schema limit
  (`warhead.rs:8-13`; `weapon.rs:8-11`; `object_type.rs:4-6`; `anim.rs:8-10`).
- `Reader::read`/`read_sim_property` are `pub(crate)` inside `ext_modules.rs`
  (`Oreo/src/sim/ext_modules.rs:1287,2201`), so the extension-layer adapter
  cannot call them; R24 explicitly says fields without an exported generic API
  are deferred unless a one-time generic engine read API is approved
  (`docs/rfcs/0002-generated-read-models-and-binding-library.md:389-401`).
- A model-agnostic precedent exists internally: `RuleSet::extension_ini_state`
  already exposes a generic typed C1 state view; extending the exported read
  surface should follow that pattern rather than adding `Reader::read_foo`.

**Why not existing exported sources / not per-field.** Public `OreoPort` already
covers many families; this item is only for state not derivable through public
APIs. Adding an engine `pub fn foo()` per field would violate R24/G10 and make
engine layout the binding source. A generic view/visitor/descriptor-selected
read path can be reviewed once and reused by all adapters/tools.

**Current workaround / defer.** The deferred fields listed above (and omitted
array/string/optional slots) return explicit `Unsupported` or are absent from
models; legacy paths do not expose them generically. No per-field engine
accessor has been added.

**Consumers enabled.** Generic ReadModel completeness (G4); Mars selection
visibility/optional state; Kratos runtime/type metadata and effect lists;
config inspection UI; diagnostics/telemetry; any extension needing state that
the curated model declares but current exports omit.

**Acceptance criteria / evidence.**
1. A reviewed generic engine read view API exists with stable semantic targets/
   fields or typed views, explicit bounds/statuses, no raw pointers/memory
   layout, no per-field extension annotations in engine core and no per-feature
   host callbacks.
2. The extension-layer adapter consumes it through the generic provider;
   at least three currently deferred fields/families become honestly `Present`
   on real fixtures, while missing/invalid/gone/unsupported/overflow cases stay
   explicit. Fixtures cover both backends if the API crosses FFI.
3. Idempotent/read-only: reads do not mutate simulation, caches or RNG; hash
   before/after equal. Performance is bounded for batch use.
4. R24 review records the engine-core diff as exactly the one-time generic
   read API plus its tests; no per-field annotations/accessors are introduced.

**Size/risk; dependencies/review.** XL (roughly 10–20 engineer-days) depending
on how many view families are included; medium-high risk (engine public API,
possibly ABI). Depends on A02 for non-scalar shapes and A01 for C# delivery.
Review: engine maintainers, architecture/ABI review, adapter owner.

### GP-B02 — Stable handle for engine-indexed instances (SuperWeapon is the seed consumer)

**Capability missing.** A public stable per-instance subject handle (plus
lookup/validation and lifecycle rules) for engine-owned instances that are
currently keyed only by transient owner/type maps. The primitive name is
generic; SuperWeapon is the first concrete consumer, and other owner/type or
indexed instances could use the same pattern.

**Evidence of need.**
- `SuperWeaponInstance` has private `native_unique_id` and `generation` fields;
  their getters are `pub(crate)` (`Oreo/src/sim/superweapon/mod.rs:515-527,1027-1032`).
- Instances are held per house/type; `superweapon_views_for_owner` filters to
  active granted entries and returns views without an instance key
  (`superweapon/mod.rs:1907-1969`). There is no public handle to resolve one
  instance from a `ReadTarget.subject`.
- `extensions/readmodel/src/superweapon.rs:20-38` intentionally defers
  `type_name_hash` and `owner` for `no_public_superweapon_subject_handle`; the
  status and `source_table.rs:186-191` report all non-identity fields deferred.
  Hook 13 already carries `house`, `super_type`, `cell` and `generation`
  (`ext_native.rs:5515-5555`) but that is not a reusable instance handle.
- Save/migration sensitivity is real: an earlier SuperWeapon generation/handle
  trial changed the snapshot layout (`0x990D_9F3C` → `0xA070_B1DF` in later
  migration work) and initially failed frozen migration tests before layout
  migration was completed (`specs/script-instance-model.md:163-165,186-189`).
  Any handle/identity export must include a save/remap compatibility plan.

**Why not existing sources / not feature-specific binding.** The existing
public instance getters (`type_id`, `owner`, active/ready/suspended, charge
state) already prove the data exists; what is absent is public identity. A
`GameRoundSuperWeapon` host getter would be a feature-named API and still
would not define identity across grants/regrants/remaps. The generic solution
is an engine instance identity/resolution export reusable by ReadModel and
other indexed systems.

**Current workaround / defer.** All SuperWeapon ReadModel non-identity fields
are deferred; hook 13 can notify a launch but cannot read back the instance
honestly. SuperWeapon object-extension state is unavailable (only type-level).

**Consumers enabled.** Mars/superweapon sidebar charge/timer/targeting
readouts; Kratos or generic HUD charge displays; launch/readback correlation
for any extension; future indexed instance read models.

**Acceptance criteria / evidence.**
1. Public engine API allocates/exposes a stable opaque handle for each
   instance and resolves it back to a live instance or explicit
   Missing/Gone/Invalid status. Handle uniqueness holds for multiple owners and
   same-type grants, repeated grant/deactivate/regrant cycles, and across
   save/load/remap; generation/revocation rules are documented and tested.
2. `SuperWeaponSnapshot` resolves type name hash, owner and charge/readiness
   fields from a real handle through the adapter/port; `Unsupported` is no
   longer reported for fields with real values. Stale/gone handles never
   return a zeroed successful snapshot.
3. Hook 13/superweapon events can correlate to the same handle as the read
   model; tests prove event and readback refer to the same instance across
   regrant and restored save.
4. No invented handle encoding derived from `(house, type)` in C#/adapter;
   no layout/ABI break without migration and updated frozen fixtures. ABI is
   unchanged if only existing public getters/exports are added; any wire/ABI
   change is separately reviewed.
5. A second indexed-instance consumer or contract test demonstrates the
   identity primitive is not SuperWeapon-specific.

**Size/risk; dependencies/review.** M (roughly 3–6 engineer-days) for the
identity export + ReadModel wiring; high risk from persisted state and
remaps/generations. Depends on A01 for C# access; coordinates with A05 for
per-object state. Review: engine owner, save/migration owner, ABI/architecture
reviewer.

### GP-B03 — Owned animation lifecycle (create/attach handle, hold/detach, expiry/ended)

**Capability missing.** A generic owned-instance lifecycle primitive for
animations: create/attach returns a stable handle and typed accepted/queued
receipt; supports ownership (owner object/attachment), optional hold duration
or indefinite-until-detach, offsets/parameters, detach/cancel/query, and
lifecycle observation (ended/expired/destroyed) that correlates to the
handle. C# currently can only submit an AnimType index and cannot read back,
hold or detach what it created.

**Evidence of need.**
- `AttachAnimation`/`PlayAnimation` operations declare only a target plus
  `AnimTypeId`; receipts are generic queued-only and carry no created handle
  (`extensions/readmodel/src/operation_model/actions.rs:42-68`;
  `Generated/Operations/Actions.g.cs:705-715`). The engine Host action 1003
  calls `held::spawn_attached_anim(..., hold=false)` and writes only result `1`
  (`ext_native.rs:2694-2741`); PlayAnimation 1002 similarly returns only
  boolean result (`ext_native.rs:2647-2692`). The returned anim handle is
  discarded in both arms.
- The engine's richer `SimModule` action `AttachAnim` already supports held
  loops (`value2` frames positive/negative) and detach in module action code
  (`Oreo/src/sim/ext_modules/actions.rs:1174-1237`; `held.rs:17-27,205-244`),
  and AnimUpdate/AnimLateUpdate engine hooks exist (`ext_native.rs:5384-5390`)
  but are not generated typed callbacks (A03).
- `AnimSnapshot` can read 18 fields by subject handle (`extensions/readmodel/src/anim.rs`),
  but without the created handle the extension cannot correlate its own spawn
  or detach/expiry on owner removal. The tracer explicitly records that the
  animation handle was not independently read back (`docs/attach-effect-tracer.md:84-102`).
- Kratos-style effects need detach-on-expire/death with offsets and visual
  ownership; current C# workaround is queued default-lifetime animation only.

**Why not existing sources / not feature-specific.** The engine already
contains owned/held anim machinery and stable anim IDs; the missing piece is a
general operation/lifecycle contract that returns and observes them. An
`AttachEffectAnimation` API would be feature-named and still lack detach/ended
semantics for other consumers.

**Current workaround / defer.** Queue `AttachAnimation`/`PlayAnimation` with
AnimType index; read AnimSnapshot only if a subject handle is independently
known; rely on default lifetime; no cancel/detach/hold/offset API; unmodeled
Anim hooks via raw legacy callbacks.

**Consumers enabled.** Kratos AttachEffect owned animations/detach on expire or
owner death; Mars selection/feedback animations; any scripted visual effect
with timed cleanup; generic UI/world effect ownership.

**Acceptance criteria / evidence.**
1. Generated typed create/attach operations return a handle/receipt that
   resolves to the live anim; real muted probe observes the created handle,
   reads its expected Anim fields as Present, and correlates expiry/destroy.
2. Hold-for-frames, indefinite-until-detach, detach/cancel and offset/owner
   parameters are represented explicitly (not overloaded raw numeric values);
   invalid/expired/foreign handles yield typed Refused/Invalid/Gone, never a
   successful default. Owner death/removal/limbo cleans up as specified and
   emits the typed lifecycle callback (AnimEnded/AnimUpdate/ObjectDestroyed as
   appropriate).
3. A generic "spawn and own" path and "attach and own" path share the same
   handle/lifecycle semantics. Two consumers or contract fixtures verify
   cleanup/idempotence/no new anim after cancel.
4. Deterministic lifecycle and save/replay/twin-LAN parity are demonstrated if
   the anim is simulation-owned; local-only presentation anims state their
   non-authoritative scope explicitly. No dangling handles after save/load.
5. Engine/ABI changes are additive and reviewed; OperationModel descriptors
   regenerate C# proxies/descriptors/tests; no manual wrapper added to SDK.

**Size/risk; dependencies/review.** L (roughly 5–8 engineer-days), high risk:
effect/held-anim ownership, timing, event ordering and save state. Depends on
A03 typed Anim/lifecycle hooks, A01 for C# provider, and B02 for generic handle
pattern; review engine anim/effect owner + protocol/ABI reviewer.

### GP-B04 — Local selection read/observe and engine-authorized local select/retain/cancel

**Capability missing.** A generic local-selection model for managed
extensions: enumerate the local player's selected objects in stock order,
observe changes without polling/diffing, and submit engine-authorized local
select/retain/cancel operations for allowed own objects. It is local/
presentation-session state, not a per-field read property and not a free write
to selection bytes.

**Evidence of need.**
- Selection is player-side local state, not part of deterministic simulation
  (`Oreo/src/sim/selection.rs:1-17`). The ordered selection ledger lives in the
  app input state; `selected_stable_ids_in_order` and
  `queue_selection_snapshot_command` are `pub(crate)` (`app/input/dispatch/selection.rs:97-125,167-184,699-730`).
  The WASM UI-module runtime receives the `selected` slice and emits
  `SELECTION_CHANGED` client events (`app/ui_modules/mod.rs:444-471,883`;
  `app/ui_modules/local.rs:481-490`), but the C# extension path has no
  equivalent selection feed.
- `Simulation` exposes only eligibility helpers (`object_is_selectable`,
  `can_select_object`, `world_commands/selection.rs:232-304`); the snapshot
  application is `pub(super)` (`selection.rs:191-226`) and invoked through local
  world-command plumbing. There is no public selection command in the Host
  action/hook surface and no generated selection read model.
- Current Mars pure-core evidence only proves a pure intent function
  `SelectDeselectHandles` produced IDs; no engine selection was read or
  changed (`docs/ROADMAP.md:440-446`).

**Why not existing sources / not feature-specific.** Selection data exists in
the app and entity bits, but reading it would require private app access or
diffing raw entity state; writing it would bypass stock admission/voice/timer
policy. Hard-coding a Mars selection feed/hook would not serve other UI
features or preserve stock behavior.

**Current workaround / defer.** Extensions can read entity ownership/type/
selectable metadata (some via read model) and implement pure filtering, but they
cannot read the live local selection or change it; no callback signals change.

**Consumers enabled.** Mars UnitFilterBar/SelectionHighlight/BatchBoarding and
any generic selection HUD, context menu, control-group UI, or drag-select
overlay; shared by multiple extensions on one client.

**Acceptance criteria / evidence.**
1. Generated read model/handle or query returns the local player's selected
   objects in stock order, with explicit viewer/observer/replay scope and
   Missing/empty semantics; no other house's selection is exposed; hidden or
   invalid IDs never leak.
2. A generated/typed local event fires on selection change (click, box select,
   control group, script/ability select/deselect), with ordering/coalescing
   defined; C# receives it without polling/diffing and without an SDK patch.
3. Typed engine operations select/retain/cancel chosen own objects through the
   stock admission/Select/Deselect path, returning explicit accepted/refused
   results; foreign/out-of-scope/unselectable targets are refused. Stock
   selection voice/timer/feedback behavior is preserved or documented.
4. Operations never affect other clients/peers or authoritative simulation
   hash; per-client isolation, observer/replay behavior, pause/menu/chat
   cancellation and clean unload are tested on a real muted client (both
   backends if applicable).
5. A second generic consumer/test proves selection is reusable (not a Mars-only
   callback); no feature-named host API is introduced.

**Size/risk; dependencies/review.** L (roughly 5–8 engineer-days), high risk:
app input/UI ownership, event timing, multiplayer/observer scope and selection
side effects. Depends on A03/EventModel for typed local events, A01 for
C# delivery; coordinates with B06 for highlighting. Review: app/input + engine
UI owner, ABI/host runtime reviewer, multiplayer semantics reviewer.

### GP-B05 — Local asset resolution and drawing primitives

**Capability missing.** A generic local presentation capability for extensions
to resolve/load official game art through an engine-owned cache/provider (e.g.
cameo/PCX/SHP/texture resources) and draw it with declarative local primitives
(solid/tinted rectangles, textures/sprites/bitmaps, text; layers/clip/state
styling, optional nine-slice) with redraw/lifecycle and explicit missing-asset
fallback. Extensions must not parse retail files/private archives themselves.

**Evidence of need.**
- The C# VUI1 bridge/overlay currently supports only Panel/Dialog/Text/Button
  nodes with host solid theme and BitFont; `ExtUiHost::gui_kind` rejects every
  other valid kind as unsupported (`Oreo/src/app/ext_ui/host.rs:1445-1455`;
  `docs/ROADMAP.md:429-446`). C# `UiDrawList` has Rect/Text/Sprite records and a
  software PPM renderer explicitly for preview/tests only
  (`extensions/src/Oreo.Extensions.Sdk/UiFramework.cs:26-41,104-143`;
  `UiSoftwareRenderer.cs:1-12`).
- Mars UnitFilterBar needs real cameo images/layout/rendering; current proof
  only computed grouping/layout/cache/pure selection intent from opaque
  adapter-supplied keys and did not draw cameos/assets (`docs/rfc0002-overnight-status.md:105-113`).
- The engine/WASM UI-module runtime has richer decoration/atlas paths, but the
  C# overlay path does not expose them as a general public primitive. R26
  expects a reusable general primitive, not a UnitFilterBar-named draw API.

**Why not existing sources / not feature-specific.** Asset names in metadata
are not a renderer; the software draw list cannot display in the real client.
A general resolver/draw API benefits every rendered extension UI and avoids
each mod reading asset files or adding a feature-specific overlay command.

**Current workaround / defer.** C# overlay shows simple themed controls/text
only; Mars rendered UI is unwired/not proven; cameo names can be read as
opaque metadata but not loaded/drawn by C#; missing assets have no general
resolution status.

**Consumers enabled.** Mars UnitFilterBar rendered cells and any icon/cameo
grid; generic extension HUD/panels with images; Kratos visual overlays;
future pickers/tooltips/overlays; multiple extensions can compose on shared
layers.

**Acceptance criteria / evidence.**
1. Official cache-backed resolver returns typed asset handle/data or explicit
   Missing/Empty/Unsupported status for agreed art families, with no raw
   parsing of retail archives by pack code and defined cache/refcount/teardown.
2. General draw primitives support solid/tinted rect, textured/sprite image
   and text with explicit coordinates/layer/clip/alpha/tint/state; missing
   assets render a deterministic fallback and expose status; C# submits
   declaratively, host owns GPU/renderer work.
3. A real rendered Mars UnitFilterBar (or a generic two-consumer sample using
   the same primitive) produces pixel/trace evidence of cameo-backed cells,
   hover/press state and missing-asset fallback; no retail assets are
   redistributed. Unload/pause/menu/teardown releases resources and leaves
   stock UI untouched.
4. Drawn output is local-only (no simulation/hash/save changes), bounded in
   memory/frame cost, and works in NativeAOT and CoreCLR packs if both are
   supported.
5. Any new VUI1/wire op or renderer ABI is additive, versioned, guarded and
   reviewed; feature-specific control kinds are not required.

**Size/risk; dependencies/review.** L–XL (roughly 8–15 engineer-days), high
risk: asset/cache ownership, GPU/renderer integration, text/font/image formats,
wire protocol and real pixel verification. Depends on A02 for string metadata;
possibly B06 for HUD/world blend stages but draw list can stage separately.
Review: renderer/UI/asset-cache owners + ABI/protocol reviewer. Stage as
"asset resolve+draw one primitive" and "richer styling" slices.

### GP-B06 — Per-object local presentation contribution (brightness/tint) and redraw request

**Capability missing.** Read-only per-object render-state observation plus a
declared, local-only per-object presentation contribution hook (brightness/tint/
color/intensity at defined world draw stages) and a bounded redraw request.
Extensions compute curves/suppression; the engine applies local contributions to
this viewer's draw without writing authoritative simulation fields, permanent
lighting or caches.

**Evidence of need.**
- Mars SelectionHighlight needs selection observation (B04) plus per-object
  brightness pulse/redraw; current pure-core proof does not read or affect
  engine rendering, local owner or brightness (`docs/rfc0002-overnight-status.md:105-113,129-133`;
  `docs/ROADMAP.md:440-446`).
- The C# `Modify` operation can queue traffic through `ModifierStore` stats
  including `TintColor`/`TintIntensity`, but that is deterministic simulation
  state with expiry/group/caps, not a local per-viewer presentation pulse
  (`Oreo/src/sim/ext_modules/modifiers.rs:93-98,184-200`; `extensions/readmodel/src/operation_model/actions.rs:177-198`).
- The engine already has a client-local hook mechanism for WASM client modules:
  `LocalLook` with `tint`, `hidden`, `model_frame` is published from UI
  `Decoration` nodes and applied in presentation lighting/drawing
  (`app/presentation/frame.rs:81-125`; `app/ui_modules/mod.rs:888-940`;
  `app/presentation/lighting.rs:631-661`). That path is not exposed to C#
  extensions, and a general contribution/readback contract is still needed if
  multiple features/curves compose or if stages beyond static per-node tint are
  required. Additive existing `local_look`/`LocalLook` should be evaluated as
  an implementation route rather than building a parallel renderer.
- Current workaround: simulation `Modify(Tint...)` or no visual feedback; both
  are wrong for local pulse/selection highlight (sim state/hash or absent).

**Why not existing sources / not feature-specific.** Reading sim fields is not
enough for local viewer-only brightness; using a simulation modifier would
replicate/persist presentation and can diverge from stock visuals. A Mars-named
brightness host function would not serve other highlights/effects.

**Consumers enabled.** Mars SelectionHighlight and hover/ping highlights;
Kratos-style local tint/visual feedback on attached effects; generic selection/
damage/ability previews; any extension needing local-only per-object emphasis.

**Acceptance criteria / evidence.**
1. A generated/typed read view exposes the declared read-only per-object render
   state required by consumers (visibility/cloak/disguise/shield/curtain or
   documented equivalents) with statuses; no private memory access. Selection
   state comes from B04, not duplicated here.
2. An extension can register a local-only brightness/tint contribution for a
   stable subject handle with per-frame intensity/color; declared stage order
   relative to stock tint/shield/curtain/lighting is documented and observable;
   contributions compose deterministically per extension order and are cleared
   on unload/epoch/subject gone.
3. Pixel or equivalent render-output evidence on a real muted client shows the
   pulse/highlight applied to the correct object only for the local viewer;
   stock art/other objects/screenshots unaffected; missing/invisible/cloaked
   cases defined. No permanent lighting/cache or simulation state is written;
   state hash and save replay are unchanged while two peers with different local
   contributions remain synced in a twin LAN/replay check.
4. Redraw requests are coalesced/bounded; a still-frame match updates when the
   contribution changes and stops when inactive (no continuous redraw leak);
   clean teardown releases hooks.
5. Reuse of existing `LocalLook`/presentation stages is documented; any new
   engine hook/ABI is separately reviewed and general, with at least a second
   generic consumer/test beyond selection highlight.

**Size/risk; dependencies/review.** L (roughly 5–8 engineer-days), high risk:
render stage ownership, composition order, pixel parity and local/sim isolation.
Depends on B04 for selection observation; A01/A03 for read/event plumbing;
possible reuse of existing `LocalLook`. Review: presentation/render owner,
engine UI/client-module owner, ABI reviewer.

### GP-B07 — Raw local pointer/keyboard gesture stream with capture/cancel semantics

**Capability missing.** A generic raw local input-gesture primitive: ordered
press/move/release/cancel (and button/modifier/wheel) events with documented
coordinate space, capture and consume/cancel semantics, and fallback of
unconsumed input to stock behavior. Extensions own long-press thresholds, drag
rectangles, previews and cancellation. It must also cover keyboard gestures
beyond four focus keys if a consumer needs them.

**Evidence of need.**
- C# `UiHost`/`UiBridge` expose only node-targeted hover/click/focus; the
  bridge dispatch ignores other event kinds (`UiBridge.cs:213-261`;
  `UiBridgeProtocol.cs:150-168`). No pointer move stream beyond hover, no
  right/middle buttons, modifiers, wheel, capture or cancel callbacks.
- Engine extension-overlay routing currently accepts only left-button edges
  and four named keys Tab/Shift+Tab/Enter/Escape; right/middle/wheel return
  false (`Oreo/src/app/ext_ui/mod.rs:218-260,262-276`). Chat edit/pause
  cancellation exists for the overlay, but that is node-overlay policy, not a
  general capture stream.
- Mars BatchBoarding needs a long-press→drag-rectangle gesture before
  submitting commands; current pure-core proof only exercised a pure
  select/deselect intent (`docs/ROADMAP.md:429-446`).

**Why not existing sources / not feature-specific.** Existing `UiHost` events
are node-bound click/hover abstractions and stock input owns map clicks/drag
band-box; an extension cannot observe or intercept the raw map gesture without
changing input dispatch or stealing input incorrectly. A feature-specific
boarding gesture hook would leave generic drag overlays/context menus without a
primitive.

**Current workaround / defer.** Simple VUI1 buttons only (hover/click/focus,
left mouse, Tab/Enter/Escape); map drag selection remains stock-only; Mars
BatchBoarding input unwired.

**Consumers enabled.** Mars BatchBoarding drag selection/range gesture; generic
drag-select/hover preview, context menus, map overlays, radial/long-press
actions, keyboard-driven extension panels.

**Acceptance criteria / evidence.**
1. Extensions can register a typed local gesture observer/handler that receives
   ordered pointer events (at minimum left/right/middle press/release, move,
   wheel, modifiers, coordinates in a documented map/screen space) and declared
   keyboard events beyond four keys; capture begins/ends with explicit calls or
   typed state, and cancel is guaranteed on focus loss/window blur/pause/menu/
   chat edit/scenario transition/extension disable.
2. Consume semantics are explicit: consumed events suppress the corresponding
   stock action only for the consumed gesture; non-consumed events pass through
   unchanged with original ordering. Tests cover stock click, drag band-box,
   right-click order, hotkeys, chat priority, modal/pause/replay/observer.
3. Real muted OS-input test on both mouse and keyboard drives a C# gesture
   (long-press threshold + drag rectangle + cancel) and proves no stock state
   change while captured and normal stock behavior after release/cancel.
4. Local gesture/overlay state is client-only (no sim hash/save/replication);
   multiple registered handlers have deterministic priority/veto rules; clean
   teardown releases capture.
5. ABI/protocol additions are additive/versioned/guarded; no arbitrary private
   engine windows/input-state access by mod code. Reuse existing input dispatch
   where possible; do not bolt a feature-specific event into `ext_ui`.

**Size/risk; dependencies/review.** L (roughly 5–8 engineer-days), high risk:
input precedence, capture/cancel lifecycle, real OS/focus behavior across
match states. Depends on B08 for connected command submission; coordinates with
B04 selection and B05 local overlay drawing. Review: input/UI owner, host
runtime/ABI reviewer, real-input verifier.

### GP-B08 — Generic authoritative replicated player-command channel

**Capability missing.** A general engine-owned replicated gameplay command
channel that generated `ReplicatedPlayerCommand` operations can use. Each
command is declared in the OperationModel with typed parameters/ranges/schema;
the engine supplies/registers a handwritten generic handler and policy for
issuer/authority/ownership, ordering/sequence, dedupe, caps/backpressure,
native command-record encoding, OutList→CommandExchange/sequenced transport→
DoList, receipts, save/replay/checksum and fail-closed validation. Generation
supplies C# proxy/request/receipt/descriptor/guards; it does not implement
authority or replication.

**Evidence of need.**
- The only whitelisted replicated action is D21 `GrantCredits`: fixed opcode
  `0x37`, fixed 24-byte body, action 1/schema 1/amount 1..=500, cumulative cap
  1000 per owner, one namespace `OreoPack.UiGrantDemo`; the whole compiled
  whitelist is one static `GAMEPLAY_ACTIONS` row (`Oreo/src/sim/ext_commands.rs:1-23,34-89`).
  The design comment says arbitrary pack-registered handlers/optional ABI
  belong to a future gate; the Host command table advertises only
  `GrantCredits` submission (`ext_native.rs:1918-1932,2199-2215,2414-2418`).
- `ReplicatedCommandProxy` has exactly one operation (`GrantCredits`); its
  bridge forwards to the legacy D21 callback (`HostReplicatedCommandBridge.cs:8-19,39-83`).
  D21 itself remains PARTIAL; there is no mechanism for declaring a second
  command, encoding arbitrary typed fields, registering its handler, or
  observing executed/refused terminal receipts. Mars BatchBoarding is explicitly
  a future consumer of this missing generic channel (`docs/ROADMAP.md:497-505`).
- A generic replicated command is inherently security-sensitive: any pack-
  authored handler/allowlist can affect simulation. The current single-action
  whitelist is intentionally conservative; loosening it needs explicit policy/
  user approval, not an implicit side effect of an extension feature.

**Why not existing sources / not feature-specific.** The engine has a working
single-command pipeline and D21 proves mechanics, but its ABI/body/policy are
hard-coded for credits. Adding a `BatchBoardingCommand` host function/action id
would repeat the exact per-feature coupling RFC 0002 rejects. `Modify`/local
actions are not replicated player commands (they are local deferred actions).

**Current workaround / defer.** `GrantCredits` only; any board/enter-transport
extension UI can compute intent/allocations but cannot submit an authoritative
replicated result. Future BatchBoarding is named only as a pressure test; do not
add feature-named submit methods.

**Consumers enabled.** Mars BatchBoarding and any extension-originated
authoritative player action (enter/board transport, ability/order requests,
future replicated UI commands); shared by multiple extensions/modules.

**Acceptance criteria / evidence.**
1. OperationModel can declare multiple `ReplicatedPlayerCommand` operations
   with typed fields, schema/version, target/authority/issuer/ordering/dedupe/
   cap/backpressure and receipt semantics; generator emits C# proxies/requests/
   receipts/descriptors/tests/docs without manual C# wrappers or raw packing.
2. The engine command layer accepts a registered command declaration/policy
   through a reviewed general mechanism (not editing a static per-feature
   whitelist or adding a new native opcode per command). The handwritten
   handler/admission/replication code is reusable and keeps its authority/
   ownership checks. A second real command beyond GrantCredits (for example a
   transport-enter/boarding command as pressure test, named generically in the
   model) runs end-to-end.
3. Receipts distinguish tentative Accepted/queued from terminal Executed/
   Refused and pending/expiry; actual state is observed via authoritative
   readback, never optimistic local writes. Wrong issuer/owner, forged/
   unsupported schema, duplicate sequence, replay, over-cap/backpressure,
   malformed body and missing-handler cases fail closed with typed statuses.
4. Twin muted LAN or equivalent transport proof shows both peers converge on
   the same authoritative state, with checksum/state hash, save/load and replay
   covering dedupe/cap/ordering state. CoreCLR/NativeAOT parity where supported.
5. One command's failure/registration does not change GrantCredits or other
   commands; mixed-version/absent-handler behavior is explicit. Security review
   and ADR/user policy decision recorded before enabling arbitrary pack
   commands; no silent fallback that trusts pack-supplied authority.
6. No feature-named host command table or SDK submit method is added; generated
   proxy only.

**Size/risk; dependencies/review.** XL (roughly 15–30+ engineer-days), very
high risk: network protocol, determinism, save/replay, cap/dedupe policy and
security. Depends on A03 operation runtime + OperationModel declaration
mechanics; coordinates with A01 for readback and B07/B05 for UI input paths.
Review: engine network/command owners, security/architecture ADR, ABI reviewer,
and explicit user approval for policy expansion. Genuinely not a safe
"finish tonight by adding another action" slice.

### GP-B09 — Managed deterministic simulation-module runtime (phases, generic contribution stages, events, persistent state)

**Capability missing.** A reusable managed-extension runtime for deterministic
simulation modules: declared update phases/safe points, generic calculation
stages where extensions contribute values/flags under deterministic ordering,
typed simulation events (damage/fire/kill/spawn/transport/timers), and
persistent module/per-object state included in hashes/save/replay. C# today can
run object extensions and queue a fixed set of local deferred actions plus
hooks, but cannot author a first-class deterministic simulation module or add a
new contribution stage without engine changes.

**Evidence of need.**
- RFC 0001 §4 S and Acceptance A require generic module lifecycle, persistent
  state in hash/serialization/replay, deterministic event fan-in and generic
  contribution/interception stages beyond fixed effects; fail condition is an
  AttachEffect-named engine hook per effect kind (`docs/rfcs/0001-generic-extension-bindings.md:217-255`).
- The engine already implements a rich WASM `SimModule`/`ExtModules` runtime:
  `ModifierStore` with a fixed stat set (Firepower/Armor/Speed/ROF/WeaponRange/
  Crit/Unkillable/Cloak/ROF turn/Tint/etc.), held animations, conversions,
  module events and state (`Oreo/src/sim/ext_modules/modifiers.rs:1-135`;
  `held.rs:1-48`; `ext_modules.rs`). The C# generated operation model exposes
  only fixed `Modify` stats plus 16 local actions and hooks; it is not a
  general plug-in module runtime. Adding a new calculation stage today would
  require engine code changes (and must not become an AttachEffect-named hook).
- Current scoped AttachEffect proof uses the existing fixed firepower modifier,
  typed damage/hook path, object extension state and default-lifetime anim;
  it is sufficient for a scoped G5 pressure test, not for arbitrary Kratos
  variants or arbitrary simulation modules. Therefore G12 should **not** treat
  full Kratos or arbitrary new mechanics as required; this item records the
  general capability for future coverage.

**Why not existing sources / not feature-specific.** Object extensions and
local actions/hooks are not a simulation module framework; WASM module runtime
exists but is not the C# extension contract. A generic managed runtime must
declare phases/stages/events once and let all effects/modules use them; the
alternative (adding one engine hook or stat per desired effect) is exactly the
per-feature platform change R26 forbids.

**Current workaround / defer.** Compose features from object extension state +
existing generated hooks + fixed `Modify` stats + local actions where possible;
do not claim new arbitrary stages; scoped AttachEffect/consumer evidence is
enough for present G5/G12 review. Full variants and generic runtime are future
work.

**Consumers enabled.** Full Kratos-style AttachEffect variants needing new
contribution stages; arbitrary deterministic gameplay/extension modules;
generic timed effects, auras, modifier stacks, per-object state machines; any
feature needing engine-phase callbacks beyond existing hooks/actions.

**Acceptance criteria / evidence.**
1. Reviewed architecture/API declares deterministic managed module phases,
   safe-point/reentrancy rules, generic contribution stages (at least two new
   stages beyond existing fixed `Modify` semantics or a generic stage
   registration facility) and simulation event fan-in; generated typed
   callbacks/requests/state, no handwritten per-effect hook.
2. Per-module and per-object persistent state participates in deterministic
   state hash, save/load, replay and LAN; identity survives remap/epoch as
   specified. Malformed/unsupported module state fails closed and transaction-
   ally rolls back.
3. NativeAOT/CoreCLR/LAN/replay produce identical state hashes for fixtures
   exercising at least two module consumers; deterministic ordering and
   bounded budgets/backpressure are tested; no callbacks in unsafe parallel
   phases unless explicitly ordered.
4. Performance overhead is measured against no-extension and simple-extension
   baselines; no unbounded allocation/tick cost.
5. It is clearly recorded whether this is required for the current P0/G12
   (it is not); full Kratos/arbitrary module parity is not used to hold G12
   open. Delivery should reuse existing `SimModule` infrastructure where
   possible rather than fork a second runtime.

**Size/risk; dependencies/review.** XL (roughly 20–40+ engineer-days), very
high risk: deterministic runtime, save/remap, performance, large ABI/surface.
Depends on architecture/RFC approval and probably a dedicated iteration; not a
slice to hand-add in a feature PR. Review: engine simulation/network owners,
architecture/RFC review, performance/verifier, ABI review.

---

## 6. Class C — explicitly NOT exit criteria per R26/G12

These are real product/follow-up outcomes, but they MUST NOT displace G2–G12
or justify feature-named primitives. They may remain open while the RFC is
reviewed against the general backlog.

| ID | Non-exit item | Why not required / correct tracking |
|---|---|---|
| **GP-C01** | Full Mars UI product delivery: rendered/click-driven UnitFilterBar, full SelectionHighlight pulse, GroupAs merging, real cameo assets/draw, real local-player ownership/viewport binding, all Mars variants | R26/G12: Mars is a pressure test; full Mars feature parity is follow-up product work (`docs/rfcs/0002-generated-read-models-and-binding-library.md:656-665,748-753`; `docs/ROADMAP.md:40-67,497-505`). Scoped generated-binding evidence already exists; remaining gaps are B04–B08 primitives/product UI. |
| **GP-C02** | Mars BatchBoarding full product proof (rendered drag/range UX, final allocation UI, twin-LAN/save/replay product run) | Future consumer/pressure test for generic replicated commands, not a hand-added submit API reason (`docs/rfcs/0002...:669-671`). Record B04/B05/B07/B08; do not add `BatchBoarding` host methods to "finish" it. |
| **GP-C03** | Full Kratos AttachEffect: all variants/effect kinds, every stacking/timing/visual variant, all full-sample LAN/save/replay/CoreCLR matrices | RFC 0001 product vision; R26/G12 explicitly excludes full Kratos AttachEffect as exit criterion. Current scoped typed/generated proof suffices as pressure-test evidence; remaining generic runtime gaps are B03/B06/B09 (and A03 typed events). |
| **GP-C04** | preview.3 / NuGet publishing / nuget.org feed, history rewrite, packaging release decisions | Follow-up release/product work; requires explicit user credentials/approval; not a stop condition for P0 (`docs/rfc0002-overnight-status.md:129-139`; R26/G12). Do not hold G2–G12 hostage to release packaging. |
| **GP-C05** | Per-mod generated typed config classes in platform Bindings, or adding mod keys to ReadModel `config.rs` | R26: mod-specific config keys/schemas live in extension pack code; SDK supplies only generic typed config/state frameworks. Pack-local schema declarations are correct. A pack-assembly generator is optional generic tooling (A04), not a platform class/key per mod. |
| **GP-C06** | Exhaustive mirror of all private engine fields, pointers, struct layouts, internal methods, or every possible operation as public API | Explicit RFC non-goals: curated, versioned semantic model only; engine internals may refactor (`docs/rfcs/0002...:106-119,232-237,389-401`). Missing data requires a reusable provider/general primitive, never a raw layout/memory mirror. |

Also not exit criteria: perfecting every legacy sample demo or re-validating every
historical sample variant; only the documented parity/gate evidence counts.
However, existing required checks (freeze, generator `--check`, layout/freeze,
real host probes supporting claimed coverage, D21 real T1–T4 for G6) are not
"product work" and must not be waived merely because samples are not exit
criteria.

---

## 7. Dependency/order and what would actually close G12

Suggested order, with disjoint ownership where possible:

1. **Publish this backlog and freeze the classification.** Do not add new
   manual reads/verbs/ids/callbacks in the meantime. User-owned doc edits stay
   intact; lead decides whether/when to commit them as docs baseline.
2. **GP-A01 + GP-A02 (provider + schema):** one owner/architecture decision on
   provider transport; implement cross-language provider + batch API, then value
   shapes with fixtures. These directly remove the "new field/family needs
   handwritten port switch" violation and make snapshots truthful.
3. **GP-A03 (operations/hooks/setters/query/D21):** OPS owns EventModel
   expansion over existing raw ABI, generated setter operations, real
   `CanEnter` bridge and real D21 validation. Can run in parallel with A01/A02
   because it mostly touches Operation/EventModel, generator Operation outputs
   and hook bridge; coordinate generator file merges/serialization.
4. **GP-A04 (C1 breadth/epoch/config-section/WASM+fixture):** CFG runs parallel
   within SDK config/generator/verification scope; no engine gameplay change
   needed, optional export already exists for epoch. A pack-local schema
   generator can be a small independent slice; do not wait for it to close C1
   if pack-owned schemas already meet R26.
5. **GP-A06 split/retirement** after A01/A03 establish replacement paths;
   mechanical slices with parity tests. Run WASM/new-target fixture alongside
   A04.
6. **GP-A05 state edges/diagnostics** as follow-up state hardening; only shapes
   actually needed by covered consumers. SuperWeapon per-object state waits on
   B02.
7. **B items are separate engine/API reviews.** Highest leverage for current
   pressure tests: B01 + B02 (read coverage/identity), B03 (anim ownership),
   B04 + B05 + B06 + B07 (Mars UI/presentation/input), B08 (generic replicated
   commands), B09 (future managed simulation runtime). Deliver one reviewed
   primitive with a second-consumer contract test; then extend the ReadModel/
   OperationModel by declaration+regenerate and rerun the consumer, without
   ever naming the host API after the sample feature.

**What "G12 passes" should mean in review:** zero platform changes for a new
feature assembled from covered semantics/operations/hooks/config/state and
delivered general primitives; fixture field/operation and at least one
consumer can prove declaration+regenerate; every uncovered capability needed
for full sample features is in this backlog as a reusable general primitive,
not silently added as a named binding. It does **not** mean full Mars/Kratos
or preview.3.

---

## 8. Review questions / decisions needed

1. **Provider transport (A01):** Should C# invoke the extension-layer Rust read
   provider through a new generic optional host callback/table, or should the
   native host expose a generic batch/view callback that both Rust and C# use?
   Need additive ABI/versioning plan and measured call counts; preserve single
   provider lifecycle semantics. Owner: ARCH + bridge/platform.
2. **Value representation (A02):** owned copies vs host-owned views for
   strings/lists, maximum lengths, per-element status, and schema versioning.
   Owner: generator + ABI reviewer.
3. **Covered surface declaration for this P0:** Confirm in writing that B01–B09
   are recorded but not all required to close G12, and that any feature needing
   an undelivered B primitive stays outside covered-surface claims instead of
   triggering a feature-named host API. Owner: lead.
4. **Generic replicated command policy (B08):** security/authority model for
   allowing more than GrantCredits, pack registration vs compile-time allowlist,
   and required user/ADR approval. Do not implement arbitrary replicated
   handlers as an incidental feature patch.
5. **C1 ownership (A04):** Confirm pack-local schema declarations are the
   target under R26; decide whether a pack-assembly generator is optional
   tooling or required by Mars H1, and choose epoch cache policy (live read vs
   holder generation).
6. **State format evolution (A05):** additive shapes vs whole-type schema bump
   policy; SuperWeapon per-object state depends on B02.
7. **WASM/fixture verification ownership (A04/A06):** who installs/builds the
   wasm target tooling and authors the frozen new-target fixture; record
   environment limits honestly if not runnable.
8. **D21 real evidence (A03):** schedule real T1–T4 debug/release run with the
   generated-proxy path; fake-host parity alone does not close G6 evidence.

---

## 9. Evidence index (selected)

| Claim | Source |
|---|---|
| RFC R26/G12 success measure and non-exit of full samples | `docs/rfcs/0002-generated-read-models-and-binding-library.md:420-448,656-665,739-753,760-792`; `docs/ROADMAP.md:40-67,497-505` |
| R14–R25 operation/read rules | `docs/rfcs/0002-generated-read-models-and-binding-library.md:284-419` |
| C# port Unsupported families / per-field reads | `extensions/src/Oreo.Extensions.Sdk/HostReadModelBridge.cs:108-270,312-332` |
| C# generated single-fill runtime & per-property ReadState | `extensions/src/Oreo.Extensions.Bindings/Generated/ReadModelProvider.g.cs:10-23,405-449`; `Generated/techno/Techno.g.cs:42-147` |
| Real Rust provider scope/not in CI | `extensions/readmodel-oreo/Cargo.toml`; `extensions/readmodel-oreo/README.md:16-33,67-72`; `docs/readmodel-migration-matrix.md:285-290` |
| ReadModel scalar schema / roster special case | `tools/readmodel_gen/readmodel_gen.py:54-68,214,1268-1287,1841-1852`; `extensions/readmodel/src/warhead.rs:8-13`; `weapon.rs:8-11`; `object_type.rs:4-6`; `anim.rs:8-10`; `projectile.rs:5-14`; `config.rs` |
| SuperWeapon handle deferral/private identity | `extensions/readmodel/src/superweapon.rs:1-38`; `Oreo/src/sim/superweapon/mod.rs:515-527,1027-1032,1907-1969`; `specs/script-instance-model.md:163-165,186-189` |
| Animation action result discards handle / held anim capability | `Oreo/src/sim/ext_native.rs:2647-2741`; `Oreo/src/sim/ext_modules/held.rs:17-27,205-244`; `Oreo/src/sim/ext_modules/actions.rs:1174-1237`; `docs/attach-effect-tracer.md:84-102` |
| Selection is local/app-owned, C# missing feed | `Oreo/src/sim/selection.rs:1-17`; `Oreo/src/app/input/dispatch/selection.rs:97-125,167-184,699-730`; `Oreo/src/app/ui_modules/mod.rs:444-471,883`; `Oreo/src/app/ui_modules/local.rs:481-490`; `docs/rfc0002-overnight-status.md:105-113` |
| C# overlay limited to Panel/Dialog/Text/Button; software preview only | `Oreo/src/app/ext_ui/host.rs:1445-1455`; `extensions/src/Oreo.Extensions.Sdk/UiFramework.cs:26-41,104-143`; `UiSoftwareRenderer.cs:1-12` |
| C# pointer/keys limited; raw gestures missing | `extensions/src/Oreo.Extensions.Sdk/UiBridge.cs:213-261`; `UiBridgeProtocol.cs:150-168`; `Oreo/src/app/ext_ui/mod.rs:218-276` |
| Existing LocalLook vs sim ModifierStore tint | `Oreo/src/app/presentation/frame.rs:81-125`; `Oreo/src/app/ui_modules/mod.rs:888-940`; `Oreo/src/app/presentation/lighting.rs:631-661`; `Oreo/src/sim/ext_modules/modifiers.rs:93-98,184-200` |
| Only GrantCredits replicated action; fixed 24B/caps/namespace | `Oreo/src/sim/ext_commands.rs:1-23,34-89,517-521`; `Oreo/src/sim/ext_native.rs:1918-1932,2199-2215,2414-2418`; `extensions/src/Oreo.Extensions.Sdk/HostReplicatedCommandBridge.cs:8-19,39-83` |
| Existing hooks/layout vs 5 modeled | `specs/abi/native-abi.v1.json:87-207`; `Oreo/src/sim/ext_native.rs:5261-5620,5740-5777`; `specs/hook-callsite-mapping.md:80-120`; `extensions/src/Oreo.Extensions.Sdk/Component.cs:43-93` |
| Six handwritten setters existing Host Set mechanism | `extensions/src/Oreo.Extensions.Sdk/TypedApi.cs:328-329,367-395,700-765,1407-1410`; `Component.cs:433-437`; `Oreo/src/sim/ext_native.rs:3096-3194` |
| CanEnter generated but no real host | `extensions/src/Oreo.Extensions.Bindings/Generated/Operations/Queries.g.cs:28-70`; grep finds only `FakeReadQueryHost` in `ReadModelContractStubs.g.cs:2208`; `docs/readmodel-migration-matrix.md:119` |
| C1 current types & lifecycle gap | `extensions/src/Oreo.Extensions.Sdk/FeatureIni.cs:1-7,57-66,264-330,520-538,606-635`; `Oreo/src/rules/extension_ini.rs:34-37,160`; `artifacts/round86/swarm-cfg/DESIGN.md:30-74,538-565,642-685` |
| State codec shape limits / component skip | `extensions/src/Oreo.Extensions.Generators/ObjectExtensionGenerator.cs:225-253`; `extensions/src/Oreo.Extensions.Sdk/Attributes.cs:13-16,110-125`; `artifacts/round86/swarm-cfg/DESIGN.md:538-565` |
| Host monolith / R11 split requirement | `Oreo/src/sim/ext_native.rs` (593,007 bytes / 13,454 lines at inspection); `docs/rfcs/0002-generated-read-models-and-binding-library.md:271-274`; `docs/ROADMAP.md:491-505` |
| Existing scoped consumer proofs/limits | `docs/rfc0002-overnight-status.md:92-113,129-139`; `docs/ROADMAP.md:397-479`; `docs/attach-effect-tracer.md:42-102` |

*End of draft.*

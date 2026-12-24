# RFC 0002 — Generated read models, operation bindings and dedicated binding library

- **Status:** Accepted — mandatory architecture direction (2026-12-23).
  Supersedes further point-by-point expansion of read-only bindings and
  hand-written public operation/method wrappers.
- **Supersedes/constrains:** the read-only and public operation-binding
  portions of
  [RFC 0001](0001-generic-extension-bindings.md) and the current Slice 1
  checklist in [ROADMAP.md](../ROADMAP.md).
- **Related:** preview `0.1.0-preview.2`, `Oreo.Extensions.Sdk`,
  `Oreo.Extensions.Sdk.Raw`, `Oreo/target debug/release` validation harness,
  Mars UI suite and Kratos-style `AttachEffect` consumer feedback.
- **Non-goal:** exposing raw Rust memory layouts, raw pointers, vtables or
  every private engine field (YRpp-style manual mirroring).

## 1. Decision

The read-only **and operation/method** extension surface MUST become one
generated binding chain. There are two canonical semantic models (plus the
event/hook signatures they carry):

```text
engine internals (Rust, unstable)
        │  handwritten engine adapter / provider / effect implementation
        ▼
Rust ReadModel contract modules        Rust Operation/EventModel modules
(stable semantic snapshots)           (actions/commands/queries/hooks/decisions)
        └───────────────┬───────────────────────┘
                        │ generator (one model → many outputs)
        ├── C# binding library `Oreo.Extensions.Bindings` (generated only)
        ├── generated typed operation/event proxies (methods/request/result/receipt)
        ├── ABI IDs / wire interop / Rust decode-validate-dispatch descriptors / layout assertions
        ├── generated contract/fake-host tests and API documentation tables
        ▼
handwritten thin semantic SDK (`Oreo.Extensions.Sdk`: ergonomics, business
convenience, diagnostics) → mod extensions
```

The public binding library is a first-class, separately named project/assembly.
It is generated from the Rust ReadModel and OperationModel; it is not a folder
of hand-written `TypedApi.cs` accessors/verbs or a single giant `Abi.g.cs` /
`ext_native.rs`.

## 2. Why this RFC is mandatory

The `0.1.0-preview.2` read-only slices proved demand and mechanics, but also
exposed the wrong growth model. Adding 12 `Techno` properties, four type
numbers, 13 metadata string keys and a 128-slot passenger roster required
manual edits in several places:

- `specs/abi/native-abi.v1.json` / lock;
- generated Raw constants and Rust assertions;
- `extensions/src/Oreo.Extensions.Sdk/TypedApi.cs` accessors, status enums and
  manual wrapper semantics;
- `Oreo/src/sim/ext_native.rs` (`host_get`, `host_ini_value`, passenger
  slots);
- `Oreo/src/rules/extension_ini.rs` and ruleset lookup providers;
- `Oreo/src/tests/ext_native_host_contract.rs`, fake-host and managed harnesses;
- roadmap/release notes/API tables and test counts.

This pattern has two unacceptable consequences:

1. **Every real extension feature pressures the platform to add another
   hand-bound field/id**, so C#/engine iteration remains coupled to a growing
   whitelist. Serious extensions need the complete semantic state, not the
   subset that happened to be needed by the previous demo.
2. **The surface starts to resemble a hand-maintained YRpp-style model** while
   still not covering the engine. Volume is not the core problem; duplicated
   manual alignment is. `ext_native.rs` already grew to roughly 578 KB and
   `TypedApi.cs` to roughly 51 KB across mixed responsibilities.

Consumer-driven slices are useful discovery evidence, but they are
**bootstrap, not the final binding architecture**. The longer they are
expanded manually, the more expensive and unsafe the eventual migration.

## 3. Goals and non-goals

### Goals

- Complete **semantic read** coverage for declared domains, so ordinary
  extensions read engine-owned state without engine/SDK changes.
- Complete curated **operation/method** coverage for declared gameplay
  operations (queries, deferred actions, replicated player commands, hooks,
  events and decisions), so extensions call typed generated methods instead of
  hand-written wrappers or raw IDs.
- One canonical declared model; no second hand-written C# copy of field ids,
  offsets, accessor/verb mappings, parameter/return packing, key tables or
  documentation tables.
- A dedicated generated C# binding assembly whose file/module structure
  mirrors the Rust ReadModel domain modules.
- **Canonical public naming:** mod-facing types/members keep the engine/SDK
  domain names (`Techno`, `House`, `ObjectType`, `MapCell`, ...); generated
  read-only properties and operation methods live on those domain types.
  Blanket suffixes such as `*Snapshot` are not the primary public API;
  point-in-time/batch DTOs are explicitly secondary (`*Record`/`*Data`) and
  generated descriptors/fake hosts are internal/test-only.
- Batch/snapshot access as the primary read path; individual convenience
  getters are optional generated sugar, not the only public surface.
- Deterministic status/missing/empty semantics and ABI layout checks generated
  from the same model.
- Any new simple field/operation that uses an existing provider/effect path is
  declared once and regenerated; C# bindings/method signatures, descriptors,
  contract stubs and docs update automatically.
- Engine internals stay free to refactor behind handwritten providers.

### Non-goals

- Exposing every private/internal field, pointer, cache, allocation, storage
  slot, vtable, or a direct mirror of Rust structs/`#[repr(C)]` engine memory.
- Auto-generating the **implementation/effects** of gameplay verbs, D21
  network command authorization/replication, save migration policy, UI input
  policy or arbitrary C# business logic. Public method signatures and
  mechanical packing may be generated; their engine effects and policies stay
  handwritten.
- Freezing the entire engine as a stable public ABI. The ReadModel is a
  curated, versioned **semantic** contract; changing it is deliberate and
  governed.
- Generating an all-in-one “universal" wrapper that hides missing engine data
  behind silent defaults.

## 4. Layer ownership

| Layer | Owner | Generation rule |
|---|---|---|
| Engine internals | engine developers | May refactor freely; not public layout |
| Extension adapter/provider (extension-layer Rust crate/module) | extension platform (handwritten; may be reviewed by engine maintainers) | Lives outside engine core; reads through engine-exported generic APIs (`ext_modules::Reader`, rules/ART/config APIs); fills/executes the same declarations; must be deterministic, bounded and side-effect free. Engine core MUST NOT contain or depend on this binding layer. |
| Rust ReadModel contract crate/modules | extension platform (extension adapter layer) | Canonical source of field names/types/ids/status/docs; one semantic field declared once; lives with the extension adapter/provider, not in engine core |
| Rust Operation/EventModel contract modules | extension platform (extension adapter layer) | Canonical source of operation IDs, target/params/ranges, result/receipt/status, execution class, network class, hook/event/decision signatures and docs; one operation/event declared once; engine implements effects/hooks but does not own the public binding declarations |
| Engine effect/command/hook implementation | engine developers (handwritten) | Executes the engine-side effect, queue/commit placement, authorization/replication/ordering, callsite/timing; never re-declares public ids/signatures/param packing |
| ABI descriptors / wire interop / assertions | generator | Generated from ReadModel/OperationModel schema; never hand edited |
| `Oreo.Extensions.Bindings` (C# binding library) | generator | Entirely generated (apart from project metadata/license); low-level DTO records/enums/ids/batch APIs, descriptors and typed operation/event proxies/request/result/receipt types; public domain-named surfaces are re-exposed/forwarded through canonical SDK domain types, not `*Snapshot` primary types |
| `Oreo.Extensions.Sdk` typed facade | platform + generated partials | Public canonical domain types (`Techno`, `House`, `ObjectType`, `MapCell`, ...) with generated read-only properties and generated operation methods; handwritten code only ergonomics/business sugar/diagnostics; no hand-maintained field/verb/id mappings |
| Extension pack | mod author | Consumes typed SDK/bindings; never private engine access |

### Canonical model location (extension-layer owned; source-extracted schema + thin overlay; engine core untouched)

The canonical model source MUST become **source-extracted schema** generated by
an extractor from Oreo's public source/API metadata and existing public
registries, plus a thin, non-replicating handwritten overlay for semantic
differences. The extractor/generated schema, handwritten provider/source-router
and overlay live in the **extension layer** (for example
`extensions/readmodel/`/`extensions/source_extract/` plus the provider module),
built as part of the extension host or linked into the integrated build. They
MAY depend on the engine library and call engine-exported generic read APIs,
but **the dependency points one way: extension layer → engine; the engine core
does not contain, depend on or get annotated for the binding layer**.
The handwritten annotated domain `.rs` files listed below are the **current
transitional/legacy source**, not the target architecture; they are frozen for
expansion and must be replaced by extractor-generated types/schema + thin
overlay after parity (R29/G15). Directory shape (eventual generated schema;
current hand-authored files in parentheses are legacy debt to remove):

```text
read_model/
  lib.rs
  ids.rs            # stable ObjectId/HouseId/TypeId/... (semantic handles only)
  status.rs         # ReadStatus / field presence / batches
  techno.rs         # TechnoReadModel, flags, weapon/ammo/transport fields
  house.rs
  object_type.rs    # resolved rules metadata + typed values
  art.rs            # resolved ART metadata + text/image identifiers (no probing)
  transport.rs      # passenger roster/capacity/CanEnter relation
  weapon.rs         # warhead/weapon/projectile references and descriptors
  projectile.rs
  anim.rs
  superweapon.rs
  map.rs / cell.rs
  config.rs         # typed functional INI/C1 schema once C1 is completed

operation_model/
  lib.rs
  ids.rs            # stable operation/hook/decision ids, ranges, versions
  common.rs         # ObjectRef/HouseRef/TypeRef/Receipt/Status/ParamRange
  actions.rs        # local deferred 1C actions: Damage/Heal/Kill/Remove/Modify/CreateObject/Teleport/...
  commands.rs       # replicated player commands (same-mod; D21 GrantCredits seed, future boarding, ...)
  queries.rs        # semantic computed queries/relations not already snapshot fields (CanEnter, lookups, ...)
  hooks.rs          # hook/event/decision signatures, payload/result, supported categories
```

The extractor reads Oreo public source/API/registry metadata and emits the
machine-readable inventory/schema; the generator reads that schema + overlay
and emits C#/Rust/details/tests/docs. Those emitted outputs are checked build
artifacts, not second hand-maintained sources. No hand-maintained field list
is allowed in the engine or elsewhere in the SDK. Existing
`extensions/readmodel/src/*.rs` hand declarations are **NOT to be relocated
into Oreo core** and NOT to be expanded field by field; keep them only until
extractor parity is verified, then delete/replace them per G15.

Engine core structs remain unannotated and unaware of the binding layer. The
extension adapter reuses existing engine-exported generic read APIs
(`ext_modules::Reader`, rules/ART/config queries) and writes a small generic
source router in the adapter layer. If data is not reachable through any
existing exported read API, the field is out of scope for this binding wave
(or requires a separately reviewed, one-time generic read API owned by the
engine — never a per-field provider/accessor inserted into engine core merely
to expose it to C#).

## 5. Normative rules

The following are MUST/MUST NOT requirements for every new change after this
RFC lands.

- **R1 — Freeze manual read-only and manual operation-wrapper expansion.** No
  new hand-written public read-only property, metadata key, passenger slot,
  ABI property id, fake-host mapping or contract-test stub may be added outside
  the generated model. No new hand-written public gameplay verb/operation
  wrapper, raw action id/request/result packing or hook/event signature may be
  added outside the generated Operation/EventModel; existing preview.2
  `TypedApi` handwritten verbs/actions and D21 GrantCredits prototype are
  frozen **bootstrap/experimental** and are migration seeds only. Exceptions
  require a written architecture waiver with an expiry and must not become
  precedent. D21 and bug fixes may continue behind existing frozen surfaces,
  but a new replicated operation must be declared in the OperationModel rather
  than hand-added to SDK/IDL/test/docs separately.
- **R2 — Single canonical model.** A semantic read field is declared once in
  the Rust ReadModel; a public operation/hook is declared once in the Rust
  Operation/EventModel (id, target, typed parameters/ranges, result/receipt/
  status, execution/network class and documentation). C# binding definitions,
  method signatures, request/result structs and ids must not be handwritten
  duplicates of those declarations.
- **R3 — Generate all mechanical layers.** One generator (or one coordinated
  generator suite over the ReadModel + Operation/EventModel) MUST produce:
  C# binding structs/snapshots/enums/ids, batch query signatures, wire
  interop/layout assertions, C# typed method/proxy signatures and request/
  result/receipt types for operations, hook/event/decision typed signatures,
  Rust decode/validate/dispatch descriptor tables where mechanical, generated
  contract/fake-host stubs, and API/doc coverage tables. Generated files carry
  a `DO NOT EDIT` header and CI fails if regeneration produces a diff.
- **R4 — Dedicated binding assembly.** C# consumers get read-only data and
  typed operation/event proxies through `Oreo.Extensions.Bindings` (or a small
  explicitly named successor generated project). Binding files are split by
  Rust ReadModel/OperationModel domain module; generated and handwritten code
  MUST NOT be mixed in one giant file. The semantic SDK references this
  assembly; it does not copy its fields/ids/method wrappers.
- **R5 — Semantic model only.** Exposed types are stable semantic values
  (handles, ids, enums, integers/floats with defined units/bits, status,
  strings via generated ABI-safe views). No raw pointers, private struct
  layout, storage slots, vtable/addresses, GC/managed references, or
  platform-specific packing in public bindings. A provider adapts engine
  internals into the model.
- **R6 — Batch/snapshot first.** The primary read API is a batched snapshot
  (e.g. read one or many objects/types at a consistent tick into declared
  snapshot values or an explicit bulk result). Individual field getters, if
  retained for convenience, are generated from the same model; they are not
  independent hand-written bindings. Fixed-size snapshots must have explicit
  bounds and status for overflow/missing. Reads are side-effect free.
- **R7 — Uniform presence/status semantics.** The model distinguishes
  `Present`, `Missing`, `Unsupported`, `InvalidArgument`, object gone/not
  found, empty value and overflow as applicable; values are never silently
  defaulted into a fake zero/empty. Strings preserve the distinction between
  missing and explicitly empty where the engine supports it. C1 typed config
  (once complete) uses the same declared schema/status rules.
- **R8 — Handwritten code is limited to non-mechanical meaning.** Allowed
  handwritten parts: engine providers (fill ReadModel from engine state),
  complex verbs/actions/world mutations, D21 command authorization/replication,
  UI/input policy, save/migration semantics, semantic validation and tests for
  those behaviors. Providers do not expose their internal storage layout.
- **R9 — New-field/operation workflow.** For a field backed by existing
  engine/provider data: edit the Rust ReadModel/provider, run the generator,
  commit generated C#/descriptors/tests/docs. For an operation backed by an
  existing effect/dispatch mechanism: declare it in the OperationModel, add
  only the handwritten engine effect/handler/policy hook if non-mechanical,
  then regenerate. It MUST NOT require hand edits in C# `TypedApi.cs`, Raw
  ids, action method signatures, Rust field/action descriptor tables,
  fake-host tables and docs in parallel. If new data/effect requires engine
  code, that provider/handler is the only new engine-side code; public
  signatures/protocol remain generated from the stable model.
- **R10 — Versioning and compatibility.** The ReadModel has a version/schema
  identity separate from the Rust engine version and from raw wire structs.
  Stable fields are append-only within a model major; removals/type/meaning
  changes require a new major/preview and migration notes. Preview.2 point
  APIs are explicitly experimental and are not a frozen compatibility promise;
  consumers must not treat them as the long-term surface.
- **R11 — Module boundaries.** `ext_native.rs` MUST be split into domain host
  modules (loader/host_get/host_ini/state/ui/commands/tests etc.) before
  adding further bulk read code; no new read property branches may be appended
  to the monolithic file. Large test blocks move to sibling/integration files.
- **R12 — Review gate.** A change that adds or changes a public read-only or
  public operation/event surface must show its ReadModel/OperationModel
  declaration and generated output. A PR that hand-adds a read-only
  property/id/key/roster slot or hand-adds a public operation wrapper/raw
  request packing/hook signature is rejected by architecture review; an ABI
  append for a hand-written getter or hand-written verb is not accepted as
  “generated bindings” evidence. CI must run generator `--check`, binding
  layout tests and both generated-add-a-field and generated-add-an-operation
  fixtures.
- **R13 — OperationModel is mandatory for public methods.** Every public
  extension method that maps to an engine action, query, player command,
  hook, event/decision or durable receipt MUST be described in the
  Operation/EventModel with a typed descriptor. Hand-written C# public verbs
  may remain only as thin ergonomic forwarding to generated operation proxies;
  they MUST NOT contain their own id, parameter encoding, result/status mapping
  or a second signature definition.
- **R14 — Separate implementation class and network class in the model.** Each
  operation declares an execution class at minimum:
  `ReadQuery`, `LocalDeferredAction` (1C/safe-point queued), `ReplicatedPlayerCommand`
  (goes through the engine-owned command/transport path), `ReplicatedDeterministicAction`
  (only if an approved engine mechanism exists), or `PresentationOnly`
  (no authoritative mutation). The model also declares authority/ownership,
  target kind, capabilities and whether the result is synchronous, accepted
  receipt/pending or queued-only. Unknown/misclassified operations are refused
  by generated guards; a generated `LocalDeferredAction` method must never be
  presented as synchronized across peers.
- **R15 — Generated operation artifacts.** For each operation the generator
  produces (as applicable): C# typed method/request/result/receipt types,
  range/required/optional checks, stable opcode/action id and schema version,
  Raw request/result wire structs and layout assertions, Rust decode/validate/
  dispatch descriptor stubs/tables, capability/admission guards, fake-host
  stubs, contract tests and documentation/receipt tables. Mechanical parameter
  encoding (handles, enum values, fixed-point/ranges, arrays/bounded lists,
  optional values) is generated, not hand duplicated.
- **R16 — Handwritten operation implementation boundary.** Handwritten code is
  required only for the actual engine effect/handler, queue/safe-point
  placement, ordering/reentrancy, authorization/ownership checks, network
  replication/transport, DoList admission/dedupe/capacity, hook callsite/
  timing and semantic/security tests that cannot be derived from the model.
  It must plug into generated descriptors/guards; it may not declare its own
  public method signature, action id or raw packing. Provider/handler layout
  stays private.
- **R17 — Receipt and accepted-vs-executed semantics are part of the schema.**
  `Accepted`/queued receipt, `Executed`/committed result, `Refused`/typed
  failure and pending/expiry are explicit generated types and docs. A public
  generated method must make clear whether it returns synchronously, returns
  a receipt that is not yet executed, or is queued-only. The API must not hide
  dispatch-time refusal or capacity limits behind a generic "accepted"; D21
  and other replicated commands keep their authorization/issuer/dedupe/cap
  rules in the handwritten engine but expose their schema/receipts through
  generated types.
- **R18 — Replicated commands are first-class OperationModel entries.** Any
  authoritative player command, including D21 GrantCredits as the seed and
  future boarding/other gameplay commands, MUST be declared as
  `ReplicatedPlayerCommand` with explicit schema/version, authority/issuer,
  ordering/sequence/dedupe/cap semantics and generated C# submit proxy.
  Generation only produces signatures/guards/protocol types; the handwritten
  engine remains responsible for admission → OutList → CommandExchange/
  sequenced transport → DoList, checksum/replay/save and failure behavior.
  Generation does not make a command network-replicated by itself.
- **R19 — Hook/event/decision signatures generated too.** Hook/event/decision
  ids, payload/result record types, supported subject categories and typed C#
  callback signatures MUST be generated from the EventModel/ABI schema where
  mechanical. Engine callsite placement, timing and decision-chain semantics
  stay handwritten and tested. Hand-written components/scripts bind to
  generated typed callbacks/records rather than declaring duplicate payloads.
- **R20 — Curated public operations, not a reflection mirror.** Do not
  auto-export all internal Rust methods or C++-style native functions. The
  OperationModel is a curated, reviewed, versioned public semantic API. Bulk/
  batch operations are preferred where callers would otherwise loop over many
  per-object calls. Feature-specific operation names are forbidden unless the
  feature itself is a documented generic extension surface.
- **R21 — Canonical public naming, no blanket suffix.** The primary public
  type/member names MUST be the approved domain names matching engine/SDK
  vocabulary, e.g. `Techno`, `House`, `ObjectType`, `MapCell`, `Weapon`,
  `Projectile`, `Anim`, `SuperWeapon`, `ConfigSection` (existing public names
  such as `AnimType`/`TypeReference` keep their approved mapping). Generated
  read-only properties/methods are exposed on these domain types (generated
  partials/source-generator members or generated forwarding on the SDK live
  handle). `TechnoSnapshot`, `HouseSnapshot`, `ObjectTypeSnapshot`,
  `AnimSnapshot`, etc. MUST NOT be the primary mod-facing type names invented
  only because the data came from a snapshot read. Point-in-time/batch value
  DTOs, when they must be public/advanced, use explicit secondary names such
  as `TechnoRecord`/`TechnoData` (and `[EditorBrowsable(Never)]` if not
  intended for normal mod code); `*SnapshotFields`, `Fake*SnapshotHost`,
  `ModelDescriptors`, `ReadModelContract*` and similar generator/test
  scaffolding MUST be `internal` or placed in test assemblies, never normal
  public SDK surface. Generator naming is central configuration with a
  collision check (no second `Oreo.Extensions.Bindings.Techno` competing with
  `Oreo.Extensions.Techno`).
- **R22 — Read-only C# access, not immutable engine.** Read-only describes the
  C# extension's authority to observe/request, not whether engine state
  changes. The engine mutates health, ammo, mission, transport, timers and
  cached metadata continuously; generated properties on a live handle read
  the current authoritative value at the callback/access point and MUST NOT
  be documented as constant. C# writes MUST go through generated operations/
  commands or Hook decision results; no generated public property may offer a
  raw setter or pointer into mutable engine state. A value read into a
  separate `ReadRecord`/`ReadState()` batch DTO is a point-in-time copy and is
  explicitly documented as not auto-updating. Generated docs must explain
  this live-read vs point-in-time distinction.
- **R23 — One authored contract, extension-layer adapter-owned; engine core
  untouched.** The canonical ReadModel/OperationEventModel declarations and
  the provider/source-router that fills/executes them MUST live together in
  the **extension-layer adapter crate/module** (for example
  `extensions/readmodel` + its provider module, built as part of the extension
  host or linked into the integrated build). They MAY depend on engine crates
  and call engine-exported generic read APIs; the engine core MUST NOT depend
  on them, contain them, or be modified/annotated to host the binding layer.
  The authored adapter declarations/provider are the single source; no second
  hand-maintained model is allowed in engine core or another SDK copy. The
  Phase-1 `extensions/readmodel/` is the intended extension-layer home and is
  NOT to be moved into Oreo; it must gain the provider/source-router adapter
  before Phase 2.
- **R24 — Zero engine-core intrusion; no per-field annotations/accessors in
  the engine.** Public bindings are never a reason to modify engine core
  layout/behavior or annotate internal types (`Techno`/`Simulation`/
  `EntityStore`/`ObjectType`/`ArtRegistry`). The extension-layer adapter
  reuses engine-exported generic read APIs (`ext_modules::Reader`, rules/ART/
  config queries). A field served by those APIs requires only an adapter model
  declaration/source mapping and zero engine code changes. If a desired field
  is not reachable through any exported generic read API, it is deferred/out
  of scope for this binding wave; do NOT add a per-field accessor or registry
  entry inside engine `src` just to expose it. If a genuinely new read
  capability is later required, it must be separately reviewed as a one-time
  generic engine read API (not binding/provider implementation), and bindings
  remain in the extension adapter.
- **R25 — Lightweight generic provider in the extension adapter, not a
  per-field trait mirror.** The handwritten provider MUST be a small adapter
  in the extension layer over engine-exported generic APIs, not a hand-written
  trait/class with one method per public field
  (`trait TechnoReadProvider { fn health(...); fn passenger_count(...); ... }`
  is explicitly rejected as an anti-pattern). The model descriptor carries a
  `source` mapping to a small closed set of source kinds (existing
  `ext_modules::Reader` property, resolved `ObjectType` field, `RuleSet`
  extension value, category-5 type/ART text key, ART registry value, typed C1
  config key, or a registered custom source function in the adapter). The
  adapter exposes generic operations such as `read_slot(target, descriptor)
  -> ValueSlot`, generated snapshot fillers and batch reads. Fields already
  served by `Reader`/rules/ART/config APIs add zero provider code. Only
  genuinely new semantics derivable in the adapter from existing exported data
  may register one small custom source function inside the extension adapter
  (not in engine core). Per-field methods in generated code are acceptable;
  per-field handwritten provider boilerplate is not. C# calls one
  batch/snapshot API; no per-field host round-trip is required for a snapshot.
- **R26 — Extensibility-first acceptance; zero platform changes per feature
  inside covered surface.** The primary outcome of this architecture is not
  completing any particular sample extension, but making new extensions
  possible without changing the platform. “Platform” means Oreo engine core,
  native/CoreCLR extension host/bridge, `Oreo.Extensions.Sdk`,
  `Oreo.Extensions.Bindings`, generators and public ABI/ID tables; an
  “extension pack” is mod-authored C#/INI/schema/scripts. For functionality
  composed from already-declared semantic domains, operations, hooks/events/
  decisions, config schema/state and general primitives, a new feature MUST be
  implementable entirely in the extension pack with **zero platform changes**.
  Adding a read field backed by an existing exported source requires only an
  extension-layer adapter model/source declaration plus regeneration (no
  hand-written C#/ABI/host/route maps). Adding an operation/command using an
  existing effect/queue/network mechanism requires only an OperationModel
  declaration plus reuse of the generic handler/effect registration and
  regeneration (no hand-written C# wrapper/ID/packing). Any engine-supported
  hook/event/decision used by extensions MUST have generated typed callbacks
  available without an SDK patch. Mod-specific config keys/schemas and
  per-object save fields belong to extension code; the platform supplies only
  generic typed config/state frameworks (C1/`FeatureIniSchema`/`[SaveField]`),
  not a pre-generated class per mod. When a feature still needs platform work,
  the gap MUST be reported as a missing **general primitive** (for example
  local selection enumeration/observation, generic drawing/brightness,
  pointer/input gestures, generic replicated player command or a generic
  engine read API), not as a named AttachEffect/Mars/feature-specific binding;
  adding such a primitive must let multiple extension features use it.
  This rule does not promise arbitrary new engine mechanics/private state with
  zero platform work: genuinely new engine behavior/data still needs a
  general primitive/provider or is out of scope, following R14–R19/R24.
- **R27 — One mod-facing domain handle with generated instance methods, not a
  read-only shell plus hidden static proxies.** For every public domain
  instance (`Techno`, `House`, `ObjectType`, `Transport`, `Weapon`, ...), mod
  code MUST interact with **one approved primary handle type per domain** that
  exposes both generated read-only live properties and generated instance
  operations (or generated extension methods discoverable on that instance)
  for supported operations. The generated `LocalActionProxy`/
  `ReplicatedCommandProxy`/`ReadQueryProxy` classes taking an explicit
  host/port argument are low-level generated plumbing for runtime/host wiring
  and tests, NOT the normal mod-author API. The host/context/port MUST be
  resolved by the generated runtime/ambient scope (with the same fail-closed
  lifecycle rules as read handles), not passed by the mod author. Methods MUST
  return the generated typed receipt/result (`QueuedOnly` receipt for local
  deferred actions, `AcceptedTentative` receipt for replicated commands,
  synchronous typed result for queries); legacy void wrappers may remain only
  as compatibility shims. The current split where handwritten
  `Oreo.Extensions.Techno` has methods, generated
  `Oreo.Extensions.Bindings.Techno` has only read properties, and generated
  static proxy classes hold the methods is explicitly rejected as the final
  public shape. **Decision (2026-12-24): the existing SDK domain handles
  `Oreo.Extensions.Techno`, `Oreo.Extensions.House`, `Oreo.Extensions.ObjectType`
  (and approved siblings already returned by `ExtensionContext`) are the
  single mod-facing primary types.** They become generated partials (or carry
  generated members) exposing generated read-only properties and generated
  instance methods returning typed receipts/results. The generated
  `Oreo.Extensions.Bindings.Techno`/`House` handles and all
  `LocalActionProxy`/`ReplicatedCommandProxy`/`ReadQueryProxy` classes are
  low-level runtime/advanced implementation: they MUST NOT be the normal
  mod-author entry point and MUST NOT appear as a second competing public
  `Techno` in normal API docs/IntelliSense. Keep them `internal`, hidden, or
  clearly marked `[EditorBrowsable(Never)]` advanced plumbing; normal samples
  and docs import `Oreo.Extensions` only. Remove duplicate public
  `Techno`/`House` confusion and enforce this with API-shape tests/doc
  generation. A user typing
  `tank.` in IntelliSense MUST see the supported read properties and
  operations together, e.g. `tank.Heal(50)`,
  `tank.SetMission(MissionType.AreaGuard)`,
  `house.AddMoney(100)` with typed receipts, without constructing proxies or
  passing a host.
- **R28 — Semantic enum/flags/handle types, no raw wire integers in normal
  APIs or examples.** Where the engine/public SDK already has a semantic
  enum/flags/handle/unit type, generated ReadModel properties and
  OperationModel parameters/results in the mod-facing API MUST use that
  semantic type (or a generated canonical equivalent), never a raw
  `byte`/`sbyte`/`int`/`long`/`uint` alias carrying the wire value. Examples:
  `Mission`/`SetMission` use `MissionType` (assignable values only;
  `MissionType.None` is not a valid assignment), `Rank` uses
  `VeterancyRank` (or generated canonical equivalent), `ModifierStat`/
  `ModifierOp` use their enums, object/house/type/cell/animation references
  use `ObjectId`/`HouseId`/`TypeId`/`MapCell`/`AnimTypeId` (or the approved
  canonical domain handle). Raw numeric ids stay in generated Raw ABI/wire
  codecs or an explicitly named advanced raw escape hatch; normal mod API,
  IntelliSense, docs and samples MUST show enum names, not magic numbers.
  Generated enum conversion validates defined/assignable values and must
  surface unknown/out-of-range values as typed error/status, never silently
  cast arbitrary integers. If no public semantic enum exists yet, the model
  may declare a generated semantic enum/flags type when it materially
  improves typed safety; counters/quantities (health, credits, ammo, frames,
  coordinates) remain typed numeric values with documented units/ranges, not
  fake enums. API-shape tests/G14 must compile enum-typed calls and reject
  raw-integer signatures for enum-backed operations.
- **R29 — No hand-enumerated model for engine-existing public data;
  source-extracted bulk generation is mandatory.** Existing public semantic
  types, fields, getters, enums, actions, hooks and registered properties
  MUST be extracted automatically from Oreo source/public APIs (for example
  rustdoc JSON/compiler-assisted AST/xtask) and existing public registries
  (`ext_modules::Reader`/wasm property table, action/hook tables, rules/ART
  public lookup descriptors) into a generated inventory/schema. Hand-copying
  those fields/methods into `extensions/readmodel/src/techno.rs`,
  `anim.rs`, `house.rs`, `operation_model/*.rs` or any equivalent manual
  list is forbidden as the target architecture. The current handwritten
  annotated domain `.rs` files are **legacy transitional model debt**, not a
  template; freeze adding new fields/operations to them and delete/replace
  them once extractor parity is verified. Handwritten authoring is limited to
  a thin non-replicating overlay (enum/status/unit/rename/execution/network/
  security classification), genuinely new non-public data/providers, complex
  effects/handlers and tests. Extraction MUST cover only stable public
  semantic surfaces, never private layout/caches/pointers/vtables/unsafe
  mutators; fields/methods without a safe public read/execute path are
  reported as deferred/Unsupported or a missing general primitive, never
  fabricated. A source extractor is not deferred indefinitely after this RFC:
  bulk generation of all engine-existing public classes/members is the
  required automation path, not per-domain hand expansion.

### 5.1 Public API shape: domain names first

The ordinary mod-author experience MUST look like this (names illustrative of
the approved mapping; generated properties/methods are not handwritten):

```csharp
Techno tank = context.Techno(handle);
int hp = tank.Health;                  // generated read-only on live domain type
int capacity = tank.PassengerCapacity;
bool can = tank.CanEnter(transport);   // generated ReadQuery proxy
tank.Heal(50);                         // generated LocalDeferredAction proxy
tank.AttachAnimation(anim, ...);       // generated operation proxy

House house = context.House(...);
long credits = house.Credits;
house.AddMoney(100);                   // generated action proxy; engine provider owns effect
```

The generated `Oreo.Extensions.Bindings` assembly may contain low-level
`TechnoRecord`/`HouseRecord`/`ObjectTypeInfo` DTOs and batch functions for
advanced callers, but normal mod code MUST NOT be required to spell
`TechnoSnapshot`/`HouseSnapshot`/`ObjectTypeSnapshot`. The public domain type
is the one canonical type; snapshot/DTO suffixes are reserved for explicit
point-in-time or transport APIs. Generator helper classes (fields tables,
fake hosts, descriptors, contract stubs) are internal/test-only.

Read-only here means C# can read live authoritative values without raw write
authority; it does not mean the engine freezes those fields. `tank.Health`
is a live read (current callback-time value); a `TechnoRecord`/`ReadState()`
copy is frozen at the read time. Any write must use a generated operation/
command or decision result, which follows the handwritten engine effect/
queue/network/replay rules.

## 6. Coverage target: complete semantic read model

“Complete” means complete for the declared domains, not “every private field”.
The ReadModel audit MUST enumerate the semantic state/relationships needed by
ordinary mods for at least:

- **Techno:** identity/type/owner/category, lifetime/location, health/armor,
  mission/rank/experience, cloaking/disguise/iron-curtain/force-shield flags,
  weapons/ammo/ROF/range, transport/passenger summary, production/queue/door/
  animating state, modifiers/active status where public, target/relations.
- **House:** identity/side/color/owner indices, credits/economy, power,
  defeat/elimination/alliance relation, queue/side data where public.
- **ObjectType / rules:** resolved numeric/flags/records (cost, strength,
  armor, speed, ROF, range, passengers/size limits, insignificance/dont-score,
  category/owner/country/tech-level/etc.), stable type lookup by id/hash.
- **ART:** resolved strings/ids/values (Image/ArtImage/Cameo/CameoPCX family,
  palettes/anim references as public) — no filesystem probing in the binding.
- **Weapon/Warhead/Projectile:** stable references, lookup by string ID,
  warhead/weapon/projectile descriptors needed for damage/effect logic; no
  hard-coded indices.
- **Bullet/Projectile, Anim, SuperWeapon:** public state and lifecycle data
  required by extension hooks/UI.
- **Map/Cell:** coordinates, terrain/flags and relationships required by
  gameplay read models.
- **Transport/passenger relations:** roster order, counts/capacity/remaining
  space/SizeLimit, per-pair `CanEnter`/acceptance reasons (C7), stable handles.
- **Functional config (C1):** final merged rules feature sections with
  missing-vs-explicit-empty, typed schema/defaults/range/enum validation,
  scenario/epoch reload semantics.

The model is curated: engine-private caches and implementation-only fields are
excluded unless a semantic public need is established. A field needed by a real
extension is added to the model once, not as a feature-specific host API.
Ownership is the engine/platform team; consumers request semantic fields via
the model, not via new public interfaces.

## 6.1 Coverage target: generated operation, event and command model

The Operation/EventModel covers public **methods** as well as data. “Complete”
means every curated public semantic operation of the declared execution
classes is declared once and its mechanical surface is generated; it does not
mean mirroring every internal Rust method.

| Class | Examples (migration inventory) | Generated surface | Handwritten engine part |
|---|---|---|---|
| `ReadQuery` | batch snapshots, lookups, `CanEnter`/relations, derived type/ART queries | C# typed query/result, params/bounds/status, descriptor/tests/docs | query implementation/provider |
| `LocalDeferredAction` | Damage, Heal, Kill/Remove, Modify, CreateObject, Teleport, Convert, Attach/PlayAnimation, LaunchSuperWeapon, DetonateWarhead, SetVar/AllowType, AddMoney (existing `OreoAction`/typed verbs) | C# typed method/request/receipt, opcode/id/range/packing, Rust decode/validate/dispatch descriptor, fake-host/tests/docs | actual world effect, safe-point queue/1C drain/reentrancy, conditional validations |
| `ReplicatedPlayerCommand` | D21 GrantCredits (seed); future generic boarding/allowed player commands | C# submit proxy + request/receipt types, schema/version/ids/guards, generated tests/docs | issuer/authority checks, OutList/admission/CommandExchange/sequenced transport/DoList/dedupe/cap/replay/save |
| `ReplicatedDeterministicAction` | only actions submitted through an approved deterministic engine mechanism | model/guard/protocol signatures | mechanism + policy implementation; must not be invented in generator |
| `PresentationOnly` | local UI state/submit/input affordances supported by general UI model | typed local method/proxy where declared | engine/app presentation/input policy; never authoritative |
| Hook/Event/Decision (`EventModel`) | `TechnoReceiveDamage`/`TakeDamage` decisions, `ObjectCreated`, `TechnoUpdate`, `FrameEnd`, projectile/anim/SW hooks, new generic events | event/hook/decision ids, typed payload/result records/callbacks, descriptors/stubs/docs | callsite placement/timing, chain/ordering/reentrancy semantics |
| Functional config (`ConfigModel`, C1) | typed feature sections `[Oreo.Extensions.*]` | generated schema/keys/defaults/ranges/enums/status/accessors/docs | source/provider from final merged rules, epoch/reload policy |

Migration inventory MUST cover at least all existing public `OreoAction`
typed verbs in `TypedApi.cs`, the existing `[OreoVerb]`/Host action surface
(Scoped/modify/create-object/teleport/animation variables/SW etc.), D21
GrantCredits, public hook/decision callbacks exported by the generator, and
the typed C1/C1-alpha surface. Operations that are inherently queued-only
(`Modify`, `AllowType`, etc.) stay explicitly queued-only in generated
receipts/docs; generation MUST NOT invent synchronous readback.

A fixture operation declared only in a test model must generate: C# typed
method + request/result/receipt, ids/schema/capability guard, Rust decode/
validate descriptor, fake-host/contract stub and docs row from one
declaration; only the test engine effect handler is handwritten. Adding a new
existing-mechanism operation for real should follow the same path.

## 7. Migration plan and gates

### Phase 0 — Freeze the wrong growth path (immediate)

- Land this RFC, update ROADMAP/RFC0001/preview notes; explicitly mark the
  R86 manual read-only points (R86 12 props, 251–254, generic category5 text
  keys, roster 300–427, manual C1 alpha wrappers if not model-generated) as
  **bootstrap/experimental, frozen for expansion**.
- Stop adding manual read-only bindings to `TypedApi.cs`, `ext_native.rs`,
  `extension_ini.rs`, harnesses or docs. No new read-only ABI property IDs
  until the generated chain exists (bug fixes that preserve existing surface
  are allowed and still need tests).
- Stop adding hand-written public gameplay verb/operation wrappers, raw
  action-request/result packing or hook/event signatures. Existing
  `TypedApi` handwritten verbs/actions and D21 GrantCredits are frozen
  bootstrap seeds to migrate, not templates to copy. D21, UI, C1 alpha bug
  fixes and release validation may continue within the frozen surface; a new
  replicated operation must be declared in OperationModel when the generated
  chain is available, or receive an explicit architecture waiver if truly
  needed before Phase 1.
- Inventory existing read-only **and operation/event surfaces** and consumers:
  41 OreoProperty ids, 12 new props, 251–254, category5 keys, roster, C1
  status/enum/methods, all public typed verbs in TypedApi, Host actions/verbs,
  generator-exported hook/decision callbacks, D21 GrantCredits, UI commands;
  list generated vs handwritten parts and owners in the migration matrix.
- Treat `extensions/readmodel/src/*.rs` as the intended **extension-layer**
  home for the canonical model, not as something to move into Oreo engine
  core. It is still a Phase-1 scaffold without a wired provider; do not spread
  a second copy into the engine or elsewhere. In Phase 1 it gains the
  extension-layer provider/source-router alongside the declarations (R23).

### Phase 1 — ReadModel + OperationModel + generator + binding library skeleton

- Create/complete the Rust ReadModel contract modules and Operation/EventModel
  modules in the extension-layer adapter crate/module;
  establish the generator (or coordinated suite) over both and checked schema
  dumps with CI `--check`. These canonical declarations + provider MUST be
  extension-layer adapter-owned (R23), living outside engine core and
  consuming engine-exported generic read APIs where available. Do not move
  them into Oreo; no engine core model/provider/annotations are created.
- Create `Oreo.Extensions.Bindings` generated C# project (or approved successor
  name) with domain-split generated files; wire generated layout/descriptor
  assertions. Raw wire interop may remain in generated `Sdk.Raw` beneath it.
  Establish the canonical public naming map per R21; generated mod-facing
  members target the approved domain types (`Techno`, `House`, `ObjectType`,
  `MapCell`, ...), not `*Snapshot` primary types; keep generator helper/
  descriptor/fake-host classes internal or test-only.
- Establish two generator fixture tests: (1) add one fixture-only read field
  to a test model/provider; (2) add one fixture-only operation to an
  OperationModel test with an existing effect path; regenerate and verify C#
  binding/method + ids/request/result/receipt + descriptor + doc table +
  contract stub all change with no manual secondary edits.
- Prove the canonical source is the extension-layer adapter declaration/provider
  that fills/executes values using existing engine-exported read APIs; there
  is no second hand-maintained model in engine or SDK, and engine core is not
  modified. Public SDK artifacts/schema are generated from this adapter.

### Phase 2 — Migrate all current manual read bindings and public verbs/events

- Move all R86/legacy read-only properties/metadata/roster/C1 status surface
  into ReadModel declarations/providers; generate C# bindings and Rust
  descriptors; replace handwritten accessors and `host_get` branches with
  generated forwarding (compatibility shims may temporarily remain in SDK but
  MUST delegate to generated bindings and not duplicate mappings).
- Parity gates: existing contract/fake-host/SDK/real muted probes and status
  behavior (including Missing/Unsupported/failure propagation) pass unchanged
  against generated bindings; deleted hand-written field maps and id lists are
  verified absent.
- Acceptance 2A: `rg`/architecture test proves no hand-written read-only field
  mapping remains in `TypedApi.cs` / `host_get` / `extension_ini.rs` for the
  migrated surface; bindings are generated and CI diff-checked.
- Move all public typed verbs/actions (`Damage`, `Heal`, `Kill/Remove`,
  `FireWeapon`, `ConvertTo`, `Teleport`, `AttachAnimation`, `PlayAnimation`,
  `LaunchSuperWeapon`, `DetonateWarhead`, `CreateObject`, `Modify`,
  `AllowType`, `SetVar`, `House.AddMoney`, etc.) and generator-exported
  hook/decision signatures into the Operation/EventModel; generate C# typed
  methods/request/result/receipts and descriptors; replace hand-written method
  bodies with forwarding to generated proxies while keeping actual engine
  effects/queues/handlers handwritten. D21 GrantCredits is represented as the
  first `ReplicatedPlayerCommand` descriptor with generated submit proxy;
  handwritten engine keeps authorization/OutList/transport/DoList/dedupe/cap.
- Acceptance 2B: all migrated verbs are declared once in OperationModel; no
  manual duplicate public signatures/ids/packing remain in `TypedApi.cs`,
  Raw generated files, fake-host tables or docs; queued-only/receipt status
  matches existing behavior exactly.
- Acceptance 2C (naming): the ordinary public surface uses approved domain
  names (`Techno`, `House`, `ObjectType`, `MapCell`, ...) with generated
  read-only properties/methods; no `*Snapshot` primary type is required in
  normal mod code; only explicit batch/point-in-time DTOs use `*Record`/
  `*Data`; all generated `*Fields`/`Fake*Host`/descriptor/contract helpers
  are `internal` or in test assemblies.

### Phase 3 — Complete semantic coverage + split host modules

- Complete domain coverage/batch APIs (Techno/House/Type/ART/weapon/projectile/
  anim/SW/map/relations/C1 typed); add providers only for real missing engine
  data. Split `ext_native.rs` into `ext_host/` modules and move tests; no new
  code in monolith.
- Batch read/snapshot performance and dual-backend tests; status/overflow/lifetime
  tests; generated docs coverage.
- Complete semantic operation coverage for established public categories;
  any new operation with existing effect/mechanism is declared in
  OperationModel and regenerated rather than hand-added. Do not auto-export
  private Rust methods; replicated/deterministic classes require an approved
  engine mechanism (R14/R18).

### Phase 4 — Extensibility consumer evidence and release gates

- Mars UnitFilterBar/SelectionHighlight and AttachEffect are pressure tests
  and evidence that a nontrivial feature can be built as an extension pack
  from generated bindings/operations/hooks/config without per-feature manual
  bindings or platform changes. Scoped proofs are sufficient to demonstrate
  this; completing every Mars rendered/click/selection feature, every Kratos
  AttachEffect variant or shipping a preview.3 is follow-up product work and
  is NOT required to close this RFC or a focused platform iteration. All
  generated public read/operation binding surfaces remain mandatory.
- No new consumer feature may be used as justification for reintroducing
  manual point bindings or manual public verbs; if a semantic field or
  operation is missing, extend the ReadModel/OperationModel and regenerate.
- Replicated Mars BatchBoarding (C8) is a future consumer proof of a generated
  `ReplicatedPlayerCommand`/generic boarding operation, not a reason to
  hand-add another public submit method outside the model.

## 8. Acceptance gates (definition of done for this RFC)

- **G1 (Freeze):** RFC merged; ROADMAP/RFC0001/preview notes mark R86 read
  bindings, manual public verbs and D21 GrantCredits bootstrap/frozen; no new
  manual read fields/ids or public operation wrappers since freeze.
- **G2 (Generator exists):** Rust ReadModel + Operation/EventModel → generated
  C# binding library + descriptors/assertions/docs/tests; generator `--check`
  in CI; no hand-edited generated files; fixture field and fixture operation
  both regenerate mechanically.
- **G9 (Single authored extension-layer adapter-owned source):** the canonical
  ReadModel/OperationEventModel + provider/source-router live together in the
  extension-layer adapter crate/module (R23), built as part of the extension
  host/integrated build and consuming engine-exported generic APIs; no second
  hand-maintained model exists in engine or SDK; generated schema/bindings
  trace back to this one adapter-owned source.
- **G10 (Zero engine-core intrusion):** engine core has no dependency on
  generated bindings/provider and no per-field binding annotations/layout
  changes/accessors on `Techno`/`Simulation`/`EntityStore`/`ObjectType`/
  `ArtRegistry`; the provider lives in the extension adapter outside Oreo
  `src`. Fields already reachable through exported `Reader`/rules/ART/config
  APIs require only adapter model declarations/source mappings and zero
  engine edits; desired fields with no exported read path are deferred/out of
  scope unless a separately reviewed one-time generic engine read API is
  approved. Architecture tests/review confirm the engine core diff is empty,
  not per-field edits or an adapter inserted into engine source.
- **G11 (Lightweight generic extension adapter):** no hand-written per-field
  provider trait/class; the extension-layer adapter routes model `source`
  descriptors through a small closed set of generic engine-exported read
  paths and existing Reader/rules/ART/config APIs; already-served fields need
  zero new provider code; only genuine new semantics derivable in the adapter
  from exported data may register one small custom source function inside the
  adapter. Generated snapshot builders call the generic source table/batch;
  adding a fixture field from an existing source requires no handwritten
  provider method/trait, and an adapter-derivable fixture gap requires at most
  one registered custom source function. Engine core remains untouched.
- **G3 (Migration parity):** all pre-existing read-only properties/keys/roster
  migrated with 0 behavior/status regressions; hand-written field maps removed;
  adding one simple fixture field requires only model/provider + regenerate.
- **G4 (Semantic breadth):** domain inventory approved and covered for core
  extension needs; batch snapshot API tested across NativeAOT/CoreCLR,
  missing/unsupported/overflow and large/zero handles; C1 typed gating meets
  Mars H1 including missing vs empty + epoch/reload.
- **G5 (Consumer proof):** at least one Mars UI feature and AttachEffect use
  generated read/write-operation/event bindings end-to-end without
  per-feature bindings; only then advertise the binding surface in a new
  preview.
- **G6 (Operation migration):** all existing public typed verbs/actions and
  generator-exported hook/decision signatures are declared in
  Operation/EventModel; generated C# proxies/request/result/receipts and Rust
  descriptors serve them; no hand-written duplicate public method
  signatures/ids/packing; queued-only/receipt/status behavior parity passes.
  D21 GrantCredits is a generated `ReplicatedPlayerCommand` descriptor/proxy
  with handwritten engine authorization/replication intact.
- **G7 (Operation breadth + fixture):** adding a fixture-only operation using
  an existing effect/dispatch path requires only OperationModel declaration +
  (if needed) handwritten handler/effect + regenerate; C# typed method/request
  /receipt/ids/tests/docs appear automatically. New established operations
  follow this path, not hand-written SDK verbs.
- **G8 (Canonical naming + read-only semantics):** approved R21 naming map is
  enforced by generated API review/tests; normal mod code uses canonical
  domain names with generated read-only live properties and generated
  operation methods, not blanket `*Snapshot` names; generator helper/fake-host
  types are internal/test-only or clearly hidden advanced surface; generated
  docs distinguish live current reads from point-in-time `ReadState()`/
  `*Record` copies and state that engine mutates fields continuously, while
  C# writes only through generated operations/commands/decisions.
- **G12 (Extensibility outcome — zero platform changes per feature inside
  covered surface):** using only an extension pack (no edits to Oreo core,
  native/CoreCLR bridge, SDK, Bindings, generators or public ABI/ID tables),
  a new feature composed from already-supported reads/operations/hooks/
  config/state/general primitives builds and runs; a new read field from an
  existing exported source requires only model/source declaration +
  regenerate; a new existing-mechanism operation requires only OperationModel
  declaration + reused generic handler/effect registration + regenerate; a
  new consumer of any engine-supported hook uses generated typed callbacks
  without SDK edits. Review tracks `platform_changes_per_feature = 0` for such
  features and reviews any remaining platform gap as a named general
  primitive, never as a per-consumer binding/API. Mod-specific config/state
  schema lives in extension code; completeness of any sample extension
  (full Mars UI, full Kratos AttachEffect) or a preview/NuGet release is NOT
  an exit criterion for this gate.
- **G13 (Unified domain instance API):** the SDK domain handles
  (`Oreo.Extensions.Techno`, `Oreo.Extensions.House`, `Oreo.Extensions.ObjectType`
  and approved siblings) are the single approved mod-facing primary handle
  types; they expose generated read-only live properties and generated
  instance/extension methods for supported operations returning typed
  receipts/results. No second mod-facing `Bindings.Techno` type, no handwritten
  legacy method surface competing with generated methods, and no static proxy
  class with an explicit host parameter is required or advertised for normal
  mod code; API-shape tests/IntelliSense docs prove methods are discoverable
  on `Oreo.Extensions.Techno`/`House`/etc., runtime/ambient scope resolves the
  host, and unbound/closed scopes fail closed. Legacy void wrappers are
  replaced by generated typed-receipt methods (or forward to them; callers
  that ignore the return still compile after rebuild) and do not define a
  second method surface. `Bindings` handles/proxies are internal, hidden or
  `[EditorBrowsable(Never)]` low-level plumbing only.
- **G14 (Semantic enum and typed-reference fidelity):** every enum/flag/
  handle-backed public read property and operation parameter/result uses its
  approved semantic C# enum/handle type (e.g. `MissionType`/`VeterancyRank`/
  `ModifierStat`/`ModifierOp`/`ObjectId`/`HouseId`/`MapCell`/`AnimTypeId`),
  not raw wire bytes/ints/longs; generated docs/examples/IntelliSense show
  `tank.SetMission(MissionType.AreaGuard)` (never `SetMission(11)`);
  invalid/None/unknown enum values are rejected or reported through typed
  status, not silently cast; Raw wire codecs remain the only raw-integer
  layer. API-shape compile tests and reflection/docs checks enforce enum
  signatures for enum-backed operations/fields.
- **G15 (Source-extracted bulk coverage, zero hand enumeration of existing
  public data):** a source extractor reads Oreo public APIs/source metadata
  and existing registries and emits a generated inventory/schema covering all
  automatically discoverable public types/fields/getters/methods/enums/
  actions/hooks; the generator produces C#/Rust outputs for all of them in one
  run. Coverage report records raw discovered / auto-generated / overlay /
  deferred-unsupported counts. Adding an already-public/registered property
  or action requires only rerunning extractor+generator (no hand edit in
  `techno.rs`/`anim.rs`/operation `.rs`, C# bindings/methods, provider field
  maps, tests tables or docs). Handwritten domain model `.rs` count drops to
  zero or only a tiny non-replicating overlay; the previous 13-model/166-field
  hand list is deleted/replaced after extractor parity. Private/internal
  layout/unsafe mutators are excluded, not auto-exposed.

Until G2–G15 are met, the preview.2 read-only additions and hand-written verbs
remain experimental bootstrap APIs; documentation must say so and MUST NOT
present them as the complete general read/operation model or expand them
field by field/verb by verb.

### 8.1 Primary success measure: the next feature should not require a platform change

Kratos-style AttachEffect and Mars UnitFilterBar/SelectionHighlight/
BatchBoarding are **pressure tests and evidence**, not the deliverable
themselves. The primary outcome of a binding/extension-platform iteration is:

```text
inside already-supported semantic/operation/event/config/state/primitives:
  new feature = extension pack code/config only
  platform changes required = 0

new field with an existing exported source:
  adapter declaration/source + regenerate

new operation with an existing effect/queue/mechanism:
  OperationModel declaration + existing generic handler/registration + regenerate

new consumer of an engine-supported hook/event/decision:
  extension code using generated typed callback; no SDK patch

new genuinely missing engine behavior/data:
  deliver a reusable general primitive/provider (or defer); never a
  feature-named binding/API for one consumer
```

Review MUST therefore prioritise: (1) one canonical cross-language provider
and batch path, (2) generic operation/hook runtime boundaries, (3) generic
config/extension state, and (4) an explicit backlog of missing general
primitives. Completing a sample extension, rendering Mars UI, perfecting
AttachEffect variants, publishing preview.3 or shipping every possible
OperationModel entry are separate follow-up outcomes and MUST NOT displace the
platform-extensibility gates G2–G12 or be used to justify per-consumer
bindings/APIs.

## 9. Impact on existing docs and consumers

- `docs/ROADMAP.md`: the read-model/operation-model/generator/binding
  migration is the first P0; Slice 1 C1/Mars/AttachEffect work is gated on it
  rather than adding more manual points or manual public verbs.
- `docs/rfcs/0001-generic-extension-bindings.md`: keeps its product/RFC goals;
  its read-only binding implementation is constrained by this RFC.
- `docs/release-notes/0.1.0-preview.2.md`: label its read-only slice and C1
  alpha as bootstrap/experimental; next public preview should ship generated
  bindings.
- D21 narrow MVP, UI/rendering, checksum and release work are unaffected in
  status; they must not be used to justify adding manual read-only surface or
  manual public operation wrappers. D21’s existing GrantCredits is the seed
  `ReplicatedPlayerCommand` to migrate; future replicated operations must be
  modelled, implemented through the handwritten engine command pipeline and
  exposed through generated proxies.
- Package topology may evolve (generated binding assembly as part of the SDK
  package or a dedicated package); that packaging decision remains with SDK
  release review. The binding source, generated boundary and canonical R21
  public naming are mandatory now; the current `*Snapshot` names in the
  Phase-1 draft are provisional and MUST be renamed/mapped before any preview
  or consumer freezes them.
- The current Phase-1 `extensions/readmodel` Rust declarations are the intended
  extension-layer canonical contract home (R23), currently without a wired
  provider. Final declarations + the extension-layer provider/source-router
  stay outside engine core; engine core gets no binding annotations or
  per-field accessors. Public SDK/extension CI validates and regenerates
  generated artifacts/schema from this adapter-owned source; engine core
  remains unchanged.

## 10. One-line rule

**Read and call the complete curated semantic model through generated,
module-aligned bindings; never grow the public read or operation surface by
hand-adding another property, verb, id or packing rule in five files.**

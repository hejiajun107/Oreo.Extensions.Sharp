# ReadModel + Operation/EventModel generator (RFC 0002 Phase 1)

One Python-stdlib generator reads the annotated Rust contract crate
`extensions/readmodel/` and emits every mechanical layer of the dedicated
binding assembly. The canonical declarations are ordinary compilable Rust
types; the generator only reads doc-comment tags and never executes Rust.

## Commands

Run from the repository root:

```text
python tools/readmodel_gen/readmodel_gen.py                 # regenerate all checked-in outputs
python tools/readmodel_gen/readmodel_gen.py --check         # fail on any diff/missing/extra generated file
python -m unittest discover -s tools/readmodel_gen -p "test_*.py"
```

Optional path overrides for fixture runs: `--model-dir <dir>` (default
`extensions/readmodel/src`) and `--out-root <dir>` (default repository root).
`--root <dir>` changes both defaults.

## Inputs (single source of truth)

`extensions/readmodel/src/`

* `lib.rs` — `MODEL_VERSION` / `MODEL_MAJOR`, module declarations and
  re-exports.
* `ids.rs` — semantic handle newtypes (`/// @value <doc>`).
* `status.rs` — `ReadStatus` enum (`/// @enum <doc>`).
* domain modules `techno.rs`, `transport.rs`, `object_type.rs`, `art.rs`,
  `house.rs`, `weapon.rs`, `projectile.rs`, `anim.rs`, `superweapon.rs`,
  `map.rs`, `config.rs` — each starts with `//! @domain <module>` and declares
  `pub struct <Model> { ... }` snapshots whose fields carry
  `/// @id N <doc>` followed by exactly one
  `/// @source <kind>(<args>) <conversion>` tag. Field ids must be unique,
  contiguous from 0 in declaration order, and are append-only within a major.
  A non-status data field may add `/// @optional` after `@source`; it must then
  be immediately followed by a companion storage field
  `/// @status_of <field> <doc>` + `pub <field>_status: ReadStatus,`. Companion
  status storage is not an independent model field (no field id or `@source`).
  `@source` is the single source metadata declaration for each field: closed
  families `target`, `reader`, `type_field`, `art_presence`, `house_credits`,
  `constant`, `custom`, `deferred`, `computed`; closed conversions `identity`,
  `raw_i64`, `raw_u64`, `handle_u64`, `f64_bits`, `bool_nonzero`, `narrow_u8`,
  `narrow_u16`, `narrow_u32`, `narrow_i32`. Live-handle fields use
  `target(<field>) identity`; the shared `status` field uses
  `computed(status) identity`; fields with no exported generic engine read
  path use `deferred(<reason>)`, which always yields
  `ReadStatus.Unsupported` (never a silent zero).
* `provider.rs` — handwritten lightweight generic adapter (`EngineReadPort`,
  `Adapter`, `ValueSlot`, source/argument enums, conversion rules and the
  small custom-source registry). It is a closed source-family router, not a
  per-field provider trait/class. New fields using an existing source family
  require zero provider edits; genuine adapter-derived gaps register one small
  custom source function via `Adapter::register_custom`.
* Optional fields are explicit, never inferred: each carries `optional: true`
  in the schema, Rust `FieldSource.optional`, C# `FieldDescriptor.Optional`
  and the coverage docs. Generated Rust snapshots store the field's own
  `<field>_status: ReadStatus`; generated C# records and live handles expose
  `<Field>Status`. An optional read failure (for example `Unsupported` from a
  real Reader) stores the default value plus that non-Present status and does
  not abort the snapshot. Aggregate `status` is `Present` when all required
  fields succeed; a required failure keeps the existing all-or-nothing
  fallback and optional companion statuses then mirror that failure status.
* `operation_model/` — `mod.rs` (`OP_MODEL_VERSION` / `OP_MODEL_MAJOR`),
  `ids.rs` (`pub const NAME: u32 = N;` ids + ranges; operation/hook tags
  reference these constants by name), `common.rs` (shared newtypes/enums),
  `actions.rs` / `commands.rs` / `queries.rs` (`pub struct <Name>Op { ... }`
  with `@op`, `@class`, `@target`, `@schema`, `@receipt`, `@authority`,
  `@capability`, optional `@returns`; fields carry `@param <range>
  <required|optional=default>`), and `hooks.rs` (`@hook <ID> <Name>`,
  `@kind`, `@category` payload structs plus optional `<Name>HookResult`
  decision-result structs).

Handwritten code lives outside the generator inputs: the binding project's
`Oreo.Extensions.Bindings.csproj`, `extensions/readmodel/src/provider.rs`,
engine adapter ports/effect handlers, and handwritten contract tests.
`tools/readmodel_gen/fixtures/provider/` holds fixture-only adapter/handler
stubs used to prove that boundary.

## Outputs (checked in; every file is generated, never hand-edited)

| Output | Purpose |
| --- | --- |
| `specs/readmodel/readmodel.v1.json` | ReadModel machine schema, counts, canonical SHA-256 |
| `specs/readmodel/operation-model.v1.json` | Operation/EventModel machine schema, ids, guards, receipts, SHA-256 |
| `docs/generated/readmodel-coverage.md` | ReadModel field coverage tables |
| `docs/generated/readmodel-naming-map.md` | Central R21 naming map: Rust model -> canonical public live handle -> secondary `*Record` DTO, live-read vs point-in-time rules, public/internal surface |
| `docs/generated/operation-model-coverage.md` | Operation/command/query/hook coverage tables |
| `extensions/src/Oreo.Extensions.Bindings/Generated/Ids.g.cs` | Handle newtypes |
| `.../Generated/Status.g.cs` | `ReadStatus` enum |
| `.../Generated/<domain>/<Canonical>.g.cs` | Public canonical live handle (`Techno`, `House`, `ObjectType`, `MapCell`, ...): stable handle + generated read-only live properties + `ReadState()` / `ToRecord()` |
| `.../Generated/<domain>/<Canonical>Record.g.cs` | Public explicit point-in-time DTO (`TechnoRecord`, ...) + `internal` `<Record>Fields` id table |
| `.../Generated/ReadModelProvider.g.cs` | `internal` canonical handle runtime `ReadModelRuntime` (one-target reads via `ReadModelBatchRuntime`), unavailable-record factories, plus legacy test-only `IReadModelPort`/`FakeReadModelPort` scaffolding never installed or read by live handles |
| `.../Generated/ReadModelFillers.g.cs` | `internal` legacy test-only per-field router `ReadModelPortRouter`/fillers, retained for old mock tests; live SDK/handles do not route through it |
| `.../Generated/ReadModelBatch.g.cs` | S3 single live batch provider: closed numeric `ReadSourceFamily` / `ReadConversion` / `ReadValueKind` / target/field routes, `IBatchReadModelPort.ReadBatch`, `ReadBatchResult.FromWire`, `ReadModelBatchRuntime.BatchPort` installed once by the SDK router, `FakeBatchReadModelPort`, generated canonical one-target + multi-target batch builders/decoders, and public `ReadModelBatch` API. Both canonical live handles and `ReadModelBatch` use this one provider; the SDK maps requests to `OreoHostApi.ReadModel` and old hosts fail closed `HostUnavailable`. |
| `.../Generated/ModelDescriptors.g.cs` | `internal` `FieldDescriptor` / `ModelDescriptor` tables for every field |
| `.../Generated/ReadModelContractStubs.g.cs` | `internal` ReadModel + Operation contract checks, fake read/operation hosts |
| `.../Generated/Operations/Common.g.cs` | Shared operation enums, descriptors, argument guards |
| `.../Generated/Operations/Actions.g.cs` | LocalDeferredAction ids, typed requests/receipts/results, proxy + host boundary, descriptors |
| `.../Generated/Operations/Commands.g.cs` | ReplicatedPlayerCommand ids, request/receipt/result, submit proxy + host boundary, descriptors |
| `.../Generated/Operations/Queries.g.cs` | ReadQuery ids, request/result, query proxy + host boundary, descriptors |
| `.../Generated/Events/Hooks.g.cs` | Hook ids/descriptors, typed payload/result records and callback delegates |
| `extensions/readmodel/src/generated/mod.rs` | generated Rust module wiring |
| `extensions/readmodel/src/generated/source_table.rs` | generated Rust `FieldSource`/`MODEL_SOURCES` source metadata tables for every field |
| `extensions/readmodel/src/generated/snapshots.rs` | generated Rust snapshot fillers, collectors and batch collectors over the generic adapter |

Generated files carry a `DO NOT EDIT` header. The generator owns only the
files listed above plus the generated C# `Generated/` tree, the generated Rust
`extensions/readmodel/src/generated/` tree and `readmodel.v*.json` /
`operation-model.v*.json` schema dumps. Other files in `specs/readmodel/`
(notably the lead-owned `freeze-baseline.json`) are never read, rewritten or
deleted, and `--check` ignores them.

## Canonical public naming (RFC 0002 R21/R22)

* Rust `*Snapshot` names are internal contract names and are **never** emitted
  as public C# types. `CANONICAL_TYPE_NAMES` / `HANDLE_FIELDS` in the generator
  are the single naming map: `TechnoSnapshot -> Techno` + `TechnoRecord`,
  `HouseSnapshot -> House` + `HouseRecord`, `ObjectTypeSnapshot -> ObjectType`
  + `ObjectTypeRecord`, `MapCellSnapshot -> MapCell` + `MapCellRecord`, and so
  on for `Weapon`, `Projectile`, `Anim`, `SuperWeapon`, `ConfigSection`,
  `Transport`, `Art`. Generation fails on a missing mapping or any generated
  type-name collision; the architecture tests reject public `*Snapshot` types.
* A canonical live handle stores only its stable semantic handle field(s) and
  exposes generated read-only properties. Non-handle properties perform a live
  read of the current authoritative record at the access point; they are not
  cached. `ReadState()` / `ToRecord()` return the explicit `<Canonical>Record`
  point-in-time copy, which does **not** auto-update. Engine state changes
  continuously; read-only means no C# write authority, not immutable engine
  state. Writes go through generated operations/commands or hook decisions.
* Live reads and `ReadModelBatch` route through the one internal generic batch
  boundary `IBatchReadModelPort` / `ReadModelBatchRuntime.BatchPort` bound once
  by the SDK `HostReadModelRouter`; `HostBatchReadModelPort` forwards generic
  numeric requests to the appended `OreoHostApi.ReadModel` callback. A
  missing/old host (or no bound provider) returns `ReadStatus.HostUnavailable`
  with defaults and never falls back to legacy `Get`/`IniValue`. The legacy
  per-field `IReadModelPort`, `FakeReadModelPort`, `ReadModelPortRouter` and
  `ReadModelFillers` remain only as internal test scaffolding, are never
  installed by the SDK and are not referenced by canonical live reads. There
  is no per-model `IReadModelProvider` and no handwritten per-field provider
  boilerplate.
* All generator/test scaffolding is `internal`: `<Record>Fields`,
  `ModelDescriptor`, `FieldDescriptor`, `ReadModelDescriptors`,
  `ReadModelContract`, `ReadModelFillers`, `ReadModelPortRouter`,
  `ReadSlotReader`, `ReadSlotException`, `ReadSlotKind`, `ValueSlot`,
  `ReadTarget`, `ReadTypeField`, `ReadArtField`, `ReadConstantName`,
  `IReadModelPort`, `FakeReadModelPort`, `OperationContract`,
  `OperationDescriptor`, `ParamDescriptor`, `OperationGuards`, `HookDescriptor`,
  `*Ids`, `*Descriptors`, `*OpParams`, `Fake<Record>Host`,
  `FakeLocalActionHost`, `FakeReplicatedCommandHost`, `FakeReadQueryHost`.
  Public surface is limited to canonical live handles, `*Record` DTOs,
  semantic handles/`ReadStatus`, operation request/receipt/result records,
  operation host interfaces/proxies, hook payload/result records and callback
  delegates, and operation enums.

## Semantics encoded by generation

* `LocalDeferredAction` proxies return `<Name>OpReceipt` only: `Accepted` means
  queued for the next safe-point drain, never executed synchronously;
  `IsQueuedOnly` is generated `true`. `<Name>OpResult` describes the later
  safe-point outcome (`Executed`/`Refused`) and is not returned by the proxy.
* `ReplicatedPlayerCommand` proxies return a tentative `<Name>OpReceipt`
  (`IsTentative = true`); `Accepted` is not proof of execution. `Executed` /
  `Refused` are reported later by the authoritative engine path.
* `ReadQuery` proxies are synchronous and side-effect free, returning
  `<Name>OpResult(Value, Status, Detail)`.
* Argument guards (`OperationGuards.RequireNonZero` / `RequireRange`) cover
  declared targets and parameter ranges. Authorization, admission/capacity,
  queue/safe-point placement, ordering, replication and hook callsite/timing
  remain handwritten engine responsibilities.

## Phase 1 limitations

* The models are curated skeletons, not yet complete semantic coverage; the
  handwritten SDK/engine is not wired to generated proxies yet (Phase 2).
* R25/G11 Phase 1 delivers the extension-layer generic adapter, generated
  source tables/fillers, C# generic port and fixture/mock tests. It does not
  link a real engine port: `vera20k-core` currently exposes `ext_modules::Reader`
  / `read_sim_property` only as crate-private (`pub(crate)`), so a real adapter
  needs a separately reviewed small public generic Reader export (plus generic
  type/ART/house/config read exports where absent); no engine source is edited
  here. Fields without an exported path remain explicit `deferred`.
* Raw wire interop/layout assertions and Rust decode/validate/dispatch tables
  are not generated yet; only the semantic C# surface, descriptors, contract
  stubs, schema and docs are emitted.
* `ReplicatedDeterministicAction` and `PresentationOnly` exist in the
  execution-class vocabulary but are not yet accepted by the Phase 1
  generator.
* Strings/arrays and optional value payloads are not yet modelled. Per-field
  presence status is modelled only for fields explicitly declared `@optional`
  (currently Techno `turret_facing`, `door_open`, `animating`); required
  fields still use the all-or-nothing snapshot fallback.
* No engine binary is rebuilt and no real client is run by this chain.

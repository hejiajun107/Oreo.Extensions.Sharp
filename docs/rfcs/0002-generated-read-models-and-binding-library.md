# RFC 0002 — Generated read models and dedicated binding library

- **Status:** Accepted — mandatory architecture direction (2026-12-23). Supersedes
  further point-by-point expansion of read-only bindings.
- **Supersedes/constrains:** the read-only binding portion of
  [RFC 0001](0001-generic-extension-bindings.md) and the current Slice 1
  checklist in [ROADMAP.md](../ROADMAP.md).
- **Related:** preview `0.1.0-preview.2`, `Oreo.Extensions.Sdk`,
  `Oreo.Extensions.Sdk.Raw`, `Oreo/target debug/release` validation harness,
  Mars UI suite and Kratos-style `AttachEffect` consumer feedback.
- **Non-goal:** exposing raw Rust memory layouts, raw pointers, vtables or
  every private engine field (YRpp-style manual mirroring).

## 1. Decision

The read-only extension surface MUST become one generated binding chain:

```text
engine internals (Rust, unstable)
        │  handwritten engine adapter / provider
        ▼
Rust ReadModel contract modules (stable semantic snapshots; single source)
        │  generator (one schema/model → many outputs)
        ├── C# binding library `Oreo.Extensions.Bindings` (generated only)
        ├── ABI IDs / wire interop / Rust descriptors / layout assertions
        ├── generated SDK proxies or snapshot facades where mechanical
        └── generated contract/fake-host tests and API documentation tables
        ▼
handwritten thin semantic SDK (`Oreo.Extensions.Sdk`: verbs, ergonomics,
validation sugar, diagnostics) → mod extensions
```

The public binding library is a first-class, separately named project/assembly.
It is generated from the Rust ReadModel; it is not a folder of hand-written
`TypedApi.cs` accessors or a single giant `Abi.g.cs` / `ext_native.rs`.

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
- One canonical declared model; no second hand-written C# copy of field ids,
  offsets, accessor mappings, key tables or documentation tables.
- A dedicated generated C# binding assembly whose file/module structure
  mirrors the Rust ReadModel domain modules.
- Batch/snapshot access as the primary read path; individual convenience
  getters are optional generated sugar, not the only public surface.
- Deterministic status/missing/empty semantics and ABI layout checks generated
  from the same model.
- Any new simple field that uses existing engine data is declared once and
  regenerated; C# bindings, descriptors, contract stubs and docs update
  automatically.
- Engine internals stay free to refactor behind handwritten providers.

### Non-goals

- Exposing every private/internal field, pointer, cache, allocation, storage
  slot, vtable, or a direct mirror of Rust structs/`#[repr(C)]` engine memory.
- Auto-generating semantic gameplay verbs, D21 network command authorization,
  save migration policy, UI input policy or arbitrary C# business logic.
- Freezing the entire engine as a stable public ABI. The ReadModel is a
  curated, versioned **semantic** contract; changing it is deliberate and
  governed.
- Generating an all-in-one “universal" wrapper that hides missing engine data
  behind silent defaults.

## 4. Layer ownership

| Layer | Owner | Generation rule |
|---|---|---|
| Engine internals | engine developers | May refactor freely; not public layout |
| Engine adapter/provider | engine developers (handwritten) | Copies one object's/type's semantic values into ReadModel; must be deterministic, bounded and side-effect free |
| Rust ReadModel contract crate/modules | platform + engine review | Canonical source of field names/types/ids/status/docs; one semantic field declared once |
| ABI descriptors / wire interop / assertions | generator | Generated from ReadModel/model schema; never hand edited |
| `Oreo.Extensions.Bindings` (C# binding library) | generator | Entirely generated (apart from project metadata/license); reads, enums, ids, batch APIs, value views |
| `Oreo.Extensions.Sdk` typed facade | platform | Thin handwritten verbs/business sugar; may contain generated partials; MUST NOT re-declare field mappings or ids |
| Extension pack | mod author | Consumes typed SDK/bindings; never private engine access |

### Canonical model location (target)

A dedicated Rust contract crate (working name `oreo-ext-readmodel` or
`Oreo/ext-host/read_model`), with modules aligned to domains:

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
```

The exact crate name is an implementation detail; the **single source,
module-aligned, generated output** rules are not. The generator may read
annotated Rust definitions and emit a machine-readable schema; that emitted
schema is a checked build artifact, not a second hand-maintained source.

## 5. Normative rules

The following are MUST/MUST NOT requirements for every new change after this
RFC lands.

- **R1 — Freeze manual read-only expansion.** No new hand-written public
  read-only property, metadata key, passenger slot, ABI property id, fake-host
  mapping or contract-test stub may be added outside the generated model. The
  R86 point bindings are frozen **bootstrap/experimental** surface; they may be
  migrated, forwarded or removed according to this RFC, but not extended.
  Exceptions require a written architecture waiver with an expiry and must not
  become precedent.
- **R2 — Single canonical model.** A semantic read field is declared once in
  the Rust ReadModel (with type, stable id where applicable, presence/status
  rules and documentation). C# binding definitions must not be handwritten
  duplicates of that declaration.
- **R3 — Generate all mechanical layers.** One generator from the ReadModel
  MUST produce: C# binding structs/snapshots/enums/ids, batch query signatures
  or descriptors where mechanical, wire interop and layout assertions, Rust
  descriptor/dispatch tables where mechanical, generated contract/fake-host
  stubs, and API/doc coverage tables. Generated files carry a `DO NOT EDIT`
  header and CI fails if regeneration produces a diff.
- **R4 — Dedicated binding assembly.** C# consumers get read-only data through
  `Oreo.Extensions.Bindings` (or a small explicitly named successor generated
  project). Binding files are split by Rust ReadModel domain module; generated
  and handwritten code MUST NOT be mixed in one giant file. The semantic SDK
  references this assembly; it does not copy its fields/ids.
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
- **R9 — New-field workflow.** For a field backed by existing engine/provider
  data: edit the Rust ReadModel/provider, run the generator, commit generated
  C#/descriptors/tests/docs. It MUST NOT require hand edits in C#
  `TypedApi.cs`, Raw ids, Rust match arms for field ids, fake-host tables and
  docs in parallel. If new data requires a provider, that provider is the only
  new engine-side code, and it fills the same stable model.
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
- **R12 — Review gate.** A change that adds or changes a public read-only
  surface must show its ReadModel declaration and generated output. A PR that
  hand-adds a read-only property/id/key/roster slot is rejected by architecture
  review; an ABI append for a hand-written getter is not accepted as
  “generated ABI” evidence. CI must run generator `--check`, binding layout
  tests and the generated-add-a-field fixture.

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
- D21, UI, C1 read-only alpha bug fixes and release validation may continue
  within existing frozen surface; they MUST NOT add new manual read fields.
- Inventory existing read-only surface and consumers (41 OreoProperty ids, 12
  new props, 251–254, category5 keys, roster, C1 status enum/methods, existing
  Reader-backed properties) into a migration matrix with owners.

### Phase 1 — ReadModel + generator + binding library skeleton

- Create the Rust ReadModel contract crate/modules and the generator; establish
  generated schema dump and CI `--check`.
- Create `Oreo.Extensions.Bindings` generated C# project (or approved successor
  name) with domain-split generated files; wire generated layout/descriptor
  assertions. Raw wire interop may remain in generated `Sdk.Raw` beneath it.
- Establish a generator fixture test that adds one fixture-only field to a
  test model/provider, regenerates, and verifies C# binding + descriptor +
  doc table + contract stub all change with no manual secondary edits.

### Phase 2 — Migrate all current manual read bindings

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

### Phase 3 — Complete semantic coverage + split host modules

- Complete domain coverage/batch APIs (Techno/House/Type/ART/weapon/projectile/
  anim/SW/map/relations/C1 typed); add providers only for real missing engine
  data. Split `ext_native.rs` into `ext_host/` modules and move tests; no new
  code in monolith.
- Batch read/snapshot performance and dual-backend tests; status/overflow/lifetime
  tests; generated docs coverage.

### Phase 4 — Consumer proof and re-open feature slices

- Mars `UnitFilterBar` and `SelectionHighlight` must read their required
  data (groups/ART metadata/selection state) through generated bindings and
  run as real extension packs without any per-feature manually bound property;
  AttachEffect must use the generated type/weapon/warhead/object model and C1
  typed config; only then resume C2–C8 feature slices and a new preview whose
  public read-only binding surface is generated.
- No new consumer feature may be used as justification for reintroducing
  manual point bindings; if a semantic field is missing, extend the ReadModel
  and regenerate.

## 8. Acceptance gates (definition of done for this RFC)

- **G1 (Freeze):** RFC merged; ROADMAP/RFC0001/preview notes mark R86 bindings
  bootstrap/frozen; no new manual read fields/ids since freeze.
- **G2 (Generator exists):** Rust ReadModel → generated C# binding library +
  descriptors/assertions/docs/tests; generator `--check` in CI; no hand-edited
  generated files.
- **G3 (Migration parity):** all pre-existing read-only properties/keys/roster
  migrated with 0 behavior/status regressions; hand-written field maps removed;
  adding one simple fixture field requires only model/provider + regenerate.
- **G4 (Semantic breadth):** domain inventory approved and covered for core
  extension needs; batch snapshot API tested across NativeAOT/CoreCLR,
  missing/unsupported/overflow and large/zero handles; C1 typed gating meets
  Mars H1 including missing vs empty + epoch/reload.
- **G5 (Consumer proof):** at least one Mars UI feature and AttachEffect use
  generated bindings end-to-end without per-feature bindings; only then
  advertise the binding surface in a new preview.

Until G2–G5 are met, the preview.2 read-only additions remain experimental
bootstrap APIs; documentation must say so and MUST NOT present them as the
complete general read model or expand them field by field.

## 9. Impact on existing docs and consumers

- `docs/ROADMAP.md`: the read-model/generator/binding migration is the first
  P0; Slice 1 C1/Mars/AttachEffect work is gated on it rather than adding
  more manual points.
- `docs/rfcs/0001-generic-extension-bindings.md`: keeps its product/RFC goals;
  its read-only binding implementation is constrained by this RFC.
- `docs/release-notes/0.1.0-preview.2.md`: label its read-only slice and C1
  alpha as bootstrap/experimental; next public preview should ship generated
  bindings.
- D21 narrow MVP, UI/rendering, checksum and release work are unaffected in
  status; they must not be used to justify adding manual read-only surface.
- Package topology may evolve (generated binding assembly as part of the SDK
  package or a dedicated package); that packaging decision remains with SDK
  release review. The binding source and generated boundary are mandatory now.

## 10. One-line rule

**Read the complete semantic model through generated, module-aligned bindings;
never grow the public read surface by hand-adding another property in five
files.**

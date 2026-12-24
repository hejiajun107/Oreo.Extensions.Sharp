# RFC 0001 — Generic extension bindings for Oreo.Extensions.Sharp

- **Status:** Proposed / active design goal (2026-12-23)
- **Scope:** C# extension layer, SDK, source generator, native/CoreCLR bridge,
  host ABI additions needed to serve arbitrary extensions
- **Acceptance anchors:** a Kratos-style `AttachEffect` gameplay extension and
  the Mars UI extension suite (`UnitFilterBar`, `SelectionHighlight`,
  `BatchBoarding`)
- **Non-goal:** adding feature-specific engine APIs for individual extensions

> **Mandatory implementation constraint (2026-12-23):** read-only **and
> public operation/method** bindings are governed by
> [RFC 0002](0002-generated-read-models-and-binding-library.md). The
> `0.1.0-preview.2` point bindings, hand-written TypedApi/Host verbs/actions
> and D21 GrantCredits prototype are bootstrap/experimental and frozen for
> expansion. Read data, operations/commands, hook/event/decision signatures
> and typed config schema MUST be declared once in the Rust semantic
> ReadModel/OperationEventModel and rendered through one generator into a
> dedicated, module-aligned C# binding library; no more hand-written public
> read-only properties/keys/ids or hand-written method wrappers/raw packing/
> hook signatures may be added in `TypedApi.cs`, `ext_native.rs`,
> `extension_ini.rs`, harnesses or docs. Generated public operations do not
> remove handwritten engine effects, authorization, replication, ordering or
> callsite/timing responsibilities. Public mod-facing generated members keep
> canonical engine/SDK domain names (`Techno`, `House`, `ObjectType`,
> `MapCell`, ...); blanket `*Snapshot` names are not the primary API.
> "Read-only" is a C# access boundary, not engine immutability: the engine
> mutates state continuously, live reads see current authoritative values,
> and writes go through generated operations/commands or decisions; explicit
> batch/point-in-time DTOs are secondary (`*Record`/`*Data`).
> Per RFC 0002 R23/R24 the canonical model and provider live together in an
> **extension-layer adapter crate/module outside Oreo engine core** (one
> authored declaration/provider, not a second model in engine or SDK);
> engine core is not annotated or modified for bindings, and generated
> C# schema/bindings come from this extension-layer adapter-owned source.
> Per R26/G12 the primary outcome is extensibility, not sample completeness:
> within the supported read/operation/event/config/state/primitives surface,
> new features must be implementable by changing only the extension pack
> (C#/INI/schema/scripts), with zero edits to engine core, bridge, SDK,
> Bindings, generators or public ABI/ID tables. Scoped AttachEffect/Mars
> proofs and preview.3 are evidence/follow-up, not blocking feature-parity
> deliverables; missing capabilities must be reported as reusable general
> primitives, never feature-named bindings.
> Per R27/G13, the SDK domain handles such as `Oreo.Extensions.Techno` are the
> sole mod-facing primary types, exposing generated read properties and
> generated instance operations returning typed receipts/results; generated
> `Bindings.Techno` handles and static proxies taking a host/port argument are
> internal/hidden plumbing, not normal mod-author API.
> Per R29/G15, engine-existing public fields/methods must be extracted from
> Oreo source/public APIs and existing registries into a generated bulk
> model; hand-enumerating them in `readmodel/src/*.rs` (the current domain
> files are legacy transition debt) is forbidden as the target architecture.
> Handwriting is limited to a thin semantic overlay, genuinely new providers/
> complex effects and tests; one extractor+generator run fills all
> automatically discoverable public classes/members.
> Per R28/G14, enum/flag/handle-backed public fields and operations use
> semantic C# types (e.g. `MissionType`/`VeterancyRank`/`ModifierStat`/
> `ModifierOp`/handles), never raw wire integers; the corrected call is
> `tank.SetMission(MissionType.AreaGuard)`, not `tank.SetMission(11)`.

## 1. Why this RFC exists

The preview SDK proved several mechanisms: C# components can be loaded through
NativeAOT and CoreCLR packs, presentation overlays can run locally, typed INI
values and extension fields exist, and a narrow engine-owned UI command
(`GrantCredits`) can be replicated through the game command channel.

Those mechanisms are not yet a general extension platform:

- The managed object surface is narrow and hand-written (opaque `Techno` and
  `House` handles plus a fixed `Get` whitelist). Data the engine already owns —
  type/ART metadata, passenger rosters, capacities, relationships — is not
  reachable from C# in a general way.
- There is no official reader for **functional** INI sections (settings that
  belong to a feature rather than to a game type).
- There are no general local-selection, image-drawing, per-object brightness,
  pointer-gesture or authoritative-player-command bindings.
- C# callbacks are effectively local presentation/frame-end callbacks; there is
  no general simulation-side extension module model with persistent state,
  events and contribution to authoritative calculations.
- Adding a capability has often meant hand-writing another SDK facade plus host
  glue. The engine may already implement the underlying data while C# cannot
  reach it.

The result is that writing real extensions — a Kratos-style `AttachEffect`, or
the Mars UI suite — would require per-feature engine changes. That is the
failure mode this RFC rejects.

## 2. Principle: general bindings, not feature APIs

> Adding a new extension feature should change only extension code and data
> (C# / INI / manifest / docs / packages). The engine and the SDK should not
> need a new feature-specific API for every new extension feature.

A capability belongs in the platform when it is a **general mechanism** usable
by arbitrary extensions:

- object/type model and relationships;
- final rules/ART data;
- functional INI configuration;
- local selection, image/assets, drawing and redraw;
- pointer/keyboard gesture input;
- generic authoritative commands/tasks;
- simulation-side module state, events, calculation contributions and
  lifecycle.

A capability belongs in the extension when it is **policy or composition**:

- layout, grouping, visual curves, slice/9-grid rendering, gesture state
  machines, allocation algorithms, previews and feature-specific settings.

If a feature appears to need new engine code, first try to express it as a
composition of existing general primitives. If a genuinely new *class* of
capability is missing, add it once as a general primitive with a clear
permission level and test it against more than one consumer; never add a hook
named after one extension feature.

## 3. Binding model

### 3.1 One declared object model, generated glue

Bindings are declared in one versioned schema/object model (extending the
existing ABI declaration tooling where practical). From that single source we
generate, where mechanical:

- IDs, enums, result codes, handle/reference types;
- C ABI DTO/wire structs, size/offset assertions and layout tests;
- Rust dispatch glue for plain property getters and simple commands;
- C# strongly typed proxies and read-only accessors;
- key tables and documentation.

The generator never guesses semantics from field names. Relationships and
side-effecting operations are explicit declarations backed by hand-written
semantic implementations in the host.

### 3.2 Permission levels

Every binding declares what it may touch:

| Level | Meaning | Examples |
|---|---|---|
| **Read-only** | observes authoritative or local state without changing it | type ID, ART strings, health, passenger roster, capacity, `SizeLimit` |
| **Relation query** | runs existing engine semantics without mutation | `CanEnter(unit, transport)` |
| **Local presentation** | affects only this client, never simulation or checksum | selection highlight, drawn tint, overlay nodes, image blit |
| **Local interaction** | consumes local input / changes local UI or selection only | pointer gesture stream, local selection filtering |
| **Authoritative extension** | deterministic simulation state and callbacks on every peer | per-object extension state, logic tick, damage/fire events, modifier contributions |
| **Authoritative command** | requests a gameplay action through the engine's command authority | enter/board transport, move, ability activation |
| **Hook** | bounded interception/contribution at a declared engine stage | brightness/redraw, damage or stat modifier stage |

Local presentation code must never be able to masquerade as authoritative
simulation. Authoritative modules must be deterministic, hashed/serialized and
replicated or lockstep-consistent exactly like native simulation state.

### 3.3 Language/runtime boundary

NativeAOT and CoreCLR packs share the same object model and generated proxies.
The CoreCLR bridge forwards the same additive tables; there is no separate
reflection/private-memory path for CoreCLR. Pack loading remains fail-closed on
ABI mismatches.

## 4. Required general primitives

### C1 — Functional INI source (highest common prerequisite)

A read-only API for extension-owned feature sections, e.g. settings under a
namespaced section, loaded from the final merged rules/INI source with:

- deterministic resolution order, includes and map overrides;
- distinction between **missing key** and **explicit empty value**;
- type/range validation with typed errors;
- documented scenario/epoch reload semantics and lifetime of values;
- no file-system scanning by the extension and no private engine reads.

*Implementation status (Round 86, alpha partial):* the first read-only slice
is available for raw-string extension feature sections under the reserved
`[Oreo.Extensions.<...>]` rules namespace. The engine retains them under
extension INI category 4, keyed by FNV-1a 64-bit of the ASCII-lowercased full
section name, and the SDK exposes `ExtensionContext.TryReadFeatureIni` over the
existing Host `IniValue` callback (no Host API/ABI layout change). Values are
the final merged non-empty raw strings; the missing-vs-explicit-empty
distinction, typed/range validation and scenario/epoch reload semantics listed
above are still pending. This slice does not complete C1.

### C2/C7 — General object/type model and read-only relations

- Stable object references/handles with validation; type/rule references.
- General read-only properties for objects, types, weapons, warheads,
  buildings and rules/ART metadata (string IDs and final parsed values).
- Passenger/transport model: roster/member handles, counts, capacity,
  `SizeLimit`, remaining space, and relation queries backed by the engine's
  real `can_enter_transport` semantics.
- Query results are explicit about viewpoint/visibility where relevant.

### C3 — Local selection model

- Enumerate the local player's selected objects in a stable order.
- Read-only selection-change observation.
- Engine operations to locally retain/cancel selection of chosen own objects
  without affecting other players or authoritative simulation.

### C4 — General image/assets and local drawing

- Resolve and load game images (e.g. cameo sources) through an official cache,
  with explicit missing-asset fallback and no private file parsing by the
  extension.
- General local drawing primitives: solid/tinted rectangles, bitmaps/textures,
  text; proper lifecycle and redraw invalidation.
- 9-grid slicing, borders, layout and color decisions belong to the extension.

### C5 — Per-object presentation hooks

- Read-only per-object render state and a general brightness/tint contribution
  hook at declared world draw stages (SHP/VXL/Anim, etc.), plus redraw request.
- Extensions compute curves/suppression/trackers themselves.
- Hooks must not write permanent lighting or simulation caches.

### C6 — Raw pointer gesture routing

- Local pointer press/move/release/cancel (and modifiers/buttons), with
  coordinates in a documented space and hover/focus/capture semantics.
- Extensions own long-press thresholds, drag rectangles, cancellation and
  previews; non-consumed input keeps stock behaviour.

### C8 — General authoritative player command channel

- A general way for extension UI to submit existing engine player commands
  (or bounded generic extension commands where appropriate) with:
  permission/owner checks, deterministic ordering, dedupe, capacity/backpressure,
  typed receipts, replay/save semantics and multiplayer replication.
- `GrantCredits` remains a test-only slice proving the channel mechanics; it is
  not a general command API and does not support boarding or arbitrary gameplay.

### S — Simulation extension module runtime (AttachEffect prerequisite)

A general simulation-side extension surface, not only FrameEnd callbacks:

1. **Module lifecycle**: C# modules attach to declared type/object scopes and
   receive deterministic logic-tick/lifecycle callbacks at defined simulation
   phases.
2. **Persistent extension state**: namespaced typed per-object/per-type state
   owned by extensions, included in simulation serialization, state hash,
   save/load and replay; stable identity across remaps/epochs.
3. **Events**: deterministic fan-in for damage, fire, kill/remove, spawn,
   transport enter/exit, timers and other declared simulation events.
4. **Contribution/interception pipeline**: generic declared calculation stages
   (damage, armor, firepower, ROF, speed, cloak/decloak, tint, etc.) where
   extensions contribute values/flags under deterministic ordering. Engine code
   calls generic stage evaluators; extension code owns the values.

These are mechanisms; `AttachEffect` is the first demanding client used to
prove that they are sufficient.

## 5. Acceptance test A — Kratos-style AttachEffect

A feature author must be able to implement, **without Rust changes in Oreo**,
a data-driven effect that for example:

- attaches to a unit when hit by a configured warhead and/or fired weapon;
- stores per-object stacks, sources and remaining duration in extension state;
- applies firepower, armor, speed and ROF modifiers through the generic
  contribution stages;
- creates/attaches timed animations owned by the target and removes them on
  expiry/death with offsets;
- reacts to damage/fire/kill events and supports local tint presentation;
- behaves identically in single-player, real muted twin LAN, replay, save/load,
  NativeAOT and CoreCLR.

The effect definitions are configuration/extension code. Engine work is allowed
only for reusable general stages/runtime missing from the platform, and each
such addition must be exercised by at least a second generic consumer or a
focused contract test demonstrating it is not AttachEffect-specific.

**Fail condition:** implementing the effect requires new AttachEffect-named or
effect-specific engine hooks, or a new engine patch for each effect type.

## 6. Acceptance test B — Mars UI suite

Mars (`Oreo.Extensions.Mars`, separate repository) already implements pure
settings/state-machine cores for its first UI features. It must be able to wire
real components using only published SDK packages and the general host
primitives:

| Mars feature | Uses platform primitives | Mars owns |
|---|---|---|
| Unit filter bar | type metadata (`GroupAs`, hidden/insignificant flags, cameo sources), local selection enumeration/filter, image loading/drawing | grouping, layout, 9-grid composition, priority, click policy, presenter |
| Selection highlight | selection observation, object visibility/cloak/shield/iron-curtain read-only state, per-object brightness hook + redraw | pulse curve, brightness math, suppression rules, tracker |
| Batch boarding | raw pointer gestures, object/type capacity/`SizeLimit`/`CanEnter`, generic authoritative enter-transport command | threshold/freeze state machine, drag rectangle, allocation algorithm, preview, submission policy |

**Fail condition:** Mars needs a feature-named host API, private-memory access,
local simulation edits, or rocks added to Oreo for each new UI feature.

## 7. Configuration, packaging and versioning

- Functional INI API C1 is shared by all Mars features and AttachEffect
  definitions.
- SDK and generator are shipped as preview NuGet packages
  (`Oreo.Extensions.Sdk`, `Oreo.Extensions.Generators`) with documented version
  and engine-ABI compatibility mapping.
- Native/CoreCLR bridges and ABI additions are versioned; frozen host tables
  stay additive/unchanged unless a new reviewed version is required.
- Public source builds and clean consumer builds must not require retail assets
  or a private engine worktree. Real-runtime validation uses a separately
  obtained engine and test assets.

## 8. Delivery slices

1. **Open-source and package foundation** (this repository): license, public
   docs, build/pack CI, preview packages and a clean `PackageReference`
   consumer.
2. **C1 functional INI + read-only object/type/passenger bindings**, generated
   from a declared model; validated against Mars' already-written strict INI
   contract loader and read-only selection features.
3. **Local selection, drawing and brightness hooks**; Mars first two features
   wire real UI without engine changes.
4. **Raw pointer gestures + generic authoritative command**; Mars batch
   boarding and other UI actions wire through stock/general commands.
5. **Simulation extension module runtime** (state, events, contribution
   pipeline, animation/lifecycle); Kratos-style `AttachEffect` proof.
6. Harden compatibility, performance, save/replay/multiplayer determinism and
   documentation; add further features as extension-only changes to keep the
   architecture honest.

Detailed near-term work is tracked in [ROADMAP.md](ROADMAP.md).

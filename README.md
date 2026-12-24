# Oreo.Extensions.Sharp

**C# extension SDK, source generator and NativeAOT/CoreCLR pack tooling for Oreo.**

This repository is the public home of the C# extension layer: the managed SDK
that extension authors compile against, the Roslyn generators that emit pack and
ABI glue, the native/CoreCLR bridge sources, ABI definitions and runnable sample
packs.

> **Project status: preview / experimental.** The SDK is under active
> development. APIs, generated ABI surface and packaging may change between
> preview releases. See [Roadmap](docs/ROADMAP.md) and the
> [generic extension bindings RFC](docs/rfcs/0001-generic-extension-bindings.md).
>
> **Binding direction (2026-12-23):** the preview.2 point read bindings,
> hand-written TypedApi/Host verbs/actions, C1 alpha and D21 GrantCredits are
> bootstrap/experimental and **frozen for expansion**. Further read-only data
> **and public operation/method bindings** must not be added by hand; they
> move to one generated Rust semantic ReadModel + Operation/EventModel →
> dedicated domain-aligned C# binding library (`Oreo.Extensions.Bindings`)
> chain. Generated methods only cover public signatures/types/protocol and
> mechanical validation; engine effects, authorization, network replication
> and hook timing remain handwritten. Public mod-facing names keep the
> canonical domain names (`Techno`, `House`, `ObjectType`, `MapCell`, ...);
> generated read-only properties/methods live on those domain types rather
> than blanket `*Snapshot` primary classes, and read-only means C# observes
> engine-mutated state without raw write authority (writes use generated
> operations/commands). Per RFC 0002 R23/R24, the canonical declarations and
> provider live together in an **extension-layer adapter crate/module**
> (outside Oreo engine core), not in engine source and not as a second
> hand-maintained model. Engine core types are not annotated, restructured or
> given per-field accessors for bindings. The extension adapter reuses
> engine-exported Reader/rules/ART/config APIs via a generic source-descriptor
> table and generated snapshot fillers—NOT a hand-written per-field provider
> trait/class; existing-source fields need zero provider code and only
> genuinely new adapter-derivable semantics register one custom source
> function inside the adapter.
>
> **Success measure (RFC 0002 R26/G12):** inside the covered semantic/
> operation/event/config/state surface, a new extension feature must be
> implementable by changing only its extension pack (C#/INI/schema/scripts)—
> zero edits to Oreo engine core, SDK, Bindings, generators or public ABI/ID
> tables. Adding an existing-source field is a declaration + regenerate;
> adding an existing-mechanism operation is an OperationModel declaration +
> reused generic handler/registration + regenerate; supported hooks expose
> generated typed callbacks; mod-specific config/state schemas live in mod
> code. AttachEffect, Mars UI and preview.3 are pressure tests/follow-up
> product work, not completion criteria; any remaining platform gap is
> reported as a missing reusable general primitive, never a feature-named
> binding. **Instance API shape (R27/G13):** the SDK domain handles
> `Oreo.Extensions.Techno`, `Oreo.Extensions.House`,
> `Oreo.Extensions.ObjectType` (and approved siblings) are the **sole
> mod-facing primary types**, carrying generated read-only properties and
> generated instance methods returning typed receipts/results. Generated
> `Bindings.Techno`/`House` handles and static proxy classes taking host/port
> arguments are internal/hidden runtime plumbing, not normal mod-author API;
> mod code imports `Oreo.Extensions` and writes `tank.Heal(50)` etc directly.
> **No hand-enumerated model (R29/G15):** automatically discoverable public
> engine types/fields/getters/methods/enums/actions/hooks are extracted from
> Oreo source/public APIs and existing registries into a generated bulk
> model; they must not be hand-copied into `readmodel/src/techno.rs`/
> `anim.rs`/etc. The current handwritten domain `.rs` files are frozen legacy
> transition debt to be replaced after extractor parity; handwriting is only
> a thin semantic overlay, genuinely new non-public providers/effects/complex
> handlers and tests. Source extraction must exclude private/unsafe internals
> and report unsupported gaps honestly.
> Enum/flag/handle-backed fields and methods use semantic C# types
> (`MissionType`, `VeterancyRank`, `ModifierStat`, `ModifierOp`, `ObjectId`,
> `HouseId`, `MapCell`, `AnimTypeId`, ...), never raw wire integers; write
> `tank.SetMission(MissionType.AreaGuard)`, not `tank.SetMission(11)`
> (R28/G14). Raw numeric ids belong only in generated Raw ABI/wire codecs.
> **Implemented primary-handle slice (Wave 4):** `Oreo.Extensions.Techno` and
> `Oreo.Extensions.House` are partial primary handles whose generated read-only
> live properties (`tank.Health`, `tank.Cell`, `tank.Owner`, `tank.Mission`,
> `tank.Rank`, `house.Credits`, ...) and generated typed-receipt instance
> methods live in the SDK (`Generated/Operations/DomainOperations.g.cs`).
> Normal mod code imports `Oreo.Extensions` only and writes `tank.Heal(50)`,
> `tank.Damage(10)`, `tank.SetMission(MissionType.AreaGuard)`,
> `tank.SetOwner(house)`, `house.AddMoney(100)`, `house.GrantCredits(100)` etc
> with no host, port or proxy argument. Generated operations resolve the host
> from the ambient operation/read scope (closed, unbound, foreign or ambiguous
> scopes return typed `Refused` receipts without a host callback). Generated
> `Bindings.*` handles and `LocalActionProxy` / `ReplicatedCommandProxy` /
> `ReadQueryProxy` are marked `[EditorBrowsable(Never)]` low-level plumbing.
> The three `ExtensionContext`-level actions (`SetVariable`, `CreateObject`,
> `DetonateWarhead`) remain handwritten wrappers, and `ObjectType` live reads
> are not yet a primary handle; see
> `docs/generated/operation-model-coverage.md` for the exact surface and audit.
> See
> [RFC 0002](docs/rfcs/0002-generated-read-models-and-binding-library.md) and
> the P0 gate in [Roadmap](docs/ROADMAP.md).

## What is in this repository

| Path | Contents |
|---|---|
| [`extensions/src/Oreo.Extensions.Sdk`](extensions/src/Oreo.Extensions.Sdk) | Managed SDK: typed API, object/type/object-extension attributes, UI framework, ABI mirrors |
| [`extensions/src/Oreo.Extensions.Generators`](extensions/src/Oreo.Extensions.Generators) | Roslyn source generator and analyzer for runtime packs |
| [`extensions/src/Oreo.Extensions.Sdk.Raw`](extensions/src/Oreo.Extensions.Sdk.Raw) | Raw generated ABI bindings (packed inside the SDK package) |
| [`extensions/samples`](extensions/samples) | Sample components, NativeAOT/CoreCLR packs, manifests and test-only probes |
| [`ext-coreclr-bridge`](ext-coreclr-bridge) | Native hostfxr bridge for CoreCLR extension packs (Rust cdylib) |
| [`ext-native`](ext-native) | Native extension host ABI crate and layout probe (Rust) |
| [`tools/abi_gen`](tools/abi_gen) and [`specs/abi`](specs/abi) | Single-source ABI generator, schema and compatibility matrix |
| [`specs/api`](specs/api) | Extension API declaration schema |
| [`upstream-wasm-sdk`](upstream-wasm-sdk) | Clean-room reference material for the Vera20k wasm SDK (own MIT license) |
| [`docs`](docs) | Public documentation, architecture RFCs and roadmap |

The Oreo game engine and retail game assets are **not** in this repository.

## Requirements

- [.NET SDK 10](https://dotnet.microsoft.com/) (`net10.0` SDK and runtime; NativeAOT packs also need the C++ build tools on Windows x64).
- Rust stable (only when building `ext-coreclr-bridge` or `ext-native`).
- A compatible Oreo engine runtime to load and run packs. The engine is
  distributed separately; this preview is validated on Windows x64.

## Build from source

```powershell
# Managed SDK / raw ABI / generators
dotnet build extensions/src/Oreo.Extensions.Sdk/Oreo.Extensions.Sdk.csproj -c Release
dotnet build extensions/src/Oreo.Extensions.Generators/Oreo.Extensions.Generators.csproj -c Release

# A pure-managed sample component (no native runtime needed)
dotnet build extensions/samples/UiOverlayDemo/UiOverlayDemo.csproj -c Release

# NativeAOT test pack (Windows x64)
dotnet publish extensions/samples/Pack.UiOverlay/Pack.UiOverlay.csproj -c Release -r win-x64

# CoreCLR native bridge (Rust)
cargo build --release --manifest-path ext-coreclr-bridge/Cargo.toml
```

## Preview NuGet packages

The preview packages are produced from this repository with `dotnet pack` and
are intended to be consumed as `Oreo.Extensions.Sdk` and
`Oreo.Extensions.Generators` (the generator is delivered as an analyzer).
See [Getting started](docs/getting-started.md#packages) for the exact commands
and a clean consumer example. A public package feed is not yet announced; until
then use a local feed produced from this repository.

## Extension model in one minute

A typical extension has two parts:

1. **A component assembly** defining typed extensions, events and UI logic with
   the SDK attributes and base classes.
2. **A thin pack project** that references the component and the generator:

```xml
<ItemGroup>
  <PackageReference Include="Oreo.Extensions.Sdk" Version="0.1.0-preview.2" />
  <PackageReference Include="Oreo.Extensions.Generators" Version="0.1.0-preview.2"
                    OutputItemType="Analyzer" ReferenceOutputAssembly="false" PrivateAssets="all" />
</ItemGroup>
```

The generator emits the native/runtime entry points and ABI glue for the chosen
backend. See the samples for complete NativeAOT (`Pack.UiOverlay`,
`Pack.UiGrantDemo`) and CoreCLR (`Pack.CoreClr.UiGrantDemo`) projects.

## Direction

Oreo.Extensions.Sharp is being built so that **adding an extension feature does
not require adding feature-specific hooks to the game engine**. The platform
provides general-purpose object/type data, configuration, selection, drawing,
input and simulation-extension primitives; extensions compose them in C#.
Extensibility is evaluated against demanding real features, including a
Kratos-style `AttachEffect` and the Mars UI extension suite. Read the
[RFC](docs/rfcs/0001-generic-extension-bindings.md) for the architecture,
acceptance gates and current gaps.

The first code iteration of that goal is
[`extensions/samples/AttachEffectDemo`](extensions/samples/AttachEffectDemo):
a compile-verified per-object timed-effect tracer built only from public SDK
primitives. Its known gaps are tracked in
[docs/attach-effect-tracer.md](docs/attach-effect-tracer.md).

## Contributing and security

- [Contributing](CONTRIBUTING.md)
- [Security policy](SECURITY.md) — please report vulnerabilities privately.
- [Code of conduct](CODE_OF_CONDUCT.md)

## License

[MIT](LICENSE). Third-party reference material in `upstream-wasm-sdk/` retains
its own MIT copyright notice; see [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md).

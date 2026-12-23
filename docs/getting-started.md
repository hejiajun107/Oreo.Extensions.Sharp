# Getting started

This guide covers building the SDK, producing preview packages and compiling a
consumer without access to the engine repository.

## 1. Build from source

Requirements: .NET SDK 10. On Windows x64, NativeAOT publishing also requires
Visual Studio C++ build tools and the Windows SDK. Rust stable is only needed
for the native bridge crates.

```powershell
dotnet build extensions/src/Oreo.Extensions.Sdk/Oreo.Extensions.Sdk.csproj -c Release
dotnet build extensions/src/Oreo.Extensions.Generators/Oreo.Extensions.Generators.csproj -c Release
dotnet build extensions/samples/UiOverlayDemo/UiOverlayDemo.csproj -c Release
```

A pure-managed component is a class library targeting `net10.0` that references
the SDK and the generator:

```xml
<ItemGroup>
  <ProjectReference Include="...\Oreo.Extensions.Sdk.csproj" />
  <ProjectReference Include="...\Oreo.Extensions.Generators.csproj"
                    OutputItemType="Analyzer" ReferenceOutputAssembly="false" />
</ItemGroup>
```

See `extensions/samples/UiOverlayDemo` and `UiGrantDemo` for component code.
Runtime packs are separate thin projects with `OreoExtensionRuntime=true` and a
`OreoExtensionBackend`; see `Pack.UiOverlay` (NativeAOT) and
`Pack.CoreClr.UiGrantDemo` (CoreCLR).

## 2. Build the CoreCLR bridge

```powershell
cargo test --manifest-path ext-coreclr-bridge/Cargo.toml
cargo build --release --manifest-path ext-coreclr-bridge/Cargo.toml
# Output: ext-coreclr-bridge/target/release/oreo_coreclr_bridge.dll
```

The bridge is experimental and currently validates the optional single-pack
UI-command binding path. A compatible Oreo runtime loads it together with a
managed CoreCLR pack.

## Packages

<details open>
<summary>Preview package layout (0.1.0-preview.2)</summary>

- **`Oreo.Extensions.Sdk`** — managed runtime package. It bundles
  `Oreo.Extensions.Sdk.dll` and `Oreo.Extensions.Sdk.Raw.dll` so consumers do
  not need a separate Raw package reference.
- **`Oreo.Extensions.Generators`** — Roslyn generator delivered as an analyzer
  under `analyzers/dotnet/cs`; reference it with
  `OutputItemType="Analyzer" ReferenceOutputAssembly="false" PrivateAssets="all"`.

No package has been announced on nuget.org yet. Produce preview packages
locally:

```powershell
dotnet pack extensions/src/Oreo.Extensions.Sdk/Oreo.Extensions.Sdk.csproj -c Release -o artifacts/packages
dotnet pack extensions/src/Oreo.Extensions.Generators/Oreo.Extensions.Generators.csproj -c Release -o artifacts/packages
```

A clean consumer project can then use a `nuget.config` with
`artifacts/packages` as a local source and reference the packages **without**
project references into this repository. `dotnet restore` must resolve both
packages and the generator must appear as `analyzers/dotnet/cs/Oreo.Extensions.Generators.dll`
in the `.nupkg`.

</details>

## 3. Runtime packs and manifests

Pack projects reference a component project and set generator-visible
properties, for example:

```xml
<PropertyGroup>
  <OutputType>Library</OutputType>
  <PublishAot>true</PublishAot>
  <NativeLib>Shared</NativeLib>
  <AssemblyName>OreoPack.UiOverlay</AssemblyName>
  <OreoExtensionRuntime>true</OreoExtensionRuntime>
  <OreoExtensionBackend>nativeaot-component</OreoExtensionBackend>
</PropertyGroup>
```

CoreCLR thin packs use `OreoExtensionBackend=coreclr` and reference the managed
component. The generated runtime ID is derived from `AssemblyName`; a manifest
`extensions/samples/manifest*.json` declares how the host loads a pack.

The Oreo engine runtime is not included here. Real-client validation requires a
compatible engine and legally obtained game data.

## Next reading

- [Architecture RFC 0001](rfcs/0001-generic-extension-bindings.md)
- [Roadmap](ROADMAP.md)
- [ABI schema and compatibility](../specs/abi/README.md)
- [Extension API declaration schema](../specs/api/oreo-ext-api-v0.json)

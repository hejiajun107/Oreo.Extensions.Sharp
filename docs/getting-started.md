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
<summary>Preview package layout (0.1.0-preview.3, local packages)</summary>

`0.1.0-preview.3` is the current local preview version in both package project
files. No package has been published or announced on nuget.org yet; the
packages below are produced locally from this repository and are not a public
feed or a stable API promise.

- **`Oreo.Extensions.Sdk` `0.1.0-preview.3`** — managed runtime package. It
  bundles three assemblies under `lib/net10.0`:
  `Oreo.Extensions.Sdk.dll`, `Oreo.Extensions.Sdk.Raw.dll` and
  `Oreo.Extensions.Bindings.dll`. It declares no NuGet package dependencies, so
  consumers do not reference separate Raw or Bindings packages.
- **`Oreo.Extensions.Generators` `0.1.0-preview.3`** — Roslyn generator delivered
  as an analyzer-only package (`analyzers/dotnet/cs/Oreo.Extensions.Generators.dll`,
  no `lib/` runtime assembly). Reference it with
  `OutputItemType="Analyzer" ReferenceOutputAssembly="false" PrivateAssets="all"`.

The package metadata lives in
`extensions/src/Oreo.Extensions.Sdk/Oreo.Extensions.Sdk.csproj` and
`extensions/src/Oreo.Extensions.Generators/Oreo.Extensions.Generators.csproj`
(`Version`, `PackageLicenseExpression=MIT`, public repository URL,
`SuppressDependenciesWhenPacking=true`). The Raw and Bindings projects are
`IsPackable=false`; their assemblies ship inside the SDK package.

Produce the version-matched local packages with either:

```powershell
dotnet pack extensions/src/Oreo.Extensions.Sdk/Oreo.Extensions.Sdk.csproj -c Release -o artifacts/packages
dotnet pack extensions/src/Oreo.Extensions.Generators/Oreo.Extensions.Generators.csproj -c Release -o artifacts/packages

# Or the wrapper used by the package-only LOOP-0 sample; it checks the expected
# entries in each .nupkg and defaults to artifacts/round86/mars/loop0/packages:
pwsh -NoProfile -File tools/local_pack/build-local-packages.ps1
```

A clean consumer project can then use a `nuget.config` with only its local
package directory as the package source and reference the packages **without**
project references into this repository:

```xml
<ItemGroup>
  <PackageReference Include="Oreo.Extensions.Sdk" Version="0.1.0-preview.3" />
  <PackageReference Include="Oreo.Extensions.Generators" Version="0.1.0-preview.3"
                    OutputItemType="Analyzer" ReferenceOutputAssembly="false" PrivateAssets="all" />
</ItemGroup>
```

`dotnet restore` must resolve both packages from that local feed. The SDK
package supplies `Oreo.Extensions.Bindings.dll` itself; there is no
`Oreo.Extensions.Bindings` package to add. The generator must appear as
`analyzers/dotnet/cs/Oreo.Extensions.Generators.dll` in its `.nupkg`.

The package-only authoring sample is
[`extensions/samples/LoopHudDemo`](../extensions/samples/LoopHudDemo) with thin
NativeAOT/CoreCLR packs under
[`extensions/samples/Pack.LoopHud`](../extensions/samples/Pack.LoopHud); its
[README](../extensions/samples/Pack.LoopHud/README.md) covers the local feed,
expected markers and limits. That sample's `nuget.config` files pin a
machine-specific local feed directory, so adjust the path after moving the
repository. The rest of `extensions/samples` are source-reference samples that
build a component against the SDK/generator projects.

What was verified for the local `0.1.0-preview.3` packages (2026-12-26): the SDK
package contains all three DLLs and no dependency group, and the Generators
package is analyzer-only. A clean external copy restored with a local-only NuGet
feed and an empty package cache built the managed LoopHud component with
0 warnings / 0 errors and published both NativeAOT and CoreCLR packs; the muted
16-run HUD matrix and its limits are summarized in
[Mars prerequisite status](mars-prerequisites-status.md) and the local report
`artifacts/round86/mars/loop0/REPORT.md`. This remains an experimental local
preview; preview.3 does not close the remaining RFC 0002 gates. See the
[preview.3 release notes](release-notes/0.1.0-preview.3.md) for the package and
API changes.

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

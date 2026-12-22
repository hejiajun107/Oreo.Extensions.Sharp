# Contributing to Oreo.Extensions.Sharp

Thanks for helping improve the C# extension layer for Oreo.

## Before you start

- Open an issue to discuss substantial API, ABI or generator changes first.
  Extension compatibility is a core value of this project; breaking changes need
  a clear migration note and a version bump.
- Read [the generic extension bindings RFC](docs/rfcs/0001-generic-extension-bindings.md)
  so proposals fit the architecture: general host primitives, not
  feature-specific engine APIs.
- Never include retail game assets, extracted game data, credentials, private
  machine paths or logs from proprietary game binaries in issues or pull
  requests.

## Development workflow

1. Fork the repository and create a topic branch.
2. Build the managed projects:
   ```powershell
   dotnet build extensions/src/Oreo.Extensions.Sdk/Oreo.Extensions.Sdk.csproj -c Release
   dotnet build extensions/src/Oreo.Extensions.Generators/Oreo.Extensions.Generators.csproj -c Release
   ```
3. If you change the native/CoreCLR bridge:
   ```powershell
   cargo test --manifest-path ext-coreclr-bridge/Cargo.toml
   cargo build --release --manifest-path ext-coreclr-bridge/Cargo.toml
   ```
4. Add or update a sample/probe that demonstrates the change. Avoid adding
   dependencies on private engine internals or local absolute paths.
5. Keep changes focused. Do not mix generated files with unrelated edits; if a
   schema change requires regenerating ABI files, run the generator command
   documented in [`specs/abi`](specs/abi) and include the regenerated outputs.

## Pull requests

Please describe:

- the problem and which extension-author need it serves;
- whether the change is a **general platform primitive** or belongs in an
  extension;
- ABI/version impact (additive, experimental, or breaking);
- how you built and tested it, including backend coverage (NativeAOT and/or
  CoreCLR) and whether a real Oreo runtime was used.

By contributing you agree that your contributions are licensed under the
[MIT License](LICENSE), unless explicitly stated otherwise.

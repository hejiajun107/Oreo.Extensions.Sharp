# VERA20K C# SDK and templates

Build C# Mods for VERA20K using NetWasm. The Mod template creates a rules project for simulation, a UI project for client-side behavior and a Shared class library referenced by both.

Install `Vera20k.Templates` with `dotnet new install Vera20k.Templates`, then run `dotnet new vera-mod -o MyMod` and `dotnet build MyMod/Mod.slnx -c Release`. The generated module projects reference `Vera20k.Sdk` 0.1.0-preview.4 and use NetWasm.Sdk 0.17.0. The solution produces `MyMod/build/rules.wasm` and `MyMod/build/ui.wasm`.

Put common names, message types, payload codecs and pure helpers in Shared. The library is compiled into both modules; it does not share runtime state or produce a separate Wasm module. Keep the names in `Shared/ModNames.cs` aligned with declarations in `vera.json`.

Use .NET SDK 10 or newer and install the .NET 10 runtime for the file-based build tooling. Projects explicitly use C# 14. Each generated Mod or Bot includes a `global.json` that pins NetWasm.Sdk for CLI builds and Visual Studio guest references; update that file to change the NetWasm version. It does not pin the .NET SDK. The first build obtains NetWasm packages from NuGet and downloads a checksum-verified Binaryen tool, unless you supply `wasm-opt` via `VERA_WASM_OPT`.

For an independent computer-seat bot (engine RFC 0.5.0), run `dotnet new vera-bot -o MyBot` and `dotnet build MyBot/Bot.slnx -c Release`. The template provides an empty `BotModule` skeleton with `<VeraWorld>bot</VeraWorld>` and produces only `MyBot/build/bot.wasm`; no strategy or sample behavior is included. Use `Globals.SeatHouse()` for the assigned house; bot builds omit `on_rules` and reject variable declarations. Copy the module into the engine settings folder's `Bots` directory and select it for a Skirmish computer seat.

See the [C# SDK documentation](https://github.com/YuriPlanet/wasm-sdk/blob/main/csharp/README.md) for examples, build settings, and runtime constraints.

SDK 0.1.0-preview.4 includes scalar lowering for NetWasm 0.17.0 ordinal literal comparisons,
as well as the RFC 0.6.2 bridge properties and Planning Mode orders,
1024-unit orders, and incremental `SearchFirst` queries. `First` / `FindFirst`
scan one page and report `Refused` for an empty incomplete search; check status
or use the incremental API. Rules/UI default to a Map-compatible 16 MiB. Set
`VeraModuleSource=mod` for a 32 MiB Mod maximum, and use `VeraModAiSeats` only on
controller Mod rules projects. Bots allow 32 MiB. Use `VeraMemoryMiB` for a smaller
maximum; the engine still enforces the actual match allowance and permissions.

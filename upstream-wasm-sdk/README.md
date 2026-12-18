# VERA20K Wasm SDK

[English](README.md) | [简体中文](README.zh-CN.md)

SDKs and example modules for [VERA20K](https://github.com/YuriPlanet/vera20k)'s Wasm extension modules.

A mod or a map can carry two kinds of WebAssembly module:

- **`rules.wasm`, a simulation module**, runs inside the match on every player's machine, in step. It reads the game, reacts to events and changes the game through its own rules: actions, property writes, modifiers, missions, orders and trigger actions.
- **`ui.wasm`, a client module**, runs only on the local machine, once per drawn frame. It adds buttons, texts, pictures and bars to the match interface, moves the camera and sends requests to its simulation module.

Both run in a sandbox with no files, no network and no clock. The engine and the design ([RFC 0001](https://github.com/YuriPlanet/vera20k/blob/main/docs/en/rfcs/0001-wasm-extension-modules.md)) live in the vera20k repository; this repository holds what module authors build with.

The API is a preview: names and numbers may still change before version 1. The game tells a player when a module needs a newer API.

## Contents

| Path | Contents |
| --- | --- |
| [`rust/vera20k-sdk/`](rust/vera20k-sdk) | The Rust SDK (`no_std` crate) |
| [`typescript/`](typescript) | The TypeScript (AssemblyScript) SDK `@vera20k/sdk`, with the `vera20k` build command and a project template ([README](typescript/README.md)) |
| [`csharp/`](csharp) | The C# SDK, NetWasm build integration and a `dotnet new` Mod template ([README](csharp/README.md)) |
| [`examples/rust/`](examples/rust) | Example modules in Rust |
| [`examples/typescript/`](examples/typescript) | TypeScript ports of the Rust examples |
| [`examples/csharp/`](examples/csharp) | C# examples, each building `rules.wasm` and `ui.wasm` |

## Examples

Most examples exist in Rust and in TypeScript and behave the same. Each is one `rules.wasm` unless noted. The C# examples each include both module projects.

| Name | Description | Source |
| --- | --- | --- |
| Minimal rules | Every 15th frame pays house 0 100 credits and logs it; on frame 30 sets Red Alert 2 local variable 5. An engine test runs it | [Rust](examples/rust/minimal-rules) · [TypeScript](examples/typescript/minimal-rules) · [C#](examples/csharp/minimal-rules) |
| Tutorial bounty | The modding tutorial's module: whoever kills a GI or a conscript gets 200 credits | [Rust](examples/rust/tutorial-bounty) · [TypeScript](examples/typescript/tutorial-bounty) · [C#](examples/csharp/tutorial-bounty) |
| Actions demo | At scenario start kills the first infantryman, damages the first vehicle with the `Super` warhead, heals it and orders it to guard, and sets global 3 through the stock action `SetGlobal` | [Rust](examples/rust/actions-demo) · [TypeScript](examples/typescript/actions-demo) · [C#](examples/csharp/actions-demo) |
| Modifier and variables | Doubles the first object's firepower for 30 frames, marks it in an object variable, raises the declared global `Wave` from 7 to 8 and logs when the modifier expires | [Rust](examples/rust/modifier-vars) · [TypeScript](examples/typescript/modifier-vars) · [C#](examples/csharp/modifier-vars) |
| Rules and orders | Doubles the GI's (`E1`) `Strength` in `on_rules` and orders a computer house's vehicle | [Rust](examples/rust/orders-rules) · [TypeScript](examples/typescript/orders-rules) · [C#](examples/csharp/orders-rules) |
| Panic triggers | Makes a repeating `TakeDamage` trigger at run time and binds it to every object; each hit runs `OnHit` in the module phase, which sets local variable 7 and logs the damage | [Rust](examples/rust/panic-triggers) · [TypeScript](examples/typescript/panic-triggers) · [C#](examples/csharp/panic-triggers) |
| Decide damage | A `TakeDamage` decision trigger on every object: each hit asks the module before the damage is written, and the object takes half | [Rust](examples/rust/decide-damage) · [TypeScript](examples/typescript/decide-damage) · [C#](examples/csharp/decide-damage) |
| Decide fire | Answers decisions through their result area: every GI shot launches two bullets, and a dying GI never plays the unit-lost announcement and always throws debris | [TypeScript](examples/typescript/decide-fire) · [C#](examples/csharp/decide-fire) |
| Playtest | Says what it does in the message list, gives every human player 1000 credits every 30 seconds, and halves the damage human players' GIs, conscripts, Grizzlies and Rhinos take | [Rust](examples/rust/playtest) · [TypeScript](examples/typescript/playtest) · [C#](examples/csharp/playtest) |
| Veteran's Fury | Several features in one skirmish: kill bounties, a veteran promotion on the third kill, a last stand for badly hurt tanks, and tank waves for computer opponents every minute | [Rust](examples/rust/veteran-fury) · [TypeScript](examples/typescript/veteran-fury) · [C#](examples/csharp/veteran-fury) |
| Siege Doctrine | Rules and decisions: base defenses get twice their `Strength`, heavy tanks wait until minute 5, superweapons until minute 10, engineers take no object orders for 3 minutes, and more | [Rust](examples/rust/siege-doctrine) · [TypeScript](examples/typescript/siege-doctrine) · [C#](examples/csharp/siege-doctrine) |
| Meteor Storm | The map itself: cells, timers, randomness and the stock trigger actions, with a timer trigger every 45 seconds | [Rust](examples/rust/meteor-storm) · [TypeScript](examples/typescript/meteor-storm) · [C#](examples/csharp/meteor-storm) |
| Trigger Lab | A tour of the trigger system for the human player, each trigger announcing itself in the message list | [Rust](examples/rust/trigger-lab) · [TypeScript](examples/typescript/trigger-lab) · [C#](examples/csharp/trigger-lab) |
| Control Bench | A test fixture, not a game: reaches nearly every phase 1 control point and logs `DEMO-OK <mark>` the first time each works. An engine test runs it | [Rust](examples/rust/control-bench) · [TypeScript](examples/typescript/control-bench) · [C#](examples/csharp/control-bench) |
| INI Academy | INI names a module registers: the modder makes a garrisonable building an academy in INI, and infantry that garrisons it is promoted | [Rust](examples/rust/ini-academy) · [TypeScript](examples/typescript/ini-academy) · [C#](examples/csharp/ini-academy) |
| IniAura | The module supplies building blocks; the modder writes every aura in INI | [Rust](examples/rust/ini-aura) · [TypeScript](examples/typescript/ini-aura) · [C#](examples/csharp/ini-aura) |
| IniCounter | A generic counter configured in `rulesmd.ini`, such as "while you own a radar, every 10 conscripts trained bring a free Rhino tank" | [Rust](examples/rust/ini-counter) · [TypeScript](examples/typescript/ini-counter) · [C#](examples/csharp/ini-counter) |
| INI Shield | The modder configures shields in INI; the module implements them | [Rust](examples/rust/ini-shield) · [TypeScript](examples/typescript/ini-shield) · [C#](examples/csharp/ini-shield) |
| AI Takeover | Claims every computer house and plays it with a small scripted AI, through orders only | [Rust](examples/rust/ai-takeover) · [TypeScript](examples/typescript/ai-takeover) · [C#](examples/csharp/ai-takeover) |
| House Control | `rules.wasm` + `ui.wasm`: a small client-module sidebar that switches the house's production controls (RFC 0001 0.3.0) | [Rust](examples/rust/house-control) · [C#](examples/csharp/house-control) |
| UI reinforcements | `rules.wasm` + `ui.wasm`: a client button sends a message; the simulation module checks it, builds a Rhino tank for the sender at waypoint 3 and takes 2000 credits | [Rust](examples/rust/ui-reinforcements) · [TypeScript](examples/typescript/ui-reinforcements) · [C#](examples/csharp/ui-reinforcements) |
| UI ping | `rules.wasm` + `ui.wasm`: the client module sends one `Ping`; the simulation module gives the sender a credit and answers `Pong`, so machines that disagree about a message desync | [Rust](examples/rust/ui-ping) · [TypeScript](examples/typescript/ui-ping) · [C#](examples/csharp/ui-ping) |
| Kill stars | `rules.wasm` + `ui.wasm`: kills raise a unit's level every two kills, up to 10; the client module draws the level and kill count with status templates | [TypeScript](examples/typescript/kill-stars) · [C#](examples/csharp/kill-stars) |
| Muster Field | `rules.wasm` + `ui.wasm`: a small auto-battler against one computer house, played with ordinary orders or the client panels | [Rust](examples/rust/muster-field) · [TypeScript](examples/typescript/muster-field) · [C#](examples/csharp/muster-field) |
| AutoPlay Bot | `Bots/*.wasm` (`vera:sim@1.0`): clean-room, faction-agnostic skirmish AI bot using dynamic `Rules::get` discovery, `budget_left()` throttling, `OrderRefused` recovery, and `AttachRoutine` micro (RFC 0.6.3–0.6.5) | [Rust](examples/rust/autoplay-bot) |
| AutoPlay Co-pilot | `Copilots/*.wasm` (`vera:client@1.0`): clean-room player co-pilot in the isolated player UI slot with a collapsible in-game Settings UI, persistent preferences, `client::rules_get` discovery, and respect for player control groups and manual orders (RFC 0.6.3–0.6.7) | [Rust](examples/rust/autoplay-copilot) |

## Rust

Install Rust from <https://rustup.rs>, add the WebAssembly target and build an example:

```sh
rustup target add wasm32-unknown-unknown
cd examples/rust/minimal-rules
cargo build --release
```

The module is `target/wasm32-unknown-unknown/release/minimal_rules.wasm`; rename it to `rules.wasm` (or `ui.wasm` for a client module). Each example's `.cargo/config.toml` builds for `wasm32-unknown-unknown` with only the Wasm features the engine accepts; copy it into your own crate. The crate is not on crates.io yet, so depend on it by path:

```toml
[dependencies]
vera20k-sdk = { path = "<path to this repository>/rust/vera20k-sdk" }
```

## TypeScript

The SDK compiles TypeScript to Wasm ahead of time with AssemblyScript 0.28.20; TypeScript never reaches the game. It needs Node.js. The package is not on npm yet, so use it from a clone of this repository:

```sh
cd typescript && npm install && cd ..
node typescript/bin/vera20k.js init my-module   # or: init my-ui --ui
cd my-module
npm install
npm run build                                   # build/rules.wasm
```

`vera.json` in the project names the module's kind, entry, variables, notifications and runtime; see [typescript/README.md](typescript/README.md).

## C#

Install .NET SDK 10 or newer and the .NET 10 runtime, then build an example.

```sh
dotnet build examples/csharp/minimal-rules/Mod.slnx -c Release
dotnet build examples/csharp/ui-ping/Mod.slnx -c Release
```

Each solution writes `build/rules.wasm` and `build/ui.wasm` under its example directory. NetWasm.Sdk is pinned centrally in `global.json`. Use the `vera-mod` .NET template from the `Vera20k.Templates` NuGet package for new Mods, and inherit from `RulesModule` / `ClientModule` to implement lifecycle hooks. See the [C# SDK README](csharp/README.md) for setup and usage.

## Using a module

| Module | In a mod | In a map | Standalone folder |
| --- | --- | --- | --- |
| `rules.wasm` | `Mods/<Mod>/rules.wasm`, beside the mod's `mod.ini` | Inside the map file, written by the game's `asset wasm-embed` tool | `Bots/<name>.wasm` for computer skirmish bots |
| `ui.wasm` | `Mods/<Mod>/ui.wasm` | Not written by any tool yet | `Copilots/<name>.wasm` for player co-pilots (Options → Extensions → Co-pilot) |

The [guide](https://github.com/YuriPlanet/vera20k/blob/main/docs/en/wasm-modules/guide.md) covers packaging, INI triggers, limits and debugging.

## Tests

```sh
cd typescript && npm install && npm test
```

`npm test` builds every TypeScript example, type-checks them with `tsc` and checks each module against the engine's load rules that need no engine. The engine's own tests in vera20k run built modules; [typescript/README.md](typescript/README.md#tests) gives the command.

## Documentation

The documentation lives in the vera20k repository. It was written while the SDK sat in vera20k's `sdk/` folder, so its `sdk/rust/` and `sdk/typescript/` paths are this repository's `rust/` and `typescript/`.

| Document | English | 中文 |
| --- | --- | --- |
| Guide: what modules can do, packaging, limits | [guide](https://github.com/YuriPlanet/vera20k/blob/main/docs/en/wasm-modules/guide.md) | [指南](https://github.com/YuriPlanet/vera20k/blob/main/docs/zh-CN/wasm-modules/guide.md) |
| Rust tutorial (`rules.wasm`) | [rust-tutorial](https://github.com/YuriPlanet/vera20k/blob/main/docs/en/wasm-modules/rust-tutorial.md) | [Rust 教程](https://github.com/YuriPlanet/vera20k/blob/main/docs/zh-CN/wasm-modules/rust-tutorial.md) |
| Rust client tutorial (`ui.wasm`) | [rust-ui-tutorial](https://github.com/YuriPlanet/vera20k/blob/main/docs/en/wasm-modules/rust-ui-tutorial.md) | [Rust 客户端教程](https://github.com/YuriPlanet/vera20k/blob/main/docs/zh-CN/wasm-modules/rust-ui-tutorial.md) |
| Rust SDK reference | [rust-sdk](https://github.com/YuriPlanet/vera20k/blob/main/docs/en/wasm-modules/rust-sdk.md) | [Rust SDK 参考](https://github.com/YuriPlanet/vera20k/blob/main/docs/zh-CN/wasm-modules/rust-sdk.md) |
| TypeScript tutorial (`rules.wasm`) | [ts-tutorial](https://github.com/YuriPlanet/vera20k/blob/main/docs/en/wasm-modules/ts-tutorial.md) | [TypeScript 教程](https://github.com/YuriPlanet/vera20k/blob/main/docs/zh-CN/wasm-modules/ts-tutorial.md) |
| TypeScript client tutorial (`ui.wasm`) | [ts-ui-tutorial](https://github.com/YuriPlanet/vera20k/blob/main/docs/en/wasm-modules/ts-ui-tutorial.md) | [TypeScript 客户端教程](https://github.com/YuriPlanet/vera20k/blob/main/docs/zh-CN/wasm-modules/ts-ui-tutorial.md) |
| TypeScript SDK reference | [ts-sdk](https://github.com/YuriPlanet/vera20k/blob/main/docs/en/wasm-modules/ts-sdk.md) | [TypeScript SDK 参考](https://github.com/YuriPlanet/vera20k/blob/main/docs/zh-CN/wasm-modules/ts-sdk.md) |
| RFC 0001 and its API appendix | [RFC](https://github.com/YuriPlanet/vera20k/blob/main/docs/en/rfcs/0001-wasm-extension-modules.md), [appendix](https://github.com/YuriPlanet/vera20k/blob/main/docs/en/rfcs/0001-wasm-extension-modules-api.md) | [RFC](https://github.com/YuriPlanet/vera20k/blob/main/docs/zh-CN/rfcs/0001-wasm-extension-modules.md)、[附录](https://github.com/YuriPlanet/vera20k/blob/main/docs/zh-CN/rfcs/0001-wasm-extension-modules-api.md) |
| Implementation status | [status](https://github.com/YuriPlanet/vera20k/blob/main/docs/en/wasm-modules/status.md) | [开发进度](https://github.com/YuriPlanet/vera20k/blob/main/docs/zh-CN/wasm-modules/status.md) |

## License

[MIT](LICENSE)

# VERA20K C# SDK

C# modules compile ahead of time with NetWasm.Sdk 0.17.0. The Mod template creates simulation, client and shared-library projects. Building the solution writes both `build/rules.wasm` and `build/ui.wasm`.

## Requirements

- .NET SDK 10 or newer, with the .NET 10 runtime available for the file-based build tools. SDK and module projects explicitly use C# 14.
- Access to NuGet for NetWasm.Sdk and its runtime packages.
- Binaryen 132. The first build downloads it into the local application-data cache and verifies its release checksum. Set `VERA_WASM_OPT` or the MSBuild property `VeraWasmOpt` to use an existing compatible `wasm-opt` executable.

The repository's `global.json` pins NetWasm.Sdk for the SDK, examples and test
fixtures. It intentionally has no `sdk` section, so it does not restrict which
.NET SDK is selected. To upgrade NetWasm, change `msbuild-sdks.NetWasm.Sdk` in
that file. The template package ships the same file into each generated Mod or
Bot root; its CLI SDK imports and Visual Studio guest-reference packages use
that project's pin. Keep `global.json` with the generated projects when copying
them or building outside this repository.

## Create a Mod

Install the template from NuGet.org once the packages are available.

```powershell
dotnet new install Vera20k.Templates
dotnet new vera-mod -o MyMod
dotnet build MyMod/Mod.slnx -c Release
```

The generated `Mod.slnx` builds `Rules/Rules.csproj`, `Ui/Ui.csproj` and `Shared/Shared.csproj`. Rules and UI both reference Shared and the compatible `Vera20k.Sdk` version pinned in `Vera20k.Mod.props`, independently of the template version, so no SDK checkout is needed. Copy the resulting `build/rules.wasm` and `build/ui.wasm` into the Mod directory alongside its `mod.ini`.

Use Shared for message types, payload encoding/decoding, common names and pure helpers. The template's `Shared.ModNames` defines the display name, action name and variable name used by Rules and UI; keep declaration names in sync with `vera.json`. Shared is a NetWasm class library without a module entry point or a dependency on `Vera20k.Sdk`. Its code is compiled into each consuming Wasm module; static fields and other runtime state remain separate between Rules and UI. Keep simulation operations in Rules and client operations in UI, and exchange runtime data through the SDK's messages, notifications and visible variables.

You can open `Mod.slnx` in Visual Studio 2026 to edit the projects with IntelliSense. Use `dotnet build` as shown above to generate the Wasm modules, then load them in VERA20K.

See the [C# example catalog](../examples/csharp) for the Mod and bot examples. To build a checked-in example, run from the repository root.

```powershell
dotnet build examples/csharp/minimal-rules/Mod.slnx -c Release
dotnet build examples/csharp/ui-ping/Mod.slnx -c Release
```

## Lifecycle

Inherit from `RulesModule` in the simulation project and override the hooks the module uses.

```csharp
using Vera20k;

public sealed class Mod : RulesModule
{
    public override void OnScenarioStart() => Sim.Log("C# scenario started");

    public override void OnFrame()
    {
        if (Sim.Frame() % 15 == 0)
            Sim.AddMoney(Refs.House(0), 100);
    }
}
```

Inherit from `ClientModule` in the client project.

```csharp
using Vera20k;

public sealed class Mod : ClientModule
{
    public override void OnStart() => Client.SetStatus("C# mod ready");
}
```

The build generates the entry point and Wasm exports. It creates one module instance on initialization. The default class name is `Mod`. Set `<VeraModuleType>MyNamespace.MyMod</VeraModuleType>` in a project to choose another public class with an accessible parameterless constructor.

| Base class | Hooks |
| --- | --- |
| `RulesModule` | `OnInit()`, `OnScenarioStart()`, `OnRules()`, `OnFrame()`, `OnEvents(ReadOnlySpan<EventRecord> events)`, `OnDecide(Span<DecideRecord> decisions)`, `OnMessage(long from, ReadOnlySpan<byte> data)` |
| `BotModule` | `OnInit()`, `OnScenarioStart()`, `OnFrame()`, `OnEvents(ReadOnlySpan<EventRecord> events)`, `OnDecide(Span<DecideRecord> decisions)`, `OnMessage(long from, ReadOnlySpan<byte> data)` |
| `ClientModule` | `OnInit()`, `OnStart()`, `OnRender(float elapsed, float interpolation)`, `OnEvents(ReadOnlySpan<ClientEventRecord> events)` |

The SDK converts the engine delivery buffers into spans. The simulation base class routes event and decision records through `Dispatch`. Overrides can call the base implementation to retain registered-handler dispatch. Records and payload spans are valid during their callback. Use `ToArray()` to copy bytes that must survive the callback.

`ClientEventRecord.Payload` exposes event bytes, and `TryGetSimulationEvent(out EventRecord record)` decodes a forwarded simulation event. `Decision.Data(ref record)` exposes the writable decision buffer, `Decision.PreviousData(in record)` exposes its previous contents, and `Decision.Write(ref record, offset, bytes)` performs a bounds-checked copy. Update decision records by reference, then use `Decision.Set` or `Decision.Allow` to mark the answer handled.

Message callbacks receive `ReadOnlySpan<byte>`. `Client.SendMessage`, `Sim.SendNotify`, `Client.SetBytes` and `Client.StorageWrite` accept byte arrays and byte spans.

Use `Decision.TryReadPrevious<T>(in record, offset, out value)` and `Decision.Write<T>(ref record, offset, in value)` for unmanaged result structures such as `ProjectileSpec`. Offsets are measured in bytes. Both helpers check the complete structure fits before reading or writing.

`Sim.Action` and `Client.Action` have overloads taking `parameters` and `text`. `Client.Action` also accepts optional `extra` bytes. The SDK encodes the text as UTF-8 and pins the buffers during the host call. `Trigger.Do` also accepts a `text` argument and keeps the encoded text available while creating the trigger.

Register handlers in `OnInit` so dispatch keys are stable across saves and reloads.

```csharp
public override void OnInit()
{
    Dispatch.NamedAction("Hello", record => Sim.Log("Hello from C#"));
}
```

## Declarations

Both projects use the solution's `vera.json`. The build writes actions, variables and notification declarations into the simulation module.

```json
{
  "actions": ["Hello"],
  "vars": [
    { "name": "FrameCount", "scope": "global", "visibility": "public", "initial": 0 }
  ],
  "notify": ["Pong"]
}
```

Variable scopes are `global`, `house` and `object`. Visibility is `private`, `allies`, `insight` or `public`. Initial values accept signed 64-bit JSON numbers or decimal strings. Declaration names use ASCII and follow the engine's case-insensitive lookup rules.

Access a declared variable with `new Variable("FrameCount")`. Use `Variable.Local(5)` or `Variable.Global(5)` for stock INI variables. `Set(value, scope)` takes the value first. The scope defaults to zero for global variables and accepts a house or object reference for scoped variables. A read or write of an unresolved variable name reports `Status.NotFound`; a read also returns zero.

A `new Notification("Pong")` resolves the declared name and sends payloads with `Send(house, bytes)`. The UI can match an incoming notification with `new NotifyName("Pong").Is(record)`. See the [UI ping example](../examples/csharp/ui-ping).

## API

- `Sim` exposes simulation reads, property writes, actions, queries, variables, rules INI access, triggers, orders and notifications.
- `Client` exposes local reads, UI nodes and properties, camera actions, orders, messages, status templates and local storage.
- `Refs` constructs house, type, cell and waypoint references, and provides global and client references. References use `long`.
- `Query` builds object, house, cell, type, modifier and superweapon queries. Use `Page` with a reusable result array and `Where` or `WhereVariable` for filters, or `SearchFirst` to retain a query and cursor across callbacks. The SDK serializes query descriptors internally.
- `Trigger` and `TriggerEvent` encode trigger events, filters, actions and decision handlers. Event filter subjects use `FilterSubject`. Action targets use `Target`.
- `Dispatch` registers event and decision handlers. `Decision` writes scalar answers and exposes typed views such as a projectile plan entry, mission outcome or movement step.
- `ActionParams`, `EventRecord`, `DecideRecord` and `ClientEventRecord` follow the engine's packed ABI layouts.

Host calls return `Status` or expose their status through `Sim.LastStatus` / `Client.LastStatus`. Name lookup failure returns `-1`. Read methods that return a scalar default require checking the status to distinguish a missing value.

### Queries across frames

An empty page with `Next != 0` is incomplete: the host charges scanned candidates
before filtering them. Continue with that cursor in a later callback. Only
`Next == 0` ends a search without a match. Several pages or expensive searches in
one callback can exhaust the host's budget and trap; `LastStatus` cannot recover
from a budget trap.

`Query.SearchFirst()` creates a simulation `QuerySearch`.
`Client.SearchFirst(query)` creates a `ClientQuerySearch`. Each snapshots the
query descriptor and filters, so later changes to the original builder do not
change its cursor. Each `Advance()` makes at most one host call. Call it once
per simulation frame or client render callback and budget other work separately.
The world can change between pages; this is a query snapshot, not a game snapshot.

```csharp
private QuerySearch? search;

public override void OnScenarioStart()
{
    search = Query.Objects().OwnedBy(Globals.SeatHouse())
        .Where(Prop.OnMap, Op.Eq, 1).SearchFirst();
}

public override void OnFrame()
{
    if (search == null || search.State != SearchState.Pending) return;
    SearchState state = search.Advance();
    if (state == SearchState.Found) Sim.Log("Found an object"); // search.Result
    else if (state == SearchState.Failed) Sim.Log("Search failed"); // search.LastStatus
    // Pending: continue next frame. NotFound: the search ended without a match.
}
```

The same pattern applies in `ClientModule.OnRender` with `ClientQuerySearch`.
Found, NotFound and Failed are terminal: further `Advance()` calls preserve the
result/status and do not call the host. Create a new search to retry or refresh.
Existing `Page` / `FindPage` APIs remain available for collecting multiple matches.

**Compatibility change:** `Query.First()` and `Client.FindFirst()` now scan only
one page. A zero result with `Status.Ok` means that page ended the search without
a match. An empty page with a continuation returns zero and `Status.Refused`, so
it cannot silently become a false "not found" answer when callers check status.
A host refusal also returns `Refused`. Use `SearchFirst` for complete searches.

## Stock rules names

Use `UnitNames`, `BuildingNames`, `WeaponNames`, `WarheadNames`, `ProjectileNames`, `SuperWeaponNames`, `AnimationNames`, `VoxelAnimationNames`, `ParticleSystemNames` and `CountryNames` for common stock rules identifiers. Use `RulesSections` and `RulesKeys` to read or write stock INI values. IntelliSense lists the available names.

```csharp
long rhino = Rules.TechnoType(UnitNames.RhinoTank);
long warFactory = Rules.TechnoType(BuildingNames.SovietWarFactory);
long cannon = Rules.Weapon(WeaponNames.Cannon120Mm);
string strength = Rules.Get(UnitNames.RhinoTank, RulesKeys.Strength);

// Query distances are in leptons, not cells.
Query nearby = Query.Objects().OfType(rhino).Near(Cell.At(10, 10), 4 * Cell.LeptonsPerCell);
```

These are string constants, not runtime IDs or translated display names. The SDK still looks them up in the active rules, so a mod can override or omit a stock entry. Pass a string such as `Rules.TechnoType("MY_TANK")` for a custom type or a stock name that is not in the catalog.

## Build tooling

The tooling runs as a file-based C# application.

```powershell
dotnet run --file csharp/tools/vera.cs -- setup
dotnet run --file csharp/tools/vera.cs -- generate
```

`setup` prepares Binaryen. `generate` refreshes enum/property tables,
host-import declarations and `tools/abi.json` using the bundled Rust SDK as a
read-only baseline. Engine additions (bridge properties, Planning Mode commands,
picture animation, OnMap, bot seat, and public ABI enums
missing from the Rust baseline) are declared directly in the existing C# generator; it
checks for conflicts if the Rust baseline later catches up. Do not hand-edit
`Generated/` files or modify the Rust SDK to update C#. No engine checkout,
separate sync tool or JSON snapshot is needed for code generation.
See [runtime tests](tests/README.md) for rules/UI and bot module checks.

Normal Mod builds generate lifecycle exports, reserve the delivery buffer, adapt the NetWasm runtime imports, validate the final Wasm and append the engine metadata sections.

## Engine API updates (RFC 0.6.2)

The generated property table includes all 243 properties through `BridgeDeck`
(242), including picture animation, `OnMap`, `SeatHouse` and `OnBridge`.
The command table includes all 31 entries through `PlanCommit` (30).

### Bridges

`Techno.OnBridge(reference)` and `Client.OnBridge(reference)` read `OnBridge`
(241): the object stands on a **high** bridge deck. A unit crossing a low bridge
reads false. `Cell.BridgeDeck(cell)` and `Client.BridgeDeck(cell)` read the standing
deck (242): 0 none, 1 high bridge, 2 low bridge. A high deck takes precedence over
a low bridge piece underneath it; low bridge end pieces read 0.

Client reads retain host visibility checks: an unseen object is Gone, and a cell
outside current sight is Refused. Check `LastStatus` to distinguish a hidden
value from a successful zero. These properties can also be used in query filters.

`EventKind.BridgeDestroyed` (31) already supports cell bindings:

```csharp
// Register in OnInit. A bot may use this module-delivery trigger too.
int key = Dispatch.OnEvent(record =>
{
    int remainingDeck = Cell.BridgeDeck(record.Cell);
    // record.Holder is the bound cell too. Check Sim.LastStatus after reading.
});
Trigger.On(EventKind.BridgeDestroyed).Bind(Cell.At(10, 10)).Enqueue(key).Create();
```

The event means a collapse walked that cell's span, including cells that still
stand. It can repeat for one collapse; a bridge hut's death over a span with a
gap can raise it again. Repairs raise no event. Read BridgeDeck after delivery
to see whether the bound cell still has a deck.

### Planning Mode and large unit orders

`Order.PlanWaypoint(command, target, units)`, `Order.PlanConnect(waypoint, units)`
and `Order.PlanCommit()` encode commands 28, 29 and 30. Send them through
`Sim.Order` / `House.Order`; `Client.SendOrder` returns Unsupported for all three.
The host validates the same Planning Mode paths the player uses.

```csharp
// A module may control an eligible computer house; a Bot uses its own SeatHouse.
long house = Globals.SeatHouse();
long[] units = { myTank };
Status first = Sim.Order(house, Order.PlanWaypoint(Command.Move, Cell.At(20, 20), units));
Status second = Sim.Order(house, Order.PlanWaypoint(Command.AttackMove, Cell.At(30, 20), units));
Status third = Sim.Order(house, Order.PlanWaypoint(Command.Move, Cell.At(30, 30), units));
// Connecting to the first waypoint closes a loop of at least three waypoints.
// Issue this on a later frame after the queued waypoints have been executed:
// Sim.Order(house, Order.PlanConnect(Cell.At(20, 20), units));
// Sim.Order(house, Order.PlanCommit());
```

PlanWaypoint accepts Move, MoveToObject, Attack, AttackMove, Guard,
CaptureBuilding, PlantC4, ForceAttackCell, Enter and Harvest. Its target follows
that command's table; Guard requires a cell or object. The SDK preserves the
host's refusal statuses, including for invalid subcommands or targets.

These orders require a non-defeated computer house with its own command source.
Human/campaign PlayerControl houses are Refused. Custom control grants and
shared houses without a unique source are Unsupported. Bots may order only
their assigned house. Ok means queued for the next command step; execution can
still deliver OrderRefused. There are at most 16 waypoints per path and loop
closure needs at least three. PlanConnect can also join a unit with no path to
an existing one. Same-frame waypoints at the same place share the waypoint;
plan separate groups on different frames when they must remain separate.
Stock-session saves do not retain these paths; replan them after loading.

`Order.MaxUnits` is 1024. The host separately caps a module at 256 orders and
4096 unit entries per frame. `Local.Select` sends the whole supplied array,
without an SDK unit-count cap; host visibility and selection admission still
apply. Selection and orders do not share a wire capacity rule.

### Complete public ABI enums

The SDK covers all 28 numbered enums in RFC 0001 appendix 8.3, plus
`FactoryKind`, `QueryScope` and `QueryArea`. This includes `RefuseReason`,
`EngageResult`, `VarTarget`, `TagRepeat`, `IniKind`, `Hold` and the
`[Flags] Domain` mask. `Mission.None` is 255; `Relation.Self` aliases the
existing `Relation.SameHouse`. `FilterSubject.Var` is available for raw clauses.
`ActionKind` also includes the named stock and atomic actions; reserved
`EventKind.OnBehavior` / `OnBehaviorExpire` and `NameKind.VeraEffect` are defined
without implying that the engine supports them.

```csharp
// FactoryKind is a queue index; it is not the object's Category.
Order product = Order.TakeProduct(FactoryKind.Vehicle);
Domain control = Domain.Production | Domain.Forces;
bool cannotPlace = record.Value2 == (long)RefuseReason.CannotPlace;
Query modifiers = new Query(QueryScope.Modifiers);
Trigger trigger = Trigger.On(EventKind.OrderRefused).Repeat(TagRepeat.Repeating);
bool hasEvent = Sim.HasKind(Table.EventKind, (int)EventKind.OrderRefused);
```

Typed overloads retain the existing integer-based APIs. Enum presence describes
the wire format, not host support or permission: unsupported/later entries still
need capability checks and status handling. In particular, the current engine
does not implement the generic `Table.Enum` capability query.

### Objects, visibility and waypoint cells

`Techno.OnMap(reference)` reads simulation `Prop.OnMap`; `Client.OnMap(reference)`
reads it with the client's visibility checks. This means alive and not in limbo,
not necessarily positive health: a death animation can still be on the map.
For live units, filter both properties:

```csharp
var query = Query.Objects().OwnedBy(house).SeenBy(house)
    .Where(Prop.OnMap, Op.Eq, 1)
    .Where(Prop.HealthPercent, Op.Gt, 0);
long startCell = Sim.Get(Refs.Waypoint(0), Prop.Cell);
if (Sim.LastStatus == Status.Ok)
    query.Near(startCell, 12 * Cell.LeptonsPerCell);
```

A waypoint reference can also be passed directly to `Query.Near` or `Within`.
An unset waypoint returns `NotFound`, not a usable cell. Seat controllers can
read the whole simulation; use `SeenBy(house)` and `Visible`/`Revealed` when the
bot should respect its own sight. `OnMap` itself is not a visibility filter.

### Picture animation

`Node.SetArt(node, "effect.webp")` accepts engine-resolved PNG, APNG and WebP
picture files. The SDK exposes `Node.ArtFrame`, `ArtFrames`, `ArtSpeed` and
`ArtLoop`, with setters for all but the read-only frame count. Frames are zero
based; speed is percent (100 normally, 0 paused, maximum 1000). Frame count is
zero until the engine finds the picture when drawing it. Invalid frames and
speeds are left to the host to reject; setters return its `Status`.

```csharp
Node.SetArt(node, "effect.webp");
Node.SetArtLoop(node, false);
Node.SetArtSpeed(node, 100);
// In ClientModule.OnEvents:
// if (record.Kind == (int)ClientEvent.ArtEnded && record.Reference == node)
//     Node.SetArtFrame(node, 0);
```

`ArtEnded` (9) fires once per non-looping playback after the final frame has
been displayed for its duration. Setting `ArtFrame`, `Art`, or `ArtLoop` after
completion restarts playback according to the engine's animation rules.

### Independent bot seats

The same `Vera20k.Templates` package includes an independent bot template:

```powershell
dotnet new vera-bot -o MyBot
dotnet build MyBot/Bot.slnx -c Release
```

This creates a `BotModule` skeleton with empty lifecycle methods, an empty
`vera.json`, and the compatible SDK reference. It contains no strategy or sample
behavior and only builds `MyBot/build/bot.wasm`, without rules or UI projects.

See [seat-bot](../examples/csharp/seat-bot) for a complete strategy example. In a NetWasm
project referencing this SDK, set `<VeraWorld>bot</VeraWorld>` and derive the
module from `BotModule`. Building writes `build/bot.wasm`. Put it in the engine
settings folder's `Bots` directory and choose it for a Skirmish computer seat.

`Globals.SeatHouse()` returns this bot instance's house reference, or zero in a
normal mod/map rules module. The engine owns the seat's claim. Bot builds omit
`on_rules`, reject `vars` declarations in `vera.json`, and cap memory at 32 MiB.
Managed fields remain ordinary per-instance state. Bots share the simulation
imports but **not** all their permissions: issue orders only for the assigned
house; do not call rules edits, simulation actions, modifiers, notifications,
or variable writes. Use only module-delivery triggers, with no decision
handlers. The engine enforces these restrictions; successful compilation is
not permission to call a restricted host API.

## Runtime constraints

### Module memory

The default rules/UI build stays compatible with Map modules (16 MiB). Use these
MSBuild properties in the project or on `dotnet build` to target a Mod explicitly:

| Property | Default | Meaning |
| --- | --- | --- |
| VeraModuleSource | map | map or mod; Mod rules/UI allow 32 MiB |
| VeraModAiSeats | 0 | 0–120, only for mod rules; add 8 MiB per mod AI seat |
| VeraMemoryMiB | Source/world allowance | Optional smaller positive integer maximum, in MiB |

Bot builds always allow 32 MiB, independently of VeraModuleSource; they cannot
use VeraModAiSeats. UI modules cannot use seat memory. For controller rules,
the allowance is `32 + 8 * VeraModAiSeats` MiB. The engine grants that extra memory
only when `[VeraWasm] Controller=yes` and the actual match has those mod AI seats.
This build setting does not grant seats or permissions. Choose VeraMemoryMiB
for the smallest match the module must support: the engine clamps the maximum
to the actual allowance, and rejects initial memory above it.

```powershell
dotnet build MyMod/Mod.slnx -c Release -p:VeraModuleSource=mod
# Controller seat memory applies to the rules project, not to UI:
dotnet build MyMod/Rules/Rules.csproj -c Release -p:VeraModuleSource=mod -p:VeraModAiSeats=2
```

Use VeraMemoryMiB rather than NetWasmMaximumMemorySizeBytes to configure the
maximum. Build validation and finalization enforce the same source/world
allowance. A module compiled for 32 MiB is not automatically Map-compatible.
No memory settings change module permissions.

The SDK produces scalar Wasm. The build disables managed loop vectorization, copies CoreLib into each project's intermediate directory to disable its SIMD fast paths, and lowers fixed-size vector initialization, copies and ordinal literal comparisons to scalar operations. Remaining unsupported instructions fail final validation.

The finalizer strips exception handling to match the engine's accepted Wasm features. Managed exceptions terminate the current call. Catch/finally-based recovery from a thrown exception is unsupported. File, network, clock, threading and unsupported runtime-service imports trap. Modules must use the engine APIs for game state and deterministic simulation randomness.

The examples use SDK wrappers for actions, queries, INI registries, triggers, decision result views, orders, UI nodes, messages and notifications. Raw pointers and host imports stay in the SDK.

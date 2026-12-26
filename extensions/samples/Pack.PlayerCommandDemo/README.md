# Pack.PlayerCommandDemo (C8 / GP-B08)

Generic authoritative replicated player-command demo/probe. It is not a Mars
feature and uses no Mars identifiers. The component consumes only public
`Oreo.Extensions` APIs: `ExtensionContext.PlayerCommands`, `PlayerCommandReceipt`,
`PlayerCommandOutcome`, `PlayerCommandAction`, and ordinary generated read
models (`Techno.Mission`, `TargetReference`, `World.Global().CanEnterTransport`)
for observation/readback.

## What it does

1. In `OnTechnoUpdate` it records up to 256 observed stable subject ids.
2. At `VERA20K_PLAYER_COMMAND_DEMO_START_FRAME` (default 60) in `OnFrame`
   (the FrameEnd hook) it chooses a real observed pair for which the engine's
   read-only `CanEnterTransport` relation is true, or uses explicit ids from
   `VERA20K_PLAYER_COMMAND_DEMO_ACTOR` / `..._TARGET`.
3. It submits one allowlisted stock action through `ctx.PlayerCommands`:
   `enter` (default, stock Enter mission), `move` (stock MoveToObject), or
   `stop` (stock Stop). Environment `VERA20K_PLAYER_COMMAND_DEMO_ACTION`
   selects it.
4. It logs the tentative receipt (`kind=receipt`), reads the actor
   Mission/Target before and after submission, polls terminal outcomes every
   FrameEnd (`kind=outcome`, with status/detail), and later submits a stock
   `Stop` on the same actor so both terminal outcomes and the cleared order are
   observable.
5. A refused terminal outcome is logged with its typed detail; nothing is
   retried. The probe writes no simulation state directly and never reaches
   around the command channel.

All evidence lines share the `[PLAYER-CMD]` marker.

## Build

```powershell
dotnet publish extensions/samples/Pack.PlayerCommandDemo/Pack.PlayerCommandDemo.csproj -c Release -r win-x64 -o <out-dir>
dotnet build extensions/samples/Pack.PlayerCommandDemo/CoreClr/Pack.PlayerCommandDemo.CoreClr.csproj -c Release
```

Run the muted client (`-SPAWN -NOAUDIO`, hidden window) with
`OREO_NATIVE_EXTENSIONS=<absolute path to OreoPack.PlayerCommandDemo.dll>`.

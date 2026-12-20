# Pack.UiOverlay — Round 60 Phase B1 sample overlay

`UiOverlayDemo/UiOverlayComponent.cs` is a pure `FrameEnd` component
(`demo.ui.overlay` v1.0.0 schema 1): no simulation state, no world reads or
writes, no saved fields. Each frame it calls `context.Ui.Pump(BuildRoot)`.

- Panel `overlay.panel` at frame pixels `(24, 72) 248x108`
- Title `overlay.title` at `(36, 82) 224x18`, label `Oreo UI Overlay`
- Button `overlay.toggle` at `(36, 110) 120x30`, label `Toggle`; click/focus
  + Enter flips the caption to `Toggled` and back.
- `ExtensionUi.Pump` polls the host VUI1 Events frame, dispatches
  `Click`/`Hover`/`FocusChanged`, calls `UiBridge.Sync` and submits the diff.
  The host owns hit testing, focus, theme and painting.
- On a legacy 112-byte host the SDK guard answers `Unsupported` without
  reading offset >= 112 and the component logs one idle transition.

## Round 61 real-client trace (`VERA20K_UI_OVERLAY_TRACE=1`)

The component stays pure: no simulation reads/writes, no `[SaveField]`, no
scripted input. For the real-client probe (`client-ui-e2e.ps1`) it can log
additional deterministic `[UI-OVERLAY]` lines through `context.Log` (target
`oreo_ext`). The detailed lines are opt-in so the Round 60 fake-host harness
keeps its exact log counts; without the variable only the R60 transition line
is written.

| Switch | Lines |
|---|---|
| unset / not `1` | `[UI-OVERLAY] pump=<ready\|idle> status=<n> generation=<g>` on ready/status transitions only (R60 behavior) |
| `VERA20K_UI_OVERLAY_TRACE=1` | plus register, state and toggle lines below |

- `register`: `[UI-OVERLAY] register component=demo.ui.overlay version=1.0.0 schema=1 hook=frameend savefields=0 pure=1 trace=1` (emitted once from `OnRegister`).
- `state`: `[UI-OVERLAY] state pump=ready status=0 generation=1 screenGen=1 screen=1280x720 flags=1 active=1 screenKnown=1 nodes=3 buttons=1 toggle=Toggle clicks=0 frame=1`.
  Emitted only on the first frame, pump/status transitions and host generation
  changes, never per unchanged frame. `generation` is the bound session
  generation; `screenGen/screen/flags/active/screenKnown` come from one
  `ExtensionUi.TryGetScreenInfo` query (the R60 fake host counts this extra
  `UiScreenInfo` call only when trace is on). `nodes/buttons/toggle` are the
  component's own 3-node prototype tree counts and current toggle caption;
  `clicks` is the number of host-delivered Click events dispatched so far.
- `toggle`: `[UI-OVERLAY] toggle node=overlay.toggle from=Toggle to=Toggled clicks=1 generation=1 frame=3`.
  Logged only from the button's `OnClick`, which `UiBridge.Dispatch` invokes
  only when `Pump` accepted a real `Click` event from `UiPollInput`. Hover,
  focus and other events never produce this line, and nothing in this
  component generates input or invokes `OnClick` itself.

All values are ASCII, invariant-culture integers and fixed key order; the
client logger adds the timestamp. The label can legitimately stay `Toggle`
for a whole run when no host Click is delivered (for example a headless probe
with no pointer input); `toggle` lines are then absent and `clicks=0`.

## Building

```powershell
dotnet build extensions\samples\Pack.UiOverlay\Pack.UiOverlay.csproj -c Release --nologo
dotnet publish extensions\samples\Pack.UiOverlay\Pack.UiOverlay.csproj -c Release -r win-x64 --nologo
# managed CoreCLR variant (bridge/OREO_NATIVE_EXTENSIONS testing):
dotnet build extensions\samples\Pack.CoreClr.UiOverlay\Pack.CoreClr.UiOverlay.csproj -c Release --nologo
```

The NativeAOT publish output is
`extensions/samples/Pack.UiOverlay/bin/Release/net10.0/win-x64/publish/OreoPack.UiOverlay.dll`.

## Opt-in real-client discovery

Like other packs this sample is not loaded unless a Mods manifest opts in.
R61 packaging copies the publish output and writes
`<workdir>/Mods/UiOverlay/extensions/manifest.json`:

```json
{
  "schema": 1,
  "id": "com.example.oreo-samples-ui-overlay",
  "name": "Oreo C# extension sample (Round 60 UI overlay)",
  "version": "0.1.0",
  "trust": "trusted",
  "components": [
    { "schema": 1, "id": "demo.ui.overlay", "version": "1.0.0" }
  ],
  "runtimes": [
    {
      "kind": "nativeaot-pack",
      "path": "OreoPack.UiOverlay.dll",
      "sha256": "<sha256 of the published OreoPack.UiOverlay.dll>",
      "components": [
        { "schema": 1, "id": "demo.ui.overlay", "version": "1.0.0" }
      ]
    }
  ],
  "permissions": []
}
```

`extensions/samples/manifest.coreclr.ui-overlay.json` is the equivalent
CoreCLR/bridge manifest for headless tests; build `Pack.CoreClr.UiOverlay`
first. The real-client probe/launch itself belongs to R61.

## Real-client E2E (Round 61)

From the repository root (Windows PowerShell 5.1 or PowerShell 7):

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\client-ui-e2e.ps1
# optional: -Runtime CoreCLR -WorkDir .\artifacts\ui-probe-r61\work-coreclr
```

The script writes only below `-WorkDir` (default
`artifacts\ui-probe-r61\work`). It generates a fresh 2-player map beside
`spawn.ini`, installs the published pack at `Mods\UiOverlay\extensions`, runs
the stock control twice and the overlay pack twice with `-SPAWN -NOAUDIO`
(hidden window, bounded auto-leave), then repeats the overlay run twice with
the client's `-SPAWN`-only synthetic pointer driver
(`VERA20K_UI_PROBE_HOVER_AT_FRAME=30`, `VERA20K_UI_PROBE_CLICK_AT_FRAME=60`,
center of the toggle at frame pixels `96,125`) so hover/press/focus/click and
the caption toggle are exercised through the real app input functions. It
asserts the observed OS command line contains `-SPAWN -NOAUDIO`, checks the
audio markers are absent, validates the C# `[UI-OVERLAY]` and Rust
`oreo_ext_ui` trace grammars deterministically across fresh runs, and runs
`--replay-verify` against the recorded replays. Evidence is trace-level plus
simulation hash: no GPU readback/pixel capture and no CUA/desktop input are
used, so the script never claims pixel-level verification.

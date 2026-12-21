# Pack.UiOverlayStates — Round 70 test-only UI state edge-case sample

`UiOverlayStatesDemo/UiOverlayStatesComponent.cs` is a pure `FrameEnd`
component (`demo.ui.states` v1.0.0 schema 1): no simulation state, no world
reads or writes, no `[SaveField]`s. It is a NEW test-only sample; the existing
`UiOverlayDemo` / `Pack.UiOverlay` / `Pack.CoreClr.UiOverlay` sample, packs and
canonical packs are unchanged. No ABI or SDK host change is required.

- Panel `states.panel` at frame pixels `(24, 72) 360x232` (serial 1)
- Title `states.title` at `(36, 82) 320x18`, label `Overlay States` (serial 2)
- Normal button `states.normal` at `(36, 110) 120x30`, label `Normal` /
  `NormalOn` (serial 3), `Visible=true Enabled=true Interactive=true Focusable=true`;
  its OnClick flips the caption and increments `clicksNormal`.
- Disabled button `states.disabled` at `(176, 110) 120x30`, label `Disabled`
  (serial 4), `Enabled=false`, still declared `Interactive=true Focusable=true,
  Visible=true`; OnClick is attached on purpose and would log a `states click`
  + set caption `DisabledFired` if a regression ever dispatched it.
- Hidden button `states.hidden` at `(36, 150) 120x30`, label `Hidden` (serial 5),
  `Visible=false`, still declared `Enabled=true Interactive=true Focusable=true`;
  OnClick is attached on purpose (would log `states click` + `HiddenFired`).
- Hint `states.hint` `(36, 196) 320x16` label `Buttons: normal disabled hidden` (serial 6)
- Footer `states.footer` `(36, 220) 332x16` label `Tab focus / Enter press / Esc release` (serial 7)

All lines use the distinct `[UI-OVERLAY] states` prefix and node names
`states.*`; none match the original overlay's exact grammars
(`component=demo.ui.overlay`, `toggle node=overlay.toggle`, ...). The trace is
always on (no env switch) and is change-only for `state` lines:

- `register` once from `OnRegister`:
  `[UI-OVERLAY] states register component=demo.ui.states version=1.0.0 schema=1 hook=frameend savefields=0 pure=1 nodes=7 interactive=3 normalSerial=3 disabledSerial=4 hiddenSerial=5`
- `state` on the first frame, every pump/status/generation change and after
  every accepted click changes a caption/counter:
  `[UI-OVERLAY] states state pump=ready status=0 generation=1 screenGen=1 screen=2560x1440 flags=1 active=1 screenKnown=1 nodes=7 interactive=3 normal=Normal disabled=Disabled hidden=Hidden clicksNormal=0 clicksDisabled=0 clicksHidden=0 frame=1`
- `click` only from OnClick (i.e. only when `UiBridge.Dispatch` accepted a real
  host Click for an enabled interactive reachable node):
  `[UI-OVERLAY] states click node=states.normal from=Normal to=NormalOn presses=1 generation=1 frame=15`

The host's `ui overlay applied/drawn` counts at 2560x1440 are `nodes=7 runs=6
instances=88` initially; the `NormalOn` caption adds two glyph instances
(`instances=90`).

## Building (dotnet only; no Rust rebuild)

```powershell
dotnet build extensions\samples\Pack.UiOverlayStates\Pack.UiOverlayStates.csproj -c Release --nologo
dotnet publish extensions\samples\Pack.UiOverlayStates\Pack.UiOverlayStates.csproj -c Release -r win-x64 --nologo
dotnet build extensions\samples\Pack.CoreClr.UiOverlayStates\Pack.CoreClr.UiOverlayStates.csproj -c Release --nologo
```

NativeAOT publish output:
`extensions/samples/Pack.UiOverlayStates/bin/Release/net10.0/win-x64/publish/OreoPack.UiOverlayStates.dll`
(backend 1, `nativeaot-component`).

CoreCLR build output:
`extensions/samples/Pack.CoreClr.UiOverlayStates/bin/Release/net10.0/OreoPack.CoreClr.UiOverlayStates.dll`
(backend 2, `coreclr` via `oreo_coreclr_bridge.dll`; runtimeconfig + deps.json
sit beside it).

Round 70 built hashes: NativeAOT `0eb010deb688dd99a43202fb3193dc3f36f4f486345b2bc235d19b58d5fb6801`
(1,400,832 B); CoreCLR `acc0ca27e399c2fa2cb63b343d3c35bdee7b732a4a208310e1070eccf943b12d`
(20,480 B).

## Opt-in real-client discovery

Packs are still auto-discovered only when a Mods manifest opts in. The Round 70
evidence script installs under `<workdir>\Mods\UiOverlayStates\extensions\`:

```json
{
  "schema": 1,
  "id": "com.example.oreo-samples-ui-overlay-states",
  "name": "Oreo C# extension sample (Round 70 UI overlay states, NativeAOT pack)",
  "version": "0.1.0",
  "trust": "trusted",
  "components": [ { "schema": 1, "id": "demo.ui.states", "version": "1.0.0" } ],
  "runtimes": [
    {
      "kind": "nativeaot-pack",
      "path": "OreoPack.UiOverlayStates.dll",
      "sha256": "<sha256 of OreoPack.UiOverlayStates.dll>",
      "components": [ { "schema": 1, "id": "demo.ui.states", "version": "1.0.0" } ]
    }
  ],
  "permissions": []
}
```

`extensions/samples/manifest.coreclr.ui-overlay-states.json` is the CoreCLR
example manifest (bridge + `packs/ui-overlay-states/OreoPack.CoreClr.UiOverlayStates.dll`).

## Real-client E2E (Round 70)

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\client-ui-ui-edge-e2e.ps1
```

The script uses the unchanged `client-ui-os-input-helper.ps1` (`PostMessageW`
only, hidden `-SPAWN -NOAUDIO` client, no CUA/global input) and writes only below
`artifacts\round70\ui-edge`. See
`docs/acceptance-history/ui-edge-r70-2026-12-22.md` for the Round 70 matrix and
its evidence boundaries (hidden-window message/trace/simulation-hash level only;
no pixels, hardware double-click, DPI, letterbox or zoomed-UI claim).

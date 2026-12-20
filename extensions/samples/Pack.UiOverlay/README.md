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

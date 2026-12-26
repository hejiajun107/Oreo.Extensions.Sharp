# LocalAssetDemo / Pack.LocalAssetDemo

A generic C4 consumer of the managed overlay's typed local assets. It uses
only public `Oreo.Extensions` APIs (`UiImage`, `UiNode.Image`, `UiNode.Tint`,
`ExtensionUi.Pump`, `ExtensionUi.TryGetImageInfo`) and has no simulation
state, no world reads/writes and no save fields.

The `demo.local.asset` FrameEnd component builds one overlay tree per host
generation:

| Row | Node rects (frame pixels) | Asset spec | What it exercises |
|---|---|---|---|
| PNG | `(120,140,128,96)` plus a red-tinted copy at `(268,140)` | `probe.png` | A real PNG from the active mod's folder, drawn 1:1 and with a packed RGBA tint |
| PCX | 12 cells of 96x64 at y=280, x=100+112*i | retail PCX candidates (`wolhost.pcx`, `wolacpt.pcx`, `bde_li30.pcx`, ... ) | PCX decode with embedded palette and colour-keyed magenta |
| SHP | 8 cells of 128x96 at y=390, x=100+144*i | `darken.shp`, `repair.shp`, `sell.shp`, `place.shp#frame=10&pal=palette.pal`, `pipbrd.shp#frame=1&pal=palette.pal`, `wrench.shp#frame=3&pal=mousepal.pal`, `pips2.shp#frame=5&pal=palette.pal`, `bombcurs.shp#frame=6&pal=mousepal.pal` | SHP frame on the full canvas, default `cameo.pal` and explicit palette recolour, frame selection |
| status | no draw | `probe.vxl` (Unsupported), `missing_probe_asset.png` (Missing) | typed non-ready statuses |

On every frame it logs change-only `[LOCAL-ASSET] asset name=... status=...
width=... height=... frames=... found=... gen=... frame=...` lines from the
host-reported `UiImageInfo`. PCX/SHP candidates that a player's installation
lacks report `Missing` and draw nothing; the demo stays useful.

## Build and run

```powershell
# NativeAOT thin pack
dotnet publish extensions/samples/Pack.LocalAssetDemo/Pack.LocalAssetDemo.csproj -c Release -r win-x64 -o artifacts/round86/mars/c4/pack-out
# CoreCLR pack (bridge launch)
dotnet build extensions/samples/Pack.LocalAssetDemo/CoreClr/Pack.LocalAssetDemo.CoreClr.csproj -c Release
```

The muted probe script in `artifacts/round86/mars/c4/run-asset-probe.ps1`
creates an isolated run directory, puts the deterministic 128x96 probe PNG in
`Mods/AssetProbe/probe.png`, selects that mod (`--mod AssetProbe`), starts the
client hidden and muted (`-SPAWN -NOAUDIO`) and reads back the real swapchain
(`VERA20K_UI_CAPTURE_DIR` / `VERA20K_UI_CAPTURE_FRAMES`). The pack can also be
run manually with any `OREO_NATIVE_EXTENSIONS=<pack.dll>` launch.

## Limits

Only `UiImage` specs listed in the SDK documentation are decoded: PNG/APNG,
WebP, PCX (8-bit indexed or 3-plane direct RGB), and one SHP frame per spec
with a local `.pal` palette. The demo is a visual/probe consumer, not a
production HUD or a Mars feature.

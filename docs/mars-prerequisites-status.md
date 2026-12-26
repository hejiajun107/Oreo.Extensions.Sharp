# Mars prerequisite closed-loop status (2026-12-26)

Read-only Mars repo untouched (`I:\Oreo.Extensions.Mars`); no per-feature
`Mars*` engine hooks added. Full evidence: `artifacts/round86/mars/**`
(reports `loop0/REPORT.md`, `c7/REPORT.md`, `PRIMITIVES-AUDIT.md`).

## Closed / real muted evidence

### LOOP-0 — package-only authoring loop, config-driven read-only HUD (GREEN)
- Local packages built from current sources (`tools/local_pack/build-local-packages.ps1`):
  - `Oreo.Extensions.Sdk.0.1.0-preview.3.nupkg` (3,368,121 B, sha
    `4951f3ea…`) contains Sdk + Raw + **Bindings**; analyzer-only
    `Oreo.Extensions.Generators.0.1.0-preview.3.nupkg` (54,009 B,
    `f000b65a…`). Version bump in SDK/Generators csproj only.
- Clean local-only-cache external source (no ProjectReferences/private paths)
  restores from preview.3 packages and builds **0 warnings/0 errors**; AOT and
  CoreCLR packs publish. Native `OreoPack.LoopHud.dll` `b18053d5…`; CoreCLR
  `db2bcebb…` (bridge039).
- **16/16 muted runs exit0/audio0/clean unload**, covering debug3 `3ad66b7c…`
  and release3 `49c2344a…` × NativeAOT/CoreCLR × default/override/invalid+
  empty/Enabled=no. Same pack binary; normalized `[LOOP0]` markers diff0 per
  case. Config final-merged `[Oreo.Extensions.LoopHud.StatusHud]`:
  default Title="LoopHud Status"/panel(24,72,460,150); override changes
  title/panel; invalid/empty reports `config-rejected` with no HUD; disabled
  reports active0.
- Live HUD `Ui.Pump` ready generation1 nodes6; reads real values via
  `using Oreo.Extensions;` only incl. FullSurface `Techno.HealthCurrent=300`,
  `IsAlive=true`, raw `TechnoAmmoCurrent/Max=-1`, `ObjectType.AbsorbsPassengers=false`,
  `World.ParityDigest` changing; deliberately invalid read throws and is
  displayed/logged as exception, never fake zero. Author edit proof: changing
  only `DefaultTitle` rebuilds all packs and muted run emits edited title.
- Limits: no independent pixel/screenshot capture (pack markers + accepted
  Ui.Pump only); one fixture/subset of accessors; no epoch/hot-reload; Mars
  `[Mars.UI.*]` still needs pack-side adapter mapping; no LOOP-0.5 write/action
  proof; AOT publish uses machine's existing ILCompiler packs cache.

### C7 — read-only passenger/capacity/CanEnter relation (GREEN for empty-carrier slice)
- New `MarsPrereqProbe`/`Pack.MarsPrereqProbe` (only `using Oreo.Extensions;`,
  pack sha `1156f444…`) muted debug3+release3: **1123 markers each, 1057
  Value reads, 0 exceptions**, normalized diff0, exit0/audio0/clean.
- `World.Global().CanEnterTransport(passenger,transport)`: **169 ordered real
  pairs all Value** → 12 true /157 false; true pairs only house-0
  E1/E1/E2 → FV/HTK/SHAD/BFRT carriers; MTNK(Passengers=0) false both ways;
  Neutral E1 rejected; 8 invalid-ID controls Value false no exception.
- Type facts: FV passengers1/sizeLimit1; HTK/SHAD/BFRT 5/2; others0/0.
  Cargo views: carriers Capacity/Count/TotalSize/IsEmpty e.g. FV1/0/0/true,
  HTK/SHAD/BFRT5/0/0/true, empty stable list; non-carriers HasValue=false;
  primary `PassengerCapacity/TransportSpaceLeft/PassengerCount/SizeLimit/
  GetPassengers` agree with FullSurface and `World.EntityStoreGet(id).PassengerRole`.
  `CanAccept`: FV true for0/1 false2; 5-seat carriers true0/1/2.
- Remaining C7: loaded/non-empty roster states (`Count>0`, passenger IDs,
  InsideTransport/OpenTransport active, spaceLeft<capacity) not exercised;
  typed C1/ART not here; C7 reasons/status-rich rejection and authoritative
  boarding command are C8 separate.

## Not yet closed (general primitives, no Mars-specific hooks)

- **C1** typed feature config text/Missing/Empty/Value is real; still missing
  generic component-visible feature-config epoch/revalidation and a thin
  pack-side `IMarsIniSource` adapter mapping `Mars.UI.*` →
  `Oreo.Extensions.Mars.UI.*` preserving Empty. Proposed SDK-only slice.
- **C2/C3** local selection read/observe + local select/retain/cancel:
  GP-B04, engine/app authorized local model not exposed; `Command::Select` is
  local sim write + triggers, not pure presentation.
- **C4** generic asset resolution + local image/texture drawing: GP-B05;
  existing PCX/SHP/HudPaint internals not exposed to managed overlay.
- **C5** per-object local brightness/tint + bounded redraw: GP-B06;
  existing local look/tint internals not exposed.
- **C6** pointer press/move/release/cancel gesture stream with capture and
  passthrough: GP-B07.
- **C8** generic authoritative replicated player command channel with terminal
  receipts/security/save/replay: GP-B08; only GrantCredits tentative MVP today.
- Mars repo still not wired/published to NuGet; no nuget.org action taken.

The complete dependency-ordered engineering audit (APIs/files/risks/M0–M8) is
in `artifacts/round86/mars/PRIMITIVES-AUDIT.md`. Mars three features remain
NOT usable end-to-end; this closes the authoring-package loop and C7 read
slice only, not Mars product parity or G15.

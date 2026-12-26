# LOOP-0 package-only read-only live HUD

`LoopHudDemo` + `Pack.LoopHud` are the local-preview authoring-loop sample: a
real, config-driven, **read-only** extension built only from the two NuGet
packages produced by this repository (`Oreo.Extensions.Sdk` and
`Oreo.Extensions.Generators`). There is no `ProjectReference`, no private
source include and no engine/Oreo/bridge edit.

> Status: experimental local preview (`0.1.0-preview.3`). There is no public
> package feed yet. The packages and verification evidence in this checkout are
> local artifacts only. This sample is not a Mars feature and makes no general
> "all generated APIs are validated" claim.

## Layout

| Path | Role |
|---|---|
| `extensions/samples/LoopHudDemo/LoopHudComponent.cs` | The component: typed C1 config, generated reads, `Ui.Pump` panel/text HUD. Only public `Oreo.Extensions` APIs are used. |
| `extensions/samples/LoopHudDemo/LoopHudDemo.csproj` | Pure-managed component build; package references only. |
| `extensions/samples/Pack.LoopHud/Pack.LoopHud.csproj` | Thin NativeAOT pack (`nativeaot-component`); compiles the component source via a repo-relative `Compile Include`, package references only. |
| `extensions/samples/Pack.LoopHud/CoreClr/Pack.LoopHud.CoreClr.csproj` | Thin CoreCLR pack (`coreclr`); same package-only pattern. |
| `extensions/samples/Pack.LoopHud/*/nuget.config` | Local-only feed: `<clear />` + local packages directory. |
| `tools/local_pack/build-local-packages.ps1` | Produces the version-matched local `.nupkg` files from the current SDK/Raw/Bindings/Generators source. |
| `tools/local_pack/run-loop0.ps1` | Internal verification pipeline: clean external copy, local-only restore, both packs, 16 muted runs, normalized marker parity. |

`Oreo.Extensions.Sdk.0.1.0-preview.3.nupkg` contains
`lib/net10.0/Oreo.Extensions.Sdk.dll`, `Oreo.Extensions.Sdk.Raw.dll` and
`Oreo.Extensions.Bindings.dll`. `Oreo.Extensions.Generators` is
analyzer-only (`analyzers/dotnet/cs/Oreo.Extensions.Generators.dll`).

## Author steps (from the repository root)

```powershell
# 1. Produce the local preview.3 packages (no nuget.org push/publish).
pwsh -NoProfile -File tools/local_pack/build-local-packages.ps1
# -> artifacts/round86/mars/loop0/packages/*.nupkg

# 2. Build the pure-managed component against the two packages.
dotnet build extensions/samples/LoopHudDemo/LoopHudDemo.csproj -c Release

# 3. Publish the NativeAOT pack (Windows x64) and/or build the CoreCLR pack.
dotnet publish extensions/samples/Pack.LoopHud/Pack.LoopHud.csproj -c Release -r win-x64
dotnet build extensions/samples/Pack.LoopHud/CoreClr/Pack.LoopHud.CoreClr.csproj -c Release
```

Expected pack outputs:

- NativeAOT: `extensions/samples/Pack.LoopHud/bin/Release/net10.0/win-x64/publish/OreoPack.LoopHud.dll`.
- CoreCLR: `extensions/samples/Pack.LoopHud/CoreClr/bin/Release/net10.0/OreoPack.LoopHud.CoreClr.dll`
  plus its `.runtimeconfig.json` and the SDK/Raw/Bindings assemblies copied next
  to it. `CopyLocalLockFileAssemblies=true` is required for the package-only
  CoreCLR pack; hostfxr loads those dependencies from the pack directory.

The sample `nuget.config` files pin the local feed to
`I:\vera\artifacts\round86\mars\loop0\packages`; change that path if the
repository is moved to another machine. NativeAOT publish additionally needs
the normal .NET 10 NativeAOT toolchain packs (Microsoft ILCompiler/runtime
packs). Those are supplied by the installed toolchain/global package cache,
not by the Oreo extension feed.

## Configuration (typed C1, final-merged INI)

Section: `[Oreo.Extensions.LoopHud.StatusHud]` (the leading `Oreo.Extensions.`
prefix is required by the public typed feature channel).

| Key | Type | Default | Validation / policy |
|---|---|---|---|
| `Enabled` | bool | `true` | `yes/true/1/on` or `no/false/0/off`; explicit empty rejected |
| `Title` | string | `LoopHud Status` | explicit empty rejected (does **not** silently fall back to default) |
| `X` | int | `24` | inclusive `0..4096` |
| `Y` | int | `72` | inclusive `0..4096` |
| `Width` | int | `460` | inclusive `160..2048` |
| `Height` | int | `150` | inclusive `132..2048` |

Missing keys resolve to their declared typed defaults. A non-empty value that
fails type/range validation is `Invalid`; an explicit empty is `Empty` and is
rejected for all six keys. **Any unresolved key rejects the whole HUD**:
one `[LOOP0] config-rejected ... active=0` line is logged and no panel is
built or pumped. `Enabled=no` logs `config-disabled ... active=0` and also
builds no panel. There is no partial initialization.

The values are read once, lazily, at the first `TechnoUpdate` hook (rules are
available there) through `FeatureIniSchema` / `TypedFeatureSection` over the
public `ExtensionContext.TryReadFeatureIni` channel. Configuration comes from
the final-merged rules (`[Oreo.Extensions.LoopHud.StatusHud]` in a map/INI
layer, or the equivalent rules layer the engine loads). Example layer:

```ini
[Oreo.Extensions.LoopHud.StatusHud]
Enabled=yes
Title=LoopHud Override Active
X=320
Y=140
Width=520
Height=170
```

The sample is stateless (`[SaveField]` count 0) and claims **no** epoch,
hot-reload or persistence behaviour. Change the INI/layer and restart to see
the new config; no rebuild is needed.

## What the HUD does

- `OnTechnoUpdate(ref TechnoUpdateCall)` captures the first engine-observed
  `MTNK` whose `Owner.Index == 0` (fixture subject `0x166`, type hash
  `0xef1b93af2dc8a34f`, cell `(20,20)`).
- Every `FrameEnd` (`OnFrame`) reads once per tick, not per node/element:
  - existing control `Techno.Health` (fixture: `300`), `Techno.TypeNameHash`,
    `ObjectType.Cost` (`700`);
  - new FullSurface reads `Techno.HealthCurrent` (`300`), `Techno.IsAlive`
    (`true`), `Techno.TechnoAmmoCurrent` / `Techno.TechnoAmmoMax` (raw `-1` on
    this fixture; displayed raw, never converted to zero), and
    `ObjectType.AbsorbsPassengers` (`false`);
  - FullSurface live view `World.Global().ParityDigest.EntityCount` (`4`, then
    `5`) and `EntityStateHash` (observed `0x665e737ea8bcd4f6` →
    `0x7a02bb49578de706` → `0xe42f4d8502dc9b7e`);
  - a deliberate negative read: `ObjectType.FromTypeNameHash(0xDEADBEEFDEADBEEF).Cost`
    throws `InvalidOperationException`; the HUD catches it per field and
    renders `NEG EXCEPTION:InvalidOperationException` — no fake zero.
- The UI is one non-interactive `Panel` (`loophud.panel`, configured X/Y/W/H)
  with a `Text` title (`loophud.title`, configured title) and five `Text` rows
  (HP/alive, ammo, type/absorb, world digest, negative probe). Row `Text` is
  updated in place each tick before `context.Ui.Pump(BuildRoot)`; the existing
  VUI1 bridge diffs the changed labels. No `Button`, operation, hook or write
  is added. Nothing calls `Heal`, `SetMission`, `AddMoney` or any replicated
  command.

Only this small validated subset is claimed. The rest of FullSurface remains
generated/experimental. Raw ABI values such as `-1` ammo are reported as
observed raw data, not interpreted business quantities. Mars `[Mars.UI.*]`
INI sections still need their pack-side mapping to a valid
`Oreo.Extensions.<...>` section; this sample uses the supported prefix directly.

## Expected markers and evidence

Every component log line starts with `[LOOP0]`:

- accepted config: six `config key=...` lines plus `config-accepted ...`;
- target observation: `target subject=...`;
- local HUD submission: `hud-build`, `hud-tree`, `hud-pump ... pump=ready
  status=0 generation=1 nodes=6`, and `hud-text ...` rows;
- per-read outcomes: `live frame=N read label=... status=Value|EXCEPTION ...`.

The complete muted matrix (NativeAOT + CoreCLR × debug3/release3 ×
default/override/invalid/disabled), replay hash comparison, package/pack
hashes, exact commands and limitations are in
[`artifacts/round86/mars/loop0/REPORT.md`](../../../artifacts/round86/mars/loop0/REPORT.md).
The verification covers local marker submission (`Pump` ready/status 0 and
host UI capability active); an independent pixel screenshot/PPM readback was
not part of LOOP-0 and remains a gap for a visual-pixel claim.

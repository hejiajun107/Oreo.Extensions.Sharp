# Feature-configuration epoch and revalidation (C1, generic)

Status: implemented and validated for the generic SDK slice. No feature-specific
name, adapter or API is involved; no engine, Host ABI, Raw binding, INI parser
or persistence code changed.

This guide is for pack authors who cache parsed
`[Oreo.Extensions.<...>]` feature configuration and need to know when that
cache may be stale after a scenario/map reload, a snapshot restore/adoption or
a runtime reinitialization.

## What was missing

- `ExtensionContext.TryReadFeatureIni` and the typed
  `FeatureIniSchema`/`TypedFeatureSection` layer already read the
  final-merged category-4 feature store live, with distinct `Missing`,
  `Empty` and `Valid` outcomes. They cache nothing themselves.
- The engine already announces a process-wide monotonic scenario epoch through
  the optional `oreo_ext_on_scenario_epoch` export, with bit 63 marking a
  snapshot restore/adoption. The generated pack runtime consumed it only for
  packs with typed-INI type extensions (plus OEXT/auto-script state). A pack
  that only declares components and `[OreoFeatureIni]` configuration had no
  component-visible signal that its cached values might be stale.
- `OreoTypeExtensionRegistry.ScenarioEpoch` is specific to typed-INI
  `[OreoTypeExtension]` instances and is deliberately not used as the generic
  contract.

## The generic mechanism

All new public types live in `Oreo.Extensions` (`Oreo.Extensions.Sdk`,
`FeatureConfigEpoch.cs`). The generated pack runtime makes four small call
sites into the holder for every pack with components; nothing else in the
generator or engine changed.

### Component-visible epoch: `OreoFeatureConfigEpoch`

```csharp
OreoFeatureConfigSnapshot snapshot = OreoFeatureConfigEpoch.Current;
// snapshot.Generation       long, monotonic, starts at 0
// snapshot.ChangeKind       OreoFeatureConfigChangeKind
// snapshot.ScenarioEpoch    last engine scenario epoch announced in this process (0 before the first)
// snapshot.IsRestore        true only for ScenarioRestored
// snapshot.IsCurrent        snapshot.Generation == OreoFeatureConfigEpoch.Generation
long generation = OreoFeatureConfigEpoch.Generation;       // convenience
long next = OreoFeatureConfigEpoch.Invalidate();            // explicit pack-side invalidation
```

`OreoFeatureConfigChangeKind` values:

| Transition | When it happens | Generation | `ScenarioEpoch` | `IsRestore` |
|---|---|---|---|---|
| `None` | before any runtime lifecycle event | 0 | 0 | false |
| `Initialized` | first successful generated `oreo_ext_initialize` (after all `OnRegister` calls) | +1 | 0 for the first active runtime; retained if another runtime is already active | false |
| `Reinitialized` | generated initialize called again without an intervening shutdown | +1 | retained | false |
| `ScenarioChanged` | engine `begin_scenario_epoch`: fresh match/map/restart/next mission, announced at the shell-to-loading boundary with the restore flag clear | +1 | set to that epoch (flag stripped) | false |
| `ScenarioRestored` | engine `restore_scenario_state`: snapshot load/adoption, restore flag set | +1 | set to that epoch (flag stripped) | true |
| `Invalidated` | a pack calls `OreoFeatureConfigEpoch.Invalidate()` (for example after its own hot-reload signal) | +1 | unchanged | false |
| `Shutdown` | generated `oreo_ext_shutdown` (including a teardown that throws part-way) | +1 | 0 if the last active runtime shut down; retained while another runtime remains active | false |

Guarantees and deliberate limits:

- **Atomic snapshot.** `Current` reads generation, scenario epoch and change
  kind under one lock; `Snapshot` is a value type with equality over all three
  fields. No allocation and no callback is invoked by any transition.
- **No notification callback.** The engine announces a fresh scenario epoch
  before the incoming world and its rules are installed. Reading configuration
  synchronously from an epoch notification would therefore be wrong. Compare
  `IsCurrent`/`Generation` lazily in your next hook and read there.
- **Restore revalidates by default.** Unlike typed-INI type-extension
  instances (which keep reference identity across same-match save/load),
  feature-configuration generation advances on `ScenarioRestored` too, so a
  cache never serves pre-restore values. A pack that knows its values cannot
  change across a same-match restore can inspect `IsRestore`/`ChangeKind` and
  deliberately keep its cache; the SDK cache below always re-reads.
- **Reinitialization revalidates.** Repeated initialize without shutdown keeps
  component objects and state, rebinds the generated component context to the
  current host, and advances the generation so the component re-reads.
- **Shutdown invalidates.** A later runtime generation can never mistake values
  cached by an earlier one as current.
- **Exact duplicate epoch is idempotent.** The generated epoch export already
  ignores a repeat of the same raw epoch (including the restore flag); a
  repeated notification therefore does not advance generation. Zero is never a
  valid epoch and is ignored.
- **Process-wide holder.** Like the SDK's other runtime registries, the holder
  is static. When several pack runtimes are loaded in one process, any
  runtime's lifecycle transition advances the shared generation, which
  conservatively invalidates every pack's cache (re-reading is always safe);
  `ChangeKind`/`ScenarioEpoch` report the latest transition. `ScenarioEpoch`
  is the engine scenario epoch of the active runtime generation: it is 0
  after the first runtime initializes and after the last runtime shuts down,
  is retained across a repeated initialize of an active runtime, and is
  updated by the next fresh/restore notification.
- **No hot-reload claim.** Only the transitions above advance the generation.
  The holder does not poll the host or watch rules files. If a pack has its own
  reason to believe its values changed without a new scenario epoch, call
  `Invalidate()`.
- **Managed bookkeeping only.** Generations are never mixed into simulation
  state, hashes, saves, replays or network data.
- **Rebuild requirement.** Automatic transitions come from the generated pack
  runtime. A pack binary produced by an older generator does not call the
  holder, so its generation stays at 0 until the pack is rebuilt with the
  updated SDK/generator (live `TypedFeatureSection.Read` calls keep working).
  No engine change or new ABI is needed for rebuilt packs on existing
  extension-enabled hosts.

### Recommended cache: `OreoFeatureConfigCache<T>`

```csharp
using Oreo.Extensions;

[OreoExtension(Id = "example.my.feature", Version = "1.0.0", Schema = 1)]
[OreoHookBinding(OreoAbi.HookFrameEnd)]
public partial class MyFeatureComponent : OreoExtensionBase
{
    private readonly OreoFeatureConfigCache<MyConfig> _config = new(section => new MyConfig(
        Enabled: section.Read(MySchema.Enabled),
        Count: section.Read(MySchema.Count),
        Title: section.Read(MySchema.Title)));

    private TypedFeatureSection? _section;
    private ExtensionContext? _context;

    public override void OnRegister(ExtensionContext context)
    {
        _context = context;
        _section = MySchema.Bind(context); // generated schema or new FeatureIniSchema("Oreo.Extensions.Example.MyFeature")
    }

    public override void OnFrame(long frame)
    {
        ExtensionContext? context = _context;
        TypedFeatureSection? section = _section;
        if (context == null || section == null) return;

        // One loader call per feature-config generation; same generation is
        // served from memory without any IniValue host callback.
        MyConfig current = _config.Get(section);
        // ... use current.Enabled / current.Count / current.Title ...
    }
}
```

`MyConfig` can hold `OreoFeatureValue<T>` results directly or any parsed
immutable model built from them. `Get(section)` captures
`OreoFeatureConfigEpoch.Current` before invoking the loader and tags the value
with that snapshot, so a transition that lands during loading leaves the entry
stale for the next call. The loader runs under a lock (one call at a time;
concurrent callers share the result), a loader exception propagates unchanged
and caches nothing, and `Invalidate()` forces the next `Get` to reload.
`IsCurrent` and `Snapshot` expose the cache state. The loader must not call
`Get` on the same cache instance.

A manual cache is equally valid:

```csharp
private long _cachedGeneration = -1;
private MyConfig? _config;

private MyConfig GetConfig(TypedFeatureSection section)
{
    long generation = OreoFeatureConfigEpoch.Generation;
    if (_config == null || generation != _cachedGeneration)
    {
        _config = Load(section);       // TypedFeatureSection.Read<T> per key
        _cachedGeneration = generation;
    }
    return _config;
}
```

## Semantics that do not change

- `TryReadFeatureIni`/`TypedFeatureSection.Read` stay live per call; the epoch
  layer adds no cache to the raw or typed reader.
- `Missing` (key absent), `Empty` (explicit `Key=`, including a later layer's
  empty clearing an earlier value) and `Valid`/`Found` (non-empty authored
  value) remain distinct before and after every transition. Invalid authored
  data is still `Invalid` and never falls back to a declared default.
- Explicit-empty persistence in binary saves (`IniFile.feature_state` in the
  engine) is untouched: no engine serializer, wire marker, rules parser or
  snapshot layout was edited by this slice. Existing engine
  `extension_ini`/persistence tests remain the authority for save/reload of
  explicit empties.

## Engine and generated-runtime wiring

No new Host API, ABI struct, export or Raw binding was added. The engine
already calls the generated optional `oreo_ext_on_scenario_epoch(epoch)`:

- fresh scenario: `begin_scenario_epoch()` calls it with the epoch flag clear;
- restore/adoption: `restore_scenario_state()` calls it with bit 63 set.

`OreoExtensionGenerator` now emits, inside the existing generated runtime:

- `OreoFeatureConfigEpoch.OnScenarioEpoch(scenarioEpoch, restore)` in the
  generated `OreoExtOnScenarioEpoch` for every initialized pack, before the
  OEXT/auto-script/type-extension resets (so not only `hasTypeExtensions`
  packs);
- `OreoFeatureConfigEpoch.OnRuntimeInitialized()` after the first
  `OnRegister` loop succeeds, `OnRuntimeReinitialized()` in the repeated
  initialize-without-shutdown branch;
- `OreoFeatureConfigEpoch.OnRuntimeShutdown()` in generated shutdown's
  `finally` block.

These calls only update managed counters under a lock; they do not read INI,
invoke pack code or alter existing reset behavior. Generated code reaches them
through the normal public SDK surface; the three methods are marked
`[EditorBrowsable(EditorBrowsableState.Never)]` and are not intended for pack
code.

## Verification

Artifacts for this slice are under ignored
`artifacts/round86/mars/feature-epoch/` (logs/marker copies).

### Managed generated-runtime harness (CoreCLR, fake host)

`extensions/tests/FeatureConfigEpochTests` drives the **real generated**
CoreCLR pack `extensions/samples/Pack.CoreClr.FeatureEpochProbe` (built from
`extensions/samples/FeatureEpochDemo`, with a generated `[OreoFeatureIni]`
schema and a component using `OreoFeatureConfigCache<T>`) through
`OreoManagedEntry.Initialize/Dispatch/OnScenarioEpoch/Shutdown`. Its fake
`OreoHostApi` serves category-4 values from a mutable final-merged dictionary,
models the explicit-empty NUL wire marker, counts every `IniValue` callback
and records `context.Log` markers.

```powershell
dotnet run --project extensions/tests/FeatureConfigEpochTests/FeatureConfigEpochTests.csproj -c Release
```

Result: **53 passed, 0 failed**, `FEATURE CONFIG EPOCH TESTS OK`, build
0 warnings/0 errors. Coverage:

- generation 0/`None` before lifecycle; initialize -> generation 1
  `Initialized`; no feature read at initialize/epoch/shutdown boundaries;
- first observation loads once; subsequent same-generation frames perform
  **zero** `IniValue` callbacks and keep `reloads=1`;
- fresh epoch -> generation 2 `ScenarioChanged`, scenario 1: rules change
  replaces every previously cached scalar/list value (Missing/Empty/Valid
  statuses checked individually); next frame reuses cache with zero callbacks;
- restore epoch -> generation 3 `ScenarioRestored`, scenario 2, `IsRestore`:
  cache re-reads; repeated identical restore raw epoch does not advance
  generation or re-read;
- next fresh epoch -> generation 4: invalid bool/int are `Invalid` without
  defaults, explicit-empty `Title`/`Tags` are `Empty` (not Missing), absent
  keys are `Missing` and apply only declared defaults, canonical enum spelling
  is preserved; no stale values from prior epochs;
- explicit `Invalidate()` -> generation 5 `Invalidated`, scenario epoch
  unchanged, next frame re-reads updated rules;
- repeated initialize without shutdown -> generation 6 `Reinitialized`,
  component state survives and cache re-reads;
- shutdown -> generation 7 `Shutdown`, scenario epoch back to 0; initialize
  after shutdown -> generation 8 `Initialized`, scenario epoch 0, fresh
  component cache reads again;
- zero epoch ignored; duplicate restore epoch idempotent;
- `OreoFeatureConfigCache<T>` unit checks: snapshot equality/currentness,
  same-generation reuse, stale on generation change, explicit cache
  invalidation, loader exception propagates and is not cached, zero epochs
  ignored, concurrent `Get` calls run the loader once and share the result.

### Real muted NativeAOT client evidence

Pack: `extensions/samples/Pack.FeatureEpochProbe`, published NativeAOT win-x64
to `pack-out/OreoPack.FeatureEpochProbe.dll`
(sha256 `4cbefd930fc10b103c71fc19118d0632be145fe70bb314e902e54c382d609789`).
Host: existing extension-enabled `Oreo\target\debug\vera20k.exe`
(sha256 `3ad66b7c…e314458`) and `release\vera20k.exe`
(sha256 `49c2344a…ff863`), run muted with `-SPAWN -NOAUDIO`, 60 frames, via
the existing runtime probe runner; the feature section is appended to the
spawn map INI as a map-level final-merged layer.

| Run | Config | Result |
|---|---|---|
| debug, override | `[Oreo.Extensions.Example.FeatureEpoch] Enabled=yes, Count=7, Title=Muted Override, Optional=present, EmptyText=, Tags=one, two, Mode=slow` | exit 0, clean unload, audio 0, 60 markers |
| debug, default | section absent | exit 0, clean unload, audio 0, 60 markers |
| debug, invalid/empty | `Enabled=maybe, Count=999, Title=, Tags=, Mode=fast` (`Optional`/`EmptyText` absent) | exit 0, clean unload, audio 0, 60 markers |
| release, override | same as debug override | exit 0, clean unload, audio 0, 60 markers; normalized debug/release markers diff **0/60** |

Observed markers (first frame in each run, unchanged through frame 60):

- override: `gen=2 kind=ScenarioChanged scenario=1 restore=false cachedGen=2
  current=true reloads=1 frames=1 enabled=Valid/True/False/True/yes
  count=Valid/True/False/7/7 title=Valid/True/False/Muted Override/Muted
  Override optional=Valid/True/False/present/present
  emptyText=Empty/True/False// tags=Valid/True/False/[one,two]/one, two
  mode=Valid/True/False/Slow/slow`
- default: `gen=2 kind=ScenarioChanged scenario=1 restore=false cachedGen=2
  current=true reloads=1 frames=1 enabled=Missing/True/True/False/
  count=Missing/True/True/3/ title=Missing/True/True/default-title/
  optional=Missing/False/False/null/ emptyText=Missing/True/True/fallback/
  tags=Missing/True/True/[alpha,beta]/ mode=Missing/True/True/Fast/`
- invalid/empty: `enabled=Invalid/False/False/False/maybe
  count=Invalid/False/False/0/999 title=Empty/False/False/null/
  optional=Missing/False/False/null/ emptyText=Missing/True/True/fallback/
  tags=Empty/False/False/null/ mode=Valid/True/False/Fast/fast` — invalid
  authored values never fall back to declared defaults, explicit `Title=` and
  `Tags=` are `Empty` (not `Missing`), and absent keys stay `Missing`.

This shows in a real muted NativeAOT run that the component-visible generation
is 2 at the first hook of the first fresh scenario (initialize generation 1,
then the fresh-scenario notification), that the typed cache loads once, that a
map-level override replaces the defaults, that explicit `EmptyText=` is a
distinct `Empty` with value `""` while absent keys stay `Missing`, and that
canonical enum spelling and list parsing work. The release build produces
identical normalized marker payloads.

### What is not covered here

- A single muted process start only exercises the first fresh scenario epoch.
  Multi-epoch fresh/restore/reinit behavior is covered by the generated
  runtime harness with a fake host, not by an in-engine rematch or save/load
  round trip on the real client.
- The scenario restore-flag path is exercised through the generated
  runtime harness; no real savegame restore was run for this slice.
- Explicit-empty binary save/reload persistence is engine-owned and was not
  changed or re-verified here; see the existing C1 persistence evidence in
  `docs/ROADMAP.md` / acceptance history.
- No live rules hot reload, no config-section entries API, no per-feature adapter and
  no new engine ABI are provided or claimed by this slice.

## Files

- `extensions/src/Oreo.Extensions.Sdk/FeatureConfigEpoch.cs` (new: holder,
  snapshot, change kind, generic cache)
- `extensions/src/Oreo.Extensions.Sdk/FeatureIni.cs`,
  `extensions/src/Oreo.Extensions.Sdk/TypedApi.cs` (XML documentation only)
- `extensions/src/Oreo.Extensions.Generators/OreoExtensionGenerator.cs`
  (generated runtime wiring: epoch, initialize/reinitialize, shutdown)
- `extensions/samples/FeatureEpochDemo/` (generic sample schema + component)
- `extensions/samples/Pack.FeatureEpochProbe/` (NativeAOT pack),
  `extensions/samples/Pack.CoreClr.FeatureEpochProbe/` (CoreCLR pack for the
  generated-runtime harness)
- `extensions/tests/FeatureConfigEpochTests/` (53-check managed harness)

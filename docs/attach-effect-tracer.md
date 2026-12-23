# AttachEffect tracer — first iteration notes

`extensions/samples/AttachEffectDemo` is the first code iteration under
[RFC 0001](rfcs/0001-generic-extension-bindings.md) using the Kratos-style
`AttachEffect` anchor. It is a **small compile-verified tracer**, not the full
feature and not yet runtime-validated.

## What the tracer already composes from public SDK primitives

- `[OreoObjectExtension(Owner = ObjectCategory.Techno)]` with `[SaveField]`
  per-object extension state (`RemainingFrames`, `Stacks`, `PendingAttach`,
  `TotalAttached`).
- `[OreoExtension]` / `[OreoHookBinding]` / `[OreoGlobal]` dispatch on the
  existing `HookTechnoReceiveDamage` decision hook to observe a real damaging
  hit without cancelling it.
- C1 alpha feature settings: on register the tracer reads optional raw keys
  from `[Oreo.Extensions.Demo.AttachEffect]` through
  `ExtensionContext.TryReadFeatureIni` (`Enabled`, `DurationFrames`,
  `FirepowerFixedPoint`, `AnimationIndex`) lazily in the first simulation hook
  (the Host rules pointer is installed for hooks, not `OnRegister`); missing
  keys keep documented defaults and host/access errors are logged. Typed
  validation and missing-vs-explicit-empty distinction are still pending full
  C1. A real muted debug probe validated the C1 path (`Found` values from a
  map-layer override and `Missing` when absent) and the new generic read-only
  object properties; that probe is separate from this compiled tracer.
- `OnTechnoUpdate` deterministic per-object tick to apply a timed generic
  stat modifier `Techno.Modify(ModifierStat.FirepowerMultiplier,
  ModifierOp.Multiply, …)` and attach an animation through
  `Techno.AttachAnimation`.
- No AttachEffect-named engine API is used; the component builds with zero
  warnings against the public SDK/generator.

## What is still missing before this can be a complete AttachEffect implementation

These are the real platform gaps exposed by the tracer; they should be solved as
general primitives, not as AttachEffect-specific hooks:

1. **C1 functional INI (full)** — the tracer now reads raw values from
   `[Oreo.Extensions.Demo.AttachEffect]`, but typed schema/range validation,
   missing-vs-explicit-empty distinction, reload/epoch rules and
   warhead/weapon-trigger matching are still missing; defaults remain in code.
2. **Type/ART/object read model** — a generic way to match warheads/weapons by
   string ID and read type metadata without hard-coded indices.
3. **Multiple effect kinds/instances and stack policy** — the tracer owns one
   timer and one firepower slot. General per-object extension state can hold
   richer records, but typed collections/keys and stable identity across
   save/load/remaps need to be proven.
4. **Modifier feedback/removal** — timed `Modify` calls work through the
   existing action, but there is no generic handle/receipt to observe expiry or
   cancel exactly, and effect groups are numeric conventions rather than a
   typed general contribution registry.
5. **Owned animation lifecycle + presentation** — `AttachAnimation` exists, but
   a generic owned-animation handle/detach-on-expire and per-object brightness/
   tint hook are still needed for a faithful visual effect.
6. **Full generic contribution stages** — firepower modifier is available;
   armor/speed/ROF/multiplier queries are wired, but adding an arbitrary new
   stat stage must not become an AttachEffect-specific engine change. A generic
   stage-contribution contract and deterministic ordering remain design work.
7. **Runtime proof** — the component compiles (`dotnet build -c Release`) and
   `extensions/samples/Pack.AttachEffectDemo` packages it as a NativeAOT test
   pack. The pack was loaded in a real muted hidden client: it registered,
   read C1 overrides from a map-layer `[Oreo.Extensions.Demo.AttachEffect]`
   section (`enabled=1 frames=123 firepower=131072 anim=0`), ran to the
   requested 120 frames and shut down cleanly with audio0. **No damaging hit
   occurred in that probe**, so the actual attach → timed modifier →
   animation → expiry path and twin LAN/save/replay/CoreCLR parity are still
   unverified. Those checks are required before claiming any AttachEffect
   parity.

## Next iteration

1. Finish C1 configuration storage/runtime so this tracer reads an INI section
   instead of constants.
2. Add a generic typed modifier/contribution registry and owned-animation
   handle in the public host surface.
3. Add a thin NativeAOT and CoreCLR pack for the tracer, then validate one
   deterministic attach/tick/expire path in muted twins, save/load and replay.
4. Only after the generic primitives are proven, expand to the full set of
   Kratos AttachEffect variants — all in extension code.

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
- C1 typed feature settings (`AttachEffectConfig.cs`): the tracer reads
  `[Oreo.Extensions.Demo.AttachEffect]` lazily in the first simulation hook
  through the SDK `FeatureIniSchema` / `TypedFeatureSection` layer — `Enabled`
  (Bool default true), `DurationFrames` (Int 1..60000 default 300),
  `FirepowerFixedPoint` (Long >=1 default 98304), `AnimationIndex`
  (Int >=0 default 0), `EmptyPolicy` (Enum `UseDefault`/`Reject`, default
  Reject). Missing keys record Missing+UsedDefault; explicit empty follows the
  declared policy; Invalid and host failures never become typed defaults (the
  sample keeps only a logged/counted built-in fallback, never reported as a
  typed default). Per-key status/usedDefault/value/raw/error lines and a
  configured summary are logged.
- Canonical generated hooks: overrides use generated
  `TechnoReceiveDamageHookPayload/Result` (observe-only, payload/result
  untouched) and `TechnoUpdateHookPayload`.
- Generated canonical reads: `OnTechnoUpdate` reads
  `Oreo.Extensions.Bindings.Techno` snapshot/live, `Transport` and `House`
  for up to 6 subjects and logs status/values without faking unsupported
  fields (e.g. optional turret status Unsupported); reads happen before the
  Enabled early return.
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
   pack (`cbcdd5b0…`). Eight real muted hidden probes (4 config variants ×
   debug `89026bbd…` + release `9b8424ef…`, 120 frames, audio0, clean exit)
   prove: missing→typed defaults (`300/98304/0/Reject`), valid map override
   (`123/131072/0`), `EmptyPolicy=UseDefault` with explicit empties vs Invalid
   `DurationFrames=0` never defaulting, and `Enabled=no`. Generated canonical
   reads were `Present` on all 16 lines per probe (**128/128** Techno
   snapshot/live, Transport including roster constants 300/128, House
   credits; optional turret status truthfully Unsupported where absent). A
   managed config-edge harness passed **201/201** checks. **No damaging hit
   occurred in any probe** (queue/attach/expire lines 0), so actual
   damage-triggered queue → `Modify(FirepowerMultiplier)` →
   `AttachAnimation` → tick → expiry, weapon/warhead canonical reads (host
   bridge currently Unsupported for those families), Mars UI wiring and
   LAN/save/replay/CoreCLR parity remain unverified; those checks are
   required before claiming any AttachEffect parity.

## Next iteration

1. Finish C1 configuration storage/runtime so this tracer reads an INI section
   instead of constants.
2. Add a generic typed modifier/contribution registry and owned-animation
   handle in the public host surface.
3. Add a thin NativeAOT and CoreCLR pack for the tracer, then validate one
   deterministic attach/tick/expire path in muted twins, save/load and replay.
4. Only after the generic primitives are proven, expand to the full set of
   Kratos AttachEffect variants — all in extension code.

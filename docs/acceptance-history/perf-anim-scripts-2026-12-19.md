# Round 49 performance assessment: `Scripts=` on Anim (and Bullet / SuperWeapon)

Author: perf-anim (read-only analyst). Written 2026-12-19 ~15:30 (+08:00).
Scope: read-only inspection of `I:\vera` (HEAD `a727e4e`) and `I:\vera\Oreo` (HEAD `590a8f8`) plus the in-progress Round 49 working tree; one quick run of the prebuilt `bench-runner.exe`; no cargo/dotnet build, no tracked file edits.

**Snapshot caveat.** Round 49 is being implemented concurrently. The WIP findings below refer to this snapshot (SHA-256 prefix / mtime):

| file | snapshot |
|---|---|
| `extensions/src/Oreo.Extensions.Sdk/AutoScriptHost.cs` (new) | `E138033FAC8D99B8` / 15:22:27 |
| `extensions/src/Oreo.Extensions.Sdk/ScriptInstance.cs` | `276A697BBDAAFFD5` / 15:21:57 |
| `extensions/src/Oreo.Extensions.Generators/OreoExtensionGenerator.cs` | `972D2021C93E3B7F` / 15:22:58 |
| `extensions/src/Oreo.Extensions.Sdk/Abi.cs` | `12949FEEB7D4CD57` / 15:21:24 |
| `extensions/src/Oreo.Extensions.Sdk/Component.cs` | `35A707BF7874860D` / 15:21:41 |
| `ext-coreclr-bridge/src/lib.rs` | `23FA31221DED422B` / 15:20:46 |
| `Oreo/src/sim/ext_native.rs` (+ `ruleset*.rs`) | `8616FDA202C22519` / 15:27:05 |

If the code changed after that, re-check the line numbers before acting. Committed code is cited without the WIP caveat.

---

## 1. Verdict

**Putting `Scripts=` on Anim is affordable if — and only if — unscripted Anim types stay out of managed code. The WIP auto-host as written does not guarantee that, and would make every unscripted Anim pay managed dispatch twice per frame plus several heap allocations, in every pack that registers any `[OreoScript]`.**

* **No Anim type has `Scripts=` (typical case):** with engine-side gating the incremental cost is two extra engine-side lookups per Anim per frame (~0.03–0.08 µs/Anim/frame, zero FFI, zero managed allocations). Without gating, the WIP accept-all host costs roughly **0.3–1.0 µs/Anim/frame and ~4–8 small managed allocations/Anim/frame** (NativeAOT; more on CoreCLR) — at 1,000 live Anim objects that is ~0.3–1.0 ms/frame (~1–3% of a 33 ms frame) plus GC pressure.
* **Scripted Anim objects:** the inherent cost is per scripted instance, not per Anim type: first update mounts the scripts (~tens of micro-allocations per Anim and ~2–5 µs one-time), then each frame runs both `OnUpdate` and `OnLateUpdate`. Roughly **0.5–1.5 µs/scripted-Anim/frame for a trivial script**; **~2–3 µs** if the script performs a host call such as `AddMoney` every frame (anchor: measured `ScriptsDemo` Techno slope below). 100 scripted anims among 1,000 total (~10%) fits in ~0.05–0.25 ms/frame gated; 1,000 of 1,000 scripted is ~0.5–3 ms/frame and is the only case where Anim scripts become a first-order frame cost.
* **Hidden global cost — serial object pass:** merely declaring capabilities for hooks 8/9/10/11 (`serial_object_hooks_active()` in `Oreo/src/sim/world/object_turn.rs:1906-1907`) disables the parallel turn streams whenever `turn_streams` is on. The WIP adds those capability bits to *every pack with any `[OreoScript]`*, even if its scripts are Techno-only and the rules have no Anim/Bullet `Scripts=` entries at all. This probably outweighs the per-Anim dispatch cost when it triggers, and must be measured separately.
* **SuperWeapon:** Hook 13 is low-frequency (per launch); plan lookup and synthetic-handle manager are negligible. The one-time plan resolve per SuperWeapon type is the only notable cost. No per-frame risk.

All microsecond figures in this report are **analytical estimates (±2×)** from operation counts and the non-Anim anchors in §4. There is no Anim benchmark in the repository today; §6 specifies how to measure it.

---

## 2. Engine Anim / Bullet hot paths

### 2.1 Creation (no extension hook)

* All Anim producers (`spawn_combat_explosion_anim`, muzzle flashes, death debris, etc.) funnel into `spawn_anim_at_world_with_constructor` (`Oreo/src/sim/anim_class/spawn.rs:1394-1544` for the reviewed body; `AnimStore::insert` at `store.rs:139-152`).
* Stable ids come from `ObjectSubstrate::allocate_stable_id` (`substrate.rs:638-640`), monotonically increasing per `Simulation`; local/presentation anims use `AnimStore::allocate_local_id` from a disjoint range (`store.rs:65-69, 299`). **Ids are not reused within one simulation**, but restart at 1 in a new simulation/process scenario.
* **No extension hook runs at Anim spawn.** `grep ext_native Oreo/src/sim/anim_class` finds only `ai.rs:116,118`. So scripts can only attach lazily on the first `AnimUpdate` (Hook 8), which is exactly why the "first update" path matters.

### 2.2 Update (hooks 8/9)

* `Simulation::visit_anim` (`anim_class/ai.rs:109-120`) unconditionally calls
  `ext_native::anim_update(self, rules, id)` **before** `visit_anim_inner`, then
  `ext_native::anim_late_update(self, rules, id)` **after** it. This happens even when no runtime is loaded (stock runs) and for every visited Anim on every logic frame (including anims that fail their inner gates).
* `anim_update`/`anim_late_update` → `dispatch_subject_hook` (`ext_native.rs:3615` WIP; `anim_update` at `:3660`, `anim_late_update` at `:3664`).
* Object pass: `Oreo/src/sim/world/object_turn.rs:1903-1907` chooses the serial `LiveObjectWalk` when `native_extensions_active = serial_object_hooks_active()`; that helper (`ext_native.rs:3085-3087`) is true if any loaded runtime declares any of hooks 6, 7, 8, 9, 10, 11. Otherwise, if `turn_streams` is on (app loading `app/loading/transitions.rs:782`, persistence `app/persistence/mod.rs:343`, headless, replay), the parallel object pass runs. Declaring Anim hooks therefore disables the parallel pass globally.

### 2.3 Expiry / cleanup (no Anim extension hook)

* Destroy/expiry goes through `destroy_anim` / `destroy_anim_with_context` (`anim_class/lifecycle.rs:42-157`) and `AnimStore::remove` (`store.rs:154-168`).
* `ext_native::object_destroyed` is emitted only for Techno uninit (`world/lifecycle/uninit.rs:106-107`) and for Projectile leaving the world without detonation (`world/lifecycle/logic_objects.rs:1159-1162`). **No hook is dispatched when an Anim is removed.** Hence the FrameEnd `SubjectExists` sweep is currently the only way to detect Anim death and run `OnRemove`.

### 2.4 Bullet (hooks 10/11)

* `Simulation::object_ai_visit_one_with_effects` (`world/techno_ai.rs:967-992`):
  * If no runtime binds any of `[6, 7, 10, 11]`, it takes the untouched fast path.
  * Otherwise every visited slot does `entities.get(id)` and `projectiles.get(id)`; projectiles then get `bullet_update` before and `bullet_late_update` after the inner visit (`techno_ai.rs:983, 989`).
* Same `dispatch_subject_hook` path; type hash comes from `projectiles.get(subject).payload().projectile_type()` (`ext_native.rs:3589-3613`). Bullets are short-lived and high-churn; the same accept-all and per-dispatch allocation hazards as Anim apply.

---

## 3. Per-hook dispatch work breakdown (counts per Anim per frame)

`dispatch_subject_hook` currently does, in order (`ext_native.rs:3615-3648` WIP):

1. `subject_type_name_hash` — `substrate.anims.get(subject)` (DenseIdMap lookup), `interner.resolve(type_id)` (Vec index, `interner.rs:362-364`), FNV-1a over the type-name bytes (4–12 bytes typical). Runs **before** any runtime check, so stock runs pay it too.
2. `dispatch_with_world` (`ext_native.rs:1405-1427`) — pushes a `SafeFrame` onto thread-local `SAFE_FRAMES`, sets `SAFE_ACTIVE`, enters `WorldGuard` (two thread-local replaces + depth), calls `with_state`, then pops and conditionally drains. `with_state` (`:2986-3020`) checks the `OnceLock` manifest plan and takes the global `Mutex<Option<NativeState>>` per hook. This scaffolding is paid twice per Anim per frame even when the plan is empty or every runtime skips.
3. For each loaded runtime: optional `accepts_subject(hook_id, subject_type_hash)` FFI (`LoadedRuntime::accepts_subject`, `ext_native.rs:436-441`; absent export → `true`).
4. If accepted: builds a 64-byte `OreoHookCall` and calls `runtime.dispatch_call` → `oreo_ext_dispatch` FFI.
5. NativeAOT generated `OreoExtDispatch` (generator committed lines 695-749; WIP lines 755-768): null check, `try`, `FilterComponents`, `switch`, payload checks, `new AnimUpdateCall {...}`, `foreach` over surviving components calling `OnAnimUpdate`, WIP auto-host call, return 0.
6. Back in the engine: drain any Host commands the callback queued (`drain_safe_commands`, `ext_native.rs:1268`); empty in the common case.
7. Return; `visit_anim_inner`; repeat for Hook 9.

**CoreCLR extra layers** (`ext-coreclr-bridge/src/lib.rs`): every export goes through `with_bridge` (`:859-889`) which takes a process-wide `Mutex` on top-level calls. `oreo_ext_dispatch` (`:930-932`) loops over **all managed packs** in the bridge (`Bridge::dispatch`, `:255-264`); `oreo_ext_accepts_subject` (`:945-949`) returns 1 if *any* pack lacks the export or accepts. So with an accept-all auto-host pack in a multi-pack bridge, every Anim hook costs 2 mutex lock/unlocks in the bridge plus one managed dispatch per pack in the bridge. This is a multiple of the NativeAOT cost.

**WIP auto-host additions** (`AutoScriptHost.cs` snapshot):

| operation | unscripted Anim type (current WIP) | scripted Anim type |
|---|---|---|
| engine hash + safe frame + `with_state` mutex | ×2 per frame | ×2 |
| `accepts_subject` + `oreo_ext_dispatch` FFI | ×2 each per frame, for every script-bearing runtime | ×2 |
| generated `FilterComponents` | scans components; for auto-host-only packs filters all → `new List` + `ToArray` **per hook** | same |
| generated `new ExtensionContext(_host)` + `_host->Frame` FFI | **per hook, before plan check** | per hook |
| `OreoAutoScriptHost.Drive` → `ResolvePlan` dictionary hit | 1 per hook (returns `Array.Empty`) | 1 per hook; plan hit |
| `Active.Add(subject)` + `ScriptManager.Update` | 0 | 1 each per hook; `Update` = `_handles` lookup + `SortedDictionary` enumeration + virtual `OnUpdate`/`OnLateUpdate` per script, try/catch |
| first update only | plan resolve: 2 `TypeScripts` host FFI (first Anim of the type) | + `SyncFromPlan`: `new List<string>`, `new HashSet<string>`, `HandleEntry` + 2 `SortedDictionary`, `_typeMounted` `HashSet`, script factory + `new OreoScript`, `OnAttach` |
| FrameEnd | two `Count` checks + `new ExtensionContext` allocation | one `SubjectExists` host FFI per active handle; on death `RemoveAll` (`List` of keys + `OnRemove` per script) |

**Per-frame allocation facts in WIP (important):**

* `ExtensionContext` is a `public sealed` class (`Component.cs:79`); generated code calls `new ExtensionContext(_host)` on every accepted Anim/Bullet Update/LateUpdate and every FrameEnd (generator lines 722, 765, 785).
* `FilterComponents` returns a newly allocated `List<IOreoExtensionComponent>` + `ToArray()` whenever any component fails `IsHookBound(hookId)`/`AcceptsSubjectType` (generator lines 587-598). None of the existing script-bearing packs' components bind hooks 8–11 (`ScriptsDemo` binds 6/15/22/19/5; `Round47Demo` binds 6/15/1; new `ScriptsCategoriesDemo` binds 6 only). So every auto-host Anim/Bullet dispatch from these packs allocates the filtered list/array.
* No allocation happens on the empty-plan path after warm-up except those above; `Array.Empty<string>()` is cached and `ResolvePlan` caches the empty plan in its dictionary.

---

## 4. Rough cost estimates and existing evidence

### 4.1 Measured anchors that exist today (not Anim-specific)

Existing artifacts: `artifacts/bench-scripts.txt` (Round 29: 16→48 MTNK `61.2→136.5 µs/tick`, state `1059→2339 B`, save `14.33→33.29 µs`), `artifacts/bench-gating.txt` (Round 39: none `2.28 ms`, frame-only `1.24 ms`, techno-update `1.47 ms` for 48 MTNK × 12 ticks), `artifacts/bench-backends.txt` (Round 40). `README.md` explicitly warns these are microbenchmarks with ~1 ms fluctuation, not game frame rates.

Quick read-only run (no build) of the prebuilt `Oreo\target\release\bench-runner.exe` (mtime 2026-12-18 01:38, Round-29-era engine, **older than HEAD**) with current published packs, 30 ticks, warmup 5, rounds 3, min:

| mode | units | min_ms | µs/tick | notes |
|---|---|---|---|---|
| backend none | 48 MTNK | 2.51 | 83.8 | baseline |
| nativeaot frame-only pack | 48 | 3.01 | 100.2 | only Hook 1; parallel pass stays |
| nativeaot techno-only pack | 48 | 3.45 | 115.0 | Hook 6; serial pass + 2 hooks/tank |
| scripts (Pack.Scripts) | 16 | 1.62 | 53.9 | state 1059 B, save 12.62 µs |
| scripts (Pack.Scripts) | 48 | 4.30 | 143.3 | state 2339 B, save 30.11 µs |

Interpretation: the scripts path slope is `(143.3 − 53.9) / 32 = 2.79 µs` per extra scripted tank per tick (Round 29 artifact: 2.35 µs). That is a real script doing `AddMoney` every update through the full FFI/dispatch path — a useful **upper anchor** for a scripted Anim with comparable work (remember Anim auto-host runs both Update and LateUpdate hooks; only overridden callbacks do script work). The none/frame-only/techno deltas are too noisy and conflate hook count with serial-vs-parallel gating; they cannot isolate the serial-pass penalty. `bench-runner` only spawns MTNK, so it does not exercise Anim at all.

### 4.2 Per-Anim per-frame estimates (analytical, ±2×)

| scenario | incremental cost / Anim / frame | managed allocs / Anim / frame | 100 Anim/frame | 1,000 Anim/frame |
|---|---|---|---|---|
| stock, no runtime loaded (current code) | ~0.04–0.12 µs (2× hash + thread-local/OnceLock scaffolding) | 0 | ~4–12 µs | ~0.04–0.12 ms |
| auto-host pack, unscripted type, **WIP as written** (NativeAOT, plan warm) | ~0.3–1.0 µs (2 hooks × [accept FFI + dispatch FFI + managed prologue + FilterComponents list/array + ExtensionContext + Frame FFI]) | ~4–8 objects (~0.15–0.3 KB) | ~30–100 µs | ~0.3–1.0 ms + GC |
| same on CoreCLR bridge | ~0.5–1.8 µs (adds 2 bridge mutex lock/unlock per hook + per-pack dispatch fan-out) | ~4–8+ | ~50–180 µs | ~0.5–1.8 ms |
| **recommended gated** unscripted type | ~0.03–0.08 µs (2 hooks × [anim lookup + resolve + FNV + one rules HashMap lookup]) | 0 | ~3–8 µs | ~0.03–0.08 ms |
| recommended zero-runtime fast path | ~2–5 ns (2 atomic-load/branch) | 0 | <1 µs | ~2–5 µs |
| scripted Anim, steady state, trivial script | ~0.5–1.5 µs | 0 | ~0.05–0.15 ms (if all 100 scripted) | ~0.5–1.5 ms (if all 1,000 scripted) |
| scripted Anim, one Host action per update | ~2–3.5 µs (anchored on ScriptsDemo slope 2.35–2.79 µs) | 0 per frame | ~0.2–0.35 ms (100 scripted) | ~2–3.5 ms (1,000 scripted) |
| scripted Anim first update (attach) | ~2–5 µs one-time | ~0.5–1.5 KB + script state | — | — |
| dead scripted Anim sweep + `OnRemove` | ~0.02–0.06 µs probe/active Anim at each FrameEnd + ~0.5–2 µs on death | small (`List<ulong>`, manager list) on death | ≤6 µs/frame sweep | ≤60 µs/frame at 1,000 active scripted |

Illustrative mixes for 1,000 live Anim objects (both hooks included):

* WIP as written, 0% scripted: **~0.3–1.0 ms/frame** and ~4,000–8,000 small allocations/frame (~150–300 KB/frame; 4.5–9 MB/s at 30 fps → gen0 collections every few seconds).
* Recommended gated, 0% scripted: **~0.03–0.08 ms/frame**, 0 allocations.
* Recommended gated, 10% scripted (100): ~0.06–0.3 ms/frame steady state; first-attach burst ~0.2–0.5 ms over the 100 births; sweep ~6 µs/frame.
* Recommended gated, 100% scripted (1,000): ~0.5–3.5 ms/frame depending on script body; sweep ≤60 µs/frame; first-attach burst ~2–5 ms over 1,000 births.
* Plus serial-pass penalty if parallel streams were eligible (unknown magnitude — measure).

The estimates are dominated by FFI/managed transition assumptions (~10–80 ns per NativeAOT call, ~0.5–2 µs per CoreCLR managed entry with mutex) and by the number of small allocations. They should be replaced by §6's measurements before being turned into hard budgets.

---

## 5. Risks and hazards in the WIP Round 49 auto-host

Ordered by impact. R1–R4 are pure performance; R5–R10 are design/correctness hazards found while tracing the allocation/lifecycle paths.

**R1 — HIGH: accept-all for every script-bearing pack makes unscripted Anim/Bullet types pay managed dispatch.** Generator line 529 sets `autoHost = scripts.Count > 0`; lines 533-537 add capability bits `1, 8, 9, 10, 11, 13` and `hookAcceptsAll` for 8–11. This affects the new `Pack.ScriptsCategories`, but also existing `Pack.Scripts` and `Pack.Round47`, whose `[OreoScript]` classes target Techno. `OreoExtAcceptsSubject` then returns 1 for every Anim/Bullet type and the engine enters managed code twice per object per frame with no `Scripts=` check. The SDK's empty-plan fast path only saves work *inside* managed code; it does not avoid the FFI, generated prologue, allocations, or `FilterComponents`.

**R2 — HIGH: per-dispatch allocations.** `new ExtensionContext(_host)` per accepted hook and per FrameEnd (generator lines 722, 765, 785); `FilterComponents` allocates `List` + `ToArray` per hook for auto-host-only packs (lines 587-598, 713). With 0% scripted at 1,000 anims this is the main GC/alloc regression. Even with engine gating, scripted anims still allocate two `ExtensionContext`s per frame each.

**R3 — HIGH (magnitude unknown): auto-host capabilities disable the parallel object pass.** Bits 8–11 set in every script pack's `hookMask` make `serial_object_hooks_active()` true (`ext_native.rs:3085`; `object_turn.rs:1906-1907`). This happens even if the loaded rules have no Anim/Bullet `Scripts=` entries and the auto-host attaches nothing. Pack.Scripts and Pack.Round47 already bind Hook 6 so their gating was already on; any new pack that would otherwise stay parallel (a SuperWeapon-only or pure auto-host pack) now goes serial. The gating probe's none/frame-only/techno numbers are too noisy to size this; need a dedicated measurement.

**R4 — MEDIUM: per-handle plan work is not shared.** `SyncFromPlan` (`ScriptInstance.cs:171-230`) allocates `new List<string>()`, `new HashSet<string>(StringComparer.Ordinal)`, and later `_typeMounted[handle] = desiredSet` (another `HashSet`) for every scripted handle, even though `AutoScriptHost` already holds a cached per-type plan. `Attach` creates `HandleEntry` with two `SortedDictionary` instances per handle. `TryGetFactory` locks a static gate per script per attach. Steady-state `Drive` does `ResolvePlan` (dict lookup) + `active.Add` (HashSet) + `manager.Update` (`_handles` lookup + tree enumeration) per hook, i.e. 3 lookups per hook when 1–2 suffice. First-update burst with many scripted Anim births is the GC pressure point.

**R5 — LOW–MEDIUM: FrameEnd sweep is O(active scripted handles) host calls every frame.** `AutoScriptHost.Sweep` (`AutoScriptHost.cs:118-138`) probes every active handle unconditionally at every FrameEnd; no time-slicing, last-seen marking, or upper bound. At 100–500 scripted objects this is negligible (<~30 µs); at thousands it becomes a visible fixed cost. It is only paid for scripted handles (good), and it is required for Anim because no engine removal hook exists. Keep it simple unless 100%-scripted populations are expected; then optimize with an epoch/last-seen marker (only safe if every live scripted Anim is guaranteed to be visited each frame — verify idle-sleep/paused paths) or an engine-side Anim-removed notification.

**R6 — MEDIUM (correctness → stale work): plan cache lacks a ruleset generation key.** `AnimPlans`/`BulletPlans`/`SuperWeaponPlans` are keyed only by type-name hash and cleared only in `OnInitialize` (`AutoScriptHost.cs:41-53`). If a new scenario/ruleset is loaded in the same process with different `Scripts=` for the same type name, stale plans are used. Include `RuleSet::serial`/interner serial or a rules epoch in the key, or clear on ScenarioStart/load. Note `RuleSet::type_scripts_by_hash` for kind 0 is an O(#scripted object types) scan recomputing FNV (`lookup.rs:1455-1468`); the new `other_scripts` HashMap is O(1) for Anim/Bullet/SW, so keep engine gating to kinds 1–3 (and avoid per-frame kind-0 lookups).

**R7 — HIGH (correctness/resource leak): static auto-host state is never reset on ScenarioStart/End.** Managers and `Active*` sets are static and persist for the process lifetime; `ResetState` is only called when loading an older OEX1 trailer without an auto-host block (generator lines ~1096-1103), and even it does not clear plans. Ids restart from 1 in a new `Simulation`, so a second scenario in the same process can match old handles and run old scripts on new objects; at minimum memory grows across matches and the sweep keeps probing handles from the previous match until they are found dead. Clear managers/active sets/plans on ScenarioStart (and/or ScenarioEnd); ensure `OnLoadState`/restore rebuilds active sets first, then sweep on the first FrameEnd.

**R8 — MEDIUM (correctness): type changes via `Anim Next=` are not reconciled.** `Drive` only calls `SyncFromPlan` when `active.Add(subject)` returns true. If an active scripted Anim changes type (`Next=`), the new plan is resolved but never applied, so scripts from the old type keep running. Store the active plan/type hash per handle and reconcile when `typeNameHash` changes; this is where `ScriptManager`'s `_typeMounted` reconciliation semantics should be reused. `Anim` also has no `OnConvert` path, so define whether a type change detaches old scripts and attaches the new list at that frame.

**R9 — MEDIUM: per-bullet cleanup timing.** Auto-host does not forward Hooks 5/19 to `AutoScriptHost`; dead Bullets wait for the FrameEnd sweep. That is acceptable (one FrameEnd delay), but the engine already emits `ObjectDestroyed` for non-detonating bullets (`logic_objects.rs:1162`) and `BulletDetonate` for detonation; consider immediate cleanup there if scripts must observe remove before FrameEnd, while keeping the sweep as safety net.

**R10 — HIGH (ABI compatibility, not perf): in-place change of the `TypeScripts` callback signature and growing `OreoHostApi`.**
`TypeScripts` changed from `(ctx, u64, *mut u8, u32)` to `(ctx, u32 kind, u64, *mut u8, u32)` (`Abi.cs:553`, `ext-native/src/lib.rs` WIP, engine `host_type_scripts` WIP), and `OreoHostApi` grew 96→104 bytes with `SubjectExists` (`Abi.cs:560`, `ext-native/src/lib.rs` size assert WIP).
* Old prebuilt packs on new engine: they call `host->TypeScripts(ctx, hash, out, cap)`; the new engine reads `kind = low32(hash)`, `type_name_hash = out` (0 on the probe), so the probe returns -1 and old packs silently stop mounting `Scripts=` scripts.
* New packs on old engine: `SubjectExists` is read past the old 96-byte struct and called → garbage function pointer; `TypeScripts(kind, hash, out, cap)` hits the old signature.
Prefer append-only callback fields (keep old `TypeScripts` untouched, add `TypeScriptsV2`/`SubjectExists` at the end) and check `host->StructSize`/`AbiVersion` before using new callbacks, or bump ABI and reject mismatches at load. At least document that packs and engine must be rebuilt together.

**Minor:** generated `FrameEnd` allocates an `ExtensionContext` even when no scripts are active; `AutoScriptHost.WriteState` serializes three managers at save/hash boundaries only (small, fine) but state size scales linearly with scripted Anim count; `OnSuperWeaponLaunch` uses synthetic handle `0x8000_... | house | type`, which is deterministic and cheap.

---

## 6. Recommended guardrails and design changes

### G1 (must) — Engine-side auto-script gating

Avoid entering managed code when the subject type has no `Scripts=` entry for that family. Cleanest ABI-neutral way: use high bits of `OreoRuntimeDescriptor.capabilities`.

* Generator: for each hook `h` in 8..11 where auto-host is active **and no component explicitly consumes h**, set `capabilities |= 1UL << (32 + h)` in addition to the low hook bit. Do **not** add `hookAcceptsAll` for those hooks (or leave it; the new engine gates before calling `accepts_subject`). Old engines ignore high bits and keep the old accept-all behavior.
* Engine (`LoadedRuntime`): store `auto_gated_hooks = capabilities >> 32`. In `dispatch_subject_hook`, after computing the subject hash, skip the runtime without calling `accepts_subject`/`dispatch` when its bit is set and `rules.scripts_by_kind(kind, hash)` is `None`/empty (`kind`: 8|9→1 Anim, 10|11→2 Projectile, 6|7→0 Techno, 13→3 SuperWeapon). `scripts_by_kind` for kinds 1–3 is a single `HashMap<(u8,u64), _>` get (~10–30 ns).
* Better: decide before entering the safe-frame/WorldGuard/mutex scaffold. Use atomics published in `load_state`: `RUNTIME_HOOK_MASK`, `AUTO_GATED_MASK`, `STATE_READY`. If no runtime binds hook 8/9 → return immediately (covers stock and runtime-without-Anim-hooks). If all runtimes binding the hook are auto-gated → compute hash, check catalog, return if none. Only otherwise enter the safe-frame/dispatch path. Ensure the first call triggers lazy load (e.g., an `ensure_loaded()` once per frame/tick or a `STATE_READY` check that runs `with_state(|_| {})` on first use) so the first tick's Anim hooks are not skipped before FrameEnd initializes the mask.
* Keep `serial_object_hooks_active` ruleset-aware: auto-gated bits should only force the serial walk when the loaded rules actually contain at least one non-empty Anim (for 8/9) or Projectile (for 10/11) `Scripts=` entry. That removes R3 for script packs that only script Techno/SuperWeapon. If catalogs are non-empty but very few objects are scripted, consider a runtime "wants serial" hint; otherwise accept the serial pass in exchange for determinism.

### G2 (must) — Make auto-host opt-in, not a side effect of `[OreoScript]`

Do not enable auto-host/accept-all/bits 8–11 for every pack that happens to register a script class (`autoHost = scripts.Count > 0`). Existing `Pack.Scripts` and `Pack.Round47` should keep their current hook surface and performance unless they opt in. Use an assembly-level attribute/property (e.g., `[assembly: OreoAutoScriptHost]` or an MSBuild property emitted as `AssemblyMetadata`) so only packs that request auto-host (new `Pack.ScriptsCategories` and future packs) get the extra hooks. If backward-compatible auto-host is desired for old packs, do it only behind the engine gating of G1 and the zero-allocation path of G3.

### G3 (must) — Zero-allocation unscripted path in generated dispatch

Generated `OreoExtDispatch` changes:

* Cache one `ExtensionContext` per runtime (`private static ExtensionContext? _ctx;` built in `OreoExtInitialize` or lazily from `_host`) and pass it everywhere instead of `new ExtensionContext(_host)`.
* For auto-host hooks, use precomputed per-hook component arrays or a static `bool` "any component binds hook h". Run `FilterComponents` only for the component path; never allocate a filtered list when the result is empty or when only the auto-host consumes the hook. Ideally call auto-host directly (or before component dispatch) on hooks 8–11 when no component binds them, skipping `FilterComponents` and the `foreach comps` loop entirely.
* Do not call `_host->Frame` on the empty-plan path. Pass `_host`/cached context into `OnAnimUpdate(..., late)` and fetch Frame only when a script is actually updated (or cache it from `OnFrame`); for `FrameEnd` only construct/pass the context inside the non-empty branch (or use the cached context).
* Prefer direct host-pointer calls with `[MethodImpl(AggressiveInlining)]` on the empty path; keep the plan dictionary lookup as the only work after entry.

### G4 — SDK auto-host plan and active-handle fast path

* Replace `Dictionary<ulong,string[]>` with `Dictionary<ulong, ScriptPlan>` where `ScriptPlan` holds pre-validated unique ids, resolved `Func<OreoScript>[]` factories (including unknown-name handling once, not `Faulted++` per object), and a shared desired-set. `ScriptManager.SyncFromPlan` should consume `ScriptPlan` directly and store a shared plan reference (`_typeMounted[handle] = plan`) instead of rebuilding `List`+`HashSet` per handle.
* Keep a single active map `Dictionary<ulong, ActiveScript>` (entry: type hash, plan, ScriptManager bucket) instead of `HashSet active` + plan lookup + manager lookup. Hot path for a scripted handle: one dictionary lookup; type hash changed → reconcile; missing → resolve plan; empty plan → return without touching any collection.
* Clear/reset on ScenarioStart/End and on state load; include a ruleset/serial token in the plan cache key or clear plans with the same lifecycle event.
* `ScriptManager.Update` per-handle: fine as-is for a few scripts; if profiling shows tree overhead, keep a compact sorted array of attached scripts for iteration and rebuild only on attach/detach.
* FrameEnd sweep: keep immediate full sweep initially; add last-seen epoch or engine removal notification only if 100%-scripted benchmarks show it above budget. Avoid allocating `dead` list unless a death is found (already lazy).

### G5 — FFI/ABI

Keep existing `TypeScripts` signature and append `TypeScriptsV2` (or `ScriptsByKind`) + `SubjectExists`; have generated/SDK code check `host->StructSize >= sizeof(OreoHostApi)`/SDK ABI capability before calling new callbacks. If compatibility with old packs is not required, bump ABI and reject older packs explicitly instead of silently returning -1. CoreCLR bridge: gating avoids the bridge mutex on unscripted types; for scripted types the two mutex lock/unlocks per hook remain — consider a lock-free fast path (atomic pointer after load) if CoreCLR Anim scripting is a supported hot path.

### G6 — Proposed budgets / go-no-go thresholds (starting points; calibrate with §7)

| # | metric | proposed threshold / gate |
|---|---|---|
| T1 | 1,000 unscripted Anim, 0% scripted, warm | **0** managed dispatches, **0** FFI calls from Anim hooks, **0 B** managed allocation/frame; engine incremental ≤ **0.1 ms/frame** (≤0.1 µs/Anim/frame). Fails → do not ship accept-all. |
| T2 | 100 Anim, 0% scripted | ≤ **0.01 ms/frame**; no gen0 collection attributable over 300 frames. |
| T3 | 1,000 Anim, 10% scripted | incremental over same-scene no-scripts ≤ **0.5 ms/frame** (≤1.5% of 33.3 ms); no gen2; gen0 no worse than +1 per several seconds. |
| T4 | 1,000 Anim, 100% scripted, trivial counter script | ≤ **3 ms/frame** total Anim-hook cost (warn at >1.5 ms); with one Host action per script, report separately against T4 baseline rather than treating as overhead. |
| T5 | first-update attach | ≤ **5 µs** and ≤ **2 KB** managed allocation per scripted Anim amortized; 500-birth churn ≤ 3 ms total, gen2 = 0. |
| T6 | FrameEnd sweep, 1,000 active scripted | ≤ **0.05 ms/frame** (NativeAOT) / ≤ **0.15 ms/frame** (CoreCLR). |
| T7 | serial-pass gating | auto-host pack with zero Anim/Bullet `Scripts=` vs FrameEnd-only pack on same scene: delta ≤ **2%** frame time or ≤ **0.2 ms/frame**; otherwise implement ruleset-aware serial gating (G1) before enabling auto-host by default. |
| T8 | existing packs (Pack.Scripts / Pack.Round47) | unchanged hook surface/capability mask; bench-runner scripts/techno numbers within run-to-run noise of the §4.1 anchors. |

---

## 7. Measurement plan

No rebuild/bench was done for Round 49; add one opt-in probe following the existing `gating_perf_probe` pattern (`ext_native.rs:5354-5407`, env-gated `OREO_EXT_TEST_BENCH*`) or extend `bench-runner` with an `anim` mode. Requirements:

1. **Workload matrix** — live Anim counts **0 / 100 / 1,000**, scripted ratios **0% / 10% / 50% / 100%**, plus **Bullet** 0/100/1,000 in flight. Rules: `[Animations]` with e.g. `FIRE Scripts=AnimTracker` (scripted) and `GLOW` (unscripted); spawn/keep-alive via a test producer or repeated `PlayAnimation` on looping/duration-extended anims; for steady-state use long-lived/looping anims, for churn use short 20-frame FIRE/GLOW with 100–1,000 births/expiries per run.
2. **Pack variants** (one process per variant because manifest/state is `OnceLock`-cached): (a) no runtime; (b) FrameEnd-only pack; (c) auto-host WIP accept-all pack with 0 scripted types (current `Pack.ScriptsCategories` rules or a dedicated test pack); (d) auto-host pack with engine gating; (e) explicit global `[OreoGlobal(HookAnimUpdate, HookAnimLateUpdate)]` component (ceiling for an always-enter pack); (f) NativeAOT vs CoreCLR bridge for (c)–(e); (g) multi-pack bridge with one auto-host pack + one legacy pack to measure fan-out. Scripts: (i) `AnimTracker`-style trivial counter with one `AddMoney` in `OnUpdate` (existing `ScriptsCategoriesDemo` pattern), (ii) counter-only script with no host calls, (iii) empty `OnUpdate` override.
3. **Instrumentation to prove gating**: per-hook engine counters (extend `SUBJECT_RUNTIME_DISPATCHES` test-only atomics or a probe log) for (a) Anim hook invocations, (b) `accepts_subject` calls, (c) `oreo_ext_dispatch` calls, (d) auto-host plan-hit/miss, active count, attach/remove counts, (e) `SubjectExists` probe count. Assert T1's zero counts directly; do not rely only on wall time.
4. **Allocation/GC measurement**: expose managed allocation delta around the timed loop. Simplest: `GC.GetTotalAllocatedBytes(true)` and `GC.CollectionCount(0/1/2)` sampled inside a test-only hook or via a small diagnostic entry in the SDK auto-host; alternatively `dotnet-counters`/ETW. Report B/frame and gen0/100 frames for the 0%-scripted run — target exactly 0 B/frame after warm-up. Native engine allocations can be tracked with a counting global allocator in the test profile or by checking `SAFE_FRAMES` capacity stays flat.
5. **Timing methodology**: release profile; per run ≥ 5 warm-up ticks and ≥ 3 rounds of 100–300 ticks; report min and median with run-to-run spread; pin/quiet machine if possible; run the whole matrix in separate processes to avoid runtime-state leakage. Use a baseline run (`none`) in the same session to subtract fixed tick cost; report **incremental µs per Anim per frame** = (tick_time_with_N_anims − tick_time_with_0_anims) / (N × ticks) and the 0-anim overhead separately (FrameEnd + serial-gating delta).
6. **Serial-pass isolation**: same scene (48–200 mixed MTNKs with movement/combat, `turn_streams=true`), compare FrameEnd-only pack vs auto-host pack whose rules have no Anim/Bullet `Scripts=` vs explicit-anim-hook pack. This isolates the capability-mask penalty (T7). Existing `bench-gating.ps1` only runs none/frame-only/techno-update and its 12-tick numbers are too noisy; extend it or use the new probe with more ticks/rounds.
7. **Churn/lifecycle run**: N births and expiries per second (e.g., 200 scripted FIRE anims/s for 30 s); assert active count returns to expected, `SubjectExists` probes scale with active scripted handles only, state bytes grow/shrink with scripted handles, gen2 collections = 0, and no stale scripts after ScenarioStart/reset (correctness of R7).
8. **Existing-anchor regression**: rerun `bench-scripts.ps1` and `bench-gating.ps1` after Round 49; Pack.Scripts / Pack.Round47 must not show the accept-all/managed-dispatch regression.

Suggested order: implement G1–G3 first, then run the matrix; only if T1/T7 fail or T4/T5 exceed budget, consider further work (native script entry point, arena/struct scripts, sweep epoch).

---

## 8. Uncertainty and what was not verified

* No Anim-specific timing or allocation measurement was taken; all per-Anim numbers in §4.2 are estimates derived from operation counts and the Techno/script anchors. Real FFI/managed-entry costs on this machine could be 2× higher or lower; CoreCLR figures are especially uncertain.
* The serial `LiveObjectWalk` vs parallel pass penalty is not quantified by any existing artifact; the prebuilt bench-runner numbers conflate hook count, gating and build age.
* Actual Anim population/churn in real gameplay (how many live Anim objects per frame, how many distinct types, what fraction a mod would put `Scripts=` on) is unknown from this workspace. The 20-frame test anims and small arenas are not representative of large battles.
* The quick run used a prebuilt `bench-runner.exe` older than HEAD; treat its absolute numbers as indicative anchors only, not as Round 49 measurements.
* WIP files were being edited during this analysis (e.g., `ext_native.rs` changed at 15:27, new samples appeared at 15:26); the snapshot hashes in the header define what was reviewed. If `AutoScriptHost.cs`/generator no longer match those hashes, re-validate the findings.
* No tracked files were modified; only this report under `I:\vera\artifacts\perf-anim-round49\`.

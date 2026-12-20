# Round 63 — `Pack.ObjectExtAdvanced` real-engine Anim/Bullet frame contract

Date: 2026-12-21 (Asia/Shanghai)
Scope owner: `objext-real-r63` (closes the Round 62 §7 item 1 boundary: R62 `[OreoObjectExtension]` Anim/Bullet/multi-type pack was proven only through the generated runtime on a fake host, never in real simulation frames).
No commits. No `cargo clean`. No production/Rust non-test/C#/client/render/audio edits. No real client launch from this agent.

## 1. Result

**PASS — two new env-gated real-engine tests; both green, NativeAOT and CoreCLR states byte-identical.**

| Validation | Result | Evidence |
|---|---|---|
| NativeAOT `sim::ext_native::tests::object_extension_advanced_real_frames` (published `OreoPack.ObjectExtAdvanced.dll`) | exit 0, `test result: ok. 1 passed; 0 failed; 0 ignored; 7161 filtered out; finished in 0.07s` | `artifacts/objext-real-r63/logs/focused-nativeaot-run5.log` |
| CoreCLR `sim::ext_native::tests::object_extension_advanced_real_frames_coreclr` (staged manifest + `OreoPack.CoreClr.ObjectExtAdvanced.dll`) | exit 0, `test result: ok. 1 passed; 0 failed; 0 ignored; 7161 filtered out; finished in 0.14s` | `artifacts/objext-real-r63/logs/focused-coreclr-run5.log` |
| Per-tick OEXT parity (29 real ticks, both backends) | byte-identical, 198,646 B, SHA-256 `00990811d1285403c4687d68f5928faf5f2c2e513c3393380c4bc6ec0780cf33` | `parity-nativeaot.bin`, `parity-coreclr.bin`; asserted inside the CoreCLR test |
| Final OEXT state parity (after settling tick) | byte-identical, 7,428 B, SHA-256 `036d98ef120c440dee5aa511ed6ffaf723e5c0a21ea2c090d1bce21e334ddd28` | `state-nativeaot-final.bin`, `state-coreclr-final.bin`; asserted inside the CoreCLR test |

Final frozen test source: `Oreo/src/sim/ext_native.rs` mtime 2026-12-21 02:05:09 +08, size 485,366 B, SHA-256 `7b4f6194741a96d2c633e030de7dae2e5d90e88b49cad7c7e47fad8cdd45b220`, `git diff --numstat` **+1088 / -0**, single hunk starting at line 10334 inside `#[cfg(test)] mod tests` only.

**Independent natural run confirmation (`test-flow-r62`):** `test-engine.ps1 -Full` on the final tree passed exit 0 at 02:13:44, 2026-12-21. Its dedicated sections ran both tests separately from the rebuilt frozen core test exe (`750c46e0…`, Cargo fresh reuse): 39a NativeAOT `object_extension_advanced_real_frames` ok 1/1 (0.05 s); 39b CoreCLR `object_extension_advanced_real_frames_coreclr` ok 1/1 (0.12 s), including internal parity assertions. Test-engine's own baselines under `artifacts/testflow-r63/objext-advanced/` (`parity-native.bin` 198,646 B sha `00990811…0cf33`, `state-native.bin` 7,428 B sha `036d98ef…ddd28`) are identical to the focused baselines above. Details: `docs/acceptance-history/testflow-r63-2026-12-21.md`.

## 2. What the tests do

Real `Simulation::advance_tick` frame loop (33 ms pacing, 29 ticks), rules with **no `Scripts=` entries anywhere**, so only the automatic generated `[OreoObjectExtension]` relay can run:

- **Scenario:** American `MTNK` (attacker, `Primary=Gun`, `Ammo=1`) at (8,16) with an installed entity attack target: Russian `HTNK` (target, `Strength=4000`, `Primary=Gun`, `Ammo=0`, 4 cells east at (12,16)). `[Gun]` copies the proven R16 projectile fixture (`Damage=25`, `ROF=30`, `Range=4`, `Projectile=Shell`, `Speed=1`, `Warhead=AP`; `[Shell] Inviso=no`). The shell is the real engine-fired `BulletClass` handle 5; the target is hit for 25 damage.
- **Two real `AnimClass` objects** spawned via `Simulation::spawn_anim_object`: `OEXTFIRE` (`End=7`, `LoopCount=1`) handle 3 and `OEXTGLOW` (`End=11`, `LoopCount=1`) handle 4, with art frame counts bound (`bind_anim_frame_count_for_test`).
- **Pack loaded by the engine:** NativeAOT `OREO_EXT_TEST_OBJEXT_ADVANCED` → published DLL; CoreCLR `OREO_EXT_TEST_OBJEXT_ADVANCED_CORECLR` → manifest. Each test runs in its own `--exact` process because the runtime is process-global.
- **No fake host:** callbacks receive the engine's host callbacks (`Frame`, `Log`, `Get`, `SubjectExists`, …). `host_subject_exists` for kind 1/2 is the real `substrate.anims` / `projectiles` existence probe used by the FrameEnd sweep.
- **OEXT decoding:** independent test-side little-endian decoder for the full OEX1/OEXT v1 envelope and the R62 extended `[SaveField]` shapes (plain/`[Flags]`/long-backed enums, nullable primitives/enum/`OreoRandom`, `T[]`/`List<T>` with null vs empty distinction, 300-element collections, unicode strings). The same encoders were cross-checked against the R62 harness final state (`artifacts/objext-expand-r62/state-nativeaot.bin`) and expected Techno values match the R62 transcript tick-by-tick.
- **Per-tick assertions (all 29 ticks):**
  - `AdvancedStateExt` exact 16-field values on both handles, including Put baseline, tick 1–4 transitions (nullables set/cleared, undefined enum 255, flags 0x8007, nullable `OreoRandom` seed predicted by a Rust port of `OreoRandom.DeriveSeed` verified against R62 transcript `10637845018912787391`), tick 4 300-element arrays/lists, tick 5+ `tick-N` label.
  - `AlphaThrowingExt` default first-update throw per instance: tick 1 `Attempts=1, MutatedBeforeThrow=1000+handle, Completed=0, Recovered=true`; ticks 2..29 `Completed=tick-1`; no cross-extension/object cascade; `Converts=OwnerChanges=Removes=0`.
  - `ZetaSurvivorExt` per-instance `SeenHandles=[own handle]`, `Seen=tick`, Wrap-multiply checksum `((cs*131)+handle+frame)*17+5` using the engine's pre-commit frame (tick N observes frame N-1).
  - `AnimPulseExt` while an entry is present: `LateUpdates==Updates`, `Mood=LastMood=(Updates%3)-1` (sbyte enum), `Removals=0`, `Faulted=false`, `Samples` equals the first 8 frames of the ticks the real `AnimClass` was actually updated on; `Updates` increments by at most 1 per tick; OEXT Anim handle set equals the engine's live `AnimClass` set; retirement drops the entry.
  - `BulletTrailExt` while a shell is live: OEXT handle set equals live `sim.projectiles` ids; `LateUpdates==Updates`, `Detonations=Removals=0`, `Faulted=false`, `LastCell==handle*31+Updates+1`, `Trail` equals the first 8 observed update frames; one shell only (`Ammo=1`); fired shell is seen live for ≥2 ticks and retires; target health strictly decreases (hit).
  - Final state: both Anim entries and the Bullet entry gone; Techno entries remain for both surviving tanks; types still the five registered `ObjectExtAdvanced.*` blocks, version/schema `1.0.0`/1, TypeId ordinal order; OEX1 zero-component envelope + OEXT v1 trailer.

## 3. Observed real-engine behaviour (identical NativeAOT and CoreCLR)

| Tick(s) | FIRE `AnimPulseExt` handle 3 (`End=7`) | GLOW `AnimPulseExt` handle 4 (`End=11`) | Shell `BulletTrailExt` handle 5 | Target HTNK HP |
|---|---|---|---|---|
| 1–7 | Updates 1..7, LateUpdates same, Mood 0,1,-1,0,1,-1,0; Samples `[0..6]` | same | none yet | 4000 |
| 8 | **retired/swept** (entry gone); `AnimClass` completed during tick 8 | `AnimUpdate`/`AnimLateUpdate` **skipped** on tick 8 (Updates stays 7, Samples `[0..6]`) | none | 4000 |
| 9–11 | gone | resumed: Updates 8..10, Samples `[0,1,2,3,4,5,6,8]` | none | 4000 |
| 12 | gone | Updates 11 (last live tick) | fired: Updates 1, LateUpdates 1, LastCell 157, Trail `[11]` | 4000 |
| 13 | gone | **retired/swept** (entry gone) | live, **update skipped** on tick 13 (Updates stays 1, LastCell 157) | 4000 |
| 14–20 | gone | gone | Updates 2..8, Trail `[11,13..19]` capped at 8, LastCell 158..164 | 4000 |
| 21–27 | gone | gone | Updates 9..15 (Trail stays 8 entries), LastCell 165..171 | 4000 |
| 28 | gone | gone | **detonated + retired + swept** (entry gone; no projectile) | **3975** (−25) |
| 29 | gone | gone | none; settling tick keeps state stable | 3975 |

Two real-engine scheduler facts discovered and encoded in the test model (both are the documented native `next_live_object` contract, not pack bugs):

1. **Completing Anim compacts the LogicVector mid-walk.** At tick 8 `OEXTFIRE` completes and `destroy_anim → conceal_anim` unregisters it from logic immediately (physical anim-store removal is deferred to the pending-delete drain). The walk cursor advances by one, so the following slot (`OEXTGLOW`) is skipped for that pass: no `AnimUpdate`/`AnimLateUpdate` on tick 8, and its `Samples` frame 7 is missing (`[0..6,8]`). Its OEXT entry stays because the `AnimClass` is still in `anims` until the drain/sweep; the entry disappears on the tick the real object is retired (tick 8 for FIRE, 13 for GLOW). `AnimLateUpdate` still ran on FIRE's completing tick before its entry was dropped (not observable after the tick). This also explains why the initial strict `Updates==tick` expectation was wrong.
2. **Same compaction skips the shell on tick 13.** GLOW's completion on tick 13 unregisters it mid-walk; the newly fired shell (appended after the anims when fired on tick 12) is pulled into the previous slot and skipped that tick, so its `Updates` stays 1 for one tick and its `Trail` misses frame 12 (`[11,13,…]`). Every other live tick increments exactly once. The shell fires on tick 12 (not tick 1) because the attacker spends real frames in its attack/turret setup before the shot.

Not directly observable in post-tick state (honest boundary): `AnimPulseExt.Removals` and `BulletTrailExt.Detonations` are incremented inside `OnAnimRemove` / `OnBulletDetonate`, but the same tick's deferred delete + FrameEnd sweep removes the entry before `state_bytes()` is taken. `OnBulletRemove` likewise runs in the sweep and the entry is dropped. The test therefore proves the detonation/removal lifecycle through: real `AnimClass`/`BulletClass` retirement timing, the OEXT entry disappearing at that tick, a single shell with `Ammo=1`, and the target losing 25 HP at tick 28. R62's C# harness already covers the callback counters on the fake host.

## 4. Environment variables / wiring

| Variable | Meaning |
|---|---|
| `OREO_EXT_TEST_OBJEXT_ADVANCED` | NativeAOT runtime DLL path → NativeAOT test |
| `OREO_EXT_TEST_OBJEXT_ADVANCED_CORECLR` | CoreCLR manifest path → CoreCLR test |
| `OREO_EXT_TEST_OBJEXT_ADV_PARITY_OUT` / `..._STATE_OUT` | NativeAOT writes per-tick bundle / final state |
| `OREO_EXT_TEST_OBJEXT_ADV_PARITY_NATIVE` / `..._NATIVE_STATE` | CoreCLR reads NativeAOT baselines and asserts byte identity |

Focused commands (run from `I:\vera\Oreo`, one process per test):

```powershell
$env:OREO_EXT_TEST_OBJEXT_ADVANCED='I:\vera\extensions\samples\Pack.ObjectExtAdvanced\bin\Release\net10.0\win-x64\publish\OreoPack.ObjectExtAdvanced.dll'
$env:OREO_EXT_TEST_OBJEXT_ADV_PARITY_OUT='I:\vera\artifacts\objext-real-r63\parity-nativeaot.bin'
$env:OREO_EXT_TEST_OBJEXT_ADV_STATE_OUT='I:\vera\artifacts\objext-real-r63\state-nativeaot-final.bin'
cargo test -p vera20k-core --lib --offline -- --exact sim::ext_native::tests::object_extension_advanced_real_frames --nocapture

$env:OREO_EXT_TEST_OBJEXT_ADVANCED_CORECLR='I:\vera\artifacts\objext-real-r63\coreclr\manifest.json'
$env:OREO_EXT_TEST_OBJEXT_ADV_PARITY_NATIVE='I:\vera\artifacts\objext-real-r63\parity-nativeaot.bin'
$env:OREO_EXT_TEST_OBJEXT_ADV_NATIVE_STATE='I:\vera\artifacts\objext-real-r63\state-nativeaot-final.bin'
cargo test -p vera20k-core --lib --offline -- --exact sim::ext_native::tests::object_extension_advanced_real_frames_coreclr --nocapture
```

Pack artifacts (unchanged from R62; verified present and hash-matching):

- NativeAOT: `extensions/samples/Pack.ObjectExtAdvanced/bin/Release/net10.0/win-x64/publish/OreoPack.ObjectExtAdvanced.dll`, 1,366,016 B, SHA-256 `e6fc80501e9c79ed58b01104fd3e8b897296ad79988e0d41360301a4faf120c4`.
- CoreCLR pack: `extensions/samples/Pack.CoreClr.ObjectExtAdvanced/bin/Release/net10.0/OreoPack.CoreClr.ObjectExtAdvanced.dll`, 22,016 B, SHA-256 `642814ef64e63489a305889583fc487818060dc2c000c64bf6371158b1d693af`; bridge `extensions/samples/bridge/oreo_coreclr_bridge.dll` SHA-256 `9df31650008d0b4a2752ce21f2e84bf01a4def6dbda771240cca32f59b6a662f`.
- CoreCLR manifest used for the focused runs: `artifacts/objext-real-r63/coreclr/manifest.json` with `packs/` and `bridge/` copies staged by `artifacts/objext-real-r63/stage-coreclr.ps1`. **`artifacts/` is gitignored**, so for permanent CI/test-engine wiring a tracked manifest under `extensions/samples/` (same content: `packs: ["Pack.CoreClr.ObjectExtAdvanced/bin/Release/net10.0/OreoPack.CoreClr.ObjectExtAdvanced.dll"]`, `bridge: "bridge/oreo_coreclr_bridge.dll"`, zero components) is still needed if the artifacts copy is not present; `test-flow-r62` is wiring env-gated sections into `test-engine.ps1`.

## 5. Iteration history (honest record; all intermediate failures were test-side, never production)

| Run | Outcome | Cause / fix (tests module only) |
|---|---|---|
| 1 | FAIL at spawn baseline | My wrong expectation: `ZetaSurvivorExt.SeenHandles` is per-instance `[own handle]`, not both handles (`[1]` vs `[1,2]`). Engine/harness correct. |
| 2 | FAIL tick 8 | My strict `AnimPulseExt.Updates==tick`/`Samples==0..tick-1` overfit; GLOW is skipped on tick 8 by FIRE's mid-walk compaction. Replaced with visit-history invariants; fixed Zeta expectation. |
| 3 | compile error | Test code compared `i64` with `usize`; no test ran. Fixed cast. |
| 4 | FAIL after 29 ticks (exit 101) | All Techno exact assertions + all Anim invariants passed. Only two overly strict shell rules: required Bullet `Updates` +1 every live tick (skipped tick 13 by GLOW compaction → 15 updates over 16 live ticks), and coverage required `updates==live_ticks`. Lead-approved two-predicate test-only fix (allow delta 0/1; coverage `live_ticks>=2 && updates>=2 && live_ticks-updates<=1`). Both backends' traces and bytes were already observed identical in run 4 (`parity-nativeaot.bin`/`parity-coreclr.bin` equal). |
| 5 | **PASS** exit 0 both backends | NativeAOT 0.07 s, CoreCLR 0.14 s, internal parity assertions passed. |

`ext_native.rs` was edited through 02:05:09; a concurrent ui-client exe B linked at 01:56:15 is mtime-older than the final test-only edits (fast-csharp `-RequireFreshHost` mechanical freshness affected; production binary content unaffected by `#[cfg(test)]` changes). This is reported to lead/ui-client.

## 6. Files changed / limits

- Modified: `Oreo/src/sim/ext_native.rs` — tests module additions only (`+1088/-0`, single hunk at line 10334): new decoders (`object_ext_adv_state`, `object_ext_alpha_state`, `object_ext_zeta_state`, `object_ext_anim_pulse_state`, `object_ext_bullet_trail_state`), model helpers, rule/scenario helpers, and the two env-gated `#[test]` functions. No production code.
- Added (tracked): this document.
- Added (gitignored evidence): `artifacts/objext-real-r63/` — logs (`focused-nativeaot-run5.log`, `focused-coreclr-run5.log`, earlier run logs kept), parity/state binaries, `stage-coreclr.ps1`, `inspect_oext.py`, `inspect_parity.py`, staging scratch (`diag.rs`, `new_tail.rs`, `splice_tail.py`).
- Not modified: any Rust production file, C#/SDK/generator/sample, client/app/render/audio, scripts, pack binaries. No `cargo clean`.
- Limits: focused core tests only; the lead/test-flow final `test-engine.ps1` run and a muted real-client E2E with `Pack.ObjectExtAdvanced` placed in a Mods overlay were not run by this agent. Multi-pack real-engine loading of a NativeAOT sidecar was not exercised (R62 sidecar exists only as a CoreCLR/ALC DLL and was covered by the R62 C# harness); the new tests cover the five-type advanced pack on both backends. `Removals`/`Detonations` post-callback persistence is not state-visible by design (see §3). The CoreCLR manifest lives under gitignored artifacts; see §4.

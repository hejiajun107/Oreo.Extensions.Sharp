# Round 59 — Build-time optimization stage 2: test-profile debuginfo trial and split plan

Date: 2026-12-20 (Asia/Shanghai). Owner: `build-opt2-r59` (Round 59 P0-1). Status: investigated; **no profile optimization kept** (trial reverted); measurement tooling updated; split plan documented, not implemented.

## 1. Result in one page

Round 58 already moved the release Anim/Bullet probe out of the monolithic release `--lib` test target (`ext-perf`). Round 59 targeted the remaining dev/test monolithic core test target: `cargo test -p vera20k-core --lib --no-run --offline` after touching only `Oreo/src/sim/ext_native.rs`.

| Item | Outcome |
|---|---|
| Current test profile | `[profile.test] opt-level = 0` (inherits dev's line-tables-only debug, incremental=true default, codegen-units default 256); dependencies from dev at opt-level 1. Already tuned for incremental compile speed; remaining cost is the single giant core test unit + MSVC PDB link. |
| Warm baseline measured this round | **exit 0, Cargo `Finished test profile ... in 13m 35s`, wrapper wall 815.6 s** on the shared loaded host. Output: `193,400,320`-byte test exe and `701,501,440`-byte PDB (plus ~1.9 GB unit dir / incremental objects). Raw log: `artifacts/build-opt2-r59/baseline-touch-ext_native-test-rebuild.log`; snapshot: `baseline.json`. |
| Trial: `[profile.test.package.vera20k-core] debug = false` | **Inconclusive / no gain; reverted.** The first build under the changed profile was still compiling in `rustc` at **18m 55s** wall (rustc command line confirmed `debuginfo=0`) when it was terminated for the timebox to release the shared Cargo lock. No `Finished`/exit code/test binary was produced; cannot claim pass or fail of the trial build itself. It did not show any improvement over the 13m 35s baseline, and dropping line tables would also cost RNG-trace line numbers. `Oreo/Cargo.toml` is byte-identical to HEAD. |
| Structural split of hot tests | Not feasible within the ~35–45 min timebox. Precise file-by-file/step plan and estimated effort are in §4. |
| Tooling | `measure-build-times.ps1` updated: `-Round 59`, `-ArtifactsDir`, `-DevCoreTestRebuild`, r59 baseline/post snapshots. Record run exits 0 and reports statuses honestly. |
| Coverage / source behavior | **No test, engine, SDK, generator, C# or client source changed.** Only `measure-build-times.ps1` (tracked) and new r59 artifacts/docs. |

## 2. Commands, environment and raw measurements

Host: `Intel(R) Core(TM) i5-9600KF` 6 cores/6 logical, 31.9 GB RAM, Windows, `rustc 1.100.1`, `cargo 1.100.1`. Shared `Oreo\target` (25.2 GB debug + 3.7 GB release at inspection). Machine was not idle: load ~89% from unrelated desktop apps; during baseline `rustc` accumulated only ~74 s CPU across ~12 min of wall compile time and `link.exe` took ~95 s. These are **loaded shared-machine wall times, not clean-machine timings**.

### 2.1 Baseline (current profile, before any change)

Touched only `Oreo/src/sim/ext_native.rs` mtime (2026-12-20 14:00:21.816 +08:00), then ran in `I:\vera\Oreo`:

```powershell
cargo test -p vera20k-core --lib --no-run --offline
```

Evidence:
- Started `14:00:21.819`, ended `14:13:57.392`; wrapper wall **815.6 s**; exit **0**.
- Cargo line: `Finished `test` profile [unoptimized + debuginfo] target(s) in 13m 35s`.
- Executable: `target\debug\build\vera20k-core\c3c804f0f01831bf\out\vera20k_core-c3c804f0f01831bf.exe`, **193,400,320 bytes**, SHA-256 `CBCD31B000A9ADBB727BB26D90C57BCC5A713F8C6F6F1166C9A2EB75251328BE`.
- PDB beside it: **701,501,440 bytes** (`...pdb`), unit output directory ~1.86 GB total; warnings baseline unchanged (51 lib-test warnings + 1 manifest warning).
- Cargo used the normal test profile with `-C debuginfo=line-tables-only --test -C incremental=...`; `rustc` created a fresh incremental session `s-hp8xazqnkz-...` even though an earlier test build existed in the target. So this was effectively a full core test-unit rebuild despite warm cargo artifacts. The preserved log is the baseline. (During this run `Oreo/src/rules/art_data.rs` mtime was bumped by another process at 14:11:41; `git status`/`git diff` showed its content unmodified vs HEAD.)

### 2.2 Trial: `[profile.test.package.vera20k-core] debug = false`

Temporarily inserted package override in `Oreo/Cargo.toml`. Re-touched only `Oreo/src/sim/ext_native.rs` (14:15:02) and reran the same command:

```powershell
cargo test -p vera20k-core --lib --no-run --offline
```

Evidence (`artifacts/build-opt2-r59/post-debug0-core-lib-test-build.log`, plus `post-debug0-canceled-note.txt`):
- cargo started `14:14:53`; `rustc` started `14:15:17` with `-C debuginfo=0` on its verified command line.
- Raw Cargo output contains 483 lines of the same warnings baseline emitted and **no `Finished`, no `Executable`, no exit code**; log last changed `14:30:57` while `rustc` kept compiling silently.
- At `14:34:10` `rustc` was still running (~385 s CPU, ~8.3 GB working set); no new test exe/PDB existed yet.
- Terminated `14:34:35` → **18m 55s wall, incomplete**, to release the shared Cargo lock for the lead's final validation. Not a completed measurement and not evidence of improvement.
- `Oreo/Cargo.toml` override removed; verified `git diff -- Oreo/Cargo.toml` is empty.

Why revert: instructions were to keep only a measured gain; the trial exceeded the baseline's wall time while still compiling, loses file/line frames in core test backtraces (existing comment records RNG traces relying on them), and a changed `[profile.test]` forces every test unit in that profile to recompile once. Under this host's external load a single wall observation cannot separate the profile effect from contention, but there is no evidence for keeping it. Any retry should run on an idle machine/private target with a completed pair of builds and also control for machine load.

### 2.3 Profile options assessed

| Option | Assessment |
|---|---|
| `[profile.test] opt-level` | Already `0`; `opt-level=1` would raise LLVM cost of the giant test crate. Keep 0. |
| `incremental`, `codegen-units` | Already dev/test defaults (`true`, 256). Setting explicitly changes nothing. |
| `[profile.test.package.vera20k] debug=false` | Already present for the client package (Round 58). |
| `[profile.test.package.vera20k-core] debug=false` | Trialed, no gain observed before 18m55s vs 13m35s baseline; reverted. |
| `[profile.test] debug=0` globally / `split-debuginfo="unpacked"` | Global change would rebuild all test-profile dependencies (more than timebox allows, affects other agents/client tests); MSVC still emits PDBs. Not tried; only worth a controlled experiment on an idle/private target after the structural split. |
| `[profile.release]`, `fast`, `shipping` | **Not touched**; benchmark performance comparisons keep the same release profile. |

## 3. Tooling changes (`measure-build-times.ps1`)

- Added `-Round` (default 58 for backward compatibility; `-Round 59` defaults artifacts to `artifacts\build-opt2-r59`), `-DevCoreTestRebuild` (`touch ext_native.rs; cargo test -p vera20k-core --lib --no-run --offline`, logged as `dev-core-lib-test-rebuild.log`), and Round 59 baseline/post snapshot generation.
- `-Round 59` Record mode reads logs only and reports:
  - baseline `dev-core-lib-test-rebuild` — `measured-baseline`, cargo `13m 35s`, wall `815.6`.
  - post `dev-core-lib-test-post-debug0` — `interrupted-timebox-no-gain` (no wall/finished invented).
  - any later completed `dev-core-lib-test-rebuild.log` — measured if present.
- Verified: `& 'I:\vera\measure-build-times.ps1' -Round 59` exit 0; wrote `artifacts/build-opt2-r59/baseline.json` and `post-change.json`.
- Existing Round 58 default behavior/artifacts remain under `artifacts\build-opt-r58` (re-run with `-Round 58`/default and no `-ArtifactsDir` to regenerate).

## 4. Structural split: recommended next step (not implemented)

The real durable reduction is eliminating the monolithic `--lib` test binary for hot `ext_native` tests, not debuginfo tuning. `Oreo/src/sim/ext_native.rs` is 9,997 lines: production code lines 1–4073, then `mod tests` at 4074–9997 with 47 `#[test]` functions and large private helpers. Those tests call private `super::` items heavily (`WORLD_DEPTH`, `CURRENT_WORLD`, `CURRENT_RULES`, `host_get/host_set/host_action`, loader/bridge private functions), so they cannot simply be copied into an integration test or another crate without an API boundary.

Recommended file-by-file plan:
1. **Inventory and annotate groups in `Oreo/src/sim/ext_native.rs`** (0.5–1 h): tag each of the 47 tests by private dependencies and environment needs. Identified groups:
   - Host/thread-local/world contract tests near lines 4076–4421, 4422–4550, 6325–6461, 4140–4421 (e.g. `world_guard_bounds_reentrancy_depth_and_host_access`, `host_callbacks_refuse_over_depth_and_foreign_thread`, `host_ini_value_reads_final_merged_extension_metadata`, `decision_hooks_refuse_host_writes_with_status_8`, `host_money_read_and_action_prevalidation_contract`): mostly pure in-memory; best first extraction candidates.
   - Runtime loading / discovery / bridge tests (`mods_dir_auto_discovery_loads_manifest`, `frame_only_pack_keeps_parallel_paths_enabled`, `typed_csharp_facade_roundtrip`, `object_extension_roundtrip*`, `typed_ini_type_extensions_roundtrip*`, `runs_real_frames_*`, `multi_pack_sequential_chain_*`, etc.): depend on built C# packs / NativeAOT / CoreCLR, env vars, and private loader state; keep or move to a dedicated feature-gated e2e target.
   - Pure helper/unit tables (`r47_*`, `superweapon_script_instance_launch`, `script_catalog_projectile_canonical_name_and_registry_union`, `d8_*`, etc.).
2. **Add a safe public test-support facade in `Oreo/src/sim/ext_native.rs`** (or a child `ext_native/test_support.rs` gated `#[cfg(feature = "test-support")]`) exposing only the minimal functions needed by extracted tests (e.g., enter world guard / read host access state / reset thread-local pointers, call host callbacks, load merged INI metadata). Do not expose raw pointers publicly in production API; wrappers own reset/cleanup.
3. **Create integration test target** `Oreo/src/tests/ext_native_host_contract.rs` and add to `Oreo/src/Cargo.toml` (which has `autotests = false`):
   ```toml
   [[test]]
   name = "ext_native_host_contract"
   path = "tests/ext_native_host_contract.rs"
   required-features = ["test-support"]
   ```
   The file uses `vera20k_core::sim::ext_native::test_support::*` plus existing public fixture APIs. Move 3–5 host-contract tests here and delete their copies/helpers from `ext_native.rs` only after they pass.
4. **Wire test-engine**: `test-engine.ps1` currently runs `cargo test -p vera20k-core --lib ...` only. Lead must add (or update tools) an explicit `cargo test -p vera20k-core --test ext_native_host_contract --features test-support --offline -- --test-threads=1` invocation; `tools/group_tests` metadata may need the new target registered. Without this wiring, moved tests stop running — do not merge extraction without it.
5. **Environment-heavy tests** (`runs_real_frames_*`, `multi_pack_*`, `round47_*`, `typed_csharp_facade_roundtrip`, etc.): follow the Round 58 `ext-perf` pattern instead — a feature-gated binary or `[[test]]` target that reads packs from the same env vars; move their private helpers into a `#[cfg(any(test, feature = "test-support"))]` helper module. This should eventually remove most of lines 4074–9997 from the default lib harness, leaving only unit tests that truly need private core internals.

Estimated effort: Round 59 first slice (3–5 host-contract tests + facade + integration target + test-engine wiring) **~0.5–1 day**; full `ext_native` split **~1.5–3 days** including C# pack e2e move. Expected benefit: editing extracted tests rebuilds only the small integration target instead of the monolithic 184 MB test exe; default lib test unit loses that test code/helpers. No coverage loss only if test-engine runs all new targets and the moved-test count is checked (lead verifies final count).

## 5. Artifacts

All under `I:\vera\artifacts\build-opt2-r59\`:
- `baseline-touch-ext_native-test-rebuild.log` — complete baseline Cargo output with header/timestamps/exit.
- `baseline.json` — measured baseline snapshot.
- `post-debug0-core-lib-test-build.log` — raw incomplete Cargo output from the reverted trial (no completion line).
- `post-debug0-canceled-note.txt` — timeline/cancellation record.
- `post-change.json` — post-change snapshot; trial marked `interrupted-timebox-no-gain`, no fake timing.

## 6. Validation and caveats

- Baseline command compiled the current clean tree's core `--lib` test target: **exit 0**. No test executable was run by this task (lead runs full test-engine). No source/test/rules/C#/SDK/generator edits were made; `Oreo/Cargo.toml` and `Oreo/src/Cargo.toml` are unchanged vs HEAD. `cargo check -p vera20k-core --lib --tests --offline` was not rerun after the trial because the only trial edit was a Cargo profile override that was reverted and the baseline test compile already succeeded; lead's final check/build validates the clean tree.
- Only one completed measurement (baseline) exists this round; trial is incomplete. Shared-machine wall times were heavily affected by unrelated external load; do not treat 13m35s as a clean-machine constant.
- No change to `[profile.release]`/benchmark builds. No `cargo clean` or shared dependency deletion was performed.

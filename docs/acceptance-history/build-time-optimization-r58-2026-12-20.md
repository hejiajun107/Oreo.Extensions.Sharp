# Round 58 — Build-time optimization: standalone `ext-perf` release benchmark

Date: 2026-12-20 (Asia/Shanghai). Owner: `build-opt-r58` (Round 58 P0-1). Status: implemented, locally verified, **not committed**.

## 1. Result in one page

The real-engine Anim/Bullet `Scripts=` performance probe no longer lives in the monolithic `--lib` test target. It is now the small feature-gated release binary `ext-perf`, built from one new core child module plus a one-line `main`. The normal test harness and normal production/client builds compile none of the probe.

| Measurement | Before (Round 54/57 evidence) | After (Round 58 measured) |
|---|---:|---:|
| Release build needed for the Anim/Bullet performance probe | `17m 58s` first build (`1078 s`); `16m 37s` rebuild after a small fixture edit (`997 s`) — the whole release `--lib` test harness | **`10m 20s`** (`620 s` Cargo, `620.9 s` wall) with dependencies rebuilt in the shared target: **−42.4% / 1.74× faster** than the old first build. **`7m 45s`** (`465 s` Cargo, `465.7 s` wall) incremental rebuild after touching the perf helper source: **−53.3% / 2.14× faster** than the old rebuild |
| Shipped unit tests compiled by default | 6,523 passing at Round 57, including `sim::ext_native::tests::anim_gating_perf_probe` | **6,522 expected** (one env-gated `#[test]` removed; 47 `#[test]` attributes remain in `ext_native.rs`, none in the probe module). Full suite not run by this task; lead/test-engine verifies the count. |
| Per-cell benchmark command after build | `cargo test --release -p vera20k-core --lib --offline -- --exact sim::ext_native::tests::anim_gating_perf_probe --nocapture` | built `ext-perf.exe` directly, one process per cell; no Cargo or test-harness start per cell |
| Default features / production behavior | — | unchanged. `perf-probe` is additive and off by default. No engine, ABI, SDK, generator or sample edit. |

The win is structural and measured on the actual shared machine: benchmark iteration now compiles a normal optimized core library plus one tiny binary instead of a 6,500+ test harness. The exact new numbers are in `artifacts/build-opt-r58/post-change.json` and the raw logs beside it.

## 2. What changed

| File | Change |
|---|---|
| `Oreo/src/sim/ext_native.rs` | The Round 54 probe block (one `#[test]` and its private helpers, formerly inside `mod tests`; 1,057 lines) was removed. Added only a 7-line feature-gated child declaration: `#[cfg(feature = "perf-probe")] #[path = "ext_native_perf_probe.rs"] pub mod perf_probe;` plus its doc comment. File shrinks from 11,047 to 9,997 lines; no production function changed. |
| `Oreo/src/sim/ext_native_perf_probe.rs` (new) | The moved probe (1,069 lines) as a child module of `ext_native`, so every real private engine path remains reachable exactly as before. `#[test] fn anim_gating_perf_probe` became `pub fn run_from_env()`. One pre-existing unused destructured timing variable is now `_ms_per_tick`; no behavior or output format change. |
| `Oreo/src/Cargo.toml` | Adds `[[bin]] name = "ext-perf"`, `path = "bin/ext-perf.rs"`, `required-features = ["perf-probe"]`; adds non-default feature `perf-probe = ["test-support"]`. `test-support` is the existing fixture feature providing the synthetic arena and ART test bindings; it does **not** enable `cfg(test)` or compile `mod tests`. No workspace/Cargo.lock or dependency change. |
| `Oreo/src/bin/ext-perf.rs` (new) | 21-line binary entry point: calls `vera20k_core::sim::ext_native::perf_probe::run_from_env()`. |
| `bench-anim-scripts.ps1` | Builds the release `ext-perf` binary once (`cargo build --release --features perf-probe -p vera20k-core --bin ext-perf --offline`), then runs that executable once per matrix cell. Same 33-cell default matrix, env keys, pack freshness checks, `anim_perf:` line, parsed table, CSV, raw lines and per-cell logs. New optional `-ArtifactsDir` (default `artifacts/build-opt-r58/bench`, so Round 54 evidence is not overwritten), `-SkipBuild`, and existing `-Families`/`-OnlyNamePattern`/timing parameters for pilots. Tested under Windows PowerShell 5.1. |
| `measure-build-times.ps1` (new) | PS 5.1-compatible snapshot/measurement tool. Default `-Mode Record` reads logs only and writes `baseline.json` + `post-change.json`; `-Mode Measure` with explicit switches can time ext-perf build, ext-perf incremental rebuild, core check, core `--lib` release test rebuild, ext-e2e incremental build, and client check/build. Missing logs are reported `not-measured-this-round`, never invented. |

The probe still exercises the real `Simulation::advance_tick`, `spawn_anim_at_world`, `admit_projectile`, host actions, hook dispatch, auto-script gating and OEX1 state assertions. The naive baseline is still clearly labelled test-local direct dispatch. Only its compilation home changed.

## 3. Measured evidence

### 3.1 Release ext-perf build and incremental rebuild

Command (from `I:\vera\Oreo`, started 2026-12-20 13:03:50.809 +08:00, ended 13:14:11.750 +08:00):

```powershell
cargo build --release --features perf-probe -p vera20k-core --bin ext-perf --offline
```

Result: **exit 0**, Cargo output `Finished "release" profile [optimized] target(s) in 10m 20s`; wrapper wall **620.9 s**; binary `I:\vera\Oreo\target\release\ext-perf.exe`, **17,613,312 bytes**, SHA-256 `a61dfa3fde4bfbedc9596c6def142c4ac8c4327193363c56fe2878a48d5a5fd6`. Raw output: `artifacts/build-opt-r58/release-ext-perf-build.log`.

Interpretation and caveats:

- At 12:56 the shared `Oreo\target\release` had only the old `bench-runner.exe` plus `build` script outputs; no usable `deps`/fingerprints for core. This build therefore compiled the release dependency graph (including cranelift/wasmtime), then `vera20k-core` with `test-support` + `perf-probe`, then the tiny `ext-perf` bin. It did **not** compile the `#[test]` modules.
- The other six-core agents were active; `cargo check` for the default core was started at 13:06:25 during this release compile and ended at 13:10:34, so this 10m20s wall is under CPU contention and is conservative.
- A first attempt at 12:57:56 failed because the probe's real fixture/ART helpers are `cfg(any(test, feature = "test-support"))`; the preserved log `release-ext-perf-build-attempt1-missing-test-support.log` records the 10 missing-item errors. No source was hacked to bypass cfg(test): the non-default `perf-probe` feature now implies the existing `test-support` feature. The failed attempt is not part of the timing result.
- Old baseline exact Cargo lines from Round 54: `Finished "release" profile [optimized] target(s) in 17m 58s` (`release-test-build.log`) and `... in 16m 37s` (`release-test-build3.log`). Comparing first build to first build: 1078 s → 620.9 s wall = **457.1 s saved, 42.4% shorter**. Comparing the new first build including dependency rebuild to the old incremental rebuild: 997 s → 620.9 s = **376.1 s saved, 37.7% shorter**. Therefore the same lean target is faster even than rebuilding the old test binary after a one-line test fixture change.
- What Cargo compiled is visible in the log: dependencies and `vera20k-core` plus `ext-perf`; there is no `unittests core_lib.rs` executable line and no test harness. The old log's executable was `unittests core_lib.rs (... vera20k_core-....exe)`.

**Incremental rebuild measurement.** After the build above, the probe source was touched (mtime only; the `_ms_per_tick` warning rename was already saved) and the same cargo command was rerun through `measure-build-times.ps1 -Mode Measure -ExtPerfIncremental`:

- Started 2026-12-20 13:16:31.619 +08:00, ended 13:24:17.274 +08:00.
- Result: **exit 0**, Cargo output `Finished "release" profile [optimized] target(s) in 7m 45s` (`465 s`), wrapper wall **465.7 s**. Raw output: `artifacts/build-opt-r58/release-ext-perf-rebuild.log`; snapshot: `post-change.json`.
- Final rebuilt binary: **17,614,336 bytes**, built 13:24:16, SHA-256 `a3022ef3604241b09cb149ca451abf602a4261585d57aa40d4a45fabf4eccf93`. The rebuild log contains **zero** references to `ext_native_perf_probe`/`ext-perf`/`perf_probe` in warnings/errors: the moved probe now compiles warning-free. The core library emitted 20 pre-existing warnings (down from 21 in the first build because the probe's one unused destructured variable was fixed); relay-protocol's existing warning and the manifest unused-dependency warning remain unrelated.
- Comparison: old Round 54 rebuild after a small fixture correction was `16m 37s` (`997 s`) vs new rebuild `7m 45s`/465.7 s wall → **531.3 s saved, 53.3% shorter, 2.14× faster**. This "incremental" rebuild is crate-level only: Cargo's release profile here is not incremental at the codegen-unit level, so touching the probe still recompiles the optimized core library. The saving is that this library now contains 6,522 fewer test functions, no `cfg(test)` harness and no test executables; dependencies were already warm.

### 3.2 Normal core check and test-count effect

Command (from `I:\vera\Oreo`, started 2026-12-20 13:06:25 +08:00, concurrently with the release codegen above and other agents):

```powershell
cargo check -p vera20k-core --lib --tests --offline
```

Result: **exit 0**, Cargo output `Finished "dev" profile [optimized + debuginfo] target(s) in 4m 11s`; wrapper wall **251.8 s** (Cargo's own time excludes queueing; this was a cold-ish shared debug target after earlier cleanup, not a warm incremental check). Raw output is `artifacts/build-opt-r58/check-core-lib-tests.log`.

There are **zero matches** for `ext_native_perf_probe`, `ext-perf`, `perf_probe`, or `error[` in that log: with default features the moved module and new required-feature binary are not compiled. The check reports the existing warning baseline (core lib 40 warnings, lib test 51 with 26 duplicates, 1 manifest warning); the moved code adds none. The one warning that did appear while compiling the opt-in probe was an unused destructured `ms_per_tick` in `perf_run_churn`, inherited from the test code; it was renamed `_ms_per_tick` before the incremental rebuild, with no logic change.

Test-count accounting: the old `ext_native.rs` contained 48 `#[test]` attributes including `anim_gating_perf_probe`; the new file has 47. The moved probe module has zero `#[test]` attributes (entry point is `pub fn run_from_env`). Exactly one test leaves the normal suite, so Round 57's 6,523 passing becomes **6,522 expected**. No full suite was run here; the lead's test-engine run should confirm.

### 3.3 Benchmark matrix equivalence against Round 54

The full default matrix (33 cells, not only a subset) was run three times under **Windows PowerShell 5.1.19041.6456** (`powershell.exe -NoProfile -ExecutionPolicy Bypass`), invoking the release `ext-perf.exe` once per cell. All runs exited 0 and completed 33 cases. The Round 54 reference `artifacts/perf-anim-r54/parsed-results.txt` was read only and remains byte-identical (SHA-256 `fb12f37d16e034986f76e2028f6322dd63fb322cc2a980dda78e775d34925662`, 33 lines).

| Run | Invocation | Wall including all 33 process starts | Output |
|---|---|---:|---|
| R58 run 1 | `bench-anim-scripts.ps1 -SkipBuild` (binary A built 13:14, no Cargo per cell; pack from source 13:13:57) | 8.0 s | `artifacts/build-opt-r58/bench/` |
| R58 run 2 | same script/binary/pack with `-ArtifactsDir ...\bench-run2` (variance check) | 7.68 s | `artifacts/build-opt-r58/bench-run2/` |
| R58 run 3 | normal script build path, no `-SkipBuild`, after warning cleanup and fresh QA pack: cargo build no-op `Finished release ... in 0.63s`, then final binary B hash `a3022ef3...` | 7.95 s | `artifacts/build-opt-r58/bench-run3/` |
| R54 reference | `cargo test --release --lib ... --exact` per cell | 29.4 s (reported in Round 54) | `artifacts/perf-anim-r54/` |

Fixes to prerequisites: when the first invocation at 13:14:31 was attempted, the script correctly refused to run because another Round 58 agent had just changed `extensions/src/Oreo.Extensions.Sdk/ObjectExtension.cs` (13:13:57) after the old pack publish (12:11:46). I republished only the required sample with `dotnet publish -c Release -r win-x64 --nologo` from `extensions/samples/Pack.ScriptsCategories` (exit 0, wall 15.2 s, log `pack-publish.log`); no sample/source was edited. Runs 1–2 used that fresh pack SHA-256 `3b030e2a305b5d1f9243f32156f4dd7edc658d8b59a1031d1f2074b7e0c68915`, mtime 13:15:05. A later attempt at 13:24 was again correctly refused because the same QA file had changed again (13:18:31); I republished only the sample again (exit 0, wall 7.5 s, log `pack-publish-run2.log`) and run 3 used pack SHA-256 `f285af3a82f2d29356419c5b880d558f4c9689040f01c2a1f52150835619d15e`, mtime 13:24:44. This freshness guard works as designed. All three runs passed every per-cell assertion and produced raw result lines, CSV, header and logs with the same schema as Round 54; run 3 also validates the script's own `cargo build` step (`bench-run3/build.log`: `Finished "release" ... in 0.63s`) and the final rebuilt binary.

**Structural equivalence (hard assertions):** all 33 labels are present in all three new runs. In every run, every non-timing field is **exactly equal** to Round 54 for every cell: `n`/`births`, `scripted_pct`, `ticks`, `warmup`, `rounds`, `loaded`, attached/pending counts, `state_len`, entry bytes, `credits_delta`, `expected_credits`, `updates`/`updates_observed`, `expected_updates`, `live_end`/`in_logic_end`, `caps`, and all serial/auto/bind booleans. This includes the mounted-state identities (e.g. Anim 1,000 @100% → attached_anim=1000, state_len=28119, anim_entry_bytes=28000, credits_delta=3,000,000, updates_observed=300,000; Bullet 1,000 @10% → attached_bullet=100, bullet_entry_bytes=3000, credits=600,000, updates=30,000; churn → 13,500 births, 67,500 updates=5.000/birth, credits=2,038,500, attached_final=0). Full field-by-field evidence: `artifacts/build-opt-r58/equivalence.txt`, `equivalence.json`, `equivalence-run3.json`.

**Timing variation (soft, noisy):** primary `ms_per_tick` values below are median-of-rounds from the raw lines. Ratios compare each Round 58 run to quiet Round 54, not to each other. Values naturally vary with shared-machine load; Round 58 timings are **not** a performance improvement claim.

| Cell | R54 ms/tick | Run 1 | ratio | Run 2 | ratio | Run 3 (final bin) | ratio |
|---|---:|---:|---:|---:|---:|---:|---:|
| anim-none-n1000 | 0.11074 | 0.10826 | 0.978 | 0.10609 | 0.958 | 0.10852 | 0.980 |
| anim-scripts-n1000-p0 | 0.17772 | 0.18781 | 1.057 | 0.18733 | 1.054 | 0.20167 | 1.135 |
| anim-scripts-n1000-p10 | 0.23212 | 0.26132 | 1.126 | 0.25225 | 1.087 | 0.26159 | 1.127 |
| anim-scripts-n1000-p50 | 0.42814 | 0.46344 | 1.082 | 0.49763 | 1.162 | 0.48084 | 1.123 |
| anim-scripts-n1000-p100 | 0.67320 | 0.74014 | 1.099 | 0.79303 | 1.178 | 0.76388 | 1.135 |
| anim-naive-n1000 | 0.35433 | 0.38498 | 1.087 | 0.38582 | 1.089 | 0.37193 | 1.050 |
| bullet-none-n1000 | 0.38031 | 0.41743 | 1.098 | 0.46018 | 1.210 | 0.39754 | 1.045 |
| bullet-scripts-n1000-p0 | 0.46895 | 0.51792 | 1.104 | 0.53346 | 1.138 | 0.48322 | 1.030 |
| bullet-scripts-n1000-p10 | 0.55326 | 0.58465 | 1.057 | 0.58179 | 1.052 | 0.56475 | 1.021 |
| bullet-scripts-n1000-p50 | 0.77641 | 0.90706 | 1.168 | 0.85886 | 1.106 | 0.80353 | 1.035 |
| bullet-scripts-n1000-p100 | 1.02208 | 1.37214 | 1.342 | 1.27095 | 1.243 | 1.18319 | 1.158 |
| bullet-naive-n1000 | 0.65898 | 0.74619 | 1.132 | 0.76395 | 1.159 | 0.71073 | 1.079 |
| churn-none-b100 | 0.23690 | 0.22810 | 0.963 | 0.22550 | 0.952 | 0.24040 | 1.015 |
| churn-scripts-b100 | 0.66060 | 0.66130 | 1.001 | 0.67710 | 1.025 | 0.68120 | 1.031 |
| tanks-none | 0.09809 | 0.10217 | 1.042 | 0.09839 | 1.003 | 0.12734 | 1.298 |
| tanks-frameonly | 0.10950 | 0.11534 | 1.053 | 0.10723 | 0.979 | 0.10486 | 0.958 |
| tanks-scripts-categories | 0.13345 | 0.15188 | 1.138 | 0.12348 | 0.925 | 0.13178 | 0.987 |

Across all 33 cells, run 1 ratios are 0.908–1.690, run 2 ratios are 0.925–1.243 and run 3 ratios are 0.916–1.590. The near-zero n=0 baselines (0.003–0.006 ms/tick) are noise-dominated (e.g. bullet-none-n0 0.00600 → 0.01014 in run 1). Restricting to the 28 cells with Round 54 `ms_per_tick >= 0.02`, run 1 is **0.943–1.342×**, run 2 is **0.925–1.243×**, and run 3 (final binary, latest pack) is **0.958–1.298×**. Run 3 is closer to Round 54 on most larger cells (e.g. bullet-scripts-n1000-p100 +15.8%, bullet p50 +3.5%, churn scripts +3.1%); its largest outlier is the small `tanks-none` baseline (0.098 → 0.127 ms/tick, +0.029 ms). The first two runs had larger deviations (+34%/+24% on bullet-scripts-n1000-p100). This spread is reported as observed rather than rounded away; likely contributors are shared CPU contention during the daytime reruns (other agents were running extension tests/builds), changed codegen context of a normal bin vs test harness, and run-to-run variance. Structural outputs and assertions are exact in all three runs, so this does not indicate a logic change; **no benchmark-speed regression or improvement is claimed** from these timings. Compile-time measurements in §3.1 are the optimization result.

### 3.4 Other build targets in the snapshot

`artifacts/build-opt-r58/baseline.json` records the before-change evidence available from preserved logs, and `post-change.json` records only what was actually measured this round. `measure-build-times.ps1 -Mode Record` regenerates `post-change.json` from logs and prints the pass/fail-style status table; its last run showed:

| Snapshot item | Status | Cargo `Finished in` | Wrapper wall |
|---|---|---:|---:|
| baseline: release core `--lib` test full build (Round 54) | historical | 17m 58s | — |
| baseline: release core `--lib` test rebuild after fixture edit (Round 54) | historical | 16m 37s | — |
| baseline: ext-e2e dev build (Round 57 log) | historical | 7m 25s | — |
| baseline: client `vera20k` dev build (Round 57 log) | historical | 28m 06s | — |
| baseline: client `vera20k` dev check (Round 57 log) | historical | 7m 15s | — |
| post: release `ext-perf` first build (perf-probe, dependencies rebuilt) | **measured-pass**, exit 0 | **10m 20s** | **620.9 s** |
| post: release `ext-perf` incremental rebuild after touching perf helper | **measured-pass**, exit 0 | **7m 45s** | **465.7 s** |
| post: `cargo check -p vera20k-core --lib --tests --offline` | **measured-pass**, exit 0 | **4m 11s** | **251.8 s** |
| post: old release core `--lib` test rebuild after touching `ext_native.rs` | not measured this round | — | — |
| post: ext-e2e dev incremental rebuild after touching `ext-e2e.rs` | not measured this round | — | — |
| post: client `vera20k` incremental check / build | not measured this round | — | — |

Why the last four were not run: the timebox was prioritized on delivering and validating the new benchmark target; the shared target was already under concurrent builds/tests; old test and client targets are 7–28 minute jobs. They are **not** claimed as improved by measurement here. The feature is off by default, so they should compile the same production code as before apart from one removed test function; the lead's final test-engine/client builds provide the confirmation. `measure-build-times.ps1 -Mode Measure` implements each outstanding measurement (`-CoreTestRebuild`, `-ExtE2eIncremental`, `-ClientCheck`, `-ClientBuild`) so it can be filled in later without hand-editing JSON. The ext-e2e dev build baseline (7m25s) is only historical context from Round 57, not a controlled before/after pair.

The release ext-perf executable was linked at `I:\vera\Oreo\target\release\ext-perf.exe`; after the measured rebuild it is 17,614,336 bytes. No `cargo clean` was run by this task and no Cargo dependencies were deleted.

## 4. Limitations and honest scope

- **No production behavior, ABI, schema, SDK, generator or sample was edited.** The only engine file touched is the test-only/benchmark module placement in `ext_native.rs`; all functional edits are gated behind the non-default `perf-probe` feature or live in new bin/tooling files. No commit was made.
- **Old baseline is historical, not a fresh controlled rerun.** Round 54's preserved Cargo logs give exact `Finished` durations of `17m 58s` (first release test build) and `16m 37s` (rebuild). Round 58 did not rerun the old test target as a timing experiment: the shared `Oreo/target` release/debug dependencies had been depleted by earlier cleanup, and a 16–18 minute build would consume the timebox and hold/contend the shared lock. The lead's final test-engine run is the validation build.
- **Shared-machine wall times are noisy.** Other Round 58 agents were building/running client and e2e work concurrently; this task also started its `cargo check` while release codegen was running. Cargo's `Finished in` and wrapper wall seconds are both recorded separately. The cold/new build includes rebuilding dependencies in the shared target; warm incremental numbers are the more useful repeated-work comparison.
- **This is a compile-time and output-equivalence check, not a new performance claim.** New timing values naturally differ from Round 54 because of CPU load and normal run-to-run variance; the benchmark logic was moved, not tuned. Mounted counts, credits and update identities are the hard equivalence evidence.
- **Test count is reported as expected from source diff, not from a full run.** Round 57 had 6,523 passing; exactly one `#[test]` function was removed from the default lib tests. Full regression execution is owned by the lead (`test-engine.ps1`).
- **ext-e2e and client measurements are recorded only if actually run and logged.** Their baseline entries come from preserved Round 57 shared-target logs and are not isolated clean-machine timings. The new feature is off for both, so their source behavior is unaffected, but a warm cache result for them is still useful evidence only when present in `post-change.json`.
- **Future parallelism ideas are documented, not silently applied.** In particular the scripts do not force separate target directories: duplicating the target saves lock waiting but costs a full dependency build and disk. `bench-anim-scripts.ps1` does honor an explicitly set `CARGO_TARGET_DIR`.

## 5. Quick wins for agent parallelism (recommended practice)

1. **Use the benchmark bin, not the test harness, for perf iterations.** `cargo build --release --features perf-probe -p vera20k-core --bin ext-perf --offline` then `bench-anim-scripts.ps1 -SkipBuild`; tune parameters and `-OnlyNamePattern` for pilots. Keep release test builds for final regression.
2. **Never run `cargo clean -p vera20k` (or broad clean) in the shared target.** Round 57's cleanup removed 607 files / 3.2 GiB and emptied shared dependency artifacts, forcing all agents to rebuild from cold (the Round 57 real-client build then reported 28m06s including cache recovery/queueing). Clean only a private target you own. `cargo clean -p <small-leaf>` is still not risk-free when Cargo's shared artifacts are involved; avoid cleaning while others build.
3. **Give long independent agent jobs a private absolute target when lock waits dominate.** For example `CARGO_TARGET_DIR=I:\vera\artifacts\build-opt-r58\target-<agent>` in that agent's process only. This trades disk and a cold dependency build for no shared lock queue. Do not set it globally, and do not use it for the quick shared-cache verification above; discard only your own private target afterward. Budget disk: the dependency tree here is multiple GiB per target.
4. **Batch edits before compiling.** In this task a first build proved test-support APIs were missing and was corrected by the feature relation; each cargo invocation after an edit competes for CPU with every other agent. Check feature/cfg requirements before launching full release builds.
5. **Use `cargo check` for type-level feedback and focused tests for narrow changes.** A release `--lib` test build or full client build should be a scheduled milestone, not the default inner loop. This task's `measure-build-times.ps1 -Mode Record` is free and gives current evidence from logs without touching Cargo.
6. **Gate heavy opt-in regressions with `#[ignore]` as a future step.** It preserves the test bodies but keeps ordinary suite time down; explicit CI/test-engine invocations can run them with `--ignored`. Not implemented in Round 58 because it changes how the full test count is collected and belongs with the lead's test policy. This is separate from `ext-perf`, which is now not a test at all.
7. **Do not run old full release test rebuilds concurrently with the client build.** Both are large codegen jobs; the shared six-core machine makes wall times non-comparable under contention. Prefer sequential scheduling for timing evidence.

## 6. Reproduction

```powershell
# 1. Build the lean release benchmark binary (from Oreo)
Set-Location I:\vera\Oreo
cargo build --release --features perf-probe -p vera20k-core --bin ext-perf --offline

# 2. Full matrix (PS 5.1 compatible; builds once, then runs built ext-perf.exe per cell)
& I:\vera\bench-anim-scripts.ps1 *> I:\vera\artifacts\build-opt-r58\bench\bench.log

# Quick pilot (example; values below are a pilot, not the published matrix)
& I:\vera\bench-anim-scripts.ps1 -Families anim -OnlyNamePattern '^anim-none-n1000$' -Warmup 3 -Ticks 5 -Rounds 1 -SkipBuild
# Or a bounded real-row pilot on the real published packs
& I:\vera\bench-anim-scripts.ps1 -OnlyNamePattern '^(anim-scripts-n1000-p100|churn-scripts-b100|tanks-none)$'

# 3. Default-feature compile check
cargo check -p vera20k-core --lib --tests --offline

# 4. Snapshot: reads logs only; writes baseline.json and post-change.json
& I:\vera\measure-build-times.ps1

# Optional actual measurements (explicit; expensive switches noted in script header)
& I:\vera\measure-build-times.ps1 -Mode Measure -ExtPerfIncremental -CoreCheck
# & I:\vera\measure-build-times.ps1 -Mode Measure -CoreTestRebuild -ExtE2eIncremental -ClientCheck
```

`ext-perf.exe` with `OREO_ANIM_PERF_CASE` unset returns immediately with no output.

## 7. Artifact index (`artifacts/build-opt-r58/`)

| Path | Contents |
|---|---|
| `baseline.json` | Machine-readable before-change evidence parsed from preserved Round 54/57 logs. |
| `post-change.json` | Machine-readable actual Round 58 measurements; missing items explicitly `not-measured-this-round`. |
| `release-ext-perf-build.log` | Successful release ext-perf build stdout/stderr, timestamps, wrapper wall seconds and Cargo `Finished in`. |
| `release-ext-perf-build-attempt1-missing-test-support.log` | Preserved failed first attempt that exposed the need for `perf-probe = ["test-support"]`; not used in timing conclusions. |
| `release-ext-perf-rebuild.log`, `measure-ext-perf-incremental-console.log` | Touched-source incremental rebuild (7m45s / 465.7s wall) and measurement script console/table. |
| `check-core-lib-tests.log` | `cargo check -p vera20k-core --lib --tests --offline`: exit 0, 4m11s / 251.8s wall. |
| `pack-publish.log`, `pack-publish-run2.log` | Prerequisite `dotnet publish` of only `Pack.ScriptsCategories` after concurrent QA source edits (15.2 s, 7.5 s). Not source edits; the freshness guard refused stale packs. |
| `bench/` | Primary Round 58 matrix (run 1, PS 5.1): `bench.log`, `parsed-results.txt/.csv`, `run-header.txt`, `build.log`, `logs/<case>.log` (33 logs). |
| `bench-run2/` | Second PS 5.1 matrix on same binary/pack for variance. |
| `bench-run3/` | Third PS 5.1 matrix through normal script build path on final rebuilt binary + newest QA pack; `build.log` shows cargo no-op `Finished release ... in 0.63s`. |
| `equivalence.txt`, `equivalence.json`, `equivalence-run3.json` | Field-by-field identity and timing-ratio comparison of all three Round 58 runs against the 33 Round 54 reference rows. |
| `ext_native.before.sha256.txt` | Original probe-containing `ext_native.rs` hash/line count captured before the move. |
| Other `*.log` (e.g. old test rebuild, ext-e2e, client) | Only present/recorded if that optional measurement was actually executed; absent means not measured. |

Round 54 reference evidence remains untouched in `artifacts/perf-anim-r54/` (parsed results SHA-256 `fb12f37d16e034986f76e2028f6322dd63fb322cc2a980dda78e775d34925662`, 33 lines).

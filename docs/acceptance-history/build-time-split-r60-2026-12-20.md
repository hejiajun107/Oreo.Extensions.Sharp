# Round 60 — Build-time optimization stage 3: `ext_native` test split, slice 1

Date: 2026-12-20 (Asia/Shanghai). Owner: `build-split-r60`. Status: **implemented and measured**; full `test-engine.ps1` run left to the lead. Implements the first slice of the Round 59 §4 plan ([Round 59 report](build-time-optimization-r59-2026-12-20.md)).

## 1. Result in one page

Four pure Host-contract tests moved out of the monolithic `sim::ext_native::tests` module into an explicit Cargo integration test target, `ext_native_host_contract`. Editing those tests now rebuilds only a small integration crate and relinks a 23.2 MB test executable; it no longer rebuilds the monolithic `--lib` test unit (Round 59 baseline: 13m35s, 193.4 MB exe + 701.5 MB PDB).

| Item | Outcome |
|---|---|
| New target | `[[test]] name = "ext_native_host_contract"`, `path = "tests/ext_native_host_contract.rs"`, `required-features = ["test-support"]` in `Oreo/src/Cargo.toml` (`Oreo/src/tests/ext_native_host_contract.rs`). |
| Minimal facade | New `Oreo/src/sim/ext_native_test_support.rs` (child of `sim::ext_native`), plus one `#[cfg(feature = "test-support")] #[path = "ext_native_test_support.rs"] pub mod test_support;` declaration at the bottom of the production region next to the existing `perf_probe` declaration. No other production line was edited by this task. |
| Tests moved | 4: `world_guard_bounds_reentrancy_depth_and_host_access`, `host_callbacks_refuse_over_depth_and_foreign_thread`, `host_ini_value_reads_final_merged_extension_metadata`, `decision_hooks_refuse_host_writes_with_status_8`. Originals deleted from `ext_native.rs`; assertions preserved. |
| Coverage bookkeeping | `ext_native.rs` `#[test]` count **47 → 43**; integration target has **4** tests; total **43 + 4 = 47**, exactly the original 47. Remaining `mod tests` region is byte-for-byte the original minus the four moved tests plus a four-line Round 60 comment (verified programmatically). |
| First build of the new target | **exit 0**, Cargo `Finished test profile ... in 4m 47s`, wrapper wall **287.2 s**. Cold `test-support` library variant + small integration target; no `--lib` test harness. Artifacts: `23,199,744`-byte exe, `113,930,240`-byte PDB. |
| Incremental rebuild after touching only `Oreo/src/tests/ext_native_host_contract.rs` | **exit 0**, Cargo **7.33 s**, wrapper wall **7.5 s** (uncontended run; target generated no warnings after cleanup). Compare Round 59 monolithic touch rebuild 13m35s. |
| Rebuild after touching only the facade `Oreo/src/sim/ext_native_test_support.rs` | **exit 0**, Cargo **1m 24s**, wrapper wall **84.6 s**. Facade edits live in the library, so the core library is rebuilt with `test-support` and the small target relinked; the `#[test]` harness is still not compiled. |
| Shared-lock observation | One incremental attempt overlapped ui-host-r60's client test build and reported Cargo `5m 08s` / wall `309.1 s`, including `Blocking waiting for file lock on build directory`; the client log last changed at 17:41:55 and our build ended at 17:42:02, i.e. almost all of the 5m08s was lock wait, not compile. Raw log preserved as `ext-native-host-contract-incremental-lockcontended.log`; the uncontended log is `ext-native-host-contract-incremental.log`. |
| Integration test run | `cargo test -p vera20k-core --test ext_native_host_contract --features test-support --offline -- --test-threads=1`: **exit 0, 4 passed; 0 failed** in 0.03 s. Raw output in `ext-native-host-contract-test-run.log`. |
| Wired into `test-engine.ps1` | New explicit section immediately after pack-artifact validation and before the Pack.All tests: `cargo test -p vera20k-core --test ext_native_host_contract --features test-support --offline -- --test-threads=1`; throws on failure and prints test/result lines. |
| Optional Round 60 metrics | `measure-build-times.ps1 -Round 60` defaults to `artifacts\build-split-r60`, records the Round 59 baseline as historical and measures the new target build, test-only incremental, facade rebuild and an optional post-split `--lib` rebuild. Default Record mode runs no cargo. |
| Post-split monolithic `--lib` rebuild | **Not completed by this task; lead's final `test-engine.ps1` is the authoritative validation.** Attempt 1 **failed (exit 101, wall 361.3 s)** during type-check of the `#[cfg(test)]` code in ui-host-r60's new `src/util/ext_ui_mailbox.rs`: 11 × E0133 unsafe-call-without-`unsafe`-block errors at test call sites of `ui_poll_input` (lines 519, 580, 649, 669, 670, 675, 683, 692, 695, 702, 772). None is in the moved tests or the Round 60 facade. Raw log: `dev-core-lib-test-rebuild-first-failed-ui-tests.log`. Attempt 2, after ui-host-r60 fixed those test call sites, was still in `rustc` at **10m45s wall** (17:54:48–18:05:33; CPU 368.8 s, ~13 GB working set, no test exe/PDB, no `Finished`/exit); it was cancelled at the round timebox to release the shared Cargo lock for the lead's final run. **No pass or fail is claimed for attempt 2**; see `dev-core-lib-test-rebuild-second-attempt-note.txt`. |
| Not changed / not run | No C#/SDK/schema/ABI/UI edits by this task; no `cargo clean`; no commits; no audio; no real client launched. Full `test-engine.ps1` was not run here (lead runs it). `ext_native.rs` final content also contains ui-host-r60's production UiHost wiring and other agents' tree changes; measurements are of the shared in-progress tree and shared loaded host. |

## 2. What changed

### 2.1 New integration target

`Oreo/src/Cargo.toml` (`autotests = false`) gains one explicit target after the Round 58 `ext-perf` bin:

```toml
[[test]]
name = "ext_native_host_contract"
path = "tests/ext_native_host_contract.rs"
required-features = ["test-support"]
```

`Oreo/src/tests/ext_native_host_contract.rs` is an ordinary Cargo integration test: a separate crate that links the core library built with `test-support`. It needs no pack, NativeAOT/CoreCLR runtime, network or environment variable, and runs each test on one thread (`--test-threads=1`) like the other ext_native contract tests. Its runner command is recorded in the file header and in `test-engine.ps1`.

### 2.2 Safe test-only facade

`Oreo/src/sim/ext_native_test_support.rs` is declared inside `ext_native` only for the non-default `test-support` feature:

```rust
#[cfg(feature = "test-support")]
#[path = "ext_native_test_support.rs"]
pub mod test_support;
```

It is a child of `sim::ext_native`, so it reaches the private thread-locals and `extern "C"` callbacks without making them public. It exposes only what the four moved tests need, with raw pointers / `unsafe` / sentinel outputs kept inside the crate:

- constants `MAX_WORLD_REENTRANCY_DEPTH`, `HOST_WORLD_REFUSED` (7), `HOST_DECISION_READONLY_REFUSED` (8);
- `world_depth()`, `host_world_access_permitted()`, `with_world_depth_override(depth, body)` (RAII restore on return or unwind);
- `with_world_guard(sim, rules, body)` — runs the production `WorldGuard` (same pointer installation and depth accounting as a hook dispatch) while borrowing `sim` and `rules` for the whole scope;
- `host_get(subject, property, &mut out)`, `host_set(subject, property, value)`, `host_action(action, target, value, &mut out)`, `host_modify(...)` — null-context Host wrappers taking safe references; refused calls leave the caller's sentinel receipt untouched;
- `IniValueBuffer::{Sizing, NullWithCapacity(u32), Buffer(&mut [u8])}` and `host_ini_value(category, type_hash, key, buffer)` — names the C ABI sizing/null/short-buffer cases without exposing raw pointers; `host_ini_value_with_null_key(..)` is the explicit invalid-argument probe;
- `with_safe_dispatch_frame(body)` — sets `SAFE_ACTIVE`, pushes a fresh `SAFE_FRAMES` frame, returns `(result, queued_commands)` and restores both states on unwind;
- `enter_decision_readonly_hook(hook)` / `decision_readonly_hook()` — opaque RAII read-only decision scope (nested scopes restore the outer hook).

No production build enables `test_support`; normal library/client builds compile none of it. The core crate already has the `test-support` feature and public fixture APIs used by client tests (`Simulation::new`, `RuleSet::empty_for_test`, `RuleSet::from_ini`, `arena_fixture::clear_ground_ini`, `rival_arena`, `entity_mut_for_test`, `Health::set_for_test`, `houses()`), so no new Cargo feature was needed.

The only edit outside the new files in `ext_native.rs` is the seven-line module declaration at the bottom of the production region (after `pub mod perf_probe;`), coordinated with and approved by ui-host-r60, who owns the production region. The remaining 342-line removal and comment are inside this task's `mod tests` region.

### 2.3 The four moved tests

Line numbers refer to `artifacts/build-split-r60/ext_native.before-r60.rs` (the pre-Round-60 file, unrelated to later production edits):

| Original location in `ext_native.rs` `mod tests` | Integration target location | Private state used before | Now exercised through |
|---|---|---|---|
| line 4075 `world_guard_bounds_reentrancy_depth_and_host_access` | `tests/ext_native_host_contract.rs` | `WORLD_DEPTH`, `WorldGuard::enter`, `host_world_access_permitted` | facade depth / `with_world_guard` / `with_world_depth_override` / predicate |
| line 4097 `host_callbacks_refuse_over_depth_and_foreign_thread` | same | `CURRENT_WORLD`, `CURRENT_RULES`, `WORLD_DEPTH`, `host_get/set/action` | facade `with_world_guard`, `with_world_depth_override`, `host_get/set/action` |
| line 4139 `host_ini_value_reads_final_merged_extension_metadata` | same | `WorldGuard`, `WORLD_DEPTH`, `host_ini_value` | facade `with_world_guard`, `host_ini_value` + `IniValueBuffer`, `host_ini_value_with_null_key` |
| line 4421 `decision_hooks_refuse_host_writes_with_status_8` | same | `CURRENT_WORLD/RULES`, `SAFE_FRAMES/SAFE_ACTIVE`, `DecisionReadOnlyGuard`, `decision_readonly_hook`, `host_set/get/action/modify_api`, `Simulation.substrate`/`houses` | facade `with_world_guard`, `with_safe_dispatch_frame`, `enter_decision_readonly_hook`, `decision_readonly_hook`, Host wrappers; public `entity_mut_for_test`, `Health::set_for_test`, `houses()` |

Assertions and comments are preserved; only private setup changed. Two small strengthening assertions were added (`world_depth() == 0` after the guard/override scopes and after the foreign-thread check). The decision-hook authoritative Health check still reads the live entity (`entity_mut_for_test`), and the credits check still reads the live house economy. The receipt sentinel for the six refused non-Log actions is initialised once to 7 before the loop and asserted unchanged after each refusal, which is equivalent to resetting it to 7 before every call.

Tests intentionally left in `ext_native.rs` for the next slice: `host_money_read_and_action_prevalidation_contract` needs a broader facade (`safe_handle_action`, `drain_safe_commands`, `HOST_PROPERTY_MONEY`, frame queue length); `decision_hooks_have_world_context` and the pack/bridge/typed/INI/object-extension tests are environment/runtime-gated (`OREO_EXT_TEST_*`); the D8 `encode_launch_result` tests are pure ABI helpers owned by the ABI area rather than Host-contract tests. No coverage was dropped: all four removed tests run in the new target and every other original test remains in `ext_native.rs`.

## 3. Verification performed

- `cargo metadata --no-deps --offline` registered `ext_native_host_contract` as `test` target at `src/tests/ext_native_host_contract.rs`.
- Static coverage check against `ext_native.before-r60.rs`: original `#[test]` = 47, `ext_native.rs` = 43, integration = 4; four names present once in the integration target and absent from `ext_native.rs`; no original named function lost; no duplicate test names; remaining `mod tests` region (from `#[cfg(test)] mod tests {` to EOF) equals original lines 4073–4074 + four-line comment + original lines 4549–9997, i.e. the only change there is the four migrated tests and the comment. Assertion-family lines: 533 original → 482 remaining + 53 integration = 535 (two added depth assertions above).
- Target run (`ext-native-host-contract-test-run.log`):

  ```
  running 4 tests
  test decision_hooks_refuse_host_writes_with_status_8 ... ok
  test host_callbacks_refuse_over_depth_and_foreign_thread ... ok
  test host_ini_value_reads_final_merged_extension_metadata ... ok
  test world_guard_bounds_reentrancy_depth_and_host_access ... ok

  test result: ok. 4 passed; 0 failed; 0 ignored; 0 measured; 0 filtered out; finished in 0.03s
  ```

- `measure-build-times.ps1 -Round 60` (Record) exit 0 and reports only logs actually present; `test-engine.ps1` and `measure-build-times.ps1` parse cleanly.
- First post-split `cargo test -p vera20k-core --lib --no-run --offline` attempt failed at compile time with the 11 ui-host-r60 `util::ext_ui_mailbox` test-module E0133 errors listed in §1, not with any error in `ext_native.rs`, the moved tests or `test_support` (the default-feature library and the `test-support` library variant had already compiled). The second attempt, after ui-host-r60's fix, was still compiling at 10m45s when the timebox ended and was cancelled to release the shared lock; it produced no test binary, `Finished` line or exit code. Therefore this task does **not** claim the remaining `--lib` tests compile/run post-split; the lead's final `test-engine.ps1`/full lib run must confirm. The 4 moved tests themselves were compiled and run green on the final integration-test source.
- Not run by this task: full `test-engine.ps1` (including Pack.All and the `-Full` lib suite), C#/SDK/generator builds, release/client builds. Those belong to the lead / ui-host-r60 / ui-abi-r60.

## 4. Measurements

Host `DESKTOP-SC0TGQV` (Intel i5-9600KF, 6 cores/6 logical, 32 GB RAM, Windows 10 19045), `cargo 1.100.1`, `rustc 1.100.1`, default shared target `Oreo\target`. The machine was loaded by other agents' builds and desktop processes during the round (client builds, MSBuild, gui tests, ABI/sample builds), so wall times are shared-machine observations, not clean-room constants. Commands below ran from `I:\vera\Oreo`; `measure-build-times.ps1 -Round 60 -Mode Measure` ran the `--no-run` builds and wrote the logs.

| Measurement | Command (after optional touch) | Cargo Finished | Wrapper wall | Exit | Log |
|---|---|---|---|---|---|
| Round 59 baseline, monolithic `--lib` test rebuild after touching `ext_native.rs` | `cargo test -p vera20k-core --lib --no-run --offline` | 13m 35s | 815.6 s | 0 | `artifacts/build-opt2-r59/baseline-touch-ext_native-test-rebuild.log` (historical, not rerun) |
| First build of new target (cold `test-support` library variant) | `cargo test -p vera20k-core --test ext_native_host_contract --features test-support --no-run --offline` | 4m 47s | 287.2 s | 0 | `ext-native-host-contract-build.log` |
| Touch only `Oreo/src/tests/ext_native_host_contract.rs` | same command after touch | **7.33 s** | **7.5 s** | 0 | `ext-native-host-contract-incremental.log` |
| Touch only `Oreo/src/sim/ext_native_test_support.rs` | same command after touch | 1m 24s | 84.6 s | 0 | `ext-native-test-support-rebuild.log` |
| Same as incremental, but overlapping ui-host's client build | same command after touch | 5m 08s (includes lock wait) | 309.1 s | 0 | `ext-native-host-contract-incremental-lockcontended.log` |
| Post-split monolithic `--lib` test rebuild after touching `ext_native.rs`, first attempt (failed in ui-host-r60's `ext_ui_mailbox` tests) | `cargo test -p vera20k-core --lib --no-run --offline` | — (no `Finished`; 17 warnings, 11 errors) | 361.3 s | 101 | `dev-core-lib-test-rebuild-first-failed-ui-tests.log` |
| Post-split monolithic `--lib` test rebuild, rerun after ui-host-r60's fix | `cargo test -p vera20k-core --lib --no-run --offline` | — (still in `rustc`, no `Finished`) | 10m45s when cancelled | — (no exit code; cancelled) | no log written; see `dev-core-lib-test-rebuild-second-attempt-note.txt` |

### 4.1 Reading the numbers

- **First build (4m47s) is a one-time cost**, not the hot path: it compiled the core library with the `test-support` feature (a feature variant not cached in the shared target at that moment) plus the small integration test crate. It never compiled the `--lib` test harness. The Round 59 baseline's 13m35s was a warm-target touch rebuild of the monolithic harness alone.
- **Hot path is test-only edits: 7.33 s Cargo / 7.5 s wall** (uncontended), versus 13m35s for the same edit inside `ext_native.rs`. That is roughly two orders of magnitude lower on this host. The integration executable is 23,199,744 bytes with a 113,930,240-byte PDB; its unit `out` directory totals about 137 MB, versus the Round 59 monolithic 193,400,320-byte exe + 701,501,440-byte PDB and ~1.86 GB unit directory.
- **Editing the facade** (`ext_native_test_support.rs`) is cheaper than the old loop but not free: 1m24s because the file belongs to the library and rebuilds the `test-support` library variant, then relinks the small target. It still skips the monolithic `#[test]` harness. Keep the facade small and stable; migrate additional tests in batches.
- **Lock contention artifact:** the 5m08s incremental record is not a compile-time regression. The log begins with `Blocking waiting for file lock on build directory`, warns only on fresh cached dependencies, and shows `Compiling vera20k-core` once at the end. ui-host-r60's client test log was last written at 17:41:55 and our run ended at 17:42:02, so the compile portion after lock release was about the same 7–13 s range. The uncontended record is the one summarised in `post-change.json`. Run cargo measurements on an otherwise idle shared target, or use a private `CARGO_TARGET_DIR` as the measure script header explains.
- Cargo's test-profile build reports `Compiling vera20k-core` for both the integration test crate and any rebuilt library variant; the raw logs show which artifacts were produced (`Executable tests\ext_native_host_contract.rs`).
- **Post-split monolithic rebuild is incomplete, not a pass:** attempt 1 failed only in ui-host-r60's concurrently added `ext_ui_mailbox` unit-test code (11 E0133 errors), which is outside this task's files and was fixed by ui-host-r60 at ~17:54. Attempt 2 was still in `rustc` at 10m45s / ~13 GB working set / 368.8 s CPU when cancelled for the timebox; it had not reached `Finished`, linking, or an exit code. The 47→43 lib test-count reduction is verified statically, and the 4 extracted tests pass in the integration target, but the remaining lib harness compile/run is left to the lead's final validation.

## 5. Tooling changes

- `test-engine.ps1`: new "ext_native host-contract integration target (Round 60)" section after the required-pack existence check and before the Pack.All litany. It runs `cargo test -p vera20k-core --test ext_native_host_contract --features test-support --offline -- --test-threads=1`, fails the script on non-zero exit, and prints `running` / `test ` / `test result:` lines. It does not set any `OREO_EXT_TEST_*` variable. The `--lib` invocations still run the remaining 43 `ext_native::tests`, so lib + target together run all 47 original ext_native tests.
- `measure-build-times.ps1`: `-Round 60` defaults to `artifacts\build-split-r60`; baseline snapshot references the Round 59 monolithic `--lib` log as historical; post snapshot records the four Round 60 logs above and the optional post-split `--lib` log. New Measure switches: `-ExtNativeHostContractBuild`, `-ExtNativeHostContractIncremental`, `-ExtNativeTestSupportRebuild`; the existing `-DevCoreTestRebuild` works for the post-split monolithic measurement. Record mode was verified exit 0; Round 58/59 defaults and artifacts were left untouched.
- No new Cargo features, profiles or dependencies were added. `[[test]]` uses the existing `test-support` feature and `required-features`, so `cargo test -p vera20k-core --lib` and default builds never select the new target; `--test ext_native_host_contract --features test-support` selects only it (plus the library dependency).

## 6. Artifacts

Under `I:\vera\artifacts\build-split-r60\`:

- `ext_native.before-r60.rs` — snapshot of the 9,997-line pre-Round-60 `ext_native.rs` used for the static coverage/diff checks.
- `ext-native-host-contract-build.log` — first build (287.2 s wall, Cargo 4m47s).
- `ext-native-host-contract-incremental.log` — uncontended test-only edit rebuild (7.5 s wall, Cargo 7.33 s).
- `ext-native-host-contract-incremental-lockcontended.log` — preserved run that waited on ui-host-r60's client build lock (309.1 s wall, Cargo 5m08s).
- `ext-native-test-support-rebuild.log` — facade edit rebuild (84.6 s wall, Cargo 1m24s).
- `ext-native-host-contract-test-run.log` — 4 passed / 0 failed integration test run with header and exit code.
- `dev-core-lib-test-rebuild-first-failed-ui-tests.log` (identical to `dev-core-lib-test-rebuild.log`) — completed attempt-1 post-split `--lib --no-run`, exit 101 from the 11 `ext_ui_mailbox` test-module E0133 errors; the measure script's `post-change.json` therefore reports `dev-core-lib-test-rebuild-after-split = measured-FAIL`, wall 361.3 s.
- `dev-core-lib-test-rebuild-second-attempt-note.txt` — timeline of attempt 2 after ui-host-r60's fix: still compiling at 10m45s when cancelled; no `Finished`, no executable, no exit code, no log written; no timing or pass claim.
- `baseline.json`, `post-change.json` — generated by `measure-build-times.ps1 -Round 60` (Record); only existing logs are reported as measured.

## 7. Caveats / follow-ups

- Full `test-engine.ps1` (and `-Full` lib suite) is the lead's final validation. When it runs, the new section adds the 4 moved tests after the pack checks; the `--lib` counts should read 4 lower than before for `ext_native::tests`, and lib + integration should total the original 47 ext_native tests. Other agents added tests during the round (e.g. ui-host-r60's `util::ext_ui_wire`/`ext_ui_mailbox` tests), so the overall suite count is not expected to equal the old 6,524+.
- **Post-split monolithic lib compile was not verified to completion here:** attempt 1 failed in ui-host-r60's new `ext_ui_mailbox` tests, and attempt 2 after their fix was cancelled while `rustc` was still running at 10m45s to free the shared lock for final validation. The lead should treat the final `test-engine.ps1`/`--lib` run as the first completed post-split monolithic build; if it surfaces any error in the remaining `ext_native.rs` `mod tests` region, that region is provably the original minus the four moved tests plus the four-line comment, so any such failure would need comparison against the other in-flight tree changes.
- First-build and facade-rebuild numbers include the core library variant with `test-support`; the integration target itself is tiny. If a future change touches a widely included core module, the normal core library rebuild cost applies as for any binary/client target, still without the `#[test]` harness.
- `ext_native.rs` is a shared hot file: this task's edits are the 7-line `test_support` declaration and the removal of the four tests/comment; ui-host-r60's production changes (UiHost callbacks/state) were present in the final measured tree and compiled successfully. The static identity check is against `ext_native.before-r60.rs` and the remaining `mod tests` region, not the production region.
- Next slice candidates: move `host_money_read_and_action_prevalidation_contract` after adding narrowly scoped safe wrappers (`safe_handle_action` with receipts, `drain_safe_commands` by frame, `HOST_PROPERTY_MONEY`, frame queue count); then split env-gated pack/runtime tests into a separate feature-gated e2e target (Round 58 `ext-perf` pattern) and pure D8 encoding helpers into an ABI helper target. Expand the facade only for tests actually moved so `test-support` library rebuilds stay small.

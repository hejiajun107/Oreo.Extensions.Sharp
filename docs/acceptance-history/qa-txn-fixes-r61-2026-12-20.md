# Round 61 — QA residual transactions / epoch (owner: qa-txn-r61)

Date: 2026-12-20. Scope: Round 58–60 QA residual item #3 from
`specs/oreo-csharp-stage-review-2026-12-19.md` §18.4 item 3 / §18.5 item 3,
`artifacts/qa-round57-r58/REPORT.md` F1 and F6, and the Round 59 boundaries in
`docs/acceptance-history/qa-f1-fixes-r59-2026-12-20.md` §2/§6.
No commits were made; no real client was launched; no full `test-engine.ps1`
or `build-and-test.ps1` run was attempted by this agent.

## 1. Result matrix

| Item | Result | Claim strength |
|---|---|---|
| Item 2 — generated `OreoExtLoadState` rollback for components + `AutoScriptHost` + OEXT | **Implemented and C#-tested** | 34/34 new checks in `artifacts/qa-txn-r61/harness.log`; existing qa-f1 94/94, qa-minor 98/98, object 305/305 rerun green |
| Item 1 — OEXT/extension state transaction when a higher-level engine snapshot check rejects | **Implemented at the snapshot admission boundary** (`load_with_resources` validates before installing any extension state; `load_state_bytes` is frame-atomic and rolls back earlier runtimes on multi-runtime failure) | `cargo check -p vera20k-core --lib --offline` PASS. Focused Rust test added (see §4 for execution status). App-level checks *after* `load_with_resources` remain a documented boundary (§3.4) |
| Item 3 — engine/scenario epoch id (M2 same-seed first-tick / Anim-Bullet / no-commit boundary) | **Not claimed fixed; design documented, heuristic unchanged** | No safe code-only heuristic found that closes same-seed live-handle collisions without risking mid-match false resets; exact engine/generator/bridge wiring recorded in §5 |

## 2. Item 2 — generated loader transaction (C#)

Files changed (owned scope only):

- `extensions/src/Oreo.Extensions.Sdk/AutoScriptHost.cs`
  - Added `CaptureState()` (`AutoScriptHost.cs:269`): serializes the complete
    auto-script host state through the existing `WriteState` trailer (version,
    Anim/Bullet/SuperWeapon `ScriptManager` attached/pending states).
  - Added `RestoreState(byte[] state)` (`AutoScriptHost.cs:284`): re-reads that
    trailer through `ReadState` (which reconciles managers and rebuilds the
    active Anim/Bullet sets) and rejects trailing bytes in the captured buffer.
    Both use only existing public `ScriptManager.WriteState/ReadState`.
- `extensions/src/Oreo.Extensions.Generators/OreoExtensionGenerator.cs`
  - `OreoExtLoadState` emitter (`:1248-1400`, Round 61 transaction at `:1263`)
    now captures, **before the first section can mutate live state**:
    1. every component's serialized state via `WriteState` into
       `componentRollback[i]`;
    2. `OreoAutoScriptHost.CaptureState()` when the pack has `[OreoScript]`
       classes;
    3. `_objectHost.CaptureSnapshot()` when the pack has
       `[OreoObjectExtension]` classes (always captured now, also for the
       no-OEXT-trailer `Clear()` branch — previously only captured when an OEXT
       section was present).
  - The section reads/validation run inside `try { ... } finally { if (!committed) restore }`.
    The finally restores OEXT snapshot, auto-host trailer and every component,
    for *any* non-success exit: returns `InvalidArgument` from a component
    state-length/trailing check, `VersionMismatch` from unknown component; OEXT
    `InvalidDataException`; exceptions thrown mid-`ReadState`; the outer
    envelope trailing-byte check; and any future validation added inside that
    block.
  - Return codes preserved: OEXT `InvalidDataException` still maps to
    `VersionMismatch` (7); generic component/auto/script read exceptions still
    reach the outer catch as `Internal` (8); outer trailing byte and inner
    component length/trailing checks return `InvalidArgument` (1). Successful
    load still returns 0.
  - Legacy accepted layouts are unchanged: a structurally complete OEX1
    envelope ending after components alone, or after components + auto trailer
    with no OEXT section, still loads with status 0 and resets the missing
    trailing sections to empty (see harness checks 7a/7b).
- `extensions/src/Oreo.Extensions.Sdk/ObjectExtension.cs`: no code change was
  needed; `CaptureSnapshot`/`RestoreSnapshot` already restore entries, pending
  sweep counters, timeline/committed/restore-pending/epoch flags. (The stale
  boundary comments in the XML docs remain accurate; this doc supersedes the
  "components/scripts not rolled back" residual.)

### 2.1 New C# harness (`artifacts/qa-txn-r61/`)

- `pack/QaTxnPack.csproj` + `pack/Pack.cs`: a real CoreCLR runtime built by the
  modified generator containing **two generated components**
  (`qa.txn.alpha`: 1 `[SaveField]`; `qa.txn.beta`: 2 `[SaveField]`s),
  **generated auto-hosted Anim and Bullet scripts** (`qa.txn.anim`,
  `qa.txn.bullet`, each with serialized state) and a generated
  `[OreoObjectExtension]` (`qa.txn.objext`). A tick drives TechnoUpdate for
  three Technos, AnimUpdate, BulletUpdate, then commits the frame and dispatches
  FrameEnd, mirroring engine order.
- `harness/QaTxnR61Tests.csproj` + `harness/Program.cs`: drives the real
  generated `OreoExtInitialize` / `OreoExtDispatch` / `OreoExtSaveState` /
  `OreoExtLoadState` entry points through `OreoManagedEntry` with a fake host
  (`Frame`, `ScenarioSeed`, `Get`, `TypeScripts`, `SubjectExists`, `Action`).
  The only test-side parser is for aiming corruptions at envelope sections
  (generated envelope layout: components `[..89]`, auto trailer `[89..215)`,
  OEXT `[215..363)`).

Run: `dotnet build artifacts\qa-txn-r61\harness\QaTxnR61Tests.csproj -c Release --no-restore`
then `dotnet artifacts\qa-txn-r61\harness\bin\Release\net10.0\QaTxnR61Tests.dll`
→ **TOTAL PASSED 34, FAILED 0** (`artifacts/qa-txn-r61/harness.log`).

Checks covered (live state compared as exact `SaveState()` bytes after every
rejection):

1. empty/tick1/tick2/tick3 states are distinct; envelope carries both
   components, serialized Anim (16B) and Bullet (8B) script instances and OEXT.
2. valid components+auto+OEXT state + one outer trailing byte → `InvalidArgument`
   and live tick3 bytes identical; repeated rejection stable.
3. candidate `state1` + trailing byte while live is tick3 → `InvalidArgument`
   and rollback restores **live tick3**, not candidate `state1`.
4. structurally complete candidate with beta's declared state length shortened
   to one scalar: alpha commits, then beta assigns its first field and throws
   on the second → `Internal` (8); alpha, partially-read beta, auto scripts and
   OEXT all restored byte-identically.
5. candidate with valid components but unsupported auto trailer version →
   rejected (`Internal`); component + auto + OEXT state restored.
6. candidate with valid components + valid Anim manager state but truncated
   Bullet script state → rejected (`Internal`); Anim manager, Bullet manager,
   active sets, components and OEXT restored.
7. valid components+auto followed by bad OEXT magic → `VersionMismatch` (7);
   every section restored.
8. prefix sweep: 361 of 363 proper prefixes rejected and non-mutating; the two
   excluded structurally complete legacy layouts (components-only `len 89`;
   components+auto without OEXT `len 215`) are asserted separately to return 0
   and reset the absent trailing sections, after which live state is reloaded
   byte-identically.
9. normal round trip: `Load(state1)` returns 0 and `SaveState()` equals
   `state1`; replaying ticks reaches byte-identical `state2`/`state3`
   (components, auto scripts and OEXT all restored).
10. rejected trailing load while a restore is already pending restores
    `state1` bytes and keeps the OEXT restore-pending timeline flag (lagging
    frame replays to byte-identical `state2`); live match then advances
    normally to byte-identical `state3`.

### 2.2 Existing harness reruns

| Harness | Result | Log |
|---|---|---|
| New Round 61 transaction harness | **34/34 PASS** | `artifacts/qa-txn-r61/harness.log` |
| Round 59 qa-f1 harness (rebuilt against new generator/SDK) | **94/94 PASS** | `artifacts/qa-txn-r61/qa-f1-r59-rerun.log` |
| Round 58 qa-minor harness (existing binary) | **98/98 PASS** | `artifacts/qa-txn-r61/qa-minor-r58-rerun.log` |
| Round 57 object-extension host harness (rebuilt against current SDK) | **305/305 PASS** | `artifacts/qa-txn-r61/objext-r57-harness-rerun.log` |

`artifacts/qa-f1-r59/csharp-tests/` and `artifacts/objext-fix-r57/csharp-host-tests/`
were rebuilt locally; no tracked SDK/generator API was removed, so their source
was not edited.

## 3. Item 1 — engine-side transaction

### 3.1 Actual load order before Round 61

`GameSnapshot::load_with_resources` (`snapshot.rs`) called
`deserialize_admitted`, which decoded/validated the snapshot, installed manager
stores, and immediately called `ext_native::load_state_bytes(&snapshot.ext_native_state)`.
Only then did `load_with_resources` call `require_player_resources()` (missing
scenario resources / resource map mismatch / missing local view). A valid OEXT
(and component/script) payload therefore committed before the higher-level
check could reject the load, leaving live runtime state replaced while the
running match continued.

### 3.2 Engine change — validate before commit (`Oreo/src/sim/snapshot.rs`)

- `load_with_resources` (`snapshot.rs:1277`) is now:
  `read_header` → `decode_admitted` (decode + `validate_admitted` + install
  manager stores, **no extension calls**) → `require_player_resources()` →
  `install_extension_state(&snapshot)` → `Ok(snapshot)`.
- `decode_admitted` (`:1316`) contains the former decode/validate body.
- `install_extension_state` (`:1333`) is the single commit point calling
  `ext_native::load_state_bytes` for non-empty extension bytes.
- `deserialize_admitted` (`:1306`) remains for the test/diagnostic
  `load_validated` path and is now `#[cfg(any(test, feature = "test-support"))]`
  (avoids a dead-code warning in production builds); it performs
  decode → install. Production callers of `load_with_resources` go through the
  new ordering. `ext-e2e` and `load_validated` still load extension state.
- Result: any rejection by `require_player_resources` occurs **before any
  runtime's `oreo_ext_load_state` is invoked**. OEXT object hosts, generated
  components and `AutoScriptHost` script state are untouched without needing a
  rollback.

### 3.3 Engine change — transactional multi-runtime `load_state_bytes` (`Oreo/src/sim/ext_native.rs:3241`)

`ext_native::load_state_bytes` now has two phases:

1. **Frame validation before any commit.** Parses every `[u64 length][bytes]`
   frame for the loaded runtimes, using checked addition, and requires the
   frames to consume the blob exactly. Truncated/oversized/concatenated engine
   blobs fail before any runtime is called.
2. **Load with pre-load capture.** For each runtime in order, captures its
   current state through its existing `oreo_ext_save_state` export, then calls
   `oreo_ext_load_state`. If runtime *k* returns non-zero, runtimes `0..k` that
   already committed are restored from their captured bytes (reverse order).
   The failing runtime *k* is not called a second time: its own generated
   loader performs the exact in-memory rollback (Round 59 OEXT snapshot +
   Round 61 components/auto transaction), which preserves timeline flags.

Boundaries of this engine helper:

- Restoring an earlier runtime re-enters its generated `OreoExtLoadState`,
  which sets the OEXT restore-pending flag. Entries/components/scripts equal
  the captured pre-load bytes, but for a multi-runtime load where an earlier
  OEXT runtime committed and a later runtime failed, the restored OEXT
  timeline is re-armed as pending rather than restoring the exact previous
  flag value. Single-runtime failures (the normal save path) never take this
  branch. Multi-runtime failure is not exercised by a real multi-pack load in
  this round's executed tests.
- A runtime whose `save_state` fails at capture time cannot be rolled back by
  the engine; this is logged and the original load status returned. A legacy
  runtime that lacks Round 59/61 loader rollback may leave its own partial
  state on a mid-load failure.
- `save_state` is called once per runtime before every `load_state_bytes` for
  transaction capture; this is a load-time-only cost (not per tick, not on
  save). If profiling later shows it matters, replace with an in-memory
  capture hook instead of removing the pre-capture.

### 3.4 Remaining boundaries (not fixed, not claimed)

1. **App-level checks after `load_with_resources`.** `Oreo/src/app/persistence/resource_load.rs`
   (`PreparedSavedGame::prepare_resources`, from `:98`) performs further work
   after `GameSnapshot::load_with_resources` succeeds: taking saved resources,
   local view/lighting/power-bar/radar decoding, `fixed_art_hash` comparison,
   `saved.terrain().validate()`, terrain-dimension checks, theater loading, etc.
   Any rejection there still occurs after extension state was installed into
   the live runtime. Closing that requires either (a) deferring
   `install_extension_state` until `PreparedSavedGame` is committed (e.g. a
   prepare/commit split in the app persistence layer returning a deferred
   extension commit closure), or (b) snapshotting live extension bytes across
   the whole prepare transaction and restoring on any error. Both touch app
   persistence code outside this task's file ownership and were not attempted.
2. **Multi-runtime rollback timeline flag / uncapturable legacy runtimes** as
   listed in §3.3.
3. **Component snapshot fidelity.** Component rollback uses the component's own
   `WriteState`→`ReadState` round trip. A component whose `[SaveField]`/
   `OnSaveState`/`OnLoadState` does not faithfully serialize all live derived
   state, or whose `OnLoadState` has side effects, inherits that limitation
   during rollback (and during normal load). All three in-repo generated
   samples used here round-trip byte-identically.
4. **No real client E2E for failed loads.** Not tested in a real
   `-SPAWN -NOAUDIO` client save/load flow; evidence is the generated CoreCLR
   runtime harness plus (see §4) focused Rust engine tests.

## 4. Rust validation status

- `cargo check -p vera20k-core --lib --offline` → `Finished dev profile
  [optimized + debuginfo] target(s) in 1m 29s`, exit 0
  (`artifacts/qa-txn-r61/cargo-check.log`). No new warnings after gating
  `deserialize_admitted`.
- Added two env-gated Rust tests in `Oreo/src/sim/ext_native.rs` `mod tests`
  (`object_extension_higher_level_rejection_is_transactional` at `:8027`,
  `..._coreclr` at `:8043`, shared body `run_object_ext_higher_level_rejection`
  at `:8056`), following the existing `object_extension_roundtrip*` pattern
  (`OREO_EXT_TEST_OBJECT_EXT` / `OREO_EXT_TEST_OBJECT_EXT_CORECLR`). The test:
  1. loads the real Pack.ObjectExt runtime, spawns three Technos, ticks 3 frames
     and saves a valid OEXT-bearing snapshot (`state3`);
  2. advances the still-running match one more tick to a distinct `state4`;
  3. calls `GameSnapshot::load_with_resources(snapshot3)`, which must reject
     with a `require_player_resources` error (`MissingScenarioResources` /
     `MapMismatch` / `MissingLocalView`);
  4. asserts `ext_native::state_bytes()` is byte-identical to `state4`, the
     live match keeps advancing (`state5 != state4`, credits advance), and a
     subsequent `GameSnapshot::load_validated(snapshot3, ...)` still installs
     `state3` exactly.
- **Execution status:** see §6 addendum (the monolithic `--lib` test binary
  rebuild was contending for the shared Cargo lock with other Round 61 work
  within this task's timebox). If the addendum reports the focused Rust tests
  were not executed, treat the Rust test as added and compile-checked only via
  the lib `cargo check`, with runtime execution pending the lead's
  `test-engine.ps1` run. `cargo check --lib` does not type-check `#[cfg(test)]`
  items; the `cargo test --no-run` build was started to cover that.

## 5. Item 3 — engine/scenario epoch assessment (not implemented)

### 5.1 Why the existing heuristic cannot be completed safely in `ObjectExtension.cs` alone

- `OreoObjectPackHost.ObserveHookFrame` only detects a new simulation when the
  host-visible frame *decreases*. During a same-seed new match's first tick the
  host `CURRENT_FRAME` still reports the previous match's last committed frame,
  so a colliding live handle looks exactly like a normal same-match update.
  `SyncEpochSeed` cannot help because the construction seed is identical by
  design.
- `HasVanishedObservedSubject` is only consulted from `PrepareSubjectHook`
  (Techno Put/Created). Extending it to Anim/Bullet entries would not help
  Anim/Bullet-only packs, whose entries are created on update hooks and never
  call `PrepareSubjectHook`. Calling a probe/reset from every Anim/Bullet
  update would be a high-frequency regression and could wrongly discard
  legitimate live state when one handle's remove/sweep is delayed.
- Resetting on the first `FrameEnd` whenever `!_hasCommittedFrame` would wipe
  legitimate tick-1 state of a fresh match (Put/Created entries created before
  or during tick 1). It cannot distinguish stale entries from fresh ones whose
  handles collide with the previous match.
- No safe minimal heuristic change was found; the heuristic is therefore
  unchanged, and the M2 residual remains open exactly as documented in the
  Round 59 F6 boundary.

### 5.2 Concrete minimal design for the next round

1. **Engine epoch source.** Add a process-wide monotonic `AtomicU64` scenario
   epoch in the engine extension layer (or in the match/session owner passed
   to it), incremented exactly once at each real match/scenario start: new
   simulation for a match, successful save-load/restart adoption, and
   scenario reset. It must not increment on pause/menu/dialog or on a failed
   load attempt.
2. **Generated runtime entry point (no `HostApi` change).** Emit an optional
   append-only export from `OreoRuntimeExports`, e.g.
   `[UnmanagedCallersOnly(EntryPoint = "oreo_ext_on_scenario_epoch")] public static int OreoExtOnScenarioEpoch(ulong epoch)`.
   Generated runtime stores `_lastScenarioEpoch`. On a value different from
   the last seen epoch it: calls a new `OreoObjectPackHost.ResetForScenario()`
   (clears all stores + `_timelineFrame/_committedFrame/_awaitingRestoredTimeline`,
   `_hasEpochSeed = false`, so the next hook re-seeds from `ScenarioSeed`), and
   `OreoAutoScriptHost.ResetState()` (clears the three managers/active sets).
   A successful `OreoExtLoadState` after the start-of-match epoch notification
   re-installs the restored OEXT/auto/component state; `_awaitingRestoredTimeline`
   continues to cover lagging restored frames. The export is optional: old
   packs simply do not resolve it, and the existing heuristic remains as the
   fallback.
3. **Engine call path.** In `ext_native.rs` add `pub fn notify_scenario_epoch(epoch: u64)`
   resolving the optional symbol in `LoadedRuntime::load` (like
   `accepts_subject`/`last_error`) and dispatching it to every loaded runtime.
   Call it from the match/scenario start and reset call sites
   (`Simulation` construction for a match, successful load adoption, scenario
   leave/restart). Those call sites are in app/match code outside this task's
   file ownership (`Oreo/src/app/...`) and require coordination with the app
   owner; Hook 2/3 (`ScenarioStart`/`ScenarioEnd`) are not currently dispatched
   by the engine extension layer and the generator does not emit handlers for
   them, so there is no existing engine->extension scenario signal to reuse
   without new wiring.
4. **CoreCLR bridge.** `ext-coreclr-bridge/src/lib.rs` hardcodes the exported
   `oreo_ext_*` set; add forwarding for `oreo_ext_on_scenario_epoch` (or a
   generic optional-export table) so CoreCLR packs receive the same epoch
   call. The managed runtime already exports it; only the bridge's C exports
   and ABI fixture need the additive entry.
5. **Tests.** C# `OreoManagedEntry` fake-host test: run match A same seed,
   call epoch export with new epoch, run match B tick 1 with colliding handles
   1..N and assert fresh values and cleared Anim/Bullet script stores; engine
   test: two `rival_arena` matches same seed in one process with ObjectExt and
   Scripts packs assert tick-1 bytes equal a fresh-process baseline; replay
   verify unchanged after a successful load (epoch called before restore).

## 6. Validation addendum (Rust test execution)

- **Focused Rust tests were NOT executed in this timebox.** The added tests
  were syntax-checked only by attempting the lib test build; the first
  `cargo test -p vera20k-core --lib --offline --no-run` attempt compiled the
  test crate for ~1.5 minutes and failed on a test-only closure typo
  (`unwrap_or_else` arity on `Option`); the typo was fixed and a second
  `cargo test --no-run` was started at 19:02 but remained queued on the shared
  Cargo build-directory lock behind ui-app-r61's `cargo build --bin vera20k`
  (which was itself recompiling `vera20k-core` for several minutes). At the
  lead's wrap instruction the queued job was cancelled to release the lock, so
  the Rust tests have **not** been compiled past that test-only typo nor run.
  Treat `object_extension_higher_level_rejection_is_transactional[_coreclr]`
  as **added, runtime-pending** for the lead's final test-engine run; the
  production changes they cover passed `cargo check -p vera20k-core --lib
  --offline` (1m29s), but `cargo check --lib` does not type-check `#[cfg(test)]`
  code. No Rust regression result is claimed.
- C# evidence is complete and unaffected by the Rust queue: 34/34 new harness,
  94/94 qa-f1, 98/98 qa-minor, 305/305 object harness (§2.2).
- Shared-file hunks owned by qa-txn-r61, frozen at wrap:
  - `Oreo/src/sim/ext_native.rs`: `load_state_bytes` production transaction
    (`:3241` region); `mod tests` additions at `:8027-8110` region immediately
    after `object_extension_roundtrip_coreclr` (fastloop-r61's moved
    `host_money_read_and_action_prevalidation_contract` and module comment are
    untouched and coexist).
  - `Oreo/src/sim/snapshot.rs`: `load_with_resources` (`:1277`),
    `deserialize_admitted` cfg + split, `decode_admitted` (`:1316`),
    `install_extension_state` (`:1333`).
  - `extensions/src/Oreo.Extensions.Generators/OreoExtensionGenerator.cs`:
    generated `OreoExtLoadState` transaction (`:1248` onward).
  - `extensions/src/Oreo.Extensions.Sdk/AutoScriptHost.cs`: `CaptureState`
    (`:269`) / `RestoreState` (`:284`) + `using System.Text`.
  - New untracked artifacts: `artifacts/qa-txn-r61/**`; new doc: this file.
    ui-app-r61 confirmed by message it did not touch `ext_native.rs` or
    `snapshot.rs`, so no conflicting hunks exist there.

# Round 57 — QA fixes for `OreoObjectExtension`: M2 cross-match state reuse and M4 OEXT load atomicity/classification

Date: 2026-12-20 (Asia/Shanghai)
Scope: `extensions/src/Oreo.Extensions.Sdk/ObjectExtension.cs` (only production file), `Oreo/src/sim/ext_native.rs` tests (existing object-extension contract only), new ignored harness under `artifacts/objext-fix-r57/csharp-host-tests/`. No generator, ABI, schema, Component/TypedApi, Rust production code, or script changes. No commits.
Detailed report: `artifacts/objext-fix-r57/REPORT.md`.

## 1. Result

Both Major findings raised by independent QA (`artifacts/qa-r55-r56/REPORT.md` §M2 and §M4) are fixed inside `OreoObjectPackHost` and verified on real NativeAOT and CoreCLR extension runtimes plus a standalone host harness. The Round 55 first-match OEXT byte baseline is unchanged (SHA-256 `5514A5D3…12A95`, 538 bytes), so the fix is additive for existing saves/first runs.

## 2. M2 — cross-simulation state reuse

`OreoObjectPackHost` (static per pack, never shut down by the engine) now tracks an epoch/timeline and discards stale entries when any independent signal shows a new simulation:

- scenario seed change (`TryGetScenarioSeed`, existing Round 47 callback);
- at Put/Created, a previously observed-live Techno entry (`LastType`/`LastOwner` recorded) whose handle no longer exists in the world (`TrySubjectExists`) — catches same-seed new matches before the first Put reuses a colliding handle;
- a hook frame lower than the timeline high-water mark;
- a `FrameEnd` committed tick `<=` the last committed tick (committed ticks strictly increase inside one simulation).

A successful `ReadState` sets a restore-pending mode: the first hooks of the restored simulation adopt the lagging host frame and the first restored `FrameEnd` re-baselines without clearing, so within-match save/load/replay is preserved (including a native player-load seed reset, which is re-adopted without discarding restored entries). `Clear()` resets stores/timeline/awaiting/seed. In-match re-Put after limbo keeps the instance and counters.

Known boundary: a new simulation with the same seed as the immediately preceding match whose first Put collides only with entries that all still exist in the new world (e.g. a previous single live handle 1 reused as the new match's first handle 1) is indistinguishable from an in-match re-Put until the first `FrameEnd`; tick 1 may run before the rollback clears. The same applies if a restored snapshot is abandoned without any committed frame and such a new match starts immediately. Multi-object matches, different-seed matches, and restores followed by restoring-match frames are handled. A fully general epoch would require an engine/generator-supplied epoch id (not added; host-only fix requested).

## 3. M4 — atomic load and malformed-state classification

- `ReadState` now parses every type block into staging storage first (`ParseState`), validates the whole OEXT section (header magic/version/type count, unknown/duplicate type, exact version/schema, bounded entry count, handle 0, duplicate handles, `LastType`/`LastOwner` reference shapes, data lengths vs remaining bytes, generated `ReadFields`, exact trailing-byte check), and only then commits (`CommitState`) into the live stores. Any failure leaves all live entries byte-identical — including when earlier blocks were valid and a later block fails.
- Low-level reader exceptions (`EndOfStreamException`, `IOException`, `FormatException`, `OverflowException`, `ArgumentException` incl. decoder fallback, `ArithmeticException`, `NotSupportedException`, `InvalidCastException`, `IndexOutOfRangeException`) are wrapped as `InvalidDataException`; the existing generated `catch (InvalidDataException)` returns `OreoStatus.VersionMismatch` (7) instead of `Internal` (8).
- Header type ids/versions are read by a bounded 7-bit/UTF-8 reader that checks declared lengths against remaining bytes before allocating and rejects malformed prefixes, absurd lengths and invalid UTF-8.
- Observed identity: Techno `LastType == 0` or `(1<<48)|(kind 0)|u32 id`; `LastOwner == 0` or `(1<<47)|16-bit index`; Anim/Bullet entries must carry zero baselines.
- Inherited/unchanged limits: OEXT section end is not knowable inside `ReadState` (the generated loader's trailing-envelope check still runs after commit); seekable stream required; no schema migration (M6 remains open). `snapshot.rs` still loads extension state during deserialize before a candidate snapshot is published, so a *valid* OEXT from a snapshot later rejected by a higher-level restore check is not rolled back by the host (engine-side transaction, outside host-only scope).

## 4. Evidence

| Validation | Result | Log |
|---|---|---|
| SDK build (`Oreo.Extensions.Sdk.csproj -c Release`) | success, 0 warnings / 0 errors; DLL sha256 `84DB9445…E8F2` | terminal |
| `Pack.CoreClr.ObjectExt` Release build | success; DLL sha256 `FF423253…6684` | terminal |
| `Pack.ObjectExt` Release win-x64 NativeAOT publish | success; DLL sha256 `F8FF33AB…B3DD`, 1,317,888 bytes | `artifacts/objext-fix-r57/publish-native.log` |
| C# host harness (real built SDK): M4 matrix + M2 simulated-engine trace | **305 passed / 0 failed** (273 M4 + 32 M2) | `artifacts/objext-fix-r57/csharp-host-tests.log` |
| Rust `cargo test -p vera20k-core --lib --no-run` | exit 0, 4m29s | `artifacts/objext-fix-r57/cargo-test-build.log` |
| NativeAOT `object_extension_roundtrip` | **ok: 1 passed, 0 failed**, 0.93s; wrote 538-byte `state-native.bin` sha256 `5514A5D3…12A95` (equals Round 55 baseline) | `artifacts/objext-fix-r57/focused-native.log`, `state-native.bin` |
| CoreCLR `object_extension_roundtrip_coreclr` | **ok: 1 passed, 0 failed**, 0.95s; OEXT bytes equal NativeAOT baseline | `artifacts/objext-fix-r57/focused-coreclr.log` |

Test additions (inside the existing env-gated contract, so no new `#[test]` functions and no test-count change):

- Match 2 (new seed, process frame still 10, handles 1..3 collide): fresh `(0,0,"put")` / zero Audits/Count at spawn with only handles 1..3 (no stale handle 4), fresh credit deltas 3/57/3 (+111 tick 4, +30 tick 5), tick-3 OEXT bytes equal match 1's fresh tick-3 bytes, tick-4 snapshot restores byte-identically and replays tick 5 byte-identically.
- Match 3 (same seed as match 2): fresh at spawn/ticks via vanished-entry + rollback evidence; same fresh tick-3 bytes.
- M4 through the real `load_state_bytes` → generated `oreo_ext_load_state`: corrupted embedded OEXT in a serialized snapshot makes `GameSnapshot::load_validated` fail with `InvalidNativeExtensionState` reporting status 7 and leaves the live store byte-identical; every strict prefix of the live OEXT payload (13..len−1) returns 7 and leaves live bytes unchanged; valid synthetic state accepted and round-trips byte-identically; malformed header/type/entry/string/reference cases (bad magic, version 2, counts, truncations, unknown/duplicate type, version/schema mismatch, negative/absurd entry counts and data lengths, handle 0, duplicate handle, truncated/trailing generated fields, malformed/absurd/negative string lengths, invalid UTF-8, invalid/overflow `LastType`/`LastOwner`) return 7 with live bytes unchanged; the third simulation then continues tick 4 normally (+111 credits).

Caveats: `test-engine.ps1 -Full` was not run by this agent (`typed-ini-r57` launched it at ~12:17 after its focused CoreCLR/typed-INI test passed). The only edit after the focused runs was deletion of the unused helper `object_ext_current_payload` (dead-code warning cleanup, no behavior change); `typed-ini-r57`'s CoreCLR cargo run rebuilt the shared test binary against the final `ext_native.rs` in 1m41s with no unused-helper warning and its test passed (`artifacts/typed-ini-r57/typed-ini-coreclr-test.log`). The two object-extension focused tests were not rerun on that final binary by this agent to avoid contending with the shared full run; behavior is unchanged by deleting dead test-helper code. The worktree also contains concurrent Round-57 changes by other agents, including typed-ini tests in the same Rust file.

## 5. Remaining

- **m1** (`TrySubjectExists` treating positive host statuses 2/7 as alive): **skipped/open** — lives in `Component.cs` (owned by `typed-ini-r57`), untouched to avoid conflict.
- m2–m8, M1, M3: out of this task's scope/owned by lead/other agents.
- Round 55 historical report/doc wording left untouched; this document records the corrected M2/M4 state.

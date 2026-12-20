# Round 58 P1 — QA minor correctness fixes (m1, m7, m2)

Date: 2026-12-20 (Asia/Shanghai). Agent: `qa-minor-r58`.
Input: `artifacts/qa-r55-r56/REPORT.md` §4 m1, m7, m2 (m3 optional). Worktree base: root `6ea660c`, Oreo `8b3c44e` plus concurrent Round 58 work by `build-opt-r58` (`Oreo/src/sim/ext_native.rs`, `Oreo/src/Cargo.toml`, new `ext-perf` files) and `client-ext-e2e-r58` (new root scripts/artifacts). No commits were made.

## 0. Result

| Finding | Status | Changed files |
|---|---|---|
| m1 `TrySubjectExists` positive error statuses misread as alive | **Fixed + tested** | `extensions/src/Oreo.Extensions.Sdk/Component.cs`, `extensions/src/Oreo.Extensions.Sdk/ObjectExtension.cs` |
| m7 `Ext<T>` / `Techno.Ext<T>()` category/handle validation | **Fixed + tested** | `extensions/src/Oreo.Extensions.Sdk/ObjectExtension.cs`, `extensions/src/Oreo.Extensions.Sdk/TypedApi.cs` |
| m2 case-variant INI override keeps first spelling | **Fixed + tested** | `Oreo/src/rules/extension_ini.rs`, `Oreo/src/rules/ruleset/extension_ini_tests.rs` |
| m3 unfiltered raw retention memory/design | **Not changed** (optional, skipped; no behavior/filter change) | — |

Out of scope and still open: M4/M2/round-57 items already handled by others, m5 projectile canonical-name hazard, m6 schema migration, m8 port-assets, stale `Oreo/src/rules/art_data.rs:1893` comment (see §4).

## 1. m1 — `SubjectExists` status mapping and stale-state cleanup

### 1.1 Host contract (unchanged, read from `Oreo/src/sim/ext_native.rs:1546-1566`)

`SubjectExists(kind, subject)` returns `1` alive, `0` gone, `2` without a world, `7` over-deep/refused, negative for other errors. `kind` is `0` Techno entity, `1` Anim, `2` Projectile/Bullet.

### 1.2 SDK mapping (`Component.cs`)

Added internal `enum SubjectExistsProbe { NoCallback, Error, Alive, Gone, NoWorld, Refused }` and `ExtensionContext.ProbeSubjectExists(kind, subject)`:

| Host result | Probe | `TrySubjectExists` return | `exists` |
|---|---|---|---|
| `1` | `Alive` | `true` | `true` |
| `0` | `Gone` | `true` | `false` |
| `2` no world | `NoWorld` | `false` | `false` |
| `7` refused | `Refused` | `false` | `false` |
| negative / unknown | `Error` | `false` | `false` |
| no host / null callback | `NoCallback` | `false` | `false` |

`TrySubjectExists` now returns `true` only for a definitive per-subject answer (1 or 0). Positive error statuses 2/7 are never reported as alive. Callers that need to distinguish "gone" from "cannot confirm" use `ProbeSubjectExists` directly.

### 1.3 Cleanup policy (`ObjectExtension.cs`, `ObjectExtensionStore`)

The chosen policy is **bounded retry for transient refusals, conservative removal for definitive absence and for persistent refusal**:

- **`OnObjectDestroyed` (hook 5):** keep this category's entry only when the probe is `Alive` (the handle still names a live subject of this category, e.g. a cross-kind handle collision). `Gone`, `NoWorld`, `Refused`, `Error`, and `NoCallback` all invoke the destroyed callback (`OnTechnoDestroyed` / `OnAnimRemove` / `OnBulletRemove`) and remove the entry. Hook 5 names a specific destroyed subject, so unconfirmed existence is not a reason to keep state.
- **`OnFrameEnd` sweep:**
  - `Alive` → keep and reset the unconfirmed counter.
  - `Gone` (0) → remove immediately via the destroyed callback.
  - `NoWorld` (2) → remove immediately: with no world installed no stored subject can be alive. This fixes the "no world" stale-forever case in the report.
  - `Refused` (7) or `Error` (negative/unknown from a host that *has* the callback) → retry on the next FrameEnd, but tolerate at most `MaxUnconfirmedSweeps = 3` consecutive unconfirmed sweeps per handle. The 3rd consecutive unconfirmed sweep removes the entry via the destroyed callback. A definitive `Alive` answer, any subject hook (Created/Put/Update/LateUpdate/Detonate), or a fresh state commit/clear resets the counter, so a one-off over-deep refusal does not discard live state and transient refusals do not accumulate across recovery.
  - `NoCallback` (legacy host without `SubjectExists`) → keep, preserving the Round 55 compatibility behavior; such a host cannot supply information at all.
- **`HasVanishedObservedSubject` (Put/Created epoch check):** `Gone` and `NoWorld` count as vanished previous-match evidence; `Refused`/`Error`/`NoCallback` do not (a refusal must not be mistaken for a new match).
- **Existing entries remain readable from cleanup callbacks:** `ctx.Ext<T>(handle)` / `Techno.Ext<T>()` return an instance already present in `T`'s own category store before probing liveness, so `OnTechnoDestroyed`/`OnAnimRemove` callbacks that run while the subject is already gone but before removal can still read their state (validated in the C# harness). This never creates an entry and never crosses categories.

Removed/cleared entries, `CommitState`, and `Clear` also clear the per-handle unconfirmed counters.

### 1.4 Tests added

`artifacts/qa-minor-r58/csharp-tests/Program.cs` (new console test project referencing the SDK; fake Host API with controllable `SubjectExists` status per kind/handle). m1 cases:

- status 0 at FrameEnd removes entry, calls `OnTechnoDestroyed` once; status 1 keeps state.
- status 2 (no world) at FrameEnd removes on the first sweep (old code kept it as alive).
- status 7 (refused) at FrameEnd: kept after sweeps 1 and 2, removed on sweep 3, destroyed callback once; a later Put of the reused handle starts fresh defaults.
- negative status (-5): retried twice, removed on sweep 3.
- refusal counter resets after an `Alive` probe and after a subject hook (re-Put), then three fresh consecutive refusals remove the entry; state preserved until then.
- `OnObjectDestroyed`: status 2 removes, status 7 removes, status 1 keeps (collision guard).
- `OnTechnoDestroyed` callback can read self and still-present sibling category instances through `ctx.Ext<T>(Handle)`; Anim FrameEnd removal callback can read its existing `AnimExt` instance.
- legacy host with `SubjectExists = null`: `ctx.Ext` allowed by category/shape, six FrameEnd sweeps keep state.
- `ctx.Ext` with status 2/7/negative throws and creates no orphan (also covered under m7).

## 2. m7 — `Ext<T>` / `Techno.Ext<T>()` category and handle validation

### 2.1 Handle shape

Engine Techno, Anim and Bullet stable handles all come from the same monotonic `StableIdCursor` starting at 1 and are plain untagged integers. Engine references use disjoint tag bits: house references bit 47, type references bit 48, the synthetic AutoScript SuperWeapon handle bit 63. `OreoObjectPackHost` therefore validates every `Ext<T>` handle as **non-zero and below `1UL << 47`**; handle 0, type references, house references, synthetic SuperWeapon handles and `ulong.MaxValue` throw `ArgumentOutOfRangeException` before any store is touched.

### 2.2 Category and live-subject rules

| Call | Checks | Exceptions |
|---|---|---|
| `OreoObjectPackHost.Ext<T>(handle)` (host-only overload) | handle shape; `T` registered. Store is chosen by `T`'s own registration category. Cannot probe liveness (no context). | `ArgumentOutOfRangeException` for bad shape; `InvalidOperationException` for unregistered `T`. |
| `ExtensionContext.Ext<T>(handle)` (`ctx.Ext<T>`) | handle shape; `T` registered; when the entry already exists in `T`'s store returns it (cleanup-callback case); otherwise `SubjectExists(kind(T), handle)` must be `Alive` or the host must be a legacy `NoCallback` host. `kind` is derived from `T`'s registered category (Techno=0, Anim=1, Bullet=2), never from the caller. | `ArgumentOutOfRangeException` bad shape; `InvalidOperationException` unregistered `T`; `ArgumentException` (`ParamName = handle`) when the host says the handle is not live in `T`'s category (`Gone`); `InvalidOperationException` when the host cannot confirm (`NoWorld`/`Refused`/`Error`). Never creates an orphan entry. |
| `Techno.Ext<T>()` | `T` must be registered for `ObjectCategory.Techno`; then the same live checks as `ctx.Ext<T>(Subject)`. | `InvalidOperationException` for an Anim/Bullet-owned `T` (or unregistered `T`, or unavailable object host); `ArgumentException` for a dead/foreign `Subject`; `ArgumentOutOfRangeException` bad shape. Wrong-category rejection happens before any lookup/creation in the other category's store. |

Consequences matching QA m7:

- `ctx.Ext<AnimExt>(technoOnlyHandle)` → `ArgumentException`, Anim store still empty (no orphan created for a dead/foreign Anim handle).
- `Techno.Ext<AnimExt>()` / `Techno.Ext<BulletExt>()` → `InvalidOperationException` even when an Anim/Bullet with the same numeric handle is alive; the Anim/Bullet instance and store are untouched.
- When handle `1` is simultaneously live as Techno, Anim and Bullet, `ctx.Ext<UnitCounterExt>(1)`, `ctx.Ext<AnimExt>(1)` and `ctx.Ext<BulletExt>(1)` each return the instance from their own category store; `ctx.Techno(1).Ext<UnitCounterExt>()` returns the same Techno instance as `ctx.Ext<UnitCounterExt>(1)`.
- Dead handle with no existing entry → `ArgumentException`, no entry in any store. Host returning status 2/7/negative → `InvalidOperationException`, no entry.
- Legacy host without `SubjectExists` → category + shape checks only (live kind cannot be probed); `Techno.Ext<AnimExt>()` is still rejected by category.

### 2.3 Tests added

`artifacts/qa-minor-r58/csharp-tests/Program.cs` m7 cases: bad-shape matrix for host `Ext`/`ctx.Ext` across all three categories with zero orphans; unregistered type via all three entry points; host-only Techno/Anim/Bullet stores stay separate at colliding handle 1; cross-category `ctx.Ext` rejection; three-kind collision at handle 1 with update hooks and `BulletDetonate` dispatching only to their own stores; `Techno.Ext` wrong-category rejection with live Anim/Bullet at the same handle and stores untouched; dead and foreign-kind handles; status 2/7/-5 cannot confirm; legacy host behavior; destroy-callback read of existing instances.

## 3. m2 — Case-variant INI overrides: final value is the last stored occurrence

### 3.1 Engine behavior inspected

- `IniSection` stores exact-case keys (`entries: HashMap<String, String>`) in first-insertion `key_order`; `keys()` walks that order. Native INI keys are exact-case, so `AuraRange=` and `aurarange=` are two native entries.
- The processed rules projection (`IniFile::merge_rules_projection` → `overlay_rules_pass` → `set_projected`) overlays each pass in layer order: a later layer reusing an existing exact spelling replaces the value in place; a later layer using a new casing appends that exact key after the base layer's keys. `RuleSet` retention walks the final merged section in that stored order.
- ART raw entries (`art_data.rs:1895-1900`) are collected in `section.keys()` order as well.
- `$Inherits` (`ini_directives.rs:735-754`) copies only parent keys that the child does not author under the same exact spelling, and appends copies after the child's own keys.

### 3.2 Fix

`extension_ini::retain_entry` now does `store.insert((category, type_name_hash, lowercased_key), value)` instead of `or_insert`: **the last exact spelling encountered in the final section's stored key order supplies the value for every lookup casing**. `retain_section_entries` / `retain_raw_entries` docs updated; the module-level canonicalization section documents the policy and each merge path.

Resulting deterministic semantics:

- Base rules `AuraRange=5`, later Lang/GameMode/Scenario layer `aurarange=7` / `AURARANGE=8` / `AuRaRaNgE=9` → every lookup spelling returns `9`; one lowercase store entry `("aurarange", "9")`.
- Within one section, `AuraRange=5` then `AURARANGE=9` → `9`; reversing the order → `5`.
- `$Include`: included document is read after the root; a differently cased key in the include is the final value.
- ART Anim metadata: later case-variant spelling in the section wins; reversing the order reverses the winner. Category-1 fold into `simulation_config_hash` remains disabled (Round 57), so stock config hashes are unaffected; existing identity test passes unchanged.
- `$Inherits`: parent-only key is replicated and visible under all casings; a child override using the parent's exact spelling suppresses the parent copy and wins. **Limitation:** a child that authors only a *different casing* than the parent leaves both exact keys in the merged section; the inherited parent key is appended after the child keys, so under the last-stored-occurrence policy the inherited spelling supplies the case-insensitive value. This is inherent to deriving a case-insensitive value from the final exact-case section alone (the retained section carries no per-key layer timestamp or inherited marker, and native `$Inherits` only suppresses exact-spelling matches). A child override that must win should use the parent's spelling. This is covered by an explicit test asserting the expanded key order and the resulting value, so the behavior is pinned and documented rather than accidental.

The existing test `extension_key_lookup_is_ascii_case_insensitive_with_first_spelling_winning` encoded the old first-spelling behavior; it was replaced by `extension_key_lookup_is_ascii_case_insensitive_with_last_spelling_winning` (same checks for ASCII case-insensitive lookup and one value per lowercase key, new expected winner). The other seven original tests are unchanged. New tests: `case_variant_layer_overrides_follow_final_merged_value`, `case_variant_overrides_across_inherits_include_and_final_processed_ini`. Total `extension_ini_tests`: 8 → 10.

### 3.3 Validation

All commands run in this worktree on 2026-12-20 (Asia/Shanghai) against the uncommitted Round 58 worktree state; logs are under `artifacts/qa-minor-r58/`.

Rust (`Oreo/`, focused rules tests; compile waited on the concurrent `build-opt-r58` cargo job, then finished in 11m15s):

```powershell
cargo test -p vera20k-core --lib --offline --features test-focus,tests-rules-o-z extension_ini_tests -- --test-threads=1
```

Result: **10 passed; 0 failed; 0 ignored; 825 filtered out** (`EXIT=0`). Log: `artifacts/qa-minor-r58/cargo-extension-ini-tests.log`. All 8 original tests are present (one renamed/re-expected for the corrected first→last spelling policy) plus the 2 new case-variant tests. The existing identity test `extension_metadata_enters_rules_and_save_identity` (including the Round 57 stock-`simulation_config_hash` assertions) passes unchanged.

C# new m1/m7 harness (`artifacts/qa-minor-r58/csharp-tests/`, references the SDK project; a fresh `net10.0` console using the same explicit `IOreoObjectExtensionState` shape as the Round 57 harness):

```powershell
dotnet run --project artifacts\qa-minor-r58\csharp-tests\QaMinorR58Tests.csproj -c Release
```

Result: **TOTAL PASSED 98, FAILED 0** (`EXIT=0`). Log: `artifacts/qa-minor-r58/csharp-tests.log`.

C# existing Round 57 harness rerun unchanged against the updated SDK (M4 malformed-state matrix + M2 simulated-engine epoch/hook trace, whose extension callbacks call `ctx.Ext<UnitCounterExt>(Handle)` and `ctx.Techno(Handle).Ext<UnitCounterExt>()`):

```powershell
dotnet run --project artifacts\objext-fix-r57\csharp-host-tests\ObjExtHostTests.csproj -c Release
```

Result: **PASSED 273, FAILED 0** (M4) + **PASSED 32, FAILED 0** (M2) = **TOTAL PASSED 305, FAILED 0** (`EXIT=0`). Log: `artifacts/qa-minor-r58/r57-harness-rerun.log`.

SDK/sample builds (final SDK state, `EXIT=0` for every step; only pre-existing generator RS2008 analyzer-release-tracking warnings, 0 errors):

```powershell
dotnet build   extensions\samples\ObjectExtDemo\ObjectExtDemo.csproj -c Release --nologo
dotnet build   extensions\samples\TypedIniDemo\TypedIniDemo.csproj -c Release --nologo
dotnet build   extensions\samples\Pack.CoreClr.ObjectExt\Pack.CoreClr.ObjectExt.csproj -c Release --nologo
dotnet publish extensions\samples\Pack.ObjectExt\Pack.ObjectExt.csproj -c Release -r win-x64 --nologo
dotnet publish extensions\samples\Pack.TypedIni\Pack.TypedIni.csproj -c Release -r win-x64 --nologo
dotnet build   extensions\samples\Pack.CoreClr.TypedIni\Pack.CoreClr.TypedIni.csproj -c Release --nologo
```

Log: `artifacts/qa-minor-r58/dotnet-samples-build.log`. Not run here: full `test-engine.ps1` / `build-and-test.ps1` (lead runs the full engine suite; real-frame Rust object-extension tests involving `ext_native.rs` were intentionally not started because `build-opt-r58` owns that file and the full test-engine is out of scope).

## 4. m3 — intentionally not changed; residual notes

- **m3** (unfiltered raw retention memory/entry counts): not changed. It is optional in the Round 58 P1 brief; adding a manifest/schema filter would change public behavior and risk the identity work, and no retail rules/ART fixture was available in the sparse worktree for a meaningful measurement. Recommendation remains an opt-in/declared-key filter plus a retail memory benchmark in a later round.
- **m4** (raw-text copy via `keys()` + `peek_value()` vs pinned `raw_entries` guard) and **m5** (projectile canonical-name mismatch) are outside this task's write scope and remain open from the QA report.
- **Stale comments/docs outside write scope:** `Oreo/src/rules/art_data.rs:1893-1894` still says "Keys stay in first-insertion order so the first spelling of a key wins once the RuleSet lowercases keys"; that sentence is now wrong and should be updated by the owner of that file to say the later stored spelling wins. `DEVIATIONS.md` also still describes "ASCII case-insensitive key first spelling". `m3` note there remains accurate.
- **`AutoScriptHost.Sweep`** (`extensions/src/Oreo.Extensions.Sdk/AutoScriptHost.cs:127-147`) was not edited (outside the assigned write scope). It keeps a script when `TrySubjectExists` returns `false`; after the m1 mapping change status 2/7 return `false` (previously `true` with `exists=true`), so its behavior is unchanged: it keeps scripts on `NoWorld`/`Refused`/negative/`NoCallback` rather than detaching. To get the same "remove on 2, bounded retry on 7" policy there, it should be migrated to `ProbeSubjectExists` in a follow-up.
- **m7 remaining scope:** live-subject validation was exercised at host level through the fake Host API (host-level Anim/Bullet store hooks and callbacks), not in a real-frame engine run; real-frame Techno integration remains covered by the existing R55/R57 engine tests and the Round 57 C# harness rerun. `OreoObjectPackHost.Ext<T>(handle)` called directly (without an `ExtensionContext`) can only validate category and handle shape, not liveness; `ctx.Ext<T>` and `Techno.Ext<T>` are the validated user-facing paths.
- **m6 schema migration / m8 port-assets** are untouched and remain open.

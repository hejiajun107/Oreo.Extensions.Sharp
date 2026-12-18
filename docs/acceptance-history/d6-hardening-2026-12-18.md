# D6 hardening evidence — extension loader error fallback, hash coverage, probe behavior

Task: `task-5` (D6: harden extension loader error fallback and verification), 2026-12-18.
Scope touched: `ext-native/**`, `ext-coreclr-bridge/**`, `artifacts/d6-hardening/**` only.
`Oreo/**`, generator, samples, SDK, build/test scripts and docs were **not** edited.

## 1. Changed files

| File | SHA-256 | Change |
|---|---|---|
| `ext-native/src/lib.rs` | `cdb47cc6f6aba5fb5d3fb21c63dea5fbbd4b428d271fa29f25212a85ae70912a` | `LoadedRuntime::load` validates the `oreo_ext_describe()` pointer **before** any deref, validates ABI/backend/string/component pointers and a component-count bound, surfaces optional `oreo_ext_last_error()`, caches the validated descriptor so `descriptor()` cannot deref a later NULL; synthetic descriptor unit tests + module docs. |
| `ext-native/src/bin/ext_probe.rs` | `be0522bac0bb70b436143b97f028f3b746e677b7a3f23d327c870ca6f007b25e` | Keeps d11-agent's D11 chain-probe helpers/block intact. Adds CoreCLR `hashes` coverage + legacy `sha256` rejection, `load failed: ...` instead of `.expect` panic, `--mods-dir` skip-bad-manifest fail-open like engine, header docs for discovery/hash semantics, 6 parser/runner unit tests. |
| `ext-native/tests/loader_fixtures.rs` (new) | `7e6a03b5b0f9c393185212a4ea40d32fbeb2e9890ac5a9bc4a877278d8d6ad5c` | Builds tiny fake `cdylib` runtimes with `rustc` and loads them through the public `LoadedRuntime::load`: NULL describe, NULL runtime_id, `oreo_ext_last_error` bridge-failure sentinel, and a healthy runtime. |
| `ext-coreclr-bridge/src/lib.rs` | `a7c24f3499eba0e42c0fa3893a4bc25d5029d5025099011c1b43a12f293e9ffd` | `oreo_ext_describe()` never returns NULL: on any load failure returns a stable static ABI-0 sentinel descriptor with static non-null strings and `component_count=0`. New additive export `oreo_ext_last_error() -> *const c_char` (never NULL; empty if no error). Validates managed pack descriptors/exports and closes the CoreCLR runtime on error paths. 4 new tests (failure env cases use a process-global env mutex + restore guard). |
| `artifacts/d6-hardening/Oreo-ext_native-D6.patch` (new) | `bbd5cfed6c7a38bd950a74893e6c07b24acd479749de55508942b973a8ef5c3d` | Equivalent engine-side sync patch for `Oreo/src/sim/ext_native.rs`, generated against current Oreo working copy (SHA-256 `79b6f818d9ebe727dab698176c80c8df93f5bde048eaf0e886fa7455ff912ed1`, which includes d11-agent's uncommitted +246 lines). `git -C I:\vera\Oreo apply --check` → exit 0. Not applied/compiled here by design. |

`ext-native/src/bin/ext_probe.rs` is now un-ignored by `.gitignore` (`!ext-native/src/bin/ext_probe.rs`), but still untracked in `git status`; `ext-native/tests/` is also untracked. Lead needs `git add` (not done: task says no git add/commit).

## 2. Failure fallback contract

Old behaviour: failed CoreCLR bridge load → `oreo_ext_describe()` NULL → `&*describe()` in engine/probe loader → access violation risk.

New behaviour, three layers:

1. **Bridge (`ext-coreclr-bridge`)** — `oreo_ext_describe()` returns `&EMPTY_DESCRIPTOR` (static) whenever `with_bridge` falls back or a managed pack's `describe` returns NULL. Sentinel: `abi_major=0` (incompatible with every engine ABI), `abi_minor=0`, `backend_kind=0`, `component_count=0`, `capabilities=0`; `runtime_id`/`runtime_version` point to static NUL-terminated bytes (`"oreo.coreclr.bridge"`, `"failed"`). Even an old loader that skips version checks cannot hit a NULL string pointer; an old loader that checks `abi_major != 1` rejects cleanly as ABI mismatch instead of crashing.
2. **Bridge diagnostic** — additive export `oreo_ext_last_error()`. `ensure_bridge` records the root cause once in `OnceLock<CString>` and returns a process-lifetime pointer; empty string when no error. All plumbed failures (missing/empty/unset `OREO_CORECLR_PACK`, missing pack, missing/invalid runtimeconfig, missing/invalid hostfxr, failed `hostfxr_*` calls, missing managed export, null/invalid pack descriptor, aggregate describe failure) return `Err` → recorded, not panic. Forwarding exports still return status `2` when no bridge; `oreo_ext_accepts_subject` still returns `1`.
3. **Loader (`ext-native` and the Oreo sync patch)** — calls `describe()`, then first queries optional `oreo_ext_last_error()`; non-empty message → `Err("runtime <path> failed to load: <message>")`. Otherwise `validate_descriptor(raw)` rejects NULL (`"oreo_ext_describe returned NULL (runtime failed to initialize)"`) before any deref, then checks ABI major/minor, `backend_kind <= 2`, non-null `runtime_id`/`runtime_version`, `component_count <= 65536`, non-null `components` when count > 0, and non-null `id`/`version` for each component. `Ok` caches the validated pointer; `descriptor()` never re-enters `describe()`. Engine `load_state` already logs `Err` and `continue`s; `ext_probe` now prints `load failed: ...`, returns `false`, exits 1 (no `.expect` panic).

Compatibility verified:
- old bridge DLL + new loader: bad env → `Err` containing `oreo_ext_describe returned NULL`, exit 1, no crash (`e2e-old-bridge-missing-pack.txt`).
- old bridge DLL healthy + new ext_probe: existing multipack/bench sample probes still `ALL PROBES PASSED` (`regression-*.txt`).
- new bridge + old loader: reasoned only (sentinel is non-null, static, ABI-0); no old extension-enabled Oreo.exe exists to run.

## 3. Manifest hash coverage contract

Existing manifests (checked: 8 sample `manifest*.json`, `artifacts/dist/*`, `artifacts/Mods`) use either no hash or a NativeAOT `runtime.sha256`; no CoreCLR manifest uses `sha256`. So additive CoreCLR coverage without breaking existing manifests:

- **NativeAOT entries**: `sha256` unchanged (covers `path`), now format-validated as exactly 64 hex chars and normalized lowercase. `"hashes"` on a nativeaot entry is rejected (`only supported for coreclr`).
- **CoreCLR entries**:
  - Non-empty `sha256` is **rejected** as ambiguous/legacy: `"coreclr runtime entry must not use a single 'sha256' (it only covered the first pack); declare 'hashes' covering the bridge and every pack instead"` (exit 2 in probe; manifest error in engine → mod skipped/fallthrough).
  - Optional new `hashes` object maps **manifest-relative path string → 64-hex SHA-256** (keys resolved with `resolve_manifest_path`; case-insensitive hex normalized lowercase). Example:

    ```json
    "runtimes": { "coreclr": {
      "kind": "coreclr",
      "bridge": "bridge/oreo_coreclr_bridge.dll",
      "packs": ["packs/damage/OreoPack.CoreClr.Damage.dll",
                 "packs/projectile/OreoPack.CoreClr.Projectile.dll"],
      "hashes": {
        "bridge/oreo_coreclr_bridge.dll": "<64 hex>",
        "packs/damage/OreoPack.CoreClr.Damage.dll": "<64 hex>",
        "packs/projectile/OreoPack.CoreClr.Projectile.dll": "<64 hex>"
      }
    }}
    ```
  - All-or-nothing: if `hashes` is non-empty it must contain an entry for the bridge **and every pack**; missing → `manifest hashes incomplete: missing sha256 for bridge|pack <path> ...`. Extra/unknown keys → `does not match the bridge or any declared pack`. Duplicate spellings resolving to the same path → duplicate error. Escaping keys → `manifest hashes entry ... is invalid: ... escapes its directory`. Malformed digest → `manifest hashes ... 64 hexadecimal characters`.
  - Verification order: bridge first, then packs in declaration order; mismatch/missing file logs/prints `manifest sha256 mismatch|failed for <artifact>` and skips the runtime (probe returns false; engine logs error + `continue`).
  - `hashes` omitted/empty → existing prototype behavior (no hash verification); probe prints `manifest hashes: none declared (artifacts not hash-verified)`, engine logs `manifest hashes: none declared for <bridge> (artifacts not hash-verified)` at info. **Lead decision**: keep optional for backward compatibility, or make mandatory for coreclr in a future schema bump. `runtimeconfig` is not covered by `hashes` (task scope: bridge + all packs).

## 4. Tests and raw results

All logs are in `artifacts/d6-hardening/`.

| Command (cwd) | Exit | Raw result |
|---|---|---|
| `cargo test --offline` (`ext-native`) | 0 | lib **7 passed**; bin `ext_probe` **6 passed**; `tests/loader_fixtures.rs` **4 passed**; doc-tests 0. Log: `cargo-test-ext-native.txt`. |
| `cargo test --offline` (`ext-coreclr-bridge`) | 0 | **9 passed; 0 failed** (5 pre-existing accepts_subject tests + 4 new). Hostfxr's native stderr JSON parse lines during `malformed_runtimeconfig_fails_without_crashing` are expected and the test passes. Log: `cargo-test-ext-coreclr-bridge.txt`. |
| `cargo build --release --offline` (`ext-coreclr-bridge`) | 0 | Warning-free release DLL `target\release\oreo_coreclr_bridge.dll` (193,536 bytes; SHA-256 `e49b6ab2…67df58`). Log: `cargo-build-release-bridge.txt`. |

Unit test names:
- `ext-native/src/lib.rs`: `null_describe_result_is_rejected_before_any_deref`, `valid_descriptor_is_accepted_unchanged`, `incompatible_abi_and_backend_are_rejected`, `null_runtime_string_pointers_are_rejected`, `null_or_absurd_component_table_is_rejected`, `optional_last_error_export_contract`, existing `abi_struct_sizes_match_the_csharp_sdk`.
- `ext_probe`: `coreclr_hashes_must_cover_bridge_and_every_pack`, `coreclr_rejects_legacy_single_sha256_coverage`, `nativeaot_sha256_still_covers_the_runtime_path`, `bad_manifests_and_missing_coreclr_packs_are_rejected`, `mods_dir_skips_broken_manifests_and_keeps_valid_mods`, `run_one_reports_load_failure_instead_of_panicking`.
- `ext-native/tests/loader_fixtures.rs` (real DLLs): `null_describe_runtime_returns_error_instead_of_dereferencing_null`, `valid_fixture_runtime_loads_and_exposes_its_descriptor`, `descriptor_with_null_runtime_id_is_rejected_by_the_loader`, `runtime_reported_last_error_is_surfaced_by_the_loader`. Requires `rustc` on PATH (cargo's own toolchain dir); builds fixtures in `%TEMP%` in ~1 s.
- bridge: `describe_never_returns_null_for_missing_or_failing_pack`, `exported_describe_is_non_null_and_last_error_reports_failure`, `unset_empty_or_missing_pack_is_reported`, `missing_runtimeconfig_is_reported`, `missing_or_invalid_hostfxr_is_reported`, `malformed_runtimeconfig_fails_without_crashing`, plus 3 existing acceptance tests.

### 4.1 End-to-end `ext_probe` runs (real bridge + real managed packs)

Bundle: `artifacts/d6-hardening/e2e/mods/GoodCoreClr/extensions/` = `artifacts/dist/OreoSampleCoreClr` copy with bridge replaced by the new release DLL; manifest `hashes` digest real bridge + `OreoPack.CoreClr.Damage.dll` + `OreoPack.CoreClr.Projectile.dll` (`e49b6ab2…`, `3a7c8ee8…`, `00c1c7f3…`). `BadMod` contains invalid JSON. Old bridge saved at `e2e/old-bridge/oreo_coreclr_bridge.dll` (189,952 bytes, 11:18 build before hardening).

| Scenario | Exit | Observed raw evidence | Log |
|---|---|---|---|
| Positive hashed manifest (`--manifest manifest.hash.json`) | 0 | 3× `manifest sha256 verified for …`; `manifest hashes verified: 3 artifact(s) (bridge + all packs)`; `runtime=oreo.coreclr.bridge version=multi-pack abi=1.0 backend=2 components=2`; `save/load determinism: PASS`; `ALL PROBES PASSED` | `e2e-positive-hash-manifest.txt` |
| `--mods-dir e2e\mods` with one broken + one valid mod | 0 | `manifest skipped: …BadMod\extensions\manifest.json: parse manifest: EOF while parsing an object…`; GoodCoreClr loads with 3 hashes verified; `ALL PROBES PASSED` | `e2e-mods-dir-with-bad-mod.txt` |
| Partial coreclr `hashes` (bridge + pack A only) | 2 | `manifest error: manifest hashes incomplete: missing sha256 for pack …Projectile.dll (the bridge and every pack must be covered)` | `e2e-partial-hash-manifest.txt` |
| Wrong bridge hash (packs correct) | 1 | `manifest sha256 mismatch for …bridge…oreo_coreclr_bridge.dll: expected=000… actual=e49b…`; `PROBE FAILED` (runtime never loaded) | `e2e-bridge-hash-mismatch.txt` |
| Wrong second pack hash (bridge + pack A correct) | 1 | bridge + Damage verified, then `manifest sha256 mismatch for …Projectile.dll`; `PROBE FAILED` | `e2e-pack-b-hash-mismatch.txt` |
| Legacy coreclr `sha256` only | 2 | `manifest error: coreclr runtime entry must not use a single 'sha256' (it only covered the first pack); declare 'hashes' covering the bridge and every pack instead` | `e2e-legacy-coreclr-sha256.txt` |
| Old bridge (11:18 build) + missing pack env, raw DLL probe | 1 | `load failed: invalid runtime …old-bridge…\oreo_coreclr_bridge.dll: oreo_ext_describe returned NULL (runtime failed to initialize)`; `PROBE FAILED`; no crash | `e2e-old-bridge-missing-pack.txt` |
| New bridge + missing pack | 1 | `load failed: runtime …bridge… failed to load: managed pack not found: …missing-pack\NotThere.dll`; `PROBE FAILED` | `e2e-new-bridge-missing-pack.txt` |
| New bridge + missing runtimeconfig | 1 | `load failed: runtime … failed to load: runtimeconfig not found: …missing-rc\NotThere.runtimeconfig.json`; `PROBE FAILED` | `e2e-new-bridge-missing-runtimeconfig.txt` |
| New bridge + malformed runtimeconfig JSON | 1 | hostfxr native lines + `load failed: runtime … failed to load: hostfxr_initialize_for_runtime_config failed: 0x80008093`; `PROBE FAILED` | `e2e-new-bridge-bad-runtimeconfig.txt` |
| New bridge + missing hostfxr (`OREO_HOSTFXR` invalid, `DOTNET_ROOT` empty) | 1 | `load failed: runtime … failed to load: hostfxr.dll not found`; `PROBE FAILED` | `e2e-new-bridge-missing-hostfxr.txt` |
| New bridge + existing but invalid managed pack file | 1 | `load failed: runtime … failed to load: load_assembly_and_get_function_pointer OreoExtDescribe for …fake-managed-pack.dll failed: 0x8007000b`; `PROBE FAILED` | `e2e-new-bridge-invalid-managed-pack.txt` |

Regression probes with existing repo assets / old bridge:

| Command | Exit | Result | Log |
|---|---|---|---|
| `ext_probe --mods-dir I:\vera\artifacts\Mods` (NativeAOT + legacy `sha256`) | 0 | `manifest sha256 verified: 1be868…`; `ALL PROBES PASSED` | `regression-mods-dir-artifacts-demo.txt` |
| `ext_probe --manifest extensions\samples\manifest.coreclr.multipack.json` (old bridge) | 0 | `manifest hashes: none declared (artifacts not hash-verified)`; components=2; `ALL PROBES PASSED` | `regression-manifest-coreclr-multipack-oldbridge.txt` |
| `ext_probe --manifest extensions\samples\manifest.coreclr.bench.json` (old bridge) | 0 | `ALL PROBES PASSED` | `regression-manifest-coreclr-bench-oldbridge.txt` |

Note: `ext_probe` runs print `manifest hashes: none declared …` for the existing sample CoreCLR manifests because they predate `hashes`; they remain loadable (unverified) by design.

## 5. Oreo `src/sim/ext_native.rs` sync patch

Apply (do not run until d11-agent's changes are settled/committed as desired):

```powershell
git -C I:\vera\Oreo apply --check I:\vera\artifacts\d6-hardening\Oreo-ext_native-D6.patch
git -C I:\vera\Oreo apply I:\vera\artifacts\d6-hardening\Oreo-ext_native-D6.patch
```

Patch stats: `src/sim/ext_native.rs | 336 +++++++---`, 306 insertions / 30 deletions; 15 hunks; `git apply --check` exit 0 against Oreo working tree at copy time. I also ran `rustc --edition 2024 --crate-type lib --emit=metadata` on the patched copy in `artifacts/d6-hardening/tmp/oreo_ext_native_modified.rs`: only the expected unresolved-import errors (`serde`, `crate::sim`, `crate::rules`) because it is compiled outside the Oreo crate; no parse/syntax errors. **It has not been type-checked/compiled inside Oreo or run by engine tests here** (Oreo/** was off-limits); lead should run `cargo check`/targeted `sim::ext_native` tests after applying.

What the patch changes (current Oreo working-copy line numbers → patched copy line numbers):

1. Module header `1–16` → `1–44`: replaces the false "`OREO_NATIVE_EXTENSIONS` unset or empty → no-op" claim with actual `enabled_paths()` priority (manifest → explicit env, empty explicit value suppresses auto-discovery → mods dir → cwd `Mods`,`mods`), lazy load/no retry/no unload, fail-open error policy, and hash coverage rules.
2. `type DescribeFn` `115` → adds `type LastErrorFn` at `149`; `query_last_error` `271–284`.
3. `struct LoadedRuntime` `213–227` → `247–263`: `describe: DescribeFn` replaced by validated `descriptor: *const OreoRuntimeDescriptor`.
4. `impl LoadedRuntime` `229–311` → `286–407`: adds `MAX_RUNTIME_COMPONENTS = 65_536` (`267`), `validate_descriptor(raw)` `302–352` (null before deref + ABI/backend/string/component-pointer checks), rewrites `load` `354` (`raw_descriptor = (describe)()`; optional `oreo_ext_last_error` checked first; `validate_descriptor`; caches pointer; no second describe), `descriptor()` `403–406` returns cached `&*self.descriptor`.
5. `struct CoreClrLaunch` `1917–1924` → `2049–2059`: adds `hashes: Vec<(PathBuf, String)>`.
6. `NativeExtensionsManifestRuntime` `2067–2083` → `2203–2222`: adds `#[serde(default)] hashes: BTreeMap<String, String>`.
7. After `current_rid()` (`2097–2109` → `2247`): adds `normalize_manifest_hash` `2250–2258` and `resolve_coreclr_hashes` `2269–2312` (same rules as ext_probe section 3).
8. `manifest_paths` `2111–2230` → `2319–2453`: Map branch clones `hashes`; coreclr rejects legacy `sha256`; derives `artifact_hashes = resolve_coreclr_hashes(base, &bridge, &packs, &runtime.hashes)?` (`2403`); pushes `None` into legacy plan hashes; stores `artifact_hashes` in `CoreClrLaunch`; nativeaot rejects `hashes`, validates/normalizes `sha256`.
9. `load_state` `2405–2557` → `2628+`: removes `hash_path = coreclr.packs.first()`; legacy `plan.hashes` now checks `path` (nativeaot only); for coreclr `launch.hashes` non-empty verifies bridge + each pack in order, logs mismatch/failure and `continue`s (skip runtime, fail-open), logs `manifest hashes verified … N artifact(s) (bridge + all packs)`; empty logs `manifest hashes: none declared … (artifacts not hash-verified)`. Existing `match LoadedRuntime::load(path)` error arm already logs and skips; no further change needed there.

The patch deliberately does **not** touch `frame_end`/hooks/tests after line 2608, so d11-agent's D11 chain changes remain intact after applying.

## 6. Unfinished / risks / decisions for lead

1. **Engine patch not applied or run here** — apply + `cargo check` + targeted `sim::ext_native` tests, then ideally an engine-level negative test (bad bridge/pack/runtimeconfig and hash mismatch) in Oreo's test module or a build-and-test/engine integration hook. Current e2e evidence is loader/bridge/ext_probe-level, not real Oreo app E2E (still blocked by extension-enabled Oreo.exe / D19 assets).
2. **Hash coverage is opt-in for existing CoreCLR manifests** — manifests without `hashes` still load unverified; legacy CoreCLR `sha256` is now rejected. `specs/api/README.md` lines 42, 61 and specs/acceptance docs still say "`sha256` checks the first pack" and must be updated by lead; `build-and-test.ps1` CoreCLR positive manifests have no `sha256` and should keep passing. Consider adding a hashed CoreCLR manifest + mismatch/partial negatives to `build-and-test.ps1`/`test-engine.ps1` (lead scope) using schema in section 3; existing `manifest.hash.test.json` nativeaot case is unchanged.
3. **`runtimeconfig` is not hash-covered** (only bridge + all packs); manifest itself is not signed (existing spec notes manifest is not a security boundary). If runtimeconfig integrity is required, extend schema later.
4. **`ext_probe` remains explicit-only** — it still does not read `OREO_NATIVE_EXTENSIONS*` or auto-scan cwd; header now states this and `--mods-dir` skipping behavior. Probe `--manifest` stays strict on one manifest (engine falls through on explicit-manifest failure). `CoreClrHost/Program.cs` remains untouched/outside scope.
5. **Engine lifecycle/observability gaps remain** (from env-agent §6): lazy load only, no explicit startup preflight/status API/UI feedback, no shutdown/unload of CoreCLR runtime, `OnceLock` no retry/hot reload. This task hardened error fallback, diagnostic export, hash coverage and probe behavior only; docs/DEVIATIONS/PROGRESS need lead's summary.
6. **Old bridge + new engine / old engine + new bridge** — old bridge failure now returns a clean `Err` to the new loader (verified); new bridge failure returns a non-null static ABI-0 sentinel (safe for old loaders by construction, not run against an old extension-enabled Oreo binary because none exists). Old bridge healthy path verified with existing sample probes.
7. **`ext-native/tests/loader_fixtures.rs` invokes `rustc`** from PATH; works here and in normal cargo shells (~1 s). If a CI environment allows `cargo` but not `rustc` on PATH, gate/skip those tests or prebuild fixtures.
8. **`ext_probe.rs` is untracked** despite `.gitignore` negation now present; remember to `git add ext-native/src/bin/ext_probe.rs ext-native/tests/loader_fixtures.rs` when committing. Cosmetic: the new `mod tests` in ext_probe.rs is placed after `load_manifest` (before `find_bundled_runtime`/`load_mods_dir`); it compiles/passes but can be moved to EOF if preferred.

# Round 65 — legacy binary-pack regression on FINAL exe D (2026-12-21)

Status: **PASS — preserved pre-R60 NativeAOT pack `923b4e82…` loads and executes on FINAL exe D `ee5a38aa…` through both the explicit `OREO_NATIVE_EXTENSIONS_MANIFEST` path and default `Mods` auto-discovery; muted hidden 180-tick skirmish exits 0 with clean shutdown, audio never initialized, ending hashes match R62 exactly, and replays are byte-identical across R62 (old exe), R64 current `Pack.Round47` on D and R65 legacy pack on D. Replay-verify matrix 6/6 PASS.**

- Agent: `legacy-regression-r65`; active 2026-12-21 20:02–20:20 +08. No commits; lead commits. No `Oreo/src/**`, C#/SDK, root script, `specs/**` or preserved-artifact edits; no `cargo`, no rebuild, no reseed. New files only: this record, `artifacts/legacy-regression-r65/**`.
- Baseline: root `90e3bc5` / Oreo `3ae4cfd` (clean at start; Oreo clean at end). Exe D unchanged throughout.
- Companion detailed evidence report: [artifacts/legacy-regression-r65/REPORT.md](../../artifacts/legacy-regression-r65/REPORT.md); raw logs in `artifacts/legacy-regression-r65/logs/`, machine-readable `staging.json`, `games-evidence.json`, `verify-evidence.json`.

## 1. Pinned inputs

| Input | Identity |
|---|---|
| Host | FINAL exe D `I:\vera\Oreo\target\debug\vera20k.exe`, 142,927,360 B, mtime `2026-12-21T19:05:52.7254033+08:00`, SHA-256 `ee5a38aaa6e39decc12a0e86d22d632b5d67c73b4b4dd73578e95f9450d664f2` |
| Legacy pack (preserved, not rebuilt) | `artifacts\client-ext-e2e-r58\work-r60-muted\mod\Mods\Round47\extensions\OreoPack.Round47.dll`, 1,364,480 B, mtime `2026-12-20T14:48:41.4581900+08:00`, SHA-256 `923b4e82fde6226a78cce599ed1e35da4a53df10c83e8203cc79978b229335de` |
| Staged manifest | R62-era `manifest.json` (byte copy into `artifacts\legacy-regression-r65\work\mod\Mods\Round47\extensions\`), SHA-256 `f106195b5784116330371a7c0424949ee4398af07207a0174018507c37d6650e`: one `nativeaot-pack` runtime, `sha256=923b4e82…935de`, no `hashes`, no `integrity`, no runtimeconfig/deps |
| Map | `spawnmap.map`, 123,620 B, SHA-256 `66e4edc6ebaa5b37da13e661d2b917164625fac79863ddefaa5eb0f836732e0f` (R62 seed-4242 two-player map, identical in all three staged dirs) |
| Player config | R62 staged `config.toml` / `VERA.INI` (`[Intro] Play=no`) / `spawn.ini` unchanged; logs show `Automatic game resolution: 2560x1440` |

Runnable originals `artifacts\testflow-r62\legacy-pack-144host\work\{control,mod}` were copied, never modified. `run-legacy-r65.ps1` (SHA-256 `e5891740961a4100c9530fcd79468406b7255d39fd38a78cded89edc5eb11e24`) stages, launches, checks and copies evidence.

## 2. Real-client runs on exe D

Invocation: one direct hidden/muted launch at a time, `I:\vera\Oreo\target\debug\vera20k.exe -SPAWN -NOAUDIO`, child env built explicitly with `VERA20K_SPAWN_HIDDEN_WINDOW=1`, `VERA20K_SPAWN_LEAVE_AT_FRAME=180`, and `OREO_*` handled per row. No CUA/foreground/global input. `logs\<run>.env.txt` records the actual child environment: `control` and `auto` have all `OREO_*` **`<absent>`**; `explicit` has only `OREO_NATIVE_EXTENSIONS_MANIFEST=<staged abs manifest>`.

| Run | cwd / discovery | Exit | Frames / result / in-game duration | Ending `state_hash` | Replay SHA-256 (bytes) | ra2.log bytes / SHA-256 | `oreo_ext` lines | Audio markers |
|---|---|---|---|---|---|---|---|---|
| `control` (PID 16360, wall 21.68 s) | `work\control`, no `Mods\<Mod>\extensions` | 0 | 180 / quit / 5.095 s | `10455157698139575519` | `b3f74078734463b68584771cfd3814e276dfbad53413c2fb08286067f9fac3e6` (18,359) | 84,789 / `9b296fa6…35f3` | 0 | absent |
| `explicit` (PID 36700, wall 30.00 s) | `work\mod`, manifest env | 0 | 180 / quit / 4.954 s | `4759329946972034892` | `02cba046962692c21e8b43eb2f085715a0862f87d915fac22e67e77f3ff64a72` (18,357) | 85,312 / `ed5730df…1767` | 3 | absent |
| `auto` (PID 37164, wall 19.59 s) | `work\mod-auto` fresh copy, no `OREO_*` | 0 | 180 / quit / 4.994 s | `4759329946972034892` | `02cba046962692c21e8b43eb2f085715a0862f87d915fac22e67e77f3ff64a72` (18,357) | 85,280 / `30f46ce8…098d` | 3 | absent |

`games-console.log` → `RESULT games: ok=True failures=0 notes=0`. Every run: replay `lastTick=180`, `GPU initialized: 2560x1440, format=Bgra8UnormSrgb`, `CnCNet offline skirmish:` present, `VERA20k shut down cleanly` present, stdout 0 B, stderr only the logger destination line + 31 ICU notices, `ERROR oreo_ext` hits 0. Audio fail-closed check on each `ra2.log`: `AudioIndex: loaded`, `SFX output buffer:`, `Music track not found:` → 0 hits across all three logs. Wall figures include startup under parallel R65 load and are not performance claims.

Legacy load lines (identical first two lines in explicit and auto; only the manifest-relative path differs; third line is the additive R64 preflight status):

```text
# explicit, logs\explicit-ra2.log (UTC)
[2026-12-21T12:13:07Z INFO  oreo_ext] manifest sha256 verified for I:\vera\artifacts\legacy-regression-r65\work\mod\Mods\Round47\extensions\OreoPack.Round47.dll: 923b4e82fde6226a78cce599ed1e35da4a53df10c83e8203cc79978b229335de
[2026-12-21T12:13:10Z INFO  oreo_ext] loaded oreo-pack:OreoPack.Round47 0.1.0 (abi 1.0, backend 1, components demo.round47.random@1.0.0#1,demo.round47.scripts@1.0.0#1)
[2026-12-21T12:13:10Z INFO  oreo_ext] native extensions preflight: 1 runtime(s) planned, 1 loaded, capabilities 0x00000f000000a042 (active)
[2026-12-21T12:13:20Z INFO  vera20k::app::cncnet] External launch result: {"result":"quit","exit_code":0,"mode":"single","match_id":null,"source_index":null,"frames":180,"duration_seconds":4.954,"opponents_left":false,"reason":null,"network_quality":null}

# auto, logs\auto-ra2.log (UTC)
[2026-12-21T12:13:31Z INFO  oreo_ext] manifest sha256 verified for Mods\Round47\extensions\OreoPack.Round47.dll: 923b4e82fde6226a78cce599ed1e35da4a53df10c83e8203cc79978b229335de
[2026-12-21T12:13:31Z INFO  oreo_ext] loaded oreo-pack:OreoPack.Round47 0.1.0 (abi 1.0, backend 1, components demo.round47.random@1.0.0#1,demo.round47.scripts@1.0.0#1)
[2026-12-21T12:13:31Z INFO  oreo_ext] native extensions preflight: 1 runtime(s) planned, 1 loaded, capabilities 0x00000f000000a042 (active)
[2026-12-21T12:13:40Z INFO  vera20k::app::cncnet] External launch result: {"result":"quit","exit_code":0,"mode":"single","match_id":null,"source_index":null,"frames":180,"duration_seconds":4.994,"opponents_left":false,"reason":null,"network_quality":null}
```

Control log has no `oreo_ext|oreo-pack|native extension manifest` lines and its `External launch result` / `VERA20k shut down cleanly` lines are at `12:12:52Z` with `duration_seconds:5.095`.

## 3. Reproducibility: R62 ↔ R64 ↔ R65

| Evidence | R62, exe `69182f74…` (R62 artifacts) | R64 current `Pack.Round47` `f29c0392…`, exe D | R65 legacy `923b4e82…`, exe D |
|---|---|---|---|
| Control replay SHA-256 | `b3f74078…c3e6` (18,359 B) | `b3f74078…c3e6` | `b3f74078…c3e6` |
| Control ending hash | `10455157698139575519` | `10455157698139575519` | `10455157698139575519` |
| Extension replay SHA-256 | `02cba046…4a72` (18,357 B) | `02cba046…4a72` | `02cba046…4a72` (explicit and auto) |
| Extension ending hash | `4759329946972034892` | `4759329946972034892` | `4759329946972034892` |

R62 replays (`artifacts\testflow-r62\legacy-pack-144host\final-exe-control-replay.json`, `legacy-pack-923b-final-exe-mod-replay.json`, plus the earlier `control-replay.json` / `legacy-pack-923b-mod-replay.json`) were re-hashed in R65; R64 replays are `artifacts\ui-final-r64\ext\Round47\work\{control,mod}\replays\replay_tick180_*.json`. All extension replays are byte-identical regardless of old vs current pack and old vs final exe; same for control. This is the core legacy-binaries-compatible claim: the preserved 112-byte-era pack behaves exactly like R62 and like the rebuilt current pack on the same 180-tick scenario.

## 4. Replay verification (`--replay-verify` CLI on exe D)

Command per case: `vera20k.exe --replay-verify <replay> --ra2-dir I:\Oreo-CnCNet-V2-Fix2-Full-Win64\Oreo\Game\Data`, cwd = the staged run dir holding `spawnmap.map`; env: all `OREO_*` absent except `OREO_NATIVE_EXTENSIONS=<staged legacy DLL>` for "with legacy ext"; "noext" uses the documented explicit empty `OREO_NATIVE_EXTENSIONS` to force stock/suppress discovery. Raw captures `logs\cli-*`, summary `logs\verify-cases.txt`, JSON `verify-evidence.json`, console `verify-console.log` → `RESULT verify: ok=True cases=6 failures=0` (finished 20:14:30 +08).

| Case | Replay | Ext env | Exit | Observed |
|---|---|---|---|---|
| `control-noext` | control | empty | 0 | `{"ticks":181,"checked_hashes":1,"final_tick":180,"final_state_hash":10455157698139575519,"terminal_score_snapshot":null}` |
| `control-with-legacy-ext` | control | legacy DLL | 1 | `Error: reconstructed replay startup hash differs: recorded 0x10d6eb7d247cd02c, reconstructed 0x645de2601ba2d801` |
| `legacy-explicit-with-legacy-ext` | explicit | legacy DLL | 0 | `…"final_state_hash":4759329946972034892…` |
| `legacy-explicit-noext` | explicit | empty | 1 | inverse mismatch error (recorded `0x645de260…`, reconstructed `0x10d6eb7d…`) |
| `legacy-auto-with-legacy-ext` | auto | legacy DLL | 0 | `…"final_state_hash":4759329946972034892…` |
| `legacy-auto-noext` | auto | empty | 1 | inverse mismatch error |

All 6 expected outcomes; ≈0.73–1.03 s each. A first verify attempt from an empty cwd failed `load map spawnmap.map: … not found` (replay-verify resolves the relative map name from cwd); preserved as `attempt1-empty-env-suppressed-auto\logs\verify-attempt1-harness-cwd-error-console.log`. Harness-only issue.

## 5. Harness artifact vs loader behavior (disclosed)

First iteration (console 20:06–20:07 +08, retained under `attempt1-empty-env-suppressed-auto\`) reported `auto` 0 extension lines and control-equal hash. Root cause: on .NET 9 / PowerShell 7, `[Environment]::SetEnvironmentVariable(name,$null,'Process')` leaves the child variable **present but empty** (direct probe: `CHILD present len=0`). Loader `enabled_paths()` checks `OREO_NATIVE_EXTENSIONS` before `MODS_DIR`/default `Mods` scan; a present variable returns its entries immediately, and a present-empty one is the documented explicit-stock empty plan. Thus attempt-1 control/auto children were explicitly stock (control result valid; auto test invalid), while explicit loaded because `MANIFEST` is checked first. Fix: `ProcessStartInfo.EnvironmentVariables.Remove(name)` for each `OREO_*` in the child. With truly `<absent>` env, the same staged old pack auto-discovered and matched explicit. R62's historical note that its copied wrapper did not get the old pack loaded via `MODS_DIR`/auto is plausibly the same environment artifact; R62's wrapper was not changed or rerun. The attempt-1 artifact is not a loader regression and is superseded by §2–§4.

## 6. R64 `ext_native` legacy-behavior expectations (read-only verification)

Reviewed R63→R64 diff of `Oreo/src/sim/ext_native.rs` (`artifacts/legacy-regression-r65/r64-oreo-ext-native.diff`), current source, and R64 natural logs; no R65 cargo/test rerun.

- **D6 strict integrity opt-in.** `parse_integrity_policy` maps `""`, `"legacy"`, `"declared"` → legacy; only `"strict"` enables closure enforcement. CoreCLR `runtime.hashes.is_empty() && !strict` keeps loading the legacy unverified bundle; with hashes declared under legacy policy only bridge + every pack are required/verified and `runtimeconfig`/`*.deps.json`/managed assets remain optional (verified only when declared); `strict` additionally requires the complete closure. NativeAOT entries still reject `hashes`, still use `sha256` over `path`; their old manifests are unchanged.
- **Exact legacy log text preserved.** `load_state` keeps the historical line `manifest hashes verified for {path}: {verified} artifact(s) (bridge + all packs)` when `!strict && verified == packs+1`; extended/strict coverage gets a new suffix. R64 also adds one additive INFO line `native extensions preflight: …` for configured loads. R65 old NativeAOT pack: R62's 2 `oreo_ext` lines are reproduced verbatim in format/content plus the 1 new preflight line (3 total); `ERROR oreo_ext` = 0. R64 real-client CoreCLR on D (`artifacts\ui-final-r64\os-input\logs\coreclr-ui.ra2.log`) shows the preserved `manifest hashes verified for …: 2 artifact(s) (bridge + all packs)` line for a bridge+packs-only UiOverlay manifest, then `loaded oreo-pack:…` + new preflight line. R64 build-and-test run2 packaged-layout probe prints `manifest hashes: none declared (artifacts not hash-verified)` and loads the unverified legacy shape.
- **R64 test evidence.** Natural `test-engine.ps1 -Full r64-final-green` exit 0: Pack.All **52/52** incl. `legacy_coreclr_hash_policy_is_unchanged` (asserts legacy coverage/order for `""`/`legacy`/`declared`, optional runtimeconfig opt-in, no-hash unverified parse still accepted, bridge-only partial hashes still rejected), `strict_integrity_requires_the_complete_coreclr_closure`, `strict_integrity_rejects_missing_malformed_or_escaping_dependencies` (`artifacts\testflow-r64\engine-runs\r64-final-green\10-packall.log`). `build-and-test.ps1` run 2 exit 0: ABI gate OK; root ext-native **7 lib + 9 bin + 7 fixtures = 23 passed / 0 failed** incl. `coreclr_rejects_legacy_single_sha256_coverage`, `coreclr_hashes_must_cover_bridge_and_every_pack`, `nativeaot_sha256_still_covers_the_runtime_path`, strict-integrity probe tests, `mods_dir_skips_broken_manifests_and_keeps_valid_mods`; ext_probe legacy/canonical probes all `ALL PROBES PASSED`; bridge `cargo test` **14/14** incl. `old_pack_without_optional_accepts_all_as_fallback`, `multi_pack_acceptance_is_a_union_and_old_pack_accepts_all`, `scenario_epoch_forwards_to_exporting_packs_and_skips_legacy_packs`.
- **Shutdown.** R64's optional `oreo_ext_shutdown` export is invoked once on drop/explicit `shutdown_runtimes()`; legacy runtimes lacking it skip it and are unaffected. R64 assertions passed in Pack.All/§35 (`shutdown_runtimes()==2`, masks/state/hooks cleared, idempotent, no lazy reload, epoch retained) and `loader_fixtures` `drop_invokes_shutdown_once_and_explicit_shutdown_is_not_repeated`. R65 pre-R60 pack (no optional export) on exe D: both explicit and auto runs `frames=180`, `exit_code=0`, `VERA20k shut down cleanly`, no error/hang.
- **Epoch / `SCENARIO_EPOCH_RESTORE_FLAG`.** R64's diff does not alter `SCENARIO_EPOCH`, `SCENARIO_EPOCH_RESTORE_FLAG = 1 << 63`, epoch notify/begin or restore-state logic; optional `oreo_ext_on_scenario_epoch` is absent in legacy runtimes and skipped. R64 natural §09 epoch NativeAOT + CoreCLR PASS 1/1; bridge old-pack/epoch tests PASS; §35 asserts epoch retained after unload. R64 save/load on D remains **PARTIAL/classified** (stock player-load normalization; not bit-identical post-load trajectories); R65 does not rerun save/load/RestoreFlag and the legacy pack exports no epoch hook. R65 evidence is fresh 180-tick skirmish + replay verification only.
- **Old Round55 / old bridge binaries: not relaunched.** `artifacts\object-extension-r55`/`typed-ini-r57` hold logs and state baselines, not runnable packs; pre-R64 bridge snapshots exist in older work dirs but were not staged or launched, nor rebuilt. Old-bridge/legacy-policy expectations are asserted from R64 evidence above, not from a new R65 old-bridge run.

## 7. ABI 1.x / current matrix (unchanged)

- R65 read-only `python tools\abi_gen\abi_gen.py --check` (from `I:\vera`): exit **0**, `abi-gen: generated C#/Rust ABI files match schema; append-only lock OK`.
- R64 fresh-host `fast-csharp.ps1 -RequireFreshHost` on exe D (FRESH exe D + bridge `885f740a…`): default 19/19 stages, AllPacks 42/42 stages; probes TypedIni 27, UiHeadless 116, QaF1 94, QaMinor 98, ObjExt 305, UiAbi 452 = 1,092 checks. `artifacts\testflow-r64\fastloop\{default,allpacks}-r64-probe-uiabi.log` end `ui-abi-r60 harness: 452 passed, 0 failed`, including `PASS legacy 112B host: sample never invokes appended callbacks` / `PASS legacy 112B host: sample logs one idle/Unsupported transition and keeps running`.
- Historical R62 `AbiMatrixR62Tests`: 472 passed / 0 failed (452 + 20 PAGE_NOACCESS guards; R62 only, not rerun R65). R64 build-and-test `abi_struct_sizes_match_the_csharp_sdk` PASS; R64 roundup records ABI gate PASS with no HostApi layout change, only optional runtime exports/shutdown/epoch additions. No ABI/schema/source edit in R65.

## 8. Boundaries

- One preserved pre-R60 NativeAOT pack `923b4e82…` on one R62-generated 180-tick skirmish scenario; not a broad matrix of old packs, old CoreCLR packs/bridges or old Round55 assemblies. Auto-discovery shown for default `Mods\<Mod>\extensions` under cwd with truly clean child env; `OREO_NATIVE_EXTENSIONS_MODS_DIR` override and R62 wrapper not rerun.
- No rebuild/reseed/resign; no source edits; no cargo; no commits by this agent. Wall times are under concurrent load.
- No new save/load, long-run, multi-match, network/multiplayer or D6-strict-real-client claim. Save/load remains R64 PARTIAL; D6 strict real-client is a separate R65 workstream. R64 evidence is cited as recorded, not re-executed.
- Launch lock: lead granted GO then GO2. A GO2 attempt at 20:11:38 refused to launch because another `vera20k.exe` (PID 20912, not this agent) was running; waited. Exclusive GO2 window ~20:12:35–20:13:44 ran only PIDs 16360/36700/37164 (all exit 0). CLI verify rerun at 20:14:30 during a no-`vera20k` gap; no real-client launch by this agent afterward. **Launch lock FREE; no `vera20k.exe` owned by this agent remains.**

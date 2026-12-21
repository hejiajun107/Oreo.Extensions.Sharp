# Round 76 — `Pack.ObjectExtStructured` real-client muted E2E on frozen debug G and release R72

Date: 2026-12-22 03:15–03:25 +08 (Asia/Shanghai)
Scope owner: `objext-r64` (Round 76 task from lead; exclusive muted real-client launch lock).
No commits. No Oreo/src edits, no C# edits, no dotnet build/publish, no cargo, no pack rebuild/modification. Only a new dedicated tracked script `client-objext-structured-e2e.ps1`, this tracked document and gitignored evidence under `artifacts/round76/structured-e2e/**` were written. Existing `client-ext-e2e.ps1` and all other scripts/docs were not modified by this task (a short cross-reference note was appended to the Round 64 objext docs only).

## 1. Result

**PASS — real-client gap for `Pack.ObjectExtStructured` closed on both frozen clients.**

Hidden muted `-SPAWN -NOAUDIO` real-client runs (180 ticks each, generated deterministic offline map Seed=4242, sha256 `66e4edc6…2e0f`, 123,620 B) on:

- **debug G** `Oreo\target\debug\vera20k.exe` — 142,935,552 B, mtime 2026-12-22 01:43:57, sha256 `09d11c8d76189f1c4a0f3c9c957083a4f7627601605a6c05f8c6998ea6ea2f13`
- **release R72** `Oreo\target\release\vera20k.exe` — 132,890,624 B, mtime 2026-12-22 02:15:20, sha256 `413f9860b426dc46fe2c17a9e79bb3efc231f3a6d4981b1ec21962bf3de09402`

against the **actual current canonical publish** of `Pack.ObjectExtStructured`:

- `extensions\samples\Pack.ObjectExtStructured\bin\Release\net10.0\win-x64\publish\OreoPack.ObjectExtStructured.dll` — **1,413,632 B, mtime 2026-12-21 23:12:13, sha256 `944bed2c76777f4c9e960d666ec9ea6cd62ad06a1118a50a39b6ff3e56cc4c06`** (R71 canonical publish; hash checked before and after runs, unchanged). The R64 pre-build hash `530b8735…860b45` was superseded by the R71 canonical AllPacks republish; the new script pins `944bed2c…4c06` as `-ExpectedPackSha256` default and refuses to run if the publish output differs.

On both clients the three runs (control no pack; mod run 1; independent mod run 2 with its own player dir/copy of the same staged pack+manifest) exited 0 with `result=quit`, exactly 180 frames, clean shutdown, zero audio markers, no `ERROR oreo_ext`, no contained callback failure:

| Run | Debug G final hash | Release R72 final hash | Replay file sha256 (both builds identical) |
|---|---|---|---|
| control (no pack) | `10455157698139575519` | `10455157698139575519` | `b3f74078734463b68584771cfd3814e276dfbad53413c2fb08286067f9fac3e6` (18,359 B) |
| mod 1 (auto-discovered pack) | `5198962761967784482` | `5198962761967784482` | `ccbd0eb4b200ff27022834c7af6bf11c02cbd94fa89813ef2f35e2b8cf92d240` (18,357 B) |
| mod 2 (independent rerun) | `5198962761967784482` | `5198962761967784482` | `ccbd0eb4b200ff27022834c7af6bf11c02cbd94fa89813ef2f35e2b8cf92d240` (18,357 B, byte-identical to mod 1) |

- **Control vs mod:** final state hash differs; replay sampled state hash at tick180 differs (`10455157698139575519` vs `5198962761967784482`; the 180-tick replay samples one tick, so 1/1 common sampled ticks differ). Replay `startup.initial_hash` already differs control `1213416072338526252` vs mod `4605481484197695304` (same header `rules_hash=9218792782569938571`, same map/sha, `game_extensions_on=true` both), showing the loaded structured pack contributes extension identity/state to the simulation. The ruleset/map are identical; only the pack changes the trajectory.
- **Mod determinism:** mod run 1 and mod run 2 have the same final hash and byte-identical replay JSON (sha `ccbd0eb4…d240`) on each client; the same replays are byte-identical between debug G and release R72. Control replays are also byte-identical between debug and release.
- **Replay verification (`--replay-verify` via real client CLI)** on each client (6 cases, all as expected):
  - `control-noext` exit 0 reproduces `10455157698139575519`; `control-with-ext` exit 1 (`reconstructed replay startup hash differs: recorded 0x10d6eb7d247cd02c, reconstructed 0x3fe9f5024d3e0f48`).
  - `mod-with-ext` exit 0 reproduces `5198962761967784482`; `mod-noext` exit 1 (recorded `0x3fe9f5024d3e0f48`, reconstructed `0x10d6eb7d247cd02c`).
  - `mod2-with-ext` exit 0 reproduces `5198962761967784482`; `mod2-noext` exit 1 (same mismatch).

## 2. Real-client load / runtime evidence (aggregated full logs)

Both mod runs on both clients contain (aggregated `logs\ra2.aggregated.log`):

```
INFO  oreo_ext] manifest sha256 verified for Mods\ObjectExtStructured\extensions\OreoPack.ObjectExtStructured.dll: 944bed2c76777f4c9e960d666ec9ea6cd62ad06a1118a50a39b6ff3e56cc4c06
INFO  oreo_ext] loaded oreo-pack:OreoPack.ObjectExtStructured 0.1.0 (abi 1.0, backend 1, components )
INFO  oreo_ext] native extensions preflight: 1 runtime(s) planned, 1 loaded, capabilities 0x000000000000c0f2 (active)
INFO  oreo_ext] native extensions shutdown: 1 runtime(s) unloaded
```

Also present in every run: `GPU initialized:`, `CnCNet offline skirmish:` and `VERA20k shut down cleanly`. `oreo_ext` totals exactly 4 lines in each mod log (the four above); zero `ERROR oreo_ext`, zero `callback failed`, zero `AudioIndex: loaded` / `SFX output buffer:` / `Music track not found:`. Control logs contain no `oreo_ext` / `loaded oreo-pack` / extension manifest mention.

Auto-discovery only: pack and generated manifest were staged under `<workdir>\mod\Mods\ObjectExtStructured\extensions\` and `<workdir>\mod2\Mods\ObjectExtStructured\extensions\`; `OREO_NATIVE_EXTENSIONS*` and `OREO_EXT_BACKEND` were cleared for the GUI runs. No `OREO_OBJEXT_ADV_TRACE` or other trace env was set (structured sample has no env switch). At 180 ticks the logs were small (control 84–85 KB, mod 85 KB) and had zero rotated `.gz` archives; the script still uses the Round 64/76 full-log aggregator (rotated `ra2-*.log.gz` + live `ra2.log`, audio markers checked on full text, aggregated copy written to `logs\ra2.aggregated.log`).

## 3. What this closes and honest boundaries

**Closed:** the documented gap that `Pack.ObjectExtStructured` had generated-runtime/fake-host/direct-host evidence only. The canonical pack now loads in the real debug G and release R72 clients via auto-discovery, is verified/initialized/active/unloaded, changes the real simulation trajectory and final state hash deterministically, and is bound into replay verification (reproduces only with the same pack; stock replay rejects it). No structured-pack crash/error/audio marker occurred; no genuine structured-pack bug was observed.

**Honest scope / not claimed:**
- **No per-field real-client structured-value trace.** `StructuredStateExt.TraceEnabled` is `false` by default and the canonical pack has no trace environment switch; this task did not modify/rebuild the pack. Real-client logs contain no `STRUCT ...` field descriptions (0 such lines). Per-field correctness (flattened nested structs, sorted string/int dictionaries, strict decode, bounds) remains established by the Round 64 352/352 CoreCLR + 352/352 NativeAOT-published generated-runtime/direct-host harness and its state/transcript parity; the real-client run proves load + deterministic state evolution/replay, not the runtime values of each structured field.
- **Replay hash sampling:** for a 180-tick replay the JSON contains `state_hash` samples only at tick 180 (1 sampled tick; 181 tick records total). Thus control-vs-mod sampled hash diff is 1/1 and mod1-vs-mod2 identical 1/1; this is not a per-tick state-hash trace. The differing `startup.initial_hash`, final `ending.state_hash`, byte-identical mod replays and replay-verify results supplement it.
- **Pack shape:** `StructuredStateExt` is one Techno `[OreoObjectExtension]`; no Anim/Bullet relays or exception-isolation thrower are part of this pack. Those real-client areas belong to `Pack.ObjectExtAdvanced` (Round 64/65 runs). No save/load, CoreCLR-backend, LAN/multi-client, UI or hardware-window claim from this task.
- Debug G and release R72 produced the same control/mod final hashes and byte-identical replays here; this is only a 180-tick offline skirmish on the generated map, not a general cross-profile equivalence claim.

## 4. New tracked script

`client-objext-structured-e2e.ps1` — 33,015 B, sha256 `aa2043bbe4cd9bd1353f37d53e153149d67f211377511304cd6e01a553740e41`; parses OK under Windows PowerShell 5.1 and PowerShell 7.6 (4,048 tokens).

- Params: `-WorkDir` (default `artifacts\round76\structured-e2e\work`), `-Map` optional (default generates the deterministic 2-player map Seed=4242 via real client CLI), `-Ticks` default **180**, `-Pack ObjectExtStructured` only, `-ExePath` default debug `Oreo\target\debug\vera20k.exe`, `-Ra2Dir` default retail data, `-TimeoutSeconds` 180, `-ExpectedPackSha256` default canonical `944bed2c…4c06`.
- Safety: hidden muted `-SPAWN -NOAUDIO`, `VERA20K_SPAWN_HIDDEN_WINDOW=1`, `VERA20K_SPAWN_LEAVE_AT_FRAME=$Ticks`; only launches/stops its own PIDs; no CUA/foreground/global input; writes only below `-WorkDir`; verifies source pack hash equals expected before staging and refuses mismatch; does not modify the publish output or checkout.
- Runs control, mod1 and an independent mod2, aggregates logs, asserts all items in §1/§2 (including runtime unload line and no contained failures), compares sampled replay hashes and runs six replay-verify cases, writes `summary.json` + `logs\ra2.aggregated.log`.
- Repro (final evidence):

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File I:\vera\client-objext-structured-e2e.ps1 -WorkDir I:\vera\artifacts\round76\structured-e2e\work-debug -Ticks 180
powershell.exe -NoProfile -ExecutionPolicy Bypass -File I:\vera\client-objext-structured-e2e.ps1 -ExePath I:\vera\Oreo\target\release\vera20k.exe -WorkDir I:\vera\artifacts\round76\structured-e2e\work-release -Ticks 180
```

## 5. Evidence (all under `artifacts/round76/structured-e2e/`, gitignored)

| Artifact | Size | SHA-256 |
|---|---|---|
| `work-debug/summary.json` | 8,775 B | `526d5f9f429dbf3100ff1b956a91c97b66883a54ca0d8ea575773bb66696322b` |
| `work-release/summary.json` | 8,783 B | `6bf27e5e1f31cdf140f49e7949926427374d6a0370b1a4cabc9b84e152204ea4` |
| `debug-run-console.log` | 4,044 B | `46e4ca838ed042f72b2df17f29ab9116b27215621bb6b53dc21a620d24d92eaa` |
| `release-run-console.log` | 4,057 B | `94f423a79b430dfbaa18cc02bf80d86f87689e1e743ec6730a97094a5e9149dc` |
| `work-debug/control/logs/ra2.aggregated.log` | 84,895 B | `ea94e8f8ecfcf85c8b3100b3327d6913fc195dbde19f2c4d70b503d380347f3f` |
| `work-debug/mod/logs/ra2.aggregated.log` | 85,437 B | `61aeec02ab79fd8a01ff6bde2ffd6f153358a3bc487bbc0f9527c24b588d6828` |
| `work-debug/mod2/logs/ra2.aggregated.log` | 85,338 B | `ede27f65ee624d581ff81aa238dc31950633f75cddf75559ece1a9d1becb51c3` |
| `work-release/control/logs/ra2.aggregated.log` | 84,283 B | `488bde71b219368fe1c49366f52812eeba45c6ce42b549772662a9ac77604f1d` |
| `work-release/mod/logs/ra2.aggregated.log` | 84,823 B | `f58d48e69a6c80378d9c357259ada5f54b217976c9edaeee2bd0a2ba3c87ff9b` |
| `work-release/mod2/logs/ra2.aggregated.log` | 84,827 B | `b61f1c649f26b175588f4f89edc4c0ff33a3ade698854606455c50488df26fd1` |

Replay JSONs: `work-debug/control/replays/replay_tick180_1797880887.json` sha `b3f74078…`; `work-debug/mod/replays/replay_tick180_1797880895.json` and `work-debug/mod2/replays/replay_tick180_1797880903.json` both sha `ccbd0eb4…`; `work-release/control/replays/replay_tick180_1797880919.json` sha `b3f74078…`; `work-release/mod/replays/replay_tick180_1797880926.json` and `work-release/mod2/replays/replay_tick180_1797880934.json` both sha `ccbd0eb4…`. Work directories also contain per-run `spawn_result.json`, `spawn.ini`, map, `cli/`, `runs/` stdout/stderr. `artifacts/round76/structured-e2e/REPORT.md` mirrors this evidence; `artifacts/round76/structured-e2e/tmp/` holds only the script-composition helper.

Inputs reverified unchanged after runs: debug G `09d11c8d…6ea2f13`; release R72 `413f9860…de09402`; canonical structured publish `944bed2c…56cc4c06`.

## 6. Launch lock and files

- Lead granted exclusive muted real-client launch lock at 03:15; all real-client processes launched by this task exited cleanly (final run 03:22:18 +08); final process check shows no `vera20k`, `dotnet`, `cargo` or `rustc` running. **Lock is FREE.**
- All attempts in this task passed (no failed real-client attempt); final evidence was regenerated with the final script sha `aa2043bb…0e41` after adding the runtime-unload assertion and fixing a summary-only metadata string. Earlier runs with pre-final comment/summary variants also passed with identical hashes; overwritten evidence corresponds to the final script.
- Added: `client-objext-structured-e2e.ps1`, this document, `artifacts/round76/structured-e2e/**` (ignored). No existing tracked file was modified except a short Round 76 cross-reference appended to `docs/acceptance-history/objext-r64-2026-12-21.md` and `artifacts/objext-r64/REPORT.md`. No commits; no source/pack/exe changes.


## QA R76 独立签字（`artifacts/qa-r76/REPORT.md`）
- **ACCEPT / SIGNOFF；无 Major/夸大**。独立重算 replay hash/bytes：control `10455157698139575519` replay `b3f74078…` 18,359B；mod1/mod2 `5198962761967784482` replay `ccbd0eb4…` 18,357B；Debug/release controls identical、four mod replays byte-identical；startup initial_hash control `1213416072338526252` vs mod `4605481484197695304`（rules/map/seed/game_extensions 相同）。Raw logs：control zero oreo_ext；mod1/mod2 each exactly4 oreo_ext lines（manifest verified/loaded backend1/preflight1 planned1 loaded caps c0f2 active/native shutdown1）；entry line separate；0 ERROR/callback failures/panics/audio；replay-verify 6/6 each。Canonical pack `944bed2c…` 1,413,632B untouched；script `aa2043bb…` 33,015B；docs/source scope correct。
- QA nuance：R76 是含 pack 的 deterministic outcome/replay，**非** per-field STRUCT trace（0 lines；values 仍 R64 352/352 harness）；仅 tick180 `state_hash` sampled（checked_hashes1/ticks181），startup identity 已因 pack presence 不同，未隔离单字段演化/逐tick轨迹；范围一个 Techno pack/backend1/180-tick muted offline；无 save/CoreCLR/LAN/Anim/Bullet/UI/hardware/一般等价结论。D21 OPEN/D6 PARTIAL/save PARTIAL/D19/D1D12/app68/D4 unchanged。

## 7. Round 77 addendum — opt-in per-field STRUCT trace (pack hash superseded)

Round 77 (`docs/acceptance-history/objectext-structured-trace-r77-2026-12-22.md`, script `client-objext-structured-e2e.ps1` updated, evidence `artifacts/round77/structured-trace/**`) closes the "no per-field STRUCT trace" boundary recorded above:

- `StructuredStateExt.TraceEnabled` now initializes from `OREO_OBJEXT_STRUCTURED_TRACE == "1"` (exact R64 Advanced default-off static-field pattern; no `[OreoExtensionInitializer]` exists in this SDK). Only `StructuredStateExt.cs` changed; only `Pack.ObjectExtStructured` NativeAOT was republished. **New canonical pack: `bb14268b93dff74f76c27ceb3fc6d87faa107dfd8a07fbbc61833b08ac1d5030`, 1,433,600 B @2026-12-22 03:28:54**, superseding R71/R76 `944bed2c…4c06` (1,413,632 B). Script default pin is now `bb14268b…5030`. R76 evidence in `artifacts/round76/structured-e2e/**` is preserved untouched (staged copy there remains old `944bed2c…`).
- **Trace mode (`-TraceMode`, env set for GUI runs only):** on frozen debug G (`09d11c8d…`) and release R72 (`413f9860…`), 180 ticks: control 0 STRUCT lines; mod1 and mod2 each **378 STRUCT lines** (4 `STRUCT put` with `ticks=0` + 374 `STRUCT update`), handles `358:11 [1..11]`, `359:181 [1..181]`, `360:27 [1..27]`, `381:155 [1..155]` contiguous; mod1==mod2 and debug==release trace text identical (5,813,085 B sha256 `eb496f68…b9bb`); 34 field fragments/groups checked (Put/tick1/tick4: Lane/Position/flattened Loadout including nested struct+nullable+string+array+map+list, Payload flags/OreoRandom/double bits, all 11 dictionaries incl unicode/NUL/emoji/NUL sorted order/300-entry maps/double bit patterns). State hashes and replays unchanged from above: control `10455157698139575519` replay `b3f74078…`, mod1/mod2 `5198962761967784482` replay `ccbd0eb4…`; 6/6 replay-verify expected; no errors/audio/panic.
- **Negative control (default mode, env cleared):** on both exes control, mod1 and mod2 emitted **zero STRUCT lines**; final hashes `10455157698139575519` / `5198962761967784482` and replays `b3f74078…` / `ccbd0eb4…` unchanged; 6/6 replay-verify expected. Opt-in is inert without `=1`.
- **Boundaries:** trace is the sample's own deterministic `Describe()` formatting for diagnosis, not an independent byte-level oracle/exhaustive checker; default runs emit no per-field logs. Still no save/load/CoreCLR/LAN/Anim/Bullet claim; 180-tick generated map only. `dotnet publish` also rebuilt project-reference bin outputs (`Oreo.Extensions.Sdk.dll` `31e756e6…`, Generators `2623c12a…`, demo `fe094e54…`); no other pack publish output changed and exes unchanged. No commits; launch lock FREE after final run 03:35:40 +08.


## R77 addendum
- R77 加入 default-off env `OREO_OBJEXT_STRUCTURED_TRACE=1`，真实客户端 per-field STRUCT trace 在 G/release 上 378 行/34 fragments PASS；新包 `bb14268b…` 取代本文件旧 `944bed2c…`；R76 原 evidence 保留历史。详见 `objectext-structured-trace-r77-2026-12-22.md`。

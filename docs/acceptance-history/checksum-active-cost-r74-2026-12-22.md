# Round 74 — indicative whole-process cost of active native extension state on muted twin direct-loopback LAN

Date: 2026-12-22 02:39–02:56 (+08). Executor: `lan-dual-r74`, exclusive real-client launch lock. Evidence: `artifacts/perf-r74/**` (ignored). No source or repository script edits; no commits; no rebuild.

## 1. Question and bottom line

QA R67 M1 noted that every multiplayer-route frame now calls `ext_native::state_bytes()` (loaded runtimes' `save_state` serialization) and folds a SHA-256 of that snapshot into the live checksum. R74 measures the **indicative whole-process cost** of that active native state on the same muted hidden twin LAN direct-loopback harness used by R69/R70.

**Result:** **36/36 final runs valid** (6 warmups + 30 measured; 1 warmup + 5 measured per exe×mode). All three modes were deterministic and matched across peers on both exes. **No active-state whole-process cost is clearly distinguishable from run-to-run noise in either debug G or release R72.** The only same-sign wall-time signal is debug G with the large pack: paired active−stock median **+19.957 ms per twin run** (+64.17 µs per checksum frame), all five paired deltas positive, but this is smaller than the stock wall spread (80.20 ms), active wall spread (142.23 ms), and paired-delta spread (81.26 ms); its paired CPU deltas have mixed signs. Release R72, the user-facing performance build, shows small **negative** median wall deltas (active apparently faster) that are likewise within noise and are not evidence of a speed-up. These measurements bound the effect as below this whole-process design's noise floor; they do **not** prove zero per-frame overhead.

## 2. Inputs and method

- **Exclusive lock:** at 02:39:36 +08 no other `vera20k`, relay, cargo/rustc/dotnet/node/python benchmark processes were running. Benchmark ran solo to completion; at close no `vera20k` remained. **Launch lock FREE.**
- **Debug G:** `I:\vera\Oreo\target\debug\vera20k.exe`, SHA-256 `09d11c8d76189f1c4a0f3c9c957083a4f7627601605a6c05f8c6998ea6ea2f13` (142,935,552 B).
- **Release R72:** `I:\vera\Oreo\target\release\vera20k.exe`, SHA-256 `413f9860b426dc46fe2c17a9e79bb3efc231f3a6d4981b1ec21962bf3de09402` (132,890,624 B). Not rebuilt.
- **Modes (same exe for both peers):**
  - `stock`: no native pack; no `OREO_NATIVE_EXTENSIONS*`; fresh dirs contain only SyncProbe Lua mod.
  - `small`: canonical `OreoPack.FrameOnlyDiverge.dll`, SHA-256 `39e899cf13cb36885dc80cf3e181e09c2a45901a7587500205de0eb4d36c6a28`; `OREO_R69_DIVERGE` absent on both (normal path only: `Frames += 1`, one `[SaveField] long` = 8 B state).
  - `large`: canonical `OreoPack.ObjectExtAdvanced.dll`, SHA-256 `9bcffaf53110bcac41246d06d33f55cbdeb75aefb8fc00509cd299611b45e00e`; both peers; `OREO_OBJEXT_ADV_TRACE` and other trace/preview overrides absent/cleared.
- **Harness:** fresh dirs per run prepared by existing `lua_sync.prepare()` unchanged (`artifacts/lan-dual-r68/prepare-probe-dirs.py`); hidden Vulkan windows; both actual argv `--mod SyncProbe -SPAWN -NOAUDIO -WIN`; `OREO_LUA_SYNC_PROBE=1` per-directory lock; distinct `OREO_LUA_SYNC_LOG`; RAYON 1 host / 4 guest; opposite prepared graphics settings; tracked `match.map`, seed 1215, 127.0.0.1 direct loopback ephemeral ports per run. No CUA/global input.
- **Bound:** requested leave frame **300**; all final runs produced `spawn_result.frames=310` and 311 `sync.jsonl` rows (frames 0..310). Whole-process timing includes both launches through both natural exits (startup, asset/rule load, 311 checksum samples, rendering, shutdown); per-frame figures divide paired whole-process deltas by **311 checksum frames**.
- **Schedule:** for each exe, warmups in order stock→small→large (excluded from statistics), then five measured blocks each containing stock/small/large once in interleaved orders: `[S,m,L]`, `[m,L,S]`, `[L,S,m]`, `[S,L,m]`, `[L,m,S]`. This mitigates monotonic drift and balances positions; it is not a fully randomized experiment.
- **Timing:** `run-bench.ps1` starts one `Stopwatch` immediately before launching host then guest and stops after both exit; timeout 120 s (none hit). CPU is `Process.TotalProcessorTime` (user+kernel) of each own child, summed host+guest after exit. Both children overlap, so CPU sum can exceed wall.

## 3. Validity controls — all final runs passed

- **30 measured + 6 warmups valid; 0 invalid.** Both OS exit codes 0; both `spawn_result.json` `result=quit`, `exit_code=0`, `mode=direct`, source 0/1, `frames=310`, `opponents_left=true`, `reason=null`; host/guest frame counts equal.
- `verify-lan.py equal`: host/guest `before`, Wasm `digests`, and final `checksum` equal for all 311 rows; no truncated tail. No `multiplayer checksum mismatch` lines; no desync.
- **Mute fail-closed:** no `AudioIndex: loaded`, `SFX output buffer:`, `Music track not found:` in either peer's `logs/ra2.log`, stdout or stderr in any final run.
- **Runtime lifecycle:** active cells logged `loaded oreo-pack:<expected>` + preflight 1 planned/1 loaded + `native extensions shutdown: 1 runtime(s) unloaded` + entry shutdown 1; stock logged no `oreo_ext`/pack lines and entry shutdown 0. Large pack ran and matched on both debug G and release R72; no cell dropped.
- **Checksum identity:** each mode produced one identical host/guest `checksum_sha256` across all five measured runs and both exes:
  - stock `568ba59d617a5887f782c1109c440146977fdc696f091efd3b93f94f48d3906a`
  - small `bf9957f1f825814bfe80c4bb15a21188f6e9838553338438b95eace9c28c1525`
  - large `a87567969566371ac9b78ec7ea3b63b590aee527aaa82e403e933d7e39245756`
- **Machine/load:** Windows 10, Intel i5-9600KF, 6 logical CPUs, ~32 GB RAM, ~21.5–21.7 GB free during measured runs. Sampled CPU load before measured runs 0–7% (one `None` WMI sample); post-run samples 2–21% include the just-finished run settling and are not used as a precise load trace. No other benchmark/client workload was launched by this task.
- **Excluded preliminary:** `attempt1-runs-harness-frames-variable/` — first debug/stock warmup ran to normal completion, but the launcher hit a PowerShell case-insensitive variable collision (`$frames` vs `$Frames`) before recording its measurement. Fixed; logs preserved, not counted. No failed measured run.

## 4. Cell summaries (ms; n=5 measured each)

Wall is launch→both-exit elapsed. CPU is summed child user+kernel time.

| Exe | Mode | Wall median | Wall min | Wall max | Wall spread | CPU median | CPU min | CPU max | CPU spread |
|---|---|---:|---:|---:|---:|---:|---:|---:|---:|
| debug G | stock | 18953.924 | 18919.209 | 18999.408 | 80.199 | 20734.375 | 18781.250 | 21156.250 | 2375.000 |
| debug G | small | 18954.775 | 18911.772 | 18979.957 | 68.185 | 19359.375 | 18296.875 | 22703.125 | 4406.250 |
| debug G | large | 18957.818 | 18940.700 | 19082.929 | 142.229 | 20703.125 | 19484.375 | 21171.875 | 1687.500 |
| release R72 | stock | 17702.795 | 17685.336 | 17755.259 | 69.923 | 10750.000 | 10453.125 | 10984.375 | 531.250 |
| release R72 | small | 17686.271 | 17674.235 | 17715.941 | 41.706 | 10781.250 | 10078.125 | 10921.875 | 843.750 |
| release R72 | large | 17674.587 | 17662.432 | 17729.298 | 66.866 | 10531.250 | 10390.625 | 11203.125 | 812.500 |

Debug G is ~1.25 s slower in wall and ~2× in summed CPU than release R72 (debug checks/instrumentation), but within each exe active-vs-stock deltas are far smaller than the gap between builds. Raw measured wall seconds and CPU ms per run are in `summary.json.cells.*.runs`; warmups (e.g. first release stock 19.9566 s cold) are listed separately and excluded.

## 5. Paired stock-vs-active deltas (same measured block, active − stock)

Positive = active slower. Values in ms per twin run; per-frame uses 311 checksum frames. Each row is one block; raw order is recorded in `raw-runs.jsonl`.

| Exe / comparison | Paired wall deltas (5 blocks), ms | Wall median / min / max / spread, ms | Median per frame | Paired CPU deltas (5 blocks), ms | CPU median / min / max / spread, ms | Median CPU per frame |
|---|---|---|---:|---|---|---:|
| debug G small−stock | +41.520, +25.144, +0.851, −33.196, −77.852 | **+0.851** / −77.852 / +41.520 / 119.372 | **+2.74 µs** | +578.125, −1421.875, −828.125, +1546.875, −2062.500 | **−828.125** / −2062.500 / +1546.875 / 3609.375 | −2662.78 µs |
| debug G large−stock | +2.263, +36.725, +3.894, +83.521, +19.957 | **+19.957** / +2.263 / +83.521 / 81.258 | **+64.17 µs** | +1250.000, −234.375, −218.750, +15.625, +234.375 | **+15.625** / −234.375 / +1250.000 / 1484.375 | +50.24 µs |
| release R72 small−stock | −26.301, −31.484, +10.241, +30.605, −68.988 | **−26.301** / −68.988 / +30.605 / 99.593 | **−84.57 µs** | 0.000, +31.250, +468.750, −406.250, −906.250 | **0.000** / −906.250 / +468.750 / 1375.000 | 0.00 µs |
| release R72 large−stock | −40.363, −9.203, −31.875, −10.749, −25.961 | **−25.961** / −40.363 / −9.203 / 31.160 | **−83.48 µs** | −296.875, −78.125, +46.875, +468.750, −593.750 | **−78.125** / −593.750 / +468.750 / 1062.500 | −251.21 µs |

## 6. Does any difference clearly exceed run-to-run spread?

**No — not by a predeclared magnitude test.** For every comparison, the absolute paired median wall or CPU delta is smaller than each of: stock cell spread, active cell spread, and paired-delta spread. Detailed noise values are in `summary.json.pairedDeltas.*.noise` and booleans `wallAbsMedianExceedsAllSpreads` / `cpuAbsMedianExceedsAllSpreads` are false for all four comparisons.

- **Debug G / small:** wall deltas straddle zero (2 positive, 3 negative), median +0.85 ms; CPU deltas straddle zero widely. No detectable cost.
- **Debug G / large:** only signal with all five wall deltas positive. Median +19.96 ms per twin run = +64.2 µs per checksum frame, CPU median +15.6 ms = +50.2 µs/frame. But wall median is 4× smaller than stock wall spread (80.2 ms), 7× smaller than active spread (142.2 ms), and smaller than paired-delta spread (81.3 ms); CPU deltas are mixed-sign with spread 1484 ms. This is **suggestive at best**, consistent with a small active-state/checking cost in the debug build (large pack), not statistically clear in this whole-process design. It should not be quoted as a precise measured overhead.
- **Release R72:** user-facing performance build. Both active modes have negative median wall deltas (−26.3 ms small, −26.0 ms large) within spreads; large wall deltas are all negative but only −9 to −40 ms, likely ordering/cache/scheduling drift rather than a speed-up. CPU medians 0 and −78 ms with large spread. **No release regression signal is resolvable; the data are consistent with zero net whole-process overhead at this resolution.**
- **Why noisy:** whole-process wall is dominated by ~17.7–19.0 s startup/load/render/fixed-cadence match/exit; observed wall run-to-run spreads are 42–142 ms (~0.24–0.75%). CPU sums vary much more (hundreds to thousands of ms) from OS scheduling across two processes/six logical CPUs. Expected SHA/serialization work for 8 B vs ~11 KB state over 311 frames is microsecond-scale per frame; any real cost in the tens of µs/frame is below this design's noise. CPU totals cannot cleanly separate extension hook work from runtime/GPU/asset work.

## 7. Scope, caveats, recommendation

- **Indicative single-host whole-process benchmark only.** Includes native extension hook execution, `state_bytes()` save serialization, SHA-256 fold, and any associated effects on CPU/cache/timing; it does **not** isolate SHA-256 from serialization or hook cost. No production multi-pack, long-match, high-frame-rate, separate-machine, WOL relay, or network-loss benchmark.
- Debug G and release R72 are different builds; compare modes **within** each exe, not debug vs release as an overhead measure. Release R72 is the user-facing performance result; debug G is where extra checks show most.
- Fresh dirs each run, warmups excluded, five balanced measured blocks per cell. Longer runs or larger sample counts would be needed to resolve a ~20 ms debug-scale effect; this timeboxed round stopped at the completed 36-run matrix because deltas were within noise.
- **Recommendation:** report R74 as “no clearly resolvable whole-process active-state overhead on release R72; debug G large pack at most suggests +~20 ms/twin (~64 µs/checksum frame), within spread; no precise per-frame cost claimed.” A definitive microbenchmark would need in-process timing around `state_bytes()` + SHA only (unit/bench instrumentation), not more whole-process runs at this resolution.

## 8. Evidence index / lock

`artifacts/perf-r74/`: `run-bench.ps1`, `summarize-r74.py`, `verify-lan.py`, `benchmark-meta.json`, `benchmark-console.log`, `raw-runs.jsonl` (36 compact records), `summary.json` (cell stats, paired deltas, noise booleans, checksum identities, warmups), `runs/<debug|release>/<stock|small|large>/<warmup|run01..run05>/` with `measurement.json`, `trace-evidence.json`, `launch`/spawn/raw logs/traces/replays. Preliminary harness-only `attempt1-runs-harness-frames-variable/` and `benchmark-console-attempt1-…log` / `benchmark-meta-attempt1.json` preserved and excluded. At close `Get-Process vera20k` empty; **launch lock FREE**. Only this tracked record and ignored artifacts were written; no commits.


## QA R74 独立复核（`artifacts/qa-r74/REPORT.md`）
- **ACCEPT as indicative whole-process benchmark; conservative wording accepted; no Major/overclaim.** QA 独立打开 72 raw `sync.jsonl`：每次 header+311 contiguous frames；host/guest before/digests/final checksum 每帧相等；72 clean shutdown；small/large 各24 peers loaded、stock 0；audio0/mismatch0；三 mode checksum identities unique/stable across peers/exes/repeats。
- 独立重算：36/36 valid（1 warmup+5 measured per cell，6 warmups excluded；1 preliminary harness excluded retained）；debug small−stock +0.851ms(+2.74µs/frame)，debug large−stock +19.957ms(+64.17µs/frame；median < spreads 80.199/142.229/81.258ms；CPU mixed) → not clearly beyond noise；release small−stock −26.301ms、large−stock −25.961ms within noise（非 speed-up）。6 cell medians/min/max/spreads 与 docs 一致；balanced interleaved not randomized；n=5 single host。
- Scope：whole-process includes startup/load/render/hooks/serialization/SHA/shutdown；非 isolated SHA、非 production multi-pack/long-match/WOL/high-FPS；R74 给出指示性边界不证明零成本；D21/D6/save/WOL/D19/D1D12/app68/D4 口径未变。

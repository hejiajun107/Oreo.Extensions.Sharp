# Round 75 — release R72 muted twin LAN: native-state-only mismatch, targeted Escape dismissal and stock control

Date: 2026-12-22 03:09–03:11 (+08). Executor: `lan-dual-r75`, exclusive real-client launch lock after lead “lan GO”. Evidence: `artifacts/round75/release-lan/**` (ignored). No source edits, builds, or commits.

## 1. Outcome

**PASS on release R72.** Both release peers ran the muted hidden direct-loopback twin LAN harness with the same test-only `FrameOnlyDiverge` pack and guest-only `OREO_R69_DIVERGE=1`. Both logged mirrored native-state-only `ChecksumMismatch` at frame 260; real targeted `PostMessageW` **Escape** to each own hidden HWND dismissed the modal on both. Both exited naturally **13/13** as `spawn_result` `disconnected`/`exit_code=13`, frames **260**, with **`killedByHarness=[]`**, held-tail flush/replay_tick261, return to shell/main-menu, native runtime unload 1, entry shutdown 1 and clean shutdown. A subsequent release R72 **stock control** twin run (no native pack, 300 requested frames) exited naturally **0/0**, `quit`/direct/frames310, host==guest trace/checksum, no mismatch, no native runtime lines, entry shutdown 0 and zero audio markers.

## 2. Pins, lock and harness

- **Release R72:** `I:\vera\Oreo\target\release\vera20k.exe`, 132,890,624 B, SHA-256 `413f9860b426dc46fe2c17a9e79bb3efc231f3a6d4981b1ec21962bf3de09402`. Not rebuilt.
- **Pack:** canonical `OreoPack.FrameOnlyDiverge.dll`, SHA-256 `39e899cf13cb36885dc80cf3e181e09c2a45901a7587500205de0eb4d36c6a28`.
- **Lock:** at 03:09:12 +08 verified no `vera20k`/`lan-fault-proxy`; lead confirmed e2e-f-r67 finished and released the lock. Both runs solo; at close no `vera20k`/`lan-fault-proxy` remained. **Launch lock FREE.**
- **Prepared dirs:** fresh `artifacts/round75/release-lan/manual-diverge/{host,guest}` ports 57149/57150 and `manual-stock/{host,guest}` ports 57151/57152, via existing `lua_sync.prepare()` unchanged: SyncProbe Lua mod, tracked `match.map`, seed 1215, separate settings/logs/traces. Requested leave frame 300.
- **Actual argv both peers both runs:** `--mod SyncProbe -SPAWN -NOAUDIO -WIN`, hidden Vulkan windows, `OREO_LUA_SYNC_PROBE=1` per-dir lock, distinct `OREO_LUA_SYNC_LOG`, RAYON 1 host / 4 guest and opposite prepared graphics. No CUA/global input. Diverge: host `OREO_R69_DIVERGE` absent, guest `=1`, both `OREO_NATIVE_EXTENSIONS=<FrameOnlyDiverge>`. Stock: no native extension env/pack.
- **Scripts:** `run-diverge.ps1` SHA-256 `e04640b642e85deae1704ac10b1456d9dd524dd669e690b642385c35c5a1303f` (R70 harness copy, release exe pin changed); `run-stock.ps1` SHA-256 `5f3936a579164fcad7f9e06698bc6eb29f1896f7c44780badbe9febabf12ec7b`; `verify-lan.py` `04acded206674a17913f4fa412b311181f79d4169c705397b0b5917003edbecc`.

## 3. Release R72 diverge + targeted Escape

Launcher exit 0, wall **15.424 s**. Host PID **69368**, guest PID **17184**; both alive at mismatch detection `2026-12-21T19:09:37.0160257Z` (03:09:37 +08).

Verbatim logs at `2026-12-21T19:09:36Z`:
```text
host:  [ERROR vera20k::app::match_runtime::network_failure] multiplayer checksum mismatch for house 0 at frame 260: local 0xea5b3b25, remote 0x7da5c674, history[250] with delay 10
guest: [ERROR vera20k::app::match_runtime::network_failure] multiplayer checksum mismatch for house 1 at frame 260: local 0x7da5c674, remote 0xea5b3b25, history[250] with delay 10
```

Own hidden windows found by PID-scoped `EnumWindows`: host `0x2E50F2E`, guest `0x1070FEC`; both title `VERA20K`, class `Window Class`, **`visible=False`**, client sizes 1024×768 / 1280×720. Only Escape variant sent:

| Side | Own PID/HWND | Input actually posted (`PostMessageW`, all `ok=true`, error 0) | Sent UTC |
|---|---|---|---|
| host | 69368 / `0x2E50F2E` | `WM_KEYDOWN 0x0100` wParam `0x1B` lParam `0x10001`; `WM_KEYUP 0x0101` wParam `0x1B` lParam `0xFFFFFFFFC0010001` | `19:09:37.1049835Z` |
| guest | 17184 / `0x1070FEC` | same Escape down/up messages | `19:09:37.2592459Z` |

Escape variant started `19:09:37.0999993Z`. Both peers exited naturally during the first 8 s observation (`exitedDuringObserve=["host","guest"]`); no Enter/click fallback was posted.

**Natural outcome (no forced kill):**

| Side | OS exit | `spawn_result.json` | Match duration | `opponents_left` | `reason` |
|---|---:|---|---:|---|---|
| host | 13 | `result=disconnected`, `exit_code=13`, `mode=direct`, `source_index=0`, `frames=260` | 8.960 s | false | null |
| guest | 13 | `result=disconnected`, `exit_code=13`, `mode=direct`, `source_index=1`, `frames=260` | 9.074 s | false | null |

`run-result.json`: `detectedMismatch=true`, `overallTimeout=false`, `variantsAttempted=["Escape"]`, **`killedByHarness=[]`**, exits 13/13. `input-evidence.json` records both windows, messages, successful posts, `exited=true`, `spawnResultExists=true`, empty kill list.

Post-input logs on both peers: `Deterministic diagnostic log flushed: 261 ticks -> replays\replay_tick261_1797880177.json`; `Returned gameplay Scenario cursor and header to the multiplayer shell`; `Returned to the shell`; `Main-menu shell chrome atlas loaded`; `External launch result: {"result":"disconnected","exit_code":13,"mode":"direct",...,"frames":260,...,"opponents_left":false,"reason":null,...}`; `oreo_ext native extensions shutdown: 1 runtime(s) unloaded`; `VERA20k extension runtimes shut down: 1`; `VERA20k shut down cleanly`. Host log last write 03:09:37.206, guest 03:09:37.334. Both had logged FrameOnlyDiverge load/preflight `1 runtime(s) planned, 1 loaded, capabilities 0x2 (active)`.

**Trace attribution (`trace-evidence.json`):** `status=diverged_as_expected`; 261 rows each (frames 0..260); frame0 checksums equal; final checksum differs on frames **1..260** (260 rows); `before` and Wasm `digests` equal on all 261 common rows. Host sha `ea7dd5259c3b36940a03f3049d8bba7fb815bfac4365ffab5225439a03b51003` equals normal control host all fields; guest sha `bcd74bfff85cccfabccbfdc985b8d2ffef9b50fb67a7b405c8b1bc26eee86122` differs from normal control from frame1 on 260 frames.

## 4. Release R72 stock control

Launcher exit 0, wall **17.564 s**. Host PID **11000**, guest PID **91580**; both natural exits **0/0**, no timeout/kill. `spawn_result.json` both `result=quit`, `exit_code=0`, `mode=direct`, source 0/1, `frames=310`, `opponents_left=true`, `reason=null`; durations 11.246 s host / 11.247 s guest.

`trace-evidence.json`: `status=equal`, 311 rows (frames 0..310), host==guest `before`/`digests`/`checksum`; both `checksum_sha256=568ba59d617a5887f782c1109c440146977fdc696f091efd3b93f94f48d3906a` (matches R74 release/debug stock identity). No `multiplayer checksum mismatch` lines. Logs: deterministic log flushed 311 ticks → `replay_tick310_1797880205.json`; returned to shell/main-menu; `External launch result` `quit`/0/frames310; **no `oreo_ext`/pack lines**; `VERA20k extension runtimes shut down: 0`; `VERA20k shut down cleanly`.

## 5. Mute / integrity

- Both runs: independent scan of each peer's `logs/ra2.log`, `stdout.log`, `stderr.log` for `AudioIndex: loaded`, `SFX output buffer:`, `Music track not found:` found **none**. Actual argv carried `-NOAUDIO`; selected diverge HWNDs `visible=False`.
- No harness-killed PID in either run. Diverge replays/flush at held tail frame261; stock at frame310. All logs, `sync.jsonl`, spawn results, traces, input evidence preserved.

## 6. Proven / boundaries

**Proven on release R72:** real muted hidden twin direct-loopback LAN with guest-only native `[SaveField]` divergence → mirrored frame260 `ChecksumMismatch` → real targeted hidden-HWND `PostMessageW` Escape → both acknowledge, commit/flush held tail, return to shell/main-menu, naturally exit13 as external `disconnected`/frames260, unload native runtime and shut down cleanly with zero audio markers; stock control on same release exe is equal/clean exit0/no runtime/no mismatch.

**Boundaries:** direct `-SPAWN` returns to main-menu shell and records external `disconnected`/13, not a LAN lobby or `quit`/0; only Escape variant sent (Enter/Space/click not exercised); test-only pack; one host/loopback/map/seed, two peers. **WOL relay/observer/watcher/reconnect and relay `DESYNC` remain untested.** No source edits/builds/commits.

## 7. Evidence index / lock

`artifacts/round75/release-lan/`: `REPORT.md`, `run-summary.json`, `run-diverge.ps1`, `run-stock.ps1`, `verify-lan.py`, `manual-diverge/` and `manual-stock/` with `launch.json`, `run-result.json`, `trace-evidence.json`, `detection.json`, (`input-evidence.json` for diverge), and `host/`/`guest/` containing `sync.jsonl`, `spawn_result.json`, `stdout.log`, `stderr.log`, `logs/ra2.log`, replays/configs. At close `Get-Process vera20k,lan-fault-proxy` empty; **launch lock FREE**. Only this tracked record and ignored artifacts written.

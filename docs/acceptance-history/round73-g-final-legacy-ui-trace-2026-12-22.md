# Round 73（2026-12-22 02:31–02:36）：final exe G 上补齐 legacy×144 与 UI trace 双后端兼容回归

承接 R71（exe G final `09d11c8d…`）与 QA 留下的覆盖边界：R65 legacy 前置旧 pack 与 R64 UI trace 之前只在 D/F 上验证。本轮在 **exe G**（`Oreo\target\debug\vera20k.exe` 142,935,552B mtime 2026-12-22T01:43:57.204611+08 sha **`09d11c8d76189f1c4a0f3c9c957083a4f7627601605a6c05f8c6998ea6ea2f13`**）与 final R71 canonical packs 上复跑，未改源码/脚本/packs/exe，Oreo `d5ecb42` clean。

## 1. Legacy×144 on G（lead 复跑 R65 harness 副本，仅改 exe pin；产物 artifacts/round73/legacy-g）

- 复制既有 `artifacts/legacy-regression-r65/run-legacy-r65.ps1` → `artifacts/round73/legacy-g/run-legacy-g.ps1`，唯一实质改为 pin exe G sha（其余 assertions/window/muted/legacy pack/manifest 相同）；Evidence `-OutDir artifacts/round73/legacy-g/evidence`。保留 exe D 的 R65 原始证据不动。
- Preserved pre-R60 pack `OreoPack.Round47.dll` 1,364,480B sha `923b4e82fde6226a78cce599ed1e35da4a53df10c83e8203cc79978b229335de`；manifest sha `f106195b…`；map `66e4edc6…`；180 ticks；hidden `-SPAWN -NOAUDIO`；audio markers absent。
- **games 阶段 exit0 `RESULT games: ok=True failures=0 notes=0`**（`games-console.log`, `evidence/games-evidence.json`, logs `evidence/logs/*`, `staging.json`）：
  - control PID39392 exit0 8.02s result quit frames180 ending hash **`10455157698139575519`** replay sha `b3f74078734463b68584771cfd3814e276dfbad53413c2fb08286067f9fac3e6` extLines=0（新 R66/R71 entry shutdown line target 不在脚本 extLines regex 中，control仍0）。
  - explicit（legacy manifest env）PID17140 exit0 8.06s ending **`4759329946972034892`** replay sha **`02cba046962692c21e8b43eb2f085715a0862f87d915fac22e67e77f3ff64a72`** extLines=4（含 R66/R71 shutdown/entry 新行；R65 D 当时为3）。
  - auto-discovery（clean env）PID90384 exit0 7.97s 同 ending `4759329946972034892`、同 replay sha `02cba046…64a72`、extLines=4；加载 `OreoPack.Round47 0.1.0 abi1.0 backend1 components demo.round47.random/demo.round47.scripts`、manifest verified、clean shutdown。
  - 与 R64/R65/R66 D 上 legacy hash/replay 一致（control `10455157698139575519` / pack `4759329946972034892`）；旧 pre-R60 NativeAOT pack 在 G（含 R67 checksum/R71 teardown）仍正常加载并确定性复现。
- **verify 阶段 exit0 `RESULT verify: ok=True cases=6 failures=0`**（`verify-console.log`, `verify-evidence.json`）：control-noext/control-with-ext rejected/etc 六项按 R65 矩阵；control hash `10455157698139575519`、pack `4759329946972034892`，G `exeSha256` actual；replay-verify 真机 CLI 各 exit期望、final_state_hash expected 匹配。
- 未覆盖：其他旧 pack/更旧 bridge/非144B host 新组合、WOL/多人；legacy 输出 extLines 计数变化仅因新 additivity entry teardown 行，非错误。

## 2. UI trace E2E on G 双后端（lead；artifacts/round73/ui-trace-g）

- 使用既有 `client-ui-e2e.ps1 -ExePath G -WorkDir artifacts/round73/ui-trace-g/<Runtime>/work -Ticks 180`（不重建/publish；当前 final native UiOverlay pack `c76466c1…`）。
- **NativeAOT**：exit0 `RESULT: PASS real client UI overlay E2E (runtime=NativeAOT, ticks=180, evidence=trace-level, realInputToggles=1, inputExercised=True, pixelReadback=false)`；console `trace-g/NativeAOT-console.log`、`summary.json` 26,227B。
- **CoreCLR**：exit0 `RESULT: PASS real client UI overlay E2E (runtime=CoreCLR, ticks=180, evidence=trace-level, realInputToggles=1, inputExercised=True, pixelReadback=false)`；`CoreCLR-console.log`、`summary.json` 27,060B。
- 双后端 replay-verify：stock control replay passes stock / rejected under pack；mod replay passes only with matching pack，最终 `final_state_hash=1245166694513018886`（与 R64 trace 相同）；仅 trace-level 兼容回归，非新像素证据。
- 未覆盖：R70 edge-state sample 在 G 上未重跑（F 上已 PASS）；release R72 未跑此 trace。

## 3. 状态
- 本轮只 root docs/ignored artifacts；Oreo `d5ecb42` clean；exe G `09d11c8d…` 未变；release R72 `413f9860…` 未变。Round73 文档 + canonical top 更新；QA 快速复核（如做）见 `artifacts/qa-r73/REPORT.md`。
- 口径：D21 OPEN、D6 PARTIAL、save PARTIAL、WOL relay/observer/reconnect 未测、D19 Hook2/3 OPEN、D1/D12 PARTIAL、app::68 既有失败、D4 11 WAIVED 不新增；legacy×144与UI trace已补到最终G（release只6套件）。

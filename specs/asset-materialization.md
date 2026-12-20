# 资产阻塞的真正原因与修复：sparse-checkout 隐藏了 HEAD 里已有的真实资产

日期：2026-12-20（Round 57 更正 Round 56 的错误结论）

## 更正

Round 56 的 `port-assets.ps1` overlay 是**错误方案，已撤回/删除**。独立 QA 检查发现：

- D19 所说“缺的 48+ 条源资产”**并不是上游没有提供，而是本机 `I:\vera\Oreo` 使用 sparse-checkout（cone）+ skip-worktree 把它们从工作树隐藏了**；
- 这些路径全部是 **git tracked，且 `HEAD:<path>` 里有真实 blob**；`git ls-files -v` 标记为 `S`（skip-worktree）；
- `port-assets.ps1` 把 29 条真实文件替换成了占位/fallback，且因为 skip-worktree 掩盖，`git status` 仍显示 clean；这是不可接受的，也推翻了 Round 56 “资产只存在于 exe / 必须等上游 / 只能占位”的结论。
- 已用 `port-assets.ps1 -Action Restore` 删除 overlay，并把 56 条路径从 `HEAD` 真实恢复（`H`，正常 tracked）：例如 `src/render/fxaa.wgsl` 3531B、`src/render/fonts/NotoSans-VF.ttf` 2,049,096B、`src/render/smaa/area.png` 54,030B、`src/render/live-buildings.png` 8,452,609B、`RenderFilters/LiveBuildingLight.wgsl` 6461B、`.github/release/update-key.pub` 真实 45B blob、`updater-version` 真实内容。
- 无需外部副本、无需占位、无需逆向提取；**真实 shader/字体/PNG/updater 资产就在 git HEAD 里**。

## 正确做法：从 HEAD materialize 真实资产

```powershell
& I:\vera\materialize-assets.ps1                 # 默认 src/、RenderFilters/、RenderAssets/、.github/、docs/zh-CN/、wasm-ext/
& I:\vera\materialize-assets.ps1 -CheckOnly      # 查看还有多少 skip-worktree 资产
```

- 脚本只处理 `git ls-files -v` 中 `S` 且位于选中根的路径；逐条确认 `HEAD:<rel>` 存在真实 blob；若工作树存在不同内容则拒绝覆盖（除非 `-Force`）；分批 `git update-index --no-skip-worktree` + `git checkout-index -f` 从 HEAD materialize；最后校验不再有 `S` 且这些路径 `git status` 无误。
- 不修改任何 blob 内容、不提交占位/外部副本；恢复后 `git status` 只显示实际代码改动，资产文件为正常 `H`。
- 当前已恢复的 56 条编译期资产全部为 `H`（manifest 存档仅作审计：`artifacts/port-isolation-r56/manifest.saved.json`；原 manifest 已随 Restore 删除）。

## 后续边界（Round61 canonical 更新）

- 真实资产已可直接构建/运行，无需再绕过或关闭 FXAA/SMAA/ReShade/live-buildings/GLB 路径；Round57 已实测真实 GUI 启动与渲染初始化。**真实窗口内的 C# 扩展 UI 显示/输入仍未验收**：UI Phase B1（Round60）只是 headless CPU + 真实 Rust 类型，真实 app 的 `MatchState`/`render_frame`/GPU upload+draw pass/redraw gate/pointer+keyboard callsites/teardown 是 R61 待办（R61 进行中，完成后更新）；真实客户端存档/输入/多人/长局/发布性能见 DEVIATIONS.md D3。
- Round 56 的 `client-check.log` 是占位资产下的结果，**不作为真实客户端验收证据**；Round57 已用恢复后的真实资产重新 `cargo check`/`cargo build`/启动验证并记录（见下）。
- **D19 更正（Round57/61）**：D19 文档中“上游缺文件/等上游/缺 48 条编译期资产”的结论对本仓库前提不成立，已撤销。D19 当前为 **PARTIAL**：资产/构建/环境阻塞已撤销，仍 OPEN 的只是 Hook 2 `ScenarioStart` / Hook 3 `ScenarioEnd` 的 schema、engine callsite 与生命周期/确定性测试语义缺口。见 [DEVIATIONS.md](../DEVIATIONS.md) 顶部“更正（Round 61）”块、D19 行与 [ledger-correction-r61-2026-12-20.md](../docs/acceptance-history/ledger-correction-r61-2026-12-20.md)。
- 政策不变：不提交占位/外部副本/逆向提取作为正式资产；真实 shader/字体/PNG/updater 资产来自本仓库 `HEAD`。`I:\Oreo-CnCNet-V2-Fix2-Full-Win64` 仅作真实运行/参考环境。

## Round57 实测结果（真实资产构建/启动；历史记录）

- 真实资产恢复后（无 overlay、无 guards、无 render/app 源码改动）：`cargo check --bin vera20k --offline` PASS（7m15s）；`cargo build --bin vera20k --offline` exit0（28m06s，142,676,480B，SHA256 8308126b…b5869d），二进制含真实 FXAA WGSL/NotoSans/SMAA，无占位标记。
- 真实 exe CLI：`--version` / `--probe --version` / `--probe` / `--check-language en` / `--generate-map` / `--check-game-data` 全部 exit0（德语报告 exit1 为预期不完整）；retail 根必须是 `…\Oreo\Game\Data`（含 ra2md.mix）。
- **真实 GUI 启动 PASS**：`vera20k.exe -WIN -NOAUDIO`，真实 Vulkan RTX2060/2560x1440、真实字体与 GAME.FNT、20 归档、rulesmd/artmd 561 objects、真实 QGR WGSL IndexedNeoBloom、Skirmish chrome、clean shutdown；无 panic/wgpu/shader/asset/font 失败。
- 边界：仅进程级启动/日志，无 UI 自动化/截图/输入/对局/音频验收；扩展 loader 符号在 exe 中但尚未在真实客户端帧内加载 pack。证据 `artifacts/port-client-r57/REPORT.md`、`docs/acceptance-history/port-client-r57-2026-12-20.md`。

## Round58–60 续证（真实客户端内扩展自动发现/执行；canonical 证据索引）

- **Round58**：未修改的真实 `vera20k.exe`（142,676,480B，SHA-256 `8308126b…b5869d`）以 `-SPAWN` 隐藏窗口跑 180 帧离线遭遇战（1 人类+1 AI，debug exe）；不设 `OREO_NATIVE_EXTENSIONS*`，从隔离 `Mods/<Mod>/extensions/manifest.json` 自动发现、校验并加载 Round47/TypedIni/ObjectExt 三份 NativeAOT C# pack，三者均改变最终 hash；同 exe `--replay-verify` 仅随匹配 pack 逐位复现；`Pack.Damage` 日志见逐帧托管回调。报告 `docs/acceptance-history/client-ext-e2e-r58-2026-12-20.md`、`round58-build-opt-client-e2e-2026-12-20.md`；`artifacts/client-ext-e2e-r58/REPORT.md`、`artifacts/round58-build-and-test.log`。注意：Round58/59 脚本当时只传 `-SPAWN` 未静音，Round60 已修正，见下。
- **Round59**：`ClientProbe` NativeAOT 与 CoreCLR 在真实客户端记录权威 `House.Credits` 180 帧账本（5000→5003→5008，net +8）与自动 `ProbeTechnoExt` 多 handle put/created/update/remove、逐对象计数；双后端最终 hash（`16429511052389684584`；control `12569771752959507650`）、replay 字节与 203 行规范化探针文本一致。报告 `docs/acceptance-history/client-probe-r59-2026-12-20.md`、`round59-qa-f1-client-probe-ui-design-2026-12-20.md`；`artifacts/client-probe-r59/summary.json`。
- **Round60**：两真实客户端脚本改为 `-SPAWN -NOAUDIO` 并 fail-closed 断言日志无 `AudioIndex: loaded`/`SFX output buffer:`/`Music track not found:`；muted NativeAOT/CoreCLR probe（`artifacts/round60-client-probe-audio-check.log`、`round60-client-probe-audio-check-coreclr.log`）与 muted Round47 ext E2E（`artifacts/round60-client-ext-muted-check.log`）均 PASS；`build-and-test.ps1` → `ALL BUILD AND PROBE CHECKS PASSED`（`artifacts/round60-build-and-test.log`）；`test-engine.ps1 -Full` → core lib 6540 passed / 11 WAIVED failed / 605 ignored = 7156 + integration 4 → 合并 6544 passed / 11 failed / 605 ignored = 7160 total（`artifacts/round60-test-engine.log`）。报告 `docs/acceptance-history/round60-ui-phaseb1-build-split-audio-2026-12-20.md`。
- **边界**：`-SPAWN` 隐藏窗口、debug exe、`-NOAUDIO`、1 人类+1 AI、180 帧、无人为键鼠输入/CUA、无存档读档流程；不等于完整零售 GUI/联机/长局/发布性能/UI 视觉验收。真实窗口 UI 渲染/输入待 R61 UI Phase B2。

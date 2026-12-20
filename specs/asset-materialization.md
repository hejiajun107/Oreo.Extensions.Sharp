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

## 后续边界

- 真实 GPU/UI/字体排版验收现在可以直接用真实资产构建/运行，无需再绕过或关闭 FXAA/SMAA/ReShade/live-buildings/GLB 路径；仍需在真实机器上实测启动/渲染/输入。
- Round 56 的 `client-check.log` 是占位资产下的结果，不作为真实客户端验收证据；Round 57 会用恢复后的真实资产重新 `cargo check`/`cargo build`/启动验证并记录。
- D19 文档中“上游缺文件/等上游”的结论对本仓库的前提不成立；历史文档已加更正注记，正式结论以本文件与 Round 57 实测为准。

## Round57 实测结果

- 真实资产恢复后（无 overlay、无 guards、无 render/app 源码改动）：`cargo check --bin vera20k --offline` PASS（7m15s）；`cargo build --bin vera20k --offline` exit0（28m06s，142,676,480B，SHA256 8308126b…b5869d），二进制含真实 FXAA WGSL/NotoSans/SMAA，无占位标记。
- 真实 exe CLI：`--version` / `--probe --version` / `--probe` / `--check-language en` / `--generate-map` / `--check-game-data` 全部 exit0（德语报告 exit1 为预期不完整）；retail 根必须是 `…\Oreo\Game\Data`（含 ra2md.mix）。
- **真实 GUI 启动 PASS**：`vera20k.exe -WIN -NOAUDIO`，真实 Vulkan RTX2060/2560x1440、真实字体与 GAME.FNT、20 归档、rulesmd/artmd 561 objects、真实 QGR WGSL IndexedNeoBloom、Skirmish chrome、clean shutdown；无 panic/wgpu/shader/asset/font 失败。
- 边界：仅进程级启动/日志，无 UI 自动化/截图/输入/对局/音频验收；扩展 loader 符号在 exe 中但尚未在真实客户端帧内加载 pack。证据 `artifacts/port-client-r57/REPORT.md`、`docs/acceptance-history/port-client-r57-2026-12-20.md`。

# 移植期资产隔离（Port-asset isolation，本地实验通道）

日期：2026-12-20
触发：D19 缺的 48+ 条 root client 编译期资产不应阻塞扩展层移植/集成验证；用户要求先把资产隔离，不要让其阻塞移植。

## 结论

**可以隔离，且已实现本地可逆的 port-assets overlay**（`I:\vera\port-assets.ps1`）。它只在本地工作树缺文件时补位，并记入 `artifacts/port-assets/manifest.json` 与临时 `.git/info/exclude`，不污染提交、不冒充正式资产。真实发布/渲染/字体/更新器验收仍必须换回原始上游资产。

## 缺失资产实际构成（扫描 `Oreo/src` 静态 `include_*`）

| 类别 | 数量/内容 | 影响 |
|---|---|---|
| ReShade/后处理 WGSL + RenderFilters | 约 26 个 include 目标（7 个滤镜在 Full-Win64 `Game/RenderFilters` 有合法外部副本；`LiveBuildingLight.wgsl` 不在本地安装）+ `docs/zh-CN/reshade-wgsl.md` | 可选后处理滤镜；port 模式关闭 |
| FXAA/SMAA | `fxaa.wgsl`、`smaa/{blend,edges,weights}.wgsl`、`smaa/{area,search}.png` | 可选抗锯齿；port 模式关闭 |
| live buildings 光照 | `live-buildings.png` | 可选 live-lighting；port 模式关闭 |
| `model_resolve.wgsl` | 1 个（GLB supersampling 模型解析） | 不是滤镜；用于 GLB 解析/渲染路径，port 模式避免该路径或保持占位 |
| 字体 | `NotoSans-VF.ttf` + 20 个 Noto 语言字体（`src/render/fonts`） | 所有 UI 文本都要用；不是可忽略的“装饰”。Full-Win64 `Game/languages` 有 20 个 Noto 字体，唯独没有 `NotoSans-VF.ttf` |
| updater/test/docs | `.github/release/update-key.pub`、`updater-version`、`windows/test-language-german.csf`、macOS `title_bar_logo*.png`、reshade 文档 | 更新器/测试/平台专用；更新公钥占位无效、fail-closed |

因此“只是几个滤镜字体”**部分正确**：核心模拟、扩展 loader/脚本、大部分渲染管线不依赖它们；但字体影响全部文本布局，`model_resolve.wgsl` 是模型解析路径，缺失更新的签名密钥不能伪造。隔离通道能解除**编译/移植阻塞**，不代表这些资产的视觉/更新语义已完成。

## 使用

```powershell
& I:\vera\port-assets.ps1 -Action Apply      # 只补缺失文件；已存在的真实资产永不覆盖
cd I:\vera\Oreo
cargo check --bin vera20k --offline          # port 编译检查
& I:\vera\port-assets.ps1 -Action Restore    # 仅删除 manifest 中哈希匹配的文件
```

- `-Action Status` 显示 overlay 条目。
- 默认 `-RepoRoot I:\vera\Oreo`、`-ExternalAssetsRoot I:\Oreo-CnCNet-V2-Fix2-Full-Win64\Oreo\Game`。
- 外部副本：本地安装 `RenderFilters` 的 7 个 WGSL、`languages` 的 20 个 Noto 字体（port-only，不进仓库/不作为正式来源）。
- `NotoSans-VF.ttf`：本地 `C:\Windows\Fonts\segoeui.ttf`（或 arial）作为编译/移植 fallback；**字体 metrics/排版与生产 Noto Sans 不同**。
- 占位：`RenderFilters/LiveBuildingLight.wgsl` 与 18 个 render WGSL → 共 **19** 个带 `PORT-ISOLATION PLACEHOLDER` 头的文本；5 个 PNG → 1×1 透明 PNG；updater 公钥 → 无效占位字符串；updater-version → `0.0.0-port-isolation`；文档 → 占位 markdown；German CSF → 空测试夹具。
- 所有补位路径加入 `Oreo/.git/info/exclude` 的临时块；`git status` 保持干净；`Restore` 按 manifest 的 SHA-256 校验后删除，若用户换成真实文件则保留并报告。

## 边界（必须保留）

1. **不是正式资产来源**：不修改仓库文件、不逆向提取；外部副本仅来自本机安装的合法副本用于 porting；正式构建/发布必须用完整上游源码资产（D19 决定不变）。
2. **不是真实渲染验收**：占位 WGSL 没有真实 entry points/逻辑；port 模式必须禁用 ReShade/FXAA/SMAA/live-building/GLB supersampling 等可选路径（若引擎初始化默认启用某些滤镜，需要设置关闭/新增 port 开关，另行验证）。占位 PNG 不是 SMAA 查找表/live 图集。
3. **不是真实字体验收**：fallback 字体只保证编译与基本启动；排版/多语言覆盖/原始 GAME.FNT 填充仍以真实 Noto 包为准。
4. **不是 updater 验收**：占位公钥无效，updater 应 fail-closed；不能用于发布/更新测试。
5. 真实游戏本体 UI/GPU/输入 Phase B 的最终验收仍需原始资产；此通道只用于移除移植期间的编译阻塞、推进扩展层/游戏本体集成开发。

## 实测验证

- `port-assets.ps1 -Action Apply`：**56** 个条目（20 external-font-copy、7 external-renderfilter-copy、1 local-system-font-fallback、1 placeholder-markdown、5 placeholder-png-1x1、1 placeholder-test-fixture-empty、1 placeholder-updater-key-invalid、1 placeholder-updater-version、**19 placeholder-wgsl**；`artifacts/port-isolation-r56/apply.log`）；`Oreo git status` 仍干净。
- `cargo check --bin vera20k --offline`：**exit 0，`Finished dev profile ... in 3m 23s`**（`artifacts/port-isolation-r56/client-check.log`）——隔离后 root client（含 `app`/`render`/`ui`/`audio`/loader 调用方）编译检查通过，证明缺失的编译期资产是此前的编译阻塞点；仅有既有 dead-code/unused 警告及 Windows resource 图标/版本资源警告。未做链接、真实窗口/GPU 渲染或字体排版验收。
- overlay 当前保持 applied（Oreo `git status` 仍干净，56 个文件记于 `artifacts/port-assets/manifest.json`）；下一轮可直接 `cargo build --bin vera20k --offline` / 启动 port-mode 客户端推进集成；不需要时 `& I:\vera\port-assets.ps1 -Action Restore`。

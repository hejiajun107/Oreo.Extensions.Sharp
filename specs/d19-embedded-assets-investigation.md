# D19 / Full-Win64：Oreo.exe 中缺失资产的来源调查（历史调查；结论已于 Round57/61 更正撤销）

> ## 当前结论（Round61 canonical，2026-12-20；优先于下文全部历史内容）
>
> - **D19 的“client 缺 48 条编译期源资产 / 等上游完整源码或嵌入资产”前提已撤销（事实错误，不是延期）**：这些文件全部是 **git tracked、在 `HEAD` 中有真实 blob，只是被 sparse-checkout/skip-worktree 从工作树隐藏**（56 条编译期路径 `git ls-files -v` 为 `S`）。Round57 已用 `materialize-assets.ps1` 从 `HEAD` 恢复真实内容，无占位/外部副本/逆向；Round56 的占位 overlay（曾误覆盖 29 条真实资产）已全部撤回。详见 [asset-materialization.md](asset-materialization.md)。
> - **真实客户端已构建、启动并运行扩展**：Round57 真实资产恢复后 `cargo build --bin vera20k --offline` 成功（28m06s），真实 `vera20k.exe` 142,676,480B（SHA-256 `8308126b…b5869d`）并以 `-WIN -NOAUDIO` 完成真实 GUI 启动（RTX2060 Vulkan 2560×1440、真实 rulesmd/artmd/字体/GAME.FNT/21 归档、clean shutdown）；Round58–60 以 `-SPAWN -NOAUDIO` 在未改真实客户端中自动发现/加载/执行多类 C# pack（Round47、TypedIni、ObjectExt、Damage、ClientProbe NativeAOT/CoreCLR），权威 credits 账本与自动对象状态可观测、双后端一致。证据：`docs/acceptance-history/port-client-r57-2026-12-20.md`、`client-ext-e2e-r58-2026-12-20.md`、`client-probe-r59-2026-12-20.md`、`round60-ui-phaseb1-build-split-audio-2026-12-20.md` 及 `artifacts/port-client-r57/`、`artifacts/client-ext-e2e-r58/`、`artifacts/client-probe-r59/`、`artifacts/round60-client-*` 日志。
> - **D19 当前状态：PARTIAL**。资产/构建/环境阻塞已撤销；仍 OPEN 的只是真实语义缺口——Hook 2 `ScenarioStart` / Hook 3 `ScenarioEnd` 仍无 schema `hooks[]`/engine callsite，缺生命周期语义、callsite 与真实帧/确定性测试。见 [DEVIATIONS.md](../DEVIATIONS.md) 顶部“更正（Round 61）”块、D19 行与 [ledger-correction-r61-2026-12-20.md](../docs/acceptance-history/ledger-correction-r61-2026-12-20.md)。
> - **下文（2026-12-18 调查）仅作历史记录**：其中“仍需上游提供编译期源文件”“建议从 exe 提取或使用 Full-Win64 外部副本补缺”“D19 的源码资产缺口”等判断均已被 Round57/61 撤销，**不得作为当前计划、阻塞理由或资产来源依据**。保留其技术分析（include_* 机制、PE `.rdata` 观察）仅供溯源；不得用逆向提取替代仓库中已有的真实资产。

日期：2026-12-18  
调查对象：`I:\Oreo-CnCNet-V2-Fix2-Full-Win64\Oreo\Game\Oreo.exe`  
SHA-256：`0c412d1539cbc5b64759eab24c0f7c7f826dfb7cc892bc79fcc307b2214bd151`（105,671,168 bytes）

## 结论（2026-12-18 历史判断；资产“缺口”部分已被 Round57/61 撤销）

**不是 .NET 程序集资源，也不是在 Rust 代码里把 shader/图片逐字硬编码成逻辑；它们是源码资产通过 Rust `include_str!` / `include_bytes!` 在编译期静态嵌入可执行文件的 `.rdata`（只读数据）中，另有字体等静态数据也从源码目录在编译期嵌入。**

> 历史说明：以下对 exe 内嵌机制的技术观察保留；但“这些文件是源码构建资产缺口、需上游/外部副本提供”的当时结论已被撤销——真实源文件一直在本仓库 `Oreo` 的 `HEAD` 中，仅被 sparse-checkout/skip-worktree 隐藏。见顶部 canonical 更正。

`Oreo.exe` 是 **PE32+ x86-64 原生 Rust 可执行文件**（FileVersion 0.4.7、ProductName VERA20k）：

- PE 数据目录没有 `CLR_RUNTIME`（无 .NET 托管程序集/ManifestResource）；
- 真正的 PE `.rsrc` 只有约 120 KB，资源类型仅 `RT_ICON(3)`、`RT_GROUP_ICON(14)`、`RT_VERSION(16)`（图标/版本），没有游戏 shader/PNG/字体作为 Windows 资源；
- `.text` 约 76 MB、`.rdata` 约 25.7 MB；嵌入的游戏资产位于 `.rdata` 的静态数据里，而不是 `.rsrc` 资源段。

因此：
- 对 **运行期的 D3/D4**：这些缺失文件很多并不需要从磁盘读取，`Oreo.exe` 自己已经带着对应字节，可以运行；
- 对 **编译 client 的 D19**：`rustc` 在编译时仍然必须读到 `src/render/...` 等原始源文件，exe 中已有的编译结果不能自动替代 `include_*` 的输入文件；它们仍是源码构建资产缺口。

## 源码证据

D19 的 47/48 条 missing-asset 基本对应编译期 `include_*`：

- `src/render/antialiasing.rs`：`include_str!("fxaa.wgsl")`、`include_str!("smaa/blend.wgsl")`、`edges.wgsl`、`weights.wgsl`、`include_bytes!("smaa/area.png")`、`search.png`；
- `src/render/live_light.rs:160`：`include_bytes!("live-buildings.png")`；
- `src/render/model_resolve.rs:107`：`include_str!("model_resolve.wgsl")`；
- `src/render/reshade.rs`、`reshade_qgr.rs` 等：`include_str!("reshade_*.wgsl")`、`animation_spill.wgsl`；
- `src/render/text_engine/fonts.rs`：`include_bytes!(concat!("../fonts/", $file))`，且 `build.rs::font_coverage()` 在 build 时读取 `src/render/fonts` 下所有 TTF/OTF/BIN；
- `src/render/reshade.rs` 等处也编译期包含 `../../RenderFilters/*.wgsl`（Full-Win64 外部的 `Game/RenderFilters` 可作为其源码副本来源之一，但需版本一致）；
- `.github/release/update-key.pub`、`updater-version` 也通过 `include_str!` 编入。

## 二进制证据

对 Oreo.exe 的只读检查（`.rdata` 为本调查中的 main data section）：

- 找到原始 WGSL 文本：例如 `@0x5608691` 处有 FXAA 源码注释与 `@fragment`/`@vertex` 代码；`@0x5609495` 处有 SMAA WGSL 端口注释；多个 `@fragment`/`@compute`/`@vertex` 文本块；
- 在 `.rdata` 找到 4 个完整、CRC 校验通过的 PNG，尺寸分别为 256x256、4096x2287、160x560、64x16：
  - **4096x2287**：可视化确认是建筑深度/夜景 atlas，对应 `live-buildings.png`；
  - **160x560** 与 **64x16**：SMAA 标准的 area/search 查找图（尺寸、图像形态均匹配）；
  - 256x256：尚未逐一命名（另 `.rsrc` 中 256x256 是图标）；
- 提取文件保存在 `I:\vera\artifacts\oreo-exe-embedded-assets\`（非仓库源码）。其中：
  - `oreo-exe-embedded-live-buildings.png`（SHA-256 前缀 `3b05e7f2d6259cb5`）
  - `oreo-exe-embedded-smaa-area.png`（前缀 `e450ae401365efbb`）
  - `oreo-exe-embedded-smaa-search.png`（前缀 `2b21c4c2e7f4f386`）

## 字符串搜索为什么容易误导

- 在 exe 搜 `live-building` 只命中一处，内容实际是 **`ares-house-keep-alive-buildings-v1`**（`alive-buildings` 里的子串），不是 `live-buildings.png` 文件名；
- `fxaa`/`smaa` 命中的主要是真实 WGSL 源码文本与 UI/日志文案，文件名本身并非可靠证据；
- include 进来的 PNG 原始字节通常不包含文件名；是否有文件名/字符串不能用来判断有没有内嵌；
- 真正可靠的证据是 `include_str!/include_bytes!` 源码 + PE 的 `.rdata` 实际内容 + PNG/WGSL 字节结构。

## 对 D3/D4 与 D19 的实际含义（历史；当前口径以顶部更正与 DEVIATIONS.md 为准）

- **D3/D4**：Full-Win64 的 Oreo.exe 已含这些编译期资产，只要 Game 数据/地图/零售运行所需文件齐全，可用它做真实运行与回归验证；这需要实际启动客户端/对局验证，不能仅从文件存在推断。
- **D19**：缺的是**编译 client 所需源码文件的原字节**，以及 Hook 2/3 的 schema/callsite。Full-Win64 最多能提供：
  - `Game/languages` 的 20 个 Noto 字体（可补 `src/render/fonts` 的大部分缺口；但 `NotoSans-VF.ttf` 不在这 20 个里，仍需原文件或从 exe 取证）；
  - `Game/RenderFilters/*.wgsl` 7 个滤镜 shader（与源码 include 需要匹配版本/字节）；
  - `Game/RenderAssets/reshade-shaders/Textures` 3 张贴图（运行时 ReShade 资源）；
  - 这些都不能替代 `fxaa.wgsl`、SMAA WGSL/PNG、`model_resolve.wgsl`、`live-buildings.png`、`animation_spill.wgsl`、reshade 公共/滤镜 WGSL、字体等编译期源文件集合。
- 理论上可从 exe 提取部分原始 WGSL/PNG 字节（本调查已提取 PNG），但**不建议把逆向提取当作 D19 的正式来源**：需要精确还原每个文件边界/尾部字节、版本必须与源码树一致；`build.rs` 还会把源码资产纳入 network-build 身份哈希；且涉及资产来源/许可/可重复构建问题。应把 Full-Win64 当作 D3/D4 运行环境，而非 D19 源码资产替代品。

## 建议（历史，已撤销；不得据此从 exe 提取或补占位）

> 以下 2026-12-18 建议已被 Round57/61 取代：真实资产由 `materialize-assets.ps1` 从 `HEAD` 恢复；D3 的真实资产构建/启动与真实客户端 E2E 已由 Round57–60 完成（仍为 PARTIAL，缺存档/输入/联机/长局/发布性能等）；D19 仅剩 Hook 2/3 语义缺口。

1. D3/D4：先以 Full-Win64 作为真实运行/回归环境验证（保留“合成快照 ≠ 真实对局”的边界）。
2. D19：继续通过完整源仓库/原作者资产取得缺失的编译期源文件；不要继续在公开上游分支盲搜（已穷尽）。
3. 若需临时本地解锁 client 编译：优先使用 Full-Win64 的合法外部副本（字体/RenderFilters/RenderAssets）补缺，对仅存在于 exe `.rdata` 的少量资产做明确标注的实验性提取，并把结果当作临时验证而非正式提交资产。
4. Full-Win64 不能替代 D19 的 Hook 2/3 引擎 callsite/生命周期测试；那部分仍需在可编译 client 的完整源码环境中实现。

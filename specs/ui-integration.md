# C# UI 接入 Oreo 现有 UI / 渲染 / 输入路径（D1 设计草案）

> 状态：设计草案（对应 `DEVIATIONS.md` D1 / D12）。外部复核结论已采纳：**冻结独立 `UiFramework` / `UiSoftwareRenderer` 作为可行性原型，不再扩面**；M3 的正式实现必须复用 Oreo 现有 `[VeraUI]` 节点树、状态模板、`HudPaint`/GPU draw 管线和输入路由。
>
> 现有 SDK 原型（`extensions/src/Oreo.Extensions.Sdk/UiFramework.cs`、`UiSoftwareRenderer.cs`、`CoreClrHost` 预览）仅保留作确定性 UI 逻辑/预览测试，不进入 Oreo 实际渲染路径。

## 1. 目标与不变量

- C# 扩展定义 UI（节点、状态、文本、图片引用、点击/键盘语义）时，不自带渲染器、不创建第二套 UI 树；
- 节点最终存在于 `vera20k_gui::Gui`（或与 `[VeraUI]` 相同的 retained UI 结构），绘制走 `HudPaint`/`SpriteInstance`/现有 draw passes；
- 输入由 Oreo 现有输入路由命中测试后，把事件交给对应 C# 节点回调；
- 模拟状态（`ext_native`/组件/脚本）与展示状态（UI 节点/绘制/输入）分离；UI 不进入 `Simulation` 哈希，除非显式选择的 UI 状态需要存档（MVP 不存档，与 RFC10 客户端模块一致）。

## 2. 三层映射

### 2.1 数据模型

| C# 原型 | Oreo 目标 |
|---|---|
| `UiNode`（Name/Rect/Text/Layer/Visible/Enabled/Children/Interactive/Focusable） | `Gui` 节点（`Name`、`Rect`、`Label`、父子/层级、`Visible`、`Enabled`）或 `[VeraUI]` 布局 part |
| `UiStateTemplate` / `UiState`（Normal/Hover/Pressed/Disabled） | Oreo 现有按钮状态/主题（`ButtonLook`、`SidebarChrome`、填充/文本色） |
| `OnClick` | 按钮命令/`ClientEvent` 风格点击回调（由 UI bridge 转到 C#） |
| `UiInput`/`UiInteraction` | Oreo 的指针/键盘命中测试与焦点状态（C# 侧不再自行 hit-test） |
| `UiDrawList` | `HudPaint` 生成的 `SpriteInstance`/runs（由 Oreo draw pass 提交） |
| `UiSoftwareRenderer`（PPM） | **仅测试/预览**；正式输出走 GPU 绘制管线 |

### 2.2 渲染

- 画布坐标系使用 Oreo 渲染像素/屏空间（`screen` rect、`HudSpace`）；
- 矩形/文本/图片等命令映射到 `render::hud_paint` 的 `Material::{Solid,Glyphs,Pictures,...}` 与 `SpriteInstance`；
- 层序沿用 Oreo 现有 UI layer（sidebar/battlefield overlays/chrome/render passes），不新开独立 GPU pass；
- 图片/SHP/PCX 资产通过现有 `AssetManager`/`UiPictures` 解析，C# 只传资产名。

### 2.3 输入

- 指针：Oreo 现有 `pointer_moved`/`pointer_button`/UI 树命中测试决定 hover/press/release；命中到 C# 节点时生成 UI 事件；
- 键盘：使用 Oreo 现有焦点/热键处理；`Tab`/`Enter` 等可配置为焦点导航与激活（当前 SDK 已原型化 `Focusable`/Tab/Enter 语义）；
- 事件以有序队列形式交付 C#，在下一模拟 tick（或 render frame 同步阶段）处理；C# 回调只修改 UI 状态/发 Host Action，不直接绘制。

## 3. 传输与 ABI 方案（待实现）

复用 Oreo wasm 客户端模块已有的节点/绘制协议（`wasm-ext` 的 `client_node_*` / `PaintCmd` 布局，RFC 0001 附录）作为桥接载荷，避免另造一套 UI 语言：

1. **Host API 增加 `ui` 回调**（`OreoHostApi` 72 → 80 字节，或独立 `OreoUiApi` 指针/表，优先评估独立表以减少 ABI 震动）：
   - `op=Submit`：提交/更新节点树（增量 create/update/remove，节点 id 稳定）；
   - `op=PollInput`：取回待处理输入事件（pointer/key/focus）；
   - `op=QueryScreen`：屏幕尺寸/DPI/字体度量；
2. **引擎侧 UI bridge**（建议位于 app 层，UI 线程）：
   - 把 C# 节点映射到 `vera20k_gui::Gui` 节点/现有样式；
   - 在 `ui_modules::paint`/`render` 的同一帧阶段构建 `HudPaint` 并提交到现有 draw pass；
   - 在现有指针/键盘入口把事件路由给 C# 节点并回填 `PollInput` 队列；
3. **线程边界**：C# 组件在模拟线程执行；UI bridge 在渲染线程执行；只通过无锁/有界队列交换 `Submit`/`PollInput` 消息，禁止跨线程持有世界引用。
4. **MVP 可先单线程**：在 headless/测试路径中由测试驱动 `Submit`+`PollInput`，验证节点树→paint 命令与命中结果一致。

## 4. 分期落地

### Phase A（无 GPU 的桥接验证）

1. 定义 `ui` 载荷格式（与 wasm client 节点操作对齐）；
2. SDK 新增 `UiBridge`：把 `UiNode`/`UiStateTemplate` 映射为 submit 命令，把输入事件映射到 `UiInteraction`；
3. 在 Oreo Rust 侧实现 **headless UI bridge 测试**：构造节点 → 生成与 `UiTree`/`UiModules` 相同的 `Gui` 节点与 paint 命令 → 模拟指针点击/`Tab`+`Enter` → 断言状态/点击结果；
4. 此阶段不修改实际 GPU draw pass，只验证数据模型/协议一致性。

### Phase B（真实渲染/输入接入）

1. `AppState`/`MatchState` 增加 extension UI 源（类似 `ui_modules` 的可选内容）；
2. 在现有 `paint::build`/`draw_passes` 的层中绘制 C# UI 节点；无扩展时零开销；
3. 在 `pointer_moved`/`pointer_button`/键盘入口接入命中与事件队列；
4. `CoreClrHost` 的独立 `UiSoftwareRenderer` 仅保留为预览/单元验证工具，不参与正式对局。

### Phase C（可选）

- 节点样式与 `[VeraUI]` 布局/主题完全统一；
- 若 UI 状态需要存档，按 RFC10 客户端模块原则作为可重建展示状态处理（不写入模拟快照）。

## 5. MVP 验收切片

- 场景：C# 扩展提交一个面板 + 标题文本 + 一个 Toggle 按钮（使用与 `CoreClrHost` 原型相同的节点/状态语义）；
- 断言：
  1. 提交节点树后，Oreo UI 树中出现对应节点/文本（headless 断言或 draw 命令快照）；
  2. 指针 hover→press→release 命中按钮后，C# 收到点击并更新文本 `Toggle`→`Toggled`；
  3. `Tab`/`Enter` 键盘路径得到相同结果；
  4. 无扩展时 Oreo 原渲染/输入路径无变化（零开销路径仍生效）。

## 6. 待决策问题

- UI 桥接放在 app 层（推荐）还是 `sim::ext_native` + app 协作；
- 独立 `OreoUiApi` 表 vs 扩展 `OreoHostApi`（ABI 震动最小化）；
- 节点 id 生命周期与多组件/多 pack 命名空间（需与公共命名迁移 D17 一并考虑）；
- C# UI 是否允许在 render frame 之外修改，以及修改合并/双缓冲策略；
- 输入事件时序（模拟 tick 之前/之后）与确定性要求（UI 不应影响模拟哈希）。

## 7. 与现有偏差的关系

- D1：本文件给出映射与分期方案；**真实渲染/输入接入仍未实现**，状态仍为 `OPEN`；
- D12：SDK 已原型化 hover/press/click、Focusable、Tab/Enter、`Focused`；正式输入路由依赖本文件的 Phase B；
- D16：`UiFramework` 与 `GameObject`/协程同为 preview helper，不继续扩展独立能力；
- D17：本文件涉及的新公共类型（如 `UiBridge`）应避免新增 `Oreo*` 前缀，等待项目定名。

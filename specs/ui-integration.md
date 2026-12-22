# C# UI 接入 Oreo 现有 UI / 渲染 / 输入路径（D1 设计 + Phase A 切片）

> **Round61 canonical UI status（2026-12-20，优先于下文 Phase A/设计期历史叙述）**：**D1/D12 = PARTIAL；不再有上游/extension-enabled/缺资产阻塞。** 真实 debug client 已存在：Round57 从 `HEAD` 真实资产构建并启动 `vera20k.exe`（142,676,480B，RTX2060 Vulkan），Round58–60 以 `-SPAWN -NOAUDIO` 在真实客户端跑 180 帧扩展 E2E。UI 方面：**Round60 Phase B1 已完成 headless CPU + 真实 Rust 类型**——HostApi 112→144B（`UiSubmit`/`UiPollInput`/`UiReset`/`UiScreenInfo`@112/120/128/136，`OreoUiScreenInfo`16B，`HostCapabilityUiV1`）、严格 VUI1 decoder/Events codec、有界 owner mailbox（256 frames/4MiB/64KiB frame/256 events/64 poll）、`app/ext_ui::ExtUiHost` 将 diff 事务应用到真实 `Gui` 节点（`vera20k_gui` 新增 `Layer::Extensions`/`Origin::External(4)`）并经真实 `HudPaint::build_from` 生成 Solid/BitFont runs、pointer/focus/Tab/Enter/Escape/picture_key/render_frame lifecycle、C# guarded `UiHost`/`UiOverlayDemo`/`Pack.UiOverlay`+CoreCLR；证据：client app `app::ext_ui` **15/15**、core wire+mailbox **20/20**、独立 `ui-abi-r60` harness **395/395**、`artifacts/ui-phaseb-r60/`、`artifacts/ui-abi-r60/`、`docs/acceptance-history/ui-phaseb-r60-2026-12-20.md`、`ui-phaseb-abi-r60-2026-12-20.md`、`round60-ui-phaseb1-build-split-audio-2026-12-20.md`。**R61 Phase B2（进行中）**才做真实 app 接线：`MatchState` 持有 `ExtUiHost`、`App::render_frame` 调用、renderer 上传 `host.hud().instances()` 到真实 GPU buffer 并记录/绘制 Solid+Glyphs runs（module Overlay 后、tooltips/modals 前）、`picture_key` 折入 `StillFrame::Battlefield`/禁用 still 跳过/redraw gate、真实 pointer+keyboard input callsites（normal+replay/observer）、teardown/leave/pause/menu/loading 清理、真实 `-SPAWN -NOAUDIO` UiOverlay probe + stock control + trace/可选 readback。**通过前不得声称 C# UI 已在真实游戏窗口显示或接收输入；D1/D12 保持 PARTIAL。** 当前 canonical 状态见 [DEVIATIONS.md](<I:/vera/DEVIATIONS.md>) D1/D12 行与 [ledger-correction-r61-2026-12-20.md](<I:/vera/docs/acceptance-history/ledger-correction-r61-2026-12-20.md>)；下文 §3–§7 的 Phase A/设计期“未完成/OPEN”均为历史记录。

> 状态（2026-12-19，含 Round 44 QA m4/m5/m6/n2 修复）：**D1 仍 `OPEN`，D12 仍 `PARTIAL`**（对应 `DEVIATIONS.md` D1 / D12）。真实 Oreo `[VeraUI]`/`Gui` 节点树、GPU `HudPaint`/draw pass、真实输入路由仍未接入；本文档 §3–§5 记录已落地的 **Phase A 纯托管 headless bridge 切片**（协议 + SDK `UiBridge` + 参考 host + 116 项无 GPU/无桌面自检）以及仍未完成的 Rust/引擎侧工作。
>
> 外部复核结论保持：**冻结独立 `UiFramework` / `UiSoftwareRenderer` 作为可行性原型，不再扩面**；本轮未修改 `UiFramework.cs`、`UiSoftwareRenderer.cs`、`CoreClrHost/Program.cs` 或 `Oreo/**`。M3 正式实现仍必须复用 Oreo 现有 `[VeraUI]` 节点树、状态模板、`HudPaint`/GPU draw 管线和输入路由；Phase A 的参考 host 只是可验证协议模型，不是 Oreo 引擎。

## 1. 目标与不变量

- C# 扩展定义 UI（节点、状态、文本、图片引用、点击/键盘语义）时，不自带渲染器、不创建第二套 UI 树；
- 节点最终存在于 `vera20k_gui::Gui`（或与 `[VeraUI]` 相同的 retained UI 结构），绘制走 `HudPaint`/`SpriteInstance`/现有 draw passes；
- 输入由 Oreo 现有输入路由命中测试后，把事件交给对应 C# 节点回调；
- 模拟状态（`ext_native`/组件/脚本）与展示状态（UI 节点/绘制/输入）分离；UI 不进入 `Simulation` 哈希，除非显式选择的 UI 状态需要存档（MVP 不存档，与 RFC10 客户端模块一致）。

## 2. 三层映射

### 2.1 数据模型

| C# 原型 | Oreo 目标 | Phase A 状态 |
|---|---|---|
| `UiNode`（Name/Rect/Text/Layer/Visible/Enabled/Children/Interactive/Focusable） | `Gui` 节点（`Name`、`Rect`、`Label`、父子/层级、`Visible`、`Enabled`）或 `[VeraUI]` 布局 part | 已有 `UiBridge` 映射与 VUI1 submit；host 仍为参考实现 |
| `UiStateTemplate` / `UiState`（Normal/Hover/Pressed/Disabled） | Oreo 现有按钮状态/主题（`ButtonLook`、`SidebarChrome`、填充/文本色） | 不随 wire 发送；参考 host 用固定 `UiReferenceTheme`，真实主题待 Phase B |
| `OnClick` | 按钮命令/`ClientEvent` 风格点击回调（由 UI bridge 转到 C#） | 已通过 host `Click` 事件 → `UiBridge.Dispatch` → `UiNode.OnClick` 验证 |
| `UiInput`/`UiInteraction` | Oreo 的指针/键盘命中测试与焦点状态（C# 侧不再自行 hit-test） | 参考 host 已实现指针/Tab/Enter 路由；Oreo 真实路由待 Phase B |
| `UiDrawList` | `HudPaint` 生成的 `SpriteInstance`/runs（由 Oreo draw pass 提交） | 参考 host 产出 `PaintCmd` 形状的 `UiPaintFrame`（`Fill`/`Text` 等）；不是 Oreo 绘制 |
| `UiSoftwareRenderer`（PPM） | **仅测试/预览**；正式输出走 GPU 绘制管线 | 冻结未改；新增独立 `UiReferenceRenderer` 仅渲染 Phase A `UiPaintFrame` 供逐像素/哈希断言 |

### 2.2 渲染

- 画布坐标系使用 Oreo 渲染像素/屏空间（`screen` rect、`HudSpace`）；Phase A 参考 host 使用绝对屏幕像素整数 rect（`X/Y/Width/Height`），**没有**复刻 `[VeraUI]` 的 Row/Column 流式布局或剪裁属性；
- 矩形/文本/图片等命令映射到 `render::hud_paint` 的 `Material::{Solid,Glyphs,Pictures,...}` 与 `SpriteInstance`；
- 层序沿用 Oreo 现有 UI layer（sidebar/battlefield overlays/chrome/render passes），不新开独立 GPU pass。Phase A 参考 host 的绘制顺序是参考 `Gui::paint` 的“父节点先于子节点、后插入的兄弟在上”，**不发送**原型 `UiNode.Layer`（预览专用）；
- 图片/SHP/PCX 资产通过现有 `AssetManager`/`UiPictures` 解析，C# 只传资产名。

### 2.3 输入

- 指针：Oreo 现有 `pointer_moved`/`pointer_button`/UI 树命中测试决定 hover/press/release；命中到 C# 节点时生成 UI 事件；
- 键盘：使用 Oreo 现有焦点/热键处理；`Tab`/`Enter` 等可配置为焦点导航与激活（当前 SDK 已原型化 `Focusable`/Tab/Enter 语义）；
- 事件以有序队列形式交付 C#，在下一模拟 tick（或 render frame 同步阶段）处理；C# 回调只修改 UI 状态/发 Host Action，不直接绘制。Phase A 参考 host 已按“输入入队 → 下一次 poll 取回 → `Dispatch` → 下一次 submit 生效”验证。

## 3. Phase A 已实现切片（纯托管，无 GPU/无桌面）

### 3.1 文件与公共接口

SDK（`extensions/src/Oreo.Extensions.Sdk/`，均为新增 `Ui*.cs`，纯托管、无 unsafe、无反射；SDK 项目 `IsAotCompatible=true` 下 0 warning）：

- `UiBridgeProtocol.cs`：`UiProtocol`（version=1、20 字节帧头、32 字节事件记录等常量）、`UiNodeRefs`、`UiNodeKind`、`UiProp`、`UiPropValue`、`UiSubmitOp`（`UiCreateNode`/`UiSetProp`/`UiSetText`/`UiRemoveNode`）、`UiEventKind`、`UiClientEvent`、`UiPixelRect`、`UiPaintOpKind`、`UiPaintCommand`、`UiWireFrame`（`UiSubmitFrame`/`UiEventFrame`/`UiPaintFrame`）、`UiWireFormatException`；
- `UiBridgeCodec.cs`：`UiWire.Encode(UiWireFrame)`、`UiWire.Decode(ReadOnlySpan<byte>)`、非抛异常的 `UiWire.TryDecode(...)`；显式 little-endian、严格 UTF-8、长度/节点 kind/属性 kind/Paint op kind/bool 与 flag/事件 inline-data 必须为 0/尾随字节校验；未知事件 kind 有意保留为向前兼容值（`UiBridge.Dispatch` 忽略），不按不可信 count 直接大分配；
- `UiBridge.cs`：`UiBridgeDefaults.Classify(UiNode)` 与 `UiBridge`（扩展侧适配器）。

样例（`extensions/samples/UiHeadless/`，新项目 `UiHeadless.csproj` → `Oreo.UiHeadless.dll`，`TreatWarningsAsErrors=true`）：

- `Program.cs`：自检入口/断言（116 项，含 Round 44 QA 回归 26 项）与 `--out <dir>` 工件写出；
- `UiHeadlessHost.cs`：`UiHeadlessHost`、`UiHostNode`、`UiKey`（参考 host 的节点树、布局/剔除、指针/焦点/键盘路由、事件队列与 `PaintCmd` 形状输出）；
- `UiReferenceTheme.cs`：固定宿主主题（panel/button normal·hover·pressed·disabled、文本色）；
- `UiReferenceRenderer.cs`：`UiReferenceRenderer.RenderRgb/RenderPpm`，确定性软件预览（仅测试用；沿用旧原型的 5×7 点阵字形集合与 PPM 输出风格）。

### 3.2 VUI1 交换格式（version 1）

所有整数 little-endian；字符串为 `u32` UTF-8 字节长度 + 严格 UTF-8 字节（上限 64 KiB）；每帧记录数上限 65,536。

**帧头（20 字节，三种帧共用）**

| 偏移 | 大小 | 字段 |
|---|---|---|
| 0 | 4 | ASCII `"VUI1"` |
| 4 | u16 | version = 1 |
| 6 | u16 | frame kind：`1=Submit`（扩展→host）、`2=Events`（host→扩展，PollInput 结果）、`3=Paint`（host 观测输出，供快照/跨语言测试） |
| 8 | i64 | frame number（发送方给定） |
| 16 | u32 | record count |

**Submit 操作（tag u16 开头，顺序应用）**

| tag | 操作 | 载荷（紧随 tag） |
|---|---|---|
| 1 | `Create` | `serial u32`（≥1）、`parentSerial u32`（0=顶层）、`kind u16`（`UiNodeKind`）、`initCount u16`（≤32）、`initCount × [prop u16, value i64]`；init 仅允许数值/bool 属性 |
| 2 | `Set` | `serial u32`、`prop u16`、`value i64` |
| 3 | `SetText` | `serial u32`、`prop u16`（仅 `Name`/`Label`）、UTF-8 string |
| 4 | `Remove` | `serial u32`（连同后代移除） |

**节点引用（`UiNodeRefs`）**：`reference = (5L << 48) | (serial & 0x0000FFFFFFFFFFFF)`。kind=5 位于 48..52 位、低 48 位为 serial，与本地 Oreo 源码 `wasm-ext/src/client.rs` 的 `REF_KIND_NODE = 5`、`src/app/ui_modules/tree.rs::handle(serial)` 一致。VUI1 中 Create/Set/Remove/Paint 记录携带 `serial` 本身，事件记录的 `reference` 携带上述 handle。

**节点种类（`UiNodeKind`）**：数值取 `vera20k_gui::NodeKind` 声明顺序（本地 Oreo `gui/src/node.rs`）：`Panel=0, Dialog=1, Text=2, Button=3, Checkbox=4, Combo=5, List=6, Trackbar=7, Edit=8, ScrollBar=9, Image=10, Bar=11, External=12`。注意这**不是**沙箱 wasm `node_kind` 的编号（后者从 Text=0 开始、Button=1）；VUI1 面向 Gui 级节点，Phase B host 可直接 `gui.create_root/create_by(kind as i32)`，沙箱客户端载荷需另做适配。

**属性表（`UiProp`，bridge v1 自有稳定编号，不是 wasm-ext `PROPERTIES` 下标）**

| id | 名称 | wire 类型 | 来源 `UiNode` | 目标映射 |
|---|---|---|---|---|
| 1 | `X` | i32 | `Rect.X`（四舍五入到整像素，远离零） | `Gui` 节点 rect 的 X |
| 2 | `Y` | i32 | `Rect.Y` | rect Y |
| 3 | `Width` | i32 | `Rect.Width` | rect 宽 |
| 4 | `Height` | i32 | `Rect.Height` | rect 高 |
| 5 | `Visible` | bool 0/1 | `Visible` | `Prop::Visible` |
| 6 | `Enabled` | bool 0/1 | `Enabled` | `Prop::Enabled` |
| 7 | `Clickable` | bool 0/1 | `Interactive` | 点击命中/`Clickable` 语义 |
| 8 | `Hoverable` | bool 0/1 | `Interactive` | Hover 事件/高亮资格 |
| 9 | `Focusable` | bool 0/1 | `Focusable` | 焦点/Tab 停止点（**bridge 扩展**；wasm 客户端节点无此属性） |
| 10 | `Name` | text | `Name`（非空且树内唯一） | `Prop::Name`，供 host `FindByName`/后续 `client_node_find` |
| 11 | `Label` | text | `Text`（空=清除） | `Prop::Label`/`Text` |

原型的 `State`、`StateTemplate`、`Layer`、`EffectiveState` 及模板颜色**不发送**：状态由 host 根据 hover/pressed/disabled 派生，颜色由 host 主题负责（真实 Oreo 用现有 `ButtonLook`/`[VeraUI]` 主题；参考 host 用固定 `UiReferenceTheme`）。因此 `UiFramework.UiStateTemplate` 的实际颜色在 Phase A 不进入 wire；这是对设计草案“`UiStateTemplate` 映射到 host 主题”的落地解释。

**Events 帧**：`count` 条 32 字节记录，布局逐字节对齐 Oreo `ClientEventRecord`（本地 `wasm-ext/src/client.rs`）：`kind i32, source i32, reference i64, id i32, value i32, data i32, data_len i32`。bridge v1 无 inline delivery area，`data` 与 `data_len` 必须为 0（编码恒写 0，解码遇非 0 拒绝）。`kind`：`Click=0, Hover=1, Hotkey=2, Dismiss=3, MapClick=4, SelectionChanged=5, Notify=6, SimEvent=7, PlacementEnded=8, ArtEnded=9` 与 wasm `client_event` 相同；`FocusChanged=16` 为 **bridge 扩展**（`reference`=新焦点节点 handle 或 0=清空；`value`=1 获得/0 清空；`id`=-1）。未知 kind 在编解码层保留，`UiBridge.Dispatch` 忽略。

**Paint 帧**（host 观测输出；每条记录公共布局）：`node u32, op u16(Fill=1, Image=2, Text=3, External=4), hasClip u8(0/1), rect i32×4, [clip i32×4 若 hasClip=1], rgba 4×u8, align i32, enabled u8(0/1), key string`。语义对应 Oreo `gui/src/paint.rs` 的 `PaintCmd { node, clip, op: PaintOp::{Fill, Image, Text, External} }`。空/`null` key 在 wire 上归一为空串、解码回 `null`。编解码向量覆盖四种 op（含 clip/align/enabled=false/Unicode）；参考 host 的 MVP 路径实际产出 `Fill` 与 `Text`，另对 `Image`/`External` 有最小分支（未作为 MVP 断言重点；预览器对 Image 只画平色 tint，External 不绘制）。

### 3.3 与 Oreo 现有协议的对应关系（只读核对，不改 Oreo）

只读参照本地 `Oreo/` checkout（HEAD `f668592`）的 `wasm-ext/src/client.rs`、`wasm-ext/src/client_host.rs`、`gui/src/node.rs`、`gui/src/paint.rs`、`src/app/ui_modules/tree.rs`：

- **已对齐**：节点 handle 的 kind/位布局；`ClientEventRecord` 的 32 字节字段顺序；`Click/Hover/...` 事件 kind 数值；Gui `NodeKind` 数值顺序；`PaintCmd`/`PaintOp` 四类操作及 `node/clip/op/rect/color/align/enabled/key` 字段语义；submit 操作形状沿用 `client_node_create`（kind+parent+PropValues）、`client_set`/`client_set_bytes`、`client_node_remove` 的 create/set/remove 划分；
- **不是字节级 wasm ABI**：VUI1 是 native host 交换格式，不是 `client_node_*` 沙箱内存参数布局（例如 `NodeInit` 在 wasm-ext 是另一种定长编码）；属性编号是 bridge 自有表；`Focusable`、`FocusChanged` 为 bridge 扩展（wasm 客户端节点无 Focusable，也没有焦点事件）；
- **语义差异待 Phase B 决策**：
  - Click 时机：真实 Oreo `Gui` 的普通按钮是 release-inside 激活，而 wasm `UiTree::pointer_down` 对模块 `Clickable` 节点在 press 时即发 `Click`；参考 host 采用 **release-inside / Enter 激活**，与 MVP 的 hover→press→release 表述及 `Gui` 按钮一致；真实 Oreo 模块接入时需按来源/节点类型统一或分别适配；
  - 串号归属：Phase A 由 `UiBridge` 预分配稳定 serial 并编码为 `(5<<48)|serial` 的 handle；真实 `UiTree` 由 host 分配 serial/handle 并在 create 返回。Phase B 需二选一：host 接受 bridge 分配的串号，或引入 create ack/handle 映射表；
  - 键盘焦点：Oreo `UiTree` 没有 `FocusChanged`，wasm 客户端也没有 Tab/Enter→Click 的直接事件；参考 host 的 Tab/BackTab/Enter 路由是 bridge 扩展行为，真实引擎焦点/激活接入仍待 Phase B；
  - host 键盘候选为“shown + 有效 enabled + `Focusable` + button-like kind”按绘制序循环；`Enter` 仅对同时 `Clickable` 的焦点节点发 `Click`；指针按下可把焦点移到 focusable 按钮并额外发 `FocusChanged`（真实 Oreo `FocusOnPress` 的简化模型）。

### 3.4 SDK `UiBridge` 行为

- 构造：`new UiBridge(UiNode root, Func<UiNode, UiNodeKind>? classify = null)`；默认分类：`Interactive || Focusable || OnClick != null` → `Button`；有子节点 → `Panel`；有文本的叶子 → `Text`；其余叶子 → `Panel`。可传自定义 classifier。参考 host 的 `Panel` 只画底色、不画 `Label`（与 `Gui::paint` 一致），带子节点的节点要显示标题请放一个 `Text` 子节点，或自定义 classifier 映射为 `Dialog`（host 对 Dialog 绘制底色+标题）。
- `Sync() -> UiSubmitFrame`：按先序为首次出现的节点分配稳定 serial（父先于子），发 `Create` + `SetText(Name)`（+ 非空 `Label`）；之后仅对发生变化的数值属性发 `Set`、变化的名字/标签发 `SetText`（空标签发空串以清除），新加入的后代发 `Create/SetText`；无变化时返回 20 字节空帧。节点类型在首次提交时固定；不支持对已有节点改父；重名、空名、NaN/越界 rect、环、重复引用等校验失败时整次 Sync 回滚（见下）。
  - **事务性回滚（QA m4）**：`frame` 与 `nextSerial` 只在本轮 ops/staged 全部计算成功后才从局部值提交到 `_frame` / `_nextSerial`；try 内只推进局部 `nextSerial`，失败时只撤回本轮暂存的 `_serialOf`/`_nodeOf` 映射并丢弃 ops/staged，`_records`、`_frame`、serial 计数器均未变。首次 Sync 失败后 `Frame==0`、`NodeCount==0`；已有 Frame=1 后中途失败仍 `Frame==1`、`NodeCount` 不变；修正树后下一次成功 Sync 的 Frame 恰为 2、新节点 serial 从 3 连续分配（自检覆盖：空名失败→改为 `panel` 后 Frame=1、serial 1/2；再追加新节点后空名失败→修复后 Frame=2、serial 3/4 且 host 正常应用）。
  - **幽灵节点清理与名字复用（QA m5）**：活跃判据是“从 Root 经非 detached 子树可达”。曾在成功帧提交过、当前不可达的 serial 即 ghost；下一次成功 Sync **先**按 serial 升序只对每棵 ghost 子树的最顶 serial 发 `UiRemoveNode`（host 递归删除后代），**随后**才 diff/Create 当前树；提交后从 `_serialOf/_nodeOf/_records` 剪除整棵 ghost 子树并清空失效的 `Hover/Focused/LastClicked`。因此同帧内新节点可安全复用旧名（Remove 先于同名 `SetText(Name)`，host 不会因旧节点占名拒绝），新节点获得下一个未用 serial（旧 serial 不复用）。若当次存在待清理 ghost 但校验失败，ghost Remove 同样留在下次成功重试才发出。
  - **`Detach(UiNode node) -> bool`**：冻结的 `UiNode` 没有删除 API，`Detach` 在不改动原型树的前提下把节点及其当前后代从 bridge 视图切除。`null` 抛 `ArgumentNullException`，Root 抛 `InvalidOperationException`；已 detached、非 Root 可达（含被已 detached 祖先覆盖的后代或已不在树上的节点）返回 false，成功返回 true。`Detach` 立即生效于事件与查找：子树 `TryGetSerial`/`TryGetNode` 立刻返回 false，stale Click/Hover enter/FocusChanged 被拒绝；指向该子树的 `Hover/Focused/LastClicked` 立即清空；`NodeCount` 与 host 中旧节点在本次 Sync 前仍保留（host 尚未收到 Remove，仍会绘制旧帧）。下一次成功 Sync 对已同步的最顶 serial 发一条 `UiRemoveNode`，剪除整棵子树映射/记录并释放全部名字。被 `Detach` 的 `UiNode` 实例在 bridge 中永久失效（即使原型 `Children` 仍物理列出它），不要重新挂接；要重新显示请用新节点。`Detach` 一个尚未同步的已挂接节点会让它永不下发且不消耗 serial。
  - **外部直接改树（ghost，无 `Detach`）**：外部也可以直接操作原型 `Children` 的底层列表移除节点（自检用 `Children is List<UiNode>` 的 cast 模拟未来/外部删除）。可达性校验使该节点事件与查找立即失败（`TryGetSerial/TryGetNode` 返回 false、stale Click 不触发）；`Hover/Focused/LastClicked` 在下一次成功 Sync 提交时清理（若匹配的 `Hover(value=0)` 先到，`Hover` 也可提前清空）；成功 Sync 发出最顶 ghost 的 Remove 后再 Create，因此与同名新节点同帧提交也成功（自检：旧 serial 3 移除 + 新 `button` serial 4 同帧创建、host 接受、旧回调不触发、新回调正常）。`NodeCount` 在成功 Sync 剪除前仍计入 ghost。
- `Dispatch(UiClientEvent) -> bool`：只解析当前活跃（可达且非 detached）节点。`Hover(value=1)` 仅对活跃节点设置 `Hover`；`Hover(value=0)` 对已被跟踪的节点（含刚失效尚未 Sync 的）按引用清空 `Hover`；`FocusChanged(reference=0)` 清空 `Focused`，非 0 仅解析活跃节点后更新；`Click` 仅在目标活跃、存在且 `Enabled && Interactive` 时递增 `Clicks`、记录 `LastClicked`、调用 `OnClick(node)` 并返回 true（否则 false）——对已移除/已 detached 节点的 stale Click 不会触发 `OnClick`；其他 kind 忽略。`Dispatch` **不修改** `UiNode.State`——视觉状态由 host 主题所有。属性：`Root`、`Frame`、`NodeCount`（持有 serial 的节点数；ghost 在下次成功 Sync 剪除前仍计入）、`Hover`、`Focused`、`LastClicked`、`Clicks`；`TryGetSerial`/`TryGetNode` 仅解析活跃节点（`Detach`/外部移除后立即返回 false）。
- 事件与提交都在帧边界生效：host 在 C# 回调修改 `Text` 之前仍绘制旧标签，直到下一次 `Sync` 的 `SetText` 被 host 应用；`Detach`/外部移除同样只在下一次成功 `Sync` 的 `UiRemoveNode` 被 host 应用后改变 host 画面（期间 bridge 已拒绝其事件）。

### 3.5 参考 host 与软件预览行为

- **布局**：按提交的绝对像素 rect 布置（无流式布局）；父节点 `Visible=false` 隐藏整棵子树；祖先 `Enabled=false` 使后代有效禁用；绘制先序（父节点自身命令先于子节点，后插入兄弟在上）；与视口 `(0,0,width,height)` 无正面积交集的命令被剔除；`Clip` 目前恒为 `null`。
- **主题**（`UiReferenceTheme.Default`，全不透明）：视口清屏 `(18,24,34)`；Panel `(64,64,64)`；Button normal `(64,64,64)`、hover `(96,96,96)`、pressed `(32,32,32)`、disabled `(40,40,40)`；按钮文本白/禁用 `(140,140,140)`；Text 白/禁用 `(140,140,140)`。`Panel` 与 `ButtonNormal` 同色是沿用旧原型默认模板的观感；hover/pressed/disabled 可由像素断言区分。禁用优先于 hover；pressed 视觉要求左键按住且指针当前仍在捕获节点上。
- **指针**：`PointerMove` 在 topmost shown `Hoverable` 节点变化时先发旧节点 `Hover(value=0)` 再发新节点 `Hover(value=1)`；重复移动不重复发；禁用但 `Hoverable` 的节点仍会收到 Hover（视觉仍为 Disabled）。`PointerDown` 捕获 topmost shown 且有效 enabled 的 `Clickable` 节点为 pressed；若其为 focusable 按钮则发 `FocusChanged`。`PointerUp` 仅当释放点 topmost enabled `Clickable` 仍是该 pressed 节点时发 `Click(reference=节点, id=-1, value=-1)`；拖出后释放取消，不触发 `OnClick`。右键/热键/Dismiss/MapClick 未在参考 host 实现。
- **键盘**：`PressKey(UiKey.Tab)` 正向循环焦点，`UiKey.BackTab` 反向循环（均 wrap；无候选时清空焦点并发 `FocusChanged(ref=0,value=0)`，仅一个候选时 Tab 不发重复事件）；`UiKey.Enter` 对当前焦点且 shown/enabled/Clickable 节点发同一个 `Click` 事件，不改变焦点；无焦点或禁用时无操作。焦点本身不改变按钮主题观感（无 focus ring 预览）。
- **提交后协调（Reconcile）**：`ApplySubmit` 后若当前 hover 节点被隐藏/移除/不再 Hoverable，补发 `Hover(value=0)`；pressed 节点失效则静默清除捕获；焦点节点被隐藏/禁用/移除则清空并补发 `FocusChanged(ref=0,value=0)`。测试覆盖 `Remove` 在不先取走队列时产生 `Hover enter` 后接 `Hover leave`。
- **帧交换**：自检里 submit/events 都先经 `UiWire.Encode → Decode` 再交给对端（验证真实字节路径）；Paint 帧同样可经 wire 往返后再渲染，与直接渲染逐字节一致。参考 host 是单线程内存模型，不代表 Phase B 的跨线程队列/双缓冲。
- **软件预览的整数边界（QA m6）**：`UiPaintCommand.Rect/Clip` 是可从 VUI1 解码出的任意 `Int32` 值（编解码只校验 node/kind/flags，不限制 rect 范围）。`UiReferenceRenderer.DrawText` 的 `textWidth`、`startX`（左/居中/右对齐）、`startY = Y + 4`、逐字形 `px/py` 与区域右/下边界全部用 `Int64` 计算，只有落在裁剪区 `viewport ∩ clip` 内的坐标才转换成 `int` 写 RGB。因此极端 rect（如 `Width=Int32.MinValue` 配居中/右对齐、`X/Y=Int32.MaxValue`、`Y+4` 溢出）只会把字形放到可见区域外并绘制为空，不会因 Int32 回绕把文字写到意外可见位置，也不会越界写像素；左对齐且 `X/Y` 正常时，即使 `Width/Height=Int32.MaxValue` 仍按 `X/Y` 正常绘制。正常 rect 的左/中/右对齐起点保持 `X` / `X+(Width-textWidth)/2` / `X+Width-textWidth`（自检：`10/55/100`），像素输出与旧实现一致，6 张 golden PPM 的 SHA-256 全部保持不变。

### 3.6 本地验证命令、结果与工件

```powershell
dotnet build extensions/src/Oreo.Extensions.Sdk/Oreo.Extensions.Sdk.csproj -c Release --nologo
dotnet build extensions/samples/UiHeadless/UiHeadless.csproj -c Release --nologo
dotnet run --project extensions/samples/UiHeadless/UiHeadless.csproj -c Release -- --out artifacts/ui-headless
```

预期（2026-12-19 实测，SDK/sample 均 0 warning、0 error）：标准输出末两行 `ui headless: 116 passed, 0 failed` / `ui headless: OK`，退出码 0；无 GPU、无窗口、无 Oreo 进程、无 NuGet 包。在原有 90 项之外新增 Round 44 QA 回归 26 项：Sync 失败回滚 5 项（首次/中途空名失败不消耗 Frame/serial、修正后 Frame=1 与 Frame=2 连续应用）、幽灵/`Detach`/名字复用 19 项（外部移除与 `Detach` 后 stale Click/Hover/Focus 拒绝、Remove 先于同名 Create、ghost 子树只发最顶 Remove、待清理 ghost 的 Remove 在失败 Sync 后仍保留待重试、host 协调与画面剔除、名字/新 serial 复用、旧回调不触发）、参考渲染器整数边界 2 项（极端 rect 通过 wire 解码后不崩溃/不越界/不回绕，正常左中右对齐不变）。`--out` 写出 13 个既有确定性工件不变：6 张 P6 PPM 预览（normal/hover/pressed/clicked-pointer/keyboard-clicked/disabled，240×120，86,415 字节）与 7 个 VUI1 原始帧（submit-initial/toggled、events-click、paint-normal/clicked/disabled、multi-initial），可用于后续 Rust host 的跨语言向量。关键 SHA-256 全部保持不变并由 `Program.cs` 常量锁定：initial submit `c8d67222…f6cbb`、toggled diff `25b0483f…78ba`、Click event frame `3ed36ca6…9b815`、paint normal `693e0883…4b97`、paint clicked `387717a5…ea76`、normal PPM `8e5ddc0d…c7a0`、clicked-pointer PPM `62bbcc22…a7ee84`、keyboard-clicked PPM `57a280b8…c2c6c`、disabled PPM `ced094c8…b83dc`（完整值在 `Program.cs` 的 `Expected*Sha256` 常量）。旧 `CoreClrHost` 原型仍构建通过并输出 `ui prototype: commands=5 ppm=86415 hit=button clicked=True clicks=1 text=Toggled` 与 `ui prototype keyboard: focused=button clicked=True clicks=1 text=Toggled`；本轮未改该原型，新路径不参与旧断言、旧路径不参与新断言。

**建议接入 `build-and-test.ps1`（本轮未改脚本，由 lead 集成）**：放在旧 CoreCLR 原型 `ui prototype` 断言之后、`=== Native CoreCLR bridge prototype ===` 之前：

```powershell
Write-Host '=== UI Phase A headless bridge ==='
$uiHeadlessProj = Join-Path $root 'extensions\samples\UiHeadless\UiHeadless.csproj'
$uiHeadlessOut = Join-Path $artifacts 'ui-headless'
$uiHeadlessLog = Join-Path $artifacts 'ui-headless.txt'
dotnet run --project $uiHeadlessProj -c Release -- --out $uiHeadlessOut *> $uiHeadlessLog
if ($LASTEXITCODE -ne 0) { Get-Content $uiHeadlessLog; throw 'UI Phase A headless bridge probe failed' }
Get-Content $uiHeadlessLog
if (-not (Select-String -Path $uiHeadlessLog -Pattern '^ui headless: \d+ passed, 0 failed$' -Quiet)) { throw 'UI Phase A headless bridge checks did not all pass' }
if (-not (Select-String -Path $uiHeadlessLog -Pattern '^ui headless: OK$' -Quiet)) { throw 'UI Phase A headless bridge did not finish OK' }
foreach ($uiArtifact in @('ui-headless-normal.ppm', 'ui-headless-clicked.ppm', 'ui-headless-submit-initial.vui')) {
    if (-not (Test-Path (Join-Path $uiHeadlessOut $uiArtifact))) { throw "UI Phase A artifact missing: $uiArtifact" }
}
```

### 3.7 Phase A 当时尚未完成 / 明确不在本切片内（历史；Round60 Phase B1 的完成项见顶部 canonical 注记）

- **未写 Oreo Rust/app 层 headless 测试（Phase A 当时状态，历史）**：用真实 `Gui`/`UiTree`/`UiModules` 执行 VUI1 或等价 `client_node_*` 的测试当时仍需改 `Oreo/**`，且当时写作用域不含 Oreo。**〔Round61 更正：Round60 Phase B1 已在 Oreo 侧完成真实 `Gui`/`HudPaint` 类型的 `ExtUiHost` 与 VUI1 decoder/owner mailbox headless 测试（client app `app::ext_ui` 15/15、core wire+mailbox 20/20、`ui-abi-r60` harness 395/395）；真实 `vera20k.exe` 已可构建/运行（Round57 起），不再有 extension-enabled/上游阻塞；R61 待做的是真实 app 渲染/GPU/输入 callsites/teardown 与真实窗口 probe〕**
- **未定义/实现最终 `OreoUiApi`/Host API `ui` 回调**：`Submit`/`PollInput`/`QueryScreen` 中仅 Submit 与 PollInput 的参考载荷已实现；`QueryScreen`、Hotkey 注册、Dismiss/MapClick、`client_node_find` 请求帧、create ack/错误回执均未实现（参考 host 对非法提交直接抛异常、单帧非原子）；
- **未接入真实渲染/输入/主题/布局**：无 `HudPaint`/GPU/`SpriteInstance`/`AssetManager`、无 `[VeraUI]` 解析、无 Row/Column 流式布局与剪裁、无真实字体度量；图片/列表/条/复选框等节点类型只有枚举/回退，无完整绘制；
- **未做跨线程队列/双缓冲/时序/存档**：参考 host 单线程；事件时序、UI 是否影响模拟哈希等留待 Phase B；
- **旧原型保持冻结**：`UiFramework.cs`/`UiSoftwareRenderer.cs`/`CoreClrHost/Program.cs` 未改，旧 `UiDrawList`/PPM 路径仍只用于原型断言；
- **删除/幽灵清理边界**：`UiNode` 本身仍没有删除/重挂 API；移除只在 bridge 层通过 `Detach` 或 ghost 对账 + VUI1 `Remove` 完成，不修改原型 `Children`。`Detach` 的实例永久失效、不能重新挂接；清理只在成功 `Sync` 后下发到 host（此前 host 仍保留/绘制旧节点）；`NodeCount` 在成功 Sync 剪除前仍含 ghost；外部直接改 `Children` 只作为对账防御/自检覆盖，不是推荐的生产删除接口；参考 host `ApplySubmit` 仍单帧非原子。

## 4. 分期落地

### Phase A（无 GPU 的桥接验证）

1. 定义 `ui` 载荷格式（与 wasm client 节点操作对齐）——**已落地 managed VUI1 格式**；Rust 侧对齐/最终 ABI 规约待 Phase B 决策；
2. SDK 新增 `UiBridge`：把 `UiNode`/`UiStateTemplate` 映射为 submit 命令，把输入事件映射到 `UiInteraction`——**已落地 `UiBridge`**：映射 `UiNode` 为 submit 并分发 host 事件，含事务回滚、可达性校验、`Detach`/ghost 对账与 `Remove`、名字复用（见 §3.4）；状态颜色改为 host 主题（见 §3.2/§3.4），`UiInteraction` 保留为冻结本地原型，bridge 路由不复用它；
3. 在 Oreo Rust 侧实现 headless UI bridge 测试——Phase A 当时未完成（由纯托管参考 host `UiHeadlessHost` 验证）；**Round60 Phase B1 已完成真实 Rust 类型 `ExtUiHost`/真实 `Gui`/`HudPaint` headless 测试；R61 待做真实 app 接线与真实窗口验证**；
4. 此阶段不修改实际 GPU draw pass，只验证数据模型/协议一致性——**遵守：未改 Oreo/GPU/真实 draw pass**。

### Phase B（真实渲染/输入接入）

1. `AppState`/`MatchState` 增加 extension UI 源（类似 `ui_modules` 的可选内容）；
2. 在现有 `paint::build`/`draw_passes` 的层中绘制 C# UI 节点；无扩展时零开销；
3. 在 `pointer_moved`/`pointer_button`/键盘入口接入命中与事件队列；
4. `CoreClrHost` 的独立 `UiSoftwareRenderer` 仅保留为预览/单元验证工具，不参与正式对局；
5. 将 VUI1/reference host 验证过的节点/事件/绘制语义映射到真实 `Gui`/`UiTree`，并决定 §3.3 的串号归属、Click 时机、键盘焦点扩展与主题/diff 策略。

> **Round60/61 进展注记**：上述 Phase B 列表是设计期清单。Round60 Phase B1 已在 headless CPU 上把 VUI1 diff 应用到真实 `Gui` 节点并经真实 `HudPaint::build_from` 生成 Solid/BitFont runs（`ExtUiHost`、mailbox、HostApi144、pointer/focus/Tab/Enter/Escape/picture_key lifecycle、C# guarded `UiHost`）；**尚未完成**：真实 `MatchState` 持有、`App::render_frame` 调用、renderer GPU buffer upload/draw pass、`picture_key` redraw gate、真实 pointer+keyboard callsites（normal+replay/observer）、teardown/leave/pause/menu/loading 清理、真实 `-SPAWN -NOAUDIO` UiOverlay+control+trace/可选 readback。这些是 **R61 Phase B2 进行中**待办；D1/D12 保持 PARTIAL。

### Phase C（可选）

- 节点样式与 `[VeraUI]` 布局/主题完全统一；
- 若 UI 状态需要存档，按 RFC10 客户端模块原则作为可重建展示状态处理（不写入模拟快照）。

## 5. MVP 验收切片

参考 host 已自动验证（对应 §3.6 的 116 项检查）：

1. 提交节点树后，host 树中出现对应节点/文本：root `panel`、title `Shield`、button `Toggle`，名称/标签/rect/flags 经 VUI1 解码，生成 `Fill/Text/Fill/Text` 四条 `PaintCmd`，软件预览逐像素匹配；
2. 指针 hover→press→release 命中按钮：Hover enter/leave、pressed 主题、release 发 `Click`，C# `OnClick` 将 `Toggle`→`Toggled`，增量 submit 仅 1 条 `SetText`，重绘/预览显示 `Toggled`；重复点击可切回；拖出后释放不触发点击；禁用节点不触发点击；
3. `Tab`/`Enter` 键盘路径得到相同 `Click` 与 `Toggle`→`Toggled` 结果（fresh session 无指针移动；`Tab` 聚焦发 `FocusChanged`，`Enter` 发 `Click`，重复 `Enter` 切回；多按钮时 Tab/BackTab 循环并只激活焦点按钮）；
4. 无扩展时原有路径无变化：本轮未改 Oreo/旧 CoreClrHost，旧 `ui prototype` 两条断言仍通过；参考 host 是独立新项目，不参与正式对局/旧脚本路径。真正“Oreo 无 C# UI 时零开销 draw pass”仍需 Phase B 在引擎内验证。
5. Round 44 QA 回归：Sync 首次/中途失败不消耗 Frame 与 serial，修正后重试 Frame/serial 连续且 host 正常应用；外部移除或 `Detach` 后 stale Click/Hover/FocusChanged 被拒绝、旧回调不触发，下一次成功 Sync 只对最顶 ghost 发 Remove、随后才 Create 同名新节点并可复用名字，host 协调事件与画面剔除正确；参考渲染器对经 VUI1 解码的极端 int32 rect 不崩溃、不越界、不回绕到可见位置，正常及对齐文本像素与全部 golden 保持不变。

真实 Oreo 内验收（**Round61 canonical：D1/D12 PARTIAL；R61 Phase B2 进行中**）：真实 debug `vera20k.exe` 已由 Round57 从 `HEAD` 真实资产构建/启动，Round58–60 已跑 `-SPAWN -NOAUDIO` 真实客户端扩展 E2E；**不再需要 extension-enabled `Oreo.exe` 或等待上游源码/资产**。Round60 Phase B1 已在 headless CPU + 真实 Rust 类型上，把同样的面板+标题+Toggle 场景应用到真实 `Gui` 节点并经真实 `HudPaint::build_from` 生成 Solid/BitFont runs（client app `app::ext_ui` 15/15、core wire+mailbox 20/20、`ui-abi-r60` harness 395/395）。**仍待 R61 完成并在真实 app/GPU/输入路径实测**：`MatchState` 持有 `ExtUiHost`、`App::render_frame` 调用、真实 GPU buffer upload/draw pass（module Overlay 后、tooltips/modals 前）、`picture_key` redraw gate、真实 pointer+keyboard callsites、teardown，以及真实 `-SPAWN -NOAUDIO` UiOverlay + stock control + trace/可选 readback；在此之前不得声称真实窗口已显示 C# UI、输入焦点不抢 stock 或 stock 零回归，不把 D1/D12 标完成。

## 6. 待决策与未完成项（设计期清单；当前状态见顶部 canonical 注记与 DEVIATIONS.md）

- UI 桥接放 app 层（推荐）还是 `sim::ext_native` + app 协作；
- 独立 `OreoUiApi` 表 vs 扩展 `OreoHostApi`（ABI 震动最小化）；`QueryScreen`、ack/错误状态、Hotkey 注册等载荷；
- 节点 id 生命周期与多组件/多 pack 命名空间：Phase A 由 `UiBridge` 持有串号并假定 handle `(5<<48)|serial`，真实 `UiTree` 由 host 分配，需 host 接受客户端串号或增加 create ack/handle 映射；
- Click 时机（`Gui` release-inside vs wasm `UiTree` press）与键盘焦点/激活是否作为正式 `ui` 事件扩展加入 Oreo；
- 参考 host 的视觉状态/主题/禁用文本规则如何在真实 `[VeraUI]`/`ButtonLook` 上泛化（Phase A 不发送 `UiStateTemplate` 颜色）；
- 真实 `[VeraUI]` 布局（Row/Column/Hold/Clip/字体度量）与 C# 原型绝对 rect 的映射，以及是否允许 C# 在 render frame 之外修改、修改合并/双缓冲；
- 输入事件时序（模拟 tick 之前/之后）与确定性要求（UI 不应影响模拟哈希）；
- 本轮未修改 `Oreo/**`、generator、ActionProbe/Scripts/TechnoOnly、`build-and-test.ps1`、`test-engine.ps1`、README/DEVIATIONS/PROGRESS/NIGHTLY；`build-and-test.ps1` 接入建议见 §3.6，由 lead 集成。

## 7. 与现有偏差的关系

- D1：Phase A **managed headless bridge 切片已落地并有 116 项可运行验证**（VUI1 协议、`UiBridge`、参考 host、软件预览、指针/键盘/焦点/多节点 diff/disabled/hidden/cull/remove，以及 Round 44 QA 的事务回滚/幽灵 `Detach`/名字复用/渲染器整数边界回归）；**Round60 Phase B1 已完成 headless CPU + 真实 Rust `Gui`/`HudPaint` 类型 `ExtUiHost`/有界 mailbox/HostApi144/C# guarded `UiHost`**（client app `app::ext_ui` 15/15、core wire+mailbox 20/20、`ui-abi-r60` harness 395/395）；真实 app 的 `MatchState`/`render_frame`/GPU upload+draw/redraw gate/真实 pointer+keyboard callsites/teardown/真实 `-SPAWN -NOAUDIO` UiOverlay probe 仍待 R61 Phase B2（进行中）。**D1 现为 `PARTIAL`（不是 `OPEN`，也不是完成）；不再等 extension-enabled exe/上游**；见 `DEVIATIONS.md` D1 行与 `docs/acceptance-history/ui-phaseb-r60-2026-12-20.md`；
- D12：SDK 已有 hover/press/click、Focusable、Tab/Enter、Focused 原型；Phase A 在参考 host 上验证了事件驱动的 `Hover`/`Click`/`FocusChanged` 路由；Round60 Phase B1 在真实 `Gui` 节点上实现 pointer/focus/Tab/Enter/Escape/picture_key lifecycle 与 render_frame 事务（headless）；真实引擎 pointer+keyboard callsites（normal+replay/observer）、焦点/拦截、redraw gate 待 R61。**D12 保持 `PARTIAL`**，不再归因于 upstream/extension-enabled；
- D16：`UiFramework` 与 `UiSoftwareRenderer` 为冻结 preview helper；本轮仅新增 `UiBridge*`/UiHeadless 独立文件与项目，未扩面旧类；
- D17：已有项目名 Oreo 正式保留；本轮新增公共类型沿用 `Ui*` 前缀（`UiBridge`、`UiWire`、`UiProp` 等），不新增 `Oreo*` 前缀。

## Round 64 note (2026-12-21) — LocalPresentationOnly vs GameplayCommand (D21 OPEN)

- **Scope split (review §20, 16:15 correction).** The delivered/verified C# UI is **LocalPresentationOnly**: hover/pressed/focus/Toggle text and other local `UiNode`/C# presentation state. It does not enter `Simulation`, snapshots, state hash or replay and needs no replication. A **GameplayCommand** (any click that changes credits, entities, orders, rules, RNG streams or other authoritative simulation state) is a different, currently unimplemented capability.
- **What is proven (local presentation):** VUI1→real `Gui`/`HudPaint`/wgpu draw, real hidden-window pointer/keyboard routing, CoreCLR/NativeAOT UI and the R63 hash/replay evidence (`artifacts/ui-final-r63/REPORT.md:110-121`: mouse 4-toggle, keyboard, CoreCLR and 1600×900 variants share final state hash `1245166694513018886` and normalized replay; clicks only alter local overlay state). R64 `ui-keyboard-r64` and later Round 64 UI changes remain presentation-layer unless explicitly stated otherwise.
- **What is NOT available:** C# `OnClick → context.Houses[..].AddMoney(...)`/typed Action/Set/Modify enters the local per-thread `SafeCommand` 1C queue in `sim/ext_native.rs` and is drained directly into the local `&mut Simulation` after the hook callback; it does not enter OutList/DoList, `issue_local_commands`, `CommandExchange`/`LiveCommandSession`/`SequencedSession`, replay records or any packet. There is no Host API/ABI entry for C# to submit a native `CommandRecord`, and no generic extension command channel exists.
- **Multiplayer:** LAN protocol-2 and WOL relay-sequenced modes replicate only native-width `CommandRecord`s through the standard player-command pipeline. A UI world write performed locally (or only on the clicking peer) is therefore not synchronized; depending on what it changes it may diverge credits/health (covered by the LAN/WOL frame checksum) or only extension state (not folded by that checksum, only by single-player/replay `state_hash`). See `specs/round64-ui-gameplay-commands-rfc.md`.
- **Policy until a replicated channel + dual-end evidence exist:** any C# UI click that changes shared logic is experimental/single-player only and must not be documented as a completed mod capability or written into acceptance PASS. Keep the active-surface gate (`app/ext_ui/mod.rs::overlay_active`: local unpaused battlefield only; inert in pause/menu/modal/load/exit/outcome/network failure/replay/watcher) and the host's inactive clear/generation bump.
- **Design input:** `specs/round64-ui-gameplay-commands-rfc.md` (proposal for review, not a frozen API) compares reusing native commands, a generic replicated extension gameplay command through the existing record pipeline, a separate channel, and deterministic-only hooks; it covers authorization/ownership, ordering, capacity, dedupe/expiry, deterministic args/RNG, presentation-only pending, lifecycle, schema/replay identity and ABI/protocol impact. `DEVIATIONS.md` D21 tracks the gap (OPEN). No ABI layout or UI sample semantics changed in Round 64 by the G0 workstream.


### Final night status — 2026-12-22 07:45
LocalPresentationOnly verdict stands; D21 stays OPEN. R67 native-state checksum fold, R69/R70/R75 real muted twin-loopback mismatch/Escape evidence, R69/R71/R75 directed ForceFire Bullet, R70/R75 UI edge states, R76–R82 Structured real-client/strict work are related evidence only—not UI-click→replicated gameplay logic. No new HostApi/SDK submit API/command record/opcode. T1–T8 remain unexecuted; see RFC §8/§9 and night roundup.


### R83 D21 PARTIAL — first narrow real UI-originated replicated command (2026-12-22 20:30)
LocalPresentationOnly remains true for canonical UiOverlayDemo/pixel/toggle evidence. New test-only UiGrantDemo (not canonical) proves a narrow different path: real UI click→SDK TryGrantCredits→engine-owned replicated command opcode0x37→both LAN peers apply crediting→own C# UI reads authoritative House.Credits. T1 28/28, T2 38/38, T4 30/30, T3-rapid41/41, T3-both35/35, T3-cap42/42; QA R83 ACCEPT; D21=PARTIAL narrow first slice only (debug H, NativeAOT test pack, one bounded GrantCredits action). Not full/closed: no general mod actions, WOL/observer/reconnect, frozen release ABI/CoreCLR forwarding, real forged/duplicate/stale wire injection, or pause/observer click matrix. See ADR-001, RFC §10, round83 report.


### R84 §25 follow-up — owner-keyed cap + local in-flight typed Limit (2026-12-22 22:30)
Narrow D21 MVP hardened: GrantCredits cap keyed by resolved owner House index (two sources same House share 1000); local-only in-flight ledger yields submit-time typed LIMIT status6 seq0 on rapid cap (debug I/release R84 T3-cap callback_limit accepted10/callbackLimit2/dispatch0), pending clears on authoritative readback next frame not timeout. T1/T2/T4/T3 all labeled PASS on both binaries; QA r84 ACCEPT; D21 still PARTIAL narrow only. See ADR §13, RFC §11, round84 report. Remaining §25 gaps: real wire/lifecycle negatives, WOL/T5–T7, second action/schema, frozen ABI/CoreCLR.


### R85 §26.4 — real wire/lifecycle negatives + chatfix + CoreCLR single-pack dual backend (2026-12-23 01:30)
Test-support external proxy real wire: dup/invalid7/junk PASS debug I, release R84, final release R85; house forged header diagnostic only (session-fatal, not synced/clean). Lifecycle: Escape menu PASS; replay negative PASS but CLI visible/audio limitation; chat-editing click was real defect (overlay still submitted during InGameChat), fixed Oreo e39c0d9 pointer gating; debug J + release R85 ChatClick PASS; app ext_ui tests19/19. CoreCLR forwarding single-pack implemented (root607bed2, bridge8a6f…, CoreCLR pack e891…), real backend2 T1/T2/T4/T3 rapid/cap/both PASS debug J and release R85; frozen HostApi unchanged; experimental/unfrozen/single-pack only. Natural R85 PASS 34/34 same counts; release R85 broader regression all executed PASS with new bridge. D21 remains PARTIAL narrow first slice; WOL/T5–T7/second-action/frozen ABI still open; §27 pending review input only.

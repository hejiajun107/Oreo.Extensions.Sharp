# Oreo C# 扩展层 — 阶段评审（2026-12-19 基线；§19–§25；Round84 D21 窄 MVP 收口复核 §26，2026-12-22 22:40；§27 SDK NuGet 发布与仓库开源评审，2026-12-23 00:07；§28 Mars 首批 UI 功能能力需求，2026-12-23 00:41）

> **§28 Mars 首个消费者反馈（2026-12-23 00:41，用户指令 + 静态评审；待 SDK 排期）：** 独立仓库 `Oreo.Extensions.Mars` 按 `Renders` / `UI` 建模块，首批三项均归 `UI`：行为复刻的**单位选择栏**（3×3 cameo 分组过滤）与 **SelectionHighlight**（100/420ms 柔和选中脉冲），以及新功能**批量上车**（长按进入载具意图→拖屏幕范围→按容量确定性分配→权威复制上车命令）。Mars 目前只完成模块骨架、`AGENTS.md` 硬约束（所有功能必须经 INI 配置、每个新功能必须有独立说明书）、INI 契约草案与三份说明书，**未实现/未接线/未验证**。静态核对的公开 SDK 面缺少全局功能 INI、本地选中枚举/过滤、cameo/边框绘制、逐对象绘制亮度钩子、按住拖动手势和通用复制上车命令（C1–C8）；这是首批真实消费者对 SDK/引擎能力的需求输入，不是 Mars 侧可用功能证据，也不改变 D21 `PARTIAL` 结论。详见 §28。

> **§27 新增评审议题（2026-12-23 00:07，用户提出；待决）：SDK 发布成 NuGet 与仓库开源纳入评审。** 这是独立于 D21 主线（§24–§26）的发布/交付轨道，当前没有已发布 NuGet 包、已选许可证或已开源决定。要求先评审包形态、版本兼容与发布权限，再评审开源范围、许可证、历史清理与干净机器 CI；Mars 独立仓库是第一个计划中的纯 `PackageReference` 外部消费者（当前仅骨架，未构建）。待决项、现状基线与验收出口见 §27；不改变 D21 `PARTIAL` 窄 MVP 或任何既有门禁结论。

> **§26 最新复核（Round84，2026-12-22 22:30）：** §25 指出的优先项已落地并真机复验：Oreo `12450d5` 将 GrantCredits cap 改为 **owner House keyed**（multi-source 同 House 共享 1000）、增加 local-only in-flight 预检使 rapid-cap 点击 11/12 返回 typed `Limit`（不再 dispatch 后才拒绝），补 3 个 owner 单测与 3 个 Gate2 guard/ledger 负向单测；debug **exe I `81a542b1…b9e896c`**、release **R84 `dc95d44b…6346df`** 上 T1/T2/T4/T3-rapid/both/cap 全 PASS，QA R84 ACCEPT。**目标判断：窄 MVP 的“闭环验证目标”已达成/可交付；D21 完整在线交付目标未达成，仍 PARTIAL（单 action/单 test pack/NativeAOT-only/LAN direct-loopback，无 WOL/observer/reconnect/真实 wire 注入/已冻结 ABI）。** 后续重点与残余见 §26。

> **§25 最新方向复核（Round83，2026-12-22 20:30–20:50）：方向已校正。** 团队按 §24 停止外围、以 D21 为唯一主线：**ADR-001 Path B 窄 MVP 批准；Gate1 Rust 0x37/24B 有界 `GrantCredits` 命令 + 20 tests + 自然全量 34/34（core 6573/11/605 + integration5 = 6578/11/605=7194）；Gate2 optional additive 32B `OreoUiCommandApi` + SDK/test-only UiGrantDemo（HostApi 144B 未改）；exe H 上 T1 28/28、T2 真实 direct-LAN UI-click 复制 38/38、T4 本地 bypass 被 checksum 抓出 30/30、T3 rapid/both/cap 通过；QA R83 ACCEPT；D21 OPEN→PARTIAL（仅窄首切片）。** 现在处于预期的正确轨道；接下来重点不是铺新功能，而是修复窄 MVP 内的 cap/dedupe owner-keying、tentative-cap async UX、Gate2 guard/ABI 评审、真实 wire/暂停/observer 负测与 WOL，再证明第二动作/schema 演化。详见 §25。

> **§24 最新指导：** 外围加固与证据已足够强，主线 D21（C# UI 点击→权威逻辑→联机复制）仍未开工。**下一轮应停止继续铺 UI edge/trace/docs 等外围项目，只以 D21 为唯一主线**：先由 RFC 评审在一页 ADR 中选定路线（按当前自有 mod 需求，倾向 **Path B 引擎拥有的通用扩展玩法命令，但只做一个窄 MVP**；若只需既有 native 命令则直接走 Path A/E 并如实限制能力）；随后严格按 **Rust-only 命令 record/授权/排序/去重/DoList dispatch + 进程内单端/双端测试 → additive ABI/SDK + UI 单端 T1 → LAN 双端 T2/T3/T4 → WOL/replay/save 矩阵** 的闸门推进。D21 没有单端 T1 与双端 T2 证据之前，不得再把相关检测/既有 ForceFire 记作主线进展。详见 §24。

> **§23 最新追加（Round67–82 夜跑结束、07:45 封板）：** 最终 debug 候选 exe G `09d11c8d…` / refreshed release R72 `413f9860…`；**live LAN/WOL checksum 已折入 native ext state_bytes 并在真实双进程 muted direct-loopback LAN 上证明 native-state-only mismatch frame260 + Escape clean disconnect**；**directed ForceFire 真实客户端 ObjectExtAdvanced Bullet PASS**（9 handles/108 行，既有原生攻击命令→扩展 Hook）；UI edge 12/12、D6 strict 8/8+G/R72、Structured NativeAOT/CoreCLR 真实客户端+可选 trace+CoreCLR strict closure 12/12、release 多套件通过；自然全量 **6557 passed / 11 WAIVED / 605 ignored = 7173**（R71）+独立 QA。**但 D21（C# UI→generic replicated gameplay command）仍未实现/未证、T1–T8 未执行；save/load PARTIAL、D6 PARTIAL、WOL relay-sequenced/observer/reconnect未测、D19 Hook2/3 OPEN、app::68 既有失败；R77/R79 新 pack 后未重跑全量 build-and-test/test-engine/fastloop。** 详见 §23。

> **§22 最新追加（Round66 已结束，2026-12-21 23:00）：** exe E `55faf7ea…b4d0afd` 修复 Round65 暴露的 stock presentation-copy panic（`lighting.rs`/`overlays.rs` 改读 `PresentationFrame` 记录），并在 `entry.rs` normal exit 调 `shutdown_runtimes`；exe E 上 pixel、OS input 6/6+Enter-focus、authored-map control/mod（无 panic、Bullet 仍 0）、focused presentation 回归 PASS，fast-csharp fresh default 93.57s/AllPacks 144.91s。**状态口径不变：D21 OPEN、D6 PARTIAL、save/load PARTIAL、真实客户端 Bullet 未观测；exe E 尚未重跑 R64 自然全量/D6 strict 8-case/全部 packs 回归。** 详见 §22。

> **§21 最新追加（2026-12-21 22:37）：** Round62–65 已把真实客户端 UI 从“有画面/OS 输入”推进到独立像素+真实 OS 鼠标/键盘/Enter-focus/CoreCLR/分辨率验证；TypedINI/ObjectEXT 显著扩面，D6 opt-in strict integrity 和 release 构建完成，Round64 自然全量 **6554 passed / 11 WAIVED / 605 ignored = 7170**、fast-loop fresh default 36.05s/AllPacks 92.99s。**但三个硬缺口仍未闭合**：①D21 UI→逻辑→联机（RFC/源码调研完成，未实现/未证明；且源码显示 LAN/WOL live checksum 未折入 native ext state_bytes）；②真实存档/读档仅分类不变量 PARTIAL，stock load 唤醒全部对象导致扩展 post-load 轨迹与 state hash 不一致；③真实客户端 ObjectExtAdvanced Bullet 仍未观测，Round66 正在处理 stock presentation panic/场景问题（未提交/未验收）。详见 §21。

> **§20 最新追加（2026-12-21，方法于 16:15 更正）：** 会影响游戏逻辑/共享确定性状态的 C# UI 操作，**必须先调研 Oreo 实际联机命令流并验证跨端一致性**；评审只提出风险、调研问题和验收标准，**不预设“必须使用某种 replicated command 接口/不能从 OnClick 调本地世界”的实现裁决**。现有真实客户端 UI 像素/OS 输入/本地 C# Toggle 闭环不等于“UI 逻辑操作 + 网络同步”闭环。详见 §20，尤其 §20.5 的方法更正和源码调研事实。

> **Round 61 最新复核提示（2026-12-20 21:xx）：** §18 的 Round60 复核为上一快照。Round61 又完成了真实客户端 C# UI 的 trace-level 绘制/输入接线 E2E（`-SPAWN -NOAUDIO`，点击切换 C# 按钮并重新 draw）、R60 Pump F1–F4 修复、generated loader 事务回滚、snapshot admission 先验后装、`fast-csharp.ps1` 无 cargo 快速循环、ABI 1.x 冻结政策与账本更正。**最新判断、证据边界、残余风险与下一步见 §19。**

> **当前有效状态（Round 51，优先阅读；以下 Round 46 正文保留为历史）：**
> 最新全量测试 **6508 passed / 11 WAIVED known baseline failed / 605 ignored = 7124 total**（`artifacts/engine-full-test.log`；11 个失败为 D4 用户明确 WAIVED，不是绿色套件、也不允许新增）。已落地 Round 47 RNG Option A、Round 48 typed-action matrix、Round 49–51 DP `Scripts=`（Techno/Anim/Bullet/SuperWeapon + 自动宿主 + 真实 retail rules/ART 覆盖）、Round 50/51 真实零售数据 + 真实 core 的 headless E2E（NativeAOT/CoreCLR hash/state/credits 一致）。
> **剩余最大验证缺口修正为：** **游戏本体（Game/Oreo.exe 的 UI/渲染/输入表现层）**集成后的实机 E2E 未验证；Round 50/51 已经证明扩展层能在真实零售数据 + 真实 core + headless harness 中加载/派发/存档哈希（不再是“从未在真实 core 加载”）。D19 完整源码资产仍阻塞游戏表现层（Rust client）编译与 D1 Phase B/D6 app E2E。**注意：外挂启动器 ClientApp/CnCNet 客户端是分离程序，不在本缺口范围内。**
>
> **范围口径（2026-12-19 对齐）：** 扩展层面向 mod 作者，发布形态为集成的游戏本体（引擎 fork + C# 扩展）；外挂启动器只是独立启动器，不要求扩展层接入或改它。C# 扩展**必须能接入游戏本体已有 UI**（布局/节点/状态模板/渲染/输入），D1/D12 仍是必需能力，不是可选废弃项；但不需要另起 GUI/SharpDX/WinForms 自绘。本文所谓“真实 GUI/E2E”只指**集成后的游戏本体含游戏内 UI/渲染/输入的真实运行验证**，不是外部启动器，也不是独立 C# 应用窗口。
> 第 10（随机）、11（DP Scripts=）、“typed facade 未测试”等旧项已有后续更新；当前新增工具债见 §4.1（12/13/14），其中 **12/13/14 是当前 API/ABI 侧优先收口项**。

## 1. 总体判断

**方向持续正确，原型在“接口可用性、语义收口、加载器稳健性”上又前进了一步；当前最核心的瓶颈已经不是代码功能，而是“扩展层从未在真实 Oreo 可执行文件里跑过”和“缺少可编译 client 的完整源资产”。**

Round 42–46 把此前的关键语义争议和易用性问题实际落地了，而且独立 QA 找到了多处真实缺陷并修复，属于有效迭代；但仍应保持“可行性原型（可验收、带明确偏差）”的定位，不能把合成真实帧测试或 stock Oreo 的历史实跑当作扩展层 E2E 已验证。

## 2. 本轮实质进展

- **D20 / 写语义（CLOSED，用户确认 1C）**：改为权威真值读取、写操作只入队并返回 accepted receipt、固定安全点 FIFO drain；移除了 staged overlay/provisional token。补充 Remove 递归/重复防护、决策 Hook 16/17 只读、pending-delete 实体写闸门、drain 中失效实体跳过、SetVar 变量 id 不被实体闸门误伤，以及 10 类 Action 的入队前只读校验。Money 只读属性（82）支持回调内读取权威 house 余额。
- **强类型 C# SDK 门面（`TypedApi.cs`）**：提供 `Techno`、`House`、`MapCell`、`MissionType`、`VeterancyRank`、`ModifierStat` 等属性/动词式 API；原始 `TryGetProperty/TrySetProperty/TryAction/TryModify` 仍保留但 `EditorBrowsable(Never)`。新增 `TypedApiProbeComponent` 与 `typed_csharp_facade_roundtrip` 真实多 tick 测试，样例迁移到强类型 API。
- **D11 / 多 pack 链式语义（CLOSED，用户确认）**：写/通知类 Hook 顺序调用、1C FIFO；决策/结果 Hook 16/17/22/23 链式，后 pack 基于累计结果继续修改；同包 `handledEver` latch、Launch 累计点保留（Points=null 时）均修复并有 native/CoreCLR/ext_probe 测试。旧预编译 pack 需重编（已文档化）。
- **D8 / Launch payload（PARTIAL）**：Hook 23 payload 从 48B append-only 扩到 80B，加入 `data0/data1`、`flags`、`origin_x/y/z`；生成器 + Rust 双层校验并补真实 FireWeapon bullet 3 帧飞行测试。剩余 elapsed 绝对帧、subject 仍为 bullet 而非 launcher、引用/cell u16 精度、无 per-hook/per-type 过滤等已明确登记。
- **D7 / 时序（PARTIAL）**：ObjectCreated 只在 Put/drain 后仍存活且非 pending-delete 时触发；Hook 20/21 改为 1-based pending tick；FrameEnd 派发集中处理 resume 漏发；Hook18 notice 测试补强。剩余 Hook20 非 DP Triggers head、Hook18 cell target、Hook5 清理后时序等已明确登记。
- **D6 / Loader 与 CoreCLR bridge 稳健性（PARTIAL）**：坏 descriptor/NULL describe fail-open、bridge sentinel + `last_error` 生命周期、多 pack 全量 hash 覆盖、hash 路径 Windows 别名、loader fixtures 清理、bridge `retired` 错误去重等修复；ext-native 7 lib + 7 bin + 6 fixtures tests、bridge 13 tests。
- **UI Phase A headless**：VUI1 帧协议、`UiBridge` 增量 diff/事件分发、参考 host/软件 PPM；自检 **116 passed / 0 failed**。D1 仍 OPEN：它是对齐 Oreo `client_node_*`/`ClientEventRecord`/`Gui`/`HudPaint` 语义的预览协议，不是实际 Oreo UI 接入。
- **Full-Win64 / D3 证据**：1469 个哈希中 1467 一致（2 个为前次运行回写的可写配置）；安装内历史日志证明 stock Oreo.exe 在 2026-12-14 成功运行并完成 2 人联机（4480 frames/89.779s/Vulkan/RTX 2060）。**这是 stock 运行环境证据，不是扩展层 E2E**；现成 stock `Oreo.exe` 无扩展加载器。
- **D19**：按用户决定保持 ENV/挂起；不逆向提取 Full-Win64 内嵌资产作为正式来源；client 仍缺 48 条编译期专有源资产，Hook 2/3 仍无 schema/callsite。嵌入来源已由 `specs/d19-embedded-assets-investigation.md` 查明（`include_str!/include_bytes!` 编译期进入 `.rdata`，非 .NET 程序集资源）。
- **D17**：项目名正式为 Oreo，公共 `Oreo*` 命名保留；D10 Windows x64 only（DEFERRED）；D4 11 个已知上游基线用户 WAIVED（仍记录、不允许新增失败）。

## 3. 仍存在的关键风险 / 缺口

1. **最大验证缺口：游戏本体内 UI/渲染/输入 + C# 扩展的真实运行 E2E 仍未验证（Round 50/51 已补真实零售数据 headless core E2E）。**
   - Round 50/51 的 `ext-e2e` 已在 Full-Win64 `Game\Data` + `2peaks.map` + 真实 core 模拟中验证 NativeAOT/CoreCLR loader、Hook、1C、state hash、Anim `Scripts=` 自动宿主、credits/state bytes 一致；这比合成 arena 更进一步。
   - 但 stock `Game/Oreo.exe` 不含我们的扩展 loader；真正带游戏内 UI/GPU/输入/音频的集成游戏本体仍未验证（D1 Phase B、D6 app 启动/错误回退、真实 GUI 存读档），仍受 D19 完整 Rust client/表现层源资产阻塞。
   - 因此对外表述要区分“真实零售数据 headless core E2E”和“集成游戏本体的游戏内 UI/输入 E2E”，不能把前者写成后者。**外挂启动器 ClientApp/BlazorCncnetClient 与游戏本体分离，不属于这里的验证对象；不需要改启动器或让扩展层接入它。**

2. **D19 是硬环境阻塞，不是继续投入 agent 能解决的工程问题。**  
   48 条 missing-asset 是 client 编译期输入（i18n/字体/特效/shader 等），Full-Win64 只有运行时结果；用户已选择等上游。Hook 2/3 `ScenarioStart/End` 仍缺 schema/callsite；client build 不通前无法验证。继续花 agent 搜索公开上游资产收益极低。

3. **强类型门面的测试覆盖（Round 46 时为冒烟，Round 48 已补 typed-action matrix）。**  
   Round 48 `TypedMatrixDemo`/`typed_action_matrix` 已对 Damage/Heal/Kill/Remove/FireWeapon/ConvertTo/Teleport 延迟落点/Attach+PlayAnim/LaunchSW/Detonate/Variables/CreateObject 等做后置断言；剩余 typed/raw 边界仍需 QA（见 §4.1 及 QA 报告）。

4. **UI Phase A 的 116 个自检证明的是“自有协议自洽”，不是 Phase B 兼容。**  
   VUI1 协议/参考实现是对 Oreo 游戏内 UI 语义的模拟；尚未对真实游戏本体 `Gui`/`UiTree`/`HudPaint`/输入路由验证。D1/D12 是**mod 接入游戏内 UI 的必需能力**（不是删掉/永不做）；应冻结 Phase A 协议扩面，等 extension-enabled 游戏本体可用后直接做 Phase B 对照，否则存在协议返工风险。

5. **D7/D8 仍为 PARTIAL，剩余点在文档中已明确但都带真实语义风险。**  
   D8：elapsed 为绝对帧而非相对发射、subject/cell 引用与 u16 截断、per-type 过滤、仅非 Inviso 飞行 bullet 触发、旧 pack 兼容；D7：Hook20 非 DP Triggers head、Hook18 cell target/发射准入后的后置闸门、Hook5 清理后时序。需要按实际迁移脚本需求逐个精化，不能仅靠文档标注当完成。

6. **D9/D18 剩余项主要是环境与兼容边界。**  
   D9 旧 `.sav` 夹具/迁移仍依赖上游同步；D18 的引擎类型过滤、SuperWeapon generation、projectile/snapshot 垂直切片已在合成场景验证，真实零售场景恢复仍归 D3/D4。混合 pack 未类型绑定组件“接受全部类型”是设计约定，不是 bug，应保持文档醒目。

7. **“全量测试通过”仍需带 WAIVED 前缀。**  
   6504 passed / 11 failed / 605 ignored 是当前状态；11 个失败为用户明确搁置的上游基线（D4 WAIVED），不是绿色套件，也不是扩展层失败。最终交付/CI/回归说明必须同时写这两个事实。

8. **文档体量与重复“当前状态”章节增加维护风险。**  
   `DEVIATIONS.md` 约 90 KB、`NIGHTLY-ACCEPTANCE.md` 约 30 KB，并保留 Round43/44/45/46 多个“当前状态”块和历史轮次；顶部表是当前权威但读者容易误读旧节。建议后续归档每个旧轮次，仅保留一份当前摘要 + 偏差表，避免验收口径再次漂移。

9. **独立 QA 仍有效：Round 44/45 抓到 Major 缺陷（SetVar 闸门、同包 Points=null、stale last_error、pending-delete 写）并已修复，说明 QA/复核角色有真实价值。**  
   Round 46 的强类型门面改动尚缺同等级独立 QA 报告（现有 QA Round45 针对 Round44/45），建议下一轮让只读 QA 专门审 `TypedApi.cs`/`typed_csharp_facade_roundtrip` 与 1C receipt/异常边界。

10. **随机数 API 仍是占位实现，不能支持脚本随机行为（新增评审项）。**
    > **状态更新（Round 47）：** 已按 Option A 落地：Host `ScenarioSeed` + `OreoRandom`（SplitMix64，域/句柄分离，`[SaveField]` 持久化），旧 `context.Random` 标 Obsolete；此项核对已解决（保留测试/禁用 API 要求）。
    - `Oreo/src/sim/ext_native.rs` 的 `host_random` 当前返回 `lo + (frame % (hi-lo+1))`：同一帧、同一范围内多次调用得到同一个值；不推进随机状态、不读取游戏 RNG、无种子、无存档/哈希状态。名为 `random` 但**不是实际随机流**。
    - 引擎已有三条 `SimRng`：`scenario_rng`（权威场景流，进入存档与 state hash，并有 slot-turn 子流语义）、`main_rng`（进程全局，不在存档/多人校验）、`mapgen_rng`（地图生成/桥修复）。脚本确定性随机应使用场景权威种子或独立扩展流，不能使用 `main_rng` 或未持久化的 .NET `System.Random`。
    - 仅暴露一个 seed 不能保证“和游戏同一份随机数”：游戏当前结果由 `scenario_rng` 的状态/游标决定，不只是 seed；即使同 seed，不同算法、不同调用次数/顺序、不同条件分支仍会 desync。
    - 推荐 v1（自有 mod）：Host API 提供只读的场景 seed/派生 seed，SDK 提供确定性整数 PRNG（SplitMix64/xoshiro 或与引擎同算法）；每个组件/实例/脚本用域分离种子（scenarioSeed + componentId + scriptId + stableHandle）拥有独立状态，状态通过 `[SaveField]`/`OreoScript` 进入存档和哈希。可避免扩展 draw 干扰原生 `scenario_rng` 序列，也避免实例间调用顺序耦合。
    - 若产品要求脚本与原生逻辑消费**完全同一条**流，则必须另外设计同步推进 `scenario_rng` 的 Host API，处理 D14 回调只读/队列模型与 slot-turn 分叉，并接受脚本 draw 会改变原生后续随机结果；这是更大的 ABI/快照/确定性改动，应作为单独设计决策。
    - 无论选哪条，必须补：跨客户端/跨 NativeAOT-CoreCLR 同序列测试、save/load/回放后 RNG 状态一致测试、禁止 API/分析器（禁 `System.Random`、DateTime、Guid、`string.GetHashCode`、字典顺序）；当前 `host_random` 需被替换或标记弃用，不能保留为“看似可用”的随机 API。

11. **脚本绑定层次与 DP 模型不一致（新增评审项，需纠正方向）。**
    > **状态更新（Round 47/49）：** 已改为规则 INI `Scripts=` 目录 + `[OreoScript]` 无反射注册表 + Techno/Anim/Bullet/SuperWeapon 自动宿主（`AutoScriptHost.cs`、规则 `type_scripts`/`TypeScripts`、Pack.Round47/ScriptsCategories），`[OreoTypeBinding]` 退为 Hook 过滤；此项方向已纠正，以下保留为设计记录。
    - DP/Dionysus 的 canonical 入口是**类型 INI 的 `Scripts=` 列表**：`CommonTypeExtension.LoadFromINI` 用 `reader.Read(section, "Scripts", ref _scripts)` 读取类型段的脚本列表；`CommonInstanceExtension.OnAwake` 再 `CreateScriptable(Type.Scripts)`，对每个对象按列表创建多个脚本组件。因此 DP 中：一个类型可配置多个脚本；同一脚本类可复用于多个类型；分配关系是规则数据，不是 C# 源文件里的硬编码类型名；另有全局脚本。
    - 当前 Oreo 方案把 `[OreoTypeBinding(..., "GRIZ")]` 绑在全局扩展组件上，由引擎按类型名哈希过滤 Hook；`ScriptManager.BindType("GRIZ", factory)` 也仍是组件代码里的静态注册。`ScriptManager` 技术上能添加多个工厂，但配置方式仍是代码编译期，不是 DP 的 INI `Scripts=`；一个类型挂多个脚本、脚本复用、改规则不重编 C# 都没有真正实现。
    - **结论：`[OreoTypeBinding]`/类型哈希只能作为低层“全局组件按类型过滤 Hook”的优化，不应成为细粒度对象脚本的作者模型。** 对象脚本层应回到 DP 的 `Scripts=`：
      1. SDK 源生成器从 `[OreoScript("稳定脚本名")]` 类生成脚本名→工厂的注册表（无运行时反射；脚本名可在 manifest/规则中引用；重名/缺失由 analyzer 报错）；
      2. 引擎规则层保留并哈希每个类型段的 `Scripts=` 脚本名列表（Techno/Anim/Bullet 等适用类别；与 stock 的 AI `ScriptTypes` 明确区分）；通过只读 Host API 暴露给 SDK/加载器，或由引擎在对象 Birth/Put/类型转换时发出脚本挂载目录；
      3. SDK 在对象创建/首次 Put 时按类型列表创建多个 `OreoScript` 实例（同一对象可多个脚本、同一脚本可跨类型），按 INI 顺序或依赖排序确定顺序；移除/转换/所有者变化/存档恢复沿用现有 per-handle 实例表与工厂恢复；
      4. 现有 `ScriptManager.BindType`/`SyncTypeBindings` 降为兼容/备用 API；`[OreoTypeBinding]` 继续只服务全局组件的 Hook 过滤；当前 `TypeBindingProbeComponent` 的 demo 应改成 INI `Scripts=` 驱动，以验证真实 DP 迁移；
      5. 补测试：一个类型 `Scripts=A,B`、两个类型共享 A、未知/重复脚本名、空列表、转换/移除、GameSnapshot 存读档/重放、NativeAOT/CoreCLR 结果一致、不得在 AOT 用反射扫描。
    - 这一步不影响已经完成的脚本实例状态/恢复/快照、类型哈希低层过滤、强类型 API；它纠正的是“谁决定对象挂哪些脚本”这一层。若继续以硬编码 `[OreoTypeBinding]` 作为主要写法，DP 迁移和 mod 的组件化会受限，属于方向性错误。

## 4. 建议下一步（按优先级）

1. **不要再增加 Hook/Action/UI 协议面**（除真实迁移必须的）；把 Round 46 typed facade 的剩余动词测试补齐，并做一次只读 QA。
2. **真实环境解锁**：等待/取得完整上游源码和资产，生成 extension-enabled Oreo.exe；在此之前 D1 Phase B/D6 E2E/D3 扩展层真实对局只能保持明确阻塞。若只做 stock 运行验证，不能替代扩展层 E2E。
3. **D8/D7 剩余项按具体脚本迁移逐一精化**：优先 elapsed/引用编码、Hook20 head/FrameEnd、Hook18 目标/闸门语义；每个改动保持默认单测 + 真实帧测试。
4. **文档收敛**：一轮一份当前摘要；`DEVIATIONS.md` 历史移归档，顶部只留本轮状态；基准在代码路径（typed/1C/script）变化后需要时再刷新，但继续强调微基准边界。
5. **平台/CI**：D10 仍只 Windows x64（DEFERRED）；CI 未启用，若有发布计划再单独决策，不阻塞当前原型。

## 4.1 Round 47–50 后的追加评审项（2026-12-19 晚）

### 12. 强类型门面已存在，但 raw ABI / packed 常量仍泄漏到公共 SDK 与样例（不健康，未完成收口）

- `TypedApi.cs` 已提供 `Techno`/`House`/`MapCell`/`ObjectType` 等强类型属性/动词，Round 48 typed-action matrix 已覆盖；**不是“强类型封装没做”**。
- 但：
  - `ExtensionContext` 仍公开 `TryGetProperty/TrySetProperty/TryAction/TryModify`（仅 `[EditorBrowsable(Never)]`，不是编译期隔离），约 157 处调用分布在 23 个文件；
  - 约 53 处 packed 十六进制常量分布在 20 个文件（包括 `ChainAlpha/Beta/Gamma`、`ActionProbeDemo`、`ScriptsDemo`、`DamageDemo`、`CoreClrHost` 探针；`TypedApi.cs` 内是 internal `PackedReference`，属正确封装）；
  - 典型 `TargetCell = 0x0002_0000_0007_0007L` 是 kind=2（Cell）+ X=7 + Y=7 的 ABI 位布局，出现在业务样例里会教坏用户；`MapCell.At(7,7)` 才是公开写法。
- 需要收口：把 raw Host API/ABI structs 移入独立 `Raw` 层或改为 internal + `InternalsVisibleTo`（生成/探针测试），公共 `ExtensionContext` 只保留强类型门面（或 raw 方法至少 `[Obsolete]` 且不出现在普通模板/示例）；全部业务样例迁移到 `MapCell`/`House`/`ObjectType`/typed verbs；raw ABI 测试集中到 `extensions/tests` 或 `samples/raw-abi`，不再公开暴露 packed layout。
- 这项是 API 封装卫生问题，不是强类型方向问题。

### 13. Rust↔C# 类型/ABI 映射仍是手工维护，缺少自动生成与上游同步检查

- 当前事实：`specs/api/oreo-ext-api-v0.json` 手工维护，`extensions/src/Oreo.Extensions.Sdk/Abi.cs` 的枚举/常量/`[StructLayout]`/payload/result/Host API 函数指针手工维护；仓库中没有任何脚本/生成器从 Rust ABI 或 schema JSON 生成 `Abi.cs`（`OreoExtensionGenerator` 只生成组件 dispatch/exports/状态序列化）。因此“API schema 是唯一事实来源”尚未在构建链上落实，新增/修改 Hook/Action 时需多处同步，存在漂移风险。
- 建议把 raw ABI 改为**单一事实来源 + 自动生成**：
  1. 以 Rust `#[repr(C)]` ABI 定义/schema 为源，或共享 schema JSON（类似官方 wasm-sdk 的 `tools/abi.json`）为源；选一种，不再双向手写；
  2. `xtask`/生成工具输出 `Abi.g.cs`（struct/字段/offset/大小、hook/property/action ID、枚举、Host API 函数指针、payload/result 视图、基础 dispatch 骨架），同时生成 Rust layout/size/append-only 断言；
  3. CI 重新生成并 `git diff --exit-code`；ABI minor/append-only、旧 ID 不复用、payload/result 长度校验自动检查；
  4. 与官方 `YuriPlanet/wasm-sdk` 的 `abi.json`/`vera.cs` 风格对齐，便于上游变化时先导入再追加 native 专属项；但 native Hook/call-site 语义仍映射到本 fork。
- 不能完全自动生成的部分：强类型语义 API（`Teleport(MapCell)`、`CreateObject(MapCell,ObjectType,House)`、`Modify` 的 packed 参数/校验、句柄/所有权约束）、`[OreoScript]` 目录与 `Scripts=` 规则解析、引擎 Hook 调用点/时序、存档语义和测试；这些需要手写或 schema 注解 + reviewer。
- 上游 Oreo 变化时：raw ABI 表/结构体/字段映射可自动重生成并靠编译+layout测试发现破坏；Rust 内部实现/调用点/时序变化不能自动映射，仍需人工迁移并在 `hook-callsite-mapping.md` 与测试中确认。当前没有任何自动生成/同步步骤的验证，建议列为 M1.5 工具债。

### 14. 用户决定：跨 ABI 的 C# struct 也必须是生成物，不得手写（2026-12-19）

- **约束**：`OreoHostApi`、`OreoRuntimeDescriptor`、`OreoHookCall`、所有 Hook payload/result、Launch/伤害等数据 struct、数字 ID/枚举、位打包 helper、布局断言——凡跨 Rust↔C# 二进制边界的 struct/常量/布局，必须由唯一 schema/IDL 生成，不允许手写第二份 `Abi.cs`。
- **允许手写的只有语义层**：`OreoScript`/组件业务类、`TypedApi` 的参数校验/业务动词、策略/生命周期/存档迁移、行为测试和设计文档；`TypedApi` 的打包 helper 也建议由生成器产出，业务代码只使用 `MapCell.At`/`House`/`ObjectType` 等语义类型。
- **验收**：`Abi.g.cs`（生成头/禁止手改）、Rust layout/size/offset 断言、ID 唯一/append-only 检查、CI 重新生成后 `git diff --exit-code`；新 struct/字段若不通过生成器不能合入。手写 packed 引用（如 `0x0002_0000_0007_0007L`）只允许存在于生成/ABI 测试内部，普通 sample/模板禁止。
- **上游变化策略**：schema/ABI 是我们的稳定扩展契约；上游内部 Rust 重构不得直接改变它。若扩展 ABI 变更，按 minor/append-only 或 major 版本拒绝旧 pack；变更 raw 绑定自动重生成，Engine Hook 调用点/时序仍需人工迁移与测试。

### 15. 范围对齐：游戏本体 UI 扩展 vs 外挂启动器（2026-12-19）

- 扩展层是给 **mod 作者**用的；不是让玩家单独安装一个 C# SDK/GUI 应用。发布形态是**集成的游戏本体（Oreo fork + C# 扩展）**；外部 CnCNet `ClientApp/BlazorCncnetClient.exe` 只是独立的外挂启动器，和游戏本体分离，**不要求扩展层接入它、也不为它做扩展 E2E**。
- **C# 扩展必须能接入游戏本体已有 UI/表现层**：UI 布局/节点树/状态模板/渲染管线/输入路由仍然是 D1/D12 的目标，不能因“不需要单独 GUI”而移出范围；设计仍是复用 Oreo 已有 UI，以 batch draw command 为主、`ObjectRender` 可选，不复制 DP SharpDX/WinForms 自绘。
- **“通过 C# 在游戏内绘制 UI”的准确含义**：C# 扩展可以在运行时主动向游戏内 UI/表现层提交并更新界面元素和绘制内容——例如面板、HUD/战术覆盖层、自定义控件、文本、图片、矩形/线条/图标、进度条、状态条、批量 draw command；同时接收输入事件/命中测试/焦点。最终由 **Oreo 游戏本体的 UI 布局/渲染管线/GPU 后端**绘制进游戏窗口，输入事件再由引擎路由回 C# 组件。不是 C# 自己开窗口、建 GPU context、用 SharpDX/WinForms 自绘，也不是外挂启动器的大厅 UI。
- 当前实现状态：Round 43–52 的 `UiFramework`/`UiBridge`/VUI1 是 headless 自检与协议预览（116 项通过），**尚未接入游戏本体真实 `[VeraUI]`/节点/`HudPaint`/GPU/输入**；D1/D12 仍 OPEN/PARTIAL，必须先有可编译扩展的游戏本体（D19 完整表现层源资产）才能完成 Phase B。
- 因此“真实 GUI/客户端 E2E”在本文的准确含义是：**集成后的游戏本体（含游戏内 UI/GPU/输入/音频）在真实地图上加载该 C# 扩展并跑通**；不是外挂启动器，也不是 Round 50/51 的 headless core E2E。当前 D1 Phase B/D6 真机 E2E 仍受 D19 的 Rust client/表现层源资产缺失阻塞；D19 的 48 条缺失资产属于编译游戏表现层，不是外挂启动器。
- Round 50/51 headless 真实零售数据 E2E 只证明核心模拟/loader/Hook/脚本/state hash；不能替代游戏内 UI/渲染/输入的 Phase B 验证，也不能把外挂启动器的存在当作客户端扩展集成已完成。

### 16. Ares/Phobos TechnoExt 式对象扩展字段尚未成为 SDK 一等公民（2026-12-20 追加）

- 用户进一步澄清：这里说的“给每个单位加字段”并非 DP `Scripts=` 可选脚本，而是类似 Ares/Phobos `TechnoExt`/`ExtData` 的**每个对象自动拥有扩展数据**：所有单位各有一份 `Counter` 等字段，加字段应主要是一行声明，框架自动管理创建/访问/生命周期/存档。
- 当前只能是手工过渡方案，不满足该体验：
  1. 全局 `[OreoExtension]` 组件自己用 `Dictionary<ulong,long>` 按 handle 存字段，还要手写 `OnSaveState/OnLoadState` 排序序列化、清理与访问 AP；
  2. `OreoScript` 仍是 DP 可选脚本模型，Techno 需组件驱动 `ScriptManager.SyncFromPlan`/`SyncFromRules`，状态还要手写 `WriteState/ReadState`；它不能直接等价 `TechnoExt`。
- 建议新增 SDK 一等抽象（名字可另定）：`[OreoObjectExtension(Owner = ObjectCategory.Techno)]`，目标写法：

  ```csharp
  [OreoObjectExtension(Owner = ObjectCategory.Techno)]
  public sealed partial class UnitCounterExt
  {
      [SaveField] public long Counter;
      public override void OnTechnoUpdate(long frame, ExtensionContext ctx) => Counter++;
  }

  // 其它组件/脚本访问
  var ext = ctx.Ext<UnitCounterExt>(call.Subject); // 或 ctx.Techno(subject).Ext<UnitCounterExt>()
  ext.Counter++;
  ```

- 生成器/运行时需提供（全部在 C# SDK 与扩展状态层，**不改 Rust 引擎字段/布局**）：
  1. 每 category 的 per-handle store，按 stable handle 自动拥有/按需创建 `UnitCounterExt` 实例，对象销毁/移除自动清理；
  2. 将扩展类 Hook 方法接入自动生成的全局 relay（Techno/Anim/Bullet 等已有 Hook 和 handle 足够），mod 作者无需另写驱动组件或给每个类型加 `Scripts=`；
  3. `[SaveField]` 自动生成扩展数据序列化（包括基础集合类型）、schema 版本/迁移、确定性排序，并进入 OEX1/state hash/GameSnapshot；读档按 handle 恢复，转换时保留/可配置重置；
  4. 生成器扫描注册表、无运行时反射，NativeAOT/CoreCLR 行为一致；普通 mod 无需接触 `PackedReference`、raw ABI 或手写二进制。
- 与 `OreoScript` 的关系：`OreoObjectExtension` 对应 Ares/Phobos `TechnoExt` 固定 per-object 数据；`OreoScript` 保留为 DP 可选行为脚本（INI `Scripts=`、多脚本/跨类型复用）。两者共存，各司其职。
- 验收：新增一个字段只需在扩展类声明一行（加 Hook 行为时再写 override）；不需要手写字典、`WriteState/ReadState`、驱动组件或每类型 INI `Scripts=`；字段经移除、转换、存读档、重放后正确，NativeAOT/CoreCLR 一致；不新增任何引擎侧 mod 专用字段或每字段 ABI 改动。当前 SDK 未实现此抽象，列为下一项 SDK 体验债（优先级与 ABI 生成/Raw 收口同级）。

### 17. 强类型 INI 读取（DP/Ares `TypeExt`/`[INIField]` 体验）纳入评审（2026-12-20 追加）

- 用户要求把**强类型读 INI**也纳入评审和 SDK 规划：mod 作者不应在运行时手写 `GetString`/解析、`TryParse`、字典查表才能读取类型/规则段上的自定义字段。目标体验类似 Ares/Phobos `TechnoTypeExt` 的 `[INIField]`，但实现要在 C# SDK/生成器而不是把字段加进 Rust 引擎类型。
- 建议的 authoring 形态（名字可再定）：

  ```csharp
  [OreoTypeExtension(Owner = ObjectCategory.Techno)]
  public sealed partial class MyTechnoTypeExt
  {
      [OreoIni("AuraRange", Default = 5, Min = 0, Max = 100)]
      public int AuraRange { get; init; }

      [OreoIni("Enabled", Default = true)]
      public bool Enabled { get; init; }
  }
  ```

  脚本/强类型对象直接访问：

  ```csharp
  var cfg = context.Techno(handle).TypeExt<MyTechnoTypeExt>();
  if (cfg.Enabled && cfg.AuraRange > 0) { ... }
  ```

  类型扩展按类型缓存一次（类型引用/类型名哈希），不是每个对象一份；所有脚本/对象共享同一份只读类型配置。需要 per-object 可变状态时仍用 §16 的 `OreoObjectExtension`。
- 生成器/Reader 需支持：
  1. 强类型类型：bool/int/uint/long/ulong/float/double/enum/string、定长结构、逗号列表/集合，带默认值、范围/枚举校验、错误信息（section/key/type/实际值）；
  2. 与 `$Include`/`$Inherits`、rules/art 多层覆盖、mod overlay、地图/模式规则覆盖后的**最终合并值**一致；
  3. 无反射 AOT 解析（生成解析代码或生成的描述符），NativeAOT/CoreCLR 结果一致；字段名/类型/默认值在编译期检查；
  4. 类型扩展只依赖规则/配置，不是每对象状态；其值进入规则/包身份与联机校验；不允许运行中在 Hook 里临时读磁盘或与本地文件不一致；
  5. 错误策略明确（加载失败 / 警告回退默认值 / 拒绝场景）并按 schema 版本管理；未知键/缺失键行为可预测。
- 数据来源的架构选择（都要求引擎/生成器保持“通用”，不能每个 mod 字段去改 Rust `ObjectType`）：
  - **推荐（若需要 INI 可编辑 + 地图/模式覆盖）**：在引擎规则加载层增加**一次性通用的 extension metadata 保留/读取通道**：只按 manifest/schema 声明的扩展键（或专用命名空间）保留最终合并后的原始字符串/列表，并将其纳入规则哈希和网络身份；Host API 按 (category,typeHash,key) 返回，C# 生成读取器做强类型解析与缓存。引擎不知道字段语义，也不新增每 mod 字段。
  - **零引擎改动的过渡方案**：构建时从 mod 自己的 INI/JSON 生成 C# 配置表（或由 SDK 在扩展初始化读取带 manifest hash 的 mod 配置文件）。优点是完全不动引擎；代价是不能自动获得地图/模式规则覆盖，改 INI 需重建 pack/重启且必须保证联机文件一致。
  - 不建议 C# 在每次 Hook/对象更新时读本地 INI；也不建议为每个自定义键改 Rust `TechnoType`/`RuleSet` 结构体。
- 与现有/规划分层的关系：
  - `[OreoTypeExtension]` = Ares/Phobos `TechnoTypeExt` 式**类型级静态配置**，不是每对象字段；
  - `[OreoObjectExtension]` = 每对象自动扩展数据（§16）；
  - `[OreoScript]` = DP 风格 INI `Scripts=` 可选行为脚本；
  - 全局 `[OreoExtension]` 保持全局服务/状态。
- 验收：新增一个类型扩展字段在 C# 中只需声明字段/属性 + `[OreoIni]`；无需手写 INI 解析、无反射、无每字段引擎改动；同一类型所有对象/脚本读到同一份不可变最终值；类型转换后按新类型的最终配置读取；存读档/重放/联机不同步测试；NativeAOT/CoreCLR 一致；错误键/越界值有确定性报告。列为与 §13/§14/§16 同级的 SDK 工具/体验项。

## 5. 结论

**Round 47–51 后状态：方向正确且进展显著，已从合成垂直切片推进到真实零售数据 + 真实 core 的 headless E2E（NativeAOT/CoreCLR 一致），并完成随机 Option A、DP `Scripts=` 三类脚本自动宿主、强类型门面与 typed-action matrix。**

当前最该收口的代码/工程问题是 **API 与 ABI 卫生**：

1. raw `Try*` API、packed 引用常量与 raw struct 不再暴露给普通 mod/样例；强类型门面成为唯一公开入口；
2. 建立唯一 schema/IDL 并自动生成 Rust/C# 的 ABI struct/常量/布局/payload/result/基础绑定（含生成的 C# struct，不能手写 `Abi.cs`）；CI diff 与 ABI 版本检查；
3. 继续保留手写语义层（业务动词、脚本/规则/存档/生命周期），但不得让手写副本定义 ABI 布局；
4. 集成游戏本体的真实 UI/渲染/输入 E2E（D1 Phase B）、D6 app 启动与 D19 表现层源资产仍受完整环境阻塞；外挂启动器不在范围内。D7/D8/D18 剩余按真实迁移逐项精化；D4 的 11 项是用户 WAIVED，继续记录且不可新增失败。

> 2026-12-20 追加：第 10/11 项已由 Round 47/49 解决；第 12/13/14 项（raw API 泄漏、ABI 映射未生成、跨 ABI struct 必须生成）、第 16 项（Ares/Phobos `TechnoExt` 式对象扩展数据抽象缺失，当前只有手工字典/手动序列化过渡方案）与第 17 项（强类型 INI 读取/类型扩展配置，需要生成器 + 通用 extension metadata 通道）是当前未完成的 SDK 工具/体验债。真实零售 headless core E2E 已通过，不代表游戏本体内 UI/渲染/输入的 Phase B E2E 已完成；外挂启动器不属于验证范围。

---

## 19. Round 61 最新复核（2026-12-20 晚）

### 19.1 总体判断

**Round61 是对 §18.5 优先清单的高质量执行：此前最不确定的“真实游戏窗口内 C# UI 绘制/输入”已有真实客户端 trace-level 闭环证据；canonical 账本已纠正；QA 发现并修复了 R60 在真实 fresh host 上会阻断 Pump 的 Major 缺陷；C# 快速循环与 ABI 冻结进入有报告的工程化阶段。**

当前定位：**真实客户端内的 UI/扩展垂直切片已从“真实类型 headless”推进到“真实 app 接线 + 输入 → C# 回调 → 重绘 → 回放”的可运行闭环，但仍不是像素/视觉、真实 OS 键鼠、多局/存档/联机/发布验收完成。** 继续按可行性工程原型评审，不拔高为生产就绪。

### 19.2 本轮新增的有效证据

1. **UI Phase B2 真实客户端 trace-level E2E PASS（最大进展）**
   - 新 debug `vera20k.exe`（142,786,560B，sha `f4cb7a17…d7287`，mtime 19:39）含 `MatchState::ext_ui`、`App::render_frame` 调用、真实 `dialog_ui.gui_mut()`/BitFont 布局、renderer 上传 `ext_ui` buffer、真实 Solid/Glyphs draw runs（module Overlay 后、tooltips/dialogs 前）、`picture_key` 进 redraw gate、真实 pointer/keyboard callsites 和 teardown。
   - `client-ui-e2e.ps1` 6 次 `-SPAWN -NOAUDIO` 隐藏窗口、180 帧离线遭遇战全部 exit0/clean；control 无 overlay/extension 行；autodiscovery `Pack.UiOverlay` 后真实 app trace：`applied gen=1 nodes=3 runs=4 instances=21` → `drawn runs=4 instances=21` → hover/press/focus/click@96,125 → C# `toggle overlay.toggle Toggle→Toggled clicks=1 frame=61` → `applied … instances=22` → `drawn 4/22` → Leave `cleared gen=2 inactive`。两点 repeated runs 的 Rust 13 行与 C# 4 行 transcript 各自确定；`--replay-verify` control/mod 互拒且匹配通过；点击不改变 sim hash、归一化 replay 与静态 pack 一致。
   - 说明真实 app 的渲染/输入接线、C# `UiBridge.Pump`、Host API 4 callbacks、VUI1 mailbox/Gui/HudPaint、重绘与生命周期方向已打通；这不是纯 fake-host 单测。
   - **硬边界**：**trace/count-level，无 GPU readback、截图、像素 diff 或人工可见窗口验收**；`drawn` 来自真实 draw pass 自己的 change-only trace，不是独立 framebuffer 观察。真实输入是由 `-SPAWN`-only 环境变量合成 frame-pixel 坐标，调用真实 `dispatch`/`input` 函数（不是 OS 窗口消息/窗口 offset/真实 zoom 全链路）；只测按钮中心一次 hover+左键；无双击/外部点击/多分辨率；**真实键盘 Tab/BackTab/Enter/Escape 未在真实客户端测**（仅 headless 逻辑）；只直接观察 Leave 的 teardown，pause/menu/load/restore 未逐路径真机；**CoreCLR UI pack 未在真实客户端跑**（真机只 NativeAOT）；仍是 debug exe、隐藏窗口、离线 180 帧、1 人类+1 AI。D1/D12 保持 PARTIAL 正确，不能写“UI 已在游戏内显示并经视觉验证”。

2. **QA R60 Pump F1–F4 修复（避免“fake-host 全绿但真机卡死”）**
   - QA 发现 committed R60 的 Major：fresh active host `ExtensionUi.Pump` 先 poll，Rust `ui_poll_input` 在 owner=None 返回 -4，导致 C# 永远 Refused/不 Submit；另有 quarantine 永久卡死、reset 后 generation race、OnClick 内 UiReset 重入 NRE。R61 已修（owner=None poll→0、Disabled(9) reset/等待 generation、reset pending gate、dispatch 每次检查 bridge/reset），C# harness **452/452**（trace-on **463/463**），真实客户端 UI E2E 6 runs PASS。
   - 这是 QA 与真实客户端 probe 价值的再一次直接证明：fake-host/headless 测试无法替代 fresh-host 集成；报告已保留旧缺陷记录。剩余 QA F5 nit（超长 submit 检查顺序）与 F6 latent（NativeState drop 未 unregister，当前不可达）记录未修，可接受但需跟踪。

3. **事务回滚补齐（§18.4-3 大部分解决）**
   - **generated loader 全事务**：`OreoExtLoadState` 在 mutation 前捕获所有组件 `WriteState`、AutoScriptHost trailer、OEXT snapshot；任何非成功退出（外层 trailing、component/auto/script exception、OEXT 坏 magic、长度/trailing）都恢复全部 sections，同时保留原返回码/legacy 布局兼容。C# 真实生成 pack harness **34/34** 覆盖截断/尾字节/坏 magic/多 sections 回滚；既有 qa-f1 94、qa-minor 98、object 305 通过。
   - **snapshot admission 先验后装**：`load_with_resources` 改为 `read_header → decode_admitted(validate + install manager stores, 不调 extension) → require_player_resources → install_extension_state`；`load_state_bytes` 先校验长度帧再安装；多 runtime 失败回滚前面已提交 runtime；新增 NativeAOT+CoreCLR 两个 Rust tests，在 R61 运行通过（`ext_native` 44 + integration 5）。
   - **仍开边界（如实）**：`app/persistence/resource_load.rs::prepare_resources` 在 `load_with_resources` 成功后的 app-level checks（地形/维度/光照/radar/theater/fixed ART hash 等）仍可在 extension 已安装后拒绝——需 app prepare/commit split 或 whole-prepare rollback；多 runtime rollback 重读捕获字节会 re-arm 早期 runtime 的 restore-pending flag；失败 `save_state` runtime 无法引擎回滚；legacy 无 R59/R61 rollback 的 pack 可能留部分状态；回滚触发 `OnLoadState`。这些是真实失败路径残余，不能宣称所有事务已闭。

4. **C# fast loop 与 ABI 1.x 冻结（§18.4-5 有实质进展）**
   - `fast-csharp.ps1`（PS5.1，**不调 cargo**）：默认 warm **39.88s**（outer 42.6s），19/19 stages PASS、1021 managed checks，覆盖 SDK build、4/18 NativeAOT packs（Round47/TypedIni/ObjectExt/UiOverlay）+ 2/11 CoreCLR packs（ObjectExt/UiOverlay）+ 6 个 probes/harnesses（其中 UiAbi 默认旧 395）。定向 UI `-Packs ... -Probes UiAbi,TypedIni` **14.94s** 7/7；`-Quick` warm **3.09s** 5/5、129 checks；fresh host `-Quick -RequireFreshHost` **4.93s** 5/5 PASS；stale host 明确 `HOST STALE`，缺失/`-RequireFreshHost` stale exit2。首次 default1 因脚本自动探测选错 probe DLL 失败，修复后 default2 PASS；该 bug 记录如实。
   - **边界**：默认是**子集**（4 NativeAOT+2 CoreCLR packs 与 6 个 managed/fake-host probes），不是全量等价验证；默认 19-stage 未在 fresh host 重跑（fresh 只证 Quick 5 stages）；旧 host 11:52 与 ABI 17:31/代码更新 stale 的事实由脚本报告；它不能替代全量 Rust、真实客户端或 CoreCLR runtime 验证。`-AllPacks` 未测。报告与脚本本身清晰，应作为日常 C# 迭代入口纳入团队工作流。
   - **ABI 1.x freeze policy**：`specs/abi/abi-1.x-compatibility-matrix.md` 冻结 R60 144B `OreoHostApi` 基线，只允许显式评审的 tail append，列出 104/112/144 host × 104/112/144 pack 矩阵、guards、legacy 行为。**值得注意的是矩阵中 112B host 有 R60 PAGE_NOACCESS canary 直接证据；104B host canary 与二进制 legacy pack×144 host 明确标 expected/to-test 未执行**；因此“冻结政策+生成断言”成立，但全兼容矩阵尚未全部运行。R61 无 ABI/schema 变更，`abi_gen --check` PASS。

5. **canonical 文档账本更正已完成（§18.4-1 关闭）**
   - `DEVIATIONS.md` 新顶块撤销 D19 的“缺 48 条资产/等上游/environment”前提，改 D19 PARTIAL（仅 Hook2/3 `ScenarioStart/End` 语义 OPEN）；D1/D12/D3/D6 改 PARTIAL 并逐项列已证/残余；D4 WAIVED + 当前 Round60 基线；同步 `NIGHTLY-ACCEPTANCE.md`、`README.md`、`PROGRESS.md`、`specs/asset-materialization.md`、`specs/d19-embedded-assets-investigation.md` 与 API/架构/UI/RNG/reentrancy/hook mapping 文档；历史轮次保留为快照并加 errata。`ledger-correction-r61-2026-12-20.md` 给出 before/after 证据索引。
   - **评审判断**：此项缓解，文档不再以错误环境前提阻塞 D19/D1/D3/D6；保留的残余列表与事实一致。唯一注意：`README` 顶部仍同时保留“Round61 进行中”的编辑提示与已完成的 R61 块（叙述层重复），以及一些旧文档的历史“待 upstream”措辞需靠顶部提示消歧；不影响当前状态判断，但建议后续保持单一最新块。

6. **真实客户端经验在本轮的表现**
   - Round61 重新编译的 `vera20k.exe`（debug，22m26s，142,786,560B）真实 UI E2E 6 runs 的每个日志都验证 OS cmdline `-SPAWN -NOAUDIO`、音频标记 0、无 panic/ERROR/validation、clean shutdown；这补充了 R60 muted 回归。核心 baseline 与 replay 证据仍以 artifact 为准。

### 19.3 当前验证状态（Round61 精确口径）

- Rust core lib full：**6541 passed / 11 WAIVED failed / 605 ignored = 7157**（直接运行 Cargo 已构建的 core test exe，`artifacts/round61-core-full-suite-direct.log`，85.11s）；+ `ext_native_host_contract` integration **5 passed** = **6546 passed / 11 WAIVED failed / 605 ignored = 7162**。
- **官方 `test-engine.ps1 -Full` 在 R61 没有完整跑到自然结束**：integration 5/5、Pack.All 44/44 通过后，脚本进入下一 section 时在共享负载机器上再次触发 monolithic core test 重建，lead 中断重复重建并用已构建的 core test binary 直接跑完 core lib suite。因此 6546/7162 是“分段实测合并”，不是一次端到端全脚本绿色日志；应如实说明，修好/重跑一次完整 `test-engine` 前不要把历史 `ENGINE REGRESSION CHECKS PASSED` 文案套到 R61 尾部。
- `build-and-test.ps1` → ALL BUILD AND PROBE CHECKS PASSED；`abi_gen --check` PASS；UiHeadless 116/116、qa-f1 94/94、qa-minor 98/98、object 305/305、C# qa-txn 34/34、Pump harness 452/452（trace-on 463/463）、TypedIniProbe 13/13；C# fast loop default2 19/19/1021 checks（子集），fresh quick 5/5/129。
- 真实客户端 UI E2E 6 runs PASS（trace-level）；真实客户端扩展/credits/对象/typed-INI/SW 回归证据仍成立；11 失败仍是用户 WAIVED 已知基线，不允许新增。
- **未重新运行/待验证**：`Oreo/src/app/ext_ui` 的 15 个 client unit tests 与 `redraw_gate` （报告明言 R61 未重建/未跑；真实客户端 E2E 已实际走过渲染路径）；`ui-probe` 没有 CoreCLR real-client UI；UI 视觉/像素/OS 输入/键盘真机/多分辨率/多路径 lifecycle 未验证。

### 19.4 仍存问题与风险（按优先级）

1. **UI trace-level ≠ 视觉验收；下一步必须补独立 readback/像素或人工可见证据**
   - 现在能证明“真实 app 收到 VUI1、应用到真实 Gui/HudPaint、向真实 GPU draw pass 发出了 4 runs/21→22 instances、点击进入 C# 并触发重绘”，但不能证明 framebuffer 像素正确、字体/主题/布局/坐标在真实屏幕可见、stock 视觉未受污染、zoom/窗口坐标映射正确。`note_draw_evidence` 是**被测代码自己的 trace**，不是独立观察；需要有界 offscreen readback/截屏 diff（不依赖 CUA）+ 至少一张真实可见窗口人工/截图验收；否则 D1/D12 不能从 PARTIAL 升级到完成。继续覆盖真实 OS pointer/keyboard（Tab/Enter/Escape、Shift+Tab、焦点恢复/释放）、CoreCLR UI pack 真机、pause/menu/load/restore 逐路径 teardown、双击/外部点击/多分辨率/缩放窗口。
2. **事务残余仍未全闭**：app-level `prepare_resources` 后置校验（fixed ART hash/terrain/dimensions/lighting/radar/power-bar/theater）在 extension 已安装后拒绝 → 仍无回滚；需 prepare/commit split 或 whole-prepare rollback。engine/scenario epoch id 仍未实现（same-seed 新 match 第 1 tick 的 handle 碰撞/Anim-Bullet-only/no-commit 仍开），仅设计文档；失败 `save_state` runtime 不可回滚、legacy pack 无回滚为已知边界。真实 save/load 场景变多前应作为 QA 优先项。
3. **快速循环是有效的“子集迭代工具”，还不是替代验证**：default 39.88s/1021 checks 只覆盖 4+2 packs 和 fake-host/managed probes；fresh host 只重跑 Quick 5 stages；默认 warm 还标记 HOST STALE。应将其定位为开发内循环，并在 CI/提交前仍跑真机 E2E + 完整 ABI/schema + Rust suites；后续可在 uncontended 环境重跑 fresh host default/AllPacks 并记录，避免把“39.88s 快”误解成“完整测试时间”。
4. **ABI 冻结是政策级，未覆盖全部兼容矩阵**：112B host canary 有直接证据，104B/legacy-pack 等组合标 expected/to-test。需要按矩阵逐项补运行证据（至少 104B canary + 二进制 legacy pack×144 host），并把“任何 append 需要显式评审 + 新字段 offset/guard/lock/assertion”固化成生成器/CI 检查；否则下一次新 HostApi 追加时容易重回手工同步风险。
5. **验证脚本完整性/资源调度**：R61 full `test-engine` 被共享 target lock/重编打断，靠手动直接跑 core binary 补证；这是可接受的诚实记录，但官方验证入口不能自然完成，是工程流程债。需要解决 cargo 测试 target 的增量重建/并发锁调度，或让 `test-engine` 支持“复用已构建 test binary direct run”并可审计（记录 hash/mtime），同时完成 `ext_native.rs` 拆分第三片降低 rebuilding；`ext_native.rs` 仍约 396KB，22m26s 的 vera20k build 说明构建优化远未结束。
6. **上一轮对象扩展/typed INI 的 MVP 边界仍在**：OreoObjectExtension 真实帧/真机只证 Techno，`[SaveField]` 仅标量/`OreoRandom`；无集合/struct/enum/flags；回调异常无 per-instance 隔离；Anim/Bullet 未真机；无多 pack/性能；OreoTypeExtension 仅标量+单 enum，无 rules epoch/hot reload，真实客户端未逐值验证；无像素/代码审计可覆盖所有这些。不要因快速循环/新 UI 让这些残留被遗忘。
7. **真实客户端范围仍小**：所有 UI/扩展 E2E 为 debug exe、隐藏窗口、`-SPAWN -NOAUDIO`、离线 180 帧、1 人类+1 AI、无真实人为键鼠、无多人/网络、无真实存档/读档流程、无发布性能。D3/D6/D18 PARTIAL 合理；外挂启动器不在范围。

### 19.5 下一步建议（按优先级）

1. **把 UI 从 trace-level 推到独立可见/像素证据**：加 framebuffer readback/截图 diff（offline test-only，静音不 CUA）或人工可见窗口验收；覆盖真实 OS 鼠标/键盘（含 Tab/Shift+Tab/Enter/Escape）、缩放/窗口偏移、外部/禁用/双击、pause/menu/load/restore 逐路径 teardown、CoreCLR Ui pack 真机。未过之前 D1/D12 保持 PARTIAL。
2. **关闭事务/epoch 残余**：app `prepare_resources` prepare/commit 或 whole rollback；engine/scenario epoch id 实现并接入 bridge/调用点；补 save/load 失败注入/多局切换测试；保留 F5/F6 跟踪。
3. **让 R61 全量验证自然完整**：重跑一次不中断的 `test-engine.ps1 -Full` 和 fresh-host `fast-csharp.ps1` default/AllPacks，并对齐计数；继续拆 `ext_native.rs` 的 monolithic test/target/模块边界，解决共享 cargo 锁与重复重建。
4. **固化 ABI 1.x 冻结与快速循环**：补齐 104B/legacy-pack 兼容矩阵实测；将 `fast-csharp.ps1` 纳入日常 C# 修改路径/文档并标明“子集不等于全量”；为未来任何 HostApi append 增加显式评审+生成/断言清单。
5. **按真实 mod 需求推进对象扩展/typed INI**：集合/struct/flags/nullable、异常隔离、Anim/Bullet 真机、性能/多 pack；typed-INI rules epoch/hot reload 与真实客户端逐值探针。
6. **尽快一次真实客户端存档/读档 + 长局/多局/多人验证**（若在下一里程碑范围），把 D1/D3/D6/D7/D8/D18 的残余按优先级收敛；继续独立 QA，当前报告已如实记录并修复 F1–F4、事务多数项，流程有效。

---

## 18. Round 54–60 进展复核（2026-12-20，最新有效结论）

### 18.1 总体评价

**这是项目启动以来最强的一段收敛：之前反复列为“未验证/未实现”的核心能力——真实客户端加载 C# 扩展、可观测的托管回调、自动每对象扩展字段、强类型类型扩展 INI、真实 SuperWeapon/Bullet E2E、真实资产的客户端构建/启动、UI host 的 Rust 侧真实类型实现——在 Round 54–60 都取得了实质证据。**

定位应从“只能算 headless/合成探针原型”升级为：**已在真实客户端（debug 构建、隐藏窗口 `-SPAWN`）中通过 180 帧离线遭遇战和 replay-verify 的可运行垂直切片**。但仍不是“功能完成/生产稳定”：真实游戏窗口内的 C# UI 尚未接线到 GPU/输入（R61）、真实客户端存档/输入/多人/长时间对局未验收、若干 QA 事务/epoch 边界未修、Rust 编译负担只完成了第一切片，且 canonical 偏差账本仍有与事实冲突的旧记录。

### 18.2 已取得的关键证据（强项）

1. **真实资产与真实客户端构建/启动（Round 56–57 更正）**
   - 之前宣称“D19 缺 48 条编译期源资产、必须等上游”的核心前提是错的：这些文件实际是 `HEAD` 中 tracked 的真实 blob，被 sparse-checkout/skip-worktree 隐藏。Round56 的占位 overlay 曾覆盖 29 条真实资产，QA 发现后 Round57 已全部撤回，改用 `materialize-assets.ps1` 从 `HEAD` 恢复真实文件，无占位/外部副本/逆向。
   - 恢复后 `cargo build --bin vera20k --offline` 成功（28m06s），`Oreo/target/debug/vera20k.exe` 142,676,480B；真实启动日志显示 RTX2060 Vulkan、真实 rulesmd/artmd、字体/GAME.FNT、shader、21 个真实归档与 clean shutdown。
   - **评审判断**：D19 的“资产/构建阻塞”应被更正撤销；不能再把它当作“无法做真实客户端验证”的理由。尚需保留的只是 Hook2/3 等实际未完成的语义缺口，以及历史文档的清理责任。

2. **真实客户端内扩展自动发现与执行（Round 58–59）**
   - 未修改的真实 `vera20k.exe` 以 `-SPAWN` 跑 180 帧隐藏窗口离线遭遇战（1 人类+1 AI）；不设 `OREO_NATIVE_EXTENSIONS*`，从隔离 `Mods/<Mod>/extensions/manifest.json` 自动校验并加载 Round47、TypedIni、ObjectExt 三份 NativeAOT C# pack，三者都改变最终 hash；同 exe `--replay-verify` 仅随匹配 pack 逐位复现，control/错误 pack 被拒绝。`Pack.Damage` 日志直接看到逐帧托管回调执行。
   - Round59 新增 `ClientProbe` 的可观测证据：真实客户端日志的权威 `House.Credits` 180 帧账本（5000→5003→5008，+8，同回调重读无 pending overlay）与 `[OreoObjectExtension] ProbeTechnoExt` 对多个稳定 handle 的自动 put/created/update/remove、逐对象计数（如 0x167 第 59/119/179 帧 updates=60/120/180）。NativeAOT 与 CoreCLR 的最终 hash、replay 字节、203 行规范化探针文本完全一致；控制组四次一致；两种 runtime 的 replay-verify 均通过。
   - Round60 修正了 Round58/59 脚本未传 `-NOAUDIO` 的真实问题：Now `client-ext-e2e.ps1`/`client-probe-e2e.ps1` 以 `-SPAWN -NOAUDIO` 启动并 fail-closed 断言日志无音频初始化标记；Round60 的 NativeAOT/CoreCLR muted probe 与 Round47 muted ext E2E 均 PASS。
   - **评审判断**：这已覆盖之前最关键的“扩展层从未在真实 Oreo 运行”缺口，且不只是加载 DLL，而是可观测状态、确定性回放和双后端一致。边界是 debug exe、隐藏窗口 `-SPAWN`、离线 180 帧、无人为键鼠输入/像素验收，不能等同于完整零售 GUI/联机/长局验收。

3. **§16 对象扩展数据：Ares/Phobos `TechnoExt` 式体验已落地（Round55/57/59）**
   - `[OreoObjectExtension(Owner=..., ResetOnConvert=...)]`、`OreoObjectExtension` 基类、`ctx.Ext<T>(handle)`/`Techno.Ext<T>()`；生成器自动生成 `[SaveField]` 序列化、OEXT trailer、每 pack `OreoObjectPackHost` 与自动 relay（Techno/Anim/Bullet Hook 列表）；零组件 pack 也可运行。
   - `ObjectExtDemo` 三个仅扩展类、0 组件；真实帧测试及 Round58 真实客户端 ObjectExt 自动加载通过；Round59 真实客户端 4 个稳定 Techno handle 的逐对象计数与生命周期可观测，NativeAOT/CoreCLR 一致。
   - **残余限制（不阻塞已声明场景，但写清楚）**：真实帧/真实客户端只测过 Techno；Anim/Bullet 自动宿主代码已实现但缺真实帧/性能验证；`[SaveField]` 仍仅标量/`OreoRandom`，无集合/结构体/枚举组合；回调异常不做 per-instance 隔离（返回 Internal，finally 清理）；无多 pack/性能测试。Round59 QA 已修 generated loader 外层 trailing-byte/OEXT 原子回滚，但**合法 OEXT 被更高层 engine snapshot 校验（如 `require_player_resources`）拒绝时引擎侧仍无事务回滚**；AutoScriptHost/组件 trailer 也未纳入该回滚。同 seed 新 match 极端 handle 碰撞仍需 engine/generator epoch id。

4. **§17 强类型 INI/type metadata 已落地（Round55–57）**
   - 引擎 `RuleSet::extension_ini` 保留注册类型 section 的最终合并 raw 条目（category 0 Techno/1 ART Anim/2 Projectile/3 SuperWeapon）；Host API 追加 `IniValue`（HostApi 104→112B，offset104）读取；ART metadata 初版错误折入 `simulation_config_hash` 已被 QA 发现并在 Round57 移除，stock hash/旧存档兼容恢复；联机由 raw multiplayer digest 覆盖 ART 文本。
   - C# `[OreoTypeExtension(Owner=...)]` + `[OreoIni(Key, Default, Min, Max)]`：int/uint/long/ulong/float/double/bool/string/单成员 enum；default/inclusive Min-Max/invariant 解析；失败 fail-closed `OreoTypeExtensionException`（key/raw/reason），失败不缓存；`Techno.TypeExt<T>()`/`ExtensionContext.TypeExt<T>` 按 type hash 缓存不可变值；无反射/AOT；`TypedIniProbe` 13/13、真实帧 NativeAOT/CoreCLR typed-INI roundtrip 一致（credits 34604、state_hash 等）与真实客户端加载 Pack.TypedIni 通过。
   - **残余限制**：真实帧样例仅 Techno（Anim/Bullet/SuperWeapon reader 支持但无样例）；无 nullable/集合/结构体/flags；空字符串与缺失都走 Default；缓存生命周期=已加载 runtime（shutdown 清空），无 per-rules epoch/hot reload——同一 runtime 内不 shutdown 而换规则且已缓存类型会读旧值；无 typed field hash；未在真实客户端对 typed 值/AuraRange 做逐项日志探针（真实客户端只证 pack 加载/执行/改变 hash）。Round59 QA 修复 F2 enum、F3 Host size/version guard、F4 cache immutability/生命周期。

5. **ABI/代码生成与 Raw 隔离持续收口（Round54 起）**
   - ABI schema 唯一源、Rust/C# 双向生成与生成断言、append-only lock、`abi_gen --check`；HostApi 按需 append（104→112 `IniValue`→144 UI callbacks），旧 112B host 的 C# UiHost 以 StructSize/major/capability 检查安全拒绝且不触碰 offset≥112，PAGE_NOACCESS canary 证明。ABI 主版本仍为 1，宿主/生成断言覆盖 350 条（文档值）。
   - **仍非冻结**：HostApi 在一天内连续增长、UI capability 与 typed-INI 都是新面；需要把“ABI 1.0 已冻结/仅追加”的兼容矩阵与旧 pack 行为正式固化；C# 快速循环仍依赖稳定宿主，Rust 重编成本在 Round58–60 才优化第一刀。

6. **UI Phase B1（Round60）：Rust 真实类型的 Host 基础已成形，但尚未真正显示或接收输入**
   - 已完成：Rust 严格 VUI1 Submit decoder、Events codec、安全有界 owner mailbox（256 frames/4MiB/64KiB frame/256 events/64 poll，two-call/reset/quarantine/generation）；生产 `ext_native.rs` 接入 4 个 Host callbacks@112/120/128/136、per-runtime opaque Ctx token、capability；`vera20k_gui` 新增 `Layer::Extensions` 与 `Origin::External(4)`；`app/ext_ui` 的 `ExtUiHost` 将 VUI1 diff 事务应用到真实 `Gui` 节点，经真实 `HudPaint::build_from` 生成 Solid/BitFont glyph runs，并实现 pointer/focus/Tab/Enter/Escape/picture_key lifecycle；client app 测试 15/15、core wire+mailbox 20/20、独立 `ui-abi-r60` harness 395/395 fake-host checks、C# `UiHost.cs`/`UiOverlayDemo`/`Pack.UiOverlay` 与 CoreCLR 变体发布。
   - **明确未完成（R61 清单）**：`MatchState` 持有 `ExtUiHost`、`App::render_frame` 调用 `host.render_frame`、renderer 上传 `host.hud().instances()` 到真实 GPU buffer 并记录/绘制 Solid+Glyphs runs（放在 module Overlay 后、tooltips/modals 前）、`picture_key` 折入 `StillFrame::Battlefield`/禁用 still 跳过、真实 pointer+keyboard input callsites（normal+replay/observer）、teardown/leave/pause/menu/loading 清理、真实 `-SPAWN -NOAUDIO` UiOverlay probe + control + trace/可选 readback。
   - **评审判断**：这是从 headless UI 协议向真实 Oreo UI host 的实质跨越，但目前是 **headless CPU + 真实 Rust 类型**。不能声称“C# 已能在真实游戏窗口中绘制 UI”或把 D1/D12 标为完成；R61 才验证真实窗口 on-screen 渲染、输入焦点/拦截、redraw gate、GPU 画面和 stock isolation。UI B1 范围也只支持 Panel/Dialog/Text/Button、绝对像素、host solid theme + BitFont、左键和有限键盘；不覆盖所有 VUI1 kind/自绘/任意 GPU pipeline。

7. **真实 SuperWeapon/Bullet/Anim 覆盖与编译优化**
   - Round57 `real-sw-e2e.ps1 -IncludeNatural` 在真实零售数据上用自然 AI 建 NARADR 并发射 28×SpyPlaneSpecial（Player +3；state 240B/`2a2cac6d34be0b0c`，NativeAOT==CoreCLR），另有 driven Nuke/SpyPlane 25 launches（+9，state 326B）；controls 0。配合 Round54 Bullet、Round51 Anim，三类 `Scripts=` 自动宿主已有真实零售数据覆盖，不再是仅合成测试。
   - Round58 将 perf 探针移为 feature-gated `ext-perf` 独立 release binary，首次 release 17m58→10m20（−42.4%），探针源增量 16m37→7m45（−53.3%，2.14×），33 格 benchmark 非 timing 字段与 Round54 完全一致；Round59 的 profile 试验无收益已回退，不再声称通过改 test profile 获收益；Round60 首切 `ext_native_host_contract` integration target（4 tests）+ 最小 `test_support` facade：integration 增量约 7.3s/7.5s、facade 1m24，monolithic `--lib` test 重建基线仍约 13m35（loaded machine）。`ext_native.rs` 仍约 394KB（生产+tests 大量同文件），全拆 1.5–3 天未做。
   - C# 侧最新 full build 含 15 NativeAOT+8 CoreCLR packs 约 3.2min；相对 Rust 冷编/大改 7–28min 明显小。C# fast loop 方向正确，但当前 `build-and-test.ps1` 仍跑全 Rust/cargo/ext-native，应继续提供 prebuilt-host + dotnet-only 快速路径。

### 18.3 当前测试/验证状态（必须如实引用）

- **全量 Rust**：Round60 `test-engine.ps1 -Full` → `ENGINE REGRESSION CHECKS PASSED`；core lib **6540 passed / 11 WAIVED failed / 605 ignored = 7156**；合并搬出的 `ext_native_host_contract` integration **4 passed** → **6544 passed / 11 failed / 605 ignored = 7160 total**。11 个失败仍是 D4 上游已知基线用户 WAIVED，不是全绿，不允许新增。
- `build-and-test.ps1`（含 `UiOverlayDemo`/Pack.UiOverlay CoreCLR 等）→ **ALL BUILD AND PROBE CHECKS PASSED**；`abi_gen --check` PASS；C# 项目 52 build 0 failed；UiHeadless 116/116；qa-f1 94/94；qa-minor 98/98；object 305/305；TypedIniProbe 13/13。
- 真实客户端三次 muted 回归均 PASS：NativeAOT probe、CoreCLR probe、Round47 client-ext；不是“仅靠旧证据”。
- 但：UI Phase B1 的真实 app/GPU/输入 probe 尚未存在（只有 headless CPU 真类型测试）；真实客户端存档/读档、GUI 输入、多玩家/网络场景、正常可见窗口人工验收、发布版性能尚未由这些 E2E 覆盖。

### 18.4 发现的问题与残余风险（按优先级）

1. **文档/偏差账本与实际状态冲突（应立刻修）**：`DEVIATIONS.md` 的 canonical 状态表仍写 D19 ENV（理由为 client 缺 48 条资产等上游）并把 D1/D3/D6 写成“待 extension-enabled Oreo/上游源码/真实环境”。这与 Round57–60 已从 HEAD 恢复真实资产、构建并启动真实 `vera20k.exe`、真实客户端加载六类 pack、可观测 credits/对象状态双后端一致直接冲突。D19 的资产前提已被证伪；应区分“Hook2/3 ScenarioStart/End 等真实语义缺口”和“已撤销的资产/环境阻塞”，更新 D1/D3/D6 状态与证据链接；否则“唯一账本”会误导下一轮验收，也说明版本收口存在治理债。
2. **UI R61 未接线，不能提前庆祝**：真实 app 的 `MatchState`/`render_frame`/GPU upload+draw pass/redraw gate/pointer+keyboard callsites/teardown 全部未做；真实窗口是否显示扩展 UI、输入焦点是否抢 stock、layer/zoom/字体/theme 是否与真实 GPU 对齐均未知。R61 必须跑 `-SPAWN -NOAUDIO` UiOverlay + stock control + trace/可选 readback，并把 D1/D12 标 PARTIAL 直到真实画面+输入证据。
3. **QA 残存事务/epoch 边界未闭**：合法 OEXT 被更高层 snapshot/resource 校验拒绝时不会回滚已成功装入的 OEXT；AutoScriptHost/组件 trailer 没有同类事务回滚；same-seed 新 match 的首 tick handle 碰撞极端情形依赖 epoch id；这些不影响当前 180 帧演示，但会影响真实存档失败回退/多场景切换的健壮性，应作为 R61/R62 前的高优先级 QA 项。
4. **对象扩展/typed INI 功能面仍是最小切片**：OreoObjectExtension 真实只证 Techno，`[SaveField]` 仅标量+OreoRandom；回调异常无实例级隔离；Anim/Bullet 未实测；性能/多 pack 未证。OreoTypeExtension 仅标量/单 enum、无集合/struct/flags、无 rules epoch/hot reload、真实客户端未逐值验证；这些是“可用 MVP”，不是“Ares/Phobos 全功能对等”。
5. **ABI/构建稳定性仍处于 append-only 演进期**：HostApi 104→112→144、UI capability、新 callbacks 都在近期加入；ABI major1 的兼容矩阵和 legacy host/pack 回归要持续测；C# fast loop 尚未脚本化为常规路径；ext_native.rs 仍巨大，full Rust 重编 10–28min 是工程效率主瓶颈，Round60 仅拆了 4 个 host-contract tests。
6. **真实客户端 E2E 的范围仍需如实命名**：`-SPAWN` 隐藏窗口、debug exe、`-NOAUDIO`、1 人类+1 AI、180 帧、无人为输入/CUA、无存档读档流程；Round58–59 证明真实客户端 runtime/回放/托管账本，但不是完整玩家操作、多人联机、发布构建性能或 UI 视觉验收。外挂启动器 `ClientApp`/CnCNet 启动器仍不在范围内。
7. **Rust 侧“频繁改动”原因部分已缓解但未消失**：Round58 移出 perf 探针、Round60 拆首批集成测试已降低改测试导致的 core 重编；未来 R61 UI 接线、typed INI/rules epoch、事务回滚、Hook2/3 等仍需要真实 Rust 工作。C# fast loop 要等 ABI/UI 基础稳定并预编译宿主落地后才充分发挥。

### 18.5 建议的下一步（按优先级）

1. **立即修正 `DEVIATIONS`/`NIGHTLY`/README 状态口径**：撤销 D19 的“缺资产等上游”旧结论，保留 Hook2/3 与真实 app 缺口为明确 PARTIAL；更新 D1/D3/D6 及“当前验证范围”，把 Round57–60 真实客户端/UI B1 证据挂到对应条目；不要让旧的“等 extension-enabled exe”继续出现在唯一账本。
2. **完成 R61 UI Phase B2 真实 app 接线并实测**：`MatchState` 持有、render_frame、GPU buffer/draw pass、redraw gate、真实输入 callsites、teardown，随后跑 `-SPAWN -NOAUDIO` UiOverlay control/probe + trace/可选 readback；通过后再把 D1/D12 提升到 PARTIAL/完成相应切片，并保留 stock UI/layer/输入不回归。
3. **关闭 Round58–60 QA 残项**：OEXT 在更高层 snapshot 拒绝时的事务回滚、AutoScriptHost/组件 trailer 回滚、engine/scenario epoch id；为真实客户端存档失败/切换场景/同 seed 新 match 补失败注入与双后端测试。
4. **冻结 ABI 1.x 并落地 C# fast loop**：UI B1 后暂停新增 Host API，除非明确需求；提供预编译 Rust 宿主 + `dotnet` only 快速脚本，避免 C# 迭代每次 cargo；继续把 monolithic tests 从 ext_native.rs 分拆并记录 Rust/C# 编译计时。
5. **按实际 mod 需求扩展 MVP 边界**：对象扩展的集合/结构体、异常隔离、多 pack、性能；typed INI 的集合/struct/flags、rules epoch/hot reload 与真实客户端逐值探针；不要把当前标量+Techno 证据外推为全类别/全类型完成。
6. **保持独立 QA**：本轮已再次证明其价值（识破占位 overlay/隐藏 git 资产、抓到音频未静音、OEXT 回滚/enum/host guard 等）；下一步 UI 真实画面/输入和事务回滚必须继续由独立 QA 验证。

---

## 20. UI 逻辑操作与联机同步：待调研风险与验收问题（2026-12-21 追加；16:15 方法更正）

> **方法更正：** 本节最初把“必须提交可复制玩家命令、不能由 OnClick 直接改本地世界”写成了实现裁决；该措辞**不是源码调研后的设计结论**，已由 §20.5 更正。§20.2 保留为**需要实现方调研/回答的约束问题**，不是评审替实现方选方案。评审该做的是要求调研实际源码/联机模式并给出可验证设计，而不是先定 API。

### 20.1 结论：本地 UI 闭环已通，不等于“UI→逻辑→联机”闭环

- **已证（本地/单客户端）**：C# 在真实 `vera20k.exe` 内通过 VUI1→真实 `Gui`/`HudPaint`/wgpu draw pass 绘制（Round62/63 独立 swapchain PPM：panel 26,784/26,784 px 变化、panel 外 0；hover/Toggled 字形差异）；真实 Win32 `PostMessageW` 鼠标 hover/press/focus/click 经真实 app input→`ExtUiHost`→mailbox→`UiBridge.Dispatch`→`UiNode.OnClick`；`UiOverlayDemo.OnClick` 只切换本地按钮标签并重新提交/绘制，实测点击前后 simulation hash 不变；CoreCLR UI、1600×900、pause/Resume 等也有证据。
- **未证（逻辑/联机）**：
  - 当前 UI sample `UiOverlayDemo` 是纯本地展示组件（无 world read/write、无 `[SaveField]`、不改变 simulation hash），未验证“点击→改变游戏世界→UI 再按权威状态刷新”；
  - C# `OnClick` 可以调用本地 typed action/`House.AddMoney` 等，但这些写入进入的是**本机** 1C 队列；Round59 只证明过离线真实客户端 FrameEnd `AddMoney` 本机会在下一帧 settle；没有证据证明 UI click 产生的扩展动作会广播并被其他联机端在同一 tick 执行；
  - 真实客户端测试全是隐藏窗口、离线 `-SPAWN -NOAUDIO`、1 人类+1 AI，没有真实多人/网络对局或双端同局验证；扩展层的“同 mod/同 Backend/同 manifest/schema/rules/state hash 校验”是一致性前提/政策，**不是自动复制 UI 动作的机制**。
- **因此当前准确评价**：单客户端 `绘制→点击→C#本地展示操作→重绘` 成立；`点击→游戏逻辑操作→网络复制→各端一致→UI刷新` 尚未成立、未验收。对会改变权威状态的 UI 操作，网络同步不是后期润色，而是功能定义的一部分。

### 20.2 调研问题与验收约束（非实现裁决；具体机制待实现方调研）

1. **两类操作严格分离**
   - `LocalPresentationOnly`：面板开关、hover/pressed、tooltip、本地偏好、纯显示文字等，只改本地 `UiNode`/C# 展示状态；不进 `Simulation`/snapshot/state hash/replay；不要求网络复制。
   - `GameplayCommand`：会影响 credits、实体、指令、天气/规则、RNG 流等权威模拟状态的 UI 点击，必须提交“玩家意图/命令”，不能直接改本地世界。
2. **`OnClick` 不得直接做权威写入**
   - 不允许 `OnClick → context.Houses[..].AddMoney/typed Action` 这种仅本地入队当成已实现联机操作；该路径最多用于单机测试或作为确定性 sim Hook 内反应，不是 UI 逻辑操作入口。
   - `OnClick` 内只构造/提交 `ReplicatedPlayerCommand`（名称待定），由 Host/引擎统一校验、复制、排序、执行。
3. **走 Oreo 既有联机命令流**
   - 命令必须接入 Oreo `net/command_exchange`/lockstep 的确定性输入序列（或与之等价的权威命令交换机制）；所有玩家按相同 `(command tick, player order, sequence)` 执行，不接受“本地 UI 立即执行+事后补同步”。
   - 扩展命令若是游戏原生命令之外的通用能力，应是引擎侧**通用 extension command 通道**（schema 化命令 ID/参数/版本，Host 负责网络分发），而不是每个 mod 自建复制协议；需要 ABI/协议设计时按冻结评审单独升版，不可偷偷塞进 144B HostApi。
4. **权限、去重、顺序与失效**
   - 只允许本地玩家对自己的 house/对象发合法命令；伪造其他 house/对象/非法命令在所有端一致拒绝。
   - 命令带稳定 sequence/idempotency key，重复点击/重复包/过期包不能执行两次；UI 在 pending 期间应禁用或幂等。
   - 命令参数只能是所有端可确定的稳定 ID/枚举/数值；禁止本地 `DateTime`/`Random`/`Guid`/裸 UI serial/本地内存句柄/本机路径等入命令；扩展 RNG 只能在所有端共同执行的确定性 sim Hook 中推进。
   - 多玩家同 tick 操作按锁步顺序确定；不得由本机 `OnClick` 时间或 UI 回调顺序决定权威结果。
5. **乐观反馈必须是纯展示**
   - 点击后可本地显示 pending/已提交/等待确认等展示态，但不能把本地权威 credits/对象/规则先改掉；权威 UI 从同步后的 simulation 状态/确定性事件刷新。
   - 失败/拒绝/超时只回滚本地展示 pending，不留下已影响 simulation 的残留。
6. **生命周期与网络状态一致**
   - pause/menu/chat/焦点状态、replay/observer（本地 overlay 可看但不可提交逻辑命令）、加载/存档恢复/重开、断线/重连/房间关闭等必须明确允许或禁止 UI 命令；清空未发送与未确认 pending；恢复/回放按记录命令流重建 state/hash。
   - `MatchState.ext_ui` 展示状态不进入 simulation；UI 节点 serial、焦点、本地 Toggle 等不得跨端直接复制；远端 UI 由各自的 C# 表现层根据权威状态/事件更新。
7. **身份/版本前提**
   - 沿用同 mod/同 Backend/同 manifest/组件版本/schema/rules/hash 的联机政策；扩展命令 schema 版本必须进入房间/回放身份校验。manifest/SHA 校验只是前提，不代替命令复制与状态一致性验证。

### 20.3 必须补的验收测试（不能以单机/hidden AI 代替）

1. **单端逻辑探针**：`OnClick → ReplicatedCommand → 同端正常 tick 执行`：例如按钮提交合法加钱/训练/单位命令，断言权威 credits/对象/状态 hash 改变、下一帧 C# 按权威状态刷新 UI（pending→confirmed）；replay-verify 在匹配 pack 下逐位复现，不匹配 pack 拒绝。禁止用“只改本地 label”的样例充当此验收。
2. **双客户端/loopback 同局联机测试**（真实引擎 net/command_exchange 或受支持的本地双端 harness，保持静音、不发送外部桌面输入）：
   - 客户端 A 点击按钮提交命令，B 不点击；A/B 必须在同一 tick、同一顺序执行一次，credits/实体/扩展状态/最终 state hash 一致；B 端 UI 根据同步后的权威状态刷新（而不是依赖复制 A 的 UiNode/Toggle 本地状态）。
   - A、B 同 tick 同时提交不同/相同命令、连续快速点击、重复/重放包、伪造错误 house/对象、过期/非法参数、pause/observer/replay 期间点击：所有端接受/拒绝顺序一致，无重复执行或 desync。
   - 保存/读档/重连或新局（同 seed）后 pending/sequence/epoch 清理正确，replay 验证一致。
3. **负向对照**：故意绕过命令流让本地 UI 直接 `AddMoney` 的 build 应在双端联机测试中被抓到（hash 分叉/desync），证明测试不是“只断言本地日志/本地 credits”；不能在网络测试中只检查发起端成功。
4. 现有真实客户端 UI 像素/OS 输入/本地 Toggle/CoreCLR 测试保留，但归类为本地表现层；单机 UI 逻辑操作只有上述 1 通过才算单机闭环，双端 2 通过才算联机闭环。

### 20.4 状态处理与优先级

- 建议在 `DEVIATIONS.md` 新增独立偏差/要求条目（例如 **D21：UI gameplay commands must be network-replicated**）：影响任何会改变逻辑的 C# UI 功能；当前状态可先标 `OPEN/PARTIAL`（本地展示 UI 已证、replicated UI command 未实现/未验证），并同步到 `specs/ui-integration.md`、`specs/oreo-csharp-extension-layer.md`、`specs/api/README.md` 与联机/验收文档。
- **发货门槛**：在 Replicated UI Command 通道 + 双端联机证据完成前，任何“按钮点击执行真实逻辑操作并同步”的 C# UI 功能只能算实验性/单机，不得作为已完成的 mod 能力或写入宣传/验收结论。Round64 及之后应把其列为 P0，而不是“视时间”。
- **评审判断**：这不是实现细节，而是扩展 UI 架构能否成立的边界条件。当前证据只证明本地展示闭环；联机逻辑闭环仍缺核心基础设施与验证，必须在设计/实现阶段优先补齐。

### 20.5 评审方法更正与初步源码调研（2026-12-21 16:15）

- **先承认方法问题**：用户追问“你有调研源码还是自己下结论、评审是不是不该自己决定实现”。原 §20.2/20.4 中“必须提交可复制的玩家命令/不能由 OnClick 直接改本地世界/必须走某 command API”的表述，是评审基于通用 RTS/锁步原则和既有 API 文档的推断与越界设计裁决，**当时没有逐行核对 Oreo 联机命令实现**。评审应要求实现团队调研源码、列出各联机模式的实际路径与方案比较、做可复现实验；评审负责提出风险/验收不变量，不替实现选内部协议。
- **初步源码事实（2026-12-21 只读调研，仍需实现方确认/扩展）**：
  1. Oreo 联机不是简单“每端独立跑本地命令”。`net/command_exchange.rs` 明确以 `CommandExchange` 处理 `FRAMEINFO/FRAMESYNC` 命令包、peer progress/frontier、可靠发送/重传；`net/live_commands.rs` 区分 LAN（protocol-2 `Queue_AI`/OutList/DoList 路径）与 relay-ordered 在线局（`sequenced` 共享 timeline、relay 记录/离开/断流处理）；`net/lockstep.rs` 管理 frame 前进策略。
  2. `sim/world/command_schedule.rs` 明确 `issue_local_commands` 用于新鲜本地输入，准备 command/owner/执行 tick 并放入本地命令阶段；`CommandEnvelope` 的 `SynchronizedRecord` 承载同步命令记录，外层 owner/tick 是传输元数据、真实权限/时序由内部 header 校验；`queue_command` 文档只接受“已准入的 synchronized/deferred command 或本地 frame-ingress”，不做排序/重定时/去重/输入延迟。`sim/world/network_commands.rs` 与 `master_frame.rs` 在重复的 multi-player frame tail 做 `Queue_AI` 校验、exchange、等待、同步 dispatch，再有 replay/命令准入/容量/输入延迟等约束。
  3. 当前 native 扩展 host `Oreo/src/sim/ext_native.rs` 自行维护 `SafeCommand` 1C 队列（`safe_push_command`/`drain_safe_commands`，例如 Heal/Remove/Modify/Action 等）；在该文件中未检索到 `issue_local_commands`、`network_commands`、`CommandExchange` 或 synchronized 命令路径。**这使“扩展安全队列的本地动作不等于已进入联机命令流”的担忧有源码依据**，但“UI 点击→扩展动作是否/如何被复制”仍需完整追踪并运行双端实验确认；不能只由 grep 当作最终结论。
  4. 标准本地玩家输入有 `issue_local_commands`（如 `app/input/context_order/orders.rs`），扩展层当前是否应该/可以复用该入口、或新增何种特殊入口，涉及 `CommandRecord` 编码/容量、OutList/DoList 时序、输入延迟/rollback、LAN/WOL/sequenced 差异、replay、observer/共享控制、扩展命令 schema 与 ABI，不能由评审一句“提交 replicated command”带过。
- **需要实现方先交付的调研/设计（不是评审代写）**：
  1. 画清现有 Oreo 标准玩家输入从 UI/app→Simulation 命令队列→OutList/DoList→`CommandExchange`/live_commands→各端同步 dispatch→Checksum/replay 的准确流程，并列出 LAN、WOL relay-sequenced、单机、replay/observer 的差异；标出扩展 1C `SafeCommand` 与标准命令的边界/是否真的仅本地。
  2. 对比至少两条可选路径并给源码证据/风险/成本：复用现有 command record/网络入口 vs 增加通用扩展命令/事件复制通道 vs 将逻辑操作限制为同步状态/确定性 sim 事件驱动 vs 只允许本地表现层操作（不承诺影响世界）。选择应由实现团队基于实际源码与需求提出 RFC/ADR，评审审其正确性和验收，而非预先规定。
  3. RFC 必须覆盖：命令/动作的授权与 house 归属、排序/tick/输入延迟、容量/同步阻塞、重复/失效/恶意输入、扩展版本/schema 身份、replay/存档/重连/观测者、错误/降级、ABI/协议变更需求；并说明 UI 本地 pending 如何与权威状态分离。
- **评审保留的验收问题（不是实现规定）**：单端点击触发的逻辑操作必须经真实路径验证；双端/loopback 联机下由一端点击触发的游戏逻辑效果必须在所有应执行端一致生效，最终 state hash/关键状态/replay 一致，远端表现层按权威状态更新；重复/同时/非法/过期/暂停/observer/重打等有确定结果；若某条路径选为“仅本地表现/不允许影响共享逻辑”，必须由设计明确并在 API 层阻止或文档/测试可证，不能一方面写共享状态/hash、另一方面只在本机执行。
- **状态与优先级**：将“UI 逻辑操作的联机调研/设计”列为下一轮 P0 设计输入，先交源码调研/RFC/最小双端探针，再决定实现任务；不应把某一机制写死为已定方案。原 §20.2 中“硬性设计不变量”应读作待验证的风险检查表；§20.4 的“发货门槛”保留为**在证明跨端一致前不得宣称联机逻辑闭环/不得把单机 UI 逻辑操作作为 completed mod capability**，但具体实现路线待调研。

---

## 21. Round 62–65 综合复核（2026-12-21 晚，最新有效结论）

### 21.1 总体判断

**Round62–65 又把项目往前推了一大步：真实客户端 UI 已同时有独立像素、真实 OS 输入（含 Enter-focus 修复）、CoreCLR、分辨率/暂停恢复证据；TypedINI/ObjectExt 从标量 MVP 扩到 flags/nullable/arrays/lists/structs/dictionaries、异常隔离与真实 Anim/Bullet 引擎帧；D6 strict integrity 与 release 构建已落地；Round64 自然全量、fresh fast-loop 都真实跑通。**

但当前准确成熟度是：**单机/本地展示与脚本扩展已达到“可在真实客户端试水”的较强工程原型；联机逻辑闭环、完整存档语义、真实客户端 Bullet、默认严格 loader、发布全功能矩阵和应用全量测试仍明显未收口。** 不能因为自然全量/fresh fast-loop 绿色就把这些升格为完成。

### 21.2 已取得的关键进展

1. **真实客户端 C# UI 的像素/输入闭环更扎实（Round62/63/64）**
   - 独立 swapchain PPM 证据（Round62/63 修复 HudPaint origin/world-scroll bug 后；Round64 exe D 重跑）：panel 26,784/26,784 px 变化、panel 外 0，hover `#404040→#606060`（3427 px），Toggled glyph 差异（ink 162→196、components 6→7）；静态重复一致；最终 exe D/Pack pin 对齐。
   - 真实 Win32 `PostMessageW` 到自隐藏 HWND：6/6 clean cases（control、mouse、keyboard、enter-shadow、CoreCLR UI、1600×900）+ CoreCLR replay matrix；Round64 修复 Enter 被 InGameChat 抢占：真实 pointer click 获得 ext focus 后，真实 OS Enter 激活焦点按钮 `Toggle→Toggled→Toggle`（键被消费、applied/drawn 回 21、末尾 cleared）；chat 正在编辑/无 ext focus 时仍 stock。Headless 17/17、redraw_gate 7/7、UI harness 452/452（trace-on 463/463）。
   - 残余：初始 Tab 打开 stock dialog 的 stock fallback、disabled/hidden/right-middle-wheel/hardware dblclick/zoom/letterbox/DPI/人工可见窗口未逐一验收；D1/D12 保持 PARTIAL。
   - **UI 逻辑/联机仍是 D21 OPEN**：见 §21.4，不属于已完成闭环。

2. **TypedINI / ObjectExt 功能面明显扩展，并有真实引擎/客户端证据（Round62/64）**
   - TypedINI：`[Flags]`、nullable 基础值/enum/flags、bounded `int[]`/`string[]`；F4 minor 修复（数组字面量 Default 强制 ≤64、string[] 空白/逗号/null 诊断）；`OnScenarioEpoch` revalidate（raw 相同保同实例、值变新实例、失败不缓存、restore 用 RestoreFlag 保引用身份）；`TypedIniProbe` 由 13 增至 27/27；真实客户端 exe D 重验 **64/64 values、180 invalid reads、70 行规范化转录**，control/mod hash 与 replay 矩阵 PASS；release 构建在 Windows PowerShell 5.1 下也重验 TypedINI PASS。
   - ObjectExt：`[SaveField]` 支持 enums/flags（各种底层整数）、nullable primitives/enums/OreoRandom、`T[]`/`List<T>`（bounded，strict UTF-8，null vs empty）、struct flatten、`Dictionary<string|int,T>`（确定性排序/拒重复/拒 oversize），旧 OEXT v1 向后兼容；per-instance 自动 relay 异常隔离（失败计数+日志+fail-open，OOM/stack overflow/access violation 不 catch，mutated-before-throw 保留，removal finally 清理）；新 `ObjectExtAdvanced`/`ObjectExtStructured` packs；structured harness **352/352 NativeAOT + 352/352 CoreCLR**，state 36,893B 双后端一致，malformed/truncated 全拒保 live；advanced 234/234、旧 object 305/305 保持。
   - 真实引擎：`ObjectExtAdvanced` 真实 `Simulation::advance_tick` 29 tick（Techno 16 字段/nested collections/nullable/RNG、throw 隔离、Anim FIRE/GLOW 生命周期/compaction、真实 fired Bullet、目标 HP 4000→3975、OEXT 每 tick+final 双后端 byte parity 198,646B/7,428B）NativeAOT/CoreCLR 通过，并并入自然 test-engine 39a/39b。
   - 真实客户端：ObjectExtAdvanced exe D 600 tick `-RequireAnimBullet:$false` PASS 了 Techno+Anim+containment/recovery/replay；**Bullet 仍未观测**（见 §21.4）；Structured pack 未做真实引擎/真机 E2E（仅生成器/fake-host）；ObjectExt/typed 的完整 client 值验证逐步补充中。

3. **D6 integrity/strict 与 ABI 清理（Round64/65）**
   - ext-native CoreCLR 增加 opt-in `integrity:"strict"`：bridge + packs + effective runtimeconfig + deps.json + 所引用的 runtime/runtimeTargets 依赖 DLL 纳入 SHA-256 closure；legacy/bridge+packs-only manifest 保持旧行为。真实客户端 strict-overlay / strict-objectext-advanced、legacy-overlay、tamper runtimeconfig/dependency、missing-hash/missing-dependency 共 **8/8 PASS**（exe D，hidden muted，tamper/missing 时 runtime 未加载、fail-open 继续 stock）。Round65 legacy 二进制 pack（pre-R60 `923b4e82…`）×144B host 在 exe D 的 explicit 与 clean-env auto-discovery 双路径 PASS，replay-verify 6/6。
   - `shutdown_runtimes()` one-way token/mask 清理 + 可选 `oreo_ext_shutdown` Drop 语义已有测试；ABI 1.x 保持 144B（本轮未新增 HostApi 字段，仅 exports/非 HostApi 功能），`abi_gen --check` PASS。
   - **D6 仍 PARTIAL**：strict 仅 opt-in（默认仍未切 strict）；无用户可见预检/失败状态 API；app teardown（entry.rs）未调用 shutdown_runtimes；base .NET runtime/hostfxr/shared framework 不在 closure；runtimeconfig 哈希兼容策略仍需明确；无热重载/卸载语义。

4. **自然全量、fresh fast-loop、release 构建已落地（Round64/65）**
   - 最终生产 exe D：`ee5a38aa…6450d664f2`（142,927,360B，19:05:52）；`build-and-test.ps1` 最终 run2 PASS；`test-engine.ps1 -Full` 自然完整 PASS 34/34（wall 1774.11s，因恢复文件树后全量重编）：core **6549 passed / 11 WAIVED failed / 605 ignored = 7165** + integration 5 → **6554 passed / 11 WAIVED failed / 605 ignored = 7170 total**；Pack.All 52/52；D6 3 新默认测试通过。
   - `fast-csharp.ps1 -RequireFreshHost` on exe D：default **19/19 36.05s**，AllPacks **42/42 92.99s**，共 1092 checks，**FRESH PASS**；解决 R63 的 tests-only mtime STALE 问题。
   - release 构建成功：`53ee9ff3…`（132,844,032B，14m12s，154 crates）；12 次干净 debug/release 180/600 tick plain 矩阵 PASS，hash/replay 逐字节一致；release 仅额外验证 TypedINI 真机 PASS，未跑完整 UI/CoreCLR/ObjectExt/save 矩阵。描述性指标 release frame_ms 比 debug D 低约 2.7–3.4×（共享机，非 benchmark gate，不能推导 FPS/外推）。
   - **app crate** focused 30 passed（ext_ui 17、redraw_gate 7、persist probe 4、transitions 1、resource_load env 1）；全 `app::` **881 passed / 68 failed / 42 ignored**，68 失败均未豁免、不计 PASS：52 个 frozen-save fixture 既有问题、10 个 `Hills.mmx`（当前 Fix2 retail 安装确实缺此资产）、3 个 contract mtime-sparse artifact、1 个 `MOVIES01.MIX` 缺失、1 retail rules oracle、1 env-gated order-dependent。；文档/验收绝不能把 app:: 写成全绿。Round64 还发生过误 `git sparse-checkout` 隐藏 tracked 文件的事故并已恢复，之后禁止再运行 sparse/checkout/reset/clean。

5. **UI→逻辑→联机：调研/RFC/D21 已补齐（G0）但实现/验证为 0**
   - `specs/round64-ui-gameplay-commands-rfc.md`（68KB 提案）+ `ui-command-r64` 完成源码追踪、A–E 路径比较、T1–T8 验收计划；DEVIATIONS 已新增 **D21 OPEN**；`specs/ui-integration.md`/`oreo-csharp-extension-layer.md`/`api/README.md` 已加注。评审 §20.5 的“先调研不预设实现”要求被正确执行。
   - 源码事实（需作为后续设计输入）：`House.AddMoney`/TryAction/TrySet/TryModify → HostApi → `ext_native.rs::host_action/safe_handle_action` → `SafeCommand` 1C → drain → 本地 `&mut Simulation`；**不进 OutList/DoList/issue_local_commands/CommandExchange/LiveCommandSession/replay record**。标准 orders → native 111B CommandRecord → issue_local_commands → LAN CommandExchange / relay SequencedSession → DoList dispatch → checksum；新 opcode 被三处白名单拒绝；FrameEnd drain 在 frame state_hash 之后。RFC 建议优先考虑 engine-owned schema-versioned generic replicated extension gameplay command，但**未决定/未实现**。
   - **关键发现（评审高优先）**：源码追踪称 **LAN/WOL live multiplayer checksum 未折入 native ext `ext_native::state_bytes()`**（`sim/multiplayer_checksum.rs` 折入 credits/health/triggers/ext_modules 但不含 native ext state；`world_hash.rs` 只在 single-player/replay state hash 折入）。若属实，native 扩展（OEXT/脚本/组件）状态在联机中的分叉不会被逐帧 checksum 检测，只可能靠启动身份/最终回放或人工发现。此项应先于 D21 实现被官方/实现方复核并设计修复，不能继续依赖“state hash 含扩展状态”的笼统说法。
   - 真实运行仅诊断：既有 R63 `ext-e2e` headless 探针（stack diagnostic copy）证明本地 FrameEnd/TechnoUpdate typed AddMoney→credits 1020、hash `e2fd2fc6…`、state 117B 可重复；**不是 UI、不是网络、不是 replay-verify**。单端 UI-click→真实命令、双端 loopback 探针均未执行；D21 仍 OPEN，任何改共享逻辑的 UI 点击仍只能算实验性/单机。

### 21.3 真实存读档：分类不变量 PASS，但不是完整存档等价（G4/G5 PARTIAL）

- Round64 新增 test-only `Oreo/src/app/persistence/probe.rs` + `client-save-e2e.ps1`；exe D 上 17 次 hidden muted 启动全部 exit0/clean；9/9 分类不变量场景 PASS（stock stability、ClientProbe save/load、multi-match同seed、cross-process load、TypedINI save/load、multi-match TypedINI、ObjectExt save/load、ObjectExtAdvanced save/load、ClientProbe 1500 tick 长局）。恢复时 tick/credits/houses/entities/extension bytes/sha 精确一致；badload 被拒且 live 不变；epoch 递增；同 seed fresh 多进程 174/176 tick 严格一致；长局 1500 tick 完成。
- **但核心发现：不是 bit-exact 恢复。**
  - F1：stock player-load 有意 normalization/重启 transient timers/caches/cloak/lighting，且 `EntityStore cols.sleep/steady_summaries` 未保存/未哈希；load 后所有对象被唤醒，restored full `state_hash` 与 saved 不同、之后持续不同（172–174/174 post ticks）。
  - F2–F4：TypedINI/ObjectExt/ObjectExtAdvanced 在 load tick 恢复的扩展字节精确相等，但 post-load 轨迹偏离未中断 control：`HookTechnoUpdate` 由 object AI visit 触发，恢复后原本 steady-idle 被跳过的对象每 tick 都被 visit，TypedINI 多付/每 tick 87 vs control 58+burst；OEXT UnitCounter 每 handle 每 tick 多 +1；Advanced 的 `Label("tick-N")` 因多 visit 变宽 +1B。**不是 TypedINI 缓存或 OEXT 序列化恢复 bug**（ext blob 恒等/每 tick 规则正确），而是 stock load 唤醒全部对象 + 扩展每 tick 更新策略的语义后果。
  - F5/F6 边界：spawn-leave 的 after_frame 竞态需排除 tick==Ticks；cross-process 仅同 map/seed/pack；不同 map/pack 迁移未证；real-client memory/long soak 未做。
- 评审结论：**production save/load 的底层装配、坏档拒绝、epoch/rollback、restored bytes 可用；但“保存后恢复=未中断运行”并不成立**。对依赖每帧 Hook 计数/发钱的扩展，读档后行为会变；若以后用于联机恢复/重连或防作弊需先解决（持久化 sleep/steady marks，或让 Hook 语义不依赖 steady-AI skip）。D3 仍 PARTIAL；不应在发布文案中写“完整存档/回放 bit-exact 通过”。

### 21.4 真实客户端 ObjectExtAdvanced Bullet 仍未观测 + Round66 进行中

- Round64 600 tick 真机只证 Techno+Anim+containment/recovery；Bullet 0 行；默认随机图只生成 MCV 和 2 个 E2 侦察兵，AI 1500 tick 仍在经济/Gather，没有战斗 → 0 Bullet 是**没有发射**，不是 Bullet relay 失败。
- Round65 attempts 1–2、4–5 的 authored fixture 仍未观察到 Bullet：默认 600/1500 tick、Guard/Area Guard/Hunt 等各种场景，人工 MTNK 只在 tick 1..24/42/61 被 visit，之后不再 visit，在 passive-scan 45 frame 到达前停止 → 永远不 acquire/fire；Attempt3 自定义多单位/no-MCV map 使 **无 pack 的 stock control panic exit101**：presentation `phobos_deploying_anim_unit`（`presentation/lighting.rs:758`）通过 `overlays.rs:713`→`build_instances.rs:625`→`App::render_frame` 读取了 presentation copy 的 entity store（`entity_store.rs:1369 read of objects of a presentation copy`）。这是作者场景暴露的 stock presentation defect，与 pack/Bullet 无关，未在 R65 修改；R65 结论维持 **real-client Bullet NOT OBSERVED / advanced E2E PARTIAL**；Bullet 逻辑仅由 R63/R64 真实引擎 29 tick + 双后端 parity 证明。
- **当前正在 Round66（22:37 只读观察）**：Oreo 工作树有未提交 4 文件（`presentation/curtain_tint_tests.rs`、`presentation/instances/overlays.rs`、`presentation/lighting.rs`、`entry.rs`，+102/−11），artifacts 出现 `presentation-panic-r66`、`round66/bullet-attempt3-E`，仍有 `vera20k`/PowerShell 进程运行；root `bullet-e2e-r65` 文档有未提交修改。**Round66 未提交、未验收，不能把正在跑的尝试当结果；应等其修复 stock presentation panic/Bullet 真机证据后再评审。**

### 21.5 仍存关键风险/未完成（按优先级）

1. **D21 联机逻辑闭环 OPEN + 联机 checksum 未覆盖 native ext state 风险**：RFC 只是 proposal；双端/loopback、单端 UI→命令均未执行；同时需要复核/修复 LAN/WOL live checksum 未折入 `ext_native::state_bytes` 的问题，否则 OEXT/脚本状态分叉不可检测。该问题应先于/伴随 D21 通用复制命令设计解决。
2. **真实存档/读档语义偏差**：G4/G5 只是分类不变量 PASS；load 唤醒全部对象使 TypedINI/ObjectExt post-load 轨迹和 state hash 偏离未中断运行。需要明确产品语义或引擎修复（持久化 sleep/steady marks/不依赖 visit 的 Hook 触发等）；在此之前不要宣称完整存档等价/联机恢复安全。
3. **真实客户端 Bullet / Round66**：ObjectExtAdvanced Bullet 真机仍 0，Round66 正在修复 stock presentation panic / 场景问题；待其完成并复验 exe/回归；不得沿用“真实客户端 Anim+Bullet 全通过”。
4. **D6 仍 PARTIAL**：strict 只 opt-in、默认不 strict；无用户可见预检/状态 API；app teardown 未调用 shutdown；base runtime/hostfxr 不在 integrity closure；legacy/sha 策略、runtimeconfig 兼容需明确。
5. **App 全量测试债不是绿色**：881 passed / 68 failed / 42 ignored，52 frozen-save fixture + 10 Hills.mmx 缺失 + 其它环境/夹具失败未豁免；需要决定修复/恢复真实资产/明确 waiver，不能把 focused 30 passed 当全 app:: 通过。事故恢复后禁止 sparse/checkout/reset/clean。
6. **UI 细节/发布覆盖仍窄**：初始 Tab stock fallback、disabled/hidden/right-middle/wheel/dblclick/zoom/DPI/letterbox/人工可见窗口未验收；release 仅 plain+TypedINI 真机，其余 UI/CoreCLR/OEXT/save/matrix 仅 debug D；无 FPS/soak/多人/网络。
7. **测试/构建效率与发布**：exe D 的 fast-loop fresh 表现好（default 36.05s/AllPacks 92.99s），但完整 `test-engine -Full` 因夹具恢复全重编耗时 **1774s**；release 构建 852s；`ext_native.rs` 仍巨大，slice3 未做；日常全量验证/重建仍是成本中心。
8. **既有边界仍存**：D7/D8/D18 PARTIAL，D19 Hook2/3 OPEN，D4 11 WAIVED 不可新增；D3/D18 真实 long/多人/网络未验收；文档历史轮次较多、需保持单一 canonical 顶部块。

### 21.6 建议下一步

1. **先收口 Round66（进行中）**：修复 stock presentation panic（presentation 路径不得读不存在的 live store；补 presentation-copy 契约测试），让 ObjectExtAdvanced 真实客户端 Bullet 有明确 muted E2E 证据（若当前场景调度边界无法触发，改用显式可复现攻击命令/引擎 fixture，不降低 assertion）。完成后重建唯一新 exe、重跑自然全量/fresh fast-loop/回归/doc。
2. **复核并处理联机 checksum 扩展状态缺口**：验证 `multiplayer_checksum` 是否确实不折入 native ext state；设计兼容方案（纳入 checksum/版本协商/状态边界）并测试双端；不要等到 D21 命令实现后才发现。
3. **把 D21 从 RFC 推进到可审核的最小实现**：按 Round64 RFC 选定机制（需评审、ABI/协议版本策略），实现 engine-owned generic replicated extension gameplay command 或证明不宜做；先做单端 UI→命令→权威 state/UI 刷新（T1），再做 LAN/loopback 双端、重复/同时/非法/暂停/observer/存读档矩阵与负向本地绕过对照；在证据前 D21 保持 OPEN。
4. **解决存档语义偏差**：明确产品要求是“事件/账本/字节恢复”还是“后续轨迹等价”；对每 tick Hook 型扩展处理 steady-idle 唤醒差异（持久化 sleep/steady marks 或改变 Hook 调度/写明兼容语义），补 TypedINI/ObjectExt/Advanced post-load 与 control 对照；如暂不修，则在 API/发布文档明确禁止宣称 exact continuation。
5. **D6 与 app 债收口**：决定 strict 是否默认、补用户可见 preflight/status、teardown shutdown 接入、基础 runtime closure；处理 full app:: 68 失败（区分 52 frozen fixture、10 Hills missing、其余）并形成正式 waiver/修复记录；禁止 sparse-checkout 等危险操作。
6. **保持验证节奏**：exe 冻结后一次自然完整 `test-engine -Full`、`build-and-test`、`abi_gen --check`、fresh `fast-csharp` default/AllPacks；扩展 release 功能矩阵从 plain+TypedINI 到 UI/CoreCLR/OEXT/save 的至少核心项；继续独立 QA 与 canonical docs 更新（本 §21 已覆盖 R62–65，后续以新 exe/证据再更新）。

---

## 22. Round66 收尾复核（2026-12-21 23:00）

> 注：§21 写作时 Round66 仍在运行（树上有未提交 4 文件）；现在 Round66 已提交并产出 exe E，以下为最新状态，§21 的“进行中”记录转为历史。

### 22.1 Round66 已完成内容

- **提交/生产二进制**：root `b1899a9` + docs `45dfef7`，Oreo `c869ece`；**exe E**：`Oreo\target\debug\vera20k.exe`，142,925,312B，mtime 2026-12-21T22:34:50.693，SHA-256 **`55faf7eaae3522ef99820451e71f84a264dfb0f4233022974c3d82c78b4d0afd`**（`cargo build --bin vera20k --offline` exit0 wall 519.9s）。工作树评审时 clean。
- **修复 stock presentation-copy panic（根因级修复）**：
  - `app/presentation/lighting.rs::phobos_deploying_anim_unit` 不再从 presentation copy 调 live `sim.entities().get(owner)`，改读 `PresentationFrame::object(owner)` 的 copied `category/deploy_anim`；`overlays.rs` 调用点同步传 frame/rules。
  - 相邻同类潜在 bug：overlays NPatch control-ring gate 由 live `sim.is_object_cloaked(owner)` 改读 `frame.object(owner).cloak.state()!=0`。
  - 回归：`curtain_tint_tests.rs` 更新并新增 detached `sim.presentation_copy` 回归（deploy tint 正常；ordinary/muzzle owned anim → None）；`overlays.rs` 新增 control-ring cloak gate frame-record 测试。focused test 最终正确 features 下 `phobos_only...deploy_anim_takes_its_tint_word` 1 passed/0 failed（0.02s），cloak gate 测试 1 passed。
  - exe E 重跑 R65 attempt3 同一 authored map：**control exit0/900 帧无 panic（hash `2919939655383748917`）、mod exit0/900 帧无 panic（hash `9593675674709842403`，pack auto-loaded，ALPHA/ADV/ANIM 证据齐全）**；R65 的 stock panic 关闭。
- **D6 app teardown**：`entry.rs::run_with` 在 `finish_run()` 结果保存后，若 `ext_native::hook_capability_mask()!=0` 调 `shutdown_runtimes()` 一次，随后输出 `VERA20k extension runtimes shut down: {n}`；真机 exe E authored-map 运行可见 control `n=0`、mod `n=1` 且 clean shutdown。仍为 **D6 PARTIAL**：early `event_loop.run_app Err`/panic unwind 不经过 teardown；strict 仍 opt-in、无用户可见状态 API、base runtime/hostfxr 不在哈希 closure。
- **exe E 复验**：pixel PASS（指标同前）；OS input 6/6 + Enter-focus PASS；fast-csharp `-RequireFreshHost` on E **default 19/19 93.57s、AllPacks 42/42 144.91s FRESH PASS**（机器负载较 R64 D 时高，wall 变长但 host FRESH）；`abi_gen --check`/R64 baseline 的 ABI 未改。

### 22.2 本轮没有关闭/不能过度声称的事项

1. **真实客户端 ObjectExtAdvanced Bullet 仍未观测**：attempt3-E authored map 的 control/mod 虽已 exit0、无 panic、ANIM/ADV 正常，但 **BULLET 仍 0**；修复的是 presentation crash，不是证明真实客户端可开火/Bullet relay 生效。strict `-RequireAnimBullet` 默认仍失败于无 Bullet；elite 真机 Bullet 仍 PARTIAL，Bullet relay 仍只有真实引擎 29 tick/双后端证据。不能把“control/mod exit0 无 panic”写成真实客户端 Bullet 通过。
2. **exe E 的验证还不完整**：
   - 自然完整 `test-engine.ps1 -Full` 的最新权威仍是 **R64/exe D** 的 **6554 passed / 11 WAIVED failed / 605 ignored = 7170**（core 6549+integration5）；R66 **没有**在 E 上重跑自然全量、`build-and-test` 全量或 R64 基线中的全部 packs/typedini/ClientProbe/save 回归。
   - D6 strict 完整 8-case 证据在 **exe D**（同源代码来源 + E 仅多 presentation/entry 改动）；R66 在 E 上首次重跑被**外部前景窗口变化守卫**挡住，属环境 guard，不是产品失败，但 E 上 8-case 仍未取得绿色证据；需静默环境重试或在明确差异范围内补 E 证据。
   - R66 改动仅 Oreo app presentation/entry + tests，未改 Sim core/ABI；R64 core 全量在逻辑上仍可参考，但生产二进制已变为 E，最终发布前应有一次 E 的自然完整/核心回归或经过论证的最小命令集，不能沿用旧二进制的测试尾段声称 E 全量 PASS。
3. **状态口径全部保持**：D21 OPEN；联机 checksum 未覆盖 native ext state 的源码风险仍待处理；save/load PARTIAL（stock load 唤醒全部对象使 TypedINI/OEXT post-load 轨迹/state hash 偏离）；真实客户端 Bullet 未观测；D6 PARTIAL；app:: 全量 **881 passed / 68 failed / 42 ignored** 仍未处理/未 WAIVED；D7/D8/D18 PARTIAL、D19 Hook2/3 OPEN、D4 11 WAIVED 不可新增。
4. **构建/编译频率没有因 R66 改变**：R66 的 Rust presentation/entry 改动触发一次 519.9s exe E 重建；ext_native 仍约 514KB/11,852 行，production/tests 混放；R65 release 构建仍 852s/14m12s；fast-csharp fresh PASS 只能说明 C# 侧绕开 Rust 编译，不代表 Rust 侧编译成本已下降。

### 22.3 评审结论

Round66 是一个**质量正确的 hotfix/收尾轮**：修复了真实 stock presentation-copy bug（正确地从 PresentationFrame 读，而不是从 live store 读）、补上 normal exit runtime teardown 的真机证据，并保持 exe E 的 pixel/OS/fresh fast-loop 双通过。但它**没有改变项目的成熟度阶梯**：本地 UI/单机扩展原型仍强，D21 联机逻辑闭环/存档语义/真实客户端 Bullet/app 全量债仍未关闭。

### 22.4 下一步优先级

1. **先把 exe E 变成“全量证据闭合”的候选构建**：在安静桌面重跑 D6 strict 8-case（E）；重跑自然完整 `test-engine -Full`（或明确并证明仅 app 变更所需的最小集合）与 build-and-test/全 pack 回归；记录 E 的 canonical pack/hash；不要让最新生产二进制缺少对应的完整最终验证。
2. **真实客户端 Bullet 的目标改为明确可触发路径**：当前 authored map 的人工 MTNK 不再被 visit/不会开火是引擎调度真实行为；需显式实际攻击命令/可复现战斗 fixture 或修复该调度问题，再验证 ObjectExtAdvanced Bullet；不要用降低断言或继续盲调 tick 掩盖。
3. **下一阶段真正的功能风险仍是 D21 与联机 checksum**：先复核/修复 LAN/WOL checksum 未折入 ext_native state，再做通用复制命令 RFC 的最小实现、单端 T1、双端 T2/T3/T4、存读档/reconnect/observer/replay 矩阵；估计仍需多轮（详见本轮此前评估）。
4. **存档语义、D6 收尾、app 68 失败**：决定 load 后轨迹语义（持久化 steady-idle/或声明不 exact），关闭 strict 默认/状态 API/early-Err teardown/closure，分类处理 68 失败；不要把它们留成“全量绿”的隐性前提。
5. **文档/QA**：更新 canonical 顶部 R66/E 状态与最终验证表，避免 README/PROGRESS/DEVIATIONS 仍把 R64/D 当最新生产证据；独立 QA 复核 R66 上述边界与 E 验证缺口。

---

## 23. Round 67–82 夜间迭代复核（2026-12-22 09:08）

### 23.1 总体判断

**这一夜是高质量、带独立 QA 的“加固+封板”迭代：直接回应了 §21/§22 的多项高优先遗留——live LAN/WOL checksum 纳入 native ext state、真实双端 native-state-only 分歧检测并 clean Escape/disconnect、真实客户端 directed ForceFire Bullet、UI edge 12 例、D6 early-err teardown、新 release R72 与宽覆盖、Structured NativeAOT/CoreCLR 真机/trace/strict closure；最终 G/R72 干净冻结、ABI check PASS、无残留进程。**

但必须同样清楚：**用户最关心的“C# UI 点击 → 执行共享逻辑 → 联机复制 → 各端一致/UI 更新”这个 D21 闭环仍完全未实现（实际完成度=0，OPEN）；这一夜做的是联机状态分歧检测、既有原生命令路径的 Bullet 验证、以及单机/结构化扩展真机化，不是命令复制。** save/load 仍 non-bit-exact PARTIAL、D6 仍 PARTIAL、WOL relay-sequenced/observer/reconnect 未测、D19 Hook2/3 OPEN、app::68 既有失败；最新 Structured pack 之后未重跑全量门禁。

成熟度仍为：**本地展示/单机扩展、检测与有界真实客户端真机证据已很强；完整联机 mod 框架/发布就绪仍差 D21 命令复制 + 若干语义/覆盖/债务收口。**

### 23.2 已取得的关键进展与真机证据

1. **最终产物/冻结**
   - Debug 候选 **exe G**：`09d11c8d76189f1c4a0f3c9c957083a4f7627601605a6c05f8c6998ea6ea2f13`，142,935,552B，mtime 2026-12-22T01:43:57.2046；release 刷新 **R72**：`413f9860b426dc46fe2c17a9e79bb3efc231f3a6d4981b1ec21962bf3de09402`，132,890,624B，02:15:20.8609（由冻结源构建，wall 487s）。
   - Oreo `d5ecb42` clean，root 最终 docs commit `76a663a`/`e1f7007` clean/同步；Oreo/src 最新编辑早于 G/R72；ABI `abi_gen --check` PASS；09:08 评审时无残留 cargo/rustc/dotnet/vera20k 进程。
   - 最新 Structured native `bb14268b…5030`、CoreCLR `a1e1bf3c…eb49`、bridge `885f740a…0c8`；共享 SDK/Generators Release bin 因 publish 重建为非固定 hash（源码未改，已入账）。

2. **联机 checksum 已纳入 native ext state（R67，修复 §21 源码缺口）**
   - Oreo `d04de77`：`sim/multiplayer_checksum.rs` 将 `ext_native::state_bytes()` 以 `Some(bytes)` 的域分离 SHA256（8 LE words）折入 live LAN/WOL checksum；`None` 时 stock exact 不变；3 个新单测，checksum module 10/10。
   - 自然 `r67-final-green` / `r71-final-green`：34/34 sections，Pack.All 52/52，core **6552 passed / 11 WAIVED failed / 605 ignored = 7168** + integration 5 → **6557 passed / 11 WAIVED failed / 605 ignored = 7173**；11 失败名单与历史 diff 0；`fastloop -RequireFreshHost` on G default **19/19 48.31s**、AllPacks **42/42 129.93s** FRESH PASS。
   - **限制**：release R72 未跑完整 test-engine/Pack.All/full fastloop；WOL relay-sequenced DESYNC/observer/reconnect 未测；校验覆盖的是 native ext state 变化检测，不是 UI 命令复制。R74 指示性整进程 twin LAN 测量：debug G small +0.85ms / large(~11KB) +19.96ms(~+64µs/frame)，小于 wall spread；release 噪声内；非隔离 SHA、非生产多 pack benchmark gate。

3. **真实双进程 muted direct-loopback LAN：native-state-only mismatch + clean Escape/disconnect（R68–R70/R72/R75）**
   - test-only `FrameOnlyDiverge` 制造仅 native ext state 分歧；真实双进程 host0/guest1 在 **frame260** 真实 `ChecksumMismatch`（校验值不同），controls 相等；不是伪造日志。
   - 通过各自 hidden HWND 定向 `PostMessageW` Escape：两进程自然 `result=disconnected, exit_code=13, frames=260`、`killedByHarness=[]`，返回 main-menu shell clean shutdown/unload，无 panic/audio；不是 harness kill。
   - R72 release/R75 重复通过；限制：direct `-SPAWN` 返回 main-menu shell（不是 LAN lobby/quit0）；**WOL relay-sequenced DESYNC、observer/watchers、reconnect 未测**；仅 LAN direct loopback，无真实外部网络/硬件多人。

4. **真实客户端 directed ForceFire：ObjectExtAdvanced Bullet PASS（R69/R71/R75，闭合 §21 真机 Bullet 缺口）**
   - 真实 hidden muted 客户端经真实 OS 输入（PostMessageW）选择 MTNK、Ctrl-only、右键目标；replay 记录 `MegaMission opcode 0x04 action=1 Attack target Entity id3 NAHAND`；ObjectExtAdvanced 回调收到真实 Bullet 生命周期 **9 handles / 108 行**（update45/late45/detonate9/remove9），matched baseline Move/Bullet0；G、release R72 均通过，QA R69 ACCEPT。
   - **边界**：这是**既有原生玩家 ForceFire 命令 → 引擎攻击 → 扩展 Hook 反应**，证明真实客户端 Bullet relay 可用；不是 C# UI OnClick 提交的命令；默认随机图/AI 仍不保证自动开火（directed authored-map probe 替代随机场景）；不泛化所有玩法/AI 路径。

5. **UI 边界与输入覆盖扩展（R70/R73/R75）**
   - UI edge **12/12**（G/release R72）：disabled（可 hover 但 click/focus 被抑制、无 C# click、清 ext focus）、hidden（无 ext hover/press/focus/click、点击穿透 stock）、right/middle/wheel（无额外 ext input；stock passthrough 有空 `Select` residual）、dblclick（message-level 两快速点击=两次 toggle；literal `WM_LBUTTONDBLCLK` 无额外 click/crash）、keyboard（Tab/Shift+Tab/Enter/Escape、跳过 disabled/hidden、无 chat IME 抢占）、1280×720/1920×1080/1440×900（1:1 frame-pixel 命中）、CoreCLR 子集、Zoom200 config-boundary negative。
   - 限制：无 disabled 视觉像素、无硬件双击（仅 message-level）、无 desktop DPI/per-monitor scale/fullscreen/letterbox/true zoomed UI/人工可见窗口/FPS/soak；Zoom200 仅证明 windowed GameResolution 几何用 100% Window，非 zoomed-UI 测试。D1/D12 仍 PARTIAL。

6. **D6 early teardown + strict closure 扩展（R71/R72/R75/R82）**
   - Oreo `d5ecb42`：`entry.rs` 在 `event_loop.run_app` Err 和 panic unwind 时 best-effort 调 `shutdown_runtimes()`（mask-gated，保留原 error/panic），normal path 重构共享 helper；entry 单测 4/4；G 正常路径 D6 strict 8/8。
   - R82 CoreCLR Structured strict closure 真机：debug G + release R72 **12/12 PASS**，7 artifacts 按 engine 顺序 verified（bridge/pack/runtimeconfig/deps/Demo/Sdk.Raw/Sdk），trace378、mod hash `5198962761967784482`、replay strict 通过；tamper Demo/runtimeconfig、missing hash/dependency fail-open 0 loaded、no C#/STRUCT、normalized==control；raw planned-but-skipped identity 如实记录；QA R82 ACCEPT。
   - **D6 仍 PARTIAL**：strict opt-in only（默认未 strict）；无用户可见 status/preflight API；base runtime/hostfxr/shared framework/PDB 不在 closure；hot reload/卸载语义未做；真实 winit early Err/panic 故障注入未做（仅 entry 单测/源码）；legacy manifest 仍只 hash bridge+packs；strict 只保证 fail-open 不加载，不是用户门禁。

7. **release R72 与 Structured 真机扩展（R72/R75/R76/R77/R79/R80/R82）**
   - release R72（487s，132.9MB）上真实 muted 通过：TypedINI 64 values、pixel、OS 6/6+Enter、D6 strict 8/8、directed Bullet108、save 9/9 分类不变量（见 §21.3 PARTIAL）、ext ObjectExt/Round47/TypedIni、ClientProbe NativeAOT+CoreCLR、legacy×144、UI trace/trace+edge12、LAN diverge/Escape；Structured Native/CoreCLR 后续也在 R72 跑通。
   - ObjectExtStructured：NativeAOT/CoreCLR 真实客户端 outcome/replay 一致（control `10455157698139575519` / mod `5198962761967784482`）；R77 opt-in `OREO_OBJEXT_STRUCTURED_TRACE=1` 得 378 行/34 字段组（4 put+374 update，handles 358/359/360/381），default env 0 行且 hashes/replays 不变；R79 generated-runtime harness 双后端 352/352；R80 CoreCLR 24/24（含 Native 回归）trace 文本/哈希与 NativeAOT 一致；R82 strict 12/12。
   - **限制**：trace 是 sample 诊断格式，非独立 byte oracle/exhaustive real-client checker（真值仍 R64 harness）；Structured 真机无 save/load/LAN/Anim/Bullet/UI；release R72 未跑 Pack.All/full fastloop/WOL/真实硬件/可见窗口/bit-exact save/新控制 benchmark；release 在 R77/R79 后未重新构建（pack 可加载）。

### 23.3 仍未关闭与交付风险

1. **D21 OPEN，C# UI gameplay command 复制实现=0（最高优先）**
   - 没有任何 engine-owned generic replicated extension gameplay command；无新 opcode/HostApi/schema/SDK submit API；冻结 HostApi 144B 未改；RFC §8 仅同步证据。
   - T1 单端 UI-click→权威逻辑、T2 双端 A点击B执行、T3 forge/duplicate/expiry/capacity、T4 本地 AddMoney bypass 负向、T5 save/reconnect、T6 schema identity、T7 backpressure、T8 回归矩阵均未执行。R69/R70/R75 LAN mismatch 是检测；R69 Bullet 是既有原生 ForceFire 命令→扩展 Hook；本地 UI toggle 仍是 LocalPresentationOnly，不写权威 sim。
   - 白天需评审 Path B/A/E（RFC Path B 通用扩展命令 vs 复用 native 命令等）；未批准前不要大改冻结 ABI/协议；实现后仍需多轮（按此前估算 D21 约 3–6 轮）。

2. **save/load 仍 PARTIAL/non-bit-exact（未在本夜改变）**
   - R64/R67/R71/R72/R75 的分类不变量 PASS（restored tick/credits/houses/entities/ext bytes/rollback）不等于保存后轨迹等价；stock normalization/全对象唤醒仍导致 TypedINI/ObjectExt/Advanced post-load credits/ext-size/state-hash 偏离。产品需决定接受此语义（文档/API 明示）或投入 engine 持久化 sleep/steady/timers/确定性唤醒合同并重跑矩阵。

3. **WOL relay-sequenced / observer / watchers / reconnect 未测**
   - 只有真实 muted direct-loopback LAN；WOL relay executable未部署/未测 relay-sequenced DESYNC、observer/watcher、重连/大厅回归；R70 Escape 只回 main-menu shell exit13 disconnected，不是 LAN lobby/quit0。

4. **D6 仍 PARTIAL**
   - 见 §23.2-6：strict opt-in、无状态/preflight UI API、默认不 strict、base runtime/PDB 不入 closure、无热重载/真实 early failure 注入。

5. **新 pack 后全量门禁未重跑/构建副作用**
   - R71 的 full test-engine/fastloop/自然回归基于 R71 canonical packs；R77/R79 改了 Structured 源/重建 native+CoreCLR Structured bin 与共享 SDK/Generators Release bin（非固定 hash），之后 **未重跑 build-and-test/test-engine/fastloop**；新 Structured 由 R77/R79/R80/R82 单独真机/harness验证，但最终发布前需重新冻结/pin 并跑一次全量门禁，不能用 R71 全量替代最终所有 pack。
   - release R72 覆盖已宽但未跑 Pack.All/full fastloop/WOL/真实硬件/bit-exact save；R72 在 R77/R79 之后未重建，虽然可加载新 pack，但 canonical pack vs release pin 需最终统一。

6. **既有残余仍存**
   - D1/D12 PARTIAL（无 disabled 像素、硬件双击、DPI/per-monitor、fullscreen/letterbox、真实 zoomed-UI、人工可见窗口/FPS/soak）；D7/D8/D18 PARTIAL；D19 Hook2/3 OPEN；app:: 全量 **881 passed / 68 failed / 42 ignored**（52 frozen-save fixture、10 Hills.mmx 缺失、其余环境/夹具）仍未处理/未 WAIVED；D4 11 WAIVED 不可新增。
   - `ext_native.rs` 仍约 514KB/11,852 行；R66/R67/R71 仍在夜间多次重建 debug exe（E→F→G）并做 release R72；最终冻结后无新 Rust；C# fastloop 有效但 Rust/AI/final 全量构建成本未根本下降。R67 checksum folding 每次 active state 序列化/SHA 开销未成为 gate；R74 仅指示性。

### 23.4 评审下一步建议

1. **优先做 D21 设计裁决与最小实现**：评审 Path B/A/E；若 B，先 Rust-only generic replicated extension command（record/schema/version/extension_id_hash/command_id/sequence/whitelist/authorization/admission/DoList dispatch）+单端 T1，再 LAN 双端 T2/T3/T4，最后 WOL relay-sequenced/observer/reconnect、save/load/replay/schema mismatch 矩阵。**D21 仍 OPEN 前不要把 R69 Bullet/LAN mismatch/UI pixels 当作 UI 逻辑联机闭环证据。**
2. **D6/发布收口**：决策 strict 是否默认（先迁移 canonical/test manifests），加用户可见 preflight/status/required-extension 启动门禁，明确 base runtime/PDB closure/信任说明、hot reload 不做语义、true early-exit injection；在最终 pack 冻结后重跑全套 `build-and-test`、自然 `test-engine -Full`、fresh fastloop、release 核心/扩展矩阵并重新 pin。
3. **save/load 语义决定**：接受 non-bit-exact 并 API/发布明示，或修 engine steady/sleep/timers 确定性恢复；在决定前保持 PARTIAL，不宣传 bit-exact。
4. **WOL/observer/reconnect 与真实网络**：部署 relay/构建环境，扩展 LAN harness 到 relay-sequenced positive DESYNC、lobby clean return、observer/watcher 与重连；补真实硬件/可见窗口/DPI/letterbox 验收。
5. **债务清理**：app:: 68 triage/waiver；共享 SDK/Generators bin 非确定性固定输出；`ext_native.rs` slice3/test 拆分；release R72 之后新 Structured pack 全量门禁重跑；继续独立 QA 与 canonical ledger 单一最新口径。

**夜跑一句话：R67–R82 把“检测/真机加固/结构化扩展/Release/封板”做得非常扎实，解决了联机 checksum 遗漏与真实客户端 Bullet 两大缺口；但真正的 UI 逻辑命令联机闭环（D21）还没有开始实现，仍是下一阶段的首要工程与评审事项。**

---

## 24. 评审指导：停止外围打磨，以 D21 最小闭环为唯一主线（2026-12-22）

### 24.1 对“原地打转/卡住”的评审判断

- **外围质量/覆盖有大进展，D21 主线没有进展。** R64–R82 解决了非常多可靠性与工程债（真实 UI 像素/OS 输入/多分辨率/Enter、checksum 扩展状态覆盖、LAN 分歧检测与 clean Escape、directed ForceFire Bullet、D6 strict/teardown、Structured Native/CoreCLR/trace、release R72、QA 封板），这是实打实的进步；
- 但从用户最终目标看，**R66–R82 共 17 个记录轮、D21 完成度仍是 0**：没有 generic replicated extension gameplay command、没有单端 T1/双端 T2/T3–T8、HostApi/schema/opcode 未动。所谓“D21 相关”的 checksum/LAN mismatch/directed Bullet/UI pixel 都是检测、本地展示或既有原生命令反应，不是 UI 逻辑命令复制。用户的“卡住”感是准确的，不应再用加固成果掩盖主线停滞。
- 原因不是信息不足：RFC 已完成源码调研、方案比较和 T1–T8 验收；R67/R69/R70 还搭建出了可复用的 checksum、双端 loopback、真机 muted 脚本底座。**真正缺的是评审决策与实现开工**，不是再多一轮 UI edge/trace/发布验证。评审（我）此前只强调“先调研不预设”，没有要求调研收敛为批准/拒绝的决定，导致 RFC 变成长时间 OPEN 的滑动文档，这一点应修正。

### 24.2 路线选择指导（评审意见，不是冻结 API）

基于 RFC `specs/round64-ui-gameplay-commands-rfc.md`（尤其 §0、§4–§8）及当前自有 mod 需求：

1. **先按“UI 点击需要触发什么”做范围判断（一天内定案）**：
   - 若近期 UI 只会触发 **已有原生命令**（移动/攻击/建造/训练/既有能力等）：选 **Path A/E**（UI 只提交有 codec 的原生命令 + 扩展在确定性 Hook 中反应），最快；但必须明确限制聊天/任意 AddMoney/自定义动作，不能对外宣称通用 UI 逻辑命令。
   - 若确实需要 **自定义 mod 逻辑动作**（如按钮执行自定义加减资源、特殊效果、非原生命令能力）：选 **Path B 的窄 MVP**——engine-owned、schema-versioned 的通用扩展玩法命令记录，走既有 native command/OutList→DoList/transport 管线；**不选独立旁路 Path C**（会复制排序/延迟/事务/replay/反作弊，风险最大），deterministic sim hooks/Path E 只作为自动反应补充，不是玩家点击意图的同步通道。
2. **评审倾向推荐：Path B 窄 MVP**，因为你的 UI 逻辑目标包含任意自定义操作，Path A/E 无法表达；但 Path B **不要照搬 RFC 整张大表一次做完**，只先支持一个有真实需求的白名单动作与一个明确参数集，验证完整生命周期后再扩。

### 24.3 最小垂直切片：按闸门推进，不再无限 OPEN

**第 0 闸（ADR，先做，不能再拖）**
- 一页决策记录：选 B（窄 MVP）或 A/E；明确第一个动作（建议一个低风险、可逆、数值型动作，如带限额的 extension action/加钱或行动点，禁止任意指针/任意 opcode）；明确 scope/非目标（本阶段不做 WOL reconnect/observer、不做热重载、不扩 UI B1）。
- 评审/tech lead 在 **同一个工作日内批准或拒绝**；拒绝 B 就立即采用 A/E 并关闭 B 的通用性承诺，不允许继续“OPEN 等以后”。

**第 1 闸：Rust-only 命令核心 + 进程内/纯测试（先不碰公共 ABI、不改 canonical UI sample）**
- 新引擎拥有的命令 record（保留 opcode/namespace、extension id/schema/version、command id、sequence、sender house、tick/参数编码），桥接或直接接入既有的 native command admission→OutList→LAN/WOL transport→DoList dispatch；遵守既有 owner/execute tick/输入延迟/容量规则；不能静态调用本地 `SafeCommand` 绕过联机队列。
- 白名单解码/执行：未知/非法/foreign house/非法参数/过期/重复 sequence 一致拒绝；有界容量/背压、错误返回 typed status；不在未授权路径上执行。
- 加负向/单元测试：伪造、未知 action/schema、重复/乱序/过期、容量满、错误 house、命令只执行一次；**不需要 UI/ABI 也先证明引擎命令内核正确**。
- 复用 R67 checksum：确保此类命令对权威状态或扩展状态的修改进入 R67 覆盖范围；negative local bypass 由 checksum/状态不一致抓出。

**第 2 闸：additive 提交 API/ABI 评审 + SDK typed 入口 + 单端 T1**
- 第 1 闸通过后才评审提交接口（例如独立 optional versioned `OreoUiCommandApi`/additive export 或经批准的 HostApi append；**不得未经评审直接改冻结 144B HostApi**）；SDK 提供 typed `SubmitGameplayCommand(...)` guard，拒绝旧 host/未知 schema/超限；普通 `House.AddMoney`/TryAction 仍不冒充联机提交。
- 新 test-only sample（不改变 `UiOverlayDemo` 的 LocalPresentationOnly 语义）：按钮 OnClick 只提交命令并显示 pending；下一权威 tick 后根据真实 `House.Credits`/对象/extension state 刷新 confirmed；禁止本地先改权威值再传播。
- **T1 通过标准**：单个真实客户端 muted hidden `-SPAWN -NOAUDIO` 中点击→命令→正常 tick 执行→权威状态/hash 改变（与 baseline 不同）→下一帧 C# 读到权威值并更新 UI；replay-verify 匹配 pack 复现，缺/错 pack 拒绝。仅本地 AddMoney 的旧探针不算 T1。

**第 3 闸：双端 LAN direct-loopback T2/T3/T4（首个真正的联机逻辑闭环证据）**
- 复用现有 muted twin LAN harness：A 的真实 UI 点击提交命令、B 不点；A/B 两端同 tick/顺序执行恰好一次，credits/实体/extension state/final hash 与 checksum 一致；B 的本地 C#/UI 从自己的权威状态刷新（不传 A 的 UiNode/Toggle）。
- T3 矩阵：A/B 同 tick 同/不同命令、快速连点、重复/重传包、伪造 house/对象/capability、非法/超限参数、过期记录、pause/chat/observer/replay 时点击——一端拒绝则所有端一致拒绝/不改变状态；指针/焦点/本地 UI 状态不允许绕过命令层。
- T4 负向对照：一个故意绕过命令、OnClick 直接本地 `AddMoney` 的 pack 变体，必须在双端网络测试中被 checksum/状态/hash 检测为分歧（或 SDK/引擎直接拒绝）；证明测试不是只断言发起端日志。
- 只有 T2/T3/T4 全部有真机原始日志/hash/独立 QA 接受后，D21 才可从 OPEN 升为 PARTIAL/相应闭合。

**第 4 闸（后续，不阻塞首个闭环）：WOL relay-sequenced/replay/save-load/reconnect/observer/T5–T8**
- WOL relay-sequenced 的 schema gate、DESYNC 正/负、Escape/lobby return、observer/watcher/reconnect；save/load pending/已执行队列/去重状态/epoch 清理；T6 schema/version identity、T7 容量/背压、T8 UI/旧回归与 ABI check 不变。
- 若需要网关/relay 环境，明确环境和负责人；不能用 LAN 结果外推 WOL。

### 24.4 下一轮工作纪律（防再次空转）

1. **唯一主线是 D21**（按第 0→1→2→3 闸）。下一记录轮/夜间冲刺的主线验收只看“ADR 已批准 + 第1闸 Rust 核/测试 + 是否推进 T1/T2”；没有这些，不管 UI edge/QA/docs 多绿都视为偏离主线。
2. **冻结外围新增**：在 T1/T2 未出现前，暂停新增 UI 边界、Structured trace 变体、D6 状态 UI、发布包装/文档美化、性能微基准；只允许两类插队任务：真正阻塞 D21 的构建/环境 bug，或会导致数据丢失/崩溃的严重缺陷。
3. **一个 decision owner + 时间盒**：RFC 评审须在 **4 小时内**给出 A/B/E 结论和首动作白名单；第 1 闸 Rust 内核时间盒建议 1 个夜间窗口；若在第 1 闸发现 Path B 不可行（如 command codec/容量/relay schema 的硬阻塞），立即评审回退到 Path A/E 并缩小承诺，不允许第 2 天继续以“再调研”名义维持 OPEN。
4. **与 D21 无关的遗留项另批处理**：save/load bit-exact 语义、D6 默认 strict/status API/base runtime closure、app::68 既有失败、D19 Hook2/3、D1/D12 DPI/visible/manual 等单独排期；它们不阻塞 D21 第 1–3 闸，也不应再抢占 D21 主线。
5. **证据纪律**：每次只增加与当前闸门直接相关的测试；R67 checksum、R69/R70 LAN mismatch/Escape、R69 directed Bullet、R76–R82 Structured 真机/trace/strict 保留为已验证基础，但不得重复计作 D21 进度；CI/QA 仍独立，防夸大。
6. **成功标准（本次指导）**：下次评审时能看到 (a) ADR 已批准并明确限制/范围；(b) 第1闸 Rust 命令核心与伪造/重复/越权/容量测试可复跑；(c) 至少 T1 单端真实客户端 muted 证据，最好 T2 LAN 双端闭环第一例；否则不应再报告“又完成一轮加固”，而应直接指出 D21 未开工。

---

## 25. Round83 方向复核：D21 窄 MVP 首次闭环（2026-12-22 20:50）

### 25.1 方向判断

**是的，现在明显在往预期方向发展，而且正好落实了 §24 的指导：停止外围打磨，以 D21 为唯一主线，先 ADR 窄 MVP，再 Gate1 Rust 核心 → Gate2 optional additive API/SDK/test-only pack → T1 单端 → T2 LAN 双端 → T3 并发/快速/容量 → T4 负向 bypass。**

这不再是“又一轮加固”：**第一次有真实 C# UI 点击 → 引擎拥有的复制命令 → LAN 两端同序执行 → 两端权威 credits/UI 读回 → replay 一致/缺 pack 拒绝**的闭环证据，D21 从 `OPEN` 升为 **`PARTIAL`（仅窄首切片）**。方向评分应为明显正确；现在的任务是把窄 MVP 的残余压实、不要回到铺外围，也不要过早宣称完整/生产。

### 25.2 实际交付与证据

- **Gate0**：`specs/adr-001-d21-ui-gameplay-command-mvp.md` 批准 Path B 窄 MVP，选择单动作 `GrantCredits`，限定范围/非目标/验收闸门。
- **Gate1（Rust 引擎核心）** Oreo `6ba9f5d`：
  - opcode **0x37**、24B `UiCommandRecord`、schema1/action1 `GrantCredits`；
  - amount 1..=500、per-source cap 1000、issuer-only（从 authenticated command header 解析 owner，不信任 body target）、checked i32 add、64-window dedupe、state serialized、replay v7 + migration digest `0xA0506ED1`；
  - 20/20 `ext_commands` focused tests；自然 `test-engine -Full` `r83-final-green` 34/34 PASS，core **6573 passed / 11 WAIVED / 605 ignored = 7189** + integration5 → **6578 / 11 / 605 = 7194**；11 WAIVED 名单与历史 diff 0；39a/39b parity 不变。
- **Gate2（optional additive 绑定）** Oreo `f9c77c6` / root `ced7b15`：
  - 冻结 **`OreoHostApi` 144B 未改/断言保持**；
  - 独立 optional 32B `OreoUiCommandApi` + 16B receipt，`oreo_ext_bind_ui_commands` optional export；SDK typed `ExtensionContext.UiCommands.TryGrantCredits(...)`；新 test-only `UiGrantDemo`/`Pack.UiGrantDemo`；canonical UiOverlay/旧 packs 未改；
  - 最终 debug 候选 **exe H `de46ac7f11669ed50a7867b1bb2bea52b954c32782746e549efdaaa42f86d039`**（143,000,576B @19:45:48，由 clean f9c77c6 构建 764.4s）；test pack `871f5ad6…` 1,417,728B。
- **真实 muted hidden 客户端证据（exe H，QA R83 ACCEPT）**：
  - **T1 PASS 28/28**：真实 PostMessageW 点击 frame30 → C# accepted/queued seq1 → Rust 引擎记录 frame30 applied source0 owner0 +100，credits **5000→5100** → 下一 C# frame31 读回权威 5100、receipt0、pending0；replay v7 带 pack `--replay-verify` exit0 复现 hash `4510768363934989659`，缺/错 pack 拒绝；无本地乐观写。
  - **T2 PASS 38/38（首个真实 LAN UI-click 逻辑复制）**：仅 host 点击 frame45；host/guest 在 **frame55 两端独立 applied 同一 source1/owner1/seq1 +100**，credits **10000→10100**；guest 点击次数 0、但自身 C# frame56 读回 10100；双端 sync 331/331 equal；两 raw replay 均含 0x37 且 ending `8764390895154480009` 相同。
  - **T4 PASS 30/30（负向）**：host `OREO_D21_BYPASS=1` 让 OnClick 本地 `AddMoney`（writes4/failed0），guest 正常；两边 zero `[UI-CMD]`，host credits10100 vs guest10000；双端真实 checksum mismatch frame260（mirrored `0x4baf9052`/`0xedef9052`）、定向 Escape → 自然 disconnected/13/frames260 clean；replay endings 不同。证明 R67 checksum 可作为本地绕过负向检测。
  - **T3-rapid PASS 41/41**：3 次真实快速点击 seq1..3 → 两端 frames55/60/65 各 applied 一次 +100，最终 +300。
  - **T3-both PASS 35/35**：host source1 + guest source0 各点一次 → 两端在相同 observed frame55 同序 `[source0, source1]` applied +200；注意 observed timing/order 不是对所有拓扑的保证。
  - **T3-cap PASS 42/42（labeled rerun）**：host 12 次快速点击全部 tentative `status0 accepted/queued seq1..12`；两端恰好 seq1..10 applied +1000（10000→11000），seq11/12 在 dispatch 时 `refused cap_reached`；无超 cap/无 mismatch；**pending 仅靠 timeout frame162 清除，提交时不返回 typed Limit**。
  - **exe H 回归**：pixel、OS 6/6+Enter+CoreCLR、TypedINI 64 values、ext3、ClientProbe 双后端、D6 strict 8/8、save/load 9/9 分类（bytes +26B、旧 G/R72 saved/restored/final hash 相同，F1–F6 非 bit-exact 仍 PARTIAL）、directed Bullet108 均 PASS；replay v7/新 snapshot digest 属预期。
  - **release R83**：从冻结 f9c77c6 构建（505.2s）`Oreo\target\release\vera20k.exe` 133,054,976B @20:35:53 SHA `8ae7b4f0a47067f564098f674e7d97f5803bcd00a1801c6f3d2a14b0b9b464e7`；lead-run 记录 T1/T2/T3/T4 在 release 亦 labeled PASS（同 debug H hashes），完整 release 回归/独立 QA 状态以 `release-R83-e2e`/`qa-r83-release` 为准（评审时 `artifacts/qa-r83-release/REPORT.md` 20:44 刚生成，工作树仍有在写文档/进程，需待其封板）。
- **独立 QA R83**：`artifacts/qa-r83/REPORT.md` ACCEPT 全部窄 MVP 证据；无剩余 Major 产品/验证失败；推荐 D21→PARTIAL（不是 full/closed）。run1 的 T3-cap parser FAIL 与 T4 parser FAIL 已保留并修正为 labeled run2；没有隐藏。

### 25.3 现在必须保持的评审边界与残余（窄 MVP 内优先）

1. **D21 只是 PARTIAL 窄首切片，不是完整在线/生产闭环**
   - 仅一个 action（GrantCredits 示例 amount100）、一个 test namespace/pack、NativeAOT/backend1、生成地图/debug H（及 lead-run release R83）；没有通用自定义 handler/多动作/多 pack/完整 UI 动作。
   - CoreCLR bridge 未转发新 `OreoUiCommandApi` → CoreCLR pack 返回 Disabled；不能说双后端 UI 逻辑命令已通。
   - 32B/16B optional bind ABI 仍是实验性、非 release-frozen；缺独立 ABI/schema addendum 评审；无 dedicated Gate2 bind/submit guard 负向单测（旧 VUI1 mailbox guard 测试不算）。
2. **Cap/dedupe key 的权限语义风险（最优先修）**
   - cap/dedupe 按 authenticated wire **source byte** 计，不是 resolved House/owner；正常拓扑一 source↔一 owner 已证；但 shared control/custom grant 下多个 source 可映射同一 House，各自可 grant 1000 → 单 House 可能超过预期 1000 cap。需要 owner-keyed cap/dedupe（或明确禁止/文档约束 + 配置），并补 multi-source→same-house 测试。
   - cap/dedupe 状态已序列化，但未单独折入 R67 live checksum；credits 分叉可被检测，仅 dedupe/history 差异可能不被检测，需评估或文档化。
3. **Submit 语义/UX 的 tentative-cap 问题**
   - 提交 precheck 不计已排队未 applied 的 0x37，因此连续点击可全部 status0 accepted/queued，但后续 dispatch-time cap_refused；pending 仅 timeout（frame162）清除。要在 API/UX 明确 `Accepted ≠ Executed`，并提供 async receipt/结果查询或把 in-flight 计入 precheck，避免 UI 长时间显示 pending 后才静默超时；建议下一小步修。
4. **T3 真实 wire/生命周期负向仍不完整**
   - 真实线上注入 forged source/house/token/namespace、duplicate/replayed/stale/out-of-window packet、malformed wire、late expiry、dispatch 时 OutList 满等仅在 Gate1 单元/进程内测试，未真机注入；pause/menu/chat/modal/observer/replay-playback 时点击 in-flight 未真机验证；T5 save/load pending队列/去重/epoch、T6 schema mismatch/relay gate、T7 backpressure 未做。
5. **WOL relay/observer/reconnect 仍未测**
   - 仅 direct-loopback LAN real twin；WOL relay-sequenced/observer/watcher/reconnect/T5–T7 未部署/未验证；LAN 结果不能外推 WOL。R83 replay 仅 v7，v6 被新 build 拒绝；完整旧 save migrate() 真机未验；新旧 peer 混用靠 build digest 拒绝，relay schema gate 未实机。
6. **既有未关闭项不变**
   - D6 PARTIAL（status/preflight、strict default、base runtime closure、hot reload、真实 early-exit 注入）；save/load PARTIAL/non-bit-exact；D19 Hook2/3 OPEN；D1/D12 PARTIAL；app::68 既有/环境失败；D4 11 WAIVED 不可新增。

### 25.4 下一步指导（保持正确轨道，不回头铺外围）

1. **先把窄 MVP 自身打牢，不要马上加很多 action/UI 功能**：优先修 owner-keyed cap/dedupe + multi-source 同 House 测试；改善 tentative-cap submit/in-flight 语义与 pending timeout UX；补 Gate2 guard 负向单测；完成 optional bind ABI/schema addendum 评审（或明确 experimental/NativeAOT-only 边界）。
2. **再做真实的 T3 生命周期/负向**：用已有 twin LAN harness 注入 forged/duplicate/stale/expired/malformed wire、pause/chat/modal/observer/replay-playback click、dispatch 时容量满；需要真实 wire 注入器就做 test-only hook，不能用单元测试替代真机证据。
3. **WOL relay-sequenced/observer/reconnect/T5–T7**：部署/运行 relay 环境，验证 schema gate、DESYNC/clean lobby/observer/watcher/reconnect、save/load pending队列/去重/epoch；这是 D21 从 PARTIAL 往 full online 的必要闸门，不能跳过。
4. ** generality 的下一步只加“第二个动作/schema 版本”**：在第一个动作残余修完后，再加一个有代表性的第二动作或 schema v2，验证重复/容量/未知 schema/旧 peer 拒绝和扩展性；不要直接做“任意 handler/脚本命令”。
5. **发布收口**：等 release R83 的 QA/完整回归封板，确认 debug H/release R83 的 canonical packs/ABI/schema/replay v7 文档/旧 pack兼容；旧 G/R72 产物/证据转历史；更新 README/PROGRESS/DEVIATIONS D21 状态为 PARTIAL+Narrow 准确描述。
6. **继续冻结外围**：D6 状态 UI、Structured trace、额外 UI edge、文档美化、性能微基等不抢主线；只有在窄 MVP 残余/真实矩阵需要时插队。D21 完成度主指标从此变为：T1–T4 已证（第一动作）+ T3 真实负向/生命周期 + WOL/T5–T7 + 第二动作/schema 演化。

**一句话：方向对了，而且这次不是“又一次加固”，是 D21 真正从 0→1；下一阶段应保持 D21 主线，先修 cap/dedupe owner 语义、tentative submit UX、Gate2 guard/ABI，再补真实 wire/生命周期与 WOL，之后再谈第二个动作和完整在线交付。**

---

## 26. Round84 收口复核：目标是否完成与后续工作（2026-12-22 22:40）

### 26.1 目标完成度判断（分两层）

- **窄 MVP/闭环验证目标：已达成并可交付。** Round83 打通 D21 真实链路（C# UI 点击 → 引擎 0x37 复制命令 → LAN 两端权威 credits/UI 读回 → replay/负向检测），Round84 又修掉 §25 提出的两个最紧残余：owner-keyed cap、in-flight typed Limit 提交语义，并补 dedicated Gate2 guard 负向测试。独立 QA R83/R84 ACCEPT。D21 不再是 OPEN/0，而是 **PARTIAL（窄首切片）**。
- **D21 完整在线/生产交付目标：未完成。** 当前仅一个 `GrantCredits` 测试动作、单 namespace/test-only pack、NativeAOT-only、生成地图与 direct-loopback LAN；缺 CoreCLR forwarding、冻结/评审通过的提交 ABI、真实 wire 负向/生命周期、WOL relay-sequenced/observer/reconnect、T5–T7、第二动作/schema 演化与完整 release/全量门禁。D6 PARTIAL、save/load PARTIAL/non-bit-exact、D19 Hook2/3 OPEN、D1/D12 PARTIAL、app::68 既有失败、D4 11 WAIVED 也仍未关闭。**不能把 Round83/84 的窄 MVP PASS 写成“完整目标完成/可发布联机框架”。**

### 26.2 Round84 已兑现的 §25 优先项

- **Owner-keyed cap/dedupe cap key**（Oreo `12450d5`，3 files +783/−23；无 HostApi/C#/pack/snapshot digest 变化，digest仍 0xA0506ED1）：
  - `ExtensionCommandState.granted` 保持字段/类型不变，但 key 改为 resolved owner House index（i8，越界 typed `OwnerIndexOutOfRange`）；两个 wire source 控制同一 House 共享 1000 cap；`seen`/`next_issue` 仍按 source+sequence（per-source 唯一/去重）。
  - 新 owner 测试：两 source→同 House 共享 cap 等 3 个测试；`ext_commands` **23/23**（20 原 +3 owner-key）。
- **Local-only in-flight 预检 + typed Limit**：
  - thread-local `INFLIGHT_UI_GRANTS`（不序列化/不共享/不进 checksum），仅在 OutList 成功 admission 后记录；apply/refuse/duplicate/stale 与 world late_entry 退休、age900/world 身份 prune、bind/shutdown/drop/首 tick 重置；
  - 提交预检 = committed(owner)+pending(owner)+inflight(owner)+request；超 cap → typed **`Limit` status=6 seq=0**；硬 dispatch cap 仍权威，Accepted 仍 tentative。
  - 真实 rapid-cap：debug I 与 release R84 上 12 次 rapid clicks：前 10 次 status0 seq1..10 applied 两端 +1000（10000→11000），clicks11/12 **typed Limit status6 seq0**（callback_limit accepted10/limit2/dispatchRefusal0），pending 在权威读回后下一帧清（debug86/release91）→ §25.3 tentative-cap UX 已真机修复。
- **Gate2 独立负向单测/ledger**：`ext_native` UI专项 **3/3**（null out/outside FrameEnd/null或foreign ctx/wrong namespace/schema/action/amount/flags/cap Limit、rapid-cap ledger 退休、expiry/reset）；ext_commands 23/23；targeted migration **4/4**；check exit0。
- **最终构建/真机**：
  - debug **exe I `81a542b13b0d9d08f5a93fd96a3deb0e31360567eccb1c9565e7b0624b9e896c`**，143,016,448B @22:01:30，构建 wall782s；
  - release **R84 `dc95d44b2b882583194dcd950778f9f84d651068867804466d25c3f9796346df`**，133,049,344B @22:13:34，build wall511.6s；
  - 两二进制上 T1 28/28、T2 38/38、T4 30/30、T3-rapid41/41、T3-both35/35、T3-cap42/42 全 labeled PASS；T1 final hash4510768363934989659 不变；T3-both observed order/timing 在 debug/release 不同（同二进制两端一致；recorded not assumed）。
  - Release R84 回归：TypedINI、pixel61-0、OS6-6+Enter、D6 strict8-8、save full9-9 分类 PASS（F1–F6 save仍 PARTIAL）；ext3/ClientProbe2/Bullet 未在 R84 release 重跑（H/R83 已过，R84 源码只涉 D21 ext_commands/ext_native/bridge? R84 root 说明未重跑，不宣称 R84 全部重跑）。
  - QA R84 `artifacts/qa-r84/REPORT.md` **ACCEPT scoped fix，无 Major**；D21 保持 **PARTIAL narrow first slice**。

### 26.3 仍存风险/未完成（后续清单，按优先级）

1. **真实 wire/生命周期负向与 T5–T7（最优先下一闸）**
   - 真实网络注入 forged source/house/token/namespace/malformed/duplicate/replayed/stale/out-of-window/late-expiry record，dispatch 时 OutList 满/T7 backpressure；当前多为 Gate1 单元/进程内测试。
   - pause/menu/chat/modal/observer/replay-playback 时 UI 点击/in-flight；T5 save/load pending 队列/去重/epoch、T6 schema version mismatch/relay gate、T8 全回归。
   - T3 的 rapid/both/cap 已真机，但不能称 T3 全矩阵；真实 forged/dup/stale/late 注入仍未做。
2. **WOL relay-sequenced / observer / watcher / reconnect 未部署/未测**
   - 仅 muted direct-loopback LAN；WOL relay schema gate、DESYNC/clean lobby return、observer/watcher/reconnect 全未验，不能以 LAN 外推 WOL。
3. **Gate2 提交接口/ABI/schema 未冻结评审**
   - 32B `OreoUiCommandApi` +16B receipt + optional export、SDK `TryGrantCredits` 仍 experimental NativeAOT-only；需正式 additive ABI/schema addendum 评审（或明确 experimental scope）；CoreCLR bridge 未转发→返回 Disabled（若要跨后端需实现+测试）；managed SDK table 字段负向/C# callback_limit receipt 语义未独立单测。
4. **R84 残余技术语义**
   - cap/dedupe 未折入 R67 live checksum（credits 分歧可抓，仅 dedupe/history 差异可能不被抓）；header 其他 flags 未归属。
   - in-flight ledger 是 thread-local，假设同 sim 线程/同 world；其他线程/多 world/过期只会低估预检（硬 cap 仍权威）；`OwnerIndexOutOfRange` 是 typed 拒绝但 owner mapping/shared topology 还需测试。
   - R83 实验 save 在非 identity shared/custom 拓扑下 source-keyed granted 旧值可能按 owner index 重解释；正常 identity 拓扑有效，不称通用 save migration 兼容；full old-save 真机 migrate 未验（3 个旧 migration fixture failures 为既有基线）。
   - 无多动作/多 pack；下一 generality 步骤应为“第二动作或 schema v2”，验证未知 schema/旧 peer拒绝/容量/重复；不要直接任意 handler。
5. **最终门禁/发布**
   - R84 未重跑自然完整 `test-engine -Full`（R83 f9c77c6 为 34/34，core 6573/11/605 + integration5 = 6578/11/605=7194）；R84 新增 owner/guard tests 后应至少跑完整自然全量并确认计数（预计 +6：23 vs20 ext_commands +3 guard? 待实测）。
   - release R84 未重跑 ext3/ClientProbe2/Bullet/全部 fastloop/最新 Pack.All；H/R84 canonical packs 需 pin；新旧 R83 save 迁移策略需明确；旧 G/R72/R83 证据转历史。
6. **其他未关闭项不变**
   - D6 PARTIAL（strict opt-in、no status/preflight API、base runtime closure、hot reload、real early-exit fault injection）、save/load PARTIAL/non-bit-exact（F1–F6）、D19 Hook2/3 OPEN、D1/D12 PARTIAL、app::68 既有/环境失败、D4 11 WAIVED 不可新增。

### 26.4 建议的下一步（继续 D21 主线，先完成“真机负向+WOL”再谈扩张）

1. **R85 最小目标：真实 wire/lifecycle 负向 + T5/T6/T7**
   - 用现有 muted twin LAN harness 注入 forged/duplicate/stale/out-of-window/malformed/expired record、capacity/OutList-full、pause/menu/chat/modal/observer/replay-playback click；验证所有端一致拒绝/不重复/不越权/不超 cap，pending/去重/epoch 清理与 save/load（T5）、schema mismatch（T6）、背压（T7）。
   - 修复中发现的问题保持窄范围；不要同时加多动作。
2. **WOL relay-sequenced 验证**：部署/运行 relay 环境，扩展 twin harness 测 schema gate、DESYNC/Escape lobby return、observer/watcher/reconnect；如环境不可得，明确标记 BLOCKER，不拿 LAN 结果关闭。
3. **冻结 Gate2 ABI 或明确实验边界**：写 ADR/schema addendum，范围/version/limit/receipt 语义/向后兼容/CoreCLR forwarding 决策；补 managed SDK guard 负向单测；若要 support CoreCLR，转发 32B API 并双后端 T1/T2 复验；否则明确 NativeAOT-only。
4. **第二动作/schema v2 与容量/未知/旧 peer 测试**：只选一个代表动作（非任意 handler），验证命令扩展性、schema version 拒绝、多动作白名单/多 pack/限额；保持 HostApi 144B 不改与 additive 评审。
5. **最终收口**：R84/R85 树自然完整 `test-engine -Full`、final release 全量矩阵（ext3/ClientProbe2/Bullet/UI/OS/TypedINI/D6/save 分类/full fastloop/Pack.All）、canonical hashes/pins、旧 evidence 归档；把 D21 从 PARTIAL 升级仅限已证范围，完整 online 另列剩余（WOL/observer/reconnect/T5–T7/ABI/第二动作）。

**一句话：Round84 已把 Round83 窄 MVP 的 owner cap、typed Limit 和 Gate2 guard 三项优先残余做实，且 debug/release 双端/真机/QA 通过。对于“最小闭环是否跑通”的目标，已经完成；对于“D21 完整在线交付/生产框架”的目标，仍未完成——下一阶段应沿主线补真实 wire/生命周期负向、T5–T7、WOL/observer/reconnect、冻结 ABI/明确 CoreCLR 边界与第二动作，而不是回到外围加固。**

---

## 27. SDK 发布形态评审：NuGet 发布与仓库开源（2026-12-23 00:07，用户提出；待决）

### 27.1 来源、定位与现状基线

- **来源**：用户明确要求在 SDK 评审中考虑“发布成 NuGet”和“仓库开源”。本节是评审议题登记，不是实现结论、排期承诺或发布公告。
- **定位**：属于独立于 D21 主线（§24–§26）的 SDK 发布/交付轨道；与 D21 窄 MVP、D6 加载器完整性、D17 命名决策等既有账本不互相替代。具体许可证、包 ID、版本号、发布源和开源时间表均待评审决定，本节不预设裁决。
- **现状基线（评审输入，不代表已经具备发布条件）**：
  1. **SDK 在主仓内，不是独立包**：`Oreo.Extensions.Sdk`、`Oreo.Extensions.Sdk.Raw`、`Oreo.Extensions.Generators` 三个工程位于 `Oreo.Extensions.Sharp` 主仓 `extensions/src/`；当前工程文件没有 `PackageId`、`Version`、`GeneratePackageOnBuild` 等发包配置，也没有已发布 `.nupkg` 的证据。Raw 由 SDK 传递依赖、生成器作为 Analyzer 打包的形态目前是消费者预期，尚不是已验证的包行为。
  2. **开源前置条件未整理**：主仓根目录当前没有 `LICENSE`；现有构建/验收脚本大量依赖 Windows 本机环境、真实客户端资产、私有路径和 Oreo 引擎工作树。主仓公开可见不等于这些内容可以原样公开或能在公开干净机器上直接跑。
  3. **首个外部消费者已出现**：Mars 已迁到独立仓库 `Oreo.Extensions.Mars`（与 Oreo 引擎仓、`Oreo.Extensions.Sharp` 主仓分开），Git 已初始化；骨架含本体 `Mars`、NativeAOT 薄壳 `Pack.Mars.NativeAot`、CoreCLR 薄壳 `Pack.Mars.CoreClr`、两个后端 manifest 与 CoreCLR bridge 占位。三个工程只通过 `PackageReference` 消费预期的 `Oreo.Extensions.Sdk` 与 `Oreo.Extensions.Generators`（生成器带 `OutputItemType="Analyzer"`、`ReferenceOutputAssembly="false"`、`PrivateAssets="all"`），版本在 `Directory.Build.props` 以占位值 `0.1.0-preview.1` 集中声明；仓库内唯一 `ProjectReference` 是薄壳 → 本体。当前尚未 restore、构建或运行，占位包尚不存在。

### 27.2 NuGet 打包与发布：必须评审决定的事项

| 编号 | 待决问题 | 评审关注点 / 需要的证据 |
|---|---|---|
| N1 | **发几个包、叫什么** | 方案 A：一个 `Oreo.Extensions.Sdk` 包，生成器作为 Analyzer 随包附带、Raw 为内部传递依赖；方案 B：`Oreo.Extensions.Sdk` 运行时包 + `Oreo.Extensions.Generators` Analyzer 包。确定正式 `PackageId`、与仓库/程序集/命名空间 `Oreo*` 命名的对应关系。Mars 骨架暂按方案 B 写了两个预期包 ID；评审定案后同步 Mars（若选 A 则删除显式 Generators 引用）。三个编译工程不必等于三个包或三个仓库。 |
| N2 | **包里放什么、不放什么** | 运行时 DLL、Raw DLL、Analyzer DLL 在 `.nupkg` 中的资产位置与传递规则；样例、测试、验收日志、内部脚本、构建产物、仓库文档不得误入运行时包。生成器只能起编译期作用，不得把 Microsoft.CodeAnalysis 等编译期依赖带入消费方运行时；确认 `PrivateAssets="all"` 不会让 Analyzer 流向下游，也不会阻断 Mars 本体和 pack 自身使用生成器。用 `dotnet pack` 产出做内容清单审查。 |
| N3 | **版本号与兼容性契约** | SemVer 规则：SDK 包版本、引擎 Host ABI 版本、生成器输出/manifest schema、pack 目标引擎版本之间的映射；迭代期可使用预发布版本。ABI 追加与 API 破坏性变更分别对应什么版本级别；是否需要 API 兼容基线/包验证、最低 .NET SDK/TFM 支持（当前工程目标 `net10.0`）。消费者（Mars）只钉 SDK 包版本时，如何知道它与哪个引擎/ABI 兼容。 |
| N4 | **双后端与干净消费方编译** | 纯 NuGet 消费方在不访问 Oreo/主仓源码的前提下，能编译使用组件特性的本体并产出 NativeAOT 与 CoreCLR pack；验证生成器在 `dotnet build`/`dotnet publish` 中确实运行，AOT/trimming 无新增阻塞警告。CoreCLR 仍需原生 `oreo_coreclr_bridge.dll`，明确它由扩展层发行物/引擎侧提供还是另行分发，并与 D10 的 Windows x64 范围一致。 |
| N5 | **发布流水线与权限** | 包从哪个受评审的 commit/tag 构建、谁有权发布、凭据如何保管（受信任发布/短期凭据，不把 API key 写进仓库或日志）；先投内部/预发布源还是直接公开源、如何撤回/标记弃用、是否发布符号包/SourceLink、是否签名、如何核对包内文件与源码版本。公开 CI 发布应只在 tag/评审门禁后发生。 |

### 27.3 仓库开源：必须评审决定的事项

| 编号 | 待决问题 | 评审关注点 / 需要的证据 |
|---|---|---|
| O1 | **开源范围** | 公开整个 `Oreo.Extensions.Sharp` 主仓，还是整理出对外 SDK 仓/只公开部分？SDK、生成器、Raw 与样例、验收脚本、内部文档、桥接分别怎么处理；“公开仓库”与“公开发布 NuGet”可以是不同闸门，不要求同一天。Oreo 引擎仓与 Mars 独立仓不在本文开源范围裁决内。 |
| O2 | **许可证与合规** | 主仓当前无根 `LICENSE`；评审选定许可证及版权/NOTICE、第三方依赖与样例素材的合规边界。确认只公开有权许可的代码/文档，不包含零售游戏资产、逆向提取物、私有路径/凭据、内部日志或第三方受限内容。Mars 作为独立下游仓时也应明确它对 SDK 的许可证兼容性预期。 |
| O3 | **公开哪些历史** | 私有历史中包含内部路径、验收流水和工作过程；评审采用整理后的公开初始提交/受控历史，还是公开全部历史。需要扫描 secrets、私有环境信息、大型/临时产物与不适宜公开的内部记录。开源前的每次公开种子应可重复审计。 |
| O4 | **公开 CI 能否离开当前机器** | 主仓现有脚本依赖 Windows、本机资产目录、真实客户端/Oreo 引擎工作树；公开仓至少应有一条干净克隆上的独立 CI：restore → build → 单元/契约测试 → pack → 包消费构建，不依赖零售资产、个人机器路径或游戏客户端。CoreCLR bridge 的 Windows x64 范围如保留，公开 CI 范围应如实说明，不能把本机验收脚本等同于公开 CI。 |
| O5 | **对外文档与协作入口** | 公开 README 以安装/包引用/最小示例/API 概览/版本兼容/贡献方式/问题反馈为主；内部 `PROGRESS`、`DEVIATIONS`、阶段评审大账本与真机验收流水不应直接充当对外文档。确定安全漏洞私下报告渠道、变更日志/版本标签与贡献者许可要求（如需要）。 |

### 27.4 验收出口（建议按闸门推进，当前均未开始）

1. **R1 决策记录**：形成受评审的发布/开源决定，至少明确 N1 包拓扑与正式 ID、N2 包内容清单、N3 版本兼容政策、N5 发布主体/源、O1 开源范围、O2 许可证、O3 历史策略。未定项保持 `待决`，不靠默认值静默生效。
2. **R2 真实包产物**：从受评审 commit/tag 执行打包，检查 `.nupkg` 内容与 Analyzer 生效方式；包内不依赖 Oreo/主仓源码路径；预发布源可安装、哈希/来源可追溯。
3. **R3 干净外部消费者验收（核心证据）**：在只拿到 Mars 仓库与 NuGet 源凭据的干净环境，把 `OreoExtensionsPackageVersion` 改为实际发布版本，仅靠 `PackageReference` restore 并构建 Mars 本体 + NativeAOT/CoreCLR 两个薄壳，再用引擎加载验证。若仍需访问主仓源码、submodule 或手拷未打包依赖，则不能算包发布闭环。
4. **R4 开源就绪**：许可证/NOTICE 落地、公开树与历史清理审计完成、对外文档成形、干净克隆公开 CI 变绿；达到后再决定变更仓库可见性与发布公开包。开源状态与 NuGet 发布状态分别记录，不用其一替代另一。

**一句话：SDK 评审新增“发布成 NuGet、仓库开源”这一独立交付议题；先定包形态/版本契约/发布权限，再定开源范围/许可证/历史与干净 CI，最终以 Mars 只靠 `PackageReference` 就能完成双后端 pack 的外部门禁验收。当前状态是待决、未发包、未开源、未验证，不改变 D21 及其它既有结论。**

---

## 28. Mars 首个消费者评审反馈：首批 UI 扩展所需的 SDK/引擎能力（2026-12-23 00:41，待决）

### 28.1 来源与当前事实

- **用户指令**：Mars 独立仓库先分 `Renders`（渲染便利扩展）与 `UI`（UI 扩展）两块，后续还会加更多；首批做三项，均归 `UI`。`AGENTS.md` 加两条硬性约束：**H1 所有功能必须通过 INI 暴露设置；H2 每次新增功能必须提供对应说明书**。
- **仓库现状**：`I:\Oreo.Extensions.Mars` 已初始化为独立 Git 仓库（`main`，尚无 commit/remote），`PackageReference` 消费 `Oreo.Extensions.Sdk` / `Oreo.Extensions.Generators` 的占位版本 `0.1.0-preview.1`。现拆为 `Renders/Oreo.Extensions.Mars.Renders.csproj` 与 `UI/Oreo.Extensions.Mars.UI.csproj`，两个薄壳（NativeAOT `OreoPack.Mars.dll` / CoreCLR `OreoPack.Mars.CoreClr.dll`）都引用这两模块；旧 `Mars` 占位组件删除，manifest `components` 为空。**未 restore/构建/运行；无任何 Mars 功能已接线或已验证。**
- **文档与约束已落地**：根 `AGENTS.md`（H1/H2 + 模块边界 + 完成定义）；`docs/features/README.md` 索引；三份独立说明书 `ui-unit-filter-bar.md`、`ui-selection-highlight.md`、`ui-batch-boarding.md`；INI 契约草案 `docs/ini/mars.example.ini`（三节 17/15/13 个键均已在各自说明书声明）；`docs/sdk-capabilities.md` 登记 C1–C8。说明书明确标注“设计草案/未实现”，不冒充可用功能。

### 28.2 三项首批功能与评审结论

| 功能（feature ID） | 类型 / 参考 | 目标行为摘要 | 当前状态与卡点 |
|---|---|---|---|
| 单位选择栏 `mars.ui.unit_filter_bar` | 行为复刻 `UnitFilterPanel.cs` / `UnitFilterButton.cs` / `UnitGroup.cs` / `UIRoot.cs` | 己方选中单位按最终 rules `GroupAs`（缺省类型 ID）分组；`Insignificant`/`DontScore` 隐藏；默认 3×3 60×48 cameo 格+2px 间距+8px 九宫格边框=200×164 贴视口左下；cameo 优先级 CameoPCX→Cameo SHP→CameoFile→uinocameo→默认 missing→黑；点击格仅本地保留同组己方选中、取消其他己方选中，不动非己方 | 设计完成，未实现。需要 C1、C2、本地选中过滤 C3、类型/ART 元数据与 C4 cameo/边框绘制；现有覆盖层只能实心/字形 |
| SelectionHighlight `mars.ui.selection_highlight` | 行为复刻 `GeneralHooks/SelectionHighlight.cs` | 选中触发一次柔和脉冲：Rise 100ms + Fade 420ms = 520ms；smoothstep 强度，峰值额外亮度 `min(450, floor(intensity*45/100))`，结果上限 1500，原亮度≤0 或≥上限不改；建筑动画共用进度；隐形/显隐过渡、力场护盾、铁幕抑制；只改本次绘制局部亮度不写永久光照缓存 | 设计完成，未实现。需要 C1、只读选中/抑制状态 C2、逐对象渲染亮度钩子 C5；当前没有对 SHP/VXL/Anim 绘制参数的回调 |
| 批量上车 `mars.ui.batch_boarding` | **新功能，非移植** | 原版框选己方单位后，在进入载具意图上长按超过阈值并拖屏幕矩形，释放时把单位自动分配给矩形内己方、可装载、有剩余空位的载具；默认 350ms 长按/8px 死区（草案）；`BalancedRoundRobin` 按稳定身份排序轮转、`FillFirst` 备选；右键/短按/死区取消零命令；只提交权威复制上车命令，不本地改乘客 | 交互/分配草案，未实现。需要 C1、C2、按住/拖动/释放输入 C6、载具容量与逐对可接纳查询 C7、权威复制上车命令 C8；触发入口/范围命中/类别映射仍待评审，D21 仅 GrantCredits 窄 MVP 不足以支撑 |

### 28.3 共同硬前置：功能级 INI（C1）

H1 要求每个功能有独立 INI 节与完整键表；三项 Mars 功能都需读取如 `[Mars.UI.UnitFilterBar]` / `[Mars.UI.SelectionHighlight]` / `[Mars.UI.BatchBoarding]` 的**全局功能设置**。当前 `[OreoTypeExtension]`/`[OreoIni]` 经 `IniValue` 只按类别+类型哈希读某类型最终 INI 的键，属于类型级配置；公开面没有任意功能节读取器。评审需决定扩展层提供何种官方配置通道（只读最终合并来源、节/键白名单或自有扩展配置、类型/范围/枚举校验辅助、场景 epoch/重载语义）；在此之前三项都只能停留在契约草案，不能用硬编码默认值上线或让 Mars 自行扫描磁盘 INI。

### 28.4 其余能力缺口 C2–C8（供 SDK/引擎拆分排期）

| 需求 | 涉及功能 | 缺失的公开能力 | 边界要求 |
|---|---|---|---|
| C2 本地选中/对象只读查询 | 三项 | 枚举当前本地选中集合的稳定对象句柄/引用、类别、所有者、存活/在图上/非 Limbo；按类型取 ID、最终 rules/ART 元数据；只读隐形/显隐过渡、力场护盾、铁幕状态；稳定顺序 | 不读 YR 内存偏移/私有世界字段；本地呈现状态，不要求写权威模拟 |
| C3 本地选中过滤 | 单位选择栏 | 对当前本地选中做“保留命中分组己方对象、取消其他己方对象选中，非己方不动”的引擎操作 | 仅本地选中，不向网络广播、不改权威 sim/哈希；AOT/CoreCLR 一致 |
| C4 cameo/边框图像绘制 | 单位选择栏（批量上车的预览矩形可复用现有 solid 覆盖层） | 在本地扩展 UI 中绘制游戏 cameo PCX/SHP/调色板/占位与九宫格切片边框/选中黄框，或宿主提供等价图像/纹理节点 | 数据来自最终规则/ART/真实素材；缺失可回退不崩；仍 `LocalPresentationOnly` |
| C5 逐对象绘制亮度钩子 | SelectionHighlight | 在共享 SHP、载具 VXL、公共 Voxel、建筑附属 Anim 绘制处，允许扩展基于只读状态调整本次局部亮度并请求本体/动画重绘清残影 | 不写永久光照缓存、不改 sim；Oreo 渲染 intensity 标度需文档化归一化 |
| C6 按住/拖动/释放/取消输入 | 批量上车 | 指针按下、按住计时、移动、释放、右键/失活取消的坐标事件；能与原版“进入载具”意图协同且短按不被吞/延迟；本地范围预览 | 输入识别仅本地；不能阻断原版短按，不把按压计时当权威同步输入 |
| C7 载具/乘客能力查询 | 批量上车 | 只读对象属性和类型/规则：是否载具类别、最大乘客数、已占/剩余容量、逐对可接纳性（类别限制、已占槽） | 权威值只读，不由 UI 预测改写；类别映射按引擎枚举文档化 |
| C8 权威复制的上车命令/批次 | 批量上车 | 经已复制玩家命令或通用扩展命令提交确定排序的“单位→载具”分配；有界、去重、顺序/拒绝回执、replay/save 语义、CoreCLR 转发 | UI 不得本地改乘客；单机/真实双端权威结果一致；当前 D21 仅实验 GrantCredits NativeAOT 窄切片，不足 |

### 28.5 评审建议与边界

1. 将 C1 视为 Mars 所有功能的硬前置；先做功能级 INI API 与最小实现概念验证（无节/缺键默认、非法值确定性拒绝、换图重载），否则 H1 只是文档约定。
2. 将 C2–C5 与 C6–C8 分开排期：两项复刻主要卡在**只读 UI/选中状态 + 绘制能力**（C2–C5）；批量上车是玩法新功能，必须等**手势输入 + 权威复制命令**（C6–C8），不能拿 UI 本地效果冒充交付。
3. Mars 侧禁止权宜方案：不读 YR 指针偏移/引擎私有字段、不硬编码绕过 INI、不在 UI 直接 Deselect/改乘客/写 sim、不把未实现组件写进 manifest 或说明书宣称可用。每项实现落地时须按 AGENTS.md 同变更更新代码、INI、manifest 与独立说明书并补证据。
4. 本节是首个真实消费者的能力需求反馈，属于 SDK/引擎能力与发布评审输入；不与 §27 的 NuGet/开源决定捆绑，也不改变 §24–§26 的 D21 窄 MVP 状态。相关仓库文档为外部 `I:\Oreo.Extensions.Mars` 的 README、AGENTS.md、docs/features/*、docs/ini/mars.example.ini、docs/sdk-capabilities.md；未修改 SDK/引擎源码。

**一句话：Mars 已按 Renders/UI 分模块并把 INI+说明书设为硬门禁；首批三项 UI 功能完成行为/配置/验收设计但均为未实现，首个消费者据此向 SDK 评审反馈 C1–C8 能力缺口，下一步应先把功能级 INI 与所需 UI/渲染只读能力纳入扩展层迭代，再决定三项功能的接线顺序。**

### 28.6 进展更新（2026-12-23 00:46）：纯规则内核已实现并独立检查通过；功能仍未接线

- **已落地（Mars `I:\Oreo.Extensions.Mars\UI\Core`）**：
  - `SelectionHighlightCore.cs`：`SelectionHighlightSettings` 默认值/范围校验；`ComputeStrength` 实现默认 100/420ms smoothstep 曲线；`Brighten`/`Evaluate` 实现百分比与额外上限、MaxIntensity 封顶、暗/超亮不改；`IsSuppressed`/`EvaluateForObject` 实现隐形/显隐过渡、力场护盾、铁幕三类抑制开关。
  - `UnitFilterBarCore.cs`：`UnitFilterBarSettings` 范围校验（含 `Columns*Rows<=9`）；网格/面板布局公式；按己方/GroupAs/隐藏标记/选中首次出现顺序分组并保留同组代表；点击时给出应本地 Deselect 的己方句柄集合（非己方、非 Techno、类型缺失等规则）。
  - `BatchBoardingCore.cs`：`BatchBoardingSettings` 范围/策略校验；稳定身份排序后的 `BalancedRoundRobin` / `FillFirst` 分配、逐对 `CanBoard` 拒绝跳过、容量耗尽未分配、禁用/非法参数拒绝；不触碰输入/容量查询/权威命令。
- **独立检查证据**：新增 `tests/UI.CoreChecks/`（无第三方包，显式只 `Compile Include="../../UI/Core/*.cs"`，不引用 SDK 包）。2026-12-23 执行 `dotnet run --project I:\Oreo.Extensions.Mars\tests\UI.CoreChecks\UI.CoreChecks.csproj -c Release --nologo` → **23 passed, 0 failed，exit code 0**。覆盖高亮 7 组（默认/越界拒绝/曲线/叠加/样本/抑制/自定义封顶）、选择栏 6 组（默认范围/非法/默认布局/自定义布局/分组/点击过滤）、批量上车 10 组（默认/非法/两种策略文档示例/乱序不变/不可接纳跳过/容量耗尽/空输入/设置重载与禁用/非法参数抛错）。首次运行发现测试里“无边框总高度仍用 111”的期望错误，已修为 103 后复跑全过。
- **文档同步**：Mars `AGENTS.md`、`README.md`、`docs/features/README.md`、三份独立说明书、`docs/sdk-capabilities.md` 均已改为“纯规则内核已实现并检查；SDK/INI/渲染/输入/权威命令未接线，游戏内不可用、未验证”；manifest `components` 仍为空。§28.2 表中“设计完成，未实现”的状态由本小节更新为“纯规则内核已实现，引擎功能未接线”。
- **仍未完成/未声称**：三项功能没有 `[OreoExtension]` 组件、没有 INI 运行时读取、没有 cameo/九宫格绘制、没有渲染亮度钩子/选中跟踪/重绘、没有按住拖动输入/真实容量查询/权威复制上车命令，也没有任何引擎/真实客户端/双后端证据。C1–C8 能力缺口结论与 §28.5 下一步不变；Mars 新仓库仍为未提交工作树。

**一句话（最新）：Mars 三项首批 UI 功能的确定性纯规则内核已实现并由 23 项独立检查验证，但全部仍停留在“未接线、不可用”；下一步继续以功能级 INI（C1）及对应宿主/渲染/输入能力为前置，不把纯内核通过当作功能验收。**

### 28.7 进展更新（2026-12-23 00:50，Round2）：选中跟踪与手势状态机加入纯内核；40 项独立检查通过

- **新增纯状态机（Mars `UI/Core`）**：
  - `SelectionHighlightTracker.cs`：以稳定身份 `HighlightObjectKey(Handle, UniqueId)` 映射参考“地址+UniqueID”核对（同槽换对象不误清理）；`Advance(now, selectedUsable, liveUsable)` 逐对象推进脉冲并报告 `Strength/Changed/IsNew/Finished` 重绘意图；离开选中的记录移除，仅对仍以同身份存活且上一强度>0 的旧对象返回 `RestoreRedraws` 意图；已完成（强度0）取消选中不请求清理；支持 `Reset`、独立多对象与 uint 毫秒回绕。不访问引擎、不选择渲染标度、不执行绘制/重绘，类别开关与隐形/护盾/铁幕抑制仍由适配层结合 Core 处理。
  - `BatchBoardingGesture.cs`：纯本地指针状态机 `Idle/Pressing/Ready/Dragging`；按下计时、本地毫秒（含回绕差分）、长按阈值前释放返回 `Vanilla` 不消费原版输入、恰好达到阈值但位移≤死区释放 `Cancel`、长按且欧氏位移>死区进入 `Dragging` 输出归一化屏幕矩形（反向拖动也归一）、拖回死区内退出预览并 `Cancel`、有效拖框释放 `Commit`、右键按 `CancelOnRightClick` 中止或保持、外部 `Cancel()` 无条件中止并清预览、`Enabled=false` 完全忽略。它只输出意图与本地预览矩形，不读取真实引擎输入、不绘制、不查载具容量、不提交命令。
- **独立检查扩面**：同一无 SDK 依赖检查程序 `tests/UI.CoreChecks`（通配链接 `UI/Core/*.cs`、不引用 NuGet 包）扩展后执行 `dotnet run --project I:\Oreo.Extensions.Mars\tests\UI.CoreChecks\UI.CoreChecks.csproj -c Release --nologo` → **40 passed, 0 failed，exit code 0**（此前 23 项 + tracker 7 组 + gesture 10 组）。tracker 覆盖：非法配置拒绝、脉冲上升/峰值/完成/完成后续帧、峰值取消选中只清理同身份、完成基线取消不清理、销毁/同槽复用不误清理且新对象重头开始、多对象独立/Reset、时钟回绕/重复与空输入拒绝。gesture 覆盖：非法配置/禁用、短按 `Vanilla`、阈值精确边界、阈值前先移动到阈值后生效、长按后反向拖框、死区等于边界取消/超过生效、死区0与拖回取消、右键两策略、外部 Cancel/空闲忽略、自定义阈值与预览关闭仍可 Commit。第一轮曾发现测试期望把无边框高度算错并修正后 rerun；本轮一次通过。
- **文档同步**：Mars `AGENTS.md`/`README.md`/features 索引/两份对应说明书/`docs/sdk-capabilities.md` 更新为“纯公式+跟踪状态机 / 分配内核+本地手势状态机已实现并检查；SDK/INI/引擎输入/渲染/实际重绘/权威命令未接线，不可用”。§28.6 中“没有选中跟踪/重绘”的表述更新为：**纯 tracker 已存在，但没有真实引擎选中馈入/渲染钩子/实际重绘**；仍无组件、无 INI 运行时读取、无 cameo 绘制、无引擎输入/容量查询/复制命令、无任何引擎或双后端证据；manifest 组件仍为空。
- **SDK 现状复核**：本轮开始重新检查 main HEAD（已推进到 `229cc3b`/Oreo `e39c0d9` 的 D21 CoreCLR 转发与线测），SDK 公开面未新增全局功能 INI、选中枚举/过滤、cameo 绘制、亮度假钩子或通用上车命令；C1–C8 缺口与排期建议不变。没有修改 SDK/引擎源码；Mars 新仓库仍未提交。

**一句话（最新）：Mars 的纯规则与本地状态机已扩到 40 项检查全过（高亮 tracker、选择栏、分配内核、长按拖框 gesture），但宿主能力仍未接线、功能不可用；下一步应推动 C1 功能级 INI 与 C2–C8 的 SDK/引擎设计落地，或继续补充可纯验证的适配接口，不能把独立检查当成功能验收。**

### 28.8 进展更新（2026-12-23 00:53，Round3）：严格 INI 契约加载器落地；50 项独立检查通过；C1 仍需官方宿主源

- **新增（Mars `UI/Config`）**：
  - `MarsIni.cs`：`IMarsIniSource.TryGetValue(section,key,out raw)` 只读最终配置键源契约，**要求区分缺键(false)与存在但为空串(true, raw="")**；`MarsIniDocument.Parse` 是仓库模板/工具用纯文本实现（整行 `;`/`#` 注释、节与键 ASCII 不区分大小写、重复键后写覆盖、未知键仅存储、坏行带行号抛 `MarsIniParseException`），明确不是引擎最终合并 INI 来源；`MarsConfigException` 携带 Section/Key/RawValue/Reason 与可定位消息；标量助手严格解析布尔（`true/false`、`yes/no`、`1/0`，ASCII 不区分大小写，与 SDK `ReadBoolean` 约定一致）、invariant Int32 范围、枚举 token、RGB 3 通道/RGBA 4 通道字节。
  - `UiSettingsLoader.cs`：`LoadUnitFilterBar` / `LoadSelectionHighlight` / `LoadBatchBoarding` 逐键读取 H1 三节全部键并填成 `UI/Core` 已验证设置对象；缺节/缺键/空标量取代码集中默认；字符串键存在但为空保留显式空语义（`FrameAsset=` 禁边框、`MissingCameoAsset=` 跳过 Mars 占位）；未知键忽略；非法标量/范围/枚举/颜色抛 `MarsConfigException`，跨键约束（`Columns*Rows<=9`、`PeakExtraIntensity<=MaxIntensity`）拒绝；调用方将按说明书记录并禁用功能。
- **独立检查**：无 SDK 依赖的 `tests/UI.CoreChecks`（wildcard 链接 `UI/Core/*.cs` 与 `UI/Config/*.cs`，无 NuGet 包；模板作为内容复制到输出）执行 `dotnet run --project I:\Oreo.Extensions.Mars\tests\UI.CoreChecks\UI.CoreChecks.csproj -c Release --nologo` → **50 passed, 0 failed，exit code 0**（原 40 + 配置 10 组）。配置组覆盖：仓库 `docs/ini/mars.example.ini` 解析后三节逐字段等于代码默认；空文档/缺节缺键默认；三节每一个键用非默认值覆盖并映射到期望设置；布尔别名与节/键大小写；显式空串与缺键不同；未知键忽略/重复键 last-wins（仅纯文档解析器）；26 个非法值样例的节/键/原值/原因定位；纯解析器坏行行号与自定义 `IMarsIniSource`。
- **含义与边界**：H1 的“INI 契约→严格类型/范围校验→集中默认”现已有可执行实现与证据，文档键表与加载器同步；但**仍没有 Oreo 宿主提供的功能级最终 INI 通道/引擎源适配器**，`MarsIniDocument` 只读仓库模板而非结算后的游戏规则/地图覆盖，因此运行时不会读取这些设置，也没有组件注册/manifest 登记/引擎行为验证。C1 评审新增明确要求：正式源必须能给“键缺失”与“键存在但为空”不同结果，否则 `FrameAsset=` 等显式空语义无法区分；若最终 API 只返回空串合并值，需在 C1 契约中改设计并同步 Mars 文档，不得悄悄改变语义。
- **文档同步**：Mars `AGENTS.md`/README/features 索引/`docs/sdk-capabilities.md`/三份说明书均更新为“纯规则/状态机/严格 INI 加载器已实现并检查；官方功能级 INI 宿主通道与引擎接线尚未，运行时不会读取设置，功能不可用”；manifest 组件仍为空。没有修改 SDK/引擎源码；Mars 仓库仍为未提交工作树。§28.7 的 40 项为历史轮次快照，最新为 50 项。

**一句话（最新）：Mars 已把三节 INI 契约落成严格可执行加载器并扩到 50 项独立检查全过，但正式引擎级功能配置源（C1）、组件、渲染/输入/权威命令仍未接线；下一步优先推动 SDK 提供 C1 并按其真实返回语义适配，同时继续守住“未接线不可称功能完成”。**
### 28.9 进展更新（2026-12-23 00:57，Round4）：批量上车会话、选择栏 presenter 与 INI 驱动契约场景；64 项独立检查通过

- **新增纯状态模型（Mars UI/Core）**：
  - `BatchBoardingSession.cs`（并给 `BatchBoardingGesture` 增加不影响预览开关的 `DragRect`）：包装手势状态机，调用方每事件传当前己方候选单位句柄；首次达到长按阈值进入 `Ready`/`Dragging` 的同一事件冻结当时传入的句柄（升序、只读、重复/空引用拒绝），此后拖拽中选中变化忽略；有效拖框释放输出 `BoardingCommitIntent(ScreenRect, FrozenUnitHandles)`，范围为最终释放坐标归一化矩形（`ShowRangePreview=false` 仍保留提交范围）；`Vanilla`/拖回死区/右键取消/外部 Cancel 不产出意图并清空冻结；`CancelOnRightClick=false` 右键保持冻结并可后续提交。它只产生本地意图，不读引擎输入/选中、不查载具容量、不调用 Planner、不提交命令。
  - `UnitFilterBarPresenter.cs`：复刻参考 `RebuildButtons` 判断——仅排序后的分组键集合变化才返回 true 并以新扫描顺序/代表重建；集合相同返回 false 并保留旧展示顺序/每格首见类型代表（即使新扫描首现顺序/代表类型不同）；支持容量截断、禁用为空、`Reset` 后同选中重新重建；不加载资源/不绘制/不选中修改。
- **验证**：同一无 SDK 依赖检查程序执行 `dotnet run --project I:\Oreo.Extensions.Mars\tests\UI.CoreChecks\UI.CoreChecks.csproj -c Release --nologo` → **64 passed, 0 failed，exit code 0**（前 50 + session 7 + presenter 4 + INI 驱动纯契约场景 3）。新增覆盖：阈值事件冻结/之后选择变化忽略/释放意图含最终矩形与冻结句柄；短按与原版/无拖动取消零意图；单次释放事件跨阈值+拖动；拖回死区清空；右键两策略保留阈值时冻结；外部取消/禁用/预览关闭仍带范围；非法/重复/空输入拒绝。Presenter 覆盖首建、同排序键不重建保留旧顺序代表、增/删/换键重建、容量截断、Reset/禁用。契约场景用自定义 INI：SelectionHighlight 50/50ms 全百分比/额外100/上限2000 → 加载设置 → tracker/Core 曲线与亮度；UnitFilterBar 2×1 64×50 间距3 边框4 偏移/颜色 → 布局/容量/presenter/过滤；BatchBoarding 500ms 死区0 FillFirst 预览关 → 会话冻结6单位并输出范围80×0 → Planner 给出 FillFirst 映射。本轮编译先发现 `BatchBoardingSession` 缺 `using System.Linq` 已修；随后测试一次期望写错（右键用例选择在达阈值事件已变 `[7]`，应冻结阈值时而非按下时的 `[2,4]`），修正期望后全过，内核语义与说明书“达到阈值时冻结”一致。
- **边界**：这是 INI→设置→纯内核/内存契约组合的证据，不是游戏内从引擎最终 INI 读取设置或功能可用证据。C1 官方配置源、组件注册、C2–C8 引擎选中/渲染/输入/容量/权威提交仍未接线；manifest 组件为空；无 SDK/引擎改动，Mars 仍未提交工作树。Mars `AGENTS.md`/README/features 索引/三份说明书/`docs/sdk-capabilities.md` 已同步 64 项与新增状态模型；§28.8 的 50 项为历史快照。

**一句话（最新）：Mars 纯规则/状态机/严格配置层现由 64 项独立检查覆盖（含 INI 驱动契约组合），批量上车到“带范围+冻结单位的提交意图”、选择栏到“仅键集合变化才重建”的本地模型均已落地；但官方宿主能力仍未接线、功能不可用，下一步需推动 SDK/引擎实现 C1–C8 或至少先落地 C1 及只读选中/渲染接口后再做真实适配。**
### 28.10 进展更新（2026-12-23 01:00，Round5）：单位选择栏 cameo 来源解析器落地；71 项独立检查通过

- **新增（Mars `UI/Core/UnitCameoResolver.cs`）**：将参考 `UnitFilterButton` 中尚未落代码的 cameo 选择优先级做成纯决策器。`ResolveArtSection`：类型 ID 非空时最终 rules `Image=` 去空白优先、缺省/空白回退 ID；ID 缺失返回空并跳过 art 来源。`NormalizeShpName`：无 `.shp` 后缀时追加、已有后缀保留（ASCII 不区分大小写）。`Resolve(metadata, missingCameoAsset, canLoad)`：art `CameoPCX` PCX → art `Cameo` SHP → 引擎 `CameoFile` SHP → Mars `MissingCameoAsset` PCX → 引擎默认 missing cameo SHP → `BlackFill`；每级先 `canLoad(kind,file)` 探测，失败/空白/无资源名才下一级，占位为空跳过 Mars 占位，默认/黑底无文件名。不读取文件/引擎资源、不加载/绘制/缓存；真实素材探测、加载缓存与绘制仍属 C2/C4 适配层。
- **验证**：无 SDK 依赖检查程序执行 `dotnet run --project I:\Oreo.Extensions.Mars\tests\UI.CoreChecks\UI.CoreChecks.csproj -c Release --nologo` → **71 passed, 0 failed，exit code 0**（前 64 + cameo 7 组）。cameo 组覆盖：ART 节 ID/Image/空白/空 TypeId 与 SHP 后缀归一/空参数拒绝；全可用只探测 CameoPCX 一次；PCX 失败回退 art Cameo SHP（含已有 .SHP）；art 两来源失败回退引擎 CameoFile 且按探测顺序调用；引擎文件失败回退 Mars 占位 PCX；占位失败/为空回退引擎默认 SHP；全部失败且无引擎默认返回黑底并验证四级探测顺序、空 TypeId 只试引擎/后续来源。一次通过，无代码修正。
- **边界与同步**：Mars `AGENTS.md`/README/features 索引/`docs/sdk-capabilities.md`/单位选择栏说明书已同步 71 项、resolver 已实现与“不探测/加载/绘制真实素材、无像素证据”；高亮与批量上车文档未变。仍无组件/官方功能级 INI 源/实际 ART 素材查询/PCX/SHP 探测绘制/选中操作/引擎接线，manifest 组件为空；无 SDK/引擎源码改动，Mars 工作树仍未提交。§28.9 的 64 项为历史快照。
- **SDK 现状复核**：本轮再次检索 SDK 公开文本无新增选中/cameo/亮度/全局 INI/手势/boarding API；主线 D21 的既有能力不等价于这些需求，C1–C8 缺口与优先建议不变。

**一句话（最新）：Mars 纯逻辑与配置层现由 71 项独立检查覆盖，选择栏 cameo 决策链已完整落成但仍无真实素材探测/绘制，三项功能依然未接宿主、不可用；下一步仍应推动 SDK/引擎实现 C1–C8（优先 C1 功能级 INI 与 C2–C5 只读选中/渲染素材能力）后再做真实适配与验收。**
### 28.11 Round6 收口（2026-12-23 01:01）：Mars 首提交 `63399d8`；真实功能接线被 SDK/引擎能力阻塞

- **本地仓库状态**：`I:\Oreo.Extensions.Mars` 已在 `main` 上提交初始快照 `63399d8`（33 files，+3848；无远程推送）。提交后从干净工作树复跑无 SDK 依赖检查 `dotnet run --project I:\Oreo.Extensions.Mars\tests\UI.CoreChecks\UI.CoreChecks.csproj -c Release --nologo` → **71 passed, 0 failed，exit code 0**。提交包含 Renders/UI 模块、AGENTS.md H1/H2、两份 manifest（组件为空）、INI 草案、三份独立说明书、能力需求、UI 纯内核/状态机与 INI 严格加载器、独立检查程序；不含 bin/obj、不含 bridge DLL、不含 SDK 包引用实现。
- **已完成且可复核**：纯逻辑与配置层覆盖三项 UI 功能的确定性行为（选择栏布局/分组/过滤目标/presenter/cameo 来源优先级；高亮公式/抑制/tracker/重绘意图；批量上车手势/阈值冻结会话/两种分配策略）；已实现从 INI 文本到设置对象的严格加载校验，以及 3 组 INI→内核的纯内存契约场景。
- **阻塞目标完成的具体条件（非难度/非时间）**：实际可用功能与引擎验证不能在 Mars 仓单独达成，需扩展层/引擎先提供公开能力：C1 官方功能级最终 INI 源（含缺键与显式空的区分）；C2 本地选中/对象只读快照与最终 rules/ART/类型字段；C3 本地选中过滤操作；C4 PCX/SHP 存在性探测、加载缓存、cameo/九宫格边框/颜色绘制；C5 SHP/VXL/Anim 逐对象绘制亮度钩子与重绘请求；C6 引擎按住/移动/释放/取消输入路由；C7 载具类别/容量/逐对可接纳只读查询；C8 权威复制的上车命令/批次与拒绝语义。另需 SDK 按 §27 发布实际 NuGet 包（或等价官方源），Mars 才能 restore/构建/发布 pack 并由引擎加载。当前 SDK 公开面经多轮复核没有这些能力，且 Oreo/SDK 源码不在 Mars 独立仓范围内，不应以读私有内存、本地 Mock 提交或空壳组件冒充完成。
- **解除阻塞后的最短路径**：SDK/引擎先落地 C1 + C2–C5（可先只读）→ Mars 在 `UI` 模块新增 [OreoExtension] 组件与真实宿主适配器（使用已实现的设置加载器/内核）→ 更新 manifest 登记组件并按 H1/H2 同步说明书状态 → NativeAOT/CoreCLR 包构建及引擎/真实客户端探针/像素/输入证据；批量上车须等 C6–C8 后单独接线与单机/双端权威验证。目标保持未完成，不以纯内核/契约检查替代功能验收。

**一句话（最新）：Mars 独立库的纯内核、状态机、严格 INI 配置层与文档已提交为 `63399d8` 且 71 项独立检查全过；真正实现并验证三项引擎功能被缺失的 C1–C8 扩展层公开能力与未发布 NuGet 包阻塞，待宿主能力落地后继续适配接线。**
### 28.12 评审口径修订（2026-12-23 01:24，用户复核）：缺的是通用对象/渲染/输入绑定，不是按功能造 API；绑定层可“声明一次、生成胶水、手写语义后端”

- **修订来源与结论**：用户质疑把上车成员/容量、类型/ART 文件信息、九宫格等说成功能专用 API 是否合理。核对源码后确认：**用户的大方向正确**。需要的是通用对象/类型模型、通用选择模型、通用本地图像绘制原语、通用世界绘制参数钩子、通用指针手势输入与通用复制玩家命令通道；不应为 `UnitFilterBar`/`SelectionHighlight`/`BatchBoarding` 各造专用引擎 API。§28.4 中 C4/C6/C7/C8 的旧名称与措辞由本节修订（编号沿用便于跟踪）：C4 → 通用本地 UI 素材访问与图像绘制原语；C6 → 通用指针手势输入路由；C7 → 通用对象/类型只读属性与关系；C8 → 通用玩家命令通道（扩展 UI 可发起且权威复制）。C1/C2/C3/C5 亦均是通用能力，非功能专用接口。
- **核对到的引擎内部通用基础（现状事实；不表示 C# 已能调用）**：
  - **货舱/载客关系已有**：`Oreo/src/sim/passenger.rs` 的 `PassengerCargo` 保存乘客稳定 ID 列表、已载人数、每位乘客尺寸、容量/剩余；`rules/object_type.rs` 的 `ObjectType` 有 `passengers`（载客上限）与 `size_limit`；`can_enter_transport`/`board_passenger` 是通用判定/执行函数。引擎扩展模块属性层 `sim/ext_modules/props.rs` 已列通用类型属性 `Passengers`、`SizeLimit`；`sim/ext_modules/actions.rs` 已有原子动作 `AddPassenger`(1019) 调用上述通用函数。**注意**：后者是扩展模块动作，不能未经权限/网络复制语义当成 UI 可用的权威玩家命令。
  - **类型/ART 元数据已有**：`rules/art_data.rs` 从最终 rules/ART 读 `Image=`、`Cameo=`、`AltCameo=`、`CameoPCX=` 等；类型/ART 对象承担元数据。C# 侧只暴露不透明 `TypeReference` 与 `TypeNameHash`，是类型对象绑定缺口，不是引擎缺数据。
  - **选择/呈现基础已有**：引擎输入/呈现层有选中状态与选择分发（如 `app/input/dispatch/selection.rs` 等），世界呈现管线内部绘制 SHP/VXL/Anim；但 C# Host 面未暴露选中集合/过滤/逐对象绘制参数。
- **当前 C# SDK 真实绑定窄**：`TypedApi.Techno` 只是 subject 句柄 + Host `Get` 白名单代理（Health/Strength/Category/X/Y/Z/Cloaked/Target/TypeReference/TypeNameHash/Owner/Mission/Rank/Ammo 等）；`OreoProperty`/`OreoAction`/Host 回调固定，没有货舱乘客名单/容量/可接纳关系、字符串类型 ID/ART 字段、选择枚举/过滤、通用图像绘制、亮度钩子或通用玩家命令。现有真实 C# 覆盖层 `UiNode`/`UiBridge`/`ExtUiHost` 仅本地实心主题+BitFont 字形、Hover/Click/FocusChanged 节点事件；协议中的 Image/External 形状不等于实际可用任意纹理绘制。**问题定性：C# 桥接层通用绑定不完整，不是每个功能需要发明新引擎机制。**
- **职责分界（明确归 Mars，不向 SDK 索要专用功能）**：
  - **九宫格**：游戏没有九宫格 UI 功能；切片/边条延展/四角/中心留空/边框宽度/颜色与合成全部由 Mars 实现。SDK/引擎只需通用游戏素材探测/加载访问与本地图片/纹理绘制原语（单位选择栏已有 `UnitCameoResolver` 纯来源决策与布局；真实九宫格像素合成仍未实现，属于 Mars 后续，不在 SDK 需求内）。
  - **Cameo 优先级/分组/布局/点击过滤目标**、**高亮曲线/抑制/tracker/重绘意图**、**长按拖框/阈值冻结/分配策略**均归 Mars（纯实现已提交 `63399d8`；文档口径修订提交 `62e326a`）。
  - **通用绑定归 SDK/引擎**：数据用通用对象/类型属性与关系暴露；玩家进车复用引擎既有玩家命令/任务通道的通用 UI 发起与复制绑定，不造“批量上车协议”；C8 验收看通用命令通道能力，Mars 只提交分配建议。渲染亮度是通用世界对象绘制参数钩子；长按拖动是通用原始指针手势事件；货舱成员/容量是通用对象模型只读属性/关系，不是给 BatchBoarding 的专查 API。
- **绑定层可自动生成性评审（架构建议，不是已落地实现）**：
  - **现状**：`tools/abi_gen` 已由单一 `specs/api/oreo-ext-api-v0.json` 生成 `Oreo.Extensions.Sdk.Raw/Raw/Abi.g.cs`（ID/常量/wire struct/布局检查）；但 `TypedApi.cs` 的 Techno/House 门面与引擎 Host Get/Action 分发仍手写，导致“引擎有 `Passengers`、C# SDK 没有暴露”的漂移。
  - **可机械生成**：属性/动作 ID、枚举、结果码、handle/ref 类型、C ABI DTO/wire struct/offset-size 断言、C# 强类型对象代理（如 Techno/TechnoType/PassengerRoster）与只读访问器、普通字段 getter 的 Rust 分发胶水、编解码/布局测试与文档键表。单一来源可为统一对象模型 schema 或 Rust 导出描述/derive 宏。
  - **必须显式声明并手写语义后端**：货舱成员/余量计算与乘客尺寸限制、`CanEnter` 复杂规则/联盟/地形/类别、玩家命令的权限/权威排序/复制/去重/回执、选中过滤、世界绘制 tint 钩子与重绘调度、原始指针手势路由、真实资源探测加载缓存/纹理上传/绘制。生成器只生成强类型包装/签名；后端调用已有正确引擎语义函数并标明只读/写/命令/钩子权限等级。不能对全部 Rust `pub` 字段/函数自动反射暴露，也不能从结构字段猜关系语义。
  - **建议路径**：以统一导出 schema 为单一来源，一次声明生成 Rust 胶水 + ABI + C# 代理 + 测试；先做低风险只读数据绑定（类型 ID/最终 rules/ART 字段、乘客货舱名单/容量/SizeLimit），再手写并生成包装 `CanEnter` 关系、通用复制玩家命令、渲染钩子与指针手势后端。NativeAOT/CoreCLR 共用同一对象模型，不另起 C# 反射/读私有内存路径。
- **状态与后续**：Mars `README.md`、`docs/sdk-capabilities.md`、单位选择栏与批量上车说明书的 C4/C6/C7/C8 口径已按本节修订并提交 `62e326a`（工作树干净；纯检查仍 71 项通过，未改代码）。目标仍为**阻塞未完成**：这不解除宿主实现/发包阻塞，而是把解除阻塞的准确要求从“按功能请求专用 API”更正为“扩展层补齐通用对象/类型/选择/图像/输入/渲染/命令绑定，并按单一模型生成可生成部分”。建议 SDK 下一轮评审优先确定统一对象模型/导出 schema 与只读数据绑定切片，再排 C1 官方配置源、C4/C5 通用绘制与 C6–C8 通用交互/命令。

**一句话（最新）：评审口径已修订——Mars 首批功能暴露的是 C# 通用绑定缺口；九宫格/Cameo 选择/高亮曲线/批量分配都是 Mars 自己的组合逻辑，SDK 应通过声明式统一模型生成 Rust 胶水、ABI 与 C# 强类型代理，仅手写关系语义、权限、渲染/输入钩子等后端；功能仍未接线，阻塞状态不变。**
# Oreo C# 扩展层 — 阶段评审（2026-12-19；Round 46 基线与 Round 51 更新）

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

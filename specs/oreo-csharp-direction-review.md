# 外部复核：Oreo C# 原生扩展层方向（2026-12-16）

> 这不是另一轮验收结论，也不替代 `DEVIATIONS.md` / `NIGHTLY-ACCEPTANCE.md`。
> 目的：给正在实现本项目的会话在下一轮开始前看到的方向性复核意见。

## 结论

**主线方向正确，但当前处于“广度优先的可行性原型”阶段，继续扩面会走偏。**
主方向——引擎侧稳定 C ABI / Host、源生成 C# SDK、NativeAOT Pack 与独立 DLL、可选 CoreCLR bridge、DP 风格 Hook 与决策、manifest/存档/哈希——都符合既定目标。需要纠正的是工作优先级和几处会变成架构债的实现选择。

## 命名决策（待定）

> **2026-12-18 更新：** 用户已确认项目名就是 **Oreo**，现有 `Oreo*` 公共 API/生成标识正式保留，不做改名/迁移；以下待定建议作废，D17 已 `CLOSED`。

- 用户已明确：这个 C# 扩展层/组件框架的公共名称**不应叫 `OreoExtension` 之类**，后续要给这个项目单独取名；`Oreo*` 只能作为当前临时占位。
- 在名字确定前：**不要继续扩大公共 C# API 中的 Oreo 前缀**（新 attribute、namespace、包名、类型名尽量避免新增 `Oreo` 命名）；已经存在的 `Oreo*` 不急着在活跃迭代中零散改名，等名称确定后做一次受控的整体迁移。
- 命名确定后需要一次协调迁移：公共 attribute/namespace/包与模板、源码生成器中的名称、示例/文档、测试/脚本路径，以及引擎 C ABI 符号（`oreo_ext_*`）/manifest 字段是否跟项目名走或保留引擎前缀要单独决策。
- 选名建议避开 Oreo/VERA/DP/Phobos 等既有引擎或扩展项目名，保证属性名、namespace、NuGet 包名、CLI 名和 ABI 前缀之间能一致映射。

## 建议优先纠正

1. **停止新增 Hook / Action / UI / 分发包，先做真实垂直切片。**
   当前 23 个 Hook、19 个 Action、UI 原型、CoreCLR 分发都覆盖了，但：
   - 部分 Hook 时序仍是粗粒度原型（D7）；
   - FireWeapon / LaunchSuperWeapon / AttachAnim 只有 fake-host 覆盖（D2）；
   - `ProjectileFrame` / `Launch` payload 仍是原型形状（D8）；
   - 没有真实零售对局和存读档回归（D3）；
   - 完整测试仍有 11 个已知基线失败。
   应先选自有 mod 的核心玩法（伤害/护盾 + 弹体 + 对象更新 + 存读档）在一个真实 Oreo 场景里完整跑通、对比 DP 行为、测确定性和性能，再决定扩哪些 Hook。

2. **UI 原型方向明显偏离已确认产品决策。**
   `UiFramework.cs` / `UiSoftwareRenderer.cs` 是独立的节点树 + 软件 PPM 渲染；用户已确认要复用 Oreo 现有 `veraui.ini` / `[VeraUI]` 节点树、状态模板、GPU draw 管线和输入路由。
   建议冻结这套独立 UI 框架，标记为一次性可行性验证，不要在它上面继续投入；M3 时应把 C# UI 映射到 Oreo 现有布局/绘制命令/输入，而不是另建第二套 UI 栈。

3. **`WorldGuard` + Host 重入的 Rust 别名问题是最高优先级技术风险。**
   `src/sim/ext_native.rs` 的 `CURRENT_WORLD: Cell<*mut Simulation>` / `WorldGuard` 在外层仍持有 `&mut Simulation` 时，通过 raw pointer 进入 C# 回调，并允许 Host API Action 再进引擎；单线程测试通过不等于 Rust 借用模型下安全，存在未经证明的别名/UB 风险，也缺少嵌套深度与状态一致性约束。
   建议：
   - Host Action 优先进入延迟队列并在引擎安全点应用，回调中不直接修改世界；
   - 或将世界访问改为所有权清晰的 raw/Interior Mutability 模型，不能跨回调保留有效的 `&mut` 引用；
   - 增加线程归属断言、重入深度上限和嵌套 Action 压测。

4. **串行路径的全局开关成本过高。**
   `object_turn.rs:1903` 的 `native_extensions_active` 和 `techno_ai.rs:591/975` 的 `has_loaded_runtime()` 会在**任何** runtime 加载时关闭并行 LogicVector/纯飞行路径，即使组件只绑定 `FrameEnd`。
   原型阶段保守可以接受，但应改为组件/运行时声明自己的 Hook 绑定，引擎只对确实需要逐对象的 Hook 关闭对应并行路径；补无扩展 / 仅 FrameEnd / 绑定 TechnoUpdate 的性能基准。

5. **SDK 的 `GameObject` / 协程 / `OnRender` 是过早抽象。**
   `ComponentFramework.cs` 已有 Unity 风格的对象生命周期、协程和渲染回调，但用户要的是 DP 风格组件与核心决策 Hook；它还没有和引擎对象生命周期、存档、销毁、确定性调度对齐。建议降级为可选 helper 或移出核心，先把 `[OreoExtension]` + Hook 绑定 + 强类型上下文做好。

6. **Hook 语义先钉死实际会用的那几个。**
   `TechnoFireAt` 目前在 admission 后（不是 DP `OnFire` 入口）；`ObjectCreated` 在 reveal/put；`LogicUpdate/LateUpdate` 是边界近似。不要等 23 个 Hook 都“有调用点”后再让功能依赖粗糙语义；应按垂直切片优先精确化并补真实帧回归。

## 与官方 C# wasm SDK 的关系

`YuriPlanet/wasm-sdk` 已有基于 NetWasm 的官方 C# wasm SDK。它值得参考的是生命周期（`RulesModule`/`ClientModule`）、声明方式、schema→生成表、构建/导出流程；但它的 `ref DecideRecord`/手动 slot/bitmask 风格是低层 ABI + NetWasm 约束 + 测试示例的产物，**不应照搬进我们的原生 C# 公共 API**。我们应该对齐语义/生命周期/表生成，对外提供更自然的组件式 C# API，把 ABI 细节藏在生成的内部层。

## 一句话给下一轮

> 先停扩面，收紧一个真实垂直切片，修重入安全与并行门控，冻结独立 UI 原型；把“可行性验证”收敛成“经过真实对局验证的实现”。

## 补充审核：单位 / 超武 / 抛射体级细粒度 script 的规划缺口

需求明确：除了全局扩展，也需要 DP 那种挂在具体单位、超武实例、抛射体实例上的细粒度组件/脚本。

当前文档中**有方向性规划，但还不足以直接实现**：

1. 已有内容
   - 规范 §6.3 承认 Hook 绑定种类 `Global / Object / Type / Weapon、Warhead、ProjectileType / Cell`，并有 `hook_subscribe/unsubscribe` 与订阅表持久化的 ABI 提案；
   - §6.7 规划了 DP 模型：Techno/Anim/Bullet/House 的 `OnUpdate`/`OnLateUpdate`、`OnPut`/`OnRemove`、`SuperWeaponLaunch`、`Bullet` 的 `OnDetonate`，以及 `IObjectScriptable`/`ITechnoScriptable`/`IBulletScriptable`/`ISuperWeaponScriptable` 等 Scriptable 接口；
   - §6.7.6 与 M1 明确说 C# 组件层可在 SDK 侧复刻 DP 的 `GameObject`/组件树/协程/更新排序，引擎只需 per-category lifecycle/update 调用点；
   - schema 中 Techno/Anim/Bullet/Projectile 的 Hook 有 `object`/`type`/`projectile_type` 绑定字段，`SuperWeaponLaunch` 有 `global`/`house` 绑定。

2. 关键缺口
   - **没有定义真正的“实例级脚本（script instance）”模型**：当前 `[OreoExtension]` 是全局单例组件，状态通常由组件内部 `Dictionary<Handle, State>` 手动维护；§6.7 的 `GameObject`/`OreoComponent` 只是未接入引擎的 Unity 风格 helper。文档没有回答：脚本实例何时创建/销毁、如何附到具体对象、按类型自动附加还是显式 Attach、每个对象的组件实例状态如何存档/哈希、对象转换/所有权变化/移除时如何迁移。
   - **绑定（binding）不等于实例挂载**：schema 的 `object`/`techno_type` 只是 Hook 订阅过滤条件，不是“给这个单位挂一个脚本”；当前实现的 `[OreoHookBinding]` 也只过滤 Hook ID，且没有按对象/类型过滤的运行时订阅 API。Hook 仍会以 subject 形式广播给全局组件，由组件代码自己判断对象。
   - **超武级别只有 `SuperWeaponLaunch`（house 作用域）**：没有超武实例句柄、实例级持久状态、实例级 Update/生命周期、按 `SuperWeaponType`/具体超武绑定的订阅；如果“超武级别 script”指随某个超武实例存在、监听其 Launch/充能/拥有者变化，文档目前没有规划。
   - **抛射体/子弹级有 Hook，但没有脚本实例和生命周期**：`BulletUpdate/LateUpdate`、`BulletDetonate`、`ProjectileFrame`、`Launch` 可覆盖行为，但缺少“附着到一个 projectile 实例的 script”、实例状态、实例销毁/命中/失效清理、按 `projectile_type` 自动附加等模型。
   - **单位级 Hook 与全局组件混淆**：§6.7 的 per-object Hook 是给 SDK 实现 DP 组件系统的底层调用点，但文档没有把“全局扩展组件”和“对象实例脚本”分成两个明确 API 层；当前实现也只完成了前者。

3. 建议在规范中增补的模型
   - 明确三层：
     (a) 全局 `[OreoExtension]` 模块（Scenario/Frame/Logic、全局事件、类型级订阅）；
     (b) 类型级绑定（自动作用于某类 Techno/SuperWeaponType/ProjectileType 的脚本配置或模板）；
     (c) 实例级 `Scriptable`/组件实例（附到具体 handle，每个实例有独立状态与 Awake/Start/Update/LateUpdate/Destroy 生命周期）。
   - 定义实例创建/销毁规则：由类型绑定自动创建，或由 C# `Attach<T>(handle)` 显式创建；对象 Put/Remove、转换、所有权变化时的迁移/重建规则；脚本实例的确定性顺序、存档/哈希和异常隔离。
   - 定义作用域和句柄：Techno/Anim/Bullet（Projectile）已有稳定句柄；SuperWeapon 需要明确 `(house, superweapon index/type)` 实例身份和生命周期 API；Projectile 需要明确与 Bullet handle 的一致性、命中/销毁清理。
   - 在 API schema 中补 Hook 的 binding 类型与对象级订阅 API，并把“对象级绑定过滤”放到引擎内，避免每个全局组件手动过滤所有对象。
   - 先在一个垂直切片中验证：一个挂在具体 Techno 的脚本、一个挂在抛射体实例的脚本、一个超武实例脚本（至少 Launch + 实例状态/生命周期）；验证保存/读取、对象移除、转换和确定性顺序后再扩展。

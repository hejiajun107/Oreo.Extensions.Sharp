# D14 重入安全 RFC：Hook / Host API 与 `Simulation` 借用模型

> 状态：设计草案（P1 / D14）。本文档先定方案与验收标准，再按最小原型实施；在方案落地前冻结新增 Host Action/Set 属性/UI 回调及新包扩面。
> 背景与外部评审见 `specs/oreo-csharp-direction-review.md`；偏差账本见 `DEVIATIONS.md` D14（并新增 D19：Hook 1/2/3 世界上下文缺口）。

> **Round61 canonical errata（2026-12-20，历史注记）**：本文 §7 的 Round1–5 等维护记录中关于 `D19` 的“Hook 2/3 未接入/Phase 3 未做”是历史阶段记录；其中若被解读为“D19 = ENV/等上游/缺资产阻塞”均为旧口径，**已撤销**。Round57/61 查明真实资产是 `HEAD` 中 tracked 的真实 blob，仅被 sparse-checkout/skip-worktree 隐藏；Round57 已恢复并真实构建/启动 `vera20k.exe`，Round58–60 真实客户端（`-SPAWN -NOAUDIO`，180 帧）自动加载/执行多类 C# pack。**当前 canonical：D19 = PARTIAL；Hook 1/16/17 world 上下文已补齐并走 safe 框架；仍 OPEN 的只是 Hook 2 `ScenarioStart`/Hook 3 `ScenarioEnd` 的 schema/engine callsite/生命周期与确定性测试语义缺口（没有资产/环境阻塞）。** 另：D20 已由 Round42 的 1C 契约 CLOSED；D1/D12 = PARTIAL（Round60 Phase B1 headless 真实 Rust 类型完成，真实 app GPU/输入接线为 R61 进行中）；D3 PARTIAL；D4 WAIVED（Round60 全量 6544/11/605=7160 total）；D6 PARTIAL。canonical 见 [DEVIATIONS.md](<I:/vera/DEVIATIONS.md>) 顶部“⚠ 更正（Round 61）”块与 [ledger-correction-r61-2026-12-20.md](<I:/vera/docs/acceptance-history/ledger-correction-r61-2026-12-20.md>)；下文历史测试数字（6471 等）仅作当轮记录。

## 1. 问题陈述

当前实现：

- Hook 分发函数接收 `sim: &mut Simulation`，通过 `WorldGuard::enter` 把 `sim as *mut Simulation` 存入 thread-local `CURRENT_WORLD`，再调用 C# 回调；
- C# 的 `host_get`/`host_set`/`host_action`/`host_modify` 从 `CURRENT_WORLD` 重建 `&*Simulation` 或 `&mut Simulation`；
- 已经加入的 `WORLD_DEPTH`（≤32）、thread-local 隔离与拒绝路径测试（错误 7/2）只解决**栈溢出/跨线程误用**，**没有**解决 Rust 别名模型下的 UB 风险。

具体风险链：

1. 外层 `&mut Simulation`（调用方）→ Hook 参数 `&mut Simulation` → `WorldGuard` 保存 derived raw pointer `R` → 回调内 Host 回调从 `R` 创建 `&mut Simulation`；
2. 该 `&mut` 调用引擎方法（如 `uninit_with_context`、`commit_fire_visit`），引擎内部再次触发 Hook，形成嵌套 `&mut` 链；
3. 外层回调可能仍持有进入嵌套前的 `&mut` 或 raw pointer；嵌套结束后 `CURRENT_WORLD` 恢复为旧的 raw pointer，可能已被外层 `&mut` 的使用失效；
4. 除别名 UB 外，还存在**重入状态一致性风险**：在 Hook 内 `Remove/Kill/CreateObject/Convert/SetOwner` 可能改变正在被外层引擎遍历/引用的实体集合（长度、索引、UnInit 重入）。

外部评审建议：优先改为“延迟队列 + 安全点应用”或“所有权清晰的 raw / interior mutability 模型”，并补线程归属/深度/嵌套压测。当前仅有压测与拒绝路径，**不满足**“已消除别名 UB”的验收。

## 2. Hook 世界访问矩阵（现状）

| Hook | 名称 | WorldGuard | Hook 内 Host 读/写可用性 | 备注 |
|---|---|---|---|---|
| 1 | FrameEnd | 否 | `get/set/action/modify` 返回 2 | 无 world/rules 参数；C# 只能 frame/random/log |
| 2 | ScenarioStart | **未接入**（D19） | — | ext_native 无函数/无调用点，仅 ext_probe 合成 dispatch |
| 3 | ScenarioEnd | **未接入**（D19） | — | 同上 |
| 4 | ObjectCreated | 是 | 可读写/动作 | reveal 成功点 |
| 5 | ObjectDestroyed | 是 | 可读写/动作 | UnInit 开始 |
| 6/7 | TechnoUpdate/LateUpdate | 是 | 可读写/动作 | 每个 Techno visit |
| 8/9 | AnimUpdate/LateUpdate | 是 | 可读写/动作 | 每个 Anim visit |
| 10/11 | BulletUpdate/LateUpdate | 是 | 可读写/动作 | 每个 Bullet visit |
| 12 | HouseUpdate | 是 | 可读写/动作 | 每个 House |
| 13 | SuperWeaponLaunch | 是 | 可读写/动作 | 发射入口 |
| 14/15 | TechnoPut/TechnoRemove | 是 | 可读写/动作 | reveal/uninit |
| 16 | TechnoReceiveDamage | **否** | 返回 2 | 决策 Hook；调用方有 world/rules，但未传入 |
| 17 | TakeDamage | **否** | 返回 2 | 决策 Hook；同上 |
| 18 | TechnoFireAt | 是 | 可读写/动作 | admission 后入口 |
| 19 | BulletDetonate | 是 | 可读写/动作 | 引爆 |
| 20/21 | LogicUpdate/LateUpdate | 是 | 可读写/动作 | Triggers start / after Factories |
| 22 | ProjectileFrame | 是 | 可读写/动作 | 决策 Hook（可返回 handled） |
| 23 | Launch | 是 | 可读写/动作 | 决策 Hook（PathSpec） |

结论：即使只读访问也受 `CURRENT_WORLD` 限制；Hook 1/16/17 无法从 C# 读取世界，行为不一致（D19 新增：2/3 未接入；同时修正“1–23 全部有调用点”的旧表述）。

## 3. 候选方案

### 方案 A：读立即、写延迟队列 + 安全点应用（推荐首选）

核心约束：

- 回调期间 **绝不从 raw pointer 创建 `&mut Simulation`**；
- `host_get` 通过 `*const Simulation` 做只读访问（不创建 `&mut`）；
- `host_set`、`host_action`、`host_modify` **只入队**，返回“已接受/预留句柄/状态”，不立即修改世界；
- 回调返回后，Hook 包装函数使用自己持有的 `&mut Simulation` 在**安全点**排空队列（先释放/不再使用 raw 读指针）；
- 安全点应用期间触发的嵌套 Hook，其回调仍只读 + 入队；由嵌套包装函数在返回后排空自己的队列；递归深度保持上限；
- 每条命令按入队顺序应用，结果写回命令记录；若需要同步返回（如 Modify handle/CreateObject id），采用预留 id/延迟完成记录（见 §4）。

优点：不要求重构引擎所有字段为 interior mutability；`&mut Simulation` 只在引擎自己的调用栈内使用，借用关系可被 Rust 编译器验证。
代价：Host API 语义由同步写变为“读立即、写延迟”；需要定义 read-your-writes 策略或迁移 C#/探针。

### 方案 B：`&Simulation` + interior mutability / `UnsafeCell` 重构

- 把 `Simulation` 及其可变子系统改为 `UnsafeCell`/`RefCell` 或拆分 ownership，使 Hook 只拿到 `&Simulation`，所有内部写通过受控 mutation guard；
- 优点：保持同步写语义；缺点：改动面覆盖几乎全部 sim 模块，回归风险大，短期不现实。

### 方案 C：严格限制 Hook 内变更

- 决策/通知 Hook 内禁止 Set/Action/Modify（返回错误），变更只允许在专门的“安全阶段”（如 FrameEnd 且有独占 world）执行；
- 优点：最小改动、最安全；缺点：偏离 DP 风格（如 OnPut/OnDestroy 中做 Remove/Create 等）；会破坏现有 19 Action 探针与脚本生命周期。

### 推荐

**采用方案 A**，并明确 MVP 范围：先支持少量高频写操作与只读 Get，保留“写延迟”语义文档；若业务确实需要同步 read-your-writes，再在队列上增加受限 overlay（Health/Owner/Credits/Removed 集合）。方案 C 作为回退（若方案 A 在嵌套状态一致性上出现不可控问题）。

## 4. 方案 A 的详细设计

### 4.1 确认/返回语义

- `host_set`：入队返回 0（已接受），`Get` 在应用前看到旧值；若启用 overlay，则看到 staged 值；
- `host_action`：入队返回 0；需要返回值的动作：
  - `Modify`/`TryModify`：预留稳定 handle（`allocate_stable_id` 可以在队列入队时执行吗？需检查是否触碰 world 可变状态；若不可，先返回临时负 id/或采用同步只读分配器）；应用时绑定 modifier 并把 handle 写回记录；
  - `CreateObject`：入队返回预留 id；应用后对象才在实体表出现；Get on reserved id 在应用前返回 3（或 overlay 未就绪）；
  - `Damage/Heal/Kill/SetMission/SetOwner/Convert/Teleport/FireWeapon/LaunchSuperWeapon/...`：应用后生效；`result` 的最终值需通过后续读取确认；
- 错误码：入队阶段只校验参数/目标存在性（只读检查），实际应用失败记录日志并可查询；
- 决策 Hook（16/17/22/23）的返回值保持同步；其中若调用写 Action，一律入队到当前 Hook 包装的安全点。

### 4.2 安全点与嵌套

- `CURRENT_WORLD` 拆为 `CURRENT_WORLD_READ: Cell<*const Simulation>`（只读）与全局/线程本地命令队列栈（每个 Hook dispatch 一层）；
- `WorldGuard::enter(sim: &mut Simulation, rules)` 改为保存 `*const Simulation`（从 `&*sim` 创建）并压入队列；`Drop` 时恢复上层指针/队列；
- 回调返回后，包装函数：
  1. 清空/恢复 `CURRENT_WORLD_READ`（避免应用期间再被 C# 读）；
  2. 用自己持有的 `&mut Simulation` 依次 apply 队列命令（可调用引擎方法；这些方法内部触发新 Hook 时，嵌套包装函数按同样规则处理）；
  3. 若 apply 中产生新的顶层命令，继续排空（受 `MAX_WORLD_REENTRANCY_DEPTH` 保护）；
- 不需要保留 `CURRENT_WORLD` 可变 raw pointer；所有世界变更都通过当前作用域的 `&mut Simulation` 发生。

### 4.3 状态一致性

- 队列命令只引用稳定 id/句柄，应用时重新查实体表；目标已不存在返回失败，不 panic；
- Remove/Kill/CreateObject 类命令会触发 UnInit/ObjectDestroyed 等 Hook；这些 Hook 在应用命令的引擎调用内部触发，其回调仍只读+入队，**不得直接重入应用**；
- 同一实体在一批队列中多次 Remove：后续应用返回失败；同一实体 Create 后立即 Remove：按顺序应用；
- 明确禁止：在 `apply` 过程中再次同步调用 `apply`（通过线程本地 `IN_APPLY` 标记拒绝/入队到外层队列）。

### 4.4 只读访问

- `host_get` 使用 `&*read_pointer`（只读）并复制结果；若当前处于队列应用阶段，C# 不可重入；
- 为避免“读己之写”不满足，MVP 可提供 **overlay**：
  - Health/HealthPercent/Strength：staged mutate；
  - Owner/Mission/Rank/Ammo/Type：staged mutate；
  - Credits（AddMoney）：staged 累计，Get 无 credits 属性（仅 AddMoney result），可返回 staged credits；
  - Removed 集合：Get 返回 3；
  - 其他属性/动作：MVP 文档声明“延迟到安全点生效”。

## 5. 分阶段实施与验收

### 阶段 1（原型，1 个 Hook + 1 个 Action）

- Hook 选 `TechnoUpdate`（6），Action 选 `Heal`（只改 health，容易观测）；Get Health 加 staged overlay；
- 实现 `WorldGuard` 只读化 + command queue + 安全点 drain；
- 修改 ActionProbe 的 UtilityProbe 只在这一原型路径验证（其余 Action 暂保持旧路径，旧路径打 `#[cfg]` 或 feature gate 隔离）；
- 测试：
  1. C# 在 TechnoUpdate 调用 Heal(5) 后立即 Get Health 看到 staged 值；Hook 返回后实际 health 已变；
  2. 嵌套：TechnoUpdate 的 Remove 触发 ObjectDestroyed，其内 Heal 不产生双 `&mut`，应用顺序确定；
  3. 队列应用期间触发的 Hook 再入队命令，最终全部应用；
  4. 目标在队列应用中已不存在 → 返回失败、不 panic；
  5. 现有 ActionProbe/脚本/Mods 测试回归。

### 阶段 2（全 Action 迁移）

- 将 `host_set`、`host_action`、`host_modify` 全部改为入队；移除 `CURRENT_WORLD` 可变指针；
- 为 19 Action 定义返回/overlay 语义；更新 C# SDK 文档与探针；
- 验证：全量 `test-engine -Full`、ActionProbe 19/19、Scripts 五测试、Mods、Pack.All；加 `ReentrancyProbe` 嵌套压测（多级）。

### 阶段 3（Hook 世界上下文补齐）

- 修复 D19：实现 Hook 2 `ScenarioStart`/3 `ScenarioEnd` 调用点（或明确从 schema 删除并更新文档）；
- 为 Hook 1 `FrameEnd`、16 `TechnoReceiveDamage`、17 `TakeDamage` 提供只读/写入语义（传入 world/rules；16/17 决策返回保持同步，写 Action 入队到调用方安全点）；
- 更新 `hook-callsite-mapping.md`、`DEVIATIONS.md` D7/D14/D19。

### 阶段 4（收尾）

- 若能安装 Miri/nightly，对最小复现模型（&mut→raw→nested callback→queue apply）跑 `cargo miri`；否则以代码评审 + 借用检查 + 压测为验收证据，并明确记录“未用 Miri”；
- 删除旧 `CURRENT_WORLD` 可变路径与兼容 dead code；
- 性能基准：确认队列开销对常见无写回调（FrameOnly/projection）影响可接受。

## 6. 验收标准（D14 CLOSED 条件）

1. 代码中不存在“从 `CURRENT_WORLD` raw pointer 创建 `&mut Simulation` 供 Host 回调使用”的路径；
2. Host Set/Action/Modify 在回调内仅入队；所有世界修改只发生在 Hook 包装函数持有的 `&mut Simulation` 安全点；
3. 嵌套 Hook/嵌套 Action/多级队列测试通过，且 `MAX_WORLD_REENTRANCY_DEPTH` 仍有效；
4. 只读 Get 与 staged overlay 语义有测试与文档；
5. D19 处理完成（2/3 实现或从 schema/文档移除；1/16/17 世界上下文明确）；
6. `build-and-test`、`test-engine -Full`、`package-selfcontained`、`bench-gating` 全部通过，全量已知基线不增加；
7. 记录 Miri/替代验证结果与未覆盖限制。

## 7. 当前状态（P1 Round 1 更新）

- **Phase 1 原型已实现（环境变量 `OREO_EXT_SAFE_DISPATCH` 启用，默认旧路径不变）**：
  - `dispatch_subject_hook`（所有 per-subject Hook：5/6/7/8/9/10/11/12/14/15）在 safe 模式走 `dispatch_subject_hook_safe_phase1`；
  - 回调期间 `host_get` 只读 `&*Simulation`；`host_set`、`host_modify` 返回 4（未迁移）；`host_action` 仅接受 `Heal(1007)`、`Remove(1004)` 入队并返回 staged/projected 结果，其他 Action 返回 4；
  - `SAFE_FRAMES` 栈：每次 dispatch 压入一个 `SafeFrame { queue, staged_health }`；`Heal` 更新 staged Health；`host_get Health` 命中 staged 值并计数；
  - 回调返回后先丢弃 `WorldGuard`、置 `SAFE_ACTIVE=false`，再用该函数自己的 `&mut Simulation` 在安全点 drain：`Heal` 直接 `health.heal`；`Remove` 调 `uninit_with_context`（会触发嵌套 `ObjectDestroyed`，嵌套 safe dispatch 自建 frame、自 drain，再返回外层 drain）；
  - 新增探针 `TechnoOnlyDemo/SafeDispatchProbeComponent.cs`（Hook 6 + Hook 5）与测试 `safe_dispatch_phase1_heal_and_staged_health`：tank(7,7) health=250，外层排队 `Heal(+7)`+`Remove(1004)`（外层 staged 读 257），drain 先 Heal→257 再 Remove→UnInit→ObjectDestroyed，嵌套回调看到 257 后排队 `Heal(+5)`+`Heal(+1)`（nested staged 262），嵌套 drain 应用；断言 queued=4、applied=4、staged_reads=2、实体最终已移除；`state_bytes` 非空。
  - 测试通过：`test-engine.ps1 -Full` → Pack.All 15 + 1 manifest + 1 ActionProbe + 1 FrameOnly + 5 Scripts + 1 Mods + 1 safe-dispatch；全量 **6471 passed / 11 known baseline failed**；`build-and-test.ps1` 全绿（含 TechnoOnly 重发布）。
- **Phase 2 进展（P1 Round 2，仍 env 门控）**：
  - `SafeFrame` 扩展为 `staged_props: Vec<(subject, property, value)>` + `staged_credits: Vec<(house_ref, value)>` + provisional token 生成器（`SAFE_PROTO_TOKEN`）；
  - `host_action` 安全模式改为**全部 19 Action 入队**：Log(1034) 立即记录并返回 value；Heal/Damage/AddMoney/SetMission/SetOwner/Teleport 等先做只读校验与投影（Damage=当前-staged 减 value；AddMoney 累加 staged credits 并返回；SetOwner 存 house ref；SetMission 返回 raw；Convert 的 staged Type=before+1 临时值；Modify/CreateObject 返回 provisional positive token，实际 handle/id 在 drain 绑定）；其余 Action 校验参数后入队；
  - `host_set` 6 项属性全部入队并写 staged overlay（Health/Owner/Mission/Rank/Ammo/HealthPercent；Ammo 最大值≤0 时保留 current，避免 clamp panic）；
  - `host_modify_api` 入队并返回 provisional token；
  - `drain_safe_commands` 对 Action/Set/Modify 在临时 `WorldGuard` 下复用旧 `host_action`/`host_set`/`host_modify_api` 应用（drain 期间不处于 C# 回调，嵌套 Hook 仍走 safe 分支）；Heal/Remove 直接应用；
  - `runs_real_frames_with_action_probe_damage_and_kill` 现在设置 `OREO_EXT_SAFE_DISPATCH=1` 运行，并断言 `SAFE_PROTO_QUEUED/APPLIED` 增长；19/19 Action + TryModify + Remove/SetOwner/Get Owner/Damage/Get Health/Heal/Kill/Convert/Get Type/CreateObject 通过，credits `150+777+9=936`、实体数、Convert 后类型断言均通过；
  - 仍待做：其余非 `dispatch_subject_hook` Hook（4 ObjectCreated、13 SuperWeaponLaunch、16/17 伤害决策、18 TechnoFireAt、19 BulletDetonate、20/21 LogicUpdate/Late、22 ProjectileFrame、23 Launch、1 FrameEnd、2/3 Scenario）尚未接入 safe 框架；staged 投影（Damage/Convert Type/SetMission queued 语义）与 provisional token 仅满足当前探针语义，需精确化；env 门控、原型计数/探针字段待清理；Phase 3 D19；Miri 不可用。
- **Round 3 更新（safe 框架覆盖全部有 world 的 Hook）**：
  - 抽取 `dispatch_with_world_value`/`dispatch_with_world`：safe 模式下 push `SafeFrame` → `SAFE_ACTIVE=true` → 只读 `WorldGuard` → dispatch → `SAFE_ACTIVE=false` → pop → 安全点 drain；非 safe 模式保持旧路径；
  - `dispatch_subject_hook`（5/6/7/8/9/10/11/12/14/15）与 `object_created`(4)、`super_weapon_launch`(13)、`techno_fire_at`(18)、`bullet_detonate`(19)、`logic_update`(20)、`logic_late_update`(21)、`projectile_frame`(22)、`projectile_launch`(23) 全部改用该 helper；
  - `test-engine.ps1` 的 5 个 Scripts 测试（Techno/Remove/Convert/Owner 及 SuperWeaponLaunch/ProjectileFrame+BulletDetonate）现在在 `OREO_EXT_SAFE_DISPATCH=1` 下运行并全部通过；ActionProbe（19/19、credits 936）仍以 safe 模式通过；Phase 1 嵌套测试通过；`test-engine -Full` 全绿（6471 / 11 baseline）；
  - 剩余：仅未接入的 2/3 不在 safe 框架（D19/Phase 3）；staged 投影/provisional token 精确化；移除 env 门控与原型计数；Miri。〔Round61 注：本行是 Round2 阶段历史记录；后续 1/16/17 已补齐并走 safe 框架，D20 已由 1C 契约 CLOSED；D19 资产/环境前提已撤销，现 PARTIAL，仅 Hook2/3 ScenarioStart/End 语义仍 OPEN，见顶部 errata〕
- **Round 4 更新（Hook 1/16/17 world 上下文）**：
  - `frame_end(sim, rules, frame)`：`master_frame` 传 `self, rules`；`techno_receive_damage(sim, rules, ...)`：`world_receiver` 传 `world, rules`；`take_damage(sim, rules, ...)`：`receiver_health` 传 `&mut self.world, self.rules`；
  - 三个 Hook 改走 `dispatch_with_world*`，safe 模式下决策回调可读世界、写操作入队到安全点；旧模式同样有 WorldGuard（此前在 Hook 1/16/17 内 Host get/set/action 返回 2）；
  - 验证：`DamageDecisionProbeComponent`（Hook 16/17：Health==250 时 damage 40→33/31）+ `decision_hooks_have_world_context`（safe 模式：16→Some(33)、17→Some(31)、41→None）；`build-and-test.ps1` 全绿（TechnoOnly 重发布）；`test-engine -Full` 全绿（6472 passed / 11 baseline failed）；
  - 剩余：Hook 2/3 未接入（D19）；staged 投影/provisional token 精确化；移除 env 门控与原型计数；Miri 不可用。〔Round61 注：历史 Round4 记录；Hook 1/16/17 已补齐；D19 现 PARTIAL 仅 Hook2/3 OPEN，不再是 ENV/资产阻塞；staged 投影已由 Round42 1C 取代〕
- **Round 5 更新（safe-dispatch 默认化）**：
  - 删除 `OREO_EXT_SAFE_DISPATCH` 门控、`safe_dispatch_enabled` 与 `SAFE_PROTO_*` 原型计数；`dispatch_with_world_value` 不再有旧路径分支，所有已接入 Hook 始终走 safe frame/只读世界/安全点 drain；
  - `SafeDispatchProbeComponent` 的嵌套回调在读取 staged 262 并排队 Heal(+1) 后 `AddMoney(house1,7)`；`safe_dispatch_phase1_heal_and_staged_health` 改为行为断言（credits +7、tank 被移除、state 非空）；
  - `test-engine.ps1` 移除 safe env 设置/清理；ActionProbe、Scripts×5、decision 测试均在默认 safe 路径通过；
  - 验证：`build-and-test.ps1` 全绿；`test-engine -Full` 全绿（6472 / 11 baseline）；`package-selfcontained.ps1` 通过；`bench-gating.ps1`：none 34.11ms / frame-only 32.62ms / techno-update 61.82ms；
  - 剩余：staged 投影（Damage 近似、Convert Type 临时值、SetMission 排队语义）与 provisional token（Modify/CreateObject）精确化；drain 仍通过临时 WorldGuard 调用旧 Host 回调（C# 回调期间不再产生第二 `&mut`，但 drain 内部仍是 raw→`&mut`）；Hook 2/3（D19）；Miri 不可用。
- **Round 6 更新（投影精确化 + 队列一致性）**：
  - Convert(1035) 的 staged Type：目标类型名已 intern 时用真实目标类型 handle（`interner.get(&object.id)` + `type_handle`），否则退回 distinct 临时值；
  - drain `Heal` 对 `object_is_pending_delete(target)` 目标跳过（Remove 后陈旧 Heal 失败；嵌套 ObjectDestroyed 发生在 `queue_uninit_delete` 之前仍能 Heal）；
  - 新增 `safe_queue_consistency_missing_and_duplicate_targets`：两 tank + 有序命令（Heal kept +5 / Remove removed / 陈旧 Heal removed / 重复 Remove removed / 缺失目标 Heal）；断言 removed pending delete、kept health=255、无 panic；并行测试下 `state_hash` 会混入并发加载的扩展状态，故该测试不比较 hash 并注明原因；
  - 验证：`test-engine -Full` 全绿（Pack.All 17；6473 passed / 11 baseline failed）；
  - 剩余：Damage 近似投影、SetMission 排队结果语义、Modify/CreateObject provisional token；drain 直接 `&mut Simulation` 应用改造；Hook 2/3（D19）；Miri 不可用。
- **仍在进行（D14 保持 `PARTIAL`）**：
  - Phase 2 未做：safe 模式仍是 env 门控的原型；其余 Hook（4/13/16–23 等）与其余 17 个 Action、Set、Modify 仍走旧路径；`Modify` 的 staged/预留 handle、CreateObject/Convert Owner 等 overlay 语义未设计实现；
  - 测试计数/探针字段是原型 instrumentation，迁移完成后需清理；
  - Phase 3（D19：Hook 2/3、1/16/17 世界上下文）当时未做；〔Round61 更新：Hook 1/16/17 world 上下文已补齐并有测试；Hook 2/3 仍 OPEN；D19 资产/环境前提已撤销，现 PARTIAL，不再是 ENV/等上游或“缺 48 条资产”〕；
  - 无 Miri 可用，别名安全性仍以借用结构评审 + 测试 + 压测为证据（未跑 Miri）。

- **Round 7 更新（D14 关闭）**：
  - `CURRENT_WORLD` 改为 `Cell<*const Simulation>`；`WorldGuard` 只保存 `*const Simulation`；回调期间不再从世界 raw pointer 创建 `&mut`；
  - `host_action`/`host_set`/`host_modify_api` 在 `SAFE_ACTIVE=true` 时只入队（用 `&*` 只读世界），非回调状态返回 4，不再保留旧可变 raw 路径；
  - 旧 `host_*` 的 match arm 抽取为 `apply_host_action(world: &mut Simulation, rules, ...)` / `apply_host_set` / `apply_host_modify`，drain 直接以 `&mut Simulation` 调用，移除 drain 内的临时 `WorldGuard`；`&mut *world_pointer`/`sim as *mut Simulation` 已从代码中消除；
  - 验证：`test-engine -Full` 全绿（Pack.All 17；6473 passed / 11 baseline failed）；`build-and-test.ps1`、`package-selfcontained.ps1` 通过；`bench-gating.ps1`：none 32.12ms / frame-only 32.84ms / techno-update 63.47ms；
  - D14 标为 **CLOSED**；staged 投影/句柄精度残留（Damage 近似、SetMission 近似、Modify/CreateObject provisional token）当时登记为 **D20 OPEN**（〔Round61 注：D20 已由 Round42 的 1C 契约 CLOSED〕）；Hook 2/3 未接入属 D19（〔Round61：现 D19 PARTIAL，仅 Hook2/3 语义 OPEN；资产/环境前提已撤销〕）；Miri 未运行（环境无 nightly/miri 组件），以借用结构评审 + 压测 + 行为测试为证据。

- **Round 12 更新（D20 v0 实现侧契约，待产品确认）**：
  - **实现侧暂按 v0 接受并文档化 staged write semantics**，不承诺同回调内“读己所写”与引擎结算完全一致；契约写入 `specs/api/README.md`「Staged write semantics (D20 v0 contract, 2026-12-17)」。**注意：用户/产品方尚未明确确认接受该语义；确认后方可作为 v0 产品契约，否则应提升为待决产品问题。**
  - 契约要点：回调期间世界只读；`Set`/19 Actions/`modify` 校验后入队并返回 accepted/投影；安全点按 FIFO drain（嵌套 Hook 独立帧）；`Get` 覆盖 Health/HealthPercent/Owner/Mission/Cell/Type/Rank/Ammo 的 staged 值；AddMoney 返回累计 staged credits；`Damage` 的 staged Health 是算术近似（非 warhead/armor 结算）；`SetMission` 返回请求 raw id（未复刻同任务 `-1`）；`Convert` 在目标类型名未 intern 时退回临时值；`CreateObject`/`Modify` 返回正 provisional token，真实 id/handle 只在 drain 绑定。
  - 新增回归测试 `sim::ext_native::tests::staged_readback_contract_v0`：验证回调内世界未变、staged 投影（Health +30 / Damage -40 / Mission 11 / credits 累加）、provisional token 正且互异，以及 drain 后 Heal/Damage 生效、AddMoney 按序 +75。
  - D20 由 `OPEN` 调整为 **`PARTIAL`**：v0 契约、文档与测试已落地；精确化保留为按需后续（不阻塞当前垂直切片，但不得把近似语义当成最终契约）。

- **Round 13 更新（追加评审：D18 恢复闭环；D20 待产品确认）**：
  - `ScriptManager.ReadState` 先清 pending、更新同 key 活实例，再静默移除不在读入状态内的 stale Attached（不调用 `OnRemove`），解决旧状态回滚/热加载残留新 attach 脚本的问题；新增 `ScriptManager.BindScript` 工厂注册，fresh runtime 读档时 attached 条目用工厂立即实例化并调用 `OnAttach`（缺工厂退回 pending），`ScriptsDemo`/`ProjectileScriptDemoComponent` 已注册 Counter/Faulty/SuperWeapon/Projectile 工厂。
  - 验证：`artifacts/script-state-check` 直接覆盖 factory/pending/reconcile（bytes=68；stale reconcile 无 `OnRemove` 调用）；引擎新增 `script_state_load_reconciles_stale_attached` 并接入 `test-engine.ps1`（旧态→额外 attach→加载旧态字节一致→重放一 tick 与原后续状态一致）；全量 **6478 passed / 11 baseline failed / 605 ignored**；`bench-scripts.ps1` 复测 16→48 MTNK tick 59.5→156.6 µs/tick、state 1043→2323B、保存 15.2→26.0 µs。
  - D20 状态保持 `PARTIAL`，但文档已明确为“实现侧契约、**待产品确认**”；本轮未新增精确化实现。引擎级类型过滤/订阅表仍待后续。

---

## Round 42（2026-12-18）：D20 1C 最终写语义（取代早期 staged overlay 设计）

- 用户确认 **1C**：回调内 `Get` 始终读只读世界的权威真值，**不做 staged overlay**；Host 写操作仅入队并返回 accepted receipt（写 Action/Modify 回执 `1`、Log 立即返回值；Set 状态 0），不返回投影 Health/credits/raw mission/type、provisional token 或真实 handle。
- 固定提交点：当前 Hook 通知（全部 runtime/组件回调）返回后，在安全点执行 FIFO drain；下一 Hook/下一对象/下一 tick 及后续引擎 AI 看到提交结果。嵌套 Hook 有独立 SafeFrame。`CreateObject`/`Modify` 的真实 id/handle 只在 drain 绑定，后续阶段观察/使用。
- 多步写→读→再写：拆成明确阶段（当前默认下一 Hook 或下一 tick；不新增同步 post-commit Hook/ABI；预览须独立 Preview API）。
- 代码/测试：`ext_native.rs` 移除 staged/provisional 机制；`deferred_commit_contract_v0`、`safe_dispatch_nested_deferred_commit`、ActionProbe/SafeDispatch 探针迁移并通过 `build-and-test` 与 `test-engine -Full`。

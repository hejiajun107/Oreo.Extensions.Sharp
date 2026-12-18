# Oreo 多线程寻路与 ECS 真实度评估

调研快照：`I:\vera\Oreo`（`ppap11404/Oreo` main，commit `6be0668`）

> 说明：本文的线程/路径/延迟数字来自源码注释与 `docs/en/sim-thread.md` 中记录的测量快照，本次没有重新编译 Oreo 重跑 sim-bench；结构/调用关系已对照当前快照源码核对。C# struct 对比是架构层面的判断，未做 C#/Rust 实测基准。

## 1. 结论摘要

- **多线程寻路是真的**：已有 Rayon 持久 worker pool、线程本地搜索工作区、批量路径请求并行执行、按索引有序合并结果；结果不依赖线程数或调度顺序。默认在真实对局加载时开启（`Simulation::batch_path_searches`），sim-bench 也开启；纯模拟/测试默认不开启。
- **但不是所有寻路都并行**：并行只发生在“等待到下帧的批量请求”上；一帧内必须立即得到结果的请求仍在对象 turn 内串行搜索。单个 A* 搜索本身没有内部并行（一格一格扩展），并行的是多个独立请求。
- **ECS 不是通用/动态 ECS，而是内部自定义的实体存储 + 混合 SoA/AoS**：
  - 早期 hecs ECS 已被移除；`GameEntity` 注释明确写“Unified entity struct replacing hecs ECS components”，31 个原 ECS component 变成字段/可选字段。
  - 真正的数据导向部分：`EntityStore` 使用稳定 ID、稠密 slot、generational handle、18 个热字段的 dense SoA 列（`HotComponents`）、touch log、睡眠/steady 摘要等。
  - 冷数据仍是每个实体一个 `Box<GameEntity>` 的大结构体；没有通用 archetype/query/组件注册/运行时组件组合。源码中的“ECS”更多是并行窄组件阶段的架构叫法（`parallel_ai.rs`、`parallel_pass.rs` 等），不是可扩展 ECS 框架。
- 代价很明确：确定性排序/提交、路径批处理的延迟与预算、并行阶段的窄借用拆分与回退、单体 `GameEntity` 的体积与可选字段、存档/线格式与字段布局耦合、大量手工归属约束和测试守卫。

## 2. 多线程寻路实况

### 2.1 线程模型

`src/sim/parallel.rs`:

- 使用 Rayon 持久全局 worker pool；线程数 = `std::thread::available_parallelism()`（`start_worker_pool`，约 398 行）。
- 模拟线程在 pool 外；`side_by_side` 让调用线程也参与抢任务（约 666 行），并等待仍在执行的项。
- 结果按输入索引顺序合并（`in_index_order`/`map_in_order...`），不依赖线程数或调度。
- worker 使用线程本地 scratch（路径搜索工作区跨帧保留）；命令行说明“结果只依赖 item，不依赖线程数”。
- 入口 `src/entry.rs` 调用 `start_worker_pool()`；`sim-bench` 也调用。

### 2.2 批量寻路

`src/sim/movement/path_batch.rs`:

- 批处理的是“Foot 的路径请求”：没有路径队列的请求、code-2 重算等，等到下一帧对象 pass 开始时对“帧起始世界”并行搜索。
- 搜索函数在 `map_in_order_then_filter_map_indices` 中并行执行（约 1726 行）；每个请求只读帧起始状态，不抽随机数；测试断言搜索前后 RNG 不变（约 1750 行）。
- 一帧最多回答 `SEARCHES_PER_PASS = 256` 个注册（约 278 行），按 Foot stable id 轮转；code-2 重算另有 urgency 队列和 `REPATH_STEPS_PER_PASS = [16384, 32768]` 的扩展预算（约 282 行）；urgency-2 在轮次超过 `URGENT_LIMIT_FROM = 8` 时单个搜索限制 `URGENT_SEARCH_STEPS = 4096`（约 285–292 行）。
- 真实对局/加载时启用：`src/app/loading/transitions.rs` 调用 `simulation.batch_path_searches()`；sim-bench 也启用；纯 `Simulation::new` 默认无 batching（模块注释约 63–64 行）。
- **仍然串行的部分**：`src/sim/movement/parallel_pass.rs`/`path_batch.rs` 注释和 `docs/en/sim-thread.md` 说明 immediate request（移动当帧必须有结果）仍在对象 turn 内内联搜索，不走 batch；sim-thread 文档给的一组数据：每帧约 95 个 inline 搜索、约 9,147 expansions、6.2 ms，其中 14 个 >100µs 的搜索占约 5ms；被 batch 拒绝/未回答的请求也会回到 inline。inline 每次 expansion 约为 batch 的 10 倍，因为 batch 可共享 cell chain 等。
- 单个 A* 搜索内部仍串行；多线程只分摊不同请求。

### 2.3 行为上的牺牲（源码注释自己列出）

`path_batch.rs` 模块注释（约 12–170 行）明确写着 “Sim-scale deviation from native order ... pending side-by-side play”：

1. **请求延迟到下一帧**：搜索在下一帧对象 pass 开始时执行，用 pass 起始世界状态，而非该 Foot 自己 turn 时的状态；Foot 起步、PathDelay 计时都比原版晚，后续请求也会顺延。
2. **行为可观测差异**：例如被阻挡 Foot 的 blocker 移走后保留原路线而不重新搜索；无队列请求的目的地清空后请求被丢弃；某些 Drive/Ship 的 code-2 ladder 在 Find_Path 重定向后等待；Scatter 步兵晚一帧；路径耗尽且计时器到点的车辆该帧失去移动等。
3. **额度/预算上限**：超过 256 个等待请求时，后面的 Foot 需按 `N / 256` 帧等待，且 cap 是全局共享的，一个 House 的群体命令会推迟其他 House；code-2 重算受 expansions 预算限制，jam 中单位更晚找到路、更少进入战斗（注释例子：一个 30-house 战斗里 pass 只回答 402 而不是 494，live objects 下降 2700 vs 2900）；urgency-2 被截断会改变搜索绕行/选择。
4. 这些偏差是为并行性能、确定性、线程数无关而接受的；注释明确说“side-by-side play”尚未完成行为对照。

### 2.4 并行阶段不只在寻路

Oreo 还并行执行：

- `sim/world/parallel_ai.rs`（Phase 1 pre-movement 稳态/睡眠 AI admission）
- `sim/movement/parallel_pass.rs`（移动计算）
- `sim/combat/parallel_bullets.rs`（弹体飞行/碰撞探测）
- `sim/anim_class/parallel_anim.rs`（纯 anim 步进）
- `sim/combat/parallel_fire.rs`、`sim/team_script_vm/parallel_team.rs` 等

它们采用相同模式：窄借用计算 → 只提交纯更新/输出计划 → 推迟到确定串行 owner 提交。不能并行时 fallback 到串行（如 module flight active、复杂 detonation、Dummy stamp 等）。

## 3. ECS 真实度

### 3.1 不是通用 ECS

- `Cargo.toml` 无 `hecs`；`src/sim/game_entity.rs` 顶部明确：
  - “Unified entity struct replacing hecs ECS components”
  - “All 31 former ECS components are fields on GameEntity. Always-present data stored directly; optional/conditional components use Option<T>.”
- 没有 archetype、query、component registry、运行时增删组件；system 是手写函数，通过 `Simulation`/各 store 的 owner API 读写。`GameEntity` 单体结构体有很多 `Option`/`Sparse`/`Box` 条件字段（如 locomotor、building、cloak、capture_manager、spawn_manager、invulnerability 等）。
- `GameEntity` 自身仍是冷记录，放在 `EntityStore` 的 `Vec<Option<Box<GameEntity>>>` 里；每个实体是一整块大结构体，改字段/加组件需要改引擎类型、序列化 wire 兼容和所有权守卫，不是 ECS 的动态组合。

### 3.2 真正的 ECS/数据导向成分

- `EntityStore`：
  - stable_id 升序、永不重用；slot + generation 防 stale handle；
  - 稠密 slot 列 + 索引（`slot_of`）；
  - 18 个热字段拆成 `HotComponents` 的 dense SoA 列（`sim/entity_store/components.rs:290`）：body_frame_counter、unit_firing_counter、unit_death_counter、estimated_health、turret_rotation_latch、last_fire_frame、turret_rotate_latch、airstrike_tint、mover_facts、move_sound、passive_scan、produce_cash、turret_anim_frame、cached_spatial_threat、foot_occupation_enabled、ion_blast_lift、flashing、stage；
  - touch log 记录可能变化实体；sleep/quiet/steady 摘要允许跳过冷记录加载；
  - `Sparse<T>` 外置冷字段：大多数实体不写的值不占 box。
- `architecture_guards/ecs_ownership.rs`：
  - 强制热列不重复出现在 `GameEntity`；
  - 强制被列为 narrow-component parallel ECS 的模块（parallel_anim/bullets/fire/pass/team/ai、components.rs）不能拿 `&Simulation`/`&mut Simulation`，只能拿窄组件借用。
- 这说明它有真实的 **data-oriented + 并行窄组件** 工程，但不是“可以给 mod/扩展随意查询的 ECS”；更像“带 SoA 热列和并行阶段的定制实体存储”。

## 4. 牺牲/成本清单

1. **确定性优先的串行提交**：所有并行只允许计算计划，必须按 stable-id 顺序提交；不能并行写共享状态；结果与线程数无关要求额外索引排序/缓冲区/提交阶段。
2. **行为不是原版**：路径批处理明确存在 update-order/route/timing 偏差（见 2.3）；这是为了多核吞吐与可测确定性主动付出的行为代价。
3. **非全部并行**：immediate path request、hook-bound/复杂对象、无法安全窄借用的路径 fallback 到串行；inline 搜索每 expansion 比 batch 贵很多；batch 还有 256/预算 cap，改动了群体移动结果。
4. **ECS 灵活性代价**：
   - 没有动态组件/archetype/query；
   - 单体 `GameEntity` 大、条件字段多（Option/Sparse/Box），每次访问冷记录可能 cache 不友好；
   - 需要手工把热字段从 GameEntity 拆到 HotComponents，并维护 `HotRow`/wire 序列化/legacy 字段转换；
   - 新增或改字段会牵动存档/线格式/哈希/测试；改动成本高于通用 ECS；
   - 并行阶段需要把 `&mut Simulation` 拆成大量窄借用 view；`ecs_ownership` 守卫防止回退，但也说明维护负担；
   - 模块不能随便拿整个 `Simulation`，跨 owner 写入必须走明确 API。
5. **C# 扩展/Mod 影响**：可扩展性受限——引擎对象模型是编译期强类型，不支持运行时动态组件；C# 扩展不能依赖这种内部 layout，只能走语义 Handle/API；给每对象 Hook 时也要考虑会破坏/排除现有并行阶段（例如 bullet/anim 纯批处理），这和我们之前 Hook 调研一致。
6. **性能收益真实但有限**：sim-thread 文档强调对象 pass 仍占 48/52.2ms (92%)，分片/并行对象 pass 仍是 set aside；当前并行主要是窄组件/路径批处理/子弹/动画/移动子阶段，不是“全引擎自动并行”。

## 5. 一句话判断

- **多线程寻路：真实存在，但只覆盖“可延迟到下帧的批量请求”，有明确 fallback、cap 和与原版的行为偏差。**
- **ECS：有真实的数据导向 SoA 热列 + 并行窄组件设计，但不是通用 ECS；整体仍是自定义 EntityStore + 单体 `GameEntity` 的混合结构，ECS 更多是内部架构标签。**

## 6. 和“C# 直接写 struct”的区别 / ECS 到底带来多少增益

结论：**Oreo 这套离“通用 ECS”很远，和 C# 直接写 struct/struct 数组的本质差别不大；如果游戏逻辑仍是原版式的逐对象、顺序、共享世界状态逻辑，换 ECS/SoA 本身拿不到多少增益。**

### 6.1 概念上差别不大

- Oreo 的“ECS”没有 archetype、query、运行时组件注册/增删；核心仍是：
  - 强类型 `GameEntity` 大结构体（AoS 冷记录，按实体 Box 存放）；
  - 少量手工挑选的热字段拆成 SoA 数组（`HotComponents`）；
  - 手写系统函数按对象 turn/帧阶段顺序执行；
  - 稳定 ID + 索引 + 手写 ownership 约束。
- C# 也能直接写 `struct`、`struct[]`、SoA 数组、`Span<T>`、`ref`/`in`，在 NativeAOT 下同样得到连续内存、直接字段访问；不需要 ECS 框架。差异主要是：
  - Rust 编译期所有权/借用检查更容易证明“并行阶段只读窄组件”，C# 需要靠 readonly/快照/unsafe 纪律；
  - Rust 无 GC、内存布局/内联/消去边界检查通常更可控；C# 规范写法也能接近，但依赖代码和编译器；
  - Oreo 的 18 个热列、sleep/quiet/steady 摘要是具体手工优化，不是 ECS 自动带来的；C# 要做同样优化也得手工拆。

### 6.2 为什么原版式逻辑下收益有限

- 原版 YR 逻辑本质上是逐对象 turn、按对象/类型分支、写全局 cell/occupancy/owner 状态、依赖严格更新顺序；Oreo 的 `run_live_object_turn`、`LogicVector` 顺序和串行提交仍是这种模型。
- `sim-thread.md` 的实测：对象 pass 仍占一帧约 52.2 ms 中的 48 ms（92%）；把它分片并行仍处于 set aside（因为跨对象/共享 cell 写会改变顺序，需要 overlay + 延迟可见，产生行为偏差）。
- 仅把数据换成 SoA/struct，不会自动并行化原逻辑，也不会自动减少对象间读写；如果系统仍随意访问全局状态、逐对象调用不同的复杂逻辑，SoA 反而可能因拆数组、装载更多字段、跨对象写/缓存行竞争而变差。
- Oreo 真正得到收益的是**把少数可证明只读、无跨对象写的计算抽出来并行**：批量寻路、稳态/睡眠 AI admission、纯移动、纯弹体飞行、纯 anim step 等；以及把少数高频字段拆热列、对睡眠/稳态对象跳过冷记录。这些都是针对性的结构改造 + 确定性的串行提交，不是“换 ECS”本身的红利；还给路径批处理带来了第 2.3 节那些行为偏差和 cap。
- 对通用 ECS 典型收益（自动 archetype 存储、query 批处理、Job 自动并行）而言，Oreo 并没有实现这些；因此不能把 Oreo 的并行收益归因于 ECS。

### 6.3 对 C# 扩展层的含义

- 不需要模仿 Oreo 的内部 ECS；C# 扩展应通过句柄/语义 API 访问对象，避免依赖单体实体 layout。
- 如果未来要在 C# 扩展里做热点批处理，可以自行用 struct/SoA/数组在扩展边界内组织数据；但跨引擎状态的每次访问仍受 API/回调成本限制。
- 对逐对象 Hook 而言，加入 C# 回调会破坏/排除 Oreo 现有的 narrow parallel batching（Bullet/Anim 等），这是我们在 Hook 设计里必须保留的约束；C# 直接写 struct 不会改变引擎这一侧的成本。

## 7. HotComponents 字段是否真的被使用（2026-12-16 复核）

对 `sim/entity_store/components.rs` 的 18 个热列逐列检索生产源码（排除单元测试、单纯 store 转发和 architecture guard），**18 个字段全部有活跃的非测试调用点；没有发现只在测试里出现或已废弃的热列**：

| 热列 | 主要生产消费者（非测试） |
|---|---|
| `body_frame_counter` | `sim/animation.rs`、`world/object_turn.rs`、`movement/parallel_pass.rs`、`world/parallel_ai.rs`、`move_sound.rs`（步兵/Foot 帧节拍） |
| `unit_firing_counter` | `sim/animation.rs`、`combat/world_fire.rs`、`world/techno_ai.rs`、`combat/fire_error_world.rs`（开火动画计数） |
| `unit_death_counter` | `sim/emp.rs`、`navcom.rs`、`death_frames.rs`、`movement_commands.rs`、`deploy.rs`、`powered_unit.rs`（死亡帧/EMP/移动相关） |
| `estimated_health` | `combat/greatest_threat.rs`、`world/parallel_ai.rs`、`steady_ai.rs`、`idle_sleep.rs`、`target_scan.rs`、`conversion_health.rs`（威胁评估/AI/估计血量） |
| `turret_rotation_latch` | `combat/fire_error.rs`、`parallel_fire.rs`、`movement/turret.rs`、`transport_unload.rs`、`unit_post.rs` |
| `last_fire_frame` | `combat/world_fire.rs`、`movement/turret.rs`、`building_missions.rs`（以及表现层 target line/unit motion） |
| `turret_rotate_latch` | `world/turret_rotate_sound.rs`（炮塔转动声音状态） |
| `airstrike_tint` | `superweapon/airstrike.rs`、`building_art.rs`、`idle_sleep.rs`（空袭/建筑着色） |
| `mover_facts` | `movement/entry_facts.rs`、`track_speed.rs`、`parallel_pass.rs`、`bump_crush.rs`、`movement_tick.rs`、`receiver_radiation.rs`、`unit_damage_response.rs` |
| `move_sound` | `movement/move_sound.rs`、`parallel_pass.rs`、`parallel_fire.rs`、`idle_sleep.rs` |
| `passive_scan` | `world/target_scan.rs`、`parallel_ai.rs`、`scan_batch.rs`、`burst.rs`、`concrete_effects.rs` |
| `produce_cash` | `credit_income.rs`（ProduceCash/Ares 显示等） |
| `turret_anim_frame` | `combat/parallel_fire.rs`、`gattling.rs`、`building_missions.rs`（Gattling/炮塔动画） |
| `cached_spatial_threat` | `world/house_threat.rs`、`passenger.rs`、`garrison_eject.rs`、`jumpjet_cruise.rs` |
| `foot_occupation_enabled` | `movement/entry_facts.rs`、`parallel_pass.rs`、`foot_mark.rs`、`object_entry.rs`、`hover_process.rs` |
| `ion_blast_lift` | `combat/parallel_fire.rs`、`object_turn.rs`、`entity_pick.rs`、`idle_sleep.rs` |
| `flashing` | `sim/flashing.rs`、`common_body.rs`、`gadget_flash.rs`、`idle_sleep.rs`、`driver_kill.rs` |
| `stage` | `building_construction.rs`、`construction_stage.rs`、`leaf.rs`、`miner_system.rs` 等 `StageClass` 所有者（不是泛指的 campaign stage） |

结论与限定：

- **不是“死字段”：** 这 18 个列都在生产路径中被读写，并参与并行阶段/状态哈希/存档 wire/表现读取（`HotRow` 是 wire、hash、presentation 等共享的权威快照）。
- **但“热”是工程分类，不是每个对象都用：** 其中如 `airstrike_tint`、`turret_rotate_latch`、`produce_cash`、`ion_blast_lift`、`stage` 等明显是特定类型/特定功能的状态；对不使用该功能的对象仍占用列槽位/维护成本。把它们统一放在 dense SoA 是为了对相关并行阶段和热路径友好，不代表每个实体每帧都会读；是否对所有列都值得 SoA 仍需针对实际分布做 profiling，本次只确认它们不是残留死字段。
- **真正的 legacy 残留不在 HotComponents 中：** `GameEntity` 的 `legacy_bomb_wire`、`legacy_manager_cache` 转换字段、历史 save/wire 适配器等才是为了兼容旧存档/旧布局而存在的兼容代码；不要和这 18 个活跃热列混为一谈。

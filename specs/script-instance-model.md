# 实例级 Script 模型（D18 设计草案）

> 状态：设计草案 + SDK Techno 实例 MVP（对应 `DEVIATIONS.md` D18，`PARTIAL`）。本文件把外部复核指出的“全局组件 / 类型级绑定 / 实例级脚本”三层模型落到可实现的 API、生命周期与存档规则，供后续垂直切片实现。
>
> MVP 已落地并迭代：`ScriptInstance.cs` 的 `OreoScript`/`ScriptManager`；`ScriptsDemo`/`Pack.Scripts` 的自动挂载 CounterScript、Techno/Remove/Convert/Owner/SuperWeapon/Projectile 生命周期、类型绑定、故障隔离与真实帧测试。**Round 12 P0**：`ScriptManager` 已改为按 handle 分桶索引；状态不再使用 `[SaveField] string ScriptState`/Base64/每对象 `SaveState()`，改为 `OnSaveState`/`OnLoadState` 在真实保存/加载边界写入二进制 v3（attached+pending），并新增 `bench-scripts.ps1`。剩余（引擎级过滤、生成器声明、SuperWeapon generation、fresh runtime 工厂）见文末 Round 12 增补与 `DEVIATIONS.md` D18。
>
> Round 13 增补：异常隔离已实现并有真实帧验证（`FaultyScript` 抛出异常被 `ScriptManager` 捕获，仅禁用该实例，CounterScript 继续运行；`Faulted` 随状态 v2 持久化）。
>
> Round 14 增补：Remove 生命周期已接入并验证（`OnObjectDestroyed` → `ScriptManager.RemoveAll` → `OnRemove` +5 credits；`ZRemoveProbeComponent` 对 cell(4,4) 的 disposable tank 执行 Remove；真实帧测试验证 credits 0→5→15→25 与状态字节一致）。Convert/Owner 变化、类型绑定、SuperWeapon/Projectile 实例仍待实现。
>
> Round 15 增补：SuperWeapon 实例脚本 MVP 已接入：`OreoScript.OnLaunch` + `ScriptManager.Launch`（异常隔离）；handle 暂用 `(house << 32) | super_type`；`SuperWeaponScript.OnLaunch` 支付 7，`SuperWeaponProbeComponent` 在首个 TechnoUpdate 触发 `LaunchSuperWeapon`，`HookSuperWeaponLaunch` 自动挂载并路由；`superweapon_script_instance_launch` 真实帧验证。尚未使用独立 generation，Projectile 实例、Convert/Owner 变化与类型绑定仍待实现。
>
> Round 16 增补：Projectile/Bullet 实例脚本 MVP 已接入：`FireProbeComponent` 发射 Gun/Shell，`ProjectileScriptDemoComponent` 在 `HookProjectileFrame` 用 bullet `Subject` 为 handle 自动挂载 `ProjectileScript` 并路由更新，首帧支付 3；`projectile_script_instance_frame` 真实帧验证。Projectile 销毁清理（BulletDetonate/BulletUpdate/OnRemove）、Convert/Owner 变化与类型绑定仍待实现。
>
> Round 17 增补：Projectile 销毁清理已接入（`HookBulletDetonate` → `RemoveAll` → `OnRemove` +2，测试 credits 3+2=5）；Convert 生命周期已接入（`ScriptManager.ObserveType` 检测 Type 变化 → `OnConvert`，`ZConvertProbeComponent` 转换 cell(5,5) tank，测试断言 +4）。仍缺：Owner 变化生命周期、Projectile 非引爆销毁清理、类型绑定、引擎过滤、SuperWeapon generation。
>
> Round 18 增补：Owner 变化生命周期已接入（`ScriptManager.ObserveOwner` 检测 Owner 变化 → `OnOwnerChanged`；`ZOwnerProbeComponent` 将 cell(6,6) tank SetOwner 为 American；测试断言新 owner +6）。仍缺：类型绑定、引擎过滤、Projectile 非引爆销毁清理、SuperWeapon generation。

## 1. 目标与层级

| 层 | 用途 | 生命周期 | 当前状态 |
|---|---|---|---|
| L1 全局模块 `[OreoExtension]` | 场景/帧/逻辑全局事件、跨对象规则（如现有 Shield/Projectile 组件） | 运行期单例 | 已实现 |
| L2 类型级绑定 | 声明“某类 Techno / Warhead / ProjectileType / SuperWeaponType 应自动挂载某脚本或使用某配置” | 由规则/类型决定 | 未实现（当前 `[OreoHookBinding]` 只过滤 Hook ID） |
| L3 实例级 Scriptable | 附着到具体 handle 的脚本实例，拥有独立状态与生命周期回调 | 随 handle 创建/销毁/转换 | 未实现 |

现有 Hook 1–23 与 Host API 是 L3 的底层载体：引擎已按对象/帧调用 Hook，C# SDK 可在其之上实现实例路由；引擎侧再逐步下沉 type/Object 级过滤以降低开销。

## 2. 标识与句柄

- **Techno / Anim / Bullet**：沿用已有稳定句柄 `stable_id`（Hook payload 的 `subject`）。
- **SuperWeapon 实例**：当前 `SuperWeaponLaunch` 只有 house 作用域；实例身份定义为 `(house_index, superweapon_type_index, generation)`，generation 在超级武器实例被重建/重置时递增；引擎需提供查询 API（或至少 Hook payload 补充 `sw_type_index`/`generation`）。
- **Projectile/Bullet**：以 Bullet 的 `stable_id` 为准；`ProjectileFrame`/`Launch` 使用同一或关联子 ID（需在 ABI 文档明确映射）。
- **实例键**：SDK 侧 `ScriptInstanceKey { owner_kind, handle, script_id }`；同一 handle 可挂多个不同 `script_id`，顺序按 `script_id` 稳定排序。

## 3. 绑定与创建/销毁

### 3.1 L2 类型级绑定（MVP 可先 SDK 侧模拟）

```csharp
[OreoTypeBinding(ObjectCategory.Techno, "MTNK", typeof(ShieldScript))]
```

- 自动挂载时机：对象完成 Put/reveal（Hook 4/14）后，若类型匹配且尚未挂载，则创建实例并调用 `Awake` → `Start`；
- 显式挂载：`context.AttachScript<T>(handle)` 返回实例 id；重复 Attach 同 `script_id` 视为幂等/拒绝（明确二选一，建议幂等返回已有 id）；
- 卸载：`context.DetachScript<T>(handle)` 调用 `OnDestroy` 并移除。

### 3.2 实例生命周期回调

```csharp
public abstract class OreoScript : OreoExtensionBase
{
    public ulong Handle { get; internal set; }
    public virtual void OnAwake();
    public virtual void OnStart();
    public virtual void OnUpdate(long frame);
    public virtual void OnLateUpdate(long frame);
    public virtual void OnPut();
    public virtual void OnRemove();
    public virtual void OnConvert(ulong oldType, ulong newType);
    public virtual void OnOwnerChanged(long oldHouse, long newHouse);
}
```

- `OnPut`/`OnRemove` 与引擎 Hook 4/5、14/15 对齐；
- 转换（Convert）：默认保留实例状态并调用 `OnConvert`；若新类型未绑定该脚本，可选策略 `KeepOrDestroy`（MVP 默认保留，显式 `[OreoTypeBinding(RemoveOnConvert = true)]` 可销毁）；
- 所有者变化：保留实例，调用 `OnOwnerChanged`；存档中的 house ref 需按规则重映射；
- 对象移除/销毁：先 `OnRemove`/`OnDestroy`，再清理实例状态；禁止在回调中对同一 handle 重复 Remove。

### 3.3 SuperWeapon / Projectile 实例

- SuperWeapon：实例随 `(house, sw_type)` 的超级武器条目存在；创建时 `OnAwake`；发射 `Launch` 时触发实例 `OnLaunch`；房屋失去/重建时按 generation 重建；
- Projectile/Bullet：`Launch` 完成后创建（或首帧首次见到时 lazy 创建），`OnUpdate` 对应 `ProjectileFrame`/`BulletUpdate`；命中/失效/销毁时 `OnDestroy`；
- 若引擎暂时无法提供 SuperWeapon 实例查询，MVP 先在 SDK 侧用 `SuperWeaponLaunch` 事件 + `House` 查询维护轻量 generation。

## 4. 状态、存档与哈希

- 每个实例的 `[SaveField]` 状态按 `(script_id, owner_kind, handle)` 的稳定排序写入扩展状态；不要依赖字典遍历顺序；
- 存档恢复：先恢复全局组件状态，再按对象 Put/重建顺序重新绑定实例；已不存在的 handle 状态丢弃并记日志；
- 哈希：实例键 + 序列化字段进入 `state_hash`，与现有 `ext_modules`/`ext_native` 状态合并；禁止包含指针、时间戳、非确定随机数；
- 转换/所有权变化：实例键的 handle 不变（Techno 稳定 id 跨 Convert 保留），只更新绑定表与实例状态；SuperWeapon generation 变化时旧实例状态丢弃。

## 5. 确定性顺序与错误隔离

- 每帧实例更新顺序：按引擎 Hook 的访问顺序（对象遍历/LogicVector 顺序），同一对象内按 `script_id` 升序；
- 类型级自动挂载顺序：按 `(OreoTypeBinding 声明顺序/脚本 id)` 稳定排序；
- 回调抛异常：只禁用该实例（记录一次错误，后续该实例回调跳过），不影响其它实例与全局组件；可配置 `FaultPolicy`（MVP：DisableInstance）。

## 6. 与现有 ABI 的衔接（MVP 与后续）

### MVP（无需新增 ABI，SDK 侧实现）

- 复用 Hook 4/5/14/15/6/7/10/11/22/23；
- SDK 维护 `Dictionary<ScriptInstanceKey, OreoScript>`，在 `OnObjectCreated`/`OnTechnoPut` 等回调中自动挂载与清理；
- `context` 提供 `AttachScript`/`DetachScript`/`FindScript`/`HandlesOf<T>`；
- 状态并入现有组件的 `WriteState`/`ReadState`（每组件一个实例表）。

### 后续（引擎侧下沉）

- `OreoRuntimeDescriptor` 增加类型绑定表（category + type name/handle + script id），引擎在 Hook 分发前即可按 `subject` 类型过滤，避免所有组件手动过滤；
- Hook payload 补充 SuperWeapon 实例字段（`sw_type_index`, `generation`）与 Projectile/Bullet handle 映射；
- 提供实例级订阅 API（attach/detach 不依赖全局 Hook 广播）。

## 7. 垂直切片验收计划

1. **Techno 脚本**：给特定 `MTNK` 挂 `ShieldScript`，验证创建/更新/移除、存档重载、Convert 保留；
2. **Projectile 脚本**：给特定弹体挂飞行脚本，验证 `Launch` → `ProjectileFrame` → 命中销毁；
3. **SuperWeapon 脚本**：在某 house 的超级武器实例上挂脚本，验证 Launch + 实例状态；
4. **确定性**：同 seed 两次运行 state_hash 相同；存档读档后继续运行 hash 一致；
5. **故障隔离**：单实例异常不影响其它实例与全局组件。

## 8. 待决策问题

- SuperWeapon 实例 identity 是 `(house, sw_type)` 还是原生指针/index；generation 由谁递增；
- Convert 时是保留实例状态还是重建（默认保留，需与 DP 行为对照）；
- `AttachScript` 重复挂载策略（幂等 vs 报错）；
- 类型绑定写在 manifest、组件代码还是规则 INI 扩展；
- 实例状态存储布局（集中表 vs 每对象块）及其对 `Seldom` 大小/性能的影响。

> **Round61 canonical errata（2026-12-20，历史注记）**：以下 Round8–Round24 增补/剩余项中的 `D19 ENV`、`D19 仍 PARTIAL/ENV`、`D19 环境` 均为当时（2026-12-18）口径，**已撤销**。Round57/61 查明所谓“缺 48 条编译期源资产”是 `HEAD` 中 tracked 的真实 blob 仅被 sparse-checkout/skip-worktree 隐藏；Round57 已恢复真实资产并构建/启动真实 `vera20k.exe`，Round58–60 已用 `-SPAWN -NOAUDIO` 在真实客户端跑 180 帧扩展 E2E（自动加载/执行多类 C# pack）。**D19 现为 PARTIAL，仅 Hook 2 `ScenarioStart`/Hook 3 `ScenarioEnd` 的 schema/callsite/生命周期/确定性测试语义仍 OPEN；D1/D12 = PARTIAL（Round60 Phase B1 headless 真实 Rust 类型完成，真实 app GPU/输入接线为 R61 进行中）；D3 PARTIAL；D4 WAIVED（Round60 全量 6544 passed / 11 WAIVED failed / 605 ignored = 7160 total）。** 历史测试数字（6479–6484 等）仅作当轮记录。canonical 见 [DEVIATIONS.md](<I:/vera/DEVIATIONS.md>) 顶部“⚠ 更正（Round 61）”块与 [ledger-correction-r61-2026-12-20.md](<I:/vera/docs/acceptance-history/ledger-correction-r61-2026-12-20.md>)。

> Round 8 增补：L2 类型绑定 MVP 已接入——只读属性 `OreoProperty.TypeNameHash = 26`（engine FNV-1a 64 位 of interned 类型名）；SDK `ScriptManager.HashTypeName`/`BindType(typeName, factory)`/`SyncTypeBindings(handle, hash, context)`；`TypeBindingProbeComponent` 绑定 "GRIZ" 并在 TechnoUpdate 读取 TypeNameHash 后自动挂载/更新；`type_binding_auto_attach_by_type_name` 验证 2 GRIZ + 1 MTNK 仅 GRIZ 获脚本并支付 11（共 22）。仍缺引擎级类型过滤/订阅表、生成器 `[OreoTypeBinding]` 声明、SuperWeapon generation、Projectile 非引爆清理。

> Round 10 增补：Projectile 非引爆清理已接入——`retire_non_entity_object` 的 Projectile 分支在 unregister 前派发 Hook 5 `ObjectDestroyed`；`ProjectileScriptDemoComponent` 绑定 `HookObjectDestroyed` 并在 `OnObjectDestroyed` 调 `RemoveAll`（若已由 BulletDetonate 清理则 no-op）；`projectile_non_detonation_cleanup` 验证首帧 +3 后直接 retire bullet → OnRemove +2（总 5），bullet 入 pending delete；原引爆测试仍 +5。仍缺：引擎级类型过滤/订阅表、生成器 `[OreoTypeBinding]` 声明、SuperWeapon generation。

> Round 12（2026-12-17，P0 性能结构整改）：
> - `ScriptManager` 改为按 handle 分桶索引（`Dictionary<ulong, HandleEntry>`；每桶 `Attached`/`Pending` 用 `SortedDictionary<string, ...>` 按 `ScriptId` 序数排序），`Find<T>`/`Update`/`ObserveType`/`ObserveOwner`/`Launch`/`Convert`/`RemoveAll` 只访问该 handle 的桶，不再扫描整表或拼接 `"{handle:x16}:"` 前缀。
> - 移除每个对象 Update 中的 `SaveState()` 比较/回写与 Base64 `[SaveField] string ScriptState`。`OreoExtensionBase` 新增 `OnSaveState(BinaryWriter)`/`OnLoadState(BinaryReader)`；生成器在 `[SaveField]` 读写之后调用它们；`ScriptDemoComponent`/`ProjectileScriptDemoComponent` 仅在真实保存/加载边界序列化 `ScriptManager`。
> - `ScriptManager` 二进制状态 v3 同时写入 attached 与 pending 条目（按 handle、script id 排序），仍可读 v1/v2；pending 在对应脚本首次 Attach 时应用。
> - 因组件 OEX1 状态布局从 `[SaveField] string ScriptState` 改为二进制，`ScriptDemoComponent`/`ProjectileScriptDemoComponent` 的组件版本升至 `1.1.0`；旧 1.0.0 存档在加载时按组件版本不匹配安全拒绝（原型阶段不做迁移）。
> - 影响与证据：`build-and-test.ps1` 全绿；`test-engine.ps1 -Full` 全绿（Pack.All 21、全量 **6477 passed / 11 baseline failed / 605 ignored**）；新增 `bench-scripts.ps1`/`artifacts/bench-scripts.txt`（ScriptsDemo，release，16→48 MTNK）：tick 52.7→149.9 µs/tick，`state_bytes` 1043→2323 B，单次保存边界序列化 22.7→26.9 µs，随规模近似线性。
> - Round 13 起 fresh runtime 读档恢复已由脚本工厂覆盖（见下）；引擎级过滤/订阅表、`[OreoTypeBinding]` 声明、SuperWeapon generation 仍未实现。

> Round 13（2026-12-17 晚，追加评审整改）：
> - **ReadState reconcile**：`ReadState` 先清 pending，再更新同 `(handle, ScriptId)` 活实例，最后静默移除不在读入状态内的 stale Attached（不调用 `OnRemove`、无副作用）；已有 Attached 但不在存档中的实例（rollback/重放/热加载残留）被清理，回滚后的立即 state 字节与目标旧态一致。
> - **fresh-runtime 脚本工厂**：新增 `ScriptManager.BindScript(string scriptId, Func<OreoScript> factory)` 与 `BindScript<T>(string)`；`ReadState(reader, context)` 对存档 attached 条目若活实例不存在则通过工厂实例化（`Handle` 设置、`ReadState` 恢复字节、传 context 调 `OnAttach`）；缺工厂时才进入 pending。`ScriptsDemo` 在 `OnRegister` 注册 Counter/Faulty/SuperWeapon 工厂，`ProjectileScriptDemoComponent` 注册 Projectile 工厂；SuperWeapon/Projectile 实例不再依赖后续 Hook 重挂。`OnLoadState(reader)` 传入组件 `_context`。
> - 直接校验 `artifacts/script-state-check` 覆盖 factory restore/pending/reconcile（`PASS factory/pending/reconcile roundtrip bytes=68`，且 stale reconcile 不调用 `OnRemove`）；引擎新增 `script_state_load_reconciles_stale_attached`（旧态→额外 tank 新 attach→加载旧态字节相等→重放一 tick 与原始后续状态字节一致；`test-engine.ps1` 增加步骤）；脚本专项测试 7 个 + type-binding 1 个通过；全量 **6478 passed / 11 baseline failed / 605 ignored**；`bench-scripts.ps1` 复测 16→48 MTNK：tick 59.5→156.6 µs/tick、state 1043→2323B、保存边界 15.2→26.0 µs。
> - 剩余：引擎级按类型过滤/订阅表、生成器 `[OreoTypeBinding]` 声明、SuperWeapon generation、真实场景垂直切片与 D3/D4 环境回归；D20 v0 契约等待产品确认。
> - **引擎级过滤/订阅评估（Round 13，暂不实施）**：当前 `TypeBindingProbeComponent` 每对象 Update 读 `TypeNameHash` 后由 SDK 扫描 `_typeBindings`，规模上仍线性且所有 Hook 广播；下沉方案需要 `OreoRuntimeDescriptor`/schema 增加类型绑定表（category + type hash/handle + script id + factory/script id 映射）与引擎在 `dispatch_subject_hook` 前按 subject 类型过滤，并与 SuperWeapon generation 身份/Launch payload 一并设计（否则只过滤 Techno 类型仍有缺口）。这会扩展 ABI 并把 SDK 扫描表固化进 ABI，评审建议在垂直切片验证语义后再评估；本轮不实施，列为后续 P1。

> Round 14（2026-12-17 晚，脚本垂直切片）：
> - **TypeBinding 实例持久化**：`TypeBindingProbeComponent` 组件版本升至 1.1.0，`OnRegister` 注册 `TypeBoundScript` 工厂；`OnSaveState`/`OnLoadState` 持久化其 `ScriptManager`；`TypeBoundScript` 持久化 `_updates`；`type_binding_auto_attach_by_type_name` 保持通过。
> - **GameSnapshot 保存/恢复/重放切片**：新增 `script_snapshot_replay_with_type_binding`（`test-engine.ps1` 步骤）：Russian MTNK + GRIZ → CounterScript 第 3 次更新各 +10、TypeBoundScript 首帧 +11、FaultyScript 故障隔离；2 tick 后 `GameSnapshot::save`，再推进 1 tick 得 `state3`；用生产等价路径 `GameSnapshot::load_validated` 恢复（内部 `deserialize_admitted` 调用 `load_state_bytes`），断言扩展状态字节==`state2`、credits 恢复；重放 1 tick 后扩展状态字节==`state3`、credits 一致。
> - **测试假阳性修正**：既有 `runs_real_frames_with_native_hooks_and_state_hash` 原先使用 `GameSnapshot::load`（`load_unchecked`），不恢复 native 扩展状态，断言因原 sim 未变而空过；改为 `GameSnapshot::load_validated` + 实际 map_name 后恢复路径真正生效并通过。
> - **合成快照限制**：`rival_arena` 合成快照经 validated load 后需测试侧重同步 logic membership 才能 replay；全量 simulation `state_hash` 在重放后与原轨迹不一致（非扩展 turn-stream/cache 字段，D3/D4）；本切片的契约是扩展状态字节、脚本行为与 credits。真实零售/完整对局快照回归仍留 D3/D4。
> - 验证：`build-and-test.ps1` 全绿；`test-engine.ps1 -Full` 全绿（Pack.All 23、脚本专项 8 含 snapshot、type-binding 1；全量 **6479 passed / 11 baseline failed / 605 ignored**）；`bench-scripts.ps1` 复测 16→48 MTNK：tick 52.3→144.8 µs/tick、state 1059→2339B、保存边界 12.5→27.1 µs（单机波动，近线性）。

> Round 15（2026-12-17 深夜，垂直切片补 SuperWeapon 实例）：
> - `script_snapshot_replay_with_type_binding` 规则加入 `[SuperWeaponTypes] 0=TestSW`、American base_center=(20,20) 与 ready `SuperWeaponInstance`；`SuperWeaponProbeComponent` 首帧触发 LaunchSuperWeapon → Hook 13 → `SuperWeaponScript.OnLaunch` 向 American +7；2 tick 后 American 增量 11+7=18；snapshot → tick3 Russian counters +20 → `GameSnapshot::load_validated` 恢复（扩展状态字节=state2、credits 含 +18）→ 重放一 tick（扩展状态=state3、Russian+20/American+18）通过。
> - 验证：`test-engine.ps1 -Full` 全绿（Pack.All 23、脚本专项 8、type-binding 1；全量 **6479 passed / 11 baseline failed / 605 ignored**）；测试条目数不变（扩展现有 snapshot 测试）。剩余：Projectile 实例纳入同一 snapshot 切片、真实零售对局恢复、SuperWeapon generation。

> Round 16（2026-12-18，Projectile 实例纳入 GameSnapshot 垂直切片）：
> - 新增 `script_snapshot_projectile_replay`（`test-engine.ps1` 步骤）：Gun/Speed=1/Inviso=no，American MTNK(8,16) 对 Russian target(12,16)；tick1 FireProbe 开火、弹体在飞、ProjectileScript 首帧 +3；保存 state1 + snapshot；原始 tick2 得 state2（state1 != state2、不重复支付）；`GameSnapshot::load_validated` 恢复 state1/credits=3；测试侧重同步 logic membership 后重放一帧得 state2、credits 仍 3；state_hash 稳定；合成 arena 全量 state_hash 不复现属 D3/D4。
> - 验证：`test-engine.ps1 -Full` 全绿（Pack.All 24、脚本专项 9、type-binding 1；全量 **6480 passed / 11 baseline failed / 605 ignored**）；诊断时误改既有 `projectile_script_instance_frame` 规则已还原。

> Round 17（2026-12-18，最小引擎辅助类型过滤）：
> - 新增 `OreoTypeBindingAttribute(uint hookId, string typeName)`（单参默认 Hook 6）与 `OreoExtensionBase.AcceptsSubjectType(uint, ulong)`；生成器按属性计算类型名 FNV-1a 64-bit 哈希并生成 override，`FilterComponents(hookId, subjectTypeHash, comps)` 与 dispatch 传入 `call->Reserved0`。
> - engine `ext_native`：抽取 `type_name_hash` 并让 `host_get TypeNameHash(26)` 复用；`dispatch_subject_hook` 对 Hook 6/7 计算 subject interned type-name hash 写入 `OreoHookCall.Reserved0`（其余 Hook 为 0）；不改变 `OreoHookCall` 64B/ABI 尺寸；CoreCLR bridge 原样转发指针因此兼容。
> - `TypeBindingProbeComponent` 改用 `[OreoTypeBinding(OreoAbi.HookTechnoUpdate, "GRIZ")]`，移除 `TypeNameHash` Get 与 `SyncTypeBindings`/`BindType` 扫描，仅保留 owner 检查后 Find/Attach/Update；`ScriptManager.BindType`/`SyncTypeBindings` 作为 SDK fallback 保留。
> - 验证：`build-and-test.ps1` 全绿；`test-engine.ps1 -Full` 全绿（Pack.All 24、脚本专项 9、type-binding 1；`type_binding_auto_attach_by_type_name` 2 GRIZ+1 MTNK 仍 +22，证明 MTNK 被过滤、GRIZ 被放行；全量 **6480 passed / 11 baseline failed / 605 ignored**）；`bench-scripts.ps1` 重测 16→48 MTNK tick 51.7→141.4 µs/tick、state 1059→2339B、保存边界 12.6→25.45 µs。
> - 评估/剩余：descriptor/运行时级跳过未做（混合 pack 仍进 runtime 后按组件过滤）；Hook 10/11 Bullet/Anim 类型过滤未做；SuperWeapon generation 未做；真实零售回归 D3/D4。

> Round 18（2026-12-18，SuperWeapon generation 评估 + D19 i18n 恢复尝试）：
> - **SuperWeapon generation 试验/回退**：实现 `SuperWeaponInstance.generation`（grant 递增）、Hook 13 payload/SDK `Generation` 与 handle `(generation<<48)|...` 后，全量回归新增 2 个失败（6479/13）：`the_current_writer_layout_is_the_audited_migration_target`（layout 0x990D_9F3C→2691740127）与 `previous_factory_completion_bytes_migrate_without_a_factory_error`（UnsupportedTarget）。根因是新增序列化字段改变 snapshot layout，旧快照迁移链未覆盖；已完整回退，baseline 恢复 6480/11/605（7096 total）。结论：generation 必须先完成 D9 snapshot layout 迁移（新 layout 常量+旧快照缺失字段迁移），当前句柄保持 `(house<<32)|superType`。
> - **D19 环境**：从上游 `YuriPlanet/vera20k/src/i18n` 补齐 19 个非 rs 资产（21 文件/3.22MB）；client `cargo check` 失败点转移到 `build.rs font_coverage` 缺 `src/render/fonts`；字体大文件下载中止并清理半成品，D19 仍 PARTIAL/ENV。〔Round61 更正：该“缺资产/ENV”前提已撤销；真实资产在 HEAD tracked，Round57 恢复并真实构建/启动 vera20k.exe；D19 现 PARTIAL，仅 Hook2/3 语义 OPEN〕

> Round 21（2026-12-18，类型过滤类型哈希扩展到 Bullet Hooks 10/11）：
> - `ext_native::subject_type_name_hash` 扩展 Hook 10/11：通过 `sim.projectiles.get(subject).payload().projectile_type()` 解析 projectile type 并计算与 `host_get TypeNameHash`/`HashTypeName` 一致的 FNV-1a 64-bit；`dispatch_subject_hook` 将哈希写入 `OreoHookCall.Reserved0`，生成 `[OreoTypeBinding]` 过滤可用于 Bullet 类型。
> - `script_snapshot_projectile_replay` 新增断言：飞行中 bullet 的 Hook 10 哈希 == `type_name_hash("Shell")`；测试继续通过。
> - 验证：`test-engine.ps1 -Full` 全绿（6480 passed / 11 baseline failed / 605 ignored；`artifacts/engine-full-test.log` 已更新）；未新增测试条目；未改 C#/ABI。
> - 剩余：descriptor/运行时级跳过、Anim 8/9 类型哈希、SuperWeapon generation（需 D9 迁移）、D19 当时记 ENV〔Round61 更正：资产/环境前提已撤销；现 PARTIAL，仅 Hook2/3 语义 OPEN〕、D20 产品确认。

> Round 22（2026-12-18，类型过滤类型哈希扩展到 Anim Hooks 8/9）：
> - `subject_type_name_hash` 增加 Hook 8/9：`sim.substrate.anims.get(subject).map(|anim| type_name_hash(interner.resolve(anim.type_id())))`；`dispatch_subject_hook` 写入 `Reserved0`，类型哈希现覆盖 Techno 6/7、Anim 8/9、Bullet 10/11。
> - 新增常驻测试 `subject_type_hash_covers_anim_hooks`：`[Animations] 0=FIRE` + `[FIRE] End=20`、`spawn_anim_object` 后断言 Hook 8/9 哈希 == `type_name_hash("FIRE")`。
> - 验证：`test-engine.ps1 -Full` 全绿（Pack.All 25；全量 **6481 passed / 11 baseline failed / 605 ignored**，7097 total）；未改 C#/ABI。
> - 剩余：descriptor/运行时级跳过、SuperWeapon generation（需 D9 迁移）、D19 当时记 ENV〔Round61 更正：资产/环境前提已撤销；现 PARTIAL，仅 Hook2/3 语义 OPEN〕、D20 产品确认。

> Round 23（2026-12-18，runtime 级类型跳过 `oreo_ext_accepts_subject`）：
> - 生成器新增可选导出 `oreo_ext_accepts_subject(uint hookId, ulong typeNameHash) -> int`；按组件绑定汇总接受集合（任一未绑定 hook/无类型绑定组件则整 runtime 接受全部；否则仅匹配绑定的 FNV-1a 哈希）。ABI 结构/尺寸不变，无 SDK 扫描表。
> - `LoadedRuntime` 可选加载该符号；旧生成器/CoreCLR bridge 缺省回退逐组件过滤。`dispatch_subject_hook` 对 Hook 6..=11 在进入 runtime 前跳过不接受 subject 的 runtime。
> - 新增 `TypeOnlyDemo`/`Pack.TypeBindingOnly`（唯一 Hook 6 组件绑定 GRIZ，更新 +1 American credit）；`runtime_skip_type_bound_pack` 断言 MTNK 的 Hook 6 runtime 调用 0 / credits 0，GRIZ 进入 1 次 / credits +1。
> - 验证：`build-and-test.ps1` 全绿（8 NativeAOT packs + CoreCLR）；`test-engine.ps1 -Full` 全绿（Pack.All 26；全量 **6482 passed / 11 baseline failed / 605 ignored**，7098 total）。
> - 剩余：混合 pack 未绑定组件语义；CoreCLR bridge 可选导出转发；SuperWeapon generation 需 D9 迁移；D19 当时记 ENV〔Round61 更正：资产/环境前提已撤销；现 PARTIAL，仅 Hook2/3 语义 OPEN〕；D20 产品确认。

> Round 24（2026-12-18，SuperWeapon generation + D9 snapshot layout 迁移）：
> - `SuperWeaponInstance.generation: u32`（serde default）在 `apply_grant_state` inactive→active 时 `wrapping_add(1)`；重复 grant no-op、deactivate 保留；`grant_generation_increments_only_when_regranted` 断言首次 1、重复 1、re-grant 2。
> - Hook 13 payload/SDK 增 `Generation`（24→32B），`ScriptsDemo` handle 改为 `(generation<<48)|(house&0xFFFF)<<32|superType`；`ext_probe` 同步。Snapshot layout 从 `0x990D_9F3C` 迁移到 `0xA070_B1DF`：旧布局 `PRE_SUPERWEAPON_GENERATION` 与全部更早布局 `absent_fields` 追加 `("SuperWeaponInstance", ["generation"])`；迁移测试 11 passed / 3 baseline sav 失败。
> - 验证：`build-and-test.ps1` 全绿（8 packs + CoreCLR + probes）；`test-engine.ps1 -Full` 全绿（Pack.All 26；全量 **6483 passed / 11 baseline failed / 605 ignored**，7099 total）。
> - 剩余：混合 pack 未绑定组件语义、CoreCLR bridge 可选导出转发、真实零售对局；D19 当时记 ENV〔Round61 更正：资产/环境前提已撤销；现 PARTIAL，仅 Hook2/3 语义 OPEN〕；D20 产品确认。

> Round 25（2026-12-18，SuperWeapon generation previous-layout 迁移测试）：
> - 新增 `superweapon_generation_previous_layout_omits_field`：`superweapons` 中 generation=2 的当前快照解码保持 2；切到 `PRE_SUPERWEAPON_GENERATION` 后 `serialize_previous` 省略 generation，`deserialize_previous` 断言 `missing` 非空且 generation 回到默认 0。
> - `SuperWeaponInstance::set_generation_for_test`（cfg test/test-support）用于设置非零 generation；不改 C#/ABI。
> - 验证：`test-engine.ps1 -Full` 全绿（Pack.All 26；全量 **6484 passed / 11 baseline failed / 605 ignored**，7100 total）。

> Round 26（2026-12-18，generation>0 SuperWeaponScript 句柄分离测试）：
> - `SuperWeaponScript.OnLaunch` 支付 `7 * Launches`（首 launch 仍 +7）；扩展 `superweapon_script_instance_launch`：真实 gen0 首 launch +7，直接 Hook 13 gen0 二次总 +21（同实例 Launches=2），gen1 总 +28（新句柄新实例 Launches=1）；忽略 generation 的旧句柄会得到 +42，测试可区分。
> - 验证：`build-and-test.ps1` 全绿（8 packs + CoreCLR + probes）；`test-engine.ps1 -Full` 全绿（Pack.All 26；全量 **6484 passed / 11 baseline failed / 605 ignored**，7100 total）；未改 ABI/结构。

> Round 27（2026-12-18，Convert/Owner 纳入 GameSnapshot 重放切片）：
> - `script_snapshot_replay_with_type_binding` 增加 (5,5) 转换（ZConvertProbe → GRIZ，OnConvert +4 Russian）与 (6,6) 转移（ZOwnerProbe → American，OnOwnerChanged +6 American）两辆 Russian MTNK；转换后的 GRIZ 下一 tick 触发 TypeBoundScript +11 American；四辆 Counter 第 3 次 update 共 +40 Russian。
> - 快照前（2 tick）credits：Russian +4 / American +35（18 + 6 + 11）；原始 tick3 后 Russian +44 / American +35；`load_validated` 恢复 state2 与 credits +4/+35，重同步 membership 后重放 tick3 得 state3 相等 +44/+35，state_hash 稳定。
> - 验证：`test-engine.ps1 -Full` 全绿（Pack.All 26；全量 **6484 passed / 11 baseline failed / 605 ignored**，7100 total）；未改 C#/ABI。

> Round 28（2026-12-18，Remove 生命周期纳入 GameSnapshot 重放切片）：
> - `script_snapshot_replay_with_type_binding` 再增 (4,4) Russian MTNK 由 ZRemoveProbe 在 tick1 移除，CounterScript.OnRemove 支付 +5 Russian；快照前 credits Russian +9（convert 4 + remove 5）/ American +35；tick3 后 Russian +49 / American +35。
> - `load_validated` 恢复 state2 与 +9/+35，移除坦克不在恢复世界且 StateManager 无 stale 条目；重同步 membership 后重放 tick3 得 state3 相等 +49/+35，state_hash 稳定。
> - 验证：`test-engine.ps1 -Full` 全绿（Pack.All 26；全量 **6484 passed / 11 baseline failed / 605 ignored**，7100 total）；未改 C#/ABI。

> Round 30（2026-12-18，SuperWeapon generation=1 纳入 GameSnapshot 恢复断言）：
> - `script_snapshot_replay_with_type_binding` 的超级武器实例 `set_generation_for_test(1)`，脚本句柄为 `(1<<48)|...`；`load_validated` 恢复后断言 `restored.super_weapons...generation() == 1`，同时保持快照前 Russian +9/American +35、tick3 +49/+35、state2/state3 与 credits 全部一致。
> - 验证：`test-engine.ps1 -Full` 全绿（Pack.All 26；全量 **6484 passed / 11 baseline failed / 605 ignored**，7100 total）；未改 C#/ABI。

> Round 33（2026-12-18，CoreCLR 托管 facade `AcceptsSubject`）：
> - 生成器在 `OreoManagedEntry` 新增 `public static int AcceptsSubject(uint hookId, ulong typeNameHash)`，转发 `OreoExtAcceptsSubject`；CoreCLR 托管宿主可通过反射/托管调用获得与原生可选导出相同的 runtime 级接受结果。
> - `CoreClrHost` 断言 `accepts_subject(FrameEnd,0) -> 1`（Shield 无 binding 全接受；Projectile 绑定 FrameEnd 且无类型绑定）；`build-and-test.ps1` 全绿（CORECLR PROBES PASSED）；`test-engine.ps1 -Full` 全绿（6484/11/605，7100 total）。原生 bridge 仍未导出 optional symbol，引擎回退逐组件过滤。

> Round 34（2026-12-18，原生 CoreCLR bridge 转发 `oreo_ext_accepts_subject`）：
> - `ext-coreclr-bridge` 为每个 managed pack 可选加载 `OreoExtAcceptsSubject`（缺失 fallback None）；多 pack 聚合任一接受即 1，否则 0；导出 `#[no_mangle] oreo_ext_accepts_subject`（无 bridge fallback 1）。`OreoHookCall`/descriptor 未变。
> - 验证：`build-and-test.ps1` 重编译 bridge 全绿（bridge 多 pack 探针 ALL PROBES PASSED）；`test-engine.ps1 -Full` 全绿（Pack.All 26；全量 **6484 passed / 11 baseline failed / 605 ignored**，7100 total）。

> Round 41（2026-12-18，显式 `[OreoGlobal]` 类型范围契约）：
> - 新增 `OreoGlobalAttribute`：`[OreoGlobal(HookTechnoUpdate)]` 显式处理该 Hook 全部类型，无参=所有 Hook/全部类型。subject hooks 6..=11 上绑定但既无 `OreoGlobal` 又无 `OreoTypeBinding` 的组件由生成器报 `OREO001` 编译错误；不再隐式接受全部。
> - 生成器按显式声明生成 `IsHookBound`/capability mask/`AcceptsSubjectType`/`OreoExtAcceptsSubject`；混合 pack 与 runtime skip 语义只由显式声明决定。样例 `ScriptDemo`/probes/`ProjectileComponent`/`ShieldComponent` 等补 `[OreoGlobal]`，`TypeBindingProbe`/`TypeOnlyProbe` 保持 GRIZ 类型绑定。
> - 验证：临时坏样例触发 `OREO001` 并清理；`build-and-test.ps1` 全绿；`test-engine.ps1 -Full` 全绿（6484/11/605，7100 total）。

---

## Round 42（2026-12-18）：D20 1C 最终写语义（取代早期 staged overlay 设计）

- 用户确认 **1C**：回调内 `Get` 始终读只读世界的权威真值，**不做 staged overlay**；Host 写操作仅入队并返回 accepted receipt（写 Action/Modify 回执 `1`、Log 立即返回值；Set 状态 0），不返回投影 Health/credits/raw mission/type、provisional token 或真实 handle。
- 固定提交点：当前 Hook 通知（全部 runtime/组件回调）返回后，在安全点执行 FIFO drain；下一 Hook/下一对象/下一 tick 及后续引擎 AI 看到提交结果。嵌套 Hook 有独立 SafeFrame。`CreateObject`/`Modify` 的真实 id/handle 只在 drain 绑定，后续阶段观察/使用。
- 多步写→读→再写：拆成明确阶段（当前默认下一 Hook 或下一 tick；不新增同步 post-commit Hook/ABI；预览须独立 Preview API）。
- 代码/测试：`ext_native.rs` 移除 staged/provisional 机制；`deferred_commit_contract_v0`、`safe_dispatch_nested_deferred_commit`、ActionProbe/SafeDispatch 探针迁移并通过 `build-and-test` 与 `test-engine -Full`。

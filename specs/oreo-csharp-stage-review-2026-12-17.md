# Oreo C# 原生扩展层 — 阶段进展评审（2026-12-17）

> 评审范围：截至 2026-12-17 的工作区状态；代码、`DEVIATIONS.md`、`NIGHTLY-ACCEPTANCE.md`、`specs/` 设计文档及现有测试/基准产物。
> 说明：本次为代码与产物审阅，**未重新独立运行全量测试**。最新 `artifacts/engine-full-test.log` 为 **6476 passed / 11 failed / 605 ignored**；11 个失败仍是已知快照/夹具基线（D4）。
> 性质：方向与阶段进度评审，不替代偏差账本的验收状态。

## 1. 总体结论

**主线方向正确且已明显收敛。** 本轮已经把上一轮指出的主要方向性问题处理到位：

- D14：Host 写入改为回调期间只读 + 入队 + 回调后安全点 drain，`CURRENT_WORLD` 改为只读 `*const Simulation`；嵌套/越界/跨线程/队列一致性有测试。
- D15：并行门控从“任何 runtime 都串行”改为按 capability/Hook 绑定精确判断；`FrameOnly` 保持并行，`TechnoUpdate` 才串行，并有性能探针。
- 19/19 Action 都有真实引擎帧断言；D2、D5、D13 关闭，独立 `modify` 回调和 80 字节 HostApi 已同步。
- 实例级脚本从设计草案走到 SDK MVP：Techno/Projectile/SuperWeapon/Convert/Owner/Remove、类型绑定、状态恢复、故障隔离均有测试。
- UI 已按复核意见冻结独立 `UiFramework`/`UiSoftwareRenderer` 原型，新增 `specs/ui-integration.md` 设计，正式方向改为复用 Oreo 现有 UI/渲染/输入。
- 跨后端基准已建立，NativeAOT/CoreCLR/Rust native/TS wasm/Rust wasm/Lua 有同一全局帧 workload 的发布版数据。

**当前阶段判断：可验收的可行性原型，不是可以按“最终实现”继续扩面的状态。** 下一步应优先清理性能/语义/文档债，而不是继续新增 Hook、Action、UI 或平台分发功能。

## 2. 关于 `ScriptState` / Base64 的意图确认

### 2.1 结论

根据代码、注释、设计草案与测试判断：**这是 SDK 实例脚本 MVP 的持久化适配方案，是明知范围受限的功能性 shortcut；不是“为了测性能而写的压测代码”，也不是 Base64 用法上的笔误。** 但它当前确实被放进了正常更新循环，因此是**必须整改的规模性技术债**，不能作为最终设计保留。

### 2.2 证据

- `specs/script-instance-model.md` 明确写“状态：设计草案 + SDK Techno 实例 MVP”“MVP 已落地”“MVP（无需新增 ABI，SDK 侧实现）”；`DEVIATIONS.md` D18 标 `PARTIAL`。
- `ScriptManager` 的状态是二进制格式；组件通过 `[SaveField] string ScriptState` 持久化，故在 MVP 中把二进制状态用 Base64 装进字符串字段，以便现有生成器/`WriteState` 直接保存。
- `ScriptDemoComponent.cs` 的注释明确说明：“A generated ReadState writes ScriptState directly; if it differs from the live manager state, apply the loaded instance state.” 这说明在每次更新时比较 `ScriptState` 与 `_scripts.SaveState()`，是为了在没有自定义保存/加载回调的 MVP 中检测读档后状态并同步。
- 测试 `script_instance_state_persists_and_restores` 验证的是功能状态恢复/字节一致，不是脚本路径性能。
- 性能基准 `BenchAuraComponent` / `bench-backends` 使用全局 `FrameEnd` 遍历，不是 `ScriptManager` 路径，因此不能用这些基准证明脚本实现已经过性能验证。

### 2.3 但当前实现仍有明确问题

- `ScriptDemoComponent.OnTechnoUpdate` 每个对象更新都调用 `_scripts.SaveState()`（比较一次、结束回写一次）；`ProjectileScriptDemoComponent` 同样存在该模式。`SaveState()` 会序列化整张 `ScriptManager` 状态表并做 Base64，而 `_scripts` 是该组件所有对象的全局表，规模增长时接近 O(N²)。
- `Find`、`Update`、`ObserveType`、`ObserveOwner` 均用 `"{handle:x16}:"` 字符串前缀遍历整张 `SortedDictionary`，同样是热路径 O(N²) 风险。
- 这里 Base64 只是表象；即使换成直接字节序列化，也不应在每个对象的 Update 中全量保存。**正确做法是把序列化移动到真正的保存/哈希边界，并用按 handle 的索引替代全表扫描。**

### 2.4 整改建议

1. 增加生成器支持的保存/加载钩子（如 `OnSaveState`/`OnLoadState`）或直接支持脚本管理器状态字段，只在保存/哈希时序列化当前状态。
2. 读档后只在 load 回调一次性应用 `ScriptState`，不要在每次 Update 中比较字符串。
3. 只有在确认引擎每帧计算 `state_hash` 时，才在哈希边界按组件/运行时序列化一次；不能按对象触发全量序列化。
4. 若仍需字符串载体，只在保存边界 Base64 编码；长期更建议生成代码直接写二进制字节。
5. `ScriptManager` 按 handle 分桶索引，避免每对象全表扫描；用脚本路径补一个真实规模基准。

## 3. 仍存在的关键风险/OPEN-PARTIAL

| 优先级 | 项目 | 评审意见 |
|---|---|---|
| P0 | 脚本 MVP 热路径序列化/索引（D18 延伸） | 如上节；功能正确但不可规模化，需在继续补脚本功能前修性能结构。 |
| P0/P1 | safe-dispatch 的延迟语义与 D20 投影精度 | 目前回调内写入入队、回调后 drain；Damage/SetMission/Modify/CreateObject/Convert 的同回调读回仍是近似。要明确这是产品语义并写进 SDK 契约，或继续精确化；不能只标 D14 关闭而忽略用户可见差异。 |
| P1 | Hook 2/3 `ScenarioStart`/`ScenarioEnd`（D19） | 因 client crate 缺 `src/i18n/vera20k.en.ini` 而从 schema 移除，标记为“延后关闭”并不等于功能完成；对真实 mod 的生命周期仍是缺口，应由 ENV 转回 OPEN/PARTIAL，完整环境接回。 |
| P1 | 实例脚本仍是 SDK 侧 MVP（D18） | 类型绑定通过 `TypeNameHash` 轮询和 SDK 扫描实现；没有引擎级对象/类型过滤订阅表；SuperWeapon 句柄是 `(house<<32)|superType`，缺 generation；`OreoScript` 生命周期尚未完整覆盖 DP（Awake/Start/Put 等）。 |
| P1 | Hook 时序和 payload（D7/D8） | `TechnoFireAt` admission 后、`ObjectCreated` reveal、Logic 边界等仍是原型语义；`Launch` 输入缺 wasm `ProjectileSpec` 的 data/flags/origin。需要在实际依赖之前钉死。 |
| P1 | 真实对局/存档回归（D3/D4） | 目前只有合成真实帧；无零售资产/完整对局验证；11 个基线失败已归因上游夹具，但不能作为最终可接受状态。 |
| P1 | UI（D1/D12） | 设计已写 `ui-integration.md`，独立 UI 栈已冻结；但真实 Oreo `[VeraUI]`/GPU/输入接入尚未开始，仍是未完成项。 |
| P2 | 性能基准适用范围 | `bench-backends` 是 16 MTNK、300 tick、全局 FrameEnd workload 的微基准；只说明相对合理（NativeAOT/Rust native 约 18–19ms，CoreCLR 约 21.5ms，TS/Rust wasm 约 38–40ms，Lua 约 82.8ms），不能推出逐对象 Hook、脚本或 20k 单位的性能。`bench-gating` 也需注明 debug 构建与场景参数。 |
| P2 | 公共命名与抽象（D16/D17） | 公共 API 仍大量 `Oreo*`，本轮又新增 `OreoScript`/`ScriptManager`；命名仍待定。`GameObject`/协程/`OnRender` 已降级为 preview helper，但仍在 SDK 中，不应继续扩展。 |
| P2 | 文档一致性 | `NIGHTLY-ACCEPTANCE.md` 仍保留旧 Round 41 表格、`host_api` 72 字节、D1–D18 标题、6475 与最新 6476 不一致；`DEVIATIONS.md` 顶部更新时间停在 P1 Round 7；大量追加日志难以作为当前状态单一来源。 |

## 4. 下一步建议

1. **先修 D18 脚本路径性能结构**：按 handle 索引、移除 Update 中 `SaveState()`/Base64 全量同步、把实例状态序列化接到真正保存/哈希边界；随后补脚本路径基准。
2. **对 D20 做产品决策**：接受并文档化“回调内写入延迟生效、读回为 staged”，或明确哪些投影必须精确；不要把近似语义当成最终契约。
3. **停止继续扩 API 面**：优先完成一个真实垂直切片（实例脚本 + 类型绑定 + 存读档 + 真实场景）并验证；Hook 2/3 在完整环境恢复。
4. **引擎级绑定下沉再评估**：SDK MVP 验证语义后，再把类型/对象过滤和 SuperWeapon generation 移入引擎；避免过早把 SDK 扫描表固化为 ABI。
5. **清理验收文档**：合并为“当前状态/证据/偏差”单一摘要，历史轮次移附录；否则后续评审会被旧数字和旧结论误导。
6. **命名决策**：在继续加入公共类型前确定项目名，至少冻结新的 `Oreo*` 公共 API。

## 5. 相关证据

- 偏差：`DEVIATIONS.md`（D14/D15/D18/D19/D20、D1、D3/D4）
- 验收：`NIGHTLY-ACCEPTANCE.md`；`artifacts/engine-full-test.log`
- 脚本设计：`specs/script-instance-model.md`；实现：`extensions/src/Oreo.Extensions.Sdk/ScriptInstance.cs`
- 脚本示例：`extensions/samples/ScriptsDemo/`
- 重入 RFC：`specs/reentrancy-safety-rfc.md`
- UI 设计：`specs/ui-integration.md`
- 基准：`bench-backends.ps1`、`artifacts/bench-backends.txt`、`bench-gating.ps1`、`artifacts/bench-gating.txt`
- 上一轮方向复核：`specs/oreo-csharp-direction-review.md`

---

## 6. Round 12 复核（2026-12-17 晚）

本轮针对上一份评审的 P0 整改已经落地，整体判断从“有规模性性能问题”更新为“**脚本热路径结构性问题已修复，进入可继续做垂直切片的 MVP 状态；仍有 fresh-runtime 恢复等明确边界**”。

### 6.1 已确认整改

- `ScriptManager` 改为 `Dictionary<ulong, HandleEntry>` 分桶；`Find/Update/ObserveType/ObserveOwner/Launch/Convert/RemoveAll` 只访问目标 handle 桶，桶内按 `ScriptId` 序数稳定排序。
- `OreoExtensionBase` 新增 `OnSaveState`/`OnLoadState`；生成器在 `[SaveField]` 读写之后调用。
- `ScriptsDemo`/`ProjectileScriptDemoComponent` 移除每个对象 Update 中的 `SaveState()` 比较/回写与 Base64 `ScriptState` 字段，改为在真实保存/加载边界写二进制 v3（attached+pending），保留 v1/v2 读取。
- `bench-scripts.ps1`（release，16→48 MTNK，30 tick）实测：tick 52.7→149.9 µs/tick（约 2.85×），保存边界单次 22.7→26.9 µs，state 1043→2323 B；当前热路径不再表现为 O(N²) 扫描/序列化结构。
- D20 已按产品 v0 决策文档化 staged write semantics 并新增 `staged_readback_contract_v0`；D19 从错误 CLOSED 纠正为 PARTIAL（Hook 2/3 仍缺）。
- `NIGHTLY-ACCEPTANCE.md`/`DEVIATIONS.md` 做了当前状态与历史归档拆分；最新全量测试产物为 **6477 passed / 11 known baseline failed / 605 ignored**。

### 6.2 本轮仍发现的问题

1. **P1：`ScriptManager.ReadState` 不会清除已有的 Attached 实例。**  
   当前只执行 `ClearPending()`，对已 attach、但不在读入存档中的脚本不做清理；若在已运行 runtime 上加载旧状态（rollback/重放/热加载），这些 stale 脚本实例和状态会保留。建议在 ReadState 前把既有 Attached 全部转为/清为空（或定义明确的 reconcile 策略），并补“保存状态 → 额外 attach 脚本 → 加载旧状态”的回归测试。  
   相关文件：`extensions/src/Oreo.Extensions.Sdk/ScriptInstance.cs` 的 `ReadState`。

2. **P1：fresh runtime 的实例恢复仍未完成。**  
   pending 机制目前只保存字节；真正恢复仍依赖组件通过生命周期重新 attach（`CounterScript` 等在 Update 自动 attach）。SuperWeapon/Projectile 等脚本如果在读档后没有被再次 hook 到，实例不会恢复；需要脚本工厂/实例注册表或明确保存 script type metadata 并主动实例化。`specs/script-instance-model.md` 已将其列为 D18 后续，但这是 save/load 语义闭环的一部分，建议在宣称实例脚本可归档前解决。

3. **P1：引擎级类型过滤/订阅表仍未实现。**  
   类型绑定仍由 SDK 在 Update 中读取 `TypeNameHash` 后扫描 `_typeBindings`/为各 handle 自动 attach；引擎仍广播所有 Hook。已满足 MVP 语义，但规模化和后续真实 script 集合仍需引擎侧过滤/订阅表。

4. **P2：D15 历史数字在 `DEVIATIONS.md` 与当前 `bench-gating` 数据不一致。**  
   当前 `artifacts/bench-gating.txt`/`NIGHTLY-ACCEPTANCE.md` 为 none 36.20 / frame-only 39.41 / techno-update 79.44 ms（本轮复测），`DEVIATIONS.md` D15 行仍记录旧的 32.81 / 32.78 / 69.63 ms；历史值可保留但需标明“历史”，避免读者误当当前数据。

5. **P2：D20 v0 契约需确认是产品接受而非仅实现侧单方面决定。**  
   契约本身清楚且新增了测试；如果用户确认接受“回调内写入延迟、读回近似”的 v0 语义，则可保持 PARTIAL 按需精确化；否则应把它提升为待决问题而非既成产品决策。

6. **未变化的大项**：D1 真实 UI 集成、D3/D4 真实零售/基线、D10 CoreCLR 平台、D16 抽象清理、D17 命名均仍按账本保留。当前应继续做脚本垂直切片和恢复闭环，而不是新增平台面。

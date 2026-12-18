# Oreo C# 扩展层 — 当前验收状态

更新时间：2026-12-16（Follow-up Round 24）
工作区：`I:\vera`
偏差结构化账本：`I:\vera\DEVIATIONS.md`（D1–D18；每轮核对并更新，验收结论引用其中 `OPEN`/`PARTIAL` 条目）

## 1. 一句话状态

M0 seed 已升级为可用的原生扩展 Host/配置发现/实例脚本原型；**schema 包含 21 个 Hook（2 `ScenarioStart`/3 `ScenarioEnd` 延后并记入 `deferred_hooks`；其余 21 个均有引擎调用点且具备 world 上下文）**；C# SDK/生成器、Host API（`OreoHostApi` 80 字节：Get 16 项（含 TypeNameHash）/ Set 6 项 / 全部 19 个 Action / 独立 `modify` 回调带 source/group）、Hook capability mask 精确并行门控、实例级 Script MVP（Techno/Convert/Owner/Remove/Projectile/SuperWeapon、状态恢复、故障隔离）、CoreCLR host + native bridge + 多 pack + 自动分发布局选择、`Mods/` 自动发现、M3 UI 预览原型均已落地，并由 `build-and-test.ps1`、`test-engine.ps1`、`package-selfcontained.ps1`、`bench-gating.ps1` 持续验证。

仍未完成的关键项：UI 尚未接入 Oreo 实际 `[VeraUI]`/GPU draw pass/输入路由（`specs/ui-integration.md` 设计草案已就绪，独立 UI 栈已冻结）；`WorldGuard` raw pointer/`&mut` 别名 UB 未从借用模型消除（D14）；实例脚本缺类型绑定、引擎侧过滤、SuperWeapon generation、Projectile 非引爆清理（D18）；`Mods/` 自动发现与分发布局自动选择已验证但完整 app 启动流程/错误回退未验证（D6）；部分 Hook 时序/Launch payload 仍为原型（D7/D8）；完整 7070+ 测试仍有 11 个已知快照/夹具基线失败（D4）；真实零售对局/存档回归（D3）；公共命名待定（D17）。

### 最新验收状态（Round 11 综合验证 / P4 收口）

| 项目 | 状态 | 证据 |
|---|---|---|
| 构建/探针/ABI | 通过 | `build-and-test.ps1` → `ALL BUILD AND PROBE CHECKS PASSED`；7 个 NativeAOT 包；Host API ABI 80；Get 16 项（含 TypeNameHash 26）；schema 21 Hook + deferred 2/3 |
| 引擎回归 | 通过 | `test-engine.ps1 -Full` → `ENGINE REGRESSION CHECKS PASSED`；Pack.All 19 passed、manifest 1、ActionProbe 1、FrameOnly 1、Scripts 5、projectile non-detonation 1、Mods 1、safe 1、decision 1、type-binding 1；全量 **6475 passed / 11 known baseline failed** |
| CoreCLR 分发 | 通过 | `package-selfcontained.ps1` 无外部 env 自动选择 `layout=self-contained` 并通过；framework-dependent 探针通过；`Mods/` 自动发现真实测试通过 |
| 并行门控 | 通过（D15 CLOSED） | `bench-gating.ps1`：none 32.81ms / frame-only 32.78ms / techno-update 69.63ms（48 MTNK × 12 tick，debug，取 min；Round 11 复测） |
| Action 覆盖 | 通过（D2/D13 CLOSED） | 19/19 Action 由 ActionProbe 三组件真实帧专项断言；`TryModify` 回调在 ActionProbe 支付路径验证 |
| 实例脚本 | PARTIAL（D18） | 类型绑定 MVP（TypeNameHash 26 + BindType/SyncTypeBindings + GRIZ）与 Projectile 非引爆清理（Hook 5 ObjectDestroyed → RemoveAll → OnRemove；`projectile_non_detonation_cleanup` +5、原引爆 +5）通过；Techno/Remove/Convert/Owner/Projectile/SuperWeapon/故障隔离/存档恢复通过；剩余引擎级过滤、生成器声明、SuperWeapon generation |
| 安全/重入 | 完成（D14 CLOSED；D20 投影精度 OPEN） | safe 默认；`CURRENT_WORLD` 只读 `*const Simulation`；回调只读 Get + 入队写；drain 直接 `apply_host_action/apply_host_set/apply_host_modify` 以 `&mut Simulation` 应用，无 raw→`&mut`（grep 0）；嵌套/拒绝路径/一致性测试通过；Miri 未跑；D20 记录 Damage/SetMission/token 近似 |
| 自动化 UI | 冻结为 preview | 指针/Tab+Enter 原型与预览通过；真实 Oreo UI 接入按 `specs/ui-integration.md` 分 Phase 实现（D1 OPEN） |
| P1 重入安全 | 完成（D14 CLOSED；D19 CLOSED 延后 2/3；D20 OPEN） | safe 默认；只读世界；全已接入 Hook/Action/Set/Modify 入队 + 安全点直接应用；ActionProbe/Scripts×5/decision/consistency/嵌套行为测试通过（6475 passed / 11 baseline failed）；bench none 32.81 / frame-only 32.78 / techno 69.63ms；Miri 未跑 |

### 验收结论（Round 41，历史版本；最新状态以上方 Round 24 表与 `DEVIATIONS.md` 为准）

### 验收结论（Round 41）

**结论：当前原型可验收（带明确记录的偏差）**。按目标条款逐项核对：

| 目标条款 | 状态 | 证据 |
|---|---|---|
| M0 seed 升级为正式 Extension Host / 配置发现 | 已完成原型 | manifest spec/旧数组、`Mods/` 扫描、trust/路径逃逸/sha256/组件校验、CoreCLR bridge/runtimeconfig/`packs`；`build-and-test.ps1` 正向 + 四类负向测试 |
| M1 DP 风格 Update/LateUpdate/生命周期与核心决策 Hook（含 TakeDamage/TechnoFireAt/ProjectileFrame 等） | 已完成原型（Hook 2/3 deferred） | 21/23 Hook 在 schema `hooks[]` 中且有引擎调用点；Hook 2 `ScenarioStart`/3 `ScenarioEnd` 延后（从 schema/ext_probe 移除，`deferred_hooks` 记录；SDK 常量/生成器分支保留 reserved）；Hook 1/16/17 已有 world 上下文并由 `decision_hooks_have_world_context` 验证；粗粒度时序见 `specs/hook-callsite-mapping.md` §7 |
| Host API / 绑定 / 状态存档与哈希集成 | 已完成原型 | Get 16 项（含 TypeNameHash）、Set 6 项、全部 19 个 Action；`[OreoHookBinding]` 过滤；`state_hash` 混入与 `GameSnapshot` 存档/读档恢复经真实帧测试；modifiers 经 Modify 部分接入 |
| CoreCLR 后端 | 已完成原型 | managed host + 生成 dispatch + `hostfxr` native bridge + 可重入 dispatch + 多 pack + manifest `packs` + 真实帧多 pack 测试；framework-dependent 与 self-contained 两种目录布局均经 `ext_probe --manifest` 验证；engine/app 自动拉起与自动选择未实现 |
| M3 UI/渲染/输入 API 原型 | SDK 原型完成；**引擎接入未完成** | `UiFramework`/`UiDrawList`/`UiRenderer`/`UiInput`/`UiInteraction` + 软件 PPM/PNG 预览与点击测试通过；未接入 Oreo 真实 `[VeraUI]` 节点树/GPU draw pass/输入路由 |
| 持续构建/测试/验收文档验证 | 通过 | `build-and-test.ps1`（全绿）、`test-engine.ps1 -Full`（`ENGINE REGRESSION CHECKS PASSED`，6460 passed / 11 known baseline failed）、`package-selfcontained.ps1`（self-contained 布局通过）；本文件、API schema、SDK README、hook mapping §7、主规范 §17 同步 |

**交接建议**：若继续推进，优先级为（1）UI 原型接入 Oreo 真实 UI 节点/渲染/输入路径；（2）真实零售对局与存档回归；（3）同步 11 个快照基线测试并补齐 FireWeapon/LaunchSuperWeapon/SpawnAnim/AttachAnim 的真实帧夹具；（4）modifier 事件/rate 刷新与独立 modify Host API callback；（5）engine/app 自动选择 CoreCLR 分发模式。

## 2. 已完成

### 2.1 规范与调研

- `specs/oreo-csharp-extension-layer.md`：总体规范（ABI、Host API、Hook/决策、manifest、存档、UI/渲染决策、M0–M4、工作包、调用点调研、已确认决策）。
- `specs/hook-callsite-mapping.md`：DP Hook 地址 ↔ Oreo 调用点/时序/待验证项映射。
- `specs/api/oreo-ext-api-v0.json`：API schema v0（Hook 1–23、属性/动作表、`host_api` 72 字节宿主表）。
- `specs/api/README.md`：当前实现清单与已知限制。
- `specs/wasm-hooks-inventory.md`、`oreo-csharp-extensibility-feasibility.md`：wasm 盘点与可行性调研。

### 2.2 Rust 原生 loader / Host（`I:\vera\ext-native`）

- C ABI：`OreoRuntimeDescriptor`(48B)、`OreoComponentInfo`(32B，含 schema)、`OreoHookCall`(64B)、`OreoStateWriter`(24B)、`OreoHostApi`(72B)。
- 动态加载 `oreo_ext_describe/initialize/shutdown/dispatch/save_state/load_state`；ABI 校验；状态读写与分发。
- Manifest 发现与校验：
  - 支持 spec RID 映射格式与旧 runtime 数组格式；
  - `trust=untrusted` 拒绝、绝对路径/`..` 路径逃逸拒绝；
  - `sha256` 文件校验、`(id, version, schema)` 组件比对（schema=0 通配）；
  - `coreclr` 条目支持 `bridge`/`runtimeconfig` 字段（native bridge 作为 runtime 加载，hash 针对托管 pack）；
  - `Mods/<Mod>/extensions/manifest.json` 自动扫描（`--mods-dir` / `OREO_NATIVE_EXTENSIONS_MODS_DIR` / 默认 `Mods`,`mods`）；显式 env 优先；
  - 负向 manifest 回归（错误组件/untrusted/路径逃逸/sha 错误）。
- `src/bin/ext_probe.rs`：多 runtime、manifest/mods-dir、Host API frame/random/log/get/set/action、Hook 1–23 派发测试（1/2/3、6–18、19、20/21、22、23）、状态保存/读取确定性。

### 2.3 C# SDK / 源生成器 / 示例（`I:\vera\extensions`）

- `Oreo.Extensions.Sdk`：
  - `OreoAbi` Hook 1–23 常量、payload/result/call 结构；
  - `OreoExtensionBase` 生命周期与 Hook 虚方法（OnRegister/Frame/Scenario/Techno/Anim/Bullet/House/SuperWeapon/Put/Remove/ProjectileFrame/Launch/Logic/ObjectCreated/ObjectDestroyed/BulletDetonate/OnDestroy）；
  - Host API：`ExtensionContext.TryGetProperty`（Type/Owner/Category/Health/Strength/HealthPercent/X/Y/Z/Cell）、`TrySetProperty`（Health）、`TryAction`（Heal 1007、AddMoney 1015）；
  - `OreoHookBindingAttribute` + `IsHookBound`（绑定过滤）；
  - DP 风格组件框架 `OreoComponent`/`GameObject`/`WaitFrames`/协程；
  - UI 原型 `UiFramework.cs`（节点树/状态模板/批量绘制命令/命中测试）与 `UiSoftwareRenderer.cs`（PPM 软件预览）。
- `Oreo.Extensions.Generators`：
  - 组件 accessor（OEX1 状态序列化、IsHookBound）；
  - 生成 `OreoRuntimeExports`（UnmanagedCallersOnly）与 `OreoManagedEntry` 安全 facade；
  - 生成 dispatch、绑定过滤 `FilterComponents`、Host API 转发；
  - 后端类型由 `OreoExtensionBackend` 决定（nativeaot-pack/nativeaot-component/coreclr）。
- 示例与产物：
  - `DamageDemo`（ShieldComponent）、`ProjectileDemo`（ProjectileComponent）；
  - NativeAOT：`Pack.All`、`Pack.Damage`、`Pack.Projectile`（发布为 native 库）；
  - CoreCLR：`Pack.CoreClr`（managed 库，backend=coreclr）；
  - manifest 样例：`manifest.all.json`、`manifest.independent.json`、`manifest.spec.json`、`manifest.coreclr.json`、`manifest.coreclr.bridge.json`。

### 2.4 Oreo 引擎接入（`I:\vera\Oreo`）

- `src/sim/ext_native.rs`：
  - Hook 调用：1/2/3/4/5/6/7/8/9/10/11/12/13/14/15/16/17/18/19/20/21/22/23（帧级、Techno、Anim、Bullet、House、SuperWeapon、Put/Remove、ReceiveDamage/TakeDamage、FireAt、Detonate、LogicUpdate/LateUpdate、ProjectileFrame、Launch）；
  - `WorldGuard` + `CURRENT_RULES` 在 Hook 期间向 Host API 暴露当前 Simulation/RuleSet；
  - Host API：frame/random/log/get/set/action；
  - 状态哈希：`state_bytes()` 混合入 `world_hash.rs`；
  - 快照：`GameSnapshot.ext_native_state` 保存/恢复。
- 调用点：
  - `world/master_frame.rs`：FrameEnd、LogicUpdate（first_step==0，Triggers 起点）、LogicLateUpdate（Factories 后）；
  - `world/techno_ai.rs`：TechnoUpdate/LateUpdate、BulletUpdate/LateUpdate、ProjectileFrame；
  - `anim_class/ai.rs`：AnimUpdate/LateUpdate；
  - `world/house_defeat.rs`：HouseUpdate；
  - `superweapon/fire.rs`：SuperWeaponLaunch；
  - `world/lifecycle/reveal.rs`：TechnoPut + ObjectCreated；
  - `world/lifecycle/uninit.rs`：TechnoRemove + ObjectDestroyed；
  - `combat/world_fire.rs`：TechnoFireAt；
  - `combat/world_receiver.rs` / `receiver_health.rs`：TechnoReceiveDamage（pre-shield 入口）、TakeDamage（最终结算）；
  - `combat/projectile_delivery.rs` / `ext_modules/projectiles.rs`：Launch（PathSpec）；
  - `world/sim_combat_commit.rs`：BulletDetonate。
- native runtime 加载时 `advance_live_object_pass` 强制串行 LogicVector 路径，避免并行批处理绕过 Hook；未配置扩展时 stock 路径零开销。
- `cargo check -p vera20k-core` 通过；完整测试套件受当前不完整源码快照的既有测试模块编译错误影响，未运行。

- **Host API Type/Target 编码**：`host_get` 的 Type(0) 改为 wasm 一致编码 `type_ref(NAME_TECHNO_TYPE, type_handle)`（不再用 interned type index 占位）；新增 Target(13)（`attack_target.target()`：Entity → object id，Cell → `cell_ref`，无目标 → 0）。`cargo check` 通过；C# 测试 host 未覆盖 0/13（属于引擎侧实现，待真实对局或 fake host 返回后再做行为断言）。
- **Host API 引用值行为测试**：`ext_probe`/`CoreCLR host` 测试 host 对 property 0/9/13 返回 fake 值（type=281474976710657、cell=3、target=42）；`ShieldComponent` 读取并输出 `refs type=281474976710657 target=42 cell=3`，三路后端日志一致；状态长度 340 → 348 字节。
- **Host API 写入 Ammo（property 16）**：`host_set` 新增 property 16：调用 `entity.ammo_mut().set_clamped(value, ammo.max())`，无 ammo 组件时返回错误；`ShieldComponent` 设置 Ammo=40 后回读并输出 `set ammo=40 read=40`；probe/CoreCLR host/bridge 状态长度 348 → 356 字节。
- **Host API 写入 HealthPercent（property 5）**：`host_set` 新增 property 5：经 rules 解析类型 `strength`，将 `value*strength/100` 钳制到 i32 后写入 `entity.health.set`；strength<=0 或对象不存在时返回错误。`ShieldComponent` 设置 HealthPercent=50 后回读 Health 并输出 `set healthpercent=50 -> health=250`；状态长度 356 → 364 字节。
- **Host API Action SetMission（1009）**：`host_action` 新增 action 1009：把 value 解析为 `MissionType::from_id`，调用 `Simulation::queue_order_mission(target, mission, rules)`，返回 `entity.mission.queued().raw()`；非法 mission id/无 rules 返回错误。`ShieldComponent` 调用 `TryAction(SetMission, Subject, 5)`（Guard）并输出 `set mission=5 -> queued=5`；状态长度 364 → 372 字节。
- **Host API Set Mission（property 12）与 Log Action（1034，Round 7）**：`host_set` 新增 property 12（与 Action 1009 相同的 `MissionType::from_id` + `queue_order_mission` 路径）；`host_action` 新增 action 1034（`log::info!` 输出 `Host action Log value=N`，result=value）。`ShieldComponent` 新增 `TrySetProperty(Mission, 5)` 与 `TryAction(Log, 0, 7)`，输出 `set mission property=5`、`log action value=7`；状态长度 380 → **396 字节**（engine `state_bytes` 404 = 8 字节长度前缀 + 396），三路后端日志一致。
- **Host API Set Rank（property 14，Round 11）**：`host_set` 新增 property 14：0/1/2 分别调用 `Veterancy::set_rookie/set_veteran/set_elite`，其它值返回错误；`ShieldComponent` 设置 Rank=2 并回读，输出 `set rank=2 read=2`。当前样例状态：probe/CoreCLR host 原始 **404 字节**，engine `state_bytes` **412 字节**，多 pack bridge **432 字节**（engine 440 字节）；`build-and-test.ps1` 全绿，`sim::ext_native::tests`（含 manifest 多 pack 真实帧）全部通过。
- **Host API Action SetOwner（1017，Round 12）**：`host_action` 新增 action 1017：`value` 按 house 引用解码（bit 47 置位，低 47 位为 `houses.order()` 注册索引），校验目标实体与 House 后调用生产 `Simulation::change_owner_with_rules(target, owner, rules, Some(rules.overlay_registry()), &mut FrameEffects::default())`；非法 house 引用返回 6，对象/House 不存在返回 3。`ShieldComponent` 调用 `TryAction(SetOwner, Subject, 0x0000_8000_0000_0000)` 并输出 `set owner action`。当前样例状态：probe/CoreCLR host 原始 **412 字节**，engine `state_bytes` **420 字节**，多 pack bridge **440 字节**（engine 448 字节）；`build-and-test.ps1` 全绿。
- **Host API Set Owner（property 1，Round 13）**：`host_set` 新增 property 1，与 Action 1017 共用 house 引用解码 + `change_owner_with_rules` 生产路径；`ShieldComponent` 新增 `TrySetProperty(Owner, 0x0000_8000_0000_0000)` 并回读，输出 `set owner read=140737488355328`。当前样例状态：probe/CoreCLR host 原始 **420 字节**，engine `state_bytes` **428 字节**，多 pack bridge **448 字节**（engine 456 字节）；`build-and-test.ps1` 与 `sim::ext_native::tests` 全绿。
- **Host API Action Kill（1005）/ Damage（1006）（Round 15）**：复用 wasm 扩展的生产伤害入口 `EntityDamageEvent::direct_receiver` + `Simulation::commit_direct_damage_receiver`。Kill 读取目标当前 health，校验 `object_alive && !in_limbo && health > 0`，使用 `rules.bridge_warheads.c4_name` 的 C4Warhead 且 `ignore_defenses=true`；Damage 使用 `value` 作为伤害（负数返回 5），使用 `rules.warhead_at(0)` 的第一个 warhead 且 `ignore_defenses=false`；二者都经完整 receiver 管线（可触发 ReceiveDamage/TakeDamage 等 Hook）。`ShieldComponent` 调用 `TryAction(Damage, Subject, 10)`、`TryAction(Kill, Subject, 0)`，fake host 日志输出 `damage action`、`kill action`。当前样例状态：probe/CoreCLR host 原始 **436 字节**，engine `state_bytes` **444 字节**，多 pack bridge **464 字节**（engine 472 字节）；`build-and-test.ps1` 全绿。
- **真实引擎帧内 Damage/Kill 专项验证（Round 17）**：新增测试用组件 `ActionProbeDemo` + NativeAOT 包 `Pack.ActionProbe`（`demo.action.probe`）：在 `OnTechnoUpdate` 读取 Health → 调用 Damage(10) → 回读 Health；只有确认 Health 下降后才调用 Kill。新增 opt-in 测试 `sim::ext_native::tests::runs_real_frames_with_action_probe_damage_and_kill`（`OREO_EXT_TEST_ACTION_PROBE=<Pack.ActionProbe.dll>`），规则夹具包含 `[CombatDamage] C4Warhead=Super`、`[Warheads] 0=Super/1=HE`；运行 2 个真实 `advance_tick` 帧后断言 MTNK 已被移除（即 Damage 与 Kill 均真实成功）。实测通过：1 passed。
- **全量回归 Round 18**：在 Host API 扩展、bridge 可重入、snapshot 迁移与 ActionProbe 测试加入后重新运行完整 7076 测试：**6460 passed / 11 failed / 605 ignored**，`cannot read test fixture` 为 0；11 个失败仍全部是既有快照基线/上游 `.sav` 夹具问题（6 个 `.sav` 解码、2 个 object_turn 上限、3 个 gameplay 基线），没有新增扩展层回归。结果见 `artifacts/engine-full-test.log`。
- **`.sav` 基线失败归因（Round 19）**：对 `current-npatch-side.sav` 做对照实验：把 `previous_layout(NPATCH_SIDE_FEATURES)` 的 `absent_fields` 中 `("GameSnapshot", ["ext_native_state"])` 过滤掉后再调用 `deserialize_previous`，仍然得到同一个 `invalid value: integer 4915200, expected variant index 0 <= i < 4` 错误；确认 6 个 `.sav` 解码失败与扩展状态字段无关，是上游夹具与当前快照迁移表/类型布局的既有差异。
- **引擎回归脚本（Round 19）**：新增 `I:\vera\test-engine.ps1`（`-Full` 可选），自动执行 `cargo check -p vera20k-core`、`ext_native` Pack.All opt-in 测试（4 passed）、manifest 多 pack bridge 测试（1 passed）、ActionProbe Damage/Kill 测试（1 passed）；`-Full` 时运行完整 7076 测试并在失败数超过已知基线 11 时失败。实测：`=== ENGINE REGRESSION CHECKS PASSED ===`，全量结果 6460 passed / 11 failed。
- **Round 28 全量回归**：在 FireWeapon/SpawnAnim/AttachAnim/AllowType 等 Host API Action 与 ActionProbe Teleport 验证加入后，再次运行 `test-engine.ps1 -Full`：`cargo check` 通过、Pack.All 4 passed、manifest 多 pack 1 passed、ActionProbe 1 passed；完整 7076 测试仍为 **6460 passed / 11 failed / 605 ignored**，与已知基线一致，无新增回归。
- **规范文档同步（Round 32）**：在 `specs/hook-callsite-mapping.md` 追加 §7「实现状态」、在 `specs/oreo-csharp-extension-layer.md` 追加 §17「原型实现状态」，明确 Hook 1–23 落地位置、粗粒度时序偏差、Host API 完整清单与未实现项（Modify/modifiers）、CoreCLR/分发状态及 UI 原型尚未接入 Oreo 引擎渲染/输入的规范偏差；准确验收状态以本文件为准。
- **基线失败逐项审计（Round 33）**：对 `gate_runtime::tests::gate_persistence_retains_only_shared_door_mission_and_hold_authority` 的 `setup_closing_reverses` 失败定位到：`Seldom.door` 标注了 `#[serde(skip)]`，只在快照 wire 路径（`game_entity::wire::GameEntityWireRef/GameEntityWire`）中按历史 `"GameEntity"` slot 读写；测试直接 `save_codec::serialize(entity)`/`deserialize` 绕过 wire，因此 `DoorClass` 回落默认 `ClosedStable`，与 `entity.door_phase()` 的 `Opening` 不等。属于快照测试/线格式重构后的快照基线不一致，不是扩展层或 door 运行逻辑回归。其余基线失败（2 个 object_turn 上限、2 个 `.sav` 解码已于 Round 19 归因、其他 2 个 gameplay 测试）保留为已知快照漂移。
- **全量回归复验（Round 35）**：在 LaunchSuperWeapon/CreateObject/SetVar/Modify 等最后一批 Action 加入后重新执行 `test-engine.ps1 -Full`：`cargo check` 通过、Pack.All 4 passed、manifest 多 pack 1 passed、ActionProbe Teleport→Damage→Kill 1 passed；完整 7076 测试仍为 **6460 passed / 11 failed / 605 ignored**，与已知基线一致，无新增回归。ActionProbe 保持聚焦 Teleport→Damage→Kill 的稳定断言；其余 Action 仍由 fake-host 探针覆盖。
- **UtilityProbe 真实引擎验证（Round 36）**：在 `ActionProbeDemo` 新增 `UtilityProbeComponent`（`demo.action.utility_probe`），在同一个真实帧测试中对 American MTNK 依次执行 `Modify`（FirepowerMultiplier Add 1.0，要求 handle > 0）→ `DetonateWarhead`（cell 12,12，伤害 5）→ `AllowType`（house 0，type 0）→ `SetVar`（变量 1=42）→ `CreateObject`（house 0/type 0 于 cell 5,5，要求返回 id > 0）。`ActionProbeComponent` 按 owner 过滤（仅 house_ref(1) American），创建的 Russian MTNK 被忽略；测试断言原 MTNK 已移除且 `entities.iter_sorted()` 恰好剩 1 个对象（即 UtilityProbe 创建的对象），从而真实验证这 5 个 Action。`OREO_EXT_TEST_ACTION_PROBE=...` 下实测 1 passed，`test-engine.ps1` 全部通过。
- **ConvertProbe 真实引擎验证（Round 37）**：新增 `ConvertProbeComponent`（`demo.action.convert_probe`），仅对 UtilityProbe 创建的 Russian MTNK 执行 `Convert` 到 type index 1（HTNK）并回读 Type 确认变化；若 Convert 失败则调用 Remove 删除该对象，使 `entities.iter_sorted()` 的“恰好剩 1 个对象”断言失败。测试规则夹具新增 `1=HTNK`。实测 1 passed，Convert 的真实引擎路径得到验证。
- **Round 38 最终回归**：在 ActionProbe/UtilityProbe/ConvertProbe 全部加入后重新执行 `build-and-test.ps1`（`ALL BUILD AND PROBE CHECKS PASSED`，状态 524/532/552/560）与 `test-engine.ps1 -Full`（Pack.All 4 passed、manifest 多 pack 1 passed、ActionProbe 三组件 1 passed、完整 7076 测试 6460 passed / 11 failed / 605 ignored）。扩展层与引擎侧均无新增回归。
- **文档同步（Round 39）**：修正 `specs/api/README.md`、`specs/hook-callsite-mapping.md` §7、`specs/oreo-csharp-extension-layer.md` §17 与本文件顶部摘要中的过期表述：Host API 已覆盖全部 19 个 Action、Type 使用 `type_ref`、manifest `packs` 与多 pack bridge、modifiers 经 Modify 部分接入及限制、真实引擎/ fake-host Action 覆盖差异、完整 7076 测试与 11 个已知基线失败、UI 引擎集成缺口。
- **Self-contained CoreCLR 分发布局（Round 40）**：新增 `I:\vera\package-selfcontained.ps1`，把本机 .NET 10.0.16 runtime（`shared/Microsoft.NETCore.App/10.0.16`）与 `host/fxr/10.0.16/hostfxr.dll` 一并复制进 `artifacts/dist/OreoSampleCoreClrSelfContained/runtime/`，连同两个 managed pack、bridge 与 manifest 组成自包含目录；运行时设置 `DOTNET_ROOT=<dist>/runtime`、`OREO_HOSTFXR=<dist>/runtime/host/fxr/10.0.16/hostfxr.dll` 后由 `ext_probe --manifest` 验证：`components=2`、`save_state -> 552 bytes`、`save/load determinism: PASS`、`=== SELF-CONTAINED CORECLR LAYOUT PASSED ===`（输出见 `artifacts/probe-coreclr-selfcontained.txt`）。至此 framework-dependent 与 self-contained 两种分发布局均有可重复验证脚本；尚未由 engine/app 自动探测选择，且仍仅 Windows x64 原型。
- **UI 交互断言补强（Round 42）**：`build-and-test.ps1` 除断言 `ui-preview.ppm` / `ui-preview-clicked.ppm` 存在外，新增对 CoreCLR host 输出的断言 `ui prototype:.*hit=button.*clicked=True clicks=1 text=Toggled`，确保 hover → press → release-click 状态机与 `OnClick` 文本切换确实执行；实测 `ALL BUILD AND PROBE CHECKS PASSED`，输出为 `ui prototype: commands=5 ppm=86415 hit=button clicked=True clicks=1 text=Toggled`。
- **Modifier rate 刷新（Round 43）**：`host_modify` 现在接收 `rules`；在 `ModifierStore::insert` 之后，对 house 目标调用 `modifiers::refresh_module_house_rates(...)`，并对被替换的 modifier 集合调用 `modifiers::refresh_rates_after_removal(...)`，补齐 modifier 对生产/ROF 缓存的刷新路径。仍未发出 `ModifierStart/Stacks/Expire` 模块事件、origin 仍复用 `ModuleSource::Map`、无独立 `modify` Host API callback。`test-engine.ps1`（4+1+1）重新编译后通过。
- **Modifier 模块事件（Round 44）**：`host_modify` 现在接收 `&mut FrameEffects`，在插入/替换 modifier 后按 wasm `modify` 的顺序发出 `ModuleEvent::modifiers_expired(&replaced)`、`ModuleEvent::modifier_started(&modifiers, handle)` 与 `ModuleEvent::modifier_stacks(...)`，经 `Simulation::raise_module_event` 派发；`ModifierExpire` 仍由既有 ext_modules 每帧 modifier 过期阶段驱动。至此 modifiers 的 `ModifierStart/Stacks/Expire` 事件与 rate 刷新均已接入；仍无独立 `modify` Host API callback、无 source/group 参数、origin 复用 `ModuleSource::Map`。`test-engine.ps1` 重新编译运行验证。
- **`.sav` 基线失败对照实验（Round 45）**：临时把 `src/sim/snapshot.rs` 与 `src/sim/snapshot/migration.rs` 恢复为 git HEAD（未含 `ext_native_state`/`EXT_NATIVE_STATE` 迁移改动的原始版本），单独运行 `migration_preserves_the_normal_palette_footer`；仍在 `migration.rs:1587` 得到完全相同的 `invalid value: integer 4915200, expected variant index 0 <= i < 4` 解码失败。随后恢复当前版本并核对 SHA256 与备份一致。由此**确证** 6 个 `.sav` 夹具解码失败来自上游夹具与当前快照代码布局的既有差异，与本扩展层的 snapshot 字段/迁移改动无关。
- **Round 46 最终回归**：`build-and-test.ps1` → `ALL BUILD AND PROBE CHECKS PASSED`（含 UI 交互断言 `hit=button clicked=True clicks=1 text=Toggled`，状态 524/532/552/560）；`test-engine.ps1 -Full` → `ENGINE REGRESSION CHECKS PASSED`（Pack.All 4 passed、manifest 多 pack 1 passed、ActionProbe 三组件 1 passed、完整 7076 测试 6460 passed / 11 failed / 605 ignored，全部为已知基线）。说明：Round 45 恢复 snapshot 文件后需要更新文件 mtime 以触发 cargo 重新编译测试二进制；已 touch `snapshot.rs`/`migration.rs` 后完整重建，结果恢复为已知基线。
- **SpawnAnim 真实引擎验证（Follow-up Round 2）**：定位 Round 47 的 `SpawnAnim` 失败原因为只绑定 fixed art 而未安装 `ArtRegistry`；在 ActionProbe 测试夹具中增加 `[Animations] 0=FIRE`、`[FIRE] End=20`，并在 `from_ini_with_fixed_art_for_test` 之后调用 `rules.install_art_data(ArtRegistry::from_ini(&art_ini))` 与 `rules.bind_anim_frame_count_for_test("FIRE", 20)`。UtilityProbe 链现在包含 `SpawnAnim(cell 12,12, anim 0)` 并要求成功；实测 `host_action` 1002 返回成功（`trigger_play_anim_at_cell` spawned=true），ActionProbe 三组件真实帧测试 `1 passed`。`AttachAnim` 的链式尝试仍未成功，已从链中撤回并保留 fake-host 覆盖。
- **AttachAnim 真实引擎验证（Follow-up Round 3）**：定位 Round 2 中 `AttachAnim` 失败根因是**组件执行顺序**：`ActionProbeComponent` 先执行并把目标 MTNK Kill（伤害已提交、`object_alive()` 变 false），随后 `UtilityProbe` 调用 `AttachAnim` 时 alive 检查返回 3。将伤害探针类改名为 `ZActionProbeComponent`（文件 `ZActionProbeComponent.cs`，`[OreoExtension(Id = "demo.action.probe")]` 不变）后，组件按名称顺序执行为 ConvertProbe → UtilityProbe → ZActionProbe；UtilityProbe 在目标存活时完成 `Modify → DetonateWarhead → AllowType → SpawnAnim → AttachAnim → SetVar → CreateObject`，ZActionProbe 随后完成 Teleport/Damage/Kill。实测 `[ext1003] after spawn attached=true`、`UtilityProbe all ok created=5`，ActionProbe 三组件真实帧测试 `1 passed`。临时 catch_unwind/eprintln 调试代码已全部移除。
- **FireWeapon 真实引擎验证（Follow-up Round 4）**：规则夹具增加 `[Warheads] 2=AP` + `[AP]`、`[Weapons] 0=Gun` + `[Gun]`（Damage=25、ROF=30、Range=4、Projectile=Shell、Speed=10、Warhead=AP）、`[Shell] Inviso=yes`，MTNK 增加 `Primary=Gun` 等字段；测试额外 spawn 敌方 Russian MTNK 于 cell(9,16) 并调用 `install_entity_attack_target_for_test(&mut sim.substrate.entities, id, target)`。UtilityProbe 链加入 `FireWeapon(Subject, slot 0)`；实测发射前 `projectiles=0`、发射后 `projectiles=1`，2 帧后目标 health 从 300 降到 250，随后 projectile 命中消失。ConvertProbe 增加 `Cell == cell_ref(5,5)` 过滤，只转换 UtilityProbe 创建的对象、不触碰敌方目标；测试断言：原 American tank 已移除、剩余 2 个实体（创建对象 + 敌方目标）、目标 health < 300、创建对象 Type 与目标不同。ActionProbe 三组件真实帧测试 `1 passed`，临时调试打印已全部移除。
- **LaunchSuperWeapon 真实引擎验证（Follow-up Round 5）**：规则夹具加入 `[SuperWeaponTypes] 0=TestSW` 与 `[TestSW] Type=MultiMissile / Action=Nuke / RechargeTime=10 / IsPowered=no`；测试为 American house（index 1）设置 `set_base_center_for_test(Some((20,20)))`，创建 active+ready 的 `SuperWeaponInstance` 并插入 `sim.super_weapons_mut_for_test().entry(owner)`。UtilityProbe 链加入 `LaunchSuperWeapon(house_ref(1), sw order 0)`；`host_action` 1001 仅在 `fire_super_weapon` 返回 true 时返回 0，否则 UtilityProbe 提前结束、测试的剩余实体断言失败。实测 ActionProbe 三组件测试 `1 passed`（剩余 2 个实体与 FireWeapon health 断言保持）。至此 D2 的四个 Action 全部真实帧覆盖，D2 关闭；新增 D13 跟踪其余 6 个 Action 的独立断言缺口。
- **D13 关闭 / 19 个 Action 全部真实帧专项断言（Follow-up Round 6）**：ZActionProbe 扩展为：American tank 上依次断言 `Log`(result=12345)、`AddMoney` 两次（+100/+50，credits 差值=50）、`SetMission`(AreaGuard=11，queued result=11；`Guard=5` 可能因当前 mission 相同而使 queued 保持 -1)、`SetOwner`(Russian，result=1 且 Owner 回读为 Russian)、`Teleport`、`Damage`(300→290)、`Heal`(290→295，结果回读)、`Kill`(result=1)；对 cell(4,4) 的 disposable Russian MTNK 断言 `Remove`(result=1)，测试断言其对象消失。测试仍断言：原 American tank 已移除、disposable 已移除、剩余 2 个实体（UtilityProbe 创建对象 + FireWeapon 敌方目标）、目标 health<300、创建对象 Type 与目标不同。实测 ActionProbe 三组件真实帧测试 `1 passed`，临时 host log 调试打印已移除。至此 19/19 个 schema Action 均有真实引擎帧专项断言（D2、D13 均 `CLOSED`）。
- **CoreCLR 自动分发模式选择（Follow-up Round 7）**：`CoreClrLaunch`（engine `ext_native`）与 `CoreClrPlan`（`ext_probe`）新增 manifest 同级 `runtime/` 探测：存在 `runtime/host/fxr/<ver>/hostfxr.dll` 时自动设置 `DOTNET_ROOT=<manifest>/runtime`、`OREO_HOSTFXR=<manifest>/runtime/host/fxr/<ver>/hostfxr.dll`，选择 self-contained；不存在时选择 framework-dependent；调用方显式设置 `OREO_HOSTFXR`/`DOTNET_ROOT` 时保持 explicit-env 优先。`package-selfcontained.ps1` 已移除外部 env，导出 `coreclr layout=self-contained` 并通过；engine `runs_real_frames_with_manifest_multipack_bridge` 用 `artifacts/dist/OreoSampleCoreClrSelfContained/manifest.json` 在无 env 下通过；普通 framework-dependent manifest 输出 `coreclr layout=framework-dependent` 并通过；`test-engine.ps1` 与 `build-and-test.ps1` 全绿。D6 更新为 `PARTIAL`（自动模式选择已实现，完整 app 启动流程的端到端自动发现/拉起仍待完整环境）。
- **UI 键盘/焦点输入原型（Follow-up Round 8）**：`UiFramework.cs` 为 `UiNode` 增加 `Focusable`，`UiInputState` 增加可选 `TabDown`/`EnterDown`（保持既有构造调用兼容），`UiInteraction` 增加 `Focused`、Tab 焦点循环（按控件树顺序）与 Enter 激活焦点控件（可点击按钮触发 `OnClick`）。CoreClrHost 的 `RunUiPrototype` 在指针点击测试后新增键盘路径输出 `ui prototype keyboard: focused=button clicked=True clicks=1 text=Toggled`；`build-and-test.ps1` 新增对应硬性断言并全绿。仍为 SDK/CoreClrHost 原型，未接入 Oreo 真实输入路由（D1/D12）。
- **WorldGuard 重入保护与嵌套 Action 压测（Follow-up Round 9）**：`ext_native.rs` 新增 `WORLD_DEPTH`（WorldGuard enter +1/drop -1）、`MAX_WORLD_REENTRANCY_DEPTH=32`、`HOST_WORLD_REFUSED=7`、`host_world_access_permitted()`；`host_get`/`host_set`/`host_action` 在超过嵌套上限时返回 7，不再进入世界；`CURRENT_WORLD` 为 thread-local，非 hook 线程访问返回 2。新增 `world_guard_bounds_reentrancy_depth_and_host_access` 单元测试。新增 `ReentrancyProbeComponent`：ZActionProbe 对 disposable Russian tank 的 `Remove` 在 UnInit/ObjectDestroyed 钩子中嵌套调用 `AddMoney(house 1, 777)`；测试断言 American house credits 增量精确为 `150 + 777 = 927`（150 来自 ZActionProbe 的 AddMoney），证明嵌套 Host Action 在真实 ObjectDestroyed 钩子中成功执行。Pack.All 现 **5 passed**；ActionProbe 三组件 1 passed；`test-engine.ps1` 全绿。剩余风险：外层 `&mut Simulation` 与 raw pointer 新建 `&mut` 的 Rust 别名/UB 未从借用模型消除，D14 保持 `PARTIAL`。
- **Hook capability mask 与精确并行门控（Follow-up Round 10）**：`OreoRuntimeDescriptor.capabilities` 定义 bit `hook_id`（1..=23）为运行时可能处理的 Hook；生成器按 `[OreoHookBinding]` 聚合写入（无绑定/空绑定=全部，legacy 0 由 engine/bridge 视为全部）；CoreCLR bridge 多 pack OR 时保持 legacy 0=全部。Engine `LoadedRuntime` 保存 capabilities，缓存 `RUNTIME_HOOK_MASK`，提供 `runtime_binds_hook`/`runtime_binds_any_hook`/`serial_object_hooks_active`（6/7/8/9/10/11）。`object_turn` 仅当绑定 6/7/8/9/10/11 才走串行（否则保持并行 turn stream）；`techno_ai` 的 `module_motion` 仅在绑定 22/23 时启用；`object_ai_visit_one_with_effects` 仅在绑定 6/7/10/11 时执行逐对象包装。新增 `FrameOnlyDemo`/`Pack.FrameOnly`（仅 `[OreoHookBinding(OreoAbi.HookFrameEnd)]`）与测试 `frame_only_pack_keeps_parallel_paths_enabled`：断言 `runtime_binds_hook(1)=true`、`6`/`22` 为 false、`serial_object_hooks_active()=false`、`runtime_binds_any_hook(&[22,23])=false`、MTNK 存活。`test-engine.ps1` 新增 FrameOnly 步骤，`Pack.All` 6 passed、manifest 1 passed、ActionProbe 1 passed、FrameOnly 1 passed；`build-and-test.ps1` 发布 5 包并通过。D15 更新为 `PARTIAL`（精确门控与功能测试已做，正式性能基准待补）。
- **实例级 Script 模型设计草案（Follow-up Round 11）**：新增 `specs/script-instance-model.md`，给出 L1 全局组件 / L2 类型级绑定 / L3 实例级 Scriptable 三层模型，定义实例键与句柄（Techno/Anim/Bullet、SuperWeapon `(house, sw_type, generation)`）、创建/销毁/Convert/Owner 变化/Remove 规则、状态存档与哈希、确定性顺序、异常隔离、MVP（SDK 侧复用 Hook 4/5/14/15/6/7/10/11/22/23）与后续引擎下沉、垂直切片验收计划（Techno → Projectile → SuperWeapon）以及待决策问题。D18 更新为 `PARTIAL`（仅设计，未实现）。本轮为文档变更，未改运行时代码。
- **实例级 Script MVP（Follow-up Round 12）**：SDK 新增 `ScriptInstance.cs`：`OreoScript` 基类（Handle、ScriptId、OnAttach/OnUpdate/OnLateUpdate/OnConvert/OnRemove/WriteState/ReadState）与 `ScriptManager`（(handle, scriptId) 稳定排序、Attach/Detach/RemoveAll/Update/Convert、Base64 实例状态序列化与 pending 恢复）。新增 `ScriptsDemo`/`Pack.Scripts`：`CounterScript` 在第 3 次更新时对 house 0 执行 `AddMoney(10)`；`ScriptDemoComponent` 在 `OnTechnoUpdate` 中自动挂载并路由更新，将实例状态写入 `[SaveField] string ScriptState`。新增真实帧测试 `script_instance_state_persists_and_restores`：2 tick 后 Russian house credits 增量=0；保存 extension state；第 3 tick 后增量=10；`load_state_bytes` 恢复后重放 1 tick 增量=20；且恢复后 `state_bytes()` 等于原 2-update 状态、重放后等于原 3-update 状态。`Pack.All` 现 7 passed（Script 测试在未设置 env 时早退）；`test-engine.ps1` 新增 Scripts 步骤（1 passed）；`build-and-test.ps1` 发布 6 包并通过。D18 仍为 `PARTIAL`（缺类型绑定、SuperWeapon/Projectile 实例、Remove/Convert 完整生命周期与故障隔离）。
- **实例脚本故障隔离（Follow-up Round 13）**：`ScriptManager.Update` 逐实例 try/catch，异常时 `Faulted++` 并移除该实例，其余实例继续执行；`ScriptState` 格式升为 v2（持久化 `Faulted`，兼容 v1 读取）。`ScriptsDemo` 新增 `FaultyScript`（首次 Update 抛 `InvalidOperationException`）与 `ScriptDemoComponent` 的 `FaultyAttached`/`ScriptFaults` 字段；首帧挂载 FaultyScript 后其异常被隔离，CounterScript 仍在第 3 次更新支付，真实帧测试 `script_instance_state_persists_and_restores` 保持通过（credits 0→10→20，状态字节一致）。`build-and-test.ps1`（6 包）与 `test-engine.ps1` 全部通过。D18 仍为 `PARTIAL`（缺类型绑定、SuperWeapon/Projectile 实例、Remove/Convert 完整生命周期）。
- **实例脚本 Remove 生命周期（Follow-up Round 14）**：`ScriptDemoComponent` 增加 `[OreoHookBinding(... HookObjectDestroyed)]` 与 `OnObjectDestroyed`：调用 `ScriptManager.RemoveAll(subject)` 触发 `CounterScript.OnRemove`（对 house 0 AddMoney 5）并刷新 `ScriptState`/`ScriptFaults`。新增 `ZRemoveProbeComponent`（文件/类名排在 ScriptDemo 之后，确保同一帧先挂载脚本再删除）：对 cell(4,4) 的 disposable Russian tank 执行一次 `Remove`。真实帧测试更新：2 tick 后 credits 增量 5、disposable 已从实体表移除；第 3 tick 增量 15；读档重放后增量 25 且 `state_bytes()` 与原 3-update 状态一致。`build-and-test.ps1` 与 `test-engine.ps1` 全部通过。D18 仍为 `PARTIAL`（缺类型绑定、SuperWeapon/Projectile 实例、Convert/Owner 变化生命周期）。
- **SuperWeapon 实例脚本切片（Follow-up Round 15）**：`OreoScript` 增加 `OnLaunch`，`ScriptManager` 增加异常隔离的 `Launch(handle, house, superType, cell, context)`。`ScriptsDemo` 新增 `SuperWeaponScript`（key `(house << 32) | superType`，`OnLaunch` 向 house 1 AddMoney 7）与 `SuperWeaponProbeComponent`（HookTechnoUpdate 首次更新触发 `LaunchSuperWeapon(house_ref(1), 0)`）；`ScriptDemoComponent` 绑定 `HookSuperWeaponLaunch`，在 `OnSuperWeaponLaunch` 自动挂载并路由。新增真实帧测试 `superweapon_script_instance_launch`：规则含 `[SuperWeaponTypes] 0=TestSW`、American house base_center=(20,20)、ready `SuperWeaponInstance`；2 tick 后 American credits 增量 = 7 且 script state 非空。`test-engine.ps1` 新增 SuperWeapon script 步骤并通过。D18 仍 `PARTIAL`（缺 Projectile 实例、类型绑定、引擎过滤、Convert/Owner 生命周期）。
- **Projectile/Bullet 实例脚本切片（Follow-up Round 16）**：新增 `ProjectileScript`（`ProjectileFrame` 次数计数，首帧对 house 1 AddMoney 3）、`ProjectileScriptDemoComponent`（`[OreoHookBinding(HookProjectileFrame)]`，以 bullet `Subject` 为 handle 自动挂载/路由/状态）与 `FireProbeComponent`（首个 American TechnoUpdate 调用 `FireWeapon(subject, 0)`）。新增真实帧测试 `projectile_script_instance_frame`：规则含 Gun/Shell/AP、American MTNK(8,16) 与 Russian target(9,16)、`install_entity_attack_target_for_test`；2 tick 后 American credits 增量 = 3 且 script state 非空。`test-engine.ps1` 新增 projectile-script 步骤并通过。D18 仍 `PARTIAL`（缺 Convert/Owner 变化、Projectile 销毁清理、类型绑定与引擎过滤、SuperWeapon generation）。
- **Projectile 销毁与 Convert 实例生命周期（Follow-up Round 17）**：`ProjectileScript` 增加 `OnRemove`（+2 credits），`ProjectileScriptDemoComponent` 绑定 `HookBulletDetonate` 并在引爆时 `RemoveAll`；`projectile_script_instance_frame` 断言 credits 增量 = 5（ProjectileFrame 首帧 +3、BulletDetonate 清理 +2）。`OreoScript` 增加 `LastType`，`ScriptManager.ObserveType(handle, currentType, context)` 在 type 变化时调用 `OnConvert(old,new)`（异常隔离）；`ScriptDemoComponent` 在每次更新后调用 `ObserveType`，`CounterScript.OnConvert` 对 house 0 AddMoney 4；新增 `ZConvertProbeComponent` 将 cell(5,5) 的 Russian MTNK 转换为 type index 1；新测试 `convert_script_instance_lifecycle` 断言 2 tick 后 credits 增量 = 4。`build-and-test.ps1` / `test-engine.ps1` 全部通过（Pack.All 10 passed；Scripts 四个测试全通过）。
- **Owner 变化实例生命周期（Follow-up Round 18）**：`OreoScript` 增加 `LastOwner` 与 `OnOwnerChanged(oldOwner, newOwner)`；`ScriptManager.ObserveOwner(handle, currentOwner, context)` 在 owner 变化时调用 `OnOwnerChanged`（单实例异常隔离）；`ScriptDemoComponent` 每次 TechnoUpdate 后调用 `ObserveOwner`；`CounterScript.OnOwnerChanged` 向新 owner AddMoney 6；新增 `ZOwnerProbeComponent` 将 cell(6,6) 的 Russian MTNK `SetOwner` 为 American（house 1）；新增测试 `owner_script_instance_lifecycle` 断言 2 tick 后 American credits 增量 = 6。`build-and-test.ps1` / `test-engine.ps1` 全部通过（Pack.All 11 passed；Scripts 五个测试全通过）。D18 仍 `PARTIAL`（缺类型绑定、引擎过滤、Projectile 非引爆清理、SuperWeapon generation）。
- **并行门控性能基准（Follow-up Round 19）**：新增 `TechnoOnlyDemo`/`Pack.TechnoOnly`（仅 `[OreoHookBinding(HookTechnoUpdate)]`、最小更新计数）与 `ext_native::tests::gating_perf_probe`（48 个 American MTNK、`separate_turn_streams(true)`、12 tick、2 轮取 min）及 `bench-gating.ps1`。实测 debug 构建：`none=32.04ms`（loaded=false, serial_hooks=false）、`frame-only=31.75ms`（loaded=true, serial_hooks=false, binds_frame_end=true）、`techno-update=58.48ms`（loaded=true, serial_hooks=true, binds_techno_update=true）。FrameOnly 与无扩展耗时相当，TechnoUpdate 绑定后 ≈1.84×（关闭并行路径）。输出见 `artifacts/bench-gating.txt`。`build-and-test.ps1` 发布 7 包并通过；D15 关闭。
- **D14 拒绝路径单元测试（Follow-up Round 20）**：新增 `host_callbacks_refuse_over_depth_and_foreign_thread`：设置 `WORLD_DEPTH=MAX+1` 后直接调用 `host_get`/`host_set`/`host_action` 均返回 7（`HOST_WORLD_REFUSED`），且不触及世界；另起线程调用 `host_get` 返回 2（thread-local `CURRENT_WORLD` 为空）；测试后恢复 thread-local 状态。该测试补齐拒绝路径验证；D14 的 raw pointer/`&mut` 别名 UB 仍为 `PARTIAL`。同时更新 D16 为 `PARTIAL`（GameObject/协程/OnRender 仅 preview helper，不再扩展）、D17 记录 `OreoScript`/`ScriptManager` 也纳入命名迁移清单。
- **C# UI 接入 Oreo 设计草案（Follow-up Round 21）**：新增 `specs/ui-integration.md`，采纳外部复核结论冻结独立 `UiFramework`/`UiSoftwareRenderer` 为 preview。文档给出：节点→`Gui`/`[VeraUI]`、状态模板→Oreo 按钮状态/主题、`UiDrawList`→`HudPaint`/`SpriteInstance`、`UiInteraction`→Oreo 命中/焦点/键盘路由的映射；`ui` 回调（或独立 API 表，避免 72→80 震动）的 `Submit`/`PollInput`/`QueryScreen` 协议及线程边界；Phase A（headless 节点/paint/输入一致性测试）→Phase B（`AppState`/`MatchState` 扩展 UI 源、现有 draw pass 与输入入口接入）→Phase C；MVP 切片（面板+标题+Toggle 按钮的指针与 Tab/Enter 两条路径、无扩展零开销）与待决策问题。D1 仍 `OPEN`（仅设计草案），D12 保持 `PARTIAL`。本轮为文档变更，无运行时改动。
- **独立 modify Host API callback / ABI 80（Follow-up Round 22）**：`OreoHostApi` 新增 `modify(ctx, subject, property, op, value, frames, source, group, result*) -> i32`，结构 72→80 字节；schema `host_struct_size=80` 并在 build-and-test 校验；ext-native lib（ABI 测试断言 80）、CoreCLR bridge、SDK `Abi.cs`（新函数指针）、`Component.cs`（`ExtensionContext.TryModify`）、CoreClrHost 假 Host、ext_probe 假 Host、engine `ext_native`（`host_modify_api`）全部同步。engine `ext_modules::host_modify` 增加 `source`/`group` 参数并用于 Modifier 字段、group 计数与同 group 替换。`ShieldComponent` 在 Pack.All probe 中调用 TryModify 并输出 `ShieldComponent modify callback`，build-and-test 新增断言；`ZActionProbeComponent` 在真实引擎帧调用 `TryModify(subject, 39, 0, 0x10000, -1, source=subject, group=0)`，要求 handle>0 并支付 9，ActionProbe credits 断言更新为 `150 + 777 + 9 = 936` 并通过。`build-and-test.ps1` 与 `test-engine.ps1 -Full` 全绿；D5 标为 `CLOSED`（origin 仍为 `ModuleSource::Map`，已文档化）。
- **引擎 `Mods/` 自动发现验证（Follow-up Round 23）**：新增 `mods_dir_auto_discovery_loads_manifest`：在临时目录创建 `Mods/DemoMod/extensions/manifest.json` 并把 FrameOnly pack 复制到 manifest 旁（路径 `OreoPack.FrameOnly.dll` 为相对路径，符合 manifest 禁止绝对路径/`..` 规则）；清空 `OREO_NATIVE_EXTENSIONS` / `OREO_NATIVE_EXTENSIONS_MANIFEST` / `OREO_NATIVE_EXTENSIONS_MODS_DIR`，把进程 cwd 切到临时根并推进 2 tick。断言：`has_loaded_runtime()=true`、`runtime_binds_hook(1)=true`、`serial_object_hooks_active()=false`；随后恢复 cwd、删除临时目录。`test-engine.ps1` 新增该步骤（1 passed）。D6 仍 `PARTIAL`：自动发现与自动分发模式均已验证，完整 Oreo app 启动流程/错误回退仍待完整环境。
- **D8 payload 映射文档化（Follow-up Round 24）**：在 `specs/api/README.md` 新增 ProjectileFrame/Launch payload 映射章节：Hook 22 result 与 wasm `ProjectileStep` 的 velocity/position/flags/data[16] 对应（`data0/data1` 小端 16 字节）；Hook 23 result 为 canonical `PathSpec`；Hook 23 input 仍缺 wasm `ProjectileSpec` 的 `data[16]`/`flags`/`origin[3]` 与引用编码，作为后续 schema 版本差距记录。D8 更新为 `PARTIAL`。
- **Round 24 综合验证**：`build-and-test.ps1` → `ALL BUILD AND PROBE CHECKS PASSED`（7 包、ABI 80、schema 80、`ShieldComponent modify callback` 断言）；`test-engine.ps1 -Full` → `ENGINE REGRESSION CHECKS PASSED`（Pack.All 14 passed、manifest 1、ActionProbe 1、FrameOnly 1、instance Scripts 1×5、Mods auto-discovery 1；全量 6470 passed / 11 failed / 605 ignored，失败均为已知基线）；`package-selfcontained.ps1` → `SELF-CONTAINED CORECLR LAYOUT PASSED`（无 env 自动 `layout=self-contained`）；`bench-gating.ps1` → `GATING BENCHMARK COMPLETED`（none 32.23ms / frame-only 32.49ms / techno-update 59.48ms）。
- **P1 启动（D14 RFC + D19 发现）**：新增 `specs/reentrancy-safety-rfc.md`（问题/风险链、Hook 世界访问矩阵、方案 A/B/C 对比与推荐、队列/overlay/嵌套/状态一致性设计、Phase 1–4、D14 CLOSED 验收标准）。核对源码发现 **D19**：Hook 2/3 在 engine `ext_native` 中无函数/调用点（仅 ext_probe 合成）；Hook 1/16/17 未安装 WorldGuard，Host get/set/action/modify 返回 2。已修正文档并将 D19 登记为 OPEN；实施前冻结新增 API/包扩面。本轮为设计/文档变更。
- **P1 Round 1（D14 Phase 1 原型）**：`ext_native.rs` 新增 env 门控 `OREO_EXT_SAFE_DISPATCH` 的 safe-dispatch 原型：`SAFE_ACTIVE` + `SAFE_FRAMES` 栈（queue/staged Health）；per-subject Hook 回调期间 `host_get` 只读、`host_set`/`host_modify` 返回 4、未迁移 Action 返回 4，`host_action` 仅 `Heal(1007)`/`Remove(1004)` 入队并返回 staged 值；回调返回后丢弃 WorldGuard、用自身 `&mut Simulation` 安全点 drain；`Remove` 调 `uninit_with_context` 并让嵌套 ObjectDestroyed 走独立 safe frame+drain。`TechnoOnlyDemo/SafeDispatchProbeComponent.cs`（Hook 6+5，cell(7,7)）排队 outer Heal(+7)+Remove、nested 读 257 后排队 Heal(+5)/Heal(+1)；`safe_dispatch_phase1_heal_and_staged_health` 断言 queued=4、applied=4、staged_reads=2、实体最终移除且 state 非空。`test-engine.ps1` 新增步骤；`build-and-test.ps1` 全绿；`test-engine.ps1 -Full` 全绿（Pack.All 15、manifest 1、ActionProbe 1、FrameOnly 1、Scripts 5、Mods 1、safe-dispatch 1；全量 6471 passed / 11 baseline failed）。D14 仍 PARTIAL（Phase 2 全 Action 迁移/清理门控、Phase 3 D19、Miri 未做）。
- **P1 Round 2（D14 Phase 2：全 Action/Set/Modify 迁移）**：`SafeFrame` 增加 `staged_props`/`staged_credits` 与 provisional token；`host_action` 安全模式改为全部 19 Action 入队并返回投影结果（Heal/Damage/AddMoney/SetMission/SetOwner/Teleport 等 staged；Log 立即；Modify/CreateObject 返回 positive token，drain 绑真实 handle/id）；`host_set` 6 项属性全部入队+staged Get（修复 Ammo max≤0 时 clamp panic，保留 current）；`host_modify_api` 入队；drain 临时 `WorldGuard` 下复用旧 `host_action`/`host_set`/`host_modify_api` 应用。`runs_real_frames_with_action_probe_damage_and_kill` 现在设 `OREO_EXT_SAFE_DISPATCH=1` 运行并断言 safe 队列/应用计数增长：ActionProbe 19/19 Action、credits 936、实体数、Convert 类型等断言全部通过；Phase 1 嵌套 safe 测试仍通过；`test-engine.ps1 -Full` 全绿（6471 passed / 11 baseline failed）。D14 仍 PARTIAL（非 subject Hook 旧路径、投影/token 精确化、env 门控/计数清理、D19、Miri 未做）。
- **P1 Round 3（D14：safe 框架覆盖全部有 world 的 Hook）**：新增通用 `dispatch_with_world_value`/`dispatch_with_world`（safe 模式 push SafeFrame→只读 WorldGuard→dispatch→安全点 drain；非 safe 走旧路径）；`dispatch_subject_hook`（5–12/14/15）与 `object_created`(4)、`super_weapon_launch`(13)、`techno_fire_at`(18)、`bullet_detonate`(19)、`logic_update`(20)、`logic_late_update`(21)、`projectile_frame`(22)、`projectile_launch`(23) 全部改走 helper。`test-engine.ps1` 的 5 个 Scripts 测试改为在 `OREO_EXT_SAFE_DISPATCH=1` 下运行并全部通过；ActionProbe 以 safe 模式通过（19/19、credits 936）；Phase 1 嵌套测试通过；`test-engine.ps1 -Full` 全绿（6471 passed / 11 baseline failed）。D14 仍 PARTIAL（Hook 1/16/17 无 world、2/3 未接入（D19）、投影/token 精确化、env 门控/计数清理、Miri 未做）。
- **P1 Round 4（D19：Hook 1/16/17 world 上下文）**：`frame_end(sim, rules, frame)` 由 `master_frame` 传入 `self, rules`；`techno_receive_damage(sim, rules, ...)`/`take_damage(sim, rules, ...)` 由 `world_receiver`/`receiver_health` 传入 world/rules；三者改用 `dispatch_with_world*`，safe 模式下也可读世界/入队写，旧模式也有 WorldGuard。新增 `TechnoOnlyDemo/DamageDecisionProbeComponent.cs`（Hook 16/17：Health==250 时将 damage 40 判为 33/31）与 `decision_hooks_have_world_context`（safe 模式：16→Some(33)、17→Some(31)、41→None）通过；`build-and-test.ps1` 全绿（TechnoOnly 重发布）；`test-engine.ps1 -Full` 全绿（Pack.All 16、manifest 1、ActionProbe 1、FrameOnly 1、Scripts×5、Mods 1、safe 1、decision 1；全量 6472 passed / 11 baseline failed）。D19 更新为 PARTIAL（仅剩 Hook 2/3 未接入）；D14 仍 PARTIAL（投影/token、env 门控/计数、Miri）。
- **P1 Round 5（D14 safe-dispatch 默认化）**：删除 `OREO_EXT_SAFE_DISPATCH` env 门控分支、`safe_dispatch_enabled` 与 `SAFE_PROTO_QUEUED/APPLIED/STAGED_READS` 原型计数；`dispatch_with_world_value` 始终 safe（push SafeFrame→只读 WorldGuard→dispatch→安全点 drain）；`SafeDispatchProbeComponent` 嵌套回调在 staged 262 成功后 `AddMoney(house1,7)`，`safe_dispatch_phase1_heal_and_staged_health` 改为行为断言（credits +7、实体移除、state 非空）；`test-engine.ps1` 移除 safe env 设置/清理；ActionProbe/Scripts/decision 测试在默认路径通过。`build-and-test.ps1` 全绿；`test-engine.ps1 -Full` 全绿（6472 passed / 11 baseline failed）；`package-selfcontained.ps1` 通过；`bench-gating.ps1` 复测 none 34.11ms / frame-only 32.62ms / techno-update 61.82ms。D14 仍 PARTIAL（投影/token 精确化、drain 复用旧 Host 回调、Hook 2/3、Miri）。
- **P1 Round 6（D14 投影精确化 + 队列一致性）**：Convert(1035) staged Type 在目标类型名已 intern 时取真实目标类型 handle（`interner.get` + `type_handle`），否则退回 distinct 临时值；drain `Heal` 跳过 `object_is_pending_delete` 目标（Remove 后陈旧 Heal 不生效）；新增 `safe_queue_consistency_missing_and_duplicate_targets`（kept Heal+5=255、removed pending delete、陈旧 Heal/重复 Remove/缺失目标 Heal 安全失败无 panic；移除并行测试下不稳定的 state_hash 断言并说明）。`test-engine.ps1 -Full` 全绿（Pack.All 17；全量 6473 passed / 11 baseline failed）。D14 仍 PARTIAL（Damage/SetMission/Modify/CreateObject 投影与 token、drain 直接应用改造、D19 2/3、Miri）。
- **Round 48 收尾验证**：`build-and-test.ps1` → `ALL BUILD AND PROBE CHECKS PASSED`；`test-engine.ps1 -Full` → 完整 7076 测试 6460 passed / 11 failed / 605 ignored（已知基线），Pack.All 4 passed、manifest 多 pack 1 passed、ActionProbe 三组件 1 passed。修复 `test-engine.ps1` 在基线感知通过后仍继承 cargo 非零退出码的问题（新增显式 `exit 0`），脚本退出码现为 0。至此当前原型收尾完成；剩余偏差见下方“明确未完成 / 已知限制”，其中最大项为 UI 原型尚未接入 Oreo 真实渲染/输入路径。
- **Follow-up Round 1（偏差账本建立）**：新增 `I:\vera\DEVIATIONS.md`，以 D1–D12 结构化登记全部已知偏差（UI 引擎接入、4 个 Action 真实帧覆盖、零售回归、11 基线、modifiers callback、CoreCLR 自动拉起/模式选择、Hook 时序、ProjectileFrame/Launch payload、snapshot 迁移兼容、Windows x64 bridge、多 pack 冲突、UI 键盘/焦点输入）；本文件与 `specs/api/README.md`、`specs/hook-callsite-mapping.md` §7、`specs/oreo-csharp-extension-layer.md` §17 均已加上引用，后续每轮核对维护，不静默删除。
- **Host API Action Teleport（1010，Round 20）**：`host_action` 新增 action 1010：`value` 按 cell 引用解码（`decode_ref`，引用 kind bits 48..52 = 2，x/y 在 payload）；要求目标存活、未 Limbo、未作为乘客、类别为地面 Unit 或 Infantry；使用 `chrono_warp_coord` 计算落点后调用生产 `Simulation::foot_chrono_warp_to`（含规则/overlay registry）；成功 result=1，拒绝/无法进入返回 3，非法引用返回 6，无 rules 返回 2。`ShieldComponent` 调用 `TryAction(Teleport, Subject, 0x0002_0000_000A_000A)`（cell 10,10），fake host 日志 `teleport action`。当前样例状态：probe/CoreCLR host 原始 **444 字节**，engine `state_bytes` **452 字节**，多 pack bridge **472 字节**（engine 480 字节）；`build-and-test.ps1` 全绿，`test-engine.ps1` 的 4+1+1 项实测通过。
- **ActionProbe 真实验证 Teleport + Damage + Kill（Round 21）**：`ActionProbeComponent` 在 `OnTechnoUpdate` 开头先对目标调用 `Teleport` 到 cell (10,10)；若 Teleport 被拒绝则直接返回（不会继续 Damage/Kill）；只有 Teleport 成功后才读取 Health → Damage(10) → 回读确认下降 → Kill。真实引擎测试因此同时验证 Teleport 返回成功（warp 已 arm；由于传送是异步的，不立即断言 Cell 位置）、Damage 生效与 Kill 移除目标。实测：1 passed。限制：Teleport 仅确认“动作被接受/成功”，未在后续帧断言最终落点。
- **Host API Action DetonateWarhead（1026，Round 22）**：`host_action` 新增 action 1026：`target` 按 cell 引用解码（`decode_ref`），`value` 为伤害（负数返回 5）；使用 `NativeCellQuery::canonical` + `native_cell_own_coords` 求 cell 中心，调用生产 `world_receiver::apply_area_damage`（第一个 warhead `rules.warhead_at(0)`，`affects_tiberium=true`，无 attacker），并在 bridge state 变化时发布 `TriggerEffect::BridgeStateChanged`。`ShieldComponent` 调用 `TryAction(DetonateWarhead, cell_ref(10,10), 10)`，fake host 日志 `detonate action`。当前样例状态：probe/CoreCLR host 原始 **452 字节**，engine `state_bytes` **460 字节**，多 pack bridge **480 字节**（engine 488 字节）；`build-and-test.ps1` 与 `test-engine.ps1`（4+1+1）通过。限制：当前仅 fake-host 探针覆盖，未在真实引擎帧内断言该 Action 结果；warhead 固定为索引 0。
- **Host API Action Convert（1035，Round 23）**：`host_action` 新增 action 1035：`value` 为 `rules.all_objects()` 中的对象类型索引，取到 `ObjectType` 后构造 `TechnoTypeReference { category, id }`，调用生产 `Simulation::convert_techno_type(target, &destination, rules, &mut FrameEffects::default())`；成功 result=1，转换被拒绝/类型不匹配返回 3，非法索引返回 5。`ShieldComponent` 调用 `TryAction(Convert, Subject, 0)`，fake host 日志 `convert action`。当前样例状态：probe/CoreCLR host 原始 **460 字节**，engine `state_bytes` **468 字节**，多 pack bridge **488 字节**（engine 496 字节）；`build-and-test.ps1` 与 `test-engine.ps1`（4+1+1）通过。限制：仅 fake-host 探针覆盖；未实现 wasm 扩展的 conversion hold/frames 记录。
- **Host API Action FireWeapon（1000，Round 24）**：`host_action` 新增 action 1000：`target` 为射击者对象，`value` 为武器槽 0/1（其余返回 5）；要求目标存活、非 Limbo 且已有当前 `attack_target`（否则返回 3）；通过 `commit_fire_visit(FireVisit::Direct { id, target, weapon_index })` 进入生产 FireAt 直接路径，bridge state 改变时发布 `TriggerEffect::BridgeStateChanged`；成功 result=1。`ShieldComponent` 调用 `TryAction(FireWeapon, Subject, 0)`，fake host 日志 `fire weapon action`。当前样例状态：probe/CoreCLR host 原始 **468 字节**，engine `state_bytes` **476 字节**，多 pack bridge **496 字节**（engine 504 字节）；`build-and-test.ps1` 与 `test-engine.ps1`（4+1+1）通过。限制：仅 fake-host 探针覆盖；不指定瞄准 cell/other，只打当前目标；未做 GetFireError 预检查（需调用方保证可开火）。
- **Host API Action SpawnAnim（1002，Round 25）**：`host_action` 新增 action 1002：`target` 按 cell 引用解码，`value` 为动画类型索引（`rules.anim_type_runtime_key_by_index` 不存在则返回 5）；使用 house=None 调用生产 `anim_class::trigger_play_anim_at_cell`（stock action 41 的 owner），成功 result=1，拒绝返回 3。`ShieldComponent` 调用 `TryAction(SpawnAnim, cell_ref(10,10), 0)`，fake host 日志 `spawn anim action`。当前样例状态：probe/CoreCLR host 原始 **476 字节**，engine `state_bytes` **484 字节**，多 pack bridge **504 字节**（engine 512 字节）；`build-and-test.ps1` 与 `test-engine.ps1`（4+1+1）通过。限制：仅 fake-host 探针覆盖；house 固定为 None，未支持 house 参数。
- **Host API Action AttachAnim（1003，Round 26）**：`host_action` 新增 action 1003：`target` 为附着目标对象，`value` 为动画类型索引；要求目标 `object_alive`，动画索引存在；使用 `hold=false` 调用生产 `ext_modules::held::spawn_attached_anim`（为此将 `held` 模块与 `spawn_attached_anim` 可见性放宽为 `pub(crate)`），成功 result=1，拒绝返回 3。`ShieldComponent` 调用 `TryAction(AttachAnim, Subject, 0)`，fake host 日志 `attach anim action`。当前样例状态：probe/CoreCLR host 原始 **484 字节**，engine `state_bytes` **492 字节**，多 pack bridge **512 字节**（engine 520 字节）；`build-and-test.ps1` 与 `test-engine.ps1`（4+1+1）通过。限制：仅 fake-host 探针覆盖；只支持 hold=false（不支持持久附着/循环帧数）。
- **Host API Action AllowType（1016，Round 27）**：`host_action` 新增 action 1016：`target` 按 house 引用解码（`Ref::House(index)`），`value` 为 `rules.all_objects()` 中的对象类型索引；校验 House 与类型存在后，通过新增的 `ext_modules::host_allow_type` 转发到私有 `held.allow_type(house, type_id, true)`（固定 allow=true）；成功 result=1，非法引用返回 6，House 不存在返回 3，非法类型索引返回 5。`ShieldComponent` 调用 `TryAction(AllowType, house_ref(0), 0)`，fake host 日志 `allow type action`。当前样例状态：probe/CoreCLR host 原始 **492 字节**，engine `state_bytes` **500 字节**，多 pack bridge **520 字节**（engine 528 字节）；`build-and-test.ps1` 与 `test-engine.ps1`（4+1+1）通过。限制：仅 allow=true；仅 fake-host 探针覆盖，真实帧未断言。
- **Host API Action LaunchSuperWeapon（1001，Round 29）**：`host_action` 新增 action 1001：`target` 按 house 引用解码，`value` 为 `rules.super_weapon_order` 索引；校验 House、`base_center()` 与超武类型名后调用生产 `Simulation::fire_super_weapon(..., Some(rules.overlay_registry()), &mut effects, false)`（目标为 House base center，manual 目标源）；成功 result=1，非法引用返回 6，House/base center 不存在返回 3，超武索引/类型无效返回 5。`ShieldComponent` 调用 `TryAction(LaunchSuperWeapon, house_ref(0), 0)`，fake host 日志 `launch super action`。当前样例状态：probe/CoreCLR host 原始 **500 字节**，engine `state_bytes` **508 字节**，多 pack bridge **528 字节**（engine 536 字节）；`build-and-test.ps1` 与 `test-engine.ps1`（4+1+1）通过。限制：仅 fake-host 探针覆盖；超武目标固定为 House base center，不支持显式 cell 目标。
- **Host API Action CreateObject（1008，Round 30）**：`host_action` 新增 action 1008：`target` 按 cell 引用解码；`value` 为打包字段 `house_index << 32 | type_index`（house 为 `houses.order()` 注册索引，type 为 `rules.all_objects()` 索引）；求 cell 中心后调用生产 `construct_object_limbo_at_height` + `reveal_constructed_object_at_coord_with_overlay_context(..., PlacementEvidence::EvaluateMark, ...)`，建筑调用 `grand_opening`；result 返回 placed object id；非法引用返回 6，House/cell 不存在返回 3，类型索引无效返回 5。`ShieldComponent` 调用 `TryAction(CreateObject, cell_ref(10,10), 0)`，fake host 日志 `create object action`。当前样例状态：probe/CoreCLR host 原始 **508 字节**，engine `state_bytes` **516 字节**，多 pack bridge **536 字节**（engine 544 字节）；`build-and-test.ps1` 与 `test-engine.ps1`（4+1+1）通过。限制：仅 fake-host 探针覆盖；不支持 factory 目标、mission 参数或显式高度；value 打包编码为原型约定。
- **Host API Action SetVar（1024，Round 31）**：`host_action` 新增 action 1024：`target` 转为变量 id（i32），`value` 为写入值；通过新增 `ext_modules::host_set_var` 检查 `vars.scope(var)`，仅 `None`/`Global` 允许，调用 `write_module_var(..., scope=0, var, value)`；成功 result=1，非全局作用域变量返回 3，非法/写入失败返回 5。`ShieldComponent` 调用 `TryAction(SetVar, 1, 42)`，fake host 日志 `set var action`。当前样例状态：probe/CoreCLR host 原始 **516 字节**，engine `state_bytes` **524 字节**，多 pack bridge **544 字节**（engine 552 字节）；`build-and-test.ps1` 与 `test-engine.ps1`（4+1+1）通过。限制：仅全局变量；House/Object 作用域变量不支持；仅 fake-host 探针覆盖。
- **Host API Action Modify（1022，Round 34）与 modifiers**：`host_action` 新增 action 1022：`target` 为对象 id 或 house 引用；`value` 打包 `frames(i16 高 16 位) | op(8 位) | property_id(8 位) | amount(i32 低 32 位)`；通过新增 `ext_modules::host_modify` 将属性名映射到 `Stat::wired_property`，构造 `Modifier { origin: ModuleSource::Map, source: 0, group: 0, expires: frame + frames 或 None }`，调用 `ModifierStore::insert`（刷新对象/房屋 modifier terms），result 返回 modifier handle。支持 38–43 等已接线属性；非法 target/属性/op 返回 6/4/5，对象/House 不匹配或配额满返回 3。`ShieldComponent` 调用 `Modify`（FirepowerMultiplier Add 1.0，frames=-1），fake host 日志 `modify action`。当前样例状态：probe/CoreCLR host 原始 **524 字节**，engine `state_bytes` **532 字节**，多 pack bridge **552 字节**（engine 560 字节）；`build-and-test.ps1` 与 `test-engine.ps1`（4+1+1）通过。限制：Modify 仅 fake-host 探针覆盖；未发出 `ModifierStart/Stacks/Expire` 模块事件、未调用 `refresh_rates_after_removal`/house factory rate 刷新；origin 复用 `ModuleSource::Map`；仍无独立 `modify` Host API 函数。
- **Reentrant 状态访问与 Remove Action（1004）**：`with_state` 改为可重入（线程局部深度 + 稳定指针；外层仍持 MutexGuard，嵌套 Hook/Host API 不再死锁），`NativeState` 访问改为共享引用。`host_action` 新增 action 1004（Remove）：调用 `Simulation::uninit_with_context(target, UninitContext::new(rules))`（会触发嵌套 ObjectDestroyed/TechnoRemove Hook，因此先决条件是可重入状态）；`ShieldComponent` 调用 `TryAction(Remove, Subject, 0)` 并输出 `remove action`；状态长度 372 → 380 字节。

### 2.5 CoreCLR 后端原型

- `extensions/samples/CoreClrHost`：managed host，加载 `Pack.CoreClr`，通过 `OreoManagedEntry` 调用生成 dispatch/状态；`--manifest` 可选择 `runtimes.coreclr` 并校验 sha256/components；同时执行 UI 预览与命中测试。
- `I:\vera\ext-coreclr-bridge`（Rust cdylib）：导出同一套 `oreo_ext_*` ABI；动态加载 `hostfxr.dll`，用 `hostfxr_initialize_for_runtime_config` + `hostfxr_get_runtime_delegate` + `load_assembly_and_get_function_pointer` 获取 `OreoRuntimeExports` 函数指针并转发。
- 三路（NativeAOT probe、CoreCLR host、native bridge）实测一致：Hook 结果一致、状态 332 字节、determinism PASS、绑定过滤无泄露。
- bridge 配置当前通过 `OREO_CORECLR_PACK`/`OREO_CORECLR_RUNTIMECONFIG` env（manifest 驱动时由 `ext_probe`/引擎注入）。
- **多 pack bridge（Round 8）**：`OREO_CORECLR_PACK` 支持 `;` 分隔的多个 managed pack，bridge 在同一个 CoreCLR runtime context 中加载全部 pack，聚合 descriptor（component_count/capabilities）、依次 initialize/shutdown/dispatch；`save_state` 对每个 pack 输出 8 字节长度前缀 + 状态，`load_state` 按相同格式回放。新增单组件 pack `Pack.CoreClr.Damage` / `Pack.CoreClr.Projectile`；`artifacts/probe-coreclr-bridge-multipack.txt` 验证 `components=2`、两个组件均注册并触发 Hook、`save_state -> 424 bytes`、`save/load determinism: PASS`；`build-and-test.ps1` 已包含该步骤。
- **Manifest 多 pack（Round 9）**：`coreclr` manifest 条目新增可选 `packs` 数组（`path` 变可选）；未指定 `runtimeconfig` 时取第一个 pack 的 `.runtimeconfig.json`；`ext_probe` 与引擎 `ext_native` 都解析该字段并设置 `OREO_CORECLR_PACK` 为 `;` 列表；`sha256` 在多 pack 时校验第一个 pack。新增 `manifest.coreclr.multipack.json`，`artifacts/probe-manifest-coreclr-bridge-multipack.txt` 验证 `components=2`、`save_state -> 424 bytes`、determinism PASS；`cargo check -p vera20k-core` 通过。
- **CoreCLR 分发目录布局（Round 16）**：`build-and-test.ps1` 生成 `artifacts/dist/OreoSampleCoreClr/`：`manifest.json`（相对 `packs` 路径）、`packs/damage/`、`packs/projectile/`、`bridge/oreo_coreclr_bridge.dll`；用 `ext_probe --manifest artifacts/dist/OreoSampleCoreClr/manifest.json` 验证该独立目录布局（`components=2`、状态 464 字节、determinism PASS、无绑定过滤泄露）。这是 framework-dependent 的打包布局原型，不携带 CoreCLR runtime 本体。
- **Bridge 可重入与真实帧多 pack 测试（Round 10）**：修复 CoreCLR bridge 在真实引擎中嵌套 Hook 死锁的问题——`with_bridge` 改为线程局部深度 + 稳定指针（外层持 `MutexGuard`，同线程嵌套 `oreo_ext_dispatch` 复用指针不再二次加锁），使 Hook 内 Host API Action 触发嵌套 dispatch 可安全执行。新增 `sim::ext_native::tests::runs_real_frames_with_manifest_multipack_bridge`（`OREO_EXT_TEST_MANIFEST=.../manifest.coreclr.multipack.json`）：真实 `advance_tick` 帧通过 manifest 加载双 pack bridge，验证 `state_bytes()` 432 字节（8 引擎前缀 + 424 两 pack 状态）、Remove Action 经 bridge 移除 MTNK、`state_hash()` 稳定；实测通过。

### 2.6 M3 UI/渲染/输入原型

- `UiFramework`：`UiNode`/`UiStateTemplate`/`UiDrawList`（Rect/Text/Sprite + Layer 稳定排序）/`UiRender`/`UiInput.HitTest`；
- **指针交互状态机（Round 14）**：`UiInteraction` 在节点树上维护 hover / press / release-click，交互节点 `Interactive=true` 的 `State` 由状态机驱动，并支持 `OnClick` 回调；CoreCLR host 模拟 hover → press → release 点击 `Toggle` 按钮，`OnClick` 将文本改为 `Toggled`，输出 `ui prototype: commands=5 ppm=86415 hit=button clicked=True clicks=1 text=Toggled`。
- `UiSoftwareRenderer`：把批量绘制命令光栅化为 240×120 PPM；CoreCLR host 生成 `artifacts/ui-preview.ppm`（PNG 见 `artifacts/ui-preview.png`）与点击后的 `artifacts/ui-preview-clicked.ppm`；`build-and-test.ps1` 断言两个预览文件均写出。
- 状态模板 Hover/Pressed 按钮、标题与背景及点击文本切换均已验证可渲染。

### 2.7 验证脚本与产物

`I:\vera\build-and-test.ps1` 当前执行：
1. API schema JSON + `host_struct_size=72` + schema/SDK 常量同步校验；
2. NativeAOT 三包发布；
3. `cargo test --offline`（ABI 尺寸测试）；
4. 直接路径 probe（多组件 Pack、两个独立 DLL）；
5. manifest probe（旧数组、spec、sha256、mods-dir）；
6. 四类负向 manifest 回归；
7. CoreCLR：`Pack.CoreClr` 及两个单组件 pack 构建、CoreCLR host（含 UI 预览与点击预览）、CoreCLR manifest、native bridge（env 模式 + manifest 模式 + 多 pack 模式）、packaged 分发目录布局验证；
8. 泄漏检查（绑定过滤）。

`I:\vera\test-engine.ps1`（引擎侧回归，需先跑过 `build-and-test.ps1`）：

- `cargo check -p vera20k-core`；
- `OREO_EXT_TEST_RUNTIME=<Pack.All.dll>` 下 `sim::ext_native::tests`（4 passed）；
- `OREO_EXT_TEST_MANIFEST=<manifest.coreclr.multipack.json>` 下多 pack manifest 真实帧测试（1 passed）；
- `OREO_EXT_TEST_ACTION_PROBE=<Pack.ActionProbe.dll>` 下 Damage/Kill 真实帧测试（1 passed）；
- 可选 `-Full`：运行完整 Oreo core lib 测试，解析 `test result`，若失败数超过已知基线 11 则报错。

产物：
- `artifacts/probe-pack-all.txt`
- `artifacts/probe-independent-dlls.txt`
- `artifacts/probe-manifest-all.txt`
- `artifacts/probe-manifest-independent.txt`
- `artifacts/probe-manifest-spec.txt`
- `artifacts/probe-manifest-sha256.txt`
- `artifacts/probe-mods-dir.txt`
- `artifacts/coreclr-host.txt`
- `artifacts/coreclr-manifest.txt`
- `artifacts/probe-coreclr-bridge.txt`
- `artifacts/probe-manifest-coreclr-bridge.txt`
- `artifacts/probe-manifest-coreclr-bridge-multipack.txt` / `artifacts/probe-coreclr-dist.txt` / `artifacts/dist/OreoSampleCoreClr/`
- `artifacts/ui-preview.ppm` / `artifacts/ui-preview.png` / `artifacts/ui-preview-clicked.ppm` / `artifacts/ui-preview-clicked.png`
- `artifacts/oreo-core-check.log`

## 3. 已确认决策

- 仅服务自有 mod；联机仅同 mod 玩家；接受 trusted native 扩展；不做公开第三方 mod 生态/签名白名单/联机防作弊。
- V1 同时支持 NativeAOT Pack（默认）与独立 NativeAOT Component DLL；CoreCLR 可选后端（本阶段已做原型）。
- 同 mod 联机固定同一 Backend；manifest/组件/状态一致性校验。
- M1 只做模拟侧；UI/渲染/输入放 M3。
- UI/渲染复用 Oreo `veraui.ini`/`[VeraUI]`、状态模板、渲染管线（当前仍是 SDK 原型，尚未接入）。
- 当前以 fork 为主，引擎侧独立模块/feature、additive 通用 Hook。
- CoreCLR 支持 self-contained 与 framework-dependent 两种分发模式（尚未打包实现）。

## 4. 明确未完成 / 已知限制

- **真实对局/存档回归**：未运行 Oreo 实际零售对局或真实零售存档读档回归；`GameSnapshot` 新增 `ext_native_state` 改变 snapshot layout 哈希（迁移表已更新为 `EXT_NATIVE_STATE = 0x990D_9F3C`，旧布局按空扩展状态迁移）；合成竞技场快照的扩展状态保存/恢复已由集成测试覆盖（见下），完整零售对局与真实存档尚未验证。
- **ext_native 真实帧集成测试（Round 4/5/7）**：`sim::ext_native::tests::runs_real_frames_with_native_hooks_and_state_hash`：加载 `Pack.All`，用 `rival_arena` + MTNK 运行 3 个真实 `advance_tick` 帧；验证 `state_bytes()` 导出 404 字节（8 字节 runtime 长度前缀 + 396 字节 OEX1 状态）、`state_hash()` 稳定；样例 `OnTechnoUpdate` 的 Remove Action 实际移除了 MTNK，证明真实引擎帧内 Hook 已触发且可重入状态分发未死锁；随后 `GameSnapshot::save` → `GameSnapshot::load`，断言 `state_bytes()` 与保存前完全一致，证明 snapshot admission 调用运行时 `load_state` 恢复扩展状态。`OREO_EXT_TEST_RUNTIME=...` 下 `sim::ext_native::tests` 2/2 通过。
- **引擎测试编译阻塞已修复**：Round 1 处理了快照中 10 个既有测试编译错误（`skirmish_launch::battle_session` re-export、`Simulation::multiplayer_frame_checksum_for_test` 测试辅助、lightning/psychic/passenger 测试对当前字段类型的解引用），`cargo test -p vera20k-core --lib --no-run` 可以编译出 7073 个测试的二进制。
- **引擎回归 Round 2/3**：
  - 修复 snapshot layout 迁移：新增 `EXT_NATIVE_STATE = 0x990D_9F3C` 作为当前 writer 目标，旧的 `ARES_TEMPORAL_EFFECT_VISIBILITY = 0x8F60_FEF4` 作为前一布局，并在所有旧布局的 `absent_fields` 中加入 `("GameSnapshot", ["ext_native_state"])`；`the_current_writer_layout...`、`the_predecessor...` 等迁移测试通过（11 passed / 3 failed，3 个失败是上游 main 的 `.sav` 夹具与当前快照代码版本不匹配）。
  - 新增 `.cargo/config.toml` 设置 `RUST_MIN_STACK=16777216`，避免 debug 测试线程在 `GameSnapshot` 传值时栈溢出。
  - 修复 `frame_profile::area` 同槽嵌套 area 的 `outer` 语义（`frame_profile::tests` 7/7 通过）。
  - 从上游拉取缺失的 Oracle/夹具文件（Round 3 补齐 596+17+若干后续夹具，共约 122MB）；受影响测试组现在全部通过：`turn_streams_tests` 13/13、`lightning_storm_tests` 14/14、`psychic_dominator_tests` 7/7、`passenger_deletion::tests` 4/4、`scenario_bootstrap::tests` 22/22、`frame_profile::tests` 7/7、`projectile::launch::tests::original_fireat...` 通过。
  - `sim::ext_native::tests::loads_a_native_pack_and_dispatches_the_damage_decision` 在真实引擎 crate 内加载 `Pack.All`，通过（1 passed）。
  - **完整 7074 测试 Round 6 结果**：**6458 passed / 11 failed / 605 ignored**，`cannot read test fixture` 为 **0**。剩余 11 个失败均非扩展层：6 个上游 `.sav` 夹具与当前快照解码不匹配（migration 3、factory_ai 1、manager_store 2）、2 个 object_turn 内存/查询上限（`Seldom=808 > 712`；idle tank 127 lookups > 126）、3 个 gameplay 基线（gate_runtime、ares_prerequisite_lifecycle、world_spawn）。Round 6 已修复 2 个 snapshot OverlayGrid wire 测试（wire 结构补 `violet_walls`），并在 `object_ai_visit_one_with_effects` 无加载 runtime 时提前返回，避免 stock 路径额外 entity/projectile 查询（lookups 128 → 127）。结果见 `artifacts/engine-regression-summary.txt` 与 `artifacts/engine-full-test.log`。
- **Hook 语义精度**：ObjectCreated 在 reveal 成功点、ObjectDestroyed 在 UnInit 开始点、LogicUpdate/LogicLateUpdate 在 run_logic_suffix 边界，均为原型级粗粒度；TechnoFireAt 在准入后发射入口而非 FireAt 函数最入口；ProjectileFrame/Launch 的 payload 字段为原型形状（与 wasm 附录最终语义仍有差异）。
- **Host API**：Get 实现 Type/Owner/Category/Health/Strength/HealthPercent/X/Y/Z/Cell/Mission/Target/Rank/Ammo/Cloaked（Type 为 `type_ref(NAME_TECHNO_TYPE, handle)`）；Set 实现 Owner/Health/HealthPercent/Mission/Rank/Ammo；Action 已覆盖 schema 中全部 19 项（1000–1035，含 Modify 1022）；modifiers 通过 Modify 接入 `ModifierStore`（rate 刷新与 ModifierStart/Stacks/Expire 模块事件已接入）。**19/19 个 Action 均有 ActionProbe 三组件真实引擎帧专项断言**：ZActionProbe（Log/AddMoney/SetMission/SetOwner/Remove/Heal/Teleport/Damage/Kill）、UtilityProbe（Modify/DetonateWarhead/AllowType/SpawnAnim/AttachAnim/FireWeapon/LaunchSuperWeapon/SetVar/CreateObject）、ConvertProbe（Convert）；ReentrancyProbe 验证 ObjectDestroyed 钩子内嵌套 AddMoney。Host get/set/action 在 WorldGuard 重入深度 >32 时返回 7（`HOST_WORLD_REFUSED`）；跨线程访问因 thread-local world 返回 2。D2、D13 已 `CLOSED`；D14 为 `PARTIAL`。
- **CoreCLR**：bridge 原型仅 Windows x64；已有 framework-dependent 布局（`artifacts/dist/OreoSampleCoreClr`）与 self-contained 布局（`artifacts/dist/OreoSampleCoreClrSelfContained`，经 `package-selfcontained.ps1` 捆绑 runtime+hostfxr）；`ext_probe` 与 engine `ext_native` 现在会根据 manifest 同级 `runtime/` 自动选择 self-contained 并设置 `DOTNET_ROOT`/`OREO_HOSTFXR`，否则 framework-dependent，显式 env 优先；两种布局均已无 env 自动验证。尚未在完整 Oreo app 启动流程/自动发现 `Mods/` 场景下做端到端拉起验证；多 pack 已通过 `OREO_CORECLR_PACK` 的 `;` 列表及 manifest `packs` 数组支持（要求共享同一 runtimeconfig），并已由真实帧引擎测试覆盖；多 pack 同时处理同一 Hook 时结果以最后处理的 pack 为准（未做冲突仲裁）。
- **UI**：SDK 节点树/批量命令/软件预览原型，未接入 Oreo 实际 `veraui.ini`/`[VeraUI]` 解析、GPU draw pass、真实输入事件；字形仅有限集合。
- **完整测试**：完整 7076 测试已跑通夹具加载（6460 passed / 11 failed / 605 ignored，fixture 缺失为 0；新增的 ext_native 真实帧/多 pack/ActionProbe 测试在对应 env 未设置时提前返回，故全量运行计为通过）；剩余 11 个失败属于上游 `.sav` 夹具解码不匹配或快照基线差异（详见上文）。要全绿需同步这些测试夹具/基线。
- **完整 API schema 生成器**：目前 schema + 手写常量一致性校验，尚未从 schema 自动生成全部 SDK/Rust 结构体与 payload/result 绑定。
- **多 GC/独立 DLL 开销**：未量化基准。

## 5. 建议后续顺序

1. 在完整 Oreo 工程中跑真实对局/存档回归，处理 snapshot layout 兼容与扩展状态恢复；把 Hook 时序对齐 DP 精确点。
2. 扩展 Host API（Damage 走真实 receiver 管线、Remove/Kill/SetOwner、更多属性/Set/modifiers）并补齐 ABI schema 生成。
3. CoreCLR bridge 由 manifest 自动配置、支持多 pack 与 self-contained/framework-dependent 分发。
4. UI 原型接入 Oreo `veraui.ini`/`[VeraUI]`/渲染管线与真实输入路由（SDK 层 hover/press/click 状态机已实现，尚未接入引擎渲染/输入）。
5. 补齐完整测试与性能基准。

## 6. 运行方式

```powershell
cd I:\vera
& .\build-and-test.ps1
```

或分项：

```powershell
# 引擎编译检查（完整测试当前快照不可运行）
cd I:\vera\Oreo
$env:Path="$env:USERPROFILE\.cargo\bin;$env:Path"
cargo check -p vera20k-core

# ext-native ABI 测试
cd I:\vera\ext-native
cargo test --offline

# 直接加载 NativeAOT 多组件 Pack
cargo run --offline --bin ext_probe -- `
  'I:\vera\extensions\samples\Pack.All\bin\Release\net10.0\win-x64\publish\OreoPack.All.dll'

# manifest / mods-dir 模式
cargo run --offline --bin ext_probe -- --manifest 'I:\vera\extensions\samples\manifest.spec.json'
cargo run --offline --bin ext_probe -- --mods-dir 'I:\vera\artifacts\Mods'

# CoreCLR host（含 UI 预览）
$env:OREO_UI_PREVIEW = 'I:\vera\artifacts\ui-preview.ppm'
dotnet 'I:\vera\extensions\samples\CoreClrHost\bin\Release\net10.0\Oreo.CoreClrHost.dll' `
  'I:\vera\extensions\samples\Pack.CoreClr\bin\Release\net10.0\OreoPack.CoreClr.dll'
```

- **P1 Round 7（D14 关闭，D20 登记）**：`CURRENT_WORLD` 改为 `Cell<*const Simulation>`、WorldGuard 只保存 const；`host_action`/`host_set`/`host_modify_api` 仅在 `SAFE_ACTIVE` 回调中入队（只读 `&*`），非回调返回 4；从旧 Host 回调抽取 `apply_host_action`/`apply_host_set`/`apply_host_modify`，drain 直接以 `&mut Simulation` 调用，移除临时 `WorldGuard` 与全部 raw→`&mut`；代码 grep `&mut *world_pointer` / `sim as *mut Simulation` 为 0。`test-engine.ps1 -Full` 全绿（Pack.All 17、manifest 1、ActionProbe 1、FrameOnly 1、Scripts×5、Mods 1、safe 1、decision 1；全量 6473 passed / 11 baseline failed）；`bench-gating.ps1` 复测 none 32.12 / frame-only 32.84 / techno-update 63.47ms。D14 标为 `CLOSED`；staged 投影/句柄精度残留登记为 **D20 OPEN**；D19 仍 `PARTIAL`（Hook 2/3 未接入）；Miri 未运行（环境无 nightly/miri 组件）。

- **P4 Round 8（D18 类型绑定 MVP）**：新增只读属性 `OreoProperty.TypeNameHash = 26`（engine `host_get` 返回 interned 类型名 FNV-1a 64-bit；Get 15→16；schema/Abi/engine 同步）；SDK `ScriptManager.HashTypeName`/`BindType(typeName, factory)`/`SyncTypeBindings`（按类型哈希自动 Attach、已有实例不重复、异常隔离计入 Faulted）；`ScriptsDemo/TypeBindingProbeComponent` 声明 `BindType("GRIZ", ...)` 并在 TechnoUpdate 读取 TypeNameHash 后 Sync/Update；`TypeBoundScript` 首次更新支付 11；新测试 `type_binding_auto_attach_by_type_name`（2 GRIZ + 1 MTNK → 仅 2 GRIZ 获取脚本，credits +22，state 非空）通过。`build-and-test.ps1` 全绿（Pack.Scripts 重发布）；`test-engine.ps1 -Full` 全绿（Pack.All 18、manifest 1、ActionProbe 1、FrameOnly 1、Scripts×5、Mods 1、safe 1、decision 1、type-binding 1；全量 6474 passed / 11 baseline failed）。D18 仍 PARTIAL（引擎级过滤/生成器声明/generation/非引爆清理）；D14 CLOSED；D19 PARTIAL；D20 OPEN。

- **P1 Round 9（D19 以延后处理关闭）**：Hook 2 `ScenarioStart`/3 `ScenarioEnd` 从 schema `hooks[]` 移除并记入顶层 `deferred_hooks`（id/name/reason）；ext_probe 移除 2/3 合成 dispatch 与打印；SDK `HookScenarioStart/End` 常量与生成器 `OnScenarioStart/End` 分支保留 reserved；README/hook mapping/main spec 同步为 deferred。原因：client crate 在本快照无法构建（build.rs 缺失 `src/i18n/vera20k.en.ini`），无法验证 app 场景边界接线。D19 标为 `CLOSED`（deferred；后续完整 app 环境可恢复）；D14 `CLOSED`；D18 `PARTIAL`；D20 `OPEN`。

- **P4 Round 10（D18 Projectile 非引爆清理）**：`retire_non_entity_object` 的 Projectile 分支在 unregister 前调用 `ext_native::object_destroyed`（Hook 5）；`ProjectileScriptDemoComponent` 增加 `HookObjectDestroyed` + `OnObjectDestroyed` → `RemoveAll`（已由 BulletDetonate 清理则 no-op）；新增 `projectile_non_detonation_cleanup`（非 Inviso、Speed=1、目标距离 4；首帧 OnUpdate +3 后直接 retire bullet → ObjectDestroyed→RemoveAll→OnRemove +2，共 5；bullet 入 pending delete）；原引爆测试仍 +5。`build-and-test.ps1` 全绿（Pack.Scripts 重发布）；`test-engine.ps1 -Full` 全绿（Pack.All 19；全量 6475 passed / 11 baseline failed）。D18 仍 PARTIAL（引擎级过滤/生成器声明/SuperWeapon generation）；D14/D19 CLOSED；D20 OPEN。

- **Round 11 综合验证（P4 收口）**：`build-and-test.ps1` 全绿（7 包；schema 21 Hook + deferred 2/3；Get 16 含 TypeNameHash；ABI 80）；`test-engine.ps1 -Full` 全绿（Pack.All 19、manifest 1、ActionProbe 1、FrameOnly 1、Scripts×5、projectile non-detonation 1、Mods 1、safe 1、decision 1、type-binding 1；全量 6475 passed / 11 baseline failed）；`package-selfcontained.ps1` 通过；`bench-gating.ps1` 复测 none 32.81 / frame-only 32.78 / techno-update 69.63ms。剩余：P2 真实对局/基线受环境（缺 i18n/零售资产）阻塞；P3 UI Phase A 未实现（设计已就绪）；D18 引擎级过滤/生成器声明/SuperWeapon generation；D20 投影/token 精确化；D17 命名待定。

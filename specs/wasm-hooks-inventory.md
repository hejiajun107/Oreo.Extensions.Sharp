# Oreo Wasm 扩展提供的 Hook / 事件面盘点

- 依据：`Oreo/docs/en/rfcs/0001-wasm-extension-modules-api.md`（RFC 0.3.1 / API 1.0 preview）、`Oreo/wasm-ext/src/event_kinds.rs`、`action_kinds.rs`、`docs/en/wasm-modules/status.md`
- 说明：Wasm 模块没有原生回调函数指针，所有“Hook”通过 **模块导出函数 + 触发器（trigger）事件** 暴露：
  - 生命周期导出：`vera_init`、`on_rules`、`on_scenario_start`、`on_frame`、`on_events`、`on_decide`、`on_message`；客户端模块：`client_init`、`client_on_start`、`client_on_render`、`client_on_events`。
  - 事件通过 `Trigger` 创建/绑定：事件 + Where 过滤子句 + Action 或 Decision handler；绑定范围有 Object、Type、Weapon/Warhead/ProjectileType、Cell、Global。
  - 高频事件不会对“所有对象”广播，必须绑定具体对象/类型/武器等；`on_decide` 是同步决策点，返回结果参与引擎计算。

## 1. 生命周期 Hook（模块导出）

| 导出 | 签名 | 时机 | 备注 |
|---|---|---|---|
| `vera_init` | `()` | 模块首次加载后、首次其他调用前 | SDK 生成，不跑 `start`；只能做初始化/INI 注册等 |
| `on_rules` | `()` | 规则处理的模块层 | 可写规则键 |
| `on_scenario_start` | `()` | 场景开始 | 读档不执行 |
| `on_frame` | `()` | 每逻辑帧，模块阶段末尾 | SDK 的 `onFrame(Every(N))` |
| `on_events` | `(ptr, count)` | 每帧模块阶段，事件批次 | 由触发器入队的事件记录 |
| `on_decide` | `(ptr, count)` | 同步决策点 | 决策触发器专用；不能写世界 |
| `on_message` | `(sender, ptr, len)` | 收到同源客户端消息 | 同源 `ui.wasm` 发送 |
| `client_init` | `()` | 客户端模块首次加载 | 客户端模块 |
| `client_on_start` | `()` | 对局 UI 建立后/重连追帧后 | 客户端模块 |
| `client_on_render` | `(dt, alpha)` | 每渲染帧 | 客户端模块 |
| `client_on_events` | `(ptr, count)` | 每渲染帧 | ClientEventRecord |

## 2. 触发器事件 Hook

### 2.1 Stock 事件 0–61

| ID | 名称 | 状态/备注 |
|---|---|---|
| 0 | —（private） | 永远不触发 |
| 1 | `EnteredBy` | v1 |
| 2 | `SpiedBy` | v1 |
| 3 | `ThievedBy` | v1 |
| 4 | `DiscoveredByPlayer` | v1 |
| 5 | `HouseDiscovered` | v1（H 轮询） |
| 6 | `AttackedByAnyHouse` | v1 |
| 7 | `DestroyedByAnyHouse` | v1 |
| 8 | `AnyEvent` | v1（H） |
| 9 | `AllUnitsDestroyed` | v1（H） |
| 10 | `AllBuildingsDestroyed` | v1（H） |
| 11 | `AllDestroyed` | v1（H） |
| 12 | `CreditsExceed` | v1（H） |
| 13 | `ElapsedTime` | v1（L） |
| 14 | `MissionTimerExpired` | v1（L） |
| 15 | `BuildingsDestroyedCount` | v1（H） |
| 16 | `UnitsDestroyedCount` | v1（H） |
| 17 | `NoFactoriesLeft` | v1（H） |
| 18 | `CiviliansEvacuated` | v1（H） |
| 19 | `BuildBuildingType` | v1（H，persistent） |
| 20 | `BuildUnitType` | v1（H，persistent） |
| 21 | `BuildInfantryType` | v1（H，persistent） |
| 22 | `BuildAircraftType` | v1（H，persistent） |
| 23 | `TeamLeavesMap` | v1（R，global） |
| 24 | `ZoneEntryBy` | **later/当前未触发** |
| 25 | `CrossesHorizontalLine` | v1（R，cell binding） |
| 26 | `CrossesVerticalLine` | v1（R，cell binding） |
| 27 | `GlobalIsSet` | v1（L） |
| 28 | `GlobalIsClear` | v1（L） |
| 29 | `DestroyedByAnythingNotInfiltrate` | v1 |
| 30 | `LowPower` | v1（H） |
| 31 | `BridgeDestroyed` | **later/当前未触发**（cell） |
| 32 | `BuildingExists` | v1（H，persistent） |
| 33 | `SelectedByPlayer` | **当前未触发/online 禁用** |
| 34 | `ComesNearWaypoint` | v1 |
| 35 | `EnemyInSpotlight` | v1 |
| 36 | `LocalIsSet` | v1（L） |
| 37 | `LocalIsClear` | v1（L） |
| 38 | `FirstDamagedCombat` | v1 |
| 39 | `HalfHealthCombat` | v1 |
| 40 | `QuarterHealthCombat` | v1 |
| 41 | `FirstDamagedAny` | v1 |
| 42 | `HalfHealthAny` | v1 |
| 43 | `QuarterHealthAny` | v1 |
| 44 | `AttackedByHouse` | v1 |
| 45 | `AmbientLightBelow` | v1（L） |
| 46 | `AmbientLightAbove` | v1（L） |
| 47 | `ElapsedScenarioTime` | v1（L） |
| 48 | `DestroyedByAnything` | v1 |
| 49 | `PickupCrate` | v1 |
| 50 | `PickupCrateAny` | v1（L） |
| 51 | `RandomDelay` | **later/当前未触发**（L，native RNG） |
| 52 | `CreditsBelow` | v1（H） |
| 53 | `SpyAsHouse` | **当前未触发** |
| 54 | `SpyAsInfantry` | **当前未触发** |
| 55 | `NavalUnitsDestroyed` | v1（H） |
| 56 | `LandUnitsDestroyed` | v1（H） |
| 57 | `BuildingDoesNotExist` | v1（H） |
| 58 | `PowerFull` | v1（H） |
| 59 | `EnteredOrOverflownBy` | **当前未触发** |
| 60 | `TechTypeExists` | v1（L） |
| 61 | `TechTypeDoesNotExist` | v1（L） |

### 2.2 Ares 事件 62–88（仅 Ares 开启时可用）

`UnderEmp`(62)、`UnderEmpByHouse`(63)、`RemovedFromEmp`(64)、`RemovedFromEmpByHouse`(65)、`InSpotlight`(66)、`DriverKilled`(67)、`DriverKilledByHouse`(68)、`VehicleTaken`(69)、`VehicleTakenByHouse`(70)、`Abducted`(71)、`AbductedByHouse`(72)、`AbductsSomething`(73)、`AbductsSomethingOfHouse`(74)、`SuperWeaponActivated`(75)、`SuperWeaponDeactivated`(76)、`SuperWeaponNearWaypoint`(77)、`HouseReverseEngineeredType`(78)、`SomethingReverseEngineered`(79)、`TypeReverseEngineered`(80)、`HouseOwnsAtLeast`(81)、`HouseOwnsAtMost`(82)、`AttackedOrDestroyedByAnybody`(83)、`AttackedOrDestroyedByHouse`(84)、`DestroyedByHouse`(85)、`TypeCountAtMost`(86)、`HouseNoKeepAliveObjects`(87)、`HouseNoKeepAliveBuildings`(88)。

- 62–86 为 v1；87–88 为 later/当前未触发。

### 2.3 VERA 新增 delivered 事件（1000+）

| ID | 名称 | 说明/状态 |
|---|---|---|
| 1000 | `TakeDamage` | v1 交付；决策形式为 v1，在伤害提交前 |
| 1001 | `HitByWarhead` | later，当前未触发 |
| 1002 | `AttackedBy` | v1 |
| 1003 | `FatalDamage` | v1 交付；决策形式 preview（死亡计划） |
| 1004 | `Killed` | v1 |
| 1005 | `Fire` | v1 交付；决策形式 preview（shot plan） |
| 1006 | `SpawnFire` | later，当前未触发 |
| 1007 | `HitTarget` | later，当前未触发 |
| 1008 | `TargetChanged` | v1 交付；决策形式 later |
| 1009 | `ProjectileIncoming` | later，当前未触发 |
| 1010 | `Detonated` | v1 |
| 1011 | `Birth` | v1（部分路径未触发，见 status） |
| 1012 | `TransportEntered` | v1 |
| 1013 | `TransportExited` | v1 |
| 1014 | `PassengerAdded` | v1 |
| 1015 | `PassengerRemoved` | v1 |
| 1016 | `Commanded` | v1 |
| 1017 | `Crushed` | v1 |
| 1018 | `HouseTransfer` | later，当前未触发 |
| 1019 | `HouseTransferred` | v1 |
| 1020 | `ModifierStart` | v1 |
| 1021 | `ModifierExpire` | v1 |
| 1022 | `ModifierStacks` | v1 |
| 1023 | `Timer` | v1（全局，按 interval） |
| 1024 | `SuperWeaponLaunched` | v1 |
| 1025 | `ProductionCancelled` | later，当前未触发 |
| 1040 | `ModuleEvent` | v1（INI/模块事件，`RaiseEvent` 触发） |
| 1041/1042 | `IniEntry`/`IniKey` | v1，仅 scenario-start 投递，不能用于触发器 |
| 1043 | `OrderRefused` | v1（控制 House 时） |
| 1048 | `MissionChanged` | later，当前未触发 |
| 1051 | `Deployed` | v1 |
| 1052 | `Promoted` | v1 |
| 1053 | `ExperienceGained` | v1 |
| 1054 | `Cloaked` | v1 |
| 1055 | `Decloaked` | v1 |

### 2.4 轮询事件（1026–1030，全 v1）

| ID | 名称 | 读取 |
|---|---|---|
| 1026 | `PropertyPoll` | 属性比较（支持对象 Health/HealthPercent/Ammo/PassengerCount/TransportSpaceLeft/Storage/Mission/Moving/LandType，House Money） |
| 1027 | `HousePowerPoll` | 电力产出−消耗 |
| 1028 | `ModifierCountPoll` | 主体某 group 的修饰器数量 |
| 1029 | `DistancePoll` | 到 Cell 的距离（leptons） |
| 1030 | `VariablePoll` | 变量轮询；写变量重置计时 |

### 2.5 决策 Hook（decision-only，同步 `on_decide`）

| ID | 名称 | 绑定 | 结果 | 状态 |
|---|---|---|---|---|
| 1031 | `ProductionAllowed` | Type | 1 允许 / 0 拒绝 / 2 跳过科技/国家/前置条件授予 | preview |
| 1032 | `ProductionQueued` | Type | 1 允许 / 0 拒绝入队 | v1 |
| 1033 | `Defeat` | Global | 1 判定失败 / 0 否决本次检查 | v1 |
| 1034 | `CommandAllowed` | Object | 1 允许 / 0 拒绝 | preview |
| 1035 | `Launch` | Object + weapon | 弹道路径 `PathSpec` 大小 | preview |
| 1036 | `ProjectileFrame` | Projectile type | `ProjectileStep` 结果区 | preview |
| 1039 | `DamageIncoming` | Object | 进入原生伤害流程的伤害值 | preview |
| 1044 | `FireAllowed` | Object | 1 允许开火 / 0 否决 | preview |
| 1045 | `Retaliate` | Object | 1 反击 / 0 不反击 | preview |
| 1046 | `DestinationSet` | Object | 目标引用（对象/Cell/0） | preview |
| 1047 | `CrushAllowed` | Object | 1 允许碾压 / 0 放过 | preview |
| 1049 | `HarvestCell` | Object | 采集 Cell 引用 | preview |
| 1050 | `DeployAllowed` | Object | 1 允许部署 / 0 拒绝 | preview |
| 1060 | `IdleMission` | Object | 队列 Mission（255 无） | preview |
| 1062 | `MissionStep` | Object | `MissionStepResult` | preview |
| 1063 | `MoveFrame` | Object | `MoveStep`（是否接管本帧移动） | preview |
| 1064 | `PathFound` | Object | 路径 `PathCell` 数组 | preview |
| 1065 | `ApproachPoint` | Object | 目标接近 Cell | preview |

> `on_decide` 每次请求当前总是 `count=1`；决策触发器不能带 immediate actions；决策处理中禁止写世界，只能改结果/模块内存/随机数子流。

### 2.6 客户端事件（`client_on_events`，0–8）

| ID | 名称 | 状态 |
|---|---|---|
| 0 | `Click` | v1 |
| 1 | `Hover` | v1 |
| 2 | `Hotkey` | v1 |
| 3 | `Dismiss` | v1 |
| 4 | `MapClick` | v1 |
| 5 | `SelectionChanged` | v1 |
| 6 | `Notify` | v1 |
| 7 | `SimEvent` | v1（转发 Commanded/OrderRefused/TakeDamage/Killed/Birth/AttackedBy 的玩家自己的事件） |
| 8 | `PlacementEnded` | preview |

## 3. 事件触发/绑定方式

- 代码：`trigger_create` + `trigger_bind`（对象、类型、武器/弹头/抛射体类型、部分 Cell、全局）。
- Mod INI：`Wasm.Tags` 绑定到类型（仅 mod 的 `rulesmd.ini` 有效；地图里的 `Wasm.Tags` 被忽略并提示）。
- Map trigger：action 1036 `Module`（当前未实现）。
- 过滤器：`Where=Subject|Other|House.property op value`、`Var(Global|Subject|Other|House,name) op value`，最多 16 条子句。
- 引擎会过滤并只投递满足绑定/子句的事件；高额派生属性过滤器会按工作计费。

## 4. 动作/属性面（与 Hook 配套）

- 动作 ID：
  - Stock 0–149（含 Ares 146–149 特定动作），仅部分在 Oreo 中实际可执行；未支持清单见 status。
  - 原子动作 1000+：`FireWeapon`、`LaunchSuperWeapon`、`SpawnAnim`、`AttachAnim`、`Remove`、`Kill`、`Damage`、`Heal`、`CreateObject`、`SetMission`、`Teleport`、`ClearTarget`、`ClearDisguise`、`ClearMindControl`、`AddExperience`、`AddMoney`、`AllowType`、`SetOwner`、`AddAmmo`、`AddPassenger`、`RemovePassenger`、`SetProperty`、`Modify`、`RemoveModifiers`、`SetVar`、`DetonateWeapon`、`DetonateWarhead`、`CreateProjectile`、`DetonateProjectile`、`RemoveProjectile`、`EndFor`、`SetScore`、`AddScore`、`Log`、`Convert`、`Push`、`Module`、`CreateTeamUnlimited`、`DisbandTeam`、`AddTeamMember`、`RemoveTeamMember`、`RaiseEvent`、`SetFacing`、`DetachAnim`、`VioletWalls`。
  - 客户端动作 0–9：`PlaySound`、`PlaySpeech`、`CenterCamera`、`JumpCamera`、`HomeCamera`、`Select`、`FlashObject`、`ShowMessage`、`RegisterHotkey`、`BeginPlacement`。
- 属性面：对象 7.1、可修饰属性 7.2、Modifier 7.3、Projectile 7.4、House 7.5、Cell 7.6、Type/Rules 7.7、Global 7.8、Trigger/Tag/Team/SuperWeapon 7.9、Client nodes 7.10；数量约 200+（含 0.3.0 的 house production 等预览项）。
- 客户端 API：节点创建/删除/查找/读写、本地动作、发送订单、发送消息、存储、通知、状态模板、热键等。

## 5. 当前实现缺口（来自 status.md）

- 未触发事件：stock 0/24/31/33/51/53/54/59、Ares 87/88、`HitByWarhead`/`SpawnFire`/`HitTarget`/`ProjectileIncoming`/`HouseTransfer`/`ProductionCancelled`/`MissionChanged`。
- `Birth` 缺 paradrops/spawned aircraft/crate units/starting objects；部分 Passenger 事件缺失；`TargetChanged` 缺新对象初始目标；`DeployAllowed`/`Deployed` 缺 Ares convert-on-deploy 部分路径；`CrushAllowed` 未覆盖 Can_Enter_Cell crush 码；`DamageIncoming` 不预检 Ares rank immunities 等。
- 决策：决策触发器不能带 immediate actions；`ProductionAllowed` 不能解除 CanBuild 自身拒绝；`CommandAllowed` 对无 8.3 编号/无 actor 的命令及 AI 自己的任务不询问。
- 动作：`RemovePassenger`、team/projectile actions、house modifiers（`PowerOutage`）、部分 stock actions 未支持；详见 status。
- 当前 API 为 0.x preview；表项 append-only，v1 冻结前编号/限制可能调整。

## 6. 对 C# 原生扩展 spec 的参考

Wasm 的事件面比 spec v0.1 里的初始 14 个 Hook 大得多，且已有大量语义/实现点可复用：

1. **复用事件语义和 ID**：C# Hook 可以按 `wasm-ext` 的事件表“种子化”（尤其 `TakeDamage`/`FatalDamage`/`Fire`/`TargetChanged`/`Detonated`/`Birth`/`Passenger*`/`Commanded`/`Crushed`/`Modifiers*`/`Timer`/`SuperWeaponLaunched`/`Deployed` 等），不要重新定义一套不同行为。
2. **区分 delivered / polled / decision**：C# Hook 的 payload/result 应明确对应三类；`on_decide` 语义（同步、无写、决策链）可直接映射为 C# 的 decision hook。
3. **保留绑定/过滤模型**：Object/Type/WeaponType/WarheadType/ProjectileType/Cell/Global + filter 子句，引擎侧继续做绑定标志/过滤，避免每帧对所有对象回调。
4. **C# 可以做得更宽**：无 wasm 操作预算/模块体积/导入限制；可直接提供 C# 类型和集合；但应保持相同的 commit-point/确定性/非重入约束。
5. **实现状态要显式声明**：spec 中新增 Hook 时必须标明是否已由引擎实现、绑定范围、调用时机、payload/result、是否需要 Phobos/Ares 开关；不要把 preview/later 当成 v1 保证。

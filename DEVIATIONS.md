# Oreo C# 扩展层原型 — 偏差登记册（Deviation Register）

> 本文件是偏差的**唯一结构化账本**；[NIGHTLY-ACCEPTANCE.md](<I:/vera/NIGHTLY-ACCEPTANCE.md>) 记录轮次证据与验收结论，本文件按条目跟踪每个偏差的状态、影响与收敛计划。
>
> **维护规则（每轮必做）**
> 1. 每轮开始/结束核对本表，不静默删除任何条目；
> 2. 已收敛条目改为 `CLOSED` 并写明收敛轮次与证据；部分收敛改为 `PARTIAL` 并保留剩余部分；
> 3. 新发现的偏差追加编号并同步到 `NIGHTLY-ACCEPTANCE.md`、`specs/api/README.md`、`specs/hook-callsite-mapping.md` §7、`specs/oreo-csharp-extension-layer.md` §17 中受影响者；
> 4. 验收结论只引用本表 `OPEN`/`PARTIAL` 条目，避免遗漏。

更新时间：2026-12-19（Round 45：Action 校验/可观测性/后置断言迭代；Round 44 已完成并推送）

## 状态图例

- `OPEN`：未实现或未验证，明确保留为后续工作；
- `PARTIAL`：已有部分实现/覆盖，但存在明确限制；
- `CLOSED`：已在当前原型范围内收敛，有验证证据；
- `ENV`：受当前不完整 Oreo 源码快照/无零售资产限制，需完整环境才能收敛。

## 偏差条目

| ID | 偏差 | 状态 | 影响 / 当前事实 | 证据 | 后续动作 |
|---|---|---|---|---|---|
| D1 | UI 原型未接入 Oreo 真实 `[VeraUI]` 节点树 / GPU draw pass / 输入路由 | OPEN（Phase A headless 完成，真实接入待环境） | **Round 43 Phase A headless**：VUI1 帧协议（Submit/Events/Paint，20B 头，对齐 Oreo `client_node_*`/`ClientEventRecord`/`Gui`/`HudPaint` 语义，非最终 ABI）、SDK `UiBridge` 增量 diff/事件分发、参考 host/软件 PPM；**Round 44 QA 修复**：Sync 事务回滚不消耗 frame/serial；活跃节点可达性校验 + `Detach(UiNode)` + ghost Remove 先于 Create、旧事件不触发、名字复用；renderer Int64 安全排版；自检 90→**116 passed / 0 failed**（golden PPM 保持不变）；已接入 `build-and-test.ps1`。真实 Oreo `[VeraUI]`/GPU/输入 Phase B 仍待 extension-enabled Oreo.exe/上游源码；D1 保持 OPEN | `specs/ui-integration.md`；`extensions/src/Oreo.Extensions.Sdk/UiBridge*.cs`；`extensions/samples/UiHeadless/`；`build-and-test.ps1` UI Phase A 步骤 | Phase B 真实 `Gui`/`UiTree`/`HudPaint`/输入/主题接入，需可加载扩展的 Oreo 构建 |
| D2 | FireWeapon/LaunchSuperWeapon/SpawnAnim/AttachAnim 仅 fake-host 覆盖 | CLOSED | 四个 Action 均已由 ActionProbe 三组件真实帧专项断言验证；LaunchSuperWeapon 使用 `[SuperWeaponTypes] 0=TestSW`（MultiMissile/Nuke）、American house `set_base_center_for_test(Some((20,20)))` 与 ready `SuperWeaponInstance`；ActionProbe 三组件专项断言共覆盖 13 个 Action | `ActionProbeDemo/` 三组件；`ZActionProbeComponent.cs`；`NIGHTLY-ACCEPTANCE.md` Follow-up Round 2–5 | —（后续如需要可在 D13 收敛其余 6 个 Action 的独立断言） |
| D3 | 无真实零售对局 / 存档回归测试 | PARTIAL | 合成真实帧测试仍是扩展层主要自动回归；**Full-Win64 真实环境验证（Round 43）**：1469 条 SHA256 中 1467 一致、2 条为前次运行回写的可写配置（`ClientSettings.ini`/`Game/VERA.INI`），无缺失/关键二进制资产 OK；安装自带 2026-12-14 历史日志证明同构建完成真实启动+联机 2 人对局（`won`、exit_code 10、4480 frames、89.779s、Vulkan/RTX 2060）；本轮因 CUA 应用审批超时**未重新启动 GUI**、未做本轮存档回归；现成 stock `Game/Oreo.exe` 无扩展层加载器，扩展层真机 E2E 待 extension-enabled Oreo.exe/上游源码；D4 11 基线已用户搁置 | `docs/acceptance-history/full-win64-runtime-validation-2026-12-18.md`；`artifacts/full-win64-validation/`（本地证据，ignored） | 后续在可审批桌面重跑并归档日志；另测离线直启与存读档；扩展层真机 E2E 等可加载扩展的构建 |
| D4 | 完整核心测试有 11 个已知基线失败 | WAIVED（用户搁置） | 6 `.sav` 夹具解码、2 个 object_turn 上限、1 个 door wire、2 个 gameplay 基线；Round 45 全量 **6503 passed / 11 failed / 605 ignored**（7119 total；Round 44/45 新增测试增加 passed）；用户确认先搁置，不作为扩展层验收阻塞；脚本仍要求失败名单精确为这 11 项，不允许新增失败 | `artifacts/engine-full-test.log`（Round 45 更新）；`artifacts/round45-test-engine.log`；`test-engine.ps1` | 以后有上游同步夹具/修复再消账，不盲目改阈值 |
| D5 | modifiers 无独立 `modify` Host API callback / `source` / `group` 参数 | CLOSED | 新增独立 `modify` Host API 回调（`OreoHostApi` 72→80 字节）：`modify(ctx, subject, property, op, value, frames, source, group, result*)`；SDK `ExtensionContext.TryModify`；engine `host_modify_api` 调用 `ext_modules::host_modify`（新增 `source`/`group` 参数并用于 `Modifier` 与 `group_count`/替换）；ext_probe/CoreClrHost 假 Host 返回 handle 77；ShieldComponent 在 Pack.All probe 中验证回调并输出 `ShieldComponent modify callback`；真实引擎 ActionProbe 用 `TryModify(source=subject, group=0)` 并要求 handle>0 + 支付 9，credits 断言 150+777+9=936。origin 仍复用 `ModuleSource::Map`（已文档化的实现选择，不阻塞 API 面）；`Modify`(1022) 打包路径保留 | `ext-native/src/lib.rs`；`ext-coreclr-bridge/src/lib.rs`；`extensions/src/Oreo.Extensions.Sdk/Abi.cs`、`Component.cs`；`CoreClrHost/Program.cs`；`ext_probe.rs`；`Oreo/src/sim/ext_native.rs`、`ext_modules.rs`；`ZActionProbeComponent.cs`；`specs/api/oreo-ext-api-v0.json` | — |
| D6 | CoreCLR 自动拉起/分发/失败回退与完整性 | PARTIAL | 已有自动分发/self-contained 探测、`Mods/` 自动发现；Round 43：loader describe NULL/descriptor 校验（坏 runtime fail-open 不崩溃）、bridge 失败返回稳定非空 ABI-0 sentinel + `oreo_ext_last_error()`、CoreCLR manifest 可选 `hashes` 全覆盖 bridge+全部 packs（legacy 单一 sha256 拒绝）、ext_probe 失败不 panic/坏 manifest 跳过；**Round 44 QA M2/M2b**：bridge last_error 改为可替换/成功清空（保留旧指针有效），loader 仅在 NULL/无效 descriptor 时才用 last_error 作根因（健康 descriptor 不受陈旧错误拒绝），fixture 临时目录清理、ext_probe hash 路径 Windows 别名规范化、Oreo loader 同步 same_coreclr_artifact；**Round 45**：bridge `retired` last_error 去重/有界复用（同错不增长、已返回指针稳定），bridge 测试 13；ext-native lib 7 + bin 7 + loader fixtures 6，ext_probe e2e 正/负向通过。仍缺：完整 app 启动预检/状态提示/真实对局扩展 E2E（stock Full-Win64 无扩展加载器）、shutdown/unload、CoreCLR hashes opt-in 且 runtimeconfig 未纳入哈希、无热重载 | `ext-native/src/lib.rs`、`ext-native/src/bin/ext_probe.rs`、`ext-native/tests/loader_fixtures.rs`、`ext-coreclr-bridge/src/lib.rs`、`Oreo/src/sim/ext_native.rs`；`docs/acceptance-history/full-win64-runtime-validation-2026-12-18.md` §6、`d6-hardening-2026-12-18.md`、`qa-round44-fixes-2026-12-18.md` | 完整 app 真机 E2E 待 extension-enabled Oreo.exe/上游源码；状态/错误提示、shutdown/unload、哈希强制策略按后续需求定 |
| D7 | 部分 Hook 时序/顺序为原型近似 | PARTIAL | **Round 44 精化**：① `ObjectCreated` 在 reveal/put 的 TechnoPut(14) 及其 drain 后仅当 subject 仍存活且非 pending-delete 才触发；`OnTechnoPut` 排队 Remove 后不再出现同 subject 的 Destroyed-before-Created；owner 未注册 HouseState 保留哨兵 0。② Hook20/21 `frame` 统一为 1-based pending tick（`session.tick()+1`）：已提交帧与 Hook1 FrameEnd 一致；非提交 terminal 帧仍会执行 Logic hooks 但没有 FrameEnd；FrameEnd 派发集中到 `finish_master_frame`，修复 trigger-movie/网络等待 resume 提交帧漏发 Hook1。③ Hook18 提取 `TechnoFireAtNotice` 并加测试：仍在 `emit_admitted_fire` 入口（发射准入后、发射数学前）；target 仅 Entity→id，Cell/no-target→0；weapon_index=selected.module_slot（可为非0/1，BunkerAir=1）；准入后后置闸门仍可能拒绝已通知 shot。④ Hook20 实际在 `run_logic_suffix` first_step==0 开头、SessionCommands 之前（非 DP Triggers head），文档/测试已更正；Hook4 仍 reveal/put、Hook5 仍 UnInit 开始（句柄仍可读，非 Gone）。未改 target 裸 u64 编码（区分 cell 需新 ABI 字段） | `Oreo/src/sim/world/lifecycle/reveal.rs`、`src/sim/world/master_frame.rs`、`src/sim/combat/world_fire.rs`；`specs/hook-callsite-mapping.md`；新增 9 个 Rust 测试（6 hook + 3 frame）与相关回归 | Hook20 非 DP Triggers head、Hook18 cell target、Hook5 完整清理后时序等保留为后续精确化项 |
| D8 | `ProjectileFrame` / `Launch` payload 与校验 | PARTIAL | **Round 44**：Hook23 `LaunchPayload` append-only 48→80 字节：offset48 `data0:u64`、offset56 `data1:u64`（wasm `ProjectileSpec.data[16]` LE，来源 module projectile data table；无 entry 的 native bullet 为真实 0）、offset64 `flags:i32`（bit0 `ABSOLUTE_ORIGIN=1`，引擎恒置）、offset68/72/76 `origin_x/y/z:i32`（绝对 lepton，=admit_bullet 时 bullet position/Launch 路径起点）；SDK `Abi.cs` LaunchPayload/LaunchCall 同步；生成器填字段并校验（point_count clamp 0..16、kind/点数形状、短/空/null Points 拒绝返回 InvalidArgument 且不写 result）；Rust `encode_launch_result` 最终守门（header 用 clamp 后 count、raw0/负/非法 kind/Spiral param1<=0/点数不符警告拒绝；speed<=0 为 wasm 合法 native 速度 fallback）；真实 FireWeapon bullet 链式飞行 3 帧精确位置验证；ext_probe 镜像同步；**M1** 生成器 16/17/22/23 `handledEver` latch 防同包后组件清 Handled 吞前序决定；**D11 链式与现有一致**。剩余缺口：Hook22 `elapsed` 仍为绝对 binary frame（native 无持久化 started）；`subject` 仍 bullet 而非 wasm launcher；target/cell 引用编码未完全对齐且 cell u16 截断；无 per-hook/per-type 过滤；仅非 Inviso 已飞行 bullet 触发 Launch；旧预编译 pack 读不到追加 tail/无 latch；data 仅来自 module projectile 表、无 Data Get | `Oreo/src/sim/ext_native.rs`、`src/sim/combat/projectile_delivery.rs`、`src/sim/ext_modules.rs`；generator/Abi；`ChainAlpha/Beta/Gamma` 探针；`ext-native/src/bin/ext_probe.rs`；`specs/api/README.md`、`oreo-ext-api-v0.json`；新增 4 个 Rust 默认单测 + chain tests + probe | 后续 schema 修订对齐 elapsed/引用/per-type 过滤/旧 pack 兼容 |
| D9 | Snapshot 布局迁移已扩展到 `EXT_NATIVE_STATE`，旧夹具兼容性有限 | PARTIAL | **Round 24**：新布局 `EXT_NATIVE_STATE = 0xA070_B1DF`（新增 `SuperWeaponInstance.generation`），旧当前布局 `PRE_SUPERWEAPON_GENERATION = 0x990D_9F3C` 作为前一布局；所有旧布局 `absent_fields` 增加 `("SuperWeaponInstance", ["generation"])`，旧快照迁移到新布局；迁移测试含新增 `superweapon_generation_previous_layout_omits_field`（current generation=2 → 前布局编码省略 generation → 前布局解码 generation=0）；`.sav` 夹具解码失败仍为上游夹具/布局差异（基线 11 不变） | `sim/snapshot/migration.rs`；`artifacts/engine-full-test.log` | 随上游夹具更新同步迁移测试；不改变 baseline 断言 |
| D10 | CoreCLR bridge 跨平台范围 | DEFERRED | 用户 2026-12-18 确认：**先跑 Windows x64**；Linux/macOS 暂不纳入当前验收范围，D10 保持非阻塞记录项，不投入跨 RID 适配 | `ext-coreclr-bridge/`；`build-and-test.ps1` | 需要时再按 spec RID 映射扩展 |
| D11 | 多 pack 同 Hook 语义（last-pack-wins / 排他仲裁） | CLOSED | **Round 43/44 用户确认并实现：按加载顺序依次生效，不排他**。写/通知 Hook 全部 pack 顺序调用、1C FIFO；16/17/22/23 整结构链式（后 pack 基于当前累计 result 续改，不处理不覆盖）。**Round 44 M1**：生成器加同包 `handledEver` latch，同包 C1 已处理→C2 清 Handled=false 不再吞掉决定；**Round 45 M2**：同包 Launch 组件循环维护 `accumulatedPoints`，C1 给点后 C2 设 `Points=null` 保留累计点（Source 160/161 探针覆盖 native/CoreCLR/ext_probe）；跨包/同包 D11 测试、ext_probe alpha/beta/gamma + M1/M2 latch、真实 bullet 链式 3 帧；旧预编译 pack 无 latch/链式需重编。最终全量 6503/11/605（7119 total） | `OreoExtensionGenerator.cs`；`Oreo/src/sim/ext_native.rs`；`ext-native/src/bin/ext_probe.rs`；Chain samples/manifest；`extensions/src/Oreo.Extensions.Sdk/Abi.cs`（Money/注释）；`specs/api/README.md` D11；`specs/api/oreo-ext-api-v0.json`；`build-and-test.ps1`、`test-engine.ps1` | 旧 pack 兼容、真实消费者更广覆盖为后续；不做冲突排他 |
| D12 | 完整 UI 输入路径仅原型级，无引擎事件路由 | PARTIAL | SDK/headless 原型与 Round 43 Phase A headless bridge 支持 hover/press/release-click/`OnClick`、Focusable、Tab/BackTab、Enter、禁用/隐藏/裁剪；**Round 44 QA**：Sync 失败事务回滚、stale Click/Hover/Focus 对已移除/不可达节点拒绝、`Detach` 即时失效、ghost Remove 顺序与同名复用、指针/键盘链路 116 项自检全部通过；仍无 Oreo 真实输入事件路由（与 D1 绑定），真实引擎路由待 Phase B/extension-enabled Oreo.exe | `UiBridge.cs`/`UiBridgeProtocol.cs`/`UiBridgeCodec.cs`；`extensions/samples/UiHeadless/`；`specs/ui-integration.md` | 与 D1 Phase B 一并接入真实输入路径 |
| D13 | Remove/Heal/SetMission/AddMoney/SetOwner/Log 缺真实帧独立断言 | CLOSED | ZActionProbe 已加入独立真实帧断言：Log result=12345；AddMoney 两次调用 credits 差值=50；SetMission(AreaGuard=11) queued result=11；SetOwner(Russian) result=1 且 Owner 回读 Russian；Heal 在 Damage 后回读 290→295；disposable Russian tank 的 Remove result=1 且测试断言对象消失。全部 19 个 Action 均有 ActionProbe 三组件真实帧专项断言 | `ActionProbeDemo/ZActionProbeComponent.cs`；`ext_native.rs` `runs_real_frames_with_action_probe_damage_and_kill`；`NIGHTLY-ACCEPTANCE.md` Follow-up Round 6 | — |
| D14 | `WorldGuard`/`CURRENT_WORLD` raw pointer + Host Action 重入存在 Rust 别名/UB 风险 | CLOSED | **Round 7 完成安全收口**：① `CURRENT_WORLD` 从 `Cell<*mut Simulation>` 改为 `Cell<*const Simulation>`，`WorldGuard` 只保存 `*const Simulation`；回调期间无任何 `&mut` 从世界 raw pointer 创建；② `host_action`/`host_set`/`host_modify_api` 在 `SAFE_ACTIVE=true` 时只入队（只读 `&*` 世界），非回调状态返回 4，不再保留旧的可变 raw 路径；③ 旧 `host_*` 的 arm 体抽取为 `apply_host_action(world:&mut Simulation, rules, ...)` / `apply_host_set` / `apply_host_modify`，drain 直接以 `&mut Simulation` 调用（无临时 `WorldGuard`、无 raw→`&mut`）；`host_get`/safe 投影仅用 `&*` 只读；④ 全已接入 Hook（subject 5–12/14/15 + 1/4/13/16/17/18/19/20/21/22/23）默认 safe：回调只读 Get、写操作入队、回调返回后自身 `&mut Simulation` 安全点 drain、嵌套 Hook 独立 frame；⑤ 验证：`build-and-test.ps1` 全绿；`test-engine -Full` 全绿（Pack.All 17、manifest 1、ActionProbe 1、FrameOnly 1、Scripts×5、Mods 1、safe 1、decision 1；6473 passed / 11 baseline failed）；`package-selfcontained.ps1` 通过；`bench-gating.ps1`：none 32.12ms / frame-only 32.84ms / techno-update 63.47ms；代码 grep 无 `&mut *world_pointer` / `sim as *mut Simulation`。未跑 Miri（环境无 nightly/miri 组件），以借用结构评审 + 压测 + 计数/行为测试为证据；staged 投影精度剩余项登记为 D20 | `specs/reentrancy-safety-rfc.md` §7；`ext_native.rs` `CURRENT_WORLD`/`WorldGuard`/`apply_host_*`/`drain_safe_commands`/`dispatch_with_world_value`；safe/ActionProbe/Scripts/decision/consistency 测试 | —（Miri 可作后续可选验证；投影语义见 D20） |
| D15 | 任何 runtime 加载即关闭并行 LogicVector/纯飞行路径，门控过粗 | CLOSED | 精确门控：`OreoRuntimeDescriptor.capabilities` bit `hook_id`（生成器按 `[OreoHookBinding]` 聚合；无绑定/空=全部；legacy 0=全部）；engine `RUNTIME_HOOK_MASK`；`object_turn` 串行门控仅 6/7/8/9/10/11，`techno_ai` 飞行包装仅 22/23、逐对象包装仅 6/7/10/11。功能验证：`Pack.FrameOnly` 断言保持并行；性能基准 `bench-gating.ps1`（48 MTNK、12 tick、**release test profile**、2 轮取 min；仅门控验证）：当前 `artifacts/bench-gating.txt`（2026-12-18）= **none=2.28ms，frame-only=1.24ms，techno-update=1.47ms**；单轮仅约 1–2ms，毫秒差异不作性能排序，也不与 `bench-backends`/`bench-scripts` 比较；历史 debug 值 36.20/39.41/79.44ms、32.39/31.96/63.98ms 与 Round 7 的 32.81/32.78/69.63ms 仅作历史（受机器负载影响，不跨轮比较）；FrameEnd-only 与无扩展等效，TechnoUpdate 绑定才关闭并行路径 | `bench-gating.ps1`；`artifacts/bench-gating.txt`；`ext_native.rs` `gating_perf_probe`/`frame_only_pack_keeps_parallel_paths_enabled`；`TechnoOnlyDemo`/`Pack.TechnoOnly`；`FrameOnlyDemo`/`Pack.FrameOnly` | —（后续可按 profiling 进一步细分，非本偏差必须） |
| D16 | SDK `GameObject`/协程/`OnRender` 属过早抽象 | PARTIAL | 尚未与引擎对象生命周期、存档、销毁、确定性调度对齐；外部复核建议降级为可选 helper 或移出核心；当前文档已将其定位为 preview helper（Core API 为 `[OreoExtension]` + Hook 绑定 + 强类型上下文 + 新 `OreoScript` 实例模型），代码暂保留以兼容 ProjectileDemo | `extensions/src/Oreo.Extensions.Sdk/ComponentFramework.cs`；`specs/oreo-csharp-direction-review.md` | 定名/下一阶段决定保留为可选 helper 或迁移出核心；不再扩展 GameObject/协程/OnRender |
| D17 | 公共命名 | CLOSED | 2026-12-18 用户确认：项目名就是 **Oreo**；现有 `[OreoExtension]`、`[OreoTypeBinding]`、`OreoScript`、`ScriptManager`、`OreoExtAcceptsSubject` 等 `Oreo*` 公共/生成标识作为正式命名保留，不做整体迁移；此前“另取名/待迁移”的方向撤销 | 用户确认（2026-12-18）；`README.md`、`specs/`、`extensions/` 当前命名 | — |
| D18 | 单位/超武/抛射体实例级 script 模型与 API 缺口 | PARTIAL | 设计草案 `specs/script-instance-model.md`；**SDK MVP**：`OreoScript` + `ScriptManager`（按 handle 分桶索引，桶内按 ScriptId 序数排序；Attach/Detach/RemoveAll/Update/Late/Convert/Launch/ObserveType/ObserveOwner；异常隔离）。**Round 12 P0 整改**：移除每个对象 Update 中的 `SaveState()`/Base64 全量同步；`OreoExtensionBase` 新增 `OnSaveState`/`OnLoadState` 保存/加载边界钩子；`ScriptManager` 二进制状态 v3（attached+pending，按 handle/scriptId 确定排序）仅在真实保存/加载/哈希边界序列化；`ScriptsDemo`/`ProjectileScriptDemoComponent` 已切换；组件版本 1.1.0 拒绝旧 Base64 布局。**Round 13 恢复闭环**：`ScriptManager.BindScript` 脚本工厂注册；fresh runtime `ReadState` 对 attached 条目按工厂立即实例化（`OnAttach` 由组件传入的 `_context` 调用），缺工厂才退回 pending；`ReadState` 清除既有 pending 并静默移除不在读入状态内的 stale Attached（不触发 `OnRemove`/副作用），复用同 key 活实例原地更新；新增 `script_state_load_reconciles_stale_attached`；直接校验 `artifacts/script-state-check` 覆盖 factory/pending/reconcile。**Round 14/15 垂直切片**：`TypeBindingProbeComponent` 版本 1.1.0 持久化 `ScriptManager` 并注册 `TypeBoundScript` 工厂；新增 `script_snapshot_replay_with_type_binding`（MTNK+GRIZ+SuperWeaponScript：Counter 第 3 次更新、TypeBoundScript 首帧 +11、SuperWeaponScript OnLaunch +7、FaultyScript 隔离；完整 `GameSnapshot::save` + `load_validated` + 重放一 tick，扩展状态字节/credits 与原始后续一致；合成竞技场需测试侧重同步 logic membership，全量 state_hash 不复现属 D3/D4）；既有 `runs_real_frames_with_native_hooks_and_state_hash` 从 `load_unchecked` 改为 `load_validated`，修正假阳性。`bench-scripts.ps1` 最新：16→48 MTNK tick 52.3→144.8 µs/tick、state 1059→2339B、保存边界 12.5→27.1 µs（单机波动，近线性）。**Round 8 L2 类型绑定**：`OreoProperty.TypeNameHash = 26`、`HashTypeName/BindType/SyncTypeBindings`、`TypeBindingProbeComponent`（`type_binding_auto_attach_by_type_name`：2 GRIZ+1 MTNK→+22）。**Round 10 Projectile 非引爆清理**：`projectile_non_detonation_cleanup`。**Round 16 Projectile snapshot 切片**：新增 `script_snapshot_projectile_replay`（慢速 Shell 在 flight 中：tick1 ProjectileScript 首帧 +3 并快照→tick2 原始→`load_validated` 恢复 state1/credits +3→重放 tick2 得 state2 且不重复支付；合成 arena 需重同步 membership、全量 hash 不复现属 D3/D4）。**Round 17 最小引擎辅助类型过滤**：新增 `OreoTypeBindingAttribute`（[OreoTypeBinding(hook,typeName)]）与 `OreoExtensionBase.AcceptsSubjectType`；生成器计算类型名 FNV-1a 并生成 override，`FilterComponents` 按 `OreoHookCall.Reserved0` 过滤组件；engine `dispatch_subject_hook` 在 Hook 6/7 前计算 subject interned type-name hash 写入 reserved0（`host_get TypeNameHash` 复用同一 helper）；`TypeBindingProbeComponent` 改为 `[OreoTypeBinding(OreoAbi.HookTechnoUpdate, "GRIZ")]`，移除 TypeNameHash Get 与 SDK `_typeBindings` 扫描，非 GRIZ 对象不再调用该组件（既有 type-binding 测试 2 GRIZ+1 MTNK 仍 +22 验证过滤生效）；不改变 ABI/descriptor 尺寸。**Round 18 SuperWeapon generation 评估**：尝试为 `SuperWeaponInstance` 增加 `generation` 字段并扩展 Hook 13/SDK 句柄；实测序列化字段变化使 snapshot layout 从 0x990D_9F3C 变为 2691740127，导致 `the_current_writer_layout_is_the_audited_migration_target` 与 `previous_factory_completion_bytes_migrate_without_a_factory_error` 新增 2 个基线失败（13>11），已完整回退；generation 需先完成 D9 snapshot layout 迁移（新 layout 常量 + 旧快照缺失字段迁移），当前句柄仍为 `(house<<32)|superType`。**Round 21 类型过滤扩展**：`subject_type_name_hash` 增加 Hook 10/11（Bullet 类型名 FNV-1a，来自 `ProjectileStore::get(subject).payload().projectile_type()`）；`script_snapshot_projectile_replay` 断言飞行中 bullet 的 Hook 10 哈希等于 `type_name_hash("Shell")`；`[OreoTypeBinding]` 生成过滤现可用于 Techno（6/7）与 Bullet（10/11）Hook。**Round 21/22 类型过滤哈希扩展**：`subject_type_name_hash` 支持 Techno(6/7)、Anim(8/9，`substrate.anims.get(subject).type_id()`)、Bullet(10/11，`projectiles.get(subject).payload().projectile_type()`)，均写入 `OreoHookCall.Reserved0` 供生成 `[OreoTypeBinding]` 过滤；新增 `subject_type_hash_covers_anim_hooks`（FIRE Anim 的 Hook 8/9 哈希）与 projectile snapshot 的 Hook 10 哈希断言。**Round 23 runtime 级类型跳过**：生成器为非 legacy runtime 导出可选 `oreo_ext_accepts_subject(hookId, typeNameHash)`；按组件 `[OreoHookBinding]`/`[OreoTypeBinding]` 汇总，若某 runtime 对 Hook 有任一未类型绑定（或省略绑定=全部）组件则返回接受全部，否则仅接受绑定的类型哈希；`LoadedRuntime` 以可选符号加载（旧 generator/CoreCLR bridge 无导出返回 None，保持逐组件过滤回退）；`dispatch_subject_hook` 对 Hook 6..=11 在进入 runtime 前调用，返回 0 则跳过该 runtime。新增 `Pack.TypeBindingOnly` + `TypeOnlyDemo`（唯一 Hook 6 组件绑定 GRIZ），测试 `runtime_skip_type_bound_pack` 断言：MTNK tick 的 Hook 6 runtime 调用计数 0 / credits +0；GRIZ tick 进入 1 次 / credits +1。无 ABI 结构/尺寸变化，未固化 SDK 扫描表。**Round 24 SuperWeapon generation + D9 迁移**：`SuperWeaponInstance.generation: u32`（`#[serde(default)]`）在 grant 从 inactive→active 时 `wrapping_add(1)`；Hook 13 `SuperWeaponLaunchPayload` 增加 `generation: u64`（24→32B），SDK `SuperWeaponLaunchCall.Generation` 转发，`ScriptDemoComponent` 实例句柄改为 `(generation<<48)|((house&0xFFFF)<<32)|(superType&0xFFFFFFFF)`；新增 `grant_generation_increments_only_when_regranted` 断言首次 grant=1、重复 grant 不变、revoke 后 re-grant=2。Snapshot layout 从 `0x990D_9F3C` 迁移到 `0xA070_B1DF`；`ext_probe` payload 同步。**Round 26 generation>0 句柄分离测试**：`SuperWeaponScript.OnLaunch` 改为 `Launches += 1; AddMoney(7 * Launches)`（首个 launch 仍 +7）；扩展 `superweapon_script_instance_launch` 在真实首 launch 后直接 dispatch Hook 13：同 generation 0 第二次 → 复用同实例（`7 + 7*2 = 21`），generation 1 → 新句柄/新实例（`7 + 14 + 7 = 28`）；若句柄忽略 generation 则同实例第三次为 21、总计 42，断言可区分。**Round 27 Convert/Owner snapshot 覆盖**：`script_snapshot_replay_with_type_binding` 增开 (5,5)/(6,6) Russian MTNK，分别由 ZConvertProbe 转换（Counter OnConvert +4 Russian）与 ZOwnerProbe 转移给 American（OnOwnerChanged +6 新 owner）；转换后的 GRIZ 在下一 tick 触发 TypeBoundScript（再 +11 American），四辆 Counter 第 3 次 update 共 +40 Russian；快照时 Russian +4 / American +35，tick3 后 +44 / +35；`load_validated` 恢复扩展状态字节与原 +4/+35，重放 tick3 后 state 与原始 state3 一致且 credits +44/+35。**Round 28 Remove snapshot 覆盖**：`script_snapshot_replay_with_type_binding` 再增 (4,4) Russian MTNK 由 ZRemoveProbe 在 tick1 移除，CounterScript.OnRemove +5 Russian；快照前 credits Russian +9 / American +35，tick3 后 Russian +49 / American +35；快照恢复 state2 与 +9/+35，重放 tick3 得 state3 相等 +49/+35，移除坦克保持缺失且不重复 OnRemove。**Round 30 generation snapshot 持久化**：`script_snapshot_replay_with_type_binding` 的超级武器实例设置 `generation=1`（脚本句柄含 `1<<48`），`GameSnapshot::load_validated` 恢复后断言 `restored.super_weapons...generation() == 1`，且 state2/state3 字节与 credits 断言保持一致（美国 +35、俄罗斯 +9/+49）；验证 generation 字段及句柄状态跨真实 GameSnapshot 存读档保持。**Round 34 原生 CoreCLR bridge 转发**：`ext-coreclr-bridge/src/lib.rs` 加载 managed pack 时可选探测 `OreoExtAcceptsSubject`（旧 pack 缺失则 `None` 回退组件过滤），定义 `ManagedPack.accepts_subject: Option<fn(u32,u64)->i32>`；bridge 聚合多 pack 接受集合（任一有 `None` 或返回 1 则接受，全部返回 0 则拒绝）；新增 `#[no_mangle] oreo_ext_accepts_subject(hook_id: u32, type_name_hash: u64) -> i32`（无 bridge 时 fallback 1）。CoreCLR bridge 现在与 NativeAOT 一样可被引擎 `LoadedRuntime` 可选加载并在 Hook 6..11 进入前跳过；无 ABI 结构/尺寸变化。**Round 41 显式 [OreoGlobal] 契约**：新增 `[OreoGlobal(hook...)]`（无参=所有 Hook/全部类型）；subject hooks 6..=11 上绑定了 Hook 但既无 `OreoGlobal` 也无 `OreoTypeBinding` 的组件由生成器报 `OREO001` 编译错误（不再隐式接受全部）；`OreoExtAcceptsSubject` 只按显式声明生成，混合 pack 的 runtime 跳过语义由显式 `OreoGlobal` 决定；样例中 `ScriptDemo`/probes/`ProjectileComponent`/`ShieldComponent` 等补齐显式全局声明，`TypeOnlyProbe`/`TypeBindingProbe` 保持 GRIZ 类型绑定；`build-and-test` 与 `test-engine -Full` 全绿（6484/11/605）。**仍缺**：真实零售对局恢复验证 | `ScriptInstance.cs`；`Component.cs`；`OreoExtensionGenerator.cs`；`ScriptDemoComponent.cs`/`ProjectileScriptDemoComponent.cs`/`TypeBindingProbeComponent.cs`；`bench-scripts.ps1`；`artifacts/bench-scripts.txt`；`artifacts/script-state-check`；`ext_native.rs` tests；`type_binding_auto_attach_by_type_name`/`projectile_non_detonation_cleanup`/`script_instance_state_persists_and_restores`/`script_state_load_reconciles_stale_attached`/`script_snapshot_replay_with_type_binding`/`script_snapshot_projectile_replay` | descriptor/运行时级跳过、Bullet/Anim 类型过滤、SuperWeapon generation；真实场景/零售存档回归（D3/D4） |
| D19 | Hook 世界上下文与接入缺口 | ENV（等上游） | ① Hook 1/16/17 world 上下文已实现。② Hook 2 `ScenarioStart`/3 `ScenarioEnd` 仍无 schema `hooks[]`/engine callsite；client `cargo check` 仍缺 48 条编译期专有源资产。③ **用户 2026-12-18 确认：先不提供完整源码/嵌入资产，等上游提供再说**；`I:\Oreo-CnCNet-V2-Fix2-Full-Win64` 的嵌入资源仅作真实运行环境，不做逆向提取作为正式来源；不再盲搜资产。D19/Hook 2/3 挂起等上游 | `specs/d19-embedded-assets-investigation.md`；`docs/acceptance-history/full-win64-runtime-validation-2026-12-18.md`；`specs/api/oreo-ext-api-v0.json` `deferred_hooks` | 上游提供完整源码/资产后恢复 client build 与 Hook 2/3 schema+callsite+生命周期测试 |
| D20 | 写语义（1C deferred-command + Remove/决策只读 + pending-delete 闸门） | CLOSED | **Round 42–44 用户确认 1C**：权威真值读取、无 overlay、写只入队返回 accepted receipt、固定安全点 FIFO drain。**Round 43 加固**：Remove 递归/重复 guard（status 9）、决策 16/17 只读（status 8）。**Round 44 M3**：drain 中 Action/Set/Modify 对已 pending-delete 的实体目标统一跳过并 warn（house/cell/var 等非实体目标不受影响，AddMoney 等仍生效）；避免 Remove 后同队列 Set/Damage/Modify 改写 doomed 对象。**Round 45**：把可只读检查的失败条件前移（Damage/Kill/FireWeapon/AttachAnim/SpawnAnim/DetonateWarhead/LaunchSuperWeapon/SetVar/Convert）；新增只读 `Money(82)` house-reference Get（AddMoney 后续回调可读权威余额，无 overlay）；M3 gate 排除 `SetVar(1024)`（变量 id 与实体 stable id 重叠，避免误吞合法变量写，新增测试）；Modify handle 仍不返回/不可查询并文档化；19 Action 后置状态断言仅部分（Remove/Kill/FireWeapon/Convert/CreateObject/AddMoney 等），其余仍为后续 | `ext_native.rs`（`drain_safe_commands`/`pending_delete_entity`、guards/loader）；`uninit.rs`；`specs/api/README.md`；`docs/acceptance-history/core-fix-1c-2026-12-18.md`、`audit-1c-2026-12-18.md` | 22/23 写世界评估、浅校验补强、AddMoney/modifier 可观测性为后续 |

## 历史维护记录（Round 12–42，仅存档）

> 详细历史（D1–D25、Follow-up Round 1–24、P1 Round 1–9、P4 Round 8–10、Round 11 等）已归档至 `docs/acceptance-history/DEVIATIONS-history-round11.md`，以下为 Round 12 起历史维护记录（staged/旧计数/旧状态仅作历史）；当前状态以本文顶部状态表与 Round 43/44 记录为准。

- **Round 12（2026-12-17，阶段评审整改：脚本 P0 / D20 契约 / 文档纠偏）**：
  - **P0 脚本路径性能结构（D18）**：`ScriptManager` 改为按 handle 分桶（`Dictionary<ulong, HandleEntry>`；桶内 `Attached`/`Pending` 按 `ScriptId` 序数排序），`Find<T>`/`Update`/`ObserveType`/`ObserveOwner`/`Launch`/`Convert`/`RemoveAll` 只访问目标 handle 桶，不再扫描整表或拼接字符串前缀；`OreoExtensionBase` 新增 `OnSaveState`/`OnLoadState`，生成器在 `[SaveField]` 读写之后调用；`ScriptDemoComponent`/`ProjectileScriptDemoComponent` 移除每个对象 Update 中的 `SaveState()` 比较/回写与 Base64 `ScriptState` 字段，改由真实保存/加载边界序列化；`ScriptManager` 二进制状态 v3 同时保存 attached 与 pending 条目并保持 v1/v2 可读；新增 `bench-scripts.ps1`（ScriptsDemo，release，16→48 MTNK：tick 52.7→149.9 µs/tick、state_bytes 1043→2323B、保存边界单次 22.7→26.9 µs，近线性）。
  - **D20 契约**：实现侧暂按 v0 staged write semantics 落地并文档化（`specs/api/README.md` 新增契约表；`specs/reentrancy-safety-rfc.md` 记录；**产品确认待定**）；新增 `staged_readback_contract_v0` 锁定回调内只读世界/staged 投影/Damage 算术近似/SetMission raw id/provisional token 与 drain 应用；D20 由 `OPEN` 调整为 `PARTIAL`（残余精确化按需）。
  - **D19 纠偏**：Round 9 的“延后关闭”不计完成；Hook 2/3 仍缺 schema/callsite，客户端构建受缺 `src/i18n/vera20k.en.ini` 阻塞；状态由 `CLOSED` 改为 `PARTIAL`，后续动作写为完整环境接回。
  - **验收文档**：`NIGHTLY-ACCEPTANCE.md` 改为当前状态摘要（旧 Round 41 表格/陈旧数字移入历史归档 `docs/acceptance-history/NIGHTLY-ACCEPTANCE.pre-round12.md`）；`specs/api/README.md`、`specs/script-instance-model.md`、`specs/reentrancy-safety-rfc.md` 同步；基准范围说明补充 `bench-backends`/`bench-gating`/`bench-scripts` 的适用边界。
  - **验证**：`build-and-test.ps1` 全绿（7 个 NativeAOT 包、CoreCLR/bridge/多 pack 探针）；`test-engine.ps1 -Full` 全绿（Pack.All 21 passed；全量 **6477 passed / 11 known baseline failed / 605 ignored**，`artifacts/engine-full-test.log` 已更新）；`bench-scripts.ps1` 通过；`bench-backends` 长跑数据见 `artifacts/bench-backends.txt`/`bench-scripts.txt`。
- **剩余（见上表）**：D18 fresh runtime 脚本工厂/实例注册表、引擎级过滤/`[OreoTypeBinding]`/SuperWeapon generation；D19 完整环境 Hook 2/3；D20 按需精确化；D1/UI、D3/D4（真实零售与 11 基线）、D16 等原登记项不变（D17 已于 2026-12-18 CLOSED：项目名 Oreo）。

- **Round 13（2026-12-17 晚，追加评审整改：D18 恢复闭环 + D20 待确认 + 数据纠偏）**：
  - **ReadState reconcile**：`ScriptManager.ReadState` 先清 pending，再按读入状态更新同 key 活实例/恢复缺失 attached，最后静默移除不在读入状态内的 stale Attached（不调用 `OnRemove`/无副作用）；旧状态回滚/热加载不再残留新 attach 的脚本实例。
  - **fresh-runtime 恢复**：新增 `ScriptManager.BindScript(string, Func<OreoScript>)`/泛型重载；`ScriptsDemo` 注册 Counter/Faulty/SuperWeapon 工厂，`ProjectileScriptDemoComponent` 注册 Projectile 工厂；`ReadState(reader, context)` 用工厂立即实例化 attached 脚本并调用 `OnAttach`，缺工厂才退回 pending；SuperWeapon/Projectile 等不再依赖下一次 Hook 重挂。直接校验 `artifacts/script-state-check`：`PASS factory/pending/reconcile roundtrip bytes=68`。
  - **回归测试**：新增 `script_state_load_reconciles_stale_attached`（旧态→额外 tank 新 attach→加载旧态字节相等→重放一 tick 与原始后续状态字节一致；`test-engine.ps1` 增加步骤）；脚本实际测试覆盖增至 7 个专项 + type-binding 1；全量 **6478 passed / 11 known baseline failed / 605 ignored**（Pack.All 22）。
  - **文档/数据纠偏**：D15 行改为当前 `bench-gating` 36.20/39.41/79.44ms 并注明 Round 7 旧值仅历史；D20 行与 API/RFC 改为“实现侧契约、待产品确认”；D18 更新 Round 13 进展；`bench-scripts.ps1` 复测更新：16→48 MTNK tick 59.5→156.6 µs/tick、state 1043→2323B、保存 15.2→26.0 µs。
  - **未做/下一项**：引擎级按类型过滤/订阅表、`[OreoTypeBinding]`、SuperWeapon generation（D18）；真实场景脚本垂直切片与 D3/D4 完整环境回归；等待 D20 产品确认。

- **Round 14（2026-12-17 晚，脚本垂直切片：TypeBinding 持久化 + GameSnapshot 校验加载/重放）**：
  - **TypeBinding 实例持久化**：`TypeBindingProbeComponent` 版本 1.1.0，`OnRegister` 注册 `TypeBoundScript` 工厂；`OnSaveState`/`OnLoadState` 持久化其 `ScriptManager`；`TypeBoundScript` 增加 `WriteState/ReadState` 持久化 `_updates`；`type_binding_auto_attach_by_type_name` 保持通过，状态快照覆盖类型绑定实例。
  - **GameSnapshot 垂直切片**：新增 `script_snapshot_replay_with_type_binding`（`test-engine.ps1` 增加步骤）：Spawns Russian MTNK + GRIZ；CounterScript 第 3 次更新各 +10、TypeBoundScript 首帧 +11、FaultyScript 隔离；2 tick 后 `GameSnapshot::save`，再推进 1 tick 得 `state3`；用 `GameSnapshot::load_validated` 恢复（经 `deserialize_admitted` 实际调用 `load_state_bytes`），断言扩展状态字节==`state2`、credits 恢复；重放一 tick 后扩展状态字节==`state3`、credits 与 `state2`+原后续一致；合成 arena 需测试侧重同步 logic membership，且全量 state hash 不复现（非扩展 turn-stream/cache，D3/D4）。
  - **发现并修正既有假阳性**：`runs_real_frames_with_native_hooks_and_state_hash` 原使用 `GameSnapshot::load`（`load_unchecked`，不恢复 native 扩展状态），断言因原 sim 未变化而空过；改为 `GameSnapshot::load_validated` + 实际 map_name，恢复扩展状态断言真正生效（Pack.All 下通过）。
  - **验证**：`build-and-test.ps1` 全绿；`test-engine.ps1 -Full` 全绿（Pack.All 23、Scripts 专项 8 含 snapshot、type-binding 1；全量 **6479 passed / 11 known baseline failed / 605 ignored**，`artifacts/engine-full-test.log` 已更新）；`bench-scripts.ps1` 重测：16→48 MTNK tick 52.3→144.8 µs/tick、state 1059→2339B、保存 12.5→27.1 µs；D20 仍为“实现侧契约、待产品确认”。

- **Round 15（2026-12-17 晚，垂直切片扩展 SuperWeapon 实例）**：
  - `script_snapshot_replay_with_type_binding` 增加 `[SuperWeaponTypes] 0=TestSW`、American base_center=(20,20) 与 ready `SuperWeaponInstance`；`SuperWeaponProbeComponent` 首帧 LaunchSuperWeapon → Hook 13 → `SuperWeaponScript.OnLaunch` 向 American +7；断言 American 总增量 11+7=18；2 tick snapshot → tick3（Russian counters +20）→ `load_validated` 恢复（扩展状态=state2、credits 恢复含 +18）→ 重放一 tick（扩展状态=state3、credits Russian+20/American+18）。
  - 验证：`test-engine.ps1 -Full` 全绿（Pack.All 23、Scripts 专项 8、type-binding 1；全量 **6479 passed / 11 baseline failed / 605 ignored**；`artifacts/engine-full-test.log` 已更新）；无新增测试条目；`bench-scripts` 数据沿用 Round 14 重测。





- **Round 16（2026-12-18，Projectile 实例纳入 GameSnapshot 垂直切片）**：
  - 新增 `script_snapshot_projectile_replay`（`test-engine.ps1` 步骤）：Gun/Speed=1/Inviso=no，American MTNK(8,16) 对 Russian target(12,16)；tick1 FireProbe 开火、弹体在飞、ProjectileScript 首帧 +3；保存 state1+snapshot；原始 tick2 得 state2（state1!=state2，不重复支付）；`load_validated` 恢复 state1/credits 3；重同步 logic membership 后重放一帧得 state2、credits 仍 3；state_hash 稳定；全量 state_hash 不复现属 D3/D4。
  - 诊断时误改既有 `projectile_script_instance_frame` 规则已还原，原测试仍通过。
  - 验证：`test-engine.ps1 -Full` 全绿（Pack.All 24、Scripts 专项 9、type-binding 1；全量 **6480 passed / 11 baseline failed / 605 ignored**，`artifacts/engine-full-test.log` 已更新）；`build-and-test.ps1` 本轮未改 C#/ABI，沿用 Round 15 全绿。
  - 下一步：引擎级类型绑定/订阅评估与实现；D20 仍待产品确认；D19 ENV 未变。




- **Round 17（2026-12-18，最小引擎辅助类型过滤）**：
  - `OreoTypeBindingAttribute(uint hookId, string typeName)`（及 string 单参默认 Hook 6）；`OreoExtensionBase.AcceptsSubjectType(uint, ulong)`；生成器依据属性计算 FNV-1a 64-bit 类型名哈希并生成 `AcceptsSubjectType` override；`FilterComponents(hookId, subjectTypeHash, comps)` 与 dispatch 传入 `call->Reserved0`。
  - engine `ext_native`：抽取 `type_name_hash`；`host_get TypeNameHash(26)` 复用；`dispatch_subject_hook` 对 Hook 6/7 计算 subject 的 interned 类型名哈希并写入 `OreoHookCall.Reserved0`（其他 Hook 0）；不改变 `OreoHookCall` 64B/ABI 尺寸，CoreCLR bridge 原样转发指针因此兼容。
  - `TypeBindingProbeComponent` 使用 `[OreoTypeBinding(OreoAbi.HookTechnoUpdate, "GRIZ")]`；移除 `TypeNameHash` 属性读取与 `SyncTypeBindings`/`BindType` 扫描，仅保留 owner 检查后直接 Find/Attach/Update；`ScriptManager.BindType/SyncTypeBindings` 仍作为 SDK API 保留（未删除），但该 MVP 不再热路径使用。
  - 验证：`build-and-test.ps1` 全绿（生成器/所有包重建；`TypeBindingProbe` 编译与 probe）；`test-engine.ps1 -Full` 全绿（Pack.All 24；Scripts 专项 9；type-binding 1；type_binding_auto_attach_by_type_name 2 GRIZ+1 MTNK 仍 +22 证明 MTNK 被过滤、GRIZ 被放行；snapshot 两切片仍通过；全量 **6480 passed / 11 baseline failed / 605 ignored**，`artifacts/engine-full-test.log` 更新）；`bench-scripts.ps1` 重测：16→48 MTNK tick 51.7→141.4 µs/tick、state 1059→2339B、保存边界 12.6→25.45 µs（单机波动）。
  - 评估结论：先用 `Reserved0` + 生成过滤获得“引擎提供类型、组件无需扫描/Get TypeNameHash”的最小闭环；descriptor/运行时级跳过（混合 pack 仍进入 runtime 再按组件过滤）和 Bullet/Anim 扩展留待后续；SuperWeapon generation 仍未实施；D20 待产品确认。




- **Round 18（2026-12-18，SuperWeapon generation 评估 + D19 i18n 资产恢复）**：
  - **SuperWeapon generation 试验/回退**：曾实现 `SuperWeaponInstance.generation`（grant 递增）、Hook 13 payload/C# `SuperWeaponLaunchCall.Generation` 与 SDK handle `(generation<<48)|...`；全量回归新失败（6479 passed / 13 failed vs baseline 11）：`snapshot::migration::tests::the_current_writer_layout_is_the_audited_migration_target`（layout 0x990D_9F3C→2691740127）与 `previous_factory_completion_bytes_migrate_without_a_factory_error`（`UnsupportedTarget(2691740127)`）；原因是新增序列化字段改变 snapshot layout 且旧快照迁移链未覆盖。已全部回退（core superweapon/fire/ext_native payload/Abi.cs/generator/ScriptDemo handle/临时测试）；全量恢复 **6480 passed / 11 failed / 605 ignored**（7096 total）。结论：generation 必须先完成 D9 的 snapshot layout 迁移（新 layout 常量 + 旧快照 missing-field 迁移），不能直接加字段；本轮不保留该实现。
  - **D19 环境**：从上游 GitHub `YuriPlanet/vera20k/src/i18n` 下载 19 个缺失非 rs 资产到 `Oreo/src/i18n`（现 21 文件/3.22MB，含 en/zh-CN/其他语言 ini、vi.letters、subtitles/cameos）；`cargo check -p vera20k --lib` 先越过 i18n 检查、失败于缺 `src/render/fonts`；补入 `Unifont-CJK-15.bin`（152KB，其余字体大文件过慢未全量下载，16MB CJK 中止并清理半成品）后，失败点转为缺失 `src/render/*.wgsl`/`smaa` 等渲染资源（batch/zdepth/zsprite/sprite_voxel/surface_strokes/chrono_screen/fxaa/smaa 等）；D19 仍 `PARTIAL`/ENV 阻塞，下一步补齐完整渲染/字体资产后重试 client build，再恢复 Hook 2/3 schema/callsite。
  - 其他：Round 17 的 `[OreoTypeBinding]`/`Reserved0` 类型过滤实现保持不变；`build-and-test.ps1` 未因回退/资产变更重跑（C#/ABI 与 Round 17 一致）；`test-engine.ps1 -Full` 全绿（6480/11/605）；`artifacts/engine-full-test.log` 已更新。





- **Round 19（2026-12-18，D19 渲染 shader 资产继续恢复）**：
  - 从上游 `src/render` 补齐 36 个 `*.wgsl`（batch/zdepth/zsprite/sprite_voxel/surface_strokes/chrono_screen/voxel_gpu 等）到 `Oreo/src/render/`；加上 Round 18 的 `src/i18n` 19 个资产与 `Unifont-CJK-15.bin`。
  - 重试 `cargo check -p vera20k --lib --offline`：仍有 54 条 missing-asset 错误，集中 `fxaa.wgsl`、`smaa/{blend,edges,weights}.wgsl`+`area.png`/`search.png`、`model_resolve.wgsl`、`radar/compose.wgsl`、`live-buildings.png`、`reshade*.wgsl`、`animation_spill.wgsl` 等；完整清单保存到 `docs/acceptance-history/d19-client-missing-assets.txt`。部分 smaa/reshade 文件不在上游 `main` 树（API tree 无 smaa 目录），需要其他分支/二进制资产来源，故 D19 仍 `PARTIAL`/ENV，未实现 Hook 2/3。
  - 本轮未改动 core/C#/ABI；上一轮 `test-engine.ps1 -Full` 基线保持 **6480 passed / 11 failed / 605 ignored**（7096 total）；Round 17 `[OreoTypeBinding]`/Reserved0 过滤保持不变。



- **Round 20（2026-12-18，D19 跨分支资产搜索与清单更新）**：
  - 通过 GitHub API 检查上游 19 个分支的 tree，针对 client missing-asset 清单匹配可用文件；从 `feature/parallel-object-pass` 补齐 `src/render/radar/compose.wgsl`（已在 main）、`src/render/surface_line_cubic_table.bin`、`src/app/vera_icon.png`、`src/ui/shell/shell_layout.ini`、`src/ui/veraui_default.ini`、`src/app/diagnostics/tactical_capture/contract.v2.json`。
  - 重跑 `cargo check -p vera20k --lib --offline`：missing-asset 错误从 54 条降到 48 条；剩余 `fxaa.wgsl`、`smaa/*`、`model_resolve.wgsl`、`live-buildings.png`、`reshade*.wgsl`、`animation_spill.wgsl` 等不存在于上游 main 或 19 个分支，属当前快照/fork 缺失资产；清单更新于 `docs/acceptance-history/d19-client-missing-assets.txt`（搜索脚本 `docs/acceptance-history/search-d19-branches.ps1`）。D19 仍 `PARTIAL`/ENV，且本轮确认仅靠上游公开分支无法补齐 client 构建；Hook 2/3 仍未接入。
  - 未改动 core/C#/ABI；上一轮 `test-engine.ps1 -Full` 基线保持 **6480 passed / 11 failed / 605 ignored**（7096 total）。



- **Round 21（2026-12-18，类型过滤类型哈希扩展到 Bullet Hooks 10/11）**：
  - `ext_native::subject_type_name_hash` 从仅 Hook 6/7 扩展到 Hook 10/11：`sim.projectiles.get(subject).payload().projectile_type()` 解析 projectile type InternedId 后计算与 `host_get TypeNameHash`/`ScriptManager.HashTypeName` 相同的 FNV-1a 64-bit；`dispatch_subject_hook` 对 10/11 将哈希写入 `OreoHookCall.Reserved0`，生成 `FilterComponents`/`AcceptsSubjectType` 可直接按 Bullet 类型过滤（无需 SDK Get/扫描）。
  - `script_snapshot_projectile_replay` 增加断言：tick1 飞行中 bullet 的 `subject_type_name_hash(&sim, 10, bullet) == type_name_hash("Shell")`；该测试同时覆盖 ProjectileScript snapshot 恢复/重放，继续通过。
  - 验证：`test-engine.ps1 -Full` 全绿（Pack.All 24、脚本专项 9、type-binding 1；全量 **6480 passed / 11 baseline failed / 605 ignored**，`artifacts/engine-full-test.log` 更新）；无新增测试条目（扩展既有断言）；未改 C#/ABI。
  - 剩余：descriptor/运行时级跳过（混合 pack 仍进入 runtime 后按组件过滤）、Anim 8/9 类型哈希、SuperWeapon generation（需 D9 迁移）、D19 ENV、D20 产品确认。




- **Round 22（2026-12-18，类型过滤类型哈希扩展到 Anim Hooks 8/9）**：
  - `ext_native::subject_type_name_hash` 增加 Hook 8/9：`sim.substrate.anims.get(subject).map(|anim| type_name_hash(interner.resolve(anim.type_id())))`；`dispatch_subject_hook` 对 Anim 8/9 写入 `OreoHookCall.Reserved0`，生成 `[OreoTypeBinding]` 过滤可用于 Anim Hook。至此类型哈希覆盖 Techno 6/7、Anim 8/9、Bullet 10/11。
  - 新增常驻测试 `sim::ext_native::tests::subject_type_hash_covers_anim_hooks`：加载 `[Animations] 0=FIRE` + `[FIRE] End=20` 固定 art，`spawn_anim_object` 创建 FIRE Anim，断言 Hook 8/9 的 `subject_type_name_hash` == `type_name_hash("FIRE")`。
  - 验证：`test-engine.ps1 -Full` 全绿（Pack.All 25、脚本专项 9、type-binding 1；全量 **6481 passed / 11 known baseline failed / 605 ignored**，7097 total；`artifacts/engine-full-test.log` 已更新）；未改 C#/ABI；`build-and-test.ps1` 沿用 Round 17 通过状态。
  - 剩余：descriptor/运行时级跳过（混合 pack 仍进入 runtime 后按组件过滤）、SuperWeapon generation（需 D9 迁移）、真实零售对局、D19 ENV、D20 产品确认。




- **Round 23（2026-12-18，runtime 级类型跳过 `oreo_ext_accepts_subject`）**：
  - 生成器新增可选导出 `oreo_ext_accepts_subject(uint hookId, ulong typeNameHash) -> int`（仅当存在显式 hook 绑定的组件；若任一组件未绑定 hook 或无类型绑定则返回接受全部）；无 ABI 结构/尺寸变化，不新增 SDK 扫描表，也不改 `OreoRuntimeDescriptor`。`LoadedRuntime` 以可选符号加载，旧生成器与 CoreCLR bridge 缺导出时保持 `None` 回退逐组件过滤。
  - `dispatch_subject_hook` 对 Hook 6..=11 在进入 runtime 前调用 `accepts_subject`，返回 0 则跳过 runtime dispatch；`OreoHookCall.Reserved0` 类型哈希路径不变。新增 `#cfg(test)` `SUBJECT_RUNTIME_DISPATCHES` 计数器（仅 Hook 6）用于验证真正未进入 runtime。
  - 新增最小 `TypeOnlyDemo`（`TypeOnlyProbeComponent`，Hook 6 + `[OreoTypeBinding(HookTechnoUpdate,"GRIZ")]`，每次更新对 American +1 credit）与 `Pack.TypeBindingOnly`（唯一组件）。`build-and-test.ps1` 发布列表扩展为 8 个 NativeAOT pack；`test-engine.ps1` 新增 type-only pack 专项步骤。
  - 新测试 `runtime_skip_type_bound_pack` 通过：MTNK 单 tick → Hook 6 runtime dispatch count **0**、credits **+0**；GRIZ 单 tick → dispatch count **1**、credits **+1**。
  - 验证：`build-and-test.ps1` → `ALL BUILD AND PROBE CHECKS PASSED`（含新 pack 与 CoreCLR 回归）；`test-engine.ps1 -Full` → `ENGINE REGRESSION CHECKS PASSED`（Pack.All 26、Scripts 9、type-binding 1、runtime-skip 1；全量 **6482 passed / 11 known baseline failed / 605 ignored**，7098 total；`artifacts/engine-full-test.log` 更新）。
  - 剩余：混合 pack 含未绑定组件时语义必须接受全部（不能 runtime 跳过）；CoreCLR bridge 尚未转发可选导出；SuperWeapon generation 仍需 D9 迁移；D19 ENV、D20 产品确认。





- **Round 24（2026-12-18，SuperWeapon generation + D9 snapshot layout 迁移）**：
  - **D9 迁移**：`snapshot/migration.rs` 将当前 audited layout 更新为新 digest `EXT_NATIVE_STATE = 0xA070_B1DF`（新增 `SuperWeaponInstance.generation`），把旧当前布局记为 `PRE_SUPERWEAPON_GENERATION = 0x990D_9F3C`；`GENERATION_FIELD = ("SuperWeaponInstance", &["generation"])` 加入 `absent_superweapon_strikes!`/显式 absent arms，旧布局 `PRE_SUPERWEAPON_GENERATION => &[GENERATION_FIELD]` 且不删除 manager stores/不缺席 variants；迁移测试期望列表补 generation 字段与 owner。定向 `sim::snapshot::migration::tests`：11 passed / 3 baseline `.sav` 失败（均 `invalid value: integer 4915200...`，属 D4 已知夹具基线）。
  - **SuperWeapon generation**：`SuperWeaponInstance` 增加 `#[serde(default)] generation: u32`；`apply_grant_state` 在 inactive→active 时 `wrapping_add(1)`（重复 grant no-op、deactivate 保留，re-grant 为新 generation）；`generation()` accessor。`fire.rs` 将当前 generation 传入 `super_weapon_launch`；Hook 13 `SuperWeaponLaunchPayload` 增 `generation: u64`（24→32B），C# SDK `SuperWeaponLaunchPayload`/`SuperWeaponLaunchCall` 增 `Generation`，generator 转发，`ScriptDemoComponent` 句柄改为 `(generation << 48) | ((house & 0xFFFF) << 32) | (superType & 0xFFFFFFFF)`；`ext_probe.rs` payload 同步。新增 `grant_generation_increments_only_when_regranted`（首次 grant=1、重复 grant 保持 1、revoke 后 re-grant=2）。
  - **验证**：`build-and-test.ps1` → `ALL BUILD AND PROBE CHECKS PASSED`（8 NativeAOT packs、CoreCLR、probes 全部更新重建通过）；`test-engine.ps1 -Full` → `ENGINE REGRESSION CHECKS PASSED`（Pack.All 26、Scripts 9、type-binding 1、runtime-skip 1；全量 **6483 passed / 11 known baseline failed / 605 ignored**，7099 total；`artifacts/engine-full-test.log` 更新）；专项 `script_snapshot_replay_with_type_binding`/`script_snapshot_projectile_replay`/`superweapon_script_instance_launch` 通过。
  - 剩余：混合 pack 未绑定组件语义、CoreCLR bridge 可选导出转发、真实零售对局恢复验证；D19 ENV；D20 产品确认。



- **Round 25（2026-12-18，SuperWeapon generation 的 previous-layout 迁移测试）**：
  - 新增 `sim::snapshot::migration::tests::superweapon_generation_previous_layout_omits_field`：在真实 `Simulation` 中插入 `SuperWeaponInstance` 并 `set_generation_for_test(2)`，`GameSnapshot::save` → 当前布局解码仍为 2；置 `snapshot.layout = PRE_SUPERWEAPON_GENERATION` 后用 `serialize_previous`/`deserialize_previous` 往返，断言 `missing` 非空且前布局解码的 generation 为 0（`#[serde(default)]`）；`SuperWeaponInstance::set_generation_for_test` 为 `cfg(test/test-support)` helper。不改变 baseline 断言。
  - 验证：`test-engine.ps1 -Full` 全绿（Pack.All 26、Scripts 9、type-binding 1、runtime-skip 1；全量 **6484 passed / 11 known baseline failed / 605 ignored**，7100 total；`artifacts/engine-full-test.log` 更新）；未改 C#/ABI，沿用 Round 24 `build-and-test.ps1` 通过状态。
  - 剩余：混合 pack 未绑定组件语义、CoreCLR bridge 可选导出转发、generation>0 时 ScriptManager 句柄分离无独立单测、真实零售对局；D19 ENV、D20 产品确认。



- **Round 26（2026-12-18，generation>0 SuperWeaponScript 句柄分离测试）**：
  - `ScriptsDemo.SuperWeaponScript.OnLaunch` 改为每次 `Launches += 1` 后支付 `7 * Launches`；首 launch 仍 +7，复用同实例第二次 +14，新 generation 实例首 launch 再 +7，使句柄是否纳入 generation 可通过 credits 观察。
  - 扩展 `superweapon_script_instance_launch`：真实 `LaunchSuperWeapon` 首 launch（gen0）+7；随后直接 `super_weapon_launch(..., generation=0)` 断言总 +21（同 handle 复用同一 `SuperWeaponScript`，Launches=2）；再 `generation=1` 断言总 +28（`(1<<48)` 新 handle 新实例，Launches=1）；若旧 handle 忽略 generation 会得到 +42，测试可区分。测试继续验证 `state_bytes` 非空。
  - 验证：`build-and-test.ps1` → `ALL BUILD AND PROBE CHECKS PASSED`（8 NativeAOT packs、CoreCLR、probes）；`test-engine.ps1 -Full` → `ENGINE REGRESSION CHECKS PASSED`（Pack.All 26、Scripts 9；全量 **6484 passed / 11 known baseline failed / 605 ignored**，7100 total；`artifacts/engine-full-test.log` 更新）。
  - 剩余：混合 pack 未绑定组件语义、CoreCLR bridge 可选导出转发、真实零售对局；D19 ENV、D20 产品确认。



- **Round 27（2026-12-18，Convert/Owner 纳入 GameSnapshot 重放切片）**：
  - 扩展 `script_snapshot_replay_with_type_binding`：新增 Russian MTNK 于 (5,5)（ZConvertProbe → GRIZ，CounterScript.OnConvert +4 Russian）与 (6,6)（ZOwnerProbe → American，CounterScript.OnOwnerChanged +6 American）；转换后的 GRIZ 在下一 tick 被 TypeBindingProbe 接收（TypeBoundScript +11 American）；四辆 Counter（原 (8,16)/(10,16) + 转换/转移两辆）第 3 次 update 共 +40 Russian。
  - 断言：快照前（2 tick）Russian **+4** / American **+35**（原 18 + owner 6 + converted GRIZ 11）；原始 tick3 后 Russian **+44** / American **+35**；`GameSnapshot::load_validated` 恢复的扩展状态字节等于 state2，credits 恢复 +4/+35；重同步 logic membership 后重放 tick3 得 state3 相等、credits +44/+35；`restored.state_hash()` 稳定。
  - 验证：`test-engine.ps1 -Full` 全绿（Pack.All 26、Scripts 9；全量 **6484 passed / 11 known baseline failed / 605 ignored**，7100 total；`artifacts/engine-full-test.log` 更新）；本扩展未改 C#/ABI，沿用 Round 26 `build-and-test.ps1` 通过状态。
  - 剩余：混合 pack 未绑定组件语义、CoreCLR bridge 可选导出转发、真实零售对局；D19 ENV、D20 产品确认。



- **Round 28（2026-12-18，Remove 生命周期纳入 GameSnapshot 重放切片）**：
  - 扩展 `script_snapshot_replay_with_type_binding`：新增 (4,4) Russian MTNK，tick1 由 `ZRemoveProbe` 执行 Action::Remove；其 CounterScript 通过 `OnRemove` 支付 +5 Russian 并随实体移除；移除后剩余 4 辆 Counter 仍按第 3 次 update 支付 +40。
  - 断言更新：快照前（2 tick）Russian **+9**（convert 4 + remove 5）/ American **+35**；原始 tick3 后 Russian **+49** / American **+35**；`load_validated` 恢复 state2 与 +9/+35（移除坦克不在恢复世界、ScriptManager 无 stale 条目）；重放 tick3 后 state 与原始 state3 相等且 +49/+35，`state_hash` 稳定。
  - 验证：`test-engine.ps1 -Full` 全绿（Pack.All 26、Scripts 9；全量 **6484 passed / 11 known baseline failed / 605 ignored**，7100 total；`artifacts/engine-full-test.log` 更新）；未改 C#/ABI，沿用 Round 26 `build-and-test.ps1` 通过状态。
  - 剩余：混合 pack 未绑定组件语义、CoreCLR bridge 可选导出转发、真实零售对局；D19 ENV、D20 产品确认。


- **Round 29（2026-12-18，bench-scripts 基准刷新）**：
  - 重建 `artifacts/bench-runner` release（`CARGO_TARGET_DIR=I:\vera\Oreo\target cargo build --release --offline`，6m14s，含当前 runtime skip / generation / D9 迁移源码），重跑 `bench-scripts.ps1`（30 tick，warmup 5，rounds 3，release）。
  - 最新 `artifacts/bench-scripts.txt`：16 units `min_ms=1.84 us_per_tick=61.2 state_bytes=1059 state_save_us=14.33`；48 units `min_ms=4.09 us_per_tick=136.5 state_bytes=2339 state_save_us=33.29`。此前 Round 17 记录为 51.7→141.4 µs/tick、state 1059→2339、save 12.60→25.45 µs；本次 16-unit 略高、48-unit 略低，处于共享环境微基准波动范围（NIGHTLY 已注明共享 Windows 环境噪声），未见结构性回退。
  - 本轮未改 core/C#/ABI/测试；上一轮 `test-engine.ps1 -Full` 保持 **6484 passed / 11 known baseline failed / 605 ignored**（7100 total）；`artifacts/engine-full-test.log` 保持最新。



- **Round 30（2026-12-18，SuperWeapon generation 纳入 GameSnapshot 恢复断言）**：
  - 在 `script_snapshot_replay_with_type_binding` 中把超级武器实例 `generation` 设为 1（`set_generation_for_test(1)`），因此 SuperWeaponScript 句柄包含 `1 << 48`；快照前 credits 仍为 American +35 / Russian +9（含 Convert 4 + Remove 5），tick3 为 +35/+49。
  - `GameSnapshot::load_validated` 恢复后新增断言 `restored.super_weapons...generation() == 1`，验证 generation 字段与脚本句柄随真实快照恢复；恢复 state2、重放 tick3 得 state3 的既有断言全部通过。
  - 验证：`test-engine.ps1 -Full` 全绿（Pack.All 26、Scripts 9；全量 **6484 passed / 11 known baseline failed / 605 ignored**，7100 total；`artifacts/engine-full-test.log` 更新）；未改 C#/ABI/测试计数。
  - 剩余：混合 pack 未绑定组件语义、CoreCLR bridge 可选导出转发、真实零售对局；D19 ENV、D20 产品确认。


- **Round 31（2026-12-18，API schema 元数据同步）**：
  - 更新 `specs/api/oreo-ext-api-v0.json`：Hook 13 `SuperWeaponLaunch` payload 追加 `{ "name": "generation", "type": "u64" }`（与 32B payload / SDK `Generation` 一致）；`notes` 补充 optional runtime export `oreo_ext_accepts_subject(uint hookId, ulong typeNameHash) -> int`（旧生成器/CoreCLR bridge 缺省回退逐组件过滤）与 Hook 13 generation 语义。
  - 验证：`build-and-test.ps1` schema 校验通过并全绿（`ALL BUILD AND PROBE CHECKS PASSED`，8 NativeAOT packs + CoreCLR + probes）；本轮无 core/C#/测试变更，上一轮 `test-engine.ps1 -Full` 基线保持 **6484 passed / 11 known baseline failed / 605 ignored**（7100 total）。
  - 剩余：混合 pack 未绑定组件语义、CoreCLR bridge 可选导出转发、真实零售对局；D19 ENV、D20 产品确认。


- **Round 32（2026-12-18，self-contained CoreCLR 打包复验 + D19 发布资产检查）**：
  - 重跑 `package-selfcontained.ps1`：`=== SELF-CONTAINED CORECLR LAYOUT PASSED ===`，bundle `runtime 10.0.16` 到 `artifacts/dist/OreoSampleCoreClrSelfContained`，bridge CoreCLR probes 全通过（`SuperWeaponLaunch -> status=0`、`save_state -> 552 bytes`、`save/load determinism: PASS`、`ALL PROBES PASSED`），当前 8-pack/generator/bridge 组合的 self-contained 布局无回退。
  - 检查上游 GitHub Releases（v0.5.0 / v0.5.0-20261213 / v0.4.9 / v0.4.9-20261211 / v0.4.8）：仅有 Windows/macOS/Linux 安装包与 launcher，未提供含缺失 `fxaa.wgsl`/`smaa/*`/`reshade*.wgsl` 的源码或资产归档；D19 仍为 ENV/专有资产阻塞，需当前 fork/完整构建环境。
  - 本轮未改 core/C#/ABI/测试；上一轮 `test-engine.ps1 -Full` 基线保持 **6484 passed / 11 known baseline failed / 605 ignored**（7100 total）。


- **Round 33（2026-12-18，CoreCLR 托管 facade 暴露 `AcceptsSubject`）**：
  - 生成器 `OreoManagedEntry` 新增 `public static int AcceptsSubject(uint hookId, ulong typeNameHash)`，直接转发生成的 `OreoRuntimeExports.OreoExtAcceptsSubject`；CoreCLR 托管宿主无需原生 bridge 导出即可查询 runtime 级类型接受结果。
  - `CoreClrHost/Program.cs` 反射加载 `AcceptsSubject`，在组件校验后调用 `CallInt(acceptsSubject, 1u, 0UL)` 断言 `accepts_subject(FrameEnd,0) -> 1`（当前两 pack：Shield 无 hook binding = 全接受；Projectile 显式绑 FrameEnd 且无类型绑定 = 接受全部类型）。
  - 验证：`build-and-test.ps1` → `ALL BUILD AND PROBE CHECKS PASSED`（CoreCLR 托管宿主/多 pack/self-contained 探针全通过；`CORECLR PROBES PASSED`）；`test-engine.ps1 -Full` → `ENGINE REGRESSION CHECKS PASSED`（全量 **6484 passed / 11 known baseline failed / 605 ignored**，7100 total；`artifacts/engine-full-test.log` 更新）。无 ABI 结构/尺寸变化；原生 bridge 仍不导出可选符号（`LoadedRuntime` 回退逐组件过滤）。
  - 剩余：混合 pack 未绑定组件语义、原生 CoreCLR bridge 可选导出转发、真实零售对局；D19 ENV、D20 产品确认。



- **Round 34（2026-12-18，原生 CoreCLR bridge 转发 optional `oreo_ext_accepts_subject`）**：
  - 修改 `ext-coreclr-bridge/src/lib.rs`：`ManagedPack` 增加可选 `accepts_subject: Option<unsafe extern "C" fn(u32,u64)->i32>`；加载循环通过 `load_assembly_and_get_function_pointer` 可选解析 `OreoExtAcceptsSubject`（新生成器产出；缺失时 `None` 保持旧逐组件过滤回退）；`Bridge::accepts_subject` 聚合多 pack：任一 pack 无 optional（旧 pack）或返回 1 → 返回 1；全部返回 0 → 返回 0；新增导出 `oreo_ext_accepts_subject(hook_id, type_name_hash)`，无 bridge fallback 1。
  - 验证：`build-and-test.ps1` 重编译 bridge 并全绿（`ALL BUILD AND PROBE CHECKS PASSED`；bridge 载入 `OreoPack.CoreClr` / `OreoPack.CoreClr.Damage+Projectile` 均 `ALL PROBES PASSED`）；`test-engine.ps1 -Full` 全绿（Pack.All 26、Scripts 9；全量 **6484 passed / 11 known baseline failed / 605 ignored**，7100 total；`artifacts/engine-full-test.log` 更新）。`OreoHookCall`/descriptor 尺寸未变；CoreCLR 托管 facade `OreoManagedEntry.AcceptsSubject` 保持可用。
  - 剩余：混合 pack 未绑定组件语义、真实零售对局；D19 ENV、D20 产品确认。


- **Round 35（2026-12-18，新 bridge 的 self-contained 布局复验）**：
  - 在 Round 34 更新 `ext-coreclr-bridge` 后重跑 `package-selfcontained.ps1`：`=== SELF-CONTAINED CORECLR LAYOUT PASSED ===`；bundle `runtime 10.0.16` 至 `artifacts/dist/OreoSampleCoreClrSelfContained`，CoreCLR 多 pack 探针通过（`runtime=oreo.coreclr.bridge version=multi-pack`、`SuperWeaponLaunch -> status=0`、`ALL PROBES PASSED`）。
  - 校验 `extensions/samples/bridge/oreo_coreclr_bridge.dll`、`ext-coreclr-bridge/target/debug/oreo_coreclr_bridge.dll` 与 self-contained bundle 中 bridge 的 SHA-256 均为 `B74BBFD7...D27F1302E`（307200 bytes，时间 2026-12-18 01:52:11），确认自包含包携带含 `oreo_ext_accepts_subject` 转发的新 bridge，未混入旧二进制。
  - 本轮未改 core/C#/ABI/测试；上一轮 `test-engine.ps1 -Full` 基线保持 **6484 passed / 11 known baseline failed / 605 ignored**（7100 total）。


- **Round 36（2026-12-18，bench-gating 门控基准刷新）**：
  - 重跑 `bench-gating.ps1`（debug test profile，48 MTNK × 12 tick，2 轮取 min，仅 D15 门控验证）：`none 32.39ms` / `frame-only 31.96ms` / `techno-update 63.98ms`；`binds_techno_update` 仅 techno-update 为 true，frame-only 保持并行路径。此前 Round 12/17 记录为 36.20/39.41/79.44ms；本次同属共享环境 debug 单次测量波动（见 `artifacts/bench-gating.txt`），仍只用于门控验证，不与 release 基准混比。
  - 文档清理：`NIGHTLY-ACCEPTANCE.md` D18 当前摘要中移除已完成项“CoreCLR bridge 可选导出转发”（已由 Round 34/35 完成并验证），保留“混合 pack 未绑定组件语义、真实场景垂直切片”等真实剩余；同步 `bench-gating` 当前值到 §2/§3。
  - 本轮未改 core/C#/ABI/测试；上一轮 `test-engine.ps1 -Full` 基线保持 **6484 passed / 11 known baseline failed / 605 ignored**（7100 total）。


- **Round 37（2026-12-18，CoreCLR bridge `accepts_subject` 单元测试）**：
  - `ext-coreclr-bridge/src/lib.rs` 新增 `#[cfg(test)] mod tests`，用假 `ManagedPack` 函数指针覆盖 `Bridge::accepts_subject` 聚合逻辑（无需 hostfxr）：
    1. `old_pack_without_optional_accepts_all_as_fallback`：旧 pack `None` → 任意 Hook/hash 返回 1；
    2. `typed_pack_forwards_hook_and_type_hash`：`Some(accept_hook6_hash42)` 正确转发 `(hook, hash)`；全拒绝 0 / 全接受 1；
    3. `multi_pack_acceptance_is_a_union_and_old_pack_accepts_all`：多 pack 任一接受为 1；全部拒绝为 0；含旧 pack 时全接受。
  - `build-and-test.ps1` 的 Native CoreCLR bridge 步骤加入 `cargo test --offline`；实测 3 passed / 0 failed（`test result: ok. 3 passed`），随后 bridge/probe 全通过（`ALL BUILD AND PROBE CHECKS PASSED`，`accepts_subject(FrameEnd,0) -> 1`、`CORECLR PROBES PASSED`、多 pack `ALL PROBES PASSED`）。
  - 本轮未改 core/C#/ABI；`test-engine.ps1 -Full` 基线保持 **6484 passed / 11 known baseline failed / 605 ignored**（7100 total；bridge 3 个 Rust 单测为独立 crate，不计入核心 7100）。


- **Round 38（2026-12-18，交付前跨文档/产物一致性审计）**：
  - 核对当前计数：`artifacts/engine-full-test.log` = **6484 passed / 11 failed / 605 ignored**（7100 total）；`NIGHTLY-ACCEPTANCE.md`、`DEVIATIONS.md` D4/D18/D19/D20、`PROGRESS.md`、`specs/api/README.md`、`specs/oreo-csharp-extension-layer.md`、`specs/hook-callsite-mapping.md` 当前摘要一致；历史 Round 日志保留旧计数并明确为历史记录。
  - 核对当前交付范围：Projectile snapshot 切片（Round 16）+ Convert/Owner/Remove/generation=1 snapshot 覆盖（Round 27/28/30）；`[OreoTypeBinding]` 生成声明 + Techno/Anim/Bullet 6/7/8/9/10/11 引擎类型哈希 + runtime 级 `oreo_ext_accepts_subject` 跳过（NativeAOT 与 CoreCLR bridge，含多 pack 聚合与 old-pack fallback，Round 17/21/22/23/34/37）；SuperWeapon generation + D9 layout 迁移（0x990D_9F3C→0xA070_B1DF，Round 24/25/26）；API schema 同步（Round 31）；基准（Round 29/36）；self-contained 打包（Round 32/35）；D19 资产搜索与 ENV 记录（Round 18–20、Round 33 发布资产检查）。
  - 最终复跑：`build-and-test.ps1` 全绿（8 NativeAOT packs + CoreCLR bridge + 3 bridge unit tests + probes）；`test-engine.ps1 -Full` 全绿（Pack.All 26、Scripts 9、type-binding 1、runtime-skip 1；全量 **6484 passed / 11 known baseline failed / 605 ignored**，7100 total；`artifacts/engine-full-test.log` 更新）。
  - 仍阻塞/未改项（记录在案）：D3/D4 真实零售/11 基线 ENV；D19 client 专有资产 ENV（上游公开分支/Releases 已穷尽）；D20 产品确认（保持实现侧契约、待确认）；D18 混合 pack 未类型绑定组件按语义全接受（设计如此，不是待修 bug）。






- **Round 39（2026-12-18，基准统一为 release + README 基准说明）**：
  - 确认此前只有 `bench-gating.ps1` 使用 `cargo test` 默认 debug test profile（`bench-backends`、`bench-scripts` 均为 release）；将 `bench-gating.ps1` 改为 `cargo test --release -p vera20k-core --lib -- ... gating_perf_probe`，并注释/输出标明 release test profile（仅 D15 门控语义验证）。
  - release 复测（48 MTNK × 12 tick，2 轮取 min）：`none 2.28ms` / `frame-only 1.24ms` / `techno-update 1.47ms`；门控布尔值仍为 `binds_techno_update` 仅 techno-update true、frame-only `serial_hooks=false`。单轮仅约 1–2ms，不作性能排序；历史 debug 数据仅作历史。
  - README 新增「基准结果与范围说明」：`bench-backends` 采用 2026-12-17 长跑记录（NativeAOT 17.85ms 那次），`bench-scripts`/`bench-gating` 为 2026-12-18 刷新值；保留环境/小样本/不可跨 workload 比较/不可外推游戏性能/无统计显著性等范围限制；移除“先叠甲”口语化措辞。
  - 同步 `NIGHTLY-ACCEPTANCE.md`、`PROGRESS.md`、`specs/oreo-csharp-extension-layer.md`、`specs/hook-callsite-mapping.md` 当前 gating 数字与说明；本轮未改 core/C#/ABI/测试，核心测试基线保持 **6484 passed / 11 known baseline failed / 605 ignored**（7100 total）。

- **Round 40（2026-12-18，`bench-backends` 构建口径核查与 release bridge 修正）**：
  - 核查发现 `bench-backends.ps1` 的 bench-runner、NativeAOT/Rust-native pack、CoreCLR pack、Rust wasm 均为 release，但 **CoreCLR bridge 之前由 `cargo build --offline` 以 debug 构建**（`build-and-test.ps1` 同样复制 debug bridge），导致此前 CoreCLR 行混入 debug bridge 开销；Lua/TypeScript wasm 模块为本地预构建产物，脚本不重建，编译参数未记录。
  - 将 `build-and-test.ps1` 与 `bench-backends.ps1` 的 bridge 构建统一改为 `cargo build --release --offline`，使用 `target\release\oreo_coreclr_bridge.dll`；`build-and-test.ps1` 重跑全绿（`ALL BUILD AND PROBE CHECKS PASSED`，bridge 3 单测 passed，CoreCLR/多 pack 探针通过）。
  - 以 release bridge 重跑 `bench-backends.ps1 -Ticks 300 -Warmup 20 -Rounds 5`（2026-12-18 长跑，NativeAOT 17.47ms 那次）：NativeAOT **17.47ms/58.2µs**、Rust-native **18.15ms/60.5µs**、CoreCLR **19.83ms/66.1µs**、TS wasm 38.80ms/129.3µs、Rust wasm 40.56ms/135.2µs、Lua 80.63ms/268.8µs。CoreCLR 从 debug-bridge 的 21.49/22.79ms 降到约 19.8ms（仍比 NativeAOT 慢约 13–15%）；Rust-native/NativeAOT 多次复跑约 1ms 级波动/顺序互换（另一次为 17.65/17.22ms），不据此宣称稳定排序。
  - README「基准结果与范围说明」与 NIGHTLY §3.1 更新为本次 release 长跑表，并明确：runner/packs/Rust 模块与 CoreCLR bridge 为 release；Lua/TS wasm 为预构建、脚本不重建；旧 debug bridge 数据不再作为当前数据。

- **2026-12-18 用户决策（D17 CLOSED）**：
  - 用户确认项目名即 **Oreo**。`OreoExtension`、`OreoTypeBinding`、`OreoScript`、`ScriptManager`、`OreoExtAcceptsSubject` 等现有 `Oreo*` 命名作为正式公共 API/生成标识保留，不启动整体改名或迁移；此前“公共名称不要叫 OreoExtension、另取项目名”的方向撤销。D17 状态改为 `CLOSED`，不再冻结 Oreo 前缀公共 API。



- **Round 41（2026-12-18，显式 `[OreoGlobal]` 类型范围契约）**：
  - 用户确认采用显式 `global` 语义（`[OreoGlobal(OreoAbi.HookTechnoUpdate)]`）。新增 SDK `OreoGlobalAttribute(params uint[] hooks)`：带 Hook 参数=显式处理该 Hook 的全部 subject 类型，无参=所有 Hook/全部类型。
  - 生成器重构 `ComponentScope` 解析（HookBinding ∪ Global ∪ TypeBinding）：`IsHookBound`/capability mask 来自显式声明；生成 `AcceptsSubjectType` 对 `OreoGlobal` Hook 返回 true、对 `OreoTypeBinding` 返回哈希匹配；对 subject hooks 6..=11 已绑定但既无 Global 也无 TypeBinding 的组件报 **OREO001** 错误（不再隐式全接受）。无声明组件会因全 Hook 订阅在 6..=11 触发 OREO001（样例均已显式迁移）。
  - `OreoExtAcceptsSubject` 仅按显式声明生成：6..=11 上任何显式 Global → 1；否则按显式类型哈希并集匹配；无显式接受 → 0；其余 Hook 返回 1（引擎不查询）。`OreoGlobal` 无参时 runtime 对所有 subject Hook 接受全部。ABI/descriptor 尺寸未变。
  - 样例迁移：`ScriptDemoComponent`、`FireProbeComponent`、`SuperWeaponProbeComponent`、`ZConvert/ZOwner/ZRemoveProbe`、`SafeDispatchProbe`、`TechnoOnlyComponent`、`ProjectileComponent`（Bullet 10/11）、`ShieldComponent` 与 ActionProbe 四个无绑定组件补齐 `OreoGlobal`；`TypeBindingProbeComponent`/`TypeOnlyProbeComponent` 保持 GRIZ 类型绑定。
  - 验证：临时加入无 scope 组件构建 `TypeOnlyDemo` 得到 `error OREO001: Component 'BadScopeComponent' binds subject hook 6 without [OreoGlobal] or [OreoTypeBinding]...`，已删除临时文件并恢复构建；`build-and-test.ps1` → `ALL BUILD AND PROBE CHECKS PASSED`（8 NativeAOT packs、CoreCLR host/bridge、3 bridge 单测、probes 全通过）；`test-engine.ps1 -Full` → `ENGINE REGRESSION CHECKS PASSED`（Pack.All 26、Scripts 9、type-binding 1、runtime-skip 1；全量 **6484 passed / 11 known baseline failed / 605 ignored**，7100 total；`artifacts/engine-full-test.log` 更新）。



- **Round 42（2026-12-18，D20 1C deferred-command 真值读取契约）**：
  - 用户确认 D20 采用 1C：**读永远读权威真值 + 写全部延迟提交 + 无 overlay + 固定安全点**；1A（staged 算术近似）和 1B（同回调精确读回）均否决。连续写→读→再写按明确阶段拆分；第一版默认下一 Hook/下一 tick，不新增同步 post-commit Hook/ABI。
  - `Oreo/src/sim/ext_native.rs`：`SafeFrame` 只保留 FIFO `queue`；移除 `staged_props`、`staged_credits`、`SAFE_PROTO_TOKEN`、`safe_next_token`、`safe_staged_prop`、`safe_stage_prop`、`safe_staged_credits`、`safe_stage_credits`；`host_get` 始终读只读世界真值。`safe_handle_action`/`safe_enqueue_heal` 的写 Action 返回 accepted receipt `1`（`Log` 仍立即返回 value）；`CreateObject`/`Modify` 仅返回 accepted receipt `1`，不再返回 provisional token；`safe_handle_set`/`safe_enqueue_modify` 不再写 staged overlay；`drain_safe_commands` 仍用引擎真实规则 FIFO 应用，嵌套 Hook 独立 SafeFrame。
  - 测试/样例迁移：`staged_readback_contract_v0` → `deferred_commit_contract_v0`（同回调读旧真值、写回执=1、drain 后生效）；`safe_dispatch_phase1_heal_and_staged_health` → `safe_dispatch_nested_deferred_commit`（外层 Heal 250→257 后 Remove 触发嵌套 ObjectDestroyed，嵌套读真值 257、同回调仍 257、回执通过后支付 7；`test-engine.ps1` 已同步）；`SafeDispatchProbeComponent`、`ActionProbeDemo` 四个 probe（`ZActionProbe` 同回调 Health 不变、`ConvertProbe` 下一 tick 验证、`UtilityProbe`/`ReentrancyProbe` 回执语义）已迁移；ActionProbe 测试跑 3 tick（tick1 批量入队/drain，tick2 排队 Convert，tick3 验证）。
  - 文档/SDK：`specs/api/README.md` D20 改为 1C；`specs/api/oreo-ext-api-v0.json` notes 增加 1C；`Oreo.Extensions.Sdk.Component.cs` XML 注释同步（Get 权威、TryAction/TrySetProperty/TryModify 仅 accepted receipt）。
  - 验证：`build-and-test.ps1` → `ALL BUILD AND PROBE CHECKS PASSED`（8 NativeAOT packs、Rust ABI/loader、CoreCLR host、release bridge 3 单测、probes 全通过）；`test-engine.ps1 -Full` → `ENGINE REGRESSION CHECKS PASSED`（Pack.All 26、Scripts 9、ActionProbe、safe-dispatch nested 1C、type-binding、runtime-skip 等全通过；全量 **6484 passed / 11 known baseline failed / 605 ignored**，7100 total；`artifacts/engine-full-test.log` 更新）。

## 用户确认记录（2026-12-18 晚，执行前）

- **D19 / 上游源码资产**：用户确认**先不提供**完整源码/嵌入资产，等上游提供再说；不再做逆向提取作为正式来源，也不继续盲搜。`I:\Oreo-CnCNet-V2-Fix2-Full-Win64` 仅作为 D3/D4 真实运行环境与外部参考资产；D19 的 client 源码编译与 Hook 2/3 保持挂起，等待上游完整资产。详见 `specs/d19-embedded-assets-investigation.md`。
- **D3/D4 真实环境**：用户允许使用 `I:\Oreo-CnCNet-V2-Fix2-Full-Win64` 做真实运行/测试；现成 `Game/Oreo.exe` 不含扩展层加载器，扩展层真机 E2E 待 extension-enabled Oreo.exe 或上游源码补齐后重编；基础游戏/真实运行环境验证可先行。
- **11 个已知基线失败**：用户确认**先搁置**，不作为扩展层验收阻塞；全量报告仍如实记录 6484/11/605，且不允许新增失败。
- **D10 平台**：用户确认**先跑 Windows x64**；Linux/macOS 暂不纳入当前验收范围。
- **D11 多 pack**：用户确认应当**按加载顺序依次生效，而不是排他**。写/通知类 Hook 由 1C 的 FIFO 命令队列保证；决策/结果类 Hook 从“后处理者基于原始输入覆盖”改为顺序链式（后处理者基于当前累计结果继续处理，不处理不覆盖前值、不排他仲裁）。实现与测试在本轮 Round 43 由 d11 工作流落地。
- **D1/D12 与 D6**：用户接受先做 UI Phase A headless bridge/可验证切片；真实 `[VeraUI]`/GPU/输入（Phase B）与完整 app 自动拉起 E2E 等有 extension-enabled Oreo.exe/上游源码后再做；D6 先在现有 host/manifest/Mods 自动发现基础上核对与补齐可验证部分。
- **CI**：用户确认暂时不用 GitHub Actions/CI。
- （此前已确认：D17 项目名 Oreo；D20 采用 1C deferred-command 契约；显式 `[OreoGlobal]`/`OREO001`；Lua/TS wasm 模块放仓库外；`Oreo.Extensions.Sharp` 设为 public。）


- **Round 43（2026-12-18/19，swarm 收口）**：
  - **D11（CLOSED）**：多 pack 按加载顺序依次生效（不排他）。生成器为 Hook 16/17/22/23 增加链式 result 种子化（16/17 累计 Damage/Handled；22 Flags/velocity/position/Data0/Data1；23 Kind/PointCount/Speed/Param0/Param1/48 点槽），未处理/Handled=false 保持前值；包内组件按 FQN ordinal 固定顺序；新增 `Pack.ChainA/B`、`Pack.CoreClr.ChainA/B`、`manifest.coreclr.chain.json`、ext_probe chain 校验、`multi_pack_sequential_chain_native`/`_coreclr_bridge`（覆盖四类结果 Hook + 通知写 FIFO：Health 250→Set150→+11 credits→Set180→Heal+5=185）；旧预编译 pack 需新生成器重编。
  - **D20 1C 加固**：发现并修复 Remove 同 subject 在 `OnTechnoRemove`/`OnObjectDestroyed` 中重入导致无限递归（`uninit_with_context` 全程 RAII `UninitInProgressGuard`；enqueue/drain 对 in-progress 或 pending-delete 返回 9/跳过并 log warn）；决策 Hook 16/17 回调内 Host 写只读拒绝（新 thread-local guard，Set/非 Log Action/Modify 返回 8，Get/Log/call.Damage/Handled 正常），避免伤害管线外层旧 previous 覆盖/吞写；`drain Remove` 二次 pending 检查防同帧重复触发 hooks。新增 `RemoveGuardProbeComponent` + `DecisionReadonlyProbeComponent`（Pack.TechnoOnly）与 Rust 断言：role 4101/4103/4104+peer credits 精确 331/332/1661；真实 Damage(1006) 管线 Health 253/261；`deferred_commit_contract_v0` 增加 pending 帧 host_get 真值断言。回执/浅校验边界、Modify handle/AddMoney 余额不可观测、22/23 未只读等写入 `specs/api/README.md`、`oreo-ext-api-v0.json` 与 SDK XML。
  - **D1/D12 Phase A（headless）**：新增 VUI1 帧协议（Submit/Events/Paint，20B 头，对齐 Oreo `client_node_*`/`ClientEventRecord`/`Gui`/`HudPaint` 语义但非最终 ABI）、SDK `UiBridge`/`UiBridgeProtocol`/`UiBridgeCodec`、独立 `extensions/samples/UiHeadless` 参考 host（布局/裁剪/绘制序/指针/Tab/Enter/禁用/隐藏/主题/软件 PPM）与 90 项自检（33 畸形帧拒绝、12 非法提交拒绝、golden SHA-256、确定性、旧原型 PPM 逐字节一致）；`build-and-test.ps1` 已接入 `=== UI Phase A headless bridge ===`。真实 `[VeraUI]`/GPU/输入 Phase B 与 D6 完整 app E2E 待 extension-enabled Oreo.exe/上游源码。
  - **D6 加固**：`ext-native/src/lib.rs` 与 Oreo `ext_native.rs` LoadedRuntime::load 在解引用前校验 describe() 非 NULL/descriptor 字段（坏 runtime 返回 Err、fail-open 跳过）；`ext-coreclr-bridge/src/lib.rs` 的 `oreo_ext_describe` 失败返回稳定非空 ABI-0 sentinel + additive `oreo_ext_last_error()`；manifest 新增 CoreCLR `hashes`（bridge+全部 packs 全覆盖，缺项/多余/错配拒绝；legacy 单一 sha256 对 CoreCLR 拒绝；NativeAOT 保持 sha256）；`ext_probe` loader 失败不 panic、坏 manifest 跳过继续；新增 `ext-native/tests/loader_fixtures.rs` 4 个 fake cdylib 测试；ext-native 7 lib+6 bin+4 fixture tests、bridge 9 tests、ext_probe e2e 正向/负向通过。Oreo 补丁已应用并编入最终回归。
  - **D3/D4/D19 环境验证**：Full-Win64 1469 条 SHA256 校验 1467 一致、2 条为前次运行回写可写配置；历史 2026-12-14 实跑日志证明同构建真实启动+联机 2 人对局成功（won/exit_code 10/4480 frames/89.779s）；本轮 CUA 应用审批超时未重启 GUI，不用 shell 绕过；stock Oreo.exe 无扩展加载器（扩展 E2E 待可加载构建/上游资产）；D19 按用户决定等上游，不做逆向提取；D4 11 已知基线用户搁置。归档：`docs/acceptance-history/full-win64-runtime-validation-2026-12-18.md`。
  - **独立审计**：`docs/acceptance-history/audit-1c-2026-12-18.md` 记录 1C/D11/D7/D8 静态审计；已修复其中的 Remove 递归/重复、决策 Hook 写世界两项高影响行为；其余浅校验/可观测性/部分 19 Action 后置断言/D7/D8 精确化/旧预编译 pack 兼容等作为后续记录项，未宣称完成。
  - **最终验证（Round 43）**：`build-and-test.ps1`（Windows PowerShell 5.1）→ `ALL BUILD AND PROBE CHECKS PASSED`，含 10 个 NativeAOT packs、CoreCLR host/bridge/多 pack、D11 chain、D6 ext-native 4 fixtures + bridge 9 tests、UI Phase A headless 90 passed 0 failed（`artifacts/final-build-and-test.log`）；`test-engine.ps1 -Full` → `ENGINE REGRESSION CHECKS PASSED`：Pack.All 29 passed；ActionProbe/安全/决策/type-binding/runtime-skip/Scripts/Mods/chain 等全部通过；全量 **6487 passed / 11 failed / 605 ignored = 7103 total**（`artifacts/final-test-engine.log`、`artifacts/engine-full-test.log`）。已知 11 失败均非扩展层/非新增。

- **Round 44（2026-12-18/19，D8/D7/QA 迭代）**：
  - **D8**：Launch payload append-only 48→80 字节（data0/data1=wasm data[16]、flags bit0 ABSOLUTE_ORIGIN、origin_x/y/z 绝对 lepton）；SDK Abi/生成器/ext_probe 同步；生成器 + Rust 双层结果校验（point_count clamp、kind/点数形状、短/空/null Points 拒绝且不写回、非法 kind/Spiral param1<=0/raw0/负警告拒绝、speed<=0 合法 fallback）；真实 FireWeapon bullet 链式飞行 3 帧精确位置验证；Hook22 elapsed 仍绝对帧、subject/引用/per-type 过滤等剩余缺口文档化。**M1**：16/17/22/23 `handledEver` latch 修复同包后组件清 Handled 吞前序决定，ChainBeta/Gamma 探针与 native/CoreCLR/ext_probe 覆盖。
  - **D7**：`ObjectCreated` 在 TechnoPut drain 后对 pending-delete/dead 不再触发（消除 Destroyed-before-Created）；Hook20/21 frame 统一为 1-based pending tick（`tick+1`），committed 帧与 FrameEnd 一致、非提交 terminal 帧无 FrameEnd；FrameEnd 派发集中到 `finish_master_frame` 修复 resume 路径漏发；Hook18 提取 notice + tests（仍 admitted-fire 入口、Cell/no-target→0、weapon_index module_slot、BunkerAir=1）；Hook20 实际时序/边界文档修正；新增 9 个 Rust 测试（6 hook + 3 frame）与既有 command/fire 回归通过；未改 target 裸 u64 编码。
  - **QA 审计（只读，0 Critical/3 Major/6 Minor/3 Nit）**：Major M1（已修）、M2（bridge last_error 可替换/清空 + loader 仅无效 descriptor 用 last_error + fixtures 清理/hash 路径别名，已修）、M3（drain pending-delete 实体闸门，已修 + 新默认测试）；Minor UI m4/m5/m6 已修（Sync 事务回滚、Detach/可达性/ghost Remove、renderer Int64，自检 116）；文档 m3 已修（README 基线、DEVIATIONS 历史节 banner/标题、PROGRESS 标题、错误“全部决策只读”措辞收窄为 16/17）；未修项：旧预编译 pack 链式/latch 兼容、D8 剩余字段/elapsed/引用编码、HudPaint/真实 UI、D6 完整 app E2E、浅校验/可观测性/部分 Action 后置断言（记录在 API README/审计报告）。
  - **最终验证（Round 44）**：`build-and-test.ps1`（Windows PowerShell 5.1）→ `ALL BUILD AND PROBE CHECKS PASSED`：10 个 NativeAOT packs、bridge 11 tests、ext-native 7 lib+7 bin+6 fixtures、D11 M1 + D8 payload/result 校验、UI Phase A **116 passed / 0 failed**（`artifacts/round44-build-and-test.log`）；`test-engine.ps1 -Full` → `ENGINE REGRESSION CHECKS PASSED`：Pack.All **34 passed**，ActionProbe、safe-dispatch nested 1C、decision hooks、D11 native/CoreCLR chain（含真实 bullet 飞行）、type-binding、runtime-skip、Scripts 9、Mods 等全部通过；全量 **6501 passed / 11 failed / 605 ignored = 7117 total**（`artifacts/round44-test-engine.log`、`artifacts/engine-full-test.log`）；11 个失败仍为已知基线、无新增。

- **Round 45（2026-12-19，Action 校验/可观测性 + QA 修复）**：
  - **Action 入队前校验（只读）**：`safe_handle_action` 前移可读校验：Damage 负值/死/limbo/0血/缺 warhead0；Kill 死/limbo/缺 C4Warhead；FireWeapon slot 0/1、alive/非limbo、有 attack target；AttachAnim 合法 AnimType+object_alive；SpawnAnim 合法 AnimType+Cell；DetonateWarhead 非负 i32/失 warhead0/可解析地形；LaunchSuperWeapon house/order/type/base center/retained instance/普通 ready 门；SetVar stock 0..150 或 declared global（scoped/unknown 拒绝，ext_modules `host_set_var_precheck`）；Convert 可转换类别/目标类别一致/类型存在/源类型存在。其余 drain 结算/校验仍保留并文档化。
  - **可观测性**：新增 append-only `OreoProperty.Money = 82`（house reference 只读 credits）；`Abi.cs`/schema JSON/`host_get` 同步；同回调不 overlay 排队 AddMoney，drain 后后续回调可读；`deferred` 与新增 Rust 测试覆盖；Modify handle 仍不返回不可查，文档明确；`CreateObject` 真实 id 仍通过后续 ObjectCreated/世界观察。
  - **QA Round45 修复**：M1 M3 pending-delete gate 误伤 SetVar：`action_targets_entity_slot(action) = action != 1024`，新增 `pending_delete_gate_does_not_block_set_var_with_overlapping_id`（实体 id=1 Remove + SetVar(1,42) 写入成功）；M2 生成器 Launch 同包 `accumulatedPoints` 保留 Points=null（ChainBeta Source160/161、ChainGamma、ext_probe、build-and-test 断言）；m1 Oreo loader 同步 `same_coreclr_artifact`；m2 bridge last_error `retired` 去重/有界复用（qa-agent task-14，bridge 13 tests）；m4 D7 文案修正（Hook20/21 为 1-based pending tick，非提交 terminal 帧无 FrameEnd）；n1 drain 缩进整理；n2 DEVIATIONS 头更新。未做 m3 非零 module data 真实飞行测试（保留为后续）。
  - **最终验证（Round 45）**：`build-and-test.ps1`（Windows PowerShell 5.1）→ `ALL BUILD AND PROBE CHECKS PASSED`（0 C# warning/error；bridge **13 tests**；ext-native 7 lib+7 bin+6 fixtures；D11 M1/M2 latch + D8 payload/result；UI Phase A **116 passed/0 failed**；`artifacts/round45-build-and-test.log`）；`test-engine.ps1 -Full` → `ENGINE REGRESSION CHECKS PASSED`：Pack.All **36 passed**，ActionProbe、safe-dispatch、decision、D11 native/CoreCLR chain、type-binding、runtime-skip、Scripts 9、Mods 等全过；全量 **6503 passed / 11 failed / 605 ignored = 7119 total**（`artifacts/round45-test-engine.log`、`artifacts/engine-full-test.log`）；11 失败仍为已知基线、无新增。
  - **剩余**：19 Action 中仍有部分无独立后置状态断言；Modify handle 不可查询/AddMoney 需 Get Money；部分 drain 深度校验仍在；D8 剩余（elapsed 绝对帧、引用/per-type、旧 pack）；D7 更深时序；D6 完整 app E2E/shutdown；D19 等上游；D3/D4 环境/基线搁置；CI 暂不启。

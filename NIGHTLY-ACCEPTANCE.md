# Oreo C# 扩展层 — 当前验收状态

更新时间：2026-12-19（Round 47：确定性随机 Option A、DP Scripts= Techno MVP、独立 QA Round46 修复；历史正文保留）
工作区：`I:\vera`
结构化偏差唯一账本：[DEVIATIONS.md](<I:/vera/DEVIATIONS.md>)（验收结论只引用其中 `OPEN` / `PARTIAL` / `ENV` 条目）
历史归档：Round 15 及以前版本移至 `docs/acceptance-history/NIGHTLY-ACCEPTANCE.round15.md` / `.round13.md` / `.round12.md`（更早：`.pre-round12.md`）；详细偏差维护日志移至 `docs/acceptance-history/DEVIATIONS-history-round11.md`（Round 12–16 摘要保留在 `DEVIATIONS.md` 末尾）。本文件只描述**当前状态**，避免旧轮次数字误导。





## Round 47 当前状态（优先阅读；Round 46 及更早正文保留为历史）

- **确定性随机（Option A，推荐并已落地）**：Host API 追加只读 `ScenarioSeed(ctx, out u64)`（返回权威 `ScenarioSession::seed()`；Host 结构 80→96B，Oreo/ext-native/bridge/Abi.cs 同步）；SDK 新增 `OreoRandom`（SplitMix64：`NextUInt64`/`NextUInt32`/`NextInt`/`NextBool`/`NextDouble`，`DeriveSeed(scenarioSeed, streamId, stableHandle)` 域/句柄分离）、`context.ScenarioSeed`/`CreateRandom(streamId, handle)`；`[SaveField] OreoRandom` 由生成器写/读 `.State`，OEX1 状态/哈希/快照/回放自动持久化；旧 `context.Random` `[Obsolete]` 帧取模占位，raw `host_random` 仅兼容；不触碰原生 `scenario_rng`。
- **DP `Scripts=` 对象脚本（Techno MVP）**：引擎 `RuleSet` 按对象类型保存 INI `Scripts=`（独立于 AI `[ScriptTypes]`）；Host API 追加 `TypeScripts(ctx, typeNameHash, outBuf, outCap)`；SDK `Techno.TypeNameHash`/`TryGetTypeScripts`；`[OreoScript("Name")]` + 生成器无反射 `OreoScriptRegistry`（OREO002 缺属性/OREO003 重名错误）；`ScriptManager.SyncFromRules` 多脚本/跨类型复用/转换重算/移除/读取；`ReadState` 用生成注册表恢复 attached 并保留 type-mounted 归属；`BindType`/`BindScript`/`[OreoTypeBinding]` 降为兼容/低层 Hook 过滤。已知边界：Techno 等对象类型；Anim/Bullet 目录、全自动常驻脚本宿主、依赖排序后续；句柄内仍按 script-id ordinal 顺序。
- **Round47Demo/Pack**：`Round47Demo`（`DeterministicRandomProbeComponent` + `ScriptBindingProbeComponent`/Alpha/Beta/Gamma）→ NativeAOT `Pack.Round47` 与 CoreCLR `Pack.CoreClr.Round47` + `manifest.coreclr.round47.json`；tests `round47_rng_and_scripts_native`/`_coreclr`：Rust 独立 SplitMix64 镜像、域/句柄分离、多脚本/fault/转换/移除、snapshot save/load/replay credits+state bytes 全一致；两后端通过。
- **独立 QA Round46 修复**：报告归档 `docs/acceptance-history/qa-round47-typed-facade-2026-12-19.md`；修复 `Techno.Owner` 接受 default/foreign House（现 ArgumentException）、`Modify` source provenance、`CreateObject` default House 异常类型、`MissionType.None` 拒绝、`HealthPercent` 改 long 防溢出、`Ammo` 非对称/clamp 文档、typed probe 同回调/真实 Ammo clamp/invalid 校验/created tank owner+type+cell 断言、raw TryAction 旧文档同步。
- **最终验证（Round 47）**：`build-and-test.ps1` → `ALL BUILD AND PROBE CHECKS PASSED`（0 C# warning/error；bridge 13、ext-native 7 lib+7 bin+6 fixtures、D11/D8、UI 116/0；`artifacts/round47-build-and-test.log`）；`test-engine.ps1 -Full` → `ENGINE REGRESSION CHECKS PASSED`：Pack.All 37 passed，typed facade ok，Round47 native/CoreCLR ok，其余全部通过；全量 **6506 passed / 11 WAIVED known baseline failed / 605 ignored = 7122 total**（`artifacts/round47-test-engine.log`、`artifacts/engine-full-test.log`）；无新增失败。
- **仍待后续**：typed-action matrix 全量专项断言（Damage/Kill/FireWeapon/ConvertTo/Anim/LaunchSW/Teleport landing/AllowType effect）；文档大归档（DEVIATIONS/NIGHTLY 多轮块收敛）；真实 extension-enabled Oreo.exe / D19 上游资产仍阻塞 D1 Phase B、D6 E2E、D3 扩展层真实对局；D8/D7 余项按真实迁移精化；CI 未启/D10 Windows only/D19 等上游不变。
## Round 46 当前状态（优先阅读；Round 45 及更早正文保留为历史）

- **强类型 C# SDK 门面（TypedApi.cs）**：`context.Techno(subject)` 返回 `Techno`；状态用属性（`Health`/`HealthPercent`/`Owner`/`Mission`/`Rank`/`Ammo`/`Cell`/`Strength`/`X/Y/Z`/`Cloaked`/`TargetReference`/`TypeReference`），动作用动词（`Heal`/`Damage`/`Kill`/`Remove`/`Teleport(MapCell)`/`FireWeapon`/`ConvertTo(ObjectType)`/`PlayAnimation`/`AttachAnimation`/`Modify(ModifierStat,ModifierOp,...)`）；`House` 提供 `Index`/`Credits`（Money 82 只读）/`AddMoney`/`LaunchSuperWeapon`/`AllowType`；`MapCell.At(x,y)`、`ObjectType.FromIndex`、`AnimType.FromIndex`、`MissionType`、`VeterancyRank`（读 0/100/200，写映射 0/1/2）、`ModifierStat`/`ModifierOp`；`context.Houses[n]`、`context.Variables[id]=value`、`context.CreateObject`、`context.DetonateWarhead`。属性 getter 始终读权威真值，setter/动词只入队（1C）；非法参数抛 `ArgumentOutOfRangeException`/`ArgumentException`，host 拒绝抛 `InvalidOperationException`（含嵌套 Remove status 9）。原始 `TryGetProperty/TrySetProperty/TryAction/TryModify` 保留并 `[EditorBrowsable(Never)]`。
- **迁移/测试**：`SafeDispatchProbeComponent`、`ReentrancyProbeComponent` 已迁移到强类型 API；新增 `TypedApiProbeComponent` + `typed_csharp_facade_roundtrip` 真实多 tick 测试（属性写入/延迟读、Credits+77、Variables、CreateObject、typed Remove；Pack.All 组 single-thread 稳定化）。原始 ABI/探针未删除。
- **最终验证（Round 46）**：`build-and-test.ps1` → `ALL BUILD AND PROBE CHECKS PASSED`（0 C# warning/error；bridge 13、ext-native 7+7+6、D11/D8、UI 116/0；`artifacts/round46-build-and-test.log`）；`test-engine.ps1 -Full` → `ENGINE REGRESSION CHECKS PASSED`：Pack.All **37 passed**，typed test ok，ActionProbe/Scripts 9/D11 chain/D7/D8/Mods/type-binding/runtime-skip 全部通过；全量 **6504 passed / 11 failed / 605 ignored = 7120 total**（`artifacts/round46-test-engine.log`、`artifacts/engine-full-test.log`）；11 失败仍为已知上游基线、无新增。
- **剩余**：19 Action 后置状态断言仅部分；Modify handle 不可查；部分 drain 深度校验；D8 elapsed/引用/per-type/旧 pack；D7 更深 native 时序；D6 完整 app E2E/shutdown；D19 等上游；D3/D4 环境/基线搁置；CI 暂不启。
## Round 45 当前状态（优先阅读；Round 44 及更早正文保留为历史）

- **Action 校验前移**：`safe_handle_action` 对 Damage/Kill/FireWeapon/AttachAnim/SpawnAnim/DetonateWarhead/LaunchSuperWeapon/SetVar/Convert 做只读入队前检查（具体条件见 `specs/api/README.md`）；非法调用在 receipt 1 之前返回非 0、不入队；其余结算/深度校验仍在 drain 并记录日志。
- **Money(82) 可观测性**：新增 append-only `OreoProperty.Money=82`（SDK Abi / schema / host_get / docs 同步）；subject 为 house reference；回调内始终权威预提交余额，排队 AddMoney 只在 drain 后可见；Rust 测试覆盖 before/pending/after 与 house-reference 路径。
- **QA Round45 M1/M2/M3 修复**：M1 M3 gate 排除 SetVar(1024)，实体 id=1 Remove + SetVar(1,42) 仍写入；M2 生成器 Launch 同包 `accumulatedPoints` 保留 C1 点数组（C2 `Points=null`，Source160/161；ChainB/CoreCLR/ext_probe 断言）；m1 Oreo loader 同步 hash 别名比较；m2 CoreCLR bridge `retired` last_error 去重/有界复用（同错/AB 交替不增长、已返回指针稳定；bridge **13 tests**）；m4 D7 文案修正；n1 缩进整理；n2 文档头更新。
- **最终验证（Round 45）**：`build-and-test.ps1` → `ALL BUILD AND PROBE CHECKS PASSED`（0 C# warning/error；bridge 13、ext-native 7 lib+7 bin+6 fixtures、D11 M1/M2 latch + D8、UI 116/0）；`test-engine.ps1 -Full` → `ENGINE REGRESSION CHECKS PASSED`，Pack.All **36 passed**，全量 **6503 passed / 11 failed / 605 ignored = 7119 total**（`artifacts/round45-build-and-test.log`、`artifacts/round45-test-engine.log`、`artifacts/engine-full-test.log`）；11 失败仍为已知上游基线、无新增。
- **仍保留的缺口**：19 Action 后置状态断言仅部分；Modify handle 不返回/不可查；部分 drain 深度校验；D8 elapsed/引用/per-type/旧 pack；D7 更深 native 时序；D6 完整 app E2E/shutdown；D19 等上游；D3/D4 环境/基线搁置；CI 暂不启。QA 归档：`docs/acceptance-history/qa-round45-2026-12-19.md`、`qa-round45-fixes-2026-12-19.md`。
## Round 44 当前状态（优先阅读；Round 43 及更早正文保留为历史）

- **D8（PARTIAL）**：Hook23 Launch payload 48→80 字节 append-only：data0/data1（wasm data[16] LE，来源 projectile module data 表，无 entry=真实0）、flags（bit0 ABSOLUTE_ORIGIN=1）、origin_x/y/z（admit_bullet 时 bullet position，绝对 lepton）；SDK/generator/ext_probe 同步；生成器 + Rust 双层校验（point_count clamp 后写 header、kind/点数形状、短/空/null Points 拒绝且不写 result、非法 kind/Spiral param1<=0/raw0/负警告拒绝、speed<=0 合法 fallback）；真实 FireWeapon bullet 链式 3 帧位置验证；剩余：elapsed 仍绝对 binary frame、subject/引用/per-type 过滤、cell u16 截断、旧预编译 pack 不具 tail/latch。
- **D11（CLOSED）**：Round 44 QA M1 修复：生成器 16/17/22/23 `handledEver` latch——同包 C1 已处理→C2 清 `Handled=false` 不再吞掉决定；ChainBeta/Gamma 探针与 native/CoreCLR/ext_probe 覆盖；旧预编译 pack 需重新生成。
- **D7（PARTIAL）**：ObjectCreated 在 TechnoPut drain 后仅对仍存活且非 pending-delete 的 subject 触发（消除 Destroyed-before-Created）；Hook20/21 frame 统一为 1-based pending tick（`tick+1`）：committed 帧与 FrameEnd 一致，非提交 terminal 帧仍执行 Logic hooks 但无 FrameEnd；FrameEnd 派发集中 `finish_master_frame` 修复 resume 路径漏发；Hook18 notice/tests（仍 admitted-fire 入口、Cell/no-target→0、weapon_index=module_slot、BunkerAir=1）；Hook20 实际在 run_logic_suffix first_step==0、SessionCommands 之前；新增 9 个 Rust 测试（6 hook+3 frame）。仍非 DP Triggers head/Hook5 清理后时序等，见 DEVIATIONS D7。
- **D20（CLOSED）**：Round 44 M3：drain 中 Action/Set/Modify 对 pending-delete 的实体目标跳过并 warn（house/cell/var 目标不受影响，AddMoney 仍生效）；16/17 决策只读、Remove 递归/重复防护保持；22/23 写世界未只读、浅校验/可观测性/部分 Action 后置断言仍为文档化缺口。
- **D6（PARTIAL）**：Round 44 QA M2 修复：bridge last_error 可替换/成功清空（旧指针驻留有效），loader 仅在 NULL/无效 descriptor 时采用 last_error 作根因，健康 descriptor 不受陈旧错误拒绝；fixtures 临时目录 Drop 清理、`RUSTC` 支持、hash 路径 Windows 别名规范化；测试 ext-native 7 lib+7 bin+6 fixtures、bridge 11 tests。完整 app E2E/shutdown 仍待 extension-enabled Oreo.exe。
- **UI Phase A（D1 OPEN/D12 PARTIAL）**：Round 44 QA 修复 Sync 事务回滚不消耗 frame/serial、节点可达性校验 + `Detach(UiNode)` + ghost Remove 先于 Create/同名复用、renderer Int64 安全裁剪；自检 **116 passed / 0 failed**，11 项既有 golden 不变；真实 `[VeraUI]`/GPU/输入 Phase B 仍待可加载扩展的 Oreo 构建。
- **最终验证（Round 44）**：`build-and-test.ps1` → `ALL BUILD AND PROBE CHECKS PASSED`（bridge 11 tests、ext-native 7+7+6、D11 M1 + D8 payload/result 校验、UI 116/0）；`test-engine.ps1 -Full` → `ENGINE REGRESSION CHECKS PASSED`，Pack.All **34 passed**，全量 **6501 passed / 11 failed / 605 ignored = 7117 total**（`artifacts/round44-test-engine.log`、`artifacts/engine-full-test.log`）；11 失败仍为已知上游基线。审计/修复报告归档：`docs/acceptance-history/qa-round44-2026-12-18.md`、`qa-round44-fixes-2026-12-18.md`。
## Round 43 当前状态（优先阅读；以下 Round 12–42 正文保留为历史记录）

- **D20**：CLOSED（用户确认 1C：读权威真值、无 overlay、写只排队返回 accepted receipt、固定安全点 FIFO drain、下一 Hook/下一 tick 观察）；Round 43 额外加固：同 subject 嵌套/重复 Remove 防无限递归（`UninitInProgressGuard` + pending-delete/drain 二次检查，状态 9 拒绝）；决策 Hook 16/17 回调内 Host Set/Action/Modify 只读拒绝（状态 8），`Get`/`Log`/`call.Damage`/`call.Handled` 正常；回执/浅校验边界在 API 文档写明。最终验证：`build-and-test.ps1` → `ALL BUILD AND PROBE CHECKS PASSED`（含 UI Phase A headless 90 passed / 0 failed、D11 chain、D6 loader/bridge 单测）；`test-engine.ps1 -Full` → `ENGINE REGRESSION CHECKS PASSED`，Pack.All 29 passed，全量 **6487 passed / 11 failed / 605 ignored = 7103 total**（`artifacts/final-test-engine.log`、`artifacts/engine-full-test.log`、`artifacts/final-build-and-test.log`）；11 个失败均为用户确认搁置的上游已知基线，无新增。
- **D11**：CLOSED（用户确认多 pack 按加载顺序依次生效，不排他）。写/通知类 Hook：所有 pack 顺序调用，1C FIFO drain（同属性后写覆盖但前序命令/副作用仍执行）；决策/结果类 Hook 16/17/22/23：后 pack 基于前 pack 的当前累计 result 续改，不处理不覆盖；CoreCLR 多 pack 同样顺序链式。新增 `Pack.ChainA/B`、`Pack.CoreClr.ChainA/B`、`manifest.coreclr.chain.json`、ext_probe chain 校验、`multi_pack_sequential_chain_native`/`_coreclr_bridge` 测试；旧预编译 pack 需用新生成器重编才具链式语义。
- **D1/D12**：D1 仍 OPEN（真实 `[VeraUI]`/GPU/输入 Phase B 待 extension-enabled Oreo.exe/上游源码）；**Phase A headless 切片已完成**：VUI1 Submit/Events/Paint 协议、SDK `UiBridge`、参考 host 与软件 PPM，`UiHeadless` 90 项自检通过并接入 `build-and-test.ps1`；旧 UI 原型回归保持通过。D12 真实引擎输入路由仍待 Phase B，headless 指针/键盘链路已验证。
- **D6**：PARTIAL，真实 app 内自动拉起/状态提示/真实对局扩展 E2E 仍待 extension-enabled Oreo.exe；本轮加固：loader 对 `describe()==NULL`/descriptor 校验（坏 runtime fail-open 不崩溃）、CoreCLR bridge 失败返回稳定非空 ABI-0 sentinel + `oreo_ext_last_error()`、CoreCLR manifest 可选 `hashes` 全覆盖 bridge+全部 packs（旧单一 `sha256` 拒绝）、ext_probe 失败不 panic/坏 manifest 跳过；`ext-native` 7+6+4 tests、bridge 9 tests 与 e2e 负向/正向探针通过。
- **D19**：ENV（等上游）。用户确认先不提供完整源码/嵌入资产，等上游；`I:\Oreo-CnCNet-V2-Fix2-Full-Win64` 仅作真实运行环境，不做逆向提取作为正式来源；client build 与 Hook 2/3 挂起。
- **D3/D4**：D3 PARTIAL（Full-Win64 完整性校验 1467/1469 一致，2 条为前次运行回写配置；历史 2026-12-14 实跑日志证明同构建真实启动+联机 2 人对局成功；本轮 CUA 审批超时未重启 GUI，未做本轮存档回归）；D4 WAIVED（11 个上游已知基线失败用户确认先搁置；全量仍记录 11 failed 且不允许新增）。详见 `docs/acceptance-history/full-win64-runtime-validation-2026-12-18.md`。
- **D10**：DEFERRED（用户确认先跑 Windows x64，Linux/macOS 暂不纳入）。
- **D17**：CLOSED（项目名 Oreo）；**D16**：preview helper 保留不扩展；**D18**：真实零售场景脚本恢复仍待 D19/D3/D4；**CI** 暂不启用。
- 其他证据归档：`docs/acceptance-history/audit-1c-2026-12-18.md`（1C/D11/D7/D8 独立审计）、`docs/acceptance-history/d6-hardening-2026-12-18.md`、`specs/d19-embedded-assets-investigation.md`、`docs/acceptance-history/full-win64-runtime-validation-2026-12-18.md`。**本节以下 Round 12–42 正文中的旧计数、D11 last-pack-wins、D19 缺 i18n、D20 staged 等描述均为历史，不作为当前状态。**

## 1. 一句话状态

Oreo C# 原生扩展层仍是**可验收的可行性原型**，主线方向正确且已收敛；Round 12 按 [2026-12-17 阶段评审](<I:/vera/specs/oreo-csharp-stage-review-2026-12-17.md>) 完成脚本热路径性能整改、D20 v0 实现侧契约、D19 状态纠偏与文档单一来源；Round 13 完成 **ReadState stale Attached reconcile** 与 **fresh-runtime 脚本工厂恢复**；Round 14–16 完成**脚本垂直切片**：`TypeBindingProbeComponent`/`TypeBoundScript` 状态持久化与工厂恢复，MTNK+GRIZ+SuperWeaponScript + Counter/TypeBound/Faulty 故障隔离，慢速飞行 ProjectileScript 实例，完整 `GameSnapshot::load_validated` 保存/恢复/重放测试（扩展状态字节与 credits 一致），并修正既有 snapshot 测试使用 unchecked load 的假阳性。Round 17 落地**最小引擎辅助类型过滤**：`[OreoTypeBinding]` 生成声明 + engine 在 Hook 6/7 的 `OreoHookCall.Reserved0` 写入 subject interned type-name FNV-1a 哈希 + 生成 `AcceptsSubjectType`/`FilterComponents` 过滤组件；`TypeBindingProbeComponent` 不再读取 `TypeNameHash`/扫描 SDK `_typeBindings`，非 GRIZ 对象不再进入组件。Round 18：尝试 SuperWeapon generation 字段因改变 snapshot layout（0x990D_9F3C→2691740127）新增 2 个迁移基线失败，已完整回退，确认需先做 D9 snapshot layout 迁移；Round 21/22 将类型过滤类型哈希扩展到 Bullet Hooks 10/11 与 Anim Hooks 8/9（`subject_type_name_hash` 读取 projectile type / anim type；`script_snapshot_projectile_replay` 断言 Hook 10 哈希，新增 `subject_type_hash_covers_anim_hooks` 断言 Hook 8/9 FIRE 哈希）；D19 已从上游补齐 `src/i18n/` 19 个非 rs 资产、`src/render/fonts/Unifont-CJK-15.bin`、36 个 `src/render/*.wgsl` 及 6 个跨分支资产（radar/compose、surface_line_cubic_table、vera_icon、shell_layout/veraui_default、contract.v2.json）；client `cargo check` 仍有 48 条 missing-asset 错误（fxaa/smaa/model_resolve/live-buildings.png/reshade*/animation_spill 等；上游 19 个分支均无这些文件，属快照/fork 缺失资产；仍 PARTIAL/ENV）。D20 仍为“实现侧契约、**待产品确认**”。**仍不是最终实现**：下一步补 fonts 恢复 client build/D19、评估 descriptor/运行时级跳过与 D9 迁移后的 SuperWeapon generation，以及 D3/D4 环境回归，而不是继续扩 Hook/Action/UI 平台面。

## 2. Round 12 验证状态

| 项目 | 状态 | 证据 |
|---|---|---|
| 构建 / 探针 / ABI | 通过 | `build-and-test.ps1` → `ALL BUILD AND PROBE CHECKS PASSED`；7 个 NativeAOT 包；Host API ABI 80；Get 16 项（含 TypeNameHash 26）；schema 21 Hook + `deferred_hooks` 2/3；CoreCLR host / bridge / 多 pack / 分发目录探针通过 |
| 引擎回归（全量） | 通过（11 known baseline） | `test-engine.ps1 -Full` → `ENGINE REGRESSION CHECKS PASSED`；Pack.All 26 passed、manifest 1、ActionProbe 1、FrameOnly 1、Scripts 9（含 reconcile/snapshot/snapshot projectile）、Mods 1、safe 1、decision 1、type-binding 1、runtime-skip 1；全量 **6484 passed / 11 failed / 605 ignored**（`artifacts/engine-full-test.log` 已更新；11 失败为 D4 已知基线） |
| CoreCLR self-contained 分发 | 通过 | `package-selfcontained.ps1` → `SELF-CONTAINED CORECLR LAYOUT PASSED`；无外部 env 自动选择 `layout=self-contained`；`save/load determinism: PASS` |
| 脚本路径 P0 + 恢复闭环 + 垂直切片 + 最小类型过滤（D18） | 已完成 Round 12–17 整改；Round 18 generation 试验回退；D18 仍 PARTIAL | `ScriptManager` 按 handle 分桶；`OnSaveState`/`OnLoadState` 边界钩子；二进制状态 v3；`ScriptsDemo`/`ProjectileScriptDemoComponent`/`TypeBindingProbeComponent` 状态持久化与工厂恢复；`ReadState` 静默清理 stale Attached；`artifacts/script-state-check` 通过；引擎脚本专项 9 个 + type-binding 1 个通过；Round 17 `[OreoTypeBinding]` + `Reserved0` 引擎哈希过滤使 `TypeBindingProbeComponent` 不再读取 TypeNameHash/扫描 SDK 表（`type_binding_auto_attach_by_type_name` 仍 +22，证明 MTNK 被过滤、GRIZ 放行；descriptor/运行时级跳过未做）；`script_snapshot_replay_with_type_binding` 覆盖 MTNK+GRIZ+SuperWeaponScript；`script_snapshot_projectile_replay` 覆盖飞行中 ProjectileScript（首帧 +3、快照恢复、重放不重复支付）；两切片均经 `GameSnapshot::load_validated`；合成 arena 需重同步 logic membership，扩展状态/credits 一致，全量 state hash 不复现（D3/D4）；修正 `runs_real_frames_with_native_hooks_and_state_hash` 为 `load_validated` 真正恢复扩展状态；`bench-scripts.ps1` 见 §3 |
| D20 写语义 | **CLOSED（用户确认 1C，Round 42）**：回调内 `Get` 永远读取权威真值；Set/19 Actions/Modify 只入队并返回 accepted receipt（写=1、Set=0、Log 立即值），不返回投影或 provisional token；`CreateObject`/`Modify` receipt 不是真实 id/handle；当前 Hook 通知全部回调返回后安全点 FIFO drain，下一 Hook/下一 tick 及后续引擎 AI 可见真实结果；嵌套 Hook 独立 SafeFrame。1A/1B 已否决；连续写→读→再写按明确阶段（Update→LateUpdate/下一 tick，当前不新增 post-commit Hook） | `specs/api/README.md` D20 1C；`specs/reentrancy-safety-rfc.md`；`ext_native.rs`；`deferred_commit_contract_v0`、`safe_dispatch_nested_deferred_commit`、ActionProbe 测试；`build-and-test` 与全量回归通过（6484/11/605，7100 total） | 后续真实功能需要同 tick 写→读→再写时再评估同步 post-commit Hook；Preview 如需要须独立 API |
| D19 Hook 2/3 | **PARTIAL（ENV 阻塞）**，不再记为 CLOSED | Hook 1/16/17 world 上下文已修复并有测试；Hook 2/3 仍无 schema/callsite，客户端构建因缺 `src/i18n/vera20k.en.ini` 受阻；需完整环境接回 |
| 并行门控（D15 CLOSED） | 通过 | `bench-gating.ps1`（48 MTNK × 12 tick，release test profile，2 轮取 min）：none **2.28ms** / frame-only **1.24ms** / techno-update **1.47ms**（2026-12-18 release 刷新；仅门控语义验证，毫秒差异不作性能排序）；`binds_techno_update` 仅在 techno-update 为 true |
| 跨后端基准（P2 范围） | 仅微基准参考 | `artifacts/bench-backends.txt`：16 MTNK、全局 FrameEnd workload、300 tick、warmup 20、rounds 5、release runner/packs/bridge（Lua/TS wasm 使用官方提供版本，放在仓库外本地 `artifacts/bench-modules/`，脚本不重建）；见 §3 适用边界，不推出逐对象 Hook/脚本/20k 单位性能 |

## 3. 基准数据与适用范围

### 3.1 跨后端全局帧微基准（`bench-backends.ps1`，release；采用 2026-12-18 长跑记录 / NativeAOT 17.47ms 那次，300 tick / warmup 20 / rounds 5；CoreCLR bridge 为 release 构建）

场景：16 个 Russian MTNK；每帧对每个对象 4 次 `Get`（Health/Owner/Cell/Type）+ 4 轮整数 checksum + 1 次 1-frame `FirepowerMultiplier` modifier（+256，source=self，group=1）。C#/Rust-native 通过 Hook 4/1 记录并遍历 handle；Lua/TS/Rust wasm 首帧收集 handle 后稳态遍历。`no-extension` 不实现该 workload，默认不参与功能对比（仅 `-IncludeEmptyBaseline` 作空载参考）。

| 功能后端 | min_ms（300 tick） | µs/tick |
|---|---:|---:|
| NativeAOT (C#) | 17.47 | 58.2 |
| Rust-native (cdylib) | 18.15 | 60.5 |
| CoreCLR (C# + release bridge) | 19.83 | 66.1 |
| TypeScript wasm | 38.80 | 129.3 |
| Rust wasm | 40.56 | 135.2 |
| Lua (Lua 5.4 wasm guest) | 80.63 | 268.8 |

**边界**：只有 16 个对象、单个全局帧回调、300 tick，单轮总耗时约 17–81 ms；适合观察相对量级，不能代表逐对象 Hook、脚本路径、真实对局或 20k 单位规模。本表采用 2026-12-18 长跑记录（NativeAOT 17.47ms 那次；release runner/packs 与 release CoreCLR bridge）；多次复跑约 1ms 级波动且 Rust-native/NativeAOT 顺序互换（例如 17.65/17.22ms），属于共享环境噪声，不能据此宣称 NativeAOT 稳定快于 Rust-native；CoreCLR 使用 release bridge 后约 19.8–19.9ms（仍比 NativeAOT 慢约 13–15%；早期 debug bridge 的 21.49/22.79ms 不再作为当前数据），JIT/桥接/托管封装均有贡献，未做函数指针级微优化。Lua/TS wasm 模块使用官方提供的版本，放在仓库外本地 `artifacts/bench-modules/`（已 ignore），`bench-backends.ps1` 只校验存在、不重建。完整范围说明见 [README.md](<I:/vera/README.md>) 的“基准结果与范围说明”。

### 3.2 脚本路径基准（`bench-scripts.ps1`，release；Round 29 以当前源码重建 bench-runner 后刷新，见 `artifacts/bench-scripts.txt`）

场景：真实 `Pack.Scripts`（ScriptsDemo：每辆 MTNK 自动挂 CounterScript，FaultyScript 首帧抛一次并被故障隔离；每 tick 走真实脚本 Attach/Update/ObserveType/ObserveOwner + 保存边界序列化），16→48 MTNK，30 tick，warmup 5，rounds 3。`state_save_us` 为单次 `state_bytes()`（保存/哈希边界）的组件状态序列化耗时。

| units | min_ms / 30 tick | µs/tick | state_bytes | state_save_us |
|---:|---:|---:|---:|---:|
| 16 | 1.84 | 61.2 | 1059 | 14.33 |
| 48 | 4.09 | 136.5 | 2339 | 33.29 |

**边界**：对象数 3× → tick 时间约 2.23×（61.2→136.5 µs/tick）、状态大小约 2.21×（1059→2339 B）、保存耗时约 2.32×（14.33→33.29 µs），接近线性；证明当前路径不再随对象数平方增长，但仍是小规模微基准，不覆盖真实脚本复杂度或全量对局 state_hash 开销。单轮毫秒级数据受机器负载影响（Round 12–14 绝对 tick 有波动），需在安静环境重复测量。

### 3.3 并行门控基准（`bench-gating.ps1`，release test profile）

仅用于验证 D15 门控行为（`binds_techno_update`/`serial_hooks`），非发布性能数字；当前值见 §2。`bench-gating` 现使用 release test profile，场景 48 MTNK × 12 tick，2 轮取最小；单轮仅约 1–2ms，毫秒差异不作性能排序，也不与 `bench-backends`/`bench-scripts` workload 比较。

## 4. 当前偏差摘要

以 [DEVIATIONS.md](<I:/vera/DEVIATIONS.md>) 为准；当前分组：

- **CLOSED**：D2（ActionProbe 三组件 19/19 Action 真实帧覆盖）、D5（独立 `TryModify` 回调 + 80 字节 HostApi）、D13（其余 Action 真实帧断言）、D14（safe-dispatch 只读世界/入队/安全点 drain）、D15（capability mask 精确并行门控）。
- **PARTIAL**：
  - D6 CoreCLR 自动拉起/发现（`Mods/` 与分发布局已验证；完整 app 启动/回退未验）；
  - D7/D8 Hook 时序与 `Launch` payload 原型形状（`data/flags/origin` 缺）；
  - D9 snapshot 布局迁移（旧 `.sav` 夹具限制）；
  - D11 多 pack 同 Hook last-pack-wins；
  - D12 UI 输入路径仅 SDK 原型；
  - D16 SDK 过早抽象（GameObject/协程/OnRender 冻结为 preview）；
  - **D18 实例脚本**（Round 12 P0 + Round 13 恢复闭环 + Round 14–16 垂直切片 + Round 17 最小类型过滤完成；Round 18 SuperWeapon generation 试验因 snapshot layout/迁移基线失败回退；Round 21/22 补齐 Bullet(10/11) 与 Anim(8/9) 类型哈希；Round 23 新增 runtime 级跳过（optional `oreo_ext_accepts_subject`，`Pack.TypeBindingOnly`/`runtime_skip_type_bound_pack`）；Round 24 完成 D9 layout 迁移（0x990D_9F3C→0xA070_B1DF，旧布局补 generation 字段）与 SuperWeapon generation（Hook 13 payload/SDK Generation、句柄 `(generation<<48)|...`、`grant_generation_increments_only_when_regranted`）；Round 25 新增前布局 generation 迁移测试 `superweapon_generation_previous_layout_omits_field`；Round 26 扩展 `superweapon_script_instance_launch` 以 `7 * Launches` 支付验证 generation>0 新句柄/新脚本实例（同 gen0 复用 +21、gen1 新实例 +28）；Round 27 将 Convert/Owner 生命周期纳入 `script_snapshot_replay_with_type_binding`（快照 +4 Russian/+35 American，tick3 +44/+35，恢复/重放 state 一致）；Round 28 再纳入 Remove 生命周期（(4,4) OnRemove +5；快照 +9/+35，tick3 +49/+35，恢复/重放 state 一致）；Round 30 以 generation=1 断言 GameSnapshot 恢复后超级武器 generation 与脚本句柄状态保持（state2/state3 与 +35/+9→+49 断言不变）；Round 31 同步 `specs/api/oreo-ext-api-v0.json`：Hook 13 payload 增 `generation:u64`，notes 记录 optional `oreo_ext_accepts_subject` 导出；Round 32 复验 `package-selfcontained.ps1` 通过（runtime 10.0.16、bridge probes/552B state/determinism），上游 Releases 仅安装包无源码资产，D19 仍 ENV；Round 33 为 `OreoManagedEntry` 增 `AcceptsSubject` 并由 CoreCLR 托管宿主探针断言 FrameEnd 接受（ALL PROBES PASSED）；Round 34 原生 CoreCLR bridge 可选加载并转发 `OreoExtAcceptsSubject` 为 `oreo_ext_accepts_subject`（旧 pack 缺省回退逐组件过滤；bridge/engine 全量回归通过）；Round 35 以新 bridge 重跑 `package-selfcontained.ps1` 通过并校验三处 bridge SHA-256 一致（`B74BBFD7...`）；Round 37 为 bridge `accepts_subject` 多 pack 聚合/旧 pack fallback 增加 3 个 Rust 单测并由 `build-and-test` 执行（3 passed）；Round 38 跨文档/产物最终审计完成；Round 41 以显式 `OreoGlobal`/`OreoTypeBinding` 取代隐式全接受（缺少 scope 报 OREO001，混合 pack 语义由显式声明决定），build-and-test 与全量回归通过（6484/11/605，7100 total）；余真实场景垂直切片；D3/D4/D19 ENV 与 D20 产品确认仍阻塞）；
  - **D19 Hook 2/3**（PARTIAL/ENV 阻塞，见 §2）；
  - **D20 写语义**（已按 1C 关闭，Round 42）：真值 `Get`、无 overlay、写为延迟命令只返回 accepted receipt、固定安全点 FIFO drain；不再保留 staged 投影/provisional token。连续写→读→再写走明确下一阶段；动作探针与嵌套 safe-dispatch 测试已迁移并通过。
- **OPEN**：D1（真实 Oreo `[VeraUI]`/GPU/输入接入）、D10（CoreCLR bridge 仅 Windows x64）。（D17 已于 2026-12-18 CLOSED：项目名即 Oreo，现有 `Oreo*` 公共命名正式保留。）
- **ENV**：D3（真实零售对局/存档回归，缺完整 Oreo 环境/零售资产）、D4（11 个已知基线失败，需上游夹具/基线；当前 6484/11/605）。

## 5. 下一步（产品/工程优先级）

1. **D18 垂直切片继续收口**：Round 14–16 已覆盖 TypeBinding/Counter/TypeBound/SuperWeapon/Faulty/Projectile 实例 + GameSnapshot 校验加载/重放（扩展状态/credits 一致）；下一步补完整渲染/字体资产推进 D19/client build，评估混合 pack/CoreCLR runtime 跳过与 D9 迁移后的 SuperWeapon generation，以及真实零售/完整对局场景（D3/D4），以及带 `state_hash` 的真实规模脚本基准；合成快照的全量模拟 state hash 差异/ logic membership 缺口应归因到 D3/D4，不混入扩展层结论。
2. **D19 恢复**：在完整 Oreo 工程环境补齐缺失的 client 资产（当前剩余 48 条 missing-asset 错误涉及的 fxaa/smaa/model_resolve/reshade 等不在上游公开分支，需 fork/完整构建资产）后，把 Hook 2/3 从 `deferred_hooks` 恢复回 schema + 引擎 callsite + 生命周期测试；在此之前保持 PARTIAL/ENV 阻塞记录。
3. **D20 已确认（Round 42：1C）**：不再待确认；后续仅当真实功能需要同 tick 写→读→再写时评估同步 post-commit Hook，预览需求走独立 Preview API。
4. **真实环境回归（D3/D4）**：完整 Oreo/零售资产下跑真实对局与存档；处理 11 个基线失败；当前快照外的事项保留 ENV 记录。
5. **UI/文档**：D1 按 `specs/ui-integration.md` Phase A/B 推进；命名已确认（项目名 Oreo，D17 CLOSED，不再迁移 Oreo 前缀）；保持 DEVIATIONS/NIGHTLY/API/基准范围同步。当前测试证据：`build-and-test.ps1`（8 packs）、`test-engine.ps1 -Full`（6484/11/605）、`package-selfcontained.ps1`、`bench-scripts.ps1` 与 `artifacts/script-state-check` 均通过。

**明确不做（当前阶段）**：继续新增 Hook/Action/UI/平台分发 API；对 CoreCLR bridge/函数指针做微优化（当前非瓶颈，且 P2）；把 `bench-backends` 微基准外推为真实玩法性能结论。

## 6. 运行方式

```powershell
cd I:\vera
& .\build-and-test.ps1
& .\test-engine.ps1 -Full
& .\package-selfcontained.ps1
& .\bench-gating.ps1          # release test profile 并行门控验证
& .\bench-scripts.ps1         # 脚本路径/保存边界基准
& .\bench-backends.ps1        # 需要 artifacts/bench-modules 与 bench-runner（见脚本）
```

`bench-backends.ps1` 默认只跑 6 个实现了同一 workload 的功能后端（`-IncludeEmptyBaseline` 才追加无 workload 的空引擎参考）；`bench-scripts.ps1` 依赖 `extensions/samples/Pack.Scripts` 与 `artifacts/bench-runner`。

## 7. 运行环境与限制

- 无零售资产/不完整 Oreo 源码快照：完整 app 启动、真实对局、真实存档回归不可运行（D3/D4/D6/D19 的 ENV 成分）；
- 本机为共享 Windows 环境，毫秒级微基准受系统负载影响（`bench-backends`/`bench-scripts` 记录的是单次测量，需谨慎解读）；
- Miri 未运行（环境无 nightly/miri 组件）；D14 安全性以借用结构、拒绝路径、队列一致性与测试为证据；
- 公共 API/生成标识采用正式项目名 **Oreo**（`OreoExtension`/`OreoTypeBinding`/`OreoScript` 等，D17 于 2026-12-18 CLOSED），不再做命名迁移。

# Oreo C# 扩展层 — 当前验收状态

更新时间：2026-12-20（Round 55：§16 OreoObjectExtension + §17 引擎 INI metadata 通道）
工作区：`I:\vera`
结构化偏差唯一账本：[DEVIATIONS.md](<I:/vera/DEVIATIONS.md>)（验收结论只引用其中 `OPEN` / `PARTIAL` / `ENV` 条目）
历史归档：Round 15 及以前版本移至 `docs/acceptance-history/NIGHTLY-ACCEPTANCE.round15.md` / `.round13.md` / `.round12.md`（更早：`.pre-round12.md`）；详细偏差维护日志移至 `docs/acceptance-history/DEVIATIONS-history-round11.md`（Round 12–16 摘要保留在 `DEVIATIONS.md` 末尾）。本文件只描述**当前状态**，避免旧轮次数字误导。





## Round 55 当前状态（优先阅读）

- **确定性随机（Option A，推荐并已落地）**：Host API 追加只读 `ScenarioSeed(ctx, out u64)`（返回权威 `ScenarioSession::seed()`；Host 结构 80→96B，Oreo/ext-native/bridge/Abi.cs 同步）；SDK 新增 `OreoRandom`（SplitMix64：`NextUInt64`/`NextUInt32`/`NextInt`/`NextBool`/`NextDouble`，`DeriveSeed(scenarioSeed, streamId, stableHandle)` 域/句柄分离）、`context.ScenarioSeed`/`CreateRandom(streamId, handle)`；`[SaveField] OreoRandom` 由生成器写/读 `.State`，OEX1 状态/哈希/快照/回放自动持久化；旧 `context.Random` `[Obsolete]` 帧取模占位，raw `host_random` 仅兼容；不触碰原生 `scenario_rng`。
- **DP `Scripts=` 对象脚本（Techno MVP）**：引擎 `RuleSet` 按对象类型保存 INI `Scripts=`（独立于 AI `[ScriptTypes]`）；Host API 追加 `TypeScripts(ctx, typeNameHash, outBuf, outCap)`；SDK `Techno.TypeNameHash`/`TryGetTypeScripts`；`[OreoScript("Name")]` + 生成器无反射 `OreoScriptRegistry`（OREO002 缺属性/OREO003 重名错误）；`ScriptManager.SyncFromRules` 多脚本/跨类型复用/转换重算/移除/读取；`ReadState` 用生成注册表恢复 attached 并保留 type-mounted 归属；`BindType`/`BindScript`/`[OreoTypeBinding]` 降为兼容/低层 Hook 过滤。已知边界：Techno 等对象类型；Anim/Bullet 目录、全自动常驻脚本宿主、依赖排序后续；句柄内仍按 script-id ordinal 顺序。
- **Round47Demo/Pack**：`Round47Demo`（`DeterministicRandomProbeComponent` + `ScriptBindingProbeComponent`/Alpha/Beta/Gamma）→ NativeAOT `Pack.Round47` 与 CoreCLR `Pack.CoreClr.Round47` + `manifest.coreclr.round47.json`；tests `round47_rng_and_scripts_native`/`_coreclr`：Rust 独立 SplitMix64 镜像、域/句柄分离、多脚本/fault/转换/移除、snapshot save/load/replay credits+state bytes 全一致；两后端通过。
- **独立 QA Round46 修复**：报告归档 `docs/acceptance-history/qa-round47-typed-facade-2026-12-19.md`；修复 `Techno.Owner` 接受 default/foreign House（现 ArgumentException）、`Modify` source provenance、`CreateObject` default House 异常类型、`MissionType.None` 拒绝、`HealthPercent` 改 long 防溢出、`Ammo` 非对称/clamp 文档、typed probe 同回调/真实 Ammo clamp/invalid 校验/created tank owner+type+cell 断言、raw TryAction 旧文档同步。
- **Scripts= 三类扩展 + 自动宿主（Round 49）**：引擎解析 ART/`[Projectiles]`/`[SuperWeaponTypes]` 的 `Scripts=` 目录（kind1 Anim/2 Bullet/3 SuperWeapon；已知空列表用于 detach）；Host `TypeScripts(ctx, kind, hash, out, cap)` + `SubjectExists(ctx, kind, subject)`（Host struct 104B）；Hook13 `Reserved0`=超武类型 hash；SDK `OreoAutoScriptHost` 由生成器自动接入 Hooks 8/9/10/11/13/1（无需用户组件），按类型 hash 缓存计划、仅为有脚本对象创建实例/更新，Anim 转无脚本类型 detach，FrameEnd 仅 sweep 活跃脚本句柄，OEX1 trailer 持久化，超武按合成句柄触发 OnLaunch。**性能门控**：auto-only Anim/Bullet 用高能力位 `32+h`；引擎在 WorldGuard/dispatch 前按规则 `scripts_by_kind` 短接，无脚本的 Anim/Bullet 零托管调用/零 FFI/零分配；`serial_object_hooks_active(rules)`/`techno_ai` 按实际规则目录启用，仅 Techno 脚本不加串行 pass；生成器缓存 `_autoCtx`/`_noComponents`，Frame FFI 仅脚本对象。性能评估见归档 `docs/acceptance-history/perf-anim-scripts-2026-12-19.md`（gated 估计 ~0.03–0.08µs/Anim/frame；无 Anim 专用基准，T1–T8 测量计划待做）。**QA Round47/48**：F1 空 Scripts= detach、F3 ReadState 不再误标本地手动脚本、typed matrix Kill 读回硬闸门已修；报告 `docs/acceptance-history/qa-round49-round47-48-2026-12-19.md`；F2 CoreCLR 注册表全局/F4 LastType/LastOwner 不持久化记为已知限制。新增 `ScriptsCategoriesDemo`/`Pack.ScriptsCategories` + `script_categories_auto_host` 真实帧测试（Sw/Bullet/Anim 生命周期 credits；GLOW 无脚本免费）。\n- **typed-action matrix（Round 48）**：`TypedMatrixDemo`/`Pack.TypedMatrix` + `typed_action_matrix` 真实帧断言：typed `Health=280→Damage(8)→Heal(10)` 读回 282、`Mission=AreaGuard` 读回、`FireWeapon(0)` 目标受伤、`AttachAnimation`/`PlayAnimation` 增加 AnimStore 实例、`Kill()` 在验证后移除主坦克；独立 Russian `Kill`/`Remove`、`ConvertTo(1)`→HTNK、`Teleport(10,10)` 经 chrono warp 延迟后落点验证、`DetonateWarhead(12,12)` 伤害目标、`LaunchSuperWeapon(0)` 改变 SW ready/active 状态、`Variables[1]=42`、`CreateObject(5,5)` 生成 Russian MTNK 校验 owner/type/cell；`Modify`/`AllowType` 仍为 queued-only（无回读，文档如实标注）。\n- **文档归档（Round 48）**：NIGHTLY Round43–46 旧当前块 → `docs/acceptance-history/nightly-round43-46-2026-12-19.md`；DEVIATIONS Round12–42 / Round43–46 日志 → `docs/acceptance-history/deviations-round12-42-2026-12-18.md`、`deviations-round43-46-2026-12-19.md`；主文件仅保留偏差表+用户确认+Round47/48 当前记录。\n- **真实零售数据 headless core E2E（Round 50）**：新增 `vera20k-core` bin `ext-e2e` + `e2e-headless.ps1` + `E2EProbeDemo`/`Pack.E2EProbe`/`Pack.CoreClr.E2EProbe`；用真实 Full-Win64 `Game\Data` MIX/rules/ART、真实 `2peaks.map`、真实逻辑帧（`advance_frame_for_tooling`）验证扩展。20 ticks：baseline hash `6773501a7608993b`；NativeAOT/CoreCLR 均 `e2fd2fc66386926b`、ext_state 117B/FNV `1ac674681091b81f`、Neutral credits delta `1020`（20 FrameEnd + 1000 首次真实 TechnoUpdate marker），两后端完全一致；`e2e-headless.ps1` PASS。缺的 48 条资产仅是 client render/fonts/updater 编译期缺口；core headless 可绕过，但 GUI/GPU client E2E 仍需 extension-enabled client。`Scripts=` 三类别在真实零售规则上尚未注入；D6/D8/D7 未动。报告 `docs/acceptance-history/e2e-headless-round50-2026-12-19.md`。\n- **真实数据 Scripts= 规则覆盖 + Anim 自动宿主（Round 51）**：修复零售 `[Projectiles]` 注册表缺失下 Bullet Scripts 目录为空（按武器 `Projectile=` 真实引用构建 kind2 目录）；`headless_scenario::load_with_mod_folder_for_tooling` + `ext-e2e --extract-inis/--mod-dir`；`e2e-headless.ps1` 提取真实 artmd.ini 并对 1,582 ART section 追加 `Scripts=Alpha,Beta`（rulesmd 不改），Round47 pack 在真实 `2peaks.map` 20 ticks：NativeAOT/CoreCLR 均 **Player delta +10854**（自动宿主 Anim scripts attach/update/remove）、Neutral +73（RNG）、`final_hash=06979cd2b477ec0a`、ext_state 971B/FNV `6d20ad6c08b635b8`，两后端完全一致，`ANIM AUTO-HOST PASS`。Bullet-only/SW-only 20 ticks 该场景未产生真实子弹/超武发射（delta 0）；合成测试仍覆盖。未做：Anim 性能实测、D6/D8/D7、F2/F4。报告 `docs/acceptance-history/e2e-realdata-mod-scripts-round51-2026-12-19.md`。\n- **ABI 单一源生成 + Raw 隔离（Round 52）**：`specs/abi/native-abi.v1.json` 唯一 schema + `tools/abi_gen/abi_gen.py` 生成 `extensions/src/Oreo.Extensions.Sdk.Raw/Raw/Abi.g.cs`（41 struct/1 enum/83 IDs/`OreoRawEncoding`/`OreoRawAbiLayout.Verify()`，生成头 DO NOT EDIT）+ 三个 Rust crate `abi_layout_generated.rs` **229 条 size/offset 断言**（编译通过）；手写 `Abi.cs` 删除，Raw 独立 assembly；`ExtensionContext` raw `Try*`/`Random` internal + IVT；ChainAlpha/Beta/Gamma、BenchAura、ScriptDemoComponent 迁移 typed（`Bench.Checksum` typed 索引/坐标行为差异、`OnOwnerChanged` House.Index 语义已记录；DamageDemo 45 处 raw 待迁）；`build-and-test.ps1` 强制 `abi_gen --check`/append-only/禁止手写 Abi.cs → **ALL BUILD AND PROBE CHECKS PASSED**。Round51 QA 修复：projectile kind2 canonical `section.name` key + registry union + 回归测试；E2E 覆盖全部 **1,582** ART section + unmodified control + 精确断言 Player 10854/Neutral 73/hash `06979cd2b477ec0a`/state 971B；`e2e-headless.ps1` PASS。未完成：Rust struct 本体生成、ext_probe 重复定义、DamageDemo/raw 探针集中、真实 Bullet/SW 触发、Anim 性能实测、D6/D8/D7、F2/F4。报告 `docs/acceptance-history/abi-codegen-raw-round52-2026-12-19.md`。最终全量 `test-engine -Full` → `ENGINE REGRESSION CHECKS PASSED`：**6509 passed / 11 WAIVED known baseline failed / 605 ignored = 7125 total**（新增回归通过，无新增失败）；`build-and-test` 已重跑 `ALL BUILD AND PROBE CHECKS PASSED`。\n- **Rust ABI 定义本体生成 + DamageDemo typed 迁移（Round 53）**：`abi_gen.py` 现生成三处 `abi_layout_generated.rs` 的 19/5/5 个 Rust wire struct 定义 + 229 条断言；三处共 29 个手写定义删除，仅保留函数指针 alias/impl 胶水与业务逻辑；三处 `cargo check` PASS，`specs/abi/README.md` 记录流程。DamageDemo ShieldComponent raw Try* 45→1（固定格 SpawnAnim 保留 raw）、OreoProperty→0、OreoAction→1、hex→0；typed Owner/Mission/Modify queued 与日志差异、Host Action 1034 不再由 Shield 调用已记录；fake host Rank 修为 code 存储/get*100，恢复 state/rank 日志。raw Try* 全仓 101/21（SDK 18、samples 83），samples packed hex 37/18；剩余为显式 raw 探针 + Shield 1 处。`build-and-test` → **ALL BUILD AND PROBE CHECKS PASSED**；`test-engine -Full` → **6509 passed / 11 WAIVED failed / 605 ignored = 7125 total**（无新增失败）；`e2e-headless` 见本轮日志。未完成：ext_probe 私有重复定义、raw 探针物理集中、函数指针 alias 生成、Anim 性能实测、真实 Bullet/SW 触发、D6/D8/D7、F2/F4。报告 `docs/acceptance-history/rust-abi-codegen-damage-round53-2026-12-19.md`。\n- **ABI 完全收口 + 真实 Bullet 自动宿主 + Anim/Bullet 性能（Round 54）**：Rust 函数指针 alias（root/bridge 各 11 public、Oreo 11 private）与全部 wire struct 定义（root 19/bridge 5/Oreo 19 = 43 实例，**320 条断言** 43 size+277 offset）由 schema 生成；三处手写 alias 32 段删除；`ext_probe` 改用 14 个生成 payload/result 类型（删除私有定义）；仍手写仅 impl 胶水与 loader_fixtures 独立 cdylib 夹具镜像。真实零售战斗 Bullet 自动宿主（`e2e-headless.ps1`，54 projectile sections `Scripts=Alpha,Beta`，opponents3/1500 ticks）：control Player 0，NativeAOT/CoreCLR 均 **Player +10752、hash `5161249cbe0bd82c`、end state 197B/`88bad5e5f81bada5`**，NativeAOT 二连跑/CoreCLR 一致；真实 SuperWeapon（12 SW types，8000 ticks，opponents3）未触发（Player 0），合成仍覆盖。性能实测 33 cells（release NativeAOT 合成 arena）：1,000 Anim 无脚本 gated **+0.067 ms/frame（0.067 µs/Anim）** vs naive +0.1766ms；1,000 Bullet 无脚本 gated **+0.0886 ms/frame（0.0886 µs/Bullet）** vs naive +0.1900ms；scripted **0.50–0.54 µs/Anim、0.55–0.84 µs/Bullet/frame**；Anim 1,000 100% = 0.6732ms/tick；churn 100 births/tick **+0.424ms/tick ≈4.24µs/birth**；未插桩 alloc/GC/FFI（不宣称零分配），T6/T8 MISSING，真实零售战斗密度 Anim 未测。`build-and-test` PASS；`test-engine -Full` → **6510 passed / 11 WAIVED failed / 605 ignored = 7126 total**（含 `anim_gating_perf_probe ... ok`）。评审 §16 `OreoObjectExtension` 与 §17 `[OreoTypeExtension]`/`[OreoIni]` 已保留提交并列为下一轮最高优先级。报告 `docs/acceptance-history/round54-abi-bullet-perf-2026-12-20.md`、`perf-anim-r54-2026-12-19.md`。\n- **§16 OreoObjectExtension + §17 引擎 INI metadata（Round 55）**：`[OreoObjectExtension(Owner=ObjectCategory.Techno)] partial class` + `[SaveField]` 自动 per-handle store/relay/OEXT 状态；`ObjectExtDemo` 3 扩展 0 组件 → `Pack.ObjectExt` NativeAOT/`Pack.CoreClr.ObjectExt`；真实帧测试 `object_extension_roundtrip`/`_coreclr` 验证计数/credits/清理/重生/convert 保留与 reset/owner change/存读档重放，双后端 538B state 字节一致（SHA256 `5514A5D3…12A95`）；限制：真实帧仅 Techno、标量+OreoRandom SaveField、update 观测 convert/owner、无 per-instance 异常隔离。§17 引擎侧：`RuleSet.extension_ini` raw 最终合并 INI store + `extension_ini_value/has/entries`（0 Techno/1 Anim ART/2 Projectile/3 SW，case-insensitive key，ART fold 进 simulation_config_hash 且跳过 !phobos dormant keys）；8 tests + rules:: 387 passed；**用户面 Host `IniValue`/ABI/C# `[OreoTypeExtension]`/`[OreoIni]`/`TypeExt<T>` 尚未实现，下一轮**。`build-and-test` PASS；独立 `test-engine -Full` → **6520 passed / 11 WAIVED failed / 605 ignored = 7136 total**（+2 object-ext +8 extension_ini，无新增失败）。报告 `docs/acceptance-history/object-extension-r55-2026-12-20.md`、`extension-ini-metadata-r55-2026-12-20.md`。\n- **最终验证（Round 49）**：`build-and-test.ps1` → `ALL BUILD AND PROBE CHECKS PASSED`（0 C# warning/error；bridge 13、ext-native 7 lib+7 bin+6 fixtures、D11/D8、UI 116/0、含 Pack.ScriptsCategories；`artifacts/round49-build-and-test.log`）；`test-engine.ps1 -Full` → `ENGINE REGRESSION CHECKS PASSED`：Pack.All 组 **41 passed**、typed facade、Round47 native/CoreCLR、typed_action_matrix、script_categories_auto_host 全过；全量 **6508 passed / 11 WAIVED known baseline failed / 605 ignored = 7124 total**（`artifacts/round49-test-engine.log`、`artifacts/engine-full-test.log`）；无新增失败。
- **仍待后续**：`Modify` handle 不可查 / `AllowType` 无 Host Get 回读（matrix 中 queued-only）；真实 extension-enabled Oreo.exe / D19 上游资产仍阻塞 D1 Phase B、D6 E2E、D3 扩展层真实对局；D8/D7 余项按真实迁移精化；Anim/Bullet `Scripts=` 与全自动脚本宿主后续；CI 未启/D10 Windows only/D19 等上游不变。
> 历史轮次（Round 43–46）的完整当前状态块已归档到 [nightly-round43-46-2026-12-19.md](<I:/vera/docs/acceptance-history/nightly-round43-46-2026-12-19.md>)；本文件只保留当前摘要、基准与验收说明。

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

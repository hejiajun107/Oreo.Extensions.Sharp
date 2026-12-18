# Oreo C# 扩展层 — 进度总览

更新时间：2026-12-18（Round 42）
状态：可行性原型（可验收），继续收敛中
偏差唯一账本：[DEVIATIONS.md](<I:/vera/DEVIATIONS.md>)
验收摘要：[NIGHTLY-ACCEPTANCE.md](<I:/vera/NIGHTLY-ACCEPTANCE.md>)

## 最近进展（Round 12 → 15）

| 轮次 | 内容 | 可见产物 |
|---|---|---|
| Round 12 | 脚本热路径 P0：`ScriptManager` 按 handle 分桶、`OnSaveState`/`OnLoadState` 真实保存边界、二进制状态 v3（移除每对象 Update 的 `SaveState()`/Base64）；D20 v0 实现侧契约 + `staged_readback_contract_v0`；D19 状态纠偏 | `extensions/src/Oreo.Extensions.Sdk/ScriptInstance.cs`、`Component.cs`、`OreoExtensionGenerator.cs`、`artifacts/bench-scripts.txt`、`artifacts/bench-backends.txt` |
| Round 13 | `ReadState` stale Attached reconcile（不触发 `OnRemove`）；`BindScript` 脚本工厂新鲜运行时恢复；引擎回归 `script_state_load_reconciles_stale_attached` | `artifacts/script-state-check`、`Oreo/src/sim/ext_native.rs` 测试、`test-engine.ps1` 步骤 |
| Round 14 | `TypeBindingProbeComponent`/`TypeBoundScript` 状态持久化；完整 `GameSnapshot::load_validated` 保存/恢复/重放垂直切片（MTNK+GRIZ、Counter/TypeBound/Faulty）；修正既有 snapshot 测试 unchecked load 假阳性 | `script_snapshot_replay_with_type_binding`、`specs/script-instance-model.md` |
| Round 15 | 垂直切片扩展 SuperWeaponScript（TestSW 首帧 Launch → +7；与 TypeBoundScript 11 合计 American +18）；验证 snapshot 恢复/重放后扩展状态字节与 credits 一致 | `sim::ext_native::tests::script_snapshot_replay_with_type_binding`（扩展）、`artifacts/engine-full-test.log` |
| Round 16 | 新增 `script_snapshot_projectile_replay`：慢速飞行 ProjectileScript 首帧 +3、GameSnapshot 保存/恢复/重放不重复支付，扩展状态字节与 credits 一致 | `Oreo/src/sim/ext_native.rs`、`test-engine.ps1`、`artifacts/engine-full-test.log` |
| Round 17 | 最小引擎辅助类型过滤：`[OreoTypeBinding]` 生成声明 + engine Hook 6/7 `Reserved0` 类型名 FNV-1a 哈希 + 生成 `AcceptsSubjectType`/`FilterComponents`；TypeBindingProbe 移除 TypeNameHash Get/扫描；`type_binding_auto_attach_by_type_name` 仍 +22 验证过滤 | `extensions/src/Oreo.Extensions.Sdk/{Attributes,Component}.cs`、`OreoExtensionGenerator.cs`、`Oreo/src/sim/ext_native.rs`、`TypeBindingProbeComponent.cs`、`artifacts/bench-scripts.txt` |
| Round 18 | SuperWeapon generation 试验因 snapshot layout 0x990D_9F3C→2691740127 触发 2 个迁移基线失败而完整回退（baseline 恢复 11）；从上游补齐 `src/i18n` 19 个非 rs 资产，client build 仍缺 `src/render/fonts`（D19 仍 ENV） | `Oreo/src/i18n/*`、`artifacts/engine-full-test.log`、`DEVIATIONS.md` Round 18 |
| Round 19 | 从上游补 36 个 `src/render/*.wgsl`；client check 仍有 54 条 missing-asset 错误（fxaa/smaa/reshade 等部分上游 main 树不存在），清单 `docs/acceptance-history/d19-client-missing-assets.txt`；D19 仍 ENV | `Oreo/src/render/*.wgsl`、`docs/acceptance-history/d19-client-missing-assets.txt`、`DEVIATIONS.md` Round 19 |
| Round 20 | 搜索 19 个上游分支并补齐 6 个跨分支资产（radar/compose、surface_line_cubic_table、vera_icon、shell_layout/veraui_default、contract.v2.json）；client check 剩 48 条 missing-asset，均不在上游公开分支；D19 仍 ENV | `Oreo/src/{app,render,ui}/*`、`docs/acceptance-history/d19-client-missing-assets.txt`、`docs/acceptance-history/search-d19-branches.ps1`、`DEVIATIONS.md` Round 20 |
| Round 21 | 类型过滤类型哈希扩展到 Bullet Hooks 10/11（`subject_type_name_hash` 读取 projectile type；`script_snapshot_projectile_replay` 断言 Hook 10 `Shell` 哈希）；基线 6480/11/605 | `Oreo/src/sim/ext_native.rs`、`artifacts/engine-full-test.log`、`DEVIATIONS.md` Round 21 |
| Round 22 | 类型过滤类型哈希扩展到 Anim Hooks 8/9（`subject_type_name_hash` 读取 anim type；新增 `subject_type_hash_covers_anim_hooks` 断言 FIRE 哈希）；基线 6481/11/605；Pack.All 25 | `Oreo/src/sim/ext_native.rs`、`artifacts/engine-full-test.log`、`DEVIATIONS.md` Round 22 |
| Round 23 | runtime 级类型跳过：生成可选 `oreo_ext_accepts_subject` + `LoadedRuntime` 可选加载 + Hook 6..11 进入前跳过；新增 `TypeOnlyDemo`/`Pack.TypeBindingOnly`；`runtime_skip_type_bound_pack` 断言 MTNK runtime 调用 0、GRIZ 1 次 +1 credit；基线 6482/11/605；Pack.All 26；build-and-test 8 packs 全绿 | `Oreo/src/sim/ext_native.rs`、`extensions/src/Oreo.Extensions.Generators/OreoExtensionGenerator.cs`、`extensions/samples/{TypeOnlyDemo,Pack.TypeBindingOnly}`、`build-and-test.ps1`、`test-engine.ps1`、`artifacts/engine-full-test.log`、`DEVIATIONS.md` Round 23 |
| Round 24 | D9 snapshot layout 迁移 0x990D_9F3C→0xA070_B1DF（旧布局 absent_fields 补 `SuperWeaponInstance.generation`）；SuperWeapon generation（grant/re-grant 递增、Hook 13 payload/SDK Generation、句柄 `(gen<<48)|...`）；新增 `grant_generation_increments_only_when_regranted`；基线 6483/11/605；Pack.All 26；build-and-test 8 packs 全绿 | `Oreo/src/sim/snapshot/migration.rs`、`Oreo/src/sim/superweapon/{mod,fire}.rs`、`Oreo/src/sim/ext_native.rs`、`extensions/src/Oreo.Extensions.Sdk/Abi.cs`、`OreoExtensionGenerator.cs`、`ScriptsDemo/ScriptDemoComponent.cs`、`ext-native/src/bin/ext_probe.rs`、`artifacts/engine-full-test.log`、`DEVIATIONS.md` Round 24 |
| Round 25 | 新增 `superweapon_generation_previous_layout_omits_field`（generation=2 当前快照→前布局省略 generation→解码默认 0）与 `set_generation_for_test`；基线 6484/11/605；Pack.All 26 | `Oreo/src/sim/snapshot/migration.rs`、`Oreo/src/sim/superweapon/mod.rs`、`artifacts/engine-full-test.log`、`DEVIATIONS.md` Round 25 |
| Round 26 | `SuperWeaponScript` 支付 `7*Launches`；扩展 `superweapon_script_instance_launch` 验证 gen0 复用 +21、gen1 新句柄新实例 +28（旧句柄会 +42）；基线 6484/11/605；Pack.All 26；build-and-test 8 packs 全绿 | `extensions/samples/ScriptsDemo/ScriptDemoComponent.cs`、`Oreo/src/sim/ext_native.rs`、`artifacts/engine-full-test.log`、`DEVIATIONS.md` Round 26 |
| Round 27 | Convert/Owner 纳入 `script_snapshot_replay_with_type_binding`：两辆 lifecycle tank → 快照前 Russian +4/American +35，tick3 +44/+35；restore state2/credits +4/+35，重放 state3 相等；基线 6484/11/605；Pack.All 26 | `Oreo/src/sim/ext_native.rs`、`artifacts/engine-full-test.log`、`DEVIATIONS.md` Round 27 |
| Round 28 | Remove 生命周期纳入 `script_snapshot_replay_with_type_binding`：(4,4) OnRemove +5 → 快照前 Russian +9/American +35，tick3 +49/+35；restore state2/+9/+35，重放 state3 相等；基线 6484/11/605；Pack.All 26 | `Oreo/src/sim/ext_native.rs`、`artifacts/engine-full-test.log`、`DEVIATIONS.md` Round 28 |
| Round 29 | 重建 release bench-runner（6m14s）并刷新 `bench-scripts`：16→48 units 61.2→136.5 µs/tick，state 1059→2339B，save 14.33→33.29 µs；未改代码/测试；基线 6484/11/605 | `artifacts/bench-scripts.txt`、`artifacts/bench-runner`、`DEVIATIONS.md` Round 29 |
| Round 30 | `script_snapshot_replay_with_type_binding` 超级武器 generation=1 持久化断言（restore 后 generation==1，句柄/state/credits 一致）；基线 6484/11/605；Pack.All 26 | `Oreo/src/sim/ext_native.rs`、`artifacts/engine-full-test.log`、`DEVIATIONS.md` Round 30 |
| Round 31 | `specs/api/oreo-ext-api-v0.json` 同步 Hook 13 `generation:u64` 与 optional `oreo_ext_accepts_subject` 说明；`build-and-test.ps1` 校验通过；未改代码/测试，基线 6484/11/605 | `specs/api/oreo-ext-api-v0.json`、`DEVIATIONS.md` Round 31 |
| Round 32 | `package-selfcontained.ps1` 复验通过（SELF-CONTAINED CORECLR LAYOUT PASSED，552B state/determinism）；检查 Releases 仅安装包无源码资产，D19 仍 ENV；未改代码/测试，基线 6484/11/605 | `artifacts/dist/OreoSampleCoreClrSelfContained`、`DEVIATIONS.md` Round 32 |
| Round 33 | 生成器 `OreoManagedEntry.AcceptsSubject` + CoreClrHost 探针断言 FrameEnd 接受；build-and-test 全绿（CORECLR PROBES PASSED）；test-engine 全绿 6484/11/605；未改 ABI/计数 | `OreoExtensionGenerator.cs`、`CoreClrHost/Program.cs`、`artifacts/engine-full-test.log`、`DEVIATIONS.md` Round 33 |
| Round 34 | 原生 CoreCLR bridge 可选转发 `OreoExtAcceptsSubject` → `oreo_ext_accepts_subject`（多 pack 聚合、旧 pack fallback）；build-and-test 全绿；test-engine 全绿 6484/11/605；未改 ABI/计数 | `ext-coreclr-bridge/src/lib.rs`、`artifacts/engine-full-test.log`、`DEVIATIONS.md` Round 34 |
| Round 35 | Round 34 更新 bridge 后重跑 `package-selfcontained.ps1`：SELF-CONTAINED CORECLR LAYOUT PASSED，bundle runtime 10.0.16，三处 bridge SHA-256 一致（B74BBFD7...）；未改代码/测试，基线 6484/11/605 | `artifacts/dist/OreoSampleCoreClrSelfContained`、`DEVIATIONS.md` Round 35 |
| Round 36 | 重跑 `bench-gating.ps1`：none 32.39ms / frame-only 31.96ms / techno-update 63.98ms；清理 NIGHTLY D18 当前剩余项中已完成文案；未改代码/测试，基线 6484/11/605 | `artifacts/bench-gating.txt`、`NIGHTLY-ACCEPTANCE.md`、`DEVIATIONS.md` Round 36 |
| Round 37 | `ext-coreclr-bridge` 新增 3 个 `accepts_subject` 聚合/fallback Rust 单测并接入 `build-and-test.ps1`（3 passed）；bridge/probe 全绿；未改 core/C#/ABI/计数 | `ext-coreclr-bridge/src/lib.rs`、`build-and-test.ps1`、`DEVIATIONS.md` Round 37 |
| Round 38 | 跨文档/产物一致性审计：最终 `build-and-test` 全绿 + `test-engine -Full` 全绿（6484/11/605，7100 total）；确认 D3/D4/D19 ENV、D20 产品确认、混合 pack 语义为仅余记录项 | `artifacts/engine-full-test.log`、`DEVIATIONS.md` Round 38、`NIGHTLY-ACCEPTANCE.md`、`PROGRESS.md` |
| Round 39 | 基准统一为 release：`bench-gating.ps1` 切换 `cargo test --release` 并复测 none 2.28ms / frame-only 1.24ms / techno-update 1.47ms；README 增加 range/scope 说明并采用 NativeAOT 17.85ms 长跑记录；NIGHTLY/规格同步 | `bench-gating.ps1`、`README.md`、`NIGHTLY-ACCEPTANCE.md`、`specs/`、`DEVIATIONS.md` Round 39 |
| Round 40 | 核查 `bench-backends` 构建口径：runner/packs/Rust 模块为 release，但 CoreCLR bridge 原为 debug；将 `build-and-test.ps1`/`bench-backends.ps1` 改为 release bridge 并重跑长跑（NativeAOT 17.47ms / Rust-native 18.15 / CoreCLR 19.83 / TS 38.80 / Rust wasm 40.56 / Lua 80.63）；README/NIGHTLY 更新并注明 Lua/TS 预构建限制 | `build-and-test.ps1`、`bench-backends.ps1`、`README.md`、`NIGHTLY-ACCEPTANCE.md`、`DEVIATIONS.md` Round 40 |
| Round 41 | 显式 `[OreoGlobal]` 契约：SDK 新属性、生成器 OREO001 强制 subject hook 显式 scope、接收表/runtime skip 仅按显式声明；样例迁移；`build-and-test` 与全量回归通过（6484/11/605） |
| Round 42 | D20 1C：读真值/无 overlay/写 admitted receipt/FIFO 安全点 drain；移除 staged 投影与 provisional token；迁移 probes/tests/docs；`build-and-test` 与 `test-engine -Full` 全绿（6484/11/605） | `Oreo/src/sim/ext_native.rs`；`extensions/samples/ActionProbeDemo/*`、`TechnoOnlyDemo/SafeDispatchProbeComponent.cs`、`Oreo.Extensions.Sdk/Component.cs`、`specs/api/*`、`test-engine.ps1`、`DEVIATIONS.md` Round 42 | `extensions/src/Oreo.Extensions.Sdk/{Attributes,Component}.cs`、`OreoExtensionGenerator.cs`、`extensions/samples/**`、`specs/api/README.md`、`specs/api/oreo-ext-api-v0.json`、`DEVIATIONS.md` Round 41 |

## 当前验证证据（Round 40）

- `build-and-test.ps1` → `ALL BUILD AND PROBE CHECKS PASSED`（7 个 NativeAOT 包；ABI 80；schema 21 Hook + deferred 2/3；CoreCLR/bridge/多 pack）
- `test-engine.ps1 -Full` → `ENGINE REGRESSION CHECKS PASSED`
  - Pack.All 26 passed；Scripts 专项 9；type-binding 1；runtime-skip 1；manifest/ActionProbe/FrameOnly/Mods/safe/decision 各通过
  - 全量 **6484 passed / 11 known baseline failed / 605 ignored**（`artifacts/engine-full-test.log`）
- `package-selfcontained.ps1` → `SELF-CONTAINED CORECLR LAYOUT PASSED`
- `bench-scripts.ps1`（release，Round 29 刷新，ScriptsDemo 16→48 MTNK）：tick **61.2→136.5 µs/tick**；state **1059→2339 B**；单次保存边界 **14.33→33.29 µs**（`artifacts/bench-scripts.txt`；共享环境单次测量波动，无结构性回退）
- `bench-backends.ps1` 长跑（16 MTNK × 300 tick，release runner/packs 与 release CoreCLR bridge；Lua/TS wasm 为本地预构建模块）：NativeAOT 17.47ms / Rust-native 18.15ms / CoreCLR 19.83ms / TS wasm 38.80ms / Rust wasm 40.56ms / Lua 80.63ms（`artifacts/bench-backends.txt`）
- `bench-gating.ps1`（release test profile，48 MTNK × 12 tick，2 轮取 min，仅门控验证；Round 39 刷新）：none 2.28ms / frame-only 1.24ms / techno-update 1.47ms（`artifacts/bench-gating.txt`；毫秒差异不作性能排序）

## 当前未完成 / 待决策

- **D20**：用户已确认采用 **1C（deferred-command、真值读取、无 overlay）**（Round 42，CLOSED）；剩余仅真实环境/其他范围项。
- **D18 剩余**：真实零售/完整对局场景脚本恢复（混合 pack 语义已由 Round 41 显式 `OreoGlobal` 契约确定）。Projectile 已纳入 snapshot 切片（Round 16）；最小引擎辅助类型过滤已落地（Round 17）；Techno/Anim/Bullet Hooks 6/7/8/9/10/11 类型哈希已扩展（Round 21/22）；runtime 级类型跳过已实现（Round 23）；SuperWeapon generation + D9 layout 迁移已落地（Round 24）；generation>0 脚本句柄分离已单测覆盖（Round 26）；Convert/Owner 已纳入 GameSnapshot 恢复/重放切片（Round 27）；Remove 生命周期已纳入快照恢复/重放（Round 28）；generation=1 随 GameSnapshot 恢复断言已加入（Round 30）；原生 CoreCLR bridge 可选导出转发已落地（Round 34）。
- **D19**：Hook 2/3 仍缺 engine callsite；Round 18–20 补齐 i18n、Unifont、36 个 wgsl 与 6 个跨分支资产；client `cargo check` 仍有 48 条 missing-asset 错误（清单 `docs/acceptance-history/d19-client-missing-assets.txt`；剩余 fxaa/smaa/reshade 等不在上游公开分支，属快照/fork 缺失资产）；保持 PARTIAL/ENV。
- **D3/D4**：真实零售资产/完整对局与 11 个已知基线失败（ENV）；合成快照的 logic membership/完整 state hash 限制归 D3/D4，不混入扩展层结论。
- **D1/D12**：真实 Oreo `[VeraUI]`/GPU/输入接入仍 OPEN；当前 UI 是 SDK/headless 原型。
- **D17**：已确认项目名即 **Oreo**（2026-12-18）；现有 `OreoExtension`/`OreoTypeBinding`/`OreoScript`/`ScriptManager`/`OreoExtAcceptsSubject` 等 `Oreo*` 公共命名正式保留，不做迁移，命名不再限制新增公共 API。

## 说明

- `I:\vera` 现为 `Oreo.Extensions.Sharp` git 仓库（main），`I:\vera\Oreo` 为独立 fork 仓库（feature-charptext）；历史快照阶段的未提交说明已过时。
- 进度体现在上述源码、测试、`specs/`、`artifacts/` 文件时间戳与日志中；本轮修改记录见 `DEVIATIONS.md` 末尾 Round 12–15。



























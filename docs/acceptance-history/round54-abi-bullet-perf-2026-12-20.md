# Round 54：ABI 单一源完全收口 + 真实战斗 Bullet 自动宿主 + Anim/Bullet 性能实测

日期：2026-12-19 / 2026-12-20
结论：Rust/C# 两侧的跨 ABI 类型、常量、函数指针别名与布局断言全部来自 `specs/abi/native-abi.v1.json`，手写 ABI 定义只剩测试用独立 cdylib 夹具镜像与少量 impl 胶水；真实零售战斗场景中 **Bullet 自动宿主**已实际触发并由 NativeAOT/CoreCLR 确定性复现；Anim/Bullet 门控性能从估算升级为 33 组 release 实测（详见 `docs/acceptance-history/perf-anim-r54-2026-12-19.md`）。

## 1. ABI 单一源完全收口（承接 Round53 残留）

- **Rust 函数指针 type alias 改为生成**：schema 新增 `rust_aliases`（11 个函数指针签名）。生成器为每个 crate 生成：
  - `ext-native/src/abi_layout_generated.rs`：11 个 `pub type Oreo*Fn = ...`；
  - `ext-coreclr-bridge/src/abi_layout_generated.rs`：同 11 个；
  - `Oreo/src/sim/abi_layout_generated.rs`：11 个私有 `type *Fn = ...`（含 `StateWriteFn`）。
  - 删除三处手写 alias 共 32 段（root 11、bridge 11、Oreo 10；Oreo 的 `StateWriteFn` 原为内联签名，现也由生成 alias 提供）。
- **loader crate 生成全部 19 个 wire struct**：`rust_codegen.public_all_crates = ["ext-native"]`，root `abi_layout_generated.rs` 从仅 5 个核心 struct 扩为全部 19 个（公字段；结果 struct 合并 `Default` derive），供 `ext_probe` 复用。
- **`ext_probe.rs` 去重**：删除 14 个私有 payload/result 手写 struct 定义；改为 `use oreo_ext_native::{...}` 生成的 14 个类型；把 `ProjectileFrameResult` 的探针视图字段 `vx/vy/vz/px/py/pz` 统一为生成名 `velocity_x/y/z`、`position_x/y/z`；将原 inherent `impl LaunchPayload::legacy`、external `impl Default for LaunchResult` 改为本地 helper 函数 `legacy_launch_payload`/`empty_launch_result`（不违反 orphan rule）；`cargo check --all-targets`、`cargo test --offline`（7+7+6）全部通过。
- **最新生成物统计**：
  - Rust struct 定义：root **19**、bridge **5**、Oreo **19** = **43 个生成 struct 实例**；
  - Rust 断言：root **137**（19 size + 118 offset）、bridge **46**（5 + 41）、Oreo **137**（19 + 118）= **320 条（43 size + 277 offset）**；
  - Rust 函数指针 alias：root 11 + bridge 11 + Oreo 11 = 33 个生成实例；
  - C#：`extensions/src/Oreo.Extensions.Sdk.Raw/Raw/Abi.g.cs` 41 struct / 1 enum / 3 常量类 83 IDs / `OreoRawEncoding` / `OreoRawAbiLayout.Verify()` 不变。
- **仍有手写（透明记录）**：`ext-native/tests/loader_fixtures.rs` 中为“独立 rustc 编译的 cdylib 负向夹具”内嵌的 2 个 ABI mirror（测试专用，自带 size 断言，无法直接引用 loader crate 类型）；`impl Default for OreoHookCall`、`impl OreoHostApi::new` 与 loader/host/bridge 业务逻辑/测试。`specs/abi/README.md` 已更新到 Round54 状态。

## 2. 真实零售战斗 Bullet 自动宿主（E2E 从 Anim 扩到 Bullet）

- `ext-e2e` 新增 `--opponents N`（0..=10，真实 AI 对手 `battle_session`；按 Russia/America/France/Iraq 轮转、Normal 难度），并支持与 `--mod-dir` 组合；`headless_scenario` 新增 `load_with_mod_folder_and_opponents_for_tooling`。
- `e2e-headless.ps1` 新增 **BULLET AUTO-HOST** 真实战斗场景：
  - 提取真实 retail `rulesmd.ini`/`artmd.ini`；从武器 `Projectile=` 引用解析出全部 **54** 个 canonical projectile section（header 可带尾部 `;` 注释），在每个 section 后追加 `Scripts=Alpha,Beta`；artmd 保持原样（不挂 Anim 脚本）；无任何 Techno Scripts=；
  - Round47 pack（NativeAOT / CoreCLR），真实 `2peaks.map`，`--opponents 3 --ticks 1500`；
  - **unmodified-retail control（同 opponents/ticks、无 overlay、Round47 加载）**：Player delta **0**，hash `2afb82bfaabb0a04`；
  - **Bullet overlay**：真实 AI 战斗发射真实 projectile，自动宿主挂载 Alpha/Beta 并完成 attach/update/remove；NativeAOT 与 CoreCLR 均 **Player delta +10752**、`final_hash=5161249cbe0bd82c`、end `ext_state_len=197` / FNV `88bad5e5f81bada5`；NativeAOT 二连跑结果完全一致、CoreCLR 完全一致。
  - 说明：tick 1500 时没有仍在活动的 Bullet，自动宿主 trailer 已回到 header-only 197B；Player credits 精确编码已完成的生命周期计费（10752），因此不能把“end state 197B”误解为未挂载；中间 tick（如 1000→1500）Player 从 0 增至 10752 且 hash 变化，control 始终为 0。
  - `e2e-headless.ps1` 实跑输出：
    `e2e-headless: BULLET AUTO-HOST PASS projectile_sections=54 opponents=3 ticks=1500 player_delta=10752 hash=5161249cbe0bd82c end_state_len=197 end_state_fnv=88bad5e5f81bada5` → `HEADLESS REAL-DATA E2E PASSED`（`artifacts/round54-e2e-headless.log`）。
- **SuperWeapon 真实触发仍未达成**：用修正后的全部 12 个 `[SuperWeaponTypes]` 类型 overlay（`Scripts=Alpha,Beta`），`--opponents 3 --ticks 8000`（约 24.8s 运行）Player delta 仍 0、end state 197B/hash `3b46c331bca6af1f`；该 2peaks 匹配中 AI 未在 8000 ticks 内发射真实超武（非门控失效；合成 `script_categories_auto_host` 的 SlTracker 断言仍覆盖）。后续可用预置超武/更快充能地图或驱动真实超武发射继续。

## 3. Anim/Bullet 性能实测（33 组 release 矩阵）

完整报告与限制：`docs/acceptance-history/perf-anim-r54-2026-12-19.md`（raw logs `artifacts/perf-anim-r54/logs/`、`parsed-results.txt/.csv`、`REPORT.md`）。测量环境：release test profile，Windows x64，NativeAOT `Pack.ScriptsCategories`，32×32 合成 arena，12 warm-up + 5×60 ticks（中位 ms/tick）；脚本挂载数与 credits 与 `AnimTracker`(+1/+10/+100)、`BulletTracker`(+2/+20/+200) 精确核对。

| 场景（1,000 objects） | total ms/tick (median) | 相对 stock none | 实际挂载 |
|---|---:|---:|---:|
| stock none – Anim | 0.11074 | — | 0 |
| gated scripts, Anim 0% scripted | 0.17772 | **+0.0670 ms/frame = 0.0670 µs/Anim** | 0（empty trailer 119B） |
| gated scripts, Anim 10% / 50% / 100% | 0.23212 / 0.42814 / 0.67320 | vs 0%: +0.0544 / +0.2504 / +0.4955 ms → **0.50–0.54 µs/scripted Anim** | 100 / 500 / 1,000 |
| naive accept-all（test-local direct dispatch，无引擎门控） – Anim 1,000 | 0.35433 | 比 gated 0% 多 **+0.1766 ms/frame** | — |
| stock none – Bullet | 0.38031 | — | 0 |
| gated scripts, Bullet 0% scripted | 0.46895 | **+0.0886 ms/frame = 0.0886 µs/Bullet** | 0 |
| gated scripts, Bullet 10% / 50% / 100% | 0.55326 / 0.77641 / 1.02208 | vs 0%: +0.0843 / +0.3075 / +0.5531 ms → **0.55–0.84 µs/scripted Bullet** | 100 / 500 / 1,000 |
| naive accept-all – Bullet 1,000 | 0.65898 | 比 gated 0% 多 **+0.1900 ms/frame** | — |
| churn：100 scripted births/tick，约 500 live，13,500 births / 67,500 updates | 0.6606（none stock 0.2369） | **+0.424 ms/tick ≈ 4.24 µs/scripted birth**（含整个生命周期）；final attached 0、credits 精确 2,038,500 | 见报告 |
| tanks：48 MTNK | none 0.09809 / frameonly 0.10950 / scripts-categories 0.13345 ms/tick | 样本 driver 绑低 Hook 6，噪声/混杂，仅参考 | — |

解读：
- **无脚本 Anim/Bullet**：门控后成本约 **0.067 µs/Anim/frame、0.089 µs/Bullet/frame**（1,000 个合计 +0.067/+0.089 ms/frame），且验证 0 挂载/0 credits；远小于 naive accept-all 的 +0.18/+0.19 ms/frame，说明 Round49 门控确实把“高频生成/销毁但无脚本”的影响压到很小。
- **脚本化对象**：约 **0.5–0.55 µs/scripted Anim/frame**、0.55–0.84 µs/scripted Bullet/frame（含每帧一次 Host AddMoney 的 `AnimTracker`/`BulletTracker` 较重上界）；1,000 Anim 100% = 0.673 ms/frame，仍在 1.5 ms warn/3 ms 预算内。高频创建销毁（churn 100 births/tick）时脚本化增量约 **+0.42 ms/tick ≈ 4.2 µs/出生实例**（attach/update/remove 完整生命周期）；若每帧成百上千个 Anim 都挂脚本，这是可测量开销，但可控。
- **边界/未测**：没有插桩 managed allocation 字节、GC 次数、托管入口/FFI 计数（未宣称零分配）；naive 基线使用当前已优化 pack 的 test-local 直接 dispatch，不是旧未门控实现；permissive `Pack.Projectile` 对比因缺 auto-host state trailer 被放弃；FrameEnd sweep 未单独隔离；T5/T6/T8 见报告 verdict（T1–T4/T7 EVIDENCE/PASS，T6/T8 MISSING；未做真实零售战斗密度下的 Anim 性能，仅合成 arena）。没有生产引擎/SDK 改动。

## 4. 评审新增项（尚未实现，记录下一轮）

外部评审追加 §16/§17（已随本轮保留提交）：
- **§16 `OreoObjectExtension`（Ares/Phobos `TechnoExt` 式每对象自动扩展字段）**：`[OreoObjectExtension(Owner=Techno)] public partial class UnitCounterExt { [SaveField] long Counter; ... }`，SDK/生成器提供 per-category/per-handle store、自动拥有/清理、扩展类 Hook 接入自动 relay（无需驱动组件/INI `Scripts=`）、`[SaveField]` 自动序列化与确定性排序、OEX1/state hash/GameSnapshot、NativeAOT/CoreCLR 一致；不新增 Rust 引擎每 mod 字段。与 `OreoScript`（可选 DP 脚本）共存。当前 SDK 未实现，列为下一项 SDK 体验债（优先级与 ABI 生成/Raw 收口同级）。
- **§17 强类型 INI 读取 `[OreoTypeExtension]`/`[OreoIni]`**：类型级静态配置（`AuraRange`/`Enabled` 等），支持默认值/范围校验、`$Include/$Inherits` 与 mod/地图/模式最终合并值、无反射 AOT 解析缓存、类型转换后新类型配置、联机身份一致；建议引擎增加通用 extension metadata 保留/读取通道（不改每 mod 字段），或零引擎改动的构建时配置表过渡。当前未实现。

## 5. 验证

- `python tools\abi_gen\abi_gen.py --check` → PASS（320 断言/生成物一致 + append-only lock OK）。
- `cargo check`：`ext-native --all-targets`、`ext-coreclr-bridge --all-targets`、`Oreo vera20k-core --lib` 全部 PASS；`ext-native cargo test --offline` → 7+7+6 全部通过。
- `build-and-test.ps1` → **`ALL BUILD AND PROBE CHECKS PASSED`**（含 ABI 生成门禁、14 NativeAOT packs、CoreCLR packs、bridge 13、ext-native 7+7+6、UI 116/0；`artifacts/round54-build-and-test.log`）。
- `test-engine.ps1 -Full` → **`ENGINE REGRESSION CHECKS PASSED`**：**6510 passed / 11 WAIVED known baseline failed / 605 ignored = 7126 total**（比 Round53 多 1 个通过 = 新增 env-gated `anim_gating_perf_probe` 未设环境时立即返回并计通过；`artifacts/round54-test-engine.log` 含 `anim_gating_perf_probe ... ok`，无新增失败）。
- `e2e-headless.ps1`（重建 `ext-e2e` 后实跑）→ **`HEADLESS REAL-DATA E2E PASSED`**：含 E2EProbe（Neutral +1020、双后端 `e2fd2fc66386926b`）、Anim auto-host（1,582 sections、Player +10854、hash `06979cd2b477ec0a`、state 971B/`6d20ad6c08b635b8`）与 Bullet auto-host（54 sections、opponents3/1500 ticks、Player +10752、hash `5161249cbe0bd82c`、state 197B/`88bad5e5f81bada5`）（`artifacts/round54-e2e-headless.log`）。
- 性能实测：`bench-anim-scripts.ps1` 全 33 cells 完成（release NativeAOT，日志 `artifacts/perf-anim-r54/`）；无生产代码改动。

## 6. 下一步

- 实现评审 §16 `OreoObjectExtension`（per-object 扩展数据/自动 store/自动序列化）与 §17 `[OreoTypeExtension]`/`[OreoIni]` 强类型 INI 配置；这是当前最高优先级 SDK 体验/能力债。
- 真实 SuperWeapon auto-host 触发（换预置超武/快速充能场景或驱动真实发射）。
- 真实零售战斗密度下的 Anim 性能（测量布局与合成 arena 的差异）；heavier script / CoreCLR 后端的额外开销、分配/GC 插桩。
- raw 探针物理集中到 `extensions/tests/raw`；Shield 固定格 `PlayAnimation` typed API 是否补充；`loader_fixtures.rs` 夹具 ABI mirror 由生成器提供。
- D6/D8/D7 默认项、F2/F4 QA 遗留、集成游戏本体 UI/渲染/输入 Phase B（D19 表现层资产阻塞）。

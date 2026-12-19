# Round 53：Rust wire struct 定义本体代码生成 + DamageDemo typed 迁移收口

日期：2026-12-19
结论：Round52 中“Rust wire struct 定义仍手写、仅由 229 条断言锁定”的缺口已关闭——三个 Rust crate 的 19/5/5 个 wire struct 定义现在与 C# 一样由 `specs/abi/native-abi.v1.json` 经 `tools/abi_gen/abi_gen.py` 生成，手写副本已删除；生成定义 + 229 条 size/offset 断言在三处 `cargo check` 与全量 Rust 测试中通过。业务样例 `DamageDemo/ShieldComponent.cs` 完成 typed 迁移（raw Try* 45→1），fake host 的 Rank 契约一并修正，`build-and-test` 与全量 `test-engine` 均通过。

## 1. Rust ABI 定义本体生成（关闭 Round52 最大残留）

- 生成器扩展 `emit_rust`：按 schema 的 `rust_layout` + `rust_codegen` 元数据生成 Rust wire struct 定义 + 断言，不再引用手写定义。
  - `ext-native/src/abi_layout_generated.rs`：5 个核心 ABI struct（`pub` 字段，`#[derive(Debug, Clone, Copy)]`）+ 46 条断言；
  - `ext-coreclr-bridge/src/abi_layout_generated.rs`：同上 5 个 + 46 条断言；
  - `Oreo/src/sim/abi_layout_generated.rs`：全部 **19** 个 Rust wire struct（引擎侧私有字段、core 结构 `Clone, Copy`、Result 结构 `Default`）+ 137 条断言；`LaunchResult.points: [i64; 48]`、`OreoStateWriter.write`、`OreoHostApi` 函数指针别名等均由 schema 字段生成。
  - 合计：**29 个生成 struct 定义实例（19+5+5）、229 条断言（29 size + 200 offset）**。
- 手写定义已删除：`ext-native/src/lib.rs` 5 个、`ext-coreclr-bridge/src/lib.rs` 5 个、`Oreo/src/sim/ext_native.rs` 19 个（共 29 个手写 struct、约 330 行）；保留手写的只有 Rust 函数指针 type alias（`FrameFn`/`OreoFrameFn` 等）、`impl Default for OreoHookCall`、`impl OreoHostApi::new` 及 loader/host/bridge 业务逻辑与测试。
- 验证：`python tools\abi_gen\abi_gen.py --check` PASS；`ext-native cargo check --offline`、`ext-coreclr-bridge cargo check --offline`、`cargo check -p vera20k-core --lib --offline` 全部 Finished；全量 Rust 测试通过（见 §4）。
- 新增 `specs/abi/README.md`：说明 schema 内容、生成命令、生成物清单、手写语义层边界、Raw 隔离与新增字段流程。
- 仍存：`ext-native/src/bin/ext_probe.rs` 的 14 个私有 payload/result 重复定义未迁移（它们的字段名/视图与引擎侧不同，属于独立 probe 结构；后续可复用生成定义并做视图适配）。

## 2. DamageDemo/ShieldComponent typed 迁移（agent `damage-typed-r53`）

- 迁移范围仅 `extensions/samples/DamageDemo/ShieldComponent.cs`；`DamageDemo.csproj` Release 0 warning/0 error。
- 审计结果：
  - `Try*` 调用 **45 → 1**；`OreoProperty.*` **→ 0**；`OreoAction.*` **19 → 1**；packed hex **9 → 0**（modifier 值改为十进制 `65536`）。
  - 唯一保留的 raw 调用是 `TryAction(OreoAction.SpawnAnim, MapCell.At(10,10).PackedReference, 0)`：typed `Techno.PlayAnimation` 只能以目标自身格子为目标，而 Shield 探针要求固定 cell (10,10)；保留 raw action 以维持真实/fake host 的 `SpawnAnimActions` 与日志，目标仍由 typed `MapCell.At` 生成。
  - 读取（Health/Ammo/Rank/Owner/Strength/HealthPercent/X/Y/Z/Mission/Cloaked/Type/Target/Cell）全部改 typed 属性；写（Health/Ammo/HealthPercent/Mission/Rank/Owner）改 typed setter；动作（Heal/AddMoney/SetMission/Remove/Log/SetOwner/Damage/Kill/Teleport/DetonateWarhead/Convert/FireWeapon/AttachAnim/AllowType/LaunchSuperWeapon/CreateObject/SetVar/Modify）改 typed verbs；refusal 用 `try/catch (InvalidOperationException)` 保持旧控制流（拒绝时不计数/不写日志）。
- **行为差异（必须如实记录；现有测试全部通过，但并非字节级日志等价）**：
  - typed 的 Owner/Mission/Modify 是 queued 1C 命令，旧 raw 的 SetOwner(1017)/SetMission(1009)/Modify(1022) 是立即 action；同一 callback 内读回与 drain 后效果/时序改变（Remove 之后的 queued 命令可能因目标已移除被跳过）。开发/探针日志中的 `owner=1`（House index）、`set owner read=0`、`cell=(0,3)` 等与旧 raw packed 数值不同；真实引擎最终状态/计数/credits 断言由全量测试覆盖并通过。
  - `Log` action 改 `context.Log`，Shield 不再调用 Host Action 1034（`Host action Log value=7` 行消失；Shield 自己的日志保留；ActionProbe/TechnoOnly 仍覆盖 1034）。
  - Heal/AddMoney/SetMission 日志不再显示 action receipt，改显示权威 typed 值/请求值；`Ammo=40` 在无 ammo store 的 fake host 上仍静默跳过。
  - `Modify` 不再暴露 positive handle 回执，回调日志以 typed Modify 未抛异常为准（真实引擎/fake host 成功时均产生 positive handle）。
  - `SetMission`/`SetOwner`/`Modify` 分别保留两次 typed 调用以维持原有 action 计数与日志行数。
- **fake host Rank 契约修复**：typed `VeterancyRank` 合法值为 0/100/200，而 `ext-native/src/bin/ext_probe.rs` 与 `extensions/samples/CoreClrHost/Program.cs` 的 fake rank 原为 `3` 且 host_set 直接存 raw code，导致 `Techno.Rank` getter 抛异常、Shield state 块被跳过（StateReads 0）。已把 fake host 改为存 rank code（初始 0）并在 host_get 暴露 `code * 100`，host_set 存 0/1/2；`build-and-test` 实测 CoreClrHost 输出恢复 `ShieldComponent state mission=2 ammo=30 rank=0 cloaked=1` 与 `ShieldComponent set rank=2 read=200`，`ALL BUILD AND PROBE CHECKS PASSED`。
- **迁移后统计**：raw `Try*` 全仓（含 SDK 内部与 raw 探针）**101 处/21 文件**（Round52 为 145/21；其中 SDK 内部 18 处、业务/探针 samples 83 处）；samples packed hex **37 处/18 文件**（Round52 46/19）。剩余全部是显式 raw 探针（ActionProbeDemo、TechnoOnlyDemo、ScriptsDemo/Z*、TypeOnlyDemo、CoreClrHost）与 Shield 固定格 SpawnAnim 这一处；`DamageDemo` 业务逻辑已 typed 化。raw 探针尚未物理移到 `extensions/tests/raw`，继续为已知残留。

## 3. 新增/变更文件

- 生成/代码：`tools/abi_gen/abi_gen.py`（Rust struct 代码生成）、`specs/abi/native-abi.v1.json`（`rust_codegen` 元数据）、`specs/abi/README.md`、三个 `abi_layout_generated.rs`、删除三处手写 Rust struct 定义、`ext-native/src/bin/ext_probe.rs`、`extensions/samples/CoreClrHost/Program.cs`（fake Rank）、`extensions/samples/DamageDemo/ShieldComponent.cs`。
- 文档：本报告、README/DEVIATIONS/NIGHTLY/PROGRESS 更新；`specs/abi/README.md`。

## 4. 验证

- `python tools\abi_gen\abi_gen.py --check` → PASS。
- 三处 `cargo check` → PASS（生成 Rust struct 定义 + 229 断言编译期通过）。
- `build-and-test.ps1` → **`ALL BUILD AND PROBE CHECKS PASSED`**（含 ABI 生成门禁、14 NativeAOT packs、CoreCLR packs、bridge 13、ext-native 7+7+6、UI 116/0；`artifacts/round53-build-and-test.log`）；CoreClrHost 输出含恢复的 Shield state/rank readback 行。
- `test-engine.ps1 -Full`（生成 Rust 定义 + 迁移后的 Damage packs）→ **`ENGINE REGRESSION CHECKS PASSED`**：**6509 passed / 11 WAIVED known baseline failed / 605 ignored = 7125 total**，无新增失败（`artifacts/round53-test-engine.log`）。
- `e2e-headless.ps1`：在 Round53 最终生成 struct 上重建 `ext-e2e`（13m11s）后重跑 → **`HEADLESS REAL-DATA E2E PASSED`**：E2EProbe baseline `6773501a7608993b`、NativeAOT/CoreCLR 均 `e2fd2fc66386926b`/state 117B `1ac674681091b81f`/Neutral +1020；Anim auto-host `ANIM AUTO-HOST PASS patched_art_sections=1582 player_delta=10854 neutral_delta=73 anim_hash=06979cd2b477ec0a anim_ext_state_len=971 anim_ext_state_fnv=6d20ad6c08b635b8`（`artifacts/round53-e2e-headless.log`）。

## 5. 下一步

- **范围对齐（评审 §15，2026-12-19 同步）**：扩展层发布形态是集成的游戏本体（Oreo fork + C# 扩展）；外挂启动器 ClientApp/BlazorCncnetClient 是分离程序，不在扩展层接入或 E2E 范围内。D1/D12（接入游戏本体已有 UI/布局/节点/渲染/输入）仍是必需能力，当前 VUI1/UiHeadless 116 项是 headless 协议自检，尚未接入真实游戏本体 `[VeraUI]`/HudPaint/GPU/输入；真实 GUI E2E 仅指集成后游戏本体内 UI/渲染/输入的真实运行验证，仍受 D19 表现层源资产阻塞。本报告所说 GUI/GPU 均按此口径。
- 把 raw 探针集中到 `extensions/tests/raw`（或明确命名空间/文档分区）；DamageDemo 固定格 SpawnAnim 是否提供 typed 固定格 API 可另议（当前保留 1 处 raw 并文档化）。
- `ext_probe.rs` 私有重复 payload/result 定义改用生成定义。
- Anim/Bullet 门控性能实测 T1–T8；真实 Bullet/SW auto-host 触发；D6/D8/D7 默认项；F2/F4 QA 遗留。
- Rust 函数指针 type alias 也由 schema 生成（当前手写别名但 struct 布局与断言全部生成）。

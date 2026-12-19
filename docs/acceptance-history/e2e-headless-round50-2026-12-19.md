# Round 50：真实零售数据 headless core E2E 已落地

日期：2026-12-19
结论：**缺的 48 条 client 编译期资产不阻塞真实零售数据的扩展层 E2E。** 已新增 `ext-e2e`（`vera20k-core`）和 `e2e-headless.ps1`，用真实 Full-Win64 `Game\Data` MIX 归档、真实地图 `2peaks.map`、真实规则/ART 和真实逻辑帧，验证 NativeAOT 与 CoreCLR 两种 pack 均加载并执行；两者 final hash、扩展状态字节、真实 house credits 完全一致。

## 新增内容

- **`I:\vera\Oreo\src\bin\ext-e2e.rs`**（`vera20k-core` bin，`Cargo.toml` 已登记）：
  - 通过 `headless_scenario::load(retail_dir, map, seed)` 使用生产 headless 漏斗：`AssetManager::new(..., STOCK_DIGITAL)` 打开零售 MIX、解析真实 rules/art/CSF、加载真实地图并构造真实 `Simulation`；
  - 通过 `SimRuntime::advance_frame_for_tooling(&[], SIM_TICK_MS)` 推进真实逻辑帧；
  - 单行 JSON 输出：`loaded_runtime`、`capabilities`、`binds_*`、`entities_at_load/entities`、各真实 house 的 `house_credits` / `house_credit_deltas`、`final_hash`、`ext_state_len`、`ext_state_fnv`、`load_ms`/`tick_ms`、`tick`/`binary_frame`。
- **`I:\vera\e2e-headless.ps1`**：默认用本机 Full-Win64 `Game\Data`、`2peaks.map`、20 ticks；分别运行 baseline / NativeAOT `Pack.E2EProbe.dll` / CoreCLR `manifest.coreclr.e2eprobe.json`（经 `ext-coreclr-bridge`），写日志到 `artifacts/e2e-headless/`，并硬断言：
  - baseline `loaded_runtime=false`、`ext_state_len=0`；
  - NativeAOT/CoreCLR `loaded_runtime=true`、声明 FrameEnd+TechnoUpdate、`final_hash` 不同于 baseline、扩展状态非空；
  - NativeAOT 与 CoreCLR 的 `final_hash`、`ext_state_len`、`ext_state_fnv`、各 house credit deltas 完全相同；
  - E2EProbe 的真实数据 hook 语义：`Neutral` house delta 精确等于 `ticks + 1000`。
- **`E2EProbeDemo` / `Pack.E2EProbe` / `Pack.CoreClr.E2EProbe` / `manifest.coreclr.e2eprobe.json`**：
  - `RealDataProbeComponent` 绑定 `HookTechnoUpdate` + `HookFrameEnd`（`[OreoGlobal]`）；
  - `OnFrame` 每帧向真实 house index 1（Neutral）queued `AddMoney(1)`；
  - `OnTechnoUpdate` 首次遇到真实 techno 时用 typed `Techno` 读 `Owner/Health/Cell/TypeNameHash` 并保存到 `[SaveField]` 状态，同时向 Neutral queued `AddMoney(1000)` 一次性标记；之后不重复。
  - baseline、NativeAOT、CoreCLR 运行相同的真实场景，因此 Neutral delta `ticks + 1000` 同时证明：真实 TechnoUpdate hook 执行、typed 读成功、FrameEnd 每帧执行、1C AddMoney drain 生效、状态进入引擎 state hash。

## 实测结果（2026-12-19，本机）

命令：`powershell -NoProfile -ExecutionPolicy Bypass -File I:\vera\e2e-headless.ps1`（或直接 `ext-e2e.exe --ra2-dir ... --map 2peaks.map --ticks 20`）。

```
=== real-retail headless E2E: map=2peaks.map ticks=20 ===
e2e-headless: PASS map=2peaks.map ticks=20 entities=21 baseline_hash=6773501a7608993b native_hash=e2fd2fc66386926b coreclr_hash=e2fd2fc66386926b ext_state_len=117 ext_state_fnv=1ac674681091b81f
e2e-headless: credits baseline={"Player":0,"Neutral":0,"Special":0} native={"Player":0,"Neutral":1020,"Special":0} coreclr={"Player":0,"Neutral":1020,"Special":0}
=== HEADLESS REAL-DATA E2E PASSED ===
```

- 真实零售场景：2 houses（Player/Neutral/Special 等真实 house 表），4 spawned，21 live entities，20 real frames；`tick=20`、`binary_frame=20`。
- baseline `final_hash=6773501a7608993b`；加载扩展后 NativeAOT/CoreCLR 均为 `e2fd2fc66386926b`。
- 扩展状态 117 bytes，FNV `1ac674681091b81f`，两后端完全一致；Neutral credits delta `1020 = 20 FrameEnd + 1000 first-TechnoUpdate marker`，baseline Neutral 0。
- 另用既有 `Pack.Round47`（全局 RNG）：baseline `final_hash=6773501a7608993b`；NativeAOT/CoreCLR 均 `f6ca533e158f78a3`，ext_state 197 bytes / FNV `cfcd13f09d123abb`，Neutral delta 73（RNG 抽数付费）；同样两后端完全一致。证据在 `artifacts/e2e-headless-research/`、`artifacts/e2e-headless/` 与 `artifacts/round50-e2e-headless.log`（ignored）。
- `--ra2-dir` 必须指向直接包含 `ra2md.mix` 的 `...\Game\Data`（传 `...\Game` 会报 `Asset not found: ra2md.mix`）；`--map 2peaks.map` 是本机 Full-Win64 的 loose map。

## 边界与未完成

- 这是 **真实零售数据 + 真实 core 模拟逻辑 + 真实扩展 loader/pack/hook/1C/state hash** 的 headless E2E；不是 GUI/GPU client E2E。D1 Phase B（真实 `Gui`/`UiTree`/Vulkan/输入）、app 窗口/菜单/UI、真实画面/音频、updater 构建仍需要 extension-enabled client 或补全仅存在于 client 的编译期资产；不能把 headless E2E 当作这些已完成。
- 缺的 48 条文件全部在 root client 的 render/fonts/updater 编译期 include；`vera20k-core` 不依赖它们。不建议为 GUI 构建伪造 shader/字体/更新器密钥；从 exe 提取也不作为正式来源（D19 决定）。
- Round49 的 Anim/Bullet/SuperWeapon `Scripts=` auto-host 在真实零售规则上尚未触发，因为真实 rules/art 没有我们的 `Scripts=` 条目；本 harness 当前验证的是真实数据上的全局 FrameEnd/TechnoUpdate/typed 读/1C/state 与 NativeAOT/CoreCLR 一致性。下一步可在 harness 增加“临时 mod 规则/ART 覆盖”或测试专用 `Scripts=` 注入，把 Round49 auto-host 也放进真实零售场景（需要完整 rulesmd/artmd 覆盖或等价的安全规则补丁路径）。
- D6/D8/D7 默认项仍未动；既有 QA F2/F4 限制未变。

## 验证状态（Round 50）

- `e2e-headless.ps1` → **`HEADLESS REAL-DATA E2E PASSED`**（见上）。
- `build-and-test.ps1`（加入 `Pack.E2EProbe` / `Pack.CoreClr.E2EProbe`）→ `ALL BUILD AND PROBE CHECKS PASSED`（`artifacts/round50-build-and-test.log`；含 14 个 NativeAOT packs、CoreCLR E2EProbe build、bridge 13、ext-native 7+7+6、UI 116/0）。
- 全量 `test-engine.ps1 -Full` → `ENGINE REGRESSION CHECKS PASSED`：**6508 passed / 11 WAIVED failed / 605 ignored = 7124 total**（`artifacts/round50-test-engine.log`）；Pack.All 组 41、typed facade、Round47 native/CoreCLR、typed_action_matrix、script_categories_auto_host 全部通过。E2E 为独立脚本（需要 Full-Win64 retail 数据，不进入默认全量）。

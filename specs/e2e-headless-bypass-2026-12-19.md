# E2E 绕过缺失 client 资产的可行性研判（2026-12-19）

> **Round61 canonical 更正（2026-12-20，优先于下文历史研判）**：本文是 Round49/50 时点基于“client 缺 48 条编译期资产”前提所做的可行性调研，**该“缺资产/需上游/需要 extension-enabled client”前提已于 Round57 撤销**（真实资产是 `HEAD` 中 tracked 的真实 blob，仅被 sparse-checkout/skip-worktree 隐藏；Round57 已用 `materialize-assets.ps1` 从 `HEAD` 恢复，撤回 Round56 占位 overlay，并真实构建/启动 `vera20k.exe`）。Round58–60 未改的真实 `vera20k.exe` 已以 `-SPAWN -NOAUDIO` 跑 180 帧隐藏窗口离线遭遇战，自动发现/加载/执行多类 C# pack（Round47/TypedIni/ObjectExt/Damage/ClientProbe NativeAOT+CoreCLR），可观测 credits 账本与对象状态双后端一致；Round60 Phase B1 完成 headless CPU + 真实 Rust `Gui`/`HudPaint` 类型 UI host。**D19 现为 PARTIAL（仅 Hook2/3 语义 OPEN）；D3 PARTIAL；D1/D12 PARTIAL（真实 app UI 渲染/输入接线为 R61 进行中待办）。** 本文的 headless E2E 结论（真实零售数据+真实 core 可运行）仍作为历史有效证据保留；下文“仍需 extension-enabled client / 受 48 条缺资产阻塞”的判断作废。canonical 见 [DEVIATIONS.md](<I:/vera/DEVIATIONS.md>) 顶部“⚠ 更正（Round 61）”块、[ledger-correction-r61-2026-12-20.md](<I:/vera/docs/acceptance-history/ledger-correction-r61-2026-12-20.md>)、`specs/asset-materialization.md`。

> 问题：D19 缺的 48 条文件是否不影响核心功能、可以先绕开来做真实扩展层 E2E？
> 结论：**可以。缺失文件全部是 root client（render/fonts/updater 等）的编译期资产；核心 `vera20k-core` 不含这些 include，能用真实 Full-Win64 零售数据、真实地图和真实逻辑帧运行 headless E2E，并已实测 NativeAOT/CoreCLR pack 在真实零售场景中生效。**

## 1. 缺失文件属于哪一层

- 依据 [d19-embedded-assets-investigation.md](<I:/vera/specs/d19-embedded-assets-investigation.md>)，缺失的 48 条主要是：
  - `src/render/antialiasing.rs` 的 `fxaa.wgsl`、SMAA WGSL/PNG；
  - `src/render/live_light.rs` 的 `live-buildings.png`；
  - `src/render/model_resolve.rs`、`reshade*.rs` 的 WGSL；
  - `src/render/text_engine/fonts.rs` 的 TTF/OTF/BIN 字体与 `build.rs::font_coverage()`；
  - `.github/release/update-key.pub`、`updater-version`。
- 这些 `include_str!/include_bytes!` 位于 **root package `vera20k`（client：`src/app`、`src/render`、`src/ui`、`src/audio` 等）**；它们影响客户端渲染/字体/更新器，不是模拟核心。
- `vera20k-core`（`src/Cargo.toml`，`src/core_lib.rs`）包含 `sim`/`rules`/`map`/`net`/`assets`/`headless_scenario` 与扩展层 `src/sim/ext_native.rs`；它**不编译** root client 的 render/updater include，因此能独立构建、能跑全量测试，也能运行真实零售数据。
- Full-Win64 的 stock `Oreo.exe` 没有我们的 loader；但用本 fork 的 `vera20k-core` 编出的 headless 可执行文件（如 `sim-bench`）天然带 `ext_native` loader，可直接加载 NativeAOT/CoreCLR 扩展 pack。

## 2. 真实数据 + 真实核心帧的已有入口

- `vera20k_core::headless_scenario::load(retail_dir, map_file_name, seed)` / `load_session` 是生产/工具共用的 GPU-free 场景加载漏斗：
  - 通过 `AssetManager::new(retail_dir, MediaArchiveMode::STOCK_DIGITAL)` 打开零售 MIX 归档（`ra2md.mix`、`ra2md.csf` 等），解析真实 rules/art/CSF 与地图；
  - `HeadlessScenario.runtime` 是 `SimRuntime`，含真实 `Simulation` 与绑定资源；
  - `SimRuntime::advance_frame_for_tooling(commands, tick_ms)` 推进真实逻辑帧（与 `sim-bench`/`parity-digest` 相同）。
- `sim-bench` 是 core crate 的既有 headless 二进制（`src/bin/sim-bench.rs`）。本次只重新编译它，没有改源码、没有生成占位 shader/字体。

## 3. 本次实测证据

构建：`cd I:\vera\Oreo; cargo build -p vera20k-core --bin sim-bench --offline`（debug，约 10 分钟，仅首次）。
零售目录：`I:\Oreo-CnCNet-V2-Fix2-Full-Win64\Oreo\Game\Data`（注意 `AssetManager` 需要直接含 `ra2md.mix` 的 `Data` 目录；传 `...\Game` 会报 `Asset not found: ra2md.mix`）。
公共参数：`--map 2peaks.map --scenario march --ticks 20 --units 4 --houses 2`。

| 配置 | 加载结果 | 20 ticks mean | final_hash |
|---|---|---|---|
| 无扩展（baseline） | `2 houses (0 computer), 4 spawned, 25 live objects` | 0.95 ms | `c6d23e0181d9bd8e` |
| `OREO_NATIVE_EXTENSIONS=Pack.Round47.dll`（NativeAOT） | 同上 | 1.05 ms | `e9179ff939c64b96` |
| `OREO_NATIVE_EXTENSIONS_MANIFEST=extensions/samples/manifest.coreclr.round47.json`（CoreCLR bridge） | 同上 | 1.48 ms | `e9179ff939c64b96` |

原始输出保存在 `artifacts/e2e-headless-research/{baseline,native-round47,coreclr-round47}.txt`（ignored）。

解读：
- 真实零售 MIX/rules/art/地图/25 个 live objects、20 个真实逻辑帧全部跑通；退出码 0。
- 加载 Round47 pack 后 `final_hash` 从 `c6d23e0181d9bd8e` 变为 `e9179ff939c64b96`：扩展层的 `DeterministicRandomProbeComponent` 在真实 FrameEnd 上通过 Host `ScenarioSeed`/`OreoRandom` 抽数、queued `AddMoney` 修改真实 house 经济，并进入引擎 state hash；说明 loader、Host API、托管 pack、真实 hook、1C drain、state hash 整条链路在真实零售场景上生效。
- NativeAOT 与 CoreCLR 两种后端得到**完全相同**的 `final_hash`，说明跨后端确定性在该真实零售场景成立。
- `RUST_LOG=warn` 时可见少量可选零售资源警告（如 `movies03.mix`、个别 TMP tile/配置），但不阻塞加载与逻辑帧；这也说明 headless 核心不依赖 client 的 WGSL/字体/PNG 编译期资产。
- 本轮只验证了 Round47 pack 的全局 FrameEnd/RNG/AddMoney 路径；Round49 的 Anim/Bullet/SuperWeapon `Scripts=` 自动宿主需要 retail rules/art 中存在 `Scripts=` 条目，本次未改真实规则，因此未在该 run 中触发。下一步专门 headless harness 会用 `IniRootConfig`/mod 规则覆盖或测试专用覆盖层加入 `Scripts=`，并对真实地图单位做 1C/typed/脚本断言。

## 4. 结论与建议

1. **不需要等 48 条 client 资产，也不需要逆向提取/伪造 shader/字体，就能做真实核心 E2E**：用 `vera20k-core` headless 漏斗 + 真实 Full-Win64 `Game\Data` + 真实地图；这对 D3 扩展层真实场景验证（core 侧）、D6 loader/hash/pack 行为、D14 1C/state/hash、D11/D8/D7 核心逻辑都有直接价值。
2. **仍需真实 client 的部分（Round49/50 当时判断；Round61 更正）**：~~D1 Phase B（真实 `Gui`/`UiTree`/Vulkan/输入路由）、真实 GPU 画面/窗口、app 层启动/菜单/UI E2E、完整 updater 构建，仍需要 extension-enabled client；这些才受 48 条缺资产阻塞。~~ **〔Round61：该前提已撤销。Round57 已从 `HEAD` 真实资产构建并启动真实 `vera20k.exe`（142,676,480B debug，RTX2060 Vulkan，真实 rulesmd/artmd/字体/归档，clean shutdown），Round58–60 已在真实客户端以 `-SPAWN -NOAUDIO` 跑 180 帧扩展 E2E；不存在“extension-enabled client/缺 48 条资产”阻塞。Round60 Phase B1 已落地 headless CPU + 真实 Rust `Gui`/`HudPaint` 类型 `ExtUiHost`/mailbox/HostApi144/C# guarded `UiHost`（client app `app::ext_ui` 15/15、core wire+mailbox 20/20、`ui-abi-r60` harness 395/395）。仍待 R61 Phase B2 的是：真实 app 的 `MatchState`/`render_frame`/GPU upload+draw pass/redraw gate/真实 pointer+keyboard callsites/teardown、真实 `-SPAWN -NOAUDIO` UiOverlay+control+trace/可选 readback，以及真实客户端存档/读档、玩家输入、多人/长局/发布性能与可见窗口人工验收；D1/D3/D12 保持 PARTIAL。见 `DEVIATIONS.md`、`ledger-correction-r61-2026-12-20.md`。〕** 占位 shader/PNG/字体或从 exe 逆向提取仍不作为正式资产来源（政策不变；真实资产本就以 tracked blob 存在于 `HEAD`，由 `materialize-assets.ps1` 恢复）。
3. **下一步（建议 Round 50）**：在 core 增加正式的 `ext-e2e` headless harness（或扩展 `sim-bench`）：
   - 使用 `headless_scenario::load`/`load_session` + `advance_frame_for_tooling`，从参数读 retail 目录/地图/seed/ticks；
   - 通过 `IniRootConfig`/mod 规则覆盖给真实零售类型加 `Scripts=`，驱动 Round49 auto-host（Anim/Bullet/SuperWeapon 与 Techno）在真实规则上运行；
   - 输出 JSON：loaded/ticks/state_hash、extension state bytes length/hash、关键 house credits delta、NativeAOT vs CoreCLR 对比；
   - 加入 `test-engine`/独立 E2E 脚本（使用本机 Full-Win64 `Game\Data`，不绑定 CI），并保留“headless real-data core E2E ≠ GUI client E2E”的明确边界。

## 5. 本轮 git 状态

调研前两个仓库均已 clean 并推送在 Round49：root `6c7927a`、Oreo `e597eb0`；调研只新增本报告和 ignored artifacts。

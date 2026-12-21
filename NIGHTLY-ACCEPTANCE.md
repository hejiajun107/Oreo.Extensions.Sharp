> **Round 65 follow-up（2026-12-21 20:00–20:40，可选加深；不改 Oreo/src/exe D）**：D6 opt-in strict 真机 8/8 PASS（7/7 closure、strict/legacy load、tamper/missing fail-closed，详见 [d6-strict-client-r65](<I:/vera/docs/acceptance-history/d6-strict-client-r65-2026-12-21.md>)）；legacy 旧 pack 923b4e82×144 host 在 D 上 explicit+auto(clean env) PASS hash 4759329946972034892；release 构建 853s/132.8MB `53ee9ff3…`，typedini probe on release PASS，indicative frame 1.6ms vs debug 4.3ms；ObjectExtAdvanced 真机 Bullet 仍 0（1500tick/Guard-vs-NAHAND 均0；attempt3 自定义 map control stock panic 排除）→ **仍 PARTIAL，不宣称真实客户端 Bullet**；D6 仍 PARTIAL（opt-in/无状态API/teardown未调shutdown）、D21 OPEN、save-load PARTIAL。详见 [round65-followup](<I:/vera/docs/acceptance-history/round65-followup-2026-12-21.md>)。

> **最新口径（2026-12-21 19:45，Round 64 夜间续跑已封板）**：最终生产 **exe D `ee5a38aa…6450d664f2`**（142,927,360B，mtime 19:05:52），所有 Oreo/src 编辑之前冻结；自然 `test-engine -Full` **PASSED 34/34，合并 6554 passed / 11 WAIVED failed / 605 ignored = 7170 total**；`build-and-test` run1+run2 全 PASS（bridge 重建 `885f740a…`）；`fast-csharp -RequireFreshHost` default **19/19 36.05s** + AllPacks **42/42 92.99s** 均 **FRESH PASS**（1092 checks）；真实 GPU pixel、OS 输入 6/6+Enter-focus、TypedINI 真机 64 values、ext packs、ClientProbe 双后端全 PASS。评审 §20 **G0** 交 RFC/ADR + **D21 OPEN**：现有 UI 只是 **LocalPresentationOnly**，UI→逻辑→联机未实现/未证；不宣称联机逻辑闭环。真实存/读档探针 G4/G5 **PARTIAL**（9/9 分类不变量 PASS；restored tick/credits/ext bytes/rollback 可用；但 stock player-load 唤醒全部对象+normalization 使 full `state_hash`/post-load 轨迹不保持：TypedIni/ObjectExt 多出稳态对象 update、Advanced Label 数字宽度 +1B；非 typed/OEXT 序列化 bug；不宣称 bit-exact）。D6 仍 PARTIAL（strict integrity/shutdown 已实现/测；Hook2/3 OPEN 设计缺口）。D3/app:: 全量 881/68/42（68 既有/环境不 WAIVED）。详见 [Round64 总览](<I:/vera/docs/acceptance-history/round64-night-sprint-roundup-2026-12-21.md>)、[testflow-r64](<I:/vera/docs/acceptance-history/testflow-r64-2026-12-21.md>)、[client-persist-r64](<I:/vera/docs/acceptance-history/client-persist-r64-2026-12-21.md>)、[ui-command-r64](<I:/vera/docs/acceptance-history/ui-command-r64-2026-12-21.md>)。以下 R62/R63 块为历史证据。

> **最新口径（2026-12-21 02:20，Round 63 续跑完成）**：最终生产 exe B `1832bd13…`（01:56:15，142,836,736B，含 F7 + R63 epoch 修复）；R63 修复 R62 真实客户端回归（`begin_scenario_epoch` 移至 `begin_loading` 在任何 Put/Created hooks 前）；exe B 上 pixel/OS input/ClientProbe Native+CoreCLR/ObjectExt replay-verify/Round47/TypedIni 全部 PASS；新增 ObjectExtAdvanced 真实 Anim/Bullet 帧双后端 byte-identical；自然 `test-engine.ps1 -Full` PASSED exit0 340.40s（34/34 sections, Pack.All 49/49, core **6546 passed/11 WAIVED/605 ignored=7162** → 合并 **6551 passed/11 WAIVED/605 ignored=7167 total**）；app crate 23/23 PASS（R62-tree binary）。最终 ext_native.rs 仅 tests-only 后改导致 fast-csharp `-RequireFreshHost` 机械 STALE；exe B managed default 19/19、AllPacks 42/42 PASS。详见 [Round63 续跑](<I:/vera/docs/acceptance-history/round63-hotfix-and-realfa-2026-12-21.md>)。

# Oreo C# 扩展层 — 当前验收状态

更新时间：2026-12-21 19:45（Round 64 夜间续跑已封板；历史：Round 62 Night Sprint 已完成并自然全量通过：真实 UI 独立像素可见+真实 OS 输入、TypedINI/ObjectExt 扩面、epoch/app 事务、自然 test-engine、fast loop/ABI 矩阵）
工作区：`I:\vera`
结构化偏差唯一账本：[DEVIATIONS.md](<I:/vera/DEVIATIONS.md>)（canonical 状态以其顶部“⚠ 更正（Round 61）”块与更新后的 D 表为准；验收结论只引用其中 `OPEN` / `PARTIAL` / `CLOSED` / `WAIVED` / `DEFERRED` 条目）
最新评审口径：[阶段评审 §18](<I:/vera/specs/oreo-csharp-stage-review-2026-12-19.md>)（Round60 最新复核，2026-12-20）；账本更正对照：[ledger-correction-r61-2026-12-20.md](<I:/vera/docs/acceptance-history/ledger-correction-r61-2026-12-20.md>)
历史归档：`docs/acceptance-history/`（含 `NIGHTLY-ACCEPTANCE.round*.md`、`nightly-round43-46-2026-12-19.md` 等）。本文件只描述**当前状态**；Round12–49 的旧“当前状态 / 一句话状态 / 偏差摘要 / 下一步”口径已被 Round57–61 更正取代，不再在本文件复述（逐轮历史事实见 `PROGRESS.md`、`DEVIATIONS.md` 历史日志与 `docs/acceptance-history/` 各轮报告）。

## 历史 Round 62 状态（已被 Round64 顶部更新取代）

- **定位（评审 §18.1）**：已从“headless/合成探针原型”升级为**在真实客户端（debug 构建、隐藏窗口 `-SPAWN -NOAUDIO`）中通过 180 帧离线遭遇战和 replay-verify 的可运行垂直切片**；仍是可验收的可行性原型，**不是功能完成/生产稳定**。历史 R61 口径；R64 已证 GPU 像素/OS 输入但仅本地展示（D21 OPEN）、真实客户端存档/读档/玩家输入/多人/长局未验收、QA 事务/epoch 边界未闭、Rust 编译负担只完成第一切片。
- **真实资产与真实客户端构建/启动（Round57，§18.2-1）**：D19 “缺 48 条编译期源资产、等上游”的前提已撤销——这些文件是 `HEAD` 中 tracked 的真实 blob，仅被 sparse-checkout/skip-worktree 隐藏；Round56 占位 overlay 曾误覆盖 29 条真实资产，QA 发现后 Round57 全部撤回，改用 `materialize-assets.ps1` 从 `HEAD` 恢复真实文件（无占位/外部副本/逆向）。恢复后 `cargo build --bin vera20k --offline` 成功（28m06s），`Oreo/target/debug/vera20k.exe` **142,676,480B**（SHA-256 `8308126b56d910774b68d7f10c22b1c80d01b0d1ad39f454fb718a9f33b5869d`）；真实 `vera20k.exe -WIN -NOAUDIO` 启动 PASS：RTX2060 Vulkan 2560×1440、真实 rulesmd/artmd/字体/GAME.FNT/shader、21 个真实归档、Skirmish chrome、clean shutdown。
- **真实客户端内扩展自动发现/执行与可观测账本（Round58–60，§18.2-2）**：Round47/TypedIni/ObjectExt 三份 NativeAOT pack 各 180 帧自动加载/改变最终 hash，Round59 `ClientProbe` NativeAOT/CoreCLR 双后端各 180 帧。具体：①未修改的真实 `vera20k.exe` 以 `-SPAWN -NOAUDIO` 跑 180 帧隐藏窗口离线遭遇战（1 人类+1 AI，debug exe）；不设 `OREO_NATIVE_EXTENSIONS*`，从隔离 `Mods/<Mod>/extensions/manifest.json` 自动校验并加载/执行 C# pack——真实客户端日志共 6 种 `loaded oreo-pack`：Round47、TypedIni、ObjectExt、Damage（30 帧补充托管日志探针）、ClientProbe（NativeAOT）、ClientProbe（CoreCLR）。权威 `House.Credits` 180 帧账本 5000→5003→5008（net +8）与自动 `ProbeTechnoExt` 多稳定 handle 的 put/created/update/remove、逐对象计数可观测；NativeAOT 与 CoreCLR 最终 hash（`16429511052389684584`；control `12569771752959507650`）、replay 字节与 203 行规范化探针文本完全一致；同 exe `--replay-verify` 仅随匹配 pack 逐位复现，control/错误 pack 被拒绝。**静音修正（Round60 P0）**：QA `qa-round59-r60` M1 发现 Round58/59 脚本只传 `-SPAWN` 未静音、实际初始化音频（`AudioIndex: loaded 2285 entries` 等）；Round60 将 `client-ext-e2e.ps1`/`client-probe-e2e.ps1` 改为 `-SPAWN -NOAUDIO`，并在读日志后 fail-closed 断言无 `AudioIndex: loaded`/`SFX output buffer:`/`Music track not found:`；muted NativeAOT probe、muted CoreCLR probe、muted Round47 ext 三次回归均 PASS（证据见 §2）。Round58/59 的原始运行是未静音版本，仅作功能/历史证据。
- **对象扩展与强类型 INI（Round55/57/59，§18.2-3/4）**：`[OreoObjectExtension]`/`[SaveField]` 自动 store/relay/OEXT、`[OreoTypeExtension]`/`[OreoIni]` 强类型解析/缓存/错误诊断已落地并有真实帧 NativeAOT/CoreCLR 一致性；**边界是 MVP**：对象扩展真实帧/真实客户端只证 Techno、`[SaveField]` 仅标量/`OreoRandom`、回调异常无 per-instance 隔离、Anim/Bullet 自动宿主缺真实帧/性能验证；typed INI 真实样例仅 Techno、无集合/struct/flags/nullable、无 per-rules epoch/hot reload、真实客户端未逐值探针。合法 OEXT 被更高层 engine snapshot 校验（如 `require_player_resources`）拒绝时引擎侧仍无事务回滚，AutoScriptHost/组件 trailer 也未纳入；same-seed 新 match 极端 handle 碰撞依赖 engine/generator epoch id（评审 §18.4-3）。
- **UI Phase B1（Round60，§18.2-6）：headless CPU + 真实 Rust 类型，尚未在真实游戏窗口显示或接收输入**。已完成：HostApi 112→**144B** append-only（offset112 `UiSubmit`/120 `UiPollInput`/128 `UiReset`/136 `UiScreenInfo`，`OreoUiScreenInfo`16B，`HostCapabilityUiV1`）；严格 VUI1 Submit decoder/Events codec；有界 owner mailbox（256 frames/4MiB/64KiB frame/256 events/64 poll，two-call/reset/quarantine/generation）；生产 `ext_native.rs` 接入 4 callbacks；`vera20k_gui` 新增 `Layer::Extensions`/`Origin::External(4)`；`app/ext_ui` 的 `ExtUiHost` 将 VUI1 diff 事务应用到真实 `Gui` 节点并经真实 `HudPaint::build_from` 生成 Solid/BitFont runs，实现 pointer/focus/Tab/Enter/Escape/picture_key/render_frame lifecycle；client app `app::ext_ui::tests` **15/15**、core wire+mailbox **20/20**、独立 `ui-abi-r60` harness **395/395** fake-host checks（含 112B `PAGE_NOACCESS` canary、真实 `UiOverlayDemo`）、C# `UiHost.cs`/`UiOverlayDemo`/`Pack.UiOverlay`+CoreCLR 发布。**R61 待办（未做）**：`MatchState` 持有 `ExtUiHost`、`App::render_frame` 调用、renderer 上传 `host.hud().instances()` 到真实 GPU buffer 并记录/绘制 Solid+Glyphs runs（module Overlay 后、tooltips/modals 前）、`picture_key` 折入 `StillFrame::Battlefield`/禁用 still 跳过/redraw gate、真实 pointer+keyboard input callsites（normal+replay/observer）、teardown/leave/pause/menu/loading 清理、真实 `-SPAWN -NOAUDIO` UiOverlay probe + stock control + trace/可选 readback。**通过前不得声称“C# 已在真实游戏窗口中绘制 UI”；D1/D12 保持 PARTIAL。** B1 范围也仅 Panel/Dialog/Text/Button、绝对像素、host solid theme + BitFont、左键与有限键盘，不覆盖所有 VUI1 kind/自绘/任意 GPU pipeline。
- **ABI / 代码生成（§18.2-5）**：ABI schema 单一源、Rust/C# 双向生成与断言、append-only lock、`abi_gen --check` PASS；HostApi 近期按需 append 104→112（`IniValue`）→144（UI callbacks）；ABI 主版本仍为 1。**尚未冻结**：评审 §18.5-4 要求 UI B1 后暂停新增 Host API（除明确需求）、正式固化 ABI 1.x 兼容矩阵/旧 pack 行为并落地 C# fast loop；不得把当前状态写成“ABI 1.0 已冻结”。
- **编译优化与 C# fast loop（§18.2-7）**：Round58 将 perf 探针移为 feature-gated `ext-perf` 独立 release bin（首次 release 17m58→10m20，−42.4%；探针源增量 16m37→7m45，−53.3%，33 格非 timing 字段与 Round54 全等）；Round59 profile 试验无收益已回退；Round60 首切 `ext_native_host_contract` integration target（4 tests）+ 最小 `test_support` facade，增量约 7.3s/7.5s，monolithic `--lib` test 重建基线仍约 13m35（loaded machine），`ext_native.rs` 仍约 394KB，全拆未做。C# 侧 full build 含 15 NativeAOT+8 CoreCLR packs 约 3.2min；`build-and-test.ps1` 仍跑全 Rust/cargo/ext-native，prebuilt-host + dotnet-only 快速路径尚未落地（R61 并行推进）。
- **D19 更正（canonical）**：**D19 = PARTIAL**，不再记为 ENV/等上游。资产/构建/环境阻塞已于 Round57 撤销；仍 OPEN 的是 Hook 2 `ScenarioStart`/Hook 3 `ScenarioEnd` 的 schema `hooks[]`/engine callsite/生命周期与确定性测试语义缺口（`deferred_hooks` 保留）。不做逆向提取作为正式资产来源、不盲搜上游的政策不变。
- **历史 Round62 Night Sprint 已完成（已被 Round64 取代）**：①**真实 C# UI 像素可见**：找到并修复真实 bug（HudPaint origin 未加 UI camera 的 world scroll，overlay 实际投到屏外；pre-fix exe 6fc4d374 捕获全黑仅 trace drawn）；fix exe `69182f74…b8e6`（142,838,272B）独立 swapchain PPM PASS：control vs static frame79 panel 内 **26,784/26,784 px 改变、panel 外 0**，bbox 恰 `[24,72,272,180]`；panel `#404040` 98.13%，title 13 glyph comps，button 6 comps；hover `#404040→#606060` 3427px 全在 button；Toggled vs hover 34px 全在 glyph 区，ink 162→196、components 6→7（新增 d）；静态重复 byte-identical；`panel_comparison_strip.png` 可见灰 panel/白字/亮 hover/Toggled。②**真实 OS 输入**：PostMessageW 到自家 hidden HWND（无 SendInput/CUA/前景切换，`VERA20K_UI_PROBE_*` absent）；final exe 6/6 clean cases PASS + CoreCLR replay：鼠标 hover/press/focus/click Toggle→Toggled→back、outside 无效、rapid clicks、Tab/Shift+Tab/Escape（Escape#2 pause clear，真实 Resume click 恢复 gen3）、CoreCLR backend2、1600×900 1:1；Enter 初始被 chat 抢占/初始 Tab 打开 stock dialog 为如实负发现；disabled/double-click/zoom/DPI 未测。③**TypedINI 扩面**：Flags/nullable/有界 int[]/string[] + cache epoch revalidate（同 raw 保持同实例、变更新实例、失败不缓存）+ F7 RestoreFlag 修复；TypedIniProbe 24/24；真实客户端 70 normalized lines/64 values 全匹配 + 180 invalid reads + replay matrix PASS（evidence pack 为 F7 前 `deaae526…`；final F7 pack `c927/e927` 未重跑，Round63 复测）；F4 minor 数组字面量默认未限长。④**ObjectExt 扩面**：enums/flags/nullable/arrays/List/string SaveField（OEXT v1 兼容）+ per-instance 异常隔离 + ObjectExtAdvanced harness 234/234 NativeAOT/CoreCLR byte-identical；真实引擎 Anim/Bullet 帧未跑。⑤**epoch/app txn**：新 additive export `oreo_ext_on_scenario_epoch(u64)->i32`（无 HostApi 变更）、SCENARIO_EPOCH、restore flag、app prepare/commit split、F5/F6；C# epoch 44/44+control12/12、bridge14/14、Rust env tests 2/2 PASS；app client test 未运行。⑥**验证**：重写 `test-engine.ps1` 自然完整 **PASSED exit0 320.52s**（`artifacts/testflow-r62/engine-runs/r62-final-complete/`）：integration 5/5、Pack.All 47/47、core lib **6544 passed / 11 WAIVED failed / 605 ignored = 7160** → **合并 6549 passed / 11 WAIVED failed / 605 ignored = 7165 total**（无新增失败；11 baseline 不变；比 R61 +3）；ABI matrix 472/472；fast-csharp final 69182F FRESH default 19/19 68.96s/1088 checks、AllPacks 42/42 180.24s；当前树因 F7 00:55:34 Rust 改动比 exe 新（HOST STALE），Round63 重建 client 复测。⑦**QA qa-r62-night**：F7 typed restore（已修自然通过）、F1 Drop mask（已修 47/47）、F3 pack pin drift（canonical c09fa8f4 vs 证据 b3d1898f 已区分）、F4 minor、F5 minor、F6 Nit；像素/OS/事务/harness 核心证据 verified OK。⑧**误关机恢复**：变更/证据全在盘，中断编译无残留，恢复后自然全量通过。详见 [round62-night-sprint-roundup-2026-12-21.md](<I:/vera/docs/acceptance-history/round62-night-sprint-roundup-2026-12-21.md>) 及 ui-pixel/ui-input/typedini/objext/epoch/txn/testflow 专题报告。
- **Round61 已完成并验证（历史，已被 Round62 更新取代）**：①**真实客户端 UI C# 渲染+输入（trace 级）PASS**：新 `vera20k.exe`（142,786,560B，sha `f4cb7a17…d7287`）muted `-SPAWN -NOAUDIO` 180 帧隐藏离线遭遇战；`Pack.UiOverlay` 自动发现加载：`ui overlay applied gen=1 applied=1 nodes=3 runs=4 instances=21 frame=2560x1440` → `drawn runs=4 instances=21`；经真实 `input::dispatch` hover/click（HOVER=30/CLICK=60 @96,125）→ `pointer hover serial=3 enter=1` → `press` → `focus` → `click serial=3` → C# `toggle from=Toggle to=Toggled clicks=1 frame=61` → `applied ... instances=22` → `drawn 4/22` → `cleared gen=2 reason=inactive`；`client-ui-e2e.ps1` 6 muted runs PASS，control 0 overlay/extension 行，replay-verify 矩阵通过；**D1/D12 仍 PARTIAL（trace/count 级，无像素 readback/截图、无 OS 键盘消息/键盘真机、无多人/长期性能）**。②**QA R60 Pump F1–F4 全修**（Rust owner=None poll→0；C# quarantine reset+generation wait+OnClick UiReset 重入安全）；C# harness **452/452**（trace-on 463/463）。③**QA 事务**：generated loader components+AutoScriptHost+OEXT 全事务回滚（34/34）+ snapshot admission 先验后装/multi-runtime rollback，2 个新 Rust tests PASS；app-level `prepare_resources` 后置拒绝回滚、epoch id 仍余（设计已写）。④**C# fast loop**：`fast-csharp.ps1` 不调 cargo：默认 warm **39.88s**/19 stages/1021 checks、`-Quick` **3.09s**/129 checks、新 exe `-Quick -RequireFreshHost` **4.93s**/5 stages/129 checks PASS；ABI 1.x **frozen at 144B**（`specs/abi/abi-1.x-compatibility-matrix.md`）；测试拆分第二片 integration 4→5。⑤**账本**：D19 PARTIAL 仅 Hook2/3 OPEN（资产/环境前提撤销）；D1/D3/D6/D12 PARTIAL；D4 WAIVED；canonical + specs 同步。⑥**最终验证**：`build-and-test.ps1` PASS；`abi_gen --check` PASS；core full suite **6541 passed / 11 WAIVED failed / 605 ignored = 7157**（`artifacts/round61-core-full-suite-direct.log`；Cargo 已构建测试二进制按 `.cargo/config.toml` RUST_MIN_STACK=16777216 直接运行）+ integration **5 passed** → **合并 6546 passed / 11 WAIVED failed / 605 ignored = 7162 total**（无新增失败；`test-engine.ps1 -Full` 在通过 integration 5/5、Pack.All 44/44 后因共享高负载重复重建被 lead 中断，详见 [round61-ui-phaseb2-fastloop-txn-2026-12-20.md](<I:/vera/docs/acceptance-history/round61-ui-phaseb2-fastloop-txn-2026-12-20.md>)）。

## 1. 一句话状态

Oreo C# 原生扩展层已是**在真实 debug 客户端（隐藏窗口 `-SPAWN -NOAUDIO`、离线 180 帧、1 人类+1 AI）中自动加载并执行多类 C# 扩展、可观测权威 credits 账本与自动对象状态且双后端一致的可运行垂直切片**：Round57 从 `HEAD` 真实资产恢复后构建并启动真实 `vera20k.exe`；Round58 证明真实客户端自动发现/加载/执行 pack、改变最终 hash 且 replay-verify 仅匹配 pack 复现；Round59 证明托管回调逐帧改变权威 `House.Credits`（+8）并自动维护每对象扩展状态；Round60 修正为 `-SPAWN -NOAUDIO` 并静音回归 PASS，同时完成 UI Phase B1（Rust 真实 `Gui`/`HudPaint` 类型 headless + C# guarded `UiHost`）与编译拆分第一切片。**仍不是最终实现/生产稳定**：真实窗口 C# UI 的 GPU 上传/绘制、redraw gate、真实键鼠输入 callsites 与 teardown 是 R61 待办；真实客户端存读档、玩家输入、多人/网络、长局、可见窗口人工验收与发布版性能未验收；QA 事务/epoch 边界、ABI 1.x 冻结/C# fast loop、对象扩展/typed INI MVP 边界扩展仍在后续（评审 §18.4/§18.5）。D19 仅剩 Hook 2/3 语义 OPEN；D1/D3/D6/D12 为 PARTIAL；D4 的 11 个 WAIVED 已知基线失败不是全绿、不允许新增。

## 2. Round 60 验证状态（canonical；旧 Round12/49 数字已作废）

| 项目 | 状态 | 证据 |
|---|---|---|
| 构建 / 探针 / ABI | 通过 | `build-and-test.ps1`（Round60，含 UI ABI144 校验、`UiOverlayDemo`/`Pack.UiOverlay` NativeAOT publish、`Pack.CoreClr.UiOverlay` build、全部既有 packs/probes）→ **`ALL BUILD AND PROBE CHECKS PASSED`**（`artifacts/round60-build-and-test.log`）；`abi_gen --check` PASS（HostApi144/OreoUiScreenInfo16/append-only lock OK；85 IDs/42 structs/350 Rust asserts）；C# 项目 52 build 0 failed；UiHeadless 116/116、qa-f1 94/94、qa-minor 98/98、object 305/305、TypedIniProbe 13/13；独立 `ui-abi-r60` harness 395/395（`artifacts/ui-abi-r60/harness-run.log`） |
| 引擎回归（全量） | 通过（11 WAIVED known baseline，非全绿） | `test-engine.ps1 -Full` → `ENGINE REGRESSION CHECKS PASSED`（`artifacts/round60-test-engine.log`）：core lib **6540 passed / 11 WAIVED failed / 605 ignored = 7156**；搬出的 `ext_native_host_contract` integration **4 passed** → 合并 **6544 passed / 11 WAIVED failed / 605 ignored = 7160 total**；另 client app `app::ext_ui` **15/15** 单独通过（`artifacts/ui-phaseb-r60/client-ext-ui-tests.log`），不计入 7160。11 失败均为 D4 上游已知基线用户 WAIVED，不允许新增 |
| 真实客户端 muted 回归（Round60） | PASS | `artifacts/round60-client-probe-audio-check.log`（NativeAOT probe）、`artifacts/round60-client-probe-audio-check-coreclr.log`（CoreCLR probe）、`artifacts/round60-client-ext-muted-check.log`（Round47 ext，final hash `4759329946972034892` vs control `10455157698139575519`）；均 `-SPAWN -NOAUDIO` 且 fail-closed 无音频初始化标记。Round58/59 原始运行未静音，仅作历史/功能证据（见 `docs/acceptance-history/client-ext-e2e-r58-2026-12-20.md`、`client-probe-r59-2026-12-20.md` 的 Round60 errata） |
| 真实资产构建 + 真实 GUI 启动（Round57） | PASS（历史里程碑） | `artifacts/port-client-r57/REPORT.md`、`startup/baseline.ra2.final.log`；`docs/acceptance-history/port-client-r57-2026-12-20.md`：真实 `vera20k.exe` 142,676,480B、SHA-256 `8308126b56d910774b68d7f10c22b1c80d01b0d1ad39f454fb718a9f33b5869d`、RTX2060 Vulkan 2560×1440、`-WIN -NOAUDIO`、clean shutdown；占位标记 0 |
| 真实客户端自动加载/执行 pack（Round58–59） | PASS（功能证据；静音口径以 Round60 为准） | `artifacts/client-ext-e2e-r58/REPORT.md`：Round47/TypedIni/ObjectExt 三份 NativeAOT pack 自动发现加载、final hash 分别改变、replay-verify 仅匹配 pack 复现、`work-damage-logprobe/logs/ra2.log` 见逐帧托管回调；`artifacts/client-probe-r59/summary.json`：credits ledger 5000→5003→5008（+8）、`ProbeTechnoExt` 4 handles/逐对象计数、双后端最终 hash/replay 字节/203 行探针文本一致 |
| 真实 SuperWeapon/Bullet/Anim 覆盖（Round51/54/57） | PASS（真实零售数据，headless/真实帧） | Round57 `real-sw-e2e.ps1 -IncludeNatural`：Natural 28×SpyPlaneSpecial（Player +3；state 240B/`2a2cac6d34be0b0c`，NativeAOT==CoreCLR）、driven Nuke/SpyPlane 25 launches（+9，state 326B）、controls 0；报告 `docs/acceptance-history/real-sw-e2e-r57-2026-12-20.md`、`artifacts/real-sw-r57/` |
| UI Phase B1（Round60） | 完成范围=**headless CPU + 真实 Rust 类型**；真实 app GPU/输入接线未做（R61） | `artifacts/ui-phaseb-r60/REPORT.md`、`artifacts/ui-abi-r60/REPORT.md`、`docs/acceptance-history/ui-phaseb-r60-2026-12-20.md`、`ui-phaseb-abi-r60-2026-12-20.md`、`round60-ui-phaseb1-build-split-audio-2026-12-20.md`；client app tests 15/15、core wire+mailbox 20/20、独立 harness 395/395、C# `UiHost`/UiOverlayDemo；**真实 `-SPAWN -NOAUDIO` UiOverlay probe/control/trace/readback 尚不存在** |
| 对象扩展 / typed INI | MVP 已落地并有真实帧+真实客户端加载证据；边界见 §Round60 状态 | `docs/acceptance-history/object-extension-r55-2026-12-20.md`、`extension-ini-metadata-r55-2026-12-20.md`、`typed-ini-r57-2026-12-20.md`、`qa-f1-fixes-r59-2026-12-20.md`、`client-probe-r59-2026-12-20.md`；`artifacts/qa-f1-r59/`、`artifacts/typed-ini-r57/`、`artifacts/objext-fix-r57/` |
| 编译拆分第一切片（Round60） | 已落地首切片；全拆/fast loop 未做 | `docs/acceptance-history/build-time-split-r60-2026-12-20.md`、`artifacts/build-split-r60/`（integration 4/4、增量 7.33s/7.5s、facade 1m24、monolithic 基线仍约 13m35） |
| D19 Hook 2/3 | **PARTIAL**（Hook2/3 OPEN；资产/环境阻塞已撤销） | Hook 1/16/17 world 上下文已实现并有测试；Hook 2 `ScenarioStart`/Hook 3 `ScenarioEnd` 仍无 schema `hooks[]`/engine callsite/生命周期与确定性测试；真实客户端构建/启动/扩展 E2E 已于 Round57–60 完成，不再是阻塞。见 [DEVIATIONS.md](<I:/vera/DEVIATIONS.md>) D19 行 |
| D4 已知基线 | WAIVED（用户搁置；非全绿） | 11 个失败（6 `.sav` 夹具解码、2 个 object_turn 上限、1 个 door wire、2 个 gameplay 基线）；`artifacts/round60-test-engine.log`；不允许新增失败 |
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

仅用于验证 D15 门控行为（`binds_techno_update`/`serial_hooks`），非发布性能数字；最近一次记录（2026-12-18 release 刷新，Round60 未重跑）为 none **2.28ms** / frame-only **1.24ms** / techno-update **1.47ms**，仅回答门控开关语义，毫秒差异不作性能排序。`bench-gating` 现使用 release test profile，场景 48 MTNK × 12 tick，2 轮取最小；单轮仅约 1–2ms，不与 `bench-backends`/`bench-scripts` workload 比较。

## 4. 当前偏差摘要（Round61 canonical；以 DEVIATIONS.md 为准）

- **CLOSED**：D2（FireWeapon/LaunchSuperWeapon/SpawnAnim/AttachAnim 真实帧断言）、D5（独立 `TryModify` 回调）、D11（多 pack 同 Hook 顺序链式生效，不排他）、D13（其余 Action 真实帧断言）、D14（safe-dispatch 只读世界/入队/安全点 drain）、D15（capability mask 精确并行门控）、D17（项目名 Oreo）、D20（1C 写语义：权威真值读取、写为 accepted receipt、FIFO 安全点 drain）。
- **PARTIAL**：
  - **D1** UI 真实接入：Phase A headless 116/116 + Round60 Phase B1 headless 真实 Rust 类型 `ExtUiHost`/mailbox/C# guarded `UiHost` 完成；真实 app `MatchState`/`render_frame`/GPU upload+draw pass/redraw gate/真实 pointer+keyboard callsites/teardown/真实 `-SPAWN -NOAUDIO` UiOverlay probe 为 **R61 待办**；不标完成。
  - **D3** 真实零售对局/存档回归：Round57 真实资产构建+真实 GUI 启动、Round58–60 真实客户端 180 帧离线遭遇战/回放/静音回归已证；真实客户端存档/读档、真实玩家键鼠输入、多人/网络、长局、可见窗口人工验收、发布性能**未验收**。
  - **D6** CoreCLR/自动拉起与完整性：真实客户端 `-SPAWN -NOAUDIO` 自动拉起、`Mods/` 自动发现、manifest 校验、loader describe/error/bridge/旧 pack fallback 已验证；runtimeconfig 哈希策略、启动预检/状态提示、显式 runtime shutdown/unload 语义、C# fast loop、完整零售 E2E 待办。
  - **D12** UI 输入路径：headless 真实 Rust 类型 pointer/focus/Tab/Enter/Escape/picture_key 逻辑已证；真实引擎 input callsites（normal+replay/observer）、焦点/拦截、redraw gate 待 R61。
  - **D19** Hook 世界上下文：Hook 1/16/17 完成；**资产/构建/环境阻塞已撤销**；Hook 2 `ScenarioStart`/Hook 3 `ScenarioEnd` 仍无 schema `hooks[]`/engine callsite/生命周期测试（语义 OPEN）。见顶部 D19 更正。
  - **D7/D8** Hook 时序与 `Launch` payload 原型边界（D8：LaunchPayload 80B、双层校验、真实 bullet 飞行已完成；elapsed 绝对帧、引用/per-type 过滤、旧 pack 兼容为后续。D7：Hook20 非 DP Triggers head、Hook18 cell target、Hook5 清理后时序等仍为原型近似）。
  - **D9** snapshot 布局迁移（旧 `.sav` 夹具限制为 D4 基线）；**D16** preview helper 保留；**D18** 实例脚本/对象扩展/typed INI 等 MVP 边界（真实只证 Techno/标量等，见评审 §18.2-3/4、§18.4-4）。
- **WAIVED**：**D4** 的 11 个上游已知基线失败（用户搁置，不阻塞扩展层验收，但**不是全绿、不允许新增**；Round60 全量 6544 passed / 11 WAIVED failed / 605 ignored = 7160 total）。
- **DEFERRED**：**D10** CoreCLR bridge 仅 Windows x64（用户确认先跑 Windows x64，Linux/macOS 暂不纳入当前验收）。
- **ENV**：**当前无条目以 ENV 为主状态**。D19 资产/环境前提已撤销；D1/D3/D6 的剩余工作不再归因于环境/上游（见 DEVIATIONS.md 状态图例与顶部更正块）。

## 5. 下一步（按评审 §18.5 优先级）

1. **立即修正并保持账本口径一致**：D19 撤销“缺资产等上游”，保留 Hook2/3 与真实 app 缺口为明确 PARTIAL；D1/D3/D6/D12 及“当前验证范围”挂 Round57–60 证据——本次 docs-only 更正在 DEVIATIONS/NIGHTLY/README/PROGRESS/ledger-correction-r61 完成；后续每轮只引用当轮最终日志，R61 完成后更新。
2. **完成 R61 UI Phase B2 真实 app 接线并实测**：`MatchState` 持有 `ExtUiHost`、`App::render_frame` 调用、GPU buffer upload/draw pass、`picture_key` redraw gate、真实 pointer+keyboard callsites（normal+replay/observer）、teardown；随后跑 `-SPAWN -NOAUDIO` UiOverlay control/probe+trace/可选 readback；通过后再按证据提升 D1/D12 相应切片并保留 stock UI/layer/输入不回归。**当前不声称完成。**
3. **关闭 Round58–60 QA 残项**：合法 OEXT 在更高层 snapshot/resource 校验拒绝时的事务回滚、AutoScriptHost/组件 trailer 回滚、engine/scenario epoch id；为真实客户端存档失败/切换场景/同 seed 新 match 补失败注入与双后端测试。
4. **冻结 ABI 1.x 并落地 C# fast loop**：UI B1 后暂停新增 Host API（除明确需求）；提供预编译 Rust 宿主 + dotnet-only 快速脚本，避免 C# 迭代每次 cargo；继续从 ext_native.rs 分拆 monolithic tests 并记录 Rust/C# 编译计时。ABI 当前仅 append-only 演进，**尚未冻结**。
5. **按实际 mod 需求扩展 MVP 边界**：对象扩展的集合/结构体、异常隔离、多 pack、性能；typed INI 的集合/struct/flags、rules epoch/hot reload 与真实客户端逐值探针；不要把标量+Techno 证据外推为全类别/全类型完成。
6. **保持独立 QA**：UI 真实画面/输入、事务回滚、真实客户端静音/回放与后续验收继续由独立 QA 验证；任何真实客户端启动只用 `-SPAWN -NOAUDIO` 并保持音频标记 fail-closed 断言。

**明确不做/不声称（当前阶段）**：不把 headless UI B1 说成真实窗口显示/输入验收；不把 180 帧隐藏窗口 debug 离线切片外推为完整零售 GUI/联机/长局/发布性能；不把 11 个 WAIVED 失败说成全绿；不把微基准外推为发布性能；外挂启动器 `ClientApp`/CnCNet 启动器不在范围内；不做逆向提取作为正式资产来源。

## 6. 运行方式

```powershell
cd I:\vera
& .\build-and-test.ps1
& .\test-engine.ps1 -Full
& python .\tools\abi_gen\abi_gen.py --check   # ABI 生成/append-only lock 校验（build-and-test.ps1 亦内置）
& .\client-probe-e2e.ps1 -Runtime NativeAOT   # 真实客户端，muted：-SPAWN -NOAUDIO
& .\client-probe-e2e.ps1 -Runtime CoreCLR
& .\client-ext-e2e.ps1 -Pack Round47
& .\package-selfcontained.ps1
& .\bench-gating.ps1          # release test profile 并行门控验证
& .\bench-scripts.ps1         # 脚本路径/保存边界基准
& .\bench-backends.ps1        # 需要 artifacts/bench-modules 与 bench-runner（见脚本）
```

`bench-backends.ps1` 默认只跑 6 个实现了同一 workload 的功能后端（`-IncludeEmptyBaseline` 才追加无 workload 的空引擎参考）；`bench-scripts.ps1` 依赖 `extensions/samples/Pack.Scripts` 与 `artifacts/bench-runner`。真实客户端脚本内部固定 `-SPAWN -NOAUDIO` 并 fail-closed 断言日志无音频初始化标记；不得改回仅 `-SPAWN`。Round61 文档更正期间未运行构建/真实客户端/音频（其他工作流负责实现与验证）。

## 7. 运行环境与限制

- **真实资产已可用（Round57 更正）**：所谓“缺 48 条编译期源资产/无零售资产/不完整源码快照”不成立——真实资产在 `HEAD` 中 tracked，仅被 sparse-checkout/skip-worktree 隐藏，已用 `materialize-assets.ps1` 恢复；真实 debug `vera20k.exe` 可构建并启动。D19 不再因此标 ENV；剩余是 Hook2/3 语义与 R61 真实 app 接线/验收范围问题。
- **真实客户端 E2E 边界**：debug exe、隐藏窗口 `-SPAWN`、`-NOAUDIO`、1 人类+1 AI、离线 180 帧、无人为键鼠输入/CUA、无存档读档流程；证明真实客户端 runtime/回放/托管账本/对象状态，但不是完整零售 GUI、玩家操作、多人联机、发布版性能或 UI 视觉/输入验收。
- **UI**：Round60 Phase B1 是 headless CPU + 真实 Rust 类型（仅 Panel/Dialog/Text/Button、绝对像素、host solid theme + BitFont、左键与有限键盘）；真实 GPU 上传/绘制、redraw gate、真实输入 callsites、teardown 与真实窗口画面/输入验收待 R61。
- **引擎回归**：11 个失败是 D4 用户 WAIVED 的上游已知基线，不是全绿、不允许新增；`artifacts/*.log` 为本地产物（ignored）；历史轮次报告中的数字只代表当轮。
- **微基准**：本机为共享 Windows 环境，`bench-backends`/`bench-scripts`/`bench-gating` 等毫秒级数据受负载影响（约 1ms 级波动，单次/min-of-N，无置信区间），只观察相对量级/门控，不代表游戏帧率、真实对局/发布性能；Round58–60 的编译耗时同样受共享机器负载/锁争抢影响。
- **其他**：Miri 未运行（环境无 nightly/miri 组件）；D14 安全性以借用结构、拒绝路径、队列一致性与测试为证据；D10 仅 Windows x64；公共 API/生成标识采用正式项目名 **Oreo**（D17 CLOSED），不再做命名迁移。

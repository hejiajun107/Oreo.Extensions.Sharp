# Round 60 总览：UI Phase B1（ABI 144B + C# guarded bridge + Rust VUI1/ExtUiHost）+ 编译拆分第一切片 + 音频静音修复

日期：2026-12-20。并行：ui-abi-r60、ui-host-r60、build-split-r60、qa-round59-r60（只读）+ lead。无 agent commit，lead 统一提交。

## 1. 用户要求：无头/自动化测试必须静音（Audio 修复，P0）

- QA Round59 `qa-round59-r60` M1 确认：Round58/59 的真实客户端脚本 `client-ext-e2e.ps1`、`client-probe-e2e.ps1` 只传 `-SPAWN`，未带 `-NOAUDIO`，实际初始化了音频后端（CoreCLR 日志见 `AudioIndex: loaded 2285 entries`、`SFX output buffer: 512 frames at 48000 Hz`、音乐播放 warnings）——此前文档“`-SPAWN` 不可与 `-NOAUDIO` 同用”是错的。解析器 `consume_retail_switches` 会先剥离零售开关 `-NOAUDIO`，`-SPAWN -NOAUDIO` 合法。
- **修复**：
  - 两脚本启动参数改为 **`'-SPAWN -NOAUDIO'`**（`client-ext-e2e.ps1:131-134`、`client-probe-e2e.ps1:161-164` 附近），并加头注释说明 muted headless。
  - 两脚本读取 `logs/ra2.log` 后 **fail-closed 断言**不得出现 `AudioIndex: loaded`、`SFX output buffer:`、`Music track not found:`（一旦出现即抛错，不会静默看作通过）。
  - 更正文档：`client-ext-e2e-r58`（errata、原错误说明与独占参数描述）、`client-probe-r59`（errata + 首次/final 数据区分，QA Minor m1）、`artifacts/ui-phaseb-r59/DESIGN.md` 的 real smoke 命令改 `vera20k.exe -SPAWN -NOAUDIO`。
- **muted 重跑验证**：
  - `client-probe-e2e.ps1 -Runtime NativeAOT`：exit0，真实客户端日志 **0 条音频初始化标记**，PASS（`artifacts/round60-client-probe-audio-check.log`；workdir 日志无音频输出初始化标记（`AudioIndex: loaded`/`SFX output buffer:`/`Music track not found:`）；仍有静态 sound-catalog/INI 元数据行如 `Process audio catalog selected`/`audiomd.mix`/`SoundRegistry`，并非音频播放初始化）；最终 final hash/control/replay 仍一致（`16429511052389684584` / `12569771752959507650`）。脚本解析 0 errors。
  - `client-ext-e2e.ps1 -Pack Round47`：exit0，PASS（`artifacts/round60-client-ext-muted-check.log`；final hash `4759329946972034892`、control `10455157698139575519`）。
  - 后续所有 agent 指引均要求任何真实客户端启动只用 `-SPAWN -NOAUDIO`；本轮 UI/build-split agents 未启动真实客户端/未初始化音频。QA 指出仓库既有非本流水线脚本（`Oreo/tools/scale_bench_client.py`、`Oreo/tools/spawn/run.sh`、`Oreo/tools/lua_sync/lua_sync.py`）历史未带静音，本轮未改，记录。
- **其余 Round59 QA**：Minor m1 文档首次/final 数据混用已用 errata 区分（首次 NativeAOT pack `c37c5958…`；final 重发布 pack `f066b7ea…`，结果/哈希/transcript 不变）；Nits N1（脚本可加绝对断言）/N2（483 非空行 vs 535 raw lines）/N3（519 prefixes 含 len=0）记录，不阻塞。

## 2. UI Phase B1 — ABI + C# guarded bridge（ui-abi-r60）

报告：`docs/acceptance-history/ui-phaseb-abi-r60-2026-12-20.md`、`artifacts/ui-abi-r60/REPORT.md`。

- **ABI append（major 1.0 不变，append-only lock OK）**：原 15 个 HostApi 字段/offset 0…104 不变；追加：
  - offset **112** `UiSubmit`/`ui_submit(ctx, frame_ptr, frame_len:u32) -> i32`
  - offset **120** `UiPollInput`/`ui_poll_input(ctx, out_ptr, out_cap:u32) -> i32`
  - offset **128** `UiReset`/`ui_reset(ctx) -> i32`
  - offset **136** `UiScreenInfo`/`ui_screen_info(ctx, out: *mut OreoUiScreenInfo) -> i32`
  - **`OreoHostApi` 112→144B**；新 **`OreoUiScreenInfo` 16B**：`width:u32@0`, `height:u32@4`, `generation:u32@8`, `flags:u32@12`（bit0=Active；inactive = flags0/width0/height0/generation保持）。
  - **`HostCapabilityUiV1` = 1UL**（bit0；`OreoHostCapabilities.UiV1=1UL`）。
  - `tools/abi_gen/abi_gen.py` 生成：C# `Abi.g.cs`（4 constant classes、85 IDs、42 C# structs/22 wire）、Rust 生成（20 Rust-present structs、每 crate 16 aliases、350 Rust assertions：ext-native147/Oreo147/bridge56）；lock 仅新增两 IDs；`abi_gen --check` PASS。`ext-native` 4 slots `None` + size144/ScreenInfo16 tests；bridge forwards engine host。
- **C# SDK `extensions/src/Oreo.Extensions.Sdk/UiHost.cs`**：`ExtensionContext.Ui`→`ExtensionUi`：`IsAvailable`/`Generation`/`IsReady`/`LastStatus`、`TryGetScreenInfo`/`GetUiScreenInfo`、`TryUiSubmit`/`UiSubmit`、`TryPollUiInput`/`PollUiInput`、`TryUiReset`/`UiReset`、`Pump(Func<UiNode>)`；`UiScreenInfo` record、`UiHostException`。调用前 guard：`_host!=null`、`StructSize>=144`、ABI major==1、capability bit、四个 slots non-null；不满足返回 `Unsupported`/false/明确异常且 **0 callbacks、不触碰 offset≥112**；legacy 112B host 照常走 legacy 调用。状态映射复用 `OreoStatus`（0/1/2/3/4/5/6/7/8/9）；poll 负值取 `-code`；空 submit 本地 `InvalidArgument`；poll 上限 2068B、framing 校验、队列增长重试≤3；`Pump`：screen info→active→fresh UiBridge on first/generation change→drain Events→Dispatch→Sync→submit；submit 被拒→discard bridge+TryUiReset+LastStatus；malformed Events→Internal+reset。
- **C# harness `artifacts/ui-abi-r60/csharp-tests`：395 passed / 0 failed**（0 warnings）：layout/offset、112B canary（含有效指针 lookalike）、**112B host 位于可读页尾+后接 PAGE_NOACCESS**、StructSize 0/104/111/112/128/143、ABI major mismatch、缺 capability、每个 null slot、callback args/status 映射、两次 poll 契约、invalid lengths、queue growth、完整 Pump 生命周期、真实 `UiOverlayDemo` component（初始8 ops→3 nodes→4 runs/14 instances，click→SetText(Toggled)，second click→Toggle，generation rebuild，legacy-host idle log）。
- **样例**：`UiOverlayDemo`（component `demo.ui.overlay`，纯 FrameEnd，无 SaveFields/world mutation；panel `overlay.panel (24,72) 248x108`、title `overlay.title (36,82) 224x18 "Oreo UI Overlay"`、button `overlay.toggle (36,110) 120x30 "Toggle"↔"Toggled"`；调用 `context.Ui.Pump`）；`Pack.UiOverlay` NativeAOT publish PASS（1,391,104B，SHA-256 `38c3e917…d965933`）+ `Pack.CoreClr.UiOverlay` + `manifest.coreclr.ui-overlay.json`；`build-and-test.ps1` host_struct_size 检查 144、publish Pack.UiOverlay、lead 补 CoreCLR UiOverlay build block。
- **回归**：所有 52 C# 项目 build（0 failed）；UiHeadless 116/116；qa-f1 harness 94/94；qa-minor 98/98；object 305/305；ext-native 7/7；bridge check PASS。

## 3. UI Phase B1 — Rust VUI1 decoder/mailbox + real `Gui`/`HudPaint` `ExtUiHost`（ui-host-r60）

报告：`docs/acceptance-history/ui-phaseb-r60-2026-12-20.md`、`artifacts/ui-phaseb-r60/REPORT.md`。**状态：R60 headless CPU 真实类型部分完成；真实 app render/GPU/input callsite 接线留 R61（未声称真实 GUI 渲染了扩展 UI）。**

- **Core wire/mailbox**：
  - `Oreo/src/util/ext_ui_wire.rs`：严格 VUI1 Submit decoder（magic/version/kind/count/tags/serials/parents/kinds/init count/kinds/i32+bool ranges/严格 UTF-8/string+64KiB frame cap/trailing bytes；owned ops；无 untrusted-sized alloc；无 panic）；Events encode/decode（32B ClientEventRecord，handle `(5<<48)|serial`）。
  - `Oreo/src/util/ext_ui_mailbox.rs`：有界 Mutex mailbox，单 owner token；≤256 frames/≤4MiB pending/≤64KiB per frame/≤256 events/≤64 per poll；two-call poll；owner-only reset；per-token screen info；quarantine+generation bump+单条 `oreo_ext_ui` log+reset 恢复。
  - 单元测试 **20/20 passed**（11 wire + 9 mailbox；`core-ext-ui-tests.log` 为独立 rustc harness 对 exact sources `--edition=2024 --test` with `deny(unsafe_op_in_unsafe_fn)`/`deny(unused_must_use)`；完整 Cargo lib run 见 §6）。
- **Host API production（`Oreo/src/sim/ext_native.rs` 仅 production region；mod tests 由 build-split 负责）**：`NativeState._hosts: Vec<Box<OreoHostApi>>`；每 runtime 一个 144B table，`ctx` = 该 table 的非空地址（opaque token）；`new_runtime_host_api()` 设 `capabilities=1` 与四 callbacks @112/120/128/136；register token before initialize，init failure unregister+drop，success keep `_hosts`。`host_ui_submit/poll_input/reset/screen_info`：null frame/out guards、len>64KiB pre-slice 拒、poll 错误负 `-status`、screen info 填满16B；状态 0/1/4/6/7/9；首个有效非空 Submit 认领 owner；Reset 清 quarantine+queue Reset，下一次 render boundary bump generation；quarantine 立即 bump generation+清 pending/events；非 owner poll 当 active+owned 时返回 inactive view。
- **Client ExtUiHost（`Oreo/src/app/ext_ui/{mod.rs,host.rs,tests.rs}` + `Oreo/gui` Layer::Extensions）**：
  - `Oreo/gui/src/gui/layers.rs` 新增 **`Layer::Extensions`**（Overlay 与 Modal 之间，ALL len 6、remove_all [false;6]）；`gui.rs` roots `[...;6]`；`paint.rs` layer-order test 更新。
  - `Origin::External(4)`；允许 kind 仅 Panel/Dialog/Text/Button（其他合法 VUI1 kind 拒为 Unsupported）；ops 全量事务校验后才触碰 Gui（未知/重复/已移除 serial、坏 parent/非容器、1024 ext node 上限、Gui 共享 others-limit）；`Prop::Rect` X/Y/W/H 绝对帧像素；Name/Label SetText；host solid theme（panel 64/64/64；button normal64/hover96/pressed32/disabled40；text white/disabled140）；Clickable/Hoverable/Focusable 放 ExtNode sidecar；reconcile events；真实 **`HudPaint::build_from`**（solid fills + 真实 `BitFont` glyph runs，`HudSpace{origin:[0,0],scale:1}`）；仅在 ext roots 存在时 `gui.layout(viewport)`；stock/other-origin nodes/paint 完全不动；`picture_key()` 供 R61 redraw gate。
  - Input API：`pointer_moved`（hover leave/enter，返回是否在 ext interactive 上）、`pointer_button(...,down)` 仅左键（press hit=topmost shown enabled Clickable；仅 sidecar Focusable && Button 才拿 focus；release-inside Click；drag-out cancel；captured release 始终 consumed；未 capture release false；press outside 仅当持有 focus 时清 keyboard focus 且返回 false）、`key_edge(Tab/BackTab/Enter/Escape)` 仅 ext keyboard focus 持有；Tab 只在 shown enabled focusable Buttons（paint 顺序）循环；Enter Click focused clickable；Escape 清 focus；否则 false。
  - `render_frame`：active/viewport/owner 变化清理 overlay + bump generation + mailbox drain/apply/quarantine/publish/HUD rebuild；deactivation 清 overlay、丢 mailbox owner/queues。
- **测试**：`cargo test -p vera20k --lib --offline --features test-focus,tests-app app::ext_ui::tests -- --test-threads=1` → **15 passed / 0 failed**（0.03s；`client-ext-ui-tests.log`），覆盖 golden initial/toggled（8 ops→3 nodes→4 runs/14 instances；toggled 15 glyph instances）、multi（4 nodes/6 runs）、hover/press/release click + 32B click record vs golden、focus/keyboard policy、Tab 跳过 disabled/hidden/Text、reconcile、reset/viewport/owner/deactivation、invalid wire no-op、8-case semantic failure clears+quarantine+recover 保持 stock+wasm nodes、1024/1025 limit、pending/event overflow、stock baseline 不变、overlapping hit test、picture_key。Core wire/mailbox 20 passed；`ext_native_host_contract` 4/4 passed。
- **R61 清单（未做，详见 REPORT §6）**：①`MatchState` 持有 `ExtUiHost`；②`App::render_frame` 调 `host.render_frame(&mut dialog_ui.gui_mut(), Some(&bit_font), &mailbox, frame_w, frame_h, active)`；③renderer 上传 `host.hud().instances()` 到真实 GPU buffer/记录 runs，在 module Overlay 后、tooltips/modals 前绘制 `Material::Solid`/`Material::Glyphs`；④`picture_key` 折入 `StillFrame::Battlefield`/禁用 still；⑤真实输入 callsites（normal/replay pointer move/press/release、Tab/BackTab/Enter/Escape，honor consumed/capture）；⑥pause/menu/load/leave/scenario reset/restore 时 deactivate/clear；⑦真实 `-SPAWN -NOAUDIO` `UiOverlay` probe/trace/control 证据（logs/readback，非 CUA）。**当前只证 CPU headless 真实 Gui/HudPaint 类型，不是真实客户端 GPU 画面已显示扩展 UI。**

## 4. 编译优化第三阶段：ext_native host-contract 测试拆分首切片（build-split-r60）

报告：`docs/acceptance-history/build-time-split-r60-2026-12-20.md`、`artifacts/build-split-r60/`。

- **落地**：`Oreo/src/Cargo.toml` 新增显式 `[[test]] name="ext_native_host_contract"`, `path="tests/ext_native_host_contract.rs"`, `required-features=["test-support"]`；新 `Oreo/src/sim/ext_native_test_support.rs` 作为 `sim::ext_native` 子模块（仅 `test-support` feature 编译，7 行声明是 production 唯一改动）提供最小安全 facade（`with_world_guard`、`with_world_depth_override`、`with_safe_dispatch_frame`、safe null-context `host_get/set/action/modify`、`IniValueBuffer`/`host_ini_value`、`DecisionReadOnlyScope` 等）；仅暴露 4 个搬出 tests 所需内容，不放宽生产 API。
- **迁移 4 个纯 Host-contract 测试**（原断言/注释保留，decision test 用 public `entity_mut_for_test`/`Health::set_for_test`/`houses()` 替代私有字段）：`world_guard_bounds_reentrancy_depth_and_host_access`、`host_callbacks_refuse_over_depth_and_foreign_thread`、`host_ini_value_reads_final_merged_extension_metadata`、`decision_hooks_refuse_host_writes_with_status_8`。`ext_native.rs` `#[test]` **47→43**，integration **4**，总数仍 47；剩余 mod tests 区除删4测试+4行注释外 byte-identical，无丢失/重复。
- **接线**：`test-engine.ps1` 在 pack 校验后、Pack.All 前新 section 运行 `cargo test -p vera20k-core --test ext_native_host_contract --features test-support --offline -- --test-threads=1`，失败即 throw；`measure-build-times.ps1 -Round 60` 增加 `-ExtNativeHostContractBuild/-ExtNativeHostContractIncremental/-ExtNativeTestSupportRebuild` 与 post-split `-DevCoreTestRebuild` 记录；脚本 parser 0 errors。
- **实测（共享有负载机器）**：
  | 测量 | Cargo Finished | wall | exit |
  |---|---:|---:|---:|
  | 新 integration target 首次构建（冷 `test-support` lib variant） | **4m 47s** | 287.2s | 0 |
  | 仅改 `src/tests/ext_native_host_contract.rs` 后增量重建（无争抢） | **7.33s** | 7.5s | 0 |
  | 仅改 facade `src/sim/ext_native_test_support.rs` 后重建 | **1m 24s** | 84.6s | 0 |
  | 同一增量但被 ui-host client build 锁争抢 | 5m 08s（含 `Blocking waiting for file lock`） | 309.1s | 0 |
  - Integration run：**4 passed / 0 failed**（0.03s）；target exe **23,199,744B** + PDB 113,930,240B（vs monolithic Round59 193.4MB exe/701.5MB PDB）。
  - Post-split monolithic `--lib` rebuild：attempt1 exit101/wall361.3s，仅因 ui-host 新 `ext_ui_mailbox.rs` 旧测试 11×E0133（非 ext_native/moved/facade）；ui-host 修复后 attempt2 在 10m45s 时被 timebox 取消、无 pass/fail 声称。**lead 最终 `test-engine -Full` 为权威（见 §6）**。
  - 意义：改这 4 个 host-contract 测试的循环从 7–15 分钟降到 **7.5 秒**（~60–120×）；facade/库 edits 1m24s；首构建一次性 4m47。剩余 43 个 ext_native tests 仍编译进 monolithic `--lib`，下一片继续迁移高价值/独立测试组。

## 5. QA Round59 只读复评（qa-round59-r60）

`artifacts/qa-round59-r60/REPORT.md`：**M1 Major 音频未静音**（已在 §1 修复并 muted 重跑）；Minor m1 首次/final 数据混用（errata）；N1 脚本可加绝对 credits/事件计数断言、N2 warning 行统计口径、N3 519 prefixes 含 len0；Verified OK：F1 snapshot/生成 loader 捕获-恢复完备、F2/F3/F4/m1 修复有效（harness 94/94 重跑）、真实客户端 logs 的 5000→5003→5008/自动对象 handles/203-line transcript/双后端哈希/回放一致、build-opt2 基线 13m35/815.6s 证据与回退诚实、文档/计数与提交一致。

## 6. 最终验证（Round60）

- `abi_gen --check`：PASS（append-only lock OK；HostApi144/OreoUiScreenInfo16）。
- `build-and-test.ps1`（含 UI ABI144 校验、Pack.UiOverlay NativeAOT publish、Pack.CoreClr.UiOverlay build、全部既有 packs/probes、ext-native 7/7、bridge13、TypedIniProbe13/13、UI headless116/0）→ **`ALL BUILD AND PROBE CHECKS PASSED`**（`artifacts/round60-build-and-test.log`）。
- `test-engine.ps1 -Full` → **`ENGINE REGRESSION CHECKS PASSED`**（`artifacts/round60-test-engine.log`）：新 `ext_native_host_contract` integration target **4 passed / 0 failed**；core `--lib` **6540 passed / 11 WAIVED known baseline failed / 605 ignored = 7156 total**（29.73s；Round59 lib 6524 −4 moved +20 new util::ext_ui = 6540；所有对象/typed-ini NativeAOT/CoreCLR tests ok；无新增失败）。**合并计数：6544 passed / 11 WAIVED baseline failed / 605 ignored = 7160 total**（6540 lib + 4 integration；+20 相对 Round59）。另有 client crate 专项 `app::ext_ui::tests` **15 passed**（`cargo test -p vera20k --lib --features test-focus,tests-app`，不包含在 test-engine 的 core lib 计数内；日志 `artifacts/ui-phaseb-r60/client-ext-ui-tests.log`）。
- 真实客户端 muted 验证：`client-probe-e2e.ps1 -Runtime NativeAOT` exit0 PASS（`round60-client-probe-audio-check.log`）与 `-Runtime CoreCLR` exit0 PASS（`round60-client-probe-audio-check-coreclr.log`），两者均通过脚本 fail-closed 音频标记断言（日志无 `AudioIndex: loaded`/`SFX output buffer:`/`Music track not found:`）；`client-ext-e2e.ps1 -Pack Round47` exit0 PASS（`round60-client-ext-muted-check.log`）；脚本 parser 0 errors。UI Phase B1 未发起真实客户端 GUI（R61 待接线），因此未用无声音频的 UI overlay 实机结果做声称。
- qa-abi C# harness 395/395；ui-host client app tests 15/15；standalone core 20/20；build-split integration 4/4；samples 52 projects build；UiHeadless116/116；qa-f1 94/94；qa-minor98/98；object305/305；ext-native 7/7。
- 提交：见最终汇报。总报告：`docs/acceptance-history/round60-ui-phaseb1-build-split-audio-2026-12-20.md`（本文件）、`ui-phaseb-abi-r60`、`ui-phaseb-r60`、`build-time-split-r60`；QA `artifacts/qa-round59-r60/REPORT.md`。

## 7. 下一步（Round61）

1. **UI Phase B2 真实 app 接线**（REPORT §6 清单）：MatchState 持有 ExtUiHost、App::render_frame 调用、renderer GPU buffer/draw pass（ext Solid/Glyphs after module Overlay before tooltips/modals）、picture_key 进 redraw gate、normal/replay pointer+keyboard callsites、teardown clearing；真实 `-SPAWN -NOAUDIO` UiOverlay probe/trace + stock control + 既有三 pack 回归；可选 readback/screenshot 但不使用 CUA/未静音启动。
2. **编译拆分第二片**：继续迁移更多可独立 ext_native tests / 将 UI util tests 分组，降低 `--lib` 体积；measure-build-times -Round61。
3. **F1 剩余事务/F6**：engine 更高层 snapshot 拒绝后的 OEXT rollback、AutoScriptHost/组件 trailer rollback、engine epoch id。
4. §16/§17 补强与 D6/D8/D7/F2/F4 积压；QA N1 更严格 ledger 断言；无头/真实客户端脚本保持 `-NOAUDIO` + 无音频标记 fail-closed。

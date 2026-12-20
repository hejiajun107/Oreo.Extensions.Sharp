# Round 62 / Night Sprint 总览（2026-12-20 23:08 → 2026-12-21 01:10）：真实客户端 UI 像素可见+真实 OS 输入、QA 事务/epoch、C# fast loop/ABI 矩阵、对象扩展与强类型 INI 扩面

依据更新版阶段评审 §19（`specs/oreo-csharp-stage-review-2026-12-19.md`，root `aec9c35`）。期间 00:30 左右发生一次误关机，全部源码/文档/artifacts 持久化；恢复后自然完整重跑 `test-engine.ps1 -Full` 通过。所有真实客户端运行均为隐藏窗口 **`-SPAWN -NOAUDIO`**，音频初始化标记 0，无 CUA/全局输入。

## 0. 最终验证（自然完整，非分段拼接）

- **`test-engine.ps1 -Full`（重写后自然完整跑完）**：`r62-final-complete`，`artifacts/testflow-r62/engine-runs/r62-final-complete/`，**PASSED / exit0 / 320.52s**；40 sections 全 PASS：
  - integration `ext_native_host_contract` **5 passed / 0 failed**（exe sha `80e6193d…`）；
  - Pack.All **47/47**（含 txn F5/F6 `host_ui_submit_guards_precede_limit_and_native_state_drop_unregisters_tokens`、epoch 两个 Rust env tests、typedini NativeAOT+CoreCLR 均 PASS）；
  - full core lib **6544 passed / 11 WAIVED known baseline failed / 605 ignored = 7160 total**（25.93s；11 失败名单与既有 baseline 一致，无新增失败；core test exe 193,600,512B mtime 01:05:09 sha `35a4ac30…`）；
  - **合并：6549 passed / 11 WAIVED failed / 605 ignored = 7165 total**（+3 vs R61：txn F5/F6 1 + epoch NativeAOT/CoreCLR 2；R61 6546 +3 =6549）。
  - 审计：script sha `74fa12a3…`；记录 tree start/after/end、cargo/rustc 版本、exe path/size/mtime/sha256、每 section log+exit+result、`RUST_MIN_STACK=16777216`；full suite 失败仅已知 11 baseline，`withinBaseline=True`。
- `build-and-test.ps1`：最新 packs 已由 `fast-csharp.ps1 -AllPacks` 重新发布（最终 SDK/generator：SDK dll 00:56:01 sha `642fce37…`；Pack.TypedIni NativeAOT sha `e927933e…`；CoreCLR TypedIni sha `327834a6…`；TypedIniClientProbe `c06be657…`；ran `sync-allpacks` 在 r62-final-complete 前完成）。R62 没有单独重跑完整 `build-and-test.ps1`（其 packs 重建覆盖已由 AllPacks 与 test-engine 证明）；Round63 最终验证再跑一次。
- 真实客户端最终 runtime 边界：**UI pixel/OS input 证据绑定 exe `69182f74…b8e6`（142,838,272B，00:08:55）**，它包含 R62 UI 渲染修复、OS 输入 callsites、txn/epoch（截至 00:08 的代码）。之后 epoch 为修复 F7 于 00:55:34 改了 `ext_native.rs` restore flag（只影响 snapshot restore 的 typed cache 通知）；因此**当前源码树 mtime 比 exe 新，`fast-csharp -RequireFreshHost` 现在会报 HOST STALE**；核心测试二进制已包含该修复并由自然 test-engine 通过。Round63 计划重建最终 client exe 并在其上重跑 pixel/OS/fresh fast loop。fast-csharp 的 fresh-host PASS 测量（final-default 19/19 68.96s/1088 checks；final-allpacks 42/42 180.24s/1088 checks）在 69182F 与树匹配时有效并保留日志。
- 误关机恢复：00:30 左右关机导致 `r62-final-natural` 编译中断、无进程残留；Oreo/root 修改与 artifacts 全部在盘。恢复后 `r62-final-complete` 自然完成；无 commit 丢失；所有代理已完成/冻结。

## 1. UI Phase B2 像素级独立验证 + 真实缺陷修复（ui-capture-r62）

报告：`docs/acceptance-history/ui-pixel-r62-2026-12-20.md`、`artifacts/ui-pixel-r62/REPORT.md`；脚本 `client-ui-pixel-e2e.ps1`；预览 `artifacts/ui-pixel-r62/previews/panel_comparison_strip.png`（可见灰 panel、白字 "Oreo UI Overlay"、按钮 Toggle/hover 亮灰/Toggled）。

- **新增 test-only 真 swapchain PPM 读回**：`VERA20K_UI_CAPTURE_DIR` + `VERA20K_UI_CAPTURE_FRAMES` 在所有 draw（含 colour-vision）之后、`hand_off_frame` 前 copy `output.texture`（`src/render/frame_readback.rs`、`src/app/frame.rs`）；unset 时零 GPU 资源/零行为变化；无 ABI 变更。
- **首次像素运行（pre-fix exe `6fc4d374…`）推翻“trace=drawn 即可见”**：trace 记 applied/drawn runs=4 instances=21，但捕获帧声明 panel 区域 `(24,72)-(272,180)` 全黑、mod-static 与 control 像素相同、hover/click 改 0 px；保留 `artifacts/ui-pixel-r62/pre-fix-6fc4d374/`。
- **真实根因**：`ExtUiHost::render_frame` 用 `HudSpace{origin:[0,0],scale:1}` 构建 HudPaint，却由 `ui_camera_bind_group` 绘制；shader 要减 `camera_pos`，UI camera 带世界滚动（`ui_camera_pos=[-600,2742]`），raw `[24,72]` 被投到 `[624,-2670]` 出屏。既有 ui_modules 会将 camera 作为 HudSpace origin，ext UI 漏了。
- **修复**：`app/ext_ui/host.rs` 新增 `render_frame_at(..., origin,...)`；`app/ext_ui/mod.rs` 传 `[camera_x.round(), camera_y.round()]`；旧 `render_frame` wrapper 保持测试/teardown 兼容；`draw_passes.rs` 加 env-gated `VERA20K_UI_DRAW_AUDIT` one-shot（unset inert）。Fix exe：**142,838,272B，00:08:55，SHA-256 `69182f743966268a20217967c7e86e1dac49362826e4300b51e9a3896096b8e6`**（`cargo build --bin vera20k --offline` exit0，22m08s 含锁等待）。
- **最终独立像素 PASS（e2e-run EXIT0 00:18:43，summary PASS；32 PPM 全解码；Python 只读 PPM 字节+几何声明）**：
  - 固定帧 79 control vs mod-static：**panel 内 26,784/26,784 px 改变（100%），panel 外 0 px**；diff bbox 恰为 `[24,72,272,180]`。
  - 重复性：同 launch 对 control2/mod-static2/mod-input2 在共享帧 byte-identical；stock 仅 bottom-bar 60px 噪声（controls 间也有）。
  - 静态：panel fill `#404040` 26,283/26,784（98.13%），白 glyph ink 501 px；title "Oreo UI Overlay" 328 ink px / **13 connected glyph components** bbox `[36,86,119,98]`；button 正常 fill `#404040` 3,427/3,600，label 162 ink px / 6 components bbox `[39,114,72,126]`；静态 panel 在各帧完全相同。
  - Hover f45 vs initial f20：panel 内 3,427 px 改变，全部在 button rect；fill **`#404040 → #606060`**；title 不变；panel 外 556 px 为 stock 动画。
  - Toggled f79 vs hover f45：panel 内 **34 px 改变，全在 button glyph 区域**；label ink 162→196 px，components **6→7**；前缀 Toggle 各 glyph component 完全相同，新增第 7 个 `[73,114,79,123]` 即 "Toggled" 的 `d`；title 不变；panel 外 225 px 为 stock 动画。
  - Toggled f79 vs untouched static f79：panel 内 3,427 px 全在 button rect；title 不变；panel 外 272 px（unit bar `[1108,612,1176,616]`）为 probe-run stock 动画，明确不归因 overlay。
- 验证辅助：`client-ui-e2e.ps1` 在 final exe 重跑 PASS（trace/sim/replay；mod hash `1245166694513018886`，stock `14373497648463706353`；spawn Name `OreoUiProbe` 与 pixel 脚本 `OreoUiPixel` hash 各自一致）。
- **边界**：hidden debug offline 180 frames；PPM stored swapchain bytes（无 DWM/HDR/colour-profile，colour-vision Off，无 alpha）；无人工可见窗口/CUA；stock 动画 confounds 已量化；final exe 69182F 早于 F7 restore-flag 改动（§0）。
- **Pack 哈希提醒**：pixel/OS input 测试的 hash-pinned 副本 `Pack.UiOverlay.dll` = `b3d1898f…b775`（1,397,248B @23:38:09）、CoreCLR `67e87a26…aac2`、bridge `7ea4eb17…`；之后 00:21 的 canonical publish `c09fa8f4…` 是后续重发布，**不改变已验证证据**（副本仍 pinned b3d）；文档以证据 pin 为准。

## 2. 真实 OS 窗口消息输入、键盘/生命周期/CoreCLR/分辨率（ui-input-r62）

报告：`docs/acceptance-history/ui-input-r62-2026-12-20.md`；脚本 `client-ui-os-input-e2e.ps1` + `client-ui-os-input-helper.ps1`；证据 `artifacts/ui-input-r62/{summary.json,transcripts,logs,work}`；pre-fix archive `exe-6fc4d374/`。
- **无 CUA/无全局输入/无前台切换**：helper 仅按 PID 找到自家 hidden HWND 并 `PostMessageW(WM_MOUSEMOVE/WM_LBUTTONDOWN/WM_LBUTTONUP/WM_KEYDOWN/WM_KEYUP)`；import audit 无 SendInput/SetCursorPos/SetForegroundWindow/SetFocus/SetCapture；`VERA20K_UI_PROBE_*` 环境变量被清空并断言不存在；全部 `-SPAWN -NOAUDIO`、hidden、180 frames、exit0、clean shutdown、音频标记 0。
- **最终 exe `69182f74…b8e6`：`ok=true result=PASS failures=0`，6/6 clean cases + CoreCLR replay matrix PASS**（`exeFrozenDuringRun=true`, `packSourcesFrozen=true`）：
  1. `control-nopack`：real OS mouse at (96,125) → **0 ext/overlay trace**。
  2. `mouse-nativeaot`：真实 WM 鼠标 → hover serial3 → press/focus/click serial3 → C# `Toggle→Toggled clicks=1` → applied instances 21→22 → drawn 22；external click (10,10) → hover leave + focus none，无 press/click/toggle；第二击 → Toggled→Toggle clicks=2、instances 回 21；两个 rapid clicks → C# clicks=3、4 same frame34，最终 Toggle，无中间 applied22/drawn22。
  3. `keyboard-nativeaot`：OS click 设 ext focus serial3；真实 Tab → `ui key key=Tab consumed=1 focus=3`；Shift+Tab → `key=BackTab consumed=1 focus=3`（不暂停/不清/不 toggle）；Escape#1 consumed→focus none、no pause/clear；Escape#2（ext focus 失效）→ stock pause → `ui overlay cleared gen=2 reason=inactive`；真实 OS click pause-menu Resume @ window (2475,1364) → **applied gen=3 instances=21**、C# generation=3 toggle=Toggle clicks=1 frame57；leave → cleared gen=4 inactive。
  4. `enter-shadow`（negative finding）：real Enter with initial focus none 先开 chat（IME InGameChat），**0 ext key/click/focus/toggle**；Escape 关 chat。**初始无 pointer focus 时 Enter 被 chat 抢占；Tab alone 初始也不被 ext 消费**（stock-tab-probe 显示初始 Tab 打开 stock skirmish dialog 并清 overlay）。键盘模式需先 pointer press 到 focusable Toggle。已如实记录，Round63 可决定优先策略。
  5. `coreclr-ui`：CoreCLR `Pack.CoreClr.UiOverlay` backend 2 自动加载（manifest/bridge/pack sha 由 client 校验）→ real OS hover/click → C# Toggle→Toggled clicks=1 frame=8 → applied 21→22 → drawn22；Tab consumed focus3；Escape consumed focus none；hash `1245166694513018886`。
  6. `resolution-1600x900`：`[VERA] GameResolution=1600x900`，hidden client 1600×900、C# screen=1600×900、applied/drawn frame=1600x900；OS (96,125) 1:1 → hover/press/click → Toggle→Toggled clicks=1 frame9 → instances22 drawn22。
- **CoreCLR replay matrix**：control-noext exit0 hash control；control-with-coreclr-pack exit1 startup hash differs；coreclr-with-ext exit0 hash mod；coreclr-noext exit1；normalized replay identical（paused keyboard run 多1条 SynchronizedRecord，由真实 Resume click 引起，不改变 final hash）。
- **边界**：仍 trace-level 输入验证（像素由 §1 独立提供）；初始 focus none/Enter chat shadow/初始 Tab stock；disabled/hidden/right/middle/wheel/hardware double-click 未 OS 测；仅 2560×1440 与 1600×900（ZoomGeometry window 1:1），未测 zoom/letterbox/DPI；Resume 是计算位置真实点击；硬件 dblclick winit class 无 CS_DBLCLKS。
- 与 §1 合计：**真实 GPU 呈现像素可见/正确 + 真实 OS 窗口消息路径（鼠标/键盘/暂停/恢复）+ CoreCLR + 1600×900**，D1/D12 仍 PARTIAL（人工可见/像素 diff 与 OS 输入已证，但缺 OS 初始键盘可达性/disabled/zoom/DPI/人工验收）。

## 3. Typed INI 扩面 + cache epoch + 真实客户端逐值探针（typedini-expand-r62）

报告：`docs/acceptance-history/typedini-expand-r62-2026-12-20.md`、`artifacts/typedini-expand-r62/`。
- **类型扩展**：`[Flags]` enum `ReadFlags<T>`（仅 Flags 允许多名字组合；非 Flags 维持 F2 单成员拒绝）；nullable 值类型（`int?/uint?/long?/ulong?/float?/double?/bool?/enum?/flags?`）；bounded `int[]`/`string[]`（≤64）。Generator 支持默认值（flags 单成员/覆盖组合、nullable explicit non-null/null、数组 raw comma string 或 C# 数组常量）；对 `string?`、`int[]?`、`List`/其他数组/struct 报 OREO008，Min/Max 误用 OREO009。旧 13 个 probe 检查保留，现 `TypedIniProbe` **24/24**（flags/nullable/arrays/invalid/epoch cache）。
- **cache/rules epoch**：`OreoTypeExtensionRegistry.InvalidateAll()/Clear()`；`OnScenarioEpoch(ulong)` 改为 **revalidate**：新 epoch 下下次读重新读 Host raw 全部值并重建；若 raw transcript 完全相同返回同一 immutable 实例并 retag 新 epoch（同 match restore 保持引用身份），任一值变化返回新实例，解析失败丢 stale 且不缓存。
- **F7 回归修复**（自然 test-engine 早期发现）：原生 Pack 在 snapshot restore 触发 epoch 导出，旧 eager clear 导致 consumer `_configByHash` 引用身份破坏（3×1,000,000 + 4×1,000 sentinel）。最终修复：epoch-r62 generator 用 bit63 `RestoreFlag`，restore 只清 OEXT/auto、跳过 typed cache 失效；fresh epoch 仍调用 typed revalidate；`TypedIniConsumerComponent` 审计 map 按 `OreoTypeExtensionRegistry.Epoch` 变化清理。最终 SDK/CoreCLR/NativeAOT packs 哈希见 §0；自然 test-engine 的 typedini NativeAOT+CoreCLR 两 section **均 PASS**，Pack.All 47/47。
- **真实客户端逐值探针**：新 `TypedIniClientProbe`/`Pack.TypedIniClientProbe` + `typed-ini-client-probe.ps1`（PS5.1，muted hidden `-SPAWN -NOAUDIO`，fail-closed audio）；最终 evidence 在 exe `6fc4d374…`（R62 pre-pixel-fix）与 pack `deaae526…5f88`（F7 前），result **PASS**：70 normalized probe lines byte-identical across two fresh launches；**64/64 values** over frames 1/60/120/180（16 props×4）：AuraRange5 default、Strength300、Sight8、Crusher true、Accelerates false、ImmuneToVeins true、MovementZone Normal、VehicleCategory AFV、Name "Grizzly Battle Tank"、VeteranAbilities flags=15（STRONGER,FIREPOWER,SIGHT,FASTER）、Owners British|French|Germans|Americans|Alliance、AuraTags alpha|beta、Costs[700]、AuraLevels[]、AuraShield null、TechLevel2；`InvalidValueProbeExt.Armor←"heavy"` 在每帧确定性抛同消息 `OreoTypeExtensionException`，180 invalid reads 全 ok；control typed lines=0；replay-verify matrix PASS（control/mod 仅匹配 pack 复现 hash；mod hash `15973673867785956862` vs control `144049588925382650`）。**final F7 SDK/registry 重建后 pack `c06be657…` 未重新真机 launch**（单场景语义不变；Round63 最终 exe 重跑）。
- **未修/限制**：QA F4 minor——数组字面量默认值 `Default = new[]{…}` 尚未强制 MaxCollectionItems=64，`string[]` 字面量不拒 whitespace-only；raw-string defaults/authored values 已强制。无 struct/集合（除 int[]/string[]）；nullable missing/empty 不可区分；数组非 deep-immutable；无自动 rules-change 检测，依赖 host/engine 调 epoch/invalidate；真实客户端仅 MTNK/NativeAOT/单场景；真实帧 typed Rust 测试已由 test-engine 通过。

## 4. ObjectExtension 扩面（objext-expand-r62）

报告：`docs/acceptance-history/objext-expand-r62-2026-12-20.md`、`artifacts/objext-expand-r62/`。
- **`[SaveField]` 新类型（OEXT v1 向后兼容）**：enums/`[Flags]`（底层 byte/sbyte/short/ushort/int/uint/long/ulong，任意 bit pattern）；nullable primitives/enums/OreoRandom（0=null,1=present+value）；`T[]`/`List<T>`（primitives/enums/OreoRandom/string；int32 count，-1=null,0=empty；string 7-bit 长度+strict UTF-8，最大 1,048,576 elements/bytes；save oversize/null element/unpaired surrogate 抛 InvalidOperationException 不截断；读 invalid tag/count/length/UTF8/truncated/trailing 抛 InvalidDataException→loader VersionMismatch7，live unchanged）；新 `ObjectFieldCodec.cs`。旧 OEXT 字节/accessor 保持（old accessor sha `07D187B8…` 不变）；不支持 Dictionary/jagged/多维/nullable-element/nullable collection/custom struct → OREO006；readonly/const SaveField → OREO011。
- **per-instance callback exception isolation**：所有自动 relay 的 ObjectExtension hooks（Techno/Anim/Bullet 各回调/sweep removal）逐个 try/catch：失败计数+`ctx.Log`（type/category/handle/hook/frame/error），**fail-open 返回 0**，其他扩展/对象/Anim/Bullet 继续；mutated-before-throw 保留、实例下帧重试可恢复；removal finally 仍移除；OutOfMemory/StackOverflow/AccessViolation 不 catch；新 `CallbackFailureCount`/`CallbackFailureCountOf<T>()`。不 rollback partial mutations、不 quarantine、不限速；普通组件/脚本回调未改。
- **Anim/Bullet、multi-pack、NativeAOT/CoreCLR**：新 `ObjectExtAdvancedDemo` + `Pack.ObjectExtAdvanced`（NativeAOT 1,366,016B sha `E6FC8050…`）/`Pack.CoreClr.ObjectExtAdvanced`（零组件），覆盖 Techno/Anim/Bullet relays 含 Detonate/Remove/sweep + 注入 faults；sidecar pack 同 handle 11/22/33 独立 stores/envelopes；跨 envelope load status7 保状态。
- 验证：CoreCLR 与 NativeAOT harness 各 **234/234 PASS**；状态 byte-identical（pack A 7,420B sha `5B7DF5D6…`，sidecar 197B `A2C45194…`）；transcript 相同；17 mutations+1,549 prefix truncations 全部 status7 live unchanged；existing object host 305/305、qa-f1 94、qa-minor 98、qa-txn 34 pass；性能 indicative 100k benign updates 3 extensions CoreCLR 84ms（0.84µs/update）/NativeAOT 25.6ms（0.26µs/update）非 gate。
- **未做**：新 packs 的真实引擎 Anim/Bullet 帧（目前 real generated dispatcher code + fake host，仅 C# harness；已披露）；structs/Dictionary/nested 不支持；无自动 schema migration；多 pack real-engine 未跑。Round63 可加 real-engine Anim/Bullet 测试。

## 5. 事务/epoch/F5/F6 收口（txn-app-r62 + epoch-r62）

- **app-level prepare/commit**（txn-app）：`GameSnapshot::prepare_with_resources`（decode/validate/require_player_resources，不装 extension）、`take_extension_state`、`commit_extension_state_bytes`（唯一可变 live 的 fallible step）；`PreparedSavedResources.extension_state`；`PreparedSavedGame::prepare` 在所有 app/GPU presentation staging 之后才 commit；任何 app prepare 拒绝都不会调用 extension loader/epoch notify；loader 拒绝由 `restore_scenario_state` 回滚；失败丢弃 staged assets。`resource_load_tests::app_prepare_rejection_leaves_live_extension_state_untouched` 新增（RA2_DIR+OREO_EXT_TEST_OBJECT_EXT，**未运行**，client test build 未跑）。
- **F5 host_ui_submit**：先授权（zero/unknown/non-owner→Refused；quarantine→Disabled），再 null/zero→InvalidArgument，最后仅 authorized oversized→Limit；新 `host_ui_submit_guards_precede_limit_and_native_state_drop_unregisters_tokens` 非 env test；Pack.All 47/47 通过。
- **F6 NativeState Drop**：unregister 所有 `_hosts` token、清 owner pending/quarantine、loaded runtimes 时清 `RUNTIME_HOOK_MASK`（修复：仅 `if !self.runtimes.is_empty()` 才清 mask；此前测试 local synthetic empty-runtime drop 会清全局 mask 导致 Pack.All 1/47 失败，自然 test-engine 报告暴露后已修并 Pack.All 47/47 通过）。无 reload/unload API/token nonce。
- **epoch-r62**：进程级 `SCENARIO_EPOCH AtomicU64`；`begin_scenario_epoch/notify_scenario_epoch/current_scenario_epoch/restore_scenario_state`；可选 additive export `oreo_ext_on_scenario_epoch(u64)->i32`（**无 HostApi/ABI 变更**；legacy packs 无 export 走旧 heuristic）；CoreCLR bridge 加性转发导出；生成 runtime `OreoExtOnScenarioEpoch` 重置 `OreoObjectPackHost.ResetForScenario()` + `OreoAutoScriptHost.ResetState()`（并清 Anim/Bullet/SW plan caches）；fresh app world `apply_map_load_result` 调 `begin_scenario_epoch`；所有成功 snapshot load/adoption 经 `commit_extension_state_bytes`→`restore_scenario_state` 先 consume epoch+clear 再装 restored bytes（empty bytes 也 consume/clear）；失败 restore 逆序回滚 captured runtimes；F7 `RestoreFlag=1<<63` 区分 restore：只有 fresh epoch 调 typed revalidate，restore 跳过 typed cache 失效以保 R57 引用身份。
- 验证：C# epoch harness **44/44** + no-epoch control **12/12**（证明旧 heuristic tick1 会泄漏 updates 6 vs1/credits 1,212,034 vs 202,019、新 epoch same-seed byte-identical fresh baseline、Anim/Bullet-only、uncommitted/no-FrameEnd、同 match load 保持 epoch/reset；F7 flagged restore rerun 44/44+12/12）；bridge crate **14/14**；Rust env tests NativeAOT/CoreCLR 在自然 test-engine 均 PASS。
- **残余**：generated `[OreoExtension]` component singletons 不随 epoch 重置（仅 snapshot/rollback）；legacy pack/heuristic 边界仍在；extensions/samples/bridge 的 tracked sample bridge dll 未覆盖，需 `ext-coreclr-bridge cargo build --release` 更新部署 copy；回到 shell 本身不在离开时清（下次 start/load 清）；直接 `Simulation` 构造的 tests/diagnostics 需显式 epoch API；无真实客户端 save/load/new-match E2E；多 runtime rollback 会 re-arm restore-pending；failing save_state 无法 engine-rollback；legacy packs 无 loader rollback。

## 6. 验证流程/快速循环/ABI 矩阵（test-flow-r62）

报告：`docs/acceptance-history/testflow-r62-2026-12-20.md`（若尚未生成，以 artifacts/testflow-r62/REPORT.md 为准）、`artifacts/testflow-r62/`。
- **`test-engine.ps1` 重写为可审计单构建直接复用流程**：cargo check 一次；integration target 一次 `cargo test --no-run --message-format=json`；core lib test unit 一次 `cargo test --lib --no-run`；之后 40 sections 用同一 core test exe 直接运行（每 section 仅 child 进程设 env，finally 清除；direct 运行显式 `RUST_MIN_STACK=16777216`，与 `.cargo/config.toml` 一致）；记录 exe path/size/mtime/sha、tree start/after/end、per-section log/exit/result、run.json/summary.txt；若树在 build/test 期间变化则拒绝 PASS。**自然完整跑完** r62-final-complete exit0 320.52s；中途暴露并修复 F1 Drop mask regression、F7 typed epoch regression（见 §3/§5）；最终 40/40 sections PASS。
- **ABI matrix**：`artifacts/testflow-r62/csharp-tests` 复制 UiAbiR60 + 20 新检查，**472/472 passed**：104B PAGE_NOACCESS UI guard + typed INI guard（HostUnavailable、IniValue 不调用），112B canary、144B positive；覆盖矩阵 104/112/144 host。
- **legacy binary pack × 144B host**：保留的 pre-R60 `923b4e82` pack 直接 muted 启动新 client：old pack loaded、hash `4759329946972034892` vs control `10455157698139575519`，PASS（在 pre-pixel-fix exe 6fc4…，披露）。
- **fresh-host fast-csharp（final exe 69182F，匹配当时树）**：`final-default` **19/19 PASS，1088 checks，68.96s internal/69.66s host**；`final-allpacks` **42/42 PASS，1088 checks，180.24s/180.87s**（18 NativeAOT+11 CoreCLR packs + 6 probes）；host FRESH；stale/missing preflight exit2 验证。此后 F7 00:55:34 改了 ext_native.rs → current tree host STALE，Round63 重建 client 后复测 fresh。
- **未做**：split slice3（因 epoch/txn 并发编辑跳过）；legacy pack×144 在最新 exe 上重跑（Round63）；`client-ext-e2e`/`client-probe-e2e` 在最终 exe 上的全部历史回归（pixel/OS 已覆盖 UI；Round63 可跑综合回归）。

## 7. 独立 QA（qa-r62-night 只读）

`artifacts/qa-r62-night/REPORT.md`（00:51 snapshot）：
- 发现 **F7 Major** typedini-native restore cache identity（已由 epoch+typedini 修复并在自然 test-engine 通过；F7 修正了 QA 当时“重建 race”猜测：根因是 epoch 导出在 restore 清 typed cache，最终用 RestoreFlag+C# revalidate 修）。
- F1 Major Drop mask（已修，Pack.All 47/47）；F2 audit writer（已修）；F3 Minor pin drift：UI pack canonical publish 后变为 `c09fa8f4…` @00:21:13，但 pixel/OS 证据 hash-pinned 副本 `b3d1898f…` 仍自洽，文档需区分；F4 Minor array-literal defaults 未强制 limit（typedini 未修，记录）；F5 Minor epoch reset `_lastScenarioEpoch` 先置后 catch 所有异常，部分失败不能重试（低概率；后续可改）；F6 Nit e2e-run.log clean cases wording（summary 正确 6 launches/5 pack runs）。
- Verified OK：像素分析全部字节派生且与报告一致、origin fix/test-only capture正确；OS输入六例真实 payload/摘要一致、Enter/初始Tab负发现、无音频；TypedINI probe/客户端探针边界；ObjectExt 234/234 双后端 + state/transcript一致；epoch C# 44/12；ABI 472；fast-csharp 测量。最终 F7 修复后自然 run 已 PASS（比 QA snapshot 更新）。

## 8. 提交（R62）

见最终回报；两仓库 commit/push；总览本文件；专题 docs：`ui-pixel-r62`、`ui-input-r62`、`typedini-expand-r62`、`objext-expand-r62`、`epoch-r62`、`txn-app-r62`、`testflow-r62`；QA `artifacts/qa-r62-night/REPORT.md`。

## 9. 下一轮（Round63，Night 继续）

1. **重建最终 client exe（含 F7 RestoreFlag）**并重跑 pixel + OS input + fast-csharp FreshHost + client-ext/probe/real-sw 综合回归；验证文档/证据 hash 对齐；可加 Enter-focus 真机测试与键盘优先级修复（ext keyboard focus 时 Enter 不应被 chat 抢；初始 Tab 仅 stock 行为保持/明确）；disabled/hidden/double-click/zoom/DPI 可选。
2. **真实客户端存档/读档 + 长局/多局**（评审 §19.5-6）：通过既有 production save/load 路径 + test-only env/OS 菜单触发，验证 credits/OEXT/typed 值跨 save/load、epoch 同 match 身份、长 1500 tick 稳定性；多人/网络按范围评估。
3. **ObjectExtAdvanced 真实引擎 Anim/Bullet 帧 + multi-pack real E2E**；TypedIni rules-change/reload 真机、F4 minor 修复；app-level client test 运行（`RA2_DIR`+`OREO_EXT_TEST_OBJECT_EXT`）。
4. **闭环残余**：txn `_lastScenarioEpoch` 先提交后失败可重试；sample bridge copy 更新；F5/F6 文档；split slice3/编译进一步优化；完整 `build-and-test` 与最终 QA。

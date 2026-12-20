# Round 59 总览：QA F1–F6 修复 + 真实客户端可观测 credits ledger / 自动对象状态双后端 + UI Phase B 设计 + 编译优化第二阶段评估

日期：2026-12-20。并行：qa-f1-r59、client-probe-r59、build-opt2-r59、ui-phaseb-design-r59（只读设计）+ lead。无 agent commit，lead 统一提交。

## 1. QA Round57 F1 Major + F2–F6 / m1 修复（qa-f1-r59）

详细：[qa-f1-fixes-r59-2026-12-20.md](qa-f1-fixes-r59-2026-12-20.md)；harness `artifacts/qa-f1-r59/`。

- **F1（Major）OEXT 外层回滚 — generated loader 路径已修**：
  - `OreoObjectPackHost` 新增 `OreoObjectPackSnapshot` + `CaptureSnapshot()`/`RestoreSnapshot()`，完整捕获各 store entries/baseline/pending-sweep 计数 + timeline/epoch/`_awaitingRestoredTimeline`。
  - generated `OreoExtLoadState` 在 `_objectHost.ReadState` 前 capture；`ReadState`/其它异常时恢复；外层 trailing envelope bytes 检查失败（返回 `InvalidArgument`）先恢复再返回。正常 round-trip/replay 仍 success。
  - 真实生成的 `Pack.CoreClr.ObjectExt` runtime 新 harness **F1 20/20**：合法 OEXT + 末尾多 1 字节返回 `InvalidArgument`（QA 报告写 “(4)” 是数值笔误；实际 symbolic status `InvalidArgument == 1`），live OEXT bytes 前后 byte-identical、restore-pending 未 armed、frame rewind 正确清空；519 个截断前缀全部拒绝且保留 live bytes；已 pending restore 时失败 trailing load 保留 entries + pending flag；正常 round-trip/replay byte-identical。
  - **剩余边界（如实）**：合法 OEXT 被更高层 engine snapshot 校验（如 `require_player_resources()`）拒绝时，generated loader 已返回 success，engine 侧没有事务回滚；AutoScriptHost/组件 trailer 的回滚未包括（本修复只覆盖 `_objectHost` OEXT host）；需引擎事务或更上层协调，下轮可评估。
- **F2 enum comma combinations — 已修**：`ReadEnum` 只接受单个 identifier 并对 `Enum.GetNames<TEnum>()` 精确匹配（ordinal 优先、再 case-insensitive）；numeric strings、逗号/加号/竖线/空白组合、未定义名全部抛结构化 `OreoTypeExtensionException`；`[Flags]` 单 named member 可用（`ReadWrite`），`Read, Write`/`3` 拒绝。**41/41 checks**；TypedIniProbe 更新后 **13/13 passed**。
- **F3 IniValue host size/ABI guard — 已修**：`TryReadIniValue` 调用前检查 `_host != null`、`StructSize >= 112`、ABI major ==1、callback 非空，再触碰 offset104；**11/11 checks**（104B host + `0x41` canary 或 offset104 有效函数指针均不调用/不改 canary，返回确定性 HostUnavailable；ABI2/0、size111/104/0、null callback 全拒；major1 minor9 接受）。`OreoExtInitialize` 仍接受旧 host；typed 读取失败是确定性的。
- **F4 cache immutability/lifetime — 已修（生成器约束 + shutdown 清理）**：generator 对可变 `set` 属性（要求 `init`）、无 setter 的 get-only 属性、所有字段（mutable/readonly/const）报既有 **OREO008**；`TypedIniProbe` 的 `FieldValue` 改 `{ get; init; }`，TypedIniDemo 原本 init-only。新增 `OreoTypeExtensionRegistry.Clear()` 并清空 slot caches；generated `OreoExtShutdown` 调用 `OreoTypeExtensionRegistry.Clear()`（emitted runtime line118 已验证）。F4 negative build：5 unique OREO008、0 C# errors；cache harness **7/7**（clear descriptor/cache 后未 re-register 访问抛错、re-register 新实例再共享）。文档改为“one initialize → shutdown generation”，不再宣称 process lifetime/完全不可变；runtime 仍加载时无 per-rules hot reload（无 OREO011，复用 OREO008）。
- **m1 AutoScriptHost.Sweep 迁移 — 已修**：迁移到 `ProbeSubjectExists`：Alive/NoCallback 保留，Gone/NoWorld 立即 detach，Refused/Error 连续 3 次未确认后 detach；Alive sweep/driven hook 重置计数；Anim/Bullet 独立计数。**15/15 checks**。
- **F5 / nits / docs — 已修**：Round57 总览 `state_hex` 为 **58 bytes**（204B 是 `baseline-native.txt` 文本大小）；real-SW doc 改为 **25 launches total（C1 12/C3 12/C2 1）**、日志路径改 `artifacts/round57-real-sw-e2e.log`；`real-sw-e2e.ps1` header stale comments 更新（PS 语法 0 error）；`Oreo/src/rules/art_data.rs` stale “first spelling wins” 注释修正（仅注释）；typed-INI 文档更新 F2/F3/F4/OREO008。
- **F6 未声称修复**：M2 逻辑未改；same-seed first-tick/Anim-Bullet-only/no-commit 边界仍需引擎/场景 epoch id，文档明确。
- **验证**：新 harness `artifacts/qa-f1-r59/csharp-tests` **94/94**（F1 20、F2 41、F3 11、F4 7、m1 15）；既有 QA-minor harness **98/98**、Round57 object harness **305/305** 仍过；TypedIniProbe **13/13**；Release dotnet builds（TypedIniDemo/ObjectExtDemo/TypedIniProbe/Pack.TypedIni/Pack.CoreClr.TypedIni/Pack.ObjectExt/Pack.CoreClr.ObjectExt）全 exit0；F4 negative build 预期 exit1 + 5 OREO008/0 C# errors。Rust tests/full build 由 lead 最终跑（见 §5）。

## 2. 真实客户端可观测 credits ledger + 自动对象状态双后端 PASS（client-probe-r59）

-round58 已证真实客户端加载 pack/改变 replay hash；本轮在**未修改的真实 `vera20k.exe`**（142,676,480B，SHA-256 `8308126b…b5869d`）中用新 sample **`ClientProbeDemo`** + `Pack.ClientProbe`（NativeAOT）/ `Pack.CoreClr.ClientProbe`（CoreCLR）实机跑 180 frames 离线 skirmish（真实 RTX2060 Vulkan 2560×1440、auto-discovery `Mods/<Mod>/extensions`、无 `OREO_NATIVE_EXTENSIONS*`、`result=quit`/exit0/clean shutdown）：

| Runtime | Pack | Loaded log | Final state hash | Replay |
|---|---|---|---|---:|
| NativeAOT | `OreoPack.ClientProbe.dll` 1,332,224B SHA `c37c5958…07611` | `loaded oreo-pack:OreoPack.ClientProbe 0.1.0 (abi 1.0, backend 1, components demo.clientprobe.ledger@1.0.0#1)` | `16429511052389684584` / `0xe40159413f0a9568` | `21b9556e…d6c4`（18,361B） |
| CoreCLR | `OreoPack.CoreClr.ClientProbe.dll` 20,992B SHA `4f6a8f60…a8f7`；bridge `e4ec98e9…2b081` | `loaded oreo-pack:OreoPack.CoreClr.ClientProbe 0.1.0 (abi 1.0, backend 2, components demo.clientprobe.ledger@1.0.0#1)` | **相同** `16429511052389684584` | **相同** |
| Controls（2 runtime ×2 launches，无 pack） | — | 0 `oreo_ext`/`[CLIENT-PROBE]` lines | `12569771752959507650` / `0xae70cccfd2e3fcc2` | `83418976…5d4f`（四 control 一致） |

- **真实 `logs/ra2.log` 中的权威 credits ledger（`House.Credits`，FrameEnd component `demo.clientprobe.ledger`）**：
  ```
  [CLIENT-PROBE] register component=demo.clientprobe.ledger markers=frame1:1+3,frame60+5 human_house=0
  [CLIENT-PROBE] pay seq=1 frame=1 house=0 amount=3 before=5000 same_callback_reread=5000 queued_pending_overlay=none paid_total=3
  [CLIENT-PROBE] settle seq=1 paid_at_frame=1 observed_frame=2 house=0 before=5000 after=5003 delta=3 expected=3 ok=true settled_markers=1
  [CLIENT-PROBE] pay seq=2 frame=60 house=0 amount=5 before=5003 same_callback_reread=5003 queued_pending_overlay=none paid_total=8
  [CLIENT-PROBE] settle seq=2 paid_at_frame=60 observed_frame=61 house=0 before=5003 after=5008 delta=5 expected=5 ok=true settled_markers=2
  [CLIENT-PROBE] credits frame=1 human_house=0 human=5000 ai_house=1 ai=5000 seen=1 paid_total=0
  [CLIENT-PROBE] credits frame=2 human_house=0 human=5003 ai_house=1 ai=5000 seen=2 paid_total=3
  [CLIENT-PROBE] credits frame=61 human_house=0 human=5008 ai_house=1 ai=5000 seen=61 paid_total=8
  [CLIENT-PROBE] credits frame=180 human_house=0 human=5008 ai_house=1 ai=4780 seen=180 paid_total=8
  ```
  - 脚本断言 180 连续帧（1..180）、同 callback reread 不变、settlement 精确 +3/+5、human credits 每帧 == `5000 + settled markers`：**5000 → 5003 → 5008，net +8**；AI house 1 5000→4780 为游戏自身消费，probe 不写它、不归因于扩展。
- **自动 per-object 状态**：`[OreoObjectExtension] ProbeTechnoExt` 真实 callbacks 挂到稳定 handles `0x166`,`0x167`,`0x168`,`0x17d`；真实 hook 顺序 `put`→`created`；事件 `put=4/created=4/first-update=4/milestone=5/removed=1`，max counter=180；`0x167` updates 60/120/180 对应 frame59/119/179；`0x168` removed at updates=27；脚本断言 `milestone_frame = first_frame + (updates - 1)` 及每对象计数器单调。NativeAOT 2 次 + CoreCLR 2 次扩展运行产生 **203 行归一化 `[CLIENT-PROBE]` 日志完全相同**（SHA-256 `4f0ca265…7eab`）。
- **真实客户端 `--replay-verify` 矩阵（双 runtime 相同）**：control replay 仅无 pack 通过（`12569771752959507650`），启用 pack 报 startup hash differs；mod replay 仅匹配 runtime pack 通过并复现 GUI `16429511052389684584`，无 pack 则失败；两次 mod replay 均一致。
- 交付：`client-probe-e2e.ps1`（PS5.1 `#requires -Version 5.1`，48,561B，sha256 `d2e1a98a…2c8d`；NativeAOT/CoreCLR/`-Build`；自动 map、隔离 workdir、hidden `-SPAWN`、日志/ledger/replay 断言、summary.json、仅清理自身 PID）；新 samples `ClientProbeDemo`、`Pack.ClientProbe`、`Pack.CoreClr.ClientProbe`；`build-and-test.ps1` 仅新增 publish/build 两 pack（+4/-1 行）；`artifacts/client-probe-r59/summary.json`、`docs/acceptance-history/client-probe-r59-2026-12-20.md`。**lead 在最终 build-and-test 重发布后已重跑 NativeAOT 与 CoreCLR 两个脚本，均 PASS（`artifacts/round59-client-probe-final-{nativeaot,coreclr}.log`）**。
- **边界**：credits 是真实 simulation callback 读取的权威 Host `Get(Money 82)` 值并写入客户端日志；未检查 HUD 像素/截图/未发输入，不断言视觉渲染；未加 TypedExt/AuraRange probe（本 probe 是可观测 credits + 自动对象状态）；无 CUA。

## 3. UI Phase B 设计（ui-phaseb-design-r59，只读）

`artifacts/ui-phaseb-r59/DESIGN.md`（完整 inventory/gap/ABI/接线/测试矩阵/风险）：
- **推荐 seam**：复用现有 **VUI1 v1 wire format 不变**，Rust 新增 **`ExtUiHost`** 把 C# diffs 应用到真实 `vera20k_gui::Gui` 节点，经真实 `HudPaint`→wgpu batch 渲染。
- **结构**：新增 `Layer::Extensions`（Overlay 与 Modal 之间）、`Origin::External(4)`；app 侧 `ExtUiHost` 放在 `MatchState`，真实 ext 节点放入 match 现有 `dialog_ui: Gui`（与 wasm/module layers 和 stock dialogs 隔离）；`Gui::paint_from(ext_roots)`→`HudPaint::build_from(...)`→现有 `draw_passthrough_range_bound`，插在 module overlays 后、tooltips 前；ext picture key 加入 redraw gate。
- **关键发现**：现有 wasm UI 绕过 `dialog_ui` 的 `Gui::paint`/`Gui::layout`；新 ext painter 必须对自己 roots 调 `layout`（private overlay `Gui` 为 fallback）。VUI1 `Clickable/Hoverable/Focusable` 在 Gui 无等价 prop，需 `ExtNode` sidecar；真实 Gui Button 是 release-inside activation（Phase A reference host 同），wasm 是 press；`HudPaint::build_from` 忽略 Align、文本 top-left + 真实 BitFont、无 reference preview 的 Y+4 baseline。
- **ABI append（112→144B，major1 不变，用现有 StructSize/cap guard）**：offset112 `UiSubmit(ctx, vui1_submit_frame_ptr,len)->i32`（queue one VUI1 Submit）；120 `UiPollInput(ctx,out_buf,cap)->i32`（return/dequeue VUI1 Events）；128 `UiReset(ctx)->i32`（clear overlay + bump generation）；136 `UiScreenInfo(ctx,out OreoUiScreenInfo*)->i32`（frame-pixel viewport、active flag、generation）；新增 `OreoUiScreenInfo` 16B、`HostCapabilityUiV1`，并重生成 `Abi.g.cs`/三处 layout/ABI lock；per-runtime host copy + unique opaque Ctx tokens 做 ownership。
- **Phase B1 最小切片**：仅 `Panel`/`Dialog`/`Text`/`Button`、绝对 frame pixels、solid host-owned theme、left click、有限键盘（仅 extension focus 持有时 `Tab`/`BackTab`/`Enter`/`Escape`）；C# 从既有 hook 中 poll input + submit diffs，**绝不由 render/input 回调 C#**。
- **排期估计**：**R60（~0.8–1.0 轮）** ABI/schema/generator、bounded mailbox、严格 Rust VUI1 decoder、`ExtUiHost` 对真实 `Gui`/`HudPaint`、guarded C# wrapper、sample pack skeleton、CPU headless tests；**R61（~0.8–1.2 轮）** 真实 app render/upload/draw wiring、redraw key、input callsites、lifecycle reset、`-SPAWN` 真实客户端 probe/trace + 可选 readback、既有 pack/control 回归。风险：共享 `Gui::layout` 行为、zoom/frame 坐标不一致、抢输入焦点、字体/theme 差异、redraw-gate stale、GPU 非确定性。

## 4. 编译优化第二阶段评估（build-opt2-r59，保守结论：本机 profile 试验无收益，已回退）

- 详细：`docs/acceptance-history/build-time-optimization-r59-2026-12-20.md`；`artifacts/build-opt2-r59/`。
- **基线实测**：仅 touch `Oreo/src/sim/ext_native.rs`，`cargo test -p vera20k-core --lib --no-run --offline`：exit0，Cargo `Finished test profile [unoptimized + debuginfo] in 13m 35s`，wrapper wall **815.6s**；test exe **193,400,320B** + PDB **701,501,440B**（unit output ~1.86GB）。共享机器外部程序约 89% 负载（i5-9600KF 6C），rustc 实际仅 ~74s CPU、link ~95s；是 loaded shared-machine 时间，不是空机。
- **试 `[profile.test.package.vera20k-core] debug=false`**：rustc 确以 `-C debuginfo=0` 运行，但 18m55s 时仍在编译（~385s CPU、~8.3GB WS），未产出 exe/PDB，无可证收益；已终止并**回退**（`Oreo/Cargo.toml`/`src/Cargo.toml` 与 HEAD 相同）。另丢 line tables 会失去 RNG trace 测试依赖的 file/line 帧，且首次触发 test-profile 重编，故不保留。
- 当前 test profile 已是为编译速度调过的：`[profile.test] opt-level=0`、继承 dev line-tables-only debug、incremental 默认开、codegen-units 默认 256；依赖在 dev opt-level1；剩余瓶颈是 core monolithic test unit 的 codegen + MSVC PDB 链接，不是简单调 profile 能解。
- **拆分路线（未实施，报告 §4）**：`ext_native.rs` 9,997 行（production 1–4073；`mod tests` 4074–9997，47 `#[test]` 高度依赖私有 `super::` 项，直接搬 integration 不可行）。建议：①按依赖 inventory tests；②在 `ext_native` 加最小安全 `test-support` public facade；③新增显式 `[[test]] ext_native_host_contract`（`Oreo/src/tests/ext_native_host_contract.rs`，需 `test-support`），先搬 3–5 个 host-contract tests；④同步 `test-engine.ps1`（目前只跑 `--lib`）与 `tools/group_tests` 元数据；⑤env/pack-dependent tests 搬 feature-gated e2e target（如 ext-perf）。估：首切片 ~0.5–1 天，全拆 ~1.5–3 天。
- 工具：`measure-build-times.ps1` 增加 `-Round`（默认58保留）/`-Round 59` artifacts 默认 `artifacts/build-opt2-r59`、`-DevCoreTestRebuild`、Round59 baseline/post snapshots；验证 `-Round 59` exit0 并如实输出 `measured-baseline 13m35s/815.6s`、`interrupted-timebox-no-gain`、`not-measured-this-round`。
- 另注：`Oreo/src/rules/art_data.rs` mtime 被外部触碰但内容与 HEAD 一致；最终 qa-f1 仅修改其注释，属正常提交内容。

## 5. 最终验证（Round59）

- `build-and-test.ps1`（含 ClientProbe NativeAOT/CoreCLR packs、qa-f1 SDK/generator 修复、既有全部 packs/probes）→ **`ALL BUILD AND PROBE CHECKS PASSED`**（`artifacts/round59-build-and-test.log`；TypedIniProbe 13/13、bridge13、ext-native 7+7+6、UI116/0、Pack.ClientProbe publish & Pack.CoreClr.ClientProbe build 成功）。
- `test-engine.ps1 -Full` → **`ENGINE REGRESSION CHECKS PASSED`**：**6524 passed / 11 WAIVED known baseline failed / 605 ignored = 7140 total**（`artifacts/round59-test-engine.log`；Rust 测试数不变，qa-f1 仅 C# harness/生成器与 art_data 注释；Pack.All object/typed-ini NativeAOT/CoreCLR 全 ok；无新增失败；本次 full suite runtime 63.8s 因外部高负载）。
- 最终集成重新发布后重跑真实客户端可观测 probe：NativeAOT exit0 PASS、CoreCLR exit0 PASS（`artifacts/round59-client-probe-final-nativeaot.log`、`...coreclr.log`；control `12569771752959507650`、extension `16429511052389684584`、replay 矩阵一致）。
- `abi_gen --check` PASS（ABI/schema 未改）；`real-sw-e2e.ps1` 仅 header 注释改动（PS 语法已验）；`e2e-headless`/`real-sw` 本轮未重跑（Rust 生产逻辑未改，art_data 仅注释）。
- 提交：见最终汇报。报告：`docs/acceptance-history/round59-qa-f1-client-probe-ui-design-2026-12-20.md`（本文件）、`qa-f1-fixes-r59`、`client-probe-r59`、`build-time-optimization-r59`；设计 `artifacts/ui-phaseb-r59/DESIGN.md`；证据 `artifacts/qa-f1-r59/`、`artifacts/client-probe-r59/`、`artifacts/build-opt2-r59/`、`artifacts/round59-*`。

## 6. 下一步（Round60 建议）

1. **UI Phase B1 实现（按 DESIGN.md）**：ABI append 4 callbacks（HostApi 112→144）+ `OreoUiScreenInfo`/`HostCapabilityUiV1` 重生成；Rust VUI1 decoder + bounded mailbox + `ExtUiHost` 对真实 `Gui`/`HudPaint`（CPU headless tests: click hit/miss/capture、focus/keys、malformed、redraw/lifecycle、stock baseline）；C# guarded wrapper/sample skeleton。
2. **Round60/61 UI Phase B2**：真实 app render/upload/draw、redraw key、input callsites、lifecycle reset、`-SPAWN` 真实客户端 probe/trace + 可选 readback、现有 pack/control 回归。
3. **F1 剩余事务边界**：engine 更高层 snapshot 拒绝后的 OEXT rollback（`snapshot.rs` 事务或 generated deferred commit）；AutoScriptHost/组件 trailer rollback；F6 engine epoch id（同 seed 首 tick/Anim-Bullet）。
4. **编译优化第三阶段**：按报告拆 `ext_native_host_contract` integration target 首切片 + `test-engine` 接线，目标改 ext_native 测试后重建 <2–3 分钟；继续避免共享 target 争抢。
5. §16/§17 补强（Anim/Bullet 真实帧、collections/enum flags/cache epoch/eager validation/raw retention filter）+ 原积压 D6/D8/D7/F2/F4/raw 集中。

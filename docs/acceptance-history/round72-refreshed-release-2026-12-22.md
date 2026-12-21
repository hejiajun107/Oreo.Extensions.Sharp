# Round 72（2026-12-22 02:07–02:30）：refreshed release 构建 + release 真机矩阵（R67–R71 修复进入 release）

## 1. 新 release 身份
- 源码冻结 HEAD root `a388493` / Oreo `d5ecb42` clean（含 R66 presentation/D6 teardown、R67 checksum native ext fold、R71 early Err/panic teardown）；无源码改动。
- `cargo build --release --bin vera20k --offline` exit0 wall **487s**（02:07:15.344–02:15:22.384；log `artifacts/round72/release-build.log/-exit.txt`）。旧 R65 release 归档 `artifacts/round72/release-r65-before-r72.exe`（132,844,032B @20:16:52 sha `53ee9ff3…76cd87`）。
- **新 release R72**：`Oreo\target\release\vera20k.exe` **132,890,624 B**，mtime **2026-12-22T02:15:20.8609470+08:00**，SHA-256 **`413f9860b426dc46fe2c17a9e79bb3efc231f3a6d4981b1ec21962bf3de09402`**。Debug 最终候选 exe G `09d11c8d…2f13` 未改。
- 构建末尾只有既有 warnings；release debug 符号不同属正常。旧 R65 release perf 证据仍为历史；新 release 仅做本轮真机矩阵，不宣称新性能 benchmark。

## 2. Release R72 真机矩阵（e2e-f-r67；exe `413f9860…`；final R71 canonical packs）
严格 hidden muted `-SPAWN -NOAUDIO`、无 CUA/全局输入，全部串行独占；`artifacts/round72/release/**`；tracked `docs/acceptance-history/release-e2e-r72-2026-12-22.md`（25,817B）：
| 套件 | exit / 耗时 | 结论 |
|---|---|---|
| TypedINI probe | 0 / 28.9s | **PASS** 70 lines、64 values、180 invalid、0 value failures；control hash144049588925382650/mod15973673867785956862；pack c3b06113 |
| Pixel E2E | 0 / 59.2s | **PASS** status PASS/pixelVerdict PASS/独立像素分析 PASS、61 PASS/0 FAIL；released 捕捉相位/度量与 debug 有合法差异（fresh-launch repeatability 60 stock px 动画差等），核心 hover/toggled/ink/panel 指标 PASS；未弱化断言；pack c76466c1 |
| OS input | 0 / 68.5s | **PASS** 6/6 clean + CoreCLR replay + Enter-focus exploratory ok；pack c76466c1/f60f02bb + bridge885f740a |
| D6 strict | 0 / 133.6s | **PASS 8/8** ok=true cases8 retries0，18 PASS/0 FAIL；strict closure 当前 final packs（CoreCLR f60f02bb、Advanced0c7ce868 等）；normal teardown lines保持 |
| directed Bullet ForceFire | 0 / 19.7s（client PID100396 14.3s） | **PASS** exit0 audio0；bullets **108**（update45/late45/detonate9/remove9）、9 handles、action=1 Attack Entity3、final hash `16009746150124920093`；pack9bcffaf5/map101bbd2c |
| save/load full | 0 / 214.9s | **PASS** 17/17 launches exit0，9/9 scenarios classified invariants PASS；F1–F6 边界同前（non-bit-exact；release 上 F5 ClientProbe observed179/179 strictCommon177、TypedIni observed179/179 strictCommon178，两边 leaveEdgeDiff=none——G 的 TypedIni tick180 recorded 为采样竞争未在 release 重现；边界不变）→ save 仍 **PARTIAL** |
- Release 全部套件比 debug G 更快（D6 133.6 vs148.6s、save214.9 vs233.1s、pixel59.2 vs65.7s），最终模拟状态/replay 分类一致。
- **未在 release 跑**：ext ObjectExt/Round47/TypedIni direct E2E、ClientProbe CoreCLR、Structured pack、Pack.All、legacy×144、UI edge R70 sample、702…等；仅上述 6 套件。WOL/observer/reconnect 未测；D21/D6/save/D19/D1D12/app::68/D4 口径不变。QA R72 audit requested separately（若 QA 有 Major 另行修正）。


## 3. QA R72 独立签字（`artifacts/qa-r72/REPORT.md`）
- **ACCEPT / SIGNOFF refreshed release R72 及其 bounded six-suite validation；无 Major/未披露夸大**。核验：HEAD root ad68176/Oreo d5ecb42 clean，exe G 未改；release R72 `413f9860…9402` 132,890,624B @02:15:20.860947，构建 exit0 487s 且重新编译 vera20k-core/vera20k；旧 R65 release 归档 hash 53ee9ff3… 与历史一致；R72 commits docs-only/no source-script-pack source changes。实测 release：TypedINI64values/180invalid/70lines；pixel61 PASS/0 FAIL（核心 hover3427/toggled34/ink/6→7，release 早帧 stock-only 动画差异在 panel 外，repeatability 整帧相同帧45/46/79/80，非整帧 PPM==debug）；OS6/6+CoreCLR replay+Enter-focus；D6 strict8/8 retries0 normal teardown count1/order（early Err/panic 仍 unit/source-only）；release directed Bullet 108行/9handles/update45 late45 detonate9 remove9/action1 Attack entity3/hash16009746150124920093/audio0/hidden；save full17 runs/9scenarios classified PASS，F1–F4 divergent，release F5 两例 leaveEdgeDiff=none（与 G recorded 采样竞争区分正确），save PARTIAL。Minors：release/d6/summary.json 保留泛化旧标签“Round71/G validation”而实际 pins 为 release R72（docs 已披露；非证据缺陷）；wall 更快仅描述非受控 benchmark；release 只覆盖六套件；D21/D6/save/D19/D1D12/app68/D4 口径未变。QA signoff accepted and state updated.


## 4. Round75 release覆盖扩展（历史更新）
- 在冻结 release R72 `413f9860…9402` 上追加 ext3/ClientProbe NativeAOT+CoreCLR/legacy×144 games+verify6/UI trace NativeAOT+CoreCLR/UI edge12-12/muted LAN stock + diverge-Escape 全 PASS（详见 round75、release-extra-r75、release-lan-r75）。仍未覆盖 Structured/Pack.All/full fastloop/WOL/observer/真实硬件/bit-exact save/新性能benchmark；源码/pack/exe未改。

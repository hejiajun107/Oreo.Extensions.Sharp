# Round 66（2026-12-21 22:13–23:00）：修复 stock presentation-copy panic + D6 app teardown，exe E

承接 R64 封板（Oreo 3ae4cfd）与 R65 证据。R65 bullet attempt3 authored 无 MCV 多坦克地图在 stock control 暴露 exit101 panic；`presentation-panic-r66` 只读定位与实现修复；另完成 D6 `finish_run` 后显式 runtime teardown。**新 exe E**：`Oreo\target\debug\vera20k.exe` **142,925,312 B**，mtime **2026-12-21T22:34:50.6929735+08:00**，SHA-256 **`55faf7eaae3522ef99820451e71f84a264dfb0f4233022974c3d82c78b4d0afd`**（cargo build --bin vera20k --offline exit0 wall519.9s；log artifacts/final-exe-e-build.log/-exit.txt）。Oreo src 编辑到此冻结。

## 1. stock presentation-copy panic 修复（真实缺陷）
- 根因：`app/presentation/lighting.rs phobos_deploying_anim_unit` 在 draw/presentation copy 上调 `sim.entities().get(owner)`；presentation copy 的 entity store 故意 detached → debug panic `entity_store.rs:1369`（release 静默空 store 丢合法 deploy tint）。触发为 owned display anim（attempt3 无MCV/多坦克地图）；并非扩展 pack 缺陷。
- 修复（仅 app presentation）：`phobos_deploying_anim_unit` 删除 live `sim` 参数，改读 `PresentationFrame::object(owner)` 的 copied `category/deploy_anim` 并返回该 `ObjectRecord`；`overlays.rs` 调用点传 `(anim, input.frame, input.rules)`。同时修复相邻同类潜在：`overlays.rs` NPatch control-ring gate 原调 `sim.is_object_cloaked(owner)`，改为读 `frame.object(owner).cloak.state()!=0` 的 `owner_is_cloaked_in_frame`。
- 回归测试：`curtain_tint_tests.rs` 更新 calls 并新增 detached `sim.presentation_copy` 回归（DeployAnim 正常 tint；ordinary/muzzle-owned anim→None）；`overlays.rs` 新增 `control_ring_cloak_gate_reads_presentation_frame_record`（cloak states 1/2/3 vs None/unknown）。`cargo check -p vera20k --lib --offline` exit0（含 entry 修改；完成于 6m28s，仅既有 warnings）。**focused test build/run** 进行中/结果见下（tests-app-presentation-instances, filter curtain_tint）。
- 真实回归：exe E 上重跑 R65 bullet attempt3 同一 authored map/命令（`artifacts/round66/bullet-attempt3-E/**`）：**control exit0 900帧 28.4s hash 2919939655383748917；mod exit0 900帧 19.7s hash 9593675674709842403**（R65 exe D control exit101 panic 已消失；pack fc3dc618… auto-loaded，ALPHA contained=11/recovered=2139/SURVIVOR=2150/ADV put=11/update=2150/ANIM update=901 等；**BULLET 仍 0**，strict 默认仍 FAIL only no Bullet → 不宣称真实客户端 Bullet；修复解除的是 presentation crash，非已证开火）。

## 2. D6 app teardown（entry.rs）
- `entry.rs::run_with`：`finish_run()` 结果先保存，随后若 `ext_native::hook_capability_mask()!=0` 调 `shutdown_runtimes()` 一次；随后 info line `VERA20k extension runtimes shut down: {n}`（stock n=0）；再传播 `finished?`（Ok/Err/replay/status/exit 行为保持）。stock 不调用 shutdown 避免新增 oreo_ext 控制行干扰现有脚本；entry line 总是新增。
- 真机 exe E 证据（bullet-attempt3-E）：control aggregated log 有 `VERA20k extension runtimes shut down: 0` + clean shutdown、无 oreo_ext；mod 有 `native extensions shutdown: 1 runtime(s) unloaded` → `VERA20k extension runtimes shut down: 1` → clean shutdown；exit0/900帧。
- 残余：`event_loop.run_app` 自身 Err 的早退分支与 panic unwind 不经过 teardown（进程回收）；pre-App 早退不变；D6 仍 PARTIAL（strict opt-in、无状态 API、base runtime未hash、entry Err早退残余）。

## 3. exe E 复验（截至 22:46）
- **pixel PASS**：artifacts/round66/pixel（EXIT0，summary status PASS，exe E `55faf7ea…`，UiOverlay pack 2fd2611d…；panel/字形指标同前）。
- **OS input PASS**：artifacts/round66/os-input（EXIT0，ok=true，6/6 clean + `enter-focus-probe` ok finding=enter-activates-focused-toggle，exe E）。
- authored map control/mod clean 且 D6 entry shutdown 真机行已观测（§1/§2）。
- 待完成（下一次心跳继续）：focused presentation tests 结果（后台 job pwsh-a525fdd87e3a4854，log artifacts/round66/focused-presentation-tests.log）；fast-csharp -RequireFreshHost default+AllPacks on E；D6 strict suite on E（脚本引脚/参数检查）；可选 typedini/ext/probe/save on E；QA 快速复核 R66；更新脚本 pins/docs/README R66；提交。

## 4. 口径
- R66 修复 stock panic 与补 D6 teardown，不改变 D21 OPEN、save/load PARTIAL、D6 PARTIAL、真实客户端 Bullet 未观测；R65 其他证据仍有效。exe D 历史证据保留，最终生产 exe 更新为 E（若 R66 复验全部完成并提交）。


## 5. 22:51–23:00 复验结果与口径
- **Focused presentation 回归 PASS**：正确 features `test-focus,tests-app,tests-app-match,tests-app-presentation-instances,tests-app-presentation` 构建 exit0 wall177.8s；`phobos_only_the_units_deploy_anim_takes_its_tint_word ... ok`（1 passed/0 failed/0 ignored，1501 filtered，0.02s）；日志 `artifacts/round66/focused-presentation-tests2.log`。首次构建漏 `tests-app-presentation` 导致 0 matched 的 harness 记录保留；cloak gate 新测试此前已在测试 exe 直接运行 1 passed（`focused-cloak-run.log`）。
- **fast-csharp `-RequireFreshHost` on exe E：PASS FRESH**：default 19/19 stages exit0 wall93.57s，AllPacks 42/42 exit0 wall144.91s（含 TypedIni/UiHeadless/QaF1/QaMinor/ObjExt/UiAbi probes；机器负载较 D 时高但 host FRESH）；日志 `artifacts/round66/fastloop/{default-r66,allpacks-r66}-console.log`。exe E sha 未变。
- **D6 strict suite on E**：首次重跑在 control 阶段因外部前景窗口变化（`0xD0052 → 0x902B4`，脚本环境守卫）FAIL，未产生产品失败证据；按脚本 fail-closed 归档 `artifacts/round66/d6-strict-E`，计划下一次静默窗口重试。D6 strict 逻辑/8-case 证据已在同源代码的 exe D 上完整通过；exe E 增加的 entry teardown 真机行已由 authored-map control/mod 运行验证（n=0/1，clean shutdown），但 E 上完整 strict 8-case 尚未通过，口径保持 D6 PARTIAL。
- **R66 最终口径**：presentation-copy crash 修复与 D6 entry teardown 有 exe E 真机/单测/check 证据；exe E 真机 pixel、OS input(6/6+Enter-focus)、authored-map control/mod 均 PASS；Bullet 仍 0；fastloop fresh 双 PASS；其余 packs/typedini/save 等全量 E2E 未全部在 E 重跑（D 上证据仍有效，exe E 仅 app presentation/entry 改动；不能宣称全部回归均在 E 重跑）。不升级任何既有 PARTIAL：D21 OPEN、D6 PARTIAL、save/load PARTIAL、真实客户端 Bullet 未观测。

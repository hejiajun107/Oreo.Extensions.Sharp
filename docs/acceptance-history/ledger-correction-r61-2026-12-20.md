# Round 61 账本更正：canonical 状态与 Round57–60 实测对齐（docs-only）

日期：2026-12-20（Round 61，进行中）
性质：**仅文档/账本更正**；不改源码、ABI/schema、脚本、构建产物或历史轮次报告；不提交 commit；不运行构建/真实客户端/音频。历史逐轮日志原文全部保留（仅在 `DEVIATIONS.md` 的 Round47/48/49 三条“剩余”行末追加 errata 注记，并在段前加历史横幅）。
触发：更新版阶段评审 [oreo-csharp-stage-review-2026-12-19.md](<I:/vera/specs/oreo-csharp-stage-review-2026-12-19.md>) §18.4 第 1 项、§18.5 第 1 项（Round60 最新复核，2026-12-20）。评审文件的未提交更新由 lead 负责提交，本次未修改该文件。
状态口径：**Round60 已验证状态为最新事实；R61 实现（UI Phase B2 真实 app 接线、QA 事务/epoch 边界、C# fast loop 等）由其他工作流并行推进，R61 进行中，完成后更新。本文不预先声称任何 R61 实现或验证结果。**

## 1. 结论摘要

评审 §18.4-1 指出：`DEVIATIONS.md` canonical 状态表仍写 D19 为 `ENV（等上游）`（理由“client 缺 48 条编译期源资产”），并把 D1/D3/D6 写成“待 extension-enabled Oreo / 上游源码 / 真实环境”，与 Round57–60 已从 `HEAD` 恢复真实资产、构建并启动真实 `vera20k.exe`、真实客户端自动加载并执行多类 C# pack、可观测 credits/对象状态且双后端一致直接冲突。

本次更正的事实基础（评审 §18.2）：

1. **D19 的资产/环境前提已被证伪，应撤销而不是继续挂起**：所谓“缺 48 条编译期源资产”实际是 `HEAD` 中 tracked 的真实 blob，被 sparse-checkout/skip-worktree 从工作树隐藏；Round56 的占位 overlay 曾误覆盖 29 条真实资产，QA 发现后 Round57 已全部撤回，改用 `materialize-assets.ps1` 从 `HEAD` 恢复真实资产（无占位/外部副本/逆向）。恢复后 `cargo build --bin vera20k --offline` 成功（28m06s），真实 `Oreo/target/debug/vera20k.exe` **142,676,480B**（SHA-256 `8308126b56d910774b68d7f10c22b1c80d01b0d1ad39f454fb718a9f33b5869d`，debug，真实 FXAA/SMAA/live-buildings/NotoSans，占位标记 0），并以真实资产启动（RTX2060 Vulkan 2560×1440、真实 rulesmd/artmd/字体/GAME.FNT/shader、21 个真实归档、Skirmish chrome、clean shutdown）。
2. **真实客户端内扩展已自动发现/执行**：Round58 未修改的真实 `vera20k.exe` 以 `-SPAWN` 跑 180 帧隐藏窗口离线遭遇战（1 人类+1 AI，debug exe），不设 `OREO_NATIVE_EXTENSIONS*`，从隔离 `Mods/<Mod>/extensions/manifest.json` 自动校验并加载 Round47、TypedIni、ObjectExt 三份 NativeAOT C# pack，三者均改变最终 hash；同 exe `--replay-verify` 仅随匹配 pack 逐位复现；`Pack.Damage` 日志见逐帧托管回调执行。
3. **可观测账本/对象状态双后端一致**：Round59 `ClientProbe` 在真实客户端日志记录权威 `House.Credits` 180 帧账本（5000→5003→5008，net +8，同回调重读无 pending overlay）与自动 `ProbeTechnoExt` 多稳定 handle 的 put/created/update/remove 及逐对象计数（如 0x167 第 59/119/179 帧 updates=60/120/180）；NativeAOT 与 CoreCLR 最终 hash（`16429511052389684584`；control `12569771752959507650`）、replay 字节、203 行规范化探针文本一致；control 四次一致，两种 runtime 的 replay-verify 均通过。真实客户端日志共见 6 种 `loaded oreo-pack`：Round47、TypedIni、ObjectExt、Damage、ClientProbe（NativeAOT）、ClientProbe（CoreCLR）；其中 Round58 三份 NativeAOT pack 与 Round59 ClientProbe 双后端为 180 帧运行，Damage 为 30 帧补充托管日志探针。
4. **Round60 静音修正**：QA `qa-round59-r60` M1 发现 Round58/59 两真实客户端脚本仅传 `-SPAWN`、未带 `-NOAUDIO`，实际初始化音频（`AudioIndex: loaded 2285 entries`/`SFX output buffer: 512 frames at 48000 Hz` 等）；Round60 将 `client-ext-e2e.ps1`/`client-probe-e2e.ps1` 改为 **`-SPAWN -NOAUDIO`** 并 fail-closed 断言日志无 `AudioIndex: loaded`/`SFX output buffer:`/`Music track not found:` 标记；muted NativeAOT probe、muted CoreCLR probe、muted Round47 ext E2E 三次回归均 PASS。Round58/59 的原始运行按未静音记录为历史/功能证据，静音口径以 Round60 为准。
5. **最新全量（Round60）**：`build-and-test.ps1` → `ALL BUILD AND PROBE CHECKS PASSED`；`test-engine.ps1 -Full` → `ENGINE REGRESSION CHECKS PASSED`：core lib **6540 passed / 11 WAIVED failed / 605 ignored = 7156** + 搬出的 `ext_native_host_contract` integration **4 passed** → 合并 **6544 passed / 11 WAIVED failed / 605 ignored = 7160 total**；client app `app::ext_ui` **15 tests 单独通过**（不计入 7160）。11 个失败仍是 D4 上游已知基线、用户 WAIVED，**不是全绿、不允许新增**。更早的 6484/6508/6520/6523/6524 等均为当轮历史数字。

## 2. Before → After 对照表（canonical）

| ID | Round56 及以前 canonical 口径（旧） | Round61 canonical 状态（新） | 被撤销/修正的关键表述 | 当前证据（详见 §3） |
|---|---|---|---|---|
| **D1** | `OPEN（Phase A headless 完成，真实接入待环境）`；影响栏写“真实 Oreo `[VeraUI]`/GPU/输入 Phase B 仍待 extension-enabled Oreo.exe/上游源码；D1 保持 OPEN”，后续动作“需可加载扩展的 Oreo 构建” | **PARTIAL**（Phase A headless + Round60 Phase B1 headless 真实 Rust 类型完成；真实 app GPU/输入接线 R61 进行中） | 撤销“待环境/待 extension-enabled Oreo.exe/上游源码/需可加载构建”；撤销把 D1 记为 OPEN 等待外部条件。**不提升为完成**：B1 是 headless CPU + 真实 Rust 类型，不是真实窗口显示/输入 | Round43–44 Phase A 116/116；Round60 `ui-phaseb-r60`、`ui-phaseb-abi-r60`、`artifacts/ui-phaseb-r60/client-ext-ui-tests.log`、`artifacts/ui-abi-r60/harness-run.log`、`artifacts/round60-build-and-test.log` |
| **D3** | `PARTIAL`；影响栏以 Round43 Full-Win64 环境校验为主，写“现成 stock `Game/Oreo.exe` 无扩展层加载器，扩展层真机 E2E 待 extension-enabled Oreo.exe/上游源码”；后续“扩展层真机 E2E 等可加载扩展的构建” | **PARTIAL**（真实客户端 180 帧离线切片已证；真实客户端存档/读档、真实玩家输入、多人/网络、长局、可见窗口人工验收、发布性能、UI 真实画面/输入未验收） | 撤销“扩展层真机 E2E 待 extension-enabled/上游”；把 Round43 环境校验降为历史背景。**范围如实**：已有证据仅 debug exe、隐藏窗口 `-SPAWN -NOAUDIO`、离线 180 帧、1 人类+1 AI、无人为输入/CUA、无存读档流程 | Round43 历史文档；Round57 `port-client-r57-2026-12-20.md`；Round58 `round58-build-opt-client-e2e-2026-12-20.md`、`client-ext-e2e-r58-2026-12-20.md`；Round59 `client-probe-r59-2026-12-20.md`；Round60 `round60-ui-phaseb1-build-split-audio-2026-12-20.md` 及 `artifacts/` 日志（§3.2） |
| **D4** | `WAIVED（用户搁置）`；影响栏“Round 49 全量 6508 passed / 11 WAIVED failed / 605 ignored（7124 total）”；证据指向 Round49 日志 | **WAIVED（用户搁置；非全绿，不允许新增）**；基线更新为 Round60 全量 **6544 passed / 11 WAIVED failed / 605 ignored = 7160 total**（core lib 6540+integration 4；client app ext_ui 15 单独通过）；同时记录 Round60 `build-and-test` PASS、`abi_gen --check` PASS、UiHeadless 116/116、qa-f1 94/94、qa-minor 98/98、object 305/305、TypedIniProbe 13/13、C# 52 build 0 failed | 6508/7124 等只作 Round49 历史数字，不再是当前基线；11 失败仍是 WAIVED 上游基线，不说成全绿；不盲目改阈值 | `artifacts/round60-test-engine.log`、`artifacts/round60-build-and-test.log`、`artifacts/ui-phaseb-r60/client-ext-ui-tests.log`；历史 `artifacts/round49-test-engine.log` |
| **D6** | `PARTIAL`；影响栏“仍缺：完整 app 启动预检/状态提示/真实对局扩展 E2E（stock Full-Win64 无扩展加载器）、shutdown/unload、CoreCLR hashes opt-in 且 runtimeconfig 未纳入哈希、无热重载”；后续“完整 app 真机 E2E 待 extension-enabled Oreo.exe/上游源码” | **PARTIAL**（真实客户端自动拉起/自动发现/loader 回退已验证；非上游阻塞）；**仍缺**：runtimeconfig 纳入哈希的兼容策略、启动预检/状态错误提示策略、显式 runtime shutdown/unload 语义（进程 clean shutdown 已见，不等同于扩展 runtime 显式卸载验收）、无热重载、C# fast loop（预编译 Rust 宿主 + dotnet-only，R61 并行推进）、完整零售 GUI/键鼠/存档/多人/发布性能 E2E（见 D3）、真实 `-SPAWN -NOAUDIO` UiOverlay probe（R61 UI B2） | 撤销“完整 app E2E 待 extension-enabled/上游源码/无扩展加载器”；改为列出真实验证过的 `-SPAWN -NOAUDIO` 自动拉起、`Mods/` 自动发现、manifest sha256 校验、6 种 pack 加载、describe NULL/错误回退/bridge/旧 pack fallback 与确实尚待的工程项 | Round57–60 报告与 `artifacts/port-client-r57/REPORT.md`、`artifacts/client-ext-e2e-r58/REPORT.md`、`artifacts/client-probe-r59/summary.json`、`artifacts/round60-client-*.log`；历史 `d6-hardening-2026-12-18.md`、`qa-round44-fixes-2026-12-18.md` |
| **D12** | `PARTIAL`；“仍无 Oreo 真实输入事件路由（与 D1 绑定），真实引擎路由待 Phase B/extension-enabled Oreo.exe”；后续“与 D1 Phase B 一并接入真实输入路径” | **PARTIAL**（headless 真实 Rust 类型事件逻辑已证；真实引擎 input callsites 待 R61）；Round60 Phase B1 在真实 `Gui` 节点上实现 pointer/focus/Tab/Enter/Escape/picture_key lifecycle 与 render_frame 事务（client app tests 15/15、独立 harness 395/395），但真实 pointer+keyboard callsites（normal+replay/observer）、焦点/拦截、redraw gate、teardown 未做 | 撤销“待 extension-enabled Oreo.exe”；不把 headless 事件逻辑当成真实引擎输入验收；保持 PARTIAL 直到真实画面+输入证据 | Round60 `ui-phaseb-r60-2026-12-20.md`、`ui-phaseb-abi-r60-2026-12-20.md`、`artifacts/ui-phaseb-r60/client-ext-ui-tests.log`、`artifacts/ui-abi-r60/harness-run.log`；Round43–44 Phase A 116/116 历史 |
| **D19** | `ENV（等上游）`；“client `cargo check` 仍缺 48 条编译期专有源资产”；“用户确认先不提供完整源码/嵌入资产，等上游提供再说…D19/Hook 2/3 挂起等上游”；后续“上游提供完整源码/资产后恢复 client build 与 Hook 2/3 schema+callsite+生命周期测试” | **PARTIAL**（Hook 2 `ScenarioStart`/Hook 3 `ScenarioEnd` 仍 **OPEN**；资产/构建/环境阻塞已撤销）。① Hook 1/16/17 world 上下文已实现；② 撤销“缺 48 条资产/等上游/挂起 client build”；真实资产已从 HEAD 恢复、真实 exe 已构建启动、真实客户端扩展 E2E 已完成；③ 仍 OPEN 的只是 Hook 2/3 无 schema `hooks[]`/engine callsite、缺生命周期语义/确定性/真实帧测试；④ 政策不变：不逆向提取作正式资产来源、不盲搜上游、真实资产来自本仓库 HEAD | 撤销 `ENV（等上游）` 整行理由；“缺 48 条编译期源资产”“等上游完整源码/嵌入资产”“D19/Hook 2/3 挂起等上游”“上游提供资产后恢复 client build”全部作废（是事实错误，不是延期）；D19 不再用 ENV，标 PARTIAL 并单列 Hook2/3 语义 OPEN | `specs/asset-materialization.md`、`specs/d19-embedded-assets-investigation.md`（顶部 canonical 更正；正文仅历史调查）；Round57–60 报告与 `artifacts/` 日志（§3）；`specs/api/oreo-ext-api-v0.json` `deferred_hooks`；评审 §18.2-1/2、§18.4-1 |

**未改状态的条目（核对）**：D2/D5/D11/D13/D14/D15/D17/D20 仍 `CLOSED`（D2/D4 等未发现残留 extension-enabled/等上游表述；D11 的 canonical 描述为顺序链式生效，不是旧“last-pack-wins”）；D7/D8/D9/D16/D18 仍 `PARTIAL`（其真实边界见 DEVIATIONS.md 各行；D18/对象扩展/typed INI 的 MVP 边界另见评审 §18.2-3/4、§18.4-4）；D10 仍 `DEFERRED`（Windows x64）。**状态图例 ENV 同时改写**：仅用于确属外部环境/上游且本仓库无法推进的阻塞；Round57/61 后当前表内无条目以 ENV 为主状态；D19/D3/D1/D6 不得再标 ENV 或归因于缺资产/等上游。

## 3. 精确证据索引（当前仓库路径；artifacts 为本机 ignored 产物）

### 3.1 归档报告（`docs/acceptance-history/`）

- **Round57**：[port-client-r57-2026-12-20.md](<I:/vera/docs/acceptance-history/port-client-r57-2026-12-20.md>)（真实资产恢复/构建/真实 GUI 启动；exe 142,676,480B、SHA-256、RTX2060 Vulkan、clean shutdown）、[round57-typed-ini-real-client-roundup-2026-12-20.md](<I:/vera/docs/acceptance-history/round57-typed-ini-real-client-roundup-2026-12-20.md>)、[typed-ini-r57-2026-12-20.md](<I:/vera/docs/acceptance-history/typed-ini-r57-2026-12-20.md>)、[objext-fixes-r57-2026-12-20.md](<I:/vera/docs/acceptance-history/objext-fixes-r57-2026-12-20.md>)、[real-sw-e2e-r57-2026-12-20.md](<I:/vera/docs/acceptance-history/real-sw-e2e-r57-2026-12-20.md>)。
- **Round58**：[round58-build-opt-client-e2e-2026-12-20.md](<I:/vera/docs/acceptance-history/round58-build-opt-client-e2e-2026-12-20.md>)、[client-ext-e2e-r58-2026-12-20.md](<I:/vera/docs/acceptance-history/client-ext-e2e-r58-2026-12-20.md>)（三份 NativeAOT pack 自动发现/加载/hash/replay/Pack.Damage 逐帧回调；含 Round60 静音 errata）、[build-time-optimization-r58-2026-12-20.md](<I:/vera/docs/acceptance-history/build-time-optimization-r58-2026-12-20.md>)、[qa-minor-fixes-r58-2026-12-20.md](<I:/vera/docs/acceptance-history/qa-minor-fixes-r58-2026-12-20.md>)。
- **Round59**：[round59-qa-f1-client-probe-ui-design-2026-12-20.md](<I:/vera/docs/acceptance-history/round59-qa-f1-client-probe-ui-design-2026-12-20.md>)、[client-probe-r59-2026-12-20.md](<I:/vera/docs/acceptance-history/client-probe-r59-2026-12-20.md>)（credits 账本/ProbeTechnoExt/双后端一致；含 Round60 静音 errata 与首次/final 数据澄清）、[qa-f1-fixes-r59-2026-12-20.md](<I:/vera/docs/acceptance-history/qa-f1-fixes-r59-2026-12-20.md>)、[build-time-optimization-r59-2026-12-20.md](<I:/vera/docs/acceptance-history/build-time-optimization-r59-2026-12-20.md>)。
- **Round60**：[round60-ui-phaseb1-build-split-audio-2026-12-20.md](<I:/vera/docs/acceptance-history/round60-ui-phaseb1-build-split-audio-2026-12-20.md>)（静音修复/Round60 总验证）、[ui-phaseb-r60-2026-12-20.md](<I:/vera/docs/acceptance-history/ui-phaseb-r60-2026-12-20.md>)、[ui-phaseb-abi-r60-2026-12-20.md](<I:/vera/docs/acceptance-history/ui-phaseb-abi-r60-2026-12-20.md>)、[build-time-split-r60-2026-12-20.md](<I:/vera/docs/acceptance-history/build-time-split-r60-2026-12-20.md>)、[object-extension-r55-2026-12-20.md](<I:/vera/docs/acceptance-history/object-extension-r55-2026-12-20.md>)、[extension-ini-metadata-r55-2026-12-20.md](<I:/vera/docs/acceptance-history/extension-ini-metadata-r55-2026-12-20.md>)。
- **历史/政策**：[full-win64-runtime-validation-2026-12-18.md](<I:/vera/docs/acceptance-history/full-win64-runtime-validation-2026-12-18.md>)（Round43 环境校验，仅历史）；[d6-hardening-2026-12-18.md](<I:/vera/docs/acceptance-history/d6-hardening-2026-12-18.md>)、[qa-round44-fixes-2026-12-18.md](<I:/vera/docs/acceptance-history/qa-round44-fixes-2026-12-18.md>)、[deviations-round43-46-2026-12-19.md](<I:/vera/docs/acceptance-history/deviations-round43-46-2026-12-19.md>)。

### 3.2 本机产物日志（`artifacts/`，ignored 本地证据）

- **Round57**：`artifacts/port-client-r57/REPORT.md`、`artifacts/port-client-r57/startup/baseline.ra2.final.log`、`artifacts/port-client-r57/cargo-build-real.log`、`artifacts/round57-build-and-test.log`、`artifacts/round57-test-engine.log`、`artifacts/round57-real-sw-e2e.log`。
- **Round58**：`artifacts/round58-build-and-test.log`、`artifacts/round58-test-engine.log`、`artifacts/client-ext-e2e-r58/REPORT.md`、`artifacts/client-ext-e2e-r58/work-damage-logprobe/logs/ra2.log`（`ShieldComponent logic update frame=…` 等逐帧托管回调输出）、`artifacts/client-ext-e2e-r58/replay-verify/`、`artifacts/qa-minor-r58/csharp-tests.log`。
- **Round59**：`artifacts/round59-build-and-test.log`、`artifacts/round59-test-engine.log`、`artifacts/client-probe-r59/summary.json`、`artifacts/client-probe-r59/work-*/mod/logs/ra2.log`、`artifacts/round59-client-probe-final-nativeaot.log`、`artifacts/round59-client-probe-final-coreclr.log`、`artifacts/qa-f1-r59/csharp-tests.log`、`artifacts/qa-round59-r60/REPORT.md`。
- **Round60**：`artifacts/round60-build-and-test.log`（`ALL BUILD AND PROBE CHECKS PASSED`）、`artifacts/round60-test-engine.log`（integration `4 passed`；core lib `6540 passed; 11 failed; 605 ignored`；`ENGINE REGRESSION CHECKS PASSED`）、`artifacts/round60-client-probe-audio-check.log`（muted NativeAOT probe PASS）、`artifacts/round60-client-probe-audio-check-coreclr.log`（muted CoreCLR probe PASS）、`artifacts/round60-client-ext-muted-check.log`（muted Round47 ext E2E PASS，final hash `4759329946972034892` vs control `10455157698139575519`）、`artifacts/ui-phaseb-r60/client-ext-ui-tests.log`（client app ext_ui 15/15）、`artifacts/ui-phaseb-r60/REPORT.md`、`artifacts/ui-abi-r60/harness-run.log`（395/395）、`artifacts/ui-abi-r60/REPORT.md`、`artifacts/build-split-r60/`、`artifacts/qa-round59-r60/REPORT.md`。

> 口径说明：`artifacts/*.log` 为本地产物、不随仓库提交；评审与归档报告中的数字以当轮最终日志为准。Round58/59 的原始真实客户端运行未带 `-NOAUDIO`，仅作功能/历史证据；任何“静音/无音频初始化”结论只引用 Round60 的 `round60-client-*` 日志。

### 3.3 规格/账本文件

- [specs/asset-materialization.md](<I:/vera/specs/asset-materialization.md>)：资产阻塞真正原因（sparse-checkout 隐藏 HEAD 真实资产）、`materialize-assets.ps1` 正解、Round57–60 实测与 D19 canonical 状态。
- [specs/d19-embedded-assets-investigation.md](<I:/vera/specs/d19-embedded-assets-investigation.md>)：顶部已加 Round61 canonical 结论；正文仅作 2026-12-18 历史调查，其中“缺资产/等上游/从 exe 提取或外部副本补缺”等建议已标注撤销。
- [specs/oreo-csharp-stage-review-2026-12-19.md](<I:/vera/specs/oreo-csharp-stage-review-2026-12-19.md>) §18（评审原文，未由本次修改）。
- [DEVIATIONS.md](<I:/vera/DEVIATIONS.md>)（顶部“⚠ 更正（Round 61）”块、图例、D1/D3/D4/D6/D12/D19 行、用户确认记录历史注记、历史日志横幅与 Round47–49 剩余项 errata）、[NIGHTLY-ACCEPTANCE.md](<I:/vera/NIGHTLY-ACCEPTANCE.md>)、[README.md](<I:/vera/README.md>)、[PROGRESS.md](<I:/vera/PROGRESS.md>)。

## 4. 各偏差剩余缺口（按评审 §18.4，canonical）

### D19（PARTIAL；Hook2/3 OPEN）

- **已撤销**：资产缺失、需上游完整源码/嵌入资产、无法构建/启动真实客户端、因此挂起 Hook 2/3 等一切以环境为由的说法。
- **仍 OPEN（语义）**：Hook 2 `ScenarioStart` / Hook 3 `ScenarioEnd` 无 schema `hooks[]`/engine callsite，缺生命周期语义定义、引擎 callsite、真实帧/确定性/边界测试；`deferred_hooks` 保留。后续只做该语义工作，不再等资产/环境，不做逆向提取作为正式资产来源。

### D1 / D12（PARTIAL；R61 UI Phase B2 待完成）

- **已证**：Phase A headless 116/116；Round60 Phase B1 Rust 真实类型 `ExtUiHost`（真实 `Gui` 节点、真实 `HudPaint::build_from` 生成 Solid/BitFont runs）、有界 owner mailbox、严格 VUI1 decoder、HostApi144 四 callbacks、C# guarded `UiHost`/`UiOverlayDemo`/`Pack.UiOverlay`+CoreCLR；client app tests 15/15、core wire+mailbox 20/20、独立 harness 395/395。**仅 headless CPU，不是真实窗口渲染/输入。**
- **R61 待办（评审 §18.4-2）**：`MatchState` 持有 `ExtUiHost`；`App::render_frame` 调用 `host.render_frame`；renderer 上传 `host.hud().instances()` 到真实 GPU buffer 并记录/绘制 Solid+Glyphs runs（放在 module Overlay 后、tooltips/modals 前）；`picture_key` 折入 `StillFrame::Battlefield`/禁用 still 跳过与 redraw gate；真实 pointer+keyboard input callsites（normal+replay/observer）；teardown/leave/pause/menu/loading 清理；真实 `-SPAWN -NOAUDIO` UiOverlay probe + stock control + trace/可选 readback。未知项：真实窗口是否显示扩展 UI、输入焦点是否抢 stock、layer/zoom/字体/theme 是否与真实 GPU 对齐。通过前 D1/D12 保持 PARTIAL、不标完成。

### D3（PARTIAL）

- 仍缺：真实客户端存档/读档流程、真实玩家键鼠输入（无人为输入/CUA）、多人/网络联机真实对局、长时间对局、可见窗口人工验收、发布版性能、UI 真实画面/输入（R61）。
- 已有真实客户端证据的边界：debug exe、隐藏窗口 `-SPAWN -NOAUDIO`、离线 180 帧、1 人类+1 AI、无人为输入/CUA、无存读档；不能等同完整零售 GUI/联机/长局验收。

### D6（PARTIAL）

- 仍缺：真实 app 启动预检/状态或错误提示策略；显式 runtime shutdown/unload 语义（进程 clean shutdown 已见不等同）；CoreCLR hashes 为 opt-in、runtimeconfig 未纳入哈希的兼容策略；无热重载；C# fast loop（预编译 Rust 宿主 + dotnet-only 快速路径，R61 并行推进）；完整零售 GUI/输入/存档/多人/发布性能 E2E；真实 `-SPAWN -NOAUDIO` UiOverlay probe（R61）。

### D4（WAIVED）与 QA/工程残余（评审 §18.4-3/4/5/6/7）

1. **D4**：11 个上游已知基线失败（6 `.sav` 夹具解码、2 个 object_turn 上限、1 个 door wire、2 个 gameplay 基线）用户 WAIVED；Round60 全量 6544 passed / 11 failed / 605 ignored = 7160 total；不是全绿、不允许新增。
2. **QA 残存事务/epoch 边界（§18.4-3）**：合法 OEXT 被更高层 engine snapshot/resource 校验（如 `require_player_resources`）拒绝时引擎侧不回滚已成功装入的 OEXT；AutoScriptHost/组件 trailer 无同类事务回滚；same-seed 新 match 首 tick handle 碰撞极端情形依赖 engine/generator epoch id；不影响当前 180 帧演示，但影响真实存档失败回退/多场景切换，应作为 R61/R62 高优先级 QA 项。
3. **对象扩展/typed INI 功能面（§18.4-4）**：OreoObjectExtension 真实只证 Techno，`[SaveField]` 仅标量+OreoRandom，回调异常无 per-instance 隔离，Anim/Bullet 未实测，性能/多 pack 未证；OreoTypeExtension 仅标量/单 enum，无集合/struct/flags/nullable，无 rules epoch/hot reload，真实客户端未逐值验证。是可用 MVP，不是 Ares/Phobos 全功能对等。
4. **ABI/构建稳定性（§18.4-5）**：见 §5 ABI 口径；fast loop 尚未脚本化为常规路径；`ext_native.rs` 仍约 394KB，full Rust 重编 10–28min 是工程效率主瓶颈，Round60 仅拆 4 个 host-contract tests。
5. **真实客户端 E2E 范围（§18.4-6）**：必须继续如实命名 debug/`-SPAWN`/`-NOAUDIO`/1 人类+1 AI/180 帧/无人为输入/无存读档；外挂启动器 `ClientApp`/CnCNet 启动器不在范围。
6. **Rust 频繁改动原因（§18.4-7）**：Round58 移出 perf 探针、Round60 拆首批集成测试已缓解但未消失；未来 R61 UI 接线、typed INI/rules epoch、事务回滚、Hook2/3 仍需真实 Rust 工作；C# fast loop 需 ABI/UI 基础稳定并预编译宿主落地后才充分发挥。

## 5. ABI 冻结政策口径（仅文档说明；本次不改 ABI/schema）

- ABI 主版本仍为 **1**；HostApi 近期按需 **append-only** 增长：104B（Round49 `SubjectExists`）→112B（Round57 `IniValue`）→144B（Round60 UI callbacks：`UiSubmit`@112/`UiPollInput`@120/`UiReset`@128/`UiScreenInfo`@136，`OreoUiScreenInfo`16B，`HostCapabilityUiV1`）；`abi_gen --check` PASS、append-only lock OK。
- **当前并未冻结 ABI 1.x**：评审 §18.2-5 指出仍是 append-only 演进期，需要正式固化“ABI 1.0 已冻结/仅追加”的兼容矩阵与旧 pack 行为；评审 §18.5-4 建议 UI B1 后暂停新增 Host API（除明确需求）、冻结 ABI 1.x 并落地预编译宿主 + dotnet-only 的 C# fast loop。
- 因此 canonical 文档不得把当前状态写成“ABI 1.0 已冻结”；旧 112B host 的 C# `UiHost` 以 StructSize/major/capability 安全拒绝、不触碰 offset≥112（`PAGE_NOACCESS` canary）是现有兼容证据，不等同于冻结承诺。R61 是否冻结/如何冻结待实现工作流完成后再更新。

## 6. 本次实际修改的 canonical 文件与历史处理（含 lead 授权的 follow-up）

| 文件 | 修改内容 |
|---|---|
| `DEVIATIONS.md` | 顶部新增“⚠ 更正（Round 61）”canonical 块（含 R61 状态、Round60 基线）；更新时间；状态图例重写（ENV/WAIVED/DEFERRED）；D1/D3/D4/D6/D12/D19 行重写并挂证据链接；用户确认记录加历史/撤销注记；Round47–60 日志前加历史横幅，Round47/48/49 “剩余”行追加 Round61 errata。**历史逐轮正文/数字保留为历史事实，不回写。** |
| `NIGHTLY-ACCEPTANCE.md` | 顶部改为 Round60 当前状态（canonical）+ R61 状态；旧 Round12–49 “当前状态/一句话状态/验证表/偏差摘要/下一步/限制”改写为最新口径（旧内容不再复述，历史见 PROGRESS/DEVIATIONS/归档报告）；§3 基准表保留并修正 §3.3 交叉引用；D19/D1/D3/D6/D12/D4 等与 DEVIATIONS 对齐。 |
| `README.md` | “当前状态”顶部加 Round60 最新口径/Round61 说明/评审 §18 与更正文档链接；当前全量基线与历史数字区分；累计已落地列表更新；新增 Round61（进行中、仅文档账本更正）条目；Round59/58/57/56/55 标为历史快照；构建注释的 packs 数量更新为 Round60 的 15 NativeAOT+8 CoreCLR。 |
| `PROGRESS.md` | 顶部更新为 Round60 已验证 + R61 进行中，新增 canonical 当前状态块；表标题改为逐轮历史并加口径提示；Round18/19/20/32/38 行内追加 Round57/61 更正注记；旧“当前验证证据（Round 49）”“当前状态/后续”整段重写为 Round60/Round61 canonical；说明区更新历史范围。 |
| `specs/d19-embedded-assets-investigation.md` | 顶部加 Round61 canonical 结论；标题/结论/含义/建议标为历史；明确指出“缺资产/等上游/提取或外部副本补缺”已撤销，仅保留 include/PE 技术分析为历史调查。 |
| `specs/asset-materialization.md` | “后续边界”更新为 Round61 口径；新增 Round58–60 续证与证据索引；明确 D19 PARTIAL 仅剩 Hook2/3、不提交占位/外部副本/逆向；保留 Round57 实测历史记录。 |
| `docs/acceptance-history/ledger-correction-r61-2026-12-20.md` | 本文件（新增）：before→after、证据索引、剩余缺口、ABI 冻结口径、修改清单。 |
| `specs/api/README.md`（follow-up） | 顶部加 Round61 canonical status note；原 L17（现 L19）D19 `ENV/缺 48 条资产/等上游` 整段改写为 D19 PARTIAL/Hook2/3 OPEN + 前提撤销声明；原 L109/L155（现 L111/L157）标为 `Historical round snapshot — Round 49 final (NOT current)` 并给出当前 Round60 基线；原 L156–158（现 L158–160）M3 UI/D1 OPEN/“incomplete snapshot 未验证 app 启动”改写为 Round60 B1 headless 真实 Rust 类型、R61 真实 app 接线进行中、真实客户端已存在且 D6 已验证项/余项。 |
| `specs/oreo-csharp-extension-layer.md`（follow-up） | §17 顶部加 Round61 canonical 注记（本节为 Round39 快照）；原 L988（现 L990）D19 `PARTIAL/ENV 阻塞` 加更正（资产/环境已撤销，仅 Hook2/3 OPEN）；原 L995（现 L997）P1 重入安全历史行追加 Round61 更正（D20 CLOSED、D1/D12 PARTIAL、D19 非 ENV）；原 L998/L1000/L1001（现 L1000/L1002/L1003）的 D1 `OPEN`、D6 完整 app 仍待验证、M3 UI 尚未接入真实节点的旧断言更新为 Round60/61 口径。 |
| `specs/ui-integration.md`（follow-up） | 顶部加 Round61 canonical UI status（D1/D12 PARTIAL；Round60 Phase B1 headless CPU + 真实 Rust `Gui`/`HudPaint` 类型完成；R61 Phase B2 真实 app 接线/GPU/输入/teardown/probe 进行中；真实 client 已存在，无 upstream/extension-enabled 阻塞）；原 L168/L181/L207/L222/L223（现 L170/L183/L211/L226/L227）更新为历史 Phase A 状态 + Round60/61 进展；§3.7/§4 Phase B 后/§6 标题加历史/进度注记。 |
| `specs/e2e-headless-bypass-2026-12-19.md`（follow-up） | 顶部加 Round61 canonical 更正（本文为 Round49/50 基于旧“缺 48 条资产”前提的 headless 可行性调研；资产前提已撤销，真实 client 已存在，Round58–60 真实客户端扩展 E2E 与 Round60 B1 证据；headless 结论仍作历史有效证据）；原 L50（现 L52）“仍需要 extension-enabled client/受 48 条缺资产阻塞”加删除线并给出 R61 现状与待办；保留“不占位/不逆向作正式来源”政策。 |
| `specs/script-instance-model.md`（follow-up） | 历史增补块前插入 Round61 canonical errata（D19 ENV 等为 2026-12-18 旧口径、已撤销；D19 PARTIAL 仅 Hook2/3 OPEN；D1/D12 PARTIAL；Round60 基线 6544/11/605=7160）；原 L163（现 L165）及 L169/L175/L182/L188（现 L171/L177/L184/L190）的 `D19 ENV` 加行内 Round61 更正。历史测试数字保留。 |
| `specs/reentrancy-safety-rfc.md`（follow-up） | 顶部加 Round61 canonical errata（历史 D19“Hook2/3 未接入/Phase3 未做”仅历史；ENV/等上游/缺资产口径已撤销；Hook1/16/17 已补齐；D19 PARTIAL 仅 Hook2/3 OPEN；D20 CLOSED；D1/D12 PARTIAL；Round60 基线 7160 total）；§7 历史 Round2/Round4/Phase3/D14 收口行（现 L182/L187/L203/L211）追加行内 Round61 注记。 |
| `specs/hook-callsite-mapping.md`（follow-up，额外发现） | L154（历史 Round42/43 快照）`Hook 2/3 未接入（D19 PARTIAL/ENV）` 与 `D20 PARTIAL` 加行内 Round61 更正：D19 资产/环境前提已撤销，现 PARTIAL 仅 Hook2/3 语义 OPEN；D20 已由 1C 契约 CLOSED；本行为历史快照，当前见 DEVIATIONS.md 顶部更正块。 |

**规模（word count）**：本文件 120 行 / 21,694 字符；按 CJK 字 + Latin/数字 token 计约 6,598 words（CJK 3,873 字 + Latin/数字 token 2,725；若按空格分词则更少，仅作规模参考）。

**未修改**：评审文件 `specs/oreo-csharp-stage-review-2026-12-19.md`（保留评审未提交更新供 lead 提交）；任何源码、ABI/schema/生成器、脚本、`artifacts/` 产物、历史轮次报告原文；未提交 commit；未运行构建/真实客户端/音频。

## 7. R61 状态

**R61 进行中，完成后更新。** 本次仅关闭评审 §18.4-1/§18.5-1 的文档账本冲突；评审 §18.4-2 的 UI Phase B2 真实 app 接线与真实 `-SPAWN -NOAUDIO` UiOverlay/control/trace/readback、§18.4-3 的 QA 事务/epoch 边界、§18.5-4 的 ABI 1.x 冻结与 C# fast loop 等由其他工作流并行实施与验证。在这些证据出现前，canonical 状态保持：D1/D3/D6/D12/D19 = PARTIAL（D19 的 Hook2/3 OPEN），D4 = WAIVED，不提前声称真实窗口 UI 显示/输入、事务回滚、fast loop 或任何 R61 实现结果已完成。


## 8. Round61 完成后实测更新（2026-12-20 晚）

Round61 实现/验证已完成，canonical 状态以上方更正为基线并补充：
- **D1/D12 仍 PARTIAL（证据升级）**：真实 `vera20k.exe`（142,786,560B，sha `f4cb7a17…d7287`）`-SPAWN -NOAUDIO` 180 帧隐藏离线遭遇战中，`Pack.UiOverlay` 自动加载后真实 GPU draw pass trace：`ui overlay applied gen=1 applied=1 nodes=3 runs=4 instances=21` → `drawn runs=4 instances=21`；经真实 `input::dispatch` hover/click（HOVER=30/CLICK=60 @96,125）→ `toggle from=Toggle to=Toggled clicks=1 frame=61` → `applied instances=22` → `drawn 4/22` → `cleared gen=2 reason=inactive`；`client-ui-e2e.ps1` 6 muted runs PASS、control 0 overlay/extension、replay-verify 矩阵通过。边界：trace/count 级，无像素 readback/截图、无 OS 键盘/窗口消息输入、无键盘真机/多人/长期性能；CoreCLR UI pack 未真机跑。
- **D6 PARTIAL**：`fast-csharp.ps1` 已落地（不调 cargo）：默认 warm 39.88s/19 stages/1021 checks；`-Quick` 3.09s/129 checks；新 exe `-Quick -RequireFreshHost` 4.93s/5 stages/129 checks PASS；仍余 runtimeconfig hash/状态提示/完整零售 GUI/存档/多人 E2E。
- **D19 不变**：PARTIAL，仅 Hook2/3 OPEN；资产/构建/环境阻塞已撤销。
- **D4 WAIVED 最新基线**：`build-and-test.ps1` PASS；core full suite **6541 passed / 11 WAIVED failed / 605 ignored = 7157**（`artifacts/round61-core-full-suite-direct.log`，Cargo 已构建测试二进制按 `.cargo/config.toml` RUST_MIN_STACK=16777216 运行；`test-engine.ps1 -Full` 在 integration 5/5、Pack.All 44/44 后因共享高负载重复重建被 lead 中断）+ integration **5 passed** → **合并 6546 passed / 11 WAIVED failed / 605 ignored = 7162 total**（比 Round60 +2 qa-txn Rust tests，无新增失败）。
- **QA 事务**：generated loader components+AutoScriptHost+OEXT 全事务回滚 34/34；snapshot admission 先 validate 后 install + multi-runtime rollback；2 个新 Rust tests PASS；app-level `prepare_resources` 后置拒绝回滚与 epoch id 尚未实现（设计见 qa-txn-fixes-r61 §5）。
- 总览：`docs/acceptance-history/round61-ui-phaseb2-fastloop-txn-2026-12-20.md`；QA R60 `artifacts/qa-round60-r61/REPORT.md`（F1–F4 已修，F5/F6 nits 记录）。

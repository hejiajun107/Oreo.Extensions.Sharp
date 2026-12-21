# Round 65 release 构建 / 性能 / typedini 真机验收（2026-12-21，`release-perf-r65`）

> 范围：本轮由 `release-perf-r65` 完成 release 构建与真机运行；其未及落文档。`release-docs-r65` 于 20:32+08 起做 **docs-only salvage**：只读 `artifacts/release-perf-r65/**`（并以 `artifacts/typedini-r64/final-client-D/**` 作 debug D 基线）并写本文件与 `artifacts/release-perf-r65/REPORT.md`；**未重跑 cargo/dotnet/真实客户端/测试、未改产品源码或脚本、未 commit**。文中数值均从逐次原始结果 JSON / 原始日志读取并复算，未照抄摘要；长证据表见 `artifacts/release-perf-r65/REPORT.md`。
>
> **结论：release 构建 exit 0（wall 852.16 s）；release 二进制身份与 debug D 不变性核验一致；干净矩阵 release/debug D 各 6 次全部 PASS，同 tick 的最终 state hash 与 replay SHA-256 逐字节一致；release 上的 typedini 真机探针最终 PASS（exit 0，64/64 值断言、180/180 invalid reads、70 行规范化转录一致、replay-verify 矩阵 PASS），hashes/规范化探针输出与 debug D 基线一致。** 性能数字仅为共享机器上同一固定场景的 **描述性 debug-vs-release 参考**，不是 FPS benchmark gate；覆盖边界见 §6。

## 1. 结论摘要

| 项目 | 结果 | 主要证据（相对 `artifacts/release-perf-r65/`） |
|---|---|---|
| release 构建 | **PASS**：`cargo build --release --bin vera20k --offline`，cwd `I:\vera\Oreo`，exit 0，wall **852.16 s = 14m12.157s** | `build-release-exit.txt`、`build-release.log`（末尾 `Finished` release profile in 14m 11s；无 error） |
| release exe 身份 | `Oreo\target\release\vera20k.exe`，**132,844,032 B**，mtime `2026-12-21T20:16:52.8170364+08:00`，SHA-256 `53ee9ff3e002bab682b4add61bd29e371310e98e63b7bfe512d0f25e5876cd87` | `release-exe-identity.txt`；salvage 于 20:34:39 复算字节/mtime/hash 一致 |
| debug D 未被 release 构建改动 | `Oreo\target\debug\vera20k.exe`，**142,927,360 B**，mtime `2026-12-21T19:05:52.7254033+08:00`，SHA-256 `ee5a38aaa6e39decc12a0e86d22d632b5d67c73b4b4dd73578e95f9450d664f2`，与预期相同 | `debug-exe-d-unchanged-after-release-build.txt`（20:18:27 记录）；salvage 复算一致；干净矩阵每条 `pinMatched=true` |
| 干净性能矩阵 | **12/12 PASS**（release 6 + debug D 6；180/600 ticks 各 3 次）；每次 exit 0、`result=quit`、frames==ticks、replay 末 tick==ticks、必需生命周期标记齐全、`audioMarkersAbsent=true`、`errors=[]`、`singleInstanceCollision=false` | `perf-release/results/*.json`、`perf/results/debug-*.json`、各自 `perf-console.log`/`runs/`；`clean-results-raw.json` 为派生摘要，已逐字段对账 |
| 状态/回放一致性 | 180 ticks（两种二进制各 3 次）final state hash 全为 **`144049588925382650`**，replay SHA-256 全为 `421726f7…c6717b5cf`；600 ticks（各 3 次）全为 **`13154934250802824957`**，replay SHA-256 全为 `f6d05aae…8fe7c4df` | 12 个原始结果 JSON 的 `finalStateHash`、`replaySha256`；抽检 `spawn_result.json` 与 replay `ending.state_hash` 一致 |
| release typedini 真机探针 | **PASS**，exit 0：control hash `144049588925382650`，mod/mod2 hash `15973673867785956862`；两次 mod 各 70 条 typed 行、规范化转录逐字节一致（SHA-256 `a37eaddd…183aa82c`）；64/64 值断言、0 failures、180 invalid reads、replay-verify 矩阵 PASS；与 debug D 基线 hash/转录一致 | `typedini-release/console.log`、`exit.txt`、`work/summary.json`、`work/{control,mod,mod2}/logs/ra2.log`；基线 `artifacts/typedini-r64/final-client-D/{console.log,work/summary.json}` |
| 排除的尝试 | 构建错 cwd 1 次；性能 attempt0（坏 tick 绑定 + 碰撞）、attempt1（并发实例碰撞）、首矩阵多出的 1 条 release PASS warm-up 均不纳入中位数；typedini PS7 空环境失败尝试保留 | 见 §5；原始证据均未删除/改写 |

## 2. 固定输入、构建与机器

- 运行起点记录：root HEAD `90e3bc5d4b5b8194c0dc76db6f0b59273368994c`、Oreo HEAD `3ae4cfdb0bc9520d64b0315741c9f020aaa05ee3`，`root-status-before.txt`/`oreo-status-before.txt` 均 0 字节（干净）。salvage 前段只读复核 HEAD 未变、Oreo `git status` 干净；root 下其他 R65 agent 的 docs/脚本不属本文件范围。本 salvage 只写本文件和 ignored artifact `REPORT.md`，源码/既有脚本/其他 docs 均未触碰，也未自行 stage/commit（运行期间 lead 将本文件初稿纳入其 R65 follow-up 提交）。
- 工具链（`toolchain.txt`）：rustc 1.100.1、cargo 1.100.1、`stable-x86_64-pc-windows-msvc`（default）、host `x86_64-pc-windows-msvc`。
- 机器（`machine.txt`，20:06 采样）：Intel Core i5-9600KF 6 核 6 线程 @3.70 GHz；RAM 31.91 GB（空闲 19.77 GB）；Windows 10 教育版 10.0.19045；显示适配器列出 NVIDIA GeForce RTX 2060 及 OrayIddDriver / GameViewer 虚拟显示适配器。真实客户端日志只证明 `GPU initialized: 2560x1440, format=Bgra8UnormSrgb`，未据此断言具体渲染适配器或独占机器。
- 成功构建：`build-start.txt` 20:02:25.138；实际 cargo `start=2026-12-21T20:02:42.1752411+08:00`、`end=2026-12-21T20:16:54.3172680+08:00`、exit 0、wall_seconds 852.16、wall_hms 00:14:12.157。`build-release.log` 末段警告汇总 `vera20k-relay-protocol` 1、`vera20k-core` 37、`vera20k` 15 warnings；无编译 error，最后 `Finished release profile [optimized] target(s) in 14m 11s`。
- 被排除的构建尝试 `build-release-attempt0-wrongcwd-*`：20:02:32.852–20:02:33.015，exit 101，wall 0.16 s，`error: could not find Cargo.toml in I:\vera or any parent directory`（在 root 而非 Oreo 启动）。随后已在正确 cwd 成功，原日志保留。

### 2.1 固定 exe 与实际文件复核

| 二进制 | 字节 | mtime（+08:00） | SHA-256 | salvage 复核 |
|---|---:|---|---|---|
| release `Oreo\target\release\vera20k.exe` | 132,844,032 | 2026-12-21T20:16:52.8170364 | `53ee9ff3e002bab682b4add61bd29e371310e98e63b7bfe512d0f25e5876cd87` | 20:34:39 只读重算字节/mtime/SHA-256 相同；typedini summary 与干净矩阵 `exeSha256` 相同 |
| debug D `Oreo\target\debug\vera20k.exe` | 142,927,360 | 2026-12-21T19:05:52.7254033 | `ee5a38aaa6e39decc12a0e86d22d632b5d67c73b4b4dd73578e95f9450d664f2` | 20:34:39 只读重算相同；干净矩阵 debug 行 `exeSha256`/`pinMatched=true` 相同 |

## 3. 干净性能矩阵（canonical dataset = 12 行）

### 3.1 组成、时序与逐次有效性

- `scripts/measure-client.ps1`（SHA-256 `03f891be75af32a615990a8e0b5298635e90bda93d431d82a967ee6207bb22a5`）/ `scripts/run-matrix.ps1`（SHA-256 `7a01b1172f93aa6d71996f47b57fbe1669065107fbb29654f0a7914cb8040945`）仅编排隐藏、静音、有界的真实客户端 `-SPAWN -NOAUDIO`，逐次新工作目录；环境 `VERA20K_SPAWN_HIDDEN_WINDOW=1`、`VERA20K_SPAWN_LEAVE_AT_FRAME=<ticks>`、`VERA20K_SPAWN_FRAME_COST=30`，并清除扩展/后端/CoreCLR 相关 env；模板冻结自 `artifacts/typedini-r64/final-client-D/work/control`（无扩展，`Mods` 仅 README）。`loadLines=[]`。脚本只读 exe 并核对 pin，不重建、不改 exe。
- 第一段 `perf/`（`perf-console.log` 20:26:00.179–20:27:31.769）：先 1 条 release warm-up `release-plain-180-r1`（PASS，wall 7.584 s），随后六条 debug D：180 r1→r3（20:26:11–20:26:40）、600 r1→r3（20:26:42–20:27:31）。**六条 debug 行进入 canonical 集；该首条 release PASS 不进入**（release 六条统一取随后 release-only 重跑，见下）。
- 第二段 `perf-release/`（`perf-release/perf-console.log` 20:27:52.791–20:29:10.849）：仅 release，顺序 180 r1→r3（20:27:54–20:28:21）、600 r1→r3（20:28:23–20:29:10）。**六条 release 行全部进入 canonical 集。**
- 因此 canonical 集 = `perf-release/results/release-*.json`（6）+ `perf/results/debug-*.json`（6），与 `clean-results-raw.json` 的 12 行及取值完全对应。干净运行是**顺序单实例**，不是成对交替/随机化；第一段并非纯 debug-only（含上述 1 条 release warm-up）。`matrix-runner-exit.txt`/`release-matrix-runner-exit.txt` 均 `matrix_runner_exit=0`；两段开跑前 `perf-precheck.txt`/`release-matrix-precheck.txt` 记录 `vera=0`。
- 逐次门禁（从 12 个原始 JSON 实查）：`status=PASS`、`exitCode=0`、`timedOut=false`、`exited=true`、`pinMatched=true`、`singleInstanceCollision=false`、`errors=[]`；`spawn_result` `result=quit`、`reportedExitCode=0`、`frames`==`ticks`（180 或 600）、`frameCost.first_frame=30`、`last_frame`==ticks、`frameCost.ticks`=151（180 ticks）或 571（600 ticks）；`replayLastTick`==ticks；`requiredMarkers` 三项（`GPU initialized:`、`CnCNet offline skirmish:`、`VERA20k shut down cleanly`）全 true；`audioMarkersAbsent=true`、`audioMarkersFound=[]`；`gpuInitLine="GPU initialized: 2560x1440, format=Bgra8UnormSrgb"`。release 各次 `stderrBytes=98`（仅 `Logging to …` 一行）；debug 部分运行另有 `ICU4X data error` 调试输出（935/2475 B），不影响 PASS 或静音断言。
- `clean-results-raw.json` 是派生摘要不是原始证据：审计将其 12 行逐字段与对应原始 JSON 比对（含 wall/ticks/tps/hash、frame/draw/service/tick/p99/pictures/lent、peakMB/cpu/logBytes/replaySha/collision/audio/gpu）全部一致（按摘要精度四舍五入）。本文件中位数由原始 JSON 的未舍入值重新计算。

### 3.2 干净矩阵中位数（每组 n=3；先取未舍入原始值中位数再显示）

| ticks | 二进制 | wall s | tps_wall | matchDur s | frame_ms | draw_ms | service_ms | tick_ms | tick_p99_ms | present_p99_ms |
|---:|---|---:|---:|---:|---:|---:|---:|---:|---:|---:|
| 180 | release `53ee9ff3…` | **7.516** | 23.948 | 3.903 | **1.607** | **1.296** | **0.310** | **0.229** | 0.6232 | 22.881 |
| 180 | debug D `ee5a38aa…` | **8.208** | 21.929 | 3.912 | **4.270** | **2.925** | **1.345** | **0.451** | 0.8295 | 23.4696 |
| 600 | release `53ee9ff3…` | **14.404** | 41.655 | 10.618 | **1.386** | **1.304** | **0.109** | **0.263** | 0.7313 | 23.2619 |
| 600 | debug D `ee5a38aa…` | **15.011** | 39.972 | 10.633 | **4.667** | **3.381** | **1.341** | **0.437** | 1.3574 | 23.7234 |

- 仅作描述性对照（release 中位数相对 debug D）：180 ticks wall −8.4%、`frame_ms` −62.4%（debug/release≈2.66）、`draw_ms` −55.7%、`service_ms` −76.9%、`tick_ms` −49.1%、`tick_p99_ms` 0.6232 vs 0.8295；600 ticks wall −4.0%、`frame_ms` −70.3%（≈3.37×）、`draw_ms` −61.4%、`service_ms` −91.8%、`tick_ms` −39.8%。`present_p99_ms` 两者同量级（约 22–24 ms），不能把 `frame_ms` 降幅外推为显示层 FPS/流畅度收益。
- 字段语义按客户端上报的 `frameCost` 原名保留；`lent_ticks` 等未在本文赋额外语义。**无阈值、无显著性检验、无 benchmark gate 结论。**

### 3.3 逐次实际值（canonical 12 行；ms 列显示到 4 位，时延单位均为 ms）

| run | wall s | tps_wall | matchDur s | frame_ms | draw_ms | service_ms | tick_ms | tick_p99_ms | present_p99_ms | final_state_hash | replay SHA-256 |
|---|---:|---:|---:|---:|---:|---:|---:|---:|---:|---|---|
| release-plain-180-r1 | 7.556 | 23.822 | 3.890 | 1.6065 | 1.2961 | 0.3104 | 0.2294 | 0.6232 | 23.3225 | 144049588925382650 | `421726f7…c6717b5cf` |
| release-plain-180-r2 | 7.472 | 24.089 | 3.903 | 1.5345 | 1.2241 | 0.3104 | 0.2285 | 0.7038 | 22.3923 | 144049588925382650 | 同上 |
| release-plain-180-r3 | 7.516 | 23.948 | 3.903 | 1.8801 | 1.5696 | 0.3104 | 0.2340 | 0.5767 | 22.8810 | 144049588925382650 | 同上 |
| debug-plain-180-r1 | 8.343 | 21.576 | 3.915 | 4.0370 | 2.7953 | 1.2417 | 0.4506 | 1.6586 | 23.4696 | 144049588925382650 | 同上 |
| debug-plain-180-r2 | 8.181 | 22.004 | 3.894 | 4.2704 | 2.9252 | 1.3452 | 0.4718 | 0.7007 | 22.7077 | 144049588925382650 | 同上 |
| debug-plain-180-r3 | 8.208 | 21.929 | 3.912 | 6.3543 | 4.8022 | 1.5522 | 0.4156 | 0.8295 | 24.3748 | 144049588925382650 | 同上 |
| release-plain-600-r1 | 14.136 | 42.444 | 10.614 | 1.3862 | 1.3041 | 0.0821 | 0.2092 | 0.5770 | 23.5852 | 13154934250802824957 | `f6d05aae…8fe7c4df` |
| release-plain-600-r2 | 14.457 | 41.503 | 10.625 | 1.4924 | 1.3282 | 0.1642 | 0.2633 | 0.7503 | 23.2619 | 13154934250802824957 | 同上 |
| release-plain-600-r3 | 14.404 | 41.655 | 10.618 | 1.1721 | 1.0626 | 0.1095 | 0.2870 | 0.7313 | 23.1317 | 13154934250802824957 | 同上 |
| debug-plain-600-r1 | 14.753 | 40.669 | 10.633 | 4.4237 | 3.0281 | 1.3956 | 0.4371 | 1.3574 | 23.8509 | 13154934250802824957 | 同上 |
| debug-plain-600-r2 | 15.050 | 39.866 | 10.669 | 5.9123 | 4.5714 | 1.3408 | 0.3944 | 0.7747 | 23.7234 | 13154934250802824957 | 同上 |
| debug-plain-600-r3 | 15.011 | 39.972 | 10.622 | 4.6671 | 3.3810 | 1.2861 | 0.4385 | 1.5577 | 22.6749 | 13154934250802824957 | 同上 |

- 完整 replay SHA：180 = `421726f759a6ff2ad135a754f3714410a01669b3e87ad92c7b031b2c6717b5cf`；600 = `f6d05aae46bd92dfb3b41cc75197fe6880132414f5f49349792d29e18fe7c4df`。12 行各字段原值（含 pictures/fc ticks/lent_ticks/peakMB/cpuSec/cpuCores/logBytes/stderrBytes）见 `REPORT.md` §3。
- 抽检原始客户端产物：`perf-release/runs/release-plain-180-r1/spawn_result.json` 的 frame_cost 与相应结果 JSON 一致；`perf-release/runs/release-plain-600-r3/spawn_result.json`、`perf/runs/debug-plain-180-r2/spawn_result.json`、`perf/runs/debug-plain-600-r3/spawn_result.json` 同理；replay 文件 `ending.state_hash` 实读为 `144049588925382650`（debug180-r2 与 release180-r1）。

## 4. Release 上的 typedini 真机探针（PASS）

### 4.1 成功运行 `typedini-release/`（exit 0）

- `console.log` 头部记录并实际校验：release exe = `53ee9ff3…76cd87`、132,844,032 B；pack 源 DLL `…\Pack.TypedIniClientProbe\bin\Release\net10.0\win-x64\publish\OreoPack.TypedIniClientProbe.dll` 与安装副本均 1,351,168 B、SHA-256 `0f741d1aefabdb20d778ac79a0aa0f3345d99a6962cbc9155978ac96af6c2b2a`；manifest SHA-256 `8b50361bf000cd703736a99d88f3ff86461e8b27199bec0414a0358397a9b8af`（实算安装 `manifest.json` 1227 B 一致）；map `typedini-release/work/generated-spawnmap.yrm` 123,620 B、SHA-256 `66e4edc6ebaa5b37da13e661d2b917164625fac79863ddefaa5eb0f836732e0f`。这些 pack/manifest/map 身份与 debug D 基线一致。
- 宿主/耗时：本轮 runner 记录为 **Windows PowerShell 5.1、总 wall 30.56 s**。注意持久化摘要**没有** wall/PSVersion 字段（runner 记录未落盘）；文件可佐证 `work/summary.json` `started=2026-12-21T20:25:22.9677293+08:00`，`console.log` mtime 20:25:51.608、`exit.txt` mtime 20:25:51.693（约 28.7 s 的启动至落盘跨度）。三案客户端内部秒数 summary 记 control 7.6 / mod 7.3 / mod2 7.6 s。

| 指标 | release control | release mod | release mod2 | debug D 基线（r64 final-client-D） |
|---|---|---|---|---|
| finalStateHash | `144049588925382650` | `15973673867785956862` | `15973673867785956862` | control `144049588925382650`；mod/mod2 `15973673867785956862`（**一致**） |
| logBytes | 84,228 | 96,929 | 96,832 | 84,704 / 97,407 / 97,409（不同构建日志字节数略异，不要求相等） |
| typed `[TYPEDINI-PROBE]` 日志行数 | 0 | 70 | 70 | 0 / 70 / 70（一致） |
| seconds（summary） | 7.6 | 7.3 | 7.6 | 8.4 / 8.1 / 8.1 |
| replay SHA-256 | `421726f7…c6717b5cf` | `20ae8f4a23cc59fc20c77f5c2f292f009448f6e40975a4e49c6f8262832b7f85` | 同 mod | control/mod 相同（**一致**） |
| loaded / verified | 无 pack 行（预期） | 日志实含 `manifest sha256 verified for …0f741d1a…` 与 `loaded oreo-pack:OreoPack.TypedIniClientProbe 0.1.0 (abi 1.0, backend 1, components demo.typedini.clientprobe@1.0.0#1)` | 同 mod | `loadedLine` 相同 |

- 规范化转录：summary `transcript={lines:70, sha256:a37eadddec0f3949905280ce021a745e2e33716903f7a0d854ef2b9c183aa82c, byteIdenticalAcrossTwoRuns:true, repeatedTypedLines:0}`；与 debug D 基线 `a37eaddd…183aa82c` 相同。原始 `mod`/`mod2` 日志逐条 grep `[TYPEDINI-PROBE]` 各 70 行。
- 逐值断言：summary `values` 64 条全部 `ok=true`（0 条非 ok），frames 1/60/120/180 × 16 属性，kinds 覆盖 `int/nullable-int/bool/nullable-bool/enum/nullable-enum/string/flags/int-array/string-array`。fail-closed：retail `MTNK Armor=heavy` 作为 Int32 在 frame 1/60/120/180 均确定性抛同消息 `expected a decimal Int32 (invariant culture)`（`expectedErrors` 4 条 `repeatSame=true, ok=true`）。release 客户端日志末尾实见摘要行 `[TYPEDINI-PROBE] summary frame=180 observed_frames=180 value_checks=64 value_failures=0 cache_identity_ok=true invalid_reads=180 invalid_ok=true`；`RESULT: PASS real client per-value typed INI probe (ticks=180)`。
- `--replay-verify` 5 例（原始值来自 summary `replayVerify`）：`control-noext` exit 0 hash `144049588925382650`；`control-with-ext` exit 1（预期负控：`recorded 0xfa003e9624c4d53a, reconstructed 0x7a2b8166d0fba54b`）；`mod-with-ext` exit 0 hash `15973673867785956862`；`mod-noext` exit 1（预期负控，反向 mismatch）；`mod2-with-ext` exit 0 hash `15973673867785956862`。探针 pack 会改变 state hash（`hashChangedByProbePack=true`，与 debug D 基线同），因此跨 pack 回放被拒是预期矩阵结果；总 `exit.txt=0`。
- 边界：**release 二进制本轮只做纯 `-SPAWN -NOAUDIO` 隐藏运行（180/600 ticks 干净矩阵）和上述 typedini 单探针**；未用 release 验证其他 CoreCLR/NativeAOT 扩展 pack、UI/输入/存档等完整功能矩阵。那些仍只有 debug D/R64 的证据，不能由本次推断 release 全功能通过。

### 4.2 保留的失败尝试 `typedini-release-attempt1-pwsh7-empty-env/`（exit 1，不作产品失败）

- `exit.txt=1`；`console.log`：control/mod/mod2 final hash 全为 `144049588925382650`，随后 `RESULT: FAIL [mod] log is missing manifest sha256 evidence line`；`work/summary.json` `ok=false, error="[mod] log is missing manifest sha256 evidence line"`，无 `values`/`transcript`/`replayVerify`。
- 原始日志实查：control/mod/mod2 `ra2.log` 均 **0 条 typed 行、无 manifest verified、无 loaded oreo-pack、hash 不变**；mod/mod2 安装的 `manifest.json` 仅 **706 B**，SHA-256 `d2bc4fd8c13423b0a9b04ec91df1ecdcc73f1e22c5431b44e733bb1302e16ec1`（成功运行是 1227 B / `8b50361b…`）；control 日志字节与成功运行相同 84228，而 mod/mod2 日志明显更短（84215/84116 B）。
- 即该尝试中扩展事实上未加载，是 harness 侧环境/产物伪影（目录名标明为 PowerShell 7 空环境尝试；最终成功运行在 Windows PowerShell 5.1 重跑并生成完整 manifest/pack 产物），不是引擎/release 负载失败。失败原件与日志原样保留；只采用随后 `typedini-release/` 完整 PASS 证据。

## 5. 尝试、排除与全量对账

全部结果 JSON 共 **32** 个：canonical 12 + 首矩阵多出的 release PASS 1 + attempt0 7 + attempt1 12。状态合计 **PASS 21 / FAIL 11**。排除的 PASS 同样不计入中位数，避免从被污染或废弃的尝试挑数。

| 来源目录 | 原始结果 | 处置 |
|---|---|---|
| `perf-release/results/`（6） | release 180 r1–r3、600 r1–r3：6 PASS | 全部纳入 canonical release |
| `perf/results/`（7） | 6 条 debug（180/600 r1–r3）PASS + 多出 1 条 `release-plain-180-r1` PASS（wall 7.584 s、hash `144049588925382650`、20:26:01–09） | 6 条 debug 纳入；该早期 release warm-up 是 PASS 但不纳入 canonical/中位数（release 由 release-only 整组重跑，r1=7.556 s）；原件保留于 `perf/results/release-plain-180-r1.json` 与 `perf/runs/release-plain-180-r1/` |
| `perf-attempt0-bad-int-array-binding/`（7） | 1 PASS：`release-plain-180-r1`（ticks 180、wall 10.022 s、hash `144049588925382650`，20:19:46–57 早期单独运行）；6 FAIL：`release/debug-plain-180600-r1..r3`，JSON `ticks=180600`、exit 1、wall 0.101–1.098 s、无 spawn_result/replay/生命周期标记 | **整轮排除**。坏 tick 绑定将 180/600 展开为 180600（该目录名即记录此 harness 缺陷；当前 `run-matrix.ps1` 以 `[string]$TicksList` 接收并在注释记录 `$Which` 历史变量名坑）。6 条 FAIL 的归档 `runs/*/stderr.log` 与 `logs/ra2.log` 实含 `cannot start an external session or replay while another VERA20k instance is running`，即并发实例拒绝，不是产品崩溃 |
| `perf-attempt1-concurrent-instance/`（12） | PASS 7：`release-plain-180-r1..r3`、`debug-plain-180-r1..r2`、`debug-plain-600-r2..r3`；FAIL 5：`debug-plain-180-r3`、`release-plain-600-r1..r3`、`debug-plain-600-r1`（exit 1、wall 0.114–0.892 s） | **整轮排除（含 7 条 PASS）**。归档日志中恰好上述 5 条 FAIL 含 `another VERA20k instance is running`；7 条 PASS 原始 stderr 无该拒绝但同属一次并发污染矩阵，故一并不用。`debug-600-r2/r3` 等 PASS 说明并非每条都撞上，但不做选择性采纳 |

- 对账补充：attempt0/attempt1 的旧结果 JSON **没有** `singleInstanceCollision` 字段（0/7、0/12；当时 harness 版本较旧），因此碰撞事实取自归档原始 `stderr.log`/`ra2.log` 原文，而非摘要布尔值；干净矩阵由最终 harness 写出 `singleInstanceCollision=false`。旧 attempt JSON 的 `stderrPath/logPath` 指向当时的工作路径 `perf\runs\…`，该路径后来被干净矩阵复用覆盖；**排除证据应读各自归档副本 `perf-attempt*/runs/*/stderr.log`、`logs\ra2.log`、`results\*.json`**。
- 最终 `scripts/run-matrix.ps1` 的代码与注释记录 harness 历史坑：`$TicksList` 当前为 `[string]`（对应 attempt0 的坏 int 绑定）；顶部注释明确说大小写不敏感的 `$Which` 会被 foreach 覆盖（注释称 attempt 2 bug，现改名 `$TargetExes/$WhichList`）。归档目录只有 attempt0/attempt1；无独立落盘结果证明的中间脚本状态不另作运行结论。
- release 纯运行冒烟证据也可由 canonical release 180/600 六次 PASS 直接支撑（180 hash `144049588925382650`、600 hash `13154934250802824957`）；attempt0 的早期 release PASS 只是旁证，不计入统计。

## 6. 诚实边界（不可外推）

1. **非 benchmark gate**：n=3/格、单机单固定场景、顺序运行非成对交替/随机化；共享主机（可能有其他 agent/后台负载），未记录 CPU 绑核/调频/温控/多次会话重复；无置信区间或显著性检验。数值只描述这两份二进制在该机该场景的 debug-vs-release 差异，不能当 FPS 承诺、性能验收门槛或普遍加速比；debug 构建自带调试开销，release 优化收益符合预期但本文不做归因分解。
2. **场景覆盖窄**：仅 2560x1440、hidden window、offline `-SPAWN -NOAUDIO`、固定 1v1 冻结模板、180/600 ticks（frame_cost 从 frame30 采样 151/571 ticks）、无扩展的 plain 运行；最大单次 wall 约 15 s。**没有 FPS/呈现流畅度测量、没有完整 soak/长时压测、没有多人/网络、没有其他分辨率/地图/模式/硬件验证**；`present_p99_ms` 两者接近，更不应从内部 `frame_ms` 推导可见 FPS。结果 JSON 仅 fail-closed 验证 muted 标记，未做听感/内容验收。
3. **release 覆盖有限**：release 二进制仅用于上述 plain 隐藏运行和 `typedini-release` 的 NativeAOT typedini 客户端探针；未用于其他扩展包、CoreCLR、UI/输入/对象扩展/存档等全量测试，不可宣称 release 整体功能等价或全量验收通过。
4. **typedini 范围**：单 probe pack、单 map、180 ticks、hidden/muted；PS5.1 总 wall 30.56 s 来自 runner 记录未持久化字段（artifact 仅 start/mtime 与客户端内部 seconds）；失败 PS7 空环境尝试与成功运行不同 manifest，失败原件保留且不归咎产品。debug D 对比取既有 r64 final-client-D artifact，不是本轮重建。
5. **文档 salvage**：原文未及生成，由只读 artifact 重建；没有本 agent 新跑的真机/构建测试，所有 PASS/数值/排除依据均来自上述冻结果文件。未改 Oreo/源码/其他 docs；本 agent 未执行任何 git 写入/commit；`artifacts/` 按 `.gitignore` ignored，本 docs 为新 tracked 文档，由 lead 统一纳入提交。salvage 期间只读观察到另一 R65 agent 的 debug `vera20k.exe` 在运行（20:31、20:34 查看；20:40:35 只读复查已无 `vera20k` 进程）；本 agent 未启动、操作或终止任何真实客户端/进程。

## 7. 证据索引（均相对 `I:\vera\`）

- 构建/身份：`artifacts/release-perf-r65/{build-release.log,build-release-exit.txt,release-exe-identity.txt,debug-exe-d-unchanged-after-release-build.txt,build-release-attempt0-wrongcwd.log,build-release-attempt0-wrongcwd-exit.txt,toolchain.txt,machine.txt,root-head.txt,oreo-head.txt,root-status-before.txt,oreo-status-before.txt}`。
- 性能原始：`artifacts/release-perf-r65/scripts/{measure-client.ps1,run-matrix.ps1}`；`perf-release/{perf-console.log,results/*.json,runs/*/{spawn_result.json,stderr.log,logs/ra2.log,replays/}}`；`perf/{perf-console.log,results/*.json,runs/*/}`；`clean-results-raw.json`（派生）；`matrix-runner-console.log`/`release-matrix-runner-console.log`、`*-exit.txt`、`perf-precheck.txt`/`release-matrix-precheck.txt`。
- 排除尝试：`artifacts/release-perf-r65/perf-attempt0-bad-int-array-binding/{perf-console.log,results/*.json,runs/*/}`；`perf-attempt1-concurrent-instance/{perf-console.log,results/*.json,runs/*/}`。
- typedini：`artifacts/release-perf-r65/typedini-release/{console.log,exit.txt,work/summary.json,work/{control,mod,mod2}/logs/ra2.log,work/runs/}`；失败 `typedini-release-attempt1-pwsh7-empty-env/{console.log,exit.txt,work/summary.json,work/*/logs/ra2.log}`；debug D 基线 `artifacts/typedini-r64/final-client-D/{console.log,work/summary.json}`。
- 详细原始表与本审计方法：`artifacts/release-perf-r65/REPORT.md`（ignored artifact，与原始证据并存）。

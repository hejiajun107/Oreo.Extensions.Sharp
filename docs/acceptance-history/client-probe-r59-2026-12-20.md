> **Round60 更正（2026-12-20）**：①QA qa-round59-r60 M1 发现 Round59 初版 client-probe-e2e.ps1 仅传 -SPAWN，实际初始化了音频；Round60 已改为 -SPAWN -NOAUDIO 并加音频标记断言（AudioIndex: loaded/SFX output buffer:/Music track not found: 出现即失败）；muted NativeAOT 重跑 PASS（artifacts/round60-client-probe-audio-check.log），最终日志无音频标记。②Minor m1：本文 pack hash c37c5958…/日志字节数为首次运行数据；最终 build-and-test 重发布后重跑的 NativeAOT pack 为 f066b7eac2e48e2f253bbb51070b8553861a08b744944a1ec763b399232ca37d（日志 artifacts/round59-client-probe-final-nativeaot.log），CoreCLR 仍 4f6a8f60…；两后端最终结果/哈希/203 行 transcript 不变。首次运行原始 NativeAOT workdir 已被后续运行覆盖，故同时保留首次与 final 记录。

# Round 59：真实客户端内可观测的扩展状态与 credits 账本（NativeAOT + CoreCLR）

日期：2026-12-20（Asia/Shanghai）
执行：`client-probe-r59`（delegated by `lead`）
详细证据：`artifacts/client-probe-r59/summary.json`、`artifacts/client-probe-r59/work-nativeaot/`、`artifacts/client-probe-r59/work-coreclr/`、根脚本 `client-probe-e2e.ps1`。
本轮本代理没有提交 commit、没有运行 cargo build/test/clean、没有重建或替换 `vera20k.exe`、没有修改 SDK/generator/核心 Rust、没有修改安装目录、没有使用 CUA/UI 自动化或发送游戏输入。

## 1. 结论

**PASS（真实 GUI 离线遭遇战 + replay 复验，NativeAOT 与 CoreCLR 两种 pack 都通过）。** 未修改的真实客户端 `I:\vera\Oreo\target\debug\vera20k.exe`（142,676,480 B，mtime `2026-12-20T11:52:54.9130776+08:00`，SHA-256 `8308126b56d910774b68d7f10c22b1c80d01b0d1ad39f454fb718a9f33b5869d`）以文档化 `-SPAWN` 自动运行真实的隐藏窗口离线遭遇战（1 人类 + 1 AI，真实 GPU 初始化、真实资产/规则/地图），到达 180 个模拟帧后自行 Leave、落盘诊断 replay 和 `spawn_result.json`、`result=quit / exit_code=0`、`VERA20k shut down cleanly`。

在**不设置任何 `OREO_NATIVE_EXTENSIONS*` 环境变量**的情况下，新样例由 `Mods/<Mod>/extensions/manifest.json` 自动发现、校验并加载。真实客户端自己的 `logs/ra2.log` 直接写出托管扩展的账本：

- `register component=demo.clientprobe.ledger markers=frame1:1+3,frame60+5 human_house=0`
- `pay seq=1 frame=1 house=0 amount=3 before=5000 same_callback_reread=5000 queued_pending_overlay=none paid_total=3`
- `settle seq=1 paid_at_frame=1 observed_frame=2 house=0 before=5000 after=5003 delta=3 expected=3 ok=true settled_markers=1`
- `pay seq=2 frame=60 house=0 amount=5 before=5003 same_callback_reread=5003 queued_pending_overlay=none paid_total=8`
- `settle seq=2 paid_at_frame=60 observed_frame=61 house=0 before=5003 after=5008 delta=5 expected=5 ok=true settled_markers=2`
- 全部 `credits frame=1..180` 连续 180 帧的权威余额：人类玩家 house 0 从 **5000 → 5003（帧 2 起）→ 5008（帧 61 起）→ 最终 5008**，净增 **+8**，且每一帧都等于起始 5000 加上已结算的扩展 marker；AI house 1 独立观测为 5000 → 4780（对局自然支出，不是本扩展写入）。
- 自动挂载的 `[OreoObjectExtension] ProbeTechnoExt` 在真实帧里挂到 4 个稳定 Techno handle：`0x0000000000000166`、`0x0000000000000167`、`0x0000000000000168`、`0x000000000000017d`；可见 `puts=1 updates=0 tag=put` → `created ... tag=created` → `first-update ... updates=1` → `milestone ... updates=60/120/180` → `removed ... updates=27`。handle `0x167` 的计数严格随帧推进：帧 0 `updates=1`、帧 59 `updates=60`、帧 119 `updates=120`、帧 179 `updates=180`。这些是每个对象自己的 `[SaveField]` 计数器，不是全局常量。

两种运行时的最终状态哈希、replay 字节与规范化探针文本完全一致，并且各自在两次全新客户端启动间逐位可重复：

| 运行时 | pack 产物（实测字节） | pack SHA-256 | 真实日志加载行 | 结果 | 最终状态哈希（十进制 / 十六进制） | replay（18,361 B）SHA-256 |
|---|---|---|---|---|---|---|
| NativeAOT | `OreoPack.ClientProbe.dll` 1,332,224 B | `c37c595851a77c4450f29f0d53323d088c7e1b50f45a3f89b6b8c67811c07611` | `loaded oreo-pack:OreoPack.ClientProbe 0.1.0 (abi 1.0, backend 1, components demo.clientprobe.ledger@1.0.0#1)` | 两次均 exit 0 / `quit` / 180 帧 | `16429511052389684584` / `0xe40159413f0a9568` | `21b9556e1ad66b8b364daed11e43dcc5e981e3e94599faa60625ff0fe957d6c4` |
| CoreCLR | `OreoPack.CoreClr.ClientProbe.dll` 20,992 B + bridge `oreo_coreclr_bridge.dll` 196,608 B | `4f6a8f606dd671a48ba7d38342608724c4efa7daec494b31bd54d1a420e7a8f7` + bridge `e4ec98e998275c11c180e32f945e10db84198bbd1aab8335ee165fdbba32b081` | `loaded oreo-pack:OreoPack.CoreClr.ClientProbe 0.1.0 (abi 1.0, backend 2, components demo.clientprobe.ledger@1.0.0#1)` | 两次均 exit 0 / `quit` / 180 帧 | `16429511052389684584` / `0xe40159413f0a9568` | `21b9556e1ad66b8b364daed11e43dcc5e981e3e94599faa60625ff0fe957d6c4` |
| 对照（无 pack，两种运行时各两次） | — | — | 日志中 `oreo_ext` / `loaded oreo-pack` / `[CLIENT-PROBE]` 均 **0** 行 | 四次均 exit 0 / `quit` / 180 帧 | `12569771752959507650` / `0xae70cccfd2e3fcc2` | `83418976190ecded60a8600dda047758cb9d5044a942310c72975b5327b65d4f` |

XOR 差 `control ^ mod = 0x4a71958eede969aa`。

replay-verify 也由同一真实 exe 在两种运行时下分别通过：对照 replay 仅 stock 通过、启用 pack 被拒；扩展录制的 replay 仅在启用匹配 pack 时通过并逐位复现 `16429511052389684584`，无 pack 被拒。详见 §6。

## 2. 新增内容与范围

新增样例（全部在本代理独占的新目录内）：

- `extensions/samples/ClientProbeDemo/ClientProbeDemo.csproj`、`ClientLedgerProbeComponent.cs`、`ProbeTechnoExt.cs`：共享 C# 探针源码。
  - `demo.clientprobe.ledger` 是普通 `OreoExtensionBase` 组件，`[OreoHookBinding(OreoAbi.HookFrameEnd)]` + `[OreoGlobal(OreoAbi.HookFrameEnd)]`，只调用现有公开 API `context.Log`、`context.Houses[i].Credits`、`context.Houses[0].AddMoney`。`ObservedFrames/PaidCredits/LastHumanCredits/LastAiCredits/SettledMarkers/ObservedMarkerDelta` 是 `[SaveField]` 状态。
  - `ProbeTechnoExt` 是 `[OreoObjectExtension(Owner = ObjectCategory.Techno)] public sealed partial class`，不写任何组件或 INI `Scripts=`；由生成器自动宿主在真实对象生命周期回调中驱动。`Counter/Puts/Tag` 是 `[SaveField]`。它只读自己的计数并 `context.Log`，不排队任何游戏动作。`OnTechnoCreated`、`OnTechnoPut`、`OnTechnoUpdate`、`OnTechnoRemove`、`OnTechnoDestroyed` 各自输出带稳定 `Handle` 的行。
- `extensions/samples/Pack.ClientProbe/Pack.ClientProbe.csproj`：NativeAOT pack（沿用 `Pack.Round47`/`Pack.ObjectExt` 的 `PublishAot`/`NativeLib=Shared`/`OreoExtensionRuntime` 模式）。
- `extensions/samples/Pack.CoreClr.ClientProbe/Pack.CoreClr.ClientProbe.csproj` 与 `OreoPack.CoreClr.ClientProbe.runtimeconfig.json`：CoreCLR 变体（沿用 `Pack.CoreClr.Round47` 模式）。
- 根 `client-probe-e2e.ps1`：新自包含脚本（`#requires -Version 5.1`，未改 `client-ext-e2e.ps1`）。
- `artifacts/client-probe-r59/`：`summary.json`（聚合）、`work-nativeaot/`、`work-coreclr/`、PS5.1 控制台日志与构建日志。
- `build-and-test.ps1`：仅追加本 pack 的发布/构建项，精确 diff 见 §8；本代理**没有**执行完整 `build-and-test.ps1`。

本代理未编辑其他已有文件。工作树还同时存在其他代理对 SDK/generator/TypedIniProbe 等的修改；它们不是本代理的改动，本代理未回退或提交。构建日志显示本代理的 pack 只引用现有公共 SDK/生成器，未改其源码。

## 3. 构建命令与固定产物

在根目录分别执行（`dotnet` 11.0.101 环境；未用 cargo）：

```powershell
dotnet publish -c Release -r win-x64 --nologo   # 工作目录 extensions\samples\Pack.ClientProbe，28.7 s，exit 0
dotnet build extensions\samples\Pack.CoreClr.ClientProbe\Pack.CoreClr.ClientProbe.csproj -c Release --nologo   # 2.6 s，exit 0
```

原始输出：`artifacts/client-probe-r59/build-nativeaot.log`（5,316 B）、`build-coreclr.log`（1,298 B）。构建时 mtime：NativeAOT publish DLL `2026-12-20T14:03:19.6173575+08:00`，CoreCLR DLL `2026-12-20T14:03:36.6568150+08:00`。CoreCLR bridge 是工作区已有的 `ext-coreclr-bridge\target\release\oreo_coreclr_bridge.dll`（mtime `12:12:40.2668042+08:00`），本代理未重建它；脚本只复制到隔离目录并在 manifest 的 `hashes` 中逐项校验。SDK/generator 正被其他代理并发编辑，因此最终整合构建时应由 `build-and-test.ps1` 重新发布；本报告钉住的是实际加载并实测的上述字节哈希。

## 4. 实测命令与文件位置

脚本 `I:\vera\client-probe-e2e.ps1`：48,561 B，SHA-256 `d2e1a98a3fb8b07093f75a0e0859329caf056368a7d892e4f2dd502bbd682c8d`（最终 NativeAOT 与 CoreCLR PASS 使用同一字节；NativeAOT 运行前后哈希一致）。经 **Windows PowerShell 5.1**（`C:\Windows\System32\WindowsPowerShell\v1.0\powershell.exe`）实际运行：

```powershell
& 'C:\Windows\System32\WindowsPowerShell\v1.0\powershell.exe' -NoProfile -ExecutionPolicy Bypass -File I:\vera\client-probe-e2e.ps1 -Runtime NativeAOT
# exit 0；打印 RESULT: PASS real client observable probe E2E (runtime=NativeAOT, ticks=180)
& 'C:\Windows\System32\WindowsPowerShell\v1.0\powershell.exe' -NoProfile -ExecutionPolicy Bypass -File I:\vera\client-probe-e2e.ps1 -Runtime CoreCLR
# exit 0；打印 RESULT: PASS real client observable probe E2E (runtime=CoreCLR, ticks=180)
```

默认工作目录分别是 `artifacts\client-probe-r59\work-nativeaot` 与 `work-coreclr`。PS5.1 控制台完整日志：`artifacts/client-probe-r59/script-ps51-nativeaot.log`、`script-ps51-coreclr.log`。最终 NativeAOT 运行在机器被并发构建重载时耗时约 365.7 s（单个控制组客户端 113.9 s，仍低于脚本 180 s 超时）；CoreCLR 运行约 152.1 s。两者均自行退出，未触发超时/kill。脚本也支持 `-WorkDir`、`-Map`、`-Ticks`（≥70）、`-Ra2Dir`、`-ExePath`、`-TimeoutSeconds`、`-Build`（缺失时用 dotnet 构建所选 pack）。

每次运行脚本先清理并重建自身 `WorkDir` 下的 `control`、`control2`、`mod`、`mod2`、`mapgen`、`cli`、`runs`、生成地图和捕获文件；只在 `finally` 恢复自身改过的进程环境变量。生成地图使用真实客户端 CLI，结果两次运行时均与 Round58 相同：123,620 B，SHA-256 `66e4edc6ebaa5b37da13e661d2b917164625fac79863ddefaa5eb0f836732e0f`，回执 `{"code":"VR1-0020E-00104-0G400-00000-20000-00000-MJ232-G","sha256":"66e4edc6ebaa5b37da13e661d2b917164625fac79863ddefaa5eb0f836732e0f","byte_length":123620,"seed":4242,"players":2}`。

隔离 `spawn.ini` 本轮 `[Settings] Name=OreoClientProbe`、`PlayerCount=1`、`AIPlayers=1`、`Seed=-2147483648`、`Credits=5000`、`GameSpeed=1`、`Side=0`，并启用 `VERA20K_SPAWN_HIDDEN_WINDOW=1`、`VERA20K_SPAWN_LEAVE_AT_FRAME=180`；启动参数只有 `-SPAWN`。`Name` 与 Round58 的 `OreoClientE2E` 不同，所以对照基线哈希 `12569771752959507650` 与 Round58 报告的控制哈希不同是配置相关的预期现象，不应直接跨配置比较绝对值；本轮所有比较都在同一配置内。

布局：

- NativeAOT：`<mod>/Mods/ClientProbe/extensions/{manifest.json,OreoPack.ClientProbe.dll}`；manifest SHA-256 `a145b3f03b1ca3cb5d12aab7276b6573bda37c63e71adf94b78f772bdfe21129`。`mod2` 由脚本复制同一安装布局到自己的目录后独立启动。
- CoreCLR：`<mod>/Mods/ClientProbeCoreClr/extensions/manifest.json`（SHA-256 `450e54cd9ebc6d051d355d4f83ae7d7f86739e1da93617f969c3d5f7921a955f`）、`bridge/oreo_coreclr_bridge.dll`、`packs/clientprobe/`（pack DLL、runtimeconfig、deps、SDK 依赖）。`runtimes.coreclr` 只含一个条目，使用 `hashes` 同时覆盖 bridge 与 packs；真实日志显示 `coreclr layout=framework-dependent`，由系统安装的 .NET 10 运行。

## 5. 真实客户端日志证据（精确值）

### 5.1 加载/运行环境（最终 NativeAOT 的 `work-nativeaot/mod/logs/ra2.log`，113,589 B）

```text
[2026-12-20T06:24:48Z INFO  vera20k::render::gpu] GPU initialized: 2560x1440, format=Bgra8UnormSrgb
[2026-12-20T06:24:55Z INFO  vera20k::app::cncnet] CnCNet offline skirmish: scenario=Some("I:\\vera\\artifacts\\client-probe-r59\\work-nativeaot\\mod\\spawnmap.map"), players=2, seed=Some(2147483648)
[2026-12-20T06:24:57Z INFO  oreo_ext] manifest sha256 verified for Mods\ClientProbe\extensions\OreoPack.ClientProbe.dll: c37c595851a77c4450f29f0d53323d088c7e1b50f45a3f89b6b8c67811c07611
[2026-12-20T06:24:57Z INFO  oreo_ext] loaded oreo-pack:OreoPack.ClientProbe 0.1.0 (abi 1.0, backend 1, components demo.clientprobe.ledger@1.0.0#1)
[2026-12-20T06:24:57Z INFO  oreo_ext] [CLIENT-PROBE] register component=demo.clientprobe.ledger markers=frame1:1+3,frame60+5 human_house=0
...
[2026-12-20T06:25:25Z INFO  vera20k::app::match_runtime::sim_tick] Deterministic diagnostic log flushed: 181 ticks -> replays\replay_tick180_1797747924.json
[2026-12-20T06:25:27Z INFO  vera20k::app::cncnet] External launch result: {"result":"quit","exit_code":0,"mode":"single","match_id":null,"source_index":null,"frames":180,"duration_seconds":16.601,"opponents_left":false,"reason":null,"network_quality":null}
[2026-12-20T06:25:27Z INFO  vera20k::entry] VERA20k shut down cleanly
```

CoreCLR 的 `work-coreclr/mod/logs/ra2.log`（114,263 B）除 `[CLIENT-PROBE]` 外，其 oreo_ext 加载证据为：

```text
coreclr layout=framework-dependent packs=Mods\ClientProbeCoreClr\extensions\packs/clientprobe/OreoPack.CoreClr.ClientProbe.dll runtimeconfig=Mods\ClientProbeCoreClr\extensions\packs/clientprobe/OreoPack.CoreClr.ClientProbe.runtimeconfig.json
manifest sha256 verified for Mods\ClientProbeCoreClr\extensions\bridge/oreo_coreclr_bridge.dll: e4ec98e998275c11c180e32f945e10db84198bbd1aab8335ee165fdbba32b081
manifest sha256 verified for Mods\ClientProbeCoreClr\extensions\packs/clientprobe/OreoPack.CoreClr.ClientProbe.dll: 4f6a8f606dd671a48ba7d38342608724c4efa7daec494b31bd54d1a420e7a8f7
manifest hashes verified for Mods\ClientProbeCoreClr\extensions\bridge/oreo_coreclr_bridge.dll: 2 artifact(s) (bridge + all packs)
loaded oreo-pack:OreoPack.CoreClr.ClientProbe 0.1.0 (abi 1.0, backend 2, components demo.clientprobe.ledger@1.0.0#1)
```

两种运行时及两组全新启动均无 `ERROR oreo_ext`、无 panic、无 `[CLIENT-PROBE] error`。对照日志（`work-nativeaot/control/logs/ra2.log` 等）含 GPU/离线遭遇战/`VERA20k shut down cleanly`，`[CLIENT-PROBE]`/`oreo_ext`/`oreo-pack` 为 0 行。

### 5.2 Credits 账本（宿主权威余额，逐帧）

`context.Houses[i].Credits` 走 Host `Get`（house引用 + `OreoProperty.Money` 82）。`AddMoney` 只入队，Load 的同回调重读仍为旧值，下一帧 `FrameEnd` 才能读到安全点 drain 后的余额。真实日志中的完整交易（以下 5 行来自最终 NativeAOT mod 日志；CoreCLR 的规范化探针文本逐字节相同）：

```text
[CLIENT-PROBE] register component=demo.clientprobe.ledger markers=frame1:1+3,frame60+5 human_house=0
[CLIENT-PROBE] pay seq=1 frame=1 house=0 amount=3 before=5000 same_callback_reread=5000 queued_pending_overlay=none paid_total=3
[CLIENT-PROBE] settle seq=1 paid_at_frame=1 observed_frame=2 house=0 before=5000 after=5003 delta=3 expected=3 ok=true settled_markers=1
[CLIENT-PROBE] pay seq=2 frame=60 house=0 amount=5 before=5003 same_callback_reread=5003 queued_pending_overlay=none paid_total=8
[CLIENT-PROBE] settle seq=2 paid_at_frame=60 observed_frame=61 house=0 before=5003 after=5008 delta=5 expected=5 ok=true settled_markers=2
```

关键 `credits` 帧（格式 `credits frame=F human_house=0 human=B ai_house=1 ai=A seen=S paid_total=P`；`paid_total` 在本帧 `pay` 之前记录，故帧 60 仍为 3，帧 61 起为 8）：

```text
[CLIENT-PROBE] credits frame=1 human_house=0 human=5000 ai_house=1 ai=5000 seen=1 paid_total=0
[CLIENT-PROBE] credits frame=2 human_house=0 human=5003 ai_house=1 ai=5000 seen=2 paid_total=3
[CLIENT-PROBE] credits frame=60 human_house=0 human=5003 ai_house=1 ai=5000 seen=60 paid_total=3
[CLIENT-PROBE] credits frame=61 human_house=0 human=5008 ai_house=1 ai=5000 seen=61 paid_total=8
[CLIENT-PROBE] credits frame=180 human_house=0 human=5008 ai_house=1 ai=4780 seen=180 paid_total=8
```

脚本对两种运行时、四个扩展运行全部逐行断言：180 条 `credits` 帧号严格 `1..180`、`seen=1..180`、house 索引 0/1；每帧人类余额恰为 `5000 + (帧≥2?3:0) + (帧≥61?5:0)`；两次支付同回调重读等于支付前值（无 pending overlay）；结算 `delta` 分别恰为 +3、+5 且 `ok=true`；最终净增 +8。人类起始 5000 与 `spawn.ini Credits=5000` 一致。house 0 是 `cncnet_spawn` 约定的本地人类槽位（`Multi1` → 人类 house 0），其结果也由上述余额轨迹印证。AI house 1 的 -220 只如实记录为观测到的对局内变化；探针从未向 house 1 排队任何写入，也不把它归因于扩展。

### 5.3 自动 per-object 状态（`ProbeTechnoExt`）

实际客户端真实回调次序：对新对象先 `put`（hook 14），随后 `created`（hook 4），因此 `created` 行里 `puts=1 updates=0`。这是实测 hook 次序；脚本按该次序校验，不假设 `created` 必定先于 `put`。全部 18 条 object 行（原始日志去时间戳，保留 `[CLIENT-PROBE]` 前缀）：

```text
[CLIENT-PROBE] object event=put handle=0x0000000000000166 puts=1 updates=0 tag=put
[CLIENT-PROBE] object event=created handle=0x0000000000000166 puts=1 updates=0 tag=created
[CLIENT-PROBE] object event=put handle=0x0000000000000167 puts=1 updates=0 tag=put
[CLIENT-PROBE] object event=created handle=0x0000000000000167 puts=1 updates=0 tag=created
[CLIENT-PROBE] object event=put handle=0x0000000000000168 puts=1 updates=0 tag=put
[CLIENT-PROBE] object event=created handle=0x0000000000000168 puts=1 updates=0 tag=created
[CLIENT-PROBE] object event=first-update handle=0x0000000000000166 frame=0 updates=1 tag=created
[CLIENT-PROBE] object event=first-update handle=0x0000000000000167 frame=0 updates=1 tag=created
[CLIENT-PROBE] object event=first-update handle=0x0000000000000168 frame=0 updates=1 tag=created
[CLIENT-PROBE] object event=put handle=0x000000000000017d puts=1 updates=0 tag=put
[CLIENT-PROBE] object event=created handle=0x000000000000017d puts=1 updates=0 tag=created
[CLIENT-PROBE] object event=removed handle=0x0000000000000168 updates=27 puts=1 tag=created
[CLIENT-PROBE] object event=first-update handle=0x000000000000017d frame=26 updates=1 tag=created
[CLIENT-PROBE] object event=milestone handle=0x0000000000000167 frame=59 updates=60 tag=created
[CLIENT-PROBE] object event=milestone handle=0x000000000000017d frame=85 updates=60 tag=created
[CLIENT-PROBE] object event=milestone handle=0x0000000000000167 frame=119 updates=120 tag=created
[CLIENT-PROBE] object event=milestone handle=0x000000000000017d frame=145 updates=120 tag=created
[CLIENT-PROBE] object event=milestone handle=0x0000000000000167 frame=179 updates=180 tag=created
```

脚本断言的精确统计：`distinct_handles=4`；`put=4`、`created=4`（每 handle 各一次）；`first-update=4`；`milestone=5`；`removed=1`（`OnTechnoRemove`，无 `destroyed`）；最大已记录计数 `180`。per-handle：

| handle | Put / Created | first-update | 已记录的 milestone（帧 → updates） | 移除 |
|---|---|---|---|---|
| `0x0000000000000166` | 各一次 | 帧 0 → 1 | 无（日志未记录 milestone） | 未观察到 |
| `0x0000000000000167` | 各一次 | 帧 0 → 1 | 59→60，119→120，179→180 | 未观察到 |
| `0x0000000000000168` | 各一次 | 帧 0 → 1 | 无 | `removed updates=27 puts=1` |
| `0x000000000000017d` | 各一次 | 帧 26 → 1 | 85→60，145→120 | 未观察到 |

对达到 milestone 的对象，脚本逐条验证 `milestone_frame = first_update_frame + (updates - 1)`，即每模拟帧恰自增 1，且 milestone 计数为 60 的倍数、递增严格、与 `[SaveField] Counter` 一致。`Tag` 是样例自己的状态字段：Put 时 `"put"`、Created 时 `"created"`；计数器本身不依赖 tag。`0x166` 只记录到首次更新，不能据此宣称其最终计数值。对象行只证明探针实例的附加、计数与移除；它不声称修改了对象生命值/位置等游戏属性。

### 5.4 确定性汇总

| 运行时与启动 | 角色 | 日志字节 | replay 文件名 | 最终状态哈希 | replay SHA-256 |
|---|---|---:|---|---|---|
| NativeAOT `control` | 无扩展 | 85,529 | `replay_tick180_1797747837.json` | `12569771752959507650` | `83418976190ecded60a8600dda047758cb9d5044a942310c72975b5327b65d4f` |
| NativeAOT `control2` | 无扩展 | 85,645 | `replay_tick180_1797747885.json` | `12569771752959507650` | `83418976190ecded60a8600dda047758cb9d5044a942310c72975b5327b65d4f` |
| NativeAOT `mod` | ClientProbe | 113,589 | `replay_tick180_1797747924.json` | `16429511052389684584` | `21b9556e1ad66b8b364daed11e43dcc5e981e3e94599faa60625ff0fe957d6c4` |
| NativeAOT `mod2` | ClientProbe | 113,467 | `replay_tick180_1797747987.json` | `16429511052389684584` | `21b9556e1ad66b8b364daed11e43dcc5e981e3e94599faa60625ff0fe957d6c4` |
| CoreCLR `control` | 无扩展 | 85,644 | `replay_tick180_1797747527.json` | `12569771752959507650` | `83418976190ecded60a8600dda047758cb9d5044a942310c72975b5327b65d4f` |
| CoreCLR `control2` | 无扩展 | 85,646 | `replay_tick180_1797747557.json` | `12569771752959507650` | `83418976190ecded60a8600dda047758cb9d5044a942310c72975b5327b65d4f` |
| CoreCLR `mod` | ClientProbe CoreCLR | 114,263 | `replay_tick180_1797747575.json` | `16429511052389684584` | `21b9556e1ad66b8b364daed11e43dcc5e981e3e94599faa60625ff0fe957d6c4` |
| CoreCLR `mod2` | ClientProbe CoreCLR | 114,265 | `replay_tick180_1797747589.json` | `16429511052389684584` | `21b9556e1ad66b8b364daed11e43dcc5e981e3e94599faa60625ff0fe957d6c4` |

所有 replay 均 18,361 B。四次无扩展启动得到完全相同哈希与字节完全相同的 replay（仅文件名含时间戳）；四次扩展启动同样得到相同哈希与字节完全相同的 replay。NativeAOT 与 CoreCLR 两个不同实现的 pack 都产生同一 `final_state_hash`/replay 字节。原始日志字节数不同只因墙钟时间戳/启动耗时字段不同，不参与扩展确定性。

去掉客户端日志时间戳后，只保留 `[CLIENT-PROBE]` 起至行尾的规范化文本：每次 203 行 = 1 `register` + 180 `credits` + 2 `pay` + 2 `settle` + 18 `object`；SHA-256 = `4f0ca265afcc5184f697b3b093f603ad23de01c5f51af44ac3f1d090f1cd7eab`。NativeAOT `mod`/`mod2` 与 CoreCLR `mod`/`mod2` 四份文本逐字节相同（包括全部 4 个稳定 handle 与逐帧余额），脚本在每次运行内逐行比较两份并比较哈希。对照四次均 0 行探针。

## 6. 真实 exe `--replay-verify` 矩阵（两种运行时分别实跑）

NativeAOT 通过 `OREO_NATIVE_EXTENSIONS=<隔离目录内 OreoPack.ClientProbe.dll 绝对路径>` 启用；CoreCLR 通过 `OREO_NATIVE_EXTENSIONS_MANIFEST=<隔离目录内 manifest.json 绝对路径>` 启用（无 `OREO_NATIVE_EXTENSIONS`，manifest 只声明 coreclr runtime）；禁用时不设任何扩展环境。两种运行时均清除继承的 `OREO_NATIVE_EXTENSIONS*`/`OREO_EXT_BACKEND`/`OREO_CORECLR_*`/`OREO_HOSTFXR`。CLI 的 stdout/stderr/退出码保存在 `work-*/cli/*.stdout.txt`、`*.stderr.txt` 与 `summary.json.replayVerify`。

| replay 来源 | 验证时 pack | NativeAOT exit | CoreCLR exit | 真实回执 / 错误 |
|---|---|---:|---:|---|
| 对照 `control` | 无 | 0 | 0 | `{"ticks":181,"checked_hashes":1,"final_tick":180,"final_state_hash":12569771752959507650,"terminal_score_snapshot":null}` |
| 对照 `control` | 匹配 pack | 1 | 1 | `Error: reconstructed replay startup hash differs: recorded 0x6d57addb5719ef75, reconstructed 0x6ad0ba6c31a17e6a` |
| 扩展 `mod` | 匹配 pack | 0 | 0 | `final_state_hash=16429511052389684584`（与 GUI 实跑逐位一致） |
| 扩展 `mod` | 无 | 1 | 1 | `Error: reconstructed replay startup hash differs: recorded 0x6ad0ba6c31a17e6a, reconstructed 0x6d57addb5719ef75` |
| 扩展 `mod2` | 匹配 pack | 0 | 0 | `final_state_hash=16429511052389684584`（第二次全新启动的 replay 也复现） |

即：stock replay 仅在 stock 下通过，启用扩展即因启动哈希不同被拒；扩展参与录制的 replay 仅在启用相同 pack 时通过并复现完全相同的最终哈希，无 pack 被拒；NativeAOT 与 CoreCLR 两种后端得到同一结果。`--replay-verify` 不初始化日志器，故该矩阵以回执/错误与退出码为证，`oreo_ext` 加载证据来自 §5 的 GUI 日志。

## 7. 脚本契约（`client-probe-e2e.ps1`）

- 自包含、`#requires -Version 5.1`，用 `ProcessStartInfo` 直接启动 `vera20k.exe -SPAWN`，只轮询自己启动的进程；超时才 `Stop-Process -Id <自己的 PID>`。规范运行全部自行退出，无 kill。仅写 `-WorkDir`（及 `-Build` 时的 dotnet 输出），不写安装目录/核心源码。
- 每次运行：生成真实地图 → 初始化 `control/control2/mod/mod2` → 仅在 `mod` 安装 pack 后把同一布局复制到 `mod2/Mods/...` → 清空显式扩展环境并仅以默认 `Mods` 自动发现启动四次隐藏真实 GUI 对局。
- 断言：对照两次与扩展两次均 exit 0、`result=quit`、`frames=180`、replay 末 tick=180、日志含真实 `GPU initialized:`/`CnCNet offline skirmish:`/`VERA20k shut down cleanly`；对照日志 0 条 `oreo_ext`/`oreo-pack`/`[CLIENT-PROBE]` 且两次哈希相同；扩展日志含 manifest 校验行和精确 `loaded oreo-pack:…` 行、无 `ERROR oreo_ext`、无 `[CLIENT-PROBE] error`、两次扩展哈希相同且不同于对照；完整验证 §5.2 的 180 帧 credits 账本、§5.3 的 4 个对象/计数器/计数节奏；两份规范化探针文本逐行相同且哈希相同；随后执行 §6 的 5 个 `--replay-verify` 案例并断言退出码与哈希/错误文本。
- 结果写入 `<WorkDir>/summary.json`（含逐帧账本、object 事件、replay 校验结果）；`artifacts/client-probe-r59/summary.json` 是两份运行摘要加客户端/脚本元数据的聚合，`ok=true`。任何断言失败打印 `RESULT: FAIL …` 并以 1 退出。

## 8. `build-and-test.ps1` 精确改动（本代理唯一改动的既有文件）

`git diff --numstat -- build-and-test.ps1`：`4 1 build-and-test.ps1`（4 行新增、1 行替换）。当时工作树的精确 diff：

```diff
@@ -53,7 +53,7 @@ foreach ($action in $apiSchema.actions) {
-foreach ($p in 'Pack.All', 'Pack.Damage', 'Pack.Projectile', 'Pack.ActionProbe', 'Pack.FrameOnly', 'Pack.Scripts', 'Pack.TechnoOnly', 'Pack.TypeBindingOnly', 'Pack.ChainA', 'Pack.ChainB', 'Pack.Round47', 'Pack.TypedMatrix', 'Pack.ScriptsCategories', 'Pack.E2EProbe', 'Pack.ObjectExt', 'Pack.TypedIni') {
+foreach ($p in 'Pack.All', 'Pack.Damage', 'Pack.Projectile', 'Pack.ActionProbe', 'Pack.FrameOnly', 'Pack.Scripts', 'Pack.TechnoOnly', 'Pack.TypeBindingOnly', 'Pack.ChainA', 'Pack.ChainB', 'Pack.Round47', 'Pack.TypedMatrix', 'Pack.ScriptsCategories', 'Pack.E2EProbe', 'Pack.ObjectExt', 'Pack.TypedIni', 'Pack.ClientProbe') {
@@ -252,6 +252,9 @@ if ($LASTEXITCODE -ne 0) { throw 'Pack.CoreClr.TypedIni build failed' }
 $packCoreClrE2EProbeProj = Join-Path $root 'extensions\samples\Pack.CoreClr.E2EProbe\Pack.CoreClr.E2EProbe.csproj'
 dotnet build $packCoreClrE2EProbeProj -c Release --nologo | Out-Host
 if ($LASTEXITCODE -ne 0) { throw 'Pack.CoreClr.E2EProbe build failed' }
+$packCoreClrClientProbeProj = Join-Path $root 'extensions\samples\Pack.CoreClr.ClientProbe\Pack.CoreClr.ClientProbe.csproj'
+dotnet build $packCoreClrClientProbeProj -c Release --nologo | Out-Host
+if ($LASTEXITCODE -ne 0) { throw 'Pack.CoreClr.ClientProbe build failed' }
 $hostProj = Join-Path $root 'extensions\samples\CoreClrHost\CoreClrHost.csproj'
```

即：NativeAOT publish 列表追加 `Pack.ClientProbe`；CoreCLR 样例构建列表追加 `Pack.CoreClr.ClientProbe` 的三行。未向 `test-engine.ps1`、Cargo、SDK 测试或其他列表加任何内容；没有执行完整脚本（其他代理会继续编辑该文件），仅以本代理实际执行的两条 dotnet 构建和 `client-probe-e2e.ps1 -Build` 作为构建路径验证。

## 9. 诚实边界

- **已证**：未改的真实 exe 在真实 180 帧离线遭遇战中，从托管回调读到并写入宿主权威 house credits；日志给出逐帧前后余额、同回调不覆盖、下一帧精确结算 +3/+5、净增 +8；自动对象扩展在真实 Techno 生命周期回调里显示 4 个稳定 handle 与每帧递增的持久计数；哈希改变、replay 可被同 exe 仅随匹配 pack 复现且跨 NativeAOT/CoreCLR/两次全新启动逐位一致。
- **没有做的观测**：没有用 CUA/截图读取 HUD 像素或人工操作；credit 数值来自扩展在真实模拟线程内通过 Host `Get(Money 82)` 读到的权威余额，而不是屏幕抓取或外部估算。没有审计 AI 花费的具体来源；它只是独立记录，不作为扩展效果。没有声明 180 帧以后或其它地图/速度下 credit 曲线保持相同。没有在本 pack 中加入 TypedExt/AuraRange 探针；本轮聚焦 credits 与自动对象状态，typed INI 已有 Round57 样例覆盖。
- **二进制/并发边界**：`vera20k.exe` 未重建，SHA 与 mtime 同 Round58 的真实资产构建；其实际加载并执行了两种新 pack。本代理未运行 cargo build/test/clean；未提交。工作树中 SDK/generator 等修改由其他代理并发进行；实测 pack 字节与哈希固定在上述构建时间。最终整合构建需重新 publish，脚本 `-Build` 可用于重跑。
- **无过度宣称**：`ProbeTechnoExt` 观察的是自动附加、计数状态与生命周期，不是对原有 gameplay 属性的改写；人类 credits 的 +8 是扩展驱动的真实状态变化且未破坏对局，所有八次真实启动（每运行时对照2+扩展2）均 `quit`/180帧/干净退出。

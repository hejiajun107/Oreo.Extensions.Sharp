# Round 75 release-coverage expansion（R72 release `vera20k.exe` 追加真机套件）

时间：2026-12-22 03:00:51 – 03:08:06（+08）。执行：subagent `e2e-f-r67`（lead 委派）。本轮只在已冻结的 R72 **release** exe 上补跑未覆盖的 real-client 套件；未 rebuild/publish/dotnet/cargo，未改源码/正式脚本/其它文档，未 commit。证据根：`artifacts/round75/release-extra/**`。所有客户端 hidden/muted `-SPAWN -NOAUDIO`、一次一个；无 CUA/全局输入；其它 agent 未启动客户端。

## 1. 被测对象与锁

- Root HEAD `90fdd02`（Oreo `d5ecb42`），起点/收尾 git tracked worktree 干净；本文件为唯一新增 doc。
- **release exe**：`I:\vera\Oreo\target\release\vera20k.exe`，**132,890,624 B**，mtime **2026-12-22T02:15:20.8609470+08:00**，SHA-256 **`413f9860b426dc46fe2c17a9e79bb3efc231f3a6d4981b1ec21962bf3de09402`**。与 R72 主验证相同，本轮未变；各 summary/games-evidence 均记录该 exe sha，UI edge `exeFrozenDuringRun=True exeSha256AtEnd=413f…9402`；**03:08:06 收尾重算 hash/bytes/mtime 未变**。
- 起点确认无 `vera20k`/powershell；全部套件顺序执行；收尾无任何 `vera20k`/powershell 残留，**real-client 启动锁 FREE**（可交 `lan-dual-r68`）。按 lead 指示未运行 LAN/twin positive 套件；未再跑 R72 已覆盖的 TypedINI/pixel/OS input/D6/save/directed Bullet。

## 2. 实际 exercised 的 release 前既有 canonical/test-only packs

均直接使用已发布文件，未重建/未改写；除 `UiOverlayStates` 为 R70 新 test-only samples 的既有 final publish 外，其余均为 R71 final canonical packs：

| 组件 | SHA-256 | 本轮用途 |
|---|---|---|
| NativeAOT `Pack.ObjectExt` | `70b5b86cc8afc562dd113af864adecd96435b0135d212b535ce6c9bbfe977080` | ext ObjectExt |
| NativeAOT `Pack.Round47` | `f7a0c1033380c619ad85c00e124c7011c84170e12ec2a615d3e8f0a914c581b6` | ext Round47 |
| NativeAOT `Pack.TypedIni` | `9745c93288df13ee423016abcaa9658da9662d6c888886e838d7293eb3202b15` | ext TypedIni |
| NativeAOT `Pack.ClientProbe` | `d19c471ca1e604255a42ec82676bf171ddff4a7a6f3cbba4a9bce84738844160` | ClientProbe NativeAOT |
| CoreCLR `Pack.CoreClr.ClientProbe` | `cc69c053842a638ba09bd138d161bfeaf45361cd604110829a5ecf23757340ed` | ClientProbe CoreCLR |
| NativeAOT `Pack.UiOverlay` | `c76466c16802f5ea07046c1f2cd39f518b10f4e8768359a7ce31d7bbc63d48d0` | UI trace NativeAOT |
| CoreCLR `Pack.CoreClr.UiOverlay` | `f60f02bb7c67ed5fff3a4dd3a9c79fc0c88a497ab40962f2b9b16fe0ba616d46` | UI trace CoreCLR |
| NativeAOT `Pack.UiOverlayStates`（R70 test-only states） | `0eb010deb688dd99a43202fb3193dc3f36f4f486345b2bc235d19b58d5fb6801`（1,400,832 B，mtime 01:00:33） | UI edge native 6 cases |
| CoreCLR `Pack.CoreClr.UiOverlayStates`（R70 test-only states） | `acc0ca27e399c2fa2cb63b343d3c35bdee7b732a4a208310e1070eccf943b12d`（20,480 B，mtime 01:00:36；runtimeconfig `a21fa808…d9d3bb`、deps `13e97c3d…acdda`） | UI edge CoreCLR cases |
| CoreCLR bridge `oreo_coreclr_bridge.dll` | `885f740a3d9f11c9b3c5bd5b55c477979fee0a0a1d19e10b64fcd81c4c8780c8` | 所有 CoreCLR 运行 |
| 保留 legacy `OreoPack.Round47.dll`（旧 R62 二进制，非 canonical `f7a0…`） | `923b4e82fde6226a78cce599ed1e35da4a53df10c83e8203cc79978b229335de`（1,364,480 B） | legacy×144 games/verify |

普通生成图均 123,620 B sha `66e4edc6ebaa5b37da13e661d2b917164625fac79863ddefaa5eb0f836732e0f`。

## 3. 结果总览

| 套件 / 证据 | 脚本 exit / 耗时 | 结论 |
|---|---|---|
| ext ObjectExt / Round47 / TypedIni | 各 0 / 20.8、20.6、20.8 s | **3/3 PASS**，final hash 各自期望值 |
| ClientProbe NativeAOT / CoreCLR | 各 0 / 35.8、36.3 s | **2/2 PASS**，control `12569771752959507650` / mod `16429511052389684584` |
| legacy×144 games + verify | 各 0 / 25.3 + 7.3 s | **PASS**：games ok=True failures=0 notes=0；verify ok=True cases=6 failures=0 |
| UI trace NativeAOT / CoreCLR | 各 0 / 50.7、51.0 s | **2/2 PASS**（trace-level；`realInputToggles=1 inputExercised=True pixelReadback=false`） |
| UI edge states | 0 / 111.8 s | **PASS 12/12**，failures=0；全部 final `8626496864704909952` |

全部有效 run exit0（legacy verify 中预期拒绝的 3 个 cross-check 子进程按脚本 assert 为 exit1/expectedExit=1，计入 PASS）；本轮无 suite FAIL、无 flake、无环境失败。

## 4. 逐套件实测

### 4.1 ext packs（3/3 PASS，exit0）

统一 `client-ext-e2e.ps1 -ExePath <release> -Pack … -WorkDir artifacts\round75\release-extra\ext-<pack>\work`；各 `work/summary.json` `ok=True`、`exeSha256=clientSha256=413f9860…9402`：

| 运行 | 实际 pack sha | control / mod final `final_state_hash` | 证据 |
|---|---|---|---|
| ext ObjectExt（20.8 s） | `70b5b86c…fe977080` | `10455157698139575519` / **`9685832805240356906`** | `PASS load+simulation effect`（auto-discovery manifest verified/runtime loaded/hash changed）；`PASS replay verification` 双向 stock/ext 接受拒绝；`RESULT: PASS real client extension E2E (pack=ObjectExt, ticks=180)` |
| ext Round47（20.6 s） | `f7a0c103…14c581b6` | `10455157698139575519` / **`4759329946972034892`** | 同上 PASS；`RESULT: PASS … (pack=Round47, ticks=180)` |
| ext TypedIni（20.8 s） | `9745c932…eb3202b15` | `10455157698139575519` / **`17543095816110461191`** | 同上 PASS；`RESULT: PASS … (pack=TypedIni, ticks=180)` |

日志 `release-extra/ext-*.log`；各 replay-verify 均复现 mod hash。

### 4.2 ClientProbe（2/2 PASS，exit0）

`client-probe-e2e.ps1 -ExePath <release> -Runtime NativeAOT|CoreCLR -WorkDir …\probe-<rt>\work`：

| 运行 | 实际 pack / bridge sha | 实际值 |
|---|---|---|
| NativeAOT（35.8 s） | `d19c471c…738844160` | control/control2 `12569771752959507650`；mod/mod2 `16429511052389684584`；`RESULT: PASS real client observable probe E2E (runtime=NativeAOT, ticks=180)` |
| CoreCLR（36.3 s） | `cc69c053…e757340ed` + bridge `885f740a…c8780c8` | control/control2 `12569771752959507650`；mod/mod2 `16429511052389684584`；`RESULT: PASS … (runtime=CoreCLR, ticks=180)` |

两者均 PASS：auto-discovery/runtime loaded/hash changed；probe transcript **203 行 sha `4f0ca265afcc5184f697b3b093f603ad23de01c5f51af44ac3f1d090f1cd7eab`** 两次 fresh 启动一致；credits human house start5000→final5008（frame1 +3→5003、frame60 +5→5008）；auto object ext `attached_handles=4 created=4 put=4 first_updates=4 milestones=5 removed=1 max_counter=180`；replay 仅带匹配 pack 通过。summary `ok=True`、exe sha release。

### 4.3 legacy×144 兼容回归（games + verify PASS；release）

- 按指示只复制并改 pin：`artifacts/round73/legacy-g/run-legacy-g.ps1`（sha `5baef228…dacc3d`）→ `artifacts/round75/legacy-release/run-legacy-release.ps1`（sha `c9d9c304…5eeecd`），唯一差异为 exe pin `09d11c8d…2a41d`（G debug）→ **`413f9860…9402`**（release）；其余零改动（`Compare-Object` 仅 1 行）。正本未改。运行：`-OutDir artifacts\round75\release-extra\legacy\evidence -ExePath <release> -Phase games`，再 `-Phase verify`。
- **games（exit0 25.3 s）**：`games-evidence.json` `ok=True failures=0 notes=0 exeSha256=413f…9402 packSha256=923b4e82…335de`；staged legacy pack 1,364,480 B `923b4e82…335de`（与 preserved pack 相同）、manifest sha `f106195b5784116330371a7c0424949ee4398af07207a0174018507c37d6650e`、map `66e4edc6…32e0f`。

| Run | pid / exit / result / frames | 日志/时长 | replay sha256（bytes） | lastTick / ending hash | extLines / audio |
|---|---|---|---|---|---|
| control（无 OREO_*） | 100480 / 0 / quit / 180 | 84,204 B；duration 3.892 s | `b3f74078734463b68584771cfd3814e276dfbad53413c2fb08286067f9fac3e6`（18,359 B） | 180 / **`10455157698139575519`** | **0** / audioAbsent=True |
| explicit（`OREO_NATIVE_EXTENSIONS_MANIFEST`） | 72740 / 0 / quit / 180 | 84,833 B；3.901 s | `02cba046962692c21e8b43eb2f085715a0862f87d915fac22e67e77f3ff64a72`（18,357 B） | 180 / **`4759329946972034892`** | **4** / audioAbsent=True |
| auto（仅 auto-discovery） | 100296 / 0 / quit / 180 | 84,781 B；3.904 s | `02cba046962692c21e8b43eb2f085715a0862f87d915fac22e67e77f3ff64a72`（18,357 B） | 180 / **`4759329946972034892`** | **4** / audioAbsent=True |

三者 `gpuInitialized=True skirmish=True cleanShutdown=True audioAbsent=True`；explicit/auto `manifestVerifiedLinePresent=True loadedLinePresent=True`，auto `autoDiscoveryLoaded=True`；`comparison.controlMatchesR62=True legacyModMatchesR62=True autoDiffersFromControl=True`。extLines=4 为 legacy 正常加载验证/loaded/preflight 及显式 `oreo_ext native extensions shutdown: 1 runtime(s) unloaded` 收尾行（与 R73 legacy-g 基线及 R66 起 teardown 口径一致；完整运行日志保留在 `legacy/evidence/logs`），control 0。explicit/auto 同一 legacy binary 产生相同 replay 内容哈希与终态；完整日志/轮转复制在 `legacy/evidence/logs`、`work`。
- **verify（exit0 7.3 s）**：`verify-evidence.json` `ok=True failures=0 notes=0 exeSha256=413f…9402 dllSha=923b4e82…335de`，**6/6 cases ok**：

| Case | exit / expected | 结果 |
|---|---|---|
| `control-noext` | 0/0 | pass hash `10455157698139575519` |
| `control-with-legacy-ext` | 1/1 | 预期拒绝：`startup hash differs: recorded 0x10d6eb7d247cd02c, reconstructed 0x645de2601ba2d801` |
| `legacy-explicit-with-legacy-ext` | 0/0 | pass hash `4759329946972034892` |
| `legacy-explicit-noext` | 1/1 | 预期拒绝：recorded `0x645de2601ba2d801`, reconstructed `0x10d6eb7d247cd02c` |
| `legacy-auto-with-legacy-ext` | 0/0 | pass hash `4759329946972034892` |
| `legacy-auto-noext` | 1/1 | 预期拒绝：recorded `0x645de2601ba2d801`, reconstructed `0x10d6eb7d247cd02c` |

`RESULT games: ok=True failures=0 notes=0`；`RESULT verify: ok=True cases=6 failures=0`。说明 release 仍兼容旧 R62 legacy R47 pack（显式与 auto-discovery 一致）；不替代 canonical R71 pack 证据。

### 4.4 UI overlay trace（NativeAOT / CoreCLR 均 PASS，trace-level）

`client-ui-e2e.ps1 -ExePath <release> -Runtime NativeAOT|CoreCLR -WorkDir artifacts\round75\release-extra\ui-trace-<rt>\work -Ticks 180`；exit0，NativeAOT 50.7 s / CoreCLR 51.0 s。两 `summary.json` `ok=True`、`exeSha256=413f…9402`；pack 分别 `c76466c1…d48d0`（1,397,248 B）、`f60f02bb…616d46`（20,480 B）。

- 两次运行各自 4 个真实 launch（control、control2、mod、mod2，均 `-SPAWN -NOAUDIO` 被 Win32_Process.CommandLine 观察，exit0 frames180）：control/control2 final **`14373497648463706353`**；mod/mod2 final **`1245166694513018886`**（重复启动一致、与 stock 不同仅由 native extension session identity）。
- 两者相同 PASS 断言：`PASS load+isolation`（auto-discovered manifest verified、runtime loaded、control/mod replay 归一化后字节相同）；`PASS C# component trace: 3 [UI-OVERLAY] lines, sha256=afec1a031af64beef044a681235b7302491b54e51779ba944d3692c9410e5dde`；`PASS Rust host trace: 3 oreo_ext_ui lines, sha256=c14377b56f753da6d5b2e2ebfe5dc77ac83f42206ca809ab1c6c8186c411fc93`；`PASS static overlay trace`（无 probe env→clicks=0、无 pointer/click/probe 或 toggle 行，host applied/drew static tree）；`PASS real input route`（documented synthetic probe driver hover@30 + click@60 (96,125) → `ui hover enter/press/click serial=3` → C# `Toggle->Toggled clicks=1` → host applied=1 re-apply 并 drawn，2 次 fresh 一致）；`PASS replay verification`（stock replay 仅 stock/被 pack 拒；mod replay 仅匹配 pack 通过并复现 final）。
- 末行各自：`RESULT: PASS real client UI overlay E2E (runtime=NativeAOT, ticks=180, evidence=trace-level, realInputToggles=1, inputExercised=True, pixelReadback=false)`；CoreCLR 同（runtime=CoreCLR）。**边界：这是 trace-level 的 C#→VUI mailbox→app ExtUiHost apply/paint 证据，不做 GPU readback/pixel 宣称；像素级 release 证据见 `release-e2e-r72-2026-12-22.md`。**

### 4.5 UI edge states on release（PASS 12/12 clean，exit0 111.8 s）

`client-ui-ui-edge-e2e.ps1 -ExePath <release> -WorkDir artifacts\round75\release-extra\ui-edge\work -EvidenceDir artifacts\round75\release-extra\ui-edge\evidence`。`ui-edge/evidence/summary.json`：`result=PASS ok=True failureCount=0 caseCount=12 cleanLaunchCount=12 failedCaseCount=0 exeSha256=413f…9402 exeSha256AtEnd=413f…9402 exeBytes=132890624 exeMtime=12/22/2026 02:15:20 exeFrozenDuringRun=True packSourcesFrozen=True started 03:05:59 finished 03:07:49`。`ui-edge.log`：`PASS replay verification: native baseline hash=8626496864704909952; CoreCLR baseline hash=8626496864704909952`；`RESULT: PASS ui-edge-r70 real OS window-message UI edge cases (exe sha256=413f…9402; clean cases=12/12; failures=0)`。

- 12/12 case 均 `ok=True exit=0 frames=180 finalStateHash=8626496864704909952`：`control-noinput-native`、`disabled-native`（disabled 不响应 press/click、无 ext focus 的真实 Enter 到 stock InGameChat、Escape 关闭、normal 仍 toggle）、`hidden-native`（hidden rect 无 hover/press/focus/click、normal 仍工作）、`nonleft-wheel-native`（right/middle/wheel 不产生 ext input/toggle、进程存活、left 仍 toggle）、`dblclick-native`（两快速 click 恰两 toggle；额外 WM_LBUTTONDBLCLK 无额外 input/crash；第三 click 工作）、`keyboard-native`（Tab/BackTab focus=3、真实 Enter 经 dispatch toggle、Escape 清 focus 无 pause、disabled/hidden 从未获焦）、`control-noinput-coreclr`、`coreclr-states-input`、`resolution-1280x720`、`resolution-1920x1080`、`resolution-1440x900`、`zoom200-1280x720`（显式分辨率/zoom 下 hidden client、C# screen、host frame 一致，同坐标命中对应按钮）。
- **normalized replay 分组/边界**：11 cases（native/CoreCLR baselines、disabled/hidden/dblclick/keyboard、3 分辨率、zoom200）同 `118f0f0f0788e217e42c8cd46d833d0969c815bf6b9c34969207e61566f1ebaf`；仅 `nonleft-wheel-native` 为 `f9feac59b47e2eed2534c47fee95c71b467ce2dc58eb31197983323b03f0d66e`。summary `replayContentComparison.allFinalStateHashesEqualNativeBaseline=True`，note：non-left/wheel 透传 stock，其 replay 在 tick11 记录 stock 空 `Select`，ending state hash 不变；`INFO replay difference is confined to nonleft-wheel-native pass-through stock input (empty Select at tick 11); final state hashes all equal baseline=True`。这是脚本已记录的 pass-through stock 输入 nuance，非失败。
- 实际 states packs 为 R70 新 test-only samples 的既有 publish：native `0eb010de…b6801`（1,400,832 B）、CoreCLR `acc0ca27…3b12d`（20,480 B），bridge `885f740a…8780c8`；`packSourcesFrozen=True` 且 after-run hashes 同。未用旧 UiOverlay packs，未改 R70 脚本/样本。

## 5. 口径与证据索引

- 本轮新增的全是 release R72 上通过的真机覆盖：ext canonical packs、ClientProbe 双 runtime、legacy R62 二进制显式/auto 兼容矩阵、UI trace 双 runtime、UI edge states 12/12。**不升级任何既有 PARTIAL/OPEN**：D21 OPEN（无 UI→logic→network 命令通道宣称）、D6 PARTIAL、save/load PARTIAL、真正随机图/AI Bullet 不保证；directed Bullet/save/pixel/D6 证据仍以 `release-e2e-r72-2026-12-22.md` 为准，本文件不重复计分。未运行 LAN（按 lead 由后续 agent 在锁释放后执行）。
- 复现脚本未改（sha 见 R72 文档；legacy 仅用 `artifacts/round75/legacy-release/run-legacy-release.ps1` 复制改 pin，正本 `round73/legacy-g/run-legacy-g.ps1` 未动）。证据：`artifacts/round75/release-extra/exit.txt`；`ext-*.log`+`ext-*/work/summary.json`；`probe-*.log`+`probe-*/work/summary.json`；`legacy-games-console.log`、`legacy-verify-console.log`、`legacy/exit.txt`、`legacy/evidence/{staging.json,games-evidence.json,verify-evidence.json,logs,work}`；`ui-trace-<rt>.log`+`ui-trace-<rt>/work/summary.json`；`ui-edge.log`+`ui-edge/work|evidence/summary.json`。`artifacts/round75/legacy-release/run-legacy-release.ps1` 为 gitignored 运行副本。
- 收尾 03:08:06：release `413f9860…9402` 132,890,624 B / mtime 02:15:20.8609470 未变；无 `vera20k`/powershell；本工作流只新增本文件与 ignored artifacts，等待 lead `git add`/提交。

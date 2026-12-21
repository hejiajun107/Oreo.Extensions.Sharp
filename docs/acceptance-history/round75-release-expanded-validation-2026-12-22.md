# Round 75（2026-12-22 03:00–03:15）：release R72 覆盖扩展 — ext/ClientProbe/legacy×144/UI trace/UI edge + muted LAN positive mismatch/Escape/control 全 PASS

承接 R72（release R72 `413f9860…9402` 仅六套件）与 QA 边界。本轮只运行已冻结 release R72 与既有 canonical/test-only packs；**未 rebuild/publish/dotnet/cargo、未改源码/正式脚本/packs/exe**；debug G `09d11c8d…` 未改。Oreo d5ecb42 clean；root committed before docs `90fdd02`。

## 1. Release R72 身份（未变）
`Oreo\target\release\vera20k.exe` 132,890,624B mtime 2026-12-22T02:15:20.8609470+08 sha **`413f9860b426dc46fe2c17a9e79bb3efc231f3a6d4981b1ec21962bf3de09402`**；全部运行按 hidden muted `-SPAWN -NOAUDIO`，audio markers fail-closed；real-client 顺序独占启动锁 FREE；收尾重算 hash 未变。证据 `artifacts/round75/{release-extra,release-lan}/**`；tracked `docs/acceptance-history/release-extra-r75-2026-12-22.md`、`release-lan-r75-2026-12-22.md`。

## 2. Release R72 追加套件（e2e-f-r67，03:00:51–03:08:06；全部 PASS）
| 套件 | exit / 耗时 | 实测 |
|---|---|---|
| ext ObjectExt/Round47/TypedIni | 各0 / 20.8、20.6、20.8s | 3/3 PASS；实际 packs 70b5b86c/f7a0c103/9745c932（final R71）；control 10455157698139575519；mod final **9685832805240356906 / 4759329946972034892 / 17543095816110461191**；auto-discovery/manifest/hash changed/replay-verify双向 PASS |
| ClientProbe NativeAOT/CoreCLR | 各0 / 35.8、36.3s | 2/2 PASS；Native d19c471c/CoreCLR cc69c053+bridge885f740a；control `12569771752959507650`/mod `16429511052389684584`；203行 transcript sha `4f0ca265…cd7eab` 两次相同；credits 5000→5008/auto handles4/removed1；replay-verify PASS |
| legacy×144 release | games0 25.3s / verify0 7.3s | PASS；副本 `artifacts/round75/legacy-release/run-legacy-release.ps1` sha `c9d9c304…5eeecd`（仅 pin G→release）；旧pre-R60 pack 923b4e82… staged；control pid100480 exit0 hash `10455157698139575519` replay `b3f74078…fac3e6` 18,359B extLines0；explicit pid72740/auto pid100296 exit0 hash `4759329946972034892` replay `02cba046…ff64a72` 18,357B extLines4（manifest verified/loaded/preflight/native shutdown；control0）；audioAbsent/gpu/skirmish/cleanShutdown true；verify **6/6**（control-noext pass；control-with-ext拒绝；explicit/auto-with pass预期 hash；explicit/auto-noext拒绝 startup hash差异）failures0 |
| UI trace NativeAOT/CoreCLR | 各0 / 50.7、51.0s | 2/2 PASS trace-level；native c76466c1/CoreCLR f60f02bb；control/control2 `14373497648463706353`，mod/mod2 **`1245166694513018886`**；C#3行 sha `afec1a03…0e5dde`、host3行 `c14377b5…11fc93` 两fresh一致；static clicks0；real posted hover/click (96,125)→serial3 Toggle→Toggled applied/drawn22；replay-verify PASS；pixelReadback=false 非像素证据 |
| UI edge states release | 0 / 111.8s | **PASS 12/12**，failures0；native states pack0eb010de/CoreCLR acc0ca27+bridge；summary ok=True clean12 exeShaAtEnd=release；全 exit0/frames180/final `8626496864704909952`；disabled/hidden/nonleft-wheel/dblclick/keyboard/核心行为同 F/G；normalized replay 仅 nonleft-wheel `f9feac59…0d66e`（stock empty Select at tick11）有别，其余11项 `118f0f0f…1ebaf`；allFinalStateHashesEqualNativeBaseline=True；replay-verify PASS |

全部有效 run exit0（legacy verify预期拒绝子进程按assert计PASS）；无suite FAIL/flake/环境失败。新 test-only UiOverlayStates 仍不在 canonical packs/矩阵，仅 release 测试使用既有发布物。

## 3. Release R72 muted twin LAN：positive native-state-only mismatch + Escape clean dismiss + stock control（lan-dual-r68，03:09–03:10）— PASS
- 同 R69/R70 test-only `OreoPack.FrameOnlyDiverge.dll` 39e899cf…；release exe R72；hidden muted `--mod SyncProbe -SPAWN -NOAUDIO -WIN`；direct loopback；fresh dirs ports57149/57150 (diverge)、57151/57152 (stock)；无 rebuild/publish。
- **diverge**（host env absent / guest `OREO_R69_DIVERGE=1`，请求300帧）：host PID69368 HWND0x2E50F2E、guest PID17184 HWND…；真实 frame260 mirrored ChecksumMismatch/modals；仅真实定向 `PostMessageW Escape`（WM_KEYDOWN/UP VK_ESCAPE）到各 hidden HWND；**两进程自然退出 OS exits 13/13、killedByHarness=[]**，launcher elapsed15.424s；spawn_result 双端 disconnected/exit_code13/direct/frames260/opponents_left=false；trace diverged_as_expected 261 rows：frame0 equal、frames1..260 differ、before/digests全261相等；host sha ea7dd525…1003、guest bcd74bff…6122；held tail/replay_tick261/Returned to shell/main-menu/native unload+entry clean shutdown；audio markers0。
- **stock control**（无pack，请求300帧）：host PID11000/guest91580 exits **0/0** wall17.564s；spawn quit/0/direct/frames310；trace equal；audio0；无 oreo_ext/extension lines；native shutdown0；clean。
- 结论：release R72（含 R67 fold/R71 teardown）在真实双进程 LAN 上同样检测 native-state-only 分歧并 clean Escape dismiss；stock 控制不误报。**范围仍 direct-loopback/FrameOnlyDiverge test-only；WOL relay-sequenced/observer/reconnect/clean LAN lobby return 未测；仅 Escape。**

## 4. Release R72 当前覆盖与边界
- 累计 release 实测：R72 主六项（TypedINI/pixel/OS input/D6 strict8/8/directed ForceFire Bullet108/save full9/9分类）+ R75 追加（ext3、ClientProbe NativeAOT+CoreCLR、legacy×144 games+verify6、UI trace NativeAOT+CoreCLR、UI edge12/12、muted LAN stock + diverge/Escape）。仍**未在 release 跑**：Structured pack、Pack.All/full fastloop matrix、save bit-exact（仍PARTIAL）、WOL/observer/reconnect、通信 multi-host、真实硬件输入、可见窗口/像素 disabled-look；release directed Bullet仍仅 authored-map ForceFire probe；无新性能benchmark（R72 wall faster为观察性，R74 benchmark仅 debug G/release R72 checksum active cost 12 cells）。
- 口径：D21 OPEN、D6 PARTIAL、save PARTIAL、D19 Hook2/3 OPEN、D1/D12 PARTIAL、app::68既有失败、D4 11 WAIVED不新增。QA R75 read-only audit requested (`artifacts/qa-r75/REPORT.md` pending)；R73/R74 QA已ACCEPT。

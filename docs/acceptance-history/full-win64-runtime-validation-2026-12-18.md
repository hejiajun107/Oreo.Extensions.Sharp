# Full-Win64 真实环境验证报告（D3/D4/D6）

- 执行者：env-agent（共享任务 `task-3`）
- 报告时间：2026-12-18 22:22 +08:00
- 目标安装：`I:\Oreo-CnCNet-V2-Fix2-Full-Win64\Oreo`（只读检查；本报告与证据仅写入被 ignore 的 `I:\vera\artifacts\full-win64-validation\`）
- **重要边界：本轮没有重新启动 GUI/游戏，也没有本轮截图。** 子 agent 的 `cua.getApp(OreoLauncher.exe)` 返回 `APP_APPROVAL_UNAVAILABLE`，root 侧重试返回 `APP_ACCESS_TIMED_OUT`；按 CUA 审批规则与 lead 指示停止，没有用 shell/脚本绕过。下面是**本轮可确证的校验/布局/只读代码结论**，加上**安装目录内已有的 2026-12-14 前次实跑日志证据**，两者严格区分。

## 1. 结论摘要

| 项目 | 本轮结论 | 证据 |
|---|---|---|
| 完整性 | **通过（1467/1469 一致）**；仅 `ClientSettings.ini`、`Game/VERA.INI` 两个可写运行配置与清单不一致，mtime 为前次运行时刻，属前次运行回写；所有 exe/mix/INI/字体/插件/ClientApp 核心文件一致 | `sha256-verify-all.csv`、`preexisting-files-hash.txt` |
| 本轮真实启动 | **未执行/受阻于 CUA 审批超时**（不是游戏启动失败，也不是崩溃）；未产生新窗口、新进程、新日志、截图 | `final-state-check.txt` |
| 历史真实启动（安装包自带日志） | **成功**：2026-12-14 同一整包在 `H:\vera\...` 实际启动 `OreoLauncher -> BlazorCncNet Client -> Game\Oreo.exe -SPAWN`，进入主菜单/加载真实地图并完成 2 人人对人联机对局，结果 `won`，4480 帧 / 89.779 秒 | `preexisting-20261214-logs/` 四份日志、`spawn_result.json`、replay |
| 离线/联机入口 | 包是 CnCNet 联机测试整包：启动器路径无更新镜像（0 mirrors），但客户端会连 CnCNet IRC 并拉隧道列表；配置文件无“纯离线模式”开关；直接运行 `Game\Oreo.exe` 的无网离线路径**未验证** | `connection.log:21-30,61,463-475`、`VERA.INI`、`联机测试说明.txt` |
| Mods/Plugins 布局 | `Game\Mods` 4 个传统数据模组，**均无 `extensions/manifest.json`**；`Oreo\Plugins` 4 个是 Blazor 客户端插件，不是 native extension；安装中无 `oreo_coreclr_bridge.dll` / `OreoPack*.dll` / `hostfxr.dll`（ClientApp 自带运行时除外） | 目录扫描、`client-20261214.log:1-14` |
| D6（只读代码） | **PARTIAL / 有实质缺口**：CoreCLR 自动布局选择、`runtime/` 识别、`Mods/` 自动发现、capability 门控已有实现；但**完整 app 惰性加载无显式启动/失败回退**，且发现一个**加载失败时 describe 返回 NULL、引擎/探针未判空直接解引用的高危回退缺陷**；另有 CoreCLR 多 pack 仅首 pack 校验 sha256、无 shutdown 调用、探针与引擎发现/失败语义不一致等 | 第 6 节，带文件行号 |
| 当前进程/残留 | 无 Oreo/OreoLauncher/BlazorCncnetClient 进程（前次快照与本轮结束均为 0）；未启动任何进程，无残留；安装目录 1757 文件元数据快照前后 **0 差异** | `final-state-check.txt` |

## 2. 本轮执行边界与 CUA 状态

- 已先读取 `computer-use` skill 全文；`cua.getCapabilities()`：Windows，`accessibility=true`、`screenRecording=true`、`systemInput=false`、`keyboard=['window']`、`sessionLocked=false`、`browser=false`。
- `cua.listApps()` 可见用户正在运行的 QQ/微信/Steam/Edge/GameViewer/DSH 等；与本任务无关，未操作。预存 `msedgewebview2.exe` 均属于 `GameViewer.exe`（PID 16776）的 user-data-dir，未触碰。
- 子 agent 调用 `cua.getApp('I:\\Oreo-CnCNet-V2-Fix2-Full-Win64\\Oreo\\OreoLauncher.exe')` → `APP_APPROVAL_UNAVAILABLE: Application approval is unavailable in delegated tasks...`。已立即停止 CUA 操作并告知 lead。
- Lead 反馈：root 尝试 `cua.getApp(OreoLauncher.exe)` 得到 `APP_ACCESS_TIMED_OUT`（审批超时，未授权），要求不得重试/绕过、不得用 shell/脚本启动 OreoLauncher/Oreo.exe。
- 因此本轮**没有执行任何启动命令**（含 `Start-Process`/直接执行），也没有任何本轮截图。桌面解锁状态正常，不能把本轮阻塞归因于“桌面锁”或“程序崩溃”；阻塞点是 **CUA 应用审批超时**。
- 全部操作仅为：`read`、只读 PowerShell（`Get-FileHash`/`Get-ChildItem`/读取进程与文件/复制日志到 artifacts）、CUA capabilities/listApps/getApp 尝试。复制日志只读取原文件，备份文件与原件 SHA256 全部一致。

## 3. 完整性检查

### 3.1 方法与汇总

- 清单：`I:\Oreo-CnCNet-V2-Fix2-Full-Win64\Oreo\SHA256SUMS.txt`（1469 条，`<sha256>  <相对路径>`；合计声明长度 1,314,889,443 bytes）。
- 逐条对安装目录实际文件做 `Get-FileHash -Algorithm SHA256`，结果写入 `sha256-verify-all.csv`（列：Rel/Status/Expected/Actual/Length/Mtime）。
- **解析 1469 / 存在 1469 / 匹配 1467 / 不一致 2 / 缺失 0**。
- 分组结果：`Game` 866（OK 865，MISMATCH 1=`Game/VERA.INI`）；`ClientApp` 406/406 OK；`Resources` 170/170 OK；`Plugins` 22/22 OK；`Diagnostics` 1/1 OK；`OreoLauncher.exe`、`launcher.ini`、`联机测试说明.txt` 各 1/1 OK；`ClientSettings.ini` MISMATCH。
- 子集：`Game/INI/*` 2/2 OK（`Missions.ini`、`VERA20KMaps.ini`）；`Game/Data/*` 9/9 OK（`expandmd97.mix`、`langmd.mix`、`language.mix`、`MAPSMD03.MIX`、`MULTIMD.MIX`、`ra2.csf`、`ra2.mix`、`ra2md.csf`、`ra2md.mix`）；`Game/languages/*` 36/36 OK（含 20 个 Noto 字体及 16 个语言 `.ini/.txt/.cameos`）。

### 3.2 关键文件（大小 / mtime / SHA-256 / 版本 / 结果）

| 相对路径 | 字节 | mtime（2026-12-14，+08:00） | SHA-256（实际=清单） | 结果 |
|---|---:|---|---|---|
| `OreoLauncher.exe` | 113,152 | 12:24:56 | `9eea75b53557423580fe69441cf0742e22ec44de74c747941a22697b7e53c549` | OK（FileVersion 0.0.0.0） |
| `Game/Oreo.exe` | 105,671,168 | 12:24:56 | `0c412d1539cbc5b64759eab24c0f7c7f826dfb7cc892bc79fcc307b2214bd151` | OK（FileVersion 0.4.7，Product VERA20k） |
| `Game/Data/ra2md.mix` | 204,527,696 | 12:24:50 | `69d886defad9114dd440a013b364c8c004e369b5221d1889957b49d00058559d` | OK |
| `Game/Data/ra2.mix` | 281,888,480 | 12:24:46 | `896a8b64f9f1bb8ad5e0bc64fc0b8ea8c84112494761ea1a43478d10c5ef9914` | OK |
| `ClientApp/BlazorCncnetClient.exe` | 270,336 | 12:24:38 | `f7fa45aef6c9671ddc60fc56f547ae2f4cec3865e48ff76dfe64aa80f6d523a7` | OK（ProductVersion `1.0.0+bb333302278902e7d3a643688d00878731725d70`） |
| `ClientApp/BlazorCncnetClient.dll` | 6,026,752 | 12:24:58 | 清单一致（`sha256-verify-all.csv`） | OK（ProductVersion `1.0.0+23cd149-oreo-v2fix2`） |
| `Game/config.toml` | 47 | 12:24:40 | `19aa3793ddb4d39ddc6d8bfac8727f9b93ca75bd604a39716efd918bedb9b6b1` | OK |
| `launcher.ini` | 45 | 12:24:56 | `764ac7054c8194b6b9f856b9a19c6306c5a5dca0ac2ecf28664607bd9f5e7c47` | OK |
| `Game/RA2MD.ini` | 109 | 22:12:40 | `ef9a04a9037a45e3a689abed7dbdc59503964d32602f574caa0165ffbca184e0` | OK（mtime 为前次运行回写时刻，内容仍与清单一致） |
| `Diagnostics/Review.cmd` | 1,415 | 12:24:58 | `720901857a270279dcc0381b0ddcf48dfc9eea46ef3f93880d261b5ea2db9754` | OK |
| `Game/dxcompiler.dll` | 22,274,872 | 12:24:54 | `0689e2fee0a1c9df8662a59680469f24e2a3ad7ce6bbbcc9284f7a83172bfc59` | OK（FileVersion 1.9.2609.5） |

### 3.3 两个 SHA-256 不一致项及原因

| 文件 | 大小/mtime | 清单期望 | 实际 | 证据性解释 |
|---|---|---|---|---|
| `ClientSettings.ini` | 466 / 2026-12-14 22:12:40 | `c03846b5847a7117cb2d23df3d6ea423ce1cb96420d510b7ee19fa69dbaee404` | `6aa0dafc5f012955d8ec08ee08339efdea9bb0ffa311da82d081b4a1c1c47488` | 客户端退出时回写设置；`connection.log` 22:12:40.935 `Writing settings INI.`、`22:12:40.945 SRM: QUIT`；`client-20261214.log` 22:12:40.968 `WebView manager disposal completed...`。文件内 `PrivacyPolicyAccepted=True`、`Handle=jun`、`AutomaticCnCNetLogin=False` 等为前次运行状态。 |
| `Game/VERA.INI` | 1,259 / 2026-12-14 22:11:10 | `5eb0c235b8f46f5a4045b850bd2e6cd82abcd134a582e783a399d062724fd5cb` | `833c0e2f324a470fc1ee6d50358cf12194940dbb11fc58e4835e8c848d4c3cea` | 游戏退出时回写；mtime 与 `ra2.log` 最后一行 `14:11:10Z VERA20k shut down cleanly`/replay 落盘时刻一致；历史日志显示运行时为 Vulkan、zh-CN。 |

- 结论：这两个文件是**可写用户配置**，不是二进制/核心资产损坏；1467 条其余清单项（含全部 exe、mix、csf、字体、动画、插件、ClientApp 文件）与清单逐字节一致。`RA2MD.ini` 也在 22:12:40 被回写但内容仍与清单哈希一致。
- 历史日志/replay/新增即时文件（`Game/logs/ra2.log`、`Game/spawn.ini`、`Game/spawn_result.json`、`Game/replays/*`、`ClientApp/logs/*`、`RuntimeTemp/*`）不在 `SHA256SUMS.txt` 内，属于前次运行产物。已只读备份到 `preexisting-20261214-logs/`，并记录原文件哈希。
- 我们到达时（22:15 前）安装目录 1757 文件、1,360,497,858 bytes；本轮结束复核 1757 文件、相对基线 `metadata_diff_count=0`，原日志/配置 SHA256 与备份相同。**本轮没有修改安装目录任何文件，也没有新增日志/缓存。**
- 初始 `git -C I:\vera status --short` 已显示 ` M DEVIATIONS.md`、` M README.md`（其他 agent 的改动，不是 env-agent 所为）；`final-state-check.txt` 采样时（22:22:27）同样只有这两项。之后并发工作的 d11-agent 又修改了 `extensions/src/Oreo.Extensions.Generators/OreoExtensionGenerator.cs`（非 env-agent 所为）。env-agent 只在 `artifacts/full-win64-validation/**` 写了报告/CSV/日志备份，未修改任何仓库源码/文档，未 git add/commit。

## 4. 配置、Mods/Plugins、离线/联机入口

### 4.1 运行配置

- `Game/config.toml`：`[paths] ra2_dir = "Data"`、`settings_dir = "."` —— 全部相对路径，依赖工作目录为 `Oreo\Game`；启动器 `launcher.ini` 明确 `GameDir=Game`、`GameExecutable=Oreo.exe`。
- `Game/RA2MD.ini`：`[Video] ScreenWidth=1280 ScreenHeight=720`；`[Intro] Play=no`；`[Options] GameSpeed=1 Difficulty=1`。
- `Game/VERA.INI`（前次运行回写）：`GraphicsAPI=Vulkan`、`Language=zh-CN`、`GameResolution=auto`、`SidebarColumns=2`、`SkipIntro=no`、`SoloSkirmish=no`、`LockCursor=yes`、`HighRefreshRateInBattle=yes`；`[Video] ScreenWidth=800 ScreenHeight=600`。其中 `SoloSkirmish=no` 只是单人选项状态，不是禁用离线/CI 开关。
- `ClientSettings.ini`（前次运行回写）：`Translation=zh-CN`、`PrivacyPolicyAccepted=True`、`Handle=jun`、`AutomaticCnCNetLogin=False`、`PersistentMode=False`、`SkipConnectDialog=True`、`Video.Windowed=False`、`Theme=ra`、`[Channels] OREO=True`；其余 YR/CNCR/... 为 False。
- `Game/oreo-render-preset.json`：wgsl filter `dappled-moonlight.wgsl`，water/cloud/snow 等渲染预设；`Game/RenderFilters` 7 个 `.wgsl`、`Game/RenderAssets` 预设与贴图均存在。
- `Game/logs/ra2.log`：日志目标为 `Game\logs\ra2.log`（安装时路径随根目录变化，历史路径为 `H:\vera\...`）。

### 4.2 Mods / Plugins 布局（区分两套“插件”）

- **原生引擎 Mods（数据模组）**：`Oreo\Game\Mods\` 下 4 个目录，均只有传统 `mod.ini` + INI/美术数据，**没有任何 `extensions/` 或 `manifest.json`**：
  - `AsterRing`：9 文件，`mod.ini` `Name=ASTER Ring, Version=3, [Extensions] Ares=yes`，`rulesmd.ini`/`artmd.ini`/PNG/GLB。
  - `GatewayUrban`：519 文件，`mod.ini` `Name=Gateway - St Louis, Version=1`，`urbanmd.ini` + DDS。
  - `MirageSlate`：20 文件，`mod.ini` `Name=Mirage Snow - Slate Pass, Version=1`，`snowmd.ini` + DDS。
  - `TrellisFortress`：6 文件，`mod.ini` `Name=TRELLIS Fortress, Version=1`，`artmd.ini` 等。
  - `README.txt` 说明放在这里的模组由游戏“选项 → 模组”选择启用；这是游戏内数据模组机制，不会命中 `ext_native::enabled_paths()` 的 `Mods/<Mod>/extensions/manifest.json` 扫描。
- **Blazor 客户端插件**：`Oreo\Plugins\` 共 22 文件，全部 SHA OK：`gateway-urban`（GatewayUrban.dll/plugin.ini）、`mirage-slate`（MirageSlate.dll/plugin.ini）、`vera20k-renderer`（Vera20k.Renderer.dll/renderer.css/settings.js/settings.zh-CN.ini/plugin.ini，`ApiVersion=1`、`ProfilePath=VERA.INI`）、`oreo-afterfall`（纯资源主题 theme.css/afterfall.js/assets/README/catalog-entry.json，无 dll）。它们由 `ClientApp\BlazorCncnetClient.exe` 加载，历史 `client-20261214.log:1-14`：`插件已加载：vera20k-renderer`、`mirage-slate`、`gateway-urban`，`纯资源插件已启用：oreo-afterfall`，`插件发现完成：4 启用 / 4 发现`。`ClientApp\PluginCenter\plugin-catalog.json` 仅列 `oreo-afterfall` 与示例 `hello-plugin`。
- **原生扩展层资产**：扫描整个 `Oreo\`（排除 `RuntimeTemp\`、`ClientApp\` 自带运行时）未找到 `oreo_coreclr_bridge.dll`、`OreoPack*.dll`、`manifest.json`、`manifest.coreclr.json`、`Pack.CoreClr.dll`、`runtimeconfig.json`、`hostfxr.dll`。`ClientApp\` 有 .NET 10 `coreclr.dll/hostfxr.dll/hostpolicy.dll` 是 Blazor 客户端自用，不是 ext_native 的 CoreCLR 扩展宿主。结论：即便换成带扩展加载器的 Oreo.exe，对这份安装按默认 `Mods/` 扫描也**不会发现任何原生扩展 pack**；需另行部署 `Mods/<Mod>/extensions/manifest.json` 与 pack/bridge（本轮未部署）。

### 4.3 离线/联机入口调查

- `联机测试说明.txt` 明确流程：解压到可写新目录 → 双击 `OreoLauncher.exe` → 进入在线游戏、各自不同昵称登录 CnCNet → 房主建房选 V2 隧道 → 其他玩家加入准备；未给出离线/单机流程。`OreoLauncher.exe` Unicode 字符串可见 `ClientApp`、`Game`、`BlazorCncnetClient.exe`、`RuntimeTemp`、`Oreo.exe`、`CNCNET_INSTALL_ROOT`、`CNCNET_GAME_DIR`、`infiniframe`、`Microsoft Edge WebView2` 等，是引导 Blazor 客户端的环境启动器；不直接含更新 URL 或扩展层符号。
- 更新：历史 `connection.log:21-30` `Updater: Initializing updater`、`Update mirror count: 0`、`Running from: Launcher.exe`、`There are no update mirrors!`，随后未发生更新下载/文件替换。**更新器本身不需要联网**。
- 联网：历史 `connection.log:61` `Succesfully connected to 188.240.145.60 on port 6667`；`connection.log` 21:59:44 `Fetching tunnel server info` / 21:59:47 `Successfully refreshed tunnel cache with 87 servers`；`Client\custom_map_cache_v5`、`tunnel_cache`（12,574 bytes）是前次在线缓存。故“进入在线游戏并建房/加入”依赖 CnCNet IRC 与隧道服务；本轮未断网测试客户端无网行为，但静态看它没有纯离线模式开关；无网络时最多停留在启动/本地界面或连接失败重试，不能走完整在线房间入口。
- **直接启动 `Game\Oreo.exe` 无参的离线主菜单/遭遇战**：源码/配置显示引擎支持本地主菜单与遭遇战界面（`Resources/MainMenu.ini` 等存在，`SoloSkirmish` 选项），但安装包没有提供离线启动脚本/说明，历史日志也仅证明 `BlazorCncnetClient` 以 `-SPAWN` 拉起后的直接联机对局路径。是否可完全无网游玩、是否需要先联网登录一次，**未验证**。历史最佳绕过证据：游戏进程本体在客户端与 CnCNet IRC 断线期间（22:10:20–22:10:25）仍继续推进，说明实际对局通信走隧道 relay、不依赖 IRC 长连接；但房间建立/准备阶段仍需 IRC。若未来要离线验证，建议在获授权的 GUI 会话中直接运行 `Game\Oreo.exe`（cwd=`Game`，不带 `-SPAWN`）观察主菜单/遭遇战，再决定是否注入旧 `spawn.ini` 做本地 hotseat/单机路径；不要将本轮结论外推为“离线可玩”。

## 5. 真实启动/对局证据（安装包内前次 2026-12-14 实跑；非本轮）

> 文件均为我们只读复制到 `artifacts/full-win64-validation/preexisting-20261214-logs/` 的原件，命名规则路径 `\`→`__`。日志内路径为打包/前次验证路径 `H:\vera\Oreo-CnCNet-V2-Fix2-Full-Win64\...`，早于当前 `I:\Oreo-...` 解压位置；当前 `Game/Oreo.exe` 的 SHA-256 与清单一致，且 exe 内 ASCII 命中历史日志的 `6d8ff312934e4a4a7444afe122f05d698a7bc08656dfb9ec72f397932e9a0b0f`（2 处）以及 `Multiplayer build:`、`VERA20k 0.4.7 starting`，可确认同一 Oreo.exe 构建。

### 5.1 时间线（本地日志 +08:00，ra2.log 为 UTC）

1. **2026-12-14 21:58:51** 客户端启动：`client-20261214.log:1` `WebView2 Runtime 检测到：158.0.4370.61`；`connection.log:21` 更新器启动、`:25` `Update mirror count: 0`、`:30` `There are no update mirrors!`；`:61` 21:59:23 连接 `188.240.145.60:6667`。`client-20261214.log` INF：4 个 Blazor 插件加载；环境检测通过：`游戏资源就绪：H:\vera\...\Oreo\Game\`、`环境就绪，自动进入主菜单`。
2. **22:07–22:09** 多次 `Oreo Fix2 result=checking`/`cancelled reason=probe`（取消原因测试），最终 `22:09:26.975 Oreo Fix2 result=checking tag=DED21769A98EABF7862A` → `connection.log:464 Writing spawn.ini` → `:470 22:09:29.690 Oreo Fix2 result=agreed tag=DED21769A98EABF7862A`。房间 `#cncnet-oreo-game8939317`，`O2PREP`/`START` 通知列出 `ppap` 与 `jun` 两名真人；游戏列表 `Oreo 游戏房`、地图 `(2) May Day`、模式 `Standard`。
3. **22:09:29.696–.732** `connection.log:472-475`：`Launch executable: H:\vera\Oreo-CnCNet-V2-Fix2-Full-Win64\Oreo\Game\Oreo.exe`；`Launch arguments: -SPAWN`；`GameProcessLogic: Process started.`；`Waiting for qres.dat or Oreo.exe to exit.`。
4. **14:09:29Z–14:09:37Z** `ra2.log`：
   - L1 `VERA20k 0.4.7 starting (windows/x86_64)`；L2 `Multiplayer build: 0.4.7:6d8ff312...`；L7 `Application resumed — creating window and GPU context`；L14 `Requested graphics API: Vulkan`；L15/16 `NVIDIA GeForce RTX 2060 (Vulkan, driver NVIDIA 560.94)`；L20 `GPU initialized: 2560x1440, format=Bgra8UnormSrgb`。
   - L43 `Retail archive search order (20 registered archives, first match wins)`；L65 selected INI roots `rulesmd.ini/artmd.ini/aimd.ini/...`；L103 `Loading MPModesMD.ini (964 bytes) from ra2md.mix -> localmd.mix`。
   - L130 `Direct spawn: source=1, humans=2, ai=0, port=51532, speed=2`；L152 `Map loaded: title=None, theater=SNOW, 70x83, 11537 cells, 102 entities`；L638 `Seeded 2 session skirmish MCV(s) for 2 active slot(s)`。
   - L695 `Transitioned to InGame after scenario installation`；L696 `External launch: match on screen at frame 0`。
5. **对局进行**：ra2.log L744-848 多次 `Window activated/deactivated`（实际窗口交互/焦点切换）；`external_launch` 记录 frame 900/1800/2700/3600；建筑放置、单位 atlas、sim host 统计等真实对局日志。期间 `connection.log:480` 22:10:20.413 `Disconnected from CnCNet after not receiving a packet for too long`（SocketException 10060 读超时），`:509` 22:10:25.958 重新连接 `192.223.27.109:6667`，`Oreo-Link.log` 隧道采样从打开到关闭持续正常，对局未中断。
6. **14:11:03Z–14:11:10Z** `ra2.log`：
   - L886 `Network connection destroyed: source=0, house=Some(0), reason=0, native_frame=4381, startup_pending=false`；L888 `External launch: every opposing participant has left the match`；L891 `Match end ready for local player 'jun': 你胜利了！`；L900 `Deterministic diagnostic log flushed: 4481 ticks -> replays\replay_tick4480_1797257470.json`；L902 `External launch result: {"result":"won","exit_code":10,"mode":"direct","match_id":null,"source_index":1,"frames":4480,"duration_seconds":89.779,"opponents_left":true,"reason":null,"network_quality":null}`；L903 `VERA20k shut down cleanly`。
   - `connection.log:634` 22:11:10.438 `GameProcessLogic: Process exited.`；`:788-792` 22:12:40 写设置并 `SRM: QUIT`；`client-20261214.log:2290` 22:12:40.968 `WebView manager disposal completed after the message pump stopped.`
7. **结果产物**：`Game/spawn_result.json`（221 bytes，mtime 22:11:10，`result=won, exit_code=10, mode=direct, frames=4480, duration_seconds=89.779, opponents_left=true`）；`Game/replays/replay_tick4480_1797257470.json`（975,807 bytes，完整 JSON header 可解析；`header.tick_hz=45`、seed=328601132、map_name=`spawnmap.ini`、rules_hash 等；`startup.game_extensions_on=true` 是 `rules.reads_ares_way()` 的 Ares/规则口径字段，不是 native extension 加载标志）；`replays/recent/replay_tick4480_1797257470/match.json.gz`（103,696 bytes）与 `spawnmap.ini`（145,384 bytes）。`Game/spawn.ini` 显示 `Name=jun`、`Scenario=spawnmap.ini`、`UIMapName=(2) May Day`、`MapID=Maps/Standard/xmp31s2`、`PlayerCount=2`、`SourceIndex=1`、`Host=False`、`Port=51532`、`ShortGame=True`、`Superweapons=True`、`Credits=10000`、`GameSpeed=2`、`FrameSendRate=7`、`FogOfWar=No`、`MapSHA1=fbb0af6632c562ee565900cd601ad4bf68a097c3`、`[Other1] Name=ppap SourceIndex=0`。
8. **Oreo-Link 中继**：`ClientApp/logs/Oreo-Link.log` 共 22 行：`2026-12-14T14:09:26Z open room=016346297779 seat=1 ...` → `14:11:10Z closed ... elapsed=103s gameTX=2387 relayTX=2387 relayRX=2395 gameRX=2395 dropped=0 localErrors=0 relayErrors=0 last=-`。`ClientApp/logs/connection.log:462-478,628-640` 显示两人 `ppap`/`jun` 同房同图；采样数据无丢包/错误。
9. **日志质量**：`ra2.log` 约 903 行：INFO 473、WARN 430、ERROR 0；WARN 主要是可选归档/音乐/精灵缺失（如 `movies03.mix`、`Music track not found: Drok/Bully/ScoreX`、部分 `SHP not found`、AIPersonalities/EndGameScreens 缺节等），不阻塞启动/对局。历史实际窗口标题/截图未保存于日志；本轮无法补拍。

### 5.2 本轮真实启动结论（必须区分）

- **本轮**：未启动，未获得新窗口/新截图/新进程；卡点是 **CUA `getApp` 审批超时**（子 agent 无审批能力 `APP_APPROVAL_UNAVAILABLE`；root `APP_ACCESS_TIMED_OUT`）。不是 exe 启动失败，不是游戏闪退，不是桌面锁定。
- **历史前次实跑**：`OreoLauncher -> BlazorCncNetClient -> Game\Oreo.exe -SPAWN` 全链路成功，完成 2 人真实联机对局（May Day/Standard），结果 won，退出码字段 10，4480 帧，89.779 秒，隧道零丢包，游戏日志 `VERA20k shut down cleanly`。该证据来自安装包内保留的日志/产物，**不是本轮重新运行所得**。
- 历史证据强度：足以证明 **D3 的“真实环境可启动并完成真实零售对局”部分在 2026-12-14 的该整包/该 Oreo.exe 构建上曾成功**；不足以作为本轮当前时点的新跑回归，也不覆盖 **存读档回归**（D3 后半）与 **D4 11 个基线失败**（需要 fork 构建/测试夹具）。

## 6. D6 只读代码检查

读取对象（分支 `feature-charptext` HEAD `f668592`，当时工作区 clean；env-agent 未构建/未修改）：
- `I:\vera\Oreo\src\sim\ext_native.rs`（195,464 bytes / 5,173 行，mtime 2026-12-18 21:34:43，SHA-256 `4502235703B5BCBD0A5AE3234A0368954879D449D6E301FFEB8EE5F82702BBB5`；读取期间未变）。
- `I:\vera\ext-native\src\bin\ext_probe.rs`（36,675 bytes / 1,203 行）与 `I:\vera\ext-native\src\lib.rs`（11,518 bytes / 373 行）。
- `I:\vera\extensions\samples\CoreClrHost\Program.cs`（25,534 bytes / 593 行）。
- `I:\vera\ext-coreclr-bridge\src\lib.rs`（27,495 bytes / 778 行）。

### 6.1 现有实现（已具备）

- **环境变量/自动发现优先级**（`ext_native.rs:1963-2005`、`2007-2037`）：
  1. `OREO_NATIVE_EXTENSIONS_MANIFEST` 显式清单：成功则用；失败只 log error 后继续向下回退。
  2. `OREO_NATIVE_EXTENSIONS` 原生库路径列表（`;` 分隔）：直接 `ManifestPlan::from_paths` 返回（空字符串也返回空 plan，跳过后续自动发现）。
  3. `OREO_NATIVE_EXTENSIONS_MODS_DIR`：扫描该目录；无有效 manifest 时 log 并继续向下回退。
  4. 默认扫描 cwd 下 `Mods`、`mods`（仅第一层子目录的 `extensions/manifest.json`），按路径排序合并；坏 manifest 仅记录错误并跳过。
- **惰性加载/自动拉起**（`ext_native.rs:2267-2300`、`2307-2309`、`2405-2557`）：所有 hook/API 入口经 `with_state` → 首次进入时 `load_state(plan)` → 逐个 `LoadedRuntime::load`（`dlopen/LoadLibraryW` 桥接库或 NativeAOT pack，`oreo_ext_*` 符号）→ `initialize(host)`。`frame_end`（`2562-2586`）是每帧 Hook 1 分发入口；引擎各 callsite 通过 `ext_native::*` 调用（如 `master_frame.rs:371/386/438`、`world_receiver.rs:1499`、`receiver_health.rs:164` 等）。
- **CoreCLR 布局自动选择**（`ext_native.rs:1917-1931,2097-2230,2236-2264,2424-2451`；`ext_probe.rs:448-499,1137-1165`）：从 manifest 所在目录探测 `runtime/host/fxr/<ver>/hostfxr.dll` 并取最高版本；未显式设置 `OREO_HOSTFXR`/`DOTNET_ROOT` 时自动设 `DOTNET_ROOT=<runtime>`、`OREO_HOSTFXR=<hostfxr>`（self-contained）；否则 framework-dependent。无论哪种均设置 `OREO_CORECLR_PACK=<packs或path用;连接>`、`OREO_CORECLR_RUNTIMECONFIG`。manifest 支持 `runtimes` 映射按 RID 选择、`kind`（`nativeaot-pack`/`nativeaot-component`/`coreclr`）、`path`、`packs`、`bridge`、`runtimeconfig`、`components`、`sha256`、`trust`、`schema`。
- **CoreCLR bridge 自动托管**（`ext-coreclr-bridge/src/lib.rs:354-577`）：首次任何 `oreo_ext_*` 导出调用经 `with_bridge` → `ensure_bridge` → `load_bridge`：读 `OREO_CORECLR_PACK`、`OREO_CORECLR_RUNTIMECONFIG`，`find_hostfxr`（`OREO_HOSTFXR` → `DOTNET_ROOT`/`C:\Program Files\dotnet`），加载 hostfxr，`hostfxr_initialize_for_runtime_config`、`hostfxr_get_runtime_delegate(5)`、`hostfxr_load_assembly_and_get_function_pointer` 逐个 pack 解析 `Oreo.Extensions.Generated.OreoRuntimeExports` 的 `OreoExtDescribe/Initialize/Shutdown/Dispatch/SaveState/LoadState` 以及可选 `OreoExtAcceptsSubject`；一个 CoreCLR 运行时内聚合多 pack，并合成 union capability descriptor（旧 pack caps=0 → ALL_HOOKS）。
- **Gating（静态核对）**：
  - `LoadedRuntime.capabilities` 读自 descriptor（`ext_native.rs:223-226,268`），`load_state` 聚合 mask，0 视作 `ALL_HOOK_BITS=0x00FF_FFFE`（`2544-2552`）；`hook_capability_mask/runtime_binds_hook/runtime_binds_any_hook/serial_object_hooks_active`（`2314-2342`）。引擎热路径用它决定是否走串行 object 遍历/是否需调用 projectiles 等（`techno_ai.rs:591,975`、`object_turn.rs:1906`）。`frame_end` 本身对全部已加载 runtime 发 Hook 1，具体组件绑定由生成的分发器过滤。
  - 运行时级 `oreo_ext_accepts_subject`：仅 Hook 6–11 且仅对已加载 runtime 调用 `accepts_subject(hook_id,type_hash)`，返回 false 则跳过该 runtime（`ext_native.rs:2797-2829`；type hash 由 `subject_type_name_hash` 对 entity/anim/projectile 类型名 FNV 计算 `2757-2795`）。bridge 对多 pack 取 union：任一 pack 接受即接受，旧版无该导出视为接受全部（`ext-coreclr-bridge/src/lib.rs:246-258,663-668`，单测 `740-777`）。
- **探针定位**：`ext_probe` 是独立 Rust CLI（`main` `ext_probe.rs:924-968`），必须带 `--manifest <path>` / `--mods-dir <dir>` 或裸 runtime DLL 列表；无参输出 usage 退出 2。`CoreClrHost/Program.cs` 是独立 .NET 控制台样例（`Main` `231-276`；无参 usage 退出 2），经反射调用生成的 `OreoManagedEntry`，先无条件跑 `RunUiPrototype()`（`241,552-592`），再做包/状态探针；`Main` 仅接受单个 `--manifest` 或裸 DLL 列表。它们**都不是产品启动器**，不自动拉起完整 Oreo app。

### 6.2 缺口与风险（供 D6 收口）

| 级别 | 发现 | 代码证据 | 影响/建议 |
|---|---|---|---|
| **高（错误回退缺陷）** | **CoreCLR bridge 加载失败时 `oreo_ext_describe()` 返回 NULL，原生加载器未判空即解引用**。`describe()` 对无 aggregate 且无 pack 返回 null；`oreo_ext_describe` 在 `with_bridge(..., fallback=null)` 且加载失败时返回 null；`LoadedRuntime::load` 随后 `let d = &*describe();` 无判空直接读取 `abi_major` 等 → 可能访问冲突崩溃，而不是“记录错误并回退为无扩展”。`ext-native::LoadedRuntime::load`（ext_probe 使用）同样 `runtime.descriptor()` 直接 `&*` 解引用（`lib.rs:248-290`），与 `ext-native` 自身有 null 指针校验（`ext-native/src/lib.rs:281-285`）但发生在解引用之后，保护不了 describe 返回 null。 | `ext-coreclr-bridge/src/lib.rs:145-152,580-590,629-632`；`Oreo/src/sim/ext_native.rs:230-246`；`ext-native/src/lib.rs:247-290` | 静态代码路径明确，本轮未运行复现。建议：原生加载器检查 `describe` 返回值/关键字段是否 null 并返回 Err；bridge 增加 `last_error`/错误查询导出或让 describe 返回稳定空 descriptor，不要返回 null。然后补“bridge 存在但 pack/runtimeconfig/hostfxr 缺失”负向探针，验证引擎日志报错且继续 stock 游戏而非崩溃。 |
| **高（完整性）** | CoreCLR runtime 的 `sha256` **只校验第一个 managed pack**；`bridge` DLL 本身和 `packs` 其余 pack 均不校验哈希。engine `hash_path = coreclr.packs.first()`；ext_probe 同。 | `ext_native.rs:2453-2470`；`ext_probe.rs:500-517,1105-1118` | 多 pack 或桥接 DLL 被替换时绕过 manifest 哈希。建议 manifest 为 bridge、每个 pack 分别给 hash（或至少 bridge+全部 packs），拒绝不一致；或明确文档只支持单 pack 并加以强制。 |
| **高（失败回退/可观测性）** | 完整 app 只有**惰性加载**，没有显式启动预检/状态接口/失败回退策略：首次 hook 才加载；manifest/sha/组件/初始化任一失败只在 ra2.log 打 error 并 continue/skip 该 runtime；全失败时静默以无扩展继续。`STATE`/`enabled_paths` 为 `OnceLock`，一次失败后不会重试或热重载；无 UI/返回码告知用户。 | `ext_native.rs:1963-2005,2267-2301,2405-2557`；docs `DEVIATIONS.md` D6 行亦承认“仍缺完整 app E2E/错误回退” | 需确定产品语义（fail-open 无扩展并提示 vs fail-closed）。至少增加显式 `initialize()`/状态汇总，写清楚供 UI/日志/测试断言；本轮 stock exe 无任何加载器符号，无法验证真实 app 行为。 |
| **中（生命周期）** | 引擎从未调用 `oreo_ext_shutdown`：`LoadedRuntime` 未保存 shutdown 符号，`frame_end` 注释明言“shutdown intentionally left to process teardown; NativeAOT runtimes are not unloaded... no unload path”。bridge 的 `shutdown` 也只转调 managed pack 的 `OreoExtShutdown`，不关闭 hostfxr/CoreCLR runtime（`close` 仅被 dead_code helper 引用）。 | `ext_native.rs:213-230,2582-2585`；`ext-coreclr-bridge/src/lib.rs:165-174,670-673`；`ext-native/src/lib.rs:322-324`（仅探针调用） | 没有可验证的退出清理/状态落盘保证；进程退出靠 OS 回收。建议若继续 CoreCLR 路线，增加显式 teardown 并从引擎退出路径调用；至少在文档/验收里把“no unload”列为已知边界。 |
| **中（发现语义不一致/文档漂移）** | 引擎默认 `Mods/mods` 自动发现与 `OREO_NATIVE_EXTENSIONS_MODS_DIR` 逻辑只存在于 `ext_native.rs`，且仅相对当前工作目录。`ext_probe` 仅显式 `--mods-dir`，不默认自动发现、不读取 `OREO_NATIVE_EXTENSIONS*`；`load_mods_dir` 遇到任一坏 manifest 用 `?` 直接整体失败，而引擎是记录错误后继续；`ext_probe` 的 `--manifest` 只读单个 manifest 内 `runtimes[].components` 优先，不合并多清单。`CoreClrHost/Program.cs` 的 `--manifest` 仅支持 `runtimes.coreclr.path` 单 pack：忽略 `packs`/`bridge`/`runtimeconfig`、不校验 schema/trust、不拒绝路径逃逸/绝对路径，也不支持自动发现。 | `ext_native.rs:1963-2037`；`ext_probe.rs:924-955,1029-1134,1179-1202`；`Program.cs:231-276,302-327` | 三处重复实现会漂移；当前探针通过不代表真实发现/回退路径覆盖。建议抽出共享发现模块或补对照负向测试（坏 manifest、无 env 默认 Mods、多 pack），文档列明各工具边界。 |
| **中（文档/语义）** | `ext_native.rs` 模块头注释（`1-16` 行）仍称“`OREO_NATIVE_EXTENSIONS` unset or empty 时全部 no-op、不加载库”，与现行代码不符：unset 时会自动扫描 `Mods/mods` 和 `MODS_DIR`；显式设为空串反而立即返回空 plan、**屏蔽**自动发现。另 `OREO_NATIVE_EXTENSIONS_MANIFEST` 解析失败、`OREO_NATIVE_EXTENSIONS_MODS_DIR` 无 manifest 都会 log 后继续向下回退到其他 env 或 cwd Mods。 | `ext_native.rs:3-8,1963-2005` | 更新头注释并在验收中固定优先级/空值行为；若非有意，空串应统一等同 unset 或明确文档。 |
| **低（路径/门控边界）** | `resolve_manifest_path` 只拒绝绝对路径与 `..` 组件，未 canonicalize/防 junction/symlink 逃逸；`subject_type_name_hash` 只对 hooks 6–11 生成类型哈希，`accepts_subject` 仅在 6–11 生效；其他 hook 的 runtime 级过滤不参与。`OREO_HOSTFXR`/`DOTNET_ROOT` 任一已设置即跳过 bundled runtime 注入（即便指向无效路径），由 bridge 侧再回退默认 dotnet。 | `ext_native.rs:2085-2095,2766-2829,2428-2440`；bridge `320-351` | 视威胁模型决定是否 canonicalize 并校验仍在 manifest 目录；补充 env 半设置/无效路径负向测试。 |
| **低（探针耦合）** | `CoreClrHost/Program.cs` 每次运行先跑 `RunUiPrototype()`（D1/D12 UI 原型），其输出/预览写入由 env 控制；与 D6 探针混在一个样例中，且 `Main` 只支持单 manifest/单 pack。 | `Program.cs:231-269,552-592` | 若要让 D6 验收独立可重复，建议拆分纯探针或加开关；当前不影响既有断言，但不是完整 host。 |

### 6.3 当前环境能验证 vs 受 stock exe 限制

**本轮/该安装可直接验证（无需扩展加载器）**
- 安装完整性、可写配置现状、日志/对局产物、目录布局、stock 二进制符号扫描。
- D6 只读源码审计与构建命令/设计针对性建议；历史日志证明 stock exe 的普通启动/渲染/对局路径可用。
- 既有 headless/探针测试可由 lead 在可构建环境运行（本轮遵守只读未运行构建；`artifacts/engine-full-test.log` 等为其他任务旧产物，本轮未重新跑）。

**受 stock `Game/Oreo.exe` 无扩展加载器限制**
- 对 stock `Oreo.exe`（SHA `0c412...bd151`）在 ASCII 与 UTF-16LE 中搜索：`OREO_NATIVE_EXTENSIONS`/`_MANIFEST`/`_MODS_DIR`、`OREO_EXT_BACKEND`、`OREO_CORECLR_PACK`、`OREO_HOSTFXR`、`oreo_ext_describe/initialize/dispatch/save_state/accepts_subject`、`OreoPack`、`Oreo.Extensions`、`CoreClrHost`、`ext_native`、`manifest.json`、`hostfxr` 全部 **0 命中**（`GetProcAddress` 7 处是通用导入/其他库名，不构成扩展符号；`LoadLibraryW` 0）。历史 `ra2.log` 中无任何 `oreo_ext`/`ext_native`/CoreCLR load 日志。
- 因而在该安装上**无法真实验证**：完整 app 自动发现 `Game/Mods/<Mod>/extensions/manifest.json`、自动拉起 CoreCLR bridge、gating 打开后的真实引擎性能/行为、hook 22/23 等扩展对真实对局的效果、UI Phase A bridge 在真实 Oreo 的接入。安装也没有任何 native extension manifest/pack/bridge 可供加载。
- D19 源码资产仍缺，I:\vera\Oreo fork 不能直接重编带扩展层的 Oreo.exe；D19 嵌入资产调查结论不变：Full-Win64 仅作 D3/D4 运行环境与外部参考，不替代 D19 编译源文件。

## 7. 对 D3/D4/D6/D1/D19 后续建议

1. **D3（真实零售对局/存档回归）**：把 2026-12-14 日志包作为“该 Full-Win64 包曾完成真实联网 2 人对局”的历史基线保留（本报告备份）；但不要把本轮记为已重跑。下一次在人工在场/可审批的桌面会话中执行：`OreoLauncher.exe` 正常联网（先记录 `ClientApp\logs\connection.log`、`ClientApp\logs\Oreo-Link.log`、`Game\logs\ra2.log`），或直接无参 `Game\Oreo.exe`（cwd=`Game`）验证离线主菜单/遭遇战；用 `Diagnostics\Review.cmd` 或归档四份日志+`spawn_result.json`+replay。若需完全离线，请先在有审批的会话里做断网启动试验，确认可直接进入本地遭遇战，再将其写成可重复脚本；不要基于本轮推断离线可行。存档回归需额外在游戏内存/读档并核对 replay/state hash，现有证据未覆盖。
2. **D4（11 个基线失败）**：Full-Win64 运行环境不解决 fork 的测试夹具/行为差异；需要 lead 在完整可构建 fork（D19 资产补齐后）运行 `test-engine.ps1 -Full` 并逐条归因 6 个 `.sav`、2 个 object_turn、1 个 door wire、2 个 gameplay 基线。本轮未运行任何测试，不改变 6484/11/605 旧基线口径。
3. **D6**：在宣布完整 app E2E 前，至少修/验证上述高优先级项：① `oreo_ext_describe` NULL 判空与错误回退负向探针（bridge 缺 pack/runtimeconfig/hostfxr、坏 sha、坏 trust、坏 manifest）；② CoreCLR bridge + 全部 packs 的哈希覆盖；③ 明确启动预检/状态聚合与失败策略；④ 明确 teardown/no-unload 语义。然后由 lead 构建带扩展层的 Oreo.exe（或先跑现有 fork 测试），在 `Game` cwd 下部署测试 `Mods/<Demo>/extensions/manifest.json`（可先 NativeAOT pack，再 CoreCLR self-contained），在独立工作副本/授权窗口验证真实 app 从 `Mods/` 自动发现、成功加载日志、Hook 真实帧行为与失败回退；不要改当前安装原始文件（可复制整个包到 scratch 副本做）。
4. **D1/D12**：本轮无 GUI/截图，不能提供真实 app UI 接入证据；stock exe 也无扩展层，Phase A headless 仍是可独立验证的上限。真实 `[VeraUI]`/GPU/输入接入需与 D19/扩展版 Oreo.exe 同批推进；建议 UI renderer 测试不要混进 D6 探针主流程或至少提供开关。
5. **D19**：继续等待上游完整资产，不做逆向提取/盲搜；本轮未新增资产来源。

## 8. 证据文件索引（均在 `I:\vera\artifacts\full-win64-validation\`）

- `REPORT.md`：本报告。
- `summary.json`：机器可读摘要（状态/计数/关键哈希/路径/行号）。
- `sha256-verify-all.csv`：1469 条逐文件 SHA-256 校验结果（Rel/Status/Expected/Actual/Length/Mtime）。
- `preexisting-files-hash.txt`：关键原始文件大小/mtime/SHA-256 备份记录。
- `baseline-files-before-our-run.csv`：本轮开始前安装目录 1757 文件元数据快照（用于证明未改动）。
- `final-state-check.txt`：结束时元数据 0 差异、原日志/备份哈希一致、游戏相关进程 0、CUA 状态与 git status。
- `preexisting-20261214-logs/`：前次实跑原件只读备份：
  - `Game__logs__ra2.log`（124,817 bytes，SHA-256 `3699366078c448b6c1c39ad66f211be2c51b925fcf3cb805aacde57aa77ae0ee`）
  - `ClientApp__logs__client-20261214.log`（300,208 bytes，`84ddf0d4761b5fe18e6ed3e9bd159eb710ef624f969628859d90eeaeaaf8e67f`）
  - `ClientApp__logs__connection.log`（77,513 bytes，`a9b8124a527083e2d25fb6b89670dfdefa2eeab598e37490af9f1d38f1a666cd`）
  - `ClientApp__logs__Oreo-Link.log`（3,468 bytes，`8bd1d8eee5008397ad11ae58f61af158f3c0ae87413de312dad0ae09b2705d48`）
  - `Game__spawn_result.json`（221 bytes，`565557a0af5fe56ec402200d1b29558d8b4fbcb7fc838c36f5fda489ead02c15`）
  - `Game__spawn.ini`、`Game__RA2MD.ini`、`Game__VERA.INI`、`ClientSettings.ini`、`launcher.ini`、`Game__config.toml`、`Game__oreo-render-preset.json`、`Diagnostics__Review.cmd`、`ClientApp__PluginCenter__plugin-catalog.json`、`Plugins__*/plugin.ini`、`Plugins__oreo-afterfall/catalog-entry.json` 等配置/插件副本。
- **没有本轮截图**：本轮未获 CUA 授权启动 GUI；不得将历史日志描述为附带截图。若后续需要截图，须在可审批环境重新启动并保存到本目录。

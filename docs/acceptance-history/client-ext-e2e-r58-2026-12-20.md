> **Round60 音频更正（2026-12-20）**：本报告初版脚本以 -SPAWN 启动真实 GUI，未带 -NOAUDIO，实际初始化了音频后端（QA qa-round59-r60 M1）。Round60 已将 client-ext-e2e.ps1 改为 -SPAWN -NOAUDIO 并在读取日志时断言无音频初始化标记；Round47 muted 重跑 PASS（artifacts/round60-client-ext-muted-check.log）。Round58 的加载/哈希/回放结论不变，但历史运行不能作为静音证据。

# Round 58 P0-2：真实客户端 `vera20k.exe` 内自动发现并执行 C# 扩展（真实 GUI 离线遭遇战 + replay-verify）

日期：2026-12-20（Asia/Shanghai）
执行：`client-ext-e2e-r58`（delegated by `lead`）
详细证据：`artifacts/client-ext-e2e-r58/REPORT.md`、`artifacts/client-ext-e2e-r58/work-script*/`、根目录 `client-ext-e2e.ps1`。
范围：**零源码修改、零提交、未运行 cargo build/clean、未修改安装目录、未使用 CUA/UI 自动化**。只新增根脚本、`artifacts/client-ext-e2e-r58/` 与本记录。

## 0. 结论

- **真实 GUI 对局内扩展加载/执行已实测通过**。未修改的真实客户端 `I:\vera\Oreo\target\debug\vera20k.exe`（142,676,480 B，mtime 11:52:54.913 +08:00，SHA-256 `8308126b56d910774b68d7f10c22b1c80d01b0d1ad39f454fb718a9f33b5869d`，与 Round 57 真实资产构建一致）通过文档化的 `-SPAWN` 启动 `spawn.ini` 离线遭遇战（1 人类 + 1 AI），完成 180 个模拟帧，写出真实客户端诊断 replay，并以 `result=quit, exit_code=0`、`VERA20k shut down cleanly` 自行退出。
- **完全不设 `OREO_NATIVE_EXTENSIONS*` 环境**，三份已有 NativeAOT C# pack 由默认 `Mods/<Mod>/extensions/manifest.json` 自动发现、SHA-256 校验、加载，并改变真实模拟的最终状态哈希；同一基线控制组（无扩展）四次启动哈希与 replay 字节完全一致。
- **真实客户端内建 `--replay-verify` 独立复验**：控制 replay 仅在不启用扩展时通过；三份扩展录制的 replay 各自仅在启用同名扩展时通过，并逐位复现 GUI 实跑的 `final_state_hash`；交叉启用/关闭均被拒绝（启动哈希不同）。
- **直接托管回调执行日志**（补充探针 `Pack.Damage` 的 `context.Log`）：真实客户端 `logs/ra2.log` 出现 `ShieldComponent registered`、`ShieldComponent created …`、`ShieldComponent logic update frame=1`、`ShieldComponent sees health=800`、`ui batch commands=5 first=Rect` 等托管回调输出，证明真实帧内实际执行了托管代码，而非只加载 DLL。

## 1. 真实客户端启动机制（为何能自动进入真实对局）

`Oreo/src/main.rs` → `app/frontend/launch.rs`：`-SPAWN` 是独占启动模式（不可与 `-WIN` 等其它启动模式同时使用；`-NOAUDIO` 是零售开关，会先被剥离，可与 `-SPAWN` 同时使用——Round60 更正），`App::new_spawn` 在创建窗口前读取 cwd 下 `spawn.ini`（文档 `Oreo/docs/zh-CN/spawn.md` 外部启动）。`PlayerCount=1, AIPlayers=1` 且无 `[Relay]` 被解析为离线 skirmish；`App::start_spawn_session` 自动进入对局并记录 `CnCNet offline skirmish: … players=2, seed=Some(2147483648)`。

本轮使用客户端已有的两个自动化测试开关（仅 `-SPAWN` 生效）：

- `VERA20K_SPAWN_HIDDEN_WINDOW=1`：隐藏自动窗口（不改变真实 GPU/引擎路径；隔离目录日志有 `GPU initialized: 2560x1440, format=Bgra8UnormSrgb`）。
- `VERA20K_SPAWN_LEAVE_AT_FRAME=180`：到达指定模拟帧后由游戏自身执行 Leave → 分数页 Continue → 落盘 replay/`spawn_result.json` → 正常退出；无需外部强杀或键鼠操作。

`sim/ext_native.rs` 是惰性加载：没有启动时预检，第一次模拟 hook 调用才 `with_state → enabled_paths → load_state → initialize → dispatch`。显式 `OREO_NATIVE_EXTENSIONS*` 全部清除时，按 cwd `Mods`/`mods` 的一级子目录读取 `extensions/manifest.json`，按路径排序。脚本把 pack 与带预期组件/SHA-256 的 manifest 放到隔离工作目录 `Mods/<Mod>/extensions/`。

## 2. 可复现脚本与 PS5.1 实跑

`I:\vera\client-ext-e2e.ps1`（21,717 B，已验证 SHA-256 `f8fe3860056fd02dbed6f8766041d31bf1a1806bd69fc80342225605366c31a2`）自包含，`#requires -Version 5.1`，用真实 **Windows PowerShell 5.1** 实跑通过（非仅 pwsh 7）：

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File I:\vera\client-ext-e2e.ps1 -WorkDir I:\vera\artifacts\client-ext-e2e-r58\work-script -Ticks 180 -Pack Round47
powershell.exe -NoProfile -ExecutionPolicy Bypass -File I:\vera\client-ext-e2e.ps1 -WorkDir I:\vera\artifacts\client-ext-e2e-r58\work-script-typedini -Ticks 180 -Pack TypedIni
powershell.exe -NoProfile -ExecutionPolicy Bypass -File I:\vera\client-ext-e2e.ps1 -WorkDir I:\vera\artifacts\client-ext-e2e-r58\work-script-objectext -Ticks 180 -Pack ObjectExt
```

参数：`WorkDir`/`Map`/`Ticks` 可选（另含可选 `Pack`、`Ra2Dir`、`ExePath`、`TimeoutSeconds`）。未给 `Map` 时脚本先用真实客户端 `--generate-map --sed … --output … --no-mod` 生成 123,620 B 地图（SHA-256 `66e4edc6ebaa5b37da13e661d2b917164625fac79863ddefaa5eb0f836732e0f`，回执 `VR1-0020E-00104-0G400-00000-20000-00000-MJ232-G`），并在控制/实验目录放置相同 `config.toml`（指向真实 `…\Oreo\Game\Data`）、`VERA.INI`、`spawn.ini`、`spawnmap.map`。脚本仅清理/写入所选 `WorkDir` 下的 `control`、`mod`、`mapgen`、`cli`、`runs`、生成地图与捕获文件；只轮询和（超时情况下）终止自己启动的 PID；在 `finally` 恢复调用方环境变量。`summary.json` 记录结构化结果。三份命令均 **exit 0**，打印 `RESULT: PASS real client extension E2E (pack=…, ticks=180)`。

控制台原始日志：`artifacts/client-ext-e2e-r58/script-ps51-round47-run2.log`、`script-ps51-typedini.log`、`script-ps51-objectext.log`。Round47 首轮 PS5.1 实跑与 run2 哈希完全一致（首轮工作目录随后被 run2 重写，未另存控制台日志）。

## 3. 真实帧结果（统一脚本启动配置）

| 组别 | 测试的 pack SHA-256 | `logs/ra2.log` 扩展加载证据 | exit / result / frames | replay `ending.state_hash`（十进制 / 十六进制） | replay SHA-256 |
|---|---|---|---:|---|---|
| 控制（无扩展） | — | `oreo_ext` / `loaded oreo-pack` / `native extension` 均 **0** 行 | 0 / `quit` / 180 | `10455157698139575519` / `0x91182e885c4cd4df` | `b3f74078734463b68584771cfd3814e276dfbad53413c2fb08286067f9fac3e6` |
| Round47 `demo.round47.random`, `demo.round47.scripts` | `52ea3fc37bd8f95c2274643b5708ea056040c57c46ca9412a446da2bff832d0e` | manifest sha256 verified；`loaded oreo-pack:OreoPack.Round47 0.1.0 (abi 1.0, backend 1, components demo.round47.random@1.0.0#1,demo.round47.scripts@1.0.0#1)` | 0 / `quit` / 180 | `4759329946972034892` / `0x420c895eea25974c` | `02cba046962692c21e8b43eb2f085715a0862f87d915fac22e67e77f3ff64a72` |
| TypedIni `demo.typed.ini.consumer` | `24fff2d82e64de37f41fad94d36174776532d47be9ac9311908fe9884001e3d1` | manifest sha256 verified；`loaded oreo-pack:OreoPack.TypedIni 0.1.0 (abi 1.0, backend 1, components demo.typed.ini.consumer@1.0.0#1)` | 0 / `quit` / 180 | `17543095816110461191` / `0xf37598b28be7d107` | `7c4f69210ae2374f491ddd6846e1ea8d4d67a486bffb22f9f0d465eae01de08a` |
| ObjectExt 自动宿主（零组件） | `234471cb7ca54721952ad0868865351c1dd58e54882a13538c67f2b29a2a49fb` | manifest sha256 verified；`loaded oreo-pack:OreoPack.ObjectExt 0.1.0 (abi 1.0, backend 1, components )` | 0 / `quit` / 180 | `9685832805240356906` / `0x866afd9e5e2d402a` | `02eb52cfafc72063134f588a1555934233622b580977693ca6ee6f017cf39f38` |

四次新启动的控制组（Round47 两轮 + TypedIni + ObjectExt 各一轮）全部得到同一控制哈希 `10455157698139575519` 与同一 replay SHA-256 `b3f74078734463b68584771cfd3814e276dfbad53413c2fb08286067f9fac3e6`；Round47 两次新启动均得到 `4759329946972034892`。三份扩展相对同一控制基线分别产生不同哈希（XOR 差 `0xd314a7d6b6694393`、`0x626db63ad7ab05d8`、`0x1772d316026194f5`）。离线对局只记录结束帧哈希（`checked_hashes=1`，replay 仍有 181 条 tick/181 ticks，末 tick=180），不是缺失检查。

日志均含真实 GPU 初始化、离线遭遇战启动、`Deterministic diagnostic log flushed: 181 ticks`、JSON `External launch result … "frames":180`、`VERA20k shut down cleanly`；三份扩展日志无 `ERROR oreo_ext`、无 panic。原始文件：`work-script*\control\logs\ra2.log`、`work-script*\mod\logs\ra2.log`、`work-script*\spawn_result.json`、`spawn_result.json`、`replays\replay_tick180_*.json`。

**二进制/构建边界**：本代理未重建任何东西。`vera20k.exe`（11:52:54）早于各 pack（12:11–13:07）；它仍成功加载并运行全部三份 ABI 1.0 pack。共享 publish 目录在并发工作期间被其他代理更新：TypedIni 的测试副本 `24fff2d8…` 保留在 `work-script-typedini\mod\Mods\TypedIni\extensions\OreoPack.TypedIni.dll`，其后 13:08:24 的 publish 已被覆盖（现哈希 `3eafa2f9…`），再次运行脚本会测试当前发布的新字节；ObjectExt 的 13:07:52 新构建 `234471cb…` 已由本脚本实跑；Round47 `52ea3fc3…` 与 Damage `9febd26d4015d339500ec6dff78fa2a6c05616081f97f8bda0dac043731c1630` 未变。

## 4. `--replay-verify` 交叉复验（真实 exe 的 headless CLI）

命令形式：`vera20k.exe --replay-verify <录制的 replay.json> --ra2-dir <真实 Data>`；通过 `OREO_NATIVE_EXTENSIONS=<隔离目录内 pack 绝对路径>` 启用扩展，不设即 stock。`--replay-verify` 不初始化日志器，因此该模式以回执/错误为证而非 `oreo_ext` 加载日志。

| replay 来源 | 验证时扩展 | exit | 回执 / 错误 |
|---|---|---:|---|
| 控制 | 无 | 0 | `ticks=181, checked_hashes=1, final_tick=180, final_state_hash=10455157698139575519` |
| 控制 | Round47 | 1 | `reconstructed replay startup hash differs: recorded 0x10d6eb7d247cd02c, reconstructed 0x645de2601ba2d801` |
| Round47 | Round47 | 0 | `final_state_hash=4759329946972034892`（与 GUI 实跑一致） |
| Round47 | 无 | 1 | `recorded 0x645de2601ba2d801, reconstructed 0x10d6eb7d247cd02c` |
| 控制 | TypedIni | 1 | `recorded 0x10d6eb7d247cd02c, reconstructed 0x60fa3459ca92f5b5` |
| TypedIni | TypedIni | 0 | `final_state_hash=17543095816110461191`（与 GUI 实跑一致） |
| TypedIni | 无 | 1 | `recorded 0x60fa3459ca92f5b5, reconstructed 0x10d6eb7d247cd02c` |
| 控制 | ObjectExt | 1 | `recorded 0x10d6eb7d247cd02c, reconstructed 0x939b6d9068311dd0` |
| ObjectExt | ObjectExt | 0 | `final_state_hash=9685832805240356906`（与 GUI 实跑一致） |
| ObjectExt | 无 | 1 | `recorded 0x939b6d9068311dd0, reconstructed 0x10d6eb7d247cd02c` |

这证明真实客户端录下的扩展参与帧可由同一真实可执行文件独立重放到同一最终哈希，且没有扩展时不能伪复现。stdout/stderr 在 `work-script*\cli\`。

## 5. 直接托管回调执行证据（补充，不计入脚本 PASS 组）

为看到真实帧内托管回调输出，另用已有 `Pack.Damage`（`demo.damage.shield`，NativeAOT，SHA-256 `9febd26d4015d339500ec6dff78fa2a6c05616081f97f8bda0dac043731c1630`）自动发现到 `work-damage-logprobe\mod\Mods\ShieldLogProbe\extensions`，`-SPAWN`、隐藏窗口、`VERA20K_SPAWN_LEAVE_AT_FRAME=30`。其托管组件在多处 hook 调用 `context.Log`。真实 `work-damage-logprobe\logs\ra2.log`（101,544 B，223 条相关标记）包含：

```text
[2026-12-20T05:03:00Z INFO  oreo_ext] loaded oreo-pack:OreoPack.Damage 0.1.0 (abi 1.0, backend 1, components demo.damage.shield@1.0.0#1)
[2026-12-20T05:03:00Z INFO  oreo_ext] ShieldComponent registered
[2026-12-20T05:03:00Z INFO  oreo_ext] ShieldComponent created subject=358 category=2 owner=140737488355330
[2026-12-20T05:03:02Z INFO  oreo_ext] ShieldComponent logic update frame=1
[2026-12-20T05:03:02Z INFO  oreo_ext] ShieldComponent sees health=800
...
[2026-12-20T05:03:02Z INFO  oreo_ext] ui batch commands=5 first=Rect
[2026-12-20T05:03:02Z INFO  oreo_ext] ShieldComponent logic update frame=30
...
[2026-12-20T05:03:04Z INFO  vera20k::app::external_launch] ... frames=30 ...  (result=lost, exit_code=11)
[2026-12-20T05:03:04Z INFO  vera20k::entry] VERA20k shut down cleanly
```

限定：该样例是广泛覆盖动作/伤害接口的压力探针，对局结果 `lost`（外部启动映射 exit 11），仍正常落盘 31 ticks 并干净退出；它不是正常玩法验收，也不在脚本 PASS 的三份 pack 中，只用于直接证明真实客户端帧回调进入了托管组件并回调 Host。Round47/TypedIni/ObjectExt 的样例只排队 `AddMoney`/更新状态，不调用 `context.Log`，因此其每次结算数值未从真实 GUI 日志直接读出（见 §6）。

## 6. 限制与诚实边界

- **核心已证**：真实 `vera20k.exe` GUI 离线对局 180 帧中，默认 Mods 自动发现→manifest 哈希校验→NativeAOT 运行时加载/initialize→运行时状态改变真实模拟哈希→确定性 replay 复验闭环；三种不同 pack 全部通过。直接 `context.Log` 证据确认真实帧内托管回调实际执行。
- **未直接量化**：客户端不在日志打印 credits 或托管 RNG 像素/余额；未用 CUA 读游戏内余额或截图，因此不宣称从本轮真实 GUI 直接读到 Round47 的逐帧 1..7 credits、TypedIni 的每次 TechnoUpdate payout 或 ObjectExt milestone 数值。它们的代码语义/精确账本由已有 focused tests/headless E2E 覆盖；本轮新增的是真实客户端运行时 E2E。
- 未以 `-WIN -NOAUDIO` 运行对局：`-SPAWN` 是独占模式参数；Round58 初版脚本误只传 `-SPAWN` 导致音频初始化（用户反馈后 Round60 已改 `-SPAWN -NOAUDIO` 并加无音频标记断言；muted Round47 重跑 PASS，`artifacts/round60-client-ext-muted-check.log`）。使用了文档化隐藏窗口测试开关，未观察实际屏幕像素/输入。
- 本轮无源码改动、无提交、无构建；共享目录中其他代理的并发编辑/产物覆盖不属于本任务。publish TypedIni 在测试副本之后被并发重编译，故报告同时记录实跑 pin 哈希与当前 publish 差异，避免把旧实跑误称新字节。

## 7. 结论用语（给 lead）

可以陈述：**“Round 58 P0-2 已证：现有真实 vera20k.exe（SHA 8308126…）通过 `-SPAWN` 实跑 180 帧离线遭遇战，零 OREO env 从 Mods manifest 自动加载并执行 Pack.Round47 / Pack.TypedIni / Pack.ObjectExt，三者均改变真实最终状态哈希并在同 exe `--replay-verify` 下仅随匹配扩展逐位复现；补充托管 Log 探针直接在真实客户端日志看到逐帧托管 hook 回调。可复现脚本 client-ext-e2e.ps1 经 Windows PowerShell 5.1 实跑 PASS。”**
不应陈述：真实 GUI 屏幕内余额/逐帧 credit 数值已被本代理直接读取，或本轮做了源码修改/重建 exe。


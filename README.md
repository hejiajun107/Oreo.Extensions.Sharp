# Oreo.Extensions.Sharp

Oreo C# 原生扩展层（SDK / Source Generator / samples / Rust loader & CoreCLR bridge / specs / acceptance ledger）。

## 仓库关系

- 本仓库：`Oreo.Extensions.Sharp`（扩展层、测试、规格、账本、脚本）。
- 引擎侧：Oreo fork `https://github.com/hejiajun107/Oreo`，工作分支 `feature-charptext`；上游为 `https://github.com/ppap11404/Oreo`。
- 当前工作区约定 Oreo checkout 位于本仓库根目录的 `Oreo/`（已 `.gitignore`，不是子模块；克隆后单独放置该 fork checkout 即可）。

## 目录

| 路径 | 内容 |
|---|---|
| `extensions/` | C# SDK、Source Generator、samples、NativeAOT / CoreCLR packs |
| `ext-native/` | Rust `oreo_ext_*` C ABI / loader / `ext_probe` |
| `ext-coreclr-bridge/` | Rust hostfxr → CoreCLR 托管 pack 的原生 bridge |
| `specs/` | 设计、评审、API schema、reentrancy/script/UI 规格 |
| `docs/acceptance-history/` | 历史验收与 D19 资产清单归档 |
| `DEVIATIONS.md` / `NIGHTLY-ACCEPTANCE.md` / `PROGRESS.md` | 偏差账本、当前验收状态、逐轮进展 |
| `build-and-test.ps1` / `test-engine.ps1` | 构建 + 探针 / 引擎回归（`-Full`） |
| `bench-scripts.ps1` / `bench-gating.ps1` / `bench-backends.ps1` / `package-selfcontained.ps1` | 基准与 self-contained 打包验证 |

## 本机构建与验证

```powershell
$env:Path = "$env:USERPROFILE\.cargo\bin;$env:Path"

# 8 个 NativeAOT pack、CoreCLR/Managed host、Rust bridge 单测与探针
.\build-and-test.ps1

# 引擎扩展测试 + 全量核心回归（宿主 Oreo 位于 .\Oreo）
.\test-engine.ps1 -Full

# 基准与打包验证
.\bench-scripts.ps1
.\bench-gating.ps1
.\package-selfcontained.ps1
```

`Oreo/` 需要检出 `feature-charptext` 分支；其本地 `.cargo/config.toml` 设置 `RUST_MIN_STACK=16777216` 供 snapshot/migration 测试使用。

## 基准结果

以下数据由仓库内 `bench-backends.ps1`、`bench-scripts.ps1`、`bench-gating.ps1` 在 Windows 10 x64（Intel i5-9600KF，6 核；.NET SDK 11.0.101 / release 使用 .NET 10.0.16 runtime；`rustc 1.100.1`）于 2026-12-18 测得，原始输出保存在本地 `artifacts/bench-*.txt`（已 `.gitignore`，不随仓库提交）。这些是开发机上的微基准：测量时未独占机器、未绑核、未锁频，后台负载会带来约 1 ms 级波动；每组仅取 min of N（见各节参数），没有置信区间或显著性检验。它们适合观察相对量级，不代表游戏帧率、真实对局、完整对象 Hook、真实 Mod 脚本或 20k 单位规模的性能，也不建议把单次毫秒值直接设为回归门槛。

### 1. 跨后端全局帧微基准（`bench-backends.ps1`）

场景为 16 个 Russian MTNK；每帧每对象 4 次 `Get`（Health/Owner/Cell/Type）、4 轮整数 checksum 和 1 次 1-frame `FirepowerMultiplier` modifier（+256，source=self，group=1）。C#/Rust-native 通过 Hook 4/1 记录并遍历 handle，Lua/TS/Rust wasm 首帧收集 handle 后稳态遍历；`no-extension` 无该 workload，默认不参与功能对比（仅 `-IncludeEmptyBaseline` 作空载参考）。

命令：`.\bench-backends.ps1 -Ticks 300 -Warmup 20 -Rounds 5`（release；每项取 min of 5）。下表为 2026-12-18 长跑记录（NativeAOT 17.47 ms 那次）；倍数以最快后端 NativeAOT 的 17.47 ms 为 1.00×：

| 功能后端 | min_ms / 300 tick | µs/tick | 相对最快 |
|---|---:|---:|---:|
| NativeAOT (C#) | 17.47 | 58.2 | 1.00× |
| Rust-native (cdylib) | 18.15 | 60.5 | 1.04× |
| CoreCLR (C# + release bridge) | 19.83 | 66.1 | 1.14× |
| TypeScript wasm | 38.80 | 129.3 | 2.22× |
| Rust wasm | 40.56 | 135.2 | 2.32× |
| Lua (Lua 5.4 wasm guest) | 80.63 | 268.8 | 4.62× |

构建口径上，bench-runner、NativeAOT/Rust-native pack、CoreCLR pack（`dotnet build -c Release`）和 CoreCLR bridge（`cargo build --release`）均为 release；Lua/TypeScript 两个 wasm 模块使用官方提供的版本，放在仓库外本地 `artifacts/bench-modules/`（已 ignore），脚本只校验存在、不重建它们（Rust wasm/native 为 release 构建）。CoreCLR 早期数据曾用 debug bridge，本表已用 release bridge 重测。这个 workload 只有 16 个对象、单个全局 `FrameEnd` 回调、300 tick，单轮总耗时约 17–81 ms，适合看相对量级；NativeAOT 与 Rust-native 多次测量差距在 ~1 ms 左右并出现过顺序互换（例如另一次 release 复跑为 NativeAOT 17.65 / Rust-native 17.22 ms），属于共享环境噪声，不能据此宣称 NativeAOT 稳定快于 Rust-native；CoreCLR 使用 release bridge 后约 19.8–19.9 ms（仍比 NativeAOT 慢约 13–15%），JIT/tiering、hostfxr 桥接、托管封装与 `Get`/modifier 调用均可能有贡献，尚未做隔离或微优化。

### 2. 脚本路径微基准（`bench-scripts.ps1`）

场景为真实 `Pack.Scripts`（ScriptsDemo：每辆 MTNK 自动挂 `CounterScript`，`FaultyScript` 首帧抛一次并被故障隔离；每 tick 走真实脚本 Attach/Update/ObserveType/ObserveOwner + 保存边界序列化），16→48 MTNK；命令 `.\bench-scripts.ps1`（release；30 tick；warmup 5；rounds 3；取 min）。`state_save_us` 为单次 `state_bytes()`（保存/哈希边界）的组件状态序列化耗时。

| units | min_ms / 30 tick | µs/tick | state_bytes | state_save_us |
|---:|---:|---:|---:|---:|
| 16 | 1.84 | 61.2 | 1059 | 14.33 |
| 48 | 4.09 | 136.5 | 2339 | 33.29 |

对象数 3× 时，tick 时间约 2.23×（61.2→136.5 µs/tick）、状态大小约 2.21×（1059→2339 B）、保存耗时约 2.32×（14.33→33.29 µs），当前路径在 48 对象内接近线性；这只是合成脚本 workload 的小规模结果，不覆盖真实 Mod 脚本复杂度、完整对局 `state_hash`、GC/分配压力或长时间运行。单轮毫秒级数值对系统负载敏感，Round 12–17 的绝对 µs 曾有波动；需要安静环境、更多轮次和统计处理才能作为性能门禁。

### 3. 并行门控验证（`bench-gating.ps1`）

命令 `.\bench-gating.ps1`（release test profile；48 MTNK × 12 tick；2 轮取 min），用于确认 D15 capability 门控：`frame-only` 保持并行路径，`techno-update` 关闭并行路径。

| 配置 | min_ms | loaded | serial_hooks | binds_techno_update | binds_frame_end |
|---|---:|---|---|---|---|
| none | 2.28 | false | false | false | false |
| frame-only | 1.24 | true | false | false | true |
| techno-update | 1.47 | true | true | true | false |

这组数字只回答门控开关是否按预期生效：单轮约 1–2 ms、只有 2 轮取 min，`none`/`frame-only`/`techno-update` 的毫秒差异不代表性能排序，也不与上面的两个 workload 比较，更不能当作发布性能或游戏 FPS。精确输出见本地 `artifacts/bench-gating.txt`。

### 复现

```powershell
.\bench-backends.ps1 -Ticks 300 -Warmup 20 -Rounds 5
.\bench-scripts.ps1
.\bench-gating.ps1
```

脚本会写入 `artifacts/bench-backends.txt`、`artifacts/bench-scripts.txt`、`artifacts/bench-gating.txt`。历史验收记录与 D19 资产清单归档在 `docs/acceptance-history/`；复现用 bench runner、模块、pack 与 runtime 构建产物均在本地生成，不入库。
## 当前状态

- 当前全量基线（WAIVED）：**6544 passed / 11 known baseline failed / 605 ignored = 7160 total**（Round60：core lib 6540 + ext_native_host_contract integration 4；相对 Round59 +20 = 新增 util::ext_ui 20 tests −4 搬出 +4 integration；另 client crate app::ext_ui 15 tests 单独通过）。
- 已落地：Projectile/生命周期 GameSnapshot 垂直切片、显式 `[OreoGlobal]`/`[OreoTypeBinding]` 类型范围契约（subject hook 缺 scope 报 OREO001）、D20 1C 延迟命令/真值读取契约、引擎类型哈希、runtime 级 `oreo_ext_accepts_subject` 跳过（NativeAOT + CoreCLR）、SuperWeapon generation + D9 snapshot layout 迁移、API schema 同步、self-contained 打包与基准刷新。
- 当前状态（Round 60，2026-12-20）：**UI Phase B1（ABI144B + C# guarded bridge + Rust VUI1/ExtUiHost 真实 Gui/HudPaint）+ 编译拆分第一切片 + 无头/真实客户端测试静音修复**。⓪**音频（用户要求）**：QA `qa-round59-r60` M1 发现 Round58/59 的 `client-ext-e2e.ps1`/`client-probe-e2e.ps1` 仅 `-SPAWN` 未带 `-NOAUDIO`，实际初始化音频（AudioIndex2285/SFX buffer）；Round60 两脚本改为 **`-SPAWN -NOAUDIO`** 并在读日志后 fail-closed 断言无 `AudioIndex: loaded`/`SFX output buffer:`/`Music track not found:`；muted NativeAOT+CoreCLR probe 均 PASS（`round60-client-probe-audio-check*.log`）、muted Round47 client-ext PASS（`round60-client-ext-muted-check.log`），文档 errata/`DESIGN.md` 更正。①**UI ABI/SDK**：HostApi 112→**144B** append-only，offset112 `UiSubmit`/120 `UiPollInput`/128 `UiReset`/136 `UiScreenInfo`；新 `OreoUiScreenInfo`16B（width@0/height@4/generation@8/flags@12 bit0 Active）；`HostCapabilityUiV1=1`；`abi_gen --check` PASS（85 IDs/42 structs/350 Rust asserts）；C# `UiHost.cs`：`ExtensionContext.Ui`→`ExtensionUi`（IsAvailable/Generation/IsReady/LastStatus、Try/GetScreenInfo、Try/UiSubmit、Try/PollUiInput、Try/UiReset、Pump(UiNode)），调用前 guard `_host!=null/StructSize>=144/ABI major==1/capability/4 slots nonnull`，legacy112B 安全失败/零 callback；harness **395/395**（含112B PAGE_NOACCESS canary、callback args/status、Pump 生命周期、真实 UiOverlayDemo）；52 C# projects build；样例 `UiOverlayDemo`+`Pack.UiOverlay`/`Pack.CoreClr.UiOverlay`+manifest（publish 1,391,104B）；build-and-test host size144/Pack.UiOverlay/CoreClr UiOverlay wiring；回归 UiHeadless116、qa-f1 94、qa-minor98、object305。②**Rust UI Phase B1（headless CPU 真实类型，非真实 GPU 画面）**：`util/ext_ui_wire.rs` 严格 VUI1 Submit decoder/Events codec（bounds/UTF8/trailing/no panic）；`util/ext_ui_mailbox.rs` 有界 owner mailbox（256 frames/4MiB/64KiB frame/256 events/64 poll、two-call、reset/quarantine/generation）；`sim/ext_native.rs` production：per-runtime 144B host table `_hosts`/opaque Ctx token/capabilities1、四 callbacks@112/120/128/136、null/len guards、owner 认领/隔离/reset；`app/ext_ui/{mod,host,tests}.rs` `ExtUiHost` 真实 `Gui` 节点 `Layer::Extensions`/`Origin::External(4)`，仅 Panel/Dialog/Text/Button，事务 validate、theme、真实 `HudPaint::build_from` solid+BitFont glyph runs、stock isolation、pointer/focus/Tab/Enter/Escape/picture_key/render_frame lifecycle；`gui` crate Layer::Extensions/roots/paint test；测试：client app `app::ext_ui::tests` **15/15**，core wire+mailbox **20/20**（并入 full lib），build-split integration **4/4**；**R61 剩余**：MatchState 持有、App::render_frame 调用、GPU buffer upload/draw pass、picture_key redraw gate、真实 pointer/keyboard callsites、teardown、真实 `-SPAWN -NOAUDIO` UiOverlay probe/trace；**尚未声称真实游戏窗口显示扩展 UI**。③**编译拆分第一切片**：`[[test]] ext_native_host_contract`（`tests/ext_native_host_contract.rs`，required-features test-support）+ `sim/ext_native_test_support.rs` 最小安全 facade；搬出 4 个 host-contract tests（47→43，integration4，总数47）；test-engine 接线；实测首构建 4m47/287.2s、仅改 integration test 增量 **7.33s/7.5s**、改 facade 1m24、锁争抢 5m08；exe23.2MB/PDB113.9MB vs monolithic193.4/701.5；monolithic post-split retry 曾被取消，最终 test-engine 已完整编译通过；`measure-build-times -Round 60`。④**QA Round59 只读**：M1音频已修；m1首次/final数据混用已 errata；N1–N3记录；核心功能验证 OK。**最终验证**：`build-and-test` → ALL BUILD AND PROBE CHECKS PASSED（`artifacts/round60-build-and-test.log`）；`test-engine -Full` → **ENGINE REGRESSION CHECKS PASSED**：integration 4 passed；core lib **6540 passed / 11 WAIVED failed / 605 ignored = 7156 total**；**合并 6544 passed / 11 failed / 605 ignored = 7160 total**（无新增失败；`artifacts/round60-test-engine.log`）；`abi_gen --check` PASS；muted NativeAOT/CoreCLR probe + muted Round47 ext PASS。报告 `docs/acceptance-history/round60-ui-phaseb1-build-split-audio-2026-12-20.md`、`ui-phaseb-abi-r60`、`ui-phaseb-r60`、`build-time-split-r60`、`artifacts/qa-round59-r60/REPORT.md`。
- Round 59 状态（保持）：**QA F1–F6 修复 + 真实客户端可观测 credits ledger/自动对象状态双后端 PASS + UI Phase B 设计 + 编译第二阶段评估**。①QA F1 Major（generated loader 外层 trailing-byte 回滚）已修：`OreoObjectPackSnapshot`+`Capture/RestoreSnapshot` 在 `_objectHost.ReadState` 前备份、异常/外层 trailing 失败恢复，真实生成 Pack.CoreClr.ObjectExt harness **20/20**（合法 OEXT+trailing 返回 InvalidArgument 且 live bytes 不变、519 截断 prefixes 拒、正常 round-trip 一致）；F2 enum 单 identifier 校验（41/41）、F3 `IniValue` 前 `StructSize>=112`/ABI major/callback guard（11/11，104B canary 不触碰）、F4 generator 拒绝 mutable setter/字段（OREO008）+ `OreoTypeExtensionRegistry.Clear()`/generated shutdown 清 cache（7/7）、m1 `AutoScriptHost.Sweep` 迁移 `ProbeSubjectExists`（15/15）、F5/nits 文档/注释修正；新 C# harness **94/94**，既有 R58 98/98、R57 305/305、TypedIniProbe 13/13；F6/引擎更高层 snapshot 拒绝回滚/AutoScriptHost 组件 trailer 回滚仍为边界。②真实客户端 `client-probe-e2e.ps1`（未改 `vera20k.exe`，180 frames、auto-discovery、RTX2060、clean shutdown）：新 `Pack.ClientProbe` NativeAOT 与 `Pack.CoreClr.ClientProbe` CoreCLR 双后端 PASS；真实 `logs/ra2.log` 权威 `House.Credits` ledger：human 5000→5003（frame2 settle +3）→5008（frame61 settle +5），180 帧一致，net **+8**；`[OreoObjectExtension] ProbeTechnoExt` 4 handles/created4/put4/first-updates4/milestones5/removed1、max counter180；双后端 final hash 均 `16429511052389684584`（control `12569771752959507650`，各4次一致），两次扩展 replay 仅匹配 pack 通过并复现 hash、control 仅 stock 通过；**203 行归一化 `[CLIENT-PROBE]` 日志双后端/重复运行完全一致**；最终 build-and-test 重发布后已重跑 NativeAOT+CoreCLR 均 PASS。未检查 HUD 像素/未发输入，不断言视觉；无 CUA。③**UI Phase B 设计**（`artifacts/ui-phaseb-r59/DESIGN.md`）：VUI1 wire 不变 + Rust `ExtUiHost` 应用 diffs 到真实 `vera20k_gui::Gui` 经 `HudPaint`→wgpu；新增 `Layer::Extensions`/`Origin::External(4)`；ABI append 4 callbacks（`UiSubmit`/`UiPollInput`/`UiReset`/`UiScreenInfo`，HostApi 112→**144B**）+ `OreoUiScreenInfo`16B/`HostCapabilityUiV1`；Phase B1 仅 Panel/Dialog/Text/Button、绝对像素、左键+有限键盘；估计 R60（ABI/decoder/ExtUiHost/headless）~0.8–1.0 轮 + R61（真实 render/input/`-SPAWN`）~0.8–1.2 轮。④编译第二阶段（build-opt2）如实结论：外部 ~89% 负载下基线 touch ext_native 测试后 `cargo test --lib --no-run` **13m35s/815.6s wall**、193.4MB exe+701.5MB PDB；试 `[profile.test.package.vera20k-core] debug=false` 18m55s 仍未完成、无可证收益→**已回退**（Cargo.toml 与 HEAD 同）；报告给出拆 `ext_native_host_contract` integration target 路线（需 test-engine 接线与 public test-support facade；首切片 0.5–1 天、全拆 1.5–3 天）；`measure-build-times.ps1 -Round 59` 已增强。验证：`build-and-test` → **ALL BUILD AND PROBE CHECKS PASSED**（`artifacts/round59-build-and-test.log`）；`test-engine -Full` → **ENGINE REGRESSION CHECKS PASSED**：**6524 passed / 11 WAIVED failed / 605 ignored = 7140 total**（`artifacts/round59-test-engine.log`）；最终真实客户端 probe NativeAOT/CoreCLR PASS（`artifacts/round59-client-probe-final-*.log`）；abi_gen --check PASS。报告 `docs/acceptance-history/round59-qa-f1-client-probe-ui-design-2026-12-20.md`、`qa-f1-fixes-r59`、`client-probe-r59`、`build-time-optimization-r59`。
- Round 58 状态（保持）：**编译时间优化 + 真实客户端内扩展 pack 实机 E2E PASS + QA m1/m2/m7 修复**。①P0-1：性能探针从 monolithic core `--lib` test 移出为独立 feature-gated release binary `ext-perf`（`Oreo/src/sim/ext_native_perf_probe.rs` + `Oreo/src/bin/ext-perf.rs` + `perf-probe` feature）；首次 release 构建 17m58→**10m20（−42.4%）**，探针源增量重建 16m37→**7m45（−53.3%，2.14×）**；`bench-anim-scripts.ps1` 改跑 exe，33-cell 矩阵 PS5.1 三跑全部非 timing 字段与 Round54 完全一致（挂载/state/credits/updates 精确相等；不声称性能提升）；新增 `measure-build-times.ps1`。测试数 −1（perf test）+2（extension_ini_tests 8→10）= 最终 **6524 passed / 11 WAIVED failed / 605 ignored = 7140 total**。②P0-2：真实 `vera20k.exe`（真实资产，142,676,480B）经 `-SPAWN` 启动真实离线 skirmish（180 frames、RTX2060 Vulkan、clean shutdown），无需任何 `OREO_NATIVE_EXTENSIONS*` 环境变量，从隔离 `Mods/<Mod>/extensions/manifest.json` **自动发现并真实加载三 pack**：Round47/TypedIni/ObjectExt，真实客户端日志 `loaded oreo-pack:...`，final hash 分别变为 `4759329946972034892`/`17543095816110461191`/`9685832805240356906`（control `10455157698139575519`，4 次一致）；`--replay-verify` 交叉验证 stock/extension hash 互拒、匹配才通过；Pack.Damage 补充日志直接证明托管 hook 回调在真实帧执行（`ShieldComponent logic update frame=1..30`；该 aggressive sample result=lost/exit11 但 clean shutdown）；`client-ext-e2e.ps1` PS5.1 三 pack 全 exit0 PASS；未读真实 GUI 每帧 credits 数字、未做 UI/输入自动化，ledger 仍由 headless/focused 覆盖。③P1：QA m1 SubjectExists 状态映射/清理策略（仅 1 alive；2/7 重试三次后保守清理；AutoScriptHost.Sweep 暂未改）、m7 Ext<T>/Techno.Ext<T> 类别+handle 校验、m2 case-variant INI last-stored-occurrence 生效（`$Inherits` 不同大小写限制已记录）；extension_ini_tests 10 passed、新 C# harness 98/98、Round57 harness 305/305；m3/m5/m6/m8 未动。④QA Round57 只读复评：F1 Major（M4 外层 trailing-byte/更高层拒绝仍会留已 commit 的 OEXT，下一轮优先修）；F2 enum comma combinations、F3 IniValue 前 host size/version guard、F4 cache immutability/生命周期、F5 204B 文案、F6 M2 same-seed 边界等 minor 已记录。验证：`build-and-test.ps1` → ALL BUILD AND PROBE CHECKS PASSED；`test-engine -Full` → **ENGINE REGRESSION CHECKS PASSED**：**6524 passed / 11 WAIVED failed / 605 ignored = 7140 total**（无新增失败）；Round57 e2e-headless/real-sw 证据保留。报告 `docs/acceptance-history/round58-build-opt-client-e2e-2026-12-20.md`、`build-time-optimization-r58-2026-12-20.md`、`client-ext-e2e-r58-2026-12-20.md`、`qa-minor-fixes-r58-2026-12-20.md`、`artifacts/qa-round57-r58/REPORT.md`。
- Round 57 状态（保持）：**真实资产恢复 + 真实客户端编译/启动 PASS；§17 强类型 INI 端到端；真实 SuperWeapon E2E；Round55 QA 修复**。①资产：QA 发现所谓缺失源资产其实全是 git tracked、在 HEAD 的真实 blob，仅被 sparse-checkout/skip-worktree 隐藏；已撤回 Round56 overlay，`materialize-assets.ps1` 从 HEAD 恢复真实文件（284 条选中资产 + 56 条编译期资产），无占位/外部副本/逆向。恢复后 **`cargo build --bin vera20k --offline` exit 0（28m06s）**，`vera20k.exe` 142,676,480B；CLI `--version/--probe/--check-language/--generate-map/--check-game-data` 实跑通过（retail 根须 `…\Game\Data`）；**真实 GUI `vera20k.exe -WIN -NOAUDIO` 启动 PASS**：Vulkan RTX 2060、2560×1440、真实字体/GAME.FNT/20 归档/rulesmd+artmd/561 objects/QGR IndexedNeoBloom WGSL/skirmish chrome、clean shutdown，无 guard/无客户端源码修改；loader 符号在 exe 中但尚未在真实客户端帧内实际加载扩展。②§17：Host API append `IniValue`（HostApi **112B**，offset104；>0 bytes/0 missing/-1/-2/-7）；`[OreoTypeExtension(Owner=Techno)]`+`[OreoIni(Key,Default,Min,Max)]`，int/uint/long/ulong/float/double/bool/string/enum、范围/默认/确定性错误 `OreoTypeExtensionException`、无反射 cache per type hash、`Techno.TypeExt<T>()`/`ExtensionContext.TypeExt<T>`；`TypedIniDemo`→`Pack.TypedIni`/`Pack.CoreClr.TypedIni`、`TypedIniProbe` 13/13；NativeAOT/CoreCLR 真实帧 baseline credits 34604、state_hash `557fb7065a8b560c`、replay hash `09c415d6e73a4361` 一致。③真实 SuperWeapon：`real-sw-e2e.ps1 -IncludeNatural` PASS：Natural fast-charge AI 自然建 NARADR 并发射 28×SpyPlane（Player+3，hash `4ced94675a47a516`，state 240B/`2a2cac6d34be0b0c`）；driven conyard Nuke/SpyPlane 25 launches（Player+9，state 326B；hash `021c2777784d408a`/`89697190b6df75c5`），NativeAOT==CoreCLR；controls 0。④QA 修复：M1 资产恢复撤 overlay；M3 移除 ART fold 进 simulation_config_hash（保持 stock hash/旧存档兼容，联机 raw digest 覆盖 ART；改测试）；M2/M4 `ObjectExtension.cs` 加 scenario/seed/frame 回退清理与 OEXT 原子 staging load/有界解析（C# 305 checks、NativeAOT/CoreCLR object tests pass，state 仍 538B `5514A5D3…12A95`）；残余：same-seed 极端边界、m1/m2/m3/m6/m7 等 minor 未全修。验证：`build-and-test` → ALL BUILD AND PROBE CHECKS PASSED；`test-engine -Full` → **6523 passed / 11 WAIVED failed / 605 ignored = 7139 total**（+3，无新增失败）；`e2e-headless` 与 `real-sw-e2e` 最终 ext-e2e 重建后均 PASS。报告 `docs/acceptance-history/round57-typed-ini-real-client-roundup-2026-12-20.md` 及各专题报告。
- **Round 56 更正（2026-12-20）**：`port-assets.ps1` 占位 overlay 已撤回/删除——独立 QA 发现 56 条“缺失资产”其实全部是 git tracked、存在于 `HEAD` 的真实 blob，只是被 sparse-checkout/skip-worktree 隐藏；overlay 曾错误覆盖 29 条真实资产。已从 HEAD 恢复真实文件（`src/render/fxaa.wgsl` 3531B、`NotoSans-VF.ttf` 2,049,096B、真实 PNG/updater key 等），改用 `materialize-assets.ps1` 从 HEAD 恢复真实资产，无占位/外部副本/逆向。真实客户端构建与启动验证见 Round 57。
- Round 55 状态（保持）：**§16 `OreoObjectExtension` 自动每对象扩展字段落地 + §17 引擎侧通用 extension INI metadata 通道**。§16（agent `object-ext-r55`）：新增 `ObjectCategory {Techno,Anim,Bullet}`、`[OreoObjectExtension(Owner=..., ResetOnConvert=...)]`、`OreoObjectExtension` 基类与 `ctx.Ext<T>(handle)` / `ctx.Techno(handle).Ext<T>()`；生成器自动生成基类/`[SaveField]` 序列化/OEXT trailer（在现有 OEX1 中，确定性 TypeId+handle 升序）/per-pack `OreoObjectPackHost`/自动 relay（Techno hooks 1,4,5,6,7,14,15；Anim 8,9,5,1；Bullet 10,11,19,5,1），零组件 pack 也可加载运行；`ObjectExtDemo` 三个仅扩展类（0 组件）→ `Pack.ObjectExt` NativeAOT + `Pack.CoreClr.ObjectExt`/manifest；Rust 测试 `object_extension_roundtrip`/`_coreclr` 验证真实帧计数/credits ledger/移除清理/重生/转换保留或 Reset/owner change/snapshot tick3+tick8 存读档重放/state_hash、NativeAOT 与 CoreCLR 538B state 字节完全一致（SHA256 `5514A5D3…12A95`）；新增诊断 OREO004/005/006。限制：真实帧只测 Techno；Anim/Bullet 代码已实现未测；`[SaveField]` 仅现有标量+OreoRandom（无集合/枚举/结构体）；Convert/OwnerChange 为 update 观测；回调异常不做 per-instance 隔离（返回 Internal，finally 仍清理）；无性能/多 pack 测试。§17 引擎侧（agent `ini-metadata-r55`，仅 `Oreo/src/rules/**`）：`RuleSet` 新 `extension_ini: BTreeMap` 保留已注册/已分配类型 section 的最终合并 raw INI 条目；API `extension_ini_value(category,type_name_hash,key)`/`has_extension_ini`/`extension_ini_entries`；categories 0 Techno、1 Anim(ART)、2 Projectile(canonical authored)、3 SuperWeapon；ASCII case-insensitive key；`type_name_hash` FNV-1a 统一；Art metadata 折入 `simulation_config_hash` 的初版实现已在 Round57 QA M3 中移除（ART 身份由 raw multiplayer digest 覆盖，保持 stock config hash/旧存档兼容）；8 个 `extension_ini_tests` 通过。**§17 用户面未实现**：Host API `IniValue`、ABI schema 追加、C# `[OreoTypeExtension]`/`[OreoIni]` 属性+generator 无反射解析/缓存/`Techno.TypeExt<T>()`/校验+错误报告留待下一轮。验证：`abi-gen --check` PASS；`build-and-test` → **ALL BUILD AND PROBE CHECKS PASSED**（`artifacts/object-extension-r55/build-and-test.log`，含 Pack.ObjectExt/CoreClr）；独立 `test-engine -Full` → **6520 passed / 11 WAIVED failed / 605 ignored = 7136 total**（`artifacts/round55-test-engine.log`，object_extension native/coreclr 均 ok，无新增失败）。报告：`docs/acceptance-history/object-extension-r55-2026-12-20.md`、`extension-ini-metadata-r55-2026-12-20.md`。

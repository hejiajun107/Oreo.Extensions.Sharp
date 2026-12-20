# Round 57 总览：真实资产恢复 / 真实客户端启动、§17 强类型 INI、真实 SuperWeapon E2E、Round55 QA 修复

日期：2026-12-20
本轮由 4 个并行 agent（typed-ini-r57、port-client-r57、real-sw-r57、objext-fix-r57）+ 独立 QA（qa-r55-r56）+ lead 完成。无 commit 由 agent 做，lead 统一提交。

## 1. 重大更正：资产并未缺失上游；真实资产已从 HEAD 恢复，真实客户端可编译、可启动

独立 QA（`artifacts/qa-r55-r56/REPORT.md` M1）发现 Round56 的 overlay 是错误的：
- D19 所谓“缺失的 48+ 条源资产”在本机是 **git tracked 文件，真实 blob 全部在 `HEAD` 中**，只是被 sparse-checkout(cone)/skip-worktree 从工作树隐藏（`git ls-files -v` 为 `S`；例如 `HEAD:src/render/fxaa.wgsl` 是真实 FXAA WGSL，`smaa/area.png` 真实 54,030B，`NotoSans-VF.ttf` 真实 2,049,096B，`live-buildings.png` 8,452,609B，`update-key.pub` 真实 45B blob）。
- Round56 overlay 曾把 29 条真实资产替换为占位/fallback，且因 skip-worktree 掩盖 `git status` 干净。**已撤回/删除 `port-assets.ps1` 与 `specs/port-asset-isolation.md`**，`port-assets.ps1 -Action Restore` 删除全部占位，并从 `HEAD` 恢复真实文件（56 条先恢复，随后 `materialize-assets.ps1` 再恢复 284 条选中根的真实 tracked 文件；全部 `H`，`git status` 仅显示实际代码改动）。
- 新增安全脚本 **`materialize-assets.ps1`**：只处理选中根的 `S` 路径，校验 `HEAD:<rel>` 真实 blob，工作树内容不同则拒绝覆盖（除非 `-Force`），分批清除 skip-worktree + `git checkout-index -f`，最后校验；**无占位、无外部副本、无逆向提取**。说明：`specs/asset-materialization.md`；`specs/d19-embedded-assets-investigation.md` 已加醒目更正注记。
- Round56 `client-check.log` 是占位结果，**不再作为证据**；Round57 用恢复后的真实资产重新验证：

### 真实资产客户端验证（agent port-client-r57，无任何 render/app 代码修改、无 port guards）
- **编译链接**：`cargo check --bin vera20k --offline` PASS（7m15s）；`cargo build --bin vera20k --offline` **exit 0，28m06s**，`Oreo\target\debug\vera20k.exe` **142,676,480 B（136.07 MiB）**，PE32+ x64；二进制真实资产证据：含真实 FXAA 文本 `"FXAA quality search, based on Timothy Lottes"`、`NotoSans-VF`、SMAA 等；`PORT-ISOLATION PLACEHOLDER` 与 `0.0.0-port-isolation` 出现 **0 次**。
- **CLI（真实 exe + `…\Oreo\Game\Data`，隔离工作目录）**：
  - `--version` / `--probe --version` → exit 0，version `0.4.7:34985561…b8c87f89`；
  - `--check-language vera20k.en.ini` → exit 0，1250/1250；de.ini → exit 1（1235/1250，预期不完整报告）；
  - `--probe`（config / 显式 `--ra2-dir`）→ exit 0，45,612B JSON，`rules_digest 55c92d6f…`，retail rulesmd/artmd/aimd `changed:false`；
  - `--generate-map` → exit 0，`.yrm` 123,620B（SHA-256 匹配报告）；`--check-game-data` → exit 0，`required.txt` 0B、optional 仅 movies03/music；
  - **retail 根必须是 `…\Oreo\Game\Data`（含 ra2md.mix）**；指到 `…\Game` 会报 `Asset not found: ra2md.mix`（与安装 config `ra2_dir="Data"` 一致）。
- **真实 GUI 启动 PASS（无需任何 guard）**：`vera20k.exe -WIN -NOAUDIO`，真实资产、`OREO_PORT_ISOLATION` 未设置；窗口标题 `VERA20K`、Responding；日志：
  - Vulkan **NVIDIA GeForce RTX 2060**、`GPU initialized: 2560x1440, Bgra8UnormSrgb`；
  - 20 个真实归档、CSF 5211 条目、GAME.FNT 34081 glyphs/BitFont 29,716 code points；
  - retail rulesmd 742,958B + artmd 加载，RuleSet 561 objects（65 inf/82 veh/12 air/402 bld）；
  - 真实 `QGR WGSL: loaded IndexedNeoBloom (built-in)` → `Initialization complete`；Skirmish shell chrome 1024×8192、218 pieces 构建 927ms；`Close requested` → **`VERA20k shut down cleanly`**；
  - 无 panic/wgpu validation/shader/asset/font 失败；4 条 ERROR 均为 Vulkan loader 的 stale OBS layer JSON；5 条 WARN 为可选 movies03.mix/无 ares.mix/3 个 rules 新 section。stderr 有 12 条 ICU4X segmentation 日志但不阻塞启动。
- **边界**：只做进程级启动/日志，不做 UI 自动化/截图/输入/对局/音频（`-NOAUDIO`）验收，因此不是 D1 Phase B 完整视觉/输入验收；但已推翻“缺资产导致无法编译/启动”，真实客户端可运行且加载真实字体/shader/PNG。
- **扩展 loader**：`vera20k.exe` 含 `OREO_NATIVE_EXTENSIONS`/manifest/mods-dir、`vera20k_core::sim::ext_native`、`NativeExtensions`、`oreo_ext` 符号/字符串；启动日志无 extension 提及，`Mods` 仅 README，**尚未在真实客户端帧内实际加载扩展 pack**（下一步真实客户端集成 E2E）。
- 证据：`artifacts/port-client-r57/REPORT.md`、`cargo-build-real.log`、`cli/`、`startup/baseline.ra2.final.log`；`docs/acceptance-history/port-client-r57-2026-12-20.md`。

## 2. §17 强类型 INI 类型扩展端到端（agent typed-ini-r57）

- **ABI/Host**：`specs/abi/native-abi.v1.json` append `IniValue(ctx,category:u32,type_hash:u64,key_ptr,key_len:u32,out_buf,out_cap:u32)->i32`；`OreoHostApi` **104→112B**，`IniValue` offset **104**；生成 C# `Raw/Abi.g.cs` + 三处 `abi_layout_generated.rs`（断言更新）；`specs/api` 同步。返回值：>0 所需 UTF-8 字节数、0 缺失、-1 非法参数、-2 rules 不可用、-7 over-depth/拒绝。Rust `host_ini_value` 在 WorldGuard/hook-thread 规则下读取 Round55 `RuleSet::extension_ini_value`；`ext-native`/bridge/fake hosts 初始化 `ini_value`。
- **SDK/生成器**：`[OreoTypeExtension(Owner = ObjectCategory.Techno)]`（Anim/Bullet/SuperWeapon 也可读，共用 reader 通道），`[OreoIni("Key", Default=..., Min=..., Max=...)]`；类型 int/uint/long/ulong/float/double/bool/string/单成员 enum；默认值、inclusive Min/Max、invariant 解析；失败 fail-closed `OreoTypeExtensionException`（key/raw/reason/message），失败不缓存；支持 `ExtensionContext.TypeExt<T>(category,typeHash)` 与 `Techno.TypeExt<T>()`；按 type hash 缓存不可变单例（同值不同类型 hash 不共享）；无反射/AOT 安全；无 `[OreoTypeExtension]` 的 pack 不生成 typed-INI 代码（`Pack.ObjectExt` 验证）。生成诊断 OREO007–010。
- **样例**：`TypedIniDemo`（9 字段 + consumer 按 typed 值付 marker credits）、`Pack.TypedIni` NativeAOT、`Pack.CoreClr.TypedIni` + `manifest.coreclr.typedini.json`、`TypedIniProbe`（13/13 通过，含缺失/默认/范围/枚举/错误/不缓存失败/恢复）。
- **验证**：`abi_gen --check` PASS；host callback 单测 1 passed；真实帧 NativeAOT/CoreCLR 测试各 1 passed：baseline `credits=34604`、`state_hash=557fb7065a8b560c`、`replay_state_hash=09c415d6e73a4361`、state_hex **58 字节最终扩展状态**（`baseline-native.txt` 文本文件本身 204 字节；勿将 204B 当作 state 大小），两后端一致；覆盖显式值/缺失默认、MTNK→HTNK conversion 取新类型配置、同值不同 hash 缓存、remove/respawn 共享缓存、4 种错误、save/load/replay。注意原测试误断言 replay 全引擎 state hash == 原始运行 hash（既有 GameSnapshot replay 语义不保证），已改为稳定 replay hash + 精确 credits/extension bytes/stable handle + 双后端基准一致。
- **限制**：真实帧样例/跨后端只覆盖 Techno；Anim/Bullet/SW reader 支持但无样例；无 nullable/集合/结构体/flags；空字符串与缺失都走 Default；缓存生命周期=已加载 runtime，无热重载/epoch 失效/未访问类型 eager 校验；不新增 typed field hash。
- 证据：`docs/acceptance-history/typed-ini-r57-2026-12-20.md`、`artifacts/typed-ini-r57/REPORT.md`。

## 3. 真实零售数据 SuperWeapon auto-host E2E（agent real-sw-r57）

`real-sw-e2e.ps1 -IncludeNatural` 在最终重建 ext-e2e 上实跑 **`REAL-DATA SUPERWEAPON E2E PASSED`**（2peaks.map, seed 0x5EED0001, opponents=3 Normal, Round47 pack）：

| 场景 | ticks | 真实发射 | Player delta | final_hash | ext_state_len / FNV | NativeAOT==CoreCLR |
|---|---:|---:|---:|---|---|---|
| 未修改 retail control | 1500 | 0 | 0 | `2afb82bfaabb0a04` | 197 / `88bad5e5f81bada5` | — |
| Scripts= only control | 1500 / 8000 | 0 | 0 | `0b6f1c565cbc4291` / `3b46c331bca6af1f` | 197 | — |
| **Natural：fast-charge，无 building grant** | 8000 | **28× SpyPlaneSpecial（Computer1）** | **+3** | `4ced94675a47a516` | **240** / `2a2cac6d34be0b0c` | yes |
| **Driven：conyard 授予 NukeSpecial** | 1500 | 25× NukeSpecial（C1 12/C3 12/C2 1） | **+9** | `021c2777784d408a` | **326** / `5ebfb197ba101792` | yes |
| **Driven：conyard 授予 SpyPlaneSpecial** | 1500 | 25× SpyPlaneSpecial（同上） | **+9** | `89697190b6df75c5` | **326** / `35e889fff6102b02` | yes |

- Natural 路径 overlay 仅给 12 个真实 SW types 加 `Scripts=Alpha,Beta` + `RechargeTime=0.1`/`IsPowered=false`；AI 自然建造真实 `NARADR`（stock `SuperWeapon=SpyPlaneSpecial`）并在约 tick 5030 首次发射、至 8000 共 28 次；未给任何建筑授予超武。
- Round54 8000 ticks 没看到的原因：stock 充能 `charge_duration=3600`，NARADR 约 tick 4836 开始充电、需到 tick 8436 才就绪；AI 未建 battle lab/超武建筑。Natural fast-charge 首次就绪约 tick 4926。
- auto-host 证据：每个 `(house,type)` 合成 handle 首次 launch 时挂载 Alpha(+1)/Beta(+2) 到 Houses[0]；+3 Player / +43 state bytes per handle（197→240 一个，→326 三个）；后续同一 handle 再 launch 不重复付费。
- 只读诊断：ext-e2e 输出 `sw_probe`（charge_start 重置）/`supers_*`/`structures_*`；不改引擎/SDK；`real-sw-e2e.ps1` 生成 4 个 test-only overlay（retail 提取）+ controls，断言 credits/hash/state/launch counts/backend parity。
- 证据：`docs/acceptance-history/real-sw-e2e-r57-2026-12-20.md`、`artifacts/real-sw-r57/REPORT.md`、`artifacts/round57-real-sw-e2e.log`、`artifacts/round57-e2e-headless.log`（默认 E2EProbe/Anim/Bullet 也全部 PASS）。

## 4. Round55 QA 修复（objext-fix-r57 + lead）

QA 报告：`artifacts/qa-r55-r56/REPORT.md`（1 Major M1 asset/2 Major M2/M3/M4 + 8 Minor + Nits）。

- **M1 已修**：真实资产从 HEAD 恢复，overlay 撤回（见 §1）。
- **M3 已修**（lead）：移除 Round55 初版将全部 category-1 raw ART entries 折入 `simulation_config_hash` 的逻辑；它会让所有 stock ART-bound ruleset config hash 改变、旧存档 `RulesMismatch`。现 ART metadata 不改 `simulation_config_hash`，联机身份由 raw multiplayer digest（含 ART 源文本）覆盖；stock 兼容性保持。`extension_ini_tests` 调整为断言 ART raw keys 不改 config hash、multiplayer digest 仍变化；`docs/acceptance-history/extension-ini-metadata-r55-2026-12-20.md` 已更正。记录残余：自定义 ART Anim 扩展键不改单机 save/replay config hash（pre-Round55 行为；联机仍校验）。
- **M2/M4 已修（inner payload 层；QA Round58 F1 指出的外层残余见下）**（objext-fix-r57，仅 `ObjectExtension.cs` + Rust tests；未改生成器/ABI）：
  - **M2**：`OreoObjectPackHost` 增加 scenario/timeline 跟踪：TryGetScenarioSeed 变化、Put/Created 时旧 live entry 已不存在（SubjectExists）、hook frame rollback、FrameEnd committed tick 回退/不前进来清空 stale stores；成功 ReadState 后恢复 pending 采用 lagging frames/first FrameEnd，恢复后再次 scenario reset 被重新采用；`Clear()` 重置时间线/seed；in-match limbo re-Put 保留实例/计数。测试扩展 `run_object_extension_contract`：match2 新 seed 碰撞 handle 1..3、match3 同 seed、snapshot 恢复、新 timeline 均无泄漏；NativeAOT/CoreCLR 两后端通过，state 仍 538B SHA256 `5514A5D3…12A95` 与 Round55 baseline 一致。
  - **M4**：`ReadState` 改为先完整解析到 staging（`ParseState`/`CommitState`）校验 header/type count/ids/重复/version-schema/entry count/handle 0/重复 handle/LastType-LastOwner 形状/data 长度/field 读后无 trailing/严格 UTF-8 有界字符串；任一失败保留 live entries 字节不变并 wrap 为 `InvalidDataException`→generated catch → VersionMismatch(7)；成功才 swap。C# 真实 SDK harness 305/305 checks（273 M4 atomicity/malformed + 32 M2 simulated-engine），NativeAOT/CoreCLR focused Rust tests 各 1 passed。
  - **QA Round58 `qa-round57-r58` F1（Major；Round59 `qa-f1-r59` 已修 generated 外层 trailing 路径，引擎更高层拒绝仍为边界）**：原 generated loader 只在 `_objectHost.ReadState` **commit 之后**才检查外层 `ms.Position != ms.Length`。Round59 起 `OreoObjectPackHost` 提供 `CaptureSnapshot`/`RestoreSnapshot`（含每个 store 的 entries、pending-sweep 计数与 `_awaitingRestoredTimeline`/timeline/epoch flags），生成的 `OreoExtLoadState` 在 `ReadState` 前捕获快照，外层 trailing-byte 检查失败或读取抛异常时原子恢复并返回原语义的 `OreoStatus.InvalidArgument`（枚举实际数值为 1；原 QA 报告括号中的 “(4)” 是数值笔误，修复返回的仍是 generator 原本的 `(int)OreoStatus.InvalidArgument`）。真实生成 CoreCLR ObjectExt runtime 的新 C# harness 证明“合法 OEXT + 1 末尾字节”返回 1 且 live OEXT bytes 前后 byte-identical、未错误 arm restore-pending；正常 load/replay、截断/坏 magic/字段尾部字节等仍保持。**未修边界**：`snapshot.rs` 在 OEXT 成功装入后因更高层 `require_player_resources`（MissingScenarioResources/MapMismatch）等拒绝整个快照时，generated loader 已返回成功，引擎侧仍没有跨 extension/资源校验的事务回滚；需引擎 `deserialize_admitted` 调整顺序或事务。F2–F6 Minor 与 m1 的 Round59 修复/残余见 `docs/acceptance-history/qa-f1-fixes-r59-2026-12-20.md`。
  - 残余（如实）：M2 同 seed 新 match 且首个 Put 只与仍全部存活的旧 entries 碰撞的极端情形要等首个 FrameEnd 才能区分，第1 tick 可能先跑；彻底 epoch 需引擎/generator 提供 epoch id（F6 边界未变）。M4 外层 pack stream 在 generated trailing-envelope 检查路径已由 Round59 snapshot 回滚覆盖；合法 OEXT 被引擎更高层恢复校验拒绝时的回滚仍需引擎事务（见上）。`TrySubjectExists` positive error statuses（m1）中 `OreoAutoScriptHost.Sweep` 已迁移到 `ProbeSubjectExists` 策略（Round59）。
- 新增文档：`docs/acceptance-history/objext-fixes-r57-2026-12-20.md`、`artifacts/objext-fix-r57/REPORT.md`。

## 5. 最终验证与提交

- `abi_gen --check` PASS（HostApi 112B / IniValue offset104 / 生成断言）。
- `build-and-test.ps1`（含 Pack.TypedIni/CoreClr、TypedIniProbe 13/13、ObjectExt packs、既有全部 packs/bridge/ext-native/UI）→ **`ALL BUILD AND PROBE CHECKS PASSED`**（`artifacts/round57-build-and-test.log`）。
- `test-engine.ps1 -Full` → **`ENGINE REGRESSION CHECKS PASSED`**：**6523 passed / 11 WAIVED known baseline failed / 605 ignored = 7139 total**（比 Round55 6520 +3 = typed-ini host 单测 + NativeAOT + CoreCLR 真实帧测试；Pack.All 48 passed；`artifacts/round57-test-engine.log`；11 known baseline 无新增）。
- `real-sw-e2e.ps1 -IncludeNatural`（最终重建 ext-e2e，7m25s）→ **`REAL-DATA SUPERWEAPON E2E PASSED`**（`artifacts/round57-real-sw-e2e.log`）。
- `e2e-headless.ps1`（最终 ext-e2e）→ **`HEADLESS REAL-DATA E2E PASSED`**：E2EProbe + Anim + Bullet 全部保持（`artifacts/round57-e2e-headless.log`）。
- 真实资产客户端：`cargo check --bin vera20k` PASS（7m15s）、`cargo build --bin vera20k` exit0（28m06s）、CLI probes、真实 GUI 启动/干净关闭 PASS（无 guards、无客户端源码修改）。
- 一份与任务无关的外部调研文档已按用户要求忽略并从仓库移除，不再引用。
- 证据/日志目录：`artifacts/round57-*`、`artifacts/typed-ini-r57/`、`artifacts/objext-fix-r57/`、`artifacts/real-sw-r57/`、`artifacts/port-client-r57/`、`artifacts/qa-r55-r56/`。

## 6. 下一步

1. **真实客户端内扩展 pack 实机 E2E**：客户端已能真实启动；下一步将 `Pack.Round47`/`TypedIni`/`ObjectExt` 等放入真实 `Mods`/manifest，启动客户端并验证真实加载日志、钩子/credits/状态（当前只确认 loader 符号在二进制中，未在真实客户端帧内加载扩展）。利用真实窗口/GPU 做 D1 Phase B UI/输入验证（不再被资产阻塞）。
2. Round55 QA 剩余：m1 TrySubjectExists positive errors、m2 case-variant INI override、m3 raw retention 过滤/性能测量、m6 schema migration、m7 Ext<T> category/handle 校验、M2/M4 残余边界；可加真实资产 GUI 截图/输入/存档路径。
3. §17 扩展：Anim/Bullet/SW 真实帧样例、collections/enum flags、cache epoch/hot reload、eager validation；§16：Anim/Bullet 真实帧、collections SaveField、异常隔离、scenario epoch。
4. 原积压：D6/D8/D7 默认项、F2/F4、raw 探针物理集中等。

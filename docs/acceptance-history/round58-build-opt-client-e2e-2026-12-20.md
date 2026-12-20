# Round 58 总览：编译时间优化 + 真实客户端扩展 pack 实机 E2E + QA m1/m2/m7 修复

日期：2026-12-20。并行：build-opt-r58、client-ext-e2e-r58、qa-minor-r58、qa-round57-r58（只读）+ lead。无 agent commit，lead 统一提交。

## 1. P0-1 编译时间优化（build-opt-r58）

### 做了什么
- 把 Anim/Bullet 门控性能探针从 `vera20k-core` 的 `#[cfg(test)] mod tests` 移出为独立 feature-gated release 二进制 **`ext-perf`**：
  - `Oreo/src/sim/ext_native_perf_probe.rs`（新，1069 行；真实引擎路径不变）；
  - `Oreo/src/bin/ext-perf.rs` + `src/Cargo.toml`：`[[bin]] name="ext-perf"`，`required-features=["perf-probe"]`，`perf-probe=["test-support"]`（默认 features 不编译）；
  - `ext_native.rs` 移除旧 1057 行测试块（48→47 个 `#[test]`），只留 feature-gated module 声明；
  - `bench-anim-scripts.ps1` 现在构建 release `ext-perf.exe` 一次，然后每个 cell 直接跑该 exe；输出 schema/日志/artifacts 保持，默认 artifacts 改到 `artifacts/build-opt-r58/bench` 以保留 Round54 证据；
  - 新增 **`measure-build-times.ps1`**（PS5.1 兼容记录/测量 build 时间，baseline/post-change JSON）。

### 实测（同一共享 6 核机器、其他 agent 同时在建；非空机隔离测量）
| 构建 | Round54 基线（旧 monolithic release `--lib` test） | Round58 新 `ext-perf` | 改善 |
|---|---:|---:|---:|
| 首次 release 性能探针构建 | **17m 58s**（1078s） | **10m 20s**（620.9s wall；含冷依赖重建+CPU 竞争） | **−42.4% / 1.74×** |
| 改探针源后的增量重建 | **16m 37s**（997s） | **7m 45s**（465.7s wall） | **−53.3% / 2.14×** |
| `cargo check -p vera20k-core --lib --tests` | — | 4m 11s（251.8s wall） | 通过；默认 features 不编译 perf module/bin |

- 新 `ext-perf.exe` 17.6 MB（vs 184.4 MB core debug test binary；release test harness 更大）。
- **33-cell 矩阵等价性**：Windows PowerShell 5.1 下用新入口跑 3 次，全部 exit0；33 个 label 全在；**所有非 timing 字段与 Round54 完全相等**（挂载/attached/pending/state_len/entry bytes/credits/updates/live/caps/flags；例如 Anim 1000@100% attached=1000/state=28119/credits=3,000,000/updates=300,000；Bullet 1000@10% attached=100/state=3000/credits=600,000；churn 13,500 births/67,500 updates/credits 2,038,500/final 0）。timing 有正常噪声（28 个 ≥0.02ms 的 cell：run3 比值 0.958–1.298×）；**不声称性能提升**，只证明同逻辑/同挂载/同 credits。
- 测试数预期减少 1（性能探针不再算默认 `#[test]`）：Round57 6523 → 6522，加上 qa-minor `extension_ini_tests` +2 → 最终见 §4。
- 限制：baseline 是历史日志，不是同机同日重跑；ext-e2e 增量/client 增量未在本轮实测（`post-change.json` 标 `not-measured-this-round`，脚本支持后续测量）；共享 target 锁/CPU 竞争使时间偏高；要再快需拆 core lib test 目标/split integration test/私有 target，清单写入 `docs/acceptance-history/build-time-optimization-r58-2026-12-20.md`。

## 2. P0-2 真实客户端扩展 pack 实机 E2E PASS（client-ext-e2e-r58）

真正的 **`I:\vera\Oreo\target\debug\vera20k.exe`**（真实资产，142,676,480 B，SHA-256 `8308126b…b5869d`）通过文档化 **`-SPAWN`** 路径启动真实离线 skirmish（hidden window，真实 GPU init `2560x1440`，180 frames，`result=quit`，exit0，clean shutdown），从隔离工作目录 `Mods/<Mod>/extensions/manifest.json` **自动发现并加载 C# pack（未设置任何 `OREO_NATIVE_EXTENSIONS*` 环境变量）**：

| Run | pack / tested DLL SHA-256 | 真实客户端日志 | Final replay state hash |
|---|---|---|---:|
| Control | none | 0 条 `oreo_ext` | `10455157698139575519` (`0x91182e885c4cd4df`) |
| Round47 | `52ea3fc3…32d0e` | manifest SHA verified；`loaded oreo-pack:OreoPack.Round47 0.1.0 (abi 1.0, backend 1, components demo.round47.random@1.0.0#1,demo.round47.scripts@1.0.0#1)` | `4759329946972034892` (`0x420c895eea25974c`) |
| TypedIni | `24fff2d8…e3d1` | verified；`loaded oreo-pack:OreoPack.TypedIni 0.1.0 … demo.typed.ini.consumer@1.0.0#1` | `17543095816110461191` (`0xf37598b28be7d107`) |
| ObjectExt | `234471cb…a49fb` | verified；`loaded oreo-pack:OreoPack.ObjectExt 0.1.0 (abi 1.0, backend 1, components )` | `9685832805240356906` (`0x866afd9e5e2d402a`) |

- 4 次 fresh control 启动 final hash 完全一致、replay SHA-256 byte-identical；2 次 fresh Round47 均 `4759329946972034892`；无 `ERROR oreo_ext`/panic。
- **真实客户端 `--replay-verify` 交叉验证**：control replay 仅 stock 通过、启用任三 pack 均在 startup hash 失败；各 extension-recorded replay 仅匹配 extension 通过并复现 GUI final hash，不带 extension 则失败（`ticks=181, checked_hashes=1, final_tick=180`）。
- **直接 managed 回调证据（supplemental）**：用既有 `Pack.Damage`（`demo.damage.shield`，SHA-256 `9febd26d…31630`）在有界真实客户端启动；日志包含 `ShieldComponent registered/created subject=…/logic update frame=1..30/sees health=800`、`ui batch commands=5 first=Rect`，直接证明托管 hook 回调在真实客户端帧执行（该 aggressive sample 以 `result=lost`/exit11 结束但 clean shutdown、flush 31 ticks；仅作回调补充证据）。
- **边界**：Round47 每帧数字 credits（1..7）未从真实 GUI 直接读出（客户端不打印余额，未做 UI 自动化）；准确 payout ledger 仍由既有 headless/focused 测试覆盖。本轮证明：真实客户端 auto-discovery/manifest 验证、runtime 加载、真实帧 hook dispatch、状态/回放 hash 变化、确定性 replay 可复现。测试的 `Pack.TypedIni` 发布物 13:08 被并发 agent 覆盖，canonical 证据为 `work-script-typedini\mod\Mods\TypedIni\extensions\` 下 hash-pinned 副本；Round47/ObjectExt tested 副本 hash 匹配。
- 交付：**`client-ext-e2e.ps1`**（PS5.1 真实 Windows PowerShell 5.1 对三 pack 全 exit0；可选 WorkDir/Map/Ticks/Pack/Ra2Dir/ExePath/TimeoutSeconds；自动生成 map、control+Mods workdir、bounded GUI 启动、断言 load/hash/verifier、summary.json、清理自己 PID）；`artifacts/client-ext-e2e-r58/REPORT.md`、`docs/acceptance-history/client-ext-e2e-r58-2026-12-20.md`；无源码修改、无 cargo build/clean、无安装目录修改、无 CUA。

## 3. P1 QA minor 修复（qa-minor-r58）

- **m1 `TrySubjectExists`/清理策略**：`TrySubjectExists` 只在 host status==1 时 exists=true，0 gone；2 no-world/7 refused/negative/无 callback 返回 false。`ObjectExtension` 改用内部 `ProbeSubjectExists` 分类：OnObjectDestroyed 仅 `Alive` 保留，Gone/NoWorld/Refused/Error/NoCallback 移除；FrameEnd Sweep Alive 保留、Gone/NoWorld 移除、Refused/Error 重试但连续 3 次未确认则保守移除并调用 destroyed 回调；Alive/hook/commit/clear 重置计数。`HasVanishedObservedSubject` 仅 Gone/NoWorld 触发 reset。遗留 `AutoScriptHost.Sweep` 未改（仍按旧 TrySubjectExists 语义），记录 follow-up。
- **m7 `Ext<T>`/`Techno.Ext<T>` 校验**：handle 必须非零且 <2^47（排除 0/type ref/house ref/合成 SW handle/ulong.Max）；`ctx.Ext<T>(handle)` 按 T 类别 probe，dead/foreign handle 且无 entry 抛 ArgumentException，host 无法确认（2/7/negative）抛 InvalidOperationException，legacy host 无 callback 仅 shape/category 校验；`Techno.Ext<T>()` 仅允许 Techno 类别，错类别先抛；不创建 orphan。
- **m2 case-variant INI override**：`retain_entry` 由 first-wins `or_insert` 改为 `insert`：最终 merged section 的**最后一个存储 occurrence 生效**，所有拼写查询一致；验证 base→`aurarange=7`→`AURARANGE=8`→`AuRaRaNgE=9` 得 9；`$Include`/ART 同样；stock config hash 测试不变。**`$Inherits` 限制**：父单独继承正常；child 覆盖使用父的精确拼写时胜出；若 child 只写不同大小写，native exact-case `$Inherits` 会保留两个 key 并将继承值追加在后，从而继承值获胜（文档+测试固定；需 layer provenance 才能彻底解决）。
- m3 raw-retention memory 未改；m5/m6/m8 未动。
- 验证：`extension_ini_tests` 8→**10 passed**（+2 tests）；新 C# harness **98/98**（m1 statuses 0/1/2/7/negative、bounded retries/reset、destroy callbacks、legacy host；m7 bad handles/unregistered/collision/dead/foreign）；既有 Round57 C# harness **305/305** 仍通过；dotnet samples/packs Release builds 全 exit0。`docs/acceptance-history/qa-minor-fixes-r58-2026-12-20.md`、`artifacts/qa-minor-r58/`。

## 4. QA Round57 独立复评（qa-round57-r58，只读）

`artifacts/qa-round57-r58/REPORT.md`：核心 Round57 声明多数有代码/frozen artifacts 支撑；发现：
- **F1 Major（仍未修）**：M4 OEXT 原子性只覆盖内层 payload；generated loader 在外层 `ms.Position != ms.Length` 检查前已 commit；合法 OEXT+末尾多 1 字节 → 返回 InvalidArgument(4) 但 live entries 已被替换；OEXT 合法但更高层 snapshot 校验拒绝时也不回滚。需 generated loader 备份/回滚或引擎事务。**下一轮最高优先级 correctness 项**。
- **F2 Minor**：enum comma combinations 被 `Enum.TryParse` 接受（`Ground, Air`→`Both`），需 single-identifier token 检查。
- **F3 Minor**：type-ext Host callback 前未检查 `_host->StructSize`/`AbiVersion`，旧 104B host 上读 offset104 OOB；需 size/version guard。
- **F4 Minor**：“immutable”/cache lifetime=loaded runtime 未强制：generator 接受 setter/可变字段；static slot cache 进程级，shutdown/re-init 不清。需收窄文档或实施不可变/epoch清除。
- **F5 Minor**：Round57 总览“state_hex 204B”实际 `baseline-native.txt` 文件 204 文本字节，state bytes 为 58B；typed-ini 细文档正确。
- **F6 Minor**：M2 same-seed 极端边界/Anim-Bullet 的 HasVanishedObservedSubject 未覆盖；需引擎/generator epoch id。
- Nits：real-SW 文档“三 AI 各 25 次”实际 25 total（C1 12/C3 12/C2 1）；`real-sw-r57` 文档引用旧 artifact 名；header comments 部分 stale；out-of-scope external feasibility doc 已在工作树删除并按用户要求从仓库移除。
- Verified OK：HostApi112/offset104/IniValue 契约、TypedIni cache/errors/probe/tests、M2/M4 inner fix+C#305+双后端、真实 SW 25/25/28 次 launches 与 credits/state/hashes、客户真实构/CLI/GUI 启动、M3 stock config hash 恢复、日志计数 6523/11/605=7139。QA F1–F6 列为下一轮。

## 5. 最终验证（Round58）

- `build-and-test.ps1`（含 qa-minor 修复后的 SDK/packs、TypedIniProbe 13/13、ObjectExt、既有全部 packs）→ **`ALL BUILD AND PROBE CHECKS PASSED`**（`artifacts/round58-build-and-test.log`）。
- `test-engine.ps1 -Full` → **`ENGINE REGRESSION CHECKS PASSED`**：**6524 passed / 11 WAIVED failed / 605 ignored = 7140 total**（`artifacts/round58-test-engine.log`；Round57 6523 −1 perf test 移出 +2 extension_ini_tests = 6524；Pack.All object/typed-ini NativeAOT/CoreCLR 全 ok；11 个 known baseline 无新增）。
- `build-opt-r58`：`cargo check -p vera20k-core --lib --tests --offline` exit0（4m11s）；`bench-anim-scripts.ps1` 33 cells ×3 runs PS5.1 all pass；matrix non-timing fields 与 Round54 全等。
- `client-ext-e2e-r58`：真实 Windows PowerShell 5.1 `client-ext-e2e.ps1` 对 Round47/TypedIni/ObjectExt 三 pack 全 PASS（真实 GUI 180 frames、auto-discovery、replay-verify 交叉验证）；control 4 次哈希一致。
- qa-minor：extension_ini_tests 10 passed；C# 98/98 + 305/305；samples/packs Release builds exit0。
- `e2e-headless` / `real-sw-e2e`：Round57 最终证据保留；本轮只改 rules 的 case-variant retention/对象扩展/测试布局，未再重跑（lead 最终确认）。
- 提交：见最终汇报。文档：`docs/acceptance-history/build-time-optimization-r58-2026-12-20.md`、`client-ext-e2e-r58-2026-12-20.md`、`qa-minor-fixes-r58-2026-12-20.md`、本文件；QA 只读报告 `artifacts/qa-round57-r58/REPORT.md`。

## 6. 下一步（Round59 建议）

1. **F1 M4 外层回滚**（Major）：generated loader 在 `_objectHost.ReadState` 前备份当前 OEXT bytes，trailing-byte/更后校验失败时恢复；或引擎 snapshot 事务；补 valid OEXT+trailing byte 测试，Rust/CoreCLR 双后端。
2. QA F2–F6：enum 单成员校验、IniValue host size/version guard、cache immutability/生命周期、204B 文案、M2 same-seed epoch、AutoScriptHost Sweep m1 策略、art_data 注释/DEVIATIONS first-spelling 残留。
3. 编译优化第二阶段：把扩展测试从 monolithic core lib test 拆出（integration target/独立 crate/特征分组），实测改 ext_native 测试后的增量编译；必要时测 `measure-build-times.ps1 -CoreTestRebuild`、per-agent target dir；目标把 core test 重建 7–15m 降到 <2–3m。
4. 真实客户端扩展 E2E 深化：真实 GUI 窗口/输入/UI Phase B（`[VeraUI]`/HudPaint/输入事件）、真实对局中读取 credits/状态标记、NativeAOT/CoreCLR 双后端、存档读档；目前真实客户端已加载三 pack 并改变 replay hash，下一步补 UI/输入与更细 ledger。
5. §16/§17 补强：ObjectExtension Anim/Bullet真实帧、collections SaveField/异常隔离；TypedIni Anim/Bullet/SW样例、enum flags/集合、cache epoch/eager validation；raw retention manifest key filter/内存测量。
6. 原积压：D6/D8/D7、F2/F4 CoreCLR/LastOwner、raw 探针集中。

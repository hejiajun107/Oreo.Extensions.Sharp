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

- 当前全量基线（WAIVED）：**6508 passed / 11 known baseline failed / 605 ignored**（7124 total）。
- 已落地：Projectile/生命周期 GameSnapshot 垂直切片、显式 `[OreoGlobal]`/`[OreoTypeBinding]` 类型范围契约（subject hook 缺 scope 报 OREO001）、D20 1C 延迟命令/真值读取契约、引擎类型哈希、runtime 级 `oreo_ext_accepts_subject` 跳过（NativeAOT + CoreCLR）、SuperWeapon generation + D9 snapshot layout 迁移、API schema 同步、self-contained 打包与基准刷新。
- 当前状态（Round 49）：**Scripts= 覆盖 Anim / Bullet / SuperWeapon**：引擎解析 ART/`[Projectiles]`/`[SuperWeaponTypes]` 的 `Scripts=` 目录；Host `TypeScripts(kind, hash)` + `SubjectExists(kind, subject)`（Host struct →104B）；Hook13 `Reserved0` = 超武类型 hash；新增 `OreoAutoScriptHost`（生成器自动接入 Anim/Bullet/SuperWeapon/FrameEnd，无需用户组件；按类型 hash 缓存计划、只为有脚本对象建实例；Anim→无脚本类型转换自动 detach；OEX1 trailer 持久化；超武按 house/type 合成句柄触发 OnLaunch）。**性能门控**：高能力位 `32+h` 仅由 auto-only 钩子设置，引擎在 WorldGuard/dispatch 前按 `rules.scripts_by_kind` 短接，未声明脚本的 Anim/Bullet 不进托管、零 FFI/零分配；`serial_object_hooks_active(rules)` 与 `techno_ai` 按实际目录启用；生成器缓存 `_autoCtx`、`_noComponents`；`Frame` FFI 仅脚本对象；独立性能报告归档 `docs/acceptance-history/perf-anim-scripts-2026-12-19.md`（估计 unscripted gated ~0.03–0.08µs/Anim/frame vs naive accept-all ~0.3–1.0µs + 4–8 allocs；无 Anim 专用基准，预算 T1–T8 待测）。**QA Round47/48**：F1 已知类型空 Scripts= 返回空并 detach（含 auto-host Anim 转换）、F3 ReadState 不再把本地手动脚本标为 type-mounted、typed matrix Kill 以 Health/Mission 读回为硬闸门；报告 `docs/acceptance-history/qa-round49-round47-48-2026-12-19.md`；F2 CoreCLR 注册表进程全局、F4 LastType/LastOwner 不持久化仍为已知限制。新增 `ScriptsCategoriesDemo`/`Pack.ScriptsCategories` + `script_categories_auto_host` 真实帧测试。最终：`build-and-test` 全过（bridge 13、ext-native 7+7+6、UI 116/0、含新 pack），`test-engine -Full` **6508 passed / 11 WAIVED failed / 605 ignored = 7124 total**（Pack.All 组 41）。D6/D8/D7 默认项本轮未动，排下一轮。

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

## 基准结果与范围说明

> **测试范围与限制**
>
> - 以下全部是**开发机上的微基准**，不是游戏帧率、真实对局、完整对象 Hook、真实 Mod 脚本或 20k 单位规模的性能结论，也不能外推到零售游戏或其它地图/规则。
> - 测量环境为共享 Windows 10 x64（Intel i5-9600KF，6 核；.NET SDK 11.0.101，release 包使用 .NET 10.0.16 runtime；`rustc 1.100.1`）。**未独占机器、未绑核、未锁频、未关闭后台负载**，因此绝对毫秒/微秒值会随机器状态波动；不同日期、不同轮次的数字不可直接当作回归阈值。
> - 三个基准测量的是不同 workload，**不可互相比较或混用**：`bench-backends` 是 16 个对象、单个全局 `FrameEnd` 回调、300 tick；`bench-scripts` 是 16→48 个单位走真实脚本路径、30 tick；`bench-gating` 是 **release test profile**，仅用于验证 D15 并行门控语义。
> - 每种配置均为小样本、取最小值/少数轮次（详见各节参数），**没有置信区间、没有统计显著性检验**；原生后端之间的毫秒级差异尤其容易落在噪声范围内，不应据此做函数指针级微优化或宣传性结论。
> - 基准结果由本地脚本生成，原始输出在本地 `artifacts/bench-*.txt`（已 `.gitignore`，不随仓库提交）。下表 `bench-backends` 采用 2026-12-18 长跑记录（NativeAOT 17.47 ms 那次，release runner/packs 与 release CoreCLR bridge），`bench-scripts` 与 `bench-gating` 为 2026-12-18 本机刷新值。需要复核时请运行对应脚本重新测量，不要只引用数字。

### 1. 跨后端全局帧微基准（`bench-backends.ps1`）

命令/参数：`.\bench-backends.ps1 -Ticks 300 -Warmup 20 -Rounds 5`（release；16 个对象；每项取 min of 5）。下表采用 2026-12-18 长跑记录（NativeAOT 17.47 ms 那次）；2026-12-18 多次复跑存在约 1 ms 级波动，见下方边界说明。

构建口径：bench-runner、NativeAOT/Rust-native pack、CoreCLR pack（`dotnet build -c Release`）与 CoreCLR bridge（`cargo build --release`）均为 release；Lua/TypeScript 两个 wasm 模块为本地预构建产物，`bench-backends.ps1` 不重建它们，其编译参数未在脚本中记录（Rust wasm/native 为 release 构建）。CoreCLR 早期数据曾使用 debug bridge，本表已全部改用 release bridge 重新测量。

Workload：16 个 Russian MTNK；每帧每对象 4 次 `Get`（Health/Owner/Cell/Type）+ 4 轮整数 checksum + 1 次 1-frame `FirepowerMultiplier` modifier（+256，source=self，group=1）。C#/Rust-native 通过 Hook 4/1 记录并遍历 handle；Lua/TS/Rust wasm 首帧收集 handle 后稳态遍历。`no-extension` 无该 workload，默认不参与功能对比（仅 `-IncludeEmptyBaseline` 作空载参考）。

| 功能后端 | min_ms / 300 tick | µs/tick |
|---|---:|---:|
| NativeAOT (C#) | 17.47 | 58.2 |
| Rust-native (cdylib) | 18.15 | 60.5 |
| CoreCLR (C# + release bridge) | 19.83 | 66.1 |
| TypeScript wasm | 38.80 | 129.3 |
| Rust wasm | 40.56 | 135.2 |
| Lua (Lua 5.4 wasm guest) | 80.63 | 268.8 |

**边界**：只有 16 个对象、单个全局帧回调、300 tick，单轮总耗时约 17–81 ms；只适合观察**相对量级**。NativeAOT 与 Rust-native 的多次测量差距在 ~1 ms 左右且顺序出现过互换（例如另一次 release 复跑为 NativeAOT 17.65 / Rust-native 17.22 ms），属于共享环境噪声区间，不能据此宣称 NativeAOT 稳定快于 Rust-native。CoreCLR 使用 release bridge 后约 19.8–19.9 ms（仍比 NativeAOT 慢约 13–15%）；JIT/tiering、hostfxr 桥接、托管封装与 `Get`/modifier 调用均有贡献，尚未做隔离或微优化；早期 debug bridge 的 21.49/22.79 ms 记录不再作为当前数据。

### 2. 脚本路径微基准（`bench-scripts.ps1`）

命令/参数：`.\bench-scripts.ps1`（release；30 tick；warmup 5；rounds 3；取 min）。场景：真实 `Pack.Scripts`（ScriptsDemo：每辆 MTNK 自动挂 `CounterScript`，`FaultyScript` 首帧抛一次并被故障隔离；每 tick 走真实脚本 Attach/Update/ObserveType/ObserveOwner + 保存边界序列化），16→48 MTNK。`state_save_us` 为单次 `state_bytes()`（保存/哈希边界）的组件状态序列化耗时。

| units | min_ms / 30 tick | µs/tick | state_bytes | state_save_us |
|---:|---:|---:|---:|---:|
| 16 | 1.84 | 61.2 | 1059 | 14.33 |
| 48 | 4.09 | 136.5 | 2339 | 33.29 |

**边界**：对象数 3× → tick 时间约 **2.73×**、状态大小约 **2.21×**、保存耗时约 **2.02×**，接近线性；支持“当前脚本路径不再随对象数平方增长”的判断，但仍只是小规模合成工作负载，不覆盖真实 Mod 脚本复杂度、完整对局 `state_hash`、GC/分配压力或长时间运行。单轮毫秒级数据受系统负载影响，Round 12–17 的绝对 µs 曾明显波动；需要安静环境、更多轮次与统计处理才能作为性能门禁。

### 3. 并行门控验证（`bench-gating.ps1`，release test profile）

命令/参数：`.\bench-gating.ps1`（**release test profile**；48 MTNK × 12 tick；2 轮取 min；仅验证 D15 门控行为）。

| 配置 | min_ms | loaded | serial_hooks | binds_techno_update | binds_frame_end |
|---|---:|---|---|---|---|
| none | 2.28 | false | false | false | false |
| frame-only | 1.24 | true | false | false | true |
| techno-update | 1.47 | true | true | true | false |

**边界**：该配置使用 release test profile，且只用于证明 `frame-only` 仍走并行路径、`techno-update` 关闭并行路径以及 capability 门控绑定正确。单轮仅约 1–2 ms 且只有 2 轮取 min，`none`/`frame-only`/`techno-update` 的毫秒差异不代表性能排序；**不得**与上面的 `bench-backends`/`bench-scripts` workload 比较，也不能当作发布性能或游戏 FPS。精确输出见本地 `artifacts/bench-gating.txt`。

### 如何复现

```powershell
.\bench-backends.ps1 -Ticks 300 -Warmup 20 -Rounds 5
.\bench-scripts.ps1
.\bench-gating.ps1
```

脚本会写入 `artifacts/bench-backends.txt`、`artifacts/bench-scripts.txt`、`artifacts/bench-gating.txt`。历史验收记录与 D19 资产清单归档在 `docs/acceptance-history/`；复现用 bench runner、模块、pack 与 runtime 构建产物均在本地生成，不入库。

## 当前状态

- 当前全量基线：**6484 passed / 11 known baseline failed / 605 ignored**（7100 total）。
- 已落地：Projectile/生命周期 GameSnapshot 垂直切片、`[OreoTypeBinding]` + 引擎类型哈希、runtime 级 `oreo_ext_accepts_subject` 跳过（NativeAOT + CoreCLR）、SuperWeapon generation + D9 snapshot layout 迁移、API schema 同步、self-contained 打包与基准刷新。
- 环境阻塞：D3/D4（真实零售/11 基线）、D19（client 专有资产，上游公开分支/Releases 已穷尽）、D20（实现侧契约、待产品确认）。详见 `NIGHTLY-ACCEPTANCE.md` 与 `DEVIATIONS.md`。

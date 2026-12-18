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

## 当前状态

- 当前全量基线：**6484 passed / 11 known baseline failed / 605 ignored**（7100 total）。
- 已落地：Projectile/生命周期 GameSnapshot 垂直切片、`[OreoTypeBinding]` + 引擎类型哈希、runtime 级 `oreo_ext_accepts_subject` 跳过（NativeAOT + CoreCLR）、SuperWeapon generation + D9 snapshot layout 迁移、API schema 同步、self-contained 打包与基准刷新。
- 环境阻塞：D3/D4（真实零售/11 基线）、D19（client 专有资产，上游公开分支/Releases 已穷尽）、D20（实现侧契约、待产品确认）。详见 `NIGHTLY-ACCEPTANCE.md` 与 `DEVIATIONS.md`。

# Round 52：ABI 单一源生成 + Raw 层隔离（附 Round51 QA 修复）

日期：2026-12-19
结论：以 `specs/abi/native-abi.v1.json` 为唯一事实源，生成 C# `Oreo.Extensions.Sdk.Raw/Raw/Abi.g.cs`（41 个 struct、1 个 enum、3 个常量类共 83 个 ID、生成位打包/解码 helper、C# 布局自检）；生成并纳入三个 Rust crate 的 **229 条 size/offset 断言（29 size + 200 offset）**，`cargo check` 全部编译通过；`build-and-test.ps1` 现在强制运行 `abi_gen --check`（重新生成 diff + append-only 锁 + 禁止手写 `Abi.cs`）。Raw host 方法降为 `internal` + `InternalsVisibleTo` 指定探针；部分业务样例迁移到强类型门面。同时修复 Round51 QA 的两个 Major/Major 级问题（真实 Retail Projectile 目录 canonical key 与 registry union）并加固真实数据 E2E 脚本。

## 1. ABI 单一源与生成物

- **唯一 schema**：`specs/abi/native-abi.v1.json`
  - 来源为当前手写 `Abi.cs` 的完整 ABI 声明（41 struct = 21 wire + 20 managed view Call 结构、1 enum `OreoStatus`、`OreoAbi` 31 常量、`OreoProperty` 23、`OreoAction` 19）；
  - 每个 wire struct 带字段顺序/类型/访问级别；`rust_layout` 记录 19 个 Rust wire struct 的 size/字段映射/offset（win-x64，全部 align 8）；另含 `bit_encoding`/`bitpack_helpers` 与 Raw/assembly 元数据。
- **生成器**：`tools/abi_gen/abi_gen.py`（Python 3 标准库，无外部依赖）
  - `--check`：重新生成到内存并与仓内文件比对，同时用 `specs/abi/native-abi.lock.json` 做 ID append-only 校验（删除/改值/重复 ID 失败）；已接入 `build-and-test.ps1` 开头，且若手写 `extensions/src/Oreo.Extensions.Sdk/Abi.cs` 存在则直接失败。
  - 生成输出：
    1. `extensions/src/Oreo.Extensions.Sdk.Raw/Raw/Abi.g.cs`（生成头 `DO NOT EDIT`）——全部 ABI enum/常量/struct、`OreoRawEncoding`（`CellReference/HouseReference/TypeReference/ModifyArgument/CreateObjectArgument` 及 `DecodeCellX/Y/DecodeHouseIndex`）、`OreoRawAbiLayout.Verify()`（对每个 wire struct 校验 `Unsafe.SizeOf` 与 `Marshal.OffsetOf`，在 `ExtensionContext` 静态构造中每加载进程只运行一次，CoreCLR host 冒烟 `CORECLR PROBES PASSED` 证明运行通过）。
    2. `ext-native/src/abi_layout_generated.rs`、`ext-coreclr-bridge/src/abi_layout_generated.rs`、`Oreo/src/sim/abi_layout_generated.rs`——生成 Rust `size_of`/`offset_of!` 断言；分别 `include!` 到对应 crate 根/`ext_native.rs`，`cargo check -p vera20k-core --lib --offline` 与 `ext-native`/`ext-coreclr-bridge` check 全部通过（229 条断言在编译期求值）。
  - **Rust 端状态透明**：本轮生成的是 Rust layout/size/offset 断言与 C# Raw 定义；Rust 的 19 个 `#[repr(C)]` wire 定义本体仍是手写并由生成断言锁定（严格按评审 #14 的“Rust struct 本体也生成”还可继续推进）。`ext_probe.rs` 中 14 个私有 payload/result 重复定义也仍存在，未在本轮收口。
- **手写 `Abi.cs` 已删除**；`extensions/src/Oreo.Extensions.Sdk.Raw/Oreo.Extensions.Sdk.Raw.csproj` 为独立 Raw assembly，SDK csproj 通过 ProjectReference 引用，pack/demo/CoreClrHost 编译已验证传递引用有效。
- 交叉验证：独立 inventory agent 用 rustc 实际 probe（`artifacts/abi-round52/layout_probe.txt`）核对生成 `Abi.g.cs`/Rust 断言，229/229 全部匹配，无 layout 偏差。

## 2. Raw 层隔离与样例迁移（评审 #12）

- **Raw assembly**：所有 raw ABI struct/常量/函数指针/位打包 helper 移入 `Oreo.Extensions.Sdk.Raw/Raw/Abi.g.cs`，SDK 不再手写副本。
- **raw Host 方法 internal + IVT**：`ExtensionContext` 的 `Random`、`TryGetScenarioSeed`、`TryGetTypeScripts`（2 重载）、`TrySubjectExists`、`TryGetProperty`、`TrySetProperty`、`TryAction`、`TryModify` 由 `public` 降为 `internal`；`extensions/src/Oreo.Extensions.Sdk/AssemblyInfo.cs` 仅对显式 raw 探针/测试样例开放 `InternalsVisibleTo`（ActionProbeDemo、BenchDemo、ChainAlphaDemo、ChainBetaDemo、DamageDemo、Oreo.CoreClrHost、ScriptsDemo、TechnoOnlyDemo、TypeOnlyDemo）。
- **业务样例迁移（agent 完成，行为保持）**：
  - `ChainAlphaDemo/ChainAlphaComponent.cs`：`TargetCell` 改 `MapCell.At(7,7)`；Health/Cell/Owner 读改 typed 属性；Health 写 + AddMoney 改 `tank.Health = 150; owner.AddMoney(11);`（保持原 raw 写后队列顺序）；
  - `ChainBetaDemo/ChainBetaComponent.cs`、`ChainGammaComponent.cs`：Cell/Health/Heal 改 typed；保留 opaque subject 选择器与链式 decision 不变；
  - `BenchDemo/BenchAuraComponent.cs`：raw Modify(39,op0,...) 改 `tank.Modify(ModifierStat.FirepowerMultiplier, ModifierOp.Add, 256, frames:1, group:1, source:tank)`；读取改 typed；注意 `Checksum` 现折叠 typed Owner.Index/Cell.X+Y 而非 raw packed 值（无跨后端 golden 依赖，但为行为差异，如实记录）；
  - `ScriptsDemo/ScriptDemoComponent.cs`：`AddMoney` 改 `context.Houses[...]`；Type/Owner 读取改 typed；OwnerChanged 参数现在传 `House.Index` 语义（`ScriptManager.ObserveOwner` 只做变化检测与转发，测试按新 owner credits 断言，逻辑保持）。
- **迁移后审计（统计口径含 raw 探针文件）**：raw `Try*` 调用由约 168 处/26 文件降至 **145 处/21 文件**；samples 中 packed hex 由约 53 处/20 文件降至 **46 处/19 文件**。剩余主要是显式 raw ABI 探针（ActionProbeDemo、TechnoOnlyDemo、ScriptsDemo/Z*、TypeOnlyDemo、CoreClrHost）及仍保留大量 raw 调用的 `DamageDemo/ShieldComponent.cs`（45 处）；`DamageDemo` 尚未完成 typed 迁移，raw 探针物理上也尚未移动到 `extensions/tests/raw` 目录。因此 #12 是**主体完成、残留清晰**，不是 100% 关闭。

## 3. Round51 QA 修复（独立 QA 报告 `artifacts/qa-round52/REPORT.md`）

QA 结论：Round50/51 的 E2E 数值可复现且非空洞；E2EProbe Neutral +1020（20×1+1000）与 Anim Player +10854 真实有效（无重复计费；774B 状态增长 = 18 个挂载脚本），但报告 2 Major/4 Minor/3 Nit。

- **M1 已修（真实数据重大缺陷）**：Kind-2 Projectile Scripts 目录原来用武器 `Projectile=` 引用拼写 `type_name_fnv(proj_id)` 作 key，运行时 hook 用 canonical `ProjectileType.id` 的 hash；mod 中 `Projectile=mybolt` 引用 `[MyBolt] Scripts=...` 会静默 miss。`loading.rs` 改为对每个 canonical `section.name` hash 建目录，并对 weapon-reference/registry 查找做大小写不敏感 fallback。回归 fixture 在 `[Projectiles]` 种入 `MyBolt`/`RegistryOnly` 并以小写 `Projectile=mybolt` 引用，断言 `fnv("MyBolt")` 与 `fnv("RegistryOnly")` 都返回 `["BulletTracker"]`。
- **M4 已修**：仅从武器引用收集会丢掉 `[Projectiles]` registry-only 类型；现在目录取**武器引用 canonical 名称 ∪ `[Projectiles]` registry canonical 名称**，均插空列表。
- **新增回归测试** `script_catalog_projectile_canonical_name_and_registry_union`（`Oreo/src/sim/ext_native.rs`）：`[Projectiles]` 种入 `0=MyBolt`、`1=RegistryOnly`，`[MyBolt] Scripts=BulletTracker` 由 `Projectile=mybolt`（大小写不同）引用，`[RegistryOnly]` 为 registry-only；断言 `scripts_by_kind(2, fnv("MyBolt"))` 与 `fnv("RegistryOnly")` 均为 `["BulletTracker"]`。聚焦测试 `cargo test -p vera20k-core --lib --offline script_catalog_projectile_canonical_name_and_registry_union` 已通过。
- **M2/m1/m2 已修（`e2e-headless.ps1`）**：
  - section header 正则接受尾部 `;` 注释，现实 Retail 全部 **1,582** 个 ART section header 被 patch（修复前 1,428，漏 154 个含 45 个注册 AnimTypes）；
  - 新增 unmodified-retail Round47 control（同 mod-dir 加载路径）：Player 0、Neutral 73、hash `f6ca533e158f78a3`、state 197B/`cfcd13f09d123abb`，验证 overlay 路径本身不改结果；
  - Anim 断言收紧为精确值：Player delta **10854**、Neutral **73**、hash **`06979cd2b477ec0a`**、ext_state **971B/`6d20ad6c08b635b8`**，并要求与 control hash 不同、NativeAOT/CoreCLR 完全一致；不能再用部分/重复 hook 蒙混过关。
  - Round52 实跑：`ANIM AUTO-HOST PASS patched_art_sections=1582 player_delta=10854 neutral_delta=73 anim_hash=06979cd2b477ec0a anim_ext_state_len=971 anim_ext_state_fnv=6d20ad6c08b635b8` → `HEADLESS REAL-DATA E2E PASSED`（`artifacts/round52-e2e-headless.log`）。
- **m3 已修（文档/统计）**：真实 retail canonical projectile section 共 **54** 个（全部存在）；修复前 ad-hoc Bullet-only 正则只打了 50 个（漏 4 个尾部注释 header），文档不再称“50 个存在”；54/54 全打后该 20-tick march 场景仍 Player delta 0（无真实子弹发射），故 Bullet/SW 真实触发仍待做。
- **Nit 修正**：Round50 文档“2 houses”改为 3 个注册 houses；Round51 文档补 QA 更正块（1,582/54/control/精确断言）。`ext-e2e.rs json_escape` 控制字符与 tooling loader 函数体重复漂移未在本轮处理，继续记录。

## 4. 验证状态

- `python tools/abi_gen/abi_gen.py --check` → PASS（生成物与 schema 一致；append-only lock OK）。
- `cargo check -p vera20k-core --lib --offline`、`ext-native cargo check --lib --offline`、`ext-coreclr-bridge cargo check --lib --offline` → 全部 Finished（生成 Rust 229 条断言编译期通过）。
- `dotnet build` 受影响 demo/pack 项目（SDK、CoreClrHost、Pack.CoreClr、Pack.ActionProbe、Pack.Round47、全部 demo 工程）→ 0 errors；CoreClrHost 冒烟 `CORECLR PROBES PASSED`（含生成 C# 布局 Verify）。
- `e2e-headless.ps1`（含 1,582 section Anim auto-host、unmodified control、精确断言）→ **`HEADLESS REAL-DATA E2E PASSED`**（`artifacts/round52-e2e-headless.log`）。
- `build-and-test.ps1` → **`ALL BUILD AND PROBE CHECKS PASSED`**（含开头 ABI 生成/append-only 检查、14 个 NativeAOT packs、CoreCLR packs、bridge 13、ext-native tests、UI 116/0；`artifacts/round52-build-and-test.log`）。
- `test-engine.ps1 -Full` 在 Round52 最终代码上重跑 → **`ENGINE REGRESSION CHECKS PASSED`**：**6509 passed / 11 WAIVED known baseline failed / 605 ignored = 7125 total**（`artifacts/round52-test-engine.log`；比 Round51 多 1 个通过 = 新增 `script_catalog_projectile_canonical_name_and_registry_union`，无新增失败）。过程记录：首次全量运行暴露了 typed 迁移导致的 `ScriptManager.ObserveOwner` 零值 sentinel 回归（owner registration index 0 是合法 owner，`LastOwner==0` 不能区分“未观察”；导致 ScriptDemo owner-change 少付 6 credits，29 vs 35）；已为 `OreoScript` 增加非序列化 `OwnerSeen` 标志修复，重跑 `build-and-test` 与全量 `test-engine` 均通过。

## 5. 未完成/下一步

- 严格按 #14 还要把 **Rust 侧 wire struct 定义本体也由 schema 生成**（当前仅生成 229 条断言并锁定；Rust 结构仍手写）以及收口 `ext_probe.rs`/fixture 中的私有重复 payload 定义，让“任何新 struct/字段不经生成器不能合入”。
- #12 残留：`DamageDemo` 45 处 raw 调用完成 typed 迁移；raw 探针集中到独立 `raw` 目录/测试工程；`TypedApi` 仅剩 `TypeReference` 不透明值与少量范围校验，没有 raw 属性/动作调用。
- 真实 Bullet/SW 自动宿主触发（match/对手/更多 ticks 或驱动真实发射）、Anim 性能实测 T1–T8、D6/D8/D7 默认项、F2/F4 QA 遗留仍未做。
- `specs/api/README.md`/`specs/api/oreo-ext-api-v0.json` 本轮更新了 schema 的 host_api 到 104B/AbiVersion 0x10000 并补 scenario_seed/type_scripts/subject_exists；更细的 wasm/native 差异（Property.TypeNameHash=26 collision）需在后续文档轮次统一说明。

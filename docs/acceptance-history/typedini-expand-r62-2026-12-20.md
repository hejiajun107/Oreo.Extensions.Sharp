# Round 62：§17 强类型 INI 扩展（flags/nullable/集合、rules/scenario epoch 缓存失效、真实客户端逐值探针）

日期：2026-12-20
角色：typedini-expand-r62（lead 委派的并行代理；未 commit，由 lead 统一提交/审查）
范围：`extensions/src/Oreo.Extensions.Generators/TypeExtensionGenerator.cs`、`extensions/src/Oreo.Extensions.Sdk/TypeExtension.cs`、`extensions/samples/TypedIniProbe/**`、新样例 `TypedIniClientProbe` / `Pack.TypedIniClientProbe`、根脚本 `typed-ini-client-probe.ps1`、`artifacts/typedini-expand-r62/**`、`build-and-test.ps1` 的 publish 列表一行、本文档。**未修改宿主 ABI/HostApi/Rust 引擎，未改 `OreoExtensionGenerator.cs`/`ObjectExtension*`/`AutoScriptHost.cs`（epoch-r62 与 objext-expand-r62 的改动不属于本代理）。**

## 结论

在保持既有 13 项 `TypedIniProbe` 行为与 §17 标量/单 enum 契约不变的前提下：

1. **类型面**从标量 + 单成员 enum 扩展到 `[Flags]` enum（逗号/竖线分隔多个成员名、逐 token 校验、默认成员/组合默认值）、nullable 值类型（`int?`/`uint?`/`long?`/`ulong?`/`float?`/`double?`/`bool?`/enum?/`[Flags]` enum?）以及有界集合 `int[]`/`string[]`（最多 64 项、逗号分隔、缺失回落编译期默认/空数组）。失败仍 fail-closed、确定性 `OreoTypeExtensionException`、失败不缓存。
2. **缓存/epoch**：保留既有 `Clear()`（shutdown 清缓存+描述符）；新增 `OreoTypeExtensionRegistry.InvalidateAll()`（立即清缓存保描述符）、`OnScenarioEpoch(ulong)`（单调 epoch、忽略 0/旧 epoch；**新 epoch 不信任旧缓存**：下一次读取重读全部 Host raw 值并重建实例，若 raw 抄本完全相同则返回**同一不可变实例**并重打 epoch 标签，任一 raw 改变则替换为新实例，解析失败丢弃旧条目且不缓存）、`Epoch`/`ScenarioEpoch` 观测值。缓存条目带解析时 raw 抄本与 scenario epoch 标签。epoch-r62 的生成 runtime 在含 `[OreoTypeExtension]` 的 pack 的 `oreo_ext_on_scenario_epoch` 导出中调用 `OnScenarioEpoch`；随后 epoch-r62 又加入 `RestoreFlag = 1<<63`：fresh scenario 传 unflagged epoch（调用 typed registry，按上述规则重置/重验），snapshot restore 传 flagged epoch（生成 reset 仅重置 OEXT/auto，不调用 typed registry，typed 配置跨 same-match restore 保持原实例）。两套路径均与最终 SDK 兼容；无 HostApi/Schema 变更。
3. **真实客户端逐值探针**：新 NativeAOT pack `OreoPack.TypedIniClientProbe` 在真实 `vera20k.exe -SPAWN -NOAUDIO` 隐藏 180 帧离线遭遇战中，对权威零售 `[MTNK]` 规则逐值读取 16 个强类型属性（缺失默认 + authored 覆盖），并在 frames 1/60/120/180 各记录 16 条 value 行；4 个帧共 **64/64 值断言一致**，两套真实零售规则值的逐字匹配，两后端运行归一化探针文本 **70 行完全一致**（sha256 `a37eaddd…aa82c`），control 无 pack 为 **0 行**；故意非法 `Armor=heavy` 读成 `int` 每次均抛同一确定性异常（180/180 次，无默认回落）。`--replay-verify` 矩阵通过（control/mod replay 各只随匹配 pack 通过，交叉拒绝）。
4. **验证**：`TypedIniProbe` **24/24**（原 13 项全保留 + 新 11 项）；生成器负向诊断 **31 个唯一 OREO 诊断**（OREO008×9、OREO009×21、OREO010×1；0 C# 错误）；旧 harness 重建后 `qa-f1` **94/94**、`qa-minor` **98/98**、`objext` **305/305**（重建运行在 F7 最终 registry 重验微调之前，最终 SDK 需由 lead/test-flow 的完整复跑确认）；`abi_gen --check` PASS；`fast-csharp.ps1 -Quick` 最终源码前一次 5/5（TypedIni 23/之后 24 checks、UiHeadless 116；最终冻结后由 test-flow 复跑）。**F7 回归修复后 targeted Rust real-frame typed-INI 双后端在 test-flow 固定 core exe 上均 PASS**（NativeAOT 1/0 0.64s、CoreCLR 1/0 0.72s，见 §2.4）。**未由本代理重跑**完整 `build-and-test.ps1` / `test-engine.ps1`（由 test-flow/lead 在冻结后执行）。

---

## 1. 类型面扩展（SDK reader + 生成器）

支持表（`CultureInfo.InvariantCulture`；`{ get; init; }` 要求、key 规则、`Owner`、OREO007–OREO010 原有规则不变）：

| 成员类型 | INI 文本 | 缺失/空 | `Default` | `Min`/`Max` | 备注 |
|---|---|---|---|---|---|
| 既有标量 `int/uint/long/ulong/float/double/bool/string` | 不变 | 不变 | 不变 | 仅数值 | 原 13 项 probe 全过 |
| 既有非 flags enum | 恰好一个标识符，大小写不敏感 | 零值成员；无则要求 `Default` | 须枚举成员常量 | 不允许 | `ReadEnum<T>` 仍拒绝逗号/组合/数字；F2 行为保持 |
| **`[Flags]` enum** | 一个或多个已定义成员名，`,` 或 `|` 分隔；名字大小写不敏感（先精确后忽略大小写）；token 两侧空白忽略；可混用 `,`/`|` | 零值成员；无则要求显式 `Default`（OREO009） | 命名成员，或所有置位都被已定义成员覆盖的组合（无对应成员名时生成底层值显式 cast） | 不允许 | 新 `ReadFlags<TEnum>`；生成的 `[Flags]` 成员走它；重复名/空 token/连续或首尾分隔符/数字/未定义名/名字内部空白全部拒绝 |
| **nullable 数值** `int? uint? long? ulong? float? double?` | 与对应标量完全相同的解析/范围/错误 reason | **`null`**（除非声明非 null `Default`；`Default=null` 等同未指定） | 可给非 null 常量；nullable 不强制零值 | 允许；规则与标量一致 | 新 `ReadNullableInt32/UInt32/Int64/UInt64/Single/Double` |
| **`bool?`** | 与 `bool` 相同 token（true/false/yes/no/1/0，ASCII 大小写不敏感） | `null`，除非显式 `Default` | bool 常量 | 不允许 | `ReadNullableBoolean` |
| **`enum?`（非 flags）** | 与标量 enum 相同的单成员规则 | `null`，除非显式 `Default`（无零值成员不再报错，因为缺失可为 null） | 须为该 enum 成员常量 | 不允许 | `ReadNullableEnum<TEnum>`；组合/数字仍拒 |
| **`[Flags] enum?`** | 与 `[Flags]` 相同 | `null`，除非显式 `Default` | 成员或已覆盖组合 | 不允许 | `ReadNullableFlags<TEnum>`；显式 `None` 得到非 null 的零值 |
| **`int[]`** | 逗号分隔十进制 Int32；每项两侧空白忽略；单值即 1 项；最多 64 项 | 默认数组的**新副本**；未给 `Default` 为空数组 | 两种：原始逗号字符串常量（如 `Default = "1,2,3"`，生成期用与 reader 相同语法校验），或一维数组常量（如 `Default = new[] { 1, 2 }` / `new int[0]`，生成期校验元素类型/常量） | 不允许（OREO009） | `ReadInt32Array`；越界/空项/不可解析/超过 64 项均抛结构化错误 |
| **`string[]`** | 逗号分隔非空项；每项 `Trim()`，保留大小写与项内空白/UTF-8；不做引号/转义/逗号转义；单值即 1 项；最多 64 项 | 默认数组的**新副本**；未给 `Default` 为空数组 | 原始逗号字符串常量，或一维 `string` 数组常量（如 `Default = new[] { "a", "b" }` / `new string[0]`）；生成期校验非空项/上限 | 不允许 | `ReadStringArray`；空项/首尾/连续逗号/超过 64 项拒绝 |

`OreoTypeExtensionReader.MaxCollectionItems = 64`；生成器内同一上限常量（`MaxCollectionItems = 64`）用于默认值校验并生成 `Read*Array(..., MaxCollectionItems)`。

### 1.1 `[Flags]` 细节

- 仅当 enum 带 `System.FlagsAttribute`（`HasFlagsAttribute` 按 attribute 全名检查）时生成器才走 `ReadFlags`/`ReadNullableFlags`；普通 enum 仍走 `ReadEnum`/`ReadNullableEnum`，组合/逗号仍按 Round 59 QA F2 拒绝。**注意**：直接调用 `ReadEnum<T>` 即使对 `[Flags]` enum 也保持严格的单成员行为（round57 行为完全保留）；生成器对 `[Flags]` 成员改用 `ReadFlags<T>`。
- 组合值按已定义成员底层值按位 OR 计算（`Enum.GetNames/GetValues`、`Enum.GetUnderlyingType`、`Enum.ToObject`；不反射字段）；结果不要求是命名成员（如 `Ground|Air` 即使无 `Both` 也得到 3；`Duty` 默认 `Assault|Guard` 无命名成员时生成底层 cast）。
- 错误 reason 示例（均带 raw 值、属性、key、类别、hash）：
  - 空/重复分隔符：`expected one or more defined AuraFlags flag names separated by ',' or '|' (case-insensitive; empty or repeated separators are rejected)`
  - 非单标识符/数字：`… (case-insensitive; '3' is not a single flag name; numeric spellings and whitespace inside a name are rejected)`
  - 未定义：`… (case-insensitive; 'Plasma' is not a defined AuraFlags member)`
  - 重复：`duplicate AuraFlags flag name 'GROUND' is rejected (each flag may appear at most once)`
- `[Flags]` 的 `Default` 可用成员常量或组合（`AuraFlags.Ground | AuraFlags.Air`），但必须 Kind=Enum 且 Type 为该 enum；裸整数 `Default = 3` 仍 OREO009；组合含未定义 bit（如 `(AuraFlags)8` 超出已定义 bit 并集）仍 OREO009。

### 1.2 nullable 细节

- 缺失/空在 Host `IniValue` 通道不可区分（均返回 Missing），因此 nullable **缺失或显式空值** 都得到 nullable 默认（通常 `null`；有显式 `Default` 则得到该值）。不存在“显式空字符串得到 null 而缺键得到默认”的区分，文档明确此边界。
- 存在的 authored 值使用与标量相同的解析与诊断；`OptionalDefault`（`Default=9, Min=0, Max=10`）缺失→9、authored 10→10、authored 11→范围错误；`TechLevel`（`int?`, Default=9, Min=-1, Max=10）在真实客户端 authored `2` → 2（覆盖默认 9）；缺失 `AuraShield` → `null`。
- nullable 数值的 `Default` 非 null 时参与 Min/Max 校验（OREO009）；`Min > Max` 报 OREO009；`bool?`/enum?/flags? 上 `Min/Max` 报 OREO009（与标量一致的 “only supported on numeric…” 文案，含 nullable forms 说明）。
- nullable 的 `Default` 类型错误（如 `int?` 给字符串/浮点、`bool?` 给整数、`Good?` 给整数、`uint?` 给负数）均 OREO009。

### 1.3 集合细节与边界

- `int[]`/`string[]` 为 `{ get; init; }` 属性；生成器对 field/可变 setter/get-only 仍 OREO008。
- 默认值：`Default` 可为原始逗号字符串常量（生成期用与 reader 相同的 split/trim/parse 校验；如 `"1,abc"`、`"1,,2"`、`"a,,b"`、65 项均 OREO009），也可为 C# 数组常量（`Default = new[] { 1, 2 }`、`new[] { "red", "blue" }`、`new int[0]`；C# 允许 object 命名参数传数组常量，本轮 probe 新增 `ConstLevels/ConstTags/ConstEmpty` 验证缺失→数组默认、authored 覆盖默认、每实例克隆默认副本）。数组常量元素类型/常量不匹配（`new[] { "a", "b" }` 给 `int[]`、`new[] { 1L, 2L }`、`string[]` 含 null/空串）均 OREO009。未给 `Default` 时缺失→空数组。**已知次要残留（QA F4 minor，未修）**：数组字面量 `Default`（`new[] {…}`）目前未在生成期检查 `MaxCollectionItems=64` 上限，`string[]` 字面量仅拒绝 `null`/空串而未拒绝纯空白项（authored 值与原始字符串 `Default` 走 reader 完整上限/trim/空项校验）；为保持冻结未在最后时刻改 generator。
- 解析失败 reason 示例：`expected comma-separated decimal Int32 values (invariant culture); element 2 'abc' is not a decimal Int32`、`…; element 2 is empty`、`expected at most 64 comma-separated Int32 values, got 65`、`expected comma-separated non-empty string values; element 2 is empty`、`expected at most 64 comma-separated string values, got 65`。
- 缺失默认每次返回 `(int[])defaultValue.Clone()` / `(string[])defaultValue.Clone()`，不同 hash 的实例不共享默认数组；authored 解析每次分配新数组。**明确限制**：`int[]`/`string[]` 属性类型本身可变，缓存的共享实例暴露数组引用，调用方若不遵守“只读配置”约定仍可改元素；深度不可变需未来 `IReadOnlyList<T>`/`ImmutableArray<T>` 形态。当前不声称数组深度不可变。
- **收紧的边界**：`string?`、`int[]?`、`string?[]` 等 nullable 引用类型标注现在显式 OREO008 拒绝（此前 `string?` 会被当作 `string` 接受）；`double[]`、`int?[]`、`int[,]`、`List<int>`、`double?` 等仍 OREO008。不支持结构体、字典、其它集合、引号/转义/自定义分隔符、嵌套列表。

### 1.4 生成器诊断

负向工程 `artifacts/typedini-expand-r62/negative-diag/`：`dotnet build … -c Release` 按预期 **exit 1**，**31 个唯一错误**（MSBuild 控制台对每条重复打印两次，`generator-diagnostics-unique.txt` 去重后 31 行）：OREO008×9（DoubleArray、NullableIntArray、RankTwoArray、GenericList、NullableString、NullableArray、NullableStringItems、ArrayField、MutableNullable）、OREO009×21（flags 默认 3、nullable 默认/范围 8、集合字符串默认/选项 7、数组常量默认 3：WrongElementArray/NullStringElement/LongElementArray）、OREO010×1；**0 个 CS 错误**，合法对照类（含 `ValidConstInts`/`ValidConstStrings`）不产生诊断。文件 `generator-diagnostics.txt`（原始构建输出）、`generator-diagnostics-unique.txt`。

## 2. 缓存 / rules epoch / hot reload

### 2.1 引擎事实与边界

- 侦察 `Oreo/src/sim/ext_native.rs`：loaded runtimes 在进程内保持加载（“shutdown is left to process teardown (no unload/hot reload)”）；引擎无通用 rules 文件热切换 API，`CURRENT_RULES` 每次 hook world guard 指向当前 rules。本代理未改引擎/Rust；epoch-r62 并行加入了 process-wide scenario epoch 与 optional `oreo_ext_on_scenario_epoch` 导出（fresh `begin_scenario_epoch` unflagged；`restore_scenario_state` 使用高位 `RestoreFlag`），并在 app 新局/快照 load 路径接线。
- 最安全可落地的机制：SDK 显式失效 API + scenario/rules epoch 入口；生成 runtime 在 Host 重置与 shutdown 路径调用；缓存条目带 scenario epoch 标签与 raw 抄本。**true rules hot reload 仍需 Host/引擎在规则切换点发出 fresh（unflagged）epoch 或调用 `InvalidateAll()`；本代理不声称自动检测规则文件变化。**

### 2.2 SDK API（`extensions/src/Oreo.Extensions.Sdk/TypeExtension.cs`）

| API | 语义 |
|---|---|
| `OreoTypeExtensionRegistry.Clear()`（既有） | shutdown/runtime 销毁：清空各注册类型缓存 + 描述符；下一次读取需重新 `Register`。现在也递增 `Epoch`。 |
| `OreoTypeExtensionRegistry.InvalidateAll()`（新） | 立即清空所有已注册类型的缓存实例（下次读取强制新建，即使 raw 值未变），**保留下**注册与描述符（无需重新 Register）；递增 `Epoch`。可重复调用，线程安全。 |
| `OreoTypeExtensionRegistry.OnScenarioEpoch(ulong epoch)`（新，fresh epoch 由 epoch-r62 生成重置导出调用） | `epoch == 0` 或 `epoch <= ScenarioEpoch` 为 no-op；更大 epoch 记录 `ScenarioEpoch`、递增 `Epoch`，保留注册/描述符；不立即丢弃条目，但旧 epoch 条目不会直接返回：下一次读取重读全部 Host raw 值并重建实例，raw 抄本（顺序+内容，null=missing）完全相同时返回原实例并更新 epoch 标签（same-match restore/相同规则保持引用身份），任一改变则替换新实例；解析失败移除旧条目、不缓存，修正后可恢复。 |
| `OreoTypeExtensionRegistry.Epoch`（long，新） | 每次 `InvalidateAll`/`OnScenarioEpoch` 生效/`Clear` 递增的 managed 观测计数；不入模拟 state hash/OEX1。 |
| `OreoTypeExtensionRegistry.ScenarioEpoch`（ulong，新） | 最近一次被接受的非零 scenario epoch；初始 0；stale/equal/0 不改变。 |
| 既有 `Register<T>`/`Dispose`/`Describe<T>` | 相同注册幂等；冲突仍抛错；`Describe<T>()` 在 `InvalidateAll`/`OnScenarioEpoch` 后仍返回同一描述符；`Clear` 后为 null。 |

- 缓存键仍为 `(ObjectCategory, typeNameHash)`；同 hash 共享同一实例、不同 hash 不共享、失败不缓存、旧实例已交给调用方后不被改写等既有语义不变。
- 并发：`OnScenarioEpoch` 在 registry 锁内比较/更新 epoch，随后递增 managed `Epoch`（不再遍历清缓存）；各 slot 在自己的 `Gate` 内读取当前 scenario epoch 与缓存条目，epoch 不同则做 raw 重验；`InvalidateAll` 先递增 managed `Epoch` 再清各 slot；`Clear` 清缓存+描述符。锁序无反向嵌套。
- 生成 runtime 集成：epoch-r62 在 `OreoExtensionGenerator.cs` 的 `OreoExtOnScenarioEpoch(ulong epoch)` 中解析 `RestoreFlag = 1<<63`：OEXT/auto 在 restore 与 fresh 都重置；仅当 `!restore` 且 pack 含 `[OreoTypeExtension]` 时调用 `OreoTypeExtensionRegistry.OnScenarioEpoch(scenarioEpoch)`。既有 `OreoExtShutdown` 仍调用 `Clear()`。因此新引擎 + 新 pack：same-match restore 根本不触碰 typed registry；旧引擎（unflagged restore，如 test-flow 00:50 core exe）仍调用 typed registry，由本代理的 raw 重验保持同实例。**未改 HostApi/HostAbiVersion/结构大小/字段偏移，`abi_gen --check` PASS。**

### 2.3 probe 覆盖（`TypedIniProbe` 新 checks）

- `rules epoch invalidation…`：先读 MTNK-like 值 (`AuraRange=11, Tag=first, Enabled=no, Mode=Aggressive`) 与 advanced 值；修改 backing store 不失效时仍得到旧缓存（证明无隐式轮询）；`InvalidateAll()` 后 `Epoch+1`、描述符同一对象保留、旧实例保持旧值不变、两次读取得到新实例/新值（`AuraRange=77, Tag=second, Enabled=yes, Mode=Support`；advanced `Flags=Heavy, Levels=9, OptionalU=7`）；新实例再次命中缓存（Host 调用数不增）；第二次 `InvalidateAll` 再 +1 并重读。
- `scenario epoch revalidates raw values and preserves identity when rules are unchanged`（F7 新增）：首读后 `OnScenarioEpoch(base+1)` 且规则不变→下一次读取重读全部 9 个 key（3 present×2 + 6 missing×1 = 12 次 Host 调用），返回**同一引用**并重打标签；同 epoch 再读 0 次 Host 调用；改 `Tag` 后新 epoch→新实例/新值，仍 12 次读取；把 `AuraRange` 改为非法 `999` 后新 epoch→抛范围错误并丢弃旧条目，修正为 22 后同 epoch 恢复得到新实例。
- `scenario epoch reset…`：`OnScenarioEpoch(0)` no-op（ScenarioEpoch/Epoch/缓存不变）；`nextScenario = ScenarioEpoch+1` 且 raw 改变→新实例/新值；equal/older epoch no-op 且不回退 ScenarioEpoch；更大 epoch 再次改变并读到 99；描述符/keys 保留。初始 ScenarioEpoch=0，由前序检查推进。
- `Clear…`：`Clear()` 递增 Epoch、描述符变 null、读未注册抛 `InvalidOperationException`（“not registered”），重新 `Register` 不改变 Epoch，但下一次读按当前 backing store 新值 `44` 创建新实例。
- 失败不缓存既有覆盖仍在；真实引擎触发（`oreo_ext_on_scenario_epoch`）由 epoch-r62 harness 与 targeted Rust typed-INI 测试覆盖。

### 2.4 F7 回归：NativeAOT `typed_ini_type_extensions_roundtrip` replay tick 3 失败与修复

- **现象（自然 full run，00:50 core exe）**：NativeAOT `typed_ini_type_extensions_roundtrip` 在 replay tick 3（MTNK→HTNK conversion）报错 `expected +4840, got +3004000 (cumulative 3015186)`；CoreCLR counterpart 同期 PASS。
- **根因**：R62 生成的 NativeAOT pack 已导出 `oreo_ext_on_scenario_epoch`；`GameSnapshot::load_validated` 恢复 tick-2 快照时触发 `restore_scenario_state`，旧引擎把该通知以 unflagged epoch 发给 pack；pack reset 调用 `OreoTypeExtensionRegistry.OnScenarioEpoch`，旧实现立即清空 typed cache；`TypedIniDemo` 的 `TypedIniConsumerComponent._configByHash` 是私有审计字典（非 `[SaveField]`），仍保存原运行实例引用，下一次 `TypeExt` 返回新实例→3 个对象各付 1,000,000 ViolationMarker + 4 个错误对象各 1,000 ErrorMarker = 3,004,000（与观测完全吻合）。当时 CoreCLR manifest 使用的 `extensions/samples/bridge/oreo_coreclr_bridge.dll` 是 18:10 旧 bridge，不转发 epoch，故 CoreCLR 侥幸 PASS。
- **修复（纯 C#，无 Rust 改动/未弱化 Rust 断言）**：
  1. `TypeExtension.cs`：`OnScenarioEpoch` 改为延迟重验——旧 epoch 条目不被直接信任；下一读重读全部 Host raw 值并重建；raw 抄本逐项（含 null=missing）完全一致则返回同一缓存实例（重打 epoch 标签）；任一变化则替换；解析抛错则移除旧条目且不缓存。`InvalidateAll`/`Clear` 仍立即强制失效。
  2. `TypedIniDemo/TypedIniConsumerComponent.cs`：还原点 epoch 改变时清空私有 `_configByHash`/`_errorMessageByHash` 审计内存（identity 契约按 epoch 生效）；同一 epoch 内仍严格检查同 hash 同引用、异 hash 不同引用、两入口同实例、错误消息重复一致。
  3. epoch-r62 同时加入 `RestoreFlag=1<<63`：新引擎 restore 发 flagged epoch，生成 reset 跳过 typed 调用（只重置 OEXT/auto）；fresh unflagged 仍走 typed registry。新旧引擎/新旧 bridge 下两种路径均兼容。
- **验证**：test-flow 固定 core exe（00:50，`10763F3A…`，旧 unflagged restore）上，用最终 pack：NativeAOT **1 passed / 0 failed**（0.64s，`artifacts/typedini-expand-r62/fix-f7-native-test.log`），CoreCLR **1 passed / 0 failed**（0.72s，`fix-f7-coreclr-test.log`）。`TypedIniProbe` 最终 **24/24**。test-flow 早期复测（epoch-aware consumer + 旧即时清缓存 SDK）也曾 isolated PASS（`artifacts/testflow-r62/probes/typedini-native-retest.log`）；最终冻结版本的完整 natural `test-engine.ps1 -Full` 由 test-flow 执行并报告。

## 3. 真实客户端逐值 typed 探针

### 3.1 新样例与 pack

- `extensions/samples/TypedIniClientProbe/RealClientTypeExt.cs`：`[OreoTypeExtension(Owner=Techno)] RealClientTypeExt`（16 个 `[OreoIni]` 属性，覆盖缺失默认与零售 `[MTNK]` authored 值），以及 `InvalidValueProbeExt`（`[OreoIni("Armor", Default=0)] int Armor`，零售 MTNK `Armor=heavy` 必失败）。
- `extensions/samples/TypedIniClientProbe/TypedIniClientProbeComponent.cs`：`[OreoExtension(Id="demo.typedini.clientprobe", Version="1.0.0", Schema=1)]` + `[OreoGlobal(OreoAbi.HookFrameEnd)]`；`OnRegister` 输出一条 register 行；`OnFrame` 每帧读 `ctx.TypeExt<RealClientTypeExt>(Techno, 0xef1b93af2dc8a34f)`（MTNK 的 FNV-1a 64 type hash，与引擎 `type_name_hash` 一致），校验引用缓存稳定；每帧调用 `InvalidValueProbeExt` 捕获并校验结构化异常；frames **1/60/120/180** 输出 16 条 value 行 + expected-error 行；frame 180 输出 summary。无 credits/写入/`[SaveField]`；仅 `context.Log` 输出 `[TYPEDINI-PROBE]` ASCII 行（日志时间戳由客户端加，探针自身行不含时间）。
- `extensions/samples/Pack.TypedIniClientProbe/Pack.TypedIniClientProbe.csproj`：NativeAOT `nativeaot-component` pack。**真实客户端证据采集时**的产物为 1,351,680 B、sha256 `deaae526d785392226b5906acb88bb13c823ec8742b70c05ba12873467905f88`（manifest `46df4898…dc87c`）；之后为 F7 修复改了 SDK registry 重验并重新 publish，**最终冻结产物**为 1,351,168 B、mtime 00:56:46、sha256 `c06be657f309273b3057791d808f32cbddcb889790341a8ea063cc968e1a820e`。单场景真实客户端行为未变，但最终二进制未再次真机 launch（冻结窗口避免与 test-flow/ui 冲突）；如需严格“最终二进制真机”证据，lead 可在之后单独重跑 `typed-ini-client-probe.ps1 -Build`。

### 3.2 零售 MTNK 真实逐值结果（两套独立 fresh 运行 + 控制组）

真实客户端 exe：`I:\vera\Oreo\target\debug\vera20k.exe`，**142,787,584 B，mtime 2026-12-20T23:27:58.5082049+08:00，sha256 `6fc4d374fe3be2ae3600cc4744314b350a22d88134055a2d0f00802988bcc235`**（由 peer 在 R62 重建；R61 的 `f4cb7a17…d7287` 已被覆盖，仅历史）。脚本默认 pin 已更新为 `6fc4d374…c235`，传 `-ExpectedExeSha256 ''` 可接受记录但不 pin 的新 exe。启动参数固定 `-SPAWN -NOAUDIO`，环境 `VERA20K_SPAWN_HIDDEN_WINDOW=1`、`VERA20K_SPAWN_LEAVE_AT_FRAME=180`，`OREO_NATIVE_EXTENSIONS*`/`OREO_EXT_BACKEND`/CoreCLR 变量清除；control 目录无 `Mods`，mod/mod2 通过 `.\Mods\TypedIniClientProbe\extensions\manifest.json` 自动发现（不设 `OREO_NATIVE_EXTENSIONS*`）。每套日志均断言无音频标记 `AudioIndex: loaded`/`SFX output buffer:`/`Music track not found:`，且含 `GPU initialized:`、`CnCNet offline skirmish:`、`VERA20k shut down cleanly`；exit 0，180 帧，replay last tick 180。

| 属性 | kind | 预期 = 实际（frames 1,60,120,180） | 来源 |
|---|---|---|---|
| `AuraRange` | int | 5 | 自定义键缺失→Default |
| `Strength` | int | 300 | 零售 authored |
| `Sight` | int | 8 | 零售 authored |
| `Crusher` | bool | true | 零售 `Crusher=yes` |
| `Accelerates` | bool | false | 零售 `Accelerates=false`（覆盖 Default=true） |
| `ImmuneToVeins` | nullable-bool | true | 零售 `ImmuneToVeins=yes` |
| `MovementZone` | enum | Normal | 零售 `MovementZone=Normal` |
| `VehicleCategory` | nullable-enum | AFV | 零售 `Category=AFV` |
| `Name` | string | `Grizzly Battle Tank` | 零售 authored（含空格原样） |
| `VeteranAbilities` | flags | 15 | 零售 `STRONGER,FIREPOWER,SIGHT,FASTER` 逗号组合（Stronger|Firepower|Sight|Faster） |
| `Owners` | string-array | `British|French|Germans|Americans|Alliance` | 零售 `Owner=…` 逗号列表 |
| `AuraTags` | string-array | `alpha|beta` | 自定义缺失→Default `"alpha,beta"` |
| `Costs` | int-array | `700` | 零售 `Cost=700` 单值→单项 int[] |
| `AuraLevels` | int-array | `(empty)` | 自定义缺失→空数组 |
| `AuraShield` | nullable-int | `null` | 自定义缺失→null |
| `TechLevel` | nullable-int | `2` | 零售 `TechLevel=2` 覆盖 Default=9 |

- **fail-closed**：`InvalidValueProbeExt.Armor` 每次读取均抛 `OreoTypeExtensionException`，结构化字段校验通过（`ExtensionType`、`ExtensionId=TypedIniClientProbe.InvalidValueProbeExt`、Category Techno、hash、Key=`Armor`、RawValue=`heavy`、Reason=`expected a decimal Int32 (invariant culture)`），帧 1/60/120/180 expected-error 行 `repeat_same=true ok=true`；该帧 180 累计 `invalid_reads=180 invalid_ok=true`。没有默认回落或缓存“成功”。
- **缓存/计数**：summary `frame=180 observed_frames=180 value_checks=64 value_failures=0 cache_identity_ok=true invalid_reads=180 invalid_ok=true`；两套 mod 运行的 70 行归一化传输（register 1 + value 64 + expected-error 4 + summary 1）逐行完全一致，sha256 `a37eadddec0f3949905280ce021a745e2e33716903f7a0d854ef2b9c183aa82c`。`probe-lines-mod.txt` 保存 70 行。
- **control**：无 pack 日志 `[TYPEDINI-PROBE]` 0 行、不出现 `oreo_ext`/`loaded oreo-pack`/`native extension manifest`；exit0/180帧/clean/muted。最终运行日志大小：control 84,825 B、mod 97,386 B、mod2 97,601 B（日志字节数在 fresh 启动间可有少量缓冲/时序差异；归一化探测行提取后逐行一致）。
- **final state hash**：control `144049588925382650`；mod `15973673867785956862`；mod2 `15973673867785956862`。**探测 pack 改变了最终 hash**（runtime/组件 presence/状态 envelope 的引擎行为；探针本身只读 Host IniValue 与 Log，不写 credits/字段），因此本探针不是“对 hash 不可见”的；如实记录 `hashChangedByProbePack=true`，并因此 `--replay-verify` 可区分 pack 是否匹配。
- **`--replay-verify` 矩阵**（CLI env 仅 `OREO_NATIVE_EXTENSIONS=<installed pack>`，不启动 GUI）：
  - `control-noext`：exit 0，final_state_hash `144049588925382650`
  - `control-with-ext`：exit 1，`reconstructed replay startup hash differs`（recorded `0xfa003e9624c4d53a`, reconstructed `0x7a2b8166d0fba54b`）
  - `mod-with-ext`：exit 0，final_state_hash `15973673867785956862`
  - `mod-noext`：exit 1，`reconstructed replay startup hash differs`（反向）
  - `mod2-with-ext`：exit 0，final_state_hash `15973673867785956862`
- 证据：`artifacts/typedini-expand-r62/typed-ini-client-probe.log`（脚本 stdout/stderr，`RESULT: PASS …`）、`artifacts/typedini-expand-r62/work-client/summary.json`、`work-client/{control,mod,mod2}/logs/ra2.log`、`work-client/runs/*.stdout.txt|stderr.txt`、`work-client/cli/*.stdout.txt|stderr.txt`、`probe-lines-mod.txt`。脚本验收行数/断言：`PASS load…`, `PASS deterministic…`, `PASS per-value typed reads: 64 value assertions…`, `PASS fail-closed…`, `PASS cache+repeat…`, `PASS replay-verify matrix…`, `RESULT: PASS real client per-value typed INI probe (ticks=180)`（exit 0）。

### 3.3 脚本 `typed-ini-client-probe.ps1`

- PS5.1 兼容（`powershell.exe -NoProfile -ExecutionPolicy Bypass -File I:\vera\typed-ini-client-probe.ps1`；可选 `-Build` publish pack；`-WorkDir` 默认 `artifacts\typedini-expand-r62\work-client`；`-ExePath`、`-Ra2Dir`、`-Ticks`（≥180）、`-ExpectedExeSha256`、`-TimeoutSeconds`）。
- 仅写 `-WorkDir` 下自有 control/mod/mod2/mapgen/cli/runs（开始前只删除这些子目录）；生成随机地图用 `--generate-map --sed … --output … --no-mod`；不修改零售目录/checkout；只启动并超时终止自己创建的 PID；不调用 CUA/输入自动化。
- 失败时抛错并写 `summary.json`（`ok=false,error=…`），exit 1；control 若不慎出现扩展/probe 行立即失败；音频标记、缺少生命周期标记、非 0 exit、帧数/last tick 不为 180、hash 不稳定、值不匹配、缺失/多余 probe 行、非预期 probe 行、replay 矩阵不符均 fail-closed。
- 探针 pack 未加入 `fast-csharp.ps1` 固定清单（其为 4+2 packs 子集循环）；已仅向 `build-and-test.ps1` publish 列表加一行 `'Pack.TypedIniClientProbe'`，未改其测试/计数逻辑。

## 4. 验证记录（最终代码）

| 项目 | 命令/方式 | 结果 | 日志 |
|---|---|---|---|
| Managed probe（原 13 + 新 11） | `dotnet extensions\samples\TypedIniProbe\bin\Release\net10.0\TypedIniProbe.dll`（构建自冻结 SDK/generator） | **24 passed, 0 failed / TYPED INI PROBE OK**，exit 0 | `artifacts/typedini-expand-r62/typed-ini-probe.txt`, `build-typediniprobe.log` |
| 生成器负向诊断 | `dotnet build artifacts\typedini-expand-r62\negative-diag\NegativeDiagR62.csproj -c Release --nologo` | 预期 exit 1；**31 unique OREO**（008×9、009×21、010×1），**0 CS** | `generator-diagnostics.txt`, `generator-diagnostics-unique.txt` |
| 旧 C# harnesses（重建于新 SDK） | `dotnet build` 各 csproj `-c Release` 后 `dotnet <tests>.dll`：`artifacts\qa-f1-r59\csharp-tests\QaF1R59Tests.csproj`、`artifacts\qa-minor-r58\csharp-tests\QaMinorR58Tests.csproj`、`artifacts\objext-fix-r57\csharp-host-tests\ObjExtHostTests.csproj` | qa-f1 **94/94**、qa-minor **98/98**、objext **305/305**；均 exit 0 | `run-qa-f1-r59.log`, `run-qa-minor-r58.log`, `run-objext-fix-r57.log`, `build-*.log` |
| 新 pack publish（冻结，F7 后） | `dotnet publish extensions\samples\Pack.TypedIniClientProbe\Pack.TypedIniClientProbe.csproj -c Release -r win-x64 --nologo` | exit 0；00:56:46；1,351,168 B sha256 `c06be657…820e`（真实客户端 launch 采集时用前版 `deaae526…5f88`，见 §3.1） | `fix-f7-rebuild-final.log` |
| TypedIni packs（冻结，最终 SDK + epoch-r62 flagged generator） | `dotnet publish …\Pack.TypedIni\Pack.TypedIni.csproj -c Release -r win-x64`; `dotnet build …\Pack.CoreClr.TypedIni\Pack.CoreClr.TypedIni.csproj -c Release` | 全 exit 0；NativeAOT `OreoPack.TypedIni.dll` 00:56:38 1,351,168 B sha256 `e927933e27135e8edec7cbe7546e14de6b6b83ece60b02718ad3f7034e17b306`；CoreCLR `OreoPack.CoreClr.TypedIni.dll` 00:56:39 20,992 B sha256 `327834a6b9c6fb458eb64183c5678cf9cdf30f61c573ead8d14722cd47c4d686`；`TypedIniDemo.dll` 00:56:05 11,264 B sha256 `375fcd231aa9a83fae3332f9c602e69dc33f172890abf88e57b5f1e4f7b08d56`；SDK 00:56:01 161,280 B sha256 `642fce371b72bb778b5241130c791178a8501a0fcc0f8e05b4855efc10be3499` | `fix-f7-rebuild-final.log` |
| **F7 targeted Rust real-frame typed-INI（固定 core exe 00:50）** | `OREO_EXT_TEST_TYPED_INI=…\Pack.TypedIni\…\publish\OreoPack.TypedIni.dll` + `vera20k_core-c3c804f0f01831bf.exe sim::ext_native::tests::typed_ini_type_extensions_roundtrip --exact`；CoreCLR 对应 manifest `extensions\samples\manifest.coreclr.typedini.json` + `…_coreclr --exact` | NativeAOT **1 passed / 0 failed**（0.64s，exit 0）；CoreCLR **1 passed / 0 failed**（0.72s，exit 0） | `artifacts/typedini-expand-r62/fix-f7-native-test.log`, `fix-f7-coreclr-test.log` |
| 真实客户端逐值探针（证据 run，前版 pack `deaae526…`） | `powershell.exe -NoProfile -ExecutionPolicy Bypass -File I:\vera\typed-ini-client-probe.ps1 -TimeoutSeconds 150`（3 次 GUI launch `-SPAWN -NOAUDIO` hidden + 5 次 CLI replay-verify） | **exit 0 / RESULT PASS**；control typed=0；mod/mod2 70 行一致；64/64 值；180/180 fail-closed 一致；replay 矩阵全 PASS（最终 pack `c06be657…` 未再次真机 launch，见 §3.1） | `typed-ini-client-probe.log`, `work-client/summary.json`, `probe-lines-mod.txt` |
| ABI/append-only 检查 | `python tools\abi_gen\abi_gen.py --check` | exit 0：`generated C#/Rust ABI files match schema; append-only lock OK` | `abi-gen-check.log` |
| C# fast loop（子集，F7 冻结前） | `powershell.exe -NoProfile -ExecutionPolicy Bypass -File I:\vera\fast-csharp.ps1 -Quick -Tag typedini-r62-final`；早先 `-Tag typedini-r62` | 当时 **5/5 stages PASS**（TypedIni 23 checks、UiHeadless 116），4.09s；F7 最终 SDK 改后由 test-flow 冻结后跑 AllPacks/自然 full run 复验 | `fast-csharp-quick.log`, `artifacts/fastloop-r61/typedini-r62-final-summary.txt` |

**未由本代理执行/未声称**：

- 本代理未端到端跑完整 `build-and-test.ps1` 或 `test-engine.ps1 -Full`；F7 冻结后由 test-flow 执行 fast-csharp AllPacks 同步与 natural full run（其最终报告为准）。本代理运行了 targeted NativeAOT/CoreCLR typed-INI Rust tests（均 PASS，见上表）。
- 旧 harnesses（qa-f1 94/94、qa-minor 98/98、objext 305/305）重建/运行于 F7 最终 `OnScenarioEpoch` 延迟重验微调之前；`Clear`/`InvalidateAll`/cache 既有行为未变，最终 SDK 的完整复跑由 test-flow full run 覆盖。
- epoch-r62 的 C# epoch harness（其最终 SDK 构建，flagged restore）44/44 + control 12/12 PASS（epoch-r62 报告）；其 pack 无 `[OreoTypeExtension]`，typed 语义由本代理 managed probe + targeted NativeAOT/CoreCLR Rust tests 覆盖。
- 未测 CoreCLR 版本的 `TypedIniClientProbe` pack（新 real-client probe 仅 NativeAOT）；未测 RealClientTypeExt 在 Anim/Bullet/SuperWeapon 类别；真实客户端仅 MTNK、单场景、180 帧、1 人类+1 AI、离线、debug exe、隐藏窗口、单 pack；未做像素/CUA。

## 5. 文件变更清单

本代理直接修改/新增：

- 改：`extensions/src/Oreo.Extensions.Sdk/TypeExtension.cs`（`InvalidateAll`/`OnScenarioEpoch`/`Epoch`/`ScenarioEpoch`；F7：延迟 raw 重验 + 相同 raw 抄本保持实例/改变才替换、失败丢旧条目不缓存；`OreoTypeExtensionReadLog` raw 抄本；`ReadFlags`/nullable/array readers；既有 API 保留）
- 改：`extensions/samples/TypedIniDemo/TypedIniConsumerComponent.cs`（F7：epoch 改变时清空私有 identity/error 审计字典；同一 epoch 内仍严格检查引用身份/错误消息；pays/ledger 逻辑未改）
- 改：`extensions/src/Oreo.Extensions.Generators/TypeExtensionGenerator.cs`（新 kind、flags/nullable/array 解析/默认/诊断、`string?`/`int[]?`/`string?[]` 收紧）
- 改：`extensions/samples/TypedIniProbe/ProbeExtensions.cs`（新增 probe-only `AuraFlags`、`DutyFlags`、`PatrolMode`、`ProbeAdvancedExt`；既有类型未改）
- 改：`extensions/samples/TypedIniProbe/Program.cs`（注册 advanced、辅助断言、11 个新 check 含 F7 epoch 重验保持身份；原 13 个 check 保留）
- 改：`build-and-test.ps1`（仅 publish 循环加入 `'Pack.TypedIniClientProbe'` 一项）
- 新：`extensions/samples/TypedIniClientProbe/{TypedIniClientProbe.csproj,RealClientTypeExt.cs,TypedIniClientProbeComponent.cs}`
- 新：`extensions/samples/Pack.TypedIniClientProbe/Pack.TypedIniClientProbe.csproj`
- 新：`typed-ini-client-probe.ps1`
- 新：`docs/acceptance-history/typedini-expand-r62-2026-12-20.md`（本文）
- 新（ignored artifacts）：`artifacts/typedini-expand-r62/**`；另有运行产物 `artifacts/fastloop-r61/typedini-r62-final-*`、既有 harness 的 `artifacts/qa-f1-r59/csharp-tests/bin|obj`、`artifacts/qa-minor-r58/csharp-tests/bin|obj`、`artifacts/objext-fix-r57/csharp-host-tests/bin|obj` 被重建。
- 共享但非本代理改动（供 lead 合并审阅）：`extensions/src/Oreo.Extensions.Generators/OreoExtensionGenerator.cs`（epoch-r62 重置导出，调用本代理 `OnScenarioEpoch`）、`ObjectExtensionGenerator.cs`/`ObjectExtension.cs`/`AutoScriptHost.cs`/`ObjectFieldCodec.cs`（objext-expand-r62）、`ext-coreclr-bridge/src/lib.rs`（epoch）、`test-engine.ps1`（test-flow-r62）、`Oreo/src/app/frame.rs`、`Oreo/src/render/frame_readback.rs`（ui-capture/ui-input）等。本代理未回退/提交任何这些改动。

## 6. 残留边界/后续建议

1. **集合深度不可变 / QA F4 minor**：`int[]`/`string[]` 共享缓存实例暴露可变数组；mod 作者须按只读使用。数组字面量 `Default`（`new[] {…}`）尚未在生成期检查 64 上限，`string[]` 字面量未拒绝纯空白项（authored/raw string 默认完整校验）；后续在 generator 补 `MaxCollectionItems`/trim 校验并加负向用例。
2. **更多类型**：结构体、字典、其它集合/嵌套列表、`double[]` 等未支持；`string?` 等 nullable 引用标注明确拒绝（OREO008）；如需 nullable string 应定义新语义（缺失 null vs 空值不可区分）再实现。
3. **hot reload 真实调用点/epoch 语义**：`InvalidateAll()` 立即强制下读新建实例；`OnScenarioEpoch(newEpoch)` 延迟重验并在 raw 完全相同（same-match restore/规则未变）时保留同一实例，raw 改变（规则热更新/新局不同规则）时替换，解析失败丢旧条目。引擎 fresh/restore 区分由 epoch-r62 的 `RestoreFlag` 实现（restore flagged 不调用 typed registry；fresh unflagged 调用）。规则文件热切换仍需 Host 在切换点发 fresh epoch 或调用 `InvalidateAll`；同一 runtime 无任何通知时缓存仍返回旧值（probe 断言），不自动感知文件变化。
4. **真实客户端探针范围**：单 MTNK 类型、单 pack、NativeAOT、debug exe、隐藏 180 帧离线；探测 pack 因 runtime/状态 envelope 改变 final state hash（非 hash-invisible）。未测多 mod/其它类别/CoreCLR/长局/真实输入/存档。F7 后最终 `Pack.TypedIniClientProbe.dll`（`c06be657…`）未经真机重跑，真机证据对应前版 `deaae526…`（仅 SDK registry 重验差异，单场景行为一致）。
5. **完整验证**：test-flow 冻结后运行 fast-csharp AllPacks 同步和 natural `test-engine.ps1 -Full`；本代理 targeted 双后端 PASS + 24/24 probe + F7 根因/修复记录在 §2.4。lead 最终提交前请以 test-flow 最终日志与 hash 为准。

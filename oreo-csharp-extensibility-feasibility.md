# Oreo / VERA20K 的 C# 扩展能力与长期可扩展性调研

> 调研时间：2026-12-15  
> 对象：`ppap11404/Oreo`（基于 `vera2mod20k` 的 VERA20K 分支，commit `6be0668`，版本 `0.4.7`）  
> 本地对照：`F:\work\DP-Extension\DPExtension-Dionysus`（DP/Dionysus 扩展）  
> 说明：仓库原 `git clone` 在当前网络对 git 协议传输大 pack 时卡住，实际通过 GitHub API + raw 文件拉取了完整树与 `src/`、`wasm-ext/`、`docs/` 等关键源码到 `I:\vera\Oreo` 供静态分析；未在本地完整编译引擎（本机未安装 Rust 工具链）。  
> **修订说明**：第二轮按“只需行为等价、不要求 1:1 移植；官方 wasm 限制不可接受；每平台分别编译可接受；用源生成器解决无动态加载/胶水代码”的前提重做评估，结论更新见文末 [第 10 节](#10-第二轮修订c-原生扩展层作为主路线)。

---

## 1. 结论速览

| 问题 | 结论 |
|---|---|
| 用 C#（NativeAOT）直接写成官方 `rules.wasm` / `ui.wasm` 扩展模块？ | **当前不可行**。官方模块是严格受限的 core Wasm ABI：只允许导入 `vera:sim@1.0` / `vera:client@1.0`，禁止 WASI/env，禁止 `start` 段，模块 ≤ 8 MiB、mod 内存 ≤ 32 MiB、禁止 SIMD/引用类型/GC/异常/线程，且模块线性内存 + 全局量必须可快照、可哈希。当前 .NET SDK（含 .NET 10/11 NativeAOT）不支持 `wasm32-unknown-unknown` 的 AOT；只有实验性的 WASI workload，而 WASI 与当前 ABI/沙箱不兼容。C# 运行时本身的 GC、异常、WASI 依赖、体积和状态模型也不满足这些限制。 |
| 官方 wasm 扩展的性能是否够好？ | **对事件驱动、脚本化的玩法逻辑是可行的**；它用 Wasmtime/Cranelift 原生编译（Windows/Linux；macOS 硬化运行时使用 Pulley 解释器），有操作数计量和每帧预算。absent 时零开销，事件只对已绑定对象触发，支持批量读取、分页查询、决策点同步回调。**不适合**每帧遍历 2 万单位、每单位多属性读写的重型逻辑；这类应继续由引擎原生实现，或提供批量/声明式 API。 |
| 另外实现一套“类 DLL”的 C# 原生插件？ | **技术上可行**，但需要一次性的引擎扩展宿主改造，且不是零成本。用 C# NativeAOT 编译出 native DLL（本机 .NET 10 win-x64 实测最小共享库 842.5 KB，可导出 `UnmanagedCallersOnly` 符号），由引擎通过 C ABI 加载。问题是它**没有沙箱**、需要每平台/RID 预编译、无法在浏览器运行、存档/哈希/回放/联机同步都要额外约定，而且**没有动态加载任意托管程序集的能力**。可以作为可信/离线/高级 mod 后端，不建议作为默认 mod 格式。 |
| C# 能否彻底替代引擎改动、实现 Phobos 式侵入功能？ | **不能完全替代**。C#（无论是 wasm 还是 native 插件）只能通过引擎暴露的扩展 API 改变游戏；真正新的引擎机制（新的对象字段、寻路、渲染、逐帧更新、物理/命中流程、存档格式等）仍然要么改引擎，要么由引擎新增**通用的**事件/决策/属性/动作扩展点。能避免的是“每个 Phobos 功能都在引擎里写一遍”，不是“永远不碰引擎”。 |
| 推荐路线 | **原始推荐（基于“保持官方沙箱/可移植”）**：官方 wasm 模块 + 通用 API；C# 可选原生后端。**第二轮修订后（用户明确要自由扩展、接受每平台编译和源生成器）**：以 **C# NativeAOT 原生扩展层** 作为自有/可信功能的主路线，静态链接或单扩展包优先，官方 wasm 保留作浏览器/不可信 mod 的兜底；详见第 10 节。 |
| DP 移植 | DP 是面向原版 `gamemd.exe` 的**内存 Hook 型** C# 框架（约 610 个 `.cs`、189+ 处 `[Hook]`、YRpp 约 396 处硬编码地址、SharpDX 67 处、BinaryFormatter 12 处）。不能 1:1 移植，必须按 VERA20K 的扩展 API 重写；其中 UI/FX/自定义绘制和直接内存读写部分在当前 API 下能力不足。 |

---

## 2. 调研对象与关键事实

### 2.1 仓库与源码规模

- Oreo 是建立在 VERA20K 上的 Rust 重写引擎（Yuri's Revenge 兼容），不是原版 `gamemd.exe` 的补丁。
- 源码 `src/` 下约 **3,242 个 `.rs` 文件、约 207 万行**（本次抓取统计）。
- 工作区成员包含 `wasm-ext`（RFC 0001 沙箱 crate）以及游戏客户端、GUI、网络 relay 等。
- 引擎内已有大量 Ares/Phobos 兼容逻辑**原生编译进引擎**，不需要 DLL，也没有 `phobos` Cargo feature；文档明确说不会加载 Phobos DLL（[phobos.md](I:/vera/Oreo/docs/en/phobos.md)）。
- `modding.md` 明确写着：不能加载 DLL、Syringe 或修改 `gamemd.exe`；mod 只能通过数据文件和 Wasm 模块增加行为（[modding.md](I:/vera/Oreo/docs/en/modding.md)）。
- RFC 0001 的 Non-goals 第一条就是：**Native plugins (`.dll`, `.so`) or anything loaded outside the sandbox**（[RFC 0001](I:/vera/Oreo/docs/en/rfcs/0001-wasm-extension-modules.md#L28-L35)）。

### 2.2 先区分 Oreo 里两个“Wasm”概念

1. **浏览器构建（`wasm` / `wasm-net` / `wasm-lan` feature）**：把整个引擎编译成 `wasm32-unknown-unknown`，在浏览器里运行。这是“引擎移植到浏览器”，不是扩展机制，也不是给 C# 用的扩展点（[wasm.md](I:/vera/Oreo/docs/en/wasm.md)）。
2. **运行时扩展模块（`rules.wasm` / `ui.wasm`，RFC 0001）**：mod 或地图携带的沙箱程序，通过 `vera:sim@1.0` / `vera:client@1.0` 接口访问游戏状态。它才是官方的“扩展”方式（[中文指南](I:/vera/Oreo/docs/zh-CN/wasm-modules/guide.md)）。

下面的“wasm 扩展”均指第 2 种。

### 2.3 官方 wasm 扩展模块的硬约束

来自 [指南](I:/vera/Oreo/docs/zh-CN/wasm-modules/guide.md#L24-L35)、[RFC 加载校验](I:/vera/Oreo/docs/en/rfcs/0001-wasm-extension-modules.md#L247-L257) 和 [wasm-ext 源码](I:/vera/Oreo/wasm-ext/src/module.rs#L593-L677)：

- 模块格式：core WebAssembly（不是 Component Model）。
- 允许的 Wasm 特性：MVP + mutable globals + sign extension + non-trapping float-to-int + multi-value + bulk memory（主要是 `memory.copy`/`memory.fill`）；**拒绝** SIMD、引用类型、GC、多内存、线程、64 位内存、异常处理、tail call 等。
- 导入限制：模拟模块**只能**导入 `vera:sim@1.0` 的函数（24 个左右），客户端模块只能导入 `vera:client@1.0`（21 个）；**禁止 WASI、env 等任何其它 import**。
- 禁止 `start` 段；生命周期导出为 `vera_init`、`on_rules`、`on_scenario_start`、`on_frame`、`on_events`、`on_decide`、`on_message`（客户端有 `client_init`/`client_on_start`/`client_on_render`/`client_on_events`）。
- 模块大小 ≤ 8 MiB；函数数 ≤ 20,000；单个函数体 ≤ 1 MiB；mod 模块内存 ≤ 32 MiB（地图 16 MiB），每个 “mod AI” 座位再加 8 MiB。
- 模块在加载时会被**字节码重写**：插入操作数/栈计量、调用深度限制、NaN 规范化，并且重写后把未导出的可变 global 也导出以便快照。
- 状态模型：`ModuleState` 只有**线性内存页 + mutable globals**；存档、状态哈希、多人同步校验都基于这些。模拟模块不能有 clock、host 熵或文件/网络访问；随机数来自模块专属随机流。
- 预算是核心运行时契约：mod 默认每帧 500,000 操作，地图默认 100,000；单次决策最多 20,000 操作；超预算/陷阱/非法调用会在所有机器同一帧停用该模块并继续比赛；超 backlog 也会停用。

### 2.4 扩展系统在引擎中的接入方式

- `wasm-ext` crate 只是沙箱和 ABI 定义：`SimHost` trait 定义宿主能力（get/get_many/set/modify/action/find/trigger/order/ini_register 等），`SimModuleOn<R: Runtime>` 负责校验、重写、调用、预算、状态与快照（[lib.rs](I:/vera/Oreo/wasm-ext/src/lib.rs)、[module.rs](I:/vera/Oreo/wasm-ext/src/module.rs)）。
- 游戏侧 `src/sim/ext_modules.rs` 实现 `Host`/`SimHost`，把调用转给各状态所有者；`src/sim/mod.rs` 里模块阶段挂在 Triggers 步骤末尾。`src/` 中 `ext_modules::` / `ExtModules` / `ModuleEvent` / `module_claims` 的引用约 **650 行、150 余个文件**（本次静态统计，含测试），覆盖战斗、生产、AI、移动、超武、UI、存档、哈希等。
- 运行时后端（[wasm-ext/Cargo.toml](I:/vera/Oreo/wasm-ext/Cargo.toml)）：
  - Windows/Linux 桌面：**Wasmtime + Cranelift**；
  - macOS 硬化运行时：Wasmtime 的 **Pulley** 字节码解释器（文档注释）；
  - 浏览器：浏览器自身 WebAssembly 引擎；
  - 独立 WASI 工具：`wasmi`。
- 由于所有调用点都集中通过 `ext_modules` 与 `SimHost`，**理论上可以把“模块后端”抽象出来**，让另一种实现（例如 C# 原生插件）复用同一套事件、修饰器、触发器、决策和属性语义，而不必改动大量 gameplay 代码。这是下面 C# 原生方案的基础，也是当前引擎里唯一比较自然的扩展宿主改造位置。

---

## 3. 问题 A：C# AOT 写官方 wasm 模块是否可行？

### 3.1 结论

**当前不可行（至少不是短期内可维护的方案）。**

### 3.2 实测与依据

本机环境：.NET SDK 11.0.101（含 10.0/11.0），已安装 VS 2022 C++ 构建工具。

- 用普通 C# 类库 + `<PublishAot>true</PublishAot>` + `<NativeLib>Shared</NativeLib>` 发布 `win-x64`：
  - 成功生成 native 共享库；
  - 最小库大小 **842.5 KB**；
  - `dumpbin /EXPORTS` 确认导出 `add`、`hash_state`（来自 `[UnmanagedCallersOnly]`）。
  - 说明“C# → NativeAOT native DLL”是可行的，而且性能/体积都可接受（不含大库时）。
- 同一工程尝试 `-r wasm32-unknown-unknown` 和 `-r wasm32-wasi`：
  - `error NETSDK1083: 无法识别指定的 RuntimeIdentifier`
  - `error NETSDK1203: 目标运行时标识符…不支持提前编译`
  - 即标准 .NET SDK 没有 `wasm32-unknown-unknown` 的 AOT 目标。
- `dotnet workload search wasi` 能看到 `wasi-experimental-net10` 等实验 workload，但：
  - 它是 WASI 目标，不是 `vera:sim` ABI；
  - 安装在本机因网络/进程取消而回滚，未完成；
  - 即使安装成功，WASI 模块会导入 `wasi_snapshot_preview1` 等宿主调用，而 Oreo 的加载器**明确拒绝任何非 `vera:*` 导入**（[module.rs](I:/vera/Oreo/wasm-ext/src/module.rs#L643-L660)）。
- 即使绕过工具链问题，C# 运行时落地到当前沙箱还有根本矛盾：
  1. **运行时导入**：GC、线程/时钟、异常、分配器、启动辅助通常需要 WASI/env 或额外内建导入；当前 ABI 不提供这些。
  2. **特性限制**：C# AOT 编译器（NativeAOT-LLVM 等）可能生成 SIMD、异常处理、引用类型、bulk memory 等允许列表之外的内容；Oreo 的加载器会在验证阶段直接拒绝。
  3. **状态快照**：当前存档/同步只保存线性内存页 + mutable globals。C# 的托管堆（GC 对象图）不在线性内存里，无法被自动序列化、哈希或回放；需要自己实现完整状态导出/导入，或把状态限制在 host 提供的内存中，等于重造一套运行时契约。
  4. **确定性与计量**：C# 的字符串哈希随机化、`Random`、`DateTime`、线程、终结器、GC 时序等都可能破坏 lockstep；引擎的“按原始 Wasm 指令计费、跨平台一致停用”的机制也不适用于原生 C# 指令。要在 C# 上重新实现等价计量非常困难。
  5. **体积**：一个带 GC/运行时的 C# wasm 运行时通常远超 8 MiB 的模块上限；地图嵌入还会受传输限制。
  6. **现有 SDK**：官方 Rust/TypeScript SDK 已移出本仓库到 `YuriPlanet/wasm-sdk`；没有 C# SDK。RFC 文字说“其它语言只要产出满足限制的 core Wasm 即可”，但这只是**接口层面开放**，不代表 .NET 工具链目前能产出合规模块。

### 3.3 如果一定要 C# 走 wasm，需要改什么？

需要至少同时做以下事情，风险和收益极不匹配：

- 扩展加载器以允许 WASI/自定义运行时导入；
- 放宽/重新设计 Wasm 特性白名单、内存和体积上限；
- 为 GC 堆/运行时状态设计快照、哈希和跨平台确定性；
- 为 C# 指令流设计等价操作计量，或放弃预算/沙箱；
- 维护一条实验性的 C# → Wasm AOT 工具链（NativeAOT-LLVM / WASI workload / 自研）。

这会**直接破坏 Oreo 当前扩展系统最核心的三个卖点：沙箱、确定性、存档/同步一致**，并且浏览器构建（浏览器自带 wasm 引擎）也很难兼容 .NET wasm 运行时。不推荐。

---

## 4. 问题 B：另外实现一套“类 DLL”的 C# 原生扩展

### 4.1 可行性

**技术上可行**，推荐定位为“可选的可信原生后端”，而不是替代官方 wasm 扩展。

最小 PoC 已验证：

- C# NativeAOT 共享库可生成；
- `[UnmanagedCallersOnly]` 导出可被 native 侧调用；
- 可直接使用普通 C ABI 传 `byte*`/`int`，不需要托管封送器。

### 4.2 最小改造点

不需要重写游戏逻辑；主要是在扩展宿主层：

1. 新增 `ext-native`（或类似）独立 crate / Cargo feature，默认不编译。
2. 把 `src/sim/ext_modules.rs` 里对 `SimModule` 的具体类型依赖抽象成后端（例如 `ExtBackend` / enum），保留现有的 `SimHost`、事件表、动作表、属性表、触发器、修饰器、变量、决策链、orders、INI 注册、存档/哈希逻辑。
3. 增加 C ABI 的宿主函数表：把 `SimHost` 的 `get`/`get_many`/`set`/`modify`/`action`/`find`/`trigger_*`/`order`/`rules_get`/`rules_set`/`ini_register`/`send_notify` 等暴露给 native 模块；插件通过 `[UnmanagedCallersOnly]` 导出生命周期函数（`vera_init`、`on_rules`、`on_frame`、`on_events`、`on_decide` 等）。
4. C# SDK：从引擎 API 表生成 C# 常量/结构体/包装器（目前表在 `wasm-ext` 和 RFC 附录里，还没有 WIT/单一机器可读源，需要先整理或生成）。
5. 状态契约（关键）：
   - 插件持久状态必须放在 host 拥有的内存区（例如由引擎分配一块固定字节缓冲区，插件用 arena/序列化把状态写进去），或者插件实现确定的 `export_state`/`import_state`/`state_hash`；
   - 存档保存插件二进制哈希、版本、状态缓冲区、globals；
   - 不允许隐藏的托管静态状态、Finalizer、线程、时钟、随机源进入模拟；
   - 所有跨 ABI 的异常必须在边界捕获并转成 status/fault，不能让 C# 异常穿过 FFI。
6. 加载策略：
   - NativeAOT 不能像 JIT 那样动态加载任意托管程序集；每个 mod 的 C# 代码需要**按目标 RID 预编译成 native 库**。多个 mod 会有多个独立 NativeAOT 运行时实例/库，需评估内存与地址空间开销。
   - 支持平台：Windows/Linux/macOS 桌面（x64/arm64，具体看 NativeAOT 支持）；**浏览器不可用**，移动端也不保证。
7. 安全策略：
   - native 插件是任意本机代码，可读进程内存、绕过任何规则、崩溃整个对局；
   - 官方 wasm 模块有沙箱、字节码校验、操作预算和跨端哈希；native 插件没有；
   - 联机模式建议：默认禁止或只允许房间显式开启；要求所有玩家相同插件二进制哈希；排行榜/公开房默认不启用。离线/单机/私人联机可作为 trusted mod。

### 4.3 性能

- NativeAOT 是 AOT 编译的原生代码，计算性能通常与 C++/Cranelift 同级别；简单 FFI 调用远快于解释器。
- 但性能瓶颈不只在插件代码，还在**跨 ABI 读写引擎状态的次数**。每帧对 20,000 单位逐个 `get`/`set` 仍可能成为瓶颈：
  - 需要批量接口（类似 `get_many`）和事件/脏标记驱动；
  - 不要提供“每对象每帧无脑回调”的默认路径；
  - 高频事件（Damage/Fire/Projectile/Command）只对绑定对象触发；
  - 插件内部避免 LINQ/装箱/临时对象，热路径用 struct/Span/池化缓冲；
  - 如果插件需要全量遍历，优先在引擎侧提供声明式修饰器/统计/聚合，而不是跨 ABI 循环。
- NativeAOT 没有 wasm 的操作预算兜底；一个写得差的插件可以直接拖慢帧或卡死，需要在引擎侧加每帧调用耗时/调用次数上限、超时/断连策略（进程内无法抢占，效果有限）。

### 4.4 C# 生态与 DP 的现实约束

- NativeAOT 不支持动态代码生成；反射受限；需要 trim/AOT 兼容的库；EF/序列化等常用库可能要 source generator。
- DP 代码大量依赖：
  - `BinaryFormatter` / 自定义 Surrogate（12 处）——.NET 现代版本已禁用/不推荐，且不适合确定性快照；
  - SharpDX（67 处）、WinForms/GDI（System.Drawing 等）——平台/渲染耦合，不能直接用；
  - 静态字段、单例、反射、`AppDomain`、运行时动态编译等——与多模组隔离/快照冲突；
  - 所有 Hook 都基于原版 `gamemd.exe` 的绝对地址与内存布局，VERA20K 是 Rust 重写，没有这些对象布局。
- 因此 DP 的移植不是“C# 编成 DLL 就能跑”，而是**把功能按 Oreo API 重新设计**。C# SDK 只解决语言和调用问题，不解决游戏语义映射问题。

---

## 5. 官方 wasm 扩展的性能与适用边界

### 5.1 已有数据（来自 Oreo 文档，仍是 preview/待冻结）

RFC 0.3.1 的性能设计和测量（[RFC 15](I:/vera/Oreo/docs/en/rfcs/0001-wasm-extension-modules.md#L1001-L1071)、[Open questions](I:/vera/Oreo/docs/en/rfcs/0001-wasm-extension-modules.md#L1111-L1140)）：

- 目标是在最慢平台约 **2 ms** 的操作预算；当前 preview 预算 mod 默认 500,000 ops/帧，地图 100,000。
- 浏览器 headless Chrome 测试（200,000 ops 的调用）：纯计算约 0.025 ms，调用约 0.045 ms，host call（get）约 0.22 ms；wasmi 2 则分别约 0.9 / 2.4 / 0.4 ms，后者未达目标。
- 原生 Apple M4 上，在 20,000 单位场景按 200,000 ops 搜索：1 个 clause 约 2.34 ms，8 个 clause 约 10.05 ms；纯计算 200,000 ops 约 12 µs，属性读取约 160 µs。
- 这些都是 preview 数值，最终会在 v1 前按最慢平台校准 host call 单价。

### 5.2 设计上有利于性能的地方

- 无模块时所有事件点/决策点先检查标志，**零开销**（RFC 15.1 item 1）。
- 高级事件只对绑定对象触发，不支持“订阅所有对象”；类型绑定通过侧表维护，不为未使用对象分配状态。
- 属性修饰器有缓存、按过期帧分桶；热循环读取缓存。
- 只有绑定对象才设置事件标志；搜索走索引、分页，批量读取走 `get_many`。
- 决策点只在引擎提交结果处同步调用；并行/推测计算不回调模块，避免大量无效调用。
- 浏览器与桌面使用同一套重写字节，确保结果一致。

### 5.3 设计上的硬边界

- **每帧预算固定**：未完成的工作必须分帧；单个调用超预算或 backlog 超限会禁用模块。不能靠堆算力硬顶。
- **高频/逐对象逻辑昂贵**：例如每帧给 2 万单位各读一个属性，按 host call 计费约 50 + 10/值；就算 `get_many` 一次批量读，20,000 × 10 = 200,000 ops，加上调用和写入会很快耗尽 500,000；**单次 call 全量读可能可以，但写入没有批量版本，且每帧重复会非常贵**。更好的方式是引擎原生维护计时/状态，模块只在事件发生时干预。
- **API 覆盖是当前主要限制**：RFC 与 status 文档列出了一批未实现/仅预览的事件、动作、属性、决策（见 [status.md 的 Residuals](I:/vera/Oreo/docs/en/wasm-modules/status.md#L781-L878)）。例如：
  - `HitTarget`、`SpawnFire`、`ProjectileIncoming`、`HouseTransfer`、`MissionChanged` 等事件未触发或 later；
  - 许多 stock action、team/projectile action 未支持；
  - 决策 `TargetChanged` 等仅预览，决策触发器不能带 immediate action；
  - 地图触发器调用模块 action 1036 未实现；
  - `MoveFrame`/路径/推进只覆盖部分 locomotor；
  - UI 节点不能自定义绘制，只有有限节点类型/属性。
- **存档/读档/联机/重放是加分项**：wasm 模块内存与 globals 自动快照、哈希、跨端校验，模块被禁用后状态冻结保留；这是 native 插件很难做到的。

**判断**：如果你想要的 Phobos/DP 功能主要是“事件触发后做决策/改变量/发动作/改属性/写修饰器”，wasm 扩展很合适；如果是“每帧每单位跑一段逻辑”或“每帧每单位读写多个引擎字段”，不要把这段逻辑搬到 wasm 模块里做，应该让引擎提供数据驱动的原语，或者留在引擎原生实现。Native C# 也没有魔法：跨 ABI 每帧遍历同样昂贵，只是没有预算约束。

---

## 6. DP 与 Phobos 的功能映射分析

### 6.1 DP 的实际形态

从 `F:\work\DP-Extension\DPExtension-Dionysus` 抽查：

- `Projects/Extension`：组件系统（`Component`/`ComponentManager`）、协程、ECS/扩展框架、INI 解析/组件、脚本/协程调度、自定义序列化框架、事件系统。
- `ExtensionHooks` / `ComponentHooks`：对 YR 对象（Techno/Anim/Bullet/House/SuperWeapon）的构造、析构、存档、更新、渲染等地址做 Hook。
- `Projects/Scripts`：大量具体单位/超武/弹头脚本（约 100+ 个 `.cs`）。
- `Projects/Extension.UI`：SharpDX 自绘面板、教程面板、侧边栏/超武面板、控件库。
- `Projects/Extension.FX`：自绘粒子/图形特效。
- `Projects/Extension.Lua`：Lua 脚本扩展。
- `YRpp`：原版对象布局与函数调用包装（`Pointer<T>`、硬编码地址调用）。

这种架构与 VERA20K 的根本差异：

| DP 能力 | VERA20K/官方 wasm 扩展现状 | 可行性 |
|---|---|---|
| 对象/类型扩展字段（TechnoExt、TypeExt 等） | 对象/所属方级变量、修饰器、属性；类型/规则 `on_rules` + INI 注册 | **可迁移**，需重写为 API 调用；性能/预算受限 |
| 组件系统 / 协程 / 每帧脚本 | `on_frame` + 对象变量/模块内存；触发器绑定；没有引擎级组件概念 | **可在模块内部实现**一套轻量调度器，但不是引擎对象生命周期钩子；高频逐对象更新受预算限制 |
| INI 扩展键解析 | `ini_register` 注册 Key/Registry/Event，`rules_get` 在 scenario start 读取 | **直接契合**；限制 4096 注册/模块、模块内自校验 |
| 自定义单位能力/技能/弹道/弹头效果 | 事件 + 动作（Damage/CreateObject/Convert/Teleport/AttachAnim/Push 等）+ 修饰器 + 决策（TakeDamage/FireAllowed/Fire 计划等） | **部分可行**；缺失事件/动作需补通用 API；每帧弹道推进目前有预览接口但尚未完全覆盖 |
| 自定义 UI 面板/控件/教程 | 客户端模块节点（Button/Text/Image/Bar/List/表格等）、`veraui.ini`/布局、热键、状态模板、Decoration/MapMarker 预览 | **逻辑可做，绘制由引擎负责**；DP 的 SharpDX 自绘/任意绘制无法直接移植，需要扩展节点类型/渲染 API，或改由引擎实现 |
| 自定义 FX/画面特效 | 引擎渲染管线/WGSL 渲染过滤器/粒子系统；客户端模块无任意 draw 回调 | **不能通过 C#/模块直接实现任意绘制**；需要引擎渲染扩展或改用引擎已有特效 |
| 鼠标/缩放/高亮/表面缩放等 General Hooks | 相机与热键、选择/高亮已有原生实现；客户端模块可注册热键、移动相机、捕获点击、局部选择等 | **基础可做**；细粒度输入/渲染钩子需通用 API 扩展 |
| 存档格式与 BinaryFormatter | 模块内存/globals 自动保存在引擎存档里；mod 数据为 INI | **反而更简单**；但不能照搬 `BinaryFormatter` 对象图语义，需按模块状态设计 |
| 直接读写 `gamemd` 内存/地址/结构布局 | 无（对象引用为创建序列号，属性按语义访问；不暴露内部内存布局） | **不可迁移**；也不应迁移（Rust 引擎无该布局） |

从数量看，DP 对原版二进制耦合极深：189+ 处 `[Hook]`、YRpp 约 396 处硬编码地址、SharpDX 67 处、BinaryFormatter 12 处。因此**移植工作量主要是语义重写 + API 补全**，不是把 C# 重新编译一下。

### 6.2 Phobos 兼容现状

Oreo 原生已经实现大量 Phobos 功能（[phobos.md](I:/vera/Oreo/docs/en/phobos.md)）：Custom radiation、Shields、Custom ore spawners、Gather animations、Superweapon techno gates、Digital display、Placement preview、Sidebar GDI/NOD positions、Infantry auto deploy、FlyNoWobbles、Pause menu、Building production queue、AI dehardcoding、Parallel AI queues、Power surplus、Target zone scan、Unlimited skirmish colours、Superweapon sidebar、Prone speed、Building type selectable、Timer blink colour、Missing cameo、Power plant enhancers、AllowDamageOnSelf、Projectile gravity、DecloakDamagedTargets、Airstrike flare、AttachEffect、Critical hits、Selection flash、Locomotor aliases、Airstrike targets 等。

这说明：

- 过去/当前 Phobos 兼容大量是**引擎原生 Rust 实现**，不是通过扩展模块；因为很多功能（逐帧更新、战斗计算、渲染）放在原生里性能和集成度最好。
- 未来若坚持“尽量不改引擎”，需要把新 Phobos 功能拆成：
  1. **能用现有 API 表达的**：写成 wasm 模块（或未来 C# native 模块）；只补少量通用 API。
  2. **需要新引擎计算点的**：在设计时抽象成通用事件/决策（如 `DamageIncoming`、`Fire` 计划、`MoveFrame`、`ProductionQueued` 等已有先例），而不是直接写死某个 Phobos 功能。每次新增 API 都是 append-only 表项（事件/动作/属性/决策），并对齐 SDK/版本。
  3. **依赖对象内部字段/每帧热路径/渲染/存档布局的**：很难完全移出引擎；要么接受引擎原生实现，要么投入把相应状态/流程暴露成引擎管理的声明式系统（如修饰器、AttachEffect、计时器）。即使这样，仍然需要引擎改动。

所以“避免动引擎本体”更现实的目标是：**避免每个功能都改引擎；把引擎改动收敛为少量通用、可版本化、可测试的扩展点**，并让功能作者在 SDK/模块层工作。C# 只是功能作者层的语言选择，不会改变这个边界。

---

## 7. 推荐架构与路线

### 7.1 分层建议

```
┌──────────────────────────────────────────────┐
│ 功能作者层：C# / Rust / TS / Lua 模块          │
│  - 触发器/事件/决策/动作/修饰器/变量/UI 节点       │
├──────────────────────────────────────────────┤
│ 扩展宿主层（引擎内，一次建设、长期稳定）             │
│  - API 表与版本（events/actions/properties/…)     │
│  - 触发器/事件队列/决策链/计量/预算                │
│  - 后端抽象：Wasm 沙箱（默认）│ Native 插件（可选） │
│  - 快照/哈希/确定性契约                           │
├──────────────────────────────────────────────┤
│ 引擎本体：sim / rules / render / app / net       │
│  - 只提供通用扩展点，不针对单个 Phobos 功能写分支     │
└──────────────────────────────────────────────┘
```

关键原则：

1. **引擎状态只有一个所有者**：模块不能拥有与引擎冲突的对象状态；所有持久状态通过变量/修饰器/引擎侧表，或由 host 管理的状态缓冲区持有。
2. **不暴露原始指针/内存布局**：DP/YRpp 式 direct memory 应被语义 API 取代；否则 Rust 的安全性、存档和版本演进都会被破坏。
3. **通用 API 优先于按功能加钩子**：新增能力优先设计成可组合的原语（例如一个通用决策点、一个批量查询/修饰器属性），不要为每个 Phobos key 加专用函数。
4. **性能热路径留在引擎原生**：脚本/模块只处理稀疏事件和可数据化逻辑；批量逐单位更新用引擎实现或声明式状态。

### 7.2 分阶段路线（建议）

**Phase 0：基线与需求盘点（当前应做）**

- 把 DP 的 610 个源文件/功能按上面表格分类，选出第一批 2~3 个代表性且价值高的功能：
  - 一个纯事件/决策型（如伤害修正、护盾/AttachEffect 类）；
  - 一个类型/INI 扩展型（如自定义单位/弹头解析）；
  - 一个 UI 或 FX 型（验证 UI 节点能力边界）。
- 用 Rust 或 TypeScript SDK 写 wasm 原型，确认 API 缺口；记录缺失的通用事件/动作/属性清单。
- 在 Oreo 侧建立测试/基准：20k 单位、存档/读档 hash、回放/联机一致性、模块预算消耗。

**Phase 1：官方 wasm 路线（优先、低风险）**

- 功能尽量用 wasm 模块实现；缺什么向引擎上游提交**通用** API 增量（append-only 表项 + 测试 + SDK 更新）。
- 如需扩展 API 表，尽量把改动集中在 `wasm-ext` 表/文档/宿主适配处，并同步 SDK 仓库（`YuriPlanet/wasm-sdk`）。
- 保持 native Phobos/Ares 已实现的热路径功能不动，避免重复实现和性能倒退。
- 评估 Lua 是否作为快速脚本层（Oreo 已有 Lua 5.4 wasm 模板），但 Lua 不是 C#，且仍受相同沙箱/预算限制。

**Phase 2：C# 原生后端（仅在确认 C# 是硬需求时）**

- 在独立 checkout/branch 上增加 `ext-native`（feature flag 默认关闭）。
- 把 `src/sim/ext_modules.rs` 的 `SimModule` 依赖抽象为后端接口；C# 插件复用 `SimHost` 的语义与表，不复制游戏逻辑。
- 生成 C# NativeAOT SDK 与 C ABI 绑定；实现：
  - 插件加载/卸载（`libloading`），RID/平台校验；
  - `[UnmanagedCallersOnly]` 导出生命周期；
  - host 函数表回传；
  - 状态缓冲区/序列化/hash 契约；
  - 错误边界（异常→status/fault，禁止 panic/abort 穿越）；
  - 模块禁用/超时/崩溃处理；
  - 存档、回放、联机策略。
- 先做一个 PoC（例如“伤害决策 + 对象变量 + INI 注册 + 保存/读取 + 哈希”），在 20k 单位场景对比 wasm 性能；再决定是否扩大。
- 策略：默认发行版仍只带 wasm 后端；native 后端面向离线/可信 mod，联机需显式启用并要求二进制一致。

**Phase 3：生态与治理**

- 把“扩展 API 版本 / 表项 / 兼容性测试 / SDK 生成”制度化，像 RFC 12 说的那样最终冻结 v1。
- 建立 native 插件签名/白名单/崩溃隔离（进程外）等治理；如果需要强隔离，native 不可取，应回到 wasm。
- 不建议自研 C# → wasm 编译器或改加载器；除非你愿意长期维护一个独立的 .NET wasm 运行时分支，且接受沙箱/预算/跨端一致性的重构。

### 7.3 直接回答“Phobos 以后用 C# 实现”

- **如果“C#”只是作者语言**：可以；需要先有 C# 原生后端（或者等到有可靠 C#→Wasm 工具链），并且功能必须落在现有/新增的通用 API 内。
- **如果期待 C# 可以随意实现高侵入 Phobos 逻辑而不改引擎**：不行。高侵入逻辑之所以侵入，是因为它改变了引擎计算/状态/渲染；不暴露对应通用扩展点，C# 也碰不到；暴露原始内存又会导致安全、确定性、存档、版本兼容问题。推荐把“每帧对象内部状态”继续留在引擎原生，或做成声明式系统（修饰器/AttachEffect/计时器等），而不是搬到 C#。

---

## 8. 关键风险与需要确认的决策

1. **是否必须支持浏览器 / 移动端 / 公开联机？**
   - 是 → NativeAOT 原生插件基本不可用；坚持官方 wasm 路线。
2. **C# 是你的开发偏好，还是第三方 mod 作者必须能提交 C# 源码？**
   - 后者需要 AOT 预编译/RID 分发流程；否则可由维护者自己编译 native 插件。
3. **能否接受无沙箱、每平台预编译、需要信任 mod 作者？**
   - 能 → native 后端可作为高级/离线方案；不能 → 只能 wasm。
4. **目标功能主要是玩法规则/事件，还是 UI/FX/渲染？**
   - UI/FX/自定义绘制是当前 wasm API 的短板，可能需要引擎渲染/UI API 扩展，C# 本身解决不了。
5. **是否需要跨平台联机一致性（同一 mod 在 Windows/Linux/macOS/浏览器）？**
   - Native 插件需每平台二进制一致且可哈希；跨平台/浏览器只能用 wasm。

---

## 9. 参考证据文件

- [Oreo 中文 README](I:/vera/Oreo/README.zh-CN.md)
- [modding 指南（不能加载 DLL）](I:/vera/Oreo/docs/en/modding.md)
- [Phobos 兼容现状](I:/vera/Oreo/docs/en/phobos.md)
- [Wasm 模块中文指南](I:/vera/Oreo/docs/zh-CN/wasm-modules/guide.md)
- [Wasm 模块扩展 RFC 0001](I:/vera/Oreo/docs/en/rfcs/0001-wasm-extension-modules.md)
- [Wasm 模块 API 附录](I:/vera/Oreo/docs/en/rfcs/0001-wasm-extension-modules-api.md)
- [Wasm 扩展开发状态与残余限制](I:/vera/Oreo/docs/en/wasm-modules/status.md)
- [wasm-ext 加载校验](I:/vera/Oreo/wasm-ext/src/module.rs)
- [wasm-ext 宿主接口](I:/vera/Oreo/wasm-ext/src/lib.rs)
- [wasm-ext 运行时依赖（Wasmtime/Cranelift/Pulley）](I:/vera/Oreo/wasm-ext/Cargo.toml)
- [引擎侧扩展宿主实现](I:/vera/Oreo/src/sim/ext_modules.rs)
- [Oreo 工作区清单](I:/vera/Oreo/Cargo.toml)
- [DP 说明](F:/work/DP-Extension/DPExtension-Dionysus/README.md)
- [DP Component 基类](F:/work/DP-Extension/DPExtension-Dionysus/Projects/Extension/Components/Component.cs)
- [DP 扩展 Hook 示例](F:/work/DP-Extension/DPExtension-Dionysus/ExtensionHooks/TechnoExt.cs)
- [NativeAOT PoC 工程](I:/vera/poc/nativeaot/NativeAotLib.csproj)
- [NativeAOT PoC 导出源码](I:/vera/poc/nativeaot/Exports.cs)

---

## 10. 第二轮修订：C# 原生扩展层作为主路线

这一节按以下新前提更新评估，部分结论覆盖前文：

1. 不需要 1:1 复刻 DP 代码/结构，只需要**游戏行为一致**；
2. 官方 wasm 的限制太多，不能接受作为唯一/主要扩展方式，希望有一层自由的 C# 扩展层；
3. 每平台分别编译可接受（和 Rust 引擎本身一样）；
4. 不能动态加载任意托管程序集的问题，可以通过**源生成器**（AOT 绑定、导出、注册、序列化等）在很大程度上解决。

### 10.1 重新评估的结论

**可以把 C# NativeAOT 原生扩展层作为主路线，而不是像第一版那样只当“可选离线后端”。**  
第一版对 C# 的否定主要来自“必须塞进官方 wasm 沙箱”这一前提；用户明确放弃该限制后，主要障碍变成工程设计和治理问题，而不是技术不可行。

- **行为等价**大幅降低了迁移成本：不需要 YRpp 对象布局、不需要 `gamemd.exe` 地址、不需要 BinaryFormatter 字节兼容；只需要把 DP 的功能行为重新用 C# 表达出来，并映射到 Oreo 的语义 API。
- **每平台编译**确实是 Rust 游戏本来就接受的模型：NativeAOT 可按 RID 编译；本机实测最小共享库 842.5 KB、静态库 2.97 MB（win-x64，不含业务代码），均可导出 C 符号。跨平台需要每平台 CI 和可用的 NativeAOT 工具链（含目标平台链接器/运行时包）。
- **源生成器**非常适合 AOT：
  - 生成 `LibraryImport`/P/Invoke 绑定、`[UnmanagedCallersOnly]` 导出；
  - 生成扩展注册表、事件分发、钩子绑定（无需运行时反射）；
  - 生成可确定性序列化/哈希的存档器；
  - 生成 INI 解析/规则绑定、确定性 RNG/集合辅助等。
  它能把“无反射、无动态程序集加载”的 AOT 限制处理得很好。
- 但源生成器**不能自动解决**以下问题，仍需显式设计：
  - 引擎必须暴露足够广的 API/钩子；C# 语言再自由也调不到未暴露的引擎能力；
  - 确定性约束（时间、随机数、线程、浮点、字典遍历顺序、字符串哈希随机化等）；
  - C# 扩展状态的存档/哈希契约（生成的序列化器仍要求作者声明状态边界，不能把任意静态字段/GC 对象图自动变成确定状态）；
  - ABI 边界、生命周期/句柄失效、异常不得跨 FFI、多扩展/多版本管理；
  - 如果不同时静态链接整套 C# 代码，而是每个 mod 分发一个 native 库，仍需要 native 动态库加载（`libloading`）；每个 NativeAOT 共享库是否各自带一份 .NET 运行时、内存开销如何，需要实测。

### 10.2 三种 C# 落地形态

| 形态 | 动态加载 | 适用场景 | 影响 |
|---|---|---|---|
| **A. 静态链接的 C# 扩展层**（推荐先做） | 不需要 | 自有 fork、内置扩展、固定功能集；所有 C# 代码与引擎一起构建 | 编译期已知所有扩展，源生成器生成全部胶水；一个 NativeAOT 运行时；性能/构建最干净；但第三方 mod 不能独立发 C# 程序集，需重编引擎 |
| **B. 每平台预编译的 NativeAOT 共享库** | 需要 native loader；不是加载托管 DLL | 第三方 mod 以预编译 native 扩展包分发；或按 mod 组合打包一个 native "extensions" 库 | 每个共享库可能自带 NativeAOT 运行时；源生成器仍生成导出/绑定/序列化；引擎需一次性增加 loader、RID 校验和信任策略；无需 CoreCLR/JIT |
| **C. CoreCLR 托管宿主（hostfxr）** | 可以加载任意托管程序集 | 需要运行时动态加载/热更新 C# mod，或大量第三方 mod 生态 | 放弃 NativeAOT 优先；运行时体积/启动成本大；仍需同一套 C ABI/钩子；适合作为开发期或 mod 生态方案，不建议作为 AOT 主路径 |

> “不能动态加载”更准确的表述是：NativeAOT **不能动态加载任意托管程序集**；它完全可以编译成 native 共享库，由引擎用 OS 动态加载。源生成器让每平台预编译/固定扩展集成为可能，所以 A 形态不需要任何动态加载；B 形态只需要一次性的 native loader。

### 10.3 建议的 C# 原生扩展层接口

不要让 C# 层只镜像当前 wasm API（它受沙箱/预算/表项限制），而应设计成**语义更完整、无操作预算的原生扩展 ABI**；但依然不暴露 Rust 内部内存布局/裸指针。

1. **句柄与所有权**
   - 对象/类型/所属方/地格/抛射体/动画/超武/UI 节点都用 `u64` 句柄（带 generation/serial，防止悬空引用）；引擎校验句柄，C# 不能伪造指针。
   - 所有修改通过引擎 owner 函数（属性写、动作、修饰器、命令），保持 Rust 侧安全性和单一状态所有者；不要提供 YRpp 式裸地址/结构体布局访问。

2. **钩子注册（引擎统一，不按功能加）**
   - 全局帧/阶段回调、对象创建/销毁、对象每帧/抽帧更新、伤害/开火/命中/死亡/移动/任务/生产/超武/订单等提交点回调。
   - 支持按类型/对象/事件绑定的回调，并保留类似 wasm 的“无绑定则零开销”标志位；只有绑定到的对象触发 C# 调用。
   - 对真正常见的高频钩子，引擎可以支持批量数据读取或让 C# 只返回声明式结果（例如修饰器/计划），避免每单位多次跨边界。
   - C# 可注册自己的通用事件/决策点；新功能尽量通过已有通用钩子组合，不为一两个 Phobos key 增加专用引擎分支。

3. **扩展状态**
   - 每个 C# 扩展可以声明 `[ExtensionState]` 类型/字段；源生成器产出确定性的 `Write/Read/Hash`，例如按键排序后序列化，带版本头。
   - 引擎在存档时调用各扩展的 `ExportState`，读档时 `ImportState`；同时把扩展 ID/源码版本/状态 hash 纳入回放与联机校验（至少纳入哈希）。
   - C# 侧对象状态用句柄作为 key；引擎删除对象时发销毁事件，C# 清理对应状态，避免泄漏或悬空。
   - 对状态中的字典/集合，生成器按 key 排序序列化，避免依赖运行时哈希/插入顺序。

4. **确定性子集与工具约束**
   - 建议提供 C# 扩展 SDK 分析器/源生成器：禁用或警告 `DateTime`、`Environment.TickCount`、`System.Random`（无种子）、`Guid.NewGuid`、`Task`/线程、`Parallel`、`HashSet`/`Dictionary` 顺序依赖、`string.GetHashCode`、finalizer/弱引用、动态代码等。
   - 提供引擎帧号、引擎 RNG、定点数类型（与 sim 的 fixed-point 一致）；模拟逻辑优先整数/定点，避免跨平台浮点差异。
   - 热路径避免分配/LINQ/装箱/async；NativeAOT 的 GC/暂停通常可接受，但确定性和性能测试必须覆盖 20k 单位场景。

5. **UI/渲染/输入**
   - 如果 DP 的 UI/FX 也要用 C# 实现，C# 不能直接操作 wgpu；建议提供**引擎渲染命令列表 API**：C# 提交 sprite/text/bar/panel/particle/decal/trail/anim/世界标记等绘制命令，引擎负责 GPU/布局/缩放/裁剪；或继续使用引擎的 UI 节点系统，并为自定义控件补通用节点类型。
   - 输入事件（键鼠/点击捕获）可交给 C# 钩子；音频通过引擎 API 播放。
   - 这一步是 DP 的 UI/FX 能否“行为复刻”的关键；仅有 gameplay API 不足以覆盖 DP 的 Extension.UI/FX。

### 10.4 性能和扩展自由度

- 去掉 wasm 沙箱后，**没有 500k ops/帧预算**；NativeAOT 代码接近原生性能，Rust→C# 的 `[UnmanagedCallersOnly]` 回调在参数 blittable 时开销很低。
- 但仍要处理“每帧 20,000 单位 × 每个对象回调”的成本：20k 次回调只是几毫秒的级别取决于每次回调做什么，必须在目标机器上基准测试；如果每个回调再多读属性/写状态，成本线性上升。
- 设计上要保留“只在绑定了扩展的对象上触发”和批量接口；对真正每对象每帧的复杂功能，可考虑：
  - C# 计算后通过修饰器写入引擎缓存（引擎热路径读缓存，不回调）；
  - 让引擎提供声明式状态（如计时器/AttachEffect/modifiers）而不是每帧遍历 C#；
  - 只有少量对象受影响时优先事件/变量驱动。
- C# 语言自由度（LINQ、反射、动态）在 NativeAOT 下受限；源生成器和手写高性能代码是主流。NativeAOT 的反射/动态代码支持有限，不能依赖 `Assembly.Load`、运行时 emit、BinaryFormatter 等。

### 10.5 对 DP / Phobos 的再判断

- **DP 行为复刻可行度上升**：因为不要求代码/内存 1:1，DP 的脚本、组件、协程、INI 解析、自定义技能/弹头/超武行为可以按 Oreo 的 C# 扩展 API 重写；C# 层的组件/对象扩展数据管理器可以直接借鉴 DP 的组件思路。
- **仍然无法绕过的引擎工作**：
  - 如果 DP 行为依赖某个引擎计算/事件（例如某个弹道每帧推进、某次伤害结算前的拦截、某类 UI 控件绘制），C# 层必须拿到对应通用钩子；否则无法实现相同行为。
  - 逐帧对象内部状态/热路径、渲染管线、寻路、存档核心字段等，推荐保留引擎原生或声明式；C# 可通过通用修饰器/属性/回调与之交互。
  - 真正的 UI/FX 自绘需要渲染命令 API 或引擎原生支持；这是 DP 移植里最大的不确定项之一。
- **Phobos 新功能**：如果已经有足够通用的钩子，用 C# 实现比用 wasm 现实得多；但不应把所有 Phobos 功能都迁出引擎，已原生实现且对性能敏感的保持原样，新功能逐步用 C#/API 验证。

### 10.6 建议的下一阶段实施顺序

1. **先定接口，再写功能**：制定一份 C ABI/API manifest（句柄、属性、动作、事件、钩子、状态回调、UI 命令），用 Rust 侧导出宏/代码生成和 C# 源生成器双向生成。先覆盖 DP 最常用的 20% API，但一开始就留版本号和 append-only 规则。
2. **先做形态 A（静态链接 C# 扩展层）**：最小 PoC 把 C# 扩展编译为静态/单一 native 库，链接进 Oreo 的测试构建；源生成器生成注册、绑定和状态序列化；验证跨平台编译链。
3. **选 2 个 DP 行为做端到端原型**：
   - 一个事件/决策型（如伤害/护盾/自定义弹头行为）；
   - 一个每对象更新或 UI 型（验证回调开销、状态保存/读取、UI 命令 API 缺口）。
4. **建立确定性/存档/性能门槛**：20k 单位场景基准、Win/Linux/macOS 状态 hash 一致、回放/读档一致、无隐藏静态状态；不达标就收敛到引擎原生/声明式。
5. **再决定形态 B**：只有当你确实需要“第三方 mod 只发 C#、不用重编引擎”时，再加 native 共享库 loader 和信任策略；否则形态 A 更简单、更快、更易维护。
6. **联机策略**：C# 原生扩展无沙箱，公开联机默认仅允许官方/可信扩展；可以要求房间内扩展 manifest/源码版本一致，但无法防作弊。浏览器/不可信 mod 继续走 wasm。

---

## 11. 第三轮补充：多扩展 DLL、SDK、存档与上游维护

针对“CoreCLR 体积/平台差异”“希望多个独立 C# DLL 被加载”“C# 扩展层像 SDK 一样使用”“存档如何做”“自维护后推回主线的改动量”这几个问题，补充如下。

### 11.1 CoreCLR 与 NativeAOT 的选择

CoreCLR 的担心是对的：

- 自包含 CoreCLR 运行时按平台/RID 分发，体积通常是几十 MB 量级，明显大于 NativeAOT 最小扩展 DLL；
- 每个平台仍要有对应运行时包/版本，和 Rust 一样需要跨平台构建矩阵，但它的分发包/安装形态比单个 native 扩展库更重；
- 如果只是要加载多个 C# 扩展，CoreCLR 的优势是“一个共享运行时 + 托管程序集动态加载（AssemblyLoadContext）+ 共享托管类型”，代价是体积、JIT/启动和运行时安装。

因此建议：

- **以 NativeAOT 原生扩展 DLL 为主**，不要为了动态加载托管程序集默认引入 CoreCLR；
- 只有当你明确需要“运行时加载任意 C# 程序集、热更新、多个扩展共享托管对象/类型、甚至加载第三方未预编译 DLL”时，才考虑 CoreCLR 宿主，把它作为可选的开发/生态模式；
- 如果将来既有 NativeAOT 又需要少量 CoreCLR，不建议混用两套托管运行时；先统一评估。

### 11.2 多个独立 C# DLL：NativeAOT 已验证可行

本机做了进一步 PoC：两个独立 C# 工程 `LibA` / `LibB` 各自用 NativeAOT 编译成 win-x64 native 共享库（每个约 864 KB），在同一个普通 .NET 宿主进程里用 `NativeLibrary.Load` 同时加载，并调用同名导出（`plugin_add`、`plugin_counter`、`plugin_alloc_sum`）：

- 两个库各自带有独立的静态计数器和托管 `List<int>` 分配逻辑；
- 交替调用后各自状态互不干扰；
- 大量分配/GC 调用后仍正常返回。

这说明“**引擎加载多个独立 C# 扩展 DLL**”在技术上成立，但这里的 DLL 是 **NativeAOT 原生共享库**，不是可由 CoreCLR 动态加载的托管程序集。源生成器生成每个扩展的 C ABI 入口、描述符和绑定；引擎用 native loader 加载即可。

需要接受的约束：

1. **每个扩展 DLL 自带一份 NativeAOT 运行时/GC**。最小示例约 0.9 MB；带 SDK/业务库后会增加。多个扩展的运行时/GC 实例会共存（已验证基础场景），但内存、启动时间、GC 总开销需要按实际插件数量测量。不能跨 DLL 共享托管对象；扩展之间通过引擎句柄/API 通信。
   - 进一步实测：在同一个普通 .NET 宿主进程中加载两个 NativeAOT DLL，让 LibA 持有 64 MB 托管数组后，`GC.GetTotalMemory` 读取结果为 `LibA=67,122,440`、`LibB=13,552`、宿主进程自己的 GC=70,208 字节；宿主调用 `GC.Collect()` 后 LibB 仍为 13,552。这证明 **NativeAOT 共享库各自带独立的 GC/运行时堆**，并不是加载进同一个 CLR。原因：NativeAOT 把运行时/GC 静态编进每个 native 产物；只有 CoreCLR 宿主才让多个托管程序集共享一个 GC。若多个组件编译进**同一个** NativeAOT 产物，才共享一个 GC；多个独立 NativeAOT DLL 则每个一份。
   - 避免多 GC 的选项：把所有 C# 组件编进一个 NativeAOT “extensions” DLL（不再独立 DLL）；或使用 CoreCLR 宿主加载多个托管 DLL（共享一个 GC，但体积/平台成本高）；或在构建期把组件静态链接进一个 native 宿主（不再运行时加载独立 DLL）。
2. **每个扩展要按目标 RID 分别编译**：Windows/Linux/macOS 各自 native 包；不能在浏览器/无 NativeAOT 支持的平台运行。
3. **NativeAOT 运行时通常不能安全卸载**：加载后进程生命周期内常驻，建议“一个进程周期内加载一次的扩展”；切换 mod 时重启引擎（Oreo 当前 mod 选择本来也要求重启），不要依赖 `FreeLibrary` 卸载。
4. **不能把普通托管 DLL 直接丢进去**；必须发布其 NativeAOT 产物。若要支持“普通 .NET DLL 直接 drop-in”，那是 CoreCLR 方案，不是 NativeAOT 方案。
5. **源码生成器可完成**：导出入口、ABI 描述符、host 绑定、事件注册、状态序列化/哈希；不需要运行时反射/动态代码。C# 扩展作者仍可写普通 C# 类/泛型/集合，但在 NativeAOT 的限制内。

### 11.3 “像 SDK 一样使用”的扩展形态

建议设计成类似游戏插件 SDK：

```text
Oreo.Extensions.Sdk/        // C# 类库 + source generator + analyzers
  Attributes/               // [OreoExtension], [GameHook], [SaveState], [IniKey], ...
  HostApi/                  // 生成的 host 调用绑定（LibraryImport / 函数指针）
  Runtime/                  // 确定性集合、RNG、定点数、状态基类
  buildTransitive/          // MSBuild targets: dotnet publish -r <rid> /p:PublishAot=true

Mods/MyMod/Extensions/win-x64/MyExt.dll   // NativeAOT 产物
Mods/MyMod/extensions.json               // id/version/abi/文件清单（可由工具生成）
```

- 作者引用 `Oreo.Extensions.Sdk`，定义 `[OreoExtension]` 类，注册钩子/INI/状态；
- 源生成器生成 `OreoExtension_Describe`、`OreoExtension_Init`、事件分发、存档序列化器；
- 引擎按 `Mods/<Mod>/Extensions/<rid>/` 扫描 native DLL，加载后通过描述符协商 ABI 版本、扩展 ID/版本；不匹配则拒绝加载并报错；
- 加载是进程级一次性的；每个扩展提供 `start_scenario`/`end_scenario` 等生命周期，以支持同一进程内切换对局；
- 扩展间不共享托管对象；需要协作时通过引擎变量/事件/API 交互。

若坚持“扩展是普通 .NET DLL、由 CoreCLR 加载”：可以，但应把它作为另一个明确的产品模式（开发模式/生态模式），并接受体积和平台分发成本；不要假设 NativeAOT 可以做到。

### 11.4 存档：不要再用 BinaryFormatter，改为生成式状态契约

DP 的做法是往游戏对象里塞自己的字段，再通过游戏存/读档 Hook 调自定义序列化（内部使用 BinaryFormatter/Surrogate）。新设计不应继续沿用二进制序列化器，建议：

1. **扩展状态由扩展自己拥有，但必须显式声明**
   - 简单方式：C# 扩展维护 `Dictionary<Handle, TState>`（或普通对象），引擎在对象创建/销毁时给扩展事件；句柄是存档稳定的创建序列号。
   - 状态类型/字段用 `[SaveState]` 标记；源生成器生成确定性的 `Write/Read/Hash`。可只序列化必要字段，避免把任意 GC 对象图交给运行时反射/格式化器。
   - 或者由引擎提供 per-extension/per-object 黑盒状态槽（由扩展回传字节/结构），但引擎侧实现更重；C# 侧字典通常已足够，且不需要改 Rust 对象布局。

2. **确定性序列化**
   - 自己生成二进制 writer/reader：字段按声明顺序，字典/集合按 key 排序，不依赖 `Dictionary` 遍历顺序；
   - 文件头包含：扩展 ID、扩展版本、ABI 版本、状态 schema 版本；
   - 存档写入发生在引擎的帧边界；读档时先恢复引擎对象，再按确定顺序调用各扩展 `ImportState`；
   - 对象引用存为稳定句柄，不存托管指针；读档后重新绑定。

3. **版本迁移与失败策略**
   - 扩展版本或 schema 变化时，可提供显式迁移函数；不兼容时拒绝读档并给出明确原因，而不是静默丢状态；
   - 扩展 DLL 不存在/ABI 不匹配/哈希不匹配时，存档拒绝或进入只读安全模式。

4. **哈希、回放、联机**
   - 扩展状态必须参与对局状态哈希（可用源生成器生成的 `HashState`）；扩展 ID/版本/状态 hash 也进入存档/回放/联机 manifest；
   - 若每帧全量 hash 太贵，可按类似引擎 wasm 的分页/脏标记思路做增量/周期 hash；先做基准再决定；
   - 联机时要求所有玩家安装相同扩展 manifest/版本；native 扩展无法防作弊，公开联机需信任策略。

5. **与 DP 的对应关系**
   - DP 里“给对象加扩展字段 + SaveLoad 前缀/后缀 Hook”的行为，可映射为：C# 扩展状态字典 + 对象销毁事件 + 引擎存档回调；但不再有原版 `gamemd` 的存档格式/对象偏移兼容问题。
   - `BinaryFormatter` 被弃用反而是好事：新格式可控、可迁移、可 hash，且 NativeAOT 兼容。

### 11.5 自维护与后续推回主线的改动量

分两个层面看：

**A. 你们的 C# 扩展层本身是否要放回 Oreo 主线？**

- Oreo 官方 RFC/文档当前明确 **Native plugins（`.dll`/`.so`/沙箱外加载）是 Non-goal**，且浏览器/多平台/联机安全模型依赖 wasm 沙箱。把“NativeAOT C# 宿主 + 动态加载 native DLL”作为主线默认能力，短期内基本不会被接受。
- 因此现实定位是：**C# 扩展层作为独立仓库/独立 crate/独立 feature 的下游扩展**，或者作为你们自己的 fork。不要把它和引擎 game logic 混在一起提交。
- 可以向主线推的是通用改进：新的通用扩展点/API 表项、扩展宿主抽象、对 wasm 和 native 都成立的重构。这些有较大概率被接受，也能减少你们的 rebase 冲突。

**B. 自维护 fork 跟进上游时的改动量**

- 如果引擎侧只增加：
  - 一个独立的 `ext-native` crate；
  - 扩展宿主 trait 抽象；
  - 少量初始化/构建集成；
  - 一组通用钩子调用点（最好能和 wasm API 共用）；
  那么大部分上游更新可以直接 rebase，冲突集中在少数文件，维护成本可控。
- 但如果为了 C# 扩展在每个子系统（combat/movement/AI/render/UI/save）都插入大量 `#[cfg]` 分支或修改现有逻辑，冲突和回归风险会明显上升；这不是“C# 层独立”能消除的，因为它需要引擎钩子。
- 建议：
  - 所有引擎侧改动保持 **additive**（新增文件和新增钩子，少改现有函数体）；
  - 把扩展调用做成“默认关闭/无扩展时零开销”的注册表/标志检查，避免污染 stock 行为；
  - 不把 C# 类型、头文件、生成代码塞进引擎核心目录；C# 项目/生成代码放独立目录或独立仓库；
  - 每次上游同步后重新生成 C# 绑定并跑跨平台/存档/哈希测试；ABI 只在必要时升级版本。

### 11.6 修正后的实施建议

1. **形态选择**：采用 **NativeAOT 原生扩展 DLL**（不是 CoreCLR，不是每扩展一份托管程序集），引擎一次性增加 native loader + ABI + 生命周期；多 DLL 已做基础实机验证。
2. **SDK**：先做 `Oreo.Extensions.Sdk`（源生成器 + 分析器 + 确定性序列化/哈希 + host 绑定），用 2 个独立示例扩展验证加载、钩子、INI、状态保存/读档。
3. **引擎侧**：用现有 `ext_modules` 的扩展宿主作为参考；新 C# 层设计更宽的语义 API 和通用钩子；避免把每个功能写进引擎；利用 feature flag/独立 crate 隔离，降低上游 rebase 冲突。
4. **存档**：从第一天就采用生成的确定性状态契约和 schema/ABI 版本；不要引入 BinaryFormatter；把扩展状态纳入 hash/存档清单。
5. **上游策略**：不期待 native C# host 进入主线；把可通用的扩展点/API 改动单独提上游，C# 宿主保留在下游，并保持补丁集小、可自动 rebase。

---

## 12. 更正与补充：Oreo 分支合并影响、对象可访问性

### 12.1 Oreo 本身是分支，可以合；要评估的是合并后的影响范围

前一节“native C# 宿主不会进主线”的说法针对的是 `YuriPlanet/vera20k` 官方主线的 RFC 定位；**Oreo 自己就是 `vera2mod20k` 的 mod 开发分支**，向 Oreo 合是另一回事（但仍需看 Oreo 维护者是否接受这种扩展策略）。更实际的问题是把改动拆成三块，分别评估：

1. **引擎侧的通用扩展宿主**（Rust）  
   - 新增独立 crate，例如 `ext-native`；在 `src` 中只增加少量模块声明、初始化入口和通用钩子调用点。
   - 通过 feature flag/运行时开关启用，默认关闭；没有 C# 扩展加载时走现有路径，零额外回调、不改变 stock 行为。
   - 不在引擎构建中强制要求 .NET SDK：**引擎只提供 native 扩展 DLL 的加载和 ABI 宿主**；C# SDK/扩展的编译是另一条独立流水线。这样合入 Oreo 不会改变其默认 Rust 构建、CI 和发布流程。
   - 浏览器/wasm 构建编译掉 native loader；不影响现有 wasm 模块。
   - 合入影响：中低；主要风险是扩展钩子调用点进入战斗/移动/生产等热路径，需要严格的零开销/回归测试，以及联机信任策略。

2. **通用 API/钩子扩展**（Rust，可能同时服务 wasm 和 C#）  
   - 以 append-only 的 API 表/通用钩子为主，尽量不改现有函数体；
   - 每次新钩子是一个小的、带测试的增量提交，便于 Oreo 评审和后续 rebase；
   - 不应为单个 DP/Phobos 功能写特例分支——这是控制合并影响和维护成本的关键。

3. **C# 扩展层 / SDK / 具体扩展**（独立仓库或独立目录）  
   - C# SDK、源生成器、扩展实现和 NativeAOT 构建不进入 Oreo 引擎核心；
   - 每个扩展编译成 per-RID native DLL，由引擎 loader 加载；
   - 这样 Oreo 的日常提交只面对引擎侧的小补丁，C# 侧可以独立发版，合并影响最低。

结论：**推荐使用“引擎内轻量 native loader + 独立 C# SDK/扩展 DLL”，不要把所有 C# 代码静态编进 Oreo 主构建**。静态链接适合个人 PoC，但会引入 .NET 构建依赖、增大主二进制、提高合并/CI 耦合；独立 DLL 形态更容易合入、按需启用、按 RID 分发。

### 12.2 C# 能看到/操作哪些对象

当前 Oreo 的对象模型适合做安全的句柄 API，不适合暴露原始 Rust 结构体：

- 引擎 `EntityStore` 使用单调递增、永不复用的 `stable_id`，带 generation 防止已删除/压缩后的槽位复用；按 `stable_id` 升序迭代以保证 lockstep（[entity_store.rs](I:/vera/Oreo/src/sim/entity_store.rs)）。
- `ObjectSubstrate` 统一管理实体、动画、voxel 动画、粒子存储；地形对象、抛射体、wave 等也在同一全局对象 ID 命名空间中参与生命周期（[substrate.rs](I:/vera/Oreo/src/sim/world/substrate.rs)）。
- 对象类别包括 Unit、Infantry、Structure、Aircraft（[entities.rs](I:/vera/Oreo/src/map/entities.rs)）；另有 Anim、Projectile、Overlay、TerrainObject、Wave、SuperWeapon、House、Cell、Team、Trigger 等独立概念。

建议 C# 句柄层：

```text
ObjectHandle { id: u64 }   // 引擎校验，删除后自动 Gone；不暴露指针
TypeHandle / HouseHandle / CellHandle / SuperHandle / ProjectileHandle / AnimHandle ...
```

C# 能访问的层次：

1. **属性（语义读写）**：`get/set` 经引擎 owner 修改；覆盖生命、所属方、位置、朝向、目标、任务、弹药、乘客、类型、装甲、隐身/伪装、生产状态等。可按对象类别生成 C# 强类型包装（如 `Techno`, `Building`, `Infantry`, `Projectile`, `Anim`、`House`、`Cell`）。
2. **对象操作**：`spawn/create object`、`damage`、`kill`、`convert`、`teleport`、`set owner`、`launch superweapon`、`attach anim`、`push`、设置 target/mission、命令等；全部调用引擎已实现的状态转换，不直接写内部字段。
3. **查询与事件**：按类型/所属方/区域/条件查找对象；对象创建/销毁/受伤/开火/命中/死亡/移动/任务/生产/订单等回调；回调参数为句柄和快照值，不传裸内存。
4. **批量访问**：高频路径不要逐字段跨 ABI。可提供类似 `get_many` 的批量读，或者引擎把一批只读对象快照（blittable 结构数组）写入 C# 提供/共享的缓冲区；C# 在本地处理完，再通过批量命令写回。这样对 20k 单位也能控制开销。
5. **对象扩展数据（DP 式字段）**：不需要往 Rust 的 `GameEntity` 里加字段；C# 侧以 `ObjectHandle` 为 key 维护自己的状态字典，引擎通知创建/销毁，源生成器生成存档/哈希。需要引擎热路径直接读取的值，则做成引擎变量/修饰器/属性；两者可并存。
6. **访问粒度限制**：不提供 `void*`/原始对象地址/任意结构字段指针。原因不是“做不到”，而是 Rust 对象在存储压缩/借用检查/多阶段更新中并不具备稳定地址和可安全直写的布局；裸指针会破坏 Rust 安全性、存档/回放、跨平台和后续版本兼容。若某个功能需要未暴露的字段/方法，应该在 API schema 中增加语义字段/操作（通用、可生成绑定），而不是在 C# 里绕过引擎。

所以对象可访问性定位为：**“通过语义 API 几乎可以访问全部需要的游戏状态和操作，但不等于 YRpp 式任意内存访问”**。DP 的行为复刻所需的扩展字段、组件状态、脚本状态、INI 数据都可以放在 C# 侧并进入生成式存档；真正需要引擎内状态的（护盾值、逐帧修正、战斗决策等）则必须由引擎属性/修饰器/钩子托底。这比原始指针访问慢一点、约束多一点，但正是它能长期维护、能进 Oreo 分支、能参与存档/回放/联机的基础。

---

## 13. 绑定生成与 wasm/原生 C# 的局限性对比

### 13.1 需要自动生成绑定，而且应作为基础设施

需要。手工维护 Rust↔C# 的句柄、结构体、枚举、函数表、事件、钩子、属性、动作和存档布局不现实，Source Generator 应该承担 ABI 胶水：

1. **单一 API 源**：用 IDL（JSON/TOML/类 WIT）或 Rust 过程宏标注导出的类型/函数/属性，作为唯一事实来源。
2. **Rust 侧生成**：`extern "C"` 导出函数/宿主函数表、版本号、`repr(C)` 结构及布局断言、ABI 元数据。
3. **C# 侧生成**：`LibraryImport`/函数指针绑定、强类型句柄包装、结构体/枚举、`[UnmanagedCallersOnly]` 导出入口、扩展描述符、事件分发、状态序列化/哈希。
4. **约束**：C ABI 只能传整数、指针、blittable 结构；Rust 对象不跨 ABI，只传句柄；异常/panic 不得跨边界；所有入口做参数校验；ABI 版本协商、append-only。
5. **分析器**：标记禁用 API（时间、线程、无种子随机、哈希随机化等），检查模拟逻辑的确定性约束。

绑定生成只生成“接口胶水”，游戏行为仍由 C# 手写；它解决的是可维护性、AOT 兼容性和多扩展 SDK 类型安全，不替代引擎语义设计。

### 13.2 wasm vs 原生 C# 扩展：局限性对比

| 维度 | 官方 wasm 模块 | 原生 C# 扩展层 |
|---|---|---|
| 沙箱/信任 | 强沙箱，可拒绝非法导入、内存/指令计量 | 无沙箱，完全可信 native 代码；可崩溃/作弊 |
| 语言/运行时 | 受限 core Wasm，禁止 WASI/env，不能用 .NET 运行时 | 完整 C#/.NET（NativeAOT 兼容子集），可用泛型/集合/LINQ 等 AOT 兼容库 |
| 内存/体积 | 模块 ≤8 MiB，mod 内存 ≤32 MiB，固定上限 | 无固定 wasm 上限；每插件最小带一份 NativeAOT 运行时（约 1 MB 起） |
| 操作预算 | 每帧 50 万/10 万 ops，超预算/backlog 停用 | 无预算限制，性能自由；但需自己控制热路径开销 |
| 导入/系统能力 | 只能导入 `vera:*`，无文件/网络/时钟 | 通过 host API 可访问引擎状态；文件/UI/渲染等由 host 按需开放；可多线程但不允许在模拟中随意使用 |
| 对象/API 覆盖 | 受当前 table/API 限制，很多事件/动作/UI 仍是预览或未实现 | 可设计更宽的原生 C ABI；仍然受“引擎暴露了什么”限制，但扩展空间大得多 |
| 每帧/每对象回调 | 受预算和事件绑定限制，重度逐对象逻辑不现实 | 可支持更频繁回调/批量快照；但 20k 单位仍需基准和零开销绑定标志 |
| 存档/回放 | 自动快照线性内存+globals、自动哈希 | 需要显式生成的状态契约/序列化/hash；可行但要设计 |
| 确定性 | 引擎重写保证计量/NaN/无时钟，跨平台一致性强 | 依赖 C# 代码纪律+分析器+测试；浮点/GC/时 间/线程是风险点 |
| 跨平台 | 桌面+浏览器 wasm 均可 | 桌面各平台按 RID 编译；浏览器不可用 |
| 分发/联机 | 可比较模块哈希、强隔离；适合公共联机 | 需信任扩展二进制；公开联机防作弊弱，适合自有/私有/可信 mod |
| UI/渲染 | 仅节点/状态模板等有限 UI API，无任意绘制 | 可通过 host 提供绘制命令/输入/音频 API，自由度高很多（仍需引擎 API 支持） |

**结论**：对“自有/可信 mod、要自由扩展、用 C# 写大量行为逻辑”的目标，原生 C# 层的限制明显小于 wasm；wasm 的优势主要是沙箱、跨浏览器、自动确定性和自动存档。两者可以并存：原生 C# 做主扩展能力，wasm 保留给浏览器/不可信 mod。

---

## 14. 多组件如何共用一个 GC；原生 C# 与 wasm 性能

### 14.1 当前 NativeAOT 不能把多个独立 native DLL 合并成一个 GC

NativeAOT 的每个 shared library 都是自包含产物，运行时/GC 在编译时静态进入该库。运行时没有一个“共享 GC 的 NativeAOT 插件 ABI”，loader 也无法把已经加载的两个 AOT 库的 GC 堆合并；把多个 NativeAOT 静态库链接到一起同样会带入多份运行时（且符号冲突/不受支持）。所以“独立 NativeAOT DLL + 共享一个 GC + 保持 AOT”在目前 .NET 工具链下不能同时满足。

可行的组织方式：

| 方案 | 独立 C# DLL | 单一 GC | AOT | 说明 |
|---|---|---|---|---|
| **A. 单一 NativeAOT 扩展包 + 组件注册表** | 否（多个 C# 类库编译进一个 native 产物） | 是 | 是 | 推荐给自有 fork/固定功能集。多个组件可以是独立 C# 工程，发布时链接/合并成一个 `OreoExtensions.dll`；其中一个“组件 loader”在进程内负责启用/禁用、生命周期和 ABI 分发；源生成器生成组件注册表。 |
| **B. 构建期静态链接进引擎** | 否 | 是 | 是 | 更紧耦合；引擎构建需 .NET 工具链，二进制膨胀；不建议作为 Oreo 默认合入方式。 |
| **C. CoreCLR 宿主 + 多个托管 DLL** | 是 | 是 | 否（可 ReadyToRun/部分预编译） | 唯一成熟支持“多个独立托管 DLL + 共享一个 GC + 运行时动态加载”的方式；代价是几十 MB 级运行时、每平台运行时包、JIT 启动和平台分发。 |
| **D. 多个 NativeAOT DLL** | 是 | 否（每 DLL 一份 GC） | 是 | 已在 PoC 中确认可行；适合扩展数量少、能接受运行时/GC 复制开销的场景。 |

推荐：若核心诉求是“多个 C# 组件、一个 GC、性能好”，采用 **A**：一个 NativeAOT 扩展包内部做组件 loader/注册表；组件仍然是独立 C# 项目，只是编译成最终一个 native 镜像。只有必须支持第三方在运行时 drop-in 独立托管 DLL 时，才转向 **C**（CoreCLR）。不要期待 loader 能在 NativeAOT 下合并多个独立 DLL 的 GC。

### 14.2 原生 C# 相比 wasm 的性能判断（待基准验证）

方向上是原生 C# 更快，但不应先验断言倍数：

- 原生 C#：NativeAOT 直接编译成机器码；函数指针调用没有 wasm 的模块边界/内存拷贝/导入封装；没有 Oreo 为 wasm 注入的逐指令操作计量、栈深度计量和 NaN 规范化；没有每帧操作预算；可直接使用 blittable 结构、Span/unsafe（谨慎使用），没有每次 host call 的预算计费逻辑。
- wasm：Wasmtime/Cranelift 也编译为机器码，纯计算并不慢；RFC 记录的原生 200k ops 纯计算约 12 µs、属性读取约 160 µs；所以对“少量频繁调用/计算密集”的优势可能不是数量级，主要优势会在 API 调用密集、每对象/每帧回调、UI/渲染命令较多时体现。macOS 上 wasm 使用 Pulley 解释器时差距会更大。
- NativeAOT 的 GC/托管分配可能引入暂停；热路径仍需避免分配、LINQ、装箱。wasm 用线性内存但手动管理/内存上限也有限制。C# 代码质量对结果影响很大。
- 即便原生 C# 比 wasm 快，**引擎原生 Rust 仍然是热路径最快的实现**；C# 应优先做事件/决策/组件逻辑，逐帧 20k 对象的高频操作仍需批量接口和性能测试。

建议基准项：

1. 空调用、`get`/`get_many`、`action`、`modify`、`on_decide` 的每秒调用次数；
2. 20k 单位下：每对象每帧回调、类型绑定回调、受伤决策、开火决策的帧耗时；
3. C# 每对象状态更新（含分配/无分配）与 wasm 模块轮询的对比；
4. 存档/哈希耗时、加载/启动耗时、工作集/GC 暂停；
5. Windows/Linux/macOS 分别测，macOS 单独注意 Pulley；并保留 Rust 原生作为基准。

---

## 15. 多个插件共享一个 GC 的影响与相关资料

### 15.1 影响大不大

“多个插件共用一个 GC”本身是 .NET 的标准模型（CoreCLR 宿主的所有插件都在同一个 GC；单 NativeAOT 扩展包内的多个组件也是同一个 GC）。影响通常**没有想象中大**，但它是**全局共享资源**，需要接受：

- 所有插件的分配共同决定 GC 频率和堆大小；任一插件大量分配/持有大对象，会触发全体暂停。
- GC 暂停影响所有正在托管代码中执行的线程；如果游戏模拟线程会进入 C# 回调，GC 暂停可能延迟模拟帧。普通 gen0 收集通常很便宜，但 gen2/大对象堆（LOH）收集可能明显更久；具体取决于堆大小、存活对象和分配模式。
- LOH（≥ 85 KB 的数组/大字符串）只在 gen2 时回收，易产生碎片；热路径应避免临时大数组/字符串，使用池化/分帧。
- finalizer 阻塞会拖慢全进程的终结队列；不要依赖 finalizer，优先 `IDisposable`。
- pinning（固定对象）会加剧碎片；避免长期固定大对象。
- 静态引用/泄漏任一插件都会保留堆内存；共享 GC 没有按插件隔离/回收，硬件错误和 OOM 也会互相影响。
- 共享 GC 的 GC 模式（Workstation/Server、并发/后台）是进程级设置，不能按插件分别配置；游戏通常用 Workstation + 后台/并发，避免 Server GC 的多线程/多堆开销。

正面影响：一份运行时/GC、内存更低、启动更快、可共享托管类型（CoreCLR ALC 场景需注意类型身份）、诊断和调优只有一个入口；相比多个 NativeAOT GC，每个 GC 都要独立预留堆地址空间（见下）和维护暂停，单 GC 通常更实际。

### 15.2 相关资料与讨论

- [dotnet/runtime #75964: Sharing GC.dll for NativeAOT executables](https://github.com/dotnet/runtime/issues/75964)  
  官方讨论 NativeAOT 是否能把 GC 共享给多个产物。MichalStrehovsky 明确“It's not currently possible with shipped bits”，.NET Native 曾用独立 `mrt100_app.dll` 共享 GC/ Runtime.Base，当前需要改编译器/运行时分层；评论里也直接讨论“插件系统需要共享 GC、每个插件一个 GC 不是好主意”。
- [dotnet/runtime #114193: 在一个 EXE 中调用多个 .NET 9 AOT 动态库引发异常](https://github.com/dotnet/runtime/issues/114193)  
  实际案例：多个 NativeAOT 动态库被同一进程加载时，每个库初始化自己的 GC；在地址空间受限环境下出现 256 GB 虚拟地址预留失败。维护者建议用 `DOTNET_GCHeapHardLimit` 等 GC 配置缓解；说明多 NativeAOT GC 还有独立地址空间/资源开销，不只是“多两个 GC”。
- [dotnet/runtime #88087: NativeAOT EventPipe IPC 与进程内已有运行时的行为](https://github.com/dotnet/runtime/issues/88087)  
  官方说明多个 NativeAOT 运行时同进程是可能的，但 EventPipe 等进程级诊断资源采用 first-wins，其他库的诊断可能缺失；佐证“多运行时/多 GC”是当前 NativeAOT 的现实模型，且诊断体验有折中。
- [dotnet/runtime #49686: COM hosting breaks with multiple versions of .NET being loaded](https://github.com/dotnet/runtime/issues/49686)  
  评论中 .NET 团队确认 NativeAOT 库可在同进程加载，但各自有独立 GC 空间（“each will be a ... independent ... with its own GC space”）。
- [.NET 垃圾回收基础](https://learn.microsoft.com/en-us/dotnet/standard/garbage-collection/fundamentals)、[Workstation 与 Server GC](https://learn.microsoft.com/en-us/dotnet/standard/garbage-collection/workstation-server-gc)、[后台 GC](https://learn.microsoft.com/en-us/dotnet/standard/garbage-collection/background-gc)、[大对象堆](https://learn.microsoft.com/en-us/dotnet/standard/garbage-collection/large-object-heap)、[GC 配置](https://learn.microsoft.com/en-us/dotnet/core/runtime-config/garbage-collector)
- [.NET 插件教程（AssemblyLoadContext）](https://learn.microsoft.com/en-us/dotnet/core/tutorials/creating-app-with-plugin-support)  
  官方插件模型是共享同一运行时/GC；同时明确提醒：不受信任代码不能安全加载进受信任的 .NET 进程，安全/可靠性边界要考虑 OS 或进程隔离。

### 15.3 对本项目的结论

如果目标是多个 C# 组件且希望一个 GC，优先做单个 NativeAOT 扩展包（方案 A）；它和 CoreCLR 的插件模型一样共享 GC。只要给扩展设定分配纪律（热路径零分配、池化、禁止临时大数组、禁用 finalizer/长时间锁定大对象）并用基准测试监控 GC 次数/暂停，影响通常可控。真需要多个独立运行时/进程级隔离，再考虑 CoreCLR 宿主或进程外方案；不要走“多 NativeAOT DLL 多 GC”作为默认插件模型。

---

## 16. 低耦合 Loader + 多组件打包 + NativeAOT/CoreCLR 双后端可行性

结论：**可行，且建议按这个方向设计**。核心是把“组件”“打包方式”“运行时后端”解耦：

```text
Oreo 引擎 (Rust)
  └─ 稳定的 C ABI：Host API + Loader ABI + 通用 Hook 注册/调用
       ├─ 后端 A：NativeAOT Pack
       │    多个组件工程 -> 一个 NativeAOT DLL（组件注册表由源生成器生成）
       │    一个进程、一个 GC；发布推荐形态
       ├─ 后端 B：NativeAOT 独立组件 DLL（可选）
       │    每个 DLL 自带运行时/GC；兼容需要独立分发的场景，但不作为默认
       └─ 后端 C：CoreCLR Host Bridge（可选，同一 ABI）
            一个共享 CoreCLR 运行时/GC；托管 Pack/组件 DLL 通过 ALC 加载
```

### 16.1 打包 loader 的设计

1. **组件只依赖 C# SDK**：组件工程引用 `Oreo.Extensions.Sdk`，用 `[OreoExtension]`、`[GameHook]`、`[SaveState]` 等声明；不直接接触引擎指针、C ABI 或后端。
2. **Pack 工程聚合组件**：一个 `OreoExtensions.Pack` 工程引用多个组件工程，源生成器生成 `PackManifest`、组件注册表、Hook 分发表和状态序列化入口；组件之间是否独立 C# 项目不影响最终打包。
3. **NativeAOT 打包**：
   - `dotnet publish Pack.csproj -r <rid> -c Release -p:PublishAot=true`；
   - NativeAOT 会把 Pack 及其引用的所有 C# 程序集编成一个 native DLL（每个 RID 一个），只含一份运行时/GC；
   - 组件可在同一进程内动态启用/禁用（逻辑层），但新增组件需要重编 Pack；这符合“多组件共用一个 GC”的诉求。
4. **可选独立 DLL**：如果想按组件分发，每个组件单独 AOT 成 native DLL；引擎的 loader 也能加载多个。代价是每个 DLL 一份 GC/运行时，应作为高级/特殊场景。
5. **低耦合 Loader ABI**：
   - 引擎只知道一个很小的 `extension_runtime` ABI：`describe()`（ID、版本、ABI 版本、组件列表、后端类型）、`initialize(host_api*, config)`、`shutdown()`，以及由 Host API 注册的通用 Hook 函数指针；
   - 组件注册/Hook 分发/生命周期由托管 SDK 和源生成器管理；引擎不引用任何 C# 类型，也不在构建时依赖 .NET；
   - Hook 用 `delegate* unmanaged[Cdecl]`/`[UnmanagedCallersOnly]` 和 blittable 结构传递；引擎钩子表支持空函数指针（无扩展时零调用），组件启用后按需填充；
   - 不同组件以 ExtensionId 标识；同一组件包的启用/禁用、优先级、状态保存由 loader 统一处理。
6. **引擎侧职责**：
   - 发现 manifest、加载后端原生库、协商 ABI 版本；
   - 提供 Host API（对象句柄访问、事件/决策、修饰器、动作、UI/渲染命令等）；
   - 调生命周期、把 C# 扩展状态纳入存档/hash；
   - 不关心后端是 NativeAOT Pack 还是 CoreCLR Bridge。

### 16.2 CoreCLR 后端如何保持与 NativeAOT 兼容

可以做到“同一套组件源码/同一套 SDK，既能 NativeAOT 发布，也能在 CoreCLR 下运行”：

1. **同一套 C ABI**：Engine ↔ Runtime 的 ABI 只有 C 函数指针表 + blittable 数据；NativeAOT Pack 直接实现；CoreCLR 通过一个原生 Bridge（`nethost`/`hostfxr`）实现相同导出并转发到托管入口。
2. **组件代码保持 AOT 兼容**：
   - 源生成器负责 P/Invoke/函数指针绑定、组件注册、事件分发、状态序列化/哈希；组件不依赖运行时反射/动态 emit/`BinaryFormatter`；
   - 分析器禁止 AOT 不支持的 API（运行时动态加载、动态代码、反射发现、未支持库等）；
   - 所有组件在 CI 中同时通过 `PublishAot` 编译检查，避免“CoreCLR 能跑但 NativeAOT 编不过”。
3. **CoreCLR Bridge 仅在边界使用必要的动态能力**：
   - 用 `AssemblyLoadContext` 加载托管 Pack/组件 DLL，获取源生成器产出的入口类型（这层可以有反射，但只发生在加载期，不在组件业务代码里）；
   - 通过 `UnmanagedCallersOnly` 入口或委托函数指针进入托管代码；所有回调仍在模拟线程上、按相同生命周期调用；
   - 所有 CoreCLR Pack 共用一个 CoreCLR GC；NativeAOT Pack 各自一个 GC；二者是不同后端选择，不建议同进程混用。
4. **一致的存档/确定性契约**：
   - 两后端使用同一份 `[SaveState]` 源生成序列化器/哈希器；状态格式与 hash 算法不依赖运行时；
   - 模拟代码遵守同一确定性规则（定点/整数、无时间/线程/无种子随机、确定性集合排序）；
   - CoreCLR JIT 与 NativeAOT 在浮点/优化细节上可能有差异，跨后端回放/联机必须用同一后端或只使用确定性整数/定点运算并做跨后端 hash 测试。
5. **发布形态**：
   - CoreCLR 运行时需要按 RID 分发自包含运行时包（体积大），或者依赖已安装 .NET runtime；Bridge 原生库从引擎加载；
   - NativeAOT Pack 是自包含 native DLL，运行时随 Pack 自带；
   - 引擎每次启动/每个房间只选一个后端（或后端由 mod manifest 指定），避免同时加载 CoreCLR 与多份 NativeAOT 带来的多 GC/诊断冲突。

### 16.3 可行性判断与阶段性建议

- **技术可行性：高**。每个部分都有成熟的 .NET 能力：NativeAOT 单包多组件编译；CoreCLR hostfxr/ALC 宿主；C ABI + 函数指针；源生成器。Oreo 侧只需要通用 Loader/Hook 层和构建发布工具。
- **推荐默认**：给 modder 推荐 **NativeAOT Pack**（一个 native 包、一个 GC、无需携带 CoreCLR），并让 Pack 工具一条命令完成“多组件编译/聚合/发布”；独立 NativeAOT DLL 作为可选。
- **CoreCLR 作为可选后端**：适合需要运行时加载任意托管 DLL、共享 GC、快速迭代/开发的用户；其组件仍须遵守 AOT 兼容约束，SDK/CI 负责检查。不要把它作为默认，也不要把 CoreCLR 和 NativeAOT 同进程混用作为常规路径。
- **主要工程风险**：
  1. ABI/生命周期/异常边界设计（一次性投入）；
  2. CoreCLR Bridge 的按平台运行时包、hostfxr 加载、ALC 卸载/依赖解析；
  3. 组件状态序列化/哈希契约及跨后端一致性测试；
  4. 打包工具链与源生成器在“多工程聚合”上的边界（需要显式 Pack 工程/manifest，不要依赖运行时反射扫描）；
  5. 性能还需基准验证（NativeAOT vs CoreCLR vs wasm vs Rust 原生）。

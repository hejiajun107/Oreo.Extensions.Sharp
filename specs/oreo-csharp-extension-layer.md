# Oreo C# 原生扩展层 & 通用 Loader 规范

- 状态：Draft v0.1
- 日期：2026-12-15
- 适用对象：Oreo（`ppap11404/Oreo`，基于 `vera2mod20k` / VERA20K）
- 关联资料：
  - 调研报告：`../oreo-csharp-extensibility-feasibility.md`
  - Oreo Wasm 扩展 RFC：`../Oreo/docs/en/rfcs/0001-wasm-extension-modules.md`
  - Oreo 扩展 API 附录：`../Oreo/docs/en/rfcs/0001-wasm-extension-modules-api.md`

---

## 1. 摘要

本规范定义 Oreo 的 **C# 原生扩展层**：引擎通过低耦合的 C ABI Loader 加载扩展运行时；扩展代码使用 C# SDK 编写，可按 NativeAOT 或 CoreCLR 后端运行；多个 C# 组件可以打包成一个 NativeAOT 扩展包（单一 GC，推荐），也可以选择独立 NativeAOT DLL 或 CoreCLR 托管包；所有后端共享同一套语义 API、Hook、状态/存档契约和源生成器。

目标是把“可扩展性”从引擎本体中分离出来：

- 引擎只维护通用扩展宿主、语义 API 和通用 Hook；
- 具体 DP/Phobos 行为由 C# 组件实现；
- 默认引擎构建不依赖 .NET SDK，不加载任何扩展时不影响 stock 行为；
- 扩展的 ABI、Hook、状态、序列化、打包和构建由 API schema + 源生成器统一生成，减少手工胶水。

---

## 2. 目标与非目标

### 2.1 目标

1. C# 组件能够以语义 API 访问 Oreo 的对象、类型、House、Cell、抛射体、动画、超武、触发器、AI/生产/订单等状态和操作。
2. 支持通用 Hook（含决策 Hook）和每帧/每对象回调，不设 Wasm 式操作预算。
3. 支持 NativeAOT 扩展包（多个组件共享一份运行时/GC），也支持独立 NativeAOT 扩展 DLL 和 CoreCLR 后端。
4. 同一套组件源码与 SDK 同时支持 NativeAOT 与 CoreCLR；组件代码按 AOT 兼容方式编写。
5. 提供确定性的扩展状态存档、读档、哈希和版本迁移契约，不依赖 `BinaryFormatter` 或运行时反射。
6. 引擎侧 Loader/ABI 低耦合、可版本化、以独立 crate/feature 集成，便于 fork 维护与将来可选的 upstream 合并；浏览器构建不引入 native loader；引擎默认构建不依赖 .NET。
7. 明确性能、线程、确定性和安全边界，并提供可测试的验收标准。

### 2.2 非目标

1. 1:1 兼容 DP 的内部实现、`gamemd.exe` 内存布局或 Hook 地址。
2. 提供 YRpp 式任意内存读写、Rust 对象裸指针或内部结构体布局访问。
3. 在 NativeAOT 下让多个独立 native DLL 共享 GC，或在 NativeAOT 下运行时加载任意托管程序集。
4. 为不可信代码提供 native 沙箱；不可信/浏览器扩展继续使用官方 Wasm 模块路径。
5. 在 v1 中完成全部 UI/渲染/输入 API；先实现模拟侧和基础生命周期。
6. 实现运行期 NativeAOT 库卸载、热重载或运行时更换组件 DLL。
7. 面向公开第三方/未受信 mod 的扩展生态与公开联机防作弊；本层主要服务自有 mod。
8. 复刻 DP 的 SharpDX/WinForms 自绘或任意 GPU 渲染；UI/渲染统一使用 Oreo 引擎自己的节点/状态模板/绘制命令体系。
9. 跨 Backend 的同局联机（NativeAOT 与 CoreCLR 混用）；同一 mod 的所有玩家使用同一 Backend。

---

## 3. 术语

| 术语 | 含义 |
|---|---|
| **Engine / Oreo** | Rust 游戏引擎。 |
| **Extension Runtime (ER)** | 由引擎加载、实现 `OreoRuntimeDescriptor`/`oreo_ext_*` ABI 的原生库。一个 ER 可包含一个或多个组件。 |
| **Component** | 用 C# SDK 编写的逻辑单元，拥有独立 ID/版本/状态，生命周期由 SDK 管理。 |
| **Pack** | 构建期将多个 Component 聚合到一个 NativeAOT 产物的工程/产物；一个 Pack 是一个 ER。 |
| **Backend** | ER 的实现形态：`nativeaot-pack`、`nativeaot-component`、`coreclr`。 |
| **Host API** | 引擎传给 ER 的 C 函数表，ER/组件通过它访问游戏。 |
| **Hook** | 引擎在确定性的生命周期/提交点调用 ER 的扩展点；分为通知 Hook 和决策 Hook。 |
| **Binding** | Hook 的绑定范围：Global、Object、Type、Weapon/Warhead/ProjectileType、Cell。 |
| **Handle** | 不透明 `u64` 引用（对象、类型、House、Cell 等），0 表示空/无；永不暴露裸指针。 |
| **API Schema** | 属性/动作/Hook/枚举/结构体的唯一事实来源，生成 Rust C ABI 与 C# 绑定。 |

---

## 4. 总体架构

```text
┌──────────────────────────────────────────────────────────────┐
│ Oreo Engine (Rust)                                           │
│  ├─ Extension Host (new ext-native crate, optional desktop)  │
│  │    ├─ Manifest discovery / backend selection              │
│  │    ├─ Loader: native library loading + ABI negotiation    │
│  │    ├─ Host API implementation over game state owners      │
│  │    ├─ Hook dispatch / binding flags / deterministic order │
│  │    ├─ Save/load/hash integration                          │
│  │    └─ Trust/policy checks                                 │
│  └─ Existing game systems / wasm modules / browser build     │
└───────────────────────▲──────────────────────────────────────┘
                        │ stable C ABI (Host API + Runtime ABI)
        ┌───────────────┼────────────────┬─────────────────────┐
        │               │                │                     │
 ┌──────┴──────┐ ┌──────┴───────┐ ┌──────┴────────┐ ┌──────────┴─────────┐
 │ NativeAOT   │ │ NativeAOT    │ │ CoreCLR       │ │ Wasm modules       │
 │ Pack (默认) │ │ Component    │ │ Bridge + ALC  │ │ (浏览器/不可信)     │
 │ 多个组件    │ │ (可选独立)   │ │ 多个托管 Pack │ │ 已有 RFC 0001       │
 │ 一个 GC     │ │ 每 DLL 一 GC │ │ 共享一个 GC   │ │                    │
 └─────────────┘ └──────────────┘ └───────────────┘ └────────────────────┘
```

### 4.1 运行时后端

| 后端 | 编译产物 | GC/运行时 | 组件动态加载 | 推荐用途 |
|---|---|---|---|---|
| `nativeaot-pack` | 每个 RID 一个 native 库（`.dll`/`.so`/`.dylib`） | 一个 NativeAOT 运行时/GC，多组件共享 | 否（重编 Pack） | **默认推荐**：自有/可信 mod、多组件、一个 GC、体积小 |
| `nativeaot-component` | 每个组件一个 native 库 | 每个库一份运行时/GC | 是（native 加载，无法卸载） | 可选：独立分发组件；明确接受多 GC |
| `coreclr` | Engine 加载 CoreCLR Bridge；托管 Pack 为托管程序集 | 进程内一个 CoreCLR 运行时/GC，多 Pack 共享 | 是（ALC 加载托管 DLL） | 可选：需要动态加载/托管调试/共享 GC；体积与平台运行时成本较高 |

**v1 约束**：

- 每个进程默认只激活一个 Backend，不把 CoreCLR 与 NativeAOT 混用作为常规路径。
- NativeAOT 后端默认只激活一个 Pack；多个独立 NativeAOT ER 需显式配置开关并承担多 GC 成本。
- CoreCLR 后端只创建一个 CoreCLR 运行时；所有托管 Pack 共用该运行时/GC；不做 CoreCLR 多版本并存。
- 浏览器/Wasm 构建完全排除 native 扩展层；继续使用现有官方 wasm 模块。

### 4.2 引擎侧职责（Extension Host）

- 读取 mod 的扩展 manifest，检查 ID/版本/ABI/文件哈希/平台。
- 按配置选择 Backend，加载 native 库（NativeAOT）或 CoreCLR Bridge，拿 `OreoRuntimeDescriptor`。
- 校验 ABI 版本和 Host API 能力，调用 `initialize`，析构时调用 `shutdown`。
- 维护 Hook 订阅表、绑定标志、活动 Hook 集合和确定性调用顺序。
- 提供 Host API：属性/修饰器/动作/查询/规则/订单/日志/RNG 等。
- 在存档/读档时调用 runtime 状态导出/导入，聚合到游戏存档，并计算/校验状态哈希。
- 捕获/报告扩展错误，按策略禁用出错组件/运行时。
- 不包含组件语义、不链接 .NET、不读取 C# 类型；只通过 ABI 交互。

### 4.3 托管 SDK 职责

- 提供 C# API、特性、状态基类和确定性工具。
- 源生成器生成：
  - Host API 绑定（`LibraryImport`/函数指针包装）；
  - Runtime ABI 导出（NativeAOT Pack/Component 或 CoreCLR 托管入口）；
  - 组件注册表、Hook 分发、绑定声明；
  - 状态 `Write/Read/Hash` 与版本头；
  - Pack manifest 所需元数据。
- Roslyn 分析器检查 AOT 兼容性和模拟确定性约束。
- 提供 Pack 工具/构建 targets。

---

## 5. ABI 规范

### 5.1 基本约定

- 调用约定：`OREO_CALL` = C ABI（Cdecl；Rust `extern "C"`，C# `[UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]`）。
- 仅使用固定宽度整数、指针、`size_t`、blittable 结构；不使用 `bool`、`string`、托管数组或 Rust 类型跨边界。
- 所有结构体 `#[repr(C)]`/`[StructLayout(LayoutKind.Sequential)]`，由生成器/测试校验 `size_of` 与 alignment。
- 缓冲区约定：
  - `ptr + len` 表示 UTF-8/原始字节，`len` 以字节计；
  - 传入指针只在该次调用期间有效；引擎和扩展都不得在调用返回后保留对方指针；
  - 输出缓冲区不足时返回 `OREO_LIMIT` 并写出所需长度（若接口提供）；
  - 字符串可以不是 NUL 结尾；不允许空指针承载非空长度。
- 句柄：
  - 统一 `uint64_t`，0 为无效/空；
  - Engine 负责校验句柄来源、类型与生命周期；
  - 对象句柄在存档/读档后保持稳定；对象销毁后访问返回 `OREO_GONE`；
  - 扩展不得假定句柄内部布局，只可映射/比较/存为状态 key。
- 线程：
  - 模拟相关回调（`initialize` 之后的场景/帧/对象/决策/状态调用）由引擎在权威模拟线程调用；
  - 扩展不得从后台线程调用 Host API 访问游戏状态；不得阻塞/等待其他线程；
  - 客户端/UI 回调若未来独立线程调用，将有单独约定，不混用。
- 非重入：
  - 引擎不得在同一个 ER 的某个回调执行期间再次进入该 ER 的回调；
  - 引擎可在扩展调用期间调用其他 ER（它们各自独立）；
  - 扩展通过 Host API 修改状态触发的引擎结果可以继续计算，但必须遵守引擎的提交点规则；不得并行/推测路径中回调扩展。

### 5.2 状态码

```c
typedef enum OreoStatus : int32_t {
    OREO_OK = 0,
    OREO_INVALID_ARGUMENT = 1,
    OREO_NOT_FOUND = 2,
    OREO_GONE = 3,
    OREO_REFUSED = 4,
    OREO_UNSUPPORTED = 5,
    OREO_LIMIT = 6,
    OREO_VERSION_MISMATCH = 7,
    OREO_INTERNAL = 8,
    OREO_DISABLED = 9,
} OreoStatus;
```

约定：

- 引擎不因普通游戏拒绝（如无法花费、目标不存在）停用扩展；返回 `REFUSED/GONE/NOT_FOUND`。
- 扩展 ABI 参数越界/结构体损坏属于扩展错误；引擎可停用该 ER 并记录原因。
- 扩展内部 C# 异常由 SDK 生成的边界代码捕获；不得让托管异常跨越 C ABI。
- 原生崩溃/死循环无法被进程内机制隔离；这是 native 扩展的信任代价。

### 5.3 ABI 版本与能力协商

- ABI 版本编码：`(major << 16) | minor`。
- v1 当前 `major=1, minor=0`。
- 规则：
  - major 必须相等；
  - 引擎 minor >= runtime 要求的 minor；
  - 新函数/字段只能追加；
  - `struct_size` 用于单次调用可读取范围，新运行时兼容旧引擎时可检查字段是否在 `struct_size` 内；
  - 能力位 `capabilities` 表示可选功能组（如 `HOST_CAP_UI_COMMANDS`、`HOST_CAP_INI_TRIGGERS`），不支持的能力必须检查后才调用；
  - 引擎发现不兼容时拒绝加载扩展并报告具体版本，不放宽校验。
- API Schema 版本独立于 ABI 版本；Schema 变更导致新属性/动作/Hook ID 或 payload 布局变化时，必须提升相应 ABI minor 或新增 ID，不修改旧 ID 的语义/布局。

### 5.4 Runtime ABI（ER 导出）

```c
// 所有导出均使用 OREO_CALL。
typedef struct OreoComponentInfo {
    const char* id;      // UTF-8，例如 "com.example.mymod.shield"
    const char* version; // UTF-8 语义化版本
    uint64_t flags;
} OreoComponentInfo;

typedef struct OreoRuntimeDescriptor {
    uint32_t abi_major;
    uint32_t abi_minor;
    uint32_t backend_kind; // 0=nativeaot-pack, 1=nativeaot-component, 2=coreclr
    uint32_t component_count;
    const char* runtime_id;   // UTF-8，进程/游戏内唯一
    const char* runtime_version;
    const OreoComponentInfo* components;
    uint64_t capabilities;
} OreoRuntimeDescriptor;

const OreoRuntimeDescriptor* OREO_CALL oreo_ext_describe(void);
OreoStatus OREO_CALL oreo_ext_initialize(const OreoHostApi* host,
                                         const uint8_t* config, size_t config_len);
OreoStatus OREO_CALL oreo_ext_shutdown(void);
OreoStatus OREO_CALL oreo_ext_dispatch(OreoHookCall* call);
OreoStatus OREO_CALL oreo_ext_save_state(OreoStateWriter* writer);
OreoStatus OREO_CALL oreo_ext_load_state(const uint8_t* data, size_t len);
```

- `oreo_ext_describe` 返回的 descriptor 及其字符串在 `shutdown` 前有效；引擎在加载时复制/校验必要信息。
- `oreo_ext_initialize` 每个进程生命周期调用一次（每 ER 实例）；`config` 为引擎传入的 UTF-8/字节配置（可空，len=0）。
- `oreo_ext_shutdown` 可选实现，引擎在进程退出/禁用 ER 时调用；不要求释放 NativeAOT 运行时。
- `oreo_ext_dispatch` 是唯一 Hook 入口；`call->hook_id` 决定 payload/result 布局。
- `oreo_ext_save_state` 写出确定性字节流；`oreo_ext_load_state` 读取并恢复状态。数据格式不依赖 Backend。
- 没有 `oreo_ext_on_frame` 等每 Hook 独立导出；新 Hook 只需新增 `hook_id` 和生成的 payload/result schema，ABI 导出签名不变。

### 5.5 Hook 调用结构

```c
typedef struct OreoHookCall {
    uint32_t hook_id;
    uint32_t flags;        // bit0: has_result; bit1: decision hook
    uint32_t payload_size;
    uint32_t result_cap;
    const void* payload;   // 指向本次 Hook 的生成结构体
    void* result;          // 决策结果缓冲区；通知 Hook 为 NULL
    uint32_t result_len;   // 调用返回后由 runtime/engine 写出的实际长度
    uint64_t reserved[3];  // 必须为 0
} OreoHookCall;
```

- 每个 Hook 的 payload/result 是由 API schema 生成的具体结构体；C# 侧生成 struct 和按 `hook_id` 的分发 switch。
- `payload`/`result` 仅在该次 `dispatch` 调用期间有效。
- 通知 Hook `result == NULL`，`flags` 不含 `has_result`；返回状态非 `OK` 表示错误。
- 决策 Hook 的 `result` 预先由引擎填入原生值，`handled=0`；扩展修改后设置 `handled=1`。链式决策中每个 ER/组件看到上一个结果；最终未处理则使用原生值。
- 同一 ER 内多个组件对同一 Hook 的调用顺序由组件注册顺序决定；SDK 生成器负责该顺序。

### 5.6 Host API

```c
typedef struct OreoHostApi {
    uint32_t abi_version;   // (major << 16) | minor
    uint32_t struct_size;   // 本表的字节大小
    uint64_t capabilities;
    void* ctx;              // Engine 传给每个 Host 函数的不透明指针

    // Core
    int32_t  (OREO_CALL* frame)(void* ctx);
    int32_t  (OREO_CALL* random)(void* ctx, int32_t lo, int32_t hi);
    void     (OREO_CALL* log)(void* ctx, int32_t level,
                              const uint8_t* utf8, uint32_t len);

    // Names / IDs
    OreoStatus (OREO_CALL* lookup)(void* ctx, int32_t kind,
                                   const uint8_t* name, uint32_t len,
                                   int32_t* out_id);
    OreoStatus (OREO_CALL* name_of)(void* ctx, int32_t kind, int32_t id,
                                    uint8_t* out, uint32_t cap,
                                    uint32_t* out_len);

    // Properties
    OreoStatus (OREO_CALL* get)(void* ctx, uint64_t ref, int32_t prop,
                                int64_t* out);
    OreoStatus (OREO_CALL* get_many)(void* ctx, const uint64_t* refs, uint32_t n,
                                     const int32_t* props, uint32_t m,
                                     int64_t* out, uint32_t* out_count);
    OreoStatus (OREO_CALL* set)(void* ctx, uint64_t ref, int32_t prop,
                                int64_t value);

    // Modifiers
    OreoStatus (OREO_CALL* modify)(void* ctx, uint64_t ref, int32_t prop,
                                   int32_t op, int64_t value, int32_t frames,
                                   uint64_t source, int32_t group,
                                   uint64_t* out_modifier);
    OreoStatus (OREO_CALL* unmodify)(void* ctx, uint64_t modifier);

    // Search / actions
    OreoStatus (OREO_CALL* find)(void* ctx, const OreoQuery* query,
                                 uint64_t* out_refs, uint32_t cap,
                                 uint32_t* out_count, uint64_t* out_next);
    OreoStatus (OREO_CALL* action)(void* ctx, int32_t kind, uint64_t target,
                                   const OreoActionParams* params,
                                   uint32_t params_len, uint64_t* out_result);

    // Hook subscription / binding
    OreoStatus (OREO_CALL* hook_subscribe)(void* ctx, uint32_t hook_id,
                                           int32_t binding_kind,
                                           uint64_t binding_ref);
    OreoStatus (OREO_CALL* hook_unsubscribe)(void* ctx, uint32_t hook_id,
                                             int32_t binding_kind,
                                             uint64_t binding_ref);
    OreoStatus (OREO_CALL* hook_set_enabled)(void* ctx, uint32_t hook_id,
                                             uint32_t enabled);

    // Rules / INI / orders (optional capabilities, see capabilities bits)
    OreoStatus (OREO_CALL* rules_get)(void* ctx, const uint8_t* section,
                                      uint32_t section_len,
                                      const uint8_t* key, uint32_t key_len,
                                      uint8_t* out, uint32_t cap,
                                      uint32_t* out_len);
    OreoStatus (OREO_CALL* rules_set)(void* ctx, const uint8_t* section,
                                      uint32_t section_len,
                                      const uint8_t* key, uint32_t key_len,
                                      const uint8_t* value, uint32_t value_len);
    OreoStatus (OREO_CALL* ini_register)(void* ctx, int32_t kind,
                                         int32_t section,
                                         const uint8_t* name, uint32_t len,
                                         int32_t key, int32_t* out_id);
    OreoStatus (OREO_CALL* order)(void* ctx, uint64_t house,
                                  const OreoOrder* order, uint32_t len);

    // Future appended groups (checked via capabilities / struct_size):
    // client/UI nodes, draw commands, input hotkeys, notifications, etc.
} OreoHostApi;
```

说明：

- 以上为扩展表；字段追加在末尾，旧运行时只读取其 `struct_size` 内的内容。
- `OreoQuery`、`OreoActionParams`、`OreoOrder` 等固定布局与 API schema 绑定；初始实现可复用 `wasm-ext` 附录中的布局/语义（去掉操作预算），新增字段追加。
- 属性、动作、Hook、名称种类、枚举等数字 ID 由 API schema 生成；ID 永久不复用。初始属性/动作/事件集合可以从 `wasm-ext` 表“种子化”，C# 原生层扩展项使用新的稳定 ID。
- `hook_subscribe`/`hook_unsubscribe` 是幂等的；同一 ER 对同一 `(hook_id, binding_kind, binding_ref)` 只保存一份。订阅表属于对局状态，进入存档/哈希；读档时引擎恢复订阅表，runtime 的 `load_state` 恢复组件侧映射。
- 全局 Hook 使用 `binding_kind=GLOBAL, binding_ref=0`；对象/类型/武器/弹头/抛射体类型/Cell 绑定按 schema 定义。引擎负责为每个对象维护绑定标志，未绑定对象不触发 Hook 调用。
- 引擎默认不调用没有活动订阅的 Hook；无扩展时所有 Hook 入口零开销。

### 5.7 Runtime 状态接口

```c
typedef struct OreoStateWriter OreoStateWriter; // 引擎提供
typedef OreoStatus (OREO_CALL* OreoStateWriteFn)(void* ctx,
                                                 const uint8_t* data, size_t len);

struct OreoStateWriter {
    void* ctx;
    OreoStateWriteFn write;
    size_t max_size; // 引擎上限；可由扩展检查后提前失败
};
```

- `save_state` 通过 writer 顺序写入；引擎按写入字节数限制上限，超出返回 `OREO_LIMIT`。
- 状态字节流格式由 SDK 生成器定义，必须：
  - 确定性：字段顺序固定；字典/集合按键排序或显式声明顺序；不写进程地址、哈希码、时间戳等非确定值；
  - 自描述版本：每个组件段包含组件 ID、组件版本、schema 版本；
  - 与 Backend 无关：NativeAOT 与 CoreCLR 对同一状态产生相同字节；
  - 可校验：包含 magic、总长度、校验和/哈希。
- 引擎把每个 ER 的状态段与其他扩展元数据（runtime/component ID、版本、ABI）写入游戏存档；`load_state` 之前完成身份与版本检查。
- `OREO_SAVE` 阶段为帧边界；不在扩展回调中途存档。
- 新对局/读档时状态顺序：
  - 新对局：加载 ER → `initialize`（无状态）→ 引擎建立场景对象 → `ScenarioStart` Hook → `save_state` 从空状态开始。
  - 读档：加载 ER → `initialize`（不触发 `ScenarioStart`）→ 引擎恢复对象/地图 → 恢复 Hook 订阅表 → `load_state`（组件重建对象侧状态）→ 继续模拟。
  - 对局结束：`ScenarioEnd` Hook → 清理对局状态（runtime 保留）。

---

## 6. 组件与 SDK 模型

### 6.1 组件定义

```csharp
[OreoExtension(
    Id = "com.example.mymod.shield",
    Version = "1.0.0",
    SchemaVersion = 1)]
public sealed class ShieldExtension : OreoExtensionBase
{
    [SaveState] private readonly Dictionary<ObjectHandle, ShieldState> _shields = new();

    public override void OnRegister(IExtensionContext ctx)
    {
        // 声明 Hook 绑定；可在这里或 OnScenarioStart 调用
        ctx.Hooks.Subscribe(HookId.TakeDamageDecision, BindingKind.TechnoType,
                            ctx.Types.Techno("HTNK"));
    }

    [Hook(HookId.TakeDamageDecision)]
    private void OnTakeDamage(ref TakeDamageDecisionCall call)
    {
        // 通过生成的强类型 API 读取/写入
        if (_shields.TryGetValue(call.Subject, out var state) && state.Points > 0)
        {
            var absorbed = Math.Min(state.Points, call.Damage);
            state.Points -= absorbed;
            call.Damage -= absorbed;
            call.Handled = true;
        }
    }

    [Hook(HookId.ObjectDestroyed)]
    private void OnDestroyed(ref ObjectDestroyedCall call) => _shields.Remove(call.Subject);
}
```

- 组件基类/接口、特性、Hook 参数结构体、对象/类型/状态包装由 SDK 生成或提供。
- 组件代码没有裸指针、不能直接写引擎内部字段；所有访问都经 Host API 的句柄/语义接口。
- 一个组件可以在同一个 Pack 中与其他组件共存；组件 ID/版本/schema 版本参与存档和联机身份。
- 组件可声明“仅模拟”/“仅客户端”（后者 v2），但 v1 的 Hook 均为模拟侧。

### 6.2 源生成器输出

每个组件工程和 Pack 工程均由源生成器生成：

1. **ABI 绑定**：Host API 的安全包装、函数指针调用、错误码转异常/Result；
2. **Runtime 导出**：`oreo_ext_describe/initialize/shutdown/dispatch/save_state/load_state`；
3. **组件注册表**：组件 ID、版本、类型、创建/初始化；
4. **Hook 分发**：`hook_id` 到各组件方法的 switch，payload/result 结构体读取，绑定声明；
5. **状态序列化**：`[SaveState]`/`[SaveField]` 的确定性二进制 Write/Read/Hash，处理 primitives、enum、struct、List/Array、Dictionary（按键排序）、句柄；
6. **元数据**：Pack manifest 所需组件列表和版本。

约束：

- 不在组件业务代码中使用运行时反射、动态程序集加载、动态 emit、`BinaryFormatter`、源生成未覆盖的序列化。
- 生成器不依赖运行时扫描程序集；Pack 工程通过显式 `<OreoComponent Include="..."/>` 或 manifest 列表告诉生成器包含哪些组件。单个组件工程可生成自己的入口供 CoreCLR 独立加载。
- 生成代码必须同时通过 NativeAOT (`PublishAot`) 和 CoreCLR 构建。

### 6.3 Hook 语义与绑定

- Hook 定义在 API schema 中，包含：数字 ID、名称、类型（通知/决策）、可用绑定种类、payload 结构、result 结构（决策）、调用时机说明。
- 通知 Hook：引擎在提交点调用，所有匹配绑定/组件的处理程序按确定顺序执行；返回值无业务含义。
- 决策 Hook：引擎在提交点调用，结果链从原生值开始；每个处理程序可读取上一个结果、修改并设置 `Handled`；最终值由引擎应用。确定性顺序为：
  1. ER 加载顺序（manifest 中按扩展 ID 排序，不依赖文件系统顺序）；
  2. 同一 ER 内组件注册顺序（Pack 生成器确定）；
  3. 组件内同一个 Hook 的注册顺序。
- 每个 Hook/绑定都必须有明确定义的调用时机；禁止在并行、推测、预览计算中调用。
- 初始 Hook 集合（v1 实现，完整 payload 在 API schema 中定义）：

| ID（预留） | Hook | 类型 | 绑定 | 触发时机 |
|---|---|---|---|---|
| 1 | `FrameEnd` | 通知 | Global | 模块阶段结束、每逻辑帧一次 |
| 2 | `ScenarioStart` | 通知 | Global | **Deferred (D19)**：不在 schema `hooks[]`，无 engine 调用点；待 client app 场景边界可用后恢复 |
| 3 | `ScenarioEnd` | 通知 | Global | **Deferred (D19)**：不在 schema `hooks[]`，无 engine 调用点；待 client app 场景边界可用后恢复 |
| 4 | `ObjectCreated` | 通知 | Type/Object | 对象放置/创建完成后 |
| 5 | `ObjectDestroyed` | 通知 | Type/Object | 对象被移除/销毁时（Round 44 原型实际在 UnInit 开始触发，句柄仍可读、UID 尚未清；非 Gone 状态） |
| 6 | `ObjectUpdate` | 通知 | Type/Object | 对象 turn 完成后的确定点；只对绑定对象调用 |
| 7 | `TakeDamageDecision` | 决策 | Type/Object | 伤害结算提交前；结果=最终伤害值 |
| 8 | `DamageApplied` | 通知 | Type/Object | 伤害提交后 |
| 9 | `Fire` | 通知 | Type/WeaponType | 开火完成后 |
| 10 | `Killed` | 通知 | Type/Object | 记录击杀后 |
| 11 | `ProductionAllowedDecision` | 决策 | Type/Global | 每帧/建造检查点；结果 0/1/2 |
| 12 | `ProductionQueuedDecision` | 决策 | Type/Global | 生产队列接受前；结果 0/1 |
| 13 | `OrderAllowedDecision` | 决策 | Object/Global | 玩家/AI 命令执行前；结果 0/1 |
| 14 | `DefeatDecision` | 决策 | Global/House | 引擎判定失败前；结果 0/1 |

> 以上 ID 为规范占位；实现时由 API schema 分配并冻结。`Fire` 决策（shot plan）等后续 Hook 作为追加项，不改变已发布 Hook 的语义。具体伤害/生产/订单语义参考 Oreo wasm RFC 的对应决策点，避免行为分叉。
>
> 注：上表是最早的占位 Hook 表；经 DP Hook 模型评估和第 15 节引擎时序调研后，核心 Hook 以 6.7/6.8 的 DP 模型为准（例如伤害使用 `TechnoReceiveDamage` + `TakeDamage`，DP `OnFire` 对应 `TechnoFireAt` 入口）。

- 绑定 API 和订阅表由引擎保存；组件销毁/禁用时 SDK 负责退订或引擎清理其 ER 的全部订阅。
- Hook 实现不应假设同一帧内其他对象的更新顺序；需要跨对象协调时通过变量/状态和后续帧处理。

### 6.4 Hook 扩展策略

需要区分三类“Hook”，避免把 C# 内部事件和引擎 Hook 混为一谈：

1. **组件级事件/Hook（C# 内自由扩展，不需要改引擎）**  
   组件可以在 C# SDK 内定义自己的事件总线、组件生命周期、协程/计时器、自定义脚本事件、UI 事件等，由组件代码触发和订阅。DP 的 Component/Script/Coroutine/EventSystem 大体属于这一层，完全放在 SDK/组件侧实现即可。源生成器可帮助生成类型安全的注册/分发代码，但引擎不参与。

2. **已有引擎 Hook 的 C# 暴露（不新增游戏行为，只新增宿主绑定）**  
   Wasm 扩展已经使用了一批引擎事件/决策点（见 `../wasm-hooks-inventory.md`）。C# 层可以直接复用它们的语义、调用点和（尽量复用）ID，把引擎已有的 `ext_modules` 调用点同时路由到 C# Runtime；这类工作主要发生在 Extension Host/ABI 层，不需要重新在游戏核心写一个功能分支。初始可先实现 Core Hook 子集，后续按实际功能补齐。

3. **新的引擎 Hook（需要改引擎，不能由 C# 运行时自行创造）**  
   若功能需要引擎在某个此前未暴露的计算/提交点通知扩展（例如新的决策点、新的逐对象回调、新的生命周期阶段），C# 无法凭空观察到它；必须在引擎中加入通用调用点，并向 API schema 追加 Hook 定义/payload/result，提升 ABI minor，重新生成 SDK。C# 可以定义自己的“逻辑 Hook”，但如果底层没有对应引擎调用点，它只能由组件代码自行触发，不能截获引擎行为。

因此“自己扩展更多 Hook”有两层含义：

- **可以自由扩展**：组件级事件、脚本事件、调度、自定义组件钩子，以及把多个已有引擎 Hook 组合成新的 C# 级抽象；这些不影响引擎。
- **不能自行扩展**：任意引擎内部回调/决策点。要拦截新的引擎计算，必须提交引擎侧通用 Hook；不建议为单个功能写特例，优先设计可复用的通用 Hook（如提交点决策、对象生命周期、批量更新、渲染命令等）。

推荐顺序：复用 wasm 已有 Hook 语义 → 补一个通用 Hook 覆盖一类需求 → 仅当确实需要新的引擎计算点时再改引擎；每次新增 Hook 都必须有绑定范围、调用时机、payload/result、确定性/非重入说明、无订阅零开销测试，以及同源 NativeAOT/CoreCLR 测试。

### 6.5 最小化引擎 Hook 的准则

完全避免引擎侧修改是不现实的：任何“此前引擎没有暴露的计算/状态转换”都需要在引擎增加调用点。但应避免“每个 DP/Phobos 功能都在引擎加一个 Hook”，采用以下优先级：

1. **已有 Hook + 语义 API 组合**：能用现有事件/决策 + 属性/动作/修饰器/查询/订单表达的功能，不加引擎 Hook。
2. **一个通用的逐对象更新 Hook**：`ObjectUpdate`（按类型/对象绑定）应足以承载 DP 式组件/脚本/状态机；不要为每个单位技能增加专用逐帧 Hook。
3. **少量通用决策总线**：伤害、开火、目标选择、移动步进、寻路、生产、命令、失败判定等提交点各设一个通用决策 Hook；新功能在 C# 内处理，不按功能增加决策点。
4. **声明式状态优先**：能在引擎热路径缓存的属性/修饰器/计时器/状态效果，用引擎的数据面声明，而不是每帧回调 C#。
5. **渲染/UI 用统一命令 API**：C# 提交 draw/UI 命令，引擎统一执行；不为单个特效/面板加 Hook。
6. **新增引擎 Hook 仅限新能力类别**：只有出现“无法由上述通用点覆盖的引擎计算/生命周期”时才改引擎，且改成语义通用、append-only 的 Hook，供所有组件/wasm 共用。

验收要求：任何一个新功能提交若需要修改引擎，必须能说明为什么不能用现有 Hook/API 组合、以及新增 Hook 为什么是通用的；否则应退回 C# 层实现。

### 6.6 与 Wasm Hook 的关系：参考而非镜像

Wasm 的 Hook/事件表并不是 C# 层必须逐项复制的契约，原因如下：

1. Stock 0–61、Ares 62–88 等大量事件来自原版/Ares 的 **地图/INI 触发器事件模型**，包含同义变体（按 House/阈值/类型拆分）、遗留事件和仅供兼容用途的事件；C# 组件通常只需核心提交点事件 + 自己的条件检查/组件事件。
2. Wasm 处于沙箱中，无法直接读取任意引擎状态，也没有（或只有受限的）对象更新入口；因此需要更细的预定义事件、轮询和过滤器让引擎代为观察。C# 层有完整句柄 API、无操作预算，可以在组件内实现条件与轮询，不必把每个条件都做成引擎 Hook。
3. Wasm 的轮询事件（PropertyPoll/HousePowerPoll/ModifierCountPoll/DistancePoll/VariablePoll）主要服务于 INI/低代码触发器和预算控制；C# 可以用自己的定时器/`ObjectUpdate`/变量查询实现同类逻辑。
4. 但 **提交点决策 Hook 不能省略**：能否改变伤害、开火、生产、订单、失败判定、移动/寻路等引擎计算结果，必须由引擎在对应提交点调用；这些是 Wasm 表中真正有引擎语义价值的部分。
5. Wasm 的事件语义/实现点仍是有价值的参考目录：C# 选择实现某个语义时，应尽量沿用同一调用时机、payload 含义和结果规则，避免两套扩展行为分叉；但不要求复制所有 ID/名称，也不要求为 C# 暴露所有 legacy stock/Ares 事件。

C# Hook 集合建议采用“**最小核心 + 按需追加**”：

- 生命周期/对象：`FrameEnd`、`ScenarioStart/End`、`ObjectCreated/Destroyed/Update`；
- 核心提交决策：`TechnoReceiveDamage`（DP 兼容原始伤害入口）、`TakeDamage`（最终结算伤害）、`FireAllowed`/`Fire`（后续 shot plan）、`TargetChanged`、生产/订单/失败判定；
- 少量高频通知：`Killed`、`DamageApplied`、`Detonated`、`Birth`、`Passenger*`、`Commanded`、`Modifier*`、`SuperWeaponLaunched`、`Deployed`、`Promoted`、`Cloaked/Decloaked` 等（按 DP/Phobos 原型实际需要选择）；
- 移动/任务/采集等决策（`MoveFrame`、`PathFound`、`ApproachPoint`、`MissionStep`、`IdleMission`、`HarvestCell`、`DeployAllowed`）仅在对应功能需要时追加；
- 客户端 UI/输入事件在客户端 API 阶段单独定义，不混入模拟 Hook。

C# 的 API schema 与 Wasm API 可以独立演进；若两者语义相同，文档标注映射即可。不要为了“和 wasm 对齐”而把 legacy stock/Ares 事件全部搬进 C# 核心 Hook。

### 6.7 DP Hook 模型评估（建议采纳为主模型）

DP/Dionysus 的核心 Hook 模型来自 `Projects/Extension/Components/Component.cs`、`ComponentHooks/*`、`GeneralHooks/*` 和 `Projects/Extension/Script/*Scriptable.cs`，实测结构如下：

- 组件生命周期：`Awake`、`Start`、`OnUpdate`、`OnLateUpdate`、`OnRender`、`OnDestroy`，另有保存/读取钩子；
- 组件系统：GameObject/组件树、协程、`UpdateBefore`/`UpdateAfter` 拓扑排序、全局脚本；
- 对象 Hook（按对象类别）：
  - Techno：`OnUpdate`、`OnLateUpdate`、`OnRender`、`OnPut`、`OnRemove`、`OnReceiveDamage`、`OnFire`、`OnDeploy`、`OnStopCommand`、`OnKilledBy`/`OnKill`；
  - Anim：`OnUpdate`、`OnLateUpdate`、`OnRender`、`OnRemove`；
  - Bullet：`OnUpdate`、`OnLateUpdate`、`OnRender`、`OnDetonate`；
  - House：`OnUpdate`；SuperWeapon：`OnLaunch`；
- 全局 Hook：ScenarioStart/ScenarioClear、LogicClass Update/LateUpdate、Tactical Render/LateRender、GScreen Render/LateRender/ScreenSpace、Sidebar 绘制、鼠标事件/滚轮、PointerExpire、SaveGame 等。

评估：

1. **这套模型比 wasm 的事件表更适合 C#**：它把“逐对象持续逻辑”集中到 `OnUpdate`/`OnLateUpdate`，把生命周期集中到 `OnPut`/`OnRemove`/`OnDestroy`，只用少量语义回调（`OnReceiveDamage`、`OnFire`、`OnDetonate`、`OnLaunch`）处理关键提交点。大多数 DP 脚本靠完整对象访问 + Update/LateUpdate 就能实现，不需要为每个条件/单位技能加引擎 Hook。
2. **对象 Update 必须按引擎对象类别在各自 owner 的确定点调用**：Techno 的 `OnUpdate`/`OnLateUpdate` 要挂在 Oreo 对象 turn 的对应阶段；Anim/Bullet/House/SuperWeapon 也要在各自更新 owner 中调用。精确映射见第 15 节：`OnUpdate` 位于 owner 更新/AI 入口，`OnLateUpdate` 位于同一 owner 更新/AI 出口（不是帧末，也不是整个对象 turn 结束）。引擎侧只需新增/category 通用调用点，不需要每个功能一个 Hook。
3. **Damage/Fire 需要明确是通知还是决策**：DP 的 `OnReceiveDamage` 挂钩在 `TechnoClass::ReceiveDamage @ 0x701900` 入口，接收可写 `int*`，处于 Foot 寄生虫前缀之后、Phobos shield/护甲/最小伤害之前；它改变的是原始伤害，会影响后续结算。C# 对应新增 **`TechnoReceiveDamage`（DP 兼容入口）**，而不是 wasm 的 `DamageIncoming`（后者位于原生 shield 之后）或 `TakeDamage`（最终结算伤害）。DP 的 `OnFire` 挂钩在 `TechnoClass::FireAt @ 0x6FDD50` 入口，是**开火前**通知/动作点，不是 wasm 的后置 `Fire` delivered；C# 层命名为 `TechnoFireAt`/`OnFire` 并映射入口。若需要否决开火或改变 shot plan，再追加 `FireAllowed`/`Fire` 决策。
4. **Render Hook 必须归入客户端/表现层**：DP 的 `OnRender`/Tactical Render/GScreen Render 在客户端执行，不应写入模拟状态或进入存档/哈希；Oreo 中应采用**客户端渲染命令（batch draw command）为主**，每对象 Render 回调仅作为可选扩展（见第 15 节）。每对象 Render 回调在 Oreo 渲染管线中可能成本较高。
5. **DP 模型不覆盖的**：经验倍率/图层选择/Cameo 点击/缩放/表面尺寸等直接函数 Hook，以及 SaveGame 内部格式；这些属于少数侵入性点，映射为通用属性/修饰器/动作/引擎 API 或单独补的通用 Hook，而不是恢复到 wasm 那种上百个事件。DP 里的 `OnDeploy`、`OnKilledBy`/`OnKill` 在部分 Hook 中甚至被注释/未启用，C# 层应以功能需要定义可用性并标记实现状态。
6. **C# 组件层可完全复刻 DP 组件系统语义**：Awake/Start/OnUpdate/OnLateUpdate/OnRender/OnDestroy、组件树、协程、UpdateBefore/After 排序和全局组件都由 SDK 实现；引擎只提供底层的 per-category lifecycle/update/render 调用点。这样 DP 的脚本写法可以较平滑地迁移，且组件级 Hook 可自由扩展。

建议的 C# 核心 Hook 集合（替代 6.3 的初始 14 项占位表，作为 M1 目标）：

- 全局：`ScenarioStart`、`ScenarioEnd/Clear`、`LogicUpdate`、`LogicLateUpdate`、`SaveGame`（由状态导出替代，不再需要单独 Hook）；
- 对象生命周期：`TechnoPut`、`TechnoRemove`、`AnimRemove`、`HouseUpdate`、`SuperWeaponLaunch`、`ObjectDestroyed`；
- 对象更新：`TechnoUpdate`、`TechnoLateUpdate`、`AnimUpdate`、`AnimLateUpdate`、`BulletUpdate`、`BulletLateUpdate`、`HouseUpdate`；
- 关键语义：`TechnoReceiveDamage`（决策，DP `OnReceiveDamage` 入口语义）、`TechnoFireAt`（FireAt 入口通知/动作；必要时追加 `FireAllowed`/`Fire` 决策）、`TechnoDeploy`、`TechnoStopCommand`、`TechnoKilledBy`/`TechnoKill`、`BulletDetonate`；
- 表现层（客户端 API，单独阶段）：`ObjectRender`、`TacticalRender`/`TacticalLateRender`、`ScreenRender`/`ScreenLateRender`、`Mouse*`/`MouseWheel`、`PointerExpire`（可用 GONE 句柄 + 销毁事件替代）；
- 决策/事件补充：从 wasm 语义中选择 `TakeDamage`（最终结算伤害）、`DamageIncoming`（wasm 兼容点，可选）、`Production*`、`OrderAllowed`、`Defeat`、`TargetChanged`、`Detonated`、`Birth` 等作为可选扩展，按功能需要启用。

> 上述名称是 C# SDK 层概念；引擎 ABI 仍用统一的 Hook ID/payload/result 分发。M1 可先实现全局/对象更新/生命周期/ReceiveDamage/Fire/Detonate/Launch，渲染和 UI 在 M3 客户端 API 中补齐。

### 6.8 决策 Hook 的筛选

判定标准：**只有必须改变引擎计算提交前的结果、或否决引擎操作时，才需要决策 Hook；仅需事后反应的使用通知 Hook + 动作/属性。**

基于 DP 实测（`Projects/Scripts` 中约 63 个 `OnReceiveDamage`、96 个 `OnFire`、274 个 `OnUpdate`、12 个 `OnLateUpdate`、9 个 `OnDetonate`、15 个 `OnLaunch`）与 wasm 决策表，建议：

| 领域 | 需要的决策 Hook | 说明 | 优先级 |
|---|---|---|---|
| 伤害（raw/pre-defense） | `TechnoReceiveDamage`（DP `OnReceiveDamage` 入口语义，位于 Phobos shield/护甲/min1 之前） | 可写原始 `pDamage`（带 distance/warhead/attacker/ignoreDefenses/preventPassengerEscape/attackingHouse）；大量 DP 护盾/减伤/吸收脚本依赖 | **必需** |
| 伤害（wasm 兼容 incoming） | `DamageIncoming`（可选） | 位于原生/Phobos shield 之后、Unkillable/护甲/min1 之前；与 wasm preview 语义一致 | 可选兼容/按需 |
| 伤害（settled/final） | `TakeDamage` | 护甲/倍率/上限/cull 结算后的最终伤害修改（仅正伤害）；对应 wasm v1 决策 | **必需** |
| 死亡流程 | `FatalDamage` | 修改死亡计划（爆炸/幸存者/死亡武器/InfDeath/debris） | 可选（有相关功能再加） |
| 开火许可 | `FireAllowed` | 否决/锁定开火，配合目标/武器条件 | 可选（有相关功能再加） |
| 开火计划 | `Fire`（shot plan） | 改变发射的抛射体数量/类型/目标（连射、分裂、替换弹种） | 可选/preview |
| 目标选择 | `TargetChanged` | 覆盖引擎选定的目标；仅事后读目标用属性/通知即可 | 可选/preview |
| 抛射体运动 | `Launch`、`ProjectileFrame` | 自定义弹道、追踪、变速、逐帧弹体逻辑；DP Bullet `OnUpdate` 直接改弹体的行为在 C# 中必须靠此或动作/属性替代 | **较高**（有子弹脚本时需要） |
| 移动/寻路 | `MoveFrame`、`PathFound`、`ApproachPoint`、`DestinationSet` | 接管移动步进、改路径、改接近格、改目标点；仅调用 Move/Teleport 动作或设 Mission 不需要 | 按功能需要 |
| 生产 | `ProductionAllowed`、`ProductionQueued` | 是否可造、是否允许入队；建造速度等用属性/修饰器即可 | 按功能需要 |
| 命令 | `CommandAllowed` | 否决/收窄玩家或 AI 的命令；仅自定义 AI 调用动作/订单不需要 | 按功能需要 |
| 失败判定 | `Defeat` | 否决引擎失败判定 | 按功能需要 |
| 单位 AI/任务 | `MissionStep`、`IdleMission` | 覆盖 Guard/AreaGuard/Hunt/Attack 等任务 body 或空闲任务选择；普通脚本用 Update + SetMission/动作即可 | 按功能需要（自定义 AI 时） |
| 采集/碾压/部署/反击 | `HarvestCell`、`CrushAllowed`、`DeployAllowed`、`Retaliate` | 覆盖对应引擎决策；没有对应行为时不要暴露 | 按功能需要 |

不在决策范围、用通知/数据面即可的：

- `OnUpdate`/`OnLateUpdate`/`OnRender`/`OnPut`/`OnRemove`/`OnDestroy`、`OnDetonate`、`OnLaunch`、`OnKilledBy`/`OnKill`、`OnFire`（DP 是 FireAt 入口的前置通知/动作，不是决策；若需 veto/shot plan 才用 `FireAllowed`/`Fire` 决策）、`Deployed`/`Promoted` 等；
- 生产速度、护甲倍率、射程、价格、建造时间等可以建模为引擎属性/修饰器的数据；
- 轮询条件（血量阈值、金钱、距离、修饰器数量、变量）可在 C# 内基于 Update/定时器/属性读取实现；
- 经验倍率、图层选择、Cameo 点击等 DP 直接函数 Hook 先尝试映射为属性/修饰器/动作；确实需要改变引擎计算结果时才新增通用决策点。

决策 Hook 的约束：

- 同步、确定性、只在引擎提交点调用；不得在并行/预览/推测计算中调用；
- 只能修改本组件自己的状态和结果结构，不得在决策回调中通过 Host API 写世界（需要改变世界时在随后的通知/Update 阶段执行动作，或由引擎应用返回结果）；
- 链式顺序与 `handled` 语义见第 5.5 节；原生结果作为第一链初始值，最终由引擎统一应用。

---

## 7. Loader、Manifest 与后端

### 7.1 Manifest

扩展文件布局示例：

```text
Mods/MyMod/
  extensions/
    manifest.json
    win-x64/OreoExtensions.dll       # NativeAOT Pack
    linux-x64/libOreoExtensions.so
    coreclr/OreoExtensions.dll       # 托管 Pack（可选 CoreCLR 后端）
    coreclr/OreoExtensions.deps.json
```

```json
{
  "schema": 1,
  "id": "com.example.mymod",
  "name": "My Mod C# Extensions",
  "version": "1.0.0",
  "components": [
    { "id": "com.example.mymod.shield", "version": "1.0.0", "schema": 1 }
  ],
  "runtimes": {
    "win-x64": { "kind": "nativeaot-pack", "path": "win-x64/OreoExtensions.dll", "sha256": "..." },
    "linux-x64": { "kind": "nativeaot-pack", "path": "linux-x64/libOreoExtensions.so", "sha256": "..." },
    "coreclr": { "kind": "coreclr", "path": "coreclr/OreoExtensions.dll", "deps": "coreclr/OreoExtensions.deps.json" }
  },
  "trust": "trusted",
  "permissions": []
}
```

- `runtimes` 按 RID 或 `coreclr` 选出；引擎根据当前平台 + 配置的 Backend 选择条目。
- 同一组件的多个 Backend 条目可同时存在；运行时只选一个。NativeAOT/CoreCLR 的 Manifest 组件列表必须一致（ID/版本/schema）。
- `trust` 默认 `trusted`；`untrusted` 或公共联机策略由引擎决定是否拒绝。Manifest 不是安全边界，native 扩展始终是本机代码。
- 引擎实现文件大小/哈希/路径规范化检查；拒绝路径逃逸和不合法文件。

### 7.2 加载流程

1. 启动/选择 mod 时读取 manifest；确定启用扩展列表（按扩展 ID 排序）。
2. 根据 `--backend`/配置/平台选择 Backend；
   - 默认 `nativeaot-pack`，若该 mod 只有 CoreCLR 条目则选择 `coreclr`（或按显式配置）。
   - `nativeaot-component` 需要显式配置/多文件 manifest。
3. 加载 native 库/桥接库；获取 `OreoRuntimeDescriptor`；校验 ABI、backend、组件表、文件哈希。
4. 调用 `initialize(host_api, config)`；检查活动 Hook 订阅/状态。
5. 场景创建/加载按第 5.7 节执行；模拟期间按 Hook 表调用 `dispatch`。
6. 禁用/出错时：引擎记录扩展/组件错误；按策略停用组件或 ER；不得影响其他 ER（除 native fatal 无法隔离）。

### 7.3 CoreCLR Bridge（可选后端）

- Engine 侧只加载一个原生 Bridge（由引擎/安装包提供，或 mod 自带但需校验）实现相同 `extension_runtime` ABI。
- Bridge 使用 .NET hosting API（`nethost`/`hostfxr`）启动**一个** CoreCLR 运行时，加载托管 `Oreo.Extensions.CoreClrHost`。
- CoreCLR Host 根据 manifest 用 `AssemblyLoadContext` 加载各托管 Pack/组件程序集，调用其源生成入口；所有 Pack 共享同一 CoreCLR GC。
- 组件业务代码必须仍按 AOT 兼容方式编写；CoreCLR Host/Bridge 是唯一允许使用反射/ALC/动态加载的边界层。
- CoreCLR Host 也使用与 NativeAOT 相同的 Host API、Hook 分发、状态格式和确定性规则；SDK CI 同时跑两种后端的测试。
- v1 不做 ALC 卸载/热重载；进程退出释放。**自包含运行时包（self-contained）与依赖已安装 .NET runtime（framework-dependent）两种方式都支持**：二者是发布/运行时配置选择，由 manifest/engine 配置指定；默认发布可提供 self-contained 以免依赖用户环境，framework-dependent 作为可选项。
- 同一进程只能有一个 CoreCLR 运行时；不同 CoreCLR 版本不能并存；不要与 NativeAOT ER 混用来规避多 GC/诊断冲突（除非显式高级配置）。

### 7.4 构建与 Pack 工具

建议仓库布局（C# 侧可独立仓库/目录，不进入 Oreo 主构建）：

```text
Oreo.Extensions/
  src/Oreo.Extensions.Sdk/            # SDK API、特性、基类
  src/Oreo.Extensions.Generators/     # 源生成器 + 分析器
  src/Oreo.Extensions.PackTool/       # oreo-ext pack / manifest / 构建目标
  src/Oreo.Extensions.CoreClrHost/    # CoreCLR 托管 Host
  src/Oreo.Extensions.CoreClrBridge/  # 原生桥（或由引擎提供）
  samples/
  tests/
```

Oreo 仓库侧：

- 新增一个独立 crate（如 `ext-native`）实现 Loader/ABI 检查/可选 CoreCLR Bridge 发现/通用 Hook 宿主；尽量不修改 `src/sim` 现有逻辑，新增 Hook 调用点通过通用接口。
- 引擎 `Cargo.toml` 不依赖 .NET 构建；不把 C# SDK/生成器放进 Cargo workspace。
- 浏览器/wasm target 编译排除 native loader；无扩展时进入快路径。
- API schema 生成 Rust ABI 头/表与 C# 绑定；生成物版本化，放到独立 crate/目录，避免生成代码污染核心文件。

Pack 工具行为：

- `dotnet oreo-ext pack --project Pack.csproj --rid win-x64 --backend nativeaot`：
  - 编译/发布 NativeAOT 单库；
  - 生成 `manifest.json`，计算哈希；
  - 将输出放入 `Mods/<Mod>/extensions/win-x64/`（或指定目录）。
- `dotnet oreo-ext pack --backend coreclr`：
  - 发布托管 Pack 及 deps/runtimeconfig；
  - 生成 `coreclr` manifest 条目。
- 单个组件可 `dotnet publish -p:PublishAot=true` 输出独立 native 库，manifest 标记 `nativeaot-component`；推荐指南仍以 Pack 为主。

---

## 8. 对象访问与 API 范围

### 8.1 对象模型

- 对象句柄来自引擎稳定的对象 ID；按原版存储的 `stable_id` 不重用；句柄在存档/读档后保持有效。
- 类型：
  - `Techno`（Unit/Infantry/Structure/Aircraft）及其子类包装；
  - `House`、`Cell`、`SuperWeapon`、`Projectile`、`Anim`、`Overlay`、`TerrainObject`、`Team`、`Trigger`、`Wave` 等；
  - 类型句柄（TechnoType/WeaponType/WarheadType/ProjectileType/SuperWeaponType/Country/AnimType 等）。
- C# 层通过 SDK 强类型包装（如 `Techno`, `Building`, `Infantry`, `Projectile`, `Anim`, `House`, `Cell`）访问；底层全部是语义 Host API，不暴露指针。
- 禁止：返回 Rust 引用、结构体内部指针、任意字段偏移、进程地址；不提供 YRpp 式调用任意引擎函数。

### 8.2 属性、动作、查询

- 属性：通过 schema 定义类型/访问模式（读/写/规则期写/视图相关/可修饰）；`get`/`get_many`/`set` 由引擎 owner 执行；修饰器 `modify`/`unmodify` 由引擎统一保存/哈希。
- 动作：经过引擎既有状态转换（伤害、创建对象、转换、传送、换所属方、超武、AttachAnim、订单等）；动作的参数/结果在 schema 中定义。
- 查询：按 scope（对象/类型/House/Cell/超武等）、区域、owner、类型与 filter 条件分页查询；结果按稳定顺序返回；查询不修改状态。
- 批量：`get_many` 优先；高频路径可增加 schema 定义的只读快照 API（blittable 结构数组）作为可选能力，新增版本追加。
- 扩展状态：简单对象状态优先用引擎变量/修饰器；复杂结构用 C# 侧 `[SaveState]` 状态字典，以句柄为 key；引擎通过对象创建/销毁 Hook 通知。需要引擎热路径读的状态应建模为引擎属性/修饰器，不靠每帧回调。

### 8.3 对象可访问性边界

- 可通过语义 API 访问 DP/Phobos 行为复刻所需的全部公开游戏概念；未暴露的内部字段/函数通过扩展 API schema 增加通用入口，不在 C# 中绕过。
- 不提供“任意内存/任意函数指针”以换取安全、跨平台、存档/回放可维护性；这是规范硬约束。

---

## 9. 确定性与存档

### 9.1 确定性规则（模拟组件必须遵守）

1. 只通过 Host API 的 `frame`、`random` 获取时间/随机；禁止客户端时钟、`DateTime`、无种子 `Random`、`Guid.NewGuid`、`Environment.TickCount`。
2. 禁止线程、`Task`、`Parallel`、`async` 进入模拟；禁止跨扩展/跨线程共享可变状态。
3. 使用生成的确定性集合/RNG/定点类型；模拟算术优先整数/定点，避免跨平台浮点差异。
4. 不依赖 `Dictionary`/`HashSet` 遍历顺序、`string.GetHashCode`、对象地址/哈希码、finalizer 时序、GC 回收时机。
5. 序列化必须按规范排序；任何对局状态（Hook 订阅、组件状态、修饰器/变量）进入存档/hash。
6. 扩展目录/文件读取不参与模拟结果；INIT 配置/规则读取必须经由引擎提供的稳定接口。
7. 分析器对禁用 API 报错，CI 运行确定性/跨平台 hash 测试；SDK 不保证对违反规则的扩展提供确定性。

### 9.2 存档格式与流程

- 引擎存档包含：引擎本体状态、各 ER 元数据（runtime/component ID/version/ABI/状态长度/hash）、ER 状态字节流、Hook 订阅表。
- 扩展状态段由 SDK 序列化器生成；不允许 `BinaryFormatter`、运行时反射序列化。
- 读档检查：
  - 引擎版本/存档版本；
  - 扩展 manifest/组件 ID/版本/schema/ABI；
  - 状态长度/校验和；
  - 必要 Backend 兼容性（同组件版本下 NativeAOT/CoreCLR 状态应可互通；v1 默认要求相同 Backend，后续测试通过后放开）。
- 读档失败必须显式报告，不静默丢弃扩展状态。
- 联机/回放：扩展 manifest/组件版本/状态 hash 纳入房间校验；状态 hash 由引擎按规范对状态字节流/订阅表计算，NativeAOT/CoreCLR 结果必须一致（同版本/同规则/同后端或经测试的跨后端）。

### 9.3 迁移

- 每个组件状态有 schema 版本；组件可提供显式迁移函数（旧版本字节 + 当前版本）或在版本不匹配时拒绝读档。
- 结构变化只能通过新函数/字段追加和显式迁移，不能依赖旧字段内存布局。

---

## 10. 性能与质量要求

- **无扩展零开销**：没有加载任何 ER 时，引擎不构建 Hook payload、不调用 dispatch、不增加每帧/每事件路径成本；无 Hook 订阅时每个事件点只检查活动位/绑定标志。
- **绑定过滤**：对象/类型绑定使用与引擎现有扩展相同的侧表/标志机制；不为未绑定对象分配状态或调用。
- **批量访问**：提供 `get_many`/快照 API；高频循环不逐字段跨 ABI。
- **状态性能**：状态序列化/哈希只在规定阶段调用；可选择增量/周期 hash；基准覆盖存档大小和耗时。
- **实现约束**：引擎调用层无每帧分配；C# 热路径推荐 struct/Span/池化；避免 LINQ/装箱/临时大对象；避免 finalizer。
- **基准场景**：20k 单位/30 House；帧内对象更新回调、受伤决策、开火决策、状态保存/读取、启动/加载、GC 暂停；对比 NativeAOT Pack、CoreCLR、wasm、Rust 原生（上限基线）。
- **正确性**：跨 Windows/Linux/macOS（x64/arm64 视平台支持）构建；所有组件 CI 同时通过 NativeAOT 与 CoreCLR 编译/测试。

---

## 11. 安全、联机与兼容政策

- Native 扩展是本机任意代码：可访问进程内存、文件、网络，可崩溃/作弊。Manifest `trust` 不是安全边界，只是策略提示。
- **定位（已确认）**：仅服务自有 mod；联机只用于相同 mod 的玩家。接受 trusted mod 的 native 代码风险，不做公开第三方 mod 生态、签名白名单或公开联机防作弊设计。
- **联机校验**：房间/大厅必须要求相同扩展组件 ID/版本/schema/状态兼容；同一 mod 分发固定选择一种 Backend（NativeAOT 或 CoreCLR），**不允许同局跨 Backend**。manifest/文件哈希用于确认所有玩家使用相同扩展包，而不是安全沙箱。
- 官方 Wasm 模块继续作为浏览器、不可信 mod、需要沙箱/自动确定性的路径；两套机制可共存但互相独立。
- 引擎不得因为加载 native 扩展而改变 stock 路径的哈希/回放；扩展缺失时对应存档/回放按策略拒绝或忽略并明确提示。
- 许可证/署名：C# 扩展与 Oreo GPLv3 的兼容性由发行方确认；C# SDK/扩展分发时保留必要许可声明。

---

## 12. 里程碑与验收

### M0：ABI 与工具骨架

- 冻结本文档 v0.1 中的 ABI 命名/状态码/结构体约定；建立 API schema 仓库和生成器骨架。
- 建立 **Hook → Oreo 引擎调用点映射表**：逐项确认全局阶段、Techno/Anim/Projectile/House/SuperWeapon 的 Update/LateUpdate、生命周期、伤害/开火/弹体、渲染 pass 在 Oreo 中的具体函数和时序（对齐 DP 的 OnPut/OnUpdate/OnLateUpdate/OnRender/OnReceiveDamage/OnFire/OnDetonate/OnLaunch 等）。
- 引擎实现最小 Extension Host：加载一个测试 native ER，完成 describe/initialize/dispatch/shutdown。
- 输出一个最小 NativeAOT Pack（含一个组件）并完成加载；同时验证 NativeAOT 独立组件 DLL 的加载路径（V1 必须支持独立 DLL）。
- 验收：ABI 不匹配拒绝加载；无扩展时零调用；Engine 默认构建不依赖 .NET。

### M1：模拟扩展可用（DP 式组件/Hook + 核心决策，推荐默认路径）

**范围（已确认）**：M1 只做模拟侧，不含 UI/渲染/输入/自定义绘制；这些全部放 M3；DP SharpDX 不复刻，统一使用 Oreo 语义 UI/渲染体系。V1 同时支持 NativeAOT Pack（默认推荐，单 GC）和独立 NativeAOT 组件 DLL（每 DLL 一份运行时/GC）。

- **引擎 Hook（按 DP 模型）**：
  - 全局：`ScenarioStart`、`ScenarioEnd/Clear`、`LogicUpdate`、`LogicLateUpdate`；
  - 对象更新：Techno/Anim/Bullet（Projectile）/House 的 `Update`、`LateUpdate`（在各自 owner 的确定点调用，不统一堆到帧末）；
  - 生命周期：`OnPut/Birth`、`OnRemove/Destroy`（Techno/Anim/Bullet 等）；
  - 语义通知：`TechnoFireAt`（对应 DP `OnFire`，FireAt 入口的前置通知/动作）、`TechnoDeploy`、`TechnoStopCommand`、`TechnoKilledBy`/`TechnoKill`、`BulletDetonate`、`SuperWeaponLaunch`；
  - 决策：**必需** `TechnoReceiveDamage`（对应 DP `OnReceiveDamage` 入口的原始伤害可写语义，位于 shield/护甲之前）和 `TakeDamage`（最终结算伤害），以及弹体脚本必需的 `ProjectileFrame` + `Launch`；`DamageIncoming` 作为 wasm 兼容可选点；
  - 按功能需要追加的决策：`FireAllowed`、`Fire` shot plan、`TargetChanged`、`FatalDamage`、`MoveFrame`、`PathFound`、`ApproachPoint`、`DestinationSet`、`ProductionAllowed`、`ProductionQueued`、`CommandAllowed`、`Defeat`、`MissionStep`、`IdleMission`、`HarvestCell`、`CrushAllowed`、`DeployAllowed`、`Retaliate`（不要求 M1 全量启用）。
- **C# 组件框架（DP 兼容风格）**：
  - `Awake`/`Start`/`OnUpdate`/`OnLateUpdate`/`OnRender`/`OnDestroy` 基类；
  - GameObject/组件树、全局组件、协程、`UpdateBefore`/`UpdateAfter` 拓扑排序（SDK 内实现）；
  - Scriptable 接口：`IObjectScriptable`（Put/Remove/ReceiveDamage）、`ITechnoScriptable`（Fire/Deploy/StopCommand/KilledBy/Kill）、`IBulletScriptable`（Detonate）、`ISuperWeaponScriptable`（Launch）、`IAnimScriptable`、`IHouseScriptable`（按实际需要）；
  - `[SaveState]` 状态序列化/哈希，组件级异常隔离。
- Host API 基础集（属性/查询/动作/修饰器/Hook/日志/RNG）+ 首批属性/动作 schema。
- SDK 源生成器：绑定、组件注册、Hook 分发、状态序列化/哈希、Analyzer。
- Pack 工具：多组件聚合为一个 NativeAOT 库（默认推荐）；同时支持独立 NativeAOT 组件 DLL 的 manifest/loader；manifest 生成；构建安装路径。
- 存档/读档/哈希、场景生命周期、Hook 订阅持久化。
- 验收：两个组件同 Pack 共用 GC；独立 NativeAOT DLL 可加载并评测多 GC 开销；保存→重启→读取；跨平台构建；20k 单位基准；组件异常隔离（SDK 捕获/停用）；至少跑通一个伤害修改/护盾类脚本和一个弹体行为脚本。

### M2：CoreCLR 后端与同源兼容

- Native CoreCLR Bridge + 托管 Host；ALC 加载多 Pack；共享一个 CoreCLR GC。
- 同一组件源码/测试分别以 NativeAOT Pack 与 CoreCLR 构建并通过 M1 验收；状态字节流/hash 一致。
- CoreCLR 自包含（self-contained）与框架依赖（framework-dependent）两种分发模式按 RID 打包并测试；Manifest/选择策略测试。
- 验收：同一 manifest 两种后端可切换（每个 mod 固定选择一种分发）；同一局不做跨 Backend 联机；CoreCLR 运行时可接受地启动/内存。

### M3：UI/渲染/输入与 DP 迁移基础

- 客户端/表现层 Hook（DP 模型）：`ObjectRender`、`TacticalRender`/`TacticalLateRender`、`ScreenRender`/`ScreenLateRender`/`ScreenSpaceRender`、侧边栏绘制、鼠标事件/滚轮、PointerExpire；这些回调只允许修改表现层/组件表现状态，不写模拟状态。
- 客户端/UI 命令 API（节点/绘制命令/输入/音频等，具体 schema 另立附录）；**复用 Oreo 的 UI 布局/节点树/状态模板/渲染管线，batch draw command 为主，ObjectRender 仅可选**；**不复刻 DP 的 SharpDX/WinForms 自绘，统一使用 Oreo 渲染**。
- 迁移 2~3 个代表性 DP 行为（事件/决策型 + 每对象更新型 + UI/渲染型）到 C# 组件，验证可访问性缺口。
- 基于实际缺口补充通用 Hook/API，而不是按功能写引擎特例。

### M4：性能与发布

- 完成完整基准、跨平台/联机/回放测试、错误诊断、文档/模板。
- 决定 NativeAOT Pack 与 CoreCLR 的默认推荐与支持矩阵；收敛未决问题。

---

## 13. 未决问题

1. API schema 的初始属性/动作/Hook ID 从 `wasm-ext` 复用多少、哪些重新分配？Hook payload/result 是否完全与 wasm 对齐？
2. `ObjectUpdate` 等每对象 Hook 的精确时机（对象 turn 前/后）及与现有模拟阶段的关系；是否需要 batch dispatch API。
3. NativeAOT Pack 中多个组件的启用/禁用 API 及对 Hook 订阅的影响；动态启停是否允许在对局中发生（默认建议：组件级启停，订阅表随之更新，不在对局中卸载 native 库）。
4. ~~CoreCLR 运行时分发策略~~：已决定两种都支持（self-contained 与 framework-dependent，作为构建/发布配置）；仍需定具体版本策略/默认值。
5. v1 是否包括 `ini_register`/trigger 集成、地图触发器调用 C# action，还是延后。
6. ~~UI/渲染 API 的复用方式~~：已决定复用现有 Oreo UI 节点/布局/状态模板/渲染管线，batch draw command 为主、ObjectRender 可选、不考虑 DP SharpDX；具体节点/draw command schema 另立附录。
7. ~~联机策略细节~~：已确认仅服务自有 mod、同 mod 联机、接受 trusted native；同一 mod 固定一种 Backend，不允许同局跨 Backend；不做公开第三方/防作弊设计。
8. 状态 hash 的频率/增量策略，以及领域内状态大小上限。
9. 是否需要只读批量快照 API；其结构由 schema 自动生成还是手写。
10. 是否允许扩展在仍 AOT 兼容的前提下做文件/配置读取；由 Host API 开放还是允许 .NET IO（影响确定性与安全）。
11. ABI 1.0 冻结时间；当前以 fork 为主，未来是否/何时向 Oreo 上游提交通用 Loader/Hook 改动待定。

---

## 14. 后续工作包（按依赖排序）

1. **Hook/API 映射调研（最优先）**：对照 Oreo 源码，把第 6.7/6.8 节的 DP Hook、核心决策和渲染/输入 Hook 映射到具体引擎调用点、阶段、时序和可访问数据；产出“Hook → 调用点 → payload/result”表，确认哪些现成调用点可复用。
2. **API schema v0**：定型属性/动作/Hook/枚举/结构与 ID；决定与 `wasm-ext` 表的复用/映射；生成 Rust ABI 与 C# 绑定骨架。
3. **引擎 Extension Host / Loader（M0）**：`ext-native` crate、native 加载与 ABI 校验、Host API 基础、Hook 分发与绑定标志、manifest；先接一个测试 ER。
4. **C# SDK/源生成器/Pack 工具**：组件特性、Hook 回调、组件树/协程/排序、AOT 导出、状态序列化、Analyzer、单 Pack 发布；先做 DP 风格组件框架。
5. **核心 Hook/决策实现（M1）**：全局/对象更新与生命周期 → `TechnoReceiveDamage`/`TakeDamage` → `ProjectileFrame`/`Launch`；再按 DP 迁移所需补生产/命令/移动/任务等决策。
6. **存档/确定性/性能基线（M1/M4）**：状态导出/导入/hash、Hook 订阅持久化、跨平台/跨后端一致性、20k 单位基准、GC/分配监控。
7. **CoreCLR 后端（M2）**：Bridge + 托管 Host + ALC，复用同一 schema/源码/测试；运行时按 RID 打包。
8. **客户端/UI/渲染（M3）**：DP 表现层 Hook、UI/绘制命令 API、输入/鼠标、渲染性能策略；完成 UI/FX 类 DP 行为迁移。
9. **测试与发布（M4）**：跨平台 CI、联机/回放/存档兼容、安全策略/白名单、模板/文档、ABI 1.0 冻结评审。

---

## 15. 引擎调用点/时序调研结论（2026-12-16）

### 15.1 伤害 Hook 的精确语义与 DP 映射

DP 的 `TechnoClass_ReceiveDamage_Components` 挂钩在 `TechnoClass::ReceiveDamage @ 0x701900` 入口（`ComponentHooks/TechnoComponent.cs`），参数为：

```text
TechnoClass* this
int* pDamage                 // 原始 incoming damage，可写
int  distanceFromEpicenter
WarheadTypeClass* pWH
ObjectClass* pAttacker       // 可为非 Techno 或空
bool ignoreDefenses
bool preventPassengerEscape
HouseClass* pAttackingHouse
```

此时尚未做护甲、Verses、衰减、最小伤害和最终扣血；DP 脚本直接改 `pDamage.Ref` 会改变后续整个结算（DP 中约 63 个 `OnReceiveDamage` 实现，多个脚本把 `pDamage.Ref` 设为 0 或乘系数）。因此它与“最终伤害修改”不是同一个点。

Oreo 现有伤害路径（`src/sim/combat/world_receiver.rs`、`receiver_health.rs`）顺序：

1. 接收 `EntityDamageEvent`，`caller_damage` 记录初始伤害；
2. `FootClass::ReceiveDamage` 的 parasite prefix（`foot_receive_damage_parasite_prefix`）；
3. **Phobos shield** 的 `pre_receive_damage`（现有原生路径）；
4. Wasm `DamageIncoming`（`damage_incoming_ask`）：在 shield 之后、Unkillable/护甲 dividers/最小伤害之前；
5. `resolve_receive_damage_with_input`：护甲/Verses/衰减/最小 1、warhead gates 等；
6. `object_health::commit` → `receiver_health::decide_damage`：Wasm `TakeDamage` 决策，在 cull 之后、正伤害 sign dispatch/写入 Strength 之前，只对正伤害询问；
7. 写入 Strength，`TakeDamage` 交付事件，随后 `FatalDamage` 等。

因此决定：

- **C# `TechnoReceiveDamage`（DP 兼容，SDK 可别名 `OnReceiveDamage`）** 插在步骤 2 之后、步骤 3 之前，也就是 `TechnoClass::ReceiveDamage @ 0x701900` 的入口语义：Foot parasite prefix 后、Phobos shield/护甲/min1 前。参数对应 DP 的 `pDamage/distance/warhead/attacker/ignoreDefenses/preventPassengerEscape/attackingHouse`；返回值/结果写回 `caller_damage` 与下游 `receiver_event.damage`，使 shield、护甲和最终伤害都看到修改后的原始伤害。设为 0 时应抑制后续伤害并保持“跳过最小伤害”语义；要在引擎实现时显式覆盖 `skip_low_damage_check` 的条件。
- **Wasm `DamageIncoming`** 保持现有语义和位置（步骤 4，shield 后、护甲/min1 前），作为 wasm 兼容点可选暴露给 C#；**不作为 DP `OnReceiveDamage` 的主映射**，因为它在 shield 之后，且 wasm 语义会对 ignoreDefenses/免疫/零伤害等跳过。
- **`TakeDamage`** 对应步骤 6 的最终结算伤害（仅正伤害），用于最终伤害调整/Phobos 式效果；不能替代 DP 的原始伤害修改。
- **`FatalDamage`** 在死亡流程的计划阶段（`receiver_death`/`death_plan`）可选暴露，用于死亡计划修改。
- **DP 的 `OnFire`** 挂钩在 `TechnoClass::FireAt @ 0x6FDD50` 入口（不是 Fire 发射完成后的 delivered 事件）。C# 应命名为 **`TechnoFireAt`（SDK 别名 `OnFire`）**，在 Oreo `FireAt` 路径入口、发射数学/`Fire` shot plan 决策之前调用；它是通知/动作点（无返回值），组件执行的动作可以像 DP 一样影响后续开火。Wasm 的 `Fire` delivered 是开火完成后事件，`Fire` decision 是 launch math 后有解时、创建 bullet 前的决策；两者不应与 DP `OnFire` 混用。若需要 veto 或改变 shot plan，再额外启用 `FireAllowed`/`Fire` 决策。

### 15.2 各对象类别 Update/LateUpdate 的调用点

DP 的 hook 地址与 Oreo 当前调用点初步映射如下（“待核对”项需在实现 M0 时对照 IDA/引擎测试固定）：

| C# Hook | DP 地址/含义 | Oreo 调用位置 | 时序要点 |
|---|---|---|---|
| `LogicUpdate` | `0x55AFB3`，`LogicClass::Update` 头部（早于 trigger poll） | Round 44 实测在 `run_logic_suffix` `first_step == 0` 开头、`SessionCommands` 之前（不是 DP Triggers head；frame 为 1-based committed tick，与 FrameEnd 一致） | 在 trigger poll 前；与 Ares hook 的先后需固定/测试 |
| `LogicLateUpdate` | `0x55B719`，`LogicClass::Update` 尾部 | 预计在 `FrameStep::Factories` 之后、`FrameStep::Houses` tail 之前（**待核对 0x55B719 对应点**） | 不是帧尾；House tail 之后才是 commit/pending-delete |
| `ScenarioStart`/`ScenarioClear` | DP `Scenario_Start1`、`Scenario_ClearClasses` | Oreo scenario 初始化/清理边界 | 读档不触发 ScenarioStart（见 5.7） |
| `TechnoUpdate` | `0x6F9E50`，`TechnoClass::AI` 入口 | `run_live_object_turn` 中 `object_ai_visit_one_with_effects` 入口（`FrameStep::LogicVector` 的每个 Techno 槽位） | 在原生 TechnoAI 之前；之后同一对象还会执行 Foot 移动/开火/facing |
| `TechnoLateUpdate` | `0x6FAFFD`/`0x6FAF7A`，`TechnoClass::AI` 尾部返回路径 | `object_ai_visit_one_with_effects`/Techno AI 的**出口路径**（所有正常返回），在回到 `run_live_object_turn` 执行移动/开火之前 | **不是 object turn 结束，更不是帧末**；要覆盖与 DP 相同的出口分支 |
| `AnimUpdate` | `0x423AC0`，`AnimClass::AI` 入口 | `Simulation::visit_anim` 入口（在 `FrameStep::LogicVector` 的 Anim 槽位及 `FrameStep::LocalAnims` 都会调用） | 两个调用阶段都需触发，顺序随所在阶段 |
| `AnimLateUpdate` | `0x42429E`、`0x42437E`、`0x4243A6`、`0x424567`、`0x4246DC`、`0x424B42`、`0x4247EB`、`0x42492A`、`0x424B29`、`0x424B1B` 等 `AnimClass::AI` 返回路径 | `visit_anim` 对应的正常出口/返回分支 | 需覆盖这些分支，不能只在帧末或只在 LogicVector 末尾调用；建议在 `visit_anim` 内部按返回路径插通用出口回调 |
| `BulletUpdate` | `0x4666F7`，`BulletClass::AI` 入口 | Oreo projectile 的 object visit（`projectile_frame_ask`/`projectile_motion` 所在路径）；**并行纯飞行路径必须排除注册了 C# Bullet Hook 的弹体或转为串行** | 不得在 `parallel_bullets` 的 parallel pure-flight 中回调 C#；顺序按 LogicVector |
| `BulletLateUpdate` | `0x466781`/`0x467FEE`，`BulletClass::AI` 出口路径 | 同上 projectile visit 的出口 | 与 BulletUpdate 同一次串行 visit |
| `BulletDetonate` | `0x4690B0`，`BulletClass::DetonateAtCoord` | Oreo 弹体引爆/`DetonateAtCoord` 提交路径 | 通知；不得在并行计算中调用 |
| `TechnoPut` | `0x6F6CA0`，`TechnoClass::Unlimbo` | Oreo Unlimbo 生命周期路径 | 待核对具体插入点；作为对象进入世界通知 |
| `TechnoRemove` | `0x6F6AC4`（DP 调用 OnRemove） | Oreo Techno UnInit/移除生命周期路径 | 待核对地址对应；可用生命周期移除通知 |
| `HouseUpdate` | `0x4F8440`，`HouseClass::Update` 入口 | `house_rung` 中 `houses.order()` 的每个 House 体入口（`FrameStep::Houses` tail） | 在 Factories 之后；每 House 一次，无 DP House LateUpdate |
| `SuperWeaponLaunch` | `0x6CC390`，`SuperClass::Launch` | Oreo `fire_super_weapon`/Launch 事务入口（超武发射路径） | 不是逐帧 Hook；通知/动作点 |

Oreo 主帧顺序（`FrameStep::LOGIC_STEPS`，见 `src/sim/world/master_frame.rs`）：

```text
SessionCommands → AdmitCommands → Triggers → Shroud → Lighting
→ IceGrowth → OreGrowth → IceSolidify → BombList → Kamikaze → TeamScript
→ DiskLasers → LightningStorm → Radiation → LogicVector → Wakes → Vision
→ TerrainNavigation → LocalAnims → IonBlasts → CrateRegen → Factories
→ (tail) Houses → FrameCommit → PendingDelete
```

跨类别/同帧时序结论：

1. **LogicVector 是主要逐对象更新阶段**：串行路径按 `LogicClass` 活动对象向量顺序访问 Techno/Bullet/Anim 等；优化路径把实体 phase 1–3 与 Phase 4 的非实体（4a Bullet、4b Anim、4c 其他）分开。C# per-object Hook 只能在串行/确定的提交点调用，不能放入并行 pure-flight/pure-anim 计算；因此有 C# Hook 的对象必须从对应并行批处理中排除或走串行路径，必要时接受部分并行度下降。
2. **LocalAnims 在 LogicVector 之后**：本地/表现 anim 的 `visit_anim` 在该步骤调用；如果 C# Anim Hook 在该对象上注册，它在此阶段也触发，因此 Anim Hook 可能在一帧内与 LogicVector 的 anim 顺序分开。DP 的 `AnimClass::AI` 对两处调用都应生效。
3. **Factories 之后才是 Houses**：HouseUpdate 在 tail 的 `house_rung` 中逐个 House 执行（`houses.order()`），不参与 LogicVector 的逐对象顺序。
4. **“Update 在 owner 更新/AI 入口、LateUpdate 在同一个 owner 更新/AI 出口”成立；但“Update 在对象 turn 最前、LateUpdate 在对象 turn 最后”不完全成立**：对 Techno，DP 的 OnUpdate/OnLateUpdate 都在 `TechnoClass::AI` 内部，LateUpdate 发生在 Foot 移动/开火之前；对 Anim，LateUpdate 要覆盖 `AnimClass::AI` 多个出口；对 Bullet，要覆盖 `BulletClass::AI` 出口并避开并行批处理。不要把它们统一挪到帧首/帧尾。
5. **帧级别的全局 Hook**：`LogicUpdate` 在 trigger poll 之前（与 Ares `LogicClass_Update_1000` 同地址区域）；`LogicLateUpdate` 在 Logic 主体末尾、House tail 前，具体 `0x55B719` 位置需在实现时验证；Scenario 清理/结束在各所有者收尾后。

### 15.3 Render Hook 成本评估与 UI/渲染 API 选择

初步评估（基于 Oreo 渲染/UI 结构，需后续性能实测）：

- Oreo 渲染已按批量 sprite/实例组织（`render/batch.rs`，`SpriteInstance`）并使用 presentation frame（`app/presentation/frame.rs`）供绘制读取；UI 模块的战场覆盖层（`app/ui_modules/field.rs`、`status.rs`）也是先收集 `StatusObject`/`WorldCmd` 再批量生成绘制实例。
- 每对象 `ObjectRender` 回调意味着引擎在绘制每个对象时跨 C ABI 调一次 C#；成本随可见对象数线性增长。按 20k 可见对象、每次回调边界+简单 C# 逻辑估算，一帧就是 20k 次跨边界调用（即使仅有少量对象注册 Hook，也需要为未注册对象做绑定位检查）。此外渲染在 presentation/main 线程、读取的是 presentation snapshot，C# 只能看到快照状态，且需要保证不写模拟状态。
- 对 DP 的实际使用，`OnRender` 在 DP 脚本中是少数（抽查约 7 个实现），多数特效可以用动画/粒子/绘制命令批量表达；真正需要每对象回调的场景是少数自定义绘制对象。

决定：

1. **客户端渲染 API 以 batch draw command 为主**：C# 每渲染帧（或组件状态变化时）提交统一 `DrawCommand`（sprite/anim/shape/text/bar/line/particle/世界标记等，带 layer/pass、排序键、变换、世界/屏幕空间、clipping、来源/权限），引擎把它们合并进现有渲染批处理/管线；不提供 C# 直接操作 wgpu/GPU 对象。
2. **`ObjectRender` 仅作为可选兼容 Hook**：只有绑定了渲染组件的对象才触发；回调只接收对象句柄/只读快照并能提交该对象的 draw commands，不得写模拟状态；引擎在收集阶段串行/确定顺序调用。使用前须以目标平台基准测试；若对象数量大，优先改用每帧一次客户端渲染回调 + draw command 列表。
3. DP 的 `Tactical_Render`/`Tactical_LateRender`、`GScreen_Render`/`LateRender`/`ScreenSpaceRender`、Sidebar 绘制对应引擎表现层的**渲染 pass/阶段 Hook 或 draw command 的 layer**，不进入模拟/存档/哈希；客户端模块可注册 pass 回调，但每个 pass 的回调数量/工作量受限并批量提交。
4. **UI 复用现有 Oreo UI 布局/节点/状态模板，不另起一套**：
   - 静态布局继续用 `veraui.ini`（mod）和地图 `[VeraUI]`；C# 客户端组件通过同一节点树查找/创建/修改/删除节点，权限/来源/玩家布局编辑行为与 wasm 客户端模块一致，不覆盖玩家自定义布局。
   - 世界空间血条/护盾条/数字/图标等优先复用现有 **status templates**（`[VeraStatus]`/`client_status`）及其 amount/variable 绑定、隐藏原生条等机制；C# 可以注册/更新模板，或对模板无法表达的复杂图形使用 draw command。
   - 需要新控件类型时扩展现有节点/控件 schema（通用节点 kind），而不是让 C# 自绘 WinForms/SharpDX 界面；需要任意图形/特效时走 draw command 覆盖层。
   - C# 客户端回调（UI/渲染/输入）运行在 presentation/main 线程，只读 presentation 视图；写模拟只能通过既有命令/消息通道（与 wasm 客户端模块一致）。

**DP SharpDX/WinForms 自绘不在范围内**：DP 的 `Extension.UI`/`Extension.FX` 中依赖 SharpDX/自绘的目标效果，一律用 Oreo 的 UI 节点、状态模板或 draw command 重写；不再引入第二套 GPU/窗口 UI 栈。

这把“复用”落到具体层：**复用 Oreo 的 UI 数据模型/布局/状态模板/渲染管线，C# 通过句柄/命令 API 接入；不要求把 Oreo 的 Rust GUI 库直接暴露给 C#，也不允许第二套独立 UI 渲染栈。**

### 15.4 CoreCLR 运行时分发

按用户确认，两种模式都支持，作为构建/发布配置（而非互斥架构）：

- **self-contained**：托管 Pack 随附对应 RID 的 .NET 运行时（或由引擎/安装包提供统一运行时分发），用户无需预装 .NET；体积较大，适合开箱即用/发行版。
- **framework-dependent**：依赖用户已安装的兼容 .NET runtime，Pack 体积小；Bridge/hostfxr 负责探测和版本校验，不兼容时给出明确错误。
- 两者共享同一托管 Pack、同一 ABI/状态格式；manifest/engine 配置声明所需模式与最低 runtime 版本。仍遵守“进程内一个 CoreCLR runtime、不做多版本并存、不与 NativeAOT ER 常规混用”的规则。

### 15.5 仍需在 M0 验证的点

- `LogicLateUpdate` 的 `0x55B719` 对应 Oreo 精确位置（Factories 之后、House tail 之前的哪一点）以及它与 Ares 全局 Hook 的先后；
- `TechnoRemove` 的 `0x6F6AC4` 与 Oreo UnInit/DeInit 路径的精确对应；
- Anim `LateUpdate` 多个出口分支与 Oreo `visit_anim` 的 all-return 路径是否一一对应；
- Bullet Hook 激活时 `parallel_bullets` 的排除策略及对 20k 单位并行度的影响；
- `TechnoReceiveDamage` 结果 0/负值/ignoreDefenses 路径对 `skip_low_damage_check` 和后续 shield/护甲/最小 1 的影响，需要与 DP 行为测试对照；
- ObjectRender / draw command 的真实渲染开销和 C# 提交批量上限（M3 基准）。

---

## 16. 已确认的产品/范围决策（2026-12-16）

1. **服务对象**：C# 扩展层服务自有 mod；联机只用于相同 mod 的玩家。接受 trusted native 扩展；不设计公开第三方 mod 生态、签名白名单或公开联机防作弊。
2. **V1 形态**：V1 同时支持 NativeAOT Pack（默认推荐，一个 GC）和独立 NativeAOT 组件 DLL（运行时加载，每 DLL 一份运行时/GC）；CoreCLR 作为另一可选后端（共享一个 GC，M2 完成）。组件的启用/分发 backend 固定由 mod 作者选择。
3. **M1 范围**：仅模拟侧（DP 风格组件/Hook + 核心决策 + 存档/哈希）；UI、渲染、输入、自定义绘制放 M3。首批原型为一个伤害/护盾类行为和一个弹体行为。
4. **UI/渲染**：复用 Oreo 现有 UI 布局/节点树/状态模板/渲染管线；batch draw command 为主，per-object `ObjectRender` 可选；**不复刻 DP 的 SharpDX/WinForms 自绘，统一使用 Oreo 渲染**。
5. **维护方式**：当前以 fork 为主；引擎侧仍保持独立 crate/feature、additive 通用 Hook，便于将来再决定是否向 Oreo 上游提交。
6. **联机**：同 mod 玩家必须使用同一 Backend（NativeAOT 或 CoreCLR）和同一扩展 manifest/版本/schema；不允许同局跨 Backend；manifests/hash 用于一致性校验，不承担安全沙箱。
7. **CoreCLR 分发**：self-contained 与 framework-dependent 两种都支持，由构建/发布配置选择。

---

## 17. 原型实现状态（2026-12-16，Round 39）

本文档仍是目标规范；当前可运行原型的准确状态、证据与限制以 `I:\vera\NIGHTLY-ACCEPTANCE.md` 为准。摘要如下：

> 偏差条目结构化跟踪见 `I:\vera\DEVIATIONS.md`（D1–D12）。

> **Round61 canonical 注记（2026-12-20，优先于本节 Round39 摘要）**：§17 是 2026-12-16/Round39 的原型状态快照，历史条目保留作历史。**当前 canonical 状态以 [DEVIATIONS.md](<I:/vera/DEVIATIONS.md>) 顶部“⚠ 更正（Round 61）”块与 [ledger-correction-r61-2026-12-20.md](<I:/vera/docs/acceptance-history/ledger-correction-r61-2026-12-20.md>) 为准**：D19 的“缺 48 条编译期源资产/等上游/ENV 阻塞”前提已于 Round57 撤销（真实资产是 `HEAD` 中 tracked 的真实 blob，仅被 sparse-checkout/skip-worktree 隐藏；已恢复并构建/启动真实 `vera20k.exe`，Round58–60 真实客户端 `-SPAWN -NOAUDIO` 自动加载/执行多类 C# pack）；D19 现为 **PARTIAL**，仅 Hook 2/3 语义 OPEN。D1/D12 = **PARTIAL**（Round60 Phase B1 headless CPU + 真实 Rust 类型 `ExtUiHost`/mailbox/C# guarded `UiHost` 已完成；真实 app GPU/输入接线是 R61 进行中待办）。D6 = **PARTIAL**（真实客户端自动拉起/Mods 自动发现已验证；runtimeconfig hash/状态提示/显式卸载/fast loop/完整零售 E2E 待办）。D4 WAIVED（Round60 全量 6544 passed / 11 WAIVED failed / 605 ignored = 7160 total）；D10 DEFERRED；其余状态见 D 表。

- **Extension Host/配置发现**：已实现 manifest（spec RID 映射/旧数组）、`Mods/` 扫描、trust、路径逃逸、sha256、组件 schema 校验、coreclr bridge/runtimeconfig 与多 pack `packs` 列表、framework-dependent 分发目录布局验证。
- **M1 Hooks**：schema 暴露 21 个 Hook 且全部有引擎调用点；`ScenarioStart`/`ScenarioEnd`（2/3）为 deferred（从 schema/ext_probe 移除，`deferred_hooks` 记录，SDK 常量/生成器分支保留 reserved），**Round 12 曾记为 D19 `PARTIAL`/ENV 阻塞，不计完成；〔Round61 更正：D19 现为 PARTIAL，资产/构建/环境阻塞已于 Round57 撤销；“ENV/缺 48 条资产/等上游”口径作废，仍 OPEN 的只是 Hook 2/3 schema/engine callsite/生命周期与确定性测试语义缺口；见 DEVIATIONS.md 顶部更正块〕**；`FrameEnd`/`TechnoReceiveDamage`/`TakeDamage`（1/16/17）已补齐 world 上下文并走 safe 框架（`decision_hooks_have_world_context` 验证）；`TechnoReceiveDamage`/`TakeDamage`/`ProjectileFrame`/`Launch` 等核心决策与状态存档/哈希已接入；少量 Hook 时序仍为粗粒度原型（见 `hook-callsite-mapping.md` §7 与 `specs/reentrancy-safety-rfc.md`）。
- **Host API**：见 `specs/api/oreo-ext-api-v0.json` 的 `implemented_*` 字段与 `hook-callsite-mapping.md` §7；Get **16 项**（含 TypeNameHash 26）、Set 6 项属性、全部 19 个 Action 均已实现；modifiers（38–43）经 `Modify`(1022) 与独立 `modify` 回调接入 `ModifierStore`（rate 刷新与 ModifierStart/Stacks/Expire 事件已接入）。19/19 个 Action 均有 ActionProbe 三组件真实引擎帧专项断言；Pack.All 的 ShieldComponent 与 fake-host 探针作为补充/回退覆盖。Host get/set/action 具备重入深度上限（>32 返回 7）；**D14 已于 Round 7 `CLOSED`**（只读世界 + 入队 + 安全点 drain）；D20 为 `PARTIAL`（v0 staged 契约已文档化+测试）。
- **Host API（Round 22）**：`OreoHostApi` 72→80，新增独立 `modify(subject, property, op, value, frames, source, group) -> handle` 回调与 SDK `ExtensionContext.TryModify`；modifiers 同时支持 `Modify`(1022) 与直接回调（`source`/`group` 进入 `Modifier`/group 计数/同组替换，origin 仍为 `ModuleSource::Map`）；D5 关闭。19/19 Action 真实帧断言保持。
- **并行门控与 capability mask**：`OreoRuntimeDescriptor.capabilities` 以 bit `hook_id`（1..=23）声明运行时可能处理的 Hook；生成器按 `[OreoHookBinding]` 聚合（无绑定/空=全部，legacy 0=全部）；engine/bridge 据此仅对确实需要的逐对象/飞行 Hook 关闭并行路径；`Pack.FrameOnly`（仅 FrameEnd）真实帧测试验证并行路径保持启用；**D15 CLOSED**。
- **D15 已关闭（Round 19；Round 39 release 刷新）**：`bench-gating.ps1` 实测 48 MTNK×12 tick（release test profile，2 轮取 min）：none 2.28ms / FrameOnly 1.24ms / TechnoOnly 1.47ms，FrameOnly 保持并行路径，TechnoUpdate 绑定关闭并行路径（单轮仅约 1–2ms，数字受机器负载影响，仅作门控验证，不作性能排序；历史 debug 记录 36.20/39.41/79.44ms 与 32.39/31.96/63.98ms 仅作历史）。
- **D14 拒绝路径测试（Round 20）**：`host_callbacks_refuse_over_depth_and_foreign_thread` 验证超重入深度（host get/set/action 返回 7）与外部线程（返回 2）；Round 7 后安全模型已收口为 `CLOSED`（只读世界 + 入队 + 安全点 drain；无 raw→`&mut`）。`GameObject`/协程/`OnRender` 标记为 preview helper（D16 `PARTIAL`）；`OreoScript`/`ScriptManager` 等 `Oreo*` 命名已正式保留（D17 CLOSED）。
- **ProjectileFrame/Launch payload 映射（Round 24）**：字段语义/剩余缺口已写入 `specs/api/README.md`（D8 `PARTIAL`：`data0/data1` 与 `ProjectileStep.data` 对齐、Launch 结果 canonical `PathSpec`；Launch 输入缺 `data[16]`/`flags`/`origin[3]` 与引用编码）。
- **P1 重入安全（D14 CLOSED，Round 7 收口；Round 12/13 补充 D20 契约）**：`specs/reentrancy-safety-rfc.md` 方案 A 落地；safe 路径默认，`CURRENT_WORLD` 只读 `*const Simulation`；回调只读 Get、全部 19 Action/Set/Modify 入队；回调返回后自身 `&mut Simulation` 安全点 drain，直接调用 `apply_host_action`/`apply_host_set`/`apply_host_modify`（drain 内无临时 WorldGuard、无 raw→`&mut`）；嵌套 Hook 使用独立 safe frame。**Round 42/43 更新**：D20 已由用户确认并落地 1C（权威真值读取、无 overlay、写仅返回 accepted receipt、固定安全点 FIFO drain；v0 staged 契约废弃）；Remove 递归/重复与决策 16/17 只读已加固；D11 多 pack 顺序链式生效；UI Phase A headless VUI1 完成（真实 UI Phase B 待 extension-enabled Oreo.exe/上游源码）。此处 Round 12/13 旧句仅历史背景，当前状态以 `DEVIATIONS.md`/`NIGHTLY-ACCEPTANCE.md` Round 43 为准。，新增 `staged_readback_contract_v0`；D20 为 `PARTIAL`（契约+测试落地，精确化按需；用户确认前不作既成产品决策）；D19 纠正为 `PARTIAL`（Hook 2/3 仍缺，ENV 阻塞）；Miri 未运行。〔Round61 更正：本行是 Round42/43 时期历史记录，其中“真实 UI Phase B 待 extension-enabled Oreo.exe/上游源码”“D19 …ENV 阻塞”“D20 为 PARTIAL”均为旧口径；**D20 已由 1C 契约 CLOSED；D1/D12 现 PARTIAL（真实客户端已存在；Round60 Phase B1 headless CPU + 真实 Rust `Gui`/`HudPaint` 类型完成，真实 app GPU/输入接线为 R61 进行中）；D19 现 PARTIAL，仅 Hook2/3 语义 OPEN，资产/环境阻塞已于 Round57 撤销**；当前以 DEVIATIONS.md 顶部更正块为准〕。
- **实例级 Script 模型**：设计草案见 `specs/script-instance-model.md`（D18 PARTIAL：L1 全局组件已实现；L2 类型级绑定 / L3 实例级 Scriptable 尚未实现，MVP 计划先 SDK 侧复用现有 Hook，再下沉引擎级过滤与 SuperWeapon/Projectile 实例句柄）。
- **实例级 Script MVP（Round 12–18，Round 8 类型绑定，Round 12 P0 整改，Round 13 恢复闭环，Round 14–16 垂直切片，Round 17 最小类型过滤）**：SDK `OreoScript`/`ScriptManager` 支持按 handle 分桶 + 桶内按 ScriptId 排序路由、异常隔离、Remove/Convert/Owner 生命周期、SuperWeapon `OnLaunch` 与 Projectile/Bullet `OnUpdate`/清理。**Round 12 P0**：移除每对象 Update 的 `SaveState()`/Base64 全量同步；`OreoExtensionBase.OnSaveState/OnLoadState` 由生成器在真实保存/加载边界调用；`ScriptManager` 二进制 v3（attached+pending）按 handle/scriptId 确定排序；组件版本 1.1.0 拒绝旧布局。**Round 13 恢复闭环**：新增 `ScriptManager.BindScript` 工厂注册，fresh runtime `ReadState` 对 attached 条目立即工厂实例化（缺工厂退回 pending），并静默移除不在读入状态内的 stale Attached（不触发 `OnRemove`）；`ScriptsDemo`/`ProjectileScriptDemoComponent` 注册工厂并传入 `_context`；直接校验 `artifacts/script-state-check` 与引擎 `script_state_load_reconciles_stale_attached` 通过。**Round 14–17 垂直切片 + 最小类型过滤**：`TypeBindingProbeComponent` 版本 1.1.0 持久化其 `ScriptManager` 并注册 `TypeBoundScript` 工厂，`TypeBoundScript` 持久化 `_updates`；新增 `script_snapshot_replay_with_type_binding`（MTNK+GRIZ、Counter/TypeBound/Faulty、`GameSnapshot::save` + `load_validated` + 重放一 tick；扩展状态字节/credits 与原始后续一致；合成竞技场需重同步 logic membership，全量 state hash 不复现属 D3/D4 非扩展世界缓存）；既有 `runs_real_frames_with_native_hooks_and_state_hash` 改为 `load_validated` 修正 unchecked load 假阳性；`bench-scripts.ps1` 复测 16→48 MTNK：tick 52.3→144.8 µs/tick、state 1059→2339B、保存 12.5→27.1 µs（近线性；单机毫秒级数字受负载影响）。**L2 类型绑定 MVP（Round 8）**：`OreoProperty.TypeNameHash = 26`、`ScriptManager.HashTypeName/BindType/SyncTypeBindings`、`TypeBindingProbeComponent`（GRIZ 自动挂载）；`type_binding_auto_attach_by_type_name` 验证 credits +22。**Round 17 最小类型过滤**：`[OreoTypeBinding]` 生成声明 + engine Hook 6/7 `Reserved0` subject type-name FNV-1a 哈希 + 生成 `AcceptsSubjectType`/`FilterComponents`；`TypeBindingProbeComponent` 移除 TypeNameHash Get/SDK `_typeBindings` 扫描；不改变 ABI/descriptor 尺寸。D18 仍 `PARTIAL`（descriptor/运行时级跳过、Bullet/Anim 过滤、SuperWeapon generation、真实零售场景垂直切片待做；Projectile 非引爆清理已于 Round 10 接入：`projectile_non_detonation_cleanup` 验证 +5）。
- **UI 接入（Round 21，历史）**：独立 `UiFramework`/`UiSoftwareRenderer` 冻结为 preview；正式映射方案、`Submit`/`PollInput`/`QueryScreen` 协议、Phase A headless → Phase B 真实渲染/输入接入与 MVP 验收切片见 `specs/ui-integration.md`。**〔Round61 更正：D1 现为 `PARTIAL`，不是 `OPEN`；Round60 Phase B1 已完成 headless CPU + 真实 Rust `Gui`/`HudPaint` 类型 `ExtUiHost`/mailbox/HostApi144/C# guarded `UiHost`；真实 app 的 `MatchState`/`render_frame`/GPU upload+draw/redraw gate/真实 pointer+keyboard callsites/teardown/真实 `-SPAWN -NOAUDIO` UiOverlay probe 是 R61 进行中待办；不再有 upstream/extension-enabled 阻塞。见 `docs/acceptance-history/ui-phaseb-r60-2026-12-20.md`、`round60-ui-phaseb1-build-split-audio-2026-12-20.md`〕**
- **CoreCLR**：managed host、生成 dispatch、native bridge（`hostfxr`）、bridge 可重入、多 pack 聚合、真实引擎帧内 manifest 多 pack 测试已通过；framework-dependent 与 self-contained（随包捆绑 .NET 10 runtime + hostfxr，`package-selfcontained.ps1`）两种目录布局均有 `ext_probe --manifest` 验证；`ext_probe` 与 engine `ext_native` 已实现按 manifest 同级 `runtime/` 自动选择 self-contained/framework-dependent 布局（显式 env 优先）；完整 Oreo app 启动流程下的自动发现/拉起尚未验证。
- **引擎 `Mods/` 自动发现（Round 23，历史）**：`mods_dir_auto_discovery_loads_manifest` 验证无 env 时从 cwd 下 `Mods/<Mod>/extensions/manifest.json` 自动加载 FrameOnly pack 并保持并行门控；〔Round61 更正：Round57–60 已在真实 `vera20k.exe` 验证 `-SPAWN -NOAUDIO` 自动拉起、`Mods/` 自动发现/manifest sha256 校验/loader 回退与多类 pack 自动加载；D6 仍为 `PARTIAL`，余项是 runtimeconfig 哈希策略、启动状态提示、显式 shutdown/unload 语义、C# fast loop（R61 并行）与完整零售 E2E，不再是“完整 app 启动仍待验证/无扩展加载器”〕。
- **M3 UI（历史 Round21/39 表述；Round61 更新）**：独立 SDK 原型与软件预览/交互状态机（`UiFramework.cs`、`UiSoftwareRenderer.cs`、`CoreClrHost` 预览）仍为冻结 preview helper；**Round60 Phase B1 已在 headless CPU + 真实 Rust 类型层接入真实 `Gui` 节点（`Layer::Extensions`/`Origin::External(4)`）、真实 `HudPaint::build_from` Solid/BitFont runs、VUI1 decoder/有界 mailbox、HostApi144 与 C# guarded `UiHost`**（client app `app::ext_ui` 15/15、core wire+mailbox 20/20、`ui-abi-r60` harness 395/395）；**真实 app 的渲染/GPU draw pass/真实输入 callsites/teardown 与真实 `-SPAWN -NOAUDIO` UiOverlay probe 仍待 R61 Phase B2（进行中）**——这是当前主要规范偏差，D1/D12 保持 `PARTIAL`，不声称已在真实窗口显示/输入。
- **验证（Round 14）**：`I:\vera\build-and-test.ps1` 全绿；`I:\vera\test-engine.ps1 -Full` 通过：`cargo check`、Pack.All 26 passed、manifest 多 pack 1 passed、ActionProbe 三组件 1 passed、FrameOnly 1、Scripts 9（含 reconcile/snapshot/snapshot projectile）、Mods 1、safe 1、decision 1、type-binding 1、runtime-skip 1；完整 7100 测试 **6484 passed / 11 failed / 605 ignored**（11 个为已知 `.sav` 夹具/快照基线失败），无扩展层回归；`package-selfcontained.ps1` 通过；`bench-scripts.ps1` 通过；`artifacts/script-state-check` 直接校验通过；当前偏差状态见 `DEVIATIONS.md`。

## Round 64 note (2026-12-21) — C# Host world writes are local 1C, not replicated UI commands (D21 OPEN)

- **Where C# world writes go.** `House.AddMoney`/`TryAction`/`TrySetProperty`/`TryModify` and typed facades call the native `OreoHostApi` Set/Modify/Action callbacks. `ext_native.rs::host_action`/`host_set`/`host_modify_api` accept them only while `SAFE_ACTIVE` (inside a hook dispatch); `safe_handle_action(1015)` etc. push onto the thread-local, stack-scoped `SafeCommand` queue (`safe_push_command`, `SAFE_FRAMES`). When the hook callback returns, `dispatch_with_world_value` calls `drain_safe_commands`, which applies each queued Heal/Remove/Action/Set/Modify directly to the local `&mut Simulation` in FIFO order (`apply_host_action` 1015 → `credit_income::add_credits`). Receipt `1` at enqueue is not proof the drain applied it; read authoritative state later.
- **Not a network path.** `SafeCommand` has no serialization, hash, tick, player/sequence, idempotency or transport. It never enters `Simulation::local_commands`/OutList, `pending_commands`/DoList, `issue_local_command(s)`, `CommandExchange`, `LiveCommandSession` or `SequencedSession`. The standard player-command pipeline carries native `CommandRecord`s encoded by the app (`encode_ordinary_local_command`, production/superweapon/placement encoders) and is closed to arbitrary C# payloads (`event_body_len`, `decode_native_command_record`, `resolve_native_command_subject` whitelists). A UI `OnClick` that calls `House.AddMoney` therefore changes only the local world.
- **Deterministic hooks vs player intent.** Automatic hook code that runs identically on every peer (FrameEnd/TechnoUpdate etc.) can still produce deterministic local effects on every peer; that is existing mod behaviour, not replication of one player's UI click. Extension `[SaveField]`/OEXT state bytes enter single-player/replay `state_hash` via `ext_native::state_bytes()`, but the LAN/WOL frame checksum folds only retail state + credits/health/triggers + Wasm `ext_modules` digests, not native extension state bytes. R64 headless real-core evidence (`artifacts/round64-ui-net/REPORT.md`): E2EProbe typed AddMoney in FrameEnd/TechnoUpdate changes Neutral credits +1020 and the final state hash; local 1C only.
- **FrameEnd timing.** `finish_master_frame` computes `state_hash` before dispatching Hook 1 `frame_end`; FrameEnd-drained SafeCommands are first visible in the next frame's state hash/checksum and in the next `OnFrame` read. The R59 ClientProbe ledger shows `same_callback_reread` unchanged and settlement observed next frame.
- **Trust/authorization.** Host actions are trusted-mod full-world authority: `context.Houses[i]` accepts any registration index and `safe_handle_action(1015)` checks only the packed house reference/value range. This is not a player-authorization model for multiplayer UI commands.
- **Round 64 G0 outcome.** Audit + RFC `specs/round64-ui-gameplay-commands-rfc.md` (proposal for review; no production wiring, no ABI/protocol/UI-sample change by this workstream). Recommended now: keep C# UI LocalPresentationOnly; target if approved: engine-owned schema-versioned generic replicated extension gameplay command carried through the existing native record pipeline, with engine-bound issuer, deterministic target authorization, engine-assigned sequence/dedupe, presentation-only pending, and schema identity in room/replay. `DEVIATIONS.md` D21 = OPEN; single-end UI-click and dual-client probes not executed pending that wiring/ABI design. Do not describe any current C# `OnClick → AddMoney/typed action` as networked or as a completed mod capability.


### Final night status — 2026-12-22 07:45
C# Host world writes remain local 1C, not replicated UI commands; D21 OPEN. R67 checksum native-state coverage and R69/R75 directed ForceFire real-client Bullet prove live state divergence detection and extension-hook reaction under native input—not a generic submitted gameplay command or UI logic replication. R71 entry teardown unit tests 4/4 and normal-path D6 strict 8/8 are recorded; D6 PARTIAL, save PARTIAL, WOL untested, D19 Hook2/3 OPEN, D1/D12 PARTIAL, app::68 existing failures, D4 11 WAIVED unchanged. See RFC §8/§9 and round66-80-night-roundup.


### R83 D21 PARTIAL — narrow replicated extension gameplay command proof (2026-12-22 20:30)
Old Host world writes remain local 1C and are not replicated. R83 adds additive optional experimental NativeAOT bind table/API and engine-owned opcode0x37 bounded GrantCredits (namespace demo.d21.ui-credits): real UI click only submits tentative intent; FrameEnd read-only queues; post-dispatch drains to native OutList; both LAN peers apply deterministically; C# confirms via authoritative readback. T1/T2/T4/T3-rapid/T3-both/T3-cap labeled real evidence PASS; QA R83 ACCEPT; D21=PARTIAL narrow first slice, not full online/mod framework. Residuals: source-byte cap/dedupe under custom shared control, no checksum fold of dedupe/cap, CoreCLR bridge not forwarded, WOL/T5–T7/observer/reconnect/real wire injection/pause-click/frozen ABI review outstanding. See ADR-001 §11–12, RFC §10, round83 report.


### R84 §25 follow-up — owner-keyed cap + local in-flight typed Limit (2026-12-22 22:30)
R84 Oreo 12450d5: GrantCredits cumulative cap now keyed by resolved owner House index (multi-source same House shared cap test), seen/next_issue remain per source+sequence; local-only thread-local in-flight ledger (not shared/serialized/checksum) makes submit precheck return typed LIMIT(6)/seq0 for rapid cap, retired on all handler/late outcomes, age/world/lifecycle reset; dedicated Rust Gate2 guard/ledger tests3. Real I/R84 release T1/T2/T4/T3 PASS with T3-cap callback_limit; QA ACCEPT; D21 PARTIAL narrow. Residual: R83 non-identity experimental save key reinterpretation; thread-local undercount only; managed SDK fields/C# UX not independently tested; no real wire/lifecycle/WOL/second action/frozen ABI/CoreCLR.


### R85 §26.4 — chat-editing pointer ownership + single-pack CoreCLR forwarding (2026-12-23 01:30)
Oreo e39c0d9: ext_ui pointer_moved/pointer_button now read canonical message_list.editing(); while true suspend_pointer clears hover/press/focus/keyboard without click and routes no pointer, resumes after Escape (real R84 bug reproduced and fixed; J/R85 ChatClick PASS29/29). Oreo 6d41698 test-support proxy tolerates WSAECONNRESET startup race. Root607bed2 ext-coreclr-bridge forwards optional 32B OreoUiCommandApi bind only for single exporting pack (multi/old/empty → Unsupported5); new test-only CoreCLR UiGrantDemo pack e891… real backend2 T1/T2/T4/T3 all PASS on debug J and release R85; canonical HostApi144B unchanged; ABI experimental/unfrozen/single-pack only. D21 PARTIAL narrow; WOL/T5–T7/second action remain open.

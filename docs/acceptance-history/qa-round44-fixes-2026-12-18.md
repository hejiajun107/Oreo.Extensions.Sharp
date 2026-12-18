# task-10 QA 修复报告 — M2 / M2b（+ M2b 测试清理、n3 可选 hash 别名）

- 执行者：qa-agent
- 时间：2026-12-19 01:16–01:29 +08:00
- 写作用域：仅 `ext-coreclr-bridge/**`、`ext-native/src/lib.rs`、`ext-native/tests/loader_fixtures.rs`、`ext-native/src/bin/ext_probe.rs`（仅 hash 路径与对应单测）；报告/日志/补丁写入 `artifacts/qa-fixes/`。
- **未改** `Oreo/**`、generator、samples、docs、scripts；**未 git add/commit**。`ext-native/src/bin/ext_probe.rs` 在本任务开始前已被并行 agent 修改（D8 Launch payload WIP）；本任务只在该文件上叠加 n3 的局部改动，保留其全部既有 WIP。其余并行 agent 的修改（docs、generator、samples、Oreo）与本任务无关。

## 1. M2 — bridge last_error 生命周期（已完成）

文件：`ext-coreclr-bridge/src/lib.rs`

- 删除 `static LAST_ERROR: OnceLock<CString>` 的首次写入语义，改为 `Mutex<LastErrorState>`：
  - `LastErrorState { current: Option<CString>, retired: Vec<CString> }`（`:704-712`）；`retired` 保存被替换/清除的旧 `CString`，保证任何曾由 `oreo_ext_last_error()` 返回的裸指针在进程生命周期内不悬空。
  - `record_last_error`（`:727-739`）：每次失败**替换** `current`，旧值进入 `retired`；poisoned lock 用 `into_inner()` 恢复数据继续记录；内嵌 NUL 仍替换为空格。
  - `clear_last_error`（`:742-752`）：成功时把 `current` 移入 `retired`、置 `None`。
  - `last_error_pointer`（`:755-766`）：有当前错误返回其指针；无错误返回静态空串 `c""`；`LAST_ERROR` mutex poisoned 时返回安全静态串 `"oreo coreclr bridge last_error state is poisoned"`；**永不为 NULL**。
  - `settle_bridge_load(Result<Bridge,String>)`（`:769-782`）：成功→`clear_last_error()+Ok`；失败→`record_last_error()+Err`。`ensure_bridge`（`:787`）改为 `settle_bridge_load(load_bridge())`，即真实重试路径：失败后 guard 仍 `None`，下一次导出调用 retry；retry 成功会清空旧错。
- 同步更新模块头（`:24-30`）与导出函数（`:860` 附近）文档：描述“most recent failed load attempt；later failure replaces；successful load clears；never NULL”。
- 新增测试（`:1201-1277`）：
  - `last_error_replaces_previous_failure_and_keeps_old_pointer_valid`：无错误为空串 → 失败 A → 失败 B，`oreo_ext_last_error()` 返回 B；先前返回的 A 指针仍可读为 A；clear 后为空串。
  - `successful_retry_clears_previous_last_error_and_returns_healthy_bridge`：失败 → 通过 `settle_bridge_load(Ok(bridge(...)))` 模拟修复后的同进程重试成功 → 导出 last_error 为空串、descriptor 非空且 `abi_major=1/abi_minor=0/backend_kind=1`、runtime_id `test.pack` 健康。
  - 说明：独立 bridge 单测不能依赖真实 hostfxr/已构建 managed packs（干净 checkout 下 `cargo test` 需可跑），故重试成功用实际 `ensure_bridge` 所调用的 `settle_bridge_load` 注入 `Ok(bridge)`；真实 CoreCLR 正/负向 e2e 由既有 `build-and-test.ps1` probes 覆盖。
- 已有 D6 测试保持通过：`exported_describe_is_non_null_and_last_error_reports_failure` 仍验证失败 sentinel + 根因；`null_describe` 等不回归。

## 2. M2 — loaders：健康 descriptor 不再被陈旧 last_error 否决

### 2.1 ext-native（本任务已改）

文件：`ext-native/src/lib.rs`（原 `:388-396`，现 `:391-410`）

```rust
let raw_descriptor = (describe)();
let descriptor = match Self::validate_descriptor(raw_descriptor) {
    Ok(descriptor) => descriptor,
    Err(error) => {
        // D6/M2: last_error explains this failed/invalid descriptor
        // (NULL describe or the bridge's ABI-0 sentinel), but a stale
        // message from an earlier attempt must never veto a healthy
        // descriptor that validated above.
        if let Some(message) = query_last_error(last_error) {
            return Err(format!(
                "runtime {} failed to load: {message}",
                path.display()
            ));
        }
        return Err(format!("invalid runtime {}: {error}", path.display()));
    }
};
```

- 行为：先 `validate_descriptor`（NULL 检查在任何解引用之前）；仅 `Err` 时才 `query_last_error` 作为根因诊断。有效 v1.0 descriptor 即使 runtime 导出非空 stale last_error 也 `Ok`；NULL/ABI-0 sentinel/非法 descriptor 有 last_error 时仍返回原 `"runtime ... failed to load: <root cause>"`，无 last_error 时返回原 `"invalid runtime ...: <validation error>"`。模块头 `:20-29` 与 `query_last_error` 文档 `:283-289` 同步。
- 未改 descriptor 校验字段/上限/错误格式；未改 `ext-native` 任何 ABI。

### 2.2 Oreo 引擎 loader — 交由 d8-agent 同步（qa 未改 Oreo/**）

`Oreo/src/sim/ext_native.rs` 的 `LoadedRuntime::load`（已提交 0ed03af 的 `:369-377`）与上面 ext-native 旧逻辑逐字相同，请 d8-agent 将：

```rust
let raw_descriptor = (describe)();
if let Some(message) = query_last_error(last_error) {
    return Err(format!(
        "runtime {} failed to load: {message}",
        path.display()
    ));
}
let descriptor = Self::validate_descriptor(raw_descriptor)
    .map_err(|error| format!("invalid runtime {}: {error}", path.display()))?;
```

替换为：

```rust
let raw_descriptor = (describe)();
let descriptor = match Self::validate_descriptor(raw_descriptor) {
    Ok(descriptor) => descriptor,
    Err(error) => {
        if let Some(message) = query_last_error(last_error) {
            return Err(format!(
                "runtime {} failed to load: {message}",
                path.display()
            ));
        }
        return Err(format!("invalid runtime {}: {error}", path.display()));
    }
};
```

（Oreo 的 `query_last_error`/`LastErrorFn` 已存在，无需改函数；若 d8 的 WIP 已重排 `ext_native.rs` 行号，请按该代码形态定位。`Oreo` 侧 `validate_descriptor` 对 sentinel 报 `ABI major mismatch: 0`，此时有 last_error 即返回根因，与原输出一致。）

## 3. M2/M2b — loader_fixtures：stale last_error 正例 + TempDir 清理 + RUSTC

文件：`ext-native/tests/loader_fixtures.rs`

- `Fixture { dir, library }` + `Drop for Fixture`（`:93-108`）：`build_fixture` 返回 guard；Drop `remove_dir_all`。`LoadedRuntime` 在测试中声明于 fixture 之后，Windows 上先释放库句柄再清理；`build_fixture` 开始时也先清理同 PID 的陈旧目录。
- `build_fixture`（`:110-153`）：`RUSTC` 环境变量优先，未设置回退 `rustc`；`.expect` 改为带工具路径的明确 panic。
- 既有 4 个测试改用 `fixture.library()`；新增：
  - `valid_descriptor_with_stale_last_error_is_not_rejected`（`:322-390`）：编一个真实 cdylib fixture，导出健康 v1.0 descriptor（1 组件，capabilities 0x14）**且** `oreo_ext_last_error()` 返回非空 stale 串；`LoadedRuntime::load` 必须 `Ok`、runtime id/version/components/initialize/shutdown 正常。旧 loader 会因 stale error 直接 Err，此用例是精确回归。
  - `fixture_directory_is_removed_on_drop`（`:392-416`）：guard 存活时目录/DLL 存在，drop 后目录消失。
  - 既有 `null_describe`、`valid_fixture`、`null_runtime_id`、`runtime_reported_last_error` 保持通过。

## 4. n3（可选）— ext_probe CoreCLR hash 路径 Windows 别名

文件：`ext-native/src/bin/ext_probe.rs`（该文件含并行 D8 WIP，本任务只叠加以下局部内容）

- 新增 `same_coreclr_artifact(left,right)`（`:1800-1812`）：`left == right` 或两者 `std::fs::canonicalize` 成功且相等才视为同一 artifact；不存在/不可读路径 fail-closed（返回 false）。用于 `resolve_coreclr_hashes` 的三处比较：required 成员校验（`:1834`）、重复键校验（`:1842`）、coverage 匹配（`:1855`）。返回的 `coverage` 仍使用 manifest 原始 resolved 路径与规范化 digest，顺序仍 bridge-first + packs 顺序。
- 效果：Windows 普通大小写不敏感卷上，manifest 的 `bridge`/`packs`/`hashes` 键大小写或 `/`、`\`、`.` 写法不同但指向同一真实文件时不再误报 missing/extra；仍只匹配 bridge 与每个声明 pack，不存在/相似但不同的路径、extra、缺少、重复、坏 digest、`..` 逃逸继续拒绝，无 hash 绕过。
- 新增单测 `coreclr_hash_paths_accept_windows_separator_and_case_aliases`（`:2161` 起，`#[cfg(windows)]`）：混合 `/`、`\`、`.` 写法必须通过并 canonical 映射到真实文件；case 别名半段仅当卷实际大小写不敏感时执行。**本机 `%TEMP%` 为大小写敏感目录**（测试 `--nocapture` 打印 note），所以本机实际执行并验证的是 separator/dot 别名半段；case 半段在同条件判断支持时运行，未在本机执行（代码路径为同一 canonicalize 比较，旧行为 `PathBuf ==` 对两者都会误拒）。
- 既有 hash 单测全过：complete/partial/extra/malformed/escape、legacy sha256 拒绝、nativeaot sha256、mods-dir skip-bad、load failed no panic。

## 5. 测试结果（真实执行，日志在 `artifacts/qa-fixes/`）

工具链：`cargo`/`rustc` 为 PATH 上 stable x86_64-pc-windows-msvc；全部 `--offline`；未设置 `CARGO_TARGET_DIR`。测试期间 Oreo 目录有并行 `cargo test -p vera20k-core --lib hook_tests` 在跑，本任务只操作 `ext-native`/`ext-coreclr-bridge` 自身 target，未干扰 Oreo。

| 命令 | 结果 | 日志 |
|---|---|---|
| `ext-coreclr-bridge: cargo test --offline` | **11 passed / 0 failed**（原 9 + 新 2；含 poisoned-safe 代码编译、既有 D6 全过） | `cargo-test-bridge.txt` |
| `ext-coreclr-bridge: cargo build --release --offline` | **成功**（cdylib 实际导出编译通过） | `cargo-build-release-bridge.txt` |
| `ext-native: cargo test --offline --lib` | **7 passed / 0 failed** | `cargo-test-ext-native-lib.txt` |
| `ext-native: cargo test --offline --test loader_fixtures` | **6 passed / 0 failed**（原 4 + stale-healthy + cleanup-drop） | `cargo-test-loader-fixtures.txt` |
| `ext-native: cargo test --offline --bin ext_probe` | **7 passed / 0 failed**（含 n3 新测；在 d8 WIP 快照 mtime 01:25:20、sha256 前缀 `69D8E16D952BDF70` 上运行；测试前后文件哈希一致） | `cargo-test-ext-probe.txt` |
| `ext-native: cargo test --offline`（全量） | **通过**：lib 7 + bin ext_probe 7 + loader_fixtures 6 + 0 doc tests，全部 0 failed | `cargo-test-ext-native-full.txt` |

- **临时目录清理验证**：首次 fixture 测试前 `%TEMP%/oreo-ext-native-loader-*` 计数 36 → 测试后仍 36（无新增）；全量测试 `before=36 after=36`。随后安全清理了旧运行遗留的 36 个 `oreo-ext-native-loader-<pid>-oreo_fixture_*` 目录（仅匹配该前缀且位于 `%TEMP%` 下）；再次跑 `--test loader_fixtures`：**before=0 after=0，6 passed**。新测试不再残留任何 fixture 目录。
- `git diff --check` 对三份独立修改文件通过；cargo 编译无 warning（除 git 的 LF/CRLF 提示）。
- 产物：`qa-m2-bridge-ext-native.diff` 为本任务在 bridge/ext-native lib/loader_fixtures 的完整 diff（22,658 bytes）；`ext_probe.rs` 的 diff 混有 d8 WIP，未单独导出，n3 改动见上文行号与描述。

## 6. 交付/合并注意

1. 可独立审阅/合入：`ext-coreclr-bridge/src/lib.rs`、`ext-native/src/lib.rs`、`ext-native/tests/loader_fixtures.rs`（diff 见 `qa-m2-bridge-ext-native.diff`）。
2. `ext-native/src/bin/ext_probe.rs` 是共享脏文件：其中 D8 Launch payload/新增 probe 逻辑来自并行 agent；本任务只改 `same_coreclr_artifact` + 三处比较 + 一个单测。合并/提交前请整体跑 `cargo test --offline`（本任务最后一次全量在 01:25 左右已通过；之后若 d8 继续编辑以最终 WIP 重跑为准）。
3. 请 d8-agent 按 §2.2 同步 Oreo `ext_native.rs` loader；未同步时 Oreo 仍可能因陈旧 last_error 拒绝健康 descriptor（bridge 已清错，但旧 Oreo loader 仍会无条件读；需两侧都修才完全闭合 M2）。同步后建议 Oreo 侧至少编译并跑 `ext_native` 的 D6 loader 相关单测/相关 CoreCLR probe。
4. 未做：M1（D11 同包 Handled=false）、M3（Remove 后同队列写）、UI m4-m6、文档 m3 等不在 task-10 范围，仍见 `artifacts/qa-round44/REPORT.md`。

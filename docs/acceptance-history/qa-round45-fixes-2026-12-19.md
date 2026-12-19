# task-14 QA 修复报告 — bridge `last_error` 历史去重复用（Round 45 m2）

- 执行者：qa-agent
- 时间：2026-12-19 09:15–09:20 +08:00
- 写作用域：仅 `ext-coreclr-bridge/src/lib.rs`（含单测）；日志/报告/补丁写 `artifacts/qa-fixes-round45/`。未改 ext-native/Oreo/docs/scripts；未 git add/commit。（审计期间 root 的 `DEVIATIONS.md`/`NIGHTLY-ACCEPTANCE.md` 及 Oreo `ext_native.rs`/`ext_modules.rs` 为其他 agent 并行 WIP，与 task-14 无关。）

## 问题与修复

原实现（HEAD `c7dceba`）：`LAST_ERROR.retired: Vec<CString>` 在每次 `record_last_error` / `clear_last_error` 都把旧 `current` push 入 `retired`，而 `ensure_bridge` 在 bridge 加载失败后每次导出调用都会重试并 record；重复同一错误/持续失败时 `retired` 无界增长。

`ext-coreclr-bridge/src/lib.rs` 修改：

1. 新增 `sanitize_error(error: &str) -> Cow<'_, str>`（`:722-728`）：无内嵌 NUL 时直接借用输入，不分配；`normalize_error` 只在需要新建 `CString` 时调用。保留内嵌 NUL→空格及 fallback 行为。
2. `record_last_error`（`:735-773`）：
   - 先取锁，按规范化后的字节与 `current` 比较；相同→直接 `return`。**重复同一失败零分配、不新建 CString、不动 `retired`**。
   - 否则在 `retired` 中按内容查找；找到→`swap_remove` 现有 `CString` 放回 `current`，原 `current`（若有）放入 `retired`。**复用同一堆缓冲**，因此曾返回的裸指针仍指向原地址且有效；A↔B 循环时 `retired` 恒为 1 条。
   - 仅当消息是全新不同内容时才 `normalize_error` 分配一次新 `CString`，旧 `current` 进 `retired`。
3. `clear_last_error`（`:775-783`）逻辑不变（仅当前 Some 时移入 retired；重复 clear 不增长）。`last_error_pointer`（`:788-796`）不变：无错误静态空串、poisoned 安全静态串、永不 NULL。`settle_bridge_load`/`ensure_bridge` 语义不变：失败替换、成功清空。
4. 不变量：`current` 与 `retired` 内容互不重复，`retired` 中每种不同消息至多一个 `CString`。**稳态内存 = 1 个 current + 每个曾经出现过的不同消息 1 个 CString**；相同错误重试（最常见）与有限 A/B 交替完全不增长。全新且互不相同的错误消息种类仍各占一条，这是“已返回裸指针进程生命周期内有效”API 契约所需（不能释放已可能交出的指针）；不再为重复消息无限累积。
5. 文档注释 `:696-707` 更新为上述有界/复用语义。

## 新增单测

- 测试辅助 `reset_last_error_state`（`:1245`）/`last_error_state_snapshot`（`:1254`），仅在 `ENV_LOCK` 串行下重置/查看私有状态（不影响生产导出）。
- `identical_repeated_failures_reuse_message_without_growing_history`（`:1276`）：
  - 首次同错失败后 `(current=error, retired=[])`；连续再失败 **1000 次** `settle_bridge_load(Err(...))`；
  - 断言 `oreo_ext_last_error()` 指针与首次**完全相同**、文本仍正确、`retired` 仍为空、状态仅 1 条 current；
  - `clear_last_error()` 后该消息进入 `retired`（1 条），再次 record 同一错误把它移回 current，返回指针仍是首次那个，`retired` 归零。
- `alternating_failures_are_bounded_and_reuse_stable_pointers`（`:1333`）：
  - 记录 A/B 两个不同错误，保存 `pointer_a`/`pointer_b` 互异；
  - 循环 **500 轮（1000 次 record）A→B**：每次 `current` 为对应消息、`retired` 恒为另一条的 1 个元素，返回指针恒等于最初 `pointer_a`/`pointer_b`；
  - 循环后解引用两个旧指针仍读到原 A/B 文本；clear 后二者缓冲仍有效，再 record B 重新得到 `pointer_b`。
- 既有 11 个测试全部保留通过：A→B 最新错误替换/旧指针有效、失败→重试成功清空+健康 descriptor、sentinel/失败导出、acceptance 等。

## 实测结果（`--offline`，日志在 `artifacts/qa-fixes-round45/`）

| 命令（工作目录 `ext-coreclr-bridge`） | 结果 | 日志 |
|---|---|---|
| `cargo test --offline` | **13 passed / 0 failed / 0 ignored**（原 11 + 新 2）；编译无 warning | `cargo-test-bridge.txt` |
| `cargo build --release --offline` | **通过**（Finished release profile，cdylib 实际产物编译成功） | `cargo-build-release-bridge.txt` |

- `git diff --check -- ext-coreclr-bridge/src/lib.rs` 通过；`cargo fmt --check` 无法运行，因为本机 stable toolchain 未安装 `cargo-fmt.exe`（提示 `rustup component add rustfmt`；任务范围不安装工具链）。新增代码按既有 rustfmt 风格手工排版。
- 补丁：`bridge-m2-bounded-last-error.diff`（仅 `ext-coreclr-bridge/src/lib.rs`，10,228 bytes；git diff stat 204 insertions/12 deletions，其中大部分为新增测试与注释）。

## 交付说明

- 直接可合入文件：`ext-coreclr-bridge/src/lib.rs`。
- 不涉及 ext-native/Oreo loader 改动；`settle_bridge_load`/导出 ABI/错误文本均未变，Round45 M1/M2/m1/m3/n1 由 api-agent 处理的部分与本修复不冲突。
- 若需“即使无限种全新错误也硬上限内存”，需调整 API 让指针失效或改为拷贝式查询；当前按任务允许的“同错/已有消息复用 + 每种不同消息一次”的有界策略实现，保留全部已返回指针有效性。

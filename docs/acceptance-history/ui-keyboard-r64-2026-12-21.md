# Round 64 G12：扩展 UI 键盘焦点下真实 OS Enter 激活修复（2026-12-21）

- 轮次/角色：Round 64 夜跑（用户离线），`ui-keyboard-r64`。
- 基线：Root `19acc13`（R63）、Oreo `50bd169`（R63）之后的工作树；**本轮未 commit**。
- 写域：`Oreo/src/app/ext_ui/mod.rs`、`Oreo/src/app/ext_ui/tests.rs`、`Oreo/src/app/input/keyboard.rs`、root `client-ui-os-input-e2e.ps1`、本文件、`artifacts/ui-keyboard-r64/**`。未改 sample/C#/ABI/清单/评审原文，未改 `ext_native.rs`、`app/persistence/**` 或其他 agent 文件。
- 原始证据/详细表：`artifacts/ui-keyboard-r64/REPORT.md`；日志 `artifacts/ui-keyboard-r64/logs/cargo-test-ext-ui-enter.log`（首次被其他 agent `sha2` 导入错误阻塞）、`artifacts/ui-keyboard-r64/logs/cargo-test-ext-ui-enter-rerun.log`（重跑 PASS）。

## 1. 问题（R62/R63 负向证据）

- R63 `ui-final-r63-2026-12-21.md` §4.1 在旧 exe A/B 上证明：真实 OS pointer hover/left press/left release `(96,125)` 已产生 `ui focus serial=3`、`ui click serial=3 x=96 y=125`、C# `toggle node=overlay.toggle from=Toggle to=Toggled clicks=1 generation=1`、`ui overlay applied … instances=22`；随后真实 OS Enter（`WM_KEYDOWN/WM_KEYUP VK_RETURN 0x0D, scancode 0x1C`）仍只产生 `IME target Some(InGameChat)`，Rust ext trace 0 条 Enter key/click，C# 无第二 toggle。即 **Enter 键激活聚焦 overlay 按钮在真实客户端上不可达**。
- 源码根因（修复前 `Oreo/src/app/input/keyboard.rs::in_game_key_edge` 旧行 101–123）：`chat::key_edge`（旧行 102）先于暂停门（旧行 113）和 `ext_ui::key_edge`（旧行 121）。`app/input/chat.rs::key_edge` 在 chat 未 editing 时对离线 skirmish 的空修饰 Enter 调 `opens_skirmish_chat`→`open_edit`（177–179、230–249），网络局经 `start_target` 把 Enter 映射到 `Listeners` 并 `open_edit`（164–174、279–312）。`ext_ui::key_edge` 的 Enter 激活分支（`ext_ui/host.rs:728–744`）因此排在 chat 的“打开新编辑”之后，永远先被 chat 消费。
- `ime.rs:275–283` 仅在 `message_list` 已存在打开的 edit line 时才上报 `ImeTarget::InGameChat`；R63 的 `IME target Some(InGameChat)` 是 chat 已拿到 Enter 的结果。

## 2. 修复（工作树；无 ABI/协议/网络/存档变更）

### 2.1 `Oreo/src/app/ext_ui/mod.rs`

- `keyboard_focus_held(state: &AppState) -> bool`（行 233）：`ext_ui.keyboard_active() && ext_ui.focused().is_some() && overlay_active(state)`。用与 `render_frame` 同一 live `overlay_active` 门（in-game、非 paused、无 modal/menu/load/exit/outcome/replay/watcher 等），避免上一帧缓存的 `surface_active` 在暂停/菜单正要生效时误预占 Enter；仍保守要求 host 自己 keyboard mode + focus Some。
- `enter_preempts_chat(logical: &Key, chat_editing: bool, keyboard_focus_held: bool) -> bool`（行 249）：`matches!(logical, Key::Named(NamedKey::Enter)) && !chat_editing && keyboard_focus_held`。**只仲裁 Enter**；同时要求 chat 未 editing 且 ext keyboard focus held。

### 2.2 `Oreo/src/app/input/keyboard.rs::in_game_key_edge`

在既有 release 清理之后、`chat::key_edge` 之前：

```rust
let ext_enter_first = crate::app::ext_ui::enter_preempts_chat(
    edge.logical,
    state.match_state.match_presentation.message_list.editing(),
    crate::app::ext_ui::keyboard_focus_held(state),
);
if ext_enter_first && crate::app::ext_ui::key_edge(state, &edge) {
    return;
}
```

随后保持原顺序：`chat::key_edge` → `input_admitted_while_paused` → 原 `ext_ui::key_edge`（改为 `if !ext_enter_first && crate::app::ext_ui::key_edge(...)`，防止已被 overlay 拒绝的 Enter 第二次提供）→ 原 Escape/module/热键等。未改其他任何键路径。

### 2.3 行为保证

| 场景 | 修复后 |
|---|---|
| ext keyboard focus held（pointer 聚焦 serial=3、surface live、chat 未 editing）+ Enter press | `ext_enter_first=true` → `ext_ui::key_edge`：`ui key key=Enter consumed=1 focus=3`、`ui click serial=3 key=Enter`，C# 聚焦按钮 Click 一次；不进入 `chat::key_edge`，不打开 InGameChat/IME；`owned_key=Some(Enter)`，focus/keyboard mode 保持 |
| 同上 Enter release | `ext_ui::key_edge` → `key_release(Enter)` 拥有者返回 true，消费一次且无额外 Click；清 `owned_key` |
| 同上 Enter auto-repeat（同一次按住） | `ext_ui/mod.rs::key_edge` 的 `edge.repeat` 分支返回 `key_owned(Enter)`，不重复 Click（既有语义） |
| ext focus held + chat 已 editing（IME InGameChat） | `chat_editing=true` → `ext_enter_first=false` → chat 先拿：Enter 发送/结束行，Escape 取消，Tab/字符/Typed 仍为编辑行为；overlay 不抢 |
| 无 ext focus（初始/外部 pointer press/Escape 后）+ Enter | `keyboard_focus_held=false` → `ext_enter_first=false` → chat 先拿，stock `enter-shadow` 行为不变（InGameChat 打开、0 ext 行、Escape 关闭） |
| 无 ext focus + Tab/Shift+Tab/Escape/typed | 完全原 stock/原路径；初始 Tab 仍为 stock fallback（§4，未改） |
| ext focus held + Tab/BackTab/Escape/typed/其他热键 | `enter_preempts_chat` 对非 Enter 为 false → 原顺序；Tab/BackTab 聚焦、Escape 释放 ext focus、chat 的 Backspace/`\`/`/` 开编辑等原规则、其他热键/模块/planning/type-select 全部未改 |
| 暂停/共享暂停/菜单/模态/回放/观测/load/outcome/离场 | `overlay_active=false` → `ext_enter_first=false` → stock 顺序 + 原暂停门；Escape 既有“先 ext 释放焦点、后 stock pause/menu”不变 |
| ext focus held 但 Enter 被 host 拒绝（focus 失效/disabled/hidden/removed 等） | `ext_ui::key_edge` 返回 false → 落回 chat 原路径（不偷键、不 Click）；失效 focus 由 host 既有逻辑清理并 `FocusChanged(None)`。host Enter 分支只在 `clickable && gui.enabled && gui.shown` 时 Click |
| 聚焦按钮为非 clickable 的 focus stop | 既有 host 语义：消费且拥有该键、不 Click、不打开 chat（本轮未改） |

## 3. 单元测试与真实 cargo 结果

新增于 `Oreo/src/app/ext_ui/tests.rs`（现有 `tests_app` 组）：

- `enter_preempts_chat_only_with_focus_held_and_no_open_chat_edit`（行 1515）：Enter + 未编辑 + focus held→true；Enter + editing + focus held→false；Enter + 无 focus（编辑与否）→false；Tab/Escape/Backspace/Home/End/`/`/`\`/`x` 均不预占。
- `enter_activates_the_pointer_focused_toggle_once_per_press_and_owns_its_release`（行 1548）：真实 `Gui`/`MULTI` headless fixture；pointer press `(30,60)` → focus 3 + keyboard active + `hover(3,1)`+`focus_changed(Some(3))`；release → `click(3)`；Enter press → `click(3)`、focus 不变、`key_owned(Enter)`；release 只拥有一次且无事件；第二次 Enter press → 再 `click(3)`；Escape 仍释放 focus/keyboard mode 并发 `FocusChanged(None)`；之后 Enter 被拒且无 Click。

实际执行（cargo 空闲时启动；lead 同意后；不构建客户端 exe、不启动真实客户端）：

```
cd I:\vera\Oreo
cargo test -p vera20k --lib --offline --features test-focus,tests-app,tests-app-match -- enter
```

1. 首次 18:13:14 起（pid 8228，`logs/cargo-test-ext-ui-enter.log`）：`CARGO_EXIT=101 elapsedSeconds=655.9`。唯一 error 是另一 agent 当时未跟踪的 `Oreo/src/app/persistence/probe.rs:72` `error[E0432]: unresolved import sha2`（root client 包无 sha2 依赖）；无本改动文件 error。已通知 lead/client-persist-r64，未改对方文件。
2. lead 修复 probe.rs 后重跑（18:24:45 起，pid 12656/30856；先等 d6-hook 的 `cargo check -p vera20k-core` 释放锁；`logs/cargo-test-ext-ui-enter-rerun.log`）：**PASS**
   - 行 291：`Finished \`test\` profile [unoptimized + debuginfo] target(s) in 6m 19s`
   - 行 292：`Running unittests src\lib.rs (target\debug\build\vera20k/f2229f4aad19ef1f/out\vera20k-f2229f4aad19ef1f.exe)`
   - 行 294：`running 8 tests`；行 304：`test result: ok. 7 passed; 0 failed; 1 ignored; 0 measured; 1015 filtered out; finished in 0.01s`；行 306：`CARGO_EXIT=0 elapsedSeconds=379.4`
   - 本改动 3 个 `app::ext_ui::tests::*` 全部 ok：两个新测试 + 既有 `keyboard_tab_backtab_enter_escape_only_while_extension_focus_is_held` 回归；另 4 个通过为 `enter` 过滤词命中的 `app::loading::{composition,init}` 与 `app::persistence::tests::cloak_restore_tests` 既有/他人测试；1 ignored 为 GPU/retail 资产测试。
   - 说明：编译期其他 agent 仍在编辑（如 client-persist 18:30:04 对 probe.rs 的非语义 edit、d6 18:26:44 ext_native）；该次测试以 cargo 18:27:06 快照为准，不含 18:30:04 的 probe 非语义改动；与本修复无关，全量最终验证由 lead/verify 执行。构建锁已释放。

边界：`in_game_key_edge` 的真实 `AppState` 编排不能由无 GPU/window 的 headless 单测直接构造（既有 app 测试均不构造完整 AppState）；新测试覆盖纯仲裁函数与 host 的 Enter Click/release 拥有/Escape。真实 OS 输入接线与 Toggle 二次激活由最终 exe 的真实客户端 E2E 证明：lead/verify 在最终 exe（证据 `artifacts/ui-final-r64`，QA 称 exe D）的 19:14:06 OS-input 运行已实测到预期产品行为（见 §4/§4.1）；本 agent 未自行启动真实客户端。

## 4. `client-ui-os-input-e2e.ps1`（`-IncludeEnterFocusProbe`）

- 文件头 55–67 行区域更新说明；本 agent 替换 opt-in exploratory 块（原约 975–1070 行 → 现约 981–1120 行）并修正初始 state 断言。`git diff --unified=0` 现还有 lead 的一处非断言兼容/固定环境改动：`Initialize-PlayerDir`（行 311）在未显式传 `-VeraIni` 时默认写入 `GameResolution=2560x1440`（`resolution-1600x900` case 仍显式传 1600x900），使默认 2560×1440 在本机环境上确定；该改动不改六-case 断言。**六-case（control-nopack、mouse-nativeaot、keyboard-nativeaot、enter-shadow、coreclr-ui、resolution-1600x900）的注入、断言、detail 完全未动**。`enter-shadow` 仍断言初始无 focus 的真实 Enter→`IME target Some(InGameChat)`、0 overlay 行、0 toggle、Escape 关闭、仅末尾 clear gen2 inactive。
- 新 probe：真实 pointer click 建立 serial=3 并首次 toggle（`Toggle→Toggled clicks=1`、applied 22）→ 真实 OS Enter press/release → 等待（不抛）第二 C# toggle `Toggled→Toggle clicks=2 generation=1` 与 `applied instances=21` 恢复；仅当观察到 `IME target Some(InGameChat)` 才发真实 Escape 清理 chat，否则不发。`finding` 三分类保留；**现在仅 `enter-activates-focused-toggle` 才 `ok=true`**；若仍旧 `enter-still-shadowed-by-chat` 或 mixed，抛错并 `failures++`，catch 保留 `finding/observed/error` 与 evidence 行，最终 `RESULT: FAIL`/exit 1（如实失败，不吞）。
- 成功时额外精确断言：无 `IME target Some(InGameChat)`；恰 1 行 `ui key key=Enter consumed=1 focus=3`；恰 1 行 `ui click serial=3 key=Enter`；C# toggle 恰 2 行且第二行匹配 `from=Toggled to=Toggle clicks=2 generation=1`；leave 前 `ui focus serial=none` 0 行；初始 C# state 行存在并由共享 `$rxState`（行 144）正则捕获组解析断言 `gen=1 active=1 toggle=Toggle clicks=0 frame=<digits>`（sample 只在 pump/注册打 `state`，不在每次 OnClick 后打 state，故不伪造 clicks=2 state 行）；`applied instances=22` 恰 1 行；`applied` 至少 3 行且最后一行回到 `instances=21 frame=2560x1440`；最后 `ui overlay drawn` 为 `runs=4 instances=21`；唯一 clear 为 `ui overlay cleared gen=2 reason=inactive nodes=0`。
- 实际解析：`powershell.exe -NoProfile`（Windows PowerShell 5.1）`Parser::ParseFile` → `PS51_PARSE_OK` exit 0；`pwsh`（PS7）→ `PS7_PARSE_OK`。
- 本 agent 未亲自运行该脚本（未获真实客户端/launch lock；旧 exe B 早于本修复且会按 R63 负向证据如实 FAIL）。lead/verify 已在最终 exe（`ui-final-r64`，QA 称 exe D）实跑：首次产品行为全部符合预期、但整轮因本 agent 的 state 行断言 bug 自失败；修正后 lead/verify 在同一最终 exe D 上重跑 **PASS**（§4.1、§6）。

### 4.1 exe D 首次 OS-input：产品行为 PASS、harness 自失败与修正（19:14）

- 证据：`artifacts/ui-final-r64/os-input/console.log`（19:14:06）、`summary.json`、`transcripts/enter-focus-probe.json`、`logs/enter-focus-probe.ra2.log`（87,093 B）。`summary.json`：`ok=false result=FAIL failureCount=1 cleanLaunchCount=6 packRunCount=5`；六 clean case 全 PASS；仅 `exploratory[0] id=enter-focus-probe` 失败，`cleanExit=true finding=enter-activates-focused-toggle`，`error="enter-focus: missing initial C# state line (toggle=Toggle clicks=0 generation=1): [UI-OVERLAY] state pump=ready status=0 generation=1 screenGen=1 screen=2560x1440 flags=1 active=1 screenKnown=1 nodes=3 buttons=1 toggle=Toggle clicks=0 frame=1"`。
- exe D 实测到的产品行为（`summary.json.exploratory[0].observed` 与 transcript）：
  - C#：初始 `state` 行如上；`toggle node=overlay.toggle from=Toggle to=Toggled clicks=1 generation=1 frame=8`；`toggle node=overlay.toggle from=Toggled to=Toggle clicks=2 generation=1 frame=24`。
  - Rust ext：`ui pointer hover serial=3 enter=1 x=96 y=125`、`ui pointer press serial=3 x=96 y=125`、`ui focus serial=3`、`ui click serial=3 x=96 y=125`、`ui overlay applied gen=1 applied=1 nodes=3 runs=4 instances=22 frame=2560x1440`、`ui overlay drawn runs=4 instances=22`、**`ui click serial=3 key=Enter`、`ui key key=Enter consumed=1 focus=3`**、`ui overlay applied gen=1 applied=1 nodes=3 runs=4 instances=21 frame=2560x1440`、`ui overlay drawn runs=4 instances=21`、`ui overlay cleared gen=2 reason=inactive nodes=0`。`extFocusCleared=[]`、`imeTargets=[]`、`chatInterceptAfterEnter=false`、`escapeSentByHarnessToCloseChat=false`。即真实 OS Enter 激活聚焦 Toggle 第二次、无 chat/IME、applied 回到 21、clean exit；六-case 的 `enter-shadow` stock 负向基线仍 PASS。
- 自失败原因：本 agent 旧断言（旧行 1098）搜索 `toggle=Toggle clicks=0 generation=1`，但样例真实 state 行中 `generation=1` 在 toggle 之前、clicks 后为 `frame=1`；`$rxState` 本已正确。断言位于 `ok=true` 之前故整轮标 FAIL；其余后续断言当时未执行。**非产品/修复失败；无需改 Oreo 源或重建 exe。** 先前文档未能预见该 harness bug，现记录更正。
- 修正：`client-ui-os-input-e2e.ps1` 行 1105–1106 改为 `[regex]::Match([string]$stateLines[0], $rxState)` 并断言 `Success` 且捕获组 `gen=1 active=1 toggle=Toggle clicks=0 frame` 为数字（工作树 19:14:55 曾有的中间子串正则改法已由本版本取代）。PS5.1/PS7 重新解析通过。用 exe D 首次 transcript 离线复核：`rxState` 解析得 `gen=1 active=1 toggle=Toggle clicks=0 frame=1`；后续断言全部满足：`toggles=2`（首行/second 行正则均匹配）、Enter key/click 各 1 行精确匹配、`focusNone=0`、`appliedCount=3 applied22=1 lastApplied=21`、`drawnCount=6 lastDrawn=21`、`cleared` 1 行、无 IME/InGameChat。脚本 sha256 `dd0fa142cb5f2a5dfc545a8d4aa54f7ec08f20a02af3059f81533b53ae9c6e83`。
- **修正后真实重跑（lead/verify，同一最终 exe D `ee5a38aa…`）PASS**：`artifacts/ui-final-r64/os-input/summary.json`（started 19:19:46, finished 19:21:07；QA 消息提到的 19:16:52 PASS 同为 exe D，当前文件为这次更晚重跑）：`ok=true result=PASS failureCount=0 cleanLaunchCount=6 packRunCount=5 exeFrozenDuringRun=true packSourcesFrozen=true`；`console.log` 行 130 `RESULT: PASS ui-input-r62 real OS window-message UI input E2E (exe sha256=ee5a38aa…; clean cases=6; failures=0)`；行 72 `EXPLORATORY enter-focus-probe: PASS finding=enter-activates-focused-toggle; clean exit=0 frames=180; toggles=2; extEnterKeys=1; extEnterClicks=1; chatIntercept=False; appliedLast=…instances=21 frame=2560x1440`。
  - 最新 transcript/log（19:20:43，`transcripts/enter-focus-probe.json` 55,309 B、`logs/enter-focus-probe.ra2.log` 87,035 B）：`exploratory[0].ok=true cleanExit=true finding=enter-activates-focused-toggle error=""`；C# toggle `Toggle→Toggled clicks=1 generation=1 frame=9` 与 `Toggled→Toggle clicks=2 generation=1 frame=25`；`extEnterKeyLines=["ui key key=Enter consumed=1 focus=3"]`、`extEnterClickLines=["ui click serial=3 key=Enter"]`、`extFocusCleared=[]`、`imeTargets=[]`、`chatInterceptAfterEnter=false`、`escapeSentByHarnessToCloseChat=false`、`extApplied` 三行 21→22→21、最后 applied `instances=21 frame=2560x1440`、最后 drawn 21、`extCleared=["ui overlay cleared gen=2 reason=inactive nodes=0"]`、clean exit code 0 frames=180、`finalStateHash=1245166694513018886`、`normalizedReplaySha256=118f0f0f0788e217e42c8cd46d833d0969c815bf6b9c34969207e61566f1ebaf`（与 5 个非暂停 clean case 相同；`keyboard-nativeaot` 仍为 R62 记录的 `207c77d8…`）、`foregroundUnchanged=true`、window hidden。**无需改 Oreo 源码或重建 exe D。**

## 5. 初始 Tab 负向发现：保留 stock，不改

- R62 §3.5/`stock-tab-probe` 现象：初始 ext focus none 时真实 Tab 不被 overlay 消费（0 ext key/click/focus/toggle），但触发 stock 行为：skirmish shell chrome built、overlay `cleared gen=2 reason=inactive`、模拟帧停导致 frame180 leave 不发；R63 复现。
- 源码：`Oreo/src/app/input/hotkeys.rs:621–630` 对 VK `0x09` 返回 `HotkeyFallback::DiplomacyDialog`（`hotkeys.rs:917` `NamedKey::Tab→0x09`）；`dispatch/hotkey_dispatch.rs:218–233,270–293` 将其分派到 `input::diplomacy::open(...)` 打开游戏内 Diplomacy 页面（惰性构建 shell chrome）。`ext_ui/host.rs:713–716` 在 `!surface_active || !ext_keyboard_active` 时直接返回 false；初始无 pointer press 时 keyboard mode 为 false（design：pointer press 聚焦按钮进入 keyboard mode，无“初始自动 focus”）。
- 结论：这是 stock Tab 的真实 fallback 副作用，不是本 Enter 优先级缺口的同类问题；自动初始 focus 或全局屏蔽初始 Tab 会改变 stock 输入/焦点语义，风险大于收益。按任务保守默认**不改**，`stock-tab-probe` exploratory 语义不变；文档明确初始需先 pointer click 聚焦再使用 overlay 键盘键。

## 6. 最终 exe D 实跑与脚本修正后重跑（已 PASS）

- 本 agent 未重建/启动最终 exe；`Oreo/src/**` mtime 已变化，旧 exe B `1832bd13…` 对本修复过旧。lead/verify 已构建最终 exe D（`ee5a38aa…`，证据 `ui-final-r64`）并实跑 `-IncludeEnterFocusProbe`：首次 19:14:06 运行六-case 全 PASS，`enter-focus-probe` 产品行为全部符合预期（两行 C# toggle `Toggle→Toggled clicks=1 generation=1 frame=8` + `Toggled→Toggle clicks=2 generation=1 frame=24`、`ui click serial=3 key=Enter`/`ui key key=Enter consumed=1 focus=3`、无 IME/InGameChat、applied 22 后回到 21、last drawn 21、仅末尾 `cleared gen=2 reason=inactive`、clean exit frame180），但整轮因本 agent 的 state 行断言自失败（§4.1）。修正 root 脚本后，lead/verify 在同一 exe D 上重跑 **PASS**（§4.1）：`ok=true result=PASS failureCount=0`、六-case `cleanLaunchCount=6 packRunCount=5`、`exeFrozenDuringRun=true packSourcesFrozen=true`、`exploratory[0] id=enter-focus-probe ok=true cleanExit=true finding=enter-activates-focused-toggle`（最新 summary 19:19:46–19:21:07；toggles 两行 frame9/frame25）。
- 实际 simulation hash / replay：`finalStateHash=1245166694513018886`；exploratory run `normalizedReplaySha256=118f0f0f0788e217e42c8cd46d833d0969c815bf6b9c34969207e61566f1ebaf`，与该 exe D 的 5 个非暂停 clean case 相同（`keyboard-nativeaot` paused 仍为 R62 记录的 `207c77d8…` 差异）；`foregroundUnchanged=true`、window hidden、clean exit frames=180。最终状态：**无待本 agent 执行的验证项**；脚本修改仅 root 测试脚本/文档，未改 Oreo 源，exe D 无需再重建；全量最终封板由 lead/verify/QA 记录。本修复仍只属本地展示层（§20.4）。
- disabled/hidden 真实 OS 样本、right/middle/wheel、硬件 double-click、非 100% zoom/letterbox/DPI 仍未新增验证（沿用 R62 边界；sample 未改）；host 单测覆盖 disabled/hidden 清理。
- **§20.4 口径**：本修复只属于本地表现层 UI 的键盘输入/本地 Toggle 重绘闭环；不构成“点击→游戏逻辑→联机复制→各端一致”闭环，不对任何 UI 逻辑操作作联机能力宣称。
- 未 commit/push；评审原文未改。

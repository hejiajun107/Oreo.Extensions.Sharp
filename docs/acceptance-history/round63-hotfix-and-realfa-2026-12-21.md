# Round 63 夜间续跑（2026-12-21 01:10 → 02:25）：真实客户端回归根因修复、最终 exe B 复验、ObjectExtAdvanced 真实 Anim/Bullet 帧、app crate 测试实证

承接 [Round62 总览](<round62-night-sprint-roundup-2026-12-21.md>)。误关机恢复并完成 R62 提交（root `7fbaf67` / Oreo `16bbee5`）后继续：重建含 F7 的 client，A/B 回归暴露并修复 R62 真实运行时回归（epoch 清零时机），再次重建最终 exe B 并全量复验；新增 ObjectExtAdvanced 真实引擎 Anim/Bullet 帧测试（双后端 byte parity）；运行 R62 遗留的 app crate 测试。

## 1. 最终验证（自然完整）

- **`test-engine.ps1 -Full` R63 自然完整跑完**：`r63-final-green`，`artifacts/testflow-r63/engine-runs/r63-final-green/`，**PASSED / exit0 / 340.40s**；34/34 sections PASS：
  - integration `ext_native_host_contract` **5/5 PASS**（exe `7a7ac8ce…`）；
  - Pack.All **49/49**（R62 47 + R63 两个 ObjectExtAdvanced real-frame tests；含 epoch NativeAOT/CoreCLR 1/1、typedini NativeAOT/CoreCLR 1/1、txn F5/F6）；
  - core lib **6546 passed / 11 WAIVED known baseline failed / 605 ignored = 7162**（26.57s；失败名单与 R61 baseline 完全一致，无新增；比 R62 +2 = objext real-frame NativeAOT/CoreCLR）；core exe `750c46e0…` 193,794,048B @02:07:33（objext run5 构建，Cargo 认证 fresh，复用未重编 monolithic）；
  - **合并 core+integration：6551 passed / 11 WAIVED failed / 605 ignored = 7167 total**。
  - script sha `5d30812e…`；tree stamp start=afterBuild=end：root `7fbaf67d…`、Oreo `16bbee52…`、2190 inputs max mtime 02:05:09（ext_native tests-only）；cargo 仅3次：check 45.38s、integration 255.13s、core reused 0.68s。

## 2. 最终生产二进制 exe B 与 A/B 回归修复（ui-client-final-r63 + epoch-r62）

- **Exe B（最终）**：`Oreo\target\debug\vera20k.exe`，142,836,736B，mtime 2026-12-21T01:56:15.891，SHA-256 **`1832bd136614b61c0423da7ad8127e99d3f4f959c6b8b1e1b9180a8c68444a5c`**；`cargo build --bin vera20k --offline` exit0 01:56:19（10m14s）。含 F7 RestoreFlag + R63 epoch 修复 + txn Drop 修复。旧 exe A `83af910f…`（01:23:03，clean HEAD 16bbee5）归档 `artifacts/ui-final-r63/exe-A-83af910f/`。
- **Exe A 暴露 R62 真实回归**：`client-probe-e2e` NativeAOT/CoreCLR 自动 OEXT：put tag=put、created tag=created 后 first-update tag=new、removed puts=0；baseline R61 f4cb7a17 同 packs PASS。`client-ext-e2e -Pack ObjectExt` runtime+effect PASS 但 `--replay-verify mod-with-ext` FAIL（recorded `0xc676c25e977bcb4c` vs reconstructed `0x939b6d9068311dd0`）；baseline PASS（mod `9685832805240356906`）。
- **根因**：R62 将 `begin_scenario_epoch()` 放在 `app/loading/transitions.rs::apply_map_load_result`（install 时），但真实加载在 transition 之前已创建初始单位并派发 OEXT `Put/Created` hooks；迟到的 epoch 通知 `ResetForScenario` 清掉刚建好的存储，导致 first update 重新建实例。`--replay-verify` 不经过该 transition，故 live 与 reconstructed startup 身份不一致。
- **修复（2 个生产 callsite）**：`app/loading/pump.rs::begin_loading` 顶部在 `LoadingSession::from_request`/world 构建与 hooks 之前调用 `begin_scenario_epoch()`；`transitions.rs` 删除迟到调用。不改 snapshot/ext_native/generator/bridge；同 match restore 仍走 `restore_scenario_state` RestoreFlag；新 match/重开仍在任何新 hooks 前清状态（C# epoch 44/44+control12/12 仍适用）。
- **Exe B 复验（ui-client-final-r63）**：
  - **PASS pixel**：EXIT0 66.27s，6 hidden muted runs/32 PPMs；26,784/26,784 panel px changed、outside 0、bbox `[24,72,272,180]`；hover #404040→#606060 3427 px；toggle 34 px、ink 162→196、components 6→7（新增 d）；hashes stock `1009736015523359744` / overlay `18260152841954317190`；`artifacts/ui-final-r63/pixel/**`。
  - **PASS OS input**：EXIT0 85.9s，6/6 clean cases + CoreCLR replay matrix；exeFrozen/packSourcesFrozen true，零音频标记；额外 Enter-with-ext-focus 仍被 stock chat 抢占（负发现：real click 后 focus serial3/Toggled clicks1/applied22，real Enter→IME InGameChat、0 ext Enter/toggle）；stock-tab side effect 复现。`artifacts/ui-final-r63/os-input/**`。
  - **PASS 回归（exe B 上全部）**：`client-ext-e2e -Pack ObjectExt` 23.05s（mod `9685832805240356906` = baseline；replay-verify mod-with-ext exit0 同 hash，control-noext exit0、control-with-ext exit1、mod-noext exit1）；Round47 PASS 23.03s（mod `4759329946972034892`）；TypedIni PASS 23.41s（mod `17543095816110461191`）；ClientProbe NativeAOT PASS 40.83s + CoreCLR PASS 43.19s（control=control2 `12569771752959507650`，mod=mod2 `16429511052389684584` = baseline，transcript 203 lines sha `4f0ca265…`，credits PASS，自动 OEXT：attached4/created4/put4/first_updates4/milestones5/removed1/max_counter180，replay verification PASS）。
  - **fast-csharp**：exe B `-RequireFreshHost` 机械 **STALE**（exit2，仅 host stage）：最终 ext_native.rs mtime 02:05:09（tests-only +1088/-0，sha `7b4f6194…`）> exe B mtime 01:56:15；生产二进制内容不受测试模块影响，按 lead Option A 保留 exe B 为最终生产二进制。不加 `-RequireFreshHost`：default **19/19 stages PASS** 78.39s、AllPacks **42/42 PASS** 143.2s，均标 `host=STALE`/managed-only（非 native-host 验证）；checks TypedIni24/UiHeadless116/QaF1 94/QaMinor98/ObjExt305/UiAbi452。证据 `artifacts/ui-final-r63/fastloop/**`（含 stale 尝试）。**Round64 如需机械 fresh 需重建 client**。
  - Pack 哈希注意：fastloop 重发布非确定性；最终 canonical UiOverlay `d9e72c4c…`/CoreCLR UiOverlay `b8ec59f6…`/ObjectExt `f0fc40b4…`/Round47 `048ac1de…`/TypedIni `861ca816…`/ClientProbe `6d09c24b…`/CoreCLR ClientProbe `e3361c1f…`；UI pixel/OS 证据捕获时 exercised pack `3f481799…`/`f629fdc7…`（client-ui-pixel-e2e.ps1 默认 exe pin 1832bd13、pack pin d9e72c4c；pixel 证据副本/日志 pin 3f481799，已记录）。`client-ui-os-input-e2e.ps1` 仅加 opt-in `-IncludeEnterFocusProbe`，原 6 例断言未变；helper 未变。

## 3. ObjectExtAdvanced 真实引擎 Anim/Bullet/多类型帧（objext-real-r63）

报告 `docs/acceptance-history/objext-real-r63-2026-12-21.md`、`artifacts/objext-real-r63/**`；`test-engine.ps1` 新增 39a/39b sections 与 parity baselines。
- `Oreo/src/sim/ext_native.rs` 仅在 `#[cfg(test)] mod tests` 末尾追加 +1088/-0（485,366B，mtime 02:05:09，sha `7b4f6194741a96d2c633e030de7dae2e5d90e88b49cad7c7e47fad8cdd45b220`）；**无生产 Rust/C#/client 编辑**。
- 两个 env-gated tests：`object_extension_advanced_real_frames`（NativeAOT，`OREO_EXT_TEST_OBJEXT_ADVANCED=<publish>\OreoPack.ObjectExtAdvanced.dll`，e6fc8050…）与 `_coreclr`（`OREO_EXT_TEST_OBJEXT_ADVANCED_CORECLR=artifacts\objext-real-r63\coreclr\manifest.json`）。**R63 自然 test-engine 39a/39b 均 PASS**（1/1 each），focused run5 亦 NativeAOT ok 0.07s / CoreCLR ok 0.14s。
- **真实 `advance_tick` 29 ticks、零 `Scripts=`**：5 个扩展 attach；2 辆真实坦克的 AdvancedStateExt（16 fields incl nullable/arrays/300-elem/unicode）、AlphaThrowingExt（first-update 抛异常被隔离/计数/恢复）、ZetaSurvivorExt（own handle/checksum）逐 tick 精确；2 个真实 AnimClass：FIRE handle3 Updates 1..7、mood 循环、Samples[0..6]、tick8 retired/swept；GLOW handle4 Updates1..7、tick8 因 FIRE 完成被 LogicVector 中段压缩跳过（native `next_live_object` 契约）、tick9 恢复 Samples[0..6,8]、Updates11、tick13 retired/swept；OEXT Anim handle 集合每 tick == live AnimClass 集合。真实 fired BulletClass handle5：tick12 live updates1/lastCell157/trail[11]，tick13 被 GLOW 压缩跳过，tick14..27 Updates2..15、Trail[11,13..19] 封顶8、lastCell158..171，tick28 detonated/retired/swept 且目标 HTNK HP 4000→3975，tick29 稳定；最终 state 无 Anim/Bullet entries、Techno entries 保留。`Removals/Detonations` 字段在同 tick sweep drop entry 后不可见，生命周期由 retirement tick/entry消失/单弹计数/25伤害证明。
- **双后端 byte parity**：per-tick OEXT bundle 198,646B sha `00990811…0cf33`、final state 7,428B sha `036d98ef…ddd28` NativeAOT == CoreCLR（R63 39b 独立比较通过）。
- 迭代 run1-4 均为测试自身过拟合/编译（own handle、compaction skip、i64/usize、Bullet delta），已如实记录；run5 绿。
- 限制：CoreCLR manifest/packs 在 ignored `artifacts/objext-real-r63/coreclr/`（`stage-coreclr.ps1` 重建；若 artifacts 不在需 tracked manifest）；未做 multi-pack real-engine/NativeAOT sidecar；未用 advanced pack 做真实客户端 muted E2E；test-engine env 接线由 test-flow 完成并经自然运行验证。

## 4. App crate 遗留测试实证（app-tests-r63）

报告 `docs/acceptance-history/app-tests-r63-2026-12-21.md`、`artifacts/app-tests-r63/**`。
- `cargo test -p vera20k --lib --offline --features test-focus,tests-app,tests-app-match --no-run`（01:23:09→01:31:37, 8m27s）→ test exe f2229f4aad19ef1f，188,322,304B sha `424E1129…3176`；直接运行（RUST_MIN_STACK、--test-threads=1）：
  - `app::ext_ui::tests::` **15/15 PASS**（R62 render_frame_at/origin 改动未破坏 R60/R61 tests；但非零 origin 路径仅由真像素 E2E 覆盖，无单测）；
  - `app::match_runtime::redraw_gate::tests::` **7/7 PASS**（需 `tests-app-match` feature，否则编 0 个）；
  - `app::persistence::resource_load::tests::app_prepare_rejection_leaves_live_extension_state_untouched` **1/1 PASS**（真实 RA2 retail Data：rulesmd/artmd hashes；NativeAOT runtime snapshot sha 82534036…；8.21s，另一次13.06s；负控：env unset 静默 skip、bad pack path FAIL exit101）；**路径更正**：真实路径是 `app::persistence::resource_load::tests::…`（R62 文档 shorthand `resource_load_tests::` 匹配0 tests，Round62 总览/§5 txn-app doc 已在本轮更正为真实路径）。
  - 合计 **23 passed / 0 failed**。可选相关：transitions game-speed 1/1 PASS；`app::persistence::tests::` 27 pass/1 fail/2 ignored，fail 为 `cloak_restore_tests::player_load_restarts_mid_cloak_without_reentering_cloak` 缺 `Hills.mmx`（retail fixture asset gap，测试/fixture pre-R62；非 R62/R63 回归，未豁免）。
- R63-tree rerun 因 cargo 锁竞争/时间由 lead 取消（0 compiled/0 tests），所以这 23/23 证据绑定 R62-tree binary（HEAD 16bbee5）；R63 pump/transitions 改动由 exe B 真实客户端回归与 test-engine 验证。完整 `app::` 985 tests 未全跑；GPU staging fault injection 未覆盖。

## 5. R62/R63 账本状态

- D4 WAIVED 最新基线：**6551 passed / 11 WAIVED failed / 605 ignored = 7167 total**（R63 core 6546 + integration5；`artifacts/testflow-r63/engine-runs/r63-final-green/`；无新增失败；R62 为 6549/11/605=7165）。
- D1/D12：R63 exe B 再次独立像素 PASS + OS input 6/6 + CoreCLR/1600×900 + pause/Resume；进入 exe B 的 R63 生产修复是 epoch begin_loading；仍 PARTIAL（Enter 仍被 chat 抢占、初始 Tab stock、disabled/zoom/DPI/人工可见未验收）。
- D6：证据增强但 final tree 因 tests-only mtime 机械 STALE，exe B managed fastloop green；Round64 重建 client 以获 fresh-host；R63 其余详见 testflow-r63 报告。
- 晚 01:16 左右完成 R62 提交/push；R63 提交见最终回报。全部代理已收尾，当前无 cargo/client 运行。

## 6. Round64 建议

1. 重建最终 client（测试-only 后仅 mtime 变化）→ fast-csharp `-RequireFreshHost` FRESH；顺带清 UI/OS input 证据与 canonical pack pin 对齐。
2. 真实客户端 save/load + 长局/多局（评审 §19.5-6）：用 production prepare/commit、`restore_scenario_state` RestoreFlag、typed cache revalidate 验证 credits/OEXT/auto/typed 跨存档与 same-match restore；多 match 同 seed 清零；多人边界。
3. UI 键盘优先级：ext focus 持有且 chat 未激活时 Enter 应激活按钮（当前被 chat 抢）；初始 Tab/focus 策略；disabled/hidden/double-click/zoom/DPI OS 测试。
4. TypedINI F4 minor（array-literal defaults limit/whitespace）、自动 rules-change 检测、struct/collection；ObjectExt structs/Dictionary；app:: 全量（Hills fixture 处理）；txn `_lastScenarioEpoch` 先置后失败可重试；sample bridge copy；完整 build-and-test 最终复跑。

# Round 67（2026-12-21 23:30 → 2026-12-22 00:10）：联机 live checksum 纳入 native extension state + exe F 全链路复验

来源：用户 23:03 更新评审 `specs/oreo-csharp-stage-review-2026-12-19.md` §21.5 优先级1 / §22.4 优先级3：LAN/WOL live multiplayer checksum 未折入 `ext_native::state_bytes()`。`checksum-r67` 只读确认，Option A 实现；lead 构建 exe F 并在最终 canonical packs 上完成自然全量 + 真机回归。

## 1. 风险确认（修复前）

- `sim/multiplayer_checksum.rs::compute_multiplayer_frame_checksum` 折入 retail fold、credits、health、triggers/tags/globals、Wasm `ExtModules::checksum_digests()`；**不读** `ext_native::state_bytes()`。`ext_modules` 是 Wasm 子系统，不是 Oreo native ext；`world_hash.rs:516-519` 只在单机/replay `state_hash` 折 native ext bytes。
- LAN protocol-2：checksum 写入 `FRAMEINFO` header、ring 保留、dispatch 时比较，mismatch → `ChecksumMismatch` 致命 modal；WOL relay-sequenced：每 15 帧上报 relay 比较，DESYNC → `SequencedError::Desync`/ScenariosDiffer modal（watcher 每 240 帧）。Frame checksum 在 Logic 后、command exchange/DoList dispatch 前计算；`FrameEnd` 后置 hook 的 mutations 下一帧才入 checksum/state hash（既有 timing）。
- 无 wire/ABI/pack/bridge 变更：checksum 仍是 opaque u32；`VERA20K_NETWORK_BUILD` build hash 已阻止不同 build 混局；无需 HostApi/export/schema 变更；stock 无 runtime 的 checksum 保持 bit-identical。
- 语义后果记录：native `[SaveField]`/`OnSaveState`/OEXT state 现成为 live-authoritative；若 pack 把 client-local presentation/非确定数据存入 SaveField 会产生 false desync（它本已在 `state_hash` 身份中）。active pack 每帧支付 `save_state` 序列化 + SHA-256（历史 Scripts ~14–33µs/1–2KB；advanced state ~11.5KB/structured 36KB 需基准）；stock 只多一个 cached OnceLock 分支。

## 2. 实现（`Oreo/src/sim/multiplayer_checksum.rs`，唯一 Oreo 修改，+213/−3；ABI 不变）

- `NATIVE_EXT_STATE_DOMAIN = b"oreo-mp-native-ext-state-v1\0"`。
- `compute_multiplayer_frame_checksum` 保持签名；读取 `ext_native::state_bytes()` 一次并委托 private `compute_multiplayer_frame_checksum_with_native_state(..., Option<&[u8]>)`。
- private `fold_native_extension_state`：`None` 立即返回（stock 原值不变）；`Some(bytes)` → SHA-256(domain tag + exact framed bytes) → 8 个 LE u32 words 通过 `fold_value` 折入，位于 Wasm digests 后、`trace_network_frame` 前。不包含 epoch/shutdown latch。
- 新 pure unit tests（`tests_sim_h_o`）：`stock_checksum_is_exact_without_native_extension_state`、`native_extension_state_changes_the_live_checksum`、`native_extension_state_fold_is_order_and_payload_sensitive`。`sim::multiplayer_checksum::tests` **10/10 ok**（7 旧+3 新；`artifacts/checksum-r67/test-all-checksum.log`；直接 exe RUST_MIN_STACK=16MB）。可选 env-gated FrameOnly integration patch 已准备 (`artifacts/checksum-r67/frameonly-test.patch`/test-engine section) 但未应用/未跑；相邻 `ext_modules_action_tests::a_modifier...` 未单独跑（未启用该 feature group）。
- 风险/未证：真实双端 LAN/WOL extension E2E 未做（需要两实例/relay 环境）；单端 pure tests 证明 fold 覆盖/敏感性/stock exact；性能未 benchmark；这关闭共享 checksum 覆盖漏洞，不等于 D21 命令复制闭环。报告 `artifacts/checksum-r67/REPORT.md`（42KB 设计/实现/风险/tests）。
- ABI：`python tools\abi_gen\abi_gen.py --check` PASS（generated C#/Rust ABI match schema; append-only lock OK）。

## 3. 最终生产 exe F

- `Oreo\target\debug\vera20k.exe`：**142,926,848 B**，mtime **2026-12-21T23:43:16.1819045+08:00**，SHA-256 **`e0774b5c24e9958254332c92163f7cb10ef88006070499cb317ca5f9c846f967`**。
- 构建：`cargo build --bin vera20k --offline` exit0 wall **593.9s**（log `artifacts/final-exe-f-build.log/-exit.txt`；23:33:25–23:43:19 含构建准备）；从唯一修改 checksum + R66 冻结树构建；之后 Oreo/src 冻结。
- fast-csharp fresh on F（packs republish 之前，exe F newer than refs/bridge `885f740a…`）：default **19/19 stages PASS** wall **48.32s**；AllPacks **42/42 stages PASS** wall **118.12s**；host FRESH。日志 `artifacts/round67/fastloop/{default,allpacks}-r67-*`。AllPacks 重发布最终 native packs（23:44–23:46），之后不再 build/publish。
- final canonical packs（R67 test-engine/E2E 实际 exercised）：native UiOverlay `4fcd32d5450b46d0579c94bcc61f00051bad4a485607f9855ff2abdac8b8af7f`；ObjectExt `52424a0a82448abc59bf1ff708c5543a81a2d750ab30980e8164179567b16a6c`；ObjectExtAdvanced `9bcffaf53110bcac41246d06d33f55cbdeb75aefb8fc00509cd299611b45e00e`（unchanged）；ObjectExtStructured `944bed2c76777f4c9e960d666ec9ea6cd62ad06a1118a50a39b6ff3e56cc4c06`（unchanged）；TypedIni `01ac0ec13b4b14d7eed5295416857653cbc98b3c06c337d667e929efa99d8bc1`；TypedIniClientProbe `c3b06113d5f6870cc71f31149872b630af66453fca9dbedbe6598883f072c46f`（unchanged）；ClientProbe `5ccce2ab53946492daa14c9291fd41f33d3d1a20e92d37e3487106f83285ffd5`；Round47 `0207a0d274e33cdfade0a67dafd03626ec86f4bff0339d626a92816fdcf21b57`；Pack.All `39c9516688ab5b83bb4867218a6f3ae653209b70e735e0cfdcd38de871d47c57`；CoreCLR UiOverlay `c99061fd86c576e083192c95d73155758726e4d88a46cabc287485438ecae66d`，SDK `4b0d0a294059ab65333d538f23cc235a4caedc89975070e495655511ba6f833f`，Raw `224cfca47e6bdbf23fd05e51a33d3eee12d59033b3a5d83d8086442a6909d958`，Demo `9cb2d3d77305d03760e3fc0d7acfe06c931fdd3d7820d97629616271bb3f5f92`；CoreCLR ObjectExtAdvanced `0c7ce868…78b31b`（staged）；bridge `885f740a…8780c8`。

## 4. 自然完整 `test-engine.ps1 -Full` r67-final-green — PASS

- 23:47:32.697–23:57:27.779，exit0，wall **595.08s**；script sha `033e2787…`；34/34 sections PASS；最终 console `ENGINE REGRESSION CHECKS PASSED`；audit `artifacts/testflow-r67/engine-runs/r67-final-green/**`；tracked `docs/acceptance-history/testflow-r67-2026-12-21.md`。
- 计数：integration **5/5**；Pack.All **52 passed / 0 failed**；section35 chain 1/1；39a **1/1** on FINAL native Advanced `9bcffaf5…` + 39b **1/1** on staged CoreCLR `0c7ce868…`；parity 198,646B `00990811…cf33` / state 7,428B `036d98ef…ddd28` 与 R63/R64/R66 相同。Core full raw `FAILED`(exit101 waived)：**6552 passed / 11 failed / 605 ignored = 7168**（31.53s）；11 失败名单 vs R63/R64/R66 diff **0**；3 个新 checksum tests 全 `ok`；**合并 6557 passed / 11 WAIVED failed / 605 ignored = 7173 total**（R66 6554 +3）。
- Cargo：check exit0 79.56s；integration rebuilt fresh=False 468.84s → 23,262,720B @23:56:35.909 sha `8ec928c808c465c14c9aa8fdd68ade6a713b9fbf8572a86b680ac00d5c7fa3fc` 5/5；core test unit fresh=True reused 0.85s（23:32:42.887 预构建含 3 新测试的 binary 193,895,936B sha `97be334de1b5f261f4a2fa8c359875dfd3366ffda892f512fe807dd7a6b8601b`；Cargo certified）。tree stamps start=after=end root `c2f3691…` clean、Oreo `c869ece…` dirty only checksum、2190 inputs、max mtime 23:30:13.313。runtime packs exercised = final canonical（`artifacts/testflow-r67/packs-at-engine-run.txt`）。
- `build-and-test.ps1` R67 未重跑（唯一改动 Rust core checksum，不影响 C#/ext-native/loader/packs；R66 23:12:41 全 PASS 仍适用，最终 packs 由 R67 fastloop/ABI/test-engine 验证）。诚实边界。

## 5. exe F 真机回归（final canonical packs）— e2e-f-r67 / lead

证据 `artifacts/round67/e2e/**`（logs/summary/exit）；全部隐藏 muted `-SPAWN -NOAUDIO`、无音频标记、无 CUA/全局输入：
- **pixel PASS** exit0 69.5s（exe F，final UiOverlay `4fcd32d5…`）；[指标同前]。
- **OS input PASS** exit0 81.4s：6/6 clean + CoreCLR replay + enter-focus-probe PASS。
- **D6 strict 8-case on F/final packs PASS** exit0 149.3s：strict-overlay closure 7/7 on final SDK/Raw/Demo/CoreCLR pack `c99061fd…` + Toggle/Tab/Escape/replay/teardown；strict-objectext-advanced 7/7 + ANIM/ADV/ALPHA/SURVIVOR/contained + replay/teardown；legacy-overlay 2-artifact 加载同 hash/teardown；tamper runtime/dep fail-open 0 loaded normalized==control；missing-hash/dep preflight ERROR raw==control；全部 exit0/180；见 `e2e-f-r67` 报告/doc（若已落盘）。
- **TypedINI real-client probe PASS** exit0 40.6s（64 values/180 invalid/70 lines/replay；final pack `01ac0ec1…`）。
- **ext E2E PASS**：ObjectExt（hash 9685832805240356906）、Round47（4759329946972034892）、TypedIni（17543095816110461191）; **ClientProbe NativeAOT PASS 40.6s + CoreCLR PASS 40.8s**（control `12569771752959507650` / mod `16429511052389684584`）。
- **save/load full on F PASS exit0 233.4s**（script 分类不变量，9/9 scenarios：stock-stability、clientprobe-save-load、multi-match-clientprobe、cross-process-load、typedini-save-load、multi-match-typedini、objectext-save-load、objectextadvanced-save-load、clientprobe-long-1500；`artifacts/round67/e2e/save/**`；exe `e0774b5c…`）。**口径仍 PARTIAL**：restored tick/credits/ext bytes/rollback 分类不变量 PASS，但 stock normalization 使 full state_hash/post-load credits/OEXT 轨迹偏离未加载 control（F1–F6 同 R64）；不是 bit-exact/联机恢复等价。
- **authored-map attempt3-E on F**：control exit0 900f hash `2919939655383748917`、mod exit0 900f hash `9593675674709842403` 无 panic；ALPHA contained11/recovered2139/SURVIVOR2150/ADV put11/update2150/ANIM update901 等；**BULLET=0** → strict 默认 exit1 仅无 Bullet，真实客户端 Bullet 仍 PARTIAL/未观测；Bullet 证据仍 R63/R64 real-engine 双后端。
- 未在 F 上重跑：legacy×144（R65 D PASS）、client-ui-e2e trace（R64/R66 D 证据）、release（R65 release exe 独立）、三份 R66 R65 细节边界沿用；E 上原 R66 证据仍存。
## 6. 口径/提交

- 新完成：live multiplayer checksum 纳入 native ext state（Option A）+ pure tests + exe F 全量自然 test-engine + F 真机像素/OS/D6/TypedINI/ext/ClientProbe/save 分类不变量 PASS。
- 仍未关闭：**D21 OPEN**（无复制的 UI 命令/无双端 loopback；live checksum 覆盖风险已修但双端真实 LAN/WOL extension E2E 未做）；**D6 PARTIAL**（strict opt-in 等）；**save/load PARTIAL**（non-bit-exact）；**真实客户端 Bullet 未观测**；app:: 全量 68 既有/环境失败；D19 Hook2/3 OPEN；D7/D8/D18 PARTIAL；D4 11 WAIVED 不可新增。
- 提交：Oreo checksum commit、Root testflow-r67/e2e-f/round67 docs/scripts commit 见最终回报；artifacts ignored。


## 7. Round68 补记（00:40）：QA 签字 + 真实双进程静音 LAN 覆盖
- QA r67 `artifacts/qa-r67/REPORT.md` ACCEPT exe F/debug scope（无确认 Major；M1 active cost/side-effect 已披露；M2 生产 wrapper/双进程实测缺口见下；M3/M4 已由 d1fcd55 修）。
- **lan-dual-r68 严格静音真实双进程 loopback PASS**：stock 与 FrameOnly 各 host/guest exit0、191 rows 0..190、host==guest before/digests/checksum；stock vs FrameOnly before/digests 191/191 equal、checksum 191/191 different（first0 last190）→ native fold 在真实 LAN 生产 wrapper 生效且对称，stock checksum 不变。FrameOnly native loaded/shutdown 真机行齐全；`artifacts/lan-dual-r68/**`。未做 positive desync modal/WOL relay（见 round68 §2）。
- bullet explicit OS attack 实验见 round68 §3：input→Select/Move/AttackMove→movement 真机证，Attack action1 未接纳/Bullet0，PARTIAL 不变。


## 8. Round69 补记：positive LAN desync 真机实测
- M2 positive detection 已由 `lan-dual-r69` 在 exe F 上实现：test-only divergent pack + muted twin LAN 300帧 → diverge host0/guest1 双端真实 `ChecksumMismatch frame260`/blocking modal（controls clean equal）；见 round69 文档。WOL relay-sequenced/clean modal dismiss 仍余。


## 9. Round71 后续（历史更新）
- exe G（Oreo d5ecb42，仅 entry.rs D6 early-exit teardown）在 R71 final packs 上复验：natural r71-final-green PASS 34/34（merged 6557/11/605=7173，diff0）、D6 strict 8/8、G 真机 pixel/OS/TypedINI/ext/ClientProbe/save9/9/directed Bullet 108行 PASS；R67 checksum 行为保持。见 round71 文档。


## 10. Round74 active-cost benchmark（QA M1 指示性补充）
- debug G / release R72 真实 muted twin LAN 300帧整进程计时，stock / small FrameOnlyDiverge / large ObjectExtAdvanced 各1 warmup+5 measured，36/36 valid。无可分辨 active-state 整进程开销：debug small−stock +0.85ms、large−stock +19.96ms(+64µs/frame，5/5正但小于噪声spread)；release small−stock −26.3ms、large−stock −26.0ms在噪声内（非加速结论）。whole-process含 startup/hook/serialization/SHA/render，非隔离SHA、非生产多pack；见 checksum-active-cost-r74/R74 证据。M1性能风险得到指示性边界，不提升任何口径。

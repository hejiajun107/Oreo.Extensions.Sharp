# Round 65 follow-up（2026-12-21 20:00–20:40）：D6 strict 真机、legacy 兼容复验、release 构建/性能、ObjectExtAdvanced Bullet 边界

> 承接已封板并 QA 签字的 Round 64（Root `f2d4ec7`/docs `981ab92`/`90e3bc5`，Oreo `3ae4cfd`，最终生产 exe D `ee5a38aa…6450d664f2`）。本轮不修改 Oreo/src/C#、不重建 exe；新增 scripts/docs/artifacts，真实客户端仍全部隐藏 `-SPAWN -NOAUDIO`、fail-closed 音频标记、无 CUA/全局输入。

## 1. D6 opt-in strict integrity 真机验证（d6-strict-client-r65）— 8/8 PASS

- 新 `client-d6-strict-e2e.ps1` sha `3ebbce55…13ab3be`；最终 clean attempt6 EXIT=0 wall146.43s，8/8 cases PASS（exe D；CoreCLR bridge `885f740a…`、packs canonical）；全部 hidden/muted/无音频标记/clean exit180。
- **strict-overlay**：strict manifest 7/7 closure 按引擎顺序验证（bridge + UiOverlay pack `e3ab5869…` + runtimeconfig `a21fa808…` + deps `d9769eeb…` + Sdk.Raw `82220edb…` + Sdk `de0eaaf8…` + UiOverlayDemo `59b7aa8f…`），summary `7 artifact(s) (strict integrity closure: bridge + packs + runtimeconfig + deps + dependencies)`；loaded CoreCLR backend2；真实 PostMessageW hover/click→C# Toggle→Toggled clicks=1→applied/drawn22→Tab/Escape consumed→cleared；hash `9431057625997603756`≠control `1609537844765213330`；replay-verify with manifest exit0/noext exit1。
- **strict-objectext-advanced**：7/7 verified；loaded CoreCLR backend2；`OREO_OBJEXT_ADV_TRACE=1` 实际 ANIM update=1153、ADV update=374、ALPHA ok=370、SURVIVOR=374、contained AlphaThrowingExt exceptions=4；hash `7781095272239715899`；replay-verify with manifest exit0/noext exit1。
- **legacy-overlay**：旧 manifest（bridge+pack 2 artifacts，无 integrity）仍加载，旧 summary `2 artifact(s) (bridge + all packs)`，同 Toggle/hash `9431057625997603756`；legacy 兼容保持。
- **负向 fail-closed**：tamper runtimeconfig（2 verified 后 mismatch `a21fa808…`→`3fbaa01c…`）与 tamper dependency（6 verified 后 UiOverlayDemo `59b7aa8f…`→`a60b3bc3…`）均 no loaded/C#/UI、preflight `1 planned, 0 loaded, capabilities 0`、normalized replay 等于 control；raw hash `17812223584563688518`（planned-but-skipped startup identity，非 control raw hash；未做隔离 A/B）与 missing-hash/missing-dep（preflight ERROR 因 Mods/mods alias 重复两次，0 layout/verified/preflight，raw hash == control）区分。所有负向 exit0/180 clean（fail-open）。
- Attempts1–4 为 harness 断言修正（trace env、Mods/mods 别名计数等），attempt5 并发碰撞 invalid 归档，非产品失败；evidence `artifacts/d6-strict-client-r65/**`；tracked `docs/acceptance-history/d6-strict-client-r65-2026-12-21.md`。
- **D6 仍 PARTIAL**：strict 仅 opt-in（默认 manifest 未切 strict）；无用户可见状态/preflight API；app teardown（entry.rs）未调用 `shutdown_runtimes`；base runtime/hostfxr 未在 closure；下一步见 doc §7。

## 2. legacy 二进制 pack × 144B host 在 exe D 复验（legacy-regression-r65）— PASS

- 保留 pre-R60 pack `OreoPack.Round47.dll` sha `923b4e82…935de`（1,364,480B，与 R62 相同）在 D 上真正 absent env 的 clean 运行：control exit0 180帧 hash `10455157698139575519`、replay sha `b3f74078…`；explicit `OREO_NATIVE_EXTENSIONS_MANIFEST` 加载 exit0 hash `4759329946972034892`、replay sha `02cba046…`（3 ext lines：manifest sha verified、loaded Round47 backend1、preflight 1 planned/1 loaded active）；**auto-discovery（fresh cwd `Mods/Round47/extensions`，全部 OREO_* truly absent）也加载** exit0 同 hash/replay，3 ext lines。
- replay-verify 6/6 PASS（control-noext exit0；control-with-legacy exit1 mismatch；legacy explicit/auto with legacy exit0 同 hash；noext exit1 反向）。与 R62 legacy 及 R64 当前 pack Round47 的 replay SHA 一致。
- 关键 harness 发现（非 loader 回归）：pwsh7/.NET `SetEnvironmentVariable(name,$null,'Process')` 留 present-empty 字符串，loader按 documented explicit-stock 抑制 auto scan；真正 Remove 后 auto 正常。attempt1 polluted env 留存披露；也解释 R62/R63 旧 wrapper auto 失败疑点（未重跑旧 wrapper）。旧 Round55/old bridge 二进制未重跑。Evidence `artifacts/legacy-regression-r65/**`；doc `legacy-regression-r65-2026-12-21.md`。

## 3. release 构建与 indicative 性能（release-perf-r65；原 agent 汇总前中断，由 release-docs-r65 从 artifacts 补齐 docs）

- `cargo build --release --bin vera20k --offline` 从冻结源码：20:02:42–20:16:54，exit0 wall852.16s（14m12s，154 crates，0 errors，既有 warnings）；`Oreo\target\release\vera20k.exe` **132,844,032B**，mtime 2026-12-21T20:16:52.8170364+08:00，SHA-256 **`53ee9ff3e002bab682b4add61bd29e371310e98e63b7bfe512d0f25e5876cd87`**；debug exe D 未改。
- 真实 release 运行（hidden muted `-SPAWN -NOAUDIO`）：plain180 smoke PASS exit0/hash `144049588925382650`、GPU init 2560×1440、clean shutdown、无音频标记；typed-ini 真机探针在 Windows PowerShell 5.1 **PASS** wall30.56s：NativeAOT TypedIni pack auto-discover、70 typed lines byte-identical sha `a37eaddd…`、64/64 values、180 invalid fail-closed、control `144049588925382650` / mod/mod2 `15973673867785956862`、replay matrix 5/5 同结果（与 debug D 一致）；首次 PS7 空 env 抑制为 harness artifact。
- **indicative 性能（共享机，非 benchmark gate）**：clean 运行 debug D 180×3 + 600×3，release 180×3 + 600×3；release vs debug D 中位：180 wall 7.516s vs 8.208s，frame_ms 1.607 vs 4.270，draw_ms 1.296 vs 2.925，service_ms 0.310 vs 1.345，tick_ms 0.229 vs 0.451，180 all hash `144049588925382650`；600 wall 14.404s vs 15.011s，frame_ms（详见 perf 结果/报告），all 600 hash `13154934250802824957`。早期矩阵尝试有并发碰撞/脚本变量 bug，被排除保留 provenance；无 FPS/长时 soak/多人/扩展 UI pixel on release（仅 typedini probe/plain smoke）。
- Evidence `artifacts/release-perf-r65/**`；doc `release-perf-r65-2026-12-21.md`（由 release-docs-r65 补齐）。

## 4. ObjectExtAdvanced 真机 Bullet 边界（bullet-e2e-r65）— 仍未观测，PARTIAL

- 默认生成图 600 与 1500 ticks：丰富 ALPHA contained/recovered、ADV、ANIM 等证据；Bullet 全计数 0（无弹丸发射）。Author armor fixture attempts：Guard MTNK vs 静止 NAHAND（attempt2，600 ticks）exit0 control `604480259291915148`/mod `16005514454769686857`，alphaContained=10/recovered=1965/survivorHandles=10/advPut=10/advUpdate=1975/animUpdate=1088/animLate=1088/animRemove=0/**bullet 全0** → strict 默认失败仅在无 Bullet。
- attempt3 自定义 multi-mission + `-NoBases -UnitCount 0` 地图：**control 无 pack 即 panic exit101**（`entity_store.rs:1369 read of objects of a presentation copy`；栈 `EntityStore::check_attached←slot_entry/slot/get←app::presentation::lighting::phobos_deploying_anim_unit (lighting.rs:758)←overlays::build_display_effect_instances_with_stats (overlays.rs:713)←render::build_instances::build_world_instances (build_instances.rs:625)←App::render_frame`）→ 排除，不能作为 Bullet 证据。这是 authored 场景（首帧 owned display anim）暴露的 **stock presentation defect**：Phobos tint helper 在 presentation 阶段读了 live store 而非 presentation records；与 Bullet/pack 无关，未改 engine；`client-objext-advanced-e2e.ps1` 新增 opt-in `-NoBases`/`-UnitCount N`（defaults 不变；仅被 crashed attempt3 使用，不宣称该地图可用）保留供后续调查。
- **无战斗根因**：默认随机 1500-tick 控制日志显示只有 1 neutral CAPOWR/2 MCV，AI 至 f=901 仍经济/Gather、army=2×E2 scouts、enemy seen 0 → 无弹丸发射；attempt1 AI 把 Computer MTNK 派去 scout 远离；attempt2 human Guard MTNK 仅在 tick1..42 被 AI visit/tick，tick42 后不再被 visit，早于 PASSIVE_SCAN 45-frame 延迟，永远未 acquire/fire。均为真机场景/引擎调度边界，非 BulletTrailExt/包缺陷。
- **最终：真实客户端 Bullet 仍未观测，advanced E2E 维持 PARTIAL（Techno+Anim+containment 已证）；Bullet 逻辑仅由 R63 real-engine 与 R64 39a/39b 双后端证明；不得宣称真实客户端 Anim+Bullet 全通过。** Evidence `artifacts/bullet-e2e-r65/**`；doc `bullet-e2e-r65-2026-12-21.md`。无版本/产品修改。

## 5. 状态与提交

- Round65 是 R64 封板后的可选加深；未改 Oreo/src/C#/exe D；root 新增/修改 scripts/docs + ignored artifacts，可由 root docs/scripts-only commit。D21 仍 OPEN、D6 仍 PARTIAL（strict 真机证据升级）、save/load PARTIAL、D4 baseline 仍以 R64 natural 6554/11/605=7170 为准（Round65 未改 Rust/未重跑核心测试）。真实客户端并发锁教训：多 agent 同时验收必须由 lead 指定 exclusive window；尝试碰撞日志全部保留并排除证据。

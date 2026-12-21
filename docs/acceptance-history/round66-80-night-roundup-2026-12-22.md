# Round 66–80 夜间自主加固总览（2026-12-21 22:13 → 2026-12-22 04:00）

用户离线睡眠、授权自主继续；本文件为 04:00 时点给用户的 consolidated handoff（后续 04:00–08:00 如需更新见文末/终版报告）。所有 round docs 位于 `docs/acceptance-history/`，证据在 `artifacts/`，权威状态文件 `artifacts/round64-state.md`。

## 0. 当前最终产物与干净状态
- **Debug 最终候选 exe G**：`Oreo\target\debug\vera20k.exe` — 142,935,552 B，mtime `2026-12-22T01:43:57.2046110+08:00`，SHA-256 `09d11c8d76189f1c4a0f3c9c957083a4f7627601605a6c05f8c6998ea6ea2f13`。
- **Refreshed Release R72**：`Oreo\target\release\vera20k.exe` — 132,890,624 B，mtime `2026-12-22T02:15:20.8609470+08:00`，SHA-256 `413f9860b426dc46fe2c17a9e79bb3efc231f3a6d4981b1ec21962bf3de09402`（由冻结 HEAD a388493/Oreo d5ecb42 构建，exit0 wall487s；旧 R65 release 归档 `artifacts/round72/release-r65-before-r72.exe`）。
- **Oreo HEAD** `d5ecb42` clean；**Root** 最新 docs/scripts commit 随最终交付（04:00 时点 `8af4da2`，后续见 git log）。`specs/oreo-csharp-stage-review-2026-12-19.md` 用户 23:03 更新 §21/§22 已原样提交 `0580b37`。
- **最新 Structured packs**：NativeAOT `bb14268b93dff74f76c27ceb3fc6d87faa107dfd8a07fbbc61833b08ac1d5030`（1,433,600B @03:28:54，R77 opt-in trace）；CoreCLR `a1e1bf3cec5c757f811d4fcff2a8f25b6ea251b358e24ef9ea357fd345adeb49`（21,504B @03:43:25，R79 rebuilt from R77 source/R80 used）。旧 R76 native Structured `944bed2c…` 为历史并保留 R76 证据。
- 其它最终 canonical R71 native/CoreCLR/bridge hashes 在 R77/R79/R80 QA/实测核对未变（UiOverlay `c76466c1…`/CoreCLR `f60f02bb…`、Advanced `9bcffaf5…`/CoreCLR `0c7ce868…`、TypedIni `9745c932…`、TypedIniClientProbe `c3b06113…`、ClientProbe `d19c471c…`/CoreCLR `cc69c053…`、Round47 `f7a0c103…`、ObjectExt `70b5b86c…`、Pack.All `ed8001bc…`；bridge `885f740a…`）。
- 副作用、非 canonical strict：共享 `Oreo.Extensions.Sdk.dll`/Generators Release bin 被后续 publish/build 重建为非确定 hash（R79 后 `74470b8e…`/`493563a0…`；源未改，各 pack publish 内副本未变）；CoreCLR Structured bin `a1e1bf3c…` 属 R77/R79 源，**不在 R71 strict-validation 集**（R80 用 legacy non-strict manifest，仅 bridge+pack 哈希）。

## 1. 各 Round 交付与真机证据
| Round | 交付/验证 | 关键证据与边界 |
|---|---|---|
| R66 | 修复 stock presentation-copy panic（lighting deploy tint + overlays cloak 改读 PresentationFrame）；D6 entry normal teardown | exe E 起；E 上 pixel/OS/D6 8-8/typed/ext/probe/save 分类；authored map 不再 panic；Bullet 当时仍0（R69 才观测） |
| R67 | **联机 live checksum 纳入 native ext state**（Oreo `d04de77`，仅 `sim/multiplayer_checksum.rs`）：`Some(bytes)` SHA256(domain+bytes) 8 LE words；`None` stock exact | 新增 3 单测；checksum module 10/10；自然 `r67-final-green` 34/34，合并 **6557/11/605=7173**；fastloop fresh；F 真机全套；QA r67 ACCEPT；线上 WOL 未测（后续R69直连LAN、R75release） |
| R68 | D6 early teardown 设计；dual muted LAN fold active/symmetric；真实 OS 显式攻击输入探索 | stock vs FrameOnly 191/191 checksum diff；R68 Bullet attempts1-5 仍0/PARTIAL（历史），后由R69闭合；新 `client-bullet-explicit-e2e.ps1` |
| R69 | **positive native-state-only LAN mismatch detection**（test-only FrameOnlyDiverge）；**真实客户端 ObjectExtAdvanced directed ForceFire Bullet PASS** | divergent host0/guest1 双端真实 frame260 mismatch（ea5b3b25/7da5c674），controls equal；Bullet 9 handles/108 lines（update45 late45 detonate9 remove9）action1 Attack entity3；matched baseline Move/Bullet0；QA r69 ACCEPT |
| R70 | Escape clean dismiss positive LAN modal；UI edge states 12/12（F） | Escape → 自然 exits13/13 disconnected/frames260/main-menu shell clean unload/shutdown，killedByHarness=[]；disabled hoverable click/focus skip、hidden 0 lines、non-left no ext but stock empty Select replay nuance、dblclick message-level、keyboard skip、1280x720/1920x1080/1440x900、Zoom200 config-boundary；D1/D12 PARTIAL；QA r70 ACCEPT |
| R71 | **D6 early Err/panic teardown**（Oreo `d5ecb42`，仅 `entry.rs` +124/−19）；**exe G** | entry 单测 4/4；G 自然 `r71-final-green` 34/34，合并 **6557/11/605=7173**，diff0；fastloop fresh 19/19+42/42；D6 strict 8/8 G；G pixel/OS/TypedINI/ext3/ClientProbe2/directed Bullet108/save full9-9；QA r71 ACCEPT；early 真机故障注入缺、D6仍PARTIAL |
| R72 | **release R72 刷新构建 + 6 suite release 验证** | TypedINI/pixel61/OS6-6/D6 8-8/directed Bullet108/save full9-9 全 PASS；QA r72 ACCEPT；release 仅6套件（后R75扩充） |
| R73 | G 上 legacy×144 + UI trace 双后端 + UI edge 12/12 补测 | legacy old pack923b4e82：control10455157698139575519/legacy4759329946972034892 replay一致，verify6/6；UI trace hash1245166694513018886；UI edge G 12/12；QA r73 ACCEPT（lead-run UI-edge addendum注明未单独QA） |
| R74 | checksum active-state 整进程开销指示性基准（QA M1） | 36/36 valid twin LAN：debug G small +0.85ms/large +19.96ms（+64µs/frame，小于spread）；release −26.3/−26.0ms噪声内（非加速）；whole-process非isolated SHA；QA r74 ACCEPT |
| R75 | **release R72 扩展覆盖** | ext3/ClientProbe2/legacy×144+verify6/UI trace2/UI edge12/**muted LAN diverge+Escape+stock control** 全 PASS；QA r75 ACCEPT；release仍缺 Structured/Pack.All/full fastloop/WOL/硬件/新benchmark（Structured后续R76/R80补） |
| R76 | **ObjectExtStructured 真实客户端 E2E**（G+release，auto-discovery/control/deterministic outcome/replay） | 新 script `client-objext-structured-e2e.ps1`；control10455157698139575519/mod5198962761967784482；mod1/mod2 replay byte-identical `ccbd0eb4…`；verify6/6；当时无per-field trace；QA r76 ACCEPT |
| R77 | **opt-in `OREO_OBJEXT_STRUCTURED_TRACE=1`** + native pack重发布 `bb14268b…` | G+release trace env=1 control0/mod378 STRUCT（4put+374update；handles contiguous）；default zero且hashes/replays unchanged；trace 5,813,085B sha `eb496f68…`；34 field fragments；QA r77 ACCEPT；早期harness失败日志未单独保留并已披露；sample diagnostic非独立byte oracle |
| R78 | D21 RFC §8 addendum（docs-only） | 同步R67–R77证据；**明确D21 OPEN/T1–T8未执行/Path B需评审/无HostApi/schema/opcode改动** |
| R79 | R77 源改动后既有 generated-runtime harness 双后端回归 | CoreCLR 352/352 + NativeAOT 352/352 PASS；native canonical `bb14268b…` 未变；CoreCLR Structured bin重建 `a1e1bf3c…`、共享 SDK/Generators bin变化记录；lead-run未另QA |
| R80 | **CoreCLR ObjectExtStructured 真实客户端 + trace**，NativeAOT回归 | `-Backend NativeAOT|CoreCLR`；24/24 runs exit0（CoreCLR12+NativeAOT12）；CoreCLR trace0/378/378、default0，与NativeAOT同 hashes/replays；8 trace files同 `eb496f68…`；QA r80 ACCEPT；legacy manifest仅bridge+pack非D6 strict；无save/Anim/Bullet/LAN/UI |

## 2. QA / 证据边界
- 独立 QA 签字（read-only，报告在 `artifacts/qa-*/REPORT.md`）：R69、R70、R71、R72、R73（legacy+trace；G UI-edge追加为 lead-run 标注）、R74、R75、R76、R77、R80 均 **ACCEPT/SIGNOFF**；R64 QA signoff 历史保留。R78 docs sync、R79 harness lead-run、R73 UI-edge追加未单独QA但明确标注。
- R67/R68/R69 等相关 evidence 保存完整；旧轮次证据未覆盖；实验性首次失败/ps harness问题凡保留的均注明排除原因；R77 早期 harness失败未保留日志已披露。
- 用户 review 原文件未改写；`0580b37` 为23:03用户更新快照；后续 canonical NIGHTLY/README 顶部为最新口径。

## 3. 仍未关闭 / 需评审或部署（诚实边界）
1. **D21 OPEN**：UI/C# gameplay command 复制未实现；Path B/A/E 需评审；T1–T8未执行。R67 checksum fold/R69 LAN mismatch detection/R69 real Bullet 是相关状态检测与扩展Hook反应，不是命令复制；真实 Bullet 为 directed authored-map ForceFire probe，不泛化默认随机 AI。
2. **D6 PARTIAL**：strict 仍 opt-in；status/preflight API 未实现；strict 默认迁移未做；base runtime/hostfxr/shared framework 不在 closure；hot reload/unload语义未做；R71 early Err/panic teardown 仅合成单测（真实 winit故障未注入），normal path G D6 8/8真机保持。R80 CoreCLR Structured 为 legacy manifest，非 strict closure。
3. **Save/load PARTIAL/non-bit-exact**：分类不变量 PASS（G/release/F）；F1–F4仍分歧（stock normalization 唤醒全部对象等）；G F5 TypedINI tick180 leaveEdgeDiff record为采样竞争，release none；F6仅同seed/map/pack。未做bit-exact恢复承诺。
4. **WOL relay-sequenced DESYNC/observer/watchers/reconnect 未测**；direct-loopback LAN positive mismatch+Escape clean dismiss已证，回 main-menu shell exit13/disconnected非 LAN lobby/quit0；WOL relay executable未部署。
5. **D19 Hook2/3 OPEN**（仅design/gap report；generator/SDK回调保留，无engine dispatch/lifecycle/schema hooks）；**D1/D12 PARTIAL**（disabled视觉无像素；无可见窗口/manual、硬件双击、DPI/per-monitor、letterbox、fullscreen、true zoomed UI、release完整UI矩阵等）；**app:: 68既有/环境失败**（52 frozen-save fixture等，未waive）；**D4 11 WAIVED 不可新增**（R67 +3 tests 后合并 6557/11/605=7173）；**R65 release old perf 证据历史**；R74 仅指示性整进程。
6. **New pack/source deltas**：R77 native Structured source/pack `bb14268b…`；R79 CoreCLR Structured bin `a1e1bf3c…` 与 shared SDK/Generators bin changed（非 bit-deterministic）；其它 canonical pack hashes 未变；R77/R79 之后未重跑 build-and-test/test-engine/fastloop（既有 R71 全量/构建回归证据基于 R71 canonical；R77/R80 单独真机/harness验证）。若后续正式构建/发布，需按最新 pack 重新 pin/e2e。
7. **Release R72 coverage**：R72主6项+R75扩展（ext3/ClientProbe2/legacy/UI trace2/UI edge12/LAN）+R76/R77/R80 Structured Native/CoreCLR。仍未在 release 跑 Pack.All/full fastloop/WOL/真实硬件/可见窗口/bit-exact save/新控制性能benchmark；release 上的 Structured 使用 R77/R79 新 pack，R72 binary 未改、可正常加载。

## 4. 建议下一步（按优先级，供白天决策）
- **D21**：先评审选择 Path A/E（UI只产生 native 命令，避免新扩展命令面）或 Path B；若B，按 RFC §6/§8 做 Phase1 Rust-only record/whitelist/admission/dispatch+in-process T1/T2/T3/T4 测试，再评估 additive ABI/SDK（不要在未评审时改冻结 HostApi）、再双端/relay/replay/save矩阵。R67 checksum与R69/R70 LAN harness/FrameOnlyDiverge 可复用为后续分歧检测底座。
- **D6**：从 `artifacts/d6-design-r70/REPORT.md` 取 §2/§3/§4：status/preflight snapshot+交互式 warning（hidden automation保持无警告/日志compatible）、生成/staged manifests 显式 strict迁移（保留 legacy兼容）、base runtime信任说明/可选bundled lock；再开 exe H 波并全套 revalidate。不改 omission default 前先迁移 canonical/test manifests。
- **Bullet/玩法**：R69 ForceFire directed probe 已闭环；若要更强可加 exact building pick-anchor/自动AI战斗 fixture或让 default random map 产出真实射击，不降低断言。
- **Save semantics**：决定接受non-bit-exact（保留PARTIAL文档）或投入 engine 持久化 sleep/steady/timers/确定性唤醒合同并重跑分类矩阵；不要用掩码相同伪装。
- **WOL/observer**：部署/构建relay并以 R69/R70 harness 扩展 positive DESYNC/clean lobby return/observer/reconnect；当前仅 direct LAN。
- **Quality/发布**：更新 build-and-test/test-engine/fastloop/release矩阵到R77/R79新pack后做一次全量冻结；修正共享SDK/Generators非确定性/固定输出；app::68 triage/waiver决策；D1/D12 visible/DPI/hardware双击边界；D19 Hook2/3需设计批准。

## 5. 快速索引
- 状态台账：`artifacts/round64-state.md`
- QA：`artifacts/qa-r67,qa-r69,qa-r70,qa-r71,qa-r72,qa-r73,qa-r74,qa-r75,qa-r76,qa-r77,qa-r80/REPORT.md`
- 关键设计：`specs/round64-ui-gameplay-commands-rfc.md` §6/§8；`artifacts/d6-design-r70/REPORT.md`；`artifacts/checksum-r67/REPORT.md`；`artifacts/lan-dual-r68/REPORT.md`
- 主要 round/证据文档：`docs/acceptance-history/{round66-presentation-d6-teardown,round67-multiplayer-checksum-fix,round68-live-checksum-dual-bullet,round69-positive-lan-desync-and-real-bullet,round70-lan-modal-and-ui-edges,round71-d6-early-teardown,round72-refreshed-release,round73-g-final-legacy-ui-trace,checksum-active-cost-r74,round75-release-expanded-validation,objectext-structured-client-r76,objectext-structured-trace-r77,objectext-structured-coreclr-r80,objectext-structured-r79-harness-regression,testflow-r67,testflow-r71,e2e-f-r67,e2e-g-r71,release-e2e-r72,release-extra-r75,release-lan-r75}-*.md`
- 证据根：`artifacts/{round66..round80,testflow-r67,testflow-r71,perf-r74,qa-r*,lan-dual-r68,lan-dual-r69,round75,round77,round79,round80,objext-r64,checksum-r67,d6-design-r70}/**`

**04:00 时点一句话**：R66–R80 已把 R64/R65 交付推进到“stock修复、checksum native-state覆盖、真实双端LAN分歧检测与clean dismiss、真实客户端Bullet108行、UI边界12例、D6 early teardown、fresh release R72、多套件G/release回归、Structured Native/CoreCLR真实客户端含可选逐字段trace”的强原型；但 **D21命令复制、D6完整闭环、bit-exact存档、WOL relay/observer/reconnect、D19、D1/D12完整边界、app::68既有失败仍开放**，不应以本夜成果宣称为完整在线/发布就绪。


## 6. 04:10 后续补充（R81–R82）
- R81 本总览 committed `f773bc3`；R79 harness回归（CoreCLR/NativeAOT各352/352）详见 `objectext-structured-r79-harness-regression-2026-12-22.md`（lead-run）。
- **R82 CoreCLR Structured D6 strict closure**：新 `client-objext-structured-strict-e2e.ps1` 91,325B sha `143fe248…8c202`；debug G + release R72 12/12 PASS exit0 wall202.54s single attempt：strict manifest `497e2381…` 7 hashes → **7/7 verified**（bridge/pack/runtimeconfig/deps/Demo/Sdk.Raw/Sdk）+ `7 artifact(s) strict closure` + backend2 + caps c0f2 + trace378 sha `eb496f68…` + mod hash5198962761967784482 + replay strict exit0/noext exit1；control hash10455157698139575519 zero ext；tamper-demo（4 verified后mismatch G e476da92…/R72 6831dab1…）与tamper-runtimeconfig（2 verified后 mismatch 5fa11acb…/46166657…）fail-open0 loaded normalized==control raw12443261012081617246 planned-skipped；missing-hash/dependency 2 preflight ERROR zero loaded raw==control；全部 exit0/180/clean muted/audio0/panic0，normalized `30f0d405…3603f` equal control。**QA R82 ACCEPT**（`artifacts/qa-r82/REPORT.md`）。关闭 R80 legacy-only strict 边界（R80 legacy证据保留）；**D6 仍 PARTIAL（strict opt-in only，无 status API/default/strict base runtime/hot reload/real early-exit injection）；trace仍非独立byte oracle；PDB/base runtime不在closure；无 Oreo/exe/pack修改；G/release hashes unchanged。** 详见 `objectext-structured-strict-r82-2026-12-22.md`、`artifacts/round82/structured-strict/**`。
- Root commits after f773bc3: `55d4a8d` (R82), this QA/docs update. 现进入收敛/封板阶段：停止高风险新功能，仅收尾 QA/账本/冻结，07:40–08:00 最终报告并 complete。

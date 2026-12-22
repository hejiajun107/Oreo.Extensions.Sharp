# Round 83 夜冲刺计划 — D21-only：C# UI 点击→共享逻辑→联机复制的最小闭环（2026-12-22 18:00 → 2026-12-23 08:00）

依据：用户 2026-12-22 11:33 “评审已更新今天18:00到第二天8:00再冲刺下”；评审快照 `specs/oreo-csharp-stage-review-2026-12-19.md` §23（R67–R82审计）与 §24（停止外围打磨、D21 最小闭环唯一主线），root commit `6c3ff6d`。ADR：`specs/adr-001-d21-ui-gameplay-command-mvp.md`（Path B 窄 MVP，test-only first slice）。

## 1. 纪律（唯一主线）
- **只做 D21**：Gate0 ADR（已完成/提交）→ Gate1 Rust-only 引擎命令核+单测 → Gate2 additive optional ABI/SDK + 新 test-only sample/pack + T1 单端真实客户端 muted → Gate3（stretch）LAN 双端 T2/T3/T4。
- **冻结外围**：不再新增 UI edge、Structured trace 变体、D6 状态 UI、发布包装、文档美化、性能微基准；不把 R67–R82 的 checksum/LAN/Bullet/Structured/UI 证据重复计为 D21 进度。只允许阻塞 D21 的构建/环境 bug 或严重崩溃修复。
- **行为真相**：本地展示（LocalPresentationOnly）≠逻辑/联机闭环；D21 只有在引擎复制命令、T1/T2/T3/T4 有真实日志/hash/QA 后才可以改状态。无命中也如实 report blocker/已完成闸门。
- 仍遵守：真实客户端 hidden `-SPAWN -NOAUDIO`、无 CUA/全局输入、audio fail-closed、Oreo/src 编辑先于最终 exe 重建、11 WAIVED 不可新增、评审原文件不改写、commit/push 每可验证增量、独立 QA。

## 2. 时间盒与检查点（目标，非伪造PASS许可）
| 时间窗口 | 目标 | 验收 |
|---|---|---|
| 白天 prep–18:00 | 只读架构映射/设计 ADR/计划/新状态；不编辑产品源码、不运行真机 | D21 blueprint、插入点、spike 清单；ADR/plan committed |
| 18:00–19:30 | Gate1 spike：选 opcode/record 布局，证明记录能 encode/decode/admission/queue→dispatch（最小单测） | 最小可跑 test；若有硬阻塞立即回退/评审 |
| 19:30–22:00 | Gate1 完整：generic record/schema/whitelist、GrantCredits bounded handler、authority/sequence/late/capacity/dedupe、refusals；单测矩阵 | Gate1 tests PASS（forge/foreign/unknown/schema/amount/overflow/cap/dup/stale/capacity/once/stock）；QA review |
| 22:00–01:00 | Gate2：additive optional versioned API（不改144B HostApi）、SDK typed submit/guard、新 test-only UI credits sample/pack（不改UiOverlayDemo）；T1 单端真实客户端 muted | T1：真实点击→命令→正常tick权威credits/state/hash改变→下一C# FrameEnd读权威值更新UI；replay-verify with pack复现/noext拒；QA |
| 01:00–05:00 | Gate3 stretch：复用 muted twin LAN harness，A真实UI点击、B不点；T2两端同tick/顺序执行一次，credits/state/hash/checksum一致、B从自己权威状态更新；T3 negative/dup/foreign/overcap/expired/pause/replay；T4 local AddMoney bypass pack checksum抓分歧 | T2/T3/T4原始日志/hash/replay/A-B独立状态证据；只有全过且QA ACCEPT才可从OPEN升PARTIAL；未过如实保留OPEN/PARTIAL |
| 05:00–06:00 | 收尾/补测/必要修复；不再开新动作类型/新外围 | 所有Gate1/T1证据完整、失败排除说明 |
| 06:00–07:30 | 冻结：最终exe在所有Oreo/src后重建（如源码改动）、abi check、自然/必要回归、fresh、no audio/无残留、docs/ledger/QA | 最终hash/mtime/证据账本/diff check/clean |
| 07:40–08:00 | wrap：最终只读审计、报告、push、complete | 最终中文报告 + 未完成边界；D21状态真实 |

## 3. 首动作/白名单（ADR-001）
- 唯一动作：**bounded GrantCredits**（test namespace `demo.d21.ui-credits`）；参数仅 bounded unsigned amount（拟定 u16 1..=25），target=issuer house 引擎解析，**C#不能指定house/entity/指针/opcode/任意大额**；每house每match累计上限拟定250，超限拒绝不wrap。
- 引擎确定性 DoList dispatch 内施加权威 credits（以及必要的扩展/版本/回执状态），进入 R67 checksum；不做本地乐观 world write。首切片引擎内置 handler，后续再扩 mod自定义 handler。
- Gate2 ABI：additive optional versioned export/table（拟定 `OreoUiCommandApi`/optional export），**不改 frozen OreoHostApi 144B**；新 test-only SDK typed `SubmitGameplayCommand`/guard，新 test-only sample+pack；旧包/UiOverlayDemo/canonical packs 不变。
- 详细文件/插入点/风险以 prep agent `artifacts/d21-arch-r83/REPORT.md` 为准，18:00先读。

## 4. 已冻结的被依赖基础（不重做、不混为D21进度）
- R67 checksum fold（Oreo d04de77）；R69/R70/R75 muted twin LAN mismatch+Escape；R69/R71/R75 directed ForceFire Bullet；R74 perf指示；R76–R82 Structured/real-client/trace/strict；R71 D6 early teardown；G `09d11c8d…f2f13` / release R72 `413f9860…9402`。
- 最新既有验证：R71 natural test-engine 34/34、合并6557/11/605=7173；G fastloop fresh 19/19+42/42；QA r69–r82 signoffs。R77/R79后新pack未重跑全量 build-and-test/test-engine/fastloop（如D21最终重建/改源需按实际安排最终门禁，不套用旧全量）。
- 外围遗留（D6 PARTIAL/save PARTIAL/WOL/D19/D1-D12/app68/D4）不阻塞D21首切片，单独记录，不在本轮抢跑。

## 5. 运行方式
- 心跳计划（北京时间）：18:00 start、20:00、22:00、00:00、02:00、04:00、06:00、07:40 wrap；每次读 `artifacts/round83-state.md` 与本计划/ADR/review §24，查 git/process/agent/goal，update_state，继续当前闸门，commit/push，记录证据；07:40–08:00 最终报告。
- Goal：旧夜跑 goal 已在 07:41 封板完成；本轮在可选 direct turn 尝试重建/更新 goal（scheduled turn 工具可能拒绝 goal 操作，届时以心跳+状态文件+agent teams 驱动，不因此停摆）。
- 失败管理：任何硬阻塞（opcode/codec/replay兼容/ABI/transport）15–30分钟内记录并决定绕行/缩小/回退A-E，不反复空转。评审要求下次评审至少看到 ADR + Gate1可复跑测试 + 最好 T1/T2；未达成就直说 D21未开工/停在哪一闸。

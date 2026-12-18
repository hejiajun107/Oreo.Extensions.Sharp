# Oreo C# 扩展层 — 阶段复核（2026-12-18，Round 40）

> 依据当前工作区文件与已有产物审阅；未重新独立运行全量测试。
> 最新全量 `artifacts/engine-full-test.log`：**6484 passed / 11 known baseline failed / 605 ignored（7100 total）**。
> 当前没有正在运行的构建/测试进程；两个仓库工作树均为 clean：
> - `I:\vera`：`main`，HEAD `567a759`（2026-12-18 11:29）
> - `I:\vera\Oreo`：`feature-charptext`，HEAD `637aefc`

## 1. 总体结论

**方向继续正确，脚本垂直切片和引擎级类型绑定已经取得实质进展；当前已从“原型可行性”进入“以真实环境验证为下一个瓶颈”的阶段。**

Round 17–38 做了实质实现/验证，Round 39–40 主要是基准口径与文档修正。当前不是代码方向问题，而是**产品决策（D20）、命名决策（D17）和完整运行环境/资产（D19、D3/D4）**限制继续推进。

## 2. 本轮确认落地

- **脚本状态恢复闭环**：`ReadState` stale attached reconcile、`BindScript` 工厂恢复、pending 状态、类型绑定实例持久化、`GameSnapshot::save/load_validated` 重放测试；覆盖 Counter/TypeBound/Faulty/SuperWeapon/Projectile、Convert/Owner/Remove 生命周期。
- **引擎级类型过滤**：`[OreoTypeBinding]` 生成声明与 `AcceptsSubjectType`/`FilterComponents`；引擎为 Hook 6/7、8/9、10/11 在 `OreoHookCall.Reserved0` 写入 subject 类型名哈希；运行时级可选导出 `oreo_ext_accepts_subject`，NativeAOT 与 CoreCLR bridge（含多 pack 聚合、旧 pack fallback）均支持。
- **SuperWeapon generation + 快照迁移**：`SuperWeaponInstance.generation`、Hook 13 payload 增加 generation、脚本句柄含 `(generation<<48)|...`；snapshot layout 从 `0x990D_9F3C` 迁到 `0xA070_B1DF`，旧布局迁移与 generation 相关测试落地。
- **验证**：`test-engine.ps1 -Full` 记录 6484/11/605；Pack.All 26、Scripts 9、runtime-skip 1、type-binding 1 等通过；`build-and-test.ps1` 8 个 NativeAOT packs + CoreCLR/bridge/probes 全绿；self-contained CoreCLR 打包通过。
- **基准口径修正**：`bench-gating` 改为 release test profile，CoreCLR bridge 改为 release 构建并重跑 `bench-backends`；README/NIGHTLY 增加微基准适用范围说明。
- **工程基线**：`I:\vera` 与 `Oreo` 均已有 git 提交且工作树干净，并行 worktree/agent 加速的前置条件明显改善。

## 3. 仍建议关注的问题

1. **D20 仍是产品决策，不是工程可自行决定的事。**  
   当前实现是 v0 staged write semantics：回调内世界只读、写入入队、安全点 drain；同回调 Get 的部分投影是近似（Damage 算术近似、SetMission raw、Modify/CreateObject provisional token 等）。需要用户确认是否接受；若接受则只需按具体切片精确化，若不接受则要另立精确读回设计，可能影响 API/引擎实现。

2. **合成快照测试的边界必须继续外显。**  
   Round 14–30 的垂直切片证明扩展状态字节/credits 恢复与重放一致，但测试场景是合成 arena，需要测试侧重同步 logic membership；**全量模拟 state_hash 并未复现**，且 `set_generation_for_test` 等是夹具入口。这些不等于真实零售对局/存档回归（D3/D4 仍 ENV）。后续报告/验收不应把垂直切片外推为真实对局通过。

3. **D19 仍被资产阻塞，Hook 2/3 尚未恢复。**  
   已从上游补齐 i18n、Unifont、36 个 wgsl 和 6 个跨分支资产，但 client `cargo check` 仍有 48 条 missing-asset（fxaa/smaa/reshade/live-buildings.png/animation_spill.wgsl 等，不在已查上游公开分支）；Hook 2/3 仍无 schema/callsite。不要再让 agent 无限搜索资产，除非用户能提供完整 fork/资产。

4. **D18 剩余主要是环境与混合 pack 语义。**  
   游戏脚本/类型绑定/恢复切片在原型范围内已闭环；剩余“混合 pack 中未做类型绑定组件需全接受”的设计语义与真实零售恢复验证。前者应作为明确契约而非 bug；后者归入 D3/D4。

5. **命名债增加（D17）。**  
   Round 17 以后又新增 `[OreoTypeBinding]`、`AcceptsSubjectType`、`OreoExtAcceptsSubject` 等 `Oreo*` 公共/生成标识；用户此前要求公共名称不要叫 OreoExtension 等、项目另取名，命名未定前应冻结新增公共 API，否则后续迁移面继续扩大。

6. **小文档问题：脚本基准比例过期。**  
   `README.md`/`NIGHTLY-ACCEPTANCE.md` 仍写“tick 时间约 2.73×、保存耗时约 2.02×”，但表中最新值为 61.2→136.5 µs（约 2.23×）、14.33→33.29 µs（约 2.32×），状态 1059→2339 B（约 2.21×）。数值表是当前值，比例文字需同步或删除，避免审计歧义。

7. **其他长期项保持原状态**：D1/D12 UI 真实接入未开始（设计在 `specs/ui-integration.md`）；D6 app 自动拉起/回退未完整验证；D7 Hook 精确时序、D8 Launch payload 仍 PARTIAL；D10 CoreCLR 仅 Windows x64；D11 多 pack 同 Hook last-pack-wins；D16 preview helper 保留；D18/D19/D20 未 CLOSED。

## 4. 需要用户确认

1. **D20**：是否接受 v0 staged write semantics（回调内只读、写入延迟、Get 近似）？接受 / 不接受（需精确读回）二选一。
2. **D17**：是否现在定项目名并启动公共命名迁移，还是继续沿用 `Oreo*` 占位并冻结新增公共 API？另一个项目名最好避开 Oreo/VERA/DP/Phobos。
3. **运行环境/资产**：能否提供完整 Oreo fork/资产（尤其 client 缺失资产与零售资产），以解锁 D19、D3/D4？若不能，明确接受这些为长期 ENV，不继续投入 agent 搜索资产。
4. **UI 优先级与启动条件**：D1 是否现在启动 Phase A（headless bridge）/ Phase B（真实渲染/输入）？是否必须在完整 client 环境和命名确定后做？
5. **平台范围**：CoreCLR bridge 是否只要求 Windows x64；Linux/macOS 是否进入当前目标？影响 D10 是否能并行分工。
6. **可选**：是否确认混合 pack（含未绑定类型组件）的语义为“未绑定组件接受全部类型，组件内过滤”，以及是否接受当前性能微基准仅作相对参考、不设硬门禁。

### 2026-12-18 用户决策更新

- **D17 CLOSED**：用户确认项目名即 **Oreo**。`OreoExtension`、`OreoTypeBinding`、`OreoScript`、`ScriptManager`、`OreoExtAcceptsSubject` 等现有 `Oreo*` 命名作为正式公共 API/生成标识保留，不做整体迁移；此前“另取名/待迁移”的命名限制撤销，也不再以命名未定冻结公共 API。
- 因此下文“需要用户确认”和“何时可以提速”中涉及的 D17/命名条件取消；当前仍需优先确认的是 **D20** 产品语义，以及是否/何时提供完整环境资产（D19、D3/D4）。
- 加速门槛相应更新：D20 确认 + git 基线（已具备）即可并行拆分引擎/SDK/UI 非冲突工作；完整资产决定真实验证和 UI 接入何时能并行推进。

## 5. 何时可以提速

- **现在即可提速的工作**：只读评审、边界回归测试、文档/基准口径审计、独立模块测试；这些不需要共享 schema，适合加一个 reviewer/tester agent。
- **完成 D17 命名与 D20 产品确认后**：公共 API/schema 冻结，可以安全拆分引擎侧、SDK/生成器侧、UI Phase A 三条工作流；前提是继续用独立 worktree/分支并由单一集成者跑全量验证。
- **拿到完整资产/环境后**：D19 Hook 2/3、D3/D4 真实零售对局与存档、真实 UI 接入可交给独立验证/环境 agent；在此之前继续增加实现 agent 只会增加合成测试负担，无法突破真实验证瓶颈。
- **建议规模**：1 个 lead/integrator + 1 个 reviewer/tester + 最多 2 个实现 worker（引擎/SDK 或 UI 另行），不要超过 3 个并发改核心实现；预计外围验证/隔离任务可获约 2–3× 加速，共享核心（schema/ext_native/generator/快照）仍应串行，约 1.2–1.5×。
- **当前阻塞判断**：Round 39–40 主要是基准与文档，核心语义线已因 D20/D17/完整环境而接近“等决策/等资产”的状态；这三项不清，团队扩展不会带来同等收益。

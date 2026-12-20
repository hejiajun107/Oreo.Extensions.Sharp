# Oreo Hook → Engine Callsite Mapping (M0 research snapshot)

- Snapshot date: 2026-12-16
- Oreo source examined: `I:\vera\Oreo` (snapshot of `ppap11404/Oreo` main at commit `6be0668`)
- DP source examined: `F:\work\DP-Extension\DPExtension-Dionysus`
- Status: research mapping; **待验证** entries need an engine test/IDA check before they become frozen ABI contract.

Line references point at the local Oreo snapshot and are approximate if the snapshot changes.

## 1. Master frame order (Oreo)

`src/sim/world/master_frame.rs`:

```text
FrameStep::LOGIC_STEPS (line 140):
SessionCommands → AdmitCommands → Triggers → Shroud → Lighting
→ IceGrowth → OreGrowth → IceSolidify → BombList → Kamikaze → TeamScript
→ DiskLasers → LightningStorm → Radiation → LogicVector → Wakes → Vision
→ TerrainNavigation → LocalAnims → IonBlasts → CrateRegen → Factories
```

Tail (`Simulation::run_late_region`, line 1017):

```text
Houses → FrameCommit → PendingDelete
```

Key details:

- `FrameStep::Triggers` (line 475) contains Ares `LogicClass_Update_1000` then the trigger poll.
- `FrameStep::LogicVector` (line 674) calls `advance_live_object_pass`.
- `FrameStep::LocalAnims` (line 799) visits local-list anims (`visit_anim`, line 855) after LogicVector.
- `FrameStep::Factories` calls `production::step_factories` (around line 993) before the tail.
- `house_rung` (`src/sim/world/house_defeat.rs:330`) iterates `houses.order()` in the tail.

## 2. Damage pipeline

References:

- `src/sim/combat/world_receiver.rs` (receiver entry sequence; shield and incoming decision around lines 1490–1710).
- `src/sim/combat/damage_incoming.rs:33` (`damage_incoming_ask`).
- `src/sim/combat/object_health.rs` (`commit`, `decide_damage` around 205).
- `src/sim/combat/receiver_health.rs:145` (`decide_damage`).
- `src/sim/combat/receiver_death.rs:15` (`handle_death`).

Order in Oreo:

1. `EntityDamageEvent` and `caller_damage` initial value.
2. `foot_receive_damage_parasite_prefix` (FootClass::ReceiveDamage parasite prefix).
3. Phobos shield `pre_receive_damage` (when enabled).
4. **Wasm `DamageIncoming`** (`damage_incoming_ask`), after shield, before Unkillable/armor dividers/minimum.
5. `resolve_receive_damage_with_input` (armor/Verses/falloff/minimum 1, warhead gates).
6. `object_health::commit` → `receiver_health::decide_damage`: **Wasm `TakeDamage`** decision after cull, before positive sign dispatch/Strength write; only positive damage.
7. Strength write; delivered `TakeDamage`; `FatalDamage` when health is 0.

Mapping decisions:

| C# Hook | Where to add in Oreo | DP source | Notes |
|---|---|---|---|
| `TechnoReceiveDamage` (DP-compatible `OnReceiveDamage`) | After Foot parasite prefix, **before** Phobos shield block | `TechnoClass::ReceiveDamage @ 0x701900` entry; `ComponentHooks/TechnoComponent.cs:93`; DP signature has `int* pDamage`, distance, warhead, attacker, ignoreDefenses, preventPassengerEscape, attackingHouse | Result is **raw incoming damage** passed into shield/armor/minimum. Must update both `caller_damage` and the downstream `receiver_event.damage`; result 0 suppresses later damage and low-damage minimum (verify `skip_low_damage_check` handling). |
| `DamageIncoming` (wasm-compatible, optional) | Existing point after shield, before Unkillable/armor/min1 | Wasm RFC preview | Keep exact wasm semantics; not the primary DP `OnReceiveDamage` mapping because its point is after shield and it filters ignoreDefenses/zero/immunity. |
| `TakeDamage` | Existing `receiver_health::decide_damage` | Wasm v1; no DP equivalent at this exact point | Final settled positive damage; not a replacement for `TechnoReceiveDamage`. |
| `FatalDamage` | `receiver_death` / `death_plan` decision point | Wasm preview/later variant | Death plan modification; optional. |

Important: DP's `OnReceiveDamage` is at original function entry, **before** the Phobos shield hook at `0x701900+0x6`; so if the C# layer wants exact DP ordering it must not reuse the later wasm `DamageIncoming` point.

## 3. Fire pipeline

References:

- `src/sim/combat/fire_plan.rs:92` (`fire_plan_ask`); `src/sim/combat/world_fire.rs` (FireAt/launch path; `fire_plan_ask` call around 2938; delivered `Fire` raise around 3612).
- DP: `ComponentHooks/TechnoComponent.cs:120` hooks `TechnoClass::FireAt @ 0x6FDD50` entry; `ITechnoScriptable.OnFire(target, weaponIndex)`.

Mapping:

- **DP `OnFire` = pre-fire notification/actions** at `TechnoClass::FireAt` entry. In Oreo add `TechnoFireAt` at the FireAt path entry, before launch math/fire plan. It has no decision result; actions performed by components run at the same pre-fire point as DP.
- **Wasm `Fire` delivered** = after firing completes; **Wasm `Fire` decision** = after launch math has a solution and bullet payload is built, before bullet creation (`fire_plan_ask`). These are separate semantics; do not map DP OnFire to wasm delivered Fire.
- Add `FireAllowed` (veto) and `Fire` shot-plan decision later only when features need them.

## 4. Object Update / LateUpdate mapping

| C# Hook | DP address (function meaning) | Oreo callsite | Exact placement / notes |
|---|---|---|---|
| `LogicUpdate` (Hook 20) | `0x55AFB3` (LogicClass::Update head, before trigger poll) | `Simulation::run_logic_suffix` entry, **only when `first_step == 0`** (`Oreo/src/sim/world/master_frame.rs`), before the `LOGIC_STEPS` loop | **Actual callsite is before `SessionCommands`, not at `FrameStep::Triggers`.** It runs once at the start of a frame's first attempt and cannot observe this tick's `SessionCommands`/`AdmitCommands` or any later step (nor the Ares `LogicClass_Update_1000`/trigger poll, which run later inside the `Triggers` step). A trigger-movie resume re-enters `run_logic_suffix` with `first_step > 0` and skips it. `frame` is the committed-tick ordinal `session.tick() + 1` (see frame convention below); note that `session.tick()` itself is still the pre-commit N at this point. |
| `LogicLateUpdate` (Hook 21) | `0x55B719` (LogicClass::Update tail) | `run_logic_suffix` immediately after the `FrameStep::Factories` iteration body, before the loop advances to the remaining steps and before the tail `Houses` | Runs once when the Factories step is reached in this pass (on a trigger-movie resume that starts at or before Factories it runs when Factories completes; if Factories was already passed before suspension it is not repeated). Not frame end: tail `Houses`, `FrameCommit` and `PendingDelete` follow. `frame` is the same committed-tick ordinal `session.tick() + 1` as Hook 20/1. |
| `ScenarioStart` / `ScenarioEnd/Clear` | `General.Scenario_Start1` / `Scenario_ClearClasses` | scenario init/clear boundaries | **Deferred (D19)**: removed from schema `hooks[]`/ext_probe synthetic dispatch; no engine callsite; SDK constants/generator branches reserved until client app boundary is available. Read/call order must respect load/no-ScenarioStart rule (spec 5.7). |
| `TechnoUpdate` | `0x6F9E50` = TechnoClass::AI entry | `run_live_object_turn` (`object_turn.rs:3225`) → `object_ai_visit_one_with_effects` (`techno_ai.rs:915`) entry | Per Techno slot in `LogicVector`; before native AI and before Foot movement/fire. |
| `TechnoLateUpdate` | `0x6FAFFD`, `0x6FAF7A` = TechnoClass::AI return paths | Exit of `object_ai_visit_one_with_effects` / TechnoAI, before return to Foot movement/fire in `run_live_object_turn` | **Not** end of object turn or frame; cover all normal exit paths. |
| `AnimUpdate` | `0x423AC0` = AnimClass::AI entry | `Simulation::visit_anim` (`anim_class/ai.rs:109`) entry | Called from LogicVector anim slot and `FrameStep::LocalAnims`; both phases need hook calls. |
| `AnimLateUpdate` | `0x42429E`, `0x42437E`, `0x4243A6`, `0x424567`, `0x4246DC`, `0x424B42`, `0x4247EB`, `0x42492A`, `0x424B29`, `0x424B1B` = AnimClass::AI return paths | Corresponding normal exits of `visit_anim` | Need all exit paths matching DP; **do not** only call at frame/LogicVector end. Verify each path. |
| `BulletUpdate` | `0x4666F7` = BulletClass::AI entry | Serial projectile visit in `run_live_object_turn`/projectile path | **Must not call in `parallel_bullets` parallel pure-flight**; projectiles with C# bullet hooks must be excluded/deferred to serial LogicVector order (`object_turn.rs` around 2827). |
| `BulletLateUpdate` | `0x466781`, `0x467FEE` = BulletClass::AI return paths | Exit of serial projectile visit | Same serialization rule. |
| `BulletDetonate` | `0x4690B0` = BulletClass::DetonateAtCoord | Oreo projectile detonation commit path (`projectile_delivery`/receiver detonation) | Notification; no parallel callbacks. |
| `TechnoPut` (Hook 14) | `0x6F6CA0` = TechnoClass::Unlimbo | `try_reveal_entity_with_context` after a successful `RevealOutcome::Revealed` (`Oreo/src/sim/world/lifecycle/reveal.rs`), before Hook 4 | Notification; 1C writes queued by its callbacks drain at its own safe point before `techno_put` returns. If an `OnTechnoPut` callback queues `Remove(subject)`, that drain runs UnInit (Hooks 15/5) before this call returns; Hook 4 `ObjectCreated` is then suppressed for the removed subject (below). |
| `TechnoFireAt` (Hook 18) | `OnFire` seed; DP uses `TechnoClass::FireAt @ 0x6FDD50` entry | `emit_admitted_fire` entry (`Oreo/src/sim/combat/world_fire.rs`), after caller admission/fire-plan/range, before launch math and before wasm delivered `Fire` | Called once for every admitted shot handed to emission. Shots refused before emission (admission/GetFireError/fire-plan/range) never notify; some post-entry gates (e.g. an entity target in limbo or combat tunnel) may still refuse the shot *after* this entry notification. Payload: `subject` = firer stable ID; `target` = target entity ID for `TargetKind::Entity`, or `0` for a cell target and for no target (cell coordinates are **not** encoded in this ABI's `u64`); `weapon_index` = `SelectedWeapon::module_slot()` = native weapon-array/selected index (not limited to 0/1; occupant/garrison/multi-slot shots keep their index), with Battle Bunker air shots normalized to `1`. No result; 1C writes queued by callbacks drain at this hook's safe point before launch math continues. |
| `ObjectCreated` (Hook 4) | reveal/put event (prototype granularity) | `try_reveal_entity_with_context` after `TechnoPut` (Hook 14) and its drain, only when the reveal outcome is `Revealed` (`Oreo/src/sim/world/lifecycle/reveal.rs`) | Fires at reveal/put, not for every object construction (and not for anims/waves/other non-entity kinds). Payload is read after `TechnoPut`: `subject` = stable ID; `category` = `EntityCategory as u32`; `owner` = owner house's `houses.order()` index encoded by `house_ref` (bit 47 set over the index), or sentinel `0` when the owner has no registered house state (never index 0). **Ordering guard (2026-12-19):** `ObjectCreated` is emitted only if the subject is still in the entity store, `lifecycle.object_alive` is true and it is not queued for pending deletion. If `OnTechnoPut` queued `Remove(subject)`, the drain already fired `TechnoRemove` (15) then `ObjectDestroyed` (5), so Hook 4 is skipped (no Destroyed-before-Created). |
| `ObjectDestroyed` (Hook 5) | `0x6F6AC4` = DP OnRemove hook (prototype maps at UnInit start) | Start of `uninit_with_context` for entities, after `techno_remove` (Hook 15) and before lifecycle clears; also `retire_non_entity_object` for projectiles leaving without detonation (`lifecycle/uninit.rs`, `lifecycle/logic_objects.rs`) | Fires before `object_alive` is cleared and before the pending-delete ticket is queued, so inside the callback the handle is still resolvable (not Gone) and fields such as Health can be read; 1C writes queued there drain at this hook's own safe point. Only entities and projectiles are covered (not anims/waves/other kinds). A `Remove` for a target already inside UnInit or pending deletion is refused/skipped (status 9) so hooks do not repeat. |
| `HouseUpdate` | `0x4F8440` = HouseClass::Update entry | `house_rung` per `houses.order()` house body entry (`house_defeat.rs:330`), tail after Factories | No DP House LateUpdate. |
| `SuperWeaponLaunch` | `0x6CC390` = SuperClass::Launch | `fire_super_weapon` (`src/sim/superweapon/fire.rs:90`) launch transaction entry | Not per-frame; notification/action point. |

### Frame-number convention for Hooks 1 / 20 / 21 (D7, 2026-12-19)

- Hooks `1 FrameEnd`, `20 LogicUpdate` and `21 LogicLateUpdate` all carry the **1-based ordinal of the tick being executed**: the value `TickResult.tick` reports after commit, i.e. `ScenarioSession::tick()` after `complete_tick(execute_tick)`.
- `FrameCommit` increments the tick late in the tail, after every Logic step has observed the pre-commit `N`. Hook 20 at the start of `run_logic_suffix` and Hook 21 after Factories therefore pass `session.tick() + 1` (the pending `execute_tick`), not the raw pre-commit `session.tick()`. Hook 1 receives `output.tick.tick`, which is the same ordinal after commit. A committed frame's first tick is ordinal `1` for all three hooks; sources of `frame` in tests: `logic_update_late_update_and_frame_end_share_the_committed_tick_number`.
- **Single `FrameEnd` dispatch point (2026-12-19 D7 fix).** Hook 1 is dispatched in `finish_master_frame` whenever `frame_committed` is true, after the commit/pending-delete tail and state hashing, exactly once per committed frame. Moving it there from `advance_master_frame`'s return path closes a missed-notification gap: a frame committed through `resume_after_trigger_movie`, `resume_outcome_wait`, `resume_network_wait` or `resume_after_network_failure`/`leave_network_wait` did not pass through the old callsite again, so it got Hooks 20/21 but no Hook 1. Those resumes now also fire FrameEnd once with the committed-tick ordinal, and the initial attempt still fires it once.
- On a trigger-movie suspension the initial attempt already fired Hook 20 with the pending ordinal; resumes re-enter with `first_step > 0` and do not repeat Hook 20. Hook 21 fires once when Factories is reached, and when the frame finally commits Hook 1 fires once with the same ordinal (`trigger_movie_resume_skips_repeated_logic_update_and_keeps_tick_number`).
- A non-committed frame (terminal/quit, checksum failure, network wait, outcome wait or a still-suspended movie frame) may fire Hook 20 (and Hook 21 if Factories was reached) with the pending `session.tick() + 1`, but **Hook 1 `FrameEnd` runs only when `output.tick.frame_committed`**, so no FrameEnd fires for it. The session tick/binary frame remain uncommitted; a later committed frame reuses that ordinal (`non_committed_terminal_frame_runs_logic_hooks_but_no_frame_end`).

### Cross-category/order rules

- `LogicVector` is the interleaved object update phase in canonical `LogicClass` order. In the optimized path (`turn_streams`/parallel AI), entities run in phases and Phase 4 processes non-entity objects: Phase 4a Bullet (parallel pure flight + serial deferred), 4b Anim (parallel pure steps + serial deferred), 4c waves/voxel anims/spotlights/particles/terrain.
- C# callbacks must only run at deterministic serial commit points; no callbacks inside parallel pure-flight/pure-anim batches. Hook-bound Bullets/Anims requiring callbacks must be excluded from pure batch or processed in serial order, potentially reducing parallel throughput.
- `LocalAnims` runs after LogicVector and calls `visit_anim` for the local anim list; Anim hooks therefore fire in that later phase too.
- `Houses` runs in the tail after Factories; HouseUpdate is per house in `houses.order()`.
- Therefore, "Update at the start of the owner update/AI and LateUpdate at the end of the same owner update/AI" matches DP addresses; "Update at the beginning of the whole frame/object turn and LateUpdate at the end of the whole frame/object turn" does **not** match DP. Do not relocate hooks to frame boundaries.

## 5. Render / UI mapping notes

- Oreo render path: `src/app/presentation/frame.rs` (presentation draw records), `src/render/batch.rs` (`SpriteInstance` batch), `src/app/ui_modules/field.rs` (`StatusObject` → `WorldCmd` → batched instances), `src/app/ui_modules/status.rs`.
- DP `OnRender`/Tactical/GScreen render hooks are presentation-side; no sim state writes; Oreo should use batch draw commands primary; per-object `ObjectRender` optional for bound objects only. See spec 15.3.
- UI reuse: `veraui.ini`/`[VeraUI]` layout tree (`docs/en/interface-layout.md`), status templates (`docs/en/wasm-modules/status-templates.md`), node/field layer. No DP SharpDX/WinForms port.

## 6. M0 verification checklist

1. Build a minimal extension host test that calls `TechnoReceiveDamage` at the exact pre-shield point and verify result-0/negative/ignoreDefenses behavior with DP-like tests.
2. Verify `LogicLateUpdate` (`0x55B719`) exact placement in Oreo's frame sequence.
3. Verify `TechnoRemove` (`0x6F6AC4`) mapping to Oreo UnInit/DeInit.
4. Verify all Anim late return branches against Oreo `visit_anim` returns.
5. Verify Bullet hook serialization/exclusion from `parallel_bullets`.
6. Confirm no hooks run in parallel or speculative work.

## 7. 实现状态（2026-12-16，Round 39）

> 偏差条目结构化跟踪见 `I:\vera\DEVIATIONS.md`（D1–D12）。

本节记录当前原型的落地情况；**规范目标仍是本文档前面的映射**，已知偏差与验证结果以 `I:\vera\NIGHTLY-ACCEPTANCE.md` 为准。

- **Hooks（D19 收尾）**：schema 暴露 21 个 Hook，全部在引擎中接入调用点（入口 `src/sim/ext_native.rs`，调用点位于 `master_frame.rs`、`techno_ai.rs`、`anim_class/ai.rs`、`house_defeat.rs`、`superweapon/fire.rs`、`lifecycle/reveal.rs`、`lifecycle/uninit.rs`、`world_fire.rs`、`world_receiver.rs`、`receiver_health.rs`、`projectile_delivery.rs`、`sim_combat_commit.rs`）；Hook 1 `FrameEnd`、16 `TechnoReceiveDamage`、17 `TakeDamage` 已在 Round 4 补齐 world 上下文并走 safe 框架（`decision_hooks_have_world_context` 验证 16/17 的 Host Get 决策）；Hook 2/3 `ScenarioStart`/`ScenarioEnd` 以 **deferred** 关闭（从 schema/ext_probe 移除，schema `deferred_hooks` 记录，SDK 常量/生成器分支保留 reserved）。详见 `specs/reentrancy-safety-rfc.md` §2。
- **粗粒度/原型语义（尚未精确对齐处）**：
  - `TechnoFireAt` (18) 在 `emit_admitted_fire` 入口（调用方准入/fire-plan/range 之后、发射数学与 wasm delivered `Fire` 之前），不是 FireAt 最外层入口；所有进入 `emit_admitted_fire` 的已准入 shot 都通知一次，入口之后仍可能被 in-limbo 目标/战斗隧道等后置闸门拒绝（已通知但不发射）；发射前就被准入/GetFireError/fire-plan/range 拒绝的 shot 不通知。`subject`=发射者稳定 ID；`target`=Entity 目标 ID， cell 目标与无目标都为 `0`（当前 ABI 的 `u64` 无 kind/tag，不编码 cell 坐标；如未来要区分应另加字段/ABI 版本，不能复用 target）；`weapon_index`=`selected.module_slot()`：原生 weapon-array/选中索引（可为 0/1 以外；占领/驻军/多槽保持实际值），BunkerAir 规范化为 `1`。回调入队的 1C 写在本 Hook 自己的安全点 drain，之后才继续发射数学（2026-12-19 精化；测试 `sim::combat::world_fire::techno_fire_at_hook_tests::*`）。
  - `ObjectCreated` (4) 仅在 `reveal` 成功（`RevealOutcome::Revealed`）且 `TechnoPut`(14) 及其安全点 drain 完成后、subject 仍存活时触发；若 `OnTechnoPut` 回调入队 `Remove(subject)`，drain 已执行 UnInit → `TechnoRemove`(15) → `ObjectDestroyed`(5)，则不再触发 `ObjectCreated`（避免同一 subject 的 Destroyed 先于 Created）；subject 离开实体表、`object_alive == false` 或已入 pending-delete 都不触发。`category`=`EntityCategory as u32`；`owner`=owner house 在 `houses.order()` 的位置编码 `house_ref = (1<<47)|index`，owner house 未注册时为哨兵 `0`（不是 house index 0）。是 reveal/put 时点事件，不是每次构造/所有对象 kind。`ObjectDestroyed` (5) 在 `UnInit` 开始、`TechnoRemove` 之后、生命周期清 `object_alive`/pending-delete 入队之前触发（回调内句柄仍可解析、可读字段，不是 Gone）；覆盖实体与未引爆离场 projectile；已处于 UnInit/pending-delete 的重复 Remove 被拒绝/跳过，不重复触发（2026-12-19 精化；测试 `sim::world::lifecycle::reveal::object_created_hook_tests::*`）。
  - `LogicUpdate` (20) 在 `run_logic_suffix` 入口、仅 `first_step == 0` 时触发，位于 `LOGIC_STEPS` 循环之前（因此在 `SessionCommands` 之前，也不在 `FrameStep::Triggers` 开始处）；同一 tick 的 `SessionCommands`/`AdmitCommands` 及后续步骤对本 Hook 不可见。trigger-movie resume 以 `first_step > 0` 重入，不重复触发。`LogicLateUpdate` (21) 在 `FrameStep::Factories` 迭代体之后、循环进入余下步骤与 tail `Houses` 之前触发；resume 到 Factories 时触发一次，若挂起前已越过 Factories 则不重复。frame 约定：Hooks 1/20/21 统一传本次执行 tick 的 1-based 序号（提交后 `TickResult.tick` = 提交前 `session.tick() + 1`）；Hook 20/21 修正前误传提交前 N，导致同 tick 与 FrameEnd N+1 不一致。`FrameEnd` (1) 现由 `finish_master_frame` 对每个 `frame_committed` 帧统一派发一次（尾部 commit/pending-delete 与 hash 之后）：修正前只在 `advance_master_frame` 初次返回路径调用，经 trigger-movie/outcome-wait/network-wait/network-failure resume 提交的帧会收到 Hook 20/21 却漏掉 Hook 1；现在这些 resume 路径也触发一次 FrameEnd，初次路径仍只一次且不重复。未提交帧（terminal/checksum/network wait/movie 挂起）可触发 Hook 20/21（带 pending ordinal），但不触发 Hook 1 `FrameEnd`，session tick/binary frame 不推进（2026-12-19 精化；测试 `sim::world::master_frame::hook_frame_tests::*`）。
  - `TechnoReceiveDamage` 放在 receiver 伤害读取之后；`TakeDamage` 放在 `decide_damage` 的 wasm TakeDamage 之后；
  - `ProjectileFrame`/`Launch` 的 payload/result 仍是原型形状（wasm `ProjectileStep` 前缀 + 自定义扩展字段）。2026-12-19 审计补充：Hook22 的 `elapsed` 当前传绝对 binary frame；Hook23 仅非 Inviso 飞行中子弹触发且无按类型过滤；`Launch` 的 data[16]/flags/origin[3] 与引用编码仍未对齐（D8 保持 PARTIAL）。
- **Host API**：
  - Get：Type/Owner/Category/Health/Strength/HealthPercent/X/Y/Z/Cell/Mission/Target/Rank/Ammo/Cloaked；
  - Set：Owner/Health/HealthPercent/Mission/Rank/Ammo；
  - Action：schema 全部 19 项均已实现 —— FireWeapon(1000)、LaunchSuperWeapon(1001)、SpawnAnim(1002)、AttachAnim(1003)、Remove(1004)、Kill(1005)、Damage(1006)、Heal(1007)、CreateObject(1008)、SetMission(1009)、Teleport(1010)、AddMoney(1015)、AllowType(1016)、SetOwner(1017)、Modify(1022)、SetVar(1024)、DetonateWarhead(1026)、Log(1034)、Convert(1035)；
  - modifiers（38–43）通过 `Modify`(1022) 或独立 `modify` Host 回调写入 `ModifierStore`（origin `ModuleSource::Map`；rate 刷新与 `ModifierStart/Stacks/Expire` 事件已接入；回调支持 `source`/`group`，group 用于同源替换与 group 计数）；
  - 真实引擎帧探针请求全部 19 个 Action（ZActionProbe/UtilityProbe/ConvertProbe/ReentrancyProbe；Round 43 1C 后均只返回 accepted receipt）：当前有独立后置状态/结果断言的主要是 Remove、Kill、FireWeapon、Convert、CreateObject、AddMoney 等；Modify/DetonateWarhead/AllowType/SpawnAnim/AttachAnim/LaunchSuperWeapon/SetVar 等尚无独立后置断言，浅校验/可观测性限制见 `specs/api/README.md`（2026-12-19 审计记录）。
- **验证（Round 14）**：`build-and-test.ps1`（SDK/loader/probe/CoreCLR/多 pack/framework-dependent 布局）、`package-selfcontained.ps1`（self-contained runtime+hostfxr 布局，无外部 env 自动选择）、`test-engine.ps1 -Full`（cargo check + ext_native opt-in + ActionProbe 三组件；Pack.All 26、Scripts 9、runtime-skip 1；完整 7100 测试 **6484 passed / 11 known baseline failed / 605 ignored**，剩余失败均为快照/夹具基线）；`bench-scripts.ps1` 与 `artifacts/script-state-check` 通过；snapshot 恢复使用 `GameSnapshot::load_validated`（`runs_real_frames_with_native_hooks_and_state_hash` 已从 unchecked load 修正）。
- **自动发现**：engine `Mods/` 扫描与相对 manifest 路径由 `mods_dir_auto_discovery_loads_manifest` 真实验证（无 env 自动加载 FrameOnly pack）；完整 app 启动流程仍待补（D6 `PARTIAL`）。
- **重入保护**：WorldGuard 维护重入深度（上限 32，超过时 host get/set/action 返回 7）；`CURRENT_WORLD` 为 thread-local，非 hook 线程返回 2；ObjectDestroyed 钩子内嵌套 AddMoney 由 ReentrancyProbe 真实帧验证，超深度/外线程拒绝路径由 `host_callbacks_refuse_over_depth_and_foreign_thread` 直接验证（D14 已 CLOSED；只读世界 guard + 安全点 drain，无 raw→`&mut`）。
- **P1 safe-dispatch（D14，CLOSED；Round 7 收口；Round 12 D20 契约）**：全部已接入 Hook 默认走 `dispatch_with_world*`：回调期间 `CURRENT_WORLD` 为只读 `*const Simulation`，只读 Get（始终权威真值、无 overlay）+ 全 19 Action/Set/Modify 仅浅校验入队并返回 accepted receipt；回调返回后自身 `&mut Simulation` 安全点 drain；D11 多 pack 按加载顺序依次生效（16/17/22/23 结果链式）；D20 1C 与 Round 43 Remove/决策只读加固见 `specs/api/README.md`、`DEVIATIONS.md` Round 42/43，直接调用 `apply_host_action/apply_host_set/apply_host_modify`（无 raw→`&mut`、无临时 WorldGuard）；ActionProbe、Scripts×6、decision、consistency、嵌套行为测试、`staged_readback_contract_v0` 通过；Hook 2/3 未接入（D19 当时记 `PARTIAL`/ENV；〔Round61 更正：D19 资产/环境前提已于 Round57 撤销，现 D19 = PARTIAL，仅 Hook 2/3 ScenarioStart/End schema/callsite/生命周期语义仍 OPEN〕）；投影/token 近似已作为 v0 契约文档化（D20 当时记 `PARTIAL`；〔Round61 注：D20 已由 Round42 的 1C 契约 CLOSED〕）；Miri 未跑。〔本行是 Round42/43 历史快照；当前 canonical 状态见 DEVIATIONS.md 顶部“⚠ 更正（Round 61）”块与 ledger-correction-r61-2026-12-20.md〕
- **并行门控**：`OreoRuntimeDescriptor.capabilities` 的 bit `hook_id` 声明运行时绑定；`object_turn` 串行门控仅对 6/7/8/9/10/11 生效，`techno_ai` 飞行包装仅对 22/23、逐对象包装仅对 6/7/10/11 生效；仅 FrameEnd 的 `Pack.FrameOnly` 已验证保持并行路径。`bench-gating.ps1` 实测（Round 39 release test profile，48 MTNK×12 tick，2 轮取 min）：none 2.28ms / frame-only 1.24ms / techno-update 1.47ms（D15 已 `CLOSED`；单轮仅约 1–2ms，数字受负载影响，仅作门控验证，不作性能排序；历史 debug 记录 36.20/39.41/79.44ms 仅作历史）。
- **实例级 Script MVP**：SDK `OreoScript`/`ScriptManager` 已实现按 handle 分桶索引与桶内 ScriptId 排序、Techno 自动挂载/更新/Remove/Convert/Owner 变化、二进制状态在真实保存/加载边界序列化（`OnSaveState`/`OnLoadState`）、异常隔离、SuperWeapon Launch/状态与 Projectile/Bullet ProjectileFrame/BulletDetonate/非引爆清理/状态；**Round 8 L2 类型绑定 MVP**：`TypeNameHash` 属性 26 + `BindType/SyncTypeBindings` + `TypeBindingProbeComponent`（GRIZ），`type_binding_auto_attach_by_type_name` 通过；**Round 12 P0**：`bench-scripts.ps1` 验证 16→48 MTNK 热路径与保存边界近线性；**Round 13**：`BindScript` 工厂在 fresh runtime 恢复 attached 脚本、`ReadState` 静默移除 stale Attached、`script_state_load_reconciles_stale_attached` 通过；**Round 14**：TypeBindingProbe 状态持久化 + `script_snapshot_replay_with_type_binding` 通过 `GameSnapshot::load_validated` 校验存读档重放（扩展状态/credits 一致；合成 arena 全量 state hash 不复现属 D3/D4）。Round 17：`[OreoTypeBinding]` 生成声明 + 引擎 Hook 6/7 `Reserved0` 类型名哈希 → 生成 `AcceptsSubjectType`/`FilterComponents` 过滤，TypeBindingProbe 不再读取 TypeNameHash/扫描 SDK 表；仍缺 descriptor/运行时级跳过、Bullet/Anim 过滤、SuperWeapon generation、真实零售场景垂直切片（D18 `PARTIAL`）。
- **ProjectileFrame/Launch payload**：字段映射见 `specs/api/README.md`；Hook 22 语义与 wasm `ProjectileStep` 对齐，Hook 23 result 为 canonical `PathSpec`；Launch 输入仍缺 `data[16]`/`flags`/`origin[3]`（D8 `PARTIAL`）。
- **UI 接入**：独立 `UiFramework`/`UiSoftwareRenderer` 冻结为 preview；正式 M3 接入方案与分期见 `specs/ui-integration.md`（D1 仍 `OPEN`，D12 `PARTIAL`）。
- **UI**：SDK 层已有节点树/状态模板/批量绘制/软件预览/`UiInteraction` 指针状态机；尚未接入 Oreo 真实 `[VeraUI]`/GPU draw pass/输入路由，属于明确未完成项。

# Round 51：真实零售数据上的 Scripts= 规则覆盖与 Anim 自动宿主 E2E

日期：2026-12-19
结论：真实 Full-Win64 零售数据上，**Anim `Scripts=` 自动宿主已实际触发并生效**；同时发现并修复了零售规则无 `[Projectiles]` 注册表导致的 Bullet Scripts 目录缺口。NativeAOT 与 CoreCLR 在真实数据 + 规则覆盖场景下 final hash、扩展状态字节、真实 house credits 全部一致。

## 1. 引擎修复：真实零售 Projectile 目录

- 零售 `rulesmd.ini` 没有 `[Projectiles]` 注册表；引擎实际通过所有武器 `Projectile=` 引用收集 projectile 类型（`loading.rs` “Step 4”）。
- Round49 的 kind2 Scripts 目录原先只从 `parse_registry(ini, "Projectiles")` 收集，导致真实零售数据上 Bullet `Scripts=` 永远为空（合成测试因规则里写了 `[Projectiles]` 没暴露）。
- 修复：`loading.rs` 在 `projectile_ids` 收集完成后，对每个真实 projectile id 读取其 section `Scripts=`（已知无脚本也插入空列表；`type_name_fnv(id)` 作 key）写入 `other_scripts[(2, hash)]`；通用注册表循环只保留 Animations / SuperWeaponTypes，Anim 仍由 `ArtRegistry.anim_scripts`（artmd.ini）合并。真实零售共收集 54 个 projectile 引用、50 个存在的 section 被测试覆盖。

## 2. 真实数据规则/ART 覆盖能力

- `Oreo/src/headless_scenario.rs` 新增 `load_with_mod_folder_for_tooling(retail_dir, map, seed, mod_dir)`（不要求 `test-support` feature），语义同测试用 `load_with_mod_folder`：mod 目录文件覆盖安装文件（rulesmd.ini/artmd.ini 必须给完整文件）。
- `ext-e2e` 新增：
  - `--extract-inis <dir>`：通过 `AssetManager::new(retail_dir, STOCK_DIGITAL)` 的 `get_with_source` 从真实 MIX 提取 `rulesmd.ini`（742,958 bytes from ra2md.mix -> localmd.mix）与 `artmd.ini`（336,535 bytes）到目录；
  - `--mod-dir <dir>`：经 `load_with_mod_folder_for_tooling` 加载真实地图 + 覆盖后的 rules/art。
- `e2e-headless.ps1` 增加真实数据 Anim auto-host 场景：提取真实 rules/art 到 `artifacts/e2e-headless/mod-anim`，在 `artmd.ini` 每个 section 后追加 `Scripts=Alpha,Beta`（1,582 个 ART section；**不修改 rulesmd.ini**），然后运行 Round47 pack 的 NativeAOT 与 CoreCLR 两次。

## 3. 实测：真实数据 Anim 自动宿主

命令：`e2e-headless.ps1`（内部 `ext-e2e --ra2-dir ...\Game\Data --map 2peaks.map --ticks 20 --mod-dir ...\mod-anim`，`OREO_NATIVE_EXTENSIONS=Pack.Round47.dll` 或 `OREO_NATIVE_EXTENSIONS_MANIFEST=manifest.coreclr.round47.json`）。

```
e2e-headless: ANIM AUTO-HOST PASS patched_art_sections=1582 player_delta=10854 neutral_delta=73 anim_hash=06979cd2b477ec0a anim_ext_state_len=971 anim_ext_state_fnv=6d20ad6c08b635b8
=== HEADLESS REAL-DATA E2E PASSED ===
```

- 未打补丁的 Round47 真实数据结果（Round50 已知）：Player 0，Neutral 73，final_hash `f6ca533e158f78a3`，ext_state 197B/FNV `cfcd13f09d123abb`，两后端一致。
- 仅修改 artmd.ini（所有 ART section 声明 `Scripts=Alpha,Beta`）后：
  - **Player credits delta +10,854**（Alpha/Beta 仅通过自动宿主挂到真实动画对象：attach +1/+2、每帧 update +10/+20、结束 remove +100/+200；rulesmd 未改，Round47 的 `ScriptBindingProbe` 在 Techno 上没有 `Scripts=` 可挂）；
  - Neutral 仍 +73（Round47 RNG probe 未受影响）；
  - final_hash `06979cd2b477ec0a`（相对未打补丁 `f6ca...` 改变），ext_state **971 bytes** / FNV `6d20ad6c08b635b8`；
  - NativeAOT 与 CoreCLR 的 Player/Neutral credits、final_hash、ext_state len/FNV **完全一致**。
- 这证明：真实 artmd.ini 覆盖 → ART Anim Scripts 目录 → 生成器注册表 → 自动宿主 Hook 8/9 挂载/更新/FrameEnd sweep → 脚本 1C AddMoney → 真实 house 经济 → 引擎 state hash，全链路在真实零售地图/数据上成立；同时验证了 `load_with_mod_folder_for_tooling` 与 `--extract-inis/--mod-dir`。

## 4. 隔离尝试与未完成

- **Bullet-only**：仅对 54 个真实 projectile 引用中 50 个存在的 section 追加 `Scripts=Alpha,Beta`（rulesmd 未改 art）；20-tick 2peaks march 中 Player delta 0、final_hash 与未打补丁相同 → 该场景没有真实子弹产生（不是 gate 失效；合成测试与 Round49 auto-host test 已覆盖 Bullet）。
- **SuperWeapon-only**：仅对 `[SuperWeaponTypes]` 12 个类型 section 追加 `Scripts=Alpha,Beta`；20-tick march 中 Player delta 0、hash 未变 → 该场景没有超武发射。
- 下一步让真实 Bullet/SW 触发：给 `ext-e2e` 加真实 `battle_session` 对手/足够 ticks 的战斗场景或驱动真实武器/超武发射；或直接用 `sim-bench --scenario match --computers N` 的规则覆盖路径。Bullet 目录修复本身已落引擎，合成 `script_categories_auto_host` 的 Bullet/SW 断言仍覆盖。
- 本轮未做 Anim 性能实测（T1–T8）；未做 D6/D8/D7 默认项；F2/F4 限制未变。

## 5. 最终验证

- `e2e-headless.ps1` → **`HEADLESS REAL-DATA E2E PASSED`**（默认 E2EProbe baseline/NativeAOT/CoreCLR + Anim auto-host 真实数据 overlay；`artifacts/round51-e2e-headless.log`）。
- `test-engine.ps1 -Full` 在 Round51 最终代码（含 `loading.rs` 真实 Projectile 目录修复与 `headless_scenario.rs` 工具函数）上重跑 → `ENGINE REGRESSION CHECKS PASSED`：**6508 passed / 11 WAIVED failed / 605 ignored = 7124 total**（`artifacts/round51-test-engine.log`）；Pack.All 组 41、typed facade、Round47 native/CoreCLR、typed_action_matrix、script_categories_auto_host 全部通过。\n- `build-and-test.ps1`：Round50 已在同一批 root SDK/packs 上 `ALL BUILD AND PROBE CHECKS PASSED`；Round51 未改 root SDK/packs/bridge，只改 Oreo core 的 loading/headless_scenario、ext-e2e、E2E 脚本与文档。\n- 评审文件 `specs/oreo-csharp-stage-review-2026-12-19.md` 被外部评审补充了 §4.1 两项新工具债：**#12 raw ABI/packed 常量仍泄漏到公共 SDK 与业务样例**（建议 Raw 层/internal+InternalsVisibleTo，公共 `ExtensionContext` 只保留强类型门面，样例迁移 `MapCell`/`House`/typed verbs）与 **#13 Rust↔C# ABI 仍手工双维护**（建议 schema/Rust 单一源自动生成 `Abi.g.cs` + layout/append-only 检查 + CI diff）。本轮保留并提交该评审更新，未在 Round51 处理；建议纳入 Round52。

> **Round 52 QA 更正（2026-12-19）**：独立 QA 发现并修复了本文的几处早期不准确：
> - `e2e-headless.ps1` 原 section 正则漏掉带尾部 `;` 注释的 header，实际只 patch 1,428/1,582 个 ART section（漏掉的 154 个中含 45 个已注册 AnimTypes）；修复后覆盖全部 **1,582** 个 ART section，实测 Player +10854 / Neutral +73 / hash `06979cd2b477ec0a` / ext_state 971B `6d20ad6c08b635b8` 保持不变，并加入 unmodified-retail control 与精确断言。本文 1,582 数字为修复后的覆盖数。
> - 真实 projectile section 共 **54** 个（不是 50 个“存在”）；ad-hoc Bullet-only 脚本旧正则漏了 4 个带注释 header，修复后 54/54 全打，仍 Player delta 0（该 20-tick march 场景没有真实子弹）。
> - 引擎进一步修复（QA M1/M4）：kind2 目录按 canonical `section.name` 的 FNV key，而非武器引用拼写；并 union `[Projectiles]` registry-only 类型；见 `docs/acceptance-history/abi-codegen-raw-round52-2026-12-19.md`。


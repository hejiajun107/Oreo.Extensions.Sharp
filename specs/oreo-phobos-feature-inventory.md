# Oreo Phobos 功能盘点（含时间维度）

- 快照：Oreo `main` 源码 `6be0668`（2026-12-15），文档读自同一时期 GitHub `main`；当前远端 HEAD 为 `e962336`（后续提交主要是 Kratos/Lua/渲染，未发现 Phobos 清单变化）。
- 方法：
  1. 盘点 `docs/en/phobos-*.md` 全部 **42** 个 feature 页面；
  2. 阅读页面的 `support.state=implemented`、正文状态、英文/中文索引；
  3. 对照 `src/` 实际编译路径：`#[cfg(feature = "phobos")]` 的代码**没有任何构建编译**（`Cargo.toml` 明确 `phobos` 不是 feature，`PHOBOS_ENABLED=false`）；被该 cfg 包住的实现视为未移植/未进入当前构建；
  4. 对存在歧义的字段/模块核对所属源码是否被 cfg 包住、是否被生产路径引用；
  5. 使用 GitHub commit search（关键词 `phobos`，repo 内 165 条提交）为已移植功能标注“项目历史中相关移植提交的最早日期”。这些日期来自提交历史检索，可能包含功能分支提交，不等同于 PR 合并日；未检索到单独提交的标注“未定位”。

## 1. 结论

以 42 个 feature 页面为单位：

- **当前构建中已实现/已移出 cfg、可被 Phobos 开关启用的：23 个 feature 页面**
- **仍未移植/仍在 `cfg(feature = "phobos")` 下、无构建编译的：19 个**
- 另有**没有单独 feature 页面**但已实现的 Phobos 行为：Fast boarding（`NoQueueUpToEnter`，2026-12-06）、INI `$Include` / `$Inherits`（2026-10-20/26）等；如果按“功能点”而不是“文档页”统计，总数会略高。

> 重要：仓库文档有明显不一致。
> - `docs/zh-CN/phobos.md` 写“只有上面列出的七项进入每个构建，未列出的页面未移植”；
> - `docs/en/phobos.md` 又把许多页面列为 Supported extensions；
> - 21 个页面正文写 `This Phobos feature is not ported yet`，其中 **shields、decloak-damaged-targets 的源码已是无 cfg 的生产代码**，因此本表以源码编译状态为准，并标出这两处文档滞后。
> - 未移植页面中也有详细的实现说明/源码引用，可能是历史移植尝试或未来设计，不能仅凭页面存在判断已实现。

## 2. 已实现（当前构建可启用）——按时间线

> 日期 = 提交历史中相关 Phobos 移植提交的最早日期；同一批提交可能同时移植多个功能。带 `*` 为未定位到单独 Phobos 关键词提交、但当前源码/文档 metadata 确认 implemented 的页面。

| 日期 | 功能（feature doc） | 说明 |
|---|---|---|
| 2026-10-23 | Superweapon techno gates (`phobos-superweapon-technos`) | `SW.AuxTechnos` / `SW.NegTechnos` / `SW.TechLevel` |
| 2026-10-24 | Shields (`phobos-shields`) | 页面正文仍写未移植，但 `sim/shield.rs`、`rules/phobos_shields.rs`、`world_receiver` 调用均无 cfg，实际启用 |
| 2026-10-24 | Custom harvest gather animations (`phobos-harvester-gather-animations`) | 页面 frontmatter 标 implemented |
| 2026-10-25 | Building production queue (`phobos-building-queue`) | 后续 2026-11-20 又补 UI 选项/EVA 文本 |
| 2026-10-25 | Placement preview (`phobos-placement-preview`) | 建筑放置海市蜃楼/网格透明 |
| 2026-10-25 | Digital display (`phobos-digital-display`) | 后续 2026-11-20 补 PALETTE 调色板回退 |
| 2026-10-26 | Skirmish AI dehardcoding (`phobos-ai-dehardcode`) | `AIFireSale` 等 last-legs 开关 |
| 2026-10-26 | Parallel AI queue limits (`phobos-parallel-ai-queues`) | 按类别/类型 AI clone 禁止 |
| 2026-10-28 | Prone speed (`phobos-prone-speed`) | `ProneSpeed.Crawls/NoCrawls` |
| 2026-10-30 | Warhead decloaking (`phobos-decloak-damaged-targets`) | 页面正文仍写未移植，但生产路径无 cfg，实际启用 |
| 2026-10-30 | Airstrike flare (`phobos-airstrike-flare`) | 后续 2026-12-05 补运行时读取颜色 |
| 2026-10-31 | Airstrike target eligibility (`phobos-airstrike-targets`) | 后续 2026-12-05 修单 marker owner |
| 2026-10-31 | Custom insignia (`phobos-custom-insignia`) | 页面 frontmatter 标 implemented |
| 2026-10-31 | Warhead animation enhancements (`phobos-warhead-animation`) | 页面 frontmatter 标 implemented |
| 2026-11-17 | AI spare power (`phobos-power-surplus`) | `EnablePowerSurplus` |
| 2026-11-17 | Target zone scan (`phobos-target-zone`) | `TargetZoneScanType` |
| 2026-11-26 | Art image swap (`phobos-art-image-swap`) | `[General] ArtImageSwap` |
| 未定位* | Custom water wakes (`phobos-custom-wake`) | 源码/文档 frontmatter implemented；测试 `phobos_custom_wake_tests.rs` |
| 未定位* | Deploy direction and animation (`phobos-deploy-direction`) | 文档 frontmatter implemented |
| 未定位* | DestroyAnim pick (`phobos-destroy-anim-random`) | 文档 frontmatter implemented |
| 未定位* | Custom pip sizes/frames (`phobos-pip-scale`) | 文档 frontmatter implemented |
| 未定位* | Refinery active animations (`phobos-refinery-active-anims`) | 文档 frontmatter implemented |
| 未定位* | Wet secondary-fire sequences (`phobos-wet-secondary-fire`) | 源码生产读取与测试存在 |

补充：无独立页但已实现——Fast boarding（`NoQueueUpToEnter`，2026-12-06 提交 `408b697`）、INI `$Include/$Inherits`（2026-10-20/26）。

## 3. 未移植/当前无构建编译（`cfg(feature = "phobos")` 或未进入生产路径）

以文档页为单位的 19 个：

1. AllowDamageOnSelf (`phobos-allow-damage-on-self`)
2. AttachEffect (`phobos-attach-effect`)
3. BuildingTypeSelectable (`phobos-building-type-selectable`)
4. CenterPauseMenuBackground (`phobos-center-pause-menu`)
5. Critical hits (`phobos-critical-hit`)
6. Custom radiation types (`phobos-custom-radiation`)
7. FlyNoWobbles (`phobos-fly-no-wobbles`)
8. HideIfNoOre threshold (`phobos-hide-if-no-ore-threshold`)
9. InfantryAutoDeploy (`phobos-infantry-auto-deploy`)
10. Semantic locomotor aliases (`phobos-locomotor-aliases`)
11. MissingCameo (`phobos-missing-cameo`)
12. Custom ore spawners (`phobos-ore-spawners`)
13. Power plant enhancers (`phobos-power-plant-enhancer`)
14. Projectile gravity (`phobos-projectile-gravity`)
15. Selection flash (`phobos-selection-flash`)
16. Sidebar.GDIPositions (`phobos-sidebar-gdi`)
17. SkirmishUnlimitedColors (`phobos-skirmish-unlimited-colors`)
18. Superweapon sidebar (`phobos-superweapon-sidebar`)
19. TimerBlinkColorScheme (`phobos-timer-blink-color`)

验证方式举例：`rules/mod.rs` 中 `phobos_crit`、`phobos_pause_menu`、`phobos_power_plant_enhancer`、`phobos_selection_flash`、`phobos_sw_sidebar` 等模块仍在 `#[cfg(feature = "phobos")]` 下；`warhead_type.rs` 的 `AllowDamageOnSelf`、`art_data.rs` 的 `HideIfNoOre` 阈值、`object_type.rs` 的 `InfantryAutoDeploy`、`ruleset/general.rs` 的 `BuildingTypeSelectable`、`timer` 等字段/读取也仍被 cfg 包裹；`Cargo.toml` 说明 `phobos` 不是 feature，任何构建都不编译这些路径。

## 4. 时间线要点

- **2026-10-20 ~ 10-31**：第一批大规模 Phobos 移植提交，覆盖当前已实现清单的大部分（superweapon gates、shields、placement preview、digital display、AI dehardcode、parallel AI queues、prone speed、decloak、airstrike flare/targets、custom insignia、warhead animation 等），同时也留下了一批当前仍在 cfg 下未启用的代码/页面。
- **2026-11-17**：AI spare power、target zone scan。
- **2026-11-20**：building queue UI/EVA 文案、digital display 调色板回退。
- **2026-11-26**：ArtImageSwap。
- **2026-12-02**：提交 `fc65eca` “Take the unported Phobos and VeraX code out of every build”——`phobos`/`verax` 不再是 Cargo feature，cfg 下的代码等待移植、任何构建不编译；已移植部分由数据开关控制，保持不变。这解释了当前未移植代码仍存在但未生效的状态。
- **2026-12-04/05**：文档多语言目录、NPatch-style 三层开关、airstrike flare 运行时颜色、airstrike target marker owner 修复等。
- **2026-12-06**：Fast boarding（`NoQueueUpToEnter`，无独立 feature 页）。
- **2026-12-07**：默认对所有新对局启用已实现的 Phobos（提交 `59d0528`）。
- **2026-12-13**：Oreo 渲染/资源/ECS 集成提交，后续若干已移植功能（如 shields 相关文件）在该线合入；这也是为何部分功能页正文的 “not ported yet” 落后于源码。

## 5. 计数口径提醒

- 上述“23 / 42”按**feature 文档页面**计；Phobos 实际功能点比页面数量多，许多页面覆盖一组键/行为（AttachEffect、Critical hits、Shields 等）；另有 Fast boarding、INI include/inherits、部分无独立页键。
- 如果按“已进入当前构建的 Phobos 行为”计，应理解为 **23 个 feature 页面 + 无页已实现项**；如果按“项目历史中曾出现过移植代码（含 cfg 下未启用）”计则更大，但不能算作当前已启用。
- 文档状态与源码状态存在冲突时，本表优先以源码生产路径/编译 gates 为准，并标出 `shields`、`decloak-damaged-targets` 两处文档滞后。

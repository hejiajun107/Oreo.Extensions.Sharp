# Round 55（下）：§17 引擎侧通用 extension INI metadata 通道

日期：2026-12-20
范围：仅 `Oreo/src/rules/**`（不涉及 Host API、ABI schema、SDK/C# generator、sample、脚本；未 commit，由 lead 统一提交）。原始完整报告：`artifacts/ini-metadata-r55/REPORT.md`。

## 结论

`RuleSet` 现在保留**所有已注册/已分配类型 section 的最终合并 raw INI 条目**到确定性通用 store，并提供只读查询 API。引擎不解释字段语义、不向 `ObjectType`/任何 typed Rust struct 添加 mod 专用字段。C# `[OreoTypeExtension]`/`[OreoIni]` 读取器与 Host API 下一步接入此通道。

## 公共 API

- `Oreo/src/rules/extension_ini.rs`：
  - `type_name_hash(name: &str) -> u64`：FNV-1a 64，byte-exact，与 Host `TypeNameHash`、Round47/49 `Scripts=` catalog 一致；`loading.rs` 的 `type_name_fnv` 现在 alias 到它（单一实现）。
  - `ExtensionIniKey = (u8, u64, String)`；常量：
    - `EXTENSION_INI_CATEGORY_TECHNO = 0`（Infantry/Vehicle/Aircraft/Building 共享）
    - `EXTENSION_INI_CATEGORY_ANIM = 1`
    - `EXTENSION_INI_CATEGORY_PROJECTILE = 2`（Bullet；canonical authored section name）
    - `EXTENSION_INI_CATEGORY_SUPERWEAPON = 3`
  - retention helpers（`retain_entry`/`retain_section_entries`/`retain_raw_entries`）。
- `RuleSet`（`src/rules/ruleset/lookup.rs:1526+`）：
  - `extension_ini_value(&self, category: u8, type_name_hash: u64, key: &str) -> Option<&str>`
  - `has_extension_ini(...) -> bool`
  - `extension_ini_entries(&self) -> impl Iterator<Item=(u8,u64,&str,&str)>`（确定性 BTreeMap 顺序：`(category, hash, lowercase key, raw value)`）
  - 存储字段 `RuleSet::extension_ini: BTreeMap<(u8,u64,String),String>`（`ruleset.rs:827`）；**不序列化**，每次从 processed rules / bound ART 重建。
- key ASCII 大小写不敏感；**Round58 QA m2 修复后：最终 merged section 的最后一个存储 occurrence 生效**（此前为 first authored spelling）；value 原样返回（parser 已去首尾空白/注释；逗号列表保留 spacing）。空值 `Key=` 与缺键一样为 `None`（raw parser 不存空值）。

## 数据来源与最终合并值

| category | 来源 | canonical type 名 |
|---|---|---|
| 0 Techno | processed rules INI（Infantry/Vehicle/Aircraft/Building 四 registries 后） | registered object id |
| 1 Anim | bound ART registry（`install_art_data`/fixture/replace 时 refresh；非 rules `[Animations]` 空 section） | allocated native AnimType name |
| 2 Projectile/Bullet | processed rules INI（weapon `Projectile=` refs ∪ `[Projectiles]`） | canonical authored section name（`[MyBolt]` 即使 weapon 写 `mybolt`；resolver 优先 authored section 而非 mismatched-case 空成员） |
| 3 SuperWeapon | processed rules INI `[SuperWeaponTypes]` | registry id |

只保留已注册/已分配类型的 section；任意未注册 section 不复制。保留所有 raw entries（自定义扩展键、字符串/布尔/数字/逗号列表，以及引擎键与 `$Inherits=` 等 directive），引擎不过滤；由 C# reader 声明自己读取的键。

`$Include`/`$Inherits`/mod overlay/地图与模式覆盖后的**最终合并值**由 processed rules / bound ART 提供；覆盖后旧值不会残留；Anim 重新绑定 ART 时会清掉旧 category-1 entry。

## 规则身份 / 联机 digest

- rules-authored（0/2/3）的 raw 值已由 `RulesLayerStack` raw content hash（经 `RuleSet::source_ini_hash`/`simulation_config_hash`）与 raw multiplayer rules digest 覆盖；修改 retained custom key 即改变身份，无需重复折入 typed field hash。
- **Round 57 QA M3 更正**：Round55 初版把 category-1 raw entries 折入 `simulation_config_hash`，会让**所有带 bound ART 的 stock ruleset** 的 config hash 相对 pre-Round-55 改变，导致旧存档/回放 `RulesMismatch`。QA 发现后已移除该 fold（`config_hash.rs` 不再有 `hash_extension_ini_anim_identity`；`extension_ini_tests` 改为断言 ART raw keys 不改变 `simulation_config_hash`）。
- 当前身份语义：rules-authored（0/2/3）仍由 source_ini_hash/simulation_config_hash/raw multiplayer digest 覆盖；ART-authored（1）不改 `simulation_config_hash`，由 **raw multiplayer digest（含 ART 源文本）**覆盖联机身份；单机旧存档/回放兼容性保持；stock hash 不再被 raw ART engine keys 扰动。代价：自定义 ART Anim extension 字段不会改变单机 save/replay config hash（该行为与 pre-Round55 一致；联机仍会拒绝不一致 ART）。

## 验证（agent 实跑）

- `cargo check -p vera20k-core --lib --tests --offline` → exit 0（最终日志 `artifacts/ini-metadata-r55/cargo-check.txt`）。
- `cargo test -p vera20k-core --lib --offline --features test-focus,tests-rules-o-z extension_ini_tests -- --test-threads=1` → **8 passed / 0 failed**（Round55 初版；Round57 改断言后需在最终套件重跑，见 Round57 报告）。
- 既有 ruleset 回归（重建 test exe 后，`rules::` filter）→ **387 passed / 0 failed / 38 ignored / 406 filtered**（`artifacts/ini-metadata-r55/rules-group-tests.txt`）。此前预修复版本暴露 `simulation_config_hash_covers_phobos_warhead_animation_rules` 失败（Phobos dormant Anim keys 被错误 fold），已按上节修复并通过。
- Lead 独立重跑全量 `test-engine.ps1 -Full`（含 metadata + ObjectExtension）→ `ENGINE REGRESSION CHECKS PASSED`，**6520 passed / 11 WAIVED known baseline failed / 605 ignored = 7136 total**（`artifacts/round55-test-engine.log`）。

## 限制 / 下一步 Host+C# 接线

- **尚未实现 §17 用户面**：Host API（如 `IniValue(category, typeHash, key, outBuf, cap)`）、ABI schema 追加、Rust Host 实现、C# `[OreoTypeExtension]`/`[OreoIni]` 属性、generator 无反射解析/缓存、`Techno.TypeExt<T>()` 访问器、范围/枚举校验与确定性错误报告均未在本轮实现；下一轮接入本 engine channel。
- Host API 查询 category 2 时需用 canonical authored section name 的 hash（`MyBolt`）；若 weapon 写 `Projectile=mybolt` 且无 `[Projectiles]` alias，native `ProjectileType.id` 可能仍是 `"mybolt"`，接线前要 canonicalize bullet type name/reference hash。
- 空值 `Key=` vs 缺失键不可区分（raw parser 不存空值）；key 大小写重复取最后一个存储 occurrence（Round58 QA m2 修复；last stored wins）；exact duplicate keys 行为取决于底层 IniFile lookup。
- 目前无 named accessor 架构 guard pin；retention 使用现有 `keys()+peek_value()`（不改变 `architecture_guards.rs` raw_entries pin list）。
- 引擎不知道字段语义，也不校验数字范围/默认值；这些由下一轮 C# 生成 reader 负责。若 manifest/schema 要限制只保留声明键（评审推荐），当前实现是保留全部 raw entries 的通用通道，后续可加过滤。

## 文件变更

- 新：`Oreo/src/rules/extension_ini.rs`、`Oreo/src/rules/ruleset/extension_ini_tests.rs`
- 改：`Oreo/src/rules/mod.rs`、`rules/art_data.rs`、`ruleset.rs`、`ruleset/{loading,lookup,assets,config_hash}.rs`
- 报告：`artifacts/ini-metadata-r55/REPORT.md`、`cargo-check.txt`、`extension-ini-tests.txt`、`rules-group-tests.txt` 等（ignored artifacts）；本文件为 tracked 摘要。

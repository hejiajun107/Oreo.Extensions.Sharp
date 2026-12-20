# Round 57：真实资产 root 客户端（`vera20k.exe`）构建 / CLI / 启动验收

日期：2026-12-20
范围：`port-client-r57`（只读验证 + 构建；**未修改任何源码，未添加 port guard**）。
详细证据目录：`artifacts/port-client-r57/`（`REPORT.md` + 原始日志）。

## 0. 结论

- **真实资产 debug 客户端构建链接成功**：`cargo build --bin vera20k --offline` exit **0**，`Finished dev profile [optimized + debuginfo]` in **28m 06s**（含约 16 分钟等待其他 agent 的共享 build-dir 锁）；`target/debug/vera20k.exe` **142,676,480 B（136.07 MiB）**，PE32+ x64，SHA-256 `8308126b56d910774b68d7f10c22b1c80d01b0d1ad39f454fb718a9f33b5869d`。
- **真实 Full-Win64 数据上的 headless CLI 全部符合预期**：`--version`、`--probe --version`、`--check-language en/de`、`--generate-map --sed`、`--probe`（config 与 `--ra2-dir`）、`--check-game-data`；见 §2。
- **真实资产 GUI 启动成功，无需任何 port guard**：`vera20k.exe -WIN -NOAUDIO` 在隔离工作目录启动，`OREO_PORT_ISOLATION` 未设置；出现窗口 `VERA20K`，Vulkan/NVIDIA RTX 2060/2560x1440，真实 MIX、CSF、GAME.FNT、rules、主菜单 chrome、主菜单 BIK、Skirmish chrome 全部加载，日志 `Initialization complete`，`CloseMainWindow` 后 `VERA20k shut down cleanly`。无 panic、无 wgpu validation/shader 编译失败。

## 1. 资产状态更正（重要）

此前 `port-assets.ps1 -Action Apply` 生成的 56 条 overlay 并非只是“补缺”：这些路径其实是 `Oreo` HEAD 跟踪的真实 blob，仅被 `skip-worktree`/sparse 隐藏。overlay 因目标路径已存在而跳过真实文件，实际把 29 个真实资产留在占位/回退字节上（19 个 WGSL 占位、5 个 1×1 PNG、无效 updater 公钥/版本、`segoeui.ttf` 回退字体替代 `NotoSans-VF.ttf`）。因此首次构建（`cargo-build.log`，exit 0，16m59s，132,888,576 B）是**占位构建，已作废**，从未启动。

QA/lead 从 HEAD 恢复真实 blob 后核验（只读）：`port-assets.ps1 -Action Status` → `not applied`，manifest/exclude 已移除；`git ls-files -v` 相关文件全部为 `H`（无 `S`）；磁盘字节为真实资产：`fxaa.wgsl` 3,531 B、`smaa/area.png` 54,030 B、`live-buildings.png` 8,452,609 B、`NotoSans-VF.ttf` 2,049,096 B、`RenderFilters/LiveBuildingLight.wgsl` 6,461 B（`RenderFilters` 共 8 个真实文件）、`reshade_quad.wgsl` 486 B、`model_resolve.wgsl` 5,843 B、`reshade_qgr/surface.wgsl` 1,083 B、`update-key.pub` 46 B、`updater-version` 3 B；mtime 11:11:16–18。恢复后 `git status` 只有其他 agent 的 `ext_native`/ABI/ext-e2e 等改动，无资产脏改。

## 2. 真实资产构建与嵌入验证

- 清理仅限包：`cargo clean -p vera20k`（等待锁约 15 分钟后执行；实际输出 `Removed 607 files, 3.2GiB total`，`target/debug/deps` 被清空，故其他 agent 的 ext-e2e/test 同步重建；后续清理请预算全量重建）。
- 重建：`cargo build --bin vera20k --offline`，日志 `artifacts/port-client-r57/cargo-build-real.log`：`Compiling vera20k-core v0.4.7 (I:\vera\Oreo\src)`、`Compiling vera20k v0.4.7 (I:\vera\Oreo)`、`Finished dev profile [optimized + debuginfo] target(s) in 28m 06s`；墙钟 28m07s（11:24:52→11:52:58），exit 0；仅既有 dead-code/unused 警告（core 40、client 12）。
- 二进制真实资产证据（ASCII 扫描）：真实 `fxaa.wgsl` 文本 `FXAA quality search, based on Timothy Lottes` 出现 1 次；`SMAA` 53、`NotoSans-VF` 2、`wght` 43；占位标记 `PORT-ISOLATION PLACEHOLDER` 与 `0.0.0-port-isolation` 均 **0** 次。体积从占位构建的 132,888,576 B 增至 142,676,480 B，与真实 2.05 MB Noto Sans、8.45 MB live-buildings 图集及真实 WGSL/PNG 查表替换小型占位一致。

## 3. 真实数据 CLI 结果

隔离工作目录 `artifacts/port-client-r57/work`，`config.toml`：`[paths] ra2_dir = "I:\Oreo-CnCNet-V2-Fix2-Full-Win64\Oreo\Game\Data"`、`settings_dir = "."`；未写入安装目录。每次 180 s 超时，原始 stdout/stderr 见 `cli/`。

| 调用 | exit | 耗时 | 结果 |
|---|---:|---:|---|
| `--version` | 0 | 2.15 s | JSON `version":"0.4.7:34985561…b8c87f89"`、`package_version":"0.4.7"`、`commit:null`、`target:"windows"` |
| `--probe --version` | 0 | 0.19 s | 与 `--version` 相同的 289 字节 JSON |
| `--check-language src\i18n\vera20k.en.ini` | 0 | 0.23 s | `1250 of 1250 VERA texts translated`、`Complete.` |
| `--check-language src\i18n\vera20k.de.ini` | 1 | 0.22 s | `1235 of 1250`、`Untranslated, with the English (15)`（设计内的未完成报告，非回归） |
| `--generate-map --sed work\random-map-input.sed --output artifacts\port-client-r57\random-map-output.yrm` | 0 | 3.26 s | JSON `code":"VR1-0020E-00104-0G400-00000-20000-00000-MJ232-G"`、`sha256":"66e4edc6…"`、`byte_length":123620`、`seed":4242`、`players":2`；产出 `.yrm` 123,620 B，SHA-256 `66e4edc6ebaa5b37da13e661d2b917164625fac79863ddefaa5eb0f836732e0f` 与报告一致 |
| `--probe`（走 `work\config.toml`） | 0 | 4.44 s | 45,612 字节（30,800 字符）JSON，stderr 空 |
| `--probe --ra2-dir ...\Oreo\Game\Data` | 0 | 1.45 s | 同上；两输出 SHA-256 同为 `53906aad…a49d83` |
| `--check-game-data ...\Oreo\Game\Data ...\game-data-report-data` | 0 | 0.65 s | `required.txt` **0 B**（无缺失必需项）、`optional.txt` 1,021 B（仅 `movies03.mix` 与可选音乐曲目）、`language.txt`=`9` |

Probe JSON 证据：`rules_digest = 55c92d6f3800dfa9fa65892c27993a88914e3236617c29fb4a3b5204efeff8ce`；`rules_parts` 中 `rulesmd.ini`（`942b62c219ac73a2`）、`artmd.ini`（`1b339c7f55b8482d`）、`aimd.ini`（`5df41eaec00a78d0`）、各 theater INI 等均为 `"source":"retail","changed":false`；键含 `version, build_identity, rules_digest, rules_parts, game_modes, map, countries, colors, max_start_waypoints, campaigns, generate_map, max_offline_houses, shared_starts`。

**零售根目录结论**：`ra2_dir` 必须指向 `...\Oreo\Game\Data`（存放 `ra2md.mix`/`expandmd97.mix`/语言 MIX/CSF 的目录），与安装版 `...\Oreo\Game\config.toml` 的 `ra2_dir = "Data"` 一致。指到 `...\Oreo\Game` 本身会干净失败：`--probe`/`--generate-map` exit 1，stderr `Error: could not load the game archives / Caused by: Asset not found: ra2md.mix`；`--check-game-data ...\Game` exit 1 并写出失败报告（`required.txt` 806 B 列出缺失 mix/CSF/INI/UI 美术；`optional.txt` 230 B；`language.txt` 0 B），保留于 `game-data-report/` 作为证据。

## 4. 真实资产 GUI 启动（有界、无 guard）

- 命令：`target\debug\vera20k.exe -WIN -NOAUDIO`；环境 `OREO_PORT_ISOLATION` **未设置**；cwd=`artifacts\port-client-r57\work`（全新 settings 目录）；安装目录只读。
- 过程：11:54:54 启动；+25 s 仍存活（窗口标题 `VERA20K`、hwnd 非 0、30 线程、约 406 MB WS、正在初始化）；+55 s 仍存活且 `Responding=True`（CPU 6.56 s、约 502 MB WS）；11:55:49 调 `CloseMainWindow()`，进程退出（残留 `vera20k` 进程数 0）。日志 `work\logs\ra2.log`，原始副本 `startup\baseline.ra2.raw.log`（16,890 B，SHA-256 `92f087426cfd4e929b8d2685d16ee9d99d52d0cf5978b4b3db6d3e356eeede71`）；stdout 空，stderr `startup\baseline.stderr.txt`。

日志时间线（日志为 UTC，本地 +8）：

| 日志时间 | 里程碑 |
|---|---|
| 03:54:54 | `VERA20k 0.4.7 starting (windows/x86_64)`；界面语言 `zh-CN`；`RetailStartupOptions { windowed: true, audio_enabled: false, ... }`；`Application resumed — creating window and GPU context`；配置 `RA2 directory: ...\Oreo\Game\Data`；Ares/Phobos/Kratos/NPatch 兼容开启；`Automatic game resolution: 2560x1440`；`Requested graphics API: Vulkan` |
| 03:54:55 | `Using GPU adapter: NVIDIA GeForce RTX 2060 (Vulkan, driver NVIDIA 560.94)`；`max_texture_dimension_2d=32768 (requesting 16384)`；配置 surface `2560x1440 Bgra8UnormSrgb, Fifo` |
| 03:54:56 | `GPU initialized: 2560x1440, format=Bgra8UnormSrgb` |
| 03:54:58 | 20 个真实零售归档注册进搜索序（`expandmd97.mix`、`ra2md.mix`、`ra2.mix`、嵌套 `cachemd/cache/localmd/local/...`、`langmd.mix`、`language.mix`、…、`mapsmd03.mix`、`multimd.mix`）；`CSF: parsed 5211 entries (version=3, language=9)`（`ra2md.csf`）；`Parsed GAME.FNT: 34081 glyphs`；`BitFont: GAME.FNT draws 29716 code points`；`Selected INI roots: … rulesmd.ini artmd.ini aimd.ini …` |
| 03:55:00 | 从 MIX 读取 `BATTLEMD.INI`、`soundmd.ini`（817 sounds）、`evamd.ini`（470 EVA events）、`rulesmd.ini`（742,958 B）、`artmd.ini`（336,535 B）；`RuleSet loaded: 561 objects (65 inf, 82 veh, 12 air, 402 bld), 204 weapons, 118 warheads, 39 projectiles, 22 particle types, 13 particle system types`；`OverlayTypeRegistry: 250 types` |
| 03:55:01 | `Main-menu shell chrome atlas: 1024x4096 px, 125 pieces`；`Main-menu shell chrome atlas loaded` |
| 03:55:14–24 | 加载 `MPModesMD.ini`、`aimd.ini`（138,538 B）、全部 `MP*MD.ini`、`thememd.ini`、`theme.ini`；**`QGR WGSL: loaded IndexedNeoBloom (built-in)`**（真实 `reshade_qgr.wgsl`/`reshade_filter.wgsl`/`animation_spill.wgsl`/`reshade_qgr/surface.wgsl` 编译成 pipeline）；`Initialization complete` |
| 03:55:43–45 | `Play_Movie: A00_F00E.BIK is not installed`（可选开场动画）；`Loaded ra2ts_l.bik for main menu from language.mix`；`Skirmish shell chrome: 1024x8192 px, 218 pieces`；`Skirmish shell chrome built in 927 ms` |
| 03:55:49 | `Close requested` → `VERA20k shut down cleanly` |

日志级别统计：INFO 126、WARN 5、ERROR 4；**无 panic、无 wgpu validation error、无 shader 编译失败、无资产/字体加载失败**。
- WARN：可选 `movies03.mix` 不存在；`The Ares setting is On, but no ares.mix was found`；rules 中 `[Projectiles]`/`[AIPersonalities]`/`[EndGameScreens]` 未找到（零售数据上的既有解析警告）。
- ERROR：4 行均来自 `wgpu_hal::vulkan::instance` 加载器，抱怨用户级陈旧 OBS 隐式层 JSON（`obs-studio-hook\obs-vulkan64.json`）；适配器随后正常初始化。
- stderr：12 次 `ICU4X data error: No segmentation model for complex script: Chinese/Japanese` + `Logging to …\logs\ra2.log`；未阻断初始化或干净退出。
- 隔离工作目录只写入 `VERA.INI`（`[Intro] Play=no`）、`Mods\README.txt`、`logs\ra2.log`；安装目录未改。

证据边界：仅进程级启动与日志抓取（未做 UI 自动化/截图/像素检查；`-NOAUDIO` 无音频；全新 settings）。它证明真实资产客户端可完成完整初始化并构建主菜单/Skirmish UI 表面；不等同于逐帧视觉、输入、音频、联机或更新器验收。

## 5. Guard / diff 结论

- **未添加 guard**：真实资产可正常加载/编译，未出现占位阻塞，故未引入 `OREO_PORT_ISOLATION` 逻辑，也未触碰 `src/render/**`、`src/app/**`、`src/entry.rs`、`Cargo.toml`。
- 本 agent **没有修改任何源码**；期间 `git status` 中只有其他 agent 的文件（`src/bin/ext-e2e.rs`、`src/sim/ext_native.rs`、`src/sim/abi_layout_generated.rs`、后续 `src/rules/ruleset/*`）。
- overlay 未被本 agent 恢复/删除/改写，保持 `not applied`。
- 本 agent 仅新增 `artifacts/port-client-r57/**` 与本验收文档。

## 6. 最终检查与 cargo 锁清理

- `cargo build --bin vera20k --offline`：**PASS**（exit 0，见 §2）。
- `cargo check --bin vera20k --offline`：**PASS**。`artifacts/port-client-r57/cargo-check-client-final.log`：`Checking vera20k-core v0.4.7`、`Compiling vera20k v0.4.7`、`Finished dev profile … in 7m 15s`（12:04:27），无 error；仅既有警告。
- 单独 `cargo check -p vera20k-core --lib --offline`：**未完成**——排队时 `Blocking waiting for file lock on build directory`（其他 agent 的 test 构建占锁）；按 lead 要求取消以及时释放 cargo 锁给最终 test-engine。`vera20k-core` 已在通过的 client check 中作为依赖被检查，并在真实资产构建中编译链接成功；`cargo-check-core-final.log` 仅有等待锁一行。
- 本 agent 无残留 cargo/rustc/vera20k.exe 进程。

## 7. 客户端二进制中的扩展 loader 符号（非运行时 E2E）

`target\debug\vera20k.exe` ASCII 扫描：`OREO_NATIVE_EXTENSIONS` 3 次（另有 `OREO_NATIVE_EXTENSIONS_MANIFEST`、`OREO_NATIVE_EXTENSIONS_MODS_DIR`）、`ext_native`（忽略大小写）9 次、`vera20k_core::sim::ext_native` 3 次、`ext_native.rs` 4 次、`NativeExtensions` 11 次、`oreo_ext` 12 次；`ext-e2e`/`ext_coreclr` 0 次。邻近字符串含 `native extension manifest`、`native extension mods dir`、`Mods`、`has no manifests`。

但本次启动日志对 extension/native-extension **零提及**，新建 `Mods` 只有 `README.txt`，未加载任何扩展。因此只确认 loader 代码/符号已编入客户端二进制，**不声称在真实客户端帧上观测到扩展运行时 E2E**；扩展运行时 E2E 仍走独立的 `ext-e2e`/SDK 测试路径。

## 8. 边界与备注

- 本机真实 GUI 启动已通过（RTX 2060/Vulkan/2560x1440/`-WIN -NOAUDIO`/新 settings），该路径不需要 port guard。
- 未验证：音频输出（`-NOAUDIO`）、鼠标键盘输入、对局 tick/帧推进、存读档/回放/更新器流程、扩展/mod 加载、其他 GPU/后端、发布/MSI 打包。
- `cargo clean -p vera20k` 在该共享 target 中清空了全部依赖产物（3.2 GiB）；其他 agent 同时重建，属已知影响。

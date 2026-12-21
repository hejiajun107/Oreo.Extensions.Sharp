# Round 65 D6 strict 完整性闭包真机验收（2026-12-21，`d6-strict-client-r65`）

> 范围：在冻结最终 exe D（`ee5a38aa…d664f2`）的真实 muted 客户端上，**不重建源码**，验证 R64 引入的 opt-in `"integrity":"strict"` CoreCLR 运行时完整性闭包（bridge + packs + effective runtimeconfig + 每个 pack 的 deps.json + deps 列出的托管程序集）正向加载/实际扩展行为、篡改/缺失负控 fail-closed、以及 legacy manifest 兼容。仅新增脚本/manifest/artifacts/docs；未改 `Oreo/src`、C#/packs/ABI/既有脚本/评审原文；未提交（lead 统一提交）；未运行 cargo/dotnet 构建（release 构建属 `release-perf-r65`）。
>
> **状态：D6 真机 opt-in strict 闭包验证 PASS（8/8 案例，最终干净运行 8/8 PASS，exit0）；D6 整体仍 PARTIAL**：strict 仍为 opt-in（默认脚本/manifest 仍 legacy）、无用户可见预检/状态 API、app teardown 仍未调用 `shutdown_runtimes()`、base .NET runtime/hostfxr/shared framework 不在哈希闭包内（详见 §5/R66 建议）。D19 Hook 2/3 仍 OPEN，本轮未触碰。
>
> 完整证据/长文：`artifacts/d6-strict-client-r65/REPORT.md`（ignored，随 artifacts 保留）；结果 `artifacts/d6-strict-client-r65/{console.log,console-exit.txt,summary.json}`；脚本 `client-d6-strict-e2e.ps1`（新，PS5.1 兼容，sha256 `3ebbce557bd811a0755304f0664eebd092f81bd94b215f7943e31189013ab3be`）。

## 1. 固定输入（实际字节/canonical pin）

| 产物 | 字节 | SHA-256 | 说明 |
|---|---:|---|---|
| `Oreo\target\debug\vera20k.exe`（exe D） | 142,927,360 | `ee5a38aaa6e39decc12a0e86d22d632b5d67c73b4b4dd73578e95f9450d664f2` | 与 `artifacts/testflow-r64/fastloop-canonical-pack-hashes.txt` 一致；mtime 2026-12-21T19:05:52.7254033+08:00；脚本拒绝非此 hash |
| `ext-coreclr-bridge\target\release\oreo_coreclr_bridge.dll` | 199,168 | `885f740a3d9f11c9b3c5bd5b55c477979fee0a0a1d19e10b64fcd81c4c8780c8` | canonical fresh R64 release bridge |
| `Pack.CoreClr.UiOverlay` 输出 DLL | 20,480 | `e3ab58697bbcb0c64fb999f6ae21603b905231045b8e7ed868df1ac082e6dc18` | canonical `Pack.CoreClr.UiOverlay` |
| `Pack.CoreClr.ObjectExtAdvanced` 输出 DLL | 22,016 | `0c7ce868dc2bba4362a7873fc2c3cf09654d08d9941b08bcce4cdfcca178b31b` | canonical `Pack.CoreClr.ObjectExtAdvanced` |

起始仓库 root `90e3bc5` / Oreo `3ae4cfd` 均 clean；本任务未改动 Oreo 工作树。R65 新增 root `client-d6-strict-e2e.ps1`（未跟踪交 lead）与本 docs 文件。

## 2. strict 格式与实现对照（只读 `Oreo/src/sim/ext_native.rs`）

- runtime 条目新增可选 `integrity`：省略/`""`/`legacy`/`declared` = 旧规则；`strict` = 完整闭包（`parse_integrity_policy` ≈3031–3039；`manifest_paths` CoreCLR 分支 ≈3400–3456；CoreCLR 拒绝单 `sha256`）。
- `coreclr_integrity_closure`（3145–3248）校验/覆盖顺序：**bridge → 每个 declared pack → effective runtimeconfig（显式或 `packs[0].with_extension("runtimeconfig.json")`）→ 每个 pack 的 `<stem>.deps.json` → deps.json 选中 target 的 `runtime`+`runtimeTargets` 资产（按 pack 目录相对解析；与 bridge/pack 同 canonical 文件去重）**。strict 下缺任一文件/坏 JSON/逃逸路径/缺 hash 覆盖 → manifest 解析阶段（任何 DLL 加载前）报错；legacy 下这些额外项仅“声明即校验”、默认不要求。NativeAOT 的 strict 仅要求合法 `sha256`，无 runtimeconfig/deps 闭包，本次真机 strict 证据仅针对 CoreCLR。
- `load_state`（4066–4303）：先设 env 并输出 `coreclr layout=…`，逐项 `manifest sha256 verified for <display>: <sha>`；全部通过后输出 `manifest hashes verified for <bridge>: N artifact(s) (strict integrity closure: bridge + packs + runtimeconfig + deps + dependencies)`（legacy 仅 bridge+pack 时保持旧文案 `2 artifact(s) (bridge + all packs)`），然后 `loaded oreo-pack:…` 与 `native extensions preflight: P runtime(s) planned, L loaded, capabilities 0x… (active|fail-open: no runtime active)`。hash mismatch → `ERROR oreo_ext manifest sha256 mismatch for …: expected …, actual …` 并跳过该 runtime（**引擎 fail-open，坏 runtime fail-closed 不加载**）。manifest 预检错误由 `mods_dir_plan`（2903–2933）记 `ERROR oreo_ext native extension manifest <path> failed: <reason>`，plan 为空 → 不进入 `load_state`/无 preflight 行。
- 实现细节：deps 资产按 serde_json `BTreeMap` 序（ordinal）访问，日志里依赖路径为 `<pack dir>\<asset>`；本次首两轮脚本断言曾按错误顺序/斜杠拼写，实际真机日志为准已修正（非产品问题）。

## 3. 真实运行矩阵（最终干净运行）

命令（Windows PowerShell 5.1；输出见 `artifacts/d6-strict-client-r65/console.log` / `console-exit.txt`）：

```
powershell.exe -NoProfile -ExecutionPolicy Bypass -File I:\vera\client-d6-strict-e2e.ps1 -WorkDir I:\vera\artifacts\d6-strict-client-r65\work -EvidenceDir I:\vera\artifacts\d6-strict-client-r65 -ExclusiveQuietMs 8000 -ExclusiveWaitSeconds 240
```

**PASS — exit code 0, wall 146.43s (`EXIT=0 WALL=146.43s`)**。全部为 private workdir 下真实 `vera20k.exe -SPAWN -NOAUDIO`（180 ticks，`VERA20K_SPAWN_HIDDEN_WINDOW=1`、`VERA20K_SPAWN_LEAVE_AT_FRAME=180`，无 `RUST_LOG`/`OREO_NATIVE_EXTENSIONS*`/`OREO_EXT_BACKEND`/`OREO_CORECLR_*`/`OREO_HOSTFXR`/synthetic probe env；`OREO_OBJEXT_ADV_TRACE=1` 仅用于 advanced 案，`VERA20K_UI_OVERLAY_TRACE=1` 仅用于两个 overlay 案）。输入仅 `client-ui-os-input-helper.ps1` 对本进程自启隐藏 HWND 定向 `PostMessageW`（helper 静态审计无 SendInput/keybd_event/mouse_event/SetCursorPos/SetForegroundWindow/SetActiveWindow/SetFocus 等；foreground 前后不变；窗口不可见）；无 CUA/全局输入/前台激活。每个 run fail-closed 检查无 `AudioIndex: loaded`/`SFX output buffer:`/`Music track not found:`、无 panic/wgpu validation、`VERA20k shut down cleanly`、`spawn_result.json result=quit frames=180`、replay last tick 180。脚本在 launch 前/输入前/退出时若发现其他 `vera20k` 进程会中止并丢弃证据。

| # | Case | PID | Exit / frames / elapsed | Raw final state hash | Result and key actual evidence |
|---:|---|---:|---|---|---|
| 1 | `control` | 36836 | 0 / 180 / 8.9s | `1609537844765213330` | **PASS** — stock client; zero `oreo_ext`/`oreo_ext_ui` lines, zero managed overlay/probe lines; muted clean; normalized replay `a3868b53…ea707` |
| 2 | `strict-overlay` | 75976 | 0 / 180 / 8.7s | `9431057625997603756` | **PASS** — strict 7-artifact closure, 7/7 verified in order, 1 loaded active (UiOverlay backend 2); directed HWND hover/click → Toggle→Toggled clicks=1 → applied/drawn instances=22 → Tab/Escape → cleared inactive; replay-verify with manifest exit0 reproduces hash, without pack exit1 |
| 3 | `strict-objectext-advanced` | 64120 | 0 / 180 / 8.5s | `7781095272239715899` | **PASS** — strict 7-artifact closure, 7/7 verified in order, 1 loaded active (ObjectExtAdvanced backend 2, capabilities `0x000000000008cff2`); `OREO_OBJEXT_ADV_TRACE=1`: ANIM update 1153, ADV update 374, ALPHA ok 370, SURVIVOR 374, contained AlphaThrowingExt exceptions 4; replay-verify with manifest exit0 reproduces hash, without pack exit1 |
| 4 | `legacy-overlay` | 78456 | 0 / 180 / 8.5s | `9431057625997603756` | **PASS** — historical manifest (bridge+pack hashes only, no integrity): 2 verified, old summary `2 artifact(s) (bridge + all packs)`, loaded active; same overlay behavior; hash identical to strict run; replay-verify with legacy manifest exit0 reproduces hash, without pack exit1 |
| 5 | `strict-tamper-runtimeconfig` | 66132 | 0 / 180 / 8.3s | `17812223584563688518` | **PASS (expected skip)** — 2 verified then `ERROR oreo_ext manifest sha256 mismatch … runtimeconfig.json expected a21fa808… actual 3fbaa01c…`; no summary/loaded/C#/UI lines; preflight `1 planned, 0 loaded, capabilities 0x0000000000000000 (fail-open: no runtime active)`; normalized replay identical to control; raw hash is planned-but-skipped identity (not the no-manifest control hash) |
| 6 | `strict-tamper-dependency` | 75936 | 0 / 180 / 8.4s | `17812223584563688518` | **PASS (expected skip)** — 6 verified then `ERROR oreo_ext manifest sha256 mismatch … UiOverlayDemo.dll expected 59b7aa8f… actual a60b3bc3…`; no summary/loaded/C#/UI lines; fail-open preflight 0 loaded; normalized replay identical to control; same raw hash as case 5 |
| 7 | `strict-missing-hash` | 80496 | 0 / 180 / 8.5s | `1609537844765213330` | **PASS (expected reject at manifest preflight)** — 2× `ERROR oreo_ext native extension manifest … failed: manifest hashes incomplete: missing sha256 for runtimeconfig …` (Mods/mods alias); zero `coreclr layout=`/verified/summary/preflight/loaded/C#/UI lines; raw hash and normalized replay identical to control |
| 8 | `strict-missing-dependency` | 65192 | 0 / 180 / 8.3s | `1609537844765213330` | **PASS (expected reject at manifest preflight)** — 2× `ERROR oreo_ext native extension manifest … failed: integrity strict: dependency asset "UiOverlayDemo.dll" listed by … not found at …` (Mods/mods alias); zero `coreclr layout=`/verified/summary/preflight/loaded/C#/UI lines; raw hash and normalized replay identical to control |

### 3.1 正向 strict — CoreCLR UiOverlay（7 项闭包 + 真实 overlay 行为）

manifest `integrity:"strict"`（sha256 `09e45b4540f39b3fc393e85d76792d5c6ddc7617f018739de1f9293e4d5d257d`），7 个 hashes 按引擎顺序/实际日志：

| # | 产物（manifest 相对 key） | 字节 | SHA-256 |
|---:|---|---:|---|
| 1 | `bridge/oreo_coreclr_bridge.dll` | 199,168 | `885f740a3d9f11c9b3c5bd5b55c477979fee0a0a1d19e10b64fcd81c4c8780c8` |
| 2 | `packs/ui-overlay/OreoPack.CoreClr.UiOverlay.dll` | 20,480 | `e3ab58697bbcb0c64fb999f6ae21603b905231045b8e7ed868df1ac082e6dc18` |
| 3 | `packs/ui-overlay/OreoPack.CoreClr.UiOverlay.runtimeconfig.json` | 279 | `a21fa8082327a968c5f9c320a6cd9c6b068a2c9862cc717acc7ac83df8d9d3bb` |
| 4 | `packs/ui-overlay/OreoPack.CoreClr.UiOverlay.deps.json` | 1,752 | `d9769eeb09f9137a4143961375e754a14be149a57d6b73f6f90e3354c4839a67` |
| 5 | `packs/ui-overlay/Oreo.Extensions.Sdk.Raw.dll`（deps `runtime`） | 39,424 | `82220edb3c3e57440ee71deb17be6f627fae54d16676f1f0edf2bc786cdffb04` |
| 6 | `packs/ui-overlay/Oreo.Extensions.Sdk.dll`（deps `runtime`） | 162,816 | `de0eaaf8c322ccf7887276e1858c057c80bb3c5b572d53eb3589272b5b766d73` |
| 7 | `packs/ui-overlay/UiOverlayDemo.dll`（deps `runtime`） | 10,240 | `59b7aa8f753362a8472f4206e18b47b5abaa2d43e39dc44f40f5562bec62dc2a` |

实际真机日志（`logs\strict-overlay.ra2.log`）：7 条 `manifest sha256 verified for …` 顺序与上表一致；摘要 `manifest hashes verified for Mods\UiOverlay\extensions\bridge/oreo_coreclr_bridge.dll: 7 artifact(s) (strict integrity closure: bridge + packs + runtimeconfig + deps + dependencies)`；`loaded oreo-pack:OreoPack.CoreClr.UiOverlay 0.1.0 (abi 1.0, backend 2, components demo.ui.overlay@1.0.0#1)`；`native extensions preflight: 1 runtime(s) planned, 1 loaded, capabilities 0x0000000000000002 (active)`；无 `ERROR oreo_ext`。真实 C# overlay 响应定向窗口消息：`[UI-OVERLAY] register …`、hover `ui pointer hover serial=3 enter=1 x=96 y=125`、press/focus/click、`[UI-OVERLAY] toggle node=overlay.toggle from=Toggle to=Toggled clicks=1 generation=1 frame=…`、`ui overlay applied gen=1 applied=1 nodes=3 runs=4 instances=22 frame=2560x1440`、`ui overlay drawn runs=4 instances=22`、`ui key key=Tab consumed=1 focus=3`、`ui key key=Escape consumed=1 focus=none`、`ui overlay cleared gen=2 reason=inactive nodes=0`，180 帧干净退出；最终 state hash `9431057625997603756` ≠ stock control `1609537844765213330`。`--replay-verify`：带 strict manifest exit0 复现 `9431057625997603756`；不带 pack exit1（`reconstructed replay startup hash differs`）。

### 3.2 正向 strict — CoreCLR ObjectExtAdvanced（第二真实 pack；managed 回调实测）

manifest sha256 `a8d65b72565c484c378fccaf33dff6a2ccd2bcd33414d2a88990cb5b99303a66`，7 项顺序：bridge `885f…`；pack `0c7ce868…78b31b`（22,016B）；runtimeconfig `a21fa8…`（279B）；deps.json `3fac7061756b14c29b9bd600936d11337cb41a85b6169cfa89502c67f881d21f`（1,808B）；deps `runtime`：`ObjectExtAdvancedDemo.dll` `1174d4351dad437eb63804d0996b099c9b4eae12b6f57824dd35d9a9027eb7a0`（22,016B）、`Oreo.Extensions.Sdk.Raw.dll` `82220edb…`（39,424B）、`Oreo.Extensions.Sdk.dll` `de0eaaf8…`（162,816B）。

实际日志：7 条 verified 顺序同上；strict 摘要 `7 artifact(s) (strict integrity closure: …)`；`loaded oreo-pack:OreoPack.CoreClr.ObjectExtAdvanced 0.1.0 (abi 1.0, backend 2, components )`；`native extensions preflight: 1 runtime(s) planned, 1 loaded, capabilities 0x000000000008cff2 (active)`；无 `ERROR oreo_ext`。样本 pack 的 verbose trace 为 opt-in（`OREO_OBJEXT_ADV_TRACE=1`，默认 off；与 R64 `client-objext-advanced-e2e.ps1` 相同）；本次案启用后真机输出经 host log：`ANIM update` 1153 条、`ADV update` 374 条、`ALPHA ok` 370 条、`SURVIVOR` 374 条；generated relay 另记 4 条 `[OreoObjectExtension] callback failed and was contained: type='ObjectExtAdvanced.AlphaThrowingExt' …`。样例：`ANIM update handle=362 updates=1 late=0 removals=0 mood=Neutral lastMood=Neutral samples=0 faulted=False`；`ADV update handle=358 ticks=1;label=put-358;stance=Aggressive;…`；`ALPHA ok handle=358 attempts=1 mutated=1358 completed=1 recovered=True …`；`SURVIVOR handle=358 seen=1 checksum=358 removals=0 handles=358`。最终 hash `7781095272239715899` ≠ control；replay-verify 带 strict manifest exit0 复现 `7781095272239715899`，不带 pack exit1。

### 3.3 legacy manifest 兼容

同一 UiOverlay 文件/位置，历史形状 manifest（无 `integrity`，`hashes` 仅 bridge+pack；sha256 `f95afcec41ee0336e91c2930b59c1bf513d904943ea4ea3adb32439a13762414`）。实际日志只有 2 条 verified（bridge、pack），摘要精确为 `manifest hashes verified for Mods\UiOverlay\extensions\bridge/oreo_coreclr_bridge.dll: 2 artifact(s) (bridge + all packs)`，随后 loaded/preflight active。overlay 同样 Toggle→Toggled、applied/drawn 22、Tab/Escape、cleared，最终 hash `9431057625997603756` 与 strict 案完全相同；replay-verify 带 legacy manifest exit0/不带 exit1。legacy 模式下 runtimeconfig/deps/deps DLL 存在但不校验（这是旧设计；本次未宣称 legacy 能防这些文件的篡改）。

### 3.4 负控（exe D 真实客户端；全部 exit0/180 帧/clean/muted/hidden）

- **篡改 runtimeconfig（`strict-tamper-runtimeconfig`）**：先按 pristine 文件生成 strict manifest（sha `09e45b…`），再向已安装 `packs\ui-overlay\OreoPack.CoreClr.UiOverlay.runtimeconfig.json` 追加篡改文本 → expected `a21fa808…d9d3bb` / actual `3fbaa01cfae9ab131a4979f38dc6d8ed4b02d2fd7398a2147a8964dc60ce09a7`。实际日志：`coreclr layout=…`；2 条 verified（bridge、pack）；`ERROR oreo_ext manifest sha256 mismatch for Mods\UiOverlay\extensions\packs/ui-overlay\OreoPack.CoreClr.UiOverlay.runtimeconfig.json: expected a21fa808…, actual 3fbaa01c…`；此后无 verified/无摘要/无 `loaded oreo-pack`/无 `[UI-OVERLAY]`/无 oreo_ext_ui/C# 行；preflight `1 runtime(s) planned, 0 loaded, capabilities 0x0000000000000000 (fail-open: no runtime active)`。
- **篡改 deps 列出的托管 DLL（`strict-tamper-dependency`）**：向 `packs\ui-overlay\UiOverlayDemo.dll` 追加篡改文本 → expected `59b7aa8f…2dc2a` / actual `a60b3bc3ec2c7971b5deabb470c6594f53ae125e7b8606e5aced61b874c27db4`。实际日志：6 条 verified（bridge、pack、runtimeconfig、deps、Sdk.Raw、Sdk），随后 `ERROR oreo_ext manifest sha256 mismatch for Mods\UiOverlay\extensions\packs/ui-overlay\UiOverlayDemo.dll: expected 59b7aa8f…, actual a60b3bc3…`；无摘要/loaded/C#/UI 行；同一 fail-open preflight（0 loaded）。
- **篡改案 final hash 如实说明**：两个篡改案 raw final state hash 均为 `17812223584563688518`，**不等于**无 manifest 的 stock control `1609537844765213330`。与代码一致的最可能机制（未另做隔离 A/B 实验）：`load_state` 在哈希校验前已设置 `OREO_CORECLR_PACK`/`OREO_CORECLR_RUNTIMECONFIG`（`ext_native.rs:4089-4092`），planned-but-skipped 的扩展身份可能进入 replay startup hash；把 replay 的 `initial_hash`/`state_hash` 数值归零后的 normalized replay 与 stock control **逐字节相同**（sha256 `a3868b539816cc6e12b9270459daf5ca9d9e5657e508a96bd9b4913fd86ea707`），且两个篡改案 raw hash 相同 → 真实模拟轨迹为 stock、无扩展生效。脚本据实断言 normalized-replay 等价 + 两篡改案 raw hash 相等，不虚称 raw hash==control。
- **缺 hash 覆盖（`strict-missing-hash`）**：strict manifest 去掉 runtimeconfig hash 条目（manifest sha `2764e540b7a276d844695fa6f01d564aa9a9c1a3a838fcafe316b28c8f802431`，文件本身完整）。Windows 自动发现依次扫描 `Mods` 与 `mods`（同一目录的大小写别名）→ 同一预检错误各记一次，共 2 条：`ERROR oreo_ext native extension manifest Mods\UiOverlay\extensions\manifest.json failed: manifest hashes incomplete: missing sha256 for runtimeconfig Mods\UiOverlay\extensions\packs/ui-overlay/OreoPack.CoreClr.UiOverlay.runtimeconfig.json (strict integrity requires the bridge, every pack, runtimeconfig, dependency manifests and dependency assemblies to be covered)`（第二条目录前缀 `mods\…`）。无 `coreclr layout=`、0 条 verified、无摘要/loaded/preflight（plan 为空不进入 `load_state`）、无 C#/UI 行；exit0/180 帧 clean；raw final hash `1609537844765213330`（(identical to stock control raw final hash; normalized replay also matches control)），normalized replay 与 control 相同。
- **缺 deps 列出程序集（`strict-missing-dependency`）**：先生成 strict manifest（sha `09e45b4540f39b3fc393e85d76792d5c6ddc7617f018739de1f9293e4d5d257d`），再删除已安装 `packs\ui-overlay\UiOverlayDemo.dll`。实际日志同样因 Mods/mods 别名出现 2 条预检错误，每条：`ERROR oreo_ext native extension manifest Mods\UiOverlay\extensions\manifest.json failed: integrity strict: dependency asset "UiOverlayDemo.dll" listed by Mods\UiOverlay\extensions\packs/ui-overlay/OreoPack.CoreClr.UiOverlay.deps.json not found at Mods\UiOverlay\extensions\packs/ui-overlay/UiOverlayDemo.dll`；无 `coreclr layout=`、0 条 verified、无摘要/loaded/preflight、无 C#/UI 行；exit0/180 帧 clean；raw final hash `1609537844765213330`（(identical to stock control raw final hash; normalized replay also matches control)）。

**结论**：R64 loader 策略下，strict 在加载该 runtime 的 bridge/pack DLL 之前完成校验；manifest 预检错误（缺 hash/缺依赖文件）在加载前直接拒绝，hash mismatch 在验证到该产物时拒绝并跳过 runtime；两种情况均有明确 `ERROR oreo_ext` 诊断、runtime 从未加载、无 C#/UI 回调、引擎继续以 stock 模拟运行（fail-open）、无崩溃/无音频。此即 R64 实现策略，不等于整个客户端进程因篡改而中止。

## 4. 隔离与无音频/无全局输入

- 每例实际 OS 命令行（Win32_Process）含 `-SPAWN -NOAUDIO`（无 `-NOSOUND`）；hidden env=1、leave=180；无 `oreo_ext` 行（control），负控只有预期 loader 行；`VERA20K_UI_OVERLAY_TRACE=1` 仅 overlay 正向/legacy 案；`OREO_OBJEXT_ADV_TRACE=1` 仅 advanced 案。
- 全部 run：`GPU initialized:`、`CnCNet offline skirmish:`、`VERA20k shut down cleanly`；无 audio markers、无 panic/wgpu validation；foreground 不变、窗口 hidden、frames=180、replay last tick=180。
- 仅在两个 overlay 案对自启隐藏 HWND PostMessageW 定向输入；无 CUA/前台/全局键鼠。

## 5. 尝试/事故记录（保留，非产品缺陷）

| 尝试 | 证据 | 结果/原因 |
|---|---|---|
| 1 | `console-attempt1.log` / `summary-attempt1.json` | 脚本断言 FAIL；实际客户端已 strict load+Toggle 成功。harness 误以为 deps 资产按 `/` 和 Sdk→Sdk.Raw 顺序；真机日志为 Sdk.Raw→Sdk、`<pack dir>\<asset>`。修正断言。 |
| 2 | `console-attempt2.log` / `summary-attempt2.json` | control/strict-overlay PASS；advanced 因 `OREO_OBJEXT_ADV_TRACE` 默认 off 无 verbose trace 断言失败（loader 7/7 verified、loaded、preflight active、hash 改变均在）；启用 opt-in trace 后修复。 |
| 3 | `console-attempt3.log` / `summary-attempt3.json` | control/strict-overlay/advanced(default contained-only)/legacy PASS；tamper-runtimeconfig 因 harness 误要求 raw hash==control 失败；实际 loader 正确跳过，normalized replay 与 control 相同。修正负控断言。 |
| 4 | `console-attempt4.log` / `summary-attempt4.json` | 6/8 PASS；missing-hash 因 Windows Mods/mods 别名记 2 条预检错误、harness 期望 1 条失败；修正为 2 条并逐条校验。 |
| 5 | `console-attempt5-concurrent-invalid.log` / `summary-attempt5-concurrent-invalid.json` | **无效/不作证据**：与另一 agent 的真实 client 并发；control 日志字节异常、strict-overlay 窗口 visible。脚本加入 quiet guard + launch/输入前/退出时并发检测（发现别的 vera20k 即中止丢弃）；等 lead 明确 GO 后干净重跑。 |
| 6（final） | `console.log` / `console-exit.txt` / `summary.json` | PASS 8/8 — EXIT=0, wall 146.43s；见 §3。 |

## 6. 本次证明/未证明

**证明（真实 muted exe D）**：完整 strict 闭包（7 项：bridge+pack+runtimeconfig+deps.json+3 个 deps 托管 DLL）按引擎顺序验证并真实加载/执行 CoreCLR UiOverlay（真实 HWND 消息触发 Toggle→Toggled、applied/drawn 22、Tab/Escape、cleared）与 ObjectExtAdvanced（ANIM/ADV/ALPHA/SURVIVOR 回调 + 异常隔离）；replay 只在对应 pack/manifest 下复现最终 hash。篡改 runtimeconfig、篡改 deps 列出的托管 DLL、strict manifest 缺 hash、缺 deps 列出文件四种负控均在 runtime 激活前被拒并有预期诊断，模拟轨迹与 stock 一致，无崩溃/无音频；legacy 旧 manifest 仍按旧日志/旧语义加载并与 strict 同 hash。

**未宣称**：strict 仍 opt-in；默认/canonical 脚本未切 strict；未做多 pack strict 真机（R64 `ext_probe` strict-dist 多 pack 为独立证据）；未对 bridge/pack DLL/deps.json/SDK 每个产物逐一做真机篡改（已覆盖 runtimeconfig、deps 资产、缺 hash 覆盖、缺文件、闭包发现各阶段）；NativeAOT strict 无新真机（本次只验证 CoreCLR 闭包）；无用户可见状态/HUD、无热重载、无 teardown `shutdown_runtimes()` 调用、无 base runtime/hostfxr 哈希；仅 180 ticks，无长局/存读档/联机。

## 7. 缺口评估与最小安全下一步（本轮未改生产）

1. **strict 仅 opt-in / 默认 legacy**：`parse_integrity_policy`（ext_native.rs:3031–3039）、`manifest_paths`（3434–3441）；既有真机脚本仍只 stage bridge+pack hashes（`client-probe-e2e.ps1:387-397`、`client-ui-e2e.ps1:657-670`、`client-ui-os-input-e2e.ps1:356-364`），忽略的 dist manifest 亦 legacy。最小下一步：保持 loader 默认兼容；把 canonical staging/`build-and-test.ps1` dist 生成切为 strict 全闭包（可复用本脚本/ R64 `make-strict-manifest.ps1` 逻辑或 `ext_probe --print-closure`）；对仅 bridge+pack 的 CoreCLR manifest 发 `WARN oreo_ext` 或状态 flag；同步更新各脚本 pinned 摘要断言。风险：直接在 loader 把默认改 strict 会破坏第三方旧 manifest 与大量 E2E pin；先迁移生成器/scaffold，新增 warning/“strict-if-supported”策略须覆盖全部 legacy 形状测试。
2. **无用户可见预检/状态 API**：结果仅 `load_state` INFO（`4171-4198` 摘要、`4283-4298` preflight）与 `mods_dir_plan`（`2918-2927`）ERROR 日志；静态 `STATE` 私有，`has_loaded_runtime`（3677）/`state_bytes`（3729）很薄，无 HUD/菜单/诊断面显示“pack X 被跳过：hash mismatch/缺产物”。最小下一步：加只读 additive `pub fn preflight_status()` 快照（planned/loaded runtime id、strict 标志、capability mask、每 runtime 失败阶段/原因/产物路径、manifest error），由 `load_state`/`enabled_paths` 填充，不改变加载顺序/ABI；经 app 诊断日志/设置页或错误提示暴露；单测成功/mismatch/manifest error/legacy；真机断言状态日志/UI。风险低（纯观测）；不要未经评审加 HostApi export/ABI，静态状态单测勿触碰全局 `STATE`。
3. **app teardown 未调用 `shutdown_runtimes()`**：API 已存在（ext_native.rs:3627；latch+逐 runtime Drop 调可选 `oreo_ext_shutdown` 一次），唯二调用点是 env-gated 测试（12263/12289）；`entry.rs:380-397` 事件循环→`finish_spawn_launch()`→`finish_run()`→`VERA20k shut down cleanly`，未调用；正常退出靠 OS 回收进程静态 `STATE`。最小下一步（R66，需新 exe+全量重验）：在 `entry.rs` 的 `app.finish_run()?` 之后、clean 日志之前调用一次 `crate::sim::ext_native::shutdown_runtimes()`，记 INFO 卸载计数；panic 路径（385-391）可明确跳过或 replay 保存后再调；保证不在 hook dispatch 内调用（API 已拒绝 `STATE_DEPTH>0`）。测试：entry/shutdown 单测 + 真机 muted run 断言计数行、无 `oreo_ext` 错误/拒绝、replay 与 exit code 不变。风险：过早调用会使后续 frame_end/UI hook inert（one-way latch）；worker dispatch 中调用会被拒并记 ERROR；仅作 teardown 调用，不做 per-scenario unload。
4. **base runtime/hostfxr/shared framework 未哈希**：闭包止于 bridge/packs/runtimeconfig/deps.json/deps 托管 runtime 资产（3145–3248）；`bundled_coreclr_runtime`（3502–3535）只定位 `runtime/host/fxr/<ver>/hostfxr.dll` 并设置 `DOTNET_ROOT`/`OREO_HOSTFXR`（4080–4085）；framework-dependent 布局由 bridge 在 `DOTNET_ROOT`/Program Files 解析 hostfxr。shared .NET runtime/hostfxr/hostpolicy、PDB、`additionalProbingPaths`/NuGet fallback、native/resources 表、env 覆盖不在 strict 内。最小下一步：文档明确信任边界为 “pack closure, not .NET runtime integrity”；可对 bundled/self-contained 布局加 additive manifest 字段 pin hostfxr/shared-framework 版本或 SHA-256（仅 bundled 或显式 pin，按需），并把解析到的 hostfxr 路径/版本记入 preflight status；不要每次启动哈希整个 shared framework（昂贵/版本脆弱），高保证发布可离线签入 bundle manifest。风险：只 pin 系统 .NET 版本可能被补丁升级破坏；不声明完整供应链完整性。
5. **其他残余**：strict 仅 CoreCLR；单 runtime mismatch 只跳过该 runtime（引擎 fail-open），同 plan 中后续合法 runtime 仍可加载；`OREO_CORECLR_PACK`/`OREO_CORECLR_RUNTIMECONFIG` 在验证前设置且跳过时保留（见 §3.4 startup identity 现象，清理 env 属行为变化需评估）；无热重载/卸载重载；Windows `Mods`/`mods` 别名可重复记 parse-error；真机多 pack strict、NativeAOT strict 边界、长局/soak 未覆盖；D19 Hook2/3 维持 R64 OPEN/PARTIAL。建议 R66 顺序：只读状态 API → teardown 调用 → canonical 脚本/生成器 strict 化 → runtime 信任根 pin。

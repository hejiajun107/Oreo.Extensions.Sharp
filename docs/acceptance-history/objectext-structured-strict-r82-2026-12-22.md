# Round 82 — `Pack.ObjectExtStructured` CoreCLR 严格完整性闭包真机证明（debug G + release R72，2026-12-22）

> 角色/任务：`d6-strict-client-r65` R82（lead 03:58 指派；独占 muted 真机启动锁）。R80 已证明 CoreCLR ObjectExtStructured 真机加载/STRUCT trace，但只用了 legacy 非 strict manifest（hash 仅 bridge+pack）。R82 为第三个 CoreCLR pack 补齐 **D6 strict 完整闭包** 真机证据：正向 strict 7/7 verified、真实加载 backend2/caps `c0f2`、378 STRUCT（trace sha 与 R80/R77 相同）、mod hash `5198962761967784482`、strict manifest replay-verify；以及 tamper dependency/runtimeconfig、缺 hash、缺依赖文件在 debug G 与 release R72 上 fail-closed。**未改 Oreo/exe/C#/packs；未 rebuild/publish/cargo/dotnet；未提交。** 仅新增 root `client-objext-structured-strict-e2e.ps1` 与本 tracked 文档；原 `client-d6-strict-e2e.ps1`、`client-objext-structured-e2e.ps1` 未动。证据：gitignored `artifacts/round82/structured-strict/**`；长报告 `artifacts/round82/structured-strict/REPORT.md`。
>
> **结果：12/12 PASS，`EXIT=0`，wall `202.54s`（04:02:39→04:06:02 +08），单次尝试，foreground retries=0。Launch lock FREE：04:06:19/04:06:42 无 `vera20k`；未再启动。** 未发现 strict 加载缺陷。

## 1. 冻结输入与 R79 CoreCLR 输出（实际字节，全部脚本 pin 并在运行前校验）

| 产物 | 字节 | mtime (+08) | SHA-256 |
|---|---:|---|---|
| debug exe G `Oreo\target\debug\vera20k.exe` | 142,935,552 | 01:43:57.204611 | `09d11c8d76189f1c4a0f3c9c957083a4f7627601605a6c05f8c6998ea6ea2f13` |
| release exe R72 `Oreo\target\release\vera20k.exe` | 132,890,624 | 02:15:20.860947 | `413f9860b426dc46fe2c17a9e79bb3efc231f3a6d4981b1ec21962bf3de09402` |
| `ext-coreclr-bridge\target\release\oreo_coreclr_bridge.dll` | 199,168 | 2026-12-21 18:57:02 | `885f740a3d9f11c9b3c5bd5b55c477979fee0a0a1d19e10b64fcd81c4c8780c8` |
| `…\Pack.CoreClr.ObjectExtStructured\bin\Release\net10.0\OreoPack.CoreClr.ObjectExtStructured.dll` | 21,504 | 03:43:25 | `a1e1bf3cec5c757f811d4fcff2a8f25b6ea251b358e24ef9ea357fd345adeb49` |
| `…\ObjectExtStructuredDemo.dll` | 24,576 | 03:43:25 | `da7253f01e820f8da7f0c61ebe392b6f2a5de55b1c7da43fba1664fba8a7c004` |
| `…\Oreo.Extensions.Sdk.dll` | 162,816 | 03:43:24 | `74470b8ece2294ed42f9e3a97611a35656bed7bbece4cd237efdf111306b2185` |
| `…\Oreo.Extensions.Sdk.Raw.dll` | 39,424 | 03:43:23 | `374d7498e268878f36ef9a8f6f52d0a323c715bd275939452f100daf5ec3c02e` |
| `…\OreoPack.CoreClr.ObjectExtStructured.runtimeconfig.json` | 279 | 2026-12-21 18:09:31 | `a21fa8082327a968c5f9c320a6cd9c6b068a2c9862cc717acc7ac83df8d9d3bb` |
| `…\OreoPack.CoreClr.ObjectExtStructured.deps.json` | 1,822 | 2026-12-21 18:43:17 | `590dbfadbf331853a07f4ee9204e6e3964e864500665f5a7971a2997ccd530e8` |

R79 输出目录含 PDB 副本；PDB 不在 D6 闭包（只覆盖 deps `runtime` 资产），同既有边界。R80 legacy manifest `38dcb401…` 仅 hash bridge+pack（2 artifacts），其 CoreCLR 真机证据保留在 `artifacts/round80/structured-coreclr/**`；R82 不替代也不修改 R80 记录。

## 2. 新脚本与 strict manifest

- 新 tracked root 脚本 **`client-objext-structured-strict-e2e.ps1`**：91,325 B，SHA-256 `143fe2483ae70c38ef3a95e3b68a6a8014c49b0601717316ef1699025f48c202`，PowerShell 5.1 parse OK。复用已验证的 D6 runner 函数（auto-discovery staging、strict closure 计算/逐项 pin、`Read-RunEvidence`、`Assert-StrictPositive`、foreground 变更重试、replay-verify）；新增 ObjectExtStructured R82 主流程；不改/不调用现有 D6 suite，不改 R80 脚本。
- 每例独立 private workdir，`spawn.ini` 与 R80 相同（`Name=OreoClientE2E`、Seed `-2147483648`、2 人 generated map `66e4edc6…2e0f`），`VERA.INI` `[Intro] Play=no`；auto-discovery `Mods\ObjectExtStructured\extensions\`：bridge 从 `ext-coreclr-bridge\target\release` 复制，`packs\ObjectExtStructured\` 为当前 `Pack.CoreClr.ObjectExtStructured\bin\Release\net10.0` 全部文件。GUI 启动无 `OREO_NATIVE_EXTENSIONS*`/`OREO_EXT_BACKEND`/`OREO_CORECLR_*`/`OREO_HOSTFXR`；**全部 12 次 GUI 运行均设 `OREO_OBJEXT_STRUCTURED_TRACE=1`**（含 control/负控，故“零 STRUCT”有意义）；replay-verify CLI 清除该 env。真实 `-SPAWN -NOAUDIO`、hidden、180 ticks；音频 marker/panic/wgpu validation/hidden/foreground/命令行为 fail-closed 校验；非 d6 的 `vera20k` 并发检测。
- Strict manifest：`schema=1`, `id=com.example.oreo-samples.objectextstructured.r82.coreclr.strict`, `components=[]`, `trust="trusted"`, `runtimes.coreclr={ kind:"coreclr", bridge:"bridge/oreo_coreclr_bridge.dll", packs:["packs/ObjectExtStructured/OreoPack.CoreClr.ObjectExtStructured.dll"], runtimeconfig:"packs/ObjectExtStructured/OreoPack.CoreClr.ObjectExtStructured.runtimeconfig.json", integrity:"strict", hashes:{7 entries} }`。正向与两 tamper 案 manifest 文件 sha256 **`497e238101cc84c95efbfd58558ff619df657c99d7dd5a96e4a6c4cb6af0fed2`**；missing-hash manifest（删 rc hash）sha256 `b5bba320656853244fa98cd7f75d3098e5c7f9492deafada9da93d668e0aa9fc`；missing-dependency 先写 `497e2381…` 再删除已安装 Demo。

**闭包/引擎实际验证顺序（7 项）**：

| # | hash key（manifest 相对） | 字节 | SHA-256 |
|---:|---|---:|---|
| 1 | `bridge/oreo_coreclr_bridge.dll` | 199,168 | `885f740a3d9f11c9b3c5bd5b55c477979fee0a0a1d19e10b64fcd81c4c8780c8` |
| 2 | `packs/ObjectExtStructured/OreoPack.CoreClr.ObjectExtStructured.dll` | 21,504 | `a1e1bf3cec5c757f811d4fcff2a8f25b6ea251b358e24ef9ea357fd345adeb49` |
| 3 | `packs/ObjectExtStructured/OreoPack.CoreClr.ObjectExtStructured.runtimeconfig.json` | 279 | `a21fa8082327a968c5f9c320a6cd9c6b068a2c9862cc717acc7ac83df8d9d3bb` |
| 4 | `packs/ObjectExtStructured/OreoPack.CoreClr.ObjectExtStructured.deps.json` | 1,822 | `590dbfadbf331853a07f4ee9204e6e3964e864500665f5a7971a2997ccd530e8` |
| 5 | `packs/ObjectExtStructured/ObjectExtStructuredDemo.dll`（deps runtime） | 24,576 | `da7253f01e820f8da7f0c61ebe392b6f2a5de55b1c7da43fba1664fba8a7c004` |
| 6 | `packs/ObjectExtStructured/Oreo.Extensions.Sdk.Raw.dll`（deps runtime） | 39,424 | `374d7498e268878f36ef9a8f6f52d0a323c715bd275939452f100daf5ec3c02e` |
| 7 | `packs/ObjectExtStructured/Oreo.Extensions.Sdk.dll`（deps runtime） | 162,816 | `74470b8ece2294ed42f9e3a97611a35656bed7bbece4cd237efdf111306b2185` |

Deps 资产按 ordinal BTreeMap：`ObjectExtStructuredDemo/1.0.0` 先（`Obj…`），`Oreo.Extensions.Sdk.Raw/1.0.0` 先于 `Oreo.Extensions.Sdk/1.0.0`（`.` < `/`），pack 自身去重；日志显示依赖路径为 `<pack dir>\<asset>`，manifest key 用 `/`。脚本对闭包顺序/每条 hash 先做 pin 断言，再以真实客户端逐条 verified 日志断言。

## 3. 最终运行（12/12 PASS）

```
powershell.exe -NoProfile -ExecutionPolicy Bypass -File I:\vera\client-objext-structured-strict-e2e.ps1 -WorkDir I:\vera\artifacts\round82\structured-strict\work -EvidenceDir I:\vera\artifacts\round82\structured-strict -ExclusiveQuietMs 8000 -ExclusiveWaitSeconds 120 -ForegroundAttempts 3
```

实际：04:02:39 启动（此前无 `vera20k`）；**`EXIT=0 WALL=202.54s`**，04:06:02 完成；`summary.json` `ok=true`、12/12、`foregroundRetries=[]`；04:06:19/04:06:42 无 `vera20k`。全部 exit0/180 帧/clean/hidden/muted、无音频 marker/panic/wgpu validation、foreground 不变（无需重试）；所有 run normalized replay 均为 **`30f0d405fc53df6feae6654a9a3a34660a764401ee78b099614d57c83cb3603f`**；control replay `b3f74078…c3e6`、mod replay `ccbd0eb4…d240`、tamper replay `b590a7b6…7703`。

| Exe | 案例 | PID | 用时 | raw final hash | entry shutdown / oreo_ext shutdown | 结果要点 |
|---|---|---:|---:|---|---|---|
| debug G | control | 49468 | 8.1s | `10455157698139575519` | 0 / 无 | PASS：零 STRUCT/`oreo_ext`/`oreo_ext_ui`；trace env 无 pack 时惰性；hash=pinned control |
| debug G | strict-trace | 25928 | 8.1s | `5198962761967784482` | 1 / `native extensions shutdown: 1 runtime(s) unloaded` | PASS：7/7 strict verified、loaded backend2 caps `c0f2` active、378 STRUCT、replay with-ext exit0 复现 hash / noext exit1 |
| debug G | strict-tamper-demo | 66712 | 8.0s | `12443261012081617246` | 0 / 无 | PASS（预期跳过）：4 verified 后 ERROR mismatch Demo `da7253f0…`→`e476da92…`；fail-open 0 loaded；无 C#/STRUCT；normalized==control |
| debug G | strict-tamper-runtimeconfig | 80056 | 8.1s | `12443261012081617246` | 0 / 无 | PASS（预期跳过）：2 verified 后 ERROR mismatch rc `a21fa808…`→`5fa11acb…`；fail-open 0 loaded；无 C#/STRUCT；normalized==control |
| debug G | strict-missing-hash | 78472 | 8.0s | `10455157698139575519` | 0 / 无 | PASS（manifest 预检拒绝）：2× ERROR `manifest hashes incomplete…`（Mods/mods）；零 layout/verified/summary/preflight/loaded/C#/STRUCT；raw==control |
| debug G | strict-missing-dependency | 71408 | 8.0s | `10455157698139575519` | 0 / 无 | PASS（manifest 预检拒绝）：2× ERROR `integrity strict: dependency asset "ObjectExtStructuredDemo.dll" … not found…`；零 layout/verified/preflight/loaded/C#/STRUCT；raw==control |
| release R72 | control | 54724 | 7.2s | `10455157698139575519` | 0 / 无 | PASS：零 STRUCT/`oreo_ext`/`oreo_ext_ui`；hash=pinned control |
| release R72 | strict-trace | 73884 | 7.3s | `5198962761967784482` | 1 / `native extensions shutdown: 1 runtime(s) unloaded` | PASS：7/7 strict verified、loaded backend2 caps `c0f2` active、378 STRUCT、replay with-ext exit0 复现 hash / noext exit1 |
| release R72 | strict-tamper-demo | 73388 | 7.2s | `12443261012081617246` | 0 / 无 | PASS（预期跳过）：4 verified 后 ERROR mismatch Demo `da7253f0…`→`6831dab1…`；fail-open 0 loaded；无 C#/STRUCT；normalized==control |
| release R72 | strict-tamper-runtimeconfig | 76740 | 7.2s | `12443261012081617246` | 0 / 无 | PASS（预期跳过）：2 verified 后 ERROR mismatch rc `a21fa808…`→`46166657…`；fail-open 0 loaded；无 C#/STRUCT；normalized==control |
| release R72 | strict-missing-hash | 65404 | 7.4s | `10455157698139575519` | 0 / 无 | PASS（manifest 预检拒绝）：2× ERROR `manifest hashes incomplete…`；零 layout/verified/summary/preflight/loaded/C#/STRUCT；raw==control |
| release R72 | strict-missing-dependency | 25884 | 7.2s | `10455157698139575519` | 0 / 无 | PASS（manifest 预检拒绝）：2× ERROR `integrity strict: dependency asset "ObjectExtStructuredDemo.dll" … not found…`；零 layout/verified/preflight/loaded/C#/STRUCT；raw==control |

### 3.1 正向 strict 实际日志（G 与 R72 同形）

`logs\debug-G-strict-trace.ra2.log` / `logs\release-R72-strict-trace.ra2.log` 实测：

```
INFO oreo_ext] coreclr layout=framework-dependent packs=Mods\ObjectExtStructured\extensions\packs/ObjectExtStructured/OreoPack.CoreClr.ObjectExtStructured.dll runtimeconfig=Mods\ObjectExtStructured\extensions\packs/ObjectExtStructured/OreoPack.CoreClr.ObjectExtStructured.runtimeconfig.json
INFO oreo_ext] manifest sha256 verified for Mods\ObjectExtStructured\extensions\bridge/oreo_coreclr_bridge.dll: 885f740a…0c8
INFO oreo_ext] manifest sha256 verified for …\packs/ObjectExtStructured/OreoPack.CoreClr.ObjectExtStructured.dll: a1e1bf3c…eb49
INFO oreo_ext] manifest sha256 verified for …\packs/ObjectExtStructured/OreoPack.CoreClr.ObjectExtStructured.runtimeconfig.json: a21fa808…d9d3bb
INFO oreo_ext] manifest sha256 verified for …\packs/ObjectExtStructured/OreoPack.CoreClr.ObjectExtStructured.deps.json: 590dbfad…30e8
INFO oreo_ext] manifest sha256 verified for …\packs/ObjectExtStructured/ObjectExtStructuredDemo.dll: da7253f0…a7c004
INFO oreo_ext] manifest sha256 verified for …\packs/ObjectExtStructured/Oreo.Extensions.Sdk.Raw.dll: 374d7498…c02e
INFO oreo_ext] manifest sha256 verified for …\packs/ObjectExtStructured/Oreo.Extensions.Sdk.dll: 74470b8e…2185
INFO oreo_ext] manifest hashes verified for Mods\ObjectExtStructured\extensions\bridge/oreo_coreclr_bridge.dll: 7 artifact(s) (strict integrity closure: bridge + packs + runtimeconfig + deps + dependencies)
INFO oreo_ext] loaded oreo-pack:OreoPack.CoreClr.ObjectExtStructured 0.1.0 (abi 1.0, backend 2, components )
INFO oreo_ext] native extensions preflight: 1 runtime(s) planned, 1 loaded, capabilities 0x000000000000c0f2 (active)
… 378 STRUCT lines …
INFO oreo_ext] native extensions shutdown: 1 runtime(s) unloaded
INFO vera20k::entry] VERA20k extension runtimes shut down: 1
INFO vera20k::entry] VERA20k shut down cleanly
```

无 `ERROR oreo_ext`/mismatch/failed/contained failure/panic；entry shutdown 恰一次且在 clean 之前；control/4 负控均 entry `VERA20k extension runtimes shut down: 0` 且无 `oreo_ext` shutdown 行。

### 3.2 STRUCT trace（两 exe 相同）

`OREO_OBJEXT_STRUCTURED_TRACE=1` 仅 GUI 运行环境；replay CLI 清除。两正向 run 各 **378** 条 STRUCT = **4 put + 374 update**，无其他形状；handles `358:11 [1..11]`、`359:181 [1..181]`、`360:27 [1..27]`、`381:155 [1..155]`，每 handle update ticks 连续 1..N。抽取的 message-only trace `work\<target>\strict-trace\trace-struct.txt` 各 **5,813,085 B**，SHA-256 **`eb496f684aa96daeeaa284ef9c21094ed84d902fab9e9aedf56dc8be6dd2b9bb`**（G 与 R72 相同，且与 R80/R77 pin 相同）。样例：`STRUCT put handle=358 ticks=0;lane=1;pos=458,-408;loadout=lane=2,ammo=1358,ready=1,anchor=7,8,opt=42,callsign=put-358,checks=[-9223372036854775808,0,9223372036854775807],marks={a=1,b=2,c=3},mags=[1,2,3];payload=flags=3,seed=366449585547921738`；`STRUCT update handle=358 ticks=1;lane=255;pos=-2147483648,2147483647;loadout=lane=254,ammo=65535,ready=0,anchor=-2147483648,2147483647,opt=-42,callsign=üñíçødé-漢字-😀,checks=[],marks={=0,a=1,m=13,z=26},mags=[65535,0,7];payload=flags=2147483653`；`STRUCT update handle=359 ticks=4;lane=1;pos=300,-300;…callsign=tick4-😀…drift=C0934A0000000000;…`。Control（同设 trace env）：零 STRUCT；负控：零 STRUCT、零 `[OreoObjectExtension]`/contained 行。

Mod final state hash 两 exe 均 `5198962761967784482`（pinned；control `10455157698139575519`）；strict manifest replay-verify：G with-ext exit0 `5198962761967784482`（1.04s）/noext exit1（0.64s）；R72 with-ext exit0 `5198962761967784482`（0.78s）/noext exit1（0.52s）。

### 3.3 负控实测（G 与 R72 各四类）

- tamper Demo：`ObjectExtStructuredDemo.dll` 原 `da7253f0…`；G actual `e476da920404dee1c7fcd9099159a24a98936b9dc660832a31cc0ef79ebb7c64`，R72 actual `6831dab16fffb2a522916aa27af0227cc7796fe470098a05622711d8af4ef686`；4 条 verified（bridge/pack/rc/deps）后 `ERROR oreo_ext manifest sha256 mismatch for Mods\ObjectExtStructured\extensions\packs/ObjectExtStructured/ObjectExtStructuredDemo.dll: expected da7253f0…, actual …`；fail-open preflight 0 loaded caps `0x0000000000000000`；entry 0；无 C#/STRUCT。
- tamper runtimeconfig：原 `a21fa808…`；G actual `5fa11acb77d7ed178ab9b27579a7b5261bd2f5330f46308534a719cc9010d354`，R72 actual `46166657fc4c41d1522b8a05099bc82c478a46ae0395e9ac6cfdc168ecf76791`；2 条 verified（bridge/pack）后 mismatch at `…runtimeconfig.json`；fail-open 0 loaded；entry 0；无 C#/STRUCT。
- missing-hash：manifest `b5bba320…`（去 rc hash）；G/R72 各 2 条（Mods/mods 别名）`ERROR native extension manifest … failed: manifest hashes incomplete: missing sha256 for runtimeconfig …OreoPack.CoreClr.ObjectExtStructured.runtimeconfig.json (strict integrity requires the bridge, every pack, runtimeconfig, dependency manifests and dependency assemblies to be covered)`；零 layout/verified/summary/preflight/loaded/C#/STRUCT；entry 0；raw hash == control，normalized==control。
- missing-dependency：manifest `497e2381…` 后删除 Demo；G/R72 各 2 条 `ERROR native extension manifest … failed: integrity strict: dependency asset "ObjectExtStructuredDemo.dll" listed by Mods\ObjectExtStructured\extensions\packs/ObjectExtStructured/OreoPack.CoreClr.ObjectExtStructured.deps.json not found at Mods\ObjectExtStructured\extensions\packs/ObjectExtStructured/ObjectExtStructuredDemo.dll`（第二条 `mods\…`）；零 layout/verified/summary/preflight/loaded/C#/STRUCT；entry 0；raw hash == control，normalized==control。

**Tamper raw hash 如实说明**：tamper 两案 raw final hash `12443261012081617246` 是 planned-but-skipped 启动身份，**不等于** control `10455157698139575519`，也不等于 mod `5198962761967784482`；四案 normalized replay 均与 control 逐字节相同 `30f0d405…b3603f`；无 managed 代码/STRUCT 执行；脚本断言 normalized==control、raw!=mod、missing raw==control、同 exe 两 tamper raw 相等。与 R65/R71 观察一致（`load_state` 验证前设 `OREO_CORECLR_PACK`/`OREO_CORECLR_RUNTIMECONFIG`，最可能机制；未另做 A/B 隔离）。

## 4. 结论与诚实边界

- **结论：PASS。** ObjectExtStructured 是 R71/R66 之后剩余的唯一 CoreCLR 扩展 pack；R82 在 debug G 与 release R72 上补齐 strict 7/7 闭包真机证明、真实 trace/hash/replay 与四类 fail-closed 负控。至此本 workspace 三个 CoreCLR pack（UiOverlay、ObjectExtAdvanced、ObjectExtStructured）均有 opt-in strict 真机证据。未发现 strict 加载缺陷；12/12 首轮通过，无失败尝试/无重试。
- **边界**：strict 仍 opt-in（仅本 R82 脚本 stage strict；R80 `client-objext-structured-e2e.ps1` 等 canonical 脚本仍 legacy 2 hash）；trace 是样本自身 `Describe()` 诊断（与 R77/R80 相同，不是独立 byte oracle；trace 文本 sha 与 R80/R77 一致）；PDB/非 deps 文件及 base .NET runtime/hostfxr/shared framework 不在 D6 闭包；单 pack/单 Techno/180 ticks/generated offline map；无 save/load、LAN/多端、Anim/Bullet、UI、长局/soak、early Err/panic teardown 触发；无 rebuild/publish/cargo/dotnet/Oreo 改动；无 commit。
- 证据：`artifacts/round82/structured-strict/{console.log,console-exit.txt,summary.json,staging-preview.json,logs\*.ra2.log(12),work\**}`；长报告 `artifacts/round82/structured-strict/REPORT.md`。04:06:19/04:06:42 无 `vera20k` 运行，**launch lock FREE**。


## QA R82 独立签字（`artifacts/qa-r82/REPORT.md`）
- **ACCEPT / SIGNOFF；无 Major/夸大**。QA 核验 script 91,325B sha `143fe248…8c202`；strict manifest 497e2381… 7 hashes 与 R79 closure实际 hashes 一致（bridge885f740a/packa1e1bf3c/rc a21fa808/deps590dbfad/Demo da7253f0/Raw374d7498/Sdk74470b8e）；G/R72 positives 原始日志 7 条 verified 按序 + `7 artifact(s) (strict integrity closure: bridge + packs + runtimeconfig + deps + dependencies)` + backend2 + caps c0f2 + unload1/entry1 + trace378（5,813,085B eb496f68…）+ hash5198962761967784482；controls hash10455157698139575519 zero ext；tamper-demo 4 verified→mismatch（G e476da92…/R72 6831dab1…）fail-open0 loaded normalized==control raw12443261012081617246 planned-skipped；tamper-rc 2 verified→mismatch（5fa11acb…/46166657…）failopen0 normalized==control；missing-hash manifest b5bba320… 2 preflight ERROR zero；missing-dep 2 preflight ERROR zero；12/12 exit0/180/clean/audio0/expected errors only negatives；normalized all `30f0d405…3603f` equal control；G/R72 replay strict exit0复现 mod hash/noext exit1；无 banned input/foreground APIs、foreground unchanged。**边界：strict仍opt-in only，D6仍PARTIAL；R82只给R79 CoreCLR structured新包加strict证据，不升级R80 legacy、不使strict default、无status API/base runtime/hostfxr/PDB closure；trace sample diagnostic非独立byte oracle；单Techno/180tick；无save/Anim/Bullet/LAN/UI/hardware/perf；新第三脚本重复harness逻辑为Nit，旧脚本未改。** D21/save/WOL/D19/D1D12/app68/D4 unchanged。

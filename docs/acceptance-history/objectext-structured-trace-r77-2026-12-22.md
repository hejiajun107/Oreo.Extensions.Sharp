# Round 77 — `Pack.ObjectExtStructured` opt-in diagnostic STRUCT trace in the real client

Date: 2026-12-22 03:28–03:38 +08 (Asia/Shanghai)
Scope owner: `objext-r64` (Round 77 task from lead; exclusive muted real-client launch lock).
No commits. No Oreo/src edits, no exe/release rebuild, no cargo, no build-and-test/test-engine changes, no other packs published. Source edit is limited to one default-off trace initializer in `extensions/samples/ObjectExtStructuredDemo/StructuredStateExt.cs`; only `Pack.ObjectExtStructured` NativeAOT was republished (via the existing `dotnet publish` command). Tracked updates: that one sample file, `client-objext-structured-e2e.ps1`, this document + addendum to the Round 76 doc; evidence under gitignored `artifacts/round77/structured-trace/**`. Round 76 evidence under `artifacts/round76/structured-e2e/**` is preserved untouched (126 files / 8,653,010 B; its staged pack copy remains the old `944bed2c…`).

## 1. Result

**PASS — opt-in real-client structured trace now proven on frozen debug G and release R72; default-off negative control proves the switch is inert.**

- `StructuredStateExt.TraceEnabled` now initializes exactly like Round 64 `ObjectExtAdvancedDemo`: `public static bool TraceEnabled = Environment.GetEnvironmentVariable("OREO_OBJEXT_STRUCTURED_TRACE") == "1";`. No `[OreoExtensionInitializer]` attribute/module-initializer mechanism exists in this SDK/generator (grep across `extensions/` and `Oreo/src`); the existing Advanced static-field initializer pattern was used verbatim and evaluated once per runtime. Default absent / any value other than `1` leaves `TraceEnabled=false`.
- **Pack supersession:** old canonical `944bed2c76777f4c9e960d666ec9ea6cd62ad06a1118a50a39b6ff3e56cc4c06` (1,413,632 B @2026-12-21 23:12:13) is replaced by **R77 canonical `bb14268b93dff74f76c27ceb3fc6d87faa107dfd8a07fbbc61833b08ac1d5030`, 1,433,600 B @2026-12-22 03:28:54** at `extensions\samples\Pack.ObjectExtStructured\bin\Release\net10.0\win-x64\publish\OreoPack.ObjectExtStructured.dll`. The script pin defaults to `bb14268b…5030`; R77 hash supersedes R71/R76.
- **Four real-client runs, all exit 0 (180 ticks, hidden muted `-SPAWN -NOAUDIO`, same deterministic generated map `66e4edc6…2e0f`, control + mod1 + independent mod2 each):**

| Run | Exe | Env for GUI runs | Control hash | Mod1 / Mod2 hash | STRUCT lines control / mod1 / mod2 | Replay-verify |
|---|---|---|---|---|---|---|
| debug-trace | debug G `09d11c8d…6ea2f13` | `OREO_OBJEXT_STRUCTURED_TRACE=1` | `10455157698139575519` | `5198962761967784482` / `5198962761967784482` | **0 / 378 / 378** (4 put + 374 update each mod) | 6/6 expected |
| release-trace | release R72 `413f9860…de09402` | `OREO_OBJEXT_STRUCTURED_TRACE=1` | `10455157698139575519` | `5198962761967784482` / `5198962761967784482` | **0 / 378 / 378** (4 put + 374 update each mod) | 6/6 expected |
| debug-default | debug G | cleared/unset | `10455157698139575519` | `5198962761967784482` / `5198962761967784482` | **0 / 0 / 0** | 6/6 expected |
| release-default | release R72 | cleared/unset | `10455157698139575519` | `5198962761967784482` / `5198962761967784482` | **0 / 0 / 0** | 6/6 expected |

- State/replay hashes are unchanged from R76 and identical across trace/default modes and both exes: control replay sha `b3f74078734463b68584771cfd3814e276dfbad53413c2fb08286067f9fac3e6`; mod1/mod2 replay sha `ccbd0eb4b200ff27022834c7af6bf11c02cbd94fa89813ef2f35e2b8cf92d240` (byte-identical). Control vs mod final hash differs; sampled tick180 state hash differs control vs mod 1/1; mod1 vs mod2 identical 0 diffs. Replay-verify on every run: `control-noext` exit0 reproduces `10455157698139575519`; `control-with-ext` exit1 (`reconstructed replay startup hash differs: recorded 0x10d6eb7d247cd02c, reconstructed 0x3fe9f5024d3e0f48`); `mod-with-ext`/`mod2-with-ext` exit0 reproduce `5198962761967784482`; `mod-noext`/`mod2-noext` exit1 (reverse mismatch). No errors, audio markers, panics, contained failures or `ERROR oreo_ext`; manifest sha verified, loaded backend 1 zero components, preflight `1 planned, 1 loaded, capabilities 0x000000000000c0f2 (active)`, shutdown `1 runtime(s) unloaded`, clean shutdown.

## 2. Opt-in trace evidence (trace-mode runs)

`OREO_OBJEXT_STRUCTURED_TRACE=1` was set for the three GUI runs only and cleared before CLI replay verification. Trace lines are emitted by the sample through `ctx.Log` to `oreo_ext` as `INFO oreo_ext] STRUCT put handle=<h> ticks=0;...` / `STRUCT update handle=<h> ticks=<n>;...`.

- **Mod1 == Mod2 and debug == release trace text:** extracted `STRUCT ...` lines (timestamp/log prefix stripped) total **378 lines, 5,813,085 B, sha256 `eb496f684aa96daeeaa284ef9c21094ed84d902fab9e9aedf56dc8be6dd2b9bb`** for all four trace files (`debug-trace/trace-mod1.txt`, `debug-trace/trace-mod2.txt`, `work-release-trace/trace-mod1.txt`, `work-release-trace/trace-mod2.txt`). Control (no pack) emitted zero STRUCT lines even with env set.
- **Per-handle counts/ticks:** handles `358,359,360,381` each have a `STRUCT put ... ticks=0` line and update lines with per-handle `ticks` contiguous from 1: `358: 11 lines [ticks 1..11]`, `359: 181 [1..181]`, `360: 27 [1..27]`, `381: 155 [1..155]` = **374 update lines** + 4 put lines = 378. No skipped/duplicate/reordered ticks per handle. (Handles 358/359/381 match the earlier ObjectExtAdvanced real-client handles; 360 is an additional structured-pack object.)
- **Field evidence checked: 34 fragments in 3 groups (Put, tick-1 update, tick-4 update)** against real logged lines:
  - Put (`STRUCT put handle=358 ticks=0;lane=1;pos=458,-408;...`): Lane/Position (`pos=(100+h),(-50-h)`), flattened nested `loadout=lane=2,ammo=1358,ready=1,anchor=7,8,opt=42,callsign=put-358,checks=[-9223372036854775808,0,9223372036854775807],marks={a=1,b=2,c=3},mags=[1,2,3]`, `payload=flags=3,seed=…,drift=3FF8000000000000`, `counters={=0,Alpha=1,alpha=2,beta=-1,zeta=3,ä=9,😀=4}`, `labels={-2147483648=min,-1=neg,0=zero,7=seven,2147483647=max}`, `stances={l=1,n=200,r=2}`, `totals={-10=-9223372036854775808,0=0,10=9223372036854775807}`, `streams={a=0,b=18446744073709551615,c=42}`, `notes={empty=,nul=x\0y,quote=a"b\\c,unicode=漢字-üñíçødé}`, `flags={no=0,unsure=1,yes=1}`, `weights={-2=BFE0000000000000,1=0000000000000001,2=4004000000000000,3=7FEFFFFFFFFFFFFF,4=FFF8000000000000,5=FFF0000000000000,6=8000000000000000}`, `bytes={ff=255,mid=128,zero=0}`, `shorts={-2=0,0=32768,2=65535}`, `signed={max=32767,min=-32768,zero=0}`.
  - Tick-1 update (`STRUCT update handle=358 ticks=1;lane=255;pos=-2147483648,2147483647;...`): nullable/string extremes (`opt=-42,callsign=üñíçødé-漢字-😀`, empty `Checks`, nested `marks={=0,a=1,m=13,z=26}`, `mags=[65535,0,7]`), `payload=flags=2147483653,seed=16045690984503111693,drift=FFF0000000000000`, `counters={=5,A=11,Z=99,a=1,a\0=1111,aa=111,é=6,漢字=9,😀=7,=8}` (ordinal sort incl. private-use U+E000 after 😀), `labels={-2147483648=min,-2147483647=min+1,-1=neg,0=zero,1=one,2147483647=max}`, `stances={l=1,m=0,n=200,r=2}`, `totals={…,123456789=123456789012345}`, `streams={0=0,a=1,m=18446744073709551615}`, `notes={empty=,long=<300 z>,nul=x\0y,quote=a"b\\c,unicode=漢字-üñíçødé😀}`, `flags={no=0,yes=1}`, `weights={-2147483648=FFEFFFFFFFFFFFFF,-1=8000000000000000,0=0000000000000001,7=7FF0000000000000,8=FFF8000000000000,2147483647=7FEFFFFFFFFFFFFF}`, `bytes={a=0,b=1,c=255}`, `shorts={-1=65535,0=65534,1=1}`, `signed={a=1,b=-1}`.
  - Tick-4 update (`STRUCT update handle=359 ticks=4;lane=1;pos=300,-300;...`, 14,785 chars): `counters={key-000=-150000,key-001=-142081,key-002=-134162,key-003=-126243,key-004=-118324,…key-299=…}` and `labels={-5550=label-0,-5513=label-1,-5476=label-2,…5513=label-299}`, `payload=flags=0,seed=0,drift=C0934A0000000000`, plus small maps (`stances={a=1,z=255}`, `streams={a=8,z=9}`, `notes={big=ÿ×300,u=😀😀}`, `flags={a=1,m=0,z=0}`, `weights={-300=C072C40000000000,0=8000000000000000,300=4072C40000000000}`, `bytes={a=255,z=0}`, `shorts={-300=301,300=300}`, `signed={a=32767,z=-32768}`).
- The logged values match the R64 352-check harness's deterministic Put/tick1/tick4 model; this is the sample's own `Describe()` formatted state, emitted from live real-client objects through the real auto-relayed callbacks.

## 3. Negative control (default mode, no env)

`OREO_OBJEXT_STRUCTURED_TRACE` is explicitly cleared for GUI runs in default mode (also inherited env is saved/restored by the script). On both exes control (no pack), mod1 and mod2 emitted **zero STRUCT lines**; final hashes stayed `10455157698139575519` / `5198962761967784482`; mod1/mod2 and control replays remained byte-identical to R76 (`ccbd0eb4…`, `b3f74078…`); replay-verify 6/6 expected. This proves the trace initializer is opt-in and inert without `=1`, and the new pack's default state/behavior is unchanged.

## 4. Build / publish facts and dependencies

- Source edit: only `extensions/samples/ObjectExtStructuredDemo/StructuredStateExt.cs` (18,745 B, sha256 `d5393eeb527076f967396cb13ee75aa322d9ed3829593fcd0c2f6908239aa6f9`): `TraceEnabled` field initializer + XML comment. `StructuredTypes.cs` and `ObjectExtStructuredDemo.csproj` unchanged.
- Command: `dotnet publish extensions\samples\Pack.ObjectExtStructured\Pack.ObjectExtStructured.csproj -c Release -r win-x64 --nologo -v:m` → exit 0 at 03:28:55; log `artifacts/round77/structured-trace/publish-r77.log` sha `c1456a1f…f455`.
- New publish: `OreoPack.ObjectExtStructured.dll` **1,433,600 B @2026-12-22 03:28:54 sha `bb14268b93dff74f76c27ceb3fc6d87faa107dfd8a07fbbc61833b08ac1d5030`** (old `944bed2c…` 1,413,632 B superseded).
- **Dependency note:** the existing `dotnet publish` command rebuilt project-reference outputs as a side effect: `Oreo.Extensions.Sdk.dll` 162,816 B @03:28:46 sha `31e756e6…a3d1` (was `6036a951…`), `Oreo.Extensions.Generators.dll` 157,696 B @03:28:47 sha `2623c12a…3d18` (was `3f4712d3…`), `ObjectExtStructuredDemo.dll` 24,576 B @03:28:47 sha `fe094e54…1f0a`. Their source files were not edited. No other pack was published/rebuilt: e.g. `Pack.ObjectExtAdvanced` NativeAOT remains `9bcffaf5…e00e` 1,386,496 B @23:12:20, `Pack.ObjectExt` NativeAOT remains `70b5b86c…7080` 1,340,928 B @01:44:42. Frozen debug G/release R72 exes reverified unchanged.
- **No `[OreoExtensionInitializer]` exists** in this tree; the task's "modeled exactly on Advanced default-off" pattern is the static-field initializer shown above, validated live on both clients.

## 5. Script update (`client-objext-structured-e2e.ps1`)

- 50,755 B, sha256 `b734ae0107407ca2ab5dd3b622138a44c8cff7e859b309e64519539c59295fcc`; UTF-8 with BOM (required so Windows PowerShell 5.1 parses the Unicode field fragments correctly; PS 5.1 and 7.6 parse OK, 5,534 tokens).
- New default pin `-ExpectedPackSha256 bb14268b…5030`; new `-TraceMode` switch; new `-ExpectedControlStateHash 10455157698139575519` / `-ExpectedModStateHash 5198962761967784482` pins for the default map at 180 ticks (pass `''` to disable for custom map/ticks).
- Default mode (no `-TraceMode`): clears env, asserts zero STRUCT lines in control/mod1/mod2 (negative control), pinned pre-R77 state hashes, unchanged deterministic replay checks, 6/6 replay-verify.
- `-TraceMode`: sets `OREO_OBJEXT_STRUCTURED_TRACE=1` for GUI runs only, clears before CLI; asserts zero control STRUCT lines, put/update lines present, per-handle update ticks contiguous 1..N, mod1==mod2 trace sha/file equality, 34 real field fragments (Put/tick1/tick4), pinned state hashes, same replay checks. Writes `trace-mod1.txt` / `trace-mod2.txt` in WorkDir and trace evidence into `summary.json` under `trace`.
- Repro commands:

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File I:\vera\client-objext-structured-e2e.ps1 -TraceMode -WorkDir I:\vera\artifacts\round77\structured-trace\debug-trace -Ticks 180
powershell.exe -NoProfile -ExecutionPolicy Bypass -File I:\vera\client-objext-structured-e2e.ps1 -WorkDir I:\vera\artifacts\round77\structured-trace\work-debug-default -Ticks 180
powershell.exe -NoProfile -ExecutionPolicy Bypass -File I:\vera\client-objext-structured-e2e.ps1 -ExePath I:\vera\Oreo\target\release\vera20k.exe -TraceMode -WorkDir I:\vera\artifacts\round77\structured-trace\work-release-trace -Ticks 180
powershell.exe -NoProfile -ExecutionPolicy Bypass -File I:\vera\client-objext-structured-e2e.ps1 -ExePath I:\vera\Oreo\target\release\vera20k.exe -WorkDir I:\vera\artifacts\round77\structured-trace\work-release-default -Ticks 180
```

## 6. Evidence hashes (`artifacts/round77/structured-trace/`, gitignored)

| Artifact | Size | SHA-256 |
|---|---|---|
| `debug-trace-console.log` (run 03:33:22–03:33:58) | 4,751 B | `63269a50a057320159a505416f74d3ec2124dad7c468e2a83b6b2e0169023af3` |
| `debug-default-console.log` (03:34:06–03:34:40) | 4,519 B | `7e300c470345790310d6b617a784c9eff93d5ec0ff8f7442ef1ea24bc72273f6` |
| `release-trace-console.log` (03:34:40–03:35:11) | 4,789 B | `87d396633e42d68ae6560c49da987bc2a935c66d6dce422ecacfadefc4731461` |
| `release-default-console.log` (03:35:11–03:35:40) | 4,531 B | `93a54fdb029593a51c1064eb68e6736dea1ca4b827341134633061be5471e5ea` |
| `debug-trace/summary.json` | 12,746 B | `7fdba00bdb40445d89946ed4677c67e6ee4ba3ba45ee150b6e9c2fa087670fa3` |
| `work-debug-default/summary.json` | 10,045 B | `8a8306dcee8ee5f5afcf6ae32c454090b68256e16979b99b1aa6b81068d01bba` |
| `work-release-trace/summary.json` | 12,783 B | `99f8742254126aaa4d72fd30d48c45e19c7601db5377cc321edc1de04c630158` |
| `work-release-default/summary.json` | 10,053 B | `0c89363071a36f6ab5615edb0f37d7cab21f10d61c3b746571f8683528f028a5` |
| `debug-trace/trace-mod1.txt`, `trace-mod2.txt`; `work-release-trace/trace-mod1.txt`, `trace-mod2.txt` (all four identical) | 5,813,085 B each | `eb496f684aa96daeeaa284ef9c21094ed84d902fab9e9aedf56dc8be6dd2b9bb` |
| `work-debug-default/mod/logs/ra2.aggregated.log` (zero STRUCT lines) | 85,468 B | `9e05b319cbf78aaeca3786566d3de27e6484afbcc455ee5f3224129e29d3c0bf` |
| `work-release-default/mod/logs/ra2.aggregated.log` (zero STRUCT lines) | 84,854 B | `ead75be5a563d3225f7df5b063cc34e81ff52991d4f9715cbc5890b464ddbf28` |
| `publish-r77.log` | 6,527 B | `c1456a1f3248a2a02ad398ae43e538fbc267d26867752e6c287991e4091fc455` |

Trace-mode aggregate logs are larger (~5.8 MB live each, no rotated `.gz` at 180 ticks): e.g. `debug-trace/mod/logs/ra2.aggregated.log`, `work-release-trace/mod/logs/ra2.aggregated.log`; per-run replays under `*/{control,mod,mod2}/replays/replay_tick180_*.json` all have control sha `b3f74078…` / mod sha `ccbd0eb4…` as above. `artifacts/round76/structured-e2e/**` untouched.

## 7. Honest boundaries

- **Diagnostic sample trace, not an independent oracle:** traced values come from `StructuredStateExt.Describe()` over the live instance's saved fields; the script validates 34 expected fragments/groups against real client lines (including unicode/NUL/emoji, ordinal/numeric map ordering, NaN/±Infinity/−0.0 bits, 300-entry maps), but it is not a byte-level independent decoder or an exhaustive field-by-field real-client oracle. Byte-level independent encoder/decoder evidence remains the R64 352/352 generated-runtime/direct-host harness.
- Default runs emit zero STRUCT logs (proven); trace output is opt-in only by `OREO_OBJEXT_STRUCTURED_TRACE=1`, verified on both exes. Trace logging does not change state/replay hashes.
- Single Techno `[OreoObjectExtension]`; no Anim/Bullet/save-load/CoreCLR/LAN/multi/UI claim; 180-tick generated offline map only; replay JSON samples state hash only at tick180.
- No exe/engine/C# SDK/generator source edits, no other pack published, no commits. `dotnet publish` rebuilt project-reference bin outputs as noted in §4.
- All four R77 real-client runs passed; no structured-pack crash/audio/error was observed. The initial debug-trace attempt failed only in the new harness assertion code (PowerShell `$ticks` case-insensitive collision with `[int]$Ticks`, then PS 5.1 BOM-less Unicode literal parsing); both harness bugs were fixed, rerun clean, and final evidence was produced with final script sha `b734ae01…5fcc`. No client-side failure occurred in any attempt.
- Launch lock: all launches by this task exited cleanly (final run ended 03:35:40 +08); final process check shows no `vera20k`, `dotnet`, `cargo` or `rustc` running. **Lock FREE.**


## QA R77 独立签字（`artifacts/qa-r77/REPORT.md`）
- **ACCEPT / SIGNOFF；无 Major/夸大**。QA 核验唯一 C# 改动为 default-off `TraceEnabled = env=="1"`；新 pack `bb14268b…1d5030` 1,433,600B @03:28:54；其它 canonical native/CoreCLR/bridge/States/Diverge hashes 未变；共享 SDK/Generators Release bin 重建（`31e756e6…`/`2623c12a…`，sources untouched）已披露；script 50,755B sha `b734ae01…5fcc` UTF-8 BOM/PS5.1/7.6 parse。
- QA 解析 4 workspaces/12 raw runs：全部 exit0/quit/180/clean/audio0/no errors/callback failures/panic；control 0 oreo_ext、mod每次恰好4 lifecycle lines（manifest verified bb14268b/loaded backend1/active preflight caps c0f2/native shutdown1）；trace env=1 0/378/378、default cleared 0/0/0；replay sha control `b3f74078…18,359B`/8个mod `ccbd0eb4…18,357B`；replay-verify6/6每workspace。四 trace files 5,813,085B sha `eb496f68…b9bb` identical；378=4 put+374 update；handles 358:11,359:181,360:27,381:155 contiguous；spot-check Put358/ticks1/4 Unicode/NUL/extreme/NaN-Inf bits；default inert proven。
- Minor：早期 debug-trace harness 失败在文档中披露但未单独保留失败日志（仅最终4 workspaces/consoles/helpers；final artifacts internally consistent）；文档不再声称保留失败日志，视为 preliminary overwritten/disclosed。诊断非独立 byte oracle/exhaustive（values remains R64 352/352 harness）；单 Techno/180tick/NativeAOT；no Anim/Bullet/save/CoreCLR/LAN/UI。D21/D6/save/D19/D1D12/app68/D4 unchanged。


## R79 harness 回归（lead-run）
- R77 源码后重编译既有 harness：CoreCLR 352/352、NativeAOT 352/352 PASS；native canonical pack 仍 bb14268b…；CoreCLR structured bin 重建为 a1e1bf3c…，共享 SDK/Generators bin 变化（源未改）。见 objectext-structured-r79-harness-regression-2026-12-22.md。

## 8. Round 80 addendum — CoreCLR real-client structured E2E/trace closed

Round 80 (`docs/acceptance-history/objectext-structured-coreclr-r80-2026-12-22.md`, script `client-objext-structured-e2e.ps1` now with `-Backend NativeAOT|CoreCLR`, default NativeAOT; evidence `artifacts/round80/structured-coreclr/**`) closes the "no CoreCLR real-client structured E2E/trace" boundary:

- Used existing R79-built `Pack.CoreClr.ObjectExtStructured` (`a1e1bf3cec5c757f811d4fcff2a8f25b6ea251b358e24ef9ea357fd345adeb49`, 21,504 B @03:43:25) + bridge `885f740a…0c8` (199,168 B) + closure copies verified equal to current rebuilt outputs (Demo `da7253f0…`, Sdk `74470b8e…`, Raw `374d7498…`, runtimeconfig `a21fa808…`, deps `590dbfad…`). No rebuild/publish/dotnet/cargo/exes in R80; NativeAOT canonical `bb14268b…` unchanged; exes unchanged.
- CoreCLR staging: D6-legacy layout `Mods\ObjectExtStructured\extensions\{bridge\oreo_coreclr_bridge.dll, packs\ObjectExtStructured\<closure>, manifest.json}`; legacy coreclr manifest with bridge+pack hashes (manifest sha `38dcb401…`), auto-discovered GUI runs. Logs: `coreclr layout=framework-dependent …`, 2 `manifest sha256 verified` lines (bridge+pack), `manifest hashes verified …: 2 artifact(s) (bridge + all packs)`, `loaded oreo-pack:OreoPack.CoreClr.ObjectExtStructured 0.1.0 (abi 1.0, backend 2, components )`, preflight `1 runtime(s) planned, 1 loaded, capabilities 0x000000000000c0f2 (active)`, shutdown `1 runtime(s) unloaded`, clean exit.
- **12 CoreCLR client runs + 12 NativeAOT regression runs (updated script default backend) = 24/24 exit0**, 180 ticks, zero audio/errors/panics. CoreCLR results equal NativeAOT/R77 exactly: control hash `10455157698139575519`, mod1/mod2 `5198962761967784482`; replays control `b3f74078…`, mod `ccbd0eb4…`; trace env=1 mod1/mod2 each 378 STRUCT lines (4 put+374 update, handles 358:11,359:181,360:27,381:155 contiguous), control 0, trace text sha `eb496f68…b9bb` identical mod1/mod2/debug/release/NativeAOT, 34 fragments checked; default env cleared all runs 0 STRUCT lines and same hashes/replays.
- Replay-verify compatible with CoreCLR: 6/6 expected per set; with-ext uses `OREO_NATIVE_EXTENSIONS_MANIFEST` staged manifest; mod/mod2 replays reproduce `5198962761967784482` only with CoreCLR pack; no-ext exit1 startup-hash mismatch (`0x3fe9f5024d3e0f48` vs `0x10d6eb7d247cd02c`); control replay stock-only. CoreCLR bridge works in GUI auto-discovery and CLI replay-verify.
- Boundaries: legacy non-strict manifest hashes only bridge+pack (not runtimeconfig/deps/Demo/Sdk/Raw); those copies were verified on disk equal to current rebuilt outputs. Trace remains sample `Describe()` diagnostic, not independent oracle/exhaustive; no save/load/LAN/Anim/Bullet/UI claim; 180-tick map only; replay samples only tick180. Script final `4cd8c9e6…eab1` 60,456 B UTF-8 BOM, PS5.1/7.6 parse OK. No failed attempts, no CoreCLR defect found; no commits; final run 03:52:09 +08, no client/dotnet/cargo/rustc running, **lock FREE**.


## R80 CoreCLR structured real-client（后续）
- R79 重建的 CoreCLR structured pack `a1e1bf3c…` 经 `-Backend CoreCLR` 在 G/release 上 hidden muted 180 ticks：trace/core 与 NativeAOT 完全一致（control0/mod378 STRUCT、hashes/replays同）；24/24 runs exit0；见 objectext-structured-coreclr-r80 文档。

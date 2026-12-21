# Round 80 — `Pack.ObjectExtStructured` CoreCLR real-client E2E + opt-in STRUCT trace (debug G & release R72)

Date: 2026-12-22 03:45–03:56 +08 (Asia/Shanghai)
Scope owner: `objext-r64` (Round 80 task from lead; exclusive muted real-client launch lock).
No commits. No rebuild/publish/dotnet/cargo/exe changes by this task (no `dotnet`, `cargo`, `rustc` invoked). Only tracked change is `client-objext-structured-e2e.ps1` (adds `-Backend NativeAOT|CoreCLR`, default NativeAOT); new tracked document this file; evidence under gitignored `artifacts/round80/structured-coreclr/**`. R76/R77 evidence dirs preserved untouched (R76: 126 files / 8,653,010 B; R77: 256 files / 87,370,030 B).

## 1. Result

**PASS — CoreCLR `Pack.ObjectExtStructured` loads, runs, traces and replay-verifies in the real client on frozen debug G and release R72, identical in state/replay/trace to NativeAOT; 24/24 real-client runs exit 0.**

- **CoreCLR pack (R79 rebuild from R77 source, not modified by R80):** `extensions\samples\Pack.CoreClr.ObjectExtStructured\bin\Release\net10.0\OreoPack.CoreClr.ObjectExtStructured.dll` — **21,504 B @2026-12-22 03:43:25 sha256 `a1e1bf3cec5c757f811d4fcff2a8f25b6ea251b358e24ef9ea357fd345adeb49`**.
- **Closure copies in that output dir are NOT outdated vs rebuilt source (verified against current bin outputs):**

| File in `Pack.CoreClr.ObjectExtStructured\bin\Release\net10.0` | Bytes | mtime | SHA-256 | Matches rebuilt source output |
|---|---|---|---|---|
| `OreoPack.CoreClr.ObjectExtStructured.dll` | 21,504 | 03:43:25 | `a1e1bf3cec5c757f811d4fcff2a8f25b6ea251b358e24ef9ea357fd345adeb49` | pack itself (pinned) |
| `ObjectExtStructuredDemo.dll` | 24,576 | 03:43:25 | `da7253f01e820f8da7f0c61ebe392b6f2a5de55b1c7da43fba1664fba8a7c004` | yes — equals `samples\ObjectExtStructuredDemo\bin\Release\net10.0\ObjectExtStructuredDemo.dll` |
| `Oreo.Extensions.Sdk.dll` | 162,816 | 03:43:24 | `74470b8ece2294ed42f9e3a97611a35656bed7bbece4cd237efdf111306b2185` | yes — equals `src\Oreo.Extensions.Sdk\bin\Release\net10.0\Oreo.Extensions.Sdk.dll` |
| `Oreo.Extensions.Sdk.Raw.dll` | 39,424 | 03:43:23 | `374d7498e268878f36ef9a8f6f52d0a323c715bd275939452f100daf5ec3c02e` | yes — equals `src\Oreo.Extensions.Sdk.Raw\bin\Release\net10.0\Oreo.Extensions.Sdk.Raw.dll` |
| `OreoPack.CoreClr.ObjectExtStructured.runtimeconfig.json` | 279 | 18:09:31 | `a21fa8082327a968c5f9c320a6cd9c6b068a2c9862cc717acc7ac83df8d9d3bb` | unchanged |
| `OreoPack.CoreClr.ObjectExtStructured.deps.json` | 1,822 | 18:43:17 | `590dbfadbf331853a07f4ee9204e6e3964e864500665f5a7971a2997ccd530e8` | unchanged |

- **Bridge used:** `ext-coreclr-bridge\target\release\oreo_coreclr_bridge.dll` = **199,168 B @2026-12-21 18:57:02 sha `885f740a3d9f11c9b3c5bd5b55c477979fee0a0a1d19e10b64fcd81c4c8780c8`** (same as `extensions\samples\bridge\oreo_coreclr_bridge.dll`; R71/R72 canonical). Staged by R80 into both player dirs.
- **NativeAOT canonical unchanged:** `Pack.ObjectExtStructured` publish `bb14268b93dff74f76c27ceb3fc6d87faa107dfd8a07fbbc61833b08ac1d5030` (1,433,600 B @03:28:54), not rebuilt.
- **Frozen exes unchanged:** debug G 142,935,552 B @01:43:57 `09d11c8d76189f1c4a0f3c9c957083a4f7627601605a6c05f8c6998ea6ea2f13`; release R72 132,890,624 B @02:15:20 `413f9860b426dc46fe2c17a9e79bb3efc231f3a6d4981b1ec21962bf3de09402`.

## 2. CoreCLR staging and manifest (D6 legacy non-strict format)

For each of the two independent mod player dirs (`mod`, `mod2`) the script stages under `Mods\ObjectExtStructured\extensions\`:

- `bridge\oreo_coreclr_bridge.dll` (copied from `ext-coreclr-bridge\target\release`);
- `packs\ObjectExtStructured\` — the entire `Pack.CoreClr.ObjectExtStructured\bin\Release\net10.0` output dir (pack, runtimeconfig, deps, Demo, Sdk, Sdk.Raw, PDBs);
- `manifest.json` — legacy `coreclr` manifest identical in shape to `client-d6-strict-e2e.ps1`'s non-strict legacy path: `schema=1`, `id="com.example.oreo-samples.objectextstructured.r80.coreclr"`, `version="0.1.0"`, `components=[]`, `trust="trusted"`, `runtimes.coreclr={ kind:"coreclr", bridge:"bridge/oreo_coreclr_bridge.dll", packs:["packs/ObjectExtStructured/OreoPack.CoreClr.ObjectExtStructured.dll"], runtimeconfig:"packs/ObjectExtStructured/OreoPack.CoreClr.ObjectExtStructured.runtimeconfig.json", hashes:{ "bridge/oreo_coreclr_bridge.dll":"885f740a…0c8", "packs/ObjectExtStructured/OreoPack.CoreClr.ObjectExtStructured.dll":"a1e1bf3c…eb49" } }` (legacy `hashes` = bridge + pack only; no `integrity:"strict"`). Manifest file sha256 `38dcb401088704de1e321dd11d8fe98bed8cf18523e754d00423d27b34106cbd` (same content in all CoreCLR runs).
- GUI runs auto-discover via the Mods dir; all `OREO_NATIVE_EXTENSIONS*`, `OREO_CORECLR_*`, `OREO_HOSTFXR`, `OREO_EXT_BACKEND` env vars are cleared for GUI launches. No ABI/engine changes.

Actual CoreCLR log evidence (debug-trace mod aggregated log; same shape both mod runs/exes; `oreo_ext` only, zero `ERROR oreo_ext`/contained failures/audio markers):

```
INFO  oreo_ext] coreclr layout=framework-dependent packs=Mods\ObjectExtStructured\extensions\packs/ObjectExtStructured/OreoPack.CoreClr.ObjectExtStructured.dll runtimeconfig=Mods\ObjectExtStructured\extensions\packs/ObjectExtStructured/OreoPack.CoreClr.ObjectExtStructured.runtimeconfig.json
INFO  oreo_ext] manifest sha256 verified for Mods\ObjectExtStructured\extensions\bridge/oreo_coreclr_bridge.dll: 885f740a3d9f11c9b3c5bd5b55c477979fee0a0a1d19e10b64fcd81c4c8780c8
INFO  oreo_ext] manifest sha256 verified for Mods\ObjectExtStructured\extensions\packs/ObjectExtStructured/OreoPack.CoreClr.ObjectExtStructured.dll: a1e1bf3cec5c757f811d4fcff2a8f25b6ea251b358e24ef9ea357fd345adeb49
INFO  oreo_ext] manifest hashes verified for Mods\ObjectExtStructured\extensions\bridge/oreo_coreclr_bridge.dll: 2 artifact(s) (bridge + all packs)
INFO  oreo_ext] loaded oreo-pack:OreoPack.CoreClr.ObjectExtStructured 0.1.0 (abi 1.0, backend 2, components )
INFO  oreo_ext] native extensions preflight: 1 runtime(s) planned, 1 loaded, capabilities 0x000000000000c0f2 (active)
INFO  oreo_ext] native extensions shutdown: 1 runtime(s) unloaded
```

Plus `GPU initialized:`, `CnCNet offline skirmish:` and `VERA20k shut down cleanly`. Per mod run: 2 `manifest sha256 verified` lines, 1 `manifest hashes verified … 2 artifact(s)` summary, 1 `coreclr layout=` line, loaded backend **2**, active preflight caps `0xc0f2`, shutdown unload. No `manifest sha256 mismatch/failed`, `manifest hashes incomplete`, `load/initialize/FrameEnd dispatch failed` or panic lines.

## 3. Real-client results — CoreCLR (all 12 runs exit 0) and NativeAOT regression (12 runs exit 0)

180 ticks, hidden muted `-SPAWN -NOAUDIO`, deterministic generated map `66e4edc6…2e0f`, control (no pack) + mod1 + independent mod2 per set. CoreCLR sets (`-Backend CoreCLR`):

| CoreCLR set | Exe | Env for GUI runs | Control hash | Mod1 / Mod2 hash | Control / Mod1 / Mod2 STRUCT lines | Replay hashes control / mod | Replay-verify |
|---|---|---|---|---|---|---|---|
| debug-trace | debug G | `OREO_OBJEXT_STRUCTURED_TRACE=1` | `10455157698139575519` | `5198962761967784482` / same | **0 / 378 / 378** (4 put + 374 update each) | `b3f74078…3e6` / `ccbd0eb4…d240` | 6/6 expected |
| debug-default | debug G | cleared | `10455157698139575519` | `5198962761967784482` / same | **0 / 0 / 0** | `b3f74078…` / `ccbd0eb4…` | 6/6 expected |
| release-trace | release R72 | env=1 | `10455157698139575519` | `5198962761967784482` / same | **0 / 378 / 378** | `b3f74078…` / `ccbd0eb4…` | 6/6 expected |
| release-default | release R72 | cleared | `10455157698139575519` | `5198962761967784482` / same | **0 / 0 / 0** | `b3f74078…` / `ccbd0eb4…` | 6/6 expected |

- **CoreCLR matches NativeAOT exactly** on control/mod/mod2 final hashes, replay file bytes (`b3f74078…`, `ccbd0eb4…` same as R76/R77 NativeAOT), sampled tick180 hash divergence (control vs mod 1/1; mod1 vs mod2 0 diffs), and structured trace. `--replay-verify` is **compatible with CoreCLR**: for with-ext cases the script sets `OREO_NATIVE_EXTENSIONS_MANIFEST` to the staged CoreCLR manifest (all other extension env cleared); `mod-with-ext`/`mod2-with-ext` exit 0 reproduce `5198962761967784482`; `mod-noext`/`mod2-noext` exit 1 (`recorded 0x3fe9f5024d3e0f48, reconstructed 0x10d6eb7d247cd02c`); `control-noext` exit 0 `10455157698139575519`; `control-with-ext` exit 1 (reverse mismatch). The CoreCLR bridge works in both GUI auto-discovery and CLI replay-verify processes.
- **Trace (CoreCLR):** env=1 mod1/mod2 each **378 STRUCT lines** (4 put + 374 update), control 0; per-handle ticks contiguous `358:11 [1..11]`, `359:181 [1..181]`, `360:27 [1..27]`, `381:155 [1..155]`; extracted trace files 5,813,085 B each sha **`eb496f684aa96daeeaa284ef9c21094ed84d902fab9e9aedf56dc8be6dd2b9bb`** — identical for mod1/mod2, debug/release and identical to R77 NativeAOT trace; 34 field fragments/Put/tick1/tick4 checks pass. Default (env cleared): zero STRUCT lines in control/mod1/mod2 while hashes/replays stay pinned → opt-in inert on CoreCLR too.
- **NativeAOT regression with updated script (default `-Backend NativeAOT`, run into `artifacts/round80/structured-coreclr/nativeaot-*`):** 4 sets (debug-trace/debug-default/release-trace/release-default) × 3 runs = 12 further client runs, all exit0; hashes `10455157698139575519`/`5198962761967784482`, replays `b3f74078…`/`ccbd0eb4…`, trace 378/0 lines sha `eb496f68…`, 6/6 replay-verify expected; canonical NativeAOT pack `bb14268b…` and backend-1 loaded line unchanged. R77 behavior preserved.
- **Total R80 real-client launches: 24 (12 CoreCLR + 12 NativeAOT regression), all exit0, 180 frames, clean shutdown, zero audio markers/errors/contained failures/panics; no failed attempts.** No genuine CoreCLR structured-pack defect observed.

## 4. Script update (`client-objext-structured-e2e.ps1`)

- Final: **60,456 B, sha256 `4cd8c9e60c419e090455d176518a43c04e2379e684a30bd7962511bbd4d0eab1`**, UTF-8 with BOM; parses OK PS 5.1 + 7.6 (6,553 tokens).
- New `-Backend NativeAOT|CoreCLR` (default `NativeAOT`; existing NativeAOT staging/log/CLI env behavior preserved and regression-tested). New pins: `-ExpectedCoreClrPackSha256 a1e1bf3c…eb49` (default), `-ExpectedBridgeSha256 885f740a…0c8`; native pin `-ExpectedPackSha256 bb14268b…5030` unchanged. CoreCLR staging copies the whole output closure + bridge and writes the legacy coreclr manifest with bridge/pack hashes; verifies source and installed pack/bridge hashes and requires all six closure files; records closure hashes in `summary.json`. Log assertions branch by backend (backend-2 loaded line, bridge/pack verified lines, 2-artifact summary, layout line, preflight active, shutdown unload). Replay-verify branches env var by backend. All trace/default/negative-control/state pins apply to both.
- Repro examples:

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File I:\vera\client-objext-structured-e2e.ps1 -Backend CoreCLR -TraceMode -WorkDir I:\vera\artifacts\round80\structured-coreclr\debug-trace -Ticks 180
powershell.exe -NoProfile -ExecutionPolicy Bypass -File I:\vera\client-objext-structured-e2e.ps1 -Backend CoreCLR -WorkDir I:\vera\artifacts\round80\structured-coreclr\work-debug-default -Ticks 180
powershell.exe -NoProfile -ExecutionPolicy Bypass -File I:\vera\client-objext-structured-e2e.ps1 -Backend CoreCLR -ExePath I:\vera\Oreo\target\release\vera20k.exe -TraceMode -WorkDir I:\vera\artifacts\round80\structured-coreclr\work-release-trace -Ticks 180
powershell.exe -NoProfile -ExecutionPolicy Bypass -File I:\vera\client-objext-structured-e2e.ps1 -Backend CoreCLR -ExePath I:\vera\Oreo\target\release\vera20k.exe -WorkDir I:\vera\artifacts\round80\structured-coreclr\work-release-default -Ticks 180
```

## 5. Evidence hashes (`artifacts/round80/structured-coreclr/`, gitignored; 586 files / 167,764,011 B)

| Artifact | Bytes | SHA-256 |
|---|---|---|
| `debug-trace-console.log` (CoreCLR 03:47:35–03:48:11) | 6,714 | `4f9902197939e2d96150c97207bdeb032551bdb5cb880dbc260fa7924360229a` |
| `debug-default-console.log` (03:48:21–03:48:54) | 6,516 | `4731e54bd5423e394a6b3ec8cfb8a8b77a8b2177b4de36a56ac82c680e2b3029` |
| `release-trace-console.log` (03:48:54–03:49:26) | 6,785 | `ba0ba64e2e12402ce4b5b20f2cacedb240c9b033e58327b88523593a34b46e83` |
| `release-default-console.log` (03:49:26–03:49:56) | 6,539 | `e142e0dc35b8d668f8832842fd9c0009fd54dc019159935437a136fc24f2da79` |
| `debug-trace/summary.json` | 17,648 | `223a5c18125fdff310275d5be14dd8e2fe543a1de024998b30102188aff22191` |
| `work-debug-default/summary.json` | 14,895 | `fd77f36bc5409afd56f5562fa58d833b2d16d75e6499538f0e7ddd0047edf734` |
| `work-release-trace/summary.json` | 17,713 | `d6bb071c0acf80de003dd2e2d136a97e52c823dd48d81717eed8c97e1c3b75bc` |
| `work-release-default/summary.json` | 14,911 | `11762c6fe080c8e4870a6e646e66616fd214ea4f4de8336c97d0963bd281871a` |
| `debug-trace/trace-mod1.txt`, `trace-mod2.txt`; `work-release-trace/trace-mod1.txt`, `trace-mod2.txt` (identical) | 5,813,085 each | `eb496f684aa96daeeaa284ef9c21094ed84d902fab9e9aedf56dc8be6dd2b9bb` |
| `work-debug-default/mod/logs/ra2.aggregated.log` (0 STRUCT lines) | 86,198 | `807965af7b786298c2484ea66892865f884ae17994346337ff574eaedb7dbc98` |
| `work-release-default/mod/logs/ra2.aggregated.log` (0 STRUCT lines) | 85,583 | `21887db7f79b6b926a85fa6ec9db29ba143a6bd2e4193b71f1d421089dd897d6` |
| staged CoreCLR `manifest.json` (all runs) | — | `38dcb401088704de1e321dd11d8fe98bed8cf18523e754d00423d27b34106cbd` |

NativeAOT regression artifacts: `nativeaot-{debug,release}-{trace,default}-console.log` hashes `e07d6f77…`, `d58e4229…`, `27df27e5…`, `bc937196…`; summaries `b3163414…`, `79b292bf…`, `0b9694ff…`, `1ba4fc78…`; full per-run replays/aggregated logs under each work dir. Trace-mode CoreCLR aggregated logs are ~5.8 MB live per mod run; replay JSONs in each work dir have control sha `b3f74078…` / mod sha `ccbd0eb4…`. Earlier R76/R77 evidence unchanged.

## 6. Honest boundaries

- **Diagnostic sample trace, not an independent oracle:** traced values are `StructuredStateExt.Describe()` over live saved fields; 34 checked fragments/groups cover Put/tick1/tick4 field categories, but not a byte-level independent real-client decoder or exhaustive oracle. Byte-level independent encoder/decoder remains the R64 352/352 generated-runtime/direct-host harness (and R79 re-ran it on the R77 source).
- **Legacy (non-strict) manifest integrity:** the CoreCLR manifest hashes only bridge + pack (`2 artifact(s)`), matching the D6 legacy non-strict format; runtimeconfig, deps, Demo/Sdk/Sdk.Raw are not individually manifest-hashed. R80 verified on disk that those closure copies equal the current rebuilt bin outputs and checks their existence/records their hashes. This is not the D6 strict integrity closure.
- **Scope:** single Techno `[OreoObjectExtension]`; 180-tick generated offline map; replay samples state hash only at tick180; no save/load, LAN/multi, Anim/Bullet, UI or hardware-window claim. R80 did not rebuild anything; CoreCLR pack is the R79-built binary `a1e1bf3c…`; NativeAOT canonical stays `bb14268b…`. No commits. No engine/C#/exe changes; only `client-objext-structured-e2e.ps1` updated + docs/artifacts.
- All 24 R80 real-client runs and all CLI replay-verify cases behaved as expected; no CoreCLR load/run/replay defect found. Final process check: no `vera20k`, `dotnet`, `cargo` or `rustc` running; final run ended 03:52:09 +08. **Launch lock FREE.**


## QA R80 独立签字（`artifacts/qa-r80/REPORT.md`）
- **ACCEPT / SIGNOFF；无 Major/夸大，integrity/trace 限制明确附上**。QA 独立核对 script 60,456B sha `4cd8c9e6…d0eab1` BOM；CoreCLR pack a1e1bf3c… 21,504B @03:43:25；native canonical bb14268b… 1,433,600B；staged closure Demo da7253f0/SDK74470b8e/Raw374d7498/runtimeconfig a21fa808/deps590dbfad/bridge885f740a；manifest 38dcb401 legacy non-strict 仅 hash bridge+pack（2 artifacts），runtimeconfig/deps/Demo/Sdk/Raw 不在 manifest closure、并非 D6 strict，R79 CoreCLR pack 未属 R71 strict-validation 集。
- QA 解析八 workspaces/24 raw spawns：CoreCLR/NativeAOT × G/release × trace/default × control/mod1/mod2，全部 exit0/quit/180/clean/audio0/no errors/callback failures/panics；8 controls replay 18,359B b3f74078…、16 mods 18,357B ccbd0eb4…；每 workspace replay-verify 6/6；CoreCLR mod logs default7 oreo_ext/trace385（layout framework-dependent、manifest bridge+pack sha、2 artifact summary、loaded backend2、preflight1/1 caps c0f2、native shutdown1、+378 STRUCT）；NativeAOT default4/trace382；controls无pack lines。
- 8 trace files（CoreCLR/NativeAOT × G/release × mod1/mod2）全 5,813,085B/378行/sha `eb496f68…2b9bb` 且与 R77相同；4 put+374 update、handles contiguous；default cleared零STRUCT且hashes/replays不变。Trace仍是sample diagnostic非独立byte oracle（底层R79 352/352 harness不在本次QA复审范围）；单Techno/180tick/G/release；无save/Anim/Bullet/LAN/UI/hardware/general跨后端；R76/R77 evidence保留；D21/D6/save/D19/D1D12/app68/D4口径未变。


## R82 strict closure addendum
- R82 `client-objext-structured-strict-e2e.ps1` 在 G/release 上给同一 R79 CoreCLR structured pack 加显式 strict closure（7 hashes: bridge/pack/runtimeconfig/deps/Demo/Sdk.Raw/Sdk）+ tamper/missing 负例；12/12 PASS，7/7 verified、378 STRUCT、hash5198962761967784482、tamper/missing fail-closed；旧 R80 legacy non-strict evidence原样保留。见 objectext-structured-strict-r82 文档。

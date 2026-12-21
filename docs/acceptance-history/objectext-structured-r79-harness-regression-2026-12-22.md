# Round 79（2026-12-22 03:43）：R77 Structured 源改动后的生成运行时 harness 双后端回归 + 原生 canonical pack 不变核对

背景：R77 仅改 `extensions/samples/ObjectExtStructuredDemo/StructuredStateExt.cs`（default-off `OREO_OBJEXT_STRUCTURED_TRACE`）并重发布 native `Pack.ObjectExtStructured`。为确认 R64 generated-runtime harness（CoreCLR+NativeAOT）在新源码/default env absent 下不回归，本轮在既有 `artifacts/objext-r64/harness/` 上重编译运行（lead-run；无 tracked 源码/脚本改动；产物 `artifacts/round79/structured-harness/**`）。

## 1. 结果 — 双后端 352/352 PASS（default env absent）
- **CoreCLR generated runtime + direct host**：`dotnet run --project artifacts\objext-r64\harness\ObjExtR64Tests.csproj -c Release --no-restore` → exit0；`TOTAL PASSED 352, FAILED 0`（`artifacts/round79/structured-harness/coreclr-harness.log`）。harness 直接 ProjectReference 新 `ObjectExtStructuredDemo` 源码与原 CoreCLR pack/harness tests，覆盖 G1–G5 generated pack/D1–D6 direct host（字段 flatten/字典/RNG/truncation/tamper 等既有套件）。
- **NativeAOT published harness**：`dotnet publish artifacts\objext-r64\harness\NativeHarness.csproj -c Release -r win-x64 --no-restore -o artifacts\round79\structured-harness\native-publish` exit0（`native-publish.log`）；`ObjExtR64NativeTests.exe` **1,912,320 B** sha `be25791a3606f5f4227ce72d582c73c7b0519e32bf86dfae711618455db86086`；运行 exit0 → `TOTAL PASSED 352, FAILED 0`（`native-harness.log`）。
- 结论：新增 default-off env 读取不改变生成运行时默认字段值/编码/截断/tamper 行为；R77 的 per-field real-client trace PASS 与 R64 harness 352/352 兼容保持（default env absent）。R77 trace env=1 是诊断路径，不改变 state/replay（R77 已测）。

## 2. 构建副作用与 canonical 核对（R79 后实测）
- **Native canonical Structured pack 未变**：`extensions\samples\Pack.ObjectExtStructured\bin\Release\net10.0\win-x64\publish\OreoPack.ObjectExtStructured.dll` 1,433,600B @03:28:54 sha **`bb14268b93dff74f76c27ceb3fc6d87faa107dfd8a07fbbc61833b08ac1d5030`**（R77）。
- 其它 canonical 实测未变：native UiOverlay c76466c1、Advanced 9bcffaf5、Pack.All ed8001bc；CoreCLR UiOverlay f60f02bb、CoreCLR Advanced 0c7ce868；bridge 885f740a。
- **副作用（本轮重建，不涉生产 exe/pack 行为）**：
  - CoreCLR `Pack.CoreClr.ObjectExtStructured\bin\Release\net10.0\OreoPack.CoreClr.ObjectExtStructured.dll` 从旧（pre-R77 源）重建为 **21,504B @03:43:25 sha `a1e1bf3cec5c757f811d4fcff2a8f25b6ea251b358e24ef9ea357fd345adeb49`**；其它 canonical 未引用该文件（D6 strict 用 CoreCLR UiOverlay/Advanced）。
  - 共享 `Oreo.Extensions.Sdk\bin\Release\net10.0\Oreo.Extensions.Sdk.dll` → `74470b8ece2294ed42f9e3a97611a35656bed7bbece4cd237efdf111306b2185`；`Oreo.Extensions.Generators\bin\Release\netstandard2.0\Oreo.Extensions.Generators.dll` → `493563a0202da716cda281c2217e7306d56af396d523672170b8e55f63eb2ab7`（源未改；各 pack publish 内的 SDK/Generators 副本未重复制，D6 strict 既有 closure 不受影响；R77 时共享 bin 曾为 31e756e6/2623c12a，再构建又不同，说明共享 bin 非 bit-deterministic）。
- 未重跑 build-and-test/test-engine/fastloop（R79 仅回归 harness + 检查，不修改 tracked 产品源/脚本）；不宣称 R79 后 build-and-test 全量重新通过；R77/R76 canonical native pack 仍为 `bb14268b…`。

## 3. 边界
- 本轮是 lead-run 回归验证，未另行 QA 审计；R77/R76 已有 QA ACCEPT；QA 如需可抽查 raw harness logs。
- harness 仍是 sample 自身字段/编码断言，不是额外独立 oracle；R79 仅证明源码改动后 R64 352/352 双后端保持。
- 未测 save/load/CoreCLR real-client structured/LAN/Anim/Bullet/UI；D21/D6/save/WOL/D19/D1D12/app68/D4 等口径不变。

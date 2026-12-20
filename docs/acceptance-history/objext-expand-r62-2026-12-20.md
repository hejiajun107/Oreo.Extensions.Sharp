# Round 62 — `OreoObjectExtension` expansion: richer `[SaveField]`, per-instance callback isolation, Anim/Bullet and multi-pack coverage

Date: 2026-12-20 (Asia/Shanghai)
Scope owner: `objext-expand-r62` (review §19.4 item 6 / §19.5 item 5).
No commits, no Rust/cargo builds, no `cargo clean`, no client rebuild, no audio, no CUA, no Rust production/schema/ABI changes.

## 1. Result

The OreoObjectExtension MVP is expanded along the three concrete mod-facing gaps that could be closed in C#/generator code without touching the engine:

1. **Richer `[SaveField]` types** — enums (including `[Flags]` and non-int underlying types), nullable primitives/enums/`OreoRandom`, and one-dimensional `T[]` / `List<T>` of scalars, enums, `OreoRandom` or strings. Existing scalar/string/`OreoRandom` shapes keep **byte-identical** wire data, OEXT stays version **1**, and the Round 55 baseline is unchanged. Oversized or invalid input is fail-closed.
2. **Per-instance / per-extension callback exception containment** — every auto-relayed object-extension callback is individually wrapped. A throwing callback is logged with type/category/handle/hook/frame/error and counted; the remaining extensions on the same handle and the remaining objects of the hook still run, the hook returns success (fail-open for the hook, with explicit diagnostics), and fatal runtime errors are not swallowed.
3. **Anim/Bullet + multi-pack + NativeAOT/CoreCLR evidence** — new generated packs and a 234-check harness drive the real generated runtime for Techno, Anim and Bullet extensions (including detonate/remove/sweep/fault paths) and a second independent generated pack on the same handles. A NativeAOT-published harness runs the same 234 checks and produces byte-identical state and transcripts to CoreCLR.

**Not done in this task (honest boundary):** no real-engine frames were executed for the new packs and Rust tests were not rerun (`cargo` avoided per task instruction; `build-and-test.ps1`/`test-engine.ps1` not run). The NativeAOT comparison is a NativeAOT-published harness executing the generated runtime + SDK/demo code, not a real client frame. See §7.

## 2. Richer `[SaveField]` — supported shapes, wire format, limits

### 2.1 Supported shapes (on `[OreoObjectExtension]` classes only)

| Shape | Encoding (deterministic little-endian) | Notes |
|---|---|---|
| Existing `bool/byte/sbyte/short/ushort/int/uint/long/ulong/float/double/string/OreoRandom` | **Unchanged** `BinaryWriter.Write(this.X)` / `reader.ReadX()` calls | Generated statements for the existing ObjectExtDemo classes are byte-for-byte the same (hash below). |
| Enum, `[Flags]` enum (underlying `byte/sbyte/short/ushort/int/uint/long/ulong`) | Underlying integral value at its natural width via `(underlying)` cast | Any underlying bit pattern round-trips; no defined-member rejection (flags combinations and forward-compatible values are legal). |
| `T?` where `T` is a primitive above, an enum, or `OreoRandom` | 1 presence byte (`0`=null, `1`=value), then the value encoding | Any other tag is malformed. `OreoRandom?` uses `.State`/constructor (`ulong`). `string?` is the existing string shape. |
| `T[]` / `List<T>` where `T` is a primitive, enum, `OreoRandom` or `string` | `int32` element count (`-1`=null, `0`=empty), then elements in index order; string elements: 7-bit UTF-8 byte length + bytes | Null collection is distinct from empty. `byte[]` and `OreoRandom[]` are included. |
| Nullable collections, jagged/multidimensional arrays, nested `List<List<T>>`, dictionaries, nullable element types, custom structs | **Unsupported — generation error `OREO006`** | No silent skip; build fails. |
| `readonly` / `const` `[SaveField]` | **Generation error `OREO011`** | Generated `ReadFields` cannot assign them. |

Generated sample: `extensions/samples/ObjectExtAdvancedDemo/AdvancedStateExt.cs` declares 17 saved fields covering old scalars, plain/`[Flags]`/long-backed enums, five nullable shapes, six collection shapes, plus 300-element/unicode/undefined-enum edge values. The generator emits inline code on `BinaryWriter`/`BinaryReader` plus bounded helpers in the new SDK file `extensions/src/Oreo.Extensions.Sdk/ObjectFieldCodec.cs`; no runtime reflection is added.

### 2.2 Wire compatibility

- The OEXT trailer layout is unchanged: magic `OEXT`, version `1`, sorted type blocks `[id, version, schema, ascending handles (handle, LastType, LastOwner, int32 fieldLength, fieldBytes)]`.
- Field data remains the concatenation of declared `[SaveField]` shapes in declaration order with **no per-field tags or extra version**. New shapes are self-delimiting through the declared code schema (presence byte, int32 count, bounded string prefix).
- Therefore old packs/old states for existing field lists decode exactly as before. Adding a field of a new shape to an existing class changes that class's field data, so as before the mod author must bump `Version`/`Schema`; `schema` mismatch is rejected by the existing host validation (no automatic migration was added).
- Evidence: the generated `OreoExtensions.Accessors.g.cs` for the untouched Round 55/57 `ObjectExtDemo` classes has the same SHA-256 before and after the generator change: `07D187B8D62D0A5C9555AC90220F5DA0B2E5A2FB637B577FAFE16B7D27293C85` (50 lines; saved at `artifacts/objext-expand-r62/generated/objectext-baseline/...`).
- In the new harness the tick-1 `AdvancedStateExt` field payload is also compared against an **independent harness-side little-endian encoder** (`AdvancedWire.BuildTick1`, 171 bytes) and matches exactly; the OEXT type handles/identity sentinels are asserted too.

### 2.3 Bounds and fail-closed behavior

- `OreoObjectFieldCodec.MaxCollectionCount = 1_048_576` elements; `MaxStringBytes = 1_048_576` UTF-8 bytes per string element.
- **Save:** `WriteCollectionCount` rejects counts outside `-1..MaxCollectionCount` with `InvalidOperationException` before writing; `WriteCollectionString` rejects null elements, unpaired surrogates and oversized strings with `InvalidOperationException`. Nothing is truncated. A save-side failure propagates through the generated `OreoExtSaveState` catch (status `Internal`) and no partial state bytes are handed to the engine because the runtime serializes into a private `MemoryStream` first. Oversized/instance state is not modified by the failed save.
- **Load:** presence tag other than 0/1, collection count `< -1`, count `> MaxCollectionCount`, count larger than remaining field bytes (checked before allocating), malformed 7-bit string length (5th byte high bits/continuation), string length `> MaxStringBytes` or `> remaining`, strict UTF-8 failure, truncated elements, truncated/trailing field data are all rejected with `InvalidDataException` (mapped by the generated loader to `VersionMismatch` = 7).
- Atomicity: the host staging parse/commit from Round 57 is unchanged; the generated `OreoExtLoadState` rollback from Round 61 is unchanged. The harness verifies that every rejected load leaves the live state byte-identical (see §5 G7/D2) and that live match continues normally afterwards.

## 3. Per-instance callback exception isolation

### 3.1 Behavior and policy

Implemented in `extensions/src/Oreo.Extensions.Sdk/ObjectExtension.cs` inside `ObjectExtensionStore<T>` at each mod-authored callback invocation (`OnTechnoCreated`, `OnTechnoPut`, `OnTechnoUpdate`, `OnTechnoLateUpdate`, `OnConvert`, `OnOwnerChanged`, `OnTechnoRemove`, `OnTechnoDestroyed`, `OnAnimUpdate`, `OnAnimLateUpdate`, `OnAnimRemove`, `OnBulletUpdate`, `OnBulletLateUpdate`, `OnBulletDetonate`, `OnBulletRemove`, including FrameEnd-sweep removal).

- **Per callback, not per hook:** the `try/catch` is around one extension instance's one callback. A failure is counted on that extension's store and logged through `ExtensionContext.Log` as:
  `[OreoObjectExtension] callback failed and was contained: type='<TypeId>' category=<Techno|Anim|Bullet> handle=<handle> hook=<callback> frame=<frame> error=<ExceptionType>: <message>`
- **Other extensions and objects still run:** the host's store loop continues, so an alphabetically earlier throwing Techno extension does not prevent later extensions on the same handle or any other handle/Anim/Bullet from updating. Generated dispatchers still return `0`; the hook is fail-open with an explicit error log and counter.
- **Contained failure policy:** state mutations the callback made before throwing persist (there is no generic managed-field rollback), the instance stays live and is retried on later frames, so transient failures recover. Mutating `ResetOnConvert` replacement happens before `OnConvert` and is kept. Removal callbacks keep the existing `finally` cleanup: a throwing `On*Remove` still removes the dying entry; sweep removal likewise drops only the dead handle.
- **Fatal errors are not masked:** `OutOfMemoryException`, `StackOverflowException` and `AccessViolationException` are not caught here and still propagate to the generated dispatch's outer catch (`Internal`). Logging itself is guarded so a missing/broken `Log` callback cannot turn a contained failure into a hook failure.
- **Diagnostics:** `OreoObjectPackHost.CallbackFailureCount` (all stores) and `CallbackFailureCountOf<T>()` were added. Epoch-r62's `ResetForScenario() => Clear()` and timeline logic are untouched; contained failures do not alter timeline/epoch state. `Clear()`/`ResetForScenario()` drop entries but not process-lifetime diagnostics counters.

### 3.2 Limits

- No rollback of partial field mutations, no permanent quarantine/disable of a failing instance, no rate limiting of repeated failure logs. A callback that always throws will log once per hook per frame for that instance; the sample's default thrower throws once per instance and then recovers.
- This task covers automatic `[OreoObjectExtension]` relay callbacks only. Ordinary `[OreoExtension]` component callbacks and `[OreoScript]` callbacks keep their existing generated dispatch semantics (a component exception still reaches the outer catch). No change to `Component.cs` or `AutoScriptHost.cs`.

## 4. Anim/Bullet, multi-pack, distribution

- **Generated wiring:** `artifacts/objext-expand-r62/generated/coreclr/.../OreoExtensions.Runtime.g.cs` registers `AdvancedStateExt`, `AlphaThrowingExt`, `ZetaSurvivorExt` for Techno; `AnimPulseExt` for Anim; `BulletTrailExt` for Bullet; and emits `HookFrameEnd`, `HookObjectDestroyed`, `HookAnimUpdate/LateUpdate`, `HookBulletUpdate/LateUpdate`, `HookBulletDetonate` and Techno hooks with `_objectHost!.On…` calls. The pack has **zero** `[OreoExtension]` components and no `Scripts=` entries.
- **Harness coverage:** Anim handles 301/302 and Bullet handles 401/402 receive Update, LateUpdate, Detonate, ObjectDestroyed and FrameEnd-sweep callbacks with state observed through generated relay logs (enum/nullable-enum/`List<int>`/`ushort[]` fields). Per-instance exceptions are injected separately into Anim update, Bullet update, Bullet detonate, Anim remove, Bullet remove and Techno remove; see §5 G11/D4.
- **Multi-pack:** `extensions/samples/Pack.CoreClr.ObjectExtAdvanced` (5 types) and `artifacts/objext-expand-r62/sidecar` (`OreoPack.ObjExtSidecar`, 1 type `SidecarExt`) are two independently generated packs loaded into the same fake host, both attaching to Techno handles 11/22/33. They have separate stores, separate state sections/envelopes, independent counters; loading one pack's state leaves the other pack's state untouched; feeding one pack's envelope to the other returns `VersionMismatch` (7) and preserves live state. The sidecar has its own enum and does **not** reference the demo assembly, so it registers only its own extension type.
- **Pack builds:** new `extensions/samples/Pack.ObjectExtAdvanced` (NativeAOT shared lib) and `extensions/samples/Pack.CoreClr.ObjectExtAdvanced` (CoreCLR backend + runtimeconfig). Existing `Pack.ObjectExt` / `Pack.CoreClr.ObjectExt` were rebuilt unchanged and pass.

## 5. Evidence (exact results)

All logs/state under `artifacts/objext-expand-r62/`.

| Validation | Result | Evidence |
|---|---|---|
| CoreCLR harness (real generated runtime for Pack.CoreClr.ObjectExtAdvanced + real generated sidecar + direct real SDK host) | **234 passed / 0 failed**, exit 0, 413 ms wall including process start; `G1–G12`, `D1–D6` | `harness-coreclr.log` |
| NativeAOT-published harness (same sources/tests compiled with `PublishAot=true`) | **234 passed / 0 failed**, exit 0, 162 ms wall; NativeAOT harness exe SHA-256 `D35F378B…CECC3` | `harness-nativeaot.log`, `native-harness/ObjExtExpandR62NativeTests.exe` |
| Byte parity CoreCLR vs NativeAOT — pack A final state | identical, 7,420 B, SHA-256 `5B7DF5D6BB3FDB034343068A27A9341D69FEB4A58878D03E76ACAF38BC0AE51F` | `state-coreclr.bin`, `state-nativeaot.bin` |
| Byte parity — sidecar final state | identical, 197 B, SHA-256 `A2C451949A33BA37EB6BFF8F4F22554E0A30C2BBD40ECE3F538F3CEE69EB9ADE` | `state-coreclr-sidecar.bin`, `state-nativeaot-sidecar.bin` |
| Transcript parity (all forwarded callback logs collected by the harness) | identical, SHA-256 `00BF1147A2AD43F4CA74EA09D78A42CCA3B2FC1EF9B78F577F336925830FD007` | `transcript-coreclr.txt`, `transcript-nativeaot.txt` |
| Existing object-extension host harness (Round 57 QA M2/M4) | **305 passed / 0 failed**, rebuilt against final SDK | `object-305-rerun.log`, `rebuild-object-harness.log` |
| Existing qa-f1 harness | **94 passed / 0 failed** | `qa-f1-rerun.log` |
| Existing qa-minor harness | **98 passed / 0 failed** | `qa-minor-rerun.log` |
| Existing qa-txn harness (generated loader rollback) | **34 passed / 0 failed** (rebuilt read-only artifact harness) | `qa-txn-rerun.log` |
| Existing `Pack.ObjectExt` NativeAOT publish | exit 0 | `rebuild-native-objectext.log` |
| Existing `Pack.CoreClr.ObjectExt` Release build | exit 0 | `rebuild-coreclr-objectext.log` |
| New `Pack.ObjectExtAdvanced` NativeAOT publish | exit 0; `OreoPack.ObjectExtAdvanced.dll` 1,366,016 B SHA-256 `E6FC80501E9C79ED58B01104FD3E8B897296AD79988E0D41360301A4FAF120C4` | `publish-native.log` |
| New `Pack.CoreClr.ObjectExtAdvanced` Release build | exit 0 (built as harness dependency; direct generated runtime exercised) | `rebuild-harness.log` |
| Negative generator compile check (`artifacts/objext-expand-r62/negative`) | expected build failure: **6× `OREO006`** (Dictionary, jagged `int[][]`, 2-D `int[,]`, `int?[]`, `List<List<int>>`, `DateTime`) + **1× `OREO011`** (`readonly` `[SaveField]`) | `negative-build.log` |
| Round 55 baseline compatibility | generated accessor for `ObjectExtDemo` identical before/after (`07D187B8…7293C85`); existing 538 B Round 55 state fixture was not regenerated here (no engine test run), see §7 | `generated/objectext-baseline/...`, `generated/demo/...`, `generated/coreclr/...` |

### 5.1 Harness coverage map

- **Generated pack suite (`GeneratedPackSuite.cs`, G1–G12):** real generated runtime in-process via `OreoManagedEntry.Initialize/Dispatch/SaveState/LoadState` with `UnmanagedCallersOnly` fake host callbacks (Frame, ScenarioSeed, Get, SubjectExists, Log, Action). Covers Put-time state values; tick 1 per-instance Techno failures with survivor/advanced/Anim/Bullet still running and exact counters; enums/flags/nullables/arrays/lists/unicode/long lists; null vs empty encoding; snapshot load/save/replay byte identity including pack A + sidecar; a **1,549-prefix truncation sweep** of the OEXT section plus 17 targeted malformed mutations (all status 7 with live bytes unchanged); persistent and handle-selective failures and recovery; OnConvert/OnOwnerChanged containment; Anim/Bullet update/detonate/remove/sweep exception containment; final multi-pack load independence and cross-envelope rejection.
- **Direct host suite (`DirectHostSuite.cs`, D1–D6):** manually registered real `OreoObjectPackHost` using generator-emitted state methods, allowing direct field/instance inspection. Covers extreme values (`byte` 0..255 blob, unicode/embedded NUL strings, undefined enums, `long.MinValue`, `OreoRandom` 0/max), all-null vs all-empty round-trips, save-side limit failures (`MaxCollectionCount+1`, oversized string, null element, lone surrogate) leaving the instance/host usable, exact `MaxCollectionCount` (1,048,576 ints) round-trip, codec boundary units, direct malformed-read preservation, exact `CallbackFailureCount`/`CallbackFailureCountOf<T>()` attribution, direct Anim/Bullet callback and removal/sweep behavior, two independent hosts on handle 77, and direct OnTechnoRemove failure cleanup.
- **Sidecar pack (`artifacts/objext-expand-r62/sidecar/SidecarExt.cs`):** second generated pack with its own `SidecarStance` enum and `[SaveField]` list/nullable/random state.

### 5.2 Indicative overhead (informational only, shared machine, not a benchmark gate)

- 100,000 benign direct `OreoObjectPackHost.OnTechnoUpdate` calls on one Techno handle with three registered Techno extensions (AdvancedStateExt + AlphaThrowingExt + ZetaSurvivorExt, no trace logging, no exceptions): **84.0 ms total on CoreCLR (0.84 µs/update)** and **25.6 ms total in the NativeAOT-published harness (0.26 µs/update)**. This is the host relay + three callbacks only; it excludes the engine boundary and is not a general performance claim.
- Whole harness wall time including process start and 234 checks + 1,048,576-element round-trip + truncation sweep: 413 ms CoreCLR, 162 ms NativeAOT.
- State size: canonical harness state 7,420 B for 5 extension types across Techno/Anim/Bullet (includes `ZetaSurvivorExt.SeenHandles`, fault-test history and 300-element collections from tick 4); sidecar 197 B. Round 55 baseline for three scalar-only Techno extensions (538 B) is unchanged. No claim that these numbers represent real match cost.

## 6. Files changed / added

Modified:
- `extensions/src/Oreo.Extensions.Generators/ObjectExtensionGenerator.cs` — extended `[SaveField]` emission for enums/flags/nullables/arrays/lists, updated `OREO006` supported-type message, new `OREO011` for `readonly`/`const`, spec validation uses the same emitter so referenced metadata assemblies cannot register unsupported fields.
- `extensions/src/Oreo.Extensions.Sdk/ObjectExtension.cs` — per-callback containment/logging + `CallbackFailureCount`/`CallbackFailureCountOf<T>()`; `IStore.CallbackFailures`; no changes to epoch/timeline/`ResetForScenario()` (epoch-r62's method remains at line ~570; its `AutoScriptHost.cs`/export changes untouched).

Added:
- `extensions/src/Oreo.Extensions.Sdk/ObjectFieldCodec.cs` — bounded collection/presence/string helpers and public limits.
- `extensions/samples/ObjectExtAdvancedDemo/` — `ObjectExtAdvancedDemo.csproj`, `UnitEnums.cs`, `AdvancedStateExt.cs`, `AlphaThrowingExt.cs`, `ZetaSurvivorExt.cs`, `AnimPulseExt.cs`, `BulletTrailExt.cs`.
- `extensions/samples/Pack.ObjectExtAdvanced/` and `extensions/samples/Pack.CoreClr.ObjectExtAdvanced/` (incl. runtimeconfig).
- `artifacts/objext-expand-r62/` — `harness/` (`ObjExtExpandR62Tests.csproj`, `Program.cs`, `TestSupport.cs`, `GeneratedPackSuite.cs`, `DirectHostSuite.cs`, `NativeHarness.csproj`), `sidecar/`, `negative/`, `generated/`, logs/state/transcripts, NativeAOT harness output.
- This tracked acceptance document.

Not modified: `OreoExtensionGenerator.cs` (only epoch-r62's changes present in the worktree; this task did not edit it), `AutoScriptHost.cs`, `Attributes.cs`, `Component.cs`, Rust production/tests, ABI/schema, existing `ObjectExtDemo`/`Pack.ObjectExt`/`Pack.CoreClr.ObjectExt` sources, TypedIni files, app/render/input, test-flow scripts.

## 7. Remaining work / boundaries

1. **Real-engine frames (NativeAOT/CoreCLR) for the new packs were not run.** This task avoided cargo and client rebuilds. Anim/Bullet automatic relay is proven at the generated-runtime + fake-host level (real generated dispatcher code, real `OreoObjectPackHost`, all relevant hooks) and by generated wiring assertions, not in a live Rust simulation frame. To close: rebuild the core test target (or `ext-native` integration) and add/extend an object-extension contract test that loads `Pack.ObjectExtAdvanced` NativeAOT and `Pack.CoreClr.ObjectExtAdvanced` with a scenario containing Anim/Bullet objects, drives Put/Update/LateUpdate/Detonate/ObjectDestroyed/FrameEnd, and compares state bytes; or run the muted real-client E2E with the new pack placed in a Mods overlay. `build-and-test.ps1`, `test-engine.ps1 -Full`, `fast-csharp.ps1`, and the Rust `object_extension_roundtrip` tests were not run by this agent (lead/QA final test-engine to cover). The existing Round 55 538-byte NativeAOT/CoreCLR state fixture is therefore not freshly re-observed here; compatibility is supported by the unchanged emitted accessor for the existing classes plus the rebuilt 305/94/98/34 C# harnesses.
2. **Struct support not implemented:** fixed-size custom structs, `Dictionary`, nested/jagged/multidimensional collections, nullable element collections and nullable collections fail at generation (`OREO006`). No automatic schema migration was added; version/schema changes remain author-managed and mismatches reject atomically.
3. **Isolation boundaries:** single-string fields retain the legacy `BinaryReader.ReadString` path (bounded only by the host's field-data length check); collection string elements use the new strict bounded reader. Callback containment does not roll back field mutations, does not quarantine persistent throwers, and does not cover `[OreoExtension]` components or `[OreoScript]` callbacks. A throwing callback that also corrupted its own fields before throwing persists those mutations by design.
4. **Multi-pack NativeAOT real-engine test** (two NativeAOT packs on the same live handle in the engine) was not run; the C# harness uses two independently generated CoreCLR-backend runtimes and direct hosts. NativeAOT evidence is the NativeAOT-published harness with the same generated code, not two native shared libraries loaded by the engine.
5. **Performance note is indicative only**, measured on the shared machine with no trace logging; no comparison against a hand-written dictionary component or production frame budget was made.

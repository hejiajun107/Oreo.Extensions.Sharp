# Round 55 — `OreoObjectExtension`: automatic per-object extension data (Ares/Phobos TechnoExt-style)

Date: 2026-12-20
Scope: `extensions/src/Oreo.Extensions.Sdk`, `extensions/src/Oreo.Extensions.Generators`, new sample packs, and `Oreo/src/sim/ext_native.rs` tests only. No ABI schema, generated ABI, Rust engine production code, existing component, or `OreoScript` semantics were changed.

## 1. Result

`[OreoObjectExtension]` is now a first-class SDK authoring model. A partial class declares `[SaveField]` members and optional lifecycle overrides; the source generator supplies the base class, explicit field serialization, per-pack registration, a global hook relay and the pack state trailer. A pack containing **only** `[OreoObjectExtension]` classes (zero `[OreoExtension]` components, zero `Scripts=` INI entries) auto-loads and runs on real Techno frames in both NativeAOT and CoreCLR, with byte-identical state.

Added:

- SDK: `ObjectCategory`, `OreoObjectExtensionAttribute`, `OreoObjectExtension` base, `IOreoObjectExtensionState`, `OreoObjectPackHost`, `ExtensionContext.Ext<T>(handle)` / `ExtensionContext.ObjectHost`, `Techno.Ext<T>()`.
- Generator: object-extension accessor pass, validation diagnostics `OREO004`/`OREO005`/`OREO006`, pack registration, automatic relay calls, capability bits, `accepts_subject` gating, OEXT state trailer write/read.
- Samples: `extensions/samples/ObjectExtDemo` (three Techno extensions, no components), `Pack.ObjectExt` (NativeAOT), `Pack.CoreClr.ObjectExt`, `manifest.coreclr.objectext.json`.
- Rust real-frame tests: `sim::ext_native::tests::object_extension_roundtrip` (NativeAOT, env `OREO_EXT_TEST_OBJECT_EXT`) and `object_extension_roundtrip_coreclr` (CoreCLR bridge, env `OREO_EXT_TEST_OBJECT_EXT_CORECLR`), wired into `test-engine.ps1`; `Pack.ObjectExt`/`Pack.CoreClr.ObjectExt` wired into `build-and-test.ps1`.

## 2. Authoring model

```csharp
[OreoObjectExtension(Owner = ObjectCategory.Techno)]
public sealed partial class UnitCounterExt
{
    [SaveField] public long Counter;
    [SaveField] public string Tag = "new";

    public override void OnTechnoUpdate(long frame, ExtensionContext ctx) => Counter++;
}

// From another extension hook, a component, or an OreoScript:
var ext = ctx.Ext<UnitCounterExt>(handle);          // or ctx.Techno(handle).Ext<UnitCounterExt>()
ext.Counter++;
```

Rules:

- The class must be a concrete, non-generic, top-level `partial` class with a public parameterless constructor. Omit the base list; the generator emits `: global::Oreo.Extensions.OreoObjectExtension, global::Oreo.Extensions.IOreoObjectExtensionState`. Explicitly deriving from `OreoObjectExtension` is also accepted. Any other base is rejected by `OREO004`.
- `Owner` defaults to `ObjectCategory.Techno`; `Anim` and `Bullet` are also defined and wired (see §3).
- `Id` defaults to the full type name (`Namespace.Type`, no `global::`); `Version` defaults to `"1.0.0"`, `Schema` to `1`, `ResetOnConvert` to `false`. Duplicate explicit/default ids in one pack are `OREO005`.
- Each `[SaveField]` is one line; no dictionary, `WriteState`/`ReadState`, driver component, or INI `Scripts=` is required.
- One instance exists per (extension type, stable object handle). `OreoObjectExtension.Handle` exposes the current object's handle inside hooks. `ctx.Ext<T>(handle)` creates the instance on demand if no hook has run yet, and returns the same reference every time for that handle.
- `ctx` must be this pack's `ExtensionContext` (the generator attaches the pack host to the contexts it constructs for components, scripts and the relay). Calling `Ext<T>` on a context without an object-extension host, or with an unregistered `T`, throws `InvalidOperationException`; handle 0 throws `ArgumentOutOfRangeException`.

## 3. Generated behavior and hook mapping

The per-pack `OreoObjectPackHost` is created and populated in `oreo_ext_initialize` with direct `Register<T>(...)` calls (no reflection, NativeAOT-safe); `OreoExtShutdown` clears it. Registration and callback order is ascending `TypeId` ordinal. No author component is registered.

| `Owner` | Engine hook / trigger | Extension callback |
|---|---|---|
| Techno | 4 `ObjectCreated` (after Put + drain, still alive) | `OnTechnoCreated(ctx)` (instance exists from Put) |
| Techno | 14 `TechnoPut` | `OnTechnoPut(ctx)` |
| Techno | 6 `TechnoUpdate` | `OnTechnoUpdate(frame, ctx)` |
| Techno | 7 `TechnoLateUpdate` | `OnTechnoLateUpdate(frame, ctx)` |
| Techno | 15 `TechnoRemove` (before the instance is dropped) | `OnTechnoRemove(ctx)` |
| Techno | 5 `ObjectDestroyed`, or FrameEnd existence sweep, only if the instance is still stored | `OnTechnoDestroyed(ctx)` then drop |
| Techno | `Type` property (0) differs from the stored baseline, checked at Put and before each Update/LateUpdate | `OnConvert(oldType, newType, ctx)` |
| Techno | `Owner` property (1) differs from the stored baseline, same check points | `OnOwnerChanged(oldOwnerIndex, newOwnerIndex, ctx)` |
| Anim | 8 `AnimUpdate` / 9 `AnimLateUpdate` | `OnAnimUpdate(frame, ctx)` / `OnAnimLateUpdate(frame, ctx)` |
| Anim | 5 `ObjectDestroyed` or FrameEnd sweep | `OnAnimRemove(ctx)` then drop |
| Bullet | 10 `BulletUpdate` / 11 `BulletLateUpdate` | `OnBulletUpdate(frame, ctx)` / `OnBulletLateUpdate(frame, ctx)` |
| Bullet | 19 `BulletDetonate` | `OnBulletDetonate(ctx)` (state kept) |
| Bullet | 5 `ObjectDestroyed` or FrameEnd sweep | `OnBulletRemove(ctx)` then drop |

- **No author component or INI:** for a pack with object extensions the generator ORs the needed bits into `OreoRuntimeDescriptor.Capabilities` and makes `oreo_ext_accepts_subject` return 1 for hooks 6..11 of the categories present. Techno extensions bind bits `1,4,5,6,7,14,15` and accept hooks 6/7; Anim binds `1,5,8,9` and accepts 8/9; Bullet binds `1,5,10,11,19` and accepts 10/11. With zero components the runtime still exports the descriptor with `ComponentCount = 0` and dispatches its relay.
- **Conversion / owner change:** there is no dedicated engine convert/owner hook. Baselines (`LastType`, `LastOwner`) are captured at Put and at each update, and are serialized (§4) so a conversion or owner change that happens between save and load is still reported on the first update after load. `OnConvert` runs before that frame's `OnTechnoUpdate`; the default preserves all fields. With `ResetOnConvert = true`, the store replaces the instance with a fresh `T { Handle = handle }` (all fields, not only `[SaveField]`, return to initializers/defaults) and then calls `OnConvert` on the new instance. `OnOwnerChanged` never resets state. Type and owner are both observed per store before its update callback; callback order remains `TypeId` ordinal.
- **Cleanup:** `TechnoRemove` drops the entry after `OnTechnoRemove` (even if it throws). `ObjectDestroyed` checks Host `SubjectExists(kind, handle)` (0=Techno, 1=Anim, 2=Projectile) so a handle collision between kinds cannot delete a live instance. FrameEnd sweeps every store through `SubjectExists`; handles that vanished without a hook (notably Anim, which has no destroyed notification today) are removed after `OnAnimRemove`, and bullets after `OnBulletRemove`. Missing `SubjectExists` (older host) keeps entries rather than dropping them. Loading state clears and replaces all stores; shutdown clears everything. The synthetic `OreoScript`/auto-host machinery is untouched.

## 4. State format (OEX1 + tagged OEXT trailer)

`oreo_ext_save_state` still writes the unchanged `OEX1` header and component records, then the unchanged auto-script-host trailer if the pack has `[OreoScript]`s, then (for packs with object extensions) the `OEXT` trailer. State hash and `GameSnapshot` already carry these bytes, so no engine change was needed.

```
byte[4]  'O','E','X','T'          (0x4F 0x45 0x58 0x54)
i32      1                         OEXT trailer version
i32      TypeCount
repeat TypeCount times, TypeId ascending ordinal:
    BinaryWriter string  TypeId
    BinaryWriter string  Version
    i32                  Schema
    i32                  EntryCount
    repeat EntryCount times, Handle ascending:
        u64  Handle
        u64  LastType  (observation baseline, raw Techno type reference; 0 for non-Techno)
        u64  LastOwner (observation baseline, raw Owner property; 0 for non-Techno)
        i32  FieldDataLength
        byte[FieldDataLength]  generated WriteFields output
```

- Field order inside `FieldData` is declaration order. Supported `[SaveField]` types reuse the existing generator's `TryWriteType`/`TryReadType` set: `bool`, `byte`, `sbyte`, `short`, `ushort`, `int`, `uint`, `long`, `ulong`, `float`, `double`, `string` (BinaryWriter 7-bit-length UTF-8) and `OreoRandom` (`State` u64). Anything else on an object extension is `OREO006` (error), not silently skipped. Arrays/collections are not supported yet (see §7).
- `LastType`/`LastOwner` are SDK metadata, not `[SaveField]` data; persisting them is what makes `OnConvert`/`OnOwnerChanged` replay correctly after a snapshot load (covered by the tick-3 restore in the test).
- Load is strict: trailer magic/version, exact registered type count, every type id must be registered and unique, version+schema must match, handles non-zero and unique, entry data must be fully consumed, and the generated loader maps `InvalidDataException` to `OreoStatus.VersionMismatch`. A save with no OEXT trailer (older pack state under the same descriptors) clears the stores. The loader still rejects trailing bytes after the trailers.
- `ctx.Ext<T>` on-demand creation for a non-existent handle creates an entry that the next FrameEnd existence sweep removes (with the normal removal callback).

## 5. Generator diagnostics

- `OREO004 Invalid [OreoObjectExtension] class`: non-partial, abstract, static, generic, nested, missing public parameterless ctor, disallowed base, or bad `Owner`.
- `OREO005 Duplicate [OreoObjectExtension] id`: same resolved id from two types in the pack.
- `OREO006 Unsupported [SaveField] type on object extension`: names the class, field and type.
- Existing `OREO001`–`OREO003` component/script diagnostics and legacy generated code paths are unchanged; referenced metadata extensions are validated for shape without requiring syntax references.

## 6. Sample pack and deterministic real-frame ledger

`extensions/samples/ObjectExtDemo` contains only three extensions (no component, no `OreoObjectExtension` driver, no `Scripts=` in the test rules):

- `UnitCounterExt`: `[SaveField] long Counter`, `long Bonus`, `string Tag = "new"`; `Tag` becomes `put` at Put, `convert` on convert, `owner-<old>-<new>` on owner change. Credit markers to House 0 (Russians index 0): heartbeat `1`; `Counter==2` → `10+Bonus`; `Counter==4` → `30+Tag.Length+Bonus`; `Counter==5` → `50+Bonus` when `Tag=="owner-0-1"` else `5+Bonus`; `OnTechnoRemove` → `100+Counter`.
- `CounterAuditExt` (`[SaveField] long Audits`): in `OnTechnoUpdate` calls both `ctx.Ext<UnitCounterExt>(Handle)` and `ctx.Techno(Handle).Ext<UnitCounterExt>()`, asserts reference equality by throwing otherwise, then `Bonus++` and `Audits++`. It runs first (`CounterAuditExt` < `ResettableCounterExt` < `UnitCounterExt`), so `Bonus` already equals the current tick when `UnitCounterExt` reads it.
- `ResettableCounterExt` (`ResetOnConvert = true`, `[SaveField] long Count`): `OnConvert` pays `200+Count` (200 only if the reset happened), `OnTechnoUpdate` increments and pays `7` at `Count==2`.

Rules: `MTNK/HTNK/APOC`, no `Scripts=` anywhere. Spawn A=MTNK Russians 7,7; B=HTNK Americans 8,8; C=APOC Russians 9,9; House 0 baseline. Ledger asserted tick by tick:

| Step | Expected credits delta to House 0 | Why |
|---|---:|---|
| spawn A,B,C | 0 | Put/Created create instances and set Tag=put; no updates yet |
| tick 1 | 3 | heartbeat ×3 |
| tick 2 | 57 | UnitCounter `(10+2)×3=36`; Resettable `7×3=21` |
| tick 3 | 3 | heartbeat ×3; snapshot 3 saved here |
| convert A → HTNK, tick 4 | 315 | A UnitCounter `30+7("convert")+4=41`, B/C `30+3("put")+4=37` each; Resettable A reset then `OnConvert=200+0`; Audit Bonus→4 |
| set C owner → index 1, tick 5 | 82 | A `5+5=10`, B `5+5=10`, C `50+5=55` (`Tag=="owner-0-1"`); Resettable A `Count==2 → 7` |
| remove B, tick 6 | 107 | `OnTechnoRemove` `100+5=105`; A,C heartbeat `2` |
| spawn D=MTNK Russians 10,10 | 0 | new stable handle `id_d > id_c`; fresh `(0,0,"put")`; removed B's handle absent from all three stores |
| tick 7 | 3 | A,C,D heartbeat |
| tick 8 | 21 | A,C heartbeat `2`; D UnitCounter `10+2=12`; D Resettable `7`; snapshot 8 saved |
| tick 9 | 3 | heartbeat ×3 |
| tick 10 | 39 | A,C heartbeat `2`; D UnitCounter `30+3+4=37` |

Cumulative delta through tick 10 = **633**. State assertions at tick 8 (per type and ascending handle `[A,C,D]`):

- `UnitCounterExt`: `(8,8,"convert")`, `(8,8,"owner-0-1")`, `(2,2,"put")`.
- `CounterAuditExt`: `[8,8,2]`.
- `ResettableCounterExt`: `[5,8,2]` (A was reset to 0 at conversion then counted ticks 4..8 = 5).

Snapshot/replay assertions in the Rust test:

1. Restore the tick-3 snapshot, compare OEXT bytes and credits; replay convert/owner/remove/spawn and ticks 4..8; bytes equal the original tick-8 bytes, credits equal tick-8 credits; continue ticks 9..10 and get byte-identical tick-10 state and credits.
2. Restore the tick-8 snapshot (post-removal, post-respawn); replay ticks 9..10; byte-identical tick-10 state and credits; stable `state_hash()` in all runs.
3. NativeAOT writes its final framed state to `OREO_EXT_TEST_OBJECT_EXT_STATE_OUT`; the CoreCLR test reads that baseline from `OREO_EXT_TEST_OBJECT_EXT_NATIVE_STATE` and asserts exact equality (the CoreCLR run can also write its own copy with the same `STATE_OUT`).

The OEXT parser in the Rust test independently decodes the engine `state_bytes()` framing and asserts the OEXT trailer structure (type count, type order, version/schema, ascending handles, no trailing bytes), so the assertions do not just compare opaque blobs.

## 7. Limitations / deliberately not claimed

- **Real-frame coverage is Techno only.** `ObjectCategory.Anim`/`Bullet` and their relay hooks/cleanup are implemented in SDK + generator, but no sample extension or real-frame test exercises them in this round (the Techno track was the required working slice).
- **`[SaveField]` types** match the existing component generator: scalars + `OreoRandom`. Arrays/lists/dictionaries/enums and custom structs are not supported yet; the review's "basic collections" remain future work. Unsupported types fail with `OREO006` rather than silently dropping data.
- **Conversion/owner detection is update-observed**, not synchronous with the host command: callback fires at the next `OnTechnoUpdate`/`OnTechnoLateUpdate` after the change (or after load). Baselines are captured at Put and serialized. A type change between Put and the first update is detected; changes without any later update are not reported. `oldType`/`newType` are raw engine type references (same values as `Techno.TypeReference`); owner indices are 0-based house registration indices.
- **No fault isolation:** exceptions from extension callbacks propagate to the generated dispatch, which returns `OreoStatus.Internal` for that hook; removal/sweep paths still drop the entry via `finally`. There is no per-extension `Faulted` counter or auto-disable.
- **No scenario Start/End hook binding:** object extensions clean up through Put/Remove/ObjectDestroyed, FrameEnd existence sweeps, load reset and shutdown clear. If a host switches scenarios without FrameEnd or load, stale entries for vanished handles are removed by the next FrameEnd where `SubjectExists` can see the new world.
- **No performance claim/benchmark:** each Techno update runs two Host property reads per registered Techno extension for convert/owner observation plus a virtual call; FrameEnd sweeps stored handles with one `SubjectExists` per handle. This round validates semantics only.
- **Multi-pack:** each pack has its own `OreoObjectPackHost` and writes its own OEXT trailer, so stores and state stay pack-scoped; multiple packs containing extensions was not exercised by a dedicated multi-pack test. The same CLR extension type referenced by two packs gets separate instances per pack.
- Other engine hooks (damage decisions, fire-at, HouseUpdate, SuperWeaponLaunch, logic updates) are not mapped to object-extension callbacks; those remain the domain of `[OreoExtension]` components/`OreoScript`.

## 8. Validation

Runs performed on 2026-12-20 (Windows x64, shared worktree):

- **Targeted builds**
  - `dotnet build extensions/src/Oreo.Extensions.Sdk/Oreo.Extensions.Sdk.csproj -c Release --nologo` → success (0 warnings / 0 errors).
  - `dotnet build extensions/samples/ObjectExtDemo/ObjectExtDemo.csproj -c Release --nologo` → success; emitted `OreoExtensions.Accessors.g.cs` was inspected and contains the generator-added base/interface plus `Counter`, `Bonus`, `Tag` / `Count` / `Audits` field I/O.
  - `dotnet publish -c Release -r win-x64 --nologo` in `extensions/samples/Pack.ObjectExt` → success; NativeAOT shared library with zero components.
  - `dotnet build extensions/samples/Pack.CoreClr.ObjectExt/Pack.CoreClr.ObjectExt.csproj -c Release --nologo --no-incremental` → success.
  - Emitted `OreoExtensions.Runtime.g.cs` was inspected: `Capabilities = 0xC0F2UL` (bits 1,4,5,6,7,14,15), `accepts_subject` returns 1 for hooks 6/7 and 0 for 8..11, three `Register<T>` calls in `CounterAuditExt`, `ResettableCounterExt`, `UnitCounterExt` order, relay calls in every mapped hook case and `_objectHost.WriteState/ReadState` in the OEX1 save/load paths.
- **Rust compile**
  - `cargo check -p vera20k-core --lib --tests --offline` (from `I:\vera\Oreo`) → `Finished dev profile ... in 2m 49s` (no errors; only pre-existing warnings). This ran before the final parser/runner edits; the final test module was then compiled by `cargo test` (test binary rebuild `Finished test profile ... in 12m 49s` on the first build; incremental rebuild after the parser/baseline edits) and executed successfully, so the final code is compile-validated too.
- **Full build/probe script**
  - `& I:\vera\build-and-test.ps1 *> artifacts/object-extension-r55/build-and-test.log` → **exit 0**, final line `=== ALL BUILD AND PROBE CHECKS PASSED ===`; log confirms `Pack.ObjectExt -> ...\win-x64\publish\` (log lines 156–158). All 15 NativeAOT packs (including `Pack.ObjectExt`), CoreCLR packs (including `Pack.CoreClr.ObjectExt`), ext-native tests, bridge/manifest probes and packaged-layout probes passed; no existing probe regressed.
- **Focused real-frame tests** (packs republished by `build-and-test.ps1`; state artifact paths under `artifacts/object-extension-r55/`)
  - NativeAOT: `OREO_EXT_TEST_OBJECT_EXT=<Pack.ObjectExt publish dll>` `OREO_EXT_TEST_OBJECT_EXT_STATE_OUT=...\state-native.bin` → `test sim::ext_native::tests::object_extension_roundtrip ... ok`, `1 passed; 0 failed; ... finished in 0.71s` (direct test binary while another agent's cargo job held the shared build-directory lock).
  - CoreCLR bridge: `OREO_EXT_TEST_OBJECT_EXT_CORECLR=extensions/samples/manifest.coreclr.objectext.json` `OREO_EXT_TEST_OBJECT_EXT_NATIVE_STATE=...\state-native.bin` `OREO_EXT_TEST_OBJECT_EXT_STATE_OUT=...\state-coreclr.bin` → `test sim::ext_native::tests::object_extension_roundtrip_coreclr ... ok`, `1 passed; 0 failed; ... finished in 0.79s`.
  - Cargo-invoked reruns of both tests (after the shared lock cleared) also passed: native log `focused-native.log` → `object_extension_roundtrip ... ok`, `finished in 0.72s`; CoreCLR log `focused-coreclr.log` → `object_extension_roundtrip_coreclr ... ok`, `finished in 1.14s`.
  - Both final state baselines: **538 bytes**, SHA-256 `5514A5D38E5EAA8D044384F2719D14D0D255D6B92356F48763927318AF312A95`; CoreCLR run asserted byte equality with the NativeAOT baseline inside the Rust test. The Rust parser also asserted OEX1/OEXT structure and ascending handle order independently of C#.
- **Full `test-engine.ps1 -Full`**: `& I:\vera\test-engine.ps1 -Full *> artifacts/object-extension-r55/test-engine.log` → **exit 0**, `=== ENGINE REGRESSION CHECKS PASSED ===`. The new env sections ran and passed inside the script: `object_extension_roundtrip ... ok` (finished in 0.66s, rewrote the 538-byte `state-native.bin` with the same SHA-256) and `object_extension_roundtrip_coreclr ... ok` (0.72s, still byte-equal to NativeAOT). Full suite: **6520 passed / 11 failed (the pre-existing WAIVED D4 baseline) / 605 ignored = 7136 total**; script reported `full suite: 6520 passed / 11 failed (known baseline: 11)`. No new failures; the two new tests account for +2 passing tests. The earlier `Pack.All` ext_native section also passed (45 passed). The full log is `artifacts/object-extension-r55/test-engine.log`; details are in `artifacts/object-extension-r55/REPORT.md` §6.2.

# Round 46 QA — Strongly Typed C# SDK Facade

Audit target: `I:\vera` at `cacd001` (Round 46) and `I:\vera\Oreo` at `8191e51` (Round 46).

Method: read-only source audit. I did not modify tracked files, rebuild, or rerun the engine suite; I reviewed the existing `artifacts/round46-build-and-test.log` and `artifacts/round46-test-engine.log`. While this audit was running, uncommitted Round 47 work appeared in both worktrees (`TypedApi.cs` +2 lines, many new files, `ext_native.rs` edits). All line numbers below are for the Round 46 commits (`git show cacd001:...` / `git show 8191e51:...`), not the moving worktrees.

Verdict: no wrong action/property ID or normal-path 1C overlay bug was found in the typed facade. I found one real input-validation hole that can silently change ownership, plus exception-classification, documentation, and regression-coverage defects.

## Findings

### F1 — Major: `Techno.Owner = house` accepts an unbound or foreign-context `House` and silently writes its index

Evidence:
- `TypedApi.cs:184` `House.PackedReference => (1L << 47) | (uint)Index` never touches `_context`.
- `TypedApi.cs:295-299` `Owner` setter calls `Set(OreoProperty.Owner, value.PackedReference, ...)` with no binding check.
- Contrast `TypedApi.cs:453-454`, where `CreateObject` does check `ReferenceEquals(house.Context, this)`.
- `specs/api/README.md:76` explicitly promises `ArgumentException` for "a `House` from another context"; `DEVIATIONS.md:330` promises `ArgumentException` for invalid/foreign arguments.

Concrete failure:
```csharp
House h = default;                 // or h = otherContext.Houses[0];
context.Techno(call.Subject).Owner = h;
```
`default(House)` has `Index == 0`; the setter queues Owner = `0x0000_8000_0000_0000`. Host `safe_handle_set` property 1 (`ext_native.rs:1145-1152`) accepts bit 47 + index 0 for any context that has a house 0, and drain `apply_host_set` property 1 (`ext_native.rs:2170-2191`) runs `change_owner_with_rules`. On an American tank this silently transfers ownership to house registration 0 at drain instead of throwing. A foreign `House` with index N likewise targets local index N. `House.Credits`/`AddMoney`/`LaunchSuperWeapon`/`AllowType` all go through the `Context` getter and do throw for an unbound House, so this hole is specific to the Owner setter.

Related lower-impact gap: `Techno.Modify(..., Techno? source)` at `TypedApi.cs:401-406` passes `source?.Subject ?? 0` without checking that `source` belongs to `Context`; host `host_modify` (`ext_modules.rs:168-223`) records the raw source without decoding/validating it.

Fix: add an internal `House.TryGetContext(out ExtensionContext)` (or similar) that does not throw, and in the `Owner` setter throw `ArgumentException(nameof(value))` when the House is unbound or bound to another context. Use the same helper in `CreateObject`. Validate `source` provenance in `Modify`.

### F2 — Minor: `CreateObject(..., default(House))` throws `InvalidOperationException` instead of the documented `ArgumentException`

Evidence: `TypedApi.cs:453` evaluates `house.Context`; `TypedApi.cs:183` throws `InvalidOperationException("This House value is not bound to an ExtensionContext.")` when `_context == null`. `specs/api/README.md:76` documents invalid arguments as `ArgumentOutOfRangeException`/`ArgumentException`.

Concrete failure: `context.CreateObject(MapCell.At(5, 5), ObjectType.FromIndex(0), default);` throws `InvalidOperationException` before the foreign-context check. A caller following the documented error contract and catching `ArgumentException`/`ArgumentOutOfRangeException` misses it. (Calling `Credits`/`AddMoney`/etc. on `default(House)` also throws `InvalidOperationException`; that is less surprising for an unbound handle, but the typed docs do not mention it.)

Fix: distinguish "unbound/foreign House argument" from "host refused a queued write"; throw `ArgumentException` for the former. Document unbound-handle behavior on `House` consumers.

### F3 — Minor: host-validated invalid arguments surface as `InvalidOperationException`; `MissionType.None` and rule-table index ranges contradict the documented error contract

Evidence: `TypedApi.cs:473-483` collapses every nonzero host status from `TrySetProperty`/`TryAction` into `InvalidOperationException`; `specs/api/README.md:76` and `DEVIATIONS.md:330` say invalid/out-of-range arguments throw `ArgumentOutOfRangeException`/`ArgumentException`, and only host refusal throws `InvalidOperationException`.

Concrete paths:
- `tank.Mission = MissionType.None;` — `None = 255` is defined at `TypedApi.cs:9`, so the `Enum.IsDefined` check at `TypedApi.cs:312-314` passes; host `safe_handle_set` property 12 (`ext_native.rs:1153-1159`) calls `MissionType::from_id(255)`, which returns `None` (`mission_data.rs:123-...`, only 0..31 accepted), returns status 5, and the setter throws `InvalidOperationException`. `MissionType.None` is readable from the getter but can never be assigned.
- `context.Houses[1].AllowType(ObjectType.FromIndex(999_999))` — `FromIndex` only rejects negatives (`TypedApi.cs:109-113`); host `safe_handle_action` case 1016 (`ext_native.rs:1027-1031`) returns status 5 → `InvalidOperationException`. The same happens for `ConvertTo` (`ext_native.rs:1080-1084`), `CreateObject` (`ext_native.rs:1008-1009`), `PlayAnimation`/`AttachAnimation` (`ext_native.rs:957-961`, `881-885`), and `LaunchSuperWeapon(999)` (`ext_native.rs:911-916`).
- `context.SetVariable(150, 1)` / `SetVariable(500, 1)` — host precheck (`ext_modules.rs:105-118`) returns status 5 → `InvalidOperationException`. Also `TypedApi.cs:443` says "stock 0..150", but the host stock ranges are `0..100` and `100..150` exclusive (`ext_modules.rs:393-394`, `2705-2718`), i.e. 0..149; 150 is never valid.

Fix: decide and document the boundary. At minimum reject `MissionType.None` explicitly with `ArgumentOutOfRangeException`; either validate other statically knowable invalid arguments client-side or expose the raw host status internally and map InvalidArgument-style failures to `ArgumentOutOfRangeException`. Correct the SetVariable doc to "stock 0..149".

### F4 — Minor: typed `Ammo` silently clamps out-of-range values and is asymmetric for objects without an ammo component

Evidence: `TypedApi.cs:340-348` has no XML docs and only rejects negative values. Host enqueue validation for property 16 checks only that the component exists (`ext_native.rs:1166-1170`); drain clamps to `0..=maximum` (`ext_native.rs:2134-2143`, `ammo.rs:132-137`). This clamp is documented only for the raw `TrySetProperty` (`Component.cs:138-142`), not on the typed property; `specs/api/README.md:76` broadly says invalid arguments throw.

Concrete failures:
- On an MTNK with maximum 20, `tank.Ammo = 999;` returns normally (no exception), queues the set, and the next callback reads `20`. A caller expecting typed argument validation gets silent clamping.
- For an object whose `entity.ammo()` is `None`, `int a = tank.Ammo;` returns `0` because host `host_get` maps `None` to 0 (`ext_native.rs:2387`), but `tank.Ammo = a;` throws `InvalidOperationException` because the setter path returns status 3 (`ext_native.rs:1166-1170`). The read/write pair is not round-trippable and `0` is ambiguous between "empty" and "no ammo component".

Fix: document clamping and missing-component behavior on the typed property (or reject values above the read maximum / reject setting when no component), so typed callers do not rely on undocumented raw semantics.

### F5 — Nit: `HealthPercent` getter can throw `OverflowException` after a legal typed `Health` write

Evidence: `TypedApi.cs:264-271` accepts any non-negative `int` for `Health`; host drain sets it verbatim (`ext_native.rs:2124-2132`). Host `host_get` property 5 computes `health * 100 / strength` in `i64` (`ext_native.rs:2360-2367`); `TypedApi.cs:274-276` then does `checked((int)...)`.

Concrete failure: for a rule object with `Strength=50` (fixture rules in the tree include small strengths), `tank.Health = int.MaxValue;` is accepted and committed. On the next callback `tank.HealthPercent` asks the host for `2147483647 * 100 / 50 = 4,294,967,294`, and the checked cast throws `OverflowException`, which is not among the typed API's documented exceptions. Fix: return `long`, saturate, or reject Health values that make the percent exceed `Int32`.

### F6 — Minor: several Round 46 claims are not actually asserted; the new test would not catch miswired typed Damage/Teleport/Modify/AllowType/Ammo

Concrete gaps:
- **Typed Damage is not tested at all.** `ext_native.rs:6145-6150` says the probe "then Damages and Removes the original tank", but `TypedApiProbeComponent.cs:97-111` only reads getters, sets `Verified = 1`, and calls `tracked.Remove()`; the probe's own XML (`TypedApiProbeComponent.cs:16-18`) says typed Damage is deliberately omitted. Raw ActionProbe covers raw Damage, not `Techno.Damage`. (Static review found `Damage(1006)` packing correct.)
- **Teleport is unasserted.** `TypedApiProbeComponent.cs:13-16,79` queues `Teleport(At(10,10))` in a fixture with no locomotor rules; the probe states the final cell is not asserted and the drain can only log a failure. A regression in `MapCell.PackedReference` that still passes enqueue is not caught here.
- **Modify and AllowType are only "accepted at enqueue".** `TypedApiProbeComponent.cs:84,88` queue them, but the Rust test never observes a modifier effect or allow-type effect. Since drain failures are only logged (`ext_native.rs:1296-1304`, `1345-1363`), a wrong `ModifierStat` ID or type packing in these calls would still let the test pass. I verified the constants against `wasm-ext`/`host_modify` statically, but the test does not.
- **Ammo setter is a no-op in the test.** `TypedApiProbeComponent.cs:81` sets `tank.Ammo = 20`, while `[MTNK]` is authored with `Ammo=20` (`ext_native.rs:6169`) and `TechnoAmmo::from_type`/`new` starts at `current = max` (`ammo.rs:45-60`). The phase-1 check `tracked.Ammo != 20` (`TypedApiProbeComponent.cs:104`) would still pass if the setter did nothing. Set a distinct value such as 7 and assert 7 (and optionally assert clamp behavior separately).
- **Same-callback 1C reads are recorded but never checked.** `TypedApiProbeComponent.cs:29-49,71-86` saves `BeforeHealth`, `SameCallbackHealth`, `SameCallbackCredits`, `CommittedHealth`, but neither the probe nor `typed_csharp_facade_roundtrip` (`ext_native.rs:6152-6227`) asserts them. The test would still pass if typed `Health` or `Credits` reads overlaid queued writes in the same callback, contradicting `DEVIATIONS.md:331` ("同回调读旧值"). `SafeDispatchProbeComponent` does gate same-callback Health, but no typed test gates same-callback Credits; that property is covered only by raw host tests.
- **Created-object identity is under-asserted.** `ext_native.rs:6199-6210` checks only that one entity remains and its id differs from the original; it does not assert the created object's owner, type, or cell despite the message "one Russian tank". A `CreateObject` house/type packing regression that still creates one object would pass. (Static review found the `(house << 32) | type` packing correct.)

Fix: gate Phase 0 on `SameCallbackHealth == BeforeHealth && SameCallbackCredits == BeforeCredits` before setting `Phase = 1`; set Ammo to a distinct value; assert the created entity's owner/type/cell; fix the `ext_native.rs:6148` comment; add typed Damage/Kill/Teleport/Modify/AllowType coverage or document them explicitly as raw-only/untested.

### F7 — Nit: migrated probes preserve the original gates, but "receipt" fields are now hard-coded constants

Evidence: original `ReentrancyProbeComponent` stored the actual `TryAction` receipt in `NestedCredits`; the migrated code (`ReentrancyProbeComponent.cs:38-43`) sets `NestedCredits = 1` unconditionally after typed `AddMoney`. `SafeDispatchProbeComponent.cs:75-79` sets `HealReceipt = 1`/`RemoveReceipt = 1` after void typed calls. The XML at `ReentrancyProbeComponent.cs:7-11` still says the probe "receives only the accepted receipt 1", which the typed API does not return.

This is not a functional regression: typed methods throw on refusal, the host's accepted receipt is 1, and the saved-state values are not asserted by the tests. However these `[SaveField]` values no longer observe the host. Update names/comments or keep a raw call where the receipt itself is the subject under test.

## Verified OK

- **Raw API compatibility:** the Round 46 `Component.cs` change is only `+using System.ComponentModel`, `partial` on `ExtensionContext`, and `[EditorBrowsable(EditorBrowsableState.Never)]` on `TryGetProperty`/`TrySetProperty`/`TryAction`/`TryModify`; signatures and bodies are unchanged. Existing raw probes still compile and pass per the Round 46 logs. EditorBrowsable is an IDE hint only, so source/binary compatibility is preserved.
- **Typed layer is 1C by construction:** every getter calls `GetRaw` → `TryGetProperty` → host `Get`; every setter calls `SetRaw` → `TrySetProperty` → host `Set`; every verb calls `QueueAction`/`TryModify` → host `Action`/`Modify`, and returns `void` or ignores the receipt. There is no client-side cache, staged value, or projected readback. The shim itself cannot overlay; host `host_get` (`ext_native.rs:2283-2397`) reads the authoritative world and Money(82) is resolved before entity lookup (`2310-2321`). `House.Credits` uses that read-only path.
- **IDs and operand packing checked one by one against the host:** Heal(1007, subject, amount), Damage(1006, subject, amount), Kill(1005, subject, 0), Remove(1004, subject, 0), Teleport(1010, subject, cell-ref), FireWeapon(1000, subject, slot 0/1), ConvertTo(1035, subject, type index), PlayAnimation(1002, current cell-ref from Get(9), anim index), AttachAnimation(1003, subject, anim index), Modify callback (`FirepowerMultiplier` etc. = property 38..43 names in `ext_modules/modifiers.rs:243-264`, ops 0/1/2, frames −1 → unlimited, source 0/group 0), AddMoney(1015, house ref, amount), LaunchSuperWeapon(1001, house ref, order index), AllowType(1016, house ref, type index), CreateObject(1008, cell ref, `(house<<32)|type`), DetonateWarhead(1026, cell ref, damage), SetVar(1024, var id, value). No wrong constant or shifted field found.
- **Encoding matches the host:** house ref is bit 47 | index (`TypedApi.cs:184` vs `ext_modules.rs:410-414`); cell ref is `(2<<48)|(x<<16)|y` (`TypedApi.cs:147,140-145` vs `ext_modules.rs:1122-1124,1152-1185`); property IDs match `PROPERTIES` in `wasm-ext/src/lib.rs:232-332` including Money(82), Ammo(16), Cloaked(25), Mission(12), Rank(14); `ModifierStat` 38..43 matches the wired stat names.
- **Rank mapping is correct:** host getter returns 0/100/200 (`veterancy.rs:33-37,96-98,358-363`), setter maps Rookie/Veteran/Elite to 0/1/2 (`TypedApi.cs:318-338`), host accepts 0..2 and applies rookie/veteran/elite (`ext_native.rs:1161-1165,2158-2168`). The typed round-trip test does exercise Veteran.
- **Mission IDs match** the rules table 0..31 plus `None=255` (`mission_data.rs:40-105`). Only the `None` assignment exception classification is an issue (F3).
- **Migrated probes keep the original gates:** raw owner `0x800000000000` (bit47 + index0) is `context.Houses[0]`, AddMoney target `0x800000000001` is `Houses[1]`, raw cell `0x0002_0000_0004_0004`/`_0007_0007` are `MapCell.At(4,4)`/`At(7,7)`. `SafeDispatchProbeComponent` retains before/same-callback 250, committed 257, nested heals and 7-credit proof, and adds the nested `Remove()` status-9 refusal as an extra gate. `ReentrancyProbeComponent` retains the owner/cell gate, +777 queue and failure-only log; catching `InvalidOperationException` is the typed equivalent of the old `TryAction == false` branch. No original assertion was dropped.
- **Existing evidence reviewed:** `artifacts/round46-test-engine.log` shows Pack.All 37 passed including `typed_csharp_facade_roundtrip`, then the dedicated typed-facade run `1 passed`, safe-dispatch nested test passed, full suite 6504 passed / 11 known baseline failed / 605 ignored; `artifacts/round46-build-and-test.log` ends with `ALL BUILD AND PROBE CHECKS PASSED`. I did not rerun these. Note the typed test is vacuous inside the Pack.All pass because `OREO_EXT_TEST_TYPED_API` is unset there; the dedicated invocation is the one that proves the real-frame scenario.


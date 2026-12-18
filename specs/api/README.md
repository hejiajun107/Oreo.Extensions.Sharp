# API schema v0 notes

`oreo-ext-api-v0.json` is the canonical draft of the C# extension API schema.

## Conventions

- Hook IDs in this file are the C# native extension namespace (separate from wasm event IDs).
- Property/action IDs that overlap `wasm-ext` keep the same numbers/semantics where possible; new entries append.
- Hook ids 1–18 follow the M0/M1 names; hooks 22 (`ProjectileFrame`) and 23 (`Launch`) extend the table for the projectile decisions.
- ABI descriptor `OreoComponentInfo` is 32 bytes: `id`, `version`, `flags`, `schema`, `reserved`.

## Implemented in the prototype (`I:\vera\extensions`, `I:\vera\ext-native`, `I:\vera\ext-coreclr-bridge`)

- **Hooks**
  - 1 `FrameEnd`（world context + safe dispatch）；4–23 as listed; **2 `ScenarioStart` / 3 `ScenarioEnd` are deferred** (not in schema `hooks[]` or engine callsite; SDK constants/generator cases remain reserved). D19 is **PARTIAL**, not complete: restoring Hook 2/3 needs a buildable client crate (`src/i18n/vera20k.en.ini` is missing in this snapshot) and the real scenario start/end callsites.
  - 4 `ObjectCreated` (reveal/put point in this prototype), 5 `ObjectDestroyed` (UnInit), 19 `BulletDetonate` (commit_logic_projectile_detonations)
  - 6/7 `TechnoUpdate`/`TechnoLateUpdate`, 8/9 `AnimUpdate`/`AnimLateUpdate`, 10/11 `BulletUpdate`/`BulletLateUpdate`, 12 `HouseUpdate`
  - 13 `SuperWeaponLaunch`, 14/15 `TechnoPut`/`TechnoRemove`
  - 20/21 `LogicUpdate`/`LogicLateUpdate` (Triggers start / after Factories)
  - 16 `TechnoReceiveDamage` (pre-shield entry), 17 `TakeDamage` (final settled damage), 18 `TechnoFireAt` (pre-fire notification, after admission in the prototype)
  - 22 `ProjectileFrame` (56-byte wasm `ProjectileStep` prefix + handled; 16.16 velocity, SET_DATA, ±2048 position clamp)
  - 23 `Launch` (wasm `PathSpec`, 1..16 points; weapon/warhead/projectile-type indexes mapped)
- **Binding filter**: `[OreoHookBinding(...)]` generates `IsHookBound` and `FilterComponents` in the generated runtime; CoreCLR generated dispatch shares it.
- **Save/load boundary hooks**: generated `WriteState`/`ReadState` call `OreoExtensionBase.OnSaveState(BinaryWriter)` after writing `[SaveField]` values and `OnLoadState(BinaryReader)` after reading them. These run only when the runtime's `oreo_ext_save_state`/`oreo_ext_load_state` runs (engine `state_hash`, `GameSnapshot` save/load, `state_bytes()`), never from per-object hooks.
- **Host API** (`OreoHostApi` = 80 bytes):
  - `frame`, `random`, `log`
  - `get`: Type(0, `type_ref(NAME_TECHNO_TYPE, handle)`), Owner(1), Category(2), Health(3), Strength(4), HealthPercent(5), X(6), Y(7), Z(8), Cell(9), Mission(12), Target(13), Rank(14), Ammo(16), Cloaked(25), TypeNameHash(26 = FNV-1a 64-bit hash of the interned type name, matching `ScriptManager.HashTypeName`)
  - `set`: Owner(1, value = house reference, via change_owner_with_rules), Health(3), HealthPercent(5, value*strength/100), Mission(12, value = MissionType id, queued through queue_order_mission), Rank(14, 0 = rookie, 1 = veteran, 2 = elite), Ammo(16, clamped to the entity's current max)
  - `action`: FireWeapon(1000, target = shooter object, value = weapon slot 0/1, aims at the entity's current attack target via commit_fire_visit FireVisit::Direct), LaunchSuperWeapon(1001, target = house reference, value = superweapon order index, fires at the house base center via fire_super_weapon), SpawnAnim(1002, target = cell reference, value = animation type index, house none, via trigger_play_anim_at_cell), AttachAnim(1003, target = object, value = animation type index, hold = false, via held::spawn_attached_anim), Remove(1004, via uninit_with_context; re-entrant hook dispatch supported), Kill(1005, via direct_receiver + commit_direct_damage_receiver with C4Warhead and ignore_defenses), Damage(1006, value = damage through direct_receiver + commit_direct_damage_receiver with the first warhead at index 0), Heal(1007), CreateObject(1008, target = cell reference, value = packed (house index << 32 | object type index), via construct_object_limbo_at_height + reveal_constructed_object_at_coord_with_overlay_context, result = placed object id), SetMission(1009, value = MissionType id, queued through queue_order_mission), Teleport(1010, target = ground Unit/Infantry, value = cell reference (kind bits 48..52 = 2), via chrono_warp_coord + foot_chrono_warp_to), AddMoney(1015, target = house reference), AllowType(1016, target = house reference, value = object type index, allow = true via held type rule), SetOwner(1017, value = house reference, via change_owner_with_rules), Modify(1022, target = object or house reference, value = packed (frames i16 << 48 | op << 40 | property id << 32 | amount i32); origin ModuleSource::Map, result = modifier handle), SetVar(1024, target = variable id, value = value; global-scope variables only via write_module_var), DetonateWarhead(1026, target = cell reference, value = damage, apply_area_damage at the cell center with the first warhead at index 0), Log(1034, logs value through the `oreo_ext` target and returns it), Convert(1035, value = object type index in `rules.all_objects()`, via convert_techno_type)
  - `modify`: direct `modify(subject, property, op, value, frames, source, group) -> handle` callback (`ExtensionContext.TryModify`); property uses the same wired stat names/ids as `Modify` (38–43 etc.), op 0=Add/1=Multiply/2=Override, negative frames = unlimited, optional source object reference/group; origin `ModuleSource::Map`; rate refresh and `ModifierStart/Stacks/Expire` events are emitted like the action path.
  - Unsupported property/action ids return non-zero; Type uses `type_ref(NAME_TECHNO_TYPE, handle)`.
  - Reentrancy guard: host get/set/action return `7` when the hook dispatch nesting exceeds 32 (`MAX_WORLD_REENTRANCY_DEPTH`); callbacks on a non-hook thread see no thread-local world and return `2`.
  - Hook capability mask: `OreoRuntimeDescriptor.capabilities` bit `hook_id` (1..=23) declares that a component may handle that hook (generator aggregates `[OreoHookBinding]`; unbound/empty = all 1..=23; legacy `0` is treated as all). The engine uses it to keep parallel object-turn/flight paths enabled when only non-per-object hooks (e.g. only `FrameEnd`) are bound; CoreCLR multi-pack OR preserves legacy `0` = all.
- **Lifecycle / state**:
  - C# DP-style `OreoComponent`/`GameObject`/`WaitFrames` coroutine prototype
  - OEX1 component state format; generated `OreoManagedEntry` facade and native CoreCLR bridge via `hostfxr`
  - `ScriptManager` state is binary v3 (attached + pending entries in deterministic handle/script-id order), written through `OnSaveState`/`OnLoadState` at the real save boundary; the former per-update `ScriptState` Base64 field and `SaveState()`/`LoadState(string)` helpers are removed. `ReadState` updates live attached entries in place, instantiates missing attached entries through `BindScript` factories (calling `OnAttach` with the load context), falls back to pending when no factory exists, clears old pending bytes, and silently removes live attached scripts absent from the loaded state
  - Engine `state_hash` mixes native state bytes; `GameSnapshot` carries `ext_native_state` and restores it via `load_state`.
- **Manifest/config discovery**:
  - spec RID-map form (`runtimes.win-x64`/`linux-x64`/`coreclr`) and legacy runtime array form
- `bridge`/`runtimeconfig` for `coreclr` entries
- `packs` array for multi-pack `coreclr` entries (`path` optional; shared `runtimeconfig` from the first pack unless explicit; `sha256` checks the first pack)
  - `trust=untrusted` rejection, relative path escape rejection, `sha256` verification, `(id, version, schema)` component matching (`schema=0` wildcard)
  - `Mods/<Mod>/extensions/manifest.json` scanning via `--mods-dir` / `OREO_NATIVE_EXTENSIONS_MODS_DIR` / default `Mods`,`mods`; explicit env overrides auto discovery.
- **Engine integration tests**:
  - `sim::ext_native::tests` with `OREO_EXT_TEST_RUNTIME=Pack.All`: real frames, Host API reads/writes, Remove re-entrancy, state export, snapshot save/load restore.
  - manifest multi-pack CoreCLR bridge real-frame test (`OREO_EXT_TEST_MANIFEST=manifest.coreclr.multipack.json`).
  - ActionProbe / UtilityProbe / ConvertProbe (`OREO_EXT_TEST_ACTION_PROBE=Pack.ActionProbe`): real-frame coverage of all 19 actions — ZActionProbe (Log, AddMoney, SetMission, SetOwner, Remove, Heal, Teleport, Damage, Kill), UtilityProbe (Modify, DetonateWarhead, AllowType, SpawnAnim, AttachAnim, FireWeapon, LaunchSuperWeapon, SetVar, CreateObject), ConvertProbe (Convert).
- **M3 UI prototype**: `UiNode`/`UiStateTemplate`/`UiDrawList`/`UiRenderer`/`UiInput`/`UiInteraction` (hover/press/release-click + `OnClick`, `Focusable`, Tab focus cycling, Enter activation) + software PPM renderer `UiSoftwareRenderer` (`artifacts/ui-preview.ppm` / `.png`, `artifacts/ui-preview-clicked.ppm` / `.png`).
- **Instance-script MVP**: `OreoScript` + `ScriptManager` (`ScriptInstance.cs`) with per-handle buckets (`Dictionary<ulong, HandleEntry>`; attached/pending scripts sorted by `ScriptId` ordinal) and no per-object whole-table scans. Instance state is binary v3 written only at the component save boundary through `OnSaveState`/`OnLoadState`; `BindScript(scriptId, factory)` restores attached instances immediately on a fresh runtime, while scripts without a factory keep pending bytes until they attach. `ReadState` reconciles stale attached instances silently (no `OnRemove` side effects). Per-instance fault isolation (`Faulted` persisted), Remove lifecycle via `OnObjectDestroyed`/`HookBulletDetonate` → `RemoveAll` → `OnRemove`, Convert via `ObserveType` → `OnConvert`, Owner change via `ObserveOwner` → `OnOwnerChanged`, SuperWeapon `OnLaunch` via `HookSuperWeaponLaunch` keyed by `(house << 32) | super_type`, Projectile/Bullet `OnUpdate` via `HookProjectileFrame` keyed by bullet subject, and **L2 type bindings** via `ScriptManager.HashTypeName`/`BindType(typeName, factory)`/`SyncTypeBindings(handle, typeNameHash, context)` using `OreoProperty.TypeNameHash` (26); `ScriptsDemo`/`Pack.Scripts` includes corresponding probes (`TypeBindingProbeComponent`, `TypeBoundScript`) and registers Counter/Faulty/SuperWeapon/Projectile/TypeBound script factories, with TypeBindingProbe state persisted too and now routed through the minimal engine-assisted type filter (Round 17); verified by ten real-frame script tests (`script_instance_state_persists_and_restores`, `script_state_load_reconciles_stale_attached`, `script_snapshot_replay_with_type_binding`, `script_snapshot_projectile_replay`, `superweapon_script_instance_launch`, `projectile_script_instance_frame`, `projectile_non_detonation_cleanup`, `convert_script_instance_lifecycle`, `owner_script_instance_lifecycle`, `type_binding_auto_attach_by_type_name`), the direct `ScriptManager` check in `artifacts/script-state-check`, and `bench-scripts.ps1` (16 → 48 MTNK scaling). `script_snapshot_replay_with_type_binding` loads a full `GameSnapshot` through `GameSnapshot::load_validated` (the validated path invokes native `load_state_bytes`; the unchecked `GameSnapshot::load` does not restore extension state) and replays one tick on a synthetic MTNK+GRIZ+SuperWeaponScript arena; `script_snapshot_projectile_replay` does the same for an in-flight ProjectileScript (frame 1 +3, snapshot, replay frame 2 without repeating payment). Extension state bytes and credits match the original continuation, while the synthetic arena requires test-only logic-membership resync and does not reproduce the full simulation `state_hash` (D3/D4 world-cache limitation, outside the extension slice).

## Not yet implemented / known limits

> 结构化偏差登记见 `I:\vera\DEVIATIONS.md`；以下为 API 视角的限制摘要。

- Modifiers are reachable through both the `Modify` action (1022) and the standalone `modify` Host callback (`ExtensionContext.TryModify`, with `source`/`group` operands); both insert `ModuleSource::Map` modifiers into `ModifierStore` and refresh rates/events as documented above. D20 safe-mode projection limits still apply (provisional token, deferred visibility).
- All 19 actions have dedicated real-engine frame assertions through the three ActionProbe components (plus ShieldComponent real-frame calls and fake-host probe fallback).
- Engine-level regression: full 7096 core tests currently give **6480 passed / 11 failed / 605 ignored**; the 11 failures are known snapshot-baseline issues (6 `.sav` fixture decode mismatches, 2 object_turn ceilings, 3 gameplay snapshot tests). No real retail match/save regression is run in this incomplete Oreo source snapshot.
- M3 UI is an SDK-level node tree + batch command prototype with a software preview; it is not yet wired into Oreo's `veraui.ini`/`[VeraUI]` parser, GPU draw passes, or real input event routing.
- The UI integration design draft (frozen SDK preview; mapping to Oreo `Gui`/`[VeraUI]`/`HudPaint`/input routing with `Submit`/`PollInput`/`QueryScreen` and Phase A headless → Phase B real integration) is in `specs/ui-integration.md` (D1 still `OPEN`).
- CoreCLR bridge configuration still uses env (`OREO_CORECLR_PACK`, `OREO_CORECLR_RUNTIMECONFIG`) for bridge loading in the probe; manifest `coreclr` selection sets those from the manifest in both `ext_probe` and engine `ext_native`. `OREO_CORECLR_PACK` may list several `;`-separated packs (shared runtimeconfig); manifest `coreclr` entries support a `packs` array (one runtimeconfig for all packs; `sha256` checks the first pack). Both framework-dependent (`artifacts/dist/OreoSampleCoreClr/`, generated by `build-and-test.ps1`) and self-contained (`artifacts/dist/OreoSampleCoreClrSelfContained/`, generated by `package-selfcontained.ps1` which bundles the .NET 10 shared runtime + hostfxr) layouts are verified by `ext_probe --manifest` **without external env**: `ext_probe` and engine `ext_native` auto-select a manifest-sibling `runtime/` bundle (`DOTNET_ROOT`/`OREO_HOSTFXR` set automatically) and fall back to framework-dependent otherwise; explicit `OREO_HOSTFXR`/`DOTNET_ROOT` take precedence. Engine `Mods/` auto-discovery is verified by `mods_dir_auto_discovery_loads_manifest` (no `OREO_NATIVE_EXTENSIONS*` env); full Oreo app startup launch/error fallback is still not verified in this incomplete snapshot. The bridge is Windows x64-only and same-hook results in multi-pack are last-pack-wins.
- `ProjectileFrame`/`Launch` payload fields are prototype-shaped; final schema alignment with wasm appendices is still pending for `data` semantics and `Launch` payload reference encoding.

### ProjectileFrame / Launch payload mapping (D8)

- **Hook 22 `ProjectileFrame`**
  - Input payload: `subject:u64` (bullet handle), `elapsed:i64`, `x/y/z:i32` (leptons).
  - Result: `flags:i32`, `velocity:[i32;3]` (16.16 lepton/frame; `SET_VELOCITY=2`), `position:[i32;3]` (`SET_POSITION=4`), `data0:u64`/`data1:u64` = the wasm `ProjectileStep.data[16]` bytes 0..7 and 8..15 in little-endian (`SET_DATA=8`), `handled:u32`.
  - The extra `reserved`/padding fields are ABI alignment only; `flags`/velocity/position/data semantics match the wasm `ProjectileStep` layout (56 bytes).
- **Hook 23 `Launch`**
  - Input payload: `subject:u64` (bullet handle), `source:u64` (firing object/caller id), `target:u64` (entity id or 0), `cell:u64` (`(x<<32)|y` packed target cell), `weapon_index:i32`, `warhead_index:i32`, `projectile_type_index:i32` (−1 when absent).
  - Result: `kind:i32` (PathKind), `point_count:i32` (1..=16), `speed:i64` (16.16 leptons/frame), `param0/param1:i64`, `points:[i64;48]` (16 × x/y/z leptons), `handled:u32`. When handled, the engine serializes these into the canonical wasm `PathSpec` result area (32-byte header + 24 bytes/point) and reuses the existing projectile path parser/flight semantics.
  - **Remaining prototype gap (D8)**: the wasm `ProjectileSpec` also carries `projectile_type`, `weapon`, `target`, `data[16]`, `flags`, `origin[3]`; the native `Launch` input instead carries `subject/source/target/cell` + weapon/warhead/projectile indexes and has no `data[16]`/`flags`/`origin[3]` fields yet. Reference encoding and those fields remain to be aligned in a future schema revision.
- Instance-script MVP covers Techno auto-attach/update/state/fault isolation/Remove/Convert/Owner-change, SuperWeapon launch/state and Projectile/Bullet frame/detonate/non-detonation cleanup/state in the SDK (`ScriptManager`), including script factories for fresh-runtime restore and stale-attached reconcile; L2 type binding MVP is available via `OreoProperty.TypeNameHash` (26), `ScriptManager.HashTypeName`/`BindType`/`SyncTypeBindings`, and `TypeBindingProbeComponent`/`TypeBoundScript` (`type_binding_auto_attach_by_type_name`). Remaining D18 work: descriptor/runtime-level type skip (mixed packs still enter the runtime and are filtered per component in generated dispatch), Bullet/Anim type filters, real SuperWeapon generation identity, and real-scenario vertical-slice validation; `[OreoTypeBinding]` declarations and Hook 6/7 engine-assisted type filtering are now implemented (Round 17); design draft in `specs/script-instance-model.md` (D18 PARTIAL).
- `GameObject`/coroutines/`OnRender` in `ComponentFramework.cs` are preview helpers, not the core extension API; D16 tracks their future disposition. `OreoScript`/`ScriptManager` are part of the pending public-naming migration (D17).

- **TypeNameHash**: read-only object property id 26; returns FNV-1a 64-bit hash of the interned type name (UTF-8), matching `ScriptManager.HashTypeName` in C#; used by L2 type bindings.

## Staged write semantics (D20 v0 contract, 2026-12-17)

**Status: implementation-side v0 contract, pending product confirmation.** The implementation and tests currently adopt staged write semantics for Host writes made inside a safe Hook callback rather than promising exact read-your-writes. This section describes the implemented contract; the user/product owner has not yet explicitly accepted it as the final product decision. Exact projections remain a future, per-need D20 item.

- During a Hook callback the engine world is read-only. `Set`, all 19 Actions and the standalone `modify` Host callback validate against that read-only world, enqueue a `SafeCommand`, and return `0` / **accepted** (or a projection described below). Nothing is written until the callback returns and the safe-point drain applies queued commands in FIFO order. Nested Hooks get their own safe frame/queue.
- `Get` reads the read-only world first and overlays the latest staged value for the same `(subject, property)` when one exists. Staged overlays exist for: `Health(3)` (Heal/Damage/Set Health/Set HealthPercent), `HealthPercent(5)`, `Owner(1)`, `Mission(12)`, `Cell(9)` (Teleport), `Type(0)` (Convert), `Rank(14)` and `Ammo(16)` (Host Set). Credits have no Get property; `AddMoney` returns accumulated staged credits.
- Authoritative engine state (warhead/armor settlement, clamp, same-mission queue nuance, created object identity, modifier handle, real Type handle) is visible only **after** the callback returns and the drain runs.

| Host call | Returned in callback | Staged Get (`same callback`) | Precision / approximation |
|---|---|---|---|
| `Log(1034)` | `value` | — | immediate, exact |
| `Heal(1007)` | projected Health (`current/staged + amount`) | Health = projection | arithmetic projection; clamp/actual heal at drain |
| `Damage(1006)` | `1` (accepted) | Health = `current/staged - value` (saturating) | **approximate** vs engine damage settlement (warhead/armor/shield) |
| `AddMoney(1015)` | accumulated staged credits | — | staged sum; house economy changes at drain |
| `SetMission(1009)` | requested raw mission id | Mission = requested | **approximate**: queued same-mission `-1` nuance not emulated |
| `SetOwner(1017)` / Set Owner | `1` / `0` accepted | Owner = requested | request value staged; real owner change at drain |
| `Teleport(1010)` | `1` | Cell = requested | request value staged; real warp at drain |
| `Convert(1035)` | `1` | Type = requested target type ref if the target type name is interned, else a distinct provisional value | real conversion at drain; provisional fallback is **approximate** |
| `CreateObject(1008)` | positive **provisional token** | — | token is not a real object id; real id bound only at drain |
| `Modify(1022)` / `TryModify` | positive **provisional token** | — | token is not a real modifier handle; real handle bound only at drain |
| `Set` Health/HealthPercent/Owner/Mission/Rank/Ammo | `0` accepted | corresponding property overlay | request/validated value staged; engine effect at drain |
| Remove/Kill/FireWeapon/AttachAnim/SpawnAnim/DetonateWarhead/AllowType/LaunchSuperWeapon/SetVar | `1` (accepted where valid) | none | queued only; world unchanged until drain |

**Author guidance:** use the callback return value for acceptance, not as an engine-settled readback. Do not rely on same-callback `Get` matching what the drain will settle; read authoritative values after the Hook returns (next frame/Hook). Exact readback for a specific projection should be designed and tested only when a real feature requires it (D20 remains `PARTIAL`).





## Minimal engine-assisted type filter (`[OreoTypeBinding]`, Round 17–23)

- `OreoTypeBindingAttribute(uint hookId, string typeName)` (or `(string typeName)` defaulting to Hook 6) on a component declares a subject-type filter. The generator computes the FNV-1a 64-bit hash of `typeName` and emits `OreoExtensionBase.AcceptsSubjectType(uint hookId, ulong typeNameHash)`; generated `FilterComponents` skips a component when the bound hook's hash does not match.
- Engine contract: for Hooks 6 (`TechnoUpdate`), 7 (`TechnoLateUpdate`), 8 (`AnimUpdate`), 9 (`AnimLateUpdate`), 10 (`BulletUpdate`) and 11 (`BulletLateUpdate`) the engine computes the subject's interned type-name FNV-1a hash once (Techno entity type, Anim type id, or projectile payload type) and writes it into `OreoHookCall.Reserved0` (other hooks send `0`). This reuses the same hash helper as `host_get TypeNameHash(26)`; `OreoHookCall` stays 64 bytes, and CoreCLR bridge forwards the call pointer unchanged.
- A zero hash matches no type binding, so an older host that does not fill `Reserved0` does not accidentally dispatch a type-bound component for unmatched subjects. Components without `[OreoTypeBinding]` accept all subjects.
- `TypeBindingProbeComponent` uses `[OreoTypeBinding(OreoAbi.HookTechnoUpdate, "GRIZ")]` and no longer reads `TypeNameHash` or scans `ScriptManager._typeBindings` in its update path; non-GRIZ subjects are skipped by generated dispatch before the component runs. `ScriptManager.BindType`/`SyncTypeBindings` remain available as the SDK-side fallback API.
- SuperWeapon identity (Round 24): Hook 13 `SuperWeaponLaunchPayload`/`SuperWeaponLaunchCall` carry `Generation` (u64; payload 24→32 bytes). `SuperWeaponInstance.generation` starts at 0 for synthetic fixtures, increments when a grant transitions inactive→active, and is preserved through deactivation until the next grant. `ScriptsDemo` keys SuperWeapon script instances by `(generation << 48) | ((house & 0xFFFF) << 32) | (superType & 0xFFFFFFFF)`. `SuperWeaponScript.OnLaunch` pays `7 * Launches`, so `superweapon_script_instance_launch` observes same-generation reuse (7+14=21) versus generation-1 new instance (7+14+7=28). Snapshot layout moved `0x990D_9F3C → 0xA070_B1DF` with D9 migration for older layouts.
- Runtime-level skip (Round 23): generated runtimes export an optional `oreo_ext_accepts_subject(uint hookId, ulong typeNameHash) -> int` when all components have explicit hook bindings. The engine loads it optionally; for Hooks 6..=11 it skips `oreo_ext_dispatch` for a runtime when the export returns 0. If any component bound to a hook has no `[OreoTypeBinding]` for that hook (or omits `[OreoHookBinding]`), the export accepts all subjects; old generators and older CoreCLR bridges lack the export (`None`) and fall back to per-component `FilterComponents`; the current native CoreCLR bridge (Round 34) optionally resolves `OreoExtAcceptsSubject` from each managed pack and exports the aggregate `oreo_ext_accepts_subject`. No `OreoRuntimeDescriptor`/`OreoHookCall` ABI size change and no SDK binding scan table. `Pack.TypeBindingOnly` (`TypeOnlyDemo`) demonstrates a single type-bound Hook-6 component; `runtime_skip_type_bound_pack` verifies MTNK reaches neither the runtime nor credits while GRIZ enters once (`Hook 6` dispatch counter 0/1). The CoreCLR managed facade `OreoManagedEntry.AcceptsSubject(hookId, typeNameHash)` forwards to the generated export for managed hosts that do not load the native symbol; `CoreClrHost` asserts `AcceptsSubject(FrameEnd, 0) == 1` for the current managed packs.










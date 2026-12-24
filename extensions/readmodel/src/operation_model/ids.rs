//! Stable operation, command, query and hook ids plus their reserved ranges.
//!
//! Operation/hook declarations reference these constants by name; the
//! generator resolves them and emits the numeric values into C# descriptors
//! and schema dumps. The local-action and hook ids reuse the frozen bootstrap
//! ABI ids (`OreoAction.*`, `OreoAbi.Hook*`) so Phase 2 migration can forward
//! to the existing engine paths without renumbering. This file is the single
//! canonical numeric declaration; the ABI schema is not changed by it.

/// Lowest reserved id of the local deferred action range (existing OreoAction ids).
pub const LOCAL_ACTION_ID_MIN: u32 = 1000;
/// Highest reserved id of the local deferred action range.
pub const LOCAL_ACTION_ID_MAX: u32 = 1035;
/// Lowest reserved id of the replicated player command range (D21 UI command action ids).
pub const REPLICATED_COMMAND_ID_MIN: u32 = 1;
/// Highest reserved id of the replicated player command range.
pub const REPLICATED_COMMAND_ID_MAX: u32 = 99;
/// Lowest reserved id of the semantic read query range.
pub const READ_QUERY_ID_MIN: u32 = 2001;
/// Highest reserved id of the semantic read query range.
pub const READ_QUERY_ID_MAX: u32 = 2999;
/// Lowest reserved hook/event/decision id (existing OreoAbi Hook* ids).
pub const HOOK_ID_MIN: u32 = 1;
/// Highest reserved hook/event/decision id of the frozen ABI.
pub const HOOK_ID_MAX: u32 = 23;

/// LocalDeferredAction id for `FireWeapon` (existing OreoAction.FireWeapon = 1000).
pub const OP_FIRE_WEAPON: u32 = 1000;
/// LocalDeferredAction id for `LaunchSuperWeapon` (existing OreoAction.LaunchSuperWeapon = 1001).
pub const OP_LAUNCH_SUPER_WEAPON: u32 = 1001;
/// LocalDeferredAction id for `PlayAnimation` (existing OreoAction.SpawnAnim = 1002).
pub const OP_PLAY_ANIMATION: u32 = 1002;
/// LocalDeferredAction id for `AttachAnimation` (existing OreoAction.AttachAnim = 1003).
pub const OP_ATTACH_ANIMATION: u32 = 1003;
/// LocalDeferredAction id for `Remove` (existing OreoAction.Remove = 1004).
pub const OP_REMOVE: u32 = 1004;
/// LocalDeferredAction id for `Kill` (existing OreoAction.Kill = 1005).
pub const OP_KILL: u32 = 1005;
/// LocalDeferredAction id for `Damage` (existing OreoAction.Damage = 1006).
pub const OP_DAMAGE: u32 = 1006;
/// LocalDeferredAction id for `Heal` (existing OreoAction.Heal = 1007).
pub const OP_HEAL: u32 = 1007;
/// LocalDeferredAction id for `CreateObject` (existing OreoAction.CreateObject = 1008).
pub const OP_CREATE_OBJECT: u32 = 1008;
/// LocalDeferredAction id for `Teleport` (existing OreoAction.Teleport = 1010).
pub const OP_TELEPORT: u32 = 1010;
/// LocalDeferredAction id for `AddMoney` (existing OreoAction.AddMoney = 1015).
pub const OP_ADD_MONEY: u32 = 1015;
/// LocalDeferredAction id for `AllowType` (existing OreoAction.AllowType = 1016).
pub const OP_ALLOW_TYPE: u32 = 1016;
/// LocalDeferredAction id for `Modify` (existing OreoAction.Modify = 1022).
pub const OP_MODIFY: u32 = 1022;
/// LocalDeferredAction id for `SetVar` (existing OreoAction.SetVar = 1024).
pub const OP_SET_VAR: u32 = 1024;
/// LocalDeferredAction id for `DetonateWarhead` (existing OreoAction.DetonateWarhead = 1026).
pub const OP_DETONATE_WARHEAD: u32 = 1026;
/// LocalDeferredAction id for `ConvertTo` (existing OreoAction.Convert = 1035).
pub const OP_CONVERT_TO: u32 = 1035;
/// LocalDeferredAction id for `SetMission` (existing OreoAction.SetMission = 1009).
pub const OP_SET_MISSION: u32 = 1009;
/// LocalDeferredAction id for `SetOwner` (existing OreoAction.SetOwner = 1017).
pub const OP_SET_OWNER: u32 = 1017;

/// ReplicatedPlayerCommand id for the D21 `GrantCredits` seed (existing UI command action id 1).
pub const OP_GRANT_CREDITS: u32 = 1;

/// ReadQuery id for the transport/passenger `CanEnter` relation.
pub const OP_CAN_ENTER: u32 = 2001;

/// Hook id for `FrameEnd` (existing OreoAbi.HookFrameEnd = 1).
pub const HOOK_FRAME_END: u32 = 1;
/// Hook id for `ObjectCreated` (existing OreoAbi.HookObjectCreated = 4).
pub const HOOK_OBJECT_CREATED: u32 = 4;
/// Hook id for `TechnoUpdate` (existing OreoAbi.HookTechnoUpdate = 6).
pub const HOOK_TECHNO_UPDATE: u32 = 6;
/// Hook id for the `TechnoReceiveDamage` decision (existing OreoAbi.HookTechnoReceiveDamage = 16).
pub const HOOK_TECHNO_RECEIVE_DAMAGE: u32 = 16;
/// Hook id for the `TakeDamage` decision (existing OreoAbi.HookTakeDamage = 17).
pub const HOOK_TAKE_DAMAGE: u32 = 17;
/// Hook id for `HouseUpdate` (existing OreoAbi.HookHouseUpdate = 12).
pub const HOOK_HOUSE_UPDATE: u32 = 12;
/// Hook id for `TechnoFireAt` (existing OreoAbi.HookTechnoFireAt = 18).
pub const HOOK_TECHNO_FIRE_AT: u32 = 18;
/// Hook id for `LogicUpdate` (existing OreoAbi.HookLogicUpdate = 20).
pub const HOOK_LOGIC_UPDATE: u32 = 20;
/// Hook id for `LogicLateUpdate` (existing OreoAbi.HookLogicLateUpdate = 21).
pub const HOOK_LOGIC_LATE_UPDATE: u32 = 21;
/// Hook id for `ObjectDestroyed` (existing OreoAbi.HookObjectDestroyed = 5).
pub const HOOK_OBJECT_DESTROYED: u32 = 5;
/// Hook id for `TechnoLateUpdate` (existing OreoAbi.HookTechnoLateUpdate = 7).
pub const HOOK_TECHNO_LATE_UPDATE: u32 = 7;
/// Hook id for `TechnoPut` (existing OreoAbi.HookTechnoPut = 14).
pub const HOOK_TECHNO_PUT: u32 = 14;
/// Hook id for `TechnoRemove` (existing OreoAbi.HookTechnoRemove = 15).
pub const HOOK_TECHNO_REMOVE: u32 = 15;
/// Hook id for `BulletDetonate` (existing OreoAbi.HookBulletDetonate = 19).
pub const HOOK_BULLET_DETONATE: u32 = 19;

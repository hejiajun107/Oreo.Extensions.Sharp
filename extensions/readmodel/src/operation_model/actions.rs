//! Local deferred 1C action declarations (execution class `LocalDeferredAction`).
//!
//! These are semantic declarations only. The handwritten engine keeps the
//! actual effect, queue placement, safe-point drain and deep validation. Every
//! operation here is queued-only: a receipt with kind `Accepted` means the
//! request was accepted at the enqueue gate for the next safe-point drain; it
//! is not an executed result. `Refused` is a typed rejection. Results are never
//! returned synchronously; observe authoritative state through ReadModel
//! snapshots in a later callback.

use super::common::{MissionType, ModifierOp, ModifierStat};
use super::CellRef;
use crate::{AnimTypeId, HouseId, ObjectId, TypeId};

/// @op OP_FIRE_WEAPON FireWeapon
/// @class LocalDeferredAction
/// @target Techno
/// @schema 1
/// @receipt QueuedOnly
/// @authority LocalWorld
/// @capability local-action.FireWeapon
/// Queues FireWeapon for the target Techno's current attack target (existing OreoAction.FireWeapon = 1000). Weapon slot 0 is primary and 1 is secondary; defaults to 0. Queued-only; no synchronous result.
pub struct FireWeaponOp {
    /// @param 0..=1 optional=0
    /// Weapon slot to fire: 0 primary or 1 secondary; defaults to 0.
    pub weapon_slot: i32,
}

/// @op OP_LAUNCH_SUPER_WEAPON LaunchSuperWeapon
/// @class LocalDeferredAction
/// @target House
/// @schema 1
/// @receipt QueuedOnly
/// @authority LocalWorld
/// @capability local-action.LaunchSuperWeapon
/// Queues LaunchSuperWeapon for the target house and one of its superweapon order indices (existing OreoAction.LaunchSuperWeapon = 1001). Queued-only; charge/targeting validation remains handwritten at the drain.
pub struct LaunchSuperWeaponOp {
    /// @param 0..=2147483647 required
    /// Zero-based superweapon order index owned by the target house.
    pub order_index: i32,
}

/// @op OP_PLAY_ANIMATION PlayAnimation
/// @class LocalDeferredAction
/// @target Techno
/// @schema 1
/// @receipt QueuedOnly
/// @authority LocalWorld
/// @capability local-action.PlayAnimation
/// Queues a new animation at the target Techno's current cell (existing OreoAction.SpawnAnim = 1002). Queued-only; the spawn happens at the safe-point drain.
pub struct PlayAnimationOp {
    /// @param nonzero required
    /// Anim type handle to spawn at the target's current cell.
    pub animation: AnimTypeId,
}

/// @op OP_ATTACH_ANIMATION AttachAnimation
/// @class LocalDeferredAction
/// @target Techno
/// @schema 1
/// @receipt QueuedOnly
/// @authority LocalWorld
/// @capability local-action.AttachAnimation
/// Queues an animation attached to the target Techno (existing OreoAction.AttachAnim = 1003). Queued-only; attachment happens at the safe-point drain.
pub struct AttachAnimationOp {
    /// @param nonzero required
    /// Anim type handle to attach to the target.
    pub animation: AnimTypeId,
}

/// @op OP_REMOVE Remove
/// @class LocalDeferredAction
/// @target Techno
/// @schema 1
/// @receipt QueuedOnly
/// @authority LocalWorld
/// @capability local-action.Remove
/// Queues Remove for the target Techno (existing OreoAction.Remove = 1004); UnInit runs at the safe-point drain. Queued-only; removing an object already inside UnInit is refused at enqueue by the handwritten host.
pub struct RemoveOp {}

/// @op OP_KILL Kill
/// @class LocalDeferredAction
/// @target Techno
/// @schema 1
/// @receipt QueuedOnly
/// @authority LocalWorld
/// @capability local-action.Kill
/// Queues Kill for the target Techno (existing OreoAction.Kill = 1005; C4Warhead direct damage). Queued-only; death settlement happens at the safe-point drain.
pub struct KillOp {}

/// @op OP_DAMAGE Damage
/// @class LocalDeferredAction
/// @target Techno
/// @schema 1
/// @receipt QueuedOnly
/// @authority LocalWorld
/// @capability local-action.Damage
/// Queues Damage against the target Techno (existing OreoAction.Damage = 1006). Real warhead/armor settlement happens at the safe-point drain; the call returns only a queued-only receipt and never a synchronous result.
pub struct DamageOp {
    /// @param 0..=2147483647 required
    /// Non-negative damage amount; real warhead/armor settlement happens at the drain.
    pub amount: i32,
}

/// @op OP_HEAL Heal
/// @class LocalDeferredAction
/// @target Techno
/// @schema 1
/// @receipt QueuedOnly
/// @authority LocalWorld
/// @capability local-action.Heal
/// Queues Heal for the target Techno (existing OreoAction.Heal = 1007). Amount must be positive; healing settles at the safe-point drain. Queued-only; no synchronous result.
pub struct HealOp {
    /// @param 1..=2147483647 required
    /// Positive healing amount; the existing host rejects non-positive values at enqueue.
    pub amount: i32,
}

/// @op OP_CREATE_OBJECT CreateObject
/// @class LocalDeferredAction
/// @target Cell
/// @schema 1
/// @receipt QueuedOnly
/// @authority LocalWorld
/// @capability local-action.CreateObject
/// Queues CreateObject of one resolved object type at the target map cell (existing OreoAction.CreateObject = 1008). Queued-only; placement/terrain validation and creation happen at the safe-point drain.
pub struct CreateObjectOp {
    /// @param nonzero required
    /// Object type handle to instantiate.
    pub object_type: TypeId,
    /// @param nonzero required
    /// House that will own the created object (stable house handle; the handwritten SDK host bridge maps it to the legacy packed house index).
    pub house: HouseId,
}

/// @op OP_TELEPORT Teleport
/// @class LocalDeferredAction
/// @target Techno
/// @schema 1
/// @receipt QueuedOnly
/// @authority LocalWorld
/// @capability local-action.Teleport
/// Queues Teleport of the target Techno to a destination map cell (existing OreoAction.Teleport = 1010). Queued-only; destination/chrono-warp validation happens at the drain.
pub struct TeleportOp {
    /// @param nonzero required
    /// Destination map cell reference; zero is not a valid cell.
    pub destination: CellRef,
}

/// @op OP_ADD_MONEY AddMoney
/// @class LocalDeferredAction
/// @target House
/// @schema 1
/// @receipt QueuedOnly
/// @authority LocalWorld
/// @capability local-action.AddMoney
/// Queues AddMoney for the target house (existing OreoAction.AddMoney = 1015). Signed credit delta; queued-only and never visible as a same-callback overlay. Observe authoritative credits through HouseSnapshot.Credits in a later callback.
pub struct AddMoneyOp {
    /// @param any required
    /// Signed credit delta applied to the target house at the safe-point drain.
    pub amount: i32,
}

/// @op OP_ALLOW_TYPE AllowType
/// @class LocalDeferredAction
/// @target House
/// @schema 1
/// @receipt QueuedOnly
/// @authority LocalWorld
/// @capability local-action.AllowType
/// Queues AllowType for the target house (existing OreoAction.AllowType = 1016). Queued-only; no synchronous result or readback.
pub struct AllowTypeOp {
    /// @param nonzero required
    /// Object type handle to allow for the target house.
    pub object_type: TypeId,
}

/// @op OP_MODIFY Modify
/// @class LocalDeferredAction
/// @target Techno
/// @schema 1
/// @receipt QueuedOnly
/// @authority LocalWorld
/// @capability local-action.Modify
/// Queues a timed stat modifier for the target Techno (existing OreoAction.Modify = 1022; formerly the Modify action/TryModify path). Queued-only: the real modifier handle is bound at the safe-point drain and is not returned to callers; manage modifiers through frames and group. No synchronous result or readback.
pub struct ModifyOp {
    /// @param 38..=43 required
    /// Semantic modifier stat from the `ModifierStat` table (ArmorMultiplier=38, FirepowerMultiplier=39, SpeedMultiplier=40, ROFMultiplier=41, WeaponRangeMultiplier=42, WeaponRangeExtra=43). Undefined casts are rejected mechanically before the handwritten bridge maps the member to the legacy stat id.
    pub stat: ModifierStat,
    /// @param 0..=2 required
    /// Semantic modifier operation from the `ModifierOp` table (Add=0, Multiply=1, Override=2). Undefined casts are rejected mechanically before the handwritten bridge maps the member to the legacy operation code.
    pub op: ModifierOp,
    /// @param any required
    /// Modifier operand value; interpretation depends on the stat and operation.
    pub value: i64,
    /// @param any optional=-1
    /// Duration in frames; -1 is the documented unlimited default and the legacy host accepts any negative i32 as unlimited (the handwritten bridge forwards it unchanged). Defaults to -1.
    pub frames: i32,
    /// @param any optional=0
    /// Modifier exclusion group; 0 is the documented ungrouped default and the legacy host accepts any i32 group key (the handwritten bridge forwards it unchanged). Defaults to 0.
    pub group: i32,
    /// @param any optional=default
    /// Optional modifier source object handle; default/zero means no source and is forwarded unchanged to the legacy Modify callback.
    pub source: ObjectId,
}

/// @op OP_SET_VAR SetVar
/// @class LocalDeferredAction
/// @target World
/// @schema 1
/// @receipt QueuedOnly
/// @authority LocalWorld
/// @capability local-action.SetVar
/// Queues SetVar for a script variable (existing OreoAction.SetVar = 1024; ExtensionContext.SetVariable). Queued-only; no synchronous result.
pub struct SetVarOp {
    /// @param 0..=2147483647 required
    /// Variable identifier to assign.
    pub variable_id: i32,
    /// @param any required
    /// Value to assign to the variable.
    pub value: i64,
}

/// @op OP_DETONATE_WARHEAD DetonateWarhead
/// @class LocalDeferredAction
/// @target Cell
/// @schema 1
/// @receipt QueuedOnly
/// @authority LocalWorld
/// @capability local-action.DetonateWarhead
/// Queues DetonateWarhead at the target map cell (existing OreoAction.DetonateWarhead = 1026). Queued-only; damage settlement happens at the safe-point drain.
pub struct DetonateWarheadOp {
    /// @param 0..=2147483647 required
    /// Non-negative damage amount for the detonation.
    pub damage: i32,
}

/// @op OP_CONVERT_TO ConvertTo
/// @class LocalDeferredAction
/// @target Techno
/// @schema 1
/// @receipt QueuedOnly
/// @authority LocalWorld
/// @capability local-action.ConvertTo
/// Queues Convert of the target Techno to another resolved object type (existing OreoAction.Convert = 1035; SDK verb ConvertTo). Queued-only; conversion happens at the safe-point drain.
pub struct ConvertToOp {
    /// @param nonzero required
    /// Object type handle to convert the target into.
    pub object_type: TypeId,
}

/// @op OP_SET_MISSION SetMission
/// @class LocalDeferredAction
/// @target Techno
/// @schema 1
/// @receipt QueuedOnly
/// @authority LocalWorld
/// @capability local-action.SetMission
/// @mechanism DirectHostAction
/// @rawAction 1009
/// @rawTarget target:ObjectHandle
/// @rawValue mission:Unsigned8
/// Queues SetMission for the target Techno through the existing engine Host.Action id 1009. The parameter is the semantic `MissionType` enum (assignable values 0..=31; `None` = 255 and undefined casts are rejected before the wire codec). The generated proxy converts the checked enum to the raw mission byte only in the internal codec. Queued-only: the engine validates the subject and mission id at enqueue and applies the mission at the safe-point drain; no synchronous result or execution promise is returned.
pub struct SetMissionOp {
    /// @param 0..=31 required
    /// Semantic mission to assign from the `MissionType` table (assignable values 0..=31; `None` = 255 is not an assignable operation value and is rejected mechanically).
    pub mission: MissionType,
}

/// @op OP_SET_OWNER SetOwner
/// @class LocalDeferredAction
/// @target Techno
/// @schema 1
/// @receipt QueuedOnly
/// @authority LocalWorld
/// @capability local-action.SetOwner
/// @mechanism DirectHostAction
/// @rawAction 1017
/// @rawTarget target:ObjectHandle
/// @rawValue owner:HouseReference
/// Queues SetOwner for the target Techno through the existing engine Host.Action id 1017. The HouseId parameter carries the canonical packed owner reference returned by generated read models (house reference bit 47 plus registration index); its bits are preserved in the raw value word. Queued-only: the engine validates the subject and live house at enqueue and changes ownership at the safe-point drain.
pub struct SetOwnerOp {
    /// @param nonzero required
    /// Canonical packed owner house reference (for example a generated Owner HouseId); zero is rejected mechanically and an invalid/non-live reference is rejected by the engine host.
    pub owner: HouseId,
}

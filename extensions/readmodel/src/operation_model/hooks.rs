//! EventModel hook/event/decision declarations (payload and result records).
//!
//! The handwritten engine owns callsite placement, timing, dispatch order,
//! chain/reentrancy semantics and decision application. Generation produces
//! typed payload/result records, callback delegates, ids, descriptors and docs.

use super::{CellRef, WarheadRef};
use crate::{HouseId, ObjectId};

/// @hook HOOK_TECHNO_RECEIVE_DAMAGE TechnoReceiveDamage
/// @kind Decision
/// @category Techno
/// Payload for the TechnoReceiveDamage decision hook (existing Hook 16). Fields mirror the bootstrap callsite payload; the handwritten engine decides when and how often the decision chain runs.
pub struct TechnoReceiveDamageHookPayload {
    /// Stable handle of the Techno receiving damage.
    pub subject: ObjectId,
    /// Stable handle of the attacking object; zero when the damage has no attacker.
    pub attacker: ObjectId,
    /// Opaque warhead reference supplied by the callsite; zero when none.
    pub warhead: WarheadRef,
    /// Incoming damage amount before decision edits.
    pub damage: i64,
    /// Distance between attacker and subject in engine distance units.
    pub distance: i32,
    /// True when the damage ignores defensive modifiers.
    pub ignore_defenses: bool,
    /// True when passengers are prevented from escaping a destroyed transport.
    pub prevent_passenger_escape: bool,
    /// Stable handle of the attacking house; zero when none.
    pub attacking_house: HouseId,
}

/// Result fields for the TechnoReceiveDamage decision hook. Decision hooks may edit `damage`, set `handled`, and mark an explicit decision result; the handwritten engine applies the chain outcome.
pub struct TechnoReceiveDamageHookResult {
    /// Damage value after decision hooks; starts at the incoming damage.
    pub damage: i64,
    /// True when a hook handled the damage decision.
    pub handled: bool,
    /// True when the decision chain produced an explicit result.
    pub has_result: bool,
}

/// @hook HOOK_TAKE_DAMAGE TakeDamage
/// @kind Decision
/// @category Techno
/// Payload for the TakeDamage decision hook (existing Hook 17). Fields mirror the bootstrap callsite payload; the handwritten engine owns decision-chain timing and application.
pub struct TakeDamageHookPayload {
    /// Stable handle of the Techno taking damage.
    pub subject: ObjectId,
    /// Stable handle of the attacking object; zero when the damage has no attacker.
    pub attacker: ObjectId,
    /// Opaque warhead reference supplied by the callsite; zero when none.
    pub warhead: WarheadRef,
    /// Incoming damage amount before decision edits.
    pub damage: i64,
}

/// Result fields for the TakeDamage decision hook. Decision hooks may edit `damage`, set `handled`, and mark an explicit decision result; the handwritten engine applies the chain outcome.
pub struct TakeDamageHookResult {
    /// Damage value after decision hooks; starts at the incoming damage.
    pub damage: i64,
    /// True when a hook handled the damage decision.
    pub handled: bool,
    /// True when the decision chain produced an explicit result.
    pub has_result: bool,
}

/// @hook HOOK_TECHNO_UPDATE TechnoUpdate
/// @kind Event
/// @category Techno
/// Payload for the TechnoUpdate event hook (existing Hook 6). The handwritten engine dispatches it per Techno update and keeps callsite timing; type-bound filtering stays in the handwritten dispatch.
pub struct TechnoUpdateHookPayload {
    /// Stable handle of the Techno being updated.
    pub subject: ObjectId,
}

/// @hook HOOK_OBJECT_CREATED ObjectCreated
/// @kind Event
/// @category Global
/// Payload for the ObjectCreated event hook (existing Hook 4). The handwritten engine dispatches it when an object is created and keeps callsite timing.
pub struct ObjectCreatedHookPayload {
    /// Stable handle of the newly created object.
    pub subject: ObjectId,
    /// Object category code of the created object.
    pub category: u32,
    /// Stable handle of the owning house; zero when unowned.
    pub owner: HouseId,
}

/// @hook HOOK_FRAME_END FrameEnd
/// @kind Event
/// @category Global
/// Payload for the FrameEnd event hook (existing Hook 1). The frame counter and context stay on the handwritten dispatch boundary, so the payload is intentionally empty.
pub struct FrameEndHookPayload {}

/// @hook HOOK_HOUSE_UPDATE HouseUpdate
/// @kind Event
/// @category House
/// @dispatch generic
/// @wire HouseHookPayload
/// @legacy HouseUpdateCall
/// Payload for the HouseUpdate event hook (existing Hook 12). The generated generic event runtime decodes the flat raw payload and mirrors it through the frozen legacy call adapter.
pub struct HouseUpdateHookPayload {
    /// Stable handle of the updated house.
    pub house: HouseId,
}

/// @hook HOOK_TECHNO_FIRE_AT TechnoFireAt
/// @kind Event
/// @category Techno
/// @dispatch generic
/// @wire TechnoFireAtPayload
/// @legacy TechnoFireAtCall
/// Payload for the TechnoFireAt notification event hook (existing Hook 18). The generated generic event runtime decodes the flat raw payload and mirrors it through the frozen legacy call adapter.
pub struct TechnoFireAtHookPayload {
    /// Stable handle of the firing Techno.
    pub subject: ObjectId,
    /// Stable handle of the target object; zero when none.
    pub target: ObjectId,
    /// Zero-based index of the weapon being fired.
    pub weapon_index: i32,
}

/// @hook HOOK_LOGIC_UPDATE LogicUpdate
/// @kind Event
/// @category Global
/// @dispatch generic
/// @wire LogicFramePayload
/// @legacy LogicUpdateCall
/// Payload for the LogicUpdate event hook (existing Hook 20). The generated generic event runtime decodes the flat raw payload and mirrors it through the frozen legacy call adapter.
pub struct LogicUpdateHookPayload {
    /// One-based committed logic tick number shared with FrameEnd.
    pub frame: i64,
}

/// @hook HOOK_LOGIC_LATE_UPDATE LogicLateUpdate
/// @kind Event
/// @category Global
/// @dispatch generic
/// @wire LogicFramePayload
/// @legacy LogicLateUpdateCall
/// Payload for the LogicLateUpdate event hook (existing Hook 21). The generated generic event runtime decodes the flat raw payload and mirrors it through the frozen legacy call adapter.
pub struct LogicLateUpdateHookPayload {
    /// One-based committed logic tick number shared with LogicUpdate and FrameEnd.
    pub frame: i64,
}

/// @hook HOOK_OBJECT_DESTROYED ObjectDestroyed
/// @kind Event
/// @category Global
/// @dispatch generic
/// @wire ObjectDestroyedPayload
/// @legacy ObjectDestroyedCall
/// @objectRelay subject
/// Payload for the ObjectDestroyed event hook (existing Hook 5). The generated generic event runtime decodes the flat raw payload, mirrors it through the frozen legacy call adapter and forwards the pristine raw subject to the generated object-extension relay.
pub struct ObjectDestroyedHookPayload {
    /// Stable handle of the destroyed object.
    pub subject: ObjectId,
}

/// @hook HOOK_TECHNO_LATE_UPDATE TechnoLateUpdate
/// @kind Event
/// @category Techno
/// @dispatch generic
/// @wire SubjectHookPayload
/// @legacy TechnoLateUpdateCall
/// @objectRelay subjectFrame
/// Payload for the TechnoLateUpdate event hook (existing Hook 7). The generated generic event runtime decodes the flat raw payload, mirrors it through the frozen legacy call adapter and forwards the pristine raw subject to the generated object-extension relay.
pub struct TechnoLateUpdateHookPayload {
    /// Stable handle of the Techno being late-updated.
    pub subject: ObjectId,
}

/// @hook HOOK_TECHNO_PUT TechnoPut
/// @kind Event
/// @category Techno
/// @dispatch generic
/// @wire SubjectHookPayload
/// @legacy TechnoPutCall
/// @objectRelay subject
/// Payload for the TechnoPut event hook (existing Hook 14). The generated generic event runtime decodes the flat raw payload, mirrors it through the frozen legacy call adapter and forwards the pristine raw subject to the generated object-extension relay.
pub struct TechnoPutHookPayload {
    /// Stable handle of the Techno entering the world.
    pub subject: ObjectId,
}

/// @hook HOOK_TECHNO_REMOVE TechnoRemove
/// @kind Event
/// @category Techno
/// @dispatch generic
/// @wire SubjectHookPayload
/// @legacy TechnoRemoveCall
/// @objectRelay subject
/// Payload for the TechnoRemove event hook (existing Hook 15). The generated generic event runtime decodes the flat raw payload, mirrors it through the frozen legacy call adapter and forwards the pristine raw subject to the generated object-extension relay.
pub struct TechnoRemoveHookPayload {
    /// Stable handle of the Techno leaving the world.
    pub subject: ObjectId,
}

/// @hook HOOK_BULLET_DETONATE BulletDetonate
/// @kind Event
/// @category Bullet
/// @dispatch generic
/// @wire BulletDetonatePayload
/// @legacy BulletDetonateCall
/// @objectRelay subject
/// Payload for the BulletDetonate event hook (existing Hook 19). The generated generic event runtime decodes the flat raw payload, mirrors it through the frozen legacy call adapter and forwards the pristine raw subject to the generated object-extension relay.
pub struct BulletDetonateHookPayload {
    /// Stable handle of the detonating bullet.
    pub subject: ObjectId,
    /// Map cell reference of the detonation supplied by the callsite.
    pub cell: CellRef,
    /// Opaque warhead reference supplied by the callsite; zero when none.
    pub warhead: WarheadRef,
}

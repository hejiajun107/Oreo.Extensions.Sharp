//! EventModel hook/event/decision declarations (payload and result records).
//!
//! The handwritten engine owns callsite placement, timing, dispatch order,
//! chain/reentrancy semantics and decision application. Generation produces
//! typed payload/result records, callback delegates, ids, descriptors and docs.

use super::WarheadRef;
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


//! @domain superweapon
//! Explicitly deferred identity/ownership skeleton for one superweapon instance.
//!
//! The engine exposes substantial public per-instance state: `Simulation::super_weapons()`
//! yields `SuperWeaponInstance` values whose public getters include `type_id`,
//! `owner`, `is_active`, `is_ready`, `is_suspended`, `charge_start_tick`,
//! `charge_duration`, `charge_drain_state`, `ready_tick`, `charge_remaining(frame)`,
//! `ready_shots()` and `charge_owner()`. However the public API has no stable
//! instance subject handle: the only native id (`SuperWeaponInstance::native_unique_id`)
//! is crate-private, the instances are keyed only by transient interned owner/type ids,
//! and `super_timer_views`/`superweapon_views_for_owner` return filtered views without
//! an identity. A `ReadTarget` carries only an opaque `subject` handle, so these
//! fields cannot honestly be resolved without inventing a handle encoding; they stay
//! explicitly deferred until the engine exports a public instance handle.

use crate::{HouseId, ObjectId, ReadStatus};

/// Semantic identity snapshot for one superweapon instance.
#[derive(Debug, Clone, PartialEq)]
pub struct SuperWeaponSnapshot {
    /// @id 0 Stable subject handle of this superweapon instance.
    /// @source target(subject) identity
    pub subject: ObjectId,
    /// @id 1 FNV-1a 64-bit hash of the interned superweapon type name; stable lookup key. Deferred: the type id is public on the instance, but no public stable subject handle resolves the instance from the target.
    /// @source deferred(no_public_superweapon_subject_handle) raw_u64
    pub type_name_hash: u64,
    /// @id 2 Stable handle of the house that owns this superweapon; zero when unowned. Deferred: owner is public on the instance, but no public stable subject handle resolves the instance from the target.
    /// @source deferred(no_public_superweapon_subject_handle) handle_u64
    pub owner: HouseId,
    /// @id 3 Snapshot-level read outcome; field values are authoritative only when Present. All non-identity fields are deferred, so collectors report Unsupported rather than a zero-valued success.
    /// @source computed(status) identity
    pub status: ReadStatus,
}

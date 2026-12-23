//! @domain superweapon
//! Phase 1 identity and ownership skeleton for one superweapon instance.
//!
//! Charge/timer and targeting state is added to this domain in later phases.

use crate::{HouseId, ObjectId, ReadStatus};

/// Semantic identity snapshot for one superweapon instance.
#[derive(Debug, Clone, PartialEq)]
pub struct SuperWeaponSnapshot {
    /// @id 0 Stable subject handle of this superweapon instance.
    /// @source target(subject) identity
    pub subject: ObjectId,
    /// @id 1 FNV-1a 64-bit hash of the interned superweapon type name; stable lookup key.
    /// @source deferred(no_exported_superweapon_type_read_api) raw_u64
    pub type_name_hash: u64,
    /// @id 2 Stable handle of the house that owns this superweapon; zero when unowned.
    /// @source deferred(no_exported_superweapon_owner_read_api) handle_u64
    pub owner: HouseId,
    /// @id 3 Snapshot-level read outcome; field values are authoritative only when Present.
    /// @source computed(status) identity
    pub status: ReadStatus,
}

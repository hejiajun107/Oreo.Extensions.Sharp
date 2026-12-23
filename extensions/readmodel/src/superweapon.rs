//! @domain superweapon
//! Phase 1 identity and ownership skeleton for one superweapon instance.
//!
//! Charge/timer and targeting state is added to this domain in later phases.

use crate::{HouseId, ObjectId, ReadStatus};

/// Semantic identity snapshot for one superweapon instance.
#[derive(Debug, Clone, PartialEq)]
pub struct SuperWeaponSnapshot {
    /// @id 0 Stable subject handle of this superweapon instance.
    pub subject: ObjectId,
    /// @id 1 FNV-1a 64-bit hash of the interned superweapon type name; stable lookup key.
    pub type_name_hash: u64,
    /// @id 2 Stable handle of the house that owns this superweapon; zero when unowned.
    pub owner: HouseId,
    /// @id 3 Snapshot-level read outcome; field values are authoritative only when Present.
    pub status: ReadStatus,
}


//! @domain projectile
//! Phase 1 identity skeleton for one projectile in flight.
//!
//! Lifecycle/target/damage state is added to this domain in later phases.

use crate::{HouseId, ObjectId, ReadStatus};

/// Semantic identity snapshot for one projectile.
#[derive(Debug, Clone, PartialEq)]
pub struct ProjectileSnapshot {
    /// @id 0 Stable subject handle of this projectile.
    pub subject: ObjectId,
    /// @id 1 FNV-1a 64-bit hash of the interned projectile type name; 0 when no named type is attached.
    pub type_name_hash: u64,
    /// @id 2 Stable handle of the house that owns this projectile; zero when unowned.
    pub owner: HouseId,
    /// @id 3 Snapshot-level read outcome; field values are authoritative only when Present.
    pub status: ReadStatus,
}


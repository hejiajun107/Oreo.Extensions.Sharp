//! @domain weapon
//! Resolved weapon descriptor fields (Phase 1 skeleton).
//!
//! Identity and authored damage/range/reload values only. Warhead references
//! and per-weapon descriptors are added to this domain in later phases.

use crate::ReadStatus;

/// Resolved descriptor for one weapon type.
#[derive(Debug, Clone, PartialEq)]
pub struct WeaponSnapshot {
    /// @id 0 FNV-1a 64-bit hash of the interned weapon type name; stable lookup key.
    pub type_name_hash: u64,
    /// @id 1 Authored Damage= value per hit.
    pub damage: i32,
    /// @id 2 Authored Range= value as resolved from rules.
    pub range: i32,
    /// @id 3 Authored ROF= reload delay as resolved from rules.
    pub rof: i32,
    /// @id 4 Snapshot-level read outcome; field values are authoritative only when Present.
    pub status: ReadStatus,
}


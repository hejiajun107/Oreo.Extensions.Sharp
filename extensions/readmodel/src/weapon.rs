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
    /// @source target(type_name_hash) identity
    pub type_name_hash: u64,
    /// @id 1 Authored Damage= value per hit.
    /// @source deferred(no_exported_weapon_rules_read_api) narrow_i32
    pub damage: i32,
    /// @id 2 Authored Range= value as resolved from rules.
    /// @source deferred(no_exported_weapon_rules_read_api) narrow_i32
    pub range: i32,
    /// @id 3 Authored ROF= reload delay as resolved from rules.
    /// @source deferred(no_exported_weapon_rules_read_api) narrow_i32
    pub rof: i32,
    /// @id 4 Snapshot-level read outcome; field values are authoritative only when Present.
    /// @source computed(status) identity
    pub status: ReadStatus,
}

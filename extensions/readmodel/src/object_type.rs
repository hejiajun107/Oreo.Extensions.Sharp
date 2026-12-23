//! @domain object_type
//! Resolved numeric rules metadata for one object type.
//!
//! Phase 1 declares the authored numeric values and flags already exposed as
//! read-only type metadata. String lookups, armor lists and record-style
//! metadata are added to this domain in later phases.

use crate::ReadStatus;

/// Resolved numeric metadata for one object type.
#[derive(Debug, Clone, PartialEq)]
pub struct ObjectTypeSnapshot {
    /// @id 0 FNV-1a 64-bit hash of the interned type name; stable type lookup key.
    /// @source target(type_name_hash) identity
    pub type_name_hash: u64,
    /// @id 1 Raw signed Passengers= hold capacity; negative and zero authored values are preserved as authored.
    /// @source type_field(passengers) narrow_i32
    pub passenger_capacity: i32,
    /// @id 2 SizeLimit= value as an IEEE-754 binary64 number in engine size units; +0.0 when unavailable.
    /// @source type_field(size_limit) f64_bits
    pub size_limit: f64,
    /// @id 3 Authored Cost= value in credits.
    /// @source type_field(cost) narrow_i32
    pub cost: i32,
    /// @id 4 Authored Strength= maximum hit points.
    /// @source type_field(strength) narrow_i32
    pub strength: i32,
    /// @id 5 Authored Speed= movement speed as resolved from rules.
    /// @source type_field(speed) narrow_i32
    pub speed: i32,
    /// @id 6 Authored Sight= sight range in cells.
    /// @source type_field(sight) narrow_i32
    pub sight: i32,
    /// @id 7 Authored TechLevel= as resolved from rules.
    /// @source type_field(tech_level) narrow_i32
    pub tech_level: i32,
    /// @id 8 Authored Points= score value.
    /// @source type_field(points) narrow_i32
    pub points: i32,
    /// @id 9 True when the type authors Insignificant=yes.
    /// @source type_field(insignificant) bool_nonzero
    pub insignificant: bool,
    /// @id 10 True when the type authors DontScore=yes.
    /// @source type_field(dont_score) bool_nonzero
    pub dont_score: bool,
    /// @id 11 Snapshot-level read outcome; field values are authoritative only when Present.
    /// @source computed(status) identity
    pub status: ReadStatus,
}

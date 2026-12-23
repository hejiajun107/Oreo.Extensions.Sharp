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
    pub type_name_hash: u64,
    /// @id 1 Raw signed Passengers= hold capacity; negative and zero authored values are preserved as authored.
    pub passenger_capacity: i32,
    /// @id 2 SizeLimit= value as an IEEE-754 binary64 number in engine size units; +0.0 when unavailable.
    pub size_limit: f64,
    /// @id 3 Authored Cost= value in credits.
    pub cost: i32,
    /// @id 4 Authored Strength= maximum hit points.
    pub strength: i32,
    /// @id 5 Authored Speed= movement speed as resolved from rules.
    pub speed: i32,
    /// @id 6 Authored Sight= sight range in cells.
    pub sight: i32,
    /// @id 7 Authored TechLevel= as resolved from rules.
    pub tech_level: i32,
    /// @id 8 Authored Points= score value.
    pub points: i32,
    /// @id 9 True when the type authors Insignificant=yes.
    pub insignificant: bool,
    /// @id 10 True when the type authors DontScore=yes.
    pub dont_score: bool,
    /// @id 11 Snapshot-level read outcome; field values are authoritative only when Present.
    pub status: ReadStatus,
}


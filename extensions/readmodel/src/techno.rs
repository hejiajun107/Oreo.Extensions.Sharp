//! @domain techno
//! Semantic snapshot fields for one Techno (infantry, unit, building, aircraft).
//!
//! Phase 1 skeleton: core identity, health/armor, economy hold, transport
//! summary, facing, and the public type/presence flags already known to the
//! engine. Weapons, ammo, mission/target, disguise and modifier details are
//! added to this model in later phases, never as separate manual bindings.

use crate::{HouseId, ObjectId, ReadStatus};

/// Semantic snapshot for one Techno.
#[derive(Debug, Clone, PartialEq)]
pub struct TechnoSnapshot {
    /// @id 0 Stable subject handle of this Techno.
    pub subject: ObjectId,
    /// @id 1 FNV-1a 64-bit hash of the interned resolved type name; stable type lookup key.
    pub type_name_hash: u64,
    /// @id 2 Stable handle of the owning house; zero when unowned.
    pub owner: HouseId,
    /// @id 3 Object category code of the resolved type.
    pub category: u8,
    /// @id 4 Current hit points (integer health, non-negative).
    pub health: i32,
    /// @id 5 Resolved type's maximum Strength in hit points; 0 when the type cannot be resolved.
    pub strength: i32,
    /// @id 6 Current health as an integer percentage of Strength (Health * 100 / Strength); 0 when Strength is 0. Int64 because an extreme legal Health value can exceed Int32 when Strength is small.
    pub health_percent: i64,
    /// @id 7 Veterancy value in percent (100 = veteran, 200 = elite).
    pub experience_percent: i64,
    /// @id 8 Miner hold or slave cargo, in bales.
    pub storage: i64,
    /// @id 9 Subject handle of the transport or garrison building carrying this object; zero when this object is not transported.
    pub transport_subject: ObjectId,
    /// @id 10 Loaded cargo passenger count plus any building garrison occupants.
    pub passenger_count: u32,
    /// @id 11 Remaining transport space: Passengers= less the loaded cargo's Size=, or MaxNumberOccupants= less occupants; never negative.
    pub transport_space_left: u32,
    /// @id 12 Resolved type's raw signed Passengers= hold capacity; negative and zero authored values are preserved as authored.
    pub passenger_capacity: i32,
    /// @id 13 Resolved type's SizeLimit= value as an IEEE-754 binary64 number in engine size units; +0.0 when the type cannot be resolved.
    pub size_limit: f64,
    /// @id 14 Resolved type's bound armor index (not an armor multiplier).
    pub armor_type: u8,
    /// @id 15 Body facing byte (0..255, where 256 steps make a full turn).
    pub facing: u8,
    /// @id 16 Turret facing byte (0..255); a building reports its body facing, and 0 when there is no turret or turret facing.
    pub turret_facing: u8,
    /// @id 17 True when the resolved type authors Insignificant=yes; reads type metadata, not a per-object flag.
    pub insignificant: bool,
    /// @id 18 True when the resolved type authors DontScore=yes; reads type metadata, not end-of-match score state.
    pub dont_score: bool,
    /// @id 19 True while the object's cloak is active (cloaked or cloaking).
    pub cloaked: bool,
    /// @id 20 True while the object's door is not closed (a WeaponsFactory= or Gate= building, or a vehicle with Passengers=).
    pub door_open: bool,
    /// @id 21 True for a building whose working body animation is active; false otherwise.
    pub animating: bool,
    /// @id 22 Snapshot-level read outcome; field values are authoritative only when Present.
    pub status: ReadStatus,
}


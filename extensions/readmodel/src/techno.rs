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
    /// @source target(subject) identity
    pub subject: ObjectId,
    /// @id 1 FNV-1a 64-bit hash of the interned resolved type name; stable type lookup key.
    /// @source reader(26) raw_u64
    pub type_name_hash: u64,
    /// @id 2 Stable handle of the owning house; zero when unowned.
    /// @source reader(1) handle_u64
    pub owner: HouseId,
    /// @id 3 Object category code of the resolved type.
    /// @source reader(2) narrow_u8
    pub category: u8,
    /// @id 4 Current hit points (integer health, non-negative).
    /// @source reader(3) narrow_i32
    pub health: i32,
    /// @id 5 Resolved type's maximum Strength in hit points; 0 when the type cannot be resolved.
    /// @source reader(4) narrow_i32
    pub strength: i32,
    /// @id 6 Current health as an integer percentage of Strength (Health * 100 / Strength); 0 when Strength is 0. Int64 because an extreme legal Health value can exceed Int32 when Strength is small.
    /// @source reader(5) raw_i64
    pub health_percent: i64,
    /// @id 7 Veterancy value in percent (100 = veteran, 200 = elite).
    /// @source reader(15) raw_i64
    pub experience_percent: i64,
    /// @id 8 Miner hold or slave cargo, in bales.
    /// @source reader(17) raw_i64
    pub storage: i64,
    /// @id 9 Subject handle of the transport or garrison building carrying this object; zero when this object is not transported.
    /// @source reader(18) handle_u64
    pub transport_subject: ObjectId,
    /// @id 10 Loaded cargo passenger count plus any building garrison occupants.
    /// @source reader(19) narrow_u32
    pub passenger_count: u32,
    /// @id 11 Remaining transport space: Passengers= less the loaded cargo's Size=, or MaxNumberOccupants= less occupants; never negative.
    /// @source reader(20) narrow_u32
    pub transport_space_left: u32,
    /// @id 12 Resolved type's raw signed Passengers= hold capacity; negative and zero authored values are preserved as authored.
    /// @source reader(251) narrow_i32
    pub passenger_capacity: i32,
    /// @id 13 Resolved type's SizeLimit= value as an IEEE-754 binary64 number in engine size units; +0.0 when the type cannot be resolved.
    /// @source reader(252) f64_bits
    pub size_limit: f64,
    /// @id 14 Resolved type's bound armor index (not an armor multiplier).
    /// @source reader(29) narrow_u8
    pub armor_type: u8,
    /// @id 15 Body facing byte (0..255, where 256 steps make a full turn).
    /// @source reader(27) narrow_u8
    pub facing: u8,
    /// @id 16 Turret facing byte (0..255) when TurretFacingStatus is Present. Reader 28 returns Unsupported when the resolved type has no turret, or when a non-structure has no barrel facing; a structure reports its body facing. When TurretFacingStatus is not Present this value is the default 0, never a successful zero.
    /// @source reader(28) narrow_u8
    /// @optional
    pub turret_facing: u8,
    /// @status_of turret_facing Per-field outcome of reading optional turret_facing. Present only when the value is authoritative; otherwise this is the Reader failure status (for example Unsupported for a non-turret subject) and turret_facing is the default 0.
    pub turret_facing_status: ReadStatus,
    /// @id 17 True when the resolved type authors Insignificant=yes; reads type metadata, not a per-object flag.
    /// @source reader(253) bool_nonzero
    pub insignificant: bool,
    /// @id 18 True when the resolved type authors DontScore=yes; reads type metadata, not end-of-match score state.
    /// @source reader(254) bool_nonzero
    pub dont_score: bool,
    /// @id 19 True while the object's cloak is active (cloaked or cloaking).
    /// @source reader(25) bool_nonzero
    pub cloaked: bool,
    /// @id 20 True while the object's door is not closed (a WeaponsFactory= or Gate= building, or a vehicle with Passengers=) when DoorOpenStatus is Present. Reader 36 has no public Oreo export yet, so real ports report Unsupported; when DoorOpenStatus is not Present this value is the default false, never a successful false.
    /// @source reader(36) bool_nonzero
    /// @optional
    pub door_open: bool,
    /// @status_of door_open Per-field outcome of reading optional door_open. Present only when the value is authoritative; real Oreo ports report Unsupported because Reader 36 has no public export, and door_open is then the default false.
    pub door_open_status: ReadStatus,
    /// @id 21 True for a building whose working body animation is active when AnimatingStatus is Present. Reader 37 is defined only for structures; non-structures report Unsupported. When AnimatingStatus is not Present this value is the default false, never a successful false.
    /// @source reader(37) bool_nonzero
    /// @optional
    pub animating: bool,
    /// @status_of animating Per-field outcome of reading optional animating. Present only when the value is authoritative; non-structures report Unsupported from Reader 37 and animating is then the default false.
    pub animating_status: ReadStatus,
    /// @id 22 Snapshot-level read outcome for required fields; Present when every required field succeeded. Optional field values are authoritative only when their own `*_status` field is Present.
    /// @source computed(status) identity
    pub status: ReadStatus,
}

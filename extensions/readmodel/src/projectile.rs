//! @domain projectile
//! One projectile in flight: stable identity plus the public live flight,
//! payload and arm-timer state of the engine `Projectile`.
//!
//! Every appended field reads a public `Projectile` getter through the closed
//! `projectile_field` family and the projectile's stable subject handle. The
//! `owner` field stays explicitly deferred: the engine exposes no authoritative
//! owner getter on a projectile (`firer_house` is only the palette scheme of a
//! `FirersPalette=` bullet, and `ProjectilePayload::source_house` exists only
//! under the uncompiled Phobos feature), so ownership is never inferred from
//! the firing object. Target kind/coordinate, guidance, trajectory, collision
//! policy, visual frame bytes, fuse frames, expiry and awaited-anim handles are
//! not scalar fields of this slice; `fuse_frames_remaining` is also an
//! `Option<u16>` and would need an optional encoding.

use crate::{HouseId, ObjectId, ReadStatus};

/// Semantic snapshot for one projectile in flight.
#[derive(Debug, Clone, PartialEq)]
pub struct ProjectileSnapshot {
    /// @id 0 Stable subject handle of this projectile.
    /// @source target(subject) identity
    pub subject: ObjectId,
    /// @id 1 FNV-1a 64-bit hash of the resolved projectile type name; 0 when no named type is attached. A named type id that no longer resolves reports Missing rather than a zero hash.
    /// @source projectile_field(type_name_hash) raw_u64
    pub type_name_hash: u64,
    /// @id 2 Stable handle of the house that owns this projectile; zero when unowned. Deferred: the public engine API exposes no authoritative projectile owner (only a palette-specific firer house for `FirersPalette=` bullets), so this is never inferred from the firing object.
    /// @source deferred(no_authoritative_projectile_owner_export) handle_u64
    /// @optional
    pub owner: HouseId,
    /// @status_of owner Per-field outcome of reading optional owner. Present only when an authoritative owner is exported; real Oreo ports report Unsupported with the default zero HouseId until an owner accessor exists.
    pub owner_status: ReadStatus,
    /// @id 3 Snapshot-level read outcome; field values are authoritative only when Present.
    /// @source computed(status) identity
    pub status: ReadStatus,
    /// @id 4 Current projectile X position in signed leptons (cells hold 256 leptons).
    /// @source projectile_field(position_x) narrow_i32
    pub position_x: i32,
    /// @id 5 Current projectile Y position in signed leptons.
    /// @source projectile_field(position_y) narrow_i32
    pub position_y: i32,
    /// @id 6 Current projectile Z position in signed leptons.
    /// @source projectile_field(position_z) narrow_i32
    pub position_z: i32,
    /// @id 7 Current binary64 velocity X in leptons per frame. Authored integer components read exactly; the slot carries the IEEE-754 bits and the adapter decodes a binary64 value.
    /// @source projectile_field(velocity_x) f64_bits
    pub velocity_x: f64,
    /// @id 8 Current binary64 velocity Y in leptons per frame.
    /// @source projectile_field(velocity_y) f64_bits
    pub velocity_y: f64,
    /// @id 9 Current binary64 velocity Z in leptons per frame.
    /// @source projectile_field(velocity_z) f64_bits
    pub velocity_z: f64,
    /// @id 10 Current travel speed in leptons per frame (`ftol(|velocity|)` at launch, not the authored weapon Speed).
    /// @source projectile_field(speed_leptons_per_frame) narrow_u16
    pub speed_leptons_per_frame: u16,
    /// @id 11 Payload base damage before target/warhead resolution; signed authored value with firing-side modifiers already applied.
    /// @source projectile_field(base_damage) narrow_i32
    pub base_damage: i32,
    /// @id 12 Payload damage after the 1/256 damage multiplier (`multiplier * base >> 8`, wrapping 32-bit multiply); signed.
    /// @source projectile_field(area_damage) narrow_i32
    pub area_damage: i32,
    /// @id 13 FNV-1a 64-bit hash of the payload warhead type name; a missing warhead name reports Missing.
    /// @source projectile_field(warhead_name_hash) raw_u64
    pub warhead_name_hash: u64,
    /// @id 14 Frames remaining on the native arm timer at the simulation's current binary frame; can be zero or negative once expired.
    /// @source projectile_field(arm_timer_remaining) narrow_i32
    pub arm_timer_remaining: i32,
    /// @id 15 Total duration of the native arm timer in frames (signed authored arm frames).
    /// @source projectile_field(arm_timer_duration) narrow_i32
    pub arm_timer_duration: i32,
    /// @id 16 Stable id of the firing object (source); 0 when no attacker is recorded. Not a house or a type reference.
    /// @source projectile_field(source_id) raw_u64
    pub source_id: u64,
    /// @id 17 True while the projectile sits on a bridge deck (native `OnBridge`).
    /// @source projectile_field(on_bridge) bool_nonzero
    pub on_bridge: bool,
    /// @id 18 True for homing projectiles that update their destination from the live target.
    /// @source projectile_field(tracks_target) bool_nonzero
    pub tracks_target: bool,
}

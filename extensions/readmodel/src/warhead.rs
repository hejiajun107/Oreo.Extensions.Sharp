//! @domain warhead
//! Resolved numeric damage-profile and effect flags of one warhead type.
//!
//! A warhead is identified by the FNV-1a 64-bit hash of its section ID and all
//! values come from the public resolved `WarheadType` view held by the rule
//! set. Only scalar public fields with documented semantics are exposed:
//! splash radius and inset, falloff at maximum spread, infantry death selector,
//! damage/effect flags and prone-damage proration. Array-valued fields (the
//! eleven armor `Verses=` fractions, debris lists, `AnimList=` and Phobos list
//! rules), strings and bitmask house-target rules are deferred until an array
//! or enum read family exists. The Phobos AttachEffect attach/remove rule block
//! is compiled out of the current engine (`cfg(feature = "phobos")`) and has no
//! public accessor, so it is explicitly not represented here.

use crate::ReadStatus;

/// Resolved scalar fields for one warhead type.
#[derive(Debug, Clone, PartialEq)]
pub struct WarheadSnapshot {
    /// @id 0 FNV-1a 64-bit hash of the interned warhead type name; stable lookup key.
    /// @source target(type_name_hash) identity
    pub type_name_hash: u64,
    /// @id 1 Splash radius in map cells from CellSpread= (default 0, direct hit only); native binary32 value widened to binary64.
    /// @source warhead_field(cell_spread_f64) f64_bits
    pub cell_spread: f64,
    /// @id 2 Native binary32 CellInset= in cells (default 0.0) widened exactly to binary64; the inset subtracted from splash reach.
    /// @source warhead_field(cell_inset_f32) f64_bits
    pub cell_inset: f64,
    /// @id 3 Damage fraction applied at maximum spread distance from PercentAtMax= (default 1.0); native binary32 widened to binary64.
    /// @source warhead_field(percent_at_max_f64) f64_bits
    pub percent_at_max: f64,
    /// @id 4 Authored InfDeath= signed infantry death-ladder selector (default 0); values outside the engine ladder range 1..=10 are preserved as authored.
    /// @source warhead_field(inf_death) narrow_i32
    pub inf_death: i32,
    /// @id 5 True when the warhead authors Wall=yes and can damage walls and bridges.
    /// @source warhead_field(wall) bool_nonzero
    pub wall: bool,
    /// @id 6 True when the warhead authors Wood=yes and can damage terrain objects through the Wood armor gate.
    /// @source warhead_field(wood) bool_nonzero
    pub wood: bool,
    /// @id 7 True when the warhead authors Fire=yes.
    /// @source warhead_field(fire) bool_nonzero
    pub fire: bool,
    /// @id 8 True when the warhead authors Rocker=yes (area-damage rocker impulse enabled).
    /// @source warhead_field(rocker) bool_nonzero
    pub rocker: bool,
    /// @id 9 True when the warhead authors DirectRocker=yes (direct-hit rocker impulse enabled; retained authored flag even where stock rules never enable it).
    /// @source warhead_field(direct_rocker) bool_nonzero
    pub direct_rocker: bool,
    /// @id 10 True when the warhead authors Conventional=yes (a conventional warhead with no special detonation effect).
    /// @source warhead_field(conventional) bool_nonzero
    pub conventional: bool,
    /// @id 11 True when the warhead authors PenetratesBunker=yes and can reach a target installed in a bunker.
    /// @source warhead_field(penetrates_bunker) bool_nonzero
    pub penetrates_bunker: bool,
    /// @id 12 Authored ProneDamage= fraction (default 1.0) scaling raw damage against a prone infantryman; stored as full binary64 precision.
    /// @source warhead_field(prone_damage_f64) f64_bits
    pub prone_damage: f64,
    /// @id 13 Snapshot-level read outcome; field values are authoritative only when Present.
    /// @source computed(status) identity
    pub status: ReadStatus,
}

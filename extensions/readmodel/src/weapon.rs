//! @domain weapon
//! Resolved authored and derived fields of one weapon type.
//!
//! A weapon is identified by the FNV-1a 64-bit hash of its section ID and all
//! values come from the public resolved `WeaponType` view held by the rule set.
//! Ranges and minimum range are raw native leptons (`cells * 256`); ROF and
//! burst are native frame/round counts. The resolved warhead and projectile
//! are exposed as their type-name hashes so they can address the corresponding
//! domain snapshot. Lists (reports, animation names, colours), strings and
//! Phobos AttachEffect gating lists are deferred until a text/array read family
//! exists; `Ammo=` cost and `ApplyDamage=` have no public compiled accessor.

use crate::ReadStatus;

/// Resolved descriptor for one weapon type.
#[derive(Debug, Clone, PartialEq)]
pub struct WeaponSnapshot {
    /// @id 0 FNV-1a 64-bit hash of the interned weapon type name; stable lookup key.
    /// @source target(type_name_hash) identity
    pub type_name_hash: u64,
    /// @id 1 Authored base Damage= value per hit as resolved from rules; negative values are preserved.
    /// @source weapon_field(damage) narrow_i32
    pub damage: i32,
    /// @id 2 Resolved maximum range in leptons (Range= cells * 256 as the engine stores it); authored -2 becomes the stored -512 infinite sentinel, and negative values are preserved as resolved.
    /// @source weapon_field(range_leptons) narrow_i32
    pub range: i32,
    /// @id 3 Native ROF= reload delay in frames between consecutive shots (lower is faster).
    /// @source weapon_field(rof) narrow_i32
    pub rof: i32,
    /// @id 4 Snapshot-level read outcome; field values are authoritative only when Present.
    /// @source computed(status) identity
    pub status: ReadStatus,
    /// @id 5 Native Burst= rapid shots per attack cycle (default 1); after the full burst the ROF cooldown begins.
    /// @source weapon_field(burst) narrow_i32
    pub burst: i32,
    /// @id 6 Native stored projectile travel speed in leptons per frame after the ballistic postpass (authored Speed=40 reads 102); zero alone does not designate hitscan.
    /// @source weapon_field(speed) narrow_i32
    pub speed: i32,
    /// @id 7 Resolved MinimumRange= in leptons (cells * 256 as the engine stores it); negative values are preserved as resolved.
    /// @source weapon_field(minimum_range_leptons) narrow_i32
    pub minimum_range: i32,
    /// @id 8 Authored AmbientDamage= dealt to units standing near the weapon's owner.
    /// @source weapon_field(ambient_damage) narrow_i32
    pub ambient_damage: i32,
    /// @id 9 Authored RadLevel= radiation level emitted on impact.
    /// @source weapon_field(rad_level) narrow_i32
    pub rad_level: i32,
    /// @id 10 FNV-1a 64-bit hash of the resolved Warhead= section ID (the WarheadSnapshot lookup key); 0 when the resolved weapon has no resolvable warhead.
    /// @source weapon_field(warhead_name_hash) raw_u64
    pub warhead_name_hash: u64,
    /// @id 11 FNV-1a 64-bit hash of the resolved Projectile= section ID; 0 when the resolved weapon has no resolvable projectile.
    /// @source weapon_field(projectile_name_hash) raw_u64
    pub projectile_name_hash: u64,
    /// @id 12 Kratos NoMoneyNoTalk= funds threshold as authored: positive requires that much available money, negative refuses while the house holds more than its magnitude, and 0 is no threshold.
    /// @source weapon_field(no_money_no_talk) narrow_i32
    pub no_money_no_talk: i32,
    /// @id 13 True when Kratos DontNeedMoney=yes makes the weapon ignore NoMoneyNoTalk.
    /// @source weapon_field(dont_need_money) bool_nonzero
    pub dont_need_money: bool,
}

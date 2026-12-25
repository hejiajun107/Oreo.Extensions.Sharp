//! Lightweight generic source-routed engine adapter (RFC 0002 R23-R25/G11).
//!
//! This module is the handwritten adapter in the extension layer. It is
//! deliberately a small closed router over generic engine read families, not a
//! per-field provider trait: every model field declares one `@source` mapping
//! in its Rust declaration, generated tables carry those descriptors, and the
//! generated snapshot fillers ask [`Adapter::read_slot`] for each field.
//!
//! Engine-specific access is isolated behind [`EngineReadPort`]. The port is
//! intentionally expressed in generic operations (`read_reader_property`,
//! `read_type_field`, `read_weapon_field`, `read_warhead_field`,
//! `read_projectile_field`, `read_anim_field`, `read_map_cell_field`,
//! `read_art_presence`, `read_house_credits`, `read_constant`, `read_custom`)
//! rather than one method per model field.
//! Tests use mocked ports; wiring a real engine port is a separate integration
//! step and requires public engine-exported generic read APIs.
//!
//! Already-served fields add zero provider code: a new model field only needs
//! its `@source` declaration and regeneration. A genuinely adapter-derivable
//! source registers one small function in the custom registry through
//! [`Adapter::register_custom`].

use std::fmt;

use crate::ReadStatus;

/// Closed set of source families understood by the generic router.
#[derive(Debug, Clone, Copy, PartialEq, Eq, Hash)]
pub enum SourceKind {
    /// A handle/identity value supplied directly by the read target.
    Target,
    /// A property served by the generic Reader Host numeric property API.
    Reader,
    /// A field of a resolved object type looked up by its stable type key.
    TypeField,
    /// A field of a resolved weapon looked up by its stable type-name hash.
    WeaponField,
    /// A field of a resolved warhead looked up by its stable type-name hash.
    WarheadField,
    /// A live projectile field looked up by its stable subject handle.
    ProjectileField,
    /// A live anim field looked up by its stable subject handle.
    AnimField,
    /// A resolved map-cell field looked up by its cell coordinate pair.
    MapCellField,
    /// Presence of one cameo-family field in the resolved ART entry.
    ArtPresence,
    /// A house's authoritative credits balance.
    HouseCredits,
    /// A well-known adapter/engine roster constant.
    Constant,
    /// One bounded index of a caller-provided subject roster window.
    RosterSlot,
    /// A registered adapter-local custom source function.
    Custom,
    /// A field with no exported generic engine read path in this wave.
    Deferred,
    /// Snapshot status synthesized by the generated filler, not read.
    Computed,
}

impl SourceKind {
    /// Returns the canonical snake_case name used in schemas and descriptors.
    pub const fn as_str(self) -> &'static str {
        match self {
            Self::Target => "target",
            Self::Reader => "reader",
            Self::TypeField => "type_field",
            Self::WeaponField => "weapon_field",
            Self::WarheadField => "warhead_field",
            Self::ProjectileField => "projectile_field",
            Self::AnimField => "anim_field",
            Self::MapCellField => "map_cell_field",
            Self::ArtPresence => "art_presence",
            Self::HouseCredits => "house_credits",
            Self::Constant => "constant",
            Self::RosterSlot => "roster_slot",
            Self::Custom => "custom",
            Self::Deferred => "deferred",
            Self::Computed => "computed",
        }
    }
}

/// Closed set of value conversion/narrowing rules applied after a read.
#[derive(Debug, Clone, Copy, PartialEq, Eq, Hash)]
pub enum Conversion {
    /// Pass the slot through unchanged (target handles and computed status).
    Identity,
    /// Interpret the raw Reader/Rules integer as a signed 64-bit value.
    RawI64,
    /// Reinterpret the raw integer bits as an unsigned 64-bit value.
    RawU64,
    /// Require a non-negative raw integer handle and produce a `u64` handle.
    HandleU64,
    /// IEEE-754 binary64 bits carried in an integer slot.
    F64Bits,
    /// Boolean conversion: booleans pass through; integer zero is false, nonzero true.
    BoolNonzero,
    /// Narrow to `u8`; out-of-range values report [`ReadStatus::Overflow`].
    NarrowU8,
    /// Narrow to `u16`; out-of-range values report [`ReadStatus::Overflow`].
    NarrowU16,
    /// Narrow to `u32`; out-of-range values report [`ReadStatus::Overflow`].
    NarrowU32,
    /// Narrow to `i32`; out-of-range values report [`ReadStatus::Overflow`].
    NarrowI32,
}

impl Conversion {
    /// Returns the canonical snake_case name used in schemas and descriptors.
    pub const fn as_str(self) -> &'static str {
        match self {
            Self::Identity => "identity",
            Self::RawI64 => "raw_i64",
            Self::RawU64 => "raw_u64",
            Self::HandleU64 => "handle_u64",
            Self::F64Bits => "f64_bits",
            Self::BoolNonzero => "bool_nonzero",
            Self::NarrowU8 => "narrow_u8",
            Self::NarrowU16 => "narrow_u16",
            Self::NarrowU32 => "narrow_u32",
            Self::NarrowI32 => "narrow_i32",
        }
    }
}

/// Closed set of resolved object-type fields exposed by the generic type port.
#[derive(Debug, Clone, Copy, PartialEq, Eq, Hash)]
pub enum TypeField {
    /// Authored `Passengers=` raw signed capacity.
    Passengers,
    /// Authored `SizeLimit=` value carried as IEEE-754 binary64 bits.
    SizeLimit,
    /// Authored `Cost=` credits.
    Cost,
    /// Authored `Strength=` hit points.
    Strength,
    /// Authored `Speed=` movement speed.
    Speed,
    /// Authored `Sight=` sight range.
    Sight,
    /// Authored `TechLevel=`.
    TechLevel,
    /// Authored `Points=`.
    Points,
    /// Authored `Insignificant=yes`.
    Insignificant,
    /// Authored `DontScore=yes`.
    DontScore,
}

impl TypeField {
    /// Returns the canonical snake_case name used in schemas and descriptors.
    pub const fn as_str(self) -> &'static str {
        match self {
            Self::Passengers => "passengers",
            Self::SizeLimit => "size_limit",
            Self::Cost => "cost",
            Self::Strength => "strength",
            Self::Speed => "speed",
            Self::Sight => "sight",
            Self::TechLevel => "tech_level",
            Self::Points => "points",
            Self::Insignificant => "insignificant",
            Self::DontScore => "dont_score",
        }
    }
}

/// Closed set of resolved weapon fields exposed by the generic port.
///
/// A weapon is addressed by the FNV-1a 64-bit hash of its section ID in
/// [`ReadTarget::type_name_hash`]. Values are the public resolved weapon
/// fields; the adapter never reads engine-private layout.
#[derive(Debug, Clone, Copy, PartialEq, Eq, Hash)]
pub enum WeaponField {
    /// Authored `Damage=` value per hit.
    Damage,
    /// Resolved maximum range in leptons (`Range=` cells * 256); `-512` is the stored `-2` infinite sentinel.
    RangeLeptons,
    /// Native `ROF=` frames between consecutive shots.
    Rof,
    /// Native `Burst=` rapid shots per attack cycle.
    Burst,
    /// Native stored travel speed in leptons per frame after the per-pass ballistic postpass.
    Speed,
    /// Resolved `MinimumRange=` in leptons.
    MinimumRangeLeptons,
    /// Authored `AmbientDamage=` dealt to units near the firer.
    AmbientDamage,
    /// Authored `RadLevel=` radiation level emitted on impact.
    RadLevel,
    /// FNV-1a 64-bit hash of the weapon's resolved `Warhead=` type ID; `0` when none resolves.
    WarheadNameHash,
    /// FNV-1a 64-bit hash of the weapon's resolved `Projectile=` type ID; `0` when none resolves.
    ProjectileNameHash,
    /// Kratos `NoMoneyNoTalk=` threshold; negative values refuse while the house holds more than its magnitude.
    NoMoneyNoTalk,
    /// Kratos `DontNeedMoney=`: the weapon ignores `NoMoneyNoTalk`.
    DontNeedMoney,
}

impl WeaponField {
    /// Returns the canonical snake_case name used in schemas and descriptors.
    pub const fn as_str(self) -> &'static str {
        match self {
            Self::Damage => "damage",
            Self::RangeLeptons => "range_leptons",
            Self::Rof => "rof",
            Self::Burst => "burst",
            Self::Speed => "speed",
            Self::MinimumRangeLeptons => "minimum_range_leptons",
            Self::AmbientDamage => "ambient_damage",
            Self::RadLevel => "rad_level",
            Self::WarheadNameHash => "warhead_name_hash",
            Self::ProjectileNameHash => "projectile_name_hash",
            Self::NoMoneyNoTalk => "no_money_no_talk",
            Self::DontNeedMoney => "dont_need_money",
        }
    }
}

/// Closed set of resolved warhead fields exposed by the generic port.
///
/// A warhead is addressed by the FNV-1a 64-bit hash of its section ID in
/// [`ReadTarget::type_name_hash`]. Array-valued engine fields (armor verses,
/// debris lists, animation lists, AttachEffect name lists) are deliberately not
/// part of this scalar family.
#[derive(Debug, Clone, Copy, PartialEq, Eq, Hash)]
pub enum WarheadField {
    /// Native binary32 `CellSpread=` splash radius widened to binary64, in cells; the raw slot carries the binary64 bits.
    CellSpreadF64,
    /// Native binary32 `CellInset=` widened exactly to binary64, in cells; the raw slot carries the binary64 bits.
    CellInsetF32,
    /// Native `PercentAtMax=` damage fraction at maximum spread distance; the raw slot carries the binary64 bits.
    PercentAtMaxF64,
    /// Authored `InfDeath=` signed death-ladder selector; values outside `1..=10` are preserved as authored.
    InfDeath,
    /// `Wall=yes`: the warhead can damage walls and bridges.
    Wall,
    /// `Wood=yes`: the warhead can damage terrain objects through the Wood armor gate.
    Wood,
    /// `Fire=yes`: the warhead sets targets alight.
    Fire,
    /// `Rocker=yes`: area-damage rocker impulse is enabled.
    Rocker,
    /// `DirectRocker=yes`: direct-hit rocker impulse is enabled.
    DirectRocker,
    /// `Conventional=yes`: the warhead is a conventional (no special effect) detonation.
    Conventional,
    /// `PenetratesBunker=yes`: the warhead reaches a target installed in a bunker.
    PenetratesBunker,
    /// Authored `ProneDamage=` raw proration fraction applied to a prone infantryman; the raw slot carries the binary64 bits.
    ProneDamageF64,
}

impl WarheadField {
    /// Returns the canonical snake_case name used in schemas and descriptors.
    pub const fn as_str(self) -> &'static str {
        match self {
            Self::CellSpreadF64 => "cell_spread_f64",
            Self::CellInsetF32 => "cell_inset_f32",
            Self::PercentAtMaxF64 => "percent_at_max_f64",
            Self::InfDeath => "inf_death",
            Self::Wall => "wall",
            Self::Wood => "wood",
            Self::Fire => "fire",
            Self::Rocker => "rocker",
            Self::DirectRocker => "direct_rocker",
            Self::Conventional => "conventional",
            Self::PenetratesBunker => "penetrates_bunker",
            Self::ProneDamageF64 => "prone_damage_f64",
        }
    }
}

/// Closed set of live projectile fields exposed by the generic port.
///
/// A projectile is addressed by its stable subject handle in
/// [`ReadTarget::subject`]. Values are public `Projectile` getters only; the
/// port never reads engine-private layout. There is no authoritative public
/// owner getter on `Projectile` (only the palette-specific `firer_house`), so
/// owner is not part of this family.
#[derive(Debug, Clone, Copy, PartialEq, Eq, Hash)]
pub enum ProjectileField {
    /// FNV-1a 64-bit hash of the resolved projectile type name; `0` when no projectile type is attached.
    TypeNameHash,
    /// Current X position in signed leptons.
    PositionX,
    /// Current Y position in signed leptons.
    PositionY,
    /// Current Z position in signed leptons.
    PositionZ,
    /// Current binary64 velocity X in leptons per frame; the raw slot carries the IEEE-754 bits.
    VelocityX,
    /// Current binary64 velocity Y in leptons per frame; the raw slot carries the IEEE-754 bits.
    VelocityY,
    /// Current binary64 velocity Z in leptons per frame; the raw slot carries the IEEE-754 bits.
    VelocityZ,
    /// Current travel speed in leptons per frame (native `ftol(|velocity|)` clamp).
    SpeedLeptonsPerFrame,
    /// Unscaled payload base damage before target/warhead resolution.
    BaseDamage,
    /// Payload damage after the 1/256 damage multiplier (`multiplier * base >> 8`).
    AreaDamage,
    /// FNV-1a 64-bit hash of the payload's warhead type name.
    WarheadNameHash,
    /// Frames remaining on the native arm timer at the simulation's current binary frame.
    ArmTimerRemaining,
    /// Total duration of the native arm timer in frames.
    ArmTimerDuration,
    /// Stable id of the firing object; `0` when no attacker is recorded.
    SourceId,
    /// Whether the projectile currently sits on a bridge deck.
    OnBridge,
    /// Whether homing updates its destination from the live target.
    TracksTarget,
}

impl ProjectileField {
    /// Returns the canonical snake_case name used in schemas and descriptors.
    pub const fn as_str(self) -> &'static str {
        match self {
            Self::TypeNameHash => "type_name_hash",
            Self::PositionX => "position_x",
            Self::PositionY => "position_y",
            Self::PositionZ => "position_z",
            Self::VelocityX => "velocity_x",
            Self::VelocityY => "velocity_y",
            Self::VelocityZ => "velocity_z",
            Self::SpeedLeptonsPerFrame => "speed_leptons_per_frame",
            Self::BaseDamage => "base_damage",
            Self::AreaDamage => "area_damage",
            Self::WarheadNameHash => "warhead_name_hash",
            Self::ArmTimerRemaining => "arm_timer_remaining",
            Self::ArmTimerDuration => "arm_timer_duration",
            Self::SourceId => "source_id",
            Self::OnBridge => "on_bridge",
            Self::TracksTarget => "tracks_target",
        }
    }
}

/// Closed set of live anim fields exposed by the generic port.
///
/// An anim is addressed by its stable subject handle in
/// [`ReadTarget::subject`]. Positions are the absolute world coordinates the
/// public `Simulation::anim_absolute_coord` resolves for an attached anim.
#[derive(Debug, Clone, Copy, PartialEq, Eq, Hash)]
pub enum AnimField {
    /// FNV-1a 64-bit hash of the anim's interned type name.
    TypeNameHash,
    /// Absolute world X coordinate in signed leptons.
    WorldX,
    /// Absolute world Y coordinate in signed leptons.
    WorldY,
    /// Absolute world Z coordinate in signed leptons.
    WorldZ,
    /// Current animation frame index.
    CurrentFrame,
    /// Per-frame animation step.
    FrameStep,
    /// Remaining constructor or random-loop delay in frames.
    DelayRemaining,
    /// Rate reload countdown.
    RateReload,
    /// Remaining loops encoded by the runtime.
    LoopRemaining,
    /// Effective end frame.
    EffectiveEnd,
    /// Effective loop end frame.
    EffectiveLoopEnd,
    /// Z draw adjustment in leptons.
    ZAdjust,
    /// Raw draw flags without the internal full-bright weapon flash bit.
    DrawFlags,
    /// Whether the anim is scheduled inactive.
    Inactive,
    /// Whether the anim is paused.
    Paused,
    /// Whether the anim has completed.
    Completed,
}

impl AnimField {
    /// Returns the canonical snake_case name used in schemas and descriptors.
    pub const fn as_str(self) -> &'static str {
        match self {
            Self::TypeNameHash => "type_name_hash",
            Self::WorldX => "world_x",
            Self::WorldY => "world_y",
            Self::WorldZ => "world_z",
            Self::CurrentFrame => "current_frame",
            Self::FrameStep => "frame_step",
            Self::DelayRemaining => "delay_remaining",
            Self::RateReload => "rate_reload",
            Self::LoopRemaining => "loop_remaining",
            Self::EffectiveEnd => "effective_end",
            Self::EffectiveLoopEnd => "effective_loop_end",
            Self::ZAdjust => "z_adjust",
            Self::DrawFlags => "draw_flags",
            Self::Inactive => "inactive",
            Self::Paused => "paused",
            Self::Completed => "completed",
        }
    }
}

/// Closed set of resolved map-cell fields exposed by the generic port.
///
/// A cell is addressed by [`ReadTarget::cell_x`] and [`ReadTarget::cell_y`].
/// Values are the public resolved-terrain cell fields; the port consults the
/// simulation's live resolved terrain grid.
#[derive(Debug, Clone, Copy, PartialEq, Eq, Hash)]
pub enum MapCellField {
    /// Resolved terrain grid width in cells.
    MapWidth,
    /// Resolved terrain grid height in cells.
    MapHeight,
    /// Current resolved `CellClass+0xEC` land type after TMP and overlay derivation.
    LandType,
    /// Underlying land type before overlay overrides.
    BaseLandType,
    /// Raw slope type byte.
    SlopeType,
    /// Registered pristine TMP template height byte.
    TemplateHeight,
    /// Signed low-byte pixel height of the pristine TMP.
    HeightInPixels,
    /// Current resolved cell level.
    Level,
    /// Cached movement zone classification (0..=7).
    ZoneType,
    /// Whether terrain or overlays block ground walking.
    GroundWalkBlocked,
    /// Whether base terrain blocks walking, excluding overlays and objects.
    BaseGroundWalkBlocked,
    /// Whether the base terrain blocks building placement.
    BaseBuildBlocked,
    /// Whether the current overlay blocks the cell.
    OverlayBlocks,
    /// Whether the cell lies outside the production playfield.
    OutsidePlayfield,
    /// Whether the cell structurally carries a bridge deck.
    HasBridgeDeck,
    /// Whether the bridge deck is walkable.
    BridgeWalkable,
    /// Whether the cell is a bridge transition.
    BridgeTransition,
    /// Bridge deck level byte.
    BridgeDeckLevel,
    /// Raw bridge facts flags.
    BridgeFlags,
    /// Final resolved terrain tile index (signed; sentinel when no tile).
    FinalTileIndex,
    /// Final resolved terrain tile sub-tile index.
    FinalSubTile,
}

impl MapCellField {
    /// Returns the canonical snake_case name used in schemas and descriptors.
    pub const fn as_str(self) -> &'static str {
        match self {
            Self::MapWidth => "map_width",
            Self::MapHeight => "map_height",
            Self::LandType => "land_type",
            Self::BaseLandType => "base_land_type",
            Self::SlopeType => "slope_type",
            Self::TemplateHeight => "template_height",
            Self::HeightInPixels => "height_in_pixels",
            Self::Level => "level",
            Self::ZoneType => "zone_type",
            Self::GroundWalkBlocked => "ground_walk_blocked",
            Self::BaseGroundWalkBlocked => "base_ground_walk_blocked",
            Self::BaseBuildBlocked => "base_build_blocked",
            Self::OverlayBlocks => "overlay_blocks",
            Self::OutsidePlayfield => "outside_playfield",
            Self::HasBridgeDeck => "has_bridge_deck",
            Self::BridgeWalkable => "bridge_walkable",
            Self::BridgeTransition => "bridge_transition",
            Self::BridgeDeckLevel => "bridge_deck_level",
            Self::BridgeFlags => "bridge_flags",
            Self::FinalTileIndex => "final_tile_index",
            Self::FinalSubTile => "final_sub_tile",
        }
    }
}

/// Closed set of ART cameo-family presence fields.
#[derive(Debug, Clone, Copy, PartialEq, Eq, Hash)]
pub enum ArtField {
    /// Primary `Cameo=` identifier presence.
    Cameo,
    /// Alternate `AltCameo=` identifier presence.
    AltCameo,
    /// Primary `CameoPCX=` identifier presence.
    CameoPcx,
    /// Alternate `AltCameoPCX=` identifier presence.
    AltCameoPcx,
    /// Primary `CameoPicture=` identifier presence.
    CameoPicture,
    /// Alternate `AltCameoPicture=` identifier presence.
    AltCameoPicture,
}

impl ArtField {
    /// Returns the canonical snake_case name used in schemas and descriptors.
    pub const fn as_str(self) -> &'static str {
        match self {
            Self::Cameo => "cameo",
            Self::AltCameo => "alt_cameo",
            Self::CameoPcx => "cameo_pcx",
            Self::AltCameoPcx => "alt_cameo_pcx",
            Self::CameoPicture => "cameo_picture",
            Self::AltCameoPicture => "alt_cameo_picture",
        }
    }
}

/// Closed set of adapter/engine constants readable through the generic port.
#[derive(Debug, Clone, Copy, PartialEq, Eq, Hash)]
pub enum ConstantName {
    /// First roster property id (300 in the current native ABI).
    RosterSlotFirst,
    /// Number of roster property slots (128 in the current native ABI).
    RosterSlotCount,
}

impl ConstantName {
    /// Returns the canonical snake_case name used in schemas and descriptors.
    pub const fn as_str(self) -> &'static str {
        match self {
            Self::RosterSlotFirst => "roster_slot_first",
            Self::RosterSlotCount => "roster_slot_count",
        }
    }
}

/// Closed source argument payload carried by [`SourceSpec`].
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub enum SourceArg {
    /// No argument (house credits).
    None,
    /// A field name supplied by the read target.
    TargetField(&'static str),
    /// Generic Reader Host numeric property id.
    ReaderProperty(i32),
    /// Generic resolved object-type field.
    TypeField(TypeField),
    /// Generic resolved weapon field.
    WeaponField(WeaponField),
    /// Generic resolved warhead field.
    WarheadField(WarheadField),
    /// Generic live projectile field.
    ProjectileField(ProjectileField),
    /// Generic live anim field.
    AnimField(AnimField),
    /// Generic resolved map-cell field.
    MapCellField(MapCellField),
    /// Generic ART presence field.
    ArtField(ArtField),
    /// Adapter/engine roster constant name.
    ConstantName(ConstantName),
    /// Closed roster family name (currently only the passenger roster).
    RosterFamily(&'static str),
    /// Registered custom source id and name.
    CustomName {
        /// Stable adapter custom-source id (FNV-1a 32-bit of the name).
        id: u32,
        /// Declared custom source name, passed to the handler as its argument.
        name: &'static str,
    },
    /// Deferred reason; never sent to the port.
    Reason(&'static str),
    /// Computed status field name.
    StatusField(&'static str),
}

/// One field's closed source descriptor: family, argument and conversion.
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub struct SourceSpec {
    /// Closed source family.
    pub kind: SourceKind,
    /// Closed source argument.
    pub arg: SourceArg,
    /// Conversion applied after a successful read.
    pub conversion: Conversion,
}

impl SourceSpec {
    /// A handle/identity field provided directly by the read target.
    pub const fn target(field: &'static str) -> Self {
        Self { kind: SourceKind::Target, arg: SourceArg::TargetField(field), conversion: Conversion::Identity }
    }

    /// A Reader Host numeric property read with the given conversion semantics.
    pub const fn reader(property_id: i32, conversion: Conversion) -> Self {
        Self { kind: SourceKind::Reader, arg: SourceArg::ReaderProperty(property_id), conversion }
    }

    /// A resolved object-type field read with the given conversion semantics.
    pub const fn type_field(field: TypeField, conversion: Conversion) -> Self {
        Self { kind: SourceKind::TypeField, arg: SourceArg::TypeField(field), conversion }
    }

    /// A resolved weapon field read with the given conversion semantics.
    pub const fn weapon_field(field: WeaponField, conversion: Conversion) -> Self {
        Self { kind: SourceKind::WeaponField, arg: SourceArg::WeaponField(field), conversion }
    }

    /// A resolved warhead field read with the given conversion semantics.
    pub const fn warhead_field(field: WarheadField, conversion: Conversion) -> Self {
        Self { kind: SourceKind::WarheadField, arg: SourceArg::WarheadField(field), conversion }
    }

    /// A live projectile field read with the given conversion semantics.
    pub const fn projectile_field(field: ProjectileField, conversion: Conversion) -> Self {
        Self { kind: SourceKind::ProjectileField, arg: SourceArg::ProjectileField(field), conversion }
    }

    /// A live anim field read with the given conversion semantics.
    pub const fn anim_field(field: AnimField, conversion: Conversion) -> Self {
        Self { kind: SourceKind::AnimField, arg: SourceArg::AnimField(field), conversion }
    }

    /// A resolved map-cell field read with the given conversion semantics.
    pub const fn map_cell_field(field: MapCellField, conversion: Conversion) -> Self {
        Self { kind: SourceKind::MapCellField, arg: SourceArg::MapCellField(field), conversion }
    }

    /// An ART cameo-family presence field read with the given conversion semantics.
    pub const fn art_presence(field: ArtField, conversion: Conversion) -> Self {
        Self { kind: SourceKind::ArtPresence, arg: SourceArg::ArtField(field), conversion }
    }

    /// A house credits balance read.
    pub const fn house_credits() -> Self {
        Self { kind: SourceKind::HouseCredits, arg: SourceArg::None, conversion: Conversion::RawI64 }
    }

    /// A well-known adapter/engine constant read.
    pub const fn constant(name: ConstantName, conversion: Conversion) -> Self {
        Self { kind: SourceKind::Constant, arg: SourceArg::ConstantName(name), conversion }
    }

    /// A bounded roster element family. Generated list fillers loop the
    /// requested fixed array length through [`Adapter::read_roster_slot`].
    pub const fn roster_slot(family: &'static str, conversion: Conversion) -> Self {
        Self { kind: SourceKind::RosterSlot, arg: SourceArg::RosterFamily(family), conversion }
    }

    /// A registered adapter-local custom source function.
    pub const fn custom(id: u32, name: &'static str, conversion: Conversion) -> Self {
        Self { kind: SourceKind::Custom, arg: SourceArg::CustomName { id, name }, conversion }
    }

    /// A field with no exported generic read path in this wave; yields `Unsupported`.
    pub const fn deferred(reason: &'static str, conversion: Conversion) -> Self {
        Self { kind: SourceKind::Deferred, arg: SourceArg::Reason(reason), conversion }
    }

    /// A computed snapshot status field synthesized by generated fillers.
    pub const fn computed(field: &'static str) -> Self {
        Self { kind: SourceKind::Computed, arg: SourceArg::StatusField(field), conversion: Conversion::Identity }
    }

    /// Returns the source family.
    pub const fn kind(&self) -> SourceKind {
        self.kind
    }

    /// Returns the conversion semantics.
    pub const fn conversion(&self) -> Conversion {
        self.conversion
    }
}

/// Stable custom-source id: FNV-1a 32-bit over the UTF-8 source name.
pub const fn custom_source_id(name: &str) -> u32 {
    let bytes = name.as_bytes();
    let mut hash: u32 = 2_166_136_261;
    let mut index = 0;
    while index < bytes.len() {
        hash ^= bytes[index] as u32;
        hash = hash.wrapping_mul(16_777_619);
        index += 1;
    }
    hash
}

/// Descriptor for one declared model field, emitted into generated source tables.
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub struct FieldSource {
    /// Rust model name (`<Model>Snapshot`).
    pub model: &'static str,
    /// Rust field name (`snake_case`).
    pub field: &'static str,
    /// Stable field id within the model.
    pub id: u32,
    /// Closed source descriptor for this field.
    pub source: SourceSpec,
    /// True when the field declares `@optional`: a failed read stores the
    /// field's own non-Present status with a default value instead of failing
    /// the whole snapshot. Required fields stay `false`.
    pub optional: bool,
}

impl FieldSource {
    /// Const constructor used by generated static tables.
    pub const fn new(model: &'static str, field: &'static str, id: u32, source: SourceSpec) -> Self {
        Self { model, field, id, source, optional: false }
    }

    /// Const marker used by generated static tables for `@optional` fields.
    pub const fn optional(mut self) -> Self {
        self.optional = true;
        self
    }
}

/// Descriptor for one model's fields, emitted into generated source tables.
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub struct ModelSource {
    /// Rust model name (`<Model>Snapshot`).
    pub model: &'static str,
    /// Declared fields in stable field-id order.
    pub fields: &'static [FieldSource],
}

/// One typed semantic value carried by [`ValueSlot`].
#[derive(Debug, Clone, Copy, PartialEq)]
pub enum SlotValue {
    /// Signed 64-bit integer.
    I64(i64),
    /// Unsigned 64-bit integer (including handles before semantic wrapping).
    U64(u64),
    /// IEEE-754 binary64 value.
    F64(f64),
    /// Boolean value.
    Bool(bool),
}

/// Status plus optional typed semantic value returned by generic reads.
#[derive(Debug, Clone, Copy, PartialEq)]
pub struct ValueSlot {
    /// Outcome of the read/conversion. A value is present only when this is `Present`.
    pub status: ReadStatus,
    /// Typed value when `status == Present`; never inspected for failed slots.
    pub value: Option<SlotValue>,
}

impl ValueSlot {
    /// A present signed 64-bit slot.
    pub const fn i64(value: i64) -> Self {
        Self { status: ReadStatus::Present, value: Some(SlotValue::I64(value)) }
    }

    /// A present unsigned 64-bit slot.
    pub const fn u64(value: u64) -> Self {
        Self { status: ReadStatus::Present, value: Some(SlotValue::U64(value)) }
    }

    /// A present IEEE-754 binary64 slot.
    pub const fn f64(value: f64) -> Self {
        Self { status: ReadStatus::Present, value: Some(SlotValue::F64(value)) }
    }

    /// A present boolean slot.
    pub const fn bool(value: bool) -> Self {
        Self { status: ReadStatus::Present, value: Some(SlotValue::Bool(value)) }
    }

    /// A failed slot with no value and the given status.
    pub const fn status(status: ReadStatus) -> Self {
        Self { status, value: None }
    }

    /// Shorthand for an absent value (`ReadStatus::Missing`).
    pub const fn missing() -> Self {
        Self::status(ReadStatus::Missing)
    }

    /// Shorthand for an unsupported read (`ReadStatus::Unsupported`).
    pub const fn unsupported() -> Self {
        Self::status(ReadStatus::Unsupported)
    }

    /// Shorthand for an invalid handle/argument (`ReadStatus::InvalidArgument`).
    pub const fn invalid_argument() -> Self {
        Self::status(ReadStatus::InvalidArgument)
    }

    /// Shorthand for a gone subject (`ReadStatus::Gone`).
    pub const fn gone() -> Self {
        Self::status(ReadStatus::Gone)
    }

    /// Shorthand for an unavailable engine host (`ReadStatus::HostUnavailable`).
    pub const fn host_unavailable() -> Self {
        Self::status(ReadStatus::HostUnavailable)
    }

    /// Shorthand for a value outside the declared representation (`ReadStatus::Overflow`).
    pub const fn overflow() -> Self {
        Self::status(ReadStatus::Overflow)
    }

    fn present_value(self) -> Result<SlotValue, ReadStatus> {
        if self.status == ReadStatus::Present {
            self.value.ok_or(ReadStatus::Missing)
        } else {
            Err(self.status)
        }
    }

    /// Decodes a final unsigned 64-bit field value.
    pub fn to_u64(self) -> Result<u64, ReadStatus> {
        match self.present_value()? {
            SlotValue::U64(v) => Ok(v),
            SlotValue::I64(v) if v >= 0 => Ok(v as u64),
            _ => Err(ReadStatus::InvalidArgument),
        }
    }

    /// Decodes a final signed 64-bit field value.
    pub fn to_i64(self) -> Result<i64, ReadStatus> {
        match self.present_value()? {
            SlotValue::I64(v) => Ok(v),
            SlotValue::U64(v) if v <= i64::MAX as u64 => Ok(v as i64),
            _ => Err(ReadStatus::InvalidArgument),
        }
    }

    /// Decodes a final `u8` field value.
    pub fn to_u8(self) -> Result<u8, ReadStatus> {
        let value = self.to_u64()?;
        u8::try_from(value).map_err(|_| ReadStatus::Overflow)
    }

    /// Decodes a final `u16` field value.
    pub fn to_u16(self) -> Result<u16, ReadStatus> {
        let value = self.to_u64()?;
        u16::try_from(value).map_err(|_| ReadStatus::Overflow)
    }

    /// Decodes a final `u32` field value.
    pub fn to_u32(self) -> Result<u32, ReadStatus> {
        let value = self.to_u64()?;
        u32::try_from(value).map_err(|_| ReadStatus::Overflow)
    }

    /// Decodes a final `i8` field value.
    pub fn to_i8(self) -> Result<i8, ReadStatus> {
        let value = self.to_i64()?;
        i8::try_from(value).map_err(|_| ReadStatus::Overflow)
    }

    /// Decodes a final `i16` field value.
    pub fn to_i16(self) -> Result<i16, ReadStatus> {
        let value = self.to_i64()?;
        i16::try_from(value).map_err(|_| ReadStatus::Overflow)
    }

    /// Decodes a final `i32` field value.
    pub fn to_i32(self) -> Result<i32, ReadStatus> {
        let value = self.to_i64()?;
        i32::try_from(value).map_err(|_| ReadStatus::Overflow)
    }

    /// Decodes a final IEEE-754 binary64 field value.
    pub fn to_f64(self) -> Result<f64, ReadStatus> {
        match self.present_value()? {
            SlotValue::F64(v) => Ok(v),
            _ => Err(ReadStatus::InvalidArgument),
        }
    }

    /// Decodes a final boolean field value.
    pub fn to_bool(self) -> Result<bool, ReadStatus> {
        match self.present_value()? {
            SlotValue::Bool(v) => Ok(v),
            _ => Err(ReadStatus::InvalidArgument),
        }
    }
}

/// Generic engine read port: closed generic source families, not per-field methods.
pub trait EngineReadPort {
    /// Reads a generic Reader Host numeric property for the target.
    fn read_reader_property(&self, target: ReadTarget, property_id: i32) -> ValueSlot;
    /// Reads a resolved object-type field for the target type.
    fn read_type_field(&self, target: ReadTarget, field: TypeField) -> ValueSlot;
    /// Reads a resolved weapon field for the target type-name hash.
    fn read_weapon_field(&self, target: ReadTarget, field: WeaponField) -> ValueSlot;
    /// Reads a resolved warhead field for the target type-name hash.
    fn read_warhead_field(&self, target: ReadTarget, field: WarheadField) -> ValueSlot;
    /// Reads a live projectile field for the target subject handle.
    fn read_projectile_field(&self, target: ReadTarget, field: ProjectileField) -> ValueSlot;
    /// Reads a live anim field for the target subject handle.
    fn read_anim_field(&self, target: ReadTarget, field: AnimField) -> ValueSlot;
    /// Reads a resolved map-cell field for the target coordinate pair.
    fn read_map_cell_field(&self, target: ReadTarget, field: MapCellField) -> ValueSlot;
    /// Reads a resolved ART cameo-family presence flag for the target type.
    fn read_art_presence(&self, target: ReadTarget, field: ArtField) -> ValueSlot;
    /// Reads the authoritative credits balance for the target house.
    fn read_house_credits(&self, target: ReadTarget) -> ValueSlot;
    /// Reads a well-known adapter/engine constant.
    fn read_constant(&self, target: ReadTarget, name: ConstantName) -> ValueSlot;
    /// Reads one zero-based element of the adapter's bounded subject roster
    /// window. `index` is relative to the roster window start; the real port
    /// maps it onto the public engine roster semantics. Ports without a
    /// roster implementation honestly report `Unsupported`.
    fn read_roster_slot(&self, _target: ReadTarget, _index: u32) -> ValueSlot {
        ValueSlot::unsupported()
    }
    /// Reads a registered custom source family value for the target.
    fn read_custom(&self, target: ReadTarget, custom_id: u32, arg: &str) -> ValueSlot;
    /// Reads one generated full-surface accessor for the target.
    ///
    /// `accessor_id` is the stable FNV-1a32 id recorded in
    /// `specs/readmodel/full-surface.v1.json`. Ports that do not implement the
    /// generated full surface honestly report `Unsupported`.
    fn read_full_accessor(&self, _target: ReadTarget, _accessor_id: u32, _arg: &str) -> ValueSlot {
        ValueSlot::unsupported()
    }
}

/// Context handed to a registered adapter custom source function.
pub trait CustomSourceContext {
    /// Generic Reader property read (delegates to the bound engine port).
    fn read_reader_property(&self, target: ReadTarget, property_id: i32) -> ValueSlot;
    /// Generic resolved object-type field read.
    fn read_type_field(&self, target: ReadTarget, field: TypeField) -> ValueSlot;
    /// Generic resolved weapon field read.
    fn read_weapon_field(&self, target: ReadTarget, field: WeaponField) -> ValueSlot;
    /// Generic resolved warhead field read.
    fn read_warhead_field(&self, target: ReadTarget, field: WarheadField) -> ValueSlot;
    /// Generic live projectile field read.
    fn read_projectile_field(&self, target: ReadTarget, field: ProjectileField) -> ValueSlot;
    /// Generic live anim field read.
    fn read_anim_field(&self, target: ReadTarget, field: AnimField) -> ValueSlot;
    /// Generic resolved map-cell field read.
    fn read_map_cell_field(&self, target: ReadTarget, field: MapCellField) -> ValueSlot;
    /// Generic ART presence read.
    fn read_art_presence(&self, target: ReadTarget, field: ArtField) -> ValueSlot;
    /// Generic house credits read.
    fn read_house_credits(&self, target: ReadTarget) -> ValueSlot;
    /// Generic constant read.
    fn read_constant(&self, target: ReadTarget, name: ConstantName) -> ValueSlot;
    /// Generic bounded roster element read.
    fn read_roster_slot(&self, target: ReadTarget, index: u32) -> ValueSlot;
    /// Generic custom-source read (allows a custom handler to compose another).
    fn read_custom(&self, target: ReadTarget, custom_id: u32, arg: &str) -> ValueSlot;
}

/// Type of a registered custom source function.
pub type CustomSourceFn = fn(&dyn CustomSourceContext, ReadTarget, &str) -> ValueSlot;

/// The stable identity and coordinate context of one read target.
///
/// Only the fields used by the target model are meaningful; the rest stay zero.
#[derive(Debug, Clone, Copy, PartialEq, Eq, Default)]
pub struct ReadTarget {
    /// Object/Techno/projectile/anim/superweapon subject handle.
    pub subject: u64,
    /// Stable type name hash for type/metadata models.
    pub type_name_hash: u64,
    /// Stable house handle for house credits.
    pub house_id: u64,
    /// Map cell X coordinate.
    pub cell_x: u16,
    /// Map cell Y coordinate.
    pub cell_y: u16,
    /// Stable merged config section name hash.
    pub section_name_hash: u64,
}

impl ReadTarget {
    /// Builds a target for an object subject handle.
    pub const fn subject(subject: u64) -> Self {
        Self { subject, type_name_hash: 0, house_id: 0, cell_x: 0, cell_y: 0, section_name_hash: 0 }
    }

    /// Builds a target for a resolved type hash.
    pub const fn type_hash(type_name_hash: u64) -> Self {
        Self { subject: 0, type_name_hash, house_id: 0, cell_x: 0, cell_y: 0, section_name_hash: 0 }
    }

    /// Builds a target for a house handle.
    pub const fn house(house_id: u64) -> Self {
        Self { subject: 0, type_name_hash: 0, house_id, cell_x: 0, cell_y: 0, section_name_hash: 0 }
    }

    /// Builds a target for a map cell coordinate pair.
    pub const fn cell(cell_x: u16, cell_y: u16) -> Self {
        Self { subject: 0, type_name_hash: 0, house_id: 0, cell_x, cell_y, section_name_hash: 0 }
    }

    /// Builds a target for a merged config section hash.
    pub const fn section(section_name_hash: u64) -> Self {
        Self { subject: 0, type_name_hash: 0, house_id: 0, cell_x: 0, cell_y: 0, section_name_hash }
    }
}

/// One registered adapter-local custom source.
#[derive(Clone, Copy)]
struct CustomSource {
    id: u32,
    name: &'static str,
    handler: CustomSourceFn,
}

/// Lightweight generic source-routed adapter over one [`EngineReadPort`].
///
/// The adapter owns only the custom-source registry; all built-in source
/// families are routed directly to the port. No per-field provider code lives
/// here.
pub struct Adapter<'a> {
    port: &'a dyn EngineReadPort,
    customs: Vec<CustomSource>,
}

impl fmt::Debug for Adapter<'_> {
    fn fmt(&self, f: &mut fmt::Formatter<'_>) -> fmt::Result {
        f.debug_struct("Adapter").field("custom_source_count", &self.customs.len()).finish_non_exhaustive()
    }
}

impl<'a> Adapter<'a> {
    /// Creates an adapter over the given generic engine port, with an empty custom registry.
    pub fn new(port: &'a dyn EngineReadPort) -> Self {
        Self { port, customs: Vec::new() }
    }

    /// Registers one small custom source function once; returns true when it replaced an existing id.
    pub fn register_custom(&mut self, id: u32, name: &'static str, handler: CustomSourceFn) -> bool {
        if let Some(existing) = self.customs.iter_mut().find(|entry| entry.id == id) {
            existing.name = name;
            existing.handler = handler;
            return true;
        }
        self.customs.push(CustomSource { id, name, handler });
        false
    }

    /// Number of registered custom source functions.
    pub fn custom_source_count(&self) -> usize {
        self.customs.len()
    }

    /// Generic router: reads one field from the target using its source descriptor.
    ///
    /// `Target` values come from the target itself. `Deferred` returns
    /// `Unsupported` without calling the port. `Computed` status is synthesized
    /// by generated fillers; asking the router directly yields `Unsupported`.
    pub fn read_slot(&self, target: &ReadTarget, source: &SourceSpec) -> ValueSlot {
        let raw = match (source.kind, source.arg) {
            (SourceKind::Target, SourceArg::TargetField(field)) => read_target_field(target, field),
            (SourceKind::Reader, SourceArg::ReaderProperty(property_id)) => {
                self.port.read_reader_property(*target, property_id)
            }
            (SourceKind::TypeField, SourceArg::TypeField(field)) => self.port.read_type_field(*target, field),
            (SourceKind::WeaponField, SourceArg::WeaponField(field)) => {
                self.port.read_weapon_field(*target, field)
            }
            (SourceKind::WarheadField, SourceArg::WarheadField(field)) => {
                self.port.read_warhead_field(*target, field)
            }
            (SourceKind::ProjectileField, SourceArg::ProjectileField(field)) => {
                self.port.read_projectile_field(*target, field)
            }
            (SourceKind::AnimField, SourceArg::AnimField(field)) => {
                self.port.read_anim_field(*target, field)
            }
            (SourceKind::MapCellField, SourceArg::MapCellField(field)) => {
                self.port.read_map_cell_field(*target, field)
            }
            (SourceKind::ArtPresence, SourceArg::ArtField(field)) => self.port.read_art_presence(*target, field),
            (SourceKind::HouseCredits, SourceArg::None) => self.port.read_house_credits(*target),
            (SourceKind::Constant, SourceArg::ConstantName(name)) => self.port.read_constant(*target, name),
            (SourceKind::RosterSlot, _) => return ValueSlot::invalid_argument(),
            (SourceKind::Custom, SourceArg::CustomName { id, name }) => self.read_custom_source(*target, id, name),
            (SourceKind::Deferred, _) => return ValueSlot::unsupported(),
            (SourceKind::Computed, _) => return ValueSlot::unsupported(),
            _ => return ValueSlot::invalid_argument(),
        };
        apply_conversion(raw, source.conversion)
    }

    /// Reads one element of a bounded roster list source through the engine
    /// port and applies the declared element conversion. Scalar
    /// [`Adapter::read_slot`] intentionally rejects roster list descriptors;
    /// generated list fillers call this generic family once per fixed slot.
    pub fn read_roster_slot(&self, target: &ReadTarget, source: &SourceSpec, index: u32) -> ValueSlot {
        match (source.kind, source.arg) {
            (SourceKind::RosterSlot, SourceArg::RosterFamily(_)) => {
                let raw = self.port.read_roster_slot(*target, index);
                apply_conversion(raw, source.conversion)
            }
            _ => ValueSlot::invalid_argument(),
        }
    }

    /// Reads one generated full-surface accessor through the engine port and
    /// applies the declared conversion exactly like every other read family.
    ///
    /// `accessor_id` is carried on the wire as `aux_index`; a missing receiver
    /// or accessor returns the port's status (`Gone`/`Missing`/`Unsupported`)
    /// unchanged and is never converted into a successful zero.
    pub fn read_full_accessor(
        &self,
        target: &ReadTarget,
        accessor_id: u32,
        arg: &str,
        conversion: Conversion,
    ) -> ValueSlot {
        let raw = self.port.read_full_accessor(*target, accessor_id, arg);
        apply_conversion(raw, conversion)
    }

    fn read_custom_source(&self, target: ReadTarget, id: u32, arg: &str) -> ValueSlot {
        match self.customs.iter().find(|entry| entry.id == id) {
            Some(entry) => (entry.handler)(self, target, arg),
            None => ValueSlot::unsupported(),
        }
    }
}

impl CustomSourceContext for Adapter<'_> {
    fn read_reader_property(&self, target: ReadTarget, property_id: i32) -> ValueSlot {
        self.port.read_reader_property(target, property_id)
    }

    fn read_type_field(&self, target: ReadTarget, field: TypeField) -> ValueSlot {
        self.port.read_type_field(target, field)
    }

    fn read_weapon_field(&self, target: ReadTarget, field: WeaponField) -> ValueSlot {
        self.port.read_weapon_field(target, field)
    }

    fn read_warhead_field(&self, target: ReadTarget, field: WarheadField) -> ValueSlot {
        self.port.read_warhead_field(target, field)
    }

    fn read_projectile_field(&self, target: ReadTarget, field: ProjectileField) -> ValueSlot {
        self.port.read_projectile_field(target, field)
    }

    fn read_anim_field(&self, target: ReadTarget, field: AnimField) -> ValueSlot {
        self.port.read_anim_field(target, field)
    }

    fn read_map_cell_field(&self, target: ReadTarget, field: MapCellField) -> ValueSlot {
        self.port.read_map_cell_field(target, field)
    }

    fn read_art_presence(&self, target: ReadTarget, field: ArtField) -> ValueSlot {
        self.port.read_art_presence(target, field)
    }

    fn read_house_credits(&self, target: ReadTarget) -> ValueSlot {
        self.port.read_house_credits(target)
    }

    fn read_constant(&self, target: ReadTarget, name: ConstantName) -> ValueSlot {
        self.port.read_constant(target, name)
    }

    fn read_roster_slot(&self, target: ReadTarget, index: u32) -> ValueSlot {
        self.port.read_roster_slot(target, index)
    }

    fn read_custom(&self, target: ReadTarget, custom_id: u32, arg: &str) -> ValueSlot {
        self.read_custom_source(target, custom_id, arg)
    }
}

fn read_target_field(target: &ReadTarget, field: &str) -> ValueSlot {
    match field {
        "subject" => ValueSlot::u64(target.subject),
        "type_name_hash" => ValueSlot::u64(target.type_name_hash),
        "house_id" => ValueSlot::u64(target.house_id),
        "cell_x" => ValueSlot::u64(u64::from(target.cell_x)),
        "cell_y" => ValueSlot::u64(u64::from(target.cell_y)),
        "section_name_hash" => ValueSlot::u64(target.section_name_hash),
        _ => ValueSlot::invalid_argument(),
    }
}

fn integer_bits(slot: ValueSlot) -> Result<SlotValue, ReadStatus> {
    match slot.present_value()? {
        value @ (SlotValue::I64(_) | SlotValue::U64(_)) => Ok(value),
        _ => Err(ReadStatus::InvalidArgument),
    }
}

fn apply_conversion(slot: ValueSlot, conversion: Conversion) -> ValueSlot {
    if slot.status != ReadStatus::Present {
        return ValueSlot::status(slot.status);
    }
    let converted = match conversion {
        Conversion::Identity => return slot,
        Conversion::RawI64 => match integer_bits(slot) {
            Ok(SlotValue::I64(v)) => Ok(SlotValue::I64(v)),
            Ok(SlotValue::U64(v)) => i64::try_from(v).map(SlotValue::I64).map_err(|_| ReadStatus::Overflow),
            Ok(_) => Err(ReadStatus::InvalidArgument),
            Err(status) => Err(status),
        },
        Conversion::RawU64 => match integer_bits(slot) {
            Ok(SlotValue::U64(v)) => Ok(SlotValue::U64(v)),
            Ok(SlotValue::I64(v)) => Ok(SlotValue::U64(v as u64)),
            Ok(_) => Err(ReadStatus::InvalidArgument),
            Err(status) => Err(status),
        },
        Conversion::HandleU64 => match integer_bits(slot) {
            Ok(SlotValue::U64(v)) => Ok(SlotValue::U64(v)),
            Ok(SlotValue::I64(v)) if v >= 0 => Ok(SlotValue::U64(v as u64)),
            Ok(SlotValue::I64(_)) => Err(ReadStatus::InvalidArgument),
            Ok(_) => Err(ReadStatus::InvalidArgument),
            Err(status) => Err(status),
        },
        Conversion::F64Bits => match integer_bits(slot) {
            Ok(SlotValue::I64(v)) => Ok(SlotValue::F64(f64::from_bits(v as u64))),
            Ok(SlotValue::U64(v)) => Ok(SlotValue::F64(f64::from_bits(v))),
            Ok(_) => Err(ReadStatus::InvalidArgument),
            Err(status) => Err(status),
        },
        Conversion::BoolNonzero => match slot.value {
            Some(SlotValue::Bool(v)) => Ok(SlotValue::Bool(v)),
            Some(SlotValue::I64(v)) => Ok(SlotValue::Bool(v != 0)),
            Some(SlotValue::U64(v)) => Ok(SlotValue::Bool(v != 0)),
            _ => Err(ReadStatus::InvalidArgument),
        },
        Conversion::NarrowU8 => narrow_unsigned(slot, i64::from(u8::MAX)).map(SlotValue::U64),
        Conversion::NarrowU16 => narrow_unsigned(slot, i64::from(u16::MAX)).map(SlotValue::U64),
        Conversion::NarrowU32 => narrow_unsigned(slot, i64::from(u32::MAX)).map(SlotValue::U64),
        Conversion::NarrowI32 => narrow_signed_i32(slot).map(|v| SlotValue::I64(i64::from(v))),
    };
    match converted {
        Ok(value) => ValueSlot { status: ReadStatus::Present, value: Some(value) },
        Err(status) => ValueSlot::status(status),
    }
}

fn narrow_unsigned(slot: ValueSlot, max: i64) -> Result<u64, ReadStatus> {
    match integer_bits(slot)? {
        SlotValue::I64(v) if (0..=max).contains(&v) => Ok(v as u64),
        SlotValue::U64(v) if v <= max as u64 => Ok(v),
        SlotValue::I64(_) | SlotValue::U64(_) => Err(ReadStatus::Overflow),
        _ => Err(ReadStatus::InvalidArgument),
    }
}

fn narrow_signed_i32(slot: ValueSlot) -> Result<i32, ReadStatus> {
    match integer_bits(slot)? {
        SlotValue::I64(v) => i32::try_from(v).map_err(|_| ReadStatus::Overflow),
        SlotValue::U64(v) => i32::try_from(v).map_err(|_| ReadStatus::Overflow),
        _ => Err(ReadStatus::InvalidArgument),
    }
}

#[cfg(test)]
mod tests {
    use super::*;
    use crate::generated::snapshots::{
        collect_anim, collect_art, collect_config_section, collect_house, collect_map_cell,
        collect_object_type, collect_passenger_roster, collect_projectile, collect_super_weapon,
        collect_techno, collect_techno_batch, collect_transport, collect_warhead, collect_weapon,
        fill_techno,
    };
    use crate::generated::source_table::{MODEL_SOURCES, PASSENGER_ROSTER_FIELD_SOURCES};
    use crate::ObjectId;
    use std::cell::RefCell;
    use std::collections::HashMap;

    #[derive(Debug, Clone, PartialEq, Eq)]
    enum PortCall {
        Reader { subject: u64, type_hash: u64, property: i32 },
        TypeField { type_hash: u64, field: TypeField },
        WeaponField { type_hash: u64, field: WeaponField },
        WarheadField { type_hash: u64, field: WarheadField },
        ProjectileField { subject: u64, field: ProjectileField },
        AnimField { subject: u64, field: AnimField },
        MapCellField { cell_x: u16, cell_y: u16, field: MapCellField },
        Art { type_hash: u64, field: ArtField },
        Credits { house_id: u64 },
        Constant { subject: u64, name: ConstantName },
        RosterSlot { subject: u64, index: u32 },
        Custom { subject: u64, id: u32 },
    }

    struct MockPort {
        calls: RefCell<Vec<PortCall>>,
        reader: HashMap<i32, ValueSlot>,
        type_fields: HashMap<TypeField, ValueSlot>,
        weapon_fields: HashMap<WeaponField, ValueSlot>,
        warhead_fields: HashMap<WarheadField, ValueSlot>,
        projectile_fields: HashMap<ProjectileField, ValueSlot>,
        anim_fields: HashMap<AnimField, ValueSlot>,
        map_cell_fields: HashMap<MapCellField, ValueSlot>,
        art: HashMap<ArtField, ValueSlot>,
        credits: ValueSlot,
        constants: HashMap<ConstantName, ValueSlot>,
        roster: HashMap<u32, ValueSlot>,
        custom: HashMap<u32, ValueSlot>,
        fallback: Option<ReadStatus>,
    }

    impl MockPort {
        fn new() -> Self {
            Self {
                calls: RefCell::new(Vec::new()),
                reader: HashMap::new(),
                type_fields: HashMap::new(),
                weapon_fields: HashMap::new(),
                warhead_fields: HashMap::new(),
                projectile_fields: HashMap::new(),
                anim_fields: HashMap::new(),
                map_cell_fields: HashMap::new(),
                art: HashMap::new(),
                credits: ValueSlot::missing(),
                constants: HashMap::new(),
                roster: HashMap::new(),
                custom: HashMap::new(),
                fallback: None,
            }
        }

        fn with_fallback(status: ReadStatus) -> Self {
            let mut port = Self::new();
            port.fallback = Some(status);
            port.credits = ValueSlot::status(status);
            port
        }

        fn reader(mut self, property_id: i32, slot: ValueSlot) -> Self {
            self.reader.insert(property_id, slot);
            self
        }

        fn type_field(mut self, field: TypeField, slot: ValueSlot) -> Self {
            self.type_fields.insert(field, slot);
            self
        }

        fn weapon_field(mut self, field: WeaponField, slot: ValueSlot) -> Self {
            self.weapon_fields.insert(field, slot);
            self
        }

        fn warhead_field(mut self, field: WarheadField, slot: ValueSlot) -> Self {
            self.warhead_fields.insert(field, slot);
            self
        }

        fn projectile_field(mut self, field: ProjectileField, slot: ValueSlot) -> Self {
            self.projectile_fields.insert(field, slot);
            self
        }

        fn anim_field(mut self, field: AnimField, slot: ValueSlot) -> Self {
            self.anim_fields.insert(field, slot);
            self
        }

        fn map_cell_field(mut self, field: MapCellField, slot: ValueSlot) -> Self {
            self.map_cell_fields.insert(field, slot);
            self
        }

        fn art(mut self, field: ArtField, slot: ValueSlot) -> Self {
            self.art.insert(field, slot);
            self
        }

        fn constant(mut self, name: ConstantName, slot: ValueSlot) -> Self {
            self.constants.insert(name, slot);
            self
        }

        fn roster_slot(mut self, index: u32, slot: ValueSlot) -> Self {
            self.roster.insert(index, slot);
            self
        }

        fn take_calls(&self) -> Vec<PortCall> {
            self.calls.borrow().clone()
        }

        fn clear_calls(&self) {
            self.calls.borrow_mut().clear();
        }

        fn value_or_fallback(&self, map: &HashMap<i32, ValueSlot>, key: i32) -> ValueSlot {
            map.get(&key)
                .copied()
                .or_else(|| self.fallback.map(ValueSlot::status))
                .unwrap_or_else(ValueSlot::missing)
        }
    }

    impl EngineReadPort for MockPort {
        fn read_reader_property(&self, target: ReadTarget, property_id: i32) -> ValueSlot {
            self.calls.borrow_mut().push(PortCall::Reader {
                subject: target.subject,
                type_hash: target.type_name_hash,
                property: property_id,
            });
            self.value_or_fallback(&self.reader, property_id)
        }

        fn read_type_field(&self, target: ReadTarget, field: TypeField) -> ValueSlot {
            self.calls
                .borrow_mut()
                .push(PortCall::TypeField { type_hash: target.type_name_hash, field });
            self.type_fields
                .get(&field)
                .copied()
                .or_else(|| self.fallback.map(ValueSlot::status))
                .unwrap_or_else(ValueSlot::missing)
        }

        fn read_weapon_field(&self, target: ReadTarget, field: WeaponField) -> ValueSlot {
            self.calls
                .borrow_mut()
                .push(PortCall::WeaponField { type_hash: target.type_name_hash, field });
            self.weapon_fields
                .get(&field)
                .copied()
                .or_else(|| self.fallback.map(ValueSlot::status))
                .unwrap_or_else(ValueSlot::missing)
        }

        fn read_warhead_field(&self, target: ReadTarget, field: WarheadField) -> ValueSlot {
            self.calls
                .borrow_mut()
                .push(PortCall::WarheadField { type_hash: target.type_name_hash, field });
            self.warhead_fields
                .get(&field)
                .copied()
                .or_else(|| self.fallback.map(ValueSlot::status))
                .unwrap_or_else(ValueSlot::missing)
        }

        fn read_projectile_field(&self, target: ReadTarget, field: ProjectileField) -> ValueSlot {
            self.calls
                .borrow_mut()
                .push(PortCall::ProjectileField { subject: target.subject, field });
            self.projectile_fields
                .get(&field)
                .copied()
                .or_else(|| self.fallback.map(ValueSlot::status))
                .unwrap_or_else(ValueSlot::missing)
        }

        fn read_anim_field(&self, target: ReadTarget, field: AnimField) -> ValueSlot {
            self.calls
                .borrow_mut()
                .push(PortCall::AnimField { subject: target.subject, field });
            self.anim_fields
                .get(&field)
                .copied()
                .or_else(|| self.fallback.map(ValueSlot::status))
                .unwrap_or_else(ValueSlot::missing)
        }

        fn read_map_cell_field(&self, target: ReadTarget, field: MapCellField) -> ValueSlot {
            self.calls.borrow_mut().push(PortCall::MapCellField {
                cell_x: target.cell_x,
                cell_y: target.cell_y,
                field,
            });
            self.map_cell_fields
                .get(&field)
                .copied()
                .or_else(|| self.fallback.map(ValueSlot::status))
                .unwrap_or_else(ValueSlot::missing)
        }

        fn read_art_presence(&self, target: ReadTarget, field: ArtField) -> ValueSlot {
            self.calls
                .borrow_mut()
                .push(PortCall::Art { type_hash: target.type_name_hash, field });
            self.art
                .get(&field)
                .copied()
                .or_else(|| self.fallback.map(ValueSlot::status))
                .unwrap_or_else(ValueSlot::missing)
        }

        fn read_house_credits(&self, target: ReadTarget) -> ValueSlot {
            self.calls.borrow_mut().push(PortCall::Credits { house_id: target.house_id });
            self.credits
        }

        fn read_constant(&self, target: ReadTarget, name: ConstantName) -> ValueSlot {
            self.calls.borrow_mut().push(PortCall::Constant { subject: target.subject, name });
            self.constants
                .get(&name)
                .copied()
                .or_else(|| self.fallback.map(ValueSlot::status))
                .unwrap_or_else(ValueSlot::missing)
        }

        fn read_roster_slot(&self, target: ReadTarget, index: u32) -> ValueSlot {
            self.calls.borrow_mut().push(PortCall::RosterSlot { subject: target.subject, index });
            self.roster
                .get(&index)
                .copied()
                .or_else(|| self.fallback.map(ValueSlot::status))
                .unwrap_or_else(|| ValueSlot::gone())
        }

        fn read_custom(&self, target: ReadTarget, custom_id: u32, _arg: &str) -> ValueSlot {
            self.calls.borrow_mut().push(PortCall::Custom { subject: target.subject, id: custom_id });
            self.custom
                .get(&custom_id)
                .copied()
                .or_else(|| self.fallback.map(ValueSlot::status))
                .unwrap_or_else(ValueSlot::missing)
        }
    }

    fn present_techno_port() -> MockPort {
        let mut port = MockPort::new();
        let type_hash = 0x0123_4567_89ab_cdef_u64;
        let disguise_type_ref = 0x0001_0000_0000_0042_i64;
        let disguise_owner_ref = (1_i64 << 47) | 7;
        let type_ref = 0x0001_0000_0000_0011_i64;
        let cell_ref = (2_i64 << 48) | (12 << 16) | 34;
        for (property, value) in [
            (26, ValueSlot::i64(type_hash as i64)),
            (1, ValueSlot::i64(77)),
            (2, ValueSlot::i64(6)),
            (3, ValueSlot::i64(350)),
            (4, ValueSlot::i64(1000)),
            (5, ValueSlot::i64(35)),
            (15, ValueSlot::i64(200)),
            (17, ValueSlot::i64(12)),
            (18, ValueSlot::i64(4242)),
            (19, ValueSlot::i64(5)),
            (20, ValueSlot::i64(3)),
            (251, ValueSlot::i64(-1)),
            (252, ValueSlot::i64(f64::to_bits(2.5) as i64)),
            (29, ValueSlot::i64(11)),
            (27, ValueSlot::i64(128)),
            (28, ValueSlot::i64(255)),
            (253, ValueSlot::i64(1)),
            (254, ValueSlot::i64(0)),
            (25, ValueSlot::i64(1)),
            (36, ValueSlot::i64(1)),
            (37, ValueSlot::i64(0)),
            (23, ValueSlot::i64(disguise_type_ref)),
            (24, ValueSlot::i64(disguise_owner_ref)),
            (9, ValueSlot::i64(cell_ref)),
            (6, ValueSlot::i64(12 * 256 + 128)),
            (7, ValueSlot::i64(34 * 256 + 64)),
            (8, ValueSlot::i64(-256)),
            (13, ValueSlot::i64(0x200)),
            (12, ValueSlot::i64(-1)),
            (14, ValueSlot::i64(100)),
            (16, ValueSlot::i64(20)),
            (0, ValueSlot::i64(type_ref)),
        ] {
            port = port.reader(property, value);
        }
        port
    }

    #[test]
    fn techno_maps_every_reader_property_with_declared_conversions() {
        let port = present_techno_port();
        let adapter = Adapter::new(&port);
        let snapshot = collect_techno(&adapter, ObjectId(0x100));
        assert_eq!(snapshot.status, ReadStatus::Present);
        assert_eq!(snapshot.subject, ObjectId(0x100));
        assert_eq!(snapshot.type_name_hash, 0x0123_4567_89ab_cdef);
        assert_eq!(snapshot.owner, crate::HouseId(77));
        assert_eq!(snapshot.category, 6);
        assert_eq!(snapshot.health, 350);
        assert_eq!(snapshot.strength, 1000);
        assert_eq!(snapshot.health_percent, 35);
        assert_eq!(snapshot.experience_percent, 200);
        assert_eq!(snapshot.storage, 12);
        assert_eq!(snapshot.transport_subject, ObjectId(4242));
        assert_eq!(snapshot.passenger_count, 5);
        assert_eq!(snapshot.transport_space_left, 3);
        assert_eq!(snapshot.passenger_capacity, -1);
        assert_eq!(snapshot.size_limit, 2.5);
        assert_eq!(snapshot.armor_type, 11);
        assert_eq!(snapshot.facing, 128);
        assert_eq!(snapshot.turret_facing, 255);
        assert!(snapshot.insignificant);
        assert!(!snapshot.dont_score);
        assert!(snapshot.cloaked);
        assert!(snapshot.door_open);
        assert!(!snapshot.animating);
        assert_eq!(snapshot.turret_facing_status, ReadStatus::Present);
        assert_eq!(snapshot.door_open_status, ReadStatus::Present);
        assert_eq!(snapshot.animating_status, ReadStatus::Present);
        assert_eq!(snapshot.disguise_type_reference, 0x0001_0000_0000_0042_u64);
        assert_eq!(snapshot.disguise_type_reference_status, ReadStatus::Present);
        assert_eq!(snapshot.disguise_owner, crate::HouseId((1_u64 << 47) | 7));
        assert_eq!(snapshot.cell_reference, (2_i64 << 48) | (12 << 16) | 34);
        assert_eq!(snapshot.x, 12 * 256 + 128);
        assert_eq!(snapshot.y, 34 * 256 + 64);
        assert_eq!(snapshot.z, -256, "signed exact Z preserved");
        assert_eq!(snapshot.target_reference, 0x200);
        assert_eq!(
            snapshot.mission,
            crate::MissionType::Sleep,
            "unknown raw no-mission selector -1 is never cast; the optional field keeps its default"
        );
        assert_eq!(snapshot.mission_status, ReadStatus::InvalidArgument);
        assert_eq!(snapshot.rank, crate::VeterancyRank::Veteran);
        assert_eq!(snapshot.rank_status, ReadStatus::Present);
        assert_eq!(snapshot.ammo, 20);
        assert_eq!(snapshot.type_reference, 0x0001_0000_0000_0011_i64);
        let calls = port.take_calls();
        assert_eq!(calls.len(), 32);
        assert!(calls.iter().all(|call| matches!(call, PortCall::Reader { subject: 0x100, property, .. } if matches!(*property, 0 | 1 | 2 | 3 | 4 | 5 | 6 | 7 | 8 | 9 | 12 | 13 | 14 | 15 | 16 | 17 | 18 | 19 | 20 | 23 | 24 | 25 | 26 | 27 | 28 | 29 | 36 | 37 | 251 | 252 | 253 | 254))));
    }

    #[test]
    fn techno_mission_and_rank_decode_semantic_enums_and_reject_unknown_raw_values() {
        for (raw, expected, expected_status) in [
            (0_i64, crate::MissionType::Sleep, ReadStatus::Present),
            (11, crate::MissionType::AreaGuard, ReadStatus::Present),
            (31, crate::MissionType::SpyplaneOverfly, ReadStatus::Present),
            (255, crate::MissionType::None, ReadStatus::Present),
            (-1, crate::MissionType::Sleep, ReadStatus::InvalidArgument),
            (32, crate::MissionType::Sleep, ReadStatus::InvalidArgument),
            (100, crate::MissionType::Sleep, ReadStatus::InvalidArgument),
            (254, crate::MissionType::Sleep, ReadStatus::InvalidArgument),
        ] {
            let port = present_techno_port().reader(12, ValueSlot::i64(raw));
            let snapshot = collect_techno(&Adapter::new(&port), ObjectId(0x100));
            assert_eq!(snapshot.mission, expected, "raw mission {raw}");
            assert_eq!(snapshot.mission_status, expected_status, "raw mission {raw}");
            assert_eq!(snapshot.status, ReadStatus::Present, "mission is optional; required fields stay Present");
        }
        for (raw, expected, expected_status) in [
            (0_i64, crate::VeterancyRank::Rookie, ReadStatus::Present),
            (100, crate::VeterancyRank::Veteran, ReadStatus::Present),
            (200, crate::VeterancyRank::Elite, ReadStatus::Present),
            (-100, crate::VeterancyRank::Rookie, ReadStatus::InvalidArgument),
            (50, crate::VeterancyRank::Rookie, ReadStatus::InvalidArgument),
            (150, crate::VeterancyRank::Rookie, ReadStatus::InvalidArgument),
            (300, crate::VeterancyRank::Rookie, ReadStatus::InvalidArgument),
        ] {
            let port = present_techno_port().reader(14, ValueSlot::i64(raw));
            let snapshot = collect_techno(&Adapter::new(&port), ObjectId(0x100));
            assert_eq!(snapshot.rank, expected, "raw rank {raw}");
            assert_eq!(snapshot.rank_status, expected_status, "raw rank {raw}");
            assert_eq!(snapshot.status, ReadStatus::Present, "rank is optional; required fields stay Present");
        }
    }

    #[test]
    fn techno_batch_reads_two_records_with_bounded_port_calls() {
        let port = present_techno_port();
        let adapter = Adapter::new(&port);
        let snapshots = collect_techno_batch(&adapter, &[ObjectId(10), ObjectId(20)]);
        assert_eq!(snapshots.len(), 2);
        assert!(snapshots.iter().all(|snapshot| snapshot.status == ReadStatus::Present));
        assert_eq!(snapshots[0].subject, ObjectId(10));
        assert_eq!(snapshots[1].subject, ObjectId(20));
        let calls = port.take_calls();
        let first = calls.iter().filter(|call| matches!(call, PortCall::Reader { subject: 10, .. })).count();
        let second = calls.iter().filter(|call| matches!(call, PortCall::Reader { subject: 20, .. })).count();
        assert_eq!((first, second), (32, 32));
        assert_eq!(calls.len(), 64, "one batch call must stay bounded to 32 generic reads per Techno target");
        // Direct fill_* is the same generic router path for an explicit target.
        let direct = fill_techno(&adapter, ReadTarget::subject(30));
        assert_eq!(direct.subject, ObjectId(30));
        assert_eq!(direct.status, ReadStatus::Present);
    }

    #[test]
    fn object_type_fields_map_through_generic_type_port() {
        let port = MockPort::new()
            .type_field(TypeField::Passengers, ValueSlot::i64(-2))
            .type_field(TypeField::SizeLimit, ValueSlot::i64(f64::to_bits(4.25) as i64))
            .type_field(TypeField::Cost, ValueSlot::i64(900))
            .type_field(TypeField::Strength, ValueSlot::i64(500))
            .type_field(TypeField::Speed, ValueSlot::i64(7))
            .type_field(TypeField::Sight, ValueSlot::i64(8))
            .type_field(TypeField::TechLevel, ValueSlot::i64(10))
            .type_field(TypeField::Points, ValueSlot::i64(25))
            .type_field(TypeField::Insignificant, ValueSlot::i64(1))
            .type_field(TypeField::DontScore, ValueSlot::i64(0));
        let adapter = Adapter::new(&port);
        let snapshot = collect_object_type(&adapter, 0xabcd);
        assert_eq!(snapshot.status, ReadStatus::Present);
        assert_eq!(snapshot.type_name_hash, 0xabcd);
        assert_eq!(snapshot.passenger_capacity, -2);
        assert_eq!(snapshot.size_limit, 4.25);
        assert_eq!(
            (snapshot.cost, snapshot.strength, snapshot.speed, snapshot.sight, snapshot.tech_level, snapshot.points),
            (900, 500, 7, 8, 10, 25)
        );
        assert!(snapshot.insignificant);
        assert!(!snapshot.dont_score);
        let calls = port.take_calls();
        assert_eq!(calls.len(), 10);
        assert!(calls.iter().all(|call| matches!(call, PortCall::TypeField { type_hash: 0xabcd, .. })));
    }

    #[test]
    fn art_house_transport_and_map_sources_map_through_generic_port() {
        let mut port = MockPort::new();
        for (field, value) in [
            (ArtField::Cameo, 1),
            (ArtField::AltCameo, 0),
            (ArtField::CameoPcx, 1),
            (ArtField::AltCameoPcx, 1),
            (ArtField::CameoPicture, 0),
            (ArtField::AltCameoPicture, 1),
        ] {
            port = port.art(field, ValueSlot::i64(value));
        }
        port = port
            .reader(19, ValueSlot::i64(4))
            .reader(251, ValueSlot::i64(6))
            .reader(20, ValueSlot::i64(2))
            .constant(ConstantName::RosterSlotFirst, ValueSlot::i64(300))
            .constant(ConstantName::RosterSlotCount, ValueSlot::i64(128));
        port.credits = ValueSlot::i64(-250);
        let adapter = Adapter::new(&port);

        let art = collect_art(&adapter, 0xabce);
        assert_eq!(art.status, ReadStatus::Present);
        assert!((art.has_cameo, art.has_alt_cameo, art.has_cameo_pcx, art.has_alt_cameo_pcx, art.has_cameo_picture, art.has_alt_cameo_picture) == (true, false, true, true, false, true));
        assert_eq!(port.take_calls().len(), 6);
        port.clear_calls();

        let house = collect_house(&adapter, crate::HouseId(9));
        assert_eq!(house.status, ReadStatus::Present);
        assert_eq!(house.house_id, crate::HouseId(9));
        assert_eq!(house.credits, -250);
        assert_eq!(port.take_calls().last(), Some(&PortCall::Credits { house_id: 9 }));
        port.clear_calls();

        let transport = collect_transport(&adapter, ObjectId(55));
        assert_eq!(transport.status, ReadStatus::Present);
        assert_eq!(transport.subject, ObjectId(55));
        assert_eq!((transport.passenger_count, transport.capacity, transport.space_left), (4, 6, 2));
        assert_eq!((transport.roster_slot_first, transport.roster_slot_count), (300, 128));
        assert_eq!(port.take_calls().len(), 5);
        port.clear_calls();

        // MapCell coordinates remain target identity; resolved cell fields
        // route through the generic map_cell_field family.
        let map_port = present_map_cell_port();
        let map_adapter = Adapter::new(&map_port);
        let cell = collect_map_cell(&map_adapter, 12, 34);
        assert_eq!(cell.status, ReadStatus::Present);
        assert_eq!((cell.cell_x, cell.cell_y), (12, 34));
        assert_eq!(map_port.take_calls().len(), 21);
        assert!(map_port
            .take_calls()
            .iter()
            .all(|call| matches!(call, PortCall::MapCellField { cell_x: 12, cell_y: 34, .. })));
    }

    #[test]
    fn deferred_fields_yield_unsupported_not_silent_zero() {
        let port = MockPort::new();
        let adapter = Adapter::new(&port);
        assert_eq!(collect_super_weapon(&adapter, ObjectId(7)).status, ReadStatus::Unsupported);
        assert_eq!(collect_config_section(&adapter, 0x88).status, ReadStatus::Unsupported);
        assert!(port.take_calls().is_empty(), "deferred fields never reach the engine port");
    }

    #[test]
    fn bounded_roster_list_reads_only_occupied_prefix_and_records_per_slot_statuses() {
        let port = MockPort::new()
            .reader(19, ValueSlot::i64(4))
            .constant(ConstantName::RosterSlotFirst, ValueSlot::i64(300))
            .constant(ConstantName::RosterSlotCount, ValueSlot::i64(128))
            .roster_slot(0, ValueSlot::u64(501))
            .roster_slot(1, ValueSlot::u64(0))
            .roster_slot(2, ValueSlot::i64(701))
            .roster_slot(3, ValueSlot::u64(702));
        let adapter = Adapter::new(&port);
        let roster = collect_passenger_roster(&adapter, ObjectId(9001));
        assert_eq!(roster.status, ReadStatus::Present);
        assert_eq!(roster.subject, ObjectId(9001));
        assert_eq!((roster.slot_first, roster.slot_count, roster.passenger_count), (300, 128, 4));
        assert_eq!(roster.passenger_subjects.len(), 128, "one bounded list, not 128 scalar fields");
        assert_eq!(roster.passenger_subject_statuses.len(), 128);
        assert_eq!(
            &roster.passenger_subjects[..5],
            &[ObjectId(501), ObjectId(0), ObjectId(701), ObjectId(702), ObjectId(0)]
        );
        assert_eq!(
            &roster.passenger_subject_statuses[..5],
            &[ReadStatus::Present, ReadStatus::Present, ReadStatus::Present, ReadStatus::Present, ReadStatus::Missing]
        );
        assert!(roster.passenger_subject_statuses[5..].iter().all(|status| *status == ReadStatus::Missing));
        let calls = port.take_calls();
        assert_eq!(calls.len(), 7, "subject target is synthesized; 2 constants + count + 4 occupied slots");
        let roster_calls: Vec<u32> = calls
            .iter()
            .filter_map(|call| match call {
                PortCall::RosterSlot { subject: 9001, index } => Some(*index),
                _ => None,
            })
            .collect();
        assert_eq!(roster_calls, vec![0, 1, 2, 3], "slots at/after passenger_count are never read from the host");
    }

    #[test]
    fn bounded_roster_slot_failures_are_explicit_and_fallback_keeps_fixed_shape() {
        let port = MockPort::new()
            .reader(19, ValueSlot::i64(2))
            .constant(ConstantName::RosterSlotFirst, ValueSlot::i64(300))
            .constant(ConstantName::RosterSlotCount, ValueSlot::i64(128))
            .roster_slot(0, ValueSlot::u64(501))
            .roster_slot(1, ValueSlot::status(ReadStatus::AccessRefused));
        let adapter = Adapter::new(&port);
        let roster = collect_passenger_roster(&adapter, ObjectId(7));
        assert_eq!(roster.status, ReadStatus::Present, "scalar metadata succeeded; the slot failure is explicit per slot");
        assert_eq!(roster.passenger_subjects[0], ObjectId(501));
        assert_eq!(roster.passenger_subject_statuses[0], ReadStatus::Present);
        assert_eq!(roster.passenger_subjects[1], ObjectId(0));
        assert_eq!(roster.passenger_subject_statuses[1], ReadStatus::AccessRefused);
        assert_eq!(roster.passenger_subject_statuses[2], ReadStatus::Missing);
        port.clear_calls();

        // Negative signed subjects are rejected by handle_u64 conversion and
        // never become a Present handle.
        let negative = MockPort::new()
            .reader(19, ValueSlot::i64(1))
            .constant(ConstantName::RosterSlotFirst, ValueSlot::i64(300))
            .constant(ConstantName::RosterSlotCount, ValueSlot::i64(128))
            .roster_slot(0, ValueSlot::i64(-5));
        let negative_adapter = Adapter::new(&negative);
        let rejected = collect_passenger_roster(&negative_adapter, ObjectId(8));
        assert_eq!(rejected.status, ReadStatus::Present);
        assert_eq!(rejected.passenger_subjects[0], ObjectId(0));
        assert_eq!(rejected.passenger_subject_statuses[0], ReadStatus::InvalidArgument);

        // A failed required scalar read keeps the fixed array shape and marks
        // every per-slot status with the aggregate failure.
        let failed = MockPort::with_fallback(ReadStatus::HostUnavailable);
        let failed_adapter = Adapter::new(&failed);
        let fallback = collect_passenger_roster(&failed_adapter, ObjectId(9));
        assert_eq!(fallback.status, ReadStatus::HostUnavailable);
        assert_eq!(fallback.subject, ObjectId(9));
        assert_eq!(fallback.passenger_subjects.len(), 128);
        assert_eq!(fallback.passenger_subject_statuses, [ReadStatus::HostUnavailable; 128]);
    }

    #[test]
    fn roster_slot_source_is_only_routed_through_the_list_family() {
        let port = MockPort::new().roster_slot(0, ValueSlot::u64(501));
        let adapter = Adapter::new(&port);
        let source = &PASSENGER_ROSTER_FIELD_SOURCES[4].source;
        assert_eq!(source.kind, SourceKind::RosterSlot);
        assert_eq!(source.arg, SourceArg::RosterFamily("passenger"));
        assert_eq!(adapter.read_slot(&ReadTarget::subject(1), source), ValueSlot::invalid_argument());
        assert!(port.take_calls().is_empty(), "scalar read_slot never maps a bounded list field");
        assert_eq!(
            adapter.read_roster_slot(&ReadTarget::subject(1), source, 0),
            ValueSlot::u64(501)
        );
        assert_eq!(port.take_calls(), vec![PortCall::RosterSlot { subject: 1, index: 0 }]);
        let scalar = &crate::generated::source_table::TRANSPORT_FIELD_SOURCES[0].source;
        assert_eq!(adapter.read_roster_slot(&ReadTarget::subject(1), scalar, 0), ValueSlot::invalid_argument());
        assert_eq!(port.take_calls().len(), 1, "non-roster descriptors are rejected without a port call");
    }

    fn present_weapon_port() -> MockPort {
        let mut port = MockPort::new();
        for (field, value) in [
            (WeaponField::Damage, ValueSlot::i64(65)),
            (WeaponField::RangeLeptons, ValueSlot::i64(1472)),
            (WeaponField::Rof, ValueSlot::i64(50)),
            (WeaponField::Burst, ValueSlot::i64(2)),
            (WeaponField::Speed, ValueSlot::i64(102)),
            (WeaponField::MinimumRangeLeptons, ValueSlot::i64(384)),
            (WeaponField::AmbientDamage, ValueSlot::i64(-7)),
            (WeaponField::RadLevel, ValueSlot::i64(100)),
            (WeaponField::WarheadNameHash, ValueSlot::u64(0x1111_2222_3333_4444)),
            (WeaponField::ProjectileNameHash, ValueSlot::u64(0x5555_6666_7777_8888)),
            (WeaponField::NoMoneyNoTalk, ValueSlot::i64(-500)),
            (WeaponField::DontNeedMoney, ValueSlot::i64(1)),
        ] {
            port = port.weapon_field(field, value);
        }
        port
    }

    fn present_warhead_port() -> MockPort {
        let mut port = MockPort::new();
        let f64_bits = |value: f64| ValueSlot::i64(value.to_bits() as i64);
        for (field, value) in [
            (WarheadField::CellSpreadF64, f64_bits(2.5)),
            (WarheadField::CellInsetF32, f64_bits(0.5)),
            (WarheadField::PercentAtMaxF64, f64_bits(0.25)),
            (WarheadField::InfDeath, ValueSlot::i64(4)),
            (WarheadField::Wall, ValueSlot::i64(1)),
            (WarheadField::Wood, ValueSlot::i64(0)),
            (WarheadField::Fire, ValueSlot::i64(1)),
            (WarheadField::Rocker, ValueSlot::i64(1)),
            (WarheadField::DirectRocker, ValueSlot::i64(0)),
            (WarheadField::Conventional, ValueSlot::i64(1)),
            (WarheadField::PenetratesBunker, ValueSlot::i64(1)),
            (WarheadField::ProneDamageF64, f64_bits(0.5)),
        ] {
            port = port.warhead_field(field, value);
        }
        port
    }

    #[test]
    fn weapon_fields_map_through_generic_port_with_declared_conversions() {
        let port = present_weapon_port();
        let adapter = Adapter::new(&port);
        let snapshot = collect_weapon(&adapter, 0x77);
        assert_eq!(snapshot.status, ReadStatus::Present);
        assert_eq!(snapshot.type_name_hash, 0x77);
        assert_eq!(snapshot.damage, 65);
        assert_eq!(snapshot.range, 1472);
        assert_eq!(snapshot.rof, 50);
        assert_eq!(snapshot.burst, 2);
        assert_eq!(snapshot.speed, 102);
        assert_eq!(snapshot.minimum_range, 384);
        assert_eq!(snapshot.ambient_damage, -7);
        assert_eq!(snapshot.rad_level, 100);
        assert_eq!(snapshot.warhead_name_hash, 0x1111_2222_3333_4444);
        assert_eq!(snapshot.projectile_name_hash, 0x5555_6666_7777_8888);
        assert_eq!(snapshot.no_money_no_talk, -500);
        assert!(snapshot.dont_need_money);
        let calls = port.take_calls();
        assert_eq!(calls.len(), 12, "one generic weapon_field call per data field");
        assert!(calls.iter().all(|call| matches!(
            call,
            PortCall::WeaponField { type_hash: 0x77, .. }
        )));

        // An absent type hash/field is Missing, never a successful zero snapshot.
        let missing = MockPort::new()
            .weapon_field(WeaponField::Damage, ValueSlot::i64(5))
            .weapon_field(WeaponField::Rof, ValueSlot::i64(20));
        let missing_adapter = Adapter::new(&missing);
        let failed = collect_weapon(&missing_adapter, 0x78);
        assert_eq!(failed.status, ReadStatus::Missing);
        assert_eq!(failed.type_name_hash, 0x78);
        assert_eq!((failed.damage, failed.range, failed.rof), (0, 0, 0));
        assert_eq!(missing.take_calls().len(), 2, "failure stops the filler at the first missing field");
    }

    #[test]
    fn warhead_fields_map_through_generic_port_with_declared_conversions() {
        let port = present_warhead_port();
        let adapter = Adapter::new(&port);
        let snapshot = collect_warhead(&adapter, 0x55bb);
        assert_eq!(snapshot.status, ReadStatus::Present);
        assert_eq!(snapshot.type_name_hash, 0x55bb);
        assert_eq!(snapshot.cell_spread, 2.5);
        assert_eq!(snapshot.cell_inset, 0.5);
        assert_eq!(snapshot.percent_at_max, 0.25);
        assert_eq!(snapshot.inf_death, 4);
        assert_eq!(
            (
                snapshot.wall,
                snapshot.wood,
                snapshot.fire,
                snapshot.rocker,
                snapshot.direct_rocker,
                snapshot.conventional,
                snapshot.penetrates_bunker,
            ),
            (true, false, true, true, false, true, true)
        );
        assert_eq!(snapshot.prone_damage, 0.5);
        let calls = port.take_calls();
        assert_eq!(calls.len(), 12, "one generic warhead_field call per data field");
        assert!(calls.iter().all(|call| matches!(
            call,
            PortCall::WarheadField { type_hash: 0x55bb, .. }
        )));

        let missing = MockPort::new().warhead_field(WarheadField::Wall, ValueSlot::i64(1));
        let missing_adapter = Adapter::new(&missing);
        let failed = collect_warhead(&missing_adapter, 0x55bc);
        assert_eq!(failed.status, ReadStatus::Missing);
        assert_eq!(failed.type_name_hash, 0x55bc);
        assert_eq!((failed.cell_spread, failed.cell_inset, failed.percent_at_max), (0.0, 0.0, 0.0));
        assert!(!failed.wall);
        assert_eq!(missing.take_calls().len(), 1, "failure stops the filler at the first missing field");
    }

    fn f64_bits(value: f64) -> ValueSlot {
        ValueSlot::i64(value.to_bits() as i64)
    }

    fn present_projectile_port() -> MockPort {
        let mut port = MockPort::new();
        for (field, value) in [
            (ProjectileField::TypeNameHash, ValueSlot::u64(0x1111_aaaa_2222_bbbb)),
            (ProjectileField::PositionX, ValueSlot::i64(-256)),
            (ProjectileField::PositionY, ValueSlot::i64(512)),
            (ProjectileField::PositionZ, ValueSlot::i64(64)),
            (ProjectileField::VelocityX, f64_bits(2.5)),
            (ProjectileField::VelocityY, f64_bits(-1.0)),
            (ProjectileField::VelocityZ, f64_bits(0.0)),
            (ProjectileField::SpeedLeptonsPerFrame, ValueSlot::i64(102)),
            (ProjectileField::BaseDamage, ValueSlot::i64(65)),
            (ProjectileField::AreaDamage, ValueSlot::i64(-7)),
            (ProjectileField::WarheadNameHash, ValueSlot::u64(0x3333_cccc_4444_dddd)),
            (ProjectileField::ArmTimerRemaining, ValueSlot::i64(12)),
            (ProjectileField::ArmTimerDuration, ValueSlot::i64(30)),
            (ProjectileField::SourceId, ValueSlot::u64(0x4444)),
            (ProjectileField::OnBridge, ValueSlot::i64(1)),
            (ProjectileField::TracksTarget, ValueSlot::i64(0)),
        ] {
            port = port.projectile_field(field, value);
        }
        port
    }

    fn present_anim_port() -> MockPort {
        let mut port = MockPort::new();
        for (field, value) in [
            (AnimField::TypeNameHash, ValueSlot::u64(0x5555_eeee_6666_ffff)),
            (AnimField::WorldX, ValueSlot::i64(-128)),
            (AnimField::WorldY, ValueSlot::i64(640)),
            (AnimField::WorldZ, ValueSlot::i64(32)),
            (AnimField::CurrentFrame, ValueSlot::i64(7)),
            (AnimField::FrameStep, ValueSlot::i64(1)),
            (AnimField::DelayRemaining, ValueSlot::i64(-2)),
            (AnimField::RateReload, ValueSlot::i64(5)),
            (AnimField::LoopRemaining, ValueSlot::i64(3)),
            (AnimField::EffectiveEnd, ValueSlot::i64(16)),
            (AnimField::EffectiveLoopEnd, ValueSlot::i64(12)),
            (AnimField::ZAdjust, ValueSlot::i64(-4)),
            (AnimField::DrawFlags, ValueSlot::i64(0x600)),
            (AnimField::Inactive, ValueSlot::i64(0)),
            (AnimField::Paused, ValueSlot::i64(1)),
            (AnimField::Completed, ValueSlot::i64(1)),
        ] {
            port = port.anim_field(field, value);
        }
        port
    }

    fn present_map_cell_port() -> MockPort {
        let mut port = MockPort::new();
        for (field, value) in [
            (MapCellField::MapWidth, ValueSlot::i64(64)),
            (MapCellField::MapHeight, ValueSlot::i64(48)),
            (MapCellField::LandType, ValueSlot::i64(3)),
            (MapCellField::BaseLandType, ValueSlot::i64(4)),
            (MapCellField::SlopeType, ValueSlot::i64(1)),
            (MapCellField::TemplateHeight, ValueSlot::i64(2)),
            (MapCellField::HeightInPixels, ValueSlot::i64(-7)),
            (MapCellField::Level, ValueSlot::i64(5)),
            (MapCellField::ZoneType, ValueSlot::i64(2)),
            (MapCellField::GroundWalkBlocked, ValueSlot::i64(1)),
            (MapCellField::BaseGroundWalkBlocked, ValueSlot::i64(0)),
            (MapCellField::BaseBuildBlocked, ValueSlot::i64(1)),
            (MapCellField::OverlayBlocks, ValueSlot::i64(1)),
            (MapCellField::OutsidePlayfield, ValueSlot::i64(0)),
            (MapCellField::HasBridgeDeck, ValueSlot::i64(1)),
            (MapCellField::BridgeWalkable, ValueSlot::i64(1)),
            (MapCellField::BridgeTransition, ValueSlot::i64(0)),
            (MapCellField::BridgeDeckLevel, ValueSlot::i64(5)),
            (MapCellField::BridgeFlags, ValueSlot::i64(0x0010_0001)),
            (MapCellField::FinalTileIndex, ValueSlot::i64(123)),
            (MapCellField::FinalSubTile, ValueSlot::i64(2)),
        ] {
            port = port.map_cell_field(field, value);
        }
        port
    }

    #[test]
    fn projectile_fields_map_through_generic_port_with_declared_conversions() {
        let port = present_projectile_port();
        let adapter = Adapter::new(&port);
        let snapshot = collect_projectile(&adapter, ObjectId(0x51));
        assert_eq!(snapshot.status, ReadStatus::Present);
        assert_eq!(snapshot.subject, ObjectId(0x51));
        assert_eq!(snapshot.type_name_hash, 0x1111_aaaa_2222_bbbb);
        assert_eq!(snapshot.owner, crate::HouseId(0));
        assert_eq!((snapshot.position_x, snapshot.position_y, snapshot.position_z), (-256, 512, 64));
        assert_eq!((snapshot.velocity_x, snapshot.velocity_y, snapshot.velocity_z), (2.5, -1.0, 0.0));
        assert_eq!(snapshot.speed_leptons_per_frame, 102);
        assert_eq!((snapshot.base_damage, snapshot.area_damage), (65, -7));
        assert_eq!(snapshot.warhead_name_hash, 0x3333_cccc_4444_dddd);
        assert_eq!((snapshot.arm_timer_remaining, snapshot.arm_timer_duration), (12, 30));
        assert_eq!(snapshot.source_id, 0x4444);
        assert!(snapshot.on_bridge);
        assert!(!snapshot.tracks_target);
        let calls = port.take_calls();
        assert_eq!(calls.len(), 16, "one generic projectile_field call per data field");
        assert!(calls.iter().all(|call| matches!(
            call,
            PortCall::ProjectileField { subject: 0x51, .. }
        )));

        // An absent live projectile is Gone, never a zero-valued Present snapshot.
        let gone = MockPort::with_fallback(ReadStatus::Gone);
        let gone_adapter = Adapter::new(&gone);
        let failed = collect_projectile(&gone_adapter, ObjectId(0x52));
        assert_eq!(failed.status, ReadStatus::Gone);
        assert_eq!(failed.subject, ObjectId(0x52));
        assert_eq!((failed.type_name_hash, failed.position_x, failed.base_damage), (0, 0, 0));
        let gone_calls = gone.take_calls();
        assert_eq!(gone_calls.len(), 1, "failure stops the filler at the first field");
        assert_eq!(
            gone_calls[0],
            PortCall::ProjectileField { subject: 0x52, field: ProjectileField::TypeNameHash }
        );
    }

    #[test]
    fn anim_fields_map_through_generic_port_with_declared_conversions() {
        let port = present_anim_port();
        let adapter = Adapter::new(&port);
        let snapshot = collect_anim(&adapter, ObjectId(0x61));
        assert_eq!(snapshot.status, ReadStatus::Present);
        assert_eq!(snapshot.subject, ObjectId(0x61));
        assert_eq!(snapshot.type_name_hash, 0x5555_eeee_6666_ffff);
        assert_eq!((snapshot.world_x, snapshot.world_y, snapshot.world_z), (-128, 640, 32));
        assert_eq!(
            (snapshot.current_frame, snapshot.frame_step, snapshot.delay_remaining),
            (7, 1, -2)
        );
        assert_eq!(snapshot.rate_reload, 5);
        assert_eq!(snapshot.loop_remaining, 3);
        assert_eq!((snapshot.effective_end, snapshot.effective_loop_end), (16, 12));
        assert_eq!(snapshot.z_adjust, -4);
        assert_eq!(snapshot.draw_flags, 0x600);
        assert!(!snapshot.inactive);
        assert!(snapshot.paused);
        assert!(snapshot.completed);
        let calls = port.take_calls();
        assert_eq!(calls.len(), 16, "one generic anim_field call per data field");
        assert!(calls.iter().all(|call| matches!(
            call,
            PortCall::AnimField { subject: 0x61, .. }
        )));

        let gone = MockPort::with_fallback(ReadStatus::Gone);
        let gone_adapter = Adapter::new(&gone);
        let failed = collect_anim(&gone_adapter, ObjectId(0x62));
        assert_eq!(failed.status, ReadStatus::Gone);
        assert_eq!(failed.subject, ObjectId(0x62));
        assert_eq!((failed.type_name_hash, failed.world_x, failed.current_frame), (0, 0, 0));
        let gone_calls = gone.take_calls();
        assert_eq!(gone_calls.len(), 1, "failure stops the filler at the first field");
        assert_eq!(
            gone_calls[0],
            PortCall::AnimField { subject: 0x62, field: AnimField::TypeNameHash }
        );
    }

    #[test]
    fn map_cell_fields_map_through_generic_port_with_declared_conversions() {
        let port = present_map_cell_port();
        let adapter = Adapter::new(&port);
        let snapshot = collect_map_cell(&adapter, 12, 34);
        assert_eq!(snapshot.status, ReadStatus::Present);
        assert_eq!((snapshot.cell_x, snapshot.cell_y), (12, 34));
        assert_eq!((snapshot.map_width, snapshot.map_height), (64, 48));
        assert_eq!(snapshot.land_type, 3);
        assert_eq!(snapshot.base_land_type, 4);
        assert_eq!(snapshot.slope_type, 1);
        assert_eq!(snapshot.template_height, 2);
        assert_eq!(snapshot.height_in_pixels, -7);
        assert_eq!((snapshot.level, snapshot.zone_type), (5, 2));
        assert!(snapshot.ground_walk_blocked);
        assert!(!snapshot.base_ground_walk_blocked);
        assert!(snapshot.base_build_blocked);
        assert!(snapshot.overlay_blocks);
        assert!(!snapshot.outside_playfield);
        assert!(snapshot.has_bridge_deck);
        assert!(snapshot.bridge_walkable);
        assert!(!snapshot.bridge_transition);
        assert_eq!(snapshot.bridge_deck_level, 5);
        assert_eq!(snapshot.bridge_flags, 0x0010_0001);
        assert_eq!((snapshot.final_tile_index, snapshot.final_sub_tile), (123, 2));
        let calls = port.take_calls();
        assert_eq!(calls.len(), 21, "one generic map_cell_field call per data field");
        assert!(calls.iter().all(|call| matches!(
            call,
            PortCall::MapCellField { cell_x: 12, cell_y: 34, .. }
        )));

        // No resolved terrain cell for the coordinate: Missing with coordinate identity kept.
        let missing = MockPort::new();
        let missing_adapter = Adapter::new(&missing);
        let failed = collect_map_cell(&missing_adapter, 12, 34);
        assert_eq!(failed.status, ReadStatus::Missing);
        assert_eq!((failed.cell_x, failed.cell_y), (12, 34));
        assert_eq!((failed.map_width, failed.land_type, failed.height_in_pixels), (0, 0, 0));
        let missing_calls = missing.take_calls();
        assert_eq!(missing_calls.len(), 1, "failure stops the filler at the first field");
        assert_eq!(
            missing_calls[0],
            PortCall::MapCellField { cell_x: 12, cell_y: 34, field: MapCellField::MapWidth }
        );
    }

    #[test]
    fn gone_host_unavailable_and_invalid_handle_propagate_with_handle_identity() {
        let gone_port = MockPort::with_fallback(ReadStatus::Gone);
        let gone_adapter = Adapter::new(&gone_port);
        let gone = collect_techno(&gone_adapter, ObjectId(0xdead));
        assert_eq!(gone.status, ReadStatus::Gone);
        assert_eq!(gone.subject, ObjectId(0xdead));
        assert_eq!(gone.type_name_hash, 0);
        assert_eq!(gone.health, 0);
        let calls = gone_port.take_calls();
        assert_eq!(calls, vec![PortCall::Reader { subject: 0xdead, type_hash: 0, property: 26 }]);

        let unavailable_port = MockPort::with_fallback(ReadStatus::HostUnavailable);
        let unavailable_adapter = Adapter::new(&unavailable_port);
        let house = collect_house(&unavailable_adapter, crate::HouseId(3));
        assert_eq!(house.status, ReadStatus::HostUnavailable);
        assert_eq!(house.house_id, crate::HouseId(3));
        assert_eq!(house.credits, 0);
        assert_eq!(unavailable_port.take_calls().len(), 1);

        // A negative raw owner handle is invalid (not reinterpreted as a huge HouseId).
        let bad_handle = present_techno_port().reader(1, ValueSlot::i64(-1));
        let bad_adapter = Adapter::new(&bad_handle);
        let invalid = collect_techno(&bad_adapter, ObjectId(0x101));
        assert_eq!(invalid.status, ReadStatus::InvalidArgument);
        assert_eq!(invalid.owner, crate::HouseId(0));
        assert_eq!(bad_handle.take_calls().len(), 2);
    }

    #[test]
    fn narrowing_overflow_and_invalid_argument_are_not_silent() {
        let overflow = present_techno_port().reader(3, ValueSlot::i64(i64::from(i32::MAX) + 1));
        let overflow_adapter = Adapter::new(&overflow);
        let snapshot = collect_techno(&overflow_adapter, ObjectId(0x102));
        assert_eq!(snapshot.status, ReadStatus::Overflow);
        assert_eq!(snapshot.health, 0);
        assert_eq!(snapshot.strength, 0);
        let calls = overflow.take_calls();
        assert_eq!(calls.len(), 4, "overflow at health stops the filler before later fields");
        assert_eq!(calls.last(), Some(&PortCall::Reader { subject: 0x102, type_hash: 0, property: 3 }));

        // A boolean slot fed to an integer property is an invalid argument, not an overflow.
        let wrong_kind = present_techno_port().reader(2, ValueSlot::bool(true));
        let wrong_adapter = Adapter::new(&wrong_kind);
        let invalid = collect_techno(&wrong_adapter, ObjectId(0x103));
        assert_eq!(invalid.status, ReadStatus::InvalidArgument);
        assert_eq!(wrong_kind.take_calls().len(), 3);
    }

    #[test]
    fn status_aggregation_reports_first_failure_and_stops_reading() {
        // A required field failure (Insignificant, reader 253) keeps the existing
        // all-or-nothing fallback: defaults, aggregate failure and no later reads.
        let missing_required = present_techno_port().reader(253, ValueSlot::missing());
        let adapter = Adapter::new(&missing_required);
        let snapshot = collect_techno(&adapter, ObjectId(0x200));
        assert_eq!(snapshot.status, ReadStatus::Missing);
        assert_eq!(snapshot.subject, ObjectId(0x200));
        assert_eq!(snapshot.health, 0);
        assert_eq!(snapshot.turret_facing, 0);
        assert_eq!(snapshot.turret_facing_status, ReadStatus::Missing);
        assert_eq!(snapshot.door_open, false);
        assert_eq!(snapshot.door_open_status, ReadStatus::Missing);
        assert_eq!(snapshot.animating, false);
        assert_eq!(snapshot.animating_status, ReadStatus::Missing);
        let calls = missing_required.take_calls();
        assert_eq!(calls.len(), 17, "required failure at reader 253 stops before later fields");
        assert_eq!(calls.last(), Some(&PortCall::Reader { subject: 0x200, type_hash: 0, property: 253 }));
        assert!(!calls.iter().any(|call| matches!(call, PortCall::Reader { property: 254 | 36 | 37, .. })));

        let missing_cost = MockPort::new()
            .type_field(TypeField::Passengers, ValueSlot::i64(2))
            .type_field(TypeField::SizeLimit, ValueSlot::i64(0))
            .type_field(TypeField::Cost, ValueSlot::gone());
        let missing_adapter = Adapter::new(&missing_cost);
        let object_type = collect_object_type(&missing_adapter, 0xbeef);
        assert_eq!(object_type.status, ReadStatus::Gone);
        assert_eq!(object_type.type_name_hash, 0xbeef);
        let calls = missing_cost.take_calls();
        assert_eq!(calls.len(), 3);
        assert_eq!(calls.last(), Some(&PortCall::TypeField { type_hash: 0xbeef, field: TypeField::Cost }));
    }

    #[test]
    fn optional_techno_fields_record_their_own_status_without_fallback() {
        // Optional failures of different kinds stay local: the required fields
        // are still Present and every declared field is read.
        let port = present_techno_port()
            .reader(28, ValueSlot::i64(999))
            .reader(36, ValueSlot::missing())
            .reader(37, ValueSlot::unsupported());
        let adapter = Adapter::new(&port);
        let snapshot = collect_techno(&adapter, ObjectId(0x300));
        assert_eq!(snapshot.status, ReadStatus::Present, "required fields all succeeded");
        assert_eq!(snapshot.subject, ObjectId(0x300));
        assert_eq!(snapshot.health, 350);
        assert_eq!(snapshot.strength, 1000);
        assert_eq!(snapshot.owner, crate::HouseId(77));
        assert_eq!(snapshot.facing, 128);
        assert!(snapshot.cloaked);
        assert_eq!(snapshot.turret_facing, 0, "overflow stores the default u8");
        assert_eq!(snapshot.turret_facing_status, ReadStatus::Overflow);
        assert_eq!(snapshot.door_open, false, "missing optional stores default false");
        assert_eq!(snapshot.door_open_status, ReadStatus::Missing);
        assert_eq!(snapshot.animating, false, "unsupported optional stores default false");
        assert_eq!(snapshot.animating_status, ReadStatus::Unsupported);
        assert_eq!(port.take_calls().len(), 32, "optional failures never abort the remaining reads");

        // Unsupported is recorded per field, never as a successful default.
        let unsupported = present_techno_port()
            .reader(28, ValueSlot::unsupported())
            .reader(36, ValueSlot::unsupported())
            .reader(37, ValueSlot::unsupported());
        let unsupported_adapter = Adapter::new(&unsupported);
        let snapshot = collect_techno(&unsupported_adapter, ObjectId(0x301));
        assert_eq!(snapshot.status, ReadStatus::Present);
        assert_eq!(snapshot.health, 350);
        assert_eq!(snapshot.turret_facing_status, ReadStatus::Unsupported);
        assert_eq!(snapshot.door_open_status, ReadStatus::Unsupported);
        assert_eq!(snapshot.animating_status, ReadStatus::Unsupported);
        assert_eq!((snapshot.turret_facing, snapshot.door_open, snapshot.animating), (0, false, false));
    }

    // The single fixture custom-source handler used to prove G11 registration:
    // it derives a value from an existing generic Reader property.
    fn fixture_gap_custom(ctx: &dyn CustomSourceContext, target: ReadTarget, arg: &str) -> ValueSlot {
        if arg != "fixture_gap" {
            return ValueSlot::invalid_argument();
        }
        ctx.read_reader_property(target, 4)
    }

    #[test]
    fn one_custom_source_function_registers_in_adapter_registry_and_routes() {
        let port = present_techno_port();
        let mut adapter = Adapter::new(&port);
        let id = custom_source_id("fixture_gap");
        assert_eq!(id, 0x5f83_c929, "stable FNV-1a id pinned in generator fixtures");
        assert_eq!(adapter.custom_source_count(), 0);
        let gap = SourceSpec::custom(id, "fixture_gap", Conversion::NarrowI32);
        assert_eq!(adapter.read_slot(&ReadTarget::subject(9), &gap), ValueSlot::unsupported());
        assert!(port.take_calls().is_empty(), "unregistered custom source never falls back to a silent zero");
        assert!(!adapter.register_custom(id, "fixture_gap", fixture_gap_custom));
        assert_eq!(adapter.custom_source_count(), 1);
        let slot = adapter.read_slot(&ReadTarget::subject(9), &gap);
        assert_eq!(slot, ValueSlot::i64(1000));
        assert_eq!(port.take_calls(), vec![PortCall::Reader { subject: 9, type_hash: 0, property: 4 }]);
        assert!(adapter.register_custom(id, "fixture_gap", fixture_gap_custom), "re-registering the same id replaces it");
        assert_eq!(adapter.custom_source_count(), 1);
        // Conversion semantics still apply after the custom handler returns.
        let narrowing = SourceSpec::custom(id, "fixture_gap", Conversion::NarrowU32);
        assert_eq!(adapter.read_slot(&ReadTarget::subject(9), &narrowing), ValueSlot::u64(1000));
    }

    #[test]
    fn model_source_tables_cover_every_field_and_kind() {
        let mut total = 0usize;
        let mut counts = HashMap::new();
        for model in MODEL_SOURCES {
            total += model.fields.len();
            for (index, field) in model.fields.iter().enumerate() {
                assert_eq!(field.model, model.model);
                assert_eq!(field.id as usize, index);
                *counts.entry(field.source.kind).or_insert(0usize) += 1;
            }
        }
        assert_eq!(MODEL_SOURCES.len(), 13);
        assert_eq!(total, 166);
        let optional: Vec<(&str, &str)> = MODEL_SOURCES
            .iter()
            .flat_map(|model| model.fields.iter())
            .filter(|field| field.optional)
            .map(|field| (field.model, field.field))
            .collect();
        assert_eq!(
            optional,
            vec![
                ("TechnoSnapshot", "turret_facing"),
                ("TechnoSnapshot", "door_open"),
                ("TechnoSnapshot", "animating"),
                ("TechnoSnapshot", "disguise_type_reference"),
                ("TechnoSnapshot", "mission"),
                ("TechnoSnapshot", "rank"),
                ("ProjectileSnapshot", "owner"),
            ],
            "the optional Techno fields (including semantic mission/rank with checked enum decoding) plus the explicitly deferred projectile owner are optional"
        );
        assert_eq!(counts.get(&SourceKind::Deferred).copied(), Some(4));
        assert_eq!(counts.get(&SourceKind::Reader).copied(), Some(36));
        assert_eq!(counts.get(&SourceKind::TypeField).copied(), Some(10));
        assert_eq!(counts.get(&SourceKind::WeaponField).copied(), Some(12));
        assert_eq!(counts.get(&SourceKind::WarheadField).copied(), Some(12));
        assert_eq!(counts.get(&SourceKind::ProjectileField).copied(), Some(16));
        assert_eq!(counts.get(&SourceKind::AnimField).copied(), Some(16));
        assert_eq!(counts.get(&SourceKind::MapCellField).copied(), Some(21));
        assert_eq!(counts.get(&SourceKind::ArtPresence).copied(), Some(6));
        assert_eq!(counts.get(&SourceKind::HouseCredits).copied(), Some(1));
        assert_eq!(counts.get(&SourceKind::Constant).copied(), Some(4));
        assert_eq!(counts.get(&SourceKind::RosterSlot).copied(), Some(1));
        assert_eq!(counts.get(&SourceKind::Target).copied(), Some(14));
        assert_eq!(counts.get(&SourceKind::Computed).copied(), Some(13));
    }
}

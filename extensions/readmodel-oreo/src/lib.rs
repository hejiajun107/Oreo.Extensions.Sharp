//! Integrated-checkout Oreo engine port for the generic ReadModel adapter.
//!
//! This extension-layer crate implements [`oreo_ext_readmodel::provider::EngineReadPort`]
//! using only public APIs of `vera20k-core`. It is never part of the default
//! public CI build: the path dependency `../../Oreo/src` exists only in the
//! integrated development checkout. No Oreo engine source is modified.
//!
//! The port is deliberately the only handwritten engine coupling: callers build
//! snapshots with the generated fillers in `oreo_ext_readmodel::generated`.

#![forbid(unsafe_code)]

use oreo_ext_readmodel::provider::{
    Adapter, AnimField, ArtField, ConstantName, EngineReadPort, MapCellField, ProjectileField,
    ReadTarget, TypeField, ValueSlot, WarheadField, WeaponField,
};
use oreo_ext_readmodel::{MissionType, ReadStatus, VeterancyRank};
use vera20k_core::map::entities::EntityCategory;
use vera20k_core::map::resolved_terrain::{ResolvedTerrainCell, ResolvedTerrainGrid};
use vera20k_core::rules::object_type::ObjectType;
use vera20k_core::rules::ruleset::RuleSet;
use vera20k_core::rules::warhead_type::WarheadType;
use vera20k_core::rules::weapon_type::WeaponType;
use vera20k_core::sim::anim_class::AnimObject;
use vera20k_core::sim::combat::TargetKind;
use vera20k_core::sim::game_entity::GameEntity;
use vera20k_core::sim::house_state::HouseState;
use vera20k_core::sim::projectile::Projectile;
use vera20k_core::sim::world::Simulation;

/// Generated full-surface accessor arms (owned by
/// `tools/readmodel_gen/full_rust_accessors_gen.py`; do not hand edit).
#[path = "generated/full_accessors.rs"]
mod full_accessors;

/// Native house reference bit used by the Host `Owner` property: a house
/// handle is `(1 << 47) | registration_index`.
const HOUSE_REF_BIT: u64 = 1 << 47;
/// First ReadModel roster slot (native Host ABI: 300).
const ROSTER_SLOT_FIRST: i64 = 300;
/// Number of ReadModel roster slots (native Host ABI: 128).
const ROSTER_SLOT_COUNT: i64 = 128;
/// Native appendix-8 reference kind for a packed type handle (`REF_TYPE = 1`,
/// stored in bits 48..52).
const TYPE_REF_KIND: i64 = 1;
/// `vera20k_wasm_ext::NAME_TECHNO_TYPE` (appendix 8.1): the name kind carried
/// in bits 32..47 of a TechnoType reference.
const NAME_TECHNO_TYPE: i32 = 0;
/// Native appendix-8 reference kind for a packed cell (`REF_CELL = 2`, stored
/// in bits 48..52).
const CELL_REF_KIND: i64 = 2;

/// FNV-1a 64-bit hash of a type name, matching `ScriptManager.HashTypeName`
/// and the Host `TypeNameHash` property (26).
#[must_use]
pub fn type_name_hash(name: &str) -> u64 {
    let mut hash = 0xCBF2_9CE4_8422_2325_u64;
    for byte in name.as_bytes() {
        hash ^= u64::from(*byte);
        hash = hash.wrapping_mul(0x0000_0100_0000_01B3_u64);
    }
    hash
}

/// Native house reference for a house registration index.
#[must_use]
pub fn house_reference(index: usize) -> u64 {
    HOUSE_REF_BIT | index as u64
}

/// Native packed TechnoType reference: `(REF_TYPE << 48) | (kind << 32) | id`.
/// This is the Host `Type` (0) / `DisguiseType` (23) encoding and the
/// `TypeReference` family; it is separate from the FNV-1a type-name hash.
fn techno_type_reference(id: u32) -> i64 {
    (TYPE_REF_KIND << 48) | (i64::from(NAME_TECHNO_TYPE) << 32) | i64::from(id)
}

/// Native packed cell reference: `(REF_CELL << 48) | (x << 16) | y`, the Host
/// `Cell` (9) / cell-target encoding decoded by `MapCell.FromReference`.
fn cell_reference(x: u16, y: u16) -> i64 {
    (CELL_REF_KIND << 48) | (i64::from(x) << 16) | i64::from(y)
}

/// Reads ReadModel fields for one Oreo simulation and its immutable rules.
///
/// The port borrows both values read-only; it never mutates simulation state
/// and adds no per-field methods outside [`EngineReadPort`].
#[derive(Clone, Copy)]
pub struct OreoPort<'a> {
    sim: &'a Simulation,
    rules: &'a RuleSet,
}

impl<'a> OreoPort<'a> {
    /// Creates a port over the live simulation and the ruleset it was built from.
    #[must_use]
    pub fn new(sim: &'a Simulation, rules: &'a RuleSet) -> Self {
        Self { sim, rules }
    }

    /// Returns the generated adapter bound to this port, for `collect_*`/`fill_*`
    /// snapshot calls. The adapter owns only the empty custom-source registry.
    #[must_use]
    pub fn adapter(&self) -> Adapter<'_> {
        Adapter::new(self)
    }

    fn entity(&self, subject: u64) -> Option<&'a GameEntity> {
        self.sim.entities().get(subject)
    }

    fn object_type_for(&self, entity: &GameEntity) -> Option<&'a ObjectType> {
        self.sim.object_type(entity.type_ref(), self.rules)
    }

    fn object_by_hash(&self, hash: u64) -> Option<&'a ObjectType> {
        self.rules
            .all_objects()
            .find(|object| type_name_hash(&object.id) == hash)
    }

    /// Finds the resolved weapon whose section ID has the given FNV-1a hash by
    /// iterating the rule set's public weapon view. Only the stable name hash
    /// is transferred; no engine string storage escapes.
    fn weapon_by_hash(&self, hash: u64) -> Option<&'a WeaponType> {
        self.rules
            .weapons_iter()
            .find(|weapon| type_name_hash(&weapon.id) == hash)
    }

    /// Finds the resolved warhead whose section ID has the given FNV-1a hash
    /// through the public warhead iteration view.
    fn warhead_by_hash(&self, hash: u64) -> Option<&'a WarheadType> {
        self.rules
            .warheads_iter()
            .find(|warhead| type_name_hash(&warhead.id) == hash)
    }

    /// Resolves one live projectile from the public projectile store.
    fn projectile(&self, subject: u64) -> Option<&'a Projectile> {
        self.sim.projectiles().get(subject)
    }

    /// Resolves one live anim from the public anim store accessor.
    fn anim(&self, subject: u64) -> Option<&'a AnimObject> {
        self.sim.anim(subject)
    }

    /// Resolves one live registered house state from the target's house handle.
    ///
    /// Uses the same canonical native house reference decoding as
    /// [`EngineReadPort::read_house_credits`]; invalid or unregistered handles
    /// yield `None` (the full-accessor arm reports `Gone`).
    fn house(&self, target: ReadTarget) -> Option<&'a HouseState> {
        let index = Self::house_index(target.house_id)?;
        let owner = self.sim.houses().order().get(index).copied()?;
        self.sim.houses().get(&owner)
    }

    /// Resolves the live resolved-terrain grid and one in-bounds cell.
    fn terrain_cell(
        &self,
        target: ReadTarget,
    ) -> Option<(&'a ResolvedTerrainGrid, &'a ResolvedTerrainCell)> {
        let grid = self.sim.resolved_terrain()?;
        let cell = grid.cell(target.cell_x, target.cell_y)?;
        Some((grid, cell))
    }

    /// FNV-1a 64-bit hash of an interned name; a missing intern entry is None.
    fn interned_name_hash(&self, id: vera20k_core::sim::intern::InternedId) -> Option<u64> {
        self.sim.interner().try_resolve(id).map(type_name_hash)
    }

    /// Decodes a house handle into its registration index. The canonical form
    /// is the native house reference produced by [`house_reference`] (also the
    /// value of Reader property 1 and `HouseId`). A plain registration index is
    /// accepted for adapter consumers that already hold the numeric index; zero
    /// is never a valid house.
    fn house_index(handle: u64) -> Option<usize> {
        if handle == 0 {
            return None;
        }
        if handle & HOUSE_REF_BIT != 0 {
            if handle >> 48 != 0 {
                return None;
            }
            usize::try_from(handle & !HOUSE_REF_BIT).ok()
        } else {
            // Plain index form: bounded so unrelated tagged references cannot
            // be mistaken for a house.
            (handle <= u64::from(u32::MAX)).then(|| handle as usize)
        }
    }

    /// Generic read-only fallback for every non-negative Reader property id
    /// that is not covered by the explicit public-API fast paths: delegates to
    /// the engine's one-time registered read export (`host_get` semantics and
    /// raw status). Entity subjects pass the raw subject handle; a house
    /// target normalizes its handle to the native packed house reference, so
    /// house-subject properties (Money 82) work through the same read.
    fn read_generic_reader_property(&self, target: ReadTarget, property_id: i32) -> ValueSlot {
        let subject = if target.subject != 0 {
            target.subject
        } else if target.house_id != 0 {
            match Self::house_index(target.house_id) {
                Some(index) => house_reference(index),
                None => target.house_id,
            }
        } else {
            target.subject
        };
        let (status, raw) = vera20k_core::sim::ext_native::read_registered_property(
            self.sim,
            self.rules,
            subject,
            property_id,
        );
        host_property_result(status, raw)
    }
}

/// Maps the raw `host_get` status/raw payload to a ReadModel slot without ever
/// turning a failure into a successful zero.
///
/// `host_get` returns 0 OK, 1 invalid argument, 2 host unavailable, 3 gone
/// (missing entity/house/roster slot), 4 unsupported (unknown property or a
/// semantic the engine declines), 5 for `Owner` when the entity's house has no
/// registration index, and 7 (`HOST_WORLD_REFUSED`) over the reentrancy bound.
/// 5 is an absent value (`Missing`), 7 is an access refusal, and any status the
/// host contract does not define fails closed as `HostUnavailable`.
fn host_property_result(status: i32, raw: i64) -> ValueSlot {
    match status {
        0 => ValueSlot::i64(raw),
        1 => ValueSlot::invalid_argument(),
        2 => ValueSlot::host_unavailable(),
        3 => ValueSlot::gone(),
        4 => ValueSlot::unsupported(),
        5 => ValueSlot::missing(),
        7 => ValueSlot::status(ReadStatus::AccessRefused),
        _ => ValueSlot::host_unavailable(),
    }
}

impl EngineReadPort for OreoPort<'_> {
    fn read_reader_property(&self, target: ReadTarget, property_id: i32) -> ValueSlot {
        // Explicit public-API fast paths for the established entity Reader ids.
        // They keep the port's historical typed slots and exact semantics.
        // Every other non-negative id is routed through the engine's generic
        // registered read export instead of a closed unsupported allowlist;
        // this includes 36 (DoorOpen, answered by host_get when the subject has
        // a door and otherwise status 4), 82 (house Money) and the 300..=427
        // passenger roster slots. Negative ids stay invalid/unsupported.
        if property_id < 0 {
            return ValueSlot::unsupported();
        }
        if !matches!(
            property_id,
            0 | 1
                | 2
                | 3
                | 4
                | 5
                | 6
                | 7
                | 8
                | 9
                | 12
                | 13
                | 14
                | 15
                | 16
                | 17
                | 18
                | 19
                | 20
                | 23
                | 24
                | 25
                | 26
                | 27
                | 28
                | 29
                | 37
                | 251
                | 252
                | 253
                | 254
        ) {
            return self.read_generic_reader_property(target, property_id);
        }
        let Some(entity) = self.entity(target.subject) else {
            return ValueSlot::gone();
        };
        let frame = self.sim.session().binary_frame();
        match property_id {
            // Host `Type`: packed TechnoType reference of the resolved type, or
            // 0 when no type handle resolves (a successful Present zero).
            0 => ValueSlot::i64(
                self.sim
                    .interner()
                    .type_handle(entity.type_ref(), self.rules)
                    .map_or(0, |handle| techno_type_reference(handle.0)),
            ),
            // Owner: native house reference over the registration index.
            1 => match self.sim.houses().index_of(entity.owner()) {
                Some(index) => ValueSlot::u64(house_reference(index)),
                None => ValueSlot::gone(),
            },
            // Category code of the resolved ObjectType: Infantry 0, Vehicle 1,
            // Aircraft 2, Building 3. This is the canonical ReadModel value;
            // the legacy TypedApi.Category getter maps it back to the legacy
            // Host EntityCategory codes (Unit 0, Infantry 1, Structure 2,
            // Aircraft 3) for observable parity.
            2 => match self.object_type_for(entity) {
                Some(object) => ValueSlot::i64(object.category as i64),
                None => ValueSlot::missing(),
            },
            3 => ValueSlot::i64(i64::from(entity.health.current())),
            4 => match self.object_type_for(entity) {
                Some(object) => ValueSlot::i64(i64::from(object.strength)),
                None => ValueSlot::missing(),
            },
            // Host semantics: current * 100 / strength in i64, zero for
            // non-positive strength. Not clamped to 0..100.
            5 => match self.object_type_for(entity) {
                Some(object) if object.strength > 0 => {
                    ValueSlot::i64(i64::from(entity.health.current()) * 100 / i64::from(object.strength))
                }
                Some(_) => ValueSlot::i64(0),
                None => ValueSlot::missing(),
            },
            // Host `X` (6): cell X * 256 plus the sub-cell lepton offset in
            // signed 64-bit arithmetic (not the raw cell index).
            6 => ValueSlot::i64(
                i64::from(entity.position.rx()) * 256
                    + i64::from(entity.position.sub_x().to_num::<i32>()),
            ),
            // Host `Y` (7): cell Y * 256 plus the sub-cell lepton offset.
            7 => ValueSlot::i64(
                i64::from(entity.position.ry()) * 256
                    + i64::from(entity.position.sub_y().to_num::<i32>()),
            ),
            // Host `Z` (8): the retained exact Z in leptons, or 0 when the
            // position keeps none. Deliberately not terrain/ground-resampled.
            8 => ValueSlot::i64(i64::from(entity.position.exact_z_leptons().unwrap_or(0))),
            // Host `Cell` (9): packed cell reference of the current cell.
            9 => ValueSlot::i64(cell_reference(
                entity.position.rx(),
                entity.position.ry(),
            )),
            // Host `Mission` (12): raw signed current selector, including -1 for
            // no mission. Not normalized to 255 and not enum-validated here.
            12 => ValueSlot::i64(i64::from(entity.mission.current().raw())),
            // Host `Target` (13): 0 none, raw subject id for an entity target,
            // or packed cell reference for a cell target.
            13 => ValueSlot::i64(match entity.attack_target.target() {
                None => 0,
                Some(TargetKind::Entity(target)) => target as i64,
                Some(TargetKind::Cell(x, y)) => cell_reference(x, y),
            }),
            // Host `Rank` (14): the veterancy rank value in percent (0/100/200).
            14 => ValueSlot::i64(i64::from(entity.veterancy.rank())),
            // Legacy Host `Experience`: raw veterancy float * 100 truncated
            // toward zero. Exact ranks give 0 rookie, 100 veteran, 200 elite;
            // partial progress keeps its percentage (e.g. 0.5 -> 50).
            15 => {
                let raw = f32::from_bits(entity.veterancy.raw().bits());
                ValueSlot::i64((f64::from(raw) * 100.0) as i64)
            }
            // Host `Ammo` (16): current ammo, or a successful 0 when the
            // object has no ammo store (Host semantics; Reader 16 would say
            // Unsupported). Negative native counts are preserved.
            16 => ValueSlot::i64(entity.ammo().map_or(0, |ammo| i64::from(ammo.current()))),
            // Miner hold in bales, else slave cargo in bales.
            17 => {
                let bales = match entity.miner() {
                    Some(miner) => miner.cargo().len(),
                    // Non-miner storage lives in the entity's own slave link
                    // (`Techno+0x33C`), read through Sparse's Deref.
                    None => entity.seldom.slave.cargo().len(),
                };
                ValueSlot::i64(bales as i64)
            }
            18 => ValueSlot::u64(entity.passenger_role().inside_transport_id().unwrap_or(0)),
            19 => {
                let role = entity.passenger_role();
                ValueSlot::i64(
                    i64::from(role.passenger_count()) + i64::from(role.occupants().count().max(0)),
                )
            }
            20 => {
                let role = entity.passenger_role();
                let cargo = role
                    .cargo()
                    .filter(|cargo| cargo.capacity() > 0)
                    .map(|cargo| i64::from(cargo.capacity()) - i64::from(cargo.total_size()));
                let garrison = || {
                    let capacity = if entity.category() == EntityCategory::Structure {
                        self.object_type_for(entity)
                            .map_or(0, |object| object.max_number_occupants)
                    } else {
                        0
                    };
                    i64::from(capacity) - i64::from(role.occupants().count().max(0))
                };
                ValueSlot::i64(cargo.unwrap_or_else(garrison).max(0))
            }
            // Reader `DisguiseType` (23): packed TechnoType reference of the
            // current disguise, 0 when undisguised. A disguised type that no
            // longer resolves to a TechnoType (for example a Mirage disguised
            // as terrain) is Unsupported, never a successful 0.
            23 => match entity
                .seldom
                .disguise
                .as_ref()
                .filter(|disguise| disguise.is_disguised())
            {
                None => ValueSlot::u64(0),
                Some(disguise) => match disguise
                    .type_id()
                    .and_then(|ty| self.sim.interner().type_handle(ty, self.rules))
                {
                    Some(handle) => ValueSlot::u64(techno_type_reference(handle.0) as u64),
                    None => ValueSlot::unsupported(),
                },
            },
            // Reader `DisguiseOwner` (24): packed house reference of the
            // current disguise, or a successful 0 when undisguised or when the
            // disguise names no resolvable registered house.
            24 => {
                let reference = entity
                    .seldom
                    .disguise
                    .as_ref()
                    .filter(|disguise| disguise.is_disguised())
                    .and_then(|disguise| disguise.house())
                    .and_then(|house| self.sim.houses().index_of(house))
                    .map_or(0, |index| house_reference(index));
                ValueSlot::u64(reference)
            }
            // Host `Cloaked` (25): cloaking (1) or fully cloaked (2), via the
            // public CloakRuntime state accessor.
            25 => ValueSlot::bool(
                entity
                    .cloak()
                    .is_some_and(|cloak| matches!(cloak.state(), 1 | 2)),
            ),
            // Host custom `TypeNameHash`: FNV-1a64 of the interned resolved
            // entity type name.
            26 => match self.sim.interner().try_resolve(entity.type_ref()) {
                Some(name) => ValueSlot::u64(type_name_hash(name)),
                None => ValueSlot::missing(),
            },
            27 => ValueSlot::i64(i64::from(entity.body_facing_byte(frame))),
            // Reader `TurretFacing`: a type with no turret is Unsupported; a
            // structure reports its body facing; other turreted objects report
            // the high byte of the barrel facing at the current frame.
            28 => {
                let Some(object) = self.object_type_for(entity) else {
                    return ValueSlot::missing();
                };
                if !object.has_turret {
                    return ValueSlot::unsupported();
                }
                match (&entity.barrel_facing, entity.category()) {
                    (_, EntityCategory::Structure) => {
                        ValueSlot::i64(i64::from(entity.body_facing_byte(frame)))
                    }
                    (Some(turret), _) => ValueSlot::i64(i64::from(turret.current(frame) >> 8)),
                    (None, _) => ValueSlot::unsupported(),
                }
            }
            // Reader `Armor`: bound armor index from the public ArmorId index.
            29 => match self.object_type_for(entity) {
                Some(object) => ValueSlot::i64(object.armor_id().index() as i64),
                None => ValueSlot::missing(),
            },
            // Reader `Animating`: only structures have a working body state;
            // non-structures are Unsupported (Host status 4), not a fake false.
            37 if entity.category() == EntityCategory::Structure => {
                ValueSlot::bool(entity.in_active_bstate())
            }
            37 => ValueSlot::unsupported(),
            // Typed Reader aliases exposed by the resolved ObjectType.
            251 => match self.object_type_for(entity) {
                Some(object) => ValueSlot::i64(i64::from(object.passengers)),
                None => ValueSlot::missing(),
            },
            252 => match self.object_type_for(entity) {
                Some(object) => ValueSlot::i64(object.size_limit.to_bits() as i64),
                None => ValueSlot::missing(),
            },
            253 => match self.object_type_for(entity) {
                Some(object) => ValueSlot::bool(object.insignificant),
                None => ValueSlot::missing(),
            },
            254 => match self.object_type_for(entity) {
                Some(object) => ValueSlot::bool(object.dont_score),
                None => ValueSlot::missing(),
            },
            _ => ValueSlot::unsupported(),
        }
    }

    fn read_type_field(&self, target: ReadTarget, field: TypeField) -> ValueSlot {
        let Some(object) = self.object_by_hash(target.type_name_hash) else {
            return ValueSlot::missing();
        };
        match field {
            TypeField::Passengers => ValueSlot::i64(i64::from(object.passengers)),
            // The adapter's F64Bits conversion reinterprets integer bits.
            TypeField::SizeLimit => ValueSlot::i64(object.size_limit.to_bits() as i64),
            TypeField::Cost => ValueSlot::i64(i64::from(object.cost)),
            TypeField::Strength => ValueSlot::i64(i64::from(object.strength)),
            TypeField::Speed => ValueSlot::i64(i64::from(object.speed)),
            TypeField::Sight => ValueSlot::i64(i64::from(object.sight)),
            TypeField::TechLevel => ValueSlot::i64(i64::from(object.tech_level)),
            TypeField::Points => ValueSlot::i64(i64::from(object.points)),
            TypeField::Insignificant => ValueSlot::bool(object.insignificant),
            TypeField::DontScore => ValueSlot::bool(object.dont_score),
        }
    }

    fn read_weapon_field(&self, target: ReadTarget, field: WeaponField) -> ValueSlot {
        let Some(weapon) = self.weapon_by_hash(target.type_name_hash) else {
            return ValueSlot::missing();
        };
        match field {
            WeaponField::Damage => ValueSlot::i64(i64::from(weapon.damage)),
            WeaponField::RangeLeptons => ValueSlot::i64(i64::from(weapon.range_leptons)),
            WeaponField::Rof => ValueSlot::i64(i64::from(weapon.rof)),
            WeaponField::Burst => ValueSlot::i64(i64::from(weapon.burst)),
            WeaponField::Speed => ValueSlot::i64(i64::from(weapon.speed)),
            WeaponField::MinimumRangeLeptons => {
                ValueSlot::i64(i64::from(weapon.minimum_range_leptons))
            }
            WeaponField::AmbientDamage => ValueSlot::i64(i64::from(weapon.ambient_damage)),
            WeaponField::RadLevel => ValueSlot::i64(i64::from(weapon.rad_level)),
            // Resolved references: the rule set's public handle resolution
            // validates the weapon still belongs to this set. A weapon with no
            // resolvable warhead/projectile reports the documented Present 0.
            WeaponField::WarheadNameHash => ValueSlot::u64(
                self.rules
                    .weapon_warhead(weapon)
                    .map_or(0, |warhead| type_name_hash(&warhead.id)),
            ),
            WeaponField::ProjectileNameHash => ValueSlot::u64(
                self.rules
                    .weapon_projectile(weapon)
                    .map_or(0, |projectile| type_name_hash(&projectile.id)),
            ),
            WeaponField::NoMoneyNoTalk => ValueSlot::i64(i64::from(weapon.no_money_no_talk)),
            WeaponField::DontNeedMoney => ValueSlot::bool(weapon.dont_need_money),
        }
    }

    fn read_warhead_field(&self, target: ReadTarget, field: WarheadField) -> ValueSlot {
        let Some(warhead) = self.warhead_by_hash(target.type_name_hash) else {
            return ValueSlot::missing();
        };
        match field {
            // Binary64 fields travel as raw IEEE-754 bits (like the typed
            // ObjectType size_limit source); the adapter's F64Bits conversion
            // reinterprets the integer slot.
            WarheadField::CellSpreadF64 => {
                ValueSlot::i64(warhead.cell_spread_f64.to_bits() as i64)
            }
            // Exact widening of the native binary32 field to the binary64 slot.
            WarheadField::CellInsetF32 => {
                ValueSlot::i64(f64::from(warhead.cell_inset_f32).to_bits() as i64)
            }
            WarheadField::PercentAtMaxF64 => {
                ValueSlot::i64(warhead.percent_at_max_f64.to_bits() as i64)
            }
            WarheadField::InfDeath => ValueSlot::i64(i64::from(warhead.inf_death)),
            WarheadField::Wall => ValueSlot::bool(warhead.wall),
            WarheadField::Wood => ValueSlot::bool(warhead.wood),
            WarheadField::Fire => ValueSlot::bool(warhead.fire),
            WarheadField::Rocker => ValueSlot::bool(warhead.rocker),
            WarheadField::DirectRocker => ValueSlot::bool(warhead.direct_rocker),
            WarheadField::Conventional => ValueSlot::bool(warhead.conventional),
            WarheadField::PenetratesBunker => ValueSlot::bool(warhead.penetrates_bunker),
            WarheadField::ProneDamageF64 => {
                ValueSlot::i64(warhead.prone_damage_f64.to_bits() as i64)
            }
        }
    }

    fn read_projectile_field(&self, target: ReadTarget, field: ProjectileField) -> ValueSlot {
        let Some(projectile) = self.projectile(target.subject) else {
            return ValueSlot::gone();
        };
        let payload = projectile.payload();
        let frame = self.sim.session().binary_frame() as i32;
        match field {
            // No attached named projectile type is the documented Present zero;
            // a named id that no longer resolves is Missing, never zero.
            ProjectileField::TypeNameHash => match payload.projectile_type() {
                None => ValueSlot::u64(0),
                Some(id) => match self.interned_name_hash(id) {
                    Some(hash) => ValueSlot::u64(hash),
                    None => ValueSlot::missing(),
                },
            },
            ProjectileField::PositionX => ValueSlot::i64(i64::from(projectile.position().x)),
            ProjectileField::PositionY => ValueSlot::i64(i64::from(projectile.position().y)),
            ProjectileField::PositionZ => ValueSlot::i64(i64::from(projectile.position().z)),
            // Native binary64 bits travel in the integer slot; the adapter's
            // F64Bits conversion reinterprets them as a binary64 value.
            ProjectileField::VelocityX => {
                ValueSlot::i64(projectile.velocity().x.bits() as i64)
            }
            ProjectileField::VelocityY => {
                ValueSlot::i64(projectile.velocity().y.bits() as i64)
            }
            ProjectileField::VelocityZ => {
                ValueSlot::i64(projectile.velocity().z.bits() as i64)
            }
            ProjectileField::SpeedLeptonsPerFrame => {
                ValueSlot::i64(i64::from(projectile.speed_leptons_per_frame()))
            }
            ProjectileField::BaseDamage => ValueSlot::i64(i64::from(payload.base_damage)),
            ProjectileField::AreaDamage => ValueSlot::i64(i64::from(payload.area_damage())),
            ProjectileField::WarheadNameHash => match self.interned_name_hash(payload.warhead) {
                Some(hash) => ValueSlot::u64(hash),
                None => ValueSlot::missing(),
            },
            ProjectileField::ArmTimerRemaining => {
                ValueSlot::i64(i64::from(projectile.arm_timer().remaining(frame)))
            }
            ProjectileField::ArmTimerDuration => {
                ValueSlot::i64(i64::from(projectile.arm_timer().duration()))
            }
            ProjectileField::SourceId => ValueSlot::u64(projectile.source_id()),
            ProjectileField::OnBridge => ValueSlot::bool(projectile.on_bridge()),
            ProjectileField::TracksTarget => ValueSlot::bool(projectile.tracks_target()),
        }
    }

    fn read_anim_field(&self, target: ReadTarget, field: AnimField) -> ValueSlot {
        let Some(anim) = self.anim(target.subject) else {
            return ValueSlot::gone();
        };
        let runtime = anim.runtime();
        match field {
            AnimField::TypeNameHash => match self.interned_name_hash(anim.type_id()) {
                Some(hash) => ValueSlot::u64(hash),
                None => ValueSlot::missing(),
            },
            // Absolute world coordinate through the public resolver: stored
            // coordinate plus the live owner's coordinate when attached.
            AnimField::WorldX => match self.sim.anim_absolute_coord(target.subject) {
                Some(coord) => ValueSlot::i64(i64::from(coord.x)),
                None => ValueSlot::missing(),
            },
            AnimField::WorldY => match self.sim.anim_absolute_coord(target.subject) {
                Some(coord) => ValueSlot::i64(i64::from(coord.y)),
                None => ValueSlot::missing(),
            },
            AnimField::WorldZ => match self.sim.anim_absolute_coord(target.subject) {
                Some(coord) => ValueSlot::i64(i64::from(coord.z)),
                None => ValueSlot::missing(),
            },
            AnimField::CurrentFrame => ValueSlot::i64(i64::from(runtime.current_frame)),
            AnimField::FrameStep => ValueSlot::i64(i64::from(runtime.frame_step)),
            AnimField::DelayRemaining => ValueSlot::i64(i64::from(runtime.delay_remaining)),
            AnimField::RateReload => ValueSlot::i64(i64::from(runtime.rate_reload)),
            AnimField::LoopRemaining => ValueSlot::i64(i64::from(runtime.loop_remaining)),
            AnimField::EffectiveEnd => ValueSlot::i64(i64::from(anim.effective_end())),
            AnimField::EffectiveLoopEnd => ValueSlot::i64(i64::from(anim.effective_loop_end())),
            AnimField::ZAdjust => ValueSlot::i64(i64::from(anim.z_adjust())),
            AnimField::DrawFlags => ValueSlot::i64(i64::from(anim.draw_flags())),
            AnimField::Inactive => ValueSlot::bool(runtime.inactive),
            AnimField::Paused => ValueSlot::bool(runtime.paused),
            AnimField::Completed => ValueSlot::bool(anim.completed()),
        }
    }

    fn read_map_cell_field(&self, target: ReadTarget, field: MapCellField) -> ValueSlot {
        let Some((grid, cell)) = self.terrain_cell(target) else {
            return ValueSlot::missing();
        };
        match field {
            MapCellField::MapWidth => ValueSlot::i64(i64::from(grid.width())),
            MapCellField::MapHeight => ValueSlot::i64(i64::from(grid.height())),
            MapCellField::LandType => ValueSlot::i64(i64::from(cell.land_type)),
            MapCellField::BaseLandType => ValueSlot::i64(i64::from(cell.base_land_type)),
            MapCellField::SlopeType => ValueSlot::i64(i64::from(cell.slope_type)),
            MapCellField::TemplateHeight => ValueSlot::i64(i64::from(cell.template_height)),
            MapCellField::HeightInPixels => ValueSlot::i64(i64::from(cell.height_in_pixels)),
            MapCellField::Level => ValueSlot::i64(i64::from(cell.level)),
            MapCellField::ZoneType => ValueSlot::i64(i64::from(cell.zone_type)),
            MapCellField::GroundWalkBlocked => ValueSlot::bool(cell.ground_walk_blocked),
            MapCellField::BaseGroundWalkBlocked => ValueSlot::bool(cell.base_ground_walk_blocked),
            MapCellField::BaseBuildBlocked => ValueSlot::bool(cell.base_build_blocked),
            MapCellField::OverlayBlocks => ValueSlot::bool(cell.overlay_blocks),
            MapCellField::OutsidePlayfield => ValueSlot::bool(cell.outside_playfield),
            MapCellField::HasBridgeDeck => ValueSlot::bool(cell.has_bridge_deck),
            MapCellField::BridgeWalkable => ValueSlot::bool(cell.bridge_walkable),
            MapCellField::BridgeTransition => ValueSlot::bool(cell.bridge_transition),
            MapCellField::BridgeDeckLevel => ValueSlot::i64(i64::from(cell.bridge_deck_level)),
            MapCellField::BridgeFlags => ValueSlot::i64(i64::from(cell.bridge_flags())),
            MapCellField::FinalTileIndex => ValueSlot::i64(i64::from(cell.final_tile_index)),
            MapCellField::FinalSubTile => ValueSlot::i64(i64::from(cell.final_sub_tile)),
        }
    }

    fn read_art_presence(&self, target: ReadTarget, field: ArtField) -> ValueSlot {
        let Some(object) = self.object_by_hash(target.type_name_hash) else {
            return ValueSlot::missing();
        };
        let art = self.rules.art();
        let Some(entry) = art.get(&object.image) else {
            return ValueSlot::missing();
        };
        match field {
            ArtField::Cameo => ValueSlot::bool(entry.cameo.is_some()),
            ArtField::AltCameo => ValueSlot::bool(entry.alt_cameo.is_some()),
            ArtField::CameoPcx => {
                ValueSlot::bool(art.resolve_declared_pcx_cameos(&object.id, &object.image)[0].is_some())
            }
            ArtField::AltCameoPcx => {
                ValueSlot::bool(art.resolve_declared_pcx_cameos(&object.id, &object.image)[1].is_some())
            }
            ArtField::CameoPicture => ValueSlot::bool(
                art.resolve_declared_cameo_pictures(&object.id, &object.image)[0].is_some(),
            ),
            ArtField::AltCameoPicture => ValueSlot::bool(
                art.resolve_declared_cameo_pictures(&object.id, &object.image)[1].is_some(),
            ),
        }
    }

    fn read_house_credits(&self, target: ReadTarget) -> ValueSlot {
        let Some(index) = Self::house_index(target.house_id) else {
            return ValueSlot::invalid_argument();
        };
        let Some(owner) = self.sim.houses().order().get(index).copied() else {
            return ValueSlot::gone();
        };
        let Some(house) = self.sim.houses().get(&owner) else {
            return ValueSlot::gone();
        };
        // Same wallet the Host `Money` (82) property reads: House+30C through
        // Economy::credits, not the storage-inclusive Available_Money view.
        ValueSlot::i64(i64::from(house.economy().credits()))
    }

    fn read_constant(&self, _target: ReadTarget, name: ConstantName) -> ValueSlot {
        match name {
            ConstantName::RosterSlotFirst => ValueSlot::i64(ROSTER_SLOT_FIRST),
            ConstantName::RosterSlotCount => ValueSlot::i64(ROSTER_SLOT_COUNT),
        }
    }

    fn read_roster_slot(&self, target: ReadTarget, index: u32) -> ValueSlot {
        // Same public passenger-role semantics as the legacy Host Get roster
        // window (properties 300..=427): cargo passengers first in CargoClass
        // list order, then building garrison occupants in vector order.
        // Out-of-range, empty and zero subject slots are Gone, matching the
        // native Host's "absent slot" status; a missing entity is Gone too.
        let Some(entity) = self.entity(target.subject) else {
            return ValueSlot::gone();
        };
        let role = entity.passenger_role();
        let cargo = role.cargo().map(|cargo| cargo.passengers());
        let cargo_len = cargo.map_or(0, |passengers| passengers.len());
        let slot = index as usize;
        let passenger = if slot < cargo_len {
            cargo.and_then(|passengers| passengers.get(slot)).copied()
        } else {
            role.occupants().ids().get(slot - cargo_len).copied()
        };
        match passenger {
            Some(id) if id != 0 => ValueSlot::u64(id),
            Some(_) | None => ValueSlot::gone(),
        }
    }

    fn read_custom(&self, _target: ReadTarget, _custom_id: u32, _arg: &str) -> ValueSlot {
        ValueSlot::unsupported()
    }

    fn read_full_accessor(&self, target: ReadTarget, accessor_id: u32, arg: &str) -> ValueSlot {
        full_accessors::read_full_accessor(self, target, accessor_id, arg)
    }
}

/// Generated fillers re-exported for adapter consumers, so a caller only needs
/// `oreo_ext_readmodel_oreo` plus a `RuleSet`/`Simulation` in scope.
pub mod collect {
    pub use oreo_ext_readmodel::generated::snapshots::{
        collect_anim, collect_anim_batch, collect_art, collect_art_batch, collect_config_section,
        collect_config_section_batch, collect_house, collect_house_batch, collect_map_cell,
        collect_map_cell_batch, collect_object_type, collect_object_type_batch, collect_projectile,
        collect_projectile_batch, collect_super_weapon, collect_super_weapon_batch,
        collect_passenger_roster, collect_passenger_roster_batch, collect_techno,
        collect_techno_batch, collect_transport, collect_transport_batch, collect_warhead,
        collect_warhead_batch, collect_weapon, collect_weapon_batch, fill_anim, fill_art,
        fill_config_section, fill_house, fill_map_cell, fill_object_type, fill_passenger_roster,
        fill_projectile, fill_super_weapon, fill_techno, fill_transport, fill_warhead, fill_weapon,
    };
}

/// A compile-time proof that [`OreoPort`] is usable through the generated
/// adapter's object-safe `EngineReadPort` trait.
#[must_use]
pub fn as_engine_port<'a>(port: &'a OreoPort<'a>) -> &'a dyn EngineReadPort {
    port
}

#[cfg(test)]
mod tests {
    use super::*;
    use oreo_ext_readmodel::generated::source_table::{
        ANIM_FIELD_SOURCES, ART_FIELD_SOURCES, MAP_CELL_FIELD_SOURCES,
        OBJECT_TYPE_FIELD_SOURCES, PASSENGER_ROSTER_FIELD_SOURCES, PROJECTILE_FIELD_SOURCES,
        TECHNO_FIELD_SOURCES, TRANSPORT_FIELD_SOURCES, WARHEAD_FIELD_SOURCES,
        WEAPON_FIELD_SOURCES,
    };
    use oreo_ext_readmodel::generated::snapshots::{
        collect_anim, collect_art, collect_map_cell, collect_object_type,
        collect_passenger_roster, collect_projectile, collect_techno, collect_transport,
        collect_warhead, collect_weapon,
    };
    use oreo_ext_readmodel::provider::{
        AnimField, Conversion, MapCellField, ProjectileField, SlotValue, SourceSpec,
        WarheadField, WeaponField,
    };
    use oreo_ext_readmodel::{HouseId, ObjectId, ReadStatus};
    use vera20k_core::map::resolved_terrain::{test_flat_cell, test_grid};
    use vera20k_core::rules::art_data::ArtRegistry;
    use vera20k_core::rules::ini_parser::IniFile;
    use vera20k_core::sim::ammo::TechnoAmmo;
    use vera20k_core::sim::anim_class::AnimWorldCoord;
    use vera20k_core::sim::cloak_disguise::DisguiseRuntime;
    use vera20k_core::sim::components::AnimClassSpawnDescriptor;
    use vera20k_core::sim::game_entity::GameEntity;
    use vera20k_core::sim::house_state::HouseState;
    use vera20k_core::sim::movement::FacingClass;
    use vera20k_core::sim::passenger::{PassengerCargo, PassengerRole};
    use vera20k_core::sim::projectile::{
        ProjectileCollisionPolicy, ProjectileCoord, ProjectilePayload, ProjectileSpawn,
        ProjectileTarget, ProjectileTrajectory, ProjectileVelocity, ProjectileVisualState,
        TargetExpiryPolicy,
    };

    const RULES_INI: &str = "\
[General]\n\
BaseUnit=AMCV\n\
[VehicleTypes]\n\
0=MTNK\n\
1=NEGV\n\
[MTNK]\n\
Owner=Americans,Russians\n\
Cost=700\n\
Strength=300\n\
Speed=6\n\
Sight=8\n\
TechLevel=2\n\
Points=15\n\
Passengers=7\n\
SizeLimit=10.5\n\
Armor=medium\n\
Turret=yes\n\
Insignificant=yes\n\
DontScore=yes\n\
[NEGV]\n\
Owner=Americans,Russians\n\
Cost=100\n\
Strength=50\n\
Speed=3\n\
Sight=4\n\
TechLevel=-1\n\
Points=0\n\
Passengers=-3\n\
SizeLimit=-2.25\n";

    fn fixture() -> (RuleSet, Simulation, u64, u64) {
        let rules = RuleSet::from_ini(&IniFile::from_str(RULES_INI)).expect("real rules parse");
        let mut sim = Simulation::new();
        sim.intern_rule_type_ids(&rules);
        let americans = sim.interner_mut_for_test().intern("Americans");
        let russians = sim.interner_mut_for_test().intern("Russians");
        sim.houses_mut_for_test()
            .register(HouseState::new(americans, 0, None, true, 5000, 10));
        sim.houses_mut_for_test()
            .register(HouseState::new(russians, 1, None, false, 2500, 10));

        let mut carrier = GameEntity::test_default(1001, "MTNK", "Russians", 6, 6);
        carrier.set_owner_for_test(russians);
        carrier
            .set_type_ref_for_test(sim.interner().get("MTNK").expect("MTNK interned"));
        carrier.health.set_for_test(150);
        carrier.veterancy.set_veteran();
        carrier.body_facing = FacingClass::new(0x4000, 5);
        carrier.barrel_facing = Some(FacingClass::new(0xC000, 5));
        let mut cargo = PassengerCargo::new(7, 10.0);
        cargo.board_forced_chain(&[(501, 1.0), (502, 2.0)]);
        carrier.set_passenger_role_for_test(PassengerRole::transport(cargo));
        let carrier = sim.entities_mut_for_test().insert(carrier);

        let mut rider = GameEntity::test_default(1002, "MTNK", "Russians", 8, 8);
        rider.set_owner_for_test(russians);
        rider
            .set_type_ref_for_test(sim.interner().get("MTNK").expect("MTNK interned"));
        rider.veterancy.set_elite();
        rider.set_passenger_role_for_test(PassengerRole::inside_for_test(4242, false));
        let rider = sim.entities_mut_for_test().insert(rider);
        (rules, sim, carrier, rider)
    }

    #[test]
    fn real_rules_object_type_snapshot_is_fully_present() {
        let rules = RuleSet::from_ini(&IniFile::from_str(RULES_INI)).expect("real rules parse");
        let sim = Simulation::new();
        let port = OreoPort::new(&sim, &rules);
        let adapter = port.adapter();
        let hash = type_name_hash("MTNK");

        let snapshot = collect_object_type(&adapter, hash);
        assert_eq!(snapshot.status, ReadStatus::Present);
        assert_eq!(snapshot.type_name_hash, hash);
        assert_eq!(snapshot.passenger_capacity, 7);
        assert_eq!(snapshot.size_limit, 10.5_f64);
        assert_eq!(snapshot.cost, 700);
        assert_eq!(snapshot.strength, 300);
        assert_eq!(snapshot.speed, 6);
        assert_eq!(snapshot.sight, 8);
        assert_eq!(snapshot.tech_level, 2);
        assert_eq!(snapshot.points, 15);
        assert!(snapshot.insignificant);
        assert!(snapshot.dont_score);
    }

    #[test]
    fn raw_type_slots_carry_integer_bits_and_negative_authored_values() {
        let rules = RuleSet::from_ini(&IniFile::from_str(RULES_INI)).expect("real rules parse");
        let sim = Simulation::new();
        let port = OreoPort::new(&sim, &rules);

        let mtnk = port.read_type_field(ReadTarget::type_hash(type_name_hash("MTNK")), TypeField::SizeLimit);
        assert_eq!(mtnk.status, ReadStatus::Present);
        assert_eq!(mtnk.value, Some(SlotValue::I64(10.5_f64.to_bits() as i64)));
        let converted = port.adapter().read_slot(
            &ReadTarget::type_hash(type_name_hash("MTNK")),
            &OBJECT_TYPE_FIELD_SOURCES[2].source,
        );
        assert_eq!(converted.status, ReadStatus::Present);
        assert_eq!(converted.value, Some(SlotValue::F64(10.5)));

        let negative = collect_object_type(&port.adapter(), type_name_hash("NEGV"));
        assert_eq!(negative.status, ReadStatus::Present);
        assert_eq!(negative.passenger_capacity, -3);
        assert_eq!(negative.size_limit, -2.25);
        assert_eq!(negative.cost, 100);
        assert_eq!(negative.strength, 50);
        assert_eq!(negative.speed, 3);
        assert_eq!(negative.sight, 4);
        assert_eq!(negative.tech_level, -1);
        assert_eq!(negative.points, 0);
        assert!(!negative.insignificant);
        assert!(!negative.dont_score);
    }

    #[test]
    fn unknown_type_hash_is_missing_not_zero_success() {
        let rules = RuleSet::from_ini(&IniFile::from_str(RULES_INI)).expect("real rules parse");
        let sim = Simulation::new();
        let port = OreoPort::new(&sim, &rules);
        let unknown = type_name_hash("NO_SUCH_TYPE");
        assert_eq!(
            port.read_type_field(ReadTarget::type_hash(unknown), TypeField::Cost).status,
            ReadStatus::Missing
        );
        let snapshot = collect_object_type(&port.adapter(), unknown);
        assert_eq!(snapshot.status, ReadStatus::Missing);
        assert_eq!(snapshot.type_name_hash, unknown);
        assert_eq!(snapshot.cost, 0);
    }

    #[test]
    fn constants_and_router_conversions_match_native_roster_abi() {
        let rules = RuleSet::from_ini(&IniFile::from_str(RULES_INI)).expect("real rules parse");
        let sim = Simulation::new();
        let port = OreoPort::new(&sim, &rules);
        let target = ReadTarget::default();
        assert_eq!(
            port.read_constant(target, ConstantName::RosterSlotFirst).value,
            Some(SlotValue::I64(300))
        );
        assert_eq!(
            port.read_constant(target, ConstantName::RosterSlotCount).value,
            Some(SlotValue::I64(128))
        );
        let adapter = port.adapter();
        for (name, expected) in [
            (ConstantName::RosterSlotFirst, 300),
            (ConstantName::RosterSlotCount, 128),
        ] {
            let slot = adapter.read_slot(
                &target,
                &SourceSpec::constant(name, Conversion::NarrowU32),
            );
            assert_eq!(slot.status, ReadStatus::Present);
            assert_eq!(slot.value, Some(SlotValue::U64(expected)));
        }
        assert_eq!(
            port.read_custom(target, 1, "no-handler").status,
            ReadStatus::Unsupported
        );
    }

    #[test]
    fn absent_subject_and_unexported_properties_are_not_fake_values() {
        let rules = RuleSet::from_ini(&IniFile::from_str(RULES_INI)).expect("real rules parse");
        let sim = Simulation::new();
        let port = OreoPort::new(&sim, &rules);
        let subject = ReadTarget::subject(0xDEAD_BEEF);
        assert_eq!(
            port.read_reader_property(subject, 3).status,
            ReadStatus::Gone
        );
        // The generic host_get export checks the subject before the property:
        // DoorOpen (36) and unknown ids on an absent subject report Gone, never
        // a value. Unknown/unserved ids on a live subject stay Unsupported (the
        // generic export test below covers the negative list).
        assert_eq!(
            port.read_reader_property(subject, 36).status,
            ReadStatus::Gone
        );
        assert_eq!(
            port.read_reader_property(subject, 999).status,
            ReadStatus::Gone
        );
        assert_eq!(
            port.read_house_credits(ReadTarget::house(0)).status,
            ReadStatus::InvalidArgument
        );
        assert_eq!(
            port.read_art_presence(
                ReadTarget::type_hash(type_name_hash("MTNK")),
                ArtField::Cameo
            )
            .status,
            ReadStatus::Missing
        );
    }

    #[test]
    fn real_techno_and_transport_fields_are_read_through_the_adapter() {
        let (rules, sim, carrier, rider) = fixture();
        let port = OreoPort::new(&sim, &rules);
        let adapter = port.adapter();
        let target = ReadTarget::subject(carrier);
        let field = |index: usize| {
            adapter.read_slot(&target, &TECHNO_FIELD_SOURCES[index].source)
        };

        assert_eq!(field(1).to_u64(), Ok(type_name_hash("MTNK")));
        let russian_index = sim
            .houses()
            .index_of(sim.interner().get("Russians").expect("Russians interned"))
            .expect("Russians registered");
        assert_eq!(russian_index, 1);
        assert_eq!(field(2).to_u64(), Ok(house_reference(russian_index)));
        assert_eq!(field(3).to_u8(), Ok(1), "Vehicle category code");
        assert_eq!(field(4).to_i32(), Ok(150), "Health");
        assert_eq!(field(5).to_i32(), Ok(300), "Strength from type");
        assert_eq!(field(6).to_i64(), Ok(50), "HealthPercent 150*100/300");
        assert_eq!(field(7).to_i64(), Ok(100), "veteran ExperiencePercent");
        assert_eq!(field(8).to_i64(), Ok(0), "Storage has no bales");
        assert_eq!(field(9).to_u64(), Ok(0), "not inside a transport");
        assert_eq!(field(10).to_u32(), Ok(2), "two cargo passengers");
        assert_eq!(field(11).to_u32(), Ok(4), "Passengers 7 - Size 3");
        assert_eq!(field(12).to_i32(), Ok(7), "authored Passengers");
        assert_eq!(field(13).to_f64(), Ok(10.5), "SizeLimit binary64");
        assert_eq!(field(14).to_u8(), Ok(4), "Armor=medium index");
        assert_eq!(field(15).to_u8(), Ok(0x40), "body facing high byte");
        assert_eq!(field(16).to_u8(), Ok(0xC0), "barrel facing high byte");
        assert_eq!(field(17).to_bool(), Ok(true), "Insignificant=yes");
        assert_eq!(field(18).to_bool(), Ok(true), "DontScore=yes");
        assert_eq!(field(19).to_bool(), Ok(false), "no cloak runtime");

        // DoorOpen (36) is now served by the generic engine export: this
        // passenger-capable unit has a closed door, so it is Present false.
        // Animating (37) stays Unsupported for a non-structure.
        assert_eq!(field(20).status, ReadStatus::Present, "DoorOpen (36)");
        assert_eq!(field(20).to_bool(), Ok(false), "closed door");
        assert_eq!(field(21).status, ReadStatus::Unsupported, "Animating on a vehicle");
        // Optional per-field statuses let the real Techno snapshot succeed on its
        // required fields without hiding the unsupported optional reads.
        let techno = collect_techno(&adapter, ObjectId(carrier));
        assert_eq!(techno.status, ReadStatus::Present);
        assert_eq!(techno.subject, ObjectId(carrier));
        assert_eq!(techno.type_name_hash, type_name_hash("MTNK"));
        assert_eq!(techno.owner, HouseId(house_reference(russian_index)));
        assert_eq!(techno.category, 1, "Vehicle category code");
        assert_eq!(techno.health, 150);
        assert_eq!(techno.strength, 300);
        assert_eq!(techno.health_percent, 50);
        assert_eq!(techno.experience_percent, 100);
        assert_eq!(techno.storage, 0);
        assert_eq!(techno.transport_subject, ObjectId(0));
        assert_eq!(techno.passenger_count, 2);
        assert_eq!(techno.transport_space_left, 4);
        assert_eq!(techno.passenger_capacity, 7);
        assert_eq!(techno.size_limit, 10.5);
        assert_eq!(techno.armor_type, 4);
        assert_eq!(techno.facing, 0x40);
        assert_eq!(techno.turret_facing, 0xC0);
        assert_eq!(techno.turret_facing_status, ReadStatus::Present);
        assert!(techno.insignificant);
        assert!(techno.dont_score);
        assert!(!techno.cloaked);
        assert!(!techno.door_open);
        assert_eq!(techno.door_open_status, ReadStatus::Present, "DoorOpen served generically");
        assert!(!techno.animating);
        assert_eq!(techno.animating_status, ReadStatus::Unsupported);
        // Scalar fields migrated from legacy Host Get / Reader semantics.
        let mtnk_handle = sim
            .interner()
            .type_handle(sim.interner().get("MTNK").expect("MTNK interned"), &rules)
            .expect("MTNK rule handle");
        assert_eq!(techno.type_reference, techno_type_reference(mtnk_handle.0));
        assert_eq!(techno.x, 6 * 256 + 128, "Host X = rx*256 + sub_x");
        assert_eq!(techno.y, 6 * 256 + 128, "Host Y = ry*256 + sub_y");
        assert_eq!(techno.z, 0, "no exact Z retained is a Present zero");
        assert_eq!(
            techno.cell_reference,
            (2_i64 << 48) | (6 << 16) | 6,
            "packed cell reference"
        );
        assert_eq!(techno.target_reference, 0, "no attack target");
        assert_eq!(
            techno.mission,
            MissionType::Sleep,
            "unknown raw no-mission selector -1 is never cast; the optional field keeps its default"
        );
        assert_eq!(techno.mission_status, ReadStatus::InvalidArgument);
        assert_eq!(techno.rank, VeterancyRank::Veteran, "veteran rank value");
        assert_eq!(techno.rank_status, ReadStatus::Present);
        assert_eq!(techno.ammo, 0, "no ammo store is a Present zero");
        assert_eq!(techno.disguise_type_reference, 0, "undisguised");
        assert_eq!(techno.disguise_type_reference_status, ReadStatus::Present);
        assert_eq!(techno.disguise_owner, HouseId(0), "undisguised owner ref 0");
        for (property, expected) in [
            (0, techno.type_reference),
            (6, techno.x),
            (7, techno.y),
            (8, techno.z),
            (9, techno.cell_reference),
            (12, -1_i64),
            (13, techno.target_reference),
            (14, 100_i64),
            (16, techno.ammo),
        ] {
            assert_eq!(
                port.read_reader_property(target, property).value,
                Some(SlotValue::I64(expected)),
                "reader {property} raw slot"
            );
        }
        assert_eq!(
            port.read_reader_property(target, 23).value,
            Some(SlotValue::U64(0))
        );
        assert_eq!(
            port.read_reader_property(target, 24).value,
            Some(SlotValue::U64(0))
        );

        let transport = collect_transport(&adapter, ObjectId(carrier));
        assert_eq!(transport.status, ReadStatus::Present);
        assert_eq!(transport.subject, ObjectId(carrier));
        assert_eq!(transport.passenger_count, 2);
        assert_eq!(transport.capacity, 7);
        assert_eq!(transport.space_left, 4);
        assert_eq!(transport.roster_slot_first, 300);
        assert_eq!(transport.roster_slot_count, 128);

        // Rider: elite, carried by subject 4242; carries nothing itself.
        let rider_target = ReadTarget::subject(rider);
        let rider_field = |index: usize| {
            adapter.read_slot(&rider_target, &TECHNO_FIELD_SOURCES[index].source)
        };
        assert_eq!(rider_field(7).to_i64(), Ok(200), "elite ExperiencePercent");
        assert_eq!(rider_field(31).to_i64(), Ok(200), "elite Rank value");
        assert_eq!(rider_field(9).to_u64(), Ok(4242), "inside transport id");
        assert_eq!(rider_field(10).to_u32(), Ok(0));
        assert_eq!(rider_field(11).to_u32(), Ok(0));
        assert_eq!(
            port.read_reader_property(rider_target, 18).value,
            Some(SlotValue::U64(4242))
        );
        // The transport source table is routed through the same fields.
        assert_eq!(
            adapter
                .read_slot(&rider_target, &TRANSPORT_FIELD_SOURCES[1].source)
                .to_u32(),
            Ok(0)
        );
    }

    #[test]
    fn real_passenger_roster_reads_cargo_then_garrison_through_public_role_apis() {
        let (rules, mut sim, carrier, _rider) = fixture();
        // Carrier: two cargo passengers followed by four garrison occupant
        // entries, including a zero subject between real occupants.
        {
            let cargo = sim
                .entities_mut_for_test()
                .get_mut_for_test(carrier)
                .expect("fixture carrier")
                .passenger_role()
                .cargo()
                .expect("fixture cargo")
                .clone();
            let mut role = PassengerRole::transport(cargo);
            role.set_occupants_for_test(vec![701, 702, 0, 703], -1);
            sim.entities_mut_for_test()
                .get_mut_for_test(carrier)
                .expect("fixture carrier")
                .set_passenger_role_for_test(role);
        }
        // Real structure with a garrison-only role (empty cargo).
        let mut building = GameEntity::test_default_of_category(
            1005,
            "MTNK",
            "Russians",
            14,
            14,
            EntityCategory::Structure,
        );
        let russians = sim.interner().get("Russians").expect("Russians interned");
        building.set_owner_for_test(russians);
        building.set_type_ref_for_test(sim.interner().get("MTNK").expect("MTNK interned"));
        let mut garrison_role = PassengerRole::transport(PassengerCargo::new(0, 0.0));
        garrison_role.set_occupants_for_test(vec![801, 802], -1);
        building.set_passenger_role_for_test(garrison_role);
        let building = sim.entities_mut_for_test().insert(building);

        let port = OreoPort::new(&sim, &rules);
        let adapter = port.adapter();
        let target = ReadTarget::subject(carrier);

        // The bounded list source resolves each slot through the public
        // passenger role (the same cargo-then-garrison order as Host Get).
        assert_eq!(
            adapter
                .read_roster_slot(&target, &PASSENGER_ROSTER_FIELD_SOURCES[4].source, 0)
                .value,
            Some(SlotValue::U64(501))
        );
        assert_eq!(
            adapter
                .read_roster_slot(&target, &PASSENGER_ROSTER_FIELD_SOURCES[4].source, 2)
                .value,
            Some(SlotValue::U64(701))
        );
        assert_eq!(
            adapter
                .read_roster_slot(&target, &PASSENGER_ROSTER_FIELD_SOURCES[4].source, 4)
                .status,
            ReadStatus::Gone,
            "zero subject occupant is an absent slot"
        );
        assert_eq!(
            adapter
                .read_roster_slot(&target, &PASSENGER_ROSTER_FIELD_SOURCES[4].source, 5)
                .value,
            Some(SlotValue::U64(703))
        );
        assert_eq!(
            port.read_roster_slot(target, 6).status,
            ReadStatus::Gone,
            "past the passenger count is an absent slot"
        );
        assert_eq!(port.read_roster_slot(target, 127).status, ReadStatus::Gone);
        assert_eq!(
            port.read_roster_slot(ReadTarget::subject(999_999), 0),
            ValueSlot::gone(),
            "missing carrier subject is Gone"
        );

        let roster = collect_passenger_roster(&adapter, ObjectId(carrier));
        assert_eq!(roster.status, ReadStatus::Present);
        assert_eq!(roster.subject, ObjectId(carrier));
        assert_eq!((roster.slot_first, roster.slot_count), (300, 128));
        assert_eq!(roster.passenger_count, 6, "2 cargo + 4 occupant entries (including zero)");
        assert_eq!(
            &roster.passenger_subjects[..7],
            &[
                ObjectId(501),
                ObjectId(502),
                ObjectId(701),
                ObjectId(702),
                ObjectId(0),
                ObjectId(703),
                ObjectId(0),
            ]
        );
        assert_eq!(
            &roster.passenger_subject_statuses[..7],
            &[
                ReadStatus::Present,
                ReadStatus::Present,
                ReadStatus::Present,
                ReadStatus::Present,
                ReadStatus::Gone,
                ReadStatus::Present,
                ReadStatus::Missing,
            ]
        );
        assert!(roster.passenger_subject_statuses[7..].iter().all(|status| *status == ReadStatus::Missing));

        // Garrison-only structure: occupants follow an empty cargo hold.
        let structure_roster = collect_passenger_roster(&adapter, ObjectId(building));
        assert_eq!(structure_roster.status, ReadStatus::Present);
        assert_eq!(structure_roster.passenger_count, 2);
        assert_eq!(
            &structure_roster.passenger_subjects[..2],
            &[ObjectId(801), ObjectId(802)]
        );
        assert_eq!(
            &structure_roster.passenger_subject_statuses[..3],
            &[ReadStatus::Present, ReadStatus::Present, ReadStatus::Missing]
        );

        // Cargo-only fixture (two passengers) still resolves the occupied prefix.
        let (rules, sim, cargo_only, _rider) = fixture();
        let cargo_port = OreoPort::new(&sim, &rules);
        let cargo_roster = collect_passenger_roster(&cargo_port.adapter(), ObjectId(cargo_only));
        assert_eq!(cargo_roster.status, ReadStatus::Present);
        assert_eq!(cargo_roster.passenger_count, 2);
        assert_eq!(
            &cargo_roster.passenger_subjects[..2],
            &[ObjectId(501), ObjectId(502)]
        );
        assert!(cargo_roster.passenger_subject_statuses[2..].iter().all(|status| *status == ReadStatus::Missing));
        assert_eq!(cargo_port.read_roster_slot(ReadTarget::subject(cargo_only), 2), ValueSlot::gone());
    }

    #[test]
    fn real_techno_optional_statuses_follow_reader_semantics_for_variants() {
        let (rules, mut sim, carrier, rider) = fixture();
        let russians = sim.interner().get("Russians").expect("Russians interned");

        // NEGV authors no Turret= and is not a structure: Reader 28 and 37 are
        // both Unsupported, never successful zero/false.
        let mut negv = GameEntity::test_default(1003, "NEGV", "Russians", 10, 10);
        negv.set_owner_for_test(russians);
        negv.set_type_ref_for_test(sim.interner().get("NEGV").expect("NEGV interned"));
        let negv = sim.entities_mut_for_test().insert(negv);

        // A structure has a working-body state, so Reader 37 is Present. Its
        // default test body is not Active, so the supported value is false.
        let mut structure = GameEntity::test_default_of_category(
            1004,
            "MTNK",
            "Russians",
            12,
            12,
            EntityCategory::Structure,
        );
        structure.set_owner_for_test(russians);
        structure.set_type_ref_for_test(sim.interner().get("MTNK").expect("MTNK interned"));
        let structure = sim.entities_mut_for_test().insert(structure);

        let port = OreoPort::new(&sim, &rules);
        let adapter = port.adapter();
        assert_eq!(
            port.read_reader_property(ReadTarget::subject(negv), 28).status,
            ReadStatus::Unsupported,
            "TurretFacing without a turret"
        );
        assert_eq!(
            port.read_reader_property(ReadTarget::subject(negv), 37).status,
            ReadStatus::Unsupported,
            "Animating on a non-structure"
        );
        assert_eq!(
            port.read_reader_property(ReadTarget::subject(structure), 37).status,
            ReadStatus::Present,
            "Animating is defined for structures"
        );

        // Turreted vehicle with a barrel facing: TurretFacing is Present; the
        // other two optional fields are explicitly Unsupported.
        let techno = collect_techno(&adapter, ObjectId(carrier));
        assert_eq!(techno.status, ReadStatus::Present);
        assert_eq!(techno.health, 150);
        assert_eq!(techno.turret_facing, 0xC0);
        assert_eq!(techno.turret_facing_status, ReadStatus::Present);
        assert_eq!(techno.door_open, false);
        assert_eq!(techno.door_open_status, ReadStatus::Present, "Passenger-capable unit has a door");
        assert_eq!(techno.animating_status, ReadStatus::Unsupported);

        // Turreted vehicle without a barrel facing: required fields still
        // Present, TurretFacing explicitly Unsupported with default 0. The
        // MTNK type is passenger-capable even while carried, so the generic
        // host_get DoorOpen read is Present false; Animating stays Unsupported
        // for a non-structure.
        let rider_snapshot = collect_techno(&adapter, ObjectId(rider));
        assert_eq!(rider_snapshot.status, ReadStatus::Present);
        assert_eq!(rider_snapshot.health, 100);
        assert_eq!(rider_snapshot.strength, 300);
        assert_eq!(rider_snapshot.experience_percent, 200);
        assert_eq!(rider_snapshot.transport_subject, ObjectId(4242));
        assert_eq!(rider_snapshot.turret_facing, 0);
        assert_eq!(rider_snapshot.turret_facing_status, ReadStatus::Unsupported);
        assert_eq!(rider_snapshot.door_open, false);
        assert_eq!(rider_snapshot.door_open_status, ReadStatus::Present);
        assert_eq!(rider_snapshot.animating_status, ReadStatus::Unsupported);

        // Non-turret vehicle: all required fields Present; all three optional
        // reads are Unsupported with default values, never fake successes.
        let negv_snapshot = collect_techno(&adapter, ObjectId(negv));
        assert_eq!(negv_snapshot.status, ReadStatus::Present);
        assert_eq!(negv_snapshot.type_name_hash, type_name_hash("NEGV"));
        assert_eq!(negv_snapshot.health, 100);
        assert_eq!(negv_snapshot.strength, 50);
        assert_eq!(negv_snapshot.health_percent, 200);
        assert_eq!(negv_snapshot.armor_type, 0, "NEGV authors no Armor= override");
        assert_eq!(negv_snapshot.facing, 0);
        assert_eq!(negv_snapshot.turret_facing, 0);
        assert_eq!(negv_snapshot.turret_facing_status, ReadStatus::Unsupported);
        assert_eq!(negv_snapshot.door_open, false);
        assert_eq!(negv_snapshot.door_open_status, ReadStatus::Unsupported);
        assert_eq!(negv_snapshot.animating, false);
        assert_eq!(negv_snapshot.animating_status, ReadStatus::Unsupported);

        // Structure: Animating is Present (false for the default non-active
        // body); TurretFacing is Present because the type has a turret and a
        // structure reports its body facing; DoorOpen stays Unsupported.
        let structure_snapshot = collect_techno(&adapter, ObjectId(structure));
        assert_eq!(structure_snapshot.status, ReadStatus::Present);
        assert_eq!(structure_snapshot.health, 100);
        assert_eq!(structure_snapshot.strength, 300);
        assert_eq!(structure_snapshot.animating, false);
        assert_eq!(structure_snapshot.animating_status, ReadStatus::Present);
        assert_eq!(structure_snapshot.turret_facing, 0);
        assert_eq!(structure_snapshot.turret_facing_status, ReadStatus::Present);
        assert_eq!(structure_snapshot.door_open, false);
        assert_eq!(structure_snapshot.door_open_status, ReadStatus::Unsupported);
    }

    #[test]
    fn real_techno_scalar_fields_cover_targets_ammo_disguise_and_exact_z() {
        let (rules, mut sim, _carrier, _rider) = fixture();
        let russians = sim.interner().get("Russians").expect("Russians interned");
        let americans = sim.interner().get("Americans").expect("Americans interned");
        let negv_type = sim.interner().get("NEGV").expect("NEGV interned");
        let mtnk_type = sim.interner().get("MTNK").expect("MTNK interned");
        let mtnk_ref = techno_type_reference(
            sim.interner()
                .type_handle(mtnk_type, &rules)
                .expect("MTNK rule handle")
                .0,
        );
        let negv_ref = techno_type_reference(
            sim.interner()
                .type_handle(negv_type, &rules)
                .expect("NEGV rule handle")
                .0,
        );

        // Entity target, positive ammo, retained negative exact Z and a
        // non-center cell: X/Y are leptons, not cell indices.
        let mut attacker = GameEntity::test_default(2001, "MTNK", "Russians", 2, 3);
        attacker.set_owner_for_test(russians);
        attacker.set_type_ref_for_test(mtnk_type);
        attacker.attack_target.set_for_test(Some(TargetKind::Entity(501)));
        attacker.install_ammo_for_test(Some(TechnoAmmo::new(20)));
        attacker.position.set_exact_z_leptons_for_test(Some(-321));
        let attacker = sim.entities_mut_for_test().insert(attacker);

        // Cell target, negative native ammo count preserved, no exact Z -> 0.
        let mut sheller = GameEntity::test_default(2002, "MTNK", "Russians", 4, 5);
        sheller.set_owner_for_test(russians);
        sheller.set_type_ref_for_test(mtnk_type);
        sheller.attack_target.set_for_test(Some(TargetKind::Cell(12, 34)));
        sheller.install_ammo_for_test(Some(TechnoAmmo::new(-3)));
        let sheller = sim.entities_mut_for_test().insert(sheller);

        // Disguised as NEGV under house Americans.
        let mut spy = GameEntity::test_default(2003, "MTNK", "Russians", 7, 8);
        spy.set_owner_for_test(russians);
        spy.set_type_ref_for_test(mtnk_type);
        spy.seldom
            .disguise
            .get_or_insert_with(|| DisguiseRuntime::new(0))
            .acquire(0, Some(negv_type), Some(americans));
        let spy = sim.entities_mut_for_test().insert(spy);

        // Disguised with no resolvable disguise type (for example a Mirage
        // disguised as terrain): Reader 23 is Unsupported while the owner
        // stays Present and the aggregate snapshot still succeeds.
        let mut terrain_disguise = GameEntity::test_default(2004, "MTNK", "Russians", 9, 10);
        terrain_disguise.set_owner_for_test(russians);
        terrain_disguise.set_type_ref_for_test(mtnk_type);
        terrain_disguise
            .seldom
            .disguise
            .get_or_insert_with(|| DisguiseRuntime::new(0))
            .acquire(0, None, Some(americans));
        let terrain_disguise = sim.entities_mut_for_test().insert(terrain_disguise);

        // Disguised type with no house: DisguiseOwner reports a Present 0.
        let mut houseless_disguise = GameEntity::test_default(2005, "MTNK", "Russians", 11, 12);
        houseless_disguise.set_owner_for_test(russians);
        houseless_disguise.set_type_ref_for_test(mtnk_type);
        houseless_disguise
            .seldom
            .disguise
            .get_or_insert_with(|| DisguiseRuntime::new(0))
            .acquire(0, Some(negv_type), None);
        let houseless_disguise = sim.entities_mut_for_test().insert(houseless_disguise);

        let port = OreoPort::new(&sim, &rules);
        let adapter = port.adapter();

        let a = collect_techno(&adapter, ObjectId(attacker));
        assert_eq!(a.status, ReadStatus::Present);
        assert_eq!((a.x, a.y), (2 * 256 + 128, 3 * 256 + 128));
        assert_eq!(a.z, -321, "retained exact Z is signed leptons");
        assert_eq!(a.cell_reference, (2_i64 << 48) | (2 << 16) | 3);
        assert_eq!(a.target_reference, 501, "entity target is the subject id");
        assert_eq!(a.ammo, 20);
        assert_eq!(a.mission, MissionType::Sleep, "unknown raw selector falls back to the default value");
        assert_eq!(a.mission_status, ReadStatus::InvalidArgument);
        assert_eq!(a.rank, VeterancyRank::Rookie, "default rookie rank value");
        assert_eq!(a.rank_status, ReadStatus::Present);
        assert_eq!(a.type_reference, mtnk_ref);
        assert_eq!(a.disguise_type_reference, 0);
        assert_eq!(a.disguise_type_reference_status, ReadStatus::Present);
        assert_eq!(a.disguise_owner, HouseId(0));

        let s = collect_techno(&adapter, ObjectId(sheller));
        assert_eq!(s.status, ReadStatus::Present);
        assert_eq!((s.x, s.y, s.z), (4 * 256 + 128, 5 * 256 + 128, 0));
        assert_eq!(
            s.target_reference,
            (2_i64 << 48) | (12 << 16) | 34,
            "cell target is a packed cell reference"
        );
        assert_eq!(s.ammo, -3, "negative native ammo count preserved");

        let d = collect_techno(&adapter, ObjectId(spy));
        assert_eq!(d.status, ReadStatus::Present);
        assert_eq!(d.disguise_type_reference, negv_ref as u64);
        assert_eq!(d.disguise_type_reference_status, ReadStatus::Present);
        assert_eq!(
            d.disguise_owner,
            HouseId(house_reference(0)),
            "Americans is registration index 0"
        );
        assert_eq!(
            port.read_reader_property(ReadTarget::subject(spy), 23).value,
            Some(SlotValue::U64(negv_ref as u64))
        );
        assert_eq!(
            port.read_reader_property(ReadTarget::subject(spy), 24).value,
            Some(SlotValue::U64(house_reference(0)))
        );

        let u = collect_techno(&adapter, ObjectId(terrain_disguise));
        assert_eq!(u.status, ReadStatus::Present, "optional 23 failure stays local");
        assert_eq!(u.disguise_type_reference, 0, "default, never a successful zero");
        assert_eq!(u.disguise_type_reference_status, ReadStatus::Unsupported);
        assert_eq!(u.disguise_owner, HouseId(house_reference(0)));
        assert_eq!(
            port.read_reader_property(ReadTarget::subject(terrain_disguise), 23).status,
            ReadStatus::Unsupported
        );

        let h = collect_techno(&adapter, ObjectId(houseless_disguise));
        assert_eq!(h.status, ReadStatus::Present);
        assert_eq!(h.disguise_type_reference, negv_ref as u64);
        assert_eq!(h.disguise_type_reference_status, ReadStatus::Present);
        assert_eq!(h.disguise_owner, HouseId(0));
    }

    #[test]
    fn real_house_credits_match_the_authoritative_wallet() {
        let (rules, sim, _carrier, _rider) = fixture();
        let port = OreoPort::new(&sim, &rules);
        // Native house handle form, which Owner (reader 1) emits.
        let russian_handle = house_reference(1);
        assert_eq!(
            port.read_house_credits(ReadTarget::house(russian_handle)).value,
            Some(SlotValue::I64(2500))
        );
        assert_eq!(
            port.read_house_credits(ReadTarget::house(house_reference(0))).value,
            Some(SlotValue::I64(5000))
        );
        // Plain registration index form is accepted by the adapter boundary.
        assert_eq!(
            port.read_house_credits(ReadTarget::house(1)).value,
            Some(SlotValue::I64(2500))
        );
        assert_eq!(
            port.read_house_credits(ReadTarget::house(house_reference(7))).status,
            ReadStatus::Gone
        );
        let snapshot = oreo_ext_readmodel::generated::snapshots::collect_house(
            &port.adapter(),
            HouseId(russian_handle),
        );
        assert_eq!(snapshot.status, ReadStatus::Present);
        assert_eq!(snapshot.credits, 2500);
        assert_eq!(snapshot.house_id, HouseId(russian_handle));
    }

    #[test]
    fn real_art_cameo_family_presence_is_read_from_bound_art() {
        let art_ini = "\
[MTNK]\n\
Cameo=MTNKCAME\n\
AltCameo=MTNKALT\n\
CameoPCX=mtnkcame.pcx\n\
AltCameoPCX=mtnkalt.pcx\n\
CameoPicture=mtnkcame.png\n\
AltCameoPicture=mtnkalt.png\n\
[NEGV]\n\
Cameo=onlycameo\n";
        // Public integration route: parse real rules, parse the real ART INI
        // registry, then bind it to the ruleset. from_ini alone leaves ART empty.
        let mut rules = RuleSet::from_ini(&IniFile::from_str(RULES_INI)).expect("real rules parse");
        rules.install_art_data(vera20k_core::rules::art_data::ArtRegistry::from_ini(
            &IniFile::from_str(art_ini),
        ));
        let sim = Simulation::new();
        let port = OreoPort::new(&sim, &rules);
        let adapter = port.adapter();
        let hash = type_name_hash("MTNK");
        for (index, expected) in [true, true, true, true, true, true].into_iter().enumerate() {
            // ART field 0 is the target identity; cameo flags start at field 1.
            let slot = adapter
                .read_slot(&ReadTarget::type_hash(hash), &ART_FIELD_SOURCES[index + 1].source);
            assert_eq!(slot.to_bool(), Ok(expected), "MTNK art field {index}");
        }
        let snapshot = collect_art(&adapter, hash);
        assert_eq!(snapshot.status, ReadStatus::Present);
        assert!(snapshot.has_cameo && snapshot.has_alt_cameo);
        assert!(snapshot.has_cameo_pcx && snapshot.has_alt_cameo_pcx);
        assert!(snapshot.has_cameo_picture && snapshot.has_alt_cameo_picture);

        let negv = collect_art(&adapter, type_name_hash("NEGV"));
        assert_eq!(negv.status, ReadStatus::Present);
        assert!(negv.has_cameo);
        assert!(!negv.has_alt_cameo);
        assert!(!negv.has_cameo_pcx && !negv.has_alt_cameo_pcx);
        assert!(!negv.has_cameo_picture && !negv.has_alt_cameo_picture);
    }

    #[test]
    fn engine_port_is_object_safe_and_callable_through_the_adapter() {
        let rules = RuleSet::from_ini(&IniFile::from_str(RULES_INI)).expect("real rules parse");
        let sim = Simulation::new();
        let port = OreoPort::new(&sim, &rules);
        let dynamic: &dyn EngineReadPort = as_engine_port(&port);
        assert_eq!(
            dynamic.read_constant(ReadTarget::default(), ConstantName::RosterSlotFirst).value,
            Some(SlotValue::I64(300))
        );
    }

    // Real resolved weapon/warhead fixture: one type's Primary/Secondary names
    // both weapons; [Warheads] registers AP and SA; InvisibleLow declares ROT=1
    // so the ballistic postpass keeps ReadSpeed's value for Speed=40.
    const COMBAT_RULES_INI: &str = "\
[VehicleTypes]\n\
0=MTNK\n\
[MTNK]\n\
Owner=Americans,Russians\n\
Cost=700\n\
Strength=300\n\
Speed=6\n\
Sight=8\n\
Primary=105mm\n\
Secondary=M60\n\
[105mm]\n\
Damage=65\n\
ROF=50\n\
Range=5.75\n\
Speed=40\n\
Projectile=InvisibleLow\n\
Warhead=AP\n\
Burst=2\n\
MinimumRange=1.5\n\
AmbientDamage=7\n\
RadLevel=100\n\
NoMoneyNoTalk=-500\n\
DontNeedMoney=yes\n\
[M60]\n\
Damage=25\n\
ROF=20\n\
Range=5\n\
Warhead=SA\n\
[InvisibleLow]\n\
ROT=1\n\
[Warheads]\n\
0=AP\n\
1=SA\n\
[AP]\n\
Verses=100%,100%,90%,75%,75%,75%,60%,30%,20%,0%,0%\n\
CellSpread=2.5\n\
CellInset=0.5\n\
PercentAtMax=0.25\n\
InfDeath=4\n\
Wall=yes\n\
Wood=yes\n\
Fire=yes\n\
Rocker=yes\n\
DirectRocker=yes\n\
PenetratesBunker=yes\n\
ProneDamage=0.5\n\
[SA]\n\
Verses=100%,100%,100%,90%,70%,25%,100%,25%,25%,0%,0%\n\
CellSpread=0\n\
Conventional=yes\n";

    #[test]
    fn real_weapon_fields_are_read_from_resolved_rules() {
        let rules = RuleSet::from_ini(&IniFile::from_str(COMBAT_RULES_INI))
            .expect("real combat rules parse");
        let sim = Simulation::new();
        let port = OreoPort::new(&sim, &rules);
        let adapter = port.adapter();

        let hash = type_name_hash("105mm");
        let weapon = collect_weapon(&adapter, hash);
        assert_eq!(weapon.status, ReadStatus::Present);
        assert_eq!(weapon.type_name_hash, hash);
        assert_eq!(weapon.damage, 65, "authored Damage=65");
        assert_eq!(weapon.range, 1472, "Range=5.75 cells resolves to leptons");
        assert_eq!(weapon.rof, 50, "ROF=50 frames");
        assert_eq!(weapon.burst, 2, "Burst=2");
        assert_eq!(weapon.speed, 102, "Speed=40 reads 102 leptons/frame with ROT=1");
        assert_eq!(weapon.minimum_range, 384, "MinimumRange=1.5 cells in leptons");
        assert_eq!(weapon.ambient_damage, 7);
        assert_eq!(weapon.rad_level, 100);
        assert_eq!(weapon.no_money_no_talk, -500, "signed Kratos threshold preserved");
        assert!(weapon.dont_need_money, "Kratos DontNeedMoney=yes");
        assert_eq!(weapon.warhead_name_hash, type_name_hash("AP"));
        assert_eq!(weapon.projectile_name_hash, type_name_hash("InvisibleLow"));

        // The values come from the public resolved RuleSet view, not defaults.
        let resolved = rules.weapon("105mm").expect("105mm allocated");
        assert_eq!((resolved.damage, resolved.range_leptons, resolved.rof), (65, 1472, 50));
        assert_eq!(resolved.range_leptons, weapon.range);
        assert_eq!(rules.weapon_warhead(resolved).map(|w| w.id.as_str()), Some("AP"));
        assert_eq!(rules.weapon_projectile(resolved).map(|p| p.id.as_str()), Some("InvisibleLow"));

        // The generated descriptor table routes the same resolved values
        // through the adapter's conversion for each source kind.
        assert_eq!(
            adapter
                .read_slot(&ReadTarget::type_hash(hash), &WEAPON_FIELD_SOURCES[2].source)
                .to_i32(),
            Ok(1472)
        );
        assert_eq!(
            adapter
                .read_slot(&ReadTarget::type_hash(hash), &WEAPON_FIELD_SOURCES[10].source)
                .to_u64(),
            Ok(type_name_hash("AP"))
        );

        // M60 authors no Projectile= and no Speed=: the resolved reference is
        // the documented Present 0, while all other authored values are real.
        let m60 = collect_weapon(&adapter, type_name_hash("M60"));
        assert_eq!(m60.status, ReadStatus::Present);
        assert_eq!(m60.type_name_hash, type_name_hash("M60"));
        assert_eq!((m60.damage, m60.range, m60.rof, m60.burst), (25, 1280, 20, 1));
        assert_eq!(m60.minimum_range, 0);
        assert_eq!(m60.ambient_damage, 0);
        assert_eq!(m60.rad_level, 0);
        assert_eq!(m60.warhead_name_hash, type_name_hash("SA"));
        assert_eq!(m60.projectile_name_hash, 0, "no resolved projectile is a documented zero");
        assert_eq!(m60.no_money_no_talk, 0);
        assert!(!m60.dont_need_money);
        assert_eq!(port.read_weapon_field(ReadTarget::type_hash(type_name_hash("M60")), WeaponField::ProjectileNameHash).value, Some(SlotValue::U64(0)));

        // Unknown weapon type hash is Missing, never a zero-valued success.
        let unknown = type_name_hash("NO_SUCH_WEAPON");
        assert_eq!(
            port.read_weapon_field(ReadTarget::type_hash(unknown), WeaponField::Damage).status,
            ReadStatus::Missing
        );
        let missing = collect_weapon(&adapter, unknown);
        assert_eq!(missing.status, ReadStatus::Missing);
        assert_eq!(missing.type_name_hash, unknown);
        assert_eq!((missing.damage, missing.range, missing.rof, missing.burst), (0, 0, 0, 0));
    }

    #[test]
    fn real_warhead_fields_are_read_from_resolved_rules() {
        let rules = RuleSet::from_ini(&IniFile::from_str(COMBAT_RULES_INI))
            .expect("real combat rules parse");
        let sim = Simulation::new();
        let port = OreoPort::new(&sim, &rules);
        let adapter = port.adapter();

        let hash = type_name_hash("AP");
        let ap = collect_warhead(&adapter, hash);
        assert_eq!(ap.status, ReadStatus::Present);
        assert_eq!(ap.type_name_hash, hash);
        assert_eq!(ap.cell_spread, 2.5);
        assert_eq!(ap.cell_inset, 0.5);
        assert_eq!(ap.percent_at_max, 0.25);
        assert_eq!(ap.prone_damage, 0.5);
        assert_eq!(ap.inf_death, 4);
        assert!(ap.wall, "Wall=yes");
        assert!(ap.wood, "Wood=yes");
        assert!(ap.fire, "Fire=yes");
        assert!(ap.rocker, "Rocker=yes");
        assert!(ap.direct_rocker, "DirectRocker=yes");
        assert!(ap.penetrates_bunker, "PenetratesBunker=yes");

        // Cross-check against the public resolved WarheadType fields; Verses=
        // is processed into the public array but is deliberately not a scalar
        // ReadModel field.
        let resolved = rules.warhead("AP").expect("AP registered");
        assert_eq!(resolved.cell_spread_f64, ap.cell_spread);
        assert_eq!(f64::from(resolved.cell_inset_f32), ap.cell_inset);
        assert_eq!(resolved.percent_at_max_f64, ap.percent_at_max);
        assert_eq!(resolved.inf_death, ap.inf_death);
        assert_eq!(resolved.prone_damage_f64, ap.prone_damage);
        assert!(resolved.wall && resolved.wood && resolved.fire);
        assert!(resolved.rocker && resolved.direct_rocker && resolved.penetrates_bunker);
        assert_eq!(resolved.verses_f64.len(), 11, "array values stay in the engine view");
        assert_eq!(
            adapter
                .read_slot(&ReadTarget::type_hash(hash), &WARHEAD_FIELD_SOURCES[1].source)
                .to_f64(),
            Ok(2.5)
        );
        assert_eq!(
            adapter
                .read_slot(&ReadTarget::type_hash(hash), &WARHEAD_FIELD_SOURCES[2].source)
                .to_f64(),
            Ok(0.5)
        );

        // SA authors only CellSpread=0 and Conventional=yes: every other flag
        // keeps the resolved engine default (false / 1.0 / InfDeath 0).
        let sa = collect_warhead(&adapter, type_name_hash("SA"));
        assert_eq!(sa.status, ReadStatus::Present);
        assert_eq!(sa.type_name_hash, type_name_hash("SA"));
        assert_eq!(sa.cell_spread, 0.0);
        assert_eq!(sa.cell_inset, 0.0);
        assert_eq!(sa.percent_at_max, 1.0);
        assert_eq!(sa.prone_damage, 1.0);
        assert_eq!(sa.inf_death, 0);
        assert!(sa.conventional, "Conventional=yes is published by the resolved rule set");
        assert!(!sa.wall && !sa.wood && !sa.fire);
        assert!(!sa.rocker && !sa.direct_rocker && !sa.penetrates_bunker);

        // Unknown warhead type hash is Missing, never a zero-valued success.
        let unknown = type_name_hash("NO_SUCH_WARHEAD");
        assert_eq!(
            port.read_warhead_field(ReadTarget::type_hash(unknown), WarheadField::CellSpreadF64).status,
            ReadStatus::Missing
        );
        let missing = collect_warhead(&adapter, unknown);
        assert_eq!(missing.status, ReadStatus::Missing);
        assert_eq!(missing.type_name_hash, unknown);
        assert_eq!((missing.cell_spread, missing.cell_inset, missing.percent_at_max), (0.0, 0.0, 0.0));
        assert!(!missing.wall && !missing.conventional);
    }

    fn projectile_spawn(
        projectile_type: Option<vera20k_core::sim::intern::InternedId>,
        warhead: vera20k_core::sim::intern::InternedId,
    ) -> ProjectileSpawn {
        ProjectileSpawn {
            native_unique_id: 4242,
            line_trail: None,
            flat: false,
            source_id: 1001,
            origin: ProjectileCoord::new(256, -128, 64),
            target: ProjectileTarget::None,
            initial_target_position: ProjectileCoord::new(1024, 768, 96),
            payload: ProjectilePayload::new(65, warhead, projectile_type, true)
                .with_damage_multiplier(128),
            speed_leptons_per_frame: 102,
            velocity: ProjectileVelocity::new(3, -4, 5),
            trajectory: ProjectileTrajectory::Straight,
            guidance: None,
            visual: ProjectileVisualState::new(0, 0, 0),
            arm_frames: 30,
            fuse_frames: None,
            ranged_fuse: false,
            tracks_target: true,
            target_expiry: TargetExpiryPolicy::DetonateAtLastKnown,
            collision: ProjectileCollisionPolicy::NONE,
        }
    }

    #[test]
    fn real_projectile_fields_are_read_from_public_store() {
        let rules = RuleSet::from_ini(&IniFile::from_str(RULES_INI)).expect("real rules parse");
        let mut sim = Simulation::new();
        sim.intern_rule_type_ids(&rules);
        let projectile_type = sim.interner_mut_for_test().intern("InvisibleLow");
        let warhead = sim.interner_mut_for_test().intern("AP");
        // The spawned arm timer starts at frame 0; at frame 18 a 30-frame
        // timer has 12 frames remaining.
        sim.session_mut_for_test().set_binary_frame_for_test(18);
        let id = 0x9001;
        let spawned = sim
            .projectiles_mut_for_test()
            .spawn(id, projectile_spawn(Some(projectile_type), warhead));
        assert_eq!(spawned, id);
        sim.projectiles_mut_for_test()
            .get_mut(id)
            .expect("spawned projectile")
            .set_on_bridge_for_test(true);

        // A second projectile with no named projectile type keeps the
        // documented Present zero hash instead of a fabricated type name.
        let anon_id = 0x9003;
        sim.projectiles_mut_for_test()
            .spawn(anon_id, projectile_spawn(None, warhead));

        let port = OreoPort::new(&sim, &rules);
        let adapter = port.adapter();
        let p = collect_projectile(&adapter, ObjectId(id));
        assert_eq!(p.status, ReadStatus::Present);
        assert_eq!(p.subject, ObjectId(id));
        assert_eq!(p.type_name_hash, type_name_hash("InvisibleLow"));
        // Owner has no authoritative public export: optional status is
        // Unsupported and the value is the default zero, never inferred.
        assert_eq!(p.owner, HouseId(0));
        assert_eq!(p.owner_status, ReadStatus::Unsupported);
        assert_eq!((p.position_x, p.position_y, p.position_z), (256, -128, 64));
        assert_eq!((p.velocity_x, p.velocity_y, p.velocity_z), (3.0, -4.0, 5.0));
        assert_eq!(p.speed_leptons_per_frame, 102);
        assert_eq!((p.base_damage, p.area_damage), (65, 32));
        assert_eq!(p.warhead_name_hash, type_name_hash("AP"));
        assert_eq!((p.arm_timer_remaining, p.arm_timer_duration), (12, 30));
        assert_eq!(p.source_id, 1001);
        assert!(p.on_bridge);
        assert!(p.tracks_target);

        // Source-table slots route through the generic family/conversion.
        let target = ReadTarget::subject(id);
        assert_eq!(adapter.read_slot(&target, &PROJECTILE_FIELD_SOURCES[4].source).to_i32(), Ok(256));
        assert_eq!(adapter.read_slot(&target, &PROJECTILE_FIELD_SOURCES[7].source).to_f64(), Ok(3.0));
        assert_eq!(adapter.read_slot(&target, &PROJECTILE_FIELD_SOURCES[14].source).to_i32(), Ok(12));
        assert_eq!(
            port.read_projectile_field(target, ProjectileField::VelocityY).value,
            Some(SlotValue::I64((-4.0_f64).to_bits() as i64))
        );

        let anon = collect_projectile(&adapter, ObjectId(anon_id));
        assert_eq!(anon.status, ReadStatus::Present);
        assert_eq!(anon.type_name_hash, 0, "no attached named projectile type is Present zero");
        assert_eq!(anon.warhead_name_hash, type_name_hash("AP"));

        // An absent live projectile is Gone, never a zero-valued success.
        let missing = collect_projectile(&adapter, ObjectId(0x9002));
        assert_eq!(missing.status, ReadStatus::Gone);
        assert_eq!(missing.subject, ObjectId(0x9002));
        assert_eq!(
            (missing.type_name_hash, missing.position_x, missing.base_damage, missing.on_bridge),
            (0, 0, 0, false)
        );
    }

    #[test]
    fn real_anim_fields_are_read_from_public_store_and_accessors() {
        let ini = IniFile::from_str("[Animations]\n0=EXPLODE\n");
        let art = IniFile::from_str("[EXPLODE]\nStart=2\nEnd=9\nRate=400\nLoopCount=3\n");
        let mut rules =
            RuleSet::from_ini_with_fixed_art_for_test(&ini, &art).expect("real anim rules parse");
        let mut registry = ArtRegistry::from_ini(&art);
        registry.bind_anim_frame_count_for_test("EXPLODE", 10);
        rules.install_art_fixture(registry);
        let mut sim = Simulation::new();
        sim.intern_rule_type_ids(&rules);
        let anim_type = sim.interner_mut_for_test().intern("EXPLODE");
        let world = AnimWorldCoord { x: 1280, y: 1536, z: 64 };
        let (rx, ry, sx, sy, z) = world.to_cell_sub_z();
        let id = sim
            .spawn_anim_at_world(
                &rules,
                AnimClassSpawnDescriptor::new(anim_type, rx, ry, sx, sy, z),
                world,
            )
            .expect("real anim constructed");

        {
            let anim = sim.anims_mut_for_test().get_mut(id).expect("anim present");
            let coord = anim.world_coord_mut_for_test();
            coord.x = 1280;
            coord.y = 1536;
            coord.z = 64;
            let runtime = anim.runtime_mut_for_test();
            runtime.current_frame = 7;
            runtime.frame_step = 2;
            runtime.delay_remaining = -3;
            runtime.rate_reload = 5;
            runtime.loop_remaining = 4;
            runtime.inactive = true;
            runtime.paused = true;
        }
        let live = sim.anim(id).expect("live anim");
        let expected_end = live.effective_end();
        let expected_loop_end = live.effective_loop_end();
        let expected_z_adjust = live.z_adjust();
        let expected_draw_flags = live.draw_flags();
        let expected_completed = live.completed();

        let port = OreoPort::new(&sim, &rules);
        let adapter = port.adapter();
        let a = collect_anim(&adapter, ObjectId(id));
        assert_eq!(a.status, ReadStatus::Present);
        assert_eq!(a.subject, ObjectId(id));
        assert_eq!(a.type_name_hash, type_name_hash("EXPLODE"));
        assert_eq!((a.world_x, a.world_y, a.world_z), (1280, 1536, 64));
        assert_eq!((a.current_frame, a.frame_step, a.delay_remaining), (7, 2, -3));
        assert_eq!(a.rate_reload, 5);
        assert_eq!(a.loop_remaining, 4);
        assert_eq!(a.effective_end, expected_end);
        assert_eq!(a.effective_loop_end, expected_loop_end);
        assert_eq!(a.z_adjust, expected_z_adjust);
        assert_eq!(a.draw_flags, expected_draw_flags);
        assert!(a.inactive);
        assert!(a.paused);
        assert_eq!(a.completed, expected_completed);
        assert!(a.effective_end >= 9, "authored End=9 is reflected in the resolved end");
        assert_eq!(port.read_anim_field(ReadTarget::subject(id), AnimField::CurrentFrame).to_i32(), Ok(7));
        assert_eq!(adapter.read_slot(&ReadTarget::subject(id), &ANIM_FIELD_SOURCES[1].source).to_u64(), Ok(type_name_hash("EXPLODE")));

        let missing = collect_anim(&adapter, ObjectId(0xdead_beef));
        assert_eq!(missing.status, ReadStatus::Gone);
        assert_eq!(missing.subject, ObjectId(0xdead_beef));
        assert_eq!((missing.type_name_hash, missing.world_x, missing.current_frame), (0, 0, 0));
        assert!(!missing.inactive && !missing.paused && !missing.completed);
    }

    #[test]
    fn real_map_cell_fields_are_read_from_resolved_terrain() {
        let mut sim = Simulation::new();
        let grid = test_grid(8, 6, |x, y| {
            let mut cell = test_flat_cell(x, y);
            if (x, y) == (3, 5) {
                cell.land_type = 3;
                cell.base_land_type = 4;
                cell.slope_type = 1;
                cell.template_height = 2;
                cell.height_in_pixels = -7;
                cell.level = 5;
                cell.zone_type = 2;
                cell.ground_walk_blocked = true;
                cell.base_ground_walk_blocked = false;
                cell.base_build_blocked = true;
                cell.overlay_blocks = true;
                cell.outside_playfield = false;
                cell.has_bridge_deck = true;
                cell.bridge_walkable = true;
                cell.bridge_transition = false;
                cell.bridge_deck_level = 5;
                cell.bridge_facts.raw_flags = 0x0010_0001;
                cell.final_tile_index = 123;
                cell.final_sub_tile = 2;
            }
            cell
        });
        sim.install_resolved_terrain_for_new_map(grid);
        let rules = RuleSet::from_ini(&IniFile::from_str(RULES_INI)).expect("real rules parse");
        let port = OreoPort::new(&sim, &rules);
        let adapter = port.adapter();
        let cell = collect_map_cell(&adapter, 3, 5);
        assert_eq!(cell.status, ReadStatus::Present);
        assert_eq!((cell.cell_x, cell.cell_y), (3, 5));
        assert_eq!((cell.map_width, cell.map_height), (8, 6));
        assert_eq!(cell.land_type, 3);
        assert_eq!(cell.base_land_type, 4);
        assert_eq!(cell.slope_type, 1);
        assert_eq!(cell.template_height, 2);
        assert_eq!(cell.height_in_pixels, -7);
        assert_eq!((cell.level, cell.zone_type), (5, 2));
        assert!(cell.ground_walk_blocked);
        assert!(!cell.base_ground_walk_blocked);
        assert!(cell.base_build_blocked);
        assert!(cell.overlay_blocks);
        assert!(!cell.outside_playfield);
        assert!(cell.has_bridge_deck);
        assert!(cell.bridge_walkable);
        assert!(!cell.bridge_transition);
        assert_eq!(cell.bridge_deck_level, 5);
        assert_eq!(cell.bridge_flags, 0x0010_0001);
        assert_eq!((cell.final_tile_index, cell.final_sub_tile), (123, 2));
        assert_eq!(adapter.read_slot(&ReadTarget::cell(3, 5), &MAP_CELL_FIELD_SOURCES[3].source).to_u16(), Ok(8));
        assert_eq!(port.read_map_cell_field(ReadTarget::cell(3, 5), MapCellField::HeightInPixels).to_i8(), Ok(-7));

        // Out-of-bounds coordinates are Missing, never zero cells.
        for target in [ReadTarget::cell(9, 5), ReadTarget::cell(8, 0), ReadTarget::cell(0, 6)] {
            let raw = port.read_map_cell_field(target, MapCellField::LandType);
            assert_eq!(raw.status, ReadStatus::Missing);
        }
        // A simulation without an installed resolved terrain grid has no cells.
        let empty_sim = Simulation::new();
        let empty_port = OreoPort::new(&empty_sim, &rules);
        assert_eq!(
            empty_port.read_map_cell_field(ReadTarget::cell(0, 0), MapCellField::LandType).status,
            ReadStatus::Missing
        );
        let outside = collect_map_cell(&adapter, 9, 5);
        assert_eq!(outside.status, ReadStatus::Missing);
        assert_eq!((outside.cell_x, outside.cell_y), (9, 5));
        assert_eq!((outside.map_width, outside.land_type, outside.height_in_pixels), (0, 0, 0));
        assert!(!outside.has_bridge_deck);
    }

    #[test]
    fn generic_export_serves_door_open_roster_slots_and_house_money() {
        let (rules, mut sim, carrier, rider) = fixture();
        let russians = sim.interner().get("Russians").expect("Russians interned");
        // NEGV authors Passengers=-3, so it has no door and the host's
        // DoorOpen read answers Unsupported rather than a fake false.
        let mut negv = GameEntity::test_default(1003, "NEGV", "Russians", 10, 10);
        negv.set_owner_for_test(russians);
        negv.set_type_ref_for_test(sim.interner().get("NEGV").expect("NEGV interned"));
        let negv = sim.entities_mut_for_test().insert(negv);

        let port = OreoPort::new(&sim, &rules);
        let carrier_target = ReadTarget::subject(carrier);
        let rider_target = ReadTarget::subject(rider);

        // DoorOpen (36), previously rejected by the closed OreoPort allowlist,
        // is now answered by host_get for door-capable subjects. The fixture
        // MTNK units have a closed door; NEGV has no door.
        assert_eq!(
            port.read_reader_property(carrier_target, 36),
            ValueSlot::i64(0),
            "DoorOpen carrier: closed door is a Present raw zero"
        );
        assert_eq!(
            port.read_reader_property(rider_target, 36),
            ValueSlot::i64(0),
            "DoorOpen rider: passenger-capable MTNK even while carried"
        );
        assert_eq!(
            port.read_reader_property(ReadTarget::subject(negv), 36).status,
            ReadStatus::Unsupported,
            "DoorOpen on a subject without a door stays Unsupported"
        );

        // Passenger roster slots 300..=427: cargo passengers in list order,
        // then occupants; absent slots are Gone through the generic export.
        assert_eq!(
            port.read_reader_property(carrier_target, 300),
            ValueSlot::i64(501),
            "first cargo passenger"
        );
        assert_eq!(
            port.read_reader_property(carrier_target, 301),
            ValueSlot::i64(502),
            "second cargo passenger"
        );
        assert_eq!(
            port.read_reader_property(carrier_target, 302),
            ValueSlot::gone(),
            "no third passenger"
        );
        assert_eq!(
            port.read_reader_property(carrier_target, 427),
            ValueSlot::gone(),
            "last roster slot is absent"
        );
        assert_eq!(
            port.read_reader_property(rider_target, 300),
            ValueSlot::gone(),
            "rider carries no passengers"
        );
        assert_eq!(
            port.read_reader_property(ReadTarget::subject(0xDEAD_BEEF), 300),
            ValueSlot::gone(),
            "absent subject is Gone for a roster slot"
        );

        // Money (82) is the host's house-subject special. It works through a
        // house target (packed reference or plain registration index) and a
        // raw packed house subject, while an entity subject stays Unsupported.
        assert_eq!(
            port.read_reader_property(ReadTarget::house(house_reference(1)), 82),
            ValueSlot::i64(2500),
            "Russians wallet through the packed house reference"
        );
        assert_eq!(
            port.read_reader_property(ReadTarget::house(1), 82),
            ValueSlot::i64(2500),
            "Russians wallet through the plain registration index"
        );
        assert_eq!(
            port.read_reader_property(ReadTarget::subject(house_reference(0)), 82),
            ValueSlot::i64(5000),
            "Americans wallet through a packed house subject"
        );
        assert_eq!(
            port.read_reader_property(carrier_target, 82).status,
            ReadStatus::Unsupported,
            "Money82 on an entity subject is not a fake entity value"
        );
        assert_eq!(
            port.read_reader_property(ReadTarget::house(house_reference(7)), 82).status,
            ReadStatus::Gone,
            "unregistered house is Gone"
        );
    }

    #[test]
    fn unsupported_reader_ids_and_unknown_ids_stay_unsupported_on_live_subjects() {
        let (rules, sim, carrier, _rider) = fixture();
        let port = OreoPort::new(&sim, &rules);
        let target = ReadTarget::subject(carrier);
        // host_get has no arm for these ids (including wasm-only IDs such as
        // 21/22/30..35 and the ABI multipliers 38..43); a live subject maps the
        // host's status 4 to Unsupported with no value. Negative ids never
        // reach the host and stay Unsupported.
        for property in [
            10, 11, 21, 22, 30, 31, 32, 33, 34, 35, 38, 39, 65, 66, 128, 250, 255, 299, 428, 999,
            -1, -2, i32::MIN, i32::MAX,
        ] {
            let slot = port.read_reader_property(target, property);
            assert_eq!(
                slot.status,
                ReadStatus::Unsupported,
                "property id {property} must stay Unsupported on a live subject"
            );
            assert_eq!(slot.value, None, "failed property id {property} carries no value");
        }
    }

    #[test]
    fn host_status_mapping_is_honest_for_every_numeric_code() {
        // 0 is the only code that carries a value, including a negative raw
        // payload or a successful zero.
        assert_eq!(host_property_result(0, -7), ValueSlot::i64(-7));
        assert_eq!(host_property_result(0, 0), ValueSlot::i64(0));
        // 1 invalid argument, 2 host unavailable, 3 gone, 4 unsupported.
        assert_eq!(host_property_result(1, 123), ValueSlot::invalid_argument());
        assert_eq!(host_property_result(2, 123), ValueSlot::host_unavailable());
        assert_eq!(host_property_result(3, 123), ValueSlot::gone());
        assert_eq!(host_property_result(4, 123), ValueSlot::unsupported());
        // 5 is the host's "owner house has no registration index" answer: an
        // absent value, never a fake zero and never a present read.
        assert_eq!(host_property_result(5, 123), ValueSlot::missing());
        // 7 is HOST_WORLD_REFUSED (over-deep hook reentrancy).
        assert_eq!(
            host_property_result(7, 123),
            ValueSlot::status(ReadStatus::AccessRefused)
        );
        // Undefined host codes fail closed as unavailable with no value.
        for status in [6, 8, 9, -1, i32::MAX] {
            let slot = host_property_result(status, 123);
            assert_eq!(slot.status, ReadStatus::HostUnavailable, "undefined status {status}");
            assert_eq!(slot.value, None);
        }
    }

    /// Encodes one netstring argument: `<utf8 byte length>:<value>`.
    fn netstring(value: &str) -> String {
        format!("{}:{}", value.len(), value)
    }

    #[test]
    fn full_accessors_read_real_direct_scalars_enums_and_projections() {
        use vera20k_core::rules::locomotor_type::LocomotorKind;
        use vera20k_core::rules::object_type::ObjectCategory;

        let rules = RuleSet::from_ini(&IniFile::from_str(RULES_INI)).expect("real rules parse");
        let sim = Simulation::new();
        let port = OreoPort::new(&sim, &rules);
        let target = ReadTarget::type_hash(type_name_hash("MTNK"));
        let object = rules
            .all_objects()
            .find(|object| object.id == "MTNK")
            .expect("MTNK object type resolved");

        // Real public fields on ObjectType.
        assert_eq!(port.read_full_accessor(target, 0x938A5C9D, ""), ValueSlot::i64(700));
        assert_eq!(port.read_full_accessor(target, 0x8E7D7341, ""), ValueSlot::i64(300));
        assert_eq!(port.read_full_accessor(target, 0xB3415351, ""), ValueSlot::i64(6));
        assert_eq!(port.read_full_accessor(target, 0x27CEDF1F, ""), ValueSlot::i64(8));
        assert_eq!(port.read_full_accessor(target, 0xE8DD33DD, ""), ValueSlot::i64(2));
        assert_eq!(port.read_full_accessor(target, 0xF5B10357, ""), ValueSlot::i64(15));
        assert_eq!(port.read_full_accessor(target, 0x9E8BCA49, ""), ValueSlot::i64(7));
        assert_eq!(port.read_full_accessor(target, 0x527E9C58, ""), ValueSlot::bool(true));
        assert_eq!(port.read_full_accessor(target, 0xD9D0FA46, ""), ValueSlot::bool(true));
        assert_eq!(port.read_full_accessor(target, 0xCDB0406D, ""), ValueSlot::f64(object.size_limit));
        assert_eq!(port.read_full_accessor(target, 0xCDB0406D, ""), ValueSlot::f64(10.5));

        // Fieldless enums travel as their i64 discriminant (never a guessed name).
        assert_eq!(
            port.read_full_accessor(target, 0xEF8BE0A0, ""),
            ValueSlot::i64(object.category as i64)
        );
        assert_eq!(
            port.read_full_accessor(target, 0xEF8BE0A0, ""),
            ValueSlot::i64(ObjectCategory::Vehicle as i64)
        );
        assert_eq!(
            port.read_full_accessor(target, 0xEF2E0216, ""),
            ValueSlot::i64(object.locomotor as i64)
        );
        assert_eq!(
            port.read_full_accessor(target, 0xEF2E0216, ""),
            ValueSlot::i64(LocomotorKind::Teleport as i64),
            "fixture authors no Locomotor=, so the documented default kind applies"
        );

        // Documented public newtype/raw-bit projections.
        assert_eq!(
            port.read_full_accessor(target, 0x48D0628E, ""),
            ValueSlot::u64(object.accel_factor.bits())
        );
        assert_eq!(
            port.read_full_accessor(target, 0x7983850C, ""),
            ValueSlot::i64(i64::from(object.build_time_multiplier.bits()))
        );
        assert_eq!(
            port.read_full_accessor(target, 0x529B5CA8, ""),
            ValueSlot::i64(i64::from(object.weight.to_bits()))
        );

        // Option<T>: Some -> scalar, None -> Missing (never a fake zero).
        let airstrike = port.read_full_accessor(target, 0x913AFBFE, "");
        match object.allow_airstrike {
            Some(value) => assert_eq!(airstrike, ValueSlot::bool(value)),
            None => assert_eq!(airstrike, ValueSlot::missing()),
        }

        // Nested public field path: ObjectType.airstrike.elite_count.
        assert_eq!(
            port.read_full_accessor(target, 0x0D975FA1, ""),
            ValueSlot::i64(i64::from(object.airstrike.elite_count))
        );

        // Resolved subject getters on a live GameEntity and honest missing roots.
        let (rules, sim, carrier, _rider) = fixture();
        let port = OreoPort::new(&sim, &rules);
        let entity = sim.entities().get(carrier).expect("carrier live");
        let subject = ReadTarget::subject(carrier);
        let russian = sim.interner().get("Russians").expect("Russians interned");
        let mtnk = sim.interner().get("MTNK").expect("MTNK interned");
        assert_eq!(
            port.read_full_accessor(subject, 0xD2FA9972, ""),
            ValueSlot::i64(i64::from(russian.index()))
        );
        assert_eq!(
            port.read_full_accessor(subject, 0xABF43147, ""),
            ValueSlot::i64(i64::from(mtnk.index()))
        );
        assert_eq!(
            port.read_full_accessor(subject, 0x764CADAC, ""),
            ValueSlot::u64(entity.stable_id())
        );
        assert_eq!(
            port.read_full_accessor(subject, 0x1A3D23FD, ""),
            ValueSlot::i64(entity.category() as i64)
        );
        assert_eq!(
            port.read_full_accessor(subject, 0xC131DCA3, ""),
            ValueSlot::bool(entity.is_alive())
        );

        // Registered house root: tax house handle -> live HouseState getters.
        let owner = sim.houses().order().get(0).copied().expect("Americans registered");
        let house = sim.houses().get(&owner).expect("Americans house state");
        let house_target = ReadTarget::house(house_reference(0));
        assert_eq!(
            port.read_full_accessor(house_target, 0x8172F5F1, ""),
            ValueSlot::bool(house.is_human())
        );
        assert_eq!(
            port.read_full_accessor(house_target, 0x623F9DF2, ""),
            ValueSlot::bool(house.multiplay_passive())
        );
        assert_eq!(
            port.read_full_accessor(house_target, 0x333CB353, ""),
            ValueSlot::i64(i64::from(house.side_index()))
        );
        assert_eq!(
            port.read_full_accessor(house_target, 0xAE723B20, ""),
            ValueSlot::i64(i64::from(house.name().index()))
        );
        assert_eq!(
            port.read_full_accessor(house_target, 0x0ED178EF, ""),
            ValueSlot::bool(house.building_veterancy())
        );
        let personality = port.read_full_accessor(house_target, 0x1D738BF7, "");
        match house.personality() {
            Some(value) => assert_eq!(personality, ValueSlot::i64(i64::from(value))),
            None => assert_eq!(personality, ValueSlot::missing()),
        }
        // Unregistered and malformed house handles are Gone, never a fake zero.
        assert_eq!(
            port.read_full_accessor(ReadTarget::house(house_reference(7)), 0x8172F5F1, ""),
            ValueSlot::gone()
        );
        assert_eq!(
            port.read_full_accessor(ReadTarget::house(0), 0x8172F5F1, ""),
            ValueSlot::gone()
        );

        // An unresolved root is Missing/Gone, never a successful zero.
        assert_eq!(
            port.read_full_accessor(ReadTarget::type_hash(0xDEAD_BEEF), 0x938A5C9D, ""),
            ValueSlot::missing()
        );
        assert_eq!(
            port.read_full_accessor(ReadTarget::subject(0), 0xC131DCA3, ""),
            ValueSlot::gone()
        );
        assert_eq!(
            port.read_full_accessor(ReadTarget::cell(0, 0), 0xB6182063, ""),
            ValueSlot::missing()
        );
        assert_eq!(
            port.read_full_accessor(ReadTarget::type_hash(0xDEAD_BEEF), 0x0D975FA1, ""),
            ValueSlot::missing()
        );
        assert_eq!(
            port.read_full_accessor(ReadTarget::type_hash(0xDEAD_BEEF), 0x0E3AB764, ""),
            ValueSlot::missing()
        );
    }

    #[test]
    fn full_accessors_follow_nested_public_paths_including_terrain_and_parameters() {
        let mut sim = Simulation::new();
        let grid = test_grid(8, 6, |x, y| {
            let mut cell = test_flat_cell(x, y);
            if (x, y) == (3, 5) {
                cell.land_type = 3;
                cell.bridge_facts.raw_flags = 0x0010_0001;
            }
            cell
        });
        sim.install_resolved_terrain_for_new_map(grid);
        let mut rules = RuleSet::from_ini(&IniFile::from_str(RULES_INI)).expect("real rules parse");
        let art_ini = "[MTNK]\nCameo=MTNKCAME\nAltCameo=MTNKALT\n";
        rules.install_art_data(ArtRegistry::from_ini(&IniFile::from_str(art_ini)));
        let port = OreoPort::new(&sim, &rules);

        let cell = ReadTarget::cell(3, 5);
        assert_eq!(port.read_full_accessor(cell, 0xB6182063, ""), ValueSlot::i64(3));
        assert_eq!(
            port.read_full_accessor(cell, 0x066AC99B, ""),
            ValueSlot::i64(0x0010_0001)
        );
        let grid_ref = sim.resolved_terrain().expect("terrain installed");
        let expected_direction =
            grid_ref.cell(3, 5).expect("allocated cell").bridge_facts.direction;
        let direction = port.read_full_accessor(cell, 0x0E3AB764, "");
        match expected_direction {
            Some(value) => assert_eq!(direction, ValueSlot::i64(i64::from(value))),
            None => assert_eq!(direction, ValueSlot::missing()),
        }
        assert_eq!(
            port.read_full_accessor(cell, 0xBC837834, ""),
            ValueSlot::bool(grid_ref.shared_cell_dummy().detached_on_this_thread())
        );
        assert_eq!(
            port.read_full_accessor(ReadTarget::cell(9, 5), 0xB6182063, ""),
            ValueSlot::missing()
        );

        // Nested parameterized getter: RuleSet.color_add.phobos_word(2, true).
        let root = ReadTarget::default();
        let expected_word = rules.color_add.phobos_word(2, true);
        assert_eq!(
            port.read_full_accessor(root, 0x8225A7E5, "1:24:true"),
            ValueSlot::i64(i64::from(expected_word))
        );
        assert_eq!(
            port.read_full_accessor(root, 0x8225A7E5, "1:2"),
            ValueSlot::invalid_argument(),
            "a missing trailing bool argument is rejected, not defaulted"
        );

        // Optional nested public getter path: Simulation.retained_campaign_special_flags()?.
        let expected_flags = sim.retained_campaign_special_flags().destroyable_bridges;
        let flags = port.read_full_accessor(root, 0xEB4C026A, "");
        match expected_flags {
            Some(value) => assert_eq!(flags, ValueSlot::bool(value)),
            None => assert_eq!(flags, ValueSlot::missing()),
        }

        // Parameterized ArtRegistry methods with `&str` netstring arguments.
        let expected_picture = rules.art().declares_picture("MTNK");
        assert_eq!(
            port.read_full_accessor(root, 0xE76F8F22, &netstring("MTNK")),
            ValueSlot::bool(expected_picture)
        );
        let expected_hidden = rules.art().can_be_hidden("MTNK");
        assert_eq!(
            port.read_full_accessor(root, 0x70F9D5A5, &netstring("MTNK")),
            ValueSlot::bool(expected_hidden)
        );
        let expected_height = rules.art().occupy_height("MTNK");
        assert_eq!(
            port.read_full_accessor(root, 0xCF86F63F, &netstring("MTNK")),
            ValueSlot::i64(i64::from(expected_height))
        );
    }

    #[test]
    fn full_accessors_decode_netstring_method_arguments_and_reject_malformed_input() {
        use vera20k_core::rules::locomotor_type::LocomotorKind;
        use vera20k_core::rules::object_type::ObjectCategory;
        use vera20k_core::rules::particle_system_type::ParticleSystemTypeId;

        let rules = RuleSet::from_ini(&IniFile::from_str(RULES_INI)).expect("real rules parse");
        let sim = Simulation::new();
        let port = OreoPort::new(&sim, &rules);
        let root = ReadTarget::default();
        let mtnk = ReadTarget::type_hash(type_name_hash("MTNK"));
        let object = rules
            .all_objects()
            .find(|object| object.id == "MTNK")
            .expect("MTNK object type resolved");

        // &str argument -> Option<TypeHandle> projected through TypeHandle.0.
        let expected_handle = rules
            .type_handle("MTNK")
            .map(|handle| ValueSlot::i64(i64::from(handle.0)))
            .unwrap_or_else(ValueSlot::missing);
        assert!(expected_handle.status == ReadStatus::Present, "fixture registers MTNK");
        assert_eq!(
            port.read_full_accessor(root, 0x544A8B87, &netstring("MTNK")),
            expected_handle
        );

        // Missing entries are Missing; malformed or extra arguments are InvalidArgument.
        assert_eq!(
            port.read_full_accessor(root, 0x544A8B87, &netstring("NO_SUCH_TYPE")),
            ValueSlot::missing()
        );
        for bad in ["", "4", "4:", "9:MTNK", "4:MTNKx", "04:MTNK", "4:MT\u{ff}N"] {
            assert_eq!(
                port.read_full_accessor(root, 0x544A8B87, bad),
                ValueSlot::invalid_argument(),
                "malformed argument {bad:?} must be InvalidArgument"
            );
        }

        // Enum discriminant + &str + automatic port-rules (not in customArg).
        let category = ObjectCategory::Vehicle;
        let arg = format!("{}{}", netstring(&(category as i64).to_string()), netstring("MTNK"));
        let expected_index = rules
            .type_array_index(category, "MTNK")
            .map(|value| ValueSlot::i64(i64::from(value)))
            .unwrap_or_else(ValueSlot::missing);
        assert_eq!(port.read_full_accessor(root, 0xEF8B9E7B, &arg), expected_index);
        let bad_enum = format!("{}{}", netstring("99"), netstring("MTNK"));
        assert_eq!(
            port.read_full_accessor(root, 0xEF8B9E7B, &bad_enum),
            ValueSlot::invalid_argument(),
            "unknown enum discriminant is rejected"
        );

        // Enum argument plus the port-supplied &RuleSet parameter.
        let locomotor = LocomotorKind::Drive;
        let expected_wake = object.makes_wake(locomotor, &rules);
        assert_eq!(
            port.read_full_accessor(
                mtnk,
                0xCE5095E7,
                &netstring(&(locomotor as i64).to_string())
            ),
            ValueSlot::bool(expected_wake)
        );

        // Newtype wrapper argument (ParticleSystemTypeId(u32)) -> bool.
        let type_id = ParticleSystemTypeId(0);
        let expected_presentation = rules.particle_system_presentation_only(type_id);
        assert_eq!(
            port.read_full_accessor(root, 0x9DD7726A, &netstring("0")),
            ValueSlot::bool(expected_presentation)
        );
        assert_eq!(
            port.read_full_accessor(root, 0x9DD7726A, &netstring("4294967296")),
            ValueSlot::invalid_argument(),
            "an out-of-range u32 wrapper index is rejected"
        );
        assert_eq!(
            port.read_full_accessor(root, 0x9DD7726A, &netstring("-1")),
            ValueSlot::invalid_argument()
        );
        // Option<newtype> return: an out-of-range index is Missing, not zero.
        let expected_particle = rules
            .particle_system_type_id_by_index(0)
            .map(|id| ValueSlot::i64(i64::from(id.0)))
            .unwrap_or_else(ValueSlot::missing);
        assert_eq!(
            port.read_full_accessor(root, 0x8EC82FB2, &netstring("0")),
            expected_particle
        );

        // Option<u64> with a numeric argument.
        let expected_wave = sim
            .active_wave_id(12345)
            .map(ValueSlot::u64)
            .unwrap_or_else(ValueSlot::missing);
        assert_eq!(
            port.read_full_accessor(root, 0xA297D38D, &netstring("12345")),
            expected_wave
        );
    }

    #[test]
    fn full_accessors_use_adapter_conversion_pipeline_and_deferred_ids_stay_unsupported() {
        let rules = RuleSet::from_ini(&IniFile::from_str(RULES_INI)).expect("real rules parse");
        let sim = Simulation::new();
        let port = OreoPort::new(&sim, &rules);
        let adapter = port.adapter();
        let target = ReadTarget::type_hash(type_name_hash("MTNK"));
        let cost = 0x938A5C9D;

        assert_eq!(
            adapter.read_full_accessor(&target, cost, "", Conversion::Identity),
            ValueSlot::i64(700)
        );
        assert_eq!(
            adapter.read_full_accessor(&target, cost, "", Conversion::RawI64),
            ValueSlot::i64(700)
        );
        assert_eq!(
            adapter.read_full_accessor(&target, cost, "", Conversion::NarrowI32),
            ValueSlot::i64(700)
        );
        assert_eq!(
            adapter.read_full_accessor(&target, cost, "", Conversion::RawU64),
            ValueSlot::u64(700)
        );
        assert_eq!(
            adapter.read_full_accessor(&target, cost, "", Conversion::NarrowU8),
            ValueSlot::status(ReadStatus::Overflow)
        );
        assert_eq!(
            adapter.read_full_accessor(&target, 0x527E9C58, "", Conversion::BoolNonzero),
            ValueSlot::bool(true)
        );
        assert_eq!(
            adapter.read_full_accessor(&target, 0x938A5C9D, "", Conversion::NarrowI32)
                .to_i32(),
            Ok(700)
        );
        assert_eq!(
            adapter.read_full_accessor(&target, 0xCDB0406D, "", Conversion::Identity).to_f64(),
            Ok(10.5)
        );

        // Deferred accessor (feature-gated debug-only GameEntity.debug_log) and
        // unknown ids stay Unsupported.
        assert_eq!(
            port.read_full_accessor(ReadTarget::subject(1), 0x4C6427A3, ""),
            ValueSlot::unsupported()
        );
        assert_eq!(
            adapter.read_full_accessor(&target, 0xFFFF_FFFF, "", Conversion::Identity),
            ValueSlot::unsupported()
        );
    }

    #[test]
    fn full_accessors_phase2_views_leaves_and_indexed_helpers() {
        use vera20k_core::sim::combat::TargetKind;

        let (rules, mut sim, carrier, _rider) = fixture();
        let port = OreoPort::new(&sim, &rules);
        let subject = ReadTarget::subject(carrier);
        let root = ReadTarget::default();
        let entity = sim.entities().get(carrier).expect("carrier live");

        // Struct / Option<struct> / Box<struct> views: own arm is presence.
        assert_eq!(port.read_full_accessor(subject, 0x2A2FC204, ""), ValueSlot::bool(true));
        assert_eq!(port.read_full_accessor(subject, 0x4FABD113, ""), ValueSlot::bool(true));
        assert_eq!(port.read_full_accessor(subject, 0x765717D7, ""), ValueSlot::bool(true));
        assert_eq!(port.read_full_accessor(subject, 0x67C952AC, ""), ValueSlot::bool(true));
        assert_eq!(port.read_full_accessor(subject, 0xDC1F2217, ""), ValueSlot::bool(true));
        assert_eq!(port.read_full_accessor(subject, 0x2240CD8D, ""), ValueSlot::bool(true));
        // Optional view with None -> Missing on parent and all descendants.
        assert_eq!(port.read_full_accessor(subject, 0xF0D2B787, ""), ValueSlot::missing());
        assert_eq!(port.read_full_accessor(subject, 0x4C07641F, ""), ValueSlot::missing());

        // Nested shared-value and derived scalar leaves.
        assert_eq!(port.read_full_accessor(subject, 0x13BAE5FB, ""), ValueSlot::i64(150));
        assert_eq!(
            port.read_full_accessor(subject, 0x24E47B72, ""),
            ValueSlot::i64(i64::from(entity.veterancy.rank()))
        );
        let frame = sim.session().binary_frame();
        let frame_arg = netstring(&frame.to_string());
        assert_eq!(
            port.read_full_accessor(subject, 0x8FE03B34, &frame_arg),
            ValueSlot::i64(i64::from(entity.body_facing.current(frame)))
        );
        let barrel = entity.barrel_facing.as_ref().expect("fixture barrel facing");
        assert_eq!(
            port.read_full_accessor(subject, 0xBAA3C6EC, &frame_arg),
            ValueSlot::i64(i64::from(barrel.current(frame)))
        );
        // Methods with args under a view reject malformed call arguments.
        assert_eq!(
            port.read_full_accessor(subject, 0x8FE03B34, ""),
            ValueSlot::invalid_argument()
        );
        // Exhaustive-by-value getter with a parameter (CdTimer.expired(frame)).
        assert_eq!(
            port.read_full_accessor(subject, 0x11250BCC, &netstring("0")),
            ValueSlot::bool(entity.ammo_reload_timer().expired(0))
        );

        // Tuple / array fixed-element accessors.
        let air = entity.air_slot_cell();
        assert_eq!(port.read_full_accessor(subject, 0xF3182673, ""), ValueSlot::u64(2));
        assert_eq!(port.read_full_accessor(subject, 0x101A485F, ""), ValueSlot::i64(i64::from(air.0)));
        assert_eq!(port.read_full_accessor(subject, 0x0F1A46CC, ""), ValueSlot::i64(i64::from(air.1)));
        // MTNK has no building body: the array view and every element are
        // Missing (the arm uses the safe Option-returning built_construction_control
        // so it never calls the panicking building-only form).
        assert_eq!(port.read_full_accessor(subject, 0x85FDE9DF, ""), ValueSlot::missing());
        assert_eq!(port.read_full_accessor(subject, 0x795138D9, ""), ValueSlot::missing());
        assert_eq!(port.read_full_accessor(subject, 0x78513746, ""), ValueSlot::missing());
        assert_eq!(port.read_full_accessor(subject, 0x775135B3, ""), ValueSlot::missing());
        let recoil = entity.voxel_recoil();
        assert_eq!(port.read_full_accessor(subject, 0x3F191612, ""), ValueSlot::u64(2));
        assert_eq!(port.read_full_accessor(subject, 0x3DDE7580, ""), ValueSlot::bool(recoil.1));
        assert_eq!(
            port.read_full_accessor(subject, 0xABBBDF91, ""),
            ValueSlot::f64(f64::from(recoil.0[0]))
        );
        assert_eq!(
            port.read_full_accessor(subject, 0xAABBDDFE, ""),
            ValueSlot::f64(f64::from(recoil.0[1]))
        );
        // Optional tuple containing an array: None => Missing; Some => arity.
        let tint = port.read_full_accessor(subject, 0xB2ADF259, "");
        match entity.module_tint() {
            Some((rgb, factor)) => {
                assert_eq!(tint, ValueSlot::u64(2));
                assert_eq!(port.read_full_accessor(subject, 0xA3C68FB8, ""), ValueSlot::f64(factor));
                assert_eq!(port.read_full_accessor(subject, 0xA4C6914B, ""), ValueSlot::u64(3));
                for (index, id) in [0x0CAFCA89u32, 0x0BAFC8F6, 0x0AAFC763].into_iter().enumerate() {
                    assert_eq!(
                        port.read_full_accessor(subject, id, ""),
                        ValueSlot::i64(i64::from(rgb[index]))
                    );
                }
            }
            None => {
                assert_eq!(tint, ValueSlot::missing());
                assert_eq!(port.read_full_accessor(subject, 0xA4C6914B, ""), ValueSlot::missing());
            }
        }

        // Zero-arg getter leaves on a private data-carrying enum value are read
        // through its public methods (no private type name in generated code).
        assert_eq!(
            port.read_full_accessor(subject, 0x4ED170A2, ""),
            ValueSlot::i64(i64::from(entity.mission_leaf.foot_firing_sequence_latch()))
        );

        // Slice length + indexed scalar leaves (CargoBale), with the parent's
        // encoded args first and the index netstring appended for helpers.
        let bales = entity.storage_bales();
        assert_eq!(port.read_full_accessor(subject, 0x75B0C2BC, ""), ValueSlot::u64(bales.len() as u64));
        if let Some(first) = bales.first() {
            let index = netstring("0");
            assert_eq!(
                port.read_full_accessor(subject, 0xD16C6337, &index),
                ValueSlot::i64(i64::from(first.value))
            );
        } else {
            assert_eq!(port.read_full_accessor(subject, 0xD16C6337, &netstring("0")), ValueSlot::missing());
        }

        // Data-carrying public enum: tag + variant payload accessors.
        let target_before = entity.attack_target.target();
        let target_tag = port.read_full_accessor(subject, 0x5C6CA54C, "");
        match target_before {
            None => {
                assert_eq!(target_tag, ValueSlot::missing());
                assert_eq!(port.read_full_accessor(subject, 0xD9D44A26, ""), ValueSlot::missing());
            }
            Some(_) => assert_eq!(target_tag.status, ReadStatus::Present),
        }
        {
            let entity_mut = sim.entities_mut_for_test().get_mut_for_test(carrier).expect("carrier mutable");
            entity_mut.attack_target.set_for_test(Some(TargetKind::Entity(4242)));
        }
        let port = OreoPort::new(&sim, &rules);
        assert_eq!(port.read_full_accessor(subject, 0x5C6CA54C, ""), ValueSlot::i64(0));
        assert_eq!(port.read_full_accessor(subject, 0xD9D44A26, ""), ValueSlot::u64(4242));
        assert_eq!(port.read_full_accessor(subject, 0x73F4277D, ""), ValueSlot::missing());
        {
            let entity_mut = sim.entities_mut_for_test().get_mut_for_test(carrier).expect("carrier mutable");
            entity_mut.attack_target.set_for_test(Some(TargetKind::Cell(3, 5)));
        }
        let port = OreoPort::new(&sim, &rules);
        assert_eq!(port.read_full_accessor(subject, 0x5C6CA54C, ""), ValueSlot::i64(1));
        assert_eq!(port.read_full_accessor(subject, 0xD9D44A26, ""), ValueSlot::missing());
        assert_eq!(port.read_full_accessor(subject, 0x73F4277D, ""), ValueSlot::i64(3));
        assert_eq!(port.read_full_accessor(subject, 0x72F425EA, ""), ValueSlot::i64(5));
        // `archive_target` stays Missing on this fixture; its own tag/payloads
        // follow the same contract.
        assert_eq!(port.read_full_accessor(subject, 0x4E6E8807, ""), ValueSlot::missing());
        assert_eq!(port.read_full_accessor(subject, 0x3446B413, ""), ValueSlot::missing());

        // Parameterized parent -> indexed helper arg order. Parent args are
        // `ares_power_plants("MTNK", 0)`; index 0 follows in the same netstring.
        let plants = rules.ares_power_plants("MTNK", 0);
        assert_eq!(
            port.read_full_accessor(root, 0x9483E1C4, &(netstring("MTNK") + &netstring("0"))),
            ValueSlot::u64(plants.len() as u64)
        );
        let item_args = netstring("MTNK") + &netstring("0") + &netstring("0");
        let expected_item = plants
            .first()
            .map(|value| ValueSlot::i64(i64::from(*value)))
            .unwrap_or_else(ValueSlot::missing);
        assert_eq!(port.read_full_accessor(root, 0x58FC880E, &item_args), expected_item);
        // Missing index or missing parent args are InvalidArgument, never zero.
        assert_eq!(
            port.read_full_accessor(root, 0x58FC880E, &(netstring("MTNK") + &netstring("0"))),
            ValueSlot::invalid_argument()
        );
        assert_eq!(
            port.read_full_accessor(root, 0x58FC880E, &netstring("0")),
            ValueSlot::invalid_argument()
        );

        // String length + byte helper under a parameterized parent:
        // resolve_anim_image_id("MTNK") == "MTNK" for this fixture.
        let resolved = rules.art().resolve_anim_image_id("MTNK");
        let parent_arg = netstring("MTNK");
        assert_eq!(
            port.read_full_accessor(root, 0x5A0F6594, &parent_arg),
            ValueSlot::u64(resolved.len() as u64)
        );
        for (index, byte) in resolved.as_bytes().iter().enumerate() {
            assert_eq!(
                port.read_full_accessor(root, 0xC535D6B1, &(parent_arg.clone() + &netstring(&index.to_string()))),
                ValueSlot::u64(u64::from(*byte)),
                "byte {index}"
            );
        }
        assert_eq!(
            port.read_full_accessor(
                root,
                0xC535D6B1,
                &(parent_arg.clone() + &netstring(&resolved.len().to_string()))
            ),
            ValueSlot::missing(),
            "byte index at length is Missing"
        );
        assert_eq!(
            port.read_full_accessor(root, 0xC535D6B1, &netstring("0")),
            ValueSlot::invalid_argument(),
            "byte helper requires the parent's encoded argument first"
        );
    }

    #[test]
    fn full_accessors_phase3_promotion_string_vec_and_result() {
        let (rules, sim, carrier, _rider) = fixture();
        let port = OreoPort::new(&sim, &rules);
        let subject = ReadTarget::subject(carrier);
        let root = ReadTarget::default();

        // Promoted inventory row reuses the already-proven derived arm:
        // Health.ratio (original id) <- GameEntity.health.ratio() (source id).
        let ratio_arg = netstring("300");
        let ratio = port.read_full_accessor(subject, 0x99619FF1, &ratio_arg);
        assert_eq!(
            ratio,
            port.read_full_accessor(subject, 0x8D5986E0, &ratio_arg),
            "original Health.ratio(id 0x99619FF1) must reuse the derived arm"
        );
        assert_eq!(ratio, ValueSlot::bool(true));

        // Vec<String>: own arm is the element count; indexed item_len gives
        // each element's UTF-8 byte length; item_byte takes (index, offset).
        let expected = rules.vehicle_ids.clone();
        let len = port.read_full_accessor(root, 0xC4690F36, "");
        assert_eq!(len, ValueSlot::u64(expected.len() as u64));
        for (index, item) in expected.iter().enumerate() {
            let index_arg = netstring(&index.to_string());
            assert_eq!(
                port.read_full_accessor(root, 0x3F361A2B, &index_arg),
                ValueSlot::u64(item.len() as u64),
                "vehicle_ids[{index}] len"
            );
            for (offset, byte) in item.as_bytes().iter().enumerate() {
                let args = format!("{index_arg}{}", netstring(&offset.to_string()));
                assert_eq!(
                    port.read_full_accessor(root, 0x9A8C32CE, &args),
                    ValueSlot::u64(u64::from(*byte)),
                    "vehicle_ids[{index}][{offset}]"
                );
            }
        }
        let oob = netstring(&expected.len().to_string());
        assert_eq!(port.read_full_accessor(root, 0x3F361A2B, &oob), ValueSlot::missing());
        assert_eq!(
            port.read_full_accessor(root, 0x9A8C32CE, &format!("{oob}{}", netstring("0"))),
            ValueSlot::missing()
        );
        // Missing byte offset is InvalidArgument, not a fake zero.
        assert_eq!(
            port.read_full_accessor(root, 0x9A8C32CE, &netstring("0")),
            ValueSlot::invalid_argument()
        );

        // Result<T,E> codec: I64 status tag, 1 Ok / 0 Err.
        let expected_tag = if sim.parity_digest().to_json_line().is_ok() { 1 } else { 0 };
        assert_eq!(
            port.read_full_accessor(root, 0xA8F0D540, ""),
            ValueSlot::i64(expected_tag)
        );

        // Option<InternedId> parameter tags: Rust accepts the C# numeric wire
        // ("1:1" Some / "1:0" None) and the bool spelling ("4:true"/"5:false").
        use vera20k_core::sim::intern::InternedId;
        let entity = sim.entities().get(carrier).expect("carrier live");
        let expected_some = entity
            .disguise_house(true, Some(InternedId::from_index(0)), true)
            .map_or_else(ValueSlot::missing, |id| ValueSlot::i64(i64::from(id.index())));
        let numeric_some = format!(
            "{}{}{}{}",
            netstring("true"),
            "1:1",
            netstring("0"),
            netstring("true")
        );
        assert_eq!(
            port.read_full_accessor(subject, 0x85273885, &numeric_some),
            expected_some,
            "numeric Option tag 1:1 with Some(value)"
        );
        let bool_some = format!(
            "{}{}{}{}",
            netstring("true"),
            netstring("true"),
            netstring("0"),
            netstring("true")
        );
        assert_eq!(
            port.read_full_accessor(subject, 0x85273885, &bool_some),
            expected_some,
            "bool Option tag true with Some(value)"
        );
        let expected_none = entity
            .disguise_house(true, None, true)
            .map_or_else(ValueSlot::missing, |id| ValueSlot::i64(i64::from(id.index())));
        for tag in ["1:0", "5:false"] {
            let wire = format!("{}{}{}", netstring("true"), tag, netstring("true"));
            assert_eq!(
                port.read_full_accessor(subject, 0x85273885, &wire),
                expected_none,
                "None Option tag {tag}"
            );
        }
    }
}

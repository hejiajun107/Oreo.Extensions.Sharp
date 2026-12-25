//! Extension-layer native adapter for the canonical ReadModel provider (S2).
//!
//! This crate owns only wire decode/encode and batching. All semantic field
//! reads and conversions live in the existing [`OreoPort`] and generated
//! [`Adapter`] in the extension layer; no per-field provider code exists here.

#![allow(unsafe_op_in_unsafe_fn)]

pub mod abi_wire_generated;

use std::ffi::c_void;

use abi_wire_generated::{
    MAX_CUSTOM_ARG_BYTES, MAX_REQUESTS_PER_CALL, OreoReadModelRequest, OreoReadModelResult,
    ReadConversion, ReadModelCallStatus, ReadSourceFamily, ReadValueKind,
};
use oreo_ext_readmodel::provider::{
    Adapter, AnimField, ArtField, ConstantName, Conversion, MapCellField, ProjectileField,
    ReadTarget, SlotValue, SourceArg, SourceKind, SourceSpec, TypeField, ValueSlot, WarheadField,
    WeaponField,
};
use oreo_ext_readmodel_oreo::OreoPort;
use oreo_ext_readmodel::ReadStatus;
use vera20k_core::rules::ruleset::RuleSet;
use vera20k_core::sim::world::Simulation;

/// Installs the generic native provider into the engine host seam exactly once.
///
/// Call once during executable startup before extension runtimes initialize.
/// Returns `false` if another provider was already installed.
pub fn install() -> bool {
    vera20k_core::sim::ext_native::install_read_model_provider(read_model_provider_dispatch)
}

/// Raw `OreoHostApi.ReadModel` callback body invoked by the engine forwarder.
///
/// Structural validation is atomic: malformed batch arguments return
/// [`ReadModelCallStatus::InvalidArgument`] without writing results. Per-request
/// semantic failures are encoded in [`OreoReadModelResult::status`] and never
/// abort other requests.
pub unsafe extern "C" fn read_model_provider_dispatch(
    world: *const c_void,
    rules: *const c_void,
    requests: *const c_void,
    request_count: usize,
    results: *mut c_void,
    result_capacity: usize,
) -> i32 {
    // Zero requests are a valid no-op and never touch pointers or the world.
    if request_count == 0 {
        return ReadModelCallStatus::Ok as i32;
    }
    if request_count > MAX_REQUESTS_PER_CALL as usize || result_capacity < request_count {
        return ReadModelCallStatus::InvalidArgument as i32;
    }
    if requests.is_null() || results.is_null() {
        return ReadModelCallStatus::InvalidArgument as i32;
    }
    if world.is_null() || rules.is_null() {
        return ReadModelCallStatus::HostUnavailable as i32;
    }

    let requests = requests.cast::<OreoReadModelRequest>();
    let results = results.cast::<OreoReadModelResult>();
    let requests = unsafe { std::slice::from_raw_parts(requests, request_count) };
    let results = unsafe { std::slice::from_raw_parts_mut(results, request_count) };

    // Validate every request's generic safety envelope before writing anything.
    // Field/family/conversion semantics are validated per result below.
    for request in requests {
        if request.flags != 0
            || request.arg_len > MAX_CUSTOM_ARG_BYTES
            || (request.arg_len != 0 && request.arg_utf8.is_null())
            || request.cell_x > u32::from(u16::MAX)
            || request.cell_y > u32::from(u16::MAX)
        {
            return ReadModelCallStatus::InvalidArgument as i32;
        }
    }

    // SAFETY: the engine invokes this callback under its synchronous WorldGuard;
    // direct callers must uphold the same live world/rules lifetime contract.
    let sim = unsafe { &*world.cast::<Simulation>() };
    let rules = unsafe { &*rules.cast::<RuleSet>() };
    let port = OreoPort::new(sim, rules);
    let adapter = port.adapter();

    for (request, result) in requests.iter().zip(results.iter_mut()) {
        *result = encode_result(read_request(&adapter, request));
    }
    ReadModelCallStatus::Ok as i32
}

fn read_request(adapter: &Adapter<'_>, request: &OreoReadModelRequest) -> ValueSlot {
    let Some(family) = ReadSourceFamily::from_wire(request.family) else {
        return invalid_argument();
    };
    let Some(conversion) = conversion_from_wire(request.conversion) else {
        return invalid_argument();
    };
    let target = ReadTarget {
        subject: request.subject,
        type_name_hash: request.type_name_hash,
        house_id: request.house_id,
        cell_x: request.cell_x as u16,
        cell_y: request.cell_y as u16,
        section_name_hash: request.section_name_hash,
    };
    let field = request.field_id;
    match family {
        ReadSourceFamily::None => invalid_argument(),
        ReadSourceFamily::Reader => {
            let Ok(property_id) = i32::try_from(field) else {
                return invalid_argument();
            };
            adapter.read_slot(&target, &SourceSpec::reader(property_id, conversion))
        }
        ReadSourceFamily::TypeField => match type_field_from_wire(field) {
            Some(value) => adapter.read_slot(&target, &SourceSpec::type_field(value, conversion)),
            None => invalid_argument(),
        },
        ReadSourceFamily::WeaponField => match weapon_field_from_wire(field) {
            Some(value) => adapter.read_slot(&target, &SourceSpec::weapon_field(value, conversion)),
            None => invalid_argument(),
        },
        ReadSourceFamily::WarheadField => match warhead_field_from_wire(field) {
            Some(value) => {
                adapter.read_slot(&target, &SourceSpec::warhead_field(value, conversion))
            }
            None => invalid_argument(),
        },
        ReadSourceFamily::ProjectileField => match projectile_field_from_wire(field) {
            Some(value) => {
                adapter.read_slot(&target, &SourceSpec::projectile_field(value, conversion))
            }
            None => invalid_argument(),
        },
        ReadSourceFamily::AnimField => match anim_field_from_wire(field) {
            Some(value) => adapter.read_slot(&target, &SourceSpec::anim_field(value, conversion)),
            None => invalid_argument(),
        },
        ReadSourceFamily::MapCellField => match map_cell_field_from_wire(field) {
            Some(value) => {
                adapter.read_slot(&target, &SourceSpec::map_cell_field(value, conversion))
            }
            None => invalid_argument(),
        },
        ReadSourceFamily::ArtPresence => match art_field_from_wire(field) {
            Some(value) => adapter.read_slot(&target, &SourceSpec::art_presence(value, conversion)),
            None => invalid_argument(),
        },
        ReadSourceFamily::HouseCredits => {
            if field != 0 {
                return invalid_argument();
            }
            // Unlike the SourceSpec::house_credits helper, carry the declared
            // wire conversion so one generic conversion path handles every family.
            let spec = SourceSpec {
                kind: SourceKind::HouseCredits,
                arg: SourceArg::None,
                conversion,
            };
            adapter.read_slot(&target, &spec)
        }
        ReadSourceFamily::Constant => match constant_from_wire(field) {
            Some(value) => adapter.read_slot(&target, &SourceSpec::constant(value, conversion)),
            None => invalid_argument(),
        },
        ReadSourceFamily::RosterSlot => {
            if field != 0 {
                return invalid_argument();
            }
            let spec = SourceSpec::roster_slot("passenger", conversion);
            adapter.read_roster_slot(&target, &spec, request.aux_index)
        }
        ReadSourceFamily::Custom => {
            // Generated full-surface accessors travel as Custom with
            // `aux_index = accessor_id` and `arg_utf8[..arg_len]` carrying the
            // netstring-encoded call arguments; the conversion is applied by
            // the adapter's generic full-accessor pipeline.
            let Some(arg) = custom_arg(request) else {
                return invalid_argument();
            };
            adapter.read_full_accessor(&target, request.aux_index, arg, conversion)
        }
    }
}

fn invalid_argument() -> ValueSlot {
    ValueSlot::status(ReadStatus::InvalidArgument)
}

/// Decodes the optional custom-source argument bytes of one validated request.
///
/// The dispatcher has already verified `arg_len <= MAX_CUSTOM_ARG_BYTES` and
/// that a non-zero length carries a non-null pointer. Missing bytes decode to
/// the empty argument; malformed UTF-8 is rejected as `InvalidArgument`.
fn custom_arg<'a>(request: &OreoReadModelRequest) -> Option<&'a str> {
    if request.arg_len == 0 {
        return Some("");
    }
    // SAFETY: the dispatcher validated `arg_utf8` is non-null for a non-zero
    // length and `arg_len <= MAX_CUSTOM_ARG_BYTES`; the request slice outlives
    // this call and the engine owns the pointed-to bytes for the batch.
    let bytes = unsafe { std::slice::from_raw_parts(request.arg_utf8, request.arg_len as usize) };
    std::str::from_utf8(bytes).ok()
}

fn encode_result(slot: ValueSlot) -> OreoReadModelResult {
    if slot.status != ReadStatus::Present {
        return OreoReadModelResult {
            status: slot.status as i32,
            kind: ReadValueKind::None as u32,
            payload: 0,
        };
    }
    let Some(value) = slot.value else {
        return OreoReadModelResult {
            status: ReadStatus::InvalidArgument as i32,
            kind: ReadValueKind::None as u32,
            payload: 0,
        };
    };
    let (kind, payload) = match value {
        SlotValue::I64(value) => (ReadValueKind::I64, value as u64),
        SlotValue::U64(value) => (ReadValueKind::U64, value),
        SlotValue::F64(value) => (ReadValueKind::F64, value.to_bits()),
        SlotValue::Bool(value) => (ReadValueKind::Bool, u64::from(value)),
    };
    OreoReadModelResult {
        status: ReadStatus::Present as i32,
        kind: kind as u32,
        payload,
    }
}

fn conversion_from_wire(value: u32) -> Option<Conversion> {
    Some(match ReadConversion::from_wire(value)? {
        ReadConversion::None => return None,
        ReadConversion::Identity => Conversion::Identity,
        ReadConversion::RawI64 => Conversion::RawI64,
        ReadConversion::RawU64 => Conversion::RawU64,
        ReadConversion::HandleU64 => Conversion::HandleU64,
        ReadConversion::F64Bits => Conversion::F64Bits,
        ReadConversion::BoolNonzero => Conversion::BoolNonzero,
        ReadConversion::NarrowU8 => Conversion::NarrowU8,
        ReadConversion::NarrowU16 => Conversion::NarrowU16,
        ReadConversion::NarrowU32 => Conversion::NarrowU32,
        ReadConversion::NarrowI32 => Conversion::NarrowI32,
    })
}

fn type_field_from_wire(value: u32) -> Option<TypeField> {
    Some(match value {
        0 => TypeField::Passengers,
        1 => TypeField::SizeLimit,
        2 => TypeField::Cost,
        3 => TypeField::Strength,
        4 => TypeField::Speed,
        5 => TypeField::Sight,
        6 => TypeField::TechLevel,
        7 => TypeField::Points,
        8 => TypeField::Insignificant,
        9 => TypeField::DontScore,
        _ => return None,
    })
}

fn weapon_field_from_wire(value: u32) -> Option<WeaponField> {
    Some(match value {
        0 => WeaponField::Damage,
        1 => WeaponField::RangeLeptons,
        2 => WeaponField::Rof,
        3 => WeaponField::Burst,
        4 => WeaponField::Speed,
        5 => WeaponField::MinimumRangeLeptons,
        6 => WeaponField::AmbientDamage,
        7 => WeaponField::RadLevel,
        8 => WeaponField::WarheadNameHash,
        9 => WeaponField::ProjectileNameHash,
        10 => WeaponField::NoMoneyNoTalk,
        11 => WeaponField::DontNeedMoney,
        _ => return None,
    })
}

fn warhead_field_from_wire(value: u32) -> Option<WarheadField> {
    Some(match value {
        0 => WarheadField::CellSpreadF64,
        1 => WarheadField::CellInsetF32,
        2 => WarheadField::PercentAtMaxF64,
        3 => WarheadField::InfDeath,
        4 => WarheadField::Wall,
        5 => WarheadField::Wood,
        6 => WarheadField::Fire,
        7 => WarheadField::Rocker,
        8 => WarheadField::DirectRocker,
        9 => WarheadField::Conventional,
        10 => WarheadField::PenetratesBunker,
        11 => WarheadField::ProneDamageF64,
        _ => return None,
    })
}

fn projectile_field_from_wire(value: u32) -> Option<ProjectileField> {
    Some(match value {
        0 => ProjectileField::TypeNameHash,
        1 => ProjectileField::PositionX,
        2 => ProjectileField::PositionY,
        3 => ProjectileField::PositionZ,
        4 => ProjectileField::VelocityX,
        5 => ProjectileField::VelocityY,
        6 => ProjectileField::VelocityZ,
        7 => ProjectileField::SpeedLeptonsPerFrame,
        8 => ProjectileField::BaseDamage,
        9 => ProjectileField::AreaDamage,
        10 => ProjectileField::WarheadNameHash,
        11 => ProjectileField::ArmTimerRemaining,
        12 => ProjectileField::ArmTimerDuration,
        13 => ProjectileField::SourceId,
        14 => ProjectileField::OnBridge,
        15 => ProjectileField::TracksTarget,
        _ => return None,
    })
}

fn anim_field_from_wire(value: u32) -> Option<AnimField> {
    Some(match value {
        0 => AnimField::TypeNameHash,
        1 => AnimField::WorldX,
        2 => AnimField::WorldY,
        3 => AnimField::WorldZ,
        4 => AnimField::CurrentFrame,
        5 => AnimField::FrameStep,
        6 => AnimField::DelayRemaining,
        7 => AnimField::RateReload,
        8 => AnimField::LoopRemaining,
        9 => AnimField::EffectiveEnd,
        10 => AnimField::EffectiveLoopEnd,
        11 => AnimField::ZAdjust,
        12 => AnimField::DrawFlags,
        13 => AnimField::Inactive,
        14 => AnimField::Paused,
        15 => AnimField::Completed,
        _ => return None,
    })
}

fn map_cell_field_from_wire(value: u32) -> Option<MapCellField> {
    Some(match value {
        0 => MapCellField::MapWidth,
        1 => MapCellField::MapHeight,
        2 => MapCellField::LandType,
        3 => MapCellField::BaseLandType,
        4 => MapCellField::SlopeType,
        5 => MapCellField::TemplateHeight,
        6 => MapCellField::HeightInPixels,
        7 => MapCellField::Level,
        8 => MapCellField::ZoneType,
        9 => MapCellField::GroundWalkBlocked,
        10 => MapCellField::BaseGroundWalkBlocked,
        11 => MapCellField::BaseBuildBlocked,
        12 => MapCellField::OverlayBlocks,
        13 => MapCellField::OutsidePlayfield,
        14 => MapCellField::HasBridgeDeck,
        15 => MapCellField::BridgeWalkable,
        16 => MapCellField::BridgeTransition,
        17 => MapCellField::BridgeDeckLevel,
        18 => MapCellField::BridgeFlags,
        19 => MapCellField::FinalTileIndex,
        20 => MapCellField::FinalSubTile,
        _ => return None,
    })
}

fn art_field_from_wire(value: u32) -> Option<ArtField> {
    Some(match value {
        0 => ArtField::Cameo,
        1 => ArtField::AltCameo,
        2 => ArtField::CameoPcx,
        3 => ArtField::AltCameoPcx,
        4 => ArtField::CameoPicture,
        5 => ArtField::AltCameoPicture,
        _ => return None,
    })
}

fn constant_from_wire(value: u32) -> Option<ConstantName> {
    Some(match value {
        0 => ConstantName::RosterSlotFirst,
        1 => ConstantName::RosterSlotCount,
        _ => return None,
    })
}

#[cfg(test)]
mod tests;

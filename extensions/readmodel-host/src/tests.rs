use std::ffi::c_void;
use std::sync::Once;

use super::*;
use oreo_ext_readmodel::generated::snapshots::{
    collect_art, collect_house, collect_techno,
};
use oreo_ext_readmodel::{HouseId, ObjectId, ReadStatus};
use oreo_ext_readmodel_oreo::house_reference;
use vera20k_core::map::resolved_terrain::{test_flat_cell, test_grid};
use vera20k_core::rules::art_data::ArtRegistry;
use vera20k_core::rules::ini_parser::IniFile;
use vera20k_core::sim::game_entity::GameEntity;
use vera20k_core::sim::ext_native::test_support as host;
use vera20k_core::sim::house_state::HouseState;
use vera20k_core::sim::movement::FacingClass;
use vera20k_core::sim::passenger::{PassengerCargo, PassengerRole};

static INSTALL_PROVIDER: Once = Once::new();

fn ensure_installed() {
    INSTALL_PROVIDER.call_once(|| {
        assert!(super::install(), "first provider install succeeds");
        assert!(!super::install(), "set-once install rejects a second provider");
        assert!(vera20k_core::sim::ext_native::has_read_model_provider());
    });
}

/// Copies an adapter-wire request into the core-generated mirror type. Both
/// layouts come from the same ABI schema and carry independent compile-time
/// size/offset assertions; this conversion is test-only (the real C ABI is
/// pointer bytes and the adapter/provider share no Rust nominal type).
fn to_host_request(r: OreoReadModelRequest) -> host::OreoReadModelRequest {
    host::OreoReadModelRequest {
        subject: r.subject,
        type_name_hash: r.type_name_hash,
        house_id: r.house_id,
        section_name_hash: r.section_name_hash,
        cell_x: r.cell_x,
        cell_y: r.cell_y,
        family: r.family,
        field_id: r.field_id,
        aux_index: r.aux_index,
        conversion: r.conversion,
        arg_len: r.arg_len,
        flags: r.flags,
        arg_utf8: r.arg_utf8,
    }
}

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

const ART_INI: &str = "\
[MTNK]\n\
Cameo=MTNKCAME\n\
AltCameo=MTNKALT\n\
CameoPCX=mtnkcame.pcx\n\
AltCameoPCX=mtnkalt.pcx\n\
CameoPicture=mtnkcame.png\n\
AltCameoPicture=mtnkalt.png\n\
[NEGV]\n\
Cameo=onlycameo\n";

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

fn request(
    target: impl std::borrow::Borrow<ReadTarget>,
    family: ReadSourceFamily,
    field_id: u32,
    conversion: ReadConversion,
    aux_index: u32,
) -> OreoReadModelRequest {
    let target = target.borrow();
    OreoReadModelRequest {
        subject: target.subject,
        type_name_hash: target.type_name_hash,
        house_id: target.house_id,
        section_name_hash: target.section_name_hash,
        cell_x: u32::from(target.cell_x),
        cell_y: u32::from(target.cell_y),
        family: family as u32,
        field_id,
        aux_index,
        conversion: conversion as u32,
        arg_len: 0,
        flags: 0,
        arg_utf8: std::ptr::null(),
    }
}

fn sentinel() -> OreoReadModelResult {
    OreoReadModelResult {
        status: 123,
        kind: 99,
        payload: 0xDEAD_BEEF,
    }
}

fn dispatch_raw(
    sim: &Simulation,
    rules: &RuleSet,
    requests: &[OreoReadModelRequest],
    results: &mut [OreoReadModelResult],
) -> i32 {
    let world: *const c_void = (sim as *const Simulation).cast();
    let rules: *const c_void = (rules as *const RuleSet).cast();
    unsafe {
        read_model_provider_dispatch(
            world,
            rules,
            requests.as_ptr().cast(),
            requests.len(),
            results.as_mut_ptr().cast(),
            results.len(),
        )
    }
}

fn dispatch(
    sim: &Simulation,
    rules: &RuleSet,
    requests: &[OreoReadModelRequest],
) -> Vec<OreoReadModelResult> {
    let mut results = vec![sentinel(); requests.len()];
    let status = dispatch_raw(sim, rules, requests, &mut results);
    assert_eq!(status, ReadModelCallStatus::Ok as i32);
    results
}

fn expected_encoded(slot: ValueSlot) -> (i32, u32, u64) {
    if slot.status != ReadStatus::Present {
        return (slot.status as i32, ReadValueKind::None as u32, 0);
    }
    match slot.value.expect("present value") {
        SlotValue::I64(value) => (ReadStatus::Present as i32, ReadValueKind::I64 as u32, value as u64),
        SlotValue::U64(value) => (ReadStatus::Present as i32, ReadValueKind::U64 as u32, value),
        SlotValue::F64(value) => (ReadStatus::Present as i32, ReadValueKind::F64 as u32, value.to_bits()),
        SlotValue::Bool(value) => (
            ReadStatus::Present as i32,
            ReadValueKind::Bool as u32,
            u64::from(value),
        ),
    }
}

fn assert_matches(actual: &OreoReadModelResult, expected: ValueSlot, label: &str) {
    let (status, kind, payload) = expected_encoded(expected);
    assert_eq!(
        (actual.status, actual.kind, actual.payload),
        (status, kind, payload),
        "{label}"
    );
}

fn base_rules() -> RuleSet {
    RuleSet::from_ini(&IniFile::from_str(RULES_INI)).expect("real rules parse")
}

fn world_fixture() -> (RuleSet, Simulation, u64) {
    let rules = base_rules();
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
    carrier.set_type_ref_for_test(sim.interner().get("MTNK").expect("MTNK interned"));
    carrier.health.set_for_test(150);
    carrier.veterancy.set_veteran();
    carrier.body_facing = FacingClass::new(0x4000, 5);
    carrier.barrel_facing = Some(FacingClass::new(0xC000, 5));
    let mut cargo = PassengerCargo::new(7, 10.0);
    cargo.board_forced_chain(&[(501, 1.0), (502, 2.0)]);
    carrier.set_passenger_role_for_test(PassengerRole::transport(cargo));
    let carrier = sim.entities_mut_for_test().insert(carrier);
    (rules, sim, carrier)
}

fn expected_port<'a>(port: &'a OreoPort<'a>) -> Adapter<'a> {
    port.adapter()
}

#[test]
fn structural_validation_is_atomic_and_never_writes_partial_results() {
    let rules = base_rules();
    let sim = Simulation::new();
    let world: *const c_void = (&sim as *const Simulation).cast();
    let rules_ptr: *const c_void = (&rules as *const RuleSet).cast();

    // Zero requests are a valid no-op even with null everything.
    let status = unsafe {
        read_model_provider_dispatch(
            std::ptr::null(),
            std::ptr::null(),
            std::ptr::null(),
            0,
            std::ptr::null_mut(),
            0,
        )
    };
    assert_eq!(status, ReadModelCallStatus::Ok as i32);

    let mut results = [sentinel()];
    // Capacity below request count.
    let one = [request(ReadTarget::subject(1001), ReadSourceFamily::Reader, 3, ReadConversion::NarrowI32, 0)];
    let status = unsafe {
        read_model_provider_dispatch(
            world,
            rules_ptr,
            one.as_ptr().cast(),
            1,
            results.as_mut_ptr().cast(),
            0,
        )
    };
    assert_eq!(status, ReadModelCallStatus::InvalidArgument as i32);
    assert_eq!(results[0].status, 123, "invalid argument never writes results");

    // More than the fixed per-call limit, rejected before touching pointers.
    let status = unsafe {
        read_model_provider_dispatch(
            std::ptr::null(),
            std::ptr::null(),
            std::ptr::null(),
            MAX_REQUESTS_PER_CALL as usize + 1,
            std::ptr::null_mut(),
            MAX_REQUESTS_PER_CALL as usize + 1,
        )
    };
    assert_eq!(status, ReadModelCallStatus::InvalidArgument as i32);

    // Null buffers / unavailable world.
    let status = unsafe {
        read_model_provider_dispatch(world, rules_ptr, std::ptr::null(), 1, results.as_mut_ptr().cast(), 1)
    };
    assert_eq!(status, ReadModelCallStatus::InvalidArgument as i32);
    let status = unsafe {
        read_model_provider_dispatch(world, rules_ptr, one.as_ptr().cast(), 1, std::ptr::null_mut(), 1)
    };
    assert_eq!(status, ReadModelCallStatus::InvalidArgument as i32);
    let status = unsafe {
        read_model_provider_dispatch(
            std::ptr::null(),
            std::ptr::null(),
            one.as_ptr().cast(),
            1,
            results.as_mut_ptr().cast(),
            1,
        )
    };
    assert_eq!(status, ReadModelCallStatus::HostUnavailable as i32);
    // Per-batch safety envelope violations reject the whole batch without writes.
    let variants: [(&str, fn(&mut OreoReadModelRequest)); 5] = [
        ("flags", |r| r.flags = 1),
        ("arg_len too long", |r| r.arg_len = MAX_CUSTOM_ARG_BYTES + 1),
        ("null arg pointer", |r| {
            r.arg_len = 1;
            r.arg_utf8 = std::ptr::null();
        }),
        ("cell_x overflow", |r| r.cell_x = u32::from(u16::MAX) + 1),
        ("cell_y overflow", |r| r.cell_y = u32::from(u16::MAX) + 1),
    ];
    for (label, mutate) in variants {
        let mut requests = [request(
            ReadTarget::subject(1001),
            ReadSourceFamily::Reader,
            3,
            ReadConversion::NarrowI32,
            0,
        )];
        mutate(&mut requests[0]);
        results[0] = sentinel();
        let status = unsafe {
            read_model_provider_dispatch(
                world,
                rules_ptr,
                requests.as_ptr().cast(),
                1,
                results.as_mut_ptr().cast(),
                1,
            )
        };
        assert_eq!(status, ReadModelCallStatus::InvalidArgument as i32, "{label}");
        assert_eq!(results[0].status, 123, "{label}: results untouched");
    }

    // Direct-call null world with valid buffers returns HostUnavailable (the
    // engine's host seam reports 2 for no world before reaching this provider).
    let status = unsafe {
        read_model_provider_dispatch(
            std::ptr::null(),
            rules_ptr,
            one.as_ptr().cast(),
            1,
            results.as_mut_ptr().cast(),
            1,
        )
    };
    assert_eq!(status, ReadModelCallStatus::HostUnavailable as i32);
}

#[test]
fn unknown_or_invalid_descriptors_are_per_result_and_do_not_abort_batch() {
    let rules = base_rules();
    let sim = Simulation::new();
    let target = ReadTarget::subject(1001);

    let mut custom = request(&target, ReadSourceFamily::Custom, 77, ReadConversion::RawU64, 0);
    custom.arg_len = 3;
    custom.arg_utf8 = b"abc".as_ptr();
    let requests = [
        request(&target, ReadSourceFamily::Reader, 3, ReadConversion::NarrowI32, 0),
        OreoReadModelRequest { family: 99, ..request(&target, ReadSourceFamily::Reader, 3, ReadConversion::NarrowI32, 0) },
        OreoReadModelRequest { family: 0, ..request(&target, ReadSourceFamily::Reader, 3, ReadConversion::NarrowI32, 0) },
        OreoReadModelRequest { conversion: 0, ..request(&target, ReadSourceFamily::Reader, 3, ReadConversion::NarrowI32, 0) },
        OreoReadModelRequest { conversion: 99, ..request(&target, ReadSourceFamily::Reader, 3, ReadConversion::NarrowI32, 0) },
        request(&target, ReadSourceFamily::TypeField, 10, ReadConversion::NarrowI32, 0),
        request(&target, ReadSourceFamily::WeaponField, 12, ReadConversion::NarrowI32, 0),
        request(&target, ReadSourceFamily::WarheadField, 12, ReadConversion::F64Bits, 0),
        request(&target, ReadSourceFamily::ProjectileField, 16, ReadConversion::NarrowI32, 0),
        request(&target, ReadSourceFamily::AnimField, 16, ReadConversion::NarrowI32, 0),
        request(&target, ReadSourceFamily::MapCellField, 21, ReadConversion::NarrowU8, 0),
        request(&target, ReadSourceFamily::ArtPresence, 6, ReadConversion::BoolNonzero, 0),
        request(&target, ReadSourceFamily::HouseCredits, 1, ReadConversion::RawI64, 0),
        request(&target, ReadSourceFamily::Constant, 2, ReadConversion::NarrowU32, 0),
        request(&target, ReadSourceFamily::RosterSlot, 1, ReadConversion::HandleU64, 0),
        custom,
    ];
    let results = dispatch(&sim, &rules, &requests);
    // Reader 3 on a missing subject is a real lookup: Gone, not InvalidArgument.
    assert_eq!(results[0].status, ReadStatus::Gone as i32);
    for index in 1..=14 {
        assert_eq!(
            results[index].status,
            ReadStatus::InvalidArgument as i32,
            "descriptor {index} invalid"
        );
        assert_eq!(results[index].kind, ReadValueKind::None as u32);
        assert_eq!(results[index].payload, 0);
    }
    assert_eq!(results[15].status, ReadStatus::Unsupported as i32, "custom has no registered source");
}

#[test]
fn projectile_anim_and_missing_mapcell_ids_validate_and_return_real_statuses() {
    let rules = base_rules();
    let sim = Simulation::new();
    let missing = ReadTarget::subject(0xDEAD_BEEF);
    for id in 0..16u32 {
        let req = request(&missing, ReadSourceFamily::ProjectileField, id, ReadConversion::Identity, 0);
        let out = dispatch(&sim, &rules, &[req]);
        assert_eq!(out[0].status, ReadStatus::Gone as i32, "projectile {id}");
        let req = request(&missing, ReadSourceFamily::AnimField, id, ReadConversion::Identity, 0);
        let out = dispatch(&sim, &rules, &[req]);
        assert_eq!(out[0].status, ReadStatus::Gone as i32, "anim {id}");
    }
    // A map cell without installed resolved terrain is Missing (not a zero success).
    for id in 0..21u32 {
        let out = dispatch(&sim, &rules, &[request(ReadTarget::cell(3, 5), ReadSourceFamily::MapCellField, id, ReadConversion::Identity, 0)]);
        assert_eq!(out[0].status, ReadStatus::Missing as i32, "map cell {id}");
    }
}

#[test]
fn techno_batch_matches_oreo_port_for_all_32_requests() {
    let (rules, sim, carrier) = world_fixture();
    let port = OreoPort::new(&sim, &rules);
    let adapter = expected_port(&port);
    let target = ReadTarget::subject(carrier);
    let fields: [(u32, ReadConversion); 32] = [
        (26, ReadConversion::RawU64), (1, ReadConversion::HandleU64),
        (2, ReadConversion::NarrowU8), (3, ReadConversion::NarrowI32),
        (4, ReadConversion::NarrowI32), (5, ReadConversion::RawI64),
        (15, ReadConversion::RawI64), (17, ReadConversion::RawI64),
        (18, ReadConversion::HandleU64), (19, ReadConversion::NarrowU32),
        (20, ReadConversion::NarrowU32), (251, ReadConversion::NarrowI32),
        (252, ReadConversion::F64Bits), (29, ReadConversion::NarrowU8),
        (27, ReadConversion::NarrowU8), (28, ReadConversion::NarrowU8),
        (253, ReadConversion::BoolNonzero), (254, ReadConversion::BoolNonzero),
        (25, ReadConversion::BoolNonzero), (36, ReadConversion::BoolNonzero),
        (37, ReadConversion::BoolNonzero), (23, ReadConversion::RawU64),
        (24, ReadConversion::HandleU64), (9, ReadConversion::RawI64),
        (6, ReadConversion::RawI64), (7, ReadConversion::RawI64),
        (8, ReadConversion::RawI64), (13, ReadConversion::RawI64),
        (12, ReadConversion::RawI64), (14, ReadConversion::RawI64),
        (16, ReadConversion::RawI64), (0, ReadConversion::RawI64),
    ];
    let requests: Vec<_> = fields
        .iter()
        .map(|(id, conv)| request(target, ReadSourceFamily::Reader, *id, *conv, 0))
        .collect();
    let results = dispatch(&sim, &rules, &requests);
    assert_eq!(results.len(), 32);
    for (index, ((id, conv), actual)) in fields.iter().zip(results.iter()).enumerate() {
        let conversion = conversion_from_wire(*conv as u32).expect("wire conversion");
        let slot = adapter.read_slot(&target, &SourceSpec::reader(*id as i32, conversion));
        assert_matches(actual, slot, &format!("Techno reader {id} index {index}"));
    }
    let expected_snapshot = collect_techno(&adapter, ObjectId(carrier));
    assert_eq!(expected_snapshot.status, ReadStatus::Present);
    // Reader 3 health (index 3): 150 as final NarrowI32 I64 payload.
    assert_eq!(results[3].status, ReadStatus::Present as i32);
    assert_eq!(results[3].kind, ReadValueKind::I64 as u32);
    assert_eq!(results[3].payload as i64, 150);
    // Reader 252 SizeLimit (index 12): final F64Bits conversion -> F64 10.5.
    assert_eq!(results[12].kind, ReadValueKind::F64 as u32);
    assert_eq!(f64::from_bits(results[12].payload), 10.5);
    // Reader 36 DoorOpen is now served by the generic registered host_get
    // export: a passenger-capable MTNK carrier reports Present/closed (0).
    // Animating 37 remains honestly Unsupported for a non-structure.
    assert_eq!(results[19].status, ReadStatus::Present as i32);
    assert_eq!(results[19].payload, 0);
    assert_eq!(results[20].status, ReadStatus::Unsupported as i32);
    // Reader 1 Owner is a packed house reference (registration index 1).
    assert_eq!(results[1].payload, (1u64 << 47) | 1);
    // Reader 26 TypeNameHash matches FNV-1a of MTNK.
    assert_eq!(results[0].payload, oreo_ext_readmodel_oreo::type_name_hash("MTNK"));
}

#[test]
fn object_type_weapon_and_warhead_batches_match_oreo_port() {
    // ObjectType: 10 fields on a resolved type, plus Missing-vs-zero for an unknown hash.
    let rules = base_rules();
    let sim = Simulation::new();
    let target = ReadTarget::type_hash(oreo_ext_readmodel_oreo::type_name_hash("MTNK"));
    let port = OreoPort::new(&sim, &rules);
    let adapter = expected_port(&port);
    let type_fields: [(u32, ReadConversion); 10] = [
        (0, ReadConversion::NarrowI32), (1, ReadConversion::F64Bits),
        (2, ReadConversion::NarrowI32), (3, ReadConversion::NarrowI32),
        (4, ReadConversion::NarrowI32), (5, ReadConversion::NarrowI32),
        (6, ReadConversion::NarrowI32), (7, ReadConversion::NarrowI32),
        (8, ReadConversion::BoolNonzero), (9, ReadConversion::BoolNonzero),
    ];
    let requests: Vec<_> = type_fields
        .iter()
        .map(|(id, conv)| request(target, ReadSourceFamily::TypeField, *id, *conv, 0))
        .collect();
    let results = dispatch(&sim, &rules, &requests);
    for ((id, conv), actual) in type_fields.iter().zip(results.iter()) {
        let conversion = conversion_from_wire(*conv as u32).unwrap();
        let expected = adapter.read_slot(
            &target,
            &SourceSpec::type_field(type_field_from_wire(*id).unwrap(), conversion),
        );
        assert_matches(actual, expected, &format!("ObjectType field {id}"));
    }
    assert_eq!(results[2].payload as i64, 700, "Cost authored 700");
    assert_eq!(f64::from_bits(results[1].payload), 10.5, "SizeLimit 10.5");
    assert_eq!(results[8].payload, 1, "Insignificant true");
    let missing = dispatch(&sim, &rules, &[request(ReadTarget::type_hash(0xDEAD), ReadSourceFamily::TypeField, 2, ReadConversion::NarrowI32, 0)]);
    assert_eq!(missing[0].status, ReadStatus::Missing as i32, "unknown type is Missing, not Present zero");
    assert_eq!((missing[0].kind, missing[0].payload), (ReadValueKind::None as u32, 0));

    // Weapon/Warhead: real resolved combat rules fixture.
    let combat = RuleSet::from_ini(&IniFile::from_str(COMBAT_RULES_INI)).expect("real combat rules parse");
    let sim = Simulation::new();
    let port = OreoPort::new(&sim, &combat);
    let adapter = expected_port(&port);
    let weapon_fields: [(u32, ReadConversion); 12] = [
        (0, ReadConversion::NarrowI32), (1, ReadConversion::NarrowI32),
        (2, ReadConversion::NarrowI32), (3, ReadConversion::NarrowI32),
        (4, ReadConversion::NarrowI32), (5, ReadConversion::NarrowI32),
        (6, ReadConversion::NarrowI32), (7, ReadConversion::NarrowI32),
        (8, ReadConversion::RawU64), (9, ReadConversion::RawU64),
        (10, ReadConversion::NarrowI32), (11, ReadConversion::BoolNonzero),
    ];
    let weapon_target = ReadTarget::type_hash(oreo_ext_readmodel_oreo::type_name_hash("105mm"));
    let requests: Vec<_> = weapon_fields
        .iter()
        .map(|(id, conv)| request(weapon_target, ReadSourceFamily::WeaponField, *id, *conv, 0))
        .collect();
    let results = dispatch(&sim, &combat, &requests);
    for ((id, conv), actual) in weapon_fields.iter().zip(results.iter()) {
        let conversion = conversion_from_wire(*conv as u32).unwrap();
        let expected = adapter.read_slot(&weapon_target, &SourceSpec::weapon_field(weapon_field_from_wire(*id).unwrap(), conversion));
        assert_matches(actual, expected, &format!("Weapon field {id}"));
    }
    assert_eq!(results[0].payload as i64, 65, "Damage");
    assert_eq!(results[1].payload as i64, 1472, "Range in leptons");
    assert_eq!(results[2].payload as i64, 50, "ROF");
    assert_eq!(results[3].payload as i64, 2, "Burst");
    assert_eq!(results[10].payload as i64, -500, "NoMoneyNoTalk signed");
    assert_eq!(results[11].payload, 1, "DontNeedMoney");
    assert_eq!(results[8].payload, oreo_ext_readmodel_oreo::type_name_hash("AP"));
    assert_eq!(results[9].payload, oreo_ext_readmodel_oreo::type_name_hash("InvisibleLow"));

    let warhead_fields: [(u32, ReadConversion); 12] = [
        (0, ReadConversion::F64Bits), (1, ReadConversion::F64Bits),
        (2, ReadConversion::F64Bits), (3, ReadConversion::NarrowI32),
        (4, ReadConversion::BoolNonzero), (5, ReadConversion::BoolNonzero),
        (6, ReadConversion::BoolNonzero), (7, ReadConversion::BoolNonzero),
        (8, ReadConversion::BoolNonzero), (9, ReadConversion::BoolNonzero),
        (10, ReadConversion::BoolNonzero), (11, ReadConversion::F64Bits),
    ];
    let warhead_target = ReadTarget::type_hash(oreo_ext_readmodel_oreo::type_name_hash("AP"));
    let requests: Vec<_> = warhead_fields
        .iter()
        .map(|(id, conv)| request(warhead_target, ReadSourceFamily::WarheadField, *id, *conv, 0))
        .collect();
    let results = dispatch(&sim, &combat, &requests);
    for ((id, conv), actual) in warhead_fields.iter().zip(results.iter()) {
        let conversion = conversion_from_wire(*conv as u32).unwrap();
        let expected = adapter.read_slot(&warhead_target, &SourceSpec::warhead_field(warhead_field_from_wire(*id).unwrap(), conversion));
        assert_matches(actual, expected, &format!("Warhead field {id}"));
    }
    assert_eq!(f64::from_bits(results[0].payload), 2.5);
    assert_eq!(f64::from_bits(results[1].payload), 0.5);
    assert_eq!(f64::from_bits(results[2].payload), 0.25);
    assert_eq!(results[3].payload as i64, 4);
    for index in [4usize, 5, 6, 7, 8, 10] {
        assert_eq!(results[index].payload, 1, "bool warhead field {index}");
    }
    assert_eq!(results[9].payload, 0, "AP does not author Conventional=yes");
    assert_eq!(f64::from_bits(results[11].payload), 0.5);
    let missing = dispatch(&sim, &combat, &[request(ReadTarget::type_hash(0xDEAD), ReadSourceFamily::WeaponField, 0, ReadConversion::NarrowI32, 0)]);
    assert_eq!(missing[0].status, ReadStatus::Missing as i32);
    let missing = dispatch(&sim, &combat, &[request(ReadTarget::type_hash(0xDEAD), ReadSourceFamily::WarheadField, 0, ReadConversion::F64Bits, 0)]);
    assert_eq!(missing[0].status, ReadStatus::Missing as i32);
}

#[test]
fn house_art_roster_and_mapcell_parity_with_final_slots() {
    let (rules, sim, carrier) = world_fixture();
    let port = OreoPort::new(&sim, &rules);
    let adapter = expected_port(&port);

    // House credits: packed reference and plain index both accepted; zero invalid, 7 gone.
    for (handle, expected) in [(house_reference(1), 2500), (house_reference(0), 5000), (1, 2500)] {
        let target = ReadTarget::house(handle);
        let req = request(target, ReadSourceFamily::HouseCredits, 0, ReadConversion::RawI64, 0);
        let out = dispatch(&sim, &rules, &[req]);
        assert_matches(&out[0], adapter.read_slot(&target, &SourceSpec::house_credits()), "house credits");
        assert_eq!(out[0].payload as i64, expected);
    }
    let invalid = dispatch(&sim, &rules, &[request(ReadTarget::house(0), ReadSourceFamily::HouseCredits, 0, ReadConversion::RawI64, 0)]);
    assert_eq!(invalid[0].status, ReadStatus::InvalidArgument as i32);
    let gone = dispatch(&sim, &rules, &[request(ReadTarget::house(house_reference(7)), ReadSourceFamily::HouseCredits, 0, ReadConversion::RawI64, 0)]);
    assert_eq!(gone[0].status, ReadStatus::Gone as i32);
    let snap = collect_house(&adapter, HouseId(house_reference(1)));
    assert_eq!((snap.status, snap.credits), (ReadStatus::Present, 2500));

    // Roster requests: constants, count, then bounded slots in order (mapped via ReadBatch semantics).
    let roster_target = ReadTarget::subject(carrier);
    let mut roster_requests = vec![
        request(roster_target, ReadSourceFamily::Constant, 0, ReadConversion::NarrowU32, 0),
        request(roster_target, ReadSourceFamily::Constant, 1, ReadConversion::NarrowU32, 0),
        request(roster_target, ReadSourceFamily::Reader, 19, ReadConversion::NarrowU32, 0),
    ];
    for aux in 0..5u32 {
        roster_requests.push(request(roster_target, ReadSourceFamily::RosterSlot, 0, ReadConversion::HandleU64, aux));
    }
    let roster_results = dispatch(&sim, &rules, &roster_requests);
    let expect_slots = [
        adapter.read_slot(&roster_target, &SourceSpec::constant(ConstantName::RosterSlotFirst, Conversion::NarrowU32)),
        adapter.read_slot(&roster_target, &SourceSpec::constant(ConstantName::RosterSlotCount, Conversion::NarrowU32)),
        adapter.read_slot(&roster_target, &SourceSpec::reader(19, Conversion::NarrowU32)),
        adapter.read_roster_slot(&roster_target, &SourceSpec::roster_slot("passenger", Conversion::HandleU64), 0),
        adapter.read_roster_slot(&roster_target, &SourceSpec::roster_slot("passenger", Conversion::HandleU64), 1),
        adapter.read_roster_slot(&roster_target, &SourceSpec::roster_slot("passenger", Conversion::HandleU64), 2),
        adapter.read_roster_slot(&roster_target, &SourceSpec::roster_slot("passenger", Conversion::HandleU64), 3),
        adapter.read_roster_slot(&roster_target, &SourceSpec::roster_slot("passenger", Conversion::HandleU64), 4),
    ];
    for (index, expected) in expect_slots.into_iter().enumerate() {
        assert_matches(&roster_results[index], expected, &format!("roster request {index}"));
    }
    assert_eq!((roster_results[0].payload, roster_results[1].payload), (300, 128));
    assert_eq!(roster_results[2].payload, 2, "two cargo passengers");
    assert_eq!(roster_results[3].payload, 501);
    assert_eq!(roster_results[4].payload, 502);
    assert_eq!(roster_results[5].status, ReadStatus::Gone as i32);

    // Map cell: installed real resolved grid; 21 fields match OreoPort and selected values.
    let mut terrain_sim = Simulation::new();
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
    terrain_sim.install_resolved_terrain_for_new_map(grid);
    let rules = base_rules();
    let port = OreoPort::new(&terrain_sim, &rules);
    let adapter = expected_port(&port);
    let cell_target = ReadTarget::cell(3, 5);
    let cell_fields: [(u32, ReadConversion); 21] = [
        (0, ReadConversion::NarrowU16), (1, ReadConversion::NarrowU16),
        (2, ReadConversion::NarrowU8), (3, ReadConversion::NarrowU8),
        (4, ReadConversion::NarrowU8), (5, ReadConversion::NarrowU8),
        (6, ReadConversion::NarrowI32), (7, ReadConversion::NarrowU8),
        (8, ReadConversion::NarrowU8), (9, ReadConversion::BoolNonzero),
        (10, ReadConversion::BoolNonzero), (11, ReadConversion::BoolNonzero),
        (12, ReadConversion::BoolNonzero), (13, ReadConversion::BoolNonzero),
        (14, ReadConversion::BoolNonzero), (15, ReadConversion::BoolNonzero),
        (16, ReadConversion::BoolNonzero), (17, ReadConversion::NarrowU8),
        (18, ReadConversion::NarrowU32), (19, ReadConversion::NarrowI32),
        (20, ReadConversion::NarrowU8),
    ];
    let requests: Vec<_> = cell_fields
        .iter()
        .map(|(id, conv)| request(cell_target, ReadSourceFamily::MapCellField, *id, *conv, 0))
        .collect();
    let results = dispatch(&terrain_sim, &rules, &requests);
    for ((id, conv), actual) in cell_fields.iter().zip(results.iter()) {
        let conversion = conversion_from_wire(*conv as u32).unwrap();
        let expected = adapter.read_slot(&cell_target, &SourceSpec::map_cell_field(map_cell_field_from_wire(*id).unwrap(), conversion));
        assert_matches(actual, expected, &format!("MapCell field {id}"));
    }
    assert_eq!((results[0].payload, results[1].payload), (8, 6));
    assert_eq!(results[2].payload, 3);
    assert_eq!(results[6].payload as i64, -7);
    assert_eq!(results[9].payload, 1);
    assert_eq!(results[18].payload, 0x0010_0001);
    assert_eq!(results[19].payload as i64, 123);
    let missing = dispatch(&terrain_sim, &rules, &[request(ReadTarget::cell(9, 5), ReadSourceFamily::MapCellField, 0, ReadConversion::NarrowU16, 0)]);
    assert_eq!(missing[0].status, ReadStatus::Missing as i32);

    // ART presence with real rules + bound real ART registry.
    let mut art_rules = base_rules();
    art_rules.install_art_data(ArtRegistry::from_ini(&IniFile::from_str(ART_INI)));
    let art_sim = Simulation::new();
    let port = OreoPort::new(&art_sim, &art_rules);
    let adapter = expected_port(&port);
    let art_target = ReadTarget::type_hash(oreo_ext_readmodel_oreo::type_name_hash("MTNK"));
    let requests: Vec<_> = (0..6u32)
        .map(|id| request(art_target, ReadSourceFamily::ArtPresence, id, ReadConversion::BoolNonzero, 0))
        .collect();
    let results = dispatch(&art_sim, &art_rules, &requests);
    for (index, actual) in results.iter().enumerate() {
        let expected = adapter.read_slot(&art_target, &SourceSpec::art_presence(art_field_from_wire(index as u32).unwrap(), Conversion::BoolNonzero));
        assert_matches(actual, expected, &format!("Art field {index}"));
        assert_eq!(actual.payload, 1, "MTNK declares all six cameo-family presence values");
    }
    let snap = collect_art(&adapter, oreo_ext_readmodel_oreo::type_name_hash("MTNK"));
    assert_eq!((snap.status, snap.has_cameo, snap.has_alt_cameo_picture), (ReadStatus::Present, true, true));
    let missing = dispatch(&art_sim, &art_rules, &[request(ReadTarget::type_hash(0xDEAD), ReadSourceFamily::ArtPresence, 0, ReadConversion::BoolNonzero, 0)]);
    assert_eq!(missing[0].status, ReadStatus::Missing as i32);
}

#[test]
fn install_is_set_once_and_capability_code_is_two() {
    ensure_installed();
    assert_eq!(ReadModelCallStatus::Ok as i32, 0);
    assert_eq!(ReadModelCallStatus::InvalidArgument as i32, 1);
    assert_eq!(ReadModelCallStatus::HostUnavailable as i32, 2);
    assert_eq!(ReadModelCallStatus::Limit as i32, 6);
    assert_eq!(ReadModelCallStatus::AccessRefused as i32, 7);
}

/// End-to-end S2 integration: the engine host seam (`install` +
/// `host_read_model` under its real WorldGuard) forwards to the real
/// extension-layer adapter and canonical OreoPort provider.
#[test]
fn installed_provider_is_reached_through_real_host_seam_under_world_guard() {
    ensure_installed();
    let (rules, mut sim, carrier) = world_fixture();
    let target = ReadTarget::subject(carrier);
    let hash = oreo_ext_readmodel_oreo::type_name_hash("MTNK");
    let requests = [
        to_host_request(request(target, ReadSourceFamily::Reader, 3, ReadConversion::NarrowI32, 0)),
        to_host_request(request(target, ReadSourceFamily::Reader, 26, ReadConversion::RawU64, 0)),
        to_host_request(request(
            ReadTarget::type_hash(hash),
            ReadSourceFamily::TypeField,
            2,
            ReadConversion::NarrowI32,
            0,
        )),
    ];
    let sentinel = host::OreoReadModelResult {
        status: 123,
        kind: 99,
        payload: 0xDEAD,
    };
    let mut results = [sentinel; 3];
    let status = host::with_world_guard(&mut sim, &rules, || unsafe {
        host::host_read_model(&requests, &mut results)
    });
    assert_eq!(status, ReadModelCallStatus::Ok as i32);
    assert_eq!((results[0].status, results[0].kind), (0, ReadValueKind::I64 as u32));
    assert_eq!(results[0].payload as i64, 150, "Techno health through real seam/provider");
    assert_eq!((results[1].status, results[1].kind, results[1].payload), (0, ReadValueKind::U64 as u32, hash));
    assert_eq!((results[2].status, results[2].kind), (0, ReadValueKind::I64 as u32));
    assert_eq!(results[2].payload as i64, 700, "ObjectType cost through real seam/provider");

    // Without the WorldGuard the same installed provider is never reached and
    // results stay untouched.
    let mut outside = [sentinel; 3];
    let status = unsafe { host::host_read_model(&requests, &mut outside) };
    assert_eq!(status, ReadModelCallStatus::HostUnavailable as i32);
    assert_eq!(outside[0].status, 123);
}

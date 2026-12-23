//! Fixture-only handwritten generic adapter port and custom-source registration.
//!
//! The generator never reads or emits this file. The test copy helper places
//! the production handwritten `extensions/readmodel/src/provider.rs` beside it
//! as `generic_adapter.rs`, so this fixture compiles with rustc against the
//! real lightweight generic adapter shape. Adding a field sourced from an
//! existing generic source family (for example `reader(29) narrow_u8`) requires
//! no edit here. Adding a fixture gap sourced by `custom("fixture_gap")`
//! requires only one small registered handler function here.

#[allow(unused_imports)]
#[path = "../readmodel/src/lib.rs"]
pub mod readmodel;

#[allow(dead_code)]
#[path = "generic_adapter.rs"]
mod generic_adapter;

use generic_adapter::{
    Adapter, AnimField, ArtField, ConstantName, EngineReadPort, MapCellField, ProjectileField,
    ReadTarget, TypeField, ValueSlot, WarheadField, WeaponField, custom_source_id,
};
use readmodel::*;

/// Handwritten fixture engine port: synthetic generic read families for tests.
pub struct FixturePort;

impl EngineReadPort for FixturePort {
    fn read_reader_property(&self, target: ReadTarget, property_id: i32) -> ValueSlot {
        let _ = target.subject;
        match property_id {
            26 => ValueSlot::i64(0x0123_4567_89ab_cdefu64 as i64),
            3 => ValueSlot::i64(350),
            19 => ValueSlot::i64(4),
            251 => ValueSlot::i64(6),
            20 => ValueSlot::i64(2),
            29 => ValueSlot::i64(7),
            _ => ValueSlot::unsupported(),
        }
    }

    fn read_type_field(&self, _target: ReadTarget, _field: TypeField) -> ValueSlot {
        ValueSlot::unsupported()
    }

    fn read_weapon_field(&self, _target: ReadTarget, _field: WeaponField) -> ValueSlot {
        ValueSlot::unsupported()
    }

    fn read_warhead_field(&self, _target: ReadTarget, _field: WarheadField) -> ValueSlot {
        ValueSlot::unsupported()
    }

    fn read_projectile_field(&self, _target: ReadTarget, _field: ProjectileField) -> ValueSlot {
        ValueSlot::unsupported()
    }

    fn read_anim_field(&self, _target: ReadTarget, _field: AnimField) -> ValueSlot {
        ValueSlot::unsupported()
    }

    fn read_map_cell_field(&self, _target: ReadTarget, _field: MapCellField) -> ValueSlot {
        ValueSlot::unsupported()
    }

    fn read_art_presence(&self, _target: ReadTarget, _field: ArtField) -> ValueSlot {
        ValueSlot::unsupported()
    }

    fn read_house_credits(&self, _target: ReadTarget) -> ValueSlot {
        ValueSlot::i64(1000)
    }

    fn read_constant(&self, _target: ReadTarget, _name: ConstantName) -> ValueSlot {
        ValueSlot::unsupported()
    }

    fn read_custom(&self, _target: ReadTarget, _custom_id: u32, _arg: &str) -> ValueSlot {
        ValueSlot::unsupported()
    }
}

/// Adapter factory used by fixture contract checks.
pub fn fixture_adapter(port: &FixturePort) -> Adapter<'_> {
    Adapter::new(port)
}

/// Fixture custom-source registration point; the baseline fixture declares no custom sources.
pub fn register_fixture_sources(_adapter: &mut Adapter<'_>) {}

// Keep the shared id helper and fixture constants linked in baseline builds.
#[allow(dead_code)]
fn fixture_family_marker() -> u32 {
    custom_source_id("fixture_family")
}

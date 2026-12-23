//! Fixture-only handwritten ReadModel provider stub.
//!
//! This is the handwritten engine-adapter boundary: it copies synthetic
//! "engine" values into the fixture ReadModel. The generator never reads or
//! emits this file; when a fixture field is added to the Rust model, only this
//! provider stub needs a matching handwritten assignment.

#[allow(unused_imports)]
#[path = "../readmodel/src/lib.rs"]
pub mod readmodel;

use readmodel::*;

/// Handwritten fixture provider: fills the fixture Techno snapshot from synthetic engine state.
pub fn fill_fixture_techno(subject: u64, health: i32) -> FixtureTechnoSnapshot {
    FixtureTechnoSnapshot {
        subject: ObjectId(subject),
        type_name_hash: 0x0123_4567_89ab_cdef,
        health,
        status: ReadStatus::Present,
    }
}

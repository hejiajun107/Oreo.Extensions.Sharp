//! Fixture-only ReadModel contract used by the ReadModel generator tests.
//!
//! This miniature contract mirrors the declaration conventions of
//! `extensions/readmodel/src` but is never shipped and is not part of the
//! production schema. The fixture tests add one field or one operation to a
//! temporary copy of this tree and verify that every generated layer follows.

#![forbid(unsafe_code)]
#![deny(missing_docs)]

/// Fixture ReadModel contract version.
pub const MODEL_VERSION: &str = "1.0.0-fixture";
/// Fixture ReadModel contract major.
pub const MODEL_MAJOR: u32 = 1;

pub mod ids;
pub mod status;
pub mod techno;
pub mod transport;
pub mod operation_model;

pub use ids::*;
pub use status::*;
pub use techno::*;
pub use transport::*;
pub use operation_model::*;


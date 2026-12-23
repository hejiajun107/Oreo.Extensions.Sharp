//! Fixture-only Operation/EventModel contract used by the generator tests.
//!
//! Mirrors the declaration conventions of the production
//! `operation_model/` subtree but declares only fixture operations. The
//! operation fixture test adds one fixture-only action to a temporary copy of
//! this tree and updates only the handwritten effect handler stub.

/// Fixture Operation/EventModel contract version.
pub const OP_MODEL_VERSION: &str = "1.0.0-fixture";
/// Fixture Operation/EventModel contract major.
pub const OP_MODEL_MAJOR: u32 = 1;

pub mod ids;
pub mod common;
pub mod actions;
pub mod commands;
pub mod queries;
pub mod hooks;

pub use ids::*;
pub use common::*;
pub use actions::*;
pub use commands::*;
pub use queries::*;
pub use hooks::*;


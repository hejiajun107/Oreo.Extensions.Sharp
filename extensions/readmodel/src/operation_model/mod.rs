//! Oreo Operation/EventModel contract declarations (`oreo-ext-readmodel::operation_model`).
//!
//! This module is the single canonical declaration of the curated public
//! operation, command, query and hook/event/decision surface. It contains plain
//! Rust declarations and doc tags only; there is no engine access and no
//! implementation here. The generator `tools/readmodel_gen/readmodel_gen.py`
//! parses the annotated declarations and emits typed C# proxies, request/
//! receipt/result types, descriptors, fake-host contract stubs, the machine
//! schema and the coverage table.
//!
//! # Declaration conventions (parsed by the generator)
//!
//! * [`OP_MODEL_VERSION`] and [`OP_MODEL_MAJOR`] are the only version source.
//! * `ids.rs` holds the stable numeric ids and id ranges as `pub const NAME:
//!   u32 = N;`. Operation/hook tags reference those constants symbolically, so
//!   an id is declared exactly once.
//! * `common.rs` holds shared newtypes (`/// @value <doc>`) and enums
//!   (`/// @enum <doc>` with documented variants).
//! * `actions.rs`, `commands.rs` and `queries.rs` declare one `pub struct
//!   <Name>Op { ... }` per operation. Its doc block starts with tags
//!   `@op <ID_CONST> <Name>`, `@class <ExecutionClass>`, `@target <TargetKind>`,
//!   `@schema <n>`, `@receipt <ReceiptSemantics>`, `@authority <AuthorityKind>`
//!   and `@capability <token>`; a `ReadQuery` also carries `@returns <type>
//!   <doc>`. The remaining doc lines are the operation documentation. Each
//!   struct field is one typed parameter with a `@param <range>
//!   <required|optional=<default>>` tag followed by its documentation. Ranges
//!   are `any`, `nonzero`, or an inclusive `<min>..=<max>` integer range.
//! * `hooks.rs` declares `pub struct <Name>HookPayload { ... }` with tags
//!   `@hook <ID_CONST> <Name>`, `@kind <HookKind>` and `@category
//!   <HookCategory>`, plus an optional companion `pub struct <Name>HookResult
//!   { ... }` for decision hooks. Fields are plain documented payload/result
//!   fields.
//!
//! Declarations describe mechanical surface only. The handwritten engine keeps
//! every actual effect, queue/safe-point placement, ordering/reentrancy,
//! authorization/ownership check, network replication/transport, admission/
//! dedupe/capacity policy, hook callsite/timing and decision-chain semantics.

/// Operation/EventModel contract version (major.minor.patch).
pub const OP_MODEL_VERSION: &str = "1.0.0";
/// Breaking-change major of the Operation/EventModel contract.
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


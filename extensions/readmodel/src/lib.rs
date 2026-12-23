//! Oreo ReadModel contract crate (`oreo-ext-readmodel`).
//!
//! This crate is the **single canonical declaration** of the semantic read
//! models exposed to managed extensions through the generated
//! `Oreo.Extensions.Bindings` assembly. It contains plain Rust data
//! definitions only: no engine access, no FFI and no dependencies. Engine
//! providers are handwritten adapters that fill these values; the generator
//! `tools/readmodel_gen/readmodel_gen.py` parses the annotated declarations in
//! `src/` and emits the C# binding library, descriptor tables, fake-host
//! contract stubs, the schema dump and the coverage table.
//!
//! The same crate also carries the Operation/EventModel declarations in
//! [`operation_model`] (actions, replicated commands, queries, hook/event/
//! decision signatures). The generator parses that subtree too and emits the
//! typed operation proxies, operation schema and coverage table. Neither model
//! contains engine effects: both are plain semantic contract declarations.
//!
//! # Declaration conventions (parsed by the generator)
//!
//! * [`MODEL_VERSION`] and [`MODEL_MAJOR`] below are the only version source.
//! * Every module is declared `pub mod <name>;` and re-exported with
//!   `pub use <name>::*;`.
//! * Domain modules start with `//! @domain <domain-name>` followed by the
//!   domain documentation. `ids.rs` and `status.rs` are shared support modules.
//! * A braced `pub struct` with `@id N <doc>` tagged fields is a read model
//!   snapshot. Field ids are stable, contiguous from 0 in declaration order and
//!   append-only within a model major. Field names are `snake_case` and become
//!   `PascalCase` C# properties.
//! * A tuple `pub struct Name(pub u64);` tagged `/// @value <doc>` is a
//!   semantic handle newtype.
//! * A C-like `pub enum` tagged `/// @enum <doc>` with documented variants is
//!   generated as a C# enum.
//!
//! Snapshot structs are ordinary compilable Rust value types; the tags live in
//! doc comments, so the contract stays readable as Rust and as generated C#.
//! Values are semantic only: handles, ids, integers/floats with documented
//! units, booleans, enums and status. Engine-private layout is never exposed.
//!
//! # Versioning
//!
//! [`MODEL_MAJOR`] changes only for a breaking model change (field removal,
//! field type or meaning change). Stable fields are appended within a major.
//! [`MODEL_VERSION`] is the full semantic model version; the generator hashes
//! the normalized schema so every generated artifact is traceable to one exact
//! contract revision.

#![forbid(unsafe_code)]
#![deny(missing_docs)]

/// Semantic ReadModel contract version (major.minor.patch).
pub const MODEL_VERSION: &str = "1.0.0";
/// Breaking-change major of the ReadModel contract.
pub const MODEL_MAJOR: u32 = 1;

pub mod ids;
pub mod status;
pub mod provider;
pub mod generated;
pub mod techno;
pub mod transport;
pub mod object_type;
pub mod art;
pub mod house;
pub mod weapon;
pub mod warhead;
pub mod projectile;
pub mod anim;
pub mod superweapon;
pub mod map;
pub mod config;
pub mod operation_model;

pub use ids::*;
pub use status::*;
pub use techno::*;
pub use transport::*;
pub use object_type::*;
pub use art::*;
pub use house::*;
pub use weapon::*;
pub use warhead::*;
pub use projectile::*;
pub use anim::*;
pub use superweapon::*;
pub use map::*;
pub use config::*;
pub use operation_model::*;

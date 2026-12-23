//! @domain techno
//! Fixture-only Techno snapshot domain.

use super::{ObjectId, ReadStatus};

/// Fixture semantic snapshot for one Techno.
#[derive(Debug, Clone, PartialEq)]
pub struct FixtureTechnoSnapshot {
    /// @id 0 Stable subject handle of this fixture Techno.
    pub subject: ObjectId,
    /// @id 1 FNV-1a 64-bit hash of the fixture type name.
    pub type_name_hash: u64,
    /// @id 2 Current hit points of the fixture Techno.
    pub health: i32,
    /// @id 3 Snapshot-level read outcome; fields are authoritative only when Present.
    pub status: ReadStatus,
}

//! @domain transport
//! Fixture-only transport roster summary domain.

use super::{ObjectId, ReadStatus};

/// Fixture semantic roster summary for one transport.
#[derive(Debug, Clone, PartialEq)]
pub struct FixtureTransportSnapshot {
    /// @id 0 Stable handle of the fixture transport.
    pub subject: ObjectId,
    /// @id 1 Number of fixture passengers currently carried.
    pub passenger_count: u32,
    /// @id 2 Snapshot-level read outcome; fields are authoritative only when Present.
    pub status: ReadStatus,
}

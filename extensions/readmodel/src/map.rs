//! @domain map
//! Phase 1 map-cell coordinate skeleton.
//!
//! Terrain, flags and relationships are added to this domain in a later phase;
//! the coordinate pair is already a stable semantic identity for a cell.

use crate::ReadStatus;

/// Semantic snapshot for one map cell's coordinates.
#[derive(Debug, Clone, PartialEq)]
pub struct MapCellSnapshot {
    /// @id 0 Cell X coordinate, in map cells from the west edge.
    pub cell_x: u16,
    /// @id 1 Cell Y coordinate, in map cells from the north edge.
    pub cell_y: u16,
    /// @id 2 Snapshot-level read outcome; field values are authoritative only when Present.
    pub status: ReadStatus,
}


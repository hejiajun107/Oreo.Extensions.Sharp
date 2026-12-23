//! @domain transport
//! Roster summary for a transport or garrison building.
//!
//! Phase 1 declares only the identity and aggregate counts. Individual roster
//! entries (ordered passenger subject handles and their per-pair CanEnter
//! relation) move into this domain in a later phase; they are not declared as
//! fixed manual slot ids.

use crate::{ObjectId, ReadStatus};

/// Semantic roster summary for one transport or garrison building.
#[derive(Debug, Clone, PartialEq)]
pub struct TransportSnapshot {
    /// @id 0 Stable handle of the transport or garrison building.
    pub subject: ObjectId,
    /// @id 1 Number of passengers currently carried: loaded cargo plus building garrison occupants.
    pub passenger_count: u32,
    /// @id 2 Resolved type's raw signed Passengers= hold capacity; negative and zero authored values are preserved as authored.
    pub capacity: i32,
    /// @id 3 Remaining transport space: capacity less the loaded cargo's Size=, or MaxNumberOccupants= less occupants; never negative.
    pub space_left: u32,
    /// @id 4 Zero-based index of this transport's first slot in the snapshot's global passenger roster; 0 when the roster is empty.
    pub roster_slot_first: u32,
    /// @id 5 Number of consecutive slots this transport owns in the snapshot's global passenger roster; slots [roster_slot_first, roster_slot_first + roster_slot_count) resolve to passenger subject handles.
    pub roster_slot_count: u32,
    /// @id 6 Snapshot-level read outcome; field values are authoritative only when Present.
    pub status: ReadStatus,
}


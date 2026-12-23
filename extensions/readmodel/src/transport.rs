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
    /// @source target(subject) identity
    pub subject: ObjectId,
    /// @id 1 Number of passengers currently carried: loaded cargo plus building garrison occupants.
    /// @source reader(19) narrow_u32
    pub passenger_count: u32,
    /// @id 2 Resolved type's raw signed Passengers= hold capacity; negative and zero authored values are preserved as authored.
    /// @source reader(251) narrow_i32
    pub capacity: i32,
    /// @id 3 Remaining transport space: capacity less the loaded cargo's Size=, or MaxNumberOccupants= less occupants; never negative.
    /// @source reader(20) narrow_u32
    pub space_left: u32,
    /// @id 4 Zero-based index of this transport's first slot in the snapshot's global passenger roster; 0 when the roster is empty.
    /// @source constant(roster_slot_first) narrow_u32
    pub roster_slot_first: u32,
    /// @id 5 Number of consecutive slots this transport owns in the snapshot's global passenger roster; slots [roster_slot_first, roster_slot_first + roster_slot_count) resolve to passenger subject handles.
    /// @source constant(roster_slot_count) narrow_u32
    pub roster_slot_count: u32,
    /// @id 6 Snapshot-level read outcome; field values are authoritative only when Present.
    /// @source computed(status) identity
    pub status: ReadStatus,
}

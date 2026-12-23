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

/// Bounded passenger roster for one transport or garrison building.
///
/// The roster mirrors the authoritative passenger state behind
/// [`TransportSnapshot::passenger_count`]: cargo passengers first in
/// `CargoClass` list order, then building garrison occupants in vector order.
/// It is one fixed-size list field rather than 128 scalar model fields: the
/// generated filler reads at most the occupied prefix of the 128-slot host
/// roster window and records an explicit per-slot status for every slot.
#[derive(Debug, Clone, PartialEq)]
pub struct PassengerRosterSnapshot {
    /// @id 0 Stable handle of the transport or garrison building whose roster is read.
    /// @source target(subject) identity
    pub subject: ObjectId,
    /// @id 1 Zero-based index of the first slot of the host roster window; 300 in the current native ABI.
    /// @source constant(roster_slot_first) narrow_u32
    pub slot_first: u32,
    /// @id 2 Number of consecutive slots in the host roster window; 128 in the current native ABI.
    /// @source constant(roster_slot_count) narrow_u32
    pub slot_count: u32,
    /// @id 3 Authoritative number of passengers carried (loaded cargo plus garrison occupants); roster reads are limited to this count and to the fixed window.
    /// @source reader(19) narrow_u32
    pub passenger_count: u32,
    /// @id 4 Ordered passenger subject handles for the bounded roster window; entries at or beyond passenger_count (or empty/absent slots) are zero, and slots whose status is not Present are never authoritative handles.
    /// @source roster_slot(passenger) handle_u64
    pub passenger_subjects: [ObjectId; 128],
    /// @statuses_of passenger_subjects Per-slot read outcome for passenger_subjects, in the same bounded window order: Present for an occupied subject, Missing for a slot beyond passenger_count, or the non-Present read status reported for that slot.
    pub passenger_subject_statuses: [ReadStatus; 128],
    /// @id 5 Snapshot-level read outcome of the scalar roster metadata; field values are authoritative only when Present and each element additionally requires its per-slot status to be Present.
    /// @source computed(status) identity
    pub status: ReadStatus,
}

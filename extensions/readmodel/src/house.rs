//! @domain house
//! Minimal house identity and economy snapshot.
//!
//! Phase 1 deliberately stays small: identity and the authoritative credits
//! balance. Side, color, power, alliance and defeat-state fields are added to
//! this domain in later phases.

use crate::{HouseId, ReadStatus};

/// Semantic economy snapshot for one house.
#[derive(Debug, Clone, PartialEq)]
pub struct HouseSnapshot {
    /// @id 0 Stable handle of this house.
    pub house_id: HouseId,
    /// @id 1 Current authoritative credits balance, in credits.
    pub credits: i64,
    /// @id 2 Snapshot-level read outcome; field values are authoritative only when Present.
    pub status: ReadStatus,
}


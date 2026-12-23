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
    /// @source target(house_id) identity
    pub house_id: HouseId,
    /// @id 1 Current authoritative credits balance, in credits.
    /// @source house_credits raw_i64
    pub credits: i64,
    /// @id 2 Snapshot-level read outcome; field values are authoritative only when Present.
    /// @source computed(status) identity
    pub status: ReadStatus,
}

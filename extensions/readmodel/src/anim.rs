//! @domain anim
//! Phase 1 identity skeleton for one anim instance.
//!
//! Frame/lifecycle state is added to this domain in later phases.

use crate::{ObjectId, ReadStatus};

/// Semantic identity snapshot for one anim.
#[derive(Debug, Clone, PartialEq)]
pub struct AnimSnapshot {
    /// @id 0 Stable subject handle of this anim.
    pub subject: ObjectId,
    /// @id 1 FNV-1a 64-bit hash of the interned anim type name; stable lookup key.
    pub type_name_hash: u64,
    /// @id 2 Snapshot-level read outcome; field values are authoritative only when Present.
    pub status: ReadStatus,
}


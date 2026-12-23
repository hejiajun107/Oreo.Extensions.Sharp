//! @domain config
//! Phase 1 functional-config section summary skeleton.
//!
//! Typed values, defaults/range/enum validation, explicit-empty vs missing and
//! scenario/epoch reload semantics are added in later phases. A section's
//! status already distinguishes Missing from a present section with zero keys.

use crate::ReadStatus;

/// Semantic summary for one merged functional-config section.
#[derive(Debug, Clone, PartialEq)]
pub struct ConfigSectionSnapshot {
    /// @id 0 FNV-1a 64-bit hash of the fully qualified merged section name; stable lookup key.
    pub section_name_hash: u64,
    /// @id 1 Number of merged keys present in the section; 0 is a present-but-empty section, not Missing.
    pub entry_count: u32,
    /// @id 2 Section read outcome: Present when the section resolves, Missing when it is absent (distinct from a present empty section).
    pub status: ReadStatus,
}


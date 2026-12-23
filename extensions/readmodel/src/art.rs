//! @domain art
//! Resolved ART presence flags for one object type.
//!
//! Phase 1 exposes presence only: whether a resolved ART entry provides a
//! cameo-family identifier. It deliberately exposes no filesystem path, no
//! probing result and no image contents. Resolved identifiers/text and palette
//! or anim references are added to this domain in later phases.

use crate::ReadStatus;

/// Resolved ART cameo presence flags for one object type.
#[derive(Debug, Clone, PartialEq)]
pub struct ArtSnapshot {
    /// @id 0 FNV-1a 64-bit hash of the interned type name; stable type lookup key.
    /// @source target(type_name_hash) identity
    pub type_name_hash: u64,
    /// @id 1 True when the resolved ART entry provides a primary cameo identifier (Cameo=).
    /// @source art_presence(cameo) bool_nonzero
    pub has_cameo: bool,
    /// @id 2 True when the resolved ART entry provides an alternate cameo identifier (AltCameo=).
    /// @source art_presence(alt_cameo) bool_nonzero
    pub has_alt_cameo: bool,
    /// @id 3 True when the resolved ART entry provides a primary PCX cameo identifier (CameoPCX=).
    /// @source art_presence(cameo_pcx) bool_nonzero
    pub has_cameo_pcx: bool,
    /// @id 4 True when the resolved ART entry provides an alternate PCX cameo identifier (AltCameoPCX=).
    /// @source art_presence(alt_cameo_pcx) bool_nonzero
    pub has_alt_cameo_pcx: bool,
    /// @id 5 True when the resolved ART entry provides a primary cameo picture identifier (CameoPicture=); no file is opened or probed.
    /// @source art_presence(cameo_picture) bool_nonzero
    pub has_cameo_picture: bool,
    /// @id 6 True when the resolved ART entry provides an alternate cameo picture identifier (AltCameoPicture=); no file is opened or probed.
    /// @source art_presence(alt_cameo_picture) bool_nonzero
    pub has_alt_cameo_picture: bool,
    /// @id 7 Snapshot-level read outcome; field values are authoritative only when Present.
    /// @source computed(status) identity
    pub status: ReadStatus,
}

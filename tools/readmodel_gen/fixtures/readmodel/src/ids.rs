//! Fixture-only shared semantic handles.

/// @value Fixture stable handle for one engine object. Zero means no object.
#[repr(transparent)]
#[derive(Debug, Clone, Copy, PartialEq, Eq, Hash, PartialOrd, Ord)]
pub struct ObjectId(pub u64);

/// @value Fixture stable handle for one house. Zero means no house.
#[repr(transparent)]
#[derive(Debug, Clone, Copy, PartialEq, Eq, Hash, PartialOrd, Ord)]
pub struct HouseId(pub u64);


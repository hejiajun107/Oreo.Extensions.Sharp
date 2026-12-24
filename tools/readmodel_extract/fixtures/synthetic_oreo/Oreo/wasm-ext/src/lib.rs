//! Synthetic Oreo-like fixture for readmodel_extract tests. Mirrors the real
//! table shapes with small data; never compiled as part of Oreo.

pub const TABLE_PROPERTY: i32 = 2;

/// Positional property IDs: index = ID.
pub const PROPERTIES: &[&str] = &[
    "Type",
    "Owner",
    "Health",
    "Strength",
    "ArmorMultiplier",
    "PowerOutage",
    "Shield",
    "Money",
    "Moving",
    "Sight",
];

pub fn property_id(name: &str) -> Option<i32> {
    PROPERTIES.iter().position(|n| *n == name).map(|i| i as i32)
}

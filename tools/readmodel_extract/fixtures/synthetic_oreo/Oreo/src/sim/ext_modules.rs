//! Synthetic ext_modules registry tables (same shapes as Oreo).

/// The properties `Host::get` reads.
const READABLE: &[&str] = &[
    "Type",
    "Owner",
    "Health",
    "Strength",
    "Shield",
    "Money",
    "Moving",
    "Sight",
];

/// Appendix 7.2 modifiable properties: inclusive first..=last names.
const MODIFIABLE: (&str, &str) = ("ArmorMultiplier", "PowerOutage");

/// Not a registry: kept only so the file shape resembles Oreo.
pub struct Reader<'a>(&'a ());

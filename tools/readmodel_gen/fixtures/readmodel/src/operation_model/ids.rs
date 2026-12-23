//! Fixture-only stable operation ids and reserved ranges.

/// Lowest reserved id of the fixture local deferred action range.
pub const LOCAL_ACTION_ID_MIN: u32 = 1000;
/// Highest reserved id of the fixture local deferred action range.
pub const LOCAL_ACTION_ID_MAX: u32 = 1035;
/// Lowest reserved id of the fixture replicated player command range.
pub const REPLICATED_COMMAND_ID_MIN: u32 = 1;
/// Highest reserved id of the fixture replicated player command range.
pub const REPLICATED_COMMAND_ID_MAX: u32 = 99;
/// Lowest reserved id of the fixture read query range.
pub const READ_QUERY_ID_MIN: u32 = 2001;
/// Highest reserved id of the fixture read query range.
pub const READ_QUERY_ID_MAX: u32 = 2999;
/// Lowest reserved id of the fixture hook range.
pub const HOOK_ID_MIN: u32 = 1;
/// Highest reserved id of the fixture hook range.
pub const HOOK_ID_MAX: u32 = 23;

/// Fixture LocalDeferredAction id for `FixtureHeal`.
pub const OP_FIXTURE_HEAL: u32 = 1031;


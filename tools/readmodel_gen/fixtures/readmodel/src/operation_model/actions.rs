//! Fixture-only local deferred action declarations.

/// @op OP_FIXTURE_HEAL FixtureHeal
/// @class LocalDeferredAction
/// @target Techno
/// @schema 1
/// @receipt QueuedOnly
/// @authority LocalWorld
/// @capability fixture-action.FixtureHeal
/// Fixture-only queued heal: adds a positive amount of health to the target at the safe-point drain. Queued-only; the call returns no synchronous result.
pub struct FixtureHealOp {
    /// @param 1..=1000 required
    /// Positive fixture healing amount; inclusive range 1..=1000.
    pub amount: i32,
}


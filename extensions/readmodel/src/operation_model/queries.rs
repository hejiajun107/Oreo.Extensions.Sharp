//! Semantic read-query declarations (execution class `ReadQuery`).
//!
//! Queries are synchronous, side-effect free computed relations that are not
//! already snapshot fields. The handwritten host/provider evaluates them; the
//! generated proxy validates arguments and returns the typed result with status.

use crate::ObjectId;

/// @op OP_CAN_ENTER CanEnter
/// @class ReadQuery
/// @target None
/// @schema 1
/// @receipt Synchronous
/// @authority HostReadOnly
/// @capability query.CanEnter
/// @returns bool True when the passenger may enter the transport under the current rules and transport state; false with a non-Ok status when the relation cannot be evaluated.
/// Evaluates the transport/passenger CanEnter relation for one pair of stable handles. Side-effect free; per-pair acceptance reasons are a later OperationModel/ReadModel extension.
pub struct CanEnterOp {
    /// @param nonzero required
    /// Stable handle of the passenger object.
    pub passenger: ObjectId,
    /// @param nonzero required
    /// Stable handle of the transport or garrison building.
    pub transport: ObjectId,
}


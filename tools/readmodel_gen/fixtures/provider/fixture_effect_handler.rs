//! Fixture-only handwritten operation effect handler stub.
//!
//! This is the handwritten engine-side effect/queue boundary for the fixture
//! OperationModel. The generator never reads or emits this file. Adding a
//! fixture-only operation requires declaring it in the Rust model and adding
//! its handwritten handler arm here; every public C# type/method/descriptor
//! follows from regeneration alone.

#[allow(unused_imports)]
#[path = "../readmodel/src/lib.rs"]
pub mod readmodel;

use readmodel::operation_model::*;
use readmodel::ObjectId;

/// Handwritten receipt for one fixture action accepted at the enqueue gate.
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub struct FixtureActionReceipt {
    /// Enqueue sequence number assigned by the handwritten handler.
    pub sequence: u64,
    /// True when the request was accepted at the enqueue gate; never proof of execution.
    pub accepted: bool,
}

/// Handwritten fixture effect handler: validates fixture-only bounds and returns a queued-only receipt.
pub fn enqueue_fixture_action(
    action_id: u32,
    target: ObjectId,
    amount: i32,
) -> Option<FixtureActionReceipt> {
    match action_id {
        OP_FIXTURE_HEAL => {
            let request = FixtureHealOp { amount };
            if target.0 == 0 || request.amount < 1 || request.amount > 1000 {
                return None;
            }
            Some(FixtureActionReceipt {
                sequence: 1,
                accepted: true,
            })
        }
        _ => None,
    }
}

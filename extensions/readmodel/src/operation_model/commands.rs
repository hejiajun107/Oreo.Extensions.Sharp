//! Replicated player command declarations (execution class `ReplicatedPlayerCommand`).
//!
//! Declarations only: generation produces request/receipt/result types and a
//! typed submit proxy. The handwritten engine owns issuer/authority checks,
//! OutList admission/dedupe/capacity, CommandExchange/sequenced transport,
//! DoList execution, checksum/replay/save and failure behavior. Generated code
//! does not make a command replicated by itself.

/// @op OP_GRANT_CREDITS GrantCredits
/// @class ReplicatedPlayerCommand
/// @target House
/// @schema 1
/// @receipt AcceptedTentative
/// @authority LocalIssuer
/// @capability ui-commands.GrantCredits
/// D21 GrantCredits seed: requests one engine-owned grant of authoritative credits to the local issuing house. Amount must be in 1..=500. An Accepted receipt is tentative: the intent is queued for the post-dispatch OutList drain and is NOT yet executed. Executed/Refused are reported later by the authoritative command path; observe actual credits through HouseSnapshot.Credits in a later callback, never by an optimistic local write. The handwritten engine keeps authorization, issuer, dedupe/cap, replication, checksum and replay rules.
pub struct GrantCreditsOp {
    /// @param 1..=500 required
    /// Amount of authoritative credits to grant; inclusive range 1..=500 (the D21 v1 cap).
    pub amount: i32,
}

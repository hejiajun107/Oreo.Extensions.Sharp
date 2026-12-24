//! Synthetic action tables (same literal shapes as Oreo wasm-ext).

/// Stock actions by stock number; None marks an unnamed slot.
#[rustfmt::skip]
pub const STOCK_ACTIONS: [Option<&str>; 3] = [
    None, Some("DeclareWinner"), Some("BeginProduction"),
];

pub const FIRST_ATOMIC_ACTION: i32 = 1000;

/// Atomic actions in table order; ID = FIRST_ATOMIC_ACTION + index.
#[rustfmt::skip]
pub const ATOMIC_ACTIONS: &[&str] = &[
    "FireWeapon", "Log", "Convert", "ShieldBash",
];

pub fn action_kind_name(id: i32) -> Option<Option<&'static str>> {
    if let Some(stock) = usize::try_from(id).ok().and_then(|i| STOCK_ACTIONS.get(i)) {
        return Some(*stock);
    }
    let atomic = usize::try_from(id.checked_sub(FIRST_ATOMIC_ACTION)?).ok()?;
    ATOMIC_ACTIONS.get(atomic).map(|name| Some(*name))
}

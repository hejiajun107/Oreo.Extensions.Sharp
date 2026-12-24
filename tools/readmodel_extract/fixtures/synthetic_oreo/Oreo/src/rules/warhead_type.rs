//! Synthetic WarheadType fixture: a feature-gated public field and getter are
//! deferred (not auto-eligible).

pub struct WarheadType {
    pub damage: i32,
    #[cfg(feature = "extended")]
    pub extra: i32,
}

impl WarheadType {
    pub fn damage(&self) -> i32 {
        self.damage
    }

    #[cfg(feature = "extended")]
    pub fn extra(&self) -> i32 {
        self.extra
    }
}

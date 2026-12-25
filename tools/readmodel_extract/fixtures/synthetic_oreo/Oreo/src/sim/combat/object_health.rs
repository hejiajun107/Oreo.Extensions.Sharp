//! Synthetic Health fixture (extra read-API root): private stored health with
//! by-value `self` getters, an associated constructor and a mutating setter.

#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub struct Health {
    current: i32,
}

impl Health {
    /// Construct a health value.
    pub const fn new(current: i32) -> Self {
        Self { current }
    }

    /// The signed actual health (by-value `self`, Copy-like getter).
    pub const fn current(self) -> i32 {
        self.current
    }

    pub fn set(&mut self, value: i32) {
        self.current = value;
    }

    #[cfg(test)]
    pub fn set_for_test(&mut self, value: i32) {
        self.current = value;
    }
}

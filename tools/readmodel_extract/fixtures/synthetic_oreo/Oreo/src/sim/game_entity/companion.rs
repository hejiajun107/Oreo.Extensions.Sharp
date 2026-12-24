//! Synthetic companion impl file: discovered by syn parse because it has an
//! inherent impl for the selected GameEntity type. Its own public helper type
//! is out of scope.

use super::GameEntity;

pub struct CompanionHelper {
    pub not_in_scope: i32,
}

impl GameEntity {
    /// Eligible read getter contributed by a companion module.
    pub fn companion_getter(&self) -> bool {
        self.stable_id != 0
    }

    pub fn companion_mut(&mut self) {
        self.stable_id = self.stable_id.wrapping_add(1);
    }
}

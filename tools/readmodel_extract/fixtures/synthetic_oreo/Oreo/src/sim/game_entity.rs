//! Synthetic GameEntity fixture. A companion file under sim/game_entity/ is
//! auto-discovered as an inherent-impl contributor for this selected type.

pub struct GameEntity {
    pub stable_id: u64,
    pub health: crate::sim::combat::object_health::Health,
}

impl GameEntity {
    pub fn stable_id(&self) -> u64 {
        self.stable_id
    }

    pub fn health(&self) -> i32 {
        self.health.current()
    }

    pub fn set_health(&mut self, value: i32) {
        let _ = value;
    }

    pub fn new() -> Self {
        Self {
            stable_id: 1,
            health: crate::sim::combat::object_health::Health::new(100),
        }
    }
}

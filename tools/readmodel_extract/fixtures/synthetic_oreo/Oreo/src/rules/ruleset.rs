//! Synthetic RuleSet fixture.

pub enum ScoreTheme {
    Default,
    Custom,
}

pub struct RuleSet {
    pub objects: i32,
    pub weapons: i32,
}

impl RuleSet {
    pub fn object_count(&self) -> usize {
        0
    }

    pub fn weapon_count(&self) -> usize {
        0
    }

    pub fn reset(&mut self) {
        self.objects = 0;
    }

    pub fn empty() -> Self {
        Self { objects: 0, weapons: 0 }
    }
}

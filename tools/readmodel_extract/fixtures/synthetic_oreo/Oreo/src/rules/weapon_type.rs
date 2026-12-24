//! Synthetic WeaponType fixture.

pub struct WeaponType {
    pub damage: i32,
    pub range: i32,
    hidden: u8,
}

impl WeaponType {
    pub fn damage(&self) -> i32 {
        self.damage
    }

    pub fn range(&self) -> i32 {
        self.range
    }

    pub fn from_ini(damage: i32) -> Self {
        Self { damage, range: 0, hidden: 0 }
    }
}

impl std::fmt::Display for WeaponType {
    fn fmt(&self, f: &mut std::fmt::Formatter<'_>) -> std::fmt::Result {
        write!(f, "{}", self.damage)
    }
}

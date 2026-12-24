//! Synthetic ObjectType fixture: public/private fields and every method
//! eligibility class used by the extractor tests. Parsed by syn, never compiled.

#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub enum ObjectCategory {
    Building,
    Infantry,
    Vehicle,
}

pub struct ObjectType {
    /// Hit points.
    pub strength: i32,
    pub armor: f32,
    pub category: ObjectCategory,
    pub(crate) secret: i32,
    hidden: i32,
}

impl ObjectType {
    /// Read the authored strength.
    pub fn strength(&self) -> i32 {
        self.strength
    }

    pub fn armor(&self) -> f32 {
        self.armor
    }

    pub fn category(&self) -> ObjectCategory {
        self.category
    }

    pub fn is_armored(&self) -> bool {
        true
    }

    pub fn unsupported_probe(&self) -> u8 {
        1
    }

    pub fn set_strength(&mut self, value: i32) {
        self.strength = value;
    }

    pub fn from_strength(strength: i32) -> Self {
        Self {
            strength,
            armor: 0.0,
            category: ObjectCategory::Building,
            secret: 0,
            hidden: 0,
        }
    }

    pub unsafe fn raw_read(&self) -> i32 {
        0
    }

    #[cfg(feature = "extended")]
    pub fn extended(&self) -> bool {
        true
    }

    #[cfg(test)]
    pub fn test_only(&self) -> i32 {
        0
    }

    pub(crate) fn crate_only(&self) -> i32 {
        0
    }

    fn private_helper(&self) -> i32 {
        0
    }
}

#[cfg(test)]
impl ObjectType {
    pub fn test_impl_only(&self) -> i32 {
        0
    }
}

//! Synthetic art_data fixture: data fields, lifetime generic and a facade with
//! a read getter plus mutating/associated methods.

pub struct ArtEntry {
    pub image: &'static str,
    pub frames: u32,
}

pub struct ResolvedObjectArt<'a> {
    pub name: &'a str,
}

pub struct ArtRegistry {
    entries: i32,
}

impl ArtRegistry {
    pub fn resolve(&self, name: &str) -> Option<&ArtEntry> {
        let _ = (name, self.entries);
        None
    }

    pub fn clear(&mut self) {
        self.entries = 0;
    }

    pub fn new() -> Self {
        Self { entries: 0 }
    }
}

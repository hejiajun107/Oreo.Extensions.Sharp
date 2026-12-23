//! Shared semantic handle newtypes.
//!
//! Handles are opaque stable values minted by the engine adapter; bindings must
//! not interpret their raw bit pattern. A zero value means "no handle" and is
//! never a valid subject, house or type identity.

/// @value Stable handle for one engine object (Techno, projectile, anim, ...). Zero means no object.
#[repr(transparent)]
#[derive(Debug, Clone, Copy, PartialEq, Eq, Hash, PartialOrd, Ord)]
pub struct ObjectId(pub u64);

/// @value Stable handle for one house. Zero means no house.
#[repr(transparent)]
#[derive(Debug, Clone, Copy, PartialEq, Eq, Hash, PartialOrd, Ord)]
pub struct HouseId(pub u64);

/// @value Stable handle for one resolved object type. Zero means no type.
#[repr(transparent)]
#[derive(Debug, Clone, Copy, PartialEq, Eq, Hash, PartialOrd, Ord)]
pub struct TypeId(pub u64);

/// @value Stable handle for one resolved weapon type. Zero means no weapon type.
#[repr(transparent)]
#[derive(Debug, Clone, Copy, PartialEq, Eq, Hash, PartialOrd, Ord)]
pub struct WeaponTypeId(pub u64);

/// @value Stable handle for one resolved projectile type. Zero means no projectile type.
#[repr(transparent)]
#[derive(Debug, Clone, Copy, PartialEq, Eq, Hash, PartialOrd, Ord)]
pub struct ProjectileTypeId(pub u64);

/// @value Stable handle for one resolved anim type. Zero means no anim type.
#[repr(transparent)]
#[derive(Debug, Clone, Copy, PartialEq, Eq, Hash, PartialOrd, Ord)]
pub struct AnimTypeId(pub u64);

/// @value Stable handle for one resolved superweapon type. Zero means no superweapon type.
#[repr(transparent)]
#[derive(Debug, Clone, Copy, PartialEq, Eq, Hash, PartialOrd, Ord)]
pub struct SuperWeaponTypeId(pub u64);


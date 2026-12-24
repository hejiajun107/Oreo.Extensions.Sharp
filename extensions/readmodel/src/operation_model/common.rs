//! Shared operation/event value types, execution classes and status vocabulary.
//!
//! These are semantic values only: no raw pointers, packing or engine layout.
//! Shared value newtypes and operation vocabulary enums are emitted in
//! `Generated/Operations/Common.g.cs`; the shared mod-facing semantic enums
//! (`MissionType`, `VeterancyRank`, `ModifierStat`, `ModifierOp`) are emitted
//! once in `Generated/Types/SemanticEnums.g.cs` under namespace
//! `Oreo.Extensions`, so generated Bindings and the SDK use the same CLR types.

/// @value Stable reference to one map cell in the operation wire vocabulary. Zero is not a valid cell.
#[repr(transparent)]
#[derive(Debug, Clone, Copy, PartialEq, Eq, Hash, PartialOrd, Ord)]
pub struct CellRef(pub u64);

/// @value Opaque warhead reference supplied by an engine hook callsite. Zero means no warhead reference.
#[repr(transparent)]
#[derive(Debug, Clone, Copy, PartialEq, Eq, Hash, PartialOrd, Ord)]
pub struct WarheadRef(pub u64);

/// @enum Semantic mission assignment accepted by SetMission (RFC 0002 R28/G14). Values mirror the SDK `MissionType` rules mission table. `None = 255` is declared so the wire vocabulary is complete, but it is not an assignable operation value and the generated guards reject it as well as any out-of-range cast.
#[repr(u8)]
#[derive(Debug, Clone, Copy, PartialEq, Eq, Hash)]
pub enum MissionType {
    /// Sleep / idle mission (0).
    Sleep = 0,
    /// Attack the current target (1).
    Attack = 1,
    /// Move to the current destination (2).
    Move = 2,
    /// Queued move (3).
    QMove = 3,
    /// Retreat from the current target (4).
    Retreat = 4,
    /// Guard the current position (5).
    Guard = 5,
    /// Sticky guard (6).
    Sticky = 6,
    /// Enter a transport or building (7).
    Enter = 7,
    /// Capture the target (8).
    Capture = 8,
    /// Being eaten by a mind-control style effect (9).
    Eaten = 9,
    /// Harvest resources (10).
    Harvest = 10,
    /// Area guard a region (11).
    AreaGuard = 11,
    /// Return to the refinery or rally point (12).
    Return = 12,
    /// Stop and hold (13).
    Stop = 13,
    /// Ambush from cover (14).
    Ambush = 14,
    /// Hunt enemy targets (15).
    Hunt = 15,
    /// Unload passengers (16).
    Unload = 16,
    /// Sabotage the target (17).
    Sabotage = 17,
    /// Construction yard build mission (18).
    Construction = 18,
    /// Selling the building (19).
    Selling = 19,
    /// Repair the target (20).
    Repair = 20,
    /// Rescue a friendly target (21).
    Rescue = 21,
    /// Missile flight mission (22).
    Missile = 22,
    /// Harmless idle mission (23).
    Harmless = 23,
    /// Open the structure (24).
    Open = 24,
    /// Patrol between waypoints (25).
    Patrol = 25,
    /// Paradrop approach (26).
    ParadropApproach = 26,
    /// Paradrop overfly (27).
    ParadropOverfly = 27,
    /// Deliberate attack move (28).
    Deliberate = 28,
    /// Attack-move (29).
    AttackMove = 29,
    /// Spyplane approach (30).
    SpyplaneApproach = 30,
    /// Spyplane overfly (31).
    SpyplaneOverfly = 31,
    /// Not an assignable mission: the idle/unset sentinel (255). Generated SetMission guards reject it; it exists only so the semantic table mirrors the SDK `MissionType`.
    None = 255,
}

/// @enum Veterancy rank value reported by the read model `Techno.Rank` (Host `Rank` reader 14), in percent thresholds: 0 rookie, 100 veteran, 200 elite. Values mirror the SDK `VeterancyRank`; assignment maps these to the Host Set Rank codes 0/1/2 internally.
#[derive(Debug, Clone, Copy, PartialEq, Eq, Hash)]
#[repr(i32)]
pub enum VeterancyRank {
    /// Rookie rank (0).
    Rookie = 0,
    /// Veteran rank threshold (100).
    Veteran = 100,
    /// Elite rank threshold (200).
    Elite = 200,
}

/// @enum Wired modifiable stat accepted by `Modify` (RFC 0002 R28/G14). Values mirror the SDK `ModifierStat` and the frozen `OreoProperty` stat ids; undefined casts are rejected before the host boundary.
#[derive(Debug, Clone, Copy, PartialEq, Eq, Hash)]
#[repr(i32)]
pub enum ModifierStat {
    /// Armor multiplier stat (OreoProperty.ArmorMultiplier = 38).
    ArmorMultiplier = 38,
    /// Firepower multiplier stat (OreoProperty.FirepowerMultiplier = 39).
    FirepowerMultiplier = 39,
    /// Speed multiplier stat (OreoProperty.SpeedMultiplier = 40).
    SpeedMultiplier = 40,
    /// Rate-of-fire multiplier stat (OreoProperty.ROFMultiplier = 41).
    ROFMultiplier = 41,
    /// Weapon range multiplier stat (OreoProperty.WeaponRangeMultiplier = 42).
    WeaponRangeMultiplier = 42,
    /// Weapon range additive extra stat (OreoProperty.WeaponRangeExtra = 43).
    WeaponRangeExtra = 43,
}

/// @enum Modifier operation accepted by `Modify` (RFC 0002 R28/G14). Values mirror the SDK `ModifierOp`; undefined casts are rejected before the host boundary.
#[derive(Debug, Clone, Copy, PartialEq, Eq, Hash)]
#[repr(i32)]
pub enum ModifierOp {
    /// Add the operand to the stat (0).
    Add = 0,
    /// Multiply the stat by the operand (1).
    Multiply = 1,
    /// Override the stat with the operand (2).
    Override = 2,
}

/// @enum Execution and network class of a public operation (RFC 0002 R14).
#[derive(Debug, Clone, Copy, PartialEq, Eq, Hash)]
#[repr(i32)]
pub enum ExecutionClass {
    /// Synchronous, side-effect free computed query evaluated by a host/provider.
    ReadQuery = 0,
    /// Locally queued deferred action applied at the next safe-point drain; never synchronized across peers by this declaration.
    LocalDeferredAction = 1,
    /// Authoritative player command submitted through the engine-owned command/transport path.
    ReplicatedPlayerCommand = 2,
    /// Action submitted through an approved deterministic engine mechanism; no such mechanism is generated here.
    ReplicatedDeterministicAction = 3,
    /// Local presentation/UI-only operation with no authoritative mutation.
    PresentationOnly = 4,
}

/// @enum What a generated call returns and when execution becomes authoritative (RFC 0002 R17).
#[derive(Debug, Clone, Copy, PartialEq, Eq, Hash)]
#[repr(i32)]
pub enum ReceiptSemantics {
    /// The call returns a queued-only receipt (Accepted means enqueued for the safe-point drain, not executed).
    QueuedOnly = 0,
    /// The call returns a tentative Accepted receipt; execution or refusal is reported later by the authoritative command path.
    AcceptedTentative = 1,
    /// The call returns a synchronous result; there is no receipt or deferred execution.
    Synchronous = 2,
}

/// @enum Authority/ownership boundary that decides whether an operation may run (RFC 0002 R14).
#[derive(Debug, Clone, Copy, PartialEq, Eq, Hash)]
#[repr(i32)]
pub enum AuthorityKind {
    /// The local authoritative world/simulation owns the effect; callers only enqueue.
    LocalWorld = 0,
    /// The local issuing player's house owns the request; the engine command pipeline authorizes and replicates it.
    LocalIssuer = 1,
    /// An engine-owned replicated command pipeline owns admission, ordering and execution.
    EngineCommandPipeline = 2,
    /// Read-only host/provider evaluation with no state mutation.
    HostReadOnly = 3,
}

/// @enum Semantic target kind of an operation; determines the implicit typed target argument.
#[derive(Debug, Clone, Copy, PartialEq, Eq, Hash)]
#[repr(i32)]
pub enum TargetKind {
    /// No implicit target argument; all inputs are explicit parameters.
    None = 0,
    /// World-scoped operation with no single object/house target.
    World = 1,
    /// Target is a Techno `ObjectId`.
    Techno = 2,
    /// Target is a `HouseId`.
    House = 3,
    /// Target is a `CellRef`.
    Cell = 4,
}

/// @enum Kind of a receipt produced by an operation (RFC 0002 R17).
#[derive(Debug, Clone, Copy, PartialEq, Eq, Hash)]
#[repr(i32)]
pub enum ReceiptKind {
    /// The request was accepted/queued but is not yet executed; never proof of execution.
    Accepted = 0,
    /// The authoritative path committed the effect.
    Executed = 1,
    /// The request was refused; `OperationStatus` and detail carry the typed failure.
    Refused = 2,
}

/// @enum Typed outcome status carried by operation receipts and query results.
#[derive(Debug, Clone, Copy, PartialEq, Eq, Hash)]
#[repr(i32)]
pub enum OperationStatus {
    /// The operation or query succeeded.
    Ok = 0,
    /// The caller supplied an invalid argument, handle or range value.
    InvalidArgument = 1,
    /// The host/provider is unavailable in the current runtime.
    Unavailable = 2,
    /// The host or authoritative path refused the request.
    Refused = 3,
    /// A capacity, rate or bounded-queue limit was reached.
    Limit = 4,
    /// The command/API schema version is not accepted by the host.
    VersionMismatch = 5,
    /// The operation or query is not supported by this host or target.
    Unsupported = 6,
}

/// @enum Kind of an EventModel hook signature.
#[derive(Debug, Clone, Copy, PartialEq, Eq, Hash)]
#[repr(i32)]
pub enum HookKind {
    /// Observational event callback; no decision result is returned to the engine.
    Event = 0,
    /// Decision hook that may edit the payload/result before the engine continues.
    Decision = 1,
}

/// @enum Subject category supported by an EventModel hook.
#[derive(Debug, Clone, Copy, PartialEq, Eq, Hash)]
#[repr(i32)]
pub enum HookCategory {
    /// Global/engine callback with no single subject category.
    Global = 0,
    /// Techno (infantry, unit, building, aircraft) subject hook.
    Techno = 1,
    /// Anim subject hook.
    Anim = 2,
    /// Projectile/bullet subject hook.
    Bullet = 3,
    /// House subject hook.
    House = 4,
    /// Superweapon subject hook.
    SuperWeapon = 5,
}

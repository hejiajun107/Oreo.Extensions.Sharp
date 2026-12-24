using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Text;
using Bindings = Oreo.Extensions.Bindings;
using Operations = Oreo.Extensions.Bindings.Operations;

namespace Oreo.Extensions;

/// <summary>Mission ids shared with the rules mission table.</summary>
public enum MissionType : byte
{
    None = 255,
    Sleep = 0,
    Attack = 1,
    Move = 2,
    QMove = 3,
    Retreat = 4,
    Guard = 5,
    Sticky = 6,
    Enter = 7,
    Capture = 8,
    Eaten = 9,
    Harvest = 10,
    AreaGuard = 11,
    Return = 12,
    Stop = 13,
    Ambush = 14,
    Hunt = 15,
    Unload = 16,
    Sabotage = 17,
    Construction = 18,
    Selling = 19,
    Repair = 20,
    Rescue = 21,
    Missile = 22,
    Harmless = 23,
    Open = 24,
    Patrol = 25,
    ParadropApproach = 26,
    ParadropOverfly = 27,
    Deliberate = 28,
    AttackMove = 29,
    SpyplaneApproach = 30,
    SpyplaneOverfly = 31,
}

/// <summary>
/// Veterancy rank values reported by <see cref="Techno.Rank"/> (0/100/200,
/// matching the game's veteran/elite thresholds). Assignment maps these to the
/// Host Set Rank codes 0/1/2 internally.
/// </summary>
public enum VeterancyRank : int
{
    Rookie = 0,
    Veteran = 100,
    Elite = 200,
}

/// <summary>Modifier operation used by <see cref="Techno.Modify"/>.</summary>
public enum ModifierOp : int
{
    Add = 0,
    Multiply = 1,
    Override = 2,
}

/// <summary>Wired modifiable stats shared with <c>OreoProperty</c>.</summary>
public enum ModifierStat : int
{
    ArmorMultiplier = OreoProperty.ArmorMultiplier,
    FirepowerMultiplier = OreoProperty.FirepowerMultiplier,
    SpeedMultiplier = OreoProperty.SpeedMultiplier,
    ROFMultiplier = OreoProperty.ROFMultiplier,
    WeaponRangeMultiplier = OreoProperty.WeaponRangeMultiplier,
    WeaponRangeExtra = OreoProperty.WeaponRangeExtra,
}

/// <summary>A rule-table animation type index (not a filesystem/asset path).</summary>
public readonly struct AnimType : IEquatable<AnimType>
{
    public int Index { get; }

    private AnimType(int index)
    {
        Index = index;
    }

    public static AnimType FromIndex(int index)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(index);
        return new AnimType(index);
    }

    public bool Equals(AnimType other) => Index == other.Index;
    public override bool Equals(object? obj) => obj is AnimType other && Equals(other);
    public override int GetHashCode() => Index;
    public static bool operator ==(AnimType left, AnimType right) => left.Equals(right);
    public static bool operator !=(AnimType left, AnimType right) => !left.Equals(right);
    public override string ToString() => $"AnimType({Index})";
}

/// <summary>A rule-table object type index accepted by ConvertTo/CreateObject.</summary>
public readonly struct ObjectType : IEquatable<ObjectType>
{
    public int Index { get; }

    private ObjectType(int index)
    {
        Index = index;
    }

    public static ObjectType FromIndex(int index)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(index);
        return new ObjectType(index);
    }

    public bool Equals(ObjectType other) => Index == other.Index;
    public override bool Equals(object? obj) => obj is ObjectType other && Equals(other);
    public override int GetHashCode() => Index;
    public static bool operator ==(ObjectType left, ObjectType right) => left.Equals(right);
    public static bool operator !=(ObjectType left, ObjectType right) => !left.Equals(right);
    public override string ToString() => $"ObjectType({Index})";
}

/// <summary>
/// A packed map cell reference, created with <see cref="At"/> and used by
/// <see cref="Techno.Teleport"/>, <see cref="Techno.PlayAnimation"/>,
/// <see cref="ExtensionContext.CreateObject"/> and
/// <see cref="ExtensionContext.DetonateWarhead"/>.
/// </summary>
public readonly struct MapCell : IEquatable<MapCell>
{
    public int X { get; }
    public int Y { get; }

    private MapCell(int x, int y)
    {
        X = x;
        Y = y;
    }

    public static MapCell At(int x, int y)
    {
        if ((uint)x > 0xFFFFu) throw new ArgumentOutOfRangeException(nameof(x), "Map cell X must be in 0..65535.");
        if ((uint)y > 0xFFFFu) throw new ArgumentOutOfRangeException(nameof(y), "Map cell Y must be in 0..65535.");
        return new MapCell(x, y);
    }

    internal long PackedReference => OreoRawEncoding.CellReference((uint)X, (uint)Y);

    internal static MapCell FromReference(long reference) =>
        new MapCell(OreoRawEncoding.DecodeCellX(reference), OreoRawEncoding.DecodeCellY(reference));

    public bool Equals(MapCell other) => X == other.X && Y == other.Y;
    public override bool Equals(object? obj) => obj is MapCell other && Equals(other);
    public override int GetHashCode() => HashCode.Combine(X, Y);
    public static bool operator ==(MapCell left, MapCell right) => left.Equals(right);
    public static bool operator !=(MapCell left, MapCell right) => !left.Equals(right);
    public override string ToString() => $"MapCell({X}, {Y})";
}

/// <summary>Opaque engine type reference returned by <see cref="Techno.TypeReference"/>.</summary>
public readonly record struct TypeReference(long Value)
{
    public override string ToString() => $"0x{Value:X16}";
}

/// <summary>
/// A strongly typed house reference (registration index). Obtain instances from
/// <see cref="ExtensionContext.Houses"/> or <see cref="Techno.Owner"/>.
/// </summary>
public readonly struct House : IEquatable<House>
{
    private readonly ExtensionContext? _context;
    public int Index { get; }

    internal House(ExtensionContext context, int index)
    {
        ArgumentNullException.ThrowIfNull(context);
        if ((uint)index > 0xFFFFu) throw new ArgumentOutOfRangeException(nameof(index), "House registration index must be in 0..65535.");
        _context = context;
        Index = index;
    }

    internal ExtensionContext Context => _context ?? throw new InvalidOperationException("This House value is not bound to an ExtensionContext.");
    internal bool IsBoundTo(ExtensionContext context) => _context != null && ReferenceEquals(_context, context);
    /// <summary>True when this House was obtained from an <see cref="ExtensionContext"/> (not the default value).</summary>
    internal bool IsBound => _context != null;
    internal long PackedReference => OreoRawEncoding.HouseReference((uint)Index);

    internal static House FromPackedReference(ExtensionContext context, long reference) =>
        new House(context, OreoRawEncoding.DecodeHouseIndex(reference));

    /// <summary>
    /// Read-only house credits. Returns the authoritative current balance;
    /// AddMoney commands queued in the current callback are visible only in a
    /// later callback after the safe-point drain.
    /// </summary>
    /// <remarks>
    /// Forwards live to the generated canonical <c>Oreo.Extensions.Bindings.House</c>
    /// handle built from <see cref="Index"/> (read through the generated
    /// <c>ReadState()</c> / <c>Status</c> and <c>Credits</c> fields). A non-Present
    /// canonical status throws <see cref="InvalidOperationException"/> with the
    /// frozen legacy rejection message, and a non-Int32 credits value throws the
    /// frozen out-of-range message. No manual property id is mapped here.
    /// </remarks>
    public int Credits
    {
        get
        {
            // Preserve the legacy unbound-House failure (default House) before
            // the canonical read, which has no per-context handle binding.
            _ = Context;
            // The generated House handle rejects a zero HouseId. Legacy House(0)
            // is constructible and its old reader sent the packed reference for
            // registration index 0; the canonical bridge accepts that same packed
            // reference, so preserve the historical edge case.
            Bindings.HouseId houseId = Index == 0
                ? new Bindings.HouseId(unchecked((ulong)PackedReference))
                : new Bindings.HouseId((ulong)Index);
            Bindings.HouseRecord state = new Bindings.House(houseId).ReadState();
            if (state.Status != Bindings.ReadStatus.Present)
                throw new InvalidOperationException(
                    "House.Credits failed: the host rejected the read (subject unavailable or property unsupported).");
            long value = state.Credits;
            if (value < int.MinValue || value > int.MaxValue)
                throw new InvalidOperationException($"House.Credits value {value} is outside Int32.");
            return (int)value;
        }
    }

    /// <summary>
    /// Queues AddMoney for this house (1C deferred command). Forwards through
    /// the generated <c>LocalActionProxy.AddMoney</c>; the returned receipt is
    /// queued-only and a host refusal throws the frozen legacy rejection.
    /// </summary>
    public void AddMoney(int amount)
    {
        Operations.AddMoneyOpReceipt receipt = Operations.LocalActionProxy.AddMoney(
            Context.LocalActionHost, LocalActionHandles.PackedHouse(PackedReference), amount);
        if (receipt.Kind != Operations.ReceiptKind.Accepted)
            throw new InvalidOperationException("House.AddMoney failed: the host rejected the queued action (invalid target, argument or state).");
    }

    /// <summary>
    /// Queues LaunchSuperWeapon for this house/order index through the
    /// generated <c>LocalActionProxy.LaunchSuperWeapon</c>; queued-only, and a
    /// host refusal throws the frozen legacy rejection.
    /// </summary>
    public void LaunchSuperWeapon(int orderIndex)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(orderIndex);
        Operations.LaunchSuperWeaponOpReceipt receipt = Operations.LocalActionProxy.LaunchSuperWeapon(
            Context.LocalActionHost, LocalActionHandles.PackedHouse(PackedReference), orderIndex);
        if (receipt.Kind != Operations.ReceiptKind.Accepted)
            throw new InvalidOperationException("House.LaunchSuperWeapon failed: the host rejected the queued action (invalid target, argument or state).");
    }

    /// <summary>
    /// Queues AllowType for this house through the generated
    /// <c>LocalActionProxy.AllowType</c>; queued-only, and a host refusal
    /// throws the frozen legacy rejection.
    /// </summary>
    public void AllowType(ObjectType type)
    {
        Operations.AllowTypeOpReceipt receipt = Operations.LocalActionProxy.AllowType(
            Context.LocalActionHost,
            LocalActionHandles.PackedHouse(PackedReference),
            LocalActionHandles.Type(type.Index));
        if (receipt.Kind != Operations.ReceiptKind.Accepted)
            throw new InvalidOperationException("House.AllowType failed: the host rejected the queued action (invalid target, argument or state).");
    }

    public bool Equals(House other) => ReferenceEquals(_context, other._context) && Index == other.Index;
    public override bool Equals(object? obj) => obj is House other && Equals(other);
    public override int GetHashCode() => HashCode.Combine(_context, Index);
    public static bool operator ==(House left, House right) => left.Equals(right);
    public static bool operator !=(House left, House right) => !left.Equals(right);
    public override string ToString() => $"House({Index})";
}

/// <summary>Indexer for engine house registration indices: <c>context.Houses[1]</c>.</summary>
public readonly struct HouseCollection
{
    private readonly ExtensionContext _context;
    internal HouseCollection(ExtensionContext context) => _context = context;
    public House this[int registrationIndex] => new House(_context, registrationIndex);
}

/// <summary>
/// A strongly typed techno (unit/infantry/aircraft/building) handle. State is
/// exposed as properties; actions are verbs. Reads always return the
/// authoritative current value; property setters and action methods only queue
/// 1C deferred commands, so the same callback still reads the old value.
/// Invalid arguments throw <see cref="ArgumentOutOfRangeException"/>; a write
/// rejected by the host throws <see cref="InvalidOperationException"/>.
/// <para>
/// RFC 0002 Phase 2 (read-only slice): every property whose field is covered by
/// the generated canonical model forwards live to
/// <c>Oreo.Extensions.Bindings.Techno</c> built from <see cref="Subject"/>; no
/// read-only property id is mapped by hand here. Required fields require the
/// generated aggregate status to be Present; optional fields additionally
/// require their companion <c>*Status</c> to be Present. Any non-Present
/// status throws <see cref="InvalidOperationException"/> with the frozen legacy
/// rejection message. As with generated handles, forwarding reads through the
/// process-wide read-model port installed by the most recently constructed
/// <see cref="ExtensionContext"/>.
/// </para>
/// </summary>
public readonly struct Techno : IEquatable<Techno>
{
    private readonly ExtensionContext? _context;
    public ulong Subject { get; }

    internal Techno(ExtensionContext context, ulong subject)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (subject == 0) throw new ArgumentOutOfRangeException(nameof(subject), "Subject handle 0 is not a techno.");
        _context = context;
        Subject = subject;
    }

    internal ExtensionContext Context => _context ?? throw new InvalidOperationException("This Techno value is not bound to an ExtensionContext.");
    internal bool IsBoundTo(ExtensionContext context) => _context != null && ReferenceEquals(_context, context);
    /// <summary>True when this Techno was obtained from an <see cref="ExtensionContext"/> (not the default value).</summary>
    internal bool IsBound => _context != null;

    private long Get(int property, string operation) => Context.GetRaw((long)Subject, property, operation);

    private void Set(int property, long value, string operation) =>
        Context.SetRaw((long)Subject, property, value, operation);

    /// <summary>
    /// Live read through the generated canonical bindings handle. Returns the
    /// generated snapshot only when its aggregate required-field status is
    /// Present; otherwise throws the frozen legacy read-rejection exception.
    /// </summary>
    private Bindings.TechnoRecord ReadBindings(string operation)
    {
        // Preserve the legacy unbound-Techno failure (default Techno) before
        // the canonical read, which has no per-context handle binding.
        _ = Context;
        Bindings.TechnoRecord state = new Bindings.Techno(new Bindings.ObjectId(Subject)).ReadState();
        if (state.Status != Bindings.ReadStatus.Present)
            throw ReadRejected(operation);
        return state;
    }

    /// <summary>
    /// Validates an optional canonical field's companion status; a non-Present
    /// status is never treated as a successful default value.
    /// </summary>
    private static void RequirePresent(Bindings.ReadStatus status, string operation)
    {
        if (status != Bindings.ReadStatus.Present)
            throw ReadRejected(operation);
    }

    /// <summary>Frozen legacy GetRaw rejection message and exception type.</summary>
    private static InvalidOperationException ReadRejected(string operation) =>
        new InvalidOperationException(
            $"{operation} failed: the host rejected the read (subject unavailable or property unsupported).");

    /// <summary>
    /// Forwards the read-only getter to the generated canonical
    /// <c>Oreo.Extensions.Bindings.Techno</c>; the setter remains a legacy
    /// queued write.
    /// </summary>
    public int Health
    {
        get => ReadBindings("Techno.Health").Health;
        set
        {
            ArgumentOutOfRangeException.ThrowIfNegative(value);
            Set(OreoProperty.Health, value, "Techno.Health");
        }
    }

    /// <summary>
    /// Health as a percentage of Strength. Returned as Int64 because a legal
    /// extreme Health value can exceed Int32 when Strength is small. Assigning
    /// a negative value throws ArgumentOutOfRangeException.
    /// </summary>
    /// <remarks>
    /// Forwards the read-only getter to the generated canonical
    /// <c>Oreo.Extensions.Bindings.Techno</c>; the setter remains a legacy
    /// queued write.
    /// </remarks>
    public long HealthPercent
    {
        get => ReadBindings("Techno.HealthPercent").HealthPercent;
        set
        {
            ArgumentOutOfRangeException.ThrowIfNegative(value);
            Set(OreoProperty.HealthPercent, value, "Techno.HealthPercent");
        }
    }

    /// <summary>Resolved type's maximum Strength in hit points; 0 when the type cannot be resolved. Forwards to the generated canonical <c>Oreo.Extensions.Bindings.Techno</c>.</summary>
    public int Strength => ReadBindings("Techno.Strength").Strength;

    /// <summary>Object category code of the resolved type. Forwards to the generated canonical <c>Oreo.Extensions.Bindings.Techno</c>.</summary>
    // Legacy Host `Category` (Reader 2) reports the live entity's
    // EntityCategory (Unit 0, Infantry 1, Structure 2, Aircraft 3), while the
    // canonical generated binding `category` is the resolved ObjectType classification
    // (Infantry 0, Vehicle 1, Aircraft 2, Building 3). The two enums are
    // adjacent-transposed, so the legacy bootstrap getter converts the
    // canonical value to keep its pre-RFC0002 observable behavior; canonical
    // Bindings.Techno.Category remains the resolved-type code.
    public int Category => ReadBindings("Techno.Category").Category ^ 1;

    /// <summary>World X coordinate in leptons as Host property <c>X</c>: cell X * 256 plus the sub-cell offset. Forwards to the generated canonical <c>Oreo.Extensions.Bindings.Techno</c> field <c>X</c>.</summary>
    public long X => ReadBindings("Techno.X").X;

    /// <summary>World Y coordinate in leptons as Host property <c>Y</c>: cell Y * 256 plus the sub-cell offset. Forwards to the generated canonical <c>Oreo.Extensions.Bindings.Techno</c> field <c>Y</c>.</summary>
    public long Y => ReadBindings("Techno.Y").Y;

    /// <summary>Exact stored Z coordinate in leptons as Host property <c>Z</c>, or 0 when the position retains none. Forwards to the generated canonical <c>Oreo.Extensions.Bindings.Techno</c> field <c>Z</c>.</summary>
    public long Z => ReadBindings("Techno.Z").Z;

    /// <summary>True while the object's cloak is active (cloaked or cloaking). Forwards to the generated canonical <c>Oreo.Extensions.Bindings.Techno</c>.</summary>
    public bool Cloaked => ReadBindings("Techno.Cloaked").Cloaked;

    /// <summary>Attack target reference as Host property <c>Target</c>: 0 for none, a raw subject id for an entity target, or a packed cell reference for a cell target. Forwards to the generated canonical <c>Oreo.Extensions.Bindings.Techno</c> field <c>TargetReference</c>.</summary>
    public long TargetReference => ReadBindings("Techno.TargetReference").TargetReference;

    /// <summary>Opaque packed TechnoType reference as Host property <c>Type</c> (0 when no type handle resolves). Forwards to the generated canonical <c>Oreo.Extensions.Bindings.Techno</c> field <c>TypeReference</c>.</summary>
    public TypeReference TypeReference => new TypeReference(ReadBindings("Techno.TypeReference").TypeReference);

    /// <summary>FNV-1a 64-bit hash of the interned type name. Forwards to the generated canonical <c>Oreo.Extensions.Bindings.Techno</c>.</summary>
    public ulong TypeNameHash => ReadBindings("Techno.TypeNameHash").TypeNameHash;

    /// <summary>
    /// Read-only experience: the object's veterancy value in percent (100 is
    /// veteran, 200 is elite). Forwards to the generated canonical
    /// <c>Oreo.Extensions.Bindings.Techno</c> field <c>ExperiencePercent</c>
    /// (the frozen SDK member name is unchanged).
    /// </summary>
    public long Experience => ReadBindings("Techno.Experience").ExperiencePercent;

    /// <summary>
    /// Read-only storage: the miner's hold, or a slave's cargo, in bales.
    /// Forwards to the generated canonical <c>Oreo.Extensions.Bindings.Techno</c>.
    /// </summary>
    public long Storage => ReadBindings("Techno.Storage").Storage;

    /// <summary>
    /// Read-only transport relation: the raw carrier subject id, 0 when this
    /// object is not inside a transport, or the inside-transport subject id
    /// (the transport or garrisoned building). The value is a raw subject id,
    /// not a bound <see cref="Techno"/>. Forwards to the generated canonical
    /// <c>Oreo.Extensions.Bindings.Techno</c> (<c>TransportSubject</c> handle).
    /// </summary>
    public long TransportSubject => (long)ReadBindings("Techno.TransportSubject").TransportSubject.Value;

    /// <summary>
    /// Read-only passenger count: the loaded cargo count plus any building's
    /// garrison occupants. Forwards to the generated canonical
    /// <c>Oreo.Extensions.Bindings.Techno</c>.
    /// </summary>
    public long PassengerCount => ReadBindings("Techno.PassengerCount").PassengerCount;

    /// <summary>
    /// Read-only transport space left: <c>Passengers=</c> less the loaded
    /// cargo's total <c>Size=</c>, or a garrison's <c>MaxNumberOccupants=</c>
    /// less its occupants; never negative. Forwards to the generated canonical
    /// <c>Oreo.Extensions.Bindings.Techno</c>.
    /// </summary>
    public long TransportSpaceLeft => ReadBindings("Techno.TransportSpaceLeft").TransportSpaceLeft;

    /// <summary>
    /// Read-only generic host property <c>DisguiseType</c> (property 23) as an
    /// unsigned raw value, 0 when undisguised. The host returns the disguised
    /// type's packed type reference (the same encoding family as
    /// <see cref="TypeReference"/>), not property 26's FNV-1a name hash.
    /// Forwards to the generated canonical
    /// <c>Oreo.Extensions.Bindings.Techno</c> optional field
    /// <c>DisguiseTypeReference</c>: the value is returned only when
    /// <c>DisguiseTypeReferenceStatus</c> is Present; any other status (for
    /// example Unsupported for a Mirage disguised as terrain) throws
    /// <see cref="InvalidOperationException"/> like the old refused host read,
    /// never a silent 0.
    /// </summary>
    public ulong DisguiseTypeReference
    {
        get
        {
            Bindings.TechnoRecord state = ReadBindings("Techno.DisguiseTypeReference");
            RequirePresent(state.DisguiseTypeReferenceStatus, "Techno.DisguiseTypeReference");
            return state.DisguiseTypeReference;
        }
    }

    /// <summary>
    /// Read-only generic host property <c>DisguiseOwner</c> (property 24): the
    /// house the current disguise belongs to. Undisguised (a zero reference)
    /// decodes like <see cref="Owner"/>, to registration index 0. Forwards to
    /// the generated canonical <c>Oreo.Extensions.Bindings.Techno</c> handle
    /// field <c>DisguiseOwner</c> and decodes it with the frozen raw house
    /// reference mapping.
    /// </summary>
    public House DisguiseOwner =>
        House.FromPackedReference(Context, (long)ReadBindings("Techno.DisguiseOwner").DisguiseOwner.Value);

    /// <summary>
    /// Read-only body facing byte (0..255, as map facings store it). Forwards
    /// to the generated canonical <c>Oreo.Extensions.Bindings.Techno</c>.
    /// </summary>
    public long Facing => ReadBindings("Techno.Facing").Facing;

    /// <summary>
    /// Read-only turret facing byte (0..255); a building reports its body
    /// facing. Forwards to the generated canonical
    /// <c>Oreo.Extensions.Bindings.Techno</c> optional field: the value is
    /// returned only when <c>TurretFacingStatus</c> is Present; any other
    /// status (for example Unsupported when the type has no turret) throws
    /// <see cref="InvalidOperationException"/> like the old refused host read,
    /// never a silent 0.
    /// </summary>
    public long TurretFacing
    {
        get
        {
            Bindings.TechnoRecord state = ReadBindings("Techno.TurretFacing");
            RequirePresent(state.TurretFacingStatus, "Techno.TurretFacing");
            return state.TurretFacing;
        }
    }

    /// <summary>
    /// Read-only bound armor index of the type (not an armor multiplier).
    /// Forwards to the generated canonical <c>Oreo.Extensions.Bindings.Techno</c>.
    /// </summary>
    public int ArmorType => ReadBindings("Techno.ArmorType").ArmorType;

    /// <summary>
    /// Read-only door state: true while the object's door is not closed (a
    /// <c>WeaponsFactory=</c> or <c>Gate=</c> building, or a vehicle with
    /// <c>Passengers=</c>). Forwards to the generated canonical
    /// <c>Oreo.Extensions.Bindings.Techno</c> optional field: the value is
    /// returned only when <c>DoorOpenStatus</c> is Present; any other status
    /// throws <see cref="InvalidOperationException"/> like the old refused host
    /// read, never a silent false.
    /// </summary>
    public bool DoorOpen
    {
        get
        {
            Bindings.TechnoRecord state = ReadBindings("Techno.DoorOpen");
            RequirePresent(state.DoorOpenStatus, "Techno.DoorOpen");
            return state.DoorOpen;
        }
    }

    /// <summary>
    /// Read-only animation state: true for a building whose working body
    /// animation is active. Forwards to the generated canonical
    /// <c>Oreo.Extensions.Bindings.Techno</c> optional field: the value is
    /// returned only when <c>AnimatingStatus</c> is Present; any other status
    /// (for example Unsupported for a non-structure) throws
    /// <see cref="InvalidOperationException"/> like the old refused host read,
    /// never a silent false.
    /// </summary>
    public bool Animating
    {
        get
        {
            Bindings.TechnoRecord state = ReadBindings("Techno.Animating");
            RequirePresent(state.AnimatingStatus, "Techno.Animating");
            return state.Animating;
        }
    }

    /// <summary>
    /// Read-only transport hold capacity: the resolved type's raw signed
    /// <c>Passengers=</c> value. Negative and zero native values are preserved
    /// as authored; this is the type capacity, not the loaded rider count
    /// reported by <see cref="PassengerCount"/>. Forwards to the generated
    /// canonical <c>Oreo.Extensions.Bindings.Techno</c>.
    /// </summary>
    public int PassengerCapacity => ReadBindings("Techno.PassengerCapacity").PassengerCapacity;

    /// <summary>
    /// Read-only resolved type's <c>SizeLimit=</c> binary64 value, decoded from
    /// the raw IEEE-754 bits returned by the host. The host returns 0 (+0.0)
    /// when the object's type cannot be resolved. Forwards to the generated
    /// canonical <c>Oreo.Extensions.Bindings.Techno</c>.
    /// </summary>
    public double SizeLimit => ReadBindings("Techno.SizeLimit").SizeLimit;

    /// <summary>
    /// Read-only type insignificance: true when the resolved type authors
    /// <c>Insignificant=yes</c>. This reads type metadata, not a per-object
    /// flag. Forwards to the generated canonical
    /// <c>Oreo.Extensions.Bindings.Techno</c> field <c>Insignificant</c> (the
    /// frozen SDK member name is unchanged).
    /// </summary>
    public bool TypeInsignificant => ReadBindings("Techno.TypeInsignificant").Insignificant;

    /// <summary>
    /// Read-only type scoring exclusion: true when the resolved type authors
    /// <c>DontScore=yes</c>. This reads type metadata, not end-of-match score
    /// state. Forwards to the generated canonical
    /// <c>Oreo.Extensions.Bindings.Techno</c> field <c>DontScore</c> (the
    /// frozen SDK member name is unchanged).
    /// </summary>
    public bool TypeDontScore => ReadBindings("Techno.TypeDontScore").DontScore;

    /// <summary>
    /// Reads one loaded passenger or garrison occupant of this object by roster
    /// index. Forwards to the generated canonical
    /// <c>Oreo.Extensions.Bindings.PassengerRoster</c> roster binding, whose
    /// bounded list source family resolves the host roster window generically
    /// (cargo passengers first in CargoClass list order, then a building's
    /// garrison occupants in their vector order).
    /// </summary>
    /// <param name="index">
    /// Zero-based roster index. Negative indices, and indices at or beyond
    /// <see cref="PassengerCount"/>, return <c>false</c> with
    /// <paramref name="passenger"/> set to <c>default</c> without reading a
    /// slot property.
    /// </param>
    /// <param name="passenger">
    /// The bound <see cref="Techno"/> for the occupied slot (same
    /// <see cref="ExtensionContext"/> as this handle), or <c>default</c> when
    /// this method returns <c>false</c>.
    /// </param>
    /// <returns>
    /// <c>true</c> when the slot holds a nonzero passenger subject;
    /// <c>false</c> for an out-of-range index or an empty slot.
    /// </returns>
    /// <remarks>
    /// <para>
    /// The generated roster model exposes a bounded fixed-size list of 128
    /// slots (the native host roster window). An index inside
    /// <see cref="PassengerCount"/> but outside that window is not addressable
    /// and throws <see cref="InvalidOperationException"/>.
    /// </para>
    /// <para>
    /// Host read failures are not reported as an empty roster. An older host
    /// without the roster slots, a refused read, or any other failed slot or
    /// count read throws <see cref="InvalidOperationException"/> from the
    /// generated binding, like other typed reads. Pending queued commands are
    /// never overlaid on the read.
    /// </para>
    /// </remarks>
    public bool TryGetPassenger(int index, out Techno passenger)
    {
        passenger = default;
        // Preserve the legacy negative-index short circuit (no context or host
        // access) and the unbound/default-Techno failure before forwarding.
        if (index < 0) return false;
        _ = Context;
        var roster = new Bindings.PassengerRoster(new Bindings.ObjectId(Subject));
        if (!roster.TryGetPassenger(index, out Bindings.ObjectId subject))
        {
            passenger = default;
            return false;
        }
        passenger = new Techno(Context, subject.Value);
        return true;
    }

    /// <summary>
    /// Enumerates this object's loaded passengers and garrison occupants as
    /// bound <see cref="Techno"/> handles in roster order: cargo passengers
    /// first in CargoClass list order, then building garrison occupants in
    /// vector order. Forwards to the generated canonical
    /// <c>Oreo.Extensions.Bindings.PassengerRoster</c> binding; the snapshot
    /// is capped at the generated bounded roster list's 128 slots.
    /// </summary>
    /// <returns>
    /// A snapshot list of passengers bound to the same
    /// <see cref="ExtensionContext"/>; empty when <see cref="PassengerCount"/>
    /// is zero. Slots that report no subject or a non-Present per-slot status
    /// are skipped.
    /// </returns>
    /// <exception cref="InvalidOperationException">
    /// The host rejected the <see cref="PassengerCount"/> read or a roster
    /// slot read (for example an older host without these properties, or a
    /// refused read). Host failures are not silently turned into an empty
    /// list.
    /// </exception>
    public IReadOnlyList<Techno> GetPassengers()
    {
        // Preserve the legacy unbound/default-Techno failure before forwarding.
        _ = Context;
        var roster = new Bindings.PassengerRoster(new Bindings.ObjectId(Subject));
        IReadOnlyList<Bindings.ObjectId> subjects = roster.GetPassengers();
        if (subjects.Count == 0) return Array.Empty<Techno>();
        var passengers = new List<Techno>(subjects.Count);
        for (int index = 0; index < subjects.Count; index++)
            passengers.Add(new Techno(Context, subjects[index].Value));
        return passengers.AsReadOnly();
    }

    /// <summary>
    /// Current map cell. Forwards to the generated canonical
    /// <c>Oreo.Extensions.Bindings.Techno</c> packed <c>CellReference</c>
    /// field and decodes it with the frozen raw cell reference mapping.
    /// </summary>
    public MapCell Cell => MapCell.FromReference(ReadBindings("Techno.Cell").CellReference);

    /// <summary>
    /// Owning house. The getter forwards live to the generated canonical
    /// <c>Oreo.Extensions.Bindings.Techno</c> owner handle and decodes it to a
    /// bound <see cref="House"/>; the setter remains a legacy queued write.
    /// </summary>
    public House Owner
    {
        get => House.FromPackedReference(Context, (long)ReadBindings("Techno.Owner").Owner.Value);
        set
        {
            if (!value.IsBoundTo(Context))
                throw new ArgumentException("House must be bound to the same ExtensionContext (default/foreign House is rejected).", nameof(value));
            Set(OreoProperty.Owner, value.PackedReference, "Techno.Owner");
        }
    }

    public MissionType Mission
    {
        get
        {
            int raw = checked((int)ReadBindings("Techno.Mission").Mission);
            if (raw < 0 || raw > 255 || !Enum.IsDefined(typeof(MissionType), (byte)raw))
                throw new InvalidOperationException($"Engine returned unknown mission id {raw}.");
            return (MissionType)raw;
        }
        set
        {
            if (value == MissionType.None || !Enum.IsDefined(typeof(MissionType), value))
                throw new ArgumentOutOfRangeException(nameof(value), $"Mission {value} cannot be assigned.");
            Set(OreoProperty.Mission, (byte)value, "Techno.Mission");
        }
    }

    public VeterancyRank Rank
    {
        get
        {
            int raw = checked((int)ReadBindings("Techno.Rank").Rank);
            if (!Enum.IsDefined(typeof(VeterancyRank), raw))
                throw new InvalidOperationException($"Engine returned unknown rank id {raw}.");
            return (VeterancyRank)raw;
        }
        set
        {
            int raw = value switch
            {
                VeterancyRank.Rookie => 0,
                VeterancyRank.Veteran => 1,
                VeterancyRank.Elite => 2,
                _ => throw new ArgumentOutOfRangeException(nameof(value), $"Unknown rank {value}."),
            };
            Set(OreoProperty.Rank, raw, "Techno.Rank");
        }
    }

    /// <summary>
    /// Current ammo. Reading returns 0 for an object without an ammo store.
    /// Assignment requires an object with an ammo store and is clamped by the
    /// host to the current maximum at drain (assigning 999 with max 20 stores
    /// 20); a host refusal (for example a no-ammo object) throws
    /// InvalidOperationException even when assigning 0.
    /// </summary>
    public int Ammo
    {
        get => checked((int)ReadBindings("Techno.Ammo").Ammo);
        set
        {
            ArgumentOutOfRangeException.ThrowIfNegative(value);
            Set(OreoProperty.Ammo, value, "Techno.Ammo");
        }
    }

    /// <summary>
    /// Queues Heal (positive amount) through the generated
    /// <c>LocalActionProxy.Heal</c>; queued-only, and a host refusal throws the
    /// frozen legacy rejection.
    /// </summary>
    public void Heal(int amount)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(amount);
        Operations.HealOpReceipt receipt = Operations.LocalActionProxy.Heal(
            Context.LocalActionHost, LocalActionHandles.Object(Subject), amount);
        if (receipt.Kind != Operations.ReceiptKind.Accepted)
            throw new InvalidOperationException("Techno.Heal failed: the host rejected the queued action (invalid target, argument or state).");
    }

    /// <summary>
    /// Queues Damage (non-negative amount; real warhead/armor settlement
    /// happens at drain) through the generated <c>LocalActionProxy.Damage</c>;
    /// queued-only, and a host refusal throws the frozen legacy rejection.
    /// </summary>
    public void Damage(int amount)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(amount);
        Operations.DamageOpReceipt receipt = Operations.LocalActionProxy.Damage(
            Context.LocalActionHost, LocalActionHandles.Object(Subject), amount);
        if (receipt.Kind != Operations.ReceiptKind.Accepted)
            throw new InvalidOperationException("Techno.Damage failed: the host rejected the queued action (invalid target, argument or state).");
    }

    /// <summary>Queues Kill (C4Warhead direct damage) through the generated <c>LocalActionProxy.Kill</c>; queued-only.</summary>
    public void Kill()
    {
        Operations.KillOpReceipt receipt = Operations.LocalActionProxy.Kill(
            Context.LocalActionHost, LocalActionHandles.Object(Subject));
        if (receipt.Kind != Operations.ReceiptKind.Accepted)
            throw new InvalidOperationException("Techno.Kill failed: the host rejected the queued action (invalid target, argument or state).");
    }

    /// <summary>Queues Remove (UnInit at the safe point) through the generated <c>LocalActionProxy.Remove</c>; queued-only.</summary>
    public void Remove()
    {
        Operations.RemoveOpReceipt receipt = Operations.LocalActionProxy.Remove(
            Context.LocalActionHost, LocalActionHandles.Object(Subject));
        if (receipt.Kind != Operations.ReceiptKind.Accepted)
            throw new InvalidOperationException("Techno.Remove failed: the host rejected the queued action (invalid target, argument or state).");
    }

    /// <summary>Queues Teleport to a map cell through the generated <c>LocalActionProxy.Teleport</c>; queued-only.</summary>
    public void Teleport(MapCell destination)
    {
        Operations.TeleportOpReceipt receipt = Operations.LocalActionProxy.Teleport(
            Context.LocalActionHost,
            LocalActionHandles.Object(Subject),
            LocalActionHandles.PackedCell(destination.PackedReference));
        if (receipt.Kind != Operations.ReceiptKind.Accepted)
            throw new InvalidOperationException("Techno.Teleport failed: the host rejected the queued action (invalid target, argument or state).");
    }

    /// <summary>
    /// Queues FireWeapon at the current attack target (weapon slot 0 or 1)
    /// through the generated <c>LocalActionProxy.FireWeapon</c>; queued-only,
    /// and a host refusal throws the frozen legacy rejection.
    /// </summary>
    public void FireWeapon(int weaponSlot = 0)
    {
        if (weaponSlot is not (0 or 1))
            throw new ArgumentOutOfRangeException(nameof(weaponSlot), "Weapon slot must be 0 or 1.");
        Operations.FireWeaponOpReceipt receipt = Operations.LocalActionProxy.FireWeapon(
            Context.LocalActionHost, LocalActionHandles.Object(Subject), weaponSlot);
        if (receipt.Kind != Operations.ReceiptKind.Accepted)
            throw new InvalidOperationException("Techno.FireWeapon failed: the host rejected the queued action (invalid target, argument or state).");
    }

    /// <summary>
    /// Queues Convert to another rule-table object type index through the
    /// generated <c>LocalActionProxy.ConvertTo</c>; queued-only, and a host
    /// refusal throws the frozen legacy rejection.
    /// </summary>
    public void ConvertTo(ObjectType type)
    {
        Operations.ConvertToOpReceipt receipt = Operations.LocalActionProxy.ConvertTo(
            Context.LocalActionHost,
            LocalActionHandles.Object(Subject),
            LocalActionHandles.Type(type.Index));
        if (receipt.Kind != Operations.ReceiptKind.Accepted)
            throw new InvalidOperationException("Techno.ConvertTo failed: the host rejected the queued action (invalid target, argument or state).");
    }

    /// <summary>
    /// Queues a new animation at the techno's current cell (SpawnAnim) through
    /// the generated <c>LocalActionProxy.PlayAnimation</c>. The host-backed
    /// bridge preserves the legacy enqueue-time cell read: a rejected cell read
    /// throws the frozen read-rejection message, a rejected enqueue the frozen
    /// queued-action rejection. Queued-only (never executed synchronously).
    /// </summary>
    public void PlayAnimation(AnimType animation)
    {
        Operations.PlayAnimationOpReceipt receipt = Operations.LocalActionProxy.PlayAnimation(
            Context.LocalActionHost,
            LocalActionHandles.Object(Subject),
            LocalActionHandles.Animation(animation.Index));
        if (receipt.Kind == Operations.ReceiptKind.Accepted) return;
        if (receipt.Status == Operations.OperationStatus.Unavailable)
            throw new InvalidOperationException("Techno.PlayAnimation failed: the host rejected the read (subject unavailable or property unsupported).");
        throw new InvalidOperationException("Techno.PlayAnimation failed: the host rejected the queued action (invalid target, argument or state).");
    }

    /// <summary>
    /// Queues an animation attached to this techno (AttachAnim) through the
    /// generated <c>LocalActionProxy.AttachAnimation</c>; queued-only, and a
    /// host refusal throws the frozen legacy rejection.
    /// </summary>
    public void AttachAnimation(AnimType animation)
    {
        Operations.AttachAnimationOpReceipt receipt = Operations.LocalActionProxy.AttachAnimation(
            Context.LocalActionHost,
            LocalActionHandles.Object(Subject),
            LocalActionHandles.Animation(animation.Index));
        if (receipt.Kind != Operations.ReceiptKind.Accepted)
            throw new InvalidOperationException("Techno.AttachAnimation failed: the host rejected the queued action (invalid target, argument or state).");
    }

    /// <summary>
    /// Queues a timed stat modifier (former Modify action/TryModify) through
    /// the generated <c>LocalActionProxy.Modify</c>; queued-only, the real
    /// modifier handle is not returned to scripts. Use frames/group to manage
    /// it; a host refusal throws the frozen legacy rejection. Validation of
    /// the enum members and of the optional source binding keeps the frozen
    /// legacy messages; frames/group values are forwarded as authored.
    /// </summary>
    public void Modify(ModifierStat stat, ModifierOp op, long value, int frames = -1, int group = 0, Techno? source = null)
    {
        if (!Enum.IsDefined(stat)) throw new ArgumentOutOfRangeException(nameof(stat), $"Unknown modifier stat {stat}.");
        if (!Enum.IsDefined(op)) throw new ArgumentOutOfRangeException(nameof(op), $"Unknown modifier operation {op}.");
        if (source is { } src && !src.IsBoundTo(Context))
            throw new ArgumentException("Modifier source Techno must be bound to the same ExtensionContext.", nameof(source));
        Operations.ModifyOpReceipt receipt = Operations.LocalActionProxy.Modify(
            Context.LocalActionHost,
            LocalActionHandles.Object(Subject),
            (int)stat,
            (int)op,
            value,
            frames,
            group,
            LocalActionHandles.OptionalObject(source?.Subject ?? 0UL));
        if (receipt.Kind != Operations.ReceiptKind.Accepted)
            throw new InvalidOperationException($"Techno.Modify({stat}, {op}) was rejected by the host.");
    }

    /// <summary>
    /// Round 55: returns (creating on first access) the automatically owned
    /// <c>[OreoObjectExtension(Owner = ObjectCategory.Techno)]</c> instance for
    /// this Techno. Equivalent to <c>ctx.Ext&lt;T&gt;(Subject)</c>.
    /// Round 58 (QA m7): only a Techno-owned extension is accepted; an
    /// Anim/Bullet extension type throws <see cref="InvalidOperationException"/>
    /// without touching that category's store. The Techno handle is also
    /// verified to be alive through the host's SubjectExists probe (see
    /// <see cref="ExtensionContext.Ext{T}(ulong)"/>).
    /// </summary>
    public T Ext<T>() where T : OreoObjectExtension
    {
        var host = Context.ObjectHost ?? throw new InvalidOperationException(
            "Techno.Ext<T> is unavailable: this context is not attached to a pack with [OreoObjectExtension] registrations.");
        return host.ExtForCategory<T>(Subject, ObjectCategory.Techno, Context);
    }

    /// <summary>
    /// Round 57: returns the cached, immutable (init-only members enforced by
    /// the generator since Round 59 QA F4) <c>[OreoTypeExtension]</c> type
    /// configuration for this Techno's current type. The type name hash is
    /// resolved from the host (<see cref="TypeNameHash"/>, property 26); the
    /// first access for a type reads and validates its declared INI keys once
    /// and every object/script of the same type shares that instance until the
    /// pack runtime shuts down. After a type conversion the new type's
    /// configuration is returned. Invalid
    /// authored values or an unavailable host callback throw
    /// <see cref="OreoTypeExtensionException"/> (never a silent default).
    /// </summary>
    public T TypeExt<T>() where T : class, IOreoTypeExtension<T> =>
        Context.TypeExt<T>(ObjectCategory.Techno, TypeNameHash);

    /// <summary>
    /// Round 86: reads resolved, read-only type/ART text metadata for this
    /// object's current type. Equivalent to
    /// <c>Context.TryReadTypeText(TypeNameHash, key, out value)</c>: the
    /// object's own FNV-1a 64-bit type-name hash (property 26,
    /// <see cref="TypeNameHash"/>) is used, so after a type conversion the new
    /// type's metadata is returned. See
    /// <see cref="ExtensionContext.TryReadTypeText(ulong, string, out string)"/>
    /// for the supported keys and semantics: values are the final parsed
    /// string metadata already held by the engine, never asset-probed or
    /// localized, and a missing type/key/field answers
    /// <see cref="OreoTypeTextStatus.Missing"/> (never a silent default).
    /// </summary>
    /// <param name="key">
    /// Metadata key, matched ASCII case-insensitively by the engine:
    /// <c>Id</c>, <c>GroupAs</c>, <c>Name</c>, <c>UiName</c>, <c>Image</c>,
    /// <c>Armor</c>, <c>ArtImage</c>, <c>Cameo</c>, <c>AltCameo</c>,
    /// <c>CameoPCX</c>, <c>AltCameoPCX</c>, <c>CameoPicture</c> or
    /// <c>AltCameoPicture</c>. Must be non-empty.
    /// </param>
    /// <param name="value">The found string, or <c>""</c> when not found.</param>
    /// <returns>The read status; see <see cref="OreoTypeTextStatus"/>.</returns>
    public OreoTypeTextStatus TryReadTypeText(string key, out string value) =>
        Context.TryReadTypeText(TypeNameHash, key, out value);

    public bool Equals(Techno other) => ReferenceEquals(_context, other._context) && Subject == other.Subject;
    public override bool Equals(object? obj) => obj is Techno other && Equals(other);
    public override int GetHashCode() => HashCode.Combine(_context, Subject);
    public static bool operator ==(Techno left, Techno right) => left.Equals(right);
    public static bool operator !=(Techno left, Techno right) => !left.Equals(right);
    public override string ToString() => $"Techno(0x{Subject:X})";
}

/// <summary>Set-only variable indexer: <c>context.Variables[1] = 42</c> queues SetVar(1, 42).</summary>
public sealed class VariablesFacade
{
    private readonly ExtensionContext _context;
    internal VariablesFacade(ExtensionContext context) => _context = context;

    public long this[int variableId]
    {
        set => _context.SetVariable(variableId, value);
    }
}

/// <summary>
/// Round 86: outcome of <see cref="ExtensionContext.TryReadFeatureIni"/>.
/// A functional feature read is read-only and returns raw final-merged
/// strings; it performs no typed validation. Round 86 C1 adds
/// <see cref="Empty"/> so a missing key and an explicitly authored empty
/// value (<c>Key=</c>) are distinct. Typed validation and defaults are
/// provided separately by <see cref="FeatureIniSchema"/>,
/// <see cref="FeatureKey{T}"/> and <see cref="TypedFeatureSection"/>.
/// </summary>
public enum OreoFeatureIniStatus
{
    /// <summary>The key is present and <c>value</c> is its final merged non-empty raw text.</summary>
    Found,
    /// <summary>
    /// The section or key was not authored in the final merged rules. An
    /// explicitly authored empty value is reported as <see cref="Empty"/>
    /// instead, including when a later layer's empty value cleared an earlier
    /// non-empty one.
    /// </summary>
    Missing,
    /// <summary>
    /// The host does not provide the <c>IniValue</c> callback, or its ABI
    /// major/layout is older than the Round 57 callback layout (host ABI
    /// status unavailable).
    /// </summary>
    HostUnavailable,
    /// <summary>The host has no rules available at this call site (host status -2, outside a hook world).</summary>
    RulesUnavailable,
    /// <summary>The host refused the read outside or over-deep in hook access (host status -7).</summary>
    AccessRefused,
    /// <summary>
    /// The <c>section</c> argument is not a name in the
    /// <c>Oreo.Extensions.</c> namespace, or <c>key</c> is empty (or the host
    /// rejected the key argument with status -1).
    /// </summary>
    InvalidArgument,
    /// <summary>The host returned an unrecognized status or a malformed/inconsistent value.</summary>
    HostError,
    /// <summary>
    /// Round 86 C1: the key is authored with an explicit empty value
    /// (<c>Key=</c>, including surrounding whitespace or a trailing comment
    /// that leaves no value text), or a later layer's empty value cleared an
    /// earlier non-empty one. <c>value</c> is <c>""</c>. This is distinct from
    /// <see cref="Missing"/>. Categories 0-3 of the extension INI channel
    /// still report authored empty values as <see cref="Missing"/>.
    /// </summary>
    Empty,
}

/// <summary>
/// Round 86: outcome of
/// <see cref="ExtensionContext.TryReadTypeText(ulong, string, out string)"/>
/// and <see cref="Techno.TryReadTypeText(string, out string)"/>. A type-text
/// read is read-only and returns final resolved string metadata the engine
/// already holds for the loaded rules and bound ART; it performs no asset
/// probing/loading, no localization and no typed validation.
/// </summary>
public enum OreoTypeTextStatus
{
    /// <summary>
    /// The type and key resolved; <c>value</c> is the final non-empty parsed
    /// string (raw rules/ART text or a resolved value such as <c>GroupAs</c>).
    /// </summary>
    Found,
    /// <summary>
    /// No value resolved: the type-name hash is unknown (or not byte-exact),
    /// the key is not one of the supported type/ART text keys, the bound ART
    /// registry has no entry for the type's rules <c>Image</c> key, or the
    /// corresponding field is <c>None</c> or empty. Missing and empty are not
    /// distinguished for this computed channel.
    /// </summary>
    Missing,
    /// <summary>
    /// The host does not provide the <c>IniValue</c> callback, or its ABI
    /// major/layout is older than the Round 57 callback layout (host ABI
    /// status unavailable).
    /// </summary>
    HostUnavailable,
    /// <summary>The host has no rules available at this call site (host status -2, outside a hook world).</summary>
    RulesUnavailable,
    /// <summary>The host refused the read outside or over-deep in hook access (host status -7).</summary>
    AccessRefused,
    /// <summary>
    /// <c>key</c> is null or empty, or the host rejected another argument with
    /// status -1 (for example a key that is not valid UTF-8 on the host side).
    /// </summary>
    InvalidArgument,
    /// <summary>The host returned an unrecognized status or a malformed/inconsistent value.</summary>
    HostError,
}

public sealed unsafe partial class ExtensionContext
{
    private const string LowerFeatureSectionPrefix = "oreo.extensions.";
    private const uint FeatureIniCategory = 4;
    private const uint TypeTextCategory = 5;
    // Round 86 C1: category-4 explicit-empty wire text. The Host answers this
    // one-byte NUL for an authored empty feature value (a raw INI value can
    // never contain NUL); missing still answers 0. Internal to the existing
    // IniValue callback: no Host ABI layout changes.
    private const string FeatureIniExplicitEmptyWire = "\0";

    private static char AsciiLower(char value) =>
        value is >= 'A' and <= 'Z' ? (char)(value + ('a' - 'A')) : value;

    private static bool HasFeatureSectionPrefix(string section)
    {
        if (section.Length < LowerFeatureSectionPrefix.Length) return false;
        for (int i = 0; i < LowerFeatureSectionPrefix.Length; i++)
        {
            if (AsciiLower(section[i]) != LowerFeatureSectionPrefix[i]) return false;
        }
        return true;
    }

    /// <summary>
    /// Round 86 (C1 alpha): FNV-1a 64-bit hash of the ASCII-lowercased full
    /// feature section name, matching the engine's
    /// <c>feature_section_hash</c> and the Host <c>IniValue</c> callback's
    /// name-hash operand for category 4. Only ASCII letters <c>A</c>-<c>Z</c>
    /// are folded; other characters are hashed as their UTF-8 bytes.
    /// </summary>
    /// <param name="section">
    /// Full section name as written inside the brackets, without brackets,
    /// for example <c>Oreo.Extensions.Mars.UI.UnitFilterBar</c>. Original
    /// casing does not affect the result. This helper only hashes;
    /// <see cref="TryReadFeatureIni"/> applies the namespace validation.
    /// </param>
    /// <returns>The FNV-1a 64-bit feature-section hash.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="section"/> is null.</exception>
    public static ulong FeatureSectionHash(string section)
    {
        ArgumentNullException.ThrowIfNull(section);
        const ulong offsetBasis = 0xcbf29ce484222325UL;
        const ulong prime = 0x00000100000001B3UL;
        byte[] bytes = Encoding.UTF8.GetBytes(section);
        ulong hash = offsetBasis;
        foreach (byte raw in bytes)
        {
            byte value = raw is >= (byte)'A' and <= (byte)'Z' ? (byte)(raw + ('a' - 'A')) : raw;
            hash ^= value;
            hash = unchecked(hash * prime);
        }
        return hash;
    }

    /// <summary>
    /// Round 86: official read-only reader for extension
    /// functional feature settings. Feature values must be authored in the
    /// final merged rules under an <c>[Oreo.Extensions.&lt;...&gt;]</c>
    /// section, for example <c>[Oreo.Extensions.Mars.UI.UnitFilterBar]</c> or
    /// <c>[Oreo.Extensions.Demo]</c>; the extension does not scan files or
    /// read private engine data. Includes, inheritance and later language,
    /// game-mode and map/scenario rules layers are resolved by the engine's
    /// normal rules processing, and the reader sees the final merged value.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <paramref name="section"/> is the section name without brackets, for
    /// example <c>"Oreo.Extensions.Mars.UI.UnitFilterBar"</c>. The reserved
    /// <c>Oreo.Extensions.</c> prefix is matched ASCII case-insensitively on
    /// the full section name; any other section name is rejected with
    /// <see cref="OreoFeatureIniStatus.InvalidArgument"/>. The engine hashes
    /// the ASCII-lowercased full name with FNV-1a 64-bit (see
    /// <see cref="FeatureSectionHash"/>) and looks the value up through the
    /// existing Host <c>IniValue</c> callback using category <c>4</c>. No
    /// Host API/ABI layout change is involved.
    /// </para>
    /// <para>
    /// <paramref name="key"/> is matched ASCII case-insensitively by the
    /// engine and must be non-empty. <see cref="OreoFeatureIniStatus.Found"/>
    /// returns the final merged non-empty raw string, verbatim apart from the
    /// INI parser's surrounding whitespace/comment removal (lists keep their
    /// raw comma text, booleans and numbers stay strings). No type, range or
    /// enumeration validation is performed here. The result is read-only and
    /// shared for the loaded rules; it is not re-read from disk per call.
    /// </para>
    /// <para>
    /// Round 86 C1: missing and explicit empty are distinct. An authored
    /// <c>Key=</c> (including a whitespace-only or comment-only value) answers
    /// <see cref="OreoFeatureIniStatus.Empty"/> with <c>value == ""</c>. An
    /// explicit empty in a later language/game-mode/map layer clears an
    /// earlier non-empty value and answers Empty; a later non-empty value
    /// revives it. As with raw values, which later layer wins among
    /// case-variant spellings follows the engine's stored last-occurrence
    /// order: the last stored exact spelling supplies the final state.
    /// </para>
    /// <para>
    /// For typed validation (bool/int/long/range/enum/string), required and
    /// default policies, use <see cref="FeatureIniSchema"/> with
    /// <see cref="FeatureKey{T}"/> and
    /// <see cref="FeatureIniSchema.Bind"/>. Scenario/epoch reload rules are
    /// still not provided: the result is read-only for the loaded rules.
    /// </para>
    /// <para>
    /// <paramref name="value"/> is <c>""</c> unless the status is
    /// <see cref="OreoFeatureIniStatus.Found"/>. Invalid arguments answer
    /// <see cref="OreoFeatureIniStatus.InvalidArgument"/> without calling the
    /// host. <see cref="OreoIniReadStatus.HostUnavailable"/>,
    /// <see cref="OreoIniReadStatus.RulesUnavailable"/>,
    /// <see cref="OreoIniReadStatus.AccessRefused"/>,
    /// <see cref="OreoIniReadStatus.InvalidArgument"/> and
    /// <see cref="OreoIniReadStatus.HostError"/> map to the public status of
    /// the same name (host errors are preserved rather than treated as
    /// defaults).
    /// </para>
    /// </remarks>
    public OreoFeatureIniStatus TryReadFeatureIni(string section, string key, out string value)
    {
        value = "";
        if (string.IsNullOrEmpty(section) || !HasFeatureSectionPrefix(section) || string.IsNullOrEmpty(key))
            return OreoFeatureIniStatus.InvalidArgument;
        OreoIniReadStatus status = TryReadIniValue(
            FeatureIniCategory,
            FeatureSectionHash(section),
            key,
            out value);
        if (status == OreoIniReadStatus.Found && string.Equals(value, FeatureIniExplicitEmptyWire, StringComparison.Ordinal))
        {
            value = "";
            return OreoFeatureIniStatus.Empty;
        }
        return status switch
        {
            OreoIniReadStatus.Found => OreoFeatureIniStatus.Found,
            OreoIniReadStatus.Missing => OreoFeatureIniStatus.Missing,
            OreoIniReadStatus.HostUnavailable => OreoFeatureIniStatus.HostUnavailable,
            OreoIniReadStatus.RulesUnavailable => OreoFeatureIniStatus.RulesUnavailable,
            OreoIniReadStatus.AccessRefused => OreoFeatureIniStatus.AccessRefused,
            OreoIniReadStatus.InvalidArgument => OreoFeatureIniStatus.InvalidArgument,
            _ => OreoFeatureIniStatus.HostError,
        };
    }

    /// <summary>
    /// Round 86: official read-only reader for the resolved type/ART
    /// <strong>text metadata</strong> Mars <c>UnitFilterBar</c> and
    /// <c>SelectionHighlight</c> need: the rules type id, the final selection
    /// grouping key, display names, rules image/armor and the ART
    /// image/cameo file names. The engine resolves the value on read from the
    /// already loaded rules type and bound ART registry through the existing
    /// Host <c>IniValue</c> callback using category <c>5</c>. No Host
    /// API/ABI layout change, no Raw ABI schema change and no persistent
    /// storage are involved; category <c>5</c> is not part of the stored raw
    /// extension INI map.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <paramref name="typeNameHash"/> is the FNV-1a 64-bit hash of the
    /// resolved type's rules ID (<c>ObjectType.id</c>, for example
    /// <c>MTNK</c>), byte-exact and case-sensitive; it is the same value as
    /// <see cref="Techno.TypeNameHash"/> (property 26). An unknown or
    /// differently-cased hash answers <see cref="OreoTypeTextStatus.Missing"/>.
    /// Keys are matched ASCII case-insensitively by the engine and must be
    /// non-empty. Strings are returned verbatim as the engine's final parsed
    /// values: no path normalization, asset existence check, loading,
    /// localization or typed validation is performed, and the result is not
    /// re-read from disk per call.
    /// </para>
    /// <para>Supported keys and their resolved values:</para>
    /// <list type="table">
    /// <listheader><term>Key</term><description>Resolved value</description></listheader>
    /// <item><term><c>Id</c></term><description>The rules type ID (<c>ObjectType.id</c>, e.g. <c>MTNK</c>), with its authored casing.</description></item>
    /// <item><term><c>GroupAs</c></term><description>The final resolved selection grouping key: the Ares <c>GroupAs=</c> selection-group override when the Ares rules way is active and the override is non-empty, otherwise <c>Id</c>. This is the grouping key selection filters should compare, not merely the raw authored key.</description></item>
    /// <item><term><c>Name</c></term><description>The final parsed <c>Name=</c> text (<c>ObjectType.name</c>). It is returned as stored, which is often a game string-table (CSF) ID such as <c>Name:MTNK</c> or raw display text; it is <strong>not</strong> localized by this call.</description></item>
    /// <item><term><c>UiName</c></term><description>The final parsed <c>UIName=</c> text (<c>ObjectType.ui_name</c>), typically a CSF string-table ID such as <c>Name:MTNK</c>; returned verbatim and <strong>not</strong> localized.</description></item>
    /// <item><term><c>Image</c></term><description>The final parsed <strong>rules</strong> <c>Image=</c> value (<c>ObjectType.image</c>), i.e. the rules image / ART section key; it defaults to <c>Id</c> when not authored.</description></item>
    /// <item><term><c>Armor</c></term><description>The final parsed rules <c>Armor=</c> raw string (e.g. <c>heavy</c>; the resolved default when omitted is <c>none</c>).</description></item>
    /// <item><term><c>ArtImage</c></term><description>The ART <c>Image=</c> override/alias from the bound ART entry selected by the rules <c>Image</c> key (<c>ArtEntry.image</c>). This is distinct from <c>Image</c> above; for example rules <c>Image=HTNK</c> selects ART section <c>[HTNK]</c> whose <c>Image=BODY</c> is returned by <c>ArtImage</c>.</description></item>
    /// <item><term><c>Cameo</c></term><description>ART <c>Cameo=</c> (<c>ArtEntry.cameo</c>), raw file name.</description></item>
    /// <item><term><c>AltCameo</c></term><description>ART <c>AltCameo=</c> (<c>ArtEntry.alt_cameo</c>), raw file name.</description></item>
    /// <item><term><c>CameoPCX</c></term><description>Ares ART <c>CameoPCX=</c> (<c>ArtEntry.cameo_pcx</c>), raw file name.</description></item>
    /// <item><term><c>AltCameoPCX</c></term><description>Ares ART <c>AltCameoPCX=</c> (<c>ArtEntry.alt_cameo_pcx</c>), raw file name.</description></item>
    /// <item><term><c>CameoPicture</c></term><description>VERA picture/model-art <c>CameoPicture=</c> (<c>ArtEntry.cameo_picture</c>), raw file name.</description></item>
    /// <item><term><c>AltCameoPicture</c></term><description>VERA picture/model-art <c>AltCameoPicture=</c> (<c>ArtEntry.alt_cameo_picture</c>), raw file name.</description></item>
    /// </list>
    /// <para>
    /// The ART keys are read from <c>RuleSet.art().get(&amp;ObjectType.image)</c>:
    /// the ART registry currently bound to the loaded rules (normally when the
    /// engine installs ART; a rules-only load has an empty ART registry until
    /// ART is installed). No ART entry, an
    /// absent optional field or an empty value answers
    /// <see cref="OreoTypeTextStatus.Missing"/>; no file is probed or loaded.
    /// Object keys (<c>Id</c>, <c>GroupAs</c>, <c>Name</c>, <c>UiName</c>,
    /// <c>Image</c>, <c>Armor</c>) do not require ART.
    /// </para>
    /// <para>
    /// <paramref name="key"/> is null or empty -> <see cref="OreoTypeTextStatus.InvalidArgument"/>
    /// without calling the host. <paramref name="value"/> is <c>""</c> unless
    /// the status is <see cref="OreoTypeTextStatus.Found"/>. Host
    /// <c>HostUnavailable</c>, <c>RulesUnavailable</c>, <c>AccessRefused</c>,
    /// <c>InvalidArgument</c> and other errors map to the status of the same
    /// name (host errors are preserved rather than treated as defaults).
    /// Missing and explicit-empty are not distinguished for this computed
    /// channel.
    /// </para>
    /// </remarks>
    /// <param name="typeNameHash">
    /// FNV-1a 64-bit hash of the resolved type's rules ID, byte-exact (for
    /// example <see cref="Techno.TypeNameHash"/>).
    /// </param>
    /// <param name="key">Type/ART text metadata key; must be non-empty. See the remarks for the supported keys.</param>
    /// <param name="value">The found string, or <c>""</c> when not found.</param>
    /// <returns>The read status; see <see cref="OreoTypeTextStatus"/>.</returns>
    public OreoTypeTextStatus TryReadTypeText(ulong typeNameHash, string key, out string value)
    {
        value = "";
        if (string.IsNullOrEmpty(key))
            return OreoTypeTextStatus.InvalidArgument;
        OreoIniReadStatus status = TryReadIniValue(
            TypeTextCategory,
            typeNameHash,
            key,
            out value);
        return status switch
        {
            OreoIniReadStatus.Found => OreoTypeTextStatus.Found,
            OreoIniReadStatus.Missing => OreoTypeTextStatus.Missing,
            OreoIniReadStatus.HostUnavailable => OreoTypeTextStatus.HostUnavailable,
            OreoIniReadStatus.RulesUnavailable => OreoTypeTextStatus.RulesUnavailable,
            OreoIniReadStatus.AccessRefused => OreoTypeTextStatus.AccessRefused,
            OreoIniReadStatus.InvalidArgument => OreoTypeTextStatus.InvalidArgument,
            _ => OreoTypeTextStatus.HostError,
        };
    }

    /// <summary>Wraps a subject handle as a strongly typed <see cref="Techno"/>.</summary>
    public Techno Techno(ulong subject) => new Techno(this, subject);

    /// <summary>Gets a house by engine registration index.</summary>
    public House House(int registrationIndex) => new House(this, registrationIndex);

    /// <summary>House registration indexer: <c>context.Houses[1]</c>.</summary>
    public HouseCollection Houses => new HouseCollection(this);

    /// <summary>Set-only variable writes: <c>context.Variables[1] = 42</c>.</summary>
    public VariablesFacade Variables => new VariablesFacade(this);

    /// <summary>
    /// Queues SetVar for a valid stock variable id or declared global variable
    /// id through the generated <c>LocalActionProxy.SetVar</c>; queued-only,
    /// and a host refusal throws the frozen legacy rejection.
    /// </summary>
    public void SetVariable(int variableId, long value)
    {
        if (variableId < 0) throw new ArgumentOutOfRangeException(nameof(variableId), "Variable id cannot be negative.");
        Operations.SetVarOpReceipt receipt = Operations.LocalActionProxy.SetVar(LocalActionHost, variableId, value);
        if (receipt.Kind != Operations.ReceiptKind.Accepted)
            throw new InvalidOperationException("ExtensionContext.SetVariable failed: the host rejected the queued action (invalid target, argument or state).");
    }

    /// <summary>
    /// Queues CreateObject at a map cell for a house and object type index
    /// through the generated <c>LocalActionProxy.CreateObject</c>; queued-only,
    /// and a host refusal throws the frozen legacy rejection. The house/type
    /// host argument packing stays in the handwritten host bridge.
    /// </summary>
    public void CreateObject(MapCell cell, ObjectType type, House house)
    {
        if (!house.IsBoundTo(this))
            throw new ArgumentException("House belongs to a different ExtensionContext.", nameof(house));
        Operations.CreateObjectOpReceipt receipt = Operations.LocalActionProxy.CreateObject(
            LocalActionHost,
            LocalActionHandles.PackedCell(cell.PackedReference),
            LocalActionHandles.Type(type.Index),
            LocalActionHandles.PackedHouse(house.PackedReference));
        if (receipt.Kind != Operations.ReceiptKind.Accepted)
            throw new InvalidOperationException("ExtensionContext.CreateObject failed: the host rejected the queued action (invalid target, argument or state).");
    }

    /// <summary>
    /// Queues DetonateWarhead at a map cell with a non-negative damage amount
    /// through the generated <c>LocalActionProxy.DetonateWarhead</c>;
    /// queued-only, and a host refusal throws the frozen legacy rejection.
    /// </summary>
    public void DetonateWarhead(MapCell cell, int damage)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(damage);
        Operations.DetonateWarheadOpReceipt receipt = Operations.LocalActionProxy.DetonateWarhead(
            LocalActionHost,
            LocalActionHandles.PackedCell(cell.PackedReference),
            damage);
        if (receipt.Kind != Operations.ReceiptKind.Accepted)
            throw new InvalidOperationException("ExtensionContext.DetonateWarhead failed: the host rejected the queued action (invalid target, argument or state).");
    }

    /// <summary>
    /// Round 57: returns the cached, immutable <c>[OreoTypeExtension]</c>
    /// configuration for <paramref name="category"/> and the FNV-1a type-name
    /// hash <paramref name="typeNameHash"/>. The cache is keyed by (category,
    /// type hash) and keyed to the loaded pack-runtime generation: the first
    /// access for a type reads and validates its declared keys once through the
    /// host <c>IniValue</c> callback; every later access returns the same
    /// instance until <see cref="OreoTypeExtensionRegistry.Clear"/> runs at
    /// generated runtime shutdown (Round 59 QA F4), after which a re-registered
    /// runtime re-reads the values from its current host. Two different type
    /// hashes always map to distinct instances. Throws
    /// <see cref="InvalidOperationException"/> when the type extension was not
    /// registered by the pack runtime, <see cref="ArgumentException"/> when
    /// <paramref name="category"/> differs from the class's declared
    /// <see cref="OreoTypeExtensionAttribute.Owner"/>, and
    /// <see cref="OreoTypeExtensionException"/> for invalid authored values or
    /// host read failures. Use <see cref="Techno.TypeExt{T}"/> for a live
    /// object's own type.
    /// </summary>
    public T TypeExt<T>(ObjectCategory category, ulong typeNameHash) where T : class, IOreoTypeExtension<T> =>
        OreoTypeExtensionRegistry.Get<T>(this, category, typeNameHash);

    internal long GetRaw(long subject, int property, string operation)
    {
        if (!TryGetProperty((ulong)subject, property, out long value))
            throw new InvalidOperationException($"{operation} failed: the host rejected the read (subject unavailable or property unsupported).");
        return value;
    }

    internal void SetRaw(long subject, int property, long value, string operation)
    {
        if (!TrySetProperty((ulong)subject, property, value))
            throw new InvalidOperationException($"{operation} failed: the host rejected the queued write (invalid target, property or value).");
    }

}

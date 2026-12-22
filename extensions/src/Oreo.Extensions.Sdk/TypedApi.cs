using System;
using System.ComponentModel;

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
    internal long PackedReference => OreoRawEncoding.HouseReference((uint)Index);

    internal static House FromPackedReference(ExtensionContext context, long reference) =>
        new House(context, OreoRawEncoding.DecodeHouseIndex(reference));

    /// <summary>
    /// Read-only house credits (property 82). Returns the authoritative current
    /// balance; AddMoney commands queued in the current callback are visible
    /// only in a later callback after the safe-point drain.
    /// </summary>
    public int Credits
    {
        get
        {
            long value = Context.GetRaw(PackedReference, OreoProperty.Money, "House.Credits");
            if (value < int.MinValue || value > int.MaxValue)
                throw new InvalidOperationException($"House.Credits value {value} is outside Int32.");
            return (int)value;
        }
    }

    /// <summary>Queues AddMoney for this house (1C deferred command).</summary>
    public void AddMoney(int amount) =>
        Context.QueueAction(OreoAction.AddMoney, PackedReference, amount, "House.AddMoney");

    /// <summary>Queues LaunchSuperWeapon for this house/order index.</summary>
    public void LaunchSuperWeapon(int orderIndex)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(orderIndex);
        Context.QueueAction(OreoAction.LaunchSuperWeapon, PackedReference, orderIndex, "House.LaunchSuperWeapon");
    }

    /// <summary>Queues AllowType for this house.</summary>
    public void AllowType(ObjectType type) =>
        Context.QueueAction(OreoAction.AllowType, PackedReference, type.Index, "House.AllowType");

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

    private long Get(int property, string operation) => Context.GetRaw((long)Subject, property, operation);

    private void Set(int property, long value, string operation) =>
        Context.SetRaw((long)Subject, property, value, operation);

    public int Health
    {
        get => checked((int)Get(OreoProperty.Health, "Techno.Health"));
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
    public long HealthPercent
    {
        get => Get(OreoProperty.HealthPercent, "Techno.HealthPercent");
        set
        {
            ArgumentOutOfRangeException.ThrowIfNegative(value);
            Set(OreoProperty.HealthPercent, value, "Techno.HealthPercent");
        }
    }

    public int Strength => checked((int)Get(OreoProperty.Strength, "Techno.Strength"));
    public int Category => checked((int)Get(OreoProperty.Category, "Techno.Category"));
    public long X => Get(OreoProperty.X, "Techno.X");
    public long Y => Get(OreoProperty.Y, "Techno.Y");
    public long Z => Get(OreoProperty.Z, "Techno.Z");
    public bool Cloaked => Get(OreoProperty.Cloaked, "Techno.Cloaked") != 0;
    public long TargetReference => Get(OreoProperty.Target, "Techno.TargetReference");
    public TypeReference TypeReference => new TypeReference(Get(OreoProperty.Type, "Techno.TypeReference"));
    /// <summary>FNV-1a 64-bit hash of the interned type name (property 26).</summary>
    public ulong TypeNameHash => unchecked((ulong)Get(OreoProperty.TypeNameHash, "Techno.TypeNameHash"));

    /// <summary>
    /// Read-only generic host property <c>Experience</c> (property 15): the
    /// object's veterancy value in percent (100 is veteran, 200 is elite).
    /// </summary>
    public long Experience => Get(OreoProperty.Experience, "Techno.Experience");

    /// <summary>
    /// Read-only generic host property <c>Storage</c> (property 17): the
    /// miner's hold, or a slave's cargo, in bales.
    /// </summary>
    public long Storage => Get(OreoProperty.Storage, "Techno.Storage");

    /// <summary>
    /// Read-only generic host property <c>Transport</c> (property 18): the raw
    /// carrier relation, 0 when this object is not inside a transport, or the
    /// inside-transport subject id (the transport or garrisoned building). The
    /// value is a raw subject id, not a bound <see cref="Techno"/>.
    /// </summary>
    public long TransportSubject => Get(OreoProperty.Transport, "Techno.TransportSubject");

    /// <summary>
    /// Read-only generic host property <c>PassengerCount</c> (property 19): the
    /// loaded cargo count plus any building's garrison occupants.
    /// </summary>
    public long PassengerCount => Get(OreoProperty.PassengerCount, "Techno.PassengerCount");

    /// <summary>
    /// Read-only generic host property <c>TransportSpaceLeft</c> (property 20):
    /// <c>Passengers=</c> less the loaded cargo's total <c>Size=</c>, or a
    /// garrison's <c>MaxNumberOccupants=</c> less its occupants; never negative.
    /// </summary>
    public long TransportSpaceLeft => Get(OreoProperty.TransportSpaceLeft, "Techno.TransportSpaceLeft");

    /// <summary>
    /// Read-only generic host property <c>DisguiseType</c> (property 23) as an
    /// unsigned raw value, 0 when undisguised. The host returns the disguised
    /// type's packed type reference (the same encoding family as
    /// <see cref="TypeReference"/>), not property 26's FNV-1a name hash.
    /// </summary>
    public ulong DisguiseTypeReference => unchecked((ulong)Get(OreoProperty.DisguiseType, "Techno.DisguiseTypeReference"));

    /// <summary>
    /// Read-only generic host property <c>DisguiseOwner</c> (property 24): the
    /// house the current disguise belongs to. Undisguised (a zero reference)
    /// decodes like <see cref="Owner"/>.
    /// </summary>
    public House DisguiseOwner => House.FromPackedReference(Context, Get(OreoProperty.DisguiseOwner, "Techno.DisguiseOwner"));

    /// <summary>
    /// Read-only generic host property <c>Facing</c> (property 27): the body
    /// facing byte (0..255, as map facings store it).
    /// </summary>
    public long Facing => Get(OreoProperty.Facing, "Techno.Facing");

    /// <summary>
    /// Read-only generic host property <c>TurretFacing</c> (property 28): the
    /// turret facing byte (0..255); a building reports its body facing. 0 when
    /// the object has no turret or turret facing.
    /// </summary>
    public long TurretFacing => Get(OreoProperty.TurretFacing, "Techno.TurretFacing");

    /// <summary>
    /// Read-only generic host property <c>Armor</c> (property 29): the type's
    /// bound armor index (not <see cref="OreoProperty.ArmorMultiplier"/>).
    /// </summary>
    public int ArmorType => checked((int)Get(OreoProperty.Armor, "Techno.ArmorType"));

    /// <summary>
    /// Read-only generic host property <c>DoorOpen</c> (property 36): true
    /// while the object's door is not closed (a <c>WeaponsFactory=</c> or
    /// <c>Gate=</c> building, or a vehicle with <c>Passengers=</c>); false for
    /// an object without a door.
    /// </summary>
    public bool DoorOpen => Get(OreoProperty.DoorOpen, "Techno.DoorOpen") != 0;

    /// <summary>
    /// Read-only generic host property <c>Animating</c> (property 37): true for
    /// a building whose working body animation is active; false otherwise.
    /// </summary>
    public bool Animating => Get(OreoProperty.Animating, "Techno.Animating") != 0;

    public MapCell Cell => MapCell.FromReference(Get(OreoProperty.Cell, "Techno.Cell"));

    public House Owner
    {
        get => House.FromPackedReference(Context, Get(OreoProperty.Owner, "Techno.Owner"));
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
            int raw = checked((int)Get(OreoProperty.Mission, "Techno.Mission"));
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
            int raw = checked((int)Get(OreoProperty.Rank, "Techno.Rank"));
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
        get => checked((int)Get(OreoProperty.Ammo, "Techno.Ammo"));
        set
        {
            ArgumentOutOfRangeException.ThrowIfNegative(value);
            Set(OreoProperty.Ammo, value, "Techno.Ammo");
        }
    }

    /// <summary>Queues Heal (positive amount).</summary>
    public void Heal(int amount)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(amount);
        Context.QueueAction(OreoAction.Heal, (long)Subject, amount, "Techno.Heal");
    }

    /// <summary>Queues Damage (non-negative amount; real warhead/armor settlement happens at drain).</summary>
    public void Damage(int amount)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(amount);
        Context.QueueAction(OreoAction.Damage, (long)Subject, amount, "Techno.Damage");
    }

    /// <summary>Queues Kill (C4Warhead direct damage).</summary>
    public void Kill() => Context.QueueAction(OreoAction.Kill, (long)Subject, 0, "Techno.Kill");

    /// <summary>Queues Remove (UnInit at the safe point).</summary>
    public void Remove() => Context.QueueAction(OreoAction.Remove, (long)Subject, 0, "Techno.Remove");

    /// <summary>Queues Teleport to a map cell.</summary>
    public void Teleport(MapCell destination) =>
        Context.QueueAction(OreoAction.Teleport, (long)Subject, destination.PackedReference, "Techno.Teleport");

    /// <summary>Queues FireWeapon at the current attack target (weapon slot 0 or 1).</summary>
    public void FireWeapon(int weaponSlot = 0)
    {
        if (weaponSlot is not (0 or 1))
            throw new ArgumentOutOfRangeException(nameof(weaponSlot), "Weapon slot must be 0 or 1.");
        Context.QueueAction(OreoAction.FireWeapon, (long)Subject, weaponSlot, "Techno.FireWeapon");
    }

    /// <summary>Queues Convert to another rule-table object type index.</summary>
    public void ConvertTo(ObjectType type) =>
        Context.QueueAction(OreoAction.Convert, (long)Subject, type.Index, "Techno.ConvertTo");

    /// <summary>Queues a new animation at the techno's current cell (SpawnAnim).</summary>
    public void PlayAnimation(AnimType animation)
    {
        long cell = Get(OreoProperty.Cell, "Techno.PlayAnimation");
        Context.QueueAction(OreoAction.SpawnAnim, cell, animation.Index, "Techno.PlayAnimation");
    }

    /// <summary>Queues an animation attached to this techno (AttachAnim).</summary>
    public void AttachAnimation(AnimType animation) =>
        Context.QueueAction(OreoAction.AttachAnim, (long)Subject, animation.Index, "Techno.AttachAnimation");

    /// <summary>
    /// Queues a timed stat modifier (former Modify action/TryModify). The real
    /// modifier handle is not returned to scripts; use frames/group to manage it.
    /// </summary>
    public void Modify(ModifierStat stat, ModifierOp op, long value, int frames = -1, int group = 0, Techno? source = null)
    {
        if (!Enum.IsDefined(stat)) throw new ArgumentOutOfRangeException(nameof(stat), $"Unknown modifier stat {stat}.");
        if (!Enum.IsDefined(op)) throw new ArgumentOutOfRangeException(nameof(op), $"Unknown modifier operation {op}.");
        if (source is { } src && !src.IsBoundTo(Context))
            throw new ArgumentException("Modifier source Techno must be bound to the same ExtensionContext.", nameof(source));
        if (!Context.TryModify(Subject, (int)stat, (int)op, value, frames, source?.Subject ?? 0, group, out _))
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

public sealed unsafe partial class ExtensionContext
{
    /// <summary>Wraps a subject handle as a strongly typed <see cref="Techno"/>.</summary>
    public Techno Techno(ulong subject) => new Techno(this, subject);

    /// <summary>Gets a house by engine registration index.</summary>
    public House House(int registrationIndex) => new House(this, registrationIndex);

    /// <summary>House registration indexer: <c>context.Houses[1]</c>.</summary>
    public HouseCollection Houses => new HouseCollection(this);

    /// <summary>Set-only variable writes: <c>context.Variables[1] = 42</c>.</summary>
    public VariablesFacade Variables => new VariablesFacade(this);

    /// <summary>Queues SetVar for a valid stock variable id or declared global variable id.</summary>
    public void SetVariable(int variableId, long value)
    {
        if (variableId < 0) throw new ArgumentOutOfRangeException(nameof(variableId), "Variable id cannot be negative.");
        QueueAction(OreoAction.SetVar, variableId, value, "ExtensionContext.SetVariable");
    }

    /// <summary>Queues CreateObject at a map cell for a house and object type index.</summary>
    public void CreateObject(MapCell cell, ObjectType type, House house)
    {
        if (!house.IsBoundTo(this))
            throw new ArgumentException("House belongs to a different ExtensionContext.", nameof(house));
        long packed = OreoRawEncoding.CreateObjectArgument(house.Index, type.Index);
        QueueAction(OreoAction.CreateObject, cell.PackedReference, packed, "ExtensionContext.CreateObject");
    }

    /// <summary>Queues DetonateWarhead at a map cell with a non-negative damage amount.</summary>
    public void DetonateWarhead(MapCell cell, int damage)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(damage);
        QueueAction(OreoAction.DetonateWarhead, cell.PackedReference, damage, "ExtensionContext.DetonateWarhead");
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

    internal void QueueAction(int action, long target, long value, string operation)
    {
        if (!TryAction(action, (ulong)target, value, out _))
            throw new InvalidOperationException($"{operation} failed: the host rejected the queued action (invalid target, argument or state).");
    }
}

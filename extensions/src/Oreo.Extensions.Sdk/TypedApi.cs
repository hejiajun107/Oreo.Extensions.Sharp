using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Text;
using Bindings = Oreo.Extensions.Bindings;
using Operations = Oreo.Extensions.Bindings.Operations;

namespace Oreo.Extensions;

// The mod-facing semantic enums `MissionType`, `VeterancyRank`, `ModifierStat`
// and `ModifierOp` are generated once into the Bindings assembly under
// namespace `Oreo.Extensions` (Generated/Types/SemanticEnums.g.cs). They are
// intentionally not redeclared here: generated records/operations and this SDK
// share the same CLR types, and `using Oreo.Extensions;` remains sufficient.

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
public readonly partial struct ObjectType : IEquatable<ObjectType>
{
    public int Index { get; }
    // Set only by the generated ObjectType.FromTypeNameHash factory in
    // Generated/PrimaryHandles/ObjectType.g.cs; stays 0 for FromIndex handles.
    // Declared in this single declaration to keep partial-struct field order
    // warning-free (CS0282).
    private readonly ulong _typeNameHash;

    private ObjectType(int index)
    {
        Index = index;
    }

    public static ObjectType FromIndex(int index)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(index);
        return new ObjectType(index);
    }

    // Generated primary-handle hash identity: FromIndex handles keep _typeNameHash == 0
    // (and therefore the original index-only equality/hash/format), while handles
    // created by ObjectType.FromTypeNameHash compare equal only at the same hash.
    public bool Equals(ObjectType other) => Index == other.Index && _typeNameHash == other._typeNameHash;
    public override bool Equals(object? obj) => obj is ObjectType other && Equals(other);
    public override int GetHashCode() => _typeNameHash != 0UL ? HashCode.Combine(Index, _typeNameHash) : Index;
    public static bool operator ==(ObjectType left, ObjectType right) => left.Equals(right);
    public static bool operator !=(ObjectType left, ObjectType right) => !left.Equals(right);
    public override string ToString() => _typeNameHash != 0UL ? $"ObjectType(0x{_typeNameHash:X16})" : $"ObjectType({Index})";
}

/// <summary>
/// A packed map cell reference, created with <see cref="At"/> and used by
/// <see cref="Techno.Teleport"/>, <see cref="Techno.PlayAnimation"/>,
/// <see cref="ExtensionContext.CreateObject"/> and
/// <see cref="ExtensionContext.DetonateWarhead"/>.
/// </summary>
public readonly partial struct MapCell : IEquatable<MapCell>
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
public readonly partial struct House : IEquatable<House>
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
    internal bool IsBoundTo(ExtensionContext context) => _context != null && _context.IsSameRuntime(context);
    /// <summary>True when this House was obtained from an <see cref="ExtensionContext"/> (not the default value).</summary>
    internal bool IsBound => _context != null;
    internal long PackedReference => OreoRawEncoding.HouseReference((uint)Index);

    internal static House FromPackedReference(ExtensionContext context, long reference) =>
        new House(context, OreoRawEncoding.DecodeHouseIndex(reference));

    // House.Credits and the generated AddMoney/LaunchSuperWeapon/AllowType/
    // GrantCredits typed-receipt instance methods live in the generated partial
    // (Generated/Operations/DomainOperations.g.cs, RFC 0002 R27/G13).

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
public readonly partial struct Techno : IEquatable<Techno>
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
    internal bool IsBoundTo(ExtensionContext context) => _context != null && _context.IsSameRuntime(context);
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

    // ---- Generated primary-handle members (RFC 0002 R27/G13) ------------
    // The generated read-only live properties (Health, Strength, Category, X/Y/Z,
    // ... Cell, Owner, Mission, Rank, Ammo) and the generated typed-receipt
    // instance methods (Heal, Damage, Kill, Remove, Teleport, FireWeapon,
    // ConvertTo, PlayAnimation, AttachAnimation, Modify and the two pilot verbs)
    // live in Generated/Operations/DomainOperations.g.cs. The private helpers
    // below preserve the historical setter behavior of the few fields existing
    // samples still assign; getters and operations are generated.

    private void LegacySetHealth(int value)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(value);
        Set(OreoProperty.Health, value, "Techno.Health");
    }

    private void LegacySetHealthPercent(long value)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(value);
        Set(OreoProperty.HealthPercent, value, "Techno.HealthPercent");
    }

    private void LegacySetTechnoOwner(House value)
    {
        if (!value.IsBoundTo(Context))
            throw new ArgumentException("House must be bound to the same ExtensionContext (default/foreign House is rejected).", nameof(value));
        Set(OreoProperty.Owner, value.PackedReference, "Techno.Owner");
    }

    private void LegacySetTechnoMission(MissionType value)
    {
        if (value == MissionType.None || !Enum.IsDefined(typeof(MissionType), value))
            throw new ArgumentOutOfRangeException(nameof(value), $"Mission {value} cannot be assigned.");
        Set(OreoProperty.Mission, (byte)value, "Techno.Mission");
    }

    private void LegacySetRank(VeterancyRank value)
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

    private void LegacySetAmmo(int value)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(value);
        Set(OreoProperty.Ammo, value, "Techno.Ammo");
    }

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

    // Remaining Techno properties/methods (Cell, Owner, Mission, Rank, Ammo,
    // Heal..Modify) are generated into this partial by readmodel_gen.py.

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
    /// for example <c>Oreo.Extensions.Example.FeaturePanel</c>. Original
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
    /// section, for example <c>[Oreo.Extensions.Example.FeaturePanel]</c> or
    /// <c>[Oreo.Extensions.Demo]</c>; the extension does not scan files or
    /// read private engine data. Includes, inheritance and later language,
    /// game-mode and map/scenario rules layers are resolved by the engine's
    /// normal rules processing, and the reader sees the final merged value.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <paramref name="section"/> is the section name without brackets, for
    /// example <c>"Oreo.Extensions.Example.FeaturePanel"</c>. The reserved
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
    /// <see cref="FeatureIniSchema.Bind"/>. Reads are live against the
    /// final-merged rules the host currently holds; this method caches
    /// nothing. When the engine announces a fresh scenario/map/rules epoch, a
    /// snapshot restore/adoption, or the generated pack runtime is
    /// (re)initialized or shut down, <see cref="OreoFeatureConfigEpoch"/>
    /// advances its component-visible
    /// <see cref="OreoFeatureConfigSnapshot.Generation"/> so a component can
    /// revalidate cached configuration by re-reading through
    /// <see cref="TypedFeatureSection"/> (or by using
    /// <see cref="OreoFeatureConfigCache{T}"/>). Missing, Empty and Found
    /// semantics are identical before and after such a transition; explicit
    /// empties and their persistence are unaffected, and no hot-reload of the
    /// loaded rules is implied. See <c>docs/feature-config-revalidation.md</c>.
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
    /// <strong>text metadata</strong> for a feature's own UI controls and
    /// feature UI panels need: the rules type id, the final selection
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

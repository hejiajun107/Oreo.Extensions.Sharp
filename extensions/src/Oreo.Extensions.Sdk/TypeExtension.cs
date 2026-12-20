using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;

namespace Oreo.Extensions;

/// <summary>
/// Round 57: how the Host <c>IniValue</c> callback answered a raw extension
/// INI lookup. Internal to the SDK; generated readers turn every non-Found /
/// non-Missing status into a deterministic <see cref="OreoTypeExtensionException"/>.
/// </summary>
internal enum OreoIniReadStatus
{
    Found,
    Missing,
    HostUnavailable,
    RulesUnavailable,
    AccessRefused,
    InvalidArgument,
    HostError,
}

/// <summary>
/// Round 57: generator-implemented contract for an
/// <see cref="OreoTypeExtensionAttribute"/> class. The generated partial class
/// supplies one static factory that reads the declared <see cref="OreoIniAttribute"/>
/// keys through an <see cref="OreoTypeExtensionReader"/> and constructs the
/// instance with an object initializer. Round 59 (QA F4): every
/// <c>[OreoIni]</c> member must be an init-only property; the generator rejects
/// fields and non-init setters (OREO008), so the cached shared instance is
/// read-only to consumers without relying on convention. Not for direct
/// mod authoring; the generated pack runtime calls
/// <see cref="OreoTypeExtensionRegistry.Register{T}"/> and
/// <see cref="ExtensionContext.TypeExt{T}(ObjectCategory, ulong)"/> /
/// <see cref="Techno.TypeExt{T}"/> use the cached instance.
/// </summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public interface IOreoTypeExtension<TSelf>
    where TSelf : class, IOreoTypeExtension<TSelf>
{
    static abstract TSelf CreateTypeExtension(OreoTypeExtensionReader reader);
}

/// <summary>
/// Round 57: generated registration metadata for one
/// <see cref="OreoTypeExtensionAttribute"/> class (type, category, id and the
/// declared INI keys in reader order). The generic cache and the descriptor
/// are populated by the generated pack runtime at initialize; the descriptor
/// is informational (diagnostics/introspection) and never used for parsing.
/// </summary>
public sealed class OreoTypeExtensionDescriptor
{
    public Type ExtensionType { get; }
    public ObjectCategory Category { get; }
    public string Id { get; }
    public string Version { get; }
    public int Schema { get; }
    public IReadOnlyList<string> Keys { get; }

    internal OreoTypeExtensionDescriptor(
        Type extensionType,
        ObjectCategory category,
        string id,
        string version,
        int schema,
        string[] keys)
    {
        ExtensionType = extensionType;
        Category = category;
        Id = id;
        Version = version;
        Schema = schema;
        Keys = Array.AsReadOnly(keys);
    }

    public override string ToString() => $"{Id} ({Category}, version {Version}, schema {Schema})";
}

/// <summary>
/// Round 57: reflection-free registry/cache bridge for generated
/// <see cref="OreoTypeExtensionAttribute"/> classes. The generated pack runtime
/// calls <see cref="Register{T}"/> once during initialize for every
/// <c>[OreoTypeExtension]</c> type it carries (zero-reflection: the type is a
/// generic argument and the factory is a generated static abstract member).
/// </summary>
public static class OreoTypeExtensionRegistry
{
    /// <summary>
/// Registers <typeparamref name="T"/> for this runtime. Called by generated
/// <c>OreoExtInitialize</c>; idempotent for identical registrations. Also
/// records the slot so <see cref="Clear"/> can drop every cached instance and
/// descriptor on runtime shutdown (Round 59 QA F4).
/// </summary>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static void Register<T>(ObjectCategory category, string id, string version, int schema, string[] keys)
        where T : class, IOreoTypeExtension<T>
    {
        if (id == null) throw new ArgumentNullException(nameof(id));
        if (keys == null) throw new ArgumentNullException(nameof(keys));
        OreoTypeExtensionSlot<T>.Register(new OreoTypeExtensionDescriptor(typeof(T), category, id, version, schema, keys));
        lock (ClearGate)
        {
            ClearActions[typeof(T)] = static () => OreoTypeExtensionSlot<T>.Clear();
        }
    }

    private static readonly object ClearGate = new();
    private static readonly Dictionary<Type, Action> ClearActions = new();

    /// <summary>
    /// Round 59 (QA F4): clears every registered type's cached instances and
    /// descriptor. Called by generated <c>OreoExtShutdown</c> so a later
    /// initialize/re-register in the same process (for example a CoreCLR host
    /// restarting a pack against a new host or rules) starts from an empty
    /// cache instead of serving instances parsed by the previous runtime.
    /// Safe to call repeatedly; the next <see cref="Get{T}"/> after a new
    /// <see cref="Register{T}"/> re-reads the INI values from the current host.
    /// </summary>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static void Clear()
    {
        Action[] actions;
        lock (ClearGate)
        {
            actions = new Action[ClearActions.Count];
            ClearActions.Values.CopyTo(actions, 0);
        }
        for (var i = 0; i < actions.Length; i++)
            actions[i]();
    }

    /// <summary>Returns the generated registration descriptor, or null when the type was not registered by a pack runtime.</summary>
    public static OreoTypeExtensionDescriptor? Describe<T>()
        where T : class, IOreoTypeExtension<T>
        => OreoTypeExtensionSlot<T>.Descriptor;

    internal static T Get<T>(ExtensionContext context, ObjectCategory category, ulong typeNameHash)
        where T : class, IOreoTypeExtension<T>
        => OreoTypeExtensionSlot<T>.Get(context, category, typeNameHash);
}

/// <summary>
/// Round 57: per-extension-type configuration cache. Cache key is
/// (category, typeNameHash); all objects and scripts of one type share the same
/// instance, and two type hashes always get distinct instances (even when
/// their INI values are identical). Round 59 (QA F4): instances are immutable
/// because the generator only accepts init-only properties for
/// <c>[OreoIni]</c> members, and the cache/descriptor are cleared by
/// <see cref="OreoTypeExtensionRegistry.Clear"/> on runtime shutdown, so the
/// lifetime is one successful initialize-to-shutdown runtime generation (not
/// process/AppDomain). Failed parses are never cached: each access re-reads and
/// throws the same deterministic
/// <see cref="OreoTypeExtensionException"/>, so an invalid authored value cannot
/// silently fall back to defaults.
/// </summary>
internal static class OreoTypeExtensionSlot<T>
    where T : class, IOreoTypeExtension<T>
{
    private static readonly object Gate = new();
    private static readonly Dictionary<(ObjectCategory Category, ulong TypeNameHash), T> Cache = new();
    private static volatile OreoTypeExtensionDescriptor? _descriptor;

    public static OreoTypeExtensionDescriptor? Descriptor => _descriptor;

    public static void Register(OreoTypeExtensionDescriptor descriptor)
    {
        lock (Gate)
        {
            var existing = _descriptor;
            if (existing != null)
            {
                if (existing.Category != descriptor.Category
                    || !string.Equals(existing.Id, descriptor.Id, StringComparison.Ordinal)
                    || existing.ExtensionType != descriptor.ExtensionType)
                {
                    throw new InvalidOperationException(
                        $"Type extension '{descriptor.Id}' conflicts with the already registered '{existing.Id}' ({existing.Category}).");
                }
                return;
            }
            _descriptor = descriptor;
        }
    }

    public static void Clear()
    {
        lock (Gate)
        {
            Cache.Clear();
            _descriptor = null;
        }
    }

    public static T Get(ExtensionContext context, ObjectCategory category, ulong typeNameHash)
    {
        ArgumentNullException.ThrowIfNull(context);
        var descriptor = _descriptor;
        if (descriptor == null)
        {
            throw new InvalidOperationException(
                $"Type extension '{typeof(T).FullName}' is not registered with this pack runtime; the pack must be built with the Round 57 generator and reference the assembly that declares the extension.");
        }
        if (category != descriptor.Category)
        {
            throw new ArgumentException(
                $"Type extension '{descriptor.Id}' is declared for {descriptor.Category}, not {category}.",
                nameof(category));
        }
        if (typeNameHash == 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(typeNameHash),
                $"Type extension '{descriptor.Id}' requires a non-zero type-name hash (the host returned 0 for this subject).");
        }
        var key = (category, typeNameHash);
        lock (Gate)
        {
            if (Cache.TryGetValue(key, out var cached))
                return cached;
            var reader = new OreoTypeExtensionReader(context, typeof(T), descriptor.Id, category, typeNameHash);
            var created = T.CreateTypeExtension(reader);
            Cache[key] = created;
            return created;
        }
    }
}

/// <summary>
/// Round 57: deterministic failure raised while loading a typed
/// <see cref="OreoTypeExtensionAttribute"/> configuration. Covers invalid
/// authored values (parse failure, out-of-range, unknown enum member) and host
/// read failures (callback missing, rules unavailable, access refused). The
/// structured properties identify the extension type, category, type hash, INI
/// key and raw value; <see cref="Exception.Message"/> carries the same data.
/// Invalid values never fall back to the default and are never cached.
/// </summary>
public sealed class OreoTypeExtensionException : InvalidOperationException
{
    public Type ExtensionType { get; }
    public string ExtensionId { get; }
    public ObjectCategory Category { get; }
    public ulong TypeNameHash { get; }
    public string? Key { get; }
    public string? RawValue { get; }
    public string Reason { get; }

    internal OreoTypeExtensionException(
        Type extensionType,
        string extensionId,
        ObjectCategory category,
        ulong typeNameHash,
        string? key,
        string? rawValue,
        string reason,
        string message)
        : base(message)
    {
        ExtensionType = extensionType;
        ExtensionId = extensionId;
        Category = category;
        TypeNameHash = typeNameHash;
        Key = key;
        RawValue = rawValue;
        Reason = reason;
    }
}

/// <summary>
/// Round 57: typed, invariant-culture parser used by generated
/// <c>[OreoTypeExtension]</c> readers. One instance is created per first
/// access to a type hash. Every method reads the raw key through the Host
/// <c>IniValue</c> callback exactly once; a missing/empty value returns the
/// compile-time default, while an invalid value or host refusal throws
/// <see cref="OreoTypeExtensionException"/> with the extension type, property,
/// key, category, type hash and raw value. Not for direct mod authoring.
/// </summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public readonly struct OreoTypeExtensionReader
{
    private readonly ExtensionContext _context;
    private readonly Type _extensionType;
    private readonly string _extensionId;
    private readonly ObjectCategory _category;
    private readonly ulong _typeNameHash;

    internal OreoTypeExtensionReader(
        ExtensionContext context,
        Type extensionType,
        string extensionId,
        ObjectCategory category,
        ulong typeNameHash)
    {
        _context = context;
        _extensionType = extensionType;
        _extensionId = extensionId;
        _category = category;
        _typeNameHash = typeNameHash;
    }

    private string? ReadRaw(string property, string key)
    {
        var status = _context.TryReadIniValue((uint)_category, _typeNameHash, key, out var raw);
        if (status == OreoIniReadStatus.Found) return raw;
        if (status == OreoIniReadStatus.Missing) return null;
        string reason = status switch
        {
            OreoIniReadStatus.HostUnavailable => "the host does not provide the IniValue callback (host ABI older than Round 57, or a host that does not implement typed INI reads)",
            OreoIniReadStatus.RulesUnavailable => "rules are unavailable outside a hook dispatch (host status -2)",
            OreoIniReadStatus.AccessRefused => "the host refused access outside or over-deep in a hook dispatch (host status -7)",
            OreoIniReadStatus.InvalidArgument => "the host rejected the key argument (host status -1)",
            _ => "the host returned an invalid or inconsistent response",
        };
        throw new OreoTypeExtensionException(
            _extensionType,
            _extensionId,
            _category,
            _typeNameHash,
            key,
            null,
            reason,
            $"Cannot read [OreoIni] key '{key}' for {_extensionId}.{property} ({_category}, type hash 0x{_typeNameHash:x16}): {reason}.");
    }

    private OreoTypeExtensionException InvalidValue(string property, string key, string raw, string reason)
    {
        return new OreoTypeExtensionException(
            _extensionType,
            _extensionId,
            _category,
            _typeNameHash,
            key,
            raw,
            reason,
            $"Invalid [OreoIni] value for {_extensionId}.{property} (key '{key}', {_category}, type hash 0x{_typeNameHash:x16}): '{raw}' is invalid: {reason}.");
    }

    private OreoTypeExtensionException OutOfRange<TValue>(string property, string key, string raw, TValue value, TValue min, TValue max)
        where TValue : IFormattable
    {
        var invariant = CultureInfo.InvariantCulture;
        return InvalidValue(
            property,
            key,
            raw,
            $"value {value.ToString(null, invariant)} is outside the allowed range [{min.ToString(null, invariant)}, {max.ToString(null, invariant)}] (inclusive)");
    }

    /// <summary>Reads a signed 32-bit decimal integer; missing/empty returns <paramref name="defaultValue"/>.</summary>
    public int ReadInt32(string property, string key, int defaultValue, int min, int max)
    {
        var raw = ReadRaw(property, key);
        if (raw == null) return defaultValue;
        if (!int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value))
            throw InvalidValue(property, key, raw, "expected a decimal Int32 (invariant culture)");
        if (value < min || value > max)
            throw OutOfRange(property, key, raw, value, min, max);
        return value;
    }

    /// <summary>Reads an unsigned 32-bit decimal integer; missing/empty returns <paramref name="defaultValue"/>.</summary>
    public uint ReadUInt32(string property, string key, uint defaultValue, uint min, uint max)
    {
        var raw = ReadRaw(property, key);
        if (raw == null) return defaultValue;
        if (!uint.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value))
            throw InvalidValue(property, key, raw, "expected a decimal UInt32 (invariant culture, non-negative)");
        if (value < min || value > max)
            throw OutOfRange(property, key, raw, value, min, max);
        return value;
    }

    /// <summary>Reads a signed 64-bit decimal integer; missing/empty returns <paramref name="defaultValue"/>.</summary>
    public long ReadInt64(string property, string key, long defaultValue, long min, long max)
    {
        var raw = ReadRaw(property, key);
        if (raw == null) return defaultValue;
        if (!long.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value))
            throw InvalidValue(property, key, raw, "expected a decimal Int64 (invariant culture)");
        if (value < min || value > max)
            throw OutOfRange(property, key, raw, value, min, max);
        return value;
    }

    /// <summary>Reads an unsigned 64-bit decimal integer; missing/empty returns <paramref name="defaultValue"/>.</summary>
    public ulong ReadUInt64(string property, string key, ulong defaultValue, ulong min, ulong max)
    {
        var raw = ReadRaw(property, key);
        if (raw == null) return defaultValue;
        if (!ulong.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value))
            throw InvalidValue(property, key, raw, "expected a decimal UInt64 (invariant culture, non-negative)");
        if (value < min || value > max)
            throw OutOfRange(property, key, raw, value, min, max);
        return value;
    }

    /// <summary>Reads a finite single-precision decimal number; missing/empty returns <paramref name="defaultValue"/>.</summary>
    public float ReadSingle(string property, string key, float defaultValue, float min, float max)
    {
        var raw = ReadRaw(property, key);
        if (raw == null) return defaultValue;
        if (!float.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) || float.IsNaN(value) || float.IsInfinity(value))
            throw InvalidValue(property, key, raw, "expected a finite decimal Single (invariant culture; NaN and Infinity are rejected)");
        if (value < min || value > max)
            throw OutOfRange(property, key, raw, value, min, max);
        return value;
    }

    /// <summary>Reads a finite double-precision decimal number; missing/empty returns <paramref name="defaultValue"/>.</summary>
    public double ReadDouble(string property, string key, double defaultValue, double min, double max)
    {
        var raw = ReadRaw(property, key);
        if (raw == null) return defaultValue;
        if (!double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) || double.IsNaN(value) || double.IsInfinity(value))
            throw InvalidValue(property, key, raw, "expected a finite decimal Double (invariant culture; NaN and Infinity are rejected)");
        if (value < min || value > max)
            throw OutOfRange(property, key, raw, value, min, max);
        return value;
    }

    /// <summary>
    /// Reads a boolean: <c>true</c>/<c>false</c>, <c>yes</c>/<c>no</c> (ASCII
    /// case-insensitive) or <c>1</c>/<c>0</c>. Missing/empty returns
    /// <paramref name="defaultValue"/>; any other spelling is an error.
    /// </summary>
    public bool ReadBoolean(string property, string key, bool defaultValue)
    {
        var raw = ReadRaw(property, key);
        if (raw == null) return defaultValue;
        if (raw == "1" || string.Equals(raw, "true", StringComparison.OrdinalIgnoreCase) || string.Equals(raw, "yes", StringComparison.OrdinalIgnoreCase))
            return true;
        if (raw == "0" || string.Equals(raw, "false", StringComparison.OrdinalIgnoreCase) || string.Equals(raw, "no", StringComparison.OrdinalIgnoreCase))
            return false;
        throw InvalidValue(property, key, raw, "expected a boolean: true/false, yes/no, or 1/0 (ASCII case-insensitive)");
    }

    /// <summary>
    /// Reads a string verbatim as the final merged INI store holds it (already
    /// trimmed of surrounding whitespace/comments by the rules parser; no
    /// unquoting or escape processing). Missing/empty returns
    /// <paramref name="defaultValue"/>.
    /// </summary>
    public string ReadString(string property, string key, string defaultValue)
    {
        var raw = ReadRaw(property, key);
        return raw ?? defaultValue;
    }

    /// <summary>
    /// Reads an enum from exactly one declared member name (ASCII
    /// case-insensitive). Round 59 (QA F2): the raw token must be a single
    /// identifier (first character a letter or <c>_</c>, remaining characters
    /// letters, digits or <c>_</c>) and is resolved by comparing it with each
    /// <see cref="Enum.GetNames{TEnum}"/> entry (exact ordinal match first,
    /// then <see cref="StringComparison.OrdinalIgnoreCase"/>); the value is the
    /// corresponding defined member. Numeric spellings, commas/combinations
    /// (even when the combined value equals a named member such as
    /// <c>Ground, Air</c> =&gt; <c>Both</c>), surrounding whitespace, signs
    /// and undefined values are all rejected. Missing/empty returns
    /// <paramref name="defaultValue"/>.
    /// </summary>
    public TEnum ReadEnum<TEnum>(string property, string key, TEnum defaultValue)
        where TEnum : struct, Enum
    {
        var raw = ReadRaw(property, key);
        if (raw == null) return defaultValue;
        if (!IsSingleEnumIdentifier(raw))
            throw InvalidValue(property, key, raw, $"expected exactly one defined {typeof(TEnum).Name} member name (case-insensitive; numeric spellings, commas/combinations and surrounding whitespace are rejected)");
        var names = Enum.GetNames<TEnum>();
        var values = Enum.GetValues<TEnum>();
        for (var i = 0; i < names.Length; i++)
        {
            if (string.Equals(names[i], raw, StringComparison.Ordinal))
                return values[i];
        }
        for (var i = 0; i < names.Length; i++)
        {
            if (string.Equals(names[i], raw, StringComparison.OrdinalIgnoreCase))
                return values[i];
        }
        throw InvalidValue(property, key, raw, $"expected exactly one defined {typeof(TEnum).Name} member name (case-insensitive; numeric spellings, commas/combinations and surrounding whitespace are rejected)");
    }

    private static bool IsSingleEnumIdentifier(string raw)
    {
        if (raw.Length == 0) return false;
        var first = raw[0];
        if (!(char.IsLetter(first) || first == '_')) return false;
        for (var i = 1; i < raw.Length; i++)
        {
            var ch = raw[i];
            if (!(char.IsLetterOrDigit(ch) || ch == '_')) return false;
        }
        return true;
    }
}

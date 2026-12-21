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
    private static long _epoch;
    private static long _scenarioEpoch;
    private static long _revalidateGeneration;

    /// <summary>
    /// Round 62: monotonically increasing rules/configuration epoch. It is
    /// incremented every time cached typed-INI instances are invalidated (via
    /// <see cref="InvalidateAll"/> / <see cref="Clear"/>) or revalidated (via
    /// <see cref="OnScenarioEpoch"/> / <see cref="RevalidateAll"/>) so hosts
    /// and tests can observe that a new read generation is in effect. This is
    /// a managed-side counter; it is not mixed into simulation state hashes or
    /// OEX1 bytes.
    /// </summary>
    public static long Epoch => System.Threading.Interlocked.Read(ref _epoch);

    /// <summary>
    /// Round 62: last scenario/rules epoch announced by the Host through
    /// <see cref="OnScenarioEpoch"/>. Starts at 0. Cached instances remember the
    /// scenario epoch they were parsed under and are never served across an
    /// epoch boundary. Managed-side bookkeeping only; not simulation state.
    /// </summary>
    public static ulong ScenarioEpoch => (ulong)System.Threading.Interlocked.Read(ref _scenarioEpoch);

    internal static ulong CurrentScenarioEpoch => (ulong)System.Threading.Interlocked.Read(ref _scenarioEpoch);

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
            CacheActions[typeof(T)] = static () => OreoTypeExtensionSlot<T>.InvalidateCache();
        }
    }

    private static readonly object ClearGate = new();
    private static readonly Dictionary<Type, Action> ClearActions = new();
    private static readonly Dictionary<Type, Action> CacheActions = new();

    /// <summary>
    /// Round 62: invalidates every cached typed-INI instance for this runtime
    /// while keeping all registrations and descriptors in place. The next
    /// <c>TypeExt&lt;T&gt;</c> access for each type hash re-reads and re-parses
    /// the current values from the Host (failures are still never cached; the
    /// old immutable instances already handed to callers are untouched).
    /// Intended for rules hot-reload / scenario-epoch boundaries and for hosts
    /// that keep the same pack runtime across matches or rulesets. Safe to call
    /// repeatedly and before any registration; increments
    /// <see cref="Epoch"/>. This method is thread-safe: after it returns, no
    /// stale cached instance remains visible to subsequent reads.
    /// </summary>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static void InvalidateAll()
    {
        Action[] actions;
        lock (ClearGate)
        {
            actions = new Action[CacheActions.Count];
            CacheActions.Values.CopyTo(actions, 0);
        }
        System.Threading.Interlocked.Increment(ref _epoch);
        for (var i = 0; i < actions.Length; i++)
            actions[i]();
    }

    /// <summary>
    /// Round 64: explicit lazy revalidation of every cached typed-INI instance.
    /// Use this when a host/pack knows (or suspects) that the raw INI values
    /// served through the Host <c>IniValue</c> callback may have changed since
    /// the instances were parsed, but no new scenario epoch is available
    /// (<see cref="OnScenarioEpoch"/>) and the caller does not want the
    /// unconditional rebuild of <see cref="InvalidateAll"/>. Registrations and
    /// descriptors are kept and <see cref="ScenarioEpoch"/> is unchanged.
    /// Every cached entry becomes stale: its next read re-reads all raw values
    /// for that type hash from the current Host and rebuilds the instance only
    /// when at least one raw value differs. When the raw transcript is
    /// identical the existing immutable instance is returned again (identity
    /// preserved, exactly like a same-rules epoch adoption), so a spurious
    /// call costs Host reads but never breaks callers relying on reference
    /// identity. Parse failures still drop the stale entry and are not cached.
    /// Increments <see cref="Epoch"/> by one per call. This is an explicit
    /// trigger only: the registry does not poll the Host or watch rules files
    /// by itself, and no engine/ABI change is implied. Safe to call repeatedly
    /// and before any registration; thread-safe.
    /// </summary>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static void RevalidateAll()
    {
        System.Threading.Interlocked.Increment(ref _revalidateGeneration);
        System.Threading.Interlocked.Increment(ref _epoch);
    }

    internal static long CurrentRevalidateGeneration => System.Threading.Interlocked.Read(ref _revalidateGeneration);

    /// <summary>
    /// Round 62: scenario/rules epoch reset generated by the Host (new match,
    /// rules hot reload, or snapshot/load adoption). Consecutive non-zero
    /// epochs must increase; <paramref name="epoch"/> 0 or any value not
    /// greater than the last announced epoch is a no-op. A new epoch keeps
    /// registrations and descriptors (there is no re-Register before the next
    /// read), increments <see cref="Epoch"/>, and records
    /// <see cref="ScenarioEpoch"/>. Cached instances are not trusted across
    /// the boundary: the next read re-reads every raw value from the current
    /// Host and rebuilds the immutable instance. If every raw value read is
    /// identical to the previous parse, the existing instance is retained and
    /// re-tagged for the new epoch, so a same-match snapshot/load adoption
    /// (rules unchanged) preserves reference identity for callers; if any raw
    /// value changed (rules hot reload or a new match with different rules)
    /// the new instance replaces it. Parse failures are not cached and drop
    /// the stale entry. Safe to call before any registration and from the
    /// generated reset export.
    /// </summary>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static void OnScenarioEpoch(ulong epoch)
    {
        if (epoch == 0) return;
        lock (ClearGate)
        {
            if (epoch <= (ulong)System.Threading.Interlocked.Read(ref _scenarioEpoch)) return;
            System.Threading.Interlocked.Exchange(ref _scenarioEpoch, unchecked((long)epoch));
        }
        System.Threading.Interlocked.Increment(ref _epoch);
    }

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
        System.Threading.Interlocked.Increment(ref _epoch);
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
    private sealed class Entry
    {
        public Entry(T instance, ulong scenarioEpoch, long revalidateGeneration, string?[] rawValues)
        {
            Instance = instance;
            ScenarioEpoch = scenarioEpoch;
            RevalidateGeneration = revalidateGeneration;
            RawValues = rawValues;
        }

        public T Instance { get; }
        public ulong ScenarioEpoch { get; set; }
        public long RevalidateGeneration { get; set; }
        public string?[] RawValues { get; }
    }

    private static readonly object Gate = new();
    private static readonly Dictionary<(ObjectCategory Category, ulong TypeNameHash), Entry> Cache = new();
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

    /// <summary>
    /// Round 62: drops every cached instance but keeps the registration
    /// descriptor, so the slot stays registered and the next read re-parses
    /// from the current Host (rules epoch / hot reload).
    /// </summary>
    public static void InvalidateCache()
    {
        lock (Gate)
        {
            Cache.Clear();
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
            var scenarioEpoch = OreoTypeExtensionRegistry.CurrentScenarioEpoch;
            var revalidateGeneration = OreoTypeExtensionRegistry.CurrentRevalidateGeneration;
            Cache.TryGetValue(key, out var cached);
            if (cached != null
                && cached.ScenarioEpoch == scenarioEpoch
                && cached.RevalidateGeneration == revalidateGeneration)
                return cached.Instance;
            // Round 62: a stale-epoch entry is never returned as-is. Round 64:
            // the same lazy revalidation also covers an explicit
            // RevalidateAll() generation change. Re-read and rebuild from the
            // current Host/rules; if every raw value read is identical to the
            // previous parse, preserve the existing immutable instance
            // (same-match snapshot/load adoption and a spurious RevalidateAll
            // keep identity); otherwise install the new instance. A parse
            // failure drops the stale entry and is not cached.
            var readLog = new OreoTypeExtensionReadLog();
            var reader = new OreoTypeExtensionReader(context, typeof(T), descriptor.Id, category, typeNameHash, readLog);
            T created;
            try
            {
                created = T.CreateTypeExtension(reader);
            }
            catch
            {
                if (cached != null) Cache.Remove(key);
                throw;
            }
            var rawValues = readLog.ToArray();
            if (cached != null && RawValuesEqual(cached.RawValues, rawValues))
            {
                cached.ScenarioEpoch = scenarioEpoch;
                cached.RevalidateGeneration = revalidateGeneration;
                return cached.Instance;
            }
            Cache[key] = new Entry(created, scenarioEpoch, revalidateGeneration, rawValues);
            return created;
        }
    }

    private static bool RawValuesEqual(string?[] left, string?[] right)
    {
        if (left.Length != right.Length) return false;
        for (var i = 0; i < left.Length; i++)
        {
            if (!string.Equals(left[i], right[i], StringComparison.Ordinal))
                return false;
        }
        return true;
    }
}

/// <summary>
/// Round 62: ordered raw values read from the Host during one generated
/// typed-INI parse. Used only to recognize a stale-epoch (or Round 64
/// RevalidateAll-generation) revalidation whose input values did not actually
/// change, so the immutable cached instance can be retained across a
/// same-match snapshot/load adoption or a spurious explicit revalidation
/// without any reflection or value comparison of parsed members.
/// </summary>
internal sealed class OreoTypeExtensionReadLog
{
    private readonly List<string?> _values = new();

    public void Record(string? raw) => _values.Add(raw);

    public string?[] ToArray() => _values.ToArray();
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
    private readonly OreoTypeExtensionReadLog? _readLog;

    internal OreoTypeExtensionReader(
        ExtensionContext context,
        Type extensionType,
        string extensionId,
        ObjectCategory category,
        ulong typeNameHash,
        OreoTypeExtensionReadLog? readLog = null)
    {
        _context = context;
        _extensionType = extensionType;
        _extensionId = extensionId;
        _category = category;
        _typeNameHash = typeNameHash;
        _readLog = readLog;
    }

    private string? ReadRaw(string property, string key)
    {
        var status = _context.TryReadIniValue((uint)_category, _typeNameHash, key, out var raw);
        if (status == OreoIniReadStatus.Found)
        {
            _readLog?.Record(raw);
            return raw;
        }
        if (status == OreoIniReadStatus.Missing)
        {
            _readLog?.Record(null);
            return null;
        }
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
        if (TryParseBoolean(raw, out var value)) return value;
        throw InvalidValue(property, key, raw, BooleanReason);
    }

    private const string BooleanReason = "expected a boolean: true/false, yes/no, or 1/0 (ASCII case-insensitive)";

    private static bool TryParseBoolean(string raw, out bool value)
    {
        if (raw == "1" || string.Equals(raw, "true", StringComparison.OrdinalIgnoreCase) || string.Equals(raw, "yes", StringComparison.OrdinalIgnoreCase))
        {
            value = true;
            return true;
        }
        if (raw == "0" || string.Equals(raw, "false", StringComparison.OrdinalIgnoreCase) || string.Equals(raw, "no", StringComparison.OrdinalIgnoreCase))
        {
            value = false;
            return true;
        }
        value = false;
        return false;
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
        return ParseSingleEnumMember<TEnum>(property, key, raw);
    }

    private TEnum ParseSingleEnumMember<TEnum>(string property, string key, string raw)
        where TEnum : struct, Enum
    {
        if (!IsSingleEnumIdentifier(raw))
            throw InvalidValue(property, key, raw, SingleEnumReason<TEnum>());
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
        throw InvalidValue(property, key, raw, SingleEnumReason<TEnum>());
    }

    private static string SingleEnumReason<TEnum>() where TEnum : struct, Enum =>
        $"expected exactly one defined {typeof(TEnum).Name} member name (case-insensitive; numeric spellings, commas/combinations and surrounding whitespace are rejected)";

    /// <summary>
    /// Round 62: reads a <c>[Flags]</c> enum from one or more defined member
    /// names separated by <c>,</c> or <c>|</c>. Names are matched exactly first
    /// then ASCII/Unicode case-insensitively; whitespace around a name is
    /// ignored; the resulting value is the bitwise OR of the matched members
    /// (it need not itself be a named member). Combinable only for
    /// <see cref="FlagsAttribute"/> enums: the generator emits this method only
    /// for [Flags] members, while <see cref="ReadEnum{TEnum}"/> keeps rejecting
    /// combinations even for flags enums (Round 59 QA F2 stayed intact).
    /// Empty/leading/trailing/consecutive separators, duplicate names, numeric
    /// spellings and undefined names are all rejected fail-closed.
    /// Missing/empty value returns <paramref name="defaultValue"/>.
    /// </summary>
    public TEnum ReadFlags<TEnum>(string property, string key, TEnum defaultValue)
        where TEnum : struct, Enum
    {
        var raw = ReadRaw(property, key);
        if (raw == null) return defaultValue;
        return ParseFlags<TEnum>(property, key, raw);
    }

    private TEnum ParseFlags<TEnum>(string property, string key, string raw)
        where TEnum : struct, Enum
    {
        var names = Enum.GetNames<TEnum>();
        var values = Enum.GetValues<TEnum>();
        var tokens = raw.Split(',', '|');
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        ulong bits = 0;
        for (var tokenIndex = 0; tokenIndex < tokens.Length; tokenIndex++)
        {
            var token = tokens[tokenIndex].Trim();
            if (token.Length == 0)
                throw InvalidValue(property, key, raw, FlagsReason<TEnum>("empty or repeated separators are rejected"));
            if (!IsSingleEnumIdentifier(token))
                throw InvalidValue(property, key, raw, FlagsReason<TEnum>($"'{token}' is not a single flag name; numeric spellings and whitespace inside a name are rejected"));
            var index = -1;
            for (var i = 0; i < names.Length; i++)
            {
                if (string.Equals(names[i], token, StringComparison.Ordinal))
                {
                    index = i;
                    break;
                }
            }
            if (index < 0)
            {
                for (var i = 0; i < names.Length; i++)
                {
                    if (string.Equals(names[i], token, StringComparison.OrdinalIgnoreCase))
                    {
                        index = i;
                        break;
                    }
                }
            }
            if (index < 0)
                throw InvalidValue(property, key, raw, FlagsReason<TEnum>($"'{token}' is not a defined {typeof(TEnum).Name} member"));
            if (!seen.Add(names[index]))
                throw InvalidValue(property, key, raw, $"duplicate {typeof(TEnum).Name} flag name '{token}' is rejected (each flag may appear at most once)");
            bits |= EnumToBits(values[index]);
        }
        return BitsToEnum<TEnum>(bits);
    }

    private static string FlagsReason<TEnum>(string detail) where TEnum : struct, Enum =>
        $"expected one or more defined {typeof(TEnum).Name} flag names separated by ',' or '|' (case-insensitive; {detail})";

    private static ulong EnumToBits<TEnum>(TEnum value) where TEnum : struct, Enum
    {
        switch (Type.GetTypeCode(Enum.GetUnderlyingType(typeof(TEnum))))
        {
            case TypeCode.SByte:
            case TypeCode.Int16:
            case TypeCode.Int32:
            case TypeCode.Int64:
                return unchecked((ulong)Convert.ToInt64(value, CultureInfo.InvariantCulture));
            default:
                return Convert.ToUInt64(value, CultureInfo.InvariantCulture);
        }
    }

    private static TEnum BitsToEnum<TEnum>(ulong bits) where TEnum : struct, Enum
    {
        switch (Type.GetTypeCode(Enum.GetUnderlyingType(typeof(TEnum))))
        {
            case TypeCode.SByte: return (TEnum)Enum.ToObject(typeof(TEnum), unchecked((sbyte)bits));
            case TypeCode.Int16: return (TEnum)Enum.ToObject(typeof(TEnum), unchecked((short)bits));
            case TypeCode.Int32: return (TEnum)Enum.ToObject(typeof(TEnum), unchecked((int)bits));
            case TypeCode.Int64: return (TEnum)Enum.ToObject(typeof(TEnum), unchecked((long)bits));
            case TypeCode.Byte: return (TEnum)Enum.ToObject(typeof(TEnum), unchecked((byte)bits));
            case TypeCode.UInt16: return (TEnum)Enum.ToObject(typeof(TEnum), unchecked((ushort)bits));
            case TypeCode.UInt32: return (TEnum)Enum.ToObject(typeof(TEnum), unchecked((uint)bits));
            default: return (TEnum)Enum.ToObject(typeof(TEnum), bits);
        }
    }

    // ------------------------------------------------------------------
    // Round 62: nullable value types. Missing/empty always yields the
    // caller's nullable default (null unless the generator supplied an
    // explicit non-null Default). An authored value is parsed and range
    // checked with exactly the scalar rules and diagnostics above; authored
    // empty values are indistinguishable from missing because the Host
    // IniValue channel returns Missing (0) for both.
    // ------------------------------------------------------------------

    /// <summary>Reads an optional signed 32-bit decimal integer; missing/empty returns <paramref name="defaultValue"/> (normally null).</summary>
    public int? ReadNullableInt32(string property, string key, int? defaultValue, int min, int max)
    {
        var raw = ReadRaw(property, key);
        if (raw == null) return defaultValue;
        if (!int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value))
            throw InvalidValue(property, key, raw, "expected a decimal Int32 (invariant culture)");
        if (value < min || value > max)
            throw OutOfRange(property, key, raw, value, min, max);
        return value;
    }

    /// <summary>Reads an optional unsigned 32-bit decimal integer; missing/empty returns <paramref name="defaultValue"/> (normally null).</summary>
    public uint? ReadNullableUInt32(string property, string key, uint? defaultValue, uint min, uint max)
    {
        var raw = ReadRaw(property, key);
        if (raw == null) return defaultValue;
        if (!uint.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value))
            throw InvalidValue(property, key, raw, "expected a decimal UInt32 (invariant culture, non-negative)");
        if (value < min || value > max)
            throw OutOfRange(property, key, raw, value, min, max);
        return value;
    }

    /// <summary>Reads an optional signed 64-bit decimal integer; missing/empty returns <paramref name="defaultValue"/> (normally null).</summary>
    public long? ReadNullableInt64(string property, string key, long? defaultValue, long min, long max)
    {
        var raw = ReadRaw(property, key);
        if (raw == null) return defaultValue;
        if (!long.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value))
            throw InvalidValue(property, key, raw, "expected a decimal Int64 (invariant culture)");
        if (value < min || value > max)
            throw OutOfRange(property, key, raw, value, min, max);
        return value;
    }

    /// <summary>Reads an optional unsigned 64-bit decimal integer; missing/empty returns <paramref name="defaultValue"/> (normally null).</summary>
    public ulong? ReadNullableUInt64(string property, string key, ulong? defaultValue, ulong min, ulong max)
    {
        var raw = ReadRaw(property, key);
        if (raw == null) return defaultValue;
        if (!ulong.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value))
            throw InvalidValue(property, key, raw, "expected a decimal UInt64 (invariant culture, non-negative)");
        if (value < min || value > max)
            throw OutOfRange(property, key, raw, value, min, max);
        return value;
    }

    /// <summary>Reads an optional finite single-precision decimal number; missing/empty returns <paramref name="defaultValue"/> (normally null).</summary>
    public float? ReadNullableSingle(string property, string key, float? defaultValue, float min, float max)
    {
        var raw = ReadRaw(property, key);
        if (raw == null) return defaultValue;
        if (!float.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) || float.IsNaN(value) || float.IsInfinity(value))
            throw InvalidValue(property, key, raw, "expected a finite decimal Single (invariant culture; NaN and Infinity are rejected)");
        if (value < min || value > max)
            throw OutOfRange(property, key, raw, value, min, max);
        return value;
    }

    /// <summary>Reads an optional finite double-precision decimal number; missing/empty returns <paramref name="defaultValue"/> (normally null).</summary>
    public double? ReadNullableDouble(string property, string key, double? defaultValue, double min, double max)
    {
        var raw = ReadRaw(property, key);
        if (raw == null) return defaultValue;
        if (!double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) || double.IsNaN(value) || double.IsInfinity(value))
            throw InvalidValue(property, key, raw, "expected a finite decimal Double (invariant culture; NaN and Infinity are rejected)");
        if (value < min || value > max)
            throw OutOfRange(property, key, raw, value, min, max);
        return value;
    }

    /// <summary>Reads an optional boolean; missing/empty returns <paramref name="defaultValue"/> (normally null).</summary>
    public bool? ReadNullableBoolean(string property, string key, bool? defaultValue)
    {
        var raw = ReadRaw(property, key);
        if (raw == null) return defaultValue;
        if (TryParseBoolean(raw, out var value)) return value;
        throw InvalidValue(property, key, raw, BooleanReason);
    }

    /// <summary>Reads an optional single-member enum; missing/empty returns <paramref name="defaultValue"/> (normally null).</summary>
    public TEnum? ReadNullableEnum<TEnum>(string property, string key, TEnum? defaultValue)
        where TEnum : struct, Enum
    {
        var raw = ReadRaw(property, key);
        if (raw == null) return defaultValue;
        return ParseSingleEnumMember<TEnum>(property, key, raw);
    }

    /// <summary>Reads an optional [Flags] enum using the <see cref="ReadFlags{TEnum}"/> grammar; missing/empty returns <paramref name="defaultValue"/> (normally null).</summary>
    public TEnum? ReadNullableFlags<TEnum>(string property, string key, TEnum? defaultValue)
        where TEnum : struct, Enum
    {
        var raw = ReadRaw(property, key);
        if (raw == null) return defaultValue;
        return ParseFlags<TEnum>(property, key, raw);
    }

    // ------------------------------------------------------------------
    // Round 62: bounded comma-separated collections. Values are split on
    // ',' only (no quoting or escaping), at most MaxCollectionItems items;
    // every item is trimmed of surrounding whitespace; empty items and
    // over-limit lists are rejected fail-closed. Missing/empty returns a
    // fresh copy of the compile-time default array. Returned arrays are new
    // per parsed instance; treat them as read-only configuration.
    // ------------------------------------------------------------------

    /// <summary>Maximum number of comma-separated items accepted by the typed INI collection readers.</summary>
    public const int MaxCollectionItems = 64;

    /// <summary>Reads a bounded comma-separated list of decimal Int32 values; missing/empty returns a fresh copy of <paramref name="defaultValue"/>.</summary>
    public int[] ReadInt32Array(string property, string key, int[] defaultValue, int maxItems)
    {
        var raw = ReadRaw(property, key);
        if (raw == null) return (int[])defaultValue.Clone();
        if (maxItems <= 0) throw new ArgumentOutOfRangeException(nameof(maxItems));
        var tokens = raw.Split(',');
        if (tokens.Length > maxItems)
            throw InvalidValue(property, key, raw, $"expected at most {maxItems} comma-separated Int32 values, got {tokens.Length}");
        var result = new int[tokens.Length];
        for (var i = 0; i < tokens.Length; i++)
        {
            var token = tokens[i].Trim();
            if (token.Length == 0)
                throw InvalidValue(property, key, raw, $"expected comma-separated decimal Int32 values (invariant culture); element {i + 1} is empty");
            if (!int.TryParse(token, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value))
                throw InvalidValue(property, key, raw, $"expected comma-separated decimal Int32 values (invariant culture); element {i + 1} '{token}' is not a decimal Int32");
            result[i] = value;
        }
        return result;
    }

    /// <summary>Reads a bounded comma-separated list of non-empty strings (items trimmed, case preserved, no unquoting); missing/empty returns a fresh copy of <paramref name="defaultValue"/>.</summary>
    public string[] ReadStringArray(string property, string key, string[] defaultValue, int maxItems)
    {
        var raw = ReadRaw(property, key);
        if (raw == null) return (string[])defaultValue.Clone();
        if (maxItems <= 0) throw new ArgumentOutOfRangeException(nameof(maxItems));
        var tokens = raw.Split(',');
        if (tokens.Length > maxItems)
            throw InvalidValue(property, key, raw, $"expected at most {maxItems} comma-separated string values, got {tokens.Length}");
        var result = new string[tokens.Length];
        for (var i = 0; i < tokens.Length; i++)
        {
            var token = tokens[i].Trim();
            if (token.Length == 0)
                throw InvalidValue(property, key, raw, $"expected comma-separated non-empty string values; element {i + 1} is empty");
            result[i] = token;
        }
        return result;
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

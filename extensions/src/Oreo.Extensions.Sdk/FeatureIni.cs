// Round 86 C1: typed functional feature configuration over the official
// read-only [Oreo.Extensions.<...>] channel. Authored values still arrive
// through ExtensionContext.TryReadFeatureIni (raw final-merged strings); this
// layer adds no Host API/ABI field, no Raw binding and no persistent storage.
// It only declares keys, parses/validates them and applies required/default
// policies, keeping Missing, explicit Empty, Valid, Invalid and host failures
// distinct.

using System;
using System.Collections.Generic;
using System.Globalization;

namespace Oreo.Extensions;

/// <summary>
/// Round 86 C1: outcome of one typed feature read
/// (<see cref="TypedFeatureSection.Read{T}"/>). It augments the raw
/// <see cref="OreoFeatureIniStatus"/> with <see cref="Invalid"/> for a value
/// that was authored but failed the key's type, range or enumeration rule.
/// </summary>
public enum OreoFeatureReadStatus
{
    /// <summary>The key was not authored in the final merged rules.</summary>
    Missing,
    /// <summary>The key was authored with an explicit empty value (<c>Key=</c>), including a later layer's empty clearing an earlier value.</summary>
    Empty,
    /// <summary>The key has a non-empty value that passed the key's typed validation.</summary>
    Valid,
    /// <summary>The key has a non-empty value that failed the key's type, range or enumeration validation.</summary>
    Invalid,
    /// <summary>The host does not provide the <c>IniValue</c> callback or its ABI layout is too old.</summary>
    HostUnavailable,
    /// <summary>The host has no rules available at this call site (host status -2).</summary>
    RulesUnavailable,
    /// <summary>The host refused the read outside or over-deep in hook access (host status -7).</summary>
    AccessRefused,
    /// <summary>The host rejected the key argument (host status -1).</summary>
    InvalidArgument,
    /// <summary>The host returned an unrecognized status or malformed value.</summary>
    HostError,
}

/// <summary>
/// Round 86 C1: how a typed feature key treats an explicitly authored empty
/// value (<c>Key=</c>). The reported status is always
/// <see cref="OreoFeatureReadStatus.Empty"/>; this policy only decides whether
/// an effective value is supplied alongside that status.
/// </summary>
public enum FeatureEmptyPolicy
{
    /// <summary>Explicit empty does not resolve to a value (unless a caller inspects the Empty status directly).</summary>
    Reject,
    /// <summary>Explicit empty resolves to the key's declared default. Requires a default value on the key.</summary>
    UseDefault,
    /// <summary>Explicit empty resolves to the empty string. Valid only for <see cref="FeatureIniSchema.String"/> keys.</summary>
    AcceptEmpty,
}

/// <summary>
/// Round 86 C1: result of one typed feature read. Immutable. <see cref="Status"/>
/// reports the authored state and validation outcome; <see cref="HasValue"/>
/// is true when <see cref="Value"/> is usable (a valid value, an accepted
/// explicit empty string, or a declared default applied to Missing/Empty).
/// <see cref="UsedDefault"/> distinguishes a usable default from an authored
/// value. No exception is thrown for authored data: missing required keys,
/// explicit empties and invalid values are all reported in the result.
/// </summary>
public readonly struct OreoFeatureValue<T>
{
    internal OreoFeatureValue(
        string key,
        OreoFeatureReadStatus status,
        T? value,
        string rawValue,
        bool hasValue,
        bool usedDefault,
        string? error)
    {
        Key = key;
        Status = status;
        Value = value;
        RawValue = rawValue;
        HasValue = hasValue;
        UsedDefault = usedDefault;
        Error = error;
    }

    /// <summary>The schema key name that was read.</summary>
    public string Key { get; }

    /// <summary>The read's status. Only <see cref="OreoFeatureReadStatus.Valid"/> means a non-empty authored value passed validation.</summary>
    public OreoFeatureReadStatus Status { get; }

    /// <summary>The typed value when <see cref="HasValue"/> is true; otherwise <c>default(T)</c>.</summary>
    public T? Value { get; }

    /// <summary>The raw final-merged string for a valid or invalid authored value; <c>""</c> for Missing, Empty and host failures.</summary>
    public string RawValue { get; }

    /// <summary>Whether <see cref="Value"/> is usable: Valid, an accepted empty string, or a default applied to Missing/Empty.</summary>
    public bool HasValue { get; }

    /// <summary>Whether <see cref="Value"/> is the key's declared default because the key was Missing or Empty.</summary>
    public bool UsedDefault { get; }

    /// <summary>A diagnostic for Invalid, Missing-without-default, rejected Empty and host failures; null for Valid and resolved defaults.</summary>
    public string? Error { get; }

    /// <summary>Whether this is a valid authored non-empty value (<see cref="Status"/> is Valid).</summary>
    public bool IsValid => Status == OreoFeatureReadStatus.Valid;
}

/// <summary>
/// Round 86 C1: one typed key declared by a <see cref="FeatureIniSchema"/>.
/// Keys are immutable descriptors; read them through
/// <see cref="TypedFeatureSection.Read{T}"/> or
/// <see cref="TypedFeatureSection.TryRead{T}"/>. The engine looks keys up
/// ASCII case-insensitively; the schema's duplicate rules use the same ASCII
/// folding.
/// </summary>
public sealed class FeatureKey<T> : IFeatureKey
{
    private readonly Func<string, FeatureParseResult<T>> _parse;

    internal FeatureKey(
        string name,
        bool hasDefault,
        T? defaultValue,
        FeatureEmptyPolicy emptyPolicy,
        Func<string, FeatureParseResult<T>> parse)
    {
        Name = name;
        HasDefault = hasDefault;
        DefaultValue = defaultValue;
        EmptyPolicy = emptyPolicy;
        _parse = parse;
    }

    /// <summary>The authored key name, sent to the engine verbatim in its original casing.</summary>
    public string Name { get; }

    /// <summary>Whether this key declares a default used when it is Missing (or Empty with <see cref="FeatureEmptyPolicy.UseDefault"/>).</summary>
    public bool HasDefault { get; }

    /// <summary>Whether the key has no default and therefore reports Missing without a value when not authored.</summary>
    public bool IsRequired => !HasDefault;

    /// <summary>The declared default, or <c>null</c>/<c>default</c> when the key has none.</summary>
    public T? DefaultValue { get; }

    /// <summary>The explicit-empty policy applied when the authored state is Empty.</summary>
    public FeatureEmptyPolicy EmptyPolicy { get; }

    internal OreoFeatureValue<T> Resolve(OreoFeatureIniStatus status, string raw)
    {
        switch (status)
        {
            case OreoFeatureIniStatus.Found:
            {
                if (raw.Length == 0)
                {
                    return Failure(OreoFeatureReadStatus.Invalid, "", $"Feature key '{Name}': the host reported Found but supplied no value text.");
                }
                FeatureParseResult<T> parsed = _parse(raw);
                if (!parsed.Success)
                {
                    return new OreoFeatureValue<T>(
                        Name,
                        OreoFeatureReadStatus.Invalid,
                        default,
                        raw,
                        hasValue: false,
                        usedDefault: false,
                        error: $"Feature key '{Name}': {parsed.Error}");
                }
                return new OreoFeatureValue<T>(
                    Name,
                    OreoFeatureReadStatus.Valid,
                    parsed.Value,
                    raw,
                    hasValue: true,
                    usedDefault: false,
                    error: null);
            }
            case OreoFeatureIniStatus.Missing:
                if (HasDefault)
                {
                    return new OreoFeatureValue<T>(
                        Name,
                        OreoFeatureReadStatus.Missing,
                        DefaultValue,
                        "",
                        hasValue: true,
                        usedDefault: true,
                        error: null);
                }
                return Failure(
                    OreoFeatureReadStatus.Missing,
                    "",
                    $"Required feature key '{Name}' is missing.");
            case OreoFeatureIniStatus.Empty:
                switch (EmptyPolicy)
                {
                    case FeatureEmptyPolicy.AcceptEmpty:
                        // Only String keys can declare AcceptEmpty (builder-validated).
                        return new OreoFeatureValue<T>(
                            Name,
                            OreoFeatureReadStatus.Empty,
                            (T)(object)"",
                            "",
                            hasValue: true,
                            usedDefault: false,
                            error: null);
                    case FeatureEmptyPolicy.UseDefault when HasDefault:
                        return new OreoFeatureValue<T>(
                            Name,
                            OreoFeatureReadStatus.Empty,
                            DefaultValue,
                            "",
                            hasValue: true,
                            usedDefault: true,
                            error: null);
                    default:
                        return Failure(
                            OreoFeatureReadStatus.Empty,
                            "",
                            $"Feature key '{Name}' is explicitly empty and does not resolve to a value.");
                }
            case OreoFeatureIniStatus.HostUnavailable:
                return Failure(OreoFeatureReadStatus.HostUnavailable, "", HostErrorText(OreoFeatureIniStatus.HostUnavailable));
            case OreoFeatureIniStatus.RulesUnavailable:
                return Failure(OreoFeatureReadStatus.RulesUnavailable, "", HostErrorText(OreoFeatureIniStatus.RulesUnavailable));
            case OreoFeatureIniStatus.AccessRefused:
                return Failure(OreoFeatureReadStatus.AccessRefused, "", HostErrorText(OreoFeatureIniStatus.AccessRefused));
            case OreoFeatureIniStatus.InvalidArgument:
                return Failure(OreoFeatureReadStatus.InvalidArgument, "", HostErrorText(OreoFeatureIniStatus.InvalidArgument));
            default:
                return Failure(OreoFeatureReadStatus.HostError, "", HostErrorText(OreoFeatureIniStatus.HostError));
        }
    }

    private OreoFeatureValue<T> Failure(OreoFeatureReadStatus status, string raw, string error) =>
        new(Name, status, default, raw, hasValue: false, usedDefault: false, error);

    private string HostErrorText(OreoFeatureIniStatus status) => status switch
    {
        OreoFeatureIniStatus.HostUnavailable => $"Feature key '{Name}': the host does not provide the IniValue callback (host ABI older than Round 57, or no IniValue implementation).",
        OreoFeatureIniStatus.RulesUnavailable => $"Feature key '{Name}': rules are unavailable outside a hook dispatch (host status -2).",
        OreoFeatureIniStatus.AccessRefused => $"Feature key '{Name}': the host refused access outside or over-deep in a hook dispatch (host status -7).",
        OreoFeatureIniStatus.InvalidArgument => $"Feature key '{Name}': the host rejected the key argument (host status -1).",
        OreoFeatureIniStatus.Found => $"Feature key '{Name}': the host returned malformed value text.",
        OreoFeatureIniStatus.Missing => $"Feature key '{Name}': the host returned inconsistent missing state.",
        OreoFeatureIniStatus.Empty => $"Feature key '{Name}': the host returned inconsistent empty state.",
        _ => $"Feature key '{Name}': the host returned an unrecognized status or malformed value.",
    };
}

/// <summary>
/// Round 86 C1: declarative schema for one <c>[Oreo.Extensions.&lt;...&gt;]</c>
/// section. Declare typed keys with <see cref="Bool"/>, <see cref="Int"/>,
/// <see cref="Long"/>, <see cref="Enum"/> and <see cref="String"/>, then bind
/// the schema to an <see cref="ExtensionContext"/> once:
/// <code>
/// var schema = new FeatureIniSchema("Oreo.Extensions.Mars.UI.UnitFilterBar");
/// FeatureKey<bool> enabledKey = schema.Bool("Enabled", defaultValue: true);
/// FeatureKey<int> thresholdKey = schema.Int("Threshold", defaultValue: 5, min: 1, max: 100);
/// FeatureKey<string> orderKey = schema.Enum("Order", new[] { "name", "count", "asc" }, defaultValue: "name");
/// FeatureKey<string> titleKey = schema.String("Title", defaultValue: "Unit Filter");
/// TypedFeatureSection section = schema.Bind(context);
/// OreoFeatureValue&lt;int&gt; threshold = section.Read(thresholdKey);
/// if (section.TryRead(enabledKey, out bool enabled)) { /* use enabled */ }
/// </code>
/// Each builder returns the created <see cref="FeatureKey{T}"/>; keep it and
/// pass it to <see cref="TypedFeatureSection.Read{T}"/>. A key from another schema
/// is rejected with <see cref="ArgumentException"/>. Schema construction
/// validates names, duplicate (ASCII-case-insensitive) keys, ranges, enum
/// lists and defaults with <see cref="ArgumentException"/>; authored data
/// never throws.
/// </summary>
public sealed class FeatureIniSchema
{
    private readonly Dictionary<string, IFeatureKey> _keys =
        new(FeatureSchemaText.AsciiIgnoreCaseComparer);
    private readonly List<string> _keyNames = new();

    /// <summary>Creates an empty schema for one feature section.</summary>
    /// <param name="section">Full section name without brackets, starting ASCII-case-insensitively with <c>Oreo.Extensions.</c>.</param>
    /// <exception cref="ArgumentNullException"><paramref name="section"/> is null.</exception>
    /// <exception cref="ArgumentException"><paramref name="section"/> is not in the feature namespace.</exception>
    public FeatureIniSchema(string section)
    {
        ArgumentNullException.ThrowIfNull(section);
        if (!FeatureSchemaText.HasFeatureSectionPrefix(section))
        {
            throw new ArgumentException(
                "FeatureIniSchema requires a full feature section name starting with 'Oreo.Extensions.' (without brackets).",
                nameof(section));
        }
        Section = section;
    }

    /// <summary>The full section name without brackets, for example <c>Oreo.Extensions.Mars.UI.UnitFilterBar</c>.</summary>
    public string Section { get; }

    /// <summary>The declared key names in declaration order.</summary>
    public IReadOnlyList<string> KeyNames
    {
        get => _keyNames.ToArray();
    }

    /// <summary>
    /// Declares a boolean key. Authored non-empty values are matched ASCII
    /// case-insensitively: <c>yes</c>, <c>true</c>, <c>1</c>, <c>on</c> are
    /// true; <c>no</c>, <c>false</c>, <c>0</c>, <c>off</c> are false. Any
    /// other text is <see cref="OreoFeatureReadStatus.Invalid"/>.
    /// </summary>
    public FeatureKey<bool> Bool(
        string name,
        bool? defaultValue = null,
        FeatureEmptyPolicy emptyPolicy = FeatureEmptyPolicy.Reject)
    {
        ValidateName(name);
        ValidateEmptyPolicy(name, defaultValue.HasValue, emptyPolicy, allowAcceptEmpty: false);
        return Add(new FeatureKey<bool>(
            name,
            defaultValue.HasValue,
            defaultValue ?? default,
            emptyPolicy,
            raw =>
            {
                if (FeatureSchemaText.EqualsIgnoreCase(raw, "yes")
                    || FeatureSchemaText.EqualsIgnoreCase(raw, "true")
                    || FeatureSchemaText.EqualsIgnoreCase(raw, "1")
                    || FeatureSchemaText.EqualsIgnoreCase(raw, "on"))
                {
                    return FeatureParseResult<bool>.Ok(true);
                }
                if (FeatureSchemaText.EqualsIgnoreCase(raw, "no")
                    || FeatureSchemaText.EqualsIgnoreCase(raw, "false")
                    || FeatureSchemaText.EqualsIgnoreCase(raw, "0")
                    || FeatureSchemaText.EqualsIgnoreCase(raw, "off"))
                {
                    return FeatureParseResult<bool>.Ok(false);
                }
                return FeatureParseResult<bool>.Fail($"value '{raw}' is not a valid boolean (expected yes/no, true/false, 1/0 or on/off).");
            }));
    }

    /// <summary>
    /// Declares a 32-bit signed integer key (invariant culture, optional sign,
    /// digits only), validated inclusively against <paramref name="min"/> and
    /// <paramref name="max"/>.
    /// </summary>
    public FeatureKey<int> Int(
        string name,
        int? defaultValue = null,
        int min = int.MinValue,
        int max = int.MaxValue,
        FeatureEmptyPolicy emptyPolicy = FeatureEmptyPolicy.Reject)
    {
        ValidateName(name);
        if (min > max)
        {
            throw new ArgumentException($"Feature key '{name}': min ({min}) must not exceed max ({max}).", nameof(min));
        }
        if (defaultValue is int declared && (declared < min || declared > max))
        {
            throw new ArgumentException($"Feature key '{name}': default {declared} is outside the range {min}..{max}.", nameof(defaultValue));
        }
        ValidateEmptyPolicy(name, defaultValue.HasValue, emptyPolicy, allowAcceptEmpty: false);
        return Add(new FeatureKey<int>(
            name,
            defaultValue.HasValue,
            defaultValue ?? default,
            emptyPolicy,
            raw =>
            {
                if (!int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out int value))
                {
                    return FeatureParseResult<int>.Fail($"value '{raw}' is not a valid Int32.");
                }
                if (value < min || value > max)
                {
                    return FeatureParseResult<int>.Fail($"value {value} is outside the allowed inclusive range {min}..{max}.");
                }
                return FeatureParseResult<int>.Ok(value);
            }));
    }

    /// <summary>
    /// Declares a 64-bit signed integer key (invariant culture, optional sign,
    /// digits only), validated inclusively against <paramref name="min"/> and
    /// <paramref name="max"/>.
    /// </summary>
    public FeatureKey<long> Long(
        string name,
        long? defaultValue = null,
        long min = long.MinValue,
        long max = long.MaxValue,
        FeatureEmptyPolicy emptyPolicy = FeatureEmptyPolicy.Reject)
    {
        ValidateName(name);
        if (min > max)
        {
            throw new ArgumentException($"Feature key '{name}': min ({min}) must not exceed max ({max}).", nameof(min));
        }
        if (defaultValue is long declared && (declared < min || declared > max))
        {
            throw new ArgumentException($"Feature key '{name}': default {declared} is outside the range {min}..{max}.", nameof(defaultValue));
        }
        ValidateEmptyPolicy(name, defaultValue.HasValue, emptyPolicy, allowAcceptEmpty: false);
        return Add(new FeatureKey<long>(
            name,
            defaultValue.HasValue,
            defaultValue ?? default,
            emptyPolicy,
            raw =>
            {
                if (!long.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out long value))
                {
                    return FeatureParseResult<long>.Fail($"value '{raw}' is not a valid Int64.");
                }
                if (value < min || value > max)
                {
                    return FeatureParseResult<long>.Fail($"value {value} is outside the allowed inclusive range {min}..{max}.");
                }
                return FeatureParseResult<long>.Ok(value);
            }));
    }

    /// <summary>
    /// Declares an enumerated string key. Authored values are matched ASCII
    /// case-insensitively against <paramref name="allowedValues"/> and the
    /// canonical declared spelling is returned; anything else is
    /// <see cref="OreoFeatureReadStatus.Invalid"/>. Allowed values must be
    /// non-empty, unique ASCII-case-insensitively, and the optional default
    /// must be one of them (returned in its canonical declared spelling).
    /// </summary>
    public FeatureKey<string> Enum(
        string name,
        IReadOnlyList<string> allowedValues,
        string? defaultValue = null,
        FeatureEmptyPolicy emptyPolicy = FeatureEmptyPolicy.Reject)
    {
        ValidateName(name);
        ArgumentNullException.ThrowIfNull(allowedValues);
        if (allowedValues.Count == 0)
        {
            throw new ArgumentException($"Feature key '{name}': at least one allowed enum value is required.", nameof(allowedValues));
        }
        var canonical = new string[allowedValues.Count];
        for (int i = 0; i < allowedValues.Count; i++)
        {
            string? allowed = allowedValues[i];
            if (string.IsNullOrEmpty(allowed) || string.IsNullOrWhiteSpace(allowed))
            {
                throw new ArgumentException($"Feature key '{name}': enum values must be non-empty and non-whitespace.", nameof(allowedValues));
            }
            for (int j = 0; j < i; j++)
            {
                if (FeatureSchemaText.EqualsIgnoreCase(canonical[j], allowed))
                {
                    throw new ArgumentException($"Feature key '{name}': enum value '{allowed}' duplicates '{canonical[j]}' (matched ASCII case-insensitively).", nameof(allowedValues));
                }
            }
            canonical[i] = allowed;
        }
        bool hasDefault = defaultValue is not null;
        string? canonicalDefault = null;
        if (hasDefault)
        {
            foreach (string allowed in canonical)
            {
                if (FeatureSchemaText.EqualsIgnoreCase(allowed, defaultValue!))
                {
                    canonicalDefault = allowed;
                    break;
                }
            }
            if (canonicalDefault is null)
            {
                throw new ArgumentException($"Feature key '{name}': default '{defaultValue}' is not one of the allowed enum values ({string.Join(", ", canonical)}).", nameof(defaultValue));
            }
        }
        ValidateEmptyPolicy(name, hasDefault, emptyPolicy, allowAcceptEmpty: false);
        return Add(new FeatureKey<string>(
            name,
            hasDefault,
            canonicalDefault,
            emptyPolicy,
            raw =>
            {
                foreach (string allowed in canonical)
                {
                    if (FeatureSchemaText.EqualsIgnoreCase(allowed, raw))
                    {
                        return FeatureParseResult<string>.Ok(allowed);
                    }
                }
                return FeatureParseResult<string>.Fail($"value '{raw}' is not one of the allowed enum values ({string.Join(", ", canonical)}).");
            }));
    }

    /// <summary>
    /// Declares a free-text string key. A non-empty authored value is returned
    /// verbatim (after the INI parser's surrounding whitespace/comment
    /// removal). A <c>null</c> default means the key is required; an explicit
    /// empty is controlled by <paramref name="emptyPolicy"/> (use
    /// <see cref="FeatureEmptyPolicy.AcceptEmpty"/> to resolve it to <c>""</c>
    /// while still reporting Empty).
    /// </summary>
    public FeatureKey<string> String(
        string name,
        string? defaultValue = null,
        FeatureEmptyPolicy emptyPolicy = FeatureEmptyPolicy.Reject)
    {
        ValidateName(name);
        bool hasDefault = defaultValue is not null;
        ValidateEmptyPolicy(name, hasDefault, emptyPolicy, allowAcceptEmpty: true);
        return Add(new FeatureKey<string>(
            name,
            hasDefault,
            defaultValue,
            emptyPolicy,
            raw => FeatureParseResult<string>.Ok(raw)));
    }

    /// <summary>
    /// Binds this schema to a context for typed reads. Binding performs no
    /// host call; each <see cref="TypedFeatureSection.Read{T}"/> performs one
    /// read-only feature lookup.
    /// </summary>
    /// <exception cref="ArgumentNullException"><paramref name="context"/> is null.</exception>
    public TypedFeatureSection Bind(ExtensionContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        return new TypedFeatureSection(context, this);
    }

    internal bool Owns(IFeatureKey key) =>
        _keys.TryGetValue(key.Name, out IFeatureKey? registered) && ReferenceEquals(registered, key);

    private FeatureKey<T> Add<T>(FeatureKey<T> key)
    {
        if (_keys.ContainsKey(key.Name))
        {
            throw new ArgumentException($"Feature key '{key.Name}' is already declared in schema for section '{Section}' (names are matched ASCII case-insensitively).", nameof(key));
        }
        _keys.Add(key.Name, key);
        _keyNames.Add(key.Name);
        return key;
    }

    private static void ValidateName(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        if (name.Length == 0 || string.IsNullOrWhiteSpace(name))
        {
            throw new ArgumentException("Feature key name must be non-empty and non-whitespace.", nameof(name));
        }
        foreach (char value in name)
        {
            if (value is '=' or '\r' or '\n' or ';' || value == '\0')
            {
                throw new ArgumentException($"Feature key name '{name}' contains a character that cannot be authored as an INI key (one of '=', ';', CR, LF, NUL).", nameof(name));
            }
        }
        if (char.IsWhiteSpace(name[0]) || char.IsWhiteSpace(name[^1]))
        {
            throw new ArgumentException($"Feature key name '{name}' must not start or end with whitespace; the INI parser trims key text.", nameof(name));
        }
    }

    private static void ValidateEmptyPolicy(string name, bool hasDefault, FeatureEmptyPolicy emptyPolicy, bool allowAcceptEmpty)
    {
        switch (emptyPolicy)
        {
            case FeatureEmptyPolicy.Reject:
                return;
            case FeatureEmptyPolicy.UseDefault:
                if (!hasDefault)
                {
                    throw new ArgumentException($"Feature key '{name}': FeatureEmptyPolicy.UseDefault requires a declared default value.", nameof(emptyPolicy));
                }
                return;
            case FeatureEmptyPolicy.AcceptEmpty:
                if (!allowAcceptEmpty)
                {
                    throw new ArgumentException($"Feature key '{name}': FeatureEmptyPolicy.AcceptEmpty is only valid for String keys.", nameof(emptyPolicy));
                }
                return;
            default:
                throw new ArgumentOutOfRangeException(nameof(emptyPolicy), emptyPolicy, $"Feature key '{name}': unknown empty policy.");
        }
    }
}

/// <summary>
/// Round 86 C1: a schema bound to one <see cref="ExtensionContext"/>. Read
/// keys with <see cref="Read{T}"/> for a full result or
/// <see cref="TryRead{T}"/> when only the resolved value matters. Each read
/// calls the read-only feature channel and applies the key's validation and
/// default policy; authored invalid data is reported in the result, never
/// thrown.
/// </summary>
public sealed class TypedFeatureSection
{
    private readonly ExtensionContext _context;
    private readonly FeatureIniSchema _schema;

    internal TypedFeatureSection(ExtensionContext context, FeatureIniSchema schema)
    {
        _context = context;
        _schema = schema;
    }

    /// <summary>The schema this section is bound to, including its feature section name.</summary>
    public FeatureIniSchema Schema => _schema;

    /// <summary>
    /// Reads and validates one declared key. <see cref="OreoFeatureValue{T}.Status"/>
    /// reports Missing, Empty, Valid, Invalid or a host failure; see
    /// <see cref="OreoFeatureValue{T}"/> for the default and error fields.
    /// </summary>
    /// <exception cref="ArgumentNullException"><paramref name="key"/> is null.</exception>
    /// <exception cref="ArgumentException"><paramref name="key"/> is not a key declared by this bound schema.</exception>
    public OreoFeatureValue<T> Read<T>(FeatureKey<T> key)
    {
        ArgumentNullException.ThrowIfNull(key);
        if (!_schema.Owns(key))
        {
            throw new ArgumentException($"Feature key '{key.Name}' is not declared by the bound schema for section '{_schema.Section}'.", nameof(key));
        }
        OreoFeatureIniStatus status = _context.TryReadFeatureIni(_schema.Section, key.Name, out string raw);
        return key.Resolve(status, raw);
    }

    /// <summary>
    /// Convenience wrapper over <see cref="Read{T}"/>: returns true and the
    /// usable value when <see cref="OreoFeatureValue{T}.HasValue"/> is true.
    /// Returns false and sets <paramref name="value"/> to <c>default</c> for a
    /// missing required key, a rejected explicit empty, an invalid value or a
    /// host failure. Use <see cref="Read{T}"/> when the distinct status or
    /// error is needed.
    /// </summary>
    public bool TryRead<T>(FeatureKey<T> key, out T value)
    {
        OreoFeatureValue<T> result = Read(key);
        if (result.HasValue)
        {
            value = result.Value!;
            return true;
        }
        value = default!;
        return false;
    }
}

internal interface IFeatureKey
{
    string Name { get; }
}

internal readonly struct FeatureParseResult<T>
{
    private FeatureParseResult(bool success, T value, string? error)
    {
        Success = success;
        Value = value;
        Error = error;
    }

    public bool Success { get; }

    public T Value { get; }

    public string? Error { get; }

    public static FeatureParseResult<T> Ok(T value) => new(true, value, null);

    public static FeatureParseResult<T> Fail(string error) => new(false, default!, error);
}

internal static class FeatureSchemaText
{
    private const string LowerFeatureSectionPrefix = "oreo.extensions.";

    public static IEqualityComparer<string> AsciiIgnoreCaseComparer { get; } = new AsciiComparer();

    public static char AsciiLower(char value) =>
        value is >= 'A' and <= 'Z' ? (char)(value + ('a' - 'A')) : value;

    public static string AsciiLower(string text)
    {
        char[] chars = text.ToCharArray();
        for (int i = 0; i < chars.Length; i++)
        {
            chars[i] = AsciiLower(chars[i]);
        }
        return new string(chars);
    }

    public static bool EqualsIgnoreCase(string left, string right)
    {
        if (left.Length != right.Length)
        {
            return false;
        }
        for (int i = 0; i < left.Length; i++)
        {
            if (AsciiLower(left[i]) != AsciiLower(right[i]))
            {
                return false;
            }
        }
        return true;
    }

    public static bool HasFeatureSectionPrefix(string section)
    {
        if (section.Length < LowerFeatureSectionPrefix.Length)
        {
            return false;
        }
        for (int i = 0; i < LowerFeatureSectionPrefix.Length; i++)
        {
            char expected = LowerFeatureSectionPrefix[i];
            char value = section[i];
            if (value is >= 'A' and <= 'Z')
            {
                value = (char)(value + ('a' - 'A'));
            }
            if (value != expected)
            {
                return false;
            }
        }
        return true;
    }

    private sealed class AsciiComparer : IEqualityComparer<string>
    {
        public bool Equals(string? x, string? y)
        {
            if (ReferenceEquals(x, y))
            {
                return true;
            }
            return x is not null && y is not null && EqualsIgnoreCase(x, y);
        }

        public int GetHashCode(string obj)
        {
            int hash = 17;
            foreach (char value in obj)
            {
                hash = unchecked(hash * 31 + AsciiLower(value));
            }
            return hash;
        }
    }
}

using System;

namespace Oreo.Extensions;

/// <summary>
/// Round 86 RFC 0002 R26/G12: marks a pack-local partial class as the
/// declarative schema for one functional-feature configuration section
/// (<c>[Oreo.Extensions.&lt;...&gt;]</c> in the final merged rules). The generic
/// <c>OreoFeatureConfigGenerator</c> emits pack-local <see cref="FeatureIniSchema"/>
/// and <see cref="FeatureKey{T}"/> members for every
/// <see cref="OreoFeatureIniKeyAttribute"/> on the class, reusing the existing
/// public SDK builders. Nothing is emitted into platform assemblies, no Host
/// ABI or engine data is involved and no per-mod platform code is generated.
/// <para>
/// The generated members are compiled into the declaring pack assembly only:
/// <c>Schema</c> (the <see cref="FeatureIniSchema"/>), one
/// <c>FeatureKey&lt;T&gt;</c> property per declared key (named by the key) and
/// <c>Bind(ExtensionContext)</c> (calls <see cref="FeatureIniSchema.Bind"/>).
/// Invalid declarations fail the pack build with diagnostics OREO014-OREO017.
/// The handwritten <see cref="FeatureIniSchema"/> API remains fully supported.
/// </para>
/// </summary>
[AttributeUsage(AttributeTargets.Class, AllowMultiple = false, Inherited = false)]
public sealed class OreoFeatureIniAttribute : Attribute
{
    /// <summary>Declares the feature section. Must start ASCII-case-insensitively with <c>Oreo.Extensions.</c>.</summary>
    public OreoFeatureIniAttribute(string section)
    {
        Section = section;
    }

    /// <summary>Full section name without brackets, for example <c>Oreo.Extensions.Demo.AttachEffect</c>.</summary>
    public string Section { get; }
}

/// <summary>
/// Round 86 RFC 0002 R26/G12: declares one typed key of the
/// <see cref="OreoFeatureIniAttribute"/> schema on a pack-local partial class.
/// Repeat the attribute once per key; keys are unique ASCII
/// case-insensitively. The generated member reuses the existing SDK builder
/// for <paramref name="valueType"/>:
/// <list type="bullet">
/// <item><description><c>typeof(bool)</c> -&gt; <see cref="FeatureIniSchema.Bool"/> (yes/no, true/false, 1/0, on/off).</description></item>
/// <item><description><c>typeof(int)</c> -&gt; <see cref="FeatureIniSchema.Int"/> with optional inclusive <see cref="Min"/>/<see cref="Max"/>.</description></item>
/// <item><description><c>typeof(long)</c> -&gt; <see cref="FeatureIniSchema.Long"/> with optional inclusive <see cref="Min"/>/<see cref="Max"/>.</description></item>
/// <item><description><c>typeof(string)</c> -&gt; <see cref="FeatureIniSchema.String"/>; when <see cref="EnumValues"/> is set, <see cref="FeatureIniSchema.Enum"/> with an ASCII-case-insensitive allowed list and canonical declared spelling.</description></item>
/// </list>
/// <see cref="Default"/> absent or <c>null</c> means the key is required
/// (no declared default). <see cref="EmptyPolicy"/> follows the runtime
/// <see cref="FeatureEmptyPolicy"/> rules: <see cref="FeatureEmptyPolicy.UseDefault"/>
/// requires a declared default and <see cref="FeatureEmptyPolicy.AcceptEmpty"/>
/// is valid only for string keys. The attributed class must be a top-level,
/// non-generic, non-record partial class; key names must be valid C# identifiers
/// so they can name the generated <see cref="FeatureKey{T}"/> members.
/// </summary>
[AttributeUsage(AttributeTargets.Class, AllowMultiple = true, Inherited = false)]
public sealed class OreoFeatureIniKeyAttribute : Attribute
{
    /// <summary>Declares one typed key and its value type.</summary>
    /// <param name="key">INI key name authored in the section (no <c>=</c>, <c>;</c>, CR/LF/NUL or surrounding whitespace).</param>
    /// <param name="valueType">One of <c>typeof(bool)</c>, <c>typeof(int)</c>, <c>typeof(long)</c>, <c>typeof(string)</c>.</param>
    public OreoFeatureIniKeyAttribute(string key, Type valueType)
    {
        Key = key;
        ValueType = valueType;
    }

    /// <summary>The authored key name, matched ASCII case-insensitively by the engine.</summary>
    public string Key { get; }

    /// <summary>The C# value type selecting the SDK builder for this key.</summary>
    public Type ValueType { get; }

    /// <summary>
    /// Constant declared default used when the key is missing (or when it is
    /// explicitly empty and <see cref="EmptyPolicy"/> is
    /// <see cref="FeatureEmptyPolicy.UseDefault"/>). Absent/null means required.
    /// The constant must match the key's value type (for string keys either a
    /// plain default or, when <see cref="EnumValues"/> is set, one of the
    /// allowed enum values, ASCII case-insensitively).
    /// </summary>
    public object? Default { get; set; }

    /// <summary>Inclusive lower bound for int/long keys only. Must be a constant of the matching key type.</summary>
    public object? Min { get; set; }

    /// <summary>Inclusive upper bound for int/long keys only. Must be a constant of the matching key type.</summary>
    public object? Max { get; set; }

    /// <summary>
    /// Allowed string values for an enumerated string key. Valid only for
    /// <c>typeof(string)</c>; non-empty, non-whitespace, unique ASCII
    /// case-insensitively. When set, the generated member uses
    /// <see cref="FeatureIniSchema.Enum"/> and returns the canonical declared
    /// spelling; when absent the key is free-form <see cref="FeatureIniSchema.String"/>.
    /// </summary>
    public string[]? EnumValues { get; set; }

    /// <summary>Policy for an explicitly authored empty value (<c>Key=</c>). Defaults to <see cref="FeatureEmptyPolicy.Reject"/>.</summary>
    public FeatureEmptyPolicy EmptyPolicy { get; set; } = FeatureEmptyPolicy.Reject;
}

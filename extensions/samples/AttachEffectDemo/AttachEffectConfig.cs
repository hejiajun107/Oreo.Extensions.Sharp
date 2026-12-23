using System;
using System.Collections.Generic;
using System.Globalization;
using Oreo.Extensions;

namespace AttachEffectDemo;

/// <summary>
/// Effective typed C1 settings for the AttachEffect tracer, together with the
/// per-key diagnostics the component logs. <see cref="Diagnostics"/> preserves
/// the typed read status (Missing/Empty/Valid/Invalid or a host failure) for
/// every schema key; <see cref="Summary"/> is the single configured-values line.
/// </summary>
public sealed class AttachEffectSettings
{
    /// <summary>Effective Enabled value (declared default true).</summary>
    public bool Enabled { get; init; }

    /// <summary>Effective DurationFrames value (declared default 300, typed range 1..60000).</summary>
    public int DurationFrames { get; init; }

    /// <summary>Effective FirepowerFixedPoint value (declared default 98304 = 1.5 in 16.16 fixed point, typed range &gt;= 1).</summary>
    public long FirepowerFixedPoint { get; init; }

    /// <summary>Effective AnimationIndex value (declared default 0, typed range &gt;= 0).</summary>
    public int AnimationIndex { get; init; }

    /// <summary>Canonical EmptyPolicy spelling used for this read ("Reject" or "UseDefault").</summary>
    public string EmptyPolicy { get; init; } = AttachEffectConfig.EmptyPolicyReject;

    /// <summary>One diagnostic line per typed key read, in read order (EmptyPolicy first, then the four settings).</summary>
    public IReadOnlyList<string> Diagnostics { get; init; } = Array.Empty<string>();

    /// <summary>The configured-values summary including per-key status and UsedDefault flags.</summary>
    public string Summary { get; init; } = "";
}

/// <summary>
/// Typed C1 configuration for <see cref="AttachEffectTracerComponent"/>, read
/// through the public SDK <see cref="FeatureIniSchema"/> /
/// <see cref="TypedFeatureSection"/> over <c>[Oreo.Extensions.Demo.AttachEffect]</c>.
/// The schema declares:
/// <list type="bullet">
/// <item><c>Enabled</c>: Bool, default true.</item>
/// <item><c>DurationFrames</c>: Int, default 300, inclusive range 1..60000.</item>
/// <item><c>FirepowerFixedPoint</c>: Long, default 98304 (1.5 in 16.16 fixed point), range 1..long.MaxValue.</item>
/// <item><c>AnimationIndex</c>: Int, default 0, range 0..int.MaxValue.</item>
/// <item><c>EmptyPolicy</c>: Enum UseDefault/Reject, default Reject (matched ASCII case-insensitively, canonical spelling returned).</item>
/// </list>
/// <para>
/// Missing keys resolve to their declared default through the typed layer
/// (Status=Missing, HasValue=true, UsedDefault=true). Explicit <c>Key=</c> is
/// governed by <c>EmptyPolicy</c>: <c>UseDefault</c> resolves it to the
/// declared default (Status=Empty, HasValue=true, UsedDefault=true); the
/// default <c>Reject</c> leaves it without a value (Status=Empty,
/// HasValue=false, UsedDefault=false) and the typed layer reports an Error.
/// An authored value that fails type/range/enum validation is always
/// <c>Invalid</c> with HasValue=false and UsedDefault=false, even when
/// EmptyPolicy=UseDefault; host failures likewise never resolve to a default.
/// </para>
/// <para>
/// Sample consumer policy for a key the typed layer did not resolve (rejected
/// explicit Empty, Invalid, or a host failure): keep the tracer's initial
/// built-in default for that key so the effect stays safe and deterministic.
/// That fallback is never reported as a typed default: the per-key diagnostic
/// records status/hasValue/usedDefault/raw/error and the summary counts the key
/// under typedUnresolved, not typedUsedDefault. The invalid raw value is never
/// applied. The schema is read once lazily on the first simulation hook and
/// cached in the component; there is no reload/epoch support yet.
/// </para>
/// </summary>
public static class AttachEffectConfig
{
    /// <summary>Full feature section name (without brackets).</summary>
    public const string Section = "Oreo.Extensions.Demo.AttachEffect";

    /// <summary>Declared default for Enabled.</summary>
    public const bool DefaultEnabled = true;

    /// <summary>Declared default for DurationFrames.</summary>
    public const int DefaultDurationFrames = 300;

    /// <summary>Inclusive minimum for DurationFrames.</summary>
    public const int MinDurationFrames = 1;

    /// <summary>Inclusive maximum for DurationFrames.</summary>
    public const int MaxDurationFrames = 60_000;

    /// <summary>Declared default for FirepowerFixedPoint: 1.5 in 16.16 fixed point.</summary>
    public const long DefaultFirepowerFixedPoint = 98_304;

    /// <summary>Inclusive minimum for FirepowerFixedPoint (strictly positive).</summary>
    public const long MinFirepowerFixedPoint = 1;

    /// <summary>Declared default for AnimationIndex.</summary>
    public const int DefaultAnimationIndex = 0;

    /// <summary>Inclusive minimum for AnimationIndex.</summary>
    public const int MinAnimationIndex = 0;

    /// <summary>Canonical EmptyPolicy value that rejects explicit empty values.</summary>
    public const string EmptyPolicyReject = "Reject";

    /// <summary>Canonical EmptyPolicy value that resolves explicit empty values to the declared default.</summary>
    public const string EmptyPolicyUseDefault = "UseDefault";

    private static readonly string[] EmptyPolicyValues = { EmptyPolicyUseDefault, EmptyPolicyReject };

    // EmptyPolicy itself is always Reject + default Reject: an explicit
    // `EmptyPolicy=` never resolves to a value and the sample keeps Reject.
    private static readonly FeatureIniSchema PolicySchema = new(Section);
    private static readonly FeatureKey<string> EmptyPolicyKey = PolicySchema.Enum(
        "EmptyPolicy", EmptyPolicyValues, defaultValue: EmptyPolicyReject, emptyPolicy: FeatureEmptyPolicy.Reject);

    // Two bindings of the same four setting keys: strict Reject (default) and
    // UseDefault. The selected binding is chosen by the authored EmptyPolicy.
    private static readonly SettingsKeys RejectKeys = new(FeatureEmptyPolicy.Reject);
    private static readonly SettingsKeys UseDefaultKeys = new(FeatureEmptyPolicy.UseDefault);

    private sealed class SettingsKeys
    {
        internal SettingsKeys(FeatureEmptyPolicy emptyPolicy)
        {
            Schema = new FeatureIniSchema(Section);
            Enabled = Schema.Bool("Enabled", defaultValue: DefaultEnabled, emptyPolicy: emptyPolicy);
            DurationFrames = Schema.Int("DurationFrames", defaultValue: DefaultDurationFrames,
                min: MinDurationFrames, max: MaxDurationFrames, emptyPolicy: emptyPolicy);
            FirepowerFixedPoint = Schema.Long("FirepowerFixedPoint", defaultValue: DefaultFirepowerFixedPoint,
                min: MinFirepowerFixedPoint, max: long.MaxValue, emptyPolicy: emptyPolicy);
            AnimationIndex = Schema.Int("AnimationIndex", defaultValue: DefaultAnimationIndex,
                min: MinAnimationIndex, max: int.MaxValue, emptyPolicy: emptyPolicy);
        }

        internal FeatureIniSchema Schema { get; }
        internal FeatureKey<bool> Enabled { get; }
        internal FeatureKey<int> DurationFrames { get; }
        internal FeatureKey<long> FirepowerFixedPoint { get; }
        internal FeatureKey<int> AnimationIndex { get; }
    }

    /// <summary>
    /// Reads and validates the five typed keys from the final merged rules.
    /// Authored data and host failures never throw; every outcome is reported
    /// in the returned <see cref="AttachEffectSettings"/>.
    /// </summary>
    public static AttachEffectSettings Read(ExtensionContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var diagnostics = new List<string>(5);
        int usedDefaultCount = 0;
        int invalidCount = 0;
        int unresolvedCount = 0;

        // 1. EmptyPolicy selects how explicit `Key=` is treated for the four setting keys.
        OreoFeatureValue<string> policyResult = PolicySchema.Bind(context).Read(EmptyPolicyKey);
        diagnostics.Add(Describe("EmptyPolicy", policyResult));
        Accumulate(policyResult, ref usedDefaultCount, ref invalidCount, ref unresolvedCount);
        string policy = policyResult.HasValue && policyResult.Value != null ? policyResult.Value : EmptyPolicyReject;

        // 2. Read the four settings through the matching typed binding.
        SettingsKeys keys = string.Equals(policy, EmptyPolicyUseDefault, StringComparison.Ordinal)
            ? UseDefaultKeys
            : RejectKeys;
        TypedFeatureSection section = keys.Schema.Bind(context);

        OreoFeatureValue<bool> enabledResult = section.Read(keys.Enabled);
        diagnostics.Add(Describe("Enabled", enabledResult));
        Accumulate(enabledResult, ref usedDefaultCount, ref invalidCount, ref unresolvedCount);

        OreoFeatureValue<int> framesResult = section.Read(keys.DurationFrames);
        diagnostics.Add(Describe("DurationFrames", framesResult));
        Accumulate(framesResult, ref usedDefaultCount, ref invalidCount, ref unresolvedCount);

        OreoFeatureValue<long> firepowerResult = section.Read(keys.FirepowerFixedPoint);
        diagnostics.Add(Describe("FirepowerFixedPoint", firepowerResult));
        Accumulate(firepowerResult, ref usedDefaultCount, ref invalidCount, ref unresolvedCount);

        OreoFeatureValue<int> animationResult = section.Read(keys.AnimationIndex);
        diagnostics.Add(Describe("AnimationIndex", animationResult));
        Accumulate(animationResult, ref usedDefaultCount, ref invalidCount, ref unresolvedCount);

        // 3. Apply only values the typed layer actually resolved. Anything
        //    else keeps the tracer's initial built-in default and stays counted
        //    as unresolved (never as UsedDefault).
        bool enabled = enabledResult.HasValue ? enabledResult.Value : DefaultEnabled;
        int frames = framesResult.HasValue ? framesResult.Value : DefaultDurationFrames;
        long firepower = firepowerResult.HasValue ? firepowerResult.Value : DefaultFirepowerFixedPoint;
        int animation = animationResult.HasValue ? animationResult.Value : DefaultAnimationIndex;

        string summary = "configured section=" + Section
            + " enabled=" + (enabled ? "1" : "0")
            + " frames=" + frames.ToString(CultureInfo.InvariantCulture)
            + " firepower=" + firepower.ToString(CultureInfo.InvariantCulture)
            + " anim=" + animation.ToString(CultureInfo.InvariantCulture)
            + " emptyPolicy=" + policy
            + " enabledStatus=" + enabledResult.Status
            + " enabledUsedDefault=" + (enabledResult.UsedDefault ? "1" : "0")
            + " framesStatus=" + framesResult.Status
            + " framesUsedDefault=" + (framesResult.UsedDefault ? "1" : "0")
            + " firepowerStatus=" + firepowerResult.Status
            + " firepowerUsedDefault=" + (firepowerResult.UsedDefault ? "1" : "0")
            + " animStatus=" + animationResult.Status
            + " animUsedDefault=" + (animationResult.UsedDefault ? "1" : "0")
            + " policyStatus=" + policyResult.Status
            + " policyUsedDefault=" + (policyResult.UsedDefault ? "1" : "0")
            + " typedUsedDefault=" + usedDefaultCount.ToString(CultureInfo.InvariantCulture)
            + " typedInvalid=" + invalidCount.ToString(CultureInfo.InvariantCulture)
            + " typedUnresolved=" + unresolvedCount.ToString(CultureInfo.InvariantCulture)
            + " unresolvedKeptInitialDefault=" + unresolvedCount.ToString(CultureInfo.InvariantCulture);

        return new AttachEffectSettings
        {
            Enabled = enabled,
            DurationFrames = frames,
            FirepowerFixedPoint = firepower,
            AnimationIndex = animation,
            EmptyPolicy = policy,
            Diagnostics = diagnostics,
            Summary = summary,
        };
    }

    private static void Accumulate<T>(
        OreoFeatureValue<T> result,
        ref int usedDefaultCount,
        ref int invalidCount,
        ref int unresolvedCount)
    {
        if (result.UsedDefault) usedDefaultCount++;
        if (result.Status == OreoFeatureReadStatus.Invalid) invalidCount++;
        if (!result.HasValue) unresolvedCount++;
    }

    private static string Describe<T>(string key, OreoFeatureValue<T> result)
    {
        string value = result.HasValue ? FormatValue(result.Value) : "<none>";
        string raw = result.RawValue.Length == 0 ? "''" : "'" + result.RawValue + "'";
        string error = result.Error == null ? "<none>" : "'" + result.Error + "'";
        return "config section=" + Section
            + " key=" + key
            + " status=" + result.Status
            + " hasValue=" + (result.HasValue ? "1" : "0")
            + " usedDefault=" + (result.UsedDefault ? "1" : "0")
            + " value=" + value
            + " raw=" + raw
            + " error=" + error;
    }

    private static string FormatValue<T>(T value)
    {
        switch (value)
        {
            case null:
                return "<null>";
            case bool boolean:
                return boolean ? "1" : "0";
            case string text:
                return text;
            case IFormattable formattable:
                return formattable.ToString(null, CultureInfo.InvariantCulture);
            default:
                return value.ToString() ?? "<null>";
        }
    }
}

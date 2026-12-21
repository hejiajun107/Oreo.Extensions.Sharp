using System;
using Oreo.Extensions;

namespace TypedIniProbe;

public enum Stance : byte
{
    None = 0,
    Hold = 1,
    Assault = 2,
}

/// <summary>Round 62 probe flags enum with a zero member; combination values need not be named.</summary>
[Flags]
public enum AuraFlags : int
{
    None = 0,
    Ground = 1,
    Air = 2,
    Naval = 4,
    Support = 8,
    Heavy = 16,
}

/// <summary>Round 62 probe flags enum without a zero member (requires an explicit Default).</summary>
[Flags]
public enum DutyFlags : byte
{
    Scout = 1,
    Assault = 2,
    Guard = 4,
}

/// <summary>Round 62 non-flags enum used to test nullable enum members.</summary>
public enum PatrolMode : int
{
    Idle = 0,
    Move = 1,
    Attack = 2,
}

/// <summary>Probe-only extension: omitted Default uses each type's zero value (and the enum member with value 0).</summary>
[OreoTypeExtension(Owner = ObjectCategory.Techno)]
public sealed partial class ProbeDefaultsExt
{
    [OreoIni("I")] public int I { get; init; }
    [OreoIni("U")] public uint U { get; init; }
    [OreoIni("L")] public long L { get; init; }
    [OreoIni("UL")] public ulong UL { get; init; }
    [OreoIni("F")] public float F { get; init; }
    [OreoIni("D")] public double D { get; init; }
    [OreoIni("B")] public bool B { get; init; }
    [OreoIni("S")] public string S { get; init; } = "sentinel";
    [OreoIni("E")] public Stance E { get; init; }
    [OreoIni("FieldValue", Default = 7)] public int FieldValue { get; init; }
}

/// <summary>Probe-only extension that is never registered, to test the unregistered-type diagnostic.</summary>
[OreoTypeExtension(Owner = ObjectCategory.Techno)]
public sealed partial class ProbeUnregisteredExt
{
    [OreoIni("X", Default = 1)] public int X { get; init; }
}

/// <summary>
/// Round 62 probe-only extension covering the expanded type surface:
/// [Flags] enums (included omitted/member/combination defaults), nullable
/// numeric/bool/enum/flags value types, and bounded int[]/string[] collections.
/// </summary>
[OreoTypeExtension(Owner = ObjectCategory.Techno)]
public sealed partial class ProbeAdvancedExt
{
    [OreoIni("Flags", Default = AuraFlags.Ground)] public AuraFlags Flags { get; init; }
    [OreoIni("FlagsCombo", Default = AuraFlags.Ground | AuraFlags.Air)] public AuraFlags FlagsCombo { get; init; }
    [OreoIni("OptionalFlags")] public AuraFlags? OptionalFlags { get; init; }
    [OreoIni("OptionalFlagsDefault", Default = AuraFlags.Naval | AuraFlags.Support)] public AuraFlags? OptionalFlagsDefault { get; init; }
    [OreoIni("Duty", Default = DutyFlags.Assault | DutyFlags.Guard)] public DutyFlags Duty { get; init; }
    [OreoIni("Optional")] public int? Optional { get; init; }
    [OreoIni("OptionalDefault", Default = 9, Min = 0, Max = 10)] public int? OptionalDefault { get; init; }
    [OreoIni("OptionalU")] public uint? OptionalU { get; init; }
    [OreoIni("OptionalL", Min = -5, Max = 5)] public long? OptionalL { get; init; }
    [OreoIni("OptionalUL")] public ulong? OptionalUL { get; init; }
    [OreoIni("OptionalF", Min = 0.0f, Max = 1.0f)] public float? OptionalF { get; init; }
    [OreoIni("OptionalD")] public double? OptionalD { get; init; }
    [OreoIni("OptionalBool", Default = true)] public bool? OptionalBool { get; init; }
    [OreoIni("OptionalMode")] public PatrolMode? OptionalMode { get; init; }
    [OreoIni("OptionalModeDefault", Default = PatrolMode.Attack)] public PatrolMode? OptionalModeDefault { get; init; }
    [OreoIni("Levels", Default = "1,2,3")] public int[] Levels { get; init; } = new int[0];
    [OreoIni("NegativeLevels", Default = "-1, 0, 2")] public int[] NegativeLevels { get; init; } = new int[0];
    [OreoIni("Tags")] public string[] Tags { get; init; } = new string[0];
    [OreoIni("TagsDefault", Default = "alpha, beta")] public string[] TagsDefault { get; init; } = new string[0];
    [OreoIni("ConstLevels", Default = new[] { 7, 8 })] public int[] ConstLevels { get; init; } = new int[0];
    [OreoIni("ConstTags", Default = new[] { "red", "blue" })] public string[] ConstTags { get; init; } = new string[0];
    [OreoIni("ConstEmpty", Default = new int[0])] public int[] ConstEmpty { get; init; } = new int[0];
}

/// <summary>
/// Round 64 probe-only extension for QA F4: array-literal Defaults at the
/// MaxCollectionItems=64 boundary and string[] literal items that must match
/// the raw-string default grammar (canonical trimmed items; internal spaces,
/// case and UTF-8 preserved). The invalid counterparts (65 literal elements,
/// empty/whitespace-only/untrimmed/comma literal items) are compile-time
/// OREO009 diagnostics covered by the negative generator project, so they
/// cannot exist in this compiled probe.
/// </summary>
[OreoTypeExtension(Owner = ObjectCategory.Techno)]
public sealed partial class ProbeLiteralDefaultsExt
{
    [OreoIni("ConstMaxInts", Default = new[] { 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16, 17, 18, 19, 20, 21, 22, 23, 24, 25, 26, 27, 28, 29, 30, 31, 32, 33, 34, 35, 36, 37, 38, 39, 40, 41, 42, 43, 44, 45, 46, 47, 48, 49, 50, 51, 52, 53, 54, 55, 56, 57, 58, 59, 60, 61, 62, 63, 64 })]
    public int[] ConstMaxInts { get; init; } = new int[0];

    [OreoIni("ConstMaxTags", Default = new[] { "t01", "t02", "t03", "t04", "t05", "t06", "t07", "t08", "t09", "t10", "t11", "t12", "t13", "t14", "t15", "t16", "t17", "t18", "t19", "t20", "t21", "t22", "t23", "t24", "t25", "t26", "t27", "t28", "t29", "t30", "t31", "t32", "t33", "t34", "t35", "t36", "t37", "t38", "t39", "t40", "t41", "t42", "t43", "t44", "t45", "t46", "t47", "t48", "t49", "t50", "t51", "t52", "t53", "t54", "t55", "t56", "t57", "t58", "t59", "t60", "t61", "t62", "t63", "t64" })]
    public string[] ConstMaxTags { get; init; } = new string[0];

    // Same 64 items as ConstMaxTags written as a raw-string default: the
    // generator splits on ',' and trims each item, so both defaults must
    // produce identical arrays at runtime.
    [OreoIni("RawMaxTags", Default = "t01, t02, t03, t04, t05, t06, t07, t08, t09, t10, t11, t12, t13, t14, t15, t16, t17, t18, t19, t20, t21, t22, t23, t24, t25, t26, t27, t28, t29, t30, t31, t32, t33, t34, t35, t36, t37, t38, t39, t40, t41, t42, t43, t44, t45, t46, t47, t48, t49, t50, t51, t52, t53, t54, t55, t56, t57, t58, t59, t60, t61, t62, t63, t64")]
    public string[] RawMaxTags { get; init; } = new string[0];

    [OreoIni("ConstMixedTags", Default = new[] { "red blue", "Δ", "MiXeD" })]
    public string[] ConstMixedTags { get; init; } = new string[0];

    // Raw-string default whose items carry surrounding whitespace: split(',')
    // + Trim() yields exactly the same canonical items as ConstMixedTags.
    [OreoIni("RawMixedTags", Default = " red blue , Δ , MiXeD ")]
    public string[] RawMixedTags { get; init; } = new string[0];

    [OreoIni("ConstSingleTag", Default = new[] { "solo" })] public string[] ConstSingleTag { get; init; } = new string[0];
    [OreoIni("ConstEmptyTags", Default = new string[0])] public string[] ConstEmptyTags { get; init; } = new string[0];
}

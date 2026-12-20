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

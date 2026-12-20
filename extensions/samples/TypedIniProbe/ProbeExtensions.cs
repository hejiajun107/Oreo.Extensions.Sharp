using Oreo.Extensions;

namespace TypedIniProbe;

public enum Stance : byte
{
    None = 0,
    Hold = 1,
    Assault = 2,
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

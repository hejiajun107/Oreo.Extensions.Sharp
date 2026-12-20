using System;
using Oreo.Extensions;

namespace TypedIniClientProbe;

/// <summary>Round 62 real-client probe [Flags] enum matched against retail MTNK VeteranAbilities.</summary>
[Flags]
public enum VeteranAbilities : int
{
    None = 0,
    Stronger = 1,
    Firepower = 2,
    Sight = 4,
    Faster = 8,
}

/// <summary>Round 62 probe enum matched against retail MTNK MovementZone=Normal.</summary>
public enum MovementZoneKind : int
{
    None = 0,
    Normal = 1,
    Destroyer = 2,
    Water = 3,
    Amphibious = 4,
}

/// <summary>Round 62 nullable enum probe matched against retail MTNK Category=AFV.</summary>
public enum VehicleCategory : int
{
    None = 0,
    AFV = 1,
    Transport = 2,
}

/// <summary>
/// Round 62 real-client per-value typed INI probe. The same extension class is
/// host-less and engine-independent: it only declares INI keys; the real Oreo
/// client's Host IniValue callback supplies the final merged [MTNK] rules
/// section of retail rulesmd. Keys starting with Aura are custom/absent in
/// retail data and exercise compile-time defaults (missing -> default / null /
/// empty array); the other keys are authoritative retail MTNK entries and
/// exercise authored overrides of every new shape: int, bool, bool?, enum,
/// enum?, string, [Flags] comma list, int[] and string[] comma lists, and
/// nullable int.
/// </summary>
[OreoTypeExtension(Owner = ObjectCategory.Techno)]
public sealed partial class RealClientTypeExt
{
    // Missing in retail rules: default int.
    [OreoIni("AuraRange", Default = 5, Min = 0, Max = 100)]
    public int AuraRange { get; init; }

    // Authored retail MTNK overrides.
    [OreoIni("Strength", Default = 100, Min = 1, Max = 10000)]
    public int Strength { get; init; }

    [OreoIni("Sight", Default = 1, Min = 0, Max = 100)]
    public int Sight { get; init; }

    [OreoIni("Crusher", Default = false)]
    public bool Crusher { get; init; }

    [OreoIni("Accelerates", Default = true)]
    public bool Accelerates { get; init; }

    [OreoIni("ImmuneToVeins")]
    public bool? ImmuneToVeins { get; init; }

    [OreoIni("MovementZone", Default = MovementZoneKind.Normal)]
    public MovementZoneKind MovementZone { get; init; }

    [OreoIni("Category")]
    public VehicleCategory? VehicleCategory { get; init; }

    [OreoIni("Name", Default = "unnamed")]
    public string Name { get; init; } = "unnamed";

    [OreoIni("VeteranAbilities")]
    public VeteranAbilities VeteranAbilities { get; init; }

    [OreoIni("Owner", Default = "none")]
    public string[] Owners { get; init; } = new string[0];

    [OreoIni("AuraTags", Default = "alpha,beta")]
    public string[] AuraTags { get; init; } = new string[0];

    [OreoIni("Cost", Default = "0")]
    public int[] Costs { get; init; } = new int[0];

    [OreoIni("AuraLevels")]
    public int[] AuraLevels { get; init; } = new int[0];

    [OreoIni("AuraShield")]
    public int? AuraShield { get; init; }

    [OreoIni("TechLevel", Default = 9, Min = -1, Max = 10)]
    public int? TechLevel { get; init; }
}

/// <summary>
/// Round 62 fail-closed real-client probe: retail MTNK authors Armor=heavy,
/// which is not a decimal Int32, so reading this extension must throw a
/// deterministic OreoTypeExtensionException every time (and never cache a
/// fallback default). The component logs the structured error.
/// </summary>
[OreoTypeExtension(Owner = ObjectCategory.Techno)]
public sealed partial class InvalidValueProbeExt
{
    [OreoIni("Armor", Default = 0)]
    public int Armor { get; init; }
}

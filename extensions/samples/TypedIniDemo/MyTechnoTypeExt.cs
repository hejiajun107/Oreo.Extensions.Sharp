using Oreo.Extensions;

namespace TypedIniDemo;

/// <summary>Sample enum for a strongly typed INI value (single member names only).</summary>
public enum AuraMode : int
{
    Passive = 0,
    Aggressive = 1,
    Support = 2,
}

/// <summary>
/// Round 57 sample: Ares/Phobos TechnoTypeExt-style strongly typed, read-only
/// type configuration. Every [OreoIni] property is parsed once per type-name
/// hash from the final merged rules section of the object's type through the
/// Host IniValue callback; all objects/scripts of one type share the cached
/// immutable instance. No reflection, no per-Hook INI parsing, no per-field
/// engine change.
/// </summary>
[OreoTypeExtension(Owner = ObjectCategory.Techno)]
public sealed partial class MyTechnoTypeExt
{
    [OreoIni("AuraRange", Default = 5, Min = 0, Max = 100)]
    public int AuraRange { get; init; }

    [OreoIni("Enabled", Default = true)]
    public bool Enabled { get; init; }

    [OreoIni("Tag", Default = "none")]
    public string Tag { get; init; } = "none";

    [OreoIni("AuraMode", Default = AuraMode.Passive)]
    public AuraMode Mode { get; init; }

    [OreoIni("AuraWeight", Default = 0.5d, Min = 0.0d, Max = 10.0d)]
    public double Weight { get; init; }

    [OreoIni("AuraScale", Default = 1.5f, Min = 0.0f, Max = 4.0f)]
    public float Scale { get; init; }

    [OreoIni("AuraMask", Default = 0u)]
    public uint Mask { get; init; }

    [OreoIni("AuraCooldown", Default = 0L, Min = 0L, Max = 1000000L)]
    public long Cooldown { get; init; }

    [OreoIni("AuraSeed", Default = 1UL, Min = 0UL, Max = ulong.MaxValue)]
    public ulong Seed { get; init; }
}

using System.Runtime.CompilerServices;

// Round 52 Raw isolation: the low-level Try* host methods on ExtensionContext
// are internal and only visible to the SDK itself, generated runtime support,
// and the explicit raw-ABI probe/test sample assemblies below. Ordinary mods
// use the strongly typed facade (Techno/House/MapCell/ObjectType/...), which
// lives in this assembly and does not require InternalsVisibleTo.
[assembly: InternalsVisibleTo("ActionProbeDemo")]
[assembly: InternalsVisibleTo("BenchDemo")]
[assembly: InternalsVisibleTo("ChainAlphaDemo")]
[assembly: InternalsVisibleTo("ChainBetaDemo")]
[assembly: InternalsVisibleTo("DamageDemo")]
[assembly: InternalsVisibleTo("Oreo.CoreClrHost")]
[assembly: InternalsVisibleTo("ScriptsDemo")]
[assembly: InternalsVisibleTo("TechnoOnlyDemo")]
[assembly: InternalsVisibleTo("TypeOnlyDemo")]

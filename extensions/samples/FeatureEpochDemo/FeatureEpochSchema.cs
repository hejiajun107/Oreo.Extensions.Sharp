using Oreo.Extensions;

namespace FeatureEpochDemo;

/// <summary>
/// Round 86 C1 (epoch slice) sample schema: a generic partial class whose
/// typed <see cref="FeatureIniSchema"/>/<see cref="FeatureKey{T}"/> members
/// are emitted by <c>OreoFeatureConfigGenerator</c> from the attributes below.
/// The section is an ordinary final-merged <c>[Oreo.Extensions.&lt;...&gt;]</c>
/// section; nothing here is feature-specific SDK surface.
/// </summary>
[OreoFeatureIni("Oreo.Extensions.Example.FeatureEpoch")]
[OreoFeatureIniKey("Enabled", typeof(bool), Default = false)]
[OreoFeatureIniKey("Count", typeof(int), Default = 3, Min = 0, Max = 100)]
[OreoFeatureIniKey("Title", typeof(string), Default = "default-title")]
[OreoFeatureIniKey("Optional", typeof(string))]
[OreoFeatureIniKey("EmptyText", typeof(string), Default = "fallback", EmptyPolicy = FeatureEmptyPolicy.AcceptEmpty)]
[OreoFeatureIniKey("Tags", typeof(string[]), StringDefault = new[] { "alpha", "beta" })]
[OreoFeatureIniKey("Mode", typeof(string), EnumValues = new[] { "Fast", "Slow" }, Default = "Fast")]
public static partial class FeatureEpochSchema
{
}

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Oreo.Extensions;

namespace FeatureEpochDemo;

/// <summary>
/// Round 86 C1 (epoch slice) generic consumer: caches typed feature
/// configuration parsed from <c>[Oreo.Extensions.Example.FeatureEpoch]</c> and
/// revalidates it whenever <see cref="OreoFeatureConfigEpoch"/> advances.
/// <para>
/// The cache is the public generic <see cref="OreoFeatureConfigCache{T}"/>;
/// it re-reads through <see cref="TypedFeatureSection.Read{T}"/> only when the
/// component-visible generation changed (fresh scenario/map/rules epoch,
/// snapshot restore/adoption, runtime reinitialization or explicit
/// invalidation). A frame whose generation is unchanged performs no feature
/// read at all. Each observed frame logs one stable <c>[FEATURE-EPOCH]</c>
/// marker with the epoch snapshot and the full typed state
/// (<c>Status/HasValue/UsedDefault/Value/RawValue</c>) of every key, so
/// Missing, explicit Empty and Valid remain distinguishable after
/// revalidation. The component uses only public SDK types and no host-specific
/// or feature-specific API.
/// </para>
/// </summary>
[OreoExtension(Id = "demo.feature.epoch", Version = "1.0.0", Schema = 1)]
[OreoHookBinding(OreoAbi.HookFrameEnd)]
public partial class FeatureEpochComponent : OreoExtensionBase
{
    private readonly OreoFeatureConfigCache<FeatureEpochConfig> _cache = new(Load);
    private ExtensionContext? _context;
    private TypedFeatureSection? _section;
    private long _observedCacheGeneration = -1;
    private long _revalidations;
    private long _observedFrames;

    /// <summary>Number of times the loader ran (one per accepted generation plus any explicit cache invalidation).</summary>
    public long Revalidations => _revalidations;

    public override void OnRegister(ExtensionContext context)
    {
        _context = context;
        _section = FeatureEpochSchema.Bind(context);
    }

    public override void OnFrame(long frame)
    {
        ExtensionContext? context = _context;
        TypedFeatureSection? section = _section;
        if (context == null || section == null) return;

        // Capture the component-visible generation before asking the cache.
        // Cache.Get captures its own snapshot before loading and tags the
        // value with that snapshot; a transition that lands while loading
        // leaves the entry stale for the next callback.
        OreoFeatureConfigSnapshot before = OreoFeatureConfigEpoch.Current;
        FeatureEpochConfig config = _cache.Get(section);
        OreoFeatureConfigSnapshot after = OreoFeatureConfigEpoch.Current;
        long cacheGeneration = _cache.Snapshot.Generation;
        if (cacheGeneration != _observedCacheGeneration)
        {
            _revalidations++;
            _observedCacheGeneration = cacheGeneration;
        }
        _observedFrames++;

        var sb = new StringBuilder(320);
        sb.Append("[FEATURE-EPOCH] frame=").Append(frame.ToString(CultureInfo.InvariantCulture));
        sb.Append(" gen=").Append(before.Generation.ToString(CultureInfo.InvariantCulture));
        sb.Append(" kind=").Append(before.ChangeKind.ToString());
        sb.Append(" scenario=").Append(before.ScenarioEpoch.ToString(CultureInfo.InvariantCulture));
        sb.Append(" restore=").Append(before.IsRestore ? "true" : "false");
        sb.Append(" genAfter=").Append(after.Generation.ToString(CultureInfo.InvariantCulture));
        sb.Append(" cachedGen=").Append(cacheGeneration.ToString(CultureInfo.InvariantCulture));
        sb.Append(" current=").Append(_cache.IsCurrent ? "true" : "false");
        sb.Append(" reloads=").Append(_revalidations.ToString(CultureInfo.InvariantCulture));
        sb.Append(" frames=").Append(_observedFrames.ToString(CultureInfo.InvariantCulture));
        sb.Append(" enabled=").Append(Describe(config.Enabled));
        sb.Append(" count=").Append(Describe(config.Count));
        sb.Append(" title=").Append(Describe(config.Title));
        sb.Append(" optional=").Append(Describe(config.Optional));
        sb.Append(" emptyText=").Append(Describe(config.EmptyText));
        sb.Append(" tags=").Append(Describe(config.Tags));
        sb.Append(" mode=").Append(Describe(config.Mode));
        context.Log(sb.ToString());
    }

    /// <summary>Loader for one feature-configuration generation; runs only on a cache miss/stale generation.</summary>
    private static FeatureEpochConfig Load(TypedFeatureSection section)
    {
        var config = new FeatureEpochConfig
        {
            Snapshot = OreoFeatureConfigEpoch.Current,
            Enabled = section.Read(FeatureEpochSchema.Enabled),
            Count = section.Read(FeatureEpochSchema.Count),
            Title = section.Read(FeatureEpochSchema.Title),
            Optional = section.Read(FeatureEpochSchema.Optional),
            EmptyText = section.Read(FeatureEpochSchema.EmptyText),
            Tags = section.Read(FeatureEpochSchema.Tags),
            Mode = section.Read(FeatureEpochSchema.Mode),
        };
        return config;
    }

    private static string Describe<T>(OreoFeatureValue<T> value)
    {
        string text = value.Value switch
        {
            null => "null",
            string stringValue => stringValue,
            string[] array => "[" + string.Join(",", array) + "]",
            IFormattable formattable => formattable.ToString(null, CultureInfo.InvariantCulture),
            _ => value.Value.ToString() ?? "null",
        };
        return $"{value.Status}/{value.HasValue}/{value.UsedDefault}/{text}/{value.RawValue}";
    }

    private sealed class FeatureEpochConfig
    {
        public OreoFeatureConfigSnapshot Snapshot { get; init; }
        public OreoFeatureValue<bool> Enabled { get; init; }
        public OreoFeatureValue<int> Count { get; init; }
        public OreoFeatureValue<string> Title { get; init; }
        public OreoFeatureValue<string> Optional { get; init; }
        public OreoFeatureValue<string> EmptyText { get; init; }
        public OreoFeatureValue<string[]> Tags { get; init; }
        public OreoFeatureValue<string> Mode { get; init; }
    }
}

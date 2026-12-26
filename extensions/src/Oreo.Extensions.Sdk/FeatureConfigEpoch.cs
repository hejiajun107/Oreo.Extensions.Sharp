// Round 86 C1 (epoch slice): generic component-visible feature-configuration
// revalidation. The engine already announces a process-wide scenario epoch
// through the optional `oreo_ext_on_scenario_epoch` export; the generated pack
// runtime forwards every lifecycle transition here for every pack (not only
// packs with typed-INI type extensions). This is pure managed bookkeeping over
// the existing public `TryReadFeatureIni` / `FeatureIniSchema` channel: no Host
// API/ABI field, no Raw binding, no persistent state, no engine/INI change and
// no feature-specific type. Missing / Empty / Valid reads are unchanged; this
// layer only tells a component when cached parsed values may be stale.

using System;
using System.ComponentModel;

namespace Oreo.Extensions;

/// <summary>
/// Round 86 C1 (epoch slice): what advanced
/// <see cref="OreoFeatureConfigEpoch.Current"/>.
/// </summary>
public enum OreoFeatureConfigChangeKind
{
    /// <summary>No lifecycle transition has been observed yet (generation 0).</summary>
    None = 0,
    /// <summary>The generated pack runtime completed its first initialization; typed feature reads may be bound now.</summary>
    Initialized,
    /// <summary>The generated pack runtime was initialized again without an intervening shutdown; the component context was rebound to the current host.</summary>
    Reinitialized,
    /// <summary>
    /// The engine announced a fresh scenario/map/rules epoch (the restore flag
    /// was clear). The engine announces this at the shell-to-scenario loading
    /// boundary, before the incoming world and its rules are installed; re-read
    /// lazily from a hook of the new scenario, not from a notification callback.
    /// </summary>
    ScenarioChanged,
    /// <summary>
    /// The engine announced a snapshot restore/adoption epoch (the restore flag
    /// was set). The generation still advances so cached feature values are
    /// revalidated against the rules currently loaded by the host; a pack that
    /// knows its values cannot change across a same-match restore may choose to
    /// keep its cache when <see cref="OreoFeatureConfigSnapshot.IsRestore"/> is
    /// set and only the generation changed.
    /// </summary>
    ScenarioRestored,
    /// <summary>A pack explicitly called <see cref="OreoFeatureConfigEpoch.Invalidate"/> (for example after its own rules hot-reload signal).</summary>
    Invalidated,
    /// <summary>The generated pack runtime shut down; cached values must not be reused by a later runtime generation.</summary>
    Shutdown,
}

/// <summary>
/// Round 86 C1 (epoch slice): immutable snapshot of the feature-configuration
/// epoch. Every lifecycle transition and every <see cref="OreoFeatureConfigEpoch.Invalidate"/>
/// call advances <see cref="Generation"/> by one, so two snapshots with
/// different generations never compare equal. A component caches the snapshot
/// (or its <see cref="Generation"/>) next to its parsed configuration and
/// re-reads through <see cref="TypedFeatureSection"/> when
/// <see cref="IsCurrent"/> becomes false.
/// </summary>
public readonly struct OreoFeatureConfigSnapshot : IEquatable<OreoFeatureConfigSnapshot>
{
    internal OreoFeatureConfigSnapshot(long generation, ulong scenarioEpoch, OreoFeatureConfigChangeKind changeKind)
    {
        Generation = generation;
        ScenarioEpoch = scenarioEpoch;
        ChangeKind = changeKind;
    }

    /// <summary>
    /// Monotonically increasing feature-configuration generation. Starts at 0
    /// (before any runtime lifecycle event) and advances on every
    /// <see cref="OreoFeatureConfigChangeKind"/> transition and on
    /// <see cref="OreoFeatureConfigEpoch.Invalidate"/>. Managed-side
    /// bookkeeping only; never part of simulation state, hashes, saves or
    /// network data.
    /// </summary>
    public long Generation { get; }

    /// <summary>
    /// The most recent engine scenario epoch announced to any runtime in this
    /// process (without the engine's restore flag) while at least one runtime
    /// is active; 0 before the first announcement of the active runtime
    /// generation and after the last active runtime shuts down. Retained
    /// across reinitialization of an active runtime and unchanged by
    /// <see cref="OreoFeatureConfigEpoch.Invalidate"/>.
    /// </summary>
    public ulong ScenarioEpoch { get; }

    /// <summary>The transition that produced this snapshot.</summary>
    public OreoFeatureConfigChangeKind ChangeKind { get; }

    /// <summary>Whether this snapshot was produced by a snapshot restore/adoption notification (<see cref="OreoFeatureConfigChangeKind.ScenarioRestored"/>).</summary>
    public bool IsRestore => ChangeKind == OreoFeatureConfigChangeKind.ScenarioRestored;

    /// <summary>
    /// Whether no newer feature-configuration generation has been published
    /// since this snapshot was taken (<see cref="Generation"/> equals
    /// <see cref="OreoFeatureConfigEpoch.Generation"/>). A default snapshot
    /// (generation 0) is current only before the first lifecycle event.
    /// </summary>
    public bool IsCurrent => OreoFeatureConfigEpoch.Generation == Generation;

    public bool Equals(OreoFeatureConfigSnapshot other) =>
        Generation == other.Generation
        && ScenarioEpoch == other.ScenarioEpoch
        && ChangeKind == other.ChangeKind;

    public override bool Equals(object? obj) => obj is OreoFeatureConfigSnapshot other && Equals(other);

    public override int GetHashCode() => HashCode.Combine(Generation, ScenarioEpoch, ChangeKind);

    public static bool operator ==(OreoFeatureConfigSnapshot left, OreoFeatureConfigSnapshot right) => left.Equals(right);

    public static bool operator !=(OreoFeatureConfigSnapshot left, OreoFeatureConfigSnapshot right) => !left.Equals(right);

    public override string ToString() => $"FeatureConfig(Generation={Generation}, ChangeKind={ChangeKind}, ScenarioEpoch={ScenarioEpoch})";
}

/// <summary>
/// Round 86 C1 (epoch slice): component-visible feature-configuration epoch.
/// <para>
/// The generated pack runtime updates this holder for every pack, independent
/// of whether the pack declares typed-INI type extensions:
/// <list type="bullet">
/// <item><description>first successful generated initialize -&gt; <see cref="OreoFeatureConfigChangeKind.Initialized"/>;</description></item>
/// <item><description>generated initialize called again without shutdown -&gt; <see cref="OreoFeatureConfigChangeKind.Reinitialized"/>;</description></item>
/// <item><description>engine fresh scenario/map/rules epoch -&gt; <see cref="OreoFeatureConfigChangeKind.ScenarioChanged"/>;</description></item>
/// <item><description>engine snapshot restore/adoption epoch -&gt; <see cref="OreoFeatureConfigChangeKind.ScenarioRestored"/>;</description></item>
/// <item><description>generated shutdown -&gt; <see cref="OreoFeatureConfigChangeKind.Shutdown"/>.</description></item>
/// </list>
/// A pack may also call <see cref="Invalidate"/> explicitly.
/// </para>
/// <para>
/// The holder is a static process-wide counter, like the SDK's other runtime
/// registries. When several pack runtimes are loaded in one process, any
/// runtime's lifecycle transition advances the shared generation; that
/// conservatively invalidates every pack's cache (a re-read is always safe),
/// and the latest transition is reported by <see cref="ChangeKind"/>. Snapshot
/// coherence is guaranteed: <see cref="Current"/> reads generation, scenario
/// epoch and change kind atomically under one lock. No user callback is
/// invoked from the generated epoch export, so revalidation is pull-based:
/// compare <see cref="OreoFeatureConfigSnapshot.IsCurrent"/> (or the
/// generation) in your next hook and re-read through
/// <see cref="TypedFeatureSection"/>; <see cref="OreoFeatureConfigCache{T}"/>
/// implements that pattern. <see cref="ScenarioEpoch"/> follows the active
/// runtime generation: it is 0 after the first runtime initializes and after
/// the last runtime shuts down, and is retained across a repeated initialize
/// of an already-active runtime.
/// </para>
/// <para>
/// The engine announces a fresh scenario epoch before the incoming world and
/// its rules are installed, so never read configuration inside a hypothetical
/// notification: read lazily from a hook of the new scenario. This holder
/// makes no claim of live rules hot reload; only the transitions above
/// advance the generation. Raw reads remain live against the currently loaded
/// rules, and Missing / Empty / Valid semantics, explicit-empty persistence
/// and binary saves are untouched.
/// </para>
/// </summary>
public static class OreoFeatureConfigEpoch
{
    private static readonly object Gate = new();
    private static long _generation;
    private static ulong _scenarioEpoch;
    private static int _activeRuntimes;
    private static OreoFeatureConfigChangeKind _changeKind = OreoFeatureConfigChangeKind.None;

    /// <summary>
    /// The current feature-configuration snapshot. Generation, scenario epoch
    /// and change kind are read atomically. Thread-safe and allocation-free.
    /// </summary>
    public static OreoFeatureConfigSnapshot Current
    {
        get
        {
            lock (Gate)
                return new OreoFeatureConfigSnapshot(_generation, _scenarioEpoch, _changeKind);
        }
    }

    /// <summary>The current generation; equal to <see cref="Current"/>'s <see cref="OreoFeatureConfigSnapshot.Generation"/>.</summary>
    public static long Generation
    {
        get
        {
            lock (Gate)
                return _generation;
        }
    }

    /// <summary>The engine scenario epoch of the active runtime generation, or 0 before its first announcement / after the last active runtime shut down.</summary>
    public static ulong ScenarioEpoch
    {
        get
        {
            lock (Gate)
                return _scenarioEpoch;
        }
    }

    /// <summary>The transition that produced the current generation.</summary>
    public static OreoFeatureConfigChangeKind ChangeKind
    {
        get
        {
            lock (Gate)
                return _changeKind;
        }
    }

    /// <summary>
    /// Explicit pack-side invalidation: advances <see cref="Generation"/> and
    /// sets <see cref="ChangeKind"/> to <see cref="OreoFeatureConfigChangeKind.Invalidated"/>
    /// without changing <see cref="ScenarioEpoch"/>. Use when the pack knows
    /// its raw values may have changed without a new engine scenario epoch
    /// (for example its own hot-reload mechanism); the next read still goes
    /// through the normal live <see cref="TypedFeatureSection"/> channel. Safe
    /// to call at any time and from any thread; never throws.
    /// </summary>
    /// <returns>The new generation.</returns>
    public static long Invalidate()
    {
        lock (Gate)
        {
            _changeKind = OreoFeatureConfigChangeKind.Invalidated;
            return ++_generation;
        }
    }

    /// <summary>
    /// Generated-runtime hook: first successful initialize. Do not call from
    /// pack code; it is public only so generated code in the pack assembly can
    /// reach the SDK holder through the normal public surface.
    /// </summary>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static void OnRuntimeInitialized()
    {
        lock (Gate)
        {
            if (_activeRuntimes == 0) _scenarioEpoch = 0;
            if (_activeRuntimes < int.MaxValue) _activeRuntimes++;
            _changeKind = OreoFeatureConfigChangeKind.Initialized;
            ++_generation;
        }
    }

    /// <summary>
    /// Generated-runtime hook: initialize called again without shutdown. Do
    /// not call from pack code.
    /// </summary>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static void OnRuntimeReinitialized()
    {
        lock (Gate)
        {
            _changeKind = OreoFeatureConfigChangeKind.Reinitialized;
            ++_generation;
        }
    }

    /// <summary>
    /// Generated-runtime hook: the engine announced scenario epoch
    /// <paramref name="scenarioEpoch"/> (already stripped of the engine's
    /// restore flag). <paramref name="restore"/> is true for snapshot
    /// restore/adoption and false for a fresh scenario/map/rules epoch. A zero
    /// epoch is ignored. Every non-zero notification advances
    /// <see cref="Generation"/>; the generated runtime already suppresses an
    /// exact repeat of the same raw epoch. Do not call from pack code.
    /// </summary>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static void OnScenarioEpoch(ulong scenarioEpoch, bool restore)
    {
        if (scenarioEpoch == 0) return;
        lock (Gate)
        {
            _scenarioEpoch = scenarioEpoch;
            _changeKind = restore ? OreoFeatureConfigChangeKind.ScenarioRestored : OreoFeatureConfigChangeKind.ScenarioChanged;
            ++_generation;
        }
    }

    /// <summary>
    /// Generated-runtime hook: shutdown started or completed. The generation
    /// advances so values cached by the previous runtime are never trusted by
    /// a later runtime generation. Do not call from pack code.
    /// </summary>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static void OnRuntimeShutdown()
    {
        lock (Gate)
        {
            if (_activeRuntimes > 0) _activeRuntimes--;
            if (_activeRuntimes == 0) _scenarioEpoch = 0;
            _changeKind = OreoFeatureConfigChangeKind.Shutdown;
            ++_generation;
        }
    }
}

/// <summary>
/// Round 86 C1 (epoch slice): optional generic cache for parsed feature
/// configuration. Create one per component/feature with a loader that reads
/// the required keys from the bound <see cref="TypedFeatureSection"/>;
/// <see cref="Get"/> calls the loader only when no value is cached or
/// <see cref="OreoFeatureConfigEpoch.Generation"/> changed since the cached
/// value was produced. This is the revalidation-side companion of the raw and
/// typed readers: it adds no parsing rules, no Host call and no storage.
/// <code>
/// var cache = new OreoFeatureConfigCache&lt;MyConfig&gt;(section =&gt;
/// {
///     OreoFeatureValue&lt;bool&gt; enabled = section.Read(MySchema.Enabled);
///     OreoFeatureValue&lt;int&gt; count = section.Read(MySchema.Count);
///     return new MyConfig(enabled, count);
/// });
/// // in a hook, after OnRegister captured section = MySchema.Bind(context):
/// MyConfig config = cache.Get(section);
/// </code>
/// <para>
/// Thread-safe: one loader call runs at a time and concurrent callers share
/// its result. If the loader throws, nothing is cached and the next
/// <see cref="Get"/> retries. The epoch is captured before the loader runs, so
/// a transition that happens while loading leaves the entry already stale for
/// the next call. The loader must not call <see cref="Get"/> on the same cache
/// instance (that would recurse); it may call <see cref="TypedFeatureSection.Read{T}"/>
/// freely. A <c>null</c> loaded value is cached like any other value.
/// </para>
/// </summary>
/// <typeparam name="T">The parsed, immutable configuration type produced by the loader.</typeparam>
public sealed class OreoFeatureConfigCache<T>
{
    private readonly object _gate = new();
    private readonly Func<TypedFeatureSection, T> _loader;
    private bool _hasValue;
    private OreoFeatureConfigSnapshot _snapshot;
    private T? _value;

    /// <summary>Creates an empty cache with the loader that builds a value for one generation.</summary>
    /// <param name="loader">Reads and validates the keys for one configuration generation; invoked once per generation that is requested.</param>
    /// <exception cref="ArgumentNullException"><paramref name="loader"/> is null.</exception>
    public OreoFeatureConfigCache(Func<TypedFeatureSection, T> loader)
    {
        ArgumentNullException.ThrowIfNull(loader);
        _loader = loader;
    }

    /// <summary>
    /// Returns the cached value when it was produced for the current
    /// feature-configuration generation; otherwise invokes the loader once
    /// against <paramref name="section"/> and caches the result. A loader
    /// failure propagates unchanged and is not cached.
    /// </summary>
    /// <exception cref="ArgumentNullException"><paramref name="section"/> is null.</exception>
    public T Get(TypedFeatureSection section)
    {
        ArgumentNullException.ThrowIfNull(section);
        lock (_gate)
        {
            OreoFeatureConfigSnapshot snapshot = OreoFeatureConfigEpoch.Current;
            if (_hasValue && _snapshot.Generation == snapshot.Generation)
                return _value!;
            T loaded = _loader(section);
            _value = loaded;
            _snapshot = snapshot;
            _hasValue = true;
            return loaded;
        }
    }

    /// <summary>Drops the cached value so the next <see cref="Get"/> invokes the loader regardless of the epoch.</summary>
    public void Invalidate()
    {
        lock (_gate)
        {
            _hasValue = false;
            _value = default;
            _snapshot = default;
        }
    }

    /// <summary>Whether a value is cached and was produced for the current feature-configuration generation.</summary>
    public bool IsCurrent
    {
        get
        {
            lock (_gate)
                return _hasValue && _snapshot.IsCurrent;
        }
    }

    /// <summary>
    /// The snapshot captured when the cached value was produced, or
    /// <c>default</c> when nothing is cached.
    /// </summary>
    public OreoFeatureConfigSnapshot Snapshot
    {
        get
        {
            lock (_gate)
                return _snapshot;
        }
    }
}

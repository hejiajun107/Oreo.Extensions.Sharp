using System;

namespace Oreo.Extensions;

public sealed unsafe partial class ExtensionContext
{
    /// <summary>
    /// Authoritative scenario construction seed (read-only). Throws outside a
    /// hook world or when the host does not provide the additive Round 47
    /// ScenarioSeed callback.
    /// </summary>
    public ulong ScenarioSeed
    {
        get
        {
            if (!TryGetScenarioSeed(out var seed))
                throw new InvalidOperationException("The scenario seed is unavailable: no hook world context or the host does not provide ScenarioSeed.");
            return seed;
        }
    }

    /// <summary>
    /// Creates a fresh domain-separated deterministic stream for a component,
    /// script or instance. Pass a stable stream id and (for per-object streams)
    /// the stable object handle; persist <see cref="OreoRandom.State"/> via
    /// <c>[SaveField]</c>/<c>OreoScript.WriteState</c>. A component should only
    /// call this on first use (default State == 0) and resume the persisted
    /// state afterwards.
    /// </summary>
    public OreoRandom CreateRandom(string streamId, ulong stableHandle = 0)
    {
        ArgumentException.ThrowIfNullOrEmpty(streamId);
        return OreoRandom.FromSeed(ScenarioSeed, streamId, stableHandle);
    }
}

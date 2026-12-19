using System;
using System.Text;

namespace Oreo.Extensions;

/// <summary>
/// Round 47 deterministic script RNG: SplitMix64 (integer only, identical on
/// NativeAOT and CoreCLR). A value stores its complete state in
/// <see cref="State"/>; mark a component field <c>[SaveField]</c> or write the
/// state in an <see cref="OreoScript"/>'s WriteState/ReadState to carry the
/// stream through save/load and the engine state hash. Streams are derived
/// from the authoritative scenario seed plus a domain-separated stream id and
/// optional stable handle, and never consume or alter the engine's native
/// scenario_rng draws.
/// </summary>
public struct OreoRandom : IEquatable<OreoRandom>
{
    private const ulong Gamma = 0x9E37_79B9_7F4A_7C15UL;
    private const ulong FallbackSeed = 0x6A09_E667_F3BC_C909UL;

    /// <summary>The complete SplitMix64 state. Zero means "not initialized yet".</summary>
    public ulong State { get; set; }

    public OreoRandom(ulong state)
    {
        State = state;
    }

    /// <summary>Creates a stream from the authoritative scenario seed.</summary>
    public static OreoRandom FromSeed(ulong scenarioSeed, string streamId, ulong stableHandle = 0) =>
        new OreoRandom(DeriveSeed(scenarioSeed, streamId, stableHandle));

    /// <summary>
    /// Domain-separated seed derivation: scenarioSeed mixed with FNV-1a(UTF-8
    /// streamId) and the stable handle through the SplitMix64 finalizer. The
    /// result is never zero so a freshly derived stream is distinguishable
    /// from the default/uninitialized state.
    /// </summary>
    public static ulong DeriveSeed(ulong scenarioSeed, string streamId, ulong stableHandle = 0)
    {
        ArgumentNullException.ThrowIfNull(streamId);
        unchecked
        {
            var hash = 14695981039346656037UL;
            foreach (var value in Encoding.UTF8.GetBytes(streamId))
            {
                hash ^= value;
                hash *= 1099511628211UL;
            }
            var handleMix = Mix(stableHandle + Gamma);
            var seed = Mix(scenarioSeed ^ hash ^ handleMix ^ 0xD1B5_4A32_D192_ED03UL);
            return seed == 0 ? FallbackSeed : seed;
        }
    }

    private static ulong Mix(ulong z)
    {
        unchecked
        {
            z = (z ^ (z >> 30)) * 0xBF58_476D_1CE4_E5B9UL;
            z = (z ^ (z >> 27)) * 0x94D0_49BB_1331_11EBUL;
            return z ^ (z >> 31);
        }
    }

    /// <summary>Advances the stream and returns the next 64-bit word.</summary>
    public ulong NextUInt64()
    {
        unchecked
        {
            State += Gamma;
        }
        return Mix(State);
    }

    public uint NextUInt32() => (uint)(NextUInt64() >> 32);

    /// <summary>Uniform integer in the inclusive range [lo, hi].</summary>
    public int NextInt(int lo, int hi)
    {
        if (lo > hi)
            throw new ArgumentOutOfRangeException(nameof(hi), "hi must be >= lo.");
        ulong span = (ulong)((long)hi - (long)lo) + 1UL;
        return (int)((long)lo + (long)(NextUInt64() % span));
    }

    public bool NextBool() => (NextUInt64() >> 63) != 0;

    /// <summary>Uniform double in [0, 1) using the top 53 bits.</summary>
    public double NextDouble() => (NextUInt64() >> 11) * (1.0 / 9007199254740992.0);

    public bool Equals(OreoRandom other) => State == other.State;
    public override bool Equals(object? obj) => obj is OreoRandom other && Equals(other);
    public override int GetHashCode() => State.GetHashCode();
    public static bool operator ==(OreoRandom left, OreoRandom right) => left.Equals(right);
    public static bool operator !=(OreoRandom left, OreoRandom right) => !left.Equals(right);
    public override string ToString() => $"OreoRandom(0x{State:X16})";
}

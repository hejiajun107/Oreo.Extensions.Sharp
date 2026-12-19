using System;
using Oreo.Extensions;

namespace Round47Demo;

/// <summary>
/// Round 47 deterministic RNG probe. OnFrame (HookFrameEnd) lazily creates a
/// SplitMix64 stream from the authoritative scenario seed plus a fixed stream
/// id/handle, verifies domain separation against a different stream id and a
/// different stable handle, draws two 64-bit words per frame, and pays an
/// observable 1..7 credits (American house index 1) derived from the first
/// word. If domain separation fails it pays 1001..1007 instead so tests fail
/// loudly. <see cref="OreoRandom"/> is a [SaveField], so its full State is in
/// the component's OEX1 state, the engine state hash, and GameSnapshot saves.
/// </summary>
[OreoExtension(Id = "demo.round47.random", Version = "1.0.0", Schema = 1)]
[OreoHookBinding(OreoAbi.HookFrameEnd)]
[OreoGlobal(OreoAbi.HookFrameEnd)]
public partial class DeterministicRandomProbeComponent : OreoExtensionBase
{
    public const ulong StreamHandle = 0x524F4E4431UL;

    private ExtensionContext? _context;

    [SaveField]
    public OreoRandom Rng;

    [SaveField]
    public long Initialized;

    [SaveField]
    public long Draws;

    [SaveField]
    public long DomainSeparated;

    [SaveField]
    public long LastTag;

    public override void OnRegister(ExtensionContext context)
    {
        _context = context;
    }

    public override void OnFrame(long frame)
    {
        var context = _context;
        if (context == null) return;
        if (Initialized == 0)
        {
            Rng = context.CreateRandom("round47.rng.main", StreamHandle);
            var otherStream = context.CreateRandom("round47.rng.other", StreamHandle);
            var otherHandle = context.CreateRandom("round47.rng.main", StreamHandle + 1);
            var probeStream = Rng;
            var probeHandle = Rng;
            var sameStreamDifferentDomain = probeStream.NextUInt64() != otherStream.NextUInt64();
            var sameDomainDifferentHandle = probeHandle.NextUInt64() != otherHandle.NextUInt64();
            DomainSeparated = sameStreamDifferentDomain && sameDomainDifferentHandle ? 1 : 0;
            Initialized = 1;
        }
        var x = Rng.NextUInt64();
        var y = Rng.NextUInt64();
        Draws += 2;
        LastTag = unchecked((long)(x ^ (y >> 1)));
        var amount = (int)(x % 7UL) + 1;
        // American house registration index 1; 1C queued AddMoney, applied at
        // the safe-point drain after this FrameEnd callback.
        context.Houses[1].AddMoney(DomainSeparated == 1 ? amount : 1000 + amount);
    }
}

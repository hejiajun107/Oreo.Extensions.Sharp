using System;
using System.Collections.Generic;
using Oreo.Extensions;

namespace ObjectExtAdvancedDemo;

/// <summary>
/// Round 62 isolation sample: alphabetically after
/// <see cref="AlphaThrowingExt"/>, so it is registered later in the same pack
/// and must still receive every hook for every object when the earlier
/// extension throws. Its state must stay intact and saveable.
/// </summary>
[OreoObjectExtension(Owner = ObjectCategory.Techno, Id = "ObjectExtAdvanced.ZetaSurvivorExt", Version = "1.0.0", Schema = 1)]
public sealed partial class ZetaSurvivorExt
{
    [SaveField] public long Seen;
    [SaveField] public long Checksum;
    [SaveField] public long Removals;
    [SaveField] public List<long> SeenHandles = new();

    /// <summary>Harness knob: log every update through ctx.Log. Round 64: opt-in OREO_OBJEXT_ADV_TRACE=1; default off.</summary>
    public static bool TraceEnabled = Environment.GetEnvironmentVariable("OREO_OBJEXT_ADV_TRACE") == "1";

    public override void OnTechnoPut(ExtensionContext ctx)
    {
        if (SeenHandles.Count < 64)
            SeenHandles.Add((long)Handle);
    }

    public override void OnTechnoUpdate(long frame, ExtensionContext ctx)
    {
        Seen++;
        Checksum = unchecked(Checksum * 131 + (long)Handle + frame);
        if (TraceEnabled)
            ctx.Log("SURVIVOR handle=" + Handle + " seen=" + Seen + " checksum=" + Checksum + " removals=" + Removals + " handles=" + string.Join(",", SeenHandles));
    }

    public override void OnTechnoLateUpdate(long frame, ExtensionContext ctx)
    {
        Checksum = unchecked(Checksum * 17 + 5);
    }

    public override void OnTechnoRemove(ExtensionContext ctx)
    {
        Removals++;
        if (TraceEnabled)
            ctx.Log("SURVIVOR remove handle=" + Handle + " seen=" + Seen + " checksum=" + Checksum + " removals=" + Removals);
    }
}

using System;
using System.Collections.Generic;
using Oreo.Extensions;

namespace ObjectExtAdvancedDemo;

/// <summary>
/// Round 62 Anim sample: an Anim-owned extension with no component, driver or
/// INI <c>Scripts=</c> entry. The generated relay wires Hook 8 AnimUpdate,
/// Hook 9 AnimLateUpdate and Hook 5 ObjectDestroyed/FrameEnd sweep removal.
/// </summary>
[OreoObjectExtension(Owner = ObjectCategory.Anim, Id = "ObjectExtAdvanced.AnimPulseExt", Version = "1.0.0", Schema = 1)]
public sealed partial class AnimPulseExt
{
    [SaveField] public long Updates;
    [SaveField] public long LateUpdates;
    [SaveField] public long Removals;
    [SaveField] public AnimMood Mood;
    [SaveField] public AnimMood? LastMood;
    [SaveField] public List<int> Samples = new();
    [SaveField] public bool Faulted;

    /// <summary>Harness knob: inject one update exception per selected instance.</summary>
    public static bool ThrowOnUpdate;
    /// <summary>Harness knob: when non-zero only this Anim handle is selected (0 = every handle).</summary>
    public static ulong ThrowHandle;
    /// <summary>Harness knob: throw from OnAnimRemove after mutating state.</summary>
    public static bool ThrowOnRemove;
    /// <summary>Harness knob: log every update/removal through ctx.Log. Round 64: opt-in OREO_OBJEXT_ADV_TRACE=1; default off.</summary>
    public static bool TraceEnabled = Environment.GetEnvironmentVariable("OREO_OBJEXT_ADV_TRACE") == "1";

    public static void ResetKnobs()
    {
        ThrowOnUpdate = false;
        ThrowHandle = 0;
        ThrowOnRemove = false;
        TraceEnabled = false;
    }

    public override void OnAnimUpdate(long frame, ExtensionContext ctx)
    {
        Updates++;
        if (Samples.Count < 8)
            Samples.Add((int)frame);
        Mood = (AnimMood)((int)(Updates % 3) - 1);
        LastMood = Mood;
        if (TraceEnabled)
            ctx.Log("ANIM update handle=" + Handle + " updates=" + Updates + " late=" + LateUpdates + " removals=" + Removals
                + " mood=" + Mood + " lastMood=" + (LastMood.HasValue ? LastMood.Value.ToString() : "null")
                + " samples=" + string.Join(",", Samples) + " faulted=" + Faulted);
        if (ThrowOnUpdate && !Faulted && (ThrowHandle == 0 || ThrowHandle == Handle))
        {
            Faulted = true;
            throw new InvalidOperationException("AnimPulseExt injected update failure handle=" + Handle + " frame=" + frame);
        }
    }

    public override void OnAnimLateUpdate(long frame, ExtensionContext ctx)
    {
        LateUpdates++;
        if (TraceEnabled)
            ctx.Log("ANIM late handle=" + Handle + " updates=" + Updates + " late=" + LateUpdates + " removals=" + Removals);
    }

    public override void OnAnimRemove(ExtensionContext ctx)
    {
        Removals++;
        if (TraceEnabled)
            ctx.Log("ANIM remove handle=" + Handle + " updates=" + Updates + " late=" + LateUpdates + " removals=" + Removals);
        if (ThrowOnRemove)
            throw new InvalidOperationException("AnimPulseExt injected remove failure handle=" + Handle);
    }
}

using System;
using System.Collections.Generic;
using Oreo.Extensions;

namespace ObjectExtAdvancedDemo;

/// <summary>
/// Round 62 Bullet sample: a Bullet-owned extension with no component, driver
/// or INI <c>Scripts=</c> entry. The generated relay wires Hook 10
/// BulletUpdate, Hook 11 BulletLateUpdate, Hook 19 BulletDetonate and Hook 5
/// ObjectDestroyed/FrameEnd sweep removal.
/// </summary>
[OreoObjectExtension(Owner = ObjectCategory.Bullet, Id = "ObjectExtAdvanced.BulletTrailExt", Version = "1.0.0", Schema = 1)]
public sealed partial class BulletTrailExt
{
    [SaveField] public long Updates;
    [SaveField] public long LateUpdates;
    [SaveField] public long Detonations;
    [SaveField] public long Removals;
    [SaveField] public long? LastCell;
    [SaveField] public ushort[] Trail = Array.Empty<ushort>();
    [SaveField] public bool Faulted;

    /// <summary>Harness knob: inject one update exception per selected instance.</summary>
    public static bool ThrowOnUpdate;
    /// <summary>Harness knob: when non-zero only this Bullet handle is selected (0 = every handle).</summary>
    public static ulong ThrowHandle;
    /// <summary>Harness knob: throw from OnBulletDetonate.</summary>
    public static bool ThrowOnDetonate;
    /// <summary>Harness knob: throw from OnBulletRemove after mutating state.</summary>
    public static bool ThrowOnRemove;
    /// <summary>Harness knob: log updates/detonation/removal through ctx.Log. Round 64: opt-in OREO_OBJEXT_ADV_TRACE=1; default off.</summary>
    public static bool TraceEnabled = Environment.GetEnvironmentVariable("OREO_OBJEXT_ADV_TRACE") == "1";

    public static void ResetKnobs()
    {
        ThrowOnUpdate = false;
        ThrowHandle = 0;
        ThrowOnDetonate = false;
        ThrowOnRemove = false;
        TraceEnabled = false;
    }

    public override void OnBulletUpdate(long frame, ExtensionContext ctx)
    {
        Updates++;
        var trail = Trail ?? Array.Empty<ushort>();
        if (trail.Length < 8)
        {
            var grown = new ushort[trail.Length + 1];
            Array.Copy(trail, grown, trail.Length);
            grown[trail.Length] = (ushort)(frame & 0xFFFF);
            Trail = grown;
        }
        LastCell = unchecked((long)(Handle * 31 + (ulong)Updates));
        if (TraceEnabled)
            ctx.Log("BULLET update handle=" + Handle + " updates=" + Updates + " late=" + LateUpdates + " detonations=" + Detonations
                + " removals=" + Removals + " lastCell=" + (LastCell.HasValue ? LastCell.Value.ToString() : "null")
                + " trail=" + string.Join(",", Trail) + " faulted=" + Faulted);
        if (ThrowOnUpdate && !Faulted && (ThrowHandle == 0 || ThrowHandle == Handle))
        {
            Faulted = true;
            throw new InvalidOperationException("BulletTrailExt injected update failure handle=" + Handle + " frame=" + frame);
        }
    }

    public override void OnBulletLateUpdate(long frame, ExtensionContext ctx)
    {
        LateUpdates++;
        LastCell = unchecked((LastCell ?? 0) + 1);
        if (TraceEnabled)
            ctx.Log("BULLET late handle=" + Handle + " updates=" + Updates + " late=" + LateUpdates + " detonations=" + Detonations
                + " removals=" + Removals + " lastCell=" + (LastCell.HasValue ? LastCell.Value.ToString() : "null"));
    }

    public override void OnBulletDetonate(ExtensionContext ctx)
    {
        Detonations++;
        if (TraceEnabled)
            ctx.Log("BULLET detonate handle=" + Handle + " updates=" + Updates + " late=" + LateUpdates + " detonations=" + Detonations
                + " removals=" + Removals);
        if (ThrowOnDetonate && (ThrowHandle == 0 || ThrowHandle == Handle))
            throw new InvalidOperationException("BulletTrailExt injected detonate failure handle=" + Handle);
    }

    public override void OnBulletRemove(ExtensionContext ctx)
    {
        Removals++;
        if (TraceEnabled)
            ctx.Log("BULLET remove handle=" + Handle + " updates=" + Updates + " late=" + LateUpdates + " detonations=" + Detonations
                + " removals=" + Removals);
        if (ThrowOnRemove)
            throw new InvalidOperationException("BulletTrailExt injected remove failure handle=" + Handle);
    }
}

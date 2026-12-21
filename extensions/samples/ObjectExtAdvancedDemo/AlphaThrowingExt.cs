using System;
using Oreo.Extensions;

namespace ObjectExtAdvancedDemo;

/// <summary>
/// Round 62 isolation sample: the alphabetically first Techno extension throws
/// from its callbacks unless the harness configures otherwise. By default each
/// instance throws once from <see cref="OnTechnoUpdate"/> (after mutating
/// Attempts/MutatedBeforeThrow) and recovers on the next update, so the
/// per-callback containment in <see cref="OreoObjectPackHost"/> can be
/// observed in real frames without endless error spam. Harness tests set the
/// static knobs to make it throw persistently, only for one handle, or from
/// removal/conversion callbacks.
/// </summary>
[OreoObjectExtension(Owner = ObjectCategory.Techno, Id = "ObjectExtAdvanced.AlphaThrowingExt", Version = "1.0.0", Schema = 1)]
public sealed partial class AlphaThrowingExt
{
    [SaveField] public long Attempts;
    [SaveField] public long MutatedBeforeThrow;
    [SaveField] public long Completed;
    [SaveField] public bool Recovered;
    [SaveField] public long ConvertCount;
    [SaveField] public long OwnerChanges;
    [SaveField] public long RemoveAttempts;

    /// <summary>When true every selected update throws instead of only the first.</summary>
    public static bool AlwaysThrow;
    /// <summary>When true a selected update throws even after recovery.</summary>
    public static bool ThrowOnUpdate = true;
    /// <summary>When non-zero only this handle is selected for injected failures (0 = every handle).</summary>
    public static ulong ThrowHandle;
    /// <summary>When true OnTechnoRemove throws after incrementing RemoveAttempts.</summary>
    public static bool ThrowOnRemove;
    /// <summary>When true OnConvert throws after incrementing ConvertCount.</summary>
    public static bool ThrowOnConvert;
    /// <summary>When true OnOwnerChanged throws after incrementing OwnerChanges.</summary>
    public static bool ThrowOnOwnerChanged;
    /// <summary>When true non-throwing update completions log through ctx.Log. Round 64: opt-in OREO_OBJEXT_ADV_TRACE=1; default off.</summary>
    public static bool TraceEnabled = Environment.GetEnvironmentVariable("OREO_OBJEXT_ADV_TRACE") == "1";

    public static void ResetKnobs()
    {
        AlwaysThrow = false;
        ThrowOnUpdate = true;
        ThrowHandle = 0;
        ThrowOnRemove = false;
        ThrowOnConvert = false;
        ThrowOnOwnerChanged = false;
        TraceEnabled = false;
    }

    private static bool Selected(ulong handle) => ThrowHandle == 0 || ThrowHandle == handle;

    public override void OnTechnoUpdate(long frame, ExtensionContext ctx)
    {
        if (!ThrowOnUpdate || !Selected(Handle))
        {
            Completed++;
            Trace(ctx);
            return;
        }
        if (AlwaysThrow || !Recovered)
        {
            Attempts++;
            MutatedBeforeThrow += 1000 + (long)Handle;
            Recovered = true;
            throw new InvalidOperationException(
                "AlphaThrowingExt injected update failure handle=" + Handle + " frame=" + frame + " attempt=" + Attempts);
        }
        Completed++;
        Trace(ctx);
    }

    private void Trace(ExtensionContext ctx)
    {
        if (TraceEnabled)
            ctx.Log("ALPHA ok handle=" + Handle + " attempts=" + Attempts + " mutated=" + MutatedBeforeThrow
                + " completed=" + Completed + " recovered=" + Recovered + " converts=" + ConvertCount
                + " ownerChanges=" + OwnerChanges + " removes=" + RemoveAttempts);
    }

    public override void OnConvert(ulong oldType, ulong newType, ExtensionContext ctx)
    {
        ConvertCount++;
        if (ThrowOnConvert && Selected(Handle))
            throw new InvalidOperationException("AlphaThrowingExt injected convert failure handle=" + Handle);
    }

    public override void OnOwnerChanged(ulong oldOwner, ulong newOwner, ExtensionContext ctx)
    {
        OwnerChanges++;
        if (ThrowOnOwnerChanged && Selected(Handle))
            throw new InvalidOperationException("AlphaThrowingExt injected owner-change failure handle=" + Handle);
    }

    public override void OnTechnoRemove(ExtensionContext ctx)
    {
        RemoveAttempts++;
        if (ThrowOnRemove && Selected(Handle))
            throw new InvalidOperationException("AlphaThrowingExt injected remove failure handle=" + Handle);
    }
}

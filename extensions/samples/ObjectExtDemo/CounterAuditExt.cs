using System;
using Oreo.Extensions;

namespace ObjectExtDemo;

/// <summary>
/// A second extension that reaches the per-object UnitCounterExt from inside
/// its own hook. Both ctx.Ext&lt;T&gt;(Handle) and the typed
/// ctx.Techno(Handle).Ext&lt;T&gt;() must return the same instance, and the
/// mutation (Bonus++) is visible to UnitCounterExt and survives save/load.
/// </summary>
[OreoObjectExtension(Owner = ObjectCategory.Techno)]
public sealed partial class CounterAuditExt
{
    [SaveField] public long Audits;

    public override void OnTechnoUpdate(long frame, ExtensionContext ctx)
    {
        var byContext = ctx.Ext<UnitCounterExt>(Handle);
        var byTyped = ctx.Techno(Handle).Ext<UnitCounterExt>();
        if (!ReferenceEquals(byContext, byTyped))
            throw new InvalidOperationException("object extension lookup returned two instances for one handle");
        byContext.Bonus++;
        Audits++;
    }
}

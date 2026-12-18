using Oreo.Extensions;

namespace TechnoOnlyDemo;

/// <summary>
/// D20 1C deferred-commit probe for the nested safe-dispatch path.
///
/// On the Russian MTNK at cell (7,7) OnTechnoUpdate reads Health 250, queues
/// Heal(+7) and Remove(1004), and verifies that Get still reports 250 for the
/// rest of this callback (no staged overlay). Both writes return only the
/// accepted receipt 1. At the safe-point drain Heal applies first (250 -> 257)
/// and then Remove runs UnInit, firing OnObjectDestroyed. The nested callback
/// reads authoritative Health 257, queues Heal(+5)/Heal(+1), sees 257 again
/// in the same callback, and pays 7 credits (accepted receipt) only when all
/// of those 1C observations hold. The nested drain applies both heals before
/// UnInit completes.
/// </summary>
[OreoExtension(Id = "demo.safe.dispatch", Version = "1.0.0", Schema = 1)]
[OreoHookBinding(OreoAbi.HookTechnoUpdate, OreoAbi.HookObjectDestroyed)]
[OreoGlobal(OreoAbi.HookTechnoUpdate)]
public partial class SafeDispatchProbeComponent : OreoExtensionBase
{
    private const long Cell77 = 0x0002_0000_0007_0007L;

    private ExtensionContext? _context;

    [SaveField]
    public long Ran;

    [SaveField]
    public long Before;

    [SaveField]
    public long SameCallbackAfterHeal;

    [SaveField]
    public long HealReceipt;

    [SaveField]
    public long RemoveReceipt;

    [SaveField]
    public long NestedBefore;

    [SaveField]
    public long NestedSameCallback;

    [SaveField]
    public long NestedHeals;

    [SaveField]
    public long Removed;

    public override void OnRegister(ExtensionContext context)
    {
        _context = context;
    }

    public override void OnTechnoUpdate(ref TechnoUpdateCall call)
    {
        var context = _context;
        if (context == null || Ran != 0) return;
        if (!context.TryGetProperty(call.Subject, OreoProperty.Owner, out var owner)
            || owner != 140737488355328L)
            return;
        if (!context.TryGetProperty(call.Subject, OreoProperty.Cell, out var cell)
            || cell != Cell77)
            return;
        Ran = 1;
        context.TryGetProperty(call.Subject, OreoProperty.Health, out var before);
        Before = before;
        if (context.TryAction(OreoAction.Heal, call.Subject, 7, out var healReceipt))
            HealReceipt = healReceipt;
        context.TryGetProperty(call.Subject, OreoProperty.Health, out var sameCallback);
        SameCallbackAfterHeal = sameCallback;
        if (context.TryAction(OreoAction.Remove, call.Subject, 0, out var removeReceipt))
            RemoveReceipt = removeReceipt;
    }

    public override void OnObjectDestroyed(ref ObjectDestroyedCall call)
    {
        var context = _context;
        if (context == null || Removed != 0) return;
        if (!context.TryGetProperty(call.Subject, OreoProperty.Cell, out var cell)
            || cell != Cell77)
            return;
        Removed = 1;
        // The outer Heal was applied by the safe-point drain before Remove ran
        // UnInit, so the nested read must already see the authoritative 257.
        if (Before != 250
            || SameCallbackAfterHeal != 250
            || HealReceipt != 1
            || RemoveReceipt != 1)
            return;
        if (!context.TryGetProperty(call.Subject, OreoProperty.Health, out var nestedBefore)
            || nestedBefore != 257)
            return;
        NestedBefore = nestedBefore;
        var first = context.TryAction(OreoAction.Heal, call.Subject, 5, out var firstReceipt)
            && firstReceipt == 1;
        context.TryGetProperty(call.Subject, OreoProperty.Health, out var nestedSame);
        NestedSameCallback = nestedSame;
        var second = context.TryAction(OreoAction.Heal, call.Subject, 1, out var secondReceipt)
            && secondReceipt == 1;
        if (first && second && NestedSameCallback == 257)
        {
            NestedHeals = 2;
            // Observable proof that the nested 1C checks passed and the queued
            // heals were accepted; AddMoney itself returns only accepted (1).
            context.TryAction(OreoAction.AddMoney, 0x0000_8000_0000_0001L, 7, out _);
        }
    }
}

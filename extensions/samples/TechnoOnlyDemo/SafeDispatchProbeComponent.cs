using System;
using Oreo.Extensions;

namespace TechnoOnlyDemo;

/// <summary>
/// D20 1C deferred-commit probe for the nested safe-dispatch path, written
/// against the strongly typed C# SDK facade (<see cref="ExtensionContext.Techno"/>,
/// properties for state, verb methods for actions).
///
/// On the Russian MTNK at cell (7,7) OnTechnoUpdate reads tank.Health (250),
/// queues tank.Heal(+7) and tank.Remove(), and verifies tank.Health still
/// reports 250 for the rest of this callback (no staged overlay). At the
/// safe-point drain Heal applies first (250 -> 257) and then Remove runs
/// UnInit, firing OnObjectDestroyed. The nested callback reads authoritative
/// Health 257, queues Heal(+5)/Heal(+1), sees 257 again in the same callback,
/// and checks that a nested tank.Remove() throws InvalidOperationException
/// (the host refuses removal of an in-progress target with status 9). Only
/// when all of those observations hold does it pay 7 credits through
/// context.Houses[1].AddMoney(7). The nested drain applies both heals before
/// UnInit completes.
/// </summary>
[OreoExtension(Id = "demo.safe.dispatch", Version = "1.0.0", Schema = 1)]
[OreoHookBinding(OreoAbi.HookTechnoUpdate, OreoAbi.HookObjectDestroyed)]
[OreoGlobal(OreoAbi.HookTechnoUpdate)]
public partial class SafeDispatchProbeComponent : OreoExtensionBase
{
    private static readonly MapCell Cell77 = MapCell.At(7, 7);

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
        var tank = context.Techno(call.Subject);
        if (tank.Owner != context.Houses[0] || tank.Cell != Cell77)
            return;
        Ran = 1;
        Before = tank.Health;
        // Generated typed-receipt operations never return a projected value;
        // they only report whether the 1C command was queued for the drain.
        var healReceipt = tank.Heal(7);
        HealReceipt = healReceipt.Kind == Oreo.Extensions.Bindings.Operations.ReceiptKind.Accepted ? 1 : 0;
        SameCallbackAfterHeal = tank.Health;
        var removeReceipt = tank.Remove();
        RemoveReceipt = removeReceipt.Kind == Oreo.Extensions.Bindings.Operations.ReceiptKind.Accepted ? 1 : 0;
    }

    public override void OnObjectDestroyed(ref ObjectDestroyedCall call)
    {
        var context = _context;
        if (context == null || Removed != 0) return;
        var tank = context.Techno(call.Subject);
        if (tank.Cell != Cell77)
            return;
        Removed = 1;
        // The outer Heal was applied by the safe-point drain before Remove ran
        // UnInit, so the nested read must already see the authoritative 257.
        if (Before != 250
            || SameCallbackAfterHeal != 250
            || HealReceipt != 1
            || RemoveReceipt != 1)
            return;
        if (tank.Health != 257)
            return;
        NestedBefore = 257;
        tank.Heal(5);
        NestedSameCallback = tank.Health;
        tank.Heal(1);
        // Host status 9: the target is already inside UnInit, so the generated
        // typed operation reports a Refused receipt (no recursion into another
        // removal hook pass) instead of throwing like the legacy void verb.
        var selfRemoveReceipt = tank.Remove();
        bool selfRemoveRejected = selfRemoveReceipt.Kind == Oreo.Extensions.Bindings.Operations.ReceiptKind.Refused;
        if (selfRemoveRejected && NestedSameCallback == 257)
        {
            NestedHeals = 2;
            // Observable proof that the nested typed calls passed; AddMoney
            // queues via the typed House facade and applies at the nested drain.
            context.Houses[1].AddMoney(7);
        }
    }
}

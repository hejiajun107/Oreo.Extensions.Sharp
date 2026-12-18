using Oreo.Extensions;

namespace TechnoOnlyDemo;

/// <summary>
/// 1C hardening probe for queued <c>Remove(1004)</c> reentrancy and duplicate
/// protection. Tanks are assigned roles by their fixture Health value
/// (4000..4999) so the Rust real-frame test can drive one role at a time:
/// <list type="bullet">
/// <item>4101: <c>OnTechnoUpdate</c> queues one <c>Remove(self)</c>; the
/// removal hooks must refuse a nested self-Remove rather than recurse.</item>
/// <item>4102: remembered as <c>PeerSubject</c> for the different-target
/// case (no removal action is queued by this role itself).</item>
/// <item>4103: <c>OnTechnoUpdate</c> queues <c>Remove(self)</c> twice into one
/// safe frame; both return the accepted receipt 1, but the drain must run
/// UnInit (and both removal hooks) only once.</item>
/// <item>4104: <c>OnTechnoUpdate</c> queues <c>Remove(self)</c>; from its
/// <c>OnObjectDestroyed</c> it queues <c>Remove(PeerSubject)</c>, a different
/// live target, which must still be accepted and removed.</item>
/// </list>
/// Observable proof is paid in credits to the American house (no direct state
/// readback in the Rust test): each accepted Remove receipt pays 1;
/// <c>OnTechnoRemove</c> entry pays 10; <c>OnObjectDestroyed</c> entry pays
/// 100; refusing the nested self-Remove pays 20 (TechnoRemove) / 200
/// (ObjectDestroyed); an accepted nested Remove of the different target pays
/// 1000. Expected exact credits deltas: role 4101 = 331, role 4103 = 332
/// (two receipts + one removal), role 4104 plus its peer = 1661
/// (1 + 10 + 100 + 20 + 200 + 1000 + 10 + 100 + 20 + 200).
/// </summary>
[OreoExtension(Id = "demo.remove.guard", Version = "1.0.0", Schema = 1)]
[OreoHookBinding(OreoAbi.HookTechnoUpdate, OreoAbi.HookObjectDestroyed, OreoAbi.HookTechnoRemove)]
[OreoGlobal(OreoAbi.HookTechnoUpdate)]
public partial class RemoveGuardProbeComponent : OreoExtensionBase
{
    private const long American = 0x0000_8000_0000_0001L;
    private const long RoleSelfRemove = 4101;
    private const long RolePeer = 4102;
    private const long RoleDuplicateRemove = 4103;
    private const long RoleNestedDifferentTarget = 4104;
    private const long MinMarkedHealth = 4000;
    private const long MaxMarkedHealth = 5000;

    private ExtensionContext? _context;

    [SaveField]
    public long PeerSubject;

    [SaveField]
    public long SelfRemoveReceipts;

    [SaveField]
    public long DuplicateRemoveReceipts;

    [SaveField]
    public long PeerRemoveReceipts;

    [SaveField]
    public long SelfRemoveRefusals;

    public override void OnRegister(ExtensionContext context)
    {
        _context = context;
    }

    private static void Pay(ExtensionContext context, long amount)
    {
        context.TryAction(OreoAction.AddMoney, American, amount, out _);
    }

    public override void OnTechnoUpdate(ref TechnoUpdateCall call)
    {
        var context = _context;
        if (context == null) return;
        if (!context.TryGetProperty(call.Subject, OreoProperty.Health, out var health))
            return;
        if (health == RolePeer)
        {
            PeerSubject = (long)call.Subject;
            return;
        }
        if (health == RoleSelfRemove || health == RoleNestedDifferentTarget)
        {
            if (context.TryAction(OreoAction.Remove, call.Subject, 0, out var receipt)
                && receipt == 1)
            {
                SelfRemoveReceipts += 1;
                Pay(context, 1);
            }
            return;
        }
        if (health == RoleDuplicateRemove)
        {
            for (var attempt = 0; attempt < 2; attempt++)
            {
                if (context.TryAction(OreoAction.Remove, call.Subject, 0, out var receipt)
                    && receipt == 1)
                {
                    DuplicateRemoveReceipts += 1;
                    Pay(context, 1);
                }
            }
        }
    }

    public override void OnTechnoRemove(ref TechnoRemoveCall call)
    {
        var context = _context;
        if (context == null) return;
        if (!context.TryGetProperty(call.Subject, OreoProperty.Health, out var health)
            || health < MinMarkedHealth || health >= MaxMarkedHealth)
            return;
        Pay(context, 10);
        // The target is inside UnInit: this must be refused (TryAction false,
        // receipt untouched at 0), never queued as a recursive removal.
        if (!context.TryAction(OreoAction.Remove, call.Subject, 0, out var receipt)
            && receipt == 0)
        {
            SelfRemoveRefusals += 1;
            Pay(context, 20);
        }
    }

    public override void OnObjectDestroyed(ref ObjectDestroyedCall call)
    {
        var context = _context;
        if (context == null) return;
        if (!context.TryGetProperty(call.Subject, OreoProperty.Health, out var health)
            || health < MinMarkedHealth || health >= MaxMarkedHealth)
            return;
        Pay(context, 100);
        if (!context.TryAction(OreoAction.Remove, call.Subject, 0, out var receipt)
            && receipt == 0)
        {
            SelfRemoveRefusals += 1;
            Pay(context, 200);
        }
        if (health == RoleNestedDifferentTarget && PeerSubject > 0)
        {
            if (context.TryAction(OreoAction.Remove, (ulong)PeerSubject, 0, out var peerReceipt)
                && peerReceipt == 1)
            {
                PeerRemoveReceipts += 1;
                Pay(context, 1000);
            }
        }
    }
}

using Oreo.Extensions;

namespace ActionProbeDemo;

/// <summary>
/// Opt-in reentrancy probe: when the disposable Russian tank at cell (4,4) is
/// destroyed (inside the Remove Action's UnInit/ObjectDestroyed hook), it
/// queues an AddMoney Host Action to the American house and receives only the
/// accepted receipt 1. The engine test asserts the final credits delta includes
/// this nested +777 (applied by the nested safe-frame drain).
/// </summary>
[OreoExtension(Id = "demo.reentrancy.probe", Version = "1.0.0", Schema = 1)]
[OreoGlobal]
public partial class ReentrancyProbeComponent : OreoExtensionBase
{
    private ExtensionContext? _context;

    [SaveField]
    public long NestedActions;

    [SaveField]
    public long NestedCredits;

    public override void OnRegister(ExtensionContext context)
    {
        _context = context;
        context.Log("ReentrancyProbeComponent registered");
    }

    public override void OnObjectDestroyed(ref ObjectDestroyedCall call)
    {
        var context = _context;
        if (context == null) return;
        if (!context.TryGetProperty(call.Subject, OreoProperty.Owner, out var owner)
            || owner != 140737488355328L)
            return;
        if (!context.TryGetProperty(call.Subject, OreoProperty.Cell, out var cell)
            || cell != 0x0002_0000_0004_0004L)
            return;
        if (context.TryAction(OreoAction.AddMoney, 0x0000_8000_0000_0001L, 777, out var credits))
        {
            NestedActions += 1;
            NestedCredits = credits;
            context.Log($"ReentrancyProbe nested AddMoney receipt={credits}");
        }
        else
        {
            context.Log("ReentrancyProbe nested AddMoney failed");
        }
    }
}

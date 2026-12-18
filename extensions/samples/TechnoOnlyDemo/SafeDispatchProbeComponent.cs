using Oreo.Extensions;

namespace TechnoOnlyDemo;

/// <summary>
/// P1/D14 safe-dispatch prototype probe: on the Russian MTNK at cell (7,7)
/// it reads Health, queues Heal(+7), reads the staged 257, then queues
/// Remove(1004). During the safe-point drain the Heal applies first (250→257),
/// then Remove runs UnInit and fires ObjectDestroyed; the nested callback
/// reads Health 257, queues Heal(+5) + Heal(+1) (staged 262) in its own safe
/// frame, and the nested drain applies them before UnInit completes.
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
    public long After;

    [SaveField]
    public long Staged;

    [SaveField]
    public long RemovedByAction;

    [SaveField]
    public long Removed;

    [SaveField]
    public long NestedHeals;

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
        if (context.TryAction(OreoAction.Heal, call.Subject, 7, out var after))
            After = after;
        context.TryGetProperty(call.Subject, OreoProperty.Health, out var staged);
        Staged = staged;
        if (context.TryAction(OreoAction.Remove, call.Subject, 0, out var removed))
            RemovedByAction = removed;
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
        // UnInit, so the nested read must already see 257 (not 250).
        if (context.TryGetProperty(call.Subject, OreoProperty.Health, out var nestedBefore)
            && nestedBefore == 257)
        {
            if (context.TryAction(OreoAction.Heal, call.Subject, 5, out var nestedAfter)
                && nestedAfter == 262)
            {
                NestedHeals += 1;
            }
            if (context.TryGetProperty(call.Subject, OreoProperty.Health, out var nestedStaged)
                && nestedStaged == 262
                && context.TryAction(OreoAction.Heal, call.Subject, 1, out _))
            {
                NestedHeals += 1;
                // Observable proof that the nested staged read + queued
                // Heal(+1) applied at the nested safe point.
                context.TryAction(OreoAction.AddMoney, 0x0000_8000_0000_0001L, 7, out _);
            }
        }
    }
}

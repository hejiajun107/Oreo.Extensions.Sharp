using Oreo.Extensions;

namespace ActionProbeDemo;

/// <summary>
/// D20 1C engine integration probe for Convert. On the Russian MTNK that
/// UtilityProbe created at cell (5,5): tick N queues Convert(1) and returns
/// (receipt 1); the same callback still reads the old Type because reads are
/// authoritative. On the next tick it verifies that the committed Type differs
/// from the saved BeforeType. On failure it queues Remove so the engine test's
/// "one created object remains" assertion fails.
/// </summary>
[OreoExtension(Id = "demo.action.convert_probe", Version = "1.0.0", Schema = 1)]
[OreoGlobal]
public partial class ConvertProbeComponent : OreoExtensionBase
{
    private ExtensionContext? _context;

    [SaveField]
    public long Converted;

    [SaveField]
    public long BeforeType;

    public override void OnRegister(ExtensionContext context)
    {
        _context = context;
        context.Log("ConvertProbeComponent registered");
    }

    public override void OnTechnoUpdate(ref TechnoUpdateCall call)
    {
        var context = _context;
        if (context == null || Converted >= 2) return;
        if (!context.TryGetProperty(call.Subject, OreoProperty.Owner, out var owner)
            || owner != 140737488355328L)
            return;
        // Only the UtilityProbe-created object at cell (5,5); leave the enemy
        // target used by the FireWeapon probe untouched.
        if (!context.TryGetProperty(call.Subject, OreoProperty.Cell, out var cell)
            || cell != 0x0002_0000_0005_0005L)
            return;
        if (Converted == 0)
        {
            context.TryGetProperty(call.Subject, OreoProperty.Type, out var before);
            BeforeType = before;
            if (context.TryAction(OreoAction.Convert, call.Subject, 1, out var receipt)
                && receipt == 1)
            {
                Converted = 1;
                context.Log($"ConvertProbe queued convert before={before}");
            }
            else
            {
                context.Log($"ConvertProbe convert queue failed receipt={receipt}");
                Converted = 2;
                context.TryAction(OreoAction.Remove, call.Subject, 0, out _);
            }
            return;
        }
        // Converted == 1: the previous notification's Convert was drained.
        context.TryGetProperty(call.Subject, OreoProperty.Type, out var after);
        Converted = 2;
        if (after != BeforeType)
        {
            context.Log($"ConvertProbe convert confirmed before={BeforeType} after={after}");
        }
        else
        {
            context.Log($"ConvertProbe convert not applied before={BeforeType} after={after}");
            context.TryAction(OreoAction.Remove, call.Subject, 0, out _);
        }
    }
}

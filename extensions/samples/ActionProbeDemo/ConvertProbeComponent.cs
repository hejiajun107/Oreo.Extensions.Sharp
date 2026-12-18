using Oreo.Extensions;

namespace ActionProbeDemo;

/// <summary>
/// Opt-in engine integration probe for Convert. It only acts on the Russian
/// MTNK created by UtilityProbe: converts it to type index 1 (HTNK) and keeps
/// it on success; on failure it removes the object, which makes the engine
/// test's "one entity remains" assertion fail.
/// </summary>
[OreoExtension(Id = "demo.action.convert_probe", Version = "1.0.0", Schema = 1)]
[OreoGlobal]
public partial class ConvertProbeComponent : OreoExtensionBase
{
    private ExtensionContext? _context;

    [SaveField]
    public long Converted;

    public override void OnRegister(ExtensionContext context)
    {
        _context = context;
        context.Log("ConvertProbeComponent registered");
    }

    public override void OnTechnoUpdate(ref TechnoUpdateCall call)
    {
        var context = _context;
        if (context == null || Converted > 0) return;
        if (!context.TryGetProperty(call.Subject, OreoProperty.Owner, out var owner)
            || owner != 140737488355328L)
            return;
        // Only the UtilityProbe-created object at cell (5,5); leave the enemy
        // target used by the FireWeapon probe untouched.
        if (!context.TryGetProperty(call.Subject, OreoProperty.Cell, out var cell)
            || cell != 0x0002_0000_0005_0005L)
            return;
        Converted += 1;
        context.TryGetProperty(call.Subject, OreoProperty.Type, out var before);
        long after = 0;
        var converted = context.TryAction(OreoAction.Convert, call.Subject, 1, out _)
            && context.TryGetProperty(call.Subject, OreoProperty.Type, out after)
            && after != before;
        if (!converted)
        {
            context.Log($"ConvertProbe failed before={before} after={after}");
            context.TryAction(OreoAction.Remove, call.Subject, 0, out _);
        }
        else
        {
            context.Log($"ConvertProbe converted before={before} after={after}");
        }
    }
}

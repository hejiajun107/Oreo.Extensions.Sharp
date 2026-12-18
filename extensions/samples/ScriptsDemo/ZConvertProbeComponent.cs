using Oreo.Extensions;

namespace ScriptsDemo;

/// <summary>
/// Helper probe for the script Convert lifecycle: converts the Russian tank at
/// cell (5,5) to object type index 1 once, after ScriptDemoComponent attached
/// and observed its original type in the same frame.
/// </summary>
[OreoExtension(Id = "demo.convert.probe", Version = "1.0.0", Schema = 1)]
[OreoHookBinding(OreoAbi.HookTechnoUpdate)]
[OreoGlobal(OreoAbi.HookTechnoUpdate)]
public partial class ZConvertProbeComponent : OreoExtensionBase
{
    private ExtensionContext? _context;

    [SaveField]
    public long Converted;

    public override void OnRegister(ExtensionContext context)
    {
        _context = context;
    }

    public override void OnTechnoUpdate(ref TechnoUpdateCall call)
    {
        var context = _context;
        if (context == null || Converted != 0) return;
        if (!context.TryGetProperty(call.Subject, OreoProperty.Owner, out var owner)
            || owner != 140737488355328L)
            return;
        if (!context.TryGetProperty(call.Subject, OreoProperty.Cell, out var cell)
            || cell != 0x0002_0000_0005_0005L)
            return;
        if (context.TryAction(OreoAction.Convert, call.Subject, 1, out _))
            Converted = 1;
    }
}

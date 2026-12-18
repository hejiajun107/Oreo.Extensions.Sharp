using Oreo.Extensions;

namespace ScriptsDemo;

/// <summary>
/// Helper probe for the script Remove lifecycle: removes the disposable
/// Russian tank at cell (4,4) once, after ScriptDemoComponent has attached its
/// CounterScript in the same frame (components run in name order).
/// </summary>
[OreoExtension(Id = "demo.remove.probe", Version = "1.0.0", Schema = 1)]
[OreoHookBinding(OreoAbi.HookTechnoUpdate)]
[OreoGlobal(OreoAbi.HookTechnoUpdate)]
public partial class ZRemoveProbeComponent : OreoExtensionBase
{
    private ExtensionContext? _context;

    [SaveField]
    public long Removed;

    public override void OnRegister(ExtensionContext context)
    {
        _context = context;
    }

    public override void OnTechnoUpdate(ref TechnoUpdateCall call)
    {
        var context = _context;
        if (context == null || Removed != 0) return;
        if (!context.TryGetProperty(call.Subject, OreoProperty.Cell, out var cell)
            || cell != 0x0002_0000_0004_0004L)
            return;
        if (context.TryAction(OreoAction.Remove, call.Subject, 0, out _))
            Removed = 1;
    }
}

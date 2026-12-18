using Oreo.Extensions;

namespace ScriptsDemo;

/// <summary>
/// Helper probe for the script Owner-change lifecycle: transfers the Russian
/// tank at cell (6,6) to the American house once, after ScriptDemoComponent
/// observed its original owner in the same frame.
/// </summary>
[OreoExtension(Id = "demo.owner.probe", Version = "1.0.0", Schema = 1)]
[OreoHookBinding(OreoAbi.HookTechnoUpdate)]
[OreoGlobal(OreoAbi.HookTechnoUpdate)]
public partial class ZOwnerProbeComponent : OreoExtensionBase
{
    private ExtensionContext? _context;

    [SaveField]
    public long Owned;

    public override void OnRegister(ExtensionContext context)
    {
        _context = context;
    }

    public override void OnTechnoUpdate(ref TechnoUpdateCall call)
    {
        var context = _context;
        if (context == null || Owned != 0) return;
        if (!context.TryGetProperty(call.Subject, OreoProperty.Owner, out var owner)
            || owner != 140737488355328L)
            return;
        if (!context.TryGetProperty(call.Subject, OreoProperty.Cell, out var cell)
            || cell != 0x0002_0000_0006_0006L)
            return;
        if (context.TryAction(OreoAction.SetOwner, call.Subject, 0x0000_8000_0000_0001L, out _))
            Owned = 1;
    }
}

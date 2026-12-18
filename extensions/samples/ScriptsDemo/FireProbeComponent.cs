using Oreo.Extensions;

namespace ScriptsDemo;

/// <summary>
/// Fires the American tank's weapon once through the Host API so a projectile
/// exists for the ProjectileFrame instance-script slice. The engine test
/// installs the target before the first tick.
/// </summary>
[OreoExtension(Id = "demo.fire.probe", Version = "1.0.0", Schema = 1)]
[OreoHookBinding(OreoAbi.HookTechnoUpdate)]
[OreoGlobal(OreoAbi.HookTechnoUpdate)]
public partial class FireProbeComponent : OreoExtensionBase
{
    private ExtensionContext? _context;

    [SaveField]
    public long Fired;

    public override void OnRegister(ExtensionContext context)
    {
        _context = context;
    }

    public override void OnTechnoUpdate(ref TechnoUpdateCall call)
    {
        var context = _context;
        if (context == null || Fired != 0) return;
        if (!context.TryGetProperty(call.Subject, OreoProperty.Owner, out var owner)
            || owner != 140737488355329L)
            return;
        if (context.TryAction(OreoAction.FireWeapon, call.Subject, 0, out _))
            Fired = 1;
    }
}

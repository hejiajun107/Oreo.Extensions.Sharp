using Oreo.Extensions;

namespace ScriptsDemo;

/// <summary>
/// Helper probe for the superweapon instance-script slice: on the first
/// Techno update it fires the American house's superweapon order 0, which
/// must raise HookSuperWeaponLaunch and route to a SuperWeaponScript instance.
/// </summary>
[OreoExtension(Id = "demo.superweapon.probe", Version = "1.0.0", Schema = 1)]
[OreoHookBinding(OreoAbi.HookTechnoUpdate)]
[OreoGlobal(OreoAbi.HookTechnoUpdate)]
public partial class SuperWeaponProbeComponent : OreoExtensionBase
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
        if (context.TryAction(OreoAction.LaunchSuperWeapon, 0x0000_8000_0000_0001L, 0, out _))
            Fired = 1;
    }
}

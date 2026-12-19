using System;
using Oreo.Extensions;

namespace ScriptsCategoriesDemo;

/// <summary>
/// Round 49 driver: on the American MTNK at (8,16) it queues typed
/// FireWeapon(0) (creates a Shell projectile with Scripts=BulletTracker),
/// PlayAnimation(FIRE) (type Scripts=AnimTracker) and
/// PlayAnimation(GLOW) (no Scripts=, auto-host empty fast path), and
/// Houses[0].LaunchSuperWeapon(0) (TestSW has Scripts=SwTracker). The scripts
/// are mounted automatically by the generated runtime's auto script host;
/// this component only drives the actions.
/// </summary>
[OreoExtension(Id = "demo.round49.autoscripts", Version = "1.0.0", Schema = 1)]
[OreoHookBinding(OreoAbi.HookTechnoUpdate)]
[OreoGlobal(OreoAbi.HookTechnoUpdate)]
public partial class AutoScriptsDriverComponent : OreoExtensionBase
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
        var tank = context.Techno(call.Subject);
        if (tank.Owner != context.Houses[1] || tank.Cell != MapCell.At(8, 16) || tank.Health != 300)
            return;
        Fired = 1;
        tank.FireWeapon(0);
        tank.PlayAnimation(AnimType.FromIndex(0));
        tank.PlayAnimation(AnimType.FromIndex(1));
        context.Houses[0].LaunchSuperWeapon(0);
    }
}

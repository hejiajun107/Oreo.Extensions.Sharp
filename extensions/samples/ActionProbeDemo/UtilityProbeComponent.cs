using Oreo.Extensions;

namespace ActionProbeDemo;

/// <summary>
/// D20 1C engine integration probe for utility actions. On the American test
/// tank it queues Modify -> DetonateWarhead -> AllowType -> SetVar ->
/// CreateObject; every queued action returns only the accepted receipt 1. The
/// created Russian MTNK is materialized at the safe-point drain and remains,
/// so an entity count of one after the action probe kills the original proves
/// every step succeeded.
/// </summary>
[OreoExtension(Id = "demo.action.utility_probe", Version = "1.0.0", Schema = 1)]
[OreoGlobal]
public partial class UtilityProbeComponent : OreoExtensionBase
{
    private ExtensionContext? _context;

    [SaveField]
    public long Runs;

    public override void OnRegister(ExtensionContext context)
    {
        _context = context;
        context.Log("UtilityProbeComponent registered");
    }

    public override void OnTechnoUpdate(ref TechnoUpdateCall call)
    {
        var context = _context;
        if (context == null || Runs > 0) return;
        if (!context.TryGetProperty(call.Subject, OreoProperty.Owner, out var owner)
            || owner != 140737488355329L)
            return;
        Runs += 1;
        // FirepowerMultiplier Add 1.0; accepted receipt is 1 (not a handle).
        if (!context.TryAction(OreoAction.Modify, call.Subject,
                unchecked((long)0xFFFF_0027_0001_0000UL), out var modifier)
            || modifier != 1)
        {
            context.Log($"UtilityProbe modify failed receipt={modifier}");
            return;
        }
        if (!context.TryAction(OreoAction.DetonateWarhead, 0x0002_0000_000C_000C, 5, out _))
        {
            context.Log("UtilityProbe detonate failed");
            return;
        }
        if (!context.TryAction(OreoAction.AllowType, 0x0000_8000_0000_0000L, 0, out _))
        {
            context.Log("UtilityProbe allow type failed");
            return;
        }
        if (!context.TryAction(OreoAction.SpawnAnim, 0x0002_0000_000C_000C, 0, out _))
        {
            context.Log("UtilityProbe spawn anim failed");
            return;
        }
        if (!context.TryAction(OreoAction.AttachAnim, call.Subject, 0, out _))
        {
            context.Log("UtilityProbe attach anim failed");
            return;
        }
        if (!context.TryAction(OreoAction.FireWeapon, call.Subject, 0, out _))
        {
            context.Log("UtilityProbe fire weapon failed");
            return;
        }
        if (!context.TryAction(OreoAction.LaunchSuperWeapon, 0x0000_8000_0000_0001L, 0, out _))
        {
            context.Log("UtilityProbe launch superweapon failed");
            return;
        }
        if (!context.TryAction(OreoAction.SetVar, 1, 42, out _))
        {
            context.Log("UtilityProbe set var failed");
            return;
        }
        // Create Russian (house 0) MTNK (type 0) at cell (5,5); accepted
        // receipt 1 is not an entity id (the real object exists after drain).
        if (!context.TryAction(OreoAction.CreateObject, 0x0002_0000_0005_0005, 0, out var created)
            || created != 1)
        {
            context.Log($"UtilityProbe create failed receipt={created}");
            return;
        }
        context.Log($"UtilityProbe all queued receipts ok created={created}");
    }
}

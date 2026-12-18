using Oreo.Extensions;

namespace ActionProbeDemo;

/// <summary>
/// Opt-in engine integration probe. On the American tank it checks Log,
/// AddMoney, SetMission, SetOwner -> readback, Teleport, Damage, Heal ->
/// readback and Kill; on a disposable Russian tank at cell (4,4) it checks
/// Remove. Any failed step returns before Kill/Remove, so the engine test's
/// entity-count assertions fail.
/// </summary>
[OreoExtension(Id = "demo.action.probe", Version = "1.0.0", Schema = 1)]
[OreoGlobal]
public partial class ZActionProbeComponent : OreoExtensionBase
{
    private ExtensionContext? _context;

    [SaveField]
    public long DamageChecks;

    [SaveField]
    public long DamageConfirmed;

    [SaveField]
    public long KillCalls;

    [SaveField]
    public long TeleportConfirmed;

    public override void OnRegister(ExtensionContext context)
    {
        _context = context;
        context.Log("ActionProbeComponent registered");
    }

    public override void OnTechnoUpdate(ref TechnoUpdateCall call)
    {
        var context = _context;
        if (context == null) return;
        const long russian = 140737488355328L;
        const long american = 140737488355329L;
        if (!context.TryGetProperty(call.Subject, OreoProperty.Owner, out var owner))
            return;
        // Disposable Russian tank at cell (4,4): Remove must return 1.
        if (owner == russian
            && context.TryGetProperty(call.Subject, OreoProperty.Cell, out var cell)
            && cell == 0x0002_0000_0004_0004L)
        {
            if (!context.TryAction(OreoAction.Remove, call.Subject, 0, out var removed)
                || removed != 1)
            {
                context.Log($"ActionProbe remove failed result={removed}");
                return;
            }
            context.Log("ActionProbe remove ok");
            return;
        }
        // Only the American test tank (house registration index 1); the
        // utility probe's created Russian object is ignored.
        if (owner != american)
            return;
        // Direct Host modify callback (source/group operands): handle > 0
        // proves the engine accepted the modifier; pay 9 for the observation.
        if (context.TryModify(call.Subject, 39, 0, 0x10000, -1, call.Subject, 0, out var modifyHandle)
            && modifyHandle > 0)
        {
            context.TryAction(OreoAction.AddMoney, american, 9, out _);
        }
        if (!context.TryAction(OreoAction.Log, 0, 12345, out var logged) || logged != 12345)
        {
            context.Log($"ActionProbe log failed result={logged}");
            return;
        }
        long credits1 = 0;
        long credits2 = 0;
        if (!context.TryAction(OreoAction.AddMoney, american, 100, out credits1)
            || !context.TryAction(OreoAction.AddMoney, american, 50, out credits2)
            || credits2 != credits1 + 50)
        {
            context.Log($"ActionProbe add money failed {credits1} -> {credits2}");
            return;
        }
        // AreaGuard (11): Guard (5) can be the tank's current mission, for
        // which the same-mission guard leaves the queued slot at -1.
        if (!context.TryAction(OreoAction.SetMission, call.Subject, 11, out var queued)
            || queued != 11)
        {
            context.Log($"ActionProbe set mission failed result={queued}");
            return;
        }
        long owned = 0;
        long newOwner = 0;
        if (!context.TryAction(OreoAction.SetOwner, call.Subject, russian, out owned)
            || owned != 1
            || !context.TryGetProperty(call.Subject, OreoProperty.Owner, out newOwner)
            || newOwner != russian)
        {
            context.Log($"ActionProbe set owner failed result={owned} owner={newOwner}");
            return;
        }
        // Cell (10, 10): kind bits 48..52 = 2, x << 16 | y.
        const long destination = 0x0002_0000_000A_000A;
        if (!context.TryAction(OreoAction.Teleport, call.Subject, destination, out _))
        {
            context.Log("ActionProbe teleport refused");
            return;
        }
        TeleportConfirmed += 1;
        context.Log("ActionProbe teleport armed cell=10,10");
        context.TryGetProperty(call.Subject, OreoProperty.Health, out var before);
        DamageChecks += 1;
        var damaged = context.TryAction(OreoAction.Damage, call.Subject, 10, out _);
        if (damaged
            && context.TryGetProperty(call.Subject, OreoProperty.Health, out var after)
            && after < before)
        {
            DamageConfirmed += 1;
            context.Log($"ActionProbe damage confirmed {before}->{after}");
            if (!context.TryAction(OreoAction.Heal, call.Subject, 5, out var healed)
                || healed != after + 5)
            {
                context.Log($"ActionProbe heal failed result={healed}");
                return;
            }
            context.Log($"ActionProbe heal confirmed {after}->{healed}");
            if (context.TryAction(OreoAction.Kill, call.Subject, 0, out var killed))
            {
                KillCalls += 1;
                context.Log($"ActionProbe kill ok result={killed}");
            }
        }
        else
        {
            context.Log($"ActionProbe damage not applied before={before} damaged={damaged}");
        }
    }
}

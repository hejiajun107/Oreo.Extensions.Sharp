using Oreo.Extensions;

namespace ActionProbeDemo;

/// <summary>
/// D20 1C engine integration probe. Every mutation below is queued and returns
/// only an accepted receipt (1). The probe reads Health before and after
/// queueing Damage(10) in the same callback and requires both reads to return
/// the same authoritative value (no staged overlay). The queued commands are
/// applied in FIFO order at the safe-point drain: Modify, AddMoney 9+100+50,
/// SetMission 11, SetOwner -> Russians, Teleport (10,10), Damage, Heal, Kill.
/// The disposable Russian tank at (4,4) is removed separately.
/// </summary>
[OreoExtension(Id = "demo.action.probe", Version = "1.0.0", Schema = 1)]
[OreoGlobal]
public partial class ZActionProbeComponent : OreoExtensionBase
{
    private const long Russian = 140737488355328L;
    private const long American = 140737488355329L;
    private const long Destination = 0x0002_0000_000A_000A;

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
        if (!context.TryGetProperty(call.Subject, OreoProperty.Owner, out var owner))
            return;

        // Disposable Russian tank at cell (4,4): Remove must return accepted 1.
        if (owner == Russian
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

        // Only the American test tank (house registration index 1); run the
        // action batch once. UtilityProbe's created Russian object is ignored.
        if (owner != American || KillCalls > 0 || DamageChecks > 0)
            return;

        // Direct Host modify callback (source/group operands): accepted receipt
        // 1 proves the command was queued; pay 9 for observation.
        if (context.TryModify(call.Subject, 39, 0, 0x10000, -1, call.Subject, 0, out var modifyReceipt)
            && modifyReceipt == 1)
        {
            context.TryAction(OreoAction.AddMoney, American, 9, out _);
        }
        if (!context.TryAction(OreoAction.Log, 0, 12345, out var logged) || logged != 12345)
        {
            context.Log($"ActionProbe log failed result={logged}");
            return;
        }
        var acceptedFirst = context.TryAction(OreoAction.AddMoney, American, 100, out var credits1);
        var acceptedSecond = context.TryAction(OreoAction.AddMoney, American, 50, out var credits2);
        if (!acceptedFirst || credits1 != 1 || !acceptedSecond || credits2 != 1)
        {
            context.Log($"ActionProbe add money failed receipts {credits1} -> {credits2}");
            return;
        }
        if (!context.TryAction(OreoAction.SetMission, call.Subject, 11, out var queued) || queued != 1)
        {
            context.Log($"ActionProbe set mission failed receipt={queued}");
            return;
        }
        if (!context.TryAction(OreoAction.SetOwner, call.Subject, Russian, out var owned) || owned != 1)
        {
            context.Log($"ActionProbe set owner failed receipt={owned}");
            return;
        }
        if (!context.TryAction(OreoAction.Teleport, call.Subject, Destination, out var teleported)
            || teleported != 1)
        {
            context.Log("ActionProbe teleport refused");
            return;
        }
        TeleportConfirmed += 1;

        // 1C: Get is always the authoritative current world; queueing Damage
        // returns only accepted (1) and does not stage-subtract Health.
        context.TryGetProperty(call.Subject, OreoProperty.Health, out var before);
        DamageChecks += 1;
        var damaged = context.TryAction(OreoAction.Damage, call.Subject, 10, out var damageReceipt);
        context.TryGetProperty(call.Subject, OreoProperty.Health, out var sameCallback);
        if (!damaged || damageReceipt != 1 || sameCallback != before)
        {
            context.Log($"ActionProbe damage queue failed receipt={damageReceipt} before={before} same={sameCallback}");
            return;
        }
        DamageConfirmed += 1;
        if (!context.TryAction(OreoAction.Heal, call.Subject, 5, out var healReceipt)
            || healReceipt != 1)
        {
            context.Log($"ActionProbe heal failed receipt={healReceipt}");
            return;
        }
        if (!context.TryAction(OreoAction.Kill, call.Subject, 0, out var killed) || killed != 1)
        {
            context.Log($"ActionProbe kill failed receipt={killed}");
            return;
        }
        KillCalls += 1;
        context.Log($"ActionProbe queued batch ok; same-callback health={sameCallback}; awaiting drain");
    }
}

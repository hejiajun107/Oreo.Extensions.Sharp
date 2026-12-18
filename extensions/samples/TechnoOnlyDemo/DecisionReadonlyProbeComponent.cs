using Oreo.Extensions;

namespace TechnoOnlyDemo;

/// <summary>
/// 1C hardening probe: damage decision Hooks 16 (<c>OnTechnoReceiveDamage</c>)
/// and 17 (<c>OnTakeDamage</c>) are read-only for the world. The probe acts on
/// fixture-health-coded tanks: Hook 16 on Health 280 with damage 40 decides
/// 27; Hook 17 on Health 290 with damage 40 decides 29. In both cases it
/// first requires that Get(Health) and Action Log still work, while every Host
/// world write (Set Health/Owner/Mission; Actions Heal/Damage/Remove/Modify/
/// Kill; direct Modify) returns false with an untouched zero receipt. Only
/// when all of those hold does it change <c>call.Damage</c> and
/// <c>call.Handled</c>; otherwise the raw 40 stays unhandled. The Rust
/// real-damage-pipeline test therefore reads the refusal directly from the
/// final Health: 280 - 27 = 253 and 290 - 29 = 261, whereas an accepted/swallowed
/// write or a broken read/log path yields a different settled Health.
/// </summary>
[OreoExtension(Id = "demo.decision.readonly", Version = "1.0.0", Schema = 1)]
[OreoHookBinding(OreoAbi.HookTechnoReceiveDamage, OreoAbi.HookTakeDamage)]
public partial class DecisionReadonlyProbeComponent : OreoExtensionBase
{
    private const long LogSentinel = 4242;
    private const long ReceiveDamageHealth = 280;
    private const long ReceiveDamageDecided = 27;
    private const long TakeDamageHealth = 290;
    private const long TakeDamageDecided = 29;

    private ExtensionContext? _context;

    [SaveField]
    public long DecidedReceiveDamage;

    [SaveField]
    public long DecidedTakeDamage;

    public override void OnRegister(ExtensionContext context)
    {
        _context = context;
    }

    /// <summary>
    /// Returns true only when the authoritative read and Log succeed and all
    /// Host world writes are refused with a zero (untouched) receipt. On true,
    /// <paramref name="decided"/> is written to <paramref name="result"/>.
    /// </summary>
    private static bool CheckReadOnly(ExtensionContext context, ulong subject,
        long expectedHealth, long decided, out long result)
    {
        result = 0;
        if (!context.TryGetProperty(subject, OreoProperty.Health, out var health)
            || health != expectedHealth)
            return false;
        var getAgain = context.TryGetProperty(subject, OreoProperty.Health, out var second)
            && second == expectedHealth;
        var logOk = context.TryAction(OreoAction.Log, 0, LogSentinel, out var logged)
            && logged == LogSentinel;
        var setHealthRefused = !context.TrySetProperty(subject, OreoProperty.Health, 300);
        var setOwnerRefused = !context.TrySetProperty(subject, OreoProperty.Owner, 0x0000_8000_0000_0000L);
        var setMissionRefused = !context.TrySetProperty(subject, OreoProperty.Mission, 5);
        var healRefused = !context.TryAction(OreoAction.Heal, subject, 100, out var healReceipt)
            && healReceipt == 0;
        var damageRefused = !context.TryAction(OreoAction.Damage, subject, 25, out var damageReceipt)
            && damageReceipt == 0;
        var removeRefused = !context.TryAction(OreoAction.Remove, subject, 0, out var removeReceipt)
            && removeReceipt == 0;
        var killRefused = !context.TryAction(OreoAction.Kill, subject, 0, out var killReceipt)
            && killReceipt == 0;
        var modifyActionRefused = !context.TryAction(OreoAction.Modify, subject,
            unchecked((long)0xFFFF_0027_0001_0000UL), out var modifyReceipt) && modifyReceipt == 0;
        var modifyCallbackRefused = !context.TryModify(subject, 39, 0, 0x10000, -1, 0, 0,
            out var modifyHandle) && modifyHandle == 0;
        if (!(getAgain && logOk && setHealthRefused && setOwnerRefused && setMissionRefused
            && healRefused && damageRefused && removeRefused && killRefused
            && modifyActionRefused && modifyCallbackRefused))
            return false;
        result = decided;
        return true;
    }

    public override void OnTechnoReceiveDamage(ref TechnoReceiveDamageCall call)
    {
        var context = _context;
        if (context == null || call.Damage != 40) return;
        if (CheckReadOnly(context, call.Subject, ReceiveDamageHealth, ReceiveDamageDecided,
            out var decided))
        {
            call.Damage = decided;
            call.Handled = true;
            DecidedReceiveDamage += 1;
        }
    }

    public override void OnTakeDamage(ref TakeDamageCall call)
    {
        var context = _context;
        if (context == null || call.Damage != 40) return;
        if (CheckReadOnly(context, call.Subject, TakeDamageHealth, TakeDamageDecided,
            out var decided))
        {
            call.Damage = decided;
            call.Handled = true;
            DecidedTakeDamage += 1;
        }
    }
}

using Oreo.Extensions;

namespace TechnoOnlyDemo;

/// <summary>
/// D19 probe: verifies Hooks 16 (TechnoReceiveDamage) and 17 (TakeDamage)
/// expose the world context to Host Get. For damage==40 on a 250-health
/// subject it reads Health through the Host and returns a decided value, so a
/// working world context changes the decision to 33 / 31.
/// </summary>
[OreoExtension(Id = "demo.damage.decide", Version = "1.0.0", Schema = 1)]
[OreoHookBinding(OreoAbi.HookTechnoReceiveDamage, OreoAbi.HookTakeDamage)]
public partial class DamageDecisionProbeComponent : OreoExtensionBase
{
    private ExtensionContext? _context;

    public override void OnRegister(ExtensionContext context)
    {
        _context = context;
    }

    public override void OnTechnoReceiveDamage(ref TechnoReceiveDamageCall call)
    {
        var context = _context;
        if (context == null || call.Damage != 40) return;
        if  (context.TryGetProperty(call.Subject, OreoProperty.Health, out var health)
            && health == 250)
        {
            call.Damage = 33;
            call.Handled = true;
        }
    }

    public override void OnTakeDamage(ref TakeDamageCall call)
    {
        var context = _context;
        if (context == null || call.Damage != 40) return;
        if (context.TryGetProperty(call.Subject, OreoProperty.Health, out var health)
            && health == 250)
        {
            call.Damage = 31;
            call.Handled = true;
        }
    }
}

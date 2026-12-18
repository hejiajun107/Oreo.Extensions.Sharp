using Oreo.Extensions;

namespace ChainBetaDemo;

/// <summary>
/// D11 sequential-chain probe, second pack's second component (after Beta in
/// the generated per-pack registration order). It continues only the result
/// accumulated by Alpha and Beta: hooks 16/17 map 85 -> 80 and 75 -> 70 when
/// Handled; Hook 22 bumps VelocityZ, replaces PositionZ and Data0 on Beta's
/// proposal; Hook 23 moves the third waypoint's X from 500 to 525 and replaces
/// Param0 on the accepted Kind=3 chain. Hook 6 (D20 1C) reads authoritative
/// Health 250 and queues Heal(+5), which the drain applies after Beta's
/// Set(180), yielding 185.
/// </summary>
[OreoExtension(Id = "demo.chain.gamma", Version = "1.0.0", Schema = 1)]
[OreoHookBinding(
    OreoAbi.HookTechnoUpdate,
    OreoAbi.HookTechnoReceiveDamage,
    OreoAbi.HookTakeDamage,
    OreoAbi.HookProjectileFrame,
    OreoAbi.HookLaunch)]
[OreoGlobal(OreoAbi.HookTechnoUpdate)]
public partial class ChainGammaComponent : OreoExtensionBase
{
    private const long TargetCell = 0x0002_0000_0007_0007L;
    private const long TargetHealth = 250;

    private ExtensionContext? _context;

    public override void OnRegister(ExtensionContext context)
    {
        _context = context;
    }

    public override void OnTechnoUpdate(ref TechnoUpdateCall call)
    {
        var context = _context;
        if (context == null) return;
        if (!context.TryGetProperty(call.Subject, OreoProperty.Health, out var health)
            || health != TargetHealth)
            return;
        if (!context.TryGetProperty(call.Subject, OreoProperty.Cell, out var cell)
            || cell != TargetCell)
            return;
        // 1C: neither Alpha's Set(150) nor Beta's Set(180) is visible yet;
        // the authoritative read is still 250. The Heal(+5) is queued after
        // both sets and drains last (250 -> 150 -> 180 -> 185).
        context.TryAction(OreoAction.Heal, call.Subject, 5, out _);
    }

    public override void OnTechnoReceiveDamage(ref TechnoReceiveDamageCall call)
    {
        if (call.Handled && call.Damage == 85)
        {
            call.Damage = 80;
            call.Handled = true;
        }
    }

    public override void OnTakeDamage(ref TakeDamageCall call)
    {
        if (call.Handled && call.Damage == 75)
        {
            call.Damage = 70;
            call.Handled = true;
        }
    }

    public override void OnProjectileFrame(ref ProjectileFrameCall call)
    {
        if (!call.Handled || (call.Flags & 4) == 0) return;
        call.VelocityZ += 1 << 16;
        call.PositionZ = 555;
        call.Data0 = 0x5678UL;
        call.Handled = true;
    }

    public override void OnLaunch(ref LaunchCall call)
    {
        var points = call.Points;
        if (!call.Handled || call.Kind != 3 || call.Param1 != 33 || points == null) return;
        points[4] += 25;
        call.Param0 = 12;
        call.Handled = true;
    }
}

using Oreo.Extensions;

namespace ChainBetaDemo;

/// <summary>
/// D11 sequential-chain probe, second pack's first component (Pack.ChainB /
/// Pack.CoreClr.ChainB). It only continues a result that an earlier pack
/// already handled: it never starts from the raw payload and never clears an
/// earlier decision.
///
/// Hook 6 (D20 1C): reads authoritative Health 250 and queues Set(Health, 180).
/// Hooks 16/17: 90 -> 85 (Hook 16) and 80 -> 75 (Hook 17) only when the
/// incoming accumulated call is already Handled. Hook 22: adds SET_POSITION
/// to Alpha's SET_VELOCITY proposal, bumps VelocityY by 1.0, replaces
/// PositionX, sets Data1 and keeps every other accumulated field. Hook 23:
/// raises Speed by 0.5, sets Param1=33 and moves the second waypoint's X from
/// 400 to 450 while keeping Alpha's Kind/PointCount/Param0/other points.
/// </summary>
[OreoExtension(Id = "demo.chain.beta", Version = "1.0.0", Schema = 1)]
[OreoHookBinding(
    OreoAbi.HookTechnoUpdate,
    OreoAbi.HookTechnoReceiveDamage,
    OreoAbi.HookTakeDamage,
    OreoAbi.HookProjectileFrame,
    OreoAbi.HookLaunch)]
[OreoGlobal(OreoAbi.HookTechnoUpdate)]
public partial class ChainBetaComponent : OreoExtensionBase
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
        // 1C: Alpha's queued Set(150) is not visible here; the authoritative
        // read is still 250. Only that observation queues the later write.
        context.TrySetProperty(call.Subject, OreoProperty.Health, 180);
    }

    public override void OnTechnoReceiveDamage(ref TechnoReceiveDamageCall call)
    {
        if (call.Handled && call.Damage == 90)
        {
            call.Damage = 85;
            call.Handled = true;
        }
    }

    public override void OnTakeDamage(ref TakeDamageCall call)
    {
        if (call.Handled && call.Damage == 80)
        {
            call.Damage = 75;
            call.Handled = true;
        }
    }

    public override void OnProjectileFrame(ref ProjectileFrameCall call)
    {
        if (!call.Handled || call.Flags != 2) return;
        call.Flags |= 4; // keep SET_VELOCITY, add SET_POSITION
        call.VelocityY += 1 << 16;
        call.PositionX = 444;
        call.Data1 = 0xBEEFUL;
        call.Handled = true;
    }

    public override void OnLaunch(ref LaunchCall call)
    {
        var points = call.Points;
        if (!call.Handled || call.Kind != 3 || points == null) return;
        call.Speed += 32768;
        call.Param1 = 33;
        points[3] += 50;
        call.Handled = true;
    }
}

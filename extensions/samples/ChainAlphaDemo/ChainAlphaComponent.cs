using Oreo.Extensions;

namespace ChainAlphaDemo;

/// <summary>
/// D11 sequential-chain probe, first pack (Pack.ChainA / Pack.CoreClr.ChainA).
///
/// Notification/write ordering (Hook 6, D20 1C): for the Russian MTNK at cell
/// (7,7) with authoritative Health 250, reads are authoritative (never an
/// overlay), then queues Set(Health, 150) followed by AddMoney(+11) for the
/// tank owner. Beta and Gamma in the second pack run after these calls but
/// still see the pre-drain world value 250. At the safe-point drain the FIFO
/// order is Alpha Set 150 -> Alpha AddMoney +11 -> Beta Set 180 -> Gamma Heal
/// +5, leaving Health 185 and credits +11.
///
/// Decision hooks: Alpha starts the accumulated result (it only proposes when
/// earlier packs did not handle). Hooks 16/17 map 100 -> 90/80 and 70 -> 60/50
/// and set Handled; the later pack continues from these values. Hooks 22/23
/// propose whole structures for Elapsed 11/12 and Source 101/102 (other values
/// and the probe's default payloads are left untouched).
/// </summary>
[OreoExtension(Id = "demo.chain.alpha", Version = "1.0.0", Schema = 1)]
[OreoHookBinding(
    OreoAbi.HookTechnoUpdate,
    OreoAbi.HookTechnoReceiveDamage,
    OreoAbi.HookTakeDamage,
    OreoAbi.HookProjectileFrame,
    OreoAbi.HookLaunch)]
[OreoGlobal(OreoAbi.HookTechnoUpdate)]
public partial class ChainAlphaComponent : OreoExtensionBase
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
        if (!context.TryGetProperty(call.Subject, OreoProperty.Owner, out var owner))
            return;
        // 1C: both writes are queued for the safe-point drain; the same
        // callback (and the next pack) still reads the authoritative 250.
        if (context.TrySetProperty(call.Subject, OreoProperty.Health, 150))
            context.TryAction(OreoAction.AddMoney, (ulong)owner, 11, out _);
    }

    public override void OnTechnoReceiveDamage(ref TechnoReceiveDamageCall call)
    {
        if (call.Damage == 100)
        {
            call.Damage = 90;
            call.Handled = true;
        }
        else if (call.Damage == 70)
        {
            call.Damage = 60;
            call.Handled = true;
        }
    }

    public override void OnTakeDamage(ref TakeDamageCall call)
    {
        if (call.Damage == 100)
        {
            call.Damage = 80;
            call.Handled = true;
        }
        else if (call.Damage == 70)
        {
            call.Damage = 50;
            call.Handled = true;
        }
    }

    public override void OnProjectileFrame(ref ProjectileFrameCall call)
    {
        if (call.Handled) return;
        if (call.Elapsed == 11)
        {
            call.Flags = 2; // SET_VELOCITY
            call.VelocityX = 3 << 16;
            call.VelocityY = 4 << 16;
            call.VelocityZ = 5 << 16;
            call.PositionX = 111;
            call.PositionY = 222;
            call.PositionZ = 333;
            call.Data0 = 0x1234UL;
            call.Data1 = 0UL;
            call.Handled = true;
        }
        else if (call.Elapsed == 12)
        {
            call.Flags = 1; // DETONATE
            call.VelocityX = 7 << 16;
            call.VelocityY = 8 << 16;
            call.VelocityZ = 9 << 16;
            call.PositionX = 10;
            call.PositionY = 20;
            call.PositionZ = 30;
            call.Data0 = 0xAAUL;
            call.Data1 = 0xBBUL;
            call.Handled = true;
        }
    }

    public override void OnLaunch(ref LaunchCall call)
    {
        if (call.Handled) return;
        if (call.Source == 101)
        {
            call.Kind = 3; // waypoints
            call.PointCount = 2;
            call.Speed = 65536;
            call.Param0 = 11;
            call.Param1 = 22;
            var points = new long[48];
            points[0] = 100;
            points[1] = 200;
            points[2] = 300;
            points[3] = 400;
            points[4] = 500;
            points[5] = 600;
            call.Points = points;
            call.Handled = true;
        }
        else if (call.Source == 102)
        {
            call.Kind = 1;
            call.PointCount = 1;
            call.Speed = 0;
            call.Param0 = 7;
            call.Param1 = 8;
            var points = new long[48];
            points[0] = 9;
            points[1] = 10;
            points[2] = 11;
            call.Points = points;
            call.Handled = true;
        }
    }
}

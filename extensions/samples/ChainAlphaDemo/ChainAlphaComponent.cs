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
///
/// D8 Launch payload probes (Hook 23, all keyed on values the legacy probes
/// never send):
/// - Source 104: echoes the appended ProjectileSpec-aligned payload fields
///   (Data0/Data1/Flags/OriginX/Y/Z) plus the v0 fields into a four-point
///   Bezier proposal that Beta/Gamma do not chain.
/// - Flags == ABSOLUTE_ORIGIN (1) with Data0 == Data1 == 0: a real flying
///   bullet's Launch payload. Alpha proposes a two-point Waypoints path from
///   the reported launch position to launch + (-512, 0, 256) leptons (west
///   and up, away from the arena's eastern target) at 200 leptons/frame;
///   Beta/Gamma chain it like Source 101.
/// - Data0 with the 0xD8BAD000... magic prefix: deliberately invalid
///   proposals (short/empty/null Points, unknown Kind, Spiral without a
///   period, Parabola with two points, negative PointCount, and a raw
///   PointCount 17 that must be clamped to 16) used by the D8 checks below.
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
    // D8 invalid-proposal probe selector: high bits never occur in real
    // module data (a native real bullet reports Data0 == 0) or in the legacy
    // probes (data zero).
    private const ulong InvalidMagic = 0xD8BA_D000_0000_0000UL;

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
        else if (call.Source == 104)
        {
            // D8 echo: every appended payload field becomes part of the
            // proposal. Speed carries Data0's bits, Param0 Data1's bits,
            // Param1 Flags; the points carry origin, target/cell/source, the
            // three rules indexes, subject and the data high halves.
            call.Kind = 0; // Bezier: Beta/Gamma only chain Kind == 3 waypoints.
            call.PointCount = 4;
            call.Speed = unchecked((long)call.Data0);
            call.Param0 = unchecked((long)call.Data1);
            call.Param1 = call.Flags;
            var points = new long[48];
            points[0] = call.OriginX;
            points[1] = call.OriginY;
            points[2] = call.OriginZ;
            points[3] = unchecked((long)call.Target);
            points[4] = unchecked((long)call.Cell);
            points[5] = unchecked((long)call.Source);
            points[6] = call.WeaponIndex;
            points[7] = call.WarheadIndex;
            points[8] = call.ProjectileTypeIndex;
            points[9] = unchecked((long)call.Subject);
            points[10] = unchecked((long)(call.Data0 >> 32));
            points[11] = unchecked((long)(call.Data1 >> 32));
            call.Points = points;
            call.Handled = true;
        }
        else if (call.Flags == OreoAbi.LaunchFlagAbsoluteOrigin && call.Data0 == 0UL && call.Data1 == 0UL)
        {
            // D8 real flying bullet: Data0/Data1 are the bullet's module
            // data (zero: this bullet has none), Flags is ABSOLUTE_ORIGIN and
            // OriginX/Y/Z is the launch position in leptons. A two-point
            // Waypoints path from the launch position to launch + (-512, 0,
            // 256) leptons (west and up), at 200 leptons/frame.
            call.Kind = 3; // waypoints
            call.PointCount = 2;
            call.Speed = 200L * 65536L;
            call.Param0 = 0;
            call.Param1 = 0;
            var points = new long[48];
            points[0] = call.OriginX;
            points[1] = call.OriginY;
            points[2] = call.OriginZ;
            points[3] = (long)call.OriginX - 512L;
            points[4] = call.OriginY;
            points[5] = (long)call.OriginZ + 256L;
            call.Points = points;
            call.Handled = true;
        }
        else if (call.Data0 == (InvalidMagic | 1UL))
        {
            // Short Points: two points need six coordinates, only three given.
            call.Kind = 3;
            call.PointCount = 2;
            call.Speed = 65536;
            call.Points = new long[] { 1, 2, 3 };
            call.Handled = true;
        }
        else if (call.Data0 == (InvalidMagic | 2UL))
        {
            // Empty Points array.
            call.Kind = 3;
            call.PointCount = 1;
            call.Speed = 65536;
            call.Points = new long[0];
            call.Handled = true;
        }
        else if (call.Data0 == (InvalidMagic | 3UL))
        {
            // Null Points from the first handler: there are no earlier
            // accumulated coordinates to keep.
            call.Kind = 3;
            call.PointCount = 2;
            call.Speed = 65536;
            call.Points = null;
            call.Handled = true;
        }
        else if (call.Data0 == (InvalidMagic | 4UL))
        {
            // Unknown PathKind 9.
            call.Kind = 9;
            call.PointCount = 1;
            call.Speed = 65536;
            call.Points = new long[] { 1, 2, 3 };
            call.Handled = true;
        }
        else if (call.Data0 == (InvalidMagic | 5UL))
        {
            // Spiral with no rotation period.
            call.Kind = 2;
            call.PointCount = 1;
            call.Speed = 65536;
            call.Param0 = 64;
            call.Param1 = 0;
            call.Points = new long[] { 1, 2, 3 };
            call.Handled = true;
        }
        else if (call.Data0 == (InvalidMagic | 6UL))
        {
            // Parabola with two points (it takes exactly one).
            call.Kind = 1;
            call.PointCount = 2;
            call.Speed = 65536;
            call.Param0 = 100;
            call.Points = new long[] { 1, 2, 3, 4, 5, 6 };
            call.Handled = true;
        }
        else if (call.Data0 == (InvalidMagic | 7UL))
        {
            // Negative PointCount: clamps to zero points, which is no path.
            call.Kind = 3;
            call.PointCount = -1;
            call.Speed = 65536;
            call.Points = new long[] { 1, 2, 3 };
            call.Handled = true;
        }
        else if (call.Data0 == (InvalidMagic | 8UL))
        {
            // Raw PointCount 17 with all 48 coordinates: the generator
            // clamps the written count to 16, so the result is a consistent
            // 16-point Bezier (Beta/Gamma decline because Kind != 3).
            call.Kind = 0;
            call.PointCount = 17;
            call.Speed = 65536;
            var points = new long[48];
            for (var i = 0; i < 48; i++) points[i] = i + 1;
            call.Points = points;
            call.Handled = true;
        }
    }
}

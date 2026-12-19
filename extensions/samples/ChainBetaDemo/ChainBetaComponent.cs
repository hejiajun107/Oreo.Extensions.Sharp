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
///
/// M1 same-pack handled-latch probe (opaque Subject 0xBAD0_0000_0000_0001,
/// never a real object id): Beta is the first component (C1) of this pack and
/// handles a raw payload under that subject, then Gamma (C2, same pack)
/// clears its own copy of Handled. The generated pack dispatch must keep the
/// handled decision. Triggers: Hook 16/17 Damage 50 -> 41; Hook 22 Elapsed
/// 50 raw proposal (Flags 2, velocity (10,11,12), position (7,8,9), data
/// (0xD22,0xD23)); Hook 23 Source 150 raw one-waypoint path (11,22,33) at
/// speed 65536. With a prior pack (Alpha) handling 100/11/Source 101, Beta
/// chains as usual and Gamma clears instead of continuing.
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
    /// <summary>Opaque subject used by the M1 same-pack handled-latch probe.</summary>
    internal const ulong SamePackClearSubject = 0xBAD0_0000_0000_0001UL;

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
        // M1: C1 handles a raw damage 50 under the probe subject; Gamma (C2)
        // then clears Handled. 85 (prior Alpha handled 100 -> 90) and 41
        // (raw 50) must both survive Gamma's clear.
        if (call.Subject == SamePackClearSubject && call.Damage == 50)
        {
            call.Damage = 41;
            call.Handled = true;
            return;
        }
        if (call.Handled && call.Damage == 90)
        {
            call.Damage = 85;
            call.Handled = true;
        }
    }

    public override void OnTakeDamage(ref TakeDamageCall call)
    {
        if (call.Subject == SamePackClearSubject && call.Damage == 50)
        {
            call.Damage = 41;
            call.Handled = true;
            return;
        }
        if (call.Handled && call.Damage == 80)
        {
            call.Damage = 75;
            call.Handled = true;
        }
    }

    public override void OnProjectileFrame(ref ProjectileFrameCall call)
    {
        if (!call.Handled && call.Subject == SamePackClearSubject && call.Elapsed == 50)
        {
            call.Flags = 2; // SET_VELOCITY, then Gamma clears Handled
            call.VelocityX = 10 << 16;
            call.VelocityY = 11 << 16;
            call.VelocityZ = 12 << 16;
            call.PositionX = 7;
            call.PositionY = 8;
            call.PositionZ = 9;
            call.Data0 = 0xD22UL;
            call.Data1 = 0xD23UL;
            call.Handled = true;
            return;
        }
        if (!call.Handled || call.Flags != 2) return;
        call.Flags |= 4; // keep SET_VELOCITY, add SET_POSITION
        call.VelocityY += 1 << 16;
        call.PositionX = 444;
        call.Data1 = 0xBEEFUL;
        call.Handled = true;
    }

    public override void OnLaunch(ref LaunchCall call)
    {
        // M2 same-pack points retention: under the opaque probe subject Beta
        // (C1) supplies the points and handles; Gamma (C2) either clears
        // Handled and sets Points=null (Source 160: the generator must restore
        // Beta's accumulated array) or keeps the array and only changes Speed
        // (Source 161). These sources are not handled by Alpha.
        if (!call.Handled && call.Subject == SamePackClearSubject
            && (call.Source == 160 || call.Source == 161))
        {
            call.Kind = 3; // waypoints
            call.PointCount = call.Source == 160 ? 1 : 2;
            call.Speed = 65536;
            call.Param0 = 0;
            call.Param1 = 0;
            var retained = new long[48];
            retained[0] = 11;
            retained[1] = 22;
            retained[2] = 33;
            if (call.Source == 161)
            {
                retained[3] = 44;
                retained[4] = 55;
                retained[5] = 66;
            }
            call.Points = retained;
            call.Handled = true;
            return;
        }
        if (!call.Handled && call.Subject == SamePackClearSubject && call.Source == 150)
        {
            // Raw launch under the probe subject: one waypoint at (11,22,33)
            // at 1 lepton/frame; Gamma clears Handled afterwards.
            call.Kind = 3; // waypoints
            call.PointCount = 1;
            call.Speed = 65536;
            call.Param0 = 0;
            call.Param1 = 0;
            var rawPoints = new long[48];
            rawPoints[0] = 11;
            rawPoints[1] = 22;
            rawPoints[2] = 33;
            call.Points = rawPoints;
            call.Handled = true;
            return;
        }
        var points = call.Points;
        if (!call.Handled || call.Kind != 3 || points == null) return;
        call.Speed += 32768;
        call.Param1 = 33;
        points[3] += 50;
        call.Handled = true;
    }
}

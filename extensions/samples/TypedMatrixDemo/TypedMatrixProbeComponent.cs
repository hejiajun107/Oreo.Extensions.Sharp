using System;
using Oreo.Extensions;

namespace TypedMatrixDemo;

/// <summary>
/// Round 48 typed-action matrix. Every verb is invoked through the strongly
/// typed facade (Techno properties/verbs and House/context verbs), and the Rust
/// test asserts the final world effects:
///   main American MTNK (8,16): Health = 280, typed Damage(8), typed Heal(10)
///     -> committed Health 282 and Mission AreaGuard verified next tick, then
///     typed FireWeapon(0) damages the attack target, typed Modify/AttachAnim/
///     PlayAnimation/AllowType/LaunchSuperWeapon/DetonateWarhead/Variables/
///     CreateObject are queued, and typed Kill removes the main tank on tick 2;
///   Russian MTNK (4,4): typed Kill removes it; (7,7): typed Remove removes it;
///   Russian MTNK (6,6): typed ConvertTo(ObjectType.FromIndex(1)) -> HTNK;
///   American MTNK (2,2): typed Teleport(MapCell.At(10,10)) lands at (10,10);
///   Russian MTNK (12,12): typed context.DetonateWarhead at its cell damages it;
///   Russian MTNK at (5,5) is created by typed context.CreateObject.
/// Teleport arms the native chrono-warp piggyback at drain; the tank lands
/// only after the warp timeline, so the Rust test continues real frames until
/// the typed destination cell is reached (TeleLanded readback also observes it).
/// </summary>
[OreoExtension(Id = "demo.typed.matrix", Version = "1.0.0", Schema = 1)]
[OreoHookBinding(OreoAbi.HookTechnoUpdate)]
[OreoGlobal(OreoAbi.HookTechnoUpdate)]
public partial class TypedMatrixProbeComponent : OreoExtensionBase
{
    private ExtensionContext? _context;

    [SaveField]
    public long Stage;

    [SaveField]
    public long MainSubject;

    [SaveField]
    public long TeleSubject;

    [SaveField]
    public long ConvertSubject;

    [SaveField]
    public long BeforeConvertHash;

    [SaveField]
    public long ConvertQueued;

    [SaveField]
    public long ConvertVerified;

    [SaveField]
    public long KillQueued;

    [SaveField]
    public long RemoveQueued;

    [SaveField]
    public long DetQueued;

    [SaveField]
    public long TeleQueued;

    [SaveField]
    public long TeleLanded;

    [SaveField]
    public long Verified;

    public override void OnRegister(ExtensionContext context)
    {
        _context = context;
    }

    public override void OnTechnoUpdate(ref TechnoUpdateCall call)
    {
        var context = _context;
        if (context == null) return;
        var subject = call.Subject;
        var tank = context.Techno(subject);

        if (Stage == 0
            && tank.Owner == context.Houses[1]
            && tank.Cell == MapCell.At(8, 16)
            && tank.Health == 300)
        {
            MainSubject = unchecked((long)subject);
            tank.Health = 280;
            tank.Damage(8);
            tank.Heal(10);
            tank.Mission = MissionType.AreaGuard;
            tank.FireWeapon(0);
            tank.Modify(ModifierStat.FirepowerMultiplier, ModifierOp.Add, 0x10000, frames: -1);
            tank.AttachAnimation(AnimType.FromIndex(0));
            tank.PlayAnimation(AnimType.FromIndex(0));
            context.Houses[0].AllowType(ObjectType.FromIndex(0));
            context.Houses[0].LaunchSuperWeapon(0);
            context.DetonateWarhead(MapCell.At(12, 12), 5);
            context.Variables[1] = 42;
            context.CreateObject(MapCell.At(5, 5), ObjectType.FromIndex(0), context.Houses[0]);
            Stage = 1;
            return;
        }

        if (Stage == 1 && unchecked((ulong)MainSubject) == subject)
        {
            // Gate Kill on the committed typed readbacks: if Health or Mission
            // is wrong, abort and leave the main tank alive so the Rust test's
            // removal assertion fails loudly.
            if (tank.Health != 282 || tank.Mission != MissionType.AreaGuard)
                return;
            Verified = 1;
            tank.Kill();
            Stage = 2;
            return;
        }

        if (ConvertQueued == 0
            && tank.Owner == context.Houses[0]
            && tank.Cell == MapCell.At(6, 6))
        {
            ConvertSubject = unchecked((long)subject);
            BeforeConvertHash = unchecked((long)tank.TypeNameHash);
            tank.ConvertTo(ObjectType.FromIndex(1));
            ConvertQueued = 1;
            return;
        }
        if (ConvertQueued == 1
            && ConvertVerified == 0
            && unchecked((ulong)ConvertSubject) == subject)
        {
            if (unchecked((long)tank.TypeNameHash) != BeforeConvertHash)
                ConvertVerified = 1;
            return;
        }

        if (KillQueued == 0
            && tank.Owner == context.Houses[0]
            && tank.Cell == MapCell.At(4, 4))
        {
            KillQueued = 1;
            tank.Kill();
            return;
        }

        if (RemoveQueued == 0
            && tank.Owner == context.Houses[0]
            && tank.Cell == MapCell.At(7, 7))
        {
            RemoveQueued = 1;
            tank.Remove();
            return;
        }

        if (TeleQueued == 0
            && tank.Owner == context.Houses[1]
            && tank.Cell == MapCell.At(2, 2))
        {
            TeleSubject = unchecked((long)subject);
            TeleQueued = 1;
            tank.Teleport(MapCell.At(10, 10));
            return;
        }
        if (TeleQueued == 1
            && TeleLanded == 0
            && unchecked((ulong)TeleSubject) == subject)
        {
            if (tank.Cell == MapCell.At(10, 10))
                TeleLanded = 1;
        }
    }
}

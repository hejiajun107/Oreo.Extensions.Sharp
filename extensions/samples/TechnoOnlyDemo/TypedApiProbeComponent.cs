using System;
using Oreo.Extensions;

namespace TechnoOnlyDemo;

/// <summary>
/// Round 46 probe for the idiomatic C# SDK facade: properties for state and
/// verb methods for actions. It runs on the American tank at cell (11,11):
/// Phase 0 first checks that invalid typed assignments are rejected (unbound
/// House -> ArgumentException, MissionType.None -> ArgumentOutOfRangeException),
/// then queues state writes and actions; Phase 1 verifies the committed values
/// through typed getters (health/owner/mission/rank/ammo/credits) plus the
/// same-callback authoritative reads, then queues typed Remove. The Rust test
/// proves the phases succeeded by asserting
/// the original tank is removed, typed CreateObject produced one Russian tank,
/// credits increased by 77, and stock variable 1 was set. Teleport is queued
/// through the typed MapCell API in Phase 0 (this minimal arena fixture has no
/// locomotor rules for the drain's chrono warp, so the test does not assert a
/// final cell change). Typed Damage is deliberately not part of this smoke
/// test because the minimal fixture's warhead damage settlement is a separate
/// engine-rules concern; raw Damage is covered by ActionProbe tests.
/// </summary>
[OreoExtension(Id = "demo.typed.api", Version = "1.0.0", Schema = 1)]
[OreoHookBinding(OreoAbi.HookTechnoUpdate)]
[OreoGlobal(OreoAbi.HookTechnoUpdate)]
public partial class TypedApiProbeComponent : OreoExtensionBase
{
    private const int MarkerHealth = 222;

    private ExtensionContext? _context;

    [SaveField]
    public long Phase;

    [SaveField]
    public long TrackedSubject;

    [SaveField]
    public long BeforeHealth;

    [SaveField]
    public long BeforeCredits;

    [SaveField]
    public long SameCallbackHealth;

    [SaveField]
    public long SameCallbackCredits;

    [SaveField]
    public long CommittedHealth;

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

        if (Phase == 0)
        {
            var tank = context.Techno(call.Subject);
            if (tank.Owner != context.Houses[1] || tank.Cell != MapCell.At(11, 11))
                return;
            if (tank.Health != MarkerHealth)
                return;
            bool invalidOwnerRejected = false;
            try
            {
                tank.Owner = default;
            }
            catch (ArgumentException)
            {
                invalidOwnerRejected = true;
            }
            bool invalidMissionRejected = false;
            try
            {
                tank.Mission = MissionType.None;
            }
            catch (ArgumentOutOfRangeException)
            {
                invalidMissionRejected = true;
            }
            if (!invalidOwnerRejected || !invalidMissionRejected)
                return;
            TrackedSubject = unchecked((long)call.Subject);
            BeforeHealth = tank.Health;
            BeforeCredits = context.Houses[1].Credits;

            // State through properties; actions through verbs. Everything is
            // queued (1C): the same-callback reads below must still be old.
            tank.Health = 200;
            tank.Owner = context.Houses[0];
            tank.Mission = MissionType.AreaGuard;
            tank.Teleport(MapCell.At(10, 10));
            tank.Rank = VeterancyRank.Veteran;
            // Initial max is 20; the queued clamp to 5 is visible next tick
            // (the idle unit may reload a round before the probe reads it).
            tank.Ammo = 5;
            tank.Heal(10);
            SameCallbackHealth = tank.Health;
            tank.Modify(ModifierStat.FirepowerMultiplier, ModifierOp.Add, 0x10000, frames: -1);
            context.Houses[1].AddMoney(77);
            SameCallbackCredits = context.Houses[1].Credits;
            context.Variables[1] = 42;
            context.Houses[0].AllowType(ObjectType.FromIndex(0));
            context.CreateObject(MapCell.At(5, 5), ObjectType.FromIndex(0), context.Houses[0]);
            Phase = 1;
            return;
        }

        if (call.Subject != unchecked((ulong)TrackedSubject))
            return;

        if (Phase == 1)
        {
            var tracked = context.Techno(call.Subject);
            CommittedHealth = tracked.Health;
            if (tracked.Owner != context.Houses[0]
                || tracked.Mission != MissionType.AreaGuard
                || tracked.Rank != VeterancyRank.Veteran
                || tracked.Ammo >= 20
                || tracked.Health != 210
                || SameCallbackHealth != BeforeHealth
                || SameCallbackCredits != BeforeCredits
                || context.Houses[1].Credits != BeforeCredits + 77)
                return;
            Verified = 1;
            tracked.Remove();
            Phase = 2;
        }
    }

}

// RFC 0002 R27/G13 normal-consumer compile probe.
// This file intentionally imports ONLY Oreo.Extensions (the normal mod surface):
// no Oreo.Extensions.Bindings / Operations using or qualified name, no host,
// no static proxy. All generated handles/props/methods must be directly usable.
using Oreo.Extensions;

namespace DomainHandleApiTests;

internal static class ConsumerCompileProbe
{
    /// <summary>Compiles only if generated members are discoverable directly on the primary handles.</summary>
    internal static void Exercise(Techno tank, House house)
    {
        // Generated read-only live properties directly on the primary handles.
        int health = tank.Health;
        long creditsRead = house.Credits;

        // Generated typed-receipt instance operations: no host/port/proxy argument.
        var heal = tank.Heal(50);
        var money = house.AddMoney(100);
        var damage = tank.Damage(10);
        var kill = tank.Kill();
        var remove = tank.Remove();
        var fire = tank.FireWeapon();
        var teleport = tank.Teleport(MapCell.At(3, 4));
        var convert = tank.ConvertTo(ObjectType.FromIndex(1));
        var play = tank.PlayAnimation(AnimType.FromIndex(0));
        var attach = tank.AttachAnimation(AnimType.FromIndex(1));
        var modify = tank.Modify(ModifierStat.FirepowerMultiplier, ModifierOp.Add, 65536, frames: -1, group: 0);
        var launch = house.LaunchSuperWeapon(0);
        var allow = house.AllowType(ObjectType.FromIndex(0));

        // Semantic enum call, no explicit host/port/proxy argument.
        var mission = tank.SetMission(MissionType.AreaGuard);

        // Primary semantic House handle overload, using only Oreo.Extensions.
        var owner = tank.SetOwner(house);

        // Generated replicated command on the primary House handle (AcceptedTentative receipt).
        var grant = house.GrantCredits(100);

        _ = health + creditsRead;
        _ = heal.Kind;
        _ = money.Kind;
        _ = damage.Kind;
        _ = kill.Kind;
        _ = remove.Kind;
        _ = fire.Kind;
        _ = teleport.Kind;
        _ = convert.Kind;
        _ = play.Kind;
        _ = attach.Kind;
        _ = modify.Kind;
        _ = launch.Kind;
        _ = allow.Kind;
        _ = mission.Kind;
        _ = owner.Kind;
        _ = grant.Kind;

        // R28/G14 semantic enums on the primary handles with only `using Oreo.Extensions;`:
        // no raw byte/int/long in these mod-facing members.
        MissionType currentMission = tank.Mission;
        tank.Mission = MissionType.Guard;
        VeterancyRank rank = tank.Rank;
        tank.Rank = VeterancyRank.Elite;
        tank.Modify(ModifierStat.FirepowerMultiplier, ModifierOp.Multiply, 2, frames: 10, group: 0);

        // Generated point-in-time records expose the same shared semantic enums.
        var record = default(Oreo.Extensions.Bindings.TechnoRecord);
        MissionType recordMission = record.Mission;
        VeterancyRank recordRank = record.Rank;
        _ = currentMission;
        _ = rank;
        _ = recordMission;
        _ = recordRank;
    }
}

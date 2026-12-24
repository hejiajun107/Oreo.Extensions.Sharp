// RFC 0002 R27/G13 normal-consumer compile probe.
// This file intentionally imports ONLY Oreo.Extensions (the normal mod surface):
// no Oreo.Extensions.Bindings / Operations using, no host, no static proxy.
using Oreo.Extensions;

namespace DomainHandleApiTests;

internal static class ConsumerCompileProbe
{
    /// <summary>Compiles only if the generated operations are discoverable directly on the primary handles.</summary>
    internal static void Exercise(Techno tank, House house)
    {
        // Semantic enum call, no explicit host/port/proxy argument.
        Oreo.Extensions.Bindings.Operations.SetMissionOpReceipt mission = tank.SetMission(MissionType.AreaGuard);

        // Primary semantic House handle overload, using only Oreo.Extensions.
        Oreo.Extensions.Bindings.Operations.SetOwnerOpReceipt owner = tank.SetOwner(house);

        // Generated replicated command on the primary House handle (AcceptedTentative receipt).
        Oreo.Extensions.Bindings.Operations.GrantCreditsOpReceipt credits = house.GrantCredits(100);

        // Generated reads and generated operations live on the same primary handles.
        _ = tank.Health;
        _ = house.Credits;
        _ = Oreo.Extensions.Bindings.Operations.SetMissionOpReceipt.IsQueuedOnly;
        _ = owner.Kind;
        _ = Oreo.Extensions.Bindings.Operations.GrantCreditsOpReceipt.IsTentative;
    }
}

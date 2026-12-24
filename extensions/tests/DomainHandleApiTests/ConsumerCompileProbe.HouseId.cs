// RFC 0002 R28/G14 normal-consumer compile probe for the generated HouseId overload.
using Oreo.Extensions;
using Bindings = Oreo.Extensions.Bindings;

namespace DomainHandleApiTests;

internal static class ConsumerCompileProbeHouseId
{
    /// <summary>Compiles only if the generated SetOwner overload accepts the generated semantic HouseId type.</summary>
    internal static void Exercise(Techno tank, Bindings.HouseId owner)
    {
        Bindings.Operations.SetOwnerOpReceipt receipt = tank.SetOwner(owner);
        _ = receipt.Kind;
    }
}

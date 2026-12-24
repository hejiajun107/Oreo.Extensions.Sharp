using System;

namespace Oreo.Extensions;

/// <summary>
/// Handwritten ambient host accessor for generated primary-handle operations
/// (RFC 0002 R27/G13). The generated extension methods emitted into
/// <c>Oreo.Extensions</c> never accept a host, port or proxy argument: they ask
/// this accessor for the live <see cref="ExtensionContext"/> of the current
/// read/operation scope.
/// </summary>
/// <remarks>
/// Resolution is shared with the single read-model provider
/// (<see cref="HostReadModelRouter.ResolveOperationContext"/>): the innermost
/// live <see cref="ReadModelBridgeScope"/> wins (so nested runtimes/hooks route
/// to their own host), otherwise exactly one active runtime resolves. An
/// unbound, released, host-less or out-of-order disposed scope fails closed
/// (null) and never falls through to another runtime; zero or multiple active
/// runtimes without a scope are ambiguous and also resolve to null. Generated
/// operations translate null into a typed <c>Unavailable</c> refusal without
/// invoking any host callback.
/// </remarks>
internal static class DomainOperationRuntime
{
    /// <summary>The live context for an ambient operation, or null when resolution fails closed.</summary>
    internal static ExtensionContext? ResolveContext() => HostReadModelRouter.Instance.ResolveOperationContext();
}

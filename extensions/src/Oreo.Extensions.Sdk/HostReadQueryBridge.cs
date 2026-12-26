using System;
using System.Globalization;
using Oreo.Extensions.Bindings;
using Oreo.Extensions.Bindings.Operations;

namespace Oreo.Extensions;

/// <summary>
/// Production handwritten host for generated OperationModel <c>ReadQuery</c>
/// operations (RFC 0002 R27/G13). The generated typed proxy
/// <see cref="ReadQueryProxy"/> performs the mechanical argument guards and
/// builds the typed request; this bridge evaluates the query against the live
/// engine through the existing generic full-surface Custom-accessor read path
/// (the same <c>ReadSourceFamily.Custom</c> route used by
/// <c>World.Global().CanEnterTransport</c>). No new native ABI entry, engine
/// change or per-feature hook is involved.
/// </summary>
/// <remarks>
/// <para>
/// <b>CanEnter evaluation.</b> The bridge first asks the engine entity store
/// whether both stable handles denote live objects
/// (<c>World.EntityStoreContains</c>, itself a generated full-surface read).
/// Only when both are present does it call the generated
/// <c>World.CanEnterTransport</c> relation; that generated member encodes the
/// two netstring arguments and routes through
/// <c>ReadSourceFamily.Custom</c> accessor <c>can_enter_transport</c>. The
/// relation is a pure read and is never cached.
/// </para>
/// <para>
/// <b>Typed outcome.</b> <list type="bullet">
/// <item><description><see cref="OperationStatus.Ok"/>: both handles are live
/// and the engine returned a definite bool. <c>Value == true</c> means the
/// passenger may enter; <c>Value == false</c> is a legitimate negative answer
/// (non-carrier, wrong type/owner/alliance, already inside, dead/dying,
/// capacity or <c>CanLoad</c> refusal, etc.).</description></item>
/// <item><description><see cref="OperationStatus.InvalidArgument"/>: a
/// handle is zero, or a nonzero handle is not present in the live engine
/// entity store (never existed or already destroyed/gone). The generated
/// <see cref="OperationStatus"/> vocabulary has no separate Gone member and
/// the engine exposes no never-existed versus destroyed distinction; both are
/// therefore reported as InvalidArgument with an explanatory
/// <c>Detail</c>, never as <c>Ok(false)</c>.</description></item>
/// <item><description><see cref="OperationStatus.Unavailable"/>: the bound
/// runtime context is closed/released/host-less, no live read-model provider
/// could be entered, or the host rejected one of the underlying typed reads
/// (for example a non-Present full-surface slot or host exception). The
/// relation is not reported as a boolean in that case.</description></item>
/// </list>
/// </para>
/// <para>
/// The bridge is stateless apart from the owning <see cref="ExtensionContext"/>.
/// Each call enters a read-model scope for that context so nested hooks and
/// multiple concurrently active runtimes always evaluate against the runtime
/// the generated ambient method resolved, and a stale context can never fall
/// through to another runtime.
/// </para>
/// </remarks>
internal sealed class HostReadQueryBridge : IReadQueryHost
{
    private readonly ExtensionContext _context;

    internal HostReadQueryBridge(ExtensionContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        _context = context;
    }

    /// <inheritdoc />
    public CanEnterOpResult ExecuteCanEnter(CanEnterOpRequest request)
    {
        if (request is null)
        {
            return CanEnterOpResult.Failed(
                OperationStatus.InvalidArgument,
                "The CanEnter request is null; no host callback was invoked.");
        }

        ulong passengerId = request.Passenger.Value;
        ulong transportId = request.Transport.Value;
        if (passengerId == 0UL || transportId == 0UL)
        {
            return CanEnterOpResult.Failed(
                OperationStatus.InvalidArgument,
                "The CanEnter request is invalid: the passenger and transport handles must both be nonzero; no host callback was invoked.");
        }

        if (!IsLive(_context))
        {
            return CanEnterOpResult.Failed(
                OperationStatus.Unavailable,
                "The runtime context is closed, released or host-less; the CanEnter relation was not evaluated and no host callback was invoked.");
        }

        try
        {
            // Route every underlying generated read to this bridge's own runtime
            // context, never to another concurrently active runtime.
            using (ReadModelBridgeScope.Enter(_context))
            {
                World world = World.Global();

                // Engine-backed handle validation before evaluating the relation:
                // invalid/gone handles must not collapse into a confusing Ok(false).
                if (!world.EntityStoreContains(passengerId))
                {
                    return CanEnterOpResult.Failed(
                        OperationStatus.InvalidArgument,
                        FormatHandle(passengerId) + " (passenger) is not present in the live engine entity store; the handle is invalid or the object is gone. The CanEnter relation was not evaluated.");
                }
                if (!world.EntityStoreContains(transportId))
                {
                    return CanEnterOpResult.Failed(
                        OperationStatus.InvalidArgument,
                        FormatHandle(transportId) + " (transport) is not present in the live engine entity store; the handle is invalid or the object is gone. The CanEnter relation was not evaluated.");
                }

                bool canEnter = world.CanEnterTransport(passengerId, transportId);
                return CanEnterOpResult.Present(canEnter);
            }
        }
        catch (Exception ex)
        {
            // Underlying generated bool reads throw when the host returns a
            // non-Present slot. Fail closed with a typed non-Ok outcome instead
            // of leaking a boolean default or an exception to the caller.
            return CanEnterOpResult.Failed(
                OperationStatus.Unavailable,
                "The host could not evaluate the CanEnter relation: " + ex.Message);
        }
    }

    private static bool IsLive(ExtensionContext context) =>
        context.LeaseForScope() is { } lease && lease.TryGetPort(out _);

    private static string FormatHandle(ulong value) =>
        "0x" + value.ToString("x16", CultureInfo.InvariantCulture);
}

public sealed partial class ExtensionContext
{
    private HostReadQueryBridge? _readQueryBridge;

    /// <summary>
    /// Production host for generated OperationModel <c>ReadQuery</c> proxies
    /// (<see cref="ReadQueryProxy"/>). Generated mod-facing methods such as
    /// <see cref="Techno.CanEnter(Techno)"/> resolve this host ambiently; it is
    /// exposed for low-level generated proxy callers and contract tests only.
    /// The returned bridge is bound to this context and fails closed when the
    /// context is closed, released or host-less.
    /// </summary>
    public IReadQueryHost ReadQueryHost =>
        _readQueryBridge ??= new HostReadQueryBridge(this);
}

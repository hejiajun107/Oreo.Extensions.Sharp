using System;
using System.Threading;
using Oreo.Extensions.Bindings;
using Oreo.Extensions.Bindings.Generated;

namespace Oreo.Extensions;

/// <summary>
/// Handwritten host bridge (RFC 0002 R25/R26) between the generated canonical
/// read model in <c>Oreo.Extensions.Bindings</c> and the native
/// <see cref="OreoHostApi"/> owned by an <see cref="ExtensionContext"/>.
/// </summary>
/// <remarks>
/// <para>
/// There is one canonical provider: the native <c>OreoHostApi.ReadModel</c>
/// batch callback, served by the extension-layer Rust <c>ReadModelHost</c>
/// over <c>OreoPort</c>. <see cref="HostReadModelRouter"/> implements the
/// generated internal <see cref="IBatchReadModelPort"/> and is installed once
/// into <see cref="ReadModelBatchRuntime.BatchPort"/>. Both canonical live
/// handles (<see cref="ReadModelRuntime.ReadTechno"/> and peers) and the
/// public <see cref="ReadModelBatch"/> API route through that same batch port.
/// </para>
/// <para>
/// Lifecycle (Round 86): each context with a non-null host joins a runtime
/// entry keyed by that host pointer and receives its own lease; all contexts
/// of one runtime share the entry's single <see cref="HostBatchReadModelPort"/>.
/// Generated dispatch/lifecycle scopes enter the ambient
/// <see cref="ReadModelBridgeScope"/>; without a scope a unique active runtime
/// resolves. Closed, released, ambiguous or host-less contexts fail closed as
/// <c>HostUnavailable</c> with zero native callbacks. Generated runtimes release
/// each context before clearing its fields; a closed context/lease can never
/// revive or overwrite a newer generation.
/// </para>
/// </remarks>
internal static class HostReadModelBridge
{
    static HostReadModelBridge()
    {
        // Single live provider installation: the only assignment to the
        // generated batch port slot. Context binding registers leases only.
        ReadModelBatchRuntime.BatchPort = HostReadModelRouter.Instance;
    }

    /// <summary>Registers a live lease for one context/runtime. Host-less contexts are marked closed and never register.</summary>
    internal static void Bind(ExtensionContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (!context.HasHost)
        {
            context.MarkReadModelClosed();
            return;
        }
        HostReadModelRouter.Instance.Register(context);
    }

    /// <summary>Releases the context's read-model lease (idempotent).</summary>
    internal static void Release(ExtensionContext? context)
    {
        if (context is null) return;
        HostReadModelRouter.Instance.Release(context);
    }

    /// <summary>Lease snapshot for a new ambient scope; null for a closed/host-less context.</summary>
    internal static HostReadModelLease? LeaseForScope(ExtensionContext? context)
    {
        if (context is null) return null;
        return context.LeaseForScope();
    }
}

public sealed partial class ExtensionContext
{
    private HostReadModelLease? _readModelLease;
    private int _readModelClosed;

    internal bool IsReadModelClosed => Volatile.Read(ref _readModelClosed) != 0;

    internal void MarkReadModelClosed() => Volatile.Write(ref _readModelClosed, 1);

    internal bool TryMarkReadModelClosed() => Interlocked.Exchange(ref _readModelClosed, 1) == 0;

    internal void AttachReadModelLease(HostReadModelLease lease) => _readModelLease = lease;

    internal HostReadModelLease? TakeReadModelLease()
    {
        HostReadModelLease? lease = _readModelLease;
        _readModelLease = null;
        return lease;
    }

    internal HostReadModelLease? LeaseForScope()
    {
        if (Volatile.Read(ref _readModelClosed) != 0) return null;
        return _readModelLease;
    }

    /// <summary>
    /// True when both contexts belong to the same live runtime generation.
    /// Generated primary handles may be created from any context of a runtime
    /// (component, auto-script or object-extension context); operations must
    /// accept all of them while still rejecting foreign runtimes and closed or
    /// host-less handles.
    /// </summary>
    internal bool IsSameRuntime(ExtensionContext other)
    {
        ArgumentNullException.ThrowIfNull(other);
        HostReadModelLease? left = LeaseForScope();
        HostReadModelLease? right = other.LeaseForScope();
        if (left is null || right is null) return false;
        if (!left.TryGetPort(out _) || !right.TryGetPort(out _)) return false;
        return ReferenceEquals(left.Entry, right.Entry);
    }
}

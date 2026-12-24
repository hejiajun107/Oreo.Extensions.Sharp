using System;
using System.Collections.Generic;
using System.Threading;
using Oreo.Extensions.Bindings;
using Oreo.Extensions.Bindings.Generated;

namespace Oreo.Extensions;

/// <summary>
/// Round 86 (single read-model provider): explicit ambient scope for canonical
/// read-model handles. Generated pack dispatch enters a scope for its current
/// runtime context so a read made from a hook routes to that runtime's host
/// even while other runtimes are active in the same process. Scopes nest and
/// restore on <see cref="Dispose"/>; they are <see cref="ThreadStaticAttribute"/>
/// so parallel runtimes/hooks on different threads never share a current scope.
/// </summary>
/// <remarks>
/// Entering a scope for a closed, released, or host-less context records an
/// unresolved scope; canonical reads inside it fail closed as
/// <c>HostUnavailable</c> and never fall back to another runtime's port.
/// </remarks>
public readonly struct ReadModelBridgeScope : IDisposable
{
    [ThreadStatic]
    private static ScopeFrame? _current;

    private readonly ScopeFrame? _frame;

    private ReadModelBridgeScope(ScopeFrame frame)
    {
        _frame = frame;
    }

    /// <summary>
    /// Enters an ambient read-model scope for <paramref name="context"/>.
    /// Passing null or a context without a live read-model lease creates an
    /// unresolved (fail-closed) scope. Dispose the returned value to restore
    /// the previous scope.
    /// </summary>
    public static ReadModelBridgeScope Enter(ExtensionContext? context)
    {
        var frame = new ScopeFrame(HostReadModelBridge.LeaseForScope(context));
        frame.Previous = _current;
        _current = frame;
        return new ReadModelBridgeScope(frame);
    }

    /// <summary>
    /// The innermost live scope on this thread, or null when no scope is
    /// active. Disposed (out-of-order) frames are skipped defensively.
    /// </summary>
    internal static ScopeFrame? CurrentFrame
    {
        get
        {
            ScopeFrame? frame = _current;
            while (frame is not null && Volatile.Read(ref frame.Disposed) != 0)
                frame = frame.Previous;
            return frame;
        }
    }

    /// <summary>Pops this scope, restoring the enclosing scope (if any). Idempotent.</summary>
    public void Dispose()
    {
        ScopeFrame? frame = _frame;
        if (frame is null) return;
        if (Interlocked.Exchange(ref frame.Disposed, 1) != 0) return;
        if (ReferenceEquals(_current, frame))
        {
            ScopeFrame? next = frame.Previous;
            while (next is not null && Volatile.Read(ref next.Disposed) != 0)
                next = next.Previous;
            _current = next;
        }
    }
}

/// <summary>
/// Public lifecycle hook for the single read-model provider. Generated pack
/// runtimes call <see cref="Release"/> for every context they own during
/// shutdown (before clearing the context fields) and before replacing contexts
/// on a repeated initialize tick. Direct context owners may call it too.
/// </summary>
public static class ReadModelBridge
{
    /// <summary>Enters an explicit ambient scope for <paramref name="context"/>; see <see cref="ReadModelBridgeScope.Enter"/>.</summary>
    public static ReadModelBridgeScope Enter(ExtensionContext? context) => ReadModelBridgeScope.Enter(context);

    /// <summary>
    /// Releases this context's read-model lease. The last lease of a runtime
    /// unregisters that runtime; later reads/scopes through any stale context
    /// or lease of it fail closed as <c>HostUnavailable</c>. Idempotent.
    /// </summary>
    public static void Release(ExtensionContext? context) => HostReadModelBridge.Release(context);
}

/// <summary>One linked scope frame; allocated per Enter so copies of the scope struct stay idempotent.</summary>
internal sealed class ScopeFrame
{
    internal ScopeFrame(HostReadModelLease? lease)
    {
        Lease = lease;
    }

    internal HostReadModelLease? Lease { get; }
    internal ScopeFrame? Previous { get; set; }
    internal int Disposed;
}

/// <summary>
/// The single process-wide read-model provider installed into the generated
/// <c>ReadModelRuntime.Port</c>. It owns runtime entries keyed by host pointer
/// identity; each entry owns one immutable <see cref="HostReadModelPort"/>
/// shared by all contexts bound to that runtime.
/// </summary>
/// <remarks>
/// Resolution order for every generated read family:
/// <list type="number">
/// <item>the innermost ambient scope's lease, when a scope is active: it must
/// still be live and its runtime entry still active, otherwise the read fails
/// closed (never falls through to another runtime);</item>
/// <item>otherwise, exactly one active runtime: its shared port;</item>
/// <item>otherwise (zero, ambiguous multiple, or all released): fail closed
/// with <c>HostUnavailable</c>.</item>
/// </list>
/// Registry mutations are serialized by a private lock; reads take a lock-free
/// snapshot of immutable entries and never lock. A runtime entry is removed
/// when its last lease is released. Re-initializing the same host pointer
/// creates a fresh entry/generation; stale leases point at the old inactive
/// entry and can never revive or overwrite the new one.
/// </remarks>
internal sealed class HostReadModelRouter : IReadModelPort
{
    internal static readonly HostReadModelRouter Instance = new HostReadModelRouter();

    private readonly object _gate = new object();
    private readonly Dictionary<nint, HostRuntimeEntry> _entries = new Dictionary<nint, HostRuntimeEntry>();
    private HostRuntimeEntry[] _activeSnapshot = Array.Empty<HostRuntimeEntry>();
    private long _nextGeneration;

    private HostReadModelRouter()
    {
    }

    /// <summary>Registers a live lease for a context with a non-null host pointer. Caller holds no lock.</summary>
    internal void Register(ExtensionContext context)
    {
        lock (_gate)
        {
            if (context.IsReadModelClosed) return;
            if (!_entries.TryGetValue(context.HostIdentity, out HostRuntimeEntry? entry))
            {
                entry = new HostRuntimeEntry(
                    context.HostIdentity,
                    ++_nextGeneration,
                    new HostReadModelPort(context));
                _entries.Add(entry.HostIdentity, entry);
                entry.AddLease();
                context.AttachReadModelLease(new HostReadModelLease(entry));
                RebuildSnapshotLocked();
                return;
            }
            entry.AddLease();
            context.AttachReadModelLease(new HostReadModelLease(entry));
        }
    }

    /// <summary>
    /// Releases a context's lease exactly once. Closing the last lease marks the
    /// runtime entry inactive and removes it from the active registry snapshot.
    /// </summary>
    internal void Release(ExtensionContext? context)
    {
        if (context is null) return;
        lock (_gate)
        {
            if (!context.TryMarkReadModelClosed()) return;
            HostReadModelLease? lease = context.TakeReadModelLease();
            if (lease is null || !lease.TryDeactivate()) return;
            HostRuntimeEntry entry = lease.Entry;
            if (!entry.ReleaseLease()) return;
            if (_entries.TryGetValue(entry.HostIdentity, out HostRuntimeEntry? current) && ReferenceEquals(current, entry))
                _entries.Remove(entry.HostIdentity);
            RebuildSnapshotLocked();
        }
    }

    private void RebuildSnapshotLocked()
    {
        HostRuntimeEntry[] snapshot;
        if (_entries.Count == 0)
        {
            snapshot = Array.Empty<HostRuntimeEntry>();
        }
        else
        {
            snapshot = new HostRuntimeEntry[_entries.Count];
            _entries.Values.CopyTo(snapshot, 0);
        }
        Volatile.Write(ref _activeSnapshot, snapshot);
    }

    /// <summary>
    /// Resolves the live shared port for one read: ambient scope first, then a
    /// unique active runtime. Returns null (caller answers HostUnavailable
    /// without invoking any host callback) for invalid/closed scopes, zero
    /// active runtimes, or ambiguous multiple active runtimes.
    /// </summary>
    private HostReadModelPort? Resolve()
    {
        ScopeFrame? frame = ReadModelBridgeScope.CurrentFrame;
        if (frame is not null)
        {
            HostReadModelLease? lease = frame.Lease;
            if (lease is not null && lease.TryGetPort(out HostReadModelPort? scopedPort))
                return scopedPort;
            return null;
        }
        HostRuntimeEntry[] snapshot = Volatile.Read(ref _activeSnapshot);
        if (snapshot.Length == 1 && Volatile.Read(ref snapshot[0].Active) != 0)
            return snapshot[0].Port;
        return null;
    }

    private static ValueSlot Unavailable() => ValueSlot.FromStatus(ReadStatus.HostUnavailable);

    /// <inheritdoc />
    public ValueSlot ReadReaderProperty(ReadTarget target, int propertyId)
    {
        HostReadModelPort? port = Resolve();
        return port is null ? Unavailable() : port.ReadReaderProperty(target, propertyId);
    }

    /// <inheritdoc />
    public ValueSlot ReadTypeField(ReadTarget target, ReadTypeField field)
    {
        HostReadModelPort? port = Resolve();
        return port is null ? Unavailable() : port.ReadTypeField(target, field);
    }

    /// <inheritdoc />
    public ValueSlot ReadWeaponField(ReadTarget target, ReadWeaponField field)
    {
        HostReadModelPort? port = Resolve();
        return port is null ? Unavailable() : port.ReadWeaponField(target, field);
    }

    /// <inheritdoc />
    public ValueSlot ReadWarheadField(ReadTarget target, ReadWarheadField field)
    {
        HostReadModelPort? port = Resolve();
        return port is null ? Unavailable() : port.ReadWarheadField(target, field);
    }

    /// <inheritdoc />
    public ValueSlot ReadProjectileField(ReadTarget target, ReadProjectileField field)
    {
        HostReadModelPort? port = Resolve();
        return port is null ? Unavailable() : port.ReadProjectileField(target, field);
    }

    /// <inheritdoc />
    public ValueSlot ReadAnimField(ReadTarget target, ReadAnimField field)
    {
        HostReadModelPort? port = Resolve();
        return port is null ? Unavailable() : port.ReadAnimField(target, field);
    }

    /// <inheritdoc />
    public ValueSlot ReadMapCellField(ReadTarget target, ReadMapCellField field)
    {
        HostReadModelPort? port = Resolve();
        return port is null ? Unavailable() : port.ReadMapCellField(target, field);
    }

    /// <inheritdoc />
    public ValueSlot ReadArtPresence(ReadTarget target, ReadArtField field)
    {
        HostReadModelPort? port = Resolve();
        return port is null ? Unavailable() : port.ReadArtPresence(target, field);
    }

    /// <inheritdoc />
    public ValueSlot ReadHouseCredits(ReadTarget target)
    {
        HostReadModelPort? port = Resolve();
        return port is null ? Unavailable() : port.ReadHouseCredits(target);
    }

    /// <inheritdoc />
    public ValueSlot ReadConstant(ReadTarget target, ReadConstantName name)
    {
        HostReadModelPort? port = Resolve();
        return port is null ? Unavailable() : port.ReadConstant(target, name);
    }

    /// <inheritdoc />
    public ValueSlot ReadRosterSlot(ReadTarget target, uint index)
    {
        HostReadModelPort? port = Resolve();
        return port is null ? Unavailable() : port.ReadRosterSlot(target, index);
    }

    /// <inheritdoc />
    public ValueSlot ReadCustom(ReadTarget target, uint customId, string arg)
    {
        HostReadModelPort? port = Resolve();
        return port is null ? Unavailable() : port.ReadCustom(target, customId, arg);
    }
}

/// <summary>One active runtime generation: immutable host identity, generation token and shared port.</summary>
internal sealed class HostRuntimeEntry
{
    private int _leaseCount;
    internal int Active = 1;

    internal HostRuntimeEntry(nint hostIdentity, long generation, HostReadModelPort port)
    {
        HostIdentity = hostIdentity;
        Generation = generation;
        Port = port;
    }

    internal nint HostIdentity { get; }
    internal long Generation { get; }
    internal HostReadModelPort Port { get; }

    /// <summary>Adds a lease while the registry lock is held.</summary>
    internal void AddLease() => _leaseCount++;

    /// <summary>Drops a lease while the registry lock is held; returns true when this was the last one.</summary>
    internal bool ReleaseLease()
    {
        _leaseCount--;
        if (_leaseCount > 0) return false;
        _leaseCount = 0;
        Volatile.Write(ref Active, 0);
        return true;
    }
}

/// <summary>Per-context registration lease; its own active flag makes a released context's stale scope fail closed.</summary>
internal sealed class HostReadModelLease
{
    private int _active = 1;

    internal HostReadModelLease(HostRuntimeEntry entry)
    {
        Entry = entry;
    }

    internal HostRuntimeEntry Entry { get; }

    /// <summary>Deactivates the lease exactly once (registry lock held); true when this call deactivated it.</summary>
    internal bool TryDeactivate() => Interlocked.Exchange(ref _active, 0) == 1;

    /// <summary>
    /// Lock-free snapshot check used by scopes: the lease and its runtime entry
    /// must both still be active. The port reference is immutable once active.
    /// </summary>
    internal bool TryGetPort(out HostReadModelPort? port)
    {
        port = null;
        if (Volatile.Read(ref _active) == 0) return false;
        HostRuntimeEntry entry = Entry;
        if (Volatile.Read(ref entry.Active) == 0) return false;
        port = entry.Port;
        return true;
    }
}

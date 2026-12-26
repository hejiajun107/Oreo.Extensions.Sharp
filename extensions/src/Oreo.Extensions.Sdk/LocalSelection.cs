using System;

namespace Oreo.Extensions;

/// <summary>Generic local selection mutation kind (schema <c>OreoLocalSelection.Op*</c>).</summary>
public enum LocalSelectionOperation : uint
{
    /// <summary>Replace the local selection with the listed subjects (empty list clears).</summary>
    Replace = 0,
    /// <summary>Add the listed subjects to the local selection (stock admission applies).</summary>
    Add = 1,
    /// <summary>Remove the listed subjects from the local selection.</summary>
    Remove = 2,
    /// <summary>Clear the local selection (no subject IDs).</summary>
    Clear = 3,
}

/// <summary>State of the local selection ledger in one published snapshot.</summary>
public enum LocalSelectionPhase : uint
{
    /// <summary>No local active battlefield (shell, pause/menu/modal/load/outcome, replay, watcher/observer).</summary>
    Inactive = 0,
    /// <summary>The ledger holds newest local state queued for the simulation, not yet committed.</summary>
    Pending = 1,
    /// <summary>The ledger is reconciled with the simulation's committed selected bits.</summary>
    Committed = 2,
}

/// <summary>Typed status on a <see cref="LocalSelectionReceipt"/> (schema <c>OreoLocalSelection.Status*</c>).</summary>
public enum LocalSelectionStatus : uint
{
    /// <summary>The mutation was authorized and queued FIFO for the engine's main-thread local selection pump.</summary>
    Accepted = 0,
    /// <summary>Terminal outcome of an accepted request: the stock selection path processed it.</summary>
    Applied = 1,
    /// <summary>The request was refused; <see cref="LocalSelectionReceipt.Reason"/> says why.</summary>
    Refused = 2,
}

/// <summary>Typed reason on a receipt/outcome (schema <c>OreoLocalSelection.Reason*</c>).</summary>
public enum LocalSelectionReason : uint
{
    /// <summary>No refusal; for <see cref="LocalSelectionStatus.Applied"/> the ledger membership changed.</summary>
    None = 0,
    /// <summary>Malformed operation, subject list, Clear with subjects, or a zero subject ID.</summary>
    InvalidArgument = 1,
    /// <summary>The calling runtime token is zero/unknown, or is not the authorized local issuer.</summary>
    NotAuthorized = 2,
    /// <summary>No local active battlefield (shell, pause/menu/modal/load/outcome).</summary>
    Inactive = 3,
    /// <summary>Replay playback never accepts local selection mutations.</summary>
    Replay = 4,
    /// <summary>Watcher/observer sessions never accept local selection mutations.</summary>
    Watcher = 5,
    /// <summary>The local simulation session has input locked.</summary>
    InputLocked = 6,
    /// <summary>No local player/command owner exists in the live world.</summary>
    NoLocalPlayer = 7,
    /// <summary>The bounded pending request queue is full.</summary>
    QueueLimit = 8,
    /// <summary>Terminal outcome of <see cref="LocalSelectionStatus.Applied"/>: stock admission left membership unchanged.</summary>
    NoChange = 9,
    /// <summary>The subject list exceeds the per-request bound.</summary>
    Limit = 10,
    /// <summary>The local selection host bridge is unavailable (guard rejected the host).</summary>
    Unavailable = 11,
}

/// <summary>
/// One published local selection snapshot: ordered selected subject stable IDs
/// in the engine's native order, plus the monotonic snapshot revision, the
/// scope epoch and the pending-or-committed phase.
/// </summary>
public sealed class LocalSelectionSnapshot
{
    /// <summary>Bit 0 of <see cref="Flags"/>: the local active battlefield surface is live.</summary>
    public const uint ActiveFlag = OreoLocalSelection.FlagActive;
    /// <summary>Bit 1 of <see cref="Flags"/>: the ledger is pending (queued local state not yet committed).</summary>
    public const uint PendingFlag = OreoLocalSelection.FlagPending;
    /// <summary>Bit 2 of <see cref="Flags"/>: the ledger is committed/reconciled with the simulation.</summary>
    public const uint CommittedFlag = OreoLocalSelection.FlagCommitted;

    private readonly ulong[] _ids;

    internal LocalSelectionSnapshot(ulong revision, ulong epoch, uint flags, ulong[] ids)
    {
        Revision = revision;
        Epoch = epoch;
        Flags = flags;
        _ids = ids;
        StableIds = Array.AsReadOnly(ids);
    }

    /// <summary>An inactive empty snapshot (revision/epoch zero); also the default of failed <c>Try*</c> reads.</summary>
    public static LocalSelectionSnapshot Empty { get; } = new(0, 0, 0, Array.Empty<ulong>());

    /// <summary>Monotonic revision of the published content. Unchanged frames do not bump it.</summary>
    public ulong Revision { get; }

    /// <summary>Monotonic scope epoch: bumps on activation, deactivation, world/scenario replacement while active, and teardown.</summary>
    public ulong Epoch { get; }

    /// <summary>Raw flags: <see cref="ActiveFlag"/> | <see cref="PendingFlag"/> | <see cref="CommittedFlag"/>.</summary>
    public uint Flags { get; }

    /// <summary>Ordered selected subject stable IDs in the engine's native selection order.</summary>
    public System.Collections.Generic.IReadOnlyList<ulong> StableIds { get; }

    /// <summary>Number of stable IDs in this snapshot.</summary>
    public int Count => _ids.Length;

    /// <summary>True when the local active battlefield surface is live for this snapshot.</summary>
    public bool Active => (Flags & ActiveFlag) != 0;

    /// <summary>True when this snapshot is the inactive empty snapshot.</summary>
    public bool IsInactive => !Active;

    /// <summary>True when the ledger holds newest local state not yet committed by the simulation.</summary>
    public bool IsPending => Active && (Flags & PendingFlag) != 0;

    /// <summary>True when the ledger is reconciled with the simulation's committed selected bits.</summary>
    public bool IsCommitted => Active && (Flags & CommittedFlag) != 0;

    /// <summary>Convenience phase: <see cref="LocalSelectionPhase.Inactive"/>, Pending or Committed.</summary>
    public LocalSelectionPhase Phase =>
        !Active ? LocalSelectionPhase.Inactive : IsPending ? LocalSelectionPhase.Pending : LocalSelectionPhase.Committed;

    /// <summary>Copies the ordered stable IDs into a caller-owned array.</summary>
    public ulong[] ToArray() => (ulong[])_ids.Clone();

    /// <summary>Formats the snapshot for diagnostics/log markers.</summary>
    public override string ToString() =>
        $"LocalSelectionSnapshot(active={Active}, phase={Phase}, revision={Revision}, epoch={Epoch}, count={_ids.Length}, ids=[{string.Join(",", _ids)}])";
}

/// <summary>
/// Typed receipt returned synchronously by <see cref="ExtensionLocalSelection.Apply"/>
/// and later by <see cref="ExtensionLocalSelection.PollOutcomes"/> for accepted
/// requests. <see cref="Status"/> is one of Accepted/Applied/Refused;
/// <see cref="Reason"/> is the typed reason.
/// </summary>
public readonly record struct LocalSelectionReceipt(
    LocalSelectionStatus Status,
    LocalSelectionReason Reason,
    ulong Sequence,
    ulong Epoch,
    ulong Revision)
{
    /// <summary>True when the request was authorized and queued for the main-thread pump.</summary>
    public bool IsAccepted => Status == LocalSelectionStatus.Accepted;
    /// <summary>True when the stock selection path processed the request.</summary>
    public bool IsApplied => Status == LocalSelectionStatus.Applied;
    /// <summary>True when the request was refused.</summary>
    public bool IsRefused => Status == LocalSelectionStatus.Refused;
    /// <summary>True for Accepted or Applied; false only for Refused.</summary>
    public bool Succeeded => Status != LocalSelectionStatus.Refused;
    /// <summary>True for a terminal Applied outcome whose membership did not change.</summary>
    public bool IsNoChange => Status == LocalSelectionStatus.Applied && Reason == LocalSelectionReason.NoChange;
}

/// <summary>Classified failure of a guarded local selection host read.</summary>
public sealed class LocalSelectionHostException : InvalidOperationException
{
    public LocalSelectionHostException(OreoStatus status, string message)
        : base(message)
    {
        Status = status;
    }

    /// <summary>Classified failure: the host status, or <see cref="OreoStatus.Unsupported"/> when the guarded host is unavailable.</summary>
    public OreoStatus Status { get; }
}

/// <summary>
/// Guarded managed facade for the generic local selection service (C2/C3),
/// obtained through <see cref="ExtensionContext.Selection"/>.
/// <para>
/// <b>Read/observe.</b> <see cref="GetSnapshot"/> / <see cref="TryGetSnapshot"/>
/// return the latest published ordered local selection snapshot (stable
/// subject IDs, revision, epoch, Active/Pending/Committed flags).
/// <see cref="TryPollChange(out LocalSelectionSnapshot)"/> is a main-thread
/// poll-based subscription: the first successful poll always returns true
/// (initial snapshot); later polls return true only when revision or epoch
/// changed. Inactive/replay/watcher/paused/menu/load states return an inactive
/// empty snapshot. Nothing here is asynchronous or thread-safe: call it from a
/// component hook on the hook thread (for example <c>OnFrame</c>).
/// </para>
/// <para>
/// <b>Mutation.</b> <see cref="Replace"/>, <see cref="Add"/>, <see cref="Remove"/>
/// and <see cref="Clear"/> (or <see cref="Apply"/>) submit one generic local
/// selection operation. The engine authorizes it against this runtime's opaque
/// host token and the last published local scope; the returned receipt is
/// <see cref="LocalSelectionStatus.Accepted"/> with a monotonic
/// <see cref="LocalSelectionReceipt.Sequence"/> when queued, or
/// <see cref="LocalSelectionStatus.Refused"/> with a typed
/// <see cref="LocalSelectionReason"/> (NotAuthorized, InvalidArgument,
/// Inactive, Replay, Watcher, InputLocked, NoLocalPlayer, QueueLimit, Limit).
/// Accepted requests are applied in FIFO order by the engine's main-thread pump
/// through the existing stock selection path (admission, pending ledger,
/// local <c>Command::Select</c> frame ingress, voice); the terminal result is
/// reported by <see cref="PollOutcomes"/> as <see cref="LocalSelectionStatus.Applied"/>
/// (reason <see cref="LocalSelectionReason.None"/> when membership changed, or
/// <see cref="LocalSelectionReason.NoChange"/> when stock admission left the
/// ordered membership unchanged) or <see cref="LocalSelectionStatus.Refused"/>.
/// </para>
/// <para>
/// <b>Scope.</b> Local-only, no network packet: the operation mutates the
/// local player's engine-authoritative selection through the stock local
/// command path. It is refused in replay playback, watcher/observer sessions,
/// with input locked, without a local player, or off the active battlefield.
/// In network play the existing local command path applies it locally; no
/// selection packet is sent and no Selected event is raised for remote peers.
/// </para>
/// <para>
/// <b>Guard.</b> Every entry point validates the host before reading any slot
/// at offset &gt;= 152: non-null host, <c>StructSize &gt;= 176</c>, ABI major 1,
/// <c>OreoHostCapabilities.LocalSelectionV1</c> (bit 2) set, and non-null
/// LocalSelectionRead/LocalSelectionApply/LocalSelectionOutcomes callbacks.
/// A legacy 152-byte host is never read past offset 151; <c>Try*</c> methods
/// return false/<see cref="OreoStatus.Unsupported"/> and <see cref="Apply"/>
/// returns a Refused receipt with <see cref="LocalSelectionReason.Unavailable"/>.
/// </para>
/// </summary>
public sealed unsafe class ExtensionLocalSelection
{
    /// <summary>Minimum <c>OreoHostApi.StructSize</c> required to read the appended selection slots.</summary>
    public const uint MinimumHostStructSize = 176;
    /// <summary>Offset of the <c>LocalSelectionRead</c> function pointer in <c>OreoHostApi</c>.</summary>
    public const uint LocalSelectionReadOffset = 152;
    /// <summary>Offset of the <c>LocalSelectionApply</c> function pointer in <c>OreoHostApi</c>.</summary>
    public const uint LocalSelectionApplyOffset = 160;
    /// <summary>Offset of the <c>LocalSelectionOutcomes</c> function pointer in <c>OreoHostApi</c>.</summary>
    public const uint LocalSelectionOutcomesOffset = 168;
    /// <summary>Maximum stable IDs in one snapshot read (<c>OreoLocalSelection.MaxSnapshotSubjects</c>).</summary>
    public const int MaxSnapshotSubjects = (int)OreoLocalSelection.MaxSnapshotSubjects;
    /// <summary>Maximum stable IDs in one mutation request (<c>OreoLocalSelection.MaxRequestSubjects</c>).</summary>
    public const int MaxRequestSubjects = (int)OreoLocalSelection.MaxRequestSubjects;

    private const int RetryAttempts = 3;
    private readonly ExtensionContext _context;
    private bool _hasObserved;
    private ulong _lastRevision;
    private ulong _lastEpoch;
    private ulong _lastOutcomeSequence;

    internal ExtensionLocalSelection(ExtensionContext context)
    {
        _context = context ?? throw new ArgumentNullException(nameof(context));
    }

    /// <summary>True when the loaded host passes the full local-selection v1 guard.</summary>
    public bool IsAvailable => _context.TryGetLocalSelectionHost(out _);

    /// <summary>Classified outcome of the most recent snapshot/outcome read (Ok, Unsupported, Internal, Limit, Refused).</summary>
    public OreoStatus LastStatus { get; private set; } = OreoStatus.Ok;

    /// <summary>Reads the latest published snapshot. Throws <see cref="LocalSelectionHostException"/> on host failure.</summary>
    public LocalSelectionSnapshot GetSnapshot()
    {
        if (TryGetSnapshot(out var snapshot))
            return snapshot;
        throw Failure(LastStatus, "LocalSelectionRead");
    }

    /// <summary>
    /// Reads the latest published snapshot. Returns false (with an inactive
    /// empty snapshot and <see cref="LastStatus"/> classified) only when the
    /// guarded host is unavailable or a host call fails. An inactive/replay/
    /// watcher/paused surface is a successful read of an inactive snapshot.
    /// </summary>
    public bool TryGetSnapshot(out LocalSelectionSnapshot snapshot)
    {
        snapshot = LocalSelectionSnapshot.Empty;
        if (!_context.TryGetLocalSelectionHost(out var host))
        {
            LastStatus = OreoStatus.Unsupported;
            return false;
        }
        for (var attempt = 0; attempt < RetryAttempts; attempt++)
        {
            OreoLocalSelectionInfo info = default;
            var required = host->LocalSelectionRead(host->Ctx, &info, null, 0);
            if (required < 0)
            {
                LastStatus = FromHostStatus(required);
                return false;
            }
            if (required == 0)
            {
                if (info.Count != 0)
                {
                    LastStatus = OreoStatus.Internal;
                    return false;
                }
                snapshot = new LocalSelectionSnapshot(info.Revision, info.Epoch, info.Flags, Array.Empty<ulong>());
                LastStatus = OreoStatus.Ok;
                return true;
            }
            if (required > MaxSnapshotSubjects)
            {
                LastStatus = OreoStatus.Limit;
                return false;
            }
            var buffer = new ulong[required];
            OreoLocalSelectionInfo filled = default;
            int copied;
            fixed (ulong* ids = buffer)
            {
                copied = host->LocalSelectionRead(host->Ctx, &filled, ids, (uint)buffer.Length);
            }
            if (copied < 0)
            {
                LastStatus = FromHostStatus(copied);
                return false;
            }
            if (copied > 0)
            {
                // The snapshot grew between the sizing call and the copy; retry.
                if (copied > MaxSnapshotSubjects)
                {
                    LastStatus = OreoStatus.Limit;
                    return false;
                }
                continue;
            }
            if (filled.Count > buffer.Length)
            {
                LastStatus = OreoStatus.Internal;
                return false;
            }
            snapshot = new LocalSelectionSnapshot(
                filled.Revision,
                filled.Epoch,
                filled.Flags,
                filled.Count == 0 ? Array.Empty<ulong>() : buffer.AsSpan(0, (int)filled.Count).ToArray());
            LastStatus = OreoStatus.Ok;
            return true;
        }
        LastStatus = OreoStatus.Internal;
        return false;
    }

    /// <summary>
    /// Main-thread change poll. The first successful poll returns true with the
    /// initial snapshot; a later poll returns true only when the snapshot
    /// revision or epoch changed since the last successful poll (coalescing
    /// any number of intervening changes). Returns false without changing the
    /// observed baseline when the host is unavailable/fails.
    /// </summary>
    public bool TryPollChange(out LocalSelectionSnapshot snapshot)
    {
        snapshot = LocalSelectionSnapshot.Empty;
        if (!TryGetSnapshot(out var current))
            return false;
        var changed = !_hasObserved || current.Revision != _lastRevision || current.Epoch != _lastEpoch;
        _hasObserved = true;
        _lastRevision = current.Revision;
        _lastEpoch = current.Epoch;
        if (changed)
            snapshot = current;
        return changed;
    }

    /// <summary>Applies one generic local selection operation and returns its typed receipt.</summary>
    public LocalSelectionReceipt Apply(LocalSelectionOperation operation, ReadOnlySpan<ulong> stableIds)
    {
        if (!_context.TryGetLocalSelectionHost(out var host))
            return Refused(LocalSelectionReason.Unavailable, 0, 0);
        if ((uint)operation > (uint)LocalSelectionOperation.Clear)
            return Refused(LocalSelectionReason.InvalidArgument, 0, 0);
        if (operation == LocalSelectionOperation.Clear && !stableIds.IsEmpty)
            return Refused(LocalSelectionReason.InvalidArgument, 0, 0);
        if (stableIds.Length > MaxRequestSubjects)
            return Refused(LocalSelectionReason.Limit, 0, 0);
        OreoLocalSelectionReceipt raw = default;
        int status;
        if (stableIds.IsEmpty)
        {
            status = host->LocalSelectionApply(host->Ctx, (uint)operation, null, 0, &raw);
        }
        else
        {
            fixed (ulong* ids = stableIds)
            {
                status = host->LocalSelectionApply(host->Ctx, (uint)operation, ids, (uint)stableIds.Length, &raw);
            }
        }
        if (status != 0)
        {
            return status switch
            {
                1 => Refused(LocalSelectionReason.InvalidArgument, 0, 0),
                4 or 6 => Refused(LocalSelectionReason.NotAuthorized, 0, 0),
                _ => Refused(LocalSelectionReason.Unavailable, 0, 0),
            };
        }
        return FromRaw(raw);
    }

    /// <summary>Replaces the local selection with <paramref name="stableIds"/> (an empty list clears).</summary>
    public LocalSelectionReceipt Replace(ReadOnlySpan<ulong> stableIds) => Apply(LocalSelectionOperation.Replace, stableIds);

    /// <summary>Adds <paramref name="stableIds"/> to the local selection through stock admission.</summary>
    public LocalSelectionReceipt Add(ReadOnlySpan<ulong> stableIds) => Apply(LocalSelectionOperation.Add, stableIds);

    /// <summary>Removes <paramref name="stableIds"/> from the local selection.</summary>
    public LocalSelectionReceipt Remove(ReadOnlySpan<ulong> stableIds) => Apply(LocalSelectionOperation.Remove, stableIds);

    /// <summary>Clears the local selection.</summary>
    public LocalSelectionReceipt Clear() => Apply(LocalSelectionOperation.Clear, ReadOnlySpan<ulong>.Empty);

    /// <summary>
    /// Polls terminal outcomes for previously accepted requests (non-destructive;
    /// the host keeps the newest 128). Returns only outcomes with a sequence
    /// newer than the last returned outcome. Each outcome carries the epoch and
    /// revision of the published snapshot at the time it was applied/refused.
    /// </summary>
    public LocalSelectionReceipt[] PollOutcomes()
    {
        if (TryPollOutcomes(out var outcomes))
            return outcomes;
        throw Failure(LastStatus, "LocalSelectionOutcomes");
    }

    /// <summary>Non-throwing counterpart of <see cref="PollOutcomes"/>.</summary>
    public bool TryPollOutcomes(out LocalSelectionReceipt[] outcomes)
    {
        outcomes = Array.Empty<LocalSelectionReceipt>();
        if (!_context.TryGetLocalSelectionHost(out var host))
        {
            LastStatus = OreoStatus.Unsupported;
            return false;
        }
        for (var attempt = 0; attempt < RetryAttempts; attempt++)
        {
            var required = host->LocalSelectionOutcomes(host->Ctx, _lastOutcomeSequence, null, 0);
            if (required < 0)
            {
                LastStatus = FromHostStatus(required);
                return false;
            }
            if (required == 0)
            {
                LastStatus = OreoStatus.Ok;
                return true;
            }
            if (required > (int)OreoLocalSelection.MaxPendingRequests * 4 + 128)
            {
                LastStatus = OreoStatus.Limit;
                return false;
            }
            var raw = new OreoLocalSelectionReceipt[required];
            int written;
            fixed (OreoLocalSelectionReceipt* receipts = raw)
            {
                written = host->LocalSelectionOutcomes(host->Ctx, _lastOutcomeSequence, receipts, (uint)raw.Length);
            }
            if (written < 0)
            {
                LastStatus = FromHostStatus(written);
                return false;
            }
            if (written > raw.Length)
            {
                // The outcome history grew between the sizing call and the copy; retry.
                continue;
            }
            if (written == 0)
            {
                LastStatus = OreoStatus.Ok;
                return true;
            }
            var result = new LocalSelectionReceipt[written];
            ulong newest = _lastOutcomeSequence;
            for (var i = 0; i < written; i++)
            {
                result[i] = FromRaw(raw[i]);
                if (raw[i].Sequence > newest)
                    newest = raw[i].Sequence;
            }
            _lastOutcomeSequence = newest;
            outcomes = result;
            LastStatus = OreoStatus.Ok;
            return true;
        }
        LastStatus = OreoStatus.Internal;
        return false;
    }

    private static LocalSelectionReceipt Refused(LocalSelectionReason reason, ulong epoch, ulong revision) =>
        new(LocalSelectionStatus.Refused, reason, 0, epoch, revision);

    private static LocalSelectionReceipt FromRaw(OreoLocalSelectionReceipt raw)
    {
        var status = raw.Status switch
        {
            OreoLocalSelection.StatusAccepted => LocalSelectionStatus.Accepted,
            OreoLocalSelection.StatusApplied => LocalSelectionStatus.Applied,
            OreoLocalSelection.StatusRefused => LocalSelectionStatus.Refused,
            _ => LocalSelectionStatus.Refused,
        };
        var reason = raw.Status switch
        {
            OreoLocalSelection.StatusAccepted or OreoLocalSelection.StatusApplied => (LocalSelectionReason)raw.Reason,
            OreoLocalSelection.StatusRefused => (LocalSelectionReason)raw.Reason,
            _ => LocalSelectionReason.Unavailable,
        };
        return new LocalSelectionReceipt(status, reason, raw.Sequence, raw.Epoch, raw.Revision);
    }

    private static OreoStatus FromHostStatus(int status)
    {
        if (status < 0)
        {
            if (status == int.MinValue)
                return OreoStatus.Internal;
            status = -status;
        }
        return status switch
        {
            0 => OreoStatus.Ok,
            1 => OreoStatus.InvalidArgument,
            4 => OreoStatus.Refused,
            6 => OreoStatus.Limit,
            7 => OreoStatus.VersionMismatch,
            9 => OreoStatus.Disabled,
            _ => OreoStatus.Internal,
        };
    }

    private static LocalSelectionHostException Failure(OreoStatus status, string operation)
    {
        if (status == OreoStatus.Unsupported)
        {
            return new LocalSelectionHostException(
                OreoStatus.Unsupported,
                $"{operation}: the local selection host bridge is unavailable. It requires a non-null OreoHostApi with StructSize >= {MinimumHostStructSize}, ABI major {OreoAbi.AbiMajor}, the HostCapabilityLocalSelectionV1/OreoHostCapabilities.LocalSelectionV1 capability bit, and non-null LocalSelectionRead, LocalSelectionApply and LocalSelectionOutcomes callbacks. No selection callback was invoked.");
        }
        return new LocalSelectionHostException(status, $"{operation} failed with status {status} ({(int)status}).");
    }
}

public sealed unsafe partial class ExtensionContext
{
    private ExtensionLocalSelection? _selection;

    /// <summary>
    /// Generic local selection service (C2/C3): ordered read/observe snapshot
    /// plus authorized local Replace/Add/Remove/Clear mutations with typed
    /// receipts. Always non-null; check <see cref="ExtensionLocalSelection.IsAvailable"/>
    /// or call a <c>Try*</c> method to detect an older host. Legacy hosts are
    /// never read past offset 151.
    /// </summary>
    public ExtensionLocalSelection Selection => _selection ??= new ExtensionLocalSelection(this);

    /// <summary>
    /// Guard evaluated before any appended local-selection slot is read:
    /// non-null host, <c>StructSize &gt;= 176</c>, ABI major 1, the
    /// <see cref="OreoHostCapabilities.LocalSelectionV1"/> capability bit and
    /// non-null LocalSelectionRead/LocalSelectionApply/LocalSelectionOutcomes.
    /// </summary>
    internal bool TryGetLocalSelectionHost(out OreoHostApi* host)
    {
        host = _host;
        if (host == null) return false;
        if (host->StructSize < ExtensionLocalSelection.MinimumHostStructSize) return false;
        if ((host->AbiVersion >> 16) != OreoAbi.AbiMajor) return false;
        if ((host->Capabilities & OreoHostCapabilities.LocalSelectionV1) == 0) return false;
        if (host->LocalSelectionRead == null) return false;
        if (host->LocalSelectionApply == null) return false;
        if (host->LocalSelectionOutcomes == null) return false;
        return true;
    }
}

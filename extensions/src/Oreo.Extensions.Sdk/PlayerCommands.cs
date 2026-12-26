using System;
using System.Collections.Generic;

namespace Oreo.Extensions;

/// <summary>
/// Allowlisted engine-owned player actions submit-able through
/// <see cref="ExtensionPlayerCommands"/> (C8 / GP-B08). Values are the wire
/// action ids in <see cref="OreoPlayerCommand"/>; packs cannot register actions.
/// </summary>
public enum PlayerCommandAction : uint
{
    /// <summary>Order <c>actor</c> to enter <c>target</c> with the stock Enter mission (stock boarding/garrison order).</summary>
    EnterTarget = 1,
    /// <summary>Order <c>actor</c> to move onto <c>target</c> with the stock MoveToObject order.</summary>
    MoveToObject = 2,
    /// <summary>Stop <c>actor</c> with the stock Stop order (target must be 0).</summary>
    Stop = 3,
}

/// <summary>Terminal outcome classification returned by <see cref="ExtensionPlayerCommands.TryPoll"/>.</summary>
public enum PlayerCommandOutcomeKind
{
    /// <summary>Malformed/unknown host outcome status; never produced by a conforming host.</summary>
    Unknown = 0,
    /// <summary>The authoritative stock handler accepted and applied the mapped order.</summary>
    Executed = 1,
    /// <summary>The engine refused the command; see <see cref="PlayerCommandOutcome.Refusal"/>.</summary>
    Refused = 2,
}

/// <summary>
/// Typed terminal refusal/observation detail carried by
/// <see cref="PlayerCommandOutcome.Refusal"/> (schema
/// <c>OreoPlayerCommand.Detail*</c>). Unknown future numeric values pass
/// through as their raw enum value; compare against the named values.
/// </summary>
public enum PlayerCommandRefusal : int
{
    None = 0,
    InvalidRecord = 1,
    MissingOwner = 2,
    ActorNotFound = 3,
    ActorNotControlled = 4,
    TargetNotFound = 5,
    TargetNotEnterable = 6,
    StockRefused = 7,
    AdmissionFailed = 8,
    LateDropped = 9,
    Cancelled = 10,
    Duplicate = 11,
    Stale = 12,
    MatchCapReached = 13,
}

/// <summary>
/// Result of one <see cref="ExtensionPlayerCommands.TrySubmit"/> call.
/// <see cref="Accepted"/> / <see cref="OreoStatus.Ok"/> means only
/// <b>tentatively accepted for next-frame OutList admission</b> with the
/// returned nonzero <see cref="Sequence"/>; it never means executed. Watch
/// <see cref="ExtensionPlayerCommands.TryPoll"/> for exactly one terminal
/// outcome per accepted submission. Refused submissions carry sequence 0 and
/// produce no terminal outcome.
/// </summary>
public readonly record struct PlayerCommandReceipt(uint Sequence, OreoStatus Status, int Detail)
{
    /// <summary>True when tentatively accepted (status Ok and a reserved sequence).</summary>
    public bool Accepted => Status == OreoStatus.Ok && Sequence != 0;

    /// <summary>Alias of <see cref="Accepted"/>; the acceptance is tentative only.</summary>
    public bool Tentative => Accepted;

    /// <summary>True when this call was refused synchronously; nothing was queued.</summary>
    public bool Refused => !Accepted;
}

/// <summary>
/// One terminal outcome for a previously accepted local submission, drained
/// in resolution order by <see cref="ExtensionPlayerCommands.TryPoll"/> or
/// <see cref="ExtensionPlayerCommands.Poll"/>.
/// </summary>
public readonly record struct PlayerCommandOutcome(
    PlayerCommandOutcomeKind Kind,
    uint Sequence,
    uint ActionId,
    OreoStatus Status,
    PlayerCommandRefusal Refusal,
    uint Frame)
{
    /// <summary>True when the stock handler executed the mapped order (<c>Ok</c>).</summary>
    public bool Executed => Kind == PlayerCommandOutcomeKind.Executed;

    /// <summary>True when the engine terminally refused the command.</summary>
    public bool Refused => Kind == PlayerCommandOutcomeKind.Refused;

    /// <summary>True for a known terminal outcome (Executed or Refused).</summary>
    public bool IsTerminal => Kind is PlayerCommandOutcomeKind.Executed or PlayerCommandOutcomeKind.Refused;
}

/// <summary>Classified failure of a guarded player-command host call (throwing poll path).</summary>
public sealed class PlayerCommandHostException : InvalidOperationException
{
    public PlayerCommandHostException(OreoStatus status, string message)
        : base(message)
    {
        Status = status;
    }

    /// <summary>Classified failure; <see cref="OreoStatus.Unsupported"/> when the guarded host is unavailable.</summary>
    public OreoStatus Status { get; }
}

/// <summary>
/// Guarded managed facade for C8 generic authoritative replicated player
/// commands, obtained through <see cref="ExtensionContext.PlayerCommands"/>.
/// <para>
/// <b>Authority.</b> Submission is valid only from the local, live,
/// input-unlocked player's FrameEnd callback. The engine derives the issuing
/// House/source/owner/frame, accepts only an owned orderable actor for the
/// allowlisted stock actions, and revalidates authority on every peer. It
/// refuses replay, watcher/observer, foreign runtimes and calls outside the
/// runtime's FrameEnd window. A pack never supplies a House, source, frame,
/// sequence, raw record bytes or handler.
/// </para>
/// <para>
/// <b>Receipts.</b> <see cref="TrySubmit"/> / <see cref="Submit"/> return a
/// tentative admission receipt; <c>Ok</c> with a nonzero sequence is not
/// execution. Exactly one terminal <see cref="PlayerCommandOutcome"/> per
/// accepted submission arrives later through <see cref="TryPoll"/> /
/// <see cref="Poll"/>, in resolution order. Poll every frame (or regularly);
/// at most 64 outcomes per runtime may be outstanding (queued + pending), and
/// once 64 are outstanding new submissions return <see cref="OreoStatus.Limit"/>
/// rather than dropping outcomes. Receipts are local bookkeeping: never
/// saved, replayed, replicated or hashed. Pending outcomes are discarded on
/// scenario change/unload/runtime shutdown.
/// </para>
/// <para>
/// <b>Guard.</b> Every entry point validates the host before reading any slot
/// at offset &gt;= 232: non-null host, <c>StructSize &gt;= 248</c>, ABI major
/// 1, <see cref="OreoHostCapabilities.ReplicatedPlayerCommandV1"/> (bit 5),
/// and non-null PlayerCommandSubmit/PlayerCommandPoll callbacks. A legacy
/// 232-byte or smaller host is never read past offset 231 and reports
/// <see cref="OreoStatus.Unsupported"/> / empty polls.
/// </para>
/// </summary>
public sealed unsafe class ExtensionPlayerCommands
{
    /// <summary>Minimum <c>OreoHostApi.StructSize</c> required to read the appended C8 slots.</summary>
    public const uint MinimumHostStructSize = 248;

    /// <summary>Offset of the <c>PlayerCommandSubmit</c> function pointer in <c>OreoHostApi</c>.</summary>
    public const uint SubmitOffset = 232;

    /// <summary>Offset of the <c>PlayerCommandPoll</c> function pointer in <c>OreoHostApi</c>.</summary>
    public const uint PollOffset = 240;

    /// <summary>Maximum terminal outcomes drained by one poll and reservable per runtime.</summary>
    public const int MaxOutcomes = (int)OreoPlayerCommand.MaxOutcomes;

    private readonly ExtensionContext _context;

    internal ExtensionPlayerCommands(ExtensionContext context)
    {
        _context = context ?? throw new ArgumentNullException(nameof(context));
    }

    /// <summary>True when the loaded host passes the full C8 player-command guard.</summary>
    public bool IsAvailable => _context.TryGetPlayerCommandHost(out _);

    /// <summary>Classified outcome of the most recent host operation.</summary>
    public OreoStatus LastStatus { get; private set; } = OreoStatus.Ok;

    /// <summary>
    /// Submits the stock Enter order: <paramref name="actorId"/> enters
    /// <paramref name="targetId"/> (the stock boarding/garrison order). Returns
    /// a tentative receipt; never throws.
    /// </summary>
    public PlayerCommandReceipt SubmitEnterTarget(ulong actorId, ulong targetId) =>
        Submit(PlayerCommandAction.EnterTarget, actorId, targetId);

    /// <summary>Submits the stock MoveToObject order; returns a tentative receipt; never throws.</summary>
    public PlayerCommandReceipt SubmitMoveToObject(ulong actorId, ulong targetId) =>
        Submit(PlayerCommandAction.MoveToObject, actorId, targetId);

    /// <summary>Submits the stock Stop order for <paramref name="actorId"/>; returns a tentative receipt; never throws.</summary>
    public PlayerCommandReceipt SubmitStop(ulong actorId) =>
        Submit(PlayerCommandAction.Stop, actorId, 0UL);

    /// <summary>
    /// Generic typed submission. Validates the mechanical argument shape
    /// locally (zero actor, target required for EnterTarget/MoveToObject,
    /// EnterTarget actor != target, Stop target must be zero), then calls the
    /// guarded host callback. Never throws; refusal returns a receipt with
    /// sequence zero and a classified <see cref="OreoStatus"/>.
    /// </summary>
    public PlayerCommandReceipt Submit(PlayerCommandAction action, ulong actorId, ulong targetId)
    {
        if (!IsWellFormed(action, actorId, targetId, out var shape))
        {
            LastStatus = shape;
            return LocalReceipt(shape);
        }
        if (!_context.TryGetPlayerCommandHost(out var host))
        {
            LastStatus = OreoStatus.Unsupported;
            return LocalReceipt(LastStatus);
        }
        OreoPlayerCommandReceipt native = default;
        int returnCode;
        try
        {
            returnCode = host->PlayerCommandSubmit(
                host->Ctx,
                (uint)action,
                OreoPlayerCommand.SchemaVersion,
                actorId,
                targetId,
                0u,
                &native);
        }
        catch (Exception)
        {
            LastStatus = OreoStatus.Internal;
            return LocalReceipt(LastStatus);
        }
        OreoStatus status = returnCode != 0 ? FromHostStatus(returnCode) : FromHostStatus(native.Status);
        uint sequence = returnCode != 0 ? 0u : native.Sequence;
        if (returnCode == 0 && status == OreoStatus.Ok && sequence == 0)
        {
            // Both channels must agree: Ok requires a reserved nonzero sequence.
            status = OreoStatus.Internal;
        }
        if (status != OreoStatus.Ok)
        {
            // A refused call never exposes/retains a reserved sequence.
            sequence = 0u;
        }
        LastStatus = status;
        return new PlayerCommandReceipt(sequence, status, returnCode != 0 ? 0 : native.Detail);
    }

    /// <summary>Non-throwing generic submission with a receipt out-parameter; true only when tentatively accepted.</summary>
    public bool TrySubmit(PlayerCommandAction action, ulong actorId, ulong targetId, out PlayerCommandReceipt receipt)
    {
        receipt = Submit(action, actorId, targetId);
        return receipt.Accepted;
    }

    /// <summary>
    /// Drains queued terminal outcomes for this runtime in resolution order.
    /// Throws <see cref="PlayerCommandHostException"/> when the guarded host
    /// is unavailable or reports an error; prefer <see cref="TryPoll"/> in
    /// frame hooks. An empty array means no command resolved since the last poll.
    /// </summary>
    public PlayerCommandOutcome[] Poll()
    {
        if (TryPoll(out var outcomes))
            return outcomes;
        throw new PlayerCommandHostException(
            LastStatus,
            $"{nameof(Poll)}: the player-command host is unavailable (status {LastStatus}).");
    }

    /// <summary>
    /// Non-throwing poll: returns true with zero or more terminal outcomes in
    /// resolution order, or false with an empty array when the guarded host is
    /// unavailable or reports an error. At most <see cref="MaxOutcomes"/>
    /// outcomes are returned per call. Outcomes for another runtime token are
    /// never returned or consumed.
    /// </summary>
    public bool TryPoll(out PlayerCommandOutcome[] outcomes)
    {
        outcomes = Array.Empty<PlayerCommandOutcome>();
        if (!_context.TryGetPlayerCommandHost(out var host))
        {
            LastStatus = OreoStatus.Unsupported;
            return false;
        }
        var raw = new OreoPlayerCommandOutcome[MaxOutcomes];
        int written;
        fixed (OreoPlayerCommandOutcome* buffer = raw)
        {
            written = host->PlayerCommandPoll(host->Ctx, buffer, (uint)raw.Length);
        }
        if (written < 0)
        {
            LastStatus = FromHostStatus(written);
            return false;
        }
        if (written > raw.Length)
        {
            LastStatus = OreoStatus.Internal;
            return false;
        }
        if (written == 0)
        {
            LastStatus = OreoStatus.Ok;
            return true;
        }
        var list = new List<PlayerCommandOutcome>(written);
        for (var i = 0; i < written; i++)
        {
            var item = raw[i];
            var kind = item.Status == 0
                ? PlayerCommandOutcomeKind.Executed
                : item.Status == (int)OreoStatus.Refused
                    ? PlayerCommandOutcomeKind.Refused
                    : PlayerCommandOutcomeKind.Unknown;
            list.Add(new PlayerCommandOutcome(
                kind,
                item.Sequence,
                item.ActionId,
                kind switch
                {
                    PlayerCommandOutcomeKind.Executed => OreoStatus.Ok,
                    PlayerCommandOutcomeKind.Refused => OreoStatus.Refused,
                    _ => OreoStatus.Internal,
                },
                (PlayerCommandRefusal)item.Detail,
                item.Frame));
        }
        LastStatus = OreoStatus.Ok;
        outcomes = list.ToArray();
        return true;
    }

    private static bool IsWellFormed(PlayerCommandAction action, ulong actorId, ulong targetId, out OreoStatus status)
    {
        status = OreoStatus.Ok;
        if (actorId == 0)
        {
            status = OreoStatus.InvalidArgument;
            return false;
        }
        switch (action)
        {
            case PlayerCommandAction.EnterTarget:
                if (targetId == 0 || targetId == actorId)
                {
                    status = OreoStatus.InvalidArgument;
                    return false;
                }
                return true;
            case PlayerCommandAction.MoveToObject:
                if (targetId == 0)
                {
                    status = OreoStatus.InvalidArgument;
                    return false;
                }
                return true;
            case PlayerCommandAction.Stop:
                if (targetId != 0)
                {
                    status = OreoStatus.InvalidArgument;
                    return false;
                }
                return true;
            default:
                status = OreoStatus.Unsupported;
                return false;
        }
    }

    private static PlayerCommandReceipt LocalReceipt(OreoStatus status) => new(0u, status, 0);

    private static OreoStatus FromHostStatus(long status)
    {
        if (status < 0)
        {
            if (status == long.MinValue)
                return OreoStatus.Internal;
            status = -status;
        }
        return status switch
        {
            0 => OreoStatus.Ok,
            1 => OreoStatus.InvalidArgument,
            2 => OreoStatus.NotFound,
            3 => OreoStatus.Gone,
            4 => OreoStatus.Refused,
            5 => OreoStatus.Unsupported,
            6 => OreoStatus.Limit,
            7 => OreoStatus.VersionMismatch,
            8 => OreoStatus.Internal,
            9 => OreoStatus.Disabled,
            _ => OreoStatus.Internal,
        };
    }
}

public sealed unsafe partial class ExtensionContext
{
    private ExtensionPlayerCommands? _playerCommands;

    /// <summary>
    /// C8 / GP-B08 generic authoritative replicated player-command channel.
    /// Always non-null; check <see cref="ExtensionPlayerCommands.IsAvailable"/>
    /// or call <see cref="ExtensionPlayerCommands.TryPoll"/> to detect an older
    /// host. Legacy hosts are never read past offset 231.
    /// </summary>
    public ExtensionPlayerCommands PlayerCommands => _playerCommands ??= new ExtensionPlayerCommands(this);

    /// <summary>
    /// Guard evaluated before any appended C8 slot is read: non-null host,
    /// <c>StructSize &gt;= 248</c>, ABI major 1,
    /// <see cref="OreoHostCapabilities.ReplicatedPlayerCommandV1"/> (bit 5)
    /// and non-null PlayerCommandSubmit/PlayerCommandPoll callbacks.
    /// </summary>
    internal bool TryGetPlayerCommandHost(out OreoHostApi* host)
    {
        host = _host;
        if (host == null) return false;
        if (host->StructSize < ExtensionPlayerCommands.MinimumHostStructSize) return false;
        if ((host->AbiVersion >> 16) != OreoAbi.AbiMajor) return false;
        if ((host->Capabilities & OreoHostCapabilities.ReplicatedPlayerCommandV1) == 0) return false;
        if (host->PlayerCommandSubmit == null) return false;
        if (host->PlayerCommandPoll == null) return false;
        return true;
    }
}

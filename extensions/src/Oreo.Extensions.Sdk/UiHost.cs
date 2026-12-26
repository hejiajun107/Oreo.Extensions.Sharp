using System;

namespace Oreo.Extensions;

/// <summary>
/// Managed view of the 16-byte native <c>OreoUiScreenInfo</c> filled by the
/// append-only Round 60 <c>UiScreenInfo</c> host callback (HostApi offset 136).
/// <para>
/// <see cref="Width"/> and <see cref="Height"/> are the match frame/source
/// pixel viewport (not window or logical pixels). <see cref="Generation"/> is
/// owned by the app host and changes on first activation, reset, match
/// teardown/new match, viewport size change or quarantine. When it changes the
/// extension must discard its local <see cref="UiBridge"/> state and send the
/// whole tree again. <see cref="Flags"/> bit 0 is <see cref="ActiveFlag"/>:
/// while it is clear the extension UI surface is inactive and the host reports
/// <c>Width == Height == 0</c>.
/// </para>
/// </summary>
public readonly record struct UiScreenInfo(uint Width, uint Height, uint Generation, uint Flags)
{
    /// <summary>Bit 0 of <see cref="Flags"/>: the extension UI surface is active for this generation.</summary>
    public const uint ActiveFlag = 1u;

    /// <summary>True when <see cref="ActiveFlag"/> is set in <see cref="Flags"/>.</summary>
    public bool Active => (Flags & ActiveFlag) != 0;

    /// <summary>True when the host reports a zero-sized viewport.</summary>
    public bool IsEmpty => Width == 0 && Height == 0;
}

/// <summary>Status enum carried by <see cref="UiHostException"/>; always one of the <see cref="OreoStatus"/> values.</summary>
public sealed class UiHostException : InvalidOperationException
{
    public UiHostException(OreoStatus status, string message)
        : base(message)
    {
        Status = status;
    }

    /// <summary>Classified failure: the host's status code, or <see cref="OreoStatus.Unsupported"/> when the guarded UI host is unavailable.</summary>
    public OreoStatus Status { get; }
}

/// <summary>
/// Guarded C# facade over the four append-only Round 60 <c>OreoHostApi</c> UI
/// callbacks (offsets 112..136 of the 144-byte host struct):
/// <c>UiSubmit</c> (112), <c>UiPollInput</c> (120), <c>UiReset</c> (128) and
/// <c>UiScreenInfo</c> (136). Obtain it through <see cref="ExtensionContext.Ui"/>.
/// <para>
/// <b>Guard.</b> Every entry point first validates the host without touching
/// any offset at or beyond 112: the <c>OreoHostApi*</c> must be non-null, the
/// host's self-described <c>StructSize</c> must be at least 144, the ABI major
/// (<c>AbiVersion &gt;&gt; 16</c>) must be 1, the host must advertise
/// <see cref="OreoHostCapabilities.UiV1"/> (<see cref="OreoAbi.HostCapabilityUiV1"/>)
/// in <c>Capabilities</c>, and all four UI callback slots must be non-null.
/// A 112-byte pre-Round-60 host, a zero-initialized host, a version-mismatched
/// host, a host without the capability bit, a null host and a 144-byte host
/// with any null UI slot are all rejected deterministically before any field
/// at offset 112 or later is read. <c>Try*</c> methods then return
/// <see cref="OreoStatus.Unsupported"/> (or <c>false</c>) without calling the
/// host; the throwing methods raise <see cref="UiHostException"/> with
/// <see cref="UiHostException.Status"/> = <see cref="OreoStatus.Unsupported"/>.
/// </para>
/// <para>
/// <b>Threading.</b> The wrapper keeps only the synchronous raw host pointer
/// owned by <see cref="ExtensionContext"/>: call it from an existing component
/// hook on the hook thread (for example <c>OnFrame</c>). Nothing here is
/// asynchronous or thread-safe, and no managed pointer is retained by the host
/// across calls. The host callbacks are pure mailbox/codec operations; they
/// never touch the renderer or the real GUI tree.
/// </para>
/// <para>
/// <b>Status codes.</b> Transport methods reuse <see cref="OreoStatus"/>:
/// <c>Ok = 0</c>, <c>InvalidArgument = 1</c>, <c>Refused = 4</c>,
/// <c>Limit = 6</c>, <c>VersionMismatch = 7</c>, <c>Disabled = 9</c>;
/// <see cref="OreoStatus.Unsupported"/> (5) is returned when the guard rejects
/// the host. Unknown, negative-submit or out-of-range host statuses are
/// reported as <see cref="OreoStatus.Internal"/> and never treated as success.
/// </para>
/// </summary>
public sealed unsafe class ExtensionUi
{
    /// <summary>Minimum <c>OreoHostApi.StructSize</c> required to read offsets 112..143.</summary>
    public const uint MinimumHostStructSize = 144;

    /// <summary>Offset of the <c>UiSubmit</c> function pointer in <c>OreoHostApi</c>.</summary>
    public const uint UiSubmitOffset = 112;

    /// <summary>Offset of the <c>UiPollInput</c> function pointer in <c>OreoHostApi</c>.</summary>
    public const uint UiPollInputOffset = 120;

    /// <summary>Offset of the <c>UiReset</c> function pointer in <c>OreoHostApi</c>.</summary>
    public const uint UiResetOffset = 128;

    /// <summary>Offset of the <c>UiScreenInfo</c> function pointer in <c>OreoHostApi</c>.</summary>
    public const uint UiScreenInfoOffset = 136;

    /// <summary>Maximum number of 32-byte event records the host returns from one poll batch.</summary>
    public const int MaxPolledEventsPerBatch = 64;

    /// <summary>Largest valid VUI1 Events frame accepted by <see cref="PollUiInput"/>: 20 + 32 * 64 = 2068 bytes.</summary>
    public const int MaxEventsFrameBytes = UiProtocol.FrameHeaderSize + UiProtocol.EventRecordSize * MaxPolledEventsPerBatch;

    /// <summary>Hard cap on full event batches drained by one <see cref="Pump"/> call.</summary>
    public const int MaxEventBatchesPerPump = 8;

    private const int PollAttempts = 3;
    private readonly ExtensionContext _context;
    private UiBridge? _bridge;
    private uint _generation;
    private bool _ready;
    private bool _resetPending;
    private uint _resetWaitGeneration;

    internal ExtensionUi(ExtensionContext context)
    {
        _context = context ?? throw new ArgumentNullException(nameof(context));
    }

    /// <summary>
    /// True when the loaded host passes the full UI v1 guard: non-null host,
    /// <c>StructSize &gt;= 144</c>, ABI major 1, <see cref="OreoHostCapabilities.UiV1"/>
    /// capability bit set and all four UI callback slots non-null. Legacy
    /// 112-byte hosts answer false without any offset &gt;= 112 being read.
    /// </summary>
    public bool IsAvailable => _context.TryGetUiHost(out _);

    /// <summary>Generation of the currently bound <see cref="ExtensionUi"/> session (0 before the first successful <see cref="Pump"/> or after reset).</summary>
    public uint Generation => _generation;

    /// <summary>True while <see cref="Pump"/> holds a bound bridge for the active host generation.</summary>
    public bool IsReady => _ready;

    /// <summary>
    /// True after a reset was successfully queued with <c>UiReset</c> until
    /// <c>UiScreenInfo</c> reports a generation newer than the one sampled
    /// immediately before that reset. While pending, <see cref="Pump"/>
    /// returns false without rebuilding, polling or submitting, so a fresh
    /// full tree is never queued behind the unprocessed reset or sent to the
    /// old populated surface. Cleared when the generation advances or the
    /// surface is observed inactive.
    /// </summary>
    public bool IsResetPending => _resetPending;

    /// <summary>
    /// Classified outcome of the most recent <see cref="Pump"/> call:
    /// <see cref="OreoStatus.Ok"/> when it succeeded or the surface was
    /// inactive; <see cref="OreoStatus.Unsupported"/> when the guarded host is
    /// unavailable; otherwise the failing transport status. While
    /// <see cref="IsResetPending"/> is true it keeps the failure status that
    /// triggered the reset (for example <see cref="OreoStatus.Disabled"/> for
    /// quarantine, <see cref="OreoStatus.Limit"/> for a rejected submit, or
    /// <see cref="OreoStatus.Internal"/> for a malformed Events frame).
    /// </summary>
    public OreoStatus LastStatus { get; private set; } = OreoStatus.Ok;

    /// <summary>
    /// Queries the host screen info through <c>UiScreenInfo</c>. Returns false
    /// without touching any callback when the guard rejects the host or the
    /// callback reports a non-zero status. On success <paramref name="screenInfo"/>
    /// is the full 16-byte view: frame-pixel viewport width/height, the host
    /// generation and the flags (bit 0 = Active).
    /// </summary>
    public bool TryGetScreenInfo(out UiScreenInfo screenInfo) =>
        TryReadScreenInfo(out screenInfo) == OreoStatus.Ok;

    /// <summary>
    /// Host-reported resolution status of a typed local asset handle for the
    /// currently bound bridge generation, without polled events being
    /// consumed by the caller (<see cref="Pump"/> dispatches them into the
    /// bound <see cref="UiBridge"/> first). Returns false when no bridge is
    /// bound yet (before the first successful <see cref="Pump"/> or after a
    /// reset); <paramref name="status"/> is then the handle's local status:
    /// <see cref="UiImageStatus.Invalid"/> for a malformed handle or
    /// <see cref="UiImage.None"/>, <see cref="UiImageStatus.Unsupported"/> for
    /// a well-formed unsupported format, else <see cref="UiImageStatus.Pending"/>.
    /// </summary>
    public bool TryGetImageStatus(UiImage image, out UiImageStatus status)
    {
        var bridge = _bridge;
        if (bridge != null && _ready)
            return bridge.TryGetImageStatus(image, out status);
        status = LocalImageStatus(image);
        return false;
    }

    /// <summary>
    /// Host-reported facts about a typed local asset handle: status, decoded
    /// pixel dimensions and total frame count. Returns false when no bridge is
    /// bound yet (the status is then the local status, as in
    /// <see cref="TryGetImageStatus"/>, and dimensions are zero), or for
    /// <see cref="UiImage.None"/>.
    /// </summary>
    public bool TryGetImageInfo(UiImage image, out UiImageInfo info)
    {
        var bridge = _bridge;
        if (bridge != null && _ready)
            return bridge.TryGetImageInfo(image, out info);
        info = new UiImageInfo(LocalImageStatus(image), 0, 0, 0);
        return false;
    }

    private static UiImageStatus LocalImageStatus(UiImage image)
    {
        if (image.IsNone || !image.IsValid)
            return UiImageStatus.Invalid;
        return image.Kind == UiImageKind.Unsupported ? UiImageStatus.Unsupported : UiImageStatus.Pending;
    }

    /// <summary>
    /// Queries the host screen info through <c>UiScreenInfo</c>. Throws
    /// <see cref="UiHostException"/> with <see cref="OreoStatus.Unsupported"/>
    /// when the guard rejects the host, or with the classified callback status
    /// when the host returns a non-zero status.
    /// </summary>
    public UiScreenInfo GetUiScreenInfo()
    {
        var status = TryReadScreenInfo(out var info);
        if (status != OreoStatus.Ok)
            throw Failure(status, "UiScreenInfo");
        return info;
    }

    /// <summary>
    /// Submits one complete VUI1 Submit frame through <c>UiSubmit(ctx, frame, len)</c>.
    /// The host copies what it keeps before returning; the pinned span pointer
    /// is never retained. Returns <see cref="OreoStatus.Ok"/> when the frame
    /// was accepted into the bounded pending queue, <see cref="OreoStatus.InvalidArgument"/>
    /// for a malformed wire frame, <see cref="OreoStatus.Refused"/> when this
    /// runtime is not the UI owner or the UI is closing/inactive,
    /// <see cref="OreoStatus.Limit"/> when the queue/byte budget is exhausted,
    /// <see cref="OreoStatus.VersionMismatch"/> for an unsupported VUI1 version,
    /// <see cref="OreoStatus.Disabled"/> when the host quarantined the UI, or
    /// <see cref="OreoStatus.Unsupported"/> when the host guard failed (no
    /// callback is called in that case). An empty frame is rejected locally as
    /// <see cref="OreoStatus.InvalidArgument"/> without calling the host.
    /// <para>
    /// Acceptance is only "queued"; semantic validation against the live host
    /// nodes happens when the app applies the frame at its next render
    /// boundary. A failed apply clears the overlay, increments the host
    /// generation and requires a fresh full tree.
    /// </para>
    /// </summary>
    public OreoStatus TryUiSubmit(ReadOnlySpan<byte> frame)
    {
        if (!_context.TryGetUiHost(out var host))
            return OreoStatus.Unsupported;
        if (frame.IsEmpty)
            return OreoStatus.InvalidArgument;
        fixed (byte* framePtr = frame)
        {
            return FromHostStatus(host->UiSubmit(host->Ctx, framePtr, (uint)frame.Length));
        }
    }

    /// <summary>
    /// Throwing counterpart of <see cref="TryUiSubmit"/>: returns normally
    /// only when the VUI1 Submit frame was accepted; otherwise throws
    /// <see cref="UiHostException"/> carrying the classified status.
    /// </summary>
    public void UiSubmit(ReadOnlySpan<byte> frame)
    {
        var status = TryUiSubmit(frame);
        if (status != OreoStatus.Ok)
            throw Failure(status, "UiSubmit");
    }

    /// <summary>
    /// Low-level two-call poll through <c>UiPollInput(ctx, out, cap)</c>.
    /// <para>
    /// On <see cref="OreoStatus.Ok"/>, <paramref name="required"/> is the byte
    /// size of the VUI1 Events frame at the front of the queue
    /// (<c>20 + 32*n</c> for up to 64 events), or 0 when the queue is empty.
    /// When <paramref name="required"/> is positive and
    /// <c>buffer.Length &gt;= required</c>, the host copies exactly that frame
    /// into <paramref name="buffer"/> and dequeues those events in the same
    /// call. When the buffer is too small (including an empty buffer, which
    /// passes a null pointer with capacity 0) nothing is copied and nothing is
    /// dequeued; call again with a buffer of at least <paramref name="required"/>
    /// bytes. A negative host return is mapped to its classified
    /// <see cref="OreoStatus"/>; <see cref="OreoStatus.Unsupported"/> means the
    /// host guard failed and no callback was called.
    /// </para>
    /// </summary>
    public OreoStatus TryPollUiInput(Span<byte> buffer, out int required)
    {
        required = 0;
        if (!_context.TryGetUiHost(out var host))
            return OreoStatus.Unsupported;
        int raw;
        if (buffer.IsEmpty)
        {
            raw = host->UiPollInput(host->Ctx, null, 0);
        }
        else
        {
            fixed (byte* outPtr = buffer)
            {
                raw = host->UiPollInput(host->Ctx, outPtr, (uint)buffer.Length);
            }
        }
        if (raw < 0)
            return FromHostStatus(raw);
        required = raw;
        return OreoStatus.Ok;
    }

    /// <summary>
    /// Convenience poll that returns a complete VUI1 Events frame
    /// (<c>20 + 32*n</c> bytes, at most <see cref="MaxEventsFrameBytes"/>), or
    /// null when the host event queue is empty. Queries the required size with
    /// a zero-capacity call, allocates once, then copies in a second call; at
    /// most three size/copy attempts are made if the queue grows between the
    /// calls. Throws <see cref="UiHostException"/> with
    /// <see cref="OreoStatus.Unsupported"/> when the guard rejects the host,
    /// the classified transport status on a negative host return, or
    /// <see cref="OreoStatus.Internal"/> when the host reports a size that is
    /// not a valid Events frame length or keeps changing beyond the cap.
    /// </summary>
    public byte[]? PollUiInput()
    {
        var status = TryPollEventsFrame(out var frame);
        if (status != OreoStatus.Ok)
            throw Failure(status, "UiPollInput");
        return frame;
    }

    /// <summary>
    /// Resets this runtime's UI session through <c>UiReset(ctx)</c>. On
    /// <see cref="OreoStatus.Ok"/> the local session (<see cref="IsReady"/>,
    /// <see cref="Generation"/> and the bound <see cref="UiBridge"/>) is
    /// discarded and <see cref="IsResetPending"/> is armed: the pre-reset
    /// generation is sampled from <c>UiScreenInfo</c> before the host call, and
    /// <see cref="Pump"/> then refuses to rebuild, poll or submit until the host
    /// reports a newer generation (the render boundary processed the reset and
    /// removed the old overlay). The host clears pending submits/events, clears
    /// quarantine, removes this owner's nodes and increments the generation at
    /// the next render boundary. Statuses: <see cref="OreoStatus.Ok"/>,
    /// <see cref="OreoStatus.Refused"/> for a non-owner/closing host,
    /// <see cref="OreoStatus.VersionMismatch"/>, <see cref="OreoStatus.Disabled"/>,
    /// or <see cref="OreoStatus.Unsupported"/> when the guard failed. A non-Ok
    /// status queues no reset and leaves the pending gate and session unchanged.
    /// </summary>
    public OreoStatus TryUiReset()
    {
        if (!_context.TryGetUiHost(out var host))
            return OreoStatus.Unsupported;
        // Sample the generation BEFORE queuing the reset. The render boundary
        // cannot process this reset before the host call below, so the next
        // generation change seen through UiScreenInfo means the boundary ran
        // and the old overlay is gone. This also captures a quarantine/overflow
        // generation bump that already happened before the reset request.
        var baseline = _generation;
        if (TryReadScreenInfo(out var beforeReset) == OreoStatus.Ok)
            baseline = beforeReset.Generation;
        else if (baseline == 0 && _resetPending)
            baseline = _resetWaitGeneration;
        var status = FromHostStatus(host->UiReset(host->Ctx));
        if (status == OreoStatus.Ok)
        {
            ResetSession();
            _resetPending = true;
            _resetWaitGeneration = baseline;
        }
        return status;
    }

    /// <summary>Throwing counterpart of <see cref="TryUiReset"/>.</summary>
    public void UiReset()
    {
        var status = TryUiReset();
        if (status != OreoStatus.Ok)
            throw Failure(status, "UiReset");
    }

    /// <summary>
    /// High-level, reflection-free pump for a component hook such as
    /// <c>OnFrame</c>. Typical use is <c>_context.Ui.Pump(BuildRoot)</c>.
    /// <para>
    /// One call performs: (1) <c>UiScreenInfo</c>; if the host guard fails or
    /// the surface is inactive it returns false and drops session readiness;
    /// (2) if this is the first call for the reported generation, or the
    /// generation changed (reset, viewport change, new match, quarantine,
    /// apply failure), builds a fresh <see cref="UiBridge"/> over
    /// <c>buildRoot()</c> so the next Sync sends the whole tree with serials
    /// starting at 1; while a queued reset is still pending
    /// (<see cref="IsResetPending"/>) and the generation has not advanced since
    /// the reset was requested, the call returns false immediately without
    /// rebuilding, polling, resetting or submitting; (3) drains queued VUI1
    /// Events frames (up to
    /// <see cref="MaxEventBatchesPerPump"/> full batches) and dispatches every
    /// event through <see cref="UiBridge.Dispatch"/>, which may invoke
    /// <c>UiNode.OnClick</c> handlers immediately; (4) calls
    /// <see cref="UiBridge.Sync"/> and, when it yields ops, encodes one VUI1
    /// Submit frame and calls <c>UiSubmit</c>.
    /// </para>
    /// <para>
    /// Returns true when the surface is active and either no ops were needed
    /// or the submit was accepted. Returns false when the host is unavailable,
    /// the surface is inactive, a transport call failed, or the host rejected
    /// the submit. Three failures request a reset and enter the generation-wait
    /// gate: a poll returning <see cref="OreoStatus.Disabled"/> (the host
    /// quarantined the UI after an apply failure or queue/event overflow; the
    /// owner must call <c>UiReset</c> to clear quarantine), a polled frame that
    /// is not a decodable VUI1 Events frame (<see cref="OreoStatus.Internal"/>),
    /// and any rejected submit (for example <see cref="OreoStatus.Limit"/> or
    /// <see cref="OreoStatus.Refused"/>). The local bridge/serials are dropped,
    /// <c>UiReset</c> is requested, and the next Pumps return false without
    /// rebuilding or submitting until <c>UiScreenInfo</c> reports a newer
    /// generation (the render boundary removed the old overlay). When the
    /// surface is observed inactive the pending gate is cleared. Exceptions
    /// thrown by user callbacks or by <see cref="UiBridge.Sync"/> propagate;
    /// Sync stays transactional.
    /// <para>
    /// Reentrancy: an <see cref="UiNode.OnClick"/> handler invoked while
    /// dispatching a polled event may itself call <see cref="TryUiReset"/> or
    /// <see cref="UiReset"/>. On a successful reset the handler has already
    /// discarded the bound bridge and armed the generation-wait gate, so Pump
    /// stops immediately after that dispatch (remaining events in the batch
    /// and any resulting diff are abandoned), does not call
    /// <see cref="UiBridge.Sync"/> or <c>UiSubmit</c> for the invalidated
    /// session, reports <see cref="OreoStatus.Ok"/> as
    /// <see cref="LastStatus"/> and returns false. The next Pumps wait for the
    /// boundary generation bump and then rebuild and resubmit from root
    /// exactly once. A reset attempt that is refused leaves the session bound
    /// and Pump continues normally.
    /// </para>
    /// </summary>
    public bool Pump(Func<UiNode> buildRoot)
    {
        ArgumentNullException.ThrowIfNull(buildRoot);

        var screenStatus = TryReadScreenInfo(out var screen);
        if (screenStatus != OreoStatus.Ok)
        {
            _ready = false;
            LastStatus = screenStatus;
            return false;
        }
        if (!screen.Active)
        {
            _ready = false;
            _resetPending = false;
            _resetWaitGeneration = 0;
            LastStatus = OreoStatus.Ok;
            return false;
        }

        if (_resetPending)
        {
            if (screen.Generation == _resetWaitGeneration)
            {
                // A reset is queued but the render boundary has not removed
                // the old overlay / bumped the generation yet. Rebuilding or
                // submitting now would queue a fresh full Create tree behind
                // the unprocessed Reset (or into the old populated serials).
                _ready = false;
                return false;
            }
            _resetPending = false;
            _resetWaitGeneration = 0;
        }

        if (!_ready || _bridge == null || screen.Generation != _generation)
        {
            _bridge = new UiBridge(buildRoot());
            _generation = screen.Generation;
            _ready = true;
        }
        // Hold the bound session locally across Dispatch: an OnClick handler
        // may call TryUiReset()/UiReset(), which clears _bridge and arms the
        // generation-wait gate. We never dereference _bridge again after a
        // possible user callback without comparing it with this local.
        var bridge = _bridge!;

        for (var batch = 0; batch < MaxEventBatchesPerPump; batch++)
        {
            var pollStatus = TryPollEventsFrame(out var eventBytes);
            if (pollStatus != OreoStatus.Ok)
            {
                if (pollStatus == OreoStatus.Disabled)
                {
                    // Host quarantined the UI (apply failure or queue/event
                    // overflow). Polling alone never clears quarantine: request
                    // the owner reset and wait for the boundary generation bump
                    // before rebuilding. TryUiReset() ignores nothing here.
                    return PauseForReset(OreoStatus.Disabled);
                }
                _ready = false;
                LastStatus = pollStatus;
                return false;
            }
            if (eventBytes == null)
                break;
            if (!UiWire.TryDecode(eventBytes, out var decoded, out _) || decoded is not UiEventFrame events)
            {
                // The host is the trusted producer of Events frames; a frame
                // that does not decode as VUI1 Events is a protocol failure.
                // Drop the local session and ask for a reset; the next Pump
                // rebuilds from root only once the boundary bumps generation.
                return PauseForReset(OreoStatus.Internal);
            }
            foreach (var ev in events.Events)
            {
                bridge.Dispatch(ev);
                if (_resetPending || !ReferenceEquals(_bridge, bridge) || !_ready)
                {
                    // The handler reset the UI session. The local bridge is
                    // stale (successful reset already dropped it), the host
                    // reset is queued and the boundary will bump generation.
                    // Do not dispatch more stale events, Sync the dead model
                    // or submit a diff for the old session.
                    _ready = false;
                    LastStatus = OreoStatus.Ok;
                    return false;
                }
            }
            // The host returns up to 64 events per call; a shorter batch means
            // the front of the queue was drained.
            if (eventBytes.Length < MaxEventsFrameBytes)
                break;
        }

        // Defensive re-check before Sync/Submit: if anything invalidated the
        // bound session while events were being dispatched, bail cleanly.
        if (_resetPending || !ReferenceEquals(_bridge, bridge) || !_ready)
        {
            _ready = false;
            LastStatus = OreoStatus.Ok;
            return false;
        }

        var frame = bridge.Sync();
        if (frame.Ops.Count == 0)
        {
            LastStatus = OreoStatus.Ok;
            return true;
        }

        var encoded = UiWire.Encode(frame);
        var submitStatus = TryUiSubmit(encoded);
        if (submitStatus == OreoStatus.Ok)
        {
            LastStatus = OreoStatus.Ok;
            return true;
        }

        // Rejected submit: the host did not accept this diff. Discard local
        // serial/frame state and ask for a reset; the next Pump sends a fresh
        // full tree only once the boundary has processed the reset and bumped
        // the generation (never against the old populated serials).
        return PauseForReset(submitStatus);
    }

    /// <summary>
    /// Failure-path reset: call <see cref="TryUiReset"/> (which on Ok discards
    /// the session and arms the generation-wait gate using the pre-reset
    /// generation), then report <paramref name="failure"/> as the pump status.
    /// If the reset itself was refused/unavailable no reset is queued and no
    /// generation bump is guaranteed; only the local session is dropped.
    /// </summary>
    private bool PauseForReset(OreoStatus failure)
    {
        var resetStatus = TryUiReset();
        if (resetStatus != OreoStatus.Ok)
        {
            ResetSession();
            _resetPending = false;
            _resetWaitGeneration = 0;
        }
        LastStatus = failure;
        return false;
    }

    private OreoStatus TryReadScreenInfo(out UiScreenInfo screenInfo)
    {
        screenInfo = default;
        if (!_context.TryGetUiHost(out var host))
            return OreoStatus.Unsupported;
        OreoUiScreenInfo raw = default;
        var status = FromHostStatus(host->UiScreenInfo(host->Ctx, &raw));
        if (status != OreoStatus.Ok)
            return status;
        screenInfo = new UiScreenInfo(raw.Width, raw.Height, raw.Generation, raw.Flags);
        return OreoStatus.Ok;
    }

    private OreoStatus TryPollEventsFrame(out byte[]? frame)
    {
        frame = null;
        if (!_context.TryGetUiHost(out _))
            return OreoStatus.Unsupported;
        for (var attempt = 0; attempt < PollAttempts; attempt++)
        {
            var status = TryPollUiInput(Span<byte>.Empty, out var required);
            if (status != OreoStatus.Ok)
                return status;
            if (required == 0)
                return OreoStatus.Ok;
            if (!IsValidEventsFrameLength(required))
                return OreoStatus.Internal;
            var buffer = new byte[required];
            status = TryPollUiInput(buffer, out var written);
            if (status != OreoStatus.Ok)
                return status;
            if (written == 0)
                return OreoStatus.Ok;
            if (written > buffer.Length)
            {
                // The queue grew between the size query and the copy; nothing
                // was copied/dequeued, so retry with the newly reported size.
                if (IsValidEventsFrameLength(written))
                    continue;
                return OreoStatus.Internal;
            }
            if (!IsValidEventsFrameLength(written))
                return OreoStatus.Internal;
            frame = written == buffer.Length ? buffer : buffer.AsSpan(0, written).ToArray();
            return OreoStatus.Ok;
        }
        return OreoStatus.Internal;
    }

    private void ResetSession()
    {
        _bridge = null;
        _generation = 0;
        _ready = false;
    }

    private static bool IsValidEventsFrameLength(int length) =>
        length >= UiProtocol.FrameHeaderSize &&
        length <= MaxEventsFrameBytes &&
        (length - UiProtocol.FrameHeaderSize) % UiProtocol.EventRecordSize == 0;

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

    private UiHostException Failure(OreoStatus status, string operation)
    {
        if (status == OreoStatus.Unsupported)
        {
            return new UiHostException(
                OreoStatus.Unsupported,
                $"{operation}: the UI v1 host bridge is unavailable. It requires a non-null OreoHostApi with StructSize >= {MinimumHostStructSize}, ABI major {OreoAbi.AbiMajor}, the HostCapabilityUiV1/OreoHostCapabilities.UiV1 capability bit, and non-null UiSubmit, UiPollInput, UiReset and UiScreenInfo callbacks. No UI callback was invoked.");
        }
        return new UiHostException(status, $"{operation} failed with status {status} ({(int)status}).");
    }
}

public sealed unsafe partial class ExtensionContext
{
    private ExtensionUi? _ui;

    /// <summary>
    /// Round 60: guarded UI v1 facade over the append-only host callbacks
    /// <c>UiSubmit</c>, <c>UiPollInput</c>, <c>UiReset</c> and
    /// <c>UiScreenInfo</c>. Always non-null; check <see cref="ExtensionUi.IsAvailable"/>
    /// or call <see cref="ExtensionUi.TryGetScreenInfo"/> to detect an older
    /// host. A legacy 112-byte host is never read past offset 111.
    /// </summary>
    public ExtensionUi Ui => _ui ??= new ExtensionUi(this);

    /// <summary>
    /// Round 60 guard, evaluated before any appended UI slot is read:
    /// non-null host, <c>StructSize &gt;= 144</c>, ABI major 1, the
    /// <see cref="OreoHostCapabilities.UiV1"/> capability bit, and all four UI
    /// callbacks non-null. Mirrors the Round 59 F3 <c>IniValue</c> guard.
    /// </summary>
    internal bool TryGetUiHost(out OreoHostApi* host)
    {
        host = _host;
        if (host == null) return false;
        if (host->StructSize < ExtensionUi.MinimumHostStructSize) return false;
        if ((host->AbiVersion >> 16) != OreoAbi.AbiMajor) return false;
        if ((host->Capabilities & OreoHostCapabilities.UiV1) == 0) return false;
        if (host->UiSubmit == null) return false;
        if (host->UiPollInput == null) return false;
        if (host->UiReset == null) return false;
        if (host->UiScreenInfo == null) return false;
        return true;
    }
}

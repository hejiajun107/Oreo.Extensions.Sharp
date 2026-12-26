using System;
using System.Collections.Generic;

namespace Oreo.Extensions;

/// <summary>Kind of a <see cref="GestureEvent"/> (schema <c>OreoLocalGesture.Kind*</c>).</summary>
public enum GestureEventKind : uint
{
    /// <summary>Not a known kind (reserved for forward compatibility; the host never sends it).</summary>
    Unknown = 0,
    /// <summary>A button went down.</summary>
    Down = 1,
    /// <summary>The pointer moved; <see cref="GestureEvent.Button"/> is the most recently pressed button still held, or <see cref="GestureButton.None"/>.</summary>
    Move = 2,
    /// <summary>A button came up.</summary>
    Up = 3,
    /// <summary>Terminal cancellation of an in-flight observed/captured gesture (blur, pause/menu/modal, chat edit, scenario teardown, runtime unload or explicit cancel).</summary>
    Cancel = 4,
}

/// <summary>Mouse button carried by a gesture event (schema <c>OreoLocalGesture.Button*</c>).</summary>
public enum GestureButton : uint
{
    /// <summary>No button (hover move, or a cancel with no held button).</summary>
    None = 0,
    /// <summary>Left button.</summary>
    Left = 1,
    /// <summary>Right button.</summary>
    Right = 2,
    /// <summary>Middle button.</summary>
    Middle = 3,
}

/// <summary>Optional held modifiers reported with a gesture event (<see cref="OreoLocalGesture.Modifier*"/>).</summary>
[Flags]
public enum GestureModifiers : uint
{
    /// <summary>No modifier held.</summary>
    None = 0,
    /// <summary>Shift held (bit 0).</summary>
    Shift = 1,
    /// <summary>Ctrl held (bit 1).</summary>
    Control = 2,
    /// <summary>Alt held (bit 2).</summary>
    Alt = 4,
    /// <summary>Super/Windows held (bit 3).</summary>
    Super = 8,
}

/// <summary>
/// One generic local pointer event delivered to a managed extension (C6).
/// Events arrive in FIFO order from <see cref="ExtensionLocalGestures.Poll"/> /
/// <see cref="ExtensionLocalGestures.TryPoll"/>: <see cref="GestureEventKind.Down"/>,
/// zero or more <see cref="GestureEventKind.Move"/>, then exactly one terminal
/// <see cref="GestureEventKind.Up"/> or <see cref="GestureEventKind.Cancel"/>.
/// <para>
/// <see cref="X"/> and <see cref="Y"/> are frame-pixel coordinates (the same
/// space as extension overlay nodes). <see cref="TimestampMicros"/> is a
/// local monotonic microsecond timestamp (never wall-clock time) and
/// <see cref="Frame"/> is the simulation frame the pointer event belonged to.
/// <see cref="Token"/> is the subscription/capture token returned by
/// <see cref="ExtensionLocalGestures.Subscribe"/>; pass it back through the
/// facade for <c>TryCapture</c>/<c>Release</c>. <see cref="PointerId"/> is
/// <see cref="OreoLocalGesture.PointerMouse"/> for the desktop mouse.
/// </para>
/// </summary>
public readonly record struct GestureEvent(
    GestureEventKind Kind,
    GestureButton Button,
    GestureModifiers Modifiers,
    int X,
    int Y,
    ulong TimestampMicros,
    ulong Frame,
    uint PointerId,
    ulong Token)
{
    /// <summary>True for a button press.</summary>
    public bool IsDown => Kind == GestureEventKind.Down;
    /// <summary>True for pointer motion.</summary>
    public bool IsMove => Kind == GestureEventKind.Move;
    /// <summary>True for a button release.</summary>
    public bool IsUp => Kind == GestureEventKind.Up;
    /// <summary>True for a terminal cancellation.</summary>
    public bool IsCancel => Kind == GestureEventKind.Cancel;
    /// <summary>True when this event ends the gesture (<see cref="IsUp"/> or <see cref="IsCancel"/>).</summary>
    public bool IsTerminal => IsUp || IsCancel;
    /// <summary>True when every bit of <paramref name="modifier"/> is held (use a single flag for a simple test).</summary>
    public bool HasModifier(GestureModifiers modifier) => (Modifiers & modifier) == modifier;
    /// <summary>Elapsed gesture time in milliseconds from the monotonic timestamp.</summary>
    public double TimestampMilliseconds => TimestampMicros / 1000.0;
}

/// <summary>
/// Result of <see cref="ExtensionLocalGestures.TryCapture"/> (C6). On success
/// (<see cref="Captured"/> / <see cref="OreoStatus.Ok"/>) the engine routes
/// every following pointer event of the gesture to this subscription until
/// the captured button's <see cref="GestureEventKind.Up"/> (delivered to the
/// extension, then capture ends automatically), a terminal
/// <see cref="GestureEventKind.Cancel"/>, or <see cref="ExtensionLocalGestures.Release"/>.
/// <para>
/// <see cref="Button"/> is the held button the capture bound to (the most
/// recently pressed button still down when the call succeeded), derived by
/// the SDK from the events it has polled so far; poll pending events before
/// <see cref="ExtensionLocalGestures.TryCapture"/> when several buttons may
/// have changed since the last poll. <see cref="PointerId"/> is the captured pointer
/// (<see cref="OreoLocalGesture.PointerMouse"/> on desktop). A refusal carries
/// the typed <see cref="Status"/>: <see cref="OreoStatus.NotFound"/> when no
/// observed gesture is active, <see cref="OreoStatus.Refused"/> when another
/// subscription owns capture or the token is not this runtime's,
/// <see cref="OreoStatus.Unsupported"/> when the guarded host is unavailable.
/// </para>
/// </summary>
public readonly record struct GestureCapture(OreoStatus Status, ulong Token, GestureButton Button, uint PointerId)
{
    /// <summary>True when the engine granted (or this token already owned) capture.</summary>
    public bool Captured => Status == OreoStatus.Ok;
    /// <summary>Alias of <see cref="Captured"/>.</summary>
    public bool Succeeded => Captured;
    /// <summary>True when the capture request was refused.</summary>
    public bool Refused => !Captured;
}

/// <summary>Classified failure of a guarded local gesture host call.</summary>
public sealed class LocalGestureHostException : InvalidOperationException
{
    public LocalGestureHostException(OreoStatus status, string message)
        : base(message)
    {
        Status = status;
    }

    /// <summary>Classified failure: the host status, or <see cref="OreoStatus.Unsupported"/> when the guarded host is unavailable.</summary>
    public OreoStatus Status { get; }
}

/// <summary>
/// Guarded managed facade for the generic local pointer gesture service (C6),
/// obtained through <see cref="ExtensionContext.LocalGestures"/>.
/// <para>
/// <b>Observe by default.</b> <see cref="Subscribe"/> registers this runtime
/// with the engine's input route and returns a nonzero subscription token
/// (the same runtime always gets the same token). From then on
/// <see cref="Poll"/>/<see cref="TryPoll"/> drain a bounded FIFO of
/// <see cref="GestureEvent"/> records: <c>Down</c>, <c>Move</c>, <c>Up</c> and
/// terminal <c>Cancel</c>, carrying left/right/middle button, optional held
/// modifiers (Shift/Ctrl/Alt/Super), frame-pixel coordinates, a local
/// monotonic microsecond timestamp, simulation frame, pointer ID and this
/// subscription's token. Observing never consumes, delays or reorders a
/// stock click, selection, band box, camera pan, right-click order or
/// chat/menu interaction; the stock path runs exactly as without the service.
/// </para>
/// <para>
/// <b>Capture only explicitly.</b> After observing an active gesture (for
/// example a press held beyond a long-press threshold) call
/// <see cref="TryCapture()"/>. The engine atomically cancels any pending stock
/// pointer gesture (band box, placement/targeting mode, minimap drag, chrome
/// or overlay press, WASM module capture), stops stock from receiving the
/// captured moves/release, terminates every other observer's in-flight
/// gesture with <c>Cancel</c>, and routes the following events only to this
/// subscription. Capture ends automatically after the captured button's
/// <c>Up</c> is delivered (or on <c>Cancel</c>); <see cref="Release"/> ends it
/// early and the remaining held gesture stays hidden from stock and observers
/// until every button is up. A new gesture must call
/// <see cref="TryCapture()"/> again.
/// </para>
/// <para>
/// <b>Bounded delivery.</b> Each subscription has a 128-event FIFO. Terminal
/// <c>Up</c>/<c>Cancel</c> events are never coalesced or dropped while the
/// queue is below capacity; when full, consecutive trailing <c>Move</c>
/// events merge into the newest one and an edge event evicts the oldest
/// queued <c>Move</c> first. Poll regularly (for example in a frame hook) to
/// avoid overflow. All calls are synchronous and never touch simulation
/// state, saves, replays or the network.
/// </para>
/// <para>
/// <b>Lifecycle.</b> A terminal <c>Cancel</c> ends every in-flight gesture on
/// blur/focus loss, pause/menu/modal, chat edit, scenario teardown or the end
/// of the local active battlefield surface. Runtime unload unregisters the
/// subscription and releases capture. <see cref="Unsubscribe"/> or
/// <see cref="Dispose"/> release this runtime's subscription explicitly.
/// </para>
/// <para>
/// <b>Guard.</b> Every entry point validates the host before reading any slot
/// at offset &gt;= 192: non-null host, <c>StructSize &gt;= 232</c>, ABI major
/// 1, <c>OreoHostCapabilities.LocalGestureV1</c> (bit 4) set, and non-null
/// LocalGestureSubscribe/Unsubscribe/Poll/TryCapture/Release callbacks. A
/// legacy 192-byte host is never read past offset 191. On an older host
/// <see cref="IsAvailable"/> and <see cref="TrySubscribe"/> are false,
/// <see cref="Subscribe"/> returns <see cref="OreoStatus.Unsupported"/>,
/// <see cref="TryPoll"/> returns false with empty events and
/// <see cref="TryCapture"/> returns a refused <see cref="GestureCapture"/>.
/// </para>
/// </summary>
public sealed unsafe class ExtensionLocalGestures : IDisposable
{
    /// <summary>Minimum <c>OreoHostApi.StructSize</c> required to read the appended gesture slots.</summary>
    public const uint MinimumHostStructSize = 232;
    /// <summary>Offset of the <c>LocalGestureSubscribe</c> function pointer in <c>OreoHostApi</c>.</summary>
    public const uint SubscribeOffset = 192;
    /// <summary>Offset of the <c>LocalGestureUnsubscribe</c> function pointer in <c>OreoHostApi</c>.</summary>
    public const uint UnsubscribeOffset = 200;
    /// <summary>Offset of the <c>LocalGesturePoll</c> function pointer in <c>OreoHostApi</c>.</summary>
    public const uint PollOffset = 208;
    /// <summary>Offset of the <c>LocalGestureTryCapture</c> function pointer in <c>OreoHostApi</c>.</summary>
    public const uint TryCaptureOffset = 216;
    /// <summary>Offset of the <c>LocalGestureRelease</c> function pointer in <c>OreoHostApi</c>.</summary>
    public const uint ReleaseOffset = 224;
    /// <summary>Maximum queued events per subscription (<c>OreoLocalGesture.MaxQueueEvents</c>).</summary>
    public const int MaxQueueEvents = (int)OreoLocalGesture.MaxQueueEvents;
    /// <summary>Maximum simultaneously subscribed runtimes (<c>OreoLocalGesture.MaxSubscriptions</c>).</summary>
    public const int MaxSubscriptions = (int)OreoLocalGesture.MaxSubscriptions;

    private readonly ExtensionContext _context;
    private readonly List<GestureButton> _held = new(3);
    private ulong _token;
    private GestureButton _capturedButton = GestureButton.None;

    internal ExtensionLocalGestures(ExtensionContext context)
    {
        _context = context ?? throw new ArgumentNullException(nameof(context));
    }

    /// <summary>True when the loaded host passes the full local-gesture v1 guard.</summary>
    public bool IsAvailable => _context.TryGetLocalGestureHost(out _);

    /// <summary>True after a successful <see cref="Subscribe"/> (and before <see cref="Unsubscribe"/>).</summary>
    public bool IsSubscribed => _token != 0;

    /// <summary>The subscription/capture token; zero while not subscribed.</summary>
    public ulong Token => _token;

    /// <summary>True while this session believes it owns capture (set by a successful <see cref="TryCapture()"/>, cleared by the captured Up/Cancel, <see cref="Release"/> or <see cref="Unsubscribe"/>).</summary>
    public bool IsCaptured => _capturedButton != GestureButton.None;

    /// <summary>Button bound by the active capture, or <see cref="GestureButton.None"/>.</summary>
    public GestureButton CapturedButton => _capturedButton;

    /// <summary>Classified outcome of the most recent host operation.</summary>
    public OreoStatus LastStatus { get; private set; } = OreoStatus.Ok;

    /// <summary>
    /// Subscribes this runtime to the local pointer gesture stream. Returns
    /// <see cref="OreoStatus.Ok"/> and stores the nonzero subscription token in
    /// <see cref="Token"/>; repeating it while subscribed is a successful
    /// no-op. Returns <see cref="OreoStatus.Unsupported"/> on an older host,
    /// <see cref="OreoStatus.Limit"/> when 32 runtimes already subscribed, or
    /// another classified status from the host. Never throws.
    /// </summary>
    public OreoStatus Subscribe()
    {
        if (_token != 0)
        {
            LastStatus = OreoStatus.Ok;
            return LastStatus;
        }
        if (!_context.TryGetLocalGestureHost(out var host))
        {
            LastStatus = OreoStatus.Unsupported;
            return LastStatus;
        }
        var raw = host->LocalGestureSubscribe(host->Ctx, 0);
        if (raw <= 0)
        {
            LastStatus = FromHostStatus(raw);
            return LastStatus;
        }
        _token = (ulong)raw;
        _held.Clear();
        _capturedButton = GestureButton.None;
        LastStatus = OreoStatus.Ok;
        return LastStatus;
    }

    /// <summary>Non-throwing convenience: subscribes if needed and returns true with the nonzero token.</summary>
    public bool TrySubscribe(out ulong token)
    {
        token = 0;
        if (_token == 0 && Subscribe() != OreoStatus.Ok)
            return false;
        token = _token;
        return token != 0;
    }

    /// <summary>
    /// Drops this runtime's subscription and any queued events. A capture owned
    /// by this token is released and the remainder of its held gesture stays
    /// hidden from stock until buttons are up. Idempotent; never throws.
    /// </summary>
    public OreoStatus Unsubscribe()
    {
        var token = _token;
        _token = 0;
        _capturedButton = GestureButton.None;
        _held.Clear();
        if (token == 0)
        {
            LastStatus = OreoStatus.Ok;
            return LastStatus;
        }
        if (!_context.TryGetLocalGestureHost(out var host))
        {
            LastStatus = OreoStatus.Unsupported;
            return LastStatus;
        }
        var status = host->LocalGestureUnsubscribe(host->Ctx, token);
        LastStatus = FromHostStatus(status);
        return LastStatus;
    }

    /// <inheritdoc />
    public void Dispose() => Unsubscribe();

    /// <summary>
    /// Drains every queued event for this subscription, in FIFO order. Returns
    /// an empty array when nothing is pending. Throws
    /// <see cref="LocalGestureHostException"/> when the guarded host is
    /// unavailable or not subscribed; prefer <see cref="TryPoll"/> in frame hooks.
    /// </summary>
    public GestureEvent[] Poll()
    {
        if (TryPoll(out var events))
            return events;
        throw Failure(LastStatus, "LocalGesturePoll");
    }

    /// <summary>
    /// Non-throwing poll: returns true with every event that was pending at the
    /// call, or false with an empty array when the guarded host is unavailable,
    /// this runtime is not subscribed, or the host reports an error. The queue
    /// is bounded at <see cref="MaxQueueEvents"/>; one call drains up to that
    /// many events in order.
    /// </summary>
    public bool TryPoll(out GestureEvent[] events)
    {
        events = Array.Empty<GestureEvent>();
        if (!_context.TryGetLocalGestureHost(out var host))
        {
            LastStatus = OreoStatus.Unsupported;
            return false;
        }
        if (_token == 0)
        {
            LastStatus = OreoStatus.InvalidArgument;
            return false;
        }
        var raw = new OreoLocalGestureEvent[MaxQueueEvents];
        int copied;
        fixed (OreoLocalGestureEvent* buffer = raw)
        {
            copied = host->LocalGesturePoll(host->Ctx, _token, buffer, (uint)raw.Length);
        }
        if (copied < 0)
        {
            LastStatus = FromHostStatus(copied);
            return false;
        }
        if (copied > raw.Length)
        {
            LastStatus = OreoStatus.Internal;
            return false;
        }
        if (copied == 0)
        {
            LastStatus = OreoStatus.Ok;
            return true;
        }
        var list = new GestureEvent[copied];
        for (var i = 0; i < copied; i++)
        {
            var item = raw[i];
            var kind = item.Kind switch
            {
                OreoLocalGesture.KindDown => GestureEventKind.Down,
                OreoLocalGesture.KindMove => GestureEventKind.Move,
                OreoLocalGesture.KindUp => GestureEventKind.Up,
                OreoLocalGesture.KindCancel => GestureEventKind.Cancel,
                _ => GestureEventKind.Unknown,
            };
            var button = ToButton(item.Button);
            if (item.Token != _token)
            {
                // A batch stamped for another subscription is a host contract
                // violation: surface it instead of leaking events across tokens.
                LastStatus = OreoStatus.Internal;
                events = Array.Empty<GestureEvent>();
                return false;
            }
            var gesture = new GestureEvent(
                kind,
                button,
                (GestureModifiers)(item.Modifiers & 0xFu),
                item.X,
                item.Y,
                item.TimestampUs,
                item.Frame,
                item.PointerId,
                item.Token);
            list[i] = gesture;
            TrackHeld(gesture);
        }
        LastStatus = OreoStatus.Ok;
        events = list;
        return true;
    }

    private void TrackHeld(GestureEvent gesture)
    {
        switch (gesture.Kind)
        {
            case GestureEventKind.Down:
                if (gesture.Button != GestureButton.None && !_held.Contains(gesture.Button))
                    _held.Add(gesture.Button);
                break;
            case GestureEventKind.Up:
                _held.Remove(gesture.Button);
                if (_capturedButton != GestureButton.None && gesture.Button == _capturedButton)
                    _capturedButton = GestureButton.None;
                break;
            case GestureEventKind.Cancel:
                _held.Clear();
                _capturedButton = GestureButton.None;
                break;
        }
    }

    /// <summary>
    /// Asks the engine for capture of the active observed gesture. See
    /// <see cref="GestureCapture"/>. Never throws; refused requests carry a
    /// typed status, including <see cref="OreoStatus.NotFound"/> when no
    /// gesture is active and <see cref="OreoStatus.Unsupported"/> on an older host.
    /// </summary>
    public GestureCapture TryCapture()
    {
        if (!_context.TryGetLocalGestureHost(out var host))
        {
            LastStatus = OreoStatus.Unsupported;
            return new GestureCapture(LastStatus, _token, GestureButton.None, OreoLocalGesture.PointerMouse);
        }
        if (_token == 0)
        {
            LastStatus = OreoStatus.InvalidArgument;
            return new GestureCapture(LastStatus, 0, GestureButton.None, OreoLocalGesture.PointerMouse);
        }
        var status = host->LocalGestureTryCapture(host->Ctx, _token);
        LastStatus = FromHostStatus(status);
        if (LastStatus != OreoStatus.Ok)
            return new GestureCapture(LastStatus, _token, GestureButton.None, OreoLocalGesture.PointerMouse);
        var button = _held.Count > 0 ? _held[^1] : GestureButton.None;
        _capturedButton = button;
        return new GestureCapture(OreoStatus.Ok, _token, button, OreoLocalGesture.PointerMouse);
    }

    /// <summary>
    /// Releases a capture held by this subscription early (or is a successful
    /// no-op when it holds none). The remainder of a still-held gesture stays
    /// hidden from stock and observers until every button is up. Never throws.
    /// </summary>
    public OreoStatus Release()
    {
        if (!_context.TryGetLocalGestureHost(out var host))
        {
            LastStatus = OreoStatus.Unsupported;
            return LastStatus;
        }
        if (_token == 0)
        {
            LastStatus = OreoStatus.InvalidArgument;
            return LastStatus;
        }
        var status = host->LocalGestureRelease(host->Ctx, _token);
        LastStatus = FromHostStatus(status);
        if (LastStatus == OreoStatus.Ok)
            _capturedButton = GestureButton.None;
        return LastStatus;
    }

    private static GestureButton ToButton(uint raw) => raw switch
    {
        OreoLocalGesture.ButtonLeft => GestureButton.Left,
        OreoLocalGesture.ButtonRight => GestureButton.Right,
        OreoLocalGesture.ButtonMiddle => GestureButton.Middle,
        _ => GestureButton.None,
    };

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

    private static LocalGestureHostException Failure(OreoStatus status, string operation)
    {
        if (status == OreoStatus.Unsupported)
        {
            return new LocalGestureHostException(
                OreoStatus.Unsupported,
                $"{operation}: the local gesture host bridge is unavailable. It requires a non-null OreoHostApi with StructSize >= {MinimumHostStructSize}, ABI major {OreoAbi.AbiMajor}, the HostCapabilityLocalGestureV1/OreoHostCapabilities.LocalGestureV1 capability bit, and non-null LocalGestureSubscribe, LocalGestureUnsubscribe, LocalGesturePoll, LocalGestureTryCapture and LocalGestureRelease callbacks. No gesture callback was invoked.");
        }
        return new LocalGestureHostException(status, $"{operation} failed with status {status} ({(int)status}).");
    }
}

public sealed unsafe partial class ExtensionContext
{
    private ExtensionLocalGestures? _localGestures;

    /// <summary>
    /// Generic local pointer gesture observer/capture service (C6): ordered
    /// Down/Move/Up/Cancel events with button, modifiers, frame-pixel
    /// coordinates, monotonic timestamp, frame, pointer ID and subscription
    /// token. Observer-only by default; explicit <see cref="ExtensionLocalGestures.TryCapture"/>
    /// routes subsequent pointer events to the extension and cancels stock
    /// gestures. Always non-null; check <see cref="ExtensionLocalGestures.IsAvailable"/>
    /// or call <see cref="ExtensionLocalGestures.Subscribe"/> to detect an older
    /// host. Legacy hosts are never read past offset 191.
    /// </summary>
    public ExtensionLocalGestures LocalGestures => _localGestures ??= new ExtensionLocalGestures(this);

    /// <summary>
    /// Guard evaluated before any appended local-gesture slot is read:
    /// non-null host, <c>StructSize &gt;= 232</c>, ABI major 1, the
    /// <see cref="OreoHostCapabilities.LocalGestureV1"/> capability bit and
    /// non-null LocalGestureSubscribe/Unsubscribe/Poll/TryCapture/Release.
    /// </summary>
    internal bool TryGetLocalGestureHost(out OreoHostApi* host)
    {
        host = _host;
        if (host == null) return false;
        if (host->StructSize < ExtensionLocalGestures.MinimumHostStructSize) return false;
        if ((host->AbiVersion >> 16) != OreoAbi.AbiMajor) return false;
        if ((host->Capabilities & OreoHostCapabilities.LocalGestureV1) == 0) return false;
        if (host->LocalGestureSubscribe == null) return false;
        if (host->LocalGestureUnsubscribe == null) return false;
        if (host->LocalGesturePoll == null) return false;
        if (host->LocalGestureTryCapture == null) return false;
        if (host->LocalGestureRelease == null) return false;
        return true;
    }
}

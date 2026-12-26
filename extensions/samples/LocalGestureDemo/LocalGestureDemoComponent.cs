using System;
using System.Globalization;
using Oreo.Extensions;

namespace LocalGestureDemo;

/// <summary>
/// C6 generic local gesture demo/probe: a pure FrameEnd component using only
/// public <c>Oreo.Extensions</c> APIs. It subscribes to the engine's local
/// pointer observation stream, logs every typed <see cref="GestureEvent"/>
/// with the stable <c>[LOCAL-GESTURE]</c> marker, and after a press has been
/// observed beyond a hold threshold calls
/// <see cref="ExtensionLocalGestures.TryCapture"/> (the long-press shape).
/// Captured moves and the captured release are delivered only to this
/// subscription; the captured release ends capture automatically. A short
/// click observed below the threshold is never captured and reaches stock
/// normally.
/// <para>
/// Nothing here is Mars- or feature-named: the component consumes only
/// <see cref="ExtensionContext.LocalGestures"/>,
/// <see cref="GestureEvent"/>, <see cref="GestureCapture"/> and
/// <see cref="GestureButton"/>. It writes no simulation, save, replay or
/// network state.
/// </para>
/// </summary>
[OreoExtension(Id = "demo.local.gesture", Version = "1.0.0", Schema = 1)]
[OreoHookBinding(OreoAbi.HookFrameEnd)]
[OreoGlobal(OreoAbi.HookFrameEnd)]
public partial class LocalGestureDemoComponent : OreoExtensionBase
{
    public const string HoldFramesEnvName = "VERA20K_LOCAL_GESTURE_DEMO_HOLD_FRAMES";
    public const int DefaultHoldFrames = 3;

    private ExtensionContext? _context;
    private bool _subscribed;
    private ulong _token;
    private int _holdFrames = DefaultHoldFrames;
    private int _eventCount;
    private int _captureCount;
    private int _captureRefusedCount;

    // Observed in-flight gesture state (updated only from polled events).
    private bool _holding;
    private GestureButton _heldButton = GestureButton.None;
    private ulong _downFrame;
    private int _movesSinceDown;
    private bool _probeMode;
    private bool _captureAttempted;
    private bool _captured;

    private static string F(long value) => value.ToString(CultureInfo.InvariantCulture);
    private static string U(ulong value) => value.ToString(CultureInfo.InvariantCulture);

    private static void Emit(ExtensionContext context, string text)
    {
        try { context.Log(text); } catch { }
    }

    private static int ParseHoldFrames(string? raw)
    {
        return int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) && value >= 1 && value <= 600
            ? value
            : DefaultHoldFrames;
    }

    public override void OnRegister(ExtensionContext context)
    {
        _context = context;
        _holdFrames = ParseHoldFrames(Environment.GetEnvironmentVariable(HoldFramesEnvName));
        _probeMode = !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("VERA20K_GESTURE_PROBE_START_FRAME"));
        var gestures = context.LocalGestures;
        bool available;
        try { available = gestures.IsAvailable; } catch { available = false; }
        if (available)
        {
            try
            {
                var status = gestures.Subscribe();
                _subscribed = gestures.IsSubscribed;
                _token = gestures.Token;
                Emit(context,
                    "[LOCAL-GESTURE] register component=demo.local.gesture version=1.0.0 schema=1 hook=frameend available=" +
                    (available ? "true" : "false") + " subscribe=" + status + " subscribed=" + (_subscribed ? "true" : "false") +
                    " token=" + U(_token) + " hold_frames=" + F(_holdFrames));
                return;
            }
            catch (Exception ex)
            {
                Emit(context, "[LOCAL-GESTURE] register component=demo.local.gesture available=" + (available ? "true" : "false") +
                    " subscribed=false error=" + ex.GetType().Name);
                return;
            }
        }
        Emit(context,
            "[LOCAL-GESTURE] register component=demo.local.gesture version=1.0.0 schema=1 hook=frameend available=false subscribe=Unsupported subscribed=false token=0 hold_frames=" + F(_holdFrames));
    }

    public override void OnFrame(long frame)
    {
        var context = _context;
        if (context == null || !_subscribed) return;
        var gestures = context.LocalGestures;
        if (!gestures.TryPoll(out var events))
        {
            Emit(context, "[LOCAL-GESTURE] frame=" + F(frame) + " kind=error op=TryPoll status=" + gestures.LastStatus);
            return;
        }
        for (int i = 0; i < events.Length; i++)
        {
            var evt = events[i];
            _eventCount++;
            Emit(context,
                "[LOCAL-GESTURE] frame=" + F(frame) + " kind=event n=" + F(_eventCount) + " event=" + evt.Kind +
                " button=" + evt.Button + " modifiers=" + evt.Modifiers + " x=" + F(evt.X) + " y=" + F(evt.Y) +
                " event_frame=" + U(evt.Frame) + " ts_us=" + U(evt.TimestampMicros) + " pointer=" + evt.PointerId.ToString(CultureInfo.InvariantCulture) +
                " token=" + U(evt.Token) + " captured=" + (gestures.IsCaptured ? "true" : "false"));
            switch (evt.Kind)
            {
                case GestureEventKind.Down:
                    _holding = true;
                    _heldButton = evt.Button;
                    _downFrame = evt.Frame;
                    _movesSinceDown = 0;
                    _captureAttempted = false;
                    _captured = false;
                    break;
                case GestureEventKind.Move:
                    if (_holding) _movesSinceDown++;
                    break;
                case GestureEventKind.Up:
                    // The SDK clears IsCaptured on the captured Up before we see
                    // it; the captured flag below records that this gesture was
                    // captured at some point.
                    _holding = false;
                    _captured = false;
                    _captureAttempted = false;
                    break;
                case GestureEventKind.Cancel:
                    _holding = false;
                    _captured = false;
                    _captureAttempted = false;
                    Emit(context, "[LOCAL-GESTURE] frame=" + F(frame) + " kind=cancel event_frame=" + U(evt.Frame) +
                        " button=" + evt.Button + " x=" + F(evt.X) + " y=" + F(evt.Y) + " ts_us=" + U(evt.TimestampMicros));
                    break;
            }
        }
        // Long-press shape: once a held press has been observed for at least
        // holdFrames simulation frames, ask the engine for capture. A press
        // released earlier (a short click) is never captured.
        // In the synthetic probe, two observed drag moves while held are an
        // additional hold signal in case a rendered pass spans frames.
        var heldLongEnough = frame >= (long)_downFrame + _holdFrames || (_probeMode && _movesSinceDown >= 2);
        if (_holding && !_captureAttempted && !_captured && heldLongEnough)
        {
            _captureAttempted = true;
            var capture = gestures.TryCapture();
            if (capture.Captured)
            {
                _captured = true;
                _captureCount++;
                Emit(context,
                    "[LOCAL-GESTURE] frame=" + F(frame) + " kind=capture status=" + capture.Status + " button=" + capture.Button +
                    " token=" + U(capture.Token) + " pointer=" + capture.PointerId.ToString(CultureInfo.InvariantCulture) +
                    " held=" + _heldButton + " held_frames=" + F(frame - (long)_downFrame) + " captured=true");
            }
            else
            {
                _captureRefusedCount++;
                Emit(context,
                    "[LOCAL-GESTURE] frame=" + F(frame) + " kind=capture status=" + capture.Status + " button=" + capture.Button +
                    " token=" + U(capture.Token) + " held=" + _heldButton + " captured=false refused=" + F(_captureRefusedCount));
            }
        }
    }
}

// C6 managed self-check for the generic local pointer gesture SDK facade.
//
// Drives the real public Oreo.Extensions.Sdk API
// (ExtensionContext.LocalGestures, GestureEvent, GestureCapture,
// GestureButton/GestureModifiers/GestureEventKind) against a fake 232-byte
// OreoHostApi whose five appended callbacks model the documented Rust host
// contract: subscribe/unsubscribe, bounded FIFO poll, capture after an observed
// gesture with observer termination, stock suppression and auto-release on the
// captured button's Up, and early Release. The Rust tests own the engine-side
// state machine; this self-check proves the managed guard, offset-192+ reads,
// typed mapping, FIFO drain, receipt/status mapping and capture lifecycle
// without an engine rebuild.
using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Oreo.Extensions;

namespace LocalGestureTests;

internal static unsafe class Program
{
    private const ulong RuntimeA = 0x5EED;
    private const ulong RuntimeB = 0xB0B;
    private const int MaxQueue = (int)OreoLocalGesture.MaxQueueEvents;

    private sealed class Sub
    {
        public ulong Token;
        public ulong Runtime;
        public readonly List<OreoLocalGestureEvent> Queue = new();
        public bool GestureActive;
    }

    private sealed class FakeEngine
    {
        public readonly Dictionary<ulong, Sub> Subs = new();
        public readonly HashSet<ulong> Registered = new();
        public ulong NextToken = 1;
        public uint PressedMask;
        public readonly List<uint> PressedOrder = new();
        public bool Suppressed;
        public bool StockCancelPending;
        public bool CaptureHeld;
        public ulong CaptureToken;
        public uint CaptureButton;
        public uint LastPointer = OreoLocalGesture.PointerMouse;
        public int LastX;
        public int LastY;
        public ulong LastTimestamp;
        public ulong LastFrame;
        public int SubscribeCalls;
        public int UnsubscribeCalls;
        public int PollCalls;
        public int TryCaptureCalls;
        public int ReleaseCalls;
        public int ForcedSubscribeStatus;
        public int ForcedUnsubscribeStatus;
        public int ForcedPollStatus;
        public int ForcedTryCaptureStatus;
        public int ForcedReleaseStatus;
        public bool DropLastDrained;
    }

    private static FakeEngine _eng = new();
    private static int _passed;
    private static int _failed;

    private static uint Bit(uint button) => button switch
    {
        OreoLocalGesture.ButtonLeft => 1u,
        OreoLocalGesture.ButtonRight => 2u,
        OreoLocalGesture.ButtonMiddle => 4u,
        _ => 0u,
    };

    private static Sub? FindSub(ulong token)
    {
        foreach (var pair in _eng.Subs)
            if (pair.Value.Token == token)
                return pair.Value;
        return null;
    }

    private static Sub? SubForRuntime(ulong runtime)
    {
        foreach (var pair in _eng.Subs)
            if (pair.Key == runtime)
                return pair.Value;
        return null;
    }

    private static void Reset()
    {
        _eng = new FakeEngine();
        _eng.Registered.Add(RuntimeA);
        _eng.Registered.Add(RuntimeB);
    }

    private static void EnqueueCancel(Sub sub, uint button)
    {
        sub.Queue.Add(new OreoLocalGestureEvent
        {
            Token = sub.Token,
            TimestampUs = _eng.LastTimestamp,
            Frame = _eng.LastFrame,
            X = _eng.LastX,
            Y = _eng.LastY,
            Kind = OreoLocalGesture.KindCancel,
            Button = button,
            Modifiers = 0,
            PointerId = _eng.LastPointer,
        });
    }

    // Mirrors util::ext_local_gesture::publish for the behaviours the SDK sees.
    private static (bool Consume, int Delivered, bool Captured) Publish(uint kind, uint button, uint modifiers, int x, int y, ulong frame, ulong ts)
    {
        if (kind != OreoLocalGesture.KindDown && kind != OreoLocalGesture.KindMove && kind != OreoLocalGesture.KindUp)
            return (false, 0, false);
        if ((kind == OreoLocalGesture.KindDown || kind == OreoLocalGesture.KindUp) && button != OreoLocalGesture.ButtonLeft && button != OreoLocalGesture.ButtonRight && button != OreoLocalGesture.ButtonMiddle)
            return (false, 0, false);
        if (kind == OreoLocalGesture.KindDown)
        {
            if (!_eng.PressedOrder.Contains(button)) _eng.PressedOrder.Add(button);
            _eng.PressedMask |= Bit(button);
        }
        else if (kind == OreoLocalGesture.KindUp)
        {
            _eng.PressedOrder.Remove(button);
            _eng.PressedMask &= ~Bit(button);
        }
        if (kind == OreoLocalGesture.KindMove)
            button = _eng.PressedOrder.Count > 0 ? _eng.PressedOrder[^1] : OreoLocalGesture.ButtonNone;
        _eng.LastPointer = OreoLocalGesture.PointerMouse;
        _eng.LastX = x;
        _eng.LastY = y;
        _eng.LastTimestamp = ts;
        _eng.LastFrame = frame;
        var suppressedBefore = _eng.Suppressed;

        if (_eng.CaptureHeld)
        {
            var captureSub = FindSub(_eng.CaptureToken);
            int capturedDelivered = 0;
            if (captureSub != null)
            {
                captureSub.Queue.Add(Evt(captureSub.Token, kind, button, modifiers, x, y, frame, ts));
                capturedDelivered = 1;
            }
            if (kind == OreoLocalGesture.KindUp && button == _eng.CaptureButton)
            {
                _eng.CaptureHeld = false;
                if (captureSub != null) captureSub.GestureActive = false;
                _eng.Suppressed = _eng.PressedMask != 0;
            }
            return (true, capturedDelivered, true);
        }

        int delivered = 0;
        foreach (var sub in _eng.Subs.Values)
        {
            bool recipient;
            if (kind == OreoLocalGesture.KindDown) recipient = true;
            else if (kind == OreoLocalGesture.KindMove && _eng.PressedMask == 0 && !_eng.Suppressed) recipient = true;
            else if (_eng.Suppressed) recipient = false;
            else recipient = sub.GestureActive;
            if (!recipient) continue;
            sub.Queue.Add(Evt(sub.Token, kind, button, modifiers, x, y, frame, ts));
            delivered++;
            if (kind == OreoLocalGesture.KindDown) sub.GestureActive = true;
            if (kind == OreoLocalGesture.KindUp && _eng.PressedMask == 0) sub.GestureActive = false;
        }
        var consume = suppressedBefore;
        if (_eng.Suppressed && _eng.PressedMask == 0 && kind == OreoLocalGesture.KindUp)
            _eng.Suppressed = false;
        return (consume, delivered, false);
    }

    private static OreoLocalGestureEvent Evt(ulong token, uint kind, uint button, uint modifiers, int x, int y, ulong frame, ulong ts) => new()
    {
        Token = token,
        TimestampUs = ts,
        Frame = frame,
        X = x,
        Y = y,
        Kind = kind,
        Button = button,
        Modifiers = modifiers,
        PointerId = OreoLocalGesture.PointerMouse,
    };

    private static (bool Consume, int Delivered, bool Captured) Down(uint button, uint mods = 0, int x = 10, int y = 20, ulong frame = 5, ulong ts = 100)
        => Publish(OreoLocalGesture.KindDown, button, mods, x, y, frame, ts);
    private static (bool Consume, int Delivered, bool Captured) Move(int x, int y, uint mods = 0, ulong frame = 6, ulong ts = 110)
        => Publish(OreoLocalGesture.KindMove, 0, mods, x, y, frame, ts);
    private static (bool Consume, int Delivered, bool Captured) Up(uint button, uint mods = 0, int x = 15, int y = 25, ulong frame = 7, ulong ts = 150)
        => Publish(OreoLocalGesture.KindUp, button, mods, x, y, frame, ts);

    private static void EngineCancelAll()
    {
        var capture = _eng.CaptureHeld ? _eng.CaptureToken : 0ul;
        var button = _eng.CaptureHeld ? _eng.CaptureButton : (_eng.PressedOrder.Count > 0 ? _eng.PressedOrder[^1] : OreoLocalGesture.ButtonNone);
        foreach (var sub in _eng.Subs.Values)
        {
            if ((capture != 0 && sub.Token == capture) || sub.GestureActive)
            {
                EnqueueCancel(sub, button);
                sub.GestureActive = false;
            }
        }
        _eng.CaptureHeld = false;
        _eng.PressedMask = 0;
        _eng.PressedOrder.Clear();
        _eng.Suppressed = false;
        _eng.StockCancelPending = false;
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static long SubscribeCallback(IntPtr ctx, uint flags)
    {
        _eng.SubscribeCalls++;
        var runtime = (ulong)ctx;
        if (flags != 0) return -1;
        if (_eng.ForcedSubscribeStatus != 0) return _eng.ForcedSubscribeStatus;
        if (runtime == 0 || !_eng.Registered.Contains(runtime)) return -4;
        var existing = SubForRuntime(runtime);
        if (existing != null) return (long)existing.Token;
        if (_eng.Subs.Count >= OreoLocalGesture.MaxSubscriptions) return -6;
        var sub = new Sub { Token = _eng.NextToken++, Runtime = runtime };
        _eng.Subs[runtime] = sub;
        return (long)sub.Token;
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static int UnsubscribeCallback(IntPtr ctx, ulong token)
    {
        _eng.UnsubscribeCalls++;
        if (_eng.ForcedUnsubscribeStatus != 0) return _eng.ForcedUnsubscribeStatus;
        var runtime = (ulong)ctx;
        if (token == 0) return 1;
        if (runtime == 0 || !_eng.Registered.Contains(runtime)) return 4;
        var sub = SubForRuntime(runtime);
        if (sub == null || sub.Token != token) return 2;
        if (_eng.CaptureHeld && _eng.CaptureToken == token)
        {
            _eng.CaptureHeld = false;
            _eng.Suppressed = _eng.PressedMask != 0 && _eng.Subs.Count > 1;
        }
        _eng.Subs.Remove(runtime);
        if (_eng.Subs.Count == 0)
        {
            _eng.PressedMask = 0;
            _eng.PressedOrder.Clear();
            _eng.Suppressed = false;
            _eng.StockCancelPending = false;
        }
        return 0;
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static int PollCallback(IntPtr ctx, ulong token, OreoLocalGestureEvent* outEvents, uint capacity)
    {
        _eng.PollCalls++;
        if (capacity > MaxQueue) return -6;
        var runtime = (ulong)ctx;
        var sub = FindSub(token);
        if (token == 0) return -1;
        if (runtime == 0 || !_eng.Registered.Contains(runtime)) return -4;
        if (sub == null) return -2;
        if (sub.Runtime != runtime) return -4;
        if (_eng.ForcedPollStatus != 0) return _eng.ForcedPollStatus;
        if (capacity == 0) return 0;
        if (outEvents == null) return -1;
        var count = Math.Min((int)capacity, sub.Queue.Count);
        for (int i = 0; i < count; i++)
        {
            var evt = sub.Queue[i];
            if (_eng.DropLastDrained && i == count - 1) evt.Token = token + 1000; // contract violation probe
            outEvents[i] = evt;
        }
        sub.Queue.RemoveRange(0, count);
        return count;
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static int TryCaptureCallback(IntPtr ctx, ulong token)
    {
        _eng.TryCaptureCalls++;
        if (_eng.ForcedTryCaptureStatus != 0) return _eng.ForcedTryCaptureStatus;
        var runtime = (ulong)ctx;
        if (token == 0) return 1;
        if (runtime == 0 || !_eng.Registered.Contains(runtime)) return 4;
        var sub = FindSub(token);
        if (sub == null || sub.Runtime != runtime) return 4;
        if (_eng.CaptureHeld)
            return _eng.CaptureToken == token ? 0 : 4;
        if (!sub.GestureActive || _eng.PressedOrder.Count == 0) return 2;
        var button = _eng.PressedOrder[^1];
        foreach (var other in _eng.Subs.Values)
        {
            if (other.Token == token) continue;
            if (other.GestureActive)
            {
                EnqueueCancel(other, button);
                other.GestureActive = false;
            }
        }
        _eng.CaptureHeld = true;
        _eng.CaptureToken = token;
        _eng.CaptureButton = button;
        _eng.Suppressed = true;
        _eng.StockCancelPending = true;
        return 0;
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static int ReleaseCallback(IntPtr ctx, ulong token)
    {
        _eng.ReleaseCalls++;
        if (_eng.ForcedReleaseStatus != 0) return _eng.ForcedReleaseStatus;
        var runtime = (ulong)ctx;
        if (token == 0) return 1;
        if (runtime == 0 || !_eng.Registered.Contains(runtime)) return 4;
        var sub = FindSub(token);
        if (sub == null || sub.Runtime != runtime) return 2;
        if (_eng.CaptureHeld)
        {
            if (_eng.CaptureToken != token) return 4;
            _eng.CaptureHeld = false;
            _eng.Suppressed = _eng.PressedMask != 0;
            sub.GestureActive = false;
        }
        return 0;
    }

    private static OreoHostApi* AllocateHost(ulong runtime, bool withCallbacks = true)
    {
        var host = (OreoHostApi*)NativeMemory.AllocZeroed((nuint)sizeof(OreoHostApi));
        *host = new OreoHostApi
        {
            AbiVersion = (OreoAbi.AbiMajor << 16) | OreoAbi.AbiMinor,
            StructSize = (uint)sizeof(OreoHostApi),
            Capabilities = OreoHostCapabilities.UiV1 | OreoHostCapabilities.ReadModelV1 |
                           OreoHostCapabilities.LocalSelectionV1 | OreoHostCapabilities.LocalPresentationV1 |
                           OreoHostCapabilities.LocalGestureV1,
            Ctx = (IntPtr)runtime,
            LocalGestureSubscribe = withCallbacks ? &SubscribeCallback : null,
            LocalGestureUnsubscribe = withCallbacks ? &UnsubscribeCallback : null,
            LocalGesturePoll = withCallbacks ? &PollCallback : null,
            LocalGestureTryCapture = withCallbacks ? &TryCaptureCallback : null,
            LocalGestureRelease = withCallbacks ? &ReleaseCallback : null,
        };
        return host;
    }

    private static void FreeHost(OreoHostApi* host)
    {
        if (host != null) NativeMemory.Free(host);
    }

    private static void Check(string name, bool condition)
    {
        if (condition)
        {
            _passed++;
            Console.WriteLine($"[LOCAL-GESTURE-TESTS] PASS {name}");
        }
        else
        {
            _failed++;
            Console.WriteLine($"[LOCAL-GESTURE-TESTS] FAIL {name}");
        }
    }

    private static void Equal<T>(string name, T actual, T expected)
    {
        if (!EqualityComparer<T>.Default.Equals(actual, expected))
            Console.WriteLine($"[LOCAL-GESTURE-TESTS]   expected={expected} actual={actual}");
        Check(name, EqualityComparer<T>.Default.Equals(actual, expected));
    }

    private static void GuardTests()
    {
        Reset();
        var none = new ExtensionContext((OreoHostApi*)null);
        Check("guard.null.unavailable", !none.LocalGestures.IsAvailable);
        Check("guard.null.try_subscribe_false", !none.LocalGestures.TrySubscribe(out var nullToken) && nullToken == 0);
        Equal("guard.null.subscribe_unsupported", none.LocalGestures.Subscribe(), OreoStatus.Unsupported);
        Check("guard.null.try_poll_false", !none.LocalGestures.TryPoll(out var nullEvents) && nullEvents.Length == 0 && none.LocalGestures.LastStatus == OreoStatus.Unsupported);
        var nullCapture = none.LocalGestures.TryCapture();
        Check("guard.null.capture_refused", nullCapture.Refused && !nullCapture.Captured && nullCapture.Status == OreoStatus.Unsupported && nullCapture.Token == 0);
        Equal("guard.null.release_unsupported", none.LocalGestures.Release(), OreoStatus.Unsupported);
        var nullThrow = false;
        try { none.LocalGestures.Poll(); } catch (LocalGestureHostException ex) { nullThrow = ex.Status == OreoStatus.Unsupported; }
        Check("guard.null.poll_throws_unsupported", nullThrow);
        Check("guard.null.no_host_calls", _eng.SubscribeCalls == 0 && _eng.PollCalls == 0 && _eng.TryCaptureCalls == 0 && _eng.ReleaseCalls == 0);

        // Legacy 192-byte (C5) host: even with bit/callbacks present, never read
        // slots at offsets 192..231.
        var legacy = AllocateHost(RuntimeA);
        legacy->StructSize = 192;
        var ctx = new ExtensionContext(legacy);
        Check("guard.size192.unavailable", !ctx.LocalGestures.IsAvailable && ctx.LocalGestures.Subscribe() == OreoStatus.Unsupported);
        legacy->StructSize = 224;
        Check("guard.size224.unavailable", !ctx.LocalGestures.IsAvailable && !ctx.LocalGestures.TrySubscribe(out _));
        legacy->StructSize = 231;
        Check("guard.size231.unavailable", !ctx.LocalGestures.IsAvailable && ctx.LocalGestures.TryCapture().Status == OreoStatus.Unsupported);
        Check("guard.legacy.no_callbacks_invoked", _eng.SubscribeCalls == 0 && _eng.TryCaptureCalls == 0);
        legacy->StructSize = (uint)sizeof(OreoHostApi);
        Equal("guard.full_host_struct_size", (uint)sizeof(OreoHostApi), 232u);
        Equal("guard.minimum_size_constant", ExtensionLocalGestures.MinimumHostStructSize, 232u);
        Equal("guard.subscribe_offset_constant", ExtensionLocalGestures.SubscribeOffset, 192u);
        Equal("guard.unsubscribe_offset_constant", ExtensionLocalGestures.UnsubscribeOffset, 200u);
        Equal("guard.poll_offset_constant", ExtensionLocalGestures.PollOffset, 208u);
        Equal("guard.trycapture_offset_constant", ExtensionLocalGestures.TryCaptureOffset, 216u);
        Equal("guard.release_offset_constant", ExtensionLocalGestures.ReleaseOffset, 224u);
        Equal("guard.event_size", (uint)sizeof(OreoLocalGestureEvent), 48u);
        Equal("guard.max_queue_constant", ExtensionLocalGestures.MaxQueueEvents, 128);
        Equal("guard.max_subscriptions_constant", ExtensionLocalGestures.MaxSubscriptions, 32);
        Check("guard.full.available", ctx.LocalGestures.IsAvailable);

        legacy->Capabilities &= ~OreoHostCapabilities.LocalGestureV1;
        Check("guard.capability_missing.unavailable", !ctx.LocalGestures.IsAvailable);
        legacy->Capabilities |= OreoHostCapabilities.LocalGestureV1;
        legacy->AbiVersion = (2u << 16) | 0u;
        Check("guard.abi_major_mismatch.unavailable", !ctx.LocalGestures.IsAvailable);
        legacy->AbiVersion = (OreoAbi.AbiMajor << 16) | OreoAbi.AbiMinor;
        legacy->LocalGestureSubscribe = null;
        Check("guard.subscribe_null.unavailable", !ctx.LocalGestures.IsAvailable);
        legacy->LocalGestureSubscribe = &SubscribeCallback;
        legacy->LocalGestureUnsubscribe = null;
        Check("guard.unsubscribe_null.unavailable", !ctx.LocalGestures.IsAvailable);
        legacy->LocalGestureUnsubscribe = &UnsubscribeCallback;
        legacy->LocalGesturePoll = null;
        Check("guard.poll_null.unavailable", !ctx.LocalGestures.IsAvailable);
        legacy->LocalGesturePoll = &PollCallback;
        legacy->LocalGestureTryCapture = null;
        Check("guard.trycapture_null.unavailable", !ctx.LocalGestures.IsAvailable);
        legacy->LocalGestureTryCapture = &TryCaptureCallback;
        legacy->LocalGestureRelease = null;
        Check("guard.release_null.unavailable", !ctx.LocalGestures.IsAvailable);
        legacy->LocalGestureRelease = &ReleaseCallback;
        Check("guard.all_present.available", ctx.LocalGestures.IsAvailable);
        Check("guard.legacy_never_called_callbacks", _eng.SubscribeCalls == 0 && _eng.PollCalls == 0 && _eng.TryCaptureCalls == 0 && _eng.ReleaseCalls == 0);
        FreeHost(legacy);
    }

    private static void TypeTests()
    {
        var down = new GestureEvent(GestureEventKind.Down, GestureButton.Left, GestureModifiers.Shift | GestureModifiers.Control, 12, 34, 5000, 9, 1, 7);
        Check("type.down_helpers", down.IsDown && !down.IsMove && !down.IsUp && !down.IsCancel && !down.IsTerminal);
        Check("type.down_modifiers", down.HasModifier(GestureModifiers.Shift) && down.HasModifier(GestureModifiers.Control) && down.HasModifier(GestureModifiers.Shift | GestureModifiers.Control) && !down.HasModifier(GestureModifiers.Alt));
        Equal("type.timestamp_ms", down.TimestampMilliseconds, 5.0);
        Check("type.up_terminal", new GestureEvent(GestureEventKind.Up, GestureButton.Right, GestureModifiers.None, 0, 0, 0, 0, 1, 7).IsUp);
        Check("type.cancel_terminal", new GestureEvent(GestureEventKind.Cancel, GestureButton.None, GestureModifiers.None, 0, 0, 0, 0, 1, 7).IsCancel && new GestureEvent(GestureEventKind.Cancel, GestureButton.None, GestureModifiers.None, 0, 0, 0, 0, 1, 7).IsTerminal);
        Check("type.unknown_kind", new GestureEvent(GestureEventKind.Unknown, GestureButton.None, GestureModifiers.None, 0, 0, 0, 0, 1, 7).Kind == GestureEventKind.Unknown);
        Equal("type.modifier_values", (uint)(GestureModifiers.Shift | GestureModifiers.Control | GestureModifiers.Alt | GestureModifiers.Super), 15u);
        Equal("type.button_values", (int)GestureButton.Middle, 3);
        var ok = new GestureCapture(OreoStatus.Ok, 7, GestureButton.Left, 1);
        Check("type.capture_ok", ok.Captured && ok.Succeeded && !ok.Refused);
        var refused = new GestureCapture(OreoStatus.NotFound, 7, GestureButton.None, 1);
        Check("type.capture_refused", refused.Refused && !refused.Captured && !refused.Succeeded);
        Check("type.record_equality", down == new GestureEvent(GestureEventKind.Down, GestureButton.Left, GestureModifiers.Shift | GestureModifiers.Control, 12, 34, 5000, 9, 1, 7));
        // Generated C# layout gate covering OreoHostApi 232 bytes and the 48-byte event.
        OreoRawAbiLayout.Verify();
        Check("type.raw_abi_layout_verified", true);
    }

    private static void ObserverTests()
    {
        Reset();
        var host = AllocateHost(RuntimeA);
        var ctx = new ExtensionContext(host);
        var g = ctx.LocalGestures;
        Check("observe.initial_not_subscribed", !g.IsSubscribed && g.Token == 0 && !g.IsCaptured);
        Check("observe.try_poll_before_subscribe_false", !g.TryPoll(out var none) && none.Length == 0 && g.LastStatus == OreoStatus.InvalidArgument);
        Check("observe.try_subscribe", g.TrySubscribe(out var token) && token != 0 && g.IsSubscribed && g.Token == token && g.LastStatus == OreoStatus.Ok);
        Equal("observe.host_subscribe_calls", _eng.SubscribeCalls, 1);
        Equal("observe.capture_callback_uses_token", token, 1ul);
        Equal("observe.subscribe_idempotent_status", g.Subscribe(), OreoStatus.Ok);
        Equal("observe.subscribe_idempotent_no_host_call", _eng.SubscribeCalls, 1);

        // Hover move before any button: button None, observer-only.
        var r = Move(3, 4, mods: (uint)GestureModifiers.Alt);
        Check("observe.hover_move_not_consumed", !r.Consume && r.Delivered == 1 && !r.Captured);
        Check("observe.try_poll_hover", g.TryPoll(out var hover) && hover.Length == 1);
        Check("observe.hover_fields", hover[0].IsMove && hover[0].Button == GestureButton.None && hover[0].Modifiers == GestureModifiers.Alt && hover[0].X == 3 && hover[0].Y == 4 && hover[0].TimestampMicros == 110 && hover[0].Frame == 6 && hover[0].PointerId == OreoLocalGesture.PointerMouse && hover[0].Token == token);

        // Down/Move/Up left with modifiers, frame-pixel coords inclusive of negatives.
        r = Down(OreoLocalGesture.ButtonLeft, mods: (uint)(GestureModifiers.Shift | GestureModifiers.Control), x: -12, y: 640, frame: 41, ts: 1000);
        Check("observe.down_not_consumed", !r.Consume && r.Delivered == 1 && !r.Captured);
        r = Move(40, 50, mods: (uint)(GestureModifiers.Shift | GestureModifiers.Control), frame: 42, ts: 1050);
        Check("observe.move_not_consumed", !r.Consume && r.Delivered == 1);
        r = Up(OreoLocalGesture.ButtonLeft, x: 40, y: 50, frame: 43, ts: 1200);
        Check("observe.up_not_consumed", !r.Consume && r.Delivered == 1);
        Check("observe.drain", g.TryPoll(out var events) && events.Length == 3);
        Check("observe.order", events[0].IsDown && events[1].IsMove && events[2].IsUp);
        Check("observe.down_fields", events[0].Button == GestureButton.Left && events[0].HasModifier(GestureModifiers.Shift) && events[0].HasModifier(GestureModifiers.Control) && !events[0].HasModifier(GestureModifiers.Alt) && events[0].X == -12 && events[0].Y == 640 && events[0].Frame == 41 && events[0].TimestampMicros == 1000 && events[0].Token == token);
        Check("observe.move_fields", events[1].Button == GestureButton.Left && events[1].X == 40 && events[1].Y == 50 && events[1].Frame == 42 && events[1].TimestampMicros == 1050 && events[1].HasModifier(GestureModifiers.Shift));
        Check("observe.up_fields", events[2].Button == GestureButton.Left && events[2].X == 40 && events[2].Y == 50 && events[2].Frame == 43 && events[2].TimestampMicros == 1200);
        Check("observe.empty_poll", g.TryPoll(out var empty) && empty.Length == 0 && g.LastStatus == OreoStatus.Ok);

        // Right and middle buttons are observed too; right stock click untouched.
        r = Down(OreoLocalGesture.ButtonRight, x: 5, y: 6);
        Check("observe.right_not_consumed", !r.Consume && r.Delivered == 1);
        r = Up(OreoLocalGesture.ButtonRight, x: 5, y: 6);
        Check("observe.right_up_not_consumed", !r.Consume && r.Delivered == 1);
        r = Down(OreoLocalGesture.ButtonMiddle, x: 7, y: 8);
        Check("observe.middle_not_consumed", !r.Consume && r.Delivered == 1);
        r = Up(OreoLocalGesture.ButtonMiddle, x: 7, y: 8);
        Check("observe.middle_up_not_consumed", !r.Consume && r.Delivered == 1);
        Check("observe.buttons_drained", g.TryPoll(out var allButtons) && allButtons.Length == 4 && allButtons[0].Button == GestureButton.Right && allButtons[1].Button == GestureButton.Right && allButtons[2].Button == GestureButton.Middle && allButtons[3].Button == GestureButton.Middle);
        Check("observe.never_captured", !g.IsCaptured && !_eng.CaptureHeld && !_eng.Suppressed);

        // A not-subscribed poll on a fresh facade fails InvalidArgument without a host call.
        var fresh = new ExtensionContext(AllocateHost(RuntimeB)).LocalGestures;
        int before = _eng.PollCalls;
        Check("observe.unsubscribed_poll_false", !fresh.TryPoll(out _) && fresh.LastStatus == OreoStatus.InvalidArgument && _eng.PollCalls == before);
        FreeHost(host);
    }

    private static void CaptureTests()
    {
        Reset();
        var hostA = AllocateHost(RuntimeA);
        var hostB = AllocateHost(RuntimeB);
        var a = new ExtensionContext(hostA).LocalGestures;
        var b = new ExtensionContext(hostB).LocalGestures;
        Check("capture.subscribe_a", a.TrySubscribe(out var tokenA));
        Check("capture.subscribe_b", b.TrySubscribe(out var tokenB) && tokenB != tokenA);

        // No observed gesture yet: refused NotFound, nothing consumed.
        var receipt = a.TryCapture();
        Check("capture.no_gesture_refused", receipt.Refused && receipt.Status == OreoStatus.NotFound && receipt.Token == tokenA && receipt.Button == GestureButton.None && receipt.PointerId == OreoLocalGesture.PointerMouse);
        Check("capture.no_gesture_not_captured", !a.IsCaptured && !_eng.StockCancelPending && !_eng.Suppressed);
        Equal("capture.no_gesture_host_call", _eng.TryCaptureCalls, 1);

        // Both observers see Down and Move; stock sees them too.
        var r = Down(OreoLocalGesture.ButtonLeft, mods: (uint)GestureModifiers.Shift, x: 20, y: 30);
        Check("capture.down_observed_both", !r.Consume && r.Delivered == 2 && !r.Captured);
        r = Move(21, 31, mods: (uint)GestureModifiers.Shift);
        Check("capture.move_observed_both", !r.Consume && r.Delivered == 2);
        Check("capture.a_poll_prefix", a.TryPoll(out var aPrefix) && aPrefix.Length == 2 && aPrefix[0].IsDown && aPrefix[1].IsMove);
        Check("capture.b_poll_prefix", b.TryPoll(out var bPrefix) && bPrefix.Length == 2 && bPrefix[0].IsDown && bPrefix[1].IsMove);

        // A explicitly captures after observing the held left button.
        var cap = a.TryCapture();
        Check("capture.a_captured", cap.Captured && cap.Succeeded && !cap.Refused && cap.Status == OreoStatus.Ok && cap.Token == tokenA && cap.PointerId == OreoLocalGesture.PointerMouse);
        Equal("capture.a_button", cap.Button, GestureButton.Left);
        Check("capture.a_state", a.IsCaptured && a.CapturedButton == GestureButton.Left && a.LastStatus == OreoStatus.Ok);
        Check("capture.engine_state", _eng.CaptureHeld && _eng.CaptureToken == tokenA && _eng.StockCancelPending && _eng.Suppressed);
        Equal("capture.a_trycapture_calls", _eng.TryCaptureCalls, 2);

        // Idempotent for the owner; B's attempt is refused.
        var again = a.TryCapture();
        Check("capture.owner_idempotent", again.Captured && again.Button == GestureButton.Left);
        var bRefused = b.TryCapture();
        Check("capture.b_refused", bRefused.Refused && bRefused.Status == OreoStatus.Refused && bRefused.Token == tokenB && !b.IsCaptured && b.LastStatus == OreoStatus.Refused);
        Check("capture.still_a_engine", _eng.CaptureHeld && _eng.CaptureToken == tokenA);

        // B was terminated with Cancel stamped at capture; A keeps its prefix.
        Check("capture.b_cancelled", b.TryPoll(out var bAfter) && bAfter.Length == 1 && bAfter[0].IsCancel && bAfter[0].Button == GestureButton.Left && bAfter[0].X == 21 && bAfter[0].Y == 31 && bAfter[0].Frame == 6 && bAfter[0].TimestampMicros == 110 && bAfter[0].Token == tokenB && !b.IsCaptured);
        Check("capture.b_empty_after_cancel", b.TryPoll(out var bEmpty) && bEmpty.Length == 0);

        // Captured events are consumed from stock and delivered only to A.
        r = Move(60, 70, mods: (uint)GestureModifiers.Shift, frame: 9, ts: 200);
        Check("capture.move_consumed", r.Consume && r.Captured && r.Delivered == 1);
        r = Up(OreoLocalGesture.ButtonLeft, x: 60, y: 70, frame: 10, ts: 260);
        Check("capture.up_consumed", r.Consume && r.Captured && r.Delivered == 1);
        Check("capture.auto_released_engine", !_eng.CaptureHeld && !_eng.Suppressed && _eng.PressedMask == 0);
        Check("capture.a_drains_tail", a.TryPoll(out var tail) && tail.Length == 2 && tail[0].IsMove && tail[1].IsUp);
        Check("capture.tail_fields", tail[0].Button == GestureButton.Left && tail[0].X == 60 && tail[0].Y == 70 && tail[0].Frame == 9 && tail[0].TimestampMicros == 200 && tail[0].HasModifier(GestureModifiers.Shift) && tail[1].Button == GestureButton.Left && tail[1].Frame == 10 && tail[1].TimestampMicros == 260 && tail[1].Token == tokenA);
        Check("capture.sdk_auto_released", !a.IsCaptured && a.CapturedButton == GestureButton.None);
        Check("capture.b_saw_nothing_more", b.TryPoll(out var bNoMore) && bNoMore.Length == 0);

        // The next gesture is observer-mode again; capture binds its own button.
        r = Down(OreoLocalGesture.ButtonRight, x: 1, y: 2);
        Check("capture.next_down_observed_both", !r.Consume && r.Delivered == 2);
        Check("capture.a_poll_next", a.TryPoll(out var next) && next.Length == 1 && next[0].IsDown && next[0].Button == GestureButton.Right);
        var capRight = a.TryCapture();
        Check("capture.right_bound", capRight.Captured && capRight.Button == GestureButton.Right && a.IsCaptured && a.CapturedButton == GestureButton.Right);
        Check("capture.right_stock_cancel_pending_again", _eng.StockCancelPending);

        FreeHost(hostA);
        FreeHost(hostB);
    }

    private static void EarlyReleaseTests()
    {
        Reset();
        var hostA = AllocateHost(RuntimeA);
        var hostB = AllocateHost(RuntimeB);
        var a = new ExtensionContext(hostA).LocalGestures;
        var b = new ExtensionContext(hostB).LocalGestures;
        Check("release.subscribe_a", a.TrySubscribe(out var tokenA));
        Check("release.subscribe_b", b.TrySubscribe(out _));

        // No capture yet: Release is a successful idempotent no-op.
        Equal("release.noop_status", a.Release(), OreoStatus.Ok);
        Equal("release.noop_host_called", _eng.ReleaseCalls, 1);
        Check("release.noop_not_captured", !a.IsCaptured);

        var r = Down(OreoLocalGesture.ButtonRight, x: 30, y: 40);
        Check("release.down_observer", !r.Consume && r.Delivered == 2);
        Check("release.a_poll_down", a.TryPoll(out var downEvt) && downEvt.Length == 1 && downEvt[0].IsDown && downEvt[0].Button == GestureButton.Right);
        Check("release.b_poll_down", b.TryPoll(out var bDown) && bDown.Length == 1 && bDown[0].IsDown);
        var cap = a.TryCapture();
        Check("release.right_captured", cap.Captured && cap.Button == GestureButton.Right && a.IsCaptured && _eng.StockCancelPending);
        Equal("release.early_status", a.Release(), OreoStatus.Ok);
        Check("release.sdk_cleared", !a.IsCaptured && a.CapturedButton == GestureButton.None);
        Check("release.engine_suppressed_until_up", !_eng.CaptureHeld && _eng.Suppressed && _eng.PressedMask != 0);
        Equal("release.b_has_cancel", b.TryPoll(out var bCancel) ? bCancel.Length : -1, 1);
        Check("release.b_cancel_is_terminal", bCancel[0].IsCancel && bCancel[0].Button == GestureButton.Right);

        // The held remainder is swallowed: no stock, no observer delivery, and
        // the former capturer does not see a Down-less Move/Up.
        r = Move(90, 91);
        Check("release.move_swallowed", r.Consume && !r.Captured && r.Delivered == 0);
        r = Up(OreoLocalGesture.ButtonRight, x: 90, y: 91);
        Check("release.up_swallowed", r.Consume && !r.Captured && r.Delivered == 0);
        Check("release.engine_cleared_after_up", !_eng.Suppressed && _eng.PressedMask == 0 && !_eng.CaptureHeld);
        Check("release.a_no_stray_events", a.TryPoll(out var aStray) && aStray.Length == 0);
        Check("release.b_no_stray_events", b.TryPoll(out var bStray) && bStray.Length == 0);
        Equal("release.idempotent_after_auto", a.Release(), OreoStatus.Ok);

        // The next gesture observes normally again.
        r = Down(OreoLocalGesture.ButtonLeft);
        Check("release.next_down_observer", !r.Consume && r.Delivered == 2);
        r = Up(OreoLocalGesture.ButtonLeft);
        Check("release.next_up_observer", !r.Consume && r.Delivered == 2);
        Check("release.a_next_events", a.TryPoll(out var aNext) && aNext.Length == 2 && aNext[0].IsDown && aNext[1].IsUp);
        Equal("release.b_next_events", b.TryPoll(out var bNext) ? bNext.Length : -1, 2);

        // Release of a plain observer (never captured) is still a successful no-op.
        Equal("release.observer_noop", b.Release(), OreoStatus.Ok);
        Check("release.observer_not_captured", !b.IsCaptured);

        // A not-subscribed facade never reaches a callback.
        var unsub = new ExtensionContext(hostA).LocalGestures;
        int calls = _eng.ReleaseCalls;
        Equal("release.not_subscribed_invalid", unsub.Release(), OreoStatus.InvalidArgument);
        Equal("release.not_subscribed_no_host_call", _eng.ReleaseCalls, calls);
        var unsubCapture = unsub.TryCapture();
        Check("release.not_subscribed_capture_invalid", unsubCapture.Refused && unsubCapture.Status == OreoStatus.InvalidArgument && unsubCapture.Token == 0 && unsubCapture.Button == GestureButton.None);

        // Release by a non-owner while A holds capture is refused.
        r = Down(OreoLocalGesture.ButtonMiddle);
        Check("release.owner_down", !r.Consume);
        Check("release.owner_poll", a.TryPoll(out _));
        Check("release.owner_poll_b", b.TryPoll(out _));
        Check("release.owner_captured", a.TryCapture().Captured);
        Equal("release.non_owner_refused", b.Release(), OreoStatus.Refused);
        Check("release.owner_still_captured", a.IsCaptured && _eng.CaptureHeld && _eng.CaptureToken == tokenA);
        Equal("release.owner_releases", a.Release(), OreoStatus.Ok);
        Check("release.capture_released", !a.IsCaptured && !_eng.CaptureHeld);

        FreeHost(hostA);
        FreeHost(hostB);
    }

    private static void CancelTests()
    {
        Reset();
        var hostA = AllocateHost(RuntimeA);
        var hostB = AllocateHost(RuntimeB);
        var a = new ExtensionContext(hostA).LocalGestures;
        var b = new ExtensionContext(hostB).LocalGestures;
        Check("cancel.subscribe_a", a.TrySubscribe(out var tokenA));
        Check("cancel.subscribe_b", b.TrySubscribe(out var tokenB));

        // Observer cancellation: both get Down then Cancel, no dangling gesture.
        var r = Down(OreoLocalGesture.ButtonLeft, x: 12, y: 13, frame: 20, ts: 500);
        Check("cancel.down_observed", !r.Consume && r.Delivered == 2);
        Check("cancel.a_poll_down", a.TryPoll(out var aDown) && aDown.Length == 1);
        Check("cancel.b_poll_down", b.TryPoll(out var bDown) && bDown.Length == 1);
        EngineCancelAll();
        Check("cancel.a_events", a.TryPoll(out var aCancel) && aCancel.Length == 1 && aCancel[0].IsCancel && aCancel[0].Button == GestureButton.Left && aCancel[0].X == 12 && aCancel[0].Y == 13 && aCancel[0].Frame == 20 && aCancel[0].TimestampMicros == 500 && aCancel[0].Token == tokenA);
        Check("cancel.b_events", b.TryPoll(out var bCancel) && bCancel.Length == 1 && bCancel[0].IsCancel && bCancel[0].Button == GestureButton.Left && bCancel[0].Token == tokenB);
        Check("cancel.none_captured", !a.IsCaptured && !b.IsCaptured && !_eng.CaptureHeld && !_eng.Suppressed);
        // Second cancel is a no-op; next gesture is fresh observer mode.
        EngineCancelAll();
        Check("cancel.idempotent_empty", a.TryPoll(out var aEmpty) && aEmpty.Length == 0 && b.TryPoll(out var bEmpty) && bEmpty.Length == 0);
        r = Down(OreoLocalGesture.ButtonRight);
        Check("cancel.next_down_fresh", !r.Consume && r.Delivered == 2);
        Check("cancel.a_poll_fresh", a.TryPoll(out var aFresh) && aFresh.Length == 1 && aFresh[0].IsDown && aFresh[0].Button == GestureButton.Right);

        // Captured cancellation: the capture owner gets the terminal Cancel and
        // capture is released; the next gesture is observer-mode again.
        var cap = a.TryCapture();
        Check("cancel.captured", cap.Captured && cap.Button == GestureButton.Right && a.IsCaptured);
        EngineCancelAll();
        Check("cancel.capture_auto_released_engine", !_eng.CaptureHeld && !_eng.Suppressed);
        Check("cancel.a_has_captured_cancel", a.TryPoll(out var aCapturedCancel) && aCapturedCancel.Length == 1 && aCapturedCancel[0].IsCancel && aCapturedCancel[0].Button == GestureButton.Right);
        Check("cancel.capture_auto_released_sdk", !a.IsCaptured && a.CapturedButton == GestureButton.None);
        r = Down(OreoLocalGesture.ButtonLeft);
        Check("cancel.ge_down_after_capture_cancel", !r.Consume && r.Delivered == 2);
        r = Up(OreoLocalGesture.ButtonLeft);
        Check("cancel.ge_up_after_capture_cancel", !r.Consume && r.Delivered == 2);
        Check("cancel.a_fresh_events", a.TryPoll(out var aGe) && aGe.Length == 2 && aGe[0].IsDown && aGe[1].IsUp);
        FreeHost(hostA);
        FreeHost(hostB);
    }

    private static void ErrorAndStatusTests()
    {
        Reset();
        _eng.Registered.Add(0xC0C);
        var hostC = AllocateHost(0xC0C);
        var hostA = AllocateHost(RuntimeA);
        var c = new ExtensionContext(hostC).LocalGestures;
        var a = new ExtensionContext(hostA).LocalGestures;

        // Subscribe status mapping and no token on refusal.
        _eng.ForcedSubscribeStatus = -1; Equal("error.subscribe_invalid", c.Subscribe(), OreoStatus.InvalidArgument); Check("error.subscribe_no_token", !c.IsSubscribed && c.Token == 0);
        _eng.ForcedSubscribeStatus = -4; Equal("error.subscribe_refused", c.Subscribe(), OreoStatus.Refused);
        _eng.ForcedSubscribeStatus = -6; Equal("error.subscribe_limit", c.Subscribe(), OreoStatus.Limit);
        _eng.ForcedSubscribeStatus = -7; Equal("error.subscribe_version", c.Subscribe(), OreoStatus.VersionMismatch);
        _eng.ForcedSubscribeStatus = -9; Equal("error.subscribe_disabled", c.Subscribe(), OreoStatus.Disabled);
        _eng.ForcedSubscribeStatus = -42; Equal("error.subscribe_unknown_internal", c.Subscribe(), OreoStatus.Internal);
        _eng.ForcedSubscribeStatus = 0;
        Check("error.subscribe_recovers", c.TrySubscribe(out var tokenC) && c.IsSubscribed && tokenC != 0);

        // Poll status mapping (negative host returns).
        int[] pollErrors = { -1, -2, -4, -6, -9, -77 };
        OreoStatus[] pollExpected = { OreoStatus.InvalidArgument, OreoStatus.NotFound, OreoStatus.Refused, OreoStatus.Limit, OreoStatus.Disabled, OreoStatus.Internal };
        for (int i = 0; i < pollErrors.Length; i++)
        {
            _eng.ForcedPollStatus = pollErrors[i];
            var ok = c.TryPoll(out var evs);
            Equal($"error.poll_{pollErrors[i]}_status", c.LastStatus, pollExpected[i]);
            Check($"error.poll_{pollErrors[i]}_false_empty", !ok && evs.Length == 0);
        }
        _eng.ForcedPollStatus = 0;

        // A host batch stamped for another token is a contract violation.
        _eng.DropLastDrained = true;
        Check("error.token_mismatch_setup", !Down(OreoLocalGesture.ButtonLeft).Consume);
        Check("error.token_mismatch_poll_false", !c.TryPoll(out var bad) && bad.Length == 0 && c.LastStatus == OreoStatus.Internal);
        _eng.DropLastDrained = false;
        Check("error.poll_recovers_empty", c.TryPoll(out var recovered) && recovered.Length == 0 && c.LastStatus == OreoStatus.Ok);

        // TryCapture status mapping. No active gesture on C now.
        Check("error.c_has_no_gesture", c.LastStatus == OreoStatus.Ok);
        int[] captureErrors = { 1, 2, 4, 6, 9, 77 };
        OreoStatus[] captureExpected = { OreoStatus.InvalidArgument, OreoStatus.NotFound, OreoStatus.Refused, OreoStatus.Limit, OreoStatus.Disabled, OreoStatus.Internal };
        for (int i = 0; i < captureErrors.Length; i++)
        {
            _eng.ForcedTryCaptureStatus = captureErrors[i];
            var cap = c.TryCapture();
            Equal($"error.capture_{captureErrors[i]}_status", cap.Status, captureExpected[i]);
            Check($"error.capture_{captureErrors[i]}_refused", cap.Refused && cap.Token == tokenC && cap.Button == GestureButton.None && c.LastStatus == captureExpected[i] && !c.IsCaptured);
        }
        _eng.ForcedTryCaptureStatus = 0;

        // Release status mapping.
        int[] releaseErrors = { 1, 2, 4, 9, 77 };
        OreoStatus[] releaseExpected = { OreoStatus.InvalidArgument, OreoStatus.NotFound, OreoStatus.Refused, OreoStatus.Disabled, OreoStatus.Internal };
        for (int i = 0; i < releaseErrors.Length; i++)
        {
            _eng.ForcedReleaseStatus = releaseErrors[i];
            Equal($"error.release_{releaseErrors[i]}_status", c.Release(), releaseExpected[i]);
            Equal("error.release_last_status", c.LastStatus, releaseExpected[i]);
        }
        _eng.ForcedReleaseStatus = 0;
        Equal("error.release_recovers", c.Release(), OreoStatus.Ok);
        _eng.ForcedUnsubscribeStatus = -4;
        Equal("error.unsubscribe_refused", c.Unsubscribe(), OreoStatus.Refused);
        Check("error.unsubscribe_clears_local_token", !c.IsSubscribed && c.Token == 0);
        _eng.ForcedUnsubscribeStatus = 0;

        // Unregistered runtime is refused on every entry point.
        Check("error.a_subscribed", a.TrySubscribe(out var tokenA));
        Check("error.a_down", !Down(OreoLocalGesture.ButtonLeft).Consume);
        Check("error.a_poll", a.TryPoll(out var aEvt) && aEvt.Length == 1);
        _eng.Registered.Remove(RuntimeA);
        _eng.Subs.Remove(RuntimeA); // engine unload drops the subscription with the runtime
        Check("error.unregistered_poll_false", !a.TryPoll(out var none) && none.Length == 0 && a.LastStatus == OreoStatus.Refused);
        var refused = a.TryCapture();
        Check("error.unregistered_capture_refused", refused.Refused && refused.Status == OreoStatus.Refused && refused.Token == tokenA);
        Equal("error.unregistered_release_refused", a.Release(), OreoStatus.Refused);
        Equal("error.unregistered_unsubscribe_refused", a.Unsubscribe(), OreoStatus.Refused);
        Check("error.unregistered_token_cleared", !a.IsSubscribed);
        Equal("error.unregistered_resubscribe_refused", a.Subscribe(), OreoStatus.Refused);
        _eng.Registered.Add(RuntimeA);
        Check("error.resubscribe_new_token", a.TrySubscribe(out var tokenA2) && tokenA2 != tokenA && a.IsSubscribed);
        Check("error.captured_flag_survived_refusals", !a.IsCaptured);

        FreeHost(hostC);
        FreeHost(hostA);
    }

    private static void LifecycleTests()
    {
        Reset();
        var hostA = AllocateHost(RuntimeA);
        var a = new ExtensionContext(hostA).LocalGestures;
        Check("life.subscribe", a.TrySubscribe(out var token));
        Check("life.down", !Down(OreoLocalGesture.ButtonLeft).Consume);
        Check("life.poll", a.TryPoll(out var ev) && ev.Length == 1);
        Check("life.dispose_releases_capture", a.TryCapture().Captured);
        int unsubs = _eng.UnsubscribeCalls;
        a.Dispose();
        Check("life.dispose_unsubscribed", !a.IsSubscribed && a.Token == 0 && !a.IsCaptured && _eng.UnsubscribeCalls == unsubs + 1);
        Check("life.dispose_engine_capture_released", !_eng.CaptureHeld && !_eng.Subs.ContainsKey(RuntimeA));
        Equal("life.dispose_idempotent", a.Unsubscribe(), OreoStatus.Ok);
        Equal("life.dispose_idempotent_no_host_call", _eng.UnsubscribeCalls, unsubs + 1);
        Check("life.resubscribe_after_dispose", a.TrySubscribe(out var token2) && token2 != token);
        // The remainder of the aborted gesture is not consumed with no subscribers.
        var r = Up(OreoLocalGesture.ButtonLeft);
        Check("life.no_subscriber_up_not_consumed", !r.Consume && r.Delivered == 0);

        // Explicit Unsubscribe with capture and a second subscriber keeps stock
        // suppression until buttons are up.
        Reset();
        var h1 = AllocateHost(RuntimeA);
        var h2 = AllocateHost(RuntimeB);
        var g1 = new ExtensionContext(h1).LocalGestures;
        var g2 = new ExtensionContext(h2).LocalGestures;
        var sub1 = g1.TrySubscribe(out var tok1);
        var sub2 = g2.TrySubscribe(out var tok2);
        Check("life.two_subscribe", sub1 && sub2 && tok1 != 0 && tok2 != 0 && tok1 != tok2);
        Check("life.two_down", !Down(OreoLocalGesture.ButtonLeft).Consume);
        Check("life.two_poll", g1.TryPoll(out _) && g2.TryPoll(out _));
        Check("life.two_capture", g1.TryCapture().Captured && _eng.CaptureHeld);
        Equal("life.owner_unsubscribe_status", g1.Unsubscribe(), OreoStatus.Ok);
        Check("life.owner_unsubscribed", !g1.IsSubscribed && !g1.IsCaptured && !_eng.CaptureHeld && _eng.Suppressed && _eng.Subs.ContainsKey(RuntimeB));
        var r2 = Move(5, 6);
        Check("life.remainder_swallowed", r2.Consume && r2.Delivered == 0);
        r2 = Up(OreoLocalGesture.ButtonLeft);
        Check("life.up_swallowed", r2.Consume && r2.Delivered == 0 && !_eng.Suppressed);
        r2 = Down(OreoLocalGesture.ButtonRight);
        Check("life.b_observes_again", !r2.Consume && r2.Delivered == 1);
        r2 = Up(OreoLocalGesture.ButtonRight);
        Check("life.b_up_observed", !r2.Consume && r2.Delivered == 1);
        // B saw its observed left gesture terminated by Cancel when A captured,
        // then observed the fresh right-button gesture below.
        Check("life.b_events", g2.TryPoll(out var bEv) && bEv.Length == 3 && bEv[0].IsCancel && bEv[0].Button == GestureButton.Left && bEv[1].IsDown && bEv[1].Button == GestureButton.Right && bEv[2].IsUp && bEv[2].Button == GestureButton.Right);
        Check("life.b_token_unchanged", tok2 != tok1);
        FreeHost(h1);
        FreeHost(h2);
        FreeHost(hostA);
    }

    private static int Main()
    {
        GuardTests();
        TypeTests();
        ObserverTests();
        CaptureTests();
        EarlyReleaseTests();
        CancelTests();
        ErrorAndStatusTests();
        LifecycleTests();
        Console.WriteLine($"[LOCAL-GESTURE-TESTS] RESULT passed={_passed} failed={_failed}");
        return _failed == 0 ? 0 : 1;
    }
}

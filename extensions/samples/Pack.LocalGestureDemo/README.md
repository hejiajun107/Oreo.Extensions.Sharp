# LocalGestureDemo / Pack.LocalGestureDemo — generic local pointer gestures (C6)

`LocalGestureDemo` is a pure `FrameEnd` managed component that uses only the
public `Oreo.Extensions` SDK surface. It demonstrates the generic local pointer
gesture service added for C6; nothing in it is Mars- or feature-named.

## Public surface

Obtained from `ExtensionContext.LocalGestures` (`ExtensionLocalGestures` in
`Oreo.Extensions.Sdk/LocalGestures.cs`):

| Member | Meaning |
|---|---|
| `IsAvailable` | Guard passed: host non-null, `StructSize >= 232`, ABI major 1, `OreoHostCapabilities.LocalGestureV1` (bit 4) set, all five appended callbacks non-null. Older hosts are never read past offset 191. |
| `Subscribe()` / `TrySubscribe(out token)` | Registers this runtime as an observer; returns a nonzero subscription/capture token (`Token`). Idempotent per runtime. Returns `OreoStatus.Unsupported` on an older host. |
| `TryPoll(out GestureEvent[])` / `Poll()` | Drains the bounded per-subscription FIFO (128 events) in order: `Down`, zero or more `Move`, then one terminal `Up` or `Cancel`. `TryPoll` never throws. |
| `TryCapture()` | Explicit capture of the active observed gesture (most recently pressed held button). Returns `GestureCapture { Status, Token, Button, PointerId }`; `Captured` is true only for `OreoStatus.Ok`. Refused with `NotFound` when no gesture is active, `Refused` when another subscriber owns capture or the token is not this runtime's, `Unsupported` on an older host. |
| `Release()` | Releases a capture owned by this token early; idempotent no-op when none is held. |
| `Unsubscribe()` / `Dispose()` | Releases capture and drops this runtime's subscription and queued events. |
| `IsCaptured` / `CapturedButton` | SDK-side capture state, set by a successful `TryCapture()` and cleared by the captured `Up`/`Cancel`, `Release()` or `Unsubscribe()`. |

`GestureEvent` carries `Kind` (`GestureEventKind.Down/Move/Up/Cancel`),
`Button` (`GestureButton.None/Left/Right/Middle`), `Modifiers`
(`[Flags] GestureModifiers.None/Shift/Control/Alt/Super`), frame-pixel `X`/`Y`,
monotonic `TimestampMicros`, simulation `Frame`, `PointerId`
(`OreoLocalGesture.PointerMouse`) and the subscription `Token`. Helpers:
`IsDown/IsMove/IsUp/IsCancel/IsTerminal`, `HasModifier(...)`,
`TimestampMilliseconds`.

### Semantics

- **Observer by default.** Polling copies never consume, delay or reorder a
  stock click, selection, band box, camera pan, right-click order, minimap drag,
  placement or chat/menu interaction. The stock route runs exactly as without a
  subscription.
- **Capture is explicit and after observation.** `TryCapture()` binds the held
  gesture and asks the engine to cancel any pending stock pointer gesture
  (band box, formation line, placement/targeting mode, minimap/chrome/dialog
  pointer holds, WASM module capture, overlay press/hover). The capturer then
  receives the following moves/release only; stock never sees the captured
  release/click and every other observer's in-flight gesture gets a terminal
  `Cancel`.
- **Capture ends automatically** after the captured button's `Up` is delivered
  (or on `Cancel`). `Release()` ends it early; the remaining held gesture stays
  hidden from stock and observers until all buttons are up. A new gesture needs
  a new `TryCapture()`.
- **Terminal `Cancel`** is delivered to in-flight observers/capturer on focus
  loss/blur, pause/menu/modal, chat edit, layout edit/input lock, replay/
  watcher/outcome/load, scenario teardown and runtime unload. Runtime unload
  drops the subscription and releases capture.
- **Bounded FIFO.** 128 events per subscription; terminal edges are never
  coalesced. When full, consecutive trailing `Move`s merge into the newest and
  an edge event evicts the oldest queued `Move` first. Poll regularly.
- **Local only.** No simulation write, hash, save, replay or network byte.

### Demo and probe

On `OnRegister` the component logs `[LOCAL-GESTURE] register ... available=...
subscribe=... token=... hold_frames=...`. Each `OnFrame` polls and logs every
event as `[LOCAL-GESTURE] ... kind=event n=N event=Down|Move|Up|Cancel button=...
modifiers=... x=... y=... event_frame=... ts_us=... pointer=1 token=...`.
After a button has been held for `VERA20K_LOCAL_GESTURE_DEMO_HOLD_FRAMES`
(default 3) simulation frames it calls `TryCapture()` and logs
`kind=capture status=... button=... captured=true|false`. Short clicks below
the threshold are never captured.

`artifacts/round86/mars/c6/run-gesture-probe.ps1` drives the muted
`-SPAWN -NOAUDIO` probe through the existing runtime-probe runner. It uses the
optional `-SPAWN`-only synthetic pointer driver
(`VERA20K_GESTURE_PROBE_START_FRAME`) that injects only through
`dispatch::handle_mouse_input` / `handle_cursor_moved_in_game`: hover move,
observed long press with drag moves, capture, captured move and release,
then an observer-mode short click. This is trace-level evidence over the real
client routing; it is not OS-input passthrough parity proof.

# SelectionDemo / Pack.SelectionDemo — generic local selection read/observe + local mutation (C2/C3)

`SelectionDemo` is a pure `FrameEnd` managed component that uses only the
public `Oreo.Extensions` SDK surface. It demonstrates the generic local
selection service added for C2/C3; nothing in it is Mars- or feature-named.

## Public surface

Obtained from `ExtensionContext.Selection` (`ExtensionLocalSelection` in
`Oreo.Extensions.Sdk/LocalSelection.cs`):

| Member | Meaning |
|---|---|
| `IsAvailable` | Guard passed: host non-null, `StructSize >= 176`, ABI major 1, `OreoHostCapabilities.LocalSelectionV1` (bit 2) set, all three appended callbacks non-null. Older hosts are never read past offset 151. |
| `TryGetSnapshot(out LocalSelectionSnapshot)` / `GetSnapshot()` | Latest published ordered local selection: `StableIds` in the engine's native order, monotonic `Revision`, scope `Epoch`, `Flags`/`Active`/`IsPending`/`IsCommitted`/`Phase`. Inactive/replay/watcher/paused/menu/load states report an inactive empty snapshot. |
| `TryPollChange(out LocalSelectionSnapshot)` | Main-thread poll subscription: first success returns the initial snapshot; later calls return true only when revision or epoch changed (intervening changes coalesce). |
| `Apply(LocalSelectionOperation, ReadOnlySpan<ulong>)`, `Replace`, `Add`, `Remove`, `Clear` | One generic local mutation. Returns `LocalSelectionReceipt { Status, Reason, Sequence, Epoch, Revision }`: `Accepted` (queued FIFO, monotonic sequence) or `Refused` with typed reason (`NotAuthorized`, `InvalidArgument`, `Inactive`, `Replay`, `Watcher`, `InputLocked`, `NoLocalPlayer`, `QueueLimit`, `Limit`, `Unavailable`). |
| `PollOutcomes()` / `TryPollOutcomes(out ...)` | Non-destructive terminal outcomes for accepted requests (newest 128 retained): `Applied` with `None` when ordered membership changed, `Applied` with `NoChange` when stock admission left it unchanged, or `Refused` with the scope reason. |

### Semantics and scope

- The snapshot is the existing `MatchInputState` selection ledger read through
  `selected_in_order` / `selected_stable_ids_in_order`: native order, pending
  local state until the simulation commits, then committed selected bits, with
  logic-driven selects admitted by the existing reconciliation.
- `Replace` maps to `{clear:true, select:ids}` (empty list clears), `Add` to
  `{clear:false, select:ids}`, `Remove` to `{clear:false, deselect:ids}` and
  `Clear` to `{clear:true}`. Every accepted request goes through the engine's
  existing stock selection path (`apply_selection_mutation`): the same
  `techno_select_admits` / `can_select_object` / `select_unselects_all`
  admission, pending ledger update, local `Command::Select` frame ingress,
  voice latch and UI sounds as input selection. Per-subject admission is not
  reimplemented or bypassed: an Add of a foreign/unselectable subject is
  accepted structurally, then reports `Applied` + `NoChange` with an unchanged
  membership.
- Local-only: the stock path schedules the local `Command::Select` frame-ingress
  command; no network packet is produced. It is not presentation-only: it
  writes the local player's engine-authoritative selection ledger and the
  simulation's local selected bits when committed (and can raise the local
  Selected event in single-player as stock selection does). It is refused in
  replay playback, watcher/observer sessions, with input locked, without a
  local player, and off the local active battlefield (shell, pause/menu/modal,
  load, outcome).
- Main-thread only, poll-based: call from component hooks (for example
  `OnFrame`); nothing is asynchronous or thread-safe. The host never retains a
  managed pointer. The receipt returned by `Apply` is the synchronous
  authorization/queue decision; call `PollOutcomes` on later frames for the
  terminal result.

## Package-only use

The C# surface is in the SDK project/package; no engine header or extra
reference is needed. The probe pack here is a thin NativeAOT project:

```powershell
dotnet publish extensions/samples/Pack.SelectionDemo/Pack.SelectionDemo.csproj -c Release -r win-x64 -o <out-dir>
```

The output `OreoPack.SelectionDemo.dll` is loaded with the existing
`OREO_NATIVE_EXTENSIONS=<absolute pack path>` environment variable.

## Demo/probe markers

`SelectionDemoComponent` logs change-only `[LOCAL-SEL]` markers through
`context.Log`:

- `register component=demo.selection.demo ... available=<bool> targets=<ids> foreign=<id|none>`
- `frame=<n> kind=snapshot revision=<r> epoch=<e> phase=<Inactive|Pending|Committed> active=<bool> count=<n> ids=<hex,...>`
- `frame=<n> kind=receipt op=<Replace|Add|Remove|Clear> ids=<hex,...> status=<Accepted|Applied|Refused> reason=<Reason> seq=<n> epoch=<e> revision=<r>`
- `frame=<n> kind=outcome seq=<n> status=<Applied|Refused> reason=<Reason> epoch=<e> revision=<r>`

Without configuration it only observes the ledger and probes a zero-ID
`Replace` refusal plus an empty `Add`. With
`VERA20K_SELECTION_DEMO_IDS=166,16c,16d,167` and
`VERA20K_SELECTION_DEMO_FOREIGN=16f` it exercises Replace, Add, Remove, Clear,
an immediate `InvalidArgument` refusal, a stock-admission `Applied/NoChange`,
and a final Add/Clear against real selected units in the muted SPAWN fixture.

Evidence and raw logs from the real muted run live under
`artifacts/round86/mars/c2c3/`.

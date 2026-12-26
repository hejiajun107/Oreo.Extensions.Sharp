# LocalPresentationDemo / Pack.LocalPresentationDemo — generic local presentation contribution (C5)

`LocalPresentationDemo` is a pure `FrameEnd` managed component that uses only
the public `Oreo.Extensions` SDK surface. It demonstrates the generic local
per-object presentation service added for C5; nothing in it is Mars- or
feature-named.

## Public surface

Obtained from `ExtensionContext.LocalPresentation` (`ExtensionLocalPresentation`
in `Oreo.Extensions.Sdk/LocalPresentation.cs`):

| Member | Meaning |
|---|---|
| `IsAvailable` | Guard passed: host non-null, `StructSize >= 192`, ABI major 1, `OreoHostCapabilities.LocalPresentationV1` (bit 3) set, both appended callbacks non-null. Older hosts are never read past offset 175. |
| `Apply(ReadOnlySpan<LocalPresentationContribution>)` | Replaces this runtime's complete per-subject set in one atomic call (empty clears). The list may be in any order; it is sorted by subject, and zero/duplicate subjects, reserved RGB high bits and out-of-range intensities are refused locally. Returns `LocalPresentationReceipt { Status, Reason, Generation, Epoch }`. |
| `Clear()` | Empty set; always accepted for an authorized runtime, even while the local scope is inactive. |
| `Tint(subject, rgb, intensityMilli)` / `Hide(subject)` | Convenience wrappers that replace the set with one contribution. |
| `TryGetState(out LocalPresentationSnapshot)` / `GetState()` | Reads back this runtime's accepted entries in ascending subject order plus the host redraw `Generation`, scope `Epoch` and `Active` flag. |

`LocalPresentationContribution` carries:

- `Subject`: stable object ID (the same ID selection and read models use).
- `TintRgb`: `0x00RRGGBB`; its RGB565 word is ORed into the custom tint word
  (black adds no colour).
- `IntensityMilli`: signed additive intensity in thousandths; `1000` adds one
  full unit and `-250` dims by a quarter. Accepted range `-10000..=10000`.
- `Hidden`: suppress the body draw on this viewer only; selection and picking
  still work.

Helpers: `LocalPresentationContribution.Tint`, `.Brightness`, `.TintAndHide`,
`.Hide`, `.HasTint`, `.Intensity` (full units).

### Semantics

- Local-only: contributions are never written to the simulation, its hash,
  saves, replays or the network, and no remote peer sees them.
- The engine's main-thread pump folds accepted contributions into the same
  client-only `LocalLook` map that WASM client module decorations use, so
  `custom_tint` composes them by ORing RGB565 words and adding intensities in
  thousandths; hidden is ORed. WASM decorations and managed contributions on
  one object coexist.
- `Generation` is the redraw token. It advances only when the effective local
  picture changes; the still-frame gate carries it only while contributions
  are active, so a pulse forces bounded repaints while the simulation stands
  still, an identical re-apply draws nothing, and `Clear()` returns the gate to
  its keyless stock state after one cleanup redraw.
- Entries are pruned when their subject dies or leaves the local world
  (advancing the generation), and are dropped when the runtime unloads, a
  scenario epoch changes, or the match is retired/replaced.
- A non-empty `Apply` is refused with `Inactive` while no local active
  battlefield is live; `Clear()` is accepted for cleanup.

## Demo probe

With `VERA20K_LOCAL_PRESENTATION_DEMO_IDS=166,16c,16d,167` the component
pulses a gold tint whose intensity cycles `300, 700, 1100, 700` thousandths
every 20 frames, reading its state back after each accepted pulse, then clears
at frame `VERA20K_LOCAL_PRESENTATION_DEMO_CLEAR_FRAME` (default `140`). Every
change logs one `[LOCAL-PRES]` marker. With no IDs it only logs its
availability at registration.

`artifacts/round86/mars/c5/run-presentation-probe.ps1` runs the muted
`-SPAWN -NOAUDIO` probe through the existing runtime-probe runner.

using System;
using System.Collections.Generic;
using System.Globalization;
using Oreo.Extensions;

namespace LocalPresentationDemo;

/// <summary>
/// C5 generic local presentation demo/probe: a pure FrameEnd component using
/// only public <c>Oreo.Extensions</c> APIs. It pulses a local-only tint and
/// additive intensity on the stable subject IDs named by the optional
/// <c>VERA20K_LOCAL_PRESENTATION_DEMO_IDS</c> environment variable (hex,
/// comma-separated, for example <c>166,16c,16d,167</c>), reads the accepted
/// state back through <see cref="ExtensionLocalPresentation.TryGetState"/>,
/// then clears its own contributions at frame
/// <c>VERA20K_LOCAL_PRESENTATION_DEMO_CLEAR_FRAME</c> (default 140).
/// <para>
/// Every pulse step changes only the local tint/intensity contribution; the
/// simulation is not written and no network state is involved. The engine
/// advances its redraw generation on each effective change so the still
/// battlefield repaints, and returns to a keyless stock picture after the
/// clear. With no IDs the component only reports availability and does
/// nothing.
/// </para>
/// Every change is logged once with the stable <c>[LOCAL-PRES]</c> marker.
/// </summary>
[OreoExtension(Id = "demo.local.presentation", Version = "1.0.0", Schema = 1)]
[OreoHookBinding(OreoAbi.HookFrameEnd)]
[OreoGlobal(OreoAbi.HookFrameEnd)]
public partial class LocalPresentationDemoComponent : OreoExtensionBase
{
    public const string IdsEnvName = "VERA20K_LOCAL_PRESENTATION_DEMO_IDS";
    public const string ClearFrameEnvName = "VERA20K_LOCAL_PRESENTATION_DEMO_CLEAR_FRAME";
    public const uint PulseTintRgb = 0x00FFD000;
    private const int PulseEveryFrames = 20;
    private static readonly int[] PulseMilli = { 300, 700, 1100, 700 };

    private ExtensionContext? _context;
    private ulong[] _targets = Array.Empty<ulong>();
    private int _clearFrame = 140;
    private bool _registered;
    private int _lastStep = -1;
    private bool _cleared;
    private ulong _lastGeneration;

    private static string F(long value) => value.ToString(CultureInfo.InvariantCulture);
    private static string Hex(ulong value) => value.ToString("x16", CultureInfo.InvariantCulture);

    private static string Ids(ReadOnlySpan<ulong> ids)
    {
        if (ids.Length == 0) return "none";
        var parts = new string[ids.Length];
        for (int i = 0; i < ids.Length; i++) parts[i] = Hex(ids[i]);
        return string.Join(",", parts);
    }

    private static void Emit(ExtensionContext context, string text)
    {
        try { context.Log(text); } catch { }
    }

    private static ulong[] ParseIds(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return Array.Empty<ulong>();
        var seen = new HashSet<ulong>();
        var list = new List<ulong>();
        foreach (var part in raw.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var text = part.StartsWith("0x", StringComparison.OrdinalIgnoreCase) ? part[2..] : part;
            if (ulong.TryParse(text, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var value) && value != 0 && seen.Add(value))
                list.Add(value);
        }
        list.Sort();
        return list.ToArray();
    }

    private static int ParseClearFrame(string? raw)
    {
        return int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) && value >= 20 && value <= 100000
            ? value
            : 140;
    }

    public override void OnRegister(ExtensionContext context)
    {
        _context = context;
        _targets = ParseIds(Environment.GetEnvironmentVariable(IdsEnvName));
        _clearFrame = ParseClearFrame(Environment.GetEnvironmentVariable(ClearFrameEnvName));
        _registered = true;
        bool available;
        try { available = context.LocalPresentation.IsAvailable; } catch { available = false; }
        Emit(context,
            "[LOCAL-PRES] register component=demo.local.presentation version=1.0.0 schema=1 hook=frameend available=" +
            (available ? "true" : "false") + " targets=" + Ids(_targets) + " clear_frame=" + F(_clearFrame));
    }

    public override void OnFrame(long frame)
    {
        var context = _context;
        if (context == null || !_registered) return;
        var presentation = context.LocalPresentation;
        if (!presentation.IsAvailable) return;
        if (_targets.Length == 0)
            return;

        if (!_cleared && frame >= _clearFrame)
        {
            try
            {
                var receipt = presentation.Clear();
                _cleared = true;
                _lastGeneration = receipt.Generation;
                Emit(context,
                    "[LOCAL-PRES] frame=" + F(frame) + " kind=clear status=" + receipt.Status + " reason=" + receipt.Reason +
                    " generation=" + receipt.Generation + " epoch=" + receipt.Epoch);
                if (presentation.TryGetState(out var state))
                    Emit(context,
                        "[LOCAL-PRES] frame=" + F(frame) + " kind=state generation=" + state.Generation + " epoch=" + state.Epoch +
                        " active=" + (state.Active ? "true" : "false") + " count=" + F(state.Count));
                else
                    Emit(context,
                        "[LOCAL-PRES] frame=" + F(frame) + " kind=error op=TryGetState status=" + presentation.LastStatus);
            }
            catch (Exception ex)
            {
                Emit(context, "[LOCAL-PRES] frame=" + F(frame) + " kind=error op=Clear detail=" + ex.GetType().Name);
            }
            return;
        }
        if (_cleared) return;
        // One pulse step every PulseEveryFrames after the first frames settle;
        // only the intensity changes, so only local presentation redraws.
        var step = (int)(frame / PulseEveryFrames);
        if (step < 1 || step == _lastStep) return;
        _lastStep = step;
        var milli = PulseMilli[(step - 1) % PulseMilli.Length];
        var contributions = new LocalPresentationContribution[_targets.Length];
        for (int i = 0; i < _targets.Length; i++)
            contributions[i] = LocalPresentationContribution.Tint(_targets[i], PulseTintRgb, milli);
        try
        {
            var receipt = presentation.Apply(contributions);
            if (receipt.IsAccepted) _lastGeneration = receipt.Generation;
            Emit(context,
                "[LOCAL-PRES] frame=" + F(frame) + " kind=pulse step=" + F(step) + " tint=" + PulseTintRgb.ToString("x6", CultureInfo.InvariantCulture) +
                " intensity=" + F(milli) + " status=" + receipt.Status + " reason=" + receipt.Reason +
                " generation=" + receipt.Generation + " epoch=" + receipt.Epoch + " targets=" + Ids(_targets));
            if (receipt.IsAccepted && presentation.TryGetState(out var state))
                Emit(context,
                    "[LOCAL-PRES] frame=" + F(frame) + " kind=state generation=" + state.Generation + " epoch=" + state.Epoch +
                    " active=" + (state.Active ? "true" : "false") + " count=" + F(state.Count));
        }
        catch (Exception ex)
        {
            Emit(context, "[LOCAL-PRES] frame=" + F(frame) + " kind=error op=Apply detail=" + ex.GetType().Name);
        }
    }
}

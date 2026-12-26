using System;
using System.Collections.Generic;
using System.Globalization;
using Oreo.Extensions;

namespace SelectionDemo;

/// <summary>
/// C2/C3 generic local selection demo/probe: a pure FrameEnd component using
/// only public <c>Oreo.Extensions</c> APIs. It observes the local selection
/// through <see cref="ExtensionLocalSelection.TryPollChange"/> and
/// <see cref="ExtensionLocalSelection.PollOutcomes"/>, and drives the generic
/// authorized local mutation operations (Replace/Add/Remove/Clear) through
/// <see cref="ExtensionLocalSelection"/>.
/// <para>
/// The demo is read-only until the optional environment variable
/// <c>VERA20K_SELECTION_DEMO_IDS</c> supplies comma-separated hexadecimal
/// stable subject IDs that are valid local selectable subjects in the loaded
/// fixture (for example <c>166,16c,16d,167</c>). An optional sixth entry
/// <c>VERA20K_SELECTION_DEMO_FOREIGN</c> names one subject the local player
/// cannot select (for example a neutral unit). With no IDs the component only
/// observes the selection ledger and performs invalid/no-op probes.
/// </para>
/// Every observed change and every receipt/outcome is logged once with the
/// stable <c>[LOCAL-SEL]</c> marker; nothing is logged per frame when nothing
/// changed.
/// </summary>
[OreoExtension(Id = "demo.selection.demo", Version = "1.0.0", Schema = 1)]
[OreoHookBinding(OreoAbi.HookFrameEnd)]
[OreoGlobal(OreoAbi.HookFrameEnd)]
public partial class SelectionDemoComponent : OreoExtensionBase
{
    public const string IdsEnvName = "VERA20K_SELECTION_DEMO_IDS";
    public const string ForeignEnvName = "VERA20K_SELECTION_DEMO_FOREIGN";

    private ExtensionContext? _context;
    private ulong[] _targets = Array.Empty<ulong>();
    private ulong _foreign;
    private bool _hasForeign;
    private bool _registered;
    private int _step;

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
        var list = new List<ulong>();
        foreach (var part in raw.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var text = part.StartsWith("0x", StringComparison.OrdinalIgnoreCase) ? part[2..] : part;
            if (ulong.TryParse(text, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var value) && value != 0)
                list.Add(value);
        }
        return list.ToArray();
    }

    public override void OnRegister(ExtensionContext context)
    {
        _context = context;
        _targets = ParseIds(Environment.GetEnvironmentVariable(IdsEnvName));
        var foreignText = Environment.GetEnvironmentVariable(ForeignEnvName);
        var foreign = ParseIds(foreignText);
        _hasForeign = foreign.Length > 0;
        _foreign = _hasForeign ? foreign[0] : 0;
        _registered = true;
        bool available;
        try { available = context.Selection.IsAvailable; } catch { available = false; }
        Emit(context,
            "[LOCAL-SEL] register component=demo.selection.demo version=1.0.0 schema=1 hook=frameend available=" +
            (available ? "true" : "false") +
            " targets=" + Ids(_targets) +
            " foreign=" + (_hasForeign ? Hex(_foreign) : "none"));
    }

    public override void OnFrame(long frame)
    {
        var context = _context;
        if (context == null || !_registered) return;
        var selection = context.Selection;
        if (!selection.IsAvailable) return;

        // Terminal outcomes of previously accepted mutations (one poll per frame).
        try
        {
            var outcomes = selection.PollOutcomes();
            foreach (var outcome in outcomes)
                Emit(context, "[LOCAL-SEL] frame=" + F(frame) + " kind=outcome seq=" + outcome.Sequence +
                    " status=" + outcome.Status + " reason=" + outcome.Reason +
                    " epoch=" + outcome.Epoch + " revision=" + outcome.Revision);
        }
        catch (Exception ex)
        {
            Emit(context, "[LOCAL-SEL] frame=" + F(frame) + " kind=error op=PollOutcomes detail=" + ex.GetType().Name);
        }

        // Coalesced main-thread change observation: initial snapshot, then only
        // when revision or epoch changed.
        try
        {
            if (selection.TryPollChange(out var snapshot))
            {
                Emit(context, "[LOCAL-SEL] frame=" + F(frame) + " kind=snapshot revision=" + snapshot.Revision +
                    " epoch=" + snapshot.Epoch + " phase=" + snapshot.Phase +
                    " active=" + (snapshot.Active ? "true" : "false") +
                    " count=" + F(snapshot.Count) + " ids=" + Ids(snapshot.ToArray()));
            }
        }
        catch (Exception ex)
        {
            Emit(context, "[LOCAL-SEL] frame=" + F(frame) + " kind=error op=TryPollChange detail=" + ex.GetType().Name);
        }

        RunScript(context, selection, frame);
    }

    private void Act(ExtensionContext context, long frame, string name, ulong[] ids, Func<LocalSelectionReceipt> call)
    {
        LocalSelectionReceipt receipt;
        try { receipt = call(); }
        catch (Exception ex)
        {
            Emit(context, "[LOCAL-SEL] frame=" + F(frame) + " kind=receipt op=" + name + " status=Exception reason=" + ex.GetType().Name + " seq=0 epoch=0 revision=0");
            return;
        }
        Emit(context, "[LOCAL-SEL] frame=" + F(frame) + " kind=receipt op=" + name + " ids=" + Ids(ids) +
            " status=" + receipt.Status + " reason=" + receipt.Reason +
            " seq=" + receipt.Sequence + " epoch=" + receipt.Epoch + " revision=" + receipt.Revision);
    }

    private void RunScript(ExtensionContext context, ExtensionLocalSelection selection, long frame)
    {
        // Frames are simulation FrameEnd ordinals. A request queued here is
        // applied by the app pump at the next render boundary; its pending
        // snapshot and terminal outcome are observed on following frames.
        // Steps are spaced so every transition is logged deterministically.
        var steps = new (long Frame, Action Run)[]
        {
            (20, () =>
            {
                if (_targets.Length >= 3)
                {
                    var ids = new[] { _targets[0], _targets[1], _targets[2] };
                    Act(context, frame, "Replace", ids, () => selection.Replace(ids));
                }
                else
                {
                    Act(context, frame, "Clear", Array.Empty<ulong>(), () => selection.Clear());
                }
            }),
            (28, () =>
            {
                if (_targets.Length >= 4)
                {
                    var ids = new[] { _targets[3] };
                    Act(context, frame, "Add", ids, () => selection.Add(ids));
                }
            }),
            (36, () =>
            {
                if (_targets.Length >= 3)
                {
                    var ids = new[] { _targets[1] };
                    Act(context, frame, "Remove", ids, () => selection.Remove(ids));
                }
            }),
            (44, () =>
            {
                Act(context, frame, "Clear", Array.Empty<ulong>(), () => selection.Clear());
            }),
            (52, () =>
            {
                // Invalid subject (zero) is refused immediately with InvalidArgument.
                var ids = new ulong[] { 0 };
                Act(context, frame, "Replace", ids, () => selection.Replace(ids));
            }),
            (60, () =>
            {
                // A subject the local player cannot select is accepted, goes
                // through stock admission and yields an Applied/NoChange
                // outcome with an unchanged snapshot.
                if (_hasForeign)
                {
                    var ids = new[] { _foreign };
                    Act(context, frame, "Add", ids, () => selection.Add(ids));
                }
                else
                {
                    // Empty Add is a valid no-op request; stock reports NoChange.
                    var ids = Array.Empty<ulong>();
                    Act(context, frame, "Add", ids, () => selection.Add(ids));
                }
            }),
            (68, () =>
            {
                if (_targets.Length >= 3)
                {
                    var ids = new[] { _targets[2] };
                    Act(context, frame, "Add", ids, () => selection.Add(ids));
                }
                else
                {
                    Act(context, frame, "Clear", Array.Empty<ulong>(), () => selection.Clear());
                }
            }),
            (80, () =>
            {
                Act(context, frame, "Clear", Array.Empty<ulong>(), () => selection.Clear());
            }),
        };
        while (_step < steps.Length && frame >= steps[_step].Frame)
        {
            steps[_step].Run();
            _step++;
        }
    }
}

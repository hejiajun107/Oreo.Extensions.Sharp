using System;
using System.Globalization;
using Oreo.Extensions;

namespace UiOverlayDemo;

/// <summary>
/// Round 60 Phase B1 sample overlay: a pure FrameEnd component with no
/// simulation state, no world reads or writes and no [SaveField]s. Every frame
/// it pumps the guarded UI host facade (<see cref="ExtensionContext.Ui"/>):
/// queued host pointer/focus/click events are dispatched into the
/// <see cref="UiBridge"/> model, then the VUI1 diff is submitted to the host
/// mailbox. Nothing here draws or hit-tests; the Rust ExtUiHost owns those.
///
/// The overlay is one absolutely-positioned frame-pixel panel containing a
/// static title Text ("Oreo UI Overlay") and an interactive, focusable Toggle
/// Button whose OnClick flips its own caption between "Toggle" and "Toggled"
/// (the same label transition as the Phase A headless fixture). On a host
/// without the Round 60 append-only UI callbacks, <c>Pump</c> returns false
/// without touching offset &gt;= 112 and this component merely logs one idle
/// transition.
///
/// Round 61 observability (opt-in, logging only): with the process environment
/// variable <c>VERA20K_UI_OVERLAY_TRACE=1</c> the component also logs its
/// registration, the host-reported screen/generation and its own node/button
/// counts + toggle label on bind/generation/active transitions, and each
/// accepted host Click that actually flips the toggle caption. Those extra
/// lines are observations of state already produced by <c>Pump</c>; nothing
/// is synthesized and no input is generated. Without the variable the log
/// output is byte-for-byte the Round 60 transition line only, so the R60
/// fake-host harness assertions stay valid. Timestamps are added by the
/// client logger, never by this component.
/// </summary>
[OreoExtension(Id = "demo.ui.overlay", Version = "1.0.0", Schema = 1)]
[OreoHookBinding(OreoAbi.HookFrameEnd)]
[OreoGlobal(OreoAbi.HookFrameEnd)]
public partial class UiOverlayComponent : OreoExtensionBase
{
    // Frame/source-pixel geometry (not window or logical pixels). Top-left
    // anchored so the sample stays visible at any viewport size in B1.
    public const int PanelX = 24;
    public const int PanelY = 72;
    public const int PanelWidth = 248;
    public const int PanelHeight = 108;
    public const int TitleX = 36;
    public const int TitleY = 82;
    public const int TitleWidth = 224;
    public const int TitleHeight = 18;
    public const int ButtonX = 36;
    public const int ButtonY = 110;
    public const int ButtonWidth = 120;
    public const int ButtonHeight = 30;

    public const string PanelName = "overlay.panel";
    public const string TitleName = "overlay.title";
    public const string ButtonName = "overlay.toggle";
    public const string TitleText = "Oreo UI Overlay";
    public const string ToggleLabel = "Toggle";
    public const string ToggledLabel = "Toggled";

    /// <summary>Env switch for the detailed Round 61 [UI-OVERLAY] trace lines; unset/other = R60 output.</summary>
    public const string TraceEnvName = "VERA20K_UI_OVERLAY_TRACE";

    private ExtensionContext? _context;
    private bool _loggedOnce;
    private bool _reportedReady;
    private OreoStatus _reportedStatus = OreoStatus.Ok;
    private uint _reportedGeneration;
    private bool _trace;
    private bool _stateLogged;
    private UiNode? _root;
    private long _currentFrame;
    private long _toggleClicks;

    private static string F(long value) => value.ToString(CultureInfo.InvariantCulture);

    private static void Emit(ExtensionContext context, string text)
    {
        try { context.Log(text); } catch { }
    }

    public override void OnRegister(ExtensionContext context)
    {
        _context = context;
        try
        {
            _trace = string.Equals(
                Environment.GetEnvironmentVariable(TraceEnvName), "1", StringComparison.Ordinal);
        }
        catch
        {
            _trace = false;
        }
        if (_trace)
        {
            Emit(context,
                "[UI-OVERLAY] register component=demo.ui.overlay version=1.0.0 schema=1 hook=frameend savefields=0 pure=1 trace=1");
        }
    }

    public override void OnFrame(long frame)
    {
        var context = _context;
        if (context == null) return;
        _currentFrame = frame;
        var ui = context.Ui;
        var ready = ui.Pump(BuildRoot);
        var status = ui.LastStatus;
        var generation = ui.Generation;

        // Round 60 transition line (exact text preserved for the R60 harness).
        var transition = !_loggedOnce || ready != _reportedReady || status != _reportedStatus;
        if (transition)
        {
            _loggedOnce = true;
            _reportedReady = ready;
            _reportedStatus = status;
            Emit(context,
                "[UI-OVERLAY] pump=" + (ready ? "ready" : "idle") +
                " status=" + F((int)status) +
                " generation=" + F(generation));
        }

        // Detailed state is change-only and opt-in: first frame, pump/active
        // status transitions and host generation changes (new bound tree).
        if (_trace)
        {
            var generationChanged = _stateLogged && generation != _reportedGeneration;
            if (transition || !_stateLogged || generationChanged)
            {
                _stateLogged = true;
                EmitState(context, ui, frame, ready, status, generation);
            }
        }
        _reportedGeneration = generation;
    }

    private void EmitState(
        ExtensionContext context, ExtensionUi ui, long frame, bool ready, OreoStatus status, uint generation)
    {
        try
        {
            uint width = 0, height = 0, screenGeneration = 0, flags = 0;
            var haveScreen = false;
            try
            {
                if (ui.TryGetScreenInfo(out var screen))
                {
                    haveScreen = true;
                    width = screen.Width;
                    height = screen.Height;
                    screenGeneration = screen.Generation;
                    flags = screen.Flags;
                }
            }
            catch
            {
                haveScreen = false;
            }

            var nodes = 0;
            var buttons = 0;
            var toggle = "absent";
            var root = _root;
            if (root != null) CountNodes(root, ref nodes, ref buttons, ref toggle);

            Emit(context,
                "[UI-OVERLAY] state pump=" + (ready ? "ready" : "idle") +
                " status=" + F((int)status) +
                " generation=" + F(generation) +
                " screenGen=" + F(screenGeneration) +
                " screen=" + F(width) + "x" + F(height) +
                " flags=" + F(flags) +
                " active=" + (haveScreen && (flags & 1u) != 0 ? "1" : "0") +
                " screenKnown=" + (haveScreen ? "1" : "0") +
                " nodes=" + F(nodes) +
                " buttons=" + F(buttons) +
                " toggle=" + toggle +
                " clicks=" + F(_toggleClicks) +
                " frame=" + F(frame));
        }
        catch
        {
            // Logging must never break the sample hook.
        }
    }

    private static void CountNodes(UiNode node, ref int nodes, ref int buttons, ref string toggle)
    {
        nodes++;
        if (node.Interactive) buttons++;
        if (string.Equals(node.Name, ButtonName, StringComparison.Ordinal)) toggle = node.Text ?? string.Empty;
        foreach (var child in node.Children) CountNodes(child, ref nodes, ref buttons, ref toggle);
    }

    /// <summary>
    /// Handles a host-delivered Click on the toggle (invoked only by
    /// <see cref="UiBridge.Dispatch"/> when <see cref="ExtensionUi.Pump"/>
    /// accepted a Click event for this node). Flips the caption and, when the
    /// opt-in trace is on, logs the observed transition. Never called by any
    /// timer or scripted action in this component.
    /// </summary>
    private void OnToggleClick(UiNode node)
    {
        var from = node.Text ?? string.Empty;
        var to = from == ToggleLabel ? ToggledLabel : ToggleLabel;
        node.Text = to;
        _toggleClicks++;
        if (!_trace) return;
        var context = _context;
        if (context == null) return;
        Emit(context,
            "[UI-OVERLAY] toggle node=" + ButtonName +
            " from=" + from +
            " to=" + to +
            " clicks=" + F(_toggleClicks) +
            " generation=" + F(context.Ui.Generation) +
            " frame=" + F(_currentFrame));
    }

    /// <summary>
    /// Builds a fresh UiNode tree for a new host generation. Called by
    /// <see cref="ExtensionUi.Pump"/> only when the session is (re)bound.
    /// </summary>
    private UiNode BuildRoot()
    {
        var root = new UiNode(PanelName, new UiRect(PanelX, PanelY, PanelWidth, PanelHeight));
        var title = new UiNode(TitleName, new UiRect(TitleX, TitleY, TitleWidth, TitleHeight), TitleText);
        var toggle = new UiNode(ButtonName, new UiRect(ButtonX, ButtonY, ButtonWidth, ButtonHeight), ToggleLabel)
        {
            Interactive = true,
            Focusable = true,
        };
        toggle.OnClick = OnToggleClick;
        root.Add(title);
        root.Add(toggle);
        _root = root;
        return root;
    }
}

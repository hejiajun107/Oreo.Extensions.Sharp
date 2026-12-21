using System;
using System.Globalization;
using Oreo.Extensions;

namespace UiOverlayStatesDemo;

/// <summary>
/// Round 70 test-only UI edge-case sample: a pure FrameEnd component with no
/// simulation state, no world reads or writes and no [SaveField]s. Distinct
/// from the existing <c>UiOverlayDemo</c>/<c>Pack.UiOverlay</c> sample, which
/// stays unchanged.
///
/// One absolutely-positioned frame-pixel panel carries three interactive,
/// focusable Button nodes plus labels:
///   states.normal   (serial 3) shown, enabled   -> OnClick flips Normal/NormalOn
///   states.disabled (serial 4) shown, disabled  -> OnClick is attached but
///                                                  UiBridge refuses it; would
///                                                  log states click if it fired
///   states.hidden   (serial 5) hidden, enabled  -> OnClick is attached but
///                                                  neither drawn nor hit
/// Disabled/hidden are declared Interactive+Focusable too, so the host's
/// hit-test/focus-stop filters are what must refuse them.
///
/// Every log line uses the distinct "[UI-OVERLAY] states" prefix and distinct
/// node names; nothing here collides with the original overlay's grammars.
/// The component never generates input: click lines come only from OnClick,
/// which UiBridge.Dispatch invokes only for an accepted host Click event.
/// </summary>
[OreoExtension(Id = "demo.ui.states", Version = "1.0.0", Schema = 1)]
[OreoHookBinding(OreoAbi.HookFrameEnd)]
[OreoGlobal(OreoAbi.HookFrameEnd)]
public partial class UiOverlayStatesComponent : OreoExtensionBase
{
    // Frame/source-pixel geometry (not window or logical pixels), top-left anchored.
    public const int PanelX = 24;
    public const int PanelY = 72;
    public const int PanelWidth = 360;
    public const int PanelHeight = 232;
    public const int TitleX = 36;
    public const int TitleY = 82;
    public const int TitleWidth = 320;
    public const int TitleHeight = 18;
    public const int NormalX = 36;
    public const int NormalY = 110;
    public const int ButtonWidth = 120;
    public const int ButtonHeight = 30;
    public const int DisabledX = 176;
    public const int DisabledY = 110;
    public const int HiddenX = 36;
    public const int HiddenY = 150;
    public const int HintX = 36;
    public const int HintY = 196;
    public const int HintWidth = 320;
    public const int HintHeight = 16;
    public const int FooterX = 36;
    public const int FooterY = 220;
    public const int FooterWidth = 332;
    public const int FooterHeight = 16;

    public const string PanelName = "states.panel";
    public const string TitleName = "states.title";
    public const string NormalName = "states.normal";
    public const string DisabledName = "states.disabled";
    public const string HiddenName = "states.hidden";
    public const string HintName = "states.hint";
    public const string FooterName = "states.footer";

    public const string TitleText = "Overlay States";
    public const string NormalLabel = "Normal";
    public const string NormalActiveLabel = "NormalOn";
    public const string DisabledLabel = "Disabled";
    public const string HiddenLabel = "Hidden";
    public const string HintText = "Buttons: normal disabled hidden";
    public const string FooterText = "Tab focus / Enter press / Esc release";

    private ExtensionContext? _context;
    private UiNode? _root;
    private long _currentFrame;
    private long _normalPresses;
    private long _disabledPresses;
    private long _hiddenPresses;
    private string _lastStateSignature = string.Empty;
    private bool _stateLogged;

    private static string F(long value) => value.ToString(CultureInfo.InvariantCulture);

    private static void Emit(ExtensionContext context, string text)
    {
        try { context.Log(text); } catch { }
    }

    public override void OnRegister(ExtensionContext context)
    {
        _context = context;
        Emit(context,
            "[UI-OVERLAY] states register component=demo.ui.states version=1.0.0 schema=1 hook=frameend savefields=0 pure=1 nodes=7 interactive=3 normalSerial=3 disabledSerial=4 hiddenSerial=5");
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

        var normal = "absent";
        var disabled = "absent";
        var hidden = "absent";
        var nodes = 0;
        var interactive = 0;
        var root = _root;
        if (root != null) CountNodes(root, ref nodes, ref interactive, ref normal, ref disabled, ref hidden);

        // Change-only deterministic state line: first frame, any pump/status or
        // generation change, and after every caption/counter change (a click
        // accepted by the bridge and dispatched to OnClick). Never per unchanged frame.
        var signature = (ready ? "1" : "0") + "|" + F((int)status) + "|" + F(generation) + "|" +
            normal + "|" + disabled + "|" + hidden + "|" + F(_normalPresses) + "|" +
            F(_disabledPresses) + "|" + F(_hiddenPresses) + "|" + F(nodes) + "|" + F(interactive);
        if (!_stateLogged || !string.Equals(signature, _lastStateSignature, StringComparison.Ordinal))
        {
            _stateLogged = true;
            _lastStateSignature = signature;
            EmitState(context, ui, frame, ready, status, generation, nodes, interactive, normal, disabled, hidden);
        }
    }

    private void EmitState(
        ExtensionContext context, ExtensionUi ui, long frame, bool ready, OreoStatus status, uint generation,
        int nodes, int interactive, string normal, string disabled, string hidden)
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

            Emit(context,
                "[UI-OVERLAY] states state pump=" + (ready ? "ready" : "idle") +
                " status=" + F((int)status) +
                " generation=" + F(generation) +
                " screenGen=" + F(screenGeneration) +
                " screen=" + F(width) + "x" + F(height) +
                " flags=" + F(flags) +
                " active=" + (haveScreen && (flags & 1u) != 0 ? "1" : "0") +
                " screenKnown=" + (haveScreen ? "1" : "0") +
                " nodes=" + F(nodes) +
                " interactive=" + F(interactive) +
                " normal=" + normal +
                " disabled=" + disabled +
                " hidden=" + hidden +
                " clicksNormal=" + F(_normalPresses) +
                " clicksDisabled=" + F(_disabledPresses) +
                " clicksHidden=" + F(_hiddenPresses) +
                " frame=" + F(frame));
        }
        catch
        {
            // Logging must never break the sample hook.
        }
    }

    private static void CountNodes(UiNode node, ref int nodes, ref int interactive, ref string normal, ref string disabled, ref string hidden)
    {
        nodes++;
        if (node.Interactive) interactive++;
        if (string.Equals(node.Name, NormalName, StringComparison.Ordinal)) normal = node.Text ?? string.Empty;
        else if (string.Equals(node.Name, DisabledName, StringComparison.Ordinal)) disabled = node.Text ?? string.Empty;
        else if (string.Equals(node.Name, HiddenName, StringComparison.Ordinal)) hidden = node.Text ?? string.Empty;
        foreach (var child in node.Children) CountNodes(child, ref nodes, ref interactive, ref normal, ref disabled, ref hidden);
    }

    private void EmitClick(ExtensionContext context, string node, string from, string to, long presses)
    {
        Emit(context,
            "[UI-OVERLAY] states click node=" + node +
            " from=" + from +
            " to=" + to +
            " presses=" + F(presses) +
            " generation=" + F(context.Ui.Generation) +
            " frame=" + F(_currentFrame));
    }

    /// <summary>Only ever invoked by UiBridge.Dispatch for an accepted host Click on the enabled normal button.</summary>
    private void OnNormalClick(UiNode node)
    {
        var context = _context;
        if (context == null) return;
        var from = node.Text ?? string.Empty;
        var to = from == NormalLabel ? NormalActiveLabel : NormalLabel;
        node.Text = to;
        _normalPresses++;
        EmitClick(context, NormalName, from, to, _normalPresses);
    }

    /// <summary>
    /// Attached on purpose to the disabled button: if a host/bridge regression
    /// ever delivered a Click here, it would increment clicksDisabled, change the
    /// caption and emit a states click line, which the evidence script rejects.
    /// </summary>
    private void OnDisabledClick(UiNode node)
    {
        var context = _context;
        if (context == null) return;
        var from = node.Text ?? string.Empty;
        node.Text = "DisabledFired";
        _disabledPresses++;
        EmitClick(context, DisabledName, from, "DisabledFired", _disabledPresses);
    }

    /// <summary>Attached on purpose to the hidden button; see OnDisabledClick.</summary>
    private void OnHiddenClick(UiNode node)
    {
        var context = _context;
        if (context == null) return;
        var from = node.Text ?? string.Empty;
        node.Text = "HiddenFired";
        _hiddenPresses++;
        EmitClick(context, HiddenName, from, "HiddenFired", _hiddenPresses);
    }

    /// <summary>Builds a fresh tree for a new host generation (called only by ExtensionUi.Pump on bind).</summary>
    private UiNode BuildRoot()
    {
        var root = new UiNode(PanelName, new UiRect(PanelX, PanelY, PanelWidth, PanelHeight));
        var title = new UiNode(TitleName, new UiRect(TitleX, TitleY, TitleWidth, TitleHeight), TitleText);
        var normal = new UiNode(NormalName, new UiRect(NormalX, NormalY, ButtonWidth, ButtonHeight), NormalLabel)
        {
            Interactive = true,
            Focusable = true,
            Enabled = true,
            Visible = true,
        };
        normal.OnClick = OnNormalClick;
        var disabled = new UiNode(DisabledName, new UiRect(DisabledX, DisabledY, ButtonWidth, ButtonHeight), DisabledLabel)
        {
            Interactive = true,
            Focusable = true,
            Enabled = false,
            Visible = true,
        };
        disabled.OnClick = OnDisabledClick;
        var hidden = new UiNode(HiddenName, new UiRect(HiddenX, HiddenY, ButtonWidth, ButtonHeight), HiddenLabel)
        {
            Interactive = true,
            Focusable = true,
            Enabled = true,
            Visible = false,
        };
        hidden.OnClick = OnHiddenClick;
        var hint = new UiNode(HintName, new UiRect(HintX, HintY, HintWidth, HintHeight), HintText);
        var footer = new UiNode(FooterName, new UiRect(FooterX, FooterY, FooterWidth, FooterHeight), FooterText);
        root.Add(title);
        root.Add(normal);
        root.Add(disabled);
        root.Add(hidden);
        root.Add(hint);
        root.Add(footer);
        _root = root;
        return root;
    }
}

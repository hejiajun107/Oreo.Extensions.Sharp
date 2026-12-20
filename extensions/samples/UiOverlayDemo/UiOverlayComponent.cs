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

    private ExtensionContext? _context;
    private bool _loggedOnce;
    private bool _reportedReady;
    private OreoStatus _reportedStatus = OreoStatus.Ok;

    public override void OnRegister(ExtensionContext context)
    {
        _context = context;
    }

    public override void OnFrame(long frame)
    {
        var context = _context;
        if (context == null) return;
        var ui = context.Ui;
        var ready = ui.Pump(BuildRoot);
        if (_loggedOnce && ready == _reportedReady && ui.LastStatus == _reportedStatus) return;
        _loggedOnce = true;
        _reportedReady = ready;
        _reportedStatus = ui.LastStatus;
        try
        {
            context.Log(
                "[UI-OVERLAY] pump=" + (ready ? "ready" : "idle") +
                " status=" + ((int)ui.LastStatus).ToString(CultureInfo.InvariantCulture) +
                " generation=" + ui.Generation.ToString(CultureInfo.InvariantCulture));
        }
        catch
        {
            // Logging must never break the sample hook.
        }
    }

    /// <summary>
    /// Builds a fresh UiNode tree for a new host generation. Called by
    /// <see cref="ExtensionUi.Pump"/> only when the session is (re)bound.
    /// </summary>
    private static UiNode BuildRoot()
    {
        var root = new UiNode(PanelName, new UiRect(PanelX, PanelY, PanelWidth, PanelHeight));
        var title = new UiNode(TitleName, new UiRect(TitleX, TitleY, TitleWidth, TitleHeight), TitleText);
        var toggle = new UiNode(ButtonName, new UiRect(ButtonX, ButtonY, ButtonWidth, ButtonHeight), ToggleLabel)
        {
            Interactive = true,
            Focusable = true,
        };
        toggle.OnClick = node => node.Text = node.Text == ToggleLabel ? ToggledLabel : ToggleLabel;
        root.Add(title);
        root.Add(toggle);
        return root;
    }
}

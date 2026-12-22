using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Oreo.Extensions;

namespace UiGrantDemo;

/// <summary>
/// D21 Gate 2 test-only native pack component. It is intentionally separate
/// from canonical UiOverlayDemo and is not a general-purpose mod API sample.
///
/// Normal path: one click invokes only ExtensionContext.UiCommands.TryGrantCredits.
/// OnClick never writes credits, never calls House.AddMoney and never edits a
/// credits label. OnFrame pumps the UI and derives every displayed credits row
/// exclusively from existing Host Get property 82 via House.Credits. The
/// receipt is tentative; the pending indicator is cleared only after a later
/// authoritative readback moves a probed row by the outstanding amount (or a
/// bounded pending horizon expires without confirmation).
///
/// T4 negative path (OREO_D21_BYPASS=1, test-only): OnClick instead queues the
/// legacy local-only House.AddMoney(100) for every probed valid raw slot and
/// never calls UiCommands. This deliberately bypasses the UI command path so
/// the LAN checksum/state-hash negative control can prove divergence is
/// detected. It grants no extra authority and is not anti-cheat.
/// </summary>
[OreoExtension(Id = "demo.ui.grant", Version = "1.0.0", Schema = 1)]
[OreoHookBinding(OreoAbi.HookFrameEnd)]
[OreoGlobal(OreoAbi.HookFrameEnd)]
public partial class UiGrantDemoComponent : OreoExtensionBase
{
    // Frame/source-pixel geometry, top-left anchored. The button center at the
    // standard 1024x768 hidden fixture is (116, 128): (36 + 160/2, 110 + 36/2).
    public const int PanelX = 24;
    public const int PanelY = 72;
    public const int PanelWidth = 360;
    public const int PanelHeight = 444;
    public const int TitleX = 36;
    public const int TitleY = 82;
    public const int TitleWidth = 336;
    public const int TitleHeight = 18;
    public const int ButtonX = 36;
    public const int ButtonY = 110;
    public const int ButtonWidth = 160;
    public const int ButtonHeight = 36;
    public const int ButtonCenterX = ButtonX + ButtonWidth / 2;
    public const int ButtonCenterY = ButtonY + ButtonHeight / 2;
    public const int StatusX = 36;
    public const int StatusY = 156;
    public const int StatusWidth = 336;
    public const int StatusHeight = 18;
    public const int RowX = 36;
    public const int RowY = 182;
    public const int RowWidth = 336;
    public const int RowHeight = 18;
    public const int RowPitch = 20;

    public const string PanelName = "grant.panel";
    public const string TitleName = "grant.title";
    public const string StatusName = "grant.status";
    public const string ButtonName = "grant.button";
    public const string TitleText = "Oreo D21 Grant Demo";

    /// <summary>Fixed positive-path amount. T2/T4 harnesses default to 100.</summary>
    public const int GrantAmount = 100;

    /// <summary>T4 only: explicit test bypass. Unset/any value other than "1" is the normal path.</summary>
    public const string BypassEnvName = "OREO_D21_BYPASS";

    /// <summary>Optional T3 aid: keep the button enabled while pending. Default disables it after an accepted click.</summary>
    public const string RapidEnvName = "OREO_UI_GRANT_RAPID";

    /// <summary>Optional diagnostic bound for raw registration-index probing; clamped to 0..63.</summary>
    public const string ProbeMaxEnvName = "OREO_UI_GRANT_PROBE_MAX";

    private const int DefaultProbeMax = 15;
    private const int MaxProbeMax = 63;

    /// <summary>Authoritative horizon: accepted=not executed, so pending must not stick forever.</summary>
    private const int PendingTimeoutFrames = 120;

    private ExtensionContext? _context;
    private UiNode? _titleNode;
    private UiNode? _statusNode;
    private UiNode? _buttonNode;
    private readonly Dictionary<int, UiNode> _rowNodes = new();
    private readonly List<int> _validIndices = new();
    private readonly Dictionary<int, int> _lastCredits = new();
    private Dictionary<int, int>? _pendingBaseline;

    private bool _probed;
    private int _probeMax = DefaultProbeMax;
    private bool _bypass;
    private bool _allowRapid;
    private bool _pending;
    private int _pendingAmount;
    private long _pendingSinceFrame;
    private long _clicks;
    private bool _hasReceipt;
    private int _receiptStatus = -1;
    private uint _receiptSequence;
    private long _currentFrame;
    private string _lastLoggedSignature = "";

    private static string F(long value) => value.ToString(CultureInfo.InvariantCulture);

    private static string B(bool value) => value ? "1" : "0";

    private static void Emit(ExtensionContext context, string text)
    {
        try { context.Log(text); } catch { }
    }

    private static bool EnvIsOne(string name)
    {
        try
        {
            return string.Equals(Environment.GetEnvironmentVariable(name), "1", StringComparison.Ordinal);
        }
        catch
        {
            return false;
        }
    }

    public override void OnRegister(ExtensionContext context)
    {
        _context = context;
        _bypass = EnvIsOne(BypassEnvName);
        _allowRapid = EnvIsOne(RapidEnvName);
        try
        {
            var raw = Environment.GetEnvironmentVariable(ProbeMaxEnvName);
            if (int.TryParse(raw, NumberStyles.None, CultureInfo.InvariantCulture, out var parsed))
                _probeMax = Math.Clamp(parsed, 0, MaxProbeMax);
        }
        catch
        {
            _probeMax = DefaultProbeMax;
        }
        Emit(context,
            "[UI-GRANT] register component=demo.ui.grant version=1.0.0 schema=1 amount=" + F(GrantAmount) +
            " bypass=" + B(_bypass) + " rapid=" + B(_allowRapid) + " probeMax=" + F(_probeMax));
    }

    /// <summary>
    /// Bounded raw-index discovery. House.Credits throws when Host Get reports a
    /// missing registration slot; probe each index independently and never infer
    /// that index 1 (or any fixed index) is the local human House.
    /// </summary>
    private void ProbeHouses(ExtensionContext context)
    {
        _probed = true;
        _validIndices.Clear();
        _lastCredits.Clear();
        for (var index = 0; index <= _probeMax; index++)
        {
            try
            {
                var credits = context.Houses[index].Credits;
                _validIndices.Add(index);
                _lastCredits[index] = credits;
                Emit(context, "[UI-GRANT] probe house=" + F(index) + " ok=1 credits=" + F(credits));
            }
            catch (Exception)
            {
                Emit(context, "[UI-GRANT] probe house=" + F(index) + " ok=0");
            }
        }
        var valid = new StringBuilder();
        for (var i = 0; i < _validIndices.Count; i++)
        {
            if (i > 0) valid.Append(',');
            valid.Append(F(_validIndices[i]));
        }
        if (valid.Length == 0) valid.Append("none");
        Emit(context, "[UI-GRANT] probe valid=" + valid + " max=" + F(_probeMax));
    }

    /// <summary>Every displayed/logged credits value comes from this authoritative read.</summary>
    private void ReadAuthoritativeCredits(ExtensionContext context)
    {
        for (var i = 0; i < _validIndices.Count; i++)
        {
            var index = _validIndices[i];
            try
            {
                _lastCredits[index] = context.Houses[index].Credits;
            }
            catch (Exception)
            {
                // Registration is fixed for the match; do not invent a value.
                // A transient refused read simply leaves the row out of this
                // frame's state line rather than optimistically editing it.
            }
        }
    }

    public override void OnFrame(long frame)
    {
        var context = _context;
        if (context == null) return;
        _currentFrame = frame;
        if (!_probed) ProbeHouses(context);
        // Read before Pump so an OnClick delivered inside Pump snapshots this
        // frame's pre-command authoritative balances as its pending baseline.
        ReadAuthoritativeCredits(context);

        var ui = context.Ui;
        var ready = false;
        try
        {
            ready = ui.Pump(BuildRoot);
        }
        catch (Exception)
        {
            ready = false;
        }
        var pumpStatus = ui.LastStatus;
        var generation = ui.Generation;
        long pumpFrame = 0;
        try { pumpFrame = context.Frame; } catch { }

        CheckPendingConfirmation(frame);
        RefreshNodes();
        EmitStateIfChanged(context, frame, ready, pumpFrame, pumpStatus, generation);
    }

    /// <summary>
    /// Clear pending only when authoritative readback of at least one probed row
    /// has moved up by the outstanding accepted amount (or the horizon expires).
    /// Never called from OnClick; never changes stored credits or display text.
    /// </summary>
    private void CheckPendingConfirmation(long frame)
    {
        if (!_pending) return;
        var baseline = _pendingBaseline;
        if (baseline == null || baseline.Count == 0 || _pendingAmount <= 0)
        {
            _pending = false;
            _pendingAmount = 0;
            _pendingBaseline = null;
            return;
        }
        var confirmed = false;
        for (var i = 0; i < _validIndices.Count; i++)
        {
            var index = _validIndices[i];
            if (!baseline.TryGetValue(index, out var before)) continue;
            if (!_lastCredits.TryGetValue(index, out var now)) continue;
            if ((long)now - before >= _pendingAmount)
            {
                confirmed = true;
                break;
            }
        }
        var expired = frame >= _pendingSinceFrame && frame - _pendingSinceFrame >= PendingTimeoutFrames;
        if (confirmed || expired)
        {
            _pending = false;
            _pendingAmount = 0;
            _pendingBaseline = null;
        }
    }

    /// <summary>
    /// Normal path calls only the new typed facade. No local AddMoney/setter is
    /// reachable from this branch. T4 bypass is a separate explicit branch that
    /// only queues legacy House.AddMoney and never invokes UiCommands/submit.
    /// </summary>
    private void OnButtonClick(UiNode node)
    {
        var context = _context;
        if (context == null) return;
        _clicks++;
        if (_bypass)
        {
            _hasReceipt = false;
            _receiptStatus = -1;
            _receiptSequence = 0;
            _pending = false;
            _pendingAmount = 0;
            _pendingBaseline = null;
            var queued = 0;
            var failed = 0;
            for (var i = 0; i < _validIndices.Count; i++)
            {
                var index = _validIndices[i];
                try
                {
                    // T4 negative control only: local authoritative write, not a
                    // gameplay command and not transported to the other peer.
                    context.Houses[index].AddMoney(GrantAmount);
                    queued++;
                }
                catch (Exception)
                {
                    failed++;
                }
            }
            Emit(context,
                "[UI-GRANT] click amount=" + F(GrantAmount) + " status=-1 seq=0 bypass=1 writes=" +
                F(queued) + " failed=" + F(failed) + " frame=" + F(_currentFrame));
            return;
        }

        OreoUiCommandReceipt receipt = default;
        var accepted = false;
        try
        {
            accepted = context.UiCommands.TryGrantCredits(GrantAmount, out receipt);
        }
        catch (Exception)
        {
            receipt = default;
            receipt.Status = OreoStatus.Internal;
            accepted = false;
        }
        _hasReceipt = true;
        _receiptStatus = (int)receipt.Status;
        _receiptSequence = receipt.Sequence;
        if (accepted && receipt.Status == OreoStatus.Ok)
        {
            if (_pendingAmount == 0)
            {
                _pendingBaseline = new Dictionary<int, int>(_lastCredits);
                _pendingSinceFrame = _currentFrame;
            }
            _pendingAmount += GrantAmount;
            _pending = true;
        }
        else if (_pendingAmount == 0)
        {
            _pending = false;
            _pendingBaseline = null;
        }
        // Intentionally no credits text mutation here: pending is only a hint
        // that a tentative receipt was accepted; Host Get readback is truth.
        Emit(context,
            "[UI-GRANT] click amount=" + F(GrantAmount) + " status=" + F(_receiptStatus) +
            " seq=" + F(_receiptSequence) + " bypass=0 frame=" + F(_currentFrame));
    }

    private static string RowNodeName(int index) => "grant.row." + F(index);

    private void RefreshNodes()
    {
        if (_titleNode != null) _titleNode.Text = TitleText;
        if (_statusNode != null)
        {
            if (_pending)
                _statusNode.Text = "Pending +" + F(_pendingAmount) + " credits; awaiting readback";
            else if (_bypass)
                _statusNode.Text = "Bypass enabled (T4 negative control; no submit)";
            else if (_hasReceipt)
                _statusNode.Text = "Last receipt status=" + F(_receiptStatus) + " seq=" + F(_receiptSequence);
            else
                _statusNode.Text = "Ready; button calls UiCommands.TryGrantCredits";
        }
        if (_buttonNode != null)
        {
            _buttonNode.Text = _pending ? "Grant pending..." : (_bypass ? "Bypass +" + F(GrantAmount) + " (T4)" : "Grant +" + F(GrantAmount));
            // T4 bypass always stays clickable. Default normal mode disables
            // the button after a tentative accept; OREO_UI_GRANT_RAPID=1 keeps
            // it enabled for T3 multi-click coverage.
            _buttonNode.Enabled = _bypass || _allowRapid || !_pending;
        }
        for (var i = 0; i < _validIndices.Count; i++)
        {
            var index = _validIndices[i];
            if (!_rowNodes.TryGetValue(index, out var node)) continue;
            if (_lastCredits.TryGetValue(index, out var credits))
                node.Text = "House[" + F(index) + "] credits=" + F(credits);
        }
    }

    private void EmitStateIfChanged(
        ExtensionContext context,
        long frame,
        bool ready,
        long pumpFrame,
        OreoStatus pumpStatus,
        uint generation)
    {
        var valid = new StringBuilder();
        var rows = new StringBuilder();
        var signature = new StringBuilder();
        for (var i = 0; i < _validIndices.Count; i++)
        {
            var index = _validIndices[i];
            if (i > 0) valid.Append(',');
            valid.Append(F(index));
            if (_lastCredits.TryGetValue(index, out var credits))
            {
                var pair = "credits" + F(index) + "=" + F(credits);
                rows.Append(' ').Append(pair);
                signature.Append(pair).Append(';');
            }
        }
        if (valid.Length == 0) valid.Append("none");
        var sig = "ready=" + B(ready) + "|pump=" + F((int)pumpStatus) + "|gen=" + F(generation) +
                  "|clicks=" + F(_clicks) + "|pending=" + B(_pending) + "|pendingAmount=" + F(_pendingAmount) +
                  "|receipt=" + F(_hasReceipt ? _receiptStatus : -1) + "|seq=" + F(_hasReceipt ? _receiptSequence : 0u) +
                  "|valid=" + valid + "|rows=" + signature;
        if (string.Equals(sig, _lastLoggedSignature, StringComparison.Ordinal)) return;
        _lastLoggedSignature = sig;

        // Frozen state grammar (all ASCII, invariant integers, fixed key order):
        // [UI-GRANT] frame=<f> ready=<0|1> pumpFrame=<p> clicks=<c> pending=<0|1>
        //             receipt=<int|-1=none> seq=<u32> valid=<i,j|none> credits<i>=<i32> ...
        // Raw registration indices are the credits<idx> keys on every line; never
        // renumber rows to player ordinals.
        Emit(context,
            "[UI-GRANT] frame=" + F(frame) +
            " ready=" + B(ready) +
            " pumpFrame=" + F(pumpFrame) +
            " clicks=" + F(_clicks) +
            " pending=" + B(_pending) +
            " receipt=" + F(_hasReceipt ? _receiptStatus : -1) +
            " seq=" + F(_hasReceipt ? _receiptSequence : 0u) +
            " valid=" + valid +
            rows);
    }

    /// <summary>
    /// Builds the retained tree only when Pump binds a new host generation.
    /// Labels are refreshed every OnFrame from Host Get readback and Sync sends
    /// the diff on the next Pump; OnClick never calls BuildRoot or edits rows.
    /// </summary>
    private UiNode BuildRoot()
    {
        var root = new UiNode(PanelName, new UiRect(PanelX, PanelY, PanelWidth, PanelHeight));
        _titleNode = new UiNode(TitleName, new UiRect(TitleX, TitleY, TitleWidth, TitleHeight), TitleText);
        _statusNode = new UiNode(StatusName, new UiRect(StatusX, StatusY, StatusWidth, StatusHeight), "");
        _buttonNode = new UiNode(ButtonName, new UiRect(ButtonX, ButtonY, ButtonWidth, ButtonHeight), "Grant +100")
        {
            Interactive = true,
            Focusable = true,
        };
        _buttonNode.OnClick = OnButtonClick;
        _rowNodes.Clear();
        root.Add(_titleNode);
        root.Add(_buttonNode);
        root.Add(_statusNode);
        for (var row = 0; row < _validIndices.Count; row++)
        {
            var index = _validIndices[row];
            var text = _lastCredits.TryGetValue(index, out var credits)
                ? "House[" + F(index) + "] credits=" + F(credits)
                : "House[" + F(index) + "] credits=unavailable";
            var node = new UiNode(
                RowNodeName(index),
                new UiRect(RowX, RowY + row * RowPitch, RowWidth, RowHeight),
                text);
            _rowNodes[index] = node;
            root.Add(node);
        }
        RefreshNodes();
        return root;
    }
}

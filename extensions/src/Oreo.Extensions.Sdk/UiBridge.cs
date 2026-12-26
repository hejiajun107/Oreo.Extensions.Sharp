using System;
using System.Collections.Generic;

namespace Oreo.Extensions;

/// <summary>Default mapping from a prototype <see cref="UiNode"/> to a bridge node kind.</summary>
public static class UiBridgeDefaults
{
    /// <summary>
    /// Interactive/focusable/click-handled nodes become <see cref="UiNodeKind.Button"/>,
    /// a non-interactive node with a non-<see cref="UiImage.None"/> <see cref="UiNode.Image"/>
    /// becomes <see cref="UiNodeKind.Image"/>, nodes with children become
    /// <see cref="UiNodeKind.Panel"/>, leaf nodes with text become
    /// <see cref="UiNodeKind.Text"/>, and any other leaf is a Panel.
    /// Custom classifiers can be passed to <see cref="UiBridge"/> when a different
    /// Gui-level kind is wanted.
    /// </summary>
    public static UiNodeKind Classify(UiNode node)
    {
        ArgumentNullException.ThrowIfNull(node);
        if (node.Interactive || node.Focusable || node.OnClick != null)
            return UiNodeKind.Button;
        if (!node.Image.IsNone)
            return UiNodeKind.Image;
        if (node.Children.Count > 0)
            return UiNodeKind.Panel;
        return string.IsNullOrEmpty(node.Text) ? UiNodeKind.Panel : UiNodeKind.Text;
    }
}

/// <summary>
/// Extension-side headless UI bridge for Phase A. It maps the frozen
/// <see cref="UiNode"/> tree onto VUI1 submit frames (state <see cref="UiBridge"/>-owned;
/// the host owns hit testing, focus, theming and painting) and dispatches host
/// <see cref="UiClientEvent"/>s back to node callbacks.
/// <para>
/// Mapping: <see cref="UiNode.Name"/> -&gt; <see cref="UiProp.Name"/>,
/// <see cref="UiNode.Text"/> -&gt; <see cref="UiProp.Label"/>,
/// <see cref="UiNode.Rect"/> -&gt; X/Y/Width/Height (rounded to whole pixels),
/// Visible/Enabled flags, <c>Interactive</c> -&gt; <see cref="UiProp.Clickable"/>
/// and <see cref="UiProp.Hoverable"/>, <c>Focusable</c> -&gt; <see cref="UiProp.Focusable"/>.
/// <see cref="UiNode.State"/>, <see cref="UiNode.StateTemplate"/>,
/// <see cref="UiNode.Layer"/>, <see cref="UiNode.EffectiveState"/> and the
/// prototype template colors are preview-only and are not transmitted: the host
/// derives hover/pressed/disabled looks from its own Oreo theme.
/// </para>
/// <para>
/// Each node gets a stable serial in first-submission pre-order. The kind is
/// fixed at first submission. <see cref="Sync"/> emits only creates for new
/// nodes, changed properties, and SetText for changed names/labels. Nodes are
/// active only while reachable from <see cref="Root"/> through non-detached
/// children: <see cref="Detach"/> (or an external removal from the prototype
/// tree) severs a subtree without mutating the frozen UiNode, so events for it
/// are rejected immediately; the next successful Sync emits
/// <see cref="UiRemoveNode"/> for its topmost synced serial before new Creates,
/// then drops its serials/records and frees its names. Detached instances stay
/// severed and must not be reattached. Reparenting an existing node is rejected.
/// Sync is transactional: if validation throws, tentative serial mappings,
/// <see cref="Frame"/> and the serial counter are restored, no record is
/// committed and no frame is returned.
/// </para>
/// </summary>
public sealed class UiBridge
{
    // Order is also the order of UiCreateNode.Init entries.
    private static readonly UiProp[] NumericOrder =
    {
        UiProp.X, UiProp.Y, UiProp.Width, UiProp.Height,
        UiProp.Visible, UiProp.Enabled, UiProp.Clickable, UiProp.Hoverable, UiProp.Focusable,
    };

    private readonly UiNode _root;
    private readonly Func<UiNode, UiNodeKind> _classify;
    private readonly Dictionary<UiNode, int> _serialOf = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<int, UiNode> _nodeOf = new();
    private readonly Dictionary<int, SentState> _records = new();
    private readonly HashSet<UiNode> _detached = new(ReferenceEqualityComparer.Instance);
    /// <summary>Host-reported image statuses by <see cref="UiImage.NameHash"/> for this bridge's generation.</summary>
    private readonly Dictionary<ulong, UiImageStatus> _imageStatus = new();
    /// <summary>Host-reported decoded facts (width, height, total frames) by <see cref="UiImage.NameHash"/> for this bridge's generation.</summary>
    private readonly Dictionary<ulong, (int Width, int Height, int Frames)> _imageInfo = new();
    private int _nextSerial = 1;
    private long _frame;

    private const long WhiteTint = 0xFFFF_FFFFL;
    private static readonly UiProp[] SourceProps = { UiProp.SourceX, UiProp.SourceY, UiProp.SourceWidth, UiProp.SourceHeight };

    public UiBridge(UiNode root, Func<UiNode, UiNodeKind>? classify = null)
    {
        _root = root ?? throw new ArgumentNullException(nameof(root));
        _classify = classify ?? UiBridgeDefaults.Classify;
    }

    public UiNode Root => _root;

    /// <summary>Number of the last frame returned by <see cref="Sync"/> (0 before the first).</summary>
    public long Frame => _frame;

    /// <summary>
    /// Number of nodes currently holding a bridge serial. Detached or externally
    /// removed nodes stay counted until the next successful <see cref="Sync"/>
    /// emits their Remove and prunes them; they never resolve through
    /// <see cref="TryGetSerial"/> / <see cref="TryGetNode"/> or events.
    /// </summary>
    public int NodeCount => _serialOf.Count;

    /// <summary>Last active node the host reported as hovered (from Hover events); cleared when it becomes unreachable.</summary>
    public UiNode? Hover { get; private set; }

    /// <summary>Last active node the host reported as focused (from FocusChanged events); cleared when it becomes unreachable.</summary>
    public UiNode? Focused { get; private set; }

    /// <summary>Last active node activated by a host Click event; cleared if that node becomes unreachable.</summary>
    public UiNode? LastClicked { get; private set; }

    /// <summary>Number of host Click events that activated an enabled interactive node.</summary>
    public long Clicks { get; private set; }

    /// <summary>
    /// Builds the next submit frame. The first call creates the whole tree; later
    /// calls emit only incremental Set/SetText ops for changed nodes and
    /// Create/SetText ops for newly added descendants. An unchanged synchronous
    /// call yields a frame with zero ops. A successful call first emits
    /// <see cref="UiRemoveNode"/> for topmost ghost serials (nodes detached or
    /// no longer reachable from Root) in ascending serial order, then diffs the
    /// current tree. On validation failure nothing is consumed: the next
    /// successful call continues at the same frame number and serial; a retry
    /// after fixing the tree emits any pending ghosts then.
    /// </summary>
    public UiSubmitFrame Sync()
    {
        var frame = _frame + 1;
        var nextSerial = _nextSerial;
        var ops = new List<UiSubmitOp>();
        var seen = new HashSet<UiNode>(ReferenceEqualityComparer.Instance);
        var active = new HashSet<UiNode>(ReferenceEqualityComparer.Instance);
        var names = new HashSet<string>(StringComparer.Ordinal);
        var staged = new Dictionary<int, SentState>();
        var assigned = new List<UiNode>();

        // Ghosts are serials committed by earlier frames that the current tree
        // no longer reaches (Detach or external removal). Remove only the
        // topmost serial of each ghost subtree: the host removes descendants.
        var reachableSerials = new HashSet<int>();
        CollectReachableSerials(_root, reachableSerials);
        var ghostSerials = new List<int>();
        foreach (var serial in _records.Keys)
        {
            if (!reachableSerials.Contains(serial))
                ghostSerials.Add(serial);
        }
        ghostSerials.Sort();
        var ghostSet = new HashSet<int>(ghostSerials);
        foreach (var serial in ghostSerials)
        {
            var parent = _records[serial].ParentSerial;
            if (parent == 0 || !ghostSet.Contains(parent))
                ops.Add(new UiRemoveNode(serial));
        }

        try
        {
            Walk(_root, 0, ops, seen, active, names, staged, assigned, ref nextSerial);
        }
        catch
        {
            // Roll back serials handed out during this failed sync. _frame and
            // _nextSerial were only advanced into locals and committed records
            // were never touched, so a retry continues contiguously.
            foreach (var node in assigned)
            {
                if (_serialOf.Remove(node, out var serial))
                    _nodeOf.Remove(serial);
            }
            throw;
        }

        _frame = frame;
        _nextSerial = nextSerial;
        foreach (var serial in ghostSerials)
        {
            if (_nodeOf.Remove(serial, out var ghost))
                _serialOf.Remove(ghost);
            _records.Remove(serial);
        }
        foreach (var pair in staged)
            _records[pair.Key] = pair.Value;
        ClearStaleInteraction();
        return new UiSubmitFrame(frame, ops);
    }

    /// <summary>
    /// Severs <paramref name="node"/> and its current descendants from the
    /// bridge without mutating the frozen prototype <see cref="UiNode"/> tree
    /// (which has no detach API). Returns true when the node was attached and
    /// newly detached; false when it is already detached, not attached to
    /// <see cref="Root"/>, or covered by a detached ancestor. Throws for null
    /// or for <see cref="Root"/> itself.
    /// <para>
    /// Detaching takes effect immediately for events and lookups: stale
    /// Hover/Click/FocusChanged events for the subtree are rejected and
    /// <see cref="TryGetSerial"/>/<see cref="TryGetNode"/> no longer resolve
    /// it (Hover/Focused/LastClicked are cleared). The host only learns about
    /// it at the next successful <see cref="Sync"/>, which emits
    /// <see cref="UiRemoveNode"/> for the topmost synced serial before new
    /// Creates and then prunes the subtree's serials/records, freeing its
    /// names for reuse by new nodes. Detached instances stay severed even
    /// though the prototype tree still lists them; create new nodes instead
    /// of reattaching them.
    /// </para>
    /// </summary>
    public bool Detach(UiNode node)
    {
        ArgumentNullException.ThrowIfNull(node);
        if (ReferenceEquals(node, _root))
            throw new InvalidOperationException("the bridge root cannot be detached");
        if (_detached.Contains(node) || !IsReachableFromRoot(node))
            return false;
        _detached.Add(node);
        ClearStaleInteraction();
        return true;
    }

    /// <summary>
    /// Applies one host event to the extension-side interaction state and
    /// invokes <see cref="UiNode.OnClick"/> for an accepted Click. Returns true
    /// only when a Click activated an active (reachable, non-detached) node
    /// with <c>Enabled &amp;&amp; Interactive</c>. Stale events for detached or
    /// otherwise removed nodes are rejected (Hover leave only clears a matching
    /// reference). Hover enter/leave updates <see cref="Hover"/>, FocusChanged
    /// updates <see cref="Focused"/>, and other event kinds are ignored in
    /// Phase A. Node state is not mutated here: the host owns the visual
    /// hover/pressed/disabled look.
    /// </summary>
    public bool Dispatch(UiClientEvent ev)
    {
        switch (ev.Kind)
        {
            case UiEventKind.Hover:
            {
                if (!UiNodeRefs.TryGetSerial(ev.Reference, out var serial) || !_nodeOf.TryGetValue(serial, out var node))
                    return false;
                if (ev.Value == 1)
                {
                    if (IsActiveNode(node))
                        Hover = node;
                }
                else if (ev.Value == 0 && ReferenceEquals(Hover, node))
                {
                    Hover = null;
                }
                return false;
            }
            case UiEventKind.Click:
            {
                var node = Resolve(ev.Reference);
                if (node == null || !node.Enabled || !node.Interactive)
                    return false;
                Clicks++;
                LastClicked = node;
                node.OnClick?.Invoke(node);
                return true;
            }
            case UiEventKind.FocusChanged:
                if (ev.Reference == 0)
                    Focused = null;
                else if (Resolve(ev.Reference) is { } focused)
                    Focused = focused;
                return false;
            case UiEventKind.ImageStatus:
            {
                // The host reports each local picture's resolution once per
                // generation by its stable name hash; a status for a picture
                // no node currently names is still kept harmlessly.
                var status = ev.Value switch
                {
                    0 => UiImageStatus.Invalid,
                    1 => UiImageStatus.Pending,
                    2 => UiImageStatus.Missing,
                    3 => UiImageStatus.Failed,
                    4 => UiImageStatus.Limit,
                    5 => UiImageStatus.Ready,
                    6 => UiImageStatus.Unsupported,
                    _ => UiImageStatus.Failed,
                };
                _imageStatus[(ulong)ev.Reference] = status;
                if (status != UiImageStatus.Ready)
                    _imageInfo.Remove((ulong)ev.Reference);
                return false;
            }
            case UiEventKind.ImageInfo:
            {
                // id packs width (high 16 bits) and height (low 16 bits);
                // value is the number of frames in the asset.
                var width = (ev.Id >> 16) & 0xFFFF;
                var height = ev.Id & 0xFFFF;
                if (width < 0 || height < 0 || ev.Value < 0)
                    return false;
                _imageInfo[(ulong)ev.Reference] = (width, height, ev.Value);
                return false;
            }
            default:
                return false;
        }
    }

    /// <summary>
    /// Resolution status of <paramref name="image"/> for this bridge's host
    /// generation. A malformed or <see cref="UiImage.None"/> handle is
    /// <see cref="UiImageStatus.Invalid"/>; a valid handle the host has not
    /// reported yet is <see cref="UiImageStatus.Pending"/>; otherwise the
    /// last <see cref="UiEventKind.ImageStatus"/> the host delivered
    /// (<see cref="UiImageStatus.Ready"/> means an <see cref="UiNodeKind.Image"/>
    /// node naming it draws on the host).
    /// </summary>
    public UiImageStatus GetImageStatus(UiImage image)
    {
        if (image.IsNone || !image.IsValid)
            return UiImageStatus.Invalid;
        if (image.Kind == UiImageKind.Unsupported)
            return UiImageStatus.Unsupported;
        return _imageStatus.TryGetValue(image.NameHash, out var status) ? status : UiImageStatus.Pending;
    }

    /// <summary>Non-throwing status lookup: false only for <see cref="UiImage.None"/> (status Invalid).</summary>
    public bool TryGetImageStatus(UiImage image, out UiImageStatus status)
    {
        if (image.IsNone)
        {
            status = UiImageStatus.Invalid;
            return false;
        }
        status = GetImageStatus(image);
        return true;
    }

    /// <summary>
    /// Host-reported facts about <paramref name="image"/> for this bridge's
    /// generation: its status plus the decoded width, height and total frame
    /// count. Width/Height/Frames are zero until the host has reported the
    /// asset <see cref="UiImageStatus.Ready"/> through an
    /// <see cref="UiEventKind.ImageInfo"/> event. A handle that is malformed,
    /// unsupported or has not resolved yet still returns its status (Invalid /
    /// Unsupported / Pending / Missing / Failed) with zero dimensions.
    /// </summary>
    public UiImageInfo GetImageInfo(UiImage image)
    {
        var status = GetImageStatus(image);
        if (status == UiImageStatus.Ready && _imageInfo.TryGetValue(image.NameHash, out var info))
            return new UiImageInfo(status, info.Width, info.Height, info.Frames);
        return new UiImageInfo(status, 0, 0, 0);
    }

    /// <summary>Non-throwing facts lookup: false only for <see cref="UiImage.None"/> (status Invalid, zeros).</summary>
    public bool TryGetImageInfo(UiImage image, out UiImageInfo info)
    {
        if (image.IsNone)
        {
            info = new UiImageInfo(UiImageStatus.Invalid, 0, 0, 0);
            return false;
        }
        info = GetImageInfo(image);
        return true;
    }

    /// <summary>
    /// Serial of <paramref name="node"/> when it is active: previously created
    /// by a successful Sync and still reachable from Root through non-detached
    /// children. Returns false immediately after <see cref="Detach"/> or an
    /// external removal, even before the next Sync prunes the record.
    /// </summary>
    public bool TryGetSerial(UiNode node, out int serial)
    {
        ArgumentNullException.ThrowIfNull(node);
        if (_serialOf.TryGetValue(node, out serial) && IsActiveNode(node))
            return true;
        serial = 0;
        return false;
    }

    /// <summary>
    /// Active node currently owning <paramref name="serial"/>; returns false
    /// for unknown serials and for nodes detached or no longer reachable from
    /// Root (even before the next Sync prunes the record).
    /// </summary>
    public bool TryGetNode(int serial, out UiNode? node)
    {
        if (_nodeOf.TryGetValue(serial, out var found) && IsActiveNode(found))
        {
            node = found;
            return true;
        }
        node = null;
        return false;
    }

    private void Walk(
        UiNode node,
        int parentSerial,
        List<UiSubmitOp> ops,
        HashSet<UiNode> seen,
        HashSet<UiNode> active,
        HashSet<string> names,
        Dictionary<int, SentState> staged,
        List<UiNode> assigned,
        ref int nextSerial)
    {
        if (node == null)
            throw new InvalidOperationException("UiNode tree contains a null node");
        if (_detached.Contains(node))
            return;
        if (!active.Add(node))
            throw new InvalidOperationException($"UiNode tree contains a cycle at '{node.Name}'");
        if (!seen.Add(node))
            throw new InvalidOperationException($"UiNode '{node.Name}' appears more than once under the bridge root");

        var name = node.Name ?? string.Empty;
        if (name.Length == 0)
            throw new InvalidOperationException("UiNode.Name must be non-empty for the bridge");
        if (!names.Add(name))
            throw new InvalidOperationException($"duplicate UiNode.Name '{name}'; node names must be unique under the bridge root");
        var label = node.Text ?? string.Empty;
        var numeric = NumericSnapshot(node);
        var classifiedKind = _classify(node);
        if ((ushort)classifiedKind > (ushort)UiNodeKind.External)
            throw new InvalidOperationException($"classifier returned unknown node kind {(ushort)classifiedKind} for '{name}'");
        // The bridge kind is fixed at first submission: an existing Image
        // node stays Image even when its Image is cleared to None (it then
        // sends Art "" and draws nothing). A non-Image node that gains an
        // Image cannot become Image in place; that is rejected below.
        var kind = _serialOf.TryGetValue(node, out var knownSerial) ? _records[knownSerial].Kind : classifiedKind;
        if (kind != UiNodeKind.Image && classifiedKind == UiNodeKind.Image)
            throw new InvalidOperationException(
                $"UiNode '{name}' was created as {kind}; its bridge kind is fixed at first submission — add a new Image node instead of assigning Image to it");
        var image = ImageStateOf(node, kind);

        if (!_serialOf.TryGetValue(node, out var serial))
        {
            if (nextSerial == int.MaxValue)
                throw new InvalidOperationException("node serial space is exhausted");
            serial = nextSerial++;
            _serialOf.Add(node, serial);
            _nodeOf.Add(serial, node);
            assigned.Add(node);

            // The first nine properties are the frozen VUI1 geometry/flags
            // order; image-only properties follow, and only for Image nodes
            // whose value differs from the wire default, so every non-image
            // Create stays byte-for-byte the same as before C4.
            var init = new List<UiPropValue>(NumericOrder.Length + 5);
            for (var i = 0; i < NumericOrder.Length; i++)
                init.Add(new UiPropValue(NumericOrder[i], numeric[i]));
            if (kind == UiNodeKind.Image)
            {
                for (var i = 0; i < 4; i++)
                {
                    if (image.Source[i] != 0)
                        init.Add(new UiPropValue(SourceProps[i], image.Source[i]));
                }
                if (image.Tint != WhiteTint)
                    init.Add(new UiPropValue(UiProp.Tint, image.Tint));
            }
            ops.Add(new UiCreateNode(serial, parentSerial, kind, init));
            ops.Add(new UiSetText(serial, UiProp.Name, name));
            if (label.Length != 0)
                ops.Add(new UiSetText(serial, UiProp.Label, label));
            if (kind == UiNodeKind.Image && image.Name.Length != 0)
                ops.Add(new UiSetText(serial, UiProp.Art, image.Name));
            staged.Add(serial, new SentState
            {
                ParentSerial = parentSerial,
                Kind = kind,
                Numeric = numeric,
                Name = name,
                Label = label,
                ImageName = image.Name,
                Source = image.Source,
                Tint = image.Tint,
            });
        }
        else
        {
            var previous = _records[serial];
            if (previous.ParentSerial != parentSerial)
                throw new InvalidOperationException($"UiNode '{name}' changed parent; bridge v1 does not reparent existing nodes");
            var record = previous.Clone();
            for (var i = 0; i < NumericOrder.Length; i++)
            {
                if (record.Numeric[i] == numeric[i]) continue;
                ops.Add(new UiSetProp(serial, NumericOrder[i], numeric[i]));
                record.Numeric[i] = numeric[i];
            }
            if (!string.Equals(record.Name, name, StringComparison.Ordinal))
            {
                ops.Add(new UiSetText(serial, UiProp.Name, name));
                record.Name = name;
            }
            if (!string.Equals(record.Label, label, StringComparison.Ordinal))
            {
                ops.Add(new UiSetText(serial, UiProp.Label, label));
                record.Label = label;
            }
            if (kind == UiNodeKind.Image)
            {
                if (!string.Equals(record.ImageName, image.Name, StringComparison.Ordinal))
                {
                    ops.Add(new UiSetText(serial, UiProp.Art, image.Name));
                    record.ImageName = image.Name;
                }
                for (var i = 0; i < 4; i++)
                {
                    if (record.Source[i] == image.Source[i]) continue;
                    ops.Add(new UiSetProp(serial, SourceProps[i], image.Source[i]));
                    record.Source[i] = image.Source[i];
                }
                if (record.Tint != image.Tint)
                {
                    ops.Add(new UiSetProp(serial, UiProp.Tint, image.Tint));
                    record.Tint = image.Tint;
                }
            }
            staged[serial] = record;
        }

        foreach (var child in node.Children)
            Walk(child, serial, ops, seen, active, names, staged, assigned, ref nextSerial);
        active.Remove(node);
    }

    private readonly record struct ImageState(string Name, long[] Source, long Tint);

    /// <summary>
    /// The image properties a node submits: for a non-Image kind none (the
    /// defaults below are never sent); for an Image node its picture name,
    /// source rectangle (0,0,0,0 when null) and packed RGBA tint (white
    /// opaque when null). Negative source rectangles are rejected before any
    /// op is committed.
    /// </summary>
    private static ImageState ImageStateOf(UiNode node, UiNodeKind kind)
    {
        var source = new long[4];
        if (kind != UiNodeKind.Image)
            return new ImageState(string.Empty, source, WhiteTint);
        if (node.SourceRect is { } rect)
        {
            if (rect.X < 0 || rect.Y < 0 || rect.Width < 0 || rect.Height < 0)
                throw new InvalidOperationException(
                    $"UiNode '{node.Name}' SourceRect ({rect.X},{rect.Y},{rect.Width},{rect.Height}) must not be negative");
            source[0] = rect.X;
            source[1] = rect.Y;
            source[2] = rect.Width;
            source[3] = rect.Height;
        }
        var tint = WhiteTint;
        if (node.Tint is { } color)
            tint = ((long)color.R << 24) | ((long)color.G << 16) | ((long)color.B << 8) | color.A;
        return new ImageState(node.Image.IsNone ? string.Empty : node.Image.Name, source, tint);
    }

    private static long[] NumericSnapshot(UiNode node)
    {
        var rect = node.Rect;
        return new[]
        {
            RoundPixel(rect.X, node, "Rect.X"),
            RoundPixel(rect.Y, node, "Rect.Y"),
            RoundPixel(rect.Width, node, "Rect.Width"),
            RoundPixel(rect.Height, node, "Rect.Height"),
            node.Visible ? 1L : 0L,
            node.Enabled ? 1L : 0L,
            node.Interactive ? 1L : 0L,
            node.Interactive ? 1L : 0L,
            node.Focusable ? 1L : 0L,
        };
    }

    private static long RoundPixel(float value, UiNode node, string field)
    {
        if (!float.IsFinite(value))
            throw new InvalidOperationException($"UiNode '{node.Name}' has a non-finite {field} ({value})");
        var rounded = Math.Round((double)value, 0, MidpointRounding.AwayFromZero);
        if (rounded < int.MinValue || rounded > int.MaxValue)
            throw new InvalidOperationException($"UiNode '{node.Name}' {field} ({value}) is outside the Int32 pixel range");
        return (long)rounded;
    }

    private UiNode? Resolve(long reference)
    {
        if (!UiNodeRefs.TryGetSerial(reference, out var serial))
            return null;
        return TryGetNode(serial, out var node) ? node : null;
    }

    /// <summary>Whether <paramref name="target"/> is reachable from Root without entering a detached subtree.</summary>
    private bool IsReachableFromRoot(UiNode target)
    {
        var seen = new HashSet<UiNode>(ReferenceEqualityComparer.Instance);
        return Visit(_root);

        bool Visit(UiNode? node)
        {
            if (node == null || _detached.Contains(node) || !seen.Add(node))
                return false;
            if (ReferenceEquals(node, target))
                return true;
            foreach (var child in node.Children)
            {
                if (Visit(child))
                    return true;
            }
            return false;
        }
    }

    /// <summary>Collects serials of already-synced nodes reachable from <paramref name="node"/>; detached subtrees are skipped.</summary>
    private void CollectReachableSerials(UiNode node, HashSet<int> serials)
    {
        var seen = new HashSet<UiNode>(ReferenceEqualityComparer.Instance);
        Visit(node);

        void Visit(UiNode? current)
        {
            if (current == null || _detached.Contains(current) || !seen.Add(current))
                return;
            if (_serialOf.TryGetValue(current, out var serial))
                serials.Add(serial);
            foreach (var child in current.Children)
                Visit(child);
        }
    }

    private bool IsActiveNode(UiNode node) =>
        _serialOf.ContainsKey(node) && !_detached.Contains(node) && IsReachableFromRoot(node);

    private void ClearStaleInteraction()
    {
        if (Hover != null && !IsActiveNode(Hover))
            Hover = null;
        if (Focused != null && !IsActiveNode(Focused))
            Focused = null;
        if (LastClicked != null && !IsActiveNode(LastClicked))
            LastClicked = null;
    }

    private sealed class SentState
    {
        public int ParentSerial;
        public UiNodeKind Kind;
        public long[] Numeric = Array.Empty<long>();
        public string Name = string.Empty;
        public string Label = string.Empty;
        public string ImageName = string.Empty;
        public long[] Source = new long[4];
        public long Tint = WhiteTint;

        public SentState Clone() => new()
        {
            ParentSerial = ParentSerial,
            Kind = Kind,
            Numeric = (long[])Numeric.Clone(),
            Name = Name,
            Label = Label,
            ImageName = ImageName,
            Source = (long[])Source.Clone(),
            Tint = Tint,
        };
    }
}

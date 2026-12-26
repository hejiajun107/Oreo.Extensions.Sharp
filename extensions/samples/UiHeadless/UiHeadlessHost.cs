using System;
using System.Collections.Generic;
using Oreo.Extensions;

namespace Oreo.UiHeadless;

/// <summary>Discrete key presses accepted by the Phase A reference host.</summary>
internal enum UiKey
{
    Tab,
    BackTab,
    Enter,
}

/// <summary>Retained node state inside the reference host (host-owned, not SDK state).</summary>
internal sealed class UiHostNode
{
    public UiHostNode(int serial, int parentSerial, UiNodeKind kind)
    {
        Serial = serial;
        ParentSerial = parentSerial;
        Kind = kind;
    }

    public int Serial { get; }
    public int ParentSerial { get; }
    public UiNodeKind Kind { get; }
    public List<int> Children { get; } = new();

    public int X;
    public int Y;
    public int Width;
    public int Height;
    public bool Visible = true;
    public bool Enabled = true;
    public bool Clickable;
    public bool Hoverable;
    public bool Focusable;
    public string? Name;
    public string? Label;
    /// <summary>Generic local picture name of an Image node (`UiProp.Art`); the reference host only paints it, it does not resolve files.</summary>
    public string? Art;
    public int SourceX;
    public int SourceY;
    public int SourceWidth;
    public int SourceHeight;
    /// <summary>Packed RGBA multiplier of an Image node, or null for untinted opaque.</summary>
    public uint? Tint;

    public UiPixelRect Rect => new(X, Y, Width, Height);
}

/// <summary>
/// Phase A reference headless host: a pure-managed, GPU-free, desktop-free
/// peer for the VUI1 protocol. It applies submit ops to a retained node tree,
/// lays nodes out at absolute screen-pixel rects (visibility/enabled
/// inheritance and viewport culling), emits PaintCmd-shaped draw lists,
/// routes pointer/focus/keyboard input into ordered <see cref="UiClientEvent"/>s,
/// and owns hover/pressed/disabled theming. It is a reference model for the
/// future Oreo app-layer bridge, not Oreo itself.
/// </summary>
internal sealed class UiHeadlessHost
{
    private readonly Dictionary<int, UiHostNode> _nodes = new();
    private readonly List<int> _roots = new();
    private readonly Queue<UiClientEvent> _events = new();
    private readonly UiReferenceTheme _theme;
    private int _pointerX;
    private int _pointerY;
    private bool _leftDown;
    private int _hoverSerial;
    private int _pressedSerial;
    private int _focusSerial;

    public UiHeadlessHost(int width = 240, int height = 120, UiReferenceTheme? theme = null)
    {
        if (width <= 0) throw new ArgumentOutOfRangeException(nameof(width));
        if (height <= 0) throw new ArgumentOutOfRangeException(nameof(height));
        Width = width;
        Height = height;
        _theme = theme ?? UiReferenceTheme.Default;
    }

    public int Width { get; }
    public int Height { get; }
    public long LastSubmitFrame { get; private set; }
    public int NodeCount => _nodes.Count;
    public int PendingEventCount => _events.Count;
    public int HoverSerial => _hoverSerial;
    public int PressedSerial => _pressedSerial;
    public int FocusedSerial => _focusSerial;
    public bool LeftDown => _leftDown;

    internal UiHostNode? FindNode(int serial) =>
        _nodes.TryGetValue(serial, out var node) ? node : null;

    internal UiHostNode? FindByName(string name)
    {
        foreach (var node in _nodes.Values)
        {
            if (string.Equals(node.Name, name, StringComparison.Ordinal))
                return node;
        }
        return null;
    }

    // ---------------------------------------------------------------- submit

    /// <summary>Applies one decoded submit batch. Invalid host-level ops throw <see cref="InvalidOperationException"/>.</summary>
    public void ApplySubmit(UiSubmitFrame frame)
    {
        ArgumentNullException.ThrowIfNull(frame);
        var ops = frame.Ops ?? throw new InvalidOperationException("submit frame has no ops list");
        for (var i = 0; i < ops.Count; i++)
        {
            switch (ops[i])
            {
                case null:
                    throw new InvalidOperationException($"submit op {i} is null");
                case UiCreateNode create:
                    ApplyCreate(create);
                    break;
                case UiSetProp set:
                    SetNumeric(RequireNode(set.Serial), set.Prop, set.Value);
                    break;
                case UiSetText text:
                    SetText(RequireNode(text.Serial), text.Prop, text.Text);
                    break;
                case UiRemoveNode remove:
                    Remove(remove.Serial);
                    break;
                default:
                    throw new InvalidOperationException($"submit op {i} has unsupported type {ops[i].GetType().Name}");
            }
        }
        ReconcileAfterSubmit();
        LastSubmitFrame = frame.Frame;
    }

    private void ApplyCreate(UiCreateNode create)
    {
        if (create.Serial <= 0)
            throw new InvalidOperationException($"create serial {create.Serial} must be positive");
        if (_nodes.ContainsKey(create.Serial))
            throw new InvalidOperationException($"node {create.Serial} already exists");
        if ((ushort)create.Kind > (ushort)UiNodeKind.External)
            throw new InvalidOperationException($"unknown node kind {(ushort)create.Kind}");
        UiHostNode? parent = null;
        if (create.ParentSerial != 0)
            parent = RequireNode(create.ParentSerial);
        var init = create.Init ?? throw new InvalidOperationException("create init list is null");
        foreach (var value in init)
            ValidateNumeric(value.Prop, value.Value);

        var node = new UiHostNode(create.Serial, create.ParentSerial, create.Kind);
        _nodes.Add(node.Serial, node);
        if (parent == null)
            _roots.Add(node.Serial);
        else
            parent.Children.Add(node.Serial);
        foreach (var value in init)
            SetNumeric(node, value.Prop, value.Value);
    }

    private void Remove(int serial)
    {
        var node = RequireNode(serial);
        if (node.ParentSerial == 0)
            _roots.Remove(serial);
        else if (_nodes.TryGetValue(node.ParentSerial, out var parent))
            parent.Children.Remove(serial);
        RemoveSubtree(node);
    }

    private void RemoveSubtree(UiHostNode node)
    {
        foreach (var childSerial in node.Children.ToArray())
        {
            if (_nodes.TryGetValue(childSerial, out var child))
                RemoveSubtree(child);
        }
        _nodes.Remove(node.Serial);
    }

    private UiHostNode RequireNode(int serial)
    {
        if (!_nodes.TryGetValue(serial, out var node))
            throw new InvalidOperationException($"unknown node serial {serial}");
        return node;
    }

    private static void ValidateNumeric(UiProp prop, long value)
    {
        switch (prop)
        {
            case UiProp.X:
            case UiProp.Y:
            case UiProp.Width:
            case UiProp.Height:
                if (value < int.MinValue || value > int.MaxValue)
                    throw new InvalidOperationException($"property {prop} value {value} is outside Int32");
                break;
            case UiProp.Visible:
            case UiProp.Enabled:
            case UiProp.Clickable:
            case UiProp.Hoverable:
            case UiProp.Focusable:
                if (value is not (0 or 1))
                    throw new InvalidOperationException($"property {prop} expects 0 or 1, got {value}");
                break;
            case UiProp.SourceX:
            case UiProp.SourceY:
            case UiProp.SourceWidth:
            case UiProp.SourceHeight:
                if (value < 0 || value > int.MaxValue)
                    throw new InvalidOperationException($"property {prop} value {value} must be in 0..{int.MaxValue}");
                break;
            case UiProp.Tint:
                if (value < 0 || value > uint.MaxValue)
                    throw new InvalidOperationException($"property {prop} value {value} must be in 0..{uint.MaxValue}");
                break;
            default:
                throw new InvalidOperationException($"property {prop} is not numeric");
        }
    }

    private static void SetNumeric(UiHostNode node, UiProp prop, long value)
    {
        ValidateNumeric(prop, value);
        switch (prop)
        {
            case UiProp.X: node.X = (int)value; break;
            case UiProp.Y: node.Y = (int)value; break;
            case UiProp.Width: node.Width = (int)value; break;
            case UiProp.Height: node.Height = (int)value; break;
            case UiProp.Visible: node.Visible = value == 1; break;
            case UiProp.Enabled: node.Enabled = value == 1; break;
            case UiProp.Clickable: node.Clickable = value == 1; break;
            case UiProp.Hoverable: node.Hoverable = value == 1; break;
            case UiProp.Focusable: node.Focusable = value == 1; break;
            case UiProp.SourceX: node.SourceX = (int)value; break;
            case UiProp.SourceY: node.SourceY = (int)value; break;
            case UiProp.SourceWidth: node.SourceWidth = (int)value; break;
            case UiProp.SourceHeight: node.SourceHeight = (int)value; break;
            case UiProp.Tint: node.Tint = (uint)value; break;
        }
    }

    private void SetText(UiHostNode node, UiProp prop, string? text)
    {
        if (text == null)
            throw new InvalidOperationException("SetText value is null");
        switch (prop)
        {
            case UiProp.Name:
                if (text.Length == 0)
                    throw new InvalidOperationException("node Name must not be empty");
                foreach (var other in _nodes.Values)
                {
                    if (other.Serial != node.Serial && string.Equals(other.Name, text, StringComparison.Ordinal))
                        throw new InvalidOperationException($"node name '{text}' is already used by node {other.Serial}");
                }
                node.Name = text;
                break;
            case UiProp.Label:
                node.Label = text.Length == 0 ? null : text;
                break;
            case UiProp.Art:
                if (node.Kind != UiNodeKind.Image)
                    throw new InvalidOperationException($"{node.Kind} node {node.Serial} cannot carry Art");
                node.Art = text.Length == 0 ? null : text;
                break;
            default:
                throw new InvalidOperationException($"property {prop} is not a text property");
        }
    }

    /// <summary>Drops interaction state whose node was removed, hidden or disabled by a submit.</summary>
    private void ReconcileAfterSubmit()
    {
        if (_hoverSerial != 0 &&
            (!_nodes.TryGetValue(_hoverSerial, out var hover) || !hover.Hoverable || !IsShown(hover)))
        {
            var old = _hoverSerial;
            _hoverSerial = 0;
            EnqueueHover(old, 0);
        }
        if (_pressedSerial != 0 &&
            (!_nodes.TryGetValue(_pressedSerial, out var pressed) || !pressed.Clickable || !IsShown(pressed) || !IsEnabled(pressed)))
        {
            _pressedSerial = 0;
        }
        if (_focusSerial != 0 &&
            (!_nodes.TryGetValue(_focusSerial, out var focus) || !IsFocusStop(focus) || !IsShown(focus) || !IsEnabled(focus)))
        {
            _focusSerial = 0;
            EnqueueFocusChanged(0);
        }
    }

    // ------------------------------------------------------------------ tree

    private bool IsShown(UiHostNode node)
    {
        for (UiHostNode? current = node; current != null; current = current.ParentSerial == 0 ? null : _nodes[current.ParentSerial])
        {
            if (!current.Visible)
                return false;
        }
        return true;
    }

    private bool IsEnabled(UiHostNode node)
    {
        for (UiHostNode? current = node; current != null; current = current.ParentSerial == 0 ? null : _nodes[current.ParentSerial])
        {
            if (!current.Enabled)
                return false;
        }
        return true;
    }

    private static bool IsFocusableKind(UiNodeKind kind) => kind switch
    {
        UiNodeKind.Button or UiNodeKind.Checkbox or UiNodeKind.Combo or UiNodeKind.List or
        UiNodeKind.Trackbar or UiNodeKind.Edit or UiNodeKind.ScrollBar => true,
        _ => false,
    };

    private static bool IsFocusStop(UiHostNode node) => node.Focusable && IsFocusableKind(node.Kind);

    /// <summary>Topmost shown node at (x, y) accepted by <paramref name="accept"/>: reverse paint order.</summary>
    private UiHostNode? TopmostAt(int x, int y, Func<UiHostNode, bool> accept)
    {
        for (var i = _roots.Count - 1; i >= 0; i--)
        {
            var found = TopmostIn(_roots[i], x, y, accept);
            if (found != null)
                return found;
        }
        return null;
    }

    private UiHostNode? TopmostIn(int serial, int x, int y, Func<UiHostNode, bool> accept)
    {
        if (!_nodes.TryGetValue(serial, out var node) || !node.Visible)
            return null;
        // Children paint after their parent and later siblings after earlier
        // ones, so the reverse order is topmost first.
        for (var i = node.Children.Count - 1; i >= 0; i--)
        {
            var found = TopmostIn(node.Children[i], x, y, accept);
            if (found != null)
                return found;
        }
        return accept(node) && node.Rect.Contains(x, y) ? node : null;
    }

    // ---------------------------------------------------------------- pointer

    /// <summary>Pointer moved to screen pixel (x, y): emits Hover leave/enter on change.</summary>
    public void PointerMove(int x, int y)
    {
        _pointerX = x;
        _pointerY = y;
        UpdateHover();
    }

    private void UpdateHover()
    {
        var over = TopmostAt(_pointerX, _pointerY, node => node.Hoverable);
        var next = over?.Serial ?? 0;
        if (next == _hoverSerial)
            return;
        var old = _hoverSerial;
        _hoverSerial = next;
        if (old != 0) EnqueueHover(old, 0);
        if (next != 0) EnqueueHover(next, 1);
    }

    /// <summary>
    /// Left pointer press at (x, y). Updates hover/focus, then captures the
    /// topmost shown, effectively enabled Clickable node as pressed. A press
    /// on a Focusable button-like node moves keyboard focus to it.
    /// </summary>
    public void PointerDown(int x, int y)
    {
        _pointerX = x;
        _pointerY = y;
        UpdateHover();
        if (_leftDown)
            return;
        _leftDown = true;
        var target = TopmostAt(x, y, node => node.Clickable && IsEnabled(node));
        _pressedSerial = target?.Serial ?? 0;
        if (target != null && IsFocusStop(target))
            SetFocus(target.Serial);
    }

    /// <summary>
    /// Left pointer release at (x, y). Emits Click only when the pressed node
    /// is still the topmost enabled Clickable node under the release point
    /// (release outside or over another node cancels the click).
    /// </summary>
    public void PointerUp(int x, int y)
    {
        _pointerX = x;
        _pointerY = y;
        UpdateHover();
        if (!_leftDown)
            return;
        _leftDown = false;
        var pressed = _pressedSerial;
        _pressedSerial = 0;
        if (pressed == 0)
            return;
        if (!_nodes.TryGetValue(pressed, out var node) || !node.Clickable || !IsShown(node) || !IsEnabled(node))
            return;
        var target = TopmostAt(x, y, candidate => candidate.Clickable && IsEnabled(candidate));
        if (target != null && target.Serial == pressed)
            EnqueueClick(pressed);
    }

    // --------------------------------------------------------------- keyboard

    /// <summary>
    /// Discrete key press. Tab/BackTab move focus among shown, effectively
    /// enabled Focusable button-like nodes in paint order (wrapping);
    /// Enter emits Click for the focused node when it is Clickable and enabled.
    /// </summary>
    public void PressKey(UiKey key)
    {
        switch (key)
        {
            case UiKey.Tab:
                MoveFocus(back: false);
                break;
            case UiKey.BackTab:
                MoveFocus(back: true);
                break;
            case UiKey.Enter:
                ActivateFocused();
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(key), key, "unsupported key");
        }
    }

    private void MoveFocus(bool back)
    {
        var stops = new List<int>();
        foreach (var root in _roots)
            CollectFocusStops(root, stops);
        if (stops.Count == 0)
        {
            SetFocus(0);
            return;
        }
        var index = stops.IndexOf(_focusSerial);
        int next;
        if (index >= 0)
            next = stops[(index + (back ? stops.Count - 1 : 1)) % stops.Count];
        else
            next = back ? stops[^1] : stops[0];
        if (next != _focusSerial)
            SetFocus(next);
    }

    private void CollectFocusStops(int serial, List<int> stops)
    {
        if (!_nodes.TryGetValue(serial, out var node) || !node.Visible)
            return;
        if (IsFocusStop(node) && IsEnabled(node))
            stops.Add(serial);
        foreach (var child in node.Children)
            CollectFocusStops(child, stops);
    }

    private void ActivateFocused()
    {
        if (_focusSerial == 0 || !_nodes.TryGetValue(_focusSerial, out var node))
            return;
        if (!node.Clickable || !IsShown(node) || !IsEnabled(node))
            return;
        EnqueueClick(_focusSerial);
    }

    private void SetFocus(int serial)
    {
        if (_focusSerial == serial)
            return;
        _focusSerial = serial;
        EnqueueFocusChanged(serial);
    }

    // ----------------------------------------------------------------- events

    /// <summary>Dequeues every pending event in order as one event frame (PollInput analogue).</summary>
    public UiEventFrame TakeEvents(long frame)
    {
        var events = new UiClientEvent[_events.Count];
        for (var i = 0; i < events.Length; i++)
            events[i] = _events.Dequeue();
        return new UiEventFrame(frame, events);
    }

    private void EnqueueHover(int serial, int value) =>
        _events.Enqueue(new UiClientEvent(UiEventKind.Hover, 0, UiNodeRefs.Create(serial), -1, value));

    private void EnqueueClick(int serial) =>
        _events.Enqueue(new UiClientEvent(UiEventKind.Click, 0, UiNodeRefs.Create(serial), -1, -1));

    private void EnqueueFocusChanged(int serial) =>
        _events.Enqueue(new UiClientEvent(UiEventKind.FocusChanged, 0, serial == 0 ? 0 : UiNodeRefs.Create(serial), -1, serial == 0 ? 0 : 1));

    // ------------------------------------------------------------------ paint

    /// <summary>
    /// Runs the reference layout/paint for this frame: absolute pixel rects,
    /// hidden parents hide their subtree, disabled ancestors disable their
    /// subtree, nodes are visited pre-order (parent before children, later
    /// siblings above earlier ones) and commands outside the viewport are culled.
    /// </summary>
    public UiPaintFrame Paint(long frame)
    {
        var commands = new List<UiPaintCommand>();
        foreach (var root in _roots)
            EmitPaint(root, commands);
        return new UiPaintFrame(frame, commands);
    }

    private void EmitPaint(int serial, List<UiPaintCommand> commands)
    {
        if (!_nodes.TryGetValue(serial, out var node) || !node.Visible)
            return;
        PaintOwn(node, IsEnabled(node), commands);
        foreach (var child in node.Children)
            EmitPaint(child, commands);
    }

    private void PaintOwn(UiHostNode node, bool enabled, List<UiPaintCommand> commands)
    {
        var rect = node.Rect;
        switch (node.Kind)
        {
            case UiNodeKind.Panel:
                AddFill(commands, node, rect, _theme.PanelBackground);
                break;
            case UiNodeKind.Dialog:
                // Like vera20k_gui::paint, a Dialog paints its caption; a plain
                // Panel does not (put captions on a Text/Button child).
                AddFill(commands, node, rect, _theme.PanelBackground);
                AddText(commands, node, rect, node.Label, enabled ? _theme.TextColor : _theme.TextDisabled, enabled);
                break;
            case UiNodeKind.Text:
                AddText(commands, node, rect, node.Label, enabled ? _theme.TextColor : _theme.TextDisabled, enabled);
                break;
            case UiNodeKind.Button:
            {
                var state = ButtonState(node, enabled);
                AddFill(commands, node, rect, _theme.ButtonBackground(state));
                AddText(commands, node, rect, node.Label, _theme.ButtonForeground(state), enabled);
                break;
            }
            case UiNodeKind.Image:
                if (!string.IsNullOrEmpty(node.Art))
                    Add(commands, new UiPaintCommand(node.Serial, UiPaintOpKind.Image, rect, default, Text: node.Art, Enabled: enabled));
                break;
            case UiNodeKind.External:
                Add(commands, new UiPaintCommand(node.Serial, UiPaintOpKind.External, rect, default, Text: node.Label, Enabled: enabled));
                break;
            default:
                // Reference host fallback for Gui kinds the prototype does not use.
                AddFill(commands, node, rect, _theme.PanelBackground);
                break;
        }
    }

    private UiState ButtonState(UiHostNode node, bool enabled)
    {
        if (!enabled)
            return UiState.Disabled;
        var hovered = node.Serial == _hoverSerial;
        if (hovered && _leftDown && _pressedSerial == node.Serial)
            return UiState.Pressed;
        return hovered ? UiState.Hover : UiState.Normal;
    }

    private UiPixelRect Viewport => new(0, 0, Width, Height);

    private void Add(List<UiPaintCommand> commands, UiPaintCommand command)
    {
        if (command.Rect.Intersects(Viewport))
            commands.Add(command);
    }

    private void AddFill(List<UiPaintCommand> commands, UiHostNode node, UiPixelRect rect, UiColor color)
    {
        if (color.A == 0)
            return;
        Add(commands, new UiPaintCommand(node.Serial, UiPaintOpKind.Fill, rect, color));
    }

    private void AddText(List<UiPaintCommand> commands, UiHostNode node, UiPixelRect rect, string? text, UiColor color, bool enabled)
    {
        if (string.IsNullOrEmpty(text) || color.A == 0)
            return;
        Add(commands, new UiPaintCommand(node.Serial, UiPaintOpKind.Text, rect, color, Text: text, Align: 0, Enabled: enabled));
    }
}

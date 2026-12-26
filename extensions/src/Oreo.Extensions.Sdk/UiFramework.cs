using System;
using System.Collections.Generic;

namespace Oreo.Extensions;

/// <summary>Rectangle in Oreo's pixel-space UI coordinates.</summary>
public readonly record struct UiRect(float X, float Y, float Width, float Height)
{
    public bool Contains(float x, float y) =>
        x >= X && y >= Y && x < X + Width && y < Y + Height;
}

public readonly record struct UiColor(byte R, byte G, byte B, byte A)
{
    public static UiColor FromRgb(byte r, byte g, byte b) => new(r, g, b, 255);

    /// <summary>White, fully opaque: the identity tint for a picture.</summary>
    public static UiColor White => new(255, 255, 255, 255);
}

public enum UiState
{
    Normal,
    Hover,
    Pressed,
    Disabled,
}

public enum UiDrawKind
{
    Rect,
    Text,
    Sprite,
}

/// <summary>One batchable draw command. The render pipeline owns rasterization.</summary>
public readonly record struct UiDrawCommand(
    UiDrawKind Kind,
    int Layer,
    UiRect Rect,
    UiColor Color,
    string? Text,
    int TextureId,
    UiState State);

/// <summary>
/// Node tree compatible with Oreo's [VeraUI] model: named parts, node states,
/// visibility/enabled flags and insertion-ordered children.
/// </summary>
public sealed class UiNode
{
    private readonly List<UiNode> _children = new();

    public UiNode(string name, UiRect rect, string? text = null)
    {
        Name = name;
        Rect = rect;
        Text = text;
    }

    public string Name { get; set; }
    public UiRect Rect { get; set; }
    public string? Text { get; set; }
    public bool Visible { get; set; } = true;
    public bool Enabled { get; set; } = true;
    public UiState State { get; set; } = UiState.Normal;
    public string? StateTemplate { get; set; }
    public int Layer { get; set; }
    public bool Interactive { get; set; }
    public bool Focusable { get; set; }
    public Action<UiNode>? OnClick { get; set; }

    /// <summary>
    /// Generic local picture shown by this node (see <see cref="UiImage"/>).
    /// A non-interactive node with a non-<see cref="UiImage.None"/> image is
    /// submitted as <see cref="UiNodeKind.Image"/>: the node's <see cref="Rect"/>
    /// is the destination (the decoded picture is stretched to it), the
    /// picture is resolved from local assets only and draws nothing while it
    /// is not <see cref="UiImageStatus.Ready"/>. Interactive nodes stay
    /// buttons and ignore this property; put the image in a child node instead.
    /// </summary>
    public UiImage Image { get; set; }

    /// <summary>
    /// Sub-rectangle of <see cref="Image"/> to draw, in image pixels; null
    /// (the default) is the whole picture. A set rectangle must be
    /// non-negative; width/height are clipped to the picture (zero draws
    /// nothing). Map/slice the destination rect with <see cref="Rect"/>.
    /// </summary>
    public UiPixelRect? SourceRect { get; set; }

    /// <summary>
    /// RGBA multiplier applied to <see cref="Image"/> (RGB tints the decoded
    /// texels; A is its opacity). Null (the default) draws the picture
    /// untinted and fully opaque, the same as <see cref="UiColor.White"/>.
    /// </summary>
    public UiColor? Tint { get; set; }

    public IReadOnlyList<UiNode> Children => _children;

    public UiNode Add(UiNode child)
    {
        ArgumentNullException.ThrowIfNull(child);
        _children.Add(child);
        return child;
    }

    public UiState EffectiveState => Enabled ? State : UiState.Disabled;
}

/// <summary>State templates: color changes keyed by UiState.</summary>
public sealed class UiStateTemplate
{
    private readonly Dictionary<UiState, UiColor> _colors = new();

    public UiStateTemplate(UiColor normal)
    {
        _colors[UiState.Normal] = normal;
        _colors[UiState.Hover] = normal;
        _colors[UiState.Pressed] = normal;
        _colors[UiState.Disabled] = new UiColor(normal.R, normal.G, normal.B, (byte)(normal.A / 2));
    }

    public UiStateTemplate With(UiState state, UiColor color)
    {
        _colors[state] = color;
        return this;
    }

    public UiColor Resolve(UiState state) =>
        _colors.TryGetValue(state, out var color) ? color : UiColor.FromRgb(255, 255, 255);
}

/// <summary>
/// Deterministic batch draw list. Commands stay in insertion order; BuildBatch
/// stable-sorts by Layer, matching the batch-first render path (no per-object
/// draw callbacks in this prototype).
/// </summary>
public sealed class UiDrawList
{
    private readonly List<UiDrawCommand> _commands = new();

    public IReadOnlyList<UiDrawCommand> Commands => _commands;
    public int Count => _commands.Count;

    public void Clear() => _commands.Clear();

    public void AddRect(int layer, UiRect rect, UiColor color, UiState state = UiState.Normal) =>
        _commands.Add(new UiDrawCommand(UiDrawKind.Rect, layer, rect, color, null, 0, state));

    public void AddText(int layer, UiRect rect, string text, UiColor color, UiState state = UiState.Normal) =>
        _commands.Add(new UiDrawCommand(UiDrawKind.Text, layer, rect, color, text, 0, state));

    public void AddSprite(int layer, UiRect rect, int textureId, UiColor color, UiState state = UiState.Normal) =>
        _commands.Add(new UiDrawCommand(UiDrawKind.Sprite, layer, rect, color, null, textureId, state));

    /// <summary>Stable layer sort for batch submission.</summary>
    public UiDrawCommand[] BuildBatch()
    {
        var ordered = new UiDrawCommand[_commands.Count];
        var indexed = new List<(UiDrawCommand Command, int Index)>(_commands.Count);
        for (var i = 0; i < _commands.Count; i++)
            indexed.Add((_commands[i], i));
        indexed.Sort((a, b) =>
        {
            var layer = a.Command.Layer.CompareTo(b.Command.Layer);
            return layer != 0 ? layer : a.Index.CompareTo(b.Index);
        });
        for (var i = 0; i < indexed.Count; i++)
            ordered[i] = indexed[i].Command;
        return ordered;
    }
}

/// <summary>Walks a [VeraUI]-style node tree and emits batch draw commands.</summary>
public static class UiRenderer
{
    public static int Build(UiNode root, UiDrawList list, UiStateTemplate? template = null)
    {
        ArgumentNullException.ThrowIfNull(root);
        ArgumentNullException.ThrowIfNull(list);
        template ??= new UiStateTemplate(UiColor.FromRgb(64, 64, 64))
            .With(UiState.Hover, UiColor.FromRgb(96, 96, 96))
            .With(UiState.Pressed, UiColor.FromRgb(32, 32, 32));
        var before = list.Count;
        Walk(root, list, template);
        return list.Count - before;
    }

    private static void Walk(UiNode node, UiDrawList list, UiStateTemplate template)
    {
        if (!node.Visible) return;
        var state = node.EffectiveState;
        var color = template.Resolve(state);
        list.AddRect(node.Layer, node.Rect, color, state);
        if (!string.IsNullOrEmpty(node.Text))
            list.AddText(node.Layer + 1, node.Rect, node.Text, UiColor.FromRgb(255, 255, 255), state);
        foreach (var child in node.Children)
            Walk(child, list, template);
    }
}

public readonly record struct UiInputState(
    int MouseX,
    int MouseY,
    bool LeftDown,
    bool RightDown,
    long Frame,
    bool TabDown = false,
    bool EnterDown = false);

/// <summary>Minimal deterministic hit testing over the same node tree.</summary>
public static class UiInput
{
    public static UiNode? HitTest(UiNode root, UiInputState input)
    {
        if (!root.Visible || !root.Enabled) return null;
        // Later siblings paint above earlier siblings, so test in reverse.
        for (var i = root.Children.Count - 1; i >= 0; i--)
        {
            var hit = HitTest(root.Children[i], input);
            if (hit != null) return hit;
        }
    return root.Rect.Contains(input.MouseX, input.MouseY) ? root : null;
}
}

/// <summary>
/// Minimal deterministic pointer state machine over the node tree: hover,
/// button press, release click and per-node OnClick callbacks. Interactive
/// nodes have their State driven by the interaction; other nodes keep their
/// authored state.
/// </summary>
public sealed class UiInteraction
{
    public UiNode? Hover { get; private set; }
    public UiNode? Pressed { get; private set; }
    public UiNode? Focused { get; private set; }
    public UiNode? LastClicked { get; private set; }
    public long Clicks { get; private set; }
    private bool _tabDown;
    private bool _enterDown;

    public bool Update(UiNode root, UiInputState input)
    {
        ArgumentNullException.ThrowIfNull(root);
        var tabPressed = input.TabDown && !_tabDown;
        _tabDown = input.TabDown;
        var enterPressed = input.EnterDown && !_enterDown;
        _enterDown = input.EnterDown;
        if (tabPressed)
            Focused = NextFocusable(root, Focused);
        var hit = UiInput.HitTest(root, input);
        Hover = hit;
        if (hit != null && input.LeftDown && Pressed == null)
            Pressed = hit;
        var clicked = false;
        UiNode? activated = null;
        if (Pressed != null && !input.LeftDown)
        {
            var pressed = Pressed;
            Pressed = null;
            clicked = ReferenceEquals(hit, pressed) && hit!.Enabled;
            if (clicked)
            {
                Clicks += 1;
                LastClicked = pressed;
                activated = pressed;
            }
        }
        if (enterPressed && Focused != null && Focused.Enabled && Focused.Interactive)
        {
            clicked = true;
            Clicks += 1;
            LastClicked = Focused;
            activated = Focused;
        }
        Apply(root, Hover, Pressed);
        activated?.OnClick?.Invoke(activated);
        return clicked;
    }

    private static UiNode? NextFocusable(UiNode root, UiNode? current)
    {
        var nodes = new List<UiNode>();
        CollectFocusable(root, nodes);
        if (nodes.Count == 0)
            return null;
        var index = current == null ? -1 : nodes.IndexOf(current);
        return nodes[(index + 1) % nodes.Count];
    }

    private static void CollectFocusable(UiNode node, List<UiNode> nodes)
    {
        if (!node.Visible)
            return;
        if (node.Focusable && node.Enabled)
            nodes.Add(node);
        foreach (var child in node.Children)
            CollectFocusable(child, nodes);
    }

    private static void Apply(UiNode node, UiNode? hover, UiNode? pressed)
    {
        if (node.Interactive)
        {
            node.State = ReferenceEquals(node, pressed) ? UiState.Pressed
                : ReferenceEquals(node, hover) ? UiState.Hover
                : UiState.Normal;
        }
        foreach (var child in node.Children)
            Apply(child, hover, pressed);
    }
}

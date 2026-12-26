using System;
using System.Collections.Generic;

namespace Oreo.Extensions;

/// <summary>
/// Constants and limits of the version 1 headless UI bridge wire format
/// ("VUI1", see <see cref="UiWire"/> and specs/ui-integration.md).
/// Frames are little-endian and reflection-free so the SDK stays CoreCLR and
/// NativeAOT compatible.
/// </summary>
public static class UiProtocol
{
    public const ushort Version = 1;

    /// <summary>Magic (4) + version (2) + frame kind (2) + frame number (8) + record count (4).</summary>
    public const int FrameHeaderSize = 20;

    /// <summary>Exact size of one encoded UI event record (Oreo ClientEventRecord layout).</summary>
    public const int EventRecordSize = 32;

    public const int MaxRecordsPerFrame = 65_536;
    public const int MaxStringBytes = 64 * 1024;
}

/// <summary>Frame kinds carried in the 20-byte VUI1 header.</summary>
public enum UiWireFrameKind : ushort
{
    /// <summary>Extension to host: node create / set / remove operations.</summary>
    Submit = 1,

    /// <summary>Host to extension: ordered client events (PollInput result).</summary>
    Events = 2,

    /// <summary>Host observation output: ordered PaintCmd-shaped draw list.</summary>
    Paint = 3,
}

/// <summary>
/// Node handle helpers. A node reference stores kind 5 in bits 48..52 and the
/// bridge serial in the low 48 bits, matching wasm-ext <c>REF_KIND_NODE</c> /
/// <c>handle(serial)</c> (Oreo wasm-ext/src/client.rs, src/app/ui_modules/tree.rs).
/// </summary>
public static class UiNodeRefs
{
    public const int KindNode = 5;
    public const long PayloadMask = (1L << 48) - 1;
    private const long KindBits = (long)KindNode << 48;

    public static long Create(int serial)
    {
        if (serial <= 0)
            throw new ArgumentOutOfRangeException(nameof(serial), serial, "node serial must be positive");
        return KindBits | ((long)serial & PayloadMask);
    }

    public static bool TryGetSerial(long reference, out int serial)
    {
        serial = 0;
        if ((reference & ~PayloadMask) != KindBits)
            return false;
        var payload = reference & PayloadMask;
        if (payload <= 0 || payload > int.MaxValue)
            return false;
        serial = (int)payload;
        return true;
    }
}

/// <summary>
/// Bridge node kinds, valued as <c>vera20k_gui::NodeKind</c> in declaration
/// order (Oreo gui/src/node.rs): Panel, Dialog, Text, Button, Checkbox, Combo,
/// List, Trackbar, Edit, ScrollBar, Image, Bar, External. These are the
/// Gui-level kinds the host owns; they intentionally differ from the sandbox's
/// <c>node_kind</c> numbers (wasm-ext client.rs), which start with Text.
/// </summary>
public enum UiNodeKind : ushort
{
    Panel = 0,
    Dialog = 1,
    Text = 2,
    Button = 3,
    Checkbox = 4,
    Combo = 5,
    List = 6,
    Trackbar = 7,
    Edit = 8,
    ScrollBar = 9,
    Image = 10,
    Bar = 11,
    External = 12,
}

/// <summary>
/// Bridge v1 property ids. The numbering is local to the bridge (not the
/// provisional wasm-ext PROPERTIES index table). Each property has one value
/// type: integer/bool properties travel as i64, text properties travel only in
/// <see cref="UiSetText"/>.
/// </summary>
public enum UiProp : ushort
{
    X = 1,
    Y = 2,
    Width = 3,
    Height = 4,
    Visible = 5,
    Enabled = 6,
    Clickable = 7,
    Hoverable = 8,

    /// <summary>Bridge extension: wasm client modules cannot set focusability.</summary>
    Focusable = 9,

    /// <summary>Text: unique node name for host lookup (<c>client_node_find</c> analogue).</summary>
    Name = 10,

    /// <summary>Text: caption shown by Text / Button nodes.</summary>
    Label = 11,

    /// <summary>
    /// Text: generic local asset spec shown by an <see cref="UiNodeKind.Image"/>
    /// node (a PNG/APNG, WebP, PCX or SHP(TS) file found only in local
    /// mod/installation assets; see <see cref="UiImage"/> for the grammar).
    /// Empty draws nothing. Additive to VUI1 v1: older hosts reject the frame
    /// closed.
    /// </summary>
    Art = 12,

    /// <summary>Numeric: source rectangle inside the picture, in image pixels: left, top, width, height. All zero (default) is the whole picture; the picture is stretched to the node's rect.</summary>
    SourceX = 13,
    SourceY = 14,
    SourceWidth = 15,
    SourceHeight = 16,

    /// <summary>Numeric: packed RGBA picture multiplier <c>0xRRGGBBAA</c> (white opaque is the default).</summary>
    Tint = 17,
}

/// <summary>One numeric initial property of <see cref="UiCreateNode"/>.</summary>
public readonly record struct UiPropValue(UiProp Prop, long Value);

// Submit operations (extension -> host), shaped after the wasm client_node_*
// calls: Create carries numeric init properties like client_node_create,
// SetText mirrors client_set_bytes, Remove mirrors client_node_remove.

/// <summary>Creates a host node under <paramref name="ParentSerial"/> (0 = top level) with a stable serial.</summary>
public sealed record UiCreateNode(int Serial, int ParentSerial, UiNodeKind Kind, IReadOnlyList<UiPropValue> Init) : UiSubmitOp;

/// <summary>Sets one integer/bool property of an existing node.</summary>
public sealed record UiSetProp(int Serial, UiProp Prop, long Value) : UiSubmitOp;

/// <summary>Sets one text property (<see cref="UiProp.Name"/> or <see cref="UiProp.Label"/>). Empty clears the label.</summary>
public sealed record UiSetText(int Serial, UiProp Prop, string Text) : UiSubmitOp;

/// <summary>Removes a node and its descendants.</summary>
public sealed record UiRemoveNode(int Serial) : UiSubmitOp;

/// <summary>Base type of encoded submit operations.</summary>
public abstract record UiSubmitOp;

/// <summary>
/// Client event kinds. Values 0..9 mirror Oreo wasm-ext <c>client_event</c>
/// (client.rs / RFC 0001 appendix 4.6). <see cref="FocusChanged"/> is a bridge
/// v1 extension: Oreo's wasm client has no focus event. Other numeric values
/// are preserved by the codec for forward compatibility and ignored by
/// <c>UiBridge.Dispatch</c> in Phase A.
/// </summary>
public enum UiEventKind
{
    Click = 0,
    Hover = 1,
    Hotkey = 2,
    Dismiss = 3,
    MapClick = 4,
    SelectionChanged = 5,
    Notify = 6,
    SimEvent = 7,
    PlacementEnded = 8,
    ArtEnded = 9,

    /// <summary>
    /// Bridge extension. <c>reference</c> is the newly focused node handle or 0
    /// when focus is cleared; <c>value</c> is 1 when focus moved to a node and 0
    /// when it was cleared; <c>id</c> is -1.
    /// </summary>
    FocusChanged = 16,

    /// <summary>
    /// Bridge extension (C4). Resolution status of a typed local asset named
    /// by an Image node's Art: <c>reference</c> is the canonical spec's stable
    /// 64-bit FNV-1a handle (<see cref="UiImage.NameHash"/>) and
    /// <c>value</c> is a <see cref="UiImageStatus"/> code. Delivered once per
    /// host generation when a name resolves (Ready/Found, Missing, Failed,
    /// Unsupported, Invalid).
    /// </summary>
    ImageStatus = 17,

    /// <summary>
    /// Bridge extension (C4). Decoded facts about a typed local asset, sent
    /// once per host generation immediately after its
    /// <see cref="ImageStatus"/> becomes <see cref="UiImageStatus.Ready"/>:
    /// <c>reference</c> is the asset's stable 64-bit handle
    /// (<see cref="UiImage.NameHash"/>), <c>id</c> packs width in the high 16
    /// bits and height in the low 16 bits (pixels), <c>value</c> is the total
    /// frame count in the asset (SHP: all frames in the file; PNG/WebP:
    /// decoded animation frames; PCX: 1), and <c>source</c> is 0.
    /// </summary>
    ImageInfo = 18,
}

/// <summary>
/// One ordered host event. Encoded as the 32-byte Oreo ClientEventRecord
/// layout: kind i32, source i32, reference i64, id i32, value i32, data i32,
/// data_len i32. Bridge v1 carries no inline data, so data and data_len are
/// always written as zero and a decoder rejects non-zero values.
/// </summary>
public readonly record struct UiClientEvent(UiEventKind Kind, int Source, long Reference, int Id, int Value);

/// <summary>Integer screen-pixel rectangle used by the PaintCmd-shaped draw list.</summary>
public readonly record struct UiPixelRect(int X, int Y, int Width, int Height)
{
    public bool Contains(int x, int y) =>
        (long)x >= X && (long)y >= Y && (long)x < (long)X + Width && (long)y < (long)Y + Height;

    public bool Intersects(UiPixelRect other) =>
        (long)X < (long)other.X + other.Width && (long)other.X < (long)X + Width &&
        (long)Y < (long)other.Y + other.Height && (long)other.Y < (long)Y + Height;

    public UiPixelRect Intersect(UiPixelRect other)
    {
        var x0 = Math.Max((long)X, other.X);
        var y0 = Math.Max((long)Y, other.Y);
        var x1 = Math.Min((long)X + Width, (long)other.X + other.Width);
        var y1 = Math.Min((long)Y + Height, (long)other.Y + other.Height);
        return new UiPixelRect(
            (int)x0,
            (int)y0,
            (int)Math.Clamp(x1 - x0, 0, int.MaxValue),
            (int)Math.Clamp(y1 - y0, 0, int.MaxValue));
    }
}

/// <summary>Kinds of <see cref="UiPaintCommand"/>; mirrors Oreo <c>gui::PaintOp</c>.</summary>
public enum UiPaintOpKind : ushort
{
    Fill = 1,
    Image = 2,
    Text = 3,
    External = 4,
}

/// <summary>
/// One host draw command, shaped after <c>vera20k_gui::PaintCmd</c>
/// (Oreo gui/src/paint.rs): the node that produced it, optional clip, and one
/// op. <see cref="Text"/> is the label key for Text, the art name for
/// Image/External and null for Fill. The software rasterizer in UiHeadless is
/// a preview for tests only; it is not an Oreo renderer. On the wire a null or
/// empty <see cref="Text"/> is encoded as zero length and decodes back as null.
/// </summary>
public readonly record struct UiPaintCommand(
    int Node,
    UiPaintOpKind Kind,
    UiPixelRect Rect,
    UiColor Color,
    string? Text = null,
    int Align = 0,
    bool Enabled = true,
    UiPixelRect? Clip = null);

/// <summary>Base type of the three VUI1 frames.</summary>
public abstract record UiWireFrame
{
    protected UiWireFrame(long frame) => Frame = frame;

    /// <summary>Render/simulation frame number supplied by the sender.</summary>
    public long Frame { get; }
}

/// <summary>Submit batch (extension -> host).</summary>
public sealed record UiSubmitFrame : UiWireFrame
{
    public UiSubmitFrame(long frame, IReadOnlyList<UiSubmitOp> ops) : base(frame) =>
        Ops = ops ?? throw new ArgumentNullException(nameof(ops));

    public IReadOnlyList<UiSubmitOp> Ops { get; }
}

/// <summary>Ordered event batch (host -> extension, PollInput result).</summary>
public sealed record UiEventFrame : UiWireFrame
{
    public UiEventFrame(long frame, IReadOnlyList<UiClientEvent> events) : base(frame) =>
        Events = events ?? throw new ArgumentNullException(nameof(events));

    public IReadOnlyList<UiClientEvent> Events { get; }
}

/// <summary>PaintCmd-shaped draw list (host observation output, for snapshots/tests).</summary>
public sealed record UiPaintFrame : UiWireFrame
{
    public UiPaintFrame(long frame, IReadOnlyList<UiPaintCommand> commands) : base(frame) =>
        Commands = commands ?? throw new ArgumentNullException(nameof(commands));

    public IReadOnlyList<UiPaintCommand> Commands { get; }
}

/// <summary>Raised when a VUI1 byte buffer is malformed, truncated or structurally invalid.</summary>
public sealed class UiWireFormatException : FormatException
{
    public UiWireFormatException(string message) : base(message) { }
}

using System;

namespace Oreo.Extensions;

/// <summary>
/// Resolution status of a typed local asset handle (<see cref="UiImage"/>).
/// Numeric values are the wire codes of the
/// <see cref="UiEventKind.ImageStatus"/> client event.
/// <para>
/// A name is first validated locally by <see cref="UiImage.TryCreate"/>:
/// malformed names are <see cref="Invalid"/> at once and are never resolved
/// by the host; well-formed names of a format the overlay does not decode
/// are <see cref="Unsupported"/>. Valid names start <see cref="Pending"/>; the
/// host then reports <see cref="Ready"/> (also <see cref="Found"/>: decoded
/// into its local picture atlas and drawn), <see cref="Missing"/> (no local
/// asset answers the name), <see cref="Failed"/> (found but undecodable, too
/// large or an invalid frame/palette) or <see cref="Unsupported"/>. A
/// <see cref="Pending"/> or non-ready handle simply draws nothing — the
/// overlay stays usable. Statuses are per overlay generation: after a reset,
/// viewport/owner change or a new match the same handle is <see cref="Pending"/>
/// until the new tree names it again.
/// </para>
/// </summary>
public enum UiImageStatus
{
    /// <summary>Not a well-formed plain local asset name (path syntax, empty, too long or malformed options).</summary>
    Invalid = 0,

    /// <summary>Valid local name awaiting the host's resolution pass.</summary>
    Pending = 1,

    /// <summary>No local mod or installation asset answers the name.</summary>
    Missing = 2,

    /// <summary>A local asset was found but could not be decoded, was too large, had an invalid frame index or its palette was missing/undecodable.</summary>
    Failed = 3,

    /// <summary>The host generation's picture-name budget is exhausted.</summary>
    Limit = 4,

    /// <summary>Decoded and in the host's picture atlas; an Image node naming it draws. Same wire value as <see cref="Found"/>.</summary>
    Ready = 5,

    /// <summary>Alias of <see cref="Ready"/>: the local asset was found and decoded and the node draws it.</summary>
    Found = 5,

    /// <summary>Well-formed local asset name whose format the overlay does not decode (for example <c>.vxl</c>, <c>.tmp</c>, <c>.bmp</c>, <c>.apng</c>); nothing is drawn.</summary>
    Unsupported = 6,
}

/// <summary>Format family of a typed local asset handle (<see cref="UiImage.Kind"/>).</summary>
public enum UiImageKind
{
    /// <summary>Not a well-formed local asset name.</summary>
    Unknown = 0,

    /// <summary>A PNG (including APNG animation) or its <c>.webp</c> twin, decoded through the interface picture atlas.</summary>
    Png = 1,

    /// <summary>A still or animated WebP picture decoded through the interface picture atlas.</summary>
    Webp = 2,

    /// <summary>A PCX picture with its embedded palette (8-bit indexed, or 3-plane direct RGB).</summary>
    Pcx = 3,

    /// <summary>An SHP(TS) sprite file: one frame rendered over its full canvas with a palette.</summary>
    Shp = 4,

    /// <summary>A well-formed local asset name in a format the overlay does not decode.</summary>
    Unsupported = 5,
}

/// <summary>
/// Host-reported facts about a typed local asset (<see cref="UiBridge.GetImageInfo"/>):
/// its resolution status, the decoded picture's width and height in pixels
/// (for SHP: the full canvas; for PNG/WebP: the picture), and the number of
/// frames the asset contains (SHP: total frames in the file; PNG/WebP: decoded
/// animation frames, at least 1; PCX: 1). Width/Height/Frames are zero until
/// the host reports the asset <see cref="UiImageStatus.Ready"/>.
/// </summary>
public readonly record struct UiImageInfo(UiImageStatus Status, int Width, int Height, int Frames)
{
    /// <summary>True when the asset is decoded and drawable (<see cref="UiImageStatus.Ready"/>).</summary>
    public bool Found => Status == UiImageStatus.Ready;

    /// <summary>The frame count when known, else 0.</summary>
    public int FrameCount => Found ? Frames : 0;
}

/// <summary>
/// Typed opaque handle to one local asset for the managed overlay: a PNG /
/// APNG / WebP picture or a PCX / SHP(TS) asset file the host resolves from
/// local assets only (the active mod's files first, then the installation's
/// — never the network, never a path or disk scan by the pack). Create one
/// with <see cref="TryCreate(string?, out UiImage)"/> or the option overload
/// and assign it to <see cref="UiNode.Image"/>; the node's rect is the
/// destination, <see cref="UiNode.SourceRect"/> selects a sub-rectangle of
/// the decoded picture, <see cref="UiNode.Tint"/> multiplies colour/opacity.
/// <para>
/// <b>Name grammar</b> (ASCII, at most 255 bytes in the supplied name): a
/// plain relative local file name of letters, digits, <c>_</c>, <c>-</c> and
/// <c>.</c> (no leading dot, no <c>..</c>, no directory separator, drive or
/// stream prefix, no whitespace), ending in one of:
/// </para>
/// <list type="bullet">
/// <item><description><c>.png</c> (PNG/APNG; a <c>.png</c> name also finds its <c>.webp</c> twin) and <c>.webp</c> — straight RGBA pixels through the interface picture atlas.</description></item>
/// <item><description><c>.pcx</c> — an 8-bit indexed PCX decoded with its embedded palette, or a 3-plane direct-RGB PCX; colour-key magenta becomes transparent. No options.</description></item>
/// <item><description><c>.shp</c> — an SHP(TS) sprite file. Optional <c>#frame=N</c> (zero-based, default 0) picks the frame rendered over the file's full canvas with palette index 0 transparent. Optional <c>pal=NAME.pal</c> (default <c>cameo.pal</c>) names the palette asset used to colour the indices — the generic recolour path (for example <c>unittem.pal</c>, <c>cameo.pal</c>); it must be a plain local <c>.pal</c> file name. Both options may be combined as <c>#frame=N&amp;pal=NAME.pal</c>; options are canonicalized (lower case, <c>frame</c> before <c>pal</c>, defaults omitted).</description></item>
/// <item><description>Any other well-formed plain file name (for example <c>.vxl</c>, <c>.tmp</c>, <c>.bmp</c>, <c>.apng</c>) is a typed handle whose status is <see cref="UiImageStatus.Unsupported"/>; nothing is read or drawn.</description></item>
/// </list>
/// <para>
/// Lookup is case-insensitive; two handles over the same canonical spec
/// compare equal. The handle is a plain immutable value; it never owns a GPU
/// resource, and the host cache is tied to the match's overlay generation and
/// unloaded with it. Use <see cref="UiBridge.GetImageStatus"/> /
/// <see cref="UiBridge.GetImageInfo"/> (or the <see cref="ExtensionUi"/>
/// convenience lookups) for the host-reported status, dimensions and frame
/// count.
/// </para>
/// </summary>
public readonly struct UiImage : IEquatable<UiImage>
{
    private readonly string? _name;

    private UiImage(string name) => _name = name;

    /// <summary>No picture (the default). Assigning this draws nothing and is not an error.</summary>
    public static UiImage None => default;

    /// <summary>True for the default <see cref="None"/> handle, which names no picture.</summary>
    public bool IsNone => _name is null;

    /// <summary>True when the handle carries a well-formed local asset name (including formats reported <see cref="UiImageStatus.Unsupported"/>).</summary>
    public bool IsValid => _name is not null && UiImageNames.TryParse(_name, out _);

    /// <summary>True when the handle is well-formed and its format is decoded by the overlay (PNG/WebP/PCX/SHP).</summary>
    public bool IsSupported => UiImageNames.TryParse(_name, out var spec) && spec.Format is UiImageFormat.Png or UiImageFormat.Webp or UiImageFormat.Pcx or UiImageFormat.Shp;

    /// <summary>The canonical (ASCII lower-case) asset spec, or the lower-cased text for an invalid handle, or empty for <see cref="None"/>.</summary>
    public string Name => _name ?? string.Empty;

    /// <summary>Format family of the handle; <see cref="UiImageKind.Unknown"/> for <see cref="None"/> and malformed names.</summary>
    public UiImageKind Kind => UiImageNames.TryParse(_name, out var spec) ? spec.PublicKind : UiImageKind.Unknown;

    /// <summary>The selected zero-based SHP frame, or 0 for an invalid handle or a non-SHP format.</summary>
    public int Frame => UiImageNames.TryParse(_name, out var spec) ? spec.Frame : 0;

    /// <summary>The selected SHP palette file name (canonical lower case; <c>cameo.pal</c> by default), or empty for an invalid handle or a non-SHP format.</summary>
    public string Palette => UiImageNames.TryParse(_name, out var spec) ? spec.Palette : string.Empty;

    /// <summary>
    /// Stable 64-bit handle of <see cref="Name"/>: FNV-1a over its ASCII
    /// lower-case bytes, the same value the host's status and info events carry.
    /// </summary>
    public ulong NameHash => UiImageNames.Hash(_name ?? string.Empty);

    /// <summary>
    /// Validates a local asset name and wraps it in a typed opaque handle.
    /// Returns <see cref="UiImageStatus.Invalid"/> for null, empty, too long
    /// or malformed names (path separators, drive/stream prefixes, <c>..</c>,
    /// leading dot, spaces, control/non-ASCII characters, unknown or duplicate
    /// options, a non-<c>.pal</c> palette or a frame index outside 0..65535);
    /// <paramref name="image"/> then still carries the lower-cased text for
    /// diagnostics but <see cref="IsValid"/> is false and the host draws
    /// nothing for it. A well-formed format the overlay does not decode
    /// returns <see cref="UiImageStatus.Unsupported"/> and a handle whose
    /// <see cref="Kind"/> is <see cref="UiImageKind.Unsupported"/>. A supported
    /// name (PNG/APNG/WebP/PCX/SHP) returns <see cref="UiImageStatus.Pending"/>;
    /// query the bound bridge or <see cref="ExtensionUi"/> for the host-reported
    /// status, dimensions and frame count.
    /// </summary>
    public static UiImageStatus TryCreate(string? name, out UiImage image)
    {
        if (name is null)
        {
            image = None;
            return UiImageStatus.Invalid;
        }
        if (!UiImageNames.TryParse(name, out var spec))
        {
            image = new UiImage(name.ToLowerInvariant());
            return UiImageStatus.Invalid;
        }
        image = new UiImage(spec.Canonical);
        return spec.Format == UiImageFormat.Unsupported ? UiImageStatus.Unsupported : UiImageStatus.Pending;
    }

    /// <summary>
    /// Builds a typed handle for <paramref name="file"/> with an SHP frame
    /// index and/or palette. <paramref name="frame"/> must be 0..65535 and
    /// <paramref name="palette"/> null/empty (the default <c>cameo.pal</c>) or
    /// a plain local <c>.pal</c> file name. Options on a non-SHP format are
    /// rejected as <see cref="UiImageStatus.Invalid"/> by the name grammar.
    /// </summary>
    public static UiImageStatus TryCreate(string? file, int frame, string? palette, out UiImage image)
    {
        if (frame < 0 || frame > UiImageNames.MaxFrame)
        {
            image = file is null ? None : new UiImage(file.ToLowerInvariant() + "#frame=" + frame.ToString(System.Globalization.CultureInfo.InvariantCulture));
            return UiImageStatus.Invalid;
        }
        var text = file ?? string.Empty;
        var hasFrame = frame != 0;
        var pal = string.IsNullOrEmpty(palette) ? string.Empty : palette!.ToLowerInvariant();
        var hasPalette = pal.Length != 0 && !string.Equals(pal, UiImageNames.DefaultShpPalette, StringComparison.Ordinal);
        if (hasFrame)
            text += "#frame=" + frame.ToString(System.Globalization.CultureInfo.InvariantCulture);
        if (hasPalette)
            text += (hasFrame ? "&pal=" : "#pal=") + palette;
        return TryCreate(text, out image);
    }

    /// <summary>Non-throwing convenience over <see cref="TryCreate(string?, out UiImage)"/>: false only for a malformed or null name.</summary>
    public static bool TryParse(string? name, out UiImage image) =>
        TryCreate(name, out image) != UiImageStatus.Invalid;

    public bool Equals(UiImage other) => string.Equals(_name, other._name, StringComparison.Ordinal);
    public override bool Equals(object? obj) => obj is UiImage other && Equals(other);
    public override int GetHashCode() => StringComparer.Ordinal.GetHashCode(_name ?? string.Empty);
    public override string ToString() => Name;

    public static bool operator ==(UiImage left, UiImage right) => left.Equals(right);
    public static bool operator !=(UiImage left, UiImage right) => !left.Equals(right);
}

/// <summary>Format family used by <see cref="UiImageNames"/>.</summary>
internal enum UiImageFormat
{
    Invalid = 0,
    Png = 1,
    Webp = 2,
    Pcx = 3,
    Shp = 4,
    Unsupported = 5,
}

/// <summary>A parsed canonical local asset spec.</summary>
internal readonly record struct UiImageSpec(UiImageFormat Format, string Canonical, string File, int Frame, string Palette)
{
    public UiImageKind PublicKind => Format switch
    {
        UiImageFormat.Png => UiImageKind.Png,
        UiImageFormat.Webp => UiImageKind.Webp,
        UiImageFormat.Pcx => UiImageKind.Pcx,
        UiImageFormat.Shp => UiImageKind.Shp,
        UiImageFormat.Unsupported => UiImageKind.Unsupported,
        _ => UiImageKind.Unknown,
    };
}

/// <summary>Name/canonical-spec rules shared by <see cref="UiImage"/>; mirrors the Rust VUI1 <c>parse_image_spec</c>.</summary>
internal static class UiImageNames
{
    public const int MaxLength = 255;
    public const int MaxFrame = 65535;
    public const string DefaultShpPalette = "cameo.pal";

    /// <summary>Parses <paramref name="raw"/> into the canonical spec, exactly as the Rust overlay host does (no further lower-casing of the input).</summary>
    public static bool TryParse(string? raw, out UiImageSpec spec)
    {
        spec = default;
        if (raw is null || raw.Length == 0 || raw.Length > MaxLength)
            return false;
        // ASCII only, lower-cased for canonical comparison. Any non-ASCII or
        // control byte is rejected here.
        var lower = new char[raw.Length];
        for (var i = 0; i < raw.Length; i++)
        {
            var ch = raw[i];
            if (ch >= 'A' && ch <= 'Z')
                lower[i] = (char)(ch + 32);
            else if ((ch >= 'a' && ch <= 'z') || (ch >= '0' && ch <= '9') || ch == '_' || ch == '-' || ch == '.' || ch == '#' || ch == '&' || ch == '=')
                lower[i] = ch;
            else
                return false;
        }
        var text = new string(lower);
        var hash = text.IndexOf('#');
        var basePart = hash < 0 ? text : text[..hash];
        var options = hash < 0 ? null : text[(hash + 1)..];
        if (!IsPlainName(basePart, out var stem, out var extension))
            return false;
        switch (extension)
        {
            case "png":
            case "webp":
            case "pcx":
                if (options != null)
                    return false;
                spec = new UiImageSpec(extension == "png" ? UiImageFormat.Png : extension == "webp" ? UiImageFormat.Webp : UiImageFormat.Pcx, basePart, basePart, 0, string.Empty);
                return true;
            case "shp":
            {
                var frame = 0;
                var palette = DefaultShpPalette;
                var seenFrame = false;
                var seenPalette = false;
                if (options != null)
                {
                    if (options.Length == 0)
                        return false;
                    foreach (var option in options.Split('&'))
                    {
                        var eq = option.IndexOf('=');
                        if (eq <= 0 || eq == option.Length - 1)
                            return false;
                        var key = option[..eq];
                        var value = option[(eq + 1)..];
                        if (key == "frame")
                        {
                            if (seenFrame || value.Length == 0 || value.Length > 5)
                                return false;
                            var parsed = 0;
                            foreach (var digit in value)
                            {
                                if (digit < '0' || digit > '9')
                                    return false;
                                parsed = parsed * 10 + (digit - '0');
                            }
                            if (parsed > MaxFrame)
                                return false;
                            frame = parsed;
                            seenFrame = true;
                        }
                        else if (key == "pal")
                        {
                            if (seenPalette || !IsPlainName(value, out _, out var palExtension) || palExtension != "pal" || value.Length > 255)
                                return false;
                            palette = value;
                            seenPalette = true;
                        }
                        else
                        {
                            return false;
                        }
                    }
                }
                var canonical = basePart;
                if (frame != 0)
                    canonical += "#frame=" + frame.ToString(System.Globalization.CultureInfo.InvariantCulture);
                if (!string.Equals(palette, DefaultShpPalette, StringComparison.Ordinal))
                    canonical += (frame != 0 ? "&pal=" : "#pal=") + palette;
                spec = new UiImageSpec(UiImageFormat.Shp, canonical, basePart, frame, palette);
                return true;
            }
            default:
                // A well-formed plain local file name in another format: a
                // typed handle whose host status is Unsupported. Options are
                // only defined for .shp.
                if (options != null || extension.Length > 16 || !IsAsciiAlphaNumeric(extension))
                    return false;
                spec = new UiImageSpec(UiImageFormat.Unsupported, basePart, basePart, 0, string.Empty);
                return true;
        }
    }

    private static bool IsPlainName(string name, out string stem, out string extension)
    {
        stem = string.Empty;
        extension = string.Empty;
        if (name.Length == 0 || name.Length > MaxLength || name[0] == '.' || name.Contains("..", StringComparison.Ordinal))
            return false;
        foreach (var ch in name)
        {
            if ((ch >= 'a' && ch <= 'z') || (ch >= '0' && ch <= '9') || ch == '_' || ch == '-' || ch == '.')
                continue;
            return false;
        }
        var dot = name.LastIndexOf('.');
        if (dot <= 0 || dot == name.Length - 1)
            return false;
        stem = name[..dot];
        extension = name[(dot + 1)..];
        return IsAsciiAlphaNumeric(extension);
    }

    private static bool IsAsciiAlphaNumeric(string text)
    {
        if (text.Length == 0)
            return false;
        foreach (var ch in text)
        {
            if (!((ch >= 'a' && ch <= 'z') || (ch >= '0' && ch <= '9')))
                return false;
        }
        return true;
    }

    public static ulong Hash(string normalizedName)
    {
        var hash = 0xcbf29ce484222325UL;
        foreach (var value in System.Text.Encoding.UTF8.GetBytes(normalizedName))
        {
            hash ^= value;
            hash *= 0x00000100000001b3UL;
        }
        return hash;
    }
}

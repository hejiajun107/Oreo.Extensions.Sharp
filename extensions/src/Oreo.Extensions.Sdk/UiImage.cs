using System;

namespace Oreo.Extensions;

/// <summary>
/// Resolution status of a generic local picture for the managed overlay
/// (<see cref="UiImage"/>). Numeric values are the wire codes of the
/// <see cref="UiEventKind.ImageStatus"/> client event.
/// <para>
/// A name is first validated locally by <see cref="UiImage.TryCreate"/>:
/// malformed or unsupported names are <see cref="Invalid"/> at once and are
/// never resolved by the host. Valid names start <see cref="Pending"/>; the
/// host then reports <see cref="Ready"/> (decoded into its local picture
/// atlas and drawn), <see cref="Missing"/> (no local asset answers the name)
/// or <see cref="Failed"/> (found but undecodable or too large). A
/// <see cref="Pending"/> or non-ready picture simply draws nothing — the
/// overlay stays usable. Statuses are per overlay generation: after a reset,
/// viewport/owner change or a new match the same handle is <see cref="Pending"/>
/// until the new tree names it again.
/// </para>
/// </summary>
public enum UiImageStatus
{
    /// <summary>Not a plain local picture file name (path syntax, other format, empty or too long).</summary>
    Invalid = 0,

    /// <summary>Valid local name awaiting the host's resolution pass.</summary>
    Pending = 1,

    /// <summary>No local mod or installation picture answers the name.</summary>
    Missing = 2,

    /// <summary>A local picture was found but could not be decoded or placed.</summary>
    Failed = 3,

    /// <summary>The host generation's picture-name budget is exhausted.</summary>
    Limit = 4,

    /// <summary>Decoded and in the host's picture atlas; an Image node naming it draws.</summary>
    Ready = 5,
}

/// <summary>
/// Opaque handle to one generic local picture: a PNG, APNG or WebP file the
/// overlay host resolves from local assets only (the active mod's files
/// first, then the installation's — the same lookup and atlas the client
/// modules' <c>Art=</c> uses). Create one with <see cref="TryCreate"/> and
/// assign it to <see cref="UiNode.Image"/>; the node's rect is the
/// destination and <see cref="UiNode.SourceRect"/>/<see cref="UiNode.Tint"/>
/// select a sub-rectangle and multiply colour/opacity.
/// <para>
/// Only plain relative file names of ASCII letters, digits, <c>_</c>,
/// <c>-</c> and <c>.</c> ending in <c>.png</c> or <c>.webp</c> are accepted
/// (at most 255 bytes, no leading dot, no <c>..</c>, no directory separator,
/// drive, stream or whitespace): a pack cannot name a path or a non-picture
/// asset. Lookup is case-insensitive; two handles over the same name compare
/// equal. The handle is a plain immutable value; it never owns a GPU
/// resource, and the host cache is tied to the match's overlay generation and
/// unloaded with it.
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

    /// <summary>True when the handle names a syntactically valid local picture (not <see cref="Invalid"/>).</summary>
    public bool IsValid => _name is not null && UiImageNames.Validate(_name);

    /// <summary>The normalized (ASCII lower-case) picture file name, or empty for <see cref="None"/>.</summary>
    public string Name => _name ?? string.Empty;

    /// <summary>
    /// Stable 64-bit handle of <see cref="Name"/>: FNV-1a over its ASCII
    /// lower-case bytes, the same value the host's status events carry.
    /// </summary>
    public ulong NameHash => UiImageNames.Hash(_name ?? string.Empty);

    /// <summary>
    /// Validates a local picture name and wraps it in an opaque handle.
    /// Returns <see cref="UiImageStatus.Invalid"/> for null, empty, too long
    /// or non-plain names (path separators, drive/stream prefixes, <c>..</c>,
    /// leading dot, spaces, control/non-ASCII characters, extensions other
    /// than <c>.png</c>/<c>.webp</c>); <paramref name="image"/> then still
    /// carries the text for diagnostics but <see cref="IsValid"/> is false
    /// and the host draws nothing for it. A valid name returns
    /// <see cref="UiImageStatus.Pending"/>; query the bound bridge with
    /// <see cref="UiBridge.GetImageStatus"/> for the host-reported status.
    /// </summary>
    public static UiImageStatus TryCreate(string? name, out UiImage image)
    {
        if (name is null)
        {
            image = None;
            return UiImageStatus.Invalid;
        }
        var normalized = UiImageNames.Normalize(name);
        image = new UiImage(normalized);
        return UiImageNames.Validate(normalized) ? UiImageStatus.Pending : UiImageStatus.Invalid;
    }

    /// <summary>Non-throwing convenience over <see cref="TryCreate"/>.</summary>
    public static bool TryParse(string? name, out UiImage image) =>
        TryCreate(name, out image) != UiImageStatus.Invalid;

    public bool Equals(UiImage other) => string.Equals(_name, other._name, StringComparison.Ordinal);
    public override bool Equals(object? obj) => obj is UiImage other && Equals(other);
    public override int GetHashCode() => StringComparer.Ordinal.GetHashCode(_name ?? string.Empty);
    public override string ToString() => Name;

    public static bool operator ==(UiImage left, UiImage right) => left.Equals(right);
    public static bool operator !=(UiImage left, UiImage right) => !left.Equals(right);
}

/// <summary>Name rules shared by <see cref="UiImage"/>.</summary>
internal static class UiImageNames
{
    public static string Normalize(string name) => name.ToLowerInvariant();

    public static bool Validate(string name)
    {
        if (name.Length == 0 || name.Length > 255)
            return false;
        if (name[0] == '.' || name.Contains("..", StringComparison.Ordinal))
            return false;
        var dot = name.LastIndexOf('.');
        if (dot <= 0 || dot == name.Length - 1)
            return false;
        var extension = name.AsSpan(dot + 1);
        if (!extension.Equals("png".AsSpan(), StringComparison.Ordinal) &&
            !extension.Equals("webp".AsSpan(), StringComparison.Ordinal))
            return false;
        foreach (var ch in name)
        {
            if ((ch >= 'a' && ch <= 'z') || (ch >= '0' && ch <= '9') || ch == '_' || ch == '-' || ch == '.')
                continue;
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

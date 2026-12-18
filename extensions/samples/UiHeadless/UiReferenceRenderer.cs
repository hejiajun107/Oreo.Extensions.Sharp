using System;
using System.Collections.Generic;
using System.Text;
using Oreo.Extensions;

namespace Oreo.UiHeadless;

/// <summary>
/// Deterministic software preview for host <see cref="UiPaintCommand"/> lists.
/// It exists only so headless tests can turn a draw list into pixels and
/// compare hashes; it is not an Oreo renderer and has no GPU dependency. The
/// bitmap font is the same limited 5x7 glyph set as the frozen
/// UiSoftwareRenderer prototype (unknown characters advance blank). Text
/// layout uses Int64 arithmetic and clips glyphs to viewport ∩ clip, so
/// arbitrary Int32 paint rects (including Int32.MinValue/MaxValue extents)
/// never wrap or write outside the RGB buffer; extreme rects simply place
/// their glyphs outside the clipped area and draw nothing.
/// </summary>
internal static class UiReferenceRenderer
{
    private const int Scale = 2;
    private const int Advance = 6 * Scale;
    private const int MaxDimension = 8192;

    private static readonly Dictionary<char, string[]> Glyphs = new()
    {
        [' '] = new[] { "00000", "00000", "00000", "00000", "00000", "00000", "00000" },
        ['S'] = new[] { "01111", "10000", "10000", "01110", "00001", "00001", "11110" },
        ['H'] = new[] { "10001", "10001", "10001", "11111", "10001", "10001", "10001" },
        ['I'] = new[] { "11111", "00100", "00100", "00100", "00100", "00100", "11111" },
        ['E'] = new[] { "11111", "10000", "10000", "11110", "10000", "10000", "11111" },
        ['L'] = new[] { "10000", "10000", "10000", "10000", "10000", "10000", "11111" },
        ['D'] = new[] { "11110", "10001", "10001", "10001", "10001", "10001", "11110" },
        ['T'] = new[] { "11111", "00100", "00100", "00100", "00100", "00100", "00100" },
        ['O'] = new[] { "01110", "10001", "10001", "10001", "10001", "10001", "01110" },
        ['G'] = new[] { "01110", "10001", "10000", "10111", "10001", "10001", "01110" },
        ['0'] = new[] { "01110", "10001", "10011", "10101", "11001", "10001", "01110" },
        ['1'] = new[] { "00100", "01100", "00100", "00100", "00100", "00100", "01110" },
        ['2'] = new[] { "01110", "10001", "00001", "00010", "00100", "01000", "11111" },
        ['3'] = new[] { "11110", "00001", "00001", "01110", "00001", "00001", "11110" },
        ['4'] = new[] { "00010", "00110", "01010", "10010", "11111", "00010", "00010" },
        ['5'] = new[] { "11111", "10000", "10000", "11110", "00001", "00001", "11110" },
        ['6'] = new[] { "01110", "10000", "10000", "11110", "10001", "10001", "01110" },
        ['7'] = new[] { "11111", "00001", "00010", "00100", "01000", "01000", "01000" },
        ['8'] = new[] { "01110", "10001", "10001", "01110", "10001", "10001", "01110" },
        ['9'] = new[] { "01110", "10001", "10001", "01111", "00001", "00001", "01110" },
    };

    /// <summary>Renders a draw list to a binary P6 PPM (RGB8, dark viewport clear).</summary>
    public static byte[] RenderPpm(UiPaintFrame frame, int width, int height, UiReferenceTheme theme)
    {
        var rgb = RenderRgb(frame, width, height, theme);
        var header = Encoding.ASCII.GetBytes($"P6\n{width} {height}\n255\n");
        var output = new byte[header.Length + rgb.Length];
        Buffer.BlockCopy(header, 0, output, 0, header.Length);
        Buffer.BlockCopy(rgb, 0, output, header.Length, rgb.Length);
        return output;
    }

    /// <summary>Renders a draw list to tightly packed RGB8 pixels (width * height * 3).</summary>
    public static byte[] RenderRgb(UiPaintFrame frame, int width, int height, UiReferenceTheme theme)
    {
        ArgumentNullException.ThrowIfNull(frame);
        ArgumentNullException.ThrowIfNull(theme);
        if (width <= 0 || width > MaxDimension)
            throw new ArgumentOutOfRangeException(nameof(width), width, $"width must be in 1..{MaxDimension}");
        if (height <= 0 || height > MaxDimension)
            throw new ArgumentOutOfRangeException(nameof(height), height, $"height must be in 1..{MaxDimension}");

        var pixels = new byte[checked(width * height * 3)];
        var clear = theme.ViewportClear;
        for (var offset = 0; offset < pixels.Length; offset += 3)
        {
            pixels[offset] = clear.R;
            pixels[offset + 1] = clear.G;
            pixels[offset + 2] = clear.B;
        }

        var viewport = new UiPixelRect(0, 0, width, height);
        foreach (var command in frame.Commands)
        {
            var area = viewport;
            if (command.Clip is { } clip)
                area = area.Intersect(clip);
            if (area.Width <= 0 || area.Height <= 0)
                continue;
            switch (command.Kind)
            {
                case UiPaintOpKind.Fill:
                    FillRect(pixels, width, command.Rect, command.Color, area);
                    break;
                case UiPaintOpKind.Image:
                    // The preview cannot resolve Oreo art assets; paint the
                    // command colour as a flat placeholder tint instead.
                    FillRect(pixels, width, command.Rect, command.Color, area);
                    break;
                case UiPaintOpKind.Text:
                    DrawText(pixels, width, command.Rect, command.Text, command.Color, command.Align, area);
                    break;
                case UiPaintOpKind.External:
                    // A host surface (map, video) has no headless equivalent.
                    break;
                default:
                    throw new InvalidOperationException($"unsupported paint op {command.Kind}");
            }
        }
        return pixels;
    }

    private static void FillRect(byte[] pixels, int width, UiPixelRect rect, UiColor color, UiPixelRect area)
    {
        if (color.A == 0)
            return;
        var x0 = Math.Max(area.X, rect.X);
        var y0 = Math.Max(area.Y, rect.Y);
        var x1 = Math.Min((long)area.X + area.Width, (long)rect.X + rect.Width);
        var y1 = Math.Min((long)area.Y + area.Height, (long)rect.Y + rect.Height);
        for (var y = y0; y < y1; y++)
        {
            for (var x = x0; x < x1; x++)
                Blend(pixels, (y * width + x) * 3, color);
        }
    }

    /// <summary>
    /// Draws bitmap text clipped to <paramref name="area"/> (already
    /// viewport ∩ clip). Widths, offsets and glyph positions are computed in
    /// <see cref="long"/>: paint rects arrive from the wire as arbitrary Int32
    /// values, so centering or right-aligning on extreme widths must not wrap
    /// (which could move glyphs to unintended visible positions). Glyphs whose
    /// computed position falls outside the clipped area are skipped; normal
    /// rects inside the viewport keep byte-identical pixels.
    /// </summary>
    private static void DrawText(byte[] pixels, int width, UiPixelRect rect, string? text, UiColor color, int align, UiPixelRect area)
    {
        if (string.IsNullOrEmpty(text) || color.A == 0)
            return;
        var textWidth = (long)text.Length * Advance - Scale;
        var startX = align switch
        {
            1 => (long)rect.X + ((long)rect.Width - textWidth) / 2,
            2 => (long)rect.X + rect.Width - textWidth,
            _ => (long)rect.X,
        };
        var startY = (long)rect.Y + 4;
        var areaRight = (long)area.X + area.Width;
        var areaBottom = (long)area.Y + area.Height;
        var x = startX;
        foreach (var raw in text)
        {
            if (Glyphs.TryGetValue(char.ToUpperInvariant(raw), out var rows))
            {
                for (var row = 0; row < rows.Length; row++)
                {
                    for (var col = 0; col < 5; col++)
                    {
                        if (rows[row][col] != '1')
                            continue;
                        for (var sy = 0; sy < Scale; sy++)
                        {
                            for (var sx = 0; sx < Scale; sx++)
                            {
                                var px = x + col * Scale + sx;
                                var py = startY + row * Scale + sy;
                                if (px < area.X || py < area.Y || px >= areaRight || py >= areaBottom)
                                    continue;
                                // px/py passed the clip bounds (inside the viewport).
                                Blend(pixels, ((int)py * width + (int)px) * 3, color);
                            }
                        }
                    }
                }
            }
            x += Advance;
        }
    }

    private static void Blend(byte[] pixels, int offset, UiColor color)
    {
        if (color.A == 255)
        {
            pixels[offset] = color.R;
            pixels[offset + 1] = color.G;
            pixels[offset + 2] = color.B;
            return;
        }
        var inverse = 255 - color.A;
        pixels[offset] = (byte)((color.R * color.A + pixels[offset] * inverse + 127) / 255);
        pixels[offset + 1] = (byte)((color.G * color.A + pixels[offset + 1] * inverse + 127) / 255);
        pixels[offset + 2] = (byte)((color.B * color.A + pixels[offset + 2] * inverse + 127) / 255);
    }
}

using System;
using System.Collections.Generic;
using System.Text;

namespace Oreo.Extensions;

/// <summary>
/// Minimal software preview of <see cref="UiDrawList"/> commands to a PPM image.
/// This is a prototype path for M3: it proves the batch draw commands carry
/// enough data to rasterize without touching Oreo's GPU renderer.
/// </summary>
public static class UiSoftwareRenderer
{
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

    public static byte[] RenderPpm(UiNode root, int width, int height, UiStateTemplate? template = null)
    {
        ArgumentNullException.ThrowIfNull(root);
        var list = new UiDrawList();
        UiRenderer.Build(root, list, template);
        return RenderCommandsPpm(list, width, height);
    }

    public static byte[] RenderCommandsPpm(UiDrawList list, int width, int height)
    {
        ArgumentNullException.ThrowIfNull(list);
        var pixels = new byte[width * height * 3];
        // Clear to a dark blue-grey.
        for (var i = 0; i < pixels.Length; i += 3)
        {
            pixels[i] = 18;
            pixels[i + 1] = 24;
            pixels[i + 2] = 34;
        }
        foreach (var command in list.BuildBatch())
        {
            switch (command.Kind)
            {
                case UiDrawKind.Rect:
                    FillRect(pixels, width, height, command.Rect, command.Color);
                    break;
                case UiDrawKind.Sprite:
                    FillRect(pixels, width, height, command.Rect, command.Color);
                    break;
                case UiDrawKind.Text:
                    DrawText(pixels, width, height, command.Rect.X, command.Rect.Y + 4, command.Text, command.Color);
                    break;
            }
        }
        var header = Encoding.ASCII.GetBytes($"P6\n{width} {height}\n255\n");
        var output = new byte[header.Length + pixels.Length];
        Buffer.BlockCopy(header, 0, output, 0, header.Length);
        Buffer.BlockCopy(pixels, 0, output, header.Length, pixels.Length);
        return output;
    }

    private static void FillRect(byte[] pixels, int width, int height, UiRect rect, UiColor color)
    {
        var x0 = Math.Clamp((int)MathF.Floor(rect.X), 0, width);
        var y0 = Math.Clamp((int)MathF.Floor(rect.Y), 0, height);
        var x1 = Math.Clamp((int)MathF.Ceiling(rect.X + rect.Width), 0, width);
        var y1 = Math.Clamp((int)MathF.Ceiling(rect.Y + rect.Height), 0, height);
        for (var y = y0; y < y1; y++)
        {
            for (var x = x0; x < x1; x++)
            {
                var offset = (y * width + x) * 3;
                pixels[offset] = color.R;
                pixels[offset + 1] = color.G;
                pixels[offset + 2] = color.B;
            }
        }
    }

    private static void DrawText(byte[] pixels, int width, int height, float startX, float startY, string? text, UiColor color)
    {
        if (string.IsNullOrEmpty(text)) return;
        var x = (int)startX;
        var y = (int)startY;
        const int scale = 2;
        foreach (var raw in text)
        {
            var ch = char.ToUpperInvariant(raw);
            if (Glyphs.TryGetValue(ch, out var rows))
            {
                for (var row = 0; row < rows.Length; row++)
                {
                    for (var col = 0; col < 5; col++)
                    {
                        if (rows[row][col] != '1') continue;
                        for (var sy = 0; sy < scale; sy++)
                        {
                            for (var sx = 0; sx < scale; sx++)
                            {
                                var px = x + col * scale + sx;
                                var py = y + row * scale + sy;
                                if (px < 0 || py < 0 || px >= width || py >= height) continue;
                                var offset = (py * width + px) * 3;
                                pixels[offset] = color.R;
                                pixels[offset + 1] = color.G;
                                pixels[offset + 2] = color.B;
                            }
                        }
                    }
                }
            }
            x += 6 * scale;
        }
    }
}

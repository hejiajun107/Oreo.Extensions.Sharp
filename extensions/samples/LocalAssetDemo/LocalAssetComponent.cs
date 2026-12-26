using System;
using System.Collections.Generic;
using System.Globalization;
using Oreo.Extensions;

namespace LocalAssetDemo;

/// <summary>
/// Generic C4 local-asset demo: a pure FrameEnd component (no simulation
/// state, reads, writes or save fields) that pumps the guarded overlay facade
/// and shows typed local assets resolved by the host:
/// <list type="bullet">
/// <item><description>a PNG picture stored in the active mod folder (<c>probe.png</c>), drawn 1:1 with known coloured quadrants;</description></item>
/// <item><description>real retail PCX files (candidates; whichever resolve draw), decoded with their embedded palettes and colour-keyed transparent;</description></item>
/// <item><description>real retail SHP(TS) files (candidates; whichever resolve draw), one frame over the full canvas with <c>cameo.pal</c> by default and an explicit palette/frame for recoloured examples.</description></item>
/// </list>
/// It logs one <c>[LOCAL-ASSET]</c> line per asset when its host-reported
/// status or decoded dimensions/frames change. Both the overlay nodes and the
/// log are observations of public generic SDK APIs only; nothing here names a
/// game rule, a Mars type or a private asset path.
/// </summary>
[OreoExtension(Id = "demo.local.asset", Version = "1.0.0", Schema = 1)]
[OreoHookBinding(OreoAbi.HookFrameEnd)]
[OreoGlobal(OreoAbi.HookFrameEnd)]
public partial class LocalAssetComponent : OreoExtensionBase
{
    public const string PngName = "probe.png";
    public const string UnsupportedName = "probe.vxl";
    public const string MissingName = "missing_probe_asset.png";

    // Real retail asset candidates. Missing ones simply report Missing and
    // draw nothing; the demo stays useful on installations with other art.
    public static readonly string[] PcxNames =
    {
        "wolhost.pcx", "wolacpt.pcx", "bde_li30.pcx", "bde_mi30.pcx", "gdnarrowp.pcx",
        "uparrowp.pcx", "dnarrowp.pcx", "wolpriv.pcx", "wolclan.pcx", "woloper.pcx",
        "wolrslkob.pcx", "wolvoice.pcx",
    };

    public static readonly string[] ShpNames =
    {
        "darken.shp", "repair.shp", "sell.shp",
        "place.shp#frame=10&pal=palette.pal",
        "pipbrd.shp#frame=1&pal=palette.pal",
        "wrench.shp#frame=3&pal=mousepal.pal",
        "pips2.shp#frame=5&pal=palette.pal",
        "bombcurs.shp#frame=6&pal=mousepal.pal",
    };

    public const int PngX = 120, PngY = 140, PngWidth = 128, PngHeight = 96;
    public const int TintedX = 268, TintedY = 140;
    public const int PcxRowX = 100, PcxRowY = 280, PcxCellWidth = 96, PcxCellHeight = 64, PcxGap = 16;
    public const int ShpRowX = 100, ShpRowY = 390, ShpCellWidth = 128, ShpCellHeight = 96, ShpGap = 16;

    private sealed class Entry
    {
        public string Name = string.Empty;
        public UiImage Image;
        public string Last = string.Empty;
    }

    private ExtensionContext? _context;
    private readonly List<Entry> _entries = new();
    private bool _built;
    private string _lastPump = string.Empty;

    private static string F(long value) => value.ToString(CultureInfo.InvariantCulture);

    private void Add(List<Entry> entries, UiImageStatus create, UiImage image, string label)
    {
        entries.Add(new Entry { Name = label + "=" + image.Name + " (create=" + create + ")", Image = image });
    }

    public override void OnRegister(ExtensionContext context)
    {
        _context = context;
        try { context.Log("[LOCAL-ASSET] register component=demo.local.asset version=1.0.0 schema=1 hook=frameend"); } catch { }
    }

    public override void OnFrame(long frame)
    {
        var context = _context;
        if (context == null) return;
        var ui = context.Ui;
        var ready = ui.Pump(BuildRoot);
        var generation = ui.Generation;
        var pump = "ready=" + (ready ? "1" : "0") + " status=" + (int)ui.LastStatus + " gen=" + generation;
        if (!string.Equals(pump, _lastPump, StringComparison.Ordinal))
        {
            _lastPump = pump;
            try { context.Log("[LOCAL-ASSET] pump " + pump + " frame=" + F(frame)); } catch { }
        }
        if (!ready || _entries.Count == 0) return;
        foreach (var entry in _entries)
        {
            var status = ui.TryGetImageInfo(entry.Image, out var info) ? info.Status : UiImageStatus.Invalid;
            var text = "name=" + entry.Name + " status=" + status +
                " width=" + F(info.Width) + " height=" + F(info.Height) + " frames=" + F(info.Frames) +
                " found=" + (info.Found ? "1" : "0") + " gen=" + F(generation) + " frame=" + F(frame);
            if (!string.Equals(text, entry.Last, StringComparison.Ordinal))
            {
                entry.Last = text;
                try { context.Log("[LOCAL-ASSET] asset " + text); } catch { }
            }
        }
    }

    private UiNode BuildRoot()
    {
        if (_built && _root != null) return _root;
        _built = true;
        _entries.Clear();
        var root = new UiNode("assets.root", new UiRect(0, 0, 2560, 1440));

        // A real PNG picture from the active mod folder, drawn 1:1 into a
        // 128x96 destination. Its quadrants are pure red/green/blue/yellow.
        UiImage.TryCreate(PngName, out var png);
        Add(_entries, UiImageStatus.Pending, png, "png");
        root.Add(new UiNode("assets.png", new UiRect(PngX, PngY, PngWidth, PngHeight)) { Image = png });

        // The same PNG under a packed RGBA tint (red multiplied by 50%, alpha 255).
        Add(_entries, UiImageStatus.Pending, png, "png-tinted");
        root.Add(new UiNode("assets.png.tinted", new UiRect(TintedX, TintedY, PngWidth, PngHeight))
        {
            Image = png,
            Tint = new UiColor(255, 128, 128, 255),
        });

        // PCX candidates, each in its own cell of the second row.
        for (var i = 0; i < PcxNames.Length; i++)
        {
            UiImage.TryCreate(PcxNames[i], out var image);
            Add(_entries, UiImageStatus.Pending, image, "pcx");
            var x = PcxRowX + i * (PcxCellWidth + PcxGap);
            root.Add(new UiNode("assets.pcx." + i.ToString(CultureInfo.InvariantCulture), new UiRect(x, PcxRowY, PcxCellWidth, PcxCellHeight)) { Image = image });
        }

        // SHP candidates (default cameo.pal and explicit frame/palette specs).
        for (var i = 0; i < ShpNames.Length; i++)
        {
            UiImage.TryCreate(ShpNames[i], out var image);
            Add(_entries, UiImageStatus.Pending, image, "shp");
            var x = ShpRowX + i * (ShpCellWidth + ShpGap);
            root.Add(new UiNode("assets.shp." + i.ToString(CultureInfo.InvariantCulture), new UiRect(x, ShpRowY, ShpCellWidth, ShpCellHeight)) { Image = image });
        }

        // A well-formed but unsupported asset format: typed Unsupported, never read or drawn.
        UiImage.TryCreate(UnsupportedName, out var unsupported);
        Add(_entries, UiImageStatus.Unsupported, unsupported, "unsupported");
        root.Add(new UiNode("assets.unsupported", new UiRect(120, 520, 64, 64)) { Image = unsupported });

        // A valid name with no local file: Missing, draws nothing.
        UiImage.TryCreate(MissingName, out var missing);
        Add(_entries, UiImageStatus.Pending, missing, "missing");
        root.Add(new UiNode("assets.missing", new UiRect(220, 520, 64, 64)) { Image = missing });

        _root = root;
        return root;
    }

    private UiNode? _root;
}

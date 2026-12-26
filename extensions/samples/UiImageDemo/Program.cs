using System;
using System.Collections.Generic;
using Oreo.Extensions;

namespace UiImageDemo;

/// <summary>
/// Targeted C4 checks for the SDK side of the generic local picture
/// primitive: <see cref="UiImage"/> handle validation/identity,
/// <see cref="UiNode.Image"/>/<see cref="UiNode.SourceRect"/>/<see cref="UiNode.Tint"/>
/// through <see cref="UiBridge"/>, the additive VUI1 wire properties
/// (<see cref="UiProp.Art"/>, <c>Source*</c>, <see cref="UiProp.Tint"/>) and
/// host <see cref="UiEventKind.ImageStatus"/> reporting. Runs with plain
/// dotnet: no GPU, window, Oreo process or native host. The real engine-side
/// host/render proof lives in Oreo's <c>app::ext_ui</c> tests.
/// </summary>
internal static class Program
{
    private static int _passed;
    private static readonly List<string> Failures = new();

    private static void Check(string name, bool ok, string? detail = null)
    {
        if (ok)
        {
            _passed++;
            return;
        }
        Failures.Add(detail is null ? name : name + ": " + detail);
    }

    private static int Main()
    {
        HandleTests();
        AssetHandleTests();
        GoldenShapeTests();
        SubmitAndWireTests();
        DiffAndLifecycleTests();
        StatusTests();
        Console.WriteLine($"ui-image-demo: passed={_passed} failed={Failures.Count}");
        foreach (var failure in Failures)
            Console.WriteLine("FAIL " + failure);
        return Failures.Count == 0 ? 0 : 1;
    }

    // ------------------------------------------------------------- handles

    private static void HandleTests()
    {
        foreach (var name in new[] { "panel.png", "PANEL.PNG", "hud_icon-2.webp", "a.b.png", new string('a', 251) + ".png" })
        {
            var status = UiImage.TryCreate(name, out var image);
            Check($"handle/{name}:valid", status == UiImageStatus.Pending && image.IsValid && !image.IsNone, $"status={status}");
        }
        Check("handle/none", UiImage.None.IsNone && !UiImage.None.IsValid && UiImage.None.Name.Length == 0 && UiImage.None.NameHash != 0);
        Check("handle/normalized", UiImage.TryCreate("Panel.PNG", out var upper) == UiImageStatus.Pending && upper.Name == "panel.png", upper.Name);
        UiImage.TryCreate("panel.png", out var lower);
        Check("handle/equality", upper == lower && upper.GetHashCode() == lower.GetHashCode() && upper.NameHash == lower.NameHash);
        Check("handle/names-pojo", string.Equals(upper.ToString(), "panel.png", StringComparison.Ordinal));
        Check("handle/parse", UiImage.TryParse("icon.webp", out var parsed) && parsed.IsValid && !UiImage.TryParse("../icon.webp", out _));

        // FNV-1a 64-bit of "a" (the ASCII name hash the host uses) is a known vector.
        UiImage.TryCreate("a", out var shortInvalid);
        Check("handle/fnv-vector", shortInvalid.NameHash == 0xaf63dc4c8601ec8cUL, $"0x{shortInvalid.NameHash:x16}");
        Check("handle/invalid-keeps-name", shortInvalid.Name == "a" && !shortInvalid.IsNone && !shortInvalid.IsValid);

        string?[] invalid =
        {
            null, "", ".png", ".hidden.png", "a..b.png", "a/b.png", "a\\b.png", "C:panel.png",
            "\\\\server\\x.png", "a b.png", "pañel.png",
            "panel", "png", "panel.png ", "a//b.png", "a\0b.png",
            new string('a', 252) + ".png",
        };
        foreach (var name in invalid)
        {
            var status = UiImage.TryCreate(name, out var image);
            var expectedNone = name is null;
            Check($"handle/invalid:{name ?? "<null>"}", status == UiImageStatus.Invalid && !image.IsValid && image.IsNone == expectedNone,
                $"status={status} name={image.Name}");
        }
        Check("handle/null-is-none", !UiImage.TryParse(null, out _));
    }

    // ------------------------------------------- typed PCX/SHP/cameo assets

    private static void AssetHandleTests()
    {
        // Supported game formats are valid typed handles that start Pending;
        // SHP options are canonicalized (lower case, frame before pal, defaults omitted).
        Check("asset/pcx-pending", UiImage.TryCreate("Cameo.PCX", out var pcx) == UiImageStatus.Pending && pcx.Kind == UiImageKind.Pcx && pcx.IsSupported && pcx.IsValid && pcx.Name == "cameo.pcx" && pcx.Frame == 0 && pcx.Palette.Length == 0);
        Check("asset/shp-defaults", UiImage.TryCreate("UNITICON.SHP", out var shp) == UiImageStatus.Pending && shp.Kind == UiImageKind.Shp && shp.IsSupported && shp.Name == "uniticon.shp" && shp.Frame == 0 && shp.Palette == "cameo.pal");
        Check("asset/shp-defaults-omitted", UiImage.TryCreate("uniticon.shp#frame=0&pal=cameo.pal", out var sameShp) == UiImageStatus.Pending && sameShp == shp && sameShp.Name == "uniticon.shp");
        Check("asset/shp-frame", UiImage.TryCreate("UNITICON.SHP#Frame=2", out var frame2) == UiImageStatus.Pending && frame2.Name == "uniticon.shp#frame=2" && frame2.Frame == 2 && frame2.Palette == "cameo.pal");
        Check("asset/shp-palette", UiImage.TryCreate("uniticon.shp#pal=UNITTeM.PAL", out var pal) == UiImageStatus.Pending && pal.Name == "uniticon.shp#pal=unittem.pal" && pal.Palette == "unittem.pal");
        UiImage.TryCreate("uniticon.shp#frame=3&pal=unittem.pal", out var reorderedExpected);
        Check("asset/shp-reordered", UiImage.TryCreate("UNITICON.SHP#PAL=UNITTeM.PAL&FRAME=3", out var reordered) == UiImageStatus.Pending && reordered.Name == "uniticon.shp#frame=3&pal=unittem.pal" && reordered == reorderedExpected);
        UiImage.TryCreate("uniticon.shp#frame=2&pal=unittem.pal", out var rebuiltExpected);
        Check("asset/shp-overload", UiImage.TryCreate("UNITICON.SHP", 2, "UNITTeM.PAL", out var rebuilt) == UiImageStatus.Pending && rebuilt == rebuiltExpected && rebuilt.Kind == UiImageKind.Shp);
        Check("asset/shp-overload-default-pal", UiImage.TryCreate("uniticon.shp", 2, null, out var rebuiltDefault) == UiImageStatus.Pending && rebuiltDefault.Name == "uniticon.shp#frame=2");
        Check("asset/shp-overload-pal-only", UiImage.TryCreate("uniticon.shp", 0, "unittem.pal", out var rebuiltPal) == UiImageStatus.Pending && rebuiltPal.Name == "uniticon.shp#pal=unittem.pal");
        UiImage.TryCreate("uniticon.shp#frame=2&pal=unittem.pal", out var longHandle);
        Check("asset/shp-hash-covers-options", longHandle.NameHash != shp.NameHash && longHandle.NameHash == Fnv("uniticon.shp#frame=2&pal=unittem.pal"));

        // Well-formed file names of undecoded formats are typed Unsupported handles.
        foreach (var name in new[] { "panel.apng", "thing.vxl", "thing.tmp", "panel.png.exe", "thing.bmp" })
        {
            var status = UiImage.TryCreate(name, out var unsupported);
            Check($"asset/unsupported:{name}", status == UiImageStatus.Unsupported && unsupported.IsValid && !unsupported.IsSupported && unsupported.Kind == UiImageKind.Unsupported && unsupported.Name == name && unsupported.NameHash == Fnv(name), $"status={status} name={unsupported.Name}");
        }

        // Options and malformed SHP/palette syntax are rejected locally as Invalid.
        string[] badOptions =
        {
            "uniticon.shp#", "uniticon.shp#frame=", "uniticon.shp#frame=-1", "uniticon.shp#frame=65536", "uniticon.shp#frame=1x",
            "uniticon.shp#frame=0&frame=1", "uniticon.shp#pal=cameo.txt", "uniticon.shp#pal=../x.pal", "uniticon.shp#pal=.hidden.pal",
            "uniticon.shp#foo=1", "uniticon.shp#frame=1&", "uniticon.shp#frame=1&&pal=cameo.pal", "uniticon.shp##frame=1",
            "icon.png#frame=1", "icon.webp#pal=cameo.pal", "cameo.pcx#pal=cameo.pal", "thing.vxl#frame=1",
        };
        foreach (var name in badOptions)
        {
            var status = UiImage.TryCreate(name, out var badOption);
            Check($"asset/invalid-option:{name}", status == UiImageStatus.Invalid && !badOption.IsValid && badOption.Kind == UiImageKind.Unknown, $"status={status}");
        }
        Check("asset/invalid-frame-overload", UiImage.TryCreate("uniticon.shp", -1, null, out var badFrame) == UiImageStatus.Invalid && !badFrame.IsValid);
        Check("asset/invalid-frame-overload-high", UiImage.TryCreate("uniticon.shp", 70000, null, out _) == UiImageStatus.Invalid);
        Check("asset/max-frame", UiImage.TryCreate("uniticon.shp#frame=65535", out var maxFrame) == UiImageStatus.Pending && maxFrame.Frame == 65535);
        Check("asset/path-never-valid", UiImage.TryCreate("../cameo.shp", out var traversal) == UiImageStatus.Invalid && !traversal.IsValid && traversal.Kind == UiImageKind.Unknown);
    }

    private static ulong Fnv(string text)
    {
        var hash = 0xcbf29ce484222325UL;
        foreach (var value in System.Text.Encoding.UTF8.GetBytes(text))
        {
            hash ^= value;
            hash *= 0x00000100000001b3UL;
        }
        return hash;
    }

    // ------------------------------------- non-image frames stay unchanged

    private static void GoldenShapeTests()
    {
        var root = new UiNode("panel", new UiRect(0, 0, 240, 120));
        root.Add(new UiNode("title", new UiRect(10, 10, 100, 18), "Hello"));
        root.Add(new UiNode("toggle", new UiRect(10, 40, 80, 24), "Go") { Interactive = true, Focusable = true });
        var bridge = new UiBridge(root);
        var frame = bridge.Sync();
        var creates = new List<UiCreateNode>();
        foreach (var op in frame.Ops)
        {
            if (op is UiCreateNode create)
                creates.Add(create);
            if (op is UiSetProp set)
                Check("golden/no-image-numeric-prop", set.Prop is not (UiProp.SourceX or UiProp.SourceY or UiProp.SourceWidth or UiProp.SourceHeight or UiProp.Tint), set.Prop.ToString());
            if (op is UiSetText text)
                Check("golden/no-art-text", text.Prop != UiProp.Art, text.Prop.ToString());
        }
        Check("golden/creates", creates.Count == 3, creates.Count.ToString());
        Check("golden/kinds", creates.Count == 3 && creates[0].Kind == UiNodeKind.Panel && creates[1].Kind == UiNodeKind.Text && creates[2].Kind == UiNodeKind.Button);
        foreach (var create in creates)
            Check($"golden/init-count:{create.Serial}", create.Init.Count == 9, create.Init.Count.ToString());
        Check("golden/op-count", frame.Ops.Count == 8, frame.Ops.Count.ToString());
        Check("golden/round-trip", UiWire.TryDecode(UiWire.Encode(frame), out var decoded, out var error) && decoded is UiSubmitFrame && error is null, error);

        // An interactive node with an Image stays a Button and sends no image data.
        UiImage.TryCreate("cameo.png", out var picture);
        var button = new UiNode("click", new UiRect(0, 0, 40, 20), "Pic")
        {
            Interactive = true,
            Image = picture,
            SourceRect = new UiPixelRect(1, 1, 2, 2),
            Tint = new UiColor(255, 0, 0, 128),
        };
        var buttonFrame = new UiBridge(button).Sync();
        var buttonCreate = (UiCreateNode)buttonFrame.Ops[0];
        Check("golden/interactive-image-stays-button", buttonCreate.Kind == UiNodeKind.Button && buttonCreate.Init.Count == 9, $"{buttonCreate.Kind} init={buttonCreate.Init.Count}");
        foreach (var op in buttonFrame.Ops)
            Check("golden/interactive-image-sends-no-art", op is not UiSetText { Prop: UiProp.Art } && op is not UiSetProp { Prop: UiProp.Tint });
    }

    // ---------------------------------- image node submit + VUI1 wire round trip

    private static UiNode ImageTree(out UiNode image, UiImage handle, UiPixelRect? source, UiColor? tint)
    {
        var root = new UiNode("panel", new UiRect(0, 0, 240, 120));
        image = new UiNode("picture", new UiRect(10, 20, 60, 48));
        image.Image = handle;
        image.SourceRect = source;
        image.Tint = tint;
        root.Add(image);
        return root;
    }

    private static void SubmitAndWireTests()
    {
        UiImage.TryCreate("Cameo.PNG", out var cameo);
        var root = ImageTree(out _, cameo, new UiPixelRect(1, 2, 30, 24), new UiColor(255, 128, 64, 32));
        var bridge = new UiBridge(root);
        var frame = bridge.Sync();
        Check("submit/op-count", frame.Ops.Count == 5, frame.Ops.Count.ToString());
        if (frame.Ops.Count != 5)
            return;
        var panel = frame.Ops[0] as UiCreateNode;
        var panelName = frame.Ops[1] as UiSetText;
        var picture = frame.Ops[2] as UiCreateNode;
        var pictureName = frame.Ops[3] as UiSetText;
        var pictureArt = frame.Ops[4] as UiSetText;
        Check("submit/panel-create", panel is { Serial: 1, ParentSerial: 0, Kind: UiNodeKind.Panel } && panel.Init.Count == 9);
        Check("submit/panel-name", panelName is { Serial: 1, Prop: UiProp.Name, Text: "panel" });
        Check("submit/image-create", picture is { Serial: 2, ParentSerial: 1, Kind: UiNodeKind.Image }, picture?.Kind.ToString());
        Check("submit/image-name", pictureName is { Serial: 2, Prop: UiProp.Name, Text: "picture" });
        Check("submit/image-art", pictureArt is { Serial: 2, Prop: UiProp.Art, Text: "cameo.png" }, pictureArt?.Text);
        if (picture is null)
            return;
        var expected = new List<UiPropValue>
        {
            new(UiProp.X, 10), new(UiProp.Y, 20), new(UiProp.Width, 60), new(UiProp.Height, 48),
            new(UiProp.Visible, 1), new(UiProp.Enabled, 1), new(UiProp.Clickable, 0), new(UiProp.Hoverable, 0), new(UiProp.Focusable, 0),
            new(UiProp.SourceX, 1), new(UiProp.SourceY, 2), new(UiProp.SourceWidth, 30), new(UiProp.SourceHeight, 24),
            new(UiProp.Tint, 0xFF804020L),
        };
        Check("submit/image-init-count", picture.Init.Count == expected.Count, picture.Init.Count.ToString());
        for (var i = 0; i < Math.Min(expected.Count, picture.Init.Count); i++)
            Check($"submit/image-init[{i}]", picture.Init[i] == expected[i], $"{picture.Init[i]} != {expected[i]}");
        var packedTint = ((long)255 << 24) | ((long)128 << 16) | ((long)64 << 8) | 32;
        Check("submit/tint-is-unsigned-32", packedTint > int.MaxValue && picture.Init.Count == 14 && picture.Init[13].Value == packedTint, picture.Init.Count == 14 ? picture.Init[13].Value.ToString() : "missing");

        // VUI1 Encode -> Decode -> TryDecode keeps every op and the additive props.
        var bytes = UiWire.Encode(frame);
        var decoded = UiWire.Decode(bytes) as UiSubmitFrame;
        Check("wire/decode", decoded is not null && decoded.Ops.Count == 5, decoded?.Ops.Count.ToString());
        var decodedPicture = decoded?.Ops[2] as UiCreateNode;
        Check("wire/image-kind", decodedPicture is { Kind: UiNodeKind.Image, Serial: 2, ParentSerial: 1 });
        Check("wire/image-init", decodedPicture is not null && decodedPicture.Init.Count == 14 && decodedPicture.Init[9] == new UiPropValue(UiProp.SourceX, 1) && decodedPicture.Init[13] == new UiPropValue(UiProp.Tint, 0xFF804020L));
        Check("wire/art", decoded?.Ops[4] is UiSetText { Prop: UiProp.Art, Text: "cameo.png" });
        Check("wire/try-decode", UiWire.TryDecode(bytes, out var again, out var error) && again is UiSubmitFrame && error is null, error);
        var truncated = bytes.AsSpan(0, bytes.Length - 1);
        Check("wire/truncated-rejected", !UiWire.TryDecode(truncated, out _, out _));

        // Defaults are omitted from Create: no Source*/Tint props, Art still sent.
        var plainRoot = ImageTree(out _, cameo, null, null);
        var plainFrame = new UiBridge(plainRoot).Sync();
        var plainCreate = plainFrame.Ops[2] as UiCreateNode;
        Check("submit/defaults-omitted", plainCreate is { Kind: UiNodeKind.Image } && plainCreate.Init.Count == 9 && plainFrame.Ops.Count == 5, $"init={plainCreate?.Init.Count} ops={plainFrame.Ops.Count}");
        Check("submit/defaults-art", plainFrame.Ops[4] is UiSetText { Prop: UiProp.Art, Text: "cameo.png" });

        // An invalid handle still travels as Image + Art text; the SDK reports it Invalid.
        UiImage.TryCreate("../escape.png", out var bad);
        var badRoot = ImageTree(out _, bad, null, null);
        var badBridge = new UiBridge(badRoot);
        var badFrame = badBridge.Sync();
        Check("submit/invalid-image-kind", badFrame.Ops[2] is UiCreateNode { Kind: UiNodeKind.Image });
        Check("submit/invalid-image-art", badFrame.Ops[4] is UiSetText { Prop: UiProp.Art, Text: "../escape.png" });
        Check("submit/invalid-image-status", badBridge.GetImageStatus(bad) == UiImageStatus.Invalid, badBridge.GetImageStatus(bad).ToString());
    }

    // -------------------------------------------- diffs, clearing, validation

    private static void DiffAndLifecycleTests()
    {
        UiImage.TryCreate("cameo.png", out var cameo);
        UiImage.TryCreate("other.webp", out var other);
        var root = ImageTree(out var image, cameo, new UiPixelRect(1, 2, 30, 24), new UiColor(255, 128, 64, 32));
        var bridge = new UiBridge(root);
        var first = bridge.Sync();
        Check("diff/first-frame", first.Frame == 1 && first.Ops.Count == 5);
        var unchanged = bridge.Sync();
        Check("diff/unchanged-empty", unchanged.Frame == 2 && unchanged.Ops.Count == 0, $"frame={unchanged.Frame} ops={unchanged.Ops.Count}");

        // Change picture, source rect and tint together: only changed props travel.
        image.Image = other;
        image.SourceRect = new UiPixelRect(0, 0, 20, 10);
        image.Tint = new UiColor(255, 0, 0, 128);
        var changed = bridge.Sync();
        var expectedOps = new UiSubmitOp[]
        {
            new UiSetText(2, UiProp.Art, "other.webp"),
            new UiSetProp(2, UiProp.SourceX, 0),
            new UiSetProp(2, UiProp.SourceY, 0),
            new UiSetProp(2, UiProp.SourceWidth, 20),
            new UiSetProp(2, UiProp.SourceHeight, 10),
            new UiSetProp(2, UiProp.Tint, 0xFF000080L),
        };
        Check("diff/changed-count", changed.Ops.Count == expectedOps.Length, changed.Ops.Count.ToString());
        for (var i = 0; i < Math.Min(expectedOps.Length, changed.Ops.Count); i++)
            Check($"diff/changed[{i}]", Equals(changed.Ops[i], expectedOps[i]), $"{changed.Ops[i]} != {expectedOps[i]}");
        Check("diff/changed-wire-roundtrip", UiWire.Decode(UiWire.Encode(changed)) is UiSubmitFrame { Ops.Count: 6 });

        // Clearing to None/untinted keeps the Image kind and empties Art: the
        // host then paints nothing for the node; only changed props travel.
        image.Image = UiImage.None;
        image.SourceRect = null;
        image.Tint = null;
        var cleared = bridge.Sync();
        var expectedClear = new UiSubmitOp[]
        {
            new UiSetText(2, UiProp.Art, ""),
            new UiSetProp(2, UiProp.SourceWidth, 0),
            new UiSetProp(2, UiProp.SourceHeight, 0),
            new UiSetProp(2, UiProp.Tint, 0xFFFF_FFFFL),
        };
        Check("clear/count", cleared.Ops.Count == expectedClear.Length, cleared.Ops.Count.ToString());
        for (var i = 0; i < Math.Min(expectedClear.Length, cleared.Ops.Count); i++)
            Check($"clear/op[{i}]", Equals(cleared.Ops[i], expectedClear[i]), $"{cleared.Ops[i]} != {expectedClear[i]}");
        Check("clear/unchanged", bridge.Sync().Ops.Count == 0);

        // Naming the picture again re-uses the same Image node serial.
        image.Image = cameo;
        var again = bridge.Sync();
        Check("again/art-only", again.Ops.Count == 1 && Equals(again.Ops[0], new UiSetText(2, UiProp.Art, "cameo.png")), string.Join(",", again.Ops));

        // A negative source rect rejects the whole Sync transactionally:
        // frame and records do not advance, and a fixed retry continues.
        var frameBefore = bridge.Frame;
        image.SourceRect = new UiPixelRect(-1, 0, 4, 4);
        var threw = false;
        try { bridge.Sync(); }
        catch (InvalidOperationException) { threw = true; }
        Check("validate/negative-source-throws", threw && bridge.Frame == frameBefore, $"threw={threw} frame={bridge.Frame}");
        image.SourceRect = new UiPixelRect(0, 0, 4, 4);
        var retry = bridge.Sync();
        Check("validate/retry-after-negative", retry.Frame == frameBefore + 1 && retry.Ops.Count == 2, $"frame={retry.Frame} ops={retry.Ops.Count}");
        Check("validate/retry-source-width", retry.Ops.Count > 0 && Equals(retry.Ops[0], new UiSetProp(2, UiProp.SourceWidth, 4)), retry.Ops.Count > 0 ? retry.Ops[0].ToString() : "none");
        Check("validate/retry-source-height", retry.Ops.Count > 1 && Equals(retry.Ops[1], new UiSetProp(2, UiProp.SourceHeight, 4)), retry.Ops.Count > 1 ? retry.Ops[1].ToString() : "none");

        // Kind is fixed at first submission: a leaf first sent as Panel cannot
        // become an Image in place; a new node must be added instead.
        var leaf = new UiNode("leaf", new UiRect(0, 0, 10, 10));
        var leafBridge = new UiBridge(leaf);
        var leafFirst = leafBridge.Sync();
        Check("kind/leaf-panel", leafFirst.Ops[0] is UiCreateNode { Kind: UiNodeKind.Panel });
        leaf.Image = cameo;
        var kindThrew = false;
        try { leafBridge.Sync(); }
        catch (InvalidOperationException) { kindThrew = true; }
        Check("kind/panel-cannot-become-image", kindThrew && leafBridge.Frame == 1, $"threw={kindThrew} frame={leafBridge.Frame}");
        leaf.Image = UiImage.None;
        Check("kind/unchanged-after-rejected", leafBridge.Sync().Ops.Count == 0);
    }

    // --------------------------------------------- host ImageStatus events

    private static UiEventFrame EventFrame(params UiClientEvent[] events) => new(7, events);

    private static void StatusTests()
    {
        UiImage.TryCreate("cameo.png", out var cameo);
        UiImage.TryCreate("CAMEO.PNG", out var sameOtherCase);
        UiImage.TryCreate("../escape.png", out var bad);
        var root = ImageTree(out _, cameo, null, null);
        var bridge = new UiBridge(root);
        bridge.Sync();
        Check("status/pending-before-host", bridge.GetImageStatus(cameo) == UiImageStatus.Pending, bridge.GetImageStatus(cameo).ToString());
        Check("status/none", bridge.GetImageStatus(UiImage.None) == UiImageStatus.Invalid && !bridge.TryGetImageStatus(UiImage.None, out var noneStatus) && noneStatus == UiImageStatus.Invalid);
        Check("status/invalid-handle", bridge.GetImageStatus(bad) == UiImageStatus.Invalid);
        Check("status/try-pending", bridge.TryGetImageStatus(cameo, out var pending) && pending == UiImageStatus.Pending);

        // Host events arrive as VUI1 Events frames; dispatch them through the bridge.
        var ready = new UiClientEvent(UiEventKind.ImageStatus, 0, (long)cameo.NameHash, -1, (int)UiImageStatus.Ready);
        var events = (UiEventFrame)UiWire.Decode(UiWire.Encode(EventFrame(ready)));
        Check("status/event-roundtrip", events.Events.Count == 1 && events.Events[0].Kind == UiEventKind.ImageStatus && events.Events[0].Reference == (long)cameo.NameHash && events.Events[0].Value == 5, events.Events.Count.ToString());
        Check("status/dispatch-returns-false", !bridge.Dispatch(events.Events[0]));
        Check("status/ready", bridge.GetImageStatus(cameo) == UiImageStatus.Ready, bridge.GetImageStatus(cameo).ToString());
        Check("status/ready-case-insensitive", bridge.GetImageStatus(sameOtherCase) == UiImageStatus.Ready);
        UiImage.TryCreate("unrelated.png", out var unrelated);
        Check("status/unrelated-hash-untouched", bridge.GetImageStatus(unrelated) == UiImageStatus.Pending);

        foreach (var (code, expected) in new[]
        {
            (2, UiImageStatus.Missing), (3, UiImageStatus.Failed), (4, UiImageStatus.Limit), (1, UiImageStatus.Pending), (6, UiImageStatus.Unsupported), (99, UiImageStatus.Failed), (5, UiImageStatus.Ready),
        })
        {
            bridge.Dispatch(new UiClientEvent(UiEventKind.ImageStatus, 0, (long)cameo.NameHash, -1, code));
            Check($"status/code-{code}", bridge.GetImageStatus(cameo) == expected, $"{bridge.GetImageStatus(cameo)} != {expected}");
        }

        // A host event for a hash no node names never affects this picture.
        bridge.Dispatch(new UiClientEvent(UiEventKind.ImageStatus, 0, (long)cameo.NameHash ^ 1, -1, (int)UiImageStatus.Missing));
        Check("status/other-hash-ignored", bridge.GetImageStatus(cameo) == UiImageStatus.Ready);

        // Typed PCX/SHP assets: status codes, Found alias, dimensions/frames
        // from the additive ImageInfo event, and clearing on a non-ready status.
        UiImage.TryCreate("cameo.pcx", out var pcx);
        UiImage.TryCreate("uniticon.shp#frame=2&pal=unittem.pal", out var shp);
        UiImage.TryCreate("thing.vxl", out var unsupported);
        var assetRoot = new UiNode("assets", new UiRect(0, 0, 200, 100));
        assetRoot.Add(new UiNode("pcx", new UiRect(0, 0, 60, 48)) { Image = pcx });
        assetRoot.Add(new UiNode("shp", new UiRect(64, 0, 64, 48)) { Image = shp });
        assetRoot.Add(new UiNode("vxl", new UiRect(130, 0, 32, 32)) { Image = unsupported });
        var assetBridge = new UiBridge(assetRoot);
        assetBridge.Sync();
        Check("asset-status/pending", assetBridge.GetImageStatus(pcx) == UiImageStatus.Pending && assetBridge.GetImageStatus(shp) == UiImageStatus.Pending);
        Check("asset-status/unsupported-local", assetBridge.GetImageStatus(unsupported) == UiImageStatus.Unsupported);
        var info0 = assetBridge.GetImageInfo(shp);
        Check("asset-info/before-ready-zero", info0.Status == UiImageStatus.Pending && info0.Width == 0 && info0.Height == 0 && info0.Frames == 0 && !info0.Found && info0.FrameCount == 0, info0.ToString());
        Check("asset-status/found-alias", UiImageStatus.Found == UiImageStatus.Ready && (int)UiImageStatus.Found == 5 && (int)UiImageStatus.Unsupported == 6);

        var shpReady = new UiClientEvent(UiEventKind.ImageStatus, 0, (long)shp.NameHash, -1, (int)UiImageStatus.Ready);
        var pcxReady = new UiClientEvent(UiEventKind.ImageStatus, 0, (long)pcx.NameHash, -1, 5);
        var shpInfo = new UiClientEvent(UiEventKind.ImageInfo, 0, (long)shp.NameHash, (64 << 16) | 48, 8);
        var pcxInfo = new UiClientEvent(UiEventKind.ImageInfo, 0, (long)pcx.NameHash, (60 << 16) | 48, 1);
        var assetEvents = (UiEventFrame)UiWire.Decode(UiWire.Encode(EventFrame(shpReady, shpInfo, pcxReady, pcxInfo)));
        Check("asset-events/roundtrip", assetEvents.Events.Count == 4 && assetEvents.Events[1].Kind == UiEventKind.ImageInfo && assetEvents.Events[1].Id == ((64 << 16) | 48) && assetEvents.Events[1].Value == 8 && assetEvents.Events[1].Reference == (long)shp.NameHash);
        foreach (var ev in assetEvents.Events)
            Check("asset-events/dispatch-false", !assetBridge.Dispatch(ev));
        var shpInfoGot = assetBridge.GetImageInfo(shp);
        Check("asset-info/shp", assetBridge.GetImageStatus(shp) == UiImageStatus.Found && shpInfoGot.Status == UiImageStatus.Found && shpInfoGot.Found && shpInfoGot.Width == 64 && shpInfoGot.Height == 48 && shpInfoGot.Frames == 8 && shpInfoGot.FrameCount == 8, shpInfoGot.ToString());
        var pcxInfoGot = assetBridge.GetImageInfo(pcx);
        Check("asset-info/pcx", pcxInfoGot.Found && pcxInfoGot.Width == 60 && pcxInfoGot.Height == 48 && pcxInfoGot.Frames == 1, pcxInfoGot.ToString());
        Check("asset-info/try", assetBridge.TryGetImageInfo(shp, out var triedInfo) && triedInfo == shpInfoGot && !assetBridge.TryGetImageInfo(UiImage.None, out var noneInfo) && noneInfo.Status == UiImageStatus.Invalid && noneInfo.Width == 0);
        Check("asset-info/unsupported-zero", assetBridge.GetImageInfo(unsupported) is { Status: UiImageStatus.Unsupported, Width: 0, Height: 0, Frames: 0 });
        Check("asset-info/no-cross-hash", assetBridge.GetImageInfo(unrelated0()).Status == UiImageStatus.Pending);

        // A later non-ready status drops the stale facts for that hash only.
        assetBridge.Dispatch(new UiClientEvent(UiEventKind.ImageStatus, 0, (long)shp.NameHash, -1, (int)UiImageStatus.Failed));
        var failedInfo = assetBridge.GetImageInfo(shp);
        Check("asset-info/cleared-on-failed", failedInfo.Status == UiImageStatus.Failed && failedInfo.Width == 0 && failedInfo.Height == 0 && failedInfo.Frames == 0 && assetBridge.GetImageInfo(pcx).Found);
    }

    private static UiImage unrelated0() => UiImage.TryCreate("unrelated.png", out var image) == UiImageStatus.Pending ? image : UiImage.None;
}

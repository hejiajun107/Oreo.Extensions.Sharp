using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using Oreo.Extensions;

namespace Oreo.UiHeadless;

/// <summary>
/// Headless Phase A UI bridge probe. Runs with plain `dotnet run`: no GPU, no
/// desktop/window, no Oreo process and no NuGet packages. Exits 0 only when
/// every check passes. `--out &lt;dir&gt;` also writes deterministic PPM
/// previews and VUI1 golden frames for inspection/cross-language tests.
/// </summary>
internal static class Program
{
    // Golden SHA-256 values lock the byte-level protocol and preview pixels.
    private const string ExpectedSubmit1Sha256 = "c8d6722241dabed59ebcdabe8027d53dc29a1718bec058e02868667a6edf6cbb";
    private const string ExpectedSubmit2Sha256 = "25b0483fc72505964ae920662bc2ad94cfe1565b0e4402084f44ff3d5e5378ba";
    private const string ExpectedClickEventSha256 = "3ed36ca6cd8a5a346e2a49eb51efa4804a4f3b5d74505765853ee4a22999b815";
    private const string ExpectedNormalPaintSha256 = "693e088358976bdc540e562e77576aad5f861b47086d7b97080c9532f5c24b97";
    private const string ExpectedClickedPaintSha256 = "387717a59d0c1dc130b62c609d4715b6d0517f20433fc7ebf5b3f9d50975ea76";
    private const string ExpectedNormalPpmSha256 = "8e5ddc0da34d4b8bae5e79c542358b1511c83b926d7774fcfee85e02fb87c7a0";
    private const string ExpectedHoverPpmSha256 = "a77b66f39102495f2cdf96940f524e7bb3b7c0e2ef1521c3b697eba3c990b96d";
    private const string ExpectedPressedPpmSha256 = "2ef297276d60c9e3a00eee0e7acb985d14faa5bdc38f8023d63d95bec7447a9d";
    private const string ExpectedClickedPpmSha256 = "62bbcc22eb31f36674bd5ac02af977b91bd34ee929d8fa22446877b079a7ee84";
    private const string ExpectedKeyboardPpmSha256 = "57a280b896f384cf063181da0d8c0a51686b3e9fbaa01d42567505124f362c6c";
    private const string ExpectedDisabledPpmSha256 = "ced094c8674248e6fca207a2448146eb62da85af5230253f169cbd97d87b83dc";

    private const int Width = 240;
    private const int Height = 120;

    private static readonly UiColor PanelColor = new(64, 64, 64, 255);
    private static readonly UiColor HoverColor = new(96, 96, 96, 255);
    private static readonly UiColor PressedColor = new(32, 32, 32, 255);
    private static readonly UiColor DisabledButtonColor = new(40, 40, 40, 255);
    private static readonly UiColor White = new(255, 255, 255, 255);
    private static readonly UiColor DisabledTextColor = new(140, 140, 140, 255);
    private static readonly UiPixelRect ButtonRect = new(20, 52, 100, 32);
    private static readonly UiPixelRect SecondButtonRect = new(140, 52, 80, 32);

    private static readonly Dictionary<string, byte[]> Artifacts = new(StringComparer.Ordinal);
    private static readonly List<string> Failures = new();
    private static int _passed;

    private static byte[]? _submit1Wire;
    private static byte[]? _submit2Wire;
    private static byte[]? _clickEventWire;
    private static UiPaintFrame? _normalPaintFrame;
    private static UiPaintFrame? _clickedPaintFrame;
    private static UiPaintFrame? _keyboardPaintFrame;
    private static byte[]? _normalPpm;
    private static byte[]? _hoverPpm;
    private static byte[]? _pressedPpm;
    private static byte[]? _clickedPpm;
    private static byte[]? _keyboardPpm;
    private static byte[]? _disabledPpm;

    private static int Main(string[] args)
    {
        string? outDir = null;
        for (var i = 0; i < args.Length; i++)
        {
            if (args[i] == "--out" && i + 1 < args.Length)
            {
                outDir = args[++i];
            }
            else if (args[i] == "--help")
            {
                Console.WriteLine("usage: Oreo.UiHeadless [--out <artifact-directory>]");
                return 0;
            }
            else
            {
                Console.Error.WriteLine($"unknown argument: {args[i]}");
                Console.Error.WriteLine("usage: Oreo.UiHeadless [--out <artifact-directory>]");
                return 2;
            }
        }

        Console.WriteLine("ui headless: Phase A bridge VUI1 -> reference host -> PaintCmd -> software PPM");
        try
        {
            RunWireProtocolChecks();
            RunHostRobustnessChecks();
            RunMvpPointerScenario();
            RunKeyboardScenario();
            RunMultiNodeScenario();
            RunTransactionRollbackChecks();
            RunGhostAndDetachChecks();
            RunRendererBoundsChecks();
            RunDeterminismChecks();
        }
        catch (Exception ex)
        {
            Failures.Add($"unexpected exception: {ex.GetType().Name}: {ex.Message}");
            Console.WriteLine($"FAIL unexpected-exception ({ex})");
        }

        if (outDir != null)
            WriteArtifacts(outDir);

        Console.WriteLine($"ui headless: {_passed} passed, {Failures.Count} failed");
        if (Failures.Count > 0)
        {
            foreach (var failure in Failures)
                Console.WriteLine($"  failed: {failure}");
            Console.WriteLine("ui headless: FAILED");
            return 1;
        }
        Console.WriteLine("ui headless: OK");
        return 0;
    }

    // ------------------------------------------------------------ reporting

    private static void Section(string title) => Console.WriteLine($"--- {title}");

    private static void Check(string name, bool ok, string detail = "")
    {
        if (ok)
        {
            _passed++;
            Console.WriteLine(string.IsNullOrEmpty(detail) ? $"PASS {name}" : $"PASS {name} ({detail})");
        }
        else
        {
            Failures.Add(string.IsNullOrEmpty(detail) ? name : $"{name}: {detail}");
            Console.WriteLine(string.IsNullOrEmpty(detail) ? $"FAIL {name}" : $"FAIL {name} ({detail})");
        }
    }

    private static void CheckThrows<T>(string name, Action action) where T : Exception
    {
        var ok = false;
        var actual = "no exception";
        try
        {
            action();
        }
        catch (T)
        {
            ok = true;
        }
        catch (Exception ex)
        {
            actual = $"{ex.GetType().Name}: {ex.Message}";
        }
        Check(name, ok, ok ? "" : actual);
    }

    private static void CheckRejected(string name, params (string Label, byte[] Bytes)[] cases)
    {
        var problems = new List<string>();
        foreach (var (label, bytes) in cases)
        {
            try
            {
                var threw = false;
                try
                {
                    UiWire.Decode(bytes);
                }
                catch (UiWireFormatException)
                {
                    threw = true;
                }
                if (!threw)
                {
                    problems.Add($"{label}: Decode accepted");
                    continue;
                }
                var ok = UiWire.TryDecode(bytes, out var frame, out var error);
                if (ok || frame != null || string.IsNullOrEmpty(error))
                    problems.Add($"{label}: TryDecode returned ok={ok}, error='{error}'");
            }
            catch (Exception ex)
            {
                problems.Add($"{label}: unexpected {ex.GetType().Name}: {ex.Message}");
            }
        }
        Check(name, problems.Count == 0, problems.Count == 0 ? $"{cases.Length} malformed inputs rejected" : string.Join("; ", problems));
    }

    private static void Remember(string name, byte[] bytes) => Artifacts[name] = bytes;

    private static void WriteArtifacts(string directory)
    {
        Directory.CreateDirectory(directory);
        foreach (var name in Artifacts.Keys.OrderBy(key => key, StringComparer.Ordinal))
        {
            var bytes = Artifacts[name];
            var path = Path.Combine(directory, name);
            File.WriteAllBytes(path, bytes);
            Console.WriteLine($"artifact {path} bytes={bytes.Length} sha256={Sha256Hex(bytes)}");
        }
    }

    private static string Sha256Hex(byte[] data) => Convert.ToHexString(SHA256.HashData(data)).ToLowerInvariant();

    private static bool PixelIs(byte[] rgb, int width, int x, int y, int r, int g, int b)
    {
        var offset = (y * width + x) * 3;
        return rgb[offset] == r && rgb[offset + 1] == g && rgb[offset + 2] == b;
    }

    // ---------------------------------------------------------- wire helpers

    private static UiClientEvent ClickEv(int serial) =>
        new(UiEventKind.Click, 0, UiNodeRefs.Create(serial), -1, -1);

    private static UiClientEvent HoverEv(int serial, int value) =>
        new(UiEventKind.Hover, 0, UiNodeRefs.Create(serial), -1, value);

    private static UiClientEvent FocusEv(int serial) =>
        new(UiEventKind.FocusChanged, 0, serial == 0 ? 0 : UiNodeRefs.Create(serial), -1, serial == 0 ? 0 : 1);

    /// <summary>Syncs through the real codec: bridge -> VUI1 bytes -> decoded frame -> host.</summary>
    private static (UiSubmitFrame Frame, byte[] Wire) Submit(UiBridge bridge, UiHeadlessHost host)
    {
        var frame = bridge.Sync();
        var wire = UiWire.Encode(frame);
        var decoded = (UiSubmitFrame)UiWire.Decode(wire);
        host.ApplySubmit(decoded);
        return (frame, wire);
    }

    /// <summary>Polls through the real codec: host -> VUI1 event bytes -> decoded -> bridge dispatch.</summary>
    private static (UiEventFrame Frame, byte[] Wire) Poll(UiHeadlessHost host, UiBridge bridge, long frame)
    {
        var events = host.TakeEvents(frame);
        var wire = UiWire.Encode(events);
        var decoded = (UiEventFrame)UiWire.Decode(wire);
        foreach (var ev in decoded.Events)
            bridge.Dispatch(ev);
        return (decoded, wire);
    }

    private static byte[] WithByte(byte[] source, int offset, byte value)
    {
        var copy = (byte[])source.Clone();
        copy[offset] = value;
        return copy;
    }

    private static byte[] WithBytes(byte[] source, int offset, params byte[] values)
    {
        var copy = (byte[])source.Clone();
        Array.Copy(values, 0, copy, offset, values.Length);
        return copy;
    }

    private static byte[] Append(byte[] source, byte value)
    {
        var copy = new byte[source.Length + 1];
        Array.Copy(source, copy, source.Length);
        copy[^1] = value;
        return copy;
    }

    /// <summary>
    /// Test-only way to simulate an external tree removal without changing the
    /// frozen UiNode API: Children returns the live backing List as
    /// IReadOnlyList, so a caller can still remove from it.
    /// </summary>
    private static bool RemoveChildDirectly(UiNode parent, UiNode child) =>
        parent.Children is List<UiNode> live && live.Remove(child);

    private static int CountNonClearPixels(byte[] rgb, UiColor clear)
    {
        var count = 0;
        for (var offset = 0; offset < rgb.Length; offset += 3)
        {
            if (rgb[offset] != clear.R || rgb[offset + 1] != clear.G || rgb[offset + 2] != clear.B)
                count++;
        }
        return count;
    }

    // -------------------------------------------------------------- scenarios

    private static void RunWireProtocolChecks()
    {
        Section("VUI1 wire protocol");
        var nodeRef = UiNodeRefs.Create(1);
        Check(
            "wire/node-ref-layout",
            nodeRef == 0x0005_0000_0000_0001L &&
            UiNodeRefs.TryGetSerial(nodeRef, out var one) && one == 1 &&
            UiNodeRefs.TryGetSerial(UiNodeRefs.Create(int.MaxValue), out var max) && max == int.MaxValue &&
            !UiNodeRefs.TryGetSerial(1, out _) &&
            !UiNodeRefs.TryGetSerial((6L << 48) | 1, out _) &&
            !UiNodeRefs.TryGetSerial(UiNodeRefs.KindNode << 48, out _),
            $"Create(1)=0x{nodeRef:X16} (REF_KIND_NODE=5 in bits 48..52)");
        CheckThrows<ArgumentOutOfRangeException>("wire/node-ref-rejects-zero", () => UiNodeRefs.Create(0));

        // Hand-checked golden bytes for one Create (with two init props), Set,
        // SetText and Remove op: header + each field's little-endian layout.
        var manual = new UiSubmitFrame(42, new UiSubmitOp[]
        {
            new UiCreateNode(1, 0, UiNodeKind.Button, new[] { new UiPropValue(UiProp.X, -12), new UiPropValue(UiProp.Visible, 1) }),
            new UiSetProp(1, UiProp.Width, 4096),
            new UiSetText(1, UiProp.Label, "Toggle"),
            new UiRemoveNode(1),
        });
        var manualBytes = UiWire.Encode(manual);
        const string expectedManualHex =
            "56554931010001002A0000000000000004000000" + // magic VUI1, version 1, kind Submit, frame 42, count 4
            "01000100000000000000030002000100F4FFFFFFFFFFFFFF05000100000000000000" + // Create(1,0,Button,[X=-12,Visible=1])
            "02000100000003000010000000000000" + // Set(1,Width,4096)
            "0300010000000B0006000000546F67676C65" + // SetText(1,Label,"Toggle")
            "040001000000"; // Remove(1)
        Check("wire/submit-golden-bytes", Convert.ToHexString(manualBytes) == expectedManualHex, $"{manualBytes.Length} bytes, hand-checked layout");
        var decodedManual = (UiSubmitFrame)UiWire.Decode(manualBytes);
        var manualCreate = decodedManual.Ops.Count == 4 ? decodedManual.Ops[0] as UiCreateNode : null;
        Check(
            "wire/submit-roundtrip-manual",
            decodedManual.Frame == 42 &&
            decodedManual.Ops.Count == 4 &&
            manualCreate is { Serial: 1, ParentSerial: 0, Kind: UiNodeKind.Button } &&
            manualCreate.Init.SequenceEqual(new[] { new UiPropValue(UiProp.X, -12), new UiPropValue(UiProp.Visible, 1) }) &&
            decodedManual.Ops[1] == new UiSetProp(1, UiProp.Width, 4096) &&
            decodedManual.Ops[2] == new UiSetText(1, UiProp.Label, "Toggle") &&
            decodedManual.Ops[3] == new UiRemoveNode(1) &&
            UiWire.Encode(decodedManual).SequenceEqual(manualBytes));

        var unicode = new UiSubmitFrame(-7, new UiSubmitOp[]
        {
            new UiCreateNode(int.MaxValue - 1, 0, UiNodeKind.Panel, new[] { new UiPropValue(UiProp.Height, int.MaxValue), new UiPropValue(UiProp.Width, int.MinValue) }),
            new UiSetText(int.MaxValue - 1, UiProp.Name, "namé-✓"),
            new UiSetText(int.MaxValue - 1, UiProp.Label, "切换 ✓"),
            new UiSetText(int.MaxValue - 1, UiProp.Label, ""),
            new UiSetProp(int.MaxValue - 1, UiProp.Y, int.MinValue),
        });
        var unicodeBytes = UiWire.Encode(unicode);
        var unicodeDecoded = (UiSubmitFrame)UiWire.Decode(unicodeBytes);
        Check(
            "wire/submit-roundtrip-unicode-and-edges",
            unicodeDecoded.Frame == -7 &&
            unicodeDecoded.Ops.Count == 5 &&
            unicodeDecoded.Ops[1] == new UiSetText(int.MaxValue - 1, UiProp.Name, "namé-✓") &&
            unicodeDecoded.Ops[2] == new UiSetText(int.MaxValue - 1, UiProp.Label, "切换 ✓") &&
            unicodeDecoded.Ops[3] == new UiSetText(int.MaxValue - 1, UiProp.Label, "") &&
            unicodeDecoded.Ops[4] == new UiSetProp(int.MaxValue - 1, UiProp.Y, int.MinValue) &&
            UiWire.Encode(unicodeDecoded).SequenceEqual(unicodeBytes),
            "unicode text, Int32 extremes, empty label clearing");

        var emptySubmit = (UiSubmitFrame)UiWire.Decode(UiWire.Encode(new UiSubmitFrame(0, Array.Empty<UiSubmitOp>())));
        var emptyEvents = (UiEventFrame)UiWire.Decode(UiWire.Encode(new UiEventFrame(1, Array.Empty<UiClientEvent>())));
        var emptyPaint = (UiPaintFrame)UiWire.Decode(UiWire.Encode(new UiPaintFrame(2, Array.Empty<UiPaintCommand>())));
        Check(
            "wire/empty-frames-are-header-only",
            UiWire.Encode(emptySubmit).Length == UiProtocol.FrameHeaderSize &&
            UiWire.Encode(emptyEvents).Length == UiProtocol.FrameHeaderSize &&
            UiWire.Encode(emptyPaint).Length == UiProtocol.FrameHeaderSize &&
            emptySubmit.Ops.Count == 0 && emptyEvents.Events.Count == 0 && emptyPaint.Commands.Count == 0 &&
            UiProtocol.FrameHeaderSize == 20 && UiProtocol.EventRecordSize == 32 && UiProtocol.Version == 1);

        // ClientEventRecord layout: 32 bytes little-endian.
        var eventFrame = new UiEventFrame(9, new[] { ClickEv(3), FocusEv(0) });
        var eventBytes = UiWire.Encode(eventFrame);
        const string expectedClickRecordHex = "00000000000000000300000000000500FFFFFFFFFFFFFFFF0000000000000000";
        const string expectedFocusRecordHex = "10000000000000000000000000000000FFFFFFFF000000000000000000000000";
        Check(
            "wire/event-record-layout",
            eventBytes.Length == UiProtocol.FrameHeaderSize + 2 * UiProtocol.EventRecordSize &&
            Convert.ToHexString(eventBytes.AsSpan(UiProtocol.FrameHeaderSize, UiProtocol.EventRecordSize)) == expectedClickRecordHex &&
            Convert.ToHexString(eventBytes.AsSpan(UiProtocol.FrameHeaderSize + UiProtocol.EventRecordSize, UiProtocol.EventRecordSize)) ==
                expectedFocusRecordHex,
            "Click ref=0x0005000000000003, value=-1; FocusChanged kind=16 ref=0; 32-byte records");
        var allEventKinds = new[]
        {
            ClickEv(3), HoverEv(3, 1), HoverEv(3, 0), new UiClientEvent(UiEventKind.Hotkey, 0, 0, 77, 0),
            new UiClientEvent(UiEventKind.Dismiss, 0, UiNodeRefs.Create(4), -1, -1),
            new UiClientEvent(UiEventKind.MapClick, 0, (2L << 48) | (10L << 16) | 12L, -1, 0),
            new UiClientEvent(UiEventKind.SelectionChanged, 0, 0, -1, 0),
            new UiClientEvent(UiEventKind.Notify, 1, 0, -7, -9),
            new UiClientEvent(UiEventKind.SimEvent, 0, 0, -1, 0),
            new UiClientEvent(UiEventKind.PlacementEnded, 0, 0, 55, 1),
            new UiClientEvent(UiEventKind.ArtEnded, 0, UiNodeRefs.Create(5), -1, 0),
            FocusEv(5), FocusEv(0),
            new UiClientEvent((UiEventKind)250, 0, 0, -1, 0),
        };
        var eventsRoundBytes = UiWire.Encode(new UiEventFrame(long.MinValue, allEventKinds));
        var eventsRound = (UiEventFrame)UiWire.Decode(eventsRoundBytes);
        Check(
            "wire/events-roundtrip-all-kinds",
            eventsRound.Frame == long.MinValue && eventsRound.Events.SequenceEqual(allEventKinds) &&
            UiWire.Encode(eventsRound).SequenceEqual(eventsRoundBytes) &&
            eventsRoundBytes.Length == 20 + allEventKinds.Length * 32,
            $"{allEventKinds.Length} records incl. FocusChanged=16 and unknown kind 250");

        var paint = new UiPaintFrame(1234, new[]
        {
            new UiPaintCommand(1, UiPaintOpKind.Fill, new UiPixelRect(-5, 10, 30, 40), new UiColor(1, 2, 3, 4), Clip: new UiPixelRect(0, 0, 100, 100)),
            new UiPaintCommand(2, UiPaintOpKind.Image, new UiPixelRect(1, 2, 3, 4), default, Text: "plate.pcx"),
            new UiPaintCommand(3, UiPaintOpKind.Text, new UiPixelRect(10, 20, 100, 30), new UiColor(255, 128, 0, 200), Text: "Töggled ✓", Align: 1, Enabled: false, Clip: new UiPixelRect(0, 0, 50, 50)),
            new UiPaintCommand(4, UiPaintOpKind.External, new UiPixelRect(0, 0, 240, 120), default, Text: "surface"),
        });
        var paintBytes = UiWire.Encode(paint);
        var paintDecoded = (UiPaintFrame)UiWire.Decode(paintBytes);
        Check(
            "wire/paint-roundtrip-fill-image-text-external",
            paintDecoded.Frame == 1234 && paintDecoded.Commands.SequenceEqual(paint.Commands) &&
            UiWire.Encode(paintDecoded).SequenceEqual(paintBytes),
            $"{paintBytes.Length} bytes; clip/align/enabled/unicode preserved");
        var nullTextPaint = (UiPaintFrame)UiWire.Decode(UiWire.Encode(new UiPaintFrame(3, new[]
        {
            new UiPaintCommand(1, UiPaintOpKind.External, new UiPixelRect(0, 0, 1, 1), default, Text: ""),
        })));
        Check("wire/paint-empty-text-canonical-null", nullTextPaint.Commands[0].Text == null, "empty art key decodes as null");

        // Malformed inputs: every one must throw UiWireFormatException from
        // Decode and return false with a message from TryDecode.
        var emptySubmitBytes = UiWire.Encode(new UiSubmitFrame(1, Array.Empty<UiSubmitOp>()));
        var createBytes = UiWire.Encode(new UiSubmitFrame(1, new UiSubmitOp[]
        {
            new UiCreateNode(7, 0, UiNodeKind.Button, new[] { new UiPropValue(UiProp.X, 10) }),
        }));
        var createBoolBytes = UiWire.Encode(new UiSubmitFrame(1, new UiSubmitOp[]
        {
            new UiCreateNode(7, 0, UiNodeKind.Button, new[] { new UiPropValue(UiProp.Visible, 1) }),
        }));
        var setBytes = UiWire.Encode(new UiSubmitFrame(1, new UiSubmitOp[] { new UiSetProp(7, UiProp.X, 10) }));
        var textBytes = UiWire.Encode(new UiSubmitFrame(2, new UiSubmitOp[] { new UiSetText(7, UiProp.Label, "ok") }));
        var minimalPaintBytes = UiWire.Encode(new UiPaintFrame(1, new[]
        {
            new UiPaintCommand(1, UiPaintOpKind.Fill, new UiPixelRect(0, 0, 10, 10), new UiColor(1, 2, 3, 4)),
        }));
        CheckRejected(
            "wire/malformed-header",
            ("empty buffer", Array.Empty<byte>()),
            ("19-byte header", emptySubmitBytes[..^1]),
            ("bad magic", WithByte(emptySubmitBytes, 0, (byte)'X')),
            ("version 2", WithByte(emptySubmitBytes, 4, 2)),
            ("unknown frame kind 9", WithBytes(emptySubmitBytes, 6, 9, 0)),
            ("count over limit", WithBytes(emptySubmitBytes, 16, 1, 0, 1, 0)),
            ("trailing byte", Append(emptySubmitBytes, 0)));
        CheckRejected(
            "wire/malformed-submit",
            ("unknown op tag", WithByte(createBytes, 20, 9)),
            ("create serial zero", WithBytes(createBytes, 22, 0, 0, 0, 0)),
            ("create parent > int.MaxValue", WithBytes(createBytes, 26, 0, 0, 0, 0x80)),
            ("unknown node kind 99", WithBytes(createBytes, 30, 99, 0)),
            ("init count 65535", WithBytes(createBytes, 32, 0xFF, 0xFF)),
            ("unknown init prop 999", WithBytes(createBytes, 34, 0xE7, 0x03)),
            ("text prop Name in Create init", WithBytes(createBytes, 34, 0x0A, 0x00)),
            ("bool init value 2", WithByte(createBoolBytes, 36, 2)),
            ("X value 2^32 overflow", WithBytes(createBytes, 36, 0, 0, 0, 0, 1, 0, 0, 0)),
            ("Set with text prop Label", WithBytes(setBytes, 26, 0x0B, 0)),
            ("Set truncated", setBytes[..^1]));
        CheckRejected(
            "wire/malformed-text",
            ("invalid UTF-8", WithBytes(textBytes, 32, 0xFF, 0xFE)),
            ("string length 0xFFFFFFFF", WithBytes(textBytes, 28, 0xFF, 0xFF, 0xFF, 0xFF)),
            ("string length over max", WithBytes(textBytes, 28, 0x01, 0x00, 0x01, 0x00)),
            ("numeric prop X in SetText", WithBytes(textBytes, 26, 0x01, 0x00)),
            ("unknown prop 99 in SetText", WithBytes(textBytes, 26, 99, 0)),
            ("truncated UTF-8 payload", textBytes[..^1]));
        CheckRejected(
            "wire/malformed-events",
            ("data offset non-zero", WithByte(eventBytes, 20 + 24, 1)),
            ("data_len non-zero", WithByte(eventBytes, 20 + 28, 1)),
            ("truncated event record", eventBytes[..^1]));
        CheckRejected(
            "wire/malformed-paint",
            ("node serial zero", WithBytes(minimalPaintBytes, 20, 0, 0, 0, 0)),
            ("unknown paint op kind 9", WithBytes(minimalPaintBytes, 24, 9, 0)),
            ("clip flag 2", WithByte(minimalPaintBytes, 26, 2)),
            ("enabled flag 2", WithByte(minimalPaintBytes, 51, 2)),
            ("truncated paint command", minimalPaintBytes[..^1]),
            ("trailing byte", Append(minimalPaintBytes, 0)));

        // The encoder must reject bad caller data rather than emit an invalid frame.
        CheckThrows<ArgumentException>(
            "wire/encode-rejects-text-prop-in-init",
            () => UiWire.Encode(new UiSubmitFrame(1, new UiSubmitOp[] { new UiCreateNode(1, 0, UiNodeKind.Button, new[] { new UiPropValue(UiProp.Label, 1) }) })));
        CheckThrows<ArgumentException>(
            "wire/encode-rejects-bool-outside-0-1",
            () => UiWire.Encode(new UiSubmitFrame(1, new UiSubmitOp[] { new UiSetProp(1, UiProp.Visible, 2) })));
        CheckThrows<ArgumentException>(
            "wire/encode-rejects-unknown-node-kind",
            () => UiWire.Encode(new UiSubmitFrame(1, new UiSubmitOp[] { new UiCreateNode(1, 0, (UiNodeKind)99, Array.Empty<UiPropValue>()) })));
        CheckThrows<ArgumentException>(
            "wire/encode-rejects-zero-serial",
            () => UiWire.Encode(new UiSubmitFrame(1, new UiSubmitOp[] { new UiSetProp(0, UiProp.X, 1) })));
        CheckThrows<ArgumentException>(
            "wire/encode-rejects-lone-surrogate",
            () => UiWire.Encode(new UiSubmitFrame(1, new UiSubmitOp[] { new UiSetText(1, UiProp.Label, "\uD800") })));
    }

    private static void RunHostRobustnessChecks()
    {
        Section("Reference host rejects invalid submit ops");
        var baseOps = new UiSubmitOp[]
        {
            new UiCreateNode(1, 0, UiNodeKind.Panel, new[] { new UiPropValue(UiProp.Width, 240), new UiPropValue(UiProp.Height, 120) }),
            new UiSetText(1, UiProp.Name, "panel"),
            new UiCreateNode(2, 1, UiNodeKind.Button, new[] { new UiPropValue(UiProp.X, 20), new UiPropValue(UiProp.Y, 52), new UiPropValue(UiProp.Width, 100), new UiPropValue(UiProp.Height, 32) }),
            new UiSetText(2, UiProp.Name, "button"),
            new UiSetText(2, UiProp.Label, "OK"),
        };
        var cases = new (string Label, UiSubmitFrame Frame)[]
        {
            ("Set on unknown serial", new UiSubmitFrame(2, new UiSubmitOp[] { new UiSetProp(99, UiProp.X, 1) })),
            ("duplicate Create serial", new UiSubmitFrame(2, new UiSubmitOp[] { new UiCreateNode(2, 0, UiNodeKind.Panel, Array.Empty<UiPropValue>()) })),
            ("Create with missing parent", new UiSubmitFrame(2, new UiSubmitOp[] { new UiCreateNode(3, 99, UiNodeKind.Panel, Array.Empty<UiPropValue>()) })),
            ("Create with unknown kind", new UiSubmitFrame(2, new UiSubmitOp[] { new UiCreateNode(3, 0, (UiNodeKind)99, Array.Empty<UiPropValue>()) })),
            ("Create with bool init 2", new UiSubmitFrame(2, new UiSubmitOp[] { new UiCreateNode(3, 0, UiNodeKind.Panel, new[] { new UiPropValue(UiProp.Visible, 2) }) })),
            ("Create with text prop init", new UiSubmitFrame(2, new UiSubmitOp[] { new UiCreateNode(3, 0, UiNodeKind.Panel, new[] { new UiPropValue(UiProp.Label, 1) }) })),
            ("Set numeric with text prop", new UiSubmitFrame(2, new UiSubmitOp[] { new UiSetProp(2, UiProp.Label, 1) })),
            ("SetText with numeric prop", new UiSubmitFrame(2, new UiSubmitOp[] { new UiSetText(2, UiProp.X, "x") })),
            ("SetText duplicate Name", new UiSubmitFrame(2, new UiSubmitOp[] { new UiSetText(2, UiProp.Name, "panel") })),
            ("SetText empty Name", new UiSubmitFrame(2, new UiSubmitOp[] { new UiSetText(2, UiProp.Name, "") })),
            ("Remove unknown serial", new UiSubmitFrame(2, new UiSubmitOp[] { new UiRemoveNode(99) })),
            ("null op", new UiSubmitFrame(2, new UiSubmitOp[] { null! })),
        };
        var problems = new List<string>();
        foreach (var (label, badFrame) in cases)
        {
            var host = new UiHeadlessHost(Width, Height);
            host.ApplySubmit(new UiSubmitFrame(1, baseOps));
            var nodesBefore = host.NodeCount;
            var paintBefore = Convert.ToHexString(UiWire.Encode(host.Paint(1)));
            var threw = false;
            var actual = "no exception";
            try
            {
                host.ApplySubmit(badFrame);
            }
            catch (InvalidOperationException)
            {
                threw = true;
            }
            catch (Exception ex)
            {
                actual = $"{ex.GetType().Name}: {ex.Message}";
            }
            if (!threw)
                problems.Add($"{label}: {actual}");
            else if (host.NodeCount != nodesBefore || Convert.ToHexString(UiWire.Encode(host.Paint(1))) != paintBefore)
                problems.Add($"{label}: host state changed after rejection");
        }
        Check(
            "host/rejects-invalid-single-ops-without-mutation",
            problems.Count == 0,
            problems.Count == 0 ? $"{cases.Length} invalid single-op frames rejected, host state unchanged" : string.Join("; ", problems));
    }

    private sealed record MvpFixture(UiNode Root, UiNode Title, UiNode Button, UiBridge Bridge, UiHeadlessHost Host);

    private static MvpFixture CreateMvp()
    {
        var root = new UiNode("panel", new UiRect(0, 0, Width, Height));
        var title = new UiNode("title", new UiRect(20, 20, 190, 24), "Shield");
        var button = new UiNode("button", new UiRect(20, 52, 100, 32), "Toggle")
        {
            StateTemplate = "veraui.button",
            Interactive = true,
            Focusable = true,
        };
        button.OnClick = node => node.Text = node.Text == "Toggle" ? "Toggled" : "Toggle";
        root.Add(title);
        root.Add(button);
        return new MvpFixture(root, title, button, new UiBridge(root), new UiHeadlessHost(Width, Height));
    }

    private static void RunMvpPointerScenario()
    {
        Section("MVP pointer path: panel + title text + Toggle button");
        var f = CreateMvp();
        f.Button.State = UiState.Normal;

        var (frame1, wire1) = Submit(f.Bridge, f.Host);
        _submit1Wire = wire1;
        var rootCreate = frame1.Ops[0] as UiCreateNode;
        var titleCreate = frame1.Ops[2] as UiCreateNode;
        var buttonCreate = frame1.Ops[5] as UiCreateNode;
        Check(
            "mvp/submit-first-frame-op-sequence",
            frame1.Frame == 1 && frame1.Ops.Count == 8 &&
            rootCreate is { Serial: 1, ParentSerial: 0, Kind: UiNodeKind.Panel } &&
            frame1.Ops[1] == new UiSetText(1, UiProp.Name, "panel") &&
            titleCreate is { Serial: 2, ParentSerial: 1, Kind: UiNodeKind.Text } &&
            frame1.Ops[3] == new UiSetText(2, UiProp.Name, "title") &&
            frame1.Ops[4] == new UiSetText(2, UiProp.Label, "Shield") &&
            buttonCreate is { Serial: 3, ParentSerial: 1, Kind: UiNodeKind.Button } &&
            frame1.Ops[6] == new UiSetText(3, UiProp.Name, "button") &&
            frame1.Ops[7] == new UiSetText(3, UiProp.Label, "Toggle"),
            $"frame=1 ops={frame1.Ops.Count} bytes={wire1.Length}");
        var expectedButtonInit = new[]
        {
            new UiPropValue(UiProp.X, 20), new UiPropValue(UiProp.Y, 52), new UiPropValue(UiProp.Width, 100), new UiPropValue(UiProp.Height, 32),
            new UiPropValue(UiProp.Visible, 1), new UiPropValue(UiProp.Enabled, 1), new UiPropValue(UiProp.Clickable, 1), new UiPropValue(UiProp.Hoverable, 1), new UiPropValue(UiProp.Focusable, 1),
        };
        Check(
            "mvp/submit-button-init-props",
            buttonCreate != null && buttonCreate.Init.SequenceEqual(expectedButtonInit),
            $"init={buttonCreate?.Init.Count} props");
        Check(
            "mvp/bridge-serials-and-lookup",
            f.Bridge.NodeCount == 3 &&
            f.Bridge.TryGetSerial(f.Root, out var rootSerial) && rootSerial == 1 &&
            f.Bridge.TryGetSerial(f.Title, out var titleSerial) && titleSerial == 2 &&
            f.Bridge.TryGetSerial(f.Button, out var buttonSerial) && buttonSerial == 3 &&
            f.Bridge.TryGetNode(3, out var resolved) && ReferenceEquals(resolved, f.Button) &&
            !f.Bridge.TryGetSerial(new UiNode("other", new UiRect(0, 0, 1, 1)), out _));
        var hostRoot = f.Host.FindNode(1);
        var hostTitle = f.Host.FindNode(2);
        var hostButton = f.Host.FindNode(3);
        Check(
            "mvp/host-retained-tree-and-properties",
            f.Host.NodeCount == 3 && f.Host.LastSubmitFrame == 1 &&
            hostRoot is { Name: "panel", Label: null, Kind: UiNodeKind.Panel, Clickable: false } &&
            hostRoot.Rect == new UiPixelRect(0, 0, Width, Height) &&
            hostTitle is { Name: "title", Label: "Shield", Kind: UiNodeKind.Text } &&
            hostTitle.Rect == new UiPixelRect(20, 20, 190, 24) &&
            hostButton is { Name: "button", Label: "Toggle", Kind: UiNodeKind.Button, Clickable: true, Hoverable: true, Focusable: true } &&
            hostButton.Rect == ButtonRect &&
            ReferenceEquals(f.Host.FindByName("button"), hostButton) && f.Host.FindByName("missing") == null,
            "names/labels/rects/flags decoded from VUI1");

        var normalFrame = f.Host.Paint(1);
        _normalPaintFrame = normalFrame;
        var expectedNormal = new[]
        {
            new UiPaintCommand(1, UiPaintOpKind.Fill, new UiPixelRect(0, 0, 240, 120), PanelColor),
            new UiPaintCommand(2, UiPaintOpKind.Text, new UiPixelRect(20, 20, 190, 24), White, "Shield"),
            new UiPaintCommand(3, UiPaintOpKind.Fill, ButtonRect, PanelColor),
            new UiPaintCommand(3, UiPaintOpKind.Text, ButtonRect, White, "Toggle"),
        };
        Check(
            "mvp/paint-normal-order-and-commands",
            normalFrame.Frame == 1 && normalFrame.Commands.SequenceEqual(expectedNormal),
            "Fill(panel), Text(Shield), Fill(button), Text(Toggle)");
        var normalBytes = UiWire.Encode(normalFrame);
        Remember("ui-headless-paint-normal.vui", normalBytes);
        Remember("ui-headless-submit-initial.vui", wire1);
        var normalDecoded = (UiPaintFrame)UiWire.Decode(normalBytes);
        Check(
            "mvp/paint-normal-wire-roundtrip",
            UiWire.Encode(normalDecoded).SequenceEqual(normalBytes) && normalDecoded.Commands.SequenceEqual(expectedNormal),
            $"paint frame bytes={normalBytes.Length}");

        var normalRgb = UiReferenceRenderer.RenderRgb(normalFrame, Width, Height, UiReferenceTheme.Default);
        var normalPpm = UiReferenceRenderer.RenderPpm(normalFrame, Width, Height, UiReferenceTheme.Default);
        _normalPpm = normalPpm;
        Remember("ui-headless-normal.ppm", normalPpm);
        Check(
            "mvp/ppm-normal-pixels",
            normalPpm.Length == 15 + Width * Height * 3 &&
            normalPpm.AsSpan(0, 15).SequenceEqual("P6\n240 120\n255\n"u8) &&
            PixelIs(normalRgb, Width, 0, 0, 64, 64, 64) &&       // panel background
            PixelIs(normalRgb, Width, 110, 60, 64, 64, 64) &&   // button normal fill
            PixelIs(normalRgb, Width, 22, 24, 255, 255, 255) && // 'S' of Shield
            PixelIs(normalRgb, Width, 20, 56, 255, 255, 255) && // 'T' of Toggle
            PixelIs(normalRgb, Width, 140, 56, 64, 64, 64),     // right side untouched panel
            $"ppm={normalPpm.Length} bytes");

        // Hover enter.
        f.Host.PointerMove(70, 60);
        var (hoverEv, _) = Poll(f.Host, f.Bridge, 1);
        Check(
            "mvp/hover-enter-event",
            hoverEv.Events.SequenceEqual(new[] { HoverEv(3, 1) }) && f.Host.HoverSerial == 3 && f.Host.PressedSerial == 0 &&
            ReferenceEquals(f.Bridge.Hover, f.Button) && f.Bridge.Clicks == 0 && f.Button.Text == "Toggle" && f.Host.PendingEventCount == 0,
            "Hover(ref=0x0005000000000003, value=1)");
        var hoverFrame = f.Host.Paint(2);
        var hoverRgb = UiReferenceRenderer.RenderRgb(hoverFrame, Width, Height, UiReferenceTheme.Default);
        var hoverPpm = UiReferenceRenderer.RenderPpm(hoverFrame, Width, Height, UiReferenceTheme.Default);
        _hoverPpm = hoverPpm;
        Remember("ui-headless-hover.ppm", hoverPpm);
        Check(
            "mvp/paint-hover-theme",
            hoverFrame.Commands.Count == 4 &&
            hoverFrame.Commands[2] == new UiPaintCommand(3, UiPaintOpKind.Fill, ButtonRect, HoverColor) &&
            hoverFrame.Commands[3] == new UiPaintCommand(3, UiPaintOpKind.Text, ButtonRect, White, "Toggle") &&
            PixelIs(hoverRgb, Width, 110, 60, 96, 96, 96),
            "button fill 96,96,96, label still Toggle");

        // Repeating the same move must not duplicate Hover events.
        f.Host.PointerMove(70, 60);
        f.Host.PointerMove(70, 60);
        var (stableEv, _) = Poll(f.Host, f.Bridge, 2);
        Check(
            "mvp/hover-stable-no-duplicate-events",
            stableEv.Events.Count == 0 && f.Host.HoverSerial == 3 && ReferenceEquals(f.Bridge.Hover, f.Button) && f.Host.PendingEventCount == 0);

        // Press: capture, focus-on-press, Pressed look.
        f.Host.PointerDown(70, 60);
        Check(
            "mvp/pointer-down-captures-button",
            f.Host.LeftDown && f.Host.PressedSerial == 3 && f.Host.FocusedSerial == 3 && f.Host.PendingEventCount == 1 && f.Bridge.Clicks == 0,
            "pressed=3 focused=3");
        var (pressEv, _) = Poll(f.Host, f.Bridge, 3);
        Check(
            "mvp/press-emits-focus-event",
            pressEv.Events.SequenceEqual(new[] { FocusEv(3) }) && ReferenceEquals(f.Bridge.Focused, f.Button) &&
            f.Bridge.Clicks == 0 && f.Button.Text == "Toggle",
            "FocusChanged(ref=button, value=1)");
        var pressedFrame = f.Host.Paint(3);
        var pressedRgb = UiReferenceRenderer.RenderRgb(pressedFrame, Width, Height, UiReferenceTheme.Default);
        var pressedPpm = UiReferenceRenderer.RenderPpm(pressedFrame, Width, Height, UiReferenceTheme.Default);
        _pressedPpm = pressedPpm;
        Remember("ui-headless-pressed.ppm", pressedPpm);
        Check(
            "mvp/paint-pressed-theme",
            pressedFrame.Commands.Count == 4 &&
            pressedFrame.Commands[2] == new UiPaintCommand(3, UiPaintOpKind.Fill, ButtonRect, PressedColor) &&
            pressedFrame.Commands[3] == new UiPaintCommand(3, UiPaintOpKind.Text, ButtonRect, White, "Toggle") &&
            PixelIs(pressedRgb, Width, 110, 60, 32, 32, 32) && f.Host.FindNode(3)!.Label == "Toggle",
            "button fill 32,32,32,host label unchanged before submit");

        // Release inside: Click event, OnClick runs, host still shows old label
        // until the extension submits its next frame.
        f.Host.PointerUp(70, 60);
        var (clickEv, clickWire) = Poll(f.Host, f.Bridge, 4);
        _clickEventWire = clickWire;
        Remember("ui-headless-events-click.vui", clickWire);
        Check(
            "mvp/release-inside-emits-click",
            clickEv.Events.SequenceEqual(new[] { ClickEv(3) }) && !f.Host.LeftDown && f.Host.PressedSerial == 0 &&
            f.Host.HoverSerial == 3 && f.Host.FocusedSerial == 3 && f.Host.PendingEventCount == 0,
            "Click(ref=button, value=-1)");
        Check(
            "mvp/click-dispatch-invokes-onclick",
            f.Bridge.Clicks == 1 && ReferenceEquals(f.Bridge.LastClicked, f.Button) && ReferenceEquals(f.Bridge.Hover, f.Button) &&
            ReferenceEquals(f.Bridge.Focused, f.Button) && f.Button.Text == "Toggled" && f.Host.FindNode(3)!.Label == "Toggle",
            $"button.Text={f.Button.Text}, host label before next submit={f.Host.FindNode(3)!.Label}");
        var afterReleaseFrame = f.Host.Paint(4);
        Check(
            "mvp/host-unchanged-until-next-submit",
            afterReleaseFrame.Commands[2] == new UiPaintCommand(3, UiPaintOpKind.Fill, ButtonRect, HoverColor) &&
            afterReleaseFrame.Commands[3] == new UiPaintCommand(3, UiPaintOpKind.Text, ButtonRect, White, "Toggle"),
            "paint still Hover + Toggle");

        var (frame2, wire2) = Submit(f.Bridge, f.Host);
        _submit2Wire = wire2;
        Remember("ui-headless-submit-toggled.vui", wire2);
        Check(
            "mvp/incremental-sync-emits-one-settext",
            frame2.Frame == 2 && frame2.Ops.Count == 1 && frame2.Ops[0] == new UiSetText(3, UiProp.Label, "Toggled") && wire2.Length == 39 &&
            f.Host.FindNode(3)!.Label == "Toggled" && f.Host.LastSubmitFrame == 2,
            $"frame=2 ops=1 SetText(button,Label,Toggled) bytes={wire2.Length}");
        var clickedFrame = f.Host.Paint(5);
        _clickedPaintFrame = clickedFrame;
        var clickedBytes = UiWire.Encode(clickedFrame);
        Remember("ui-headless-paint-clicked.vui", clickedBytes);
        var clickedRgb = UiReferenceRenderer.RenderRgb(clickedFrame, Width, Height, UiReferenceTheme.Default);
        var clickedPpm = UiReferenceRenderer.RenderPpm(clickedFrame, Width, Height, UiReferenceTheme.Default);
        _clickedPpm = clickedPpm;
        Remember("ui-headless-clicked.ppm", clickedPpm);
        Check(
            "mvp/paint-after-submit-shows-toggled",
            clickedFrame.Commands.Count == 4 &&
            clickedFrame.Commands[2] == new UiPaintCommand(3, UiPaintOpKind.Fill, ButtonRect, HoverColor) &&
            clickedFrame.Commands[3] == new UiPaintCommand(3, UiPaintOpKind.Text, ButtonRect, White, "Toggled") &&
            PixelIs(clickedRgb, Width, 110, 60, 96, 96, 96) &&
            PixelIs(clickedRgb, Width, 92, 56, 255, 255, 255) && // 7th glyph 'D' only exists in Toggled
            PixelIs(normalRgb, Width, 92, 56, 64, 64, 64),
            "fill hover 96,96,96; new 'D' glyph at x=92");

        var (frame3, wire3) = Submit(f.Bridge, f.Host);
        Check("mvp/unchanged-sync-is-empty", frame3.Frame == 3 && frame3.Ops.Count == 0 && wire3.Length == 20, "frame=3 ops=0 bytes=20");

        // Hover leave back to normal button look.
        f.Host.PointerMove(5, 110);
        var (leaveEv, _) = Poll(f.Host, f.Bridge, 6);
        var afterLeaveFrame = f.Host.Paint(6);
        var afterLeaveRgb = UiReferenceRenderer.RenderRgb(afterLeaveFrame, Width, Height, UiReferenceTheme.Default);
        Check(
            "mvp/hover-leave-event-and-normal-look",
            leaveEv.Events.SequenceEqual(new[] { HoverEv(3, 0) }) && f.Bridge.Hover == null && f.Host.HoverSerial == 0 &&
            afterLeaveFrame.Commands[2] == new UiPaintCommand(3, UiPaintOpKind.Fill, ButtonRect, PanelColor) &&
            afterLeaveFrame.Commands[3] == new UiPaintCommand(3, UiPaintOpKind.Text, ButtonRect, White, "Toggled") &&
            PixelIs(afterLeaveRgb, Width, 110, 60, 64, 64, 64),
            "Hover(ref=button, value=0); fill back to normal 64");

        // Press then drag out and release: no Click, no toggle.
        f.Host.PointerMove(70, 60);
        var (reenterEv, _) = Poll(f.Host, f.Bridge, 7);
        f.Host.PointerDown(70, 60);
        var pressedAtDown = f.Host.PressedSerial;
        var (cancelDownEv, _) = Poll(f.Host, f.Bridge, 8);
        var heldCancelFrame = f.Host.Paint(7);
        var heldCancelRgb = UiReferenceRenderer.RenderRgb(heldCancelFrame, Width, Height, UiReferenceTheme.Default);
        f.Host.PointerMove(220, 110);
        var (dragLeaveEv, _) = Poll(f.Host, f.Bridge, 9);
        var leftHeldFrame = f.Host.Paint(8);
        var leftHeldRgb = UiReferenceRenderer.RenderRgb(leftHeldFrame, Width, Height, UiReferenceTheme.Default);
        f.Host.PointerUp(220, 110);
        var (cancelUpEv, _) = Poll(f.Host, f.Bridge, 10);
        var cancelOk =
            reenterEv.Events.SequenceEqual(new[] { HoverEv(3, 1) }) &&
            cancelDownEv.Events.Count == 0 && pressedAtDown == 3 &&
            heldCancelFrame.Commands[2] == new UiPaintCommand(3, UiPaintOpKind.Fill, ButtonRect, PressedColor) &&
            PixelIs(heldCancelRgb, Width, 110, 60, 32, 32, 32) &&
            dragLeaveEv.Events.SequenceEqual(new[] { HoverEv(3, 0) }) &&
            leftHeldFrame.Commands[2] == new UiPaintCommand(3, UiPaintOpKind.Fill, ButtonRect, PanelColor) &&
            PixelIs(leftHeldRgb, Width, 110, 60, 64, 64, 64) &&
            cancelUpEv.Events.Count == 0 && !f.Host.LeftDown && f.Host.PressedSerial == 0 &&
            f.Bridge.Clicks == 1 && f.Button.Text == "Toggled" && f.Host.FindNode(3)!.Label == "Toggled";
        Check(
            "mvp/press-drag-out-cancels-click",
            cancelOk,
            "pressed look while held inside, normal after leaving; release outside emits no Click");

        // A second complete click toggles the label back.
        f.Host.PointerMove(70, 60);
        var (reenter2Ev, _) = Poll(f.Host, f.Bridge, 11);
        f.Host.PointerDown(70, 60);
        var (down2Ev, _) = Poll(f.Host, f.Bridge, 12);
        f.Host.PointerUp(70, 60);
        var (click2Ev, _) = Poll(f.Host, f.Bridge, 13);
        var (frame4, _) = Submit(f.Bridge, f.Host);
        Check(
            "mvp/second-click-toggles-back",
            reenter2Ev.Events.SequenceEqual(new[] { HoverEv(3, 1) }) && down2Ev.Events.Count == 0 &&
            click2Ev.Events.SequenceEqual(new[] { ClickEv(3) }) && f.Bridge.Clicks == 2 && f.Button.Text == "Toggle" &&
            frame4.Ops.Count == 1 && frame4.Ops[0] == new UiSetText(3, UiProp.Label, "Toggle") && f.Host.FindNode(3)!.Label == "Toggle",
            "clicks=2 text=Toggle");
    }

    private static void RunKeyboardScenario()
    {
        Section("MVP keyboard path: Tab focus + Enter activation");
        var f = CreateMvp();
        var (keyboardSubmit, _) = Submit(f.Bridge, f.Host);
        Check(
            "keyboard/fixture-submitted",
            keyboardSubmit.Frame == 1 && keyboardSubmit.Ops.Count == 8 && f.Host.NodeCount == 3 && f.Host.FindNode(3)!.Focusable,
            "3 nodes, toggle focusable");
        var beforeKeys = f.Host.Paint(1);

        f.Host.PressKey(UiKey.Enter);
        var (noFocusEv, _) = Poll(f.Host, f.Bridge, 1);
        Check(
            "keyboard/enter-without-focus-is-noop",
            noFocusEv.Events.Count == 0 && f.Host.FocusedSerial == 0 && f.Bridge.Focused == null && f.Bridge.Clicks == 0 && f.Button.Text == "Toggle",
            "no events, no activation");

        f.Host.PressKey(UiKey.Tab);
        var (tabEv, _) = Poll(f.Host, f.Bridge, 2);
        Check(
            "keyboard/background-tab-focuses-button",
            tabEv.Events.SequenceEqual(new[] { FocusEv(3) }) && f.Host.FocusedSerial == 3 && ReferenceEquals(f.Bridge.Focused, f.Button) &&
            f.Host.HoverSerial == 0 && f.Bridge.Hover == null && f.Bridge.Clicks == 0 && f.Button.Text == "Toggle",
            "FocusChanged(ref=button, value=1), no pointer involvement");
        var afterTab = f.Host.Paint(2);
        Check(
            "keyboard/focus-does-not-change-button-look",
            afterTab.Commands.SequenceEqual(beforeKeys.Commands) && afterTab.Commands[2] == new UiPaintCommand(3, UiPaintOpKind.Fill, ButtonRect, PanelColor),
            "focus is separate from hover/pressed theme look");
        f.Host.PressKey(UiKey.Tab);
        var (tabAgainEv, _) = Poll(f.Host, f.Bridge, 3);
        Check(
            "keyboard/tab-single-stop-wraps-to-itself",
            tabAgainEv.Events.Count == 0 && f.Host.FocusedSerial == 3 && ReferenceEquals(f.Bridge.Focused, f.Button),
            "no duplicate FocusChanged");

        f.Host.PressKey(UiKey.Enter);
        Check(
            "keyboard/enter-queues-click-on-focus",
            f.Host.FindNode(3)!.Label == "Toggle" && f.Host.PendingEventCount == 1 && f.Host.FocusedSerial == 3,
            "pending=1, host label still Toggle");
        var (keyClickEv, keyClickWire) = Poll(f.Host, f.Bridge, 4);
        Check(
            "keyboard/enter-emits-same-click-event",
            keyClickEv.Events.SequenceEqual(new[] { ClickEv(3) }) &&
            keyClickWire.AsSpan(UiProtocol.FrameHeaderSize, 4).SequenceEqual(new byte[] { 0, 0, 0, 0 }) &&
            f.Bridge.Clicks == 1 && ReferenceEquals(f.Bridge.LastClicked, f.Button) && ReferenceEquals(f.Bridge.Focused, f.Button) &&
            f.Button.Text == "Toggled" && f.Host.FindNode(3)!.Label == "Toggle",
            "Click(ref=button, value=-1), clicks=1 text=Toggled");
        var (frame2, _) = Submit(f.Bridge, f.Host);
        Check(
            "keyboard/submit-applies-toggled-label",
            frame2.Frame == 2 && frame2.Ops.Count == 1 && frame2.Ops[0] == new UiSetText(3, UiProp.Label, "Toggled") && f.Host.FindNode(3)!.Label == "Toggled");
        var keyFrame = f.Host.Paint(5);
        _keyboardPaintFrame = keyFrame;
        var keyRgb = UiReferenceRenderer.RenderRgb(keyFrame, Width, Height, UiReferenceTheme.Default);
        var keyPpm = UiReferenceRenderer.RenderPpm(keyFrame, Width, Height, UiReferenceTheme.Default);
        _keyboardPpm = keyPpm;
        Remember("ui-headless-keyboard-clicked.ppm", keyPpm);
        Check(
            "keyboard/paint-toggled-with-normal-fill",
            keyFrame.Commands.Count == 4 &&
            keyFrame.Commands[2] == new UiPaintCommand(3, UiPaintOpKind.Fill, ButtonRect, PanelColor) &&
            keyFrame.Commands[3] == new UiPaintCommand(3, UiPaintOpKind.Text, ButtonRect, White, "Toggled") &&
            PixelIs(keyRgb, Width, 110, 60, 64, 64, 64) && PixelIs(keyRgb, Width, 92, 56, 255, 255, 255),
            "fill normal 64 (not hover 96), label Toggled");

        f.Host.PressKey(UiKey.Enter);
        var (keyClick2Ev, _) = Poll(f.Host, f.Bridge, 6);
        var (frame3, _) = Submit(f.Bridge, f.Host);
        Check(
            "keyboard/second-enter-toggles-back",
            keyClick2Ev.Events.SequenceEqual(new[] { ClickEv(3) }) && f.Bridge.Clicks == 2 && f.Button.Text == "Toggle" &&
            frame3.Ops.Count == 1 && frame3.Ops[0] == new UiSetText(3, UiProp.Label, "Toggle") && f.Host.FindNode(3)!.Label == "Toggle" &&
            ReferenceEquals(f.Bridge.Focused, f.Button),
            "clicks=2 text=Toggle, focus retained");
    }

    private sealed class MultiFixture
    {
        public MultiFixture(UiNode root, UiNode title, UiNode buttonA, UiNode buttonB, UiBridge bridge, UiHeadlessHost host)
        {
            Root = root;
            Title = title;
            ButtonA = buttonA;
            ButtonB = buttonB;
            Bridge = bridge;
            Host = host;
        }

        public UiNode Root { get; }
        public UiNode Title { get; }
        public UiNode ButtonA { get; }
        public UiNode ButtonB { get; }
        public UiBridge Bridge { get; }
        public UiHeadlessHost Host { get; }
        public int ClicksA { get; set; }
        public int ClicksB { get; set; }
    }

    private static MultiFixture CreateMulti()
    {
        var root = new UiNode("panel", new UiRect(0, 0, Width, Height));
        var title = new UiNode("title", new UiRect(20, 20, 190, 24), "Shield");
        var buttonA = new UiNode("toggle", new UiRect(20, 52, 100, 32), "Toggle") { StateTemplate = "veraui.button", Interactive = true, Focusable = true };
        var buttonB = new UiNode("hold", new UiRect(140, 52, 80, 32), "HOLD") { StateTemplate = "veraui.button", Interactive = true, Focusable = true };
        root.Add(title);
        root.Add(buttonA);
        root.Add(buttonB);
        var fixture = new MultiFixture(root, title, buttonA, buttonB, new UiBridge(root), new UiHeadlessHost(Width, Height));
        buttonA.OnClick = node =>
        {
            fixture.ClicksA++;
            node.Text = node.Text == "Toggle" ? "Toggled" : "Toggle";
        };
        buttonB.OnClick = node =>
        {
            fixture.ClicksB++;
            node.Text = node.Text == "HOLD" ? "HELD" : "HOLD";
        };
        return fixture;
    }

    private static void RunMultiNodeScenario()
    {
        Section("Multi-node focus order, diff submit, disabled/hidden/culling, host remove");
        var f = CreateMulti();
        var (first, _) = Submit(f.Bridge, f.Host);
        Remember("ui-headless-multi-initial.vui", UiWire.Encode(first));
        Check(
            "multi/initial-submit-four-nodes",
            first.Frame == 1 && first.Ops.Count == 11 && f.Host.NodeCount == 4 &&
            f.Bridge.TryGetSerial(f.ButtonA, out var serialA) && serialA == 3 &&
            f.Bridge.TryGetSerial(f.ButtonB, out var serialB) && serialB == 4,
            "ops=11 nodes=4 serials root=1 title=2 toggle=3 hold=4");

        var initialPaint = f.Host.Paint(1);
        var initialRgb = UiReferenceRenderer.RenderRgb(initialPaint, Width, Height, UiReferenceTheme.Default);
        Check(
            "multi/paint-order-parent-then-children-insertion-order",
            initialPaint.Commands.Select(c => c.Node).SequenceEqual(new[] { 1, 2, 3, 3, 4, 4 }) &&
            initialPaint.Commands.Select(c => c.Kind).SequenceEqual(new[] { UiPaintOpKind.Fill, UiPaintOpKind.Text, UiPaintOpKind.Fill, UiPaintOpKind.Text, UiPaintOpKind.Fill, UiPaintOpKind.Text }) &&
            initialPaint.Commands[4] == new UiPaintCommand(4, UiPaintOpKind.Fill, SecondButtonRect, PanelColor) &&
            initialPaint.Commands[5] == new UiPaintCommand(4, UiPaintOpKind.Text, SecondButtonRect, White, "HOLD") &&
            PixelIs(initialRgb, Width, 140, 56, 255, 255, 255),
            "commands: panel, title, toggle(fill,text), hold(fill,text)");

        f.Host.PressKey(UiKey.Tab);
        var (tab1, _) = Poll(f.Host, f.Bridge, 2);
        var focusedAfter1 = f.Bridge.Focused;
        f.Host.PressKey(UiKey.Tab);
        var (tab2, _) = Poll(f.Host, f.Bridge, 3);
        var focusedAfter2 = f.Bridge.Focused;
        f.Host.PressKey(UiKey.Tab);
        var (tab3, _) = Poll(f.Host, f.Bridge, 4);
        var focusedAfter3 = f.Bridge.Focused;
        Check(
            "multi/tab-cycles-focusable-buttons-in-paint-order",
            tab1.Events.SequenceEqual(new[] { FocusEv(3) }) && ReferenceEquals(focusedAfter1, f.ButtonA) &&
            tab2.Events.SequenceEqual(new[] { FocusEv(4) }) && ReferenceEquals(focusedAfter2, f.ButtonB) &&
            tab3.Events.SequenceEqual(new[] { FocusEv(3) }) && ReferenceEquals(focusedAfter3, f.ButtonA) &&
            f.Host.FocusedSerial == 3,
            "focus: toggle(3) -> hold(4) -> toggle(3)");

        f.Host.PressKey(UiKey.BackTab);
        var (back1, _) = Poll(f.Host, f.Bridge, 5);
        var focusedBack1 = f.Bridge.Focused;
        f.Host.PressKey(UiKey.BackTab);
        var (back2, _) = Poll(f.Host, f.Bridge, 6);
        var focusedBack2 = f.Bridge.Focused;
        Check(
            "multi/backtab-moves-backwards",
            back1.Events.SequenceEqual(new[] { FocusEv(4) }) && ReferenceEquals(focusedBack1, f.ButtonB) &&
            back2.Events.SequenceEqual(new[] { FocusEv(3) }) && ReferenceEquals(focusedBack2, f.ButtonA) &&
            f.Host.FocusedSerial == 3,
            "BackTab: toggle -> hold -> toggle");

        f.Host.PressKey(UiKey.Enter);
        var (enterA, _) = Poll(f.Host, f.Bridge, 7);
        Check(
            "multi/enter-activates-only-focused-button",
            enterA.Events.SequenceEqual(new[] { ClickEv(3) }) && f.ClicksA == 1 && f.ClicksB == 0 &&
            f.ButtonA.Text == "Toggled" && f.ButtonB.Text == "HOLD" && f.Bridge.Clicks == 1 &&
            ReferenceEquals(f.Bridge.LastClicked, f.ButtonA) && ReferenceEquals(f.Bridge.Focused, f.ButtonA),
            "ClicksA=1 ClicksB=0 text=Toggled");
        var (diffLabel, _) = Submit(f.Bridge, f.Host);
        Check(
            "multi/diff-submits-only-changed-label",
            diffLabel.Frame == 2 && diffLabel.Ops.Count == 1 && diffLabel.Ops[0] == new UiSetText(3, UiProp.Label, "Toggled") &&
            f.Host.FindNode(3)!.Label == "Toggled" && f.Host.FindNode(4)!.Label == "HOLD",
            "frame=2 ops=1");

        // Disable the focused button: one Set op, focus is cleared, theme is Disabled.
        f.ButtonA.Enabled = false;
        var (diffDisable, _) = Submit(f.Bridge, f.Host);
        var (reconcileEv, _) = Poll(f.Host, f.Bridge, 8);
        var disabledFrame = f.Host.Paint(9);
        var disabledRgb = UiReferenceRenderer.RenderRgb(disabledFrame, Width, Height, UiReferenceTheme.Default);
        var disabledPpm = UiReferenceRenderer.RenderPpm(disabledFrame, Width, Height, UiReferenceTheme.Default);
        _disabledPpm = disabledPpm;
        Remember("ui-headless-disabled.ppm", disabledPpm);
        Remember("ui-headless-paint-disabled.vui", UiWire.Encode(disabledFrame));
        Check(
            "multi/disable-diff-and-focus-clear",
            diffDisable.Frame == 3 && diffDisable.Ops.Count == 1 && diffDisable.Ops[0] == new UiSetProp(3, UiProp.Enabled, 0) &&
            reconcileEv.Events.SequenceEqual(new[] { FocusEv(0) }) && f.Bridge.Focused == null && f.Host.FocusedSerial == 0,
            "Set(3,Enabled,0) then FocusChanged(ref=0,value=0)");
        Check(
            "multi/disabled-button-theme",
            disabledFrame.Commands.Count == 6 &&
            disabledFrame.Commands[2] == new UiPaintCommand(3, UiPaintOpKind.Fill, ButtonRect, DisabledButtonColor) &&
            disabledFrame.Commands[3] == new UiPaintCommand(3, UiPaintOpKind.Text, ButtonRect, DisabledTextColor, "Toggled", Align: 0, Enabled: false) &&
            disabledFrame.Commands[4] == new UiPaintCommand(4, UiPaintOpKind.Fill, SecondButtonRect, PanelColor) &&
            disabledFrame.Commands[5] == new UiPaintCommand(4, UiPaintOpKind.Text, SecondButtonRect, White, "HOLD") &&
            PixelIs(disabledRgb, Width, 110, 60, 40, 40, 40) && PixelIs(disabledRgb, Width, 92, 56, 140, 140, 140),
            "disabled fill 40,40,40; disabled text 140,140,140; other button unchanged");

        // Hover still reports events for disabled Hoverable nodes, but pressing does nothing.
        f.Host.PointerMove(70, 60);
        var (disHoverEv, _) = Poll(f.Host, f.Bridge, 10);
        var hoverOnDisabled = ReferenceEquals(f.Bridge.Hover, f.ButtonA);
        f.Host.PointerDown(70, 60);
        var (disDownEv, _) = Poll(f.Host, f.Bridge, 11);
        var heldDisabledFrame = f.Host.Paint(10);
        var heldDisabledRgb = UiReferenceRenderer.RenderRgb(heldDisabledFrame, Width, Height, UiReferenceTheme.Default);
        f.Host.PointerUp(70, 60);
        var (disUpEv, _) = Poll(f.Host, f.Bridge, 12);
        Check(
            "multi/disabled-button-ignores-pointer-activation",
            disHoverEv.Events.SequenceEqual(new[] { HoverEv(3, 1) }) && hoverOnDisabled &&
            disDownEv.Events.Count == 0 && disUpEv.Events.Count == 0 && !f.Host.LeftDown && f.Host.PressedSerial == 0 &&
            f.Host.FocusedSerial == 0 && f.Bridge.Clicks == 1 && f.ClicksA == 1 && f.ButtonA.Text == "Toggled" &&
            heldDisabledFrame.Commands[2] == new UiPaintCommand(3, UiPaintOpKind.Fill, ButtonRect, DisabledButtonColor) &&
            PixelIs(heldDisabledRgb, Width, 110, 60, 40, 40, 40),
            "Hover reported while disabled, Disabled look beats Hover, no Click");
        f.Host.PointerMove(5, 110);
        var (disLeaveEv, _) = Poll(f.Host, f.Bridge, 13);
        Check("multi/hover-leave-disabled", disLeaveEv.Events.SequenceEqual(new[] { HoverEv(3, 0) }) && f.Bridge.Hover == null);

        f.ButtonA.Enabled = true;
        var (diffEnable, _) = Submit(f.Bridge, f.Host);
        var (afterEnableEv, _) = Poll(f.Host, f.Bridge, 14);
        var afterEnableFrame = f.Host.Paint(11);
        Check(
            "multi/reenable-restores-normal-look",
            diffEnable.Ops.Count == 1 && diffEnable.Ops[0] == new UiSetProp(3, UiProp.Enabled, 1) && afterEnableEv.Events.Count == 0 &&
            afterEnableFrame.Commands[2] == new UiPaintCommand(3, UiPaintOpKind.Fill, ButtonRect, PanelColor) &&
            afterEnableFrame.Commands[3] == new UiPaintCommand(3, UiPaintOpKind.Text, ButtonRect, White, "Toggled") &&
            PixelIs(UiReferenceRenderer.RenderRgb(afterEnableFrame, Width, Height, UiReferenceTheme.Default), Width, 110, 60, 64, 64, 64),
            "Set(3,Enabled,1), no events");

        // Tab to both enabled buttons again, then hide the focused one.
        f.Host.PressKey(UiKey.Tab);
        var (tabA, _) = Poll(f.Host, f.Bridge, 15);
        f.Host.PressKey(UiKey.Tab);
        var (tabB, _) = Poll(f.Host, f.Bridge, 16);
        Check(
            "multi/tab-reaches-reenabled-then-second-button",
            tabA.Events.SequenceEqual(new[] { FocusEv(3) }) && tabB.Events.SequenceEqual(new[] { FocusEv(4) }) &&
            ReferenceEquals(f.Bridge.Focused, f.ButtonB) && f.Host.FocusedSerial == 4,
            "focus: toggle -> hold");
        f.ButtonB.Visible = false;
        var (diffHide, _) = Submit(f.Bridge, f.Host);
        var (hideEv, _) = Poll(f.Host, f.Bridge, 17);
        var hiddenFrame = f.Host.Paint(18);
        var hiddenRgb = UiReferenceRenderer.RenderRgb(hiddenFrame, Width, Height, UiReferenceTheme.Default);
        Check(
            "multi/hide-diff-clears-focus",
            diffHide.Frame == 5 && diffHide.Ops.Count == 1 && diffHide.Ops[0] == new UiSetProp(4, UiProp.Visible, 0) &&
            hideEv.Events.SequenceEqual(new[] { FocusEv(0) }) && f.Bridge.Focused == null && f.Host.FocusedSerial == 0,
            "Set(4,Visible,0) then FocusChanged(ref=0,value=0)");
        Check(
            "multi/hidden-button-not-painted-not-hovered",
            hiddenFrame.Commands.Count == 4 && hiddenFrame.Commands.Select(c => c.Node).SequenceEqual(new[] { 1, 2, 3, 3 }) &&
            !hiddenFrame.Commands.Any(c => c.Node == 4) &&
            PixelIs(hiddenRgb, Width, 140, 56, 64, 64, 64) && // 'H' of HOLD gone: panel colour
            PixelIs(disabledRgb, Width, 140, 56, 255, 255, 255), // was visible before
            "no node-4 commands; HOLD text replaced by panel colour");

        f.Host.PointerMove(180, 68);
        var (hiddenHoverEv, _) = Poll(f.Host, f.Bridge, 19);
        Check(
            "multi/hidden-button-not-a-hover-target",
            hiddenHoverEv.Events.Count == 0 && f.Host.HoverSerial == 0 && f.Bridge.Hover == null,
            "pointer over hidden hold rect emits nothing");

        f.Host.PressKey(UiKey.Tab);
        var (tabOnlyA, _) = Poll(f.Host, f.Bridge, 20);
        f.Host.PressKey(UiKey.Enter);
        var (enterA2, _) = Poll(f.Host, f.Bridge, 21);
        var (diffToggleBack, _) = Submit(f.Bridge, f.Host);
        Check(
            "multi/hidden-button-skipped-by-tab-and-enter",
            tabOnlyA.Events.SequenceEqual(new[] { FocusEv(3) }) && ReferenceEquals(f.Bridge.Focused, f.ButtonA) &&
            enterA2.Events.SequenceEqual(new[] { ClickEv(3) }) && f.ClicksA == 2 && f.ClicksB == 0 &&
            f.ButtonA.Text == "Toggle" && f.ButtonB.Text == "HOLD" && f.Bridge.Clicks == 2 &&
            diffToggleBack.Ops.Count == 1 && diffToggleBack.Ops[0] == new UiSetText(3, UiProp.Label, "Toggle") &&
            f.Host.FindNode(3)!.Label == "Toggle",
            "Tab -> toggle, Enter -> ClicksA=2, text toggled back to Toggle");

        // Show the second button again: paint order and HOLD text return.
        f.ButtonB.Visible = true;
        var (diffShow, _) = Submit(f.Bridge, f.Host);
        var (showEv, _) = Poll(f.Host, f.Bridge, 22);
        var shownFrame = f.Host.Paint(23);
        Check(
            "multi/reshow-restores-paint",
            diffShow.Ops.Count == 1 && diffShow.Ops[0] == new UiSetProp(4, UiProp.Visible, 1) && showEv.Events.Count == 0 &&
            shownFrame.Commands.Count == 6 &&
            shownFrame.Commands[4] == new UiPaintCommand(4, UiPaintOpKind.Fill, SecondButtonRect, PanelColor) &&
            shownFrame.Commands[5] == new UiPaintCommand(4, UiPaintOpKind.Text, SecondButtonRect, White, "HOLD") &&
            PixelIs(UiReferenceRenderer.RenderRgb(shownFrame, Width, Height, UiReferenceTheme.Default), Width, 140, 56, 255, 255, 255),
            "node 4 fill+text appended after toggle");

        // Move the first button outside the viewport: X/Y diff, both its commands culled.
        f.ButtonA.Rect = new UiRect(300, 200, 100, 32);
        var (diffMove, _) = Submit(f.Bridge, f.Host);
        var (moveEv, _) = Poll(f.Host, f.Bridge, 24);
        var culledFrame = f.Host.Paint(25);
        var culledRgb = UiReferenceRenderer.RenderRgb(culledFrame, Width, Height, UiReferenceTheme.Default);
        Check(
            "multi/rect-update-and-viewport-culling",
            diffMove.Ops.Count == 2 && diffMove.Ops[0] == new UiSetProp(3, UiProp.X, 300) && diffMove.Ops[1] == new UiSetProp(3, UiProp.Y, 200) &&
            moveEv.Events.Count == 0 &&
            culledFrame.Commands.Count == 4 && culledFrame.Commands.Select(c => c.Node).SequenceEqual(new[] { 1, 2, 4, 4 }) &&
            !culledFrame.Commands.Any(c => c.Node == 3) &&
            PixelIs(culledRgb, Width, 110, 60, 64, 64, 64),
            "only X/Y changed; offscreen toggle fill+text omitted");

        // Adding a descendant later creates only the new node with a stable parent.
        var g = CreateMulti();
        Submit(g.Bridge, g.Host);
        var badge = new UiNode("badge", new UiRect(200, 20, 30, 20), "OK");
        g.Root.Add(badge);
        var (addFrame, _) = Submit(g.Bridge, g.Host);
        var addPaint = g.Host.Paint(2);
        Check(
            "multi/incremental-create-for-new-child",
            addFrame.Frame == 2 && addFrame.Ops.Count == 3 &&
            addFrame.Ops[0] is UiCreateNode { Serial: 5, ParentSerial: 1, Kind: UiNodeKind.Text } &&
            addFrame.Ops[1] == new UiSetText(5, UiProp.Name, "badge") && addFrame.Ops[2] == new UiSetText(5, UiProp.Label, "OK") &&
            g.Host.NodeCount == 5 && g.Host.FindByName("badge")?.Serial == 5 &&
            g.Bridge.TryGetSerial(g.ButtonA, out var stillA) && stillA == 3 && g.Bridge.TryGetSerial(g.ButtonB, out var stillB) && stillB == 4 &&
            addPaint.Commands.Count == 7 && addPaint.Commands[6] == new UiPaintCommand(5, UiPaintOpKind.Text, new UiPixelRect(200, 20, 30, 20), White, "OK") &&
            UiReferenceRenderer.RenderRgb(addPaint, Width, Height, UiReferenceTheme.Default).Length == Width * Height * 3,
            "ops: Create(5,parent=1,Text) + Name + Label; existing serials 3/4 stable");

        // Host Remove semantics (the prototype UiNode has no detach API, so
        // Remove is exercised directly on the host wire path).
        var r = CreateMulti();
        Submit(r.Bridge, r.Host);
        r.Host.PointerMove(180, 68);
        var removeB = (UiSubmitFrame)UiWire.Decode(UiWire.Encode(new UiSubmitFrame(50, new UiSubmitOp[] { new UiRemoveNode(4) })));
        r.Host.ApplySubmit(removeB);
        var (removedEv, _) = Poll(r.Host, r.Bridge, 51);
        var afterRemovePaint = r.Host.Paint(52);
        Check(
            "host/remove-notifies-hover-leave-and-culls",
            removedEv.Events.SequenceEqual(new[] { HoverEv(4, 1), HoverEv(4, 0) }) && r.Bridge.Hover == null && r.Host.HoverSerial == 0 &&
            r.Host.NodeCount == 3 && afterRemovePaint.Commands.Count == 4 &&
            afterRemovePaint.Commands.Select(c => c.Node).SequenceEqual(new[] { 1, 2, 3, 3 }),
            "queued enter + reconcile leave; hold removed; remaining nodes painted");
        CheckThrows<InvalidOperationException>(
            "host/remove-unknown-serial-throws",
            () => r.Host.ApplySubmit(new UiSubmitFrame(53, new UiSubmitOp[] { new UiRemoveNode(99) })));
        r.Host.ApplySubmit(new UiSubmitFrame(54, new UiSubmitOp[] { new UiRemoveNode(1) }));
        Check(
            "host/remove-parent-removes-subtree",
            r.Host.NodeCount == 0 && r.Host.Paint(55).Commands.Count == 0 && r.Host.PendingEventCount == 0,
            "root removal drops all remaining descendants");
    }

    private static void RunTransactionRollbackChecks()
    {
        Section("Sync transaction rollback: failed Sync consumes no frame or serial");
        var root = new UiNode("", new UiRect(0, 0, Width, Height));
        var title = new UiNode("title", new UiRect(20, 20, 190, 24), "Shield");
        root.Add(title);
        var bridge = new UiBridge(root);

        var firstThrew = false;
        try
        {
            bridge.Sync();
        }
        catch (InvalidOperationException)
        {
            firstThrew = true;
        }
        Check(
            "rollback/first-sync-failure-throws-and-consumes-nothing",
            firstThrew && bridge.Frame == 0 && bridge.NodeCount == 0 &&
            !bridge.TryGetSerial(root, out _) && !bridge.TryGetSerial(title, out _),
            $"frame={bridge.Frame} nodes={bridge.NodeCount}");

        root.Name = "panel";
        var first = bridge.Sync();
        Check(
            "rollback/retry-after-first-failure-starts-at-frame-1-serial-1",
            first.Frame == 1 && bridge.Frame == 1 &&
            first.Ops.Count == 5 &&
            first.Ops[0] is UiCreateNode { Serial: 1, ParentSerial: 0, Kind: UiNodeKind.Panel } &&
            first.Ops[1] == new UiSetText(1, UiProp.Name, "panel") &&
            first.Ops[2] is UiCreateNode { Serial: 2, ParentSerial: 1, Kind: UiNodeKind.Text } &&
            first.Ops[3] == new UiSetText(2, UiProp.Name, "title") &&
            first.Ops[4] == new UiSetText(2, UiProp.Label, "Shield") &&
            bridge.TryGetSerial(root, out var rootSerial) && rootSerial == 1 &&
            bridge.TryGetSerial(title, out var titleSerial) && titleSerial == 2 &&
            bridge.NodeCount == 2,
            "frame=1 serials panel=1 title=2");

        var host = new UiHeadlessHost(Width, Height);
        host.ApplySubmit((UiSubmitFrame)UiWire.Decode(UiWire.Encode(first)));
        var extra = new UiNode("extra", new UiRect(100, 70, 80, 24), "OK");
        var bad = new UiNode("", new UiRect(20, 52, 100, 32), "Bad") { Interactive = true };
        root.Add(extra);
        root.Add(bad);
        var midThrew = false;
        try
        {
            bridge.Sync();
        }
        catch (InvalidOperationException)
        {
            midThrew = true;
        }
        Check(
            "rollback/mid-session-failure-leaves-frame-serial-mappings-untouched",
            midThrew && bridge.Frame == 1 && bridge.NodeCount == 2 &&
            !bridge.TryGetSerial(extra, out _) && !bridge.TryGetSerial(bad, out _) &&
            host.NodeCount == 2,
            $"frame={bridge.Frame} bridgeNodes={bridge.NodeCount} hostNodes={host.NodeCount}");

        bad.Name = "bad";
        var retry = bridge.Sync();
        var retryKindSequence = new[] { typeof(UiCreateNode), typeof(UiSetText), typeof(UiSetText), typeof(UiCreateNode), typeof(UiSetText), typeof(UiSetText) };
        Check(
            "rollback/retry-continues-contiguously-at-frame-2-serial-3",
            retry.Frame == 2 && bridge.Frame == 2 && retry.Ops.Count == 6 &&
            retry.Ops[0] is UiCreateNode { Serial: 3, ParentSerial: 1, Kind: UiNodeKind.Text } &&
            retry.Ops[1] == new UiSetText(3, UiProp.Name, "extra") &&
            retry.Ops[2] == new UiSetText(3, UiProp.Label, "OK") &&
            retry.Ops[3] is UiCreateNode { Serial: 4, ParentSerial: 1, Kind: UiNodeKind.Button } &&
            retry.Ops[4] == new UiSetText(4, UiProp.Name, "bad") &&
            retry.Ops[5] == new UiSetText(4, UiProp.Label, "Bad") &&
            retry.Ops.Select(op => op.GetType()).SequenceEqual(retryKindSequence) &&
            bridge.NodeCount == 4 &&
            bridge.TryGetSerial(extra, out var extraSerial) && extraSerial == 3 &&
            bridge.TryGetSerial(bad, out var badSerial) && badSerial == 4,
            "frame=2 serials extra=3 bad=4 (no gap)");
        host.ApplySubmit((UiSubmitFrame)UiWire.Decode(UiWire.Encode(retry)));
        var paint = host.Paint(3);
        Check(
            "rollback/retry-frame-applies-cleanly",
            host.NodeCount == 4 && host.FindByName("extra")?.Serial == 3 && host.FindByName("bad")?.Serial == 4 &&
            paint.Commands.Count == 5 &&
            paint.Commands.Select(c => c.Node).SequenceEqual(new[] { 1, 2, 3, 4, 4 }) &&
            paint.Commands[2] == new UiPaintCommand(3, UiPaintOpKind.Text, new UiPixelRect(100, 70, 80, 24), White, "OK") &&
            paint.Commands[4] == new UiPaintCommand(4, UiPaintOpKind.Text, new UiPixelRect(20, 52, 100, 32), White, "Bad"),
            "host nodes 4; paint panel/title/extra/bad");
    }

    private static void RunGhostAndDetachChecks()
    {
        Section("Ghost nodes: stale events rejected, Remove emitted, names reused");
        var a = CreateMvp();
        var (aFirst, _) = Submit(a.Bridge, a.Host);
        var oldButton = a.Button;
        var removedFromChildren = RemoveChildDirectly(a.Root, oldButton);
        var staleClick = ClickEv(3);
        var staleAcceptedBeforeSync = a.Bridge.Dispatch(staleClick);
        Check(
            "ghost/externally-removed-node-stale-click-rejected-before-sync",
            aFirst.Frame == 1 && removedFromChildren && !staleAcceptedBeforeSync &&
            a.Bridge.Clicks == 0 && oldButton.Text == "Toggle" &&
            !a.Bridge.TryGetSerial(oldButton, out _) && !a.Bridge.TryGetNode(3, out _) &&
            a.Bridge.NodeCount == 3 && a.Host.NodeCount == 3 && a.Host.FindNode(3) != null,
            "stale Click(ref=3) rejected; host still holds node until Sync emits Remove");

        // Add the same-named replacement BEFORE Sync: Remove must precede Create.
        var replacementClicks = 0;
        var replacement = new UiNode("button", new UiRect(20, 52, 100, 32), "Retry") { Interactive = true, Focusable = true };
        replacement.OnClick = node =>
        {
            replacementClicks++;
            node.Text = "Clicked";
        };
        a.Root.Add(replacement);
        var (aSecond, _) = Submit(a.Bridge, a.Host);
        Check(
            "ghost/sync-emits-remove-then-create-reusing-name",
            aSecond.Frame == 2 && aSecond.Ops.Count == 4 &&
            aSecond.Ops[0] == new UiRemoveNode(3) &&
            aSecond.Ops[1] is UiCreateNode { Serial: 4, ParentSerial: 1, Kind: UiNodeKind.Button } &&
            aSecond.Ops[2] == new UiSetText(4, UiProp.Name, "button") &&
            aSecond.Ops[3] == new UiSetText(4, UiProp.Label, "Retry"),
            "ops: Remove(3), Create(4,parent=1,Button), Name 'button', Label 'Retry'");
        Check(
            "ghost/host-state-after-replacement-sync",
            a.Host.NodeCount == 3 && a.Host.FindNode(3) == null && a.Host.FindByName("button")?.Serial == 4 &&
            a.Host.FindNode(4)?.Label == "Retry" && a.Bridge.NodeCount == 3 &&
            !a.Bridge.TryGetSerial(oldButton, out _) && !a.Bridge.TryGetNode(3, out _) &&
            a.Bridge.TryGetSerial(replacement, out var replacementSerial) && replacementSerial == 4 &&
            a.Bridge.TryGetNode(4, out var resolvedReplacement) && ReferenceEquals(resolvedReplacement, replacement),
            "old serial 3 pruned; name 'button' now owned by serial 4");
        var ghostPaint = a.Host.Paint(2);
        Check(
            "ghost/paint-shows-replacement-only",
            ghostPaint.Commands.Count == 4 &&
            ghostPaint.Commands[2] == new UiPaintCommand(4, UiPaintOpKind.Fill, ButtonRect, PanelColor) &&
            ghostPaint.Commands[3] == new UiPaintCommand(4, UiPaintOpKind.Text, ButtonRect, White, "Retry") &&
            !ghostPaint.Commands.Any(c => c.Node == 3),
            "node-3 commands gone; node-4 Retry fill+text present");
        var staleAfterSync = a.Bridge.Dispatch(staleClick);
        var replacementAccepted = a.Bridge.Dispatch(ClickEv(4));
        Check(
            "ghost/stale-click-still-rejected-new-node-click-accepted",
            !staleAfterSync && replacementAccepted && a.Bridge.Clicks == 1 && replacementClicks == 1 &&
            replacement.Text == "Clicked" && oldButton.Text == "Toggle" &&
            ReferenceEquals(a.Bridge.LastClicked, replacement),
            "old OnClick not invoked; replacement OnClick invoked; Clicks=1");
        a.Bridge.Dispatch(new UiClientEvent(UiEventKind.Hover, 0, UiNodeRefs.Create(3), -1, 1));
        a.Bridge.Dispatch(new UiClientEvent(UiEventKind.FocusChanged, 0, UiNodeRefs.Create(3), -1, 1));
        Check(
            "ghost/stale-hover-focus-events-ignored",
            a.Bridge.Hover == null && a.Bridge.Focused == null,
            "ghost Hover enter and FocusChanged(ref=3) ignored");

        // Detach API: immediate stale rejection/state clearing, Remove next Sync.
        var g = CreateMulti();
        Submit(g.Bridge, g.Host);
        g.Host.PointerMove(180, 68);
        var (gHoverEv, _) = Poll(g.Host, g.Bridge, 2);
        g.Host.PointerDown(180, 68);
        var (gFocusEv, _) = Poll(g.Host, g.Bridge, 3);
        g.Host.PointerUp(180, 68);
        var (gClickEv, _) = Poll(g.Host, g.Bridge, 4);
        Check(
            "detach/fixture-has-active-hover-focus-click",
            gHoverEv.Events.SequenceEqual(new[] { HoverEv(4, 1) }) &&
            gFocusEv.Events.SequenceEqual(new[] { FocusEv(4) }) &&
            gClickEv.Events.SequenceEqual(new[] { ClickEv(4) }) &&
            g.ClicksB == 1 && g.Bridge.Clicks == 1 && g.ButtonB.Text == "HELD" &&
            ReferenceEquals(g.Bridge.Hover, g.ButtonB) && ReferenceEquals(g.Bridge.Focused, g.ButtonB) &&
            ReferenceEquals(g.Bridge.LastClicked, g.ButtonB) &&
            g.Host.HoverSerial == 4 && g.Host.FocusedSerial == 4 && g.Host.PressedSerial == 0,
            "hold clicked; hover/focus/lastClicked all point at hold");
        var detached = g.Bridge.Detach(g.ButtonB);
        var detachedAgain = g.Bridge.Detach(g.ButtonB);
        var staleDetachedClick = g.Bridge.Dispatch(ClickEv(4));
        Check(
            "detach/immediate-state-cleared-and-stale-click-rejected",
            detached && !detachedAgain && !staleDetachedClick &&
            g.ClicksB == 1 && g.Bridge.Clicks == 1 && g.ButtonB.Text == "HELD" &&
            g.Bridge.Hover == null && g.Bridge.Focused == null && g.Bridge.LastClicked == null &&
            !g.Bridge.TryGetSerial(g.ButtonB, out _) && !g.Bridge.TryGetNode(4, out _) &&
            g.Bridge.NodeCount == 4 && g.Host.NodeCount == 4 && g.Host.FindNode(4) != null,
            "Detach true then false; stale Click/Focus/Hover rejected; host still holds node until Sync");
        CheckThrows<InvalidOperationException>("detach/root-is-rejected", () => g.Bridge.Detach(g.Root));
        Check(
            "detach/unattached-node-returns-false",
            !g.Bridge.Detach(new UiNode("orphan", new UiRect(0, 0, 10, 10))),
            "node outside Root is not marked detached");
        var (gSecond, _) = Submit(g.Bridge, g.Host);
        Check(
            "detach/sync-emits-remove-for-old-serial",
            gSecond.Frame == 2 && gSecond.Ops.Count == 1 && gSecond.Ops[0] == new UiRemoveNode(4) &&
            g.Bridge.NodeCount == 3 && g.Host.NodeCount == 3 && g.Host.FindNode(4) == null &&
            !g.Bridge.TryGetSerial(g.ButtonB, out _) && !g.Bridge.TryGetNode(4, out _),
            "frame=2 ops=[Remove(4)]; host and bridge drop serial 4");
        var (gReconcileEv, _) = Poll(g.Host, g.Bridge, 5);
        Check(
            "detach/host-reconcile-events-remain-benign",
            gReconcileEv.Events.SequenceEqual(new[] { HoverEv(4, 0), FocusEv(0) }) &&
            g.Host.HoverSerial == 0 && g.Host.FocusedSerial == 0 &&
            g.Bridge.Hover == null && g.Bridge.Focused == null,
            "host queues Hover leave(ref=4)+FocusChanged(ref=0); bridge already clean");
        var gPaint = g.Host.Paint(6);
        Check(
            "detach/host-paint-omits-detached-node",
            gPaint.Commands.Count == 4 && gPaint.Commands.Select(c => c.Node).SequenceEqual(new[] { 1, 2, 3, 3 }) &&
            !gPaint.Commands.Any(c => c.Node == 4),
            "paint only panel/title/toggle");
        var recycledClicks = 0;
        var recycled = new UiNode("hold", new UiRect(140, 52, 80, 32), "NEW") { Interactive = true, Focusable = true };
        recycled.OnClick = node =>
        {
            recycledClicks++;
            node.Text = "DONE";
        };
        g.Root.Add(recycled);
        var (gThird, _) = Submit(g.Bridge, g.Host);
        Check(
            "detach/name-reused-by-new-serial-after-remove",
            gThird.Frame == 3 && gThird.Ops.Count == 3 &&
            gThird.Ops[0] is UiCreateNode { Serial: 5, ParentSerial: 1, Kind: UiNodeKind.Button } &&
            gThird.Ops[1] == new UiSetText(5, UiProp.Name, "hold") &&
            gThird.Ops[2] == new UiSetText(5, UiProp.Label, "NEW") &&
            g.Host.NodeCount == 4 && g.Host.FindByName("hold")?.Serial == 5 && g.Bridge.NodeCount == 4 &&
            g.Bridge.TryGetSerial(recycled, out var recycledSerial) && recycledSerial == 5 &&
            !g.Bridge.TryGetSerial(g.ButtonB, out _),
            "new serial 5 reuses name 'hold' after Remove(4) was applied");
        var recycledClickAccepted = g.Bridge.Dispatch(ClickEv(5));
        Check(
            "detach/reused-name-click-targets-new-node",
            recycledClickAccepted && recycledClicks == 1 && recycled.Text == "DONE" &&
            g.ButtonB.Text == "HELD" && g.ClicksB == 1 && g.Bridge.Clicks == 2 &&
            ReferenceEquals(g.Bridge.LastClicked, recycled),
            "new callback ran; detached old callback untouched");

        // Detaching a parent emits only the topmost Remove and frees all names.
        var sRoot = new UiNode("panel", new UiRect(0, 0, Width, Height));
        var group = new UiNode("group", new UiRect(10, 10, 100, 80));
        var inner = new UiNode("inner", new UiRect(20, 20, 60, 20), "IN");
        group.Add(inner);
        sRoot.Add(group);
        var sBridge = new UiBridge(sRoot);
        var sHost = new UiHeadlessHost(Width, Height);
        var (sFirst, _) = Submit(sBridge, sHost);
        var groupSerial = sBridge.TryGetSerial(group, out var gs) ? gs : 0;
        var innerSerial = sBridge.TryGetSerial(inner, out var ins) ? ins : 0;
        var groupDetached = sBridge.Detach(group);
        var staleGroupClick = sBridge.Dispatch(ClickEv(2));
        var staleInnerClick = sBridge.Dispatch(ClickEv(3));
        Check(
            "detach/subtree-old-events-rejected-immediately",
            sFirst.Frame == 1 && groupSerial == 2 && innerSerial == 3 && groupDetached &&
            !staleGroupClick && !staleInnerClick &&
            !sBridge.TryGetSerial(group, out _) && !sBridge.TryGetSerial(inner, out _) &&
            !sBridge.TryGetNode(3, out _) && sBridge.NodeCount == 3,
            "group=2, inner=3 inactive immediately; Detach consumes no serial");
        // A failed Sync must not consume the pending ghost Remove.
        sRoot.Name = "";
        var ghostFailureThrew = false;
        try
        {
            sBridge.Sync();
        }
        catch (InvalidOperationException)
        {
            ghostFailureThrew = true;
        }
        Check(
            "detach/pending-ghost-remove-survives-failed-sync",
            ghostFailureThrew && sBridge.Frame == 1 && sBridge.NodeCount == 3 && sHost.NodeCount == 3,
            "failed retry leaves ghost serials 2/3 pending, frame still 1");
        sRoot.Name = "panel";
        var (sSecond, _) = Submit(sBridge, sHost);
        var sPaint = sHost.Paint(2);
        Check(
            "detach/subtree-emits-single-topmost-remove",
            sSecond.Frame == 2 && sSecond.Ops.Count == 1 && sSecond.Ops[0] == new UiRemoveNode(2) &&
            sBridge.NodeCount == 1 && sHost.NodeCount == 1 &&
            sHost.FindNode(2) == null && sHost.FindNode(3) == null &&
            sPaint.Commands.Count == 1 && sPaint.Commands[0].Node == 1,
            "only Remove(2) emitted; host removes descendants; bridge drops serials 2 and 3");
        var group2 = new UiNode("group", new UiRect(10, 10, 100, 80));
        group2.Add(new UiNode("inner", new UiRect(20, 20, 60, 20), "IN2"));
        sRoot.Add(group2);
        var (sThird, _) = Submit(sBridge, sHost);
        Check(
            "detach/subtree-names-reusable-after-remove",
            sThird.Frame == 3 && sThird.Ops.Count == 5 &&
            sThird.Ops[0] is UiCreateNode { Serial: 4, ParentSerial: 1, Kind: UiNodeKind.Panel } &&
            sThird.Ops[1] == new UiSetText(4, UiProp.Name, "group") &&
            sThird.Ops[2] is UiCreateNode { Serial: 5, ParentSerial: 4, Kind: UiNodeKind.Text } &&
            sThird.Ops[3] == new UiSetText(5, UiProp.Name, "inner") &&
            sThird.Ops[4] == new UiSetText(5, UiProp.Label, "IN2") &&
            sHost.NodeCount == 3 && sHost.FindByName("group")?.Serial == 4 && sHost.FindByName("inner")?.Serial == 5 &&
            sBridge.NodeCount == 3,
            "new serials 4/5 reuse names group/inner");
    }

    private static void RunRendererBoundsChecks()
    {
        Section("Reference renderer: Int64 text layout and extreme paint rects");
        var extreme = new UiPaintFrame(99, new[]
        {
            // Old unchecked Int32 center math wrapped this to startX=43 (visible).
            new UiPaintCommand(1, UiPaintOpKind.Text, new UiPixelRect(-1073741740, 20, int.MinValue, 30), White, "Toggled", Align: 1),
            // Right alignment and Y offset near Int32.MaxValue must not wrap.
            new UiPaintCommand(2, UiPaintOpKind.Text, new UiPixelRect(int.MaxValue, 40, int.MaxValue, 20), White, "Toggled", Align: 2),
            new UiPaintCommand(3, UiPaintOpKind.Text, new UiPixelRect(20, int.MaxValue, 100, int.MaxValue), White, "Toggled", Align: 0),
            // Left alignment uses rect.X/Y only: extreme width/height still draws T.
            new UiPaintCommand(4, UiPaintOpKind.Text, new UiPixelRect(10, 20, int.MaxValue, int.MaxValue), White, "T", Align: 0),
        });
        var decoded = (UiPaintFrame)UiWire.Decode(UiWire.Encode(extreme));
        var rgb = UiReferenceRenderer.RenderRgb(decoded, Width, Height, UiReferenceTheme.Default);
        var ppm = UiReferenceRenderer.RenderPpm(decoded, Width, Height, UiReferenceTheme.Default);
        var clear = UiReferenceTheme.Default.ViewportClear;
        Check(
            "renderer/extreme-text-rects-clip-without-int-wrap",
            rgb.Length == Width * Height * 3 && ppm.Length == 15 + Width * Height * 3 &&
            CountNonClearPixels(rgb, clear) == 44 && // one 5x7 'T' at scale 2 = 11 cells * 4 px
            PixelIs(rgb, Width, 10, 24, 255, 255, 255) &&
            PixelIs(rgb, Width, 19, 24, 255, 255, 255) &&
            PixelIs(rgb, Width, 20, 24, clear.R, clear.G, clear.B) &&
            PixelIs(rgb, Width, 10, 38, clear.R, clear.G, clear.B) &&
            PixelIs(rgb, Width, 43, 24, clear.R, clear.G, clear.B), // old wrapped glyph position
            "extreme widths/heights/y clip cleanly; only the normal 'T' renders (44 px)");

        var aligned = new UiPaintFrame(100, new[]
        {
            new UiPaintCommand(1, UiPaintOpKind.Text, new UiPixelRect(10, 10, 100, 20), White, "T", Align: 1),
            new UiPaintCommand(2, UiPaintOpKind.Text, new UiPixelRect(10, 40, 100, 20), White, "T", Align: 2),
            new UiPaintCommand(3, UiPaintOpKind.Text, new UiPixelRect(10, 70, 100, 20), White, "T", Align: 0),
        });
        var alignedRgb = UiReferenceRenderer.RenderRgb(aligned, Width, Height, UiReferenceTheme.Default);
        Check(
            "renderer/aligned-text-normal-rects-unchanged",
            CountNonClearPixels(alignedRgb, clear) == 132 && // three 44-pixel 'T' glyphs
            PixelIs(alignedRgb, Width, 55, 14, 255, 255, 255) && // center: 10 + (100 - 10) / 2
            PixelIs(alignedRgb, Width, 100, 44, 255, 255, 255) && // right: 10 + 100 - 10
            PixelIs(alignedRgb, Width, 10, 74, 255, 255, 255), // left: 10
            "normal-rect left/center/right starts remain 10 / 55 / 100, 44 px each");
    }

    private static void RunDeterminismChecks()
    {
        Section("Determinism and golden snapshots");
        var normalPaintBytes = UiWire.Encode(_normalPaintFrame!);
        var clickedPaintBytes = UiWire.Encode(_clickedPaintFrame!);
        var normalSha = Sha256Hex(_normalPpm!);
        var hoverSha = Sha256Hex(_hoverPpm!);
        var pressedSha = Sha256Hex(_pressedPpm!);
        var clickedSha = Sha256Hex(_clickedPpm!);
        var keyboardSha = Sha256Hex(_keyboardPpm!);
        var disabledSha = Sha256Hex(_disabledPpm!);
        Check("golden/submit-initial-frame-sha256", Sha256Hex(_submit1Wire!) == ExpectedSubmit1Sha256, $"sha256={Sha256Hex(_submit1Wire!)} bytes={_submit1Wire!.Length}");
        Check("golden/submit-toggled-diff-sha256", Sha256Hex(_submit2Wire!) == ExpectedSubmit2Sha256, $"sha256={Sha256Hex(_submit2Wire!)} bytes={_submit2Wire!.Length}");
        Check("golden/click-event-frame-sha256", Sha256Hex(_clickEventWire!) == ExpectedClickEventSha256, $"sha256={Sha256Hex(_clickEventWire!)} bytes={_clickEventWire!.Length}");
        Check("golden/paint-normal-frame-sha256", Sha256Hex(normalPaintBytes) == ExpectedNormalPaintSha256, $"sha256={Sha256Hex(normalPaintBytes)} bytes={normalPaintBytes.Length}");
        Check("golden/paint-clicked-frame-sha256", Sha256Hex(clickedPaintBytes) == ExpectedClickedPaintSha256, $"sha256={Sha256Hex(clickedPaintBytes)} bytes={clickedPaintBytes.Length}");
        Check("golden/ppm-normal-sha256", normalSha == ExpectedNormalPpmSha256, $"sha256={normalSha} bytes={_normalPpm!.Length}");
        Check("golden/ppm-hover-sha256", hoverSha == ExpectedHoverPpmSha256, $"sha256={hoverSha} bytes={_hoverPpm!.Length}");
        Check("golden/ppm-pressed-sha256", pressedSha == ExpectedPressedPpmSha256, $"sha256={pressedSha} bytes={_pressedPpm!.Length}");
        Check("golden/ppm-clicked-pointer-sha256", clickedSha == ExpectedClickedPpmSha256, $"sha256={clickedSha} bytes={_clickedPpm!.Length}");
        Check("golden/ppm-clicked-keyboard-sha256", keyboardSha == ExpectedKeyboardPpmSha256, $"sha256={keyboardSha} bytes={_keyboardPpm!.Length}");
        Check("golden/ppm-disabled-sha256", disabledSha == ExpectedDisabledPpmSha256, $"sha256={disabledSha} bytes={_disabledPpm!.Length}");

        var a = CreateMvp();
        var b = CreateMvp();
        var aSubmit = Submit(a.Bridge, a.Host);
        var bSubmit = Submit(b.Bridge, b.Host);
        var aNormalWire = UiWire.Encode(a.Host.Paint(1));
        var bNormalWire = UiWire.Encode(b.Host.Paint(1));
        Check(
            "determinism/independent-fixtures-byte-identical",
            aSubmit.Wire.SequenceEqual(bSubmit.Wire) && aSubmit.Wire.SequenceEqual(_submit1Wire!) &&
            aNormalWire.SequenceEqual(bNormalWire) && aNormalWire.SequenceEqual(normalPaintBytes),
            $"submit={Sha256Hex(aSubmit.Wire)[..16]}… paint={Sha256Hex(aNormalWire)[..16]}…");

        var repeatNormal = UiReferenceRenderer.RenderPpm(_normalPaintFrame!, Width, Height, UiReferenceTheme.Default);
        var repeatClicked = UiReferenceRenderer.RenderPpm(_clickedPaintFrame!, Width, Height, UiReferenceTheme.Default);
        var repeatKeyboard = UiReferenceRenderer.RenderPpm(_keyboardPaintFrame!, Width, Height, UiReferenceTheme.Default);
        Check(
            "determinism/software-render-repeatable",
            repeatNormal.SequenceEqual(_normalPpm!) && repeatClicked.SequenceEqual(_clickedPpm!) && repeatKeyboard.SequenceEqual(_keyboardPpm!),
            "repeated renders byte-identical");

        var decodedPaint = (UiPaintFrame)UiWire.Decode(clickedPaintBytes);
        var viaWirePpm = UiReferenceRenderer.RenderPpm(decodedPaint, Width, Height, UiReferenceTheme.Default);
        Check(
            "determinism/paint-wire-roundtrip-to-pixels",
            viaWirePpm.SequenceEqual(_clickedPpm!) && Sha256Hex(viaWirePpm) == clickedSha && UiWire.Encode(decodedPaint).SequenceEqual(clickedPaintBytes),
            $"decoded paint -> PPM sha256={Sha256Hex(viaWirePpm)}");

        Check(
            "determinism/state-previews-distinct",
            !_normalPpm!.SequenceEqual(_hoverPpm!) && !_hoverPpm!.SequenceEqual(_pressedPpm!) && !_pressedPpm!.SequenceEqual(_clickedPpm!) &&
            !_clickedPpm!.SequenceEqual(_keyboardPpm!) && !_clickedPpm!.SequenceEqual(_disabledPpm!) && !_normalPpm!.SequenceEqual(_keyboardPpm!),
            "normal/hover/pressed/clicked-pointer/keyboard/disabled all differ");
    }
}

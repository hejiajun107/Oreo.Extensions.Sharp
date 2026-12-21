using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Oreo.Extensions;

namespace ObjectExtStructuredDemo;

/// <summary>
/// Round 64 sample: one <c>[OreoObjectExtension]</c> exercising
/// <c>[SaveField]</c> custom-struct flattening and deterministic sorted
/// <c>Dictionary&lt;string,T&gt;</c> / <c>Dictionary&lt;int,T&gt;</c> encoding on
/// top of the unchanged Round 55/62 shapes (the <c>Ticks</c> and <c>Lane</c>
/// fields keep their original encoding):
/// <list type="bullet">
/// <item><description>flat struct <see cref="GridPoint"/> and nested struct
/// <see cref="UnitLoadout"/> (primitive, enum, bool, nested struct, nullable
/// primitive, string, array, dictionary and List fields flattened inline in
/// declaration order, no per-struct envelope);</description></item>
/// <item><description>struct <see cref="RichPayload"/> with a <c>[Flags]</c>
/// enum, <c>OreoRandom</c> and a <c>double</c>;</description></item>
/// <item><description>string-keyed and int-keyed dictionaries over int,
/// string, enum, long, <c>OreoRandom</c>, bool, byte, ushort and double
/// values; entries are saved sorted by key, so insertion order never changes
/// the bytes.</description></item>
/// </list>
/// State is deterministic from the stable handle and the update count.
/// </summary>
[OreoObjectExtension(Owner = ObjectCategory.Techno, Id = "ObjectExtStructured.StructuredStateExt", Version = "1.0.0", Schema = 1)]
public sealed partial class StructuredStateExt
{
    // Old shapes: unchanged encoding (BinaryWriter.Write / ReadString).
    [SaveField] public long Ticks;
    [SaveField] public Lane Lane;

    // Round 64 custom structs: flattened field-by-field.
    [SaveField] public GridPoint Position;
    [SaveField] public UnitLoadout Loadout;
    [SaveField] public RichPayload Payload;

    // Round 64 dictionaries: count (-1 = null) + key-sorted entries.
    [SaveField] public Dictionary<string, int> Counters = new();
    [SaveField] public Dictionary<int, string> Labels = new();
    [SaveField] public Dictionary<string, Lane> Stances = new();
    [SaveField] public Dictionary<int, long> Totals = new();
    [SaveField] public Dictionary<string, OreoRandom> Streams = new();
    [SaveField] public Dictionary<string, string> Notes = new();
    [SaveField] public Dictionary<string, bool> Flags = new();
    [SaveField] public Dictionary<int, double> Weights = new();
    [SaveField] public Dictionary<string, byte> Bytes = new();
    [SaveField] public Dictionary<int, ushort> Shorts = new();
    [SaveField] public Dictionary<string, short> Signed = new();

    /// <summary>Harness knob: when true every hook logs a deterministic state description through ctx.Log.
    /// Round 77: the real-client E2E script opts in with OREO_OBJEXT_STRUCTURED_TRACE=1 for diagnostic
    /// field traces; absent/false/other keeps TraceEnabled=false so default behavior is unchanged.
    /// This mirrors the Round 64 ObjectExtAdvancedDemo default-off static initializer pattern.</summary>
    public static bool TraceEnabled = Environment.GetEnvironmentVariable("OREO_OBJEXT_STRUCTURED_TRACE") == "1";

    public override void OnTechnoPut(ExtensionContext ctx)
    {
        Ticks = 0;
        Lane = Lane.Left;
        Position = new GridPoint { X = 100 + (int)Handle, Y = -50 - (int)Handle };
        Loadout = new UnitLoadout
        {
            Lane = Lane.Right,
            Ammo = (ushort)(1000 + Handle),
            Ready = true,
            Anchor = new GridPoint { X = 7, Y = 8 },
            OptionalRange = 42,
            Callsign = "put-" + Handle,
            Checks = new[] { long.MinValue, 0L, long.MaxValue },
            Marks = new Dictionary<string, int> { ["b"] = 2, ["a"] = 1, ["c"] = 3 },
            Magazines = new List<ushort> { 1, 2, 3 },
        };
        Payload = new RichPayload
        {
            Flags = LoadoutFlags.Armor | LoadoutFlags.Gun,
            Seed = OreoRandom.FromSeed(0x57A7UL, "ObjectExtStructured.Payload", Handle),
            Drift = 1.5,
        };
        Counters = new Dictionary<string, int>
        {
            ["zeta"] = 3, ["Alpha"] = 1, ["alpha"] = 2, ["beta"] = -1,
            [""] = 0, ["ä"] = 9, ["😀"] = 4,
        };
        Labels = new Dictionary<int, string>
        {
            [int.MaxValue] = "max", [0] = "zero", [-1] = "neg", [int.MinValue] = "min", [7] = "seven",
        };
        Stances = new Dictionary<string, Lane> { ["r"] = Lane.Right, ["l"] = Lane.Left, ["n"] = (Lane)200 };
        Totals = new Dictionary<int, long> { [10] = long.MaxValue, [-10] = long.MinValue, [0] = 0L };
        Streams = new Dictionary<string, OreoRandom>
        {
            ["b"] = new OreoRandom(ulong.MaxValue), ["a"] = new OreoRandom(0), ["c"] = new OreoRandom(42),
        };
        Notes = new Dictionary<string, string>
        {
            ["quote"] = "a\"b\\c", ["unicode"] = "漢字-üñíçødé", ["empty"] = "", ["nul"] = "x\0y",
        };
        Flags = new Dictionary<string, bool> { ["yes"] = true, ["no"] = false, ["unsure"] = true };
        Weights = new Dictionary<int, double>
        {
            [2] = 2.5, [-2] = -0.5, [1] = double.Epsilon, [3] = double.MaxValue,
            [4] = double.NaN, [5] = double.NegativeInfinity, [6] = -0.0,
        };
        Bytes = new Dictionary<string, byte> { ["ff"] = 255, ["zero"] = 0, ["mid"] = 128 };
        Shorts = new Dictionary<int, ushort> { [2] = ushort.MaxValue, [-2] = 0, [0] = 32768 };
        Signed = new Dictionary<string, short> { ["min"] = short.MinValue, ["max"] = short.MaxValue, ["zero"] = 0 };
        Trace(ctx, "put");
    }

    public override void OnTechnoUpdate(long frame, ExtensionContext ctx)
    {
        Ticks++;
        switch (Ticks)
        {
            case 1:
                Lane = (Lane)255;
                Position = new GridPoint { X = int.MinValue, Y = int.MaxValue };
                Loadout = new UnitLoadout
                {
                    Lane = (Lane)254,
                    Ammo = ushort.MaxValue,
                    Ready = false,
                    Anchor = new GridPoint { X = int.MinValue, Y = int.MaxValue },
                    OptionalRange = -42,
                    Callsign = "üñíçødé-漢字-😀",
                    Checks = Array.Empty<long>(),
                    Marks = new Dictionary<string, int> { ["z"] = 26, ["a"] = 1, ["m"] = 13, [""] = 0 },
                    Magazines = new List<ushort> { ushort.MaxValue, 0, 7 },
                };
                Payload = new RichPayload
                {
                    Flags = (LoadoutFlags)0x8000_0005u,
                    Seed = new OreoRandom(0xDEAD_BEEF_CAFE_F00DUL),
                    Drift = double.NegativeInfinity,
                };
                Counters = new Dictionary<string, int>
                {
                    ["a"] = 1, ["A"] = 11, ["aa"] = 111, ["a\0"] = 1111, ["Z"] = 99,
                    [""] = 5, ["é"] = 6, ["😀"] = 7, ["\uE000"] = 8, ["漢字"] = 9,
                };
                Labels = new Dictionary<int, string>
                {
                    [int.MaxValue] = "max", [1] = "one", [0] = "zero", [-1] = "neg",
                    [int.MinValue] = "min", [-2147483647] = "min+1",
                };
                Stances = new Dictionary<string, Lane>
                {
                    ["n"] = (Lane)200, ["l"] = Lane.Left, ["r"] = Lane.Right, ["m"] = Lane.None,
                };
                Totals = new Dictionary<int, long>
                {
                    [10] = long.MaxValue, [-10] = long.MinValue, [0] = 0L, [123456789] = 123456789012345L,
                };
                Streams = new Dictionary<string, OreoRandom>
                {
                    ["m"] = new OreoRandom(ulong.MaxValue), ["a"] = new OreoRandom(1), ["0"] = new OreoRandom(0),
                };
                Notes = new Dictionary<string, string>
                {
                    ["quote"] = "a\"b\\c", ["unicode"] = "漢字-üñíçødé😀", ["empty"] = "",
                    ["nul"] = "x\0y", ["long"] = new string('z', 300),
                };
                Flags = new Dictionary<string, bool> { ["no"] = false, ["yes"] = true };
                Weights = new Dictionary<int, double>
                {
                    [int.MaxValue] = double.MaxValue, [int.MinValue] = double.MinValue, [0] = double.Epsilon,
                    [-1] = -0.0, [7] = double.PositiveInfinity, [8] = double.NaN,
                };
                Bytes = new Dictionary<string, byte> { ["b"] = 1, ["a"] = 0, ["c"] = 255 };
                Shorts = new Dictionary<int, ushort> { [1] = 1, [-1] = ushort.MaxValue, [0] = ushort.MaxValue - 1 };
                Signed = new Dictionary<string, short> { ["b"] = -1, ["a"] = 1 };
                break;
            case 2:
                // Null dictionaries and null complex struct fields.
                Counters = null!;
                Labels = null!;
                Stances = null!;
                Totals = null!;
                Streams = null!;
                Notes = null!;
                Flags = null!;
                Weights = null!;
                Bytes = null!;
                Shorts = null!;
                Signed = null!;
                Lane = Lane.None;
                Position = default;
                Payload = default;
                Loadout.OptionalRange = null;
                Loadout.Checks = null!;
                Loadout.Marks = null!;
                Loadout.Magazines = null!;
                Loadout.Lane = Lane.None;
                Loadout.Ammo = 0;
                Loadout.Ready = false;
                Loadout.Anchor = default;
                Loadout.Callsign = "keep";
                break;
            case 3:
                // Empty (non-null) dictionaries and collections/strings inside the struct.
                Counters = new Dictionary<string, int>();
                Labels = new Dictionary<int, string>();
                Stances = new Dictionary<string, Lane>();
                Totals = new Dictionary<int, long>();
                Streams = new Dictionary<string, OreoRandom>();
                Notes = new Dictionary<string, string>();
                Flags = new Dictionary<string, bool>();
                Weights = new Dictionary<int, double>();
                Bytes = new Dictionary<string, byte>();
                Shorts = new Dictionary<int, ushort>();
                Signed = new Dictionary<string, short>();
                Lane = Lane.Left;
                Position = new GridPoint { X = 0, Y = 0 };
                Loadout = new UnitLoadout
                {
                    Lane = Lane.Left,
                    Ammo = 0,
                    Ready = false,
                    Anchor = default,
                    OptionalRange = 0,
                    Callsign = "",
                    Checks = Array.Empty<long>(),
                    Marks = new Dictionary<string, int>(),
                    Magazines = new List<ushort>(),
                };
                Payload = new RichPayload { Flags = LoadoutFlags.None, Seed = new OreoRandom(0), Drift = 0.0 };
                break;
            case 4:
                // Large maps inserted in reverse key order; save must emit them sorted.
                Counters = new Dictionary<string, int>(300);
                for (var i = 299; i >= 0; i--)
                    Counters["key-" + i.ToString("D3", CultureInfo.InvariantCulture)] = i * 7919 - 150_000;
                Labels = new Dictionary<int, string>(300);
                for (var i = 299; i >= 0; i--)
                    Labels[i * 37 - 5550] = "label-" + i.ToString(CultureInfo.InvariantCulture);
                Totals = new Dictionary<int, long>(300);
                for (var i = 299; i >= 0; i--)
                    Totals[i - 150] = (long)i * 1_000_000_007L - 5L;
                Stances = new Dictionary<string, Lane> { ["z"] = (Lane)255, ["a"] = Lane.Left };
                Streams = new Dictionary<string, OreoRandom> { ["z"] = new OreoRandom(9), ["a"] = new OreoRandom(8) };
                Notes = new Dictionary<string, string> { ["big"] = new string('ÿ', 300), ["u"] = "😀😀" };
                Flags = new Dictionary<string, bool> { ["z"] = false, ["a"] = true, ["m"] = false };
                Weights = new Dictionary<int, double> { [300] = 300.25, [-300] = -300.25, [0] = -0.0 };
                Bytes = new Dictionary<string, byte> { ["z"] = 0, ["a"] = 255 };
                Shorts = new Dictionary<int, ushort> { [300] = 300, [-300] = 301 };
                Signed = new Dictionary<string, short> { ["z"] = -32768, ["a"] = 32767 };
                Position = new GridPoint { X = 300, Y = -300 };
                Loadout.OptionalRange = int.MaxValue;
                Loadout.Callsign = "tick4-😀";
                Payload.Drift = -1234.5;
                break;
            default:
                Counters["tick-" + Ticks.ToString(CultureInfo.InvariantCulture)] = (int)Ticks;
                Labels[(int)(Ticks * 1000 + 1)] = "t" + Ticks.ToString(CultureInfo.InvariantCulture);
                Totals[(int)Ticks] = Ticks;
                Loadout.Ammo = (ushort)(Ticks & 0xFFFF);
                Loadout.Anchor.Y += 1;
                if (Loadout.Marks != null)
                    Loadout.Marks["tick"] = (int)Ticks;
                Payload.Seed = new OreoRandom(unchecked(Payload.Seed.State + 0x9E37_79B9_7F4A_7C15UL));
                break;
        }
        Trace(ctx, "update");
    }

    private void Trace(ExtensionContext ctx, string hook)
    {
        if (TraceEnabled)
            ctx.Log("STRUCT " + hook + " handle=" + Handle + " " + Describe());
    }

    /// <summary>Deterministic textual description of every saved field (harness/tests).</summary>
    public string Describe() =>
        "ticks=" + Ticks.ToString(CultureInfo.InvariantCulture)
        + ";lane=" + ((int)Lane).ToString(CultureInfo.InvariantCulture)
        + ";pos=" + Position.X.ToString(CultureInfo.InvariantCulture) + "," + Position.Y.ToString(CultureInfo.InvariantCulture)
        + ";loadout=" + DescribeLoadout(Loadout)
        + ";payload=" + DescribePayload(Payload)
        + ";counters=" + DescribeDict(Counters, CompareString, Esc, IntText)
        + ";labels=" + DescribeDict(Labels, CompareInt, IntText, Esc)
        + ";stances=" + DescribeDict(Stances, CompareString, Esc, v => ((int)v).ToString(CultureInfo.InvariantCulture))
        + ";totals=" + DescribeDict(Totals, CompareInt, IntText, v => v.ToString(CultureInfo.InvariantCulture))
        + ";streams=" + DescribeDict(Streams, CompareString, Esc, v => v.State.ToString(CultureInfo.InvariantCulture))
        + ";notes=" + DescribeDict(Notes, CompareString, Esc, Esc)
        + ";flags=" + DescribeDict(Flags, CompareString, Esc, v => v ? "1" : "0")
        + ";weights=" + DescribeDict(Weights, CompareInt, IntText, v => BitConverter.DoubleToInt64Bits(v).ToString("X16", CultureInfo.InvariantCulture))
        + ";bytes=" + DescribeDict(Bytes, CompareString, Esc, v => v.ToString(CultureInfo.InvariantCulture))
        + ";shorts=" + DescribeDict(Shorts, CompareInt, IntText, v => v.ToString(CultureInfo.InvariantCulture))
        + ";signed=" + DescribeDict(Signed, CompareString, Esc, v => v.ToString(CultureInfo.InvariantCulture));

    private static string DescribeLoadout(UnitLoadout value) =>
        "lane=" + ((int)value.Lane).ToString(CultureInfo.InvariantCulture)
        + ",ammo=" + value.Ammo.ToString(CultureInfo.InvariantCulture)
        + ",ready=" + (value.Ready ? "1" : "0")
        + ",anchor=" + value.Anchor.X.ToString(CultureInfo.InvariantCulture) + "," + value.Anchor.Y.ToString(CultureInfo.InvariantCulture)
        + ",opt=" + (value.OptionalRange.HasValue ? value.OptionalRange.Value.ToString(CultureInfo.InvariantCulture) : "null")
        + ",callsign=" + Esc(value.Callsign)
        + ",checks=" + DescribeArray(value.Checks, v => v.ToString(CultureInfo.InvariantCulture))
        + ",marks=" + DescribeDict(value.Marks, CompareString, Esc, IntText)
        + ",mags=" + DescribeList(value.Magazines, v => v.ToString(CultureInfo.InvariantCulture));

    private static string DescribePayload(RichPayload value) =>
        "flags=" + ((uint)value.Flags).ToString(CultureInfo.InvariantCulture)
        + ",seed=" + value.Seed.State.ToString(CultureInfo.InvariantCulture)
        + ",drift=" + BitConverter.DoubleToInt64Bits(value.Drift).ToString("X16", CultureInfo.InvariantCulture);

    private static int CompareString(string a, string b) => string.CompareOrdinal(a, b);

    private static int CompareInt(int a, int b) => a.CompareTo(b);

    private static string IntText(int value) => value.ToString(CultureInfo.InvariantCulture);

    private static string Esc(string? value)
    {
        if (value == null) return "<null>";
        var sb = new StringBuilder(value.Length + 4);
        foreach (var ch in value)
        {
            switch (ch)
            {
                case '\\': sb.Append("\\\\"); break;
                case '\0': sb.Append("\\0"); break;
                case ',': sb.Append("\\c"); break;
                case ';': sb.Append("\\s"); break;
                case '=': sb.Append("\\e"); break;
                default: sb.Append(ch); break;
            }
        }
        return sb.ToString();
    }

    private static string DescribeArray<T>(T[]? values, Func<T, string> format)
    {
        if (values == null) return "null";
        var sb = new StringBuilder("[");
        for (var i = 0; i < values.Length; i++)
        {
            if (i > 0) sb.Append(',');
            sb.Append(format(values[i]));
        }
        return sb.Append(']').ToString();
    }

    private static string DescribeList<T>(List<T>? values, Func<T, string> format)
    {
        if (values == null) return "null";
        var sb = new StringBuilder("[");
        for (var i = 0; i < values.Count; i++)
        {
            if (i > 0) sb.Append(',');
            sb.Append(format(values[i]));
        }
        return sb.Append(']').ToString();
    }

    private static string DescribeDict<TKey, TValue>(Dictionary<TKey, TValue>? values, Comparison<TKey> compare,
        Func<TKey, string> formatKey, Func<TValue, string> formatValue) where TKey : notnull
    {
        if (values == null) return "null";
        var keys = new List<TKey>(values.Keys);
        keys.Sort(compare);
        var sb = new StringBuilder("{");
        for (var i = 0; i < keys.Count; i++)
        {
            if (i > 0) sb.Append(',');
            sb.Append(formatKey(keys[i])).Append('=').Append(formatValue(values[keys[i]]));
        }
        return sb.Append('}').ToString();
    }
}

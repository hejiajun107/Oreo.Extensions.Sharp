using System;
using System.Collections.Generic;
using Oreo.Extensions;

namespace ObjectExtAdvancedDemo;

/// <summary>
/// Round 62 sample: one <c>[OreoObjectExtension]</c> whose <c>[SaveField]</c>
/// declarations exercise the extended SaveField slice on top of the unchanged
/// Round 55 shapes:
/// <list type="bullet">
/// <item><description>the old scalar / string fields Ticks and Label keep their
/// original wire encoding (OEXT trailer version/schema unchanged);</description></item>
/// <item><description>plain, <c>[Flags]</c> and long-backed enums;</description></item>
/// <item><description>nullable primitives (<c>int?</c>, <c>long?</c>, <c>bool?</c>),
/// a nullable enum and a nullable <see cref="OreoRandom"/>;</description></item>
/// <item><description>arrays (<c>int[]</c>, <c>string[]</c>, <c>byte[]</c>,
/// <c>OreoRandom[]</c>) and <c>List&lt;T&gt;</c> of enums and unsigned
/// integers.</description></item>
/// </list>
/// State is deterministic from the stable handle and the update count. The
/// transitions cover null collections, empty collections, unicode/empty
/// strings and values outside 32-bit range, so NativeAOT/CoreCLR round-trip
/// bytes can be compared for every shape.
/// </summary>
[OreoObjectExtension(Owner = ObjectCategory.Techno, Id = "ObjectExtAdvanced.AdvancedStateExt", Version = "1.0.0", Schema = 1)]
public sealed partial class AdvancedStateExt
{
    // Old shapes: unchanged encoding (BinaryWriter.Write / ReadString).
    [SaveField] public long Ticks;
    [SaveField] public string Label = "new";

    // Enums: underlying integral value at its natural width.
    [SaveField] public UnitStance Stance;
    [SaveField] public UnitStatus Status;
    [SaveField] public Phase Phase;

    // Nullables: presence byte + value.
    [SaveField] public int? OptionalTarget;
    [SaveField] public long? OptionalLong;
    [SaveField] public bool? OptionalFlag;
    [SaveField] public UnitStance? PendingStance;
    [SaveField] public OreoRandom? Rng;

    // Collections: int32 count (-1 = null) + elements in index order.
    [SaveField] public int[] Waypoints = Array.Empty<int>();
    [SaveField] public string[] Labels = Array.Empty<string>();
    [SaveField] public List<UnitStance> History = new();
    [SaveField] public List<uint> Scores = new();
    [SaveField] public byte[] Blob = Array.Empty<byte>();
    [SaveField] public OreoRandom[] Streams = Array.Empty<OreoRandom>();

    /// <summary>Harness knob: when true every update logs a deterministic state description through ctx.Log.
    /// Round 64: the real-client E2E script opts in with OREO_OBJEXT_ADV_TRACE=1; default stays off.</summary>
    public static bool TraceEnabled = Environment.GetEnvironmentVariable("OREO_OBJEXT_ADV_TRACE") == "1";

    public override void OnTechnoPut(ExtensionContext ctx)
    {
        Label = "put-" + Handle;
        Stance = UnitStance.Guard;
        Status = UnitStatus.Cloaked | UnitStatus.Veteran;
        Phase = Phase.Active;
        OptionalTarget = null;
        OptionalLong = 9_000_000_000L + (long)Handle;
        OptionalFlag = true;
        PendingStance = null;
        Rng = OreoRandom.FromSeed(0x0A11CEUL, "ObjectExtAdvanced.State", Handle);
        Waypoints = new[] { -5, 0, 7, int.MaxValue, int.MinValue, (int)Handle };
        Labels = new[] { "", "alpha", "üñíçødé-漢字", "x" };
        History = new List<UnitStance> { UnitStance.Idle, UnitStance.Aggressive, (UnitStance)200 };
        Scores = new List<uint> { 0u, 1u, uint.MaxValue, 4_000_000_000u };
        Blob = new byte[] { 0, 1, 127, 128, 255 };
        Streams = new[] { new OreoRandom(1UL), new OreoRandom(0xFFFF_FFFF_FFFF_FFFFUL) };
        Trace(ctx, "put");
    }

    public override void OnTechnoUpdate(long frame, ExtensionContext ctx)
    {
        Ticks++;
        Status |= UnitStatus.Shielded;
        switch (Ticks)
        {
            case 1:
                // Populate previously null nullable fields; flags accumulate.
                Stance = UnitStance.Aggressive;
                Status |= UnitStatus.Highlighted;
                OptionalTarget = -42;
                PendingStance = UnitStance.Aggressive;
                OptionalFlag = false;
                break;
            case 2:
                // Null collections and nullable fields; all must round-trip as null.
                OptionalTarget = null;
                OptionalFlag = null;
                PendingStance = null;
                OptionalLong = null;
                Rng = null;
                Phase = Phase.Done;
                Waypoints = null!;
                Labels = null!;
                History = null!;
                Scores = null!;
                Blob = null!;
                Streams = null!;
                break;
            case 3:
                // Empty (non-null) collections, including a 0-element byte[] and empty strings.
                OptionalFlag = true;
                Waypoints = new[] { 1, 2, 3 };
                Labels = new[] { "", "" };
                History = new List<UnitStance>();
                Scores = new List<uint>();
                Blob = Array.Empty<byte>();
                Streams = Array.Empty<OreoRandom>();
                break;
            case 4:
                // Long list; elements beyond 8-bit/16-bit ranges and undefined enum bits.
                Waypoints = new int[300];
                for (var i = 0; i < Waypoints.Length; i++)
                    Waypoints[i] = i * 7919 - 150_000;
                History = new List<UnitStance>(300);
                for (var i = 0; i < 300; i++)
                    History.Add((UnitStance)(i * 37 & 0xFF));
                Scores = new List<uint>(300);
                for (var i = 0u; i < 300u; i++)
                    Scores.Add(unchecked(i * 14_347_483u));
                Labels = new[] { "long", new string('z', 300), "漢字-üñíçødé" };
                Blob = new byte[300];
                for (var i = 0; i < Blob.Length; i++)
                    Blob[i] = (byte)(i * 13);
                Streams = new[] { new OreoRandom(7), new OreoRandom(0), new OreoRandom(ulong.MaxValue) };
                PendingStance = (UnitStance)255;
                Stance = (UnitStance)255;
                break;
            default:
                Label = "tick-" + Ticks;
                break;
        }
        Trace(ctx, "update");
    }

    private void Trace(ExtensionContext ctx, string hook)
    {
        if (TraceEnabled)
            ctx.Log("ADV " + hook + " handle=" + Handle + " " + Describe());
    }

    /// <summary>Deterministic textual description of every saved field (harness/tests).</summary>
    public string Describe() =>
        "ticks=" + Ticks
        + ";label=" + Label
        + ";stance=" + Stance
        + ";status=" + (int)Status
        + ";phase=" + Phase
        + ";optTarget=" + (OptionalTarget.HasValue ? OptionalTarget.Value.ToString() : "null")
        + ";optLong=" + (OptionalLong.HasValue ? OptionalLong.Value.ToString() : "null")
        + ";optFlag=" + (OptionalFlag.HasValue ? (OptionalFlag.Value ? "true" : "false") : "null")
        + ";pending=" + (PendingStance.HasValue ? PendingStance.Value.ToString() : "null")
        + ";rng=" + (Rng.HasValue ? Rng.Value.State.ToString() : "null")
        + ";waypoints=" + Fmt(Waypoints)
        + ";labels=" + Fmt(Labels)
        + ";history=" + FmtList(History)
        + ";scores=" + FmtList(Scores)
        + ";blob=" + Fmt(Blob)
        + ";streams=" + FmtStreams(Streams);

    private static string Fmt<T>(T[]? values) =>
        values == null ? "null" : "[" + string.Join(",", values) + "]";

    private static string FmtList<T>(List<T>? values) =>
        values == null ? "null" : "[" + string.Join(",", values) + "]";

    private static string FmtStreams(OreoRandom[]? values)
    {
        if (values == null) return "null";
        var states = new ulong[values.Length];
        for (var i = 0; i < values.Length; i++)
            states[i] = values[i].State;
        return "[" + string.Join(",", states) + "]";
    }
}

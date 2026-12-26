// Generic read-query bridge probe (C7). Uses only the public SDK surface
// (`using Oreo.Extensions;`): the generated ambient ReadQuery member
// `Techno.CanEnter(Techno transport)` on the primary handles, the low-level
// generated `ReadQueryProxy`, and `ExtensionContext.ReadQueryHost`.
//
// It never touches a fake host, the generated Bindings internals, engine
// memory or any write path. Every call is a live, side-effect free read.
//
// Evidence logged with the `[[QUERY-C7]]` marker:
//   * every ordered pair of observed live subjects through
//     `passenger.CanEnter(transport)` and the raw
//     `World.Global().CanEnterTransport(passengerId, transportId)` control;
//   * live non-carrier / reverse pairs, which must be typed `Ok(false)`;
//   * invalid/gone stable handles (bogus low/high ids, u64 max, 64-bit bogus
//     pairs), which must be typed `InvalidArgument`, never `Ok(false)`;
//   * zero handles through the production host / low-level proxy guards.
using Oreo.Extensions;

namespace QueryProbe;

[OreoExtension(Id = "demo.query.probe", Version = "1.0.0", Schema = 1)]
[OreoHookBinding(OreoAbi.HookTechnoUpdate)]
[OreoGlobal(OreoAbi.HookTechnoUpdate)]
public partial class QueryProbeComponent : OreoExtensionBase
{
    private const string Marker = "[[QUERY-C7]]";

    private static readonly string[] CandidateNames =
    {
        "MTNK", "HTNK", "AMCV", "SMCV", "CAPOWR", "E1", "E2", "ENGINEER",
        "FV", "HTK", "SHAD", "BFRT", "APOC", "NACNST",
    };

    private sealed class SeenSubject
    {
        public ulong Subject;
        public ulong TypeHash;
        public string Name = "?";
        public string Label => Name == "?" ? "type:" + Hex(TypeHash) : Name;
    }

    [SaveField]
    public long Updates;

    [SaveField]
    public long Stage;

    [SaveField]
    public long SightCount;

    private ExtensionContext? _context;
    private readonly global::System.Collections.Generic.HashSet<ulong> _seenIds = new();
    private readonly global::System.Collections.Generic.List<SeenSubject> _subjects = new();
    private long _okCount;
    private long _nonOkCount;
    private long _exceptionCount;
    private long _rawCount;

    private static ulong HashTypeName(string name)
    {
        ulong hash = 0xCBF29CE484222325UL;
        foreach (byte b in global::System.Text.Encoding.ASCII.GetBytes(name))
        {
            hash ^= b;
            hash = unchecked(hash * 0x00000100000001B3UL);
        }
        return hash;
    }

    private static string Hex(ulong value) => "0x" + value.ToString("x16", global::System.Globalization.CultureInfo.InvariantCulture);

    private static string NameForHash(ulong hash)
    {
        foreach (string name in CandidateNames)
        {
            if (HashTypeName(name) == hash) return name;
        }
        return "?";
    }

    private static string Clean(string text) =>
        text.Replace('\r', ' ').Replace('\n', ' ').Replace('"', '\'');

    private static void Log(ExtensionContext ctx, string text)
    {
        try { ctx.Log(Marker + " " + text); } catch { }
    }

    public override void OnRegister(ExtensionContext context)
    {
        _context = context;
        Log(context, "registered component=demo.query.probe schema=1 api=Techno.CanEnter+ExtensionContext.ReadQueryHost");
    }

    public override void OnTechnoUpdate(ref TechnoUpdateCall call)
    {
        var ctx = _context;
        if (ctx == null) return;
        Updates++;
        ulong subject = call.Subject;
        if (_seenIds.Add(subject) && _subjects.Count < 128)
        {
            Techno tank = ctx.Techno(subject);
            var seen = new SeenSubject { Subject = subject };
            try
            {
                seen.TypeHash = tank.TypeNameHash;
                seen.Name = NameForHash(seen.TypeHash);
                Log(ctx, "sight subject=" + Hex(subject) + " type=" + Hex(seen.TypeHash) + " name=" + seen.Name);
            }
            catch (global::System.Exception ex)
            {
                Log(ctx, "sight subject=" + Hex(subject) + " status=EXCEPTION type=" + ex.GetType().Name + " message=\"" + Clean(ex.Message) + "\"");
            }
            _subjects.Add(seen);
            SightCount = _subjects.Count;
        }

        if (Stage != 0) return;
        if (Updates < 48) return;
        Stage = 1;
        Log(ctx, "probe-start subjects=" + _subjects.Count + " updates=" + Updates);
        try
        {
            RunProbe(ctx);
        }
        catch (global::System.Exception ex)
        {
            _exceptionCount++;
            Log(ctx, "probe-fatal type=" + ex.GetType().Name + " message=\"" + Clean(ex.Message) + "\"");
        }
        Log(ctx, "probe-summary ok=" + _okCount + " nonok=" + _nonOkCount + " exception=" + _exceptionCount
            + " total=" + (_okCount + _nonOkCount + _exceptionCount) + " raw=" + _rawCount + " subjects=" + _subjects.Count);
        Stage = 2;
    }

    private void RunProbe(ExtensionContext ctx)
    {
        World world = World.Global();

        // 1. Full ordered relation matrix through the generated ambient
        //    ReadQuery member, with the already-proven raw bool as control.
        foreach (SeenSubject passenger in _subjects)
        {
            foreach (SeenSubject transport in _subjects)
            {
                ProbePair(ctx, world, "real", passenger, transport);
            }
        }

        // 2. Invalid/nonexistent nonzero stable handles: the typed bridge must
        //    report InvalidArgument (invalid or gone), never Ok(false).
        SeenSubject anchor = _subjects.Count > 0 ? _subjects[0] : new SeenSubject { Subject = 1UL, Name = "?" };
        foreach (SeenSubject s in _subjects)
        {
            if (s.Name == "MTNK") { anchor = s; break; }
        }
        ulong a = anchor.Subject;
        ulong[] bogus = { 0xDEADBEEFUL, 0xFFFFFFFFFFFFFFFFUL, 0x0123456789ABCDEFUL, 0xFEDCBA987654321UL };
        foreach (ulong id in bogus)
        {
            ProbeTypedIds(ctx, "invalid", id, a, "bogus@" + Hex(id), anchor.Label + "@" + Hex(a));
            ProbeTypedIds(ctx, "invalid", a, id, anchor.Label + "@" + Hex(a), "bogus@" + Hex(id));
        }
        ProbeTypedIds(ctx, "invalid", 0x00000000DEADBEEFUL, 0x00000000FEDCBA98UL, "bogus32", "bogus32");

        // 3. Zero handles: generated ambient guards cannot construct a zero
        //    Techno, so exercise the production host directly (typed rejection)
        //    and the low-level generated proxy (mechanical ArgumentOutOfRange).
        ProbeDirectZero(ctx, a, anchor.Label + "@" + Hex(a));
        ProbeProxyZero(ctx, a, anchor.Label + "@" + Hex(a));

        // 4. Named readable controls over live objects: a house-0 E1 may board
        //    carriers; a non-carrier refuses with Ok(false); reverse is false.
        SeenSubject? e1 = null, fv = null, mtnk = null;
        foreach (SeenSubject s in _subjects)
        {
            if (s.Name == "E1" && e1 == null) e1 = s;
            if (s.Name == "FV" && fv == null) fv = s;
            if (s.Name == "MTNK" && mtnk == null) mtnk = s;
        }
        if (e1 != null && fv != null)
        {
            ProbeTypedIds(ctx, "control-e1-to-fv", e1.Subject, fv.Subject, e1.Label + "@" + Hex(e1.Subject), fv.Label + "@" + Hex(fv.Subject));
        }
        if (e1 != null && mtnk != null)
        {
            ProbeTypedIds(ctx, "control-e1-to-noncarrier", e1.Subject, mtnk.Subject, e1.Label + "@" + Hex(e1.Subject), mtnk.Label + "@" + Hex(mtnk.Subject));
        }
        if (fv != null && e1 != null)
        {
            ProbeTypedIds(ctx, "control-carrier-to-e1", fv.Subject, e1.Subject, fv.Label + "@" + Hex(fv.Subject), e1.Label + "@" + Hex(e1.Subject));
        }
    }

    private void ProbePair(ExtensionContext ctx, World world, string tag, SeenSubject passenger, SeenSubject transport)
    {
        ulong pid = passenger.Subject;
        ulong tid = transport.Subject;
        string raw;
        try
        {
            raw = world.CanEnterTransport(pid, tid) ? "true" : "false";
            _rawCount++;
        }
        catch (global::System.Exception ex)
        {
            raw = "EXCEPTION:" + ex.GetType().Name;
        }
        ProbeTypedIds(ctx, tag, pid, tid, passenger.Label + "@" + Hex(pid), transport.Label + "@" + Hex(tid), raw);
    }

    private void ProbeTypedIds(ExtensionContext ctx, string tag, ulong pid, ulong tid, string passengerLabel, string transportLabel, string? raw = null)
    {
        try
        {
            var result = ctx.Techno(pid).CanEnter(ctx.Techno(tid));
            if (result.Status == Oreo.Extensions.Bindings.Operations.OperationStatus.Ok) _okCount++; else _nonOkCount++;
            Log(ctx, "typed tag=" + tag
                + " passenger=" + Hex(pid) + " ptype=" + passengerLabel
                + " transport=" + Hex(tid) + " ttype=" + transportLabel
                + " status=" + result.Status
                + " value=" + (result.Value ? "true" : "false")
                + " detail=\"" + Clean(result.Detail) + "\""
                + (raw == null ? "" : " raw=" + raw));
        }
        catch (global::System.Exception ex)
        {
            _exceptionCount++;
            Log(ctx, "typed tag=" + tag
                + " passenger=" + Hex(pid) + " ptype=" + passengerLabel
                + " transport=" + Hex(tid) + " ttype=" + transportLabel
                + " status=EXCEPTION type=" + ex.GetType().Name + " message=\"" + Clean(ex.Message) + "\"");
        }
    }

    private void ProbeDirectZero(ExtensionContext ctx, ulong liveId, string liveLabel)
    {
        try
        {
            var zeroPassenger = ctx.ReadQueryHost.ExecuteCanEnter(
                new Oreo.Extensions.Bindings.Operations.CanEnterOpRequest(
                    new Oreo.Extensions.Bindings.ObjectId(0UL), new Oreo.Extensions.Bindings.ObjectId(liveId)));
            var zeroTransport = ctx.ReadQueryHost.ExecuteCanEnter(
                new Oreo.Extensions.Bindings.Operations.CanEnterOpRequest(
                    new Oreo.Extensions.Bindings.ObjectId(liveId), new Oreo.Extensions.Bindings.ObjectId(0UL)));
            _nonOkCount += 2;
            Log(ctx, "direct-zero passenger=zero transport=" + liveLabel + " status=" + zeroPassenger.Status
                + " value=" + (zeroPassenger.Value ? "true" : "false") + " detail=\"" + Clean(zeroPassenger.Detail) + "\"");
            Log(ctx, "direct-zero passenger=" + liveLabel + " transport=zero status=" + zeroTransport.Status
                + " value=" + (zeroTransport.Value ? "true" : "false") + " detail=\"" + Clean(zeroTransport.Detail) + "\"");
        }
        catch (global::System.Exception ex)
        {
            _exceptionCount++;
            Log(ctx, "direct-zero status=EXCEPTION type=" + ex.GetType().Name + " message=\"" + Clean(ex.Message) + "\"");
        }
    }

    private void ProbeProxyZero(ExtensionContext ctx, ulong liveId, string liveLabel)
    {
        try
        {
            _ = Oreo.Extensions.Bindings.Operations.ReadQueryProxy.CanEnter(
                ctx.ReadQueryHost, new Oreo.Extensions.Bindings.ObjectId(0UL), new Oreo.Extensions.Bindings.ObjectId(liveId));
            Log(ctx, "proxy-zero passenger=zero transport=" + liveLabel + " status=NO-THROW");
        }
        catch (global::System.ArgumentOutOfRangeException ex)
        {
            Log(ctx, "proxy-zero passenger=zero transport=" + liveLabel + " status=THROWS type=ArgumentOutOfRangeException param=" + Clean(ex.ParamName ?? "?"));
        }
        catch (global::System.Exception ex)
        {
            Log(ctx, "proxy-zero passenger=zero transport=" + liveLabel + " status=THROWS-OTHER type=" + ex.GetType().Name);
        }
    }
}

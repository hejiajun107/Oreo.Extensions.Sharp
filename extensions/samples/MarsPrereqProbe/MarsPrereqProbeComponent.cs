// Mars prerequisite C7 probe. This file deliberately has exactly one using
// directive: `using Oreo.Extensions;`. It is an ordinary muted-runtime
// TechnoUpdate consumer that uses only the public current Phase4 full-surface
// API plus the already-public primary handle projections. It never mutates the
// world; every read is a live read at the callback access point.
//
// C7 target: generic object/type relation + passenger/cargo capacity reads.
//   * World.Global().CanEnterTransport(passengerId, transportId) on real pairs
//     of live subjects observed through TechnoUpdate, both directions, plus
//     invalid-ID controls.
//   * Techno primary transport/capacity projections and the generated
//     PassengerCargo / PassengerRole / Cargo view members (Count, Capacity,
//     TotalSize, IsEmpty, CanAccept, Passengers list, occupants, inside/open
//     transport state).
//   * World.EntityStoreGet(id).PassengerRole cross-root reads.
//   * ObjectType primary Passengers / SizeLimit and full-surface type facts
//     (CategoryValue, AbsorbsPassengers, AresPassengersBySize,
//     PhobosPassengersBySize, CanBeOccupied, Occupier, Gunner, OpenTopped,
//     DockContactCapacity, TransportBoardDistance, EnterTransportSound,
//     LeaveTransportSound).
//
// Every result is logged truthfully as status=Value or status=EXCEPTION with
// the exception type and message; nothing is hidden or faked.
using Oreo.Extensions;

namespace MarsPrereqProbe;

[OreoExtension(Id = "demo.marspreq.probe", Version = "1.0.0", Schema = 1)]
[OreoHookBinding(OreoAbi.HookTechnoUpdate)]
[OreoGlobal(OreoAbi.HookTechnoUpdate)]
public partial class MarsPrereqProbeComponent : OreoExtensionBase
{
    private const string Marker = "[[MARS-C7]]";

    // Candidate RA2/YR type names used only to label observed FNV-1a type
    // hashes in the evidence. Unknown hashes stay "?".
    private static readonly string[] CandidateNames =
    {
        "MTNK", "HTNK", "AMCV", "SMCV", "CAPOWR", "E1", "E2", "E3", "ENGINEER",
        "FV", "HTK", "SHAD", "BFRT", "APOC", "DRON", "SCHP", "HIND", "KMOON",
        "TANY", "CLEG", "SNIPE", "FLAKT", "GRIZ", "CCOMAND", "DEST", "ZEP",
    };

    private sealed class SeenSubject
    {
        public ulong Subject;
        public ulong TypeHash;
        public string Name = "?";
        public int OwnerIndex = -1;
        public int X = -1;
        public int Y = -1;
        public int Health = -1;
        public string TypeLabel => Name == "?" ? "type:" + Hex(TypeHash) : Name;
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
    private long _valueReads;
    private long _exceptionReads;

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

    private static string Fmt<T>(T value)
    {
        if (value is null) return "null";
        if (value is string s) return "\"" + Clean(s) + "\"";
        if (value is ulong[] ulongs) return "[" + string.Join(",", ulongs) + "]";
        if (value is object?[] objects)
        {
            var parts = new string[objects.Length];
            for (int i = 0; i < objects.Length; i++) parts[i] = Fmt(objects[i]);
            return "[" + string.Join(",", parts) + "]";
        }
        if (value is double d) return d.ToString("R", global::System.Globalization.CultureInfo.InvariantCulture);
        if (value is float f) return f.ToString("R", global::System.Globalization.CultureInfo.InvariantCulture);
        if (value is bool b) return b ? "true" : "false";
        return global::System.Convert.ToString(value, global::System.Globalization.CultureInfo.InvariantCulture) ?? "null";
    }

    private static void Log(ExtensionContext ctx, string text)
    {
        try { ctx.Log(Marker + " " + text); } catch { }
    }

    private void Probe<T>(ExtensionContext ctx, string scope, string label, global::System.Func<T> read)
    {
        try
        {
            T value = read();
            _valueReads++;
            Log(ctx, "read scope=" + scope + " label=" + label + " status=Value value=" + Fmt(value));
        }
        catch (global::System.Exception ex)
        {
            _exceptionReads++;
            Log(ctx, "read scope=" + scope + " label=" + label + " status=EXCEPTION type=" + ex.GetType().Name + " message=\"" + Clean(ex.Message) + "\"");
        }
    }

    public override void OnRegister(ExtensionContext context)
    {
        _context = context;
        Log(context, "registered component=demo.marspreq.probe schema=1 hashfn=fnv1a64"
            + " mtnk=" + Hex(HashTypeName("MTNK"))
            + " e1=" + Hex(HashTypeName("E1"))
            + " fv=" + Hex(HashTypeName("FV"))
            + " htk=" + Hex(HashTypeName("HTK"))
            + " shad=" + Hex(HashTypeName("SHAD"))
            + " bfrt=" + Hex(HashTypeName("BFRT"))
            + " capowr=" + Hex(HashTypeName("CAPOWR")));
    }

    public override void OnTechnoUpdate(ref TechnoUpdateCall call)
    {
        var ctx = _context;
        if (ctx == null) return;
        Updates++;
        ulong subject = call.Subject;
        Techno tank = ctx.Techno(subject);

        if (_seenIds.Add(subject) && _subjects.Count < 128)
        {
            var seen = new SeenSubject { Subject = subject };
            try
            {
                seen.TypeHash = tank.TypeNameHash;
                seen.Name = NameForHash(seen.TypeHash);
                seen.OwnerIndex = tank.Owner.Index;
                MapCell cell = tank.Cell;
                seen.X = cell.X;
                seen.Y = cell.Y;
                seen.Health = tank.Health;
                Log(ctx, "sight subject=" + Hex(subject)
                    + " type=" + Hex(seen.TypeHash)
                    + " name=" + seen.Name
                    + " ownerIndex=" + seen.OwnerIndex
                    + " cell=(" + seen.X + "," + seen.Y + ")"
                    + " health=" + seen.Health
                    + " update=" + Updates);
            }
            catch (global::System.Exception ex)
            {
                Log(ctx, "sight subject=" + Hex(subject)
                    + " status=EXCEPTION type=" + ex.GetType().Name
                    + " message=\"" + Clean(ex.Message) + "\""
                    + " update=" + Updates);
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
            _exceptionReads++;
            Log(ctx, "probe-fatal type=" + ex.GetType().Name + " message=\"" + Clean(ex.Message) + "\"");
        }
        Log(ctx, "probe-summary value=" + _valueReads + " exception=" + _exceptionReads + " total=" + (_valueReads + _exceptionReads) + " subjects=" + _subjects.Count);
        Stage = 2;
    }

    private void RunProbe(ExtensionContext ctx)
    {
        World world = World.Global();
        Log(ctx, "world handle=World.Global() parityTick=" + Safe(() => world.ParityDigest.Tick.ToString()));

        // 1. Static type facts for every real type observed in this run.
        var doneTypes = new global::System.Collections.Generic.HashSet<ulong>();
        foreach (SeenSubject subject in _subjects)
        {
            if (subject.TypeHash == 0UL) continue;
            if (doneTypes.Add(subject.TypeHash)) ProbeObjectType(ctx, subject.TypeHash, subject.Name);
        }

        // 2. Per-subject primary handle, full-surface cargo/role views and the
        //    entity-store cross-root view.
        foreach (SeenSubject subject in _subjects)
        {
            Techno tank = ctx.Techno(subject.Subject);
            string scope = "subject:" + Hex(subject.Subject);
            Log(ctx, "subject-begin subject=" + Hex(subject.Subject) + " type=" + Hex(subject.TypeHash) + " name=" + subject.Name + " ownerIndex=" + subject.OwnerIndex);
            ProbeSubject(ctx, world, scope, subject, tank);
            Log(ctx, "subject-end subject=" + Hex(subject.Subject));
        }

        // 3. Real CanEnterTransport relation matrix over all observed pairs.
        foreach (SeenSubject passenger in _subjects)
        {
            foreach (SeenSubject transport in _subjects)
            {
                ProbeCanEnter(ctx, world, "real", passenger, transport);
            }
        }

        // 4. Invalid/nonexistent ID controls, including zero, a bogus low id,
        //    a bogus high id and the maximum u64.
        SeenSubject anchor = _subjects.Count > 0 ? _subjects[0] : new SeenSubject { Subject = 0, Name = "?" };
        foreach (SeenSubject s in _subjects)
        {
            if (s.Name == "MTNK") { anchor = s; break; }
        }
        ulong a = anchor.Subject;
        ProbeCanEnterIds(ctx, world, "invalid", 0UL, 0UL, "zero", "zero");
        ProbeCanEnterIds(ctx, world, "invalid", 0UL, a, "zero", anchor.TypeLabel + "@" + Hex(a));
        ProbeCanEnterIds(ctx, world, "invalid", a, 0UL, anchor.TypeLabel + "@" + Hex(a), "zero");
        ProbeCanEnterIds(ctx, world, "invalid", 0xDEADBEEFUL, a, "bogus", anchor.TypeLabel + "@" + Hex(a));
        ProbeCanEnterIds(ctx, world, "invalid", a, 0xDEADBEEFUL, anchor.TypeLabel + "@" + Hex(a), "bogus");
        ProbeCanEnterIds(ctx, world, "invalid", 0xFFFFFFFFFFFFFFFFUL, a, "umax", anchor.TypeLabel + "@" + Hex(a));
        ProbeCanEnterIds(ctx, world, "invalid", a, 0xFFFFFFFFFFFFFFFFUL, anchor.TypeLabel + "@" + Hex(a), "umax");
        ProbeCanEnterIds(ctx, world, "invalid", 0x123456789ABCDEFUL, 0xFEDCBA987654321UL, "bogus64", "bogus64");
    }

    private static string Safe(global::System.Func<string> read)
    {
        try { return read(); } catch (global::System.Exception ex) { return "EXCEPTION:" + ex.GetType().Name; }
    }

    private void ProbeObjectType(ExtensionContext ctx, ulong typeHash, string nameGuess)
    {
        ObjectType handle;
        try
        {
            handle = ObjectType.FromTypeNameHash(typeHash);
        }
        catch (global::System.Exception ex)
        {
            _exceptionReads++;
            Log(ctx, "type-begin type=" + Hex(typeHash) + " name=" + nameGuess + " status=EXCEPTION type=" + ex.GetType().Name + " message=\"" + Clean(ex.Message) + "\"");
            return;
        }
        string scope = "type:" + Hex(typeHash);
        Log(ctx, "type-begin type=" + Hex(typeHash) + " name=" + nameGuess);
        Probe(ctx, scope, "ObjectType.TypeNameHash", () => handle.TypeNameHash);

        // Primary handle fields covered by the existing typed projection.
        Probe(ctx, scope, "ObjectType.Passengers", () => handle.Passengers);
        Probe(ctx, scope, "ObjectType.SizeLimit", () => handle.SizeLimit);

        // Current Phase4 full-surface type facts.
        Probe(ctx, scope, "ObjectType.CategoryValue", () => handle.CategoryValue);
        Probe(ctx, scope, "ObjectType.AbsorbsPassengers", () => handle.AbsorbsPassengers);
        Probe(ctx, scope, "ObjectType.AresPassengersBySize", () => handle.AresPassengersBySize);
        Probe(ctx, scope, "ObjectType.PhobosPassengersBySize", () => handle.PhobosPassengersBySize);
        Probe(ctx, scope, "ObjectType.CanBeOccupied", () => handle.CanBeOccupied);
        Probe(ctx, scope, "ObjectType.Occupier", () => handle.Occupier);
        Probe(ctx, scope, "ObjectType.Gunner", () => handle.Gunner);
        Probe(ctx, scope, "ObjectType.OpenTopped", () => handle.OpenTopped);
        Probe(ctx, scope, "ObjectType.DockContactCapacity", () => handle.DockContactCapacity);
        Probe(ctx, scope, "ObjectType.TransportBoardDistance", () => handle.TransportBoardDistance);
        Probe(ctx, scope, "ObjectType.EnterTransportSound", () => handle.EnterTransportSound);
        Probe(ctx, scope, "ObjectType.LeaveTransportSound", () => handle.LeaveTransportSound);
        Log(ctx, "type-end type=" + Hex(typeHash));
    }

    private void ProbeSubject(ExtensionContext ctx, World world, string scope, SeenSubject seen, Techno tank)
    {
        // Existing primary handle projections (already public before Phase4).
        Probe(ctx, scope, "Techno.Primary.TransportSubject", () => tank.TransportSubject);
        Probe(ctx, scope, "Techno.Primary.PassengerCount", () => tank.PassengerCount);
        Probe(ctx, scope, "Techno.Primary.TransportSpaceLeft", () => tank.TransportSpaceLeft);
        Probe(ctx, scope, "Techno.Primary.PassengerCapacity", () => tank.PassengerCapacity);
        Probe(ctx, scope, "Techno.Primary.SizeLimit", () => tank.SizeLimit);
        Probe(ctx, scope, "Techno.Primary.GetPassengers.Count", () => tank.GetPassengers().Count);

        // Current Phase4 full-surface direct PassengerCargo projections.
        Probe(ctx, scope, "Techno.PassengerCargoCanAccept(0)", () => tank.PassengerCargoCanAccept(0.0));
        Probe(ctx, scope, "Techno.PassengerCargoCanAccept(1)", () => tank.PassengerCargoCanAccept(1.0));
        Probe(ctx, scope, "Techno.PassengerCargoCanAccept(2)", () => tank.PassengerCargoCanAccept(2.0));
        Probe(ctx, scope, "Techno.PassengerCargoCapacity", () => tank.PassengerCargoCapacity);
        Probe(ctx, scope, "Techno.PassengerCargoCount", () => tank.PassengerCargoCount);
        Probe(ctx, scope, "Techno.PassengerCargoIsEmpty", () => tank.PassengerCargoIsEmpty);
        Probe(ctx, scope, "Techno.PassengerCargoTotalSize", () => tank.PassengerCargoTotalSize);
        Probe(ctx, scope, "Techno.PassengerCargoPassengers.HasValue", () => tank.PassengerCargoPassengers.HasValue);
        Probe(ctx, scope, "Techno.PassengerCargoPassengers.Count", () => tank.PassengerCargoPassengers?.Count);
        Probe(ctx, scope, "Techno.PassengerCargoPassengers.IsEmpty", () => tank.PassengerCargoPassengers?.IsEmpty);
        Probe(ctx, scope, "Techno.PassengerCargoPassengers.ToArray", () => tank.PassengerCargoPassengers?.ToArray());

        // Current Phase4 full-surface PassengerRole view.
        Probe(ctx, scope, "Techno.PassengerRole.IsTransport", () => tank.PassengerRole.IsTransport);
        Probe(ctx, scope, "Techno.PassengerRole.IsInsideTransport", () => tank.PassengerRole.IsInsideTransport);
        Probe(ctx, scope, "Techno.PassengerRole.InsideTransportId", () => tank.PassengerRole.InsideTransportId);
        Probe(ctx, scope, "Techno.PassengerRole.InsideTransport.HasValue", () => tank.PassengerRole.InsideTransport.HasValue);
        Probe(ctx, scope, "Techno.PassengerRole.InsideTransport.Item1", () => tank.PassengerRole.InsideTransport?.Item1);
        Probe(ctx, scope, "Techno.PassengerRole.InsideTransport.Item2", () => tank.PassengerRole.InsideTransport?.Item2);
        Probe(ctx, scope, "Techno.PassengerRole.InOpenTransport", () => tank.PassengerRole.InOpenTransport);
        Probe(ctx, scope, "Techno.PassengerRole.OpenTransportId", () => tank.PassengerRole.OpenTransportId);
        Probe(ctx, scope, "Techno.PassengerRole.PassengerCount", () => tank.PassengerRole.PassengerCount);
        Probe(ctx, scope, "Techno.PassengerRole.Occupants.Count", () => tank.PassengerRole.Occupants.Count);
        Probe(ctx, scope, "Techno.PassengerRole.Occupants.FireIndex", () => tank.PassengerRole.Occupants.FireIndex);
        Probe(ctx, scope, "Techno.PassengerRole.Occupants.IsEmpty", () => tank.PassengerRole.Occupants.IsEmpty);
        Probe(ctx, scope, "Techno.PassengerRole.Occupants.Ids.Count", () => tank.PassengerRole.Occupants.Ids.Count);
        Probe(ctx, scope, "Techno.PassengerRole.Occupants.Ids.ToArray", () => tank.PassengerRole.Occupants.Ids.ToArray());
        Probe(ctx, scope, "Techno.PassengerRole.Cargo.HasValue", () => tank.PassengerRole.Cargo.HasValue);
        Probe(ctx, scope, "Techno.PassengerRole.Cargo.Capacity", () => tank.PassengerRole.Cargo?.Capacity);
        Probe(ctx, scope, "Techno.PassengerRole.Cargo.Count", () => tank.PassengerRole.Cargo?.Count);
        Probe(ctx, scope, "Techno.PassengerRole.Cargo.IsEmpty", () => tank.PassengerRole.Cargo?.IsEmpty);
        Probe(ctx, scope, "Techno.PassengerRole.Cargo.TotalSize", () => tank.PassengerRole.Cargo?.TotalSize);
        Probe(ctx, scope, "Techno.PassengerRole.Cargo.CanAccept(1)", () => tank.PassengerRole.Cargo?.CanAccept(1.0));
        Probe(ctx, scope, "Techno.PassengerRole.Cargo.Passengers.Count", () => tank.PassengerRole.Cargo?.Passengers?.Count);
        Probe(ctx, scope, "Techno.PassengerRole.Cargo.Passengers.ToArray", () => tank.PassengerRole.Cargo?.Passengers?.ToArray());

        // Direct nullable Cargo view convenience property.
        Probe(ctx, scope, "Techno.PassengerRoleCargo.HasValue", () => tank.PassengerRoleCargo.HasValue);
        Probe(ctx, scope, "Techno.PassengerRoleCargo.Capacity", () => tank.PassengerRoleCargo?.Capacity);
        Probe(ctx, scope, "Techno.PassengerRoleCargo.Count", () => tank.PassengerRoleCargo?.Count);
        Probe(ctx, scope, "Techno.PassengerRoleCargo.TotalSize", () => tank.PassengerRoleCargo?.TotalSize);
        Probe(ctx, scope, "Techno.PassengerRoleCargo.Passengers.ToArray", () => tank.PassengerRoleCargo?.Passengers?.ToArray());

        // Cross-root read through world -> entity store -> entity view.
        ulong subject = seen.Subject;
        Probe(ctx, scope, "World.EntityStoreContains", () => world.EntityStoreContains(subject));
        Probe(ctx, scope, "World.EntityStoreGet.HasValue", () => world.EntityStoreGet(subject).HasValue);
        Probe(ctx, scope, "World.EntityStoreGet.PassengerRole.HasValue", () => world.EntityStoreGet(subject)?.PassengerRole.HasValue);
        Probe(ctx, scope, "World.EntityStoreGet.PassengerRole.IsTransport", () => world.EntityStoreGet(subject)?.PassengerRole?.IsTransport);
        Probe(ctx, scope, "World.EntityStoreGet.PassengerRole.InsideTransportId", () => world.EntityStoreGet(subject)?.PassengerRole?.InsideTransportId);
        Probe(ctx, scope, "World.EntityStoreGet.PassengerRole.PassengerCount", () => world.EntityStoreGet(subject)?.PassengerRole?.PassengerCount);
        Probe(ctx, scope, "World.EntityStoreGet.PassengerRole.Cargo.HasValue", () => world.EntityStoreGet(subject)?.PassengerRole?.Cargo.HasValue);
        Probe(ctx, scope, "World.EntityStoreGet.PassengerRole.Cargo.Capacity", () => world.EntityStoreGet(subject)?.PassengerRole?.Cargo?.Capacity);
        Probe(ctx, scope, "World.EntityStoreGet.PassengerRole.Cargo.Count", () => world.EntityStoreGet(subject)?.PassengerRole?.Cargo?.Count);
        Probe(ctx, scope, "World.EntityStoreGet.PassengerRole.Cargo.TotalSize", () => world.EntityStoreGet(subject)?.PassengerRole?.Cargo?.TotalSize);
        Probe(ctx, scope, "World.EntityStoreGet.PassengerRole.Cargo.Passengers.ToArray", () => world.EntityStoreGet(subject)?.PassengerRole?.Cargo?.Passengers?.ToArray());
    }

    private void ProbeCanEnter(ExtensionContext ctx, World world, string tag, SeenSubject passenger, SeenSubject transport)
    {
        ProbeCanEnterIds(ctx, world, tag, passenger.Subject, transport.Subject,
            passenger.TypeLabel + "@" + Hex(passenger.Subject),
            transport.TypeLabel + "@" + Hex(transport.Subject));
    }

    private void ProbeCanEnterIds(ExtensionContext ctx, World world, string tag, ulong passengerId, ulong transportId, string passengerLabel, string transportLabel)
    {
        try
        {
            bool value = world.CanEnterTransport(passengerId, transportId);
            _valueReads++;
            Log(ctx, "canenter tag=" + tag
                + " passenger=" + Hex(passengerId) + " ptype=" + passengerLabel
                + " transport=" + Hex(transportId) + " ttype=" + transportLabel
                + " status=Value value=" + (value ? "true" : "false"));
        }
        catch (global::System.Exception ex)
        {
            _exceptionReads++;
            Log(ctx, "canenter tag=" + tag
                + " passenger=" + Hex(passengerId) + " ptype=" + passengerLabel
                + " transport=" + Hex(transportId) + " ttype=" + transportLabel
                + " status=EXCEPTION type=" + ex.GetType().Name + " message=\"" + Clean(ex.Message) + "\"");
        }
    }
}

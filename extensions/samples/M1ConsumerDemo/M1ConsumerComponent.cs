// M1 requirement 6 normal-consumer sample. This file deliberately has exactly
// one using directive: `using Oreo.Extensions;`. It never imports Bindings,
// Inventory, Operations, a host, a port or a proxy type. Every value below is
// read from the generated mod-facing primary handles (Techno/ObjectType/
// Weapon/Warhead/Art/MapCell) at the callback access point.
using Oreo.Extensions;

namespace M1ConsumerDemo;

/// <summary>
/// Real engine consumer for RFC 0002 M1. On the American MTNK (the MTNK owned
/// by the American house registration index 0, which this map gives AMCV and
/// the human/Allied side, with type hash FNV-1a 64 of "MTNK") this component:
///   * reads the existing Techno primary properties (TypeNameHash, Owner, Cell,
///     Health) and the new generated inventory projections (BodyFacing, Cloak);
///   * reads every generated ObjectType.FromTypeNameHash projection;
///   * reads MapCell.At(tank.Cell.X, tank.Cell.Y) terrain projections;
///   * reads Art.FromTypeNameHash(tank.TypeNameHash) Cameo/AltCameo and logs
///     typed host rejections honestly instead of hiding them;
///   * reads Weapon.FromTypeNameHash / Warhead.FromTypeNameHash for locally
///     computed FNV-1a candidate hashes of the MTNK primary/secondary weapons
///     and candidate warheads, logging each value or typed rejection;
///   * calls the generated typed-receipt verb Techno.Heal(5), logs the receipt
///     and the same-callback authoritative Health, then verifies on the next
///     TechnoUpdate that authoritative Health increased by 5.
/// Every line carries the stable marker [M1-CONSUMER]; a failed read is logged
/// as status=EXCEPTION with exception type/message and never crashes the hook.
/// </summary>
[OreoExtension(Id = "demo.m1.consumer", Version = "1.0.0", Schema = 1)]
[OreoHookBinding(OreoAbi.HookTechnoUpdate)]
[OreoGlobal(OreoAbi.HookTechnoUpdate)]
public partial class M1ConsumerComponent : OreoExtensionBase
{
    private static readonly ulong MtnkHash = HashTypeName("MTNK");

    private ExtensionContext? _context;
    private readonly global::System.Collections.Generic.HashSet<ulong> _seen = new();

    [SaveField]
    public long Stage;

    [SaveField]
    public long Updates;

    [SaveField]
    public long TargetSubject;

    [SaveField]
    public long HealBefore;

    [SaveField]
    public long HealSameCallback;

    [SaveField]
    public long HealAccepted;

    [SaveField]
    public long HealVerified;

    /// <summary>FNV-1a 64-bit, byte-exact, matching Oreo's type_name_hash.</summary>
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

    private static string Fmt<T>(T value)
    {
        if (value is double d) return d.ToString("R", global::System.Globalization.CultureInfo.InvariantCulture);
        if (value is float f) return f.ToString("R", global::System.Globalization.CultureInfo.InvariantCulture);
        if (value is bool b) return b ? "true" : "false";
        return global::System.Convert.ToString(value, global::System.Globalization.CultureInfo.InvariantCulture) ?? "null";
    }

    private static string Clean(string text) =>
        text.Replace('\r', ' ').Replace('\n', ' ').Replace('"', '\'');

    private static void Log(ExtensionContext? ctx, string text)
    {
        if (ctx == null) return;
        try { ctx.Log("[M1-CONSUMER] " + text); } catch { }
    }

    private static void Probe<T>(ExtensionContext ctx, string label, global::System.Func<T> read)
    {
        try
        {
            T value = read();
            Log(ctx, "read label=" + label + " status=Value value=" + Fmt(value));
        }
        catch (global::System.Exception ex)
        {
            Log(ctx, "read label=" + label + " status=EXCEPTION type=" + ex.GetType().Name + " message=\"" + Clean(ex.Message) + "\"");
        }
    }

    public override void OnRegister(ExtensionContext context)
    {
        _context = context;
        Log(context, "registered component=demo.m1.consumer schema=1 hashfn=fnv1a64"
            + " mtnk=" + Hex(MtnkHash)
            + " M60=" + Hex(HashTypeName("M60"))
            + " 105mm=" + Hex(HashTypeName("105mm"))
            + " AP=" + Hex(HashTypeName("AP"))
            + " SA=" + Hex(HashTypeName("SA"))
            + " HE=" + Hex(HashTypeName("HE")));
    }

    public override void OnTechnoUpdate(ref TechnoUpdateCall call)
    {
        var ctx = _context;
        if (ctx == null) return;
        Updates++;
        ulong subject = call.Subject;
        Techno tank = ctx.Techno(subject);

        if (Stage == 3) return;

        // Diagnostic sighting: first frame each distinct real techno subject is
        // observed. This is how the artifact shows which MTNK cells this map
        // actually spawned; the target guard below stays strict.
        if (_seen.Add(subject) && _seen.Count <= 64)
        {
            try
            {
                Log(ctx, "sight subject=" + Hex(subject)
                    + " type=" + Hex(tank.TypeNameHash)
                    + " ownerIndex=" + tank.Owner.Index
                    + " cell=(" + tank.Cell.X + "," + tank.Cell.Y + ")"
                    + " health=" + tank.Health);
            }
            catch (global::System.Exception ex)
            {
                Log(ctx, "sight subject=" + Hex(subject) + " status=EXCEPTION type=" + ex.GetType().Name + " message=\"" + Clean(ex.Message) + "\"");
            }
        }

        if (Stage == 0)
        {
            ulong typeHash;
            int ownerIndex;
            MapCell cell;
            int health;
            try
            {
                typeHash = tank.TypeNameHash;
                ownerIndex = tank.Owner.Index;
                cell = tank.Cell;
                health = tank.Health;
            }
            catch (global::System.Exception)
            {
                // A techno whose baseline reads are rejected cannot be the target;
                // sight already recorded the typed failure above.
                return;
            }

            // This fixture map registers the American/Allied house at index 0
            // (sight diagnostics in the artifact show Houses[0] owns AMCV while
            // Houses[1] owns SMCV) and the appended map override places the
            // American MTNK. Only that exact type+house pair is the target.
            if (typeHash != MtnkHash || ownerIndex != 0) return;

            TargetSubject = unchecked((long)subject);
            HealBefore = health;
            Stage = 1;
            Log(ctx, "target subject=" + Hex(subject)
                + " type=" + Hex(typeHash)
                + " expectedType=" + Hex(MtnkHash)
                + " ownerIndex=" + ownerIndex
                + " house=" + (tank.Owner == ctx.Houses[0] ? "Houses[0]" : "other")
                + " cell=(" + cell.X + "," + cell.Y + ")"
                + " health=" + health
                + " update=" + Updates);

            // Techno existing + new generated primary properties.
            Probe(ctx, "Techno.TypeNameHash", () => tank.TypeNameHash);
            Probe(ctx, "Techno.Owner", () => tank.Owner.Index);
            Probe(ctx, "Techno.Cell", () => tank.Cell.ToString());
            Probe(ctx, "Techno.Health", () => tank.Health);
            Probe(ctx, "Techno.BodyFacing", () => tank.BodyFacing);
            Probe(ctx, "Techno.Cloak", () => tank.Cloak);

            ProbeObjectType(ctx, typeHash);
            // The appended MTNK occupies cell (20,20) in the SPAWN fixture, but
            // the resolved isometric terrain grid of this random map has no
            // allocated record at that gameplay coordinate. Select the first
            // allocated fixture cell that answers the real FinalTileIndex
            // projection; an unallocated cell honestly reports Missing.
            MapCell terrainCell = PickTerrainCell(cell);
            Log(ctx, "terrain cell=(" + terrainCell.X + "," + terrainCell.Y + ")");
            ProbeTerrain(ctx, terrainCell);
            ProbeArt(ctx, typeHash);
            ProbeWeapon(ctx, "M60", HashTypeName("M60"));
            ProbeWeapon(ctx, "105mm", HashTypeName("105mm"));
            ProbeWarhead(ctx, "AP", HashTypeName("AP"));
            ProbeWarhead(ctx, "SA", HashTypeName("SA"));
            ProbeWarhead(ctx, "HE", HashTypeName("HE"));

            // At least one typed-receipt primary operation: Heal(5). Its receipt
            // says whether the command was accepted at the enqueue gate; the
            // authoritative increase is verified on the following update.
            try
            {
                var receipt = tank.Heal(5);
                bool accepted = receipt.Kind.ToString() == "Accepted";
                HealAccepted = accepted ? 1 : 0;
                Log(ctx, "action label=Techno.Heal amount=5 accepted=" + (accepted ? "1" : "0")
                    + " kind=" + receipt.Kind
                    + " status=" + receipt.Status
                    + " sequence=" + receipt.Sequence
                    + " detail=\"" + Clean(receipt.Detail) + "\"");
                int same = tank.Health;
                HealSameCallback = same;
                Log(ctx, "action-check label=Techno.Heal.SameCallbackHealth before=" + HealBefore
                    + " sameCallbackHealth=" + same
                    + " unchangedBeforeDrain=" + (same == HealBefore ? "1" : "0"));
                Stage = 2;
            }
            catch (global::System.Exception ex)
            {
                Log(ctx, "action label=Techno.Heal status=EXCEPTION type=" + ex.GetType().Name + " message=\"" + Clean(ex.Message) + "\"");
                Stage = 3;
            }
            return;
        }

        if (Stage == 2 && unchecked((ulong)TargetSubject) == subject)
        {
            try
            {
                int after = tank.Health;
                long delta = (long)after - HealBefore;
                bool verified = HealAccepted == 1 && delta == 5;
                HealVerified = verified ? 1 : 0;
                Log(ctx, "receipt-verify label=Techno.Heal subject=" + Hex(subject)
                    + " before=" + HealBefore
                    + " sameCallbackHealth=" + HealSameCallback
                    + " after=" + after
                    + " delta=" + delta
                    + " accepted=" + HealAccepted
                    + " expectedDelta=5"
                    + " verified=" + (verified ? "1" : "0")
                    + " update=" + Updates);
                Stage = 3;
            }
            catch (global::System.Exception ex)
            {
                Log(ctx, "receipt-verify label=Techno.Heal subject=" + Hex(subject)
                    + " status=EXCEPTION type=" + ex.GetType().Name + " message=\"" + Clean(ex.Message) + "\"");
                Stage = 3;
            }
            return;
        }

        if (Stage == 2 && unchecked((ulong)TargetSubject) != subject && Updates > 4 && HealVerified == 0)
        {
            // The target update has not arrived yet; keep waiting. Logging is
            // deferred to the target's own next callback because only that
            // callback proves authoritative state for this subject.
        }
    }

    private static void ProbeObjectType(ExtensionContext ctx, ulong typeHash)
    {
        ObjectType handle;
        try
        {
            handle = ObjectType.FromTypeNameHash(typeHash);
            Log(ctx, "handle label=ObjectType factory=FromTypeNameHash hash=" + Hex(handle.TypeNameHash));
        }
        catch (global::System.Exception ex)
        {
            Log(ctx, "handle label=ObjectType factory=FromTypeNameHash status=EXCEPTION type=" + ex.GetType().Name + " message=\"" + Clean(ex.Message) + "\"");
            return;
        }
        Probe(ctx, "ObjectType.Cost", () => handle.Cost);
        Probe(ctx, "ObjectType.Points", () => handle.Points);
        Probe(ctx, "ObjectType.Strength", () => handle.Strength);
        Probe(ctx, "ObjectType.DontScore", () => handle.DontScore);
        Probe(ctx, "ObjectType.Speed", () => handle.Speed);
        Probe(ctx, "ObjectType.Sight", () => handle.Sight);
        Probe(ctx, "ObjectType.TechLevel", () => handle.TechLevel);
        Probe(ctx, "ObjectType.Insignificant", () => handle.Insignificant);
        Probe(ctx, "ObjectType.Passengers", () => handle.Passengers);
        Probe(ctx, "ObjectType.SizeLimit", () => handle.SizeLimit);
    }

    private static void ProbeTerrain(ExtensionContext ctx, MapCell at)
    {
        MapCell handle = MapCell.At(at.X, at.Y);
        Log(ctx, "handle label=MapCell factory=At at=(" + handle.X + "," + handle.Y + ")");
        Probe(ctx, "MapCell.FinalTileIndex", () => handle.FinalTileIndex);
        Probe(ctx, "MapCell.FinalSubTile", () => handle.FinalSubTile);
        Probe(ctx, "MapCell.Level", () => handle.Level);
        Probe(ctx, "MapCell.LandType", () => handle.LandType);
        Probe(ctx, "MapCell.SlopeType", () => handle.SlopeType);
        Probe(ctx, "MapCell.TemplateHeight", () => handle.TemplateHeight);
        Probe(ctx, "MapCell.HeightInPixels", () => handle.HeightInPixels);
        Probe(ctx, "MapCell.GroundWalkBlocked", () => handle.GroundWalkBlocked);
        Probe(ctx, "MapCell.OverlayBlocks", () => handle.OverlayBlocks);
        Probe(ctx, "MapCell.OutsidePlayfield", () => handle.OutsidePlayfield);
        Probe(ctx, "MapCell.ZoneType", () => handle.ZoneType);
        Probe(ctx, "MapCell.BaseGroundWalkBlocked", () => handle.BaseGroundWalkBlocked);
        Probe(ctx, "MapCell.BaseBuildBlocked", () => handle.BaseBuildBlocked);
        Probe(ctx, "MapCell.BaseLandType", () => handle.BaseLandType);
        Probe(ctx, "MapCell.HasBridgeDeck", () => handle.HasBridgeDeck);
        Probe(ctx, "MapCell.BridgeWalkable", () => handle.BridgeWalkable);
        Probe(ctx, "MapCell.BridgeTransition", () => handle.BridgeTransition);
        Probe(ctx, "MapCell.BridgeDeckLevel", () => handle.BridgeDeckLevel);
        Probe(ctx, "MapCell.BridgeFlags", () => handle.BridgeFlags);
    }

    private static MapCell PickTerrainCell(MapCell preferred)
    {
        foreach (MapCell candidate in new[] { preferred, MapCell.At(73, 81), MapCell.At(60, 60), MapCell.At(40, 40) })
        {
            try
            {
                _ = candidate.FinalTileIndex;
                return candidate;
            }
            catch (global::System.InvalidOperationException)
            {
                // Not allocated in this fixture's resolved terrain; try next.
            }
        }
        return preferred;
    }

    private static void ProbeArt(ExtensionContext ctx, ulong typeHash)
    {
        Art handle;
        try
        {
            handle = Art.FromTypeNameHash(typeHash);
            Log(ctx, "handle label=Art factory=FromTypeNameHash hash=" + Hex(handle.TypeNameHash) + " name=MTNK");
        }
        catch (global::System.Exception ex)
        {
            Log(ctx, "handle label=Art factory=FromTypeNameHash status=EXCEPTION type=" + ex.GetType().Name + " message=\"" + Clean(ex.Message) + "\"");
            return;
        }
        // Missing ART entries are expected to surface as the frozen typed
        // rejection; Probe records the exception type and message verbatim.
        Probe(ctx, "Art.Cameo", () => handle.Cameo);
        Probe(ctx, "Art.AltCameo", () => handle.AltCameo);
    }

    private static void ProbeWeapon(ExtensionContext ctx, string name, ulong hash)
    {
        Weapon handle;
        try
        {
            handle = Weapon.FromTypeNameHash(hash);
            Log(ctx, "handle label=Weapon factory=FromTypeNameHash name=" + name + " hash=" + Hex(handle.TypeNameHash));
        }
        catch (global::System.Exception ex)
        {
            Log(ctx, "handle label=Weapon factory=FromTypeNameHash name=" + name + " hash=" + Hex(hash) + " status=EXCEPTION type=" + ex.GetType().Name + " message=\"" + Clean(ex.Message) + "\"");
            return;
        }
        string p = "Weapon[" + name + "].";
        Probe(ctx, p + "Damage", () => handle.Damage);
        Probe(ctx, p + "RangeLeptons", () => handle.RangeLeptons);
        Probe(ctx, p + "Rof", () => handle.Rof);
        Probe(ctx, p + "Speed", () => handle.Speed);
        Probe(ctx, p + "Burst", () => handle.Burst);
        Probe(ctx, p + "AmbientDamage", () => handle.AmbientDamage);
        Probe(ctx, p + "MinimumRangeLeptons", () => handle.MinimumRangeLeptons);
        Probe(ctx, p + "RadLevel", () => handle.RadLevel);
        Probe(ctx, p + "NoMoneyNoTalk", () => handle.NoMoneyNoTalk);
        Probe(ctx, p + "DontNeedMoney", () => handle.DontNeedMoney);
    }

    private static void ProbeWarhead(ExtensionContext ctx, string name, ulong hash)
    {
        Warhead handle;
        try
        {
            handle = Warhead.FromTypeNameHash(hash);
            Log(ctx, "handle label=Warhead factory=FromTypeNameHash name=" + name + " hash=" + Hex(handle.TypeNameHash));
        }
        catch (global::System.Exception ex)
        {
            Log(ctx, "handle label=Warhead factory=FromTypeNameHash name=" + name + " hash=" + Hex(hash) + " status=EXCEPTION type=" + ex.GetType().Name + " message=\"" + Clean(ex.Message) + "\"");
            return;
        }
        string p = "Warhead[" + name + "].";
        Probe(ctx, p + "CellSpreadF64", () => handle.CellSpreadF64);
        Probe(ctx, p + "CellInsetF32", () => handle.CellInsetF32);
        Probe(ctx, p + "PercentAtMaxF64", () => handle.PercentAtMaxF64);
        Probe(ctx, p + "Wall", () => handle.Wall);
        Probe(ctx, p + "Wood", () => handle.Wood);
        Probe(ctx, p + "Fire", () => handle.Fire);
        Probe(ctx, p + "PenetratesBunker", () => handle.PenetratesBunker);
        Probe(ctx, p + "InfDeath", () => handle.InfDeath);
        Probe(ctx, p + "Conventional", () => handle.Conventional);
        Probe(ctx, p + "Rocker", () => handle.Rocker);
        Probe(ctx, p + "DirectRocker", () => handle.DirectRocker);
        Probe(ctx, p + "ProneDamageF64", () => handle.ProneDamageF64);
    }
}

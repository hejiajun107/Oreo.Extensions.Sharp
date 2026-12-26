// Round86 Phase3 full-surface real-consumer sample. This file deliberately has
// exactly one using directive: `using Oreo.Extensions;`. It never imports
// Bindings, Inventory, Operations, a host, a port, a proxy or a raw accessor
// id. Every value below is read from the generated public mod-facing handles
// and views at the callback access point, through ordinary generated members.
using Oreo.Extensions;

namespace FullSurfaceConsumerDemo;

/// <summary>
/// Real engine consumer for the phase4-fixed full-surface generated API. On the
/// American MTNK (type hash FNV-1a 64 of "MTNK", owned by house index 0 in the
/// fixture map with the appended [Units] override) this component:
///   * reads generated Techno view properties/methods (HealthView, HealthRatio,
///     MissionView, TypeFactsFoundation, nullable PassengerCargoPassengers,
///     VoxelRecoil, nullable Shield, LocomotorStateTrackDestination),
///     parameterized and tuple-taking methods (FootprintContainsCell,
///     DisguiseHouse with Option argument), nullable strings, enums, Vec and
///     array views;
///   * reads generated ObjectType string-Vec projections and new parameterized
///     methods; generated Weapon/Warhead Vec projections; generated Art string
///     and array projections;
///   * reads the Rules, World, TerrainGrid and ArtRegistry ambient handles,
///     including a nullable Result view, enum-like views with nullable payload,
///     fixed arrays, tuples and parameterized grid methods;
///   * calls the existing typed-receipt Techno.Heal(5), logs the receipt and
///     the same-callback authoritative Health, then verifies on the next
///     TechnoUpdate that authoritative Health and HealthView.Current both
///     increased by 5.
/// Every line carries the stable marker [[FULL-CONSUMER]]; each read is guarded
/// and a failed read is logged as status=EXCEPTION with the exception type and
/// message and never crashes the hook.
/// </summary>
[OreoExtension(Id = "demo.fullsurface.consumer", Version = "1.0.0", Schema = 1)]
[OreoHookBinding(OreoAbi.HookTechnoUpdate)]
[OreoGlobal(OreoAbi.HookTechnoUpdate)]
public partial class FullSurfaceConsumerComponent : OreoExtensionBase
{
    private static readonly ulong MtnkHash = HashTypeName("MTNK");
    private static readonly global::System.Globalization.CultureInfo Inv = global::System.Globalization.CultureInfo.InvariantCulture;

    private ExtensionContext? _context;
    private readonly global::System.Collections.Generic.HashSet<ulong> _seen = new();
    private int _values;
    private int _exceptions;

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

    private static string Hex(ulong value) => "0x" + value.ToString("x16", Inv);

    private static string Clean(string text) =>
        text.Replace('\r', ' ').Replace('\n', ' ').Replace('"', '\'');

    private static string Fmt<T>(T value)
    {
        object? boxed = value;
        if (boxed is null) return "null";
        if (boxed is string s) return "\"" + Clean(s) + "\"";
        if (boxed is double d) return d.ToString("R", Inv);
        if (boxed is float f) return f.ToString("R", Inv);
        if (boxed is bool b) return b ? "true" : "false";
        if (boxed is global::System.Collections.IEnumerable seq)
        {
            var parts = new global::System.Collections.Generic.List<string>();
            foreach (object? item in seq) parts.Add(item is null ? "null" : Fmt(item));
            return "[" + string.Join(",", parts) + "]";
        }
        return global::System.Convert.ToString(boxed, Inv) ?? "null";
    }

    private static void Log(ExtensionContext? ctx, string text)
    {
        if (ctx == null) return;
        try { ctx.Log("[[FULL-CONSUMER]] " + text); } catch { }
    }

    private static string ExceptionLine(string label, global::System.Exception ex) =>
        "read label=" + label + " status=EXCEPTION type=" + ex.GetType().Name + " message=\"" + Clean(ex.Message) + "\"";

    private void Probe<T>(ExtensionContext ctx, string label, global::System.Func<T> read)
    {
        try
        {
            T value = read();
            _values++;
            Log(ctx, "read label=" + label + " status=Value value=" + Fmt(value));
        }
        catch (global::System.Exception ex)
        {
            _exceptions++;
            Log(ctx, ExceptionLine(label, ex));
        }
    }

    public override void OnRegister(ExtensionContext context)
    {
        _context = context;
        Log(context, "registered component=demo.fullsurface.consumer schema=1 hashfn=fnv1a64"
            + " mtnk=" + Hex(MtnkHash)
            + " M60=" + Hex(HashTypeName("M60"))
            + " 105mm=" + Hex(HashTypeName("105mm"))
            + " AP=" + Hex(HashTypeName("AP"))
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
                return;
            }

            // American MTNK fixture target: type hash of "MTNK" owned by house 0.
            if (typeHash != MtnkHash || ownerIndex != 0) return;

            TargetSubject = unchecked((long)subject);
            HealBefore = health;
            _values = 0;
            _exceptions = 0;
            Stage = 1;
            Log(ctx, "target subject=" + Hex(subject)
                + " type=" + Hex(typeHash)
                + " expectedType=" + Hex(MtnkHash)
                + " ownerIndex=" + ownerIndex
                + " house=" + (tank.Owner == ctx.Houses[0] ? "Houses[0]" : "other")
                + " cell=(" + cell.X + "," + cell.Y + ")"
                + " health=" + health
                + " update=" + Updates);

            ProbeTechno(ctx, tank);
            ProbeObjectType(ctx, typeHash);
            ProbeWeapon(ctx, "M60", HashTypeName("M60"));
            ProbeWeapon(ctx, "105mm", HashTypeName("105mm"));
            ProbeWarhead(ctx, "AP", HashTypeName("AP"));
            ProbeWarhead(ctx, "HE", HashTypeName("HE"));
            ProbeArt(ctx, typeHash);
            ProbeRules(ctx);
            ProbeWorld(ctx);
            ProbeTerrainGrid(ctx);
            ProbeArtRegistry(ctx);

            Log(ctx, "probe-summary value=" + _values + " exception=" + _exceptions + " total=" + (_values + _exceptions));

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

                string viewText = "unread";
                bool viewMatches = false;
                try
                {
                    int viewAfter = tank.HealthView.Current;
                    viewMatches = viewAfter == after;
                    viewText = viewAfter.ToString(Inv);
                }
                catch (global::System.Exception ex)
                {
                    Log(ctx, ExceptionLine("Techno.HealthView.Current@verify", ex));
                }

                Log(ctx, "receipt-verify label=Techno.Heal subject=" + Hex(subject)
                    + " before=" + HealBefore
                    + " sameCallbackHealth=" + HealSameCallback
                    + " after=" + after
                    + " delta=" + delta
                    + " accepted=" + HealAccepted
                    + " expectedDelta=5"
                    + " verified=" + (verified ? "1" : "0")
                    + " healthViewAfter=" + viewText
                    + " healthViewMatches=" + (viewMatches ? "1" : "0")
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
    }

    private void ProbeTechno(ExtensionContext ctx, Techno tank)
    {
        // Existing baseline read plus generated views on the same live handle.
        Probe(ctx, "Techno.Health", () => tank.Health);
        Probe(ctx, "Techno.HealthView.Current", () => tank.HealthView.Current);
        Probe(ctx, "Techno.HealthView.IsFull(300)", () => tank.HealthView.IsFull(300));
        Probe(ctx, "Techno.HealthView.CompareRatio(300,0.5)", () => tank.HealthView.CompareRatio(300, 0.5));
        Probe(ctx, "Techno.HealthView.Ratio(300)", () => tank.HealthView.Ratio(300).ToString());
        Probe(ctx, "Techno.HealthRatio(300)", () => tank.HealthRatio(300).ToString());

        Probe(ctx, "Techno.MissionView.Current.Raw", () => tank.MissionView.Current.Raw);
        Probe(ctx, "Techno.MissionView.Current.Known", () => tank.MissionView.Current.Known);
        Probe(ctx, "Techno.MissionView.AiCounter", () => tank.MissionView.AiCounter);
        Probe(ctx, "Techno.MissionView.HandlerState", () => tank.MissionView.HandlerState);
        Probe(ctx, "Techno.MissionView.MissionStartFrame", () => tank.MissionView.MissionStartFrame);
        Probe(ctx, "Techno.MissionView.MovementBypassLatch", () => tank.MissionView.MovementBypassLatch);

        Probe(ctx, "Techno.TypeFactsFoundation.Discriminant", () => tank.TypeFactsFoundation.Discriminant);
        Probe(ctx, "Techno.TypeFactsFoundation.Variant", () => tank.TypeFactsFoundation.Variant);
        Probe(ctx, "Techno.TypeFactsFoundation.Item0", () => tank.TypeFactsFoundation.Item0);

        // Phase4 optional path: nullable generated Vec<String> view over MTNK
        // passenger cargo (no cargo on this target -> null, not an exception).
        Probe(ctx, "Techno.PassengerCargoPassengers.HasValue", () => tank.PassengerCargoPassengers.HasValue);
        Probe(ctx, "Techno.PassengerCargoPassengers?.Count", () => tank.PassengerCargoPassengers?.Count);
        Probe(ctx, "Techno.PassengerCargoPassengers?.IsEmpty", () => tank.PassengerCargoPassengers?.IsEmpty);
        Probe(ctx, "Techno.PassengerCargoPassengers?.ToArray", () => tank.PassengerCargoPassengers?.ToArray());

        // Generated fixed-array/component views on VoxelRecoil.
        Probe(ctx, "Techno.VoxelRecoil.Arity", () => tank.VoxelRecoil.Arity);
        Probe(ctx, "Techno.VoxelRecoil.Item2", () => tank.VoxelRecoil.Item2);
        Probe(ctx, "Techno.VoxelRecoil.Item1.Item0", () => tank.VoxelRecoil.Item1.Item0);
        Probe(ctx, "Techno.VoxelRecoil.Item1.Item1", () => tank.VoxelRecoil.Item1.Item1);
        Probe(ctx, "Techno.VoxelRecoil.Item1.ToArray", () => tank.VoxelRecoil.Item1.ToArray());
        Probe(ctx, "Techno.VoxelRecoil.ToArray", () => tank.VoxelRecoil.ToArray());

        // Phase4 optional path: nullable view, nullable view leafs and nullable string.
        Probe(ctx, "Techno.Shield.HasValue", () => tank.Shield.HasValue);
        Probe(ctx, "Techno.Shield?.Hp", () => tank.Shield?.Hp);
        Probe(ctx, "Techno.Shield?.IsActive", () => tank.Shield?.IsActive);
        Probe(ctx, "Techno.Shield?.Online", () => tank.Shield?.Online);
        Probe(ctx, "Techno.Shield?.TypeName", () => tank.Shield?.TypeName);
        Probe(ctx, "Techno.ShieldStateTypeName", () => tank.ShieldStateTypeName);

        // Generated tuple-taking and nullable-argument methods.
        Probe(ctx, "Techno.FootprintContainsCell(20,20)", () => tank.FootprintContainsCell(((ushort)20, (ushort)20)));
        Probe(ctx, "Techno.FootprintContainsCell(0,0)", () => tank.FootprintContainsCell(((ushort)0, (ushort)0)));
        Probe(ctx, "Techno.DisguiseHouse(false,0u,true)", () => tank.DisguiseHouse(false, 0u, true));
        Probe(ctx, "Techno.DisguiseHouse(true,null,false)", () => tank.DisguiseHouse(true, null, false));

        // Parameterized view-returning method on the locomotor state (Drive track family).
        Probe(ctx, "Techno.LocomotorStateTrackDestination(Drive).HasValue", () => tank.LocomotorStateTrackDestination(TrackFamily.Drive).HasValue);
        Probe(ctx, "Techno.LocomotorStateTrackDestination(Drive)?.X", () => tank.LocomotorStateTrackDestination(TrackFamily.Drive)?.X);
        Probe(ctx, "Techno.LocomotorStateTrackDestination(Drive)?.Y", () => tank.LocomotorStateTrackDestination(TrackFamily.Drive)?.Y);
        Probe(ctx, "Techno.LocomotorStateTrackDestination(Drive)?.Z", () => tank.LocomotorStateTrackDestination(TrackFamily.Drive)?.Z);
    }

    private void ProbeObjectType(ExtensionContext ctx, ulong typeHash)
    {
        ObjectType handle;
        try
        {
            handle = ObjectType.FromTypeNameHash(typeHash);
            Log(ctx, "handle label=ObjectType factory=FromTypeNameHash hash=" + Hex(handle.TypeNameHash));
        }
        catch (global::System.Exception ex)
        {
            _exceptions++;
            Log(ctx, "handle label=ObjectType factory=FromTypeNameHash status=EXCEPTION type=" + ex.GetType().Name + " message=\"" + Clean(ex.Message) + "\"");
            return;
        }

        Probe(ctx, "ObjectType.Cost", () => handle.Cost);
        Probe(ctx, "ObjectType.Strength", () => handle.Strength);
        Probe(ctx, "ObjectType.Speed", () => handle.Speed);
        Probe(ctx, "ObjectType.Sight", () => handle.Sight);
        Probe(ctx, "ObjectType.Passengers", () => handle.Passengers);
        Probe(ctx, "ObjectType.SizeLimit", () => handle.SizeLimit);

        // Phase3 Vec<String> / Vec<String?> projections.
        Probe(ctx, "ObjectType.WeaponList.Count", () => handle.WeaponList.Count);
        Probe(ctx, "ObjectType.WeaponList.IsEmpty", () => handle.WeaponList.IsEmpty);
        Probe(ctx, "ObjectType.WeaponList.ToArray", () => handle.WeaponList.ToArray());
        Probe(ctx, "ObjectType.EliteWeaponList.Count", () => handle.EliteWeaponList.Count);
        Probe(ctx, "ObjectType.EliteWeaponList.ToArray", () => handle.EliteWeaponList.ToArray());
        Probe(ctx, "ObjectType.MoveSound.Count", () => handle.MoveSound.Count);
        Probe(ctx, "ObjectType.MoveSound.ToArray", () => handle.MoveSound.ToArray());
        Probe(ctx, "ObjectType.VoiceSelect.Count", () => handle.VoiceSelect.Count);
        Probe(ctx, "ObjectType.VoiceSelect.ToArray", () => handle.VoiceSelect.ToArray());
        Probe(ctx, "ObjectType.Owner.Count", () => handle.Owner.Count);
        Probe(ctx, "ObjectType.Owner.ToArray", () => handle.Owner.ToArray());
        Probe(ctx, "ObjectType.DigitalDisplayTypes.Count", () => handle.DigitalDisplayTypes.Count);
        Probe(ctx, "ObjectType.DigitalDisplayTypes.ToArray", () => handle.DigitalDisplayTypes.ToArray());
        Probe(ctx, "ObjectType.ExplosionAnims.Count", () => handle.ExplosionAnims.Count);
        Probe(ctx, "ObjectType.ExplosionAnims.ToArray", () => handle.ExplosionAnims.ToArray());

        // Phase3 parameterized methods with nullable/bool/ulong arguments.
        Probe(ctx, "ObjectType.BuildingSensorRange(true,null,false,false)", () => handle.BuildingSensorRange(true, null, false, false));
        Probe(ctx, "ObjectType.AresTechnoRadialRadius(null)", () => handle.AresTechnoRadialRadius((int?)null));
        Probe(ctx, "ObjectType.GunnerTurretsWeaponUiName(0)", () => handle.GunnerTurretsWeaponUiName(0));
    }

    private void ProbeWeapon(ExtensionContext ctx, string name, ulong hash)
    {
        Weapon handle;
        try
        {
            handle = Weapon.FromTypeNameHash(hash);
            Log(ctx, "handle label=Weapon factory=FromTypeNameHash name=" + name + " hash=" + Hex(handle.TypeNameHash));
        }
        catch (global::System.Exception ex)
        {
            _exceptions++;
            Log(ctx, "handle label=Weapon factory=FromTypeNameHash name=" + name + " hash=" + Hex(hash) + " status=EXCEPTION type=" + ex.GetType().Name + " message=\"" + Clean(ex.Message) + "\"");
            return;
        }

        string p = "Weapon[" + name + "].";
        Probe(ctx, p + "Damage", () => handle.Damage);
        Probe(ctx, p + "RangeLeptons", () => handle.RangeLeptons);
        Probe(ctx, p + "Report.Count", () => handle.Report.Count);
        Probe(ctx, p + "Report.IsEmpty", () => handle.Report.IsEmpty);
        Probe(ctx, p + "Report.ToArray", () => handle.Report.ToArray());
        Probe(ctx, p + "Anim.Count", () => handle.Anim.Count);
        Probe(ctx, p + "Anim.ToArray", () => handle.Anim.ToArray());
        Probe(ctx, p + "DownReport.Count", () => handle.DownReport.Count);
        Probe(ctx, p + "DownReport.ToArray", () => handle.DownReport.ToArray());
        Probe(ctx, p + "AttachEffectRequiredTypes.Count", () => handle.AttachEffectRequiredTypes.Count);
        Probe(ctx, p + "AttachEffectRequiredTypes.ToArray", () => handle.AttachEffectRequiredTypes.ToArray());
    }

    private void ProbeWarhead(ExtensionContext ctx, string name, ulong hash)
    {
        Warhead handle;
        try
        {
            handle = Warhead.FromTypeNameHash(hash);
            Log(ctx, "handle label=Warhead factory=FromTypeNameHash name=" + name + " hash=" + Hex(handle.TypeNameHash));
        }
        catch (global::System.Exception ex)
        {
            _exceptions++;
            Log(ctx, "handle label=Warhead factory=FromTypeNameHash name=" + name + " hash=" + Hex(hash) + " status=EXCEPTION type=" + ex.GetType().Name + " message=\"" + Clean(ex.Message) + "\"");
            return;
        }

        string p = "Warhead[" + name + "].";
        Probe(ctx, p + "CellSpreadF64", () => handle.CellSpreadF64);
        Probe(ctx, p + "Wall", () => handle.Wall);
        Probe(ctx, p + "InfDeath", () => handle.InfDeath);
        Probe(ctx, p + "AnimList.Count", () => handle.AnimList.Count);
        Probe(ctx, p + "AnimList.ToArray", () => handle.AnimList.ToArray());
        Probe(ctx, p + "DebrisTypes.Count", () => handle.DebrisTypes.Count);
        Probe(ctx, p + "DebrisTypes.ToArray", () => handle.DebrisTypes.ToArray());
        Probe(ctx, p + "PhobosWarheadAnimRulesSplashList?.Count", () => handle.PhobosWarheadAnimRulesSplashList?.Count);
        Probe(ctx, p + "PhobosWarheadAnimRulesSplashListNames().Count", () => handle.PhobosWarheadAnimRulesSplashListNames().Count);
        Probe(ctx, p + "PhobosWarheadAnimRulesSplashListNames().ToArray", () => handle.PhobosWarheadAnimRulesSplashListNames().ToArray());
    }

    private void ProbeArt(ExtensionContext ctx, ulong typeHash)
    {
        Art handle;
        try
        {
            handle = Art.FromTypeNameHash(typeHash);
            Log(ctx, "handle label=Art factory=FromTypeNameHash hash=" + Hex(handle.TypeNameHash) + " name=MTNK");
        }
        catch (global::System.Exception ex)
        {
            _exceptions++;
            Log(ctx, "handle label=Art factory=FromTypeNameHash status=EXCEPTION type=" + ex.GetType().Name + " message=\"" + Clean(ex.Message) + "\"");
            return;
        }

        Probe(ctx, "Art.Voxel", () => handle.Voxel);
        Probe(ctx, "Art.YDrawOffset", () => handle.YDrawOffset);
        Probe(ctx, "Art.ModelDeclFile", () => handle.ModelDeclFile);
        Probe(ctx, "Art.ModelDeclVoxels?.Length", () => handle.ModelDeclVoxels?.Length);
        Probe(ctx, "Art.ModelDeclVoxels?.ToArray", () => handle.ModelDeclVoxels?.ToArray());
        Probe(ctx, "Art.PictureDeclFile", () => handle.PictureDeclFile);
        Probe(ctx, "Art.PictureDeclSize?.Length", () => handle.PictureDeclSize?.Length);
        Probe(ctx, "Art.PictureDeclSize?.ToArray", () => handle.PictureDeclSize?.ToArray());
    }

    private void ProbeRules(ExtensionContext ctx)
    {
        Rules rules;
        try
        {
            rules = Rules.Global();
            Log(ctx, "handle label=Rules factory=Global");
        }
        catch (global::System.Exception ex)
        {
            _exceptions++;
            Log(ctx, "handle label=Rules factory=Global status=EXCEPTION type=" + ex.GetType().Name + " message=\"" + Clean(ex.Message) + "\"");
            return;
        }

        Probe(ctx, "Rules.GeneralRulesLightningWarhead", () => rules.GeneralRulesLightningWarhead);
        Probe(ctx, "Rules.GeneralRulesMutateWarhead", () => rules.GeneralRulesMutateWarhead);
        Probe(ctx, "Rules.GeneralRulesWeaponNullifyAnim", () => rules.GeneralRulesWeaponNullifyAnim);
        Probe(ctx, "Rules.BuildConstTypes.Count", () => rules.BuildConstTypes.Count);
        Probe(ctx, "Rules.BuildConstTypes.ToArray", () => rules.BuildConstTypes.ToArray());
        Probe(ctx, "Rules.ConcreteWallTypes.Count", () => rules.ConcreteWallTypes.Count);
        Probe(ctx, "Rules.ConcreteWallTypes.ToArray", () => rules.ConcreteWallTypes.ToArray());
        Probe(ctx, "Rules.ShipyardTypes.Count", () => rules.ShipyardTypes.Count);
        Probe(ctx, "Rules.ShipyardTypes.ToArray", () => rules.ShipyardTypes.ToArray());
        Probe(ctx, "Rules.GeneralRulesWeatherConClouds.Count", () => rules.GeneralRulesWeatherConClouds.Count);
        Probe(ctx, "Rules.GeneralRulesWeatherConClouds.ToArray", () => rules.GeneralRulesWeatherConClouds.ToArray());
        Probe(ctx, "Rules.GeneralRulesPipGenericSize.Length", () => rules.GeneralRulesPipGenericSize.Length);
        Probe(ctx, "Rules.GeneralRulesPipGenericSize.Item0", () => rules.GeneralRulesPipGenericSize.Item0);
        Probe(ctx, "Rules.GeneralRulesPipGenericSize.Item1", () => rules.GeneralRulesPipGenericSize.Item1);
        Probe(ctx, "Rules.GeneralRulesPipGenericSize.ToArray", () => rules.GeneralRulesPipGenericSize.ToArray());
    }

    private void ProbeWorld(ExtensionContext ctx)
    {
        World world;
        try
        {
            world = World.Global();
            Log(ctx, "handle label=World factory=Global");
        }
        catch (global::System.Exception ex)
        {
            _exceptions++;
            Log(ctx, "handle label=World factory=Global status=EXCEPTION type=" + ex.GetType().Name + " message=\"" + Clean(ex.Message) + "\"");
            return;
        }

        // Struct view over live simulation parity digest.
        Probe(ctx, "World.ParityDigest.Tick", () => world.ParityDigest.Tick);
        Probe(ctx, "World.ParityDigest.EntityCount", () => world.ParityDigest.EntityCount);
        Probe(ctx, "World.ParityDigest.EntityStateHash", () => world.ParityDigest.EntityStateHash);
        Probe(ctx, "World.ParityDigest.HouseCount", () => world.ParityDigest.HouseCount);
        Probe(ctx, "World.ParityDigest.RngIndexA", () => world.ParityDigest.RngIndexA);
        Probe(ctx, "World.ParityDigest.RngIndexB", () => world.ParityDigest.RngIndexB);
        Probe(ctx, "World.ParityDigest.ScenarioRngIndexA", () => world.ParityDigest.ScenarioRngIndexA);
        Probe(ctx, "World.ParityDigest.ScenarioRngIndexB", () => world.ParityDigest.ScenarioRngIndexB);

        Probe(ctx, "World.SimulationRngStateMain.Disabled", () => world.SimulationRngStateMain.Disabled);
        Probe(ctx, "World.SimulationRngStateMain.IndexA", () => world.SimulationRngStateMain.IndexA);
        Probe(ctx, "World.SimulationRngStateMain.IndexB", () => world.SimulationRngStateMain.IndexB);

        // Result-returning getter projected as a nullable generated result view.
        Probe(ctx, "World.ResolvedTerrainGridCaptureSavedTemplate.HasValue", () => world.ResolvedTerrainGridCaptureSavedTemplate.HasValue);
        Probe(ctx, "World.ResolvedTerrainGridCaptureSavedTemplate?.Discriminant", () => world.ResolvedTerrainGridCaptureSavedTemplate?.Discriminant);
        Probe(ctx, "World.ResolvedTerrainGridCaptureSavedTemplate?.Variant", () => world.ResolvedTerrainGridCaptureSavedTemplate?.Variant);
        Probe(ctx, "World.ResolvedTerrainGridCaptureSavedTemplate?.IsOk", () => world.ResolvedTerrainGridCaptureSavedTemplate?.IsOk);

        // Remaining valid ambient world projections and tuple-taking methods.
        // (Phase3's zero-arg HousesGet*/FogByOwnerGetWidth hidden-arg promotions
        // are deferred in phase4 and have been removed from this consumer.)
        Probe(ctx, "World.ScenarioSessionMapName", () => world.ScenarioSessionMapName);
        Probe(ctx, "World.RadiationCellLevel(20,20)", () => world.RadiationCellLevel(((ushort)20, (ushort)20)));
        Probe(ctx, "World.TerrainObjectsIdAt(20,20)", () => world.TerrainObjectsIdAt(((ushort)20, (ushort)20)));
    }

    private void ProbeTerrainGrid(ExtensionContext ctx)
    {
        TerrainGrid grid;
        try
        {
            grid = TerrainGrid.Global();
            Log(ctx, "handle label=TerrainGrid factory=Global");
        }
        catch (global::System.Exception ex)
        {
            _exceptions++;
            Log(ctx, "handle label=TerrainGrid factory=Global status=EXCEPTION type=" + ex.GetType().Name + " message=\"" + Clean(ex.Message) + "\"");
            return;
        }

        Probe(ctx, "TerrainGrid.Width", () => grid.Width);
        Probe(ctx, "TerrainGrid.Height", () => grid.Height);
        Probe(ctx, "TerrainGrid.LevelSpanMin", () => grid.LevelSpanMin);
        Probe(ctx, "TerrainGrid.LevelSpanMax", () => grid.LevelSpanMax);
        Probe(ctx, "TerrainGrid.HasTubes", () => grid.HasTubes);
        Probe(ctx, "TerrainGrid.MutationEpoch", () => grid.MutationEpoch);
        Probe(ctx, "TerrainGrid.UsesBundledIce", () => grid.UsesBundledIce);

        Probe(ctx, "TerrainGrid.SharedCellDummyDetachedOnThisThread", () => grid.SharedCellDummyDetachedOnThisThread);
        Probe(ctx, "TerrainGrid.SharedCellDummyLandType", () => grid.SharedCellDummyLandType);
        Probe(ctx, "TerrainGrid.SharedCellDummyRawTubeIndex", () => grid.SharedCellDummyRawTubeIndex);
        Probe(ctx, "TerrainGrid.SharedCellDummySnapshot.BridgeFlags0x1180", () => grid.SharedCellDummySnapshot.BridgeFlags0x1180);
        Probe(ctx, "TerrainGrid.SharedCellDummySnapshot.Level", () => grid.SharedCellDummySnapshot.Level);
        Probe(ctx, "TerrainGrid.SharedCellDummySnapshot.SlopeType", () => grid.SharedCellDummySnapshot.SlopeType);
        Probe(ctx, "TerrainGrid.SharedCellDummySnapshot.Coord.Item1", () => grid.SharedCellDummySnapshot.Coord.Item1);
        Probe(ctx, "TerrainGrid.SharedCellDummySnapshot.Coord.Item2", () => grid.SharedCellDummySnapshot.Coord.Item2);
        Probe(ctx, "TerrainGrid.SharedCellDummySnapshot.Coord.ToArray", () => grid.SharedCellDummySnapshot.Coord.ToArray());
        Probe(ctx, "TerrainGrid.SharedCellDummyOverlayFields.Length", () => grid.SharedCellDummyOverlayFields.Length);
        Probe(ctx, "TerrainGrid.SharedCellDummyOverlayFields.Item1", () => grid.SharedCellDummyOverlayFields.Item1);
        Probe(ctx, "TerrainGrid.SharedCellDummyOverlayFields.Item2", () => grid.SharedCellDummyOverlayFields.Item2);
        Probe(ctx, "TerrainGrid.SharedCellDummyOverlayFields.ToArray", () => grid.SharedCellDummyOverlayFields.ToArray());
        Probe(ctx, "TerrainGrid.SharedCellDummyDetach", () => grid.SharedCellDummyDetach.ToString());

        Probe(ctx, "TerrainGrid.NativeCellIdentity(20,20).Discriminant", () => grid.NativeCellIdentity(((short)20, (short)20)).Discriminant);
        Probe(ctx, "TerrainGrid.NativeCellIdentity(20,20).Variant", () => grid.NativeCellIdentity(((short)20, (short)20)).Variant);
        Probe(ctx, "TerrainGrid.NativeCellIdentity(20,20).Item0", () => grid.NativeCellIdentity(((short)20, (short)20)).Item0);

        Probe(ctx, "TerrainGrid.StepCoordByDirection(20,20,0)?.Item1", () => grid.StepCoordByDirection(((ushort)20, (ushort)20), (byte)0)?.Item1);
        Probe(ctx, "TerrainGrid.StepCoordByDirection(20,20,0)?.Item2", () => grid.StepCoordByDirection(((ushort)20, (ushort)20), (byte)0)?.Item2);
        Probe(ctx, "TerrainGrid.StepCoordByDirection(20,20,0)?.ToArray", () => grid.StepCoordByDirection(((ushort)20, (ushort)20), (byte)0)?.ToArray());
        Probe(ctx, "TerrainGrid.CorrectedHighBridgeDeckLevel(20,20)", () => grid.CorrectedHighBridgeDeckLevel(((ushort)20, (ushort)20)));
        Probe(ctx, "TerrainGrid.CorrectedHighBridgeBaseLevel(20,20)", () => grid.CorrectedHighBridgeBaseLevel(((ushort)20, (ushort)20)));

        // Phase4 replaces the hidden-arg RadarColorMetadata* promotions with an
        // explicit coordinate-taking method; probe it (nullable view for (20,20)).
        Probe(ctx, "TerrainGrid.CurrentTileRadarMetadata(20,20).HasValue", () => grid.CurrentTileRadarMetadata((ushort)20, (ushort)20).HasValue);
        Probe(ctx, "TerrainGrid.RadarColorValid(20,20)", () => grid.RadarColorValid((ushort)20, (ushort)20));
    }

    private void ProbeArtRegistry(ExtensionContext ctx)
    {
        ArtRegistry registry;
        try
        {
            registry = ArtRegistry.Global();
            Log(ctx, "handle label=ArtRegistry factory=Global");
        }
        catch (global::System.Exception ex)
        {
            _exceptions++;
            Log(ctx, "handle label=ArtRegistry factory=Global status=EXCEPTION type=" + ex.GetType().Name + " message=\"" + Clean(ex.Message) + "\"");
            return;
        }

        Probe(ctx, "ArtRegistry.IsEmpty", () => registry.IsEmpty);
        Probe(ctx, "ArtRegistry.Len", () => registry.Len);
        Probe(ctx, "ArtRegistry.AnimConfigsSerial", () => registry.AnimConfigsSerial);
        Probe(ctx, "ArtRegistry.DeclaresAnyPicture", () => registry.DeclaresAnyPicture);
        Probe(ctx, "ArtRegistry.BuildingAnimRoots.Count", () => registry.BuildingAnimRoots.Count);
        Probe(ctx, "ArtRegistry.BuildingAnimRoots.IsEmpty", () => registry.BuildingAnimRoots.IsEmpty);
        Probe(ctx, "ArtRegistry.BuildingAnimRoots.ToArray", () => registry.BuildingAnimRoots.ToArray());

        // Phase3's promoted ResolvedObjectArt* zero-arg properties are deferred;
        // the explicit-arg resolver remains public and is exercised below.
        Probe(ctx, "ArtRegistry.Get(MTNK).HasValue", () => registry.Get("MTNK").HasValue);
        Probe(ctx, "ArtRegistry.Get(MTNK)?.Image", () => registry.Get("MTNK")?.Image);
        Probe(ctx, "ArtRegistry.Get(MTNK)?.Cameo", () => registry.Get("MTNK")?.Cameo);
        Probe(ctx, "ArtRegistry.Get(MTNK)?.Voxel", () => registry.Get("MTNK")?.Voxel);
        Probe(ctx, "ArtRegistry.ExactEntry(MTNK).HasValue", () => registry.ExactEntry("MTNK").HasValue);
        Probe(ctx, "ArtRegistry.ExactEntry(MTNK)?.Image", () => registry.ExactEntry("MTNK")?.Image);
        Probe(ctx, "ArtRegistry.ExactEntry(MTNK)?.Voxel", () => registry.ExactEntry("MTNK")?.Voxel);
        Probe(ctx, "ArtRegistry.ResolveObjectArt(MTNK,MTNK).BaseArtId", () => registry.ResolveObjectArt("MTNK", "MTNK").BaseArtId);
        Probe(ctx, "ArtRegistry.ResolveObjectArt(MTNK,MTNK).ImageId", () => registry.ResolveObjectArt("MTNK", "MTNK").ImageId);
        Probe(ctx, "ArtRegistry.ResolveObjectArt(MTNK,MTNK).Entry.HasValue", () => registry.ResolveObjectArt("MTNK", "MTNK").Entry.HasValue);
    }
}

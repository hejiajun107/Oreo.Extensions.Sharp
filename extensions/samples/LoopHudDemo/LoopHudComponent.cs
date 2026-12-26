using System;
using System.Collections.Generic;
using System.Globalization;
using Oreo.Extensions;

namespace LoopHudDemo;

/// <summary>
/// LOOP-0 package-only, read-only, config-driven live HUD.
///
/// The component uses only public <c>Oreo.Extensions</c> APIs: typed C1
/// feature configuration (<see cref="FeatureIniSchema"/> /
/// <see cref="TypedFeatureSection"/> over the final-merged
/// <c>[Oreo.Extensions.LoopHud.StatusHud]</c> section), generated primary
/// handle reads, generated FullSurface reads, and the existing VUI1
/// <see cref="ExtensionUi.Pump"/> panel/text calls. It has no SaveFields, no
/// persistence, no operations/writes and no reload/epoch claims.
///
/// Config is read once on the first TechnoUpdate hook (rules are available
/// there). An invalid or explicitly empty key disables the whole HUD with a
/// single logged rejection; missing keys use the declared typed defaults.
/// OnFrame reads the observed MTNK once per tick (not per UI node), updates
/// the row text and pumps the same Panel/Text tree. Every output line carries
/// the stable <c>[LOOP0]</c> marker.
/// </summary>
[OreoExtension(Id = "demo.loop.hud", Version = "1.0.0", Schema = 1)]
[OreoHookBinding(OreoAbi.HookTechnoUpdate, OreoAbi.HookFrameEnd)]
[OreoGlobal(OreoAbi.HookTechnoUpdate, OreoAbi.HookFrameEnd)]
public partial class LoopHudComponent : OreoExtensionBase
{
    public const string Section = "Oreo.Extensions.LoopHud.StatusHud";

    public const string PanelName = "loophud.panel";
    public const string TitleName = "loophud.title";

    public const string DefaultTitle = "LoopHud Status";
    public const int DefaultX = 24;
    public const int DefaultY = 72;
    public const int DefaultWidth = 460;
    public const int DefaultHeight = 150;

    public const int MinX = 0;
    public const int MaxX = 4096;
    public const int MinY = 0;
    public const int MaxY = 4096;
    public const int MinWidth = 160;
    public const int MaxWidth = 2048;
    public const int MinHeight = 132;
    public const int MaxHeight = 2048;

    public const int RowCount = 5;
    public const int LogIntervalFrames = 30;

    private static readonly ulong MtnkHash = HashTypeName("MTNK");
    private const ulong UnknownTypeHash = 0xDEADBEEFDEADBEEFUL;

    private static readonly FeatureIniSchema Schema = new(Section);
    private static readonly FeatureKey<bool> EnabledKey = Schema.Bool("Enabled", defaultValue: true);
    private static readonly FeatureKey<string> TitleKey = Schema.String("Title", defaultValue: DefaultTitle);
    private static readonly FeatureKey<int> XKey = Schema.Int("X", defaultValue: DefaultX, min: MinX, max: MaxX);
    private static readonly FeatureKey<int> YKey = Schema.Int("Y", defaultValue: DefaultY, min: MinY, max: MaxY);
    private static readonly FeatureKey<int> WidthKey = Schema.Int("Width", defaultValue: DefaultWidth, min: MinWidth, max: MaxWidth);
    private static readonly FeatureKey<int> HeightKey = Schema.Int("Height", defaultValue: DefaultHeight, min: MinHeight, max: MaxHeight);

    private sealed class HudConfig
    {
        public string Title = DefaultTitle;
        public int X = DefaultX;
        public int Y = DefaultY;
        public int Width = DefaultWidth;
        public int Height = DefaultHeight;
    }

    private ExtensionContext? _context;
    private bool _configResolved;
    private bool _active;
    private HudConfig? _config;
    private bool _haveTarget;
    private ulong _targetSubject;

    private UiNode? _root;
    private UiNode? _titleNode;
    private readonly UiNode?[] _rowNodes = new UiNode?[RowCount];
    private readonly string[] _lines = new string[RowCount];

    private long _frame;
    private long _lastLoggedFrame = -1;
    private string _lastLoggedDigest = "";
    private bool _lastReady;
    private OreoStatus _lastStatus;
    private uint _lastGeneration;
    private int _pumpCount;

    private static string F(long value) => value.ToString(CultureInfo.InvariantCulture);

    private static string Hex(ulong value) => "0x" + value.ToString("x16", CultureInfo.InvariantCulture);

    private static string Clean(string? text) =>
        (text ?? string.Empty).Replace('\r', ' ').Replace('\n', ' ').Replace('"', '\'');

    private static string FormatValue<T>(T value)
    {
        switch (value)
        {
            case null:
                return "null";
            case bool b:
                return b ? "true" : "false";
            case string s:
                return "\"" + Clean(s) + "\"";
            case IFormattable f:
                return f.ToString(null, CultureInfo.InvariantCulture);
            default:
                return value.ToString() ?? "null";
        }
    }

    private static void Emit(ExtensionContext context, string text)
    {
        try { context.Log("[LOOP0] " + text); } catch { }
    }

    private static ulong HashTypeName(string name)
    {
        ulong hash = 0xCBF29CE484222325UL;
        foreach (byte b in System.Text.Encoding.ASCII.GetBytes(name))
        {
            hash ^= b;
            hash = unchecked(hash * 0x00000100000001B3UL);
        }
        return hash;
    }

    private readonly struct ReadOutcome<T>
    {
        public ReadOutcome(bool ok, T value, string display, string errorType)
        {
            Ok = ok;
            Value = value;
            Display = display;
            ErrorType = errorType;
        }

        public bool Ok { get; }
        public T Value { get; }
        public string Display { get; }
        public string ErrorType { get; }
    }

    /// <summary>Reads one live value, records its typed outcome in the pending log list (never throws to the hook).</summary>
    private static ReadOutcome<T> Read<T>(List<string> logs, string label, Func<T> read)
    {
        try
        {
            T value = read();
            string display = FormatValue(value);
            logs.Add("read label=" + label + " status=Value value=" + display);
            return new ReadOutcome<T>(true, value, display, "");
        }
        catch (Exception ex)
        {
            logs.Add("read label=" + label + " status=EXCEPTION type=" + ex.GetType().Name
                + " message=\"" + Clean(ex.Message) + "\"");
            return new ReadOutcome<T>(false, default!, "EXCEPTION:" + ex.GetType().Name, ex.GetType().Name);
        }
    }

    public override void OnRegister(ExtensionContext context)
    {
        _context = context;
    }

    private static void LogKey<T>(ExtensionContext context, string key, OreoFeatureValue<T> result)
    {
        string raw = result.RawValue.Length == 0 ? "''" : "'" + Clean(result.RawValue) + "'";
        string error = result.Error == null ? "<none>" : "\"" + Clean(result.Error) + "\"";
        Emit(context,
            "config key=" + key
            + " section=" + Section
            + " status=" + result.Status
            + " hasValue=" + (result.HasValue ? "1" : "0")
            + " usedDefault=" + (result.UsedDefault ? "1" : "0")
            + " value=" + (result.HasValue ? FormatValue(result.Value!) : "<none>")
            + " raw=" + raw
            + " error=" + error);
    }

    /// <summary>
    /// Reads the typed C1 section once at the first TechnoUpdate hook. All
    /// six keys participate in an all-or-nothing accept: any Invalid or
    /// unresolved explicit Empty rejects the whole HUD (fail-closed, no
    /// partial panel). Missing keys resolve to the declared typed defaults.
    /// </summary>
    private void ResolveConfig(ExtensionContext context)
    {
        if (_configResolved) return;
        _configResolved = true;

        TypedFeatureSection section = Schema.Bind(context);
        OreoFeatureValue<bool> enabledResult = section.Read(EnabledKey);
        OreoFeatureValue<string> titleResult = section.Read(TitleKey);
        OreoFeatureValue<int> xResult = section.Read(XKey);
        OreoFeatureValue<int> yResult = section.Read(YKey);
        OreoFeatureValue<int> widthResult = section.Read(WidthKey);
        OreoFeatureValue<int> heightResult = section.Read(HeightKey);

        LogKey(context, "Enabled", enabledResult);
        LogKey(context, "Title", titleResult);
        LogKey(context, "X", xResult);
        LogKey(context, "Y", yResult);
        LogKey(context, "Width", widthResult);
        LogKey(context, "Height", heightResult);

        List<string> unresolved = new();
        if (!enabledResult.HasValue) unresolved.Add("Enabled:" + enabledResult.Status);
        if (!titleResult.HasValue) unresolved.Add("Title:" + titleResult.Status);
        if (!xResult.HasValue) unresolved.Add("X:" + xResult.Status);
        if (!yResult.HasValue) unresolved.Add("Y:" + yResult.Status);
        if (!widthResult.HasValue) unresolved.Add("Width:" + widthResult.Status);
        if (!heightResult.HasValue) unresolved.Add("Height:" + heightResult.Status);

        if (unresolved.Count != 0)
        {
            _active = false;
            Emit(context,
                "config-rejected section=" + Section
                + " active=0"
                + " reason=required-key-invalid-or-empty"
                + " unresolved=" + string.Join(",", unresolved));
            return;
        }

        var config = new HudConfig
        {
            Title = titleResult.Value ?? "",
            X = xResult.Value,
            Y = yResult.Value,
            Width = widthResult.Value,
            Height = heightResult.Value,
        };
        _config = config;

        if (!enabledResult.Value)
        {
            _active = false;
            Emit(context, "config-disabled section=" + Section + " active=0 enabled=0 title=\"" + Clean(config.Title) + "\"");
            return;
        }

        _active = true;
        Emit(context,
            "config-accepted section=" + Section
            + " active=1 enabled=1 title=\"" + Clean(config.Title) + "\""
            + " x=" + F(config.X)
            + " y=" + F(config.Y)
            + " width=" + F(config.Width)
            + " height=" + F(config.Height));
    }

    public override void OnTechnoUpdate(ref TechnoUpdateCall call)
    {
        var context = _context;
        if (context == null) return;

        // Rules are available in the first simulation hook; resolve lazily once.
        ResolveConfig(context);
        if (!_active || _haveTarget) return;

        try
        {
            Techno tank = context.Techno(call.Subject);
            ulong typeHash = tank.TypeNameHash;
            int ownerIndex = tank.Owner.Index;
            if (typeHash != MtnkHash || ownerIndex != 0) return;

            _haveTarget = true;
            _targetSubject = call.Subject;
            Emit(context,
                "target subject=" + Hex(call.Subject)
                + " type=" + Hex(typeHash)
                + " expectedType=" + Hex(MtnkHash)
                + " ownerIndex=" + F(ownerIndex)
                + " house=" + (tank.Owner == context.Houses[0] ? "Houses[0]" : "other"));
        }
        catch (Exception ex)
        {
            Emit(context, "target-probe status=EXCEPTION type=" + ex.GetType().Name + " message=\"" + Clean(ex.Message) + "\"");
        }
    }

    public override void OnFrame(long frame)
    {
        var context = _context;
        if (context == null) return;
        _frame = frame;

        // Until the first TechnoUpdate resolved config there is nothing to pump.
        if (!_configResolved) return;
        var config = _config;
        if (!_active || config == null) return;

        List<string>? pendingReads = null;
        if (_haveTarget)
        {
            pendingReads = new List<string>(16);
            RefreshLive(context, pendingReads);
        }
        else
        {
            for (int i = 0; i < RowCount; i++) _lines[i] = i == 0 ? "WAITING for MTNK owner0" : "-";
        }

        ApplyLines();
        bool ready = context.Ui.Pump(BuildRoot);
        _pumpCount++;
        OreoStatus status = context.Ui.LastStatus;
        uint generation = context.Ui.Generation;

        string digest = string.Join("|", _lines);
        bool stateChanged = ready != _lastReady || status != _lastStatus || generation != _lastGeneration;
        bool periodic = _lastLoggedFrame < 0 || frame - _lastLoggedFrame >= LogIntervalFrames;
        bool changed = !string.Equals(digest, _lastLoggedDigest, StringComparison.Ordinal);
        bool first = _lastLoggedFrame < 0;

        if (periodic || stateChanged || (changed && frame - _lastLoggedFrame >= 5))
        {
            _lastLoggedFrame = frame;
            _lastLoggedDigest = digest;
            _lastReady = ready;
            _lastStatus = status;
            _lastGeneration = generation;

            Emit(context,
                "hud-pump frame=" + F(frame)
                + " pump=" + (ready ? "ready" : "idle")
                + " status=" + F((long)(int)status)
                + " generation=" + F(generation)
                + " nodes=6"
                + " title=\"" + Clean(config.Title) + "\""
                + " panel=(" + F(config.X) + "," + F(config.Y) + "," + F(config.Width) + "," + F(config.Height) + ")"
                + " target=" + (_haveTarget ? "1" : "0")
                + " pumps=" + F(_pumpCount));
            Emit(context,
                "hud-text frame=" + F(frame)
                + " title=\"" + Clean(config.Title) + "\""
                + " row0=\"" + Clean(_lines[0]) + "\""
                + " row1=\"" + Clean(_lines[1]) + "\""
                + " row2=\"" + Clean(_lines[2]) + "\""
                + " row3=\"" + Clean(_lines[3]) + "\""
                + " row4=\"" + Clean(_lines[4]) + "\"");
            if (pendingReads != null)
            {
                string frameText = F(frame);
                foreach (string line in pendingReads)
                    Emit(context, "live frame=" + frameText + " " + line);
            }
            if (first)
            {
                Emit(context,
                    "hud-tree nodes=6"
                    + " panel=" + PanelName + ":(" + F(config.X) + "," + F(config.Y) + "," + F(config.Width) + "," + F(config.Height) + ")"
                    + " title=" + TitleName + ":(" + F(config.X + 12) + "," + F(config.Y + 8) + "," + F(config.Width - 24) + ",16)"
                    + " rows=" + F(RowCount) + " interactive=0");
            }
        }
    }

    private void RefreshLive(ExtensionContext context, List<string> logs)
    {
        Techno tank = default;
        bool tankOk = false;
        ReadOutcome<Techno> tankOutcome = Read(logs, "Techno.Handle", () => context.Techno(_targetSubject));
        if (tankOutcome.Ok)
        {
            tank = tankOutcome.Value;
            tankOk = true;
        }

        string health = "ERR", alive = "ERR", healthFs = "ERR", ammoCurrent = "ERR", ammoMax = "ERR";
        string typeCost = "ERR", absorbs = "ERR", worldEntities = "ERR", worldHash = "ERR";
        ulong typeHash = 0;
        bool haveTypeHash = false;

        if (tankOk)
        {
            health = Read(logs, "Techno.Health", () => tank.Health).Display;
            healthFs = Read(logs, "Techno.HealthCurrent", () => tank.HealthCurrent).Display;
            alive = Read(logs, "Techno.IsAlive", () => tank.IsAlive).Display;
            ReadOutcome<int?> ammoCurResult = Read(logs, "Techno.TechnoAmmoCurrent", () => tank.TechnoAmmoCurrent);
            ammoCurrent = ammoCurResult.Ok ? (ammoCurResult.Value.HasValue ? ammoCurResult.Display : "none") : "ERR";
            ReadOutcome<int?> ammoMaxResult = Read(logs, "Techno.TechnoAmmoMax", () => tank.TechnoAmmoMax);
            ammoMax = ammoMaxResult.Ok ? (ammoMaxResult.Value.HasValue ? ammoMaxResult.Display : "none") : "ERR";
            ReadOutcome<ulong> hashOutcome = Read(logs, "Techno.TypeNameHash", () => tank.TypeNameHash);
            if (hashOutcome.Ok)
            {
                typeHash = hashOutcome.Value;
                haveTypeHash = true;
            }
        }

        if (haveTypeHash)
        {
            ReadOutcome<ObjectType> objectTypeOutcome = Read(logs, "ObjectType.Handle", () => ObjectType.FromTypeNameHash(typeHash));
            if (objectTypeOutcome.Ok)
            {
                ObjectType objectType = objectTypeOutcome.Value;
                typeCost = Read(logs, "ObjectType.Cost", () => objectType.Cost).Display;
                absorbs = Read(logs, "ObjectType.AbsorbsPassengers", () => objectType.AbsorbsPassengers).Display;
            }
        }

        ReadOutcome<World> worldOutcome = Read(logs, "World.Handle", () => World.Global());
        if (worldOutcome.Ok)
        {
            World world = worldOutcome.Value;
            // Struct view over the live simulation parity digest (new FullSurface reads).
            ReadOutcome<uint> countOutcome = Read(logs, "World.ParityDigest.EntityCount", () => world.ParityDigest.EntityCount);
            worldEntities = countOutcome.Display;
            ReadOutcome<ulong> hashOutcome = Read(logs, "World.ParityDigest.EntityStateHash", () => world.ParityDigest.EntityStateHash);
            if (hashOutcome.Ok)
                worldHash = "0x" + hashOutcome.Value.ToString("x16", CultureInfo.InvariantCulture);
            else
                worldHash = "ERR";
        }

        // Deliberate negative read: an absent type must fail closed (no fake zero row).
        ReadOutcome<int> negative = Read(logs, "Negative.ObjectType.UnknownHash.Cost",
            () => ObjectType.FromTypeNameHash(UnknownTypeHash).Cost);
        string negativeText = negative.Ok ? "unexpected-value:" + negative.Display : negative.Display;

        _lines[0] = "HP " + health + " alive=" + alive + " fsHP=" + healthFs;
        _lines[1] = "AMMO " + ammoCurrent + "/" + ammoMax;
        _lines[2] = "TYPE " + (haveTypeHash ? Hex(typeHash) : "ERR") + " cost=" + typeCost + " absorbs=" + absorbs;
        _lines[3] = "WORLD entities=" + worldEntities + " hash=" + worldHash;
        _lines[4] = "NEG " + negativeText;
    }

    private void ApplyLines()
    {
        for (int i = 0; i < RowCount; i++)
        {
            UiNode? node = _rowNodes[i];
            if (node != null) node.Text = _lines[i];
        }
    }

    private static string RowName(int index) => "loophud.row" + index.ToString(CultureInfo.InvariantCulture);

    /// <summary>Builds the single Panel + title Text + five row Text nodes. Called by Pump on a new host generation.</summary>
    private UiNode BuildRoot()
    {
        var context = _context;
        var config = _config!;
        float x = config.X;
        float y = config.Y;
        float width = config.Width;
        float height = config.Height;

        var root = new UiNode(PanelName, new UiRect(x, y, width, height));
        _titleNode = new UiNode(TitleName, new UiRect(x + 12, y + 8, width - 24, 16), config.Title);
        root.Add(_titleNode);
        for (int i = 0; i < RowCount; i++)
        {
            var row = new UiNode(RowName(i), new UiRect(x + 12, y + 28 + i * 18, width - 24, 14), _lines[i]);
            _rowNodes[i] = row;
            root.Add(row);
        }
        _root = root;

        if (context != null)
        {
            Emit(context,
                "hud-build panel=" + PanelName
                + " rect=(" + F(config.X) + "," + F(config.Y) + "," + F(config.Width) + "," + F(config.Height) + ")"
                + " title=" + TitleName
                + " titleRect=(" + F(config.X + 12) + "," + F(config.Y + 8) + "," + F(config.Width - 24) + ",16)"
                + " titleText=\"" + Clean(config.Title) + "\""
                + " rows=" + F(RowCount));
        }
        return root;
    }
}

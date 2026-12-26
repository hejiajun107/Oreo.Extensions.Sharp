// Round 86 C1 (epoch slice) managed self-check. Drives the REAL generated
// CoreCLR pack runtime (extensions/samples/Pack.CoreClr.FeatureEpochProbe,
// built by OreoExtensionGenerator/OreoFeatureConfigGenerator from
// FeatureEpochDemo) through its generated managed entry points against a fake
// OreoHostApi. The fake host serves final-merged category-4 feature values from
// a mutable dictionary, counts every IniValue callback and records context.Log
// markers emitted by the real component. This proves component-visible
// revalidation end to end without an engine rebuild or a feature-specific adapter:
// initialize, same-generation cache reuse, fresh scenario/map rules, restore,
// duplicate-epoch idempotence, invalid values, explicit invalidation,
// reinitialization, shutdown and re-initialize, Missing/Empty/Valid semantics,
// and the generic OreoFeatureConfigCache<T> contract.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Oreo.Extensions;
using Oreo.Extensions.Generated;

namespace FeatureConfigEpochTests;

internal static unsafe class Program
{
    private const string Section = "Oreo.Extensions.Example.FeatureEpoch";
    private const uint FeatureCategory = 4;
    private const ulong RestoreFlag = 0x8000000000000000UL;
    private static readonly ulong SectionHash = ExtensionContext.FeatureSectionHash(Section);
    private static readonly IntPtr FakeCtx = (IntPtr)0x5EED;

    private static readonly Dictionary<(uint Category, ulong Hash, string Key), string> Stored = new();
    private static readonly List<string> Logs = new();
    private static readonly List<(uint Category, ulong Hash, string Key)> IniCalls = new();
    private static OreoHostApi* _host;
    private static long _frame;
    private static int _passed;
    private static int _failed;

    private static readonly Regex MarkerPattern = new(
        "^\\[FEATURE-EPOCH\\] frame=(?<frame>\\d+) gen=(?<gen>\\d+) kind=(?<kind>[A-Za-z]+) scenario=(?<scenario>\\d+) restore=(?<restore>true|false) genAfter=(?<genAfter>\\d+) cachedGen=(?<cachedGen>-?\\d+) current=(?<current>true|false) reloads=(?<reloads>\\d+) frames=(?<frames>\\d+) enabled=(?<enabled>.*?) count=(?<count>.*?) title=(?<title>.*?) optional=(?<optional>.*?) emptyText=(?<emptyText>.*?) tags=(?<tags>.*?) mode=(?<mode>.*)$",
        RegexOptions.CultureInvariant);

    private sealed class Marker
    {
        public long Frame;
        public long Generation;
        public string Kind = "";
        public ulong Scenario;
        public bool Restore;
        public long GenerationAfter;
        public long CachedGeneration;
        public bool CacheCurrent;
        public long Reloads;
        public long Frames;
        public string Enabled = "";
        public string Count = "";
        public string Title = "";
        public string Optional = "";
        public string EmptyText = "";
        public string Tags = "";
        public string Mode = "";
    }

    private static char AsciiLower(char value) =>
        value is >= 'A' and <= 'Z' ? (char)(value + ('a' - 'A')) : value;

    private static string AsciiLower(string text)
    {
        char[] chars = text.ToCharArray();
        for (int i = 0; i < chars.Length; i++) chars[i] = AsciiLower(chars[i]);
        return new string(chars);
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static int FrameCallback(IntPtr ctx) => ctx == FakeCtx ? unchecked((int)_frame) : -1;

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static void LogCallback(IntPtr ctx, int level, byte* text, uint len)
    {
        if (ctx != FakeCtx) return;
        Logs.Add(len == 0 ? "" : Encoding.UTF8.GetString(new ReadOnlySpan<byte>(text, (int)len)));
    }

    // Models the engine's category-4 final-merged store: Missing -> 0,
    // explicit Empty -> the one-byte NUL wire marker, authored value -> raw
    // UTF-8 bytes. Length probe (outBuf null/short) returns the required size.
    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static int IniValueCallback(
        IntPtr ctx,
        uint category,
        ulong nameHash,
        byte* key,
        uint keyLen,
        byte* outBuf,
        uint outCap)
    {
        if (ctx != FakeCtx) return -99;
        string keyText = keyLen == 0 ? "" : Encoding.UTF8.GetString(new ReadOnlySpan<byte>(key, (int)keyLen));
        IniCalls.Add((category, nameHash, keyText));
        if (!Stored.TryGetValue((category, nameHash, AsciiLower(keyText)), out string? value)) return 0;
        byte[] bytes = value.Length == 0 ? new byte[] { 0 } : Encoding.UTF8.GetBytes(value);
        if (outBuf != null && outCap >= (uint)bytes.Length)
            bytes.AsSpan().CopyTo(new Span<byte>(outBuf, bytes.Length));
        return bytes.Length;
    }

    private static void StartHost()
    {
        _host = (OreoHostApi*)NativeMemory.AllocZeroed((nuint)sizeof(OreoHostApi));
        *_host = new OreoHostApi
        {
            AbiVersion = (OreoAbi.AbiMajor << 16) | OreoAbi.AbiMinor,
            StructSize = (uint)sizeof(OreoHostApi),
            Ctx = FakeCtx,
            Frame = &FrameCallback,
            Log = &LogCallback,
            IniValue = &IniValueCallback,
        };
    }

    private static void FreeHost()
    {
        if (_host != null)
        {
            NativeMemory.Free(_host);
            _host = null;
        }
    }

    private static void Check(bool condition, string what)
    {
        if (condition)
        {
            _passed++;
            Console.WriteLine("  ok   " + what);
        }
        else
        {
            _failed++;
            Console.WriteLine("  FAIL " + what);
        }
    }

    private static void Require(int rc, string what)
    {
        if (rc != 0) throw new InvalidOperationException(what + " failed: rc=" + rc);
    }

    private static void Equal<T>(T expected, T actual, string what)
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
            throw new Exception($"{what}: expected '{expected}', got '{actual}'");
    }

    private static void Set(string key, string value) => Stored[(FeatureCategory, SectionHash, AsciiLower(key))] = value;

    private static void ClearStore() => Stored.Clear();

    private static void UseStoreA()
    {
        ClearStore();
        Set("Enabled", "yes");
        Set("Count", "7");
        Set("Title", "Rules A Title");
        // Optional is absent -> Missing.
        Set("EmptyText", ""); // explicit Key= -> Empty, AcceptEmpty resolves to "".
        // Tags is absent -> Missing -> declared default ["alpha","beta"].
        Set("Mode", "slow"); // canonical declared spelling is "Slow".
    }

    private static void UseStoreB()
    {
        ClearStore();
        Set("Enabled", "no");
        Set("Count", "42");
        Set("Title", ""); // explicit Key= -> Empty; Reject policy -> no value.
        Set("Optional", "present");
        Set("EmptyText", "custom");
        Set("Tags", "red, blue");
        Set("Mode", "fast");
    }

    private static void UseStoreC()
    {
        ClearStore();
        Set("Enabled", "on");
        Set("Count", "5");
        Set("Title", "Restored Title");
        Set("Optional", "");
        Set("EmptyText", "");
        Set("Tags", "one, two");
        Set("Mode", "Slow");
    }

    private static void UseStoreD()
    {
        ClearStore();
        Set("Enabled", "maybe"); // Invalid bool.
        Set("Count", "999"); // Invalid: outside 0..100.
        Set("Title", "Rules D");
        // Optional absent -> Missing.
        Set("EmptyText", "");
        Set("Tags", ""); // Empty with Reject policy -> Empty, no value.
        // Mode absent -> Missing -> default "Fast".
    }

    private static void UseStoreE()
    {
        ClearStore();
        Set("Enabled", "maybe");
        Set("Count", "8"); // fixed after explicit invalidation.
        Set("Title", "Rules D");
        Set("EmptyText", "");
        Set("Tags", "");
    }

    private static OreoFeatureConfigSnapshot Current() => OreoFeatureConfigEpoch.Current;

    private static void ExpectEpoch(long generation, OreoFeatureConfigChangeKind kind, ulong scenario, bool restore, string what)
    {
        OreoFeatureConfigSnapshot snapshot = Current();
        Equal(generation, snapshot.Generation, what + " generation");
        Equal(kind, snapshot.ChangeKind, what + " change kind");
        Equal(scenario, snapshot.ScenarioEpoch, what + " scenario epoch");
        Equal(restore, snapshot.IsRestore, what + " restore flag");
        Check(snapshot.IsCurrent, what + " snapshot current");
    }

    private static Marker DispatchMarker(long frame)
    {
        int beforeLogs = Logs.Count;
        _frame = frame;
        OreoHookCall call = default;
        call.HookId = OreoAbi.HookFrameEnd;
        int rc = OreoManagedEntry.Dispatch((long)&call);
        Require(rc, "generated dispatch FrameEnd");
        if (Logs.Count != beforeLogs + 1)
            throw new InvalidOperationException($"expected exactly one [FEATURE-EPOCH] marker for frame {frame}, got {Logs.Count - beforeLogs}");
        string line = Logs[^1];
        Match match = MarkerPattern.Match(line);
        if (!match.Success) throw new InvalidOperationException("unparsable marker: " + line);
        long Parse(string name) => long.Parse(match.Groups[name].Value, NumberStyles.Integer, CultureInfo.InvariantCulture);
        return new Marker
        {
            Frame = Parse("frame"),
            Generation = Parse("gen"),
            Kind = match.Groups["kind"].Value,
            Scenario = ulong.Parse(match.Groups["scenario"].Value, NumberStyles.Integer, CultureInfo.InvariantCulture),
            Restore = match.Groups["restore"].Value == "true",
            GenerationAfter = Parse("genAfter"),
            CachedGeneration = Parse("cachedGen"),
            CacheCurrent = match.Groups["current"].Value == "true",
            Reloads = Parse("reloads"),
            Frames = Parse("frames"),
            Enabled = match.Groups["enabled"].Value,
            Count = match.Groups["count"].Value,
            Title = match.Groups["title"].Value,
            Optional = match.Groups["optional"].Value,
            EmptyText = match.Groups["emptyText"].Value,
            Tags = match.Groups["tags"].Value,
            Mode = match.Groups["mode"].Value,
        };
    }

    private static void ExpectConfig(Marker m, string enabled, string count, string title, string optional, string emptyText, string tags, string mode, string what)
    {
        Equal(enabled, m.Enabled, what + " Enabled");
        Equal(count, m.Count, what + " Count");
        Equal(title, m.Title, what + " Title");
        Equal(optional, m.Optional, what + " Optional");
        Equal(emptyText, m.EmptyText, what + " EmptyText");
        Equal(tags, m.Tags, what + " Tags");
        Equal(mode, m.Mode, what + " Mode");
    }

    // Exact Describe() renderings: Status/HasValue/UsedDefault/Value/RawValue.
    private static readonly string[] ConfigA =
    {
        "Valid/True/False/True/yes",             // Enabled
        "Valid/True/False/7/7",                  // Count
        "Valid/True/False/Rules A Title/Rules A Title", // Title
        "Missing/False/False/null/",             // Optional (required, absent)
        "Empty/True/False//",                    // EmptyText (explicit empty, AcceptEmpty)
        "Missing/True/True/[alpha,beta]/",       // Tags (absent -> default)
        "Valid/True/False/Slow/slow",            // Mode (canonical spelling)
    };

    private static readonly string[] ConfigB =
    {
        "Valid/True/False/False/no",
        "Valid/True/False/42/42",
        "Empty/False/False/null/",
        "Valid/True/False/present/present",
        "Valid/True/False/custom/custom",
        "Valid/True/False/[red,blue]/red, blue",
        "Valid/True/False/Fast/fast",
    };

    private static readonly string[] ConfigC =
    {
        "Valid/True/False/True/on",
        "Valid/True/False/5/5",
        "Valid/True/False/Restored Title/Restored Title",
        "Empty/False/False/null/",
        "Empty/True/False//",
        "Valid/True/False/[one,two]/one, two",
        "Valid/True/False/Slow/Slow",
    };

    private static readonly string[] ConfigD =
    {
        // For a failed value-typed key Value is default(T) (false / 0) while
        // HasValue is false; Value is null only for reference-typed keys.
        "Invalid/False/False/False/maybe",
        "Invalid/False/False/0/999",
        "Valid/True/False/Rules D/Rules D",
        "Missing/False/False/null/",
        "Empty/True/False//",
        "Empty/False/False/null/",
        "Missing/True/True/Fast/",
    };

    private static readonly string[] ConfigE =
    {
        "Invalid/False/False/False/maybe",
        "Valid/True/False/8/8",
        "Valid/True/False/Rules D/Rules D",
        "Missing/False/False/null/",
        "Empty/True/False//",
        "Empty/False/False/null/",
        "Missing/True/True/Fast/",
    };

    private static void ExpectConfig(Marker m, string[] values, string what) =>
        ExpectConfig(m, values[0], values[1], values[2], values[3], values[4], values[5], values[6], what);

    private static void RunLifecycleSuite()
    {
        Console.WriteLine("=== generated runtime: feature-config epoch / revalidation ===");
        UseStoreA();

        OreoFeatureConfigSnapshot initial = Current();
        Check(initial.Generation == 0 && initial.ChangeKind == OreoFeatureConfigChangeKind.None && initial.ScenarioEpoch == 0 && !initial.IsRestore,
            "before any runtime lifecycle event: generation 0, None, scenario 0");
        Check(initial == default(OreoFeatureConfigSnapshot), "initial snapshot equals default snapshot");
        Check(initial.IsCurrent && OreoFeatureConfigEpoch.Generation == 0, "initial default snapshot is current");

        StartHost();

        // --- first initialize -------------------------------------------------
        Require(OreoManagedEntry.Initialize((long)_host, 0, 0), "generated OreoExtInitialize #1");
        ExpectEpoch(1, OreoFeatureConfigChangeKind.Initialized, 0, false, "after first initialize");
        Check(IniCalls.Count == 0 && Logs.Count == 0, "initialize performs no feature read and logs nothing by itself");

        // --- frame on generation 1: cache miss loads once ---------------------
        Marker m = DispatchMarker(0);
        Check(m.Frame == 0 && m.Generation == 1 && m.Kind == "Initialized" && m.Scenario == 0 && !m.Restore,
            "frame 0 marker: gen 1 Initialized scenario 0, not restore");
        Check(m.GenerationAfter == 1 && m.CachedGeneration == 1 && m.CacheCurrent && m.Reloads == 1 && m.Frames == 1,
            "frame 0 first observation reloads the cache once for generation 1");
        ExpectConfig(m, ConfigA, "rules A initial");
        int readsAfterFirstLoad = IniCalls.Count;
        Check(readsAfterFirstLoad > 0, "first observation reads the typed keys through the host (" + readsAfterFirstLoad + " IniValue callbacks)");
        Check(IniCalls.TrueForAll(c => c.Category == FeatureCategory && c.Hash == SectionHash),
            "every feature read uses category 4 and the feature section hash");

        m = DispatchMarker(1);
        Check(m.Generation == 1 && m.CachedGeneration == 1 && m.Reloads == 1 && m.Frames == 2,
            "frame 1 same generation reuses the cached config (reloads=1)");
        Check(IniCalls.Count == readsAfterFirstLoad, "frame 1 unchanged generation performs zero IniValue callbacks");
        ExpectConfig(m, ConfigA, "rules A cached");

        // --- fresh scenario/map epoch: generation 2, rules B ------------------
        UseStoreB();
        Require(OreoManagedEntry.OnScenarioEpoch(1UL), "generated OreoExtOnScenarioEpoch fresh #1");
        ExpectEpoch(2, OreoFeatureConfigChangeKind.ScenarioChanged, 1, false, "after fresh scenario epoch 1");
        Check(IniCalls.Count == readsAfterFirstLoad, "epoch notification itself performs no feature read (loading-boundary semantics)");

        m = DispatchMarker(2);
        Check(m.Generation == 2 && m.Kind == "ScenarioChanged" && m.Scenario == 1 && !m.Restore && m.GenerationAfter == 2,
            "frame 2 marker: gen 2 ScenarioChanged scenario 1");
        Check(m.CachedGeneration == 2 && m.CacheCurrent && m.Reloads == 2 && m.Frames == 3,
            "frame 2 revalidates the cache for generation 2 (reloads=2)");
        ExpectConfig(m, ConfigB, "rules B after fresh epoch");
        int readsAfterB = IniCalls.Count;
        Check(readsAfterB > readsAfterFirstLoad, "revalidation re-reads the typed keys (" + (readsAfterB - readsAfterFirstLoad) + " IniValue callbacks)");

        m = DispatchMarker(3);
        Check(m.Generation == 2 && m.CachedGeneration == 2 && m.Reloads == 2 && IniCalls.Count == readsAfterB,
            "frame 3 same generation reuses rules B cache with zero host reads");

        // --- restored epoch: generation 3, rules C ----------------------------
        UseStoreC();
        Require(OreoManagedEntry.OnScenarioEpoch(2UL | RestoreFlag), "generated OreoExtOnScenarioEpoch restore");
        ExpectEpoch(3, OreoFeatureConfigChangeKind.ScenarioRestored, 2, true, "after restore epoch 2");

        m = DispatchMarker(4);
        Check(m.Generation == 3 && m.Kind == "ScenarioRestored" && m.Scenario == 2 && m.Restore && m.CachedGeneration == 3 && m.Reloads == 3,
            "frame 4 revalidates on restore (gen 3 ScenarioRestored scenario 2, reloads=3)");
        ExpectConfig(m, ConfigC, "rules C after restore epoch");
        int readsAfterC = IniCalls.Count;
        Check(readsAfterC > readsAfterB, "restore revalidation re-reads the typed keys (" + (readsAfterC - readsAfterB) + " IniValue callbacks)");

        // --- duplicate raw epoch is a no-op in the generated export ------------
        Require(OreoManagedEntry.OnScenarioEpoch(2UL | RestoreFlag), "repeat restore epoch notification");
        ExpectEpoch(3, OreoFeatureConfigChangeKind.ScenarioRestored, 2, true, "after repeated identical restore epoch");
        m = DispatchMarker(5);
        Check(m.Generation == 3 && m.CachedGeneration == 3 && m.Reloads == 3 && IniCalls.Count == readsAfterC,
            "repeated identical raw epoch does not advance generation or re-read (frame 5 reloads=3)");
        ExpectConfig(m, ConfigC, "rules C after duplicate epoch");

        // --- next fresh epoch: generation 4, rules D with invalid/empty/missing
        UseStoreD();
        Require(OreoManagedEntry.OnScenarioEpoch(3UL), "generated OreoExtOnScenarioEpoch fresh #2");
        ExpectEpoch(4, OreoFeatureConfigChangeKind.ScenarioChanged, 3, false, "after fresh scenario epoch 3");

        m = DispatchMarker(6);
        Check(m.Generation == 4 && m.Kind == "ScenarioChanged" && m.Scenario == 3 && !m.Restore && m.CachedGeneration == 4 && m.Reloads == 4,
            "frame 6 revalidates for generation 4 (reloads=4)");
        ExpectConfig(m, ConfigD, "rules D invalid/empty/missing after fresh epoch");
        int readsAfterD = IniCalls.Count;
        Check(readsAfterD > readsAfterC, "rules D revalidation re-reads the typed keys");

        // --- explicit pack-side invalidation: generation 5, fixed rules E ------
        long invalidatedTo = OreoFeatureConfigEpoch.Invalidate();
        Equal(5L, invalidatedTo, "Invalidate return generation");
        ExpectEpoch(5, OreoFeatureConfigChangeKind.Invalidated, 3, false, "after explicit Invalidate");
        UseStoreE();

        m = DispatchMarker(7);
        Check(m.Generation == 5 && m.Kind == "Invalidated" && m.Scenario == 3 && !m.Restore && m.CachedGeneration == 5 && m.Reloads == 5,
            "frame 7 revalidates after explicit Invalidate (gen 5 Invalidated scenario 3, reloads=5)");
        ExpectConfig(m, ConfigE, "rules E after explicit invalidation");
        int readsAfterE = IniCalls.Count;
        Check(readsAfterE > readsAfterD, "explicit invalidation re-reads the typed keys (" + (readsAfterE - readsAfterD) + " IniValue callbacks)");

        m = DispatchMarker(8);
        Check(m.Generation == 5 && m.CachedGeneration == 5 && m.Reloads == 5 && IniCalls.Count == readsAfterE,
            "frame 8 same generation reuses rules E cache with zero host reads");

        // --- repeated initialize without shutdown: generation 6 ----------------
        Require(OreoManagedEntry.Initialize((long)_host, 0, 0), "generated OreoExtInitialize #2 (without shutdown)");
        ExpectEpoch(6, OreoFeatureConfigChangeKind.Reinitialized, 3, false, "after repeated initialize without shutdown");
        m = DispatchMarker(9);
        Check(m.Generation == 6 && m.Kind == "Reinitialized" && m.Scenario == 3 && m.CachedGeneration == 6 && m.Reloads == 6 && m.Frames == 10,
            "frame 9 revalidates after reinitialization while component state survives (gen 6, reloads=6, frames=10)");
        ExpectConfig(m, ConfigE, "rules E after reinitialization");
        int readsAfterReinit = IniCalls.Count;
        Check(readsAfterReinit > readsAfterE, "reinitialization re-reads the typed keys (" + (readsAfterReinit - readsAfterE) + " IniValue callbacks)");

        // --- shutdown: generation 7; then a new runtime generation: 8 ----------
        Require(OreoManagedEntry.Shutdown(), "generated OreoExtShutdown #1");
        ExpectEpoch(7, OreoFeatureConfigChangeKind.Shutdown, 0, false, "after shutdown of the last active runtime");
        Check(IniCalls.Count == readsAfterReinit, "shutdown itself performs no feature read");

        Require(OreoManagedEntry.Initialize((long)_host, 0, 0), "generated OreoExtInitialize #3 (after shutdown)");
        ExpectEpoch(8, OreoFeatureConfigChangeKind.Initialized, 0, false, "after initialize following shutdown");
        m = DispatchMarker(10);
        Check(m.Generation == 8 && m.Kind == "Initialized" && m.Scenario == 0 && m.CachedGeneration == 8 && m.Reloads == 1 && m.Frames == 1,
            "frame 10 new runtime generation starts with a fresh component cache (gen 8, reloads=1, frames=1)");
        ExpectConfig(m, ConfigE, "rules E after re-initialize");
        int readsAfterNewRuntime = IniCalls.Count;
        Check(readsAfterNewRuntime > readsAfterReinit, "new runtime generation re-reads the typed keys");

        // --- zero epoch is ignored ---------------------------------------------
        Require(OreoManagedEntry.OnScenarioEpoch(0UL), "generated OreoExtOnScenarioEpoch zero");
        ExpectEpoch(8, OreoFeatureConfigChangeKind.Initialized, 0, false, "after zero epoch notification");
        m = DispatchMarker(11);
        Check(m.Generation == 8 && m.CachedGeneration == 8 && m.Reloads == 1 && IniCalls.Count == readsAfterNewRuntime,
            "zero epoch is ignored: generation stays 8 and frame 11 performs zero host reads");

        Require(OreoManagedEntry.Shutdown(), "generated OreoExtShutdown #2");
        ExpectEpoch(9, OreoFeatureConfigChangeKind.Shutdown, 0, false, "after second shutdown");
    }

    private static void RunCacheSuite()
    {
        Console.WriteLine("=== generic OreoFeatureConfigCache<T> / snapshot contract ===");
        var context = new ExtensionContext(_host);
        var schema = new FeatureIniSchema("Oreo.Extensions.Example.EpochCacheOnly");
        FeatureKey<int> countKey = schema.Int("Count", defaultValue: 1);
        FeatureKey<string> emptyKey = schema.String("Empty", defaultValue: "fallback", emptyPolicy: FeatureEmptyPolicy.AcceptEmpty);
        TypedFeatureSection section = schema.Bind(context);
        ulong cacheHash = ExtensionContext.FeatureSectionHash("Oreo.Extensions.Example.EpochCacheOnly");
        Stored[(FeatureCategory, cacheHash, "count")] = "11";
        Stored[(FeatureCategory, cacheHash, "empty")] = "";

        var cache = new OreoFeatureConfigCache<string>(s =>
        {
            OreoFeatureValue<int> count = s.Read(countKey);
            OreoFeatureValue<string> empty = s.Read(emptyKey);
            return $"{count.Status}/{count.RawValue}/{empty.Status}/{empty.HasValue}/{empty.RawValue}";
        });

        long baselineGeneration = OreoFeatureConfigEpoch.Generation;
        Check(baselineGeneration == 9 && !cache.IsCurrent, "cache starts empty and not current (generation 9 after shutdown)");
        Equal(default(OreoFeatureConfigSnapshot), cache.Snapshot, "empty cache snapshot is default");

        string first = cache.Get(section);
        Equal("Valid/11/Empty/True/", first, "cache loader reads typed keys including explicit Empty");
        Check(cache.IsCurrent && cache.Snapshot.Generation == baselineGeneration && cache.Snapshot.ChangeKind == OreoFeatureConfigChangeKind.Shutdown,
            "first Get caches under the current snapshot (generation 9)");
        Equal(first, cache.Get(section), "same generation returns the cached value");
        Check(cache.IsCurrent, "cache remains current while generation is unchanged");

        OreoFeatureConfigSnapshot beforeInvalidate = OreoFeatureConfigEpoch.Current;
        long afterInvalidate = OreoFeatureConfigEpoch.Invalidate();
        Equal(baselineGeneration + 1, afterInvalidate, "Invalidate advances generation by one");
        OreoFeatureConfigSnapshot invalidated = OreoFeatureConfigEpoch.Current;
        Check(invalidated.ChangeKind == OreoFeatureConfigChangeKind.Invalidated && invalidated.ScenarioEpoch == 0,
            "Invalidate sets ChangeKind Invalidated and keeps ScenarioEpoch (0 after the last runtime shut down)");
        Check(beforeInvalidate != invalidated && !beforeInvalidate.Equals(invalidated) && !beforeInvalidate.IsCurrent && invalidated.IsCurrent,
            "snapshot equality/currentness tracks generations");
        Check(!cache.IsCurrent, "cache becomes stale when generation advances");
        Stored[(FeatureCategory, cacheHash, "count")] = "22";
        Equal("Valid/22/Empty/True/", cache.Get(section), "Get reloads once when generation advances");
        Check(cache.IsCurrent && cache.Snapshot.Generation == afterInvalidate, "reloaded cache is tagged with the new generation");

        cache.Invalidate();
        Check(!cache.IsCurrent, "explicit cache Invalidate marks it stale without changing the epoch");
        Equal("Valid/22/Empty/True/", cache.Get(section), "Get reloads after explicit cache Invalidate");

        // A loader failure propagates, is not cached, and leaves the entry stale.
        OreoFeatureConfigEpoch.Invalidate();
        bool threw = false;
        var failing = new OreoFeatureConfigCache<string>(s =>
        {
            if (threw) throw new InvalidOperationException("loader-boom");
            return "ok";
        });
        threw = true;
        bool caught = false;
        try { failing.Get(section); }
        catch (InvalidOperationException ex) when (ex.Message == "loader-boom") { caught = true; }
        Check(caught, "loader exception propagates unchanged");
        Check(!failing.IsCurrent && failing.Snapshot == default, "failed first load caches nothing");
        threw = false;
        Equal("ok", failing.Get(section), "next Get retries after a failed load");
        Check(failing.IsCurrent, "successful retry is cached");

        // Zero epochs are ignored by the public generated-facing hook too.
        long beforeZero = OreoFeatureConfigEpoch.Generation;
        OreoFeatureConfigEpoch.OnScenarioEpoch(0, false);
        OreoFeatureConfigEpoch.OnScenarioEpoch(0, true);
        Equal(beforeZero, OreoFeatureConfigEpoch.Generation, "zero scenario epoch never advances generation");

        // One loader call at a time; concurrent callers share the result.
        OreoFeatureConfigEpoch.Invalidate();
        int loaderCalls = 0;
        var shared = new OreoFeatureConfigCache<string>(s =>
        {
            Interlocked.Increment(ref loaderCalls);
            Thread.Sleep(25);
            return "shared-" + OreoFeatureConfigEpoch.Generation;
        });
        string expected = "shared-" + OreoFeatureConfigEpoch.Generation;
        var results = new string[8];
        Parallel.For(0, results.Length, i => results[i] = shared.Get(section));
        bool allEqual = true;
        for (int i = 0; i < results.Length; i++)
            if (results[i] != expected) allEqual = false;
        Check(loaderCalls == 1, "concurrent Get calls run the loader exactly once (calls=" + loaderCalls + ")");
        Check(allEqual && shared.IsCurrent, "concurrent callers all receive the same cached value");
    }

    private static int Main()
    {
        try
        {
            RunLifecycleSuite();
            RunCacheSuite();
        }
        catch (Exception ex)
        {
            _failed++;
            Console.WriteLine("HARNESS EXCEPTION: " + ex);
        }
        finally
        {
            try { OreoManagedEntry.Shutdown(); } catch { }
            FreeHost();
        }
        Console.WriteLine();
        Console.WriteLine($"feature config epoch tests: {_passed} passed, {_failed} failed");
        if (_failed == 0) Console.WriteLine("FEATURE CONFIG EPOCH TESTS OK");
        return _failed == 0 ? 0 : 1;
    }
}

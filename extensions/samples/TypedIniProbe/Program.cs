using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using Oreo.Extensions;
using TypedIniDemo;

namespace TypedIniProbe;

/// <summary>
/// Round 57 managed-side self-check. Hosts the generated TypedIniDemo reader on
/// a tiny fake OreoHostApi (in-process function pointer, same ABI struct as the
/// real host) and asserts defaults, all supported types, range/enum/boolean
/// validation, exact deterministic diagnostics, one-read-per-type caching,
/// cache identity by type hash, descriptor metadata and registration errors.
/// Runs in build-and-test.ps1. No reflection is used.
/// </summary>
internal static unsafe class Program
{
    private static readonly Dictionary<(uint Category, ulong Hash, string Key), string> Ini = new();
    private static int _hostStatus;
    private static bool _corruptSecondCall;
    private static int _callCount;
    private static int _passed;
    private static int _failed;
    private static OreoHostApi* _hostPtr;
    private static ExtensionContext _ctx = null!;

    private const uint Techno = (uint)ObjectCategory.Techno;

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static int IniValueCallback(IntPtr ctx, uint category, ulong typeHash, byte* key, uint keyLen, byte* outBuf, uint outCap)
    {
        _callCount++;
        if (key == null || keyLen == 0) return -1;
        if (_hostStatus != 0) return _hostStatus;
        var keyText = Encoding.UTF8.GetString(new ReadOnlySpan<byte>(key, (int)keyLen));
        if (!Ini.TryGetValue((category, typeHash, keyText.ToLowerInvariant()), out var value) || value.Length == 0)
            return 0;
        var bytes = Encoding.UTF8.GetBytes(value);
        if (outBuf != null && outCap >= bytes.Length)
        {
            for (var i = 0; i < bytes.Length; i++) outBuf[i] = bytes[i];
            return _corruptSecondCall ? bytes.Length + 1 : bytes.Length;
        }
        return bytes.Length;
    }

    private static ulong Hash(string name)
    {
        var hash = 14695981039346656037UL;
        foreach (var b in Encoding.UTF8.GetBytes(name))
        {
            hash ^= b;
            hash *= 1099511628211UL;
        }
        return hash;
    }

    private static void Set(ulong hash, string key, string value)
    {
        Ini[(Techno, hash, key.ToLowerInvariant())] = value;
    }

    private static void Clear(ulong hash)
    {
        foreach (var key in new List<(uint Category, ulong Hash, string Key)>(Ini.Keys))
            if (key.Hash == hash) Ini.Remove(key);
    }

    private static void Check(string name, Action body)
    {
        try
        {
            body();
            _passed++;
            Console.WriteLine("PASS " + name);
        }
        catch (Exception ex)
        {
            _failed++;
            Console.WriteLine("FAIL " + name + ": " + ex.GetType().Name + ": " + ex.Message);
        }
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition) throw new Exception(message);
    }

    private static void Equal<T>(T expected, T actual, string what)
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
            throw new Exception($"{what}: expected '{expected}', got '{actual}'");
    }

    private static TException Throws<TException>(Action action, string what) where TException : Exception
    {
        try
        {
            action();
        }
        catch (TException ex)
        {
            return ex;
        }
        catch (Exception ex)
        {
            throw new Exception($"{what}: expected {typeof(TException).Name}, got {ex.GetType().Name}: {ex.Message}");
        }
        throw new Exception($"{what}: expected {typeof(TException).Name}, no exception was thrown");
    }

    private static string ValueMessage(ulong hash, string property, string key, string raw, string reason) =>
        $"Invalid [OreoIni] value for TypedIniDemo.MyTechnoTypeExt.{property} (key '{key}', Techno, type hash 0x{hash:x16}): '{raw}' is invalid: {reason}.";

    private static string HostMessage(ulong hash, string property, string key, string reason) =>
        $"Cannot read [OreoIni] key '{key}' for TypedIniDemo.MyTechnoTypeExt.{property} (Techno, type hash 0x{hash:x16}): {reason}.";

    private static void ExpectValueError(ulong hash, string property, string key, string raw, string reason)
    {
        var ex = Throws<OreoTypeExtensionException>(
            () => _ctx.TypeExt<MyTechnoTypeExt>(ObjectCategory.Techno, hash),
            $"{property}={raw}");
        Equal(typeof(MyTechnoTypeExt), ex.ExtensionType, "ExtensionType");
        Equal("TypedIniDemo.MyTechnoTypeExt", ex.ExtensionId, "ExtensionId");
        Equal(ObjectCategory.Techno, ex.Category, "Category");
        Equal(hash, ex.TypeNameHash, "TypeNameHash");
        Equal(key, ex.Key, "Key");
        Equal(raw, ex.RawValue, "RawValue");
        Equal(reason, ex.Reason, "Reason");
        Equal(ValueMessage(hash, property, key, raw, reason), ex.Message, "Message");
    }

    private static void ExpectHostError(ulong hash, string reason)
    {
        var ex = Throws<OreoTypeExtensionException>(
            () => _ctx.TypeExt<MyTechnoTypeExt>(ObjectCategory.Techno, hash),
            "host error");
        Equal(typeof(MyTechnoTypeExt), ex.ExtensionType, "ExtensionType");
        Equal("TypedIniDemo.MyTechnoTypeExt", ex.ExtensionId, "ExtensionId");
        Equal(ObjectCategory.Techno, ex.Category, "Category");
        Equal(hash, ex.TypeNameHash, "TypeNameHash");
        Equal("AuraRange", ex.Key, "Key");
        Equal(null, ex.RawValue, "RawValue");
        Equal(reason, ex.Reason, "Reason");
        Equal(HostMessage(hash, "AuraRange", "AuraRange", reason), ex.Message, "Message");
    }

    private static void ExpectAdvancedValueError(ulong hash, string property, string key, string raw, string reason)
    {
        var ex = Throws<OreoTypeExtensionException>(
            () => _ctx.TypeExt<ProbeAdvancedExt>(ObjectCategory.Techno, hash),
            $"{property}={raw}");
        Equal(typeof(ProbeAdvancedExt), ex.ExtensionType, "ExtensionType");
        Equal("TypedIniProbe.ProbeAdvancedExt", ex.ExtensionId, "ExtensionId");
        Equal(ObjectCategory.Techno, ex.Category, "Category");
        Equal(hash, ex.TypeNameHash, "TypeNameHash");
        Equal(key, ex.Key, "Key");
        Equal(raw, ex.RawValue, "RawValue");
        Equal(reason, ex.Reason, "Reason");
        Equal(
            $"Invalid [OreoIni] value for TypedIniProbe.ProbeAdvancedExt.{property} (key '{key}', Techno, type hash 0x{hash:x16}): '{raw}' is invalid: {reason}.",
            ex.Message,
            "Message");
    }

    private static string JoinInts(int[] values) => string.Join(",", values);

    private static string JoinStrings(string[] values) => string.Join("|", values);

    private static void AssertDefaults(MyTechnoTypeExt cfg)
    {
        Equal(5, cfg.AuraRange, "AuraRange default");
        Equal(true, cfg.Enabled, "Enabled default");
        Equal("none", cfg.Tag, "Tag default");
        Equal(AuraMode.Passive, cfg.Mode, "Mode default");
        Equal(0.5d, cfg.Weight, "Weight default");
        Equal(1.5f, cfg.Scale, "Scale default");
        Equal(0u, cfg.Mask, "Mask default");
        Equal(0L, cfg.Cooldown, "Cooldown default");
        Equal(1UL, cfg.Seed, "Seed default");
    }

    private static int Main()
    {
        var host = new OreoHostApi
        {
            AbiVersion = (1u << 16) | 0u,
            StructSize = (uint)sizeof(OreoHostApi),
            Capabilities = 0,
            Ctx = IntPtr.Zero,
            IniValue = &IniValueCallback,
        };
        _hostPtr = &host;
        _ctx = new ExtensionContext(_hostPtr);
        // Round 64: explicit revalidation is safe before any registration: it
        // only advances the managed counters and touches no descriptor/cache.
        var preRegisterEpoch = OreoTypeExtensionRegistry.Epoch;
        var preRegisterScenario = OreoTypeExtensionRegistry.ScenarioEpoch;
        OreoTypeExtensionRegistry.RevalidateAll();
        Equal(preRegisterEpoch + 1, OreoTypeExtensionRegistry.Epoch, "RevalidateAll before registration bumps Epoch once");
        Equal(preRegisterScenario, OreoTypeExtensionRegistry.ScenarioEpoch, "RevalidateAll before registration leaves ScenarioEpoch unchanged");
        OreoTypeExtensionRegistry.Register<MyTechnoTypeExt>(
            ObjectCategory.Techno, "TypedIniDemo.MyTechnoTypeExt", "1.0.0", 1,
            new[] { "AuraCooldown", "AuraMask", "AuraMode", "AuraRange", "AuraScale", "AuraSeed", "AuraWeight", "Enabled", "Tag" });
        OreoTypeExtensionRegistry.Register<ProbeDefaultsExt>(
            ObjectCategory.Techno, "TypedIniProbe.ProbeDefaultsExt", "1.0.0", 1,
            new[] { "B", "D", "E", "F", "FieldValue", "I", "L", "S", "U", "UL" });
        OreoTypeExtensionRegistry.Register<ProbeAdvancedExt>(
            ObjectCategory.Techno, "TypedIniProbe.ProbeAdvancedExt", "1.0.0", 1,
            new[]
            {
                "ConstEmpty", "ConstLevels", "ConstTags", "Duty", "Flags", "FlagsCombo", "Levels", "NegativeLevels", "Optional", "OptionalBool",
                "OptionalD", "OptionalDefault", "OptionalF", "OptionalFlags", "OptionalFlagsDefault",
                "OptionalL", "OptionalMode", "OptionalModeDefault", "OptionalU", "OptionalUL", "Tags", "TagsDefault",
            });
        OreoTypeExtensionRegistry.Register<ProbeLiteralDefaultsExt>(
            ObjectCategory.Techno, "TypedIniProbe.ProbeLiteralDefaultsExt", "1.0.0", 1,
            new[] { "ConstEmptyTags", "ConstMaxInts", "ConstMaxTags", "ConstMixedTags", "ConstSingleTag", "RawMaxTags", "RawMixedTags" });

        Check("descriptor metadata is generated and registered", () =>
        {
            var descriptor = OreoTypeExtensionRegistry.Describe<MyTechnoTypeExt>();
            Assert(descriptor != null, "descriptor is registered");
            Equal(typeof(MyTechnoTypeExt), descriptor!.ExtensionType, "ExtensionType");
            Equal(ObjectCategory.Techno, descriptor.Category, "Category");
            Equal("TypedIniDemo.MyTechnoTypeExt", descriptor.Id, "Id");
            Equal("1.0.0", descriptor.Version, "Version");
            Equal(1, descriptor.Schema, "Schema");
            Equal(9, descriptor.Keys.Count, "Keys count");
            foreach (var key in new[] { "AuraRange", "Enabled", "Tag", "AuraMode", "AuraWeight", "AuraScale", "AuraMask", "AuraCooldown", "AuraSeed" })
                Assert(descriptor.Keys.Contains(key), "descriptor lists key " + key);
            Assert(OreoTypeExtensionRegistry.Describe<ProbeUnregisteredExt>() == null, "unregistered probe has no descriptor");
        });

        Check("missing keys use compile-time defaults including omitted Default zeros", () =>
        {
            var hash = Hash("DEFAULT-MISSING");
            AssertDefaults(_ctx.TypeExt<MyTechnoTypeExt>(ObjectCategory.Techno, hash));
            var probe = _ctx.TypeExt<ProbeDefaultsExt>(ObjectCategory.Techno, Hash("DEFAULT-OMITTED"));
            Equal(0, probe.I, "I zero default");
            Equal(0u, probe.U, "U zero default");
            Equal(0L, probe.L, "L zero default");
            Equal(0UL, probe.UL, "UL zero default");
            Equal(0f, probe.F, "F zero default");
            Equal(0d, probe.D, "D zero default");
            Equal(false, probe.B, "B zero default");
            Equal("", probe.S, "S zero default (overwrites the property initializer)");
            Equal(Stance.None, probe.E, "E zero-valued enum member default");
            Equal(7, probe.FieldValue, "init-only [OreoIni] property with explicit Default");
        });

        Check("explicit values parse for int/uint/long/ulong/float/double/bool/string/enum", () =>
        {
            var hash = Hash("EXPLICIT");
            Set(hash, "AuraRange", "12");
            Set(hash, "Enabled", "yes");
            Set(hash, "Tag", "alpha");
            Set(hash, "AuraMode", "aggressive");
            Set(hash, "AuraWeight", "2.25");
            Set(hash, "AuraScale", "1.75");
            Set(hash, "AuraMask", "42");
            Set(hash, "AuraCooldown", "123");
            Set(hash, "AuraSeed", "456");
            var cfg = _ctx.TypeExt<MyTechnoTypeExt>(ObjectCategory.Techno, hash);
            Equal(12, cfg.AuraRange, "AuraRange");
            Equal(true, cfg.Enabled, "Enabled");
            Equal("alpha", cfg.Tag, "Tag");
            Equal(AuraMode.Aggressive, cfg.Mode, "Mode");
            Equal(2.25d, cfg.Weight, "Weight");
            Equal(1.75f, cfg.Scale, "Scale");
            Equal(42u, cfg.Mask, "Mask");
            Equal(123L, cfg.Cooldown, "Cooldown");
            Equal(456UL, cfg.Seed, "Seed");
            var fieldHash = Hash("FIELD-AND-BOUNDS");
            Set(fieldHash, "I", "-5");
            Set(fieldHash, "U", "4294967295");
            Set(fieldHash, "L", "-9223372036854775808");
            Set(fieldHash, "UL", "18446744073709551615");
            Set(fieldHash, "F", "3.5");
            Set(fieldHash, "D", "-2.25");
            Set(fieldHash, "B", "NO");
            Set(fieldHash, "S", "a, b ,c");
            Set(fieldHash, "E", "assault");
            Set(fieldHash, "FieldValue", "9");
            var probe = _ctx.TypeExt<ProbeDefaultsExt>(ObjectCategory.Techno, fieldHash);
            Equal(-5, probe.I, "explicit I");
            Equal(uint.MaxValue, probe.U, "uint max");
            Equal(long.MinValue, probe.L, "long min");
            Equal(ulong.MaxValue, probe.UL, "ulong max");
            Equal(3.5f, probe.F, "float");
            Equal(-2.25d, probe.D, "double");
            Equal(false, probe.B, "bool NO");
            Equal("a, b ,c", probe.S, "comma string preserved verbatim");
            Equal(Stance.Assault, probe.E, "explicit enum");
            Equal(9, probe.FieldValue, "explicit init-only property");
        });

        Check("reads the host once per type hash and caches one immutable instance", () =>
        {
            var hash = Hash("CACHE-READ-ONCE");
            var before = _callCount;
            var first = _ctx.TypeExt<MyTechnoTypeExt>(ObjectCategory.Techno, hash);
            var afterFirst = _callCount - before;
            Equal(9, afterFirst, "first access reads the nine declared keys once");
            before = _callCount;
            var second = _ctx.TypeExt<MyTechnoTypeExt>(ObjectCategory.Techno, hash);
            Equal(0, _callCount - before, "cached access performs no host callback");
            Assert(ReferenceEquals(first, second), "same type hash returns the identical instance");
            Assert(ReferenceEquals(first, _ctx.TypeExt<MyTechnoTypeExt>(ObjectCategory.Techno, hash)), "repeated access is identical");
            AssertDefaults(first);
            // A second hash with identical (missing) values must get a distinct instance.
            var otherHash = Hash("CACHE-READ-ONCE-OTHER");
            before = _callCount;
            var other = _ctx.TypeExt<MyTechnoTypeExt>(ObjectCategory.Techno, otherHash);
            Equal(9, _callCount - before, "distinct type hash reads its keys once");
            Assert(!ReferenceEquals(first, other), "distinct type hash gets a distinct instance even with identical values");
            Equal(first.AuraRange, other.AuraRange, "identical values for the two hashes");
        });

        Check("missing host callback is a deterministic error and is not cached", () =>
        {
            var hash = Hash("NO-CALLBACK");
            _hostPtr->IniValue = null;
            try
            {
                ExpectHostError(hash, "the host does not provide the IniValue callback (host ABI older than Round 57, or a host that does not implement typed INI reads)");
            }
            finally
            {
                _hostPtr->IniValue = &IniValueCallback;
            }
            // The failed access must not have cached anything: with the callback restored the same hash loads defaults.
            AssertDefaults(_ctx.TypeExt<MyTechnoTypeExt>(ObjectCategory.Techno, hash));
        });

        Check("negative host statuses map to distinct deterministic errors", () =>
        {
            var cases = new (int Status, string Reason)[]
            {
                (-2, "rules are unavailable outside a hook dispatch (host status -2)"),
                (-7, "the host refused access outside or over-deep in a hook dispatch (host status -7)"),
                (-1, "the host rejected the key argument (host status -1)"),
                (-99, "the host returned an invalid or inconsistent response"),
            };
            foreach (var (status, reason) in cases)
            {
                var hash = Hash("HOST-STATUS-" + status);
                _hostStatus = status;
                try
                {
                    ExpectHostError(hash, reason);
                }
                finally
                {
                    _hostStatus = 0;
                }
            }
        });

        Check("inconsistent host length is rejected deterministically", () =>
        {
            var hash = Hash("BAD-LENGTH");
            Set(hash, "AuraRange", "5");
            _corruptSecondCall = true;
            try
            {
                ExpectHostError(hash, "the host returned an invalid or inconsistent response");
            }
            finally
            {
                _corruptSecondCall = false;
            }
        });

        Check("range violations report type/property/key/value and bounds", () =>
        {
            var cases = new (string Key, string Raw, string Property, string Reason)[]
            {
                ("AuraRange", "999", "AuraRange", "value 999 is outside the allowed range [0, 100] (inclusive)"),
                ("AuraRange", "-1", "AuraRange", "value -1 is outside the allowed range [0, 100] (inclusive)"),
                ("AuraWeight", "10.5", "Weight", "value 10.5 is outside the allowed range [0, 10] (inclusive)"),
                ("AuraScale", "4.5", "Scale", "value 4.5 is outside the allowed range [0, 4] (inclusive)"),
                ("AuraCooldown", "1000001", "Cooldown", "value 1000001 is outside the allowed range [0, 1000000] (inclusive)"),
            };
            foreach (var (key, raw, property, reason) in cases)
            {
                var hash = Hash("RANGE-" + key + "-" + raw);
                Set(hash, key, raw);
                ExpectValueError(hash, property, key, raw, reason);
            }
            // Inclusive bounds are accepted.
            var bounds = Hash("RANGE-BOUNDS");
            Set(bounds, "AuraRange", "100");
            Set(bounds, "AuraWeight", "10");
            Set(bounds, "AuraScale", "4");
            Set(bounds, "AuraCooldown", "1000000");
            var cfg = _ctx.TypeExt<MyTechnoTypeExt>(ObjectCategory.Techno, bounds);
            Equal(100, cfg.AuraRange, "AuraRange max accepted");
            Equal(10d, cfg.Weight, "Weight max accepted");
            Equal(4f, cfg.Scale, "Scale max accepted");
            Equal(1000000L, cfg.Cooldown, "Cooldown max accepted");
            var low = Hash("RANGE-LOW-BOUNDS");
            Set(low, "AuraRange", "0");
            Set(low, "AuraWeight", "0");
            Set(low, "AuraScale", "0");
            Set(low, "AuraCooldown", "0");
            var lowCfg = _ctx.TypeExt<MyTechnoTypeExt>(ObjectCategory.Techno, low);
            Equal(0, lowCfg.AuraRange, "AuraRange min accepted");
            Equal(0d, lowCfg.Weight, "Weight min accepted");
            Equal(0f, lowCfg.Scale, "Scale min accepted");
            Equal(0L, lowCfg.Cooldown, "Cooldown min accepted");
        });

        Check("parse violations are deterministic for every supported type", () =>
        {
            var cases = new (string Key, string Raw, string Property, string Reason)[]
            {
                ("AuraRange", "abc", "AuraRange", "expected a decimal Int32 (invariant culture)"),
                ("AuraRange", "12.0", "AuraRange", "expected a decimal Int32 (invariant culture)"),
                ("AuraMask", "-1", "Mask", "expected a decimal UInt32 (invariant culture, non-negative)"),
                ("AuraMask", "4294967296", "Mask", "expected a decimal UInt32 (invariant culture, non-negative)"),
                ("AuraCooldown", "1.5", "Cooldown", "expected a decimal Int64 (invariant culture)"),
                ("AuraSeed", "18446744073709551616", "Seed", "expected a decimal UInt64 (invariant culture, non-negative)"),
                ("AuraWeight", "NaN", "Weight", "expected a finite decimal Double (invariant culture; NaN and Infinity are rejected)"),
                ("AuraWeight", "Infinity", "Weight", "expected a finite decimal Double (invariant culture; NaN and Infinity are rejected)"),
                ("AuraScale", "Infinity", "Scale", "expected a finite decimal Single (invariant culture; NaN and Infinity are rejected)"),
                ("Enabled", "maybe", "Enabled", "expected a boolean: true/false, yes/no, or 1/0 (ASCII case-insensitive)"),
                ("Enabled", "2", "Enabled", "expected a boolean: true/false, yes/no, or 1/0 (ASCII case-insensitive)"),
            ("AuraMode", "Plasma", "Mode", "expected exactly one defined AuraMode member name (case-insensitive; numeric spellings, commas/combinations and surrounding whitespace are rejected)"),
            ("AuraMode", "1", "Mode", "expected exactly one defined AuraMode member name (case-insensitive; numeric spellings, commas/combinations and surrounding whitespace are rejected)"),
            ("AuraMode", "Aggressive,Support", "Mode", "expected exactly one defined AuraMode member name (case-insensitive; numeric spellings, commas/combinations and surrounding whitespace are rejected)"),
            };
            foreach (var (key, raw, property, reason) in cases)
            {
                var hash = Hash("PARSE-" + key + "-" + raw);
                Set(hash, key, raw);
                ExpectValueError(hash, property, key, raw, reason);
            }
        });

        Check("boolean tokens and enum member names are case-insensitive and bounded", () =>
        {
            foreach (var token in new[] { "true", "TRUE", "True", "yes", "YES", "Yes", "1" })
            {
                var hash = Hash("BOOL-TRUE-" + token);
                Set(hash, "Enabled", token);
                Equal(true, _ctx.TypeExt<MyTechnoTypeExt>(ObjectCategory.Techno, hash).Enabled, "Enabled=" + token);
            }
            foreach (var token in new[] { "false", "FALSE", "False", "no", "NO", "No", "0" })
            {
                var hash = Hash("BOOL-FALSE-" + token);
                Set(hash, "Enabled", token);
                Equal(false, _ctx.TypeExt<MyTechnoTypeExt>(ObjectCategory.Techno, hash).Enabled, "Enabled=" + token);
            }
            foreach (var (token, expected) in new[] { ("passive", AuraMode.Passive), ("AGGRESSIVE", AuraMode.Aggressive), ("Support", AuraMode.Support), ("support", AuraMode.Support) })
            {
                var hash = Hash("ENUM-" + token);
                Set(hash, "AuraMode", token);
                Equal(expected, _ctx.TypeExt<MyTechnoTypeExt>(ObjectCategory.Techno, hash).Mode, "Mode=" + token);
            }
        });

        Check("empty authored values fall back to defaults; strings stay verbatim UTF-8", () =>
        {
            var empty = Hash("EMPTY-ENABLED");
            Set(empty, "Enabled", "");
            Set(empty, "Tag", "");
            var cfg = _ctx.TypeExt<MyTechnoTypeExt>(ObjectCategory.Techno, empty);
            Equal(true, cfg.Enabled, "empty Enabled uses default");
            Equal("none", cfg.Tag, "empty Tag uses default");
            var text = Hash("UNICODE-TAG");
            Set(text, "Tag", "αβγ, δ");
            Equal("αβγ, δ", _ctx.TypeExt<MyTechnoTypeExt>(ObjectCategory.Techno, text).Tag, "UTF-8 string value is preserved verbatim");
        });

        Check("failed parses are not cached; fixing the value recovers", () =>
        {
            var hash = Hash("RECOVER");
            Set(hash, "AuraRange", "999");
            ExpectValueError(hash, "AuraRange", "AuraRange", "999", "value 999 is outside the allowed range [0, 100] (inclusive)");
            var before = _callCount;
            Set(hash, "AuraRange", "7");
            var cfg = _ctx.TypeExt<MyTechnoTypeExt>(ObjectCategory.Techno, hash);
            Equal(7, cfg.AuraRange, "fixed value parses on retry");
            // One present value costs two Host calls (sizing + read); the eight
            // missing keys cost one each, so the retry re-reads all nine keys.
            Equal(10, _callCount - before, "retry re-reads the keys because failures are never cached");
            Equal("none", cfg.Tag, "remaining keys default");
        });

        Check("category, hash and registration validation is deterministic", () =>
        {
            var ex1 = Throws<ArgumentException>(
                () => _ctx.TypeExt<MyTechnoTypeExt>(ObjectCategory.Anim, Hash("WRONG-CATEGORY")),
                "category mismatch");
            Assert(ex1.Message.Contains("declared for Techno, not Anim", StringComparison.Ordinal), "category mismatch message: " + ex1.Message);
            Throws<ArgumentOutOfRangeException>(
                () => _ctx.TypeExt<MyTechnoTypeExt>(ObjectCategory.Techno, 0UL),
                "zero type hash");
            var ex2 = Throws<InvalidOperationException>(
                () => _ctx.TypeExt<ProbeUnregisteredExt>(ObjectCategory.Techno, Hash("UNREGISTERED")),
                "unregistered type");
            Assert(ex2.Message.Contains("is not registered", StringComparison.Ordinal), "unregistered message: " + ex2.Message);
            var ex3 = Throws<InvalidOperationException>(
                () => OreoTypeExtensionRegistry.Register<MyTechnoTypeExt>(
                    ObjectCategory.Anim, "TypedIniDemo.MyTechnoTypeExt", "1.0.0", 1, new[] { "AuraRange" }),
                "conflicting registration");
            Assert(ex3.Message.Contains("conflicts", StringComparison.Ordinal), "conflict message: " + ex3.Message);
            // Identical re-registration is idempotent and keeps the cached instance.
            OreoTypeExtensionRegistry.Register<MyTechnoTypeExt>(
                ObjectCategory.Techno, "TypedIniDemo.MyTechnoTypeExt", "1.0.0", 1,
                new[] { "AuraCooldown", "AuraMask", "AuraMode", "AuraRange", "AuraScale", "AuraSeed", "AuraWeight", "Enabled", "Tag" });
            Assert(ReferenceEquals(
                _ctx.TypeExt<MyTechnoTypeExt>(ObjectCategory.Techno, Hash("EXPLICIT")),
                _ctx.TypeExt<MyTechnoTypeExt>(ObjectCategory.Techno, Hash("EXPLICIT"))),
                "cache survives idempotent re-registration");
        });

        // ------------------------------------------------------------------
        // Round 62: [Flags], nullable value types, bounded collections and
        // explicit rules-epoch cache invalidation.
        // ------------------------------------------------------------------

        Check("flags, nullable and collection defaults apply when keys are missing", () =>
        {
            var hash = Hash("ADV-DEFAULTS");
            var cfg = _ctx.TypeExt<ProbeAdvancedExt>(ObjectCategory.Techno, hash);
            Equal(AuraFlags.Ground, cfg.Flags, "Flags default member");
            Equal(AuraFlags.Ground | AuraFlags.Air, cfg.FlagsCombo, "FlagsCombo default combination");
            Equal<AuraFlags?>(null, cfg.OptionalFlags, "OptionalFlags default null");
            Equal<AuraFlags?>(AuraFlags.Naval | AuraFlags.Support, cfg.OptionalFlagsDefault, "OptionalFlagsDefault default combination");
            Equal(DutyFlags.Assault | DutyFlags.Guard, cfg.Duty, "Duty default combination without a named member");
            Equal<int?>(null, cfg.Optional, "Optional default null");
            Equal<int?>(9, cfg.OptionalDefault, "OptionalDefault explicit nullable default");
            Equal<uint?>(null, cfg.OptionalU, "OptionalU default null");
            Equal<long?>(null, cfg.OptionalL, "OptionalL default null");
            Equal<ulong?>(null, cfg.OptionalUL, "OptionalUL default null");
            Equal<float?>(null, cfg.OptionalF, "OptionalF default null");
            Equal<double?>(null, cfg.OptionalD, "OptionalD default null");
            Equal<bool?>(true, cfg.OptionalBool, "OptionalBool explicit nullable default");
            Equal<PatrolMode?>(null, cfg.OptionalMode, "OptionalMode default null");
            Equal<PatrolMode?>(PatrolMode.Attack, cfg.OptionalModeDefault, "OptionalModeDefault explicit default");
            Equal("1,2,3", JoinInts(cfg.Levels), "Levels explicit default");
            Equal("-1,0,2", JoinInts(cfg.NegativeLevels), "NegativeLevels explicit default");
            Equal(0, cfg.Tags.Length, "Tags default empty");
            Equal("alpha|beta", JoinStrings(cfg.TagsDefault), "TagsDefault explicit default");
            Equal("7,8", JoinInts(cfg.ConstLevels), "ConstLevels array-constant default");
            Equal("red|blue", JoinStrings(cfg.ConstTags), "ConstTags array-constant default");
            Equal(0, cfg.ConstEmpty.Length, "ConstEmpty empty array-constant default");
            var descriptor = OreoTypeExtensionRegistry.Describe<ProbeAdvancedExt>();
            Assert(descriptor != null, "advanced descriptor registered");
            Equal("TypedIniProbe.ProbeAdvancedExt", descriptor!.Id, "advanced descriptor id");
            Equal(22, descriptor.Keys.Count, "advanced descriptor key count");

            // Defaults are handed out as fresh copies: mutating one parsed
            // instance's arrays must not corrupt later instances or caches.
            cfg.TagsDefault[0] = "mutated";
            cfg.Levels[0] = 99;
            cfg.ConstLevels[0] = 99;
            cfg.ConstTags[0] = "mutated";
            var secondHash = Hash("ADV-DEFAULTS-2");
            var second = _ctx.TypeExt<ProbeAdvancedExt>(ObjectCategory.Techno, secondHash);
            Assert(!ReferenceEquals(cfg, second), "distinct hashes get distinct instances");
            Assert(!ReferenceEquals(cfg.Levels, second.Levels), "default arrays are not shared between instances");
            Equal("1,2,3", JoinInts(second.Levels), "later instance still gets pristine default array");
            Equal("alpha|beta", JoinStrings(second.TagsDefault), "later instance still gets pristine string default array");
            Equal("7,8", JoinInts(second.ConstLevels), "later instance still gets pristine array-constant default");
            Equal("red|blue", JoinStrings(second.ConstTags), "later instance still gets pristine array-constant string default");
        });

        Check("flags enums accept one or more case-insensitive names separated by comma or pipe", () =>
        {
            var hash = Hash("ADV-FLAGS-EXPLICIT");
            Set(hash, "Flags", "ground, air | NAVAL");
            Set(hash, "FlagsCombo", "heavy,support");
            Set(hash, "OptionalFlags", " air , heavy ");
            Set(hash, "OptionalFlagsDefault", "ground");
            Set(hash, "Duty", "assault|guard|scout");
            var cfg = _ctx.TypeExt<ProbeAdvancedExt>(ObjectCategory.Techno, hash);
            Equal(AuraFlags.Ground | AuraFlags.Air | AuraFlags.Naval, cfg.Flags, "Flags comma+pipe mix");
            Equal(AuraFlags.Heavy | AuraFlags.Support, cfg.FlagsCombo, "FlagsCombo two names");
            Equal<AuraFlags?>(AuraFlags.Air | AuraFlags.Heavy, cfg.OptionalFlags, "OptionalFlags comma names with whitespace");
            Equal<AuraFlags?>(AuraFlags.Ground, cfg.OptionalFlagsDefault, "OptionalFlagsDefault explicit overrides combination default");
            Equal(DutyFlags.Assault | DutyFlags.Guard | DutyFlags.Scout, cfg.Duty, "Duty byte-backed flags combination");
            var single = Hash("ADV-FLAGS-SINGLE");
            Set(single, "Flags", "Heavy");
            Equal(AuraFlags.Heavy, _ctx.TypeExt<ProbeAdvancedExt>(ObjectCategory.Techno, single).Flags, "single flag name");
        });

        Check("flags enums reject undefined, numeric, duplicate, empty and malformed tokens deterministically", () =>
        {
            string Malformed(string token) => "expected one or more defined AuraFlags flag names separated by ',' or '|' (case-insensitive; '" + token + "' is not a single flag name; numeric spellings and whitespace inside a name are rejected)";
            string Unknown(string token) => "expected one or more defined AuraFlags flag names separated by ',' or '|' (case-insensitive; '" + token + "' is not a defined AuraFlags member)";
            const string emptyReason = "expected one or more defined AuraFlags flag names separated by ',' or '|' (case-insensitive; empty or repeated separators are rejected)";
            var cases = new (string Key, string Raw, string Reason)[]
            {
                ("Flags", "ground,", emptyReason),
                ("Flags", "ground,,air", emptyReason),
                ("Flags", ",ground", emptyReason),
                ("Flags", "|", emptyReason),
                ("Flags", "3", Malformed("3")),
                ("Flags", "ground air", Malformed("ground air")),
                ("Flags", "Plasma", Unknown("Plasma")),
                ("Flags", "ground,GROUND", "duplicate AuraFlags flag name 'GROUND' is rejected (each flag may appear at most once)"),
                ("FlagsCombo", "heavy, plasma", Unknown("plasma")),
                ("OptionalFlags", "air,,heavy", emptyReason),
                ("Duty", "assault,3", "expected one or more defined DutyFlags flag names separated by ',' or '|' (case-insensitive; '3' is not a single flag name; numeric spellings and whitespace inside a name are rejected)"),
            };
            foreach (var (key, raw, reason) in cases)
            {
                var hash = Hash("ADV-FLAGS-BAD-" + key + "-" + raw);
                Set(hash, key, raw);
                ExpectAdvancedValueError(hash, key, key, raw, reason);
            }
        });

        Check("non-flags and nullable enums keep strict single-member parsing", () =>
        {
            var hash = Hash("ADV-NULLABLE-ENUM");
            Set(hash, "OptionalMode", "attack");
            Set(hash, "OptionalModeDefault", "move");
            var cfg = _ctx.TypeExt<ProbeAdvancedExt>(ObjectCategory.Techno, hash);
            Equal<PatrolMode?>(PatrolMode.Attack, cfg.OptionalMode, "OptionalMode explicit");
            Equal<PatrolMode?>(PatrolMode.Move, cfg.OptionalModeDefault, "OptionalModeDefault explicit");
            const string singleEnumReason = "expected exactly one defined PatrolMode member name (case-insensitive; numeric spellings, commas/combinations and surrounding whitespace are rejected)";
            foreach (var raw in new[] { "Move,Attack", "1", "Move|Attack", "Unknown" })
            {
                var bad = Hash("ADV-NULLABLE-ENUM-BAD-" + raw);
                Set(bad, "OptionalMode", raw);
                ExpectAdvancedValueError(bad, "OptionalMode", "OptionalMode", raw, singleEnumReason);
            }
        });

        Check("nullable value types parse present values and range-check with scalar diagnostics", () =>
        {
            var hash = Hash("ADV-NULLABLE-VALUES");
            Set(hash, "Optional", "-42");
            Set(hash, "OptionalDefault", "10");
            Set(hash, "OptionalU", "4294967295");
            Set(hash, "OptionalL", "-5");
            Set(hash, "OptionalUL", "18446744073709551615");
            Set(hash, "OptionalF", "0.25");
            Set(hash, "OptionalD", "-2.5");
            Set(hash, "OptionalBool", "yes");
            Set(hash, "OptionalFlags", "none");
            Set(hash, "OptionalFlagsDefault", "ground | support");
            var cfg = _ctx.TypeExt<ProbeAdvancedExt>(ObjectCategory.Techno, hash);
            Equal<int?>(-42, cfg.Optional, "Optional explicit negative");
            Equal<int?>(10, cfg.OptionalDefault, "OptionalDefault explicit max bound");
            Equal<uint?>(uint.MaxValue, cfg.OptionalU, "OptionalU max");
            Equal<long?>(-5L, cfg.OptionalL, "OptionalL inclusive min bound");
            Equal<ulong?>(ulong.MaxValue, cfg.OptionalUL, "OptionalUL max");
            Equal<float?>(0.25f, cfg.OptionalF, "OptionalF explicit");
            Equal<double?>(-2.5d, cfg.OptionalD, "OptionalD explicit");
            Equal<bool?>(true, cfg.OptionalBool, "OptionalBool yes");
            Equal<AuraFlags?>(AuraFlags.None, cfg.OptionalFlags, "OptionalFlags explicit None is non-null zero");
            Equal<AuraFlags?>(AuraFlags.Ground | AuraFlags.Support, cfg.OptionalFlagsDefault, "OptionalFlagsDefault explicit overrides default");
            var cases = new (string Key, string Raw, string Reason)[]
            {
                ("Optional", "abc", "expected a decimal Int32 (invariant culture)"),
                ("OptionalDefault", "11", "value 11 is outside the allowed range [0, 10] (inclusive)"),
                ("OptionalU", "-1", "expected a decimal UInt32 (invariant culture, non-negative)"),
                ("OptionalL", "-6", "value -6 is outside the allowed range [-5, 5] (inclusive)"),
                ("OptionalUL", "18446744073709551616", "expected a decimal UInt64 (invariant culture, non-negative)"),
                ("OptionalF", "NaN", "expected a finite decimal Single (invariant culture; NaN and Infinity are rejected)"),
                ("OptionalF", "1.5", "value 1.5 is outside the allowed range [0, 1] (inclusive)"),
                ("OptionalD", "Infinity", "expected a finite decimal Double (invariant culture; NaN and Infinity are rejected)"),
                ("OptionalBool", "maybe", "expected a boolean: true/false, yes/no, or 1/0 (ASCII case-insensitive)"),
            };
            foreach (var (key, raw, reason) in cases)
            {
                var bad = Hash("ADV-NULLABLE-BAD-" + key + "-" + raw);
                Set(bad, key, raw);
                ExpectAdvancedValueError(bad, key, key, raw, reason);
            }
        });

        Check("int[] and string[] parse bounded comma-separated lists with trimming and defaults", () =>
        {
            var hash = Hash("ADV-ARRAYS");
            Set(hash, "Levels", " 4 , 5 ,6 ");
            Set(hash, "NegativeLevels", "0,-7");
            Set(hash, "Tags", " alpha , beta gamma , δ ");
            Set(hash, "TagsDefault", "x");
            Set(hash, "ConstLevels", "9, 10");
            Set(hash, "ConstTags", "green");
            var cfg = _ctx.TypeExt<ProbeAdvancedExt>(ObjectCategory.Techno, hash);
            Equal("4,5,6", JoinInts(cfg.Levels), "Levels whitespace trimmed");
            Equal("0,-7", JoinInts(cfg.NegativeLevels), "NegativeLevels comma list");
            Equal("alpha|beta gamma|δ", JoinStrings(cfg.Tags), "Tags trimmed items, internal spaces and UTF-8 preserved");
            Equal("x", JoinStrings(cfg.TagsDefault), "TagsDefault explicit single item");
            Equal("9,10", JoinInts(cfg.ConstLevels), "authored value overrides array-constant default");
            Equal("green", JoinStrings(cfg.ConstTags), "authored string overrides array-constant default");
            var single = Hash("ADV-ARRAYS-SINGLE");
            Set(single, "Levels", "9");
            Set(single, "NegativeLevels", "-2147483648, 2147483647");
            Set(single, "Tags", "solo");
            Set(single, "TagsDefault", "one , two");
            var one = _ctx.TypeExt<ProbeAdvancedExt>(ObjectCategory.Techno, single);
            Equal("9", JoinInts(one.Levels), "single int is a one-item list");
            Equal("-2147483648,2147483647", JoinInts(one.NegativeLevels), "Int32 min/max bounds accepted");
            Equal("solo", JoinStrings(one.Tags), "single string is a one-item list");
            Equal("one|two", JoinStrings(one.TagsDefault), "default string list parsed");
            Assert(!ReferenceEquals(cfg.Tags, cfg.TagsDefault), "distinct array properties are distinct arrays");
        });

        Check("collections and malformed lists fail closed deterministically", () =>
        {
            var tooManyInts = string.Join(",", Enumerable.Repeat("1", 65));
            var tooManyStrings = string.Join(",", Enumerable.Repeat("t", 65));
            var cases = new (string Key, string Raw, string Reason)[]
            {
                ("Levels", "1,,2", "expected comma-separated decimal Int32 values (invariant culture); element 2 is empty"),
                ("Levels", "1,2,", "expected comma-separated decimal Int32 values (invariant culture); element 3 is empty"),
                ("Levels", ",1", "expected comma-separated decimal Int32 values (invariant culture); element 1 is empty"),
                ("Levels", "1,abc", "expected comma-separated decimal Int32 values (invariant culture); element 2 'abc' is not a decimal Int32"),
                ("Levels", "1, 2.5", "expected comma-separated decimal Int32 values (invariant culture); element 2 '2.5' is not a decimal Int32"),
                ("Levels", "2147483648", "expected comma-separated decimal Int32 values (invariant culture); element 1 '2147483648' is not a decimal Int32"),
                ("Levels", tooManyInts, "expected at most 64 comma-separated Int32 values, got 65"),
                ("NegativeLevels", "1,0x10", "expected comma-separated decimal Int32 values (invariant culture); element 2 '0x10' is not a decimal Int32"),
                ("Tags", "a,,b", "expected comma-separated non-empty string values; element 2 is empty"),
                ("Tags", "a, ", "expected comma-separated non-empty string values; element 2 is empty"),
                ("Tags", ",", "expected comma-separated non-empty string values; element 1 is empty"),
                ("Tags", tooManyStrings, "expected at most 64 comma-separated string values, got 65"),
                ("TagsDefault", "alpha,,beta", "expected comma-separated non-empty string values; element 2 is empty"),
            };
            foreach (var (key, raw, reason) in cases)
            {
                var bad = Hash("ADV-ARRAYS-BAD-" + key + "-" + raw);
                Set(bad, key, raw);
                ExpectAdvancedValueError(bad, key, key, raw, reason);
            }
        });

        Check("rules epoch invalidation re-reads changed values, keeps descriptors and leaves old instances untouched", () =>
        {
            var hash = Hash("EPOCH-CHANGE");
            var advancedHash = Hash("EPOCH-ADVANCED");
            Set(hash, "AuraRange", "11");
            Set(hash, "Enabled", "no");
            Set(hash, "Tag", "first");
            Set(hash, "AuraMode", "aggressive");
            Set(advancedHash, "Flags", "ground|air");
            Set(advancedHash, "Levels", "1,2");
            Set(advancedHash, "Optional", "5");
            var epoch0 = OreoTypeExtensionRegistry.Epoch;
            var descriptorBefore = OreoTypeExtensionRegistry.Describe<MyTechnoTypeExt>();
            var first = _ctx.TypeExt<MyTechnoTypeExt>(ObjectCategory.Techno, hash);
            var advancedFirst = _ctx.TypeExt<ProbeAdvancedExt>(ObjectCategory.Techno, advancedHash);
            Equal(11, first.AuraRange, "first AuraRange");
            Equal(false, first.Enabled, "first Enabled");
            Equal("first", first.Tag, "first Tag");
            Equal(AuraMode.Aggressive, first.Mode, "first Mode");
            Equal(AuraFlags.Ground | AuraFlags.Air, advancedFirst.Flags, "first Flags");
            Equal("1,2", JoinInts(advancedFirst.Levels), "first Levels");
            Equal<int?>(5, advancedFirst.Optional, "first Optional");
            var readsBeforeHit = _callCount;
            Assert(ReferenceEquals(first, _ctx.TypeExt<MyTechnoTypeExt>(ObjectCategory.Techno, hash)), "cache hit before invalidation");
            Equal(readsBeforeHit, _callCount, "cache hit performs no host callback");

            // Underlying rules change while the runtime keeps running. Until
            // the epoch is invalidated the per-hash cache intentionally keeps
            // serving the previously parsed instance (no implicit host polling).
            Set(hash, "AuraRange", "77");
            Set(hash, "Enabled", "yes");
            Set(hash, "Tag", "second");
            Set(hash, "AuraMode", "support");
            Set(advancedHash, "Flags", "heavy");
            Set(advancedHash, "Levels", "9");
            Set(advancedHash, "OptionalU", "7");
            var stale = _ctx.TypeExt<MyTechnoTypeExt>(ObjectCategory.Techno, hash);
            Assert(ReferenceEquals(first, stale), "unchanged runtime still serves the cached instance before InvalidateAll");
            Equal(11, stale.AuraRange, "stale cached value before invalidation");
            Equal("first", stale.Tag, "stale cached tag before invalidation");

            OreoTypeExtensionRegistry.InvalidateAll();
            Equal(epoch0 + 1, OreoTypeExtensionRegistry.Epoch, "InvalidateAll bumps Epoch by one");
            var descriptorAfter = OreoTypeExtensionRegistry.Describe<MyTechnoTypeExt>();
            Assert(descriptorAfter != null, "descriptor remains registered after InvalidateAll");
            Assert(ReferenceEquals(descriptorBefore, descriptorAfter), "descriptor object is retained across InvalidateAll");
            Equal(9, descriptorAfter!.Keys.Count, "descriptor keys retained across InvalidateAll");
            Equal(11, first.AuraRange, "old immutable instance keeps its values");
            Equal("first", first.Tag, "old immutable instance tag unchanged");

            var fresh = _ctx.TypeExt<MyTechnoTypeExt>(ObjectCategory.Techno, hash);
            Assert(!ReferenceEquals(first, fresh), "InvalidateAll drops cached instance, next read re-parses");
            Equal(77, fresh.AuraRange, "AuraRange re-read from current rules");
            Equal(true, fresh.Enabled, "Enabled re-read from current rules");
            Equal("second", fresh.Tag, "Tag re-read from current rules");
            Equal(AuraMode.Support, fresh.Mode, "Mode re-read from current rules");
            var advancedFresh = _ctx.TypeExt<ProbeAdvancedExt>(ObjectCategory.Techno, advancedHash);
            Assert(!ReferenceEquals(advancedFirst, advancedFresh), "advanced extension cache invalidated too");
            Equal(AuraFlags.Heavy, advancedFresh.Flags, "Flags re-read from current rules");
            Equal("9", JoinInts(advancedFresh.Levels), "Levels re-read from current rules");
            Equal<uint?>(7, advancedFresh.OptionalU, "OptionalU re-read from current rules");
            Equal<int?>(5, advancedFresh.Optional, "unchanged Optional still parsed");

            var readsBeforeCached = _callCount;
            Assert(ReferenceEquals(fresh, _ctx.TypeExt<MyTechnoTypeExt>(ObjectCategory.Techno, hash)), "refreshed instance cached");
            Equal(readsBeforeCached, _callCount, "refreshed cache hit performs no host callback");

            OreoTypeExtensionRegistry.InvalidateAll();
            Equal(epoch0 + 2, OreoTypeExtensionRegistry.Epoch, "second InvalidateAll bumps Epoch again");
            var third = _ctx.TypeExt<MyTechnoTypeExt>(ObjectCategory.Techno, hash);
            Assert(!ReferenceEquals(fresh, third), "second invalidation re-reads again");
            Equal(77, third.AuraRange, "third instance reads the same current value");
        });

        Check("scenario epoch revalidates raw values and preserves identity when rules are unchanged", () =>
        {
            var hash = Hash("SCENARIO-PRESERVE");
            Set(hash, "AuraRange", "21");
            Set(hash, "Enabled", "no");
            Set(hash, "Tag", "stable");
            var baseScenario = OreoTypeExtensionRegistry.ScenarioEpoch;
            var baseManaged = OreoTypeExtensionRegistry.Epoch;
            var first = _ctx.TypeExt<MyTechnoTypeExt>(ObjectCategory.Techno, hash);
            Equal(21, first.AuraRange, "initial AuraRange");
            Equal(false, first.Enabled, "initial Enabled");
            Equal("stable", first.Tag, "initial Tag");

            // Same-match snapshot/load adoption advances the epoch without
            // changing rules: the next read must revalidate every raw key from
            // the Host and then return the identical immutable instance.
            var before = _callCount;
            OreoTypeExtensionRegistry.OnScenarioEpoch(baseScenario + 1);
            Equal(baseScenario + 1, OreoTypeExtensionRegistry.ScenarioEpoch, "scenario epoch advanced");
            Equal(baseManaged + 1, OreoTypeExtensionRegistry.Epoch, "managed epoch advanced once");
            var again = _ctx.TypeExt<MyTechnoTypeExt>(ObjectCategory.Techno, hash);
            Assert(ReferenceEquals(first, again), "identical raw values across an epoch boundary preserve the cached instance");
            Equal(12, _callCount - before, "revalidation reads all nine keys (three present x2 + six missing x1)");
            before = _callCount;
            Assert(ReferenceEquals(first, _ctx.TypeExt<MyTechnoTypeExt>(ObjectCategory.Techno, hash)), "re-tagged instance is cached for the new epoch");
            Equal(0, _callCount - before, "same-epoch cache hit performs no host callback");

            // Changed raw values on a newer epoch replace the stale instance.
            Set(hash, "Tag", "changed");
            before = _callCount;
            OreoTypeExtensionRegistry.OnScenarioEpoch(baseScenario + 2);
            var third = _ctx.TypeExt<MyTechnoTypeExt>(ObjectCategory.Techno, hash);
            Assert(!ReferenceEquals(first, third), "changed raw value replaces the stale instance");
            Equal(21, third.AuraRange, "unchanged AuraRange re-parsed");
            Equal("changed", third.Tag, "changed Tag re-parsed");
            Equal(12, _callCount - before, "changed revalidation still reads all nine keys");

            // An invalid value after an epoch boundary throws, drops the stale
            // entry and is never cached: fixing the value recovers in the same epoch.
            Set(hash, "AuraRange", "999");
            OreoTypeExtensionRegistry.OnScenarioEpoch(baseScenario + 3);
            var ex = Throws<OreoTypeExtensionException>(
                () => _ctx.TypeExt<MyTechnoTypeExt>(ObjectCategory.Techno, hash),
                "invalid changed value after epoch boundary");
            Equal("value 999 is outside the allowed range [0, 100] (inclusive)", ex.Reason, "range reason after epoch");
            Set(hash, "AuraRange", "22");
            var fixedCfg = _ctx.TypeExt<MyTechnoTypeExt>(ObjectCategory.Techno, hash);
            Assert(!ReferenceEquals(third, fixedCfg), "fixed value after failed revalidation creates a new instance");
            Equal(22, fixedCfg.AuraRange, "fixed AuraRange");
            Equal("changed", fixedCfg.Tag, "Tag retained");
        });

        Check("scenario epoch reset invalidates caches monotonically, keeps descriptors and ignores zero/stale epochs", () =>
        {
            var hash = Hash("SCENARIO-EPOCH");
            var advancedHash = Hash("SCENARIO-EPOCH-ADVANCED");
            Set(hash, "AuraRange", "15");
            Set(hash, "Tag", "epoch-one");
            Set(advancedHash, "Flags", "ground");
            Set(advancedHash, "Optional", "3");
            var managedBefore = OreoTypeExtensionRegistry.Epoch;
            var scenarioBefore = OreoTypeExtensionRegistry.ScenarioEpoch;
            var first = _ctx.TypeExt<MyTechnoTypeExt>(ObjectCategory.Techno, hash);
            var advancedFirst = _ctx.TypeExt<ProbeAdvancedExt>(ObjectCategory.Techno, advancedHash);
            Equal(15, first.AuraRange, "first epoch AuraRange");
            Equal("epoch-one", first.Tag, "first epoch Tag");
            Equal<int?>(3, advancedFirst.Optional, "first epoch Optional");

            // Epoch 0 and epochs not greater than the last announced one are no-ops.
            OreoTypeExtensionRegistry.OnScenarioEpoch(0);
            Equal(scenarioBefore, OreoTypeExtensionRegistry.ScenarioEpoch, "epoch 0 does not change ScenarioEpoch");
            Equal(managedBefore, OreoTypeExtensionRegistry.Epoch, "epoch 0 does not bump managed epoch");
            Assert(ReferenceEquals(first, _ctx.TypeExt<MyTechnoTypeExt>(ObjectCategory.Techno, hash)), "epoch 0 keeps the cache");

            var nextScenario = scenarioBefore + 1;
            Set(hash, "AuraRange", "28");
            Set(hash, "Tag", "epoch-two");
            Set(advancedHash, "Flags", "air|naval");
            Set(advancedHash, "Optional", "8");
            OreoTypeExtensionRegistry.OnScenarioEpoch(nextScenario);
            Equal(nextScenario, OreoTypeExtensionRegistry.ScenarioEpoch, "new scenario epoch recorded");
            Equal(managedBefore + 1, OreoTypeExtensionRegistry.Epoch, "scenario reset bumps managed epoch once");
            Assert(OreoTypeExtensionRegistry.Describe<MyTechnoTypeExt>() != null, "descriptor survives scenario reset");
            Equal(9, OreoTypeExtensionRegistry.Describe<MyTechnoTypeExt>()!.Keys.Count, "descriptor keys survive scenario reset");
            Equal(15, first.AuraRange, "old instance untouched by scenario reset");
            var second = _ctx.TypeExt<MyTechnoTypeExt>(ObjectCategory.Techno, hash);
            Assert(!ReferenceEquals(first, second), "new scenario re-reads and creates a new instance");
            Equal(28, second.AuraRange, "AuraRange re-read for new scenario");
            Equal("epoch-two", second.Tag, "Tag re-read for new scenario");
            var advancedSecond = _ctx.TypeExt<ProbeAdvancedExt>(ObjectCategory.Techno, advancedHash);
            Assert(!ReferenceEquals(advancedFirst, advancedSecond), "advanced extension cache re-read for new scenario");
            Equal(AuraFlags.Air | AuraFlags.Naval, advancedSecond.Flags, "Flags re-read for new scenario");
            Equal<int?>(8, advancedSecond.Optional, "Optional re-read for new scenario");

            // Equal or older non-zero epochs are ignored and keep the cache,
            // even if the underlying rules changed after the last reset.
            Set(hash, "AuraRange", "99");
            OreoTypeExtensionRegistry.OnScenarioEpoch(nextScenario);
            Equal(managedBefore + 1, OreoTypeExtensionRegistry.Epoch, "equal epoch is a no-op");
            Assert(ReferenceEquals(second, _ctx.TypeExt<MyTechnoTypeExt>(ObjectCategory.Techno, hash)), "equal epoch keeps cache");
            OreoTypeExtensionRegistry.OnScenarioEpoch(nextScenario - 1);
            Equal(managedBefore + 1, OreoTypeExtensionRegistry.Epoch, "older epoch is a no-op");
            Assert(ReferenceEquals(second, _ctx.TypeExt<MyTechnoTypeExt>(ObjectCategory.Techno, hash)), "older epoch keeps cache");
            Equal(nextScenario, OreoTypeExtensionRegistry.ScenarioEpoch, "stale epoch does not move ScenarioEpoch backwards");

            // A newer epoch invalidates again.
            OreoTypeExtensionRegistry.OnScenarioEpoch(nextScenario + 1);
            Equal(nextScenario + 1, OreoTypeExtensionRegistry.ScenarioEpoch, "next scenario epoch recorded");
            Equal(managedBefore + 2, OreoTypeExtensionRegistry.Epoch, "newer scenario bumps managed epoch once");
            var third = _ctx.TypeExt<MyTechnoTypeExt>(ObjectCategory.Techno, hash);
            Assert(!ReferenceEquals(second, third), "newer scenario re-reads again");
            Equal(99, third.AuraRange, "newer scenario reads the current value");
        });

        // ------------------------------------------------------------------
        // Round 64: QA F4 array-literal default bounds/canonical items and
        // explicit lazy revalidation (RevalidateAll) / per-type rules change.
        // ------------------------------------------------------------------

        Check("array-literal defaults enforce the 64-item bound and canonical trimmed string items", () =>
        {
            var hash = Hash("LITERAL-DEFAULTS");
            var cfg = _ctx.TypeExt<ProbeLiteralDefaultsExt>(ObjectCategory.Techno, hash);
            Equal(64, cfg.ConstMaxInts.Length, "ConstMaxInts 64-item literal default length");
            Equal(string.Join(",", Enumerable.Range(1, 64)), JoinInts(cfg.ConstMaxInts), "ConstMaxInts literal values");
            Equal(64, cfg.ConstMaxTags.Length, "ConstMaxTags 64-item literal default length");
            Equal(string.Join("|", Enumerable.Range(1, 64).Select(i => "t" + i.ToString("00"))), JoinStrings(cfg.ConstMaxTags), "ConstMaxTags literal values");
            Equal(64, cfg.RawMaxTags.Length, "RawMaxTags raw-string default length");
            Equal(JoinStrings(cfg.ConstMaxTags), JoinStrings(cfg.RawMaxTags), "64-item literal and raw-string defaults are identical");
            Equal("red blue|Δ|MiXeD", JoinStrings(cfg.ConstMixedTags), "ConstMixedTags keeps internal spaces, UTF-8 and case");
            Equal(JoinStrings(cfg.ConstMixedTags), JoinStrings(cfg.RawMixedTags), "mixed literal default equals raw-string default after trimming");
            Equal("solo", JoinStrings(cfg.ConstSingleTag), "ConstSingleTag single-item literal default");
            Equal(0, cfg.ConstEmptyTags.Length, "ConstEmptyTags empty literal default");
            var descriptor = OreoTypeExtensionRegistry.Describe<ProbeLiteralDefaultsExt>();
            Assert(descriptor != null, "literal-defaults descriptor registered");
            Equal(7, descriptor!.Keys.Count, "literal-defaults descriptor key count");

            // Literal defaults are emitted as fresh arrays per instance: mutating
            // one instance's arrays must not corrupt later instances or defaults.
            cfg.ConstMaxInts[0] = 999;
            cfg.ConstMaxTags[0] = "mutated";
            cfg.ConstMixedTags[0] = "mutated";
            var second = _ctx.TypeExt<ProbeLiteralDefaultsExt>(ObjectCategory.Techno, Hash("LITERAL-DEFAULTS-2"));
            Assert(!ReferenceEquals(cfg, second), "distinct hashes get distinct literal-default instances");
            Equal(1, second.ConstMaxInts[0], "later instance still gets pristine 64-item int literal default");
            Equal("t01", second.ConstMaxTags[0], "later instance still gets pristine 64-item string literal default");
            Equal("red blue", second.ConstMixedTags[0], "later instance still gets pristine mixed literal default");
            Equal(64, second.RawMaxTags.Length, "later instance still gets pristine 64-item raw-string default");

            // Authored values still override the literal defaults (trimming
            // applies to authored text, not to the already-canonical default).
            var authored = Hash("LITERAL-DEFAULTS-AUTHORED");
            Set(authored, "ConstMaxInts", " 5 , 6 ");
            Set(authored, "ConstMaxTags", " x , y ");
            Set(authored, "ConstMixedTags", " alpha , beta gamma ");
            var over = _ctx.TypeExt<ProbeLiteralDefaultsExt>(ObjectCategory.Techno, authored);
            Equal("5,6", JoinInts(over.ConstMaxInts), "authored value overrides 64-item int literal default");
            Equal("x|y", JoinStrings(over.ConstMaxTags), "authored value overrides 64-item string literal default");
            Equal("alpha|beta gamma", JoinStrings(over.ConstMixedTags), "authored value overrides mixed literal default");
        });

        Check("explicit RevalidateAll re-reads raw values lazily and preserves identity when unchanged", () =>
        {
            var hash = Hash("REVALIDATE-EXPLICIT");
            Set(hash, "AuraRange", "31");
            Set(hash, "Enabled", "no");
            Set(hash, "Tag", "reval-one");
            var scenarioBefore = OreoTypeExtensionRegistry.ScenarioEpoch;
            var managedBefore = OreoTypeExtensionRegistry.Epoch;
            var descriptorBefore = OreoTypeExtensionRegistry.Describe<MyTechnoTypeExt>();
            var first = _ctx.TypeExt<MyTechnoTypeExt>(ObjectCategory.Techno, hash);
            Equal(31, first.AuraRange, "initial AuraRange");
            Equal("reval-one", first.Tag, "initial Tag");

            // Explicit revalidation with an identical raw transcript: the next
            // read re-reads every key from the Host but returns the same instance.
            var before = _callCount;
            OreoTypeExtensionRegistry.RevalidateAll();
            Equal(managedBefore + 1, OreoTypeExtensionRegistry.Epoch, "RevalidateAll bumps managed Epoch once");
            Equal(scenarioBefore, OreoTypeExtensionRegistry.ScenarioEpoch, "RevalidateAll does not move ScenarioEpoch");
            Assert(ReferenceEquals(descriptorBefore, OreoTypeExtensionRegistry.Describe<MyTechnoTypeExt>()), "descriptor retained across RevalidateAll");
            var again = _ctx.TypeExt<MyTechnoTypeExt>(ObjectCategory.Techno, hash);
            Assert(ReferenceEquals(first, again), "identical raw values across RevalidateAll preserve the cached instance");
            Equal(12, _callCount - before, "RevalidateAll revalidation reads all nine keys (three present x2 + six missing x1)");
            before = _callCount;
            Assert(ReferenceEquals(first, _ctx.TypeExt<MyTechnoTypeExt>(ObjectCategory.Techno, hash)), "revalidated instance is cached for the current generation");
            Equal(0, _callCount - before, "cache hit after RevalidateAll performs no host callback");

            // Changed raw values on the next explicit revalidation replace the instance.
            Set(hash, "Tag", "reval-two");
            before = _callCount;
            OreoTypeExtensionRegistry.RevalidateAll();
            Equal(managedBefore + 2, OreoTypeExtensionRegistry.Epoch, "second RevalidateAll bumps managed Epoch once");
            var changed = _ctx.TypeExt<MyTechnoTypeExt>(ObjectCategory.Techno, hash);
            Assert(!ReferenceEquals(first, changed), "changed raw value replaces the instance on RevalidateAll");
            Equal(31, changed.AuraRange, "unchanged AuraRange re-parsed");
            Equal("reval-two", changed.Tag, "changed Tag re-parsed");
            Equal(12, _callCount - before, "changed revalidation still reads all nine keys");
            Equal("reval-one", first.Tag, "old instance keeps its values after RevalidateAll");

            // Repeated RevalidateAll calls before a read coalesce into one re-read.
            before = _callCount;
            OreoTypeExtensionRegistry.RevalidateAll();
            OreoTypeExtensionRegistry.RevalidateAll();
            Equal(managedBefore + 4, OreoTypeExtensionRegistry.Epoch, "each RevalidateAll call bumps managed Epoch");
            var coalesced = _ctx.TypeExt<MyTechnoTypeExt>(ObjectCategory.Techno, hash);
            Assert(ReferenceEquals(changed, coalesced), "coalesced revalidations with unchanged raw values keep identity");
            Equal(12, _callCount - before, "two pending RevalidateAll generations cause one re-read");

            // A parse failure after RevalidateAll drops the stale entry and is not
            // cached; fixing the value recovers in the same generation.
            Set(hash, "AuraRange", "999");
            OreoTypeExtensionRegistry.RevalidateAll();
            var ex = Throws<OreoTypeExtensionException>(
                () => _ctx.TypeExt<MyTechnoTypeExt>(ObjectCategory.Techno, hash),
                "invalid changed value after RevalidateAll");
            Equal("value 999 is outside the allowed range [0, 100] (inclusive)", ex.Reason, "range reason after RevalidateAll");
            Set(hash, "AuraRange", "32");
            var fixedCfg = _ctx.TypeExt<MyTechnoTypeExt>(ObjectCategory.Techno, hash);
            Assert(!ReferenceEquals(changed, fixedCfg), "fixed value after failed RevalidateAll creates a new instance");
            Equal(32, fixedCfg.AuraRange, "fixed AuraRange");
            Equal("reval-two", fixedCfg.Tag, "Tag retained after recovery");
        });

        Check("rules-change revalidation is per type: only types whose raw transcript changed are rebuilt", () =>
        {
            var keepHash = Hash("RULES-KEEP");
            var changeHash = Hash("RULES-CHANGE");
            Set(keepHash, "AuraRange", "41");
            Set(keepHash, "Tag", "keep");
            Set(changeHash, "Flags", "ground");
            Set(changeHash, "Levels", "1,2");
            var epochBefore = OreoTypeExtensionRegistry.ScenarioEpoch;
            var keep = _ctx.TypeExt<MyTechnoTypeExt>(ObjectCategory.Techno, keepHash);
            var change = _ctx.TypeExt<ProbeAdvancedExt>(ObjectCategory.Techno, changeHash);
            Equal(AuraFlags.Ground, change.Flags, "initial advanced Flags");
            Equal("1,2", JoinInts(change.Levels), "initial advanced Levels");

            // New scenario epoch (fresh match) with changed rules for one type
            // only: the unchanged type keeps its instance after re-reading, the
            // changed type gets a new instance with the new rules.
            Set(changeHash, "Flags", "heavy");
            Set(changeHash, "Levels", "7");
            var before = _callCount;
            OreoTypeExtensionRegistry.OnScenarioEpoch(epochBefore + 1);
            var keepAfterEpoch = _ctx.TypeExt<MyTechnoTypeExt>(ObjectCategory.Techno, keepHash);
            Assert(ReferenceEquals(keep, keepAfterEpoch), "unchanged type keeps instance across fresh rules epoch");
            Equal(11, _callCount - before, "unchanged type still re-reads all nine raw keys once (two present x2 + seven missing x1)");
            var changeAfterEpoch = _ctx.TypeExt<ProbeAdvancedExt>(ObjectCategory.Techno, changeHash);
            Assert(!ReferenceEquals(change, changeAfterEpoch), "changed type gets a new instance on fresh rules epoch");
            Equal(AuraFlags.Heavy, changeAfterEpoch.Flags, "changed Flags re-read for new rules");
            Equal("7", JoinInts(changeAfterEpoch.Levels), "changed Levels re-read for new rules");
            Equal(AuraFlags.Ground, change.Flags, "old advanced instance keeps its values");
            Assert(_callCount - before > 12, "changed type re-read its raw keys too");

            // Explicit RevalidateAll is also per type: a changed type is rebuilt,
            // an unchanged type keeps identity even when read after the changed one.
            Set(keepHash, "AuraRange", "42");
            var epochNow = OreoTypeExtensionRegistry.Epoch;
            OreoTypeExtensionRegistry.RevalidateAll();
            Equal(epochNow + 1, OreoTypeExtensionRegistry.Epoch, "RevalidateAll bumps managed Epoch");
            var changeAfterRevalidate = _ctx.TypeExt<ProbeAdvancedExt>(ObjectCategory.Techno, changeHash);
            Assert(ReferenceEquals(changeAfterEpoch, changeAfterRevalidate), "unchanged type keeps identity across RevalidateAll");
            var keepAfterRevalidate = _ctx.TypeExt<MyTechnoTypeExt>(ObjectCategory.Techno, keepHash);
            Assert(!ReferenceEquals(keep, keepAfterRevalidate), "changed type is rebuilt after RevalidateAll");
            Equal(42, keepAfterRevalidate.AuraRange, "changed AuraRange visible after RevalidateAll");
            Equal("keep", keepAfterRevalidate.Tag, "unchanged Tag retained");

            // A parse failure in one type after RevalidateAll does not poison
            // another type's cached identity; fixing the bad value recovers.
            Set(changeHash, "Flags", "plasma");
            OreoTypeExtensionRegistry.RevalidateAll();
            var ex = Throws<OreoTypeExtensionException>(
                () => _ctx.TypeExt<ProbeAdvancedExt>(ObjectCategory.Techno, changeHash),
                "invalid Flags after RevalidateAll");
            Equal("expected one or more defined AuraFlags flag names separated by ',' or '|' (case-insensitive; 'plasma' is not a defined AuraFlags member)", ex.Reason, "flags reason after RevalidateAll");
            var keepDuringFailure = _ctx.TypeExt<MyTechnoTypeExt>(ObjectCategory.Techno, keepHash);
            Assert(ReferenceEquals(keepAfterRevalidate, keepDuringFailure), "unrelated type keeps identity while another type fails revalidation");
            Set(changeHash, "Flags", "air");
            var recovered = _ctx.TypeExt<ProbeAdvancedExt>(ObjectCategory.Techno, changeHash);
            Assert(!ReferenceEquals(changeAfterRevalidate, recovered), "fixed type after failed revalidation creates a new instance");
            Equal(AuraFlags.Air, recovered.Flags, "fixed Flags re-read");
            Equal("7", JoinInts(recovered.Levels), "unchanged Levels retained after recovery");
            Assert(OreoTypeExtensionRegistry.Describe<MyTechnoTypeExt>() != null && OreoTypeExtensionRegistry.Describe<ProbeAdvancedExt>() != null, "descriptors retained across per-type revalidation");
        });

        Check("Clear drops descriptors and caches; re-register re-reads from the current host", () =>
        {
            var hash = Hash("AFTER-CLEAR");
            Set(hash, "AuraRange", "33");
            var epoch = OreoTypeExtensionRegistry.Epoch;
            var before = _ctx.TypeExt<MyTechnoTypeExt>(ObjectCategory.Techno, hash);
            Equal(33, before.AuraRange, "pre-Clear value");
            OreoTypeExtensionRegistry.Clear();
            Equal(epoch + 1, OreoTypeExtensionRegistry.Epoch, "Clear bumps Epoch");
            Assert(OreoTypeExtensionRegistry.Describe<MyTechnoTypeExt>() == null, "Clear drops descriptor");
            var ex = Throws<InvalidOperationException>(
                () => _ctx.TypeExt<MyTechnoTypeExt>(ObjectCategory.Techno, hash),
                "unregistered after Clear");
            Assert(ex.Message.Contains("is not registered", StringComparison.Ordinal), "unregistered message after Clear: " + ex.Message);
            OreoTypeExtensionRegistry.Register<MyTechnoTypeExt>(
                ObjectCategory.Techno, "TypedIniDemo.MyTechnoTypeExt", "1.0.0", 1,
                new[] { "AuraCooldown", "AuraMask", "AuraMode", "AuraRange", "AuraScale", "AuraSeed", "AuraWeight", "Enabled", "Tag" });
            Equal(epoch + 1, OreoTypeExtensionRegistry.Epoch, "Register itself does not bump Epoch");
            Set(hash, "AuraRange", "44");
            var after = _ctx.TypeExt<MyTechnoTypeExt>(ObjectCategory.Techno, hash);
            Assert(!ReferenceEquals(before, after), "re-register re-reads a new instance");
            Equal(44, after.AuraRange, "re-register reads the current host value");
        });

        Console.WriteLine($"typed ini probe: {_passed} passed, {_failed} failed");
        if (_failed == 0)
            Console.WriteLine("TYPED INI PROBE OK");
        return _failed == 0 ? 0 : 1;
    }
}

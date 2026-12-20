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
        OreoTypeExtensionRegistry.Register<MyTechnoTypeExt>(
            ObjectCategory.Techno, "TypedIniDemo.MyTechnoTypeExt", "1.0.0", 1,
            new[] { "AuraCooldown", "AuraMask", "AuraMode", "AuraRange", "AuraScale", "AuraSeed", "AuraWeight", "Enabled", "Tag" });
        OreoTypeExtensionRegistry.Register<ProbeDefaultsExt>(
            ObjectCategory.Techno, "TypedIniProbe.ProbeDefaultsExt", "1.0.0", 1,
            new[] { "B", "D", "E", "F", "FieldValue", "I", "L", "S", "U", "UL" });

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

        Console.WriteLine($"typed ini probe: {_passed} passed, {_failed} failed");
        if (_failed == 0)
            Console.WriteLine("TYPED INI PROBE OK");
        return _failed == 0 ? 0 : 1;
    }
}

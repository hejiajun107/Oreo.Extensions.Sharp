using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Oreo.Extensions;

namespace Oreo.CoreClrHost;

/// <summary>
/// CoreCLR managed host prototype. Loads a managed pack assembly through the
/// generated OreoManagedEntry facade, so dispatch, hook binding filters,
/// component lifecycle and OEX1 state all share the NativeAOT runtime logic.
/// </summary>
internal static unsafe class Program
{
    private const int StateCapacity = 1 << 20;
    private static long _frame;
    private static long _fakeHealth = 123;
    private static long _fakeAmmo = 30;
    private static long _fakeMission = 2;
    // Stored rank code (0/1/2); host_get exposes the engine's raw 0/100/200
    // form, matching the real host contract used by TypedApi.Techno.Rank.
    private static long _fakeRank = 0;
    private static long _fakeOwner = 140737488355329L;
    private static IntPtr _stateBuffer;
    private static int _stateLength;

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static int FrameCallback(IntPtr ctx) => (int)_frame;

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static int RandomCallback(IntPtr ctx, int lo, int hi) => lo;

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static void LogCallback(IntPtr ctx, int level, byte* data, uint len)
    {
        var message = Encoding.UTF8.GetString(data, (int)len);
        Console.WriteLine($"[coreclr log level={level}] {message}");
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static int GetCallback(IntPtr ctx, ulong subject, int property, long* value)
    {
        if (value == null) return 1;
        if (subject != 42) return 1;
        long result = property switch
        {
            0 => 281474976710657L,
            1 => _fakeOwner,
            2 => 3,
            3 => _fakeHealth,
            4 => 500,
            5 => 40,
            6 => 1000,
            7 => 2000,
            8 => 300,
            9 => 3,
            12 => _fakeMission,
            13 => 42,
            14 => _fakeRank * 100,
            16 => _fakeAmmo,
            25 => 1,
            _ => 0,
        };
        if (property is 0 or 1 or 2 or 3 or 4 or 5 or 6 or 7 or 8 or 9 or 12 or 13 or 14 or 16 or 25)
        {
            *value = result;
            return 0;
        }
        return 1;
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static int SetCallback(IntPtr ctx, ulong subject, int property, long value)
    {
        if (subject != 42) return 1;
        if (property == 3)
        {
            _fakeHealth = value;
            return 0;
        }
        if (property == 16)
        {
            _fakeAmmo = value;
            return 0;
        }
        if (property == 5)
        {
            _fakeHealth = value * 500 / 100;
            return 0;
        }
        if (property == 12)
        {
            _fakeMission = value;
            return 0;
        }
        if (property == 14)
        {
            _fakeRank = value;
            return 0;
        }
        if (property == 1)
        {
            _fakeOwner = value;
            return 0;
        }
        return 1;
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static int ActionCallback(IntPtr ctx, int action, ulong target, long value, long* result)
    {
        if (target == 42 && action == 1007)
        {
            _fakeHealth += value;
            if (result != null) *result = _fakeHealth;
            return 0;
        }
        if (action == 1015 && (target & (1UL << 47)) != 0)
        {
            if (result != null) *result = 5000 + value;
            return 0;
        }
        if (action == 1009 && target == 42)
        {
            if (result != null) *result = value;
            return 0;
        }
        if (action == 1004 && target == 42)
        {
            if (result != null) *result = 1;
            return 0;
        }
        if ((action == 1005 || action == 1006) && target == 42)
        {
            if (result != null) *result = 1;
            return 0;
        }
        if (action == 1010 && target == 42)
        {
            if (result != null) *result = 1;
            return 0;
        }
        if (action == 1026 && target == 0x0002_0000_000A_000AL)
        {
            if (result != null) *result = 1;
            return 0;
        }
        if (action == 1035 && target == 42)
        {
            if (result != null) *result = 1;
            return 0;
        }
        if (action == 1000 && target == 42)
        {
            if (result != null) *result = 1;
            return 0;
        }
        if (action == 1002 && target == 0x0002_0000_000A_000AL)
        {
            if (result != null) *result = 1;
            return 0;
        }
        if (action == 1003 && target == 42)
        {
            if (result != null) *result = 1;
            return 0;
        }
        if (action == 1001 && target == 0x0000_8000_0000_0000L)
        {
            if (result != null) *result = 1;
            return 0;
        }
        if (action == 1008 && target == 0x0002_0000_000A_000AL)
        {
            if (result != null) *result = 1;
            return 0;
        }
        if (action == 1024)
        {
            if (result != null) *result = 1;
            return 0;
        }
        if (action == 1022 && target == 42)
        {
            if (result != null) *result = 1;
            return 0;
        }
        if (action == 1016 && target == 0x0000_8000_0000_0000L)
        {
            if (result != null) *result = 1;
            return 0;
        }
        if (action == 1017 && target == 42)
        {
            if (result != null) *result = 1;
            return 0;
        }
        if (action == 1034)
        {
            if (result != null) *result = value;
            return 0;
        }
        return 1;
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static int ModifyCallback(IntPtr ctx, ulong subject, int property, int op,
        long value, int frames, ulong source, int group, long* result)
    {
        if (subject != 42 || property < 38 || property > 43 || op < 0 || op > 2)
            return 3;
        if (result != null) *result = 77;
        return 0;
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static int StateWrite(IntPtr ctx, byte* data, nuint len)
    {
        if (len > (nuint)StateCapacity) return 3;
        if (len > 0)
            Buffer.MemoryCopy(data, (void*)_stateBuffer, StateCapacity, (long)len);
        _stateLength = (int)len;
        return 0;
    }

    private static int Main(string[] args)
    {
        if (args.Length == 0)
        {
            Console.Error.WriteLine("usage: Oreo.CoreClrHost <managed-pack.dll> [...]");
            return 2;
        }
        _stateBuffer = Marshal.AllocHGlobal(StateCapacity);
        try
        {
            RunUiPrototype();
            var requests = new List<PackRequest>();
            if (args[0] == "--manifest")
            {
                if (args.Length < 2)
                {
                    Console.Error.WriteLine("--manifest requires a path");
                    return 2;
                }
                try
                {
                    requests.Add(LoadManifest(args[1]));
                }
                catch (Exception error)
                {
                    Console.Error.WriteLine($"manifest error: {error.Message}");
                    return 2;
                }
            }
            else
            {
                foreach (var path in args)
                    requests.Add(new PackRequest(Path.GetFullPath(path), null, new List<ManifestComponent>()));
            }
            var ok = true;
            foreach (var request in requests)
                ok &= RunPack(request);
            Console.WriteLine(ok ? "CORECLR PROBES PASSED" : "CORECLR PROBES FAILED");
            return ok ? 0 : 1;
        }
        finally
        {
            Marshal.FreeHGlobal(_stateBuffer);
            _stateBuffer = IntPtr.Zero;
        }
    }

    private static MethodInfo Method(Type type, string name) =>
        type.GetMethod(name, BindingFlags.Public | BindingFlags.Static)
        ?? throw new MissingMethodException(type.FullName, name);

    private static int CallInt(MethodInfo method, params object[] args) =>
        (int)method.Invoke(null, args)!;

    private static int Dispatch(MethodInfo dispatch, uint hookId, void* payload, uint payloadSize, void* result, uint resultCap)
    {
        var call = new OreoHookCall
        {
            HookId = hookId,
            PayloadSize = payloadSize,
            ResultCap = resultCap,
            Payload = payload,
            Result = result,
        };
        return CallInt(dispatch, (long)&call);
    }

    private sealed record ManifestComponent(string Id, string Version, int Schema);

    private sealed record PackRequest(string Path, string? Sha256, List<ManifestComponent> Components);

    private static PackRequest LoadManifest(string manifestPath)
    {
        var fullManifest = Path.GetFullPath(manifestPath);
        using var document = JsonDocument.Parse(File.ReadAllText(fullManifest));
        var root = document.RootElement;
        if (!root.TryGetProperty("runtimes", out var runtimes) || runtimes.ValueKind != JsonValueKind.Object)
            throw new InvalidDataException("manifest runtimes must be an object");
        if (!runtimes.TryGetProperty("coreclr", out var entry))
            throw new InvalidDataException("manifest has no coreclr runtime entry");
        if (!entry.TryGetProperty("path", out var pathElement) || pathElement.GetString() is not { Length: > 0 } relative)
            throw new InvalidDataException("coreclr runtime has no path");
        var baseDir = Path.GetDirectoryName(fullManifest) ?? ".";
        var path = Path.GetFullPath(Path.Combine(baseDir, relative));
        string? sha256 = entry.TryGetProperty("sha256", out var shaElement) ? shaElement.GetString() : null;
        var components = new List<ManifestComponent>();
        if (root.TryGetProperty("components", out var componentsElement) && componentsElement.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in componentsElement.EnumerateArray())
            {
                var id = item.TryGetProperty("id", out var idElement) ? idElement.GetString() ?? "" : "";
                var version = item.TryGetProperty("version", out var versionElement) ? versionElement.GetString() ?? "" : "";
                var schema = item.TryGetProperty("schema", out var schemaElement) && schemaElement.TryGetInt32(out var value) ? value : 0;
                components.Add(new ManifestComponent(id, version, schema));
            }
        }
        return new PackRequest(path, sha256, components);
    }

    private static bool RunPack(PackRequest request)
    {
        var path = request.Path;
        Console.WriteLine($"== loading {path} ==");
        if (!string.IsNullOrWhiteSpace(request.Sha256))
        {
            var expected = request.Sha256.Trim().ToLowerInvariant();
            var actual = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path))).ToLowerInvariant();
            if (actual != expected)
            {
                Console.WriteLine($"manifest sha256 mismatch: expected={expected} actual={actual}");
                return false;
            }
            Console.WriteLine($"manifest sha256 verified: {actual}");
        }
        var assembly = Assembly.LoadFrom(path);
        var entryType = assembly.GetType("Oreo.Extensions.Generated.OreoManagedEntry", throwOnError: true)!;
        var describe = Method(entryType, "Describe");
        var initialize = Method(entryType, "Initialize");
        var shutdown = Method(entryType, "Shutdown");
        var dispatch = Method(entryType, "Dispatch");
        var saveState = Method(entryType, "SaveState");
        var loadState = Method(entryType, "LoadState");
        var acceptsSubject = Method(entryType, "AcceptsSubject");

        var host = new OreoHostApi
        {
            AbiVersion = (1u << 16) | 0u,
            StructSize = (uint)sizeof(OreoHostApi),
            Capabilities = 0,
            Ctx = IntPtr.Zero,
            Frame = &FrameCallback,
            Random = &RandomCallback,
            Log = &LogCallback,
            Get = &GetCallback,
            Set = &SetCallback,
            Action = &ActionCallback,
            Modify = &ModifyCallback,
        };
        var init = CallInt(initialize, (long)&host, 0L, 0L);
        Console.WriteLine($"initialize -> {init}");
        if (init != 0) return false;

        var descriptor = (OreoRuntimeDescriptor*)(long)describe.Invoke(null, null)!;
        Console.WriteLine(
            $"runtime={Marshal.PtrToStringUTF8(descriptor->RuntimeId)} version={Marshal.PtrToStringUTF8(descriptor->RuntimeVersion)} " +
            $"abi={descriptor->AbiMajor}.{descriptor->AbiMinor} backend={descriptor->BackendKind} components={descriptor->ComponentCount}");
        var hasShield = false;
        var hasProjectile = false;
        var components = (OreoComponentInfo*)descriptor->Components;
        for (var i = 0; i < descriptor->ComponentCount; i++)
        {
            var id = Marshal.PtrToStringUTF8(components[i].Id) ?? "";
            var version = Marshal.PtrToStringUTF8(components[i].Version) ?? "";
            Console.WriteLine($"  component id={id} version={version} schema={components[i].Schema} flags=0x{components[i].Flags:x}");
            hasShield |= id == "demo.damage.shield";
            hasProjectile |= id == "demo.projectile.behavior";
        }
        if (!hasShield || !hasProjectile) return Fail("component set");
        if (request.Components.Count > 0)
        {
            var declared = request.Components
                .Select(component => (component.Id, component.Version, component.Schema))
                .OrderBy(component => component.Id)
                .ThenBy(component => component.Version)
                .ToList();
            var actualComponents = new List<(string Id, string Version, int Schema)>();
            for (var i = 0; i < descriptor->ComponentCount; i++)
                actualComponents.Add((
                    Marshal.PtrToStringUTF8(components[i].Id) ?? "",
                    Marshal.PtrToStringUTF8(components[i].Version) ?? "",
                    (int)components[i].Schema));
            actualComponents.Sort();
            var matches = declared.Count == actualComponents.Count
                && declared.Zip(actualComponents).All(pair =>
                    pair.First.Id == pair.Second.Id
                    && pair.First.Version == pair.Second.Version
                    && (pair.First.Schema == 0 || pair.First.Schema == pair.Second.Schema));
            if (!matches)
            {
                Console.WriteLine($"manifest components mismatch: declared={string.Join(",", declared)} actual={string.Join(",", actualComponents)}");
                return false;
            }
            Console.WriteLine($"manifest components verified: {declared.Count} component(s)");
        }

        // Managed facade for the optional runtime-level subject filter. Both
        // current CoreCLR packs accept FrameEnd for every type (Shield has no
        // hook binding, Projectile binds FrameEnd without a type binding).
        var acceptsFrameEnd = CallInt(acceptsSubject, 1u, 0UL);
        Console.WriteLine($"accepts_subject(FrameEnd,0) -> {acceptsFrameEnd}");
        if (acceptsFrameEnd != 1) return Fail("accepts_subject");

        _frame = 1;
        _ = Dispatch(dispatch, 1, null, 0, null, 0);
        _ = Dispatch(dispatch, 2, null, 0, null, 0);
        _ = Dispatch(dispatch, 3, null, 0, null, 0);

        var receivePayload = new TechnoReceiveDamagePayload { Subject = 42, Damage = 10 };
        var receiveResult = new TechnoReceiveDamageResult();
        var receiveStatus = Dispatch(dispatch, 16, &receivePayload, (uint)sizeof(TechnoReceiveDamagePayload), &receiveResult, (uint)sizeof(TechnoReceiveDamageResult));
        Console.WriteLine($"TechnoReceiveDamage(10) -> status={receiveStatus} damage={receiveResult.Damage} handled={receiveResult.Handled}");
        if (receiveStatus != 0
            || (hasShield && (receiveResult.Damage != 6 || receiveResult.Handled != 1))
            || (!hasShield && (receiveResult.Damage != 10 || receiveResult.Handled != 0)))
            return Fail("TechnoReceiveDamage");

        var takePayload = new TakeDamagePayload { Subject = 42, Damage = 10 };
        var takeResult = new TakeDamageResult();
        var takeStatus = Dispatch(dispatch, 17, &takePayload, (uint)sizeof(TakeDamagePayload), &takeResult, (uint)sizeof(TakeDamageResult));
        Console.WriteLine($"TakeDamage(10) -> status={takeStatus} damage={takeResult.Damage} handled={takeResult.Handled}");
        if (takeStatus != 0
            || (hasShield && (takeResult.Damage != 8 || takeResult.Handled != 1))
            || (!hasShield && (takeResult.Damage != 10 || takeResult.Handled != 0)))
            return Fail("TakeDamage");

        var firePayload = new TechnoFireAtPayload { Subject = 42, Target = 99, WeaponIndex = 1 };
        _ = Dispatch(dispatch, 18, &firePayload, (uint)sizeof(TechnoFireAtPayload), null, 0);
        var subjectPayload = new SubjectHookPayload { Subject = 42 };
        // Hook 6 is deliberately unbound on ProjectileComponent: its leak log
        // must not appear here, proving the generated binding filter runs.
        _ = Dispatch(dispatch, 6, &subjectPayload, (uint)sizeof(SubjectHookPayload), null, 0);
        _ = Dispatch(dispatch, 7, &subjectPayload, (uint)sizeof(SubjectHookPayload), null, 0);
        var logicPayload = new LogicFramePayload { Frame = 7 };
        var logicUpdate = Dispatch(dispatch, 20, &logicPayload, (uint)sizeof(LogicFramePayload), null, 0);
        var logicLate = Dispatch(dispatch, 21, &logicPayload, (uint)sizeof(LogicFramePayload), null, 0);
        Console.WriteLine($"LogicUpdate -> status={logicUpdate}, LogicLateUpdate -> status={logicLate}");
        var createdPayload = new ObjectCreatedPayload { Subject = 42, Category = 1, Owner = 140737488355329UL };
        var destroyedPayload = new ObjectDestroyedPayload { Subject = 42 };
        var detonatePayload = new BulletDetonatePayload { Subject = 7, Cell = 3, Warhead = 5 };
        var createdStatus = Dispatch(dispatch, 4, &createdPayload, (uint)sizeof(ObjectCreatedPayload), null, 0);
        var destroyedStatus = Dispatch(dispatch, 5, &destroyedPayload, (uint)sizeof(ObjectDestroyedPayload), null, 0);
        var detonateStatus = Dispatch(dispatch, 19, &detonatePayload, (uint)sizeof(BulletDetonatePayload), null, 0);
        Console.WriteLine($"ObjectCreated -> status={createdStatus}, ObjectDestroyed -> status={destroyedStatus}, BulletDetonate -> status={detonateStatus}");

        var framePayload = new ProjectileFramePayload { Subject = 7, Elapsed = 1, X = 100, Y = 200, Z = 300 };
        var frameResult = new ProjectileFrameResult();
        var frameStatus = Dispatch(dispatch, 22, &framePayload, (uint)sizeof(ProjectileFramePayload), &frameResult, (uint)sizeof(ProjectileFrameResult));
        Console.WriteLine($"ProjectileFrame -> status={frameStatus} flags={frameResult.Flags} v=({frameResult.VelocityX},{frameResult.VelocityY},{frameResult.VelocityZ}) handled={frameResult.Handled}");
        if (frameStatus != 0
            || (hasProjectile && (!frameResult.Handled.Equals(1u) || frameResult.Flags != 2
                || frameResult.VelocityX != 3 << 16 || frameResult.VelocityY != 4 << 16 || frameResult.VelocityZ != 5 << 16))
            || (!hasProjectile && frameResult.Handled != 0))
            return Fail("ProjectileFrame");

        var launchPayload = new LaunchPayload { Subject = 7, Source = 1, Target = 9, WeaponIndex = -1, WarheadIndex = -1, ProjectileTypeIndex = -1 };
        var launchResult = new LaunchResult();
        var launchStatus = Dispatch(dispatch, 23, &launchPayload, (uint)sizeof(LaunchPayload), &launchResult, (uint)sizeof(LaunchResult));
        var point0 = launchResult.Points[0];
        var point1 = launchResult.Points[1];
        var point2 = launchResult.Points[2];
        Console.WriteLine($"Launch -> status={launchStatus} kind={launchResult.Kind} points={launchResult.PointCount} point0=({point0},{point1},{point2}) handled={launchResult.Handled}");
        if (launchStatus != 0
            || (hasProjectile && (!launchResult.Handled.Equals(1u) || launchResult.Kind != 3
                || launchResult.PointCount != 1 || point0 != 100 || point1 != 200 || point2 != 300))
            || (!hasProjectile && launchResult.Handled != 0))
            return Fail("Launch");

        _stateLength = 0;
        var writer = new OreoStateWriter
        {
            Ctx = IntPtr.Zero,
            Write = &StateWrite,
            MaxSize = 0,
        };
        var saved = Save(saveState, &writer);
        if (saved.Length == 0) return Fail("save_state");

        _frame = 2;
        _ = Dispatch(dispatch, 1, null, 0, null, 0);
        var bulletCall = new SubjectHookPayload { Subject = 7 };
        for (var i = 0; i < 3; i++)
        {
            _ = Dispatch(dispatch, 10, &bulletCall, (uint)sizeof(SubjectHookPayload), null, 0);
            _ = Dispatch(dispatch, 11, &bulletCall, (uint)sizeof(SubjectHookPayload), null, 0);
        }
        _stateLength = 0;
        var mutated = Save(saveState, &writer);
        var loadStatus = Load(loadState, saved);
        _stateLength = 0;
        var restored = Save(saveState, &writer);
        var deterministic = restored.AsSpan().SequenceEqual(saved);
        var changed = !mutated.AsSpan().SequenceEqual(saved);
        Console.WriteLine($"coreclr state saved={saved.Length} bytes mutated={mutated.Length} bytes changed={changed} determinism={(deterministic ? "PASS" : "FAIL")}");
        if (loadStatus != 0 || !deterministic || !changed) return Fail("state determinism");

        var shutdownStatus = CallInt(shutdown);
        Console.WriteLine($"shutdown -> {shutdownStatus}");
        return shutdownStatus == 0;
    }

    private static byte[] Save(MethodInfo saveState, OreoStateWriter* writer)
    {
        _stateLength = 0;
        var status = CallInt(saveState, (long)writer);
        if (status != 0) return Array.Empty<byte>();
        var result = new byte[_stateLength];
        if (_stateLength > 0)
            Marshal.Copy(_stateBuffer, result, 0, _stateLength);
        return result;
    }

    private static int Load(MethodInfo loadState, byte[] bytes)
    {
        var memory = Marshal.AllocHGlobal(bytes.Length);
        try
        {
            Marshal.Copy(bytes, 0, memory, bytes.Length);
            return CallInt(loadState, (long)memory, (long)bytes.Length);
        }
        finally
        {
            Marshal.FreeHGlobal(memory);
        }
    }

    private static bool Fail(string what)
    {
        Console.WriteLine($"{what}: FAIL");
        return false;
    }

    private static void RunUiPrototype()
    {
        var root = new UiNode("root", new UiRect(0, 0, 240, 120));
        root.Add(new UiNode("title", new UiRect(20, 20, 190, 24), "Shield"));
        var button = new UiNode("button", new UiRect(20, 52, 100, 32), "Toggle")
        {
            StateTemplate = "veraui.button",
            Interactive = true,
        };
        button.OnClick = node => node.Text = node.Text == "Toggle" ? "Toggled" : "Toggle";
        root.Add(button);
        var interaction = new UiInteraction();
        interaction.Update(root, new UiInputState(70, 60, false, false, 0));
        interaction.Update(root, new UiInputState(70, 60, true, false, 1));
        var clicked = interaction.Update(root, new UiInputState(70, 60, false, false, 2));
        var list = new UiDrawList();
        var count = UiRenderer.Build(root, list);
        var ppm = UiSoftwareRenderer.RenderPpm(root, 240, 120);
        var preview = Environment.GetEnvironmentVariable("OREO_UI_PREVIEW");
        if (!string.IsNullOrWhiteSpace(preview))
        {
            File.WriteAllBytes(preview, ppm);
            Console.WriteLine($"ui preview -> {preview} ({ppm.Length} bytes)");
        }
        var clickedPreview = Environment.GetEnvironmentVariable("OREO_UI_PREVIEW_CLICK");
        if (!string.IsNullOrWhiteSpace(clickedPreview))
        {
            File.WriteAllBytes(clickedPreview, ppm);
            Console.WriteLine($"ui clicked preview -> {clickedPreview} ({ppm.Length} bytes)");
        }
  Console.WriteLine(
    $"ui prototype: commands={count} ppm={ppm.Length} hit={interaction.Hover?.Name ?? "none"} clicked={clicked} clicks={interaction.Clicks} text={button.Text}");
  // Keyboard path: Tab moves focus to the focusable button, Enter activates it.
  var keyboard = new UiInteraction();
  button.Text = "Toggle";
  button.Focusable = true;
  keyboard.Update(root, new UiInputState(0, 0, false, false, 3, TabDown: true));
  var keyClicked = keyboard.Update(root, new UiInputState(0, 0, false, false, 4, EnterDown: true));
  Console.WriteLine(
    $"ui prototype keyboard: focused={keyboard.Focused?.Name ?? "none"} clicked={keyClicked} clicks={keyboard.Clicks} text={button.Text}");
  }
  }

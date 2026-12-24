using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Oreo.Extensions;
using Oreo.Extensions.Bindings;
using Oreo.Extensions.Bindings.Operations;
using Mission = Oreo.Extensions.Bindings.Operations.MissionType;

namespace OpsOaHarness;

/// <summary>
/// Pure managed fake of the one generic DirectHostAction transport. It records
/// exactly what the generated typed proxies encode and returns configurable
/// generic receipts. No native host or client is loaded by this part.
/// </summary>
internal sealed class RecordingDirectActionHost : IDirectHostActionHost
{
    public readonly List<DirectHostActionInvocation> Calls = new();
    public Func<DirectHostActionInvocation, DirectHostActionReceipt?>? Respond;
    public int EnqueueCalls;

    public DirectHostActionReceipt Enqueue(DirectHostActionInvocation invocation)
    {
        ArgumentNullException.ThrowIfNull(invocation);
        EnqueueCalls++;
        Calls.Add(invocation);
        if (Respond is not null)
        {
            return Respond(invocation)!;
        }
        return DirectHostActionReceipt.Accepted((ulong)EnqueueCalls);
    }
}

internal static class Program
{
    private const ulong TargetHandle = 0x0000_0001_2345_6789UL;
    private const ulong PackedOwner = (1UL << 47) | 7UL;

    private static int _passed;
    private static int _failed;
    private static readonly List<string> Failures = new();

    private static void Check(bool condition, string name)
    {
        if (condition)
        {
            _passed++;
            Console.WriteLine($"PASS {name}");
        }
        else
        {
            _failed++;
            Failures.Add(name);
            Console.WriteLine($"FAIL {name}");
        }
    }

    private static void Throws<T>(Action action, string name) where T : Exception
    {
        try
        {
            action();
            Check(false, name + " (no exception)");
        }
        catch (T ex)
        {
            Check(ex.GetType() == typeof(T), name);
        }
        catch (Exception ex)
        {
            Check(false, name + $" (got {ex.GetType().Name})");
        }
    }

    private static bool HasOnlyReceiptFactories(Type receiptType, out string[] methods)
    {
        methods = receiptType.GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly)
            .Where(m => m.ReturnType == receiptType)
            .Select(m => m.Name).OrderBy(n => n, StringComparer.Ordinal).ToArray();
        return methods.SequenceEqual(new[] { "Accepted", "Refused" });
    }

    // ---- Raw Host.Action fake used only for the real SDK transport tests ----
    private static int _rawCalls;
    private static int _rawStatus;
    private static int _rawLastAction;
    private static ulong _rawLastTarget;
    private static long _rawLastValue;
    private static nint _rawLastCtx;
    private static long _rawReceipt;
    private static readonly nint Ctx = new(0x5a5a);

    private static void ResetRaw()
    {
        _rawCalls = 0;
        _rawStatus = 0;
        _rawLastAction = 0;
        _rawLastTarget = 0;
        _rawLastValue = 0;
        _rawLastCtx = 0;
        _rawReceipt = 1;
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static unsafe int RawAction(nint ctx, int action, ulong target, long value, long* result)
    {
        _rawCalls++;
        _rawLastCtx = ctx;
        _rawLastAction = action;
        _rawLastTarget = target;
        _rawLastValue = value;
        if (_rawStatus == 0 && result is not null)
        {
            *result = _rawReceipt;
        }
        return _rawStatus;
    }

    private static unsafe int Main()
    {
        TestGeneratedContractsAndTypedEncoding();
        TestGuardsAndNullHost();
        TestTypedReceiptMapping();
        TestRawHostActionParity();

        Console.WriteLine($"OPS-OA-HARNESS passed={_passed} failed={_failed} total={_passed + _failed}");
        if (_failed != 0)
        {
            Console.WriteLine("FAILED: " + string.Join(", ", Failures));
            return 1;
        }
        Console.WriteLine("RESULT: PASS ops-oa fake-host and generic-transport contract");
        return 0;
    }

    private static void TestGeneratedContractsAndTypedEncoding()
    {
        var proxy = typeof(LocalActionProxy);
        MethodInfo setMission = proxy.GetMethod("SetMission", BindingFlags.Public | BindingFlags.Static)!;
        MethodInfo setOwner = proxy.GetMethod("SetOwner", BindingFlags.Public | BindingFlags.Static)!;
        Check(setMission is not null && setOwner is not null, "generated LocalActionProxy exposes SetMission and SetOwner");
        Check(setMission!.GetParameters().Select(p => p.ParameterType).SequenceEqual(
                new[] { typeof(IDirectHostActionHost), typeof(ObjectId), typeof(Mission) }),
            "SetMission public signature is (IDirectHostActionHost, ObjectId, semantic MissionType enum)");
        Check(setMission.GetParameters()[2].ParameterType != typeof(byte)
                && setMission.GetParameters()[2].ParameterType.IsEnum,
            "SetMission has no raw byte parameter; the generated semantic enum is the public parameter type");
        Check(setOwner!.GetParameters().Select(p => p.ParameterType).SequenceEqual(
                new[] { typeof(IDirectHostActionHost), typeof(ObjectId), typeof(HouseId) }),
            "SetOwner public signature is (IDirectHostActionHost, ObjectId, HouseId)");
        Check(setMission.ReturnType == typeof(SetMissionOpReceipt) && setOwner.ReturnType == typeof(SetOwnerOpReceipt),
            "generated proxies return their typed queued-only receipts");

        MethodInfo[] legacyMethods = typeof(ILocalActionHost).GetMethods();
        Check(legacyMethods.Length == 16, "ILocalActionHost still declares exactly the 16 legacy handwritten methods");
        Check(!legacyMethods.Any(m => m.Name.Contains("SetMission") || m.Name.Contains("SetOwner")),
            "ILocalActionHost has no per-op pilot methods");
        MethodInfo[] genericMethods = typeof(IDirectHostActionHost).GetMethods();
        Check(genericMethods.Length == 1 && genericMethods[0].Name == "Enqueue"
            && genericMethods[0].GetParameters().Single().ParameterType == typeof(DirectHostActionInvocation)
            && genericMethods[0].ReturnType == typeof(DirectHostActionReceipt),
            "IDirectHostActionHost has exactly one generic Enqueue(DirectHostActionInvocation) entry");

        var host = new RecordingDirectActionHost();
        Check(ReferenceEquals(typeof(LocalActionProxy).Assembly.GetType("Oreo.Extensions.Bindings.Operations.LocalActionProxy"), proxy),
            "pilot proxies are generated into the bindings assembly");

        SetMissionOpReceipt missionReceipt = LocalActionProxy.SetMission(host, new ObjectId(TargetHandle), Mission.AreaGuard);
        Check(host.EnqueueCalls == 1 && host.Calls.Count == 1, "SetMission invokes the one generic transport once");
        DirectHostActionInvocation m = host.Calls[0];
        Check(m.RawActionId == 1009u, "SetMission encodes raw engine action id 1009");
        Check(m.Target == TargetHandle, "SetMission target encodes the ObjectId handle unchanged");
        Check(m.Value == 11L, "SetMission semantic MissionType.AreaGuard (11) zero-extends to raw value 11 only inside the internal codec");
        Check(missionReceipt.Sequence == 1UL && missionReceipt.Kind == ReceiptKind.Accepted && missionReceipt.Status == OperationStatus.Ok,
            "SetMission default accepted maps generic receipt to typed Accepted sequence 1 Ok");
        Check(SetMissionOpReceipt.IsQueuedOnly && typeof(SetMissionOpReceipt).GetField("IsQueuedOnly")!.IsLiteral,
            "SetMissionOpReceipt is queued-only");

        SetOwnerOpReceipt ownerReceipt = LocalActionProxy.SetOwner(host, new ObjectId(TargetHandle), new HouseId(PackedOwner));
        Check(host.EnqueueCalls == 2 && host.Calls.Count == 2, "SetOwner invokes the same generic transport");
        DirectHostActionInvocation o = host.Calls[1];
        Check(o.RawActionId == 1017u, "SetOwner encodes raw engine action id 1017");
        Check(o.Target == TargetHandle, "SetOwner target encodes the ObjectId handle unchanged");
        Check(o.Value == unchecked((long)PackedOwner), "SetOwner preserves packed house-reference bits in signed raw value word");
        Check(ownerReceipt.Sequence == 2UL && ownerReceipt.Kind == ReceiptKind.Accepted && ownerReceipt.Status == OperationStatus.Ok,
            "SetOwner accepted maps generic receipt to typed Accepted sequence 2 Ok");
        Check(SetOwnerOpReceipt.IsQueuedOnly && typeof(SetOwnerOpReceipt).GetField("IsQueuedOnly")!.IsLiteral,
            "SetOwnerOpReceipt is queued-only");

        Check(HasOnlyReceiptFactories(typeof(SetMissionOpReceipt), out _)
            && HasOnlyReceiptFactories(typeof(SetOwnerOpReceipt), out _)
            && HasOnlyReceiptFactories(typeof(DirectHostActionReceipt), out _),
            "pilot and generic receipt types expose only Accepted/Refused factories, never Executed");
    }

    private static void TestGuardsAndNullHost()
    {
        var host = new RecordingDirectActionHost();
        Throws<ArgumentNullException>(() => LocalActionProxy.SetMission(null!, new ObjectId(TargetHandle), Mission.AreaGuard),
            "SetMission null transport rejected");
        Throws<ArgumentNullException>(() => LocalActionProxy.SetOwner(null!, new ObjectId(TargetHandle), new HouseId(PackedOwner)),
            "SetOwner null transport rejected");
        Throws<ArgumentOutOfRangeException>(() => LocalActionProxy.SetMission(host, default, Mission.AreaGuard),
            "SetMission zero target rejected mechanically");
        Throws<ArgumentOutOfRangeException>(() => LocalActionProxy.SetOwner(host, default, new HouseId(PackedOwner)),
            "SetOwner zero target rejected mechanically");
        Throws<ArgumentOutOfRangeException>(() => LocalActionProxy.SetMission(host, new ObjectId(TargetHandle), (Mission)32),
            "SetMission undefined cast 32 above declared 0..=31 range rejected mechanically");
        Throws<ArgumentOutOfRangeException>(() => LocalActionProxy.SetMission(host, new ObjectId(TargetHandle), Mission.None),
            "SetMission None/idle 255 cannot be assigned");
        Throws<ArgumentOutOfRangeException>(() => LocalActionProxy.SetMission(host, new ObjectId(TargetHandle), (Mission)100),
            "SetMission undefined/in-range hole cast 100 rejected mechanically, never silently encoded");
        Throws<ArgumentOutOfRangeException>(() => LocalActionProxy.SetOwner(host, new ObjectId(TargetHandle), default),
            "SetOwner zero HouseId rejected mechanically");
        Check(host.EnqueueCalls == 0, "rejected mechanical arguments invoke no transport callback");

        // Boundary values the engine accepts are preserved verbatim.
        LocalActionProxy.SetMission(host, new ObjectId(1), Mission.Sleep);
        LocalActionProxy.SetMission(host, new ObjectId(ulong.MaxValue), Mission.SpyplaneOverfly);
        LocalActionProxy.SetOwner(host, new ObjectId(1), new HouseId(1UL << 47));
        Check(host.EnqueueCalls == 3, "boundary valid mission 0/31 and packed owner bit reach generic transport");
        Check(host.Calls[0].Value == 0L && host.Calls[1].Value == 31L
            && host.Calls[1].Target == ulong.MaxValue && host.Calls[2].Value == unchecked((long)(1UL << 47)),
            "boundary operands encode without clamping or rewriting");
    }

    private static void TestTypedReceiptMapping()
    {
        var host = new RecordingDirectActionHost();
        host.Respond = _ => DirectHostActionReceipt.Refused(OperationStatus.Refused, "engine-enqueue-refused");
        SetMissionOpReceipt r1 = LocalActionProxy.SetMission(host, new ObjectId(TargetHandle), Mission.Guard);
        Check(r1.Kind == ReceiptKind.Refused && r1.Status == OperationStatus.Refused && r1.Sequence == 0UL
            && r1.Detail == "engine-enqueue-refused", "Refused generic receipt maps to typed Refused sequence 0 with detail");

        host.Respond = _ => DirectHostActionReceipt.Refused(OperationStatus.Limit, "generic-limit-detail");
        SetOwnerOpReceipt r2 = LocalActionProxy.SetOwner(host, new ObjectId(TargetHandle), new HouseId(PackedOwner));
        Check(r2.Kind == ReceiptKind.Refused && r2.Status == OperationStatus.Limit && r2.Sequence == 0UL
            && r2.Detail == "generic-limit-detail", "typed refusal preserves non-default generic status/detail");

        host.Respond = _ => DirectHostActionReceipt.Accepted(0x1234UL);
        SetMissionOpReceipt r3 = LocalActionProxy.SetMission(host, new ObjectId(TargetHandle), Mission.Guard);
        Check(r3.Kind == ReceiptKind.Accepted && r3.Status == OperationStatus.Ok && r3.Sequence == 0x1234UL,
            "generic Accepted maps sequence/kind/status explicitly");

        host.Respond = _ => new DirectHostActionReceipt(99UL, ReceiptKind.Executed, OperationStatus.Ok, "malformed-executed");
        SetMissionOpReceipt r4 = LocalActionProxy.SetMission(host, new ObjectId(TargetHandle), Mission.Guard);
        Check(r4.Kind == ReceiptKind.Refused && r4.Status == OperationStatus.Refused && r4.Sequence == 0UL
            && r4.Detail == "malformed-executed", "malformed Executed transport receipt fails closed as Refused");

        host.Respond = _ => new DirectHostActionReceipt(55UL, ReceiptKind.Accepted, OperationStatus.Limit, "inconsistent-accepted");
        SetOwnerOpReceipt r5 = LocalActionProxy.SetOwner(host, new ObjectId(TargetHandle), new HouseId(PackedOwner));
        Check(r5.Kind == ReceiptKind.Refused && r5.Status == OperationStatus.Limit && r5.Sequence == 0UL,
            "Accepted with non-Ok transport status fails closed but preserves typed status");

        host.Respond = _ => new DirectHostActionReceipt(0UL, ReceiptKind.Refused, OperationStatus.Ok, "refused-ok");
        SetMissionOpReceipt r6 = LocalActionProxy.SetMission(host, new ObjectId(TargetHandle), Mission.Guard);
        Check(r6.Kind == ReceiptKind.Refused && r6.Status == OperationStatus.Refused && r6.Sequence == 0UL,
            "Refused with Ok transport status normalizes to Refused/Refused");

        host.Respond = _ => null;
        SetOwnerOpReceipt r7 = LocalActionProxy.SetOwner(host, new ObjectId(TargetHandle), new HouseId(PackedOwner));
        Check(r7.Kind == ReceiptKind.Refused && r7.Status == OperationStatus.Refused && r7.Sequence == 0UL
            && r7.Detail.Contains("no receipt", StringComparison.Ordinal),
            "null transport receipt fails closed with typed Refused");
        Check(host.EnqueueCalls == 7, "each receipt-mapping exercise invoked the single generic Enqueue once");
    }

    private static unsafe void TestRawHostActionParity()
    {
        ResetRaw();
        OreoHostApi api = default;
        api.AbiVersion = 0x00010000u;
        api.StructSize = (uint)sizeof(OreoHostApi);
        api.Ctx = Ctx;
        api.Action = &RawAction;
        var context = new ExtensionContext(&api);
        IDirectHostActionHost transport = context.DirectHostActionHost;
        Check(transport is not null && ReferenceEquals(transport, context.DirectHostActionHost),
            "ExtensionContext exposes one stable generic DirectHostActionHost instance");
        Check(transport is not null && transport.GetType().Name == "HostDirectActionBridge",
            "public generic SDK transport is the single HostDirectActionBridge");
        Check(!transport!.GetType().Name.Contains("SetMission") && !transport.GetType().Name.Contains("SetOwner"),
            "SDK transport type is operation-agnostic");

        SetMissionOpReceipt mission = LocalActionProxy.SetMission(transport, new ObjectId(TargetHandle), Mission.AreaGuard);
        Check(_rawCalls == 1 && _rawLastCtx == Ctx && _rawLastAction == 1009, "real SDK transport forwards raw ctx/action 1009 to Host.Action");
        Check(_rawLastTarget == TargetHandle && _rawLastValue == 11L, "Host.Action receives exact SetMission target and widened value words");
        Check(mission.Kind == ReceiptKind.Accepted && mission.Status == OperationStatus.Ok && mission.Sequence == 1UL,
            "Host.Action status 0 with receipt value 1 maps to typed Accepted sequence 1 Ok");

        _rawReceipt = 17;
        SetOwnerOpReceipt owner = LocalActionProxy.SetOwner(transport, new ObjectId(TargetHandle), new HouseId(PackedOwner));
        Check(_rawCalls == 2 && _rawLastAction == 1017 && _rawLastTarget == TargetHandle
            && _rawLastValue == unchecked((long)PackedOwner),
            "Host.Action receives exact SetOwner raw action 1017 target and packed owner bits");
        Check(owner.Kind == ReceiptKind.Accepted && owner.Status == OperationStatus.Ok && owner.Sequence == 17UL,
            "accepted raw host receipt value is carried as typed sequence, still queued-only");

        foreach (int status in new[] { 1, 2, 3, 4, 5, 6, 7, 8, 9, -1 })
        {
            _rawStatus = status;
            SetMissionOpReceipt refused = LocalActionProxy.SetMission(transport, new ObjectId(TargetHandle), Mission.AreaGuard);
            Check(refused.Kind == ReceiptKind.Refused && refused.Status == OperationStatus.Refused
                    && refused.Sequence == 0UL && refused.Detail == "The host rejected the queued action at the enqueue gate (callback unavailable or host status non-zero).",
                $"Host.Action non-zero status {status} maps like legacy bridge to Refused/Refused seq0");
        }
        Check(_rawCalls == 12, "all accepted/refused raw tests reached Host.Action exactly once each");

        _rawStatus = 0;
        int callsBeforeLarge = _rawCalls;
        DirectHostActionReceipt large = transport.Enqueue(
            new DirectHostActionInvocation(uint.MaxValue, TargetHandle, 1L));
        Check(large.Kind == ReceiptKind.Refused && large.Status == OperationStatus.InvalidArgument && large.Sequence == 0UL
            && _rawCalls == callsBeforeLarge,
            "generic transport rejects raw action ids outside signed i32 before invoking Host.Action");

        // Missing callback fails closed through the same SDK mapping (no raw call possible).
        OreoHostApi empty = default;
        empty.StructSize = (uint)sizeof(OreoHostApi);
        var contextWithoutAction = new ExtensionContext(&empty);
        _rawStatus = 0;
        int callsBeforeMissing = _rawCalls;
        SetOwnerOpReceipt missing = LocalActionProxy.SetOwner(
            contextWithoutAction.DirectHostActionHost, new ObjectId(TargetHandle), new HouseId(PackedOwner));
        Check(missing.Kind == ReceiptKind.Refused && missing.Status == OperationStatus.Refused
            && missing.Sequence == 0UL && _rawCalls == callsBeforeMissing,
            "legacy host without Action callback maps to typed Refused sequence 0");
        Check(typeof(ExtensionContext).GetProperty("DirectHostActionHost")!.GetMethod!.IsPublic,
            "generic transport is publicly reachable from ExtensionContext without a per-op SDK method");
    }
}

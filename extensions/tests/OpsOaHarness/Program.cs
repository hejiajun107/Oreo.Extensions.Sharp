using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Oreo.Extensions;
using Oreo.Extensions.Bindings;
using Oreo.Extensions.Bindings.Operations;
using Oreo.Extensions.Bindings.Generated;
using Bindings = Oreo.Extensions.Bindings;
using Mission = Oreo.Extensions.MissionType;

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

/// <summary>Pure managed fake of the legacy local-action host boundary; only Modify is exercised here.</summary>
internal sealed class RecordingLocalActionHost : ILocalActionHost
{
    public readonly List<ModifyOpRequest> ModifyRequests = new();

    public ModifyOpReceipt EnqueueModify(ModifyOpRequest request)
    {
        ModifyRequests.Add(request);
        return ModifyOpReceipt.Accepted((ulong)ModifyRequests.Count);
    }

    public FireWeaponOpReceipt EnqueueFireWeapon(FireWeaponOpRequest request) => throw new NotSupportedException();
    public LaunchSuperWeaponOpReceipt EnqueueLaunchSuperWeapon(LaunchSuperWeaponOpRequest request) => throw new NotSupportedException();
    public PlayAnimationOpReceipt EnqueuePlayAnimation(PlayAnimationOpRequest request) => throw new NotSupportedException();
    public AttachAnimationOpReceipt EnqueueAttachAnimation(AttachAnimationOpRequest request) => throw new NotSupportedException();
    public RemoveOpReceipt EnqueueRemove(RemoveOpRequest request) => throw new NotSupportedException();
    public KillOpReceipt EnqueueKill(KillOpRequest request) => throw new NotSupportedException();
    public DamageOpReceipt EnqueueDamage(DamageOpRequest request) => throw new NotSupportedException();
    public HealOpReceipt EnqueueHeal(HealOpRequest request) => throw new NotSupportedException();
    public CreateObjectOpReceipt EnqueueCreateObject(CreateObjectOpRequest request) => throw new NotSupportedException();
    public TeleportOpReceipt EnqueueTeleport(TeleportOpRequest request) => throw new NotSupportedException();
    public AddMoneyOpReceipt EnqueueAddMoney(AddMoneyOpRequest request) => throw new NotSupportedException();
    public AllowTypeOpReceipt EnqueueAllowType(AllowTypeOpRequest request) => throw new NotSupportedException();
    public SetVarOpReceipt EnqueueSetVar(SetVarOpRequest request) => throw new NotSupportedException();
    public DetonateWarheadOpReceipt EnqueueDetonateWarhead(DetonateWarheadOpRequest request) => throw new NotSupportedException();
    public ConvertToOpReceipt EnqueueConvertTo(ConvertToOpRequest request) => throw new NotSupportedException();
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
        TestModifySemanticEnumContracts();
        TestSemanticEnumReadDecoding();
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

    private static void TestModifySemanticEnumContracts()
    {
        MethodInfo modify = typeof(LocalActionProxy).GetMethod("Modify", BindingFlags.Public | BindingFlags.Static)!;
        ParameterInfo[] parameters = modify.GetParameters();
        Check(parameters.Select(p => p.ParameterType).SequenceEqual(new[]
                {
                    typeof(ILocalActionHost), typeof(ObjectId), typeof(ModifierStat), typeof(ModifierOp),
                    typeof(long), typeof(int), typeof(int), typeof(ObjectId),
                }),
            "LocalActionProxy.Modify signature uses semantic ModifierStat/ModifierOp, not raw int stat/op");
        Check(parameters[2].ParameterType.IsEnum && parameters[3].ParameterType.IsEnum
                && parameters[2].ParameterType != typeof(int) && parameters[3].ParameterType != typeof(int),
            "Modify stat/op public parameters are enums rather than raw ints");
        ConstructorInfo requestCtor = typeof(ModifyOpRequest).GetConstructors().Single();
        Check(requestCtor.GetParameters().Select(p => p.ParameterType).SequenceEqual(new[]
                {
                    typeof(ObjectId), typeof(ModifierStat), typeof(ModifierOp), typeof(long), typeof(int), typeof(int), typeof(ObjectId),
                }),
            "ModifyOpRequest.Stat/Op are semantic ModifierStat/ModifierOp");
        Check(typeof(ModifierStat).Assembly == typeof(LocalActionProxy).Assembly
                && typeof(ModifierOp).Assembly == typeof(LocalActionProxy).Assembly
                && typeof(ModifierStat).Assembly == typeof(Mission).Assembly
                && typeof(ModifierOp).Assembly == typeof(Mission).Assembly,
            "ModifierStat/ModifierOp/MissionType are shared generated Bindings CLR enums");
        Check(Enum.GetNames<ModifierStat>().SequenceEqual(new[]
                {
                    "ArmorMultiplier", "FirepowerMultiplier", "SpeedMultiplier", "ROFMultiplier",
                    "WeaponRangeMultiplier", "WeaponRangeExtra",
                })
                && (int)ModifierStat.ArmorMultiplier == 38 && (int)ModifierStat.WeaponRangeExtra == 43
                && (int)ModifierOp.Add == 0 && (int)ModifierOp.Multiply == 1 && (int)ModifierOp.Override == 2,
            "ModifierStat 38..=43 and ModifierOp 0..=2 mirror the SDK enums");

        var host = new RecordingLocalActionHost();
        ModifyOpReceipt receipt = LocalActionProxy.Modify(
            host, new ObjectId(TargetHandle), ModifierStat.FirepowerMultiplier, ModifierOp.Multiply, 2L, frames: 10, group: 3);
        Check(receipt.Kind == ReceiptKind.Accepted && receipt.Status == OperationStatus.Ok && receipt.Sequence == 1UL,
            "valid semantic Modify returns the typed Accepted queued-only receipt");
        Check(host.ModifyRequests.Count == 1
                && host.ModifyRequests[0].Target == new ObjectId(TargetHandle)
                && host.ModifyRequests[0].Stat == ModifierStat.FirepowerMultiplier
                && host.ModifyRequests[0].Op == ModifierOp.Multiply
                && host.ModifyRequests[0].Value == 2L && host.ModifyRequests[0].Frames == 10 && host.ModifyRequests[0].Group == 3,
            "Modify proxy forwards typed ModifierStat/ModifierOp members in the typed request");

        int callsBeforeInvalid = host.ModifyRequests.Count;
        foreach (ModifierStat invalid in new[] { (ModifierStat)0, (ModifierStat)37, (ModifierStat)44, (ModifierStat)(-1) })
        {
            Throws<ArgumentOutOfRangeException>(() => LocalActionProxy.Modify(
                    host, new ObjectId(TargetHandle), invalid, ModifierOp.Add, 1L),
                $"low-level Modify rejects undefined ModifierStat cast {(int)invalid}");
        }
        foreach (ModifierOp invalid in new[] { (ModifierOp)(-1), (ModifierOp)3, (ModifierOp)255 })
        {
            Throws<ArgumentOutOfRangeException>(() => LocalActionProxy.Modify(
                    host, new ObjectId(TargetHandle), ModifierStat.FirepowerMultiplier, invalid, 1L),
                $"low-level Modify rejects undefined ModifierOp cast {(int)invalid}");
        }
        Check(host.ModifyRequests.Count == callsBeforeInvalid,
            "undefined Modify enum casts are rejected by generated low-level guards before the host boundary");
    }

    private static unsafe void TestSemanticEnumReadDecoding()
    {
        IBatchReadModelPort? original = ReadModelBatchRuntime.BatchPort;
        long missionRaw = 11;
        long rankRaw = 100;
        var fake = new FakeBatchReadModelPort
        {
            OnReadBatch = (ReadOnlySpan<ReadSlotRequest> requests, Span<ReadBatchResult> results) =>
            {
                for (int index = 0; index < requests.Length; index++)
                {
                    ReadSlotRequest request = requests[index];
                    if (request.Family == ReadSourceFamily.Reader && request.FieldId == 12u)
                    {
                        results[index] = ReadBatchResult.PresentI64(missionRaw);
                    }
                    else if (request.Family == ReadSourceFamily.Reader && request.FieldId == 14u)
                    {
                        results[index] = ReadBatchResult.PresentI64(rankRaw);
                    }
                    else if (request.Conversion == ReadConversion.F64Bits)
                    {
                        results[index] = ReadBatchResult.PresentF64(0.0);
                    }
                    else if (request.Conversion == ReadConversion.BoolNonzero)
                    {
                        results[index] = ReadBatchResult.PresentBool(false);
                    }
                    else
                    {
                        results[index] = ReadBatchResult.PresentI64(0);
                    }
                }
            },
        };
        ReadModelBatchRuntime.BatchPort = fake;
        try
        {
            // Valid raw values decode to the semantic enum members with Present statuses.
            TechnoRecord valid = new Bindings.Techno(new ObjectId(1UL)).ReadState();
            Check(valid.Status == ReadStatus.Present
                    && valid.Mission == Mission.AreaGuard && valid.MissionStatus == ReadStatus.Present
                    && valid.Rank == VeterancyRank.Veteran && valid.RankStatus == ReadStatus.Present,
                "fake batch port: raw mission 11/rank 100 decode to MissionType.AreaGuard/VeterancyRank.Veteran Present");

            missionRaw = 255;
            TechnoRecord sentinel = new Bindings.Techno(new ObjectId(1UL)).ReadState();
            Check(sentinel.Mission == Mission.None && sentinel.MissionStatus == ReadStatus.Present,
                "fake batch port: raw mission 255 is the defined MissionType.None sentinel, not an unknown cast");

            // Unknown raw mission/rank values are never silently cast: default value plus
            // a non-Present per-field status; aggregate required-field status stays Present.
            foreach (long raw in new[] { -1L, 32L, 100L, 254L })
            {
                missionRaw = raw;
                TechnoRecord unknown = new Bindings.Techno(new ObjectId(1UL)).ReadState();
                Check(unknown.Status == ReadStatus.Present
                        && unknown.Mission == Mission.Sleep && unknown.MissionStatus == ReadStatus.InvalidArgument,
                    $"fake batch port: unknown raw mission {raw} yields MissionStatus=InvalidArgument with default Sleep (no cast)");
            }
            foreach (long raw in new[] { -100L, 50L, 150L, 300L })
            {
                missionRaw = 11;
                rankRaw = raw;
                TechnoRecord unknown = new Bindings.Techno(new ObjectId(1UL)).ReadState();
                Check(unknown.Status == ReadStatus.Present
                        && unknown.Rank == VeterancyRank.Rookie && unknown.RankStatus == ReadStatus.InvalidArgument,
                    $"fake batch port: unknown raw rank {raw} yields RankStatus=InvalidArgument with default Rookie (no cast)");
            }

            // SDK primary getters surface the typed status as the frozen read-rejection exception.
            OreoHostApi api = default;
            api.AbiVersion = 0x00010000u;
            api.StructSize = (uint)sizeof(OreoHostApi);
            api.Ctx = Ctx;
            var context = new ExtensionContext(&api);
            // Context construction installs the live SDK router; re-install the
            // pure fake batch port so the primary SDK getters are exercised too.
            ReadModelBatchRuntime.BatchPort = fake;
            Oreo.Extensions.Techno tank = context.Techno(1UL);
            missionRaw = 11;
            rankRaw = 100;
            Check(tank.Mission == Mission.AreaGuard && tank.Rank == VeterancyRank.Veteran,
                "SDK Techno.Mission/Rank getters return the semantic enum values from the fake batch port");
            missionRaw = 32;
            Throws<InvalidOperationException>(() => _ = tank.Mission,
                "SDK Techno.Mission throws InvalidOperationException for unknown raw mission 32 (never silently casts)");
            missionRaw = 11;
            rankRaw = 150;
            Throws<InvalidOperationException>(() => _ = tank.Rank,
                "SDK Techno.Rank throws InvalidOperationException for unknown raw rank 150 (never silently casts)");
        }
        finally
        {
            ReadModelBatchRuntime.BatchPort = original;
        }
    }
}

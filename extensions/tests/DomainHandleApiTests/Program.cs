using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Oreo.Extensions;
using Bindings = Oreo.Extensions.Bindings;
using Operations = Oreo.Extensions.Bindings.Operations;

namespace DomainHandleApiTests;

internal static class Program
{
    private const ulong TargetHandle = 0x0000_0001_2345_6789UL;
    private const ulong OtherTarget = 0x0000_0000_0000_00AAUL;
    private const ulong PackedOwner = (1UL << 47) | 7UL;
    private const ulong PackedOwnerOther = (1UL << 47) | 9UL;

    private static int _passed;
    private static int _failed;
    private static readonly List<string> Failures = new();

    private readonly record struct RawCall(nint Ctx, int Action, ulong Target, long Value);
    private readonly record struct RawModifyCall(nint Ctx, ulong Subject, int Property, int Op, long Value, int Frames, ulong Source, int Group);

    private static readonly List<RawCall> RawCalls = new();
    private static readonly List<RawModifyCall> ModifyCalls = new();
    private static int _rawStatus;
    private static long _rawReceipt = 1;
    private static int _rawModifyStatus;
    private static long _rawModifyReceipt = 1;
    private static readonly nint CtxA = new(0x1111);
    private static readonly nint CtxB = new(0x2222);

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

    private static void ResetRaw()
    {
        RawCalls.Clear();
        ModifyCalls.Clear();
        _rawStatus = 0;
        _rawReceipt = 1;
        _rawModifyStatus = 0;
        _rawModifyReceipt = 1;
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static unsafe int RawAction(nint ctx, int action, ulong target, long value, long* result)
    {
        RawCalls.Add(new RawCall(ctx, action, target, value));
        if (_rawStatus == 0 && result is not null)
        {
            *result = _rawReceipt;
        }
        return _rawStatus;
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static unsafe int RawModify(nint ctx, ulong subject, int property, int op, long value, int frames, ulong source, int group, long* result)
    {
        ModifyCalls.Add(new RawModifyCall(ctx, subject, property, op, value, frames, source, group));
        if (_rawModifyStatus == 0 && result is not null)
        {
            *result = _rawModifyReceipt;
        }
        return _rawModifyStatus;
    }

    private static unsafe OreoHostApi MakeApi(nint ctx)
    {
        OreoHostApi api = default;
        api.AbiVersion = 0x00010000u;
        api.StructSize = (uint)sizeof(OreoHostApi);
        api.Ctx = ctx;
        api.Action = &RawAction;
        api.Modify = &RawModify;
        return api;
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

    private static bool IsNever(Type type) =>
        type.GetCustomAttribute<EditorBrowsableAttribute>()?.State == EditorBrowsableState.Never;

    private static void TestApiShape()
    {
        Assembly sdk = typeof(Techno).Assembly;
        const BindingFlags instance = BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly;
        const BindingFlags statics = BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly;

        // No second extension surface: all mod-facing members are generated onto the primary partial handles.
        Check(sdk.GetType("Oreo.Extensions.TechnoOperationExtensions", throwOnError: false) is null
                && sdk.GetType("Oreo.Extensions.HouseOperationExtensions", throwOnError: false) is null,
            "generated operations are instance members on primary handles, not a parallel extension-class surface");

        MethodInfo? setMission = typeof(Techno).GetMethod("SetMission", instance);
        Check(setMission is not null, "generated SetMission is an instance method directly on Oreo.Extensions.Techno");
        ParameterInfo[] missionParams = setMission!.GetParameters();
        Check(missionParams.Length == 1 && missionParams[0].ParameterType == typeof(MissionType)
                && !setMission.IsDefined(typeof(ExtensionAttribute), false),
            "Techno.SetMission takes only semantic Oreo.Extensions.MissionType");
        Check(missionParams[0].ParameterType != typeof(byte) && missionParams[0].ParameterType.IsEnum
                && Enum.GetUnderlyingType(typeof(MissionType)) == typeof(byte),
            "generated SetMission uses MissionType, not raw byte");
        Check(setMission.ReturnType == typeof(Operations.SetMissionOpReceipt),
            "generated Techno.SetMission returns the generated queued-only SetMissionOpReceipt");

        MethodInfo[] setOwner = typeof(Techno).GetMethods(instance).Where(m => m.Name == "SetOwner").ToArray();
        Check(setOwner.Length == 2
                && setOwner.All(m => m.GetParameters().Length == 1
                    && m.ReturnType == typeof(Operations.SetOwnerOpReceipt)),
            "generated Techno.SetOwner has two instance overloads returning SetOwnerOpReceipt");
        Check(setOwner.Any(m => m.GetParameters()[0].ParameterType == typeof(Bindings.HouseId)),
            "generated Techno.SetOwner exposes the semantic generated Oreo.Extensions.Bindings.HouseId signature");
        Check(setOwner.Any(m => m.GetParameters()[0].ParameterType == typeof(House)),
            "generated Techno.SetOwner exposes the primary Oreo.Extensions.House handle overload for using-only consumers");
        Check(!setOwner.SelectMany(m => m.GetParameters()).Any(p => p.ParameterType == typeof(ulong)
                || p.ParameterType == typeof(long) || p.ParameterType == typeof(int)),
            "generated SetOwner exposes no raw handle/integer parameter");

        // All supported primary-handle operations are generated typed-receipt instance methods.
        (string Name, Type Return)[] technoOps =
        {
            ("FireWeapon", typeof(Operations.FireWeaponOpReceipt)),
            ("PlayAnimation", typeof(Operations.PlayAnimationOpReceipt)),
            ("AttachAnimation", typeof(Operations.AttachAnimationOpReceipt)),
            ("Remove", typeof(Operations.RemoveOpReceipt)),
            ("Kill", typeof(Operations.KillOpReceipt)),
            ("Damage", typeof(Operations.DamageOpReceipt)),
            ("Heal", typeof(Operations.HealOpReceipt)),
            ("Teleport", typeof(Operations.TeleportOpReceipt)),
            ("ConvertTo", typeof(Operations.ConvertToOpReceipt)),
            ("Modify", typeof(Operations.ModifyOpReceipt)),
            ("SetMission", typeof(Operations.SetMissionOpReceipt)),
        };
        foreach ((string name, Type ret) in technoOps)
        {
            MethodInfo? m = typeof(Techno).GetMethod(name, instance);
            Check(m is not null && m.ReturnType == ret
                    && !m.GetParameters().Any(p => p.ParameterType == typeof(Operations.IDirectHostActionHost)
                        || p.ParameterType == typeof(Operations.ILocalActionHost)
                        || p.ParameterType.Name.Contains("Proxy", StringComparison.Ordinal)
                        || p.ParameterType.Name.Contains("Host", StringComparison.Ordinal)),
                $"Techno.{name} is a generated instance method returning {ret.Name} with no host/proxy argument");
        }
        (string Name, Type Return)[] houseOps =
        {
            ("AddMoney", typeof(Operations.AddMoneyOpReceipt)),
            ("LaunchSuperWeapon", typeof(Operations.LaunchSuperWeaponOpReceipt)),
            ("AllowType", typeof(Operations.AllowTypeOpReceipt)),
            ("GrantCredits", typeof(Operations.GrantCreditsOpReceipt)),
        };
        foreach ((string name, Type ret) in houseOps)
        {
            MethodInfo? m = typeof(House).GetMethod(name, instance);
            Check(m is not null && m.ReturnType == ret
                    && !m.GetParameters().Any(p => p.ParameterType == typeof(Operations.IReplicatedCommandHost)
                        || p.ParameterType == typeof(Operations.ILocalActionHost)
                        || p.ParameterType.Name.Contains("Proxy", StringComparison.Ordinal)
                        || p.ParameterType.Name.Contains("Host", StringComparison.Ordinal)),
                $"House.{name} is a generated instance method returning {ret.Name} with no host/proxy argument");
        }

        // Semantic primary method signatures preserve existing SDK handles/enums.
        Check(typeof(Techno).GetMethod("Heal", instance)!.GetParameters()[0].ParameterType == typeof(int),
            "Techno.Heal takes int amount");
        Check(typeof(Techno).GetMethod("PlayAnimation", instance)!.GetParameters()[0].ParameterType == typeof(AnimType)
                && typeof(Techno).GetMethod("Teleport", instance)!.GetParameters()[0].ParameterType == typeof(MapCell)
                && typeof(Techno).GetMethod("ConvertTo", instance)!.GetParameters()[0].ParameterType == typeof(ObjectType),
            "Techno.PlayAnimation/Teleport/ConvertTo take semantic AnimType/MapCell/ObjectType handles");
        ParameterInfo[] modifyLegacy = typeof(Techno).GetMethod("Modify", instance)!.GetParameters();
        Check(modifyLegacy.Select(p => p.ParameterType).SequenceEqual(new[]
                { typeof(ModifierStat), typeof(ModifierOp), typeof(long), typeof(int), typeof(int), typeof(Techno?) })
                && modifyLegacy[3].DefaultValue!.Equals(-1) && modifyLegacy[4].DefaultValue!.Equals(0) && modifyLegacy[5].DefaultValue is null,
            "Techno.Modify takes ModifierStat/ModifierOp and preserves legacy defaults/source binding");
        ParameterInfo[] weapon = typeof(Techno).GetMethod("FireWeapon", instance)!.GetParameters();
        Check(weapon.Length == 1 && weapon[0].ParameterType == typeof(int) && weapon[0].DefaultValue!.Equals(0),
            "Techno.FireWeapon(int weaponSlot = 0) preserves legacy signature");
        Check(typeof(House).GetMethod("AddMoney", instance)!.GetParameters()[0].ParameterType == typeof(int)
                && typeof(House).GetMethod("AllowType", instance)!.GetParameters()[0].ParameterType == typeof(ObjectType)
                && typeof(House).GetMethod("LaunchSuperWeapon", instance)!.GetParameters()[0].ParameterType == typeof(int)
                && typeof(House).GetMethod("GrantCredits", instance)!.GetParameters()[0].ParameterType == typeof(int),
            "House generated operations preserve semantic AddMoney/AllowType/LaunchSuperWeapon/GrantCredits signatures");

        // Generated read-only live properties live on the primary handles.
        string[] technoProps =
        {
            "Health", "HealthPercent", "Strength", "Category", "X", "Y", "Z", "Cloaked",
            "TargetReference", "TypeReference", "TypeNameHash", "Experience", "Storage",
            "TransportSubject", "PassengerCount", "TransportSpaceLeft", "DisguiseTypeReference",
            "DisguiseOwner", "Facing", "TurretFacing", "ArmorType", "DoorOpen", "Animating",
            "PassengerCapacity", "SizeLimit", "TypeInsignificant", "TypeDontScore", "Cell",
            "Owner", "Mission", "Rank", "Ammo",
        };
        Check(technoProps.All(n => typeof(Techno).GetProperty(n, instance)?.GetMethod?.IsPublic == true),
            "all generated ReadModel properties are public live getters directly on Techno");
        PropertyInfo health = typeof(Techno).GetProperty("Health", instance)!;
        Check(health.PropertyType == typeof(int) && health.GetMethod!.IsPublic
                && health.SetMethod is { IsPublic: true },
            "Techno.Health is a generated public int getter (legacy-compatible queued setter shim)");
        Check(typeof(Techno).GetProperty("Mission", instance)!.PropertyType == typeof(MissionType)
                && typeof(Techno).GetProperty("Rank", instance)!.PropertyType == typeof(VeterancyRank)
                && typeof(Techno).GetProperty("Owner", instance)!.PropertyType == typeof(House)
                && typeof(Techno).GetProperty("Cell", instance)!.PropertyType == typeof(MapCell),
            "generated read properties expose semantic MissionType/VeterancyRank/House/MapCell types");
        PropertyInfo credits = typeof(House).GetProperty("Credits", instance)!;
        Check(credits.PropertyType == typeof(int) && credits.GetMethod!.IsPublic && credits.SetMethod is null,
            "House.Credits is a generated read-only live property directly on House");

        Check(typeof(Operations.GrantCreditsOpReceipt).GetField("IsTentative")?.IsLiteral == true
                && typeof(Operations.SetMissionOpReceipt).GetField("IsQueuedOnly")?.IsLiteral == true
                && typeof(Operations.HealOpReceipt).GetField("IsQueuedOnly")?.IsLiteral == true
                && typeof(Operations.AddMoneyOpReceipt).GetField("IsQueuedOnly")?.IsLiteral == true,
            "generated receipts carry their queued-only/tentative semantics");

        // Low-level plumbing is hidden from normal IntelliSense.
        Check(IsNever(typeof(Operations.LocalActionProxy))
                && IsNever(typeof(Operations.ReplicatedCommandProxy))
                && IsNever(typeof(Operations.ReadQueryProxy))
                && IsNever(typeof(Operations.IDirectHostActionHost))
                && IsNever(typeof(Operations.ILocalActionHost)),
            "generated proxies and host interfaces are marked [EditorBrowsable(Never)]");
        Check(IsNever(typeof(Bindings.Techno)) && IsNever(typeof(Bindings.House))
                && IsNever(typeof(Bindings.ObjectType)),
            "generated Bindings.Techno/House/ObjectType handles are marked [EditorBrowsable(Never)] low-level plumbing");
        Check(!IsNever(typeof(Techno)) && !IsNever(typeof(House)) && !IsNever(typeof(ObjectType)),
            "primary Oreo.Extensions.Techno/House/ObjectType handles remain normally browsable");
        Check(!typeof(Techno).GetMethods(statics).Any(m => !m.IsSpecialName)
                && !typeof(House).GetMethods(statics).Any(m => !m.IsSpecialName),
            "primary handles expose no static proxy methods; generated operations are instance members");

        MethodInfo lowMission = typeof(Operations.LocalActionProxy).GetMethod("SetMission", statics)!;
        ParameterInfo[] lowParams = lowMission.GetParameters();
        Check(lowParams.Length == 3
                && lowParams[0].ParameterType == typeof(Operations.IDirectHostActionHost)
                && lowParams[1].ParameterType == typeof(Bindings.ObjectId)
                && lowParams[2].ParameterType == typeof(MissionType)
                && lowParams[2].ParameterType != typeof(byte)
                && lowParams[2].ParameterType.IsEnum,
            "low-level LocalActionProxy.SetMission also takes the generated semantic enum, not raw byte");
        Check(typeof(MissionType).Assembly.GetName().Name == "Oreo.Extensions.Bindings"
                && sdk.GetType("Oreo.Extensions.MissionType", throwOnError: false) is null
                && sdk.GetType("Oreo.Extensions.Bindings.Operations.MissionType", throwOnError: false) is null
                && lowParams[2].ParameterType == missionParams[0].ParameterType,
            "MissionType is one shared CLR enum in the generated Bindings assembly (no SDK/Bindings.Operations duplicate)");
        Check(typeof(MissionType).GetEnumNames().Contains("AreaGuard")
                && typeof(MissionType).GetEnumNames().Contains("None")
                && (byte)MissionType.AreaGuard == 11
                && (byte)MissionType.None == 255,
            "SDK and generated MissionType enums agree on AreaGuard=11/None=255");

        // R28/G14: shared semantic enums are generated once in the Bindings assembly;
        // the SDK assembly declares no duplicate enum types.
        Assembly bindings = typeof(Bindings.TechnoRecord).Assembly;
        foreach (string enumName in new[] { "MissionType", "VeterancyRank", "ModifierStat", "ModifierOp" })
        {
            Type? inBindings = bindings.GetType("Oreo.Extensions." + enumName, throwOnError: false);
            Check(inBindings is not null && inBindings.IsEnum && inBindings.IsPublic
                    && sdk.GetType("Oreo.Extensions." + enumName, throwOnError: false) is null
                    && bindings.GetType("Oreo.Extensions.Bindings.Operations." + enumName, throwOnError: false) is null,
                $"{enumName} is one public shared CLR enum in generated Oreo.Extensions.Bindings (no SDK/Bindings.Operations duplicate)");
        }
        Check(typeof(MissionType).Assembly == bindings && typeof(VeterancyRank).Assembly == bindings
                && typeof(ModifierStat).Assembly == bindings && typeof(ModifierOp).Assembly == bindings,
            "MissionType/VeterancyRank/ModifierStat/ModifierOp all come from the same generated Bindings assembly");
        Check((int)VeterancyRank.Rookie == 0 && (int)VeterancyRank.Veteran == 100 && (int)VeterancyRank.Elite == 200
                && Enum.GetNames<VeterancyRank>().SequenceEqual(new[] { "Rookie", "Veteran", "Elite" }),
            "VeterancyRank mirrors the SDK values Rookie=0/Veteran=100/Elite=200");
        Check((int)ModifierStat.ArmorMultiplier == 38 && (int)ModifierStat.FirepowerMultiplier == 39
                && (int)ModifierStat.SpeedMultiplier == 40 && (int)ModifierStat.ROFMultiplier == 41
                && (int)ModifierStat.WeaponRangeMultiplier == 42 && (int)ModifierStat.WeaponRangeExtra == 43
                && Enum.GetNames<ModifierStat>().Length == 6,
            "ModifierStat mirrors the SDK values ArmorMultiplier=38..WeaponRangeExtra=43");
        Check((int)ModifierOp.Add == 0 && (int)ModifierOp.Multiply == 1 && (int)ModifierOp.Override == 2
                && Enum.GetNames<ModifierOp>().SequenceEqual(new[] { "Add", "Multiply", "Override" }),
            "ModifierOp mirrors the SDK values Add=0/Multiply=1/Override=2");

        // Generated point-in-time records and live handles expose semantic enum types.
        Check(typeof(Bindings.TechnoRecord).GetProperty("Mission")!.PropertyType == typeof(MissionType)
                && typeof(Bindings.TechnoRecord).GetProperty("MissionStatus")!.PropertyType == typeof(Bindings.ReadStatus)
                && typeof(Bindings.TechnoRecord).GetProperty("Rank")!.PropertyType == typeof(VeterancyRank)
                && typeof(Bindings.TechnoRecord).GetProperty("RankStatus")!.PropertyType == typeof(Bindings.ReadStatus)
                && typeof(Bindings.Techno).GetProperty("Mission")!.PropertyType == typeof(MissionType)
                && typeof(Bindings.Techno).GetProperty("Rank")!.PropertyType == typeof(VeterancyRank),
            "TechnoRecord/Techno Mission is MissionType and Rank is VeterancyRank with per-field ReadStatus companions");

        // Modify primary and generated low-level request/proxy use the shared enums.
        MethodInfo modify = typeof(Techno).GetMethod("Modify", BindingFlags.Public | BindingFlags.Instance)!;
        ParameterInfo[] modifyParams = modify.GetParameters();
        Check(modifyParams.Length == 6
                && modifyParams[0].ParameterType == typeof(ModifierStat)
                && modifyParams[1].ParameterType == typeof(ModifierOp)
                && modifyParams[2].ParameterType == typeof(long)
                && modifyParams[3].ParameterType == typeof(int)
                && modifyParams[4].ParameterType == typeof(int)
                && modifyParams[5].ParameterType == typeof(Techno?),
            "primary Techno.Modify takes semantic ModifierStat/ModifierOp with no raw int stat/op parameter");
        MethodInfo lowModify = typeof(Operations.LocalActionProxy).GetMethod("Modify", BindingFlags.Public | BindingFlags.Static)!;
        ParameterInfo[] lowModifyParams = lowModify.GetParameters();
        Check(lowModifyParams.Select(p => p.ParameterType).SequenceEqual(new[]
                {
                    typeof(Operations.ILocalActionHost), typeof(Bindings.ObjectId), typeof(ModifierStat), typeof(ModifierOp),
                    typeof(long), typeof(int), typeof(int), typeof(Bindings.ObjectId),
                }),
            "low-level LocalActionProxy.Modify takes semantic ModifierStat/ModifierOp (no raw int stat/op)");
        ConstructorInfo modifyRequestCtor = typeof(Operations.ModifyOpRequest).GetConstructors().Single();
        Check(modifyRequestCtor.GetParameters().Select(p => p.ParameterType).SequenceEqual(new[]
                {
                    typeof(Bindings.ObjectId), typeof(ModifierStat), typeof(ModifierOp), typeof(long), typeof(int), typeof(int), typeof(Bindings.ObjectId),
                }),
            "generated ModifyOpRequest.Stat/Op are semantic ModifierStat/ModifierOp");
    }

    private static unsafe void TestAmbientResolutionAndLifecycle(OreoHostApi* apiA, OreoHostApi* apiB)
    {
        ResetRaw();
        var ctxA = new ExtensionContext(apiA);
        var ctxB = new ExtensionContext(apiB);
        Techno tankA = ctxA.Techno(TargetHandle);
        Techno tankB = ctxB.Techno(OtherTarget);
        House houseA = ctxA.House(7);
        House houseB = ctxB.House(9);

        // Zero active runtimes is impossible here because both are live; test ambiguous first.
        Operations.SetMissionOpReceipt ambiguous = tankA.SetMission(MissionType.AreaGuard);
        Check(ambiguous.Kind == Operations.ReceiptKind.Refused
                && ambiguous.Status == Operations.OperationStatus.Unavailable
                && ambiguous.Sequence == 0UL && RawCalls.Count == 0,
            "two active runtimes without an ambient scope fail closed as typed Unavailable with zero host callbacks");

        // Explicit ambient scope selects the runtime even while several are active.
        using (ReadModelBridgeScope.Enter(ctxA))
        {
            Operations.SetMissionOpReceipt accepted = tankA.SetMission(MissionType.AreaGuard);
            Check(accepted.Kind == Operations.ReceiptKind.Accepted
                    && accepted.Status == Operations.OperationStatus.Ok
                    && accepted.Sequence == 1UL && Operations.SetMissionOpReceipt.IsQueuedOnly,
                "tank.SetMission(MissionType.AreaGuard) resolves the ambient host and returns typed Accepted queued-only");
            Check(RawCalls.Count == 1 && RawCalls[0] == new RawCall(CtxA, 1009, TargetHandle, 11L),
                "ambient SetMission forwards ctx/action 1009/target/semantic value 11 to the scoped runtime only");

            _rawReceipt = 17;
            Operations.SetOwnerOpReceipt owner = tankA.SetOwner(houseA);
            Check(owner.Kind == Operations.ReceiptKind.Accepted && owner.Status == Operations.OperationStatus.Ok
                    && owner.Sequence == 17UL && Operations.SetOwnerOpReceipt.IsQueuedOnly,
                "tank.SetOwner(house) returns typed Accepted carrying the raw host receipt value, never Executed");
            Check(RawCalls.Count == 2 && RawCalls[1] == new RawCall(CtxA, 1017, TargetHandle, unchecked((long)PackedOwner)),
                "SetOwner(House) preserves canonical packed house reference bits for the scoped runtime");
            _rawReceipt = 1;

            Operations.SetOwnerOpReceipt ownerId = tankA.SetOwner(new Bindings.HouseId(PackedOwner));
            Check(ownerId.Kind == Operations.ReceiptKind.Accepted
                    && RawCalls.Count == 3 && RawCalls[2] == new RawCall(CtxA, 1017, TargetHandle, unchecked((long)PackedOwner)),
                "SetOwner(HouseId) passes semantic generated owner bits unchanged through the ambient transport");

            // A handle bound to another runtime is not silently retargeted to the scope.
            int beforeForeign = RawCalls.Count;
            Operations.SetMissionOpReceipt foreign = tankB.SetMission(MissionType.Guard);
            Operations.SetOwnerOpReceipt foreignOwner = tankA.SetOwner(houseB);
            Check(foreign.Kind == Operations.ReceiptKind.Refused
                    && foreign.Status == Operations.OperationStatus.InvalidArgument
                    && foreignOwner.Kind == Operations.ReceiptKind.Refused
                    && foreignOwner.Status == Operations.OperationStatus.InvalidArgument
                    && RawCalls.Count == beforeForeign,
                "foreign target/owner handles fail closed as typed InvalidArgument without host callbacks");

            // Nested scope selects the inner runtime and restores the outer on Dispose.
            using (ReadModelBridgeScope.Enter(ctxB))
            {
                Operations.SetMissionOpReceipt inner = tankB.SetMission(MissionType.Guard);
                Check(inner.Kind == Operations.ReceiptKind.Accepted
                        && RawCalls.Count == beforeForeign + 1
                        && RawCalls[^1] == new RawCall(CtxB, 1009, OtherTarget, 5L),
                    "nested ambient scope routes to the inner runtime's host");
            }
            Operations.SetMissionOpReceipt outer = tankA.SetMission(MissionType.Stop);
            Check(outer.Kind == Operations.ReceiptKind.Accepted
                    && RawCalls[^1] == new RawCall(CtxA, 1009, TargetHandle, 13L),
                "disposing the nested scope restores the enclosing runtime scope");
        }

        // Zero active runtimes after releasing both: fail closed.
        ReadModelBridge.Release(ctxA);
        ReadModelBridge.Release(ctxB);
        int afterRelease = RawCalls.Count;
        Operations.SetMissionOpReceipt none = tankA.SetMission(MissionType.AreaGuard);
        Check(none.Kind == Operations.ReceiptKind.Refused && none.Status == Operations.OperationStatus.Unavailable
                && RawCalls.Count == afterRelease,
            "released runtimes resolve to no host and fail closed typed Unavailable");
    }

    private static unsafe void TestClosedHostlessAndDisposedScopes(OreoHostApi* apiA, OreoHostApi* apiB)
    {
        ResetRaw();
        var ctxA = new ExtensionContext(apiA);
        var ctxB = new ExtensionContext(apiB);
        Techno tankA = ctxA.Techno(TargetHandle);
        Techno tankB = ctxB.Techno(OtherTarget);

        // Closing the scoped runtime's lease invalidates an already-entered scope;
        // it must not fall through to the other still-active runtime.
        using (ReadModelBridgeScope.Enter(ctxA))
        {
            ReadModelBridge.Release(ctxA);
            Operations.SetMissionOpReceipt closed = tankA.SetMission(MissionType.AreaGuard);
            Check(closed.Kind == Operations.ReceiptKind.Refused
                    && closed.Status == Operations.OperationStatus.Unavailable
                    && RawCalls.Count == 0,
                "closed/released scope fails closed typed Unavailable even while another runtime stays active");
        }
        Operations.SetMissionOpReceipt afterClosed = tankA.SetMission(MissionType.AreaGuard);
        Check(afterClosed.Kind == Operations.ReceiptKind.Refused
                && afterClosed.Status == Operations.OperationStatus.InvalidArgument
                && RawCalls.Count == 0,
            "after release, a stale handle cannot fall through to the remaining active runtime");
        Operations.SetMissionOpReceipt liveB = tankB.SetMission(MissionType.AttackMove);
        Check(liveB.Kind == Operations.ReceiptKind.Accepted && RawCalls.Count == 1
                && RawCalls[0] == new RawCall(CtxB, 1009, OtherTarget, 29L),
            "the remaining live runtime still resolves by unique active runtime fallback");

        // Host-less context: its scope is explicitly unresolved and never falls back.
        var hostless = new ExtensionContext((OreoHostApi*)null);
        Techno tankHostless = hostless.Techno(TargetHandle);
        int before = RawCalls.Count;
        using (ReadModelBridgeScope.Enter(hostless))
        {
            Operations.SetMissionOpReceipt r = tankHostless.SetMission(MissionType.AreaGuard);
            Check(r.Kind == Operations.ReceiptKind.Refused && r.Status == Operations.OperationStatus.Unavailable
                    && RawCalls.Count == before,
                "host-less scope fails closed typed Unavailable without falling through to an active runtime");
        }

        // Null scope behaves like an unresolved scope, not unique-runtime fallback.
        using (ReadModelBridgeScope.Enter(null))
        {
            Operations.SetMissionOpReceipt r = tankB.SetMission(MissionType.AreaGuard);
            Check(r.Kind == Operations.ReceiptKind.Refused && r.Status == Operations.OperationStatus.Unavailable
                    && RawCalls.Count == before,
                "Enter(null) scope fails closed and never falls through to an active runtime");
        }

        // A disposed outer frame is skipped defensively; proper nesting restores inner.
        var outer = ReadModelBridgeScope.Enter(ctxB);
        var inner = ReadModelBridgeScope.Enter(ctxB);
        inner.Dispose();
        Operations.SetMissionOpReceipt restored = tankB.SetMission(MissionType.Guard);
        Check(restored.Kind == Operations.ReceiptKind.Accepted && RawCalls.Count == before + 1,
            "disposing the inner scope restores the outer frame for ambient resolution");
        outer.Dispose();
        ReadModelBridge.Release(ctxB);
    }

    private static unsafe void TestValidationAndReceiptMapping(OreoHostApi* apiA)
    {
        ResetRaw();
        var ctx = new ExtensionContext(apiA);
        Techno tank = ctx.Techno(TargetHandle);
        House house = ctx.House(7);
        using (ReadModelBridgeScope.Enter(ctx))
        {
            foreach (MissionType invalid in new[] { MissionType.None, (MissionType)32, (MissionType)100, (MissionType)254 })
            {
                Operations.SetMissionOpReceipt r = tank.SetMission(invalid);
                Check(r.Kind == Operations.ReceiptKind.Refused
                        && r.Status == Operations.OperationStatus.InvalidArgument
                        && r.Sequence == 0UL,
                    $"tank.SetMission((MissionType){(byte)invalid}) returns typed Refused/InvalidArgument");
            }
            Check(RawCalls.Count == 0, "invalid semantic missions invoke no host callback (no silent cast or wire encode)");

            // R28/G14 Modify semantic enum guards: undefined/out-of-range casts throw
            // ArgumentOutOfRangeException before any raw Modify callback is invoked.
            int modifyBefore = ModifyCalls.Count;
            int rawBeforeModify = RawCalls.Count;
            Throws<ArgumentOutOfRangeException>(() => tank.Modify((ModifierStat)0, ModifierOp.Add, 1),
                "tank.Modify((ModifierStat)0, ...) rejects undefined stat cast before host callback");
            Throws<ArgumentOutOfRangeException>(() => tank.Modify((ModifierStat)37, ModifierOp.Add, 1),
                "tank.Modify((ModifierStat)37, ...) rejects undefined stat cast before host callback");
            Throws<ArgumentOutOfRangeException>(() => tank.Modify((ModifierStat)44, ModifierOp.Add, 1),
                "tank.Modify((ModifierStat)44, ...) rejects undefined stat cast before host callback");
            Throws<ArgumentOutOfRangeException>(() => tank.Modify(ModifierStat.FirepowerMultiplier, (ModifierOp)(-1), 1),
                "tank.Modify(..., (ModifierOp)-1, ...) rejects undefined op cast before host callback");
            Throws<ArgumentOutOfRangeException>(() => tank.Modify(ModifierStat.FirepowerMultiplier, (ModifierOp)3, 1),
                "tank.Modify(..., (ModifierOp)3, ...) rejects undefined op cast before host callback");
            Check(ModifyCalls.Count == modifyBefore && RawCalls.Count == rawBeforeModify,
                "invalid Modify enum casts invoke no host callback (no raw stat/op encoding)");

            // Valid semantic Modify maps to the legacy raw callback only at the bridge.
            _rawModifyReceipt = 23;
            tank.Modify(ModifierStat.FirepowerMultiplier, ModifierOp.Multiply, 2, frames: 10, group: 3);
            Check(ModifyCalls.Count == modifyBefore + 1
                    && ModifyCalls[^1] == new RawModifyCall(CtxA, TargetHandle, 39, 1, 2, 10, 0UL, 3)
                    && RawCalls.Count == rawBeforeModify,
                "tank.Modify(FirepowerMultiplier, Multiply, 2, frames:10, group:3) reaches only Host.Modify with raw stat 39/op 1");
            _rawModifyReceipt = 1;

            Operations.SetMissionOpReceipt sleep = tank.SetMission(MissionType.Sleep);
            Operations.SetMissionOpReceipt spy = tank.SetMission(MissionType.SpyplaneOverfly);
            Check(sleep.Kind == Operations.ReceiptKind.Accepted && spy.Kind == Operations.ReceiptKind.Accepted
                    && RawCalls.Count == 2 && RawCalls[0].Value == 0L && RawCalls[1].Value == 31L,
                "assignable enum boundary values Sleep=0 and SpyplaneOverfly=31 encode to raw value words 0/31");

            int before = RawCalls.Count;
            Operations.SetMissionOpReceipt unbound = default(Techno).SetMission(MissionType.AreaGuard);
            Operations.SetOwnerOpReceipt unboundOwner = default(Techno).SetOwner(house);
            Operations.SetOwnerOpReceipt unboundHouse = tank.SetOwner(default(House));
            Operations.SetOwnerOpReceipt zeroId = tank.SetOwner(default(Bindings.HouseId));
            Check(unbound.Kind == Operations.ReceiptKind.Refused && unbound.Status == Operations.OperationStatus.InvalidArgument
                    && unboundOwner.Kind == Operations.ReceiptKind.Refused && unboundOwner.Status == Operations.OperationStatus.InvalidArgument
                    && unboundHouse.Kind == Operations.ReceiptKind.Refused && unboundHouse.Status == Operations.OperationStatus.InvalidArgument
                    && zeroId.Kind == Operations.ReceiptKind.Refused && zeroId.Status == Operations.OperationStatus.InvalidArgument
                    && RawCalls.Count == before,
                "unbound Techno/House and zero HouseId fail closed typed InvalidArgument with no host callback");

            Operations.GrantCreditsOpReceipt badLow = house.GrantCredits(0);
            Operations.GrantCreditsOpReceipt badHigh = house.GrantCredits(501);
            Operations.GrantCreditsOpReceipt unboundCredits = default(House).GrantCredits(100);
            Check(badLow.Kind == Operations.ReceiptKind.Refused && badLow.Status == Operations.OperationStatus.InvalidArgument
                    && badHigh.Kind == Operations.ReceiptKind.Refused && badHigh.Status == Operations.OperationStatus.InvalidArgument
                    && unboundCredits.Kind == Operations.ReceiptKind.Refused && unboundCredits.Status == Operations.OperationStatus.InvalidArgument
                    && RawCalls.Count == before,
                "house.GrantCredits rejects out-of-range/unbound handles as typed InvalidArgument with no Host.Action call");
            Operations.GrantCreditsOpReceipt noTable = house.GrantCredits(100);
            Check(noTable.Kind == Operations.ReceiptKind.Refused && RawCalls.Count == before,
                "house.GrantCredits maps a host without the UI command table to a typed refusal, never a throw or Executed");

            _rawReceipt = 17;
            Operations.SetMissionOpReceipt mapped = tank.SetMission(MissionType.AreaGuard);
            Check(mapped.Kind == Operations.ReceiptKind.Accepted && mapped.Sequence == 17UL
                    && mapped.Status == Operations.OperationStatus.Ok,
                "typed receipt carries the raw host receipt value as queued-only Accepted sequence");
            _rawReceipt = 1;

            _rawStatus = 3;
            Operations.SetMissionOpReceipt refused = tank.SetMission(MissionType.AreaGuard);
            Check(refused.Kind == Operations.ReceiptKind.Refused && refused.Status == Operations.OperationStatus.Refused
                    && refused.Sequence == 0UL,
                "host Action refusal maps to typed Refused/Refused sequence 0 through the ambient path");
            _rawStatus = 0;
        }
    }

    private static unsafe void TestGeneratedPrimaryOperationEncoding(OreoHostApi* apiA)
    {
        ResetRaw();
        var ctx = new ExtensionContext(apiA);
        Techno tank = ctx.Techno(TargetHandle);
        House house = ctx.House(7);
        using (ReadModelBridgeScope.Enter(ctx))
        {
            Operations.HealOpReceipt heal = tank.Heal(50);
            Check(heal.Kind == Operations.ReceiptKind.Accepted && heal.Status == Operations.OperationStatus.Ok
                    && RawCalls.Count == 1 && RawCalls[0] == new RawCall(CtxA, 1007, TargetHandle, 50L),
                "generated Techno.Heal(50) encodes Host.Action 1007/heal amount 50 via the ambient host");

            Operations.AddMoneyOpReceipt money = house.AddMoney(100);
            Check(money.Kind == Operations.ReceiptKind.Accepted && RawCalls.Count == 2
                    && RawCalls[1] == new RawCall(CtxA, 1015, unchecked((ulong)PackedOwner), 100L),
                "generated House.AddMoney(100) encodes Host.Action 1015/packed target/100 via the ambient host");

            Operations.DamageOpReceipt damage = tank.Damage(10);
            Operations.KillOpReceipt kill = tank.Kill();
            Operations.RemoveOpReceipt remove = tank.Remove();
            Operations.FireWeaponOpReceipt fire = tank.FireWeapon(1);
            Operations.AttachAnimationOpReceipt attach = tank.AttachAnimation(AnimType.FromIndex(2));
            Operations.TeleportOpReceipt teleport = tank.Teleport(MapCell.At(3, 4));
            Operations.ConvertToOpReceipt convert = tank.ConvertTo(ObjectType.FromIndex(1));
            Operations.LaunchSuperWeaponOpReceipt launch = house.LaunchSuperWeapon(2);
            Operations.AllowTypeOpReceipt allow = house.AllowType(ObjectType.FromIndex(3));
            Check(new[]
                {
                    damage.Kind, kill.Kind, remove.Kind, fire.Kind, attach.Kind,
                    teleport.Kind, convert.Kind, launch.Kind, allow.Kind,
                }.All(k => k == Operations.ReceiptKind.Accepted),
                "all generated primary-handle verbs return typed Accepted queued-only receipts");
            Check(RawCalls.Count == 11
                    && RawCalls[2] == new RawCall(CtxA, 1006, TargetHandle, 10L)
                    && RawCalls[3] == new RawCall(CtxA, 1005, TargetHandle, 0L)
                    && RawCalls[4] == new RawCall(CtxA, 1004, TargetHandle, 0L)
                    && RawCalls[5] == new RawCall(CtxA, 1000, TargetHandle, 1L)
                    && RawCalls[6] == new RawCall(CtxA, 1003, TargetHandle, 2L)
                    && RawCalls[7].Ctx == CtxA && RawCalls[7].Action == 1010 && RawCalls[7].Target == TargetHandle
                        && RawCalls[7].Value != 0L
                    && RawCalls[8] == new RawCall(CtxA, 1035, TargetHandle, 1L)
                    && RawCalls[9] == new RawCall(CtxA, 1001, unchecked((ulong)PackedOwner), 2L)
                    && RawCalls[10] == new RawCall(CtxA, 1016, unchecked((ulong)PackedOwner), 3L),
                "generated verbs encode the existing Host.Action ids/targets/value words unchanged");

            int before = RawCalls.Count;
            Operations.HealOpReceipt badHeal = tank.Heal(0);
            Operations.FireWeaponOpReceipt badSlot = tank.FireWeapon(2);
            Operations.HealOpReceipt unboundTank = default(Techno).Heal(5);
            Operations.AddMoneyOpReceipt unboundHouse = default(House).AddMoney(5);
            Throws<ArgumentOutOfRangeException>(() => tank.Modify((ModifierStat)999, ModifierOp.Add, 1),
                "generated Techno.Modify rejects undefined ModifierStat cast with ArgumentOutOfRangeException");
            Throws<ArgumentOutOfRangeException>(() => tank.Modify(ModifierStat.FirepowerMultiplier, (ModifierOp)99, 1),
                "generated Techno.Modify rejects undefined ModifierOp cast with ArgumentOutOfRangeException");
            Check(badHeal.Kind == Operations.ReceiptKind.Refused && badHeal.Status == Operations.OperationStatus.InvalidArgument
                    && badSlot.Kind == Operations.ReceiptKind.Refused && badSlot.Status == Operations.OperationStatus.InvalidArgument
                    && unboundTank.Kind == Operations.ReceiptKind.Refused && unboundTank.Status == Operations.OperationStatus.InvalidArgument
                    && unboundHouse.Kind == Operations.ReceiptKind.Refused && unboundHouse.Status == Operations.OperationStatus.InvalidArgument
                    && RawCalls.Count == before,
                "generated verbs fail closed as typed InvalidArgument for invalid/unbound arguments with zero host callbacks");

            bool unboundReadThrew = false;
            try { _ = default(Techno).Health; } catch (InvalidOperationException) { unboundReadThrew = true; }
            bool unboundHouseReadThrew = false;
            try { _ = default(House).Credits; } catch (InvalidOperationException) { unboundHouseReadThrew = true; }
            Check(unboundReadThrew && unboundHouseReadThrew,
                "generated read properties on unbound handles keep the legacy InvalidOperationException read rejection");
        }
        ReadModelBridge.Release(ctx);
    }

    private static int Main()
    {
        TestApiShape();

        // Keep the host API structs on Main's stack frame alive for the contexts.
        unsafe
        {
            OreoHostApi apiA = MakeApi(CtxA);
            OreoHostApi apiB = MakeApi(CtxB);
            TestAmbientResolutionAndLifecycle(&apiA, &apiB);
            TestClosedHostlessAndDisposedScopes(&apiA, &apiB);
            TestValidationAndReceiptMapping(&apiA);
            TestGeneratedPrimaryOperationEncoding(&apiA);
        }

        Console.WriteLine($"DOMAIN-HANDLE-API passed={_passed} failed={_failed} total={_passed + _failed}");
        if (_failed != 0)
        {
            Console.WriteLine("FAILED: " + string.Join(", ", Failures));
            return 1;
        }
        Console.WriteLine("RESULT: PASS domain primary-handle API shape and ambient lifecycle");
        return 0;
    }
}

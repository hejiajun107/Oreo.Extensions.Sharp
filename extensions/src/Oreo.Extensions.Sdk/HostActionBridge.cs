using System;
using Oreo.Extensions.Bindings;
using Oreo.Extensions.Bindings.Operations;

namespace Oreo.Extensions;

/// <summary>
/// Handwritten handle translation between the legacy SDK bootstrap value types
/// and the generated OperationModel request vocabulary. This is the only place
/// that knows how a legacy rule-table index maps onto a generated opaque handle:
/// generated <c>TypeId</c>/<c>AnimTypeId</c> reserve zero for "no type", while the
/// legacy <see cref="ObjectType.FromIndex"/> / <see cref="AnimType.FromIndex"/>
/// accept rule-table index 0 as a real index. The bridge therefore stores
/// <c>index + 1</c> in those handles and decodes it back for the raw Host callback.
/// </summary>
internal static class LocalActionHandles
{
    private const ulong RuleIndexBias = 1UL;

    /// <summary>Generated <see cref="ObjectId"/> for a legacy Techno subject handle.</summary>
    internal static ObjectId Object(ulong subject) => new(subject);

    /// <summary>Generated <see cref="ObjectId"/> for an optional modifier source (zero = none).</summary>
    internal static ObjectId OptionalObject(ulong subject) => new(subject);

    /// <summary>Generated <see cref="HouseId"/> carrying the legacy packed native house reference.</summary>
    internal static HouseId PackedHouse(long packedReference) => new(unchecked((ulong)packedReference));

    /// <summary>Generated <see cref="CellRef"/> carrying the legacy packed native cell reference.</summary>
    internal static CellRef PackedCell(long packedReference) => new(unchecked((ulong)packedReference));

    /// <summary>Generated <see cref="TypeId"/> for a legacy non-negative rule-table object type index.</summary>
    internal static TypeId Type(int ruleIndex) =>
        new(checked((ulong)ruleIndex + RuleIndexBias));

    /// <summary>Generated <see cref="AnimTypeId"/> for a legacy non-negative rule-table animation index.</summary>
    internal static AnimTypeId Animation(int ruleIndex) =>
        new(checked((ulong)ruleIndex + RuleIndexBias));

    /// <summary>Decodes a generated biased rule-index handle back to the raw legacy index.</summary>
    internal static bool TryDecodeRuleIndex(ulong handle, out int ruleIndex)
    {
        if (handle == 0UL || handle > (ulong)int.MaxValue + RuleIndexBias)
        {
            ruleIndex = 0;
            return false;
        }
        ruleIndex = (int)(handle - RuleIndexBias);
        return true;
    }
}

/// <summary>
/// RFC 0002 Phase 2: handwritten host-backed <see cref="ILocalActionHost"/> for
/// the existing engine effect path. The generated <c>LocalActionProxy</c>
/// validates mechanical ranges and builds typed requests; this bridge maps each
/// typed request to the same legacy Host <c>Action</c>/<c>Modify</c> callback
/// (raw action id, target and value bits, including the existing
/// <c>OreoRawEncoding</c> packing the engine expects) that the bootstrap SDK
/// used before migration. It queues only: a host status 0 produces an
/// <c>Accepted</c> queued-only receipt carrying the host's fixed accepted
/// receipt value (1), never an <c>Executed</c> outcome. Deep validation,
/// safe-point drain and settlement remain in the engine.
/// </summary>
internal sealed class HostLocalActionBridge : ILocalActionHost
{
    private readonly ExtensionContext _context;

    internal HostLocalActionBridge(ExtensionContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        _context = context;
    }

    public FireWeaponOpReceipt EnqueueFireWeapon(FireWeaponOpRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        return Enqueue(OreoAction.FireWeapon, request.Target.Value, request.WeaponSlot,
            FireWeaponOpReceipt.Accepted, FireWeaponOpReceipt.Refused);
    }

    public LaunchSuperWeaponOpReceipt EnqueueLaunchSuperWeapon(LaunchSuperWeaponOpRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        return Enqueue(OreoAction.LaunchSuperWeapon, request.Target.Value, request.OrderIndex,
            LaunchSuperWeaponOpReceipt.Accepted, LaunchSuperWeaponOpReceipt.Refused);
    }

    public PlayAnimationOpReceipt EnqueuePlayAnimation(PlayAnimationOpRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        // Legacy Techno.PlayAnimation read the object's current Cell property at
        // enqueue time and addressed SpawnAnim at that packed cell. Preserve the
        // same read (and its distinct failure message in the public facade).
        if (!_context.TryGetProperty(request.Target.Value, OreoProperty.Cell, out long cell))
            return PlayAnimationOpReceipt.Refused(
                OperationStatus.Unavailable,
                "The host rejected the read of the target Techno's current cell at the PlayAnimation enqueue gate.");
        if (!LocalActionHandles.TryDecodeRuleIndex(request.Animation.Value, out int animationIndex))
            return PlayAnimationOpReceipt.Refused(OperationStatus.InvalidArgument, "The animation handle carries no rule-table animation index.");
        return Enqueue(OreoAction.SpawnAnim, unchecked((ulong)cell), animationIndex,
            PlayAnimationOpReceipt.Accepted, PlayAnimationOpReceipt.Refused);
    }

    public AttachAnimationOpReceipt EnqueueAttachAnimation(AttachAnimationOpRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!LocalActionHandles.TryDecodeRuleIndex(request.Animation.Value, out int animationIndex))
            return AttachAnimationOpReceipt.Refused(OperationStatus.InvalidArgument, "The animation handle carries no rule-table animation index.");
        return Enqueue(OreoAction.AttachAnim, request.Target.Value, animationIndex,
            AttachAnimationOpReceipt.Accepted, AttachAnimationOpReceipt.Refused);
    }

    public RemoveOpReceipt EnqueueRemove(RemoveOpRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        return Enqueue(OreoAction.Remove, request.Target.Value, 0L,
            RemoveOpReceipt.Accepted, RemoveOpReceipt.Refused);
    }

    public KillOpReceipt EnqueueKill(KillOpRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        return Enqueue(OreoAction.Kill, request.Target.Value, 0L,
            KillOpReceipt.Accepted, KillOpReceipt.Refused);
    }

    public DamageOpReceipt EnqueueDamage(DamageOpRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        return Enqueue(OreoAction.Damage, request.Target.Value, request.Amount,
            DamageOpReceipt.Accepted, DamageOpReceipt.Refused);
    }

    public HealOpReceipt EnqueueHeal(HealOpRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        return Enqueue(OreoAction.Heal, request.Target.Value, request.Amount,
            HealOpReceipt.Accepted, HealOpReceipt.Refused);
    }

    public CreateObjectOpReceipt EnqueueCreateObject(CreateObjectOpRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!LocalActionHandles.TryDecodeRuleIndex(request.ObjectType.Value, out int typeIndex))
            return CreateObjectOpReceipt.Refused(OperationStatus.InvalidArgument, "The object type handle carries no rule-table type index.");
        int houseIndex = OreoRawEncoding.DecodeHouseIndex(unchecked((long)request.House.Value));
        long packed = OreoRawEncoding.CreateObjectArgument(houseIndex, typeIndex);
        return Enqueue(OreoAction.CreateObject, request.Target.Value, packed,
            CreateObjectOpReceipt.Accepted, CreateObjectOpReceipt.Refused);
    }

    public TeleportOpReceipt EnqueueTeleport(TeleportOpRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        return Enqueue(OreoAction.Teleport, request.Target.Value, unchecked((long)request.Destination.Value),
            TeleportOpReceipt.Accepted, TeleportOpReceipt.Refused);
    }

    public AddMoneyOpReceipt EnqueueAddMoney(AddMoneyOpRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        return Enqueue(OreoAction.AddMoney, request.Target.Value, request.Amount,
            AddMoneyOpReceipt.Accepted, AddMoneyOpReceipt.Refused);
    }

    public AllowTypeOpReceipt EnqueueAllowType(AllowTypeOpRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!LocalActionHandles.TryDecodeRuleIndex(request.ObjectType.Value, out int typeIndex))
            return AllowTypeOpReceipt.Refused(OperationStatus.InvalidArgument, "The object type handle carries no rule-table type index.");
        return Enqueue(OreoAction.AllowType, request.Target.Value, typeIndex,
            AllowTypeOpReceipt.Accepted, AllowTypeOpReceipt.Refused);
    }

    public ModifyOpReceipt EnqueueModify(ModifyOpRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        // Semantic enum boundary: the generated proxy already guards these, and
        // the handwritten host bridge re-checks so a directly constructed
        // request can never smuggle an undefined cast onto the raw callback.
        if (!OperationGuards.IsAssignableEnum(request.Stat, 38L, 43L)
            || !OperationGuards.IsAssignableEnum(request.Op, 0L, 2L))
        {
            return ModifyOpReceipt.Refused(
                OperationStatus.InvalidArgument,
                "Modify stat/op must be defined ModifierStat/ModifierOp members; no host callback was invoked.");
        }
        if (!_context.TryModify(
                request.Target.Value,
                (int)request.Stat,
                (int)request.Op,
                request.Value,
                request.Frames,
                request.Source.Value,
                request.Group,
                out long receipt))
        {
            return ModifyOpReceipt.Refused(
                OperationStatus.Refused,
                "The host rejected the queued Modify request at the enqueue gate (callback unavailable or host status non-zero).");
        }
        return ModifyOpReceipt.Accepted(unchecked((ulong)receipt));
    }

    public SetVarOpReceipt EnqueueSetVar(SetVarOpRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        return Enqueue(OreoAction.SetVar, (ulong)(long)request.VariableId, request.Value,
            SetVarOpReceipt.Accepted, SetVarOpReceipt.Refused);
    }

    public DetonateWarheadOpReceipt EnqueueDetonateWarhead(DetonateWarheadOpRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        return Enqueue(OreoAction.DetonateWarhead, request.Target.Value, request.Damage,
            DetonateWarheadOpReceipt.Accepted, DetonateWarheadOpReceipt.Refused);
    }

    public ConvertToOpReceipt EnqueueConvertTo(ConvertToOpRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!LocalActionHandles.TryDecodeRuleIndex(request.ObjectType.Value, out int typeIndex))
            return ConvertToOpReceipt.Refused(OperationStatus.InvalidArgument, "The object type handle carries no rule-table type index.");
        return Enqueue(OreoAction.Convert, request.Target.Value, typeIndex,
            ConvertToOpReceipt.Accepted, ConvertToOpReceipt.Refused);
    }

    /// <summary>
    /// Calls the legacy Host <c>Action</c> callback with the raw action id,
    /// target and value bits. The host writes its accepted receipt value (1) on
    /// status 0; anything else is a typed queued-only refusal. The callback
    /// never reports execution or a drain sequence.
    /// </summary>
    private T Enqueue<T>(
        int action,
        ulong target,
        long value,
        Func<ulong, T> accepted,
        Func<OperationStatus, string, T> refused)
    {
        if (!_context.TryAction(action, target, value, out long receipt))
        {
            return refused(
                OperationStatus.Refused,
                "The host rejected the queued action at the enqueue gate (callback unavailable or host status non-zero).");
        }
        return accepted(unchecked((ulong)receipt));
    }
}

public sealed unsafe partial class ExtensionContext
{
    private HostLocalActionBridge? _localActionBridge;

    /// <summary>
    /// Handwritten host-backed action boundary consumed by the generated
    /// <see cref="LocalActionProxy"/> calls in <c>TypedApi</c>.
    /// </summary>
    internal ILocalActionHost LocalActionHost => _localActionBridge ??= new HostLocalActionBridge(this);
}

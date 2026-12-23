using System;
using System.Runtime.CompilerServices;
using Oreo.Extensions.Bindings;
using Oreo.Extensions.Bindings.Operations;

namespace Oreo.Extensions;

/// <summary>
/// RFC 0002 Phase 2: handwritten host-backed <see cref="IReplicatedCommandHost"/>
/// for the frozen D21 Gate 2 <c>GrantCredits</c> command path. The generated
/// <see cref="ReplicatedCommandProxy.SubmitGrantCredits"/> validates the typed
/// request and calls this bridge, which maps it onto the exact legacy
/// <see cref="OreoUiCommandApi.Submit"/> table callback (action 1, schema 1,
/// amount, no flags, native 16-byte receipt). D21 submits to the local issuing
/// house: the legacy callback has no target parameter and the engine derives
/// issuer, source, authorization, admission, ordering and replication from its
/// runtime token. The generated request target is therefore semantic only and
/// is never packed into the raw callback.
/// </summary>
/// <remarks>
/// <para>
/// The handwritten table guard, native invocation, return/receipt fail-closed
/// normalization and <see cref="OreoStatus"/> classification moved here from
/// the old SDK facade unchanged. Normal refusals stay non-throwing typed
/// receipts; the public facade maps them back to the frozen
/// <see cref="OreoUiCommandReceipt"/> contract.
/// </para>
/// <para>
/// A generated <see cref="GrantCreditsOpReceipt"/> has no <c>Reserved</c>
/// field, a string <c>Detail</c>, and a reduced <see cref="OperationStatus"/>
/// vocabulary. To keep the frozen public receipt field-for-field exact even
/// for malformed/non-v1 host replies, receipts produced by this bridge keep
/// their exact legacy receipt and acceptance decision in private metadata keyed
/// by the generated receipt instance. The generated receipt itself still
/// carries the honest generated outcome: <c>Accepted</c> is tentative and
/// never <c>Executed</c>; every refusal is <c>Refused</c>.
/// </para>
/// </remarks>
internal sealed unsafe class HostReplicatedCommandBridge : IReplicatedCommandHost
{
    // D21's legacy callback has no target slot; the engine resolves the local
    // issuing house itself. The generated proxy only requires a nonzero
    // HouseId, so this is a semantic placeholder, not a registration index,
    // wire value, or new command/action id.
    internal static readonly HouseId LocalIssuerTarget = new(1UL);

    private static readonly ConditionalWeakTable<GrantCreditsOpReceipt, LegacyOutcome> LegacyOutcomes = new();

    private readonly ExtensionContext _context;

    internal HostReplicatedCommandBridge(ExtensionContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        _context = context;
    }

    internal static bool IsTableAvailable(ExtensionContext context) =>
        GuardTable(context, out _) == OreoStatus.Ok;

    public GrantCreditsOpReceipt SubmitGrantCredits(GrantCreditsOpRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        // Generated proxy already validates these mechanical guards; keep the
        // bridge fail-closed when invoked directly with a malformed request.
        if (request.Target.Value == 0UL ||
            request.Amount < OreoUiCommandAbi.MinGrantAmount ||
            request.Amount > OreoUiCommandAbi.MaxGrantAmount)
        {
            OreoUiCommandReceipt invalid = LocalLegacyReceipt(OreoStatus.InvalidArgument);
            return Register(
                GrantCreditsOpReceipt.Refused(
                    OperationStatus.InvalidArgument,
                    "The GrantCredits request is invalid: target house must be nonzero and amount must be in 1..=500."),
                invalid,
                accepted: false);
        }

        OreoStatus guard = GuardTable(_context, out OreoUiCommandApi* api);
        if (guard != OreoStatus.Ok)
        {
            OreoUiCommandReceipt local = LocalLegacyReceipt(guard);
            return Register(RefusedReceipt(local), local, accepted: false);
        }

        OreoUiCommandReceipt native = default;
        int returnCode;
        try
        {
            returnCode = api->Submit(
                api->Ctx,
                OreoUiCommandAbi.ActionGrantCredits,
                OreoUiCommandAbi.SchemaVersion,
                unchecked((uint)request.Amount),
                0u,
                &native);
        }
        catch (Exception)
        {
            OreoUiCommandReceipt failure = LocalLegacyReceipt(OreoStatus.Internal);
            return Register(RefusedReceipt(failure), failure, accepted: false);
        }

        OreoUiCommandReceipt legacy;
        bool accepted;
        if (returnCode != 0)
        {
            // The native return is authoritative for refusal; never report a
            // refused call as Ok because a zero-initialized receipt defaulted.
            legacy = native;
            legacy.Sequence = 0u;
            legacy.Status = Classify(returnCode);
            legacy.Detail = native.Detail;
            legacy.Reserved = native.Reserved;
            accepted = false;
        }
        else
        {
            // Both channels must agree on Ok. A host that returns 0 but writes
            // a non-Ok/unknown receipt status fails closed as that status or
            // Internal; the reserved sequence/detail/reserved fields pass through.
            OreoStatus classified = Classify((int)native.Status);
            legacy = native;
            legacy.Status = classified;
            legacy.Detail = native.Detail;
            legacy.Reserved = native.Reserved;
            accepted = classified == OreoStatus.Ok;
        }

        GrantCreditsOpReceipt generated = accepted
            ? GrantCreditsOpReceipt.Accepted(legacy.Sequence)
            : RefusedReceipt(legacy);
        return Register(generated, legacy, accepted);
    }

    /// <summary>
    /// Restores the frozen public receipt for a generated receipt. Receipts
    /// produced by <see cref="SubmitGrantCredits"/> return their exact legacy
    /// fields and acceptance decision. A receipt from another handwritten host
    /// is projected from its generated fields: Accepted/Executed with Ok is
    /// successful (Accepted is still only tentative), Refused is never
    /// successful, and non-Ok statuses map to their closest legacy value.
    /// </summary>
    internal static OreoUiCommandReceipt ToLegacyReceipt(GrantCreditsOpReceipt receipt, out bool accepted)
    {
        ArgumentNullException.ThrowIfNull(receipt);
        if (LegacyOutcomes.TryGetValue(receipt, out LegacyOutcome? outcome))
        {
            accepted = outcome.Accepted;
            return outcome.Receipt;
        }

        OreoStatus status = FromGeneratedStatus(receipt.Status);
        if (receipt.Sequence > uint.MaxValue)
        {
            // The frozen legacy receipt carries a 32-bit sequence; a foreign
            // generated host wrapping outside that range fails closed.
            accepted = false;
            return LocalLegacyReceipt(OreoStatus.Internal);
        }
        uint sequence = (uint)receipt.Sequence;
        switch (receipt.Kind)
        {
            case ReceiptKind.Accepted:
            case ReceiptKind.Executed:
                accepted = status == OreoStatus.Ok;
                break;
            case ReceiptKind.Refused:
                if (status == OreoStatus.Ok) status = OreoStatus.Refused;
                accepted = false;
                break;
            default:
                status = OreoStatus.Internal;
                sequence = 0u;
                accepted = false;
                break;
        }

        return new OreoUiCommandReceipt
        {
            Sequence = sequence,
            Status = status,
            Detail = 0,
            Reserved = 0u,
        };
    }

    internal static OreoUiCommandReceipt LocalLegacyReceipt(OreoStatus status) =>
        new()
        {
            Sequence = 0u,
            Status = status,
            Detail = 0,
            Reserved = 0u,
        };

    private static GrantCreditsOpReceipt Register(
        GrantCreditsOpReceipt generated,
        OreoUiCommandReceipt legacy,
        bool accepted)
    {
        LegacyOutcomes.Add(generated, new LegacyOutcome(legacy, accepted));
        return generated;
    }

    private static GrantCreditsOpReceipt RefusedReceipt(OreoUiCommandReceipt legacy) =>
        new(
            legacy.Sequence,
            ReceiptKind.Refused,
            ToGeneratedStatus(legacy.Status),
            DescribeLegacyStatus(legacy.Status));

    private static OperationStatus ToGeneratedStatus(OreoStatus status) => status switch
    {
        OreoStatus.Ok => OperationStatus.Ok,
        OreoStatus.InvalidArgument => OperationStatus.InvalidArgument,
        OreoStatus.Refused => OperationStatus.Refused,
        OreoStatus.Unsupported => OperationStatus.Unsupported,
        OreoStatus.Limit => OperationStatus.Limit,
        OreoStatus.VersionMismatch => OperationStatus.VersionMismatch,
        // Generated OperationStatus has no NotFound/Gone/Internal/Disabled;
        // Unavailable is the closest non-Ok generated outcome. The legacy
        // metadata above keeps the frozen public status exact.
        _ => OperationStatus.Unavailable,
    };

    private static OreoStatus FromGeneratedStatus(OperationStatus status) => status switch
    {
        OperationStatus.Ok => OreoStatus.Ok,
        OperationStatus.InvalidArgument => OreoStatus.InvalidArgument,
        OperationStatus.Refused => OreoStatus.Refused,
        OperationStatus.Limit => OreoStatus.Limit,
        OperationStatus.VersionMismatch => OreoStatus.VersionMismatch,
        OperationStatus.Unsupported => OreoStatus.Unsupported,
        OperationStatus.Unavailable => OreoStatus.Disabled,
        _ => OreoStatus.Internal,
    };

    private static string DescribeLegacyStatus(OreoStatus status) => status switch
    {
        OreoStatus.InvalidArgument => "The GrantCredits command was rejected as invalid (amount outside 1..=500, bad schema or reserved flags).",
        OreoStatus.NotFound => "The GrantCredits command was rejected because the engine could not find the target.",
        OreoStatus.Gone => "The GrantCredits command was rejected because the target is gone.",
        OreoStatus.Refused => "The engine refused the GrantCredits command (authorization, issuer, namespace or runtime window).",
        OreoStatus.Unsupported => "The UI command table or action is unsupported by this host.",
        OreoStatus.Limit => "The engine refused the GrantCredits command at a queue, capacity or cumulative grant limit.",
        OreoStatus.VersionMismatch => "The host rejected the UI command table or command schema version.",
        OreoStatus.Internal => "The UI command submission failed with an internal host error.",
        OreoStatus.Disabled => "The UI command table is disabled or unavailable.",
        _ => "The UI command submission did not succeed.",
    };

    private static OreoStatus GuardTable(ExtensionContext context, out OreoUiCommandApi* api)
    {
        api = context.UiCommandsApi;
        if (api == null)
            return OreoStatus.Disabled;
        if (api->AbiVersion != OreoUiCommandAbi.ApiVersion)
            return OreoStatus.VersionMismatch;
        if (api->StructSize < OreoUiCommandAbi.ApiStructSize)
            return OreoStatus.VersionMismatch;
        if ((api->Capabilities & OreoUiCommandAbi.CapabilityGrantCredits) == 0ul)
            return OreoStatus.Unsupported;
        if (api->Ctx == IntPtr.Zero || api->Submit == null)
            return OreoStatus.Disabled;
        return OreoStatus.Ok;
    }

    private static OreoStatus Classify(int status) => status switch
    {
        0 => OreoStatus.Ok,
        1 => OreoStatus.InvalidArgument,
        2 => OreoStatus.NotFound,
        3 => OreoStatus.Gone,
        4 => OreoStatus.Refused,
        5 => OreoStatus.Unsupported,
        6 => OreoStatus.Limit,
        7 => OreoStatus.VersionMismatch,
        8 => OreoStatus.Internal,
        9 => OreoStatus.Disabled,
        _ => OreoStatus.Internal,
    };

    private sealed class LegacyOutcome
    {
        internal LegacyOutcome(OreoUiCommandReceipt receipt, bool accepted)
        {
            Receipt = receipt;
            Accepted = accepted;
        }

        internal OreoUiCommandReceipt Receipt { get; }
        internal bool Accepted { get; }
    }
}

public sealed unsafe partial class ExtensionContext
{
    private HostReplicatedCommandBridge? _replicatedCommandBridge;

    /// <summary>
    /// Handwritten D21 host-backed command boundary consumed by the generated
    /// <see cref="ReplicatedCommandProxy"/> call in <c>UiCommands</c>.
    /// </summary>
    internal IReplicatedCommandHost ReplicatedCommandHost =>
        _replicatedCommandBridge ??= new HostReplicatedCommandBridge(this);
}

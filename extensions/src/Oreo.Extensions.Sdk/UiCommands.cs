using System;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Oreo.Extensions;

/// <summary>
/// D21 Gate 2 additive optional UI gameplay command ABI constants (v1.0).
/// This is a separate engine-to-pack table; it does not change the frozen
/// 144-byte <see cref="OreoHostApi"/> or its UI v1 capability bit.
/// </summary>
public static class OreoUiCommandAbi
{
    /// <summary>Exact table ABI version: major 1, minor 0 (<c>0x00010000</c>).</summary>
    public const uint ApiVersion = 0x00010000u;

    /// <summary>Minimum readable <c>OreoUiCommandApi</c> size (32 bytes on x64).</summary>
    public const uint ApiStructSize = 32u;

    /// <summary>Capability bit 0: <c>GrantCredits</c> submission is offered.</summary>
    public const ulong CapabilityGrantCredits = 1UL << 0;

    /// <summary>Wire/API action id 1: engine-owned <c>GrantCredits</c>.</summary>
    public const uint ActionGrantCredits = 1u;

    /// <summary>Schema version carried by the command and accepted by the API.</summary>
    public const uint SchemaVersion = 1u;

    /// <summary>Smallest legal grant amount.</summary>
    public const int MinGrantAmount = 1;

    /// <summary>Largest legal single grant amount.</summary>
    public const int MaxGrantAmount = 500;

    /// <summary>Receipt written by the engine's submit callback.</summary>
    public const uint ReceiptSize = 16u;

    /// <summary>
    /// Validates the managed mirrors against the documented C layout. Called by
    /// generated bind glue before attaching a table and by the facade.
    /// </summary>
    public static void VerifyLayout()
    {
        if (Unsafe.SizeOf<OreoUiCommandReceipt>() != (int)ReceiptSize)
            throw new InvalidOperationException("ABI size mismatch for OreoUiCommandReceipt: expected 16, got " + Unsafe.SizeOf<OreoUiCommandReceipt>());
        if ((long)Marshal.OffsetOf<OreoUiCommandReceipt>(nameof(OreoUiCommandReceipt.Sequence)) != 0)
            throw new InvalidOperationException("ABI offset mismatch for OreoUiCommandReceipt.Sequence: expected 0");
        if ((long)Marshal.OffsetOf<OreoUiCommandReceipt>(nameof(OreoUiCommandReceipt.Status)) != 4)
            throw new InvalidOperationException("ABI offset mismatch for OreoUiCommandReceipt.Status: expected 4");
        if ((long)Marshal.OffsetOf<OreoUiCommandReceipt>(nameof(OreoUiCommandReceipt.Detail)) != 8)
            throw new InvalidOperationException("ABI offset mismatch for OreoUiCommandReceipt.Detail: expected 8");
        if ((long)Marshal.OffsetOf<OreoUiCommandReceipt>(nameof(OreoUiCommandReceipt.Reserved)) != 12)
            throw new InvalidOperationException("ABI offset mismatch for OreoUiCommandReceipt.Reserved: expected 12");
        if (Unsafe.SizeOf<OreoUiCommandApi>() != (int)ApiStructSize)
            throw new InvalidOperationException("ABI size mismatch for OreoUiCommandApi: expected 32, got " + Unsafe.SizeOf<OreoUiCommandApi>());
        if ((long)Marshal.OffsetOf<OreoUiCommandApi>(nameof(OreoUiCommandApi.AbiVersion)) != 0)
            throw new InvalidOperationException("ABI offset mismatch for OreoUiCommandApi.AbiVersion: expected 0");
        if ((long)Marshal.OffsetOf<OreoUiCommandApi>(nameof(OreoUiCommandApi.StructSize)) != 4)
            throw new InvalidOperationException("ABI offset mismatch for OreoUiCommandApi.StructSize: expected 4");
        if ((long)Marshal.OffsetOf<OreoUiCommandApi>(nameof(OreoUiCommandApi.Capabilities)) != 8)
            throw new InvalidOperationException("ABI offset mismatch for OreoUiCommandApi.Capabilities: expected 8");
        if ((long)Marshal.OffsetOf<OreoUiCommandApi>(nameof(OreoUiCommandApi.Ctx)) != 16)
            throw new InvalidOperationException("ABI offset mismatch for OreoUiCommandApi.Ctx: expected 16");
        if ((long)Marshal.OffsetOf<OreoUiCommandApi>(nameof(OreoUiCommandApi.Submit)) != 24)
            throw new InvalidOperationException("ABI offset mismatch for OreoUiCommandApi.Submit: expected 24");
    }
}

/// <summary>
/// Managed mirror of the 16-byte native <c>OreoUiCommandReceipt</c>.
/// <see cref="Status"/> is an <see cref="OreoStatus"/>; <see cref="Detail"/> is
/// reserved as zero in v1; <see cref="Reserved"/> is zero. Sequence zero means
/// no sequence was reserved (refused locally or by the engine).
/// </summary>
[StructLayout(LayoutKind.Sequential)]
public struct OreoUiCommandReceipt
{
    /// <summary>Tentative engine-assigned per-source sequence; 0 when refused.</summary>
    public uint Sequence;

    /// <summary>Typed outcome; <see cref="OreoStatus.Ok"/> means accepted for next-frame OutList admission, not executed.</summary>
    public OreoStatus Status;

    /// <summary>Optional refusal detail; 0 in v1.</summary>
    public int Detail;

    /// <summary>Reserved; must be 0 in v1.</summary>
    public uint Reserved;
}

/// <summary>
/// Managed mirror of the 32-byte engine-owned <c>OreoUiCommandApi</c>.
/// Generated packs receive a pointer only from <c>oreo_ext_bind_ui_commands</c>
/// and must not construct or outlive it. The table is separate from
/// <see cref="OreoHostApi"/>.
/// </summary>
[StructLayout(LayoutKind.Sequential)]
public unsafe struct OreoUiCommandApi
{
    public uint AbiVersion;
    public uint StructSize;
    public ulong Capabilities;
    public IntPtr Ctx;
    public delegate* unmanaged[Cdecl]<IntPtr, uint, uint, uint, uint, OreoUiCommandReceipt*, int> Submit;
}

/// <summary>
/// Guarded D21 Gate 2 facade over the optional engine-owned UI gameplay
/// command table. Obtain it through <see cref="ExtensionContext.UiCommands"/>.
/// <para>
/// This facade exists only when a new pack exporting
/// <c>oreo_ext_bind_ui_commands</c> is loaded by a host that offers the table
/// and the generated bind glue attaches it. Legacy hosts never call bind, so
/// <see cref="IsAvailable"/> is false and every attempt returns
/// <see cref="OreoStatus.Disabled"/> without dereferencing a pointer. An
/// unmodified legacy pack is unaffected and keeps using its existing Host API.
/// </para>
/// <para>
/// The guard checks, in order: non-null table pointer (<c>Disabled</c>),
/// exact <see cref="OreoUiCommandAbi.ApiVersion"/> (<c>VersionMismatch</c>),
/// <c>StructSize &gt;= 32</c> (<c>VersionMismatch</c>), capability bit 0
/// (<c>Unsupported</c>), then non-null <c>Ctx</c> and <c>Submit</c>
/// (<c>Disabled</c>). Invalid amounts are rejected locally with
/// <c>InvalidArgument</c> without calling the host. The engine still validates
/// schema/action/amount/flags/runtime window/namespace and can return
/// <c>Refused</c>, <c>Limit</c>, <c>VersionMismatch</c>, <c>Unsupported</c> or
/// <c>InvalidArgument</c>.
/// </para>
/// <para>
/// <b>Accepted is not executed.</b> The engine callback runs inside the
/// read-only FrameEnd window, queues the intent and returns a tentative
/// receipt. It drains the intent into the ordinary local OutList only after
/// FrameEnd dispatch returns. Read authoritative credits through existing
/// <see cref="House.Credits"/> (Host Get property 82) in a later
/// <c>OnFrame</c>; never infer success from the receipt alone or add a local
/// optimistic credit write. This facade never writes simulation state.
/// </para>
/// </summary>
public sealed unsafe class ExtensionUiCommands
{
    private readonly ExtensionContext _context;

    static ExtensionUiCommands()
    {
        OreoUiCommandAbi.VerifyLayout();
    }

    internal ExtensionUiCommands(ExtensionContext context)
    {
        _context = context ?? throw new ArgumentNullException(nameof(context));
    }

    /// <summary>
    /// True only when the bound table passes the full v1 guard. False on a
    /// legacy host (no bind), an old CoreCLR bridge that does not forward bind,
    /// or a malformed/unsupported table.
    /// </summary>
    public bool IsAvailable => Guard(out _) == OreoStatus.Ok;

    /// <summary>
    /// Requests one engine-owned <c>GrantCredits</c> of <paramref name="amount"/>
    /// authoritative credits to the local issuing House. The amount must be in
    /// 1..=500; out-of-range values return <c>false</c> with an
    /// <see cref="OreoStatus.InvalidArgument"/> receipt and invoke no callback.
    /// <paramref name="receipt"/> is always written. The return value is true
    /// only when both the native call status and receipt status are
    /// <see cref="OreoStatus.Ok"/> (sequence reserved, intent queued for the
    /// post-dispatch OutList drain). Any other status is a typed refusal; normal
    /// refusals do not throw. Authoritative success is observed later through
    /// <see cref="House.Credits"/>.
    /// </summary>
    public bool TryGrantCredits(int amount, out OreoUiCommandReceipt receipt)
    {
        if (amount < OreoUiCommandAbi.MinGrantAmount || amount > OreoUiCommandAbi.MaxGrantAmount)
        {
            receipt = LocalReceipt(OreoStatus.InvalidArgument);
            return false;
        }
        return TrySubmit(
            OreoUiCommandAbi.ActionGrantCredits,
            OreoUiCommandAbi.SchemaVersion,
            (uint)amount,
            0u,
            out receipt);
    }

    /// <summary>
    /// Throwing convenience wrapper around <see cref="TryGrantCredits"/>.
    /// Returns the accepted (tentative) receipt; throws
    /// <see cref="UiHostException"/> carrying the typed status on refusal.
    /// </summary>
    public OreoUiCommandReceipt GrantCredits(int amount)
    {
        if (!TryGrantCredits(amount, out var receipt))
        {
            throw new UiHostException(
                receipt.Status,
                $"GrantCredits({amount}) was refused with status {receipt.Status} ({(int)receipt.Status}).");
        }
        return receipt;
    }

    /// <summary>
    /// Single guarded native call. Local schema/action/flags/amount checks are
    /// deliberately redundant with the engine's checks: the SDK refuses values
    /// outside the v1 <c>GrantCredits</c> contract before any pointer call.
    /// </summary>
    private bool TrySubmit(
        uint actionId,
        uint schemaVersion,
        uint arg0,
        uint flags,
        out OreoUiCommandReceipt receipt)
    {
        receipt = default;
        var guard = Guard(out var api);
        if (guard != OreoStatus.Ok)
        {
            receipt = LocalReceipt(guard);
            return false;
        }
        if (actionId != OreoUiCommandAbi.ActionGrantCredits)
        {
            receipt = LocalReceipt(OreoStatus.Unsupported);
            return false;
        }
        if (schemaVersion != OreoUiCommandAbi.SchemaVersion)
        {
            receipt = LocalReceipt(OreoStatus.VersionMismatch);
            return false;
        }
        if (flags != 0u)
        {
            receipt = LocalReceipt(OreoStatus.InvalidArgument);
            return false;
        }
        if (arg0 < (uint)OreoUiCommandAbi.MinGrantAmount || arg0 > (uint)OreoUiCommandAbi.MaxGrantAmount)
        {
            receipt = LocalReceipt(OreoStatus.InvalidArgument);
            return false;
        }

        OreoUiCommandReceipt native = default;
        int returnCode;
        try
        {
            returnCode = api->Submit(
                api->Ctx,
                actionId,
                schemaVersion,
                arg0,
                flags,
                &native);
        }
        catch (Exception)
        {
            receipt = LocalReceipt(OreoStatus.Internal);
            return false;
        }

        if (returnCode != 0)
        {
            // The native return is authoritative for refusal; never report a
            // refused call as Ok because a zero-initialized receipt defaulted.
            receipt = native;
            receipt.Sequence = 0u;
            receipt.Status = Classify(returnCode);
            receipt.Detail = native.Detail;
            receipt.Reserved = native.Reserved;
            return false;
        }

        // Both channels must agree on Ok. A host that returns 0 but writes a
        // non-Ok/unknown receipt status fails closed as that status/Internal.
        var classified = Classify((int)native.Status);
        receipt = native;
        receipt.Status = classified;
        receipt.Detail = native.Detail;
        receipt.Reserved = native.Reserved;
        return classified == OreoStatus.Ok;
    }

    private OreoStatus Guard(out OreoUiCommandApi* api)
    {
        api = _context.UiCommandsApi;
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

    private static OreoUiCommandReceipt LocalReceipt(OreoStatus status) =>
        new OreoUiCommandReceipt
        {
            Sequence = 0u,
            Status = status,
            Detail = 0,
            Reserved = 0u,
        };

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
}

public sealed unsafe partial class ExtensionContext
{
    private OreoUiCommandApi* _uiCommandsApi;
    private ExtensionUiCommands? _uiCommands;

    /// <summary>
    /// D21 Gate 2: guarded facade for the optional engine-owned UI gameplay
    /// command table. Always non-null; <see cref="ExtensionUiCommands.IsAvailable"/>
    /// is false on a legacy host. Existing <see cref="Ui"/> and all
    /// <see cref="OreoHostApi"/> guards are unchanged.
    /// </summary>
    public ExtensionUiCommands UiCommands => _uiCommands ??= new ExtensionUiCommands(this);

    /// <summary>
    /// Generated runtime glue only: attaches the table received from
    /// <c>oreo_ext_bind_ui_commands</c>. The pointer remains owned by the engine
    /// for the runtime lifetime; this context never frees it. Ordinary mods
    /// should consume <see cref="UiCommands"/> instead of calling this.
    /// </summary>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public void AttachUiCommands(OreoUiCommandApi* api)
    {
        OreoUiCommandAbi.VerifyLayout();
        _uiCommandsApi = api;
    }

    internal OreoUiCommandApi* UiCommandsApi => _uiCommandsApi;
}

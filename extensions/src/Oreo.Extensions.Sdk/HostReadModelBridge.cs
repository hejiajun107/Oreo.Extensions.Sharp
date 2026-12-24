using System;
using System.Threading;
using Oreo.Extensions.Bindings;
using Oreo.Extensions.Bindings.Generated;

namespace Oreo.Extensions;

/// <summary>
/// Handwritten host bridge (RFC 0002 R25) between the generated canonical
/// read model in <c>Oreo.Extensions.Bindings</c> and the native
/// <see cref="OreoHostApi"/> owned by an <see cref="ExtensionContext"/>.
/// </summary>
/// <remarks>
/// <para>
/// The generated handles (for example <see cref="Oreo.Extensions.Bindings.Techno"/>,
/// <see cref="Oreo.Extensions.Bindings.House"/>, <see cref="Oreo.Extensions.Bindings.Art"/>
/// and <see cref="Oreo.Extensions.Bindings.Transport"/>) contain no field maps:
/// each read flows through the generated fillers into the internal
/// <c>IReadModelPort</c>. This file supplies that port's handwritten routing
/// and status translation only.
/// </para>
/// <para>
/// Round 86 (single provider + lifecycle): there is exactly one process-wide
/// provider, <see cref="HostReadModelRouter"/>, installed once into the
/// generated <c>ReadModelRuntime.Port</c>. Bind is no longer process-wide
/// <c>last-wins</c>: each <see cref="ExtensionContext"/> constructed with a
/// non-null host joins the runtime entry keyed by that host pointer and
/// receives its own lease; every context of one runtime shares that entry's
/// single <see cref="HostReadModelPort"/>. Canonical reads resolve through the
/// ambient <see cref="ReadModelBridgeScope"/> entered by generated dispatch,
/// or through the unique active runtime when no scope is active; zero or
/// multiple active runtimes (and closed/stale contexts) fail closed as
/// <c>HostUnavailable</c> without invoking any host callback. As with every
/// <see cref="ExtensionContext"/> member, a context must not be used after its
/// host/runtime has been shut down; generated runtimes release each context's
/// lease during shutdown before clearing their context fields.
/// </para>
/// </remarks>
internal static class HostReadModelBridge
{
    static HostReadModelBridge()
    {
        // Single provider installation: this is the only assignment to the
        // generated static Port slot in the whole SDK. Context binding only
        // registers leases with the already-installed router.
        ReadModelRuntime.Port = HostReadModelRouter.Instance;
    }

    /// <summary>
    /// Registers <paramref name="context"/> with the single router. All
    /// contexts of one runtime (same host pointer) join one runtime entry and
    /// share its port. A context constructed without a host is marked closed
    /// and never registers; canonical reads through it fail closed.
    /// </summary>
    internal static void Bind(ExtensionContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (!context.HasHost)
        {
            context.MarkReadModelClosed();
            return;
        }
        HostReadModelRouter.Instance.Register(context);
    }

    /// <summary>Releases the context's lease (idempotent). See <see cref="ReadModelBridge.Release"/>.</summary>
    internal static void Release(ExtensionContext? context)
    {
        if (context is null) return;
        HostReadModelRouter.Instance.Release(context);
    }

    /// <summary>Lease snapshot for a new ambient scope; null for a closed/host-less context.</summary>
    internal static HostReadModelLease? LeaseForScope(ExtensionContext? context)
    {
        if (context is null) return null;
        return context.LeaseForScope();
    }
}

public sealed partial class ExtensionContext
{
    private HostReadModelLease? _readModelLease;
    private int _readModelClosed;

    internal bool IsReadModelClosed => Volatile.Read(ref _readModelClosed) != 0;

    internal void MarkReadModelClosed() => Volatile.Write(ref _readModelClosed, 1);

    internal bool TryMarkReadModelClosed() => Interlocked.Exchange(ref _readModelClosed, 1) == 0;

    internal void AttachReadModelLease(HostReadModelLease lease) => _readModelLease = lease;

    internal HostReadModelLease? TakeReadModelLease()
    {
        HostReadModelLease? lease = _readModelLease;
        _readModelLease = null;
        return lease;
    }

    internal HostReadModelLease? LeaseForScope()
    {
        if (Volatile.Read(ref _readModelClosed) != 0) return null;
        return _readModelLease;
    }
}

/// <summary>
/// Handwritten <see cref="IReadModelPort"/> over the existing Host callbacks.
/// It uses <c>Get</c> for Reader properties and house credits, the category-5
/// <c>IniValue</c> channel for ART cameo-family presence, the documented
/// roster window constants, and reports the families with no host channel yet
/// honestly as unsupported.
/// </summary>
internal sealed class HostReadModelPort : IReadModelPort
{
    private const uint TypeTextCategory = 5;
    private const int HouseCreditsProperty = OreoProperty.Money;
    private const int RosterSlotFirstConstant = 300;
    private const int RosterSlotCountConstant = 128;
    private const ulong HouseReferenceBit = 1UL << 47;

    private readonly ExtensionContext _context;

    internal HostReadModelPort(ExtensionContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        _context = context;
    }

    /// <summary>
    /// Reads a generic Reader Host property through the host <c>Get</c>
    /// callback with the target's subject handle. A successful host read is
    /// carried as the raw signed 64-bit value; the generated conversion then
    /// performs any narrowing, float-bit reinterpretation or boolean
    /// conversion, so this bridge never masks, clamps or reinterprets payloads.
    /// </summary>
    public ValueSlot ReadReaderProperty(ReadTarget target, int propertyId)
    {
        int status = _context.HostGetRawProperty(target.Subject, propertyId, out long value);
        if (status == 0) return ValueSlot.PresentI64(value);
        return ValueSlot.FromStatus(MapHostGetStatus(status));
    }

    /// <summary>
    /// Reads a generic resolved object-type field. The current Host API has
    /// no arbitrary type-name-hash numeric type read (the Reader IDs 251..254
    /// cover only the individual Techno metadata fields), so this family
    /// answers <see cref="ReadStatus.Unsupported"/> honestly instead of
    /// synthesizing a zero or reinterpreting Reader IDs. A later native host
    /// type-field bridge can replace this arm without changing the generated
    /// contract or any caller.
    /// </summary>
    public ValueSlot ReadTypeField(ReadTarget target, ReadTypeField field) =>
        ValueSlot.FromStatus(ReadStatus.Unsupported);

    /// <summary>The current Host API exposes weapon fields through the typed
    /// rules channel only; this bridge has no closed weapon-field Host read
    /// yet, so it reports Unsupported rather than fabricating a value.</summary>
    public ValueSlot ReadWeaponField(ReadTarget target, ReadWeaponField field) =>
        ValueSlot.FromStatus(ReadStatus.Unsupported);

    /// <summary>No closed warhead-field Host read channel exists in this bridge yet.</summary>
    public ValueSlot ReadWarheadField(ReadTarget target, ReadWarheadField field) =>
        ValueSlot.FromStatus(ReadStatus.Unsupported);

    /// <summary>No closed projectile-field Host read channel exists in this bridge yet.</summary>
    public ValueSlot ReadProjectileField(ReadTarget target, ReadProjectileField field) =>
        ValueSlot.FromStatus(ReadStatus.Unsupported);

    /// <summary>No closed anim-field Host read channel exists in this bridge yet.</summary>
    public ValueSlot ReadAnimField(ReadTarget target, ReadAnimField field) =>
        ValueSlot.FromStatus(ReadStatus.Unsupported);

    /// <summary>No closed map-cell-field Host read channel exists in this bridge yet.</summary>
    public ValueSlot ReadMapCellField(ReadTarget target, ReadMapCellField field) =>
        ValueSlot.FromStatus(ReadStatus.Unsupported);

    /// <summary>
    /// Reads whether the resolved ART entry provides a cameo-family option via
    /// the existing category-5 Host <c>IniValue</c> channel keyed by
    /// <c>target.TypeNameHash</c>. Found/non-empty is present-true; Missing
    /// (including an explicit empty value, which the INI channel does not
    /// retain) is present-false for presence semantics. Channel failures are
    /// propagated as non-Present statuses rather than reported as absence.
    /// </summary>
    public ValueSlot ReadArtPresence(ReadTarget target, ReadArtField field)
    {
        string? key = field switch
        {
            ReadArtField.Cameo => "Cameo",
            ReadArtField.AltCameo => "AltCameo",
            ReadArtField.CameoPcx => "CameoPCX",
            ReadArtField.AltCameoPcx => "AltCameoPCX",
            ReadArtField.CameoPicture => "CameoPicture",
            ReadArtField.AltCameoPicture => "AltCameoPicture",
            _ => null,
        };
        if (key is null) return ValueSlot.FromStatus(ReadStatus.InvalidArgument);

        OreoIniReadStatus status = _context.TryReadIniValue(
            TypeTextCategory,
            target.TypeNameHash,
            key,
            out string value);
        return status switch
        {
            OreoIniReadStatus.Found => ValueSlot.PresentBool(value.Length != 0),
            OreoIniReadStatus.Missing => ValueSlot.PresentBool(false),
            OreoIniReadStatus.HostUnavailable => ValueSlot.FromStatus(ReadStatus.HostUnavailable),
            // ReadStatus has no RulesUnavailable member; the closest honest
            // outcome for "the host cannot serve rules at this call site" is
            // HostUnavailable, never a false presence answer.
            OreoIniReadStatus.RulesUnavailable => ValueSlot.FromStatus(ReadStatus.HostUnavailable),
            OreoIniReadStatus.AccessRefused => ValueSlot.FromStatus(ReadStatus.AccessRefused),
            OreoIniReadStatus.InvalidArgument => ValueSlot.FromStatus(ReadStatus.InvalidArgument),
            _ => ValueSlot.FromStatus(ReadStatus.HostUnavailable),
        };
    }

    /// <summary>
    /// Reads the authoritative house credits through Host <c>Get</c> property
    /// 82 (<c>Money</c>) on the packed house reference. The generated model's
    /// house handle is either the packed reference (as returned by Reader 1 /
    /// <c>Techno.Owner</c>) or a plain registration index; both are accepted.
    /// The raw signed 64-bit credits value is preserved.
    /// </summary>
    public ValueSlot ReadHouseCredits(ReadTarget target)
    {
        if (!TryHouseReference(target.HouseId, out ulong houseReference))
            return ValueSlot.FromStatus(ReadStatus.InvalidArgument);
        int status = _context.HostGetRawProperty(houseReference, HouseCreditsProperty, out long credits);
        if (status == 0) return ValueSlot.PresentI64(credits);
        return ValueSlot.FromStatus(MapHostGetStatus(status));
    }

    /// <summary>
    /// Reports the documented engine roster window constants (first slot 300,
    /// 128 slots; the same values the native Host Get IDs 300..427 implement).
    /// </summary>
    public ValueSlot ReadConstant(ReadTarget target, ReadConstantName name) => name switch
    {
        ReadConstantName.RosterSlotFirst => ValueSlot.PresentI64(RosterSlotFirstConstant),
        ReadConstantName.RosterSlotCount => ValueSlot.PresentI64(RosterSlotCountConstant),
        _ => ValueSlot.FromStatus(ReadStatus.InvalidArgument),
    };

    /// <summary>
    /// Reads one bounded passenger roster slot through the legacy Host
    /// <c>Get</c> property id <c>PassengerSlotFirst + index</c> (300 + index,
    /// ids 300..427). The generic port only accepts the 128-slot window; any
    /// index outside it is rejected without issuing a host callback. Host
    /// outcomes keep their native status mapping (Present/Gone/Unsupported/
    /// AccessRefused/...) and are never turned into a zero subject.
    /// </summary>
    public ValueSlot ReadRosterSlot(ReadTarget target, uint index)
    {
        if (index >= (uint)RosterSlotCountConstant)
            return ValueSlot.FromStatus(ReadStatus.InvalidArgument);
        int status = _context.HostGetRawProperty(
            target.Subject,
            RosterSlotFirstConstant + (int)index,
            out long subject);
        if (status == 0) return ValueSlot.PresentI64(subject);
        return ValueSlot.FromStatus(MapHostGetStatus(status));
    }

    /// <summary>No registered custom source families exist in this bridge.</summary>
    public ValueSlot ReadCustom(ReadTarget target, uint customId, string arg) =>
        ValueSlot.FromStatus(ReadStatus.Unsupported);

    private static bool TryHouseReference(ulong houseId, out ulong houseReference)
    {
        houseReference = 0;
        if (houseId == 0UL) return false; // zero means "no house"
        if ((houseId & HouseReferenceBit) != 0UL)
        {
            // Already a packed native house reference: only bit 47 may be set
            // above the 16-bit registration index for canonical handles.
            if ((houseId >> 48) != 0UL || (houseId & ~(HouseReferenceBit | 0xFFFFUL)) != 0UL)
                return false;
            houseReference = houseId;
            return true;
        }
        // Plain registration index (bounded by the 16-bit house-reference ABI).
        if (houseId > 0xFFFFUL) return false;
        houseReference = unchecked((ulong)OreoRawEncoding.HouseReference((uint)houseId));
        return true;
    }

    /// <summary>
    /// Maps a native Host <c>Get</c> status to the generated ReadStatus.
    /// Native outcomes: 0 OK; 1 null output/bad argument; 2 no world (or no
    /// rules for some properties); 3 gone (missing entity, house or roster
    /// slot); 4 unsupported property or semantically unsupported read; 5 the
    /// host could not resolve the entity's owning house; 7 world access refused.
    /// Unrecognized or negative codes are host failures, never Present.
    /// </summary>
    private static ReadStatus MapHostGetStatus(int status) => status switch
    {
        0 => ReadStatus.Present,
        1 => ReadStatus.InvalidArgument,
        2 => ReadStatus.HostUnavailable,
        3 => ReadStatus.Gone,
        4 => ReadStatus.Unsupported,
        5 => ReadStatus.HostUnavailable,
        7 => ReadStatus.AccessRefused,
        _ => ReadStatus.HostUnavailable,
    };
}

public sealed unsafe partial class ExtensionContext
{
    /// <summary>
    /// Round 86 (R25): invokes the Host <c>Get</c> callback and returns its
    /// raw native status code with the unmodified signed 64-bit payload. A
    /// missing host or callback returns <see cref="HostGetUnavailable"/>;
    /// otherwise the status is exactly what the host returned.
    /// </summary>
    internal int HostGetRawProperty(ulong subject, int property, out long value)
    {
        value = 0;
        if (_host == null || _host->Get == null) return HostGetUnavailable;
        long result = 0;
        int status = _host->Get(_host->Ctx, subject, property, &result);
        value = result;
        return status;
    }

    /// <summary>Sentinel for <see cref="HostGetRawProperty"/> when no host callback exists.</summary>
    internal const int HostGetUnavailable = int.MinValue;
}

using System;
using System.Collections.Generic;

namespace Oreo.Extensions;

/// <summary>Typed status on a <see cref="LocalPresentationReceipt"/> (schema <c>OreoLocalPresentation.Status*</c>).</summary>
public enum LocalPresentationStatus : uint
{
    /// <summary>The contribution set was authorized, validated and accepted by the host mailbox.</summary>
    Accepted = 0,
    /// <summary>The request was refused; <see cref="LocalPresentationReceipt.Reason"/> says why.</summary>
    Refused = 2,
}

/// <summary>Typed reason on a <see cref="LocalPresentationReceipt"/> (schema <c>OreoLocalPresentation.Reason*</c>).</summary>
public enum LocalPresentationReason : uint
{
    /// <summary>No refusal; accepted requests use this reason.</summary>
    None = 0,
    /// <summary>A zero subject ID, duplicate subject, reserved RGB high byte, unknown flag or out-of-range intensity.</summary>
    InvalidArgument = 1,
    /// <summary>The calling runtime token is zero/unknown or the runtime was unloaded.</summary>
    NotAuthorized = 2,
    /// <summary>No local active battlefield surface is live (shell, pause/menu/modal/load/replay/watcher); a non-empty set is refused, a clear is accepted.</summary>
    Inactive = 3,
    /// <summary>The contribution list exceeds <see cref="OreoLocalPresentation.MaxSubjects"/>.</summary>
    Limit = 4,
    /// <summary>The local presentation host bridge is unavailable (guard rejected the host).</summary>
    Unavailable = 5,
}

/// <summary>
/// One generic per-subject local presentation contribution (C5). It changes
/// only how the local viewer's presentation draws the object; it is never
/// written to the simulation, its hash, saves, replays or the network.
/// <para>
/// <see cref="TintRgb"/> is <c>0x00RRGGBB</c>. Its RGB565 word is ORed into
/// the object's custom tint word exactly as a WASM module decoration's tint
/// is (black adds no colour). <see cref="IntensityMilli"/> is a signed
/// additive intensity in thousandths: <c>1000</c> adds one full unit and
/// <c>-250</c> dims by a quarter. <see cref="Hidden"/> suppresses the body
/// draw on this screen only; the object stays selected and clickable.
/// </para>
/// <para>
/// A contribution with no colour, zero intensity and <c>Hidden == false</c> is
/// neutral: it is accepted but cannot change a pixel or hold a redraw key.
/// </para>
/// </summary>
public readonly record struct LocalPresentationContribution(
    ulong Subject,
    uint TintRgb,
    int IntensityMilli,
    bool Hidden = false)
{
    /// <summary>Intensity in thousandths of one full additive custom-tint unit.</summary>
    public const int FullIntensityMilli = 1000;

    /// <summary>True when this contribution adds a colour word or intensity.</summary>
    public bool HasTint => TintRgb != 0 || IntensityMilli != 0;

    /// <summary>Signed additive intensity in full units (<see cref="IntensityMilli"/> / 1000).</summary>
    public double Intensity => IntensityMilli / 1000.0;

    /// <summary>Adds a colour tint and/or additive intensity (thousandths; 1000 = one full unit).</summary>
    public static LocalPresentationContribution Tint(ulong subject, uint tintRgb, int intensityMilli = 0) =>
        new(subject, tintRgb, intensityMilli, false);

    /// <summary>Adds only additive brightness/dim (thousandths; 1000 = one full unit), with a black colour word.</summary>
    public static LocalPresentationContribution Brightness(ulong subject, int intensityMilli) =>
        new(subject, 0, intensityMilli, false);

    /// <summary>Combines a colour/intensity contribution with body hiding on one subject.</summary>
    public static LocalPresentationContribution TintAndHide(ulong subject, uint tintRgb, int intensityMilli = 0) =>
        new(subject, tintRgb, intensityMilli, true);

    /// <summary>Hides the object's body on this screen only.</summary>
    public static LocalPresentationContribution Hide(ulong subject) => new(subject, 0, 0, true);
}

/// <summary>
/// Typed receipt returned synchronously by <see cref="ExtensionLocalPresentation.Apply"/>,
/// <see cref="ExtensionLocalPresentation.Tint"/> and
/// <see cref="ExtensionLocalPresentation.Hide"/>. <see cref="Generation"/> is
/// the host's monotonic local-presentation redraw generation after the call:
/// it advances only when the effective local picture changed, so a pulse that
/// changes a tint, intensity or hidden bit forces the still battlefield to
/// repaint while the simulation stands still, and re-applying identical
/// content does not.
/// </summary>
public readonly record struct LocalPresentationReceipt(
    LocalPresentationStatus Status,
    LocalPresentationReason Reason,
    ulong Generation,
    ulong Epoch)
{
    /// <summary>True when the contribution set was authorized and accepted.</summary>
    public bool IsAccepted => Status == LocalPresentationStatus.Accepted;
    /// <summary>True when the request was refused.</summary>
    public bool IsRefused => Status == LocalPresentationStatus.Refused;
    /// <summary>True for Accepted; false only for Refused.</summary>
    public bool Succeeded => Status != LocalPresentationStatus.Refused;
}

/// <summary>
/// One read of this runtime's accepted local presentation contributions
/// (<see cref="ExtensionLocalPresentation.GetState"/>). <see cref="Generation"/>
/// is the redraw token the still-frame gate carries while contributions are
/// active; <see cref="Active"/> reports whether the local battlefield scope is
/// live. Entries are returned in ascending subject order and exclude neutral
/// contributions the host did not retain.
/// </summary>
public sealed class LocalPresentationSnapshot
{
    private readonly LocalPresentationContribution[] _entries;

    internal LocalPresentationSnapshot(ulong generation, ulong epoch, uint flags, LocalPresentationContribution[] entries)
    {
        Generation = generation;
        Epoch = epoch;
        Flags = flags;
        _entries = entries;
        Entries = Array.AsReadOnly(entries);
    }

    /// <summary>An empty inactive snapshot (generation/epoch zero); also the default of failed <c>Try*</c> reads.</summary>
    public static LocalPresentationSnapshot Empty { get; } = new(0, 0, 0, Array.Empty<LocalPresentationContribution>());

    /// <summary>Monotonic redraw generation of the effective local presentation. Advances on every effective change, prune, unload or teardown.</summary>
    public ulong Generation { get; }

    /// <summary>Monotonic scope epoch: bumps on active/inactive transitions, scenario epoch changes and teardown.</summary>
    public ulong Epoch { get; }

    /// <summary>Raw info flags: bit 0 (<see cref="OreoLocalPresentation.InfoFlagActive"/>) when the local battlefield scope is live.</summary>
    public uint Flags { get; }

    /// <summary>This runtime's accepted contributions in ascending subject order.</summary>
    public IReadOnlyList<LocalPresentationContribution> Entries { get; }

    /// <summary>Number of accepted contributions.</summary>
    public int Count => _entries.Length;

    /// <summary>True when the local active battlefield scope is live.</summary>
    public bool Active => (Flags & OreoLocalPresentation.InfoFlagActive) != 0;

    /// <summary>Copies the entries into a caller-owned array.</summary>
    public LocalPresentationContribution[] ToArray() => (LocalPresentationContribution[])_entries.Clone();

    /// <summary>Formats the snapshot for diagnostics/log markers.</summary>
    public override string ToString() =>
        $"LocalPresentationSnapshot(active={Active}, generation={Generation}, epoch={Epoch}, count={_entries.Length})";
}

/// <summary>Classified failure of a guarded local presentation host read.</summary>
public sealed class LocalPresentationHostException : InvalidOperationException
{
    public LocalPresentationHostException(OreoStatus status, string message)
        : base(message)
    {
        Status = status;
    }

    /// <summary>Classified failure: the host status, or <see cref="OreoStatus.Unsupported"/> when the guarded host is unavailable.</summary>
    public OreoStatus Status { get; }
}

/// <summary>
/// Guarded managed facade for the generic local per-object presentation
/// service (C5), obtained through <see cref="ExtensionContext.LocalPresentation"/>.
/// <para>
/// <b>Contribution.</b> <see cref="Apply"/> replaces this runtime's complete
/// per-subject contribution set with one atomic call (an empty span clears
/// it). Each <see cref="LocalPresentationContribution"/> carries a stable
/// subject ID, an optional <c>0x00RRGGBB</c> tint, a signed additive intensity
/// in thousandths (1000 = one full unit) and a body-hide flag. The engine folds
/// accepted contributions into the same client-only <c>LocalLook</c> /
/// <c>custom_tint</c> path that WASM client module decorations use, so the
/// object's tint word is ORed and its intensity added on this viewer alone.
/// Nothing is written to the simulation, its hash, saves, replays or the
/// network; remote peers never see the change.
/// </para>
/// <para>
/// <b>Pulse and redraw.</b> Every accepted call that changes the effective
/// local picture advances the monotonic <see cref="LocalPresentationReceipt.Generation"/>.
/// The engine's still-frame gate carries that generation as its
/// <c>local_presentation</c> key only while a contribution is active, so a
/// pulse (for example intensity 600 -> 1200 -> 600 on the selected subjects)
/// forces bounded redraws while the simulation stands still; re-applying the
/// same set does not. <see cref="Clear"/> removes this runtime's entries and
/// returns the gate to its keyless stock state after one cleanup redraw.
/// </para>
/// <para>
/// <b>Lifecycle.</b> Entries are dropped automatically when their subject dies
/// or leaves the world, when the runtime unloads, when a new scenario epoch
/// starts, or on match retirement/world replacement. A non-empty <see cref="Apply"/>
/// is refused with <see cref="LocalPresentationReason.Inactive"/> while no
/// local battlefield is live; a clear is always accepted for an authorized
/// runtime.
/// </para>
/// <para>
/// <b>Guard.</b> Every entry point validates the host before reading any slot
/// at offset &gt;= 176: non-null host, <c>StructSize &gt;= 192</c>, ABI major 1,
/// <c>OreoHostCapabilities.LocalPresentationV1</c> (bit 3) set, and non-null
/// LocalPresentationApply/LocalPresentationRead callbacks. A legacy 176-byte
/// host is never read past offset 175; <c>Try*</c> methods return
/// false/<see cref="OreoStatus.Unsupported"/> and <see cref="Apply"/> returns a
/// Refused receipt with <see cref="LocalPresentationReason.Unavailable"/>.
/// </para>
/// </summary>
public sealed unsafe class ExtensionLocalPresentation
{
    /// <summary>Minimum <c>OreoHostApi.StructSize</c> required to read the appended local-presentation slots.</summary>
    public const uint MinimumHostStructSize = 192;
    /// <summary>Offset of the <c>LocalPresentationApply</c> function pointer in <c>OreoHostApi</c>.</summary>
    public const uint LocalPresentationApplyOffset = 176;
    /// <summary>Offset of the <c>LocalPresentationRead</c> function pointer in <c>OreoHostApi</c>.</summary>
    public const uint LocalPresentationReadOffset = 184;
    /// <summary>Maximum contributions in one accepted set (<c>OreoLocalPresentation.MaxSubjects</c>).</summary>
    public const int MaxSubjects = (int)OreoLocalPresentation.MaxSubjects;
    /// <summary>Largest accepted absolute intensity in thousandths (<c>OreoLocalPresentation.MaxIntensityMilli</c>).</summary>
    public const int MaxIntensityMilli = OreoLocalPresentation.MaxIntensityMilli;
    /// <summary>Mask of the <c>0x00RRGGBB</c> tint bits in <see cref="LocalPresentationContribution.TintRgb"/>.</summary>
    public const uint TintRgbMask = OreoLocalPresentation.TintRgbMask;

    private const int RetryAttempts = 3;
    private readonly ExtensionContext _context;

    internal ExtensionLocalPresentation(ExtensionContext context)
    {
        _context = context ?? throw new ArgumentNullException(nameof(context));
    }

    /// <summary>True when the loaded host passes the full local-presentation v1 guard.</summary>
    public bool IsAvailable => _context.TryGetLocalPresentationHost(out _);

    /// <summary>Classified outcome of the most recent state read (Ok, Unsupported, Internal, Limit, Refused).</summary>
    public OreoStatus LastStatus { get; private set; } = OreoStatus.Ok;

    /// <summary>
    /// Replaces every accepted local presentation contribution of this runtime
    /// with <paramref name="contributions"/> (empty clears). The managed list
    /// may be in any subject order: it is sorted by subject before the call;
    /// duplicate or zero subject IDs, reserved RGB high bits and out-of-range
    /// intensities are refused locally before any host callback. The returned
    /// receipt is Accepted with the host's redraw <c>Generation</c>, or
    /// Refused with a typed reason. Never throws for a refused request.
    /// </summary>
    public LocalPresentationReceipt Apply(ReadOnlySpan<LocalPresentationContribution> contributions)
    {
        if (!_context.TryGetLocalPresentationHost(out var host))
            return Refused(LocalPresentationReason.Unavailable);
        if (contributions.Length > MaxSubjects)
            return Refused(LocalPresentationReason.Limit);
        if (contributions.IsEmpty)
            return InvokeApply(host, null, 0);
        var raw = new OreoLocalPresentationEntry[contributions.Length];
        for (var i = 0; i < contributions.Length; i++)
        {
            var item = contributions[i];
            if (item.Subject == 0)
                return Refused(LocalPresentationReason.InvalidArgument);
            if ((item.TintRgb & ~TintRgbMask) != 0)
                return Refused(LocalPresentationReason.InvalidArgument);
            // int.MinValue cannot be negated in int; compare magnitude in long.
            if (item.IntensityMilli > MaxIntensityMilli || item.IntensityMilli < -MaxIntensityMilli)
                return Refused(LocalPresentationReason.InvalidArgument);
            raw[i] = new OreoLocalPresentationEntry
            {
                Subject = item.Subject,
                TintRgb = item.TintRgb,
                IntensityMilli = item.IntensityMilli,
                Flags = item.Hidden ? OreoLocalPresentation.FlagHidden : 0u,
                Reserved = 0,
            };
        }
        Array.Sort(raw, static (left, right) => left.Subject.CompareTo(right.Subject));
        for (var i = 1; i < raw.Length; i++)
            if (raw[i].Subject == raw[i - 1].Subject)
                return Refused(LocalPresentationReason.InvalidArgument);
        fixed (OreoLocalPresentationEntry* entries = raw)
        {
            return InvokeApply(host, entries, (uint)raw.Length);
        }
    }

    /// <summary>Clears this runtime's accepted contributions (empty set). Always accepted for an authorized runtime, even when inactive.</summary>
    public LocalPresentationReceipt Clear() => Apply(ReadOnlySpan<LocalPresentationContribution>.Empty);

    /// <summary>
    /// Convenience: replaces this runtime's set with one tint/intensity
    /// contribution on <paramref name="subject"/>.
    /// </summary>
    public LocalPresentationReceipt Tint(ulong subject, uint tintRgb, int intensityMilli = 0)
    {
        Span<LocalPresentationContribution> one = stackalloc LocalPresentationContribution[1];
        one[0] = LocalPresentationContribution.Tint(subject, tintRgb, intensityMilli);
        return Apply(one);
    }

    /// <summary>Convenience: replaces this runtime's set with a body-hide contribution on <paramref name="subject"/>.</summary>
    public LocalPresentationReceipt Hide(ulong subject)
    {
        Span<LocalPresentationContribution> one = stackalloc LocalPresentationContribution[1];
        one[0] = LocalPresentationContribution.Hide(subject);
        return Apply(one);
    }

    /// <summary>Reads this runtime's accepted contributions and the host redraw generation. Throws <see cref="LocalPresentationHostException"/> on host failure.</summary>
    public LocalPresentationSnapshot GetState()
    {
        if (TryGetState(out var snapshot))
            return snapshot;
        throw Failure(LastStatus, "LocalPresentationRead");
    }

    /// <summary>
    /// Reads this runtime's accepted contributions and the host redraw
    /// generation. Returns false (with an empty snapshot and
    /// <see cref="LastStatus"/> classified) only when the guarded host is
    /// unavailable or a host call fails. An inactive/incomplete scope is a
    /// successful read of the current entries and flags.
    /// </summary>
    public bool TryGetState(out LocalPresentationSnapshot snapshot)
    {
        snapshot = LocalPresentationSnapshot.Empty;
        if (!_context.TryGetLocalPresentationHost(out var host))
        {
            LastStatus = OreoStatus.Unsupported;
            return false;
        }
        for (var attempt = 0; attempt < RetryAttempts; attempt++)
        {
            OreoLocalPresentationInfo info = default;
            var required = host->LocalPresentationRead(host->Ctx, &info, null, 0);
            if (required < 0)
            {
                LastStatus = FromHostStatus(required);
                return false;
            }
            if (required == 0)
            {
                if (info.Count != 0)
                {
                    LastStatus = OreoStatus.Internal;
                    return false;
                }
                snapshot = new LocalPresentationSnapshot(info.Generation, info.Epoch, info.Flags, Array.Empty<LocalPresentationContribution>());
                LastStatus = OreoStatus.Ok;
                return true;
            }
            if (required > MaxSubjects)
            {
                LastStatus = OreoStatus.Limit;
                return false;
            }
            var raw = new OreoLocalPresentationEntry[required];
            OreoLocalPresentationInfo filled = default;
            int copied;
            fixed (OreoLocalPresentationEntry* entries = raw)
            {
                copied = host->LocalPresentationRead(host->Ctx, &filled, entries, (uint)raw.Length);
            }
            if (copied < 0)
            {
                LastStatus = FromHostStatus(copied);
                return false;
            }
            if (copied > 0)
            {
                // The set grew between the sizing call and the copy; retry.
                if (copied > MaxSubjects)
                {
                    LastStatus = OreoStatus.Limit;
                    return false;
                }
                continue;
            }
            if (filled.Count > raw.Length)
            {
                LastStatus = OreoStatus.Internal;
                return false;
            }
            var entriesOut = new LocalPresentationContribution[filled.Count];
            for (var i = 0; i < entriesOut.Length; i++)
            {
                var item = raw[i];
                entriesOut[i] = new LocalPresentationContribution(
                    item.Subject,
                    item.TintRgb,
                    item.IntensityMilli,
                    (item.Flags & OreoLocalPresentation.FlagHidden) != 0);
            }
            snapshot = new LocalPresentationSnapshot(filled.Generation, filled.Epoch, filled.Flags, entriesOut);
            LastStatus = OreoStatus.Ok;
            return true;
        }
        LastStatus = OreoStatus.Internal;
        return false;
    }

    private LocalPresentationReceipt InvokeApply(OreoHostApi* host, OreoLocalPresentationEntry* entries, uint count)
    {
        OreoLocalPresentationReceipt raw = default;
        var status = host->LocalPresentationApply(host->Ctx, entries, count, &raw);
        if (status != 0)
        {
            return status switch
            {
                1 => Refused(LocalPresentationReason.InvalidArgument),
                4 or 6 => Refused(LocalPresentationReason.NotAuthorized),
                _ => Refused(LocalPresentationReason.Unavailable),
            };
        }
        return FromRaw(raw);
    }

    private static LocalPresentationReceipt Refused(LocalPresentationReason reason) =>
        new(LocalPresentationStatus.Refused, reason, 0, 0);

    private static LocalPresentationReceipt FromRaw(OreoLocalPresentationReceipt raw)
    {
        var status = raw.Status switch
        {
            OreoLocalPresentation.StatusAccepted => LocalPresentationStatus.Accepted,
            OreoLocalPresentation.StatusRefused => LocalPresentationStatus.Refused,
            _ => LocalPresentationStatus.Refused,
        };
        var reason = status == LocalPresentationStatus.Accepted
            ? LocalPresentationReason.None
            : raw.Reason <= OreoLocalPresentation.ReasonUnavailable
                ? (LocalPresentationReason)raw.Reason
                : LocalPresentationReason.Unavailable;
        return new LocalPresentationReceipt(status, reason, raw.Generation, raw.Epoch);
    }

    private static OreoStatus FromHostStatus(int status)
    {
        if (status < 0)
        {
            if (status == int.MinValue)
                return OreoStatus.Internal;
            status = -status;
        }
        return status switch
        {
            0 => OreoStatus.Ok,
            1 => OreoStatus.InvalidArgument,
            4 => OreoStatus.Refused,
            5 => OreoStatus.Unsupported,
            6 => OreoStatus.Limit,
            7 => OreoStatus.VersionMismatch,
            9 => OreoStatus.Disabled,
            _ => OreoStatus.Internal,
        };
    }

    private static LocalPresentationHostException Failure(OreoStatus status, string operation)
    {
        if (status == OreoStatus.Unsupported)
        {
            return new LocalPresentationHostException(
                OreoStatus.Unsupported,
                $"{operation}: the local presentation host bridge is unavailable. It requires a non-null OreoHostApi with StructSize >= {MinimumHostStructSize}, ABI major {OreoAbi.AbiMajor}, the HostCapabilityLocalPresentationV1/OreoHostCapabilities.LocalPresentationV1 capability bit, and non-null LocalPresentationApply and LocalPresentationRead callbacks. No presentation callback was invoked.");
        }
        return new LocalPresentationHostException(status, $"{operation} failed with status {status} ({(int)status}).");
    }
}

public sealed unsafe partial class ExtensionContext
{
    private ExtensionLocalPresentation? _localPresentation;

    /// <summary>
    /// Generic local per-object presentation service (C5): per-subject RGB
    /// tint, additive intensity in thousandths and body hiding, folded into
    /// the existing client-only <c>LocalLook</c>/<c>custom_tint</c> path and
    /// paired with a redraw generation that forces bounded repaints while the
    /// simulation stands still. Always non-null; check
    /// <see cref="ExtensionLocalPresentation.IsAvailable"/> or call
    /// <see cref="ExtensionLocalPresentation.TryGetState"/> to detect an older
    /// host. Legacy hosts are never read past offset 175.
    /// </summary>
    public ExtensionLocalPresentation LocalPresentation => _localPresentation ??= new ExtensionLocalPresentation(this);

    /// <summary>
    /// Guard evaluated before any appended local-presentation slot is read:
    /// non-null host, <c>StructSize &gt;= 192</c>, ABI major 1, the
    /// <see cref="OreoHostCapabilities.LocalPresentationV1"/> capability bit
    /// and non-null LocalPresentationApply/LocalPresentationRead.
    /// </summary>
    internal bool TryGetLocalPresentationHost(out OreoHostApi* host)
    {
        host = _host;
        if (host == null) return false;
        if (host->StructSize < ExtensionLocalPresentation.MinimumHostStructSize) return false;
        if ((host->AbiVersion >> 16) != OreoAbi.AbiMajor) return false;
        if ((host->Capabilities & OreoHostCapabilities.LocalPresentationV1) == 0) return false;
        if (host->LocalPresentationApply == null) return false;
        if (host->LocalPresentationRead == null) return false;
        return true;
    }
}

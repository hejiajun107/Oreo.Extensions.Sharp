// C5 managed self-check for the generic local presentation SDK facade.
//
// Drives the real public Oreo.Extensions.Sdk API
// (ExtensionContext.LocalPresentation, LocalPresentationContribution/Receipt/
// Snapshot) against a fake OreoHostApi whose two appended callbacks model the
// Rust host contract: LocalPresentationApply (validate/replace the runtime's
// per-subject RGB+intensity+hidden set, accept only on the live local
// battlefield, return a typed receipt with the redraw generation) and
// LocalPresentationRead (24-byte info + sorted 24-byte entries, two-call
// copy). This proves the managed guard, contribution validation, sorting,
// receipt/status mapping and snapshot read semantics without an engine
// rebuild; the engine-side mailbox, custom_tint fold, prune/teardown and
// StillFrame key are covered by Rust tests.
using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Oreo.Extensions;

namespace LocalPresentationTests;

internal static unsafe class Program
{
    private static readonly IntPtr FakeCtx = (IntPtr)0x5EED;
    private const ulong Token = 0x5EED;

    // Fake host mailbox state.
    private static readonly SortedDictionary<ulong, (uint Rgb, int Milli, bool Hidden)> Table = new();
    private static ulong _generation;
    private static ulong _epoch = 1;
    private static bool _active = true;
    private static bool _registered = true;

    // Callback controls / observations.
    private static int _applyCalls;
    private static int _readCalls;
    private static int _forcedApplyReturn;
    private static uint _forcedHostReason;
    private static int _forcedReadError;
    private static bool _growAfterSizing;
    private static bool _growArmed;
    private static bool _oversizeRead;
    private static bool _bogusEmptyCount;
    private static uint _lastCount;
    private static bool _lastWasNull;
    private static OreoLocalPresentationEntry[] _lastBatch = Array.Empty<OreoLocalPresentationEntry>();

    private static int _passed;
    private static int _failed;

    private static void BumpGeneration()
    {
        _generation++;
        if (_generation == 0) _generation = 1;
    }

    private static bool IsNeutral(uint rgb, int milli, bool hidden) => !hidden && rgb == 0 && milli == 0;

    private static void ClearWorld()
    {
        Table.Clear();
        _generation = 0;
        _epoch = 1;
        _active = true;
        _registered = true;
        _applyCalls = 0;
        _readCalls = 0;
        _forcedApplyReturn = 0;
        _forcedHostReason = 0;
        _forcedReadError = 0;
        _growAfterSizing = false;
        _growArmed = false;
        _oversizeRead = false;
        _bogusEmptyCount = false;
        _lastCount = 0;
        _lastWasNull = false;
        _lastBatch = Array.Empty<OreoLocalPresentationEntry>();
    }

    private static OreoLocalPresentationReceipt RefusedReceipt(uint reason) => new()
    {
        Status = OreoLocalPresentation.StatusRefused,
        Reason = reason,
        Generation = _generation,
        Epoch = _epoch,
    };

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static int ApplyCallback(IntPtr ctx, OreoLocalPresentationEntry* entries, uint count, OreoLocalPresentationReceipt* receipt)
    {
        _applyCalls++;
        _lastCount = count;
        _lastWasNull = entries == null;
        if (receipt == null) return 1;
        if (ctx != FakeCtx)
        {
            *receipt = RefusedReceipt(OreoLocalPresentation.ReasonNotAuthorized);
            return 0;
        }
        if (_forcedApplyReturn != 0)
            return _forcedApplyReturn;
        if (count > OreoLocalPresentation.MaxSubjects || (count > 0 && entries == null))
            return 1;
        _lastBatch = new OreoLocalPresentationEntry[count];
        for (int i = 0; i < count; i++)
        {
            _lastBatch[i] = entries[i];
            if (_lastBatch[i].Reserved != 0 || (_lastBatch[i].Flags & ~OreoLocalPresentation.FlagHidden) != 0)
            {
                *receipt = RefusedReceipt(OreoLocalPresentation.ReasonInvalidArgument);
                return 0;
            }
        }
        if (!_registered)
        {
            *receipt = RefusedReceipt(OreoLocalPresentation.ReasonNotAuthorized);
            return 0;
        }
        if (_forcedHostReason != 0)
        {
            *receipt = RefusedReceipt(_forcedHostReason);
            return 0;
        }
        // The host contract requires strictly ascending subjects: the SDK
        // sorts the caller's list, so an unsorted or duplicate batch here is a
        // managed bug and the host refuses it as an invalid argument.
        var next = new SortedDictionary<ulong, (uint Rgb, int Milli, bool Hidden)>();
        ulong previous = 0;
        for (int i = 0; i < count; i++)
        {
            var e = _lastBatch[i];
            var hidden = (e.Flags & OreoLocalPresentation.FlagHidden) != 0;
            if (e.Subject == 0 || (e.TintRgb & ~OreoLocalPresentation.TintRgbMask) != 0 ||
                e.IntensityMilli > OreoLocalPresentation.MaxIntensityMilli ||
                e.IntensityMilli < -OreoLocalPresentation.MaxIntensityMilli ||
                (i > 0 && e.Subject <= previous))
            {
                *receipt = RefusedReceipt(OreoLocalPresentation.ReasonInvalidArgument);
                return 0;
            }
            previous = e.Subject;
            if (!IsNeutral(e.TintRgb, e.IntensityMilli, hidden))
                next.Add(e.Subject, (e.TintRgb, e.IntensityMilli, hidden));
        }
        if (next.Count > 0 && !_active)
        {
            *receipt = RefusedReceipt(OreoLocalPresentation.ReasonInactive);
            return 0;
        }
        var changed = next.Count != Table.Count;
        if (!changed)
        {
            foreach (var pair in next)
            {
                if (!Table.TryGetValue(pair.Key, out var old) || old != pair.Value)
                {
                    changed = true;
                    break;
                }
            }
        }
        Table.Clear();
        foreach (var pair in next) Table.Add(pair.Key, pair.Value);
        if (changed) BumpGeneration();
        *receipt = new OreoLocalPresentationReceipt
        {
            Status = OreoLocalPresentation.StatusAccepted,
            Reason = OreoLocalPresentation.ReasonNone,
            Generation = _generation,
            Epoch = _epoch,
        };
        return 0;
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static int ReadCallback(IntPtr ctx, OreoLocalPresentationInfo* outInfo, OreoLocalPresentationEntry* outEntries, uint capacity)
    {
        _readCalls++;
        if (ctx != FakeCtx) return -4;
        if (_forcedReadError != 0) return _forcedReadError;
        if (outInfo == null) return -1;
        if (_oversizeRead) return (int)OreoLocalPresentation.MaxSubjects + 1;
        if (_growArmed)
        {
            // The set grew between the SDK's sizing call and its copy: add one
            // more subject, so the copy call answers with a larger required
            // count and the SDK must retry.
            _growArmed = false;
            _growAfterSizing = false;
            if (!Table.ContainsKey(0x999))
            {
                Table.Add(0x999, (0, 1, false));
                BumpGeneration();
            }
        }
        var count = Table.Count;
        *outInfo = new OreoLocalPresentationInfo
        {
            Generation = _generation,
            Epoch = _epoch,
            Count = count == 0 && _bogusEmptyCount ? 1u : (uint)count,
            Flags = _active ? OreoLocalPresentation.InfoFlagActive : 0u,
        };
        if (count == 0) return 0;
        if (outEntries == null || capacity < (uint)count)
        {
            if (_growAfterSizing && outEntries == null && capacity == 0)
                _growArmed = true;
            return count;
        }
        int index = 0;
        foreach (var pair in Table)
        {
            outEntries[index++] = new OreoLocalPresentationEntry
            {
                Subject = pair.Key,
                TintRgb = pair.Value.Rgb,
                IntensityMilli = pair.Value.Milli,
                Flags = pair.Value.Hidden ? OreoLocalPresentation.FlagHidden : 0u,
                Reserved = 0,
            };
        }
        return 0;
    }

    private static OreoHostApi* AllocateHost(IntPtr ctx, bool withCallbacks = true)
    {
        var host = (OreoHostApi*)NativeMemory.AllocZeroed((nuint)sizeof(OreoHostApi));
        *host = new OreoHostApi
        {
            AbiVersion = (OreoAbi.AbiMajor << 16) | OreoAbi.AbiMinor,
            StructSize = (uint)sizeof(OreoHostApi),
            Capabilities = OreoHostCapabilities.UiV1 | OreoHostCapabilities.ReadModelV1 |
                           OreoHostCapabilities.LocalSelectionV1 | OreoHostCapabilities.LocalPresentationV1,
            Ctx = ctx,
            LocalPresentationApply = withCallbacks ? &ApplyCallback : null,
            LocalPresentationRead = withCallbacks ? &ReadCallback : null,
        };
        return host;
    }

    private static OreoHostApi* NewHost() => AllocateHost(FakeCtx);

    private static void FreeHost(OreoHostApi* host)
    {
        if (host != null) NativeMemory.Free(host);
    }

    private static void Check(string name, bool condition)
    {
        if (condition)
        {
            _passed++;
            Console.WriteLine($"[LOCAL-PRES-TESTS] PASS {name}");
        }
        else
        {
            _failed++;
            Console.WriteLine($"[LOCAL-PRES-TESTS] FAIL {name}");
        }
    }

    private static void Equal<T>(string name, T actual, T expected)
    {
        if (!EqualityComparer<T>.Default.Equals(actual, expected))
            Console.WriteLine($"[LOCAL-PRES-TESTS]   expected={expected} actual={actual}");
        Check(name, EqualityComparer<T>.Default.Equals(actual, expected));
    }

    private static LocalPresentationContribution C(ulong subject, uint rgb = 0, int milli = 0, bool hidden = false) =>
        new(subject, rgb, milli, hidden);

    private static void GuardTests()
    {
        // A null host never reaches any appended slot.
        var none = new ExtensionContext((OreoHostApi*)null);
        Check("guard.null.unavailable", !none.LocalPresentation.IsAvailable);
        Check("guard.null.try_state_false", !none.LocalPresentation.TryGetState(out var nullSnap) && nullSnap.Count == 0 && none.LocalPresentation.LastStatus == OreoStatus.Unsupported);
        var nullReceipt = none.LocalPresentation.Tint(7, 0x00FF0000, 500);
        Check("guard.null.apply_refused_unavailable", nullReceipt.IsRefused && nullReceipt.Reason == LocalPresentationReason.Unavailable && nullReceipt.Generation == 0 && nullReceipt.Epoch == 0);
        Check("guard.null.clear_refused_unavailable", none.LocalPresentation.Clear().Reason == LocalPresentationReason.Unavailable);
        var nullThrows = false;
        try { none.LocalPresentation.GetState(); } catch (LocalPresentationHostException ex) { nullThrows = ex.Status == OreoStatus.Unsupported; }
        Check("guard.null.get_throws_unsupported", nullThrows);

        // Legacy 176-byte host: even with the bit and callbacks present it must
        // be rejected before reading offsets 176..191.
        var legacy = NewHost();
        legacy->StructSize = 176;
        var ctx = new ExtensionContext(legacy);
        Check("guard.size176.unavailable", !ctx.LocalPresentation.IsAvailable && !ctx.LocalPresentation.TryGetState(out _));
        var legacyApply = ctx.LocalPresentation.Tint(7, 0x00FF0000, 500);
        Check("guard.size176.apply_unavailable", legacyApply.IsRefused && legacyApply.Reason == LocalPresentationReason.Unavailable);
        Check("guard.size176.no_callback_invoked", _applyCalls == 0 && _readCalls == 0);
        legacy->StructSize = 191;
        Check("guard.size191.unavailable", !ctx.LocalPresentation.IsAvailable);
        legacy->StructSize = (uint)sizeof(OreoHostApi);
        Check("guard.full.available", ctx.LocalPresentation.IsAvailable);
        Equal("guard.minimum_size_constant", ExtensionLocalPresentation.MinimumHostStructSize, 192u);
        Equal("guard.apply_offset_constant", ExtensionLocalPresentation.LocalPresentationApplyOffset, 176u);
        Equal("guard.read_offset_constant", ExtensionLocalPresentation.LocalPresentationReadOffset, 184u);
        Equal("guard.full_host_struct_size", (uint)sizeof(OreoHostApi), 192u);

        legacy->Capabilities &= ~OreoHostCapabilities.LocalPresentationV1;
        Check("guard.capability_missing.unavailable", !ctx.LocalPresentation.IsAvailable);
        legacy->Capabilities |= OreoHostCapabilities.LocalPresentationV1;

        legacy->AbiVersion = (2u << 16) | 0u;
        Check("guard.abi_major_mismatch.unavailable", !ctx.LocalPresentation.IsAvailable);
        legacy->AbiVersion = (OreoAbi.AbiMajor << 16) | OreoAbi.AbiMinor;

        var apply = legacy->LocalPresentationApply;
        var read = legacy->LocalPresentationRead;
        legacy->LocalPresentationApply = null;
        Check("guard.apply_null.unavailable", !ctx.LocalPresentation.IsAvailable);
        legacy->LocalPresentationApply = apply;
        legacy->LocalPresentationRead = null;
        Check("guard.read_null.unavailable", !ctx.LocalPresentation.IsAvailable);
        legacy->LocalPresentationRead = read;
        Check("guard.all_present.available", ctx.LocalPresentation.IsAvailable);
        Check("guard.legacy_never_called_callbacks", _applyCalls == 0 && _readCalls == 0);
        FreeHost(legacy);
    }

    private static void ContributionTypeTests()
    {
        var tint = LocalPresentationContribution.Tint(7, 0x00123456, 750);
        Equal("type.tint.subject", tint.Subject, 7ul);
        Equal("type.tint.rgb", tint.TintRgb, 0x00123456u);
        Equal("type.tint.milli", tint.IntensityMilli, 750);
        Check("type.tint.not_hidden", !tint.Hidden);
        Check("type.tint.has_tint", tint.HasTint);
        Equal("type.tint.intensity_full_units", tint.Intensity, 0.75);
        var bright = LocalPresentationContribution.Brightness(8, 1000);
        Check("type.brightness.black_word", bright.TintRgb == 0 && bright.IntensityMilli == 1000 && bright.HasTint && !bright.Hidden);
        Equal("type.full_intensity_milli", LocalPresentationContribution.FullIntensityMilli, 1000);
        var hide = LocalPresentationContribution.Hide(9);
        Check("type.hide", hide.Subject == 9 && hide.TintRgb == 0 && hide.IntensityMilli == 0 && hide.Hidden && !hide.HasTint);
        var both = LocalPresentationContribution.TintAndHide(10, 0x000000FF, -250);
        Check("type.tint_and_hide", both.Hidden && both.HasTint && both.IntensityMilli == -250);
        var neutral = C(11);
        Check("type.neutral_default", !neutral.HasTint && !neutral.Hidden && neutral.IntensityMilli == 0);
        Check("type.value_equality", C(3, 0x10, 20, true) == new LocalPresentationContribution(3, 0x10, 20, true));
    }

    private static void ApplyAndReadTests()
    {
        ClearWorld();
        var host = NewHost();
        var ctx = new ExtensionContext(host);
        var p = ctx.LocalPresentation;

        // Empty host: keyless generation 0, active scope reported.
        Check("read.empty.try", p.TryGetState(out var empty));
        Check("read.empty.count0", empty.Count == 0 && empty.Generation == 0 && empty.Active && empty.Epoch == 1);
        Equal("read.empty.status_ok", p.LastStatus, OreoStatus.Ok);

        // Unsorted input is sorted before the host call; hidden maps to FlagHidden.
        var receipt = p.Apply(new[] { C(9, 0, 250, true), C(2, 0x00FF8000, 500) });
        Check("apply.accepted", receipt.IsAccepted && receipt.Succeeded && !receipt.IsRefused && receipt.Reason == LocalPresentationReason.None);
        Equal("apply.generation_first", receipt.Generation, 1ul);
        Equal("apply.epoch", receipt.Epoch, 1ul);
        Equal("apply.callback_count", _applyCalls, 1);
        Equal("apply.cape_count", _lastCount, 2u);
        Check("apply.callback_sorted_subjects", _lastBatch.Length == 2 && _lastBatch[0].Subject == 2 && _lastBatch[1].Subject == 9);
        Equal("apply.callback_subject2_rgb", _lastBatch[0].TintRgb, 0x00FF8000u);
        Equal("apply.callback_subject2_milli", _lastBatch[0].IntensityMilli, 500);
        Equal("apply.callback_subject2_flags", _lastBatch[0].Flags, 0u);
        Equal("apply.callback_subject2_reserved", _lastBatch[0].Reserved, 0u);
        Equal("apply.callback_subject9_flags", _lastBatch[1].Flags, OreoLocalPresentation.FlagHidden);
        Equal("apply.callback_subject9_milli", _lastBatch[1].IntensityMilli, 250);

        Check("read.after_apply.try", p.TryGetState(out var state));
        Equal("read.after_apply.count", state.Count, 2);
        Equal("read.after_apply.generation", state.Generation, 1ul);
        Check("read.after_apply.active", state.Active);
        Check("read.after_apply.flags", (state.Flags & OreoLocalPresentation.InfoFlagActive) != 0);
        Equal("read.after_apply.subject0", state.Entries[0].Subject, 2ul);
        Equal("read.after_apply.subject1", state.Entries[1].Subject, 9ul);
        Check("read.after_apply.hidden", state.Entries[1].Hidden && !state.Entries[0].Hidden);
        Equal("read.after_apply.intensity", state.Entries[0].IntensityMilli, 500);
        Equal("read.after_apply.rgb", state.Entries[1].TintRgb, 0u);
        var copy = state.ToArray();
        copy[0] = C(999);
        Equal("read.toarray_is_copy", state.Entries[0].Subject, 2ul);
        Check("read.snapshot_tostring", state.ToString().Contains("count=2", StringComparison.Ordinal));

        // Re-applying identical content in another order is idempotent: no
        // redraw generation advance.
        var same = p.Apply(new[] { C(2, 0x00FF8000, 500), C(9, 0, 250, true) });
        Equal("apply.idempotent_generation", same.Generation, 1ul);

        // A pulse that only changes intensity advances the redraw generation.
        var pulse = p.Apply(new[] { C(2, 0x00FF8000, 900), C(9, 0, 250, true) });
        Check("pulse.accepted", pulse.IsAccepted);
        Equal("pulse.generation_advances", pulse.Generation, 2ul);
        Check("pulse.read_matches", p.TryGetState(out var pulsed) && pulsed.Generation == 2 && pulsed.Entries[0].IntensityMilli == 900);

        // A colour change advances it again.
        var recolour = p.Tint(2, 0x0000FF00, 900);
        Equal("tint.convenience_generation", recolour.Generation, 3ul);
        Check("tint.replaces_whole_set", p.TryGetState(out var single) && single.Count == 1 && single.Entries[0].TintRgb == 0x0000FF00);
        var hide = p.Hide(2);
        Equal("hide.convenience_generation", hide.Generation, 4ul);
        Check("hide.convenience_state", p.TryGetState(out var hiddenOnly) && hiddenOnly.Count == 1 && hiddenOnly.Entries[0].Hidden && !hiddenOnly.Entries[0].HasTint);

        // Clearing removes the entries and advances once; a second clear is
        // idempotent and leaves the still-frame gate in its keyless stock state.
        var cleared = p.Clear();
        Check("clear.accepted", cleared.IsAccepted);
        Equal("clear.generation", cleared.Generation, 5ul);
        Check("clear.callback_empty_null", _lastCount == 0 && _lastWasNull);
        Equal("clear.second_generation", p.Clear().Generation, 5ul);
        Check("clear.state_empty", p.TryGetState(out var afterClear) && afterClear.Count == 0 && afterClear.Generation == 5ul && afterClear.Active);

        // Neutral entries are accepted but not retained and do not advance.
        var neutral = p.Apply(new[] { C(42), C(43, 0, 0, false) });
        Check("neutral.accepted", neutral.IsAccepted);
        Equal("neutral.generation_unchanged", neutral.Generation, 5ul);
        Check("neutral.not_retained", p.TryGetState(out var neutralState) && neutralState.Count == 0);

        FreeHost(host);
    }

    private static void LocalValidationTests()
    {
        ClearWorld();
        var host = NewHost();
        var p = new ExtensionContext(host).LocalPresentation;

        var zero = p.Apply(new[] { C(0, 0x00FF0000, 100) });
        Check("validate.zero_subject", zero.IsRefused && zero.Reason == LocalPresentationReason.InvalidArgument);
        var highBits = p.Apply(new[] { C(1, 0x01000000) });
        Check("validate.rgb_high_bits", highBits.IsRefused && highBits.Reason == LocalPresentationReason.InvalidArgument);
        var tooBright = p.Apply(new[] { C(1, 0, ExtensionLocalPresentation.MaxIntensityMilli + 1) });
        Check("validate.intensity_high", tooBright.IsRefused && tooBright.Reason == LocalPresentationReason.InvalidArgument);
        var tooDim = p.Apply(new[] { C(1, 0, -ExtensionLocalPresentation.MaxIntensityMilli - 1) });
        Check("validate.intensity_low", tooDim.IsRefused && tooDim.Reason == LocalPresentationReason.InvalidArgument);
        var minInt = p.Apply(new[] { C(1, 0, int.MinValue) });
        Check("validate.intensity_int_min", minInt.IsRefused && minInt.Reason == LocalPresentationReason.InvalidArgument);
        var duplicate = p.Apply(new[] { C(1, 0, 100), C(1, 0, 200) });
        Check("validate.duplicate_subject", duplicate.IsRefused && duplicate.Reason == LocalPresentationReason.InvalidArgument);
        var duplicateHidden = p.Apply(new[] { C(1, 0, 100), C(1, 0, 0, true) });
        Check("validate.duplicate_subject_hidden", duplicateHidden.IsRefused && duplicateHidden.Reason == LocalPresentationReason.InvalidArgument);
        var tooMany = new LocalPresentationContribution[ExtensionLocalPresentation.MaxSubjects + 1];
        for (int i = 0; i < tooMany.Length; i++) tooMany[i] = C((ulong)i + 1, 0, 1);
        var limited = p.Apply(tooMany);
        Check("validate.count_limit", limited.IsRefused && limited.Reason == LocalPresentationReason.Limit);
        Equal("validate.limit_constant", (uint)ExtensionLocalPresentation.MaxSubjects, OreoLocalPresentation.MaxSubjects);
        Equal("validate.rejections_never_called_host", _applyCalls, 0);
        Check("validate.rejections_generation_zero", p.TryGetState(out var untouched) && untouched.Count == 0 && untouched.Generation == 0);

        // Boundary values are accepted (subject IDs, RGB mask, intensity bounds).
        var boundary = p.Apply(new[]
        {
            C(ulong.MaxValue, OreoLocalPresentation.TintRgbMask, ExtensionLocalPresentation.MaxIntensityMilli),
            C(1, 0, -ExtensionLocalPresentation.MaxIntensityMilli),
        });
        Check("validate.boundary_accepted", boundary.IsAccepted);
        Check("validate.boundary_sorted", _lastBatch.Length == 2 && _lastBatch[0].Subject == 1 && _lastBatch[1].Subject == ulong.MaxValue);
        Check("validate.boundary_readback", p.TryGetState(out var boundaryState) && boundaryState.Count == 2 &&
              boundaryState.Entries[0].IntensityMilli == -ExtensionLocalPresentation.MaxIntensityMilli &&
              boundaryState.Entries[1].TintRgb == OreoLocalPresentation.TintRgbMask &&
              boundaryState.Entries[1].IntensityMilli == ExtensionLocalPresentation.MaxIntensityMilli);
        Check("validate.tint_mask_constant", ExtensionLocalPresentation.TintRgbMask == 0x00FFFFFFu && ExtensionLocalPresentation.MaxIntensityMilli == 10000);

        // A host callback returning a structural error code is classified.
        _forcedApplyReturn = 1;
        Check("callback.error1_invalid", p.Tint(5, 0x00FF0000, 100).Reason == LocalPresentationReason.InvalidArgument);
        _forcedApplyReturn = 4;
        Check("callback.error4_notauthorized", p.Tint(5, 0x00FF0000, 100).Reason == LocalPresentationReason.NotAuthorized);
        _forcedApplyReturn = 6;
        Check("callback.error6_notauthorized", p.Tint(5, 0x00FF0000, 100).Reason == LocalPresentationReason.NotAuthorized);
        _forcedApplyReturn = 9;
        Check("callback.error9_unavailable", p.Tint(5, 0x00FF0000, 100).Reason == LocalPresentationReason.Unavailable);
        _forcedApplyReturn = 0;
        FreeHost(host);
    }

    private static void HostRefusalTests()
    {
        ClearWorld();
        var host = NewHost();
        var p = new ExtensionContext(host).LocalPresentation;

        // Unauthorized runtime token: the host writes a Refused receipt with
        // its own generation/epoch; the SDK reports it without throwing.
        _registered = false;
        var unauthorized = p.Tint(5, 0x00FF0000, 100);
        Check("host.unauthorized_refused", unauthorized.IsRefused && unauthorized.Reason == LocalPresentationReason.NotAuthorized);
        Equal("host.unauthorized_receipt_generation", unauthorized.Generation, 0ul);
        Equal("host.unauthorized_receipt_epoch", unauthorized.Epoch, 1ul);
        _registered = true;

        // Inactive scope: non-empty sets are refused, the previous set and
        // generation stay intact, and a clear is still accepted.
        var first = p.Tint(5, 0x00FF0000, 100);
        Check("host.active_apply", first.IsAccepted);
        Equal("host.active_generation", first.Generation, 1ul);
        _active = false;
        _epoch++;
        var inactive = p.Tint(5, 0x0000FF00, 500);
        Check("host.inactive_refused", inactive.IsRefused && inactive.Reason == LocalPresentationReason.Inactive);
        Equal("host.inactive_generation_kept", inactive.Generation, 1ul);
        Check("host.inactive_state_kept", p.TryGetState(out var kept) && kept.Count == 1 && kept.Entries[0].TintRgb == 0x00FF0000 && !kept.Active);
        var clearInactive = p.Clear();
        Check("host.inactive_clear_accepted", clearInactive.IsAccepted);
        Equal("host.inactive_clear_generation", clearInactive.Generation, 2ul);
        _active = true;
        _epoch++;
        var resumed = p.Tint(6, 0x000000FF, 250);
        Check("host.reactivated_accepted", resumed.IsAccepted);
        Check("host.reactivated_state", p.TryGetState(out var activeAgain) && activeAgain.Active && activeAgain.Entries[0].Subject == 6);

        // Host-reported refusal reasons come through typed.
        _forcedHostReason = OreoLocalPresentation.ReasonLimit;
        var forced = p.Tint(7, 0x00FF0000, 100);
        Check("host.forced_reason_mapped", forced.IsRefused && forced.Reason == LocalPresentationReason.Limit);
        _forcedHostReason = 0;

        // An unknown future refusal code is classified as Unavailable rather
        // than leaking an undefined enum value.
        _forcedHostReason = 250;
        var unknown = p.Tint(7, 0x00FF0000, 100);
        Check("host.unknown_reason_classified", unknown.IsRefused && unknown.Reason == LocalPresentationReason.Unavailable);
        _forcedHostReason = 0;
        FreeHost(host);
    }

    private static void ReadFailureAndRetryTests()
    {
        ClearWorld();
        var host = NewHost();
        var p = new ExtensionContext(host).LocalPresentation;

        // Sizing says N but the copy sees N+1: the SDK retries and returns the
        // grown set rather than truncating or failing.
        p.Apply(new[] { C(5, 0x00FF0000, 100), C(6, 0x0000FF00, 200) });
        _growAfterSizing = true;
        Check("read.grow.retry_succeeds", p.TryGetState(out var grown));
        Check("read.grow.count_is_three", grown.Count == 3 && grown.Entries[2].Subject == 0x999ul);
        Equal("read.grow.last_status_ok", p.LastStatus, OreoStatus.Ok);
        Check("read.grow.generation_advanced", grown.Generation == 2ul);
        Check("read.grow.retried_reads", _readCalls >= 4);

        // Read failure codes map to classified LastStatus and false / throw.
        int calls = _readCalls;
        _forcedReadError = -4;
        Check("read.error_unauthorized_false", !p.TryGetState(out var e4) && e4.Count == 0 && p.LastStatus == OreoStatus.Refused);
        _forcedReadError = -6;
        Check("read.error_limit_false", !p.TryGetState(out _) && p.LastStatus == OreoStatus.Limit);
        _forcedReadError = -7;
        Check("read.error_version_false", !p.TryGetState(out _) && p.LastStatus == OreoStatus.VersionMismatch);
        _forcedReadError = -9;
        Check("read.error_disabled_false", !p.TryGetState(out _) && p.LastStatus == OreoStatus.Disabled);
        _forcedReadError = -3;
        Check("read.error_unknown_internal", !p.TryGetState(out _) && p.LastStatus == OreoStatus.Internal);
        var threw = false;
        try { p.GetState(); } catch (LocalPresentationHostException ex) { threw = ex.Status == OreoStatus.Internal; }
        Check("read.getstate_throws_classified", threw);
        _forcedReadError = 0;

        _oversizeRead = true;
        Check("read.oversize_limit", !p.TryGetState(out _) && p.LastStatus == OreoStatus.Limit);
        _oversizeRead = false;

        // Empty read with a nonzero count is an inconsistent host: Internal.
        p.Clear();
        _bogusEmptyCount = true;
        Check("read.empty_count_mismatch_internal", !p.TryGetState(out _) && p.LastStatus == OreoStatus.Internal);
        _bogusEmptyCount = false;
        Check("read.recovers_after_failures", p.TryGetState(out var recovered) && recovered.Count == 0 && recovered.Generation == 3ul && p.LastStatus == OreoStatus.Ok);
        Check("read.failures_still_invoked_host", _readCalls > calls);
        FreeHost(host);
    }

    private static int Main()
    {
        GuardTests();
        ContributionTypeTests();
        ApplyAndReadTests();
        LocalValidationTests();
        HostRefusalTests();
        ReadFailureAndRetryTests();
        Console.WriteLine($"[LOCAL-PRES-TESTS] RESULT passed={_passed} failed={_failed}");
        return _failed == 0 ? 0 : 1;
    }
}

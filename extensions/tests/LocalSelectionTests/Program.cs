// C2/C3 managed self-check for the generic local selection SDK facade.
//
// Drives the real public Oreo.Extensions.Sdk API (ExtensionContext.Selection,
// LocalSelectionSnapshot/Receipt, LocalSelection operations) against a fake
// OreoHostApi whose three appended callbacks model the Rust host contract:
// LocalSelectionRead (24-byte info + ordered u64 stable IDs, two-call copy),
// LocalSelectionApply (typed accepted/refused receipt) and
// LocalSelectionOutcomes (non-destructive terminal outcomes after a sequence).
// This proves the managed guard, codec, operation validation, status/reason
// mapping and poll-change/outcome semantics without an engine rebuild; the
// engine-side mailbox and stock selection routing are covered by the Rust
// unit tests and the real muted probe.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using Oreo.Extensions;

namespace LocalSelectionTests;

internal static unsafe class Program
{
    private static readonly IntPtr FakeCtx = (IntPtr)0x5EED;
    private static readonly List<string> Logs = new();

    // Fake published snapshot.
    private static ulong _revision;
    private static ulong _epoch;
    private static uint _flags;
    private static ulong[] _ids = Array.Empty<ulong>();
    private static bool _growOnce;
    private static int _readError;
    private static int _outcomesError;
    private static int _outcomesRetained = 128;

    // Fake authorization + pending queue + outcomes.
    private static bool _authorized = true;
    private static uint _scopeReason;
    private static ulong _nextSequence = 1;
    private static int _queueLimit = 32;
    private static readonly List<(uint Op, ulong[] Ids, ulong Seq)> Requests = new();
    private static readonly List<OreoLocalSelectionReceipt> Outcomes = new();

    private static int _passed;
    private static int _failed;

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static int ReadCallback(IntPtr ctx, OreoLocalSelectionInfo* outInfo, ulong* ids, uint capacity)
    {
        if (ctx != FakeCtx) return -4;
        if (outInfo == null) return -1;
        if (_readError != 0) return _readError;
        ulong[] published = _growOnce ? AppendGrow() : _ids;
        if (published.Length > ExtensionLocalSelection.MaxSnapshotSubjects) return -6;
        *outInfo = new OreoLocalSelectionInfo
        {
            Revision = _revision,
            Epoch = _epoch,
            Count = (uint)published.Length,
            Flags = _flags,
        };
        if (published.Length == 0) return 0;
        if (ids == null || capacity < (uint)published.Length) return published.Length;
        for (int i = 0; i < published.Length; i++) ids[i] = published[i];
        return 0;
    }

    private static ulong[] AppendGrow()
    {
        _growOnce = false;
        var grown = new ulong[_ids.Length + 1];
        Array.Copy(_ids, grown, _ids.Length);
        grown[^1] = 0x999;
        _ids = grown;
        return _ids;
    }

    private static (uint Status, uint Reason, ulong Sequence) FakeApply(uint op, ulong[] ids)
    {
        if (!_authorized) return (2, 2, 0); // Refused, NotAuthorized
        if (op > 3) return (2, 1, 0);
        if (ids.Length > ExtensionLocalSelection.MaxRequestSubjects) return (2, 10, 0);
        if (op == 3 && ids.Length != 0) return (2, 1, 0);
        foreach (var id in ids)
            if (id == 0) return (2, 1, 0);
        if (_scopeReason != 0) return (2, _scopeReason, 0);
        if (Requests.Count >= _queueLimit) return (2, 8, 0);
        var seq = _nextSequence++;
        Requests.Add((op, ids, seq));
        return (0, 0, seq);
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static int ApplyCallback(IntPtr ctx, uint op, ulong* ids, uint count, OreoLocalSelectionReceipt* receipt)
    {
        if (receipt == null) return 1;
        if (ctx != FakeCtx)
        {
            *receipt = new OreoLocalSelectionReceipt { Status = 2, Reason = 2 };
            return 0;
        }
        if (count > 4096) return 1;
        if (count > 0 && ids == null) return 1;
        var copy = new ulong[count];
        for (int i = 0; i < count; i++) copy[i] = ids[i];
        var (status, reason, sequence) = FakeApply(op, copy);
        *receipt = new OreoLocalSelectionReceipt
        {
            Status = status,
            Reason = reason,
            Sequence = sequence,
            Epoch = _epoch,
            Revision = _revision,
        };
        return 0;
    }

    private static List<OreoLocalSelectionReceipt> OutcomesAfter(ulong after)
    {
        var result = new List<OreoLocalSelectionReceipt>();
        foreach (var outcome in Outcomes)
            if (outcome.Sequence > after) result.Add(outcome);
        if (result.Count > _outcomesRetained)
            result.RemoveRange(0, result.Count - _outcomesRetained);
        return result;
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static int OutcomesCallback(IntPtr ctx, ulong after, OreoLocalSelectionReceipt* outReceipts, uint capacity)
    {
        if (ctx != FakeCtx) return -4;
        if (_outcomesError != 0) return _outcomesError;
        var outcomes = OutcomesAfter(after);
        if (outcomes.Count == 0 || outReceipts == null || capacity < (uint)outcomes.Count) return outcomes.Count;
        for (int i = 0; i < outcomes.Count; i++) outReceipts[i] = outcomes[i];
        return outcomes.Count;
    }

    private static OreoHostApi* AllocateHost(IntPtr ctx, bool withCallbacks = true)
    {
        var host = (OreoHostApi*)NativeMemory.AllocZeroed((nuint)sizeof(OreoHostApi));
        *host = new OreoHostApi
        {
            AbiVersion = (OreoAbi.AbiMajor << 16) | OreoAbi.AbiMinor,
            StructSize = (uint)sizeof(OreoHostApi),
            Capabilities = OreoHostCapabilities.UiV1 | OreoHostCapabilities.ReadModelV1 | OreoHostCapabilities.LocalSelectionV1,
            Ctx = ctx,
            LocalSelectionRead = withCallbacks ? &ReadCallback : null,
            LocalSelectionApply = withCallbacks ? &ApplyCallback : null,
            LocalSelectionOutcomes = withCallbacks ? &OutcomesCallback : null,
        };
        return host;
    }

    private static OreoHostApi* NewHost() => AllocateHost(FakeCtx);

    private static void FreeHost(OreoHostApi* host)
    {
        if (host != null) NativeMemory.Free(host);
    }

    private static void ResetWorld()
    {
        _revision = 0;
        _epoch = 0;
        _flags = 0;
        _ids = Array.Empty<ulong>();
        _growOnce = false;
        _readError = 0;
        _outcomesError = 0;
        _outcomesRetained = 128;
        _authorized = true;
        _scopeReason = 0;
        _nextSequence = 1;
        _queueLimit = 32;
        Requests.Clear();
        Outcomes.Clear();
        Logs.Clear();
    }

    private static void Publish(ulong revision, ulong epoch, uint flags, params ulong[] ids)
    {
        _revision = revision;
        _epoch = epoch;
        _flags = flags;
        _ids = ids;
    }

    private static void Check(string name, bool condition)
    {
        if (condition)
        {
            _passed++;
            Console.WriteLine($"[LOCAL-SEL-TESTS] PASS {name}");
        }
        else
        {
            _failed++;
            Console.WriteLine($"[LOCAL-SEL-TESTS] FAIL {name}");
        }
    }

    private static void Equal<T>(string name, T actual, T expected)
    {
        if (!EqualityComparer<T>.Default.Equals(actual, expected))
            Console.WriteLine($"[LOCAL-SEL-TESTS]   expected={expected} actual={actual}");
        Check(name, EqualityComparer<T>.Default.Equals(actual, expected));
    }

    private static void GuardTests()
    {
        // A null host never reaches any appended slot.
        var none = new ExtensionContext((OreoHostApi*)null);
        Check("guard.null.unavailable", !none.Selection.IsAvailable);
        Check("guard.null.try_get_false", !none.Selection.TryGetSnapshot(out var nullSnap) && nullSnap.IsInactive && none.Selection.LastStatus == OreoStatus.Unsupported);
        var nullReceipt = none.Selection.Replace(new ulong[] { 7 });
        Check("guard.null.apply_refused_unavailable", nullReceipt.IsRefused && nullReceipt.Reason == LocalSelectionReason.Unavailable && nullReceipt.Sequence == 0);
        Check("guard.null.outcomes_false", !none.Selection.TryPollOutcomes(out var nullOutcomes) && nullOutcomes.Length == 0 && none.Selection.LastStatus == OreoStatus.Unsupported);
        var nullThrows = false;
        try { none.Selection.GetSnapshot(); } catch (LocalSelectionHostException ex) { nullThrows = ex.Status == OreoStatus.Unsupported; }
        Check("guard.null.get_throws_unsupported", nullThrows);

        // Legacy 152-byte host: even with the bit and callbacks present it must
        // be rejected before reading offsets 152..175.
        var legacy = NewHost();
        legacy->StructSize = 152;
        var legacyCtx = new ExtensionContext(legacy);
        Check("guard.size152.unavailable", !legacyCtx.Selection.IsAvailable && !legacyCtx.Selection.TryGetSnapshot(out _));
        var legacyApply = legacyCtx.Selection.Clear();
        Check("guard.size152.apply_unavailable", legacyApply.IsRefused && legacyApply.Reason == LocalSelectionReason.Unavailable);
        legacy->StructSize = 175;
        Check("guard.size175.unavailable", !legacyCtx.Selection.IsAvailable);
        legacy->StructSize = (uint)sizeof(OreoHostApi);
        Check("guard.full.available", legacyCtx.Selection.IsAvailable);

        legacy->Capabilities &= ~OreoHostCapabilities.LocalSelectionV1;
        Check("guard.capability_missing.unavailable", !legacyCtx.Selection.IsAvailable);
        legacy->Capabilities |= OreoHostCapabilities.LocalSelectionV1;

        legacy->AbiVersion = (2u << 16) | 0u;
        Check("guard.abi_major_mismatch.unavailable", !legacyCtx.Selection.IsAvailable);
        legacy->AbiVersion = (OreoAbi.AbiMajor << 16) | OreoAbi.AbiMinor;

        var read = legacy->LocalSelectionRead;
        var apply = legacy->LocalSelectionApply;
        var outcomes = legacy->LocalSelectionOutcomes;
        legacy->LocalSelectionRead = null;
        Check("guard.read_null.unavailable", !legacyCtx.Selection.IsAvailable);
        legacy->LocalSelectionRead = read;
        legacy->LocalSelectionApply = null;
        Check("guard.apply_null.unavailable", !legacyCtx.Selection.IsAvailable);
        legacy->LocalSelectionApply = apply;
        legacy->LocalSelectionOutcomes = null;
        Check("guard.outcomes_null.unavailable", !legacyCtx.Selection.IsAvailable);
        legacy->LocalSelectionOutcomes = outcomes;
        Check("guard.all_present.available", legacyCtx.Selection.IsAvailable);
        FreeHost(legacy);
    }

    private static void SnapshotTests()
    {
        ResetWorld();
        var host = NewHost();
        var ctx = new ExtensionContext(host);
        var selection = ctx.Selection;

        Check("snapshot.inactive_initial", selection.TryGetSnapshot(out var initial) && initial.IsInactive && initial.Phase == LocalSelectionPhase.Inactive && initial.Count == 0 && initial.Revision == 0 && initial.Epoch == 0 && !initial.IsPending && !initial.IsCommitted);
        Check("poll.first_true_initial_snapshot", selection.TryPollChange(out var first) && first.Revision == 0 && first.IsInactive);
        Check("poll.second_false_when_unchanged", !selection.TryPollChange(out _));

        Publish(1, 1, LocalSelectionSnapshot.ActiveFlag | LocalSelectionSnapshot.CommittedFlag, 0x166, 0x167, 0x16c);
        Check("poll.change_true_on_committed", selection.TryPollChange(out var committed) && committed.Active && committed.IsCommitted && !committed.IsPending && committed.Phase == LocalSelectionPhase.Committed && committed.Revision == 1 && committed.Epoch == 1);
        Check("snapshot.order_preserved", committed.Count == 3 && committed.StableIds[0] == 0x166 && committed.StableIds[1] == 0x167 && committed.StableIds[2] == 0x16c);
        Check("poll.false_after_observed", !selection.TryPollChange(out _));

        Publish(2, 1, LocalSelectionSnapshot.ActiveFlag | LocalSelectionSnapshot.PendingFlag, 0x166, 0x167, 0x16c);
        Check("poll.change_true_on_pending", selection.TryPollChange(out var pending) && pending.IsPending && !pending.IsCommitted && pending.Phase == LocalSelectionPhase.Pending && pending.Revision == 2 && pending.Epoch == 1);

        // Order is part of the published snapshot: a reorder is a new revision.
        Publish(3, 1, LocalSelectionSnapshot.ActiveFlag | LocalSelectionSnapshot.CommittedFlag, 0x16c, 0x166, 0x167);
        Check("poll.order_change", selection.TryPollChange(out var reordered) && reordered.Revision == 3 && reordered.StableIds[0] == 0x16c && reordered.StableIds[2] == 0x167);

        // Multiple revisions between polls coalesce to the newest snapshot.
        Publish(4, 1, LocalSelectionSnapshot.ActiveFlag | LocalSelectionSnapshot.PendingFlag, 0x166);
        Publish(5, 1, LocalSelectionSnapshot.ActiveFlag | LocalSelectionSnapshot.CommittedFlag, 0x167);
        Publish(6, 1, LocalSelectionSnapshot.ActiveFlag | LocalSelectionSnapshot.PendingFlag, 0x166, 0x167);
        Check("poll.coalesces_to_latest", selection.TryPollChange(out var latest) && latest.Revision == 6 && latest.IsPending && latest.Count == 2);

        // A snapshot that grows between the sizing call and the copy retries.
        Publish(7, 1, LocalSelectionSnapshot.ActiveFlag | LocalSelectionSnapshot.CommittedFlag, 0x10, 0x11);
        _growOnce = true;
        Check("snapshot.grow_between_calls_retried", selection.TryGetSnapshot(out var grown) && grown.Revision == 7 && grown.Count == 3 && grown.StableIds[2] == 0x999);

        // Inactive after teardown: empty, Active/Pending/Committed clear, epoch advances.
        Publish(8, 2, 0);
        Check("poll.teardown_inactive", selection.TryPollChange(out var torn) && torn.IsInactive && torn.Phase == LocalSelectionPhase.Inactive && torn.Count == 0 && torn.Epoch == 2 && torn.Revision == 8 && !torn.IsPending && !torn.IsCommitted);
        Check("poll.false_after_teardown_observed", !selection.TryPollChange(out _));

        // Oversized snapshot is refused as Limit, not truncated.
        _ids = new ulong[ExtensionLocalSelection.MaxSnapshotSubjects + 1];
        _revision = 9;
        Check("snapshot.oversized_limit", !selection.TryGetSnapshot(out _) && selection.LastStatus == OreoStatus.Limit);
        _ids = new ulong[] { 0x166 };

        // Read error is classified; the change baseline is untouched.
        _readError = -4;
        Check("read.error_classified", !selection.TryGetSnapshot(out _) && selection.LastStatus == OreoStatus.Refused);
        var threw = false;
        try { selection.GetSnapshot(); } catch (LocalSelectionHostException ex) { threw = ex.Status == OreoStatus.Refused; }
        Check("read.get_throws_classified", threw);
        Check("read.error_does_not_advance_baseline", !selection.TryPollChange(out _));
        _readError = 0;
        Publish(10, 2, LocalSelectionSnapshot.ActiveFlag | LocalSelectionSnapshot.CommittedFlag, 0x166);
        Check("read.recovers_after_error", selection.TryPollChange(out var recovered) && recovered.Revision == 10 && recovered.Count == 1);
        Check("snapshot.to_array_copy", recovered.ToArray().Length == 1 && !ReferenceEquals(recovered.ToArray(), recovered.ToArray()));

        // A runtime whose host token is not authorized reads -4 (Refused).
        ResetWorld();
        var foreign = AllocateHost((IntPtr)0xBAD);
        var foreignCtx = new ExtensionContext(foreign);
        Check("foreign.guard_passes", foreignCtx.Selection.IsAvailable);
        Check("foreign.read_refused", !foreignCtx.Selection.TryGetSnapshot(out _) && foreignCtx.Selection.LastStatus == OreoStatus.Refused);
        var foreignReceipt = foreignCtx.Selection.Clear();
        Check("foreign.apply_not_authorized", foreignReceipt.IsRefused && foreignReceipt.Reason == LocalSelectionReason.NotAuthorized);
        FreeHost(foreign);
        FreeHost(host);
    }

    private static void ApplyTests()
    {
        ResetWorld();
        var host = NewHost();
        var ctx = new ExtensionContext(host);
        var selection = ctx.Selection;
        Publish(1, 1, LocalSelectionSnapshot.ActiveFlag | LocalSelectionSnapshot.CommittedFlag, 0x166);

        // SDK-side argument validation never calls the host.
        var clearIds = selection.Apply(LocalSelectionOperation.Clear, new ulong[] { 1 });
        Check("apply.clear_with_ids_refused_locally", clearIds.IsRefused && clearIds.Reason == LocalSelectionReason.InvalidArgument && Requests.Count == 0);
        var unknownOp = selection.Apply((LocalSelectionOperation)9, new ulong[] { 1 });
        Check("apply.unknown_op_refused_locally", unknownOp.IsRefused && unknownOp.Reason == LocalSelectionReason.InvalidArgument && Requests.Count == 0);
        var oversized = new ulong[ExtensionLocalSelection.MaxRequestSubjects + 1];
        Array.Fill(oversized, 1UL);
        var tooMany = selection.Replace(oversized);
        Check("apply.oversized_refused_locally_limit", tooMany.IsRefused && tooMany.Reason == LocalSelectionReason.Limit && Requests.Count == 0);

        // Host-side admission errors map to typed refusals.
        var zero = selection.Replace(new ulong[] { 0 });
        Check("apply.zero_id_refused_by_host", zero.IsRefused && zero.Reason == LocalSelectionReason.InvalidArgument && zero.Sequence == 0);

        _authorized = false;
        var unauthorized = selection.Clear();
        Check("apply.host_not_authorized", unauthorized.IsRefused && unauthorized.Reason == LocalSelectionReason.NotAuthorized);
        _authorized = true;

        // Live scope refusals from the host receipt.
        foreach (var (code, reason) in new (uint, LocalSelectionReason)[]
        {
            (3, LocalSelectionReason.Inactive),
            (4, LocalSelectionReason.Replay),
            (5, LocalSelectionReason.Watcher),
            (6, LocalSelectionReason.InputLocked),
            (7, LocalSelectionReason.NoLocalPlayer),
            (8, LocalSelectionReason.QueueLimit),
        })
        {
            _scopeReason = code;
            var refused = selection.Add(new ulong[] { 0x166 });
            Check($"apply.refusal_maps_{reason}", refused.IsRefused && refused.Reason == reason && refused.Sequence == 0 && !refused.Succeeded);
        }
        _scopeReason = 0;

        // Accepted operations carry the monotonic sequence and snapshot epoch/revision.
        var replace = selection.Replace(new ulong[] { 0x166, 0x167 });
        Check("apply.replace_accepted", replace.IsAccepted && replace.Succeeded && replace.Reason == LocalSelectionReason.None && replace.Sequence == 1 && replace.Epoch == 1 && replace.Revision == 1 && !replace.IsRefused);
        var add = selection.Add(new ulong[] { 0x16c });
        var remove = selection.Remove(new ulong[] { 0x166 });
        var clear = selection.Clear();
        Check("apply.sequence_monotonic", add.Sequence == 2 && remove.Sequence == 3 && clear.Sequence == 4);
        Check("apply.accepted_all", add.IsAccepted && remove.IsAccepted && clear.IsAccepted);
        Check("apply.host_received_replace", Requests.Count == 4 && Requests[0].Op == 0 && Requests[0].Ids.Length == 2 && Requests[0].Ids[0] == 0x166 && Requests[0].Ids[1] == 0x167);
        Check("apply.host_received_add", Requests[1].Op == 1 && Requests[1].Ids.Length == 1 && Requests[1].Ids[0] == 0x16c);
        Check("apply.host_received_remove", Requests[2].Op == 2 && Requests[2].Ids.Length == 1 && Requests[2].Ids[0] == 0x166);
        Check("apply.host_received_clear", Requests[3].Op == 3 && Requests[3].Ids.Length == 0);

        // Queue limit maps from the host receipt.
        _queueLimit = 4;
        var full = selection.Add(new ulong[] { 0x16c });
        Check("apply.queue_limit_mapped", full.IsRefused && full.Reason == LocalSelectionReason.QueueLimit);
        _queueLimit = 32;

        // Empty Add/Remove still submit a valid request (the engine reports NoChange).
        Requests.Clear();
        var emptyAdd = selection.Add(ReadOnlySpan<ulong>.Empty);
        var emptyRemove = selection.Remove(ReadOnlySpan<ulong>.Empty);
        Check("apply.empty_add_remove_submit", emptyAdd.IsAccepted && emptyRemove.IsAccepted && Requests.Count == 2 && Requests[0].Ids.Length == 0 && Requests[1].Ids.Length == 0);

        FreeHost(host);
    }

    private static void OutcomeTests()
    {
        ResetWorld();
        var host = NewHost();
        var ctx = new ExtensionContext(host);
        var selection = ctx.Selection;
        Publish(1, 1, LocalSelectionSnapshot.ActiveFlag | LocalSelectionSnapshot.CommittedFlag);
        var first = selection.Replace(new ulong[] { 0x166 });
        var second = selection.Add(new ulong[] { 0x999 });
        var third = selection.Remove(new ulong[] { 0x166 });
        Check("outcomes.three_accepted", first.IsAccepted && second.IsAccepted && third.IsAccepted);

        Outcomes.Add(new OreoLocalSelectionReceipt { Status = 1, Reason = 0, Sequence = first.Sequence, Epoch = 1, Revision = 2 });
        Outcomes.Add(new OreoLocalSelectionReceipt { Status = 1, Reason = 9, Sequence = second.Sequence, Epoch = 1, Revision = 2 });
        Outcomes.Add(new OreoLocalSelectionReceipt { Status = 2, Reason = 6, Sequence = third.Sequence, Epoch = 1, Revision = 3 });
        var polled = selection.PollOutcomes();
        Check("outcomes.three_returned_in_order", polled.Length == 3 && polled[0].Sequence == first.Sequence && polled[1].Sequence == second.Sequence && polled[2].Sequence == third.Sequence);
        Check("outcomes.applied_none", polled[0].IsApplied && polled[0].Reason == LocalSelectionReason.None && polled[0].Succeeded && !polled[0].IsNoChange && polled[0].Epoch == 1 && polled[0].Revision == 2);
        Check("outcomes.applied_no_change", polled[1].IsApplied && polled[1].IsNoChange && polled[1].Reason == LocalSelectionReason.NoChange && polled[1].Succeeded);
        Check("outcomes.refused_input_locked", polled[2].IsRefused && polled[2].Reason == LocalSelectionReason.InputLocked && !polled[2].Succeeded && polled[2].Revision == 3);
        Check("outcomes.second_poll_empty", selection.PollOutcomes().Length == 0);

        Outcomes.Add(new OreoLocalSelectionReceipt { Status = 1, Reason = 0, Sequence = third.Sequence + 1, Epoch = 1, Revision = 4 });
        var next = selection.PollOutcomes();
        Check("outcomes.only_newer_sequence", next.Length == 1 && next[0].Sequence == third.Sequence + 1 && next[0].IsApplied && next[0].Revision == 4);
        Check("outcomes.third_poll_empty", selection.PollOutcomes().Length == 0);

        // Outcome history is bounded: only the newest retained outcomes are returned.
        Outcomes.Clear();
        for (ulong i = 0; i < 200; i++)
            Outcomes.Add(new OreoLocalSelectionReceipt { Status = 1, Reason = 0, Sequence = 1000 + i, Epoch = 1, Revision = 5 });
        _outcomesRetained = 128;
        var bounded = selection.PollOutcomes();
        Check("outcomes.bounded_newest_128", bounded.Length == 128 && bounded[0].Sequence == 1072 && bounded[^1].Sequence == 1199);

        // Transport errors are classified and do not consume outcomes.
        _outcomesError = -6;
        Check("outcomes.error_limit", !selection.TryPollOutcomes(out var errorOut) && errorOut.Length == 0 && selection.LastStatus == OreoStatus.Limit);
        _outcomesError = 0;
        Outcomes.Add(new OreoLocalSelectionReceipt { Status = 1, Reason = 0, Sequence = 1300, Epoch = 1, Revision = 6 });
        Check("outcomes.recover_after_error", selection.TryPollOutcomes(out var recovered) && recovered.Length == 1 && recovered[0].Sequence == 1300);

        FreeHost(host);
    }

    private static int Main()
    {
        Console.WriteLine("[LOCAL-SEL-TESTS] start schema=local-selection-v1");
        Console.WriteLine($"[LOCAL-SEL-TESTS] abi sizeof(OreoHostApi)={sizeof(OreoHostApi)} info={sizeof(OreoLocalSelectionInfo)} receipt={sizeof(OreoLocalSelectionReceipt)} capability={OreoHostCapabilities.LocalSelectionV1}");
        GuardTests();
        SnapshotTests();
        ApplyTests();
        OutcomeTests();
        Console.WriteLine($"[LOCAL-SEL-TESTS] done passed={_passed} failed={_failed}");
        return _failed == 0 ? 0 : 1;
    }
}

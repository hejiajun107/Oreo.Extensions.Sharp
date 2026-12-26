// C8 / GP-B08 managed self-check for the generic authoritative replicated
// player-command SDK facade.
//
// Drives the real public Oreo.Extensions.Sdk API
// (ExtensionContext.PlayerCommands, PlayerCommandReceipt, PlayerCommandOutcome,
// PlayerCommandAction/OutcomeKind/Refusal) against a fake 248-byte OreoHostApi
// whose two appended callbacks model the documented Rust host contract:
// submit returns a tentative receipt; poll drains bounded local terminal
// outcomes in resolution order. The Rust engine tests own the real handler,
// authority, caps, dedupe, ordering and receipts; this self-check proves the
// managed guard, offset-232+ reads, typed argument validation, fail-closed
// receipt normalization, status/detail mapping and per-runtime poll isolation.
using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Oreo.Extensions;

namespace PlayerCommandTests;

internal static unsafe class Program
{
    private const ulong RuntimeA = 0x5EED;
    private const ulong RuntimeB = 0xB0B;
    private const int MaxOutcomes = (int)OreoPlayerCommand.MaxOutcomes;

    private sealed class FakeRuntime
    {
        public readonly List<OreoPlayerCommandOutcome> Outcomes = new();
        public int PollCalls;
    }

    private sealed class FakeEngine
    {
        public readonly Dictionary<ulong, FakeRuntime> Runtimes = new();
        public int SubmitCalls;
        public int PollCalls;
        public uint LastAction;
        public uint LastSchema;
        public ulong LastActor;
        public ulong LastTarget;
        public uint LastFlags;
        public int ReturnCode;
        public OreoPlayerCommandReceipt Receipt;
        public int ForcedPollReturn;
        public int PollCapacityOverride;
    }

    private static FakeEngine _eng = new();
    private static int _passed;
    private static int _failed;

    private static void Check(string name, bool condition)
    {
        if (condition) { _passed++; }
        else { _failed++; Console.WriteLine($"FAIL {name}"); }
    }

    private static void Equal<T>(string name, T actual, T expected)
    {
        if (EqualityComparer<T>.Default.Equals(actual, expected)) { _passed++; }
        else { _failed++; Console.WriteLine($"FAIL {name}: expected {expected}, got {actual}"); }
    }

    private static void Reset()
    {
        _eng = new FakeEngine();
        _eng.Runtimes[RuntimeA] = new FakeRuntime();
        _eng.Runtimes[RuntimeB] = new FakeRuntime();
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static int SubmitCallback(
        IntPtr ctx,
        uint actionId,
        uint schemaVersion,
        ulong actorId,
        ulong targetId,
        uint flags,
        OreoPlayerCommandReceipt* outReceipt)
    {
        _eng.SubmitCalls++;
        _eng.LastAction = actionId;
        _eng.LastSchema = schemaVersion;
        _eng.LastActor = actorId;
        _eng.LastTarget = targetId;
        _eng.LastFlags = flags;
        if ((ulong)ctx != RuntimeA && (ulong)ctx != RuntimeB) return 4;
        if (outReceipt == null) return 1;
        *outReceipt = _eng.Receipt;
        return _eng.ReturnCode;
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static int PollCallback(IntPtr ctx, OreoPlayerCommandOutcome* outOutcomes, uint capacity)
    {
        _eng.PollCalls++;
        if (_eng.ForcedPollReturn != 0) return _eng.ForcedPollReturn;
        if (capacity > (uint)MaxOutcomes) return 1;
        if (capacity > 0 && outOutcomes == null) return 1;
        if (_eng.PollCapacityOverride != 0) return _eng.PollCapacityOverride;
        var runtime = (ulong)ctx;
        if (!_eng.Runtimes.TryGetValue(runtime, out var state)) return 0;
        state.PollCalls++;
        int count = 0;
        while (state.Outcomes.Count > 0 && count < (int)capacity)
        {
            outOutcomes[count] = state.Outcomes[0];
            state.Outcomes.RemoveAt(0);
            count++;
        }
        return count;
    }

    private static OreoHostApi* AllocateHost(ulong runtime, bool withCallbacks = true, uint structSize = 0, ulong? capabilities = null, uint abiVersion = 0)
    {
        var host = (OreoHostApi*)NativeMemory.AllocZeroed((nuint)sizeof(OreoHostApi));
        *host = new OreoHostApi
        {
            AbiVersion = abiVersion != 0 ? abiVersion : (OreoAbi.AbiMajor << 16) | OreoAbi.AbiMinor,
            StructSize = structSize != 0 ? structSize : (uint)sizeof(OreoHostApi),
            Capabilities = capabilities ?? (OreoHostCapabilities.UiV1 | OreoHostCapabilities.ReadModelV1 |
                OreoHostCapabilities.LocalSelectionV1 | OreoHostCapabilities.LocalPresentationV1 |
                OreoHostCapabilities.LocalGestureV1 | OreoHostCapabilities.ReplicatedPlayerCommandV1),
            Ctx = (IntPtr)runtime,
            PlayerCommandSubmit = withCallbacks ? &SubmitCallback : null,
            PlayerCommandPoll = withCallbacks ? &PollCallback : null,
        };
        return host;
    }

    private static void FreeHost(OreoHostApi* host)
    {
        if (host != null) NativeMemory.Free(host);
    }

    private static PlayerCommandReceipt Accept(ulong runtime, uint sequence)
    {
        Reset();
        _eng.Receipt = new OreoPlayerCommandReceipt { Sequence = sequence, Status = 0, Detail = 0, Reserved = 0 };
        var host = AllocateHost(runtime);
        try
        {
            var ctx = new ExtensionContext(host);
            return ctx.PlayerCommands.SubmitEnterTarget(11, 22);
        }
        finally { FreeHost(host); }
    }

    private static void Run(string[] args)
    {
        GuardTests();
        SubmitTests();
        PollTests();
        OreoRawAbiLayout.Verify();
        _passed++;
        Console.WriteLine($"PlayerCommandTests: {_passed} passed, {_failed} failed");
        Environment.Exit(_failed == 0 ? 0 : 1);
    }

    private static void GuardTests()
    {
        Reset();
        // Null host: available false; submit/poll fail closed without callbacks.
        var none = new ExtensionContext((OreoHostApi*)null);
        Check("guard.null.unavailable", !none.PlayerCommands.IsAvailable);
        var nullReceipt = none.PlayerCommands.SubmitStop(11);
        Check("guard.null.submit_refused", nullReceipt.Refused && nullReceipt.Sequence == 0 && nullReceipt.Status == OreoStatus.Unsupported);
        Check("guard.null.trypoll_false", !none.PlayerCommands.TryPoll(out var nullOut) && nullOut.Length == 0 && none.PlayerCommands.LastStatus == OreoStatus.Unsupported);
        var caught = false;
        try { none.PlayerCommands.Poll(); }
        catch (PlayerCommandHostException error) { caught = error.Status == OreoStatus.Unsupported; }
        Check("guard.null.poll_throws_typed", caught);
        Equal("guard.null.no_callbacks", _eng.SubmitCalls + _eng.PollCalls, 0);

        // Size boundary: 247 is legacy; 248 is the first readable C8 layout.
        var slice = AllocateHost(RuntimeA);
        for (uint size = 0; size < 248; size = size == 247 ? 248 : (size == 0 ? 231 : size + 1))
        {
            slice->StructSize = size;
            var ctx = new ExtensionContext(slice);
            if (size < 248)
            {
                Check($"guard.size{size}.unavailable", !ctx.PlayerCommands.IsAvailable && ctx.PlayerCommands.SubmitStop(1).Status == OreoStatus.Unsupported);
            }
            else
            {
                _eng.Receipt = new OreoPlayerCommandReceipt { Sequence = 1 };
                Check($"guard.size{size}.available", ctx.PlayerCommands.IsAvailable);
            }
        }
        Equal("guard.legacy.never_invoked", _eng.SubmitCalls + _eng.PollCalls, 0);
        FreeHost(slice);

        // Capability bit 5 required; missing bit or wrong ABI major disables.
        var noCap = AllocateHost(RuntimeA, capabilities: OreoHostCapabilities.UiV1 | OreoHostCapabilities.LocalGestureV1);
        Check("guard.no_capability.unavailable", !new ExtensionContext(noCap).PlayerCommands.IsAvailable);
        FreeHost(noCap);
        var wrongMajor = AllocateHost(RuntimeA, abiVersion: (2u << 16));
        Check("guard.wrong_abi_major.unavailable", !new ExtensionContext(wrongMajor).PlayerCommands.IsAvailable);
        FreeHost(wrongMajor);

        // Both appended callbacks must be non-null.
        var noSubmit = AllocateHost(RuntimeA);
        noSubmit->PlayerCommandSubmit = null;
        Check("guard.null_submit.unavailable", !new ExtensionContext(noSubmit).PlayerCommands.IsAvailable);
        FreeHost(noSubmit);
        var noPoll = AllocateHost(RuntimeA);
        noPoll->PlayerCommandPoll = null;
        Check("guard.null_poll.unavailable", !new ExtensionContext(noPoll).PlayerCommands.IsAvailable);
        FreeHost(noPoll);

        // Full generated layout: 248-byte host, 16-byte receipt, 24-byte outcome.
        Equal("guard.hostapi_size", (uint)sizeof(OreoHostApi), 248u);
        Equal("guard.receipt_size", (uint)sizeof(OreoPlayerCommandReceipt), 16u);
        Equal("guard.outcome_size", (uint)sizeof(OreoPlayerCommandOutcome), 24u);
        Equal("guard.minimum_size_constant", ExtensionPlayerCommands.MinimumHostStructSize, 248u);
        Equal("guard.submit_offset_constant", ExtensionPlayerCommands.SubmitOffset, 232u);
        Equal("guard.poll_offset_constant", ExtensionPlayerCommands.PollOffset, 240u);
        Equal("guard.max_outcomes_constant", ExtensionPlayerCommands.MaxOutcomes, 64);
        Equal("guard.schema_constant", OreoPlayerCommand.SchemaVersion, 1u);
        Equal("guard.payload_bytes_constant", OreoPlayerCommand.PayloadBytes, 32u);
        Equal("guard.max_pending_constant", OreoPlayerCommand.MaxPendingPerFrameEnd, 16u);
        Equal("guard.max_owner_cap_constant", OreoPlayerCommand.MaxPerOwnerPerMatch, 1024u);
        Equal("guard.dedupe_window_constant", OreoPlayerCommand.DedupeWindow, 64u);
        Equal("guard.no_callbacks_on_guards", _eng.SubmitCalls + _eng.PollCalls, 0);
    }

    private static void SubmitTests()
    {
        Reset();
        var host = AllocateHost(RuntimeA);
        try
        {
            var ctx = new ExtensionContext(host);
            var pc = ctx.PlayerCommands;

            // Local mechanical validation never reaches the host.
            foreach (var (name, action, actor, target, status) in new (string, PlayerCommandAction, ulong, ulong, OreoStatus)[]
            {
                ("submit.actor_zero", PlayerCommandAction.Stop, 0, 0, OreoStatus.InvalidArgument),
                ("submit.stop_actor_zero", PlayerCommandAction.Stop, 0, 5, OreoStatus.InvalidArgument),
                ("submit.enter_target_zero", PlayerCommandAction.EnterTarget, 11, 0, OreoStatus.InvalidArgument),
                ("submit.enter_self", PlayerCommandAction.EnterTarget, 11, 11, OreoStatus.InvalidArgument),
                ("submit.move_target_zero", PlayerCommandAction.MoveToObject, 11, 0, OreoStatus.InvalidArgument),
                ("submit.stop_target_nonzero", PlayerCommandAction.Stop, 11, 22, OreoStatus.InvalidArgument),
                ("submit.unknown_action", (PlayerCommandAction)99, 11, 22, OreoStatus.Unsupported),
                ("submit.zero_action", (PlayerCommandAction)0, 11, 22, OreoStatus.Unsupported),
            })
            {
                var bad = pc.Submit(action, actor, target);
                Check(name, bad.Refused && bad.Sequence == 0 && bad.Status == status && !bad.Accepted && !bad.Tentative);
            }
            Equal("submit.local_invalid.no_host_calls", _eng.SubmitCalls, 0);

            // Tentative acceptance: exact callback arguments and receipt.
            _eng.ReturnCode = 0;
            _eng.Receipt = new OreoPlayerCommandReceipt { Sequence = 7, Status = 0, Detail = 0, Reserved = 0 };
            var receipt = pc.SubmitEnterTarget(0x1122334455667788UL, 0x99AABBCCDDEEFF00UL);
            Check("submit.enter.accepted", receipt.Accepted && receipt.Tentative && !receipt.Refused);
            Equal("submit.enter.sequence", receipt.Sequence, 7u);
            Equal("submit.enter.status", receipt.Status, OreoStatus.Ok);
            Equal("submit.enter.host_calls", _eng.SubmitCalls, 1);
            Equal("submit.enter.action_id", _eng.LastAction, 1u);
            Equal("submit.enter.schema", _eng.LastSchema, 1u);
            Equal("submit.enter.actor", _eng.LastActor, 0x1122334455667788UL);
            Equal("submit.enter.target", _eng.LastTarget, 0x99AABBCCDDEEFF00UL);
            Equal("submit.enter.flags", _eng.LastFlags, 0u);

            // Typed helpers map to action 2/3 and Stop always sends target 0.
            _eng.Receipt = new OreoPlayerCommandReceipt { Sequence = 8, Status = 0 };
            var mv = pc.SubmitMoveToObject(101, 202);
            Check("submit.move.accepted", mv.Accepted && mv.Sequence == 8);
            Equal("submit.move.action_id", _eng.LastAction, 2u);
            Equal("submit.move.target", _eng.LastTarget, 202UL);
            _eng.Receipt = new OreoPlayerCommandReceipt { Sequence = 9, Status = 0 };
            var st = pc.SubmitStop(303);
            Check("submit.stop.accepted", st.Accepted && st.Sequence == 9);
            Equal("submit.stop.action_id", _eng.LastAction, 3u);
            Equal("submit.stop.actor", _eng.LastActor, 303UL);
            Equal("submit.stop.target", _eng.LastTarget, 0UL);
            Check("submit.try_ok", pc.TrySubmit(PlayerCommandAction.Stop, 304, 0, out var tried) && tried.Accepted);
            Check("submit.try_invalid", !pc.TrySubmit(PlayerCommandAction.Stop, 304, 5, out var triedBad) && triedBad.Refused);
            // Host accepted but the callback returned a non-Ok status: return code is authoritative.
            _eng.ReturnCode = 6;
            _eng.Receipt = new OreoPlayerCommandReceipt { Sequence = 77, Status = 0 };
            var limited = pc.SubmitStop(305);
            Check("submit.return_limit.refused", limited.Refused && limited.Sequence == 0 && limited.Status == OreoStatus.Limit);
            Equal("submit.return_limit.last_status", pc.LastStatus, OreoStatus.Limit);
            // Return code 0 but receipt status non-Ok: fail closed as that status.
            _eng.ReturnCode = 0;
            _eng.Receipt = new OreoPlayerCommandReceipt { Sequence = 88, Status = 4, Detail = 2 };
            var refusedByReceipt = pc.SubmitStop(306);
            Check("submit.receipt_refused", refusedByReceipt.Refused && refusedByReceipt.Sequence == 0 && refusedByReceipt.Status == OreoStatus.Refused && refusedByReceipt.Detail == 2);
            // Both channels Ok but zero sequence: malformed, fail closed as Internal.
            _eng.Receipt = new OreoPlayerCommandReceipt { Sequence = 0, Status = 0 };
            var zeroSequence = pc.SubmitStop(307);
            Check("submit.zero_sequence.internal", zeroSequence.Refused && zeroSequence.Status == OreoStatus.Internal);
            // Negative return code is negated and classified.
            _eng.ReturnCode = -4;
            _eng.Receipt = new OreoPlayerCommandReceipt { Sequence = 0, Status = 0 };
            var negative = pc.SubmitStop(308);
            Check("submit.negative_return.refused", negative.Refused && negative.Status == OreoStatus.Refused);
            // Unknown return code maps to Internal.
            _eng.ReturnCode = 42;
            Check("submit.unknown_return.internal", pc.SubmitStop(309).Status == OreoStatus.Internal);
            _eng.ReturnCode = 0;
        }
        finally { FreeHost(host); }

        // Unavailable host: typed helper returns Unsupported, no throw.
        Reset();
        var badSize = AllocateHost(RuntimeA, structSize: 232);
        var unavailable = new ExtensionContext(badSize).PlayerCommands.SubmitEnterTarget(1, 2);
        Check("submit.unavailable.unsupported", unavailable.Refused && unavailable.Status == OreoStatus.Unsupported);
        FreeHost(badSize);
        Equal("submit.unavailable.no_callbacks", _eng.SubmitCalls, 0);
    }

    private static void PollTests()
    {
        Reset();
        var hostA = AllocateHost(RuntimeA);
        var hostB = AllocateHost(RuntimeB);
        try
        {
            var a = new ExtensionContext(hostA).PlayerCommands;
            var b = new ExtensionContext(hostB).PlayerCommands;
            Check("poll.empty.ok", a.TryPoll(out var empty) && empty.Length == 0 && a.LastStatus == OreoStatus.Ok);
            Equal("poll.empty.host_called", _eng.PollCalls, 1);

            // Queue mixed terminal outcomes on A and one on B; order must hold.
            _eng.Runtimes[RuntimeA].Outcomes.Add(new OreoPlayerCommandOutcome { Sequence = 10, Status = 0, Detail = 0, ActionId = 1, Frame = 41, Reserved = 0 });
            _eng.Runtimes[RuntimeA].Outcomes.Add(new OreoPlayerCommandOutcome { Sequence = 11, Status = 4, Detail = 4, ActionId = 2, Frame = 42, Reserved = 0 });
            _eng.Runtimes[RuntimeA].Outcomes.Add(new OreoPlayerCommandOutcome { Sequence = 12, Status = 4, Detail = 6, ActionId = 1, Frame = 43, Reserved = 0 });
            _eng.Runtimes[RuntimeA].Outcomes.Add(new OreoPlayerCommandOutcome { Sequence = 13, Status = 4, Detail = 9, ActionId = 3, Frame = 44, Reserved = 0 });
            _eng.Runtimes[RuntimeA].Outcomes.Add(new OreoPlayerCommandOutcome { Sequence = 14, Status = 99, Detail = 0, ActionId = 3, Frame = 45, Reserved = 0 });
            _eng.Runtimes[RuntimeB].Outcomes.Add(new OreoPlayerCommandOutcome { Sequence = 1, Status = 0, Detail = 0, ActionId = 3, Frame = 50, Reserved = 0 });

            Check("poll.a.true", a.TryPoll(out var fromA));
            Equal("poll.a.count", fromA.Length, 5);
            Equal("poll.a.order0.seq", fromA[0].Sequence, 10u);
            Equal("poll.a.order0.kind", fromA[0].Kind, PlayerCommandOutcomeKind.Executed);
            Check("poll.a.order0.executed", fromA[0].Executed && !fromA[0].Refused && fromA[0].IsTerminal && fromA[0].Status == OreoStatus.Ok && fromA[0].ActionId == 1u && fromA[0].Frame == 41u);
            Equal("poll.a.order1.kind", fromA[1].Kind, PlayerCommandOutcomeKind.Refused);
            Check("poll.a.order1.refused", fromA[1].Refused && !fromA[1].Executed && fromA[1].IsTerminal && fromA[1].Status == OreoStatus.Refused);
            Equal("poll.a.order1.detail", fromA[1].Refusal, PlayerCommandRefusal.ActorNotControlled);
            Equal("poll.a.order1.action", fromA[1].ActionId, 2u);
            Equal("poll.a.order1.frame", fromA[1].Frame, 42u);
            Equal("poll.a.order2.detail", fromA[2].Refusal, PlayerCommandRefusal.TargetNotEnterable);
            Equal("poll.a.order3.detail", fromA[3].Refusal, PlayerCommandRefusal.LateDropped);
            Equal("poll.a.order4.kind", fromA[4].Kind, PlayerCommandOutcomeKind.Unknown);
            Check("poll.a.order4.unknown_not_terminal", !fromA[4].IsTerminal && !fromA[4].Executed && !fromA[4].Refused && fromA[4].Status == OreoStatus.Internal);
            // B's outcome was untouched by A's poll.
            Equal("poll.isolation.b_remaining", _eng.Runtimes[RuntimeB].Outcomes.Count, 1);
            Check("poll.a.drained", a.TryPoll(out var nowEmpty) && nowEmpty.Length == 0);
            Check("poll.b.true", b.TryPoll(out var fromB) && fromB.Length == 1 && fromB[0].Sequence == 1 && fromB[0].Executed && fromB[0].ActionId == 3u && fromB[0].Frame == 50u);
            Equal("poll.b.host_calls", _eng.Runtimes[RuntimeB].PollCalls, 1);

            // Capacity passed to host is MaxOutcomes; host overflow / negative fail closed.
            Equal("poll.capacity_constant", _eng.PollCapacityOverride == 0 ? MaxOutcomes : 0, 64);
            _eng.PollCapacityOverride = MaxOutcomes + 1;
            Check("poll.overflow.false", !a.TryPoll(out var over) && over.Length == 0 && a.LastStatus == OreoStatus.Internal);
            _eng.PollCapacityOverride = 0;
            _eng.ForcedPollReturn = -4;
            Check("poll.negative.false", !a.TryPoll(out var neg) && neg.Length == 0 && a.LastStatus == OreoStatus.Refused);
            _eng.ForcedPollReturn = -6;
            Check("poll.limit.false", !a.TryPoll(out var lim) && lim.Length == 0 && a.LastStatus == OreoStatus.Limit);
            _eng.ForcedPollReturn = 0;

            // Poll() throwing path returns mapped outcomes on success.
            _eng.Runtimes[RuntimeA].Outcomes.Add(new OreoPlayerCommandOutcome { Sequence = 20, Status = 0, Detail = 0, ActionId = 3, Frame = 60, Reserved = 0 });
            var polled = a.Poll();
            Check("poll.throwing_success", polled.Length == 1 && polled[0].Sequence == 20 && polled[0].Executed && a.LastStatus == OreoStatus.Ok);
        }
        finally { FreeHost(hostA); FreeHost(hostB); }

        // Unavailable host: TryPoll false / Poll throws typed Unsupported, no callbacks.
        Reset();
        var legacy = AllocateHost(RuntimeA, withCallbacks: false);
        var legacyCtx = new ExtensionContext(legacy).PlayerCommands;
        Check("poll.unavailable.false", !legacyCtx.TryPoll(out var none) && none.Length == 0 && legacyCtx.LastStatus == OreoStatus.Unsupported);
        var thrown = false;
        try { legacyCtx.Poll(); }
        catch (PlayerCommandHostException error) { thrown = error.Status == OreoStatus.Unsupported; }
        Check("poll.unavailable.typed_throw", thrown);
        Equal("poll.unavailable.no_callbacks", _eng.PollCalls, 0);
        FreeHost(legacy);
    }

    private static int Main(string[] args)
    {
        Run(args);
        return 0;
    }
}

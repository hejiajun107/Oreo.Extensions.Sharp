using System;
using System.Collections.Generic;
using System.Globalization;
using Oreo.Extensions;

namespace PlayerCommandDemo;

/// <summary>
/// C8 / GP-B08 generic player-command demo/probe: a pure FrameEnd + TechnoUpdate
/// component using only public <c>Oreo.Extensions</c> APIs. It observes live
/// subjects, picks a real pair the engine's read-only relation accepts as
/// can-enter (or uses explicit ids from the environment), submits a stock
/// player order through <see cref="ExtensionContext.PlayerCommands"/>, logs the
/// tentative receipt and every terminal <see cref="PlayerCommandOutcome"/>,
/// then reads the actor's public Mission/Target back to show the authoritative
/// effect. A later Stop order shows a second allowlisted stock action and its
/// terminal receipt. Nothing here is Mars-named or touches simulation state
/// directly: only the engine's authoritative command channel writes gameplay.
/// <para>
/// Environment overrides (optional): <c>VERA20K_PLAYER_COMMAND_DEMO_ACTION</c>
/// = enter (default) | move | stop; <c>..._START_FRAME</c> (default 60);
/// <c>..._ACTOR</c>, <c>..._TARGET</c> (decimal stable object ids).
/// </para>
/// </summary>
[OreoExtension(Id = "demo.player.command", Version = "1.0.0", Schema = 1)]
[OreoHookBinding(OreoAbi.HookTechnoUpdate, OreoAbi.HookFrameEnd)]
[OreoGlobal(OreoAbi.HookTechnoUpdate, OreoAbi.HookFrameEnd)]
public partial class PlayerCommandDemoComponent : OreoExtensionBase
{
    public const string Marker = "[PLAYER-CMD]";
    public const string ActionEnvName = "VERA20K_PLAYER_COMMAND_DEMO_ACTION";
    public const string StartFrameEnvName = "VERA20K_PLAYER_COMMAND_DEMO_START_FRAME";
    public const string ActorEnvName = "VERA20K_PLAYER_COMMAND_DEMO_ACTOR";
    public const string TargetEnvName = "VERA20K_PLAYER_COMMAND_DEMO_TARGET";

    private ExtensionContext? _context;
    private readonly HashSet<ulong> _seenSet = new();
    private readonly List<ulong> _seen = new();
    private readonly HashSet<uint> _loggedOutcomes = new();
    private string _mode = "enter";
    private long _startFrame = 60;
    private ulong _overrideActor;
    private ulong _overrideTarget;

    private int _phase; // 0 choosing, 1 primary submitted, 2 stop submitted, 3 done
    private long _primaryFrame = -1;
    private long _stopFrame = -1;
    private uint _primarySequence;
    private uint _stopSequence;
    private int _outcomeCount;
    private ulong _actor;
    private ulong _target;
    private string _primaryAction = "enter";
    private bool _loggedPrimaryOutcome;
    private bool _loggedStopOutcome;

    private static string U(ulong value) => value.ToString(CultureInfo.InvariantCulture);
    private static string F(long value) => value.ToString(CultureInfo.InvariantCulture);

    private static string Clean(string text) =>
        text.Replace('\r', ' ').Replace('\n', ' ').Replace('"', '\'');

    private static void Emit(ExtensionContext context, string text)
    {
        try { context.Log(Marker + " " + text); } catch { }
    }

    private static ulong ParseUlong(string? raw)
    {
        return ulong.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value)
            ? value
            : 0UL;
    }

    private static string ActionName(PlayerCommandAction action) => action switch
    {
        PlayerCommandAction.EnterTarget => "enter",
        PlayerCommandAction.MoveToObject => "move",
        PlayerCommandAction.Stop => "stop",
        _ => "unknown",
    };

    private static string DescribeOutcome(PlayerCommandOutcome outcome) =>
        "seq=" + U(outcome.Sequence) + " kind=" + outcome.Kind + " executed=" + (outcome.Executed ? "true" : "false") +
        " refused=" + (outcome.Refused ? "true" : "false") + " status=" + outcome.Status +
        " action=" + outcome.ActionId + " detail=" + outcome.Refusal + " detail_code=" +
        ((int)outcome.Refusal).ToString(CultureInfo.InvariantCulture) + " frame=" + U(outcome.Frame);

    private void LogReadback(ExtensionContext ctx, long frame, string label)
    {
        if (_actor == 0) return;
        try
        {
            var actor = ctx.Techno(_actor);
            Emit(ctx, "readback frame=" + F(frame) + " label=" + label + " actor=" + U(_actor) + " target=" + U(_target) +
                " mission=" + actor.Mission + " target_ref=" + F(actor.TargetReference) +
                " health=" + F(actor.Health));
        }
        catch (Exception ex)
        {
            Emit(ctx, "readback frame=" + F(frame) + " label=" + label + " actor=" + U(_actor) +
                " status=EXCEPTION type=" + ex.GetType().Name + " message=\"" + Clean(ex.Message) + "\"");
        }
    }

    public override void OnRegister(ExtensionContext context)
    {
        _context = context;
        var rawMode = Environment.GetEnvironmentVariable(ActionEnvName);
        _mode = string.IsNullOrWhiteSpace(rawMode) ? "enter" : rawMode.Trim().ToLowerInvariant();
        if (_mode != "enter" && _mode != "move" && _mode != "stop") _mode = "enter";
        if (long.TryParse(Environment.GetEnvironmentVariable(StartFrameEnvName), NumberStyles.Integer, CultureInfo.InvariantCulture, out var start) && start >= 0 && start <= 100000)
            _startFrame = start;
        _overrideActor = ParseUlong(Environment.GetEnvironmentVariable(ActorEnvName));
        _overrideTarget = ParseUlong(Environment.GetEnvironmentVariable(TargetEnvName));
        bool available;
        try { available = context.PlayerCommands.IsAvailable; } catch { available = false; }
        Emit(context, "register component=demo.player.command version=1.0.0 schema=1 hooks=technoupdate,frameend available=" +
            (available ? "true" : "false") + " mode=" + _mode + " start_frame=" + F(_startFrame) +
            " override_actor=" + U(_overrideActor) + " override_target=" + U(_overrideTarget));
    }

    public override void OnTechnoUpdate(ref TechnoUpdateCall call)
    {
        if (_seen.Count >= 256) return;
        if (_seenSet.Add(call.Subject)) _seen.Add(call.Subject);
    }

    public override void OnFrame(long frame)
    {
        var ctx = _context;
        if (ctx == null) return;
        var commands = ctx.PlayerCommands;
        if (!commands.TryPoll(out var outcomes))
        {
            Emit(ctx, "frame=" + F(frame) + " kind=error op=TryPoll status=" + commands.LastStatus);
            return;
        }
        for (int i = 0; i < outcomes.Length; i++)
        {
            var outcome = outcomes[i];
            _outcomeCount++;
            Emit(ctx, "frame=" + F(frame) + " kind=outcome n=" + F(_outcomeCount) + " " + DescribeOutcome(outcome));
            if (outcome.ActionId == (uint)PlayerCommandAction.Stop)
            {
                _loggedStopOutcome = true;
                LogReadback(ctx, frame, "stop-terminal");
            }
            else
            {
                _loggedPrimaryOutcome = true;
                LogReadback(ctx, frame, "primary-terminal");
            }
        }
        if (_phase == 0)
        {
            if (frame < _startFrame) return;
            if (_seen.Count == 0) { if (frame % 30 == 0) Emit(ctx, "frame=" + F(frame) + " kind=wait seen=0"); return; }
            var subjects = new List<ulong>(_seen);
            subjects.Sort();
            _actor = _overrideActor != 0 ? _overrideActor : subjects[0];
            _target = _overrideTarget;
            PlayerCommandAction action;
            if (_mode == "stop")
            {
                action = PlayerCommandAction.Stop;
                _primaryAction = "stop";
                _target = 0;
            }
            else
            {
                bool pair = _target != 0;
                if (!pair)
                {
                    World world;
                    try { world = World.Global(); } catch (Exception ex)
                    {
                        Emit(ctx, "frame=" + F(frame) + " kind=pair-error message=\"" + Clean(ex.Message) + "\"");
                        return;
                    }
                    for (int a = 0; a < subjects.Count && !pair; a++)
                    {
                        for (int b = 0; b < subjects.Count && !pair; b++)
                        {
                            if (a == b) continue;
                            try
                            {
                                if (world.CanEnterTransport(subjects[a], subjects[b]))
                                {
                                    _actor = subjects[a];
                                    _target = subjects[b];
                                    pair = true;
                                }
                            }
                            catch { }
                        }
                    }
                }
                if (!pair)
                {
                    if (frame % 30 == 0) Emit(ctx, "frame=" + F(frame) + " kind=wait seen=" + F(subjects.Count) + " enter_pairs=0");
                    return;
                }
                action = _mode == "move" ? PlayerCommandAction.MoveToObject : PlayerCommandAction.EnterTarget;
                _primaryAction = _mode == "move" ? "move" : "enter";
            }
            _phase = 1;
            _primaryFrame = frame;
            LogReadback(ctx, frame, "before-primary");
            string receiptText;
            PlayerCommandReceipt receipt;
            if (action == PlayerCommandAction.EnterTarget)
                receipt = commands.SubmitEnterTarget(_actor, _target);
            else if (action == PlayerCommandAction.MoveToObject)
                receipt = commands.SubmitMoveToObject(_actor, _target);
            else
                receipt = commands.SubmitStop(_actor);
            _primarySequence = receipt.Sequence;
            receiptText = "submit action=" + _primaryAction + " actor=" + U(_actor) + " target=" + U(_target) +
                " scope=frameend frame=" + F(frame) + " sequence=" + U(receipt.Sequence) + " status=" + receipt.Status +
                " detail=" + receipt.Detail + " accepted=" + (receipt.Accepted ? "true" : "false") +
                " tentative=" + (receipt.Tentative ? "true" : "false") + " last_status=" + commands.LastStatus;
            Emit(ctx, "frame=" + F(frame) + " kind=receipt " + receiptText);
            if (!receipt.Accepted)
            {
                Emit(ctx, "frame=" + F(frame) + " kind=giveup reason=primary_refused");
                _phase = 3;
                return;
            }
            return;
        }
        if (_phase == 1)
        {
            // One readback shortly after acceptance, before any terminal outcome,
            // to show the tentative receipt itself is not execution.
            if (frame == _primaryFrame + 1) LogReadback(ctx, frame, "after-receipt");
            // Submit a second allowlisted stock action (Stop) once the primary
            // has resolved or after a bounded wait, to demonstrate a second
            // terminal outcome on the same generic channel.
            if ((_loggedPrimaryOutcome || frame >= _primaryFrame + 20) && !_loggedStopOutcome)
            {
                _phase = 2;
                _stopFrame = frame;
                LogReadback(ctx, frame, "before-stop");
                var stop = commands.SubmitStop(_actor);
                _stopSequence = stop.Sequence;
                Emit(ctx, "frame=" + F(frame) + " kind=receipt submit action=stop actor=" + U(_actor) + " target=0 scope=frameend frame=" +
                    F(frame) + " sequence=" + U(stop.Sequence) + " status=" + stop.Status + " detail=" + stop.Detail +
                    " accepted=" + (stop.Accepted ? "true" : "false") + " tentative=" + (stop.Tentative ? "true" : "false") +
                    " last_status=" + commands.LastStatus);
                if (!stop.Accepted) _phase = 3;
            }
            return;
        }
        if (_phase == 2)
        {
            if (_loggedStopOutcome)
            {
                // One settled readback after the stop terminal; the mission
                // transition itself takes simulation ticks.
                if (frame >= _stopFrame + 2) { LogReadback(ctx, frame, "settled"); _phase = 3; }
            }
            else if (frame >= _stopFrame + 30)
            {
                Emit(ctx, "frame=" + F(frame) + " kind=giveup reason=stop_outcome_timeout stop_seq=" + U(_stopSequence));
                _phase = 3;
            }
        }
    }
}

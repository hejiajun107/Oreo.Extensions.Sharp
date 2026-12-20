using System;
using System.Globalization;
using Oreo.Extensions;

namespace ClientProbeDemo;

/// <summary>
/// Round 59 real-client credit ledger probe. A plain FrameEnd component that:
///
/// - reads the authoritative House.Credits (Host Get of OreoProperty.Money,
///   schema property 82) for the two playing houses every frame;
/// - queues two small AddMoney markers on the human house (registration
///   index 0): +3 at frame 1 and +5 at frame 60;
/// - logs the pre-payment balance, the same-callback re-read (queued money is
///   not overlaid until the safe-point drain), and the next-frame settled
///   balance with the observed delta.
///
/// All lines are ASCII and start with "[CLIENT-PROBE]". No line contains a
/// wall-clock timestamp: the client logger adds that. The component only
/// logs and pays the two fixed markers, so the match remains harmless and
/// completes its bounded run.
/// </summary>
[OreoExtension(Id = "demo.clientprobe.ledger", Version = "1.0.0", Schema = 1)]
[OreoHookBinding(OreoAbi.HookFrameEnd)]
[OreoGlobal(OreoAbi.HookFrameEnd)]
public partial class ClientLedgerProbeComponent : OreoExtensionBase
{
    public const int HumanHouseIndex = 0;
    public const int AiHouseIndex = 1;
    public const long MarkerFrame1 = 1;
    public const int MarkerDelta1 = 3;
    public const long MarkerFrame2 = 60;
    public const int MarkerDelta2 = 5;
    public const int ExpectedTotalDelta = MarkerDelta1 + MarkerDelta2;

    private ExtensionContext? _context;
    private bool _readErrorLogged;
    private bool _payErrorLogged;
    private long _pendingSeq;
    private long _pendingBefore;
    private long _pendingExpected;
    private long _pendingFrame;

    [SaveField]
    public long ObservedFrames;

    [SaveField]
    public long PaidCredits;

    [SaveField]
    public long LastHumanCredits;

    [SaveField]
    public long LastAiCredits;

    [SaveField]
    public long SettledMarkers;

    [SaveField]
    public long ObservedMarkerDelta;

    private static string F(long value) => value.ToString(CultureInfo.InvariantCulture);

    private static void Emit(ExtensionContext context, string text)
    {
        try { context.Log(text); } catch { }
    }

    public override void OnRegister(ExtensionContext context)
    {
        _context = context;
        Emit(context, "[CLIENT-PROBE] register component=demo.clientprobe.ledger markers=frame1:" + F(MarkerFrame1) + "+" + F(MarkerDelta1) + ",frame" + F(MarkerFrame2) + "+" + F(MarkerDelta2) + " human_house=" + F(HumanHouseIndex));
    }

    public override void OnFrame(long frame)
    {
        var context = _context;
        if (context == null) return;

        long humanBefore;
        long ai;
        try
        {
            humanBefore = context.Houses[HumanHouseIndex].Credits;
            ai = context.Houses[AiHouseIndex].Credits;
        }
        catch (Exception ex)
        {
            if (!_readErrorLogged)
            {
                _readErrorLogged = true;
                Emit(context, "[CLIENT-PROBE] error stage=credits-read frame=" + F(frame) + " type=" + ex.GetType().Name + " detail=" + ex.Message.Replace('\r', ' ').Replace('\n', ' '));
            }
            return;
        }

        ObservedFrames++;
        LastHumanCredits = humanBefore;
        LastAiCredits = ai;
        Emit(context, "[CLIENT-PROBE] credits frame=" + F(frame) + " human_house=" + F(HumanHouseIndex) + " human=" + F(humanBefore) + " ai_house=" + F(AiHouseIndex) + " ai=" + F(ai) + " seen=" + F(ObservedFrames) + " paid_total=" + F(PaidCredits));

        // Settle the marker queued in the previous FrameEnd: the safe-point
        // drain has run between the two callbacks.
        if (_pendingSeq != 0)
        {
            var observed = humanBefore - _pendingBefore;
            SettledMarkers++;
            ObservedMarkerDelta += observed;
            Emit(context, "[CLIENT-PROBE] settle seq=" + F(_pendingSeq) + " paid_at_frame=" + F(_pendingFrame) + " observed_frame=" + F(frame) + " house=" + F(HumanHouseIndex) + " before=" + F(_pendingBefore) + " after=" + F(humanBefore) + " delta=" + F(observed) + " expected=" + F(_pendingExpected) + " ok=" + (observed == _pendingExpected ? "true" : "false") + " settled_markers=" + F(SettledMarkers));
            _pendingSeq = 0;
        }

        long amount = 0;
        long seq = 0;
        if (frame == MarkerFrame1) { amount = MarkerDelta1; seq = 1; }
        else if (frame == MarkerFrame2) { amount = MarkerDelta2; seq = 2; }
        if (seq == 0) return;

        try
        {
            var house = context.Houses[HumanHouseIndex];
            house.AddMoney((int)amount);
            // Authoritative same-callback re-read: must still be the pre-drain
            // balance because queued commands are not overlaid on Get.
            var sameCallback = house.Credits;
            PaidCredits += amount;
            _pendingSeq = seq;
            _pendingBefore = humanBefore;
            _pendingExpected = amount;
            _pendingFrame = frame;
            Emit(context, "[CLIENT-PROBE] pay seq=" + F(seq) + " frame=" + F(frame) + " house=" + F(HumanHouseIndex) + " amount=" + F(amount) + " before=" + F(humanBefore) + " same_callback_reread=" + F(sameCallback) + " queued_pending_overlay=" + (sameCallback == humanBefore ? "none" : "unexpected") + " paid_total=" + F(PaidCredits));
        }
        catch (Exception ex)
        {
            if (!_payErrorLogged)
            {
                _payErrorLogged = true;
                Emit(context, "[CLIENT-PROBE] error stage=add-money frame=" + F(frame) + " type=" + ex.GetType().Name + " detail=" + ex.Message.Replace('\r', ' ').Replace('\n', ' '));
            }
        }
    }
}

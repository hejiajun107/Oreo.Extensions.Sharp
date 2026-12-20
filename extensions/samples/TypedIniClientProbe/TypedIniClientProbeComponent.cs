using System;
using System.Globalization;
using Oreo.Extensions;

namespace TypedIniClientProbe;

/// <summary>
/// Round 62 real-client per-value typed INI probe. A plain FrameEnd component
/// (observational only: no credits, host writes, or save fields) that reads the
/// [OreoTypeExtension] RealClientTypeExt for retail MTNK through the real Host
/// IniValue channel every frame:
///
/// - On frames 1, 60, 120 and 180 it logs one structured "[TYPEDINI-PROBE]
///   value" line per typed property with the expected compile-time/retail
///   value and the authoritative actual value from the client rules.
/// - Every frame it re-reads InvalidValueProbeExt (retail Armor=heavy against
///   an int property) and checks that the same deterministic
///   OreoTypeExtensionException continues to be thrown; frames 1, 60, 120 and
///   180 log an "expected-error" line (fail-closed, never a silent default).
/// - It verifies on every frame that the cached RealClientTypeExt reference is
///   stable and logs a final summary at frame 180 with counters and ok flags.
///
/// All lines are ASCII and start with "[TYPEDINI-PROBE]". No timestamps are
/// included (the client logger adds them). Nothing here uses reflection.
/// </summary>
[OreoExtension(Id = "demo.typedini.clientprobe", Version = "1.0.0", Schema = 1)]
[OreoHookBinding(OreoAbi.HookFrameEnd)]
[OreoGlobal(OreoAbi.HookFrameEnd)]
public partial class TypedIniClientProbeComponent : OreoExtensionBase
{
    /// <summary>FNV-1a 64-bit type-name hash of canonical "MTNK" (same as Host TypeNameHash / engine type_name_hash).</summary>
    public const ulong MtnkHash = 0xef1b93af2dc8a34fUL;

    public const long FirstFrame = 1;
    public const long MilestoneFrame1 = 60;
    public const long MilestoneFrame2 = 120;
    public const long SummaryFrame = 180;

    private ExtensionContext? _context;
    private RealClientTypeExt? _firstReal;
    private string? _firstInvalidMessage;
    private long _frames;
    private long _invalidReads;
    private long _valueChecks;
    private long _valueFailures;
    private bool _identityOk = true;
    private bool _invalidOk = true;

    private static string F(long value) => value.ToString(CultureInfo.InvariantCulture);

    private static string Escape(string text)
    {
        return text.Replace('\r', ' ').Replace('\n', ' ').Replace(']', ')');
    }

    private static void Emit(ExtensionContext context, string text)
    {
        try { context.Log(text); } catch { }
    }

    private static bool ShouldLogFrame(long frame)
    {
        return frame == FirstFrame || frame == MilestoneFrame1 || frame == MilestoneFrame2 || frame == SummaryFrame;
    }

    private static string FormatStringArray(string[] values)
    {
        return values.Length == 0 ? "(empty)" : string.Join("|", values);
    }

    private static string FormatIntArray(int[] values)
    {
        if (values.Length == 0) return "(empty)";
        var parts = new string[values.Length];
        for (var i = 0; i < values.Length; i++) parts[i] = F(values[i]);
        return string.Join("|", parts);
    }

    private void Check(ExtensionContext context, long frame, string property, string kind, string expected, string actual, ref bool ok)
    {
        _valueChecks++;
        var passed = string.Equals(expected, actual, StringComparison.Ordinal);
        if (!passed) { ok = false; _valueFailures++; }
        Emit(context, "[TYPEDINI-PROBE] value frame=" + F(frame)
            + " type=RealClientTypeExt property=" + property
            + " kind=" + kind
            + " expected=[" + Escape(expected) + "]"
            + " actual=[" + Escape(actual) + "]"
            + " ok=" + (passed ? "true" : "false"));
    }

    private void LogValues(ExtensionContext context, long frame, RealClientTypeExt cfg)
    {
        var allOk = true;
        Check(context, frame, "AuraRange", "int", "5", F(cfg.AuraRange), ref allOk);
        Check(context, frame, "Strength", "int", "300", F(cfg.Strength), ref allOk);
        Check(context, frame, "Sight", "int", "8", F(cfg.Sight), ref allOk);
        Check(context, frame, "Crusher", "bool", "true", cfg.Crusher ? "true" : "false", ref allOk);
        Check(context, frame, "Accelerates", "bool", "false", cfg.Accelerates ? "true" : "false", ref allOk);
        Check(context, frame, "ImmuneToVeins", "nullable-bool", "true",
            cfg.ImmuneToVeins.HasValue ? (cfg.ImmuneToVeins.Value ? "true" : "false") : "null", ref allOk);
        Check(context, frame, "MovementZone", "enum", "Normal", cfg.MovementZone.ToString(), ref allOk);
        Check(context, frame, "VehicleCategory", "nullable-enum", "AFV",
            cfg.VehicleCategory.HasValue ? cfg.VehicleCategory.Value.ToString() : "null", ref allOk);
        Check(context, frame, "Name", "string", "Grizzly Battle Tank", cfg.Name, ref allOk);
        Check(context, frame, "VeteranAbilities", "flags", "15",
            ((int)cfg.VeteranAbilities).ToString(CultureInfo.InvariantCulture), ref allOk);
        Check(context, frame, "Owners", "string-array", "British|French|Germans|Americans|Alliance", FormatStringArray(cfg.Owners), ref allOk);
        Check(context, frame, "AuraTags", "string-array", "alpha|beta", FormatStringArray(cfg.AuraTags), ref allOk);
        Check(context, frame, "Costs", "int-array", "700", FormatIntArray(cfg.Costs), ref allOk);
        Check(context, frame, "AuraLevels", "int-array", "(empty)", FormatIntArray(cfg.AuraLevels), ref allOk);
        Check(context, frame, "AuraShield", "nullable-int", "null", cfg.AuraShield.HasValue ? F(cfg.AuraShield.Value) : "null", ref allOk);
        Check(context, frame, "TechLevel", "nullable-int", "2", cfg.TechLevel.HasValue ? F(cfg.TechLevel.Value) : "null", ref allOk);
    }

    public override void OnRegister(ExtensionContext context)
    {
        _context = context;
        Emit(context, "[TYPEDINI-PROBE] register component=demo.typedini.clientprobe type=RealClientTypeExt mtnk_hash=0x" + MtnkHash.ToString("x16") + " properties=16 invalid_probe=InvalidValueProbeExt.Armor");
    }

    private void ProbeInvalidValue(ExtensionContext context, long frame, bool logFrame)
    {
        try
        {
            var unexpected = context.TypeExt<InvalidValueProbeExt>(ObjectCategory.Techno, MtnkHash);
            _invalidOk = false;
            _invalidReads++;
            if (logFrame)
            {
                Emit(context, "[TYPEDINI-PROBE] expected-error frame=" + F(frame)
                    + " extension=InvalidValueProbeExt property=Armor key=[Armor] raw=[heavy] reason=[expected an OreoTypeExtensionException] repeat_same=false ok=false");
            }
            return;
        }
        catch (OreoTypeExtensionException ex)
        {
            _invalidReads++;
            var fieldsOk = ex.ExtensionType == typeof(InvalidValueProbeExt)
                && string.Equals(ex.ExtensionId, "TypedIniClientProbe.InvalidValueProbeExt", StringComparison.Ordinal)
                && ex.Category == ObjectCategory.Techno
                && ex.TypeNameHash == MtnkHash
                && string.Equals(ex.Key, "Armor", StringComparison.Ordinal)
                && string.Equals(ex.RawValue, "heavy", StringComparison.Ordinal)
                && string.Equals(ex.Reason, "expected a decimal Int32 (invariant culture)", StringComparison.Ordinal);
            var message = ex.Message;
            if (message.Length == 0 || message.IndexOf('\n') >= 0 || message.IndexOf('\r') >= 0) fieldsOk = false;
            if (_firstInvalidMessage == null)
            {
                _firstInvalidMessage = message;
            }
            else if (!string.Equals(_firstInvalidMessage, message, StringComparison.Ordinal))
            {
                fieldsOk = false;
            }
            if (!fieldsOk) _invalidOk = false;
            if (logFrame)
            {
                Emit(context, "[TYPEDINI-PROBE] expected-error frame=" + F(frame)
                    + " extension=InvalidValueProbeExt property=Armor key=[Armor] raw=[heavy] reason=[expected a decimal Int32 (invariant culture)]"
                    + " repeat_same=" + (fieldsOk ? "true" : "false")
                    + " ok=" + (fieldsOk && _invalidOk ? "true" : "false"));
            }
            return;
        }
        catch (Exception ex)
        {
            _invalidOk = false;
            if (logFrame)
            {
                Emit(context, "[TYPEDINI-PROBE] error stage=invalid-probe frame=" + F(frame)
                    + " detail=[" + Escape(ex.GetType().Name + ": " + ex.Message) + "] ok=false");
            }
        }
    }

    public override void OnFrame(long frame)
    {
        var context = _context;
        if (context == null) return;
        _frames++;
        var logFrame = ShouldLogFrame(frame);
        RealClientTypeExt? cfg = null;
        try
        {
            cfg = context.TypeExt<RealClientTypeExt>(ObjectCategory.Techno, MtnkHash);
            if (_firstReal == null)
            {
                _firstReal = cfg;
            }
            else if (!ReferenceEquals(_firstReal, cfg) || !ReferenceEquals(cfg, context.TypeExt<RealClientTypeExt>(ObjectCategory.Techno, MtnkHash)))
            {
                _identityOk = false;
                Emit(context, "[TYPEDINI-PROBE] error stage=cache-identity frame=" + F(frame) + " detail=[instance changed] ok=false");
            }
        }
        catch (Exception ex)
        {
            Emit(context, "[TYPEDINI-PROBE] error stage=read frame=" + F(frame)
                + " detail=[" + Escape(ex.GetType().Name + ": " + ex.Message) + "] ok=false");
            return;
        }

        ProbeInvalidValue(context, frame, logFrame);

        if (logFrame) LogValues(context, frame, cfg);

        if (frame == SummaryFrame)
        {
            Emit(context, "[TYPEDINI-PROBE] summary frame=" + F(frame)
                + " observed_frames=" + F(_frames)
                + " value_checks=" + F(_valueChecks)
                + " value_failures=" + F(_valueFailures)
                + " cache_identity_ok=" + (_identityOk ? "true" : "false")
                + " invalid_reads=" + F(_invalidReads)
                + " invalid_ok=" + (_invalidOk ? "true" : "false"));
        }
    }
}

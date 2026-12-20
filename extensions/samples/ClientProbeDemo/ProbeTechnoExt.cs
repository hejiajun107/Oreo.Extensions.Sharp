using System;
using System.Globalization;
using Oreo.Extensions;

namespace ClientProbeDemo;

/// <summary>
/// Round 59 automatic per-object state probe. Every live Techno owns one
/// instance created by the generated object-extension relay on the real
/// ObjectCreated/TechnoPut hooks; no component or INI Scripts= entry attaches
/// it. The instance counts its own lifecycle in [SaveField] state and writes
/// deterministic "[CLIENT-PROBE] object ..." lines from inside the callbacks,
/// so the real client log shows the attached stable handle, each object's
/// private counter and its progression. It never queues game actions.
/// </summary>
[OreoObjectExtension(Owner = ObjectCategory.Techno)]
public sealed partial class ProbeTechnoExt
{
    private const long MilestoneEvery = 60;

    [SaveField] public long Counter;
    [SaveField] public long Puts;
    [SaveField] public string Tag = "new";

    private static string F(long value) => value.ToString(CultureInfo.InvariantCulture);

    private static string H(ulong handle) => "0x" + handle.ToString("x16", CultureInfo.InvariantCulture);

    private void Emit(ExtensionContext context, string text)
    {
        try { context.Log(text); } catch { }
    }

    public override void OnTechnoCreated(ExtensionContext context)
    {
        Tag = "created";
        Emit(context, "[CLIENT-PROBE] object event=created handle=" + H(Handle) + " puts=" + F(Puts) + " updates=" + F(Counter) + " tag=" + Tag);
    }

    public override void OnTechnoPut(ExtensionContext context)
    {
        Puts++;
        Tag = "put";
        Emit(context, "[CLIENT-PROBE] object event=put handle=" + H(Handle) + " puts=" + F(Puts) + " updates=" + F(Counter) + " tag=" + Tag);
    }

    public override void OnTechnoUpdate(long frame, ExtensionContext context)
    {
        Counter++;
        if (Counter == 1)
        {
            Emit(context, "[CLIENT-PROBE] object event=first-update handle=" + H(Handle) + " frame=" + F(frame) + " updates=" + F(Counter) + " tag=" + Tag);
        }
        else if (Counter % MilestoneEvery == 0)
        {
            Emit(context, "[CLIENT-PROBE] object event=milestone handle=" + H(Handle) + " frame=" + F(frame) + " updates=" + F(Counter) + " tag=" + Tag);
        }
    }

    public override void OnTechnoRemove(ExtensionContext context)
    {
        Emit(context, "[CLIENT-PROBE] object event=removed handle=" + H(Handle) + " updates=" + F(Counter) + " puts=" + F(Puts) + " tag=" + Tag);
    }

    public override void OnTechnoDestroyed(ExtensionContext context)
    {
        Emit(context, "[CLIENT-PROBE] object event=destroyed handle=" + H(Handle) + " updates=" + F(Counter) + " puts=" + F(Puts) + " tag=" + Tag);
    }
}

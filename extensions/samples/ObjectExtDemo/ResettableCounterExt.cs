using Oreo.Extensions;

namespace ObjectExtDemo;

/// <summary>
/// Opt-in state reset on type conversion: the instance is replaced with a
/// freshly initialized one before OnConvert runs. The OnConvert marker pays
/// 200 + Count, so a preserved non-zero Count would be observable.
/// </summary>
[OreoObjectExtension(Owner = ObjectCategory.Techno, ResetOnConvert = true)]
public sealed partial class ResettableCounterExt
{
    [SaveField] public long Count;

    public override void OnConvert(ulong oldType, ulong newType, ExtensionContext ctx) =>
        ctx.Houses[0].AddMoney(200 + (int)Count);

    public override void OnTechnoUpdate(long frame, ExtensionContext ctx)
    {
        Count++;
        if (Count == 2)
            ctx.Houses[0].AddMoney(7);
    }
}

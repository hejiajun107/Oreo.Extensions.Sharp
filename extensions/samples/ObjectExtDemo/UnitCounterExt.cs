using Oreo.Extensions;

namespace ObjectExtDemo;

/// <summary>
/// Ares/Phobos TechnoExt-style per-object data: every live Techno automatically
/// owns one instance, created on Put and removed on Remove. No component or
/// INI Scripts= entry is needed. Counter, Bonus and Tag are serialized
/// automatically from their [SaveField] declarations.
/// </summary>
[OreoObjectExtension(Owner = ObjectCategory.Techno)]
public sealed partial class UnitCounterExt
{
    [SaveField] public long Counter;
    [SaveField] public long Bonus;
    [SaveField] public string Tag = "new";

    public override void OnTechnoPut(ExtensionContext ctx) => Tag = "put";

    // Default ResetOnConvert=false: Counter/Bonus are preserved across the
    // type change; only the event tag is updated here. The state is written
    // into the OEXT trailer and restored after a snapshot load.
    public override void OnConvert(ulong oldType, ulong newType, ExtensionContext ctx) => Tag = "convert";

    public override void OnOwnerChanged(ulong oldOwner, ulong newOwner, ExtensionContext ctx) =>
        Tag = "owner-" + oldOwner + "-" + newOwner;

    // Credit markers make the per-object state observable from a real-frame
    // engine test: milestone payments depend on Counter, Bonus (mutated by
    // CounterAuditExt) and the persisted Tag string.
    public override void OnTechnoUpdate(long frame, ExtensionContext ctx)
    {
        Counter++;
        if (Counter == 2)
            ctx.Houses[0].AddMoney(10 + (int)Bonus);
        else if (Counter == 4)
            ctx.Houses[0].AddMoney(30 + Tag.Length + (int)Bonus);
        else if (Counter == 5)
            ctx.Houses[0].AddMoney(Tag == "owner-0-1" ? 50 + (int)Bonus : 5 + (int)Bonus);
        else
            ctx.Houses[0].AddMoney(1);
    }

    public override void OnTechnoRemove(ExtensionContext ctx) =>
        ctx.Houses[0].AddMoney(100 + (int)Counter);
}

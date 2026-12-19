using System;
using System.IO;
using Oreo.Extensions;

namespace ScriptsCategoriesDemo;

/// <summary>
/// Round 49 category scripts for the automatic host. They are registered by
/// the generated [OreoScript] registry and mounted only through each type's
/// INI Scripts= list; no BindScript/BindType and no explicit Sync call exist
/// in this demo. Credits are paid to Russian house index 0 as observable
/// lifecycle markers:
///   AnimTracker: attach +1, each OnUpdate +10, OnRemove +100;
///   BulletTracker: attach +2, each OnUpdate +20, OnRemove +200;
///   SwTracker: attach +4, each OnLaunch +4000.
/// </summary>
public abstract class CategoryTracker : OreoScript
{
    public int Updates;
    protected abstract int AttachPay { get; }
    protected abstract int UpdatePay { get; }
    protected abstract int RemovePay { get; }

    public override void OnAttach(ExtensionContext context)
    {
        Updates = 0;
        context.Houses[0].AddMoney(AttachPay);
    }

    public override void OnUpdate(long frame, ExtensionContext context)
    {
        Updates += 1;
        context.Houses[0].AddMoney(UpdatePay);
    }

    public override void OnRemove(ExtensionContext context)
    {
        context.Houses[0].AddMoney(RemovePay);
    }

    public override void WriteState(BinaryWriter writer)
    {
        writer.Write(Updates);
    }

    public override void ReadState(BinaryReader reader)
    {
        Updates = reader.ReadInt32();
    }
}

[OreoScript("AnimTracker")]
public sealed class AnimTracker : CategoryTracker
{
    public const string Id = "AnimTracker";
    public override string ScriptId => Id;
    protected override int AttachPay => 1;
    protected override int UpdatePay => 10;
    protected override int RemovePay => 100;
}

[OreoScript("BulletTracker")]
public sealed class BulletTracker : CategoryTracker
{
    public const string Id = "BulletTracker";
    public override string ScriptId => Id;
    protected override int AttachPay => 2;
    protected override int UpdatePay => 20;
    protected override int RemovePay => 200;
}

[OreoScript("SwTracker")]
public sealed class SwTracker : OreoScript
{
    public const string Id = "SwTracker";
    public override string ScriptId => Id;
    public int Launches;

    public override void OnAttach(ExtensionContext context)
    {
        Launches = 0;
        context.Houses[0].AddMoney(4);
    }

    public override void OnLaunch(ulong house, ulong superType, ulong cell, ExtensionContext context)
    {
        Launches += 1;
        context.Houses[0].AddMoney(4000);
    }

    public override void WriteState(BinaryWriter writer)
    {
        writer.Write(Launches);
    }

    public override void ReadState(BinaryReader reader)
    {
        Launches = reader.ReadInt32();
    }

}

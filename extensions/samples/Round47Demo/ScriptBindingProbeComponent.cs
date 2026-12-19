using System;
using System.IO;
using Oreo.Extensions;

namespace Round47Demo;

/// <summary>Concrete INI-referenceable scripts registered by the source generator via [OreoScript].</summary>
public abstract class ProbeScript : OreoScript
{
    public int Updates;
    protected abstract int AttachPay { get; }
    protected abstract int UpdatePay { get; }
    protected abstract int RemovePay { get; }

    public override void OnAttach(ExtensionContext context)
    {
        Updates = 0;
        // Russian house registration index 0; queued AddMoney during the hook.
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

[OreoScript("Alpha")]
public sealed class AlphaScript : ProbeScript
{
    public const string Id = "Alpha";
    public override string ScriptId => Id;
    protected override int AttachPay => 1;
    protected override int UpdatePay => 10;
    protected override int RemovePay => 100;
}

[OreoScript("Beta")]
public sealed class BetaScript : ProbeScript
{
    public const string Id = "Beta";
    public override string ScriptId => Id;
    protected override int AttachPay => 2;
    protected override int UpdatePay => 20;
    protected override int RemovePay => 200;
}

[OreoScript("Gamma")]
public sealed class GammaScript : ProbeScript
{
    public const string Id = "Gamma";
    public override string ScriptId => Id;
    protected override int AttachPay => 4;
    protected override int UpdatePay => 40;
    protected override int RemovePay => 400;
}

/// <summary>
/// Round 47 DP-style Scripts= probe: no BindType/BindScript and no hardcoded
/// type names. Every OnTechnoUpdate reads the tank's TypeNameHash and calls
/// ScriptManager.SyncFromRules, which reads that type's INI Scripts= list
/// through the Host catalog and mounts generated [OreoScript] factories:
///   MTNK -> Alpha, Beta      (multiple scripts on one object)
///   HTNK -> Alpha, Gamma     (Alpha reused across types; conversion reconciles)
///   APOC -> Alpha,Alpha,Missing (duplicate + unknown are Faulted, Alpha once)
/// Scripts pay Russian credits on attach/update/remove so the Rust test can
/// observe membership, reconciliation, removal and save/restore.
/// </summary>
[OreoExtension(Id = "demo.round47.scripts", Version = "1.0.0", Schema = 1)]
[OreoHookBinding(OreoAbi.HookTechnoUpdate, OreoAbi.HookTechnoRemove)]
[OreoGlobal(OreoAbi.HookTechnoUpdate, OreoAbi.HookTechnoRemove)]
public partial class ScriptBindingProbeComponent : OreoExtensionBase
{
    private ExtensionContext? _context;
    private readonly ScriptManager _scripts = new();

    public override void OnRegister(ExtensionContext context)
    {
        _context = context;
    }

    public override void OnTechnoUpdate(ref TechnoUpdateCall call)
    {
        var context = _context;
        if (context == null) return;
        var typeHash = context.Techno(call.Subject).TypeNameHash;
        _scripts.SyncFromRules(call.Subject, typeHash, context);
        _scripts.ObserveType(call.Subject, typeHash, context);
        _scripts.Update(call.Subject, context.Frame, context);
    }

    public override void OnTechnoRemove(ref TechnoRemoveCall call)
    {
        var context = _context;
        if (context == null) return;
        _scripts.RemoveAll(call.Subject, context);
    }

    public override void OnSaveState(BinaryWriter writer)
    {
        _scripts.WriteState(writer);
    }

    public override void OnLoadState(BinaryReader reader)
    {
        _scripts.ReadState(reader);
    }
}

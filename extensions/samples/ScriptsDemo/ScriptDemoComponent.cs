using System;
using System.IO;
using Oreo.Extensions;

namespace ScriptsDemo;

/// <summary>
/// Vertical-slice counter script: on its 3rd update it adds 10 credits to
/// house 0. Both the update count and the script state survive save/load.
/// </summary>
[OreoScript("demo.script.counter")]
public sealed class CounterScript : OreoScript
{
    public const string Id = "demo.script.counter";

    public long Updates;

    public override string ScriptId => Id;

    public override void OnUpdate(long frame, ExtensionContext context)
    {
        Updates += 1;
        if (Updates == 3)
            context.TryAction(OreoAction.AddMoney, 0x0000_8000_0000_0000L, 10, out _);
    }

    public override void OnRemove(ExtensionContext context)
    {
        // Remove lifecycle probe: detaching a destroyed object's script pays 5.
        context.TryAction(OreoAction.AddMoney, 0x0000_8000_0000_0000L, 5, out _);
    }

    public override void OnConvert(ulong oldType, ulong newType, ExtensionContext context)
    {
        // Convert lifecycle probe: a converted object's instance pays 4.
        context.TryAction(OreoAction.AddMoney, 0x0000_8000_0000_0000L, 4, out _);
    }

    public override void OnOwnerChanged(ulong oldOwner, ulong newOwner, ExtensionContext context)
    {
        // Owner-change lifecycle probe: pay 6 to the new owner.
        context.TryAction(OreoAction.AddMoney, newOwner, 6, out _);
    }

    public override void WriteState(BinaryWriter writer) => writer.Write(Updates);

    public override void ReadState(BinaryReader reader) => Updates = reader.ReadInt64();
}

/// <summary>
/// Fault-isolation probe: throws once on update. ScriptManager must catch it,
/// disable only this instance and keep CounterScript (and the process) running.
/// </summary>
[OreoScript("demo.script.faulty")]
public sealed class FaultyScript : OreoScript
{
    public const string Id = "demo.script.faulty";

    private bool _threw;

    public override string ScriptId => Id;

    public override void OnUpdate(long frame, ExtensionContext context)
    {
        if (!_threw)
        {
            _threw = true;
            throw new InvalidOperationException("demo faulty script");
        }
    }

    public override void WriteState(BinaryWriter writer) => writer.Write(_threw);

    public override void ReadState(BinaryReader reader) => _threw = reader.ReadBoolean();
}

/// <summary>
/// SuperWeapon instance script keyed by (house, super weapon type, generation):
/// each launch increments the instance launch count and pays 7 × Launches
/// credits to house 1. The first launch pays 7; a re-used instance's second
/// launch pays 14, so a fresh generation keyed to its own instance is
/// observable as another first launch (7) instead of a second launch (14).
/// </summary>
[OreoScript("demo.script.superweapon")]
public sealed class SuperWeaponScript : OreoScript
{
    public const string Id = "demo.script.superweapon";

    public long Launches;

    public override string ScriptId => Id;

    public override void OnLaunch(ulong house, ulong superType, ulong cell, ExtensionContext context)
    {
        Launches += 1;
        context.TryAction(OreoAction.AddMoney, 0x0000_8000_0000_0001L, 7 * Launches, out _);
    }

    public override void WriteState(BinaryWriter writer) => writer.Write(Launches);

    public override void ReadState(BinaryReader reader) => Launches = reader.ReadInt64();
}

/// <summary>
/// MVP instance-script host: auto-attaches a <see cref="CounterScript"/> to
/// each Techno on its update, routes Update to the instances and persists the
/// instance registry through the generated save/load boundary
/// (<see cref="OnSaveState"/>/<see cref="OnLoadState"/>), never per update.
/// </summary>
[OreoExtension(Id = "demo.script.demo", Version = "1.1.0", Schema = 1)]
[OreoHookBinding(
    OreoAbi.HookTechnoUpdate,
    OreoAbi.HookObjectDestroyed,
    OreoAbi.HookSuperWeaponLaunch)]
[OreoGlobal(OreoAbi.HookTechnoUpdate)]
public partial class ScriptDemoComponent : OreoExtensionBase
{
    private ExtensionContext? _context;
    private readonly ScriptManager _scripts = new();

    [SaveField]
    public long Attached;

    [SaveField]
    public long FaultyAttached;

    [SaveField]
    public long ScriptFaults;

    public override void OnRegister(ExtensionContext context)
    {
        _context = context;
        _scripts.BindScript(CounterScript.Id, () => new CounterScript());
        _scripts.BindScript(FaultyScript.Id, () => new FaultyScript());
        _scripts.BindScript(SuperWeaponScript.Id, () => new SuperWeaponScript());
    }

    public override void OnSaveState(BinaryWriter writer)
    {
        _scripts.WriteState(writer);
    }

    public override void OnLoadState(BinaryReader reader)
    {
        _scripts.ReadState(reader, _context);
    }

    public override void OnTechnoUpdate(ref TechnoUpdateCall call)
    {
        var context = _context;
        if (context == null) return;
        if (_scripts.Find<CounterScript>(call.Subject) == null)
        {
            if (_scripts.Attach(call.Subject, new CounterScript(), context))
                Attached += 1;
        }
        if (FaultyAttached == 0)
        {
            if (_scripts.Attach(call.Subject, new FaultyScript(), context))
                Attached += 1;
            FaultyAttached = 1;
        }
        _scripts.Update(call.Subject, context.Frame, context);
        if (context.TryGetProperty(call.Subject, OreoProperty.Type, out var type))
            _scripts.ObserveType(call.Subject, (ulong)type, context);
        if (context.TryGetProperty(call.Subject, OreoProperty.Owner, out var owner))
            _scripts.ObserveOwner(call.Subject, (ulong)owner, context);
        ScriptFaults = _scripts.Faulted;
    }

    public override void OnObjectDestroyed(ref ObjectDestroyedCall call)
    {
        var context = _context;
        if (context == null) return;
        if (_scripts.RemoveAll(call.Subject, context) > 0)
            ScriptFaults = _scripts.Faulted;
    }

    public override void OnSuperWeaponLaunch(ref SuperWeaponLaunchCall call)
    {
        var context = _context;
        if (context == null) return;
        // Instance-script identity for a SuperWeapon slot:
        // (generation << 48) | (house_index & 0xFFFF) << 32 | super_type.
        // A re-grant after revocation increments the generation, so the new
        // instance gets fresh script state instead of colliding with the old.
        var handle = (call.Generation << 48)
            | ((call.House & 0xFFFFUL) << 32)
            | (call.SuperType & 0xFFFF_FFFFUL);
        if (_scripts.Find<SuperWeaponScript>(handle) == null)
        {
            if (_scripts.Attach(handle, new SuperWeaponScript(), context))
                Attached += 1;
        }
        _scripts.Launch(handle, call.House, call.SuperType, call.Cell, context);
        ScriptFaults = _scripts.Faulted;
    }
}

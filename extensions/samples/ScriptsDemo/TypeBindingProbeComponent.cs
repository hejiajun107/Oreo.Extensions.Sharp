using System;
using System.IO;
using Oreo.Extensions;

namespace ScriptsDemo;

/// <summary>
/// D18 L2 probe: declares an engine-level type filter for "GRIZ" with
/// [OreoTypeBinding]. The engine supplies the subject's interned type-name
/// FNV-1a hash in OreoHookCall.Reserved0 and the generated dispatch skips
/// this component for non-GRIZ subjects, so MTNK/HTNK never reach the
/// component and no TypeNameHash Get or SDK type scan is needed. The owner
/// check remains to preserve the Russian-only probe semantics. The manager
/// state is persisted at the component save boundary and restored through
/// the script factory on a fresh runtime.
/// </summary>
[OreoExtension(Id = "demo.type.binding", Version = "1.1.0", Schema = 1)]
[OreoHookBinding(OreoAbi.HookTechnoUpdate)]
[OreoTypeBinding(OreoAbi.HookTechnoUpdate, "GRIZ")]
public partial class TypeBindingProbeComponent : OreoExtensionBase
{
    private ExtensionContext? _context;
    private ScriptManager? _scripts;

    [SaveField]
    public long BoundAttachments;

    [SaveField]
    public long BoundUpdates;

    public override void OnRegister(ExtensionContext context)
    {
        _context = context;
        var scripts = new ScriptManager();
        scripts.BindScript(TypeBoundScript.Id, () => new TypeBoundScript());
        _scripts = scripts;
    }

    public override void OnSaveState(BinaryWriter writer)
    {
        _scripts?.WriteState(writer);
    }

    public override void OnLoadState(BinaryReader reader)
    {
        _scripts?.ReadState(reader, _context);
    }

    public override void OnTechnoUpdate(ref TechnoUpdateCall call)
    {
        var context = _context;
        var scripts = _scripts;
        if (context == null || scripts == null) return;
        if (!context.TryGetProperty(call.Subject, OreoProperty.Owner, out var owner)
            || owner != 140737488355328L)
            return;
        if (scripts.Find<TypeBoundScript>(call.Subject) == null)
        {
            if (scripts.Attach(call.Subject, new TypeBoundScript(), context))
                BoundAttachments += 1;
        }
        BoundUpdates += scripts.Update(call.Subject, context.Frame, context);
    }
}

/// <summary>Type-bound instance script: pays 11 once on first update.</summary>
[OreoScript("type-bound.griz")]
public sealed class TypeBoundScript : OreoScript
{
    public const string Id = "type-bound.griz";

    private long _updates;

    public override string ScriptId => Id;

    public override void OnUpdate(long frame, ExtensionContext context)
    {
        _updates += 1;
        if (_updates == 1)
            context.TryAction(OreoAction.AddMoney, 0x0000_8000_0000_0001L, 11, out _);
    }

    public override void OnRemove(ExtensionContext context)
    {
        context.TryAction(OreoAction.AddMoney, 0x0000_8000_0000_0001L, 2, out _);
    }

    public override void WriteState(BinaryWriter writer) => writer.Write(_updates);

    public override void ReadState(BinaryReader reader) => _updates = reader.ReadInt64();
}

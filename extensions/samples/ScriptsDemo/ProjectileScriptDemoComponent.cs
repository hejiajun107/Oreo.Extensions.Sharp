using System;
using System.IO;
using Oreo.Extensions;

namespace ScriptsDemo;

/// <summary>
/// Projectile/Bullet instance script: counts ProjectileFrame visits and pays
/// 3 credits to house 1 on its first frame.
/// </summary>
[OreoScript("demo.script.projectile")]
public sealed class ProjectileScript : OreoScript
{
    public const string Id = "demo.script.projectile";

    public long Frames;

    public override string ScriptId => Id;

    public override void OnUpdate(long frame, ExtensionContext context)
    {
        Frames += 1;
        if (Frames == 1)
            context.TryAction(OreoAction.AddMoney, 0x0000_8000_0000_0001L, 3, out _);
    }

    public override void OnRemove(ExtensionContext context)
    {
        // Projectile destroy cleanup probe: detaching a detonated bullet's
        // script pays 2 credits.
        context.TryAction(OreoAction.AddMoney, 0x0000_8000_0000_0001L, 2, out _);
    }

    public override void WriteState(BinaryWriter writer) => writer.Write(Frames);

    public override void ReadState(BinaryReader reader) => Frames = reader.ReadInt64();
}

/// <summary>
/// MVP projectile instance host: auto-attaches a ProjectileScript to each
/// bullet handle seen on ProjectileFrame and persists its registry through the
/// generated save/load boundary, never in the per-bullet update path.
/// </summary>
[OreoExtension(Id = "demo.script.projectile", Version = "1.1.0", Schema = 1)]
[OreoHookBinding(OreoAbi.HookProjectileFrame, OreoAbi.HookBulletDetonate, OreoAbi.HookObjectDestroyed)]
public partial class ProjectileScriptDemoComponent : OreoExtensionBase
{
    private ExtensionContext? _context;
    private readonly ScriptManager _scripts = new();

    [SaveField]
    public long Attached;

    public override void OnRegister(ExtensionContext context)
    {
        _context = context;
        _scripts.BindScript(ProjectileScript.Id, () => new ProjectileScript());
    }

    public override void OnSaveState(BinaryWriter writer)
    {
        _scripts.WriteState(writer);
    }

    public override void OnLoadState(BinaryReader reader)
    {
        _scripts.ReadState(reader, _context);
    }

    public override void OnProjectileFrame(ref ProjectileFrameCall call)
    {
        var context = _context;
        if (context == null) return;
        if (_scripts.Find<ProjectileScript>(call.Subject) == null)
        {
            if (_scripts.Attach(call.Subject, new ProjectileScript(), context))
                Attached += 1;
        }
        _scripts.Update(call.Subject, context.Frame, context);
    }

    public override void OnBulletDetonate(ref BulletDetonateCall call)
    {
        var context = _context;
        if (context == null) return;
        _scripts.RemoveAll(call.Subject, context);
    }

    public override void OnObjectDestroyed(ref ObjectDestroyedCall call)
    {
        var context = _context;
        if (context == null) return;
        // Non-detonation bullet removal (expiry/direct UnInit) delivers
        // ObjectDestroyed too; RemoveAll is a no-op if BulletDetonate already
        // cleaned the script, so OnRemove pays once either way.
        _scripts.RemoveAll(call.Subject, context);
    }
}

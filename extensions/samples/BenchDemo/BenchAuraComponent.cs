using System.Collections.Generic;
using Oreo.Extensions;

namespace BenchDemo;

/// <summary>
/// Cross-backend benchmark workload, global-frame style: record every created
/// object with HookObjectCreated, then on each FrameEnd loop the known handles
/// and read Health, Owner, Cell and Type, fold them through 16 rounds of
/// arithmetic into a checksum, then create/replace a 1-frame FirepowerMultiplier
/// modifier with source=subject and group=1. Binding only Hooks 1 and 4 keeps
/// the parallel object-turn path enabled (capability mask bits 1 + 4).
/// </summary>
[OreoExtension(Id = "demo.bench.aura", Version = "1.0.0", Schema = 1)]
[OreoHookBinding(OreoAbi.HookFrameEnd, OreoAbi.HookObjectCreated)]
public partial class BenchAuraComponent : OreoExtensionBase
{
    private ExtensionContext? _context;
    private readonly List<ulong> _handles = new();

    [SaveField]
    public long Checksum;

    public override void OnRegister(ExtensionContext context)
    {
        _context = context;
    }

    public override void OnObjectCreated(ref ObjectCreatedCall call)
    {
        _handles.Add(call.Subject);
    }

    public override void OnFrame(long frame)
    {
        var context = _context;
        if (context == null) return;
        var acc = Checksum;
        for (var n = 0; n < _handles.Count; n++)
        {
            var subject = _handles[n];
            if (!context.TryGetProperty(subject, OreoProperty.Health, out var health)) continue;
            if (!context.TryGetProperty(subject, OreoProperty.Owner, out var owner)) continue;
            if (!context.TryGetProperty(subject, OreoProperty.Cell, out var cell)) continue;
            if (!context.TryGetProperty(subject, OreoProperty.Type, out var type)) continue;
            for (var i = 0; i < 4; i++)
                acc = unchecked(acc * 31 + health + owner + cell + type + i);
            context.TryModify(subject, 39, 0, 256, 1, subject, 1, out _);
        }
        Checksum = acc;
    }
}

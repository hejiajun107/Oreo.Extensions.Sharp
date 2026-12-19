using System;
using System.Collections.Generic;
using Oreo.Extensions;

namespace BenchDemo;

/// <summary>
/// Cross-backend benchmark workload, global-frame style: record every created
/// object with HookObjectCreated, then on each FrameEnd loop the known handles
/// and read Health, Owner, Cell and Type through the typed Techno facade, fold
/// those values through 4 rounds of arithmetic into a checksum, then
/// create/replace a 1-frame FirepowerMultiplier modifier with source=subject
/// and group=1. Binding only Hooks 1 and 4 keeps the parallel object-turn path
/// enabled (capability mask bits 1 + 4). A handle the host can no longer read
/// (or a modifier it refuses) is skipped as before.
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
            Techno tank;
            int health;
            int owner;
            MapCell cell;
            long type;
            try
            {
                tank = context.Techno(subject);
                health = tank.Health;
                owner = tank.Owner.Index;
                cell = tank.Cell;
                type = tank.TypeReference.Value;
            }
            catch (InvalidOperationException)
            {
                // The typed facade throws on a rejected host read; keep the
                // benchmark's skip of unreadable handles.
                continue;
            }
            for (var i = 0; i < 4; i++)
                acc = unchecked(acc * 31 + health + owner + cell.X + cell.Y + type + i);
            try
            {
                tank.Modify(ModifierStat.FirepowerMultiplier, ModifierOp.Add, 256,
                    frames: 1, group: 1, source: tank);
            }
            catch (InvalidOperationException)
            {
                // Preserve the previous behaviour of ignoring a refused modifier.
            }
        }
        Checksum = acc;
    }
}

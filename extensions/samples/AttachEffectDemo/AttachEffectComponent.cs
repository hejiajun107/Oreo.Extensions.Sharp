using System;
using Oreo.Extensions;

namespace AttachEffectDemo;

/// <summary>
/// RFC 0001 acceptance tracer (first iteration): an extension-owned, per-object
/// timed effect built only from existing public SDK primitives.
///
/// It is deliberately small and experimental: it proves that generic damage
/// notification, per-object persistent state, typed stat modifiers and an
/// attached animation can already be composed from C# without an
/// AttachEffect-specific engine API. It is NOT yet the full Kratos feature:
/// configuration is still constant in code, only one effect instance is
/// tracked, and a few generic primitives listed in docs/attach-effect-tracer.md
/// remain to be added before this can be called complete.
/// </summary>
[OreoObjectExtension(Owner = ObjectCategory.Techno, Id = "demo.attacheffect.tracer.state")]
public sealed partial class AttachEffectState : OreoObjectExtension
{
    [SaveField] public int RemainingFrames;
    [SaveField] public int Stacks;
    [SaveField] public int PendingAttach;
    [SaveField] public int TotalAttached;
}

[OreoExtension(Id = "demo.attacheffect.tracer", Version = "1.0.0", Schema = 1)]
[OreoHookBinding(OreoAbi.HookTechnoUpdate, OreoAbi.HookTechnoReceiveDamage)]
[OreoGlobal]
public partial class AttachEffectTracerComponent : OreoExtensionBase
{
    private const int EffectFrames = 300;
    private const long FirepowerOneAndHalf = 98_304; // 1.5 in 16.16 fixed point

    private ExtensionContext? _context;

    public override void OnRegister(ExtensionContext context)
    {
        _context = context;
        context.Log("[AE-TRACER] registered: timed firepower effect tracer (300 frames, no INI yet)");
    }

    /// <summary>
    /// Decision hook: observe an actual damaging hit and mark the per-object
    /// state for attach at the next update. The host's real damage pipeline
    /// continues to own the damage itself; this tracer does not cancel it.
    /// </summary>
    public override void OnTechnoReceiveDamage(ref TechnoReceiveDamageCall call)
    {
        var context = _context;
        if (context == null || call.Subject == 0 || call.Damage <= 0) return;
        try
        {
            var state = context.Techno(call.Subject).Ext<AttachEffectState>();
            if (state.RemainingFrames > 0) return;
            state.RemainingFrames = EffectFrames;
            state.Stacks = 1;
            state.PendingAttach = 1;
            state.TotalAttached += 1;
        }
        catch (InvalidOperationException)
        {
            // Host refused the transient subject (e.g. already gone); ignore.
        }
    }

    /// <summary>
    /// Deterministic per-object update: apply queued modifiers once and tick
    /// the extension-owned duration.
    /// </summary>
    public override void OnTechnoUpdate(ref TechnoUpdateCall call)
    {
        var context = _context;
        if (context == null || call.Subject == 0) return;
        try
        {
            var tank = context.Techno(call.Subject);
            var state = tank.Ext<AttachEffectState>();
            if (state.PendingAttach != 0)
            {
                state.PendingAttach = 0;
                // Generic stat modifier for the declared duration. Attaching an
                // animation is another existing generic action.
                tank.Modify(ModifierStat.FirepowerMultiplier, ModifierOp.Multiply,
                    FirepowerOneAndHalf, frames: EffectFrames, group: 0x41, source: tank);
                tank.AttachAnimation(AnimType.FromIndex(0));
                context.Log("[AE-TRACER] attach subject=0x" + call.Subject.ToString("x16")
                    + " frames=" + EffectFrames.ToString(System.Globalization.CultureInfo.InvariantCulture));
            }

            if (state.RemainingFrames <= 0) return;
            state.RemainingFrames -= 1;
            if (state.RemainingFrames == 0)
            {
                // The timed modifier expires in the engine. A generic
                // DetachAnim/owned-animation handle and observed modifier expiry
                // are the remaining presentation/feedback gaps for full parity.
                context.Log("[AE-TRACER] expire subject=0x" + call.Subject.ToString("x16"));
                state.Stacks = 0;
            }
        }
        catch (InvalidOperationException)
        {
            // Vanished object or refused typed operation: do not mutate state.
        }
    }
}

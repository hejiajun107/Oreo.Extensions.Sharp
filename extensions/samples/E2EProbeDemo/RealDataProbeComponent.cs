using System;
using Oreo.Extensions;

namespace E2EProbeDemo;

/// <summary>
/// Round 50 real-retail E2E probe, driven by the core headless harness on a
/// real Full-Win64 map (2peaks.map, real rules/art/MIX). It proves both global
/// FrameEnd and per-object HookTechnoUpdate execute on real units:
///   - OnFrame: pays 1 credit to real house index 1 (Neutral) every frame;
///   - OnTechnoUpdate: on the first real techno subject it reads typed
///     Owner/Health/Cell/TypeNameHash, records them in [SaveField] state, and
///     pays a one-time +1000 marker to house index 1.
/// Thus the Neutral house delta is ticks + 1000 once both hooks ran; the
/// component state and credits enter the engine state hash, and NativeAOT /
/// CoreCLR must produce the same hash, extension state bytes and credits.
/// </summary>
[OreoExtension(Id = "e2e.realdata.probe", Version = "1.0.0", Schema = 1)]
[OreoHookBinding(OreoAbi.HookTechnoUpdate, OreoAbi.HookFrameEnd)]
[OreoGlobal(OreoAbi.HookTechnoUpdate, OreoAbi.HookFrameEnd)]
public partial class RealDataProbeComponent : OreoExtensionBase
{
    private ExtensionContext? _context;

    [SaveField]
    public long Frames;

    [SaveField]
    public long TechnoSeen;

    [SaveField]
    public long FirstSubject;

    [SaveField]
    public long FirstHealth;

    [SaveField]
    public long FirstOwnerIndex;

    [SaveField]
    public long FirstCellX;

    [SaveField]
    public long FirstCellY;

    [SaveField]
    public long FirstTypeHash;

    public override void OnRegister(ExtensionContext context)
    {
        _context = context;
    }

    public override void OnFrame(long frame)
    {
        var context = _context;
        if (context == null) return;
        Frames += 1;
        context.Houses[1].AddMoney(1);
    }

    public override void OnTechnoUpdate(ref TechnoUpdateCall call)
    {
        var context = _context;
        if (context == null || TechnoSeen != 0) return;
        var tank = context.Techno(call.Subject);
        var owner = tank.Owner;
        var cell = tank.Cell;
        TechnoSeen = 1;
        FirstSubject = unchecked((long)call.Subject);
        FirstHealth = tank.Health;
        FirstOwnerIndex = owner.Index;
        FirstCellX = cell.X;
        FirstCellY = cell.Y;
        FirstTypeHash = unchecked((long)tank.TypeNameHash);
        context.Houses[1].AddMoney(1000);
    }
}

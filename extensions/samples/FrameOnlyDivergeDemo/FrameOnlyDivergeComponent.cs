using System;
using Oreo.Extensions;

namespace FrameOnlyDivergeDemo;

/// <summary>
/// Round 69 test-only native checksum probe. It binds only FrameEnd and owns
/// one [SaveField]. The normal path increments it by one; when the process
/// environment carries OREO_R69_DIVERGE=1, FrameEnd also adds 1024.
///
/// The environment is read only in OnFrame, never during construction or
/// state serialization. Both processes therefore initialize and serialize
/// Frames = 0 identically at startup. The first FrameEnd runs after frame 0's
/// live checksum, so a host without the variable and a guest with it have the
/// same frame-0 checksum and different native state at frame 1's checksum.
/// </summary>
[OreoExtension(Id = "demo.frame.only.diverge", Version = "1.0.0", Schema = 1)]
[OreoHookBinding(OreoAbi.HookFrameEnd)]
public partial class FrameOnlyDivergeComponent : OreoExtensionBase
{
    [SaveField]
    public long Frames;

    public override void OnFrame(long frame)
    {
        Frames += 1;
        if (Environment.GetEnvironmentVariable("OREO_R69_DIVERGE") == "1")
            Frames += 1024;
    }
}

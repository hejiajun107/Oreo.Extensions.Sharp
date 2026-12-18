using Oreo.Extensions;

namespace FrameOnlyDemo;

/// <summary>
/// Capability-mask probe: binds only FrameEnd, so the engine must keep the
/// parallel object/projectile paths and skip per-object update wrappers.
/// </summary>
[OreoExtension(Id = "demo.frame.only", Version = "1.0.0", Schema = 1)]
[OreoHookBinding(OreoAbi.HookFrameEnd)]
public partial class FrameOnlyComponent : OreoExtensionBase
{
    [SaveField]
    public long Frames;

    public override void OnFrame(long frame)
    {
        Frames += 1;
    }
}

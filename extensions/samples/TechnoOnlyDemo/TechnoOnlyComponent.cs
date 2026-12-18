using Oreo.Extensions;

namespace TechnoOnlyDemo;

/// <summary>
/// Performance-gating probe: binds only TechnoUpdate, so the engine must use
/// the serial object turn (parallel path disabled) while doing minimal work.
/// </summary>
[OreoExtension(Id = "demo.techno.only", Version = "1.0.0", Schema = 1)]
[OreoHookBinding(OreoAbi.HookTechnoUpdate)]
[OreoGlobal(OreoAbi.HookTechnoUpdate)]
public partial class TechnoOnlyComponent : OreoExtensionBase
{
    [SaveField]
    public long Updates;

    public override void OnTechnoUpdate(ref TechnoUpdateCall call)
    {
        Updates += 1;
    }
}

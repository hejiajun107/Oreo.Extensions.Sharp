using Oreo.Extensions;

namespace TypeOnlyDemo;

/// <summary>
/// Runtime-level type-filter probe: the only component in its pack, bound to
/// Hook 6 with a GRIZ type binding. The generated optional
/// `oreo_ext_accepts_subject` export lets the engine skip this whole runtime
/// for non-GRIZ Techno subjects before `oreo_ext_dispatch` is entered. Each
/// accepted update pays the American house 1 credit, so the test observes
/// both the runtime-dispatch counter and the resulting credits.
/// </summary>
[OreoExtension(Id = "demo.type.only", Version = "1.0.0", Schema = 1)]
[OreoHookBinding(OreoAbi.HookTechnoUpdate)]
[OreoTypeBinding(OreoAbi.HookTechnoUpdate, "GRIZ")]
public partial class TypeOnlyProbeComponent : OreoExtensionBase
{
    private ExtensionContext? _context;

    [SaveField]
    public long Calls;

    public override void OnRegister(ExtensionContext context)
    {
        _context = context;
    }

    public override void OnTechnoUpdate(ref TechnoUpdateCall call)
    {
        Calls += 1;
        _context?.TryAction(OreoAction.AddMoney, 0x0000_8000_0000_0001L, 1, out _);
    }
}

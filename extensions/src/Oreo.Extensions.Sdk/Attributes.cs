using System;

namespace Oreo.Extensions;

[AttributeUsage(AttributeTargets.Class, AllowMultiple = false, Inherited = false)]
public sealed class OreoExtensionAttribute : Attribute
{
    public string Id { get; set; } = "";
    public string Version { get; set; } = "1.0.0";
    public int Schema { get; set; } = 1;
}

[AttributeUsage(AttributeTargets.Field, AllowMultiple = false, Inherited = false)]
public sealed class SaveFieldAttribute : Attribute
{
}

/// <summary>
/// Restricts dispatch to the listed hook IDs. Hook IDs use the constants on
/// <c>OreoAbi</c>. For type-filterable subject hooks (6..=11) this is only the
/// hook subscription; the component must also state its subject scope with an
/// explicit <see cref="OreoGlobalAttribute"/> or <see cref="OreoTypeBindingAttribute"/>.
/// </summary>
[AttributeUsage(AttributeTargets.Class, AllowMultiple = false, Inherited = false)]
public sealed class OreoHookBindingAttribute : Attribute
{
    public uint[] Hooks { get; }

    public OreoHookBindingAttribute(params uint[] hooks)
    {
        Hooks = hooks;
    }
}

/// <summary>
/// Explicitly declares that this component handles every subject type on the
/// listed type-filterable hook(s) (or every hook when called with no
/// arguments). This mirrors DP's explicit "global" script scope: subject hooks
/// 6..=11 never default to accept-all when the declaration is omitted; a
/// component that binds such a hook must declare either <c>OreoGlobal</c> or
/// one or more <see cref="OreoTypeBindingAttribute"/>s for it.
/// </summary>
[AttributeUsage(AttributeTargets.Class, AllowMultiple = true, Inherited = false)]
public sealed class OreoGlobalAttribute : Attribute
{
    public uint[] Hooks { get; }

    public OreoGlobalAttribute(params uint[] hooks)
    {
        Hooks = hooks;
    }
}

/// <summary>
/// Engine-assisted type filter: the generated runtime dispatches this
/// component for <paramref name="hookId"/> only when the engine-supplied
/// subject type-name hash matches <paramref name="typeName"/>. The engine
/// fills the hash into <c>OreoHookCall.Reserved0</c> for Techno/Anim/Bullet
/// hooks 6..=11. A component that binds one of those hooks without either an
/// <see cref="OreoGlobalAttribute"/> or an <see cref="OreoTypeBindingAttribute"/>
/// for that hook is rejected by the generator. Multiple attributes may be
/// applied to the same component.
/// </summary>
[AttributeUsage(AttributeTargets.Class, AllowMultiple = true, Inherited = false)]
public sealed class OreoTypeBindingAttribute : Attribute
{
    public uint HookId { get; }
    public string TypeName { get; }

    public OreoTypeBindingAttribute(uint hookId, string typeName)
    {
        HookId = hookId;
        TypeName = typeName;
    }

    public OreoTypeBindingAttribute(string typeName) : this(OreoAbi.HookTechnoUpdate, typeName)
    {
    }
}

/// <summary>
/// Round 47: marks a concrete <see cref="OreoScript"/> class as an
/// INI-referenceable object script. The source generator registers
/// <paramref name="name"/> -> factory (no runtime reflection) so a type's INI
/// <c>Scripts=Name</c> list can mount it. Names are ordinal and should be
/// stable; duplicates or missing attributes are analyzer errors.
/// </summary>
[AttributeUsage(AttributeTargets.Class, AllowMultiple = false, Inherited = false)]
public sealed class OreoScriptAttribute : Attribute
{
    public string Name { get; }

    public OreoScriptAttribute(string name)
    {
        Name = name;
    }
}

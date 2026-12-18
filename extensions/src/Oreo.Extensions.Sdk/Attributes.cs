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
/// Restricts dispatch to the listed hook IDs. When absent, every hook reaches
/// the component. Hook IDs use the constants on <c>OreoAbi</c>.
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
/// Minimal engine-assisted type filter: the generated runtime dispatches this
/// component for <paramref name="hookId"/> only when the engine-supplied
/// subject type-name hash matches <paramref name="typeName"/>. The engine
/// currently fills the hash into <c>OreoHookCall.Reserved0</c> for Techno
/// Update/LateUpdate (Hooks 6/7); an unbound hook is not filtered. Multiple
/// attributes may be applied to the same component.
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

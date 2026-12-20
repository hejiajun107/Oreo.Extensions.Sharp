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

/// <summary>
/// Round 55: which engine object family an <see cref="OreoObjectExtensionAttribute"/>
/// belongs to. Every live object of that category automatically owns one
/// instance of the extension, keyed by its stable handle.
/// </summary>
public enum ObjectCategory : uint
{
    Techno = 0,
    Anim = 1,
    Bullet = 2,
    /// <summary>
    /// Round 57: SuperWeapon types for <see cref="OreoTypeExtensionAttribute"/>.
    /// Per-object <see cref="OreoObjectExtensionAttribute"/> instances are not
    /// supported for this category (Techno/Anim/Bullet only).
    /// </summary>
    SuperWeapon = 3,
}

/// <summary>
/// Round 55: marks a partial class as an Ares/Phobos TechnoExt-style
/// per-object extension. The source generator supplies the base class
/// (<see cref="OreoObjectExtension"/>), the <c>[SaveField]</c> state
/// serialization and the automatic global relay; no [OreoExtension] component,
/// driver or INI <c>Scripts=</c> entry is required.
/// </summary>
[AttributeUsage(AttributeTargets.Class, AllowMultiple = false, Inherited = false)]
public sealed class OreoObjectExtensionAttribute : Attribute
{
    /// <summary>Object family this extension attaches to. Defaults to Techno.</summary>
    public ObjectCategory Owner { get; set; } = ObjectCategory.Techno;

    /// <summary>Stable extension id used as the state trailer type key. Defaults to the full type name.</summary>
    public string Id { get; set; } = "";

    public string Version { get; set; } = "1.0.0";
    public int Schema { get; set; } = 1;

    /// <summary>
    /// When true, a detected Techno type conversion replaces the instance with a
    /// freshly initialized one before <c>OnConvert</c> runs (all fields reset,
    /// not only <c>[SaveField]</c> values). Default false: state is preserved.
    /// </summary>
    public bool ResetOnConvert { get; set; }
}

/// <summary>
/// Round 57: marks a partial class as a strongly typed, read-only type
/// configuration extension (Ares/Phobos <c>TechnoTypeExt</c>-style). Declare
/// init-only properties with <see cref="OreoIniAttribute"/>; the source
/// generator emits a reflection-free reader/factory that reads the final merged
/// raw INI value for this type's section through the Host <c>IniValue</c>
/// callback, applies defaults and validates range/enum values. Round 59
/// (QA F4): fields and non-init setters are rejected by the generator
/// (OREO008), so one read-only instance is cached per type-name hash and shared
/// by every object/script of that type. The cache and registration descriptor
/// are cleared by <see cref="OreoTypeExtensionRegistry.Clear"/> on runtime
/// shutdown; they live for one initialized pack-runtime generation, not the
/// whole process. This is type-level static configuration, not per-object
/// state (use <see cref="OreoObjectExtensionAttribute"/> for per-object
/// mutable data).
/// </summary>
[AttributeUsage(AttributeTargets.Class, AllowMultiple = false, Inherited = false)]
public sealed class OreoTypeExtensionAttribute : Attribute
{
    /// <summary>
    /// Engine type family whose type sections are read: Techno (rules INI:
    /// Infantry/Vehicle/Aircraft/Building), Anim (bound ART INI), Bullet
    /// (rules INI, canonical authored projectile section) or SuperWeapon
    /// (rules INI <c>[SuperWeaponTypes]</c>). Defaults to Techno.
    /// </summary>
    public ObjectCategory Owner { get; set; } = ObjectCategory.Techno;
}

/// <summary>
/// Round 57: declares one typed, read-only INI value for an init-only
/// property of an <see cref="OreoTypeExtensionAttribute"/> class. Round 59
/// (QA F4): <c>{ get; init; }</c> is required; mutable <c>set</c> accessors
/// and fields are rejected with OREO008. The key is
/// looked up in the final merged section of the object's type (rules/ART,
/// including <c>$Include</c>/<c>$Inherits</c>, overlays and map/mode rules),
/// ASCII case-insensitively, and parsed once per type with the invariant
/// culture. Supported member types are <c>int</c>, <c>uint</c>, <c>long</c>,
/// <c>ulong</c>, <c>float</c>, <c>double</c>, <c>bool</c>, <c>string</c> and
/// enums. Missing or empty values use <see cref="Default"/> (or the type's
/// zero value / first zero-valued enum member when omitted).
/// </summary>
[AttributeUsage(AttributeTargets.Property | AttributeTargets.Field, AllowMultiple = false, Inherited = false)]
public sealed class OreoIniAttribute : Attribute
{
    /// <summary>INI key, matched ASCII case-insensitively on the type's section.</summary>
    public string Key { get; }

    /// <summary>
    /// Value used when the key is missing or empty. Optional: when omitted the
    /// member's zero value is used (0/0.0/false/"" or the enum member with
    /// underlying value 0). The constant must be valid for the member type and
    /// within <see cref="Min"/>..<see cref="Max"/>.
    /// </summary>
    public object? Default { get; set; }

    /// <summary>Inclusive lower bound for numeric member types. Optional.</summary>
    public object? Min { get; set; }

    /// <summary>Inclusive upper bound for numeric member types. Optional.</summary>
    public object? Max { get; set; }

    public OreoIniAttribute(string key)
    {
        Key = key;
    }
}

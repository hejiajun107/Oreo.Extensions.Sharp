using System;
using System.Collections.Generic;
using System.IO;

namespace Oreo.Extensions;

/// <summary>Round 49: which INI type family a Scripts= catalog belongs to.</summary>
public enum ScriptHostKind : uint
{
    Object = 0,
    Anim = 1,
    Projectile = 2,
    SuperWeapon = 3,
}

/// <summary>
/// Round 49 automatic script host for Anim, Bullet (Projectile) and
/// SuperWeapon types. Generated runtime dispatch forwards Hooks 8/9/10/11/13
/// and FrameEnd here when the pack contains at least one [OreoScript] class;
/// no user component is required. Object/Techno scripts keep the existing
/// component-routed ScriptManager model (they can share the same generated
/// registry and Scripts= catalog).
///
/// Performance shape (Anim/Bullet are high-frequency):
/// - per-type plans are resolved from the Host once and cached by type hash;
///   a type without Scripts= returns after a single dictionary lookup and
///   creates no Script instance, no handle entry and no per-object state;
/// - only handles whose type has a non-empty plan enter the active sets and
///   ScriptManager; unscripted anims/bullets are never tracked individually;
/// - FrameEnd sweep walks only the active scripted handles (not every anim or
///   bullet) and asks the Host existence callback; unscripted objects never
///   enter the sweep;
/// - the auto-host's ScriptManager states are serialized in the pack OEX1
///   state trailer so snapshots/state hashes carry script state.
/// </summary>
public static class OreoAutoScriptHost
{
    private static readonly ScriptManager AnimManager = new();
    private static readonly ScriptManager BulletManager = new();
    private static readonly ScriptManager SuperWeaponManager = new();
    private static readonly Dictionary<ulong, string[]> AnimPlans = new();
    private static readonly Dictionary<ulong, string[]> BulletPlans = new();
    private static readonly Dictionary<ulong, string[]> SuperWeaponPlans = new();
    private static readonly Dictionary<ulong, ulong> ActiveAnim = new();
    private static readonly Dictionary<ulong, ulong> ActiveBullet = new();

    /// <summary>Called from generated runtime initialization (clears only cached plans; script state is runtime-lifetime).</summary>
    public static void OnInitialize()
    {
        AnimPlans.Clear();
        BulletPlans.Clear();
        SuperWeaponPlans.Clear();
    }

    private static string[] ResolvePlan(
        ScriptHostKind kind,
        Dictionary<ulong, string[]> cache,
        ulong typeNameHash,
        ExtensionContext context)
    {
        if (cache.TryGetValue(typeNameHash, out var cached))
            return cached;
        string[] plan;
        if (typeNameHash == 0 || !context.TryGetTypeScripts(kind, typeNameHash, out var names) || names.Length == 0)
            plan = Array.Empty<string>();
        else
            plan = names;
        cache[typeNameHash] = plan;
        return plan;
    }

    private static void Drive(
        ScriptHostKind kind,
        Dictionary<ulong, string[]> cache,
        ScriptManager manager,
        Dictionary<ulong, ulong> active,
        ulong subject,
        ulong typeNameHash,
        ExtensionContext context,
        bool late)
    {
        var plan = ResolvePlan(kind, cache, typeNameHash, context);
        if (plan.Length == 0)
        {
            // A scripted Anim may change to an unscripted type via Next=;
            // detach its old scripts once instead of leaving stale instances.
            if (active.Remove(subject))
                manager.RemoveAll(subject, context);
            return;
        }
        if (!active.TryGetValue(subject, out var knownHash) || knownHash != typeNameHash)
        {
            manager.SyncFromPlan(subject, plan, context);
            active[subject] = typeNameHash;
        }
        // Frame FFI only for handles whose type actually declares scripts.
        manager.Update(subject, context.Frame, context, late);
    }

    /// <summary>Generated dispatch entry for Hook 8/9 (AnimUpdate / AnimLateUpdate).</summary>
    public static void OnAnimUpdate(ulong subject, ulong typeNameHash, ExtensionContext context, bool late) =>
        Drive(ScriptHostKind.Anim, AnimPlans, AnimManager, ActiveAnim, subject, typeNameHash, context, late);

    /// <summary>Generated dispatch entry for Hook 10/11 (BulletUpdate / BulletLateUpdate).</summary>
    public static void OnBulletUpdate(ulong subject, ulong typeNameHash, ExtensionContext context, bool late) =>
        Drive(ScriptHostKind.Projectile, BulletPlans, BulletManager, ActiveBullet, subject, typeNameHash, context, late);

    /// <summary>
    /// Generated dispatch entry for Hook 13 (SuperWeaponLaunch). SuperWeapon
    /// instances have no per-frame hook; scripts are attached to a synthetic
    /// stable handle derived from the launched house interned index and
    /// superweapon interned type index, then receive OnLaunch for every launch
    /// of that house/type. State persists through the pack OEX1 trailer.
    /// </summary>
    public static void OnSuperWeaponLaunch(SuperWeaponLaunchCall call, ExtensionContext context)
    {
        var plan = ResolvePlan(ScriptHostKind.SuperWeapon, SuperWeaponPlans, call.TypeNameHash, context);
        if (plan.Length == 0)
            return;
        var handle = 0x8000_0000_0000_0000UL
            | ((call.House & 0xFFFFUL) << 32)
            | (call.SuperType & 0xFFFF_FFFFUL);
        SuperWeaponManager.SyncFromPlan(handle, plan, context);
        SuperWeaponManager.Launch(handle, call.House, call.SuperType, call.Cell, context);
    }

    private static void Sweep(ScriptHostKind kind, ScriptManager manager, Dictionary<ulong, ulong> active, ExtensionContext context)
    {
        if (active.Count == 0)
            return;
        List<ulong>? dead = null;
        foreach (var handle in active.Keys)
        {
            // Older hosts without SubjectExists return false: keep the scripts
            // rather than detaching them on missing information.
            if (!context.TrySubjectExists((uint)kind, handle, out var exists) || exists)
                continue;
            (dead ??= new List<ulong>()).Add(handle);
        }
        if (dead == null)
            return;
        foreach (var handle in dead)
        {
            manager.RemoveAll(handle, context);
            active.Remove(handle);
        }
    }

    /// <summary>Generated FrameEnd hook: detach/cleanup only scripted Anim/Bullet handles that vanished.</summary>
    public static void OnFrameEnd(ExtensionContext context)
    {
        if (ActiveAnim.Count == 0 && ActiveBullet.Count == 0)
            return;
        Sweep(ScriptHostKind.Anim, AnimManager, ActiveAnim, context);
        Sweep(ScriptHostKind.Projectile, BulletManager, ActiveBullet, context);
    }

    private static void RebuildActive()
    {
        ActiveAnim.Clear();
        foreach (var handle in AnimManager.AttachedHandles())
            ActiveAnim[handle] = 0;
        ActiveBullet.Clear();
        foreach (var handle in BulletManager.AttachedHandles())
            ActiveBullet[handle] = 0;
    }

    /// <summary>True when any auto-hosted script is currently attached (diagnostics/tests).</summary>
    public static bool HasActiveScripts => ActiveAnim.Count > 0 || ActiveBullet.Count > 0
        || SuperWeaponManager.Count > 0 || AnimManager.Count > 0 || BulletManager.Count > 0;

    /// <summary>Compact diagnostic counts for tests/logs: (anim active, bullet active, attached scripts total).</summary>
    public static (int AnimActive, int BulletActive, int Attached) SnapshotCounts() =>
        (ActiveAnim.Count, ActiveBullet.Count, AnimManager.Count + BulletManager.Count + SuperWeaponManager.Count);

    /// <summary>Write the auto-host state trailer (OEX1 extensions; version 1).</summary>
    public static void WriteState(BinaryWriter writer)
    {
        ArgumentNullException.ThrowIfNull(writer);
        writer.Write(1);
        AnimManager.WriteState(writer);
        BulletManager.WriteState(writer);
        SuperWeaponManager.WriteState(writer);
    }

    /// <summary>Read the auto-host state trailer and rebuild active-handle sets from restored attachments.</summary>
    public static void ReadState(BinaryReader reader)
    {
        ArgumentNullException.ThrowIfNull(reader);
        var version = reader.ReadInt32();
        if (version != 1)
            throw new InvalidDataException("unsupported auto script host state version");
        AnimManager.ReadState(reader);
        BulletManager.ReadState(reader);
        SuperWeaponManager.ReadState(reader);
        RebuildActive();
    }

    /// <summary>Reset auto-host state when loading an older OEX1 state without an auto-host trailer.</summary>
    public static void ResetState()
    {
        AnimManager.Clear();
        BulletManager.Clear();
        SuperWeaponManager.Clear();
        ActiveAnim.Clear();
        ActiveBullet.Clear();
    }
}

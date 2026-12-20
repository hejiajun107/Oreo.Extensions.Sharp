using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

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
    // Round 59 (QA F5/m1): per-active-handle count of consecutive FrameEnd
    // sweeps that could not confirm liveness (host status 7 refused or another
    // error) for hosts that do provide SubjectExists. Same bounded-retry
    // policy as OreoObjectPackHost: an alive answer or any driven hook resets
    // the count; after MaxUnconfirmedSweeps unconfirmed sweeps the scripts are
    // detached conservatively instead of lingering forever.
    private const int MaxUnconfirmedSweeps = 3;
    private static readonly Dictionary<ulong, int> UnconfirmedAnim = new();
    private static readonly Dictionary<ulong, int> UnconfirmedBullet = new();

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
        Dictionary<ulong, int> unconfirmed,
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
            {
                unconfirmed.Remove(subject);
                manager.RemoveAll(subject, context);
            }
            return;
        }
        // A driven hook is evidence that the handle is live right now.
        unconfirmed.Remove(subject);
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
        Drive(ScriptHostKind.Anim, AnimPlans, AnimManager, ActiveAnim, UnconfirmedAnim, subject, typeNameHash, context, late);

    /// <summary>Generated dispatch entry for Hook 10/11 (BulletUpdate / BulletLateUpdate).</summary>
    public static void OnBulletUpdate(ulong subject, ulong typeNameHash, ExtensionContext context, bool late) =>
        Drive(ScriptHostKind.Projectile, BulletPlans, BulletManager, ActiveBullet, UnconfirmedBullet, subject, typeNameHash, context, late);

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

    private static void Sweep(
        ScriptHostKind kind,
        ScriptManager manager,
        Dictionary<ulong, ulong> active,
        Dictionary<ulong, int> unconfirmed,
        ExtensionContext context)
    {
        if (active.Count == 0)
        {
            unconfirmed.Clear();
            return;
        }
        List<ulong>? dead = null;
        foreach (var handle in active.Keys)
        {
            // Round 59 (QA m1): classify the probe exactly like the object
            // extension host. Only Alive keeps; Gone/NoWorld (a definitive
            // absence or no world installed) detach; a host without the
            // callback (legacy) keeps on missing information; Refused/Error
            // are retried on the next FrameEnd and detach after
            // MaxUnconfirmedSweeps consecutive unconfirmed sweeps.
            switch (context.ProbeSubjectExists((uint)kind, handle))
            {
                case SubjectExistsProbe.Alive:
                case SubjectExistsProbe.NoCallback:
                    unconfirmed.Remove(handle);
                    break;
                case SubjectExistsProbe.Gone:
                case SubjectExistsProbe.NoWorld:
                    unconfirmed.Remove(handle);
                    (dead ??= new List<ulong>()).Add(handle);
                    break;
                default:
                    var misses = unconfirmed.TryGetValue(handle, out var prior) ? prior + 1 : 1;
                    if (misses >= MaxUnconfirmedSweeps)
                    {
                        unconfirmed.Remove(handle);
                        (dead ??= new List<ulong>()).Add(handle);
                    }
                    else
                    {
                        unconfirmed[handle] = misses;
                    }
                    break;
            }
        }
        if (dead == null)
            return;
        foreach (var handle in dead)
        {
            unconfirmed.Remove(handle);
            manager.RemoveAll(handle, context);
            active.Remove(handle);
        }
    }

    /// <summary>Generated FrameEnd hook: detach/cleanup only scripted Anim/Bullet handles that vanished.</summary>
    public static void OnFrameEnd(ExtensionContext context)
    {
        if (ActiveAnim.Count == 0 && ActiveBullet.Count == 0)
            return;
        Sweep(ScriptHostKind.Anim, AnimManager, ActiveAnim, UnconfirmedAnim, context);
        Sweep(ScriptHostKind.Projectile, BulletManager, ActiveBullet, UnconfirmedBullet, context);
    }

    private static void RebuildActive()
    {
        ActiveAnim.Clear();
        foreach (var handle in AnimManager.AttachedHandles())
            ActiveAnim[handle] = 0;
        ActiveBullet.Clear();
        foreach (var handle in BulletManager.AttachedHandles())
            ActiveBullet[handle] = 0;
        UnconfirmedAnim.Clear();
        UnconfirmedBullet.Clear();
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

    /// <summary>
    /// Clears every Anim/Bullet/SuperWeapon script manager (attached scripts,
    /// their serialized state and pending bytes), the active-handle sets and
    /// the unconfirmed-sweep counters.
    /// <para>
    /// Round 62 (QA F6): also drops the cached per-type script plans. The
    /// generated optional <c>oreo_ext_on_scenario_epoch</c> export calls this
    /// at a new real match/scenario start, where the next scenario's rules may
    /// give a type hash a different Scripts= list; the plans are re-resolved
    /// from the Host on the first Anim/Bullet/SuperWeapon hook of the new
    /// scenario. The same reset runs when loading an older OEX1 state without
    /// an auto-host trailer. A snapshot restore that follows the epoch
    /// notification re-populates the managers through
    /// <see cref="ReadState"/>.
    /// </para>
    /// </summary>
    public static void ResetState()
    {
        AnimManager.Clear();
        BulletManager.Clear();
        SuperWeaponManager.Clear();
        ActiveAnim.Clear();
        ActiveBullet.Clear();
        UnconfirmedAnim.Clear();
        UnconfirmedBullet.Clear();
        AnimPlans.Clear();
        BulletPlans.Clear();
        SuperWeaponPlans.Clear();
    }

    /// <summary>
    /// Round 61 (QA residual: component/script trailer rollback): captures
    /// the complete serialized auto-script host state (the same bytes
    /// <see cref="WriteState"/> stores in the pack trailer) so a failed
    /// generated load can restore it through <see cref="RestoreState"/>.
    /// </summary>
    public static byte[] CaptureState()
    {
        using var ms = new MemoryStream();
        using (var writer = new BinaryWriter(ms, Encoding.UTF8, leaveOpen: true))
            WriteState(writer);
        return ms.ToArray();
    }

    /// <summary>
    /// Round 61: restores state captured by <see cref="CaptureState"/>.
    /// <see cref="ReadState"/> reconciles every manager and rebuilds the
    /// active Anim/Bullet sets; the input must be exactly one captured
    /// trailer with no trailing bytes. Throws <see cref="InvalidDataException"/>
    /// (or another reader exception) if the captured bytes are malformed.
    /// </summary>
    public static void RestoreState(byte[] state)
    {
        ArgumentNullException.ThrowIfNull(state);
        using var ms = new MemoryStream(state, false);
        using var reader = new BinaryReader(ms, Encoding.UTF8, leaveOpen: true);
        ReadState(reader);
        if (ms.Position != ms.Length)
            throw new InvalidDataException("trailing bytes in captured auto script host state");
    }
}

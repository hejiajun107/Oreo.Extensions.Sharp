using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace Oreo.Extensions;

/// <summary>
/// Round 59 (QA F1): opaque rollback token returned by
/// <see cref="OreoObjectPackHost.CaptureSnapshot"/>. It holds a complete copy
/// of every store's entries (instances and observed identity baselines), the
/// pending-sweep counters, and the host's epoch/timeline/restore-pending
/// tracking flags. The generated state loader restores it when an outer
/// envelope validation rejects a load after the OEXT section was read, so a
/// failed load neither replaces live entries nor arms the restore-pending
/// timeline. Tokens are produced and consumed only by
/// <see cref="OreoObjectPackHost"/>.
/// </summary>
public sealed class OreoObjectPackSnapshot
{
    internal object[] StoreStates = Array.Empty<object>();
    internal long TimelineFrame;
    internal bool HasTimelineFrame;
    internal long CommittedFrame;
    internal bool HasCommittedFrame;
    internal bool AwaitingRestoredTimeline;
    internal ulong EpochSeed;
    internal bool HasEpochSeed;

    internal OreoObjectPackSnapshot() { }
}

/// <summary>
/// Round 55 generator-supplied state writer/reader implemented explicitly by
/// each generated <c>[OreoObjectExtension]</c> partial class. Packs only call
/// it through the generated registration; mod code never implements it.
/// </summary>
public interface IOreoObjectExtensionState
{
    void WriteFields(BinaryWriter writer);
    void ReadFields(BinaryReader reader);
}

/// <summary>
/// Round 55 base class for automatically owned per-object extension data
/// (Ares/Phobos TechnoExt-style). The source generator adds this base to a
/// partial <c>[OreoObjectExtension]</c> class. One instance exists per stable
/// object handle; <see cref="Handle"/> identifies the owning object and
/// <see cref="ExtensionContext.Ext{T}(ulong)"/> returns the same instance from
/// any component, script or extension hook.
///
/// Lifecycle callbacks are relayed automatically. Techno callbacks fire from
/// the existing engine hooks: ObjectCreated (OnTechnoCreated), TechnoPut
/// (OnTechnoPut), TechnoUpdate / TechnoLateUpdate (OnTechnoUpdate /
/// OnTechnoLateUpdate), TechnoRemove (OnTechnoRemove) and ObjectDestroyed
/// (OnTechnoDestroyed fallback). Type conversion and owner changes have no
/// dedicated engine hook, so they are observed from the authoritative Type and
/// Owner properties at the start of OnTechnoUpdate/OnTechnoLateUpdate and
/// reported through OnConvert / OnOwnerChanged once per change.
/// </summary>
public abstract class OreoObjectExtension
{
    /// <summary>Stable engine handle of the object this instance belongs to.</summary>
    public ulong Handle { get; internal set; }

    /// <summary>Hook 4 ObjectCreated: fires after Put and its safe-point drain when the Techno is still alive.</summary>
    public virtual void OnTechnoCreated(ExtensionContext context) { }

    /// <summary>Hook 14 TechnoPut: the instance has been created (or restored) and the Techno is revealed.</summary>
    public virtual void OnTechnoPut(ExtensionContext context) { }

    /// <summary>Hook 6 TechnoUpdate: per-frame update; conversion/owner changes are observed before this call.</summary>
    public virtual void OnTechnoUpdate(long frame, ExtensionContext context) { }

    /// <summary>Hook 7 TechnoLateUpdate: per-frame late update; conversion/owner changes are observed before this call.</summary>
    public virtual void OnTechnoLateUpdate(long frame, ExtensionContext context) { }

    /// <summary>
    /// Observed Techno type change (authoritative Type property differs from the
    /// previous update). <paramref name="oldType"/> and <paramref name="newType"/>
    /// are the raw engine type references (same values <c>Techno.TypeReference</c>
    /// exposes). State is preserved unless <c>ResetOnConvert = true</c>; when
    /// resetting, the instance is replaced by a fresh one before this call.
    /// </summary>
    public virtual void OnConvert(ulong oldType, ulong newType, ExtensionContext context) { }

    /// <summary>
    /// Observed owner change. <paramref name="oldOwner"/> and
    /// <paramref name="newOwner"/> are house registration indices (0-based),
    /// matching <c>OreoScript.OnOwnerChanged</c>. State is preserved.
    /// </summary>
    public virtual void OnOwnerChanged(ulong oldOwner, ulong newOwner, ExtensionContext context) { }

    /// <summary>Hook 15 TechnoRemove: the Techno entered UnInit. The instance is removed from the store after this call.</summary>
    public virtual void OnTechnoRemove(ExtensionContext context) { }

    /// <summary>
    /// Hook 5 ObjectDestroyed / FrameEnd sweep fallback for a Techno whose
    /// instance is still stored: called instead of OnTechnoRemove when no
    /// TechnoRemove notification removed it first. The instance is then removed.
    /// </summary>
    public virtual void OnTechnoDestroyed(ExtensionContext context) { }

    /// <summary>Hook 8 AnimUpdate.</summary>
    public virtual void OnAnimUpdate(long frame, ExtensionContext context) { }

    /// <summary>Hook 9 AnimLateUpdate.</summary>
    public virtual void OnAnimLateUpdate(long frame, ExtensionContext context) { }

    /// <summary>Anim no longer exists (ObjectDestroyed / FrameEnd existence sweep). The instance is removed after this call.</summary>
    public virtual void OnAnimRemove(ExtensionContext context) { }

    /// <summary>Hook 10 BulletUpdate.</summary>
    public virtual void OnBulletUpdate(long frame, ExtensionContext context) { }

    /// <summary>Hook 11 BulletLateUpdate.</summary>
    public virtual void OnBulletLateUpdate(long frame, ExtensionContext context) { }

    /// <summary>Hook 19 BulletDetonate: the bullet detonated; the instance remains until removal.</summary>
    public virtual void OnBulletDetonate(ExtensionContext context) { }

    /// <summary>Bullet no longer exists (ObjectDestroyed / FrameEnd existence sweep). The instance is removed after this call.</summary>
    public virtual void OnBulletRemove(ExtensionContext context) { }
}

/// <summary>
/// Round 55 per-pack owner of every <c>[OreoObjectExtension]</c> store. The
/// generated runtime creates one instance per pack in <c>oreo_ext_initialize</c>,
/// registers the pack's extension types without reflection and attaches the
/// host to the pack's <see cref="ExtensionContext"/>s so
/// <c>ctx.Ext&lt;T&gt;(handle)</c> resolves to the same store. Stores are keyed
/// by the stable object handle; instances are created on demand (first hook or
/// first access) and removed on TechnoRemove / ObjectDestroyed / FrameEnd
/// existence sweep. State is written into the pack OEX1 trailer as a tagged
/// <c>OEXT</c> section with deterministic type-id and ascending-handle order.
/// </summary>
public sealed class OreoObjectPackHost
{
    private interface IStore
    {
        ObjectCategory Category { get; }
        string TypeId { get; }
        string Version { get; }
        int Schema { get; }
        int Count { get; }
        long CallbackFailures { get; }
        bool Contains(ulong handle);
        void OnCreated(ulong handle, ExtensionContext context);
        void OnPut(ulong handle, ExtensionContext context);
        void OnUpdate(ulong handle, long frame, ExtensionContext context);
        void OnLateUpdate(ulong handle, long frame, ExtensionContext context);
        void OnDetonate(ulong handle, ExtensionContext context);
        void OnRemove(ulong handle, ExtensionContext context);
        void OnDestroyed(ulong handle, ExtensionContext context);
        void Sweep(ExtensionContext context);
        void WriteState(BinaryWriter writer);
        object ParseState(BinaryReader reader);
        void CommitState(object parsed);
        object CaptureState();
        void RestoreState(object captured);
        bool HasVanishedObservedSubject(ExtensionContext context);
        void Clear();
    }

    private readonly List<IStore> _stores = new();
    private readonly Dictionary<string, IStore> _storesById = new(StringComparer.Ordinal);
    private readonly Dictionary<Type, IStore> _storesByClrType = new();
    private readonly Dictionary<Type, Func<ulong, OreoObjectExtension>> _accessors = new();
    private readonly List<IStore>[] _byCategory = { new(), new(), new() };

    // Round 57 (QA M2): epoch/timeline tracking. One host instance lives for
    // the lifetime of the pack runtime (static per pack), while the engine
    // creates independent simulations in the same process with fresh stable
    // handle cursors (1, 2, ...). Without tracking, entries from the previous
    // match are handed to new objects that reuse the same numeric handles.
    // Three independent signals re-baseline the stores:
    //  * the scenario construction seed changes (a different match);
    //  * a previously observed-live subject has vanished from the world when
    //    a Put arrives (the new world cannot contain the old match's objects);
    //  * the frame timeline moves backwards at a hook or at FrameEnd.
    // A snapshot restore (successful ReadState) legitimately rewinds the frame
    // timeline, so its next observations are adopted without discarding the
    // restored state until the restored simulation commits its first frame.
    private long _timelineFrame;
    private bool _hasTimelineFrame;
    private long _committedFrame;
    private bool _hasCommittedFrame;
    private bool _awaitingRestoredTimeline;
    private ulong _epochSeed;
    private bool _hasEpochSeed;

    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    // Raw engine reference shapes accepted in serialized LastType/LastOwner.
    // Techno type references are (REF_TYPE=1 << 48) | (kind << 32) | handle;
    // for a Techno extension the kind bits are NAME_TECHNO_TYPE (0). House
    // references are (1 << 47) | index with a 16-bit house index (the same
    // layout OreoRawEncoding.HouseReference writes).
    private const ulong TypeRefTag = 1UL << 48;
    private const ulong TypeRefHandleMask = 0xFFFF_FFFFUL;
    private const ulong HouseRefTag = 1UL << 47;
    private const ulong HouseRefIndexMask = 0xFFFFUL;

    private static bool IsValidTypeReference(ulong value) =>
        (value & ~(TypeRefTag | TypeRefHandleMask)) == 0 && (value & TypeRefTag) != 0;

    private static bool IsValidHouseReference(ulong value) =>
        (value & ~(HouseRefTag | HouseRefIndexMask)) == 0 && (value & HouseRefTag) != 0;

    /// <summary>Registers one extension type. Called only from generated pack runtime code.</summary>
    public void Register<T>(ObjectCategory category, string typeId, string version, int schema, bool resetOnConvert)
        where T : OreoObjectExtension, IOreoObjectExtensionState, new()
    {
        ArgumentException.ThrowIfNullOrEmpty(typeId);
        ArgumentException.ThrowIfNullOrEmpty(version);
        if (schema <= 0)
            throw new ArgumentOutOfRangeException(nameof(schema), "Object extension schema must be positive.");
        if ((int)category < 0 || (int)category > 2)
            throw new ArgumentOutOfRangeException(nameof(category), "Unknown object category.");
        if (_storesByClrType.ContainsKey(typeof(T)))
            throw new InvalidOperationException("Object extension type is already registered in this pack host.");
        if (_storesById.ContainsKey(typeId))
            throw new InvalidOperationException("Object extension id is already registered in this pack host.");
        var store = new ObjectExtensionStore<T>(category, typeId, version, schema, resetOnConvert);
        _stores.Add(store);
        _storesById.Add(typeId, store);
        _storesByClrType.Add(typeof(T), store);
        _accessors.Add(typeof(T), handle => store.GetOrCreate(handle));
        _byCategory[(int)category].Add(store);
    }

    /// <summary>Total number of live extension instances across every registered type (diagnostics/tests).</summary>
    public int Count
    {
        get
        {
            var total = 0;
            for (var i = 0; i < _stores.Count; i++)
                total += _stores[i].Count;
            return total;
        }
    }

    /// <summary>
    /// Round 62: total number of object-extension callbacks whose exceptions
    /// were contained by this host since it was created (diagnostics/tests).
    /// A contained failure is logged through <see cref="ExtensionContext.Log"/>
    /// with the extension id, category, handle and hook name, the remaining
    /// extensions and objects of the hook keep running, and the generated
    /// relay still reports success to the engine. Fatal runtime errors
    /// (<see cref="OutOfMemoryException"/>, <see cref="StackOverflowException"/>,
    /// <see cref="AccessViolationException"/>) are never swallowed.
    /// </summary>
    public long CallbackFailureCount
    {
        get
        {
            long total = 0;
            for (var i = 0; i < _stores.Count; i++)
                total += _stores[i].CallbackFailures;
            return total;
        }
    }

    /// <summary>Round 62: contained callback failures for extension <typeparamref name="T"/> only.</summary>
    public long CallbackFailureCountOf<T>() where T : OreoObjectExtension
    {
        if (!_storesByClrType.TryGetValue(typeof(T), out var store))
            return 0;
        return store.CallbackFailures;
    }

    // Round 58 (QA m7): engine stable object handles are allocated by the
    // monotonic StableIdCursor starting at 1 for Technos, Anims and Bullets
    // alike (all three categories share the same numeric space). Engine
    // references that are NOT object handles occupy disjoint tagged spaces:
    // house references carry bit 47, type references carry bit 48 and the
    // synthetic AutoScript SuperWeapon handle carries bit 63. A value with any
    // bit at or above 47 set therefore cannot be a stable object handle.
    private const int ObjectHandleTagShift = 47;
    private const ulong MaxObjectHandle = (1UL << ObjectHandleTagShift) - 1;

    /// <summary>
    /// Returns (creating on first access) the per-handle instance of extension
    /// <typeparamref name="T"/>. <typeparamref name="T"/> must be registered
    /// for this pack and <paramref name="handle"/> must be a non-zero engine
    /// stable object handle: handle 0 and tagged references (type references,
    /// house references, synthetic SuperWeapon handles) throw
    /// <see cref="ArgumentOutOfRangeException"/> before any store is touched,
    /// and an unregistered type throws <see cref="InvalidOperationException"/>.
    /// This host-only overload cannot ask the engine whether the handle is
    /// currently alive; <see cref="ExtensionContext.Ext{T}(ulong)"/> and
    /// <see cref="Techno.Ext{T}"/> additionally verify the live subject kind
    /// through the Host SubjectExists callback.
    /// </summary>
    public T Ext<T>(ulong handle) where T : OreoObjectExtension
    {
        ValidateHandleShape(handle);
        if (!_accessors.TryGetValue(typeof(T), out var accessor))
            throw new InvalidOperationException("Object extension type '" + typeof(T).Name + "' is not registered in this pack.");
        return (T)accessor(handle);
    }

    /// <summary>
    /// Round 58 (QA m7): context-aware lookup used by
    /// <see cref="ExtensionContext.Ext{T}(ulong)"/>. In addition to the
    /// category registration and handle shape checks, the handle must be a
    /// live subject of <typeparamref name="T"/>'s registered category when the
    /// Host SubjectExists callback is available, unless <typeparamref name="T"/>
    /// already owns an instance for that handle (readable from cleanup
    /// callbacks before removal); a handle that is alive only in another
    /// category (or is dead/foreign with no existing instance) is rejected
    /// instead of creating an orphan entry or returning another kind's
    /// instance.
    /// </summary>
    internal T Ext<T>(ulong handle, ExtensionContext context) where T : OreoObjectExtension
    {
        ArgumentNullException.ThrowIfNull(context);
        ValidateHandleShape(handle);
        if (!_storesByClrType.TryGetValue(typeof(T), out var store))
            throw new InvalidOperationException("Object extension type '" + typeof(T).Name + "' is not registered in this pack.");
        ValidateLiveSubject(store, handle, context);
        return (T)_accessors[typeof(T)](handle);
    }

    /// <summary>
    /// Round 58 (QA m7): category-checked lookup used by
    /// <see cref="Techno.Ext{T}"/>. Only an extension registered for
    /// <paramref name="requiredCategory"/> is accepted; a Techno lookup of an
    /// Anim/Bullet extension throws <see cref="InvalidOperationException"/>
    /// instead of reading or creating an entry in the other category's store.
    /// </summary>
    internal T ExtForCategory<T>(ulong handle, ObjectCategory requiredCategory, ExtensionContext context)
        where T : OreoObjectExtension
    {
        ArgumentNullException.ThrowIfNull(context);
        ValidateHandleShape(handle);
        if (!_storesByClrType.TryGetValue(typeof(T), out var store))
            throw new InvalidOperationException("Object extension type '" + typeof(T).Name + "' is not registered in this pack.");
        if (store.Category != requiredCategory)
            throw new InvalidOperationException(
                "Object extension type '" + typeof(T).Name + "' is registered for " + store.Category
                + ", not " + requiredCategory + "; " + requiredCategory + ".Ext<T>() only returns "
                + requiredCategory + "-owned extensions. Use ctx.Ext<T>(handle) with a "
                + store.Category + " handle instead.");
        ValidateLiveSubject(store, handle, context);
        return (T)_accessors[typeof(T)](handle);
    }

    private static void ValidateHandleShape(ulong handle)
    {
        if (handle == 0 || handle > MaxObjectHandle)
            throw new ArgumentOutOfRangeException(
                nameof(handle),
                handle,
                "Object extension handles must be non-zero engine stable object handles; 0 and values with reference tag bits 47..63 set (type/house/synthetic references) are not object handles.");
    }

    private static void ValidateLiveSubject(IStore store, ulong handle, ExtensionContext context)
    {
        // An instance that already exists in T's own category store may be
        // read from any hook, including a destroy/remove callback running while
        // the subject is already gone but before the entry is removed (for
        // example OnTechnoDestroyed during the FrameEnd sweep). This never
        // creates an orphan and never crosses categories.
        if (store.Contains(handle))
            return;
        var kind = store.Category switch
        {
            ObjectCategory.Techno => 0u,
            ObjectCategory.Anim => 1u,
            ObjectCategory.Bullet => 2u,
            _ => throw new InvalidOperationException(
                "Object extension '" + store.TypeId + "' has unsupported category " + store.Category + "."),
        };
        var probe = context.ProbeSubjectExists(kind, handle);
        switch (probe)
        {
            case SubjectExistsProbe.Alive:
                return;
            case SubjectExistsProbe.NoCallback:
                // Legacy host without SubjectExists: category registration and
                // handle shape are all that can be checked; keep the Round 55
                // behavior of allowing the lookup.
                return;
            case SubjectExistsProbe.Gone:
                throw new ArgumentException(
                    "Handle " + handle + " is not a live " + store.Category + "; object extension '"
                    + store.TypeId + "' (" + store.Category + ") cannot be created or accessed for it.",
                    nameof(handle));
            case SubjectExistsProbe.NoWorld:
            case SubjectExistsProbe.Refused:
            case SubjectExistsProbe.Error:
            default:
                throw new InvalidOperationException(
                    "Object extension '" + store.TypeId + "' for handle " + handle
                    + " could not confirm a live " + store.Category + " (host SubjectExists probe: "
                    + probe + ").");
        }
    }

    /// <summary>Diagnostics: number of live instances for extension <typeparamref name="T"/>.</summary>
    public int CountOf<T>() where T : OreoObjectExtension
    {
        if (!_storesByClrType.TryGetValue(typeof(T), out var store))
            return 0;
        return store.Count;
    }

    public void OnTechnoCreated(ulong handle, ExtensionContext context)
    {
        PrepareSubjectHook(context);
        var stores = _byCategory[(int)ObjectCategory.Techno];
        for (var i = 0; i < stores.Count; i++)
            stores[i].OnCreated(handle, context);
    }

    public void OnTechnoPut(ulong handle, ExtensionContext context)
    {
        PrepareSubjectHook(context);
        var stores = _byCategory[(int)ObjectCategory.Techno];
        for (var i = 0; i < stores.Count; i++)
            stores[i].OnPut(handle, context);
    }

    public void OnTechnoUpdate(ulong handle, long frame, ExtensionContext context)
    {
        PrepareUpdateHook(context, frame);
        var stores = _byCategory[(int)ObjectCategory.Techno];
        for (var i = 0; i < stores.Count; i++)
            stores[i].OnUpdate(handle, frame, context);
    }

    public void OnTechnoLateUpdate(ulong handle, long frame, ExtensionContext context)
    {
        PrepareUpdateHook(context, frame);
        var stores = _byCategory[(int)ObjectCategory.Techno];
        for (var i = 0; i < stores.Count; i++)
            stores[i].OnLateUpdate(handle, frame, context);
    }

    public void OnTechnoRemove(ulong handle, ExtensionContext context)
    {
        PrepareLifecycleHook(context);
        var stores = _byCategory[(int)ObjectCategory.Techno];
        for (var i = 0; i < stores.Count; i++)
            stores[i].OnRemove(handle, context);
    }

    public void OnAnimUpdate(ulong handle, long frame, ExtensionContext context)
    {
        PrepareUpdateHook(context, frame);
        var stores = _byCategory[(int)ObjectCategory.Anim];
        for (var i = 0; i < stores.Count; i++)
            stores[i].OnUpdate(handle, frame, context);
    }

    public void OnAnimLateUpdate(ulong handle, long frame, ExtensionContext context)
    {
        PrepareUpdateHook(context, frame);
        var stores = _byCategory[(int)ObjectCategory.Anim];
        for (var i = 0; i < stores.Count; i++)
            stores[i].OnLateUpdate(handle, frame, context);
    }

    public void OnBulletUpdate(ulong handle, long frame, ExtensionContext context)
    {
        PrepareUpdateHook(context, frame);
        var stores = _byCategory[(int)ObjectCategory.Bullet];
        for (var i = 0; i < stores.Count; i++)
            stores[i].OnUpdate(handle, frame, context);
    }

    public void OnBulletLateUpdate(ulong handle, long frame, ExtensionContext context)
    {
        PrepareUpdateHook(context, frame);
        var stores = _byCategory[(int)ObjectCategory.Bullet];
        for (var i = 0; i < stores.Count; i++)
            stores[i].OnLateUpdate(handle, frame, context);
    }

    public void OnBulletDetonate(ulong handle, ExtensionContext context)
    {
        PrepareLifecycleHook(context);
        var stores = _byCategory[(int)ObjectCategory.Bullet];
        for (var i = 0; i < stores.Count; i++)
            stores[i].OnDetonate(handle, context);
    }

    /// <summary>
    /// Hook 5 ObjectDestroyed: removes the handle from every category store
    /// that still owns an instance and whose category no longer contains the
    /// subject (checked through the Host SubjectExists callback so a handle
    /// collision between object kinds cannot delete a live instance).
    /// </summary>
    public void OnObjectDestroyed(ulong handle, ExtensionContext context)
    {
        PrepareLifecycleHook(context);
        for (var i = 0; i < _stores.Count; i++)
            _stores[i].OnDestroyed(handle, context);
    }

    /// <summary>FrameEnd safety sweep: only live handles for existing objects remain in the stores.</summary>
    public void OnFrameEnd(ExtensionContext context)
    {
        SyncEpochSeed(context);
        var frame = context.Frame;
        if (_awaitingRestoredTimeline)
        {
            // First committed frame after a successful ReadState: the restored
            // simulation's timeline is authoritative from here on, even though
            // it may be older than the frame the process last committed.
            _awaitingRestoredTimeline = false;
            _committedFrame = frame;
            _hasCommittedFrame = true;
            _timelineFrame = frame;
            _hasTimelineFrame = true;
        }
        else if (_hasCommittedFrame && frame <= _committedFrame)
        {
            // FrameEnd reports the 1-based committed tick. It is strictly
            // increasing inside one simulation, so a repeat/rewind means a new
            // simulation started in this process: drop every stale entry first.
            ResetForNewEpoch();
            _committedFrame = frame;
            _hasCommittedFrame = true;
            _timelineFrame = frame;
            _hasTimelineFrame = true;
        }
        else
        {
            _committedFrame = frame;
            _hasCommittedFrame = true;
            _timelineFrame = frame;
            _hasTimelineFrame = true;
        }
        for (var i = 0; i < _stores.Count; i++)
            _stores[i].Sweep(context);
    }

    /// <summary>Clears every store and instance (pack shutdown / scenario reset).</summary>
    public void Clear()
    {
        ResetForNewEpoch();
        _hasEpochSeed = false;
        _epochSeed = 0;
    }

    /// <summary>
    /// Round 62 (QA F6 / Round 55 M2 residual): deterministic scenario reset
    /// driven by the engine's monotonic scenario epoch rather than by observed
    /// hooks. The generated optional <c>oreo_ext_on_scenario_epoch</c> export
    /// calls this before any hook of a new real match/scenario can run, so a
    /// same-seed new match with colliding handles 1..N never receives the
    /// previous match's instances on tick 0/1, including Anim/Bullet-only
    /// packs (which never take the Put/Created vanished-subject path) and a
    /// previous simulation that never committed a FrameEnd.
    /// <para>
    /// Drops every per-object store/instance (fields, owner/type baselines,
    /// pending-sweep counters), the timeline high-water/committed frames, the
    /// restore-pending flag and the observed scenario-seed memory, so the next
    /// hook starts from an empty epoch and re-seeds from the host. A snapshot
    /// restore that the engine installs after this notification re-populates
    /// the stores through <see cref="ReadState"/> and re-arms
    /// <c>_awaitingRestoredTimeline</c>, so same-match save/load adoption keeps
    /// its restored state. The Round 57 heuristic checks remain in place for
    /// legacy packs whose runtime predates the epoch export.
    /// </para>
    /// </summary>
    public void ResetForScenario() => Clear();

    /// <summary>
    /// Round 59 (QA F1): captures the complete live object-extension state and
    /// timeline flags so a later outer-envelope rejection can roll back a
    /// committed OEXT read atomically. The returned token is independent of
    /// subsequent store commits; entries hold the same instance references
    /// (no hook runs between capture and rollback).
    /// </summary>
    public OreoObjectPackSnapshot CaptureSnapshot()
    {
        var states = new object[_stores.Count];
        for (var i = 0; i < _stores.Count; i++)
            states[i] = _stores[i].CaptureState();
        return new OreoObjectPackSnapshot
        {
            StoreStates = states,
            TimelineFrame = _timelineFrame,
            HasTimelineFrame = _hasTimelineFrame,
            CommittedFrame = _committedFrame,
            HasCommittedFrame = _hasCommittedFrame,
            AwaitingRestoredTimeline = _awaitingRestoredTimeline,
            EpochSeed = _epochSeed,
            HasEpochSeed = _hasEpochSeed,
        };
    }

    /// <summary>
    /// Round 59 (QA F1): atomically restores a snapshot taken by
    /// <see cref="CaptureSnapshot"/>: every store's entries and pending-sweep
    /// counters are replaced by their captured values and the epoch/timeline
    /// flags (including <c>_awaitingRestoredTimeline</c>) return to their
    /// pre-load values. The token remains reusable; restoring copies state
    /// rather than moving it.
    /// </summary>
    public void RestoreSnapshot(OreoObjectPackSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        if (snapshot.StoreStates.Length != _stores.Count)
            throw new InvalidOperationException("The object extension snapshot does not match this host's registered stores.");
        for (var i = 0; i < _stores.Count; i++)
            _stores[i].RestoreState(snapshot.StoreStates[i]);
        _timelineFrame = snapshot.TimelineFrame;
        _hasTimelineFrame = snapshot.HasTimelineFrame;
        _committedFrame = snapshot.CommittedFrame;
        _hasCommittedFrame = snapshot.HasCommittedFrame;
        _awaitingRestoredTimeline = snapshot.AwaitingRestoredTimeline;
        _epochSeed = snapshot.EpochSeed;
        _hasEpochSeed = snapshot.HasEpochSeed;
    }

    private void ClearStores()
    {
        for (var i = 0; i < _stores.Count; i++)
            _stores[i].Clear();
    }

    /// <summary>
    /// Drops all per-object state and forgets the current timeline so the next
    /// hook starts a fresh epoch. The observed scenario seed is retained.
    /// </summary>
    private void ResetForNewEpoch()
    {
        ClearStores();
        _timelineFrame = 0;
        _hasTimelineFrame = false;
        _committedFrame = 0;
        _hasCommittedFrame = false;
        _awaitingRestoredTimeline = false;
    }

    /// <summary>
    /// Compares the host's per-match scenario construction seed with the seed
    /// this host last observed. A different seed is a different match, so all
    /// entries from the previous match are discarded before the hook proceeds.
    /// After a successful ReadState the seed is adopted without clearing: a
    /// native player load may legitimately reseed the restored session after
    /// the OEXT section was restored.
    /// </summary>
    private bool SyncEpochSeed(ExtensionContext context)
    {
        if (!context.TryGetScenarioSeed(out var seed))
            return false;
        if (!_hasEpochSeed)
        {
            _epochSeed = seed;
            _hasEpochSeed = true;
            return false;
        }
        if (seed == _epochSeed)
            return false;
        if (_awaitingRestoredTimeline)
        {
            _epochSeed = seed;
            return false;
        }
        _epochSeed = seed;
        ResetForNewEpoch();
        return true;
    }

    /// <summary>
    /// Observes a frame reported by a subject/update hook. Inside one
    /// simulation the host-visible frame is monotonically non-decreasing (it
    /// lags the committed tick by one during a tick and jumps at FrameEnd); a
    /// smaller value is a rolled-back timeline, i.e. a new simulation.
    /// </summary>
    private void ObserveHookFrame(ExtensionContext context, long frame)
    {
        if (_awaitingRestoredTimeline)
        {
            // The first hooks of a restored simulation may still report the
            // previous timeline's last frame until the restored tick commits.
            // Adopt it provisionally; FrameEnd re-baselines authoritatively.
            _timelineFrame = frame;
            _hasTimelineFrame = true;
            return;
        }
        if (_hasTimelineFrame && frame < _timelineFrame)
        {
            ResetForNewEpoch();
            _timelineFrame = frame;
            _hasTimelineFrame = true;
            return;
        }
        if (!_hasTimelineFrame || frame > _timelineFrame)
        {
            _timelineFrame = frame;
            _hasTimelineFrame = true;
        }
    }

    private void PrepareUpdateHook(ExtensionContext context, long frame)
    {
        SyncEpochSeed(context);
        ObserveHookFrame(context, frame);
    }

    private void PrepareLifecycleHook(ExtensionContext context)
    {
        SyncEpochSeed(context);
        ObserveHookFrame(context, context.Frame);
    }

    /// <summary>
    /// Put/Created entry check. In addition to seed/frame evidence, a new
    /// simulation's world contains only its own freshly created objects: if an
    /// entry that was observed alive in the previous match no longer names an
    /// existing subject when this Put arrives, the stores belong to a previous
    /// match and are cleared before the Put is relayed. Entries that were
    /// never observed live (for example an orphan created by an Ext&lt;T&gt;
    /// probe) are ignored so legitimate in-match state is never discarded.
    /// </summary>
    private void PrepareSubjectHook(ExtensionContext context)
    {
        SyncEpochSeed(context);
        ObserveHookFrame(context, context.Frame);
        for (var i = 0; i < _stores.Count; i++)
        {
            if (!_stores[i].HasVanishedObservedSubject(context))
                continue;
            ResetForNewEpoch();
            break;
        }
    }

    private static readonly byte[] TrailerMagic = { (byte)'O', (byte)'E', (byte)'X', (byte)'T' };
    private const int TrailerVersion = 1;

    /// <summary>
    /// Writes the OEXT state section: magic, version, sorted type count, then
    /// for each type id (ordinal): id, version, schema, ascending handles with
    /// length-prefixed generated field data.
    /// </summary>
    public void WriteState(BinaryWriter writer)
    {
        ArgumentNullException.ThrowIfNull(writer);
        var ordered = new List<IStore>(_stores);
        ordered.Sort((left, right) => string.CompareOrdinal(left.TypeId, right.TypeId));
        writer.Write(TrailerMagic);
        writer.Write(TrailerVersion);
        writer.Write(ordered.Count);
        for (var i = 0; i < ordered.Count; i++)
            ordered[i].WriteState(writer);
    }

    /// <summary>
    /// Reads the OEXT state section written by <see cref="WriteState"/>.
    /// <para>
    /// Round 57 (QA M4): loading is atomic and strictly validated. Every type
    /// block is parsed into staging storage first (including each entry's
    /// generated fields and trailing-byte check); the live stores are swapped
    /// only after the whole section has been accepted. Round 59 (QA F1): outer
    /// envelope rollback is handled by the generated loader through
    /// <see cref="CaptureSnapshot"/> /
    /// <see cref="RestoreSnapshot"/> around this call; a rejection performed by
    /// the engine after this method returned success (for example a snapshot
    /// resource check) is outside this host's transaction and remains an
    /// engine-side boundary. Any malformed input
    /// (bad/truncated header, count/type/version/schema mismatch, unknown or
    /// duplicate type, negative/overlarge entry count, handle 0, duplicate
    /// handle, invalid LastType/LastOwner reference, negative/overlarge/truncated
    /// field data, trailing field bytes, malformed 7-bit string length or UTF-8)
    /// throws <see cref="InvalidDataException"/> and leaves every live entry
    /// exactly as it was, so a rejected snapshot cannot corrupt the running
    /// match. Low-level reader exceptions (<see cref="EndOfStreamException"/>,
    /// <see cref="IOException"/>, <see cref="FormatException"/>,
    /// <see cref="OverflowException"/>, <see cref="ArgumentException"/>, etc.)
    /// are wrapped in <see cref="InvalidDataException"/> so the generated
    /// loader maps them to VersionMismatch rather than Internal.
    /// </para>
    /// <para>
    /// The reader is positioned over the remaining pack state; this method
    /// consumes exactly the OEXT section it parses (the envelope owns any
    /// bytes that follow). A successful load marks the restored timeline so
    /// the first hooks of the restored simulation do not clear the loaded
    /// state when their frame numbers are older than the previous match's.
    /// </para>
    /// </summary>
    public void ReadState(BinaryReader reader)
    {
        ArgumentNullException.ThrowIfNull(reader);
        try
        {
            ReadAndCommitState(reader);
        }
        catch (InvalidDataException)
        {
            throw;
        }
        catch (Exception ex) when (IsMalformedStateException(ex))
        {
            throw new InvalidDataException("malformed object extension state: " + ex.Message, ex);
        }
        _awaitingRestoredTimeline = true;
    }

    private static bool IsMalformedStateException(Exception ex) =>
        ex is EndOfStreamException
            or IOException
            or FormatException
            or OverflowException
            or ArgumentException
            or ArithmeticException
            or NotSupportedException
            or InvalidCastException
            or IndexOutOfRangeException;

    private void ReadAndCommitState(BinaryReader reader)
    {
        var magic = ReadExactBytes(reader, TrailerMagic.Length, "object extension state header");
        for (var i = 0; i < TrailerMagic.Length; i++)
            if (magic[i] != TrailerMagic[i])
                throw new InvalidDataException("bad object extension state magic");
        var version = ReadInt32Checked(reader, "object extension state version");
        if (version != TrailerVersion)
            throw new InvalidDataException("unsupported object extension state version " + version);
        var count = ReadInt32Checked(reader, "object extension state type count");
        if (count < 0 || count != _stores.Count)
            throw new InvalidDataException("object extension state type count mismatch");
        // The stream layout is one complete [id, version, schema, entries...]
        // block per type, so each store's entries are consumed before the
        // next type header is read. Parse every block into staging storage
        // first; no live store is touched until the entire section is valid.
        var stagedStores = new IStore[count];
        var stagedStates = new object[count];
        var seen = new HashSet<string>(StringComparer.Ordinal);
        for (var i = 0; i < count; i++)
        {
            var id = ReadStateString(reader, "object extension type id");
            var typeVersion = ReadStateString(reader, "object extension type version");
            var schema = ReadInt32Checked(reader, "object extension schema");
            if (!_storesById.TryGetValue(id, out var store) || !seen.Add(id))
                throw new InvalidDataException("unknown or duplicate object extension type '" + id + "' in state");
            if (!string.Equals(store.Version, typeVersion, StringComparison.Ordinal) || store.Schema != schema)
                throw new InvalidDataException("object extension '" + id + "' version/schema mismatch");
            stagedStores[i] = store;
            stagedStates[i] = store.ParseState(reader);
        }
        // All-or-nothing swap. Dictionary clear/add of already parsed entries
        // cannot fail validation, so every store commits together.
        for (var i = 0; i < count; i++)
            stagedStores[i].CommitState(stagedStates[i]);
    }

    private static long RemainingBytes(BinaryReader reader)
    {
        var stream = reader.BaseStream;
        if (stream == null || !stream.CanSeek)
            return long.MaxValue;
        var remaining = stream.Length - stream.Position;
        return remaining < 0 ? 0 : remaining;
    }

    private static byte[] ReadExactBytes(BinaryReader reader, int count, string what)
    {
        if (count < 0 || RemainingBytes(reader) < count)
            throw new InvalidDataException("truncated " + what);
        var bytes = reader.ReadBytes(count);
        if (bytes.Length != count)
            throw new InvalidDataException("truncated " + what);
        return bytes;
    }

    private static int ReadInt32Checked(BinaryReader reader, string what)
    {
        if (RemainingBytes(reader) < sizeof(int))
            throw new InvalidDataException("truncated " + what);
        return reader.ReadInt32();
    }

    private static ulong ReadUInt64Checked(BinaryReader reader, string what)
    {
        if (RemainingBytes(reader) < sizeof(ulong))
            throw new InvalidDataException("truncated " + what);
        return reader.ReadUInt64();
    }

    /// <summary>Reads a BinaryWriter 7-bit length prefix without allocating.</summary>
    private static int Read7BitLength(BinaryReader reader, string what)
    {
        uint value = 0;
        for (var shift = 0; shift < 35; shift += 7)
        {
            if (RemainingBytes(reader) < 1)
                throw new InvalidDataException("truncated " + what + " length");
            var b = reader.ReadByte();
            if (shift == 28 && (b & 0xF0) != 0)
                throw new InvalidDataException("malformed 7-bit length prefix for " + what);
            value |= (uint)(b & 0x7F) << shift;
            if ((b & 0x80) == 0)
            {
                if (value > int.MaxValue)
                    throw new InvalidDataException("invalid length in " + what);
                return (int)value;
            }
        }
        throw new InvalidDataException("malformed 7-bit length prefix for " + what);
    }

    /// <summary>
    /// Bounded BinaryWriter string reader used for untrusted state strings.
    /// The declared byte length must fit the remaining stream before any
    /// buffer is allocated, and the bytes must be strictly valid UTF-8.
    /// </summary>
    private static string ReadStateString(BinaryReader reader, string what)
    {
        var length = Read7BitLength(reader, what);
        var remaining = RemainingBytes(reader);
        if (length > remaining)
            throw new InvalidDataException(
                "truncated " + what + " (declared " + length + " bytes, " + remaining + " remain)");
        var bytes = reader.ReadBytes(length);
        if (bytes.Length != length)
            throw new InvalidDataException("truncated " + what);
        try
        {
            return StrictUtf8.GetString(bytes);
        }
        catch (Exception ex) when (ex is DecoderFallbackException or ArgumentException)
        {
            throw new InvalidDataException("malformed UTF-8 in " + what, ex);
        }
    }

    private sealed class ObjectExtensionStore<T> : IStore
        where T : OreoObjectExtension, IOreoObjectExtensionState, new()
    {
        private sealed class Entry
        {
            public T Instance = null!;
            public ulong LastType;
            public ulong LastOwner;
        }

        private readonly Dictionary<ulong, Entry> _entries = new();
        private sealed class StoreState
        {
            public Dictionary<ulong, Entry> Entries = new();
            public Dictionary<ulong, int> UnconfirmedSweeps = new();
        }

        // Round 58 (QA m1): a FrameEnd sweep that cannot get a definitive
        // existence answer from a host that HAS the SubjectExists callback
        // (status 7 refused, or another error) is retried on the next sweep,
        // but only this many consecutive unconfirmed sweeps are tolerated
        // before the entry is removed conservatively. An alive answer, a
        // subject hook or any newer lifecycle evidence resets the count.
        internal const int MaxUnconfirmedSweeps = 3;
        private readonly Dictionary<ulong, int> _unconfirmedSweeps = new();
        private long _callbackFailures;

        public ObjectCategory Category { get; }
        public string TypeId { get; }
        public string Version { get; }
        public int Schema { get; }
        public bool ResetOnConvert { get; }

        public int Count => _entries.Count;
        public long CallbackFailures => _callbackFailures;

        public bool Contains(ulong handle) => _entries.ContainsKey(handle);

        public ObjectExtensionStore(ObjectCategory category, string typeId, string version, int schema, bool resetOnConvert)
        {
            Category = category;
            TypeId = typeId;
            Version = version;
            Schema = schema;
            ResetOnConvert = resetOnConvert;
        }

        private int ExistsKind => Category switch
        {
            ObjectCategory.Techno => 0,
            ObjectCategory.Anim => 1,
            ObjectCategory.Bullet => 2,
            _ => -1,
        };

        public T GetOrCreate(ulong handle)
        {
            if (!_entries.TryGetValue(handle, out var entry))
            {
                entry = new Entry { Instance = new T { Handle = handle } };
                _entries.Add(handle, entry);
            }
            return entry.Instance;
        }

        private Entry GetOrCreateEntry(ulong handle)
        {
            // Reaching a subject hook is evidence that the subject is live in
            // this category right now: clear any pending unconfirmed sweeps.
            _unconfirmedSweeps.Remove(handle);
            if (!_entries.TryGetValue(handle, out var entry))
            {
                entry = new Entry { Instance = new T { Handle = handle } };
                _entries.Add(handle, entry);
            }
            return entry;
        }

        private void ObserveIdentity(Entry entry, ulong handle, ExtensionContext context)
        {
            if (context.TryGetProperty(handle, OreoProperty.Type, out var typeValue))
            {
                var newType = unchecked((ulong)typeValue);
                if (newType != 0)
                {
                    if (entry.LastType == 0)
                    {
                        entry.LastType = newType;
                    }
                    else if (entry.LastType != newType)
                    {
                        var oldType = entry.LastType;
                        entry.LastType = newType;
                        if (ResetOnConvert)
                            entry.Instance = new T { Handle = handle };
                        try
                        {
                            entry.Instance.OnConvert(oldType, newType, context);
                        }
                        catch (Exception ex) when (!IsFatalCallbackException(ex))
                        {
                            ReportCallbackFailure(context, "OnConvert", handle, ex);
                        }
                    }
                }
            }
            if (context.TryGetProperty(handle, OreoProperty.Owner, out var ownerValue))
            {
                var rawOwner = unchecked((ulong)ownerValue);
                if (rawOwner != 0)
                {
                    if (entry.LastOwner == 0)
                    {
                        entry.LastOwner = rawOwner;
                    }
                    else if (entry.LastOwner != rawOwner)
                    {
                        var oldOwner = unchecked((ulong)OreoRawEncoding.DecodeHouseIndex(unchecked((long)entry.LastOwner)));
                        var newOwner = unchecked((ulong)OreoRawEncoding.DecodeHouseIndex(unchecked((long)rawOwner)));
                        entry.LastOwner = rawOwner;
                        try
                        {
                            entry.Instance.OnOwnerChanged(oldOwner, newOwner, context);
                        }
                        catch (Exception ex) when (!IsFatalCallbackException(ex))
                        {
                            ReportCallbackFailure(context, "OnOwnerChanged", handle, ex);
                        }
                    }
                }
            }
        }

        private static void InvokeUpdate(T instance, ObjectCategory category, long frame, ExtensionContext context)
        {
            switch (category)
            {
                case ObjectCategory.Techno: instance.OnTechnoUpdate(frame, context); break;
                case ObjectCategory.Anim: instance.OnAnimUpdate(frame, context); break;
                case ObjectCategory.Bullet: instance.OnBulletUpdate(frame, context); break;
            }
        }

        private static void InvokeLateUpdate(T instance, ObjectCategory category, long frame, ExtensionContext context)
        {
            switch (category)
            {
                case ObjectCategory.Techno: instance.OnTechnoLateUpdate(frame, context); break;
                case ObjectCategory.Anim: instance.OnAnimLateUpdate(frame, context); break;
                case ObjectCategory.Bullet: instance.OnBulletLateUpdate(frame, context); break;
            }
        }

        private static void InvokeRemove(T instance, ObjectCategory category, ExtensionContext context)
        {
            switch (category)
            {
                case ObjectCategory.Techno: instance.OnTechnoRemove(context); break;
                case ObjectCategory.Anim: instance.OnAnimRemove(context); break;
                case ObjectCategory.Bullet: instance.OnBulletRemove(context); break;
            }
        }

        private static void InvokeDestroyed(T instance, ObjectCategory category, ExtensionContext context)
        {
            switch (category)
            {
                case ObjectCategory.Techno: instance.OnTechnoDestroyed(context); break;
                case ObjectCategory.Anim: instance.OnAnimRemove(context); break;
                case ObjectCategory.Bullet: instance.OnBulletRemove(context); break;
            }
        }

        // ------------------------------------------------------------------
        // Round 62: per-instance / per-extension callback exception isolation.
        //
        // Every mod-authored callback invocation below is wrapped so that an
        // exception thrown by one extension instance is contained at this
        // store's boundary: it is counted and logged with the extension type
        // id, owning category, object handle, hook name and exception
        // type/message, the remaining extensions registered for the same
        // handle and the remaining objects of the hook still run, and the
        // generated relay returns success instead of Internal. A contained
        // failure does not roll back field mutations the failing callback made
        // before throwing (there is no generic way to snapshot arbitrary
        // managed fields); it never touches another store's entries.
        //
        // Policy is fail-open for the hook with an explicit error log and
        // failure counter: the failing instance stays live so a transient bug
        // can recover on a later frame. Fatal runtime errors (OOM, stack
        // overflow, access violation) are NOT caught here and still propagate
        // to the generated dispatch's catch (status Internal). Removal hooks
        // keep their existing finally cleanup, so a throwing On*Remove still
        // removes the dying entry.
        // ------------------------------------------------------------------
        private static bool IsFatalCallbackException(Exception ex) =>
            ex is OutOfMemoryException or StackOverflowException or AccessViolationException;

        private void ReportCallbackFailure(ExtensionContext context, string hook, ulong handle, Exception ex)
        {
            _callbackFailures++;
            try
            {
                context.Log("[OreoObjectExtension] callback failed and was contained: type='" + TypeId + "' category="
                    + Category + " handle=" + handle + " hook=" + hook + " frame=" + context.Frame
                    + " error=" + ex.GetType().FullName + ": " + ex.Message);
            }
            catch (Exception logError) when (!IsFatalCallbackException(logError))
            {
                // Diagnostics must never turn a contained callback failure into a hook failure
                // (for example a host whose Log callback is unavailable or misbehaves).
            }
        }

        private static string UpdateHookName(ObjectCategory category) => category switch
        {
            ObjectCategory.Techno => "OnTechnoUpdate",
            ObjectCategory.Anim => "OnAnimUpdate",
            ObjectCategory.Bullet => "OnBulletUpdate",
            _ => "OnUpdate",
        };

        private static string LateUpdateHookName(ObjectCategory category) => category switch
        {
            ObjectCategory.Techno => "OnTechnoLateUpdate",
            ObjectCategory.Anim => "OnAnimLateUpdate",
            ObjectCategory.Bullet => "OnBulletLateUpdate",
            _ => "OnLateUpdate",
        };

        private static string RemoveHookName(ObjectCategory category) => category switch
        {
            ObjectCategory.Techno => "OnTechnoRemove",
            ObjectCategory.Anim => "OnAnimRemove",
            ObjectCategory.Bullet => "OnBulletRemove",
            _ => "OnRemove",
        };

        private static string DestroyedHookName(ObjectCategory category) => category switch
        {
            ObjectCategory.Techno => "OnTechnoDestroyed",
            ObjectCategory.Anim => "OnAnimRemove",
            ObjectCategory.Bullet => "OnBulletRemove",
            _ => "OnDestroyed",
        };

        public void OnCreated(ulong handle, ExtensionContext context)
        {
            var entry = GetOrCreateEntry(handle);
            try
            {
                entry.Instance.OnTechnoCreated(context);
            }
            catch (Exception ex) when (!IsFatalCallbackException(ex))
            {
                ReportCallbackFailure(context, "OnTechnoCreated", handle, ex);
            }
        }

        public void OnPut(ulong handle, ExtensionContext context)
        {
            var entry = GetOrCreateEntry(handle);
            // Record the type/owner observation baseline at Put as well, so a
            // conversion or owner change before the first update is still
            // reported. First observation is silent.
            if (Category == ObjectCategory.Techno)
                ObserveIdentity(entry, handle, context);
            try
            {
                entry.Instance.OnTechnoPut(context);
            }
            catch (Exception ex) when (!IsFatalCallbackException(ex))
            {
                ReportCallbackFailure(context, "OnTechnoPut", handle, ex);
            }
        }

        public void OnUpdate(ulong handle, long frame, ExtensionContext context)
        {
            var entry = GetOrCreateEntry(handle);
            if (Category == ObjectCategory.Techno)
                ObserveIdentity(entry, handle, context);
            try
            {
                InvokeUpdate(entry.Instance, Category, frame, context);
            }
            catch (Exception ex) when (!IsFatalCallbackException(ex))
            {
                ReportCallbackFailure(context, UpdateHookName(Category), handle, ex);
            }
        }

        public void OnLateUpdate(ulong handle, long frame, ExtensionContext context)
        {
            if (!_entries.TryGetValue(handle, out var entry))
                return;
            _unconfirmedSweeps.Remove(handle);
            if (Category == ObjectCategory.Techno)
                ObserveIdentity(entry, handle, context);
            try
            {
                InvokeLateUpdate(entry.Instance, Category, frame, context);
            }
            catch (Exception ex) when (!IsFatalCallbackException(ex))
            {
                ReportCallbackFailure(context, LateUpdateHookName(Category), handle, ex);
            }
        }

        public void OnDetonate(ulong handle, ExtensionContext context)
        {
            if (!_entries.TryGetValue(handle, out var entry))
                return;
            _unconfirmedSweeps.Remove(handle);
            try
            {
                entry.Instance.OnBulletDetonate(context);
            }
            catch (Exception ex) when (!IsFatalCallbackException(ex))
            {
                ReportCallbackFailure(context, "OnBulletDetonate", handle, ex);
            }
        }

        public void OnRemove(ulong handle, ExtensionContext context)
        {
            if (!_entries.TryGetValue(handle, out var entry))
                return;
            try
            {
                InvokeRemove(entry.Instance, Category, context);
            }
            catch (Exception ex) when (!IsFatalCallbackException(ex))
            {
                ReportCallbackFailure(context, RemoveHookName(Category), handle, ex);
            }
            finally
            {
                _unconfirmedSweeps.Remove(handle);
                _entries.Remove(handle);
            }
        }

        public void OnDestroyed(ulong handle, ExtensionContext context)
        {
            if (!_entries.TryGetValue(handle, out var entry))
                return;
            // A handle can collide between object kinds; keep this category's
            // instance only when the host definitively confirms the subject is
            // still alive in this category. A definitive "gone" (0), "no world"
            // (2), a refused/failed probe (7/negative) or a legacy host without
            // the callback all remove the entry: this hook names a specific
            // destroyed subject, so unknown is not a reason to keep stale state
            // (Round 58 QA m1: status 2/7 used to be misread as alive).
            if (context.ProbeSubjectExists((uint)ExistsKind, handle) == SubjectExistsProbe.Alive)
                return;
            try
            {
                InvokeDestroyed(entry.Instance, Category, context);
            }
            catch (Exception ex) when (!IsFatalCallbackException(ex))
            {
                ReportCallbackFailure(context, DestroyedHookName(Category), handle, ex);
            }
            finally
            {
                _unconfirmedSweeps.Remove(handle);
                _entries.Remove(handle);
            }
        }

        public void Sweep(ExtensionContext context)
        {
            if (_entries.Count == 0)
            {
                _unconfirmedSweeps.Clear();
                return;
            }
            List<ulong>? dead = null;
            foreach (var handle in _entries.Keys)
            {
                var probe = context.ProbeSubjectExists((uint)ExistsKind, handle);
                switch (probe)
                {
                    case SubjectExistsProbe.Alive:
                        _unconfirmedSweeps.Remove(handle);
                        continue;
                    case SubjectExistsProbe.NoCallback:
                        // Older hosts without SubjectExists keep the instance
                        // rather than dropping it on missing information.
                        continue;
                    case SubjectExistsProbe.Gone:
                    case SubjectExistsProbe.NoWorld:
                        // Definitive absence (0), or no world installed (2):
                        // the stored subject cannot be alive in this world.
                        _unconfirmedSweeps.Remove(handle);
                        (dead ??= new List<ulong>()).Add(handle);
                        continue;
                    default:
                        // Refused (7) or another error from a host that has the
                        // callback: may be transient (over-deep hook nesting),
                        // so retry on the next FrameEnd, but never keep stale
                        // state forever: remove after MaxUnconfirmedSweeps
                        // consecutive unconfirmed sweeps.
                        var misses = _unconfirmedSweeps.TryGetValue(handle, out var prior) ? prior + 1 : 1;
                        if (misses >= MaxUnconfirmedSweeps)
                        {
                            _unconfirmedSweeps.Remove(handle);
                            (dead ??= new List<ulong>()).Add(handle);
                        }
                        else
                        {
                            _unconfirmedSweeps[handle] = misses;
                        }
                        continue;
                }
            }
            if (dead == null)
                return;
            for (var i = 0; i < dead.Count; i++)
            {
                var handle = dead[i];
                if (!_entries.TryGetValue(handle, out var entry))
                    continue;
                try
                {
                    InvokeDestroyed(entry.Instance, Category, context);
                }
                catch (Exception ex) when (!IsFatalCallbackException(ex))
                {
                    ReportCallbackFailure(context, DestroyedHookName(Category), handle, ex);
                }
                finally
                {
                    _unconfirmedSweeps.Remove(handle);
                    _entries.Remove(handle);
                }
            }
        }

        public void WriteState(BinaryWriter writer)
        {
            writer.Write(TypeId);
            writer.Write(Version);
            writer.Write(Schema);
            var handles = new List<ulong>(_entries.Keys);
            handles.Sort();
            writer.Write(handles.Count);
            for (var i = 0; i < handles.Count; i++)
            {
                var handle = handles[i];
                var entry = _entries[handle];
                using var buffer = new MemoryStream();
                using (var fields = new BinaryWriter(buffer, Encoding.UTF8, leaveOpen: true))
                {
                    ((IOreoObjectExtensionState)entry.Instance).WriteFields(fields);
                }
                var bytes = buffer.ToArray();
                writer.Write(handle);
                writer.Write(entry.LastType);
                writer.Write(entry.LastOwner);
                writer.Write(bytes.Length);
                writer.Write(bytes);
            }
        }

        /// <summary>
        /// True when an entry that was observed alive (a Techno entry with a
        /// recorded engine type/owner baseline) no longer names an existing
        /// subject in the current world. A new simulation's world cannot
        /// contain the previous match's objects, so this is used at Put time to
        /// discard the previous match's stores before any handle is reused.
        /// </summary>
        public bool HasVanishedObservedSubject(ExtensionContext context)
        {
            // Only Techno entries record ObserveIdentity baselines.
            if (Category != ObjectCategory.Techno || _entries.Count == 0)
                return false;
            foreach (var pair in _entries)
            {
                var entry = pair.Value;
                if (entry.LastType == 0 && entry.LastOwner == 0)
                    continue;
                switch (context.ProbeSubjectExists((uint)ExistsKind, pair.Key))
                {
                    case SubjectExistsProbe.Gone:
                    case SubjectExistsProbe.NoWorld:
                        return true;
                }
            }
            return false;
        }

        private void ValidateObservedIdentity(ulong lastType, ulong lastOwner)
        {
            if (Category != ObjectCategory.Techno)
            {
                // Anim/Bullet entries never observe Type/Owner; the writer
                // always emits the zero sentinels for them.
                if (lastType != 0 || lastOwner != 0)
                    throw new InvalidDataException("unexpected observed identity in non-Techno object extension '" + TypeId + "'");
                return;
            }
            if (lastType != 0 && !IsValidTypeReference(lastType))
                throw new InvalidDataException("invalid observed type reference in object extension '" + TypeId + "'");
            if (lastOwner != 0 && !IsValidHouseReference(lastOwner))
                throw new InvalidDataException("invalid observed owner reference in object extension '" + TypeId + "'");
        }

        /// <summary>
        /// Parses this type's entry block into a fresh staging dictionary.
        /// The live <see cref="_entries"/> are not modified, so a failure while
        /// parsing any entry (including the generated ReadFields/trailing-byte
        /// check) leaves the running match's state untouched.
        /// </summary>
        public object ParseState(BinaryReader reader)
        {
            const int MinimumEntryBytes = sizeof(ulong) + sizeof(ulong) + sizeof(ulong) + sizeof(int);
            var count = ReadInt32Checked(reader, "entry count for object extension '" + TypeId + "'");
            if (count < 0)
                throw new InvalidDataException("negative object extension entry count for '" + TypeId + "'");
            var remaining = RemainingBytes(reader);
            if (count > remaining / MinimumEntryBytes)
                throw new InvalidDataException(
                    "object extension entry count " + count + " exceeds the remaining state for '" + TypeId + "'");
            var parsed = new Dictionary<ulong, Entry>(count);
            for (var i = 0; i < count; i++)
            {
                var handle = ReadUInt64Checked(reader, "handle for object extension '" + TypeId + "'");
                if (handle == 0)
                    throw new InvalidDataException("invalid handle 0 in object extension '" + TypeId + "'");
                var lastType = ReadUInt64Checked(reader, "observed type for object extension '" + TypeId + "'");
                var lastOwner = ReadUInt64Checked(reader, "observed owner for object extension '" + TypeId + "'");
                ValidateObservedIdentity(lastType, lastOwner);
                var length = ReadInt32Checked(reader, "field data length for object extension '" + TypeId + "'");
                if (length < 0 || length > RemainingBytes(reader))
                    throw new InvalidDataException("invalid field data length in object extension '" + TypeId + "'");
                var bytes = reader.ReadBytes(length);
                if (bytes.Length != length)
                    throw new InvalidDataException("truncated object extension field data for '" + TypeId + "'");
                var instance = new T { Handle = handle };
                using (var buffer = new MemoryStream(bytes, false))
                using (var fields = new BinaryReader(buffer, Encoding.UTF8, leaveOpen: true))
                {
                    ((IOreoObjectExtensionState)instance).ReadFields(fields);
                    if (buffer.Position != length)
                        throw new InvalidDataException("trailing object extension field data for '" + TypeId + "'");
                }
                if (!parsed.TryAdd(handle, new Entry { Instance = instance, LastType = lastType, LastOwner = lastOwner }))
                    throw new InvalidDataException("duplicate handle " + handle + " in object extension '" + TypeId + "'");
            }
            return parsed;
        }

        public void CommitState(object parsed)
        {
            var entries = (Dictionary<ulong, Entry>)parsed;
            ReplaceEntries(entries, null);
        }

        public object CaptureState()
        {
            var state = new StoreState();
            foreach (var pair in _entries)
            {
                state.Entries.Add(pair.Key, new Entry
                {
                    Instance = pair.Value.Instance,
                    LastType = pair.Value.LastType,
                    LastOwner = pair.Value.LastOwner,
                });
            }
            foreach (var pair in _unconfirmedSweeps)
                state.UnconfirmedSweeps.Add(pair.Key, pair.Value);
            return state;
        }

        public void RestoreState(object captured)
        {
            var state = (StoreState)captured;
            var entries = new Dictionary<ulong, Entry>(state.Entries.Count);
            foreach (var pair in state.Entries)
            {
                entries.Add(pair.Key, new Entry
                {
                    Instance = pair.Value.Instance,
                    LastType = pair.Value.LastType,
                    LastOwner = pair.Value.LastOwner,
                });
            }
            ReplaceEntries(entries, state.UnconfirmedSweeps);
        }

        private void ReplaceEntries(Dictionary<ulong, Entry> entries, Dictionary<ulong, int>? sweeps)
        {
            _entries.Clear();
            _unconfirmedSweeps.Clear();
            foreach (var pair in entries)
                _entries.Add(pair.Key, pair.Value);
            if (sweeps != null)
            {
                foreach (var pair in sweeps)
                    _unconfirmedSweeps.Add(pair.Key, pair.Value);
            }
        }

        public void Clear()
        {
            _entries.Clear();
            _unconfirmedSweeps.Clear();
        }
    }
}

public sealed unsafe partial class ExtensionContext
{
    /// <summary>
    /// Returns (creating on first access) the per-object extension instance of
    /// <typeparamref name="T"/> for <paramref name="handle"/>. The instance is
    /// owned by this pack's generated runtime; no dictionary or driver
    /// component is needed.
    /// <para>
    /// Round 58 (QA m7): <typeparamref name="T"/> must be registered for this
    /// pack and <paramref name="handle"/> must be a non-zero untagged engine
    /// stable object handle. When the host provides SubjectExists, the handle
    /// must also currently be alive in <typeparamref name="T"/>'s registered
    /// category to create a new instance; an instance that already exists in
    /// <typeparamref name="T"/>'s own store is returned as-is so cleanup
    /// callbacks can still read it before removal. A dead/foreign handle with
    /// no existing instance throws <see cref="ArgumentException"/> and a
    /// handle that collides with a different kind is resolved only for its
    /// own category (an Anim handle is never accepted for a Techno extension
    /// and vice versa), so no orphan entry is created and another kind's
    /// instance is never returned. A host that cannot answer (no world /
    /// refused / error) throws <see cref="InvalidOperationException"/> when
    /// no instance exists yet; a legacy host without the callback is checked
    /// by category and handle shape only. Wrong-category access through
    /// <see cref="Techno.Ext{T}"/> throws <see cref="InvalidOperationException"/>.
    /// </para>
    /// </summary>
    public T Ext<T>(ulong handle) where T : OreoObjectExtension
    {
        var host = ObjectHost ?? throw new InvalidOperationException(
            "ExtensionContext.Ext<T> is unavailable: this context is not attached to a pack with [OreoObjectExtension] registrations.");
        return host.Ext<T>(handle, this);
    }
}

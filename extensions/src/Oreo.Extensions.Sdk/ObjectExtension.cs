using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace Oreo.Extensions;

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
        void OnCreated(ulong handle, ExtensionContext context);
        void OnPut(ulong handle, ExtensionContext context);
        void OnUpdate(ulong handle, long frame, ExtensionContext context);
        void OnLateUpdate(ulong handle, long frame, ExtensionContext context);
        void OnDetonate(ulong handle, ExtensionContext context);
        void OnRemove(ulong handle, ExtensionContext context);
        void OnDestroyed(ulong handle, ExtensionContext context);
        void Sweep(ExtensionContext context);
        void WriteState(BinaryWriter writer);
        void ReadState(BinaryReader reader);
        void Clear();
    }

    private readonly List<IStore> _stores = new();
    private readonly Dictionary<string, IStore> _storesById = new(StringComparer.Ordinal);
    private readonly Dictionary<Type, IStore> _storesByClrType = new();
    private readonly Dictionary<Type, Func<ulong, OreoObjectExtension>> _accessors = new();
    private readonly List<IStore>[] _byCategory = { new(), new(), new() };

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

    /// <summary>Returns (creating on first access) the per-handle instance of extension <typeparamref name="T"/>.</summary>
    public T Ext<T>(ulong handle) where T : OreoObjectExtension
    {
        if (handle == 0)
            throw new ArgumentOutOfRangeException(nameof(handle), "Object handle 0 is not a valid object extension key.");
        if (!_accessors.TryGetValue(typeof(T), out var accessor))
            throw new InvalidOperationException("Object extension type '" + typeof(T).Name + "' is not registered in this pack.");
        return (T)accessor(handle);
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
        var stores = _byCategory[(int)ObjectCategory.Techno];
        for (var i = 0; i < stores.Count; i++)
            stores[i].OnCreated(handle, context);
    }

    public void OnTechnoPut(ulong handle, ExtensionContext context)
    {
        var stores = _byCategory[(int)ObjectCategory.Techno];
        for (var i = 0; i < stores.Count; i++)
            stores[i].OnPut(handle, context);
    }

    public void OnTechnoUpdate(ulong handle, long frame, ExtensionContext context)
    {
        var stores = _byCategory[(int)ObjectCategory.Techno];
        for (var i = 0; i < stores.Count; i++)
            stores[i].OnUpdate(handle, frame, context);
    }

    public void OnTechnoLateUpdate(ulong handle, long frame, ExtensionContext context)
    {
        var stores = _byCategory[(int)ObjectCategory.Techno];
        for (var i = 0; i < stores.Count; i++)
            stores[i].OnLateUpdate(handle, frame, context);
    }

    public void OnTechnoRemove(ulong handle, ExtensionContext context)
    {
        var stores = _byCategory[(int)ObjectCategory.Techno];
        for (var i = 0; i < stores.Count; i++)
            stores[i].OnRemove(handle, context);
    }

    public void OnAnimUpdate(ulong handle, long frame, ExtensionContext context)
    {
        var stores = _byCategory[(int)ObjectCategory.Anim];
        for (var i = 0; i < stores.Count; i++)
            stores[i].OnUpdate(handle, frame, context);
    }

    public void OnAnimLateUpdate(ulong handle, long frame, ExtensionContext context)
    {
        var stores = _byCategory[(int)ObjectCategory.Anim];
        for (var i = 0; i < stores.Count; i++)
            stores[i].OnLateUpdate(handle, frame, context);
    }

    public void OnBulletUpdate(ulong handle, long frame, ExtensionContext context)
    {
        var stores = _byCategory[(int)ObjectCategory.Bullet];
        for (var i = 0; i < stores.Count; i++)
            stores[i].OnUpdate(handle, frame, context);
    }

    public void OnBulletLateUpdate(ulong handle, long frame, ExtensionContext context)
    {
        var stores = _byCategory[(int)ObjectCategory.Bullet];
        for (var i = 0; i < stores.Count; i++)
            stores[i].OnLateUpdate(handle, frame, context);
    }

    public void OnBulletDetonate(ulong handle, ExtensionContext context)
    {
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
        for (var i = 0; i < _stores.Count; i++)
            _stores[i].OnDestroyed(handle, context);
    }

    /// <summary>FrameEnd safety sweep: only live handles for existing objects remain in the stores.</summary>
    public void OnFrameEnd(ExtensionContext context)
    {
        for (var i = 0; i < _stores.Count; i++)
            _stores[i].Sweep(context);
    }

    /// <summary>Clears every store and instance (pack shutdown / scenario reset).</summary>
    public void Clear()
    {
        for (var i = 0; i < _stores.Count; i++)
            _stores[i].Clear();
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

    /// <summary>Reads the OEXT state section written by <see cref="WriteState"/>.</summary>
    public void ReadState(BinaryReader reader)
    {
        ArgumentNullException.ThrowIfNull(reader);
        var magic = reader.ReadBytes(TrailerMagic.Length);
        if (magic.Length != TrailerMagic.Length)
            throw new InvalidDataException("truncated object extension state header");
        for (var i = 0; i < TrailerMagic.Length; i++)
            if (magic[i] != TrailerMagic[i])
                throw new InvalidDataException("bad object extension state magic");
        var version = reader.ReadInt32();
        if (version != TrailerVersion)
            throw new InvalidDataException("unsupported object extension state version " + version);
        var count = reader.ReadInt32();
        if (count < 0 || count != _stores.Count)
            throw new InvalidDataException("object extension state type count mismatch");
        // The stream layout is one complete [id, version, schema, entries...]
        // block per type, so each store's entries are consumed before the
        // next type header is read.
        for (var i = 0; i < _stores.Count; i++)
            _stores[i].Clear();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        for (var i = 0; i < count; i++)
        {
            var id = reader.ReadString();
            var typeVersion = reader.ReadString();
            var schema = reader.ReadInt32();
            if (!_storesById.TryGetValue(id, out var store) || !seen.Add(id))
                throw new InvalidDataException("unknown or duplicate object extension type '" + id + "' in state");
            if (!string.Equals(store.Version, typeVersion, StringComparison.Ordinal) || store.Schema != schema)
                throw new InvalidDataException("object extension '" + id + "' version/schema mismatch");
            store.ReadState(reader);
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

        public ObjectCategory Category { get; }
        public string TypeId { get; }
        public string Version { get; }
        public int Schema { get; }
        public bool ResetOnConvert { get; }

        public int Count => _entries.Count;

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
                        entry.Instance.OnConvert(oldType, newType, context);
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
                        entry.Instance.OnOwnerChanged(oldOwner, newOwner, context);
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

        public void OnCreated(ulong handle, ExtensionContext context)
        {
            var entry = GetOrCreateEntry(handle);
            entry.Instance.OnTechnoCreated(context);
        }

        public void OnPut(ulong handle, ExtensionContext context)
        {
            var entry = GetOrCreateEntry(handle);
            // Record the type/owner observation baseline at Put as well, so a
            // conversion or owner change before the first update is still
            // reported. First observation is silent.
            if (Category == ObjectCategory.Techno)
                ObserveIdentity(entry, handle, context);
            entry.Instance.OnTechnoPut(context);
        }

        public void OnUpdate(ulong handle, long frame, ExtensionContext context)
        {
            var entry = GetOrCreateEntry(handle);
            if (Category == ObjectCategory.Techno)
                ObserveIdentity(entry, handle, context);
            InvokeUpdate(entry.Instance, Category, frame, context);
        }

        public void OnLateUpdate(ulong handle, long frame, ExtensionContext context)
        {
            if (!_entries.TryGetValue(handle, out var entry))
                return;
            if (Category == ObjectCategory.Techno)
                ObserveIdentity(entry, handle, context);
            InvokeLateUpdate(entry.Instance, Category, frame, context);
        }

        public void OnDetonate(ulong handle, ExtensionContext context)
        {
            if (!_entries.TryGetValue(handle, out var entry))
                return;
            entry.Instance.OnBulletDetonate(context);
        }

        public void OnRemove(ulong handle, ExtensionContext context)
        {
            if (!_entries.TryGetValue(handle, out var entry))
                return;
            try
            {
                InvokeRemove(entry.Instance, Category, context);
            }
            finally
            {
                _entries.Remove(handle);
            }
        }

        public void OnDestroyed(ulong handle, ExtensionContext context)
        {
            if (!_entries.TryGetValue(handle, out var entry))
                return;
            // A handle can collide between object kinds; only clear this
            // category's instance when the subject no longer exists there (or
            // when the host cannot tell us).
            if (context.TrySubjectExists((uint)ExistsKind, handle, out var exists) && exists)
                return;
            try
            {
                InvokeDestroyed(entry.Instance, Category, context);
            }
            finally
            {
                _entries.Remove(handle);
            }
        }

        public void Sweep(ExtensionContext context)
        {
            if (_entries.Count == 0)
                return;
            List<ulong>? dead = null;
            foreach (var handle in _entries.Keys)
            {
                // Older hosts without SubjectExists keep the instance rather
                // than dropping it on missing information.
                if (!context.TrySubjectExists((uint)ExistsKind, handle, out var exists) || exists)
                    continue;
                (dead ??= new List<ulong>()).Add(handle);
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
                finally
                {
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

        public void ReadState(BinaryReader reader)
        {
            var count = reader.ReadInt32();
            if (count < 0)
                throw new InvalidDataException("negative object extension entry count for '" + TypeId + "'");
            for (var i = 0; i < count; i++)
            {
                var handle = reader.ReadUInt64();
                if (handle == 0)
                    throw new InvalidDataException("invalid handle 0 in object extension '" + TypeId + "'");
                var lastType = reader.ReadUInt64();
                var lastOwner = reader.ReadUInt64();
                var length = reader.ReadInt32();
                if (length < 0 || length > reader.BaseStream.Length - reader.BaseStream.Position)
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
                if (!_entries.TryAdd(handle, new Entry { Instance = instance, LastType = lastType, LastOwner = lastOwner }))
                    throw new InvalidDataException("duplicate handle " + handle + " in object extension '" + TypeId + "'");
            }
        }

        public void Clear() => _entries.Clear();
    }
}

public sealed unsafe partial class ExtensionContext
{
    /// <summary>
    /// Returns (creating on first access) the per-object extension instance of
    /// <typeparamref name="T"/> for <paramref name="handle"/>. The instance is
    /// owned by this pack's generated runtime; no dictionary or driver
    /// component is needed.
    /// </summary>
    public T Ext<T>(ulong handle) where T : OreoObjectExtension
    {
        var host = ObjectHost ?? throw new InvalidOperationException(
            "ExtensionContext.Ext<T> is unavailable: this context is not attached to a pack with [OreoObjectExtension] registrations.");
        return host.Ext<T>(handle);
    }
}

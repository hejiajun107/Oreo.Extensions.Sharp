using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace Oreo.Extensions;

/// <summary>
/// L3 instance-level script base: attached to a concrete handle (Techno, Anim,
/// Bullet, ...) and owning per-instance state plus lifecycle callbacks.
/// MVP: components own a <see cref="ScriptManager"/> and route existing hooks.
/// </summary>
public abstract class OreoScript
{
    public ulong Handle { get; internal set; }
    public ulong LastType { get; internal set; }
    public ulong LastOwner { get; internal set; }
    // Round 52: owner registration index 0 is a valid owner, so LastOwner==0
    // cannot double as the "not observed yet" sentinel after typed migration.
    internal bool OwnerSeen { get; set; }
    public abstract string ScriptId { get; }

    public virtual void OnAttach(ExtensionContext context) { }
    public virtual void OnUpdate(long frame, ExtensionContext context) { }
    public virtual void OnLateUpdate(long frame, ExtensionContext context) { }
    public virtual void OnLaunch(ulong house, ulong superType, ulong cell, ExtensionContext context) { }
    public virtual void OnConvert(ulong oldType, ulong newType, ExtensionContext context) { }
    public virtual void OnOwnerChanged(ulong oldOwner, ulong newOwner, ExtensionContext context) { }
    public virtual void OnRemove(ExtensionContext context) { }
    public virtual void WriteState(BinaryWriter writer) { }
    public virtual void ReadState(BinaryReader reader) { }
}

/// <summary>
/// Deterministic instance registry keyed by handle and then by script id
/// (ordinal). Scripts for one handle run in script-id order, and every lookup
/// or lifecycle dispatch touches only that handle's bucket. State is binary and
/// is serialized only when the owning component's generated save boundary calls
/// <see cref="WriteState(BinaryWriter)"/> / <see cref="ReadState(BinaryReader)"/>;
/// per-object updates never serialize the registry. State entries for scripts
/// that are not attached yet (for example after restoring into a fresh runtime)
/// are kept as pending bytes and applied when the matching script attaches.
/// </summary>
public sealed class ScriptManager
{
    private sealed class HandleEntry
    {
        public readonly SortedDictionary<string, OreoScript> Attached = new(StringComparer.Ordinal);
        public readonly SortedDictionary<string, byte[]> Pending = new(StringComparer.Ordinal);
    }

    private readonly Dictionary<ulong, HandleEntry> _handles = new();
    private readonly List<(long TypeHash, Func<OreoScript> Factory)> _typeBindings = new();
    private readonly Dictionary<string, Func<OreoScript>> _scriptFactories = new(StringComparer.Ordinal);
    private readonly Dictionary<ulong, HashSet<string>> _typeMounted = new();
    private int _attachedCount;
    private int _pendingCount;

    public int Count => _attachedCount;
    public int PendingCount => _pendingCount;
    public int Faulted { get; private set; }

    /// <summary>
    /// FNV-1a 64-bit hash of a type name (UTF-8), matching the engine's
    /// <c>OreoProperty.TypeNameHash</c> (property 26) readback.
    /// </summary>
    public static long HashTypeName(string typeName)
    {
        ArgumentNullException.ThrowIfNull(typeName);
        unchecked
        {
            var hash = 14695981039346656037UL;
            foreach (var value in Encoding.UTF8.GetBytes(typeName))
            {
                hash ^= value;
                hash *= 1099511628211UL;
            }
            return (long)hash;
        }
    }

    /// <summary>
    /// Declares a type-level binding: whenever <paramref name="typeName"/> is
    /// observed for a handle, <paramref name="factory"/> creates its script
    /// instance (keyed by the script's <see cref="OreoScript.ScriptId"/>).
    /// </summary>
    public void BindType(string typeName, Func<OreoScript> factory)
    {
        ArgumentNullException.ThrowIfNull(typeName);
        ArgumentNullException.ThrowIfNull(factory);
        _typeBindings.Add((HashTypeName(typeName), factory));
    }

    /// <summary>
    /// Registers the factory used to instantiate a script by its
    /// <see cref="OreoScript.ScriptId"/> during a fresh-runtime state load.
    /// Components should register every script type they own in
    /// <c>OnRegister</c>; without a factory an attached state entry falls back
    /// to pending bytes and is restored only when the script next attaches.
    /// </summary>
    public void BindScript(string scriptId, Func<OreoScript> factory)
    {
        ArgumentException.ThrowIfNullOrEmpty(scriptId);
        ArgumentNullException.ThrowIfNull(factory);
        _scriptFactories[scriptId] = factory;
    }

    public void BindScript<T>(string scriptId) where T : OreoScript, new() =>
        BindScript(scriptId, static () => new T());

    /// <summary>
    /// Attaches scripts for all type bindings whose hash equals
    /// <paramref name="typeNameHash"/>. Existing instances are left alone;
    /// factory/attach faults increment <see cref="Faulted"/> and are isolated.
    /// </summary>
    public int SyncTypeBindings(ulong handle, long typeNameHash, ExtensionContext context)
    {
        var attached = 0;
        foreach (var (hash, factory) in _typeBindings)
        {
            if (hash != typeNameHash)
                continue;
            try
            {
                var script = factory();
                if (Attach(handle, script, context))
                    attached += 1;
            }
            catch (Exception)
            {
                Faulted += 1;
            }
        }
        return attached;
    }

    /// <summary>
    /// Round 47 DP-style mounting: reads the object type's INI <c>Scripts=</c>
    /// list through the host's read-only TypeScripts catalog and attaches one
    /// script instance per listed name (multiple scripts per object, the same
    /// script reusable across types). Names are resolved from local
    /// <see cref="BindScript"/> registrations first, then the generated
    /// <see cref="OreoScriptRegistry"/>; no reflection. The INI list controls
    /// membership: scripts previously mounted by this method for the handle
    /// that are no longer listed are detached (OnRemove) so a type conversion
    /// can reconcile the new type's list. Unknown names and duplicate names in
    /// one list increment <see cref="Faulted"/> and are skipped without
    /// affecting valid entries. Returns the number of newly attached scripts;
    /// returns 0 when the host has no catalog (older host) or the type is
    /// unknown. Execution order remains the manager's deterministic ordinal
    /// script-id order.
    /// </summary>
    public int SyncFromRules(ulong handle, string typeName, ExtensionContext context)
    {
        ArgumentException.ThrowIfNullOrEmpty(typeName);
        return SyncFromRules(handle, (ulong)HashTypeName(typeName), context);
    }

    /// <summary>Round 47 overload using the engine type-name FNV-1a hash (property 26 / hook Reserved0).</summary>
    public int SyncFromRules(ulong handle, ulong typeNameHash, ExtensionContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (!context.TryGetTypeScripts(typeNameHash, out var names))
            return 0;
        return SyncFromPlan(handle, names, context);
    }

    /// <summary>
    /// Round 49: mounts/reconciles scripts from an already-resolved INI
    /// Scripts= name list (used by the auto script host's cached per-type
    /// plans). Same duplicate/unknown/fault and type-mounted reconciliation
    /// semantics as <see cref="SyncFromRules(ulong, ulong, ExtensionContext)"/>.
    /// </summary>
    public int SyncFromPlan(ulong handle, IReadOnlyList<string> names, ExtensionContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(names);
        var desired = new List<string>();
        var desiredSet = new HashSet<string>(StringComparer.Ordinal);
        foreach (var raw in names)
        {
            var id = raw.Trim();
            if (id.Length == 0)
                continue;
            if (!desiredSet.Add(id))
            {
                Faulted += 1;
                continue;
            }
            desired.Add(id);
        }
        if (_typeMounted.TryGetValue(handle, out var previous))
        {
            foreach (var oldId in previous)
            {
                if (desiredSet.Contains(oldId))
                    continue;
                Detach(handle, oldId, context);
            }
        }
        var attached = 0;
        foreach (var id in desired)
        {
            if (Find(handle, id) != null)
                continue;
            Func<OreoScript> factory;
            if (_scriptFactories.TryGetValue(id, out var local))
            {
                factory = local;
            }
            else if (!OreoScriptRegistry.TryGetFactory(id, out var registered) || registered == null)
            {
                Faulted += 1;
                continue;
            }
            else
            {
                factory = registered;
            }
            try
            {
                var script = factory();
                if (Attach(handle, script, context))
                    attached += 1;
            }
            catch (Exception)
            {
                Faulted += 1;
            }
        }
        _typeMounted[handle] = desiredSet;
        return attached;
    }

    /// <summary>Round 49: handles with at least one currently attached script (for auto-host state restore).</summary>
    public List<ulong> AttachedHandles()
    {
        var handles = new List<ulong>();
        foreach (var pair in _handles)
        {
            if (pair.Value.Attached.Count > 0)
                handles.Add(pair.Key);
        }
        handles.Sort();
        return handles;
    }

    public bool Attach(ulong handle, OreoScript script, ExtensionContext context)
    {
        ArgumentNullException.ThrowIfNull(script);
        var entry = GetOrCreateEntry(handle);
        if (entry.Attached.ContainsKey(script.ScriptId))
            return false;
        script.Handle = handle;
        entry.Attached[script.ScriptId] = script;
        _attachedCount += 1;
        if (entry.Pending.Remove(script.ScriptId, out var state))
        {
            _pendingCount -= 1;
            using var stream = new MemoryStream(state, writable: false);
            using var reader = new BinaryReader(stream, Encoding.UTF8, leaveOpen: false);
            script.ReadState(reader);
        }
        script.OnAttach(context);
        return true;
    }

    public OreoScript? Find(ulong handle, string scriptId)
    {
        if (!_handles.TryGetValue(handle, out var entry))
            return null;
        return entry.Attached.TryGetValue(scriptId, out var script) ? script : null;
    }

    public T? Find<T>(ulong handle) where T : OreoScript
    {
        if (!_handles.TryGetValue(handle, out var entry))
            return null;
        foreach (var script in entry.Attached.Values)
        {
            if (script is T typed)
                return typed;
        }
        return null;
    }

    public bool Detach(ulong handle, string scriptId, ExtensionContext context)
    {
        if (!_handles.TryGetValue(handle, out var entry))
            return false;
        if (!entry.Attached.Remove(scriptId, out var script))
            return false;
        _attachedCount -= 1;
        script.OnRemove(context);
        RemoveEntryIfEmpty(handle, entry);
        return true;
    }

    public int RemoveAll(ulong handle, ExtensionContext context)
    {
        _typeMounted.Remove(handle);
        if (!_handles.TryGetValue(handle, out var entry))
            return 0;
        var keys = new List<string>(entry.Attached.Keys);
        foreach (var key in keys)
        {
            if (entry.Attached.Remove(key, out var script))
            {
                _attachedCount -= 1;
                script.OnRemove(context);
            }
        }
        if (entry.Pending.Count > 0)
        {
            _pendingCount -= entry.Pending.Count;
            entry.Pending.Clear();
        }
        RemoveEntryIfEmpty(handle, entry);
        return keys.Count;
    }

    public int Update(ulong handle, long frame, ExtensionContext context, bool late = false)
    {
        if (!_handles.TryGetValue(handle, out var entry))
            return 0;
        List<string>? failed = null;
        var running = 0;
        foreach (var pair in entry.Attached)
        {
            running += 1;
            try
            {
                if (late)
                    pair.Value.OnLateUpdate(frame, context);
                else
                    pair.Value.OnUpdate(frame, context);
            }
            catch (Exception)
            {
                // Fault isolation: disable the failing instance and continue
                // with the remaining scripts in deterministic order.
                Faulted += 1;
                (failed ??= new List<string>()).Add(pair.Key);
            }
        }
        if (failed != null)
            RemoveFailed(handle, entry, failed);
        return running;
    }

    public int Convert(ulong handle, ulong oldType, ulong newType, ExtensionContext context)
    {
        if (!_handles.TryGetValue(handle, out var entry))
            return 0;
        var running = 0;
        foreach (var script in entry.Attached.Values)
        {
            running += 1;
            script.OnConvert(oldType, newType, context);
        }
        return running;
    }

    public int Launch(ulong handle, ulong house, ulong superType, ulong cell, ExtensionContext context)
    {
        if (!_handles.TryGetValue(handle, out var entry))
            return 0;
        List<string>? failed = null;
        var running = 0;
        foreach (var pair in entry.Attached)
        {
            running += 1;
            try
            {
                pair.Value.OnLaunch(house, superType, cell, context);
            }
            catch (Exception)
            {
                Faulted += 1;
                (failed ??= new List<string>()).Add(pair.Key);
            }
        }
        if (failed != null)
            RemoveFailed(handle, entry, failed);
        return running;
    }

    /// <summary>
    /// Detect a type change for the scripts attached to <paramref name="handle"/>
    /// and call OnConvert(oldType, newType) once per change.
    /// </summary>
    public int ObserveType(ulong handle, ulong currentType, ExtensionContext context)
    {
        if (!_handles.TryGetValue(handle, out var entry))
            return 0;
        List<string>? failed = null;
        var converted = 0;
        foreach (var pair in entry.Attached)
        {
            try
            {
                var script = pair.Value;
                if (script.LastType == 0)
                {
                    script.LastType = currentType;
                }
                else if (script.LastType != currentType)
                {
                    var old = script.LastType;
                    script.LastType = currentType;
                    script.OnConvert(old, currentType, context);
                    converted += 1;
                }
            }
            catch (Exception)
            {
                Faulted += 1;
                (failed ??= new List<string>()).Add(pair.Key);
            }
        }
        if (failed != null)
            RemoveFailed(handle, entry, failed);
        return converted;
    }

    /// <summary>
    /// Detect an owner change for the scripts attached to <paramref name="handle"/>
    /// and call OnOwnerChanged(oldOwner, newOwner) once per change.
    /// </summary>
    public int ObserveOwner(ulong handle, ulong currentOwner, ExtensionContext context)
    {
        if (!_handles.TryGetValue(handle, out var entry))
            return 0;
        List<string>? failed = null;
        var changed = 0;
        foreach (var pair in entry.Attached)
        {
            try
            {
                var script = pair.Value;
                if (!script.OwnerSeen)
                {
                    script.OwnerSeen = true;
                    script.LastOwner = currentOwner;
                }
                else if (script.LastOwner != currentOwner)
                {
                    var old = script.LastOwner;
                    script.LastOwner = currentOwner;
                    script.OnOwnerChanged(old, currentOwner, context);
                    changed += 1;
                }
            }
            catch (Exception)
            {
                Faulted += 1;
                (failed ??= new List<string>()).Add(pair.Key);
            }
        }
        if (failed != null)
            RemoveFailed(handle, entry, failed);
        return changed;
    }

    /// <summary>
    /// Binary state format v3: fault count, attached entries sorted by handle
    /// then script id, and pending entries sorted by handle then script id.
    /// Earlier v1/v2 inputs remain readable.
    /// </summary>
    public void WriteState(BinaryWriter writer)
    {
        ArgumentNullException.ThrowIfNull(writer);
        writer.Write(3);
        writer.Write(Faulted);
        writer.Write(_attachedCount);
        var attachedHandles = new List<ulong>();
        foreach (var pair in _handles)
        {
            if (pair.Value.Attached.Count > 0)
                attachedHandles.Add(pair.Key);
        }
        attachedHandles.Sort();
        foreach (var handle in attachedHandles)
        {
            var entry = _handles[handle];
            foreach (var pair in entry.Attached)
            {
                writer.Write(handle);
                writer.Write(pair.Key);
                using var scriptStream = new MemoryStream();
                using (var scriptWriter = new BinaryWriter(scriptStream, Encoding.UTF8, leaveOpen: true))
                    pair.Value.WriteState(scriptWriter);
                var bytes = scriptStream.ToArray();
                writer.Write(bytes.Length);
                writer.Write(bytes);
            }
        }
        writer.Write(_pendingCount);
        var pendingHandles = new List<ulong>();
        foreach (var pair in _handles)
        {
            if (pair.Value.Pending.Count > 0)
                pendingHandles.Add(pair.Key);
        }
        pendingHandles.Sort();
        foreach (var handle in pendingHandles)
        {
            var entry = _handles[handle];
            foreach (var pair in entry.Pending)
            {
                writer.Write(handle);
                writer.Write(pair.Key);
                writer.Write(pair.Value.Length);
                writer.Write(pair.Value);
            }
        }
    }

    /// <summary>
    /// Reconciles this manager with a saved state. Attached scripts already
    /// live under the same (handle, scriptId) are updated in place; attached
    /// entries with a registered factory are instantiated and restored
    /// immediately (so fresh-runtime loads do not depend on a later Hook);
    /// other attached entries become pending bytes. Live attached scripts that
    /// are absent from the saved state are removed silently (no OnRemove side
    /// effects) and existing pending bytes are cleared before reading.
    /// </summary>
    public void ReadState(BinaryReader reader, ExtensionContext? context = null)
    {
        ArgumentNullException.ThrowIfNull(reader);
        var version = reader.ReadInt32();
        if (version < 1 || version > 3)
            throw new InvalidDataException("unsupported script manager state version");
        Faulted = version >= 2 ? reader.ReadInt32() : 0;
        ClearPending();
        var seenAttached = new HashSet<(ulong Handle, string ScriptId)>();
        var mountedOnRestore = new HashSet<(ulong Handle, string ScriptId)>();
        var count = reader.ReadInt32();
        if (count < 0)
            throw new InvalidDataException("negative script entry count");
        for (var i = 0; i < count; i++)
        {
            var handle = reader.ReadUInt64();
            var scriptId = reader.ReadString();
            var length = reader.ReadInt32();
            if (length < 0)
                throw new InvalidDataException("negative script state length");
            var bytes = reader.ReadBytes(length);
            if (bytes.Length != length)
                throw new EndOfStreamException("truncated script state");
            var entry = GetOrCreateEntry(handle);
            if (entry.Attached.TryGetValue(scriptId, out var existing))
            {
                RestoreScriptState(existing, bytes);
                seenAttached.Add((handle, scriptId));
                if (_typeMounted.TryGetValue(handle, out var liveMounted) && liveMounted.Contains(scriptId))
                    mountedOnRestore.Add((handle, scriptId));
            }
            else
            {
                Func<OreoScript>? factory = null;
                var viaGeneratedRegistry = false;
                if (_scriptFactories.TryGetValue(scriptId, out var localFactory))
                    factory = localFactory;
                else if (OreoScriptRegistry.TryGetFactory(scriptId, out var registeredFactory))
                {
                    factory = registeredFactory;
                    viaGeneratedRegistry = true;
                }
                if (factory != null)
                {
                    var restored = CreateRestoredScript(handle, scriptId, factory, bytes, context);
                    entry.Attached[scriptId] = restored;
                    _attachedCount += 1;
                    seenAttached.Add((handle, scriptId));
                    if (viaGeneratedRegistry)
                        mountedOnRestore.Add((handle, scriptId));
                }
                else
                {
                    if (!entry.Pending.ContainsKey(scriptId))
                        _pendingCount += 1;
                    entry.Pending[scriptId] = bytes;
                }
            }
        }
        ReconcileStaleAttached(seenAttached);
        // Round 47/49: scripts restored through the generated [OreoScript]
        // registry (and live entries already known to be type-mounted) remain
        // type-mounted so Scripts= reconciliation after load can detach them
        // on conversion. Local manual BindScript/BindType/Attach scripts are
        // NOT marked type-mounted (QA Round49 F3).
        _typeMounted.Clear();
        foreach (var (handle, scriptId) in mountedOnRestore)
        {
            if (!_typeMounted.TryGetValue(handle, out var mounted))
            {
                mounted = new HashSet<string>(StringComparer.Ordinal);
                _typeMounted[handle] = mounted;
            }
            mounted.Add(scriptId);
        }
        if (version >= 3)
        {
            var pendingCount = reader.ReadInt32();
            if (pendingCount < 0)
                throw new InvalidDataException("negative pending script count");
            for (var i = 0; i < pendingCount; i++)
            {
                var handle = reader.ReadUInt64();
                var scriptId = reader.ReadString();
                var length = reader.ReadInt32();
                if (length < 0)
                    throw new InvalidDataException("negative pending script state length");
                var bytes = reader.ReadBytes(length);
                if (bytes.Length != length)
                    throw new EndOfStreamException("truncated pending script state");
                var entry = GetOrCreateEntry(handle);
                if (!entry.Pending.ContainsKey(scriptId))
                    _pendingCount += 1;
                entry.Pending[scriptId] = bytes;
            }
        }
    }

    public void Clear()
    {
        _handles.Clear();
        _attachedCount = 0;
        _pendingCount = 0;
    }

    private HandleEntry GetOrCreateEntry(ulong handle)
    {
        if (!_handles.TryGetValue(handle, out var entry))
        {
            entry = new HandleEntry();
            _handles[handle] = entry;
        }
        return entry;
    }

    private void RemoveEntryIfEmpty(ulong handle, HandleEntry entry)
    {
        if (entry.Attached.Count == 0 && entry.Pending.Count == 0)
            _handles.Remove(handle);
    }

    private void RemoveFailed(ulong handle, HandleEntry entry, List<string> failed)
    {
        foreach (var key in failed)
        {
            if (entry.Attached.Remove(key))
                _attachedCount -= 1;
        }
        RemoveEntryIfEmpty(handle, entry);
    }

    private static void RestoreScriptState(OreoScript script, byte[] bytes)
    {
        using var scriptStream = new MemoryStream(bytes, writable: false);
        using var scriptReader = new BinaryReader(scriptStream, Encoding.UTF8, leaveOpen: false);
        script.ReadState(scriptReader);
    }

    private static OreoScript CreateRestoredScript(
        ulong handle,
        string scriptId,
        Func<OreoScript> factory,
        byte[] bytes,
        ExtensionContext? context)
    {
        var script = factory();
        if (!string.Equals(script.ScriptId, scriptId, StringComparison.Ordinal))
            throw new InvalidDataException($"script factory for {scriptId} returned {script.ScriptId}");
        script.Handle = handle;
        RestoreScriptState(script, bytes);
        if (context != null)
            script.OnAttach(context);
        return script;
    }

    private void ReconcileStaleAttached(HashSet<(ulong Handle, string ScriptId)> seenAttached)
    {
        var empty = new List<ulong>();
        foreach (var pair in _handles)
        {
            var entry = pair.Value;
            if (entry.Attached.Count > 0)
            {
                var stale = new List<string>();
                foreach (var key in entry.Attached.Keys)
                {
                    if (!seenAttached.Contains((pair.Key, key)))
                        stale.Add(key);
                }
                foreach (var key in stale)
                {
                    if (entry.Attached.Remove(key))
                        _attachedCount -= 1;
                }
            }
            if (entry.Attached.Count == 0 && entry.Pending.Count == 0)
                empty.Add(pair.Key);
        }
        foreach (var handle in empty)
            _handles.Remove(handle);
    }

    private void ClearPending()
    {
        if (_pendingCount == 0)
            return;
        var empty = new List<ulong>();
        foreach (var pair in _handles)
        {
            if (pair.Value.Pending.Count > 0)
            {
                _pendingCount -= pair.Value.Pending.Count;
                pair.Value.Pending.Clear();
            }
            if (pair.Value.Attached.Count == 0)
                empty.Add(pair.Key);
        }
        foreach (var handle in empty)
            _handles.Remove(handle);
        _pendingCount = 0;
    }
}

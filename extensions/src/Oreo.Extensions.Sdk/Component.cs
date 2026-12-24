using System;
using System.ComponentModel;
using System.IO;
using System.Text;
using Oreo.Extensions.Bindings;
using Oreo.Extensions.Bindings.Events;
using Oreo.Extensions.Bindings.Operations;

namespace Oreo.Extensions;

public interface IOreoExtensionComponent
{
    string ComponentId { get; }
    string ComponentVersion { get; }
    int SchemaVersion { get; }
    void WriteState(BinaryWriter writer);
    void ReadState(BinaryReader reader);
}

public abstract class OreoExtensionBase
{
    /// <summary>
    /// Generated components override this from their explicit
    /// [OreoHookBinding], [OreoGlobal] and [OreoTypeBinding] declarations.
    /// </summary>
    public virtual bool IsHookBound(uint hookId) => true;

    /// <summary>
    /// Generated components override this from their explicit
    /// [OreoTypeBinding] / [OreoGlobal] declarations. The engine supplies the
    /// subject's interned type-name FNV-1a hash in
    /// <c>OreoHookCall.Reserved0</c> for Hooks 6..=11; a zero hash does not
    /// match a type binding, so an old host that does not provide the hash
    /// will not call a type-bound component for that hook. Components bound
    /// to a subject hook without [OreoGlobal] or [OreoTypeBinding] are
    /// rejected by the generator (OREO001).
    /// </summary>
    public virtual bool AcceptsSubjectType(uint hookId, ulong typeNameHash) => true;

    public virtual void OnRegister(ExtensionContext context) { }
    public virtual void OnFrame(long frame) { }
    /// <summary>Canonical generated FrameEnd event callback. The frame counter and context stay on the handwritten dispatch boundary; the generated payload is empty.</summary>
    public virtual void OnFrameEnd(FrameEndHookPayload payload) { }
    public virtual void OnScenarioStart() { }
    public virtual void OnScenarioEnd() { }
    /// <summary>Canonical generated TechnoReceiveDamage decision callback. The default bridges to the legacy <see cref="OnTechnoReceiveDamage(ref TechnoReceiveDamageCall)"/> override.</summary>
    public virtual void OnTechnoReceiveDamage(TechnoReceiveDamageHookPayload payload, TechnoReceiveDamageHookResult result)
    {
        var legacy = LegacyHookBridge.ToLegacy(payload, result);
        OnTechnoReceiveDamage(ref legacy);
        LegacyHookBridge.ApplyLegacy(legacy, payload, result);
    }
    public virtual void OnTechnoReceiveDamage(ref TechnoReceiveDamageCall call) { }
    /// <summary>Canonical generated TakeDamage decision callback. The default bridges to the legacy <see cref="OnTakeDamage(ref TakeDamageCall)"/> override.</summary>
    public virtual void OnTakeDamage(TakeDamageHookPayload payload, TakeDamageHookResult result)
    {
        var legacy = LegacyHookBridge.ToLegacy(payload, result);
        OnTakeDamage(ref legacy);
        LegacyHookBridge.ApplyLegacy(legacy, payload, result);
    }
    public virtual void OnTakeDamage(ref TakeDamageCall call) { }
    public virtual void OnTechnoFireAt(ref TechnoFireAtCall call) { }
    /// <summary>Canonical generated TechnoUpdate event callback. The default bridges to the legacy <see cref="OnTechnoUpdate(ref TechnoUpdateCall)"/> override.</summary>
    public virtual void OnTechnoUpdate(TechnoUpdateHookPayload payload)
    {
        var legacy = LegacyHookBridge.ToLegacy(payload);
        OnTechnoUpdate(ref legacy);
        LegacyHookBridge.ApplyLegacy(legacy, payload);
    }
    public virtual void OnTechnoUpdate(ref TechnoUpdateCall call) { }
    public virtual void OnTechnoLateUpdate(ref TechnoLateUpdateCall call) { }
    public virtual void OnAnimUpdate(ref AnimUpdateCall call) { }
    public virtual void OnAnimLateUpdate(ref AnimLateUpdateCall call) { }
    public virtual void OnBulletUpdate(ref BulletUpdateCall call) { }
    public virtual void OnBulletLateUpdate(ref BulletLateUpdateCall call) { }
    public virtual void OnHouseUpdate(ref HouseUpdateCall call) { }
    public virtual void OnSuperWeaponLaunch(ref SuperWeaponLaunchCall call) { }
    public virtual void OnTechnoPut(ref TechnoPutCall call) { }
    public virtual void OnTechnoRemove(ref TechnoRemoveCall call) { }
    public virtual void OnProjectileFrame(ref ProjectileFrameCall call) { }
    public virtual void OnLaunch(ref LaunchCall call) { }
    public virtual void OnLogicUpdate(ref LogicUpdateCall call) { }
    public virtual void OnLogicLateUpdate(ref LogicLateUpdateCall call) { }
    /// <summary>Canonical generated ObjectCreated event callback. The default bridges to the legacy <see cref="OnObjectCreated(ref ObjectCreatedCall)"/> override.</summary>
    public virtual void OnObjectCreated(ObjectCreatedHookPayload payload)
    {
        var legacy = LegacyHookBridge.ToLegacy(payload);
        OnObjectCreated(ref legacy);
        LegacyHookBridge.ApplyLegacy(legacy, payload);
    }
    public virtual void OnObjectCreated(ref ObjectCreatedCall call) { }
    public virtual void OnObjectDestroyed(ref ObjectDestroyedCall call) { }
    public virtual void OnBulletDetonate(ref BulletDetonateCall call) { }
    public virtual void OnDestroy() { }

    /// <summary>
    /// Called after the generated <c>WriteState</c> has written all
    /// <c>[SaveField]</c> values. Use this for derived state that should only
    /// be serialized at the real save / state-hash boundary, never in a
    /// per-object update.
    /// </summary>
    public virtual void OnSaveState(BinaryWriter writer) { }

    /// <summary>
    /// Called after the generated <c>ReadState</c> has read all
    /// <c>[SaveField]</c> values. Use this to restore derived state once at the
    /// real load boundary.
    /// </summary>
    public virtual void OnLoadState(BinaryReader reader) { }
}

/// <summary>
/// Round 58 (QA m1): classified answer of the Host <c>SubjectExists</c>
/// callback. The Oreo host returns 1 alive, 0 gone, 2 without a world and 7
/// refused (over-deep hook nesting); negative values are other errors. Only
/// <see cref="Alive"/> and <see cref="Gone"/> are definitive per-subject
/// answers: a positive error status (2/7) must never be reported as "alive".
/// </summary>
internal enum SubjectExistsProbe
{
    /// <summary>The host or its SubjectExists callback is unavailable (legacy host).</summary>
    NoCallback,
    /// <summary>A negative or unrecognized status: existence is unknown.</summary>
    Error,
    /// <summary>Status 1: the subject is alive in its category.</summary>
    Alive,
    /// <summary>Status 0: the handle is not present in its category.</summary>
    Gone,
    /// <summary>Status 2: no world is installed, so no subject of any kind is alive.</summary>
    NoWorld,
    /// <summary>Status 7: the probe was refused (over-deep/outside permitted hook access); may be transient.</summary>
    Refused,
}

public sealed unsafe partial class ExtensionContext
{
    private readonly OreoHostApi* _host;

    /// <summary>
    /// Round 86 (single read-model provider): the host pointer that identifies
    /// this context's runtime for read-model routing. Zero means the context
    /// has no host; its read-model lease is never activated and canonical reads
    /// through it fail closed as <c>HostUnavailable</c>.
    /// </summary>
    internal nint HostIdentity => (nint)_host;

    /// <summary>True when this context was constructed with a non-null host pointer.</summary>
    internal bool HasHost => _host != null;

    static ExtensionContext()
    {
        // Round 52: generated C# layout verification against the single-source
        // ABI schema; runs once per loaded SDK/runtime, before any hook.
        OreoRawAbiLayout.Verify();
    }

    public ExtensionContext(OreoHostApi* host)
        : this(host, null)
    {
    }

    /// <summary>
    /// Round 55: generated pack runtime passes its per-pack object-extension
    /// host here so <see cref="Ext{T}(ulong)"/> resolves to this pack's stores.
    /// </summary>
    public ExtensionContext(OreoHostApi* host, OreoObjectPackHost? objectHost)
    {
        _host = host;
        ObjectHost = objectHost;
        HostReadModelBridge.Bind(this);
    }

    /// <summary>Per-pack automatic object extension stores; null when this context has none.</summary>
    public OreoObjectPackHost? ObjectHost { get; }

    public long Frame
    {
        get
        {
            if (_host == null || _host->Frame == null) return 0;
            return _host->Frame(_host->Ctx);
        }
    }

    /// <summary>
    /// Deprecated low-level placeholder: the native Random callback is derived
    /// from the current frame number, not a stateful RNG stream. It is kept
    /// only for ABI compatibility; new code must use
    /// <see cref="CreateRandom(string, ulong)"/> and <see cref="OreoRandom"/>.
    /// </summary>
    [Obsolete("ExtensionContext.Random is a frame-derived placeholder. Use CreateRandom(streamId, stableHandle) and OreoRandom for deterministic script randomness.")]
    internal int Random(int lo, int hi)
    {
        if (_host == null || _host->Random == null) return lo;
        return _host->Random(_host->Ctx, lo, hi);
    }

    /// <summary>
    /// Round 47: reads the authoritative scenario construction seed from the
    /// host. Returns false outside a hook world or when an older host does not
    /// provide the additive ScenarioSeed callback.
    /// </summary>
    internal bool TryGetScenarioSeed(out ulong seed)
    {
        seed = 0;
        if (_host == null || _host->ScenarioSeed == null) return false;
        ulong value = 0;
        var status = _host->ScenarioSeed(_host->Ctx, &value);
        seed = value;
        return status == 0;
    }

    /// <summary>
    /// Round 47/49: reads a type's INI <c>Scripts=</c> list from the engine's
    /// rules catalog by type-name FNV-1a hash (authored order, duplicates
    /// preserved). This overload reads the object/Techno catalog (kind 0).
    /// Returns false when the host lacks the TypeScripts callback, the
    /// rules/type are unavailable, or the call is outside a hook world.
    /// </summary>
    internal bool TryGetTypeScripts(ulong typeNameHash, out string[] scripts)
        => TryGetTypeScripts((uint)ScriptHostKind.Object, typeNameHash, out scripts);

    /// <summary>Round 49: reads the Scripts= catalog for a subject kind (Object/Anim/Projectile/SuperWeapon).</summary>
    internal bool TryGetTypeScripts(ScriptHostKind kind, ulong typeNameHash, out string[] scripts)
        => TryGetTypeScripts((uint)kind, typeNameHash, out scripts);

    private bool TryGetTypeScripts(uint kind, ulong typeNameHash, out string[] scripts)
    {
        scripts = Array.Empty<string>();
        if (_host == null || _host->TypeScripts == null)
            return false;
        var required = _host->TypeScripts(_host->Ctx, kind, typeNameHash, null, 0);
        if (required < 0) return false;
        if (required == 0) return true;
        var buffer = new byte[required];
        fixed (byte* outPtr = buffer)
        {
            var written = _host->TypeScripts(
                _host->Ctx,
                kind,
                typeNameHash,
                outPtr,
                (uint)buffer.Length);
            if (written < 0 || written > buffer.Length) return false;
            if (written == 0) return true;
            scripts = Encoding.UTF8.GetString(buffer, 0, written)
                .Split('\n', StringSplitOptions.RemoveEmptyEntries);
            return true;
        }
    }

    /// <summary>
    /// Round 58 (QA m1): classifies one Host SubjectExists probe. Status 1 is
    /// the only alive answer; 0 is gone; 2 (no world) and 7 (refused) are
    /// positive error statuses and are never treated as alive; negative or
    /// unrecognized statuses are <see cref="SubjectExistsProbe.Error"/>.
    /// </summary>
    internal SubjectExistsProbe ProbeSubjectExists(uint kind, ulong subject)
    {
        if (_host == null || _host->SubjectExists == null) return SubjectExistsProbe.NoCallback;
        var status = _host->SubjectExists(_host->Ctx, kind, subject);
        return status switch
        {
            1 => SubjectExistsProbe.Alive,
            0 => SubjectExistsProbe.Gone,
            2 => SubjectExistsProbe.NoWorld,
            7 => SubjectExistsProbe.Refused,
            _ => SubjectExistsProbe.Error,
        };
    }

    /// <summary>
    /// Round 49: tests whether a subject handle still exists (0=Techno,
    /// 1=Anim, 2=Projectile/Bullet). Returns true only when the host gave a
    /// definitive per-subject answer: status 1 sets <paramref name="exists"/>
    /// to true and status 0 sets it to false. Returns false (with
    /// <paramref name="exists"/> false) when the host lacks the callback,
    /// reports no world (2), refuses the read (7), or returns any other error.
    /// Round 58 (QA m1): positive error statuses are no longer reported as
    /// alive; callers that act on "no world"/"refused" use
    /// <see cref="ProbeSubjectExists"/>.
    /// </summary>
    internal bool TrySubjectExists(uint kind, ulong subject, out bool exists)
    {
        exists = false;
        switch (ProbeSubjectExists(kind, subject))
        {
            case SubjectExistsProbe.Alive:
                exists = true;
                return true;
            case SubjectExistsProbe.Gone:
                return true;
            default:
                return false;
        }
    }

    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    // Round 59 (QA F3): Round 57 appended IniValue at offset 104 of
    // OreoHostApi (104 -> 112 bytes). A typed pack loaded by an older host
    // only has the 104-byte prefix, so reading _host->IniValue unconditionally
    // would read past the caller's struct. Validate the host's self-described
    // StructSize and ABI major before touching the appended slot.
    private const uint IniValueOffset = 104;
    private static readonly uint MinimumHostSizeForIniValue = IniValueOffset + (uint)IntPtr.Size;

    private static bool HasIniValueCallback(OreoHostApi* host)
    {
        if (host == null) return false;
        if (host->StructSize < MinimumHostSizeForIniValue) return false;
        if ((host->AbiVersion >> 16) != OreoAbi.AbiMajor) return false;
        return host->IniValue != null;
    }

    /// <summary>
    /// Round 57: reads one final merged raw extension INI value for
    /// <paramref name="category"/>/<paramref name="typeNameHash"/> through the
    /// Host <c>IniValue</c> callback. This is the only managed caller; the
    /// generated <c>[OreoTypeExtension]</c> reader parses and caches the value.
    /// The key is sent as UTF-8 and matched ASCII case-insensitively by the
    /// engine. A found value is returned verbatim (non-empty UTF-8); a missing
    /// key or empty value answers <see cref="OreoIniReadStatus.Missing"/>, and
    /// host refusals/unavailability are reported as distinct statuses instead
    /// of silently falling back to defaults.
    /// Round 59 (QA F3): a null host, an older/smaller host whose
    /// <c>StructSize</c> is below the 112-byte Round 57 layout (IniValue at
    /// offset 104 + one pointer), a host whose ABI major differs from
    /// <see cref="OreoAbi.AbiMajor"/> (for example a zero-initialized old
    /// host), or a current host with a null <c>IniValue</c> slot all answer
    /// <see cref="OreoIniReadStatus.HostUnavailable"/> without dereferencing
    /// the appended slot; generated readers turn that into a deterministic
    /// <see cref="OreoTypeExtensionException"/>.
    /// </summary>
    internal OreoIniReadStatus TryReadIniValue(uint category, ulong typeNameHash, string key, out string value)
    {
        value = "";
        if (!HasIniValueCallback(_host))
            return OreoIniReadStatus.HostUnavailable;
        var keyBytes = Encoding.UTF8.GetBytes(key);
        if (keyBytes.Length == 0)
            return OreoIniReadStatus.InvalidArgument;
        fixed (byte* keyPtr = keyBytes)
        {
            var required = _host->IniValue(_host->Ctx, category, typeNameHash, keyPtr, (uint)keyBytes.Length, null, 0);
            if (required == 0) return OreoIniReadStatus.Missing;
            if (required < 0) return MapIniStatus(required);
            var buffer = new byte[required];
            fixed (byte* outPtr = buffer)
            {
                var written = _host->IniValue(
                    _host->Ctx,
                    category,
                    typeNameHash,
                    keyPtr,
                    (uint)keyBytes.Length,
                    outPtr,
                    (uint)buffer.Length);
                if (written == 0) return OreoIniReadStatus.Missing;
                if (written < 0) return MapIniStatus(written);
                if (written != required) return OreoIniReadStatus.HostError;
                try
                {
                    value = StrictUtf8.GetString(buffer, 0, written);
                }
                catch (DecoderFallbackException)
                {
                    return OreoIniReadStatus.HostError;
                }
                if (value.Length == 0) return OreoIniReadStatus.Missing;
                return OreoIniReadStatus.Found;
            }
        }
    }

    private static OreoIniReadStatus MapIniStatus(int status)
    {
        return status switch
        {
            -1 => OreoIniReadStatus.InvalidArgument,
            -2 => OreoIniReadStatus.RulesUnavailable,
            -7 => OreoIniReadStatus.AccessRefused,
            _ => OreoIniReadStatus.HostError,
        };
    }

    public void Log(string text)
    {
        if (_host == null || _host->Log == null) return;
        var bytes = Encoding.UTF8.GetBytes(text);
        fixed (byte* p = bytes)
        {
            _host->Log(_host->Ctx, 0, p, (uint)bytes.Length);
        }
    }

    /// <summary>
    /// Reads an object property through the host (API schema property ids).
    /// D20 1C: during a Hook callback this always returns the authoritative
    /// read-only world value; queued mutations are never overlaid on Get.
    /// Reading remains available inside read-only decision Hooks 16/17.
    /// Returns false when no host callback is installed, the object is
    /// unavailable, or the property is unsupported.
    /// </summary>
    [EditorBrowsable(EditorBrowsableState.Never)]
    internal bool TryGetProperty(ulong subject, int property, out long value)
    {
        value = 0;
        if (_host == null || _host->Get == null) return false;
        long result = 0;
        var status = _host->Get(_host->Ctx, subject, property, &result);
        value = result;
        return status == 0;
    }

    /// <summary>
    /// Queues an object property write for the safe-point drain (D20 1C).
    /// Returns true when the write was accepted for the queue; the same
    /// callback's Get still returns the old authoritative value. Real effect
    /// is visible on the next Hook notification / tick. Unsupported properties
    /// or invalid targets return false.
    /// Receipt semantics and limits: true (host status 0) only means the
    /// enqueue gate accepted and queued the write, not that the drain will
    /// apply it. Enqueue validation is shallow (for example Health accepts
    /// zero/negative values; Ammo is clamped to the current maximum at
    /// drain); later drain failures are logged and the command is not applied.
    /// While a read-only damage decision Hook (16 OnTechnoReceiveDamage or
    /// 17 OnTakeDamage) dispatches, every Set attempt returns false (host
    /// status 8) and queues nothing; decide through call.Damage/call.Handled
    /// instead. Log and Get remain available there.
    /// </summary>
    [EditorBrowsable(EditorBrowsableState.Never)]
    internal bool TrySetProperty(ulong subject, int property, long value)
    {
        if (_host == null || _host->Set == null) return false;
        return _host->Set(_host->Ctx, subject, property, value) == 0;
    }

    /// <summary>
    /// Queues a host action on a target object for the safe-point drain
    /// (D20 1C). Returns true when the action was accepted; <paramref name="result"/>
    /// is the accepted receipt (1) for queued actions, or the immediate value
    /// for Log only. It is never a projected Health/credits/mission/type, a
    /// provisional token or a real created-object/modifier handle. Returns
    /// false when the host lacks the callback or validation fails.
    /// Receipt 1 / true only means validated-and-queued at the enqueue gate,
    /// not that the drain will apply it. Round 45 moved read-only checks for
    /// Damage/Kill/FireWeapon/AttachAnim/SpawnAnim/DetonateWarhead/
    /// LaunchSuperWeapon/SetVar/Convert before the receipt; remaining
    /// settlement or deep checks (ROF/ammo/range, placement/terrain, Modify
    /// property/store capacity, Teleport destination/chrono warp, etc.) run at
    /// drain; drain failures are logged and not applied. Observe actual results
    /// through later authoritative Get/state, not the receipt (AddMoney
    /// credits are readable through house-reference Get Money(82) in a later
    /// callback, never as a same-callback overlay).
    /// Remove safety: Remove on a target already inside UnInit (for example
    /// from its own OnObjectDestroyed/OnTechnoRemove) or pending deletion
    /// returns false with host status 9 and queues nothing; removing a
    /// different live target is still accepted. A duplicate Remove already
    /// queued before drain is skipped at drain and fires no second hooks.
    /// Decision hooks: in OnTechnoReceiveDamage/OnTakeDamage every Action
    /// except Log returns false (host status 8) and queues nothing, while Log
    /// (immediate value result), Get and call.Damage/Handled edits still work.
    /// </summary>
    [EditorBrowsable(EditorBrowsableState.Never)]
    internal bool TryAction(int action, ulong target, long value, out long result)
    {
        result = 0;
        if (_host == null || _host->Action == null) return false;
        long output = 0;
        var status = _host->Action(_host->Ctx, action, target, value, &output);
        result = output;
        return status == 0;
    }

    /// <summary>
    /// Queues a timed modifier through the host modify callback (property id,
    /// ModifierOp 0=Add/1=Multiply/2=Override, fixed value, frames; negative
    /// frames = unlimited, optional source object reference and exclusion
    /// group). D20 1C: returns true when queued; <paramref name="handle"/> is
    /// only the accepted receipt (1) in the callback, not the real modifier
    /// handle, which is bound at the safe-point drain.
    /// Receipt 1 only means queued at the enqueue gate; the property must be a
    /// wired stat of the right ownership (object vs house) and the store must
    /// accept insertion at drain, otherwise the failure is logged and nothing
    /// is applied. The real handle is not returned to or queryable by scripts
    /// (manage modifiers through group/frames and gameplay effects). Inside
    /// read-only decision Hooks 16/17 returns false (host status 8) with
    /// handle untouched at 0 and queues nothing.
    /// </summary>
    [EditorBrowsable(EditorBrowsableState.Never)]
    internal bool TryModify(ulong subject, int property, int op, long value, int frames,
        ulong source, int group, out long handle)
    {
        handle = 0;
        if (_host == null || _host->Modify == null) return false;
        long output = 0;
        var status = _host->Modify(_host->Ctx, subject, property, op, value, frames, source, group, &output);
        handle = output;
        return status == 0;
    }
}

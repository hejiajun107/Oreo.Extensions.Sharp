using System;
using System.Collections.Generic;
using System.Globalization;
using Oreo.Extensions;
using Oreo.Extensions.Bindings.Events;

namespace AttachEffectDemo;

/// <summary>
/// RFC 0001 acceptance tracer: an extension-owned, per-object timed effect
/// built from existing public SDK primitives.
///
/// It is deliberately small and experimental: it proves that generic damage
/// notification, per-object persistent state, typed stat modifiers and an
/// attached animation can already be composed from C# without an
/// AttachEffect-specific engine API. It is NOT yet the full Kratos feature:
/// only one effect instance is tracked and a few generic primitives listed in
/// docs/attach-effect-tracer.md remain to be added before this can be called
/// complete.
/// </summary>
[OreoObjectExtension(Owner = ObjectCategory.Techno, Id = "demo.attacheffect.tracer.state")]
public sealed partial class AttachEffectState : OreoObjectExtension
{
    [SaveField] public int RemainingFrames;
    [SaveField] public int Stacks;
    [SaveField] public int PendingAttach;
    [SaveField] public int TotalAttached;
}

[OreoExtension(Id = "demo.attacheffect.tracer", Version = "1.0.0", Schema = 1)]
[OreoHookBinding(OreoAbi.HookTechnoUpdate, OreoAbi.HookTechnoReceiveDamage)]
[OreoGlobal]
public partial class AttachEffectTracerComponent : OreoExtensionBase
{
    /// <summary>How many distinct subjects get a canonical generated-binding read logged.</summary>
    private const int MaxCanonicalLogSubjects = 6;

    private ExtensionContext? _context;
    private bool _configured;
    private bool _enabled = AttachEffectConfig.DefaultEnabled;
    private int _effectFrames = AttachEffectConfig.DefaultDurationFrames;
    private long _firepower = AttachEffectConfig.DefaultFirepowerFixedPoint;
    private int _animationIndex = AttachEffectConfig.DefaultAnimationIndex;
    private readonly HashSet<ulong> _canonicalLogged = new();

    public override void OnRegister(ExtensionContext context)
    {
        _context = context;
        context.Log("[AE-TRACER] registered section=" + AttachEffectConfig.Section
            + " (typed C1 configuration read lazily in the first simulation hook)");
    }

    /// <summary>
    /// The Host rules pointer is installed for simulation hooks, not during
    /// OnRegister; read the typed feature settings lazily on the first hook.
    /// Missing keys use declared defaults, explicit Empty follows the authored
    /// EmptyPolicy (Reject by default, UseDefault resolves to the declared
    /// default), and Invalid/host-failure/rejected-Empty keys are logged with
    /// their status and keep the tracer's built-in default. See
    /// <see cref="AttachEffectConfig"/> for the full policy.
    /// </summary>
    private void EnsureConfigured(ExtensionContext context)
    {
        if (_configured) return;
        _configured = true;
        AttachEffectSettings settings = AttachEffectConfig.Read(context);
        _enabled = settings.Enabled;
        _effectFrames = settings.DurationFrames;
        _firepower = settings.FirepowerFixedPoint;
        _animationIndex = settings.AnimationIndex;
        for (int i = 0; i < settings.Diagnostics.Count; i++)
        {
            context.Log("[AE-TRACER] " + settings.Diagnostics[i]);
        }
        context.Log("[AE-TRACER] " + settings.Summary);
    }

    /// <summary>
    /// RFC 0002 advanced canonical-read diagnostic (not the normal mod-author
    /// API): probe the low-level generated <c>Oreo.Extensions.Bindings.*</c>
    /// snapshot handles (Techno/Transport/House) from this real NativeAOT pack.
    /// Normal mod code imports <c>Oreo.Extensions</c> only and reads the primary
    /// <c>Techno</c>/<c>House</c> live properties and generated operations; this
    /// probe is kept because it logs every raw canonical field/status as returned
    /// for RFC 0002 evidence. Failures are logged, never faked. Bounded to the
    /// first few distinct subjects so the log stays small.
    /// </summary>
    private void LogCanonicalReads(ExtensionContext context, ulong subject)
    {
        if (_canonicalLogged.Count >= MaxCanonicalLogSubjects || !_canonicalLogged.Add(subject)) return;
        string id = "0x" + subject.ToString("x16", CultureInfo.InvariantCulture);
        try
        {
            var objectId = new Oreo.Extensions.Bindings.ObjectId(subject);
            var techno = new Oreo.Extensions.Bindings.Techno(objectId);
            Oreo.Extensions.Bindings.TechnoRecord snapshot = techno.ReadState();
            context.Log("[AE-TRACER] canon subject=" + id
                + " status=" + snapshot.Status
                + " health=" + snapshot.Health.ToString(CultureInfo.InvariantCulture)
                + " strength=" + snapshot.Strength.ToString(CultureInfo.InvariantCulture)
                + " healthPercent=" + snapshot.HealthPercent.ToString(CultureInfo.InvariantCulture)
                + " owner=0x" + snapshot.Owner.Value.ToString("x16", CultureInfo.InvariantCulture)
                + " category=" + snapshot.Category.ToString(CultureInfo.InvariantCulture)
                + " armorType=" + snapshot.ArmorType.ToString(CultureInfo.InvariantCulture)
                + " facing=" + snapshot.Facing.ToString(CultureInfo.InvariantCulture)
                + " typeNameHash=0x" + snapshot.TypeNameHash.ToString("x16", CultureInfo.InvariantCulture));
            context.Log("[AE-TRACER] canon-live subject=" + id
                + " status=" + techno.Status
                + " health=" + techno.Health.ToString(CultureInfo.InvariantCulture)
                + " strength=" + techno.Strength.ToString(CultureInfo.InvariantCulture)
                + " healthPercent=" + techno.HealthPercent.ToString(CultureInfo.InvariantCulture)
                + " owner=0x" + techno.Owner.Value.ToString("x16", CultureInfo.InvariantCulture)
                + " experiencePercent=" + techno.ExperiencePercent.ToString(CultureInfo.InvariantCulture)
                + " facing=" + techno.Facing.ToString(CultureInfo.InvariantCulture)
                + " turretFacing=" + techno.TurretFacing.ToString(CultureInfo.InvariantCulture)
                + " turretStatus=" + techno.TurretFacingStatus);
            var transport = new Oreo.Extensions.Bindings.Transport(objectId);
            Oreo.Extensions.Bindings.TransportRecord roster = transport.ReadState();
            context.Log("[AE-TRACER] canon-transport subject=" + id
                + " status=" + roster.Status
                + " passengerCount=" + roster.PassengerCount.ToString(CultureInfo.InvariantCulture)
                + " capacity=" + roster.Capacity.ToString(CultureInfo.InvariantCulture)
                + " spaceLeft=" + roster.SpaceLeft.ToString(CultureInfo.InvariantCulture)
                + " rosterSlotFirst=" + roster.RosterSlotFirst.ToString(CultureInfo.InvariantCulture)
                + " rosterSlotCount=" + roster.RosterSlotCount.ToString(CultureInfo.InvariantCulture));
            if (snapshot.Owner.Value != 0UL)
            {
                var house = new Oreo.Extensions.Bindings.House(snapshot.Owner);
                Oreo.Extensions.Bindings.HouseRecord houseRecord = house.ReadState();
                context.Log("[AE-TRACER] canon-house subject=" + id
                    + " owner=0x" + snapshot.Owner.Value.ToString("x16", CultureInfo.InvariantCulture)
                    + " status=" + houseRecord.Status
                    + " houseId=0x" + houseRecord.HouseId.Value.ToString("x16", CultureInfo.InvariantCulture)
                    + " credits=" + houseRecord.Credits.ToString(CultureInfo.InvariantCulture));
            }
        }
        catch (Exception ex)
        {
            context.Log("[AE-TRACER] canon subject=" + id + " error=" + ex.GetType().Name + ":" + ex.Message);
        }
    }

    /// <summary>
    /// Canonical generated TechnoReceiveDamage decision callback (R25 hook
    /// payload/result records). Observe an actual damaging hit and mark the
    /// per-object state for attach at the next update. The host's real damage
    /// pipeline continues to own the damage itself: this tracer never edits the
    /// payload or result, so it does not cancel or alter damage.
    /// </summary>
    public override void OnTechnoReceiveDamage(TechnoReceiveDamageHookPayload payload, TechnoReceiveDamageHookResult result)
    {
        _ = result; // Observe-only tracer: never mutate the decision.
        var context = _context;
        if (context == null) return;
        ulong subject = payload.Subject.Value;
        if (subject == 0 || payload.Damage <= 0) return;
        EnsureConfigured(context);
        if (!_enabled) return;
        try
        {
            var state = context.Techno(subject).Ext<AttachEffectState>();
            if (state.RemainingFrames > 0) return;
            state.RemainingFrames = _effectFrames;
            state.Stacks = 1;
            state.PendingAttach = 1;
            state.TotalAttached += 1;
            context.Log("[AE-TRACER] queued subject=0x" + subject.ToString("x16", CultureInfo.InvariantCulture)
                + " damage=" + payload.Damage.ToString(CultureInfo.InvariantCulture)
                + " frames=" + _effectFrames.ToString(CultureInfo.InvariantCulture));
        }
        catch (InvalidOperationException)
        {
            // Host refused the transient subject (e.g. already gone); ignore.
        }
    }

    /// <summary>
    /// Canonical generated TechnoUpdate event callback (R25). Reads the
    /// generated canonical bindings for diagnostics, applies queued modifiers
    /// once, and ticks the extension-owned duration using the typed C1 settings.
    /// </summary>
    public override void OnTechnoUpdate(TechnoUpdateHookPayload payload)
    {
        var context = _context;
        if (context == null) return;
        ulong subject = payload.Subject.Value;
        if (subject == 0) return;
        EnsureConfigured(context);
        LogCanonicalReads(context, subject);
        if (!_enabled) return;
        try
        {
            var tank = context.Techno(subject);
            var state = tank.Ext<AttachEffectState>();
            if (state.PendingAttach != 0)
            {
                state.PendingAttach = 0;
                // Generic stat modifier for the declared duration. Attaching an
                // animation is another existing generic action.
                tank.Modify(ModifierStat.FirepowerMultiplier, ModifierOp.Multiply,
                    _firepower, frames: _effectFrames, group: 0x41, source: tank);
                tank.AttachAnimation(AnimType.FromIndex(_animationIndex));
                context.Log("[AE-TRACER] attach subject=0x" + subject.ToString("x16", CultureInfo.InvariantCulture)
                    + " frames=" + _effectFrames.ToString(CultureInfo.InvariantCulture)
                    + " firepower=" + _firepower.ToString(CultureInfo.InvariantCulture)
                    + " anim=" + _animationIndex.ToString(CultureInfo.InvariantCulture));
            }

            if (state.RemainingFrames <= 0) return;
            state.RemainingFrames -= 1;
            if (state.RemainingFrames == 0)
            {
                // The timed modifier expires in the engine. A generic
                // DetachAnim/owned-animation handle and observed modifier expiry
                // are the remaining presentation/feedback gaps for full parity.
                context.Log("[AE-TRACER] expire subject=0x" + subject.ToString("x16", CultureInfo.InvariantCulture));
                state.Stacks = 0;
            }
        }
        catch (InvalidOperationException)
        {
            // Vanished object or refused typed operation: do not mutate state.
        }
    }
}

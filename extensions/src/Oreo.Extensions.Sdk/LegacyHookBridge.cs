using Oreo.Extensions.Bindings;
using Oreo.Extensions.Bindings.Events;
using Oreo.Extensions.Bindings.Operations;

namespace Oreo.Extensions;

// Bounded compatibility bridge between the generated EventModel hook records
// (Oreo.Extensions.Bindings.Events) and the frozen legacy Raw ABI *Call structs
// (Oreo.Extensions.Sdk.Raw/Raw/Abi.g.cs, generated from
// specs/abi/native-abi.v1.json). The frozen ABI structs must keep their fields;
// they are mod-facing compatibility inputs only. Generated dispatch decodes the
// wire ABI into the generated payload/result records and applies those results;
// this bridge lets an existing component override the legacy ref *Call method
// without the generator or component dispatch knowing the legacy field layout.
//
// Payload fields are mirrored in both directions so later components observe
// legacy mutations just as the old shared managed call struct did. Damage and
// Handled are mirrored to/from the generated result. The frozen Raw call has no
// HasResult field: an explicit prior generated HasResult is preserved when an
// old callback leaves Handled unchanged, and a legacy Handled change mirrors to
// both generated Handled and HasResult (the old handled decision is explicit).

internal static class LegacyHookBridge
{
    internal static TechnoReceiveDamageCall ToLegacy(TechnoReceiveDamageHookPayload payload, TechnoReceiveDamageHookResult result)
    {
        return new TechnoReceiveDamageCall
        {
            Subject = payload.Subject.Value,
            Attacker = payload.Attacker.Value,
            Warhead = payload.Warhead.Value,
            Damage = result.Damage,
            Distance = payload.Distance,
            IgnoreDefenses = payload.IgnoreDefenses,
            PreventPassengerEscape = payload.PreventPassengerEscape,
            AttackingHouse = payload.AttackingHouse.Value,
            Handled = result.Handled,
        };
    }

    internal static void ApplyLegacy(TechnoReceiveDamageCall call, TechnoReceiveDamageHookPayload payload, TechnoReceiveDamageHookResult result)
    {
        payload.Subject = new ObjectId(call.Subject);
        payload.Attacker = new ObjectId(call.Attacker);
        payload.Warhead = new WarheadRef(call.Warhead);
        payload.Distance = call.Distance;
        payload.IgnoreDefenses = call.IgnoreDefenses;
        payload.PreventPassengerEscape = call.PreventPassengerEscape;
        payload.AttackingHouse = new HouseId(call.AttackingHouse);
        ApplyDamageResult(call.Damage, call.Handled, result);
    }

    internal static TakeDamageCall ToLegacy(TakeDamageHookPayload payload, TakeDamageHookResult result)
    {
        return new TakeDamageCall
        {
            Subject = payload.Subject.Value,
            Attacker = payload.Attacker.Value,
            Warhead = payload.Warhead.Value,
            Damage = result.Damage,
            Handled = result.Handled,
        };
    }

    internal static void ApplyLegacy(TakeDamageCall call, TakeDamageHookPayload payload, TakeDamageHookResult result)
    {
        payload.Subject = new ObjectId(call.Subject);
        payload.Attacker = new ObjectId(call.Attacker);
        payload.Warhead = new WarheadRef(call.Warhead);
        ApplyDamageResult(call.Damage, call.Handled, result);
    }

    private static void ApplyDamageResult(long damage, bool handled, TechnoReceiveDamageHookResult result)
    {
        bool handledChanged = handled != result.Handled;
        result.Damage = damage;
        if (handledChanged)
        {
            result.Handled = handled;
            result.HasResult = handled;
        }
        else if (handled)
        {
            result.HasResult = true;
        }
    }

    private static void ApplyDamageResult(long damage, bool handled, TakeDamageHookResult result)
    {
        bool handledChanged = handled != result.Handled;
        result.Damage = damage;
        if (handledChanged)
        {
            result.Handled = handled;
            result.HasResult = handled;
        }
        else if (handled)
        {
            result.HasResult = true;
        }
    }

    internal static TechnoUpdateCall ToLegacy(TechnoUpdateHookPayload payload)
    {
        return new TechnoUpdateCall { Subject = payload.Subject.Value };
    }

    internal static void ApplyLegacy(TechnoUpdateCall call, TechnoUpdateHookPayload payload)
    {
        payload.Subject = new ObjectId(call.Subject);
    }

    internal static ObjectCreatedCall ToLegacy(ObjectCreatedHookPayload payload)
    {
        return new ObjectCreatedCall
        {
            Subject = payload.Subject.Value,
            Category = payload.Category,
            Owner = payload.Owner.Value,
        };
    }

    internal static void ApplyLegacy(ObjectCreatedCall call, ObjectCreatedHookPayload payload)
    {
        payload.Subject = new ObjectId(call.Subject);
        payload.Category = call.Category;
        payload.Owner = new HouseId(call.Owner);
    }
}

using System;
using System.Collections.Generic;
using Oreo.Extensions;

namespace TypedIniDemo;

/// <summary>
/// Round 57 sample consumer. On every real Techno update it reads the typed
/// configuration through <c>ctx.Techno(handle).TypeExt&lt;MyTechnoTypeExt&gt;()</c>
/// and pays deterministic marker credits to House 0 from the typed values:
///
/// - Enabled == false or AuraRange &lt;= 0: pays 1.
/// - Otherwise: AuraRange
///   + Mode (Aggressive 100 / Support 20 / Passive 0)
///   + Tag ("alpha" 7 / "none" 3 / other 1)
///   + Weight (2.25 =&gt; 25 / 0.5 =&gt; 5 / other 0)
///   + Scale (1.75 =&gt; 17 / 1.5 =&gt; 15 / other 0)
///   + Mask % 1000 + Cooldown % 1000 + Seed % 1000.
///
/// It also verifies on every update, through managed reference identity, that
/// (a) all objects of the same type hash (and both TypeExt access paths) see
/// exactly one instance, and (b) two different type hashes never share an
/// instance, even when their values are identical. A cache violation pays
/// 1,000,000 credits (a deterministic sentinel the Rust test rejects).
///
/// An invalid authored value or host read failure throws
/// OreoTypeExtensionException; the component catches it, verifies the
/// structured fields and message, checks that repeated reads throw the exact
/// same message, and pays 1,000 credits (or the 1,000,000 sentinel when the
/// diagnostic contract is violated).
///
/// Round 62: typed configuration caches belong to one rules/scenario epoch.
/// The generated pack reset export clears the registry caches on a new epoch
/// (new match or snapshot/load adoption) while keeping the registration, so
/// the next read re-parses from the current Host and intentionally returns a
/// new instance for the same type hash. The audit dictionaries below are
/// cleared whenever OreoTypeExtensionRegistry.Epoch changes: identity is
/// required per epoch, not across an intentional invalidation boundary.
/// </summary>
[OreoExtension(Id = "demo.typed.ini.consumer", Version = "1.0.0", Schema = 1)]
[OreoHookBinding(OreoAbi.HookTechnoUpdate)]
[OreoGlobal(OreoAbi.HookTechnoUpdate)]
public partial class TypedIniConsumerComponent : OreoExtensionBase
{
    public const int ErrorMarker = 1000;
    public const int ViolationMarker = 1000000;

    private ExtensionContext? _context;

    // Deliberately not [SaveField]: typed type configuration is static per
    // type, not per-object/per-component state, so these observations never
    // enter OEX1 state, credits or state hashes. The dictionaries are just
    // managed-side audit memory used by the cache-identity assertions.
    private readonly Dictionary<ulong, MyTechnoTypeExt> _configByHash = new();
    private readonly Dictionary<ulong, string> _errorMessageByHash = new();
    private long _cacheEpoch = long.MinValue;

    public override void OnRegister(ExtensionContext context)
    {
        _context = context;
    }

    public override void OnTechnoUpdate(ref TechnoUpdateCall call)
    {
        var ctx = _context;
        if (ctx == null) return;
        // Round 62: a scenario/rules epoch reset clears the registry cache while
        // keeping registrations. Drop the per-epoch identity/diagnostic audit
        // state before checking the freshly parsed instances; within one epoch
        // the same hash must still return the identical cached instance and
        // repeated invalid reads must still throw the identical message.
        var registryEpoch = OreoTypeExtensionRegistry.Epoch;
        if (registryEpoch != _cacheEpoch)
        {
            _cacheEpoch = registryEpoch;
            _configByHash.Clear();
            _errorMessageByHash.Clear();
        }
        var tank = ctx.Techno(call.Subject);
        var hash = tank.TypeNameHash;
        try
        {
            var cfg = tank.TypeExt<MyTechnoTypeExt>();
            if (_configByHash.TryGetValue(hash, out var first))
            {
                if (!ReferenceEquals(first, cfg))
                {
                    ctx.Houses[0].AddMoney(ViolationMarker);
                    return;
                }
            }
            else
            {
                foreach (var pair in _configByHash)
                {
                    if (pair.Key != hash && ReferenceEquals(pair.Value, cfg))
                    {
                        ctx.Houses[0].AddMoney(ViolationMarker);
                        return;
                    }
                }
                _configByHash[hash] = cfg;
            }
            // The category/hash overload must return the same cached instance.
            var viaCategory = ctx.TypeExt<MyTechnoTypeExt>(ObjectCategory.Techno, hash);
            if (!ReferenceEquals(viaCategory, cfg))
            {
                ctx.Houses[0].AddMoney(ViolationMarker);
                return;
            }
            long payout;
            if (!cfg.Enabled || cfg.AuraRange <= 0)
            {
                payout = 1;
            }
            else
            {
                payout = cfg.AuraRange;
                payout += cfg.Mode == AuraMode.Aggressive ? 100 : cfg.Mode == AuraMode.Support ? 20 : 0;
                payout += cfg.Tag == "alpha" ? 7 : cfg.Tag == "none" ? 3 : 1;
                payout += cfg.Weight == 2.25 ? 25 : cfg.Weight == 0.5 ? 5 : 0;
                payout += cfg.Scale == 1.75f ? 17 : cfg.Scale == 1.5f ? 15 : 0;
                payout += (long)(cfg.Mask % 1000UL);
                payout += cfg.Cooldown % 1000;
                payout += (long)(cfg.Seed % 1000UL);
            }
            ctx.Houses[0].AddMoney((int)payout);
        }
        catch (OreoTypeExtensionException ex)
        {
            var hashText = "0x" + hash.ToString("x16");
            var ok = ex.ExtensionType == typeof(MyTechnoTypeExt)
                && ex.ExtensionId == "TypedIniDemo.MyTechnoTypeExt"
                && ex.Category == ObjectCategory.Techno
                && ex.TypeNameHash == hash
                && !string.IsNullOrEmpty(ex.Key)
                && ex.Message.Contains("TypedIniDemo.MyTechnoTypeExt", StringComparison.Ordinal)
                && ex.Message.Contains("key '" + ex.Key + "'", StringComparison.Ordinal)
                && ex.Message.Contains(hashText, StringComparison.Ordinal)
                && !string.IsNullOrEmpty(ex.Reason);
            if (ok && ex.RawValue != null)
                ok = ex.Message.Contains("'" + ex.RawValue + "'", StringComparison.Ordinal);
            if (ok)
            {
                if (_errorMessageByHash.TryGetValue(hash, out var firstMessage))
                    ok = string.Equals(firstMessage, ex.Message, StringComparison.Ordinal);
                else
                    _errorMessageByHash[hash] = ex.Message;
            }
            ctx.Houses[0].AddMoney(ok ? ErrorMarker : ViolationMarker);
        }
    }
}

using System;
using Oreo.Extensions;

namespace DamageDemo;

[OreoExtension(Id = "demo.damage.shield", Version = "1.0.0", Schema = 1)]
[OreoGlobal]
public partial class ShieldComponent : OreoExtensionBase
{
    private ExtensionContext? _context;
    private UiNode? _uiRoot;

    [SaveField]
    public long Counter;

    [SaveField]
    public int Absorbed;

    [SaveField]
    public long Fires;

    [SaveField]
    public long Updates;

    [SaveField]
    public long LateUpdates;

    [SaveField]
    public long HouseUpdates;

    [SaveField]
    public long AnimUpdates;

    [SaveField]
    public long SuperLaunches;

    [SaveField]
    public long PutCount;

    [SaveField]
    public long RemovedCount;

    [SaveField]
    public long UiDrawCommands;

    [SaveField]
    public long HealthReads;

    [SaveField]
    public long PositionReads;

    [SaveField]
    public long HealthWrites;

    [SaveField]
    public long HealActions;

    [SaveField]
    public long StatsReads;

    [SaveField]
    public long MoneyActions;

    [SaveField]
    public long LogicUpdates;

    [SaveField]
    public long LogicLateUpdates;

    [SaveField]
    public long CreatedCount;

    [SaveField]
    public long DestroyedCount;

    [SaveField]
    public long Detonations;

    [SaveField]
    public long StateReads;

    [SaveField]
    public long RefReads;

    [SaveField]
    public long AmmoWrites;

    [SaveField]
    public long PercentWrites;

    [SaveField]
    public long MissionActions;

    [SaveField]
    public long RemoveActions;

    [SaveField]
    public long MissionWrites;

    [SaveField]
    public long LogActions;

    [SaveField]
    public long RankWrites;

    [SaveField]
    public long OwnerActions;

    [SaveField]
    public long OwnerWrites;

    [SaveField]
    public long DamageActions;

    [SaveField]
    public long KillActions;

    [SaveField]
    public long TeleportActions;

    [SaveField]
    public long DetonateActions;

    [SaveField]
    public long ConvertActions;

    [SaveField]
    public long FireWeaponActions;

    [SaveField]
    public long SpawnAnimActions;

    [SaveField]
    public long AttachAnimActions;

    [SaveField]
    public long AllowTypeActions;

    [SaveField]
    public long LaunchSuperActions;

    [SaveField]
    public long CreateActions;

    [SaveField]
    public long SetVarActions;

    [SaveField]
    public long ModifyActions;

    public override void OnRegister(ExtensionContext context)
    {
        _context = context;
        context.Log("ShieldComponent registered");
        _uiRoot = new UiNode("shield-panel", new UiRect(10, 10, 220, 90));
        _uiRoot.Add(new UiNode("shield-title", new UiRect(20, 20, 180, 24), "Shield"));
        _uiRoot.Add(new UiNode("shield-button", new UiRect(20, 52, 100, 32), "Toggle")
        {
            State = UiState.Hover,
            StateTemplate = "veraui.button",
        });
    }

    public override void OnFrame(long frame)
    {
        if (_uiRoot != null)
        {
            var list = new UiDrawList();
            var added = UiRenderer.Build(_uiRoot, list);
            UiDrawCommands += added;
            _context?.Log($"ui batch commands={list.Count} first={list.Commands[0].Kind}");
        }
        Counter += 1;
    }

    public override void OnScenarioStart()
    {
        Absorbed += 10;
    }

    public override void OnTechnoReceiveDamage(ref TechnoReceiveDamageCall call)
    {
        if (call.Damage > 0)
        {
            long absorbed = call.Damage < 4 ? call.Damage : 4;
            call.Damage -= absorbed;
            call.Handled = true;
        }
    }

    public override void OnTakeDamage(ref TakeDamageCall call)
    {
        if (call.Damage > 2)
        {
            call.Damage -= 2;
            call.Handled = true;
        }
    }

    public override void OnTechnoFireAt(ref TechnoFireAtCall call)
    {
        Fires += 1;
        _context?.Log($"ShieldComponent fire {call.Subject}->{call.Target} slot {call.WeaponIndex}");
    }

    public override void OnTechnoUpdate(ref TechnoUpdateCall call)
    {
        Updates += 1;
        var context = _context;
        if (context == null) return;
        // A zero subject cannot be wrapped as a Techno; every subject-scoped
        // typed call below then throws InvalidOperationException and is skipped,
        // matching the old refused-read/refused-write behavior. Host refusals
        // (range, read-only hook, unsupported property) surface as the same
        // InvalidOperationException from the typed facade.
        var techno = call.Subject != 0 ? context.Techno(call.Subject) : default;
        try
        {
            var health = techno.Health;
            HealthReads += 1;
            context.Log($"ShieldComponent sees health={health}");
        }
        catch (InvalidOperationException)
        {
            // Preserve the old skip on a refused read.
        }
        try
        {
            techno.Health = 200;
            HealthWrites += 1;
            context.Log("ShieldComponent set health=200");
            try
            {
                var updated = techno.Health;
                context.Log($"ShieldComponent sees health={updated}");
            }
            catch (InvalidOperationException)
            {
                // Preserve the old skip of the optional readback.
            }
        }
        catch (InvalidOperationException)
        {
            // Preserve the old skip on a refused write.
        }
        try
        {
            techno.Heal(25);
            HealActions += 1;
            try
            {
                // The typed verb is void; report the authoritative typed read
                // instead of the old action receipt (fake host: 225).
                context.Log($"ShieldComponent heal -> health={techno.Health}");
            }
            catch (InvalidOperationException)
            {
                context.Log("ShieldComponent heal");
            }
        }
        catch (InvalidOperationException)
        {
            // Preserve the old skip of the counter/log on a refused action.
        }
        try
        {
            var strength = techno.Strength;
            var percent = techno.HealthPercent;
            StatsReads += 1;
            context.Log($"ShieldComponent stats strength={strength} percent={percent}");
        }
        catch (InvalidOperationException)
        {
            // Both reads were required before; either refusal skips the block.
        }
        House owner = default;
        var hasOwner = false;
        try
        {
            owner = techno.Owner;
            hasOwner = true;
        }
        catch (InvalidOperationException)
        {
            // No owner read means no position log and no AddMoney.
        }
        try
        {
            var x = techno.X;
            var y = techno.Y;
            var z = techno.Z;
            if (hasOwner)
            {
                PositionReads += 1;
                context.Log($"ShieldComponent sees owner={owner.Index} pos=({x},{y},{z})");
            }
        }
        catch (InvalidOperationException)
        {
            // X/Y/Z were all required before; any refusal skips the block.
        }
        if (hasOwner)
        {
            try
            {
                owner.AddMoney(100);
                MoneyActions += 1;
                try
                {
                    // Typed verb is void; prefer the authoritative typed balance.
                    context.Log($"ShieldComponent add money -> credits={owner.Credits}");
                }
                catch (InvalidOperationException)
                {
                    // Hosts without the house Money read still log the accepted queue.
                    context.Log("ShieldComponent add money");
                }
            }
            catch (InvalidOperationException)
            {
                // Preserve the old skip on a refused AddMoney.
            }
        }
        try
        {
            var mission = techno.Mission;
            var ammo = techno.Ammo;
            var rank = techno.Rank;
            var cloaked = techno.Cloaked;
            StateReads += 1;
            context.Log($"ShieldComponent state mission={(byte)mission} ammo={ammo} rank={(int)rank} cloaked={(cloaked ? 1 : 0)}");
        }
        catch (InvalidOperationException)
        {
            // All four typed reads were required before; any refusal skips.
        }
        try
        {
            var typeRef = techno.TypeReference;
            var target = techno.TargetReference;
            var cell = techno.Cell;
            RefReads += 1;
            context.Log($"ShieldComponent refs type={typeRef.Value} target={target} cell=({cell.X},{cell.Y})");
        }
        catch (InvalidOperationException)
        {
            // Type/target/cell were all required before; any refusal skips.
        }
        try
        {
            techno.Ammo = 40;
            AmmoWrites += 1;
            try
            {
                var updatedAmmo = techno.Ammo;
                context.Log($"ShieldComponent set ammo=40 read={updatedAmmo}");
            }
            catch (InvalidOperationException)
            {
                // Preserve the old skip of the optional readback.
            }
        }
        catch (InvalidOperationException)
        {
            // Preserve the old skip on a refused write (for example no ammo store).
        }
        try
        {
            techno.HealthPercent = 50;
            PercentWrites += 1;
            try
            {
                var percentHealth = techno.Health;
                context.Log($"ShieldComponent set healthpercent=50 -> health={percentHealth}");
            }
            catch (InvalidOperationException)
            {
                // Preserve the old skip of the optional readback.
            }
        }
        catch (InvalidOperationException)
        {
            // Preserve the old skip on a refused write.
        }
        // The old action SetMission(5) and property Mission=5 both map to the
        // typed Mission setter. Keep both accepted commands so the two
        // counters/log lines and the final Guard mission are unchanged.
        try
        {
            techno.Mission = MissionType.Guard;
            MissionActions += 1;
            context.Log($"ShieldComponent set mission=5 -> queued={(int)MissionType.Guard}");
        }
        catch (InvalidOperationException)
        {
            // Preserve the old skip on a refused mission command.
        }
        try
        {
            techno.Remove();
            RemoveActions += 1;
            context.Log("ShieldComponent remove action");
        }
        catch (InvalidOperationException)
        {
            // Preserve the old skip on a refused remove.
        }
        try
        {
            techno.Mission = MissionType.Guard;
            MissionWrites += 1;
            context.Log("ShieldComponent set mission property=5");
        }
        catch (InvalidOperationException)
        {
            // Preserve the old skip on a refused write.
        }
        // Typed logging (the host Log action has no typed action verb).
        LogActions += 1;
        context.Log("ShieldComponent log action value=7");
        try
        {
            techno.Rank = VeterancyRank.Elite;
            RankWrites += 1;
            try
            {
                var currentRank = techno.Rank;
                context.Log($"ShieldComponent set rank=2 read={(int)currentRank}");
            }
            catch (InvalidOperationException)
            {
                // Typed Rank only reports 0/100/200; a host echoing the raw
                // set code (the fake probes store 2) is not a typed readback.
                context.Log("ShieldComponent set rank=2");
            }
        }
        catch (InvalidOperationException)
        {
            // Preserve the old skip on a refused rank write.
        }
        // House registration index 0 is the Russians in the sample arena. The
        // old SetOwner action and Owner property write both map to the typed
        // Owner setter; keep both so both counters/log lines remain.
        try
        {
            techno.Owner = context.Houses[0];
            OwnerActions += 1;
            context.Log("ShieldComponent set owner action");
        }
        catch (InvalidOperationException)
        {
            // Preserve the old skip on a refused owner command.
        }
        try
        {
            techno.Owner = context.Houses[0];
            OwnerWrites += 1;
            try
            {
                var updatedOwner = techno.Owner;
                context.Log($"ShieldComponent set owner read={updatedOwner.Index}");
            }
            catch (InvalidOperationException)
            {
                // Preserve the old skip of the optional readback.
            }
        }
        catch (InvalidOperationException)
        {
            // Preserve the old skip on a refused write.
        }
        try
        {
            techno.Damage(10);
            DamageActions += 1;
            context.Log("ShieldComponent damage action");
        }
        catch (InvalidOperationException)
        {
            // Preserve the old skip on a refused action.
        }
        try
        {
            techno.Kill();
            KillActions += 1;
            context.Log("ShieldComponent kill action");
        }
        catch (InvalidOperationException)
        {
            // Preserve the old skip on a refused action.
        }
        try
        {
            techno.Teleport(MapCell.At(10, 10));
            TeleportActions += 1;
            context.Log("ShieldComponent teleport action");
        }
        catch (InvalidOperationException)
        {
            // Preserve the old skip on a refused action.
        }
        try
        {
            context.DetonateWarhead(MapCell.At(10, 10), 10);
            DetonateActions += 1;
            context.Log("ShieldComponent detonate action");
        }
        catch (InvalidOperationException)
        {
            // Preserve the old skip on a refused action.
        }
        try
        {
            techno.ConvertTo(ObjectType.FromIndex(0));
            ConvertActions += 1;
            context.Log("ShieldComponent convert action");
        }
        catch (InvalidOperationException)
        {
            // Preserve the old skip on a refused action.
        }
        try
        {
            techno.FireWeapon(0);
            FireWeaponActions += 1;
            context.Log("ShieldComponent fire weapon action");
        }
        catch (InvalidOperationException)
        {
            // Preserve the old skip on a refused action.
        }
        // Typed PlayAnimation targets the techno's own cell; the sample's
        // SpawnAnim deliberately targets cell (10, 10), which only the raw
        // action carries. This single raw call is kept for that target.
        if (context.TryAction(OreoAction.SpawnAnim, unchecked((ulong)MapCell.At(10, 10).PackedReference), 0, out _))
        {
            SpawnAnimActions += 1;
            context.Log("ShieldComponent spawn anim action");
        }
        try
        {
            techno.AttachAnimation(AnimType.FromIndex(0));
            AttachAnimActions += 1;
            context.Log("ShieldComponent attach anim action");
        }
        catch (InvalidOperationException)
        {
            // Preserve the old skip on a refused action.
        }
        try
        {
            context.Houses[0].AllowType(ObjectType.FromIndex(0));
            AllowTypeActions += 1;
            context.Log("ShieldComponent allow type action");
        }
        catch (InvalidOperationException)
        {
            // Preserve the old skip on a refused action.
        }
        try
        {
            context.Houses[0].LaunchSuperWeapon(0);
            LaunchSuperActions += 1;
            context.Log("ShieldComponent launch super action");
        }
        catch (InvalidOperationException)
        {
            // Preserve the old skip on a refused action.
        }
        try
        {
            // Type index 0 for house registration index 0 (Russians) at (10, 10).
            context.CreateObject(MapCell.At(10, 10), ObjectType.FromIndex(0), context.Houses[0]);
            CreateActions += 1;
            context.Log("ShieldComponent create object action");
        }
        catch (InvalidOperationException)
        {
            // Preserve the old skip on a refused action.
        }
        try
        {
            context.Variables[1] = 42;
            SetVarActions += 1;
            context.Log("ShieldComponent set var action");
        }
        catch (InvalidOperationException)
        {
            // Preserve the old skip on a refused variable write.
        }
        // FirepowerMultiplier, Add, frames -1 (unlimited), value 65536 (1.0 in
        // 16.16). The old packed Modify action and the direct modify callback
        // each queued a modifier; two typed Modify calls keep both commands,
        // counters and log lines (the typed verb hides the modifier handle).
        try
        {
            techno.Modify(ModifierStat.FirepowerMultiplier, ModifierOp.Add, 65536, frames: -1, group: 0);
            ModifyActions += 1;
            context.Log("ShieldComponent modify action");
        }
        catch (InvalidOperationException)
        {
            // Preserve the old skip on a refused modify.
        }
        try
        {
            techno.Modify(ModifierStat.FirepowerMultiplier, ModifierOp.Add, 65536, frames: -1, group: 0);
            context.Log("ShieldComponent modify callback");
        }
        catch (InvalidOperationException)
        {
            // Preserve the old skip on a refused modify.
        }
    }

    public override void OnTechnoLateUpdate(ref TechnoLateUpdateCall call)
    {
        LateUpdates += 1;
    }

    public override void OnHouseUpdate(ref HouseUpdateCall call)
    {
        HouseUpdates += 1;
    }

    public override void OnAnimUpdate(ref AnimUpdateCall call)
    {
        AnimUpdates += 1;
    }

    public override void OnSuperWeaponLaunch(ref SuperWeaponLaunchCall call)
    {
        SuperLaunches += 1;
        _context?.Log($"ShieldComponent super {call.SuperType} house {call.House} cell {call.Cell}");
    }

    public override void OnLogicUpdate(ref LogicUpdateCall call)
    {
        LogicUpdates += 1;
        _context?.Log($"ShieldComponent logic update frame={call.Frame}");
    }

    public override void OnLogicLateUpdate(ref LogicLateUpdateCall call)
    {
        LogicLateUpdates += 1;
        _context?.Log($"ShieldComponent logic late frame={call.Frame}");
    }

    public override void OnObjectCreated(ref ObjectCreatedCall call)
    {
        CreatedCount += 1;
        _context?.Log($"ShieldComponent created subject={call.Subject} category={call.Category} owner={call.Owner}");
    }

    public override void OnObjectDestroyed(ref ObjectDestroyedCall call)
    {
        DestroyedCount += 1;
        _context?.Log($"ShieldComponent destroyed subject={call.Subject}");
    }

    public override void OnBulletDetonate(ref BulletDetonateCall call)
    {
        Detonations += 1;
        _context?.Log($"ShieldComponent detonate subject={call.Subject} cell={call.Cell} warhead={call.Warhead}");
    }

    public override void OnTechnoPut(ref TechnoPutCall call)
    {
        PutCount += 1;
    }

    public override void OnTechnoRemove(ref TechnoRemoveCall call)
    {
        RemovedCount += 1;
    }
}

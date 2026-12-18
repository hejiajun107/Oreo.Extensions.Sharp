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
        if (_context == null) return;
        if (_context.TryGetProperty(call.Subject, OreoProperty.Health, out var health))
        {
            HealthReads += 1;
            _context.Log($"ShieldComponent sees health={health}");
        }
        if (_context.TrySetProperty(call.Subject, OreoProperty.Health, 200))
        {
            HealthWrites += 1;
            _context.Log("ShieldComponent set health=200");
            if (_context.TryGetProperty(call.Subject, OreoProperty.Health, out var updated))
                _context.Log($"ShieldComponent sees health={updated}");
        }
        if (_context.TryAction(OreoAction.Heal, call.Subject, 25, out var healed))
        {
            HealActions += 1;
            _context.Log($"ShieldComponent heal -> health={healed}");
        }
        var hasStrength = _context.TryGetProperty(call.Subject, OreoProperty.Strength, out var strength);
        var hasPercent = _context.TryGetProperty(call.Subject, OreoProperty.HealthPercent, out var percent);
        if (hasStrength && hasPercent)
        {
            StatsReads += 1;
            _context.Log($"ShieldComponent stats strength={strength} percent={percent}");
        }
        var hasOwner = _context.TryGetProperty(call.Subject, OreoProperty.Owner, out var owner);
        var hasX = _context.TryGetProperty(call.Subject, OreoProperty.X, out var x);
        var hasY = _context.TryGetProperty(call.Subject, OreoProperty.Y, out var y);
        var hasZ = _context.TryGetProperty(call.Subject, OreoProperty.Z, out var z);
        if (hasOwner && hasX && hasY && hasZ)
        {
            PositionReads += 1;
            _context.Log($"ShieldComponent sees owner={owner} pos=({x},{y},{z})");
        }
        if (hasOwner && _context.TryAction(OreoAction.AddMoney, (ulong)owner, 100, out var credits))
        {
            MoneyActions += 1;
            _context.Log($"ShieldComponent add money -> credits={credits}");
        }
        var hasMission = _context.TryGetProperty(call.Subject, OreoProperty.Mission, out var mission);
        var hasAmmo = _context.TryGetProperty(call.Subject, OreoProperty.Ammo, out var ammo);
        var hasRank = _context.TryGetProperty(call.Subject, OreoProperty.Rank, out var rank);
        var hasCloak = _context.TryGetProperty(call.Subject, OreoProperty.Cloaked, out var cloaked);
        if (hasMission && hasAmmo && hasRank && hasCloak)
        {
            StateReads += 1;
            _context.Log($"ShieldComponent state mission={mission} ammo={ammo} rank={rank} cloaked={cloaked}");
        }
        var hasType = _context.TryGetProperty(call.Subject, OreoProperty.Type, out var typeRef);
        var hasTarget = _context.TryGetProperty(call.Subject, OreoProperty.Target, out var target);
        var hasCell = _context.TryGetProperty(call.Subject, OreoProperty.Cell, out var cell);
        if (hasType && hasTarget && hasCell)
        {
            RefReads += 1;
            _context.Log($"ShieldComponent refs type={typeRef} target={target} cell={cell}");
        }
        if (_context.TrySetProperty(call.Subject, OreoProperty.Ammo, 40))
        {
            AmmoWrites += 1;
            if (_context.TryGetProperty(call.Subject, OreoProperty.Ammo, out var updatedAmmo))
                _context.Log($"ShieldComponent set ammo=40 read={updatedAmmo}");
        }
        if (_context.TrySetProperty(call.Subject, OreoProperty.HealthPercent, 50))
        {
            PercentWrites += 1;
            if (_context.TryGetProperty(call.Subject, OreoProperty.Health, out var percentHealth))
                _context.Log($"ShieldComponent set healthpercent=50 -> health={percentHealth}");
        }
        if (_context.TryAction(OreoAction.SetMission, call.Subject, 5, out var queuedMission))
        {
            MissionActions += 1;
            _context.Log($"ShieldComponent set mission=5 -> queued={queuedMission}");
        }
        if (_context.TryAction(OreoAction.Remove, call.Subject, 0, out _))
        {
            RemoveActions += 1;
            _context.Log("ShieldComponent remove action");
        }
        if (_context.TrySetProperty(call.Subject, OreoProperty.Mission, 5))
        {
            MissionWrites += 1;
            _context.Log("ShieldComponent set mission property=5");
        }
        if (_context.TryAction(OreoAction.Log, 0, 7, out var loggedValue))
        {
            LogActions += 1;
            _context.Log($"ShieldComponent log action value={loggedValue}");
        }
        if (_context.TrySetProperty(call.Subject, OreoProperty.Rank, 2))
        {
            RankWrites += 1;
            if (_context.TryGetProperty(call.Subject, OreoProperty.Rank, out var currentRank))
                _context.Log($"ShieldComponent set rank=2 read={currentRank}");
        }
        // House reference: bit 47 set, house registration index 0 (Russians in
        // the sample arena); the fake probe host accepts the action too.
        if (_context.TryAction(OreoAction.SetOwner, call.Subject, 0x0000_8000_0000_0000L, out _))
        {
            OwnerActions += 1;
            _context.Log("ShieldComponent set owner action");
        }
        if (_context.TrySetProperty(call.Subject, OreoProperty.Owner, 0x0000_8000_0000_0000L))
        {
            OwnerWrites += 1;
            if (_context.TryGetProperty(call.Subject, OreoProperty.Owner, out var updatedOwner))
                _context.Log($"ShieldComponent set owner read={updatedOwner}");
        }
        if (_context.TryAction(OreoAction.Damage, call.Subject, 10, out _))
        {
            DamageActions += 1;
            _context.Log("ShieldComponent damage action");
        }
        if (_context.TryAction(OreoAction.Kill, call.Subject, 0, out _))
        {
            KillActions += 1;
            _context.Log("ShieldComponent kill action");
        }
        // Cell reference for (10, 10): kind bits 48..52 = 2, x << 16 | y.
        if (_context.TryAction(OreoAction.Teleport, call.Subject, 0x0002_0000_000A_000A, out _))
        {
            TeleportActions += 1;
            _context.Log("ShieldComponent teleport action");
        }
        if (_context.TryAction(OreoAction.DetonateWarhead, 0x0002_0000_000A_000A, 10, out _))
        {
            DetonateActions += 1;
            _context.Log("ShieldComponent detonate action");
        }
        if (_context.TryAction(OreoAction.Convert, call.Subject, 0, out _))
        {
            ConvertActions += 1;
            _context.Log("ShieldComponent convert action");
        }
        if (_context.TryAction(OreoAction.FireWeapon, call.Subject, 0, out _))
        {
            FireWeaponActions += 1;
            _context.Log("ShieldComponent fire weapon action");
        }
        if (_context.TryAction(OreoAction.SpawnAnim, 0x0002_0000_000A_000A, 0, out _))
        {
            SpawnAnimActions += 1;
            _context.Log("ShieldComponent spawn anim action");
        }
        if (_context.TryAction(OreoAction.AttachAnim, call.Subject, 0, out _))
        {
            AttachAnimActions += 1;
            _context.Log("ShieldComponent attach anim action");
        }
        if (_context.TryAction(OreoAction.AllowType, 0x0000_8000_0000_0000L, 0, out _))
        {
            AllowTypeActions += 1;
            _context.Log("ShieldComponent allow type action");
        }
        if (_context.TryAction(OreoAction.LaunchSuperWeapon, 0x0000_8000_0000_0000L, 0, out _))
        {
            LaunchSuperActions += 1;
            _context.Log("ShieldComponent launch super action");
        }
        // type index 0, house index 0 (Russians) packed into value.
        if (_context.TryAction(OreoAction.CreateObject, 0x0002_0000_000A_000A, 0, out _))
        {
            CreateActions += 1;
            _context.Log("ShieldComponent create object action");
        }
        if (_context.TryAction(OreoAction.SetVar, 1, 42, out _))
        {
            SetVarActions += 1;
            _context.Log("ShieldComponent set var action");
        }
        // FirepowerMultiplier(39), op Add(0), frames -1 (unlimited), value 0x10000 (1.0).
        if (_context.TryAction(OreoAction.Modify, call.Subject, unchecked((long)0xFFFF_0027_0001_0000UL), out _))
        {
            ModifyActions += 1;
            _context.Log("ShieldComponent modify action");
        }
        if (_context.TryModify(call.Subject, 39, 0, 0x10000, -1, 0, 0, out var modifyHandle)
            && modifyHandle > 0)
        {
            _context.Log("ShieldComponent modify callback");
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

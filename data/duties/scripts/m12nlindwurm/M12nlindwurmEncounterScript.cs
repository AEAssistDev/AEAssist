using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Mechanics;

namespace AEAssist4.DutyScripts.M12nlindwurm;

/// <summary>
/// Generated ECS encounter script from BossModReborn CFC 1074 for duty 'm12nlindwurm' (Territory 1326).
/// </summary>
public sealed class M12nlindwurmEncounterScript : EcsEncounterModule
{
    public const string Key = "m12nlindwurm";
    public const uint MapTerritoryId = 1326u;

    public override string DutyKey => Key;
    public override uint TerritoryId => MapTerritoryId;

    public M12nlindwurmEncounterScript()
        : base(ArenaBoundsSpec.Rect(new Vector2(100f, 100f), 20f, 15f, 0f))
    {
        RegisterComponents();
    }

    protected override void BuildBlueprint(DutyEcsBuilder b)
    {
        // Source: Dawntrail/Raid/M12NLindwurm/M12NLindwurm.cs
        b.BaseArena(ArenaBoundsSpec.Rect(new Vector2(100f, 100f), 20f, 15f, 0f));
        b.Oid(0x4AF7u, 10, isBoss: true);
        b.SimpleAoe(48095u, HazardShape.Rect, 30f, 17.5f, 0f, AoeOriginSource.CastLocation, isCharge: false);
        b.SimpleAoe(48090u, HazardShape.Rect, 30f, 4f, 0f, AoeOriginSource.CastLocation, isCharge: false);
        b.SimpleAoe(48091u, HazardShape.Rect, 30f, 4f, 0f, AoeOriginSource.CastLocation, isCharge: false);
        b.SimpleAoe(48092u, HazardShape.Rect, 30f, 4f, 0f, AoeOriginSource.CastLocation, isCharge: false);
        b.SimpleAoe(48093u, HazardShape.Rect, 30f, 4f, 0f, AoeOriginSource.CastLocation, isCharge: false);
        b.SimpleAoe(48094u, HazardShape.Rect, 30f, 4f, 0f, AoeOriginSource.CastLocation, isCharge: false);
        b.SimpleAoe(46202u, HazardShape.Circle, 2f, 0f, 0f, AoeOriginSource.CastLocation, isCharge: false);
        b.SimpleAoe(46203u, HazardShape.Circle, 2f, 0f, 0f, AoeOriginSource.CastLocation, isCharge: false);
        b.SimpleAoe(46207u, HazardShape.Rect, 30f, 5f, 0f, AoeOriginSource.CastLocation, isCharge: false);
        b.SimpleAoe(46205u, HazardShape.Rect, 15f, 5f, 0f, AoeOriginSource.CastLocation, isCharge: false);
        b.SimpleAoe(46189u, HazardShape.Cone, 35f, 1.047f, 0f, AoeOriginSource.CastLocation, isCharge: false);
        b.CombatHint(CombatHintKind.Raidwide, actionId: 47552u, statusId: 0u, severity: 3, hintCode: "raidwide");
        b.CombatHint(CombatHintKind.Raidwide, actionId: 48096u, statusId: 0u, severity: 3, hintCode: "raidwide");
        b.CombatHint(CombatHintKind.Raidwide, actionId: 47549u, statusId: 0u, severity: 3, hintCode: "raidwide");
        b.CombatHint(CombatHintKind.Raidwide, actionId: 46228u, statusId: 0u, severity: 3, hintCode: "raidwide");
    }

    protected override void OnInitializeComponents()
    {
        base.OnInitializeComponents();
        RegisterComponents();
    }

    private void RegisterComponents()
    {
        ActivatePersistentComponent(new StackWithIconComponent(this, 93u, 46212u, 6f, durationSec: 5f));
        ActivatePersistentComponent(new SpreadFromIconComponent(this, 139u, 6f, durationSec: 5.1f, clearActionId: 46211u));
        ActivatePersistentComponent(new SpreadFromIconComponent(this, 376u, 5f, durationSec: 5f, clearActionId: 46208u));
        ActivatePersistentComponent(new BaitAwayComponent(this, HazardShape.Circle, 6f, 0f, actionId: 46227u, iconId: 344u, tetherId: 0u, isTankBuster: false));
    }
}

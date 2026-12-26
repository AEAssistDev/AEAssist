using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Mechanics;

namespace AEAssist4.DutyScripts.M09nvampfatale;

/// <summary>
/// Generated ECS encounter script from BossModReborn CFC 1068 for duty 'm09nvampfatale' (Territory 1320).
/// </summary>
public sealed class M09nvampfataleEncounterScript : EcsEncounterModule
{
    public const string Key = "m09nvampfatale";
    public const uint MapTerritoryId = 1320u;

    public override string DutyKey => Key;
    public override uint TerritoryId => MapTerritoryId;

    public M09nvampfataleEncounterScript()
        : base(ArenaBoundsSpec.Rect(new Vector2(100f, 100f), 20f, 20f))
    {
        RegisterComponents();
    }

    protected override void BuildBlueprint(DutyEcsBuilder b)
    {
        // Source: Dawntrail/Raid/M09NVampFatale/M09NVampFatale.cs
        b.BaseArena(ArenaBoundsSpec.Rect(new Vector2(100f, 100f), 20f, 20f));
        b.Oid(0x4ADCu, 10, isBoss: true);
        b.SimpleAoe(45897u, HazardShape.Cross, 40f, 3f, 0f, AoeOriginSource.CastLocation, isCharge: false);
        b.SimpleAoe(45894u, HazardShape.Circle, 5f, 0f, 0f, AoeOriginSource.CastLocation, isCharge: false);
        b.SimpleAoe(45877u, HazardShape.Rect, 10f, 10f, 0f, AoeOriginSource.CastLocation, isCharge: false);
        b.SimpleAoe(45901u, HazardShape.Circle, 8f, 0f, 0f, AoeOriginSource.CastLocation, isCharge: false);
        b.SimpleAoe(45878u, HazardShape.Rect, 32f, 2.5f, 0f, AoeOriginSource.CastLocation, isCharge: false);
        b.SimpleAoe(45879u, HazardShape.Rect, 32f, 2.5f, 0f, AoeOriginSource.CastLocation, isCharge: false);
        b.SimpleAoe(45880u, HazardShape.Rect, 32f, 2.5f, 0f, AoeOriginSource.CastLocation, isCharge: false);
        b.SimpleAoe(45899u, HazardShape.Circle, 10f, 0f, 0f, AoeOriginSource.CastLocation, isCharge: false);
        b.SimpleAoe(45910u, HazardShape.Cone, 64f, 1.571f, 0f, AoeOriginSource.CastLocation, isCharge: false);
        b.SimpleAoe(45911u, HazardShape.Cone, 64f, 1.571f, 0f, AoeOriginSource.CastLocation, isCharge: false);
        b.SimpleAoe(45906u, HazardShape.Cone, 64f, 1.571f, 0f, AoeOriginSource.CastLocation, isCharge: false);
        b.SimpleAoe(45907u, HazardShape.Cone, 64f, 1.571f, 0f, AoeOriginSource.CastLocation, isCharge: false);
        b.SimpleAoe(45912u, HazardShape.Cone, 64f, 1.571f, 0f, AoeOriginSource.CastLocation, isCharge: false);
        b.SimpleAoe(45913u, HazardShape.Cone, 64f, 1.571f, 0f, AoeOriginSource.CastLocation, isCharge: false);
        b.SimpleAoe(45908u, HazardShape.Cone, 64f, 1.571f, 0f, AoeOriginSource.CastLocation, isCharge: false);
        b.SimpleAoe(45909u, HazardShape.Cone, 64f, 1.571f, 0f, AoeOriginSource.CastLocation, isCharge: false);
        b.CombatHint(CombatHintKind.Raidwide, actionId: 45892u, statusId: 0u, severity: 3, hintCode: "raidwide");
        b.CombatHint(CombatHintKind.Raidwide, actionId: 45886u, statusId: 0u, severity: 3, hintCode: "raidwide");
        b.CombatHint(CombatHintKind.Raidwide, actionId: 45888u, statusId: 0u, severity: 3, hintCode: "raidwide");
        b.CombatHint(CombatHintKind.Raidwide, actionId: 45889u, statusId: 0u, severity: 3, hintCode: "raidwide");
        b.CombatHint(CombatHintKind.Raidwide, actionId: 45921u, statusId: 0u, severity: 3, hintCode: "raidwide");
    }

    protected override void OnInitializeComponents()
    {
        base.OnInitializeComponents();
        RegisterComponents();
    }

    private void RegisterComponents()
    {
        ActivatePersistentComponent(new VoidzoneComponent(this, 3f, entityDataId: 19174u, dropActionId: 0u));
        ActivatePersistentComponent(new VoidzoneComponent(this, 3f, entityDataId: 19173u, dropActionId: 0u));
        ActivatePersistentComponent(new TowerComponent(this, 45883u, defaultRadiusYalms: 3f, defaultMinSoakers: 1, defaultMaxSoakers: 1));
        ActivatePersistentComponent(new SpreadFromCastComponent(this, 45896u, 6f));
        ActivatePersistentComponent(new StackWithCastComponent(this, 45925u, 5f, isDonutStack: false, donutInnerRadiusYalms: 0f));
        ActivatePersistentComponent(new SpreadFromCastComponent(this, 45923u, 5f));
        ActivatePersistentComponent(new SpreadFromCastComponent(this, 45916u, 15f));
        ActivatePersistentComponent(new SpreadFromCastComponent(this, 45915u, 6f));
    }
}

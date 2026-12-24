using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Mechanics;

namespace AEAssist4.DutyScripts.Eurekaorthos1108;

/// <summary>
/// Generated from BossModReborn CFC 906 for duty 'eurekaorthos_1108' (Territory 1108).
/// </summary>
public sealed class Eurekaorthos1108EncounterScript : EncounterModule, IEncounterScript
{
    public const string Key = "eurekaorthos_1108";
    public const uint MapTerritoryId = 1108u;

    public string DutyKey => Key;
    public uint TerritoryId => MapTerritoryId;

    public Eurekaorthos1108EncounterScript()
        : base(ArenaBoundsSpec.Circle(new Vector2(-600f, -300f), 19.5f))
    {
        RegisterComponents();
    }

    public void ApplyStrategy(DutyStrategySelection? selection) => ApplyStrategySelection(selection);
    public new void ResetRun() => base.ResetRun();
    protected override void OnInitializeComponents() => RegisterComponents();

    private void RegisterComponents()
    {
        // Source: Endwalker/DeepDungeon/EurekaOrthos/DD99Excalibur.cs
        // TODO(BMR-CUSTOM): IceBloomCross: untranslated component 'GenericAOEs'
        // TODO(BMR-CUSTOM): Steelstrike: custom AddAIHints()
        // TODO(BMR-CUSTOM): ThermalDivideSides: untranslated component 'GenericAOEs'
        ActivatePersistentComponent(new SimpleAoeComponent(this, 31327u, HazardShape.Circle, 10f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
        ActivatePersistentComponent(new SimpleAoeComponent(this, 31328u, HazardShape.Donut, 40f, 5f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
        ActivatePersistentComponent(new SimpleAoeComponent(this, 31344u, HazardShape.Circle, 8f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
        ActivatePersistentComponent(new SimpleAoeComponent(this, 31346u, HazardShape.Circle, 6f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
        ActivatePersistentComponent(new SimpleAoeComponent(this, 31347u, HazardShape.Circle, 6f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
        ActivatePersistentComponent(new SimpleAoeComponent(this, 32701u, HazardShape.Rect, 40f, 4f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
        ActivatePersistentComponent(new SimpleAoeComponent(this, 31342u, HazardShape.Cone, 80f, 0.393f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
        ActivatePersistentComponent(new SimpleAoeComponent(this, 31341u, HazardShape.DonutSector, 22f, 1.571f, 17f, AoeOriginSource.SourceActor, isChargeRect: false));
        ActivatePersistentComponent(new SimpleAoeComponent(this, 31340u, HazardShape.DonutSector, 12f, 1.571f, 7f, AoeOriginSource.SourceActor, isChargeRect: false));
        ActivatePersistentComponent(new SimpleAoeComponent(this, 31339u, HazardShape.DonutSector, 7f, 1.571f, 2f, AoeOriginSource.SourceActor, isChargeRect: false));
    }
}

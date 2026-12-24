using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Mechanics;

namespace AEAssist4.DutyScripts.Eurekaorthos1105;

/// <summary>
/// Generated from BossModReborn CFC 903 for duty 'eurekaorthos_1105' (Territory 1105).
/// </summary>
public sealed class Eurekaorthos1105EncounterScript : EncounterModule, IEncounterScript
{
    public const string Key = "eurekaorthos_1105";
    public const uint MapTerritoryId = 1105u;

    public string DutyKey => Key;
    public uint TerritoryId => MapTerritoryId;

    public Eurekaorthos1105EncounterScript()
        : base(ArenaBoundsSpec.Circle(new Vector2(-300f, -300f), 20f))
    {
        RegisterComponents();
    }

    public void ApplyStrategy(DutyStrategySelection? selection) => ApplyStrategySelection(selection);
    public new void ResetRun() => base.ResetRun();
    protected override void OnInitializeComponents() => RegisterComponents();

    private void RegisterComponents()
    {
        // Source: Endwalker/DeepDungeon/EurekaOrthos/DD70Aeturna.cs
        // TODO(BMR-CUSTOM): Shatter: untranslated component 'GenericAOEs'
        ActivatePersistentComponent(new SimpleAoeComponent(this, 31438u, HazardShape.Circle, 5f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
        ActivatePersistentComponent(new SimpleAoeComponent(this, 31441u, HazardShape.Circle, 3f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
        ActivatePersistentComponent(new SimpleAoeComponent(this, 31437u, HazardShape.Donut, 30f, 6f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
        ActivatePersistentComponent(new SimpleAoeComponent(this, 31436u, HazardShape.Circle, 15f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
        ActivatePersistentComponent(new TetherComponent(this, 15u, TetherMechanicKind.StretchTether, distanceYalms: 5.7f));
        ActivatePersistentComponent(new CombatHintsComponent(this, [
            new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 31435u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
            new CombatHintRule { Kind = CombatHintKind.TankBuster, ActionId = 31445u, StatusId = 0u, Severity = 4, HintCode = "tankbuster" },
        ]));
    }
}

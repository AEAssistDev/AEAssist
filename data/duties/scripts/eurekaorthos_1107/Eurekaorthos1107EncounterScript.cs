using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Mechanics;

namespace AEAssist4.DutyScripts.Eurekaorthos1107;

/// <summary>
/// Generated from BossModReborn CFC 905 for duty 'eurekaorthos_1107' (Territory 1107).
/// </summary>
public sealed class Eurekaorthos1107EncounterScript : EncounterModule, IEncounterScript
{
    public const string Key = "eurekaorthos_1107";
    public const uint MapTerritoryId = 1107u;

    public string DutyKey => Key;
    public uint TerritoryId => MapTerritoryId;

    public Eurekaorthos1107EncounterScript()
        : base(ArenaBoundsSpec.Rect(new Vector2(-300f, -300f), 20f, 20f))
    {
        RegisterComponents();
    }

    public void ApplyStrategy(DutyStrategySelection? selection) => ApplyStrategySelection(selection);
    public new void ResetRun() => base.ResetRun();
    protected override void OnInitializeComponents() => RegisterComponents();

    private void RegisterComponents()
    {
        // Source: Endwalker/DeepDungeon/EurekaOrthos/DD90Administrator.cs
        // TODO(BMR-CUSTOM): AetheroChemicalLaserCombo: untranslated component 'GenericAOEs'
        ActivatePersistentComponent(new SimpleAoeComponent(this, 31461u, HazardShape.Circle, 6f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
        ActivatePersistentComponent(new SimpleAoeComponent(this, 32832u, HazardShape.Cone, 50f, 1.047f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
        ActivatePersistentComponent(new SimpleAoeComponent(this, 32833u, HazardShape.Rect, 40f, 2.5f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
        ActivatePersistentComponent(new SimpleAoeComponent(this, 31452u, HazardShape.Rect, 40f, 2.5f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
        ActivatePersistentComponent(new CombatHintsComponent(this, [
            new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 31456u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
        ]));
    }
}

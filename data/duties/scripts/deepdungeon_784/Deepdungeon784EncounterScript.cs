using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Mechanics;

namespace AEAssist4.DutyScripts.Deepdungeon784;

/// <summary>
/// Generated from BossModReborn CFC 547 for duty 'deepdungeon_784' (Territory 784).
/// </summary>
public sealed class Deepdungeon784EncounterScript : EncounterModule, IEncounterScript
{
    public const string Key = "deepdungeon_784";
    public const uint MapTerritoryId = 784u;

    public string DutyKey => Key;
    public uint TerritoryId => MapTerritoryId;

    public Deepdungeon784EncounterScript()
        : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
    {
        RegisterComponents();
    }

    public void ApplyStrategy(DutyStrategySelection? selection) => ApplyStrategySelection(selection);
    public new void ResetRun() => base.ResetRun();
    protected override void OnInitializeComponents() => RegisterComponents();

    private void RegisterComponents()
    {
        // Source: Stormblood/DeepDungeon/DD80Kajigakaka.cs
        // TODO(BMR-CUSTOM): SphereShatter: untranslated component 'GenericAOEs'
        ActivatePersistentComponent(new SimpleAoeComponent(this, 11989u, HazardShape.Rect, 82f, 2f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
        ActivatePersistentComponent(new SimpleAoeComponent(this, 11990u, HazardShape.Circle, 6.5f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
        ActivatePersistentComponent(new SimpleAoeComponent(this, 11985u, HazardShape.Cone, 12.5f, 1.047f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
        ActivatePersistentComponent(new CombatHintsComponent(this, [
            new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 11987u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
        ]));
    }
}

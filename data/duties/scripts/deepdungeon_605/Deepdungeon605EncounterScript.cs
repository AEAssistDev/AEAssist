using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Mechanics;

namespace AEAssist4.DutyScripts.Deepdungeon605;

/// <summary>
/// Generated from BossModReborn CFC 216 for duty 'deepdungeon_605' (Territory 605).
/// </summary>
public sealed class Deepdungeon605EncounterScript : EncounterModule, IEncounterScript
{
    public const string Key = "deepdungeon_605";
    public const uint MapTerritoryId = 605u;

    public string DutyKey => Key;
    public uint TerritoryId => MapTerritoryId;

    public Deepdungeon605EncounterScript()
        : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
    {
        RegisterComponents();
    }

    public void ApplyStrategy(DutyStrategySelection? selection) => ApplyStrategySelection(selection);
    public new void ResetRun() => base.ResetRun();
    protected override void OnInitializeComponents() => RegisterComponents();

    private void RegisterComponents()
    {
        // Source: Heavensward/DeepDungeon/DD180Dendainsonne.cs
        // TODO(BMR-CUSTOM): DD180Dendainsonne: non-trivial state machine 'DD180DendainsonneStates'
        // TODO(BMR-CUSTOM): DD180Dendainsonne: custom Raw.Update in 'DD180DendainsonneStates'
        // TODO(BMR-CUSTOM): EncounterHints: custom 'BossComponent' subclass
        ActivatePersistentComponent(new SimpleAoeComponent(this, 7165u, HazardShape.Cone, 51.6f, 0.524f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
        ActivatePersistentComponent(new VoidzoneComponent(this, 10f, entityDataId: 6384u, dropActionId: 0u));
        ActivatePersistentComponent(new SimpleAoeComponent(this, 7163u, HazardShape.Circle, 6f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
        ActivatePersistentComponent(new SimpleAoeComponent(this, 7162u, HazardShape.Cone, 16.6f, 1.047f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
        ActivatePersistentComponent(new CombatHintsComponent(this, [
            new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 7166u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
        ]));
    }
}

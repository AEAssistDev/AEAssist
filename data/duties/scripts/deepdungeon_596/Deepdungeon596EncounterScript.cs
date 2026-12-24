using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Mechanics;

namespace AEAssist4.DutyScripts.Deepdungeon596;

/// <summary>
/// Generated from BossModReborn CFC 207 for duty 'deepdungeon_596' (Territory 596).
/// </summary>
public sealed class Deepdungeon596EncounterScript : EncounterModule, IEncounterScript
{
    public const string Key = "deepdungeon_596";
    public const uint MapTerritoryId = 596u;

    public string DutyKey => Key;
    public uint TerritoryId => MapTerritoryId;

    public Deepdungeon596EncounterScript()
        : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
    {
        RegisterComponents();
    }

    public void ApplyStrategy(DutyStrategySelection? selection) => ApplyStrategySelection(selection);
    public new void ResetRun() => base.ResetRun();
    protected override void OnInitializeComponents() => RegisterComponents();

    private void RegisterComponents()
    {
        // Source: Heavensward/DeepDungeon/DD90TheGodmother.cs
        // TODO(BMR-CUSTOM): SelfDestruct: untranslated component 'GenericAOEs'
        // TODO(BMR-CUSTOM): ScaldingScolding: custom AddAIHints()
        // TODO(BMR-CUSTOM): HypothermalCombustion: custom AddAIHints()
        // TODO(BMR-CUSTOM): GiddyBomb: custom AddAIHints()
        ActivatePersistentComponent(new CleaveComponent(this, 7100u, HazardShape.Cone, 11.75f, 1.047f));
        ActivatePersistentComponent(new SimpleAoeComponent(this, 7101u, HazardShape.Circle, 8f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
        ActivatePersistentComponent(new SimpleAoeComponent(this, 7104u, HazardShape.Circle, 7.2f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
        ActivatePersistentComponent(new AddsPriorityComponent(this, [0x18E8u], priority: 10));
        ActivatePersistentComponent(new CombatHintsComponent(this, [
            new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 7102u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
            new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 7105u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
        ]));
    }
}

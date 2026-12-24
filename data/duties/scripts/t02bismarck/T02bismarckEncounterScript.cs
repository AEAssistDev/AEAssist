using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Mechanics;

namespace AEAssist4.DutyScripts.T02bismarck;

/// <summary>
/// Generated from BossModReborn CFC 88 for duty 't02bismarck' (Territory 436).
/// </summary>
public sealed class T02bismarckEncounterScript : EncounterModule, IEncounterScript
{
    public const string Key = "t02bismarck";
    public const uint MapTerritoryId = 436u;

    public string DutyKey => Key;
    public uint TerritoryId => MapTerritoryId;

    public T02bismarckEncounterScript()
        : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
    {
        RegisterComponents();
    }

    public void ApplyStrategy(DutyStrategySelection? selection) => ApplyStrategySelection(selection);
    public new void ResetRun() => base.ResetRun();
    protected override void OnInitializeComponents() => RegisterComponents();

    private void RegisterComponents()
    {
        // Source: Heavensward/Trial/T02Bismarck/T02Bismarck.cs
        // TODO(BMR-CUSTOM): Whaleback: custom AddAIHints()
        // TODO(BMR-CUSTOM): Interactables: custom AddAIHints()
        // TODO(BMR-CUSTOM): Interactables: InteractWithTarget
        // TODO(BMR-CUSTOM): SanuwaSeparation: custom AddAIHints()
        // TODO(BMR-CUSTOM): DeckArena: custom Update()
        ActivatePersistentComponent(new AddsPriorityComponent(this, [0xEFCu, 0xEFDu, 0xEFEu, 0xF00u, 0xEFAu, 0x1147u, 0x1148u], priority: 10));
        ActivatePersistentComponent(new VoidzoneComponent(this, 4.5f, entityDataId: 3839u, dropActionId: 0u));
        ActivatePersistentComponent(new CleaveComponent(this, 4033u, HazardShape.Cone, 12.5f, 0.785f));
        ActivatePersistentComponent(new CleaveComponent(this, 4031u, HazardShape.Cone, 12.5f, 0.785f));
        ActivatePersistentComponent(new SimpleAoeComponent(this, 4929u, HazardShape.Circle, 5f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
        ActivatePersistentComponent(new SimpleAoeComponent(this, 4928u, HazardShape.Rect, 30f, 3f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
        ActivatePersistentComponent(new SimpleAoeComponent(this, 4924u, HazardShape.Circle, 8f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
        ActivatePersistentComponent(new SimpleAoeComponent(this, 4935u, HazardShape.Circle, 5f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
        ActivatePersistentComponent(new SimpleAoeComponent(this, 4936u, HazardShape.Circle, 4f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
        ActivatePersistentComponent(new SimpleAoeComponent(this, 4932u, HazardShape.Circle, 5f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
        ActivatePersistentComponent(new CombatHintsComponent(this, [
            new CombatHintRule { Kind = CombatHintKind.TankBuster, ActionId = 4029u, StatusId = 0u, Severity = 4, HintCode = "tankbuster" },
            new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 4918u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
        ]));
    }
}

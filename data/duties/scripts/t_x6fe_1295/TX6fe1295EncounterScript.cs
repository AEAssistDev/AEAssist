using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Mechanics;

namespace AEAssist4.DutyScripts.TX6fe1295;

/// <summary>
/// Generated from BossModReborn CFC 1061 for duty 't_x6fe_1295' (Territory 1295).
/// </summary>
public sealed class TX6fe1295EncounterScript : EncounterModule, IEncounterScript
{
    public const string Key = "t_x6fe_1295";
    public const uint MapTerritoryId = 1295u;

    public string DutyKey => Key;
    public uint TerritoryId => MapTerritoryId;

    public TX6fe1295EncounterScript()
        : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
    {
        RegisterComponents();
    }

    public void ApplyStrategy(DutyStrategySelection? selection) => ApplyStrategySelection(selection);
    public new void ResetRun() => base.ResetRun();
    protected override void OnInitializeComponents() => RegisterComponents();

    private void RegisterComponents()
    {
        // Source: Dawntrail/Trial/T05Necron/T05Necron.cs
        // TODO(BMR-CUSTOM): T05Necron: dynamic Arena.Bounds changes
        // TODO(BMR-CUSTOM): T05Necron: overrides CalculateModuleAIHints
        // TODO(BMR-CUSTOM): T05Necron: custom Raw.Update in 'T05NecronStates'
        // TODO(BMR-CUSTOM): SpreadingFear: untranslated component 'CastHint'
        // TODO(BMR-CUSTOM): MassMacabre: custom OnMapEffect()
        // TODO(BMR-CUSTOM): Invitation: untranslated component 'GenericAOEs'
        // TODO(BMR-CUSTOM): BlueShockwave: custom Update()
        // TODO(BMR-CUSTOM): GrandCrossRect: untranslated component 'GenericAOEs'
        // TODO(BMR-CUSTOM): GrandCrossArenaChange: untranslated component 'GenericAOEs'
        // TODO(BMR-CUSTOM): Aetherblight: custom AddAIHints()
        // TODO(BMR-CUSTOM): ColdGripExistentialDread: untranslated component 'GenericAOEs'
        // TODO(BMR-CUSTOM): MementoMori: custom OnMapEffect()
        // TODO(BMR-CUSTOM): FearOfDeathAOE: untranslated component 'GenericAOEs'
        // TODO(BMR-CUSTOM): ChokingGrasp: untranslated component 'GenericAOEs'
        // TODO(BMR-CUSTOM): Prisons: custom OnMapEffect()
        // TODO(BMR-CUSTOM): Prisons: custom AddAIHints()
        // TODO(BMR-CUSTOM): Prisons: Teleporters
        // TODO(BMR-CUSTOM): Wipe: custom 'BossComponent' subclass
        ActivatePersistentComponent(new BaitAwayComponent(this, HazardShape.Cone, 100f, 0.873f, actionId: 44547u, iconId: 615u, tetherId: 0u, isTankBuster: false));
        ActivatePersistentComponent(new SimpleAoeComponent(this, 44535u, HazardShape.Rect, 100f, 5f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
        ActivatePersistentComponent(new SimpleAoeComponent(this, 44536u, HazardShape.Circle, 3f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
        ActivatePersistentComponent(new SimpleAoeComponent(this, 44540u, HazardShape.Circle, 3f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
        ActivatePersistentComponent(new CombatHintsComponent(this, [
            new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 44538u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
            new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 44541u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
            new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 44521u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
            new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 44533u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
            new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 44535u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
        ]));
    }
}

using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Mechanics;

namespace AEAssist4.DutyScripts.Pilgrimstraverse;

/// <summary>
/// Generated from BossModReborn CFC 1032 for duty 'pilgrimstraverse' (Territory 1281).
/// </summary>
public sealed class PilgrimstraverseEncounterScript : EncounterModule, IEncounterScript
{
    public const string Key = "pilgrimstraverse";
    public const uint MapTerritoryId = 1281u;

    public string DutyKey => Key;
    public uint TerritoryId => MapTerritoryId;

    public PilgrimstraverseEncounterScript()
        : base(ArenaBoundsSpec.Circle(new Vector2(-300f, -300f), 19.5f))
    {
        RegisterComponents();
    }

    public void ApplyStrategy(DutyStrategySelection? selection) => ApplyStrategySelection(selection);
    public new void ResetRun() => base.ResetRun();
    protected override void OnInitializeComponents() => RegisterComponents();

    private void RegisterComponents()
    {
        // Source: Dawntrail/DeepDungeon/PilgrimsTraverse/DD10OrnamentalLeafman.cs
        // TODO(BMR-CUSTOM): DD10OrnamentalLeafman: dynamic Arena.Bounds changes
        // TODO(BMR-CUSTOM): DD10OrnamentalLeafman: overrides CalculateModuleAIHints
        // TODO(BMR-CUSTOM): Leafmash: untranslated component 'GenericAOEs'
        // TODO(BMR-CUSTOM): LittleLeafmash: custom Update()
        ActivatePersistentComponent(new SimpleAoeComponent(this, 44855u, HazardShape.Circle, 14f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
        ActivatePersistentComponent(new SimpleAoeComponent(this, 44854u, HazardShape.Circle, 14f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
    }
}

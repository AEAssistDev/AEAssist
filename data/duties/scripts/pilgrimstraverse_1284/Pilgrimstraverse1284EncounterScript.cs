using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Mechanics;

namespace AEAssist4.DutyScripts.Pilgrimstraverse1284;

/// <summary>
/// Generated from BossModReborn CFC 1035 for duty 'pilgrimstraverse_1284' (Territory 1284).
/// </summary>
public sealed class Pilgrimstraverse1284EncounterScript : EncounterModule, IEncounterScript
{
    public const string Key = "pilgrimstraverse_1284";
    public const uint MapTerritoryId = 1284u;

    public string DutyKey => Key;
    public uint TerritoryId => MapTerritoryId;

    public Pilgrimstraverse1284EncounterScript()
        : base(ArenaBoundsSpec.Circle(new Vector2(-600f, -300f), 16.777f))
    {
        RegisterComponents();
    }

    public void ApplyStrategy(DutyStrategySelection? selection) => ApplyStrategySelection(selection);
    public new void ResetRun() => base.ResetRun();
    protected override void OnInitializeComponents() => RegisterComponents();

    private void RegisterComponents()
    {
        // Source: Dawntrail/DeepDungeon/PilgrimsTraverse/DD40ForgivenNaivety.cs
        // TODO(BMR-CUSTOM): DD40ForgivenNaivety: dynamic Arena.Bounds changes
        // TODO(BMR-CUSTOM): DD40ForgivenNaivety: overrides CalculateModuleAIHints
        // TODO(BMR-CUSTOM): SaltwaterShot: custom AddAIHints()
        ActivatePersistentComponent(new KnockbackComponent(this, 42128u, 21f, isRadial: true, ignoreImmunity: false, isDrawIn: false));
        ActivatePersistentComponent(new SimpleAoeComponent(this, 42129u, HazardShape.Circle, 20f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
        ActivatePersistentComponent(new SimpleAoeComponent(this, 45170u, HazardShape.Donut, 60f, 8f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
        ActivatePersistentComponent(new SimpleAoeComponent(this, 45169u, HazardShape.Circle, 13f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
        ActivatePersistentComponent(new SimpleAoeComponent(this, 42131u, HazardShape.Circle, 5f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
        ActivatePersistentComponent(new SimpleAoeComponent(this, 44047u, HazardShape.Circle, 5f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
    }
}

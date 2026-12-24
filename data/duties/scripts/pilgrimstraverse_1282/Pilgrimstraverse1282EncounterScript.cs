using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Mechanics;

namespace AEAssist4.DutyScripts.Pilgrimstraverse1282;

/// <summary>
/// Generated from BossModReborn CFC 1033 for duty 'pilgrimstraverse_1282' (Territory 1282).
/// </summary>
public sealed class Pilgrimstraverse1282EncounterScript : EncounterModule, IEncounterScript
{
    public const string Key = "pilgrimstraverse_1282";
    public const uint MapTerritoryId = 1282u;

    public string DutyKey => Key;
    public uint TerritoryId => MapTerritoryId;

    public Pilgrimstraverse1282EncounterScript()
        : base(ArenaBoundsSpec.Circle(new Vector2(-300f, -300f), 14.709f))
    {
        RegisterComponents();
    }

    public void ApplyStrategy(DutyStrategySelection? selection) => ApplyStrategySelection(selection);
    public new void ResetRun() => base.ResetRun();
    protected override void OnInitializeComponents() => RegisterComponents();

    private void RegisterComponents()
    {
        // Source: Dawntrail/DeepDungeon/PilgrimsTraverse/DD20ForgivenEmulation.cs
        // TODO(BMR-CUSTOM): DD20ForgivenEmulation: dynamic Arena.Bounds changes
        // TODO(BMR-CUSTOM): Touchdown: custom AddAIHints()
        // TODO(BMR-CUSTOM): WoodsEmbrace: custom AddAIHints()
        // TODO(BMR-CUSTOM): WoodsEmbrace: TemporaryObstacles
        // TODO(BMR-CUSTOM): Burst: untranslated component 'GenericAOEs'
        // TODO(BMR-CUSTOM): BareRootPlantingBait: custom AddAIHints()
        ActivatePersistentComponent(new KnockbackComponent(this, 43455u, 10f, isRadial: true, ignoreImmunity: false, isDrawIn: false));
        ActivatePersistentComponent(new SimpleAoeComponent(this, 43464u, HazardShape.Circle, 6f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
        ActivatePersistentComponent(new SimpleAoeComponent(this, 43461u, HazardShape.Circle, 6f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
    }
}

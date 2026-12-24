using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Mechanics;

namespace AEAssist4.DutyScripts.Pilgrimstraverse1288;

/// <summary>
/// Generated from BossModReborn CFC 1039 for duty 'pilgrimstraverse_1288' (Territory 1288).
/// </summary>
public sealed class Pilgrimstraverse1288EncounterScript : EncounterModule, IEncounterScript
{
    public const string Key = "pilgrimstraverse_1288";
    public const uint MapTerritoryId = 1288u;

    public string DutyKey => Key;
    public uint TerritoryId => MapTerritoryId;

    public Pilgrimstraverse1288EncounterScript()
        : base(ArenaBoundsSpec.Circle(new Vector2(-600f, -300f), 19.5f))
    {
        RegisterComponents();
    }

    public void ApplyStrategy(DutyStrategySelection? selection) => ApplyStrategySelection(selection);
    public new void ResetRun() => base.ResetRun();
    protected override void OnInitializeComponents() => RegisterComponents();

    private void RegisterComponents()
    {
        // Source: Dawntrail/DeepDungeon/PilgrimsTraverse/DD80ForgivenProfanity.cs
        // TODO(BMR-CUSTOM): DD80ForgivenProfanity: dynamic Arena.Bounds changes
        // TODO(BMR-CUSTOM): ProfaneWaulShadowOfDeath: untranslated component 'GenericAOEs'
        // TODO(BMR-CUSTOM): StalkingStaticShock: untranslated component 'GenericAOEs'
        // TODO(BMR-CUSTOM): NowhereToRun: custom AddAIHints()
        ActivatePersistentComponent(new SimpleAoeComponent(this, 43472u, HazardShape.Circle, 12f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
        ActivatePersistentComponent(new SimpleAoeComponent(this, 43468u, HazardShape.Donut, 40f, 8f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
    }
}

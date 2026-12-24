using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Mechanics;

namespace AEAssist4.DutyScripts.Pilgrimstraverse1290;

/// <summary>
/// Generated from BossModReborn CFC 1041 for duty 'pilgrimstraverse_1290' (Territory 1290).
/// </summary>
public sealed class Pilgrimstraverse1290EncounterScript : EncounterModule, IEncounterScript
{
    public const string Key = "pilgrimstraverse_1290";
    public const uint MapTerritoryId = 1290u;

    public string DutyKey => Key;
    public uint TerritoryId => MapTerritoryId;

    public Pilgrimstraverse1290EncounterScript()
        : base(ArenaBoundsSpec.Rect(new Vector2(-600f, -300f), 20f, 15f, 0f))
    {
        RegisterComponents();
    }

    public void ApplyStrategy(DutyStrategySelection? selection) => ApplyStrategySelection(selection);
    public new void ResetRun() => base.ResetRun();
    protected override void OnInitializeComponents() => RegisterComponents();

    private void RegisterComponents()
    {
        // Source: Dawntrail/DeepDungeon/PilgrimsTraverse/DD99EminentGrief.cs
        // TODO(BMR-CUSTOM): DD99EminentGrief: dynamic Arena.Bounds changes
        // TODO(BMR-CUSTOM): AbyssalBlaze: untranslated component 'Exaflare'
        // TODO(BMR-CUSTOM): BallOfFire: custom AddAIHints()
        // TODO(BMR-CUSTOM): SpinelashBait: custom AddAIHints()
        // TODO(BMR-CUSTOM): BoundsOfSinEnd: custom OnMapEffect()
        // TODO(BMR-CUSTOM): ChainsOfCondemnation: custom overrides on 'StayMove'
        // TODO(BMR-CUSTOM): SpinelashBaitHint: custom AddAIHints()
        ActivatePersistentComponent(new SimpleAoeComponent(this, 45115u, HazardShape.Circle, 6f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
        ActivatePersistentComponent(new SimpleAoeComponent(this, 44062u, HazardShape.Circle, 6f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
        ActivatePersistentComponent(new SimpleAoeComponent(this, 45118u, HazardShape.Rect, 60f, 2f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
        ActivatePersistentComponent(new SimpleAoeComponent(this, 44083u, HazardShape.Circle, 3f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
        ActivatePersistentComponent(new SimpleAoeComponent(this, 44073u, HazardShape.Rect, 30f, 7.5f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
        ActivatePersistentComponent(new SimpleAoeComponent(this, 44067u, HazardShape.Rect, 30f, 7.5f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
        ActivatePersistentComponent(new StayMoveComponent(this, pyreticStatusId: 4562u));
    }
}

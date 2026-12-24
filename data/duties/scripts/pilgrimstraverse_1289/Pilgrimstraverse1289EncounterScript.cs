using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Mechanics;

namespace AEAssist4.DutyScripts.Pilgrimstraverse1289;

/// <summary>
/// Generated from BossModReborn CFC 1040 for duty 'pilgrimstraverse_1289' (Territory 1289).
/// </summary>
public sealed class Pilgrimstraverse1289EncounterScript : EncounterModule, IEncounterScript
{
    public const string Key = "pilgrimstraverse_1289";
    public const uint MapTerritoryId = 1289u;

    public string DutyKey => Key;
    public uint TerritoryId => MapTerritoryId;

    public Pilgrimstraverse1289EncounterScript()
        : base(ArenaBoundsSpec.Rect(new Vector2(-300f, -300f), 20f, 20f))
    {
        RegisterComponents();
    }

    public void ApplyStrategy(DutyStrategySelection? selection) => ApplyStrategySelection(selection);
    public new void ResetRun() => base.ResetRun();
    protected override void OnInitializeComponents() => RegisterComponents();

    private void RegisterComponents()
    {
        // Source: Dawntrail/DeepDungeon/PilgrimsTraverse/DD90Malacoda.cs
        // TODO(BMR-CUSTOM): Skinflayer: custom AddAIHints()
        ActivatePersistentComponent(new KnockbackComponent(this, 44266u, 30f, isRadial: false, ignoreImmunity: false, isDrawIn: false));
        ActivatePersistentComponent(new SimpleAoeComponent(this, 44257u, HazardShape.Rect, 50f, 5f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
        ActivatePersistentComponent(new SimpleAoeComponent(this, 43796u, HazardShape.Rect, 50f, 5f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
        ActivatePersistentComponent(new SimpleAoeComponent(this, 44262u, HazardShape.Cone, 35f, 0.785f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
        ActivatePersistentComponent(new SimpleAoeComponent(this, 44250u, HazardShape.Cone, 30f, 2.356f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
        ActivatePersistentComponent(new SimpleAoeComponent(this, 44251u, HazardShape.Cone, 30f, 2.356f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
        ActivatePersistentComponent(new SimpleAoeComponent(this, 44268u, HazardShape.Circle, 6f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
    }
}

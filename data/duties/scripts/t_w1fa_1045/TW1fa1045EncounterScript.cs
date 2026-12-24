using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Mechanics;

namespace AEAssist4.DutyScripts.TW1fa1045;

/// <summary>
/// Generated from BossModReborn CFC 56 for duty 't_w1fa_1045' (Territory 1045).
/// </summary>
public sealed class TW1fa1045EncounterScript : EncounterModule, IEncounterScript
{
    public const string Key = "t_w1fa_1045";
    public const uint MapTerritoryId = 1045u;

    public string DutyKey => Key;
    public uint TerritoryId => MapTerritoryId;

    public TW1fa1045EncounterScript()
        : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
    {
        RegisterComponents();
    }

    public void ApplyStrategy(DutyStrategySelection? selection) => ApplyStrategySelection(selection);
    public new void ResetRun() => base.ResetRun();
    protected override void OnInitializeComponents() => RegisterComponents();

    private void RegisterComponents()
    {
        // Source: RealmReborn/Trial/T01IfritN/T01IfritN.cs
        // TODO(BMR-CUSTOM): Hints: custom 'BossComponent' subclass
        ActivatePersistentComponent(new AddsPriorityComponent(this, [0xD0u], priority: 10));
        ActivatePersistentComponent(new SimpleAoeComponent(this, 734u, HazardShape.Circle, 8f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
        ActivatePersistentComponent(new SimpleAoeComponent(this, 733u, HazardShape.Circle, 8f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
        ActivatePersistentComponent(new CleaveComponent(this, 453u, HazardShape.Cone, 16f, 1.047f));
    }
}

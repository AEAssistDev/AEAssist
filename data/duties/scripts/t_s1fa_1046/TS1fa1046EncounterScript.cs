using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Mechanics;

namespace AEAssist4.DutyScripts.TS1fa1046;

/// <summary>
/// Generated from BossModReborn CFC 57 for duty 't_s1fa_1046' (Territory 1046).
/// </summary>
public sealed class TS1fa1046EncounterScript : EncounterModule, IEncounterScript
{
    public const string Key = "t_s1fa_1046";
    public const uint MapTerritoryId = 1046u;

    public string DutyKey => Key;
    public uint TerritoryId => MapTerritoryId;

    public TS1fa1046EncounterScript()
        : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
    {
        RegisterComponents();
    }

    public void ApplyStrategy(DutyStrategySelection? selection) => ApplyStrategySelection(selection);
    public new void ResetRun() => base.ResetRun();
    protected override void OnInitializeComponents() => RegisterComponents();

    private void RegisterComponents()
    {
        // Source: RealmReborn/Trial/T02TitanN/T02TitanN.cs
        // TODO(BMR-CUSTOM): T02TitanN: overrides CalculateModuleAIHints
        // TODO(BMR-CUSTOM): Hints: custom 'BossComponent' subclass
        ActivatePersistentComponent(new SimpleAoeComponent(this, 973u, HazardShape.Circle, 6f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
        ActivatePersistentComponent(new SimpleAoeComponent(this, 650u, HazardShape.Rect, 40f, 3f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
        ActivatePersistentComponent(new SimpleAoeComponent(this, 651u, HazardShape.Circle, 18f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
        ActivatePersistentComponent(new CleaveComponent(this, 641u, HazardShape.Cone, 11.25f, 1.047f));
    }
}

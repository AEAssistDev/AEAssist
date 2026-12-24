using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Mechanics;

namespace AEAssist4.DutyScripts.Deepdungeon597;

/// <summary>
/// Generated from BossModReborn CFC 208 for duty 'deepdungeon_597' (Territory 597).
/// </summary>
public sealed class Deepdungeon597EncounterScript : EncounterModule, IEncounterScript
{
    public const string Key = "deepdungeon_597";
    public const uint MapTerritoryId = 597u;

    public string DutyKey => Key;
    public uint TerritoryId => MapTerritoryId;

    public Deepdungeon597EncounterScript()
        : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
    {
        RegisterComponents();
    }

    public void ApplyStrategy(DutyStrategySelection? selection) => ApplyStrategySelection(selection);
    public new void ResetRun() => base.ResetRun();
    protected override void OnInitializeComponents() => RegisterComponents();

    private void RegisterComponents()
    {
        // Source: Heavensward/DeepDungeon/DD100NybethObdilord.cs
        // TODO(BMR-CUSTOM): SummonDarkness: untranslated component 'CastHint'
        ActivatePersistentComponent(new SimpleAoeComponent(this, 6874u, HazardShape.Rect, 52.4f, 4f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
        ActivatePersistentComponent(new SimpleAoeComponent(this, 6875u, HazardShape.Cone, 47.4f, 1.047f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
        ActivatePersistentComponent(new AddsPriorityComponent(this, [0x180Au, 0x1809u, 0x180Bu], priority: 10));
        ActivatePersistentComponent(new SimpleAoeComponent(this, 6878u, HazardShape.Circle, 6f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
        ActivatePersistentComponent(new BaitAwayComponent(this, HazardShape.Circle, 6f, 0f, actionId: 6872u, iconId: 0u, tetherId: 0u, isTankBuster: false));
    }
}

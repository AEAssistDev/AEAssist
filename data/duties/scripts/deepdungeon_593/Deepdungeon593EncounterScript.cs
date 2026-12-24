using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Mechanics;

namespace AEAssist4.DutyScripts.Deepdungeon593;

/// <summary>
/// Generated from BossModReborn CFC 204 for duty 'deepdungeon_593' (Territory 593).
/// </summary>
public sealed class Deepdungeon593EncounterScript : EncounterModule, IEncounterScript
{
    public const string Key = "deepdungeon_593";
    public const uint MapTerritoryId = 593u;

    public string DutyKey => Key;
    public uint TerritoryId => MapTerritoryId;

    public Deepdungeon593EncounterScript()
        : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
    {
        RegisterComponents();
    }

    public void ApplyStrategy(DutyStrategySelection? selection) => ApplyStrategySelection(selection);
    public new void ResetRun() => base.ResetRun();
    protected override void OnInitializeComponents() => RegisterComponents();

    private void RegisterComponents()
    {
        // Source: Heavensward/DeepDungeon/DD60TheBlackRider.cs
        // TODO(BMR-CUSTOM): CleaveAuto: untranslated component 'Cleave'
        // TODO(BMR-CUSTOM): ValfodrKB: custom AddAIHints()
        ActivatePersistentComponent(new BaitAwayComponent(this, HazardShape.Rect, 20f, 3f, actionId: 7089u, iconId: 0u, tetherId: 0u, isTankBuster: false));
        ActivatePersistentComponent(new VoidzoneComponent(this, 9f, entityDataId: 2000270u, dropActionId: 7088u));
        ActivatePersistentComponent(new SimpleAoeComponent(this, 7157u, HazardShape.Circle, 7f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
    }
}

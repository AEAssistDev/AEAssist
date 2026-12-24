using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Mechanics;

namespace AEAssist4.DutyScripts.Deepdungeon603;

/// <summary>
/// Generated from BossModReborn CFC 214 for duty 'deepdungeon_603' (Territory 603).
/// </summary>
public sealed class Deepdungeon603EncounterScript : EncounterModule, IEncounterScript
{
    public const string Key = "deepdungeon_603";
    public const uint MapTerritoryId = 603u;

    public string DutyKey => Key;
    public uint TerritoryId => MapTerritoryId;

    public Deepdungeon603EncounterScript()
        : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
    {
        RegisterComponents();
    }

    public void ApplyStrategy(DutyStrategySelection? selection) => ApplyStrategySelection(selection);
    public new void ResetRun() => base.ResetRun();
    protected override void OnInitializeComponents() => RegisterComponents();

    private void RegisterComponents()
    {
        // Source: Heavensward/DeepDungeon/DD160Todesritter.cs
        // TODO(BMR-CUSTOM): ValfodrKB: custom AddAIHints()
        ActivatePersistentComponent(new BaitAwayComponent(this, HazardShape.Rect, 20f, 3f, actionId: 7156u, iconId: 0u, tetherId: 0u, isTankBuster: false));
        ActivatePersistentComponent(new SimpleAoeComponent(this, 7090u, HazardShape.Circle, 7f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
        ActivatePersistentComponent(new VoidzoneComponent(this, 9f, entityDataId: 2000270u, dropActionId: 7155u));
        ActivatePersistentComponent(new CleaveComponent(this, 7179u, HazardShape.Cone, 11.92f, 0.785f));
    }
}

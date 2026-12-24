using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Mechanics;

namespace AEAssist4.DutyScripts.Deepdungeon600;

/// <summary>
/// Generated from BossModReborn CFC 211 for duty 'deepdungeon_600' (Territory 600).
/// </summary>
public sealed class Deepdungeon600EncounterScript : EncounterModule, IEncounterScript
{
    public const string Key = "deepdungeon_600";
    public const uint MapTerritoryId = 600u;

    public string DutyKey => Key;
    public uint TerritoryId => MapTerritoryId;

    public Deepdungeon600EncounterScript()
        : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
    {
        RegisterComponents();
    }

    public void ApplyStrategy(DutyStrategySelection? selection) => ApplyStrategySelection(selection);
    public new void ResetRun() => base.ResetRun();
    protected override void OnInitializeComponents() => RegisterComponents();

    private void RegisterComponents()
    {
        // Source: Heavensward/DeepDungeon/DD130Alfard.cs
        // TODO(BMR-CUSTOM): Hints: custom AddAIHints()
        // TODO(BMR-CUSTOM): BallofIce: untranslated component 'Voidzones'
        // TODO(BMR-CUSTOM): BallofFire: untranslated component 'Voidzones'
        ActivatePersistentComponent(new SimpleAoeComponent(this, 7141u, HazardShape.Donut, 50f, 5f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
        ActivatePersistentComponent(new CleaveComponent(this, 7138u, HazardShape.Cone, 10.8f, 0.785f));
    }
}

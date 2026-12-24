using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Mechanics;

namespace AEAssist4.DutyScripts.Deepdungeon563;

/// <summary>
/// Generated from BossModReborn CFC 176 for duty 'deepdungeon_563' (Territory 563).
/// </summary>
public sealed class Deepdungeon563EncounterScript : EncounterModule, IEncounterScript
{
    public const string Key = "deepdungeon_563";
    public const uint MapTerritoryId = 563u;

    public string DutyKey => Key;
    public uint TerritoryId => MapTerritoryId;

    public Deepdungeon563EncounterScript()
        : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
    {
        RegisterComponents();
    }

    public void ApplyStrategy(DutyStrategySelection? selection) => ApplyStrategySelection(selection);
    public new void ResetRun() => base.ResetRun();
    protected override void OnInitializeComponents() => RegisterComponents();

    private void RegisterComponents()
    {
        // Source: Heavensward/DeepDungeon/DD30Ningishzida.cs
        // TODO(BMR-CUSTOM): Hints: custom AddAIHints()
        // TODO(BMR-CUSTOM): BallofIce: untranslated component 'Voidzones'
        // TODO(BMR-CUSTOM): BallofFire: untranslated component 'Voidzones'
        ActivatePersistentComponent(new SimpleAoeComponent(this, 6429u, HazardShape.Donut, 50f, 5f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
        ActivatePersistentComponent(new CleaveComponent(this, 6426u, HazardShape.Cone, 10.8f, 0.785f));
    }
}

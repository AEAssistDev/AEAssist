using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Mechanics;

namespace AEAssist4.DutyScripts.Deepdungeon595;

/// <summary>
/// Generated from BossModReborn CFC 206 for duty 'deepdungeon_595' (Territory 595).
/// </summary>
public sealed class Deepdungeon595EncounterScript : EncounterModule, IEncounterScript
{
    public const string Key = "deepdungeon_595";
    public const uint MapTerritoryId = 595u;

    public string DutyKey => Key;
    public uint TerritoryId => MapTerritoryId;

    public Deepdungeon595EncounterScript()
        : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
    {
        RegisterComponents();
    }

    public void ApplyStrategy(DutyStrategySelection? selection) => ApplyStrategySelection(selection);
    public new void ResetRun() => base.ResetRun();
    protected override void OnInitializeComponents() => RegisterComponents();

    private void RegisterComponents()
    {
        // Source: Heavensward/DeepDungeon/DD80Gudanna.cs
        // TODO(BMR-CUSTOM): EncounterHints: custom AddAIHints()
        // TODO(BMR-CUSTOM): EclipticMeteor: untranslated component 'CastHint'
        ActivatePersistentComponent(new SimpleAoeComponent(this, 7098u, HazardShape.Cone, 51.6f, 0.524f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
        ActivatePersistentComponent(new VoidzoneComponent(this, 10f, entityDataId: 6384u, dropActionId: 0u));
        ActivatePersistentComponent(new SimpleAoeComponent(this, 7096u, HazardShape.Circle, 6f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
        ActivatePersistentComponent(new SimpleAoeComponent(this, 7095u, HazardShape.Cone, 16.6f, 1.047f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
    }
}

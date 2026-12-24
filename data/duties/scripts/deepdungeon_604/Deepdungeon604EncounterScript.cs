using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Mechanics;

namespace AEAssist4.DutyScripts.Deepdungeon604;

/// <summary>
/// Generated from BossModReborn CFC 215 for duty 'deepdungeon_604' (Territory 604).
/// </summary>
public sealed class Deepdungeon604EncounterScript : EncounterModule, IEncounterScript
{
    public const string Key = "deepdungeon_604";
    public const uint MapTerritoryId = 604u;

    public string DutyKey => Key;
    public uint TerritoryId => MapTerritoryId;

    public Deepdungeon604EncounterScript()
        : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
    {
        RegisterComponents();
    }

    public void ApplyStrategy(DutyStrategySelection? selection) => ApplyStrategySelection(selection);
    public new void ResetRun() => base.ResetRun();
    protected override void OnInitializeComponents() => RegisterComponents();

    private void RegisterComponents()
    {
        // Source: Heavensward/DeepDungeon/DD170Yulunggu.cs
        // TODO(BMR-CUSTOM): DousePuddle: custom AddAIHints()
        ActivatePersistentComponent(new SimpleAoeComponent(this, 7161u, HazardShape.Circle, 8f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
        ActivatePersistentComponent(new CleaveComponent(this, 7160u, HazardShape.Cone, 15.75f, 0.785f));
        ActivatePersistentComponent(new VoidzoneComponent(this, 8f, entityDataId: 2005400u, dropActionId: 7158u));
    }
}

using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Mechanics;

namespace AEAssist4.DutyScripts.Deepdungeon594;

/// <summary>
/// Generated from BossModReborn CFC 205 for duty 'deepdungeon_594' (Territory 594).
/// </summary>
public sealed class Deepdungeon594EncounterScript : EncounterModule, IEncounterScript
{
    public const string Key = "deepdungeon_594";
    public const uint MapTerritoryId = 594u;

    public string DutyKey => Key;
    public uint TerritoryId => MapTerritoryId;

    public Deepdungeon594EncounterScript()
        : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
    {
        RegisterComponents();
    }

    public void ApplyStrategy(DutyStrategySelection? selection) => ApplyStrategySelection(selection);
    public new void ResetRun() => base.ResetRun();
    protected override void OnInitializeComponents() => RegisterComponents();

    private void RegisterComponents()
    {
        // Source: Heavensward/DeepDungeon/DD70Yaquaru.cs
        // TODO(BMR-CUSTOM): FangsEnd: custom Update()
        // TODO(BMR-CUSTOM): FangsEnd: custom AddAIHints()
        // TODO(BMR-CUSTOM): DousePuddle: custom AddAIHints()
        ActivatePersistentComponent(new SimpleAoeComponent(this, 7094u, HazardShape.Circle, 8f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
        ActivatePersistentComponent(new VoidzoneComponent(this, 8f, entityDataId: 2005400u, dropActionId: 7091u));
    }
}

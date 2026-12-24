using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Mechanics;

namespace AEAssist4.DutyScripts.Deepdungeon606;

/// <summary>
/// Generated from BossModReborn CFC 217 for duty 'deepdungeon_606' (Territory 606).
/// </summary>
public sealed class Deepdungeon606EncounterScript : EncounterModule, IEncounterScript
{
    public const string Key = "deepdungeon_606";
    public const uint MapTerritoryId = 606u;

    public string DutyKey => Key;
    public uint TerritoryId => MapTerritoryId;

    public Deepdungeon606EncounterScript()
        : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
    {
        RegisterComponents();
    }

    public void ApplyStrategy(DutyStrategySelection? selection) => ApplyStrategySelection(selection);
    public new void ResetRun() => base.ResetRun();
    protected override void OnInitializeComponents() => RegisterComponents();

    private void RegisterComponents()
    {
        // Source: Heavensward/DeepDungeon/DD190TheGodfather.cs
        // TODO(BMR-CUSTOM): HypothermalMinion: untranslated component 'GenericAOEs'
        // TODO(BMR-CUSTOM): MassiveBurstEnrage: untranslated component 'CastHint'
        // TODO(BMR-CUSTOM): RemedyBombEnrage: untranslated component 'CastHint'
        // TODO(BMR-CUSTOM): Flashthoom: custom AddAIHints()
        ActivatePersistentComponent(new CleaveComponent(this, 7168u, HazardShape.Cone, 11.75f, 1.047f));
        ActivatePersistentComponent(new SimpleAoeComponent(this, 7169u, HazardShape.Circle, 8f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
        ActivatePersistentComponent(new SimpleAoeComponent(this, 7170u, HazardShape.Circle, 7.2f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
        ActivatePersistentComponent(new AddsPriorityComponent(this, [0x18F2u, 0x18F1u], priority: 10));
    }
}

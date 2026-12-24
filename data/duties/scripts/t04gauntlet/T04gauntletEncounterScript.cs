using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Mechanics;

namespace AEAssist4.DutyScripts.T04gauntlet;

/// <summary>
/// Generated from BossModReborn CFC 96 for duty 't04gauntlet' (Territory 244).
/// </summary>
public sealed class T04gauntletEncounterScript : EncounterModule, IEncounterScript
{
    public const string Key = "t04gauntlet";
    public const uint MapTerritoryId = 244u;

    public string DutyKey => Key;
    public uint TerritoryId => MapTerritoryId;

    public T04gauntletEncounterScript()
        : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 25f))
    {
        RegisterComponents();
    }

    public void ApplyStrategy(DutyStrategySelection? selection) => ApplyStrategySelection(selection);
    public new void ResetRun() => base.ResetRun();
    protected override void OnInitializeComponents() => RegisterComponents();

    private void RegisterComponents()
    {
        // Source: RealmReborn/Raid/T04Gauntlet/T04Gauntlet.cs
        // TODO(BMR-CUSTOM): T04Gauntlet: overrides CalculateModuleAIHints
        // TODO(BMR-CUSTOM): T04Gauntlet: non-trivial state machine 'T04GauntletStates'
        // TODO(BMR-CUSTOM): T04Gauntlet: custom Raw.Update in 'T04GauntletStates'
        // TODO(BMR-CUSTOM): GravityThrustPox: untranslated component 'GenericAOEs'
        ActivatePersistentComponent(new CleaveComponent(this, 1238u, HazardShape.Cone, 11f, 1.047f));
    }
}

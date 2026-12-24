using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Mechanics;

namespace AEAssist4.DutyScripts.Pilgrimstraverse1283;

/// <summary>
/// Generated from BossModReborn CFC 1034 for duty 'pilgrimstraverse_1283' (Territory 1283).
/// </summary>
public sealed class Pilgrimstraverse1283EncounterScript : EncounterModule, IEncounterScript
{
    public const string Key = "pilgrimstraverse_1283";
    public const uint MapTerritoryId = 1283u;

    public string DutyKey => Key;
    public uint TerritoryId => MapTerritoryId;

    public Pilgrimstraverse1283EncounterScript()
        : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
    {
        RegisterComponents();
    }

    public void ApplyStrategy(DutyStrategySelection? selection) => ApplyStrategySelection(selection);
    public new void ResetRun() => base.ResetRun();
    protected override void OnInitializeComponents() => RegisterComponents();

    private void RegisterComponents()
    {
        // Source: Dawntrail/DeepDungeon/PilgrimsTraverse/DD30ForgivenTreachery.cs
        // TODO(BMR-CUSTOM): DD30ForgivenTreachery: dynamic Arena.Bounds changes
        // TODO(BMR-CUSTOM): DivineFavor: untranslated component 'StandardChasingAOEs'
        // TODO(BMR-CUSTOM): GripOfSalvationsReach: untranslated component 'GenericAOEs'
        // TODO(BMR-CUSTOM): BoundsOfIndulgence: custom AddAIHints()
        // TODO(BMR-CUSTOM): BoundsOfIndulgence: TemporaryObstacles
        // TODO(BMR-CUSTOM): BrutalHalo: untranslated component 'GenericAOEs'
    }
}

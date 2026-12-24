using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Mechanics;

namespace AEAssist4.DutyScripts.T05twintania;

/// <summary>
/// Generated from BossModReborn CFC 97 for duty 't05twintania' (Territory 245).
/// </summary>
public sealed class T05twintaniaEncounterScript : EncounterModule, IEncounterScript
{
    public const string Key = "t05twintania";
    public const uint MapTerritoryId = 245u;

    public string DutyKey => Key;
    public uint TerritoryId => MapTerritoryId;

    public T05twintaniaEncounterScript()
        : base(ArenaBoundsSpec.Circle(new Vector2(-3f, -6.5f), 31f))
    {
        RegisterComponents();
    }

    public void ApplyStrategy(DutyStrategySelection? selection) => ApplyStrategySelection(selection);
    public new void ResetRun() => base.ResetRun();
    protected override void OnInitializeComponents() => RegisterComponents();

    private void RegisterComponents()
    {
        // Source: RealmReborn/Raid/T05Twintania/T05Twintania.cs
        // TODO(BMR-CUSTOM): T05Twintania: non-trivial state machine 'T05TwintaniaStates'
        // TODO(BMR-CUSTOM): P1AI: custom AddAIHints()
        // TODO(BMR-CUSTOM): Plummet: custom AddAIHints()
        // TODO(BMR-CUSTOM): P2AI: custom AddAIHints()
        // TODO(BMR-CUSTOM): P2Conflagrate: custom 'BossComponent' subclass
        // TODO(BMR-CUSTOM): P2Fireball: custom 'BossComponent' subclass
        // TODO(BMR-CUSTOM): P4AI: custom AddAIHints()
        // TODO(BMR-CUSTOM): P4Dreadknights: custom Update()
        // TODO(BMR-CUSTOM): P4Dreadknights: custom AddAIHints()
        // TODO(BMR-CUSTOM): P4Twisters: custom Update()
        // TODO(BMR-CUSTOM): P4Twisters: custom AddAIHints()
        // TODO(BMR-CUSTOM): P5AI: custom AddAIHints()
        // TODO(BMR-CUSTOM): P5Hatch: custom 'BossComponent' subclass
        // TODO(BMR-CUSTOM): P5LiquidHell: custom overrides on 'VoidzoneAtCastTarget'
        // TODO(BMR-CUSTOM): P3Divebomb: untranslated component 'GenericAOEs'
        // TODO(BMR-CUSTOM): P3Adds: custom AddAIHints()
        ActivatePersistentComponent(new VoidzoneComponent(this, 6f, entityDataId: 2001150u, dropActionId: 1243u));
        ActivatePersistentComponent(new CleaveComponent(this, 1240u, HazardShape.Rect, 20f, 6f));
        ActivatePersistentComponent(new VoidzoneComponent(this, 6f, entityDataId: 2001150u, dropActionId: 670u));
    }
}

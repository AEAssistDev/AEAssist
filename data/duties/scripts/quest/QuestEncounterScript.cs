using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Mechanics;

namespace AEAssist4.DutyScripts.Quest;

/// <summary>
/// Generated from BossModReborn CFC 1045 for duty 'quest' (Territory 1298).
/// </summary>
public sealed class QuestEncounterScript : EncounterModule, IEncounterScript
{
    public const string Key = "quest";
    public const uint MapTerritoryId = 1298u;

    public string DutyKey => Key;
    public uint TerritoryId => MapTerritoryId;

    public QuestEncounterScript()
        : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 45f))
    {
        RegisterComponents();
    }

    public void ApplyStrategy(DutyStrategySelection? selection) => ApplyStrategySelection(selection);
    public new void ResetRun() => base.ResetRun();
    protected override void OnInitializeComponents() => RegisterComponents();

    private void RegisterComponents()
    {
        // Source: Dawntrail/Quest/TheIcingOnTheCake.cs
        // TODO(BMR-CUSTOM): TheIcingOnTheCake: dynamic Arena.Bounds changes
        // TODO(BMR-CUSTOM): DecorateCake: custom OnMapEffect()
        // TODO(BMR-CUSTOM): DecorateCake: custom AddAIHints()
        // TODO(BMR-CUSTOM): DecorateCake: InteractWithTarget
        ActivatePersistentComponent(new SimpleAoeComponent(this, 44036u, HazardShape.Cone, 15f, 0.785f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
    }
}

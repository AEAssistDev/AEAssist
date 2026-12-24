using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Mechanics;

namespace AEAssist4.DutyScripts.Eurekaorthos1100;

/// <summary>
/// Generated from BossModReborn CFC 898 for duty 'eurekaorthos_1100' (Territory 1100).
/// </summary>
public sealed class Eurekaorthos1100EncounterScript : EncounterModule, IEncounterScript
{
    public const string Key = "eurekaorthos_1100";
    public const uint MapTerritoryId = 1100u;

    public string DutyKey => Key;
    public uint TerritoryId => MapTerritoryId;

    public Eurekaorthos1100EncounterScript()
        : base(ArenaBoundsSpec.Circle(new Vector2(-300f, -300f), 19.5f))
    {
        RegisterComponents();
    }

    public void ApplyStrategy(DutyStrategySelection? selection) => ApplyStrategySelection(selection);
    public new void ResetRun() => base.ResetRun();
    protected override void OnInitializeComponents() => RegisterComponents();

    private void RegisterComponents()
    {
        // Source: Endwalker/DeepDungeon/EurekaOrthos/DD20CloningNode.cs
        // TODO(BMR-CUSTOM): FlameBreath: untranslated component 'GenericAOEs'
        ActivatePersistentComponent(new SimpleAoeComponent(this, 32547u, HazardShape.Rect, 40f, 2.5f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
    }
}

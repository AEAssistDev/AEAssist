using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Mechanics;

namespace AEAssist4.DutyScripts.Eurekaorthos1106;

/// <summary>
/// Generated from BossModReborn CFC 904 for duty 'eurekaorthos_1106' (Territory 1106).
/// </summary>
public sealed class Eurekaorthos1106EncounterScript : EncounterModule, IEncounterScript
{
    public const string Key = "eurekaorthos_1106";
    public const uint MapTerritoryId = 1106u;

    public string DutyKey => Key;
    public uint TerritoryId => MapTerritoryId;

    public Eurekaorthos1106EncounterScript()
        : base(ArenaBoundsSpec.Circle(new Vector2(-600f, -300f), 20f))
    {
        RegisterComponents();
    }

    public void ApplyStrategy(DutyStrategySelection? selection) => ApplyStrategySelection(selection);
    public new void ResetRun() => base.ResetRun();
    protected override void OnInitializeComponents() => RegisterComponents();

    private void RegisterComponents()
    {
        // Source: Endwalker/DeepDungeon/EurekaOrthos/DD80ProtoKaliya.cs
        // TODO(BMR-CUSTOM): Magnetism: custom AddAIHints()
        // TODO(BMR-CUSTOM): NerveGasRingAndAutoCannons: untranslated component 'GenericAOEs'
        // TODO(BMR-CUSTOM): AutoAttack: custom AddAIHints()
        // TODO(BMR-CUSTOM): Barofield: untranslated component 'GenericAOEs'
        ActivatePersistentComponent(new SimpleAoeComponent(this, 32933u, HazardShape.Cone, 25.5f, 1.047f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
        ActivatePersistentComponent(new SimpleAoeComponent(this, 32934u, HazardShape.Cone, 25.5f, 1.571f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
        ActivatePersistentComponent(new SimpleAoeComponent(this, 32935u, HazardShape.Cone, 25.5f, 1.571f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
        ActivatePersistentComponent(new BaitAwayComponent(this, HazardShape.Cone, 12f, 0.785f, actionId: 31422u, iconId: 0u, tetherId: 0u, isTankBuster: true));
        ActivatePersistentComponent(new CleaveComponent(this, 31421u, HazardShape.Cone, 11f, 0.785f));
    }
}

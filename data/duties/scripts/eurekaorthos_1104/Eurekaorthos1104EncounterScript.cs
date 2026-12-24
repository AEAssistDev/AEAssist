using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Mechanics;

namespace AEAssist4.DutyScripts.Eurekaorthos1104;

/// <summary>
/// Generated from BossModReborn CFC 902 for duty 'eurekaorthos_1104' (Territory 1104).
/// </summary>
public sealed class Eurekaorthos1104EncounterScript : EncounterModule, IEncounterScript
{
    public const string Key = "eurekaorthos_1104";
    public const uint MapTerritoryId = 1104u;

    public string DutyKey => Key;
    public uint TerritoryId => MapTerritoryId;

    public Eurekaorthos1104EncounterScript()
        : base(ArenaBoundsSpec.Circle(new Vector2(-600f, -300f), 20f))
    {
        RegisterComponents();
    }

    public void ApplyStrategy(DutyStrategySelection? selection) => ApplyStrategySelection(selection);
    public new void ResetRun() => base.ResetRun();
    protected override void OnInitializeComponents() => RegisterComponents();

    private void RegisterComponents()
    {
        // Source: Endwalker/DeepDungeon/EurekaOrthos/DD60ServomechanicalMinotaur16.cs
        // TODO(BMR-CUSTOM): Shock: untranslated component 'GenericAOEs'
        // TODO(BMR-CUSTOM): DisorientingGroan: custom AddAIHints()
        // TODO(BMR-CUSTOM): OctupleSwipe: untranslated component 'GenericAOEs'
        ActivatePersistentComponent(new KnockbackComponent(this, 31876u, 15f, isRadial: true, ignoreImmunity: false, isDrawIn: false));
        ActivatePersistentComponent(new SimpleAoeComponent(this, 31875u, HazardShape.Circle, 13f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
        ActivatePersistentComponent(new SimpleAoeComponent(this, 32795u, HazardShape.Cone, 40f, 0.785f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
    }
}

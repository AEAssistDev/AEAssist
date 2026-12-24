using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Mechanics;

namespace AEAssist4.DutyScripts.Eurekaorthos1102;

/// <summary>
/// Generated from BossModReborn CFC 900 for duty 'eurekaorthos_1102' (Territory 1102).
/// </summary>
public sealed class Eurekaorthos1102EncounterScript : EncounterModule, IEncounterScript
{
    public const string Key = "eurekaorthos_1102";
    public const uint MapTerritoryId = 1102u;

    public string DutyKey => Key;
    public uint TerritoryId => MapTerritoryId;

    public Eurekaorthos1102EncounterScript()
        : base(ArenaBoundsSpec.Circle(new Vector2(-600f, -300f), 20f))
    {
        RegisterComponents();
    }

    public void ApplyStrategy(DutyStrategySelection? selection) => ApplyStrategySelection(selection);
    public new void ResetRun() => base.ResetRun();
    protected override void OnInitializeComponents() => RegisterComponents();

    private void RegisterComponents()
    {
        // Source: Endwalker/DeepDungeon/EurekaOrthos/DD40TwintaniasClone.cs
        // TODO(BMR-CUSTOM): TwistingDive: untranslated component 'GenericAOEs'
        // TODO(BMR-CUSTOM): Turbine: custom AddAIHints()
        // TODO(BMR-CUSTOM): Twisters2: untranslated component 'TwistersHint'
        // TODO(BMR-CUSTOM): Twisters1: untranslated component 'TwistersHint'
        ActivatePersistentComponent(new TwisterComponent(this, 2u, radiusYalms: 2f));
        ActivatePersistentComponent(new KnockbackComponent(this, 31467u, 15f, isRadial: true, ignoreImmunity: false, isDrawIn: false));
        ActivatePersistentComponent(new SimpleAoeComponent(this, 31466u, HazardShape.Circle, 5f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
        ActivatePersistentComponent(new VoidzoneComponent(this, 5f, entityDataId: 15646u, dropActionId: 31463u));
        ActivatePersistentComponent(new TwisterComponent(this, 2u, radiusYalms: 2f));
    }
}

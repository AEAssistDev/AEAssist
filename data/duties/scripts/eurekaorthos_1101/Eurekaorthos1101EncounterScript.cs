using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Mechanics;

namespace AEAssist4.DutyScripts.Eurekaorthos1101;

/// <summary>
/// Generated from BossModReborn CFC 899 for duty 'eurekaorthos_1101' (Territory 1101).
/// </summary>
public sealed class Eurekaorthos1101EncounterScript : EncounterModule, IEncounterScript
{
    public const string Key = "eurekaorthos_1101";
    public const uint MapTerritoryId = 1101u;

    public string DutyKey => Key;
    public uint TerritoryId => MapTerritoryId;

    public Eurekaorthos1101EncounterScript()
        : base(ArenaBoundsSpec.Rect(new Vector2(-300f, -300f), 19.5f, 19.5f))
    {
        RegisterComponents();
    }

    public void ApplyStrategy(DutyStrategySelection? selection) => ApplyStrategySelection(selection);
    public new void ResetRun() => base.ResetRun();
    protected override void OnInitializeComponents() => RegisterComponents();

    private void RegisterComponents()
    {
        // Source: Endwalker/DeepDungeon/EurekaOrthos/DD30TiamatsClone.cs
        // TODO(BMR-CUSTOM): WheiMorn: untranslated component 'StandardChasingAOEs'
        // TODO(BMR-CUSTOM): DarkWyrmtail: untranslated component 'DarkWyrm'
        // TODO(BMR-CUSTOM): DarkWyrmwing: untranslated component 'DarkWyrm'
        ActivatePersistentComponent(new VoidzoneComponent(this, 2f, entityDataId: 15771u, dropActionId: 0u));
        ActivatePersistentComponent(new SimpleAoeComponent(this, 31850u, HazardShape.Circle, 6f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
    }
}

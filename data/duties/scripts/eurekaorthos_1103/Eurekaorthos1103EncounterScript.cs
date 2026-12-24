using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Mechanics;

namespace AEAssist4.DutyScripts.Eurekaorthos1103;

/// <summary>
/// Generated from BossModReborn CFC 901 for duty 'eurekaorthos_1103' (Territory 1103).
/// </summary>
public sealed class Eurekaorthos1103EncounterScript : EncounterModule, IEncounterScript
{
    public const string Key = "eurekaorthos_1103";
    public const uint MapTerritoryId = 1103u;

    public string DutyKey => Key;
    public uint TerritoryId => MapTerritoryId;

    public Eurekaorthos1103EncounterScript()
        : base(ArenaBoundsSpec.Circle(new Vector2(-300f, -300f), 19.5f))
    {
        RegisterComponents();
    }

    public void ApplyStrategy(DutyStrategySelection? selection) => ApplyStrategySelection(selection);
    public new void ResetRun() => base.ResetRun();
    protected override void OnInitializeComponents() => RegisterComponents();

    private void RegisterComponents()
    {
        // Source: Endwalker/DeepDungeon/EurekaOrthos/DD50ServomechanicalChimera14X.cs
        // TODO(BMR-CUSTOM): LeftbreathedThunder: untranslated component 'Breath'
        // TODO(BMR-CUSTOM): RightbreathedCold: untranslated component 'Breath'
        // TODO(BMR-CUSTOM): ColdThunder: untranslated component 'TC'
        // TODO(BMR-CUSTOM): ThunderousCold: untranslated component 'TC'
        // TODO(BMR-CUSTOM): RamsDragonVoice: untranslated component 'GenericAOEs'
        // TODO(BMR-CUSTOM): Cacophony: custom AddAIHints()
        ActivatePersistentComponent(new TetherComponent(this, 15u, TetherMechanicKind.StretchTether, distanceYalms: 5.1f));
        ActivatePersistentComponent(new TetherComponent(this, 17u, TetherMechanicKind.StretchTether, distanceYalms: 15f));
    }
}

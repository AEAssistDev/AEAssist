using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Mechanics;

namespace AEAssist4.DutyScripts.Pilgrimstraverse1285;

/// <summary>
/// Generated from BossModReborn CFC 1036 for duty 'pilgrimstraverse_1285' (Territory 1285).
/// </summary>
public sealed class Pilgrimstraverse1285EncounterScript : EncounterModule, IEncounterScript
{
    public const string Key = "pilgrimstraverse_1285";
    public const uint MapTerritoryId = 1285u;

    public string DutyKey => Key;
    public uint TerritoryId => MapTerritoryId;

    public Pilgrimstraverse1285EncounterScript()
        : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
    {
        RegisterComponents();
    }

    public void ApplyStrategy(DutyStrategySelection? selection) => ApplyStrategySelection(selection);
    public new void ResetRun() => base.ResetRun();
    protected override void OnInitializeComponents() => RegisterComponents();

    private void RegisterComponents()
    {
        // Source: Dawntrail/DeepDungeon/PilgrimsTraverse/DD50Ogbunabali.cs
        // TODO(BMR-CUSTOM): DD50Ogbunabali: dynamic Arena.Bounds changes
        // TODO(BMR-CUSTOM): BitingWindKB: custom overrides on 'SimpleKnockbacks'
        // TODO(BMR-CUSTOM): PitAmbush: untranslated component 'StandardChasingAOEs'
        // TODO(BMR-CUSTOM): Quicksand: untranslated component 'GenericAOEs'
        // TODO(BMR-CUSTOM): WindraiserArena: custom OnMapEffect()
        ActivatePersistentComponent(new KnockbackComponent(this, 43538u, 20f, isRadial: true, ignoreImmunity: false, isDrawIn: false));
        ActivatePersistentComponent(new SimpleAoeComponent(this, 43532u, HazardShape.Circle, 5f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
    }
}

using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Mechanics;

namespace AEAssist4.DutyScripts.Pilgrimstraverse1287;

/// <summary>
/// Generated from BossModReborn CFC 1038 for duty 'pilgrimstraverse_1287' (Territory 1287).
/// </summary>
public sealed class Pilgrimstraverse1287EncounterScript : EncounterModule, IEncounterScript
{
    public const string Key = "pilgrimstraverse_1287";
    public const uint MapTerritoryId = 1287u;

    public string DutyKey => Key;
    public uint TerritoryId => MapTerritoryId;

    public Pilgrimstraverse1287EncounterScript()
        : base(ArenaBoundsSpec.Circle(new Vector2(-300f, -300f), 10.002f))
    {
        RegisterComponents();
    }

    public void ApplyStrategy(DutyStrategySelection? selection) => ApplyStrategySelection(selection);
    public new void ResetRun() => base.ResetRun();
    protected override void OnInitializeComponents() => RegisterComponents();

    private void RegisterComponents()
    {
        // Source: Dawntrail/DeepDungeon/PilgrimsTraverse/DD70ForgivenZeal.cs
        // TODO(BMR-CUSTOM): DD70ForgivenZeal: dynamic Arena.Bounds changes
        // TODO(BMR-CUSTOM): DisorientingGroan: custom AddAIHints()
        // TODO(BMR-CUSTOM): BrutalHalo: custom Update()
        // TODO(BMR-CUSTOM): OctupleSwipe: untranslated component 'GenericAOEs'
        ActivatePersistentComponent(new KnockbackComponent(this, 43431u, 7f, isRadial: true, ignoreImmunity: false, isDrawIn: false));
        ActivatePersistentComponent(new SimpleAoeComponent(this, 43419u, HazardShape.DonutSector, 10f, 0.785f, 5f, AoeOriginSource.SourceActor, isChargeRect: false));
        ActivatePersistentComponent(new SimpleAoeComponent(this, 43420u, HazardShape.DonutSector, 10f, 0.785f, 5f, AoeOriginSource.SourceActor, isChargeRect: false));
        ActivatePersistentComponent(new SimpleAoeComponent(this, 43421u, HazardShape.DonutSector, 10f, 0.785f, 5f, AoeOriginSource.SourceActor, isChargeRect: false));
        ActivatePersistentComponent(new SimpleAoeComponent(this, 43422u, HazardShape.DonutSector, 10f, 0.785f, 5f, AoeOriginSource.SourceActor, isChargeRect: false));
        ActivatePersistentComponent(new SimpleAoeComponent(this, 43424u, HazardShape.DonutSector, 10f, 0.785f, 5f, AoeOriginSource.SourceActor, isChargeRect: false));
        ActivatePersistentComponent(new SimpleAoeComponent(this, 43425u, HazardShape.DonutSector, 10f, 0.785f, 5f, AoeOriginSource.SourceActor, isChargeRect: false));
        ActivatePersistentComponent(new SimpleAoeComponent(this, 43426u, HazardShape.DonutSector, 10f, 0.785f, 5f, AoeOriginSource.SourceActor, isChargeRect: false));
        ActivatePersistentComponent(new SimpleAoeComponent(this, 43427u, HazardShape.DonutSector, 10f, 0.785f, 5f, AoeOriginSource.SourceActor, isChargeRect: false));
        ActivatePersistentComponent(new SimpleAoeComponent(this, 43412u, HazardShape.Rect, 5f, 5f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
        ActivatePersistentComponent(new SimpleAoeComponent(this, 43413u, HazardShape.Rect, 5f, 5f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
        ActivatePersistentComponent(new SimpleAoeComponent(this, 43414u, HazardShape.Rect, 5f, 5f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
        ActivatePersistentComponent(new SimpleAoeComponent(this, 43415u, HazardShape.Rect, 5f, 5f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
        ActivatePersistentComponent(new SimpleAoeComponent(this, 43407u, HazardShape.Rect, 5f, 5f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
        ActivatePersistentComponent(new SimpleAoeComponent(this, 43408u, HazardShape.Rect, 5f, 5f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
        ActivatePersistentComponent(new SimpleAoeComponent(this, 43409u, HazardShape.Rect, 5f, 5f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
        ActivatePersistentComponent(new SimpleAoeComponent(this, 43410u, HazardShape.Rect, 5f, 5f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
        ActivatePersistentComponent(new SimpleAoeComponent(this, 43429u, HazardShape.Circle, 8f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
    }
}

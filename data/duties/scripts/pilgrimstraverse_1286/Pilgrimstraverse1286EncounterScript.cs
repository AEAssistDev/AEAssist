using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Mechanics;

namespace AEAssist4.DutyScripts.Pilgrimstraverse1286;

/// <summary>
/// Generated from BossModReborn CFC 1037 for duty 'pilgrimstraverse_1286' (Territory 1286).
/// </summary>
public sealed class Pilgrimstraverse1286EncounterScript : EncounterModule, IEncounterScript
{
    public const string Key = "pilgrimstraverse_1286";
    public const uint MapTerritoryId = 1286u;

    public string DutyKey => Key;
    public uint TerritoryId => MapTerritoryId;

    public Pilgrimstraverse1286EncounterScript()
        : base(ArenaBoundsSpec.Rect(new Vector2(-600f, -300f), 19.5f, 19.5f))
    {
        RegisterComponents();
    }

    public void ApplyStrategy(DutyStrategySelection? selection) => ApplyStrategySelection(selection);
    public new void ResetRun() => base.ResetRun();
    protected override void OnInitializeComponents() => RegisterComponents();

    private void RegisterComponents()
    {
        // Source: Dawntrail/DeepDungeon/PilgrimsTraverse/DD60AncestralMaliktender.cs
        // TODO(BMR-CUSTOM): DD60AncestralMaliktender: dynamic Arena.Bounds changes
        // TODO(BMR-CUSTOM): SpinningNeedles: custom AddAIHints()
        // TODO(BMR-CUSTOM): OneTwoStoneMarch: custom OnMapEffect()
        // TODO(BMR-CUSTOM): Spineshot: untranslated component 'GenericAOEs'
        ActivatePersistentComponent(new SimpleAoeComponent(this, 44859u, HazardShape.Rect, 30f, 15f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
        ActivatePersistentComponent(new SimpleAoeComponent(this, 44858u, HazardShape.Rect, 10f, 5f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
    }
}

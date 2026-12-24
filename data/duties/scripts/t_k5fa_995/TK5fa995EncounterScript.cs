using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Mechanics;

namespace AEAssist4.DutyScripts.TK5fa995;

/// <summary>
/// Generated from BossModReborn CFC 790 for duty 't_k5fa_995' (Territory 995).
/// </summary>
public sealed class TK5fa995EncounterScript : EncounterModule, IEncounterScript
{
    public const string Key = "t_k5fa_995";
    public const uint MapTerritoryId = 995u;

    public string DutyKey => Key;
    public uint TerritoryId => MapTerritoryId;

    public TK5fa995EncounterScript()
        : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
    {
        RegisterComponents();
    }

    public void ApplyStrategy(DutyStrategySelection? selection) => ApplyStrategySelection(selection);
    public new void ResetRun() => base.ResetRun();
    protected override void OnInitializeComponents() => RegisterComponents();

    private void RegisterComponents()
    {
        // Source: Endwalker/Trial/T02Hydaelyn/T02Hydaelyn.cs
        // TODO(BMR-CUSTOM): Exodus: untranslated component 'RaidwideInstant'
        // TODO(BMR-CUSTOM): WeaponTracker: untranslated component 'GenericAOEs'
        // TODO(BMR-CUSTOM): Lightwave: untranslated component 'GenericAOEs'
        // TODO(BMR-CUSTOM): Echoes: untranslated component 'UniformStackSpread'
        // TODO(BMR-CUSTOM): ParhelicCircle: untranslated component 'GenericAOEs'
        ActivatePersistentComponent(new SimpleAoeComponent(this, 26060u, HazardShape.Rect, 45f, 15f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
        ActivatePersistentComponent(new BaitAwayComponent(this, HazardShape.Cone, 40f, 0.785f, actionId: 26069u, iconId: 0u, tetherId: 0u, isTankBuster: true));
        ActivatePersistentComponent(new SpreadFromCastComponent(this, 27738u, 5f));
        ActivatePersistentComponent(new StackWithCastComponent(this, 27737u, 6f, isDonutStack: false, donutInnerRadiusYalms: 0f));
        ActivatePersistentComponent(new SimpleAoeComponent(this, 26063u, HazardShape.Rect, 45f, 3f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
        ActivatePersistentComponent(new SimpleAoeComponent(this, 26062u, HazardShape.Rect, 20f, 3f, 0f, AoeOriginSource.SourceActor, isChargeRect: true));
        ActivatePersistentComponent(new SharedTankbusterComponent(this, 4f, actionId: 26070u, iconId: 0u));
        ActivatePersistentComponent(new CombatHintsComponent(this, [
            new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 26064u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
            new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 26072u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
            new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 26071u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
        ]));
    }
}

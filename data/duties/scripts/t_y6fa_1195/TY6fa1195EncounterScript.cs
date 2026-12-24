using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Mechanics;

namespace AEAssist4.DutyScripts.TY6fa1195;

/// <summary>
/// Generated from BossModReborn CFC 832 for duty 't_y6fa_1195' (Territory 1195).
/// </summary>
public sealed class TY6fa1195EncounterScript : EncounterModule, IEncounterScript
{
    public const string Key = "t_y6fa_1195";
    public const uint MapTerritoryId = 1195u;

    public string DutyKey => Key;
    public uint TerritoryId => MapTerritoryId;

    public TY6fa1195EncounterScript()
        : base(ArenaBoundsSpec.Rect(new Vector2(100f, 100f), 20f, 15f, 0f))
    {
        RegisterComponents();
    }

    public void ApplyStrategy(DutyStrategySelection? selection) => ApplyStrategySelection(selection);
    public new void ResetRun() => base.ResetRun();
    protected override void OnInitializeComponents() => RegisterComponents();

    private void RegisterComponents()
    {
        // Source: Dawntrail/Trial/T01Valigarmanda/T01Valigarmanda.cs
        // TODO(BMR-CUSTOM): T01Valigarmanda: dynamic Arena.Bounds changes
        // TODO(BMR-CUSTOM): BlightedBolt1: untranslated component 'GenericAOEs'
        // TODO(BMR-CUSTOM): ThunderPlatform: untranslated component 'GenericAOEs'
        // TODO(BMR-CUSTOM): Tulidisaster3: untranslated component 'Tulidisaster'
        // TODO(BMR-CUSTOM): Tulidisaster2: untranslated component 'Tulidisaster'
        // TODO(BMR-CUSTOM): Tulidisaster1: untranslated component 'Tulidisaster'
        // TODO(BMR-CUSTOM): CalamitousCry2: untranslated component 'CalamitousCry'
        // TODO(BMR-CUSTOM): CalamitousCry1: untranslated component 'CalamitousCry'
        // TODO(BMR-CUSTOM): FreezingDust: custom AddAIHints()
        // TODO(BMR-CUSTOM): NorthernCross: custom OnMapEffect()
        // TODO(BMR-CUSTOM): ChillingCataclysm: untranslated component 'GenericAOEs'
        // TODO(BMR-CUSTOM): RuinfallKB: custom AddAIHints()
        // TODO(BMR-CUSTOM): RuinfallTower: custom Update()
        // TODO(BMR-CUSTOM): StranglingCoilSusurrantBreath: untranslated component 'GenericAOEs'
        // TODO(BMR-CUSTOM): ArcaneLightning: untranslated component 'GenericAOEs'
        ActivatePersistentComponent(new SimpleAoeComponent(this, 36174u, HazardShape.Circle, 7f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
        ActivatePersistentComponent(new BaitAwayComponent(this, HazardShape.Circle, 6f, 0f, actionId: 36185u, iconId: 344u, tetherId: 0u, isTankBuster: false));
        ActivatePersistentComponent(new SimpleAoeComponent(this, 36191u, HazardShape.Circle, 6f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
        ActivatePersistentComponent(new SimpleAoeComponent(this, 36195u, HazardShape.Cone, 40f, 0.175f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
        ActivatePersistentComponent(new StayMoveComponent(this, pyreticStatusId: 3523u));
        ActivatePersistentComponent(new SimpleAoeComponent(this, 39129u, HazardShape.Circle, 6f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
        ActivatePersistentComponent(new KnockbackComponent(this, 36189u, 21f, isRadial: false, ignoreImmunity: false, isDrawIn: false));
        ActivatePersistentComponent(new TowerComponent(this, 36187u, defaultRadiusYalms: 6f, defaultMinSoakers: 2, defaultMaxSoakers: 2));
        ActivatePersistentComponent(new SimpleAoeComponent(this, 36158u, HazardShape.Cone, 24f, 1.571f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
        ActivatePersistentComponent(new CombatHintsComponent(this, [
            new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 36162u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
            new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 36163u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
            new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 36361u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
            new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 36165u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
            new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 36167u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
            new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 38545u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
        ]));
    }
}

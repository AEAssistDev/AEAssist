using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Mechanics;

namespace AEAssist4.DutyScripts.D13burn;

/// <summary>
/// Generated from BossModReborn CFC 585 for duty 'd13burn' (Territory 1173).
/// </summary>
public sealed class D13burnEncounterScript : MultiBossEncounterScript
{
    public const string Key = "d13burn";
    public const uint MapTerritoryId = 1173u;

    public override string DutyKey => Key;
    public override uint TerritoryId => MapTerritoryId;

    public D13burnEncounterScript()
    {
        RegisterBoss(new D131HedetetModule(), [0x2419u]);
        RegisterBoss(new D132DefectiveDroneModule(), [0x23AAu]);
        RegisterBoss(new D133MistDragonModule(), [0x2431u]);
    }

    private sealed class D131HedetetModule : EncounterModule
    {
        public D131HedetetModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(174f, 178f), 19.5f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Stormblood/Dungeon/D13Burn/D131Hedetet.cs
            // TODO(BMR-CUSTOM): D131Hedetet: dynamic Arena.Bounds changes
            // TODO(BMR-CUSTOM): Hailfire: custom Update()
            // TODO(BMR-CUSTOM): ShardstrikeCrystals: untranslated component 'GenericAOEs'
            ActivatePersistentComponent(new SimpleAoeComponent(this, 12690u, HazardShape.Donut, 40f, 5f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 12696u, HazardShape.Circle, 6f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 12695u, HazardShape.Circle, 3f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new LineOfSightAoeComponent(this, 12689u, 40f, [0x241Au], mode: LineOfSightMode.Radial));
            ActivatePersistentComponent(new SpreadFromIconComponent(this, 96u, 5f, durationSec: 5.8f, clearActionId: 12697u));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.TankBuster, ActionId = 12691u, StatusId = 0u, Severity = 4, HintCode = "tankbuster" },
            ]));
        }
    }

    private sealed class D132DefectiveDroneModule : EncounterModule
    {
        public D132DefectiveDroneModule()
            : base(ArenaBoundsSpec.Rect(new Vector2(0f, -70f), 10f, 9.5f, 0f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Stormblood/Dungeon/D13Burn/D132DefectiveDrone.cs
            // TODO(BMR-CUSTOM): D132DefectiveDrone: overrides CalculateModuleAIHints
            // TODO(BMR-CUSTOM): Throttle: untranslated component 'GenericAOEs'
            ActivatePersistentComponent(new VoidzoneComponent(this, 2.5f, entityDataId: 2009583u, dropActionId: 0u));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 11640u, HazardShape.Rect, 33f, 3f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new BaitAwayComponent(this, HazardShape.Circle, 5f, 0f, actionId: 11636u, iconId: 2u, tetherId: 0u, isTankBuster: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.TankBuster, ActionId = 11634u, StatusId = 0u, Severity = 4, HintCode = "tankbuster" },
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 11635u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
            ]));
        }
    }

    private sealed class D133MistDragonModule : EncounterModule
    {
        public D133MistDragonModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(-300f, -400f), 19.5f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Stormblood/Dungeon/D13Burn/D133MistDragon.cs
            // TODO(BMR-CUSTOM): D133MistDragon: overrides CalculateModuleAIHints
            // TODO(BMR-CUSTOM): Cauterize: untranslated component 'GenericAOEs'
            // TODO(BMR-CUSTOM): FrostBreath: untranslated component 'BaitAway'
            // TODO(BMR-CUSTOM): ChillingAspiration: untranslated component 'BaitAway'
            // TODO(BMR-CUSTOM): ColdFog: custom Update()
            // TODO(BMR-CUSTOM): FogPlumeCross: untranslated component 'GenericAOEs'
            ActivatePersistentComponent(new VoidzoneComponent(this, 6f, entityDataId: 2000659u, dropActionId: 0u));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 12618u, HazardShape.Circle, 15f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 12613u, HazardShape.Circle, 6f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 12619u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
            ]));
        }
    }
}

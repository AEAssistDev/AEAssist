using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Mechanics;

namespace AEAssist4.DutyScripts.D14saintMociannesArboretumHard;

/// <summary>
/// Generated from BossModReborn CFC 584 for duty 'd14saint_mociannes_arboretum_hard' (Territory 788).
/// </summary>
public sealed class D14saintMociannesArboretumHardEncounterScript : MultiBossEncounterScript
{
    public const string Key = "d14saint_mociannes_arboretum_hard";
    public const uint MapTerritoryId = 788u;

    public override string DutyKey => Key;
    public override uint TerritoryId => MapTerritoryId;

    public D14saintMociannesArboretumHardEncounterScript()
    {
        RegisterBoss(new D141NullchuModule(), [0x242Fu]);
        RegisterBoss(new D142LakhamuModule(), [0x2429u]);
        RegisterBoss(new D143TokkapchiModule(), [0x242Bu]);
    }

    private sealed class D141NullchuModule : EncounterModule
    {
        public D141NullchuModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, -82.15f), 19.5f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Stormblood/Dungeon/D14SaintMociannesArboretumHard/D141Nullchu.cs
            // TODO(BMR-CUSTOM): D141Nullchu: dynamic Arena.Bounds changes
            // TODO(BMR-CUSTOM): OdiousAtmosphere: untranslated component 'GenericAOEs'
            // TODO(BMR-CUSTOM): Taproot: custom overrides on 'SpreadFromIcon'
            ActivatePersistentComponent(new SpreadFromIconComponent(this, 141u, 7f, durationSec: 5.5f, clearActionId: 11852u));
            ActivatePersistentComponent(new VoidzoneComponent(this, 6f, entityDataId: 2009593u, dropActionId: 11854u));
            ActivatePersistentComponent(new BaitAwayComponent(this, HazardShape.Circle, 6f, 0f, actionId: 11853u, iconId: 1u, tetherId: 0u, isTankBuster: false));
            ActivatePersistentComponent(new StackWithCastComponent(this, 11850u, 6f, isDonutStack: false, donutInnerRadiusYalms: 0f));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 11849u, HazardShape.Cone, 14f, 1.047f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Cleanse, ActionId = 0u, StatusId = 559u, Severity = 4, HintCode = "cleanse" },
                new CombatHintRule { Kind = CombatHintKind.TankBuster, ActionId = 11848u, StatusId = 0u, Severity = 4, HintCode = "tankbuster" },
            ]));
        }
    }

    private sealed class D142LakhamuModule : EncounterModule
    {
        public D142LakhamuModule()
            : base(ArenaBoundsSpec.Rect(new Vector2(86.51f, -84.29f), 19.5f, 19.5f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Stormblood/Dungeon/D14SaintMociannesArboretumHard/D142Lakhamu.cs
            // TODO(BMR-CUSTOM): Landslip: custom AddAIHints()
            // TODO(BMR-CUSTOM): LandslipSafeZone: untranslated component 'GenericAOEs'
            ActivatePersistentComponent(new SimpleAoeComponent(this, 12596u, HazardShape.Rect, 45f, 5f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new BaitAwayComponent(this, HazardShape.Cone, 75.5f, 0.262f, actionId: 12593u, iconId: 40u, tetherId: 0u, isTankBuster: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 12591u, HazardShape.Donut, 20.5f, 10f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 12590u, HazardShape.Circle, 10.5f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new Gaze(this, 12587u, invertLookAt: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 12588u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
                new CombatHintRule { Kind = CombatHintKind.TankBuster, ActionId = 12586u, StatusId = 0u, Severity = 4, HintCode = "tankbuster" },
            ]));
        }
    }

    private sealed class D143TokkapchiModule : EncounterModule
    {
        public D143TokkapchiModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(352.63f, -350.73f), 19.5f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Stormblood/Dungeon/D14SaintMociannesArboretumHard/D143Tokkapchi.cs
            // TODO(BMR-CUSTOM): D143Tokkapchi: dynamic Arena.Bounds changes
            // TODO(BMR-CUSTOM): QuagmirePlatforms: untranslated component 'GenericAOEs'
            // TODO(BMR-CUSTOM): Quagmire: custom overrides on 'SpreadFromIcon'
            // TODO(BMR-CUSTOM): Quickmire: custom Update()
            ActivatePersistentComponent(new VoidzoneComponent(this, 6f, entityDataId: 2009594u, dropActionId: 0u));
            ActivatePersistentComponent(new SpreadFromIconComponent(this, 139u, 6f, durationSec: 5.2f, clearActionId: 12601u));
            ActivatePersistentComponent(new AddsPriorityComponent(this, [0x242Eu], priority: -1));
            ActivatePersistentComponent(new AddsPriorityComponent(this, [0x242Cu], priority: 10));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 13196u, HazardShape.Circle, 6f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 12576u, HazardShape.Circle, 4f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 12604u, HazardShape.Cone, 40f, 0.524f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 12603u, HazardShape.Donut, 20f, 10f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 12602u, HazardShape.Circle, 10f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 13197u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 13216u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
                new CombatHintRule { Kind = CombatHintKind.TankBuster, ActionId = 12597u, StatusId = 0u, Severity = 4, HintCode = "tankbuster" },
            ]));
        }
    }
}

using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Mechanics;

namespace AEAssist4.DutyScripts.D12swallowsCompass;

/// <summary>
/// Generated from BossModReborn CFC 536 for duty 'd12swallows_compass' (Territory 768).
/// </summary>
public sealed class D12swallowsCompassEncounterScript : MultiBossEncounterScript
{
    public const string Key = "d12swallows_compass";
    public const uint MapTerritoryId = 768u;

    public override string DutyKey => Key;
    public override uint TerritoryId => MapTerritoryId;

    public D12swallowsCompassEncounterScript()
    {
        RegisterBoss(new D121OtenguModule(), [0x21D6u]);
        RegisterBoss(new D122DaidarabotchiModule(), [0x21D8u]);
        RegisterBoss(new D123QitianDashengModule(), [0x21D9u]);
        RegisterBoss(new D120RiverHikagiriModule(), [0x222Au]);
    }

    private sealed class D121OtenguModule : EncounterModule
    {
        public D121OtenguModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(-240f, 0f), 19.5f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Stormblood/Dungeon/D12SwallowsCompass/D121Otengu.cs
            // TODO(BMR-CUSTOM): TenguBi: custom overrides on 'Voidzone'
            ActivatePersistentComponent(new VoidzoneComponent(this, 1.5f, entityDataId: 8663u, dropActionId: 0u));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 11160u, HazardShape.Circle, 6f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new Gaze(this, 11159u, invertLookAt: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 11158u, HazardShape.Rect, 62.7f, 3f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 11157u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
                new CombatHintRule { Kind = CombatHintKind.TankBuster, ActionId = 11156u, StatusId = 0u, Severity = 4, HintCode = "tankbuster" },
            ]));
        }
    }

    private sealed class D122DaidarabotchiModule : EncounterModule
    {
        public D122DaidarabotchiModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(25.82f, 314.5f), 19.5f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Stormblood/Dungeon/D12SwallowsCompass/D122Daidarabotchi.cs
            // TODO(BMR-CUSTOM): MudPit: custom Update()
            // TODO(BMR-CUSTOM): Mythmaker: untranslated component 'RaidwideInstant'
            // TODO(BMR-CUSTOM): Mirage: untranslated component 'StandardChasingAOEs'
            ActivatePersistentComponent(new SimpleAoeComponent(this, 11165u, HazardShape.Rect, 40.5f, 10f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 11166u, HazardShape.Rect, 40.5f, 10f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SpreadFromCastComponent(this, 11173u, 8f));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 11168u, HazardShape.Cone, 40.5f, 0.262f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
        }
    }

    private sealed class D123QitianDashengModule : EncounterModule
    {
        public D123QitianDashengModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(15f, -245f), 19.5f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Stormblood/Dungeon/D12SwallowsCompass/D123QitianDasheng.cs
            // TODO(BMR-CUSTOM): D123QitianDasheng: non-trivial state machine 'D123QitianDashengStates'
            // TODO(BMR-CUSTOM): D123QitianDasheng: custom Raw.Update in 'D123QitianDashengStates'
            // TODO(BMR-CUSTOM): BothEndsOutKnockback: custom AddAIHints()
            // TODO(BMR-CUSTOM): TheLongEndKnockback: custom AddAIHints()
            ActivatePersistentComponent(new SimpleAoeComponent(this, 11188u, HazardShape.Circle, 4f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new StackWithCastComponent(this, 11184u, 6f, isDonutStack: false, donutInnerRadiusYalms: 0f));
            ActivatePersistentComponent(new StackWithCastComponent(this, 11179u, 6f, isDonutStack: false, donutInnerRadiusYalms: 0f));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 11177u, HazardShape.Donut, 40f, 6f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 11183u, HazardShape.Donut, 40f, 6f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new KnockbackComponent(this, 11176u, 30f, isRadial: true, ignoreImmunity: false, isDrawIn: false));
            ActivatePersistentComponent(new KnockbackComponent(this, 11182u, 30f, isRadial: true, ignoreImmunity: false, isDrawIn: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 11176u, HazardShape.Circle, 8f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 11182u, HazardShape.Circle, 8f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new BaitAwayComponent(this, HazardShape.Rect, 62.4f, 3f, actionId: 0u, iconId: 0u, tetherId: 41u, isTankBuster: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 11185u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 11178u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 11528u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
                new CombatHintRule { Kind = CombatHintKind.TankBuster, ActionId = 11174u, StatusId = 0u, Severity = 4, HintCode = "tankbuster" },
                new CombatHintRule { Kind = CombatHintKind.TankBuster, ActionId = 11527u, StatusId = 0u, Severity = 4, HintCode = "tankbuster" },
            ]));
        }
    }

    private sealed class D120RiverHikagiriModule : EncounterModule
    {
        public D120RiverHikagiriModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Stormblood/Dungeon/D12SwallowsCompass/D120RiverHikagiri.cs
            // TODO(BMR-CUSTOM): D120RiverHikagiri: dynamic Arena.Bounds changes
            // TODO(BMR-CUSTOM): D120RiverHikagiri: overrides CalculateModuleAIHints
            // TODO(BMR-CUSTOM): UpwellHint: untranslated component 'CastHint'
            // TODO(BMR-CUSTOM): UpwellKnockback: custom AddAIHints()
            // TODO(BMR-CUSTOM): UpwellWave: untranslated component 'GenericAOEs'
            ActivatePersistentComponent(new SimpleAoeComponent(this, 11381u, HazardShape.Donut, 60f, 8f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 11380u, HazardShape.Circle, 6.45f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 11378u, HazardShape.Cone, 16.55f, 1.047f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
        }
    }
}

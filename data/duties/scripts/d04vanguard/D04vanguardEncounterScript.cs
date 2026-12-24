using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Mechanics;

namespace AEAssist4.DutyScripts.D04vanguard;

/// <summary>
/// Generated from BossModReborn CFC 831 for duty 'd04vanguard' (Territory 1198).
/// </summary>
public sealed class D04vanguardEncounterScript : MultiBossEncounterScript
{
    public const string Key = "d04vanguard";
    public const uint MapTerritoryId = 1198u;

    public override string DutyKey => Key;
    public override uint TerritoryId => MapTerritoryId;

    public D04vanguardEncounterScript()
    {
        RegisterBoss(new D040VanguardLeptocyonModule(), [0x447Au]);
        RegisterBoss(new D040VanguardSentryR7Module(), [0x4479u]);
        RegisterBoss(new D041CommanderR8Module(), [0x411Du]);
        RegisterBoss(new D040VanguardAerostat1Module(), [0x41DAu]);
        RegisterBoss(new D042ProtectorModule(), [0x4237u]);
        RegisterBoss(new D040VanguardAerostat2Module(), [0x43D4u]);
        RegisterBoss(new D043ZanderModule(), [0x411Eu]);
    }

    private sealed class D040VanguardLeptocyonModule : EncounterModule
    {
        public D040VanguardLeptocyonModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Dawntrail/Dungeon/D04Vanguard/D040VanguardLeptocyon.cs
            // TODO(BMR-CUSTOM): D040VanguardLeptocyon: overrides CalculateModuleAIHints
            ActivatePersistentComponent(new SimpleAoeComponent(this, 39017u, HazardShape.Cone, 12f, 0.785f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
        }
    }

    private sealed class D040VanguardSentryR7Module : EncounterModule
    {
        public D040VanguardSentryR7Module()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Dawntrail/Dungeon/D04Vanguard/D040VanguardSentryR7.cs
            // TODO(BMR-CUSTOM): D040VanguardSentryR7: overrides CalculateModuleAIHints
            ActivatePersistentComponent(new SimpleAoeComponent(this, 39018u, HazardShape.Circle, 6f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 38451u, HazardShape.Donut, 10f, 4f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 38051u, HazardShape.Rect, 20f, 2.5f, 0f, AoeOriginSource.SourceActor, isChargeRect: true));
        }
    }

    private sealed class D041CommanderR8Module : EncounterModule
    {
        public D041CommanderR8Module()
            : base(ArenaBoundsSpec.Rect(new Vector2(-100f, 207f), 19.5f, 19.5f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Dawntrail/Dungeon/D04Vanguard/D041CommanderR8.cs
            // TODO(BMR-CUSTOM): D041CommanderR8: dynamic Arena.Bounds changes
            // TODO(BMR-CUSTOM): EnhancedMobility: untranslated component 'GenericAOEs'
            // TODO(BMR-CUSTOM): RapidRotary: untranslated component 'GenericAOEs'
            // TODO(BMR-CUSTOM): ElectrowaveArenaChange: custom OnMapEffect()
            ActivatePersistentComponent(new SpreadFromCastComponent(this, 36573u, 5f));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 36570u, HazardShape.Circle, 14f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 36569u, HazardShape.Rect, 20f, 2.5f, 0f, AoeOriginSource.SourceActor, isChargeRect: true));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 36571u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
            ]));
        }
    }

    private sealed class D040VanguardAerostat1Module : EncounterModule
    {
        public D040VanguardAerostat1Module()
            : base(ArenaBoundsSpec.Rect(new Vector2(-50f, -15f), 7.7f, 25f, 0f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Dawntrail/Dungeon/D04Vanguard/D040VanguardAerostat1.cs
            // TODO(BMR-CUSTOM): D040VanguardAerostat1: overrides CalculateModuleAIHints
            ActivatePersistentComponent(new SimpleAoeComponent(this, 38452u, HazardShape.Donut, 12f, 3f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
        }
    }

    private sealed class D042ProtectorModule : EncounterModule
    {
        public D042ProtectorModule()
            : base(ArenaBoundsSpec.Rect(new Vector2(0f, -100f), 14.5f, 22.5f, 0f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Dawntrail/Dungeon/D04Vanguard/D042Protector.cs
            // TODO(BMR-CUSTOM): D042Protector: dynamic Arena.Bounds changes
            // TODO(BMR-CUSTOM): BatteryCircuit: untranslated component 'GenericRotatingAOE'
            // TODO(BMR-CUSTOM): AccelerationBomb: custom overrides on 'StayMove'
            // TODO(BMR-CUSTOM): ArenaChanges: custom Update()
            // TODO(BMR-CUSTOM): ArenaChanges: custom OnMapEffect()
            ActivatePersistentComponent(new SpreadFromCastComponent(this, 37349u, 8f));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 37160u, HazardShape.Circle, 6f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 37350u, HazardShape.Circle, 6f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 39016u, HazardShape.Circle, 5f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 37155u, HazardShape.Rect, 50f, 1f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 37156u, HazardShape.Circle, 3f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 37151u, HazardShape.Rect, 26f, 2f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new StayMoveComponent(this, pyreticStatusId: 3802u));
            ActivatePersistentComponent(new LineStackComponent(this, 0u, 37345u, lengthYalms: 36f, halfWidthYalms: 2.5f, durationSec: 8f, castActionId: 37347u));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 37161u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
                new CombatHintRule { Kind = CombatHintKind.TankBuster, ActionId = 37162u, StatusId = 0u, Severity = 4, HintCode = "tankbuster" },
            ]));
        }
    }

    private sealed class D040VanguardAerostat2Module : EncounterModule
    {
        public D040VanguardAerostat2Module()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Dawntrail/Dungeon/D04Vanguard/D040VanguardAerostat2.cs
            // TODO(BMR-CUSTOM): D040VanguardAerostat2: overrides CalculateModuleAIHints
            ActivatePersistentComponent(new SimpleAoeComponent(this, 39017u, HazardShape.Cone, 12f, 0.785f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 38060u, HazardShape.Rect, 50f, 2f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 38452u, HazardShape.Donut, 12f, 3f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
        }
    }

    private sealed class D043ZanderModule : EncounterModule
    {
        public D043ZanderModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Dawntrail/Dungeon/D04Vanguard/D043Zander.cs
            // TODO(BMR-CUSTOM): D043Zander: dynamic Arena.Bounds changes
            // TODO(BMR-CUSTOM): SlitherbaneBurstCombo: untranslated component 'GenericAOEs'
            // TODO(BMR-CUSTOM): SaberRush: custom overrides on 'SingleTargetDelayableCast'
            // TODO(BMR-CUSTOM): ElectrothermiaArenaChange: custom OnMapEffect()
            ActivatePersistentComponent(new SimpleAoeComponent(this, 37198u, HazardShape.Cone, 19f, 0.785f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 36580u, HazardShape.Cone, 19f, 0.785f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 36581u, HazardShape.Cone, 19f, 0.785f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 36582u, HazardShape.Cone, 19f, 0.785f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 36583u, HazardShape.Cone, 19f, 0.785f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 36585u, HazardShape.Cone, 19f, 0.785f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 36586u, HazardShape.Cone, 19f, 0.785f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 36587u, HazardShape.Cone, 19f, 0.785f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 36588u, HazardShape.Cone, 19f, 0.785f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SpreadFromCastComponent(this, 37922u, 5f));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 36589u, HazardShape.Rect, 20f, 2f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 36590u, HazardShape.Rect, 20f, 2f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 36574u, HazardShape.Rect, 20f, 2f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 36575u, HazardShape.Rect, 20f, 20f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.TankBuster, ActionId = 36597u, StatusId = 0u, Severity = 4, HintCode = "tankbuster" },
                new CombatHintRule { Kind = CombatHintKind.TankBuster, ActionId = 36595u, StatusId = 0u, Severity = 4, HintCode = "tankbuster" },
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 36596u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 36594u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
            ]));
        }
    }
}

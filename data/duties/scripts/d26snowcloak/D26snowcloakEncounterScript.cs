using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Mechanics;

namespace AEAssist4.DutyScripts.D26snowcloak;

/// <summary>
/// Generated from BossModReborn CFC 27 for duty 'd26snowcloak' (Territory 1062).
/// </summary>
public sealed class D26snowcloakEncounterScript : MultiBossEncounterScript
{
    public const string Key = "d26snowcloak";
    public const uint MapTerritoryId = 1062u;

    public override string DutyKey => Key;
    public override uint TerritoryId => MapTerritoryId;

    public D26snowcloakEncounterScript()
    {
        RegisterBoss(new D261WandilModule(), [0xD07u]);
        RegisterBoss(new D260NorthernBateleurModule(), [0xD1Eu]);
        RegisterBoss(new D262YetiModule(), [0x3977u]);
        RegisterBoss(new D263FenrirModule(), [0x3979u]);
    }

    private sealed class D261WandilModule : EncounterModule
    {
        public D261WandilModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: RealmReborn/Dungeon/D26Snowcloak/D261Wandil.cs
            // TODO(BMR-CUSTOM): D261Wandil: dynamic Arena.Bounds changes
            // TODO(BMR-CUSTOM): D261Wandil: overrides CalculateModuleAIHints
            // TODO(BMR-CUSTOM): TundraArenaChange: untranslated component 'GenericAOEs'
            // TODO(BMR-CUSTOM): SnowDriftMove: untranslated component 'StayMove'
            ActivatePersistentComponent(new CleaveComponent(this, 3084u, HazardShape.Cone, 11.23f, 1.047f));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 3111u, HazardShape.Circle, 8f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 3085u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 3080u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
            ]));
        }
    }

    private sealed class D260NorthernBateleurModule : EncounterModule
    {
        public D260NorthernBateleurModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: RealmReborn/Dungeon/D26Snowcloak/D260NorthernBateleur.cs
            // TODO(BMR-CUSTOM): Frostbite: untranslated component 'GenericAOEs'
            // TODO(BMR-CUSTOM): WallRemoval: custom 'BossComponent' subclass
            ActivatePersistentComponent(new SimpleAoeComponent(this, 31264u, HazardShape.Cone, 7.9f, 0.785f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 3259u, HazardShape.Cone, 7.69f, 1.047f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 331u, HazardShape.Cone, 6.9f, 0.524f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
        }
    }

    private sealed class D262YetiModule : EncounterModule
    {
        public D262YetiModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: RealmReborn/Dungeon/D26Snowcloak/D262Yeti.cs
            // TODO(BMR-CUSTOM): SpinFrozenCircle: untranslated component 'ConcentricAOEs'
            ActivatePersistentComponent(new SimpleAoeComponent(this, 29585u, HazardShape.Cone, 12f, 1.047f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 29590u, HazardShape.Circle, 2f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 29589u, HazardShape.Circle, 15f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SpreadFromCastComponent(this, 29592u, 5f));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 29582u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
            ]));
        }
    }

    private sealed class D263FenrirModule : EncounterModule
    {
        public D263FenrirModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: RealmReborn/Dungeon/D26Snowcloak/D263Fenrir.cs
            // TODO(BMR-CUSTOM): PillarShatter2: untranslated component 'GenericAOEs'
            ActivatePersistentComponent(new SimpleAoeComponent(this, 29593u, HazardShape.Cone, 50f, 0.524f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 29648u, HazardShape.Circle, 8f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 29600u, HazardShape.Circle, 4f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new LineOfSightAoeComponent(this, 29599u, 80f, [0x397Au], mode: LineOfSightMode.Radial));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 29595u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
                new CombatHintRule { Kind = CombatHintKind.TankBuster, ActionId = 29596u, StatusId = 0u, Severity = 4, HintCode = "tankbuster" },
            ]));
        }
    }
}

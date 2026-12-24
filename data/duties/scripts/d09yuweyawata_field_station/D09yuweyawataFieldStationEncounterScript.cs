using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Mechanics;

namespace AEAssist4.DutyScripts.D09yuweyawataFieldStation;

/// <summary>
/// Generated from BossModReborn CFC 1008 for duty 'd09yuweyawata_field_station' (Territory 1242).
/// </summary>
public sealed class D09yuweyawataFieldStationEncounterScript : MultiBossEncounterScript
{
    public const string Key = "d09yuweyawata_field_station";
    public const uint MapTerritoryId = 1242u;

    public override string DutyKey => Key;
    public override uint TerritoryId => MapTerritoryId;

    public D09yuweyawataFieldStationEncounterScript()
    {
        RegisterBoss(new D90ForestBatModule(), [0x4612u]);
        RegisterBoss(new D90ForestWoolbackModule(), [0x46A4u]);
        RegisterBoss(new D091LindblumZaghnalModule(), [0x4641u]);
        RegisterBoss(new D90RottenResearcherModule(), [0x4652u]);
        RegisterBoss(new D90StationSpecterModule(), [0x4616u]);
        RegisterBoss(new D092OverseerKanilokkaModule(), [0x464Au]);
        RegisterBoss(new D90SprightlyPhoebadModule(), [0x4619u]);
        RegisterBoss(new D90SprightlyClayGolemModule(), [0x461Bu]);
        RegisterBoss(new D093LunipyatiModule(), [0x464Cu]);
    }

    private sealed class D90ForestBatModule : EncounterModule
    {
        public D90ForestBatModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Dawntrail/Dungeon/D09YuweyawataFieldStation/D90ForestBat.cs
            ActivatePersistentComponent(new SimpleAoeComponent(this, 40665u, HazardShape.Rect, 14f, 2f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 40668u, HazardShape.Cone, 9f, 0.785f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
        }
    }

    private sealed class D90ForestWoolbackModule : EncounterModule
    {
        public D90ForestWoolbackModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Dawntrail/Dungeon/D09YuweyawataFieldStation/D90ForestWoolback.cs
            ActivatePersistentComponent(new SimpleAoeComponent(this, 40668u, HazardShape.Cone, 9f, 0.785f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 40666u, HazardShape.Circle, 8f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
        }
    }

    private sealed class D091LindblumZaghnalModule : EncounterModule
    {
        public D091LindblumZaghnalModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(73f, 277f), 19.5f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Dawntrail/Dungeon/D09YuweyawataFieldStation/D091LindblumZaghnal.cs
            // TODO(BMR-CUSTOM): D091LindblumZaghnal: dynamic Arena.Bounds changes
            // TODO(BMR-CUSTOM): D091LindblumZaghnal: overrides CalculateModuleAIHints
            // TODO(BMR-CUSTOM): CellShock: custom OnMapEffect()
            // TODO(BMR-CUSTOM): LineVoltage: untranslated component 'GenericAOEs'
            ActivatePersistentComponent(new SpreadFromCastComponent(this, 40637u, 5f));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 40638u, HazardShape.Circle, 6f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 40635u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 41267u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 41258u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
            ]));
        }
    }

    private sealed class D90RottenResearcherModule : EncounterModule
    {
        public D90RottenResearcherModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Dawntrail/Dungeon/D09YuweyawataFieldStation/D90RottenHound.cs
        }
    }

    private sealed class D90StationSpecterModule : EncounterModule
    {
        public D90StationSpecterModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Dawntrail/Dungeon/D09YuweyawataFieldStation/D90StationSpecter.cs
            ActivatePersistentComponent(new SimpleAoeComponent(this, 40672u, HazardShape.Circle, 6f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 40671u, HazardShape.Cone, 7f, 1.047f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
        }
    }

    private sealed class D092OverseerKanilokkaModule : EncounterModule
    {
        public D092OverseerKanilokkaModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(116f, -66f), 19.5f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Dawntrail/Dungeon/D09YuweyawataFieldStation/D092OverseerKanilokka.cs
            // TODO(BMR-CUSTOM): D092OverseerKanilokka: dynamic Arena.Bounds changes
            // TODO(BMR-CUSTOM): LostHope: custom OnMapEffect()
            // TODO(BMR-CUSTOM): LostHope: custom AddAIHints()
            // TODO(BMR-CUSTOM): Soulweave: untranslated component 'GenericAOEs'
            // TODO(BMR-CUSTOM): ArenaChanges: custom OnMapEffect()
            ActivatePersistentComponent(new SimpleAoeComponent(this, 40646u, HazardShape.Circle, 18f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new MisdirectionComponent(this, 40645u));
            ActivatePersistentComponent(new StackWithCastComponent(this, 40651u, 6f, isDonutStack: false, donutInnerRadiusYalms: 0f));
            ActivatePersistentComponent(new SpreadFromCastComponent(this, 40649u, 5f));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 40656u, HazardShape.Cone, 35f, 0.262f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 40657u, HazardShape.Cone, 35f, 0.262f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 40647u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
                new CombatHintRule { Kind = CombatHintKind.TankBuster, ActionId = 40658u, StatusId = 0u, Severity = 4, HintCode = "tankbuster" },
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 40640u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
            ]));
        }
    }

    private sealed class D90SprightlyPhoebadModule : EncounterModule
    {
        public D90SprightlyPhoebadModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Dawntrail/Dungeon/D09YuweyawataFieldStation/D90SprightlyPhoebad.cs
            ActivatePersistentComponent(new SimpleAoeComponent(this, 40676u, HazardShape.Circle, 10f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 41118u, HazardShape.Cone, 12f, 1.047f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
        }
    }

    private sealed class D90SprightlyClayGolemModule : EncounterModule
    {
        public D90SprightlyClayGolemModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Dawntrail/Dungeon/D09YuweyawataFieldStation/D90SprightlyClayGolem.cs
            ActivatePersistentComponent(new SimpleAoeComponent(this, 40676u, HazardShape.Circle, 10f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 40675u, HazardShape.Cone, 15f, 1.047f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
        }
    }

    private sealed class D093LunipyatiModule : EncounterModule
    {
        public D093LunipyatiModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Dawntrail/Dungeon/D09YuweyawataFieldStation/D093Lunipyati.cs
            // TODO(BMR-CUSTOM): D093Lunipyati: dynamic Arena.Bounds changes
            // TODO(BMR-CUSTOM): RockBlast: untranslated component 'GenericAOEs'
            // TODO(BMR-CUSTOM): LeapingEarth: untranslated component 'GenericAOEs'
            // TODO(BMR-CUSTOM): JaggedEdge: custom AddAIHints()
            // TODO(BMR-CUSTOM): BoulderDance: untranslated component 'GenericAOEs'
            // TODO(BMR-CUSTOM): RagingClaw: untranslated component 'GenericAOEs'
            // TODO(BMR-CUSTOM): ArenaChanges: custom OnMapEffect()
            ActivatePersistentComponent(new SimpleAoeComponent(this, 40610u, HazardShape.Circle, 25f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new StackWithCastComponent(this, 40616u, 6f, isDonutStack: false, donutInnerRadiusYalms: 0f));
            ActivatePersistentComponent(new SpreadFromCastComponent(this, 40615u, 6f));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 40605u, HazardShape.Circle, 11f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.TankBuster, ActionId = 40619u, StatusId = 0u, Severity = 4, HintCode = "tankbuster" },
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 40603u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 40610u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 40618u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
            ]));
        }
    }
}

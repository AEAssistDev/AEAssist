using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Mechanics;

namespace AEAssist4.DutyScripts.D10fellCourtOfTroia;

/// <summary>
/// Generated from BossModReborn CFC 869 for duty 'd10fell_court_of_troia' (Territory 1070).
/// </summary>
public sealed class D10fellCourtOfTroiaEncounterScript : MultiBossEncounterScript
{
    public const string Key = "d10fell_court_of_troia";
    public const uint MapTerritoryId = 1070u;

    public override string DutyKey => Key;
    public override uint TerritoryId => MapTerritoryId;

    public D10fellCourtOfTroiaEncounterScript()
    {
        RegisterBoss(new D100TroianScavangerModule(), [0x397Du]);
        RegisterBoss(new D101EvilDreamersModule(), [0x3988u]);
        RegisterBoss(new D100TroianFootmanModule(), [0x399Eu]);
        RegisterBoss(new D100TroianBishopModule(), [0x3983u]);
        RegisterBoss(new D102BeatriceModule(), [0x396Du]);
        RegisterBoss(new D100TroianButlerModule(), [0x3986u]);
        RegisterBoss(new D103ScarmiglioneModule(), [0x39C5u]);
    }

    private sealed class D100TroianScavangerModule : EncounterModule
    {
        public D100TroianScavangerModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Endwalker/Dungeon/D10FellCourtOfTroia/D100TroianScavanger.cs
            // TODO(BMR-CUSTOM): D100TroianScavanger: overrides CalculateModuleAIHints
            ActivatePersistentComponent(new SimpleAoeComponent(this, 30213u, HazardShape.Circle, 5f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 30214u, HazardShape.Circle, 5f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 30212u, HazardShape.Cone, 6f, 0.785f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
        }
    }

    private sealed class D101EvilDreamersModule : EncounterModule
    {
        public D101EvilDreamersModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Endwalker/Dungeon/D10FellCourtOfTroia/D101EvilDreamers.cs
            // TODO(BMR-CUSTOM): EndlessNightmare: untranslated component 'CastHint'
            // TODO(BMR-CUSTOM): UniteMare3: untranslated component 'GenericAOEs'
            ActivatePersistentComponent(new SpreadFromCastComponent(this, 29626u, 6f));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 29627u, HazardShape.Rect, 41f, 2.5f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 29624u, HazardShape.Rect, 40f, 2.5f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 29622u, HazardShape.Circle, 18f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 29621u, HazardShape.Circle, 6f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
        }
    }

    private sealed class D100TroianFootmanModule : EncounterModule
    {
        public D100TroianFootmanModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Endwalker/Dungeon/D10FellCourtOfTroia/D100TroianFootman.cs
            // TODO(BMR-CUSTOM): D100TroianFootman: overrides CalculateModuleAIHints
            ActivatePersistentComponent(new SimpleAoeComponent(this, 30218u, HazardShape.Circle, 6f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 29712u, HazardShape.Circle, 12f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 29713u, HazardShape.Cone, 12f, 1.047f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 30215u, HazardShape.Cone, 6f, 1.047f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
        }
    }

    private sealed class D100TroianBishopModule : EncounterModule
    {
        public D100TroianBishopModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Endwalker/Dungeon/D10FellCourtOfTroia/D100TroianBishop.cs
            // TODO(BMR-CUSTOM): D100TroianBishop: overrides CalculateModuleAIHints
            ActivatePersistentComponent(new SimpleAoeComponent(this, 30217u, HazardShape.Cone, 12f, 1.047f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 30216u, HazardShape.Circle, 8f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
        }
    }

    private sealed class D102BeatriceModule : EncounterModule
    {
        public D102BeatriceModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Endwalker/Dungeon/D10FellCourtOfTroia/D102Beatrice.cs
            ActivatePersistentComponent(new StackWithCastComponent(this, 31208u, 6f, isDonutStack: false, donutInnerRadiusYalms: 0f));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 31207u, HazardShape.Donut, 20f, 10f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SpreadFromCastComponent(this, 29823u, 6f));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 29822u, HazardShape.Cone, 20f, 1.047f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new Gaze(this, 29828u, invertLookAt: false));
            ActivatePersistentComponent(new Gaze(this, 29821u, invertLookAt: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 29817u, HazardShape.Circle, 9f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 29818u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
                new CombatHintRule { Kind = CombatHintKind.TankBuster, ActionId = 29824u, StatusId = 0u, Severity = 4, HintCode = "tankbuster" },
                new CombatHintRule { Kind = CombatHintKind.Cleanse, ActionId = 0u, StatusId = 3364u, Severity = 4, HintCode = "cleanse" },
            ]));
        }
    }

    private sealed class D100TroianButlerModule : EncounterModule
    {
        public D100TroianButlerModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Endwalker/Dungeon/D10FellCourtOfTroia/D100TroianButler.cs
            // TODO(BMR-CUSTOM): D100TroianButler: overrides CalculateModuleAIHints
            ActivatePersistentComponent(new SimpleAoeComponent(this, 30220u, HazardShape.Circle, 8f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 30221u, HazardShape.Circle, 6f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 30223u, HazardShape.Circle, 6f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 30222u, HazardShape.Cone, 6f, 1.047f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 30219u, HazardShape.Cone, 30f, 0.785f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
        }
    }

    private sealed class D103ScarmiglioneModule : EncounterModule
    {
        public D103ScarmiglioneModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Endwalker/Dungeon/D10FellCourtOfTroia/D103Scarmiglione.cs
            // TODO(BMR-CUSTOM): D103Scarmiglione: dynamic Arena.Bounds changes
            // TODO(BMR-CUSTOM): CorruptorsPitch: custom overrides on 'RaidwideCastDelay'
            // TODO(BMR-CUSTOM): RottenRampageSpread: custom AddAIHints()
            // TODO(BMR-CUSTOM): VacuumWaveHint: untranslated component 'GenericAOEs'
            // TODO(BMR-CUSTOM): ArenaChanges: custom OnMapEffect()
            // TODO(BMR-CUSTOM): ArenaChanges: custom Update()
            // TODO(BMR-CUSTOM): VacuumWave: untranslated component 'GenericKnockback'
            ActivatePersistentComponent(new SpreadFromCastComponent(this, 30242u, 6f));
            ActivatePersistentComponent(new BaitAwayComponent(this, HazardShape.Circle, 5f, 0f, actionId: 30263u, iconId: 0u, tetherId: 0u, isTankBuster: true));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 30261u, HazardShape.Cone, 40f, 1.571f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SpreadFromCastComponent(this, 30233u, 6f));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 30232u, HazardShape.Circle, 6f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 30241u, HazardShape.Circle, 10f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 30260u, HazardShape.Circle, 25f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 30235u, HazardShape.Circle, 9f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new StackWithCastComponent(this, 30254u, 6f, isDonutStack: false, donutInnerRadiusYalms: 0f));
            ActivatePersistentComponent(new StackWithCastComponent(this, 30243u, 6f, isDonutStack: false, donutInnerRadiusYalms: 0f));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 30245u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 30257u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
            ]));
        }
    }
}

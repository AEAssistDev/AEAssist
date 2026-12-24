using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Mechanics;

namespace AEAssist4.DutyScripts.D05mtGulg;

/// <summary>
/// Generated from BossModReborn CFC 659 for duty 'd05mt_gulg' (Territory 822).
/// </summary>
public sealed class D05mtGulgEncounterScript : MultiBossEncounterScript
{
    public const string Key = "d05mt_gulg";
    public const uint MapTerritoryId = 822u;

    public override string DutyKey => Key;
    public override uint TerritoryId => MapTerritoryId;

    public D05mtGulgEncounterScript()
    {
        RegisterBoss(new D051ForgivenCrueltyModule(), [0x27CAu]);
        RegisterBoss(new D053ForgivenWhimsyModule(), [0x27CCu]);
        RegisterBoss(new D055ForgivenObscenityModule(), [0x27CEu]);
        RegisterBoss(new D052ForgivenApathyModule(), [0x28F0u]);
        RegisterBoss(new D050ForgivenPrejudiceModule(), [0x28F2u]);
        RegisterBoss(new D054ForgivenRevelryModule(), [0x28F3u]);
    }

    private sealed class D051ForgivenCrueltyModule : EncounterModule
    {
        public D051ForgivenCrueltyModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Shadowbringers/Dungeon/D05MtGulg/D051ForgivenCruelty.cs
            // TODO(BMR-CUSTOM): TyphoonWing2: untranslated component 'TyphoonWing'
            // TODO(BMR-CUSTOM): TyphoonWing1: untranslated component 'TyphoonWing'
            ActivatePersistentComponent(new SimpleAoeComponent(this, 16818u, HazardShape.Rect, 40f, 2.5f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 15619u, HazardShape.Circle, 10f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 15613u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
                new CombatHintRule { Kind = CombatHintKind.TankBuster, ActionId = 15611u, StatusId = 0u, Severity = 4, HintCode = "tankbuster" },
            ]));
        }
    }

    private sealed class D053ForgivenWhimsyModule : EncounterModule
    {
        public D053ForgivenWhimsyModule()
            : base(ArenaBoundsSpec.Rect(new Vector2(-240f, -50f), 14.5f, 14.5f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Shadowbringers/Dungeon/D05MtGulg/D053ForgivenWhimsy.cs
            // TODO(BMR-CUSTOM): Exegesis: untranslated component 'GenericAOEs'
            // TODO(BMR-CUSTOM): JudgmentDay: untranslated component 'GenericTowers'
            // TODO(BMR-CUSTOM): PerfectContrition: untranslated component 'GenericAOEs'
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 15627u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
                new CombatHintRule { Kind = CombatHintKind.TankBuster, ActionId = 15625u, StatusId = 0u, Severity = 4, HintCode = "tankbuster" },
            ]));
        }
    }

    private sealed class D055ForgivenObscenityModule : EncounterModule
    {
        public D055ForgivenObscenityModule()
            : base(ArenaBoundsSpec.Rect(new Vector2(-240f, 237f), 14.5f, 19.5f, 0f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Shadowbringers/Dungeon/D05MtGulg/D055ForgivenObscenity.cs
            // TODO(BMR-CUSTOM): PenancePianissimo: custom AddAIHints()
            // TODO(BMR-CUSTOM): Orbs: untranslated component 'GenericAOEs'
            // TODO(BMR-CUSTOM): GoldChaser: untranslated component 'GenericAOEs'
            ActivatePersistentComponent(new SimpleAoeComponent(this, 15642u, HazardShape.Rect, 40f, 2.5f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 15643u, HazardShape.Rect, 40f, 2.5f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 15648u, HazardShape.Rect, 40f, 2.5f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 18025u, HazardShape.Donut, 32f, 18f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 15641u, HazardShape.Donut, 16f, 10f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 15638u, HazardShape.Circle, 8f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 15640u, HazardShape.Circle, 8f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 15649u, HazardShape.Circle, 8f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 15636u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
                new CombatHintRule { Kind = CombatHintKind.TankBuster, ActionId = 15634u, StatusId = 0u, Severity = 4, HintCode = "tankbuster" },
            ]));
        }
    }

    private sealed class D052ForgivenApathyModule : EncounterModule
    {
        public D052ForgivenApathyModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Shadowbringers/Dungeon/D05MtGulg/D052ForgivenApathy.cs
            ActivatePersistentComponent(new SimpleAoeComponent(this, 16245u, HazardShape.Cone, 60f, 0.524f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 16814u, HazardShape.Cone, 12f, 0.785f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Interrupt, ActionId = 16815u, StatusId = 0u, Severity = 4, HintCode = "interrupt" },
            ]));
        }
    }

    private sealed class D050ForgivenPrejudiceModule : EncounterModule
    {
        public D050ForgivenPrejudiceModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Shadowbringers/Dungeon/D05MtGulg/D050ForgivenPrejudice.cs
            // TODO(BMR-CUSTOM): D050ForgivenPrejudice: non-trivial state machine 'D050ForgivenPrejudiceStates'
            // TODO(BMR-CUSTOM): D050ForgivenPrejudice: custom Raw.Update in 'D050ForgivenPrejudiceStates'
            ActivatePersistentComponent(new SimpleAoeComponent(this, 16813u, HazardShape.Rect, 40f, 4f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 16814u, HazardShape.Cone, 12f, 0.785f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Interrupt, ActionId = 16815u, StatusId = 0u, Severity = 4, HintCode = "interrupt" },
            ]));
        }
    }

    private sealed class D054ForgivenRevelryModule : EncounterModule
    {
        public D054ForgivenRevelryModule()
            : base(ArenaBoundsSpec.Rect(new Vector2(-240f, 176.3f), 14.65f, 14.4f, 0f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Shadowbringers/Dungeon/D05MtGulg/D054ForgivenRevelry.cs
            // TODO(BMR-CUSTOM): RightPalm: untranslated component 'Palm'
            // TODO(BMR-CUSTOM): LeftPalm: untranslated component 'Palm'
            ActivatePersistentComponent(new SimpleAoeComponent(this, 16251u, HazardShape.Rect, 40f, 2f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
        }
    }
}

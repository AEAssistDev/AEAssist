using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Mechanics;

namespace AEAssist4.DutyScripts.Cll1brionac4thlegionhelldiver;

/// <summary>
/// Generated from BossModReborn CFC 735 for duty 'cll1brionac4thlegionhelldiver' (Territory 920).
/// </summary>
public sealed class Cll1brionac4thlegionhelldiverEncounterScript : MultiBossEncounterScript
{
    public const string Key = "cll1brionac4thlegionhelldiver";
    public const uint MapTerritoryId = 920u;

    public override string DutyKey => Key;
    public override uint TerritoryId => MapTerritoryId;

    public Cll1brionac4thlegionhelldiverEncounterScript()
    {
        RegisterBoss(new CE13KillItWithFireModule(), [0x2E2Fu]);
        RegisterBoss(new CE12BayingOfHoundsModule(), [0x2E66u]);
        RegisterBoss(new CE14VigilForLostModule(), [0x2DBDu]);
        RegisterBoss(new Duel1GabrielModule(), [0x2DB7u]);
        RegisterBoss(new CE11ShadowOfDeathHandModule(), [0x2DA7u]);
        RegisterBoss(new CE21FinalFurlongModule(), [0x2DBBu]);
        RegisterBoss(new CE22TheHuntForRedChoctoberModule(), [0x2E68u]);
        RegisterBoss(new Duel2LyonModule(), [0x2E8Du]);
        RegisterBoss(new CE23FiresOfWarModule(), [0x2E75u]);
        RegisterBoss(new CE24PatriotGamesModule(), [0x2E14u]);
        RegisterBoss(new CE34TrampledUnderHoofModule(), [0x2ECFu]);
        RegisterBoss(new Duel3SartauvoirModule(), [0x2E6Eu]);
        RegisterBoss(new CE31MetalFoxChaosModule(), [0x2DB5u]);
        RegisterBoss(new CE32RiseOfTheRobotsModule(), [0x2E8Cu]);
        RegisterBoss(new CE33WhereStrodeTheBehemothModule(), [0x2DCBu]);
        RegisterBoss(new ConflictingWithTheFirstLawModule(), [0x2EA3u]);
        RegisterBoss(new HeavyBootsOfLeadModule(), [0x2EA5u]);
        RegisterBoss(new PyromancerSupremeModule(), [0x2EF7u]);
        RegisterBoss(new MyFamilyAndOtherAnimalsModule(), [0x2FCFu]);
        RegisterBoss(new CacusModule(), [0x2FAEu]);
        RegisterBoss(new CLL2AlbeleoTheMaleficentModule(), [0x2F06u]);
        RegisterBoss(new CLL1Brionac4thLegionHelldiverModule(), [0x2ECCu]);
        RegisterBoss(new CLL3AdrammelechModule(), [0x2E01u]);
        RegisterBoss(new CLL4DawonModule(), [0x2EBDu]);
    }

    private sealed class CE13KillItWithFireModule : EncounterModule
    {
        public CE13KillItWithFireModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Shadowbringers/Foray/CriticalEngagement/CE13KillItWithFire.cs
            // TODO(BMR-CUSTOM): DeadLeaves: untranslated component 'GenericAOEs'
            ActivatePersistentComponent(new StackWithCastComponent(this, 20524u, 6f, isDonutStack: false, donutInnerRadiusYalms: 0f));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 20522u, HazardShape.Circle, 6f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 20520u, HazardShape.Rect, 30f, 1f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new VoidzoneComponent(this, 4f, entityDataId: 11825u, dropActionId: 0u));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.TankBuster, ActionId = 20527u, StatusId = 0u, Severity = 4, HintCode = "tankbuster" },
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 20525u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
            ]));
        }
    }

    private sealed class CE12BayingOfHoundsModule : EncounterModule
    {
        public CE12BayingOfHoundsModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Shadowbringers/Foray/CriticalEngagement/CE12BayingOfHounds.cs
            // TODO(BMR-CUSTOM): VoidQuake: untranslated component 'GenericAOEs'
            // TODO(BMR-CUSTOM): VoidTornado: untranslated component 'CastHint'
            // TODO(BMR-CUSTOM): Hellpounce: untranslated component 'GenericAOEs'
            ActivatePersistentComponent(new SimpleAoeComponent(this, 20544u, HazardShape.Cone, 60f, 0.524f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 20545u, HazardShape.Cone, 60f, 0.524f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 20542u, HazardShape.Cone, 60f, 0.524f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 20553u, HazardShape.Rect, 50f, 5f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 20538u, HazardShape.Circle, 5f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 20535u, HazardShape.Cone, 19f, 0.785f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.TankBuster, ActionId = 20534u, StatusId = 0u, Severity = 4, HintCode = "tankbuster" },
            ]));
        }
    }

    private sealed class CE14VigilForLostModule : EncounterModule
    {
        public CE14VigilForLostModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Shadowbringers/Foray/CriticalEngagement/CE14VigilForLost.cs
            ActivatePersistentComponent(new SimpleAoeComponent(this, 21268u, HazardShape.Rect, 50f, 2f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new TowerComponent(this, 21266u, defaultRadiusYalms: 6f, defaultMinSoakers: 1, defaultMaxSoakers: 1));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 20151u, HazardShape.Circle, 16f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 20150u, HazardShape.Circle, 30f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 20148u, HazardShape.Circle, 12f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 20146u, HazardShape.Circle, 10f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 20152u, HazardShape.Circle, 10f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 20154u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
                new CombatHintRule { Kind = CombatHintKind.TankBuster, ActionId = 20153u, StatusId = 0u, Severity = 4, HintCode = "tankbuster" },
            ]));
        }
    }

    private sealed class Duel1GabrielModule : EncounterModule
    {
        public Duel1GabrielModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 15f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Shadowbringers/Foray/Duel/Duel1Gabriel/Duel1Gabriel.cs
            // TODO(BMR-CUSTOM): Duel1Gabriel: non-trivial state machine 'Duel1GabrielStates'
            // TODO(BMR-CUSTOM): DynamicSensoryJammer: custom overrides on 'StayMove'
            // TODO(BMR-CUSTOM): EnhancedMobility: custom AddAIHints()
            // TODO(BMR-CUSTOM): EnhancedMobilityWeakpoint: untranslated component 'CastWeakpoint'
            // TODO(BMR-CUSTOM): EnhancedMobilityFullyAnalyzedHint: untranslated component 'CastHint'
            // TODO(BMR-CUSTOM): InfraredHomingMissileBait: custom AddAIHints()
            ActivatePersistentComponent(new VoidzoneComponent(this, 1.3f, entityDataId: 11704u, dropActionId: 0u));
            ActivatePersistentComponent(new VoidzoneComponent(this, 3f, entityDataId: 2011220u, dropActionId: 20109u));
            ActivatePersistentComponent(new StayMoveComponent(this, pyreticStatusId: 1269u));
            ActivatePersistentComponent(new TowerComponent(this, 21480u, defaultRadiusYalms: 4f, defaultMinSoakers: 1, defaultMaxSoakers: 1));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 21398u, HazardShape.Circle, 15f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
        }
    }

    private sealed class CE11ShadowOfDeathHandModule : EncounterModule
    {
        public CE11ShadowOfDeathHandModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Shadowbringers/Foray/CriticalEngagement/CE11ShadowOfDeathHand.cs
            // TODO(BMR-CUSTOM): Wind: custom AddAIHints()
            // TODO(BMR-CUSTOM): BestialLoyalty: untranslated component 'CastHint'
            // TODO(BMR-CUSTOM): ArenaChange: untranslated component 'GenericAOEs'
            ActivatePersistentComponent(new VoidzoneComponent(this, 4f, entityDataId: 11690u, dropActionId: 0u));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 20188u, HazardShape.Circle, 8f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 20174u, HazardShape.Rect, 40f, 20f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new StackWithCastComponent(this, 20173u, 6f, isDonutStack: false, donutInnerRadiusYalms: 0f));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 20172u, HazardShape.Rect, 40f, 4f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 20191u, HazardShape.Rect, 40f, 4f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 20175u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
                new CombatHintRule { Kind = CombatHintKind.TankBuster, ActionId = 20171u, StatusId = 0u, Severity = 4, HintCode = "tankbuster" },
                new CombatHintRule { Kind = CombatHintKind.Interrupt, ActionId = 20166u, StatusId = 0u, Severity = 4, HintCode = "interrupt" },
            ]));
        }
    }

    private sealed class CE21FinalFurlongModule : EncounterModule
    {
        public CE21FinalFurlongModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Shadowbringers/Foray/CriticalEngagement/CE21FinalFurlong.cs
            // TODO(BMR-CUSTOM): CoffinNails: custom AddAIHints()
            ActivatePersistentComponent(new SimpleAoeComponent(this, 20129u, HazardShape.Cone, 60f, 0.785f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 20126u, HazardShape.Circle, 6f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 21019u, HazardShape.Circle, 6f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new StackWithCastComponent(this, 20125u, 6f, isDonutStack: false, donutInnerRadiusYalms: 0f));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 20132u, HazardShape.Circle, 12f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 20131u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
                new CombatHintRule { Kind = CombatHintKind.TankBuster, ActionId = 20130u, StatusId = 0u, Severity = 4, HintCode = "tankbuster" },
            ]));
        }
    }

    private sealed class CE22TheHuntForRedChoctoberModule : EncounterModule
    {
        public CE22TheHuntForRedChoctoberModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Shadowbringers/Foray/CriticalEngagement/CE22TheHuntForRedChoctober.cs
            // TODO(BMR-CUSTOM): ChocoMeteorStream: untranslated component 'GenericAOEs'
            // TODO(BMR-CUSTOM): ChocoMeteorStrike: untranslated component 'Exaflare'
            ActivatePersistentComponent(new StackWithIconComponent(this, 161u, 20570u, 5f, durationSec: 5.1f));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 21424u, HazardShape.Circle, 21f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new TowerComponent(this, 20580u, defaultRadiusYalms: 5f, defaultMinSoakers: 1, defaultMaxSoakers: 1));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 20568u, HazardShape.Circle, 6f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 20582u, HazardShape.Rect, 40f, 8f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 20574u, HazardShape.Rect, 40f, 10f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.TankBuster, ActionId = 20588u, StatusId = 0u, Severity = 4, HintCode = "tankbuster" },
            ]));
        }
    }

    private sealed class Duel2LyonModule : EncounterModule
    {
        public Duel2LyonModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(211f, 380f), 24.5f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Shadowbringers/Foray/Duel/Duel2Lyon/Duel2Lyon.cs
            // TODO(BMR-CUSTOM): Duel2Lyon: dynamic Arena.Bounds changes
            // TODO(BMR-CUSTOM): SkyrendingStrike: untranslated component 'CastHint'
            // TODO(BMR-CUSTOM): DynasticFlame: custom AddAIHints()
            // TODO(BMR-CUSTOM): SpitefulFlameCircleVoidzone: untranslated component 'GenericAOEs'
            // TODO(BMR-CUSTOM): NaturesBlood: untranslated component 'Exaflare'
            // TODO(BMR-CUSTOM): WindsPeakKB: untranslated component 'GenericKnockback'
            // TODO(BMR-CUSTOM): RavenousGale: untranslated component 'GenericAOEs'
            // TODO(BMR-CUSTOM): TasteOfBloodHint: untranslated component 'CastHint'
            // TODO(BMR-CUSTOM): HeartOfNature: untranslated component 'ConcentricAOEs'
            // TODO(BMR-CUSTOM): ArenaChange: untranslated component 'GenericAOEs'
            ActivatePersistentComponent(new BaitAwayComponent(this, HazardShape.Circle, 10f, 0f, actionId: 0u, iconId: 0u, tetherId: 5u, isTankBuster: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 20809u, HazardShape.Rect, 80f, 2f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new Gaze(this, 20810u, invertLookAt: false));
            ActivatePersistentComponent(new MisdirectionComponent(this, 20814u));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 20811u, HazardShape.Circle, 5f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 20815u, HazardShape.Cone, 40f, 1.571f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.TankBuster, ActionId = 20816u, StatusId = 0u, Severity = 4, HintCode = "tankbuster" },
                new CombatHintRule { Kind = CombatHintKind.Dispel, ActionId = 0u, StatusId = 206u, Severity = 3, HintCode = "dispel" },
            ]));
        }
    }

    private sealed class CE23FiresOfWarModule : EncounterModule
    {
        public CE23FiresOfWarModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Shadowbringers/Foray/CriticalEngagement/CE23FiresOfWar.cs
            // TODO(BMR-CUSTOM): SlowDeflagration: untranslated component 'CastHint'
            // TODO(BMR-CUSTOM): TooHotToHandle: custom AddAIHints()
            // TODO(BMR-CUSTOM): ExplosiveCountdown: untranslated component 'ConcentricAOEs'
            // TODO(BMR-CUSTOM): CantTouchThis: custom AddAIHints()
            ActivatePersistentComponent(new CleaveComponent(this, 21255u, HazardShape.Cone, 8f, 1.047f));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 20668u, HazardShape.Circle, 24f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new TowerComponent(this, 20659u, defaultRadiusYalms: 4f, defaultMinSoakers: 1, defaultMaxSoakers: 1));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 20666u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
            ]));
        }
    }

    private sealed class CE24PatriotGamesModule : EncounterModule
    {
        public CE24PatriotGamesModule()
            : base(ArenaBoundsSpec.Rect(new Vector2(-239.999f, 413.999f), 24.5f, 24.5f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Shadowbringers/Foray/CriticalEngagement/CE24PatriotGames.cs
            // TODO(BMR-CUSTOM): ElectrochemicalReaction: custom AddAIHints()
            // TODO(BMR-CUSTOM): LightningRod: custom Update()
            ActivatePersistentComponent(new SimpleAoeComponent(this, 20455u, HazardShape.Circle, 15f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 20446u, HazardShape.Circle, 10f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 20444u, HazardShape.Cone, 30f, 1.047f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.TankBuster, ActionId = 20453u, StatusId = 0u, Severity = 4, HintCode = "tankbuster" },
                new CombatHintRule { Kind = CombatHintKind.TankBuster, ActionId = 20451u, StatusId = 0u, Severity = 4, HintCode = "tankbuster" },
            ]));
        }
    }

    private sealed class CE34TrampledUnderHoofModule : EncounterModule
    {
        public CE34TrampledUnderHoofModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Shadowbringers/Foray/CriticalEngagement/CE34TrampledUnderHoof.cs
            // TODO(BMR-CUSTOM): CE34TrampledUnderHoof: overrides CalculateModuleAIHints
            // TODO(BMR-CUSTOM): DemonEye: untranslated component 'GenericGaze'
            // TODO(BMR-CUSTOM): GlimmerInTheDark: untranslated component 'GenericAOEs'
            // TODO(BMR-CUSTOM): ArenaChange: untranslated component 'GenericAOEs'
            ActivatePersistentComponent(new SimpleAoeComponent(this, 20964u, HazardShape.Cone, 40f, 0.785f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 20966u, HazardShape.Circle, 8f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new StackWithCastComponent(this, 20967u, 8f, isDonutStack: false, donutInnerRadiusYalms: 0f));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.TankBuster, ActionId = 20968u, StatusId = 0u, Severity = 4, HintCode = "tankbuster" },
            ]));
        }
    }

    private sealed class Duel3SartauvoirModule : EncounterModule
    {
        public Duel3SartauvoirModule()
            : base(ArenaBoundsSpec.Rect(new Vector2(-15f, 145f), 18f, 18f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Shadowbringers/Foray/Duel/Duel3Sartauvoir/Duel3Sartauvoir.cs
            // TODO(BMR-CUSTOM): BioIV: custom AddAIHints()
            // TODO(BMR-CUSTOM): ThermalWave: untranslated component 'GenericAOEs'
            // TODO(BMR-CUSTOM): Meltdown: untranslated component 'GenericAOEs'
            // TODO(BMR-CUSTOM): Flamedive: untranslated component 'GenericAOEs'
            // TODO(BMR-CUSTOM): Backdraft: custom AddAIHints()
            ActivatePersistentComponent(new SimpleAoeComponent(this, 20646u, HazardShape.Circle, 8f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new VoidzoneComponent(this, 3f, entityDataId: 11887u, dropActionId: 0u));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 20656u, HazardShape.Rect, 44f, 5f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new KnockbackComponent(this, 20635u, 16f, isRadial: true, ignoreImmunity: false, isDrawIn: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 20642u, HazardShape.Rect, 20f, 10f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 20636u, HazardShape.Rect, 20f, 10f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 20648u, HazardShape.Circle, 6f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 20644u, HazardShape.Circle, 19f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 20639u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
            ]));
        }
    }

    private sealed class CE31MetalFoxChaosModule : EncounterModule
    {
        public CE31MetalFoxChaosModule()
            : base(ArenaBoundsSpec.Rect(new Vector2(-234f, 262f), 29.5f, 29.5f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Shadowbringers/Foray/CriticalEngagement/CE31MetalFoxChaos.cs
            // TODO(BMR-CUSTOM): MagitekBitLasers: untranslated component 'GenericAOEs'
            ActivatePersistentComponent(new BaitAwayComponent(this, HazardShape.Rect, 20f, 7f, actionId: 20139u, iconId: 0u, tetherId: 0u, isTankBuster: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 20140u, HazardShape.Circle, 10f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 21251u, HazardShape.Circle, 5f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 20138u, HazardShape.Cone, 60f, 1.309f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 20137u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
            ]));
        }
    }

    private sealed class CE32RiseOfTheRobotsModule : EncounterModule
    {
        public CE32RiseOfTheRobotsModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(104f, 237f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Shadowbringers/Foray/CriticalEngagement/CE32RiseOfTheRobots.cs
            // TODO(BMR-CUSTOM): Train: custom AddAIHints()
            // TODO(BMR-CUSTOM): OrderForcedMarch: custom AddAIHints()
            // TODO(BMR-CUSTOM): OrderTowers: untranslated component 'GenericAOEs'
            // TODO(BMR-CUSTOM): ArenaChange: untranslated component 'GenericAOEs'
            ActivatePersistentComponent(new ForcedMarchComponent(this, 1294u, backwardStatusId: 1295u, leftStatusId: 1296u, rightStatusId: 0u, marchDistanceYalms: 12f));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 20687u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 20681u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
            ]));
        }
    }

    private sealed class CE33WhereStrodeTheBehemothModule : EncounterModule
    {
        public CE33WhereStrodeTheBehemothModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Shadowbringers/Foray/CriticalEngagement/CE33WhereStrodeTheBehemoth.cs
            // TODO(BMR-CUSTOM): Thunderbolt: untranslated component 'GenericAOEs'
            ActivatePersistentComponent(new SimpleAoeComponent(this, 20198u, HazardShape.Rect, 60f, 3f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new BaitAwayComponent(this, HazardShape.Cone, 18f, 1.047f, actionId: 20193u, iconId: 0u, tetherId: 0u, isTankBuster: true));
            ActivatePersistentComponent(new VoidzoneComponent(this, 6f, entityDataId: 2004780u, dropActionId: 20196u));
            ActivatePersistentComponent(new LineOfSightAoeComponent(this, 20194u, 30f, [0x2DCCu], mode: LineOfSightMode.Radial));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 20200u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
            ]));
        }
    }

    private sealed class ConflictingWithTheFirstLawModule : EncounterModule
    {
        public ConflictingWithTheFirstLawModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Shadowbringers/Foray/Skirmish/ConflictingWithTheFirstLaw.cs
            // TODO(BMR-CUSTOM): ConflictingWithTheFirstLaw: overrides CalculateModuleAIHints
            ActivatePersistentComponent(new SimpleAoeComponent(this, 21243u, HazardShape.Circle, 12f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 21241u, HazardShape.Cone, 8f, 1.047f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 21167u, HazardShape.Circle, 5f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 21180u, HazardShape.Circle, 8f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 21166u, HazardShape.Circle, 10f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 21314u, HazardShape.Circle, 15f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new StackWithCastComponent(this, 21316u, 6f, isDonutStack: false, donutInnerRadiusYalms: 0f));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 21315u, HazardShape.Cross, 50f, 3.5f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
        }
    }

    private sealed class HeavyBootsOfLeadModule : EncounterModule
    {
        public HeavyBootsOfLeadModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Shadowbringers/Foray/Skirmish/HeavyBootsOfLead.cs
            // TODO(BMR-CUSTOM): HeavyBootsOfLead: overrides CalculateModuleAIHints
            ActivatePersistentComponent(new SimpleAoeComponent(this, 21478u, HazardShape.Rect, 4f, 1.5f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 21292u, HazardShape.Cone, 13f, 1.047f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 21291u, HazardShape.Circle, 13f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 21290u, HazardShape.Rect, 17f, 3.5f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 21289u, HazardShape.Cone, 8f, 1.047f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 21288u, HazardShape.Cone, 6f, 1.047f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 21287u, HazardShape.Cone, 6f, 0.785f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 21246u, HazardShape.Circle, 5f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 21522u, HazardShape.Cone, 40f, 0.524f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 21188u, HazardShape.Circle, 6f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new StackWithCastComponent(this, 21521u, 6f, isDonutStack: false, donutInnerRadiusYalms: 0f));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 21520u, HazardShape.Cross, 50f, 3.5f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 21538u, HazardShape.Circle, 8f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 21519u, HazardShape.Circle, 15f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 21523u, HazardShape.Rect, 75f, 2f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
        }
    }

    private sealed class PyromancerSupremeModule : EncounterModule
    {
        public PyromancerSupremeModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Shadowbringers/Foray/Skirmish/PyromancerSupreme.cs
            // TODO(BMR-CUSTOM): PyromancerSupreme: overrides CalculateModuleAIHints
            // TODO(BMR-CUSTOM): PyromancerSupreme: custom Raw.Update in 'PyromancerSupremeStates'
            ActivatePersistentComponent(new SimpleAoeComponent(this, 21246u, HazardShape.Circle, 5f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 21274u, HazardShape.Circle, 5f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 20926u, HazardShape.Donut, 40f, 6f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 20928u, HazardShape.Cross, 40f, 9f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 20931u, HazardShape.Circle, 10f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 20927u, HazardShape.Rect, 60f, 4f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 20929u, HazardShape.Circle, 8f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 20930u, HazardShape.Circle, 8f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
        }
    }

    private sealed class MyFamilyAndOtherAnimalsModule : EncounterModule
    {
        public MyFamilyAndOtherAnimalsModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Shadowbringers/Foray/Skirmish/MyFamilyAndOtherAnimals.cs
            // TODO(BMR-CUSTOM): MyFamilyAndOtherAnimals: overrides CalculateModuleAIHints
            ActivatePersistentComponent(new SimpleAoeComponent(this, 21439u, HazardShape.Circle, 6f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 21438u, HazardShape.Cone, 6f, 1.047f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 21291u, HazardShape.Circle, 13f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 21290u, HazardShape.Rect, 17f, 3.5f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 21289u, HazardShape.Cone, 8f, 1.047f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 21288u, HazardShape.Cone, 6f, 1.047f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 21287u, HazardShape.Cone, 6f, 0.785f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 21478u, HazardShape.Rect, 4f, 1.5f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
        }
    }

    private sealed class CacusModule : EncounterModule
    {
        public CacusModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(-234.1f, 260.1f), 50f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Shadowbringers/Foray/Skirmish/OfSteelAndFlame.cs
            // TODO(BMR-CUSTOM): Cacus: custom Raw.Update in 'CacusStates'
            // TODO(BMR-CUSTOM): GrandSword: untranslated component 'GenericRotatingAOE'
            // TODO(BMR-CUSTOM): ThermalShock: custom AddAIHints()
            ActivatePersistentComponent(new SimpleAoeComponent(this, 20928u, HazardShape.Cross, 40f, 9f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 20931u, HazardShape.Circle, 10f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 20930u, HazardShape.Circle, 8f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 20929u, HazardShape.Circle, 8f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 20927u, HazardShape.Rect, 60f, 4f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 21022u, HazardShape.Circle, 10f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 21558u, HazardShape.Circle, 6f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 21556u, HazardShape.Rect, 40f, 5f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 21559u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
            ]));
        }
    }

    private sealed class CLL2AlbeleoTheMaleficentModule : EncounterModule
    {
        public CLL2AlbeleoTheMaleficentModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Shadowbringers/Foray/CastrumLacusLitore/CLL2AlbeleoTheMaleficient/CLL2AlbeleoTheMaleficient.cs
            // TODO(BMR-CUSTOM): CLL2AlbeleoTheMaleficent: overrides CalculateModuleAIHints
            // TODO(BMR-CUSTOM): CLL2AlbeleoTheMaleficent: custom Raw.Update in 'CLL2AlbeleoTheMaleficentStates'
            ActivatePersistentComponent(new Gaze(this, 21508u, invertLookAt: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 21506u, HazardShape.Cone, 27f, 1.047f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 21502u, HazardShape.Rect, 40f, 3f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 21505u, HazardShape.Circle, 6f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 21503u, HazardShape.Circle, 5f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Interrupt, ActionId = 21510u, StatusId = 0u, Severity = 4, HintCode = "interrupt" },
            ]));
        }
    }

    private sealed class CLL1Brionac4thLegionHelldiverModule : EncounterModule
    {
        public CLL1Brionac4thLegionHelldiverModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Shadowbringers/Foray/CastrumLacusLitore/CLL1Brionac4thLegionHelldiver/CLL1Brionac4thLegionHelldiver.cs
            // TODO(BMR-CUSTOM): CLL1Brionac4thLegionHelldiver: overrides CalculateModuleAIHints
            // TODO(BMR-CUSTOM): CLL1Brionac4thLegionHelldiver: custom Raw.Update in 'CLL1Brionac4thLegionHelldiverStates'
            // TODO(BMR-CUSTOM): InfraredBlast: custom AddAIHints()
            // TODO(BMR-CUSTOM): WildCharges: custom AddAIHints()
            // TODO(BMR-CUSTOM): Magnetism: custom AddAIHints()
            // TODO(BMR-CUSTOM): OrbsAOE: untranslated component 'GenericAOEs'
            // TODO(BMR-CUSTOM): ChainCannon: untranslated component 'GenericAOEs'
            // TODO(BMR-CUSTOM): BossHealths: custom 'BossComponent' subclass
            ActivatePersistentComponent(new TetherComponent(this, 20974u, TetherMechanicKind.InterceptTether, distanceYalms: 20f));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 20984u, HazardShape.Circle, 6f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 20982u, HazardShape.Rect, 20f, 3f, 0f, AoeOriginSource.SourceActor, isChargeRect: true));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 20943u, HazardShape.Cone, 47f, 1.134f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 20942u, HazardShape.Cone, 47f, 1.134f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 20955u, HazardShape.Rect, 40f, 5f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.TankBuster, ActionId = 20991u, StatusId = 0u, Severity = 4, HintCode = "tankbuster" },
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 20989u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 21445u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
                new CombatHintRule { Kind = CombatHintKind.TankBuster, ActionId = 20957u, StatusId = 0u, Severity = 4, HintCode = "tankbuster" },
            ]));
        }
    }

    private sealed class CLL3AdrammelechModule : EncounterModule
    {
        public CLL3AdrammelechModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(80f, -606f), 29.5f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Shadowbringers/Foray/CastrumLacusLitore/CLL3Adrammelech/CLL3Adrammelech.cs
            // TODO(BMR-CUSTOM): CLL3Adrammelech: dynamic Arena.Bounds changes
            // TODO(BMR-CUSTOM): CLL3Adrammelech: overrides CalculateModuleAIHints
            // TODO(BMR-CUSTOM): StoneIV: untranslated component 'ConcentricAOEs'
            // TODO(BMR-CUSTOM): FireIV: custom overrides on 'StayMove'
            // TODO(BMR-CUSTOM): BlizzardIV: custom Update()
            // TODO(BMR-CUSTOM): WaterIV3: untranslated component 'WaterIV'
            // TODO(BMR-CUSTOM): WaterIV1: untranslated component 'WaterIV'
            // TODO(BMR-CUSTOM): ArenaChange: untranslated component 'GenericAOEs'
            ActivatePersistentComponent(new VoidzoneComponent(this, 6.5f, entityDataId: 11785u, dropActionId: 0u));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 20352u, HazardShape.Donut, 30f, 15f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 20358u, HazardShape.Donut, 30f, 15f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 20351u, HazardShape.Circle, 18f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 20357u, HazardShape.Circle, 18f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 20365u, HazardShape.Rect, 20f, 1.5f, 0f, AoeOriginSource.SourceActor, isChargeRect: true));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 20558u, HazardShape.Rect, 20f, 1.5f, 0f, AoeOriginSource.SourceActor, isChargeRect: true));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 20559u, HazardShape.Rect, 20f, 1.5f, 0f, AoeOriginSource.SourceActor, isChargeRect: true));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 20560u, HazardShape.Rect, 20f, 1.5f, 0f, AoeOriginSource.SourceActor, isChargeRect: true));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 20561u, HazardShape.Rect, 20f, 1.5f, 0f, AoeOriginSource.SourceActor, isChargeRect: true));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 20562u, HazardShape.Rect, 20f, 1.5f, 0f, AoeOriginSource.SourceActor, isChargeRect: true));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 20366u, HazardShape.Circle, 35f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 20363u, HazardShape.Circle, 6f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 20368u, HazardShape.Circle, 6f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new StayMoveComponent(this, pyreticStatusId: 960u));
            ActivatePersistentComponent(new StayMoveComponent(this, pyreticStatusId: 960u));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.TankBuster, ActionId = 20373u, StatusId = 0u, Severity = 4, HintCode = "tankbuster" },
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 20374u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
            ]));
        }
    }

    private sealed class CLL4DawonModule : EncounterModule
    {
        public CLL4DawonModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(80f, -813f), 34.5f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Shadowbringers/Foray/CastrumLacusLitore/CLL4Dawon/CLL3Dawon.cs
            // TODO(BMR-CUSTOM): CLL4Dawon: dynamic Arena.Bounds changes
            // TODO(BMR-CUSTOM): CLL4Dawon: overrides CalculateModuleAIHints
            // TODO(BMR-CUSTOM): WindsPeakKB: custom AddAIHints()
            // TODO(BMR-CUSTOM): NaturesPulse: untranslated component 'ConcentricAOEs'
            // TODO(BMR-CUSTOM): NaturesBlood: untranslated component 'Exaflare'
            // TODO(BMR-CUSTOM): Obey: untranslated component 'GenericAOEs'
            // TODO(BMR-CUSTOM): VerdantScarletPlume: untranslated component 'GenericAOEs'
            // TODO(BMR-CUSTOM): LeftRightHammer: custom Update()
            // TODO(BMR-CUSTOM): ArenaChanges: untranslated component 'GenericAOEs'
            ActivatePersistentComponent(new KnockbackComponent(this, 20847u, 10f, isRadial: true, ignoreImmunity: false, isDrawIn: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 20847u, HazardShape.Circle, 5f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new Gaze(this, 20846u, invertLookAt: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 20851u, HazardShape.Cone, 40f, 1.571f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 20871u, HazardShape.Cone, 25f, 0.524f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 20872u, HazardShape.Cone, 9f, 0.785f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 20870u, HazardShape.Cone, 25f, 1.047f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 20853u, HazardShape.Circle, 12f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 20856u, HazardShape.Donut, 60f, 12f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 20857u, HazardShape.Cross, 50f, 7f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 20855u, HazardShape.Cone, 50f, 0.175f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 20830u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
                new CombatHintRule { Kind = CombatHintKind.TankBuster, ActionId = 20852u, StatusId = 0u, Severity = 4, HintCode = "tankbuster" },
                new CombatHintRule { Kind = CombatHintKind.TankBuster, ActionId = 20859u, StatusId = 0u, Severity = 4, HintCode = "tankbuster" },
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 20858u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
            ]));
        }
    }
}

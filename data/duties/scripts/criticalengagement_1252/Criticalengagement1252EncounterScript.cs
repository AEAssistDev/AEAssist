using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Mechanics;

namespace AEAssist4.DutyScripts.Criticalengagement1252;

/// <summary>
/// Generated from BossModReborn CFC 1018 for duty 'criticalengagement_1252' (Territory 1252).
/// </summary>
public sealed class Criticalengagement1252EncounterScript : MultiBossEncounterScript
{
    public const string Key = "criticalengagement_1252";
    public const uint MapTerritoryId = 1252u;

    public override string DutyKey => Key;
    public override uint TerritoryId => MapTerritoryId;

    public Criticalengagement1252EncounterScript()
    {
        RegisterBoss(new CE113ScourgeOfMindModule(), [0x46B5u]);
        RegisterBoss(new CE101BlackRegimentModule(), [0x46A7u]);
        RegisterBoss(new CE107UnbridledModule(), [0x4703u]);
        RegisterBoss(new CE105CrawlingDeathModule(), [0x46C4u]);
        RegisterBoss(new CE108CalamityBoundModule(), [0x46C9u]);
        RegisterBoss(new CE106TrialByClawModule(), [0x4715u]);
        RegisterBoss(new CE102FromTimesBygoneModule(), [0x469Bu]);
        RegisterBoss(new CE109CompanyOfStoneModule(), [0x471Eu]);
        RegisterBoss(new CE111SharkAttackModule(), [0x4704u]);
        RegisterBoss(new CE114OnTheHuntModule(), [0x46DCu]);
        RegisterBoss(new CE103WithExtremePrejudiceModule(), [0x46E1u]);
        RegisterBoss(new CE104NoiseComplaintModule(), [0x469Eu]);
        RegisterBoss(new CE115CursedConcernModule(), [0x46E7u]);
        RegisterBoss(new CE112EternalWatchModule(), [0x46CCu]);
        RegisterBoss(new CE110FlameOfDuskModule(), [0x46D1u]);
        RegisterBoss(new RoughWatersModule(), [0x4718u]);
        RegisterBoss(new GoldenGuardianModule(), [0x471Au]);
        RegisterBoss(new KingOfTheCrescentModule(), [0x46D7u]);
        RegisterBoss(new TheWingedTerrorModule(), [0x46C1u]);
        RegisterBoss(new AnUnendingDutyModule(), [0x4735u]);
        RegisterBoss(new BrainDrainModule(), [0x4737u]);
        RegisterBoss(new ADelicateBalanceModule(), [0x46B8u]);
        RegisterBoss(new MadMudarchModule(), [0x46BDu]);
        RegisterBoss(new APryingEyeModule(), [0x47DCu]);
        RegisterBoss(new FatalAllureModule(), [0x47DFu]);
        RegisterBoss(new ServingDarknessModule(), [0x4772u]);
        RegisterBoss(new FTB0SanguineRecluseModule(), [0x482Eu]);
        RegisterBoss(new FTB1DemonTabletModule(), [0x470Au]);
        RegisterBoss(new FTB2DeadStarsModule(), [0x4786u]);
        RegisterBoss(new FTB3MarbleDragonModule(), [0x3974u]);
        RegisterBoss(new FTB4MagitaurModule(), [0x46E3u]);
    }

    private sealed class CE113ScourgeOfMindModule : EncounterModule
    {
        public CE113ScourgeOfMindModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Dawntrail/Foray/CriticalEngagement/CE113ScourgeOfMind.cs
            // TODO(BMR-CUSTOM): FireIceTrap: untranslated component 'GenericAOEs'
            ActivatePersistentComponent(new SimpleAoeComponent(this, 41170u, HazardShape.Cone, 65f, 0.785f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 41254u, HazardShape.Rect, 20f, 3f, 0f, AoeOriginSource.SourceActor, isChargeRect: true));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 41257u, HazardShape.Rect, 60f, 10f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 41314u, HazardShape.Rect, 60f, 5f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 41256u, HazardShape.Rect, 60f, 5f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.TankBuster, ActionId = 41172u, StatusId = 0u, Severity = 4, HintCode = "tankbuster" },
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 41174u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 41166u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
            ]));
        }
    }

    private sealed class CE101BlackRegimentModule : EncounterModule
    {
        public CE101BlackRegimentModule()
            : base(ArenaBoundsSpec.Rect(new Vector2(450f, 357f), 20f, 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Dawntrail/Foray/CriticalEngagement/CE101BlackRegiment.cs
            // TODO(BMR-CUSTOM): CE101BlackRegiment: custom Raw.Update in 'CE101BlackRegimentStates'
            // TODO(BMR-CUSTOM): ChocoBeak: untranslated component 'GenericAOEs'
            // TODO(BMR-CUSTOM): ChocoSlaughter: untranslated component 'SimpleExaflare'
            ActivatePersistentComponent(new SimpleAoeComponent(this, 41148u, HazardShape.Donut, 30f, 8f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 41147u, HazardShape.Circle, 16f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 41164u, HazardShape.Circle, 8f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 41155u, HazardShape.Cone, 40f, 0.393f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 41156u, HazardShape.Cone, 40f, 0.393f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 41162u, HazardShape.Circle, 4f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
        }
    }

    private sealed class CE107UnbridledModule : EncounterModule
    {
        public CE107UnbridledModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Dawntrail/Foray/CriticalEngagement/CE107Unbridled.cs
            // TODO(BMR-CUSTOM): HoppingMad: custom AddAIHints()
            // TODO(BMR-CUSTOM): ArenaChange: untranslated component 'GenericAOEs'
            ActivatePersistentComponent(new SimpleAoeComponent(this, 42691u, HazardShape.Rect, 60f, 30f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 37804u, HazardShape.Circle, 13f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 37800u, HazardShape.Circle, 6f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 30789u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 30791u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 37815u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
            ]));
        }
    }

    private sealed class CE105CrawlingDeathModule : EncounterModule
    {
        public CE105CrawlingDeathModule()
            : base(ArenaBoundsSpec.Rect(new Vector2(681f, 534f), 21f, 21f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Dawntrail/Foray/CriticalEngagement/CE105CrawlingDeath.cs
            // TODO(BMR-CUSTOM): Crosshatch: custom AddAIHints()
            // TODO(BMR-CUSTOM): ClawingShadow: untranslated component 'GenericAOEs'
            // TODO(BMR-CUSTOM): Clawmarks: untranslated component 'GenericAOEs'
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.TankBuster, ActionId = 41332u, StatusId = 0u, Severity = 4, HintCode = "tankbuster" },
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 41333u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
            ]));
        }
    }

    private sealed class CE108CalamityBoundModule : EncounterModule
    {
        public CE108CalamityBoundModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Dawntrail/Foray/CriticalEngagement/CE108CalamityBound.cs
            // TODO(BMR-CUSTOM): CE108CalamityBound: overrides CalculateModuleAIHints
            // TODO(BMR-CUSTOM): Seals: untranslated component 'GenericTowersOpenWorld'
            // TODO(BMR-CUSTOM): SealAsunder: untranslated component 'CastHints'
            ActivatePersistentComponent(new SimpleAoeComponent(this, 41356u, HazardShape.Circle, 10f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 41357u, HazardShape.Circle, 22f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 41359u, HazardShape.Cone, 60f, 0.524f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 41360u, HazardShape.Cone, 40f, 1.571f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 41358u, HazardShape.Rect, 60f, 4f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 41361u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 41336u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
            ]));
        }
    }

    private sealed class CE106TrialByClawModule : EncounterModule
    {
        public CE106TrialByClawModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Dawntrail/Foray/CriticalEngagement/CE106TrialByClaw.cs
            ActivatePersistentComponent(new SimpleAoeComponent(this, 42731u, HazardShape.Donut, 25f, 19f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 42735u, HazardShape.Donut, 25f, 19f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 41761u, HazardShape.Donut, 25f, 19f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 42730u, HazardShape.Donut, 19f, 13f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 42734u, HazardShape.Donut, 19f, 13f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 41760u, HazardShape.Donut, 19f, 13f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 42729u, HazardShape.Donut, 13f, 7f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 42733u, HazardShape.Donut, 13f, 7f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 41759u, HazardShape.Donut, 13f, 7f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 42728u, HazardShape.Circle, 7f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 42732u, HazardShape.Circle, 7f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 41758u, HazardShape.Circle, 7f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 42767u, HazardShape.Donut, 31f, 5f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 42769u, HazardShape.Donut, 31f, 5f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 42766u, HazardShape.Circle, 22f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 42768u, HazardShape.Circle, 22f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 41763u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
            ]));
        }
    }

    private sealed class CE102FromTimesBygoneModule : EncounterModule
    {
        public CE102FromTimesBygoneModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Dawntrail/Foray/CriticalEngagement/CE102FromTimesBygone.cs
            // TODO(BMR-CUSTOM): LotsCastTB: custom Update()
            // TODO(BMR-CUSTOM): LotsCastSpread: custom Update()
            // TODO(BMR-CUSTOM): MythicMirror: untranslated component 'GenericAOEs'
            // TODO(BMR-CUSTOM): ArcaneOrb: custom AddAIHints()
            ActivatePersistentComponent(new BaitAwayComponent(this, HazardShape.Circle, 6f, 0f, actionId: 41139u, iconId: 0u, tetherId: 0u, isTankBuster: true));
            ActivatePersistentComponent(new SpreadFromCastComponent(this, 41140u, 6f));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 41137u, HazardShape.Cone, 40f, 0.524f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 41141u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 41138u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
            ]));
        }
    }

    private sealed class CE109CompanyOfStoneModule : EncounterModule
    {
        public CE109CompanyOfStoneModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Dawntrail/Foray/CriticalEngagement/CE109CompanyOfStone.cs
            // TODO(BMR-CUSTOM): CE109CompanyOfStone: custom Raw.Update in 'CE109CompanyOfStoneStates'
            // TODO(BMR-CUSTOM): BarefistedDeath: untranslated component 'CastHint'
            // TODO(BMR-CUSTOM): DualfistFlurry: untranslated component 'Exaflare'
            // TODO(BMR-CUSTOM): BlastKnuckles: custom AddAIHints()
            // TODO(BMR-CUSTOM): SpinningSiege: custom AddAIHints()
            // TODO(BMR-CUSTOM): KnuckleCrusher: custom AddAIHints()
            ActivatePersistentComponent(new SimpleAoeComponent(this, 41827u, HazardShape.Circle, 9f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 41819u, HazardShape.Circle, 15f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 41817u, HazardShape.Rect, 60f, 4f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 41818u, HazardShape.Rect, 60f, 4f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 41825u, HazardShape.Rect, 60f, 4f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 41834u, HazardShape.Rect, 60f, 4f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 41820u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
            ]));
        }
    }

    private sealed class CE111SharkAttackModule : EncounterModule
    {
        public CE111SharkAttackModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Dawntrail/Foray/CriticalEngagement/CE111SharkAttack.cs
            // TODO(BMR-CUSTOM): OpenWaterOutside: untranslated component 'OpenWater'
            // TODO(BMR-CUSTOM): OpenWaterInside: untranslated component 'OpenWater'
            // TODO(BMR-CUSTOM): TidalGuillotine: untranslated component 'GenericAOEs'
            ActivatePersistentComponent(new SimpleAoeComponent(this, 43149u, HazardShape.Cone, 50f, 0.524f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 41970u, HazardShape.Cone, 50f, 0.524f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 41689u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
            ]));
        }
    }

    private sealed class CE114OnTheHuntModule : EncounterModule
    {
        public CE114OnTheHuntModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 26f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Dawntrail/Foray/CriticalEngagement/CE114OnTheHunt.cs
            // TODO(BMR-CUSTOM): BrightPulse: untranslated component 'GenericAOEs'
            // TODO(BMR-CUSTOM): AetherialRay: untranslated component 'GenericAOEs'
            ActivatePersistentComponent(new SimpleAoeComponent(this, 41407u, HazardShape.Circle, 12f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 41410u, HazardShape.Circle, 10f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 41411u, HazardShape.Cone, 60f, 0.785f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 41412u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
            ]));
        }
    }

    private sealed class CE103WithExtremePrejudiceModule : EncounterModule
    {
        public CE103WithExtremePrejudiceModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Dawntrail/Foray/CriticalEngagement/CE103WithExtremePrejudice.cs
            // TODO(BMR-CUSTOM): CE103WithExtremePrejudice: overrides CalculateModuleAIHints
            // TODO(BMR-CUSTOM): RockSlideStoneSwell: untranslated component 'GenericAOEs'
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 41425u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
            ]));
        }
    }

    private sealed class CE104NoiseComplaintModule : EncounterModule
    {
        public CE104NoiseComplaintModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 23f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Dawntrail/Foray/CriticalEngagement/CE104NoiseComplaint.cs
            // TODO(BMR-CUSTOM): RushingRumbleRampage: custom AddAIHints()
            // TODO(BMR-CUSTOM): LightningCrossingMammothBoltEpicenterShock: untranslated component 'GenericAOEs'
            ActivatePersistentComponent(new SimpleAoeComponent(this, 43262u, HazardShape.Cone, 60f, 1.047f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 41180u, HazardShape.Cone, 60f, 1.047f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 41188u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
                new CombatHintRule { Kind = CombatHintKind.TankBuster, ActionId = 41189u, StatusId = 0u, Severity = 4, HintCode = "tankbuster" },
            ]));
        }
    }

    private sealed class CE115CursedConcernModule : EncounterModule
    {
        public CE115CursedConcernModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 25f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Dawntrail/Foray/CriticalEngagement/CE115CursedConcern.cs
            // TODO(BMR-CUSTOM): WhatreYouBuying: custom AddAIHints()
            // TODO(BMR-CUSTOM): WhatreYouBuying: InteractWithTarget
            // TODO(BMR-CUSTOM): BuyersRemorseForcedMarch: custom AddAIHints()
            // TODO(BMR-CUSTOM): BuyersRemorseECFreeze: custom overrides on 'StayMove'
            // TODO(BMR-CUSTOM): CostOfLiving: custom AddAIHints()
            ActivatePersistentComponent(new StayMoveComponent(this, pyreticStatusId: 4342u));
            ActivatePersistentComponent(new KnockbackComponent(this, 41522u, 30f, isRadial: true, ignoreImmunity: false, isDrawIn: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 43372u, HazardShape.Cone, 40f, 0.524f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 41527u, HazardShape.Circle, 12f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 41528u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
            ]));
        }
    }

    private sealed class CE112EternalWatchModule : EncounterModule
    {
        public CE112EternalWatchModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Dawntrail/Foray/CriticalEngagement/CE112EternalWatch.cs
            // TODO(BMR-CUSTOM): WindStoneLightSurge: untranslated component 'GenericAOEs'
            ActivatePersistentComponent(new SimpleAoeComponent(this, 41287u, HazardShape.Circle, 5f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 41289u, HazardShape.Circle, 5f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 41297u, HazardShape.Rect, 60f, 2.5f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 41284u, HazardShape.Circle, 26f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 41292u, HazardShape.Circle, 5f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 41293u, HazardShape.Circle, 5f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.TankBuster, ActionId = 41301u, StatusId = 0u, Severity = 4, HintCode = "tankbuster" },
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 41279u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
            ]));
        }
    }

    private sealed class CE110FlameOfDuskModule : EncounterModule
    {
        public CE110FlameOfDuskModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Dawntrail/Foray/CriticalEngagement/CE110FlameOfDusk.cs
            // TODO(BMR-CUSTOM): MoltAOEs: untranslated component 'GenericAOEs'
            // TODO(BMR-CUSTOM): MoltKB: custom AddAIHints()
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 41381u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
                new CombatHintRule { Kind = CombatHintKind.TankBuster, ActionId = 41380u, StatusId = 0u, Severity = 4, HintCode = "tankbuster" },
            ]));
        }
    }

    private sealed class RoughWatersModule : EncounterModule
    {
        public RoughWatersModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Dawntrail/Foray/FATE/RoughWaters.cs
            // TODO(BMR-CUSTOM): TwinTentacle: untranslated component 'GenericAOEs'
            ActivatePersistentComponent(new SimpleAoeComponent(this, 41784u, HazardShape.Circle, 6f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 41786u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
            ]));
        }
    }

    private sealed class GoldenGuardianModule : EncounterModule
    {
        public GoldenGuardianModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Dawntrail/Foray/FATE/GoldenGuardian.cs
            // TODO(BMR-CUSTOM): ErosiveEye: untranslated component 'GenericGaze'
            ActivatePersistentComponent(new SimpleAoeComponent(this, 41805u, HazardShape.Circle, 5f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 41790u, HazardShape.Rect, 45f, 2.5f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 41803u, HazardShape.Cone, 60f, 0.524f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 41809u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
            ]));
        }
    }

    private sealed class KingOfTheCrescentModule : EncounterModule
    {
        public KingOfTheCrescentModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Dawntrail/Foray/FATE/KingOfTheCrescent.cs
            // TODO(BMR-CUSTOM): Airburst: untranslated component 'GenericAOEs'
            ActivatePersistentComponent(new SimpleAoeComponent(this, 41387u, HazardShape.Circle, 25f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 41388u, HazardShape.Cone, 40f, 0.785f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 41390u, HazardShape.Circle, 11f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 41391u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
            ]));
        }
    }

    private sealed class TheWingedTerrorModule : EncounterModule
    {
        public TheWingedTerrorModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Dawntrail/Foray/FATE/TheWingedTerror.cs
            ActivatePersistentComponent(new SimpleAoeComponent(this, 41273u, HazardShape.Circle, 7f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 41274u, HazardShape.Rect, 40f, 5f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
        }
    }

    private sealed class AnUnendingDutyModule : EncounterModule
    {
        public AnUnendingDutyModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Dawntrail/Foray/FATE/AnUnendingDuty.cs
            ActivatePersistentComponent(new SimpleAoeComponent(this, 41976u, HazardShape.Donut, 30f, 10f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 41981u, HazardShape.Donut, 30f, 10f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 41978u, HazardShape.Cone, 70f, 0.393f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 41982u, HazardShape.Cone, 70f, 0.393f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 41974u, HazardShape.Circle, 10f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 41980u, HazardShape.Circle, 10f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 41988u, HazardShape.Circle, 6f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 41972u, HazardShape.Cone, 40f, 0.524f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 41992u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
            ]));
        }
    }

    private sealed class BrainDrainModule : EncounterModule
    {
        public BrainDrainModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Dawntrail/Foray/FATE/BrainDrain.cs
            ActivatePersistentComponent(new Gaze(this, 42003u, invertLookAt: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 42004u, HazardShape.Cone, 40f, 1.571f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 42018u, HazardShape.Circle, 4f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 42007u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
            ]));
        }
    }

    private sealed class ADelicateBalanceModule : EncounterModule
    {
        public ADelicateBalanceModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Dawntrail/Foray/FATE/ADelicateBalance.cs
            // TODO(BMR-CUSTOM): ADelicateBalance: overrides CalculateModuleAIHints
            ActivatePersistentComponent(new SimpleAoeComponent(this, 42160u, HazardShape.Cone, 10f, 1.047f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 30344u, HazardShape.Donut, 40f, 5f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 30346u, HazardShape.Circle, 8f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 30341u, HazardShape.Rect, 25f, 3f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 30340u, HazardShape.Circle, 10f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 30351u, HazardShape.Cone, 60f, 0.785f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 30353u, HazardShape.Cone, 60f, 0.785f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
        }
    }

    private sealed class MadMudarchModule : EncounterModule
    {
        public MadMudarchModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Dawntrail/Foray/FATE/SwornToSoil.cs
            // TODO(BMR-CUSTOM): Rupture: untranslated component 'GenericAOEs'
            ActivatePersistentComponent(new SimpleAoeComponent(this, 29810u, HazardShape.Rect, 60f, 3f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 29825u, HazardShape.Cone, 40f, 0.524f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 29807u, HazardShape.Circle, 6f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 29827u, HazardShape.Donut, 20f, 10f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 29826u, HazardShape.Circle, 8f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
        }
    }

    private sealed class APryingEyeModule : EncounterModule
    {
        public APryingEyeModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Dawntrail/Foray/FATE/APryingEye.cs
            // TODO(BMR-CUSTOM): SearchMarkOfDeath: custom AddAIHints()
            ActivatePersistentComponent(new Gaze(this, 43043u, invertLookAt: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 43045u, HazardShape.Circle, 6f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 43268u, HazardShape.Rect, 60f, 4f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 43044u, HazardShape.Rect, 60f, 4f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
        }
    }

    private sealed class FatalAllureModule : EncounterModule
    {
        public FatalAllureModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Dawntrail/Foray/FATE/FatalAllure.cs
            // TODO(BMR-CUSTOM): FatalAllure: overrides CalculateModuleAIHints
            // TODO(BMR-CUSTOM): DarkMistVoidFireIII: custom Update()
            ActivatePersistentComponent(new SimpleAoeComponent(this, 43049u, HazardShape.Circle, 10f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 43269u, HazardShape.Circle, 20f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 43046u, HazardShape.Cone, 30f, 1.047f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
        }
    }

    private sealed class ServingDarknessModule : EncounterModule
    {
        public ServingDarknessModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Dawntrail/Foray/FATE/ServingDarkness.cs
            // TODO(BMR-CUSTOM): MenaceCharge: untranslated component 'GenericAOEs'
            // TODO(BMR-CUSTOM): SweepingMenacingCharge: custom AddAIHints()
            ActivatePersistentComponent(new SimpleAoeComponent(this, 42183u, HazardShape.Circle, 10f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 42178u, HazardShape.Rect, 20f, 4f, 0f, AoeOriginSource.SourceActor, isChargeRect: true));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 42179u, HazardShape.Rect, 20f, 4f, 0f, AoeOriginSource.SourceActor, isChargeRect: true));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 42177u, HazardShape.Cone, 60f, 1.134f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 42181u, HazardShape.Cone, 60f, 1.134f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 42175u, HazardShape.Circle, 20f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 42185u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
            ]));
        }
    }

    private sealed class FTB0SanguineRecluseModule : EncounterModule
    {
        public FTB0SanguineRecluseModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Dawntrail/Foray/ForkedTowerBlood/FTB0SanguineRecluse.cs
            // TODO(BMR-CUSTOM): Cryptcall: untranslated component 'GenericAOEs'
            ActivatePersistentComponent(new SimpleAoeComponent(this, 43264u, HazardShape.Circle, 20f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 43263u, HazardShape.Donut, 40f, 8f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Cleanse, ActionId = 0u, StatusId = 3364u, Severity = 4, HintCode = "cleanse" },
            ]));
        }
    }

    private sealed class FTB1DemonTabletModule : EncounterModule
    {
        public FTB1DemonTabletModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(700f, 379f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Dawntrail/Foray/ForkedTowerBlood/FTB1DemonTablet/FTB1DemonTablet.cs
            // TODO(BMR-CUSTOM): FTB1DemonTablet: dynamic Arena.Bounds changes
            // TODO(BMR-CUSTOM): FTB1DemonTablet: non-trivial state machine 'FTB1DemonTabletStates'
            // TODO(BMR-CUSTOM): ArenaChanges: custom OnMapEffect()
            // TODO(BMR-CUSTOM): LandingKnockback: custom AddAIHints()
            // TODO(BMR-CUSTOM): LacunateStream: untranslated component 'GenericAOEs'
            // TODO(BMR-CUSTOM): PortentousCometeorBait: custom AddAIHints()
            // TODO(BMR-CUSTOM): PortentousCometKnockback: untranslated component 'GenericKnockback'
            // TODO(BMR-CUSTOM): PortentousComet: untranslated component 'GenericStackSpread'
            // TODO(BMR-CUSTOM): GravityTowers: untranslated component 'GenericTowersOpenWorld'
            // TODO(BMR-CUSTOM): EraseGravity: custom AddAIHints()
            ActivatePersistentComponent(new SimpleAoeComponent(this, 41812u, HazardShape.Rect, 6f, 15f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 43293u, HazardShape.Rect, 15f, 15f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new KnockbackComponent(this, 43794u, 25f, isRadial: false, ignoreImmunity: false, isDrawIn: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 41717u, HazardShape.Rect, 30f, 15f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new BaitAwayComponent(this, HazardShape.Circle, 5f, 0f, actionId: 41736u, iconId: 0u, tetherId: 0u, isTankBuster: true));
            ActivatePersistentComponent(new TowerComponent(this, 41720u, defaultRadiusYalms: 4f, defaultMinSoakers: 4, defaultMaxSoakers: 8));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 41732u, HazardShape.Rect, 33f, 1.5f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 41733u, HazardShape.Rect, 33f, 1.5f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 41731u, HazardShape.Cone, 37f, 0.785f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 41702u, HazardShape.Circle, 43f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 41741u, HazardShape.Rect, 36f, 15f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new AddsPriorityComponent(this, [0x470Cu, 0x470Bu], priority: 10));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 41709u, HazardShape.Circle, 18f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 41734u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
                new CombatHintRule { Kind = CombatHintKind.Dispel, ActionId = 0u, StatusId = 4355u, Severity = 3, HintCode = "dispel" },
            ]));
        }
    }

    private sealed class FTB2DeadStarsModule : EncounterModule
    {
        public FTB2DeadStarsModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Dawntrail/Foray/ForkedTowerBlood/FTB2DeadStars/FTB2DeadStars.cs
            // TODO(BMR-CUSTOM): FTB2DeadStars: non-trivial state machine 'FTB2DeadStarsStates'
            // TODO(BMR-CUSTOM): FTB2DeadStars: custom Raw.Update in 'FTB2DeadStarsStates'
            // TODO(BMR-CUSTOM): DecisiveBattleStatus: custom AddAIHints()
            // TODO(BMR-CUSTOM): DecisiveBattleAOEs: untranslated component 'GenericAOEs'
            // TODO(BMR-CUSTOM): ArenaChange: untranslated component 'GenericAOEs'
            // TODO(BMR-CUSTOM): PrimordialChaos: untranslated component 'GenericAOEs'
            // TODO(BMR-CUSTOM): Firestrike1: untranslated component 'Firestrike'
            // TODO(BMR-CUSTOM): Firestrike2: untranslated component 'Firestrike'
            // TODO(BMR-CUSTOM): SnowBoulderKnockback: custom AddAIHints()
            // TODO(BMR-CUSTOM): Snowboulder: custom AddAIHints()
            // TODO(BMR-CUSTOM): ChillingCollision: custom AddAIHints()
            // TODO(BMR-CUSTOM): SelfDestruct: untranslated component 'CastHints'
            // TODO(BMR-CUSTOM): PhaseChange: custom 'BossComponent' subclass
            // TODO(BMR-CUSTOM): ElementalImpact: untranslated component 'GenericTowersOpenWorld'
            // TODO(BMR-CUSTOM): FireSpread: custom Update()
            // TODO(BMR-CUSTOM): FireSpread: custom AddAIHints()
            // TODO(BMR-CUSTOM): SixHandedFistfightArenaChange: custom overrides on 'SimpleAOEs'
            // TODO(BMR-CUSTOM): CollateralDamage: untranslated component 'GenericStackSpread'
            ActivatePersistentComponent(new BaitAwayComponent(this, HazardShape.Cone, 70f, 0.785f, actionId: 42498u, iconId: 0u, tetherId: 0u, isTankBuster: true));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 42551u, HazardShape.Circle, 6f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 42550u, HazardShape.Circle, 6f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 42549u, HazardShape.Circle, 6f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 42431u, HazardShape.Cone, 60f, 1.047f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 42430u, HazardShape.Cone, 60f, 1.047f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 42429u, HazardShape.Cone, 60f, 1.047f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new TetherComponent(this, 58u, TetherMechanicKind.StretchTether, distanceYalms: 8f));
            ActivatePersistentComponent(new StackWithIconComponent(this, 100u, 42450u, 8f, durationSec: 7.8f));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 42442u, HazardShape.Circle, 8f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new LineStackComponent(this, 0u, 42445u, lengthYalms: 40f, halfWidthYalms: 4f, durationSec: 5f, castActionId: 42444u));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 42472u, HazardShape.Circle, 12f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 42479u, HazardShape.Cone, 40f, 0.524f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 42478u, HazardShape.Cone, 40f, 0.524f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 42480u, HazardShape.Cone, 40f, 0.524f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 42457u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 42469u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 42493u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
            ]));
        }
    }

    private sealed class FTB3MarbleDragonModule : EncounterModule
    {
        public FTB3MarbleDragonModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Dawntrail/Foray/ForkedTowerBlood/FTB3MarbleDragon/FTB3MarbleDragon.cs
            // TODO(BMR-CUSTOM): FTB3MarbleDragon: non-trivial state machine 'FTB3MarbleDragonStates'
            // TODO(BMR-CUSTOM): ArenaChange: untranslated component 'GenericAOEs'
            // TODO(BMR-CUSTOM): DraconiformMotionBait: custom AddAIHints()
            // TODO(BMR-CUSTOM): ImitationBlizzard: custom Update()
            // TODO(BMR-CUSTOM): ImitationBlizzard: custom AddAIHints()
            // TODO(BMR-CUSTOM): ImitationRain: untranslated component 'RaidwideInstant'
            // TODO(BMR-CUSTOM): FrigidTwister: custom AddAIHints()
            // TODO(BMR-CUSTOM): FrigidTwister: TemporaryObstacles
            // TODO(BMR-CUSTOM): ImitationBlizzardTowers: untranslated component 'GenericTowersOpenWorld'
            // TODO(BMR-CUSTOM): IceSprite: custom AddAIHints()
            // TODO(BMR-CUSTOM): DamageUp: untranslated component 'CastHint'
            // TODO(BMR-CUSTOM): BallOfIce: untranslated component 'GenericAOEs'
            ActivatePersistentComponent(new SimpleAoeComponent(this, 30694u, HazardShape.Cone, 60f, 0.785f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 30693u, HazardShape.Cone, 60f, 0.785f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 30180u, HazardShape.Circle, 8f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new AddsPriorityComponent(this, [0x398Au], priority: 10));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 37819u, HazardShape.Rect, 60f, 10f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new AddsPriorityComponent(this, [0x39C2u], priority: 10));
            ActivatePersistentComponent(new AddsPriorityComponent(this, [0x39D9u], priority: 10));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 30705u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
                new CombatHintRule { Kind = CombatHintKind.TankBuster, ActionId = 30704u, StatusId = 0u, Severity = 4, HintCode = "tankbuster" },
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 30419u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
                new CombatHintRule { Kind = CombatHintKind.Dispel, ActionId = 0u, StatusId = 2198u, Severity = 3, HintCode = "dispel" },
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 30616u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 30695u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
            ]));
        }
    }

    private sealed class FTB4MagitaurModule : EncounterModule
    {
        public FTB4MagitaurModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(700f, -674f), 31.5f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Dawntrail/Foray/ForkedTowerBlood/FTB4Magitaur/FTB4Magitaur.cs
            // TODO(BMR-CUSTOM): FTB4Magitaur: dynamic Arena.Bounds changes
            // TODO(BMR-CUSTOM): FTB4Magitaur: non-trivial state machine 'FTB4MagitaurStates'
            // TODO(BMR-CUSTOM): Unseal: custom Update()
            // TODO(BMR-CUSTOM): Unseal: custom AddAIHints()
            // TODO(BMR-CUSTOM): AssassinsDagger: untranslated component 'GenericAOEs'
            // TODO(BMR-CUSTOM): ForkedFury: custom Update()
            // TODO(BMR-CUSTOM): ForkedFury: custom AddAIHints()
            // TODO(BMR-CUSTOM): ArcaneReaction: custom Update()
            // TODO(BMR-CUSTOM): ArcaneRecoil: custom Update()
            // TODO(BMR-CUSTOM): ArcaneRecoil: custom AddAIHints()
            // TODO(BMR-CUSTOM): AuraBurstHoly: custom AddAIHints()
            // TODO(BMR-CUSTOM): CriticalAxeLanceBlow: untranslated component 'GenericAOEs'
            // TODO(BMR-CUSTOM): SagesStaff: custom Update()
            // TODO(BMR-CUSTOM): RuneAxeAOEs: untranslated component 'GenericAOEs'
            // TODO(BMR-CUSTOM): RuneAxeSmallSpreadAOEs: untranslated component 'GenericAOEs'
            // TODO(BMR-CUSTOM): RuneAxeStatus: custom 'BossComponent' subclass
            // TODO(BMR-CUSTOM): HolyIVHints: untranslated component 'GenericAOEs'
            // TODO(BMR-CUSTOM): HolyIV: untranslated component 'GenericStackSpread'
            // TODO(BMR-CUSTOM): HolyLance: untranslated component 'GenericAOEs'
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 39911u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 41562u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 41563u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
            ]));
        }
    }
}

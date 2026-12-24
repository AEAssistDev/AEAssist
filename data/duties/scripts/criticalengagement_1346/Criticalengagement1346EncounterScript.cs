using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Mechanics;

namespace AEAssist4.DutyScripts.Criticalengagement1346;

/// <summary>
/// Generated from BossModReborn CFC 1093 for duty 'criticalengagement_1346' (Territory 1346).
/// </summary>
public sealed class Criticalengagement1346EncounterScript : MultiBossEncounterScript
{
    public const string Key = "criticalengagement_1346";
    public const uint MapTerritoryId = 1346u;

    public override string DutyKey => Key;
    public override uint TerritoryId => MapTerritoryId;

    public Criticalengagement1346EncounterScript()
    {
        RegisterBoss(new CE212ManyMouthstoFeedModule(), [0x4BCAu]);
        RegisterBoss(new CE207DoubleTroubleModule(), [0x4BB8u]);
        RegisterBoss(new CE213QuarriedAwayModule(), [0x4BBEu]);
        RegisterBoss(new CE209ForbiddenFoliosModule(), [0x4BD3u]);
        RegisterBoss(new CE205CursedResurgenceModule(), [0x4C46u]);
        RegisterBoss(new CE210ImbalancedDietModule(), [0x4C4Bu]);
        RegisterBoss(new CE215WebofTerrorModule(), [0x4DFAu]);
        RegisterBoss(new CE201ABeastUnleashedModule(), [0x4C4Fu]);
        RegisterBoss(new CE206DarkArtistryModule(), [0x4BC1u]);
        RegisterBoss(new CE208FamiliarTacticsModule(), [0x4BD9u]);
        RegisterBoss(new CE204AppallingBehaviorModule(), [0x4D8Fu]);
        RegisterBoss(new CE214TinyTerrorModule(), [0x4C6Du]);
        RegisterBoss(new CE211LostontheWindModule(), [0x4BE1u]);
        RegisterBoss(new CE203AheadoftheCompetitionModule(), [0x4BC5u]);
        RegisterBoss(new CE202AcceptNoImitatorsModule(), [0x4C77u]);
        RegisterBoss(new FTMN1TwoHeadedAevisModule(), [0x4C12u]);
        RegisterBoss(new FTMN3NecrophobiaModule(), [0x4BE5u]);
        RegisterBoss(new FTMN4IndexModule(), [0x4B5Fu]);
        RegisterBoss(new FTMN2SwordDancerModule(), [0x4D76u]);
        RegisterBoss(new DaylightPotteryModule(), [0x4D8Bu]);
        RegisterBoss(new InAPotOfBotherModule(), [0x4D8Eu]);
        RegisterBoss(new RagingThrallModule(), [0x4C26u]);
        RegisterBoss(new EyeToEyeModule(), [0x4BA7u]);
        RegisterBoss(new RegnantChimeraModule(), [0x4C7Du]);
        RegisterBoss(new WavedAwayModule(), [0x4B1Fu]);
        RegisterBoss(new AllureOfTheOccultModule(), [0x4D56u]);
        RegisterBoss(new InconstantGardenerModule(), [0x4C41u]);
        RegisterBoss(new TerritorialDisputeModule(), [0x4D5Eu]);
        RegisterBoss(new ARottenAffairModule(), [0x4D61u]);
        RegisterBoss(new GaleForceEncounterModule(), [0x4BECu]);
        RegisterBoss(new DemiMedusaModule(), [0x4C6Au]);
        RegisterBoss(new ThunderregnumModule(), [0x4D63u]);
    }

    private sealed class CE212ManyMouthstoFeedModule : EncounterModule
    {
        public CE212ManyMouthstoFeedModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(-870f, -560f), 25f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Dawntrail/Foray/CriticalEngagement/CE212ManyMouthstoFeed.cs
            // TODO(BMR-CUSTOM): VenomGrow: custom AddAIHints()
            // TODO(BMR-CUSTOM): Venom: custom overrides on 'SimpleAOEs'
            ActivatePersistentComponent(new SimpleAoeComponent(this, 50548u, HazardShape.Cone, 30f, 0.785f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 50547u, HazardShape.Cone, 30f, 0.785f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 50549u, HazardShape.Cone, 30f, 0.785f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 47228u, HazardShape.Cone, 30f, 0.785f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 47230u, HazardShape.Circle, 5f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 47223u, HazardShape.Circle, 10f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 47216u, HazardShape.Circle, 2f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 49729u, HazardShape.Cone, 26f, 1.571f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 47221u, HazardShape.Cone, 26f, 1.571f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 47220u, HazardShape.Rect, 52f, 5f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 47231u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
            ]));
        }
    }

    private sealed class CE207DoubleTroubleModule : EncounterModule
    {
        public CE207DoubleTroubleModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(-215f, -65f), 22f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Dawntrail/Foray/CriticalEngagement/CE207DoubleTrouble.cs
            // TODO(BMR-CUSTOM): CE207DoubleTrouble: dynamic Arena.Bounds changes
            // TODO(BMR-CUSTOM): DualCut: untranslated component 'GenericAOEs'
            ActivatePersistentComponent(new SimpleAoeComponent(this, 47076u, HazardShape.Circle, 10f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 47077u, HazardShape.Cross, 60f, 2f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 49052u, HazardShape.Rect, 20f, 5f, 0f, AoeOriginSource.SourceActor, isChargeRect: true));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 49053u, HazardShape.Rect, 20f, 5f, 0f, AoeOriginSource.SourceActor, isChargeRect: true));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 47070u, HazardShape.Circle, 6f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 47072u, HazardShape.Circle, 6f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 47078u, HazardShape.Circle, 6f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 47079u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
            ]));
        }
    }

    private sealed class CE213QuarriedAwayModule : EncounterModule
    {
        public CE213QuarriedAwayModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(-519f, -641f), 24.5f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Dawntrail/Foray/CriticalEngagement/CE213QuarriedAway.cs
            // TODO(BMR-CUSTOM): CE213QuarriedAway: dynamic Arena.Bounds changes
            // TODO(BMR-CUSTOM): RightLeftCombination: untranslated component 'GenericAOEs'
            // TODO(BMR-CUSTOM): Acclaim: custom Update()
            ActivatePersistentComponent(new SimpleAoeComponent(this, 47164u, HazardShape.Cone, 40f, 0.524f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 47165u, HazardShape.Circle, 5f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 47163u, HazardShape.Rect, 50f, 5f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 47170u, HazardShape.Rect, 50f, 5f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 47757u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 47171u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
            ]));
        }
    }

    private sealed class CE209ForbiddenFoliosModule : EncounterModule
    {
        public CE209ForbiddenFoliosModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(659f, 659f), 24.5f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Dawntrail/Foray/CriticalEngagement/CE209ForbiddenFolios.cs
            // TODO(BMR-CUSTOM): CE209ForbiddenFolios: dynamic Arena.Bounds changes
            // TODO(BMR-CUSTOM): Invincibility: untranslated component 'InvincibleStatus'
            // TODO(BMR-CUSTOM): CoverToCover: untranslated component 'GenericAOEs'
            // TODO(BMR-CUSTOM): KnowledgeLevel: untranslated component 'GenericAOEs'
            ActivatePersistentComponent(new SimpleAoeComponent(this, 47301u, HazardShape.Circle, 15f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 47306u, HazardShape.Rect, 50f, 3f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 47305u, HazardShape.Cross, 25f, 5f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 47325u, HazardShape.Cone, 60f, 0.393f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 47324u, HazardShape.Rect, 50f, 2.5f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new TowerComponent(this, 47322u, defaultRadiusYalms: 3f, defaultMinSoakers: 3, defaultMaxSoakers: 5));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 49492u, HazardShape.Circle, 9f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 47307u, HazardShape.Circle, 4f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 47328u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 47296u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
            ]));
        }
    }

    private sealed class CE205CursedResurgenceModule : EncounterModule
    {
        public CE205CursedResurgenceModule()
            : base(ArenaBoundsSpec.Rect(new Vector2(-688f, 150f), 20f, 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Dawntrail/Foray/CriticalEngagement/CE205CursedResurgence.cs
            // TODO(BMR-CUSTOM): CE205CursedResurgence: overrides CalculateModuleAIHints
            // TODO(BMR-CUSTOM): BreathInThrees: custom AddAIHints()
            // TODO(BMR-CUSTOM): NecrohazeMiddle: custom overrides on 'SimpleAOEs'
            // TODO(BMR-CUSTOM): AetherialWard: custom AddAIHints()
            // TODO(BMR-CUSTOM): Necrohaze: untranslated component 'GenericAOEs'
            // TODO(BMR-CUSTOM): Catching: untranslated component 'GenericAOEs'
            ActivatePersistentComponent(new SimpleAoeComponent(this, 48270u, HazardShape.Cone, 60f, 1.047f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 48248u, HazardShape.Cone, 60f, 1.047f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 50484u, HazardShape.Circle, 5f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 48265u, HazardShape.Rect, 40f, 5f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 48262u, HazardShape.Circle, 8f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 48260u, HazardShape.Cone, 60f, 2.356f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 48277u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
            ]));
        }
    }

    private sealed class CE210ImbalancedDietModule : EncounterModule
    {
        public CE210ImbalancedDietModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 24f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Dawntrail/Foray/CriticalEngagement/CE210ImbalancedDiet.cs
            // TODO(BMR-CUSTOM): SpinningInhale: custom AddAIHints()
            ActivatePersistentComponent(new SimpleAoeComponent(this, 50425u, HazardShape.Circle, 11f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 48116u, HazardShape.Rect, 40f, 25f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 50424u, HazardShape.Rect, 40f, 25f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 50422u, HazardShape.Cone, 12f, 1.047f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 50467u, HazardShape.Cone, 12f, 1.047f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 48109u, HazardShape.Rect, 50f, 3f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 48111u, HazardShape.Rect, 50f, 3f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 48112u, HazardShape.Cone, 60f, 0.262f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 48110u, HazardShape.Cone, 60f, 0.262f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 50469u, HazardShape.Cone, 8f, 1.047f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 48104u, HazardShape.Cone, 60f, 0.262f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 50426u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 48100u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
            ]));
        }
    }

    private sealed class CE215WebofTerrorModule : EncounterModule
    {
        public CE215WebofTerrorModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(170f, -136f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Dawntrail/Foray/CriticalEngagement/CE215WebofTerror.cs
            // TODO(BMR-CUSTOM): BedrockUplift: custom AddAIHints()
            // TODO(BMR-CUSTOM): ConformityAdds: custom Update()
            // TODO(BMR-CUSTOM): ArachnidFunnel: untranslated component 'GenericAOEs'
            ActivatePersistentComponent(new SimpleAoeComponent(this, 50376u, HazardShape.Cone, 50f, 0.393f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new AddsPriorityComponent(this, [0x4DFBu], priority: 10));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 50375u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 50366u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
            ]));
        }
    }

    private sealed class CE201ABeastUnleashedModule : EncounterModule
    {
        public CE201ABeastUnleashedModule()
            : base(ArenaBoundsSpec.Rect(new Vector2(238f, 352f), 20f, 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Dawntrail/Foray/CriticalEngagement/CE201ABeastUnleashed.cs
            // TODO(BMR-CUSTOM): SpinebreakingStampede: custom AddAIHints()
            // TODO(BMR-CUSTOM): TailToClaw: untranslated component 'GenericAOEs'
            // TODO(BMR-CUSTOM): RubyReflection: untranslated component 'GenericAOEs'
            // TODO(BMR-CUSTOM): TopazRay: custom overrides on 'SimpleAOEGroups'
            ActivatePersistentComponent(new SimpleAoeComponent(this, 48281u, HazardShape.Circle, 4f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 48282u, HazardShape.Circle, 4f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 48284u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 48298u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
            ]));
        }
    }

    private sealed class CE206DarkArtistryModule : EncounterModule
    {
        public CE206DarkArtistryModule()
            : base(ArenaBoundsSpec.Rect(new Vector2(224f, -860f), 20f, 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Dawntrail/Foray/CriticalEngagement/CE206DarkArtistry.cs
            // TODO(BMR-CUSTOM): LongDeadPirate: custom overrides on 'SimpleAOEs'
            // TODO(BMR-CUSTOM): LongDeadExplorer: custom overrides on 'SimpleAOEs'
            ActivatePersistentComponent(new SimpleAoeComponent(this, 47180u, HazardShape.Rect, 70f, 6f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 47176u, HazardShape.Cross, 80f, 3.5f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 47175u, HazardShape.Circle, 8f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 47181u, HazardShape.Rect, 50f, 25f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 47182u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
            ]));
        }
    }

    private sealed class CE208FamiliarTacticsModule : EncounterModule
    {
        public CE208FamiliarTacticsModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(-390f, 700f), 29.5f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Dawntrail/Foray/CriticalEngagement/CE208FamiliarTactics.cs
            // TODO(BMR-CUSTOM): CE208FamiliarTactics: dynamic Arena.Bounds changes
            // TODO(BMR-CUSTOM): UnbowedSpirit: custom Update()
            ActivatePersistentComponent(new SimpleAoeComponent(this, 47540u, HazardShape.Rect, 70f, 3f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 47537u, HazardShape.Circle, 12f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 47534u, HazardShape.Circle, 12f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 47538u, HazardShape.Cross, 60f, 5f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 47543u, HazardShape.Circle, 25f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 47535u, HazardShape.Cross, 60f, 4f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 47541u, HazardShape.Cone, 40f, 1.047f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 47544u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
            ]));
        }
    }

    private sealed class CE204AppallingBehaviorModule : EncounterModule
    {
        public CE204AppallingBehaviorModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Dawntrail/Foray/CriticalEngagement/CE204AppallingBehavior.cs
            // TODO(BMR-CUSTOM): Roulette: untranslated component 'GenericAOEs'
            // TODO(BMR-CUSTOM): EsotericInstruction: custom AddAIHints()
            ActivatePersistentComponent(new SimpleAoeComponent(this, 49794u, HazardShape.Circle, 8f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 49792u, HazardShape.Cone, 40f, 1.571f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 49797u, HazardShape.Circle, 6f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 50493u, HazardShape.Circle, 15f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 50491u, HazardShape.Cone, 50f, 0.873f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 50450u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
            ]));
        }
    }

    private sealed class CE214TinyTerrorModule : EncounterModule
    {
        public CE214TinyTerrorModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(152f, 716f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Dawntrail/Foray/CriticalEngagement/CE214TinyTerror.cs
            // TODO(BMR-CUSTOM): SphereGrowable: custom AddAIHints()
            // TODO(BMR-CUSTOM): FlareHolyMerge: custom AddAIHints()
            // TODO(BMR-CUSTOM): Comet: custom Update()
            // TODO(BMR-CUSTOM): Comet: custom AddAIHints()
            // TODO(BMR-CUSTOM): DiminutiveDualcast: untranslated component 'GenericAOEs'
            // TODO(BMR-CUSTOM): TinyQuake: untranslated component 'GenericAOEs'
            ActivatePersistentComponent(new SimpleAoeComponent(this, 48321u, HazardShape.Circle, 6f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 48329u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
            ]));
        }
    }

    private sealed class CE211LostontheWindModule : EncounterModule
    {
        public CE211LostontheWindModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 24f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Dawntrail/Foray/CriticalEngagement/CE211LostontheWind.cs
            // TODO(BMR-CUSTOM): TendronRipper: custom AddAIHints()
            // TODO(BMR-CUSTOM): Buffet: custom AddAIHints()
            // TODO(BMR-CUSTOM): BitingWind: custom Update()
            // TODO(BMR-CUSTOM): BitingWind: custom AddAIHints()
            // TODO(BMR-CUSTOM): BitingWind: TemporaryObstacles
            ActivatePersistentComponent(new SimpleAoeComponent(this, 47445u, HazardShape.Cone, 60f, 0.524f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 47448u, HazardShape.Circle, 15f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 47443u, HazardShape.Circle, 13f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 47449u, HazardShape.Donut, 60f, 5f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 47441u, HazardShape.Cone, 60f, 1.571f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 47436u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
            ]));
        }
    }

    private sealed class CE203AheadoftheCompetitionModule : EncounterModule
    {
        public CE203AheadoftheCompetitionModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(-82f, 485f), 19.5f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Dawntrail/Foray/CriticalEngagement/CE203AheadoftheCompetition.cs
            // TODO(BMR-CUSTOM): CE203AheadoftheCompetition: dynamic Arena.Bounds changes
            // TODO(BMR-CUSTOM): ManyHeadedBreath: untranslated component 'GenericAOEs'
            // TODO(BMR-CUSTOM): Dissipate: custom overrides on 'Voidzone'
            // TODO(BMR-CUSTOM): Shock: untranslated component 'GenericAOEs'
            ActivatePersistentComponent(new VoidzoneComponent(this, 8.5f, entityDataId: 2015175u, dropActionId: 0u));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 47192u, HazardShape.Cone, 40f, 0.175f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new Gaze(this, 47191u, invertLookAt: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 47190u, HazardShape.Rect, 70f, 2f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 47188u, HazardShape.Circle, 6f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 47185u, HazardShape.Circle, 6f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 47187u, HazardShape.Circle, 6f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 47189u, HazardShape.Circle, 6f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 47186u, HazardShape.Circle, 6f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 47201u, HazardShape.Circle, 8f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 47199u, HazardShape.Circle, 8f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 47202u, HazardShape.Circle, 8f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 47203u, HazardShape.Circle, 8f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 47200u, HazardShape.Circle, 8f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 47209u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
            ]));
        }
    }

    private sealed class CE202AcceptNoImitatorsModule : EncounterModule
    {
        public CE202AcceptNoImitatorsModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(500f, -310f), 25f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Dawntrail/Foray/CriticalEngagement/CE202AcceptNoImitators.cs
            // TODO(BMR-CUSTOM): ShapeshiftingSupercell: untranslated component 'GenericRotatingAOE'
            // TODO(BMR-CUSTOM): ShapeshiftingSupercellRings: untranslated component 'GenericAOEs'
            // TODO(BMR-CUSTOM): HellishBreath: untranslated component 'GenericAOEs'
            // TODO(BMR-CUSTOM): HellwardBound: untranslated component 'GenericAOEs'
            ActivatePersistentComponent(new VoidzoneComponent(this, 17.5f, entityDataId: 2015388u, dropActionId: 0u));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 48366u, HazardShape.Cross, 60f, 8f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 48354u, HazardShape.Donut, 30f, 10f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 48343u, HazardShape.Rect, 20f, 5f, 0f, AoeOriginSource.SourceActor, isChargeRect: true));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 48345u, HazardShape.Circle, 6f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 48341u, HazardShape.Circle, 15f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.TankBuster, ActionId = 48337u, StatusId = 0u, Severity = 4, HintCode = "tankbuster" },
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 48335u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
            ]));
        }
    }

    private sealed class FTMN1TwoHeadedAevisModule : EncounterModule
    {
        public FTMN1TwoHeadedAevisModule()
            : base(ArenaBoundsSpec.Rect(new Vector2(-900f, 700f), 20f, 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Dawntrail/Foray/ForkedTowerMagic/Normal/FTMN1TwoHeadedAevis/FTMN1TwoHeadedAevis.cs
            // TODO(BMR-CUSTOM): BlazeLoop: custom AddAIHints()
            // TODO(BMR-CUSTOM): HissingReprise: custom AddAIHints()
            // TODO(BMR-CUSTOM): HypothermalCombustionShock: custom AddAIHints()
            // TODO(BMR-CUSTOM): ThunderfrostTempest: custom overrides on 'RaidwideCast'
            // TODO(BMR-CUSTOM): StormsBreath: custom AddAIHints()
            // TODO(BMR-CUSTOM): LightningIcePoison: custom AddAIHints()
            // TODO(BMR-CUSTOM): Buffet: custom AddAIHints()
            ActivatePersistentComponent(new SpreadFromCastComponent(this, 47748u, 6f));
            ActivatePersistentComponent(new SpreadFromCastComponent(this, 47747u, 6f));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 49720u, HazardShape.Rect, 60f, 2.5f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 50658u, HazardShape.Rect, 40f, 5f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new KnockbackComponent(this, 47613u, 14f, isRadial: true, ignoreImmunity: false, isDrawIn: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 47735u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
            ]));
        }
    }

    private sealed class FTMN3NecrophobiaModule : EncounterModule
    {
        public FTMN3NecrophobiaModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 24f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Dawntrail/Foray/ForkedTowerMagic/Normal/FTMN3Necrophobia/FTMN3Necrophobia.cs
            // TODO(BMR-CUSTOM): DarkCurrent: custom AddAIHints()
            ActivatePersistentComponent(new SimpleAoeComponent(this, 47473u, HazardShape.Cone, 30f, 1.571f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 47475u, HazardShape.Rect, 30f, 3f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 47458u, HazardShape.Cone, 60f, 0.393f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 47471u, HazardShape.Cone, 60f, 0.393f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 50357u, HazardShape.Cone, 60f, 0.393f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 47456u, HazardShape.Cross, 45f, 7.5f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 47469u, HazardShape.Cross, 45f, 7.5f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 47466u, HazardShape.Cross, 45f, 7.5f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 47455u, HazardShape.Circle, 18f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 47468u, HazardShape.Circle, 18f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 47465u, HazardShape.Circle, 18f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.TankBuster, ActionId = 47459u, StatusId = 0u, Severity = 4, HintCode = "tankbuster" },
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 47452u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
            ]));
        }
    }

    private sealed class FTMN4IndexModule : EncounterModule
    {
        public FTMN4IndexModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Dawntrail/Foray/ForkedTowerMagic/Normal/FTMN4Index/FTMN4Index.cs
            // TODO(BMR-CUSTOM): FTMN4Index: dynamic Arena.Bounds changes
            // TODO(BMR-CUSTOM): Predict: custom AddAIHints()
            // TODO(BMR-CUSTOM): DuologyOfImplements: untranslated component 'GenericAOEs'
            // TODO(BMR-CUSTOM): Bombs: custom AddAIHints()
            // TODO(BMR-CUSTOM): Shockwave: custom AddAIHints()
            // TODO(BMR-CUSTOM): ElementaryExpansion: untranslated component 'GenericAOEs'
            // TODO(BMR-CUSTOM): ElementaryEvocation: untranslated component 'GenericAOEs'
            // TODO(BMR-CUSTOM): RomeosBallad: custom AddAIHints()
            // TODO(BMR-CUSTOM): Aim: custom AddAIHints()
            // TODO(BMR-CUSTOM): OmniElementPanels: custom 'BossComponent' subclass
            // TODO(BMR-CUSTOM): ArenaChange: custom OnMapEffect()
            ActivatePersistentComponent(new SpreadFromIconComponent(this, 466u, 6f, durationSec: 5f, clearActionId: 48420u));
            ActivatePersistentComponent(new AddsPriorityComponent(this, [0x4B60u], priority: 10));
            ActivatePersistentComponent(new KnockbackComponent(this, 48406u, 9f, isRadial: true, ignoreImmunity: false, isDrawIn: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 48905u, HazardShape.Rect, 15f, 7.5f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 48385u, HazardShape.Circle, 15f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 48387u, HazardShape.Circle, 11f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 48415u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
            ]));
        }
    }

    private sealed class FTMN2SwordDancerModule : EncounterModule
    {
        public FTMN2SwordDancerModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 24f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Dawntrail/Foray/ForkedTowerMagic/Normal/FTMN2SwordDancer/FTMN2SwordDancer.cs
            // TODO(BMR-CUSTOM): RushSurgesword: untranslated component 'GenericAOEs'
            // TODO(BMR-CUSTOM): Steelsbreath: custom AddAIHints()
            // TODO(BMR-CUSTOM): SwordDance: untranslated component 'GenericAOEs'
            // TODO(BMR-CUSTOM): Cyclosword: untranslated component 'GenericAOEs'
            ActivatePersistentComponent(new SimpleAoeComponent(this, 49595u, HazardShape.Circle, 5f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 49585u, HazardShape.Rect, 48f, 48f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 49577u, HazardShape.DonutSector, 24f, 0.785f, 19f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 49580u, HazardShape.DonutSector, 24f, 0.785f, 19f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 49889u, HazardShape.DonutSector, 24f, 0.785f, 19f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 49575u, HazardShape.DonutSector, 14f, 0.785f, 9f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 49578u, HazardShape.DonutSector, 14f, 0.785f, 9f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 49883u, HazardShape.DonutSector, 14f, 0.785f, 9f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 50526u, HazardShape.Rect, 20f, 3.5f, 0f, AoeOriginSource.SourceActor, isChargeRect: true));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 50525u, HazardShape.Rect, 20f, 3.5f, 0f, AoeOriginSource.SourceActor, isChargeRect: true));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 49617u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
            ]));
        }
    }

    private sealed class DaylightPotteryModule : EncounterModule
    {
        public DaylightPotteryModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Dawntrail/Foray/FATE/DaylightPottery.cs
            ActivatePersistentComponent(new SimpleAoeComponent(this, 50225u, HazardShape.Rect, 25f, 3f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 50226u, HazardShape.Circle, 5f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
        }
    }

    private sealed class InAPotOfBotherModule : EncounterModule
    {
        public InAPotOfBotherModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Dawntrail/Foray/FATE/InAPotOfBother.cs
            ActivatePersistentComponent(new SimpleAoeComponent(this, 50223u, HazardShape.Circle, 20f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new KnockbackComponent(this, 50221u, 10f, isRadial: true, ignoreImmunity: false, isDrawIn: false));
            ActivatePersistentComponent(new KnockbackComponent(this, 50222u, 10f, isRadial: true, ignoreImmunity: false, isDrawIn: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 50221u, HazardShape.Rect, 15f, 2f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 50222u, HazardShape.Rect, 15f, 2f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
        }
    }

    private sealed class RagingThrallModule : EncounterModule
    {
        public RagingThrallModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Dawntrail/Foray/FATE/RagingThrall.cs
            ActivatePersistentComponent(new SimpleAoeComponent(this, 47611u, HazardShape.Circle, 6f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 48373u, HazardShape.Circle, 10f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 47606u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
            ]));
        }
    }

    private sealed class EyeToEyeModule : EncounterModule
    {
        public EyeToEyeModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Dawntrail/Foray/FATE/EyeToEye.cs
            ActivatePersistentComponent(new Gaze(this, 47152u, invertLookAt: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 47149u, HazardShape.Cone, 40f, 0.785f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 47151u, HazardShape.Circle, 8f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new Gaze(this, 47148u, invertLookAt: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 47147u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
            ]));
        }
    }

    private sealed class RegnantChimeraModule : EncounterModule
    {
        public RegnantChimeraModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Dawntrail/Foray/FATE/ShorelineShowdown.cs
            // TODO(BMR-CUSTOM): Cacophony: untranslated component 'GenericAOEs'
            // TODO(BMR-CUSTOM): TheDragonsVoiceBoss: custom AddAIHints()
            // TODO(BMR-CUSTOM): GlacipotentOrb: untranslated component 'GenericAOEs'
            // TODO(BMR-CUSTOM): Breath: untranslated component 'GenericRotatingAOE'
            ActivatePersistentComponent(new SimpleAoeComponent(this, 50114u, HazardShape.Circle, 6f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 48634u, HazardShape.Donut, 30f, 8f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 48636u, HazardShape.Donut, 30f, 8f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 48633u, HazardShape.Circle, 9f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
        }
    }

    private sealed class WavedAwayModule : EncounterModule
    {
        public WavedAwayModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Dawntrail/Foray/FATE/WavedAway.cs
            ActivatePersistentComponent(new SimpleAoeComponent(this, 47385u, HazardShape.Circle, 8f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 47383u, HazardShape.Rect, 25f, 25f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 47386u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
            ]));
        }
    }

    private sealed class AllureOfTheOccultModule : EncounterModule
    {
        public AllureOfTheOccultModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Dawntrail/Foray/FATE/AllureOfTheOccult.cs
            ActivatePersistentComponent(new SimpleAoeComponent(this, 48950u, HazardShape.Circle, 10f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 48945u, HazardShape.Cross, 30f, 3f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 48946u, HazardShape.Cross, 30f, 3f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 48947u, HazardShape.Cross, 30f, 3f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 48944u, HazardShape.Cone, 25f, 1.134f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 48952u, HazardShape.Cone, 25f, 1.134f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
        }
    }

    private sealed class InconstantGardenerModule : EncounterModule
    {
        public InconstantGardenerModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Dawntrail/Foray/FATE/InconstantGardener.cs
            // TODO(BMR-CUSTOM): Burst: custom overrides on 'SimpleAOEs'
            // TODO(BMR-CUSTOM): IambicMarch: custom AddAIHints()
            ActivatePersistentComponent(new SimpleAoeComponent(this, 48033u, HazardShape.Circle, 15f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new ForcedMarchComponent(this, 5143u, backwardStatusId: 0u, leftStatusId: 0u, rightStatusId: 0u, marchDistanceYalms: 12f));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 48037u, HazardShape.Circle, 10f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 48032u, HazardShape.Circle, 5f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
        }
    }

    private sealed class TerritorialDisputeModule : EncounterModule
    {
        public TerritorialDisputeModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Dawntrail/Foray/FATE/TerritorialDispute.cs
            ActivatePersistentComponent(new SimpleAoeComponent(this, 49757u, HazardShape.Donut, 40f, 10f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 49756u, HazardShape.Circle, 10f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 49761u, HazardShape.Cone, 40f, 0.524f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 49759u, HazardShape.Rect, 80f, 2f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 49765u, HazardShape.Cone, 50f, 0.524f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 49770u, HazardShape.Circle, 4f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
        }
    }

    private sealed class ARottenAffairModule : EncounterModule
    {
        public ARottenAffairModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Dawntrail/Foray/FATE/ARottenAffair.cs
            ActivatePersistentComponent(new SimpleAoeComponent(this, 50121u, HazardShape.Donut, 25f, 10f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 50120u, HazardShape.Donut, 25f, 10f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 50118u, HazardShape.Circle, 15f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 50119u, HazardShape.Circle, 15f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 49912u, HazardShape.Circle, 6f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 49913u, HazardShape.Circle, 6f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 49908u, HazardShape.Rect, 40f, 4f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 50072u, HazardShape.Rect, 40f, 4f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 49907u, HazardShape.Cone, 40f, 0.393f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 50071u, HazardShape.Cone, 40f, 0.393f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 49915u, HazardShape.Cone, 50f, 0.785f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
        }
    }

    private sealed class GaleForceEncounterModule : EncounterModule
    {
        public GaleForceEncounterModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Dawntrail/Foray/FATE/GaleForceEncounter.cs
            ActivatePersistentComponent(new SimpleAoeComponent(this, 47588u, HazardShape.Cone, 40f, 0.785f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 47583u, HazardShape.Circle, 7f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
        }
    }

    private sealed class DemiMedusaModule : EncounterModule
    {
        public DemiMedusaModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Dawntrail/Foray/FATE/ScaleModel.cs
            ActivatePersistentComponent(new SimpleAoeComponent(this, 50598u, HazardShape.Circle, 8f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 48256u, HazardShape.Circle, 6f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 48254u, HazardShape.Cone, 25f, 1.571f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 48252u, HazardShape.Cone, 60f, 0.524f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 48253u, HazardShape.Cone, 60f, 0.524f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
        }
    }

    private sealed class ThunderregnumModule : EncounterModule
    {
        public ThunderregnumModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Dawntrail/Foray/FATE/Thunderregnum.cs
            ActivatePersistentComponent(new SimpleAoeComponent(this, 49502u, HazardShape.Circle, 10f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 49919u, HazardShape.Circle, 10f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 49920u, HazardShape.Circle, 10f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 49921u, HazardShape.Circle, 10f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 49922u, HazardShape.Circle, 10f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 49923u, HazardShape.Circle, 10f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 49924u, HazardShape.Circle, 10f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 49925u, HazardShape.Circle, 10f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 49926u, HazardShape.Circle, 10f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 49501u, HazardShape.Rect, 50f, 2.5f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 49500u, HazardShape.Circle, 10f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 49494u, HazardShape.Cone, 40f, 1.571f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 49495u, HazardShape.Cone, 40f, 1.571f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
        }
    }
}

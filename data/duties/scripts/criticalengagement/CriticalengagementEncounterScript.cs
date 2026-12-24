using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Mechanics;

namespace AEAssist4.DutyScripts.Criticalengagement;

/// <summary>
/// Generated from BossModReborn CFC 778 for duty 'criticalengagement' (Territory 975).
/// </summary>
public sealed class CriticalengagementEncounterScript : MultiBossEncounterScript
{
    public const string Key = "criticalengagement";
    public const uint MapTerritoryId = 975u;

    public override string DutyKey => Key;
    public override uint TerritoryId => MapTerritoryId;

    public CriticalengagementEncounterScript()
    {
        RegisterBoss(new CE64FeelingTheBurnModule(), [0x31A0u]);
        RegisterBoss(new Duel4DabogModule(), [0x3261u]);
        RegisterBoss(new CE42FromBeyondTheGraveModule(), [0x2E35u]);
        RegisterBoss(new CE41WithDiremiteAndMainModule(), [0x31CCu]);
        RegisterBoss(new CE53HereComesTheCavalryModule(), [0x31C7u]);
        RegisterBoss(new Duel5MeneniusModule(), [0x31C4u]);
        RegisterBoss(new CE51ThereWouldBeBloodModule(), [0x319Au]);
        RegisterBoss(new CE54NeverCryWolfModule(), [0x319Cu]);
        RegisterBoss(new CE52TimeToBurnModule(), [0x31C8u]);
        RegisterBoss(new CE63WornToShadowModule(), [0x31D0u]);
        RegisterBoss(new CE44FamiliarFaceModule(), [0x2DD2u]);
        RegisterBoss(new CE62LooksToDieForModule(), [0x31C9u]);
        RegisterBoss(new Duel6LyonModule(), [0x31C1u]);
        RegisterBoss(new OfBeastsAndBraggadocioModule(), [0x3396u]);
        RegisterBoss(new DeadlyDivinationModule(), [0x3397u]);
        RegisterBoss(new BreakingTheIceModule(), [0x3332u]);
        RegisterBoss(new ChallengeAcceptedModule(), [0x334Cu]);
        RegisterBoss(new ThubanTheTerribleModule(), [0x3333u]);
        RegisterBoss(new AJustPursuitModule(), [0x3362u]);
        RegisterBoss(new DementedMentorModule(), [0x33A0u]);
        RegisterBoss(new SeverTheStringsModule(), [0x3374u]);
        RegisterBoss(new StillOnlyCountsAsOneModule(), [0x33CAu]);
        RegisterBoss(new SeeqAndYouWillFindModule(), [0x3338u]);
        RegisterBoss(new MeanSpiritedModule(), [0x32FFu]);
        RegisterBoss(new ARelicUnleashedModule(), [0x334Au]);
        RegisterBoss(new WhenMagesRageModule(), [0x3334u]);
        RegisterBoss(new DAL1GauntletModule(), [0x32BFu]);
        RegisterBoss(new DAL1SartauvoirModule(), [0x3250u]);
        RegisterBoss(new DAL2CuchulainnModule(), [0x31ABu]);
        RegisterBoss(new DAL04thLegionColossusRubricatusModule(), [0x326Cu]);
        RegisterBoss(new DAL3SaunionDawonModule(), [0x31DDu]);
        RegisterBoss(new DAL4DiabloArmamentModule(), [0x31B3u]);
    }

    private sealed class CE64FeelingTheBurnModule : EncounterModule
    {
        public CE64FeelingTheBurnModule()
            : base(ArenaBoundsSpec.Rect(new Vector2(-240f, -230f), 24f, 24f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Shadowbringers/Foray/CriticalEngagement/CE64FeelingTheBurn.cs
            // TODO(BMR-CUSTOM): PreciseStrike: untranslated component 'CastWeakpoint'
            // TODO(BMR-CUSTOM): Analysis: untranslated component 'CastHint'
            // TODO(BMR-CUSTOM): ChainCannonBoss: untranslated component 'GenericAOEs'
            // TODO(BMR-CUSTOM): ChainCannonEscort: custom AddAIHints()
            // TODO(BMR-CUSTOM): AntiPersonnelMissile: untranslated component 'GenericAOEs'
            ActivatePersistentComponent(new SimpleAoeComponent(this, 23615u, HazardShape.Circle, 6f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 23606u, HazardShape.Rect, 60f, 3f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 23616u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
            ]));
        }
    }

    private sealed class Duel4DabogModule : EncounterModule
    {
        public Duel4DabogModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(250f, 710f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Shadowbringers/Foray/Duel/Duel4Dabog/Duel4Dabog.cs
            // TODO(BMR-CUSTOM): Duel4Dabog: non-trivial state machine 'Duel4DabogStates'
            // TODO(BMR-CUSTOM): RightArmCometShort: untranslated component 'RightArmComet'
            // TODO(BMR-CUSTOM): LeftArmMetalCutterAOE: untranslated component 'GenericAOEs'
            // TODO(BMR-CUSTOM): LeftArmMetalCutterKnockbackShort: untranslated component 'LeftArmMetalCutterKnockback'
            // TODO(BMR-CUSTOM): LeftArmMetalCutterKnockbackLong: untranslated component 'LeftArmMetalCutterKnockback'
            // TODO(BMR-CUSTOM): RightArmCometLong: untranslated component 'RightArmComet'
            // TODO(BMR-CUSTOM): RightArmBlasterFragment: untranslated component 'RightArmBlaster'
            // TODO(BMR-CUSTOM): RightArmBlasterBoss: untranslated component 'RightArmBlaster'
            // TODO(BMR-CUSTOM): RightArmRayBuffed: untranslated component 'GenericRotatingAOE'
            ActivatePersistentComponent(new SimpleAoeComponent(this, 24267u, HazardShape.Cone, 10f, 1.571f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 24271u, HazardShape.Circle, 10f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 24269u, HazardShape.Circle, 24f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new VoidzoneComponent(this, 5f, entityDataId: 2011556u, dropActionId: 24275u));
        }
    }

    private sealed class CE42FromBeyondTheGraveModule : EncounterModule
    {
        public CE42FromBeyondTheGraveModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Shadowbringers/Foray/CriticalEngagement/CE42FromBeyondTheGrave.cs
            // TODO(BMR-CUSTOM): SoulPurge: untranslated component 'GenericAOEs'
            // TODO(BMR-CUSTOM): ArenaChange: untranslated component 'GenericAOEs'
            ActivatePersistentComponent(new SimpleAoeComponent(this, 24112u, HazardShape.Circle, 8f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 24111u, HazardShape.Rect, 60f, 4f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 24109u, HazardShape.Rect, 40f, 4f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SpreadFromCastComponent(this, 24106u, 8f));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 24104u, HazardShape.Circle, 5f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 24103u, HazardShape.Cone, 50f, 1.571f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new VoidzoneComponent(this, 7f, entityDataId: 12850u, dropActionId: 0u));
            ActivatePersistentComponent(new ForcedMarchComponent(this, 2162u, backwardStatusId: 2163u, leftStatusId: 2164u, rightStatusId: 0u, marchDistanceYalms: 12f));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 24115u, HazardShape.Circle, 12f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Interrupt, ActionId = 24113u, StatusId = 0u, Severity = 4, HintCode = "interrupt" },
                new CombatHintRule { Kind = CombatHintKind.Interrupt, ActionId = 24107u, StatusId = 0u, Severity = 4, HintCode = "interrupt" },
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 24094u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
                new CombatHintRule { Kind = CombatHintKind.TankBuster, ActionId = 24093u, StatusId = 0u, Severity = 4, HintCode = "tankbuster" },
            ]));
        }
    }

    private sealed class CE41WithDiremiteAndMainModule : EncounterModule
    {
        public CE41WithDiremiteAndMainModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Shadowbringers/Foray/CriticalEngagement/CE41WithDiremiteAndMain.cs
            // TODO(BMR-CUSTOM): Hailfire: untranslated component 'GenericBaitAway'
            // TODO(BMR-CUSTOM): Shardstrike: custom AddAIHints()
            // TODO(BMR-CUSTOM): Earthbreaker: untranslated component 'ConcentricAOEs'
            ActivatePersistentComponent(new SpreadFromCastComponent(this, 24087u, 5f));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 24080u, HazardShape.Circle, 8f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new LineOfSightAoeComponent(this, 24078u, 60f, [0x31CEu], mode: LineOfSightMode.Radial));
            ActivatePersistentComponent(new LineOfSightAoeComponent(this, 24077u, 60f, [0x31CDu], mode: LineOfSightMode.Radial));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 24074u, HazardShape.Circle, 6f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 24073u, HazardShape.Circle, 6f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 24072u, HazardShape.Circle, 4f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.TankBuster, ActionId = 24085u, StatusId = 0u, Severity = 4, HintCode = "tankbuster" },
            ]));
        }
    }

    private sealed class CE53HereComesTheCavalryModule : EncounterModule
    {
        public CE53HereComesTheCavalryModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(-750f, 790f), 25f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Shadowbringers/Foray/CriticalEngagement/CE53HereComesTheCavalry.cs
            // TODO(BMR-CUSTOM): CallRaze: custom overrides on 'RaidwideCastDelay'
            // TODO(BMR-CUSTOM): RideDownKnockback: untranslated component 'GenericKnockback'
            ActivatePersistentComponent(new StackWithCastComponent(this, 23952u, 8f, isDonutStack: false, donutInnerRadiusYalms: 0f));
            ActivatePersistentComponent(new SpreadFromCastComponent(this, 23951u, 6f));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 23947u, HazardShape.Donut, 30f, 10f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 23945u, HazardShape.Circle, 15f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new BaitAwayComponent(this, HazardShape.Circle, 2f, 0f, actionId: 23943u, iconId: 0u, tetherId: 5u, isTankBuster: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 23939u, HazardShape.Rect, 60f, 5f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 24872u, HazardShape.Circle, 10f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new VoidzoneComponent(this, 6f, entityDataId: 2011603u, dropActionId: 23937u));
            ActivatePersistentComponent(new KnockbackComponent(this, 23934u, 35f, isRadial: true, ignoreImmunity: false, isDrawIn: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 23936u, HazardShape.Rect, 20f, 3f, 0f, AoeOriginSource.SourceActor, isChargeRect: true));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 23932u, HazardShape.Circle, 8f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 23931u, HazardShape.Cone, 8f, 1.047f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 23948u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
            ]));
        }
    }

    private sealed class Duel5MeneniusModule : EncounterModule
    {
        public Duel5MeneniusModule()
            : base(ArenaBoundsSpec.Rect(new Vector2(-810f, 520f), 20f, 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Shadowbringers/Foray/Duel/Duel5Menenius/Duel5Menenius.cs
            // TODO(BMR-CUSTOM): Duel5Menenius: non-trivial state machine 'Duel5MeneniusStates'
            // TODO(BMR-CUSTOM): RedHiddenMines: untranslated component 'GenericAOEs'
            // TODO(BMR-CUSTOM): BlueHiddenMines: untranslated component 'GenericTowers'
            // TODO(BMR-CUSTOM): ProactiveMunition: untranslated component 'StandardChasingAOEs'
            // TODO(BMR-CUSTOM): RuinationExaflare: untranslated component 'Exaflare'
            // TODO(BMR-CUSTOM): SmallGigaTempest: untranslated component 'GigaTempest'
            // TODO(BMR-CUSTOM): LargeGigaTempest: untranslated component 'GigaTempest'
            // TODO(BMR-CUSTOM): GunberdShot: custom 'BossComponent' subclass
            // TODO(BMR-CUSTOM): ReactiveMunition: custom overrides on 'StayMove'
            // TODO(BMR-CUSTOM): SenseWeakness: untranslated component 'StayMove'
            ActivatePersistentComponent(new ForcedMarchComponent(this, 1294u, backwardStatusId: 1295u, leftStatusId: 1296u, rightStatusId: 0u, marchDistanceYalms: 12f));
            ActivatePersistentComponent(new StayMoveComponent(this, pyreticStatusId: 1072u));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 23880u, HazardShape.Cross, 40f, 4f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.TankBuster, ActionId = 23901u, StatusId = 0u, Severity = 4, HintCode = "tankbuster" },
                new CombatHintRule { Kind = CombatHintKind.TankBuster, ActionId = 23900u, StatusId = 0u, Severity = 4, HintCode = "tankbuster" },
            ]));
        }
    }

    private sealed class CE51ThereWouldBeBloodModule : EncounterModule
    {
        public CE51ThereWouldBeBloodModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(-390f, 230f), 25f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Shadowbringers/Foray/CriticalEngagement/CE51ThereWouldBeBlood.cs
            ActivatePersistentComponent(new Gaze(this, 23573u, invertLookAt: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 23572u, HazardShape.Rect, 55f, 5f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 24322u, HazardShape.Circle, 6f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 23579u, HazardShape.Cone, 30f, 0.785f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 21475u, HazardShape.Rect, 30f, 6f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 23570u, HazardShape.Circle, 5f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 23569u, HazardShape.Donut, 40f, 6f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 23568u, HazardShape.Circle, 15f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 23470u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
                new CombatHintRule { Kind = CombatHintKind.TankBuster, ActionId = 23469u, StatusId = 0u, Severity = 4, HintCode = "tankbuster" },
            ]));
        }
    }

    private sealed class CE54NeverCryWolfModule : EncounterModule
    {
        public CE54NeverCryWolfModule()
            : base(ArenaBoundsSpec.Rect(new Vector2(-830f, 190f), 24f, 24f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Shadowbringers/Foray/CriticalEngagement/CE54NeverCryWolf.cs
            // TODO(BMR-CUSTOM): AgeOfEndlessFrost: untranslated component 'GenericRotatingAOE'
            // TODO(BMR-CUSTOM): ThermalGust: untranslated component 'GenericAOEs'
            // TODO(BMR-CUSTOM): LunarCry: custom AddAIHints()
            // TODO(BMR-CUSTOM): LunarCry: CastLineOfSightAOE blocker OIDs could not be resolved statically
            // TODO(BMR-CUSTOM): BracingWind: custom AddAIHints()
            ActivatePersistentComponent(new SimpleAoeComponent(this, 23601u, HazardShape.Circle, 6f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 23596u, HazardShape.Circle, 10f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 23594u, HazardShape.Donut, 40f, 10f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new LineOfSightAoeComponent(this, 23588u, 80f, [], mode: LineOfSightMode.Radial));
            ActivatePersistentComponent(new KnockbackComponent(this, 23586u, 40f, isRadial: true, ignoreImmunity: false, isDrawIn: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 23584u, HazardShape.Circle, 8f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 23583u, HazardShape.Rect, 80f, 2f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 23582u, HazardShape.Circle, 4f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 23602u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
            ]));
        }
    }

    private sealed class CE52TimeToBurnModule : EncounterModule
    {
        public CE52TimeToBurnModule()
            : base(ArenaBoundsSpec.Rect(new Vector2(-550f, 0f), 29.5f, 29.5f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Shadowbringers/Foray/CriticalEngagement/CE52TimeToBurn.cs
            // TODO(BMR-CUSTOM): TimeEruptionBombReproduce: untranslated component 'GenericAOEs'
            ActivatePersistentComponent(new SimpleAoeComponent(this, 23960u, HazardShape.Circle, 8f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 23962u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
                new CombatHintRule { Kind = CombatHintKind.TankBuster, ActionId = 23961u, StatusId = 0u, Severity = 4, HintCode = "tankbuster" },
            ]));
        }
    }

    private sealed class CE63WornToShadowModule : EncounterModule
    {
        public CE63WornToShadowModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Shadowbringers/Foray/CriticalEngagement/CE63WornToShadow.cs
            // TODO(BMR-CUSTOM): Foreshadowing: untranslated component 'GenericAOEs'
            // TODO(BMR-CUSTOM): Stormcall: untranslated component 'GenericAOEs'
            ActivatePersistentComponent(new SimpleAoeComponent(this, 24127u, HazardShape.Circle, 3f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 24124u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
                new CombatHintRule { Kind = CombatHintKind.TankBuster, ActionId = 24123u, StatusId = 0u, Severity = 4, HintCode = "tankbuster" },
            ]));
        }
    }

    private sealed class CE44FamiliarFaceModule : EncounterModule
    {
        public CE44FamiliarFaceModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Shadowbringers/Foray/CriticalEngagement/CE44FamiliarFace.cs
            // TODO(BMR-CUSTOM): Hammerfall: untranslated component 'GenericAOEs'
            // TODO(BMR-CUSTOM): IntractableLand: untranslated component 'Exaflare'
            // TODO(BMR-CUSTOM): ControlTowerAppear: untranslated component 'GenericAOEs'
            ActivatePersistentComponent(new SimpleAoeComponent(this, 23822u, HazardShape.Rect, 60f, 18f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 23821u, HazardShape.Rect, 60f, 18f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 23818u, HazardShape.Rect, 40f, 5f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SpreadFromCastComponent(this, 23823u, 6f));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 23826u, HazardShape.Circle, 6f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 23828u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
                new CombatHintRule { Kind = CombatHintKind.TankBuster, ActionId = 23827u, StatusId = 0u, Severity = 4, HintCode = "tankbuster" },
            ]));
        }
    }

    private sealed class CE62LooksToDieForModule : EncounterModule
    {
        public CE62LooksToDieForModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(-200f, -580f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Shadowbringers/Foray/CriticalEngagement/CE62LooksToDieFor.cs
            // TODO(BMR-CUSTOM): Charybdis: untranslated component 'CastHint'
            // TODO(BMR-CUSTOM): Burn: untranslated component 'GenericAOEs'
            // TODO(BMR-CUSTOM): CloudToGround: untranslated component 'Exaflare'
            // TODO(BMR-CUSTOM): LightningBoltDistantClap: untranslated component 'GenericAOEs'
            ActivatePersistentComponent(new SpreadFromCastComponent(this, 23984u, 6f));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 23977u, HazardShape.Cone, 40f, 1.571f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 23978u, HazardShape.Cone, 40f, 1.571f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 23970u, HazardShape.Rect, 80f, 5f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.TankBuster, ActionId = 23985u, StatusId = 0u, Severity = 4, HintCode = "tankbuster" },
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 23981u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 23974u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 23964u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
            ]));
        }
    }

    private sealed class Duel6LyonModule : EncounterModule
    {
        public Duel6LyonModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(50f, -410f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Shadowbringers/Foray/Duel/Duel6Lyon/Duel6Lyon.cs
            // TODO(BMR-CUSTOM): WildfireCrucible: untranslated component 'CastHint'
            // TODO(BMR-CUSTOM): NaturesBlood: untranslated component 'Exaflare'
            // TODO(BMR-CUSTOM): WindsPeakKB: untranslated component 'GenericKnockback'
            // TODO(BMR-CUSTOM): TasteOfBloodAndDuelOrDie: untranslated component 'GenericAOEs'
            // TODO(BMR-CUSTOM): HeartOfNatureConcentric: untranslated component 'ConcentricAOEs'
            // TODO(BMR-CUSTOM): HeavenAndEarth: untranslated component 'GenericRotatingAOE'
            // TODO(BMR-CUSTOM): OnFire: custom 'BossComponent' subclass
            ActivatePersistentComponent(new SimpleAoeComponent(this, 23861u, HazardShape.Rect, 40f, 3f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new MisdirectionComponent(this, 23863u));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 23850u, HazardShape.Circle, 5f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 23854u, HazardShape.Cross, 40f, 7f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 23837u, HazardShape.Circle, 6f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 23865u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
            ]));
        }
    }

    private sealed class OfBeastsAndBraggadocioModule : EncounterModule
    {
        public OfBeastsAndBraggadocioModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Shadowbringers/Foray/Skirmish/OfBeastsAndBraggadocio.cs
            // TODO(BMR-CUSTOM): OfBeastsAndBraggadocio: overrides CalculateModuleAIHints
            ActivatePersistentComponent(new SimpleAoeComponent(this, 24933u, HazardShape.Circle, 7f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 24932u, HazardShape.Cone, 12f, 0.785f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 24931u, HazardShape.Circle, 5f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 24930u, HazardShape.Cone, 9f, 0.785f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 24928u, HazardShape.Circle, 5f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
        }
    }

    private sealed class DeadlyDivinationModule : EncounterModule
    {
        public DeadlyDivinationModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Shadowbringers/Foray/Skirmish/DeadlyDivination.cs
            // TODO(BMR-CUSTOM): DeadlyDivination: overrides CalculateModuleAIHints
            ActivatePersistentComponent(new SimpleAoeComponent(this, 24950u, HazardShape.Cross, 15f, 2f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
        }
    }

    private sealed class BreakingTheIceModule : EncounterModule
    {
        public BreakingTheIceModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Shadowbringers/Foray/Skirmish/BreakingTheIce.cs
            // TODO(BMR-CUSTOM): BreakingTheIce: overrides CalculateModuleAIHints
            ActivatePersistentComponent(new SimpleAoeComponent(this, 25320u, HazardShape.Circle, 5f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 24762u, HazardShape.Cone, 10f, 1.047f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 24761u, HazardShape.Circle, 8f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 25318u, HazardShape.Cone, 40f, 0.393f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new BaitAwayComponent(this, HazardShape.Cone, 40f, 0.393f, actionId: 25317u, iconId: 0u, tetherId: 0u, isTankBuster: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Interrupt, ActionId = 25319u, StatusId = 0u, Severity = 4, HintCode = "interrupt" },
            ]));
        }
    }

    private sealed class ChallengeAcceptedModule : EncounterModule
    {
        public ChallengeAcceptedModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Shadowbringers/Foray/Skirmish/ChallengeAccepted.cs
            // TODO(BMR-CUSTOM): ChallengeAccepted: overrides CalculateModuleAIHints
            ActivatePersistentComponent(new SimpleAoeComponent(this, 24807u, HazardShape.Cone, 8f, 0.785f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 24806u, HazardShape.Rect, 45f, 2.5f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 24805u, HazardShape.Circle, 8f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 24801u, HazardShape.Circle, 5f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
        }
    }

    private sealed class ThubanTheTerribleModule : EncounterModule
    {
        public ThubanTheTerribleModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Shadowbringers/Foray/Skirmish/ThubanTheTerrible.cs
            ActivatePersistentComponent(new SimpleAoeComponent(this, 24727u, HazardShape.Rect, 45f, 8f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 24726u, HazardShape.Circle, 6f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 24724u, HazardShape.Cone, 29f, 1.047f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 24725u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
            ]));
        }
    }

    private sealed class AJustPursuitModule : EncounterModule
    {
        public AJustPursuitModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Shadowbringers/Foray/Skirmish/AJustPursuit.cs
            // TODO(BMR-CUSTOM): AJustPursuit: overrides CalculateModuleAIHints
            ActivatePersistentComponent(new SimpleAoeComponent(this, 25026u, HazardShape.Rect, 40f, 3f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 25024u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 25025u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
                new CombatHintRule { Kind = CombatHintKind.TankBuster, ActionId = 25023u, StatusId = 0u, Severity = 4, HintCode = "tankbuster" },
            ]));
        }
    }

    private sealed class DementedMentorModule : EncounterModule
    {
        public DementedMentorModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Shadowbringers/Foray/Skirmish/DementedMentor.cs
            // TODO(BMR-CUSTOM): DementedMentor: overrides CalculateModuleAIHints
            ActivatePersistentComponent(new SimpleAoeComponent(this, 24941u, HazardShape.Circle, 5f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 24943u, HazardShape.Circle, 5f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
        }
    }

    private sealed class SeverTheStringsModule : EncounterModule
    {
        public SeverTheStringsModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Shadowbringers/Foray/Skirmish/SeverTheStrings.cs
            // TODO(BMR-CUSTOM): SeverTheStrings: overrides CalculateModuleAIHints
            // TODO(BMR-CUSTOM): Invincibility: untranslated component 'InvincibleStatus'
            ActivatePersistentComponent(new SimpleAoeComponent(this, 25056u, HazardShape.Circle, 8f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 25055u, HazardShape.Cone, 30f, 0.785f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
        }
    }

    private sealed class StillOnlyCountsAsOneModule : EncounterModule
    {
        public StillOnlyCountsAsOneModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Shadowbringers/Foray/Skirmish/StillOnlyCountsAsOne.cs
            // TODO(BMR-CUSTOM): StillOnlyCountsAsOne: overrides CalculateModuleAIHints
            ActivatePersistentComponent(new SimpleAoeComponent(this, 25027u, HazardShape.Rect, 20f, 10f, 0f, AoeOriginSource.SourceActor, isChargeRect: true));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 25012u, HazardShape.Circle, 5f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 24855u, HazardShape.Circle, 20f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 24834u, HazardShape.Cone, 60f, 0.524f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Interrupt, ActionId = 25029u, StatusId = 0u, Severity = 4, HintCode = "interrupt" },
            ]));
        }
    }

    private sealed class SeeqAndYouWillFindModule : EncounterModule
    {
        public SeeqAndYouWillFindModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Shadowbringers/Foray/Skirmish/SeeqAndYouWillFind.cs
            // TODO(BMR-CUSTOM): SeeqAndYouWillFind: overrides CalculateModuleAIHints
            ActivatePersistentComponent(new SimpleAoeComponent(this, 24769u, HazardShape.Circle, 20f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 24768u, HazardShape.Circle, 5f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 24770u, HazardShape.Circle, 5f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 24765u, HazardShape.Rect, 4f, 1.5f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
        }
    }

    private sealed class MeanSpiritedModule : EncounterModule
    {
        public MeanSpiritedModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Shadowbringers/Foray/Skirmish/MeanSpirited.cs
            // TODO(BMR-CUSTOM): MeanSpirited: overrides CalculateModuleAIHints
            ActivatePersistentComponent(new SimpleAoeComponent(this, 24682u, HazardShape.Cone, 5f, 1.047f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 24678u, HazardShape.Cone, 40f, 0.524f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 24677u, HazardShape.Circle, 12f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
        }
    }

    private sealed class ARelicUnleashedModule : EncounterModule
    {
        public ARelicUnleashedModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Shadowbringers/Foray/Skirmish/ARelicUnleashed.cs
            // TODO(BMR-CUSTOM): ARelicUnleashed: overrides CalculateModuleAIHints
            // TODO(BMR-CUSTOM): TsunamiCone: untranslated component 'GenericAOEs'
            // TODO(BMR-CUSTOM): Tsunami: untranslated component 'GenericKnockback'
            ActivatePersistentComponent(new BaitAwayComponent(this, HazardShape.Circle, 6f, 0f, actionId: 24839u, iconId: 0u, tetherId: 0u, isTankBuster: true));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 24830u, HazardShape.Circle, 8f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 24936u, HazardShape.Cone, 30f, 0.785f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 24837u, HazardShape.Circle, 20f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 24836u, HazardShape.Cone, 40f, 0.262f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 24841u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
            ]));
        }
    }

    private sealed class WhenMagesRageModule : EncounterModule
    {
        public WhenMagesRageModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Shadowbringers/Foray/Skirmish/WhenMagesRage.cs
            // TODO(BMR-CUSTOM): WhenMagesRage: overrides CalculateModuleAIHints
            // TODO(BMR-CUSTOM): PlainPound: untranslated component 'GenericAOEs'
            ActivatePersistentComponent(new SimpleAoeComponent(this, 24764u, HazardShape.Cone, 7f, 1.047f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 21171u, HazardShape.Circle, 6f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 21169u, HazardShape.Circle, 10f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.TankBuster, ActionId = 21173u, StatusId = 0u, Severity = 4, HintCode = "tankbuster" },
                new CombatHintRule { Kind = CombatHintKind.Interrupt, ActionId = 21168u, StatusId = 0u, Severity = 4, HintCode = "interrupt" },
            ]));
        }
    }

    private sealed class DAL1GauntletModule : EncounterModule
    {
        public DAL1GauntletModule()
            : base(ArenaBoundsSpec.Rect(new Vector2(222f, -689f), 29.5f, 29.5f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Shadowbringers/Foray/TheDalriada/DAL1Gauntlet/DAL1Gauntlet.cs
            // TODO(BMR-CUSTOM): DAL1Gauntlet: dynamic Arena.Bounds changes
            // TODO(BMR-CUSTOM): DAL1Gauntlet: custom Raw.Update in 'DAL1GauntletStates'
            // TODO(BMR-CUSTOM): CeruleumExplosion: untranslated component 'CastHint'
            // TODO(BMR-CUSTOM): TerminusEstUnseen: untranslated component 'CastWeakpoint'
            // TODO(BMR-CUSTOM): TerminusEst: untranslated component 'GenericAOEs'
            // TODO(BMR-CUSTOM): BallisticImpact: untranslated component 'GenericAOEs'
            // TODO(BMR-CUSTOM): ArenaChange: custom OnMapEffect()
            // TODO(BMR-CUSTOM): Turbine: custom AddAIHints()
            // TODO(BMR-CUSTOM): Pyroclysm: untranslated component 'GenericTowersOpenWorld'
            // TODO(BMR-CUSTOM): PainStormFrigidPulsePainfulGust: custom AddAIHints()
            // TODO(BMR-CUSTOM): NorthSouthwind: custom AddAIHints()
            // TODO(BMR-CUSTOM): Stormcall: custom AddAIHints()
            ActivatePersistentComponent(new SimpleAoeComponent(this, 24337u, HazardShape.Circle, 6f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new KnockbackComponent(this, 24341u, 15f, isRadial: true, ignoreImmunity: false, isDrawIn: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 24345u, HazardShape.Circle, 10f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new StackWithCastComponent(this, 24343u, 6f, isDonutStack: true, donutInnerRadiusYalms: 4f));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 24357u, HazardShape.Rect, 40f, 20f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 24352u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 24361u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
            ]));
        }
    }

    private sealed class DAL1SartauvoirModule : EncounterModule
    {
        public DAL1SartauvoirModule()
            : base(ArenaBoundsSpec.Rect(new Vector2(631f, 157f), 19f, 19f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Shadowbringers/Foray/TheDalriada/DAL1Sartauvoir/DAL1Sartauvoir.cs
            // TODO(BMR-CUSTOM): Pyroclysm: untranslated component 'GenericTowersOpenWorld'
            ActivatePersistentComponent(new StackWithCastComponent(this, 24206u, 6f, isDonutStack: false, donutInnerRadiusYalms: 0f));
            ActivatePersistentComponent(new SpreadFromCastComponent(this, 24207u, 6f));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 24204u, HazardShape.Cone, 40f, 1.571f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 24203u, HazardShape.Cone, 40f, 1.571f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 24202u, HazardShape.Circle, 10f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 24201u, HazardShape.Rect, 50f, 4f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 24179u, HazardShape.Rect, 55f, 2.5f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 24187u, HazardShape.Cross, 40f, 9f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 24181u, HazardShape.Rect, 44f, 5f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 24176u, HazardShape.Rect, 20f, 10f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 24177u, HazardShape.Rect, 20f, 10f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 24174u, HazardShape.Rect, 20f, 10f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 24175u, HazardShape.Rect, 20f, 10f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 24200u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
                new CombatHintRule { Kind = CombatHintKind.TankBuster, ActionId = 24208u, StatusId = 0u, Severity = 4, HintCode = "tankbuster" },
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 24189u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
            ]));
        }
    }

    private sealed class DAL2CuchulainnModule : EncounterModule
    {
        public DAL2CuchulainnModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(650f, -187.4f), 25.199f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Shadowbringers/Foray/TheDalriada/DAL2Cuchulainn/DAL2Cuchulainn.cs
            // TODO(BMR-CUSTOM): DAL2Cuchulainn: dynamic Arena.Bounds changes
            // TODO(BMR-CUSTOM): BurgeoningDread: custom AddAIHints()
            // TODO(BMR-CUSTOM): FleshNecromassJumps: untranslated component 'GenericAOEs'
            // TODO(BMR-CUSTOM): FleshNecromass: untranslated component 'GenericAOEs'
            ActivatePersistentComponent(new ForcedMarchComponent(this, 2162u, backwardStatusId: 2163u, leftStatusId: 2164u, rightStatusId: 0u, marchDistanceYalms: 12f));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 23687u, HazardShape.Circle, 8f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 23694u, HazardShape.Circle, 12f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new MisdirectionComponent(this, 24909u));
            ActivatePersistentComponent(new BaitAwayComponent(this, HazardShape.Cone, 50f, 0.262f, actionId: 23692u, iconId: 40u, tetherId: 0u, isTankBuster: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 23691u, HazardShape.Cone, 50f, 1.047f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 23695u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 23696u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 23688u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 23689u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 24909u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 24910u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
                new CombatHintRule { Kind = CombatHintKind.TankBuster, ActionId = 23698u, StatusId = 0u, Severity = 4, HintCode = "tankbuster" },
            ]));
        }
    }

    private sealed class DAL04thLegionColossusRubricatusModule : EncounterModule
    {
        public DAL04thLegionColossusRubricatusModule()
            : base(ArenaBoundsSpec.Rect(new Vector2(650f, -546.1f), 18.81f, 18.51f, 0f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Shadowbringers/Foray/TheDalriada/DAL04thLegionColossusRubricatus.cs
            // TODO(BMR-CUSTOM): DAL04thLegionColossusRubricatus: dynamic Arena.Bounds changes
            // TODO(BMR-CUSTOM): MagitekSlash: custom AddAIHints()
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 24224u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
            ]));
        }
    }

    private sealed class DAL3SaunionDawonModule : EncounterModule
    {
        public DAL3SaunionDawonModule()
            : base(ArenaBoundsSpec.Rect(new Vector2(650f, -659f), 26.5f, 26.5f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Shadowbringers/Foray/TheDalriada/DAL3SaunionDawon/DAL3SaunionDawon.cs
            // TODO(BMR-CUSTOM): DAL3SaunionDawon: custom Raw.Update in 'DAL3SaunionDawonStates'
            // TODO(BMR-CUSTOM): MobileHaloCrossray: untranslated component 'GenericAOEs'
            // TODO(BMR-CUSTOM): OneMind: custom AddAIHints()
            // TODO(BMR-CUSTOM): SpiralScourge: untranslated component 'GenericAOEs'
            // TODO(BMR-CUSTOM): Obey: custom Update()
            // TODO(BMR-CUSTOM): VerdantPlumeVermilionFlame: untranslated component 'GenericAOEs'
            ActivatePersistentComponent(new BaitAwayComponent(this, HazardShape.Circle, 5f, 0f, actionId: 24005u, iconId: 0u, tetherId: 0u, isTankBuster: true));
            ActivatePersistentComponent(new KnockbackComponent(this, 24006u, 30f, isRadial: true, ignoreImmunity: false, isDrawIn: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 24004u, HazardShape.Circle, 6f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new StackWithCastComponent(this, 24003u, 6f, isDonutStack: false, donutInnerRadiusYalms: 0f));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 23991u, HazardShape.Circle, 5f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 23989u, HazardShape.Circle, 5f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SpreadFromCastComponent(this, 24002u, 6f));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 24018u, HazardShape.Cone, 50f, 0.175f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 24016u, HazardShape.Circle, 12f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 24701u, HazardShape.Circle, 5f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 24013u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
                new CombatHintRule { Kind = CombatHintKind.TankBuster, ActionId = 24020u, StatusId = 0u, Severity = 4, HintCode = "tankbuster" },
            ]));
        }
    }

    private sealed class DAL4DiabloArmamentModule : EncounterModule
    {
        public DAL4DiabloArmamentModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(-720f, -760f), 29.5f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Shadowbringers/Foray/TheDalriada/DAL4DiabloArmament/DAL4DiabloArmament.cs
            // TODO(BMR-CUSTOM): DAL4DiabloArmament: dynamic Arena.Bounds changes
            // TODO(BMR-CUSTOM): AccelerationBomb: custom overrides on 'StayMove'
            // TODO(BMR-CUSTOM): Aetheroplasm: custom AddAIHints()
            // TODO(BMR-CUSTOM): AdvancedNox: untranslated component 'SimpleExaflare'
            // TODO(BMR-CUSTOM): RuinousPseudoomen: untranslated component 'GenericAOEs'
            // TODO(BMR-CUSTOM): ArenaChange: custom OnMapEffect()
            ActivatePersistentComponent(new StayMoveComponent(this, pyreticStatusId: 2657u));
            ActivatePersistentComponent(new LineStackComponent(this, 0u, 23742u, lengthYalms: 70f, halfWidthYalms: 4f, durationSec: 6f, castActionId: 23741u));
            ActivatePersistentComponent(new BaitAwayComponent(this, HazardShape.Rect, 70f, 2f, actionId: 23740u, iconId: 23u, tetherId: 0u, isTankBuster: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 23728u, HazardShape.Circle, 10f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 23715u, HazardShape.Donut, 70f, 15f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 23737u, HazardShape.Cone, 70f, 0.175f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 23738u, HazardShape.Cone, 70f, 0.175f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 23739u, HazardShape.Cone, 70f, 0.175f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 23730u, HazardShape.Circle, 10f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 23718u, HazardShape.Rect, 60f, 11f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 23719u, HazardShape.Rect, 60f, 11f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 24721u, HazardShape.Rect, 60f, 11f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 23720u, HazardShape.Rect, 60f, 11f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 23721u, HazardShape.Rect, 60f, 11f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 24722u, HazardShape.Rect, 60f, 11f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 23722u, HazardShape.Rect, 60f, 11f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 23723u, HazardShape.Rect, 60f, 11f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 24723u, HazardShape.Rect, 60f, 11f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 23746u, HazardShape.Circle, 6f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new KnockbackComponent(this, 23747u, 30f, isRadial: true, ignoreImmunity: false, isDrawIn: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 23726u, HazardShape.Rect, 100f, 3f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 23732u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 23751u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 25028u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 23736u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
            ]));
        }
    }
}

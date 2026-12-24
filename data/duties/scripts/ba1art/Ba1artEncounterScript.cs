using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Mechanics;

namespace AEAssist4.DutyScripts.Ba1art;

/// <summary>
/// Generated from BossModReborn CFC 639 for duty 'ba1art' (Territory 827).
/// </summary>
public sealed class Ba1artEncounterScript : MultiBossEncounterScript
{
    public const string Key = "ba1art";
    public const uint MapTerritoryId = 827u;

    public override string DutyKey => Key;
    public override uint TerritoryId => MapTerritoryId;

    public Ba1artEncounterScript()
    {
        RegisterBoss(new BA1ArtModule(), [0x265Au]);
        RegisterBoss(new StegodonModule(), [0x2742u]);
        RegisterBoss(new BA1OwainModule(), [0x265Du]);
        RegisterBoss(new MolechModule(), [0x275Du]);
        RegisterBoss(new BA2RaidenModule(), [0x2605u]);
        RegisterBoss(new PiasaModule(), [0x2762u]);
        RegisterBoss(new BA3AbsoluteVirtueModule(), [0x25DCu]);
        RegisterBoss(new DaphneModule(), [0x2744u]);
        RegisterBoss(new BA4ProtoOzmaModule(), [0x25E8u]);
        RegisterBoss(new CetoModule(), [0x2765u]);
        RegisterBoss(new ProvenanceWatcherModule(), [0x2686u]);
        RegisterBoss(new OvniModule(), [0x2685u]);
        RegisterBoss(new PhuaboModule(), [0x2741u]);
        RegisterBoss(new TristitiaModule(), [0x2740u]);
    }

    private sealed class BA1ArtModule : EncounterModule
    {
        public BA1ArtModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(-128.98f, 748f), 29.5f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Stormblood/Foray/BaldesionArsenal/BA1Art/BA1Art.cs
            // TODO(BMR-CUSTOM): BA1Art: dynamic Arena.Bounds changes
            // TODO(BMR-CUSTOM): BA1Art: non-trivial state machine 'BA1ArtStates'
            // TODO(BMR-CUSTOM): GloryUnearthed: untranslated component 'StandardChasingAOEs'
            // TODO(BMR-CUSTOM): LegendaryGeasStay: untranslated component 'StayMove'
            // TODO(BMR-CUSTOM): DefilersDesertsPredict: untranslated component 'GenericAOEs'
            // TODO(BMR-CUSTOM): LegendMythSpinnerCarver: untranslated component 'GenericAOEs'
            ActivatePersistentComponent(new SpreadFromCastComponent(this, 14641u, 6f));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 14642u, HazardShape.Circle, 8f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 14639u, HazardShape.Circle, 20f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 14643u, HazardShape.Rect, 35.5f, 4f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 14645u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
                new CombatHintRule { Kind = CombatHintKind.TankBuster, ActionId = 14644u, StatusId = 0u, Severity = 4, HintCode = "tankbuster" },
            ]));
        }
    }

    private sealed class StegodonModule : EncounterModule
    {
        public StegodonModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Stormblood/Foray/Hydatos/Stegodon.cs
            // TODO(BMR-CUSTOM): Stegodon: overrides CalculateModuleAIHints
            // TODO(BMR-CUSTOM): TuskButt: untranslated component 'GenericAOEs'
            ActivatePersistentComponent(new SimpleAoeComponent(this, 14954u, HazardShape.Circle, 5f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 14953u, HazardShape.Circle, 14f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 14941u, HazardShape.Cone, 40f, 0.524f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 14945u, HazardShape.Rect, 20f, 5f, 0f, AoeOriginSource.SourceActor, isChargeRect: true));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 14940u, HazardShape.Rect, 20f, 5f, 0f, AoeOriginSource.SourceActor, isChargeRect: true));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 14939u, HazardShape.Rect, 20f, 5f, 0f, AoeOriginSource.SourceActor, isChargeRect: true));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 14938u, HazardShape.Cone, 10f, 1.047f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
        }
    }

    private sealed class BA1OwainModule : EncounterModule
    {
        public BA1OwainModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(128.98f, 748f), 29.5f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Stormblood/Foray/BaldesionArsenal/BA1Owain/BA1Owain.cs
            // TODO(BMR-CUSTOM): BA1Owain: dynamic Arena.Bounds changes
            // TODO(BMR-CUSTOM): BA1Owain: overrides CalculateModuleAIHints
            // TODO(BMR-CUSTOM): BA1Owain: non-trivial state machine 'BA1OwainStates'
            // TODO(BMR-CUSTOM): IvoryPalmExplosion: untranslated component 'CastHint'
            // TODO(BMR-CUSTOM): IvoryPalm: untranslated component 'GenericGaze'
            // TODO(BMR-CUSTOM): Spiritcull: custom AddAIHints()
            // TODO(BMR-CUSTOM): ElementalMagicks: untranslated component 'GenericAOEs'
            ActivatePersistentComponent(new CleaveComponent(this, 14657u, HazardShape.Cone, 6f, 1.047f));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 14669u, HazardShape.Circle, 20f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SpreadFromCastComponent(this, 14660u, 6f));
            ActivatePersistentComponent(new SpreadFromCastComponent(this, 14655u, 6f));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 14662u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
                new CombatHintRule { Kind = CombatHintKind.TankBuster, ActionId = 14661u, StatusId = 0u, Severity = 4, HintCode = "tankbuster" },
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 14656u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
            ]));
        }
    }

    private sealed class MolechModule : EncounterModule
    {
        public MolechModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Stormblood/Foray/Hydatos/Molech.cs
            // TODO(BMR-CUSTOM): Molech: overrides CalculateModuleAIHints
            ActivatePersistentComponent(new SimpleAoeComponent(this, 14980u, HazardShape.Rect, 20f, 4f, 0f, AoeOriginSource.SourceActor, isChargeRect: true));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 14974u, HazardShape.Circle, 20f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 14979u, HazardShape.Circle, 13f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 14973u, HazardShape.Circle, 13f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 14972u, HazardShape.Cone, 9f, 1.047f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
        }
    }

    private sealed class BA2RaidenModule : EncounterModule
    {
        public BA2RaidenModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Stormblood/Foray/BaldesionArsenal/BA2Raiden/BA2Raiden.cs
            // TODO(BMR-CUSTOM): BA2Raiden: overrides CalculateModuleAIHints
            // TODO(BMR-CUSTOM): BA2Raiden: non-trivial state machine 'BA2RaidenStates'
            // TODO(BMR-CUSTOM): BA2Raiden: custom Raw.Update in 'BA2RaidenStates'
            // TODO(BMR-CUSTOM): ArenaChange: untranslated component 'GenericAOEs'
            // TODO(BMR-CUSTOM): UltimateZantetsuken: untranslated component 'CastHint'
            // TODO(BMR-CUSTOM): CloudToGround: untranslated component 'Exaflare'
            // TODO(BMR-CUSTOM): LancingBlowAOE: untranslated component 'GenericAOEs'
            // TODO(BMR-CUSTOM): LancingBlowSpread: custom overrides on 'SpreadFromIcon'
            ActivatePersistentComponent(new SimpleAoeComponent(this, 14442u, HazardShape.Donut, 60f, 5f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 14441u, HazardShape.Circle, 25f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 14460u, HazardShape.Circle, 11.4f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 14451u, HazardShape.Circle, 5f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 14461u, HazardShape.Circle, 10f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new TetherComponent(this, 18u, TetherMechanicKind.Chains, distanceYalms: 20f));
            ActivatePersistentComponent(new SpreadFromIconComponent(this, 138u, 10f, durationSec: 6f, clearActionId: 14455u));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 14443u, HazardShape.Rect, 75.4f, 19.5f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 14444u, HazardShape.Rect, 75.4f, 19.5f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 14445u, HazardShape.Circle, 8f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.TankBuster, ActionId = 14459u, StatusId = 0u, Severity = 4, HintCode = "tankbuster" },
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 14458u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 14447u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
            ]));
        }
    }

    private sealed class PiasaModule : EncounterModule
    {
        public PiasaModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Stormblood/Foray/Hydatos/Piasa.cs
            // TODO(BMR-CUSTOM): Piasa: overrides CalculateModuleAIHints
            // TODO(BMR-CUSTOM): ThermalTumult: untranslated component 'GenericAOEs'
            ActivatePersistentComponent(new SimpleAoeComponent(this, 15271u, HazardShape.Cone, 12f, 0.524f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 15335u, HazardShape.Rect, 10f, 2f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
        }
    }

    private sealed class BA3AbsoluteVirtueModule : EncounterModule
    {
        public BA3AbsoluteVirtueModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(-175f, 314f), 29.95f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Stormblood/Foray/BaldesionArsenal/BA3AbsoluteVirtue/BA3AbsoluteVirtue.cs
            // TODO(BMR-CUSTOM): BA3AbsoluteVirtue: dynamic Arena.Bounds changes
            // TODO(BMR-CUSTOM): BA3AbsoluteVirtue: overrides CalculateModuleAIHints
            // TODO(BMR-CUSTOM): BA3AbsoluteVirtue: non-trivial state machine 'BA3AbsoluteVirtueStates'
            // TODO(BMR-CUSTOM): BrightAuroraTether: untranslated component 'Towers'
            // TODO(BMR-CUSTOM): DarkAuroraTether: untranslated component 'Towers'
            // TODO(BMR-CUSTOM): BrightDarkAuroraExplosion: untranslated component 'GenericAOEs'
            // TODO(BMR-CUSTOM): AstralUmbralRays: untranslated component 'GenericAOEs'
            // TODO(BMR-CUSTOM): BrightDarkAurora: untranslated component 'GenericAOEs'
            // TODO(BMR-CUSTOM): AernsWynavExplosion: untranslated component 'CastHint'
            ActivatePersistentComponent(new SimpleAoeComponent(this, 14227u, HazardShape.Circle, 18f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 14228u, HazardShape.Circle, 18f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new BaitAwayComponent(this, HazardShape.Circle, 5f, 0f, actionId: 14234u, iconId: 0u, tetherId: 0u, isTankBuster: true));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 14235u, HazardShape.Cone, 65.4f, 0.785f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 14233u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
            ]));
        }
    }

    private sealed class DaphneModule : EncounterModule
    {
        public DaphneModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Stormblood/Foray/Hydatos/Daphne.cs
            // TODO(BMR-CUSTOM): Daphne: overrides CalculateModuleAIHints
            ActivatePersistentComponent(new SimpleAoeComponent(this, 15417u, HazardShape.Cone, 5f, 0.524f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new StackWithIconComponent(this, 62u, 15033u, 6f, durationSec: 4.9f));
            ActivatePersistentComponent(new Gaze(this, 15030u, invertLookAt: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 15027u, HazardShape.Rect, 50f, 3.5f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 15029u, HazardShape.Cross, 32f, 3.5f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 15025u, HazardShape.Circle, 8f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 15031u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
            ]));
        }
    }

    private sealed class BA4ProtoOzmaModule : EncounterModule
    {
        public BA4ProtoOzmaModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Stormblood/Foray/BaldesionArsenal/BA4ProtoOzma/BA4ProtoOzma.cs
            // TODO(BMR-CUSTOM): BA4ProtoOzma: overrides CalculateModuleAIHints
            // TODO(BMR-CUSTOM): BA4ProtoOzma: non-trivial state machine 'BA4ProtoOzmaStates'
            // TODO(BMR-CUSTOM): Holy: custom AddAIHints()
            // TODO(BMR-CUSTOM): AccelerationBomb: custom overrides on 'StayMove'
            // TODO(BMR-CUSTOM): Ozmaspheres: custom AddAIHints()
            // TODO(BMR-CUSTOM): MeteorBait: custom overrides on 'SpreadFromIcon'
            // TODO(BMR-CUSTOM): MeteorStack: custom overrides on 'StackWithIcon'
            // TODO(BMR-CUSTOM): ShootingStar: custom AddAIHints()
            // TODO(BMR-CUSTOM): BlackHole: untranslated component 'GenericTowersOpenWorld'
            // TODO(BMR-CUSTOM): AutoAttacksStar: custom Update()
            // TODO(BMR-CUSTOM): AutoAttacksPyramid: custom Update()
            // TODO(BMR-CUSTOM): AutoAttacksCube: untranslated component 'GenericBaitAway'
            // TODO(BMR-CUSTOM): TransitionAttacks: untranslated component 'GenericAOEs'
            ActivatePersistentComponent(new KnockbackComponent(this, 14249u, 3f, isRadial: true, ignoreImmunity: false, isDrawIn: false));
            ActivatePersistentComponent(new StayMoveComponent(this, pyreticStatusId: 1072u));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 14256u, HazardShape.Circle, 18f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SpreadFromIconComponent(this, 57u, 18f, durationSec: 8.9f, clearActionId: 14256u));
            ActivatePersistentComponent(new StackWithIconComponent(this, 62u, 14248u, 10f, durationSec: 5.1f));
            ActivatePersistentComponent(new KnockbackComponent(this, 14264u, 8f, isRadial: true, ignoreImmunity: false, isDrawIn: false));
            ActivatePersistentComponent(new BaitAwayComponent(this, HazardShape.Circle, 6f, 0f, actionId: 14255u, iconId: 0u, tetherId: 0u, isTankBuster: false));
        }
    }

    private sealed class CetoModule : EncounterModule
    {
        public CetoModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Stormblood/Foray/Hydatos/Ceto.cs
            // TODO(BMR-CUSTOM): Ceto: overrides CalculateModuleAIHints
            // TODO(BMR-CUSTOM): Petrattraction: untranslated component 'GenericKnockback'
            ActivatePersistentComponent(new SimpleAoeComponent(this, 15449u, HazardShape.Circle, 5f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 15453u, HazardShape.Rect, 12f, 4f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 15451u, HazardShape.Cone, 8f, 1.047f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 15470u, HazardShape.Circle, 7f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 15448u, HazardShape.Circle, 7f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 15471u, HazardShape.Cone, 12f, 1.047f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 15472u, HazardShape.Circle, 5f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 15468u, HazardShape.Circle, 18f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new Gaze(this, 15469u, invertLookAt: false));
            ActivatePersistentComponent(new Gaze(this, 15475u, invertLookAt: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.TankBuster, ActionId = 15466u, StatusId = 0u, Severity = 4, HintCode = "tankbuster" },
            ]));
        }
    }

    private sealed class ProvenanceWatcherModule : EncounterModule
    {
        public ProvenanceWatcherModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Stormblood/Foray/Hydatos/ProvenanceWatcher.cs
            // TODO(BMR-CUSTOM): AkhMorn: untranslated component 'GenericStackSpread'
            // TODO(BMR-CUSTOM): HotTailSecond: untranslated component 'GenericAOEs'
            // TODO(BMR-CUSTOM): Charybdis: untranslated component 'GenericAOEs'
            // TODO(BMR-CUSTOM): IceAndLevin: untranslated component 'GenericAOEs'
            // TODO(BMR-CUSTOM): Touchdown: untranslated component 'RaidwideInstant'
            ActivatePersistentComponent(new SimpleAoeComponent(this, 14999u, HazardShape.Rect, 77f, 8f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 15005u, HazardShape.Circle, 5f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 15344u, HazardShape.Rect, 52.5f, 5f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 15346u, HazardShape.Circle, 6.5f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 14992u, HazardShape.Rect, 100f, 13f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 15000u, HazardShape.Cone, 22f, 1.047f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new BaitAwayComponent(this, HazardShape.Circle, 3f, 0f, actionId: 15001u, iconId: 0u, tetherId: 0u, isTankBuster: true));
        }
    }

    private sealed class OvniModule : EncounterModule
    {
        public OvniModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Stormblood/Foray/Hydatos/Ovni.cs
            // TODO(BMR-CUSTOM): Ovni: overrides CalculateModuleAIHints
            // TODO(BMR-CUSTOM): IonShower: custom AddAIHints()
            ActivatePersistentComponent(new SimpleAoeComponent(this, 15431u, HazardShape.Circle, 6f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 14785u, HazardShape.Cone, 56f, 0.393f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 14786u, HazardShape.Circle, 8f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 14783u, HazardShape.Circle, 24f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 14784u, HazardShape.Donut, 40f, 5f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new KnockbackComponent(this, 14782u, 30f, isRadial: true, ignoreImmunity: false, isDrawIn: true));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Dispel, ActionId = 0u, StatusId = 1766u, Severity = 3, HintCode = "dispel" },
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 14790u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
            ]));
        }
    }

    private sealed class PhuaboModule : EncounterModule
    {
        public PhuaboModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Stormblood/Foray/Hydatos/Tristitia.cs
            // TODO(BMR-CUSTOM): Phuabo: custom Raw.Update in 'PhuaboStates'
            ActivatePersistentComponent(new SimpleAoeComponent(this, 14924u, HazardShape.Cone, 9f, 0.785f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
        }
    }

    private sealed class TristitiaModule : EncounterModule
    {
        public TristitiaModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Stormblood/Foray/Hydatos/Tristitia.cs
            // TODO(BMR-CUSTOM): TornadoIIAerogaIVDualCast: untranslated component 'GenericAOEs'
            ActivatePersistentComponent(new SimpleAoeComponent(this, 14921u, HazardShape.Cone, 11f, 0.785f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 14922u, HazardShape.Circle, 8f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 15911u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
                new CombatHintRule { Kind = CombatHintKind.Dispel, ActionId = 0u, StatusId = 1797u, Severity = 3, HintCode = "dispel" },
                new CombatHintRule { Kind = CombatHintKind.Dispel, ActionId = 0u, StatusId = 199u, Severity = 3, HintCode = "dispel" },
            ]));
        }
    }
}

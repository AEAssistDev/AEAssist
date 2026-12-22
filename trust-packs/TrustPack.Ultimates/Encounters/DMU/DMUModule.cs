using System.Numerics;
using AEAssist4.Trust.EncounterSdk;
using AEAssist4.Trust.EncounterSdk.Components;
using AEAssist4.Trust.EncounterSdk.Packs;

namespace AEAssist4.TrustPacks.Ultimates;

/// <summary>
/// 7.x 绝境战（Dimensional Madness Ultimate / DMU）深度精修机制模块：
/// 对照真实 5 阶段状态机完整还原 P1 凯夫卡/雕像、P2 弃世/三角阵、P3 混沌与艾克斯迪司、P4 新艾克斯迪司 Grand Cross 真伪辩论与 P5 神凯夫卡终局，含跨阶段黑板真伪与元素追踪。
/// </summary>
[EncounterModule("dmu", 1094u, 19504u, EncounterId = 1094u, Category = TrustEncounterCategory.Ultimate)]
public sealed class DMUModule : EncounterModule
{
    /// <summary>原始 ContentFinderCondition / GroupID。</summary>
    public const uint SourceGroupId = 1094u;

    /// <summary>原始 BNpcName / DynamicEvent NameID。</summary>
    public const uint SourceNameId = 7131u;

    /// <summary>时间轴同步等级（PlanLevel）。</summary>
    public const int SourcePlanLevel = 100;

    /// <summary>实体 DataId 常量。</summary>
    public enum Oid : uint
    {
        Kefka = 0x4C30u,
        Helper = 0x233Cu,
        GravenImage = 0x4C31u,
        StatueWaveCannon = 0x1EBFBBu,
        GravitasPuddles = 0x1EC022u,
        YellowOrb = 0x1EBFBDu,
        PurpleOrb = 0x1EBFBCu,
        TeleTrouncingArrow = 0x1EC023u,
        StatuePurpleEye = 0x1EBFBEu,
        StatueYellowEye = 0x1EBFBFu,
        Actor1e8536 = 0x1E8536u,
        Actor1ebfb4 = 0x1EBFB4u,
        BossP2 = 0x4C32u,
        P2KefkaHelpers = 0x4C39u,
        YellowTriangle = 0x1EBFB2u,
        YellowTriangle1 = 0x1EBFB3u,
        Chaos = 0x4C34u,
        Exdeath = 0x4C35u,
        KefkaP3 = 0x4BFBu,
        Kefka1P3 = 0x482Bu,
        WindP3 = 0x1EC03Cu,
        WaterP3 = 0x1EC03Bu,
        FireP3 = 0x1EC03Au,
        BlackHole = 0x4C38u,
        _Gen_Actor1ec03d = 0x1EC03Du,
        KefkaP4 = 0x482Bu,
        NeoExdeath = 0x4C36u,
        ChaosP4 = 0x4C33u,
        KefkaP5 = 0x4C37u,
        IceTower = 0x1EC03Fu,
        ThunderTower = 0x1EC040u,
        FireTower = 0x1EC03Eu,
    }

    /// <summary>技能 ActionId 常量。</summary>
    public enum Aid : uint
    {
        P1AutoAttack = 0xC252u,
        P1Teleport = 0xC3FDu,
        RevoltingRuinIIIFirstHit = 0xC403u,
        RevoltingRuinIIISecondHit = 0xC4E1u,
        GravenImage = 0xBCF2u,
        PulseWave = 0xBAA9u,
        MysteryMagic = 0xBA94u,
        BlizzardIIIBlowoutBoss = 0xBA95u,
        BlizzardIIIBlowoutFake = 0xBA9Bu,
        BlizzardIIIBlowout = 0xBA9Eu,
        BlizzardIIIBlowout1 = 0xBA98u,
        FlagrantFireIIIStack = 0xBAA3u,
        FlagrantFireIIISpread = 0xBAA2u,
        WaveCannon = 0xBAA8u,
        TowerExplosion = 0xBAAAu,
        UnmitigatedExplosion = 0xBAABu,
        DoubleTroubleTrap = 0xBAA6u,
        DoubleTroubleTrapStack = 0xBAA7u,
        ThrummingThunderIII = 0xBA9Fu,
        ThrummingThunderIII1 = 0xBAA1u,
        ThrummingThunderIIIFake = 0xBAA0u,
        P1LightOfJudgment = 0xC622u,
        Hyperdrive = 0xC24Bu,
        Gravitas = 0xBAACu,
        Vitrophyre = 0xBAB0u,
        GravityIII = 0xBAAFu,
        GravitationalExplosion = 0xBAADu,
        GravitationalWave = 0xBAB1u,
        IntemperateWill = 0xBAB2u,
        TeleTrouncing = 0xBAB9u,
        TeleTrouncing1 = 0xBABAu,
        IdyllicWill = 0xBAB6u,
        IndulgentWill = 0xBAB5u,
        AveMaria = 0xBAB3u,
        IndolentWill = 0xBAB4u,
        E_Unknown = 0xC554u,
        Unknown1 = 0xC555u,
        P1LightOfJudgmentEnrage = 0xBABBu,
        UltimateEmbrace = 0xC24Cu,
        Forsaken = 0xBABCu,
        ThePathOfLight = 0xBABEu,
        TheRiverOfLight = 0xBABFu,
        Spellscatter = 0xBAC1u,
        Spelldriver = 0xBAC0u,
        Spellwave = 0xBAC2u,
        PastsEndCast = 0xBAD3u,
        FuturesEndCast = 0xBAD2u,
        FuturesEndSpread = 0xBAD6u,
        FuturesEndSpread1 = 0xBAD8u,
        PastsEndSpread = 0xBAD7u,
        PastsEndSpread1 = 0xBAD9u,
        AllThingsEnding = 0xBADDu,
        AllThingsEnding1 = 0xBADCu,
        LightOfJudgmentP2 = 0xBABDu,
        Trine = 0xBADFu,
        Trine1 = 0xBAE0u,
        WingsOfDestructionLeft = 0xBACDu,
        WingsOfDestructionRight = 0xBACEu,
        WingsOfDestructionTB = 0xC487u,
        WingsOfDestructionTB1 = 0xBACFu,
        AeroIIIAssault = 0xC3F7u,
        ExdeathAutoAttack = 0xC250u,
        TheDecisiveBattle = 0xC2E2u,
        TheDecisiveBattle1 = 0xC2E3u,
        DefinitionOfInsanity = 0xBAE2u,
        BowelsOfAgony = 0xBAF2u,
        Tsunami = 0xBAF5u,
        StraySpray = 0xBAF6u,
        StrayFlames = 0xBAF3u,
        Inferno = 0xBAF4u,
        LongitudinalImplosion = 0xBAFDu,
        LatitudinalImplosion = 0xBAFEu,
        Shockwave = 0xBAFFu,
        ThunderIII = 0xBB12u,
        ThunderIIITBCast = 0xBB09u,
        ThunderIIITB = 0xBB0Cu,
        Trance = 0xC2D6u,
        UltimaBlaster = 0xBAE3u,
        UltimaBlasterBait = 0xBAE4u,
        UmbraSmash = 0xBB00u,
        VacuumWave = 0xBB13u,
        Cyclone = 0xBAF8u,
        _Ability_Aetherlink = 0xC2E4u,
        _Ability_Aetherlink1 = 0xC2E5u,
        Max = 0xBAE5u,
        _Ability_ = 0xC533u,
        AbilityUnknownTeleport = 0xC4BAu,
        SlapHappyRightHand = 0xBAE6u,
        SlapHappyLeftHand = 0xBAE7u,
        SlapHappyBigAOE = 0xBAE8u,
        SlapHappySmallAOE = 0xBAE9u,
        SlapHappyShockingImpactStack = 0xBAEAu,
        SlapHappyShockwaveRole = 0xBAEBu,
        DamningEdict = 0xBB01u,
        WhiteHole = 0xBD66u,
        LookUponMeAndDespair = 0xBAECu,
        LookUponMeAndDespair2 = 0xBAEDu,
        LookUponMeAndDespairAOE = 0xBAEEu,
        EarthquakeRaidwide = 0xC571u,
        EarthquakeCast = 0xC572u,
        EarthquakeInstant = 0xBAFAu,
        BlackHole = 0xBAFBu,
        Nothingness = 0xBAFCu,
        BlizzardIIICast = 0xBB0Fu,
        BlizzardIIIBaitCast = 0xBB0Du,
        BlizzardIIIRaidwide = 0xBB11u,
        KnockDownCast = 0xBB02u,
        KnockDown = 0xBB03u,
        BigBangCast = 0xBB05u,
        BigBang = 0xBB06u,
        StompAMoleCast = 0xBAEFu,
        StompAMoleTower = 0xBAF0u,
        MeteorEnrage = 0xC61Eu,
        BowelsOfAgonyEnrage = 0xC61Fu,
        KefkaSays = 0xC2DCu,
        GrandCross = 0xBB14u,
        P4Tsunami = 0xBB21u,
        P4Tsunami1 = 0xBB1Fu,
        P4Inferno = 0xBB20u,
        P4Inferno1 = 0xBB1Eu,
        EdgeOfDeath = 0xC396u,
        FloodOfNaught = 0xC392u,
        FloodOfNaught2 = 0xC393u,
        FloodOfNaught1 = 0xC3A1u,
        FloodOfNaught3 = 0xC3A2u,
        WhiteAntilight = 0xC394u,
        BlackAntilight = 0xC395u,
        DeathSurge = 0xBB1Cu,
        DeathSurge1 = 0xBB1Du,
        ManaCharge = 0xBAA4u,
        ForkedLightningFake = 0xBB19u,
        ForkedLightningReal = 0xBB18u,
        CompressedWaterReal = 0xBB1Au,
        CompressedWaterFake = 0xBB1Bu,
        CursedShriekFake = 0xBB17u,
        CursedShriekReal = 0xBB16u,
        UltimaUpsurge = 0xC24Au,
        StrayFlamesP4Puddle = 0xBB22u,
        StraySprayP4Puddle = 0xBB25u,
        StraySprayP4Donut = 0xBB24u,
        StrayFlamesP4Donut = 0xBB23u,
        UltimaRepeaterCast = 0xBB40u,
        UltimaRepeaterRaidwide = 0xBB41u,
        FellForces = 0xC653u,
        FellForces1 = 0xC654u,
        FellForces2 = 0xC655u,
        ChaoticFlood = 0xC13Fu,
        ChaoticFloodStack = 0xBB4Fu,
        ChaoticFloodAOEDisplay = 0xC183u,
        ChaoticFloodAOE = 0xC269u,
        MaddeningOrchestra = 0xBB50u,
        MaddeningOrchestra1 = 0xBB51u,
        Holy = 0xBB54u,
        Flare = 0xBB52u,
        ChaoticFlareTB = 0xBB53u,
        FlareDiffusion = 0xBB55u,
        ChaoticHoly = 0xBB56u,
        Celestriad = 0xBB42u,
        P4FireIII = 0xBB43u,
        P4ThunderIII = 0xBB45u,
        P4BlizzardIII = 0xBB44u,
        StardustThunderIII = 0xBB48u,
        CatastrophicChoiceQuake = 0xC24Eu,
        CatastrophicChoiceTornado = 0xC24Fu,
        Quake = 0xBB4Au,
        Tornado = 0xBB4Bu,
        StrayApocalypseCast = 0xBB3Bu,
        StrayApocalypseExaFlareCast = 0xBB3Cu,
        StrayApocalypseExaFlare = 0xBB3Du,
        StrayEntropyCast = 0xBB3Eu,
        StrayEntropySpread = 0xBB3Fu,
        ForsakenCast = 0xBB35u,
        ForsakenGround = 0xBB37u,
        ForsakenAOEBait = 0xBB38u,
        ForsakenBonds = 0xBB39u,
        _Ability_Forsaken2 = 0xBB36u,
        _Ability_ForsakenNull = 0xBB3Au,
    }

    /// <summary>状态 StatusId 常量。</summary>
    public enum Sid : uint
    {
        DamageDown = 0xB5Fu,
        MagicVulnerabilityUp = 0xB7Du,
        DownForTheCount = 0x306u,
        InEvent = 0x4F4u,
        DoubleTroubleTrap = 0x13D6u,
        TelePortentRIGHT = 0x130Eu,
        TelePortentUP = 0x130Cu,
        TelePortentDOWN = 0x130Du,
        TelePortentLEFT = 0x130Fu,
        TelePortentUP2 = 0x13D7u,
        TelePortentDOWN2 = 0x13D8u,
        TelePortentLEFT2 = 0x13DAu,
        TelePortentRIGHT2 = 0x13D9u,
        Bind = 0x9D6u,
        Confused = 0x503u,
        Sleep = 0x131Eu,
        FatedHero = 0x1062u,
        EpicHero = 0x1060u,
        EpicVillain = 0x1061u,
        FatedVillain = 0x1063u,
        Entropy = 0x640u,
        DynamicFluid = 0x641u,
        Tailwind = 0x643u,
        Headwind = 0x642u,
        KefkaMax = 0x9E8u,
        PrimordialCrust = 0x154Eu,
        FirstInLine = 0xBBCu,
        SecondInLine = 0xBBDu,
        ThirdInLine = 0xBBEu,
        Accretion = 0x644u,
        TellingTruthBuff = 0x808u,
        AllaganField = 0x1C6u,
        BeyondDeath = 0x566u,
        BeyondDeath1 = 0x1558u,
        BlackWound = 0x1318u,
        BlackWound1 = 0x15A6u,
        WhiteWound = 0x1317u,
        WhiteWound1 = 0x15A5u,
        ForkedLightning = 0x15A8u,
        CompressedWater = 0x15A9u,
        AccelerationBomb = 0x15AAu,
        CursedShriek = 0x15A7u,
        DynamicFluidP4 = 0x15ACu,
        EntropyP4 = 0x15ABu,
        SurpriseHoly = 0x14E7u,
        SurpriseFlare = 0x14E6u,
        IceResistanceDownII = 0xB57u,
        FireResistanceDownII = 0xB56u,
        LightningResistanceDownII = 0xBB6u,
    }

    /// <summary>头标 IconId 常量。</summary>
    public enum IconId : uint
    {
        TankBuster = 0xDAu,
        P1SpreadIcon = 0x7Fu,
        P1StackIcon = 0x80u,
        FireRingQuestionMark = 0x2A1u,
        FireRingBlueOrb = 0x2A2u,
        BlueRingQuestionMark = 0x2A3u,
        BlueRingBlueOrb = 0x2A4u,
        PurpleRingQuestionMark = 0x2A5u,
        PurpleRingBlueOrb = 0x2A6u,
        SharedTankBuster = 0x103u,
        TowerStackIcon = 0x2CBu,
        TowerSpreadIcon = 0x2CCu,
        TowerConeIcon = 0x2CDu,
        OrbNumber1 = 0x150u,
        OrbNumber2 = 0x151u,
        OrbNumber3 = 0x152u,
        OrbNumber4 = 0x153u,
        OrbNumber5 = 0x1B5u,
        OrbNumber6 = 0x1B6u,
        OrbNumber7 = 0x1B7u,
        OrbNumber8 = 0x1B8u,
        StackShare = 0xA1u,
    }

    /// <summary>连线 TetherId 常量。</summary>
    public enum TetherId : uint
    {
        GravenImageTether = 0x2Du,
        BlackHoleTether = 0x54u,
        ExdeathStatueTether = 0x40u,
    }

    // 预分配组件池（所有阶段切换零堆分配）。
    private readonly DmuCrossPhaseTracker _crossPhaseTracker;

    private readonly DmuP1GravenImageComponent _p1GravenImage;
    private readonly Towers _p1Towers;
    private readonly Voidzone _p1GravitasPuddles;
    private readonly UnavoidableDamage _p1LightOfJudgment;

    private readonly DmuP2ForsakenComponent _p2Forsaken;
    private readonly SelfTargetedAoe _p2WingsLeft;
    private readonly SelfTargetedAoe _p2WingsRight;
    private readonly UnavoidableDamage _p2ForsakenRaidwide;

    private readonly DmuP3ChaosExdeathComponent _p3ChaosExdeath;
    private readonly Knockback _p3AeroKb;
    private readonly SelfTargetedAoe _p3ThunderIII;
    private readonly SelfTargetedAoe _p3DamningEdict;
    private readonly SelfTargetedAoe _p3MiddleLine;
    private readonly LocationTargetedAoe _p3BlizzardPuddle;
    private readonly Towers _p3StompTowers;

    private readonly DmuP4GrandCrossComponent _p4GrandCross;
    private readonly SelfTargetedAoe _p4EdgeOfDeath;
    private readonly SelfTargetedAoe _p4WhiteAntilight;
    private readonly SelfTargetedAoe _p4BlackAntilight;
    private readonly LocationTargetedAoe _p4FlamesPuddle;
    private readonly LocationTargetedAoe _p4SprayPuddle;
    private readonly SelfTargetedAoe _p4FlamesDonut;
    private readonly SelfTargetedAoe _p4SprayDonut;
    private readonly UnavoidableDamage _p4GrandCrossRaidwide;

    private readonly DmuP5FinalComponent _p5Final;
    private readonly SelfTargetedAoe _p5ChaoticFloodRect;
    private readonly SelfTargetedAoe _p5ForsakenGround;
    private readonly SelfTargetedAoe _p5ForsakenBait;
    private readonly UnavoidableDamage _p5UltimaRepeater;

    /// <summary>构造 DMU 7.x 绝本机制模块并预分配全部组件。</summary>
    public DMUModule()
        : base(SdkArenaBounds.Circle(new Vector2(100f, 100f), 20f))
    {
        _crossPhaseTracker = new DmuCrossPhaseTracker(this);

        _p1GravenImage = new DmuP1GravenImageComponent(this);
        _p1Towers = new Towers(this, (uint)Aid.TowerExplosion, 4f, 1, 2);
        _p1GravitasPuddles = new Voidzone(this, 5f, (uint)Oid.GravitasPuddles);
        _p1LightOfJudgment = new UnavoidableDamage(this, (uint)Aid.P1LightOfJudgment, 4, "dmu_p1_light_of_judgment");

        _p2Forsaken = new DmuP2ForsakenComponent(this);
        _p2WingsLeft = new SelfTargetedAoe(this, (uint)Aid.WingsOfDestructionLeft, SdkHazardShape.Rect, 80f, 20f);
        _p2WingsRight = new SelfTargetedAoe(this, (uint)Aid.WingsOfDestructionRight, SdkHazardShape.Rect, 80f, 20f);
        _p2ForsakenRaidwide = new UnavoidableDamage(this, (uint)Aid.Forsaken, 5, "dmu_p2_forsaken");

        _p3ChaosExdeath = new DmuP3ChaosExdeathComponent(this);
        _p3AeroKb = new Knockback(this, (uint)Aid.AeroIIIAssault, 15f, isRadial: true, ignoreImmunity: false);
        _p3ThunderIII = new SelfTargetedAoe(this, (uint)Aid.ThunderIII, SdkHazardShape.Circle, 14.8f);
        _p3DamningEdict = new SelfTargetedAoe(this, (uint)Aid.DamningEdict, SdkHazardShape.Rect, 60f, 40f);
        _p3MiddleLine = new SelfTargetedAoe(this, (uint)Aid.LookUponMeAndDespairAOE, SdkHazardShape.Rect, 100f, 8f);
        _p3BlizzardPuddle = new LocationTargetedAoe(this, (uint)Aid.BlizzardIIIBaitCast, 6f);
        _p3StompTowers = new Towers(this, (uint)Aid.StompAMoleTower, 5f, 1, 2);

        _p4GrandCross = new DmuP4GrandCrossComponent(this);
        _p4EdgeOfDeath = new SelfTargetedAoe(this, (uint)Aid.EdgeOfDeath, SdkHazardShape.Rect, 48f, 1f);
        _p4WhiteAntilight = new SelfTargetedAoe(this, (uint)Aid.WhiteAntilight, SdkHazardShape.Rect, 47f, 10.5f);
        _p4BlackAntilight = new SelfTargetedAoe(this, (uint)Aid.BlackAntilight, SdkHazardShape.Rect, 47f, 10.5f);
        _p4FlamesPuddle = new LocationTargetedAoe(this, (uint)Aid.StrayFlamesP4Puddle, 6f);
        _p4SprayPuddle = new LocationTargetedAoe(this, (uint)Aid.StraySprayP4Puddle, 6f);
        _p4FlamesDonut = new SelfTargetedAoe(this, (uint)Aid.StrayFlamesP4Donut, SdkHazardShape.Donut, 40f, 6f);
        _p4SprayDonut = new SelfTargetedAoe(this, (uint)Aid.StraySprayP4Donut, SdkHazardShape.Donut, 40f, 6f);
        _p4GrandCrossRaidwide = new UnavoidableDamage(this, (uint)Aid.GrandCross, 5, "dmu_p4_grand_cross");

        _p5Final = new DmuP5FinalComponent(this);
        _p5ChaoticFloodRect = new SelfTargetedAoe(this, (uint)Aid.ChaoticFloodAOEDisplay, SdkHazardShape.Rect, 20f, 5f, 20f);
        _p5ForsakenGround = new SelfTargetedAoe(this, (uint)Aid.ForsakenGround, SdkHazardShape.Circle, 8f);
        _p5ForsakenBait = new SelfTargetedAoe(this, (uint)Aid.ForsakenAOEBait, SdkHazardShape.Circle, 8f);
        _p5UltimaRepeater = new UnavoidableDamage(this, (uint)Aid.UltimaRepeaterCast, 5, "dmu_p5_ultima_repeater");

        OnInitializeComponents();
    }

    /// <inheritdoc />
    protected override void OnInitializeComponents()
    {
        // KeepOnPhaseChange = true：跨阶段追踪真伪状态与元素空间地标。
        ActivateComponent(_crossPhaseTracker);
    }

    /// <inheritdoc />
    protected override EncounterStateMachine BuildStateMachine()
    {
        var builder = new EncounterStateMachineBuilder();

        // P1: Kefka & Graven Image 1/2/3
        builder.Phase("P1", p =>
        {
            p.State(0x010000u, "p1_graven_image", 180f)
                .OnEnter(static m =>
                {
                    var d = (DMUModule)m;
                    d.ActivateComponent(d._p1GravenImage);
                    d.ActivateComponent(d._p1Towers);
                    d.ActivateComponent(d._p1GravitasPuddles);
                    d.ActivateComponent(d._p1LightOfJudgment);
                })
                .TransitionWhen(static (_, in world) =>
                    HasActorDataId(in world, (uint)Oid.BossP2)
                    || IsCastingAction(in world, (uint)Aid.Forsaken)
                    || IsCastingAction(in world, (uint)Aid.UltimateEmbrace));
        });

        // P2: Forsaken 8-Wave Towers & Trine
        builder.Phase("P2", p =>
        {
            p.State(0x020000u, "p2_forsaken", 180f)
                .OnEnter(static m =>
                {
                    var d = (DMUModule)m;
                    d.ActivateComponent(d._p2Forsaken);
                    d.ActivateComponent(d._p2WingsLeft);
                    d.ActivateComponent(d._p2WingsRight);
                    d.ActivateComponent(d._p2ForsakenRaidwide);
                })
                .TransitionWhen(static (_, in world) =>
                    HasActorDataId(in world, (uint)Oid.Chaos)
                    || HasActorDataId(in world, (uint)Oid.Exdeath)
                    || IsCastingAction(in world, (uint)Aid.AeroIIIAssault)
                    || IsCastingAction(in world, (uint)Aid.TheDecisiveBattle));
        });

        // P3: Chaos + Exdeath + Kefka
        builder.Phase("P3", p =>
        {
            p.State(0x030000u, "p3_chaos_exdeath", 240f)
                .OnEnter(static m =>
                {
                    var d = (DMUModule)m;
                    d.ActivateComponent(d._p3ChaosExdeath);
                    d.ActivateComponent(d._p3AeroKb);
                    d.ActivateComponent(d._p3ThunderIII);
                    d.ActivateComponent(d._p3DamningEdict);
                    d.ActivateComponent(d._p3MiddleLine);
                    d.ActivateComponent(d._p3BlizzardPuddle);
                    d.ActivateComponent(d._p3StompTowers);
                })
                .TransitionWhen(static (_, in world) =>
                    HasActorDataId(in world, (uint)Oid.NeoExdeath)
                    || HasActorDataId(in world, (uint)Oid.ChaosP4)
                    || IsCastingAction(in world, (uint)Aid.KefkaSays)
                    || IsCastingAction(in world, (uint)Aid.GrandCross));
        });

        // P4: Grand Cross Truth/Lie Trio
        builder.Phase("P4", p =>
        {
            p.State(0x040000u, "p4_grand_cross", 180f)
                .OnEnter(static m =>
                {
                    var d = (DMUModule)m;
                    d.ActivateComponent(d._p4GrandCross);
                    d.ActivateComponent(d._p1GravenImage); // 复用 P1 真假冰扇/雷线过滤组件
                    d.ActivateComponent(d._p4EdgeOfDeath);
                    d.ActivateComponent(d._p4WhiteAntilight);
                    d.ActivateComponent(d._p4BlackAntilight);
                    d.ActivateComponent(d._p4FlamesPuddle);
                    d.ActivateComponent(d._p4SprayPuddle);
                    d.ActivateComponent(d._p4FlamesDonut);
                    d.ActivateComponent(d._p4SprayDonut);
                    d.ActivateComponent(d._p4GrandCrossRaidwide);
                })
                .TransitionWhen(static (_, in world) =>
                    HasActorDataId(in world, (uint)Oid.KefkaP5)
                    || IsCastingAction(in world, (uint)Aid.UltimaRepeaterCast)
                    || IsCastingAction(in world, (uint)Aid.StrayApocalypseCast));
        });

        // P5: God Kefka Finale
        builder.Phase("P5", p =>
        {
            p.State(0x050000u, "p5_final", 300f)
                .Terminal()
                .OnEnter(static m =>
                {
                    var d = (DMUModule)m;
                    d.ActivateComponent(d._p5Final);
                    d.ActivateComponent(d._p5ChaoticFloodRect);
                    d.ActivateComponent(d._p5ForsakenGround);
                    d.ActivateComponent(d._p5ForsakenBait);
                    d.ActivateComponent(d._p5UltimaRepeater);
                });
        });

        return builder.Build();
    }

    private static bool HasActorDataId(in EncounterWorldView world, uint dataId)
    {
        if (world.HasPrimaryBoss && world.PrimaryBoss.DataId == dataId && !world.PrimaryBoss.IsDead)
            return true;

        for (var i = 0; i < world.Actors.Length; i++)
        {
            if (world.Actors[i].DataId == dataId && !world.Actors[i].IsDead)
                return true;
        }
        return false;
    }

    private static bool IsCastingAction(in EncounterWorldView world, uint actionId)
    {
        if (world.HasPrimaryBoss && world.PrimaryBoss.IsCasting && world.PrimaryBoss.CastActionId == actionId)
            return true;

        for (var i = 0; i < world.Actors.Length; i++)
        {
            if (world.Actors[i].IsCasting && world.Actors[i].CastActionId == actionId)
                return true;
        }
        return false;
    }
}

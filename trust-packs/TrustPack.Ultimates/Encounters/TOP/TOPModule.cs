using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Trust.EncounterSdk;
using AEAssist4.Trust.EncounterSdk.Components;
using AEAssist4.Trust.EncounterSdk.Packs;

namespace AEAssist4.TrustPacks.Ultimates;

/// <summary>
/// 绝欧米茄（The Omega Protocol / TOP）深度精修机制模块：
/// 覆盖 P1 循环程序/龙神（含跨阶段 63s 疾跑预留与穿尾 ActionEffect 实测解封）、P2 协同程序（○×△□ + Mid/Remote Glitch 距离带）、
/// P3 你好世界 4 轮闭环传染展开、P4 波动炮、P5 跨阶段 Dynamis 黑板追踪三连运动会与 P6 阿尔法欧米茄。
/// </summary>
[EncounterModule("top", 1122u, 15708u, EncounterId = 908u, Category = TrustEncounterCategory.Ultimate)]
public sealed class TOPModule : EncounterModule
{
    /// <summary>原始 ContentFinderCondition / GroupID。</summary>
    public const uint SourceGroupId = 908u;

    /// <summary>原始 BNpcName / DynamicEvent NameID。</summary>
    public const uint SourceNameId = 12256u;

    /// <summary>时间轴同步等级（PlanLevel）。</summary>
    public const int SourcePlanLevel = 90;

    /// <summary>攻略预设：国服莫古力主流（默认）。</summary>
    public const string PresetCnMoogle = "cn-moogle";

    /// <summary>攻略预设：国服野队主流。</summary>
    public const string PresetCnWild = "cn-wild";

    /// <summary>攻略预设：日服 Game8。</summary>
    public const string PresetJpGame8 = "jp-game8";

    /// <summary>攻略选项键：P1 循环程序踩塔与连线优先级。</summary>
    public const string OptP1LooperPriority = "p1.looper_priority";

    /// <summary>攻略选项键：P2 协同程序远近线符号交换方式。</summary>
    public const string OptP2PsGlitchSwap = "p2.ps_glitch_swap";

    /// <summary>攻略选项键：P5 Sigma 踩塔排序基准。</summary>
    public const string OptP5SigmaTowers = "p5.sigma_towers";

    private static readonly PartyPosition[] PriorityHealerBookends =
    [
        PartyPosition.H1, PartyPosition.MT, PartyPosition.ST, PartyPosition.D1,
        PartyPosition.D2, PartyPosition.D3, PartyPosition.D4, PartyPosition.H2
    ];

    private static readonly PartyPosition[] PriorityStandardRoles =
    [
        PartyPosition.MT, PartyPosition.ST, PartyPosition.H1, PartyPosition.H2,
        PartyPosition.D1, PartyPosition.D2, PartyPosition.D3, PartyPosition.D4
    ];

    /// <summary>实体 DataId 常量。</summary>
    public enum Oid : uint
    {
        Boss = 0x3D5Cu,
        Helper = 0x233Cu,
        OpticalUnit = 0x3D64u,
        Tower1 = 0x1EB83Cu,
        Tower2 = 0x1EB83Du,
        Tower3 = 0x1EB83Eu,
        OmegaM = 0x3D60u,
        OmegaF = 0x3D61u,
        OmegaMHelper = 0x3D62u,
        OmegaFHelper = 0x3D63u,
        BossP3 = 0x3D65u,
        LeftArmUnit = 0x3D66u,
        RightArmUnit = 0x3D67u,
        P3IntermissionVoidzone = 0x1EB821u,
        BossP5 = 0x3D68u,
        OmegaMP5 = 0x3D69u,
        OmegaFP5 = 0x3D6Au,
        RearPowerUnit = 0x3D6Bu,
        BeetleHelper = 0x3D6Cu,
        FinalHelper = 0x394Du,
        RocketPunch1 = 0x3D5Du,
        RocketPunch2 = 0x3D5Eu,
        IntermissionAlpha = 0x3E75u,
        IntermissionOmegaF = 0x3E76u,
        BossP6 = 0x3D6Du,
        CosmoMeteor = 0x3D6Eu,
        CosmoComet = 0x3D6Fu,
    }

    /// <summary>技能 ActionId 常量。</summary>
    public enum Aid : uint
    {
        AutoAttackP1 = 0x7BFDu,
        ProgramLoop = 0x7B03u,
        StorageViolation1 = 0x7B04u,
        StorageViolationObliteration = 0x7B06u,
        Blaster = 0x7B07u,
        BlasterRepeat = 0x7B08u,
        BlasterLast = 0x7B09u,
        BlasterAOE = 0x7B0Au,
        Pantokrator = 0x7B0Bu,
        BallisticImpact = 0x7B0Cu,
        FlameThrowerFirst = 0x7B0Du,
        FlameThrowerRest = 0x7E70u,
        GuidedMissileKyrios = 0x7B0Eu,
        CondensedWaveCannonKyrios = 0x7B0Fu,
        DiffuseWaveCannonKyrios = 0x7B10u,
        WaveCannonKyrios = 0x7B11u,
        AtomicRay = 0x7AF8u,
        AutoAttackM = 0x7BFEu,
        AutoAttackF = 0x7BFFu,
        FirewallM = 0x7B40u,
        FirewallF = 0x7B41u,
        SolarRayM = 0x7E6Au,
        SolarRayF = 0x7E6Bu,
        PartySynergyM = 0x7B3Eu,
        PartySynergyF = 0x7B3Fu,
        SubjectSimulationF = 0x7B1Bu,
        SubjectSimulationM = 0x7B1Cu,
        BeyondStrength = 0x7B25u,
        EfficientBladework = 0x7B26u,
        SuperliminalSteel = 0x7B2Au,
        SuperliminalSteelL = 0x7B2Bu,
        SuperliminalSteelR = 0x7B2Cu,
        OptimizedBlizzard = 0x7B2Du,
        OptimizedFire = 0x7B2Fu,
        OpticalLaser = 0x7B21u,
        Discharger = 0x7B2Eu,
        Spotlight = 0x7B30u,
        AnimationGrayishM = 0x7B14u,
        AnimationGrayishF = 0x7B15u,
        AnimationDisappearM = 0x7B16u,
        AnimationDisappearF = 0x7B17u,
        AnimationSwapFM = 0x7B1Du,
        AnimationSwapMF = 0x7B1Eu,
        AnimationReappearM = 0x7B1Fu,
        AnimationReappearF = 0x7B20u,
        SyntheticShield = 0x7E71u,
        LimitlessSynergyM = 0x7B38u,
        LimitlessSynergyF = 0x7B39u,
        TeleportM = 0x7B42u,
        TeleportF = 0x7B43u,
        OptimizedPassageOfArms = 0x7B44u,
        OptimizedSagittariusArrow = 0x7B33u,
        OptimizedBladedanceM = 0x7B34u,
        OptimizedBladedanceF = 0x7B35u,
        OptimizedBladedanceMVisual = 0x7B36u,
        OptimizedBladedanceFVisual = 0x7B37u,
        OptimizedBladedanceAOE = 0x7F75u,
        BeyondDefense = 0x7B27u,
        BeyondDefenseAOE = 0x7B28u,
        PilePitch = 0x7B29u,
        OptimizedMeteor = 0x7B31u,
        OptimizedMeteorAOE = 0x7B32u,
        CosmoMemoryM = 0x7B22u,
        CosmoMemoryF = 0x7B23u,
        CosmoMemoryAOE = 0x7B24u,
        LaserShower = 0x7B45u,
        DieM = 0x7B12u,
        DieF = 0x7B13u,
        IntermissionTeleportM = 0x7B49u,
        IntermissionTeleportF = 0x7B4Au,
        IntermissionMergeStart = 0x7B4Bu,
        IntermissionMergeEnd = 0x7B4Cu,
        AutoAttackP3 = 0x7C00u,
        TeleportP3 = 0x7B46u,
        WaveRepeater1 = 0x7B4Fu,
        WaveRepeater2 = 0x7B50u,
        WaveRepeater3 = 0x7B51u,
        WaveRepeater4 = 0x7B52u,
        SniperCannon = 0x7B53u,
        HighPoweredSniperCannon = 0x7B54u,
        ColossalBlow = 0x7B4Eu,
        HelloWorld = 0x7B55u,
        LatentDefect = 0x7B6Fu,
        HWRedTowerExpireWipe = 0x7B5Du,
        HWBlueTowerExpireWipe = 0x7B5Eu,
        HWRedTower = 0x7B5Fu,
        HWBlueTower = 0x7B60u,
        HWRedTowerUnsoakedWipe = 0x7B61u,
        HWBlueTowerUnsoakedWipe = 0x7B62u,
        HWStack = 0x7B56u,
        HWDefamation = 0x7B57u,
        HWStackExpireFail = 0x7B58u,
        HWDefamationExpireFail = 0x7B59u,
        HWRedRot = 0x7B5Au,
        HWBlueRot = 0x7B5Bu,
        HWTetherBreak = 0x7B63u,
        HWTetherFail = 0x7EF9u,
        CriticalError = 0x7B64u,
        OversampledWaveCannonR = 0x7B6Bu,
        OversampledWaveCannonL = 0x7B6Cu,
        OversampledWaveCannonAOE = 0x7B6Du,
        IonEfflux = 0x7B48u,
        P3End = 0x7B47u,
        P4Begin = 0x7B7Au,
        P4WaveCannonStackTarget = 0x5779u,
        P4WaveCannonProtean = 0x7B7Eu,
        P4WaveCannonStack = 0x7B7Fu,
        P4WaveCannonProteanAOE = 0x7B80u,
        P4WaveCannonVisualStart = 0x7B81u,
        P4WaveCannonVisual1 = 0x7B82u,
        P4WaveCannonVisual2 = 0x7F16u,
        P4WaveCannonVisual3 = 0x7B83u,
        P4WaveCannonVisual4 = 0x7B84u,
        BlueScreen = 0x7B7Bu,
        BlueScreenAOE = 0x7B7Cu,
        BlueScreenFail = 0x7B7Du,
        AutoAttackP5M = 0x7C01u,
        AutoAttackP5F = 0x7C02u,
        P5AppearM = 0x7B85u,
        P5AppearF = 0x7B86u,
        P5SolarRayM = 0x81ACu,
        P5SolarRayF = 0x81ADu,
        P5SolarRayMSecond = 0x7B01u,
        P5SolarRayFSecond = 0x7B02u,
        RunMiDeltaVersion = 0x7B88u,
        PeripheralSynthesis = 0x7B8Cu,
        ArchivePeripheral = 0x7F76u,
        DeltaExplosion = 0x7AFAu,
        DeltaUnmitigatedExplosion = 0x7AFBu,
        DeltaHyperPulseFirst = 0x7B70u,
        DeltaHyperPulseRest = 0x7B71u,
        DeltaOversampledWaveCannonR = 0x7B96u,
        DeltaOversampledWaveCannonL = 0x7B97u,
        SwivelCannonR = 0x7B94u,
        SwivelCannonL = 0x7B95u,
        HelloWorldWipe = 0x7B8Bu,
        HelloNearWorld = 0x7B89u,
        HelloNearWorldJump = 0x7B8Au,
        HelloDistantWorld = 0x8110u,
        HelloDistantWorldJump = 0x8111u,
        RunMiSigmaVersion = 0x8014u,
        SigmaSubjectSimulationF = 0x7F2Fu,
        SigmaProgramLoop = 0x7B98u,
        SigmaHyperPulse = 0x7B72u,
        SigmaWaveCannon = 0x7B73u,
        SigmaWaveCannonAOE = 0x7B74u,
        SigmaAnimationSwap = 0x7F30u,
        StorageViolation2 = 0x7B05u,
        RearLasersFirst = 0x7B8Fu,
        RearLasersRest = 0x7B90u,
        RunMiOmegaVersion = 0x8015u,
        OmegaDiffuseWaveCannonFront = 0x7B9Bu,
        OmegaDiffuseWaveCannonSides = 0x7B9Cu,
        OmegaDiffuseWaveCannonRepeatFront = 0x7B77u,
        OmegaDiffuseWaveCannonRepeatSides = 0x7B78u,
        OmegaDiffuseWaveCannonAOE = 0x7B79u,
        OmegaBlaster = 0x7E76u,
        OmegaBlasterVisual = 0x7B99u,
        OmegaBlasterAOE = 0x7E75u,
        BlindFaith = 0x7B87u,
        BlindFaithSuccess = 0x7F72u,
        BlindFaithFail = 0x7F73u,
        P6CosmoMemory = 0x7BA1u,
        AutoAttackP6 = 0x7C03u,
        FlashGale = 0x7DDFu,
        CosmoArrow = 0x7BA2u,
        CosmoArrowFirst = 0x7BA3u,
        CosmoArrowRest = 0x7BA4u,
        CosmoArrowInhale = 0x7E51u,
        CosmoDive = 0x7BA6u,
        CosmoDiveTankbuster = 0x7BA7u,
        CosmoDiveStack = 0x7BA8u,
        UnlimitedWaveCannon = 0x7BACu,
        P6WaveCannonExaflareFirst = 0x7BADu,
        P6WaveCannonExaflareRest = 0x7BAEu,
        P6WaveCannonPuddle = 0x7BAFu,
        P6WaveCannonProtean = 0x7BA9u,
        P6WaveCannonWildCharge = 0x7BAAu,
        P6WaveCannonProteanAOE = 0x7BABu,
        CosmoMeteor = 0x7BB0u,
        CosmoMeteorAOE = 0x7BB2u,
        CosmoMeteorSpread = 0x7FBBu,
        CosmoMeteorCometEnrage = 0x7BB5u,
        CosmoMeteorStack = 0x7BB3u,
        CosmoMeteorFlare = 0x7BB4u,
        CosmoMeteorVisualEnd = 0x7BB1u,
        MagicNumber = 0x7BB6u,
        RunMi = 0x7BA0u,
    }

    /// <summary>状态 StatusId 常量。</summary>
    public enum Sid : uint
    {
        InLine1 = 0xBBCu,
        InLine2 = 0xBBDu,
        InLine3 = 0xBBEu,
        InLine4 = 0xD7Bu,
        MidGlitch = 0xD63u,
        RemoteGlitch = 0xD64u,
        SniperCannonFodder = 0xD61u,
        HighPoweredSniperCannonFodder = 0xD62u,
        Invincibility = 0x29Fu,
        OmegaF = 0x68Bu,
        OmegaM = 0xD7Eu,
        PacketFilterM = 0xDABu,
        PacketFilterF = 0xDACu,
        HWPrepStack = 0xD6Cu,
        HWPrepDefamation = 0xD6Du,
        HWPrepRedRot = 0xD6Eu,
        HWPrepBlueRot = 0xD6Fu,
        HWPrepLocalTether = 0xDAFu,
        HWPrepRemoteTether = 0xD71u,
        HWStack = 0xDC4u,
        HWDefamation = 0xDC5u,
        HWRedRot = 0xDC6u,
        HWBlueRot = 0xD65u,
        HWLocalTether = 0xDC9u,
        HWRemoteTether = 0xDCAu,
        HWNeedDefamation = 0xDC7u,
        HWNeedStack = 0xD6Au,
        HWRedTower = 0xDC8u,
        HWBlueTower = 0xD6Bu,
        HWImmuneStack = 0xD66u,
        HWImmuneDefamation = 0xD67u,
        HWImmuneRedRot = 0xD68u,
        HWImmuneBlueRot = 0xD69u,
        OversampledWaveCannonLoadingR = 0xD7Cu,
        OversampledWaveCannonLoadingL = 0xD7Du,
        HelloNearWorld = 0xD72u,
        HelloDistantWorld = 0xD73u,
        QuickeningDynamis = 0xD74u,
    }

    /// <summary>头标 IconId 常量。</summary>
    public enum IconId : uint
    {
        WaveCannonKyrios = 0x17u,
        SolarRay = 0x157u,
        PartySynergyCircle = 0x1A0u,
        PartySynergyTriangle = 0x1A1u,
        PartySynergySquare = 0x1A2u,
        PartySynergyCross = 0x1A3u,
        Spotlight = 0x64u,
        OptimizedMeteor = 0x15Au,
        RotateCW = 0x9Cu,
        RotateCCW = 0x9Du,
        SigmaWaveCannon = 0xF4u,
    }

    /// <summary>连线 TetherId 常量。</summary>
    public enum TetherId : uint
    {
        Blaster = 0x59u,
        PartySynergy = 0xDEu,
        OptimizedBladedance = 0x54u,
        HWPrepLocalTether = 0xC8u,
        HWPrepRemoteTether = 0xC9u,
        HWLocalTether = 0xE0u,
        HWRemoteTether = 0xE1u,
        SigmaHyperPulse = 0x11u,
    }

    // 预分配组件池（所有阶段切换零堆分配）。
    private readonly TopDynamisTracker _dynamisTracker;
    private readonly TopP1ProgramLoopComponent _p1Looper;
    private readonly TopP1PantokratorComponent _p1Pantokrator;
    private readonly BaitAway _p1DiffuseWaveCannon;
    private readonly BaitAway _p1WaveCannonKyrios;

    private readonly TopP2PartySynergyComponent _p2Synergy;
    private readonly BaitAway _p2SolarRayM;
    private readonly BaitAway _p2SolarRayF;
    private readonly SelfTargetedAoe _p2SagittariusArrow;
    private readonly UnavoidableDamage _p2CosmoMemory;

    private readonly ConcentricAoes _p3WaveRepeater;
    private readonly SelfTargetedAoe _p3ColossalBlow;
    private readonly Voidzone _p3Voidzone;
    private readonly TopP3HelloWorldComponent _p3HelloWorld;
    private readonly TopP3OversampledWaveCannonComponent _p3Oversampled;

    private readonly TopP4WaveCannonComponent _p4WaveCannon;
    private readonly UnavoidableDamage _p4BlueScreen;

    private readonly TopP5DynamisTrioComponent _p5DynamisTrio;
    private readonly RotatingAoe _p5RearLasers;
    private readonly UnavoidableDamage _p5BlindFaith;

    private readonly TopP6AlphaOmegaComponent _p6AlphaOmega;
    private readonly Exaflare _p6WaveCannonExaflare;
    private readonly SelfTargetedAoe _p6WaveCannonPuddle;
    private readonly SelfTargetedAoe _p6CosmoMeteorPuddle;
    private readonly AddsPriority _p6MeteorAdds;
    private readonly UnavoidableDamage _p6CosmoMemory;
    private readonly UnavoidableDamage _p6MagicNumber;

    /// <summary>构造 TOP 绝欧米茄机制模块并预分配全部组件。</summary>
    public TOPModule()
        : base(SdkArenaBounds.Circle(new Vector2(100f, 100f), 20f))
    {
        _dynamisTracker = new TopDynamisTracker(this);
        _p1Looper = new TopP1ProgramLoopComponent(this);
        _p1Pantokrator = new TopP1PantokratorComponent(this);
        _p1DiffuseWaveCannon = new BaitAway(this, SdkHazardShape.Cone, 60f, MathF.PI / 3f, false, 0u, (uint)Aid.DiffuseWaveCannonKyrios, 4.5f);
        _p1WaveCannonKyrios = new BaitAway(this, SdkHazardShape.Rect, 50f, 3f, false, (uint)IconId.WaveCannonKyrios, (uint)Aid.WaveCannonKyrios, 5.1f);

        _p2Synergy = new TopP2PartySynergyComponent(this);
        _p2SolarRayM = new BaitAway(this, SdkHazardShape.Circle, 5f, 0f, true, (uint)IconId.SolarRay, (uint)Aid.SolarRayM, 5f);
        _p2SolarRayF = new BaitAway(this, SdkHazardShape.Circle, 5f, 0f, true, 0u, (uint)Aid.SolarRayF, 5f);
        _p2SagittariusArrow = new SelfTargetedAoe(this, (uint)Aid.OptimizedSagittariusArrow, SdkHazardShape.Rect, 100f, 5f);
        _p2CosmoMemory = new UnavoidableDamage(this, (uint)Aid.CosmoMemoryAOE, 5, "top_p2_cosmo_memory");

        _p3WaveRepeater = new ConcentricAoes(
            this,
            [
                new ConcentricRingStep { Shape = SdkHazardShape.Circle, OuterRadiusYalms = 6f, InnerRadiusYalms = 0f, DelaySec = 2f, ActionId = (uint)Aid.WaveRepeater1 },
                new ConcentricRingStep { Shape = SdkHazardShape.Donut, OuterRadiusYalms = 12f, InnerRadiusYalms = 6f, DelaySec = 4f, ActionId = (uint)Aid.WaveRepeater2 },
                new ConcentricRingStep { Shape = SdkHazardShape.Donut, OuterRadiusYalms = 18f, InnerRadiusYalms = 12f, DelaySec = 6f, ActionId = (uint)Aid.WaveRepeater3 },
                new ConcentricRingStep { Shape = SdkHazardShape.Donut, OuterRadiusYalms = 24f, InnerRadiusYalms = 18f, DelaySec = 8f, ActionId = (uint)Aid.WaveRepeater4 }
            ],
            (uint)Aid.WaveRepeater1);
        _p3ColossalBlow = new SelfTargetedAoe(this, (uint)Aid.ColossalBlow, SdkHazardShape.Circle, 11f);
        _p3Voidzone = new Voidzone(this, 6f, (uint)Oid.P3IntermissionVoidzone);
        _p3HelloWorld = new TopP3HelloWorldComponent(this);
        _p3Oversampled = new TopP3OversampledWaveCannonComponent(this);

        _p4WaveCannon = new TopP4WaveCannonComponent(this);
        _p4BlueScreen = new UnavoidableDamage(this, (uint)Aid.BlueScreen, 5, "top_p4_blue_screen");

        _p5DynamisTrio = new TopP5DynamisTrioComponent(this);
        _p5RearLasers = new RotatingAoe(this, SdkHazardShape.Rect, 50f, 6f, (uint)Aid.RearLasersFirst);
        _p5BlindFaith = new UnavoidableDamage(this, (uint)Aid.BlindFaithSuccess, 5, "top_p5_blind_faith");

        _p6AlphaOmega = new TopP6AlphaOmegaComponent(this);
        _p6WaveCannonExaflare = new Exaflare(this, 8f, (uint)Aid.P6WaveCannonExaflareFirst, (uint)Aid.P6WaveCannonExaflareRest, 8f, 1.1f, 7, 2);
        _p6WaveCannonPuddle = new SelfTargetedAoe(this, (uint)Aid.P6WaveCannonPuddle, SdkHazardShape.Circle, 6f);
        _p6CosmoMeteorPuddle = new SelfTargetedAoe(this, (uint)Aid.CosmoMeteorAOE, SdkHazardShape.Circle, 10f);
        _p6MeteorAdds = new AddsPriority(this, (uint)Oid.CosmoComet, 95);
        _p6MeteorAdds.AddTrackedDataId((uint)Oid.CosmoMeteor, 85);
        _p6CosmoMemory = new UnavoidableDamage(this, (uint)Aid.P6CosmoMemory, 5, "top_p6_cosmo_memory_lb3");
        _p6MagicNumber = new UnavoidableDamage(this, (uint)Aid.MagicNumber, 5, "top_p6_magic_number_lb3");

        OnInitializeComponents();
    }

    /// <inheritdoc />
    protected override void DeclareStrategies(IEncounterStrategyBuilder builder)
    {
        builder
            .AddOption(
                OptP1LooperPriority,
                "top.strat.p1_looper_priority",
                ["H1MTSTD1D2D3D4H2", "MTSTH1H2D1D2D3D4"],
                "H1MTSTD1D2D3D4H2")
            .AddOption(
                OptP2PsGlitchSwap,
                "top.strat.p2_ps_glitch_swap",
                ["SouthPairSwap", "AllFlex"],
                "SouthPairSwap")
            .AddOption(
                OptP5SigmaTowers,
                "top.strat.p5_sigma_towers",
                ["SouthPriority", "ClockPriority"],
                "SouthPriority")
            .AddPreset(
                PresetCnMoogle,
                "CN-Moogle",
                PriorityHealerBookends,
                preferClockwise: true,
                optionValues: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    [OptP1LooperPriority] = "H1MTSTD1D2D3D4H2",
                    [OptP2PsGlitchSwap] = "SouthPairSwap",
                    [OptP5SigmaTowers] = "SouthPriority"
                })
            .AddPreset(
                PresetCnWild,
                "CN-Wild",
                PriorityStandardRoles,
                preferClockwise: true,
                optionValues: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    [OptP1LooperPriority] = "MTSTH1H2D1D2D3D4",
                    [OptP2PsGlitchSwap] = "AllFlex",
                    [OptP5SigmaTowers] = "SouthPriority"
                })
            .AddPreset(
                PresetJpGame8,
                "JP-Game8",
                PriorityHealerBookends,
                preferClockwise: false,
                optionValues: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    [OptP1LooperPriority] = "H1MTSTD1D2D3D4H2",
                    [OptP2PsGlitchSwap] = "AllFlex",
                    [OptP5SigmaTowers] = "ClockPriority"
                });
    }

    /// <inheritdoc />
    protected override void OnInitializeComponents()
    {
        // KeepOnPhaseChange = true：整场 Pull 持续记录全员 Dynamis 层数与 Near/Distant 状态入黑板。
        ActivateComponent(_dynamisTracker);
    }

    /// <inheritdoc />
    protected override EncounterStateMachine BuildStateMachine()
    {
        var builder = new EncounterStateMachineBuilder();

        // P1: Beetle（Looper -> Pantokrator -> Wave Cannons）
        builder.Phase("P1", p =>
        {
            p.State(0x010000u, "p1_looper", 55f)
                .OnEnter(static m =>
                {
                    var t = (TOPModule)m;
                    t.ActivateComponent(t._p1Looper);
                })
                .TransitionWhen(static (m, in world) =>
                {
                    if (HasActorDataId(in world, (uint)Oid.OmegaM) || HasActorDataId(in world, (uint)Oid.OmegaF))
                        return true;
                    return IsCastingAction(in world, (uint)Aid.Pantokrator)
                        || IsCastingAction(in world, (uint)Aid.BallisticImpact)
                        || IsCastingAction(in world, (uint)Aid.FlameThrowerFirst)
                        || ((TOPModule)m)._p1Looper.NumTowersDone >= 8;
                })
                .OnExit(static m => ((TOPModule)m).DeactivateComponent(((TOPModule)m)._p1Looper));

            p.State(0x010100u, "p1_pantokrator", 42f)
                .OnEnter(static m =>
                {
                    var t = (TOPModule)m;
                    t.ActivateComponent(t._p1Pantokrator);
                })
                .TransitionWhen(static (m, in world) =>
                    HasActorDataId(in world, (uint)Oid.OmegaM)
                    || HasActorDataId(in world, (uint)Oid.OmegaF)
                    || IsCastingAction(in world, (uint)Aid.PartySynergyM)
                    || IsCastingAction(in world, (uint)Aid.DiffuseWaveCannonKyrios)
                    || ((TOPModule)m)._p1Pantokrator.NumSpreadsDone >= 8)
                .OnExit(static m => ((TOPModule)m).DeactivateComponent(((TOPModule)m)._p1Pantokrator));

            p.State(0x010200u, "p1_wave_cannons", 25f)
                .OnEnter(static m =>
                {
                    var t = (TOPModule)m;
                    t.ActivateComponent(t._p1DiffuseWaveCannon);
                    t.ActivateComponent(t._p1WaveCannonKyrios);
                })
                .TransitionWhen(static (_, in world) =>
                    HasActorDataId(in world, (uint)Oid.OmegaM)
                    || HasActorDataId(in world, (uint)Oid.OmegaF)
                    || IsCastingAction(in world, (uint)Aid.FirewallM)
                    || IsCastingAction(in world, (uint)Aid.PartySynergyM));
        });

        // P2: Omega-M / Omega-F（Party Synergy + Limitless Synergy）
        builder.Phase("P2", p =>
        {
            p.State(0x020000u, "p2_party_synergy", 60f)
                .OnEnter(static m =>
                {
                    var t = (TOPModule)m;
                    t.ActivateComponent(t._p2Synergy);
                    t.ActivateComponent(t._p2SolarRayM);
                    t.ActivateComponent(t._p2SolarRayF);
                })
                .TransitionWhen(static (_, in world) =>
                    HasActorDataId(in world, (uint)Oid.BossP3)
                    || IsCastingAction(in world, (uint)Aid.LimitlessSynergyM)
                    || IsCastingAction(in world, (uint)Aid.LimitlessSynergyF));

            p.State(0x020100u, "p2_limitless_synergy", 65f)
                .OnEnter(static m =>
                {
                    var t = (TOPModule)m;
                    t.ActivateComponent(t._p2SagittariusArrow);
                    t.ActivateComponent(t._p2CosmoMemory);
                })
                .TransitionWhen(static (_, in world) =>
                    HasActorDataId(in world, (uint)Oid.BossP3)
                    || IsCastingAction(in world, (uint)Aid.HelloWorld)
                    || IsCastingAction(in world, (uint)Aid.WaveRepeater1));
        });

        // P3: Omega Reconfigured（Intermission + Hello World + Oversampled Wave Cannon）
        builder.Phase("P3", p =>
        {
            p.State(0x030000u, "p3_intermission", 32f)
                .OnEnter(static m =>
                {
                    var t = (TOPModule)m;
                    t.ActivateComponent(t._p3WaveRepeater);
                    t.ActivateComponent(t._p3ColossalBlow);
                    t.ActivateComponent(t._p3Voidzone);
                })
                .TransitionWhen(static (_, in world) =>
                    IsCastingAction(in world, (uint)Aid.HelloWorld)
                    || IsCastingAction(in world, (uint)Aid.LatentDefect));

            p.State(0x030100u, "p3_hello_world", 85f)
                .OnEnter(static m =>
                {
                    var t = (TOPModule)m;
                    t.ActivateComponent(t._p3HelloWorld);
                })
                .TransitionWhen(static (m, in world) =>
                    IsCastingAction(in world, (uint)Aid.OversampledWaveCannonR)
                    || IsCastingAction(in world, (uint)Aid.OversampledWaveCannonL)
                    || IsCastingAction(in world, (uint)Aid.P4WaveCannonVisualStart)
                    || ((TOPModule)m)._p3HelloWorld.NumTowersResolved >= 16);

            p.State(0x030200u, "p3_oversampled", 25f)
                .OnEnter(static m =>
                {
                    var t = (TOPModule)m;
                    t.ActivateComponent(t._p3Oversampled);
                })
                .TransitionWhen(static (_, in world) =>
                    IsCastingAction(in world, (uint)Aid.P4WaveCannonVisualStart)
                    || IsCastingAction(in world, (uint)Aid.P4WaveCannonProteanAOE)
                    || HasActorDataId(in world, (uint)Oid.BossP5));
        });

        // P4: Blue Screen（Multi-Wave Protean & Stack）
        builder.Phase("P4", p =>
        {
            p.State(0x040000u, "p4_wave_cannon", 50f)
                .OnEnter(static m =>
                {
                    var t = (TOPModule)m;
                    t.ActivateComponent(t._p4WaveCannon);
                    t.ActivateComponent(t._p3WaveRepeater);
                    t.ActivateComponent(t._p4BlueScreen);
                })
                .TransitionWhen(static (_, in world) =>
                    HasActorDataId(in world, (uint)Oid.BossP5)
                    || IsCastingAction(in world, (uint)Aid.RunMiDeltaVersion)
                    || IsCastingAction(in world, (uint)Aid.RunMiSigmaVersion)
                    || IsCastingAction(in world, (uint)Aid.RunMiOmegaVersion));
        });

        // P5: Run: Dynamis（Delta / Sigma / Omega）
        builder.Phase("P5", p =>
        {
            p.State(0x050000u, "p5_dynamis_trio", 210f)
                .OnEnter(static m =>
                {
                    var t = (TOPModule)m;
                    t.ActivateComponent(t._p5DynamisTrio);
                    t.ActivateComponent(t._p5RearLasers);
                    t.ActivateComponent(t._p5BlindFaith);
                })
                .TransitionWhen(static (_, in world) =>
                    HasActorDataId(in world, (uint)Oid.BossP6)
                    || IsCastingAction(in world, (uint)Aid.P6CosmoMemory)
                    || IsCastingAction(in world, (uint)Aid.CosmoArrowFirst));
        });

        // P6: Alpha Omega
        builder.Phase("P6", p =>
        {
            p.State(0x060000u, "p6_alpha_omega", 300f)
                .Terminal()
                .OnEnter(static m =>
                {
                    var t = (TOPModule)m;
                    t.ActivateComponent(t._p6AlphaOmega);
                    t.ActivateComponent(t._p6WaveCannonExaflare);
                    t.ActivateComponent(t._p6WaveCannonPuddle);
                    t.ActivateComponent(t._p6CosmoMeteorPuddle);
                    t.ActivateComponent(t._p6MeteorAdds);
                    t.ActivateComponent(t._p6CosmoMemory);
                    t.ActivateComponent(t._p6MagicNumber);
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

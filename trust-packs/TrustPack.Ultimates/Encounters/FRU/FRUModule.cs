using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Trust.EncounterSdk;
using AEAssist4.Trust.EncounterSdk.Components;
using AEAssist4.Trust.EncounterSdk.Packs;

namespace AEAssist4.TrustPacks.Ultimates;

/// <summary>
/// 绝伊甸（Futures Rewritten Ultimate / FRU）深度精修机制模块：
/// 覆盖 P1 绝命战士（乌托邦天空分身安全半场 + 信念崩塌 4 轮火雷序列黑板）、P2 希瓦·米特隆（钻石星尘冰滑/击退/镜子/光暴防交叉与最小链长）、
/// P3 暗之巫女（时间压缩·绝 Return 锚点+定身前 Shadoweye 锁向 + 启示录穿尾）、P4 双体（跨阶段北侧水晶保护标杆 + 强制疾跑 + 二次回返）与 P5 潘多拉。
/// </summary>
[EncounterModule("fru", 1238u, 17819u, EncounterId = 1006u, Category = TrustEncounterCategory.Ultimate)]
public sealed class FRUModule : EncounterModule
{
    /// <summary>原始 ContentFinderCondition / GroupID。</summary>
    public const uint SourceGroupId = 1006u;

    /// <summary>原始 BNpcName / DynamicEvent NameID。</summary>
    public const uint SourceNameId = 9707u;

    /// <summary>时间轴同步等级（PlanLevel）。</summary>
    public const int SourcePlanLevel = 100;

    /// <summary>攻略预设：国服莫古力主流（默认）。</summary>
    public const string PresetCnMoogle = "cn-moogle";

    /// <summary>攻略预设：日服 Game8。</summary>
    public const string PresetJpGame8 = "jp-game8";

    /// <summary>攻略预设：欧美 PF。</summary>
    public const string PresetNaPf = "na-pf";

    /// <summary>攻略选项键：P2 光之暴走拓扑。</summary>
    public const string OptP2LightRampant = "p2.light_rampant";

    /// <summary>攻略选项键：P3 启示录换位侧。</summary>
    public const string OptP3ApocSwap = "p3.apoc_swap";

    /// <summary>攻略选项键：P4 结晶时间站位锚点构型。</summary>
    public const string OptP4CtAnchor = "p4.ct_anchor";

    private static readonly PartyPosition[] PriorityStandardRoles =
    [
        PartyPosition.MT, PartyPosition.ST, PartyPosition.H1, PartyPosition.H2,
        PartyPosition.D1, PartyPosition.D2, PartyPosition.D3, PartyPosition.D4
    ];

    private static readonly PartyPosition[] PriorityGame8 =
    [
        PartyPosition.H1, PartyPosition.MT, PartyPosition.ST, PartyPosition.D1,
        PartyPosition.D2, PartyPosition.D3, PartyPosition.D4, PartyPosition.H2
    ];

    /// <summary>实体 DataId 常量。</summary>
    public enum Oid : uint
    {
        BossP1 = 0x459Bu,
        FatebreakersImage = 0x459Cu,
        FatebreakersImageHelper = 0x45B0u,
        HaloOfFlame = 0x459Du,
        HaloOfLevin = 0x459Eu,
        BossP2 = 0x459Fu,
        OraclesReflection = 0x45A0u,
        FrozenMirror = 0x45A1u,
        HolyLight = 0x45A2u,
        SinboundHolyVoidzone = 0x1EBC4Fu,
        CrystalOfLight = 0x45A3u,
        CrystalOfDarkness = 0x45A4u,
        IceVeil = 0x45A5u,
        Gaia = 0x45A6u,
        HiemalRayVoidzone = 0x1EA1CBu,
        EternalIceFragment = 0x1EBBF8u,
        BossP3 = 0x45A7u,
        DelightsHourglass = 0x45A8u,
        ApocalypseLight = 0x1EB0FFu,
        UsurperOfFrostP4 = 0x45A9u,
        GreatWyrm = 0x45AAu,
        OracleOfDarknessP4 = 0x45ABu,
        DrachenWanderer = 0x45ACu,
        SorrowsHourglass = 0x45ADu,
        FragmentOfFate = 0x45B1u,
        VisionOfRyne = 0x45B4u,
        VisionOfGaia = 0x45B5u,
        DragonPuddle = 0x1EBD41u,
        GuardianOfEden = 0x45AEu,
        BossP5 = 0x45AFu,
        FulgentBladeLine = 0x1EBBF7u,
        Helper = 0x233Cu,
    }

    /// <summary>技能 ActionId 常量。</summary>
    public enum Aid : uint
    {
        AutoAttackP1 = 0x9CB4u,
        TeleportP1 = 0x9CEDu,
        PowderMarkTrail = 0x9CE8u,
        BurnMark = 0x9CE9u,
        BurnishedGlory = 0x9CEAu,
        CyclonicBreakBossStack = 0x9CD0u,
        CyclonicBreakBossSpread = 0x9CD4u,
        CyclonicBreakImageStack = 0x9D89u,
        CyclonicBreakImageSpread = 0x9D8Au,
        CyclonicBreakAOEFirst = 0x9CD1u,
        CyclonicBreakAOERest = 0x9CD2u,
        CyclonicBreakSinsmoke = 0x9CD3u,
        CyclonicBreakSinsmite = 0x9CD5u,
        UtopianSkyStack = 0x9CDAu,
        UtopianSkySpread = 0x9CDBu,
        BlastingZoneAOE = 0x9CDDu,
        BlastingZone = 0x9CDEu,
        SinboundFire = 0x9CDFu,
        SinboundThunder = 0x9CE0u,
        TurnOfHeavensFire = 0x9CD6u,
        TurnOfHeavensLightning = 0x9CD7u,
        TurnOfHeavensBurntStrikeFire = 0x9CE1u,
        TurnOfHeavensBlastburn = 0x9CE2u,
        TurnOfHeavensBurntStrikeLightning = 0x9CE3u,
        TurnOfHeavensBurnout = 0x9CE4u,
        BrightfireSmall = 0x9CD8u,
        BrightfireLarge = 0x9CD9u,
        BoundOfFaith = 0x9CE5u,
        FloatingFetters = 0x9CEBu,
        TurnOfHeavensSolemnCharge = 0x9CE6u,
        BoundOfFaithSinsmoke = 0x9CE7u,
        FatedBurnMark = 0x9D8Bu,
        FallOfFaithFire = 0x9CC9u,
        FallOfFaithLightning = 0x9CCCu,
        FallOfFaithApply = 0x9CECu,
        FallOfFaithSolemnChargeFire = 0x9CCAu,
        FallOfFaithSolemnChargeLightning = 0x9CCDu,
        FallOfFaithSinsmite = 0x9CCEu,
        FallOfFaithBowShock = 0x9CCFu,
        FallOfFaithSinblaze = 0x9CDCu,
        ExplosionBurntStrikeFire = 0x9CC1u,
        ExplosionBlastburn = 0x9CC2u,
        ExplosionBurntStrikeLightning = 0x9CC5u,
        ExplosionBurnout = 0x9CC6u,
        Explosion11 = 0x9CC7u,
        Explosion12 = 0x9CC3u,
        Explosion21 = 0x9CBDu,
        Explosion22 = 0x9CBAu,
        Explosion31 = 0x9CBEu,
        Explosion32 = 0x9CBBu,
        Explosion41 = 0x9CBCu,
        Explosion42 = 0x9CBFu,
        UnmitigatedExplosion1 = 0x9CC4u,
        UnmitigatedExplosion2 = 0x9CC8u,
        EnrageP1 = 0x9CC0u,
        AutoAttackP2 = 0x9CF0u,
        TeleportP2 = 0x9CEFu,
        QuadrupleSlapFirst = 0x9CFFu,
        QuadrupleSlapSecond = 0x9D00u,
        MirrorImage = 0x9CF4u,
        DiamondDust = 0x9D05u,
        AxeKick = 0x9D0Au,
        ScytheKick = 0x9D0Bu,
        HouseOfLight = 0x9D0Eu,
        FrigidStone = 0x9D07u,
        IcicleImpact = 0x9D06u,
        FrigidNeedleCircle = 0x9D08u,
        FrigidNeedleCross = 0x9D09u,
        HeavenlyStrike = 0x9D0Fu,
        SinboundHoly = 0x9D10u,
        SinboundHolyAOE = 0x9D11u,
        ShiningArmor = 0x9CF9u,
        FrostArmor = 0x9CF8u,
        TwinStillnessFirst = 0x9D01u,
        TwinStillnessSecond = 0x9D04u,
        TwinSilenceFirst = 0x9D02u,
        TwinSilenceSecond = 0x9D03u,
        HallowedRay = 0x9D12u,
        HallowedRayAOE = 0x9D13u,
        MirrorMirror = 0x9CF3u,
        ReflectedScytheKickBlue = 0x9D0Cu,
        ReflectedScytheKickRed = 0x9D0Du,
        BanishStack = 0x9D1Cu,
        BanishStackAOE = 0x9D1Eu,
        BanishSpread = 0x9D1Du,
        BanishSpreadAOE = 0x9D1Fu,
        LightRampant = 0x9D14u,
        LuminousHammer = 0x9D1Au,
        BrightHunger = 0x9D15u,
        InescapableIllumination = 0x9D16u,
        RefulgentFate = 0x9D17u,
        Lightsteep = 0x9D18u,
        HolyLightBurst = 0x9D1Bu,
        PowerfulLight = 0x9D19u,
        HouseOfLightBoss = 0x9CFDu,
        HouseOfLightBossAOE = 0x9CFCu,
        AbsoluteZero = 0x9D20u,
        AbsoluteZeroAOE = 0x9D8Du,
        AbsoluteZeroEnrage = 0x9D8Eu,
        SwellingFrost = 0x9D21u,
        EndlessIceAge = 0x9D43u,
        SinboundBlizzard = 0x9D42u,
        SinboundBlizzardAOE = 0x9D46u,
        HiemalStorm = 0x9D3Fu,
        HiemalStormAOE = 0x9D40u,
        HiemalRay = 0x9D41u,
        Icecrusher = 0x9CB9u,
        Junction = 0x9D22u,
        HellsJudgment = 0x9D49u,
        AutoAttackP3 = 0x9D48u,
        TeleportP3 = 0x9CB5u,
        ShockwavePulsar = 0x9D5Au,
        BlackHalo = 0x9D62u,
        UltimateRelativity = 0x9D4Au,
        UltimateRelativitySpeed = 0x9D65u,
        UltimateRelativityQuicken = 0x9D66u,
        UltimateRelativitySlow = 0x9D67u,
        UltimateRelativityDarkFire = 0x9D54u,
        UltimateRelativityUnholyDarkness = 0x9D55u,
        UltimateRelativitySinboundMeltdown = 0x9D63u,
        UltimateRelativitySinboundMeltdownAOEFirst = 0x9D2Bu,
        UltimateRelativitySinboundMeltdownAOERest = 0x9D64u,
        UltimateRelativityDarkBlizzard = 0x9D57u,
        UltimateRelativityShadoweye = 0x9D56u,
        DarkEruption = 0x9D52u,
        DarkWater = 0x9D4Fu,
        ShellCrusher = 0x9D5Eu,
        ShellCrusherAOE = 0x9D5Fu,
        SpellInWaitingRefrain = 0x9D4Du,
        ApocalypseDarkWater = 0x9D4Eu,
        ApocalypseDarkWaterVisual = 0x9D50u,
        Apocalypse = 0x9D68u,
        ApocalypseAOE = 0x9D69u,
        SpiritTaker = 0x9D60u,
        SpiritTakerAOE = 0x9D61u,
        ApocalypseDarkEruption = 0x9D51u,
        DarkestDance = 0x9CF5u,
        DarkestDanceBait = 0x9CF6u,
        DarkestDanceKnockback = 0x9CF7u,
        MemorysEnd = 0x9D6Cu,
        MemorysEndRaidwide = 0x9D8Fu,
        MemorysEndEnrage = 0x9D90u,
        Materialization = 0x9D36u,
        DrachenArmor = 0x9CFAu,
        AutoAttackP4Wyrm = 0x9CF2u,
        AutoAttackP4Usurper = 0x9CF1u,
        EdgeOfOblivion = 0x9CEEu,
        AkhRhai = 0x9D2Du,
        AkhRhaiAOE = 0x9D2Eu,
        DarklitDragonsongUsurper = 0x9D2Fu,
        DarklitDragonsongOracle = 0x9D6Du,
        PathOfLight = 0x9CFBu,
        PathOfLightAOE = 0x9CFEu,
        HallowedWingsL = 0x9D23u,
        HallowedWingsR = 0x9D24u,
        SomberDance = 0x9D5Bu,
        SomberDanceAOE1 = 0x9D5Cu,
        SomberDanceAOE2 = 0x9D5Du,
        AkhMornUsurper = 0x9D37u,
        AkhMornOracle = 0x9D6Eu,
        AkhMornAOEUsurper = 0x9D38u,
        AkhMornAOEOracle = 0x9D6Fu,
        MornAfahUsurper = 0x9D39u,
        MornAfahOracle = 0x9D70u,
        MornAfahAOE = 0x9D3Au,
        CrystallizeTimeUsurper = 0x9D30u,
        CrystallizeTimeOracle = 0x9D6Au,
        CrystallizeTimeMaelstrom = 0x9D6Bu,
        CrystallizeTimeDarkAero = 0x9D58u,
        TidalLight = 0x9D3Bu,
        TidalLightAOEFirst = 0x9D3Cu,
        TidalLightAOERest = 0x9D3Du,
        Quietus = 0x9D59u,
        LongingOfTheLost = 0x9D31u,
        DrachenWandererDisappear = 0x9D34u,
        JoylessDragonsong = 0x9D32u,
        CrystallizeTimeHallowedWings1 = 0x9D25u,
        CrystallizeTimeHallowedWings2 = 0x9D26u,
        CrystallizeTimeHallowedWingsAOE = 0x9D8Cu,
        MemorysEndP4 = 0x9D71u,
        AbsoluteZeroP4 = 0x9D35u,
        ParadiseLostP4 = 0x9D47u,
        IntermissionP5Visual = 0x9D27u,
        IntermissionP5Start = 0x9D28u,
        AutoAttackP5 = 0x9CB2u,
        AutoAttackP5AOE = 0x9CB3u,
        FulgentBlade = 0x9D72u,
        PathOfLightFirst = 0x9D73u,
        PathOfLightRest = 0x9D74u,
        PathOfDarknessFirst = 0x9CB6u,
        PathOfDarknessRest = 0x9D75u,
        AkhMornPandora = 0x9D76u,
        AkhMornPandoraAOE1 = 0x9D77u,
        AkhMornPandoraAOE2 = 0x9D78u,
        ParadiseRegained = 0x9D7Fu,
        WingsDarkAndLightDL = 0x9D29u,
        WingsDarkAndLightLD = 0x9D79u,
        WingsDarkAndLightExplosion = 0x9D80u,
        WingsDarkAndLightUnmitigatedExplosion = 0x9D81u,
        WingsDarkAndLightCleaveLight = 0x9D7Au,
        WingsDarkAndLightCleaveDark = 0x9D7Bu,
        WingsDarkAndLightTetherLight = 0x9BC7u,
        WingsDarkAndLightTetherDark = 0x9BC8u,
        PolarizingStrikes = 0x9D7Cu,
        CruelPathOfLightBait = 0x9D7Du,
        CruelPathOfDarknessBait = 0x9D7Eu,
        CruelPathOfLightAOE = 0x9CB7u,
        CruelPathOfDarknessAOE = 0x9CB8u,
        PolarizingPaths = 0x9D2Au,
        PandorasBox = 0x9D86u,
        ParadiseLostP5 = 0x9D87u,
        ParadiseLostP5AOE = 0x9D88u,
    }

    /// <summary>状态 StatusId 常量。</summary>
    public enum Sid : uint
    {
        PowderMarkTrail = 0x1046u,
        Concealed = 0x655u,
        Prey = 0x41Bu,
        FatedBurnMark = 0x1045u,
        FloatingFetters = 0x900u,
        MarkOfMortality = 0x1114u,
        ThinIce = 0x38Fu,
        ChainsOfEverlastingLight = 0x103Du,
        CurseOfEverlastingLight = 0x103Eu,
        WeightOfLight = 0x103Fu,
        Lightsteeped = 0x8D1u,
        Invincibility = 0x307u,
        SpellInWaitingUnholyDarkness = 0x996u,
        SpellInWaitingDarkFire = 0x997u,
        SpellInWaitingShadoweye = 0x998u,
        SpellInWaitingDarkEruption = 0x99Cu,
        SpellInWaitingDarkWater = 0x99Du,
        SpellInWaitingDarkBlizzard = 0x99Eu,
        SpellInWaitingReturn = 0x9A0u,
        DelightsHourglassRotation = 0xB9Au,
        Return = 0x994u,
        Stun = 0x1043u,
        Wyrmclaw = 0xCBFu,
        Wyrmfang = 0xCC0u,
        SpellInWaitingQuietus = 0x104Eu,
        SpellInWaitingDarkAero = 0x99Fu,
        LightResistanceDown = 0x1044u,
        DarkResistanceDown = 0xCFBu,
    }

    /// <summary>头标 IconId 常量。</summary>
    public enum IconId : uint
    {
        PowderMarkTrail = 0xDAu,
        FrigidStone = 0x159u,
        HallowedRay = 0x20Du,
        LuminousHammer = 0x177u,
        BlackHalo = 0x103u,
        DelayedDarkWater = 0x3Eu,
        DarkWater = 0xB8u,
        DarkEruption = 0x8Bu,
    }

    /// <summary>连线 TetherId 常量。</summary>
    public enum TetherId : uint
    {
        Fire = 0xF9u,
        Lightning = 0x11Fu,
        LightRampantChains = 0x6Eu,
        LightRampantCurse = 0x6Fu,
        IntermissionGaia = 0x70u,
        IntermissionCrystal = 0x8u,
        IntermissionCrystalGaia = 0x25u,
        HiemalRay = 0x54u,
        UltimateRelativitySlow = 0x85u,
        UltimateRelativityQuicken = 0x86u,
        MornAfahHPCheck = 0x1u,
        MornAfahHPFail = 0x2u,
    }

    // 预分配组件池（所有阶段切换零堆分配）。
    private readonly FruNorthCrystalTracker _northCrystalTracker;

    private readonly FruP1UtopianSkyComponent _p1UtopianSky;
    private readonly FruP1FallOfFaithComponent _p1FallOfFaith;
    private readonly UnavoidableDamage _p1BurnishedGlory;
    private readonly SelfTargetedAoe _p1BurntStrikeFire;
    private readonly SelfTargetedAoe _p1BurntStrikeLightning;
    private readonly Knockback _p1BlastburnKb;

    private readonly TankSwap _p2QuadrupleSlap;
    private readonly FruP2DiamondDustAndMirrorComponent _p2DiamondMirror;
    private readonly SelfTargetedAoe _p2AxeKick;
    private readonly SelfTargetedAoe _p2ScytheKick;
    private readonly LocationTargetedAoe _p2IcicleImpact;
    private readonly SelfTargetedAoe _p2FrigidNeedleCross;
    private readonly SelfTargetedAoe _p2RedMirrorDonut;
    private readonly FruP2LightRampantComponent _p2LightRampant;
    private readonly SelfTargetedAoe _p2HolyLightBurst;
    private readonly AddsPriority _p2IntermissionAdds;

    private readonly FruP3UltimateRelativityComponent _p3Relativity;
    private readonly FruP3ApocalypseComponent _p3Apocalypse;
    private readonly UnavoidableDamage _p3ShockwavePulsar;

    private readonly FruP4CrystallizeTimeComponent _p4CrystallizeTime;
    private readonly SelfTargetedAoe _p4HallowedWingsL;
    private readonly SelfTargetedAoe _p4HallowedWingsR;
    private readonly LocationTargetedAoe _p4AkhRhai;
    private readonly UnavoidableDamage _p4MornAfah;

    private readonly FruP5PandoraComponent _p5Pandora;
    private readonly SelfTargetedAoe _p5CruelLight;
    private readonly SelfTargetedAoe _p5CruelDark;
    private readonly UnavoidableDamage _p5PandorasBox;

    /// <summary>构造 FRU 绝伊甸机制模块并预分配全部组件。</summary>
    public FRUModule()
        : base(SdkArenaBounds.Circle(new Vector2(100f, 100f), 20f))
    {
        _northCrystalTracker = new FruNorthCrystalTracker(this);

        _p1UtopianSky = new FruP1UtopianSkyComponent(this);
        _p1FallOfFaith = new FruP1FallOfFaithComponent(this);
        _p1BurnishedGlory = new UnavoidableDamage(this, (uint)Aid.BurnishedGlory, 4, "fru_p1_burnished_glory");
        _p1BurntStrikeFire = new SelfTargetedAoe(this, (uint)Aid.TurnOfHeavensBurntStrikeFire, SdkHazardShape.Rect, 80f, 5f);
        _p1BurntStrikeLightning = new SelfTargetedAoe(this, (uint)Aid.TurnOfHeavensBurntStrikeLightning, SdkHazardShape.Rect, 80f, 5f);
        _p1BlastburnKb = new Knockback(this, (uint)Aid.TurnOfHeavensBlastburn, 15f, isRadial: false, ignoreImmunity: false);

        _p2QuadrupleSlap = new TankSwap(this, (uint)Aid.QuadrupleSlapFirst);
        _p2DiamondMirror = new FruP2DiamondDustAndMirrorComponent(this);
        _p2AxeKick = new SelfTargetedAoe(this, (uint)Aid.AxeKick, SdkHazardShape.Circle, 16f);
        _p2ScytheKick = new SelfTargetedAoe(this, (uint)Aid.ScytheKick, SdkHazardShape.Donut, 20f, 4f);
        _p2IcicleImpact = new LocationTargetedAoe(this, (uint)Aid.IcicleImpact, 10f);
        _p2FrigidNeedleCross = new SelfTargetedAoe(this, (uint)Aid.FrigidNeedleCross, SdkHazardShape.Cross, 40f, 2.5f);
        _p2RedMirrorDonut = new SelfTargetedAoe(this, (uint)Aid.ReflectedScytheKickRed, SdkHazardShape.Donut, 20f, 4f);
        _p2LightRampant = new FruP2LightRampantComponent(this);
        _p2HolyLightBurst = new SelfTargetedAoe(this, (uint)Aid.HolyLightBurst, SdkHazardShape.Circle, 11f);
        _p2IntermissionAdds = new AddsPriority(this, (uint)Oid.CrystalOfLight, 90);
        _p2IntermissionAdds.AddTrackedDataId((uint)Oid.IceVeil, 80);

        _p3Relativity = new FruP3UltimateRelativityComponent(this);
        _p3Apocalypse = new FruP3ApocalypseComponent(this);
        _p3ShockwavePulsar = new UnavoidableDamage(this, (uint)Aid.ShockwavePulsar, 4, "fru_p3_shockwave_pulsar");

        _p4CrystallizeTime = new FruP4CrystallizeTimeComponent(this);
        _p4HallowedWingsL = new SelfTargetedAoe(this, (uint)Aid.HallowedWingsL, SdkHazardShape.Rect, 80f, 20f);
        _p4HallowedWingsR = new SelfTargetedAoe(this, (uint)Aid.HallowedWingsR, SdkHazardShape.Rect, 80f, 20f);
        _p4AkhRhai = new LocationTargetedAoe(this, (uint)Aid.AkhRhai, 4f);
        _p4MornAfah = new UnavoidableDamage(this, (uint)Aid.MornAfahUsurper, 5, "fru_p4_morn_afah");

        _p5Pandora = new FruP5PandoraComponent(this);
        _p5CruelLight = new SelfTargetedAoe(this, (uint)Aid.CruelPathOfLightBait, SdkHazardShape.Rect, 100f, 3f);
        _p5CruelDark = new SelfTargetedAoe(this, (uint)Aid.CruelPathOfDarknessBait, SdkHazardShape.Rect, 100f, 3f);
        _p5PandorasBox = new UnavoidableDamage(this, (uint)Aid.PandorasBox, 5, "fru_p5_pandoras_box_lb3");

        OnInitializeComponents();
    }

    /// <inheritdoc />
    protected override void DeclareStrategies(IEncounterStrategyBuilder builder)
    {
        builder
            .AddOption(
                OptP2LightRampant,
                "fru.strat.p2_light_rampant",
                ["MoogleSwap", "Game8Box", "NaPf"],
                "MoogleSwap")
            .AddOption(
                OptP3ApocSwap,
                "fru.strat.p3_apoc_swap",
                ["SupportSwap", "DpsSwap"],
                "SupportSwap")
            .AddOption(
                OptP4CtAnchor,
                "fru.strat.p4_ct_anchor",
                ["YShape", "Hourglass"],
                "YShape")
            .AddPreset(
                PresetCnMoogle,
                "CN-Moogle",
                PriorityStandardRoles,
                preferClockwise: true,
                optionValues: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    [OptP2LightRampant] = "MoogleSwap",
                    [OptP3ApocSwap] = "SupportSwap",
                    [OptP4CtAnchor] = "YShape"
                })
            .AddPreset(
                PresetJpGame8,
                "JP-Game8",
                PriorityGame8,
                preferClockwise: true,
                optionValues: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    [OptP2LightRampant] = "Game8Box",
                    [OptP3ApocSwap] = "DpsSwap",
                    [OptP4CtAnchor] = "Hourglass"
                })
            .AddPreset(
                PresetNaPf,
                "NA-PF",
                PriorityStandardRoles,
                preferClockwise: false,
                optionValues: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    [OptP2LightRampant] = "NaPf",
                    [OptP3ApocSwap] = "SupportSwap",
                    [OptP4CtAnchor] = "Hourglass"
                });
    }

    /// <inheritdoc />
    protected override void OnInitializeComponents()
    {
        // KeepOnPhaseChange = true：跨阶段持久追踪北侧友方水晶入黑板与 2D 雷达（"CRYSTAL"）。
        ActivateComponent(_northCrystalTracker);
    }

    /// <inheritdoc />
    protected override EncounterStateMachine BuildStateMachine()
    {
        var builder = new EncounterStateMachineBuilder();

        // P1: Fatebreaker
        builder.Phase("P1", p =>
        {
            p.State(0x010000u, "p1_fatebreaker", 150f)
                .OnEnter(static m =>
                {
                    var f = (FRUModule)m;
                    f.ActivateComponent(f._p1UtopianSky);
                    f.ActivateComponent(f._p1FallOfFaith);
                    f.ActivateComponent(f._p1BurnishedGlory);
                    f.ActivateComponent(f._p1BurntStrikeFire);
                    f.ActivateComponent(f._p1BurntStrikeLightning);
                    f.ActivateComponent(f._p1BlastburnKb);
                })
                .TransitionWhen(static (_, in world) =>
                    HasActorDataId(in world, (uint)Oid.BossP2)
                    || HasActorDataId(in world, (uint)Oid.BossP3)
                    || HasActorDataId(in world, (uint)Oid.UsurperOfFrostP4)
                    || HasActorDataId(in world, (uint)Oid.OracleOfDarknessP4)
                    || HasActorDataId(in world, (uint)Oid.BossP5)
                    || IsCastingAction(in world, (uint)Aid.DiamondDust)
                    || IsCastingAction(in world, (uint)Aid.LightRampant)
                    || IsCastingAction(in world, (uint)Aid.MirrorMirror)
                    || IsCastingAction(in world, (uint)Aid.CrystallizeTimeUsurper));
        });

        // P2: Usurper of Frost (Diamond Dust / Mirror Mirror / Light Rampant / Intermission)
        builder.Phase("P2", p =>
        {
            p.State(0x020000u, "p2_usurper_of_frost", 210f)
                .OnEnter(static m =>
                {
                    var f = (FRUModule)m;
                    f.ActivateComponent(f._p2QuadrupleSlap);
                    f.ActivateComponent(f._p2DiamondMirror);
                    f.ActivateComponent(f._p2AxeKick);
                    f.ActivateComponent(f._p2ScytheKick);
                    f.ActivateComponent(f._p2IcicleImpact);
                    f.ActivateComponent(f._p2FrigidNeedleCross);
                    f.ActivateComponent(f._p2RedMirrorDonut);
                    f.ActivateComponent(f._p2LightRampant);
                    f.ActivateComponent(f._p2HolyLightBurst);
                    f.ActivateComponent(f._p2IntermissionAdds);
                })
                .TransitionWhen(static (_, in world) =>
                    HasActorDataId(in world, (uint)Oid.BossP3)
                    || IsCastingAction(in world, (uint)Aid.UltimateRelativity)
                    || IsCastingAction(in world, (uint)Aid.Apocalypse)
                    || HasActorDataId(in world, (uint)Oid.UsurperOfFrostP4));
        });

        // P3: Oracle of Darkness (Ultimate Relativity + Apocalypse)
        builder.Phase("P3", p =>
        {
            p.State(0x030000u, "p3_ultimate_relativity", 95f)
                .OnEnter(static m =>
                {
                    var f = (FRUModule)m;
                    f.ActivateComponent(f._p3Relativity);
                    f.ActivateComponent(f._p3ShockwavePulsar);
                })
                .TransitionWhen(static (_, in world) =>
                    HasActorDataId(in world, (uint)Oid.UsurperOfFrostP4)
                    || HasActorDataId(in world, (uint)Oid.OracleOfDarknessP4)
                    || IsCastingAction(in world, (uint)Aid.Apocalypse)
                    || IsCastingAction(in world, (uint)Aid.CrystallizeTimeUsurper));

            p.State(0x030100u, "p3_apocalypse", 75f)
                .OnEnter(static m =>
                {
                    var f = (FRUModule)m;
                    f.ActivateComponent(f._p3Apocalypse);
                })
                .TransitionWhen(static (_, in world) =>
                    HasActorDataId(in world, (uint)Oid.UsurperOfFrostP4)
                    || HasActorDataId(in world, (uint)Oid.OracleOfDarknessP4)
                    || IsCastingAction(in world, (uint)Aid.DarklitDragonsongUsurper)
                    || IsCastingAction(in world, (uint)Aid.CrystallizeTimeUsurper));
        });

        // P4: Usurper & Oracle (Darklit Dragonsong + Crystallize Time 跨阶段水晶保护)
        builder.Phase("P4", p =>
        {
            p.State(0x040000u, "p4_crystallize_time", 210f)
                .OnEnter(static m =>
                {
                    var f = (FRUModule)m;
                    f.ActivateComponent(f._p4CrystallizeTime);
                    f.ActivateComponent(f._p4HallowedWingsL);
                    f.ActivateComponent(f._p4HallowedWingsR);
                    f.ActivateComponent(f._p4AkhRhai);
                    f.ActivateComponent(f._p4MornAfah);
                })
                .TransitionWhen(static (_, in world) =>
                    HasActorDataId(in world, (uint)Oid.BossP5)
                    || IsCastingAction(in world, (uint)Aid.FulgentBlade));
        });

        // P5: Pandora
        builder.Phase("P5", p =>
        {
            p.State(0x050000u, "p5_pandora", 300f)
                .Terminal()
                .OnEnter(static m =>
                {
                    var f = (FRUModule)m;
                    f.ActivateComponent(f._p5Pandora);
                    f.ActivateComponent(f._p5CruelLight);
                    f.ActivateComponent(f._p5CruelDark);
                    f.ActivateComponent(f._p5PandorasBox);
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

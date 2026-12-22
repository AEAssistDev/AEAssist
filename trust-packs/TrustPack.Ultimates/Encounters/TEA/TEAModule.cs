using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Trust.EncounterSdk;
using AEAssist4.Trust.EncounterSdk.Components;
using AEAssist4.Trust.EncounterSdk.Packs;

namespace AEAssist4.TrustPacks.Ultimates;

/// <summary>
/// 绝境战副本 Boss 机制模块：亚历山大绝境战（TEA）。
/// 覆盖 P1 活水（八方水波/手部血量平衡/洗礼/毒线）→
/// P2 双体（麻将 1–8 <see cref="SdkSlotAssignmentSpec"/> + 穿尾波 + 传毒 <see cref="SdkDebuffWaveSpec"/> + 冰火雷）→
/// P3 亚历山大（时空潜行/次元断绝虫洞 <see cref="SdkSlotAssignmentSpec"/> + MandatoryHard 疾跑）→
/// P4 完美亚历山大（未来观测 α/β <see cref="SdkCloneProjectionSpec"/> + 黑板跨帧 Player↔Clone 映射 + 静止/移动 + 圣裁）。
/// </summary>
[EncounterModule("tea", 887u, 11335u, EncounterId = 694u, Category = TrustEncounterCategory.Ultimate)]
public sealed class TEAModule : EncounterModule
{
    /// <summary>原始 ContentFinderCondition / GroupID。</summary>
    public const uint SourceGroupId = 694u;

    /// <summary>原始 BNpcName / DynamicEvent NameID。</summary>
    public const uint SourceNameId = 9042u;

    /// <summary>时间轴同步等级（PlanLevel）。</summary>
    public const int SourcePlanLevel = 80;

    /// <summary>场地中心坐标（核对自 BossModReborn TEA.cs）。</summary>
    public static readonly Vector2 ArenaCenterXZ = new(100f, 100f);

    /// <summary>黑板中记录麻将 1–8 顺序的通道索引。</summary>
    public const int LimitCutLane = 0;

    /// <summary>黑板中记录未来观测 α 动/静序列的通道索引（1=Move, 2=Stay）。</summary>
    public const int AlphaStillnessLane = 1;

    /// <summary>黑板中记录未来观测分身地标的标签。</summary>
    public const string FateCloneTag = "tea_fate_clone";

    /// <summary>黑板中记录玩家槽位 0..7 对应分身实体 ID 的固定键名表。</summary>
    internal static readonly string[] CloneEntitySlotKeys =
    [
        "tea_clone_slot_0", "tea_clone_slot_1", "tea_clone_slot_2", "tea_clone_slot_3",
        "tea_clone_slot_4", "tea_clone_slot_5", "tea_clone_slot_6", "tea_clone_slot_7"
    ];

    /// <summary>攻略预设：国服野队主流（默认）。</summary>
    public const string PresetCnWild = "cn-wild";

    /// <summary>攻略预设：日服 Game8。</summary>
    public const string PresetJpGame8 = "jp-game8";

    /// <summary>攻略预设：欧美 PF。</summary>
    public const string PresetNaPf = "na-pf";

    /// <summary>攻略选项键：P2 麻将 1-8 站位分布构型。</summary>
    public const string OptP2LimitCut = "p2.limit_cut";

    /// <summary>攻略选项键：P3 次元断绝虫洞左右分配规则。</summary>
    public const string OptP3WormholePriority = "p3.wormhole_priority";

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

    /// <summary>实体 DataId 常量（核对自 BossModReborn TEAEnums）。</summary>
    public enum Oid : uint
    {
        /// <summary>P1 有生命活水。</summary>
        BossP1 = 0x2C47u,
        /// <summary>P1 活水之手。</summary>
        LiquidHand = 0x2C48u,
        /// <summary>P1/P2 活水龙卷。</summary>
        LiquidRage = 0x2C49u,
        /// <summary>P1 狩猎人偶。</summary>
        JagdDoll = 0x2C4Au,
        /// <summary>P1 血栓球。</summary>
        Embolus = 0x2C4Bu,
        /// <summary>P2 残暴正义号。</summary>
        BruteJustice = 0x2C4Cu,
        /// <summary>P2 蒸汽飞轮。</summary>
        SteamChakram = 0x2C4Du,
        /// <summary>P2 巡航驱逐者。</summary>
        CruiseChaser = 0x2C4Eu,
        /// <summary>P2 等离子护盾。</summary>
        PlasmaShield = 0x2C4Fu,
        /// <summary>P3 等离子球。</summary>
        Plasmasphere = 0x2C50u,
        /// <summary>P3 亚历山大至尊。</summary>
        AlexanderPrime = 0x2C53u,
        /// <summary>P3 审判结晶。</summary>
        JudgmentCrystal = 0x2C54u,
        /// <summary>P4 完美亚历山大及分身。</summary>
        PerfectAlexander = 0x2C55u,
        /// <summary>P4 未来观测玩家分身（FateProjection）。</summary>
        FateProjection = 0x2C56u,
        /// <summary>P2 冰封石牢（遮挡螺旋风）。</summary>
        GelidGaol = 0x2C81u,
        /// <summary>活水龙卷禁区。</summary>
        VoidzoneLiquidRage = 0x1E9998u,
        /// <summary>P2 火导弹地池。</summary>
        VoidzoneEarthMissileBaited = 0x1E958Cu,
        /// <summary>P2 冰导弹冰面。</summary>
        VoidzoneEarthMissileIceLarge = 0x1E958Eu,
        /// <summary>P3 虫洞 1。</summary>
        Wormhole1 = 0x1EA1DFu,
        /// <summary>P3 虫洞 2。</summary>
        Wormhole2 = 0x1EA1E0u,
        /// <summary>P3 虫洞 3。</summary>
        Wormhole3 = 0x1EA1E1u,
    }

    /// <summary>技能 ActionId 常量（核对自 BossModReborn TEAEnums）。</summary>
    public enum Aid : uint
    {
        /// <summary>P1 流体摆动顺劈。</summary>
        FluidSwing = 18864u,
        /// <summary>P1 活水之手顺劈。</summary>
        FluidStrike = 18871u,
        /// <summary>P1 倾泻全屏。</summary>
        Cascade = 18470u,
        /// <summary>P1 祈祷之手。</summary>
        HandOfPrayer = 18475u,
        /// <summary>P1 分离之手。</summary>
        HandOfParting = 18476u,
        /// <summary>P1 苦痛之手（血量均衡判定）。</summary>
        HandOfPain = 18477u,
        /// <summary>P1 龙卷可视万变水波。</summary>
        ProteanWaveTornadoVis = 18869u,
        /// <summary>P1 本体可视万变水波。</summary>
        ProteanWaveLiquidVisBoss = 18466u,
        /// <summary>P1 辅助可视万变水波。</summary>
        ProteanWaveLiquidVisHelper = 18468u,
        /// <summary>P1 水柱黄圈（5y）。</summary>
        Sluice = 18865u,
        /// <summary>P1 排水死刑线。</summary>
        DrainageP1 = 18471u,

        /// <summary>P2 阿尔法之剑（30y 90° 扇形）。</summary>
        AlphaSwordP2 = 18484u,
        /// <summary>P2 超级冲击波冲锋（55 × 10 直线）。</summary>
        SuperBlasstyChargeP2 = 19279u,
        /// <summary>P2 正义飞踢。</summary>
        JKick = 18516u,
        /// <summary>P2 旋风全屏。</summary>
        Whirlwind = 18882u,
        /// <summary>P2 审判判决（毒）。</summary>
        JudgmentNisi = 18494u,
        /// <summary>P2 飞轮直线（73 × 6）。</summary>
        EyeOfTheChakram = 18517u,
        /// <summary>P2 鹰式冲击（10y 圆）。</summary>
        HawkBlasterP2 = 18481u,
        /// <summary>P2 旋转粉碎（10y 90° 扇形）。</summary>
        SpinCrusher = 19058u,
        /// <summary>P2 螺旋风（需冰牢挡视线）。</summary>
        PropellerWind = 18482u,
        /// <summary>P2 终审。</summary>
        Gavel = 18492u,
        /// <summary>P2 双重火箭飞拳（3y 双 T 分摊）。</summary>
        DoubleRocketPunch = 18503u,
        /// <summary>P2 超级跳跃（10y 最远引导）。</summary>
        SuperJumpAOE = 18506u,
        /// <summary>P2 末世射线（30y 90° 扇形）。</summary>
        ApocalypticRayAOE = 18508u,

        /// <summary>P3 时间停止。</summary>
        TemporalStasis = 18522u,
        /// <summary>P3 惩戒热（5y 死刑）。</summary>
        ChasteningHeat = 19072u,
        /// <summary>P3 神圣之枪（24.2y 90° 顺劈）。</summary>
        DivineSpear = 19074u,
        /// <summary>P3 时空潜行。</summary>
        InceptionFormation = 18543u,
        /// <summary>P3 审判结晶落点（5y）。</summary>
        JudgmentCrystalAOE = 18524u,
        /// <summary>P3 潜行十字圣礼（100 × 16 十字）。</summary>
        SacramentInception = 18527u,
        /// <summary>P3 次元断绝（虫洞）。</summary>
        WormholeFormation = 18542u,
        /// <summary>P3 虫洞超级冲击波。</summary>
        SuperBlasstyChargeP3 = 18883u,
        /// <summary>P3 虫洞十字圣礼（100 × 16 十字）。</summary>
        SacramentWormhole = 18519u,
        /// <summary>P3 忏悔踩圈 1/2/3。</summary>
        Repentance1 = 18537u,
        /// <summary>P3 忏悔踩圈 2。</summary>
        Repentance2 = 18536u,
        /// <summary>P3 忏悔踩圈 3。</summary>
        Repentance3 = 18535u,
        /// <summary>P3 焚烧热（5y 分摊）。</summary>
        IncineratingHeat = 19025u,
        /// <summary>P3 百万神圣全屏。</summary>
        MegaHoly = 19075u,

        /// <summary>P4 确定判决。</summary>
        FinalWord = 18557u,
        /// <summary>P4 行动命令（必须移动）。</summary>
        OrdainedMotion = 18558u,
        /// <summary>P4 静止命令（必须静止）。</summary>
        OrdainedStillness = 18559u,
        /// <summary>P4 照准分散（6y）。</summary>
        IndividualReprobation = 18572u,
        /// <summary>P4 照准分摊（6y）。</summary>
        CollectiveReprobation = 18573u,
        /// <summary>P4 未来观测 α 分身生成。</summary>
        FateProjectionAlpha = 18555u,
        /// <summary>P4 未来观测 α 执行。</summary>
        FateCalibrationAlpha = 18556u,
        /// <summary>α 分身行动命令 1。</summary>
        FateCalibrationAlphaOrdainedMotion1 = 19213u,
        /// <summary>α 分身静止命令 1。</summary>
        FateCalibrationAlphaOrdainedStillness1 = 19214u,
        /// <summary>α 分身大圈点名（30y）。</summary>
        FateCalibrationAlphaDefamation = 18596u,
        /// <summary>α 分身加重伤害。</summary>
        FateCalibrationAlphaAggravatedAssault = 18597u,
        /// <summary>α 分身分摊判决。</summary>
        FateCalibrationAlphaSharedSentence = 18598u,
        /// <summary>α 分身行动命令 2。</summary>
        FateCalibrationAlphaOrdainedMotion2 = 18585u,
        /// <summary>α 分身静止命令 2。</summary>
        FateCalibrationAlphaOrdainedStillness2 = 18586u,
        /// <summary>α 分身十字圣礼预演。</summary>
        FateCalibrationAlphaSacrament = 18591u,
        /// <summary>α 实际十字圣礼结算。</summary>
        FateCalibrationAlphaResolveSacrament = 18569u,
        /// <summary>α 实际动/静结算。</summary>
        FateCalibrationAlphaResolveOrdainedMotion = 18859u,
        /// <summary>α 实际静止结算。</summary>
        FateCalibrationAlphaResolveOrdainedStillness = 18860u,
        /// <summary>P4 未来观测 β 分身生成。</summary>
        FateProjectionBeta = 19219u,
        /// <summary>P4 未来观测 β 执行。</summary>
        FateCalibrationBeta = 19220u,
        /// <summary>β 分身跳（10y）。</summary>
        FateCalibrationBetaJump = 18589u,
        /// <summary>β 分身月环（8..60y）。</summary>
        FateCalibrationBetaDonut = 18590u,
        /// <summary>β 分身照准分散。</summary>
        FateCalibrationBetaKillBeaconSpread = 18594u,
        /// <summary>β 分身照准分摊。</summary>
        FateCalibrationBetaKillBeaconStack = 18595u,
        /// <summary>β 实际月环结算。</summary>
        FateCalibrationBetaRadiantSacrament = 18566u,
        /// <summary>P4 圣裁前摇。</summary>
        AlmightyJudgment = 18574u,
        /// <summary>P4 圣裁预警圈（6y）。</summary>
        AlmightyJudgmentVisual = 18575u,
        /// <summary>P4 圣裁实爆（6y）。</summary>
        AlmightyJudgmentAOE = 18576u,
        /// <summary>P4 不可抗拒之恩典（6y 8 人分摊）。</summary>
        IrresistibleGrace = 18580u,
        /// <summary>P4 惩戒死刑（5y）。</summary>
        OrdainedPunishment = 18577u,
        /// <summary>P4 极刑（4y 双 T 分摊）。</summary>
        OrdainedCapitalPunishmentAOE = 18579u,
    }

    /// <summary>状态 StatusId 常量。</summary>
    public enum Sid : uint
    {
        /// <summary>P1 窒息（可康复）。</summary>
        Throttle = 700u,
        /// <summary>P2 盾牌定向无敌。</summary>
        DirectionalInvincibility = 1125u,
        /// <summary>P3 加重伤害。</summary>
        AggravatedAssault = 1121u,
        /// <summary>P3 分摊判决。</summary>
        SharedSentence = 1122u,
        /// <summary>P3 近线。</summary>
        HouseArrest = 1123u,
        /// <summary>P3 远线。</summary>
        RestrainingOrder = 1124u,
        /// <summary>P2 毒 Alpha。</summary>
        FinalDecreeNisiAlpha = 2222u,
        /// <summary>P2 毒 Beta。</summary>
        FinalDecreeNisiBeta = 2223u,
        /// <summary>P2 毒 Gamma。</summary>
        FinalDecreeNisiGamma = 2137u,
        /// <summary>P2 毒 Delta。</summary>
        FinalDecreeNisiDelta = 2138u,
        /// <summary>P2 终审毒 Alpha。</summary>
        FinalJudgmentNisiAlpha = 2224u,
        /// <summary>P2 终审毒 Beta。</summary>
        FinalJudgmentNisiBeta = 2225u,
        /// <summary>P2 终审毒 Gamma。</summary>
        FinalJudgmentNisiGamma = 2139u,
        /// <summary>P2 终审毒 Delta。</summary>
        FinalJudgmentNisiDelta = 2140u,
        /// <summary>P2 水压缩。</summary>
        CompressedWater = 2142u,
        /// <summary>P2 雷压缩。</summary>
        CompressedLightning = 2143u,
        /// <summary>P4 未来观测 β 光暗标记（Extra 0x84=光, 0x85=暗）。</summary>
        FateCalibrationBeta = 2195u,
    }

    /// <summary>头标 IconId 常量。</summary>
    public enum IconId : uint
    {
        /// <summary>麻将 1（79）。</summary>
        Icon1 = 79u,
        /// <summary>麻将 8（86）。</summary>
        Icon8 = 86u,
        /// <summary>水压缩点名（68）。</summary>
        CompressedWater = 68u,
        /// <summary>雷压缩点名（69）。</summary>
        CompressedLightning = 69u,
    }

    /// <summary>连线 TetherId 常量。</summary>
    public enum TetherId : uint
    {
        /// <summary>P1 排水线（3）。</summary>
        Drainage = 3u,
        /// <summary>P3 等离子球线（12）。</summary>
        Plasmasphere = 12u,
        /// <summary>P3/P4 近线（28，&lt;= 5y）。</summary>
        HouseArrest = 28u,
        /// <summary>P3/P4 远线（29，&gt;= 30y）。</summary>
        RestrainingOrder = 29u,
        /// <summary>P4 未来观测玩家↔分身绑定线（98）。</summary>
        FateProjection = 98u,
    }

    // 跨阶段常驻追踪器
    private readonly TeaFateProjectionTracker _fateProjectionTracker;

    // P1 活水
    private readonly Cleave _p1FluidSwing;
    private readonly Cleave _p1FluidStrike;
    private readonly Protean _p1Protean;
    private readonly SelfTargetedAoe _p1ProteanHelper;
    private readonly SelfTargetedAoe _p1ProteanTornado;
    private readonly LocationTargetedAoe _p1Sluice;
    private readonly Tethers _p1Drainage;
    private readonly CleansableDebuff _p1Throttle;
    private readonly Voidzone _p1TornadoVoidzone;
    private readonly TeaP1HandBalanceComponent _p1HandBalance;

    // P2 双体
    private readonly TeaLimitCutComponent _limitCut;
    private readonly TeaP2NisiComponent _p2Nisi;
    private readonly TeaP2ElementsComponent _p2Elements;
    private readonly SelfTargetedAoe _p2Chakram;
    private readonly LocationTargetedAoe _p2HawkBlaster;
    private readonly SelfTargetedAoe _p2SpinCrusher;
    private readonly LineOfSightAoe _p2PropellerWind;
    private readonly SharedTankbuster _p2DoubleRocketPunch;
    private readonly DirectionalParry _p2PlasmaShieldParry;
    private readonly UnavoidableDamage _p2Whirlwind;

    // P3 亚历山大
    private readonly Cleave _p3DivineSpear;
    private readonly BaitAway _p3ChasteningHeat;
    private readonly Tethers _p3HouseArrest;
    private readonly Tethers _p3RestrainingOrder;
    private readonly SelfTargetedAoe _p3SacramentInception;
    private readonly SelfTargetedAoe _p3SacramentWormhole;
    private readonly StackWithCastTargets _p3IncineratingHeat;
    private readonly UnavoidableDamage _p3MegaHoly;
    private readonly TeaP3WormholeComponent _p3Wormhole;

    // P4 完美亚历山大
    private readonly TeaP4StillnessMotionComponent _p4StillnessMotion;
    private readonly TeaP4FateCalibrationComponent _p4FateCalibration;
    private readonly TeaP4AlmightyJudgmentComponent _p4AlmightyJudgment;
    private readonly StackWithCastTargets _p4IrresistibleGrace;
    private readonly SharedTankbuster _p4CapitalPunishment;
    private readonly BaitAway _p4OrdainedPunishment;

    /// <summary>构造 TEA 绝亚历山大模块并预分配全部组件。</summary>
    public TEAModule()
        : base(SdkArenaBounds.Circle(ArenaCenterXZ, 20f))
    {
        _fateProjectionTracker = new TeaFateProjectionTracker(this);

        _p1FluidSwing = new Cleave(this, (uint)Aid.FluidSwing, SdkHazardShape.Cone, 11.5f, MathF.PI / 4f, activeOnlyDuringCast: true);
        _p1FluidStrike = new Cleave(this, (uint)Aid.FluidStrike, SdkHazardShape.Cone, 11.6f, MathF.PI / 4f, activeOnlyDuringCast: true);
        _p1Protean = new Protean(this, (uint)Aid.ProteanWaveLiquidVisBoss, 40f, MathF.PI / 12f, clockSpotRadiusYalms: 7f);
        _p1ProteanHelper = new SelfTargetedAoe(this, (uint)Aid.ProteanWaveLiquidVisHelper, SdkHazardShape.Cone, 40f, MathF.PI / 12f);
        _p1ProteanTornado = new SelfTargetedAoe(this, (uint)Aid.ProteanWaveTornadoVis, SdkHazardShape.Cone, 40f, MathF.PI / 12f);
        _p1Sluice = new LocationTargetedAoe(this, (uint)Aid.Sluice, 5f);
        _p1Drainage = new Tethers(this, (uint)TetherId.Drainage, minStretchDistanceYalms: 14f, durationSec: 8f);
        _p1Throttle = new CleansableDebuff(this, (uint)Sid.Throttle, severity: 5);
        _p1TornadoVoidzone = new Voidzone(this, 6f, (uint)Oid.VoidzoneLiquidRage);
        _p1HandBalance = new TeaP1HandBalanceComponent(this);

        _limitCut = new TeaLimitCutComponent(this);
        _p2Nisi = new TeaP2NisiComponent(this);
        _p2Elements = new TeaP2ElementsComponent(this);
        _p2Chakram = new SelfTargetedAoe(this, (uint)Aid.EyeOfTheChakram, SdkHazardShape.Rect, 73f, 3f);
        _p2HawkBlaster = new LocationTargetedAoe(this, (uint)Aid.HawkBlasterP2, 10f);
        _p2SpinCrusher = new SelfTargetedAoe(this, (uint)Aid.SpinCrusher, SdkHazardShape.Cone, 10f, MathF.PI / 4f);
        _p2PropellerWind = new LineOfSightAoe(this, (uint)Aid.PropellerWind, 50f, blockerDataId: (uint)Oid.GelidGaol);
        _p2DoubleRocketPunch = new SharedTankbuster(this, (uint)Aid.DoubleRocketPunch, 3f);
        _p2PlasmaShieldParry = new DirectionalParry(this, (uint)Sid.DirectionalInvincibility);
        _p2Whirlwind = new UnavoidableDamage(this, (uint)Aid.Whirlwind, severity: 4, hintCode: "tea_whirlwind");

        _p3DivineSpear = new Cleave(this, (uint)Aid.DivineSpear, SdkHazardShape.Cone, 24.2f, MathF.PI / 4f, activeOnlyDuringCast: true);
        _p3ChasteningHeat = new BaitAway(this, SdkHazardShape.Circle, 5f, actionId: (uint)Aid.ChasteningHeat);
        _p3HouseArrest = new Tethers(this, (uint)TetherId.HouseArrest, minStretchDistanceYalms: 0f, maxDistanceYalms: 4.8f, durationSec: 12f);
        _p3RestrainingOrder = new Tethers(this, (uint)TetherId.RestrainingOrder, minStretchDistanceYalms: 31f, maxDistanceYalms: 0f, durationSec: 12f);
        _p3SacramentInception = new SelfTargetedAoe(this, (uint)Aid.SacramentInception, SdkHazardShape.Cross, 100f, 8f);
        _p3SacramentWormhole = new SelfTargetedAoe(this, (uint)Aid.SacramentWormhole, SdkHazardShape.Cross, 100f, 8f);
        _p3IncineratingHeat = new StackWithCastTargets(this, (uint)Aid.IncineratingHeat, 5f, 8, 8);
        _p3MegaHoly = new UnavoidableDamage(this, (uint)Aid.MegaHoly, severity: 5, hintCode: "tea_megaholy");
        _p3Wormhole = new TeaP3WormholeComponent(this);

        _p4StillnessMotion = new TeaP4StillnessMotionComponent(this);
        _p4FateCalibration = new TeaP4FateCalibrationComponent(this);
        _p4AlmightyJudgment = new TeaP4AlmightyJudgmentComponent(this);
        _p4IrresistibleGrace = new StackWithCastTargets(this, (uint)Aid.IrresistibleGrace, 6f, 8, 8);
        _p4CapitalPunishment = new SharedTankbuster(this, (uint)Aid.OrdainedCapitalPunishmentAOE, 4f);
        _p4OrdainedPunishment = new BaitAway(this, SdkHazardShape.Circle, 5f, actionId: (uint)Aid.OrdainedPunishment);

        OnInitializeComponents();
    }

    /// <inheritdoc />
    protected override void DeclareStrategies(IEncounterStrategyBuilder builder)
    {
        builder
            .AddOption(
                OptP2LimitCut,
                "tea.strat.p2_limit_cut",
                ["1256_North_3478_South", "Game8_ClockwiseSplit", "NaPf_BackWall"],
                "1256_North_3478_South")
            .AddOption(
                OptP3WormholePriority,
                "tea.strat.p3_wormhole_priority",
                ["Standard_567812", "Game8_WestOddEastEven", "NaPf_OddLeftEvenRight"],
                "Standard_567812")
            .AddPreset(
                PresetCnWild,
                "CN-Wild",
                PriorityStandardRoles,
                preferClockwise: true,
                optionValues: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    [OptP2LimitCut] = "1256_North_3478_South",
                    [OptP3WormholePriority] = "Standard_567812"
                })
            .AddPreset(
                PresetJpGame8,
                "JP-Game8",
                PriorityGame8,
                preferClockwise: true,
                optionValues: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    [OptP2LimitCut] = "Game8_ClockwiseSplit",
                    [OptP3WormholePriority] = "Game8_WestOddEastEven"
                })
            .AddPreset(
                PresetNaPf,
                "NA-PF",
                PriorityStandardRoles,
                preferClockwise: false,
                optionValues: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    [OptP2LimitCut] = "NaPf_BackWall",
                    [OptP3WormholePriority] = "NaPf_OddLeftEvenRight"
                });
    }

    /// <inheritdoc />
    protected override void OnInitializeComponents()
    {
        ActivateComponent(_fateProjectionTracker);
    }

    /// <inheritdoc />
    protected override EncounterStateMachine BuildStateMachine()
    {
        var builder = new EncounterStateMachineBuilder();

        builder.Phase("P1_LivingLiquid", p =>
        {
            p.State(0x100u, "p1_living_liquid", durationSec: 0f)
                .OnEnter(static m =>
                {
                    var t = (TEAModule)m;
                    t.ActivateComponent(t._p1FluidSwing);
                    t.ActivateComponent(t._p1FluidStrike);
                    t.ActivateComponent(t._p1Protean);
                    t.ActivateComponent(t._p1ProteanHelper);
                    t.ActivateComponent(t._p1ProteanTornado);
                    t.ActivateComponent(t._p1Sluice);
                    t.ActivateComponent(t._p1Drainage);
                    t.ActivateComponent(t._p1Throttle);
                    t.ActivateComponent(t._p1TornadoVoidzone);
                    t.ActivateComponent(t._p1HandBalance);
                })
                .TransitionWhen(static (_, in w) =>
                    HasOid(in w, Oid.CruiseChaser) || HasOid(in w, Oid.BruteJustice) || HasCast(in w, (uint)Aid.JKick), 0x200u);
        });

        builder.Phase("P2_BJCC", p =>
        {
            p.State(0x200u, "p2_bj_cc", durationSec: 0f)
                .OnEnter(static m =>
                {
                    var t = (TEAModule)m;
                    t.ActivateComponent(t._limitCut);
                    t.ActivateComponent(t._p2Nisi);
                    t.ActivateComponent(t._p2Elements);
                    t.ActivateComponent(t._p2Chakram);
                    t.ActivateComponent(t._p2HawkBlaster);
                    t.ActivateComponent(t._p2SpinCrusher);
                    t.ActivateComponent(t._p2PropellerWind);
                    t.ActivateComponent(t._p2DoubleRocketPunch);
                    t.ActivateComponent(t._p2PlasmaShieldParry);
                    t.ActivateComponent(t._p2Whirlwind);
                })
                .TransitionWhen(static (_, in w) =>
                    HasOid(in w, Oid.AlexanderPrime) || HasCast(in w, (uint)Aid.TemporalStasis) || HasCast(in w, (uint)Aid.WormholeFormation), 0x300u);
        });

        builder.Phase("P3_AlexanderPrime", p =>
        {
            p.State(0x300u, "p3_alexander_prime", durationSec: 0f)
                .OnEnter(static m =>
                {
                    var t = (TEAModule)m;
                    t.ActivateComponent(t._limitCut);
                    t.ActivateComponent(t._p3DivineSpear);
                    t.ActivateComponent(t._p3ChasteningHeat);
                    t.ActivateComponent(t._p3HouseArrest);
                    t.ActivateComponent(t._p3RestrainingOrder);
                    t.ActivateComponent(t._p3SacramentInception);
                    t.ActivateComponent(t._p3SacramentWormhole);
                    t.ActivateComponent(t._p3IncineratingHeat);
                    t.ActivateComponent(t._p3MegaHoly);
                    t.ActivateComponent(t._p3Wormhole);
                })
                .TransitionWhen(static (_, in w) =>
                    HasOid(in w, Oid.PerfectAlexander)
                    || HasCast(in w, (uint)Aid.FinalWord)
                    || HasCast(in w, (uint)Aid.FateProjectionAlpha)
                    || HasCast(in w, (uint)Aid.FateCalibrationAlpha)
                    || HasCast(in w, (uint)Aid.FateProjectionBeta)
                    || HasCast(in w, (uint)Aid.FateCalibrationBeta), 0x400u);
        });

        builder.Phase("P4_PerfectAlexander", p =>
        {
            p.State(0x400u, "p4_perfect_alexander", durationSec: 0f)
                .Terminal()
                .OnEnter(static m =>
                {
                    var t = (TEAModule)m;
                    t.ActivateComponent(t._p4StillnessMotion);
                    t.ActivateComponent(t._p4FateCalibration);
                    t.ActivateComponent(t._p4AlmightyJudgment);
                    t.ActivateComponent(t._p4IrresistibleGrace);
                    t.ActivateComponent(t._p4CapitalPunishment);
                    t.ActivateComponent(t._p4OrdainedPunishment);
                    t.ActivateComponent(t._p3HouseArrest);
                    t.ActivateComponent(t._p3RestrainingOrder);
                });
        });

        return builder.Build();
    }

    internal static bool HasOid(in EncounterWorldView world, Oid oid)
    {
        var id = (uint)oid;
        if (world.HasPrimaryBoss && world.PrimaryBoss.DataId == id && !world.PrimaryBoss.IsDead)
            return true;

        for (var i = 0; i < world.Actors.Length; i++)
        {
            if (world.Actors[i].DataId == id && !world.Actors[i].IsDead)
                return true;
        }
        return false;
    }

    internal static bool HasCast(in EncounterWorldView world, uint actionId)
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

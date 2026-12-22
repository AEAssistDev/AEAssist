using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Trust.EncounterSdk;
using AEAssist4.Trust.EncounterSdk.Components;
using AEAssist4.Trust.EncounterSdk.Packs;

namespace AEAssist4.TrustPacks.Ultimates;

/// <summary>
/// 绝境战副本 Boss 机制模块：究极神兵绝境战（UWU）。
/// 跨阶段 <see cref="EncounterComponent.KeepOnPhaseChange"/> 追踪蛮神觉醒状态（Garuda/Ifrit/Titan Awoken）与觉醒顺序入黑板；
/// 覆盖迦楼罗热风/分身/邪轮、伊弗利特灼热/冲锋/地火、泰坦三连土石流/石牢优先队列（PriorityQueue）、
/// 究极神兵追击/爆击/乱击（MandatoryHard 疾跑声明 + 光柱穿尾波 + 踩塔/连线）。
/// </summary>
[EncounterModule("uwu", 777u, 8722u, EncounterId = 539u, Category = TrustEncounterCategory.Ultimate)]
public sealed class UWUModule : EncounterModule
{
    /// <summary>原始 ContentFinderCondition / GroupID。</summary>
    public const uint SourceGroupId = 539u;

    /// <summary>原始 BNpcName / DynamicEvent NameID。</summary>
    public const uint SourceNameId = 2137u;

    /// <summary>时间轴同步等级（PlanLevel）。</summary>
    public const int SourcePlanLevel = 70;

    /// <summary>场地中心坐标（核对自 BossModReborn UWU.cs）。</summary>
    public static readonly Vector2 ArenaCenterXZ = new(100f, 100f);

    /// <summary>黑板中记录蛮神觉醒位掩码（bit0=Garuda, bit1=Ifrit, bit2=Titan）的键名。</summary>
    public const string AwokenMaskKey = "uwu_awoken_mask";

    /// <summary>黑板中记录蛮神觉醒顺序的序列通道（1=Garuda, 2=Ifrit, 3=Titan）。</summary>
    public const int PrimalOrderLane = 0;

    /// <summary>火神柱坐标黑板标签。</summary>
    public const string NailTag = "uwu_nail";

    /// <summary>超越界限光球黑板标签。</summary>
    public const string BeyondLimitsTag = "uwu_beyond_limits";

    /// <summary>攻略预设：国服野队主流（默认，兼容既有测试）。</summary>
    public const string PresetCnWild = "cn-wild";

    /// <summary>攻略预设：日服 Game8。</summary>
    public const string PresetJpGame8 = "jp-game8";

    /// <summary>攻略预设：欧美 PF。</summary>
    public const string PresetNaPf = "na-pf";

    /// <summary>攻略选项键：P3 泰坦三连石牢站位优先级。</summary>
    public const string OptP3GaolPriority = "p3.gaol_priority";

    /// <summary>攻略选项键：P4/P5 乱击八方分散构型。</summary>
    public const string OptP4SuppressionSpread = "p4.suppression_spread";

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

    private static readonly string[] NailLabels = ["NAIL-1", "NAIL-2", "NAIL-3", "NAIL-4"];
    private static readonly string[] BeyondLimitsLabels = ["LB-1", "LB-2", "LB-3", "LB-4"];

    /// <summary>实体 DataId 常量（核对自 BossModReborn UWUEnums）。</summary>
    public enum Oid : uint
    {
        /// <summary>P1 迦楼罗。</summary>
        Garuda = 0x2212u,
        /// <summary>P1 迦楼罗分身。</summary>
        GarudaSister = 0x2213u,
        /// <summary>锐羽。</summary>
        RazorPlume = 0x2214u,
        /// <summary>绢羽。</summary>
        SatinPlume = 0x2215u,
        /// <summary>刺羽。</summary>
        SpinyPlume = 0x2216u,
        /// <summary>P3 泰坦。</summary>
        Titan = 0x2217u,
        /// <summary>爆弹岩。</summary>
        BombBoulder = 0x2218u,
        /// <summary>花岗石牢。</summary>
        GraniteGaol = 0x2219u,
        /// <summary>P2 伊弗利特。</summary>
        Ifrit = 0x221Au,
        /// <summary>炎狱之楔。</summary>
        InfernalNail = 0x221Bu,
        /// <summary>P4 拉哈布雷亚。</summary>
        Lahabrea = 0x221Cu,
        /// <summary>魔导浮游炮。</summary>
        MagitekBit = 0x221Du,
        /// <summary>P4/P5 究极神兵。</summary>
        UltimaWeapon = 0x221Eu,
        /// <summary>爆击以太球。</summary>
        Aetheroplasm = 0x221Fu,
        /// <summary>终局以太球。</summary>
        Ultimaplasm = 0x2220u,
        /// <summary>辅助实体。</summary>
        Helper = 0x233Cu,
        /// <summary>刺羽护盾风罩。</summary>
        SpinyShield = 0x1E8F68u,
        /// <summary>石牢污泥池。</summary>
        GaolSludge = 0x1EA988u,
        /// <summary>超越界限光球。</summary>
        BeyondLimits = 0x1EA989u,
    }

    /// <summary>技能 ActionId 常量（核对自 BossModReborn UWUEnums）。</summary>
    public enum Aid : uint
    {
        /// <summary>P1 螺旋气流（11.7y 90° 扇形）。</summary>
        Slipstream = 11091u,
        /// <summary>P1 下行突风（11.7y 90° 顺劈）。</summary>
        Downburst = 11088u,
        /// <summary>P1 大气爆发全屏。</summary>
        AerialBlast = 11093u,
        /// <summary>P1 飞翎雨（3y 追踪圈）。</summary>
        FeatherRain = 11085u,
        /// <summary>P1 寒风之歌（Boss）。</summary>
        MistralSongBoss = 11074u,
        /// <summary>P1 寒风之歌（分身）。</summary>
        MistralSongAdds = 11083u,
        /// <summary>大龙卷风（8y 圆）。</summary>
        GreatWhirlwind = 11073u,
        /// <summary>烈风刃（5y 分摊）。</summary>
        Friction = 11080u,
        /// <summary>风暴眼（12..25y 月环）。</summary>
        EyeOfTheStorm = 11090u,
        /// <summary>邪轮旋风（8.7y 钢铁）。</summary>
        WickedWheel = 11086u,
        /// <summary>邪轮龙卷（觉醒二段月环）。</summary>
        WickedTornado = 11087u,
        /// <summary>分身邪轮旋风。</summary>
        WickedWheelSister = 11084u,
        /// <summary>超级气旋连线。</summary>
        Mesohigh = 11081u,
        /// <summary>刺羽死亡风暴（6.5y 圆）。</summary>
        Gigastorm = 11078u,

        /// <summary>P2 烈焰冲锋（49 × 18 直线）。</summary>
        CrimsonCyclone = 11103u,
        /// <summary>P2 觉醒十字冲锋（49 × 10 直线）。</summary>
        CrimsonCycloneCross = 11104u,
        /// <summary>P2 光辉炎柱（8y 圆）。</summary>
        RadiantPlumeAOE = 11105u,
        /// <summary>P2 地狱之火炎全屏。</summary>
        Hellfire = 11102u,
        /// <summary>P2 爆裂喷发（15y 径向击退）。</summary>
        VulcanBurst = 11095u,
        /// <summary>P2 烈焰焚烧三连顺劈（15y 120°）。</summary>
        Incinerate = 11094u,
        /// <summary>P2 炎狱锁链。</summary>
        InfernalFetters = 11289u,
        /// <summary>P2 灼热咆哮。</summary>
        InfernoHowl = 11099u,
        /// <summary>P2 灼热疾风（14y 圆）。</summary>
        SearingWind = 11100u,
        /// <summary>P2 地火喷发前摇。</summary>
        Eruption = 11097u,
        /// <summary>P2 地火喷发（8y 追击圈）。</summary>
        EruptionAOE = 11098u,
        /// <summary>P2 火焰粉碎（4y 分摊）。</summary>
        FlamingCrush = 11101u,

        /// <summary>P3 大地粉碎 1（18y 衰减）。</summary>
        Geocrush1 = 11517u,
        /// <summary>P3 大地之怒全屏。</summary>
        EarthenFury = 11152u,
        /// <summary>P3 岩石粉碎顺劈。</summary>
        RockBuster = 11106u,
        /// <summary>P3 掀山掌顺劈。</summary>
        MountainBuster = 11107u,
        /// <summary>P3 大地重压前摇。</summary>
        WeightOfTheLand = 11108u,
        /// <summary>P3 大地重压（6y 圈）。</summary>
        WeightOfTheLandAOE = 11109u,
        /// <summary>P3 大地粉碎 2。</summary>
        Geocrush2 = 11110u,
        /// <summary>P3 激震（24y 无视防击退）。</summary>
        Upheaval = 11111u,
        /// <summary>P3 爆弹岩爆破（6.3y 圆）。</summary>
        Burst = 11114u,
        /// <summary>P3 投石点名（Boss）。</summary>
        RockThrowBoss = 11115u,
        /// <summary>P3 投石点名（Helper）。</summary>
        RockThrowHelper = 11116u,
        /// <summary>P3 石牢爆炸（6y 圆）。</summary>
        FreefireGaol = 11118u,
        /// <summary>P3 泰坦本体土石流（44.55 × 6 直线）。</summary>
        LandslideBoss = 11119u,
        /// <summary>P3 辅助土石流。</summary>
        LandslideHelper = 11120u,
        /// <summary>P3 觉醒二段土石流（Boss）。</summary>
        LandslideBossAwakened = 11121u,
        /// <summary>P3 觉醒二段土石流（Helper）。</summary>
        LandslideHelperAwakened = 11298u,
        /// <summary>P3 怒震连击。</summary>
        Tumult = 11288u,
        /// <summary>P3 岩石爆破短咏唱提示。</summary>
        GraniteImpactShort = 11448u,

        /// <summary>P4 究极全屏（需坦克 LB3）。</summary>
        Ultima = 11147u,
        /// <summary>P4 魔导脉冲全屏。</summary>
        TankPurge = 11143u,
        /// <summary>P4 追踪激光（4y 死刑分散）。</summary>
        HomingLasers = 11131u,
        /// <summary>P4 究极追击。</summary>
        UltimatePredation = 11126u,
        /// <summary>P4 魔导爆发（14y 钢铁）。</summary>
        CeruleumVent = 11132u,
        /// <summary>P4 究极土石流。</summary>
        LandslideUltima = 11134u,
        /// <summary>P4 究极辅助土石流。</summary>
        LandslideUltimaHelper = 11135u,
        /// <summary>P4 究极爆击。</summary>
        UltimateAnnihilation = 11596u,
        /// <summary>P4 爆击以太球爆炸（6y 圆）。</summary>
        Aetheroplasm = 11137u,
        /// <summary>P5 究极乱击。</summary>
        UltimateSuppression = 11597u,
        /// <summary>P5 光柱前摇。</summary>
        LightPillar = 11138u,
        /// <summary>P5 光柱追击（3y 连爆）。</summary>
        LightPillarAOE = 11139u,
        /// <summary>P5 乱击大扇形（21.7y 150°）。</summary>
        MistralSongCone = 11150u,
        /// <summary>P5 魔导激光中。</summary>
        AetherochemicalLaserCenter = 11140u,
        /// <summary>P5 魔导激光右。</summary>
        AetherochemicalLaserRight = 11141u,
        /// <summary>P5 魔导激光左。</summary>
        AetherochemicalLaserLeft = 11142u,
        /// <summary>P5 扩散激光顺劈（18y 90°）。</summary>
        DiffractiveLaser = 11128u,
        /// <summary>P5 究极爆裂喷发（15y 击退）。</summary>
        VulcanBurstUltima = 11508u,
        /// <summary>P5 以太冲击波（10y 击退）。</summary>
        AethericBoom = 11144u,
        /// <summary>P5 终局撞球（8y 分摊）。</summary>
        AetheroplasmUltima = 11145u,
    }

    /// <summary>状态 StatusId 常量。</summary>
    public enum Sid : uint
    {
        /// <summary>花岗石牢定身。</summary>
        Fetters = 292u,
        /// <summary>炎狱锁链。</summary>
        InfernalFetters = 377u,
        /// <summary>高气压。</summary>
        ThermalHigh = 380u,
        /// <summary>低气压。</summary>
        ThermalLow = 1525u,
        /// <summary>蛮神觉醒状态（跨阶段追踪核心）。</summary>
        Woken = 1529u,
        /// <summary>超越界限状态。</summary>
        BeyondLimits = 1530u,
        /// <summary>吸附式以太炸药。</summary>
        ViscousAetheroplasm = 1532u,
        /// <summary>伊弗利特灼热风。</summary>
        SearingWind = 1578u,
    }

    /// <summary>头标 IconId 常量。</summary>
    public enum IconId : uint
    {
        /// <summary>寒风之歌绿标（16）。</summary>
        MistralSong = 16u,
        /// <summary>火焰粉碎分摊（117）。</summary>
        FlamingCrush = 117u,
    }

    /// <summary>连线 TetherId 常量。</summary>
    public enum TetherId : uint
    {
        /// <summary>超级气旋连线（4）。</summary>
        Mesohigh = 4u,
    }

    private readonly UwuAwokenTracker _awokenTracker;
    private readonly PersistentObjectTracker _beyondLimitsTracker;
    private readonly UwuRaidwideTracker _raidwideTracker;

    // P1 迦楼罗
    private readonly SelfTargetedAoe _p1Slipstream;
    private readonly Cleave _p1Downburst;
    private readonly SelfTargetedAoe _p1EyeOfTheStorm;
    private readonly SelfTargetedAoe _p1Gigastorm;
    private readonly StackWithCastTargets _p1Friction;
    private readonly AddsPriority _p1Plumes;
    private readonly UwuFeatherRainComponent _featherRain;
    private readonly UwuWickedWheelComponent _wickedWheel;
    private readonly UwuMistralMesohighComponent _mistralMesohigh;

    // P2 伊弗利特
    private readonly PersistentObjectTracker _p2NailTracker;
    private readonly AddsPriority _p2NailsPriority;
    private readonly SelfTargetedAoe _p2RadiantPlume;
    private readonly Knockback _p2VulcanBurst;
    private readonly Cleave _p2Incinerate;
    private readonly StackWithIcon _p2FlamingCrush;
    private readonly UwuSearingWindComponent _p2SearingWind;
    private readonly UwuCrimsonCycloneComponent _p2CrimsonCyclone;
    private readonly UwuEruptionChaserComponent _p2Eruptions;

    // P3 泰坦
    private readonly Cleave _p3RockBuster;
    private readonly Cleave _p3MountainBuster;
    private readonly LocationTargetedAoe _p3WeightOfTheLand;
    private readonly Knockback _p3Upheaval;
    private readonly SelfTargetedAoe _p3Burst;
    private readonly Voidzone _p3Sludge;
    private readonly AddsPriority _p3GaolPriority;
    private readonly UwuTitanLandslideComponent _p3Landslides;
    private readonly UwuTitanGaolsComponent _p3Gaols;

    // P4/P5 究极神兵
    private readonly SpreadFromCastTargets _p4HomingLasers;
    private readonly Cleave _p4DiffractiveLaser;
    private readonly Knockback _p4VulcanBurst;
    private readonly Knockback _p5AethericBoom;
    private readonly UwuPredationAnnihilationComponent _p4PredationAnnihilation;
    private readonly UwuUltimateSuppressionComponent _p5Suppression;

    /// <summary>构造 UWU 绝神兵模块并预分配全部跨阶段与阶段组件。</summary>
    public UWUModule()
        : base(SdkArenaBounds.Circle(ArenaCenterXZ, 20f))
    {
        _awokenTracker = new UwuAwokenTracker(this);
        _beyondLimitsTracker = new PersistentObjectTracker(this, (uint)Oid.BeyondLimits, BeyondLimitsTag, exposeToRadar: true, customRadarLabels: BeyondLimitsLabels, removeOnDestroy: true);
        _raidwideTracker = new UwuRaidwideTracker(this);

        _p1Slipstream = new SelfTargetedAoe(this, (uint)Aid.Slipstream, SdkHazardShape.Cone, 11.7f, MathF.PI / 4f);
        _p1Downburst = new Cleave(this, (uint)Aid.Downburst, SdkHazardShape.Cone, 11.7f, MathF.PI / 4f, activeOnlyDuringCast: true);
        _p1EyeOfTheStorm = new SelfTargetedAoe(this, (uint)Aid.EyeOfTheStorm, SdkHazardShape.Donut, 25f, 12f);
        _p1Gigastorm = new SelfTargetedAoe(this, (uint)Aid.Gigastorm, SdkHazardShape.Circle, 6.5f);
        _p1Friction = new StackWithCastTargets(this, (uint)Aid.Friction, 5f, 6, 8);
        _p1Plumes = new AddsPriority(this, (uint)Oid.SatinPlume, 95);
        _p1Plumes.AddTrackedDataId((uint)Oid.RazorPlume, 85);
        _p1Plumes.AddTrackedDataId((uint)Oid.SpinyPlume, 70);
        _featherRain = new UwuFeatherRainComponent(this);
        _wickedWheel = new UwuWickedWheelComponent(this);
        _mistralMesohigh = new UwuMistralMesohighComponent(this);

        _p2NailTracker = new PersistentObjectTracker(this, (uint)Oid.InfernalNail, NailTag, exposeToRadar: true, customRadarLabels: NailLabels, removeOnDestroy: true);
        _p2NailsPriority = new AddsPriority(this, (uint)Oid.InfernalNail, 95);
        _p2RadiantPlume = new SelfTargetedAoe(this, (uint)Aid.RadiantPlumeAOE, SdkHazardShape.Circle, 8f);
        _p2VulcanBurst = new Knockback(this, (uint)Aid.VulcanBurst, 15f, isRadial: true);
        _p2Incinerate = new Cleave(this, (uint)Aid.Incinerate, SdkHazardShape.Cone, 15f, MathF.PI / 3f, activeOnlyDuringCast: true);
        _p2FlamingCrush = new StackWithIcon(this, (uint)IconId.FlamingCrush, (uint)Aid.FlamingCrush, 4f, 5.1f, 4, 8);
        _p2SearingWind = new UwuSearingWindComponent(this);
        _p2CrimsonCyclone = new UwuCrimsonCycloneComponent(this);
        _p2Eruptions = new UwuEruptionChaserComponent(this);

        _p3RockBuster = new Cleave(this, (uint)Aid.RockBuster, SdkHazardShape.Cone, 10.55f, MathF.PI / 3f, activeOnlyDuringCast: true);
        _p3MountainBuster = new Cleave(this, (uint)Aid.MountainBuster, SdkHazardShape.Cone, 15.55f, MathF.PI / 4f, activeOnlyDuringCast: true);
        _p3WeightOfTheLand = new LocationTargetedAoe(this, (uint)Aid.WeightOfTheLandAOE, 6f);
        _p3Upheaval = new Knockback(this, (uint)Aid.Upheaval, 24f, isRadial: true, ignoreImmunity: true);
        _p3Burst = new SelfTargetedAoe(this, (uint)Aid.Burst, SdkHazardShape.Circle, 6.3f);
        _p3Sludge = new Voidzone(this, 6f, (uint)Oid.GaolSludge, (uint)Aid.FreefireGaol, 20f);
        _p3GaolPriority = new AddsPriority(this, (uint)Oid.GraniteGaol, 100);
        _p3Landslides = new UwuTitanLandslideComponent(this);
        _p3Gaols = new UwuTitanGaolsComponent(this);

        _p4HomingLasers = new SpreadFromCastTargets(this, (uint)Aid.HomingLasers, 4f);
        _p4DiffractiveLaser = new Cleave(this, (uint)Aid.DiffractiveLaser, SdkHazardShape.Cone, 18f, MathF.PI / 4f, activeOnlyDuringCast: true);
        _p4VulcanBurst = new Knockback(this, (uint)Aid.VulcanBurstUltima, 15f, isRadial: true);
        _p5AethericBoom = new Knockback(this, (uint)Aid.AethericBoom, 10f, isRadial: true);
        _p4PredationAnnihilation = new UwuPredationAnnihilationComponent(this);
        _p5Suppression = new UwuUltimateSuppressionComponent(this);

        OnInitializeComponents();
    }

    /// <inheritdoc />
    protected override void DeclareStrategies(IEncounterStrategyBuilder builder)
    {
        builder
            .AddOption(
                OptP3GaolPriority,
                "uwu.strat.p3_gaol_priority",
                ["PartySlotOrder", "H1MTSTD1D2D3D4H2", "DpsFirst_D1D2D3D4"],
                "PartySlotOrder")
            .AddOption(
                OptP4SuppressionSpread,
                "uwu.strat.p4_suppression_spread",
                ["ClockSpread", "RoleSplit_NS", "CounterClockSpread"],
                "ClockSpread")
            .AddPreset(
                PresetCnWild,
                "CN-Wild",
                PriorityStandardRoles,
                preferClockwise: true,
                optionValues: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    [OptP3GaolPriority] = "PartySlotOrder",
                    [OptP4SuppressionSpread] = "ClockSpread"
                })
            .AddPreset(
                PresetJpGame8,
                "JP-Game8",
                PriorityGame8,
                preferClockwise: true,
                optionValues: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    [OptP3GaolPriority] = "H1MTSTD1D2D3D4H2",
                    [OptP4SuppressionSpread] = "RoleSplit_NS"
                })
            .AddPreset(
                PresetNaPf,
                "NA-PF",
                PriorityStandardRoles,
                preferClockwise: false,
                optionValues: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    [OptP3GaolPriority] = "DpsFirst_D1D2D3D4",
                    [OptP4SuppressionSpread] = "CounterClockSpread"
                });
    }

    /// <inheritdoc />
    protected override void OnInitializeComponents()
    {
        ActivateComponent(_awokenTracker);
        ActivateComponent(_beyondLimitsTracker);
        ActivateComponent(_raidwideTracker);
    }

    /// <inheritdoc />
    protected override EncounterStateMachine BuildStateMachine()
    {
        var builder = new EncounterStateMachineBuilder();

        builder.Phase("P1_Garuda", p =>
        {
            p.State(0x100u, "p1_garuda", durationSec: 0f)
                .OnEnter(static m =>
                {
                    var u = (UWUModule)m;
                    u.ActivateComponent(u._p1Slipstream);
                    u.ActivateComponent(u._p1Downburst);
                    u.ActivateComponent(u._p1EyeOfTheStorm);
                    u.ActivateComponent(u._p1Gigastorm);
                    u.ActivateComponent(u._p1Friction);
                    u.ActivateComponent(u._p1Plumes);
                    u.ActivateComponent(u._featherRain);
                    u.ActivateComponent(u._wickedWheel);
                    u.ActivateComponent(u._mistralMesohigh);
                })
                .TransitionWhen(static (_, in w) => HasOidOrCast(in w, Oid.Ifrit, (uint)Aid.Hellfire, (uint)Aid.CrimsonCyclone), 0x200u);
        });

        builder.Phase("P2_Ifrit", p =>
        {
            p.State(0x200u, "p2_ifrit", durationSec: 0f)
                .OnEnter(static m =>
                {
                    var u = (UWUModule)m;
                    u.ActivateComponent(u._p2NailTracker);
                    u.ActivateComponent(u._p2NailsPriority);
                    u.ActivateComponent(u._p2RadiantPlume);
                    u.ActivateComponent(u._p2VulcanBurst);
                    u.ActivateComponent(u._p2Incinerate);
                    u.ActivateComponent(u._p2FlamingCrush);
                    u.ActivateComponent(u._p2SearingWind);
                    u.ActivateComponent(u._p2CrimsonCyclone);
                    u.ActivateComponent(u._p2Eruptions);
                })
                .TransitionWhen(static (_, in w) => HasOidOrCast(in w, Oid.Titan, (uint)Aid.Geocrush1, (uint)Aid.EarthenFury), 0x300u);
        });

        builder.Phase("P3_Titan", p =>
        {
            p.State(0x300u, "p3_titan", durationSec: 0f)
                .OnEnter(static m =>
                {
                    var u = (UWUModule)m;
                    u.ActivateComponent(u._p3RockBuster);
                    u.ActivateComponent(u._p3MountainBuster);
                    u.ActivateComponent(u._p3WeightOfTheLand);
                    u.ActivateComponent(u._p3Upheaval);
                    u.ActivateComponent(u._p3Burst);
                    u.ActivateComponent(u._p3Sludge);
                    u.ActivateComponent(u._p3GaolPriority);
                    u.ActivateComponent(u._p3Landslides);
                    u.ActivateComponent(u._p3Gaols);
                })
                .TransitionWhen(static (_, in w) => HasOidOrCast(in w, Oid.UltimaWeapon, (uint)Aid.Ultima, (uint)Aid.UltimatePredation), 0x400u);
        });

        builder.Phase("P4_Ultima", p =>
        {
            p.State(0x400u, "p4_predation_annihilation", durationSec: 0f)
                .OnEnter(static m =>
                {
                    var u = (UWUModule)m;
                    u.ActivateComponent(u._p4HomingLasers);
                    u.ActivateComponent(u._p4DiffractiveLaser);
                    u.ActivateComponent(u._p4VulcanBurst);
                    u.ActivateComponent(u._featherRain);
                    u.ActivateComponent(u._p2Eruptions);
                    u.ActivateComponent(u._p4PredationAnnihilation);
                })
                .TransitionWhen(static (_, in w) => HasCast(in w, (uint)Aid.UltimateSuppression) || HasCast(in w, (uint)Aid.LightPillar), 0x500u);
        });

        builder.Phase("P5_Suppression", p =>
        {
            p.State(0x500u, "p5_ultimate_suppression", durationSec: 0f)
                .Terminal()
                .OnEnter(static m =>
                {
                    var u = (UWUModule)m;
                    u.ActivateComponent(u._p4DiffractiveLaser);
                    u.ActivateComponent(u._p4VulcanBurst);
                    u.ActivateComponent(u._p5AethericBoom);
                    u.ActivateComponent(u._featherRain);
                    u.ActivateComponent(u._p2Eruptions);
                    u.ActivateComponent(u._p3GaolPriority);
                    u.ActivateComponent(u._mistralMesohigh);
                    u.ActivateComponent(u._p5Suppression);
                });
        });

        return builder.Build();
    }

    internal static bool HasOidOrCast(in EncounterWorldView world, Oid oid, uint aid1, uint aid2)
    {
        if (HasCast(in world, aid1) || HasCast(in world, aid2))
            return true;

        var target = (uint)oid;
        for (var i = 0; i < world.Actors.Length; i++)
        {
            if (world.Actors[i].DataId == target && !world.Actors[i].IsDead)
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

    internal static bool TryFindByOid(in EncounterWorldView world, Oid oid, out EncounterActor found)
    {
        var id = (uint)oid;
        if (world.HasPrimaryBoss && world.PrimaryBoss.DataId == id)
        {
            found = world.PrimaryBoss;
            return true;
        }

        for (var i = 0; i < world.Actors.Length; i++)
        {
            if (world.Actors[i].DataId == id)
            {
                found = world.Actors[i];
                return true;
            }
        }
        found = default;
        return false;
    }
}

using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Trust.EncounterSdk;
using AEAssist4.Trust.EncounterSdk.Components;
using AEAssist4.Trust.EncounterSdk.Packs;

namespace AEAssist4.TrustPacks.Ultimates;

/// <summary>
/// 绝境战副本 Boss 机制模块：巴哈姆特绝境战（UCOB）——全仓跨阶段联动旗舰标杆。
/// 完整覆盖 P1 双塔尼亚（拘束器落地坐标入黑板、顺劈、死刑换 T、旋风、火球、地火、黑球）→
/// P2 奈尔（NpcYell 2/3 段台词序列展开、冰火雷死宣净化、5 龙俯冲）→
/// P3 巴哈姆特（五连三重奏 + 群龙八重奏，灾厄三重奏按巴哈方位动态顺时针映射 P1 拘束器至 OT/Party/MT）→
/// P4 双体（复用 P1 拘束器与旋风/黑球/台词状态机）→ P5 黄金巴哈（百万核爆、双 T 分摊、多波穿尾地火）。
/// </summary>
[EncounterModule("ucob", 733u, 8159u, EncounterId = 280u, Category = TrustEncounterCategory.Ultimate)]
public sealed class UCOBModule : EncounterModule
{
    /// <summary>原始 ContentFinderCondition / GroupID。</summary>
    public const uint SourceGroupId = 280u;

    /// <summary>原始 BNpcName / DynamicEvent NameID。</summary>
    public const uint SourceNameId = 3210u;

    /// <summary>时间轴同步等级（PlanLevel）。</summary>
    public const int SourcePlanLevel = 70;

    /// <summary>P1 拘束器写入黑板空间注册表的统一标签。</summary>
    public const string NeurolinkTag = "neurolink";

    /// <summary>黑板中存放奈尔台词组合技动作码的序列通道。</summary>
    public const int QuoteSequenceLane = 0;

    /// <summary>黑板中记录最近一次奈尔台词 ID 的标量键。</summary>
    public const string LastQuoteYellKey = "ucob_last_quote_yell";

    /// <summary>黑板中记录当前 P3 三重奏阶段索引的标量键。</summary>
    public const string TrioStageKey = "ucob_trio_stage";

    /// <summary>黑板中记录 P3 灾厄三重奏巴哈姆特参考北向的向量键。</summary>
    public const string FellruinRefNorthKey = "ucob_fellruin_ref_north";

    /// <summary>黑板中记录当前玩家被动态分配的拘束器坐标键。</summary>
    public const string AssignedNeurolinkKey = "ucob_my_neurolink";

    /// <summary>攻略预设：国服果子 / 野生主流（顺时针 [0]=OT,[1]=Party,[2]=MT）。</summary>
    public const string PresetCnGuozi = "cn-guozi";

    /// <summary>攻略预设：日服 Game8（逆时针反转分配）。</summary>
    public const string PresetJpGame8 = "jp-game8";

    /// <summary>攻略预设：欧美 NAUR（按 P1 生成先后固定分配）。</summary>
    public const string PresetNaNaur = "na-naur";

    /// <summary>攻略选项键：P3 灾厄三重奏拘束器分配规则。</summary>
    public const string OptFellruinNeurolinkRule = "fellruin.neurolink_rule";

    /// <summary>攻略选项键：P3 天地三重奏踩塔优先级序列。</summary>
    public const string OptHeavensfallTowerPriority = "heavensfall.tower_priority";

    /// <summary>攻略选项键：P1 拘束器落点排布构型。</summary>
    public const string OptP1NeurolinkLayout = "p1.neurolink_layout";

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

    private static readonly string[] NeurolinkRadarLabels = ["NL-1", "NL-2", "NL-3"];

    /// <summary>实体 DataId 常量（核对自 BossModReborn UCOBEnums）。</summary>
    public enum Oid : uint
    {
        /// <summary>P1 / P4 双塔尼亚。</summary>
        Twintania = 0x1FDFu,
        /// <summary>黑球（Oviform）。</summary>
        Oviform = 0x1FE0u,
        /// <summary>P2 / P4 奈尔·神·达纳斯。</summary>
        NaelDeusDarnus = 0x1FE1u,
        /// <summary>奈尔分身（陨石流辅助实体）。</summary>
        NaelGeminus = 0x1FE2u,
        /// <summary>火龙（Firehorn）。</summary>
        Firehorn = 0x1FE3u,
        /// <summary>冰龙（Iceclaw）。</summary>
        Iceclaw = 0x1FE4u,
        /// <summary>雷龙（Thunderwing）。</summary>
        Thunderwing = 0x1FE5u,
        /// <summary>暗龙（TailOfDarkness）。</summary>
        TailOfDarkness = 0x1FE6u,
        /// <summary>光龙（FangOfLight）。</summary>
        FangOfLight = 0x1FE7u,
        /// <summary>P3 / P5 巴哈姆特至尊。</summary>
        BahamutPrime = 0x1FE8u,
        /// <summary>P5 转阶段不死鸟。</summary>
        Phoenix = 0x1FE9u,
        /// <summary>通用机制辅助实体。</summary>
        Helper = 0x18D6u,
        /// <summary>场地事件辅助实体。</summary>
        EventHelper = 0x1EA1A1u,
        /// <summary>旋风地面危险实体。</summary>
        VoidzoneTwister = 0x1E8910u,
        /// <summary>液体地狱火池。</summary>
        VoidzoneLiquidHell = 0x1E88FEu,
        /// <summary>P1 坦克引导落地的拘束器（EventObj）。</summary>
        Neurolink = 0x1E88FFu,
        /// <summary>P2 死宣白圈净化池。</summary>
        VoidzoneSalvation = 0x1E91D4u,
        /// <summary>超新星地面黑池。</summary>
        VoidzoneHypernova = 0x1E91C1u,
        /// <summary>P3 进场红月。</summary>
        BahamutMoon = 0x1EA7E5u,
        /// <summary>大地摇动残留土池。</summary>
        VoidzoneEarthShaker = 0x1E9663u,
    }

    /// <summary>技能 ActionId 常量（核对自 BossModReborn UCOBEnums）。</summary>
    public enum Aid : uint
    {
        /// <summary>P1 平 A。</summary>
        AutoAttackP1 = 9895u,
        /// <summary>P1 / P4 魔力吐息顺劈（12y 120° 扇形）。</summary>
        Plummet = 9896u,
        /// <summary>P1 / P4 死刑（4.0s 读条，触发换 T）。</summary>
        DeathSentence = 9897u,
        /// <summary>旋风咏唱（2.0s）。</summary>
        Twister = 9898u,
        /// <summary>旋风触发秒杀击退。</summary>
        TwisterAOE = 9899u,
        /// <summary>火球点名 4y 分摊。</summary>
        Fireball = 9900u,
        /// <summary>液体地狱 6y 连点炎池。</summary>
        LiquidHell = 9901u,
        /// <summary>魔力炼成（生成黑球）。</summary>
        Generate = 9902u,
        /// <summary>黑球爆破（8y 圆，需拘束器内接球）。</summary>
        Hatch = 9903u,
        /// <summary>漏球全屏爆炸。</summary>
        DeepHatch = 9904u,
        /// <summary>P3 灾厄三重奏以太溢流（必须站入 P1 拘束器）。</summary>
        AethericProfusion = 9905u,
        /// <summary>双塔俯冲（60+R × 8 直线 + 旋风）。</summary>
        TwistingDive = 9906u,
        /// <summary>双塔狂暴。</summary>
        TwinFury = 9907u,

        /// <summary>P2 平 A。</summary>
        AutoAttackP2 = 9908u,
        /// <summary>巴哈姆特之爪 5 连击。</summary>
        BahamutsClaw = 9909u,
        /// <summary>凶鸟尖喙死刑（强制换 T）。</summary>
        Ravensbeak = 9910u,
        /// <summary>天地崩溃视觉前摇。</summary>
        HeavensfallVisual = 9911u,
        /// <summary>天地崩溃中心径向 11y 击退。</summary>
        Heavensfall = 9912u,
        /// <summary>热离子爆发 24.5y 22.5° 扇形。</summary>
        ThermionicBurst = 9913u,
        /// <summary>P4 百万核爆全屏。</summary>
        MegaflareRaidwide = 9914u,
        /// <summary>钢铁战车（8.55y 圆形）。</summary>
        IronChariot = 9915u,
        /// <summary>月环（6..22y 环形）。</summary>
        LunarDynamo = 9916u,
        /// <summary>热离子光束（4y 全员分摊）。</summary>
        ThermionicBeam = 9917u,
        /// <summary>凶鸟冲（3y 分散 + 击退）。</summary>
        RavenDive = 9918u,
        /// <summary>超新星 5y 地面黑池。</summary>
        Hypernova = 9919u,
        /// <summary>陨石流（4y 分散）。</summary>
        MeteorStream = 9920u,
        /// <summary>达拉加布俯冲（5y 死刑跳）。</summary>
        DalamudDive = 9921u,
        /// <summary>P2 巴哈姆特的宠爱（召唤五龙）。</summary>
        BahamutsFavor = 9922u,
        /// <summary>奈尔月神俯冲（60+R × 8 直线）。</summary>
        LunarDive = 9923u,
        /// <summary>奈尔狂暴。</summary>
        WhiteFury = 9924u,
        /// <summary>P2 火龙连线 4y 火球。</summary>
        FireballP2 = 9925u,
        /// <summary>P2 冰龙点名。</summary>
        Iceball = 9926u,
        /// <summary>P2 雷龙链状闪电点名。</summary>
        ChainLightning = 9927u,
        /// <summary>P2 链状闪电 5y 分散判定。</summary>
        ChainLightningAOE = 9928u,
        /// <summary>P2 暗龙死亡宣告。</summary>
        Deathstorm = 9929u,
        /// <summary>P2 光龙救赎之翼（4y 圆，落地生成白圈净化池）。</summary>
        WingsOfSalvation = 9930u,
        /// <summary>火龙俯冲（52 × 20 直线）。</summary>
        Cauterize1 = 9931u,
        /// <summary>冰龙俯冲。</summary>
        Cauterize2 = 9932u,
        /// <summary>雷龙俯冲。</summary>
        Cauterize3 = 9933u,
        /// <summary>暗龙俯冲。</summary>
        Cauterize4 = 9934u,
        /// <summary>光龙俯冲。</summary>
        Cauterize5 = 9935u,

        /// <summary>P3 平 A。</summary>
        AutoAttackP3 = 9936u,
        /// <summary>第七灵灾（径向 11y 击退）。</summary>
        SeventhUmbralEra = 9937u,
        /// <summary>灾厄之炎。</summary>
        CalamitousFlame = 9938u,
        /// <summary>灾厄烈焰（需坦克 LB）。</summary>
        CalamitousBlaze = 9939u,
        /// <summary>核爆吐息（29.2y 90° 顺劈）。</summary>
        FlareBreath = 9940u,
        /// <summary>平击死刑。</summary>
        Flatten = 9941u,
        /// <summary>十亿核爆全屏。</summary>
        Gigaflare = 9942u,
        /// <summary>暴风之翼连线死刑。</summary>
        TempestWing = 9943u,
        /// <summary>暴风之翼 5y 击退。</summary>
        TempestWingAOE = 9944u,
        /// <summary>大地摇动前摇。</summary>
        EarthShaker = 9945u,
        /// <summary>大地摇动 60y 90° 引导扇形。</summary>
        EarthShakerAOE = 9946u,
        /// <summary>百万核爆 5y 分散。</summary>
        MegaflareSpread = 9948u,
        /// <summary>百万核爆 6y 黄圈。</summary>
        MegaflarePuddle = 9949u,
        /// <summary>百万核爆分摊。</summary>
        MegaflareStack = 9950u,
        /// <summary>百万核爆 3y 踩塔。</summary>
        MegaflareTower = 9951u,
        /// <summary>漏塔爆炸。</summary>
        MegaflareStrike = 9952u,
        /// <summary>巴哈百万核爆俯冲（64.2 × 12 直线）。</summary>
        MegaflareDive = 9953u,
        /// <summary>进军三重奏。</summary>
        QuickmarchTrio = 9954u,
        /// <summary>黑炎三重奏。</summary>
        BlackfireTrio = 9955u,
        /// <summary>灾厄三重奏。</summary>
        FellruinTrio = 9956u,
        /// <summary>天地三重奏。</summary>
        HeavensfallTrio = 9957u,
        /// <summary>连击三重奏。</summary>
        TenstrikeTrio = 9958u,
        /// <summary>群龙八重奏。</summary>
        GrandOctet = 9959u,

        /// <summary>P4 巴哈姆特的宠爱。</summary>
        BahamutsFavorP4 = 9960u,

        /// <summary>P5 百万核爆转场。</summary>
        Teraflare = 9961u,
        /// <summary>P5 死亡轮回首击（4y 双 T 分摊）。</summary>
        AkhMorn = 9962u,
        /// <summary>P5 死亡轮回后续连击。</summary>
        AkhMornAOE = 9963u,
        /// <summary>P5 永世之哀（4y 8 人分摊）。</summary>
        MornAfah = 9964u,
        /// <summary>P5 狂暴首击。</summary>
        Enrage = 9965u,
        /// <summary>P5 狂暴连击。</summary>
        EnrageAOE = 9966u,
        /// <summary>P5 百亿核爆视觉咏唱。</summary>
        Exaflare = 9967u,
        /// <summary>P5 地火首跳（6y 圆）。</summary>
        ExaflareFirst = 9968u,
        /// <summary>P5 地火后续步进（6y 圆，步距 8y，间隔 1.5s）。</summary>
        ExaflareRest = 9969u,
        /// <summary>P5 不死鸟重生之炎。</summary>
        FlamesOfRebirth = 9970u,
        /// <summary>P5 化作黄金巴哈。</summary>
        BecomeGolden = 9991u,
    }

    /// <summary>状态 StatusId 常量。</summary>
    public enum Sid : uint
    {
        /// <summary>死亡宣告。</summary>
        Doom = 210u,
        /// <summary>麻痹。</summary>
        Paralysis = 216u,
        /// <summary>伤害提高。</summary>
        DamageUp = 290u,
        /// <summary>站在拘束器内。</summary>
        Neurolink = 344u,
        /// <summary>火龙灼热 Debuff。</summary>
        Firescorched = 464u,
        /// <summary>冰龙冻结 Debuff。</summary>
        Icebitten = 465u,
        /// <summary>雷龙雷击 Debuff。</summary>
        Thunderstruck = 466u,
        /// <summary>转阶段击倒定身。</summary>
        DownForTheCount = 783u,
        /// <summary>斩击耐性大幅降低（强制换 T）。</summary>
        SlashingResistanceDownII = 1272u,
        /// <summary>接球魔力过敏。</summary>
        ManaHypersensitivity = 1434u,
    }

    /// <summary>头标 IconId 常量。</summary>
    public enum IconId : uint
    {
        /// <summary>龙俯冲点名（20）。</summary>
        Cauterize = 20u,
        /// <summary>百万核爆分摊点名（39）。</summary>
        MegaflareStack = 39u,
        /// <summary>大地摇动点名（40）。</summary>
        Earthshaker = 40u,
        /// <summary>巴哈俯冲点名（41）。</summary>
        MegaflareDive = 41u,
        /// <summary>双塔俯冲点名（42）。</summary>
        TwistingDive = 42u,
        /// <summary>火球点名（117）。</summary>
        Fireball = 117u,
        /// <summary>黑球点名（118）。</summary>
        Generate = 118u,
        /// <summary>奈尔俯冲点名（119）。</summary>
        LunarDive = 119u,
    }

    /// <summary>连线 TetherId 常量。</summary>
    public enum TetherId : uint
    {
        /// <summary>暴风之翼连线（4）。</summary>
        TempestWing = 4u,
        /// <summary>火龙火球连线（5）。</summary>
        Fireball = 5u,
    }

    /// <summary>P2/P3/P4 奈尔台词 NpcYell 常量（核对自 BossModReborn Quote.cs）。</summary>
    public enum NpcYellId : ushort
    {
        /// <summary>月环 -> 钢铁。</summary>
        DynamoChariot = 6492,
        /// <summary>月环 -> 分摊。</summary>
        DynamoBeam = 6493,
        /// <summary>分摊 -> 钢铁。</summary>
        BeamChariot = 6494,
        /// <summary>分摊 -> 月环。</summary>
        BeamDynamo = 6495,
        /// <summary>分散 -> 钢铁。</summary>
        DiveChariot = 6496,
        /// <summary>分散 -> 月环。</summary>
        DiveDynamo = 6497,
        /// <summary>陨石流 -> 死刑跳。</summary>
        StreamDalamud = 6500,
        /// <summary>死刑跳 -> 分摊。</summary>
        DalamudBeam = 6501,
        /// <summary>分散 -> 月环 -> 陨石流（3 段）。</summary>
        DiveDynamoStream = 6502,
        /// <summary>月环 -> 分散 -> 陨石流（3 段）。</summary>
        DynamoDiveStream = 6503,
        /// <summary>钢铁 -> 分摊 -> 分散（3 段）。</summary>
        ChariotBeamDive = 6504,
        /// <summary>钢铁 -> 分散 -> 分摊（3 段）。</summary>
        ChariotDiveBeam = 6505,
        /// <summary>月环 -> 分散 -> 分摊（3 段）。</summary>
        DynamoDiveBeam = 6506,
        /// <summary>月环 -> 钢铁 -> 分散（3 段）。</summary>
        DynamoChariotDive = 6507,
    }

    // ─────────────────────────── 预分配常驻跨阶段组件（0 B 热路径） ───────────────────────────

    private readonly PersistentObjectTracker _neurolinkTracker;
    private readonly UcobHatchTracker _hatchTracker;
    private readonly UcobTwisterTracker _twisterTracker;
    private readonly UcobNaelQuoteTracker _naelQuoteTracker;

    // ─────────────────────────── 预分配阶段局部组件（0 B 阶段切换） ───────────────────────────

    private readonly Cleave _p1Plummet;
    private readonly TankSwap _p1DeathSentence;
    private readonly StackWithIcon _p1Fireball;
    private readonly UcobLiquidHellComponent _liquidHell;

    private readonly Knockback _heavensfallKnockback;
    private readonly SelfTargetedAoe _thermionicBurst;
    private readonly TankSwap _p2Ravensbeak;
    private readonly Voidzone _hypernovaVoidzone;
    private readonly UcobP2BahamutsFavorComponent _p2Favor;
    private readonly UcobP2CauterizeComponent _p2Cauterize;

    private readonly Knockback _p3SeventhUmbralKnockback;
    private readonly Cleave _p3FlareBreath;
    private readonly TankSwap _p3Flatten;
    private readonly UnavoidableDamage _p3Gigaflare;
    private readonly Tethers _p3TempestWing;
    private readonly UcobP3TowerPriorityComponent _p3MegaflareTowers;
    private readonly UcobP3DiveSupportComponent _p3DiveSupport;
    private readonly UcobP3EarthShakerComponent _p3EarthShaker;
    private readonly UcobP3FellruinNeurolinkComponent _p3Fellruin;
    private readonly StackWithIcon _p3HeavensfallFireball;
    private readonly UcobP3GrandOctetComponent _p3GrandOctet;

    private readonly UnavoidableDamage _p4MegaflareRaidwide;

    private readonly UcobP5TeraflareStackComponent _p5TeraflareStack;
    private readonly StackWithCastTargets _p5MornAfah;
    private readonly SharedTankbuster _p5AkhMorn;
    private readonly Exaflare _p5Exaflare;

    /// <summary>构造 UCOB 绝巴哈旗舰机制模块并预分配全部跨阶段与阶段组件。</summary>
    public UCOBModule()
        : base(SdkArenaBounds.Circle(Vector2.Zero, 21f))
    {
        _neurolinkTracker = new PersistentObjectTracker(
            this,
            (uint)Oid.Neurolink,
            NeurolinkTag,
            exposeToRadar: true,
            customRadarLabels: NeurolinkRadarLabels,
            removeOnDestroy: false);
        _hatchTracker = new UcobHatchTracker(this);
        _twisterTracker = new UcobTwisterTracker(this);
        _naelQuoteTracker = new UcobNaelQuoteTracker(this);

        _p1Plummet = new Cleave(this, (uint)Aid.Plummet, SdkHazardShape.Cone, 12f, MathF.PI / 3f, activeOnlyDuringCast: true);
        _p1DeathSentence = new TankSwap(this, (uint)Aid.DeathSentence, (uint)Sid.SlashingResistanceDownII, minVulnStacks: 1);
        _p1Fireball = new StackWithIcon(this, (uint)IconId.Fireball, (uint)Aid.Fireball, 4f, 5.3f, 4, 8);
        _liquidHell = new UcobLiquidHellComponent(this);

        _heavensfallKnockback = new Knockback(this, (uint)Aid.Heavensfall, 11f, isRadial: true, ignoreImmunity: false);
        _thermionicBurst = new SelfTargetedAoe(this, (uint)Aid.ThermionicBurst, SdkHazardShape.Cone, 24.5f, MathF.PI / 16f);
        _p2Ravensbeak = new TankSwap(this, (uint)Aid.Ravensbeak, (uint)Sid.SlashingResistanceDownII, minVulnStacks: 1);
        _hypernovaVoidzone = new Voidzone(this, 5f, (uint)Oid.VoidzoneHypernova, (uint)Aid.Hypernova, 18f);
        _p2Favor = new UcobP2BahamutsFavorComponent(this);
        _p2Cauterize = new UcobP2CauterizeComponent(this);

        _p3SeventhUmbralKnockback = new Knockback(this, (uint)Aid.SeventhUmbralEra, 11f, isRadial: true, ignoreImmunity: false);
        _p3FlareBreath = new Cleave(this, (uint)Aid.FlareBreath, SdkHazardShape.Cone, 29.2f, MathF.PI / 4f, activeOnlyDuringCast: true);
        _p3Flatten = new TankSwap(this, (uint)Aid.Flatten);
        _p3Gigaflare = new UnavoidableDamage(this, (uint)Aid.Gigaflare, severity: 5, hintCode: "ucob_gigaflare");
        _p3TempestWing = new Tethers(this, (uint)TetherId.TempestWing, minStretchDistanceYalms: 14f, durationSec: 9f);
        _p3MegaflareTowers = new UcobP3TowerPriorityComponent(this);
        _p3DiveSupport = new UcobP3DiveSupportComponent(this);
        _p3EarthShaker = new UcobP3EarthShakerComponent(this);
        _p3Fellruin = new UcobP3FellruinNeurolinkComponent(this);
        _p3HeavensfallFireball = new StackWithIcon(this, (uint)IconId.Fireball, (uint)Aid.Fireball, 4f, 5.3f, 8, 8);
        _p3GrandOctet = new UcobP3GrandOctetComponent(this);

        _p4MegaflareRaidwide = new UnavoidableDamage(this, (uint)Aid.MegaflareRaidwide, severity: 5, hintCode: "ucob_megaflare");

        _p5TeraflareStack = new UcobP5TeraflareStackComponent(this);
        _p5MornAfah = new StackWithCastTargets(this, (uint)Aid.MornAfah, 4f, 8, 8);
        _p5AkhMorn = new SharedTankbuster(this, (uint)Aid.AkhMorn, 4f);
        _p5Exaflare = new Exaflare(
            this,
            radiusYalms: 6f,
            firstActionId: (uint)Aid.ExaflareFirst,
            moveActionId: (uint)Aid.ExaflareRest,
            defaultStepDistance: 8f,
            defaultIntervalSec: 1.5f,
            defaultExplosions: 6,
            maxShown: 4);

        OnInitializeComponents();
    }

    /// <inheritdoc />
    protected override void DeclareStrategies(IEncounterStrategyBuilder builder)
    {
        builder
            .AddOption(
                OptFellruinNeurolinkRule,
                "ucob.strat.fellruin_neurolink_rule",
                ["Clockwise_OT_Party_MT", "CounterClockwise_MT_Party_OT", "Fixed_SpawnOrder"],
                "Clockwise_OT_Party_MT")
            .AddOption(
                OptHeavensfallTowerPriority,
                "ucob.strat.heavensfall_tower_priority",
                ["H1MTSTD1D2D3D4H2", "MTSTH1H2D1D2D3D4"],
                "H1MTSTD1D2D3D4H2")
            .AddOption(
                OptP1NeurolinkLayout,
                "ucob.strat.p1_neurolink_layout",
                ["CenterTriangle", "EdgeLine"],
                "CenterTriangle")
            .AddPreset(
                PresetCnGuozi,
                "CN-Guozi",
                PriorityHealerBookends,
                preferClockwise: true,
                optionValues: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    [OptFellruinNeurolinkRule] = "Clockwise_OT_Party_MT",
                    [OptHeavensfallTowerPriority] = "H1MTSTD1D2D3D4H2",
                    [OptP1NeurolinkLayout] = "CenterTriangle"
                })
            .AddPreset(
                PresetJpGame8,
                "JP-Game8",
                PriorityHealerBookends,
                preferClockwise: false,
                optionValues: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    [OptFellruinNeurolinkRule] = "CounterClockwise_MT_Party_OT",
                    [OptHeavensfallTowerPriority] = "H1MTSTD1D2D3D4H2",
                    [OptP1NeurolinkLayout] = "CenterTriangle"
                })
            .AddPreset(
                PresetNaNaur,
                "NA-NAUR",
                PriorityStandardRoles,
                preferClockwise: true,
                optionValues: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    [OptFellruinNeurolinkRule] = "Fixed_SpawnOrder",
                    [OptHeavensfallTowerPriority] = "MTSTH1H2D1D2D3D4",
                    [OptP1NeurolinkLayout] = "EdgeLine"
                });
    }

    /// <inheritdoc />
    protected override void OnInitializeComponents()
    {
        ActivateComponent(_neurolinkTracker);
        ActivateComponent(_hatchTracker);
        ActivateComponent(_twisterTracker);
        ActivateComponent(_naelQuoteTracker);
    }

    /// <inheritdoc />
    protected override EncounterStateMachine BuildStateMachine()
    {
        var builder = new EncounterStateMachineBuilder();

        // P1：双塔尼亚
        builder.Phase("P1_Twintania", p =>
        {
            p.State(0x100u, "p1_twintania", durationSec: 0f)
                .OnEnter(static m =>
                {
                    var u = (UCOBModule)m;
                    u._hatchTracker.Mode = UcobHatchTracker.HatchPhaseMode.P1;
                    u._hatchTracker.Active = true;
                    u.ActivateComponent(u._p1Plummet);
                    u.ActivateComponent(u._p1DeathSentence);
                    u.ActivateComponent(u._p1Fireball);
                    u.ActivateComponent(u._liquidHell);
                })
                .TransitionWhen(static (_, in world) => IsP2Active(in world), nextStateId: 0x200u);
        });

        // P2：奈尔·神·达纳斯
        builder.Phase("P2_Nael", p =>
        {
            p.State(0x200u, "p2_nael", durationSec: 0f)
                .OnEnter(static m =>
                {
                    var u = (UCOBModule)m;
                    u._hatchTracker.Active = false;
                    u.ActivateComponent(u._heavensfallKnockback);
                    u.ActivateComponent(u._thermionicBurst);
                    u.ActivateComponent(u._p2Ravensbeak);
                    u.ActivateComponent(u._hypernovaVoidzone);
                    u.ActivateComponent(u._p2Favor);
                    u.ActivateComponent(u._p2Cauterize);
                })
                .TransitionWhen(static (_, in world) => IsP3Active(in world), nextStateId: 0x300u);
        });

        // P3：巴哈姆特至尊（进军 / 黑炎 / 灾厄 / 天地 / 连击 / 群龙八重奏）
        builder.Phase("P3_Bahamut", p =>
        {
            p.State(0x300u, "p3_quickmarch_blackfire", durationSec: 0f)
                .OnEnter(static m =>
                {
                    var u = (UCOBModule)m;
                    u.Blackboard.SetInt64(TrioStageKey, 1L);
                    u.ActivateP3BaseComponents();
                })
                .TransitionWhen(static (m, in world) =>
                {
                    if (IsP5Active(in world))
                        return true;
                    if (IsP4Active(in world))
                        return true;
                    return HasCastOrActor(in world, (uint)Aid.FellruinTrio)
                        || HasCastOrActor(in world, (uint)Aid.AethericProfusion)
                        || HasCastOrActor(in world, (uint)Aid.HeavensfallTrio)
                        || HasCastOrActor(in world, (uint)Aid.TenstrikeTrio)
                        || HasCastOrActor(in world, (uint)Aid.GrandOctet);
                }, nextStateId: 0x310u);

            p.State(0x310u, "p3_fellruin_trio", durationSec: 0f)
                .OnEnter(static m =>
                {
                    var u = (UCOBModule)m;
                    u.Blackboard.SetInt64(TrioStageKey, 3L);
                    u.ActivateP3BaseComponents();
                    u.ActivateComponent(u._p3Fellruin);
                })
                .TransitionWhen(static (_, in world) =>
                    HasCastOrActor(in world, (uint)Aid.HeavensfallTrio)
                    || HasCastOrActor(in world, (uint)Aid.TenstrikeTrio)
                    || HasCastOrActor(in world, (uint)Aid.GrandOctet)
                    || IsP4Active(in world)
                    || IsP5Active(in world), nextStateId: 0x320u);

            p.State(0x320u, "p3_heavensfall_trio", durationSec: 0f)
                .OnEnter(static m =>
                {
                    var u = (UCOBModule)m;
                    u.Blackboard.SetInt64(TrioStageKey, 4L);
                    u.DeactivateComponent(u._p3Fellruin);
                    u.ActivateP3BaseComponents();
                    u.ActivateComponent(u._heavensfallKnockback);
                    u.ActivateComponent(u._thermionicBurst);
                    u.ActivateComponent(u._hypernovaVoidzone);
                    u.ActivateComponent(u._p3HeavensfallFireball);
                })
                .TransitionWhen(static (_, in world) =>
                    HasCastOrActor(in world, (uint)Aid.TenstrikeTrio)
                    || HasCastOrActor(in world, (uint)Aid.GrandOctet)
                    || IsP4Active(in world)
                    || IsP5Active(in world), nextStateId: 0x330u);

            p.State(0x330u, "p3_tenstrike_trio", durationSec: 0f)
                .OnEnter(static m =>
                {
                    var u = (UCOBModule)m;
                    u.Blackboard.SetInt64(TrioStageKey, 5L);
                    u._hatchTracker.Mode = UcobHatchTracker.HatchPhaseMode.Tenstrike;
                    u._hatchTracker.Active = true;
                    u.ActivateP3BaseComponents();
                })
                .TransitionWhen(static (_, in world) =>
                    HasCastOrActor(in world, (uint)Aid.GrandOctet)
                    || IsP4Active(in world)
                    || IsP5Active(in world), nextStateId: 0x340u);

            p.State(0x340u, "p3_grand_octet", durationSec: 0f)
                .OnEnter(static m =>
                {
                    var u = (UCOBModule)m;
                    u.Blackboard.SetInt64(TrioStageKey, 6L);
                    u._hatchTracker.Active = false;
                    u.ActivateP3BaseComponents();
                    u.ActivateComponent(u._p3GrandOctet);
                })
                .TransitionWhen(static (_, in world) => IsP4Active(in world) || IsP5Active(in world), nextStateId: 0x400u);
        });

        // P4：双体（双塔尼亚 + 奈尔）
        builder.Phase("P4_Adds", p =>
        {
            p.State(0x400u, "p4_adds", durationSec: 0f)
                .OnEnter(static m =>
                {
                    var u = (UCOBModule)m;
                    u._hatchTracker.Mode = UcobHatchTracker.HatchPhaseMode.Adds;
                    u._hatchTracker.Active = true;
                    u.ActivateComponent(u._p1Plummet);
                    u.ActivateComponent(u._p1DeathSentence);
                    u.ActivateComponent(u._p2Ravensbeak);
                    u.ActivateComponent(u._liquidHell);
                    u.ActivateComponent(u._p4MegaflareRaidwide);
                })
                .TransitionWhen(static (_, in world) => IsP5Active(in world), nextStateId: 0x500u);
        });

        // P5：黄金巴哈姆特
        builder.Phase("P5_GoldenBahamut", p =>
        {
            p.State(0x500u, "p5_golden_bahamut", durationSec: 0f)
                .Terminal()
                .OnEnter(static m =>
                {
                    var u = (UCOBModule)m;
                    u._hatchTracker.Active = false;
                    u.ActivateComponent(u._p5TeraflareStack);
                    u.ActivateComponent(u._p5MornAfah);
                    u.ActivateComponent(u._p5AkhMorn);
                    u.ActivateComponent(u._p5Exaflare);
                });
        });

        return builder.Build();
    }

    private void ActivateP3BaseComponents()
    {
        ActivateComponent(_p3SeventhUmbralKnockback);
        ActivateComponent(_p3FlareBreath);
        ActivateComponent(_p3Flatten);
        ActivateComponent(_p3Gigaflare);
        ActivateComponent(_p3TempestWing);
        ActivateComponent(_p3MegaflareTowers);
        ActivateComponent(_p3DiveSupport);
        ActivateComponent(_p3EarthShaker);
    }

    private static bool IsP2Active(in EncounterWorldView world)
    {
        if (HasCastOrActor(in world, (uint)Aid.Heavensfall)
            || HasCastOrActor(in world, (uint)Aid.ThermionicBurst)
            || HasCastOrActor(in world, (uint)Aid.BahamutsFavor)
            || HasCastOrActor(in world, (uint)Aid.Ravensbeak))
        {
            return true;
        }

        for (var i = 0; i < world.Actors.Length; i++)
        {
            var a = world.Actors[i];
            if (a.DataId == (uint)Oid.NaelDeusDarnus && !a.IsDead)
                return true;
        }
        return false;
    }

    private static bool IsP3Active(in EncounterWorldView world)
    {
        if (HasCastOrActor(in world, (uint)Aid.SeventhUmbralEra)
            || HasCastOrActor(in world, (uint)Aid.CalamitousFlame)
            || HasCastOrActor(in world, (uint)Aid.QuickmarchTrio)
            || HasCastOrActor(in world, (uint)Aid.BlackfireTrio)
            || HasCastOrActor(in world, (uint)Aid.FellruinTrio)
            || HasCastOrActor(in world, (uint)Aid.AethericProfusion)
            || HasCastOrActor(in world, (uint)Aid.HeavensfallTrio)
            || HasCastOrActor(in world, (uint)Aid.TenstrikeTrio)
            || HasCastOrActor(in world, (uint)Aid.GrandOctet))
        {
            return true;
        }

        for (var i = 0; i < world.Actors.Length; i++)
        {
            var a = world.Actors[i];
            if (a.DataId == (uint)Oid.BahamutPrime && !a.IsDead)
                return true;
        }
        return false;
    }

    private static bool IsP4Active(in EncounterWorldView world)
    {
        if (HasCastOrActor(in world, (uint)Aid.BahamutsFavorP4)
            || HasCastOrActor(in world, (uint)Aid.MegaflareRaidwide))
        {
            return true;
        }

        var twinTargetable = false;
        var naelTargetable = false;
        for (var i = 0; i < world.Actors.Length; i++)
        {
            var a = world.Actors[i];
            if (a.IsDead || !a.IsTargetable)
                continue;
            if (a.DataId == (uint)Oid.Twintania)
                twinTargetable = true;
            else if (a.DataId == (uint)Oid.NaelDeusDarnus)
                naelTargetable = true;
        }
        return twinTargetable && naelTargetable;
    }

    private static bool IsP5Active(in EncounterWorldView world)
    {
        return HasCastOrActor(in world, (uint)Aid.Teraflare)
            || HasCastOrActor(in world, (uint)Aid.FlamesOfRebirth)
            || HasCastOrActor(in world, (uint)Aid.BecomeGolden)
            || HasCastOrActor(in world, (uint)Aid.MornAfah)
            || HasCastOrActor(in world, (uint)Aid.AkhMorn)
            || HasCastOrActor(in world, (uint)Aid.Exaflare)
            || HasCastOrActor(in world, (uint)Aid.ExaflareFirst);
    }

    internal static bool HasCastOrActor(in EncounterWorldView world, uint actionId)
    {
        if (world.HasPrimaryBoss && world.PrimaryBoss.IsCasting && world.PrimaryBoss.CastActionId == actionId)
            return true;

        for (var i = 0; i < world.Actors.Length; i++)
        {
            var a = world.Actors[i];
            if (a.IsCasting && a.CastActionId == actionId)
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

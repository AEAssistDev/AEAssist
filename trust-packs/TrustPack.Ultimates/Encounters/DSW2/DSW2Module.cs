using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Trust.EncounterSdk;
using AEAssist4.Trust.EncounterSdk.Components;
using AEAssist4.Trust.EncounterSdk.Packs;

namespace AEAssist4.TrustPacks.Ultimates;

/// <summary>
/// 绝境战副本 Boss 机制模块：幻想龙诗绝境战本体（DSW2，P2–P7）。
/// 完整覆盖 P2 骑神（雷枪/圣杖 16y 陨石击退逆像 + 双重凝视）、P3 尼德霍格（麻将踩塔 + 龙眼）、
/// P4 邪眼（红蓝连线换色）、P5 伪典（风枪/至天之阵死宣踩塔 + 凝视）、
/// P6 双龙（十字火 + 灭杀誓言 <see cref="EncounterComponent.KeepOnPhaseChange"/> 跨阶段写入黑板）、
/// P7 骑神托尔丹（三一 + 三叉地火 <see cref="SdkTrailingWaveSpec"/> + 冰火剑）。
/// </summary>
[EncounterModule("dsw2", 968u, 12604u, EncounterId = 788u, Category = TrustEncounterCategory.Ultimate)]
public sealed class DSW2Module : EncounterModule
{
    /// <summary>原始 ContentFinderCondition / GroupID。</summary>
    public const uint SourceGroupId = 788u;

    /// <summary>原始 BNpcName / DynamicEvent NameID。</summary>
    public const uint SourceNameId = 11319u;

    /// <summary>时间轴同步等级（PlanLevel）。</summary>
    public const int SourcePlanLevel = 90;

    /// <summary>场地中心坐标（核对自 BossModReborn DSW2.cs）。</summary>
    public static readonly Vector2 ArenaCenterXZ = new(100f, 100f);

    /// <summary>黑板中记录当前灭杀誓言持有者实体 ID 的键名。</summary>
    public const string MortalVowHolderKey = "dsw2_mortal_vow_holder";

    /// <summary>黑板中记录灭杀誓言传递次数的键名。</summary>
    public const string MortalVowProgressKey = "dsw2_mortal_vow_progress";

    /// <summary>黑板中记录已持有灭杀赎罪（不可重复接毒）小队掩码的键名。</summary>
    public const string MortalAtonementMaskKey = "dsw2_mortal_atonement_mask";

    /// <summary>黑板中记录灭杀誓言持有者地标标签。</summary>
    public const string MortalVowTag = "dsw2_mortal_vow";

    /// <summary>攻略预设：国服野队主流（默认）。</summary>
    public const string PresetCnWild = "cn-wild";

    /// <summary>攻略预设：日服 Game8。</summary>
    public const string PresetJpGame8 = "jp-game8";

    /// <summary>攻略预设：欧美 PF。</summary>
    public const string PresetNaPf = "na-pf";

    /// <summary>攻略选项键：P2 圣杖陨石顺逆时针与职能锚点规则。</summary>
    public const string OptP2SanctityMeteor = "p2.sanctity_meteor";

    /// <summary>攻略选项键：P3 尼德霍格麻将踩塔职能优先级。</summary>
    public const string OptP3NidhoggTowerPriority = "p3.nidhogg_tower_priority";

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

    /// <summary>实体 DataId 常量（核对自 BossModReborn DSW2Enums）。</summary>
    public enum Oid : uint
    {
        /// <summary>P2 骑神托尔丹。</summary>
        BossP2 = 0x313Cu,
        /// <summary>P3 尼德霍格。</summary>
        BossP3 = 0x313Du,
        /// <summary>P3 尼德霍格分身龙。</summary>
        NidhoggDrake = 0x313Eu,
        /// <summary>P4 蓝球。</summary>
        AzurePrice = 0x313Fu,
        /// <summary>P4 黄球。</summary>
        GildedPrice = 0x3140u,
        /// <summary>P4 左眼（红）。</summary>
        LeftEye = 0x3141u,
        /// <summary>P4 右眼（蓝）。</summary>
        RightEye = 0x3142u,
        /// <summary>P5 伪典骑神托尔丹。</summary>
        BossP5 = 0x3143u,
        /// <summary>P6 尼德霍格。</summary>
        NidhoggP6 = 0x3144u,
        /// <summary>P6 赫拉斯瓦尔格。</summary>
        HraesvelgrP6 = 0x3145u,
        /// <summary>P7 骑神托尔丹龙王形态。</summary>
        DragonKingThordan = 0x3148u,
        /// <summary>P2 神圣彗星。</summary>
        HolyComet = 0x312Fu,
        /// <summary>P6 十字火球。</summary>
        ScarletPrice = 0x33B6u,
        /// <summary>P5 陨石圆。</summary>
        MeteorCircle = 0x3660u,
        /// <summary>P2 冰池。</summary>
        VoidzoneIce = 0x1EB682u,
        /// <summary>P2 火池。</summary>
        VoidzoneFire = 0x1EB686u,
        /// <summary>P5 旋风。</summary>
        VoidzoneTwister = 0x1E8910u,
        /// <summary>P5 液体天国炎池。</summary>
        VoidzoneLiquidHeaven = 0x1EB684u,
        /// <summary>P5 死宣净化白圈。</summary>
        VoidzoneCleanse = 0x1EB685u,
    }

    /// <summary>技能 ActionId 常量（核对自 BossModReborn DSW2Enums）。</summary>
    public enum Aid : uint
    {
        // P2
        /// <summary>阿斯卡隆隐秘之仁（50y 30° 扇形）。</summary>
        AscalonsMercyConcealedAOE = 25545u,
        /// <summary>阿斯卡隆之威顺劈（50y 60°）。</summary>
        AscalonsMight = 25541u,
        /// <summary>古代爆震全屏。</summary>
        AncientQuaga = 25542u,
        /// <summary>天踵死刑换 T。</summary>
        HeavenlyHeel = 25543u,
        /// <summary>雷枪视觉读条。</summary>
        StrengthOfTheWard = 25555u,
        /// <summary>螺旋突刺（52 × 16 直线）。</summary>
        SpiralThrust = 25556u,
        /// <summary>重击震荡 1–5（6y→30y 同心环）。</summary>
        HeavyImpactHit1 = 25558u,
        /// <summary>重击震荡 2。</summary>
        HeavyImpactHit2 = 25559u,
        /// <summary>重击震荡 3。</summary>
        HeavyImpactHit3 = 25560u,
        /// <summary>重击震荡 4。</summary>
        HeavyImpactHit4 = 25561u,
        /// <summary>重击震荡 5。</summary>
        HeavyImpactHit5 = 25562u,
        /// <summary>次元塌陷（9y 圆）。</summary>
        DimensionalCollapseAOE = 25564u,
        /// <summary>雷枪踩塔（3y）。</summary>
        Conviction1AOE = 25567u,
        /// <summary>圣杖视觉读条。</summary>
        SanctityofTheWard = 25569u,
        /// <summary>邪龙凝视。</summary>
        DragonsGaze = 25552u,
        /// <summary>邪龙凝视判定。</summary>
        DragonsGazeAOE = 25553u,
        /// <summary>苍天之桩（7y 四角火圈）。</summary>
        HeavensStakeAOE = 28591u,
        /// <summary>苍天之桩月环（15..30y）。</summary>
        HeavensStakeDonut = 28592u,
        /// <summary>圣杖 1 踩塔（3y）。</summary>
        Conviction2AOE = 29564u,
        /// <summary>圣杖 2 踩塔（3y）。</summary>
        Conviction3AOE = 28651u,
        /// <summary>信念不动（16y 中心径向击退）。</summary>
        FaithUnmoving = 25308u,
        /// <summary>大挥击右左。</summary>
        BroadSwingRL = 25536u,
        /// <summary>大挥击左右。</summary>
        BroadSwingLR = 25537u,
        /// <summary>大挥击判定（40y 120°）。</summary>
        BroadSwingAOE = 25538u,
        /// <summary>终极终焉全屏。</summary>
        UltimateEndAOE = 25534u,

        // P3
        /// <summary>终焉合唱全屏。</summary>
        FinalChorusAOE = 26377u,
        /// <summary>堕天龙炎冲（麻将 1–3）。</summary>
        DiveFromGrace = 26381u,
        /// <summary>暗黑龙俯冲踩塔（5y）。</summary>
        DarkdragonDive = 26385u,
        /// <summary>先钢后月。</summary>
        GnashAndLash = 26386u,
        /// <summary>先月后钢。</summary>
        LashAndGnash = 26387u,
        /// <summary>暴君之眼（6y 分摊）。</summary>
        EyeOfTheTyrant = 26388u,
        /// <summary>咬噬之轮（8y 钢铁）。</summary>
        GnashingWheel = 26389u,
        /// <summary>鞭笞之轮（8..40y 月环）。</summary>
        LashingWheel = 26390u,
        /// <summary>武神枪（62 × 8 引导直线）。</summary>
        Geirskogul = 26378u,
        /// <summary>龙枪扇形（13y 90°）。</summary>
        DrachenlanceAOE = 26380u,
        /// <summary>4 塔（1–4 人踩塔）。</summary>
        DarkdragonDive1 = 26391u,
        /// <summary>4 塔 2 人。</summary>
        DarkdragonDive2 = 26392u,
        /// <summary>4 塔 3 人。</summary>
        DarkdragonDive3 = 26393u,
        /// <summary>4 塔 4 人。</summary>
        DarkdragonDive4 = 26394u,
        /// <summary>灵魂连线死刑（5y）。</summary>
        SoulTether = 26396u,

        // P4
        /// <summary>怨恨全屏。</summary>
        Resentment = 26810u,
        /// <summary>憎恶连线。</summary>
        Hatebound = 26814u,
        /// <summary>蓝球爆炸（6y）。</summary>
        FlareStar = 26815u,
        /// <summary>黄球爆炸（6y）。</summary>
        FlareNova = 26817u,
        /// <summary>幻象冲（4y 分散换色）。</summary>
        MirageDiveAOE = 26820u,
        /// <summary>愤怒浸透全屏。</summary>
        SteepInRage = 26813u,

        // P5
        /// <summary>风枪（至天之怒）。</summary>
        WrathOfTheHeavens = 27529u,
        /// <summary>双塔俯冲（60 × 10）。</summary>
        TwistingDive = 27531u,
        /// <summary>旋风。</summary>
        Twister = 27532u,
        /// <summary>龙俯冲 1（48 × 20）。</summary>
        Cauterize1 = 27533u,
        /// <summary>龙俯冲 2。</summary>
        Cauterize2 = 27534u,
        /// <summary>液体天国（6y 炎池）。</summary>
        LiquidHeaven = 27537u,
        /// <summary>圣坛核爆（8y 圆）。</summary>
        AltarFlareAOE = 25573u,
        /// <summary>空次元月环（6..70y）。</summary>
        EmptyDimension = 25306u,
        /// <summary>至天之阵。</summary>
        DeathOfTheHeavens = 27538u,
        /// <summary>狂怒长枪（50 × 10）。</summary>
        SpearOfTheFuryP5 = 27539u,
        /// <summary>死亡宣告施加。</summary>
        Deathstorm = 27540u,
        /// <summary>救赎之翼（4y 白圈）。</summary>
        WingsOfSalvationAOE = 27542u,
        /// <summary>苍天之炎。</summary>
        Heavensflame = 25310u,
        /// <summary>苍天之炎分散（10y）。</summary>
        HeavensflameAOE = 25311u,

        // P6
        /// <summary>暴风雪月环（20..35y）。</summary>
        SwirlingBlizzard = 27960u,
        /// <summary>灭杀誓言施加（5y 圆）。</summary>
        MortalVowApply = 27952u,
        /// <summary>灭杀誓言传递（5y 圆）。</summary>
        MortalVowPass = 27953u,
        /// <summary>阿克阿法分摊。</summary>
        AkhAfahNAOE = 27972u,
        /// <summary>圣翼左近。</summary>
        HallowedWingsLN = 27939u,
        /// <summary>圣翼左远。</summary>
        HallowedWingsLF = 27940u,
        /// <summary>圣翼右近。</summary>
        HallowedWingsRN = 27942u,
        /// <summary>圣翼右远。</summary>
        HallowedWingsRF = 27943u,
        /// <summary>尼德霍格俯冲（80 × 22）。</summary>
        CauterizeN = 27966u,
        /// <summary>赫拉斯瓦尔格俯冲（80 × 22）。</summary>
        CauterizeH = 27967u,
        /// <summary>十字火（44 × 6 十字）。</summary>
        FlameBlast = 26409u,
        /// <summary>热翼侧边直线（50 × 21）。</summary>
        HotWingAOE = 27948u,
        /// <summary>热尾中场直线（50 × 16）。</summary>
        HotTailAOE = 27950u,
        /// <summary>双龙落地（衰减）。</summary>
        TouchdownAOE = 28903u,

        // P7
        /// <summary>阿斯卡隆火剑（8y 钢铁）。</summary>
        FlamesOfAscalon = 28049u,
        /// <summary>阿斯卡隆冰剑（8..50y 月环）。</summary>
        IceOfAscalon = 28050u,
        /// <summary>百亿核爆之刃前摇。</summary>
        ExaflaresEdge = 28059u,
        /// <summary>三叉地火首跳（6y 圆，步距 7y，间隔 1.9s）。</summary>
        ExaflaresEdgeFirst = 28060u,
        /// <summary>三叉地火后续推进。</summary>
        ExaflaresEdgeRest = 28061u,
        /// <summary>三一（暗 MT 3y）。</summary>
        TrinityAOE1 = 28063u,
        /// <summary>三一（光 OT 3y）。</summary>
        TrinityAOE2 = 28064u,
        /// <summary>三一（最近 3y）。</summary>
        TrinityAOE3 = 28065u,
        /// <summary>死亡轮回之刃踩塔 1。</summary>
        AkhMornsEdgeAOEFirstNormal1 = 29452u,
        /// <summary>死亡轮回之刃踩塔 2。</summary>
        AkhMornsEdgeAOEFirstNormal2 = 29453u,
        /// <summary>死亡轮回之刃坦克塔。</summary>
        AkhMornsEdgeAOEFirstTanks = 29454u,
        /// <summary>十亿核爆之刃衰减 1。</summary>
        GigaflaresEdgeAOE1 = 28058u,
        /// <summary>十亿核爆之刃衰减 2。</summary>
        GigaflaresEdgeAOE2 = 28114u,
        /// <summary>十亿核爆之刃衰减 3。</summary>
        GigaflaresEdgeAOE3 = 28115u,
    }

    /// <summary>状态 StatusId 常量。</summary>
    public enum Sid : uint
    {
        /// <summary>P2 陨石点名。</summary>
        Prey = 562u,
        /// <summary>P6 热病。</summary>
        Pyretic = 960u,
        /// <summary>P7 冰火剑通用机制状态（Extra 0x12A=火, 0x12B=冰）。</summary>
        GenericMechanic = 2056u,
        /// <summary>P3 麻将 1。</summary>
        Jump1 = 3004u,
        /// <summary>P3 麻将 2。</summary>
        Jump2 = 3005u,
        /// <summary>P3 麻将 3。</summary>
        Jump3 = 3006u,
        /// <summary>P3 原地跳。</summary>
        JumpCenter = 2755u,
        /// <summary>P3 前跳。</summary>
        JumpForward = 2756u,
        /// <summary>P3 后跳。</summary>
        JumpBackward = 2757u,
        /// <summary>P4 红线（爪）。</summary>
        Clawbound = 2775u,
        /// <summary>P4 蓝线（牙）。</summary>
        Fangbound = 2776u,
        /// <summary>P5 至天死宣。</summary>
        Doom = 2976u,
        /// <summary>P6 灭杀誓言（跨阶段持久化核心）。</summary>
        MortalVow = 2896u,
        /// <summary>P6 灭杀赎罪。</summary>
        MortalAtonement = 2897u,
        /// <summary>P6 扩散之炎（5y 分散）。</summary>
        SpreadingFlames = 2758u,
        /// <summary>P6 纠缠之炎（4y 双人分摊）。</summary>
        EntangledFlames = 2759u,
    }

    /// <summary>头标 IconId 常量。</summary>
    public enum IconId : uint
    {
        /// <summary>P5 风枪蓝标（14）。</summary>
        SkywardLeapP5 = 14u,
        /// <summary>P2 圣杖陨石点名（285）。</summary>
        Prey = 285u,
        /// <summary>P2 雷枪蓝标（330）。</summary>
        SkywardLeapP2 = 330u,
        /// <summary>P5 苍天之炎圆形（281）。</summary>
        HeavensflameCircle = 281u,
        /// <summary>P5 苍天之炎三角（282）。</summary>
        HeavensflameTriangle = 282u,
        /// <summary>P5 苍天之炎方形（283）。</summary>
        HeavensflameSquare = 283u,
        /// <summary>P5 苍天之炎叉形（284）。</summary>
        HeavensflameCross = 284u,
    }

    /// <summary>连线 TetherId 常量。</summary>
    public enum TetherId : uint
    {
        /// <summary>P5 螺旋穿刺线（5）。</summary>
        SpiralPierce = 5u,
        /// <summary>P2/P3 冲锋/灵魂死刑线（84）。</summary>
        HolyShieldBash = 84u,
        /// <summary>P6 火吐息线（194）。</summary>
        FlameBreath = 194u,
        /// <summary>P6 冰吐息线（195）。</summary>
        IceBreath = 195u,
    }

    private static readonly ConcentricRingStep[] HeavyImpactSteps =
    [
        new() { Shape = SdkHazardShape.Circle, OuterRadiusYalms = 6f, DelaySec = 6.0f, ActionId = (uint)Aid.HeavyImpactHit1 },
        new() { Shape = SdkHazardShape.Donut, InnerRadiusYalms = 6f, OuterRadiusYalms = 12f, DelaySec = 7.9f, ActionId = (uint)Aid.HeavyImpactHit2 },
        new() { Shape = SdkHazardShape.Donut, InnerRadiusYalms = 12f, OuterRadiusYalms = 18f, DelaySec = 9.8f, ActionId = (uint)Aid.HeavyImpactHit3 },
        new() { Shape = SdkHazardShape.Donut, InnerRadiusYalms = 18f, OuterRadiusYalms = 24f, DelaySec = 11.7f, ActionId = (uint)Aid.HeavyImpactHit4 },
        new() { Shape = SdkHazardShape.Donut, InnerRadiusYalms = 24f, OuterRadiusYalms = 30f, DelaySec = 13.6f, ActionId = (uint)Aid.HeavyImpactHit5 },
    ];

    // 跨阶段持久组件（灭杀誓言 P6→P7）
    private readonly Dsw2MortalVowTracker _mortalVowTracker;

    // P2 骑神
    private readonly Cleave _ascalonsMight;
    private readonly SelfTargetedAoe _ascalonsMercy;
    private readonly TankSwap _heavenlyHeel;
    private readonly UnavoidableDamage _ancientQuaga;
    private readonly SelfTargetedAoe _spiralThrust;
    private readonly ConcentricAoes _heavyImpact;
    private readonly LocationTargetedAoe _dimensionalCollapse;
    private readonly BaitAway _skywardLeapP2;
    private readonly Towers _conviction1Towers;
    private readonly Towers _conviction2Towers;
    private readonly Towers _conviction3Towers;
    private readonly SelfTargetedAoe _heavensStakeCircles;
    private readonly SelfTargetedAoe _heavensStakeDonut;
    private readonly Voidzone _p2FireVoidzone;
    private readonly Voidzone _p2IceVoidzone;
    private readonly Knockback _faithUnmoving;
    private readonly Dsw2DragonsGazeComponent _dragonsGaze;
    private readonly Dsw2BroadSwingComponent _broadSwing;
    private readonly Dsw2P2SanctityMeteorComponent _p2SanctityMeteor;

    // P3 尼德霍格
    private readonly SelfTargetedAoe _p3Drachenlance;
    private readonly SelfTargetedAoe _p3Geirskogul;
    private readonly StackWithCastTargets _p3EyeOfTheTyrant;
    private readonly Tethers _p3SoulTether;
    private readonly Dsw2P3GnashLashComponent _p3GnashLash;
    private readonly Dsw2P3DiveFromGraceComponent _p3DiveFromGrace;

    // P4 邪眼
    private readonly Dsw2P4HateboundComponent _p4Hatebound;
    private readonly UnavoidableDamage _p4SteepInRage;

    // P5 伪典
    private readonly SelfTargetedAoe _p5TwistingDive;
    private readonly SelfTargetedAoe _p5Cauterize1;
    private readonly SelfTargetedAoe _p5Cauterize2;
    private readonly SelfTargetedAoe _p5Spear;
    private readonly SelfTargetedAoe _p5EmptyDimension;
    private readonly LocationTargetedAoe _p5AltarFlare;
    private readonly Tethers _p5SpiralPierce;
    private readonly BaitAway _p5SkywardLeap;
    private readonly Twister _p5Twister;
    private readonly Voidzone _p5LiquidHeaven;
    private readonly AddsPriority _p5MeteorPriority;
    private readonly Dsw2P5DeathOfTheHeavensComponent _p5DeathOfHeavens;

    // P6 双龙
    private readonly SelfTargetedAoe _p6SwirlingBlizzard;
    private readonly SelfTargetedAoe _p6FlameBlastCross;
    private readonly SelfTargetedAoe _p6HotWing;
    private readonly SelfTargetedAoe _p6HotTail;
    private readonly SelfTargetedAoe _p6CauterizeN;
    private readonly SelfTargetedAoe _p6CauterizeH;
    private readonly StayMove _p6Pyretic;
    private readonly Tethers _p6FlameBreathTether;
    private readonly Tethers _p6IceBreathTether;
    private readonly Dsw2P6HallowedAndFlamesComponent _p6HallowedAndFlames;

    // P7 骑神托尔丹
    private readonly Dsw2P7TrinityComponent _p7Trinity;
    private readonly Dsw2P7ExaflaresEdgeComponent _p7ExaflaresEdge;
    private readonly Dsw2P7FlamesIceComponent _p7FlamesIce;
    private readonly Towers _p7AkhMornsEdgeTowers;
    private readonly LocationTargetedAoe _p7GigaflaresEdge;

    /// <summary>构造 DSW2 绝龙诗本体模块并预分配全部组件。</summary>
    public DSW2Module()
        : base(SdkArenaBounds.Circle(ArenaCenterXZ, 21f))
    {
        _mortalVowTracker = new Dsw2MortalVowTracker(this);

        _ascalonsMight = new Cleave(this, (uint)Aid.AscalonsMight, SdkHazardShape.Cone, 50f, MathF.PI / 6f, activeOnlyDuringCast: true);
        _ascalonsMercy = new SelfTargetedAoe(this, (uint)Aid.AscalonsMercyConcealedAOE, SdkHazardShape.Cone, 50f, MathF.PI / 12f);
        _heavenlyHeel = new TankSwap(this, (uint)Aid.HeavenlyHeel);
        _ancientQuaga = new UnavoidableDamage(this, (uint)Aid.AncientQuaga, 5, "dsw2_ancient_quaga");
        _spiralThrust = new SelfTargetedAoe(this, (uint)Aid.SpiralThrust, SdkHazardShape.Rect, 52f, 8f);
        _heavyImpact = new ConcentricAoes(this, HeavyImpactSteps, triggerActionId: (uint)Aid.HeavyImpactHit1);
        _dimensionalCollapse = new LocationTargetedAoe(this, (uint)Aid.DimensionalCollapseAOE, 9f);
        _skywardLeapP2 = new BaitAway(this, SdkHazardShape.Circle, 24f, iconId: (uint)IconId.SkywardLeapP2);
        _conviction1Towers = new Towers(this, (uint)Aid.Conviction1AOE, 3f, 1, 1);
        _conviction2Towers = new Towers(this, (uint)Aid.Conviction2AOE, 3f, 1, 1);
        _conviction3Towers = new Towers(this, (uint)Aid.Conviction3AOE, 3f, 1, 1);
        _heavensStakeCircles = new SelfTargetedAoe(this, (uint)Aid.HeavensStakeAOE, SdkHazardShape.Circle, 7f);
        _heavensStakeDonut = new SelfTargetedAoe(this, (uint)Aid.HeavensStakeDonut, SdkHazardShape.Donut, 30f, 15f);
        _p2FireVoidzone = new Voidzone(this, 7f, (uint)Oid.VoidzoneFire);
        _p2IceVoidzone = new Voidzone(this, 7f, (uint)Oid.VoidzoneIce);
        _faithUnmoving = new Knockback(this, (uint)Aid.FaithUnmoving, 16f, isRadial: true);
        _dragonsGaze = new Dsw2DragonsGazeComponent(this);
        _broadSwing = new Dsw2BroadSwingComponent(this);
        _p2SanctityMeteor = new Dsw2P2SanctityMeteorComponent(this);

        _p3Drachenlance = new SelfTargetedAoe(this, (uint)Aid.DrachenlanceAOE, SdkHazardShape.Cone, 13f, MathF.PI / 4f);
        _p3Geirskogul = new SelfTargetedAoe(this, (uint)Aid.Geirskogul, SdkHazardShape.Rect, 62f, 4f);
        _p3EyeOfTheTyrant = new StackWithCastTargets(this, (uint)Aid.EyeOfTheTyrant, 6f, 6, 8);
        _p3SoulTether = new Tethers(this, (uint)TetherId.HolyShieldBash, minStretchDistanceYalms: 15f, durationSec: 8f);
        _p3GnashLash = new Dsw2P3GnashLashComponent(this);
        _p3DiveFromGrace = new Dsw2P3DiveFromGraceComponent(this);

        _p4Hatebound = new Dsw2P4HateboundComponent(this);
        _p4SteepInRage = new UnavoidableDamage(this, (uint)Aid.SteepInRage, 5, "dsw2_steep_in_rage");

        _p5TwistingDive = new SelfTargetedAoe(this, (uint)Aid.TwistingDive, SdkHazardShape.Rect, 60f, 5f);
        _p5Cauterize1 = new SelfTargetedAoe(this, (uint)Aid.Cauterize1, SdkHazardShape.Rect, 48f, 10f);
        _p5Cauterize2 = new SelfTargetedAoe(this, (uint)Aid.Cauterize2, SdkHazardShape.Rect, 48f, 10f);
        _p5Spear = new SelfTargetedAoe(this, (uint)Aid.SpearOfTheFuryP5, SdkHazardShape.Rect, 50f, 5f);
        _p5EmptyDimension = new SelfTargetedAoe(this, (uint)Aid.EmptyDimension, SdkHazardShape.Donut, 70f, 6f);
        _p5AltarFlare = new LocationTargetedAoe(this, (uint)Aid.AltarFlareAOE, 8f);
        _p5SpiralPierce = new Tethers(this, (uint)TetherId.SpiralPierce, minStretchDistanceYalms: 25f, durationSec: 9f);
        _p5SkywardLeap = new BaitAway(this, SdkHazardShape.Circle, 24f, iconId: (uint)IconId.SkywardLeapP5);
        _p5Twister = new Twister(this, (uint)Aid.Twister, 2.0f);
        _p5LiquidHeaven = new Voidzone(this, 6f, (uint)Oid.VoidzoneLiquidHeaven, (uint)Aid.LiquidHeaven, 25f);
        _p5MeteorPriority = new AddsPriority(this, (uint)Oid.MeteorCircle, 95);
        _p5DeathOfHeavens = new Dsw2P5DeathOfTheHeavensComponent(this);

        _p6SwirlingBlizzard = new SelfTargetedAoe(this, (uint)Aid.SwirlingBlizzard, SdkHazardShape.Donut, 35f, 20f);
        _p6FlameBlastCross = new SelfTargetedAoe(this, (uint)Aid.FlameBlast, SdkHazardShape.Cross, 44f, 3f);
        _p6HotWing = new SelfTargetedAoe(this, (uint)Aid.HotWingAOE, SdkHazardShape.Rect, 50f, 10.5f);
        _p6HotTail = new SelfTargetedAoe(this, (uint)Aid.HotTailAOE, SdkHazardShape.Rect, 50f, 8f);
        _p6CauterizeN = new SelfTargetedAoe(this, (uint)Aid.CauterizeN, SdkHazardShape.Rect, 80f, 11f);
        _p6CauterizeH = new SelfTargetedAoe(this, (uint)Aid.CauterizeH, SdkHazardShape.Rect, 80f, 11f);
        _p6Pyretic = new StayMove(this, pyreticStatusId: (uint)Sid.Pyretic);
        _p6FlameBreathTether = new Tethers(this, (uint)TetherId.FlameBreath, minStretchDistanceYalms: 15f, durationSec: 8f);
        _p6IceBreathTether = new Tethers(this, (uint)TetherId.IceBreath, minStretchDistanceYalms: 15f, durationSec: 8f);
        _p6HallowedAndFlames = new Dsw2P6HallowedAndFlamesComponent(this);

        _p7Trinity = new Dsw2P7TrinityComponent(this);
        _p7ExaflaresEdge = new Dsw2P7ExaflaresEdgeComponent(this);
        _p7FlamesIce = new Dsw2P7FlamesIceComponent(this);
        _p7AkhMornsEdgeTowers = new Towers(this, (uint)Aid.AkhMornsEdgeAOEFirstNormal1, 4f, 1, 4);
        _p7GigaflaresEdge = new LocationTargetedAoe(this, (uint)Aid.GigaflaresEdgeAOE1, 18f);

        OnInitializeComponents();
    }

    /// <inheritdoc />
    protected override void DeclareStrategies(IEncounterStrategyBuilder builder)
    {
        builder
            .AddOption(
                OptP2SanctityMeteor,
                "dsw2.strat.p2_sanctity_meteor",
                ["Standard_Clockwise", "Game8_FixedRole", "NaPf_CounterClockwise"],
                "Standard_Clockwise")
            .AddOption(
                OptP3NidhoggTowerPriority,
                "dsw2.strat.p3_nidhogg_tower_priority",
                ["MTSTH1H2D1D2D3D4", "H1MTSTD1D2D3D4H2"],
                "MTSTH1H2D1D2D3D4")
            .AddPreset(
                PresetCnWild,
                "CN-Wild",
                PriorityStandardRoles,
                preferClockwise: true,
                optionValues: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    [OptP2SanctityMeteor] = "Standard_Clockwise",
                    [OptP3NidhoggTowerPriority] = "MTSTH1H2D1D2D3D4"
                })
            .AddPreset(
                PresetJpGame8,
                "JP-Game8",
                PriorityGame8,
                preferClockwise: true,
                optionValues: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    [OptP2SanctityMeteor] = "Game8_FixedRole",
                    [OptP3NidhoggTowerPriority] = "H1MTSTD1D2D3D4H2"
                })
            .AddPreset(
                PresetNaPf,
                "NA-PF",
                PriorityStandardRoles,
                preferClockwise: false,
                optionValues: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    [OptP2SanctityMeteor] = "NaPf_CounterClockwise",
                    [OptP3NidhoggTowerPriority] = "MTSTH1H2D1D2D3D4"
                });
    }

    /// <inheritdoc />
    protected override void OnInitializeComponents()
    {
        ActivateComponent(_mortalVowTracker);
    }

    /// <inheritdoc />
    protected override EncounterStateMachine BuildStateMachine()
    {
        var builder = new EncounterStateMachineBuilder();

        builder.Phase("P2_Thordan", p =>
        {
            p.State(0x200u, "p2_thordan", durationSec: 0f)
                .OnEnter(static m =>
                {
                    var d = (DSW2Module)m;
                    d.ActivateComponent(d._ascalonsMight);
                    d.ActivateComponent(d._ascalonsMercy);
                    d.ActivateComponent(d._heavenlyHeel);
                    d.ActivateComponent(d._ancientQuaga);
                    d.ActivateComponent(d._spiralThrust);
                    d.ActivateComponent(d._heavyImpact);
                    d.ActivateComponent(d._dimensionalCollapse);
                    d.ActivateComponent(d._skywardLeapP2);
                    d.ActivateComponent(d._conviction1Towers);
                    d.ActivateComponent(d._conviction2Towers);
                    d.ActivateComponent(d._conviction3Towers);
                    d.ActivateComponent(d._heavensStakeCircles);
                    d.ActivateComponent(d._heavensStakeDonut);
                    d.ActivateComponent(d._p2FireVoidzone);
                    d.ActivateComponent(d._p2IceVoidzone);
                    d.ActivateComponent(d._faithUnmoving);
                    d.ActivateComponent(d._dragonsGaze);
                    d.ActivateComponent(d._broadSwing);
                    d.ActivateComponent(d._p2SanctityMeteor);
                })
                .TransitionWhen(static (_, in w) => HasOidOrCast(in w, Oid.BossP3, (uint)Aid.DiveFromGrace, (uint)Aid.GnashAndLash), 0x300u);
        });

        builder.Phase("P3_Nidhogg", p =>
        {
            p.State(0x300u, "p3_nidhogg", durationSec: 0f)
                .OnEnter(static m =>
                {
                    var d = (DSW2Module)m;
                    d.ActivateComponent(d._p3Drachenlance);
                    d.ActivateComponent(d._p3Geirskogul);
                    d.ActivateComponent(d._p3EyeOfTheTyrant);
                    d.ActivateComponent(d._p3SoulTether);
                    d.ActivateComponent(d._p3GnashLash);
                    d.ActivateComponent(d._p3DiveFromGrace);
                })
                .TransitionWhen(static (_, in w) => HasOidOrCast(in w, Oid.LeftEye, (uint)Aid.Hatebound, (uint)Aid.SteepInRage), 0x400u);
        });

        builder.Phase("P4_Eyes", p =>
        {
            p.State(0x400u, "p4_eyes", durationSec: 0f)
                .OnEnter(static m =>
                {
                    var d = (DSW2Module)m;
                    d.ActivateComponent(d._p4Hatebound);
                    d.ActivateComponent(d._p4SteepInRage);
                })
                .TransitionWhen(static (_, in w) => HasOidOrCast(in w, Oid.BossP5, (uint)Aid.WrathOfTheHeavens, (uint)Aid.DeathOfTheHeavens), 0x500u);
        });

        builder.Phase("P5_ThordanReprise", p =>
        {
            p.State(0x500u, "p5_thordan_reprise", durationSec: 0f)
                .OnEnter(static m =>
                {
                    var d = (DSW2Module)m;
                    d.ActivateComponent(d._ascalonsMight);
                    d.ActivateComponent(d._p5TwistingDive);
                    d.ActivateComponent(d._p5Cauterize1);
                    d.ActivateComponent(d._p5Cauterize2);
                    d.ActivateComponent(d._p5Spear);
                    d.ActivateComponent(d._p5EmptyDimension);
                    d.ActivateComponent(d._p5AltarFlare);
                    d.ActivateComponent(d._p5SpiralPierce);
                    d.ActivateComponent(d._p5SkywardLeap);
                    d.ActivateComponent(d._p5Twister);
                    d.ActivateComponent(d._p5LiquidHeaven);
                    d.ActivateComponent(d._p5MeteorPriority);
                    d.ActivateComponent(d._faithUnmoving);
                    d.ActivateComponent(d._dragonsGaze);
                    d.ActivateComponent(d._p5DeathOfHeavens);
                })
                .TransitionWhen(static (_, in w) => HasOidOrCast(in w, Oid.NidhoggP6, (uint)Aid.MortalVowApply, (uint)Aid.FlameBlast), 0x600u);
        });

        builder.Phase("P6_DoubleDragons", p =>
        {
            p.State(0x600u, "p6_double_dragons", durationSec: 0f)
                .OnEnter(static m =>
                {
                    var d = (DSW2Module)m;
                    d.ActivateComponent(d._p6SwirlingBlizzard);
                    d.ActivateComponent(d._p6FlameBlastCross);
                    d.ActivateComponent(d._p6HotWing);
                    d.ActivateComponent(d._p6HotTail);
                    d.ActivateComponent(d._p6CauterizeN);
                    d.ActivateComponent(d._p6CauterizeH);
                    d.ActivateComponent(d._p6Pyretic);
                    d.ActivateComponent(d._p6FlameBreathTether);
                    d.ActivateComponent(d._p6IceBreathTether);
                    d.ActivateComponent(d._p6HallowedAndFlames);
                })
                .TransitionWhen(static (_, in w) => HasOidOrCast(in w, Oid.DragonKingThordan, (uint)Aid.ExaflaresEdge, (uint)Aid.ExaflaresEdgeFirst), 0x700u);
        });

        builder.Phase("P7_DragonKingThordan", p =>
        {
            p.State(0x700u, "p7_dragon_king_thordan", durationSec: 0f)
                .Terminal()
                .OnEnter(static m =>
                {
                    var d = (DSW2Module)m;
                    d.ActivateComponent(d._p7Trinity);
                    d.ActivateComponent(d._p7ExaflaresEdge);
                    d.ActivateComponent(d._p7FlamesIce);
                    d.ActivateComponent(d._p7AkhMornsEdgeTowers);
                    d.ActivateComponent(d._p7GigaflaresEdge);
                });
        });

        return builder.Build();
    }

    internal static bool HasOidOrCast(in EncounterWorldView world, Oid oid, uint aid1, uint aid2)
    {
        if (world.HasPrimaryBoss && world.PrimaryBoss.IsCasting
            && (world.PrimaryBoss.CastActionId == aid1 || world.PrimaryBoss.CastActionId == aid2))
        {
            return true;
        }

        var target = (uint)oid;
        for (var i = 0; i < world.Actors.Length; i++)
        {
            var a = world.Actors[i];
            if (a.DataId == target && !a.IsDead)
                return true;
            if (a.IsCasting && (a.CastActionId == aid1 || a.CastActionId == aid2))
                return true;
        }
        return false;
    }
}

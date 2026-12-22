using System.Numerics;
using AEAssist4.Trust.EncounterSdk;
using AEAssist4.Trust.EncounterSdk.Components;
using AEAssist4.Trust.EncounterSdk.Packs;

namespace AEAssist4.TrustPacks.Ultimates;

/// <summary>
/// 绝境战副本 Boss 机制模块：幻想龙诗绝境战门神（DSW1）。
/// 覆盖双骑士阿代尔斐尔 &amp; 格里诺与沙里贝尔：空/满次元月环钢铁、圣盾猛击/圣光剑舞连线、
/// 超次元斩 4 线与次元裂隙（持久黑板）、信念不动 16y 击退、闪光剑冲锋与 9y 光球连爆、
/// 苍天之炎 PlayStation 四对锁链拉断与纯洁之心枪矛转火。
/// </summary>
[EncounterModule("dsw1", 968u, 12601u, EncounterId = 788u, Category = TrustEncounterCategory.Ultimate)]
public sealed class DSW1Module : EncounterModule
{
    /// <summary>原始 ContentFinderCondition / GroupID。</summary>
    public const uint SourceGroupId = 788u;

    /// <summary>原始 BNpcName / DynamicEvent NameID。</summary>
    public const uint SourceNameId = 11319u;

    /// <summary>时间轴同步等级（PlanLevel）。</summary>
    public const int SourcePlanLevel = 90;

    /// <summary>场地中心坐标（核对自 BossModReborn DSW1.cs）。</summary>
    public static readonly Vector2 ArenaCenterXZ = new(100f, 100f);

    /// <summary>黑板中记录次元裂隙（AetherialTear）地标的标签。</summary>
    public const string TearTag = "dsw1_tear";

    private static readonly string[] TearLabels = ["TEAR-1", "TEAR-2", "TEAR-3", "TEAR-4"];

    /// <summary>实体 DataId 常量（核对自 BossModReborn DSW1Enums）。</summary>
    public enum Oid : uint
    {
        /// <summary>圣骑士阿代尔斐尔。</summary>
        SerAdelphel = 0x3139u,
        /// <summary>圣骑士格里诺。</summary>
        SerGrinnaux = 0x313Au,
        /// <summary>圣骑士沙里贝尔。</summary>
        SerCharibert = 0x313Bu,
        /// <summary>圣骑士泽菲兰。</summary>
        SerZephirin = 0x3130u,
        /// <summary>辅助实体。</summary>
        Helper = 0x233Cu,
        /// <summary>闪光球（Brightsphere）。</summary>
        Brightsphere = 0x330Eu,
        /// <summary>超次元裂隙（AetherialTear）。</summary>
        AetherialTear = 0x330Fu,
        /// <summary>狂怒长枪（SpearOfTheFury）。</summary>
        SpearOfTheFury = 0x2E22u,
    }

    /// <summary>技能 ActionId 常量（核对自 BossModReborn DSW1Enums）。</summary>
    public enum Aid : uint
    {
        /// <summary>神圣之最全屏。</summary>
        HoliestOfHoly = 25300u,
        /// <summary>空次元（6..70y 月环）。</summary>
        EmptyDimension = 25306u,
        /// <summary>满次元（6y 钢铁）。</summary>
        FullDimension = 25307u,
        /// <summary>圣盾猛击（80 × 8 直线冲锋死刑）。</summary>
        HolyShieldBash = 25297u,
        /// <summary>圣光剑舞（16y 90° 扇形连斩）。</summary>
        HolyBladedanceAOE = 25299u,
        /// <summary>苍天烈焰（4y 7 人分摊）。</summary>
        Heavensblaze = 25309u,
        /// <summary>超次元斩视觉读条。</summary>
        HyperdimensionalSlash = 25302u,
        /// <summary>超次元斩直线（70 × 8 矩形）。</summary>
        HyperdimensionalSlashAOEIcon = 25303u,
        /// <summary>信念不动（16y 径向击退）。</summary>
        FaithUnmoving = 25308u,
        /// <summary>闪光剑冲锋（6y 宽直线）。</summary>
        ShiningBlade = 25294u,
        /// <summary>闪光爆裂（9y 圆）。</summary>
        BrightFlare = 25295u,
        /// <summary>处刑（5y 坦克圆）。</summary>
        Execution = 25301u,
        /// <summary>神圣祝圣（可打断回血）。</summary>
        HoliestHallowing = 25296u,
        /// <summary>苍天之炎视觉读条。</summary>
        Heavensflame = 25310u,
        /// <summary>苍天之炎（10y 全员分散）。</summary>
        HeavensflameAOE = 25311u,
        /// <summary>神圣锁链。</summary>
        HolyChain = 25312u,
        /// <summary>狂怒长枪。</summary>
        SpearOfTheFury = 25314u,
        /// <summary>纯洁之心。</summary>
        PureOfHeart = 25316u,
        /// <summary>圣翼扇形（18y）。</summary>
        Brightwing = 25369u,
        /// <summary>天盲黄圈（3y）。</summary>
        Skyblind = 25370u,
    }

    /// <summary>状态 StatusId 常量。</summary>
    public enum Sid : uint
    {
        /// <summary>天盲 Debuff。</summary>
        Skyblind = 2661u,
    }

    /// <summary>头标 IconId 常量。</summary>
    public enum IconId : uint
    {
        /// <summary>超次元斩点名（234）。</summary>
        HyperdimensionalSlash = 234u,
        /// <summary>苍天之炎圆形（281）。</summary>
        HeavensflameCircle = 281u,
        /// <summary>苍天之炎三角（282）。</summary>
        HeavensflameTriangle = 282u,
        /// <summary>苍天之炎方形（283）。</summary>
        HeavensflameSquare = 283u,
        /// <summary>苍天之炎叉形（284）。</summary>
        HeavensflameCross = 284u,
    }

    /// <summary>连线 TetherId 常量。</summary>
    public enum TetherId : uint
    {
        /// <summary>苍天之炎锁链（9）。</summary>
        Heavensflame = 9u,
        /// <summary>圣光剑舞冲锋线（84）。</summary>
        HolyBladedance = 84u,
    }

    private readonly PersistentObjectTracker _tearTracker;
    private readonly CastHint _holiestHallowing;
    private readonly UnavoidableDamage _holiestOfHoly;
    private readonly SelfTargetedAoe _emptyDimension;
    private readonly SelfTargetedAoe _fullDimension;
    private readonly StackWithCastTargets _heavensblaze;
    private readonly Tethers _holyBladedanceTether;
    private readonly Knockback _faithUnmoving;
    private readonly LocationTargetedAoe _skyblind;
    private readonly AddsPriority _spearPriority;
    private readonly Dsw1HyperdimensionalSlashComponent _hyperSlash;
    private readonly Dsw1ShiningBladeComponent _shiningBlade;
    private readonly Dsw1HeavensflameComponent _heavensflame;

    /// <summary>构造 DSW1 门神机制模块并预分配全部组件。</summary>
    public DSW1Module()
        : base(SdkArenaBounds.Rect(ArenaCenterXZ, 22f, 22f, 0f))
    {
        _tearTracker = new PersistentObjectTracker(this, (uint)Oid.AetherialTear, TearTag, exposeToRadar: true, customRadarLabels: TearLabels, removeOnDestroy: true);
        _holiestHallowing = new CastHint(this, (uint)Aid.HoliestHallowing, SdkCombatHintKind.Interrupt, "dsw1_interrupt_heal", 5, submitInterruptTarget: true);
        _holiestOfHoly = new UnavoidableDamage(this, (uint)Aid.HoliestOfHoly, 4, "dsw1_holiest_of_holy");
        _emptyDimension = new SelfTargetedAoe(this, (uint)Aid.EmptyDimension, SdkHazardShape.Donut, 70f, 6f);
        _fullDimension = new SelfTargetedAoe(this, (uint)Aid.FullDimension, SdkHazardShape.Circle, 6f);
        _heavensblaze = new StackWithCastTargets(this, (uint)Aid.Heavensblaze, 4f, 7, 7);
        _holyBladedanceTether = new Tethers(this, (uint)TetherId.HolyBladedance, minStretchDistanceYalms: 10f, durationSec: 8f);
        _faithUnmoving = new Knockback(this, (uint)Aid.FaithUnmoving, 16f, isRadial: true);
        _skyblind = new LocationTargetedAoe(this, (uint)Aid.Skyblind, 3f);
        _spearPriority = new AddsPriority(this, (uint)Oid.SpearOfTheFury, 100);
        _hyperSlash = new Dsw1HyperdimensionalSlashComponent(this);
        _shiningBlade = new Dsw1ShiningBladeComponent(this);
        _heavensflame = new Dsw1HeavensflameComponent(this);

        OnInitializeComponents();
    }

    /// <inheritdoc />
    protected override void OnInitializeComponents()
    {
        ActivateComponent(_tearTracker);
        ActivateComponent(_holiestHallowing);
        ActivateComponent(_holiestOfHoly);
    }

    /// <inheritdoc />
    protected override EncounterStateMachine BuildStateMachine()
    {
        var builder = new EncounterStateMachineBuilder();

        builder.Phase("P1_VaultKnights", p =>
        {
            p.State(0x100u, "p1_dual_knights", durationSec: 0f)
                .OnEnter(static m =>
                {
                    var d = (DSW1Module)m;
                    d.ActivateComponent(d._emptyDimension);
                    d.ActivateComponent(d._fullDimension);
                    d.ActivateComponent(d._heavensblaze);
                    d.ActivateComponent(d._holyBladedanceTether);
                    d.ActivateComponent(d._faithUnmoving);
                    d.ActivateComponent(d._hyperSlash);
                    d.ActivateComponent(d._shiningBlade);
                    d.ActivateComponent(d._heavensflame);
                })
                .TransitionWhen(static (_, in w) => HasCastOrOid(in w, (uint)Aid.PureOfHeart, (uint)Oid.SpearOfTheFury), 0x200u);
        });

        builder.Phase("P1_PureOfHeart", p =>
        {
            p.State(0x200u, "p1_pure_of_heart", durationSec: 0f)
                .Terminal()
                .OnEnter(static m =>
                {
                    var d = (DSW1Module)m;
                    d.ActivateComponent(d._spearPriority);
                    d.ActivateComponent(d._skyblind);
                });
        });

        return builder.Build();
    }

    private static bool HasCastOrOid(in EncounterWorldView world, uint actionId, uint oid)
    {
        if (world.HasPrimaryBoss && world.PrimaryBoss.IsCasting && world.PrimaryBoss.CastActionId == actionId)
            return true;

        for (var i = 0; i < world.Actors.Length; i++)
        {
            var a = world.Actors[i];
            if ((a.IsCasting && a.CastActionId == actionId) || (a.DataId == oid && !a.IsDead))
                return true;
        }
        return false;
    }
}

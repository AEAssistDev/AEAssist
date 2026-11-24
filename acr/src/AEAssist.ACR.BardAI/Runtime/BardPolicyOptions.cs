using AEAssist4.CombatRoutine.Ai.Planning;

using AEAssist.ACR.BardAI.Decision;
using AEAssist.ACR.BardAI.Diagnostics;
using AEAssist.ACR.BardAI.Policy;

namespace AEAssist.ACR.BardAI.Runtime;

/// <summary>
/// 策略装配的唯一入口：一份纯值交给 `BardPolicy.Create` 逐项落到字段上，构造函数不再公开。
/// 每个初值等于出厂行为，所以空实例就是生产默认。这里只有观测/恢复层开关与模型产物，
/// 没有任何搜索参数；训练器经 `EpisodePolicyOptions.ToPolicyOptions` 映射。
/// </summary>
public sealed record BardPolicyOptions
{
    /// <summary>手动控制状态（爆发/DoT 开关、禁用技能）；null = 自建一份，生产每帧从设置同步。</summary>
    public BardControl? Control { get; init; }

    /// <summary>
    /// 规划器约束集；null = 没有约束。
    /// 给了就真的生效：候选域按 <see cref="PlanConstraintSet.IsProhibited"/> 过滤，于是玩家的禁令
    /// 只有这一个来源，不与 <see cref="BardControl"/> 各自一份判据。生产者是 <see cref="BardConstraintSource"/>。
    /// </summary>
    public PlanConstraintSet? Constraints { get; init; }

    /// <summary>
    /// 歌轴开关：只影响复活后要不要主动续歌（见 <see cref="BardSongPlan"/>）；
    /// 正常循环的换歌时点由 <see cref="SchedulePlan.SongAxis"/> 排班，不读这里。
    /// </summary>
    public BardSongPlan SongPlan { get; init; } = BardSongPlan.Auto;

    /// <summary>
    /// 排班表：歌轴顺序与切点、爆发窗头的开关时点。空表 = 歌退回收益排序、零威力动作不交。
    /// 换策略就是换这份数据（与 <see cref="Parameters"/> 一起），不改代码分支。
    /// </summary>
    public SchedulePlan Schedule { get; init; } = SchedulePlan.Default;

    /// <summary>策略标量；与 <see cref="Schedule"/> 一起构成全部策略表达。</summary>
    public BardPolicyParameters Parameters { get; init; } = BardPolicyParameters.Default;

    /// <summary>
    /// 队伍支援窗在本周期内的起点（毫秒）= 起手 GCD 数 × 2500。它同时决定观测层相位
    /// （<see cref="BardObservation.PartyWindowStartMs"/>）、排班锚点与估值模板，**必须同源**。
    /// 默认 5 000（2G）是契约基线，构造方（生产与训练器）都会显式给值。
    /// </summary>
    public long PartyWindowStartMs { get; init; } = BardObservation.DefaultPartyBuffStartMs;

    /// <summary>伶牙俐齿安全冗余（毫秒，≤0 = 关）；生产每帧从用户设置同步。</summary>
    public long IronJawsSafetyMs { get; init; } = BardSafetyPolicy.DefaultIronJawsSafetyMs;

    /// <summary>
    /// 起手的期望落点：双团辅落在第几个 GCD（1 起算），0 = 不起手期望（稳态）。
    /// 只存一个序数——不是序列、不是 plan key；具体打什么由 L1/L2 自己算。
    /// </summary>
    public byte OpenerTargetBurstGcd { get; init; }

    /// <summary>外部时间轴；null = <see cref="BardTimeline.Empty"/>（纯反应式）。</summary>
    public BardTimeline? Timeline { get; init; }

    /// <summary>oGCD 提交观察者（只读诊断接缝）；null = 不记账、不分配。</summary>
    public IBardOgcdCommitObserver? OgcdCommitObserver { get; init; }

    /// <summary>
    /// 群体覆盖计数的圆半径（雅尔姆），默认 5 = 游戏口径。只给评测用：0 时覆盖数恒为 1，
    /// 只改覆盖放大，不改距离、可选中性与射程判据。
    /// </summary>
    public float AoeCoverageRadiusYalms { get; init; } = BardStateProjector.DefaultAoeCoverageRadiusYalms;

    /// <summary>
    /// 这一段起手要不要喝爆发药；默认 true 保持既有行为（<see cref="Bard.BardPotionRule"/> 双团辅落地后喝）。
    /// </summary>
    public bool OpenerUsePotion { get; init; } = true;

    /// <summary>
    /// 整场禁用爆发药：true 时起手序列的药水步不生成、稳态药水规则也不喝。
    /// 与 <see cref="OpenerUsePotion"/> 的区别是后者只说这一段起手先不喝。
    /// </summary>
    public bool SuppressPotion { get; init; }

    /// <summary>
    /// 选择规则（唯一的策略接缝）：null = 默认即时收益贪心（<see cref="GreedyPolicy"/>）。
    /// 换实现只换这一个属性，候选生成与约束集都不必动。
    /// </summary>
    public IPolicyProvider? Policy { get; init; }

    /// <summary>
    /// 三种约束作用的开关（硬过滤 / 搜索排序 / 启发式裁剪），默认三档全开 = 生产行为。
    /// 评测用它分别关掉做归因：关硬过滤会交出不合法动作，关启发式裁剪得到纯合法集。
    /// </summary>
    public BardConstraintProfile ConstraintProfile { get; init; } = BardConstraintProfile.Default;

    /// <summary>决策面审计的落点；null = 不审计（生产默认不分配这两千来个计数器）。</summary>
    public BardDecisionAudit? Audit { get; init; }
}

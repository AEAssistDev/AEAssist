using AEAssist4.CombatRoutine.Ai.Planning;
using AEAssist4.CombatRoutine.Contracts;

using AEAssist.ACR.BardAI.Runtime;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist.ACR.BardAI.Decision;
using AEAssist.ACR.BardAI.Diagnostics;

namespace AEAssist.ACR.BardAI.Runtime;

/// <summary>
/// **策略装配的唯一入口**：一份纯值交给 `BardPolicy.Create` 逐项落到同一批字段上，构造函数不再公开。
/// 每个初值都等于出厂行为，所以一份空的 <see cref="BardPolicyOptions"/> 就是"生产默认"，
/// 与 `BardPolicy.Create()` 同义。
///
/// <para>
/// 这里**只剩两类东西**：观测/恢复层要用的开关（控制、约束、时间轴、歌轴、伶牙俐齿安全），
/// 以及 L2 的模型产物。没有任何搜索参数（束宽、束深、oGCD 每槽预算、GCD 分支、开窗时机、
/// 强制开窗、预算时钟、离线价值模型、候选先验）——两层没有搜索可调。
/// </para>
/// <para>
/// 训练器把 `EpisodeOptions` 的决策开关经 `ToPolicyOptions` 映射成它
/// （见 `Episode/EpisodePolicyOptions.cs`）。
/// </para>
/// </summary>
public sealed record BardPolicyOptions
{
    /// <summary>10 维基因组（<see cref="BardTuning.ToWeights"/> 顺序）；null = <see cref="BardTuning.Prior"/>。</summary>
    public float[]? Weights { get; init; }

    /// <summary>生产入口的参数集；与 <see cref="Weights"/> 同义，两者都给时以它为准（null = 先验）。</summary>
    public BardTuning? Tuning { get; init; }

    /// <summary>手动控制状态（爆发/DoT 开关、禁用技能）；null = 自建一份，生产每帧从设置同步。</summary>
    public BardControl? Control { get; init; }

    /// <summary>
    /// 规划器约束集；null = 没有约束。
    ///
    /// <para>
    /// 给了它就**真的生效**：两层共用同一个规划内核，候选域按
    /// <see cref="PlanConstraintSet.IsProhibited"/> 过滤，于是"玩家禁了爆发"这类事实对策略只有一个来源——
    /// 规划器约束，而不是 <see cref="BardControl"/> 与规划器各自一份判据。两份判据早晚会分叉，
    /// 而分叉时的症状只是"包没打某个技能"，看不出是哪一层挡的。
    /// </para>
    /// <para>
    /// 生产者是 <see cref="BardConstraintSource"/>；生产入口每帧把
    /// <see cref="BardControl"/> 的当前状态喂进去，于是热键按下的那一刻
    /// <see cref="PlanConstraintSet.ConstraintVersion"/> 就会变。
    /// </para>
    /// </summary>
    public PlanConstraintSet? Constraints { get; init; }

    /// <summary>
    /// 歌轴开关：只影响**复活后要不要主动续歌**（见 <see cref="BardSongPlan"/>）。
    /// 正常循环的换歌由 L2 的 Song 位决定，不读这里。
    /// </summary>
    public BardSongPlan SongPlan { get; init; } = BardSongPlan.Auto;

    /// <summary>伶牙俐齿安全冗余（毫秒，≤0 = 关）；生产每帧从用户设置同步，训练器给固定值。</summary>
    public long IronJawsSafetyMs { get; init; } = BardSafetyPolicy.DefaultIronJawsSafetyMs;

    /// <summary>
    /// 起手的**期望落点**：双团辅落在第几个 GCD（1 起算），0 = 不起手期望（稳态）。
    ///
    /// <para>
    /// 用户 2026-11-10：起手是按队伍需求选的**配置项**，默认 3G；训练只产出"第 N 拍附近开完团辅"
    /// 这个期望，具体打什么由 L1/L2 自己算。所以这里只存一个序数——不是序列、不是 plan key。
    /// 生产从 `BardAiSettings.Opener` 的短名映射过来，训练器从 `EpisodeOptions` 搬过来。
    /// </para>
    /// </summary>
    public byte OpenerTargetBurstGcd { get; init; }

    /// <summary>
    /// 防御类硬性规则的血量阈值（百分比，≤0 = 关）；生产每帧从用户设置同步，训练器给固定值。
    /// 它是"自身血量低于这个比例就交内丹"的判据，与 L2 的位表无关（见 <see cref="BardDefensiveRules"/>）。
    /// </summary>
    public int DefensiveHpPercent { get; init; } = BardDefensiveRules.DefaultPlayerHpPercent;

    /// <summary>外部时间轴；null = <see cref="BardTimeline.Empty"/>（纯反应式）。生产用 `ReplaceTimeline` 换轴。</summary>
    public BardTimeline? Timeline { get; init; }

    /// <summary>oGCD 提交观察者（只读诊断接缝）；null = 生产不记账、不分配。</summary>
    public IBardOgcdCommitObserver? OgcdCommitObserver { get; init; }

    /// <summary>
    /// **L2 位策略**（10 头线性模型）；null = 装载包里嵌入的那一份
    /// （<see cref="DirectivePolicyResource"/>，与生产逐字节相同）。
    ///
    /// <para>
    /// 训练器 <c>--model=</c> 用它换一份候选产物、<c>eval two-layer-shadow</c> 用它做对照；
    /// 生产只走嵌入资源。给了坏文档要在<b>第一次决策之前</b>就炸掉，所以这里只收已解析好的
    /// <see cref="DirectiveNet"/>，解析失败的责任在装载方。
    /// </para>
    /// </summary>
    public DirectiveNet? Net { get; init; }

    /// <summary>
    /// 群体覆盖计数的圆半径（雅尔姆）。默认 5 = 游戏口径（见 <c>BardStateProjector.GreedyCoverage</c>）。
    /// 只给评测用：设为 0 时覆盖数恒为 1，即"单目标视图"，只改覆盖放大，不改距离、可选中性与射程判据。
    /// </summary>
    public float AoeCoverageRadiusYalms { get; init; } = BardStateProjector.DefaultAoeCoverageRadiusYalms;

    /// <summary>
    /// 这一段起手要不要喝爆发药（用户 2026-11-10 的第二个期望维度）。
    ///
    /// <para>
    /// 默认 true = 保持既有行为（<see cref="Bard.BardPotionRule"/> 在双团辅落地后喝）。
    /// 训练器可以搜索它；生产目前恒为 true——"不喝药"是一个存档位，不是策略。
    /// </para>
    /// </summary>
    public bool OpenerUsePotion { get; init; } = true;
}


using AEAssist.ACR.BardAI.Runtime;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist.ACR.BardAI.Decision;
using AEAssist.ACR.BardAI.Diagnostics;

namespace AEAssist.ACR.BardAI.Decision;

/// <summary>
/// **防御类零威力 oGCD 的硬性触发规则**：不训练、不打分、不进 L2 的位表。
///
/// <para>
/// 为什么必须手写：这五件动作（行吟、大地神的抒情恋歌、光阴神的礼赞凯歌、内丹、亲疏自行）威力都是 0，
/// <see cref="GreedyExecutor"/> 在 oGCD 车道上要求收益大于 0，于是 L1 永远选不中它们；而"什么时候该减伤"
/// 不是伤害最大化问题——它取决于这一发之后三秒里 Boss 会不会打穿队伍，那是外部信息，训练数据里没有。
/// </para>
/// <para>
/// 分工（2026-11-06 的用户裁定）：**血量类**走这里的阈值规则（内丹）；**时间轴类**走命名命令
/// （<see cref="BardAiCommands"/>），由副本轴在指定时刻拉动。两者都不经过模型。
/// </para>
/// <para>
/// 只对**自己**生效：五件动作在目录里都声明成 <see cref="ActionTargetCompatibility.Self"/>。队友血线
/// （<see cref="BardState.PartyMinHpPercent"/>）暂时不参与判据——大地神的抒情恋歌是"受到的治疗量提升"，
/// 按队友血线自动交会和内丹抢同一个织入槽，收益判据比"谁血低"复杂得多，留给后续按读数决定。
/// </para>
/// </summary>
public static class BardDefensiveRules
{
    /// <summary>血量阈值的默认值（百分比）：自身血量不高于它就交内丹。</summary>
    public const int DefaultPlayerHpPercent = 30;

    /// <summary>设置项允许的下限（百分比）。低于它等于关掉这条规则。</summary>
    public const int MinimumPlayerHpPercent = 10;

    /// <summary>设置项允许的上限（百分比）。</summary>
    public const int MaximumPlayerHpPercent = 90;

    /// <summary>
    /// 把设置里的滑块值夹进合法区间。读不到/非有限值回退到 <see cref="DefaultPlayerHpPercent"/>；
    /// **0 是合法值**（玩家可以显式关掉这条规则），所以不能拿 0 当"没设置"的哨兵。
    /// </summary>
    public static int ClampPlayerHpPercent(double percent) =>
        double.IsFinite(percent)
            ? (int)Math.Round(Math.Clamp(percent, MinimumPlayerHpPercent, MaximumPlayerHpPercent))
            : DefaultPlayerHpPercent;

    /// <summary>
    /// 这一格要不要交防御动作。<paramref name="playerHpPercent"/> ≤ 0 表示规则关掉。
    /// 返回 null 表示"按常规流程选动作"。
    /// </summary>
    public static BardAction? Trigger(in BardState state, int playerHpPercent)
    {
        if (playerHpPercent <= 0)
            return null;

        // 死亡帧不该有动作；调用方已经在更外层挡过，这里再判一次是为了让规则单独可测。
        if (state.IsDead)
            return null;

        // 内丹是唯一真正按自己血线触发的自愈。其余四件的判据都不是血量：
        // 行吟/大地神的抒情恋歌看机制时刻，光阴神的礼赞凯歌看有没有可驱散的减益，亲疏自行看是否有击退。
        return state.PlayerHpPercent <= playerHpPercent ? BardAction.SecondWind : null;
    }
}


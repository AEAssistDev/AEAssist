using AEAssist4.CombatRoutine.Ai.Planning;

using AEAssist.ACR.BardAI.Decision;
using AEAssist.ACR.BardAI.Runtime;
using AEAssist.ACR.BardAI.Valuation;

namespace AEAssist.ACR.BardAI.Bard;

/// <summary>
/// "这一发要不要等下一个增伤窗"：只等**窗前的最后一小段**，不整场蓄着。
///
/// <para>
/// 为什么需要它：L1 的估值是单步的——它只知道"现在打这一发值多少"，不知道"十秒后打同一发
/// 会多出猛者 / 战斗之声 / 光明神的三重增伤"。于是攒满灵魂之声的绝峰箭、60 秒复唱的碎心箭
/// 总落在窗外（KPI `burst-window-actions` 14/23/22 vs 参考 1.6/2.15/5.05，
/// `own-buff-align-share` 0.59/0.54/0.58 vs 0.77/0.74/0.73）。
/// </para>
/// <para>
/// 时钟取**队友支援窗的固定相位**（每 120 秒的 [5s, 25s)，与 `BardState.PartyBuffActive` 同源），
/// 不取"下一个爆发键的复唱"：复唱读数在没打过之前是 unknown、打完之后又会被我们自己的
/// 提前/推迟污染，而支援窗相位是时间轴给的确定值。我们自己的三个增伤键本来就在这个窗口里开。
/// </para>
/// <para>
/// 为什么只等一小段（<see cref="HorizonMs"/>）：等得越久越可能白丢一发。碎心箭 60 秒复唱、
/// 绝峰箭攒满 100 点灵魂之声就封顶，等 15 秒的代价上限是"这一发晚三到六个 GCD"，
/// 而提前一整个复唱周期去等会直接少打一发——那是负收益。
/// </para>
/// <para>
/// 它不是价值判断，也不改候选域的合法性（`IsLegal` 仍然只答协议与安全）：只是把一发的时机
/// 往后挪 ≤15 秒。真正的决策（该不该攒资源、要不要开爆发）仍归 L2 的位与
/// <see cref="BardExpectedGain"/>。
/// </para>
/// </summary>
public static class BardWindowHold
{
    /// <summary>愿意为增伤窗等的上限（毫秒）。超过它就不等，直接用。</summary>
    public const long HorizonMs = 15_000;

    /// <summary>这一发此刻要不要压着不打。</summary>
    public static bool ShouldHold(in PlannerState state, in BardActionSpec spec)
    {
        if (!IsBurstLoaded(spec.ActionId))
            return false;

        var (active, _, toNext) = DirectiveFeatures.PartyWindow(state.NowMs);
        if (active)
            return false;

        return toNext > 0 && toNext <= HorizonMs;
    }

    // 窗前的"载荷"：只有这几发值得等窗；填充与 DoT 维持不等（等它们等于白丢跳数与直伤）。
    private static bool IsBurstLoaded(int actionId) =>
        actionId == (int)BardActions.Of(BardAction.ApexArrow).CanonicalId
        || actionId == (int)BardActions.Of(BardAction.BlastArrow).CanonicalId
        || actionId == (int)BardActions.Of(BardAction.Sidewinder).CanonicalId
        || actionId == (int)BardActions.Of(BardAction.HeartbreakShot).CanonicalId
        || actionId == (int)BardActions.Of(BardAction.RainOfDeath).CanonicalId;
}

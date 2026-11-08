using AEAssist.ACR.BardAI.Runtime;

namespace AEAssist.ACR.BardAI.Bard;

/// <summary>
/// **终局爆发**：副本快结束时，攒着的资源要尽快花掉——再攒就带进棺材了。
///
/// <para>
/// "快结束"的判据按可靠性排序：主目标预计剩余寿命 ≤ <see cref="WindowMs"/>（时间轴 `DespawnMs`
/// 与 HP 观测折出来的），读不到寿命时退回"血量 ≤ <see cref="FallbackHpPercentFor"/> %"（按队伍人数缩放）。
/// 用户 2026-11-08 第 4 条：大部分情况下"快结束"就是**主要敌对目标快死了**。
/// </para>
///
/// <para>
/// **多首领副本**：一场副本里可能有好几场首领战，前面几场死亡时不能进终局爆发。所以这一层先看
/// <see cref="BardState.FinalEncounter"/>：`false` 一律不进；`null`（没有轴/轴没声明）才用上面的
/// 目标推断。宿主将来能明确告诉"这是最后一场"时，只填这个字段即可，这里的判据不用动。
/// </para>
/// </summary>
public static class BardFinalBurst
{
    /// <summary>
    /// 终局爆发的窗口：主目标预计 **7 秒**内死亡就开闸——这是**急救**，不是提前规划。
    ///
    /// <para>
    /// 用户 2026-11-08（第二次更正）："最终爆发就是非常急切的情况，需要尽快倾泻资源，比如绝峰箭来不及等
    /// 80、有正收益就打，所以 7 秒才合理；超过 7 秒的正常爆发期根本不管。"也就是说这里的动作全部是
    /// **破例**（绝峰箭不等灵魂之声门槛、不再为 DoT 花 GCD），8 秒及以上一律按正常循环走，不提前铺。
    /// </para>
    ///
    /// <para>
    /// 预测仍来自 <see cref="TargetLifeEstimator"/>：时间轴 despawn 与 HP 掉血速率（最近 10 秒 / 4 秒两档，
    /// 取更早的），真机没有轴也能用——"血量近期变化的速度"就是真机唯一可靠的死亡时间来源。
    /// </para>
    /// </summary>
    public const long WindowMs = 7_000;

    /// <summary>
    /// 读不到剩余寿命时的兜底血量阈值（百分比），**按队伍人数缩放**。
    ///
    /// <para>
    /// 用户 2026-11-08：单人 15 %、4 人 6 %、8 人 2 %。同一个"还剩 7 秒"折成血量比例取决于队伍 DPS：
    /// 8 人队的输出大约是 4 人队的 3 倍，所以只要 2 % 血就够烧 7 秒；单人则要 15 %。
    /// 未列出的档按同一趋势补齐（2→12、3→9、5→5、6→4、7→3），9 人及以上一律 2 %。
    /// </para>
    /// </summary>
    public static int FallbackHpPercentFor(int partySize) => partySize switch
    {
        <= 1 => 15,
        2 => 12,
        3 => 9,
        4 => 6,
        5 => 5,
        6 => 4,
        7 => 3,
        _ => 2
    };

    /// <summary>这一帧要不要进终局爆发。</summary>
    public static bool ShouldEnter(in BardTarget target, bool? finalEncounter, int partySize = 1)
    {
        // 明确还有后续首领战：不许进。
        if (finalEncounter is false)
            return false;

        if (!target.IsValid || !target.IsPresent)
            return false;

        if (target.EstimatedRemainingLifeMs is { } remaining)
            return remaining <= WindowMs;

        return target.HpPercent is { } hp && hp <= FallbackHpPercentFor(partySize);
    }
}

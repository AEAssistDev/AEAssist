using AEAssist.ACR.BardAI.Runtime;

namespace AEAssist.ACR.BardAI.Bard;

/// <summary>终局爆发：主目标预计剩余寿命 ≤ <see cref="WindowMs"/> 时开闸，攒着的资源尽快花掉。</summary>
/// <para>读不到寿命时退回按队伍人数缩放的血量阈值；<c>finalEncounter</c> 为 false（明确还有后续首领战）时一律不进。</para>
public static class BardFinalBurst
{
    /// <summary>终局爆发的窗口：主目标预计 7 秒内死亡就开闸，这是急救而不是提前规划。</summary>
    public const long WindowMs = 7_000;

    /// <summary>读不到剩余寿命时的兜底血量阈值（百分比），按队伍人数缩放。</summary>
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

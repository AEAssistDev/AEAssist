using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist4.ACR.Common;

/// <summary>职业循环共用的自身状态查询：同键多条时取最大有效剩余时间，避免被其他来源或旧条目遮蔽。</summary>
public static class StatusQuery
{
    /// <summary>玩家自身指定状态的最大剩余毫秒数；无有效条目、无倒计时或剩余不为正时返回 0。</summary>
    public static long RemainingMs(ICombatFrame frame, uint statusId)
    {
        var player = frame.Player.ObjectId;
        if (player == 0 || statusId == 0)
            return 0;

        var statuses = frame.Statuses.Span;
        var slot = frame.StatusIndex.First(statuses, player, statusId);
        if (slot >= 0)
        {
            var max = 0L;
            for (var current = slot; current >= 0; current = frame.StatusIndex.Next(current))
            {
                if ((uint)current >= (uint)statuses.Length)
                    break;

                ref readonly var status = ref statuses[current];
                if (status.TargetObjectId == player
                    && status.StatusId == statusId
                    && FrameQuery.IsStatusActive(in status)
                    && status.RemainingMs is { } remaining
                    && remaining > max)
                {
                    max = remaining;
                }
            }

            return max;
        }

        if (!frame.StatusIndex.IsEmpty)
            return 0;

        // 手工构造的帧没有索引时与 FrameQuery 的查询保持一致，退化为线扫。
        var fallback = 0L;
        foreach (ref readonly var status in statuses)
        {
            if (status.TargetObjectId == player
                && status.StatusId == statusId
                && FrameQuery.IsStatusActive(in status)
                && status.RemainingMs is { } remaining
                && remaining > fallback)
            {
                fallback = remaining;
            }
        }

        return fallback;
    }
}

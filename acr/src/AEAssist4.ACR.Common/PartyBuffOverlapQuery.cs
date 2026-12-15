using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist4.ACR.Common;

/// <summary>小队同职业团辅重叠查询（O(P) 零堆分配，避免双画家/双召唤/双赤魔互相顶掉团队增益）。</summary>
public static class PartyBuffOverlapQuery
{
    /// <summary>
    /// 检查本地玩家或任意队友身上是否存在由其他来源（<c>SourceObjectId != Player.ObjectId</c>）施加的指定团辅状态，
    /// 且其剩余时间满足无限时长（<c>null</c>）或严格大于 <paramref name="minRemainingMs"/>。
    /// </summary>
    public static bool HasOtherPartyMemberBuff(ICombatFrame frame, uint statusId, long minRemainingMs = 0)
    {
        var statuses = frame.Statuses.Span;
        if (statuses.IsEmpty)
            return false;

        var playerId = frame.Player.ObjectId;
        var minMs = Math.Max(0L, minRemainingMs);
        var party = frame.Party.Span;

        if (!frame.StatusIndex.IsEmpty)
        {
            if (playerId != 0 && HasOtherSourceIndexed(statuses, frame.StatusIndex, playerId, statusId, playerId, minMs))
                return true;

            foreach (ref readonly var member in party)
            {
                if (member.ObjectId == 0 || member.ObjectId == playerId)
                    continue;
                if (HasOtherSourceIndexed(statuses, frame.StatusIndex, member.ObjectId, statusId, playerId, minMs))
                    return true;
            }

            return false;
        }

        foreach (ref readonly var status in statuses)
        {
            if (status.StatusId != statusId
                || status.SourceObjectId == playerId
                || (status.RemainingMs is { } rem && rem <= minMs))
            {
                continue;
            }

            if (playerId != 0 && status.TargetObjectId == playerId)
                return true;

            foreach (ref readonly var member in party)
            {
                if (member.ObjectId != 0 && member.ObjectId != playerId && status.TargetObjectId == member.ObjectId)
                    return true;
            }
        }

        return false;
    }

    private static bool HasOtherSourceIndexed(
        ReadOnlySpan<StatusSnapshot> statuses,
        in StatusIndex index,
        ulong targetObjectId,
        uint statusId,
        ulong playerId,
        long minRemainingMs)
    {
        for (var slot = index.First(statuses, targetObjectId, statusId); slot >= 0; slot = index.Next(slot))
        {
            if ((uint)slot >= (uint)statuses.Length)
                break;
            ref readonly var status = ref statuses[slot];
            if (status.SourceObjectId != playerId
                && (status.RemainingMs is null || status.RemainingMs.Value > minRemainingMs))
            {
                return true;
            }
        }

        return false;
    }
}

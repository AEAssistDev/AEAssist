namespace AEAssist4.CombatRoutine.Contracts;

/// <summary>
/// 面向受控职业时间轴脚本的只读帧查询扩展（零托管堆分配，不保留帧引用）。
/// </summary>
public static class TimelineFrameQuery
{
    /// <summary>检查本地玩家当前生效的队内位置是否等于指定位置（<see cref="PartyPosition.None"/> 恒返回 false）。</summary>
    public static bool IsPartyPosition(this in CombatFrame frame, PartyPosition position)
        => position != PartyPosition.None && frame.Player.PartyPosition == position;

    /// <summary>检查本地玩家当前生效的队内位置是否属于指定位掩码（<see cref="PartyPositionMask.All"/> 恒返回 true）。</summary>
    public static bool IsPartyPositionIn(this in CombatFrame frame, PartyPositionMask mask)
        => mask.Matches(frame.Player.PartyPosition);

    /// <summary>检查本地玩家身上是否存在指定状态（可选最小剩余持续毫秒数）。</summary>
    public static bool HasPlayerStatus(this in CombatFrame frame, uint statusId, long minRemainingMs = 0)
        => HasStatusOnTarget(in frame, frame.Player.ObjectId, statusId, minRemainingMs);

    /// <summary>检查小队任一成员（含本地玩家）身上是否存在指定状态（可选最小剩余持续毫秒数）。</summary>
    public static bool HasPartyStatus(this in CombatFrame frame, uint statusId, long minRemainingMs = 0)
    {
        var playerId = frame.Player.ObjectId;
        if (HasStatusOnTarget(in frame, playerId, statusId, minRemainingMs))
            return true;

        var party = frame.Party.Span;
        for (var i = 0; i < party.Length; i++)
        {
            var memberId = party[i].ObjectId;
            if (memberId == 0 || memberId == playerId)
                continue;

            if (HasStatusOnTarget(in frame, memberId, statusId, minRemainingMs))
                return true;
        }

        return false;
    }

    /// <summary>检查任一 Boss 实体身上是否存在指定状态（可选最小剩余持续毫秒数）。</summary>
    public static bool HasBossStatus(this in CombatFrame frame, uint statusId, long minRemainingMs = 0)
    {
        var entities = frame.Entities.Span;
        for (var i = 0; i < entities.Length; i++)
        {
            ref readonly var entity = ref entities[i];
            if (entity.IsBoss == true && HasStatusOnTarget(in frame, entity.ObjectId, statusId, minRemainingMs))
                return true;
        }

        return false;
    }

    /// <summary>检查是否存在指定 <c>DataId</c>、存活且当前可选中的敌对实体。</summary>
    public static bool HasTargetableEnemy(this in CombatFrame frame, uint dataId)
    {
        if (dataId == 0)
            return false;

        var entities = frame.Entities.Span;
        for (var i = 0; i < entities.Length; i++)
        {
            ref readonly var entity = ref entities[i];
            if (entity.DataId == dataId
                && entity.IsTargetable == true
                && entity.IsHostile == true
                && entity.IsDead != true)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// 统计血量比例低于 <paramref name="ratioThreshold"/> 的存活小队成员数（含玩家自身兜底），
    /// 并通过 <paramref name="hpSpread"/> 输出全队最高与最低血量比例之差（0..1）。
    /// </summary>
    public static int CountInjuredParty(this in CombatFrame frame, double ratioThreshold, out double hpSpread)
    {
        var injuredCount = 0;
        var validCount = 0;
        var minRatio = 1.0;
        var maxRatio = 0.0;

        var playerId = frame.Player.ObjectId;
        var seenPlayer = false;

        var party = frame.Party.Span;
        for (var i = 0; i < party.Length; i++)
        {
            ref readonly var member = ref party[i];
            if (member.ObjectId == playerId)
                seenPlayer = true;

            if (member.IsDead == true
                || member.CurrentHp is not { } currentHp
                || member.MaxHp is not > 0)
            {
                continue;
            }

            var ratio = Math.Clamp((double)currentHp / member.MaxHp.Value, 0.0, 1.0);
            validCount++;
            if (ratio < minRatio)
                minRatio = ratio;
            if (ratio > maxRatio)
                maxRatio = ratio;
            if (ratio < ratioThreshold)
                injuredCount++;
        }

        if (!seenPlayer
            && frame.Player.IsDead != true
            && frame.Player.CurrentHp is { } playerHp
            && frame.Player.MaxHp is > 0)
        {
            var ratio = Math.Clamp((double)playerHp / frame.Player.MaxHp.Value, 0.0, 1.0);
            validCount++;
            if (ratio < minRatio)
                minRatio = ratio;
            if (ratio > maxRatio)
                maxRatio = ratio;
            if (ratio < ratioThreshold)
                injuredCount++;
        }

        hpSpread = validCount > 0 ? maxRatio - minRatio : 0.0;
        return injuredCount;
    }

    private static bool HasStatusOnTarget(in CombatFrame frame, ulong targetObjectId, uint statusId, long minRemainingMs)
    {
        if (targetObjectId == 0 || statusId == 0)
            return false;

        var statuses = frame.Statuses.Span;
        var slot = frame.StatusIndex.First(statuses, targetObjectId, statusId);
        if (slot >= 0)
        {
            for (var current = slot; current >= 0; current = frame.StatusIndex.Next(current))
            {
                if ((uint)current >= (uint)statuses.Length)
                    break;

                ref readonly var status = ref statuses[current];
                if (MatchesRemaining(in status, minRemainingMs))
                    return true;
            }

            return false;
        }

        if (!frame.StatusIndex.IsEmpty)
            return false;

        for (var i = 0; i < statuses.Length; i++)
        {
            ref readonly var status = ref statuses[i];
            if (status.TargetObjectId == targetObjectId
                && status.StatusId == statusId
                && MatchesRemaining(in status, minRemainingMs))
            {
                return true;
            }
        }

        return false;
    }

    private static bool MatchesRemaining(in StatusSnapshot status, long minRemainingMs)
    {
        if (minRemainingMs <= 0)
            return true;

        return status.RemainingMs is { } remaining && remaining >= minRemainingMs;
    }
}

using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist4.ACR.Common;

/// <summary>统一的友方队友射程与视线黑名单可达性查询。</summary>
public static class PartyQuery
{
    /// <summary>检查指定目标在当前采样时刻是否仍处于视线阻挡黑名单内。</summary>
    public static bool IsBlocked(ICombatFrame frame, ulong objectId)
    {
        var nowMs = frame.Header.SampledAtMs;
        foreach (ref readonly var blocked in frame.BlockedTargets.Span)
        {
            if (blocked.ObjectId == objectId && blocked.ExpiresAtMs > nowMs)
                return true;
        }

        return false;
    }

    /// <summary>检查队友是否存活、可选中、非本地玩家、在指定射程内且未被视线黑名单屏蔽。</summary>
    public static bool IsAllyReachable(ICombatFrame frame, in PartyMemberSnapshot member, float maxRangeYalms) =>
        member.ObjectId != 0
        && member.ObjectId != frame.Player.ObjectId
        && member.IsDead == false
        && member.IsTargetable == true
        && FrameQuery.HitboxDistanceYalms(frame.Player, member) is { } distance
        && distance <= maxRangeYalms
        && !IsBlocked(frame, member.ObjectId);
}

using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist4.ACR.Common;

/// <summary>四名治疗职业共用的康复驱散目标选择与防抖原语（零堆分配）。</summary>
public static class HealerCleanseQuery
{
    /// <summary>康复施放后的防重复提交窗口（毫秒）。</summary>
    public const long EsunaDebounceMs = 1_000;

    /// <summary>
    /// 按「最低血量可达队员 → 本地玩家自身 → 其余可达队员」顺序选择需要驱散的目标并返回康复 GCD 意图；
    /// 当整帧无可驱散状态、处于 1 秒防抖窗内或康复未就绪时返回 null。
    /// </summary>
    public static ResolverResult? SelectEsunaTarget(
        ICombatFrame frame,
        in ActionCatalogEntry esuna,
        ulong? lowestHpMemberId,
        float maxRangeYalms)
    {
        if (frame.HasAnyDispellableStatus == false
            || FrameQuery.RecentlyUsedAction(frame, esuna.Key, EsunaDebounceMs)
            || !ActionReadyQuery.IsReady(frame, esuna))
        {
            return null;
        }

        var playerId = frame.Player.ObjectId;
        if (lowestHpMemberId is { } lowestId
            && lowestId != 0
            && FrameQuery.HasDispellableDebuff(frame, lowestId))
        {
            return IntentBuild.Gcd(
                esuna.Key,
                lowestId == playerId ? ActionTarget.Self : ActionTarget.ForObjectId(lowestId));
        }

        if (playerId != 0
            && playerId != lowestHpMemberId
            && FrameQuery.HasDispellableDebuff(frame, playerId))
        {
            return IntentBuild.Gcd(esuna.Key, ActionTarget.Self);
        }

        foreach (ref readonly var member in frame.Party.Span)
        {
            if (member.ObjectId != lowestHpMemberId
                && PartyQuery.IsAllyReachable(frame, member, maxRangeYalms)
                && FrameQuery.HasDispellableDebuff(frame, member.ObjectId))
            {
                return IntentBuild.Gcd(esuna.Key, ActionTarget.ForObjectId(member.ObjectId));
            }
        }

        return null;
    }
}

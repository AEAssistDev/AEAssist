using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist4.ACR.Common;

/// <summary>远敏三职业互斥团减（策动/行吟/防守之桑巴）与命中过期保护查询。</summary>
public static class RangedMitigationQuery
{
    /// <summary>防守之桑巴（舞者远敏团减）。</summary>
    public const uint ShieldSambaStatus = 1_826;

    /// <summary>行吟（诗人远敏团减）。</summary>
    public const uint TroubadourStatus = 1_934;

    /// <summary>策动（机工远敏团减）。</summary>
    public const uint TacticianStatus = 1_951;

    /// <summary>判断状态 ID 是否属于远敏互斥团减之一。</summary>
    public static bool IsRangedPartyMitigation(uint statusId) =>
        statusId is TacticianStatus or TroubadourStatus or ShieldSambaStatus;

    /// <summary>计算距伤害落地的剩余毫秒数；当伤害已落地或超时（≤ 0）时返回 false。</summary>
    public static bool TryTimeToImpactMs(ICombatFrame frame, in MitigationRequest request, out long remainingMs)
    {
        remainingMs = request.ImpactAtMs - frame.Header.SampledAtMs;
        return remainingMs > 0;
    }

    /// <summary>检查本地玩家身上是否已有覆盖本次命中的远敏团减状态。</summary>
    public static bool IsCoveredByRangedPartyMitigation(ICombatFrame frame, long timeToImpactMs)
    {
        var playerId = frame.Player.ObjectId;
        foreach (ref readonly var status in frame.Statuses.Span)
        {
            if (status.TargetObjectId == playerId
                && IsRangedPartyMitigation(status.StatusId)
                && status.RemainingMs is { } duration
                && duration > timeToImpactMs)
                return true;
        }

        return false;
    }

    /// <summary>检查指定目标身上是否有覆盖本次命中的指定减伤/减攻状态。</summary>
    public static bool IsStatusCoveringImpact(ICombatFrame frame, ulong targetObjectId, uint statusId, long timeToImpactMs)
    {
        if (targetObjectId == 0)
            return false;

        foreach (ref readonly var status in frame.Statuses.Span)
        {
            if (status.TargetObjectId == targetObjectId
                && status.StatusId == statusId
                && status.RemainingMs is { } duration
                && duration > timeToImpactMs)
                return true;
        }

        return false;
    }
}

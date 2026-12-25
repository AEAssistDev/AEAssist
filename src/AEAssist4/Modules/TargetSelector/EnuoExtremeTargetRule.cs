using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Framework.Di;

namespace AEAssist4.TargetSelector;

// 恩欧歼殛战：P2 踩塔携带「强制死斗」期间强制独占锁定配对的「死斗」小怪，非死斗期间排除队友的决斗小怪。
[Service(typeof(IDutyTargetRule))]
internal sealed class EnuoExtremeTargetRule : IDutyTargetRule
{
    internal const uint TerritoryId = 1362;
    internal const uint ContentId = 1116;
    internal const uint ForcedDuelFirst = 5357;
    internal const uint ForcedDuelLast = 5364;
    internal const uint DuelFirst = 5365;
    internal const uint DuelLast = 5372;

    private static readonly DutyTargetRuleInfo RuleInfo = new(
        "enuo_extreme",
        "target_selector.duty_rules.enuo_extreme.name", // 恩欧歼殛战
        "target_selector.duty_category.trial", // 讨伐歼灭战
        "target_selector.duty_rules.enuo_extreme.scope", // P2 踩塔 · 强制死斗小怪
        "target_selector.duty_rules.enuo_extreme.desc", // 携带「强制死斗」时强制独占锁定配对的「死斗」小怪并排除其他目标，击破后恢复常规选敌
        "target_selector.duty_rules.enuo_extreme.detail_desc", // 未携带「强制死斗」时自动排除其他队友的「死斗」小怪，避免无效攻击与误计入 AoE 范围
        DisplayOrder: 60);

    public IReadOnlyCollection<uint> TerritoryIds { get; } = [TerritoryId];

    public DutyTargetRuleInfo? Info => RuleInfo;

    public bool IsMechanicTarget(in CombatFrame frame, in EntitySnapshot candidate)
    {
        if (!Applies(in frame) || candidate.ObjectId == 0 || candidate.ObjectId == frame.Player.ObjectId)
            return false;

        var expectedDuelStatus = GetPlayerExpectedDuelStatus(in frame);
        return expectedDuelStatus != 0 && FrameQuery.Status(frame, candidate.ObjectId, expectedDuelStatus) is not null;
    }

    public ulong? GetExclusiveTarget(in CombatFrame frame)
    {
        if (!Applies(in frame))
            return null;

        var expectedDuelStatus = GetPlayerExpectedDuelStatus(in frame);
        if (expectedDuelStatus == 0)
            return null;

        var playerId = frame.Player.ObjectId;
        ulong? bestId = null;
        foreach (ref readonly var status in frame.Statuses.Span)
        {
            if (status.StatusId != expectedDuelStatus)
                continue;

            var targetId = status.TargetObjectId;
            if (targetId == 0 || targetId == playerId)
                continue;

            if (!TargetSelection.TryFindEntity(frame, targetId, out var entity)
                || entity.IsDead == true
                || entity.CurrentHp == 0)
            {
                continue;
            }

            if (bestId is null || targetId < bestId.Value)
                bestId = targetId;
        }

        return bestId;
    }

    public int? GetPriority(in CombatFrame frame, in EntitySnapshot candidate)
    {
        if (!Applies(in frame))
            return 0;

        var expectedDuelStatus = GetPlayerExpectedDuelStatus(in frame);
        if (expectedDuelStatus != 0)
            return FrameQuery.Status(frame, candidate.ObjectId, expectedDuelStatus) is not null ? 1 : null;

        return HasAnyDuelStatus(in frame, candidate.ObjectId) ? null : 0;
    }

    private static bool Applies(in CombatFrame frame) =>
        frame.Header.TerritoryId == TerritoryId && frame.Encounter.ContentId is null or ContentId;

    private static uint GetPlayerExpectedDuelStatus(in CombatFrame frame)
    {
        var playerId = frame.Player.ObjectId;
        if (playerId == 0)
            return 0;

        // 5357..5364「强制死斗」与 5365..5372「死斗」按偏移量严格一一配对，常驻状态剩余时间可能为 0。
        for (var statusId = ForcedDuelFirst; statusId <= ForcedDuelLast; statusId++)
            if (FrameQuery.Status(frame, playerId, statusId) is not null)
                return DuelFirst + (statusId - ForcedDuelFirst);

        return 0;
    }

    private static bool HasAnyDuelStatus(in CombatFrame frame, ulong objectId)
    {
        if (objectId == 0)
            return false;

        for (var statusId = DuelFirst; statusId <= DuelLast; statusId++)
            if (FrameQuery.Status(frame, objectId, statusId) is not null)
                return true;

        return false;
    }
}

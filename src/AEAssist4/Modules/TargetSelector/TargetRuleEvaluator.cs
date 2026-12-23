using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist4.TargetSelector;

// 在候选通过硬门槛之后、排序之前按时间轴目标规则求值；不分配、不缓存跨帧状态。
internal static class TargetRuleEvaluator
{
    internal readonly record struct Result(long Weight, bool Excluded);

    public static Result Evaluate(
        in CombatFrame frame,
        IReadOnlyList<TimelineTargetRule> rules,
        string? phaseId,
        in EntitySnapshot entity)
    {
        long weight = 0;
        var elapsedMs = frame.Encounter.CombatElapsedMs;
        for (var index = 0; index < rules.Count; index++)
        {
            var rule = rules[index];
            if (!rule.IsActive(phaseId, elapsedMs))
                continue;
            if (rule.When is { } condition && !Matches(condition, frame, entity))
                continue;
            if (rule.Exclude)
                return new Result(0, true);
            weight += rule.Weight;
        }

        return new Result(weight, false);
    }

    private static bool Matches(in TargetRuleCondition condition, in CombatFrame frame, in EntitySnapshot entity)
    {
        switch (condition.Kind)
        {
            case TargetRuleConditionKind.All:
                for (var index = 0; index < condition.Children.Count; index++)
                    if (!Matches(condition.Children[index], frame, entity))
                        return false;
                return true;
            case TargetRuleConditionKind.Any:
                for (var index = 0; index < condition.Children.Count; index++)
                    if (Matches(condition.Children[index], frame, entity))
                        return true;
                return false;
            case TargetRuleConditionKind.Not:
                return condition.Children.Count > 0 && !Matches(condition.Children[0], frame, entity);
            case TargetRuleConditionKind.DataId:
                return ContainsId(condition.Ids, entity.DataId);
            case TargetRuleConditionKind.BnpcNameId:
                return entity.BattleNpcNameId is { } nameId && ContainsId(condition.Ids, nameId);
            case TargetRuleConditionKind.InEnemyList:
                return frame.EnemyList.Contains(entity.ObjectId);
            case TargetRuleConditionKind.IsBoss:
                return entity.IsBoss == true;
            case TargetRuleConditionKind.IsDummy:
                return entity.IsDummy == true;
            case TargetRuleConditionKind.IsHostile:
                return entity.IsHostile == true;
            case TargetRuleConditionKind.InCombat:
                return entity.InCombat == true;
            case TargetRuleConditionKind.HpPercent:
                if (entity.CurrentHp is not { } currentHp || entity.MaxHp is not { } maxHp || maxHp == 0)
                    return false;
                return InRange(currentHp * 100.0 / maxHp, condition.Gte, condition.Lte);
            case TargetRuleConditionKind.CurrentHp:
                return entity.CurrentHp is { } current && InRange(current, condition.Gte, condition.Lte);
            case TargetRuleConditionKind.MaxHp:
                return entity.MaxHp is { } maximum && InRange(maximum, condition.Gte, condition.Lte);
            case TargetRuleConditionKind.Distance:
                return FrameQuery.HitboxDistanceYalms(frame.Player, entity) is { } distance
                    && float.IsFinite(distance) && InRange(distance, condition.Gte, condition.Lte);
            case TargetRuleConditionKind.Status:
                return MatchesStatus(in condition, frame, entity.ObjectId);
            case TargetRuleConditionKind.Marker:
                return condition.AttackMarker is { } attackMarker
                    ? entity.AttackMarkerNumber == attackMarker
                    : condition.Flag == true && entity.HasIgnoreMarker;
            case TargetRuleConditionKind.Casting:
                return MatchesCasting(in condition, entity);
            case TargetRuleConditionKind.TargetingParty:
                return entity.CurrentTargetObjectId is { } targetId && IsPartyTarget(frame, targetId);
            case TargetRuleConditionKind.FateId:
                return condition.Value is { } fateId && entity.FateId == fateId;
            default:
                return false;
        }
    }

    private static bool MatchesStatus(in TargetRuleCondition condition, in CombatFrame frame, ulong targetObjectId)
    {
        var statuses = frame.Statuses.Span;
        var targetId = condition.StatusScope == TargetRuleStatusScope.Player
            ? frame.Player.ObjectId
            : targetObjectId;
        for (var index = 0; index < statuses.Length; index++)
        {
            ref readonly var status = ref statuses[index];
            if (status.TargetObjectId != targetId || status.StatusId != condition.Value)
                continue;
            if (condition.MinStacks is { } minStacks && (status.Stacks is not { } stacks || stacks < minStacks))
                continue;
            if (condition.MaxStacks is { } maxStacks && (status.Stacks is not { } currentStacks || currentStacks > maxStacks))
                continue;
            if (condition.MinRemainingMs is { } minRemainingMs
                && (status.RemainingMs is not { } remainingMs || remainingMs < minRemainingMs))
                continue;
            return true;
        }
        return false;
    }

    private static bool MatchesCasting(in TargetRuleCondition condition, in EntitySnapshot entity)
    {
        if (entity.IsCasting != true)
            return false;
        if (condition.Value is { } actionId && entity.CastActionId != actionId)
            return false;
        if (condition.Flag is { } interruptible && entity.IsCastInterruptible != interruptible)
            return false;
        if (condition.MinRemainingMs is { } minRemainingMs
            && (entity.CastRemainingMs is not { } remainingMs || remainingMs < minRemainingMs))
            return false;
        return true;
    }

    private static bool IsPartyTarget(in CombatFrame frame, ulong targetId)
    {
        if (targetId == frame.Player.ObjectId)
            return true;
        var party = frame.Party.Span;
        for (var index = 0; index < party.Length; index++)
            if (party[index].ObjectId == targetId)
                return true;
        return false;
    }

    private static bool ContainsId(IReadOnlyList<uint> ids, uint value)
    {
        for (var index = 0; index < ids.Count; index++)
            if (ids[index] == value)
                return true;
        return false;
    }

    private static bool InRange(double value, double? gte, double? lte)
        => (gte is not { } minimum || value >= minimum)
            && (lte is not { } maximum || value <= maximum);
}

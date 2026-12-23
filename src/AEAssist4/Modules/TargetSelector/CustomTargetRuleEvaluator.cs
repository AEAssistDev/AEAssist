using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Config;

namespace AEAssist4.TargetSelector;

// 自动选敌的自定义条件规则求值：每条规则独立判断一个条件，命中后累加权重或排除候选。
internal static class CustomTargetRuleEvaluator
{
    internal readonly record struct Result(long Weight, bool Excluded);

    public static Result Evaluate(in CombatFrame frame, IReadOnlyList<TargetSelectorRule> rules, in EntitySnapshot entity)
    {
        long weight = 0;
        for (var index = 0; index < rules.Count; index++)
        {
            var rule = rules[index];
            if (rule is null || !rule.Enabled)
                continue;
            var matched = Matches(in frame, rule, in entity);
            if (rule.Invert)
                matched = !matched;
            if (!matched)
                continue;
            if (rule.Exclude)
                return new Result(0, true);
            weight += rule.Weight;
        }

        return new Result(weight, false);
    }

    private static bool Matches(in CombatFrame frame, TargetSelectorRule rule, in EntitySnapshot entity)
    {
        switch (rule.Condition)
        {
            case TargetSelectorRuleCondition.DataId:
                return ContainsId(rule.Ids, entity.DataId);
            case TargetSelectorRuleCondition.BnpcNameId:
                return entity.BattleNpcNameId is { } nameId && ContainsId(rule.Ids, nameId);
            case TargetSelectorRuleCondition.InEnemyList:
                return frame.EnemyList.Contains(entity.ObjectId);
            case TargetSelectorRuleCondition.IsBoss:
                return entity.IsBoss == true;
            case TargetSelectorRuleCondition.IsDummy:
                return entity.IsDummy == true;
            case TargetSelectorRuleCondition.IsHostile:
                return entity.IsHostile == true;
            case TargetSelectorRuleCondition.InCombat:
                return entity.InCombat == true;
            case TargetSelectorRuleCondition.TargetingParty:
                return entity.CurrentTargetObjectId is { } targetId && IsPartyTarget(in frame, targetId);
            case TargetSelectorRuleCondition.HpPercent:
                if (entity.CurrentHp is not { } currentHp || entity.MaxHp is not { } maxHp || maxHp == 0)
                    return false;
                var hpPercent = currentHp * 100.0 / maxHp;
                return hpPercent >= rule.MinPercent && hpPercent <= rule.MaxPercent;
            case TargetSelectorRuleCondition.Distance:
                return FrameQuery.HitboxDistanceYalms(frame.Player, entity) is { } distance
                    && float.IsFinite(distance)
                    && distance >= rule.MinDistance && distance <= rule.MaxDistance;
            case TargetSelectorRuleCondition.Status:
                return MatchesStatus(in frame, rule, entity.ObjectId);
            case TargetSelectorRuleCondition.Marker:
                return (rule.AttackMarker is >= 1 and <= 8 && entity.AttackMarkerNumber == rule.AttackMarker)
                    || rule.MarkerIgnore && entity.HasIgnoreMarker;
            case TargetSelectorRuleCondition.FateId:
                return rule.Value != 0 && entity.FateId == rule.Value;
            default:
                return false;
        }
    }

    private static bool MatchesStatus(in CombatFrame frame, TargetSelectorRule rule, ulong targetObjectId)
    {
        if (rule.Value == 0)
            return false;
        var statuses = frame.Statuses.Span;
        var targetId = rule.OnPlayer ? frame.Player.ObjectId : targetObjectId;
        for (var index = 0; index < statuses.Length; index++)
        {
            ref readonly var status = ref statuses[index];
            if (status.TargetObjectId != targetId || status.StatusId != rule.Value)
                continue;
            if (rule.MinStacks > 0 && (status.Stacks is not { } stacks || stacks < rule.MinStacks))
                continue;
            if (rule.MaxStacks > 0 && (status.Stacks is not { } currentStacks || currentStacks > rule.MaxStacks))
                continue;
            if (rule.MinRemainingMs > 0
                && (status.RemainingMs is not { } remainingMs || remainingMs < rule.MinRemainingMs))
                continue;
            return true;
        }
        return false;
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
}

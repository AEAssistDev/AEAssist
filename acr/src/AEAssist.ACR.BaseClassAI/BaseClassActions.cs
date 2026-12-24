using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Jobs;

namespace AEAssist.ACR.BaseClassAI;

/// <summary>基础职业循环共用的只读查询与小工具；所有决策直接消费原始帧，不构造帧壳。</summary>
internal static class BaseClassActions
{
    public const string AutoPullKey = "auto-pull";
    public const string AutoHealKey = "auto-heal";

    public static ActionCatalog CatalogFor(JobId mappedJob, ActionCatalog source)
    {
        var definition = JobCatalog.For(mappedJob);
        if (definition is null)
            return source;

        var allowed = new HashSet<uint>();
        // 用 30 级动作表裁剪：满级表会把 Rage of Halone 等低级形态升级成 52 级形态而误删。
        foreach (var action in definition.World.ActionsForLevel(30))
        {
            allowed.Add(action.ActionId);
            if (action.CanonicalId != 0)
                allowed.Add(action.CanonicalId);
            if (action.ReplacementInto != 0)
                allowed.Add(action.ReplacementInto);
        }

        var entries = source.Entries
            .Where(entry => entry.Kind == ActionKind.Potion || allowed.Contains(entry.CanonicalId))
            .ToArray();
        return new ActionCatalog(entries);
    }

    public static bool Ready(in ICombatFrame frame, in ActionCatalogEntry action)
        => ActionReadyQuery.IsReady(frame, action);

    public static bool TargetValid(in ICombatFrame frame)
        => FrameQuery.HasAttackableTarget(frame);

    public static bool InAttackRange(in ICombatFrame frame, JobId baseJob, float? overrideRange = null)
    {
        if (!FrameQuery.TryCurrentEntity(frame, out var target))
            return false;
        var range = overrideRange ?? JobRangeFacts.AttackRange(JobRoleFacts.RoleOf(baseJob));
        return range > 0
            && FrameQuery.HitboxDistanceYalms(frame.Player, target) is { } distance
            && distance <= range;
    }

    public static int Hits(in ICombatFrame frame, float radiusYalms)
        => FrameQuery.CountNearTarget(frame, radiusYalms);

    public static ResolverResult Gcd(in ActionCatalogEntry action, ActionTarget? target = null)
        => IntentBuild.Gcd(action.Key, target);

    public static ResolverResult Ogcd(in ActionCatalogEntry action, ActionTarget? target = null,
        WeaveTiming weave = WeaveTiming.Asap)
        => IntentBuild.Ogcd(action.Key, weave, target);

    public static bool TryLowestHpPartyMember(in ICombatFrame frame, int thresholdPercent,
        out PartyMemberSnapshot member)
    {
        member = default;
        var found = false;
        var lowest = int.MaxValue;
        foreach (ref readonly var candidate in frame.Party.Span)
        {
            if (candidate.IsDead == true || !PartyQuery.IsAllyReachable(frame, candidate, 30f))
                continue;
            if (FrameQuery.HpPercent(candidate) is not { } hp || hp > thresholdPercent || hp >= lowest)
                continue;
            lowest = hp;
            member = candidate;
            found = true;
        }
        return found;
    }

    public static bool TryDispellablePartyMember(in ICombatFrame frame, out PartyMemberSnapshot member)
    {
        foreach (ref readonly var candidate in frame.Party.Span)
        {
            if (candidate.IsDead == true || !PartyQuery.IsAllyReachable(frame, candidate, 30f)
                || !FrameQuery.HasDispellableDebuff(frame, candidate.ObjectId))
                continue;
            member = candidate;
            return true;
        }
        member = default;
        return false;
    }

    public static int LowPartyCount(in ICombatFrame frame, int thresholdPercent)
    {
        var count = 0;
        foreach (ref readonly var candidate in frame.Party.Span)
        {
            if (candidate.IsDead == true
                || FrameQuery.HpPercent(candidate) is not { } hp
                || hp > thresholdPercent)
                continue;
            count++;
        }
        return count;
    }

    public static bool HasTargetStatus(in ICombatFrame frame, uint statusId)
        => FrameQuery.TryCurrentEntity(frame, out var target)
            && FrameQuery.HasStatus(frame, target.ObjectId, statusId);
}

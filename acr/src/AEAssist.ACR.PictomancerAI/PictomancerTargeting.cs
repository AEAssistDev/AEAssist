using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.JobPack;
using AEAssist4.JobPack.Pictomancer;
using static AEAssist4.JobPack.Pictomancer.PictomancerJobFacts;

namespace AEAssist.ACR.PictomancerAI;

/// <summary>为即将提交的范围魔法或能力技挑选有最高总威力的主目标。</summary>
internal static class PictomancerTargeting
{
    // 给共享选择器留出至少一次重评的时间，赶在公共复唱队列打开前改为下一发魔法。
    private const int PreferGcdWithinMs = 700;

    public static AoeTargetingDecision Select(ICombatFrame frame, ICallbackContext context, AoeTargetingContext targets)
    {
        if (frame.AoeDisabled || frame.Encounter.InCombat != true || targets.Enemies.Length < 2
            || TargetSelection.PhaseOf(frame) == TargetSelectionPhase.Countdown
            || !PictomancerPolicy.TryState(frame, out var level, out _))
            return default;

        var actions = PictomancerActionTable.ForLevel(level);
        if (frame.ExecutionWindow.GcdRemainingMs > PreferGcdWithinMs
            && BestTarget(frame, targets, actions, weave: true) is { IsValid: true } ogcd)
            return ogcd;

        return BestTarget(frame, targets, actions, weave: false);
    }

    private static AoeTargetingDecision BestTarget(ICombatFrame frame, in AoeTargetingContext targets,
        IReadOnlyList<SimulatedActionSpec> actions, bool weave)
    {
        var best = default(AoeTargetingDecision);
        var priority = double.NegativeInfinity;
        foreach (ref readonly var candidate in targets.Candidates.Span)
        {
            if (candidate.Entity.PositionYalms is not { } position)
                continue;

            var circle = new AoeCircle(position, SplashRadius);
            var hits = 0;
            foreach (ref readonly var enemy in targets.Enemies.Span)
                if (circle.Contains(enemy))
                    hits++;

            // 与实战复用同一套动作优先级，候选的聚怪程度也影响单体与群体彩色魔法的选择。
            var intent = weave
                ? PictomancerPolicy.PickOgcd(frame, candidate.Entity, hits)
                : PictomancerPolicy.PickGcd(frame, candidate.Entity, hits, forecast: true);
            if (intent.Outcome != ResolverOutcome.Execute
                || FrameQuery.Action(frame, intent.Intent.ActionKey)?.ResolvedId is not { } id
                || !TryFindAreaAction(actions, id, out var action))
                continue;

            var decision = Score(frame, targets, candidate, position, intent.Intent.ActionKey, action);
            if (!AoeTargetingQuery.IsBetter(decision, candidate, best, priority, targets.CurrentTargetObjectId)
                || !CanAim(frame, candidate.Entity, intent.Intent.ActionKey))
                continue;
            best = decision;
            priority = candidate.PriorityScore;
        }
        return best;
    }

    private static AoeTargetingDecision Score(ICombatFrame frame, in AoeTargetingContext targets,
        in AoeTargetCandidate candidate, Vector3 position, ActionCatalogKey key, in SimulatedActionSpec action)
    {
        var damage = new AoeTargetDamage(action.Potency, action.Potency * action.AoeSecondaryPotencyMultiplier);
        // 直线以玩家为起点，圆形以目标为圆心。
        if (action.AoeLineHalfWidthYalms <= 0)
            return AoeTargetingQuery.Score(frame, targets, candidate, key, new AoeCircle(position, action.AoeRadiusYalms), damage);

        if (frame.Player.PositionYalms is not { } origin)
            return default;
        var direction = position - origin;
        var facing = direction.X != 0 || direction.Z != 0
            ? MathF.Atan2(direction.X, direction.Z)
            : frame.Player.FacingRadians ?? float.NaN;
        var line = new AoeRect(origin, facing, action.AoeRadiusYalms, action.AoeLineHalfWidthYalms);
        return AoeTargetingQuery.Score(frame, targets, candidate, key, line, damage);
    }

    private static bool TryFindAreaAction(IReadOnlyList<SimulatedActionSpec> actions, uint id, out SimulatedActionSpec match)
    {
        for (var index = 0; index < actions.Count; index++)
        {
            var action = actions[index];
            if (action.ActionId == id && action.Potency > 0 && action.AoeRadiusYalms > 0)
            {
                match = action;
                return true;
            }
        }
        match = default;
        return false;
    }

    internal static bool CanAim(ICombatFrame frame, in EntitySnapshot candidate, ActionCatalogKey key) =>
        TargetSelection.Admit(frame, candidate.ObjectId) == TargetAdmission.Admitted
        && (frame.IsActionTargetReachable(key, candidate.ObjectId)
            ?? FrameQuery.HitboxDistanceYalms(frame.Player, candidate) is <= AttackRange);
}

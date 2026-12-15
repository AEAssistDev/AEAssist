using System.Numerics;
using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Jobs;
using AEAssist4.Jobs.Pictomancer;
using static AEAssist4.Jobs.Pictomancer.PictomancerActions;
using static AEAssist4.Jobs.Pictomancer.PictomancerJobFacts;

namespace AEAssist.ACR.PictomancerAI;

/// <summary>为即将提交的范围魔法或能力技挑选有最高总威力的主目标。</summary>
internal sealed class PictomancerTargeting(PictomancerPolicy policy)
{
    // 给共享选择器留出至少一次重评的时间，赶在公共复唱队列打开前改为下一发魔法。
    private const int PreferGcdWithinMs = 700;

    public AoeTargetingDecision Select(ICombatFrame frame, ICallbackContext context, AoeTargetingContext targets)
    {
        if (frame.AoeDisabled || frame.Encounter.InCombat != true || targets.Enemies.Length < 2
            || TargetSelection.PhaseOf(frame) == TargetSelectionPhase.Countdown
            || !PictomancerPolicy.TryState(frame, out var level, out _))
            return default;

        var actions = PictomancerActionTable.ForLevel(level);
        if (frame.ExecutionWindow.GcdRemainingMs > PreferGcdWithinMs
            && HasReadyAreaOgcd(frame)
            && BestTarget(frame, context, targets, actions, weave: true) is { IsValid: true } ogcd)
            return ogcd;

        return BestTarget(frame, context, targets, actions, weave: false);
    }

    private static bool HasReadyAreaOgcd(ICombatFrame frame) =>
        PictomancerPolicy.Ready(frame, Moogle)
        || PictomancerPolicy.Ready(frame, Madeen)
        || PictomancerPolicy.Ready(frame, PomMuse)
        || PictomancerPolicy.Ready(frame, WingMuse)
        || PictomancerPolicy.Ready(frame, ClawMuse)
        || PictomancerPolicy.Ready(frame, MawMuse);

    private AoeTargetingDecision BestTarget(ICombatFrame frame, ICallbackContext context, in AoeTargetingContext targets,
        IReadOnlyList<SimulatedActionSpec> actions, bool weave)
    {
        var best = default(AoeTargetingDecision);
        var priority = double.NegativeInfinity;
        var hasOrigin = frame.Player.PositionYalms is not null;
        var origin = frame.Player.PositionYalms ?? Vector3.Zero;
        var checkMadeenLine = weave && hasOrigin && PictomancerPolicy.Ready(frame, Madeen);
        var checkRainbowLine = !weave && hasOrigin
            && FrameQuery.OwnedStatusRemaining(frame, frame.Player.ObjectId, RainbowReady) > 0
            && PictomancerPolicy.Ready(frame, Rainbow, forecast: true);
        foreach (ref readonly var candidate in targets.Candidates.Span)
        {
            if (candidate.Entity.PositionYalms is not { } position)
                continue;

            var circle = new AoeCircle(position, SplashRadius);
            var hits = 0;
            foreach (ref readonly var enemy in targets.Enemies.Span)
                if (circle.Contains(enemy))
                    hits++;

            var lineHits = 0;
            if (hits < 2 && (checkMadeenLine || checkRainbowLine))
            {
                var dir = position - origin;
                var facing = dir.X != 0 || dir.Z != 0
                    ? MathF.Atan2(dir.X, dir.Z)
                    : frame.Player.FacingRadians ?? float.NaN;
                var line = new AoeRect(origin, facing, LineLength, LineHalfWidth);
                foreach (ref readonly var enemy in targets.Enemies.Span)
                    if (line.Contains(enemy))
                        lineHits++;
            }

            if (hits < 2 && lineHits < 2)
                continue;

            // 与实战复用同一套动作优先级，候选的聚怪程度也影响单体与群体彩色魔法的选择。
            var intent = weave
                ? policy.PickOgcd(frame, candidate.Entity, hits, context: context)
                : policy.PickGcd(frame, candidate.Entity, hits, forecast: true, context: context);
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
        && TargetQuery.CanReach(frame, key, candidate, AttackRange);
}

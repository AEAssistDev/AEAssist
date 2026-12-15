using System.Numerics;
using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Jobs;
using AEAssist4.Jobs.Reaper;
using static AEAssist4.Jobs.Reaper.ReaperActions;
using static AEAssist4.Jobs.Reaper.ReaperJobFacts;

namespace AEAssist.ACR.ReaperAI;

/// <summary>为即将提交的范围战技、直线大丰收、扇形挥割与溅射魔法挑选预期总威力最高的主目标。</summary>
internal sealed class ReaperTargeting(ReaperPolicy policy)
{
    private const int PreferGcdWithinMs = 700;
    private const float SplashCircleRadius = 5f;
    private const float PlentifulLineHalfWidth = 2f;

    public AoeTargetingDecision Select(ICombatFrame frame, ICallbackContext context, AoeTargetingContext targets)
    {
        if (!AoeTargetingHelper.CanEvaluateAoe(frame, in targets)
            || !ReaperPolicy.TryState(frame, out var level, out _))
        {
            return default;
        }

        var actions = ReaperActionTable.ForLevel(level);
        if (frame.ExecutionWindow.GcdRemainingMs > PreferGcdWithinMs
            && HasReadyAreaOgcd(frame)
            && BestTarget(frame, context, targets, actions, weave: true) is { IsValid: true } ogcd)
        {
            return ogcd;
        }

        return BestTarget(frame, context, targets, actions, weave: false);
    }

    private static bool HasReadyAreaOgcd(ICombatFrame frame) =>
        ReaperPolicy.Ready(frame, Gluttony)
        || ReaperPolicy.Ready(frame, Sacrificium)
        || ReaperPolicy.Ready(frame, GrimSwathe)
        || ReaperPolicy.Ready(frame, LemuresScythe);

    private AoeTargetingDecision BestTarget(ICombatFrame frame, ICallbackContext context, in AoeTargetingContext targets,
        IReadOnlyList<SimulatedActionSpec> actions, bool weave)
    {
        var best = default(AoeTargetingDecision);
        var priority = double.NegativeInfinity;
        var origin = frame.Player.PositionYalms;
        var fallbackFacing = frame.Player.FacingRadians;
        var enemies = targets.Enemies.Span;
        foreach (ref readonly var candidate in targets.Candidates.Span)
        {
            if (candidate.Entity.PositionYalms is not { } position)
                continue;

            if (MaxGeometricHits(origin, position, fallbackFacing, enemies, includeLine: !weave) < 2)
                continue;

            var intent = weave
                ? policy.PickOgcd(frame, candidate.Entity, context)
                : policy.PickGcd(frame, candidate.Entity, forecast: true, context: context);
            if (intent.Outcome != ResolverOutcome.Execute
                || FrameQuery.Action(frame, intent.Intent.ActionKey)?.ResolvedId is not { } id
                || !AoeTargetingHelper.TryFindAreaAction(actions, id, out var action, requireHostileOrigin: true))
            {
                continue;
            }

            var decision = AoeTargetingHelper.ScoreAreaSpec(frame, in targets, in candidate, position, intent.Intent.ActionKey, in action);
            if (!AoeTargetingQuery.IsBetter(decision, candidate, best, priority, targets.CurrentTargetObjectId)
                || !AoeTargetingHelper.CanAim(frame, candidate.Entity, intent.Intent.ActionKey, action.RangeYalms))
            {
                continue;
            }

            best = decision;
            priority = candidate.PriorityScore;
        }

        return best;
    }

    private static int MaxGeometricHits(
        Vector3? origin,
        Vector3 position,
        float? fallbackFacing,
        ReadOnlySpan<EntitySnapshot> enemies,
        bool includeLine)
    {
        var circle = new AoeCircle(position, SplashCircleRadius);
        var circleHits = 0;
        var hasOrigin = origin.HasValue;
        var orig = origin.GetValueOrDefault();
        var facing = hasOrigin
            ? AoeTargetingHelper.FacingTowards(orig, position, fallbackFacing)
            : float.NaN;

        var hasDirectional = hasOrigin && !float.IsNaN(facing);
        var cone = hasDirectional ? new AoeCone(orig, facing, ConeRange, ConeHalfAngleRadians) : default;
        var line = includeLine && hasDirectional ? new AoeRect(orig, facing, PlentifulLineRange, PlentifulLineHalfWidth) : default;
        var coneHits = 0;
        var lineHits = 0;

        foreach (ref readonly var enemy in enemies)
        {
            if (!TargetQuery.CanBeHitByAoe(enemy))
                continue;

            if (circle.Contains(enemy) && ++circleHits >= 2)
                return 2;

            if (!hasDirectional)
                continue;

            if (cone.Contains(enemy) && ++coneHits >= 2)
                return 2;

            if (includeLine && line.Contains(enemy) && ++lineHits >= 2)
                return 2;
        }

        return Math.Max(circleHits, Math.Max(coneHits, lineHits));
    }

    internal static float MaxRangeFor(byte level, uint actionId)
    {
        var actions = ReaperActionTable.ForLevel(level);
        for (var index = 0; index < actions.Count; index++)
        {
            if (actions[index].ActionId == actionId)
                return actions[index].RangeYalms;
        }

        return RangedRange;
    }
}

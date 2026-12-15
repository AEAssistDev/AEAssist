using System.Numerics;
using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Jobs;
using AEAssist4.Jobs.Dragoon;
using static AEAssist4.Jobs.Dragoon.DragoonActions;
using static AEAssist4.Jobs.Dragoon.DragoonJobFacts;

namespace AEAssist.ACR.DragoonAI;

/// <summary>为即将提交的直线或圆形范围战技与能力技挑选总威力最高的主目标。</summary>
internal sealed class DragoonTargeting(DragoonPolicy policy)
{
    private const int PreferGcdWithinMs = 700;
    private const float DiveAoeRadius = 5f;

    public AoeTargetingDecision Select(ICombatFrame frame, ICallbackContext context, AoeTargetingContext targets)
    {
        if (!AoeTargetingHelper.CanEvaluateAoe(frame, in targets)
            || !DragoonPolicy.TryState(frame, out var level, out _))
            return default;

        var actions = DragoonActionTable.ForLevel(level);
        if (frame.ExecutionWindow.GcdRemainingMs > PreferGcdWithinMs
            && HasReadyAreaOgcd(frame)
            && BestTarget(frame, context, targets, actions, weave: true) is { IsValid: true } ogcd)
            return ogcd;

        return targets.Enemies.Length >= 3
            ? BestTarget(frame, context, targets, actions, weave: false)
            : default;
    }

    private static bool HasReadyAreaOgcd(ICombatFrame frame) =>
        DragoonPolicy.Ready(frame, Geirskogul)
        || DragoonPolicy.Ready(frame, Nastrond)
        || DragoonPolicy.Ready(frame, Starcross)
        || DragoonPolicy.Ready(frame, WyrmwindThrust)
        || DragoonPolicy.Ready(frame, Stardiver)
        || DragoonPolicy.Ready(frame, DragonfireDive)
        || DragoonPolicy.Ready(frame, RiseOfTheDragon);

    private AoeTargetingDecision BestTarget(ICombatFrame frame, ICallbackContext context, in AoeTargetingContext targets,
        IReadOnlyList<SimulatedActionSpec> actions, bool weave)
    {
        if (frame.Player.PositionYalms is not { } origin)
            return default;

        var best = default(AoeTargetingDecision);
        var priority = double.NegativeInfinity;
        var enemies = targets.Enemies.Span;
        foreach (ref readonly var candidate in targets.Candidates.Span)
        {
            if (candidate.Entity.PositionYalms is not { } position)
                continue;

            var facing = AoeTargetingHelper.FacingTowards(origin, position, frame.Player.FacingRadians);
            var lineHits = AoeTargetingHelper.CountRectHits(origin, facing, DoomSpikeLineLength, LineHalfWidth, enemies, requireCanBeHitByAoe: true);
            if (lineHits < 2
                && (!weave || (AoeTargetingHelper.CountRectHits(origin, facing, DragonLineLength, LineHalfWidth, enemies, requireCanBeHitByAoe: true) < 2
                    && AoeTargetingHelper.CountCircleHits(position, DiveAoeRadius, enemies, requireCanBeHitByAoe: true) < 2)))
            {
                continue;
            }

            var intent = weave
                ? policy.PickOgcd(frame, context: context, out _, aimedAt: candidate.Entity, lineHits: lineHits)
                : policy.PickGcd(frame, context: context, out _, aimedAt: candidate.Entity, lineHits: lineHits, forecast: true);

            if (intent.Outcome != ResolverOutcome.Execute
                || FrameQuery.Action(frame, intent.Intent.ActionKey)?.ResolvedId is not { } id
                || !AoeTargetingHelper.TryFindAreaAction(actions, id, out var action))
                continue;

            var decision = AoeTargetingHelper.ScoreAreaSpec(frame, in targets, in candidate, position, intent.Intent.ActionKey, in action);
            if (!AoeTargetingQuery.IsBetter(decision, candidate, best, priority, targets.CurrentTargetObjectId)
                || !AoeTargetingHelper.CanAim(frame, candidate.Entity, intent.Intent.ActionKey, action.RangeYalms))
                continue;

            best = decision;
            priority = candidate.PriorityScore;
        }

        return best;
    }

    internal static int CountLineHits(Vector3 origin, Vector3 targetPosition, float? playerFacing,
        ReadOnlySpan<EntitySnapshot> enemies, float length) =>
        AoeTargetingHelper.CountRectHits(
            origin,
            AoeTargetingHelper.FacingTowards(origin, targetPosition, playerFacing),
            length,
            LineHalfWidth,
            enemies,
            requireCanBeHitByAoe: true);
}

using System.Numerics;
using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Jobs;
using AEAssist4.Jobs.RedMage;
using static AEAssist4.Jobs.RedMage.RedMageActions;
using static AEAssist4.Jobs.RedMage.RedMageJobFacts;

namespace AEAssist.ACR.RedMageAI;

/// <summary>为即将提交的范围魔法、扇形/直线魔法或范围能力技挑选最高总威力的主目标。</summary>
internal sealed class RedMageTargeting(RedMagePolicy policy)
{
    private const int PreferGcdWithinMs = 700;

    public AoeTargetingDecision Select(ICombatFrame frame, ICallbackContext context, AoeTargetingContext targets)
    {
        if (frame.AoeDisabled || frame.Encounter.InCombat != true || targets.Enemies.Length < 2
            || TargetSelection.PhaseOf(frame) == TargetSelectionPhase.Countdown
            || !RedMagePolicy.TryState(frame, out var level, out _))
            return default;

        var actions = RedMageActionTable.ForLevel(level);
        if (frame.ExecutionWindow.GcdRemainingMs > PreferGcdWithinMs
            && HasReadyAreaOgcd(frame)
            && BestTarget(frame, context, targets, actions, weave: true) is { IsValid: true } ogcd)
            return ogcd;

        return BestTarget(frame, context, targets, actions, weave: false);
    }

    private static bool HasReadyAreaOgcd(ICombatFrame frame) =>
        RedMagePolicy.Ready(frame, ContreSixte)
        || RedMagePolicy.Ready(frame, ViceOfThorns)
        || RedMagePolicy.Ready(frame, Prefulgence);

    private AoeTargetingDecision BestTarget(
        ICombatFrame frame,
        ICallbackContext context,
        in AoeTargetingContext targets,
        IReadOnlyList<SimulatedActionSpec> actions,
        bool weave)
    {
        var best = default(AoeTargetingDecision);
        var priority = double.NegativeInfinity;
        var hasOrigin = frame.Player.PositionYalms is not null;
        var origin = frame.Player.PositionYalms ?? Vector3.Zero;

        foreach (ref readonly var candidate in targets.Candidates.Span)
        {
            if (candidate.Entity.PositionYalms is not { } position)
                continue;

            var circle = new AoeCircle(position, SplashRadius);
            var circleHits = 0;
            foreach (ref readonly var enemy in targets.Enemies.Span)
            {
                if (circle.Contains(enemy))
                    circleHits++;
            }

            var coneHits = circleHits;
            if (hasOrigin)
            {
                var dir = position - origin;
                var facing = dir.X != 0 || dir.Z != 0
                    ? MathF.Atan2(dir.X, dir.Z)
                    : frame.Player.FacingRadians ?? 0f;
                var cone = new AoeCone(origin, facing, MoulinetRange, MoulinetConeHalfAngleRadians);
                coneHits = 0;
                foreach (ref readonly var enemy in targets.Enemies.Span)
                {
                    if (cone.Contains(enemy))
                        coneHits++;
                }
            }

            if (circleHits < 2 && coneHits < 2)
                continue;

            var intent = weave
                ? policy.PickOgcd(frame, candidate.Entity, circleHits, context: context)
                : policy.PickGcd(frame, candidate.Entity, circleHits, coneHits, forecast: true, context: context);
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

    private static AoeTargetingDecision Score(
        ICombatFrame frame,
        in AoeTargetingContext targets,
        in AoeTargetCandidate candidate,
        Vector3 position,
        ActionCatalogKey key,
        in SimulatedActionSpec action)
    {
        var damage = new AoeTargetDamage(action.Potency, action.Potency * action.AoeSecondaryPotencyMultiplier);
        if (action.AoeLineHalfWidthYalms <= 0 && action.AoeConeHalfAngleRadians <= 0)
            return AoeTargetingQuery.Score(frame, targets, candidate, key, new AoeCircle(position, action.AoeRadiusYalms), damage);

        if (frame.Player.PositionYalms is not { } origin)
            return default;

        var direction = position - origin;
        var facing = direction.X != 0 || direction.Z != 0
            ? MathF.Atan2(direction.X, direction.Z)
            : frame.Player.FacingRadians ?? float.NaN;

        if (action.AoeConeHalfAngleRadians > 0)
        {
            var cone = new AoeCone(origin, facing, action.AoeRadiusYalms, action.AoeConeHalfAngleRadians);
            return AoeTargetingQuery.Score(frame, targets, candidate, key, cone, damage);
        }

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
        && TargetQuery.CanReach(frame, key, candidate, SpellRange);
}

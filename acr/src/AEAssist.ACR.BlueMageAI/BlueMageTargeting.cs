using System.Numerics;
using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Jobs;
using AEAssist4.Jobs.BlueMage;
using static AEAssist4.Jobs.BlueMage.BlueMageActions;
using static AEAssist4.Jobs.BlueMage.BlueMageJobFacts;

namespace AEAssist.ACR.BlueMageAI;

/// <summary>为青魔法师范围魔法或能力技挑选预期总威力最高的主目标。</summary>
internal sealed class BlueMageTargeting(BlueMagePolicy policy)
{
    private const int PreferGcdWithinMs = 700;

    public AoeTargetingDecision Select(ICombatFrame frame, ICallbackContext context, AoeTargetingContext targets)
    {
        if (frame.AoeDisabled || frame.Encounter.InCombat != true || targets.Enemies.Length < 2
            || TargetSelection.PhaseOf(frame) == TargetSelectionPhase.Countdown
            || !BlueMagePolicy.TryLevel(frame, out var level))
        {
            return default;
        }

        var actions = BlueMageActionTable.ForLevel(level);
        if (frame.ExecutionWindow.GcdRemainingMs > PreferGcdWithinMs
            && HasReadyAreaOgcd(frame)
            && BestTarget(frame, context, targets, actions, weave: true) is { IsValid: true } ogcd)
        {
            return ogcd;
        }

        return BestTarget(frame, context, targets, actions, weave: false);
    }

    private static bool HasReadyAreaOgcd(ICombatFrame frame) =>
        BlueMagePolicy.Ready(frame, Nightbloom)
        || BlueMagePolicy.Ready(frame, BothEnds)
        || BlueMagePolicy.Ready(frame, SeaShanty)
        || BlueMagePolicy.Ready(frame, BeingMortal)
        || BlueMagePolicy.Ready(frame, Surpanakha)
        || BlueMagePolicy.Ready(frame, ShockStrike)
        || BlueMagePolicy.Ready(frame, GlassDance)
        || BlueMagePolicy.Ready(frame, JKick)
        || BlueMagePolicy.Ready(frame, Quasar)
        || BlueMagePolicy.Ready(frame, Eruption)
        || BlueMagePolicy.Ready(frame, FeatherRain)
        || BlueMagePolicy.Ready(frame, PhantomFlurry);

    private AoeTargetingDecision BestTarget(ICombatFrame frame, ICallbackContext context, in AoeTargetingContext targets,
        IReadOnlyList<SimulatedActionSpec> actions, bool weave)
    {
        var best = default(AoeTargetingDecision);
        var priority = double.NegativeInfinity;
        foreach (ref readonly var candidate in targets.Candidates.Span)
        {
            if (candidate.Entity.PositionYalms is not { } position)
                continue;

            var circle = new AoeCircle(position, BlazeRadius);
            var hits = 0;
            foreach (ref readonly var enemy in targets.Enemies.Span)
            {
                if (circle.Contains(enemy))
                    hits++;
            }

            if (hits < 2)
                continue;

            var intent = weave
                ? policy.PickOgcd(frame, candidate.Entity, hits, context)
                : policy.PickGcd(frame, candidate.Entity, hits, forecast: true, context: context);
            if (intent.Outcome != ResolverOutcome.Execute
                || FrameQuery.Action(frame, intent.Intent.ActionKey)?.ResolvedId is not { } id
                || !TryFindAreaAction(actions, id, out var action))
            {
                continue;
            }

            var decision = Score(frame, targets, candidate, position, intent.Intent.ActionKey, action);
            if (!AoeTargetingQuery.IsBetter(decision, candidate, best, priority, targets.CurrentTargetObjectId)
                || !CanAim(frame, candidate.Entity, intent.Intent.ActionKey))
            {
                continue;
            }

            best = decision;
            priority = candidate.PriorityScore;
        }

        return best;
    }

    private static AoeTargetingDecision Score(ICombatFrame frame, in AoeTargetingContext targets,
        in AoeTargetCandidate candidate, Vector3 position, ActionCatalogKey key, in SimulatedActionSpec action)
    {
        var damage = new AoeTargetDamage(action.Potency, action.Potency * action.AoeSecondaryPotencyMultiplier);
        if (action.AoeLineHalfWidthYalms > 0)
        {
            if (frame.Player.PositionYalms is not { } origin)
                return default;
            var direction = position - origin;
            var facing = direction.X != 0 || direction.Z != 0
                ? MathF.Atan2(direction.X, direction.Z)
                : frame.Player.FacingRadians ?? float.NaN;
            return AoeTargetingQuery.Score(frame, targets, candidate, key,
                new AoeRect(origin, facing, action.AoeRadiusYalms, action.AoeLineHalfWidthYalms), damage);
        }

        if (action.AoeConeHalfAngleRadians > 0)
        {
            if (frame.Player.PositionYalms is not { } origin)
                return default;
            var direction = position - origin;
            var facing = direction.X != 0 || direction.Z != 0
                ? MathF.Atan2(direction.X, direction.Z)
                : frame.Player.FacingRadians ?? float.NaN;
            return AoeTargetingQuery.Score(frame, targets, candidate, key,
                new AoeCone(origin, facing, action.AoeRadiusYalms, action.AoeConeHalfAngleRadians), damage);
        }

        var center = action.AoeFromSelf ? (frame.Player.PositionYalms ?? position) : position;
        return AoeTargetingQuery.Score(frame, targets, candidate, key, new AoeCircle(center, action.AoeRadiusYalms), damage);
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
        && TargetQuery.CanReach(frame, key, in candidate, AttackRange);
}

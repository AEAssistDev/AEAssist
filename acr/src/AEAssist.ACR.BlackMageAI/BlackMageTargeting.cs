using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.JobPack;
using AEAssist4.JobPack.BlackMage;
using static AEAssist4.JobPack.BlackMage.BlackMageJobFacts;

namespace AEAssist.ACR.BlackMageAI;

/// <summary>为即将提交的范围魔法挑选期望总威力最高的主目标。</summary>
internal sealed class BlackMageTargeting(BlackMagePolicy policy)
{
    private const int PreferGcdWithinMs = 700;

    public AoeTargetingDecision Select(ICombatFrame frame, ICallbackContext context, AoeTargetingContext targets)
    {
        if (frame.AoeDisabled || frame.Encounter.InCombat != true || targets.Enemies.Length < 2
            || TargetSelection.PhaseOf(frame) == TargetSelectionPhase.Countdown
            || !BlackMagePolicy.TryState(frame, out var level, out _))
            return default;

        var actions = BlackMageActionTable.ForLevel(level);
        if (frame.ExecutionWindow.GcdRemainingMs > PreferGcdWithinMs
            && BestTarget(frame, targets, actions, weave: true) is { IsValid: true } ogcd)
            return ogcd;

        return BestTarget(frame, targets, actions, weave: false);
    }

    private AoeTargetingDecision BestTarget(ICombatFrame frame, in AoeTargetingContext targets,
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

            var intent = weave
                ? policy.PickOgcd(frame, candidate.Entity, hits)
                : policy.PickGcd(frame, candidate.Entity, hits, forecast: true);
            if (intent.Outcome != ResolverOutcome.Execute
                || FrameQuery.Action(frame, intent.Intent.ActionKey)?.ResolvedId is not { } id
                || !TryFindAreaAction(actions, id, out var action))
                continue;

            var damage = new AoeTargetDamage(action.Potency, action.Potency * action.AoeSecondaryPotencyMultiplier);
            var decision = AoeTargetingQuery.Score(frame, targets, candidate, intent.Intent.ActionKey,
                new AoeCircle(position, action.AoeRadiusYalms), damage);
            if (!AoeTargetingQuery.IsBetter(decision, candidate, best, priority, targets.CurrentTargetObjectId)
                || !CanAim(frame, candidate.Entity, intent.Intent.ActionKey))
                continue;
            best = decision;
            priority = candidate.PriorityScore;
        }
        return best;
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

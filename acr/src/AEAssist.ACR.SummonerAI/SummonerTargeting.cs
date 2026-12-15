using System.Numerics;
using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Jobs;
using AEAssist4.Jobs.Summoner;
using static AEAssist4.Jobs.Summoner.SummonerActions;
using static AEAssist4.Jobs.Summoner.SummonerJobFacts;

namespace AEAssist.ACR.SummonerAI;

/// <summary>为即将提交的范围魔法或能力技挑选预期总威力最高的施法目标。</summary>
internal sealed class SummonerTargeting(SummonerPolicy policy)
{
    private const int PreferGcdWithinMs = 700;

    public AoeTargetingDecision Select(ICombatFrame frame, ICallbackContext context, AoeTargetingContext targets)
    {
        if (frame.AoeDisabled || frame.Encounter.InCombat != true || targets.Enemies.Length < 2
            || TargetSelection.PhaseOf(frame) == TargetSelectionPhase.Countdown
            || !SummonerPolicy.TryState(frame, out var level, out _))
            return default;

        var actions = SummonerActionTable.ForLevel(level);
        if (frame.ExecutionWindow.GcdRemainingMs > PreferGcdWithinMs
            && HasReadyAreaOgcd(frame)
            && BestTarget(frame, context, targets, actions, weave: true) is { IsValid: true } ogcd)
            return ogcd;

        return BestTarget(frame, context, targets, actions, weave: false);
    }

    private static bool HasReadyAreaOgcd(ICombatFrame frame) =>
        SummonerPolicy.Ready(frame, EnkindleSolarBahamut)
        || SummonerPolicy.Ready(frame, EnkindleBahamut)
        || SummonerPolicy.Ready(frame, EnkindlePhoenix)
        || SummonerPolicy.Ready(frame, Sunflare)
        || SummonerPolicy.Ready(frame, Deathflare)
        || SummonerPolicy.Ready(frame, SearingFlash)
        || SummonerPolicy.Ready(frame, MountainBuster)
        || SummonerPolicy.Ready(frame, EnergySiphon)
        || SummonerPolicy.Ready(frame, Painflare);

    private AoeTargetingDecision BestTarget(ICombatFrame frame, ICallbackContext context, in AoeTargetingContext targets,
        IReadOnlyList<SimulatedActionSpec> actions, bool weave)
    {
        var best = default(AoeTargetingDecision);
        var priority = double.NegativeInfinity;
        foreach (ref readonly var candidate in targets.Candidates.Span)
        {
            if (candidate.Entity.PositionYalms is not { } position)
                continue;

            var hits5 = 0;
            var hits8 = 0;
            var circle5 = new AoeCircle(position, SplashRadius);
            var circle8 = new AoeCircle(position, UmbralFlareRadius);
            foreach (ref readonly var enemy in targets.Enemies.Span)
            {
                if (circle5.Contains(enemy))
                    hits5++;
                if (circle8.Contains(enemy))
                    hits8++;
            }

            if (hits5 < 2 && hits8 < 2)
                continue;

            var intent = weave
                ? policy.PickOgcd(frame, candidate.Entity, hits5, hits8, context: context)
                : policy.PickGcd(frame, candidate.Entity, hits5, hits8, forecast: true, context: context);
            if (intent.Outcome != ResolverOutcome.Execute
                || FrameQuery.Action(frame, intent.Intent.ActionKey)?.ResolvedId is not { } id
                || !TryFindAreaAction(actions, id, out var action))
                continue;

            var damage = new AoeTargetDamage(action.Potency, action.Potency * action.AoeSecondaryPotencyMultiplier);
            var decision = AoeTargetingQuery.Score(frame, targets, candidate, intent.Intent.ActionKey,
                new AoeCircle(position, action.AoeRadiusYalms), damage);
            if (!AoeTargetingQuery.IsBetter(decision, candidate, best, priority, targets.CurrentTargetObjectId)
                || !CanAim(frame, candidate.Entity, intent.Intent.ActionKey, action.RangeYalms))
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

    internal static bool CanAim(ICombatFrame frame, in EntitySnapshot candidate, ActionCatalogKey key, float maxRange = AttackRange) =>
        TargetSelection.Admit(frame, candidate.ObjectId) == TargetAdmission.Admitted
        && TargetQuery.CanReach(frame, key, candidate, maxRange);
}

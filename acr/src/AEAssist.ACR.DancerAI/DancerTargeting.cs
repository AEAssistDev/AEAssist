using System.Numerics;
using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Jobs;
using AEAssist4.Jobs.Dancer;
using static AEAssist4.Jobs.Dancer.DancerActions;
using static AEAssist4.Jobs.Dancer.DancerJobFacts;

namespace AEAssist.ACR.DancerAI;

/// <summary>为即将提交的范围战技或扇舞挑选预期总威力最高的主目标。</summary>
internal sealed class DancerTargeting(DancerPolicy policy)
{
    private const int PreferGcdWithinMs = 700;

    public AoeTargetingDecision Select(ICombatFrame frame, ICallbackContext context, AoeTargetingContext targets)
    {
        if (!AoeTargetingHelper.CanEvaluateAoe(frame, in targets)
            || !DancerPolicy.TryState(frame, out var level, out _))
        {
            return default;
        }

        var autoPartner = SettingQuery.ReadBoolOrDefault(context, DancerSettings.AutoPartner, true);
        var autoImprovisation = SettingQuery.ReadBoolOrDefault(context, DancerSettings.AutoImprovisation, true);
        var saveBurst = SettingQuery.ReadBoolOrDefault(context, DancerSettings.DungeonSaveBurst, true);
        var actions = DancerActionTable.ForLevel(level);
        if (frame.ExecutionWindow.GcdRemainingMs > PreferGcdWithinMs
            && HasReadyHostileAreaOgcd(frame)
            && BestTarget(frame, targets, actions, weave: true, autoPartner, autoImprovisation, saveBurst) is { IsValid: true } ogcd)
        {
            return ogcd;
        }

        return BestTarget(frame, targets, actions, weave: false, autoPartner, autoImprovisation, saveBurst);
    }

    private static bool HasReadyHostileAreaOgcd(ICombatFrame frame) =>
        DancerPolicy.Ready(frame, FanDanceIII) || DancerPolicy.Ready(frame, FanDanceIV);

    private AoeTargetingDecision BestTarget(ICombatFrame frame, in AoeTargetingContext targets,
        IReadOnlyList<SimulatedActionSpec> actions, bool weave, bool autoPartner, bool autoImprovisation, bool saveBurst)
    {
        var best = default(AoeTargetingDecision);
        var priority = double.NegativeInfinity;
        var hasOrigin = frame.Player.PositionYalms is not null;
        var origin = frame.Player.PositionYalms ?? Vector3.Zero;
        var checkFanDanceIV = weave && hasOrigin && DancerPolicy.Ready(frame, FanDanceIV);
        var checkStarfall = !weave && hasOrigin && DancerPolicy.Ready(frame, StarfallDance, forecast: true);
        foreach (ref readonly var candidate in targets.Candidates.Span)
        {
            if (candidate.Entity.PositionYalms is not { } position)
                continue;

            var hits = AoeTargetingHelper.CountCircleHits(position, SaberSplashRadius, targets.Enemies.Span);
            if (hits < 2 && (checkFanDanceIV || checkStarfall))
            {
                var facing = AoeTargetingHelper.FacingTowards(origin, position, frame.Player.FacingRadians);
                if (checkFanDanceIV)
                {
                    hits = AoeTargetingHelper.CountConeHits(
                        origin, facing, FanDanceIVRange, FanDanceIVHalfAngleRadians, targets.Enemies.Span);
                }
                else if (checkStarfall)
                {
                    hits = AoeTargetingHelper.CountRectHits(
                        origin, facing, StarfallLineLength, StarfallLineHalfWidth, targets.Enemies.Span);
                }
            }

            if (hits < 2)
                continue;

            var intent = weave
                ? policy.PickOgcd(frame, candidate.Entity, autoPartner, autoImprovisation, autoInterrupt: false, saveBurst: saveBurst)
                : policy.PickGcd(frame, candidate.Entity, forecast: true, saveBurst: saveBurst);
            if (intent.Outcome != ResolverOutcome.Execute
                || FrameQuery.Action(frame, intent.Intent.ActionKey)?.ResolvedId is not { } id
                || !AoeTargetingHelper.TryFindAreaAction(actions, id, out var action, requireHostileOrigin: true))
            {
                continue;
            }

            var decision = AoeTargetingHelper.ScoreAreaSpec(
                frame, targets, candidate, position, intent.Intent.ActionKey, action);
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

    internal static bool CanAim(ICombatFrame frame, in EntitySnapshot candidate, ActionCatalogKey key)
    {
        var maxRange = key == FanDanceIV.Key ? FanDanceIVRange : AttackRange;
        return AoeTargetingHelper.CanAim(frame, in candidate, key, maxRange);
    }
}

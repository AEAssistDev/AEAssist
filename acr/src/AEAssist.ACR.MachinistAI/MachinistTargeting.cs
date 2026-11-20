using AEAssist4.CombatRoutine.JobFacts;
using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist.ACR.MachinistAI;

// 用同一份 GCD 策略只读预估各候选目标的群攻收益；评估期间不推进执行记忆。
internal sealed class MachinistTargeting(MachinistPolicy policy)
{
    public AoeTargetingDecision Select(ICombatFrame frame, ICallbackContext context, AoeTargetingContext targets)
    {
        if (!context.ReadBool(MachinistSettings.Aoe) || !MachinistPolicy.TryReadLevel(frame, out var level))
            return default;

        var best = default(AoeTargetingDecision);
        var bestPriority = double.NegativeInfinity;
        var enemies = targets.Enemies.Span;
        foreach (ref readonly var candidate in targets.Candidates.Span)
        {
            var target = candidate.Entity;
            if (!MachinistAoe.TryAim(frame.Player, target, out var cone))
                continue;

            var coverage = MachinistPolicy.MeasureCone(frame, target, enemies, cone);
            if (policy.PreviewGcd(frame, target, level, coverage, enemies) is not { } nextGcd
                || FrameQuery.Action(frame, nextGcd.Key)?.ResolvedId is not { } action)
                continue;
            var decision = Score(frame, targets, candidate, action, nextGcd.Key, level, cone, coverage);
            if (!AoeTargetingQuery.IsBetter(decision, candidate, best, bestPriority, targets.CurrentTargetObjectId))
                continue;
            best = decision;
            bestPriority = candidate.PriorityScore;
        }
        return best;
    }

    private static AoeTargetingDecision Score(ICombatFrame frame, in AoeTargetingContext targets,
        in AoeTargetCandidate candidate, uint action, ActionCatalogKey key, byte level,
        in AoeCone cone, in MachinistConeCoverage coverage)
    {
        switch (action)
        {
            case MachinistJobFacts.SpreadShot:
                return ScoreCone(targets, candidate, key, cone, coverage, MachinistJobFacts.SpreadPotency);
            case MachinistJobFacts.Scattergun:
                return ScoreCone(targets, candidate, key, cone, coverage, MachinistJobFacts.ScattergunPotency);
            case MachinistJobFacts.AutoCrossbow:
                return ScoreCone(targets, candidate, key, cone, coverage, MachinistAoe.CrossbowPotency(level));
            case MachinistJobFacts.Bioblaster:
                var dotPotency = coverage.MissingDotMs / 3_000d * MachinistJobFacts.BioblasterDotPotency;
                return ScoreCone(targets, candidate, key, cone, coverage, MachinistJobFacts.BioblasterPotency, dotPotency);
            case MachinistJobFacts.ChainSaw:
                return AoeTargetingQuery.Score(frame, targets, candidate, key,
                    new AoeRect(cone.Origin, cone.FacingRadians, MachinistJobFacts.WeaponRangeYalms, MachinistJobFacts.ChainSawHalfWidthYalms),
                    new(MachinistJobFacts.ToolPotency, MachinistJobFacts.ToolPotency * MachinistJobFacts.ToolSplashMultiplier));
            case MachinistJobFacts.Excavator:
            case MachinistJobFacts.FullMetalField:
                if (candidate.Entity.PositionYalms is not { } position)
                    return default;
                var primary = action == MachinistJobFacts.FullMetalField ? MachinistJobFacts.FullMetalPotency : MachinistJobFacts.ToolPotency;
                return AoeTargetingQuery.Score(frame, targets, candidate, key,
                    new AoeCircle(position, MachinistJobFacts.AbilityAoeRadiusYalms),
                    new(primary, primary * MachinistJobFacts.ToolSplashMultiplier));
            default:
                return default;
        }
    }

    private static AoeTargetingDecision ScoreCone(in AoeTargetingContext targets, in AoeTargetCandidate candidate,
        ActionCatalogKey key, in AoeCone cone, in MachinistConeCoverage coverage, int potency, double dotPotency = 0)
    {
        if (!coverage.IncludesTarget)
            return default;
        foreach (ref readonly var excluded in targets.ExcludedEnemies.Span)
            if (cone.Contains(excluded))
                return default;
        return new(candidate.Entity.ObjectId, key, coverage.Hits * potency + dotPotency, coverage.Hits);
    }
}

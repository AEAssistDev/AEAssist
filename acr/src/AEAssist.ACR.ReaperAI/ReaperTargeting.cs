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
        if (frame.AoeDisabled || frame.Encounter.InCombat != true || targets.Enemies.Length < 2
            || TargetSelection.PhaseOf(frame) == TargetSelectionPhase.Countdown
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
                || !TryFindHostileAreaAction(actions, id, out var action))
            {
                continue;
            }

            var decision = Score(frame, targets, candidate, position, intent.Intent.ActionKey, action);
            if (!AoeTargetingQuery.IsBetter(decision, candidate, best, priority, targets.CurrentTargetObjectId)
                || !CanAim(frame, candidate.Entity, intent.Intent.ActionKey, action.RangeYalms))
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
        var facing = 0f;
        if (hasOrigin)
        {
            var direction = position - orig;
            facing = direction.X != 0 || direction.Z != 0
                ? MathF.Atan2(direction.X, direction.Z)
                : fallbackFacing ?? float.NaN;
        }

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

    private static AoeTargetingDecision Score(ICombatFrame frame, in AoeTargetingContext targets,
        in AoeTargetCandidate candidate, Vector3 position, ActionCatalogKey key, in SimulatedActionSpec action)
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

    private static bool TryFindHostileAreaAction(IReadOnlyList<SimulatedActionSpec> actions, uint id, out SimulatedActionSpec match)
    {
        for (var index = 0; index < actions.Count; index++)
        {
            var action = actions[index];
            if (action.ActionId == id && action.Potency > 0 && action.AoeRadiusYalms > 0 && !action.AoeFromSelf)
            {
                match = action;
                return true;
            }
        }

        match = default;
        return false;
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

    internal static bool CanAim(ICombatFrame frame, in EntitySnapshot candidate, ActionCatalogKey key, float maxRange = RangedRange) =>
        TargetSelection.Admit(frame, candidate.ObjectId) == TargetAdmission.Admitted
        && TargetQuery.CanReach(frame, key, candidate, maxRange);
}

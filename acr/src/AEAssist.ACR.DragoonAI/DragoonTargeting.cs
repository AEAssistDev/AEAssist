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
        if (frame.AoeDisabled || frame.Encounter.InCombat != true || targets.Enemies.Length < 2
            || TargetSelection.PhaseOf(frame) == TargetSelectionPhase.Countdown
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

            var lineHits = CountLineHits(origin, position, frame.Player.FacingRadians, enemies, DoomSpikeLineLength);
            if (lineHits < 2
                && (!weave || (CountLineHits(origin, position, frame.Player.FacingRadians, enemies, DragonLineLength) < 2
                    && CountCircleHits(position, enemies, DiveAoeRadius) < 2)))
            {
                continue;
            }

            var intent = weave
                ? policy.PickOgcd(frame, context: context, aimedAt: candidate.Entity, lineHits: lineHits)
                : policy.PickGcd(frame, context: context, aimedAt: candidate.Entity, lineHits: lineHits, forecast: true);

            if (intent.Outcome != ResolverOutcome.Execute
                || FrameQuery.Action(frame, intent.Intent.ActionKey)?.ResolvedId is not { } id
                || !TryFindAreaAction(actions, id, out var action))
                continue;

            var decision = Score(frame, targets, candidate, origin, position, intent.Intent.ActionKey, action);
            if (!AoeTargetingQuery.IsBetter(decision, candidate, best, priority, targets.CurrentTargetObjectId)
                || !CanAim(frame, candidate.Entity, intent.Intent.ActionKey, action.RangeYalms))
                continue;

            best = decision;
            priority = candidate.PriorityScore;
        }

        return best;
    }

    internal static int CountLineHits(Vector3 origin, Vector3 targetPosition, float? playerFacing,
        ReadOnlySpan<EntitySnapshot> enemies, float length)
    {
        var facing = FacingTowards(origin, targetPosition, playerFacing);
        if (float.IsNaN(facing))
            return 0;

        var line = new AoeRect(origin, facing, length, LineHalfWidth);
        var hits = 0;
        foreach (ref readonly var enemy in enemies)
        {
            if (TargetQuery.CanBeHitByAoe(enemy) && line.Contains(enemy))
                hits++;
        }

        return hits;
    }

    private static int CountCircleHits(Vector3 center, ReadOnlySpan<EntitySnapshot> enemies, float radius)
    {
        var circle = new AoeCircle(center, radius);
        var hits = 0;
        foreach (ref readonly var enemy in enemies)
        {
            if (TargetQuery.CanBeHitByAoe(enemy) && circle.Contains(enemy))
                hits++;
        }

        return hits;
    }

    private static AoeTargetingDecision Score(ICombatFrame frame, in AoeTargetingContext targets,
        in AoeTargetCandidate candidate, Vector3 origin, Vector3 position,
        ActionCatalogKey key, in SimulatedActionSpec action)
    {
        var damage = new AoeTargetDamage(action.Potency, action.Potency * action.AoeSecondaryPotencyMultiplier);
        if (action.AoeLineHalfWidthYalms <= 0)
            return AoeTargetingQuery.Score(frame, targets, candidate, key, new AoeCircle(position, action.AoeRadiusYalms), damage);

        var facing = FacingTowards(origin, position, frame.Player.FacingRadians);
        var line = new AoeRect(origin, facing, action.AoeRadiusYalms, action.AoeLineHalfWidthYalms);
        return AoeTargetingQuery.Score(frame, targets, candidate, key, line, damage);
    }

    private static float FacingTowards(Vector3 origin, Vector3 targetPosition, float? fallbackFacing)
    {
        var direction = targetPosition - origin;
        return direction.X != 0 || direction.Z != 0
            ? MathF.Atan2(direction.X, direction.Z)
            : fallbackFacing ?? float.NaN;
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

    internal static bool CanAim(ICombatFrame frame, in EntitySnapshot candidate, ActionCatalogKey key, float maxRange) =>
        TargetSelection.Admit(frame, candidate.ObjectId) == TargetAdmission.Admitted
        && TargetQuery.CanReach(frame, key, candidate, maxRange);
}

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
        if (frame.AoeDisabled || frame.Encounter.InCombat != true || targets.Enemies.Length < 2
            || TargetSelection.PhaseOf(frame) == TargetSelectionPhase.Countdown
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

            var circle = new AoeCircle(position, SaberSplashRadius);
            var hits = 0;
            foreach (ref readonly var enemy in targets.Enemies.Span)
            {
                if (circle.Contains(enemy))
                    hits++;
            }

            if (hits < 2 && (checkFanDanceIV || checkStarfall))
            {
                var dir = position - origin;
                var facing = dir.X != 0 || dir.Z != 0
                    ? MathF.Atan2(dir.X, dir.Z)
                    : frame.Player.FacingRadians ?? float.NaN;
                if (checkFanDanceIV)
                {
                    var cone = new AoeCone(origin, facing, FanDanceIVRange, FanDanceIVHalfAngleRadians);
                    hits = 0;
                    foreach (ref readonly var enemy in targets.Enemies.Span)
                    {
                        if (cone.Contains(enemy))
                            hits++;
                    }
                }
                else if (checkStarfall)
                {
                    var line = new AoeRect(origin, facing, StarfallLineLength, StarfallLineHalfWidth);
                    hits = 0;
                    foreach (ref readonly var enemy in targets.Enemies.Span)
                    {
                        if (line.Contains(enemy))
                            hits++;
                    }
                }
            }

            if (hits < 2)
                continue;

            var intent = weave
                ? policy.PickOgcd(frame, candidate.Entity, autoPartner, autoImprovisation, autoInterrupt: false, saveBurst: saveBurst)
                : policy.PickGcd(frame, candidate.Entity, forecast: true, saveBurst: saveBurst);
            if (intent.Outcome != ResolverOutcome.Execute
                || FrameQuery.Action(frame, intent.Intent.ActionKey)?.ResolvedId is not { } id
                || !TryFindHostileAreaAction(actions, id, out var action))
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

    internal static bool CanAim(ICombatFrame frame, in EntitySnapshot candidate, ActionCatalogKey key)
    {
        var maxRange = key == FanDanceIV.Key ? FanDanceIVRange : AttackRange;
        return TargetSelection.Admit(frame, candidate.ObjectId) == TargetAdmission.Admitted
            && TargetQuery.CanReach(frame, key, candidate, maxRange);
    }
}

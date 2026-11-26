using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.JobPack;
using AEAssist4.JobPack.WhiteMage;
using static AEAssist.ACR.WhiteMageAI.WhiteMagePolicy;
using static AEAssist4.JobPack.WhiteMage.WhiteMageActions;
using static AEAssist4.JobPack.WhiteMage.WhiteMageJobFacts;

namespace AEAssist.ACR.WhiteMageAI;

/// <summary>以技能表威力和实际覆盖比较伤害 GCD；爆发和 DoT 时机使用固定基线。</summary>
internal static class WhiteMageDamage
{
    private const long DotRefreshMs = 2400;
    private const long DotMovementRefreshMs = 7500;
    private const long OpenerPresenceMs = 5000;

    public static ResolverResult Gcd(ICombatFrame frame, byte level, WhiteMageGauge? gauge)
    {
        var self = frame.Player.ObjectId;
        var hasTarget = AttackTarget(frame, out var target);
        var filler = WhiteMageActionTable.Resolve(Filler, level);
        var holy = CanCast(frame, Holy) ? WhiteMageActionTable.Resolve(Holy, level) : null;
        var holyHits = holy is { } area ? CountHits(frame, frame.Player.PositionYalms, area.AoeRadiusYalms) : 0;
        var holyPotency = holy?.Potency * holyHits ?? 0;
        var canHoly = holyHits >= 2 && holyPotency >= (filler?.Potency ?? 0);

        if (hasTarget)
        {
            var dot = WhiteMageActionTable.Resolve(Dot, level);
            var dotRemaining = dot?.AppliedStatuses is { Count: > 0 } statuses
                ? FrameQuery.OwnedStatusRemaining(frame, target.ObjectId, statuses[0].StatusId) ?? 0 : 0;
            var bloodFull = gauge is { BloodLily: >= LilyCap };
            var sacred = FrameQuery.Status(frame, self, SacredSightStatus);
            var glare = sacred is { Stacks: not 0 } && CanCast(frame, GlareIV)
                ? WhiteMageActionTable.Resolve(GlareIV, level) : null;
            var misery = bloodFull && CanCast(frame, Misery) ? WhiteMageActionTable.Resolve(Misery, level) : null;
            var gcdMs = frame.ExecutionWindow.GcdDurationMs is > 0 and { } duration ? duration : 2500;
            var glareExpiring = glare.HasValue && sacred is { RemainingMs: { } remaining }
                && remaining <= gcdMs * Math.Max(1, (int)(sacred.Value.Stacks ?? 1));
            if (glareExpiring)
                return IntentBuild.Gcd(GlareIV.Key, ActionTarget.ForObjectId(target.ObjectId));

            var glareValue = ExpectedHitPotency(frame, target, glare);
            var miseryValue = ExpectedHitPotency(frame, target, misery);
            if (miseryValue >= Math.Max(glareValue, holyPotency) && miseryValue > 0)
                return IntentBuild.Gcd(Misery.Key, ActionTarget.ForObjectId(target.ObjectId));
            if (glareValue >= holyPotency && glareValue > 0)
                return IntentBuild.Gcd(GlareIV.Key, ActionTarget.ForObjectId(target.ObjectId));

            var maintainDot = (target.IsBoss == true || target.IsDummy == true || !canHoly) && dot.HasValue;
            if (maintainDot && dotRemaining <= DotRefreshMs && CanCast(frame, Dot))
                return IntentBuild.Gcd(Dot.Key, ActionTarget.ForObjectId(target.ObjectId));
            // 百合已满或移动会丢一拍时，消耗一层给血百合蓄能。
            if (level >= BloodLilyLevel && !bloodFull && gauge is { Lily: > 0 } lilies
                && ((!frame.AoeDisabled && lilies.Lily == LilyCap && ShouldSpendCappedLily(frame, target, level, holyPotency, canHoly))
                    || (frame.Player.IsMoving == true && !canHoly && !CanCast(frame, Filler))))
            {
                if (CanCast(frame, Rapture))
                    return IntentBuild.Gcd(Rapture.Key, ActionTarget.Self);
                if (CanCast(frame, Solace))
                    return IntentBuild.Gcd(Solace.Key, ActionTarget.Self);
            }

            if (canHoly)
                return IntentBuild.Gcd(Holy.Key, ActionTarget.Self);
            if (CanCast(frame, Filler))
                return IntentBuild.Gcd(Filler.Key, ActionTarget.ForObjectId(target.ObjectId));
            if (frame.Player.IsMoving == true && dotRemaining <= DotMovementRefreshMs && CanCast(frame, Dot))
                return IntentBuild.Gcd(Dot.Key, ActionTarget.ForObjectId(target.ObjectId));
        }

        return canHoly ? IntentBuild.Gcd(Holy.Key, ActionTarget.Self) : ResolverResult.NoDecision;
    }

    public static ResolverResult Ogcd(ICombatFrame frame, byte level)
    {
        if (!frame.BurstDisabled && AttackTarget(frame, out var target) && Ready(frame, Presence)
            && !HasStatus(frame, frame.Player.ObjectId, SacredSightStatus)
            && (level < SacredSightLevel || target is not ({ IsBoss: true } or { IsDummy: true })
                || frame.Encounter.CombatElapsedMs is not (>= 0 and < OpenerPresenceMs)))
            return IntentBuild.Ogcd(Presence.Key, target: ActionTarget.Self);

        if (Ready(frame, Assize) && CountHits(frame, frame.Player.PositionYalms, AssizeRadius) > 0)
            return IntentBuild.Ogcd(Assize.Key, target: ActionTarget.Self);
        return ResolverResult.NoDecision;
    }

    private static bool AttackTarget(ICombatFrame frame, out EntitySnapshot target) =>
        FrameQuery.TryCurrentEntity(frame, out target) && target.IsHostile == true
        && TargetSelection.Admit(frame, target.ObjectId) == TargetAdmission.Admitted
        && FrameQuery.HitboxDistanceYalms(frame.Player, target) is not > AttackRange;

    // AoE可用时，比较三次百合加一次苦难这一整组，避免为防溢出牺牲更高的AoE收益。
    private static bool ShouldSpendCappedLily(ICombatFrame frame, in EntitySnapshot target, byte level, float holyPotency, bool canHoly) =>
        !canHoly || ExpectedHitPotency(frame, target, WhiteMageActionTable.Resolve(Misery, level)) >= (LilyCap + 1) * holyPotency;

    private static float ExpectedHitPotency(ICombatFrame frame, in EntitySnapshot target, SimulatedActionSpec? spec) =>
        spec is { } action
            ? action.Potency * (1 + Math.Max(0, CountHits(frame, target.PositionYalms, action.AoeRadiusYalms) - 1)
                * action.AoeSecondaryPotencyMultiplier)
            : 0;

    private static int CountHits(ICombatFrame frame, Vector3? origin, float radius)
    {
        if (origin is not { } position)
            return 0;
        var circle = new AoeCircle(position, radius);
        var count = 0;
        foreach (ref readonly var entity in frame.Entities.Span)
            if (entity.IsHostile == true && circle.Contains(entity)
                && TargetSelection.Admit(frame, entity.ObjectId) == TargetAdmission.Admitted)
                count++;
        return count;
    }
}

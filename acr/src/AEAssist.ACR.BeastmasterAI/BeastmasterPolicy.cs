using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Jobs.Beastmaster;
using static AEAssist4.Jobs.Beastmaster.BeastmasterActions;
using static AEAssist4.Jobs.Beastmaster.BeastmasterJobFacts;

namespace AEAssist.ACR.BeastmasterAI;

/// <summary>驯兽师 Lv 1–50 纯优先级循环：魔兽召唤、1-2-3 蓄力连击、兽心技属性协作循环与 TP/魔兽 TP 调度。</summary>
internal static class BeastmasterPolicy
{
    private const long PrePullBattlehornLeadMs = 3_000;
    private const long ProcMarginMs = 250;

    public static ResolverResult Pull(ICombatFrame frame, IResolverContext context)
    {
        if (!TryLevel(frame, out _))
            return ResolverResult.NoDecision;

        if (frame.ExecutionWindow.PrePullOpenMs is > 0 and <= PrePullBattlehornLeadMs
            && context.ReadBool(BeastmasterSettings.AutoSummonBattlehorn)
            && frame.JobGauge?.Beastmaster is { ActiveBattlehorn: 0 }
            && Ready(frame, Battlehorn1))
        {
            return ResolverResult.Execute(
                IntentBuild.Ogcd(Battlehorn1.Key, target: ActionTarget.Self, prePull: true).Intent with { AllowIdleOgcd = true });
        }

        return ResolverResult.NoDecision;
    }

    public static ResolverResult Always(ICombatFrame frame, IResolverContext context)
    {
        if (!TryLevel(frame, out _) || frame.Encounter.InCombat != true)
            return ResolverResult.NoDecision;

        if (context.ReadBool(BeastmasterSettings.AutoSummonBattlehorn)
            && frame.JobGauge?.Beastmaster is { ActiveBattlehorn: 0 }
            && Ready(frame, Battlehorn1))
        {
            return ResolverResult.Execute(
                IntentBuild.Ogcd(Battlehorn1.Key, target: ActionTarget.Self).Intent with { AllowIdleOgcd = true });
        }

        return ResolverResult.NoDecision;
    }

    public static ResolverResult Gcd(ICombatFrame frame, IResolverContext context, BeastmasterDefense defense, AcrTimelineView? timeline = null)
    {
        if (!TryLevel(frame, out var level))
            return ResolverResult.NoDecision;

        if (level >= BeastTechLevel && defense.ShouldUseBeastTech(frame) && Ready(frame, BeastTech))
            return IntentBuild.Gcd(BeastTech.Key, ActionTarget.Self);

        var target = AttackTarget(frame);
        var distance = target is { } enemy ? FrameQuery.HitboxDistanceYalms(frame.Player, enemy) : null;
        var withinMeleeRange = distance is <= MeleeRange;
        var hostile = target is { } selected ? ActionTarget.ForObjectId(selected.ObjectId) : default;

        if (context.ReadBool(BeastmasterSettings.AutoCapture)
            && target is { IsBoss: not true, IsDummy: not true }
            && FrameQuery.HpPercent(target.Value) is <= 30
            && FrameQuery.Status(frame, target.Value.ObjectId, CapturableDebuffStatus) is null
            && ReadyOnTarget(frame, Capture, target, distance is <= CaptureRange))
        {
            return IntentBuild.Gcd(Capture.Key, hostile);
        }

        if (context.ReadBool(BeastmasterSettings.AutoBeastTech)
            && BeastmasterDefense.HasAnyBorrowedInstinct(frame)
            && Ready(frame, BeastTech))
        {
            return IntentBuild.Gcd(BeastTech.Key, ActionTarget.Self);
        }

        var gauge = frame.JobGauge?.Beastmaster;
        if (gauge is { TpGauge: >= TpCost }
            && PickInstinctualAxe(frame, level, gauge.Value.CurrentAffinity, target, withinMeleeRange) is { } axe)
        {
            return IntentBuild.Gcd(axe.Key, hostile);
        }

        var combo = frame.Player.Combo is { RemainingMs: > 0 } active ? active.LastActionId : 0;
        if (combo == Bite.CanonicalId && ReadyOnTarget(frame, ShieldSplitter, target, withinMeleeRange))
            return IntentBuild.Gcd(ShieldSplitter.Key, hostile);

        if (combo == Smash.CanonicalId && ReadyOnTarget(frame, Bite, target, withinMeleeRange))
            return IntentBuild.Gcd(Bite.Key, hostile);

        return ReadyOnTarget(frame, Smash, target, withinMeleeRange)
            ? IntentBuild.Gcd(Smash.Key, hostile)
            : ResolverResult.NoDecision;
    }

    public static ResolverResult Ogcd(ICombatFrame frame, IResolverContext context, AcrTimelineView? timeline = null)
    {
        if (!TryLevel(frame, out var level) || frame.Encounter.InCombat != true)
            return ResolverResult.NoDecision;

        if (BeastmasterDefense.Personal(frame) is { } defense)
            return defense;

        var target = AttackTarget(frame);
        var distance = target is { } enemy ? FrameQuery.HitboxDistanceYalms(frame.Player, enemy) : null;
        var melee = CanReach(frame, Smash, target, distance is <= MeleeRange);
        var hostile = target is { } selected ? ActionTarget.ForObjectId(selected.ObjectId) : default;
        var hits = NearbyTargets(frame);
        var gcdMs = GcdDuration(frame);
        var timelineNowMs = TimelineNowMs(frame);
        var fightRemainingMs = timeline?.FightRemainingMs(timelineNowMs) ?? long.MaxValue;
        var dumpBeforeFightEnd = fightRemainingMs <= 3 * gcdMs;

        var gauge = frame.JobGauge?.Beastmaster;
        var hasFamiliar = gauge is { ActiveBattlehorn: > 0 };
        var inOwnBurst = HasActiveAffinity(frame, gauge) || FrameQuery.RecentlyUsedAction(frame, SignatureMove.Key, 15_000);
        var raid = BeastmasterPartyBurst.Read(frame, target, timeline, timelineNowMs, inOwnBurst);
        var expectedSoon = !dumpBeforeFightEnd && raid.ExpectedSoon(gcdMs);

        if (hasFamiliar
            && gauge is { PetTpGauge: >= PetTpCost }
            && ReadyOnTarget(frame, SignatureMove, target, distance is <= SignatureMoveRange))
        {
            return IntentBuild.Ogcd(SignatureMove.Key, target: hostile);
        }

        if (!frame.BurstDisabled
            && melee
            && target is ({ IsBoss: true } or { IsDummy: true })
            && (raid.RemainingMs > ProcMarginMs || BeastmasterPartyBurst.Phase(frame) is <= 22_000)
            && context.ReadBool(BeastmasterSettings.Potion)
            && FrameQuery.ActionReady(frame, Potion.Key))
        {
            return IntentBuild.Potion(Potion.Key);
        }

        if (hasFamiliar && Ready(frame, Cheering))
        {
            var natural = gauge?.NaturalInstinct ?? 0;
            var petTp = gauge?.PetTpGauge ?? 0;
            var gain = CheeringBasePetTp + natural * CheeringPerStackPetTp;
            var shouldCheer = petTp < PetTpCost && (dumpBeforeFightEnd
                ? petTp + gain >= PetTpCost
                : natural > 0 && petTp + gain <= PetTpCap);
            if (shouldCheer)
                return SelfOgcd(Cheering);
        }

        if (Ready(frame, Encouragement))
        {
            var mastered = gauge?.MasteredInstinct ?? 0;
            var tp = gauge?.TpGauge ?? 0;
            // 50 级攒三层回满，或用已有层数正好补到强化斧。终战前优先凑够一次出手。
            var gain = EncouragementBaseTp + mastered * EncouragementPerStackTp;
            var shouldEncourage = tp < TpCost && (dumpBeforeFightEnd
                ? tp + gain >= TpCost
                : mastered > 0 && (level < MaxLevel || tp + gain >= TpCap));
            if (shouldEncourage)
                return SelfOgcd(Encouragement);
        }

        if (hasFamiliar && HasStatus(frame, KinshipStatus) && Ready(frame, Release))
            return SelfOgcd(Release);

        if (hasFamiliar
            && HasStatus(frame, KinshipStatus)
            && !BeastmasterDefense.HasAnyBorrowedInstinct(frame)
            && Ready(frame, Borrow))
        {
            return SelfOgcd(Borrow);
        }

        if (ReadyOnTarget(frame, ShieldBash, target, distance is <= ShieldBashRange)
            && (distance is > MeleeRange || hits >= 2 || raid.RemainingMs > ProcMarginMs || dumpBeforeFightEnd || !expectedSoon))
        {
            return IntentBuild.Ogcd(ShieldBash.Key, target: hostile);
        }

        if (context.ReadBool(BeastmasterSettings.UseFinalSting)
            && hasFamiliar
            && fightRemainingMs <= 2 * gcdMs
            && ReadyOnTarget(frame, FinalSting, target, distance is <= FinalStingRange))
        {
            return IntentBuild.Ogcd(FinalSting.Key, target: hostile);
        }

        return ResolverResult.NoDecision;
    }

    private static ActionCatalogEntry? PickInstinctualAxe(
        ICombatFrame frame,
        byte level,
        BeastmasterAffinity gaugeAffinity,
        EntitySnapshot? target,
        bool withinMeleeRange)
    {
        var activeAffinity = ResolveAffinity(frame, gaugeAffinity);
        // 满技力时用与协作技二式相反的属性接三式，优先不附带突进的两招。
        if (level >= MaxLevel && frame.JobGauge?.Beastmaster is { TpGauge: >= TpCap })
        {
            var finishLife = HasStatus(frame, CollaborationRuinStatus) || activeAffinity == BeastmasterAffinity.Moonstalker;
            var finisher = finishLife ? SpinningAxe : GaleAxe;
            if (ReadyOnTarget(frame, finisher, target, withinMeleeRange))
                return finisher;
            var alternate = finishLife ? MountainBuster : ColdWind;
            if (ReadyOnTarget(frame, alternate, target, withinMeleeRange))
                return alternate;
        }
        var preferred = activeAffinity switch
        {
            BeastmasterAffinity.Volant => MountainBuster,
            BeastmasterAffinity.Rampant => ColdWind,
            BeastmasterAffinity.Durant => SpinningAxe,
            BeastmasterAffinity.Eldritch => GaleAxe,
            _ => level >= GaleAxeLevel ? GaleAxe : MountainBuster
        };

        if (ReadyOnTarget(frame, preferred, target, withinMeleeRange))
            return preferred;

        if (ReadyOnTarget(frame, GaleAxe, target, withinMeleeRange))
            return GaleAxe;
        if (ReadyOnTarget(frame, SpinningAxe, target, withinMeleeRange))
            return SpinningAxe;
        if (ReadyOnTarget(frame, ColdWind, target, withinMeleeRange))
            return ColdWind;
        if (ReadyOnTarget(frame, MountainBuster, target, withinMeleeRange))
            return MountainBuster;

        return null;
    }

    private static BeastmasterAffinity ResolveAffinity(ICombatFrame frame, BeastmasterAffinity gaugeAffinity)
    {
        if (HasStatus(frame, AffinityVolantStatus))
            return BeastmasterAffinity.Volant;
        if (HasStatus(frame, AffinityRampantStatus))
            return BeastmasterAffinity.Rampant;
        if (HasStatus(frame, AffinityDurantStatus))
            return BeastmasterAffinity.Durant;
        if (HasStatus(frame, AffinityEldritchStatus))
            return BeastmasterAffinity.Eldritch;
        return gaugeAffinity;
    }

    private static bool HasActiveAffinity(ICombatFrame frame, BeastmasterGauge? gauge) =>
        ResolveAffinity(frame, gauge?.CurrentAffinity ?? BeastmasterAffinity.None) != BeastmasterAffinity.None;

    private static long TimelineNowMs(ICombatFrame frame) =>
        frame.Encounter.InCombat == true && frame.Encounter.CombatElapsedMs is { } elapsed
            ? Math.Max(0L, elapsed)
            : 0L;

    private static long GcdDuration(ICombatFrame frame) =>
        frame.ExecutionWindow.GcdDurationMs is > 0 and { } ms ? ms : NormalRecastMs;

    internal static bool TryLevel(ICombatFrame frame, out byte level) =>
        RoutineGuard.TryActiveLevel(frame, JobId.Beastmaster, MinLevel, MaxLevel, out level);

    internal static bool Ready(ICombatFrame frame, in ActionCatalogEntry action) =>
        ActionReadyQuery.TryReadyResolved(FrameQuery.Action(frame, action.Key), action, frame.AoeDisabled, out var id)
        && Accepts(action, id);

    private static bool ReadyOnTarget(ICombatFrame frame, in ActionCatalogEntry action, EntitySnapshot? target, bool withinRange) =>
        Ready(frame, action) && CanReach(frame, action, target, withinRange);

    private static bool CanReach(ICombatFrame frame, in ActionCatalogEntry action, EntitySnapshot? target, bool withinRange) =>
        target is { } enemy
        && (enemy.IsHostile == true || FrameQuery.Action(frame, action.Key)?.NativeAcceptedTargetObjectId == enemy.ObjectId)
        && (withinRange || frame.IsActionTargetReachable(action.Key, enemy.ObjectId) == true);

    internal static ResolverResult SelfOgcd(in ActionCatalogEntry action) =>
        IntentBuild.Ogcd(action.Key, target: ActionTarget.Self);

    internal static bool HasStatus(ICombatFrame frame, uint statusId) =>
        FrameQuery.Status(frame, frame.Player.ObjectId, statusId) is { RemainingMs: null or > 0 };

    private static EntitySnapshot? AttackTarget(ICombatFrame frame) =>
        TargetQuery.TryAttackTarget(frame, out var target, out _) ? target : null;

    private static int NearbyTargets(ICombatFrame frame)
    {
        if (frame.AoeDisabled || frame.Player.PositionYalms is not { } position)
            return 0;

        var circle = new AoeCircle(position, ShieldBashRadius);
        var hits = 0;
        foreach (ref readonly var entity in frame.Entities.Span)
        {
            if (TargetQuery.CanBeHitByAoe(entity) && circle.Contains(entity))
                hits++;
        }

        return hits;
    }
}

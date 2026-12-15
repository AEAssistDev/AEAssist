using System.Numerics;
using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Jobs;
using AEAssist4.Jobs.WhiteMage;
using static AEAssist.ACR.WhiteMageAI.WhiteMagePolicy;
using static AEAssist4.Jobs.WhiteMage.WhiteMageActions;
using static AEAssist4.Jobs.WhiteMage.WhiteMageJobFacts;

namespace AEAssist.ACR.WhiteMageAI;

/// <summary>以纯优先级规则链、时间轴前瞻与团辅对齐裁决白魔法师伤害 GCD 与 oGCD（零堆分配）。</summary>
internal static class WhiteMageDamage
{
    private const long DotRefreshMs = 2800;
    private const long DotMovementRefreshMs = 7500;
    private const long OpenerPresenceMs = 5000;
    private const long SacredSightRescueMs = 4500;
    private const long LilyNearCapMs = 2500;
    private const long MiseryPoolWindowMs = 28_000;
    private const long FightEndDumpMs = 10_000;
    private const long DowntimeDumpMs = 4_000;
    private const long MinDotLifeFightEndMs = 12_000;
    private const long MinDotLifeDowntimeMs = 9_000;
    private const int DyingTrashHpPercent = 5;
    private const int DyingDungeonTargetHpPercent = 25;
    private const uint LucidDreamingStatus = 1204;

    private static readonly PriorityRule<DamageContext>[] GcdRules =
    [
        new("whm.gcd.glare4-rescue", static (in ctx) =>
            ctx.GlareExpiring ? IntentBuild.Gcd(GlareIV.Key, ctx.PrimaryTarget) : ResolverResult.NoDecision),
        new("whm.gcd.misery", static (in ctx) =>
            ctx.MiseryValue >= Math.Max(ctx.GlareValue, ctx.HolyPotency) && ctx.MiseryValue > 0 && !ctx.HoldMisery
                ? IntentBuild.Gcd(Misery.Key, ctx.PrimaryTarget)
                : ResolverResult.NoDecision),
        new("whm.gcd.dot-primary", static (in ctx) =>
            ctx.ShouldRefreshPrimaryDot
                ? IntentBuild.Gcd(Dot.Key, ctx.PrimaryTarget)
                : ResolverResult.NoDecision),
        new("whm.gcd.glare4", static (in ctx) =>
            ctx.GlareValue >= ctx.HolyPotency && ctx.GlareValue > 0
                ? IntentBuild.Gcd(GlareIV.Key, ctx.PrimaryTarget)
                : ResolverResult.NoDecision),
        new("whm.gcd.dot-secondary", static (in ctx) =>
            ctx.HasSecondaryDotTarget
                ? IntentBuild.Gcd(Dot.Key, ActionTarget.ForObjectId(ctx.SecondaryDotTargetId))
                : ResolverResult.NoDecision),
        new("whm.gcd.lily-blood-feed", static (in ctx) =>
            ctx.ShouldSpendLilyForBlood
                ? ctx.SelectLilySpell()
                : ResolverResult.NoDecision),
        new("whm.gcd.holy", static (in ctx) =>
            ctx.CanHoly ? IntentBuild.Gcd(Holy.Key, ActionTarget.Self) : ResolverResult.NoDecision),
        new("whm.gcd.filler", static (in ctx) =>
            ctx.CanCastFiller ? IntentBuild.Gcd(Filler.Key, ctx.PrimaryTarget) : ResolverResult.NoDecision),
        new("whm.gcd.dot-movement", static (in ctx) =>
            ctx.ShouldRefreshMovementDot
                ? IntentBuild.Gcd(Dot.Key, ctx.PrimaryTarget)
                : ResolverResult.NoDecision),
    ];

    public static ResolverResult Gcd(
        ICombatFrame frame,
        byte level,
        WhiteMageGauge? gauge,
        AcrTimelineView timeline,
        long timelineNowMs,
        bool allowLilyForDamage,
        bool dungeonSaveBurst,
        out string? ruleId)
    {
        var self = frame.Player.ObjectId;
        var hasTarget = AttackTarget(frame, out var target, out var nativeTarget);
        var filler = WhiteMageActionTable.Resolve(Filler, level);
        var holy = CanCast(frame, Holy) ? WhiteMageActionTable.Resolve(Holy, level) : null;
        var holyHits = holy is { } area ? CountHits(frame, frame.Player.PositionYalms, area.AoeRadiusYalms) : 0;
        var holyPotency = holy?.Potency * holyHits ?? 0;
        var canHoly = holyHits >= 2 && holyPotency >= (filler?.Potency ?? 0);

        if (!hasTarget)
        {
            if (canHoly)
            {
                ruleId = "whm.gcd.holy";
                return IntentBuild.Gcd(Holy.Key, ActionTarget.Self);
            }

            // 不可选中停手期（仅限战斗中）：提前消耗百合攒血百合，零损失进入下一波爆发。
            if (allowLilyForDamage && frame.Encounter.InCombat == true
                && !frame.AoeDisabled
                && level >= BloodLilyLevel
                && gauge is { Lily: > 0, BloodLily: < LilyCap })
            {
                if (CanCast(frame, Rapture))
                {
                    ruleId = "whm.gcd.lily-blood-feed";
                    return IntentBuild.Gcd(Rapture.Key, ActionTarget.Self);
                }
                if (CanCast(frame, Solace))
                {
                    ruleId = "whm.gcd.lily-blood-feed";
                    return IntentBuild.Gcd(Solace.Key, ActionTarget.Self);
                }
            }

            ruleId = null;
            return ResolverResult.NoDecision;
        }

        var dot = WhiteMageActionTable.Resolve(Dot, level);
        var dotStatusId = dot?.AppliedStatuses is { Count: > 0 } statuses ? statuses[0].StatusId : 0u;
        var dotRemaining = dotStatusId != 0
            ? FrameQuery.OwnedStatusRemaining(frame, target.ObjectId, dotStatusId) ?? 0
            : 0;
        var bloodFull = gauge is { BloodLily: >= LilyCap };
        var sacred = FrameQuery.Status(frame, self, SacredSightStatus);
        var glare = sacred is { Stacks: not 0 } && CanCastOnTarget(frame, GlareIV, nativeTarget)
            ? WhiteMageActionTable.Resolve(GlareIV, level)
            : null;
        var misery = bloodFull && CanCastOnTarget(frame, Misery, nativeTarget)
            ? WhiteMageActionTable.Resolve(Misery, level)
            : null;
        var gcdMs = frame.ExecutionWindow.GcdDurationMs is > 0 and { } duration ? duration : 2500;
        var glareStacks = Math.Max(1, (int)(sacred?.Stacks ?? 1));
        var glareExpiring = glare.HasValue && sacred is { RemainingMs: { } remaining }
            && remaining <= Math.Max(SacredSightRescueMs, gcdMs * glareStacks + 1500);

        var glareValue = ExpectedHitPotency(frame, target, glare);
        var miseryValue = ExpectedHitPotency(frame, target, misery);

        var gcdLeadMs = Math.Max(0L, frame.ExecutionWindow.GcdRemainingMs ?? 0);
        var fightRemainingMs = timeline.FightRemainingMs(timelineNowMs);
        var nextDowntimeInMs = timeline.NextDowntimeInMs(timelineNowMs);
        var pack = DungeonTrashQuery.Measure(frame, in target);
        var saveBurstOnDyingTrash = dungeonSaveBurst && pack.IsDyingPack();
        var maintainPrimaryDot = (target.IsBoss == true || target.IsDummy == true || !canHoly)
            && dot.HasValue
            && ShouldApplyDot(in target, dotRemaining, timeline, timelineNowMs, fightRemainingMs, nextDowntimeInMs, dungeonSaveBurst, in pack);
        var shouldRefreshPrimaryDot = maintainPrimaryDot
            && dotRemaining <= DotRefreshMs + gcdLeadMs
            && CanCastOnTarget(frame, Dot, nativeTarget);

        ulong secondaryDotId = 0;
        if (!shouldRefreshPrimaryDot && !canHoly && dotStatusId != 0 && CanCast(frame, Dot))
            secondaryDotId = FindSecondaryDotTarget(frame, target.ObjectId, dotStatusId, gcdLeadMs, timeline, timelineNowMs, fightRemainingMs, nextDowntimeInMs, dungeonSaveBurst, in pack);

        var hasPartySupport = RaidBuffQuery.ActiveRemainingMs(frame, target.ObjectId) > 0;
        var hasPresenceBuff = HasStatus(frame, self, PresenceStatus);
        var inBurstNow = hasPresenceBuff || hasPartySupport;

        var cannotHardcast = FrameQuery.CannotHardcast(frame);
        var mp = frame.Player.CurrentMp ?? 0u;
        var lucidRemainingMs = FrameQuery.OwnedStatusRemaining(frame, self, LucidDreamingStatus) ?? 0;
        var assizeCd = Ready(frame, Assize)
            ? 0L
            : (FrameQuery.Action(frame, Assize.Key)?.CooldownRemainingMs ?? long.MaxValue);
        var dotWindowMs = Math.Max(0L, dotRemaining - (DotRefreshMs + gcdLeadMs));
        var mpIncomeBeforeDot = lucidRemainingMs > 3_500 || assizeCd <= dotWindowMs;
        var conserveMpForDot = maintainPrimaryDot
            && !shouldRefreshPrimaryDot
            && mp is >= 400 and < 800
            && !HasStatus(frame, self, ThinAirStatus)
            && !mpIncomeBeforeDot;
        var canCastFiller = !conserveMpForDot && CanCastOnTarget(frame, Filler, nativeTarget);
        var shouldSpendLilyForBlood = allowLilyForDamage
            && level >= BloodLilyLevel
            && !bloodFull
            && gauge is { Lily: > 0 } lilies
            && ((!frame.AoeDisabled
                    && ShouldSpendLilyForBlood(frame, in target, level, holyPotency, canHoly, lilies, inBurstNow, fightRemainingMs, gcdMs))
                || (cannotHardcast && !canHoly && !canCastFiller));

        var shouldRefreshMovementDot = cannotHardcast
            && maintainPrimaryDot
            && dotRemaining <= DotMovementRefreshMs + gcdLeadMs
            && CanCastOnTarget(frame, Dot, nativeTarget);
        var hasAlternativeGcd = canCastFiller || canHoly || shouldRefreshPrimaryDot || shouldRefreshMovementDot || glareValue > 0;
        var holdMisery = miseryValue > 0
            && (saveBurstOnDyingTrash
                || ShouldHoldMisery(frame, in target, gauge, timeline, timelineNowMs, gcdMs, gcdLeadMs, canHoly, hasAlternativeGcd));

        var ctx = new DamageContext(
            frame,
            ActionTarget.ForObjectId(target.ObjectId),
            glareExpiring,
            glareValue,
            miseryValue,
            holdMisery,
            holyPotency,
            canHoly,
            shouldRefreshPrimaryDot,
            secondaryDotId != 0,
            secondaryDotId,
            shouldSpendLilyForBlood,
            canCastFiller,
            shouldRefreshMovementDot);

        return PriorityChain.Evaluate(GcdRules, in ctx, out ruleId);
    }

    public static ResolverResult Ogcd(
        ICombatFrame frame,
        byte level,
        AcrTimelineView timeline,
        long timelineNowMs,
        bool dungeonSaveBurst,
        out string? ruleId)
    {
        var hasTarget = AttackTarget(frame, out var target, out _);
        var saveBurstOnDyingTrash = false;
        if (dungeonSaveBurst)
        {
            if (hasTarget)
                saveBurstOnDyingTrash = DungeonTrashQuery.Measure(frame, in target).IsDyingPack();
            else if (TryFindDungeonTrashHostile(frame, out var fallbackTarget))
                saveBurstOnDyingTrash = DungeonTrashQuery.Measure(frame, in fallbackTarget).IsDyingPack();
        }

        if (!frame.BurstDisabled && hasTarget && !saveBurstOnDyingTrash && Ready(frame, Presence)
            && !HasStatus(frame, frame.Player.ObjectId, SacredSightStatus)
            && timeline.IsBurstAllowed(timelineNowMs)
            && timeline.FightRemainingMs(timelineNowMs) > 2000
            && timeline.NextDowntimeInMs(timelineNowMs) > 2500
            && (level < SacredSightLevel || target is not ({ IsBoss: true } or { IsDummy: true })
                || frame.Encounter.CombatElapsedMs is not (>= 0 and < OpenerPresenceMs)))
        {
            ruleId = "whm.ogcd.presence";
            return IntentBuild.Ogcd(Presence.Key, target: ActionTarget.Self);
        }

        if (!saveBurstOnDyingTrash && Ready(frame, Assize) && CountHits(frame, frame.Player.PositionYalms, AssizeRadius) > 0)
        {
            ruleId = "whm.ogcd.assize";
            return IntentBuild.Ogcd(Assize.Key, target: ActionTarget.Self);
        }

        ruleId = null;
        return ResolverResult.NoDecision;
    }

    private static bool TryFindDungeonTrashHostile(ICombatFrame frame, out EntitySnapshot enemy)
    {
        enemy = default;
        if (frame.Encounter.IsDungeon != true || frame.Encounter.InBossBattle == true)
            return false;

        foreach (ref readonly var entity in frame.Entities.Span)
        {
            if (entity.IsHostile == true
                && entity.IsTargetable == true
                && entity.IsDead != true
                && entity.InCombat == true
                && entity.IsBoss != true
                && entity.IsDummy != true)
            {
                enemy = entity;
                return true;
            }
        }

        return false;
    }

    private static bool ShouldHoldMisery(
        ICombatFrame frame,
        in EntitySnapshot target,
        WhiteMageGauge? gauge,
        AcrTimelineView timeline,
        long timelineNowMs,
        long gcdMs,
        long gcdLeadMs,
        bool canHoly,
        bool hasAlternativeGcd)
    {
        if (frame.BurstDisabled)
            return false;

        // 单人无团辅队友且时间轴未声明爆发窗时立即打出，保证单人木桩合约。
        var hasPartyBuffer = RaidBuffQuery.HasPartyBuffer(frame);
        if (!hasPartyBuffer && !timeline.HasBurstWindows)
            return false;

        var self = frame.Player.ObjectId;
        var hasPresenceBuff = HasStatus(frame, self, PresenceStatus);
        var hasPartySupport = RaidBuffQuery.ActiveRemainingMs(frame, target.ObjectId) > 0;
        var presenceState = FrameQuery.Action(frame, Presence.Key);
        var presenceReady = Ready(frame, Presence);
        var presenceCd = presenceReady ? 0L : (presenceState?.CooldownRemainingMs ?? long.MaxValue);
        var waitingForCycleSupport = hasPartyBuffer
            && !hasPartySupport
            && frame.Encounter.CombatElapsedMs is >= 0 and var elapsed
            && ((elapsed + gcdLeadMs) % RaidBuffQuery.CycleMs) < OpenerPresenceMs;
        var inTimelineBurst = timeline.HasBurstWindows
            && timeline.CurrentAllowedBurstEndMs(timelineNowMs + gcdLeadMs) is not null
            && !waitingForCycleSupport;

        // 已处于己方神速咏唱或队友团辅窗内时立即打出。
        if (hasPresenceBuff || hasPartySupport)
            return false;

        // 刚进入时间轴允许爆发窗，但神速咏唱正准备在 1-2 个 GCD 内转好：等神速咏唱/团辅落齐再打。
        if (inTimelineBurst && !presenceReady && presenceCd > 12_000)
            return false;

        var fightRemainingMs = timeline.FightRemainingMs(timelineNowMs);
        var nextDowntimeInMs = timeline.NextDowntimeInMs(timelineNowMs);
        var nextBurstInMs = EstimateNextBurstInMs(frame, timeline, timelineNowMs, gcdLeadMs, presenceCd, inTimelineBurst, waitingForCycleSupport);

        if (fightRemainingMs <= FightEndDumpMs || nextBurstInMs >= fightRemainingMs - 5000)
            return false;
        if (nextDowntimeInMs <= DowntimeDumpMs && nextBurstInMs > nextDowntimeInMs)
            return false;

        // MP 保护：低蓝时不为了攒苦难而透支 MP 导致断天辉或空转。
        var mp = frame.Player.CurrentMp ?? 0u;
        var lilies = gauge?.Lily ?? 0;
        var lilySafeForCycleWait = lilies < LilyCap
            && (lilies < LilyCap - 1 || (gauge?.LilyRemainingMs ?? 0) > nextBurstInMs);
        if (waitingForCycleSupport && lilySafeForCycleWait && nextBurstInMs is > 0 and <= OpenerPresenceMs)
            return true;

        if (!hasAlternativeGcd)
            return false;

        var poolCapMs = canHoly ? 12_000L : MiseryPoolWindowMs;

        // 停在爆发窗临近区间且蓝量充裕时，把血百合攒进 2m 团辅与神速咏唱窗内打出。
        if (nextBurstInMs > 0 && nextBurstInMs <= poolCapMs)
        {
            var requiredMp = nextBurstInMs <= 12_000 ? 800u : 1600u;
            if (mp >= requiredMp && (lilies < LilyCap || nextBurstInMs <= 10_000))
                return true;
        }

        // 神速咏唱马上就绪（<= 1 GCD）且在允许爆发窗内时，等 1 拍先开神速。
        if (mp >= 800 && presenceCd is >= 0 and <= 3000 && timeline.IsBurstAllowed(timelineNowMs + gcdLeadMs))
            return true;

        return false;
    }

    private static long EstimateNextBurstInMs(
        ICombatFrame frame,
        AcrTimelineView timeline,
        long timelineNowMs,
        long gcdLeadMs,
        long presenceCd,
        bool inTimelineBurst,
        bool waitingForCycleSupport)
    {
        if (waitingForCycleSupport && frame.Encounter.CombatElapsedMs is >= 0 and var elapsedNow)
            return OpenerPresenceMs - ((elapsedNow + gcdLeadMs) % RaidBuffQuery.CycleMs);

        if (timeline.HasBurstWindows)
        {
            if (inTimelineBurst)
                return presenceCd < 15_000 ? presenceCd : 0;
            var nextAllowed = timeline.NextAllowedBurstInMs(timelineNowMs + gcdLeadMs);
            return presenceCd < long.MaxValue ? Math.Max(presenceCd, nextAllowed) : nextAllowed;
        }

        if (presenceCd is >= 0 and < long.MaxValue)
            return presenceCd;

        var elapsed = frame.Encounter.CombatElapsedMs is { } raw ? raw + gcdLeadMs : (long?)null;
        if (elapsed is >= 0 and < OpenerPresenceMs)
            return OpenerPresenceMs - elapsed.Value;

        if (elapsed is >= 0)
        {
            var phase = elapsed.Value % RaidBuffQuery.CycleMs;
            var until = OpenerPresenceMs - phase;
            if (until <= 0)
                until += RaidBuffQuery.CycleMs;
            return until;
        }

        return long.MaxValue;
    }

    private static bool ShouldApplyDot(
        in EntitySnapshot target,
        long dotRemaining,
        AcrTimelineView timeline,
        long timelineNowMs,
        long fightRemainingMs,
        long nextDowntimeInMs,
        bool dungeonSaveBurst,
        in DungeonPackMetrics pack)
    {
        if (timeline.IsDotBlacklisted(target.DataId))
            return false;

        if (target.IsDummy == true && !timeline.HasFacts)
            return true;

        if (fightRemainingMs < MinDotLifeFightEndMs || nextDowntimeInMs < MinDotLifeDowntimeMs)
            return false;

        if (dotRemaining > 0 && (fightRemainingMs <= dotRemaining || nextDowntimeInMs <= dotRemaining))
            return false;

        if (timeline.TargetDespawnMs(target.DataId) is { } despawn && despawn - timelineNowMs < MinDotLifeFightEndMs)
            return false;

        if (dungeonSaveBurst && pack.IsDungeonTrash
            && (pack.IsDyingPack() || FrameQuery.HpPercent(in target) is <= DyingDungeonTargetHpPercent))
            return false;

        if (target.IsBoss != true && target.IsDummy != true && FrameQuery.HpPercent(in target) is <= DyingTrashHpPercent)
            return false;

        return true;
    }

    private static ulong FindSecondaryDotTarget(
        ICombatFrame frame,
        ulong primaryId,
        uint dotStatusId,
        long gcdLeadMs,
        AcrTimelineView timeline,
        long timelineNowMs,
        long fightRemainingMs,
        long nextDowntimeInMs,
        bool dungeonSaveBurst,
        in DungeonPackMetrics pack)
    {
        Span<ulong> candidateIds = stackalloc ulong[8];
        var candidateCount = TargetSelection.Collect(frame, candidateIds);
        if (candidateCount <= 1 || candidateCount > 2)
            return 0;

        for (var i = 0; i < candidateCount; i++)
        {
            var id = candidateIds[i];
            if (id == 0 || id == primaryId)
                continue;
            if (!FrameQuery.TryFindEntity(frame, id, out var candidate))
                continue;
            if (candidate.IsHostile != true || candidate.IsTargetable != true || candidate.IsDead != false)
                continue;
            if (FrameQuery.HitboxDistanceYalms(frame.Player, candidate) is { } dist && dist > AttackRange)
                continue;

            var remaining = FrameQuery.OwnedStatusRemaining(frame, candidate.ObjectId, dotStatusId) ?? 0;
            if (remaining > DotRefreshMs + gcdLeadMs)
                continue;
            if (!ShouldApplyDot(in candidate, remaining, timeline, timelineNowMs, fightRemainingMs, nextDowntimeInMs, dungeonSaveBurst, in pack))
                continue;

            return candidate.ObjectId;
        }

        return 0;
    }

    private static bool AttackTarget(ICombatFrame frame, out EntitySnapshot target, out ulong? nativeTarget) =>
        TargetQuery.TryAttackTarget(frame, out target, out nativeTarget, AttackRange);

    private static bool CanCastOnTarget(ICombatFrame frame, ActionCatalogEntry entry, ulong? nativeTarget) =>
        CanCast(frame, entry) && ActionReadyQuery.AcceptsNativeTarget(FrameQuery.Action(frame, entry.Key), nativeTarget);

    // AoE可用时，比较三次百合加一次苦难这一整组，避免为防溢出牺牲更高的AoE收益；
    // 单体/双目标下在非爆发期平滑倾泻百合喂养血百合，并在临近终战时防止无效孤立百合。
    private static bool ShouldSpendLilyForBlood(
        ICombatFrame frame,
        in EntitySnapshot target,
        byte level,
        float holyPotency,
        bool canHoly,
        WhiteMageGauge lilies,
        bool inBurstNow,
        long fightRemainingMs,
        long gcdMs)
    {
        // 即使百合已满，也必须留够每次消耗后再打苦难的 GCD。
        if (fightRemainingMs <= (LilyCap - lilies.BloodLily) * gcdMs)
            return false;

        if (!ShouldSpendCappedLily(frame, target, level, holyPotency, canHoly))
            return false;

        if (lilies.Lily >= LilyCap)
            return true;

        if (canHoly)
            return lilies.BloodLily > 0 && lilies.Lily == LilyCap - 1 && lilies.LilyRemainingMs <= LilyNearCapMs;

        if (inBurstNow)
            return lilies.Lily == LilyCap - 1 && lilies.LilyRemainingMs <= 2_500;

        var extraLiliesNeeded = Math.Max(0, LilyCap - lilies.BloodLily - lilies.Lily);
        var timeToMiseryMs = extraLiliesNeeded > 0
            ? lilies.LilyRemainingMs + (extraLiliesNeeded - 1) * LilyIntervalMs + 3_000
            : 3_000;
        return fightRemainingMs >= timeToMiseryMs;
    }

    private static bool ShouldSpendCappedLily(ICombatFrame frame, in EntitySnapshot target, byte level, float holyPotency, bool canHoly) =>
        !canHoly || ExpectedHitPotency(frame, target, WhiteMageActionTable.Resolve(Misery, level)) >= (LilyCap + 1) * holyPotency;

    private static float ExpectedHitPotency(ICombatFrame frame, in EntitySnapshot target, SimulatedActionSpec? spec) =>
        spec is { } action
            ? action.Potency * (1 + Math.Max(0, CountHits(frame, target.PositionYalms, action.AoeRadiusYalms) - 1)
                * action.AoeSecondaryPotencyMultiplier)
            : 0;

    private static int CountHits(ICombatFrame frame, Vector3? origin, float radius) =>
        TargetQuery.CountHostileInCircle(frame.Entities.Span, origin, radius);

    private readonly ref struct DamageContext
    {
        public readonly ICombatFrame Frame;
        public readonly ActionTarget PrimaryTarget;
        public readonly bool GlareExpiring;
        public readonly float GlareValue;
        public readonly float MiseryValue;
        public readonly bool HoldMisery;
        public readonly float HolyPotency;
        public readonly bool CanHoly;
        public readonly bool ShouldRefreshPrimaryDot;
        public readonly bool HasSecondaryDotTarget;
        public readonly ulong SecondaryDotTargetId;
        public readonly bool ShouldSpendLilyForBlood;
        public readonly bool CanCastFiller;
        public readonly bool ShouldRefreshMovementDot;

        public DamageContext(
            ICombatFrame frame,
            ActionTarget primaryTarget,
            bool glareExpiring,
            float glareValue,
            float miseryValue,
            bool holdMisery,
            float holyPotency,
            bool canHoly,
            bool shouldRefreshPrimaryDot,
            bool hasSecondaryDotTarget,
            ulong secondaryDotTargetId,
            bool shouldSpendLilyForBlood,
            bool canCastFiller,
            bool shouldRefreshMovementDot)
        {
            Frame = frame;
            PrimaryTarget = primaryTarget;
            GlareExpiring = glareExpiring;
            GlareValue = glareValue;
            MiseryValue = miseryValue;
            HoldMisery = holdMisery;
            HolyPotency = holyPotency;
            CanHoly = canHoly;
            ShouldRefreshPrimaryDot = shouldRefreshPrimaryDot;
            HasSecondaryDotTarget = hasSecondaryDotTarget;
            SecondaryDotTargetId = secondaryDotTargetId;
            ShouldSpendLilyForBlood = shouldSpendLilyForBlood;
            CanCastFiller = canCastFiller;
            ShouldRefreshMovementDot = shouldRefreshMovementDot;
        }

        public ResolverResult SelectLilySpell()
        {
            if (CanCast(Frame, Rapture))
                return IntentBuild.Gcd(Rapture.Key, ActionTarget.Self);
            if (CanCast(Frame, Solace))
                return IntentBuild.Gcd(Solace.Key, ActionTarget.Self);
            return ResolverResult.NoDecision;
        }
    }
}

using System.Numerics;
using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Jobs;
using AEAssist4.Jobs.Astrologian;
using static AEAssist.ACR.AstrologianAI.AstrologianPolicy;
using static AEAssist4.Jobs.Astrologian.AstrologianActions;
using static AEAssist4.Jobs.Astrologian.AstrologianJobFacts;

namespace AEAssist.ACR.AstrologianAI;

/// <summary>以纯优先级规则链、时间轴前瞻与团辅对齐裁决占星术士伤害 GCD、抽卡/发卡与爆发能力技（零堆分配）。</summary>
internal static class AstrologianDamage
{
    private const long DotRefreshMs = 2400;
    private const long DotMovementRefreshMs = 7500;
    private const long OpenerDivinationMs = 4500;
    private const long MinDotLifeFightEndMs = 12_000;
    private const long MinDotLifeDowntimeMs = 9_000;
    private const long HoldCardMaxWindowMs = 38_000;
    // 星极抽卡每两抽一轮，55s 抽卡 CD 会比 120s 占卜提前约 10s 转好。
    private const long AstralHoldWindowMs = 65_000;
    private const long DrawOvercapGuardMs = 3_500;
    private const long AstralDrawGraceMs = 10_000 + DrawOvercapGuardMs;
    private const long FightEndDumpMs = 18_000;
    private const long DowntimeDumpMs = 15_000;
    private const int DyingTrashHpPercent = 5;
    private const int GravityMinTargets = 3;

    private static readonly PriorityRule<GcdContext>[] GcdRules =
    [
        new("dot-primary", static (in ctx) =>
            ctx.ShouldRefreshPrimaryDot
                ? IntentBuild.Gcd(Dot.Key, ctx.PrimaryTarget)
                : ResolverResult.NoDecision),
        new("dot-secondary", static (in ctx) =>
            ctx.SecondaryDotTargetId != 0
                ? IntentBuild.Gcd(Dot.Key, ActionTarget.ForObjectId(ctx.SecondaryDotTargetId))
                : ResolverResult.NoDecision),
        new("gravity", static (in ctx) =>
            ctx.CanGravity ? IntentBuild.Gcd(Gravity.Key, ctx.PrimaryTarget) : ResolverResult.NoDecision),
        new("filler", static (in ctx) =>
            ctx.CanCastFiller ? IntentBuild.Gcd(Filler.Key, ctx.PrimaryTarget) : ResolverResult.NoDecision),
        new("dot-movement", static (in ctx) =>
            ctx.ShouldRefreshMovementDot
                ? IntentBuild.Gcd(Dot.Key, ctx.PrimaryTarget)
                : ResolverResult.NoDecision),
    ];

    private static readonly PriorityRule<OgcdContext>[] OgcdRules =
    [
        new("divination", static (in ctx) =>
            ctx.ShouldDivination
                ? IntentBuild.Ogcd(Divination.Key, target: ActionTarget.Self)
                : ResolverResult.NoDecision),
        new("lightspeed", static (in ctx) =>
            ctx.ShouldLightspeed
                ? IntentBuild.Ogcd(Lightspeed.Key, target: ActionTarget.Self)
                : ResolverResult.NoDecision),
        new("oracle", static (in ctx) =>
            ctx.ShouldOracle
                ? IntentBuild.Ogcd(Oracle.Key, target: ctx.PrimaryTarget)
                : ResolverResult.NoDecision),
        new("play-offensive-card", static (in ctx) =>
            ctx.ShouldPlayOffensiveCard
                ? IntentBuild.Ogcd(PlayI.Key, target: ctx.OffensiveCardTarget)
                : ResolverResult.NoDecision),
        new("lord-of-crowns", static (in ctx) =>
            ctx.ShouldLordOfCrowns
                ? IntentBuild.Ogcd(MinorArcana.Key, target: ActionTarget.Self)
                : ResolverResult.NoDecision),
        new("stellar-detonation", static (in ctx) =>
            ctx.DetonateStarResult is { } detonate
                ? detonate
                : ResolverResult.NoDecision),
        new("draw", static (in ctx) =>
            ctx.ShouldDraw
                ? IntentBuild.Ogcd(AstralDraw.Key, target: ActionTarget.Self)
                : ResolverResult.NoDecision),
        new("earthly-star", static (in ctx) =>
            ctx.StarLocation is { } starPos
                ? IntentBuild.Ogcd(EarthlyStar.Key, target: ActionTarget.ForLocation(starPos))
                : ResolverResult.NoDecision),
    ];

    public static ResolverResult Gcd(
        ICombatFrame frame,
        byte level,
        AcrTimelineView timeline,
        long timelineNowMs)
    {
        if (!AttackTarget(frame, out var target, out var nativeTarget))
            return ResolverResult.NoDecision;

        var filler = AstrologianActionTable.Resolve(Filler, level);
        var gravity = CanCastOnTarget(frame, Gravity, nativeTarget) ? AstrologianActionTable.Resolve(Gravity, level) : null;
        var gravityHits = gravity is { } area ? CountHits(frame, target.PositionYalms, area.AoeRadiusYalms) : 0;
        var gravityPotency = gravity?.Potency * gravityHits ?? 0f;
        var canGravity = !frame.AoeDisabled
            && gravityHits >= GravityMinTargets
            && gravityPotency >= (filler?.Potency ?? 0f);

        var dot = AstrologianActionTable.Resolve(Dot, level);
        var dotStatusId = dot?.AppliedStatuses is { Count: > 0 } statuses ? statuses[0].StatusId : 0u;
        var dotRemaining = dotStatusId != 0
            ? FrameQuery.OwnedStatusRemaining(frame, target.ObjectId, dotStatusId) ?? 0
            : 0;

        var fightRemainingMs = timeline.FightRemainingMs(timelineNowMs);
        var nextDowntimeInMs = timeline.NextDowntimeInMs(timelineNowMs);
        var maintainPrimaryDot = (target.IsBoss == true || target.IsDummy == true || !canGravity)
            && dot.HasValue
            && ShouldApplyDot(in target, dotRemaining, timeline, timelineNowMs, fightRemainingMs, nextDowntimeInMs);
        var shouldRefreshPrimaryDot = maintainPrimaryDot
            && dotRemaining <= DotRefreshMs
            && CanCastOnTarget(frame, Dot, nativeTarget);

        ulong secondaryDotId = 0;
        if (!shouldRefreshPrimaryDot && !canGravity && dotStatusId != 0 && CanCast(frame, Dot))
            secondaryDotId = FindSecondaryDotTarget(frame, target.ObjectId, dotStatusId, timeline, timelineNowMs, fightRemainingMs, nextDowntimeInMs);

        var canCastFiller = CanCastOnTarget(frame, Filler, nativeTarget);
        var shouldRefreshMovementDot = frame.Player.IsMoving == true
            && !canCastFiller
            && maintainPrimaryDot
            && dotRemaining <= DotMovementRefreshMs
            && CanCastOnTarget(frame, Dot, nativeTarget);

        var ctx = new GcdContext(
            ActionTarget.ForObjectId(target.ObjectId),
            shouldRefreshPrimaryDot,
            secondaryDotId,
            canGravity,
            canCastFiller,
            shouldRefreshMovementDot);

        return PriorityChain.Evaluate(GcdRules, in ctx, out _);
    }

    public static ResolverResult Ogcd(
        ICombatFrame frame,
        byte level,
        AcrTimelineView timeline,
        long timelineNowMs)
    {
        if (!AttackTarget(frame, out var target, out var nativeTarget))
            return ResolverResult.NoDecision;

        var self = frame.Player.ObjectId;
        var gauge = frame.JobGauge?.Astrologian;
        var fightRemainingMs = timeline.FightRemainingMs(timelineNowMs);
        var nextDowntimeInMs = timeline.NextDowntimeInMs(timelineNowMs);
        var inTimelineBurst = timeline.HasBurstWindows && timeline.CurrentAllowedBurstEndMs(timelineNowMs) is not null;

        var divinationState = FrameQuery.Action(frame, Divination.Key);
        var divinationReady = Ready(frame, Divination);
        var divinationCd = divinationReady ? 0L : (divinationState?.CooldownRemainingMs ?? long.MaxValue);
        var divinationActive = HasStatus(frame, self, DivinationStatus);
        var hasPartySupport = RaidBuffQuery.ActiveRemainingMs(frame, target.ObjectId, excludePlayerSource: true) > 0;
        var openerReady = target is not ({ IsBoss: true } or { IsDummy: true })
            || frame.Encounter.CombatElapsedMs is not (>= 0 and < OpenerDivinationMs);

        var shouldDivination = !frame.BurstDisabled
            && divinationReady
            && timeline.IsBurstAllowed(timelineNowMs)
            && fightRemainingMs > 5_000
            && nextDowntimeInMs > 5_000
            && openerReady;

        var lightspeedState = FrameQuery.Action(frame, Lightspeed.Key);
        var hasLightspeed = HasStatus(frame, self, LightspeedStatus);
        var shouldLightspeed = Ready(frame, Lightspeed)
            && !hasLightspeed
            && fightRemainingMs > 4_000
            && ((!frame.BurstDisabled
                    && (divinationActive || (divinationReady && timeline.IsBurstAllowed(timelineNowMs) && frame.Encounter.CombatElapsedMs is not (>= 0 and < 2_000))))
                || (frame.Player.IsMoving == true && !HasStatus(frame, self, SwiftcastStatus))
                || (lightspeedState is { CurrentCharges: >= 2 })
                || (lightspeedState is { CurrentCharges: >= 1, NextChargeRemainingMs: <= 5_000 }));

        var shouldOracle = level >= OracleLevel
            && !frame.AoeDisabled
            && Ready(frame, Oracle)
            && ActionReadyQuery.AcceptsNativeTarget(FrameQuery.Action(frame, Oracle.Key), nativeTarget);

        var nextBurstInMs = EstimateNextBurstInMs(frame, timeline, timelineNowMs, divinationCd, inTimelineBurst);
        var drawState = FrameQuery.Action(frame, AstralDraw.Key);
        var drawReady = Ready(frame, AstralDraw);
        var drawCd = drawReady ? 0L : (drawState?.CooldownRemainingMs ?? long.MaxValue);

        var divinationPending = !frame.BurstDisabled && divinationReady && timeline.IsBurstAllowed(timelineNowMs) && fightRemainingMs > 5_000 && nextDowntimeInMs > 5_000;
        var holdBurstCard = ShouldHoldBurstCard(
            frame,
            divinationCd < long.MaxValue && (gauge is { Card1: AstrologianCard.Balance } or { CrownCard: AstrologianCard.Lord }),
            divinationActive,
            divinationPending,
            hasPartySupport,
            nextBurstInMs,
            drawCd,
            fightRemainingMs,
            nextDowntimeInMs);

        var shouldPlayOffensiveCard = Ready(frame, PlayI) && !holdBurstCard;
        var offensiveCardTarget = shouldPlayOffensiveCard
            ? SelectPlayITarget(frame, gauge)
            : ActionTarget.Self;

        var lordReady = IsLordOfCrownsReady(frame, gauge);
        var shouldLordOfCrowns = lordReady && !holdBurstCard;

        // 仅当手头没有进攻性牌（Play I）和红王冠（或已被禁 AoE）时再抽卡，防止覆盖未打出的进攻收益。
        var hasUnspentOffensiveCard = Ready(frame, PlayI) || (lordReady && !frame.AoeDisabled);
        var shouldDraw = drawReady && !hasUnspentOffensiveCard;

        ResolverResult? detonateResult = null;
        if (!frame.AoeDisabled && ShouldDetonateEarthlyStar(
                frame,
                timeline,
                timelineNowMs,
                divinationActive,
                hasPartySupport,
                nextBurstInMs,
                fightRemainingMs,
                nextDowntimeInMs))
        {
            detonateResult = AstrologianHealing.TryDetonateEarthlyStar(frame, allowImmatureEmergency: true);
        }

        Vector3? starLocation = null;
        if (!frame.AoeDisabled
            && AstrologianHealing.CanPlaceEarthlyStar(frame)
            && fightRemainingMs >= 4_000
            && nextDowntimeInMs >= 4_000
            && ShouldPlaceEarthlyStarForDamage(frame, timeline, timelineNowMs, fightRemainingMs))
        {
            starLocation = ResolveStarLocation(frame, in target);
        }

        var ctx = new OgcdContext(
            ActionTarget.ForObjectId(target.ObjectId),
            shouldDivination,
            shouldLightspeed,
            shouldOracle,
            shouldPlayOffensiveCard,
            offensiveCardTarget,
            shouldLordOfCrowns,
            shouldDraw,
            detonateResult,
            starLocation);

        return PriorityChain.Evaluate(OgcdRules, in ctx, out _);
    }

    private static bool ShouldHoldBurstCard(
        ICombatFrame frame,
        bool hasAstralDamage,
        bool divinationActive,
        bool divinationPending,
        bool hasPartySupport,
        long nextBurstInMs,
        long drawCd,
        long fightRemainingMs,
        long nextDowntimeInMs)
    {
        if (frame.BurstDisabled || divinationActive || hasPartySupport)
            return false;
        if (fightRemainingMs <= FightEndDumpMs || nextDowntimeInMs <= DowntimeDumpMs)
            return false;
        // 保留太阳神之衡和王冠之领主到下次占卜，起手已持牌也要等占卜。
        // 仅为可预期的占卜延后抽卡，终战和停手前仍及时用掉。
        if (hasAstralDamage)
        {
            if (divinationPending)
                return true;
            if (nextBurstInMs >= Math.Min(fightRemainingMs, nextDowntimeInMs) - 5_000)
                return false;
            return nextBurstInMs is > 0 and <= AstralHoldWindowMs
                && (drawCd > DrawOvercapGuardMs || nextBurstInMs <= AstralDrawGraceMs);
        }
        if (drawCd <= DrawOvercapGuardMs)
            return false;
        if (divinationPending)
            return true;

        return nextBurstInMs is > 0 and <= HoldCardMaxWindowMs;
    }

    private static ActionTarget SelectPlayITarget(ICombatFrame frame, AstrologianGauge? gauge)
    {
        var resolvedId = FrameQuery.Action(frame, PlayI.Key)?.ResolvedId ?? 0u;
        var isSpear = resolvedId == TheSpearId
            || (resolvedId != TheBalanceId && gauge?.Card1 == AstrologianCard.Spear);
        return AstrologianParty.SelectOffensiveCardTarget(frame, isSpear, isSpear ? SpearStatus : BalanceStatus);
    }

    private static bool IsLordOfCrownsReady(ICombatFrame frame, AstrologianGauge? gauge)
    {
        if (frame.AoeDisabled || !Ready(frame, MinorArcana))
            return false;

        var resolvedId = FrameQuery.Action(frame, MinorArcana.Key)?.ResolvedId ?? 0u;
        if (resolvedId == LordOfCrownsId)
            return true;

        return resolvedId != LadyOfCrownsId && gauge?.CrownCard == AstrologianCard.Lord;
    }

    private static bool ShouldPlaceEarthlyStarForDamage(
        ICombatFrame frame,
        AcrTimelineView timeline,
        long timelineNowMs,
        long fightRemainingMs)
    {
        // 若时间轴已预告未来 19.5~26s 有团伤而现在放地星刚好 20s 到期白白错失，则稍等几秒再放以兼顾巨星群抬。
        if (fightRemainingMs > 30_000
            && HealerThreatQuery.HasIncomingPartyDamage(frame, timeline, timelineNowMs, 26_000, out var soonestImpactInMs, out _, out _, TimelineEventSeverity.Medium)
            && soonestImpactInMs is > 19_500 and <= 26_000)
        {
            return false;
        }

        return true;
    }

    private static bool ShouldDetonateEarthlyStar(
        ICombatFrame frame,
        AcrTimelineView timeline,
        long timelineNowMs,
        bool divinationActive,
        bool hasPartySupport,
        long nextBurstInMs,
        long fightRemainingMs,
        long nextDowntimeInMs)
    {
        var self = frame.Player.ObjectId;
        var giantRemaining = FrameQuery.OwnedStatusRemaining(frame, self, GiantDominanceStatus);
        var earthlyRemaining = FrameQuery.OwnedStatusRemaining(frame, self, EarthlyDominanceStatus);
        if (giantRemaining is null && earthlyRemaining is null)
            return false;

        if (fightRemainingMs <= 2_500 || nextDowntimeInMs <= 2_500)
            return true;

        // 真机：GiantDominance (1248) 10s；模拟世界：EarthlyDominance (1224) 20s 后段 (<=10s) 为巨星阶段。
        var inGiantPhase = giantRemaining is not null || earthlyRemaining <= GiantDominanceDurationMs;
        var starRemaining = giantRemaining ?? earthlyRemaining ?? 0;
        if (starRemaining <= 2_000)
            return true;
        if (!inGiantPhase)
            return false;

        // 若未来 8s 内有时间轴/读条团伤且巨星在伤害落地后仍不会过期，则留到吃伤后再炸掉这口 720 威力群抬。
        if (!divinationActive
            && !hasPartySupport
            && HealerThreatQuery.HasIncomingPartyDamage(frame, timeline, timelineNowMs, 8_000, out var soonestImpactInMs, out _, out _)
            && starRemaining > soonestImpactInMs + 1_200)
        {
            return false;
        }

        return divinationActive || hasPartySupport || starRemaining <= 3_500 || nextBurstInMs > 12_000;
    }

    private static Vector3? ResolveStarLocation(ICombatFrame frame, in EntitySnapshot target)
    {
        if (target.PositionYalms is { } targetPos && Geometry.IsFinite(targetPos)
            && FrameQuery.HitboxDistanceYalms(frame.Player, target) is { } dist && dist <= HealRange)
        {
            return targetPos;
        }

        return frame.Player.PositionYalms is { } selfPos && Geometry.IsFinite(selfPos) ? selfPos : null;
    }

    private static long EstimateNextBurstInMs(
        ICombatFrame frame,
        AcrTimelineView timeline,
        long timelineNowMs,
        long divinationCd,
        bool inTimelineBurst)
    {
        if (timeline.HasBurstWindows)
        {
            if (inTimelineBurst)
                return divinationCd < 15_000 ? divinationCd : 0;
            var nextAllowed = timeline.NextAllowedBurstInMs(timelineNowMs);
            return divinationCd < long.MaxValue ? Math.Max(divinationCd, nextAllowed) : nextAllowed;
        }

        var elapsed = frame.Encounter.CombatElapsedMs;
        if (divinationCd == 0 && elapsed is >= 0 and < OpenerDivinationMs)
            return OpenerDivinationMs - elapsed.Value;

        if (divinationCd is >= 0 and < long.MaxValue)
            return divinationCd;

        if (elapsed is >= 0 and < OpenerDivinationMs)
            return OpenerDivinationMs - elapsed.Value;

        if (elapsed is >= 0)
        {
            var phase = elapsed.Value % RaidBuffQuery.CycleMs;
            var until = OpenerDivinationMs - phase;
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
        long nextDowntimeInMs)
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

        if (target.IsBoss != true && target.IsDummy != true && FrameQuery.HpPercent(in target) is <= DyingTrashHpPercent)
            return false;

        return true;
    }

    private static ulong FindSecondaryDotTarget(
        ICombatFrame frame,
        ulong primaryId,
        uint dotStatusId,
        AcrTimelineView timeline,
        long timelineNowMs,
        long fightRemainingMs,
        long nextDowntimeInMs)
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
            if (remaining > DotRefreshMs)
                continue;
            if (!ShouldApplyDot(in candidate, remaining, timeline, timelineNowMs, fightRemainingMs, nextDowntimeInMs))
                continue;

            return candidate.ObjectId;
        }

        return 0;
    }

    private static bool AttackTarget(ICombatFrame frame, out EntitySnapshot target, out ulong? nativeTarget) =>
        TargetQuery.TryAttackTarget(frame, out target, out nativeTarget, AttackRange);

    private static bool CanCastOnTarget(ICombatFrame frame, ActionCatalogEntry entry, ulong? nativeTarget) =>
        CanCast(frame, entry) && ActionReadyQuery.AcceptsNativeTarget(FrameQuery.Action(frame, entry.Key), nativeTarget);

    private static int CountHits(ICombatFrame frame, Vector3? origin, float radius) =>
        TargetQuery.CountHostileInCircle(frame.Entities.Span, origin, radius);

    private readonly ref struct GcdContext
    {
        public readonly ActionTarget PrimaryTarget;
        public readonly bool ShouldRefreshPrimaryDot;
        public readonly ulong SecondaryDotTargetId;
        public readonly bool CanGravity;
        public readonly bool CanCastFiller;
        public readonly bool ShouldRefreshMovementDot;

        public GcdContext(
            ActionTarget primaryTarget,
            bool shouldRefreshPrimaryDot,
            ulong secondaryDotTargetId,
            bool canGravity,
            bool canCastFiller,
            bool shouldRefreshMovementDot)
        {
            PrimaryTarget = primaryTarget;
            ShouldRefreshPrimaryDot = shouldRefreshPrimaryDot;
            SecondaryDotTargetId = secondaryDotTargetId;
            CanGravity = canGravity;
            CanCastFiller = canCastFiller;
            ShouldRefreshMovementDot = shouldRefreshMovementDot;
        }
    }

    private readonly ref struct OgcdContext
    {
        public readonly ActionTarget PrimaryTarget;
        public readonly bool ShouldDivination;
        public readonly bool ShouldLightspeed;
        public readonly bool ShouldOracle;
        public readonly bool ShouldPlayOffensiveCard;
        public readonly ActionTarget OffensiveCardTarget;
        public readonly bool ShouldLordOfCrowns;
        public readonly bool ShouldDraw;
        public readonly ResolverResult? DetonateStarResult;
        public readonly Vector3? StarLocation;

        public OgcdContext(
            ActionTarget primaryTarget,
            bool shouldDivination,
            bool shouldLightspeed,
            bool shouldOracle,
            bool shouldPlayOffensiveCard,
            ActionTarget offensiveCardTarget,
            bool shouldLordOfCrowns,
            bool shouldDraw,
            ResolverResult? detonateStarResult,
            Vector3? starLocation)
        {
            PrimaryTarget = primaryTarget;
            ShouldDivination = shouldDivination;
            ShouldLightspeed = shouldLightspeed;
            ShouldOracle = shouldOracle;
            ShouldPlayOffensiveCard = shouldPlayOffensiveCard;
            OffensiveCardTarget = offensiveCardTarget;
            ShouldLordOfCrowns = shouldLordOfCrowns;
            ShouldDraw = shouldDraw;
            DetonateStarResult = detonateStarResult;
            StarLocation = starLocation;
        }
    }
}

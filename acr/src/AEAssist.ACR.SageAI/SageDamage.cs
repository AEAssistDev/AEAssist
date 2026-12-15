using System.Numerics;
using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Jobs;
using AEAssist4.Jobs.Sage;
using static AEAssist.ACR.SageAI.SagePolicy;
using static AEAssist4.Jobs.Sage.SageActions;
using static AEAssist4.Jobs.Sage.SageJobFacts;

namespace AEAssist.ACR.SageAI;

/// <summary>以零分配纯优先级规则链、时间轴前瞻与团辅对齐裁决贤者伤害 GCD 与 oGCD。</summary>
internal static class SageDamage
{
    private const long DotRefreshMs = 4500;
    private const long DotMovementRefreshMs = 7500;
    private const long OpenerBurstMs = 5000;
    private const long PhlegmaNearCapMs = 2600;
    private const long PhlegmaOpenerPoolMs = 7000;
    private const long PsycheBurstPoolMs = 10_000;
    private const long FightEndDumpMs = 10_000;
    private const long DowntimeDumpMs = 4_000;
    private const long MinDotLife94Ms = 13_500;
    private const long MinDotLifeLowMs = 11_000;
    private const long MinDotLifeDowntimeMs = 10_000;
    private const int DyingTrashHpPercent = 5;
    private const int DyingDungeonTargetHpPercent = 25;

    private static readonly PriorityRule<DamageContext>[] GcdRules =
    [
        new("sge.gcd.eukrasian-dyskrasia-finish", static (in ctx) =>
            ctx.FinishWithEukrasianDyskrasia
                ? ctx.TryEukrasianDyskrasia()
                : ResolverResult.NoDecision),
        new("sge.gcd.eukrasian-dosis-finish", static (in ctx) =>
            ctx.FinishWithEukrasianDosis
                ? ctx.TryEukrasianDosis()
                : ResolverResult.NoDecision),
        new("sge.gcd.phlegma-burst-or-cap", static (in ctx) =>
            ctx.ShouldCastPhlegma
                ? IntentBuild.Gcd(Phlegma.Key, ctx.PrimaryTarget)
                : ResolverResult.NoDecision),
        new("sge.gcd.pneuma-burst", static (in ctx) =>
            ctx.ShouldCastPneumaBurst
                ? IntentBuild.Gcd(Pneuma.Key, ctx.PrimaryTarget)
                : ResolverResult.NoDecision),
        new("sge.gcd.eukrasia-aoe-dot", static (in ctx) =>
            ctx.ShouldStartEukrasianDyskrasia
                ? IntentBuild.Gcd(Eukrasia.Key, ActionTarget.Self)
                : ResolverResult.NoDecision),
        new("sge.gcd.eukrasia-dot-primary", static (in ctx) =>
            ctx.ShouldStartPrimaryDot
                ? IntentBuild.Gcd(Eukrasia.Key, ActionTarget.Self)
                : ResolverResult.NoDecision),
        new("sge.gcd.eukrasia-dot-secondary", static (in ctx) =>
            ctx.ShouldStartSecondaryDot
                ? IntentBuild.Gcd(Eukrasia.Key, ActionTarget.Self)
                : ResolverResult.NoDecision),
        new("sge.gcd.toxikon-aoe-or-dump", static (in ctx) =>
            ctx.ShouldCastToxikonValue
                ? IntentBuild.Gcd(Toxikon.Key, ctx.PrimaryTarget)
                : ResolverResult.NoDecision),
        new("sge.gcd.dyskrasia-aoe", static (in ctx) =>
            ctx.ShouldCastDyskrasiaAoe
                ? IntentBuild.Gcd(Dyskrasia.Key, ActionTarget.Self)
                : ResolverResult.NoDecision),
        new("sge.gcd.pneuma-filler", static (in ctx) =>
            ctx.ShouldCastPneumaAny
                ? IntentBuild.Gcd(Pneuma.Key, ctx.PrimaryTarget)
                : ResolverResult.NoDecision),
        new("sge.gcd.dosis-filler", static (in ctx) =>
            ctx.CanCastDosis
                ? IntentBuild.Gcd(Dosis.Key, ctx.PrimaryTarget)
                : ResolverResult.NoDecision),
        new("sge.gcd.toxikon-movement", static (in ctx) =>
            ctx.CanCastToxikon
                ? IntentBuild.Gcd(Toxikon.Key, ctx.PrimaryTarget)
                : ResolverResult.NoDecision),
        new("sge.gcd.eukrasia-movement-dot", static (in ctx) =>
            ctx.ShouldStartMovementDot
                ? IntentBuild.Gcd(Eukrasia.Key, ActionTarget.Self)
                : ResolverResult.NoDecision),
        new("sge.gcd.dyskrasia-movement", static (in ctx) =>
            ctx.CanCastDyskrasiaMovement
                ? IntentBuild.Gcd(Dyskrasia.Key, ActionTarget.Self)
                : ResolverResult.NoDecision),
    ];

    public static ResolverResult Gcd(
        ICombatFrame frame,
        byte level,
        SageGauge? gauge,
        AcrTimelineView timeline,
        long timelineNowMs,
        bool dungeonSaveBurst,
        out string? ruleId)
    {
        var self = frame.Player.ObjectId;
        var hasTarget = TargetQuery.TryAttackTarget(frame, out var target, out var nativeTarget, AttackRange);
        var eukrasia = IsEukrasiaActive(frame, gauge);
        var pack = hasTarget ? DungeonTrashQuery.Measure(frame, in target) : default;
        var saveDungeonTrash = dungeonSaveBurst && pack.IsDungeonTrash;
        var dyingPack = dungeonSaveBurst && pack.IsDyingPack();

        var dosisSpec = SageActionTable.Resolve(Dosis, level);
        var dyskrasiaSpec = !frame.AoeDisabled ? SageActionTable.Resolve(Dyskrasia, level) : null;
        var dyskrasiaHits = dyskrasiaSpec is { } dyskArea && CanCastBase(frame, Dyskrasia, eukrasia)
            ? CountHits(frame, frame.Player.PositionYalms, dyskArea.AoeRadiusYalms)
            : 0;
        var dyskrasiaValue = dyskrasiaSpec?.Potency * dyskrasiaHits ?? 0;
        var dosisPotency = dosisSpec?.Potency ?? 0;

        var gcdLeadMs = Math.Max(0L, frame.ExecutionWindow.GcdRemainingMs ?? 0);
        var fightRemainingMs = timeline.FightRemainingMs(timelineNowMs);
        var nextDowntimeInMs = timeline.NextDowntimeInMs(timelineNowMs);
        // 均衡时基础失衡不可用，变招按自身范围判断，即使此时已丢失主目标。
        var canUseAoeDot = (hasTarget || eukrasia) && !dyingPack && !frame.AoeDisabled && level >= EukrasianDyskrasiaLevel
            && fightRemainingMs >= MinDotLifeLowMs
            && nextDowntimeInMs >= MinDotLifeDowntimeMs
            && SageActionTable.Resolve(EukrasianDyskrasia, level) is { } eDyskArea
            && CountEnemiesNeedingStatus(frame, frame.Player.PositionYalms, eDyskArea.AoeRadiusYalms,
                EukrasianDyskrasiaStatus, DotRefreshMs + gcdLeadMs, timeline, timelineNowMs, fightRemainingMs, nextDowntimeInMs) >= 3;

        if (!hasTarget)
        {
            if (eukrasia
                && !frame.AoeDisabled
                && level >= EukrasianDyskrasiaLevel
                && CountHits(frame, frame.Player.PositionYalms, DyskrasiaRadius) >= 1
                && CastEukrasianDyskrasia(frame) is { } eDyskNoTarget)
            {
                ruleId = "sge.gcd.eukrasian-dyskrasia-finish";
                return eDyskNoTarget;
            }

            if (!eukrasia && dyskrasiaHits >= 2 && dyskrasiaValue >= dosisPotency && CanCastBase(frame, Dyskrasia, eukrasia))
            {
                ruleId = "sge.gcd.dyskrasia-aoe";
                return IntentBuild.Gcd(Dyskrasia.Key, ActionTarget.Self);
            }
            ruleId = null;
            return ResolverResult.NoDecision;
        }

        var minDotLifeMs = level >= 94 ? MinDotLife94Ms : MinDotLifeLowMs;

        var dotStatusId = DotStatusIdForLevel(level);
        var dotRemaining = dotStatusId != 0
            ? FrameQuery.OwnedStatusRemaining(frame, target.ObjectId, dotStatusId) ?? 0
            : 0;

        var maintainPrimaryDot = !dyingPack
            && (target.IsBoss == true || target.IsDummy == true || dyskrasiaHits < 3)
            && dotStatusId != 0
            && ShouldApplyDot(in target, dotRemaining, timeline, timelineNowMs, fightRemainingMs, nextDowntimeInMs, minDotLifeMs, saveDungeonTrash);
        var shouldRefreshPrimaryDot = maintainPrimaryDot && dotRemaining <= DotRefreshMs + gcdLeadMs;

        ulong secondaryDotId = 0;
        if (!dyingPack && !shouldRefreshPrimaryDot && !canUseAoeDot && dotStatusId != 0)
        {
            secondaryDotId = FindSecondaryDotTarget(
                frame, target.ObjectId, dotStatusId, gcdLeadMs, timeline, timelineNowMs, fightRemainingMs, nextDowntimeInMs, minDotLifeMs, saveDungeonTrash);
        }

        // 已处于均衡状态时优先消费掉，先打均衡失衡（3+ 目标），其次均衡注药（主目标或副目标）。
        var finishWithEukrasianDyskrasia = eukrasia && canUseAoeDot;
        var finishWithEukrasianDosis = eukrasia && !finishWithEukrasianDyskrasia;
        var eukrasianDosisTarget = shouldRefreshPrimaryDot || secondaryDotId == 0
            ? ActionTarget.ForObjectId(target.ObjectId)
            : ActionTarget.ForObjectId(secondaryDotId);

        var hasPartySupport = RaidBuffQuery.ActiveRemainingMs(frame, target.ObjectId) > 0;
        var hasPartyBuffer = RaidBuffQuery.HasPartyBuffer(frame);
        var waitingForCycleSupport = hasPartyBuffer
            && !hasPartySupport
            && frame.Encounter.CombatElapsedMs is >= 0 and var elapsed
            && ((elapsed + gcdLeadMs) % RaidBuffQuery.CycleMs) < OpenerBurstMs;
        var inTimelineBurst = timeline.HasBurstWindows
            && timeline.CurrentAllowedBurstEndMs(timelineNowMs + gcdLeadMs) is not null
            && !waitingForCycleSupport;
        var inBurstNow = hasPartySupport || inTimelineBurst;
        var nextBurstInMs = EstimateNextBurstInMs(frame, timeline, timelineNowMs, inTimelineBurst, waitingForCycleSupport, gcdLeadMs);

        // 发炎：2 层充能 40s，入团辅吃双层增伤，平时只在满层或即将满层时泄 1 层防溢出。
        var phlegmaWithinRange = FrameQuery.HitboxDistanceYalms(frame.Player, target) is not { } phlegmaDist || phlegmaDist <= PhlegmaRange;
        var phlegmaReady = !frame.AoeDisabled && TargetQuery.CanReach(frame, Phlegma.Key, target.ObjectId, phlegmaWithinRange);
        var phlegmaUsable = !eukrasia && phlegmaReady && CanCastOnTarget(frame, Phlegma, nativeTarget);
        var phlegmaState = FrameQuery.Action(frame, Phlegma.Key);
        var phlegmaCharges = phlegmaState?.CurrentCharges ?? (phlegmaUsable ? (byte)1 : (byte)0);
        var phlegmaMaxCharges = phlegmaState?.MaximumCharges ?? (byte)2;
        var phlegmaNextChargeMs = phlegmaState?.NextChargeRemainingMs ?? 0;
        var shouldCastPhlegma = phlegmaUsable && ShouldCastPhlegma(
            frame,
            in target,
            level,
            phlegmaCharges,
            phlegmaMaxCharges,
            phlegmaNextChargeMs,
            hasPartyBuffer,
            timeline,
            inBurstNow,
            nextBurstInMs,
            fightRemainingMs,
            nextDowntimeInMs);

        // 魂灵风息：90 级起 120s 直线，多目标高收益或对齐 2m 团辅；四人本残血小怪保留，单目标与注药III同威但带群抬。
        var pneumaUsable = !eukrasia && !dyingPack && level >= PneumaLevel && CanCastOnTarget(frame, Pneuma, nativeTarget);
        var pneumaSpec = pneumaUsable ? SageActionTable.Resolve(Pneuma, level) : null;
        var pneumaHits = pneumaSpec is { } pSpec ? CountPneumaHits(frame, target, pSpec) : 0;
        // 单体与注药 III 同威力，保留给治疗侧处理群伤。
        var shouldCastPneumaBurst = pneumaHits >= 2 && (inBurstNow || fightRemainingMs <= FightEndDumpMs || nextDowntimeInMs <= DowntimeDumpMs || (!hasPartyBuffer && !timeline.HasBurstWindows));
        var shouldCastPneumaAny = pneumaHits >= 2 && !shouldCastPneumaBurst && nextBurstInMs > 20_000;

        // 箭毒：蛇刺充能瞬发，2+ 目标直接碾压注药与失衡，单目标作移动瞬发与溢层/终战倾泻。
        var addersting = gauge?.Addersting ?? 0;
        var toxikonUsable = !eukrasia && addersting > 0 && CanCastOnTarget(frame, Toxikon, nativeTarget);
        var toxikonSpec = toxikonUsable ? SageActionTable.Resolve(Toxikon, level) : null;
        var toxikonHits = toxikonSpec is { } tSpec ? CountHits(frame, target.PositionYalms, tSpec.AoeRadiusYalms) : 0;
        var shouldCastToxikonValue = toxikonUsable
            && (toxikonHits >= 2 || addersting >= AdderstingCap || fightRemainingMs <= FightEndDumpMs);

        var shouldCastDyskrasiaAoe = !eukrasia && dyskrasiaHits >= 2 && dyskrasiaValue > dosisPotency && CanCastBase(frame, Dyskrasia, eukrasia);
        var canCastDosis = !eukrasia && CanCastBaseOnTarget(frame, Dosis, nativeTarget, eukrasia);
        var canCastEukrasia = !eukrasia && level >= EukrasiaLevel && (frame.Player.CurrentMp ?? 10_000u) >= 400u && CanCast(frame, Eukrasia);

        var shouldStartEukrasianDyskrasia = canCastEukrasia && canUseAoeDot;
        var shouldStartPrimaryDot = canCastEukrasia && !shouldStartEukrasianDyskrasia && shouldRefreshPrimaryDot;
        var shouldStartSecondaryDot = canCastEukrasia && !shouldStartEukrasianDyskrasia && !shouldStartPrimaryDot && secondaryDotId != 0;

        var cannotHardcast = FrameQuery.CannotHardcast(frame);
        var shouldStartMovementDot = cannotHardcast
            && canCastEukrasia
            && maintainPrimaryDot
            && dotRemaining <= DotMovementRefreshMs;
        var canCastDyskrasiaMovement = cannotHardcast
            && !eukrasia
            && dyskrasiaHits >= 1
            && CanCastBase(frame, Dyskrasia, eukrasia);

        var ctx = new DamageContext(
            frame,
            ActionTarget.ForObjectId(target.ObjectId),
            eukrasianDosisTarget,
            nativeTarget,
            finishWithEukrasianDyskrasia,
            finishWithEukrasianDosis,
            shouldCastPhlegma,
            shouldCastPneumaBurst,
            shouldStartEukrasianDyskrasia,
            shouldStartPrimaryDot,
            shouldStartSecondaryDot,
            shouldCastToxikonValue,
            shouldCastDyskrasiaAoe,
            shouldCastPneumaAny,
            canCastDosis,
            toxikonUsable,
            shouldStartMovementDot,
            canCastDyskrasiaMovement);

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
        ruleId = null;
        if (level < PsycheLevel || frame.BurstDisabled || !Ready(frame, Psyche))
            return ResolverResult.NoDecision;

        if (!TargetQuery.TryAttackTarget(frame, out var target, out var nativeTarget, AttackRange))
            return ResolverResult.NoDecision;
        if (dungeonSaveBurst && DungeonTrashQuery.Measure(frame, in target).IsDyingPack())
            return ResolverResult.NoDecision;
        if (!ActionReadyQuery.AcceptsNativeTarget(FrameQuery.Action(frame, Psyche.Key), nativeTarget))
            return ResolverResult.NoDecision;
        if (!timeline.IsBurstAllowed(timelineNowMs))
            return ResolverResult.NoDecision;

        var fightRemainingMs = timeline.FightRemainingMs(timelineNowMs);
        var nextDowntimeInMs = timeline.NextDowntimeInMs(timelineNowMs);
        if (fightRemainingMs <= 1500 || nextDowntimeInMs <= 1500)
            return ResolverResult.NoDecision;

        var hasPartySupport = RaidBuffQuery.ActiveRemainingMs(frame, target.ObjectId) > 0;
        var hasPartyBuffer = RaidBuffQuery.HasPartyBuffer(frame);
        var waitingForCycleSupport = hasPartyBuffer
            && !hasPartySupport
            && frame.Encounter.CombatElapsedMs is >= 0 and var elapsed
            && (elapsed % RaidBuffQuery.CycleMs) < OpenerBurstMs;
        var inTimelineBurst = timeline.HasBurstWindows
            && timeline.CurrentAllowedBurstEndMs(timelineNowMs) is not null
            && !waitingForCycleSupport;
        var inBurstNow = hasPartySupport || inTimelineBurst;
        if (!inBurstNow && (hasPartyBuffer || timeline.HasBurstWindows))
        {
            var nextBurstInMs = EstimateNextBurstInMs(frame, timeline, timelineNowMs, inTimelineBurst, waitingForCycleSupport);
            if (nextBurstInMs is > 0 and <= PsycheBurstPoolMs && fightRemainingMs > nextBurstInMs + 5000)
                return ResolverResult.NoDecision;
        }

        ruleId = "sge.ogcd.psyche";
        return IntentBuild.Ogcd(Psyche.Key, target: ActionTarget.ForObjectId(target.ObjectId));
    }

    private static bool ShouldCastPhlegma(
        ICombatFrame frame,
        in EntitySnapshot target,
        byte level,
        byte charges,
        byte maxCharges,
        long nextChargeMs,
        bool hasPartyBuffer,
        AcrTimelineView timeline,
        bool inBurstNow,
        long nextBurstInMs,
        long fightRemainingMs,
        long nextDowntimeInMs)
    {
        if (charges == 0)
            return false;

        if (!hasPartyBuffer && !timeline.HasBurstWindows)
            return true;

        if (frame.BurstDisabled)
            return true;

        if (inBurstNow || fightRemainingMs <= FightEndDumpMs || nextDowntimeInMs <= DowntimeDumpMs)
            return true;

        // 团辅马上就绪（如开场前 5 秒）：短暂保留双层发炎以吃满团辅，不超时溢出过多。
        if (charges >= maxCharges)
            return nextBurstInMs > PhlegmaOpenerPoolMs;

        // 团辅在 2 个 GCD 内即开启时短暂保留最后 1 层发炎以吃满团辅增伤。
        if (nextBurstInMs is > 0 and <= 5_000 && fightRemainingMs > nextBurstInMs + 5_000 && nextDowntimeInMs > nextBurstInMs + 5_000)
            return false;

        // 单层即将回满 2 层时立刻打一发防止冷却停转；或者下一个爆发 > 42s（打掉也能完整攒回 2 层）。
        if (nextChargeMs <= PhlegmaNearCapMs)
            return true;

        var spec = SageActionTable.Resolve(Phlegma, level);
        var hits = spec is { } area ? CountHits(frame, target.PositionYalms, area.AoeRadiusYalms) : 1;
        if (hits >= 3 && nextBurstInMs > 18_000)
            return true;

        return nextBurstInMs > 42_000;
    }

    private static long EstimateNextBurstInMs(
        ICombatFrame frame,
        AcrTimelineView timeline,
        long timelineNowMs,
        bool inTimelineBurst,
        bool waitingForCycleSupport,
        long queueLeadMs = 0)
    {
        if (waitingForCycleSupport && frame.Encounter.CombatElapsedMs is >= 0 and var elapsedNow)
            return OpenerBurstMs - ((elapsedNow + queueLeadMs) % RaidBuffQuery.CycleMs);

        if (timeline.HasBurstWindows)
            return inTimelineBurst ? 0 : timeline.NextAllowedBurstInMs(timelineNowMs + queueLeadMs);

        var elapsed = frame.Encounter.CombatElapsedMs is { } raw ? raw + queueLeadMs : (long?)null;
        if (elapsed is >= 0 and < OpenerBurstMs)
            return OpenerBurstMs - elapsed.Value;

        if (elapsed is >= 0)
        {
            var phase = elapsed.Value % RaidBuffQuery.CycleMs;
            var until = OpenerBurstMs - phase;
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
        long minDotLifeMs,
        bool saveDungeonTrash)
    {
        if (timeline.IsDotBlacklisted(target.DataId))
            return false;

        if (target.IsDummy == true && !timeline.HasFacts)
            return true;

        if (fightRemainingMs < minDotLifeMs || nextDowntimeInMs < MinDotLifeDowntimeMs)
            return false;

        if (dotRemaining > 0 && (fightRemainingMs <= dotRemaining || nextDowntimeInMs <= dotRemaining))
            return false;

        if (timeline.TargetDespawnMs(target.DataId) is { } despawn && despawn - timelineNowMs < minDotLifeMs)
            return false;

        if (saveDungeonTrash && target.IsBoss != true && target.IsDummy != true
            && FrameQuery.HpPercent(in target) is <= DyingDungeonTargetHpPercent)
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
        long minDotLifeMs,
        bool saveDungeonTrash)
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
            if (!ShouldApplyDot(in candidate, remaining, timeline, timelineNowMs, fightRemainingMs, nextDowntimeInMs, minDotLifeMs, saveDungeonTrash))
                continue;

            return candidate.ObjectId;
        }

        return 0;
    }

    private static int CountEnemiesNeedingStatus(
        ICombatFrame frame,
        Vector3? origin,
        float radius,
        uint statusId,
        long refreshMs,
        AcrTimelineView timeline,
        long timelineNowMs,
        long fightRemainingMs,
        long nextDowntimeInMs)
    {
        if (origin is not { } center)
            return 0;

        var circle = new AoeCircle(center, radius);
        var count = 0;
        foreach (ref readonly var entity in frame.Entities.Span)
        {
            if (!TargetQuery.CanBeHitByAoe(entity) || !circle.Contains(entity))
                continue;
            if (entity.IsBoss != true && entity.IsDummy != true && FrameQuery.HpPercent(in entity) is <= DyingTrashHpPercent)
                continue;
            if (timeline.IsDotBlacklisted(entity.DataId))
                continue;
            if (timeline.TargetDespawnMs(entity.DataId) is { } despawn && despawn - timelineNowMs < MinDotLifeLowMs)
                continue;

            var rem = FrameQuery.OwnedStatusRemaining(frame, entity.ObjectId, statusId) ?? 0;
            if (rem <= refreshMs && fightRemainingMs > rem && nextDowntimeInMs > rem)
                count++;
        }

        return count;
    }

    private static int CountPneumaHits(ICombatFrame frame, in EntitySnapshot target, in SimulatedActionSpec spec)
    {
        if (frame.Player.PositionYalms is not { } origin || target.PositionYalms is not { } targetPos)
            return 1;

        var direction = targetPos - origin;
        var facing = direction.X != 0 || direction.Z != 0
            ? MathF.Atan2(direction.X, direction.Z)
            : frame.Player.FacingRadians ?? 0f;
        var rect = new AoeRect(origin, facing, spec.AoeRadiusYalms, spec.AoeLineHalfWidthYalms);
        var count = 0;
        foreach (ref readonly var entity in frame.Entities.Span)
        {
            if (TargetQuery.CanBeHitByAoe(entity) && rect.Contains(entity))
                count++;
        }
        return Math.Max(1, count);
    }

    private static int CountHits(ICombatFrame frame, Vector3? origin, float radius) =>
        TargetQuery.CountHostileInCircle(frame.Entities.Span, origin, radius);

    private static uint DotStatusIdForLevel(byte level) => level switch
    {
        >= DosisIIILevel => EukrasianDosisIIIStatus,
        >= DosisIILevel => EukrasianDosisIIStatus,
        >= EukrasiaLevel => EukrasianDosisStatus,
        _ => 0u
    };

    private static bool CanCastBase(ICombatFrame frame, ActionCatalogEntry entry, bool eukrasia) =>
        !eukrasia && CanCast(frame, entry);

    private static bool CanCastBaseOnTarget(ICombatFrame frame, ActionCatalogEntry entry, ulong? nativeTarget, bool eukrasia) =>
        !eukrasia && CanCastOnTarget(frame, entry, nativeTarget);

    private static bool CanCastOnTarget(ICombatFrame frame, ActionCatalogEntry entry, ulong? nativeTarget) =>
        CanCast(frame, entry) && ActionReadyQuery.AcceptsNativeTarget(FrameQuery.Action(frame, entry.Key), nativeTarget);

    private readonly ref struct DamageContext
    {
        public readonly ICombatFrame Frame;
        public readonly ActionTarget PrimaryTarget;
        public readonly ActionTarget EukrasianDosisTarget;
        public readonly ulong? NativeTarget;
        public readonly bool FinishWithEukrasianDyskrasia;
        public readonly bool FinishWithEukrasianDosis;
        public readonly bool ShouldCastPhlegma;
        public readonly bool ShouldCastPneumaBurst;
        public readonly bool ShouldStartEukrasianDyskrasia;
        public readonly bool ShouldStartPrimaryDot;
        public readonly bool ShouldStartSecondaryDot;
        public readonly bool ShouldCastToxikonValue;
        public readonly bool ShouldCastDyskrasiaAoe;
        public readonly bool ShouldCastPneumaAny;
        public readonly bool CanCastDosis;
        public readonly bool CanCastToxikon;
        public readonly bool ShouldStartMovementDot;
        public readonly bool CanCastDyskrasiaMovement;

        public DamageContext(
            ICombatFrame frame,
            ActionTarget primaryTarget,
            ActionTarget eukrasianDosisTarget,
            ulong? nativeTarget,
            bool finishWithEukrasianDyskrasia,
            bool finishWithEukrasianDosis,
            bool shouldCastPhlegma,
            bool shouldCastPneumaBurst,
            bool shouldStartEukrasianDyskrasia,
            bool shouldStartPrimaryDot,
            bool shouldStartSecondaryDot,
            bool shouldCastToxikonValue,
            bool shouldCastDyskrasiaAoe,
            bool shouldCastPneumaAny,
            bool canCastDosis,
            bool canCastToxikon,
            bool shouldStartMovementDot,
            bool canCastDyskrasiaMovement)
        {
            Frame = frame;
            PrimaryTarget = primaryTarget;
            EukrasianDosisTarget = eukrasianDosisTarget;
            NativeTarget = nativeTarget;
            FinishWithEukrasianDyskrasia = finishWithEukrasianDyskrasia;
            FinishWithEukrasianDosis = finishWithEukrasianDosis;
            ShouldCastPhlegma = shouldCastPhlegma;
            ShouldCastPneumaBurst = shouldCastPneumaBurst;
            ShouldStartEukrasianDyskrasia = shouldStartEukrasianDyskrasia;
            ShouldStartPrimaryDot = shouldStartPrimaryDot;
            ShouldStartSecondaryDot = shouldStartSecondaryDot;
            ShouldCastToxikonValue = shouldCastToxikonValue;
            ShouldCastDyskrasiaAoe = shouldCastDyskrasiaAoe;
            ShouldCastPneumaAny = shouldCastPneumaAny;
            CanCastDosis = canCastDosis;
            CanCastToxikon = canCastToxikon;
            ShouldStartMovementDot = shouldStartMovementDot;
            CanCastDyskrasiaMovement = canCastDyskrasiaMovement;
        }

        public ResolverResult TryEukrasianDyskrasia() =>
            CastEukrasianDyskrasia(Frame) ?? ResolverResult.NoDecision;

        public ResolverResult TryEukrasianDosis() =>
            CastEukrasianDosis(Frame, EukrasianDosisTarget, NativeTarget) ?? ResolverResult.NoDecision;
    }
}

using System.Numerics;
using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Jobs;
using AEAssist4.Jobs.Scholar;
using static AEAssist.ACR.ScholarAI.ScholarPolicy;
using static AEAssist4.Jobs.Scholar.ScholarActions;
using static AEAssist4.Jobs.Scholar.ScholarJobFacts;

namespace AEAssist.ACR.ScholarAI;

/// <summary>学者 7.5x 零分配纯优先级输出裁决：连环计团辅对齐、埋伏之毒、以太超流倾泻、DoT、裂阵法与毁坏移动填充。</summary>
internal static class ScholarDamage
{
    private const long DotRefreshMs = 2400;
    private const long DotMovementRefreshMs = 7500;
    private const long OpenerChainMs = 5000;
    private const long MinDotLifeFightEndMs = 12_000;
    private const long MinDotLifeDowntimeMs = 9_000;
    private const int DyingTrashHpPercent = 5;
    private const int DyingSaveBurstTrashHpPercent = 25;
    private const int DissipationHealthyHp = 85;
    private const int AoeDotCutoverCount = 5;

    private static readonly PriorityRule<DamageContext>[] GcdRules =
    [
        new("sch.gcd.dot-primary", static (in ctx) =>
            ctx.ShouldRefreshPrimaryDot
                ? IntentBuild.Gcd(Dot.Key, ctx.PrimaryTarget)
                : ResolverResult.NoDecision),
        new("sch.gcd.dot-secondary", static (in ctx) =>
            ctx.HasSecondaryDotTarget
                ? IntentBuild.Gcd(Dot.Key, ActionTarget.ForObjectId(ctx.SecondaryDotTargetId))
                : ResolverResult.NoDecision),
        new("sch.gcd.art-of-war", static (in ctx) =>
            ctx.CanArtOfWar ? IntentBuild.Gcd(ArtOfWar.Key, ActionTarget.Self) : ResolverResult.NoDecision),
        new("sch.gcd.filler", static (in ctx) =>
            ctx.CanCastFiller ? IntentBuild.Gcd(Filler.Key, ctx.PrimaryTarget) : ResolverResult.NoDecision),
        new("sch.gcd.ruin2-movement", static (in ctx) =>
            ctx.CanCastRuinII ? IntentBuild.Gcd(RuinII.Key, ctx.PrimaryTarget) : ResolverResult.NoDecision),
        new("sch.gcd.dot-movement", static (in ctx) =>
            ctx.ShouldRefreshMovementDot
                ? IntentBuild.Gcd(Dot.Key, ctx.PrimaryTarget)
                : ResolverResult.NoDecision),
    ];

    public static ResolverResult Gcd(
        ICombatFrame frame,
        byte level,
        ScholarGauge? gauge,
        AcrTimelineView timeline,
        long timelineNowMs,
        bool dungeonSaveBurst,
        out string? ruleId)
    {
        var hasTarget = AttackTarget(frame, out var target, out var nativeTarget);
        var filler = ScholarActionTable.Resolve(Filler, level);
        var artOfWar = CanCast(frame, ArtOfWar) ? ScholarActionTable.Resolve(ArtOfWar, level) : null;
        var artHits = artOfWar is { } area ? CountHits(frame, frame.Player.PositionYalms, area.AoeRadiusYalms) : 0;
        var artPotency = artOfWar?.Potency * artHits ?? 0;
        var canArtOfWar = artHits >= 2 && artPotency > (filler?.Potency ?? 0);

        if (!hasTarget)
        {
            if (canArtOfWar)
            {
                ruleId = "sch.gcd.art-of-war";
                return IntentBuild.Gcd(ArtOfWar.Key, ActionTarget.Self);
            }
            ruleId = null;
            return ResolverResult.NoDecision;
        }

        var pack = DungeonTrashQuery.Measure(frame, in target);
        var holdBurstForDyingTrash = dungeonSaveBurst && pack.IsDyingPack();
        var holdLowHpTrashDot = dungeonSaveBurst && pack.IsDungeonTrash;

        var self = frame.Player.ObjectId;
        var dot = ScholarActionTable.Resolve(Dot, level);
        var dotStatusId = dot?.AppliedStatuses is { Count: > 0 } statuses ? statuses[0].StatusId : 0u;
        var dotRemaining = dotStatusId != 0
            ? FrameQuery.OwnedStatusRemaining(frame, target.ObjectId, dotStatusId) ?? 0
            : 0;

        var fightRemainingMs = timeline.FightRemainingMs(timelineNowMs);
        var nextDowntimeInMs = timeline.NextDowntimeInMs(timelineNowMs);
        // 同步后按本级每跳威力计算回本时间。满级 3/4 目标分别需 7/9 跳，5 目标直接裂阵。
        var minDotLife = MinDotLifeFightEndMs;
        var dotWorthwhile = artHits < AoeDotCutoverCount;
        if (artHits >= 3 && dot?.AppliedStatuses is { Count: > 0 } effects && effects[0].Potency > 0)
        {
            minDotLife = Math.Max(minDotLife, ((long)(artPotency / effects[0].Potency) + 1) * 3_000);
            dotWorthwhile &= minDotLife <= effects[0].DurationMs;
        }
        var maintainPrimaryDot = !holdBurstForDyingTrash
            && dotWorthwhile
            && dot.HasValue
            && ShouldApplyDot(in target, dotRemaining, timeline, timelineNowMs, fightRemainingMs, nextDowntimeInMs, minDotLife, holdLowHpTrashDot);
        var shouldRefreshPrimaryDot = maintainPrimaryDot
            && dotRemaining <= DotRefreshMs
            && CanCastOnTarget(frame, Dot, nativeTarget);

        ulong secondaryDotId = 0;
        if (!holdBurstForDyingTrash && !shouldRefreshPrimaryDot && dotWorthwhile && dotStatusId != 0 && CanCast(frame, Dot))
            secondaryDotId = FindSecondaryDotTarget(frame, target.ObjectId, dotStatusId, timeline, timelineNowMs,
                fightRemainingMs, nextDowntimeInMs, minDotLife, canArtOfWar ? AoeDotCutoverCount - 1 : 2, holdLowHpTrashDot);

        var cannotHardcast = FrameQuery.CannotHardcast(frame);
        var mp = frame.Player.CurrentMp ?? 0u;
        var conserveMpForDot = maintainPrimaryDot
            && !shouldRefreshPrimaryDot
            && dotRemaining <= 8_000
            && mp is >= 400 and < 800
            && !HasStatus(frame, self, LucidDreamingStatus);

        var canCastFiller = !conserveMpForDot && CanCastOnTarget(frame, Filler, nativeTarget);
        var canCastRuinII = cannotHardcast && !canCastFiller && !canArtOfWar && !conserveMpForDot
            && CanCastOnTarget(frame, RuinII, nativeTarget);
        var shouldRefreshMovementDot = cannotHardcast
            && !canCastRuinII
            && !canArtOfWar
            && maintainPrimaryDot
            && dotRemaining <= DotMovementRefreshMs
            && CanCastOnTarget(frame, Dot, nativeTarget);

        var ctx = new DamageContext(
            ActionTarget.ForObjectId(target.ObjectId),
            canArtOfWar,
            shouldRefreshPrimaryDot,
            secondaryDotId != 0,
            secondaryDotId,
            canCastFiller,
            canCastRuinII,
            shouldRefreshMovementDot);

        return PriorityChain.Evaluate(GcdRules, in ctx, out ruleId);
    }

    public static ResolverResult Ogcd(
        ICombatFrame frame,
        byte level,
        ScholarGauge? gauge,
        HealerPartySnapshot allies,
        bool heal,
        AcrTimelineView timeline,
        long timelineNowMs,
        bool dungeonSaveBurst,
        out string? ruleId)
    {
        var self = frame.Player.ObjectId;
        var aetherflow = gauge?.Aetherflow ?? 0;

        // 1. 以太超流：在战斗中且叠层为 0 时立即施放（回 20% MP 并补充 3 层）。
        if (frame.Encounter.InCombat == true && aetherflow == 0 && Ready(frame, Aetherflow))
        {
            ruleId = "sch.ogcd.aetherflow";
            return IntentBuild.Ogcd(Aetherflow.Key, target: ActionTarget.Self);
        }

        if (!AttackTarget(frame, out var target, out var nativeTarget))
        {
            ruleId = null;
            return ResolverResult.NoDecision;
        }

        var pack = DungeonTrashQuery.Measure(frame, in target);
        var holdBurstForDyingTrash = dungeonSaveBurst && pack.IsDyingPack();

        var fightRemainingMs = timeline.FightRemainingMs(timelineNowMs);
        var nextDowntimeInMs = timeline.NextDowntimeInMs(timelineNowMs);
        var hasPartyBuffer = RaidBuffQuery.HasPartyBuffer(frame);
        var delayOpenerChain = (hasPartyBuffer || timeline.HasBurstWindows)
            && (target.IsBoss == true || target.IsDummy == true)
            && frame.Encounter.CombatElapsedMs is >= 0 and < OpenerChainMs;

        // 2. 连环计：对齐 2m 团辅与时间轴允许爆发窗；四人本残血小怪波次保留。
        if (!frame.BurstDisabled
            && !holdBurstForDyingTrash
            && Ready(frame, ChainStratagem)
            && ActionReadyQuery.AcceptsNativeTarget(FrameQuery.Action(frame, ChainStratagem.Key), nativeTarget)
            && timeline.IsBurstAllowed(timelineNowMs)
            && fightRemainingMs > 6_000
            && nextDowntimeInMs > 6_000
            && !delayOpenerChain
            && !HasStatus(frame, target.ObjectId, ChainStratagemStatus, 2_000))
        {
            ruleId = "sch.ogcd.chain-stratagem";
            return IntentBuild.Ogcd(ChainStratagem.Key, target: ActionTarget.ForObjectId(target.ObjectId));
        }

        // 3. 埋伏之毒（92+）：在连环计触发预备后尽快打进团辅（遵循 AoE 与 DoT 黑名单控制）。
        if (!frame.BurstDisabled
            && HasStatus(frame, self, ImpactImminentStatus)
            && Ready(frame, BanefulImpaction)
            && ActionReadyQuery.AcceptsNativeTarget(FrameQuery.Action(frame, BanefulImpaction.Key), nativeTarget)
            && !timeline.IsDotBlacklisted(target.DataId)
            && fightRemainingMs > 3_000
            && nextDowntimeInMs > 3_000)
        {
            ruleId = "sch.ogcd.baneful-impaction";
            return IntentBuild.Ogcd(BanefulImpaction.Key, target: ActionTarget.ForObjectId(target.ObjectId));
        }

        var hasChainOnTarget = HasStatus(frame, target.ObjectId, ChainStratagemStatus);
        var hasPartySupport = RaidBuffQuery.ActiveRemainingMs(frame, target.ObjectId) > 0;
        var inBurstNow = hasChainOnTarget || hasPartySupport || HasStatus(frame, self, DissipationStatus);

        var aetherflowState = FrameQuery.Action(frame, Aetherflow.Key);
        var aetherflowCd = Ready(frame, Aetherflow)
            ? 0L
            : aetherflowState?.CooldownRemainingMs ?? long.MaxValue;

        var incomingHighParty = HealerThreatQuery.HasIncomingPartyDamage(frame, timeline, timelineNowMs, 10_000, out var partyImpactMs, out _, out _, TimelineEventSeverity.High);
        var reserveStackForHeal = heal && incomingHighParty && aetherflowCd > Math.Min(partyImpactMs + 1_500, 12_000) ? 1 : 0;

        // 4. 能量吸收倾泻：即将刷新以太超流前、终战/停手前、或处于连环计/团辅爆发内倾泻剩余以太超流；高压团伤前保留 1 颗豆子给罩子/不屈。
        if (aetherflow > 0
            && Ready(frame, EnergyDrain)
            && ActionReadyQuery.AcceptsNativeTarget(FrameQuery.Action(frame, EnergyDrain.Key), nativeTarget))
        {
            var dumpBeforeRefresh = aetherflowCd <= Math.Max(5_000L, aetherflow * 3_000L);
            var dumpBeforeEnd = fightRemainingMs <= 8_000 || nextDowntimeInMs <= 4_000;
            var dumpInBurst = !frame.BurstDisabled && inBurstNow && aetherflow > reserveStackForHeal;
            var dumpExcess = !heal && aetherflowCd <= 20_000;

            if (dumpBeforeRefresh || dumpBeforeEnd || dumpInBurst || dumpExcess)
            {
                ruleId = "sch.ogcd.energy-drain";
                return IntentBuild.Ogcd(EnergyDrain.Key, target: ActionTarget.ForObjectId(target.ObjectId));
            }
        }

        // 5. 转化：爆发内以太超流已耗尽、炽天未在场、小队健康且未来 20s 无高压团伤时补充 3 层以太超流进爆发。
        var avoidDissipationForThreat = heal
            && HealerThreatQuery.HasIncomingPartyDamage(frame, timeline, timelineNowMs, 20_000, out _, out var dKind, out var dSeverity, TimelineEventSeverity.Medium)
            && (dSeverity >= TimelineEventSeverity.High || dKind is TimelineEncounterEventKind.MultiHit or TimelineEncounterEventKind.Bleed);
        if (!frame.BurstDisabled
            && !holdBurstForDyingTrash
            && frame.Encounter.InCombat == true
            && level >= 60
            && aetherflow == 0
            && gauge is not { SeraphRemainingMs: > 0 }
            && !HasStatus(frame, self, SeraphismStatus)
            && aetherflowCd > 15_000
            && fightRemainingMs > 10_000
            && nextDowntimeInMs > 6_000
            && inBurstNow
            && !avoidDissipationForThreat
            && (!heal || (allies.LowestWithoutLivingDead is not { Hp: < DissipationHealthyHp } && allies.WalkingDead is null))
            && Ready(frame, Dissipation))
        {
            ruleId = "sch.ogcd.dissipation";
            return IntentBuild.Ogcd(Dissipation.Key, target: ActionTarget.Self);
        }

        ruleId = null;
        return ResolverResult.NoDecision;
    }

    private static bool ShouldApplyDot(
        in EntitySnapshot target,
        long dotRemaining,
        AcrTimelineView timeline,
        long timelineNowMs,
        long fightRemainingMs,
        long nextDowntimeInMs,
        long minDotLife,
        bool holdLowHpTrashDot)
    {
        if (timeline.IsDotBlacklisted(target.DataId))
            return false;

        if (target.IsDummy == true && !timeline.HasFacts)
            return true;

        var minUptime = minDotLife > MinDotLifeFightEndMs ? minDotLife : MinDotLifeDowntimeMs;
        if (fightRemainingMs < minDotLife || nextDowntimeInMs < minUptime)
            return false;

        if (dotRemaining > 0 && (fightRemainingMs <= dotRemaining || nextDowntimeInMs <= dotRemaining))
            return false;

        if (timeline.TargetDespawnMs(target.DataId) is { } despawn && despawn - timelineNowMs < minDotLife)
            return false;

        var dyingThreshold = holdLowHpTrashDot ? DyingSaveBurstTrashHpPercent : DyingTrashHpPercent;
        if (target.IsBoss != true && target.IsDummy != true && FrameQuery.HpPercent(in target) is { } hp && hp <= dyingThreshold)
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
        long nextDowntimeInMs,
        long minDotLife,
        int maxTargets,
        bool holdLowHpTrashDot)
    {
        Span<ulong> candidateIds = stackalloc ulong[8];
        var candidateCount = TargetSelection.Collect(frame, candidateIds);
        if (candidateCount <= 1 || candidateCount > maxTargets)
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
            if (!ShouldApplyDot(in candidate, remaining, timeline, timelineNowMs, fightRemainingMs, nextDowntimeInMs, minDotLife, holdLowHpTrashDot))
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

    private readonly ref struct DamageContext
    {
        public readonly ActionTarget PrimaryTarget;
        public readonly bool CanArtOfWar;
        public readonly bool ShouldRefreshPrimaryDot;
        public readonly bool HasSecondaryDotTarget;
        public readonly ulong SecondaryDotTargetId;
        public readonly bool CanCastFiller;
        public readonly bool CanCastRuinII;
        public readonly bool ShouldRefreshMovementDot;

        public DamageContext(
            ActionTarget primaryTarget,
            bool canArtOfWar,
            bool shouldRefreshPrimaryDot,
            bool hasSecondaryDotTarget,
            ulong secondaryDotTargetId,
            bool canCastFiller,
            bool canCastRuinII,
            bool shouldRefreshMovementDot)
        {
            PrimaryTarget = primaryTarget;
            CanArtOfWar = canArtOfWar;
            ShouldRefreshPrimaryDot = shouldRefreshPrimaryDot;
            HasSecondaryDotTarget = hasSecondaryDotTarget;
            SecondaryDotTargetId = secondaryDotTargetId;
            CanCastFiller = canCastFiller;
            CanCastRuinII = canCastRuinII;
            ShouldRefreshMovementDot = shouldRefreshMovementDot;
        }
    }
}

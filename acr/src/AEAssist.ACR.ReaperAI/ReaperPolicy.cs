using System.Numerics;
using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Jobs;
using static AEAssist4.Jobs.Reaper.ReaperActions;
using static AEAssist4.Jobs.Reaper.ReaperJobFacts;

namespace AEAssist.ACR.ReaperAI;

/// <summary>按国服 7.58 钐镰客机制、死亡烙印覆盖、魂衣/夜游魂爆发与时间轴前瞻选择零分配动作。</summary>
internal sealed class ReaperPolicy(ICombatTimeline? timelineSource = null)
{
    private const long HarpePullLeadMs = 1_400;
    private const long FightEndDumpMs = 12_000;
    private const long DowntimeDumpMs = 5_000;
    private const long DowntimeBurstHoldMs = 12_000;
    private const long UrgentProcMs = 4_500;
    private const long DeathsDesignRefreshMs = 5_500;
    private const long ProcMarginMs = 250;

    private readonly AcrTimelineView _timeline = new();
    private bool _inCombat;
    private long _combatStartSampledAtMs = long.MinValue;
    private long _trashCacheSampledAtMs = long.MinValue;
    private ulong _trashCacheSessionId;
    private ReadOnlyMemory<EntitySnapshot> _trashCacheEntities;
    private ulong _trashCacheTargetId;
    private DungeonPackMetrics _trashCacheValue;
    private long _raidCacheSampledAtMs = long.MinValue;
    private ulong _raidCacheSessionId;
    private ReadOnlyMemory<StatusSnapshot> _raidCacheStatuses;
    private ulong _raidCacheTargetId;
    private long _raidCacheRemainingMs;

    public DecisionTraceRing Trace { get; } = new(24);
    public bool TraceCapturePaused { get; set; }
    public byte Soul { get; private set; }
    public byte Shroud { get; private set; }
    public byte VoidShroud { get; private set; }
    public byte LemureShroud { get; private set; }
    public long EnshroudedRemainingMs { get; private set; }
    public long DeathsDesignRemainingMs { get; private set; }
    public long ArcaneCircleRemainingMs { get; private set; }
    public long ArcaneCircleCooldownMs { get; private set; }
    public long GluttonyCooldownMs { get; private set; }
    public uint SoulSliceCharges { get; private set; }

    public void Reset()
    {
        _timeline.Reset();
        _inCombat = false;
        _combatStartSampledAtMs = long.MinValue;
        _trashCacheSampledAtMs = long.MinValue;
        _trashCacheSessionId = 0;
        _trashCacheEntities = default;
        _trashCacheTargetId = 0;
        _trashCacheValue = default;
        _raidCacheSampledAtMs = long.MinValue;
        _raidCacheSessionId = 0;
        _raidCacheStatuses = default;
        _raidCacheTargetId = 0;
        _raidCacheRemainingMs = 0;
        Soul = 0;
        Shroud = 0;
        VoidShroud = 0;
        LemureShroud = 0;
        EnshroudedRemainingMs = 0;
        DeathsDesignRemainingMs = 0;
        ArcaneCircleRemainingMs = 0;
        ArcaneCircleCooldownMs = 0;
        GluttonyCooldownMs = 0;
        SoulSliceCharges = 0;
        Trace.Clear();
    }

    public void Observe(ICombatFrame frame)
    {
        _timeline.Refresh(timelineSource);
        var inCombat = frame.Encounter.InCombat == true;
        if (inCombat && !_inCombat)
            _combatStartSampledAtMs = frame.Header.SampledAtMs;
        else if (!inCombat)
            _combatStartSampledAtMs = long.MinValue;
        _inCombat = inCombat;

        var gauge = frame.JobGauge?.Reaper;
        Soul = gauge?.Soul ?? 0;
        Shroud = gauge?.Shroud ?? 0;
        VoidShroud = gauge?.VoidShroud ?? 0;
        LemureShroud = gauge?.LemureShroud ?? 0;
        EnshroudedRemainingMs = Math.Max(0, gauge?.EnshroudedRemainingMs ?? 0);
        DeathsDesignRemainingMs = TargetQuery.TryAttackTarget(frame, out var target, out _)
            ? Math.Max(0, RemainingOnTarget(frame, target.ObjectId, DeathsDesignStatus))
            : 0;
        ArcaneCircleRemainingMs = Math.Max(0, Remaining(frame, ArcaneCircleStatus));
        ArcaneCircleCooldownMs = Math.Max(0, FrameQuery.Action(frame, ArcaneCircle.Key)?.CooldownRemainingMs ?? 0);
        GluttonyCooldownMs = Math.Max(0, FrameQuery.Action(frame, Gluttony.Key)?.CooldownRemainingMs ?? 0);
        SoulSliceCharges = FrameQuery.Action(frame, SoulSlice.Key)?.CurrentCharges ?? 0;
    }

    public ResolverResult Pull(ICombatFrame frame, IResolverContext? context = null)
    {
        var result = PickPull(frame, context);
        RecordDecision(frame.Header.SampledAtMs, ResolverLane.Pull, "rpr-pull", in result);
        return result;
    }

    public ResolverResult Gcd(ICombatFrame frame, IResolverContext? context = null)
    {
        var result = TrySuggested(frame, ActionKind.Gcd, context, out var suggested)
            ? suggested
            : PickGcd(frame, context: context);
        RecordDecision(frame.Header.SampledAtMs, ResolverLane.Gcd, "rpr-gcd", in result);
        return result;
    }

    public ResolverResult Ogcd(ICombatFrame frame, IResolverContext? context = null)
    {
        var result = TrySuggested(frame, ActionKind.Ogcd, context, out var suggested)
            ? suggested
            : PickOgcd(frame, context: context);
        RecordDecision(frame.Header.SampledAtMs, ResolverLane.Ogcd, "rpr-ogcd", in result);
        return result;
    }

    internal void RecordDecision(long sampledAtMs, ResolverLane lane, string ruleId, in ResolverResult result)
    {
        if (!TraceCapturePaused && result.Outcome == ResolverOutcome.Execute)
            Trace.Record(sampledAtMs, lane, ruleId, result.Intent.ActionKey);
    }

    private bool TrySuggested(ICombatFrame frame, ActionKind kind, IResolverContext? context, out ResolverResult result)
    {
        result = ResolverResult.NoDecision;
        var advice = frame.AoeTargeting;
        if (frame.AoeDisabled || !advice.IsValid
            || TargetSelection.PhaseOf(frame) == TargetSelectionPhase.Countdown
            || !TryState(frame, out var level, out _)
            || FrameQuery.Action(frame, advice.ActionKey) is not
                { TargetCompatibility: ActionTargetCompatibility.Hostile, ResolvedId: > 0 and var resolvedId }
            || !TargetSelection.TryFindEntity(frame, advice.ObjectId, out var candidate)
            || !ReaperTargeting.CanAim(frame, candidate, advice.ActionKey, ReaperTargeting.MaxRangeFor(level, resolvedId)))
        {
            return false;
        }

        var decision = kind == ActionKind.Gcd
            ? PickGcd(frame, candidate, forecast: false, context: context)
            : PickOgcd(frame, candidate, context);
        if (decision.Outcome != ResolverOutcome.Execute || decision.Intent.ActionKey != advice.ActionKey)
            return false;

        result = ResolverResult.Execute(decision.Intent with { Target = ActionTarget.ForObjectId(advice.ObjectId) });
        return true;
    }

    private static ResolverResult PickPull(ICombatFrame frame, ICallbackContext? context)
    {
        if (frame.Encounter.InCombat == true
            || frame.Encounter.DutyState == DutyState.Complete
            || frame.Encounter.IsBetweenAreas == true
            || FrameQuery.IsCurrentTargetInCombat(frame)
            || !frame.ExecutionWindow.CanSubmitGcd
            || !TryState(frame, out var level, out _))
        {
            return ResolverResult.NoDecision;
        }

        var autoSoulsow = SettingQuery.ReadBoolOrDefault(context, ReaperSettings.AutoSoulsow, true);
        var countdown = frame.ExecutionWindow.PrePullOpenMs;
        if (countdown is > 0 and <= HarpePullLeadMs)
        {
            if (SettingQuery.ReadBoolOrDefault(context, ReaperSettings.CountdownPull, true)
                && !FrameQuery.CannotHardcast(frame)
                && TargetQuery.TryAttackTarget(frame, out var target, out var native, RangedRange)
                && target is ({ IsBoss: true } or { IsDummy: true })
                && ReadyOnTarget(frame, Harpe, target, FrameQuery.HitboxDistanceYalms(frame.Player, target) is <= RangedRange, native))
            {
                return IntentBuild.Gcd(Harpe.Key, ActionTarget.ForObjectId(target.ObjectId), prePull: true);
            }

            return ResolverResult.NoDecision;
        }

        if (autoSoulsow && level >= SoulsowLevel && !HasStatus(frame, SoulsowStatus)
            && Ready(frame, Soulsow))
        {
            return IntentBuild.Gcd(Soulsow.Key, ActionTarget.Self, prePull: countdown is > 0);
        }

        return ResolverResult.NoDecision;
    }

    internal byte EvaluateDesiredPositional(ICombatFrame frame, ICallbackContext? context)
    {
        if (frame.Encounter.InCombat != true
            || frame.Encounter.IsPvp == true
            || frame.Player.IsDead == true
            || HasStatus(frame, TrueNorthStatus)
            || !TargetQuery.TryAttackTarget(frame, out var target, out _)
            || target.IsDead == true
            || target.IsOmnidirectional == true)
        {
            return JobActionPositional.None;
        }

        var predicted = PickGcd(frame, context: context, forecast: true);
        if (predicted.Outcome != ResolverOutcome.Execute || predicted.Intent.Kind != ActionKind.Gcd)
            return JobActionPositional.None;

        return FrameQuery.Action(frame, predicted.Intent.ActionKey)?.ResolvedId is { } resolvedId
            ? JobActionPositional.Of(resolvedId)
            : JobActionPositional.None;
    }

    internal ResolverResult PickGcd(
        ICombatFrame frame,
        EntitySnapshot? aimedAt = null,
        bool forecast = false,
        ICallbackContext? context = null)
    {
        if (!forecast && !frame.ExecutionWindow.CanSubmitGcd)
            return ResolverResult.NoDecision;

        if (frame.Encounter.InCombat != true && !frame.IsProactiveAttack && !FrameQuery.IsCurrentTargetInCombat(frame))
            return forecast ? ResolverResult.NoDecision : PickPull(frame, context);

        if (!TryState(frame, out var level, out var gauge)
            || !TryAttackTarget(frame, aimedAt, out var target, out var native))
        {
            return ResolverResult.NoDecision;
        }

        _timeline.Refresh(timelineSource);
        var nowMs = TimelineNowMs(frame);
        var fightRemainingMs = _timeline.FightRemainingMs(nowMs);
        var downtimeInMs = _timeline.NextDowntimeInMs(nowMs);
        var fightEnding = fightRemainingMs <= FightEndDumpMs;
        var downtimeSoon = downtimeInMs is > 0 and <= DowntimeDumpMs;
        var gcdMs = GcdDuration(frame);

        var distance = FrameQuery.HitboxDistanceYalms(frame.Player, target);
        var withinGeometryMelee = distance is <= MeleeRange;
        var withinMelee = CanReach(frame, Slice, target, withinGeometryMelee);
        var withinRanged = distance is <= RangedRange;
        var moving = FrameQuery.CannotHardcast(frame);
        var hostile = ActionTarget.ForObjectId(target.ObjectId);
        var saveBurst = SettingQuery.ReadBoolOrDefault(context, ReaperSettings.DungeonSaveBurst, true);
        var pack = MeasureTrashCached(frame, target);
        var saveTrashBurst = pack.IsDungeonTrash && saveBurst;
        var packDying = saveTrashBurst && pack.IsDyingPack();
        var circleHits = frame.AoeDisabled
            ? 0
            : TargetQuery.CountHostileInCircle(frame.Entities.Span, frame.Player.PositionYalms, CircleRadius);
        var coneHits = frame.AoeDisabled
            ? 0
            : CountHostileInCone(frame, target, ConeRange, ConeHalfAngleRadians);

        var gcdLeadMs = Math.Max(0, frame.ExecutionWindow.GcdRemainingMs ?? 0);
        var nextGcdMs = forecast ? gcdLeadMs : 0;
        var arcaneCircleLeft = Remaining(frame, ArcaneCircleStatus);
        var allyRaidBuffLeft = ReadRaidBuffRemainingCached(frame, target.ObjectId);
        var inBurst = arcaneCircleLeft > nextGcdMs
            || allyRaidBuffLeft > nextGcdMs
            || _timeline.CurrentAllowedBurstEndMs(nowMs + gcdLeadMs) is not null;
        var arcaneCircleCd = ArcaneCircleCooldown(frame);

        var ddRemaining = RemainingOnTarget(frame, target.ObjectId, DeathsDesignStatus);
        var recentlyAppliedDd = FrameQuery.RecentlyUsedAction(frame, ShadowOfDeath.Key, 900)
            || FrameQuery.RecentlyUsedAction(frame, WhorlOfDeath.Key, 900);
        var enshrouded = HasStatus(frame, EnshroudedStatus) && gauge.LemureShroud > 0;

        // 1. 夜游魂化身窗口：优先完成 4 发收割 + 团契，断档时仅在足够安全的前提下补死亡烙印；
        //    消耗技不可达或移动暂缓团契时，禁止穿透到普通战技以免破坏夜游魂附体。
        if (enshrouded)
        {
            if (!packDying && ddRemaining == 0 && !recentlyAppliedDd && fightRemainingMs > 4_000
                && gauge.EnshroudedRemainingMs >= 7_000 && gauge.LemureShroud >= 2
                && PickDeathsDesign(frame, target, withinMelee, circleHits, native, forecast) is { } enshroudDd)
            {
                return GcdIntent(enshroudDd, hostile);
            }

            var communioUrgent = gauge.EnshroudedRemainingMs <= 2_500
                || fightRemainingMs <= 3_000
                || downtimeInMs is > 0 and <= 3_000;
            if (level >= CommunioLevel && !frame.AoeDisabled
                && (gauge.LemureShroud == 1 || communioUrgent)
                && (!moving || communioUrgent)
                && PickReplacement(frame, Communio, Communio, native, forecast) is { } communio
                && CanReach(frame, communio, target, withinRanged))
            {
                return GcdIntent(communio, hostile);
            }

            var reserveLastStackForCommunio = level >= CommunioLevel && !frame.AoeDisabled && gauge.LemureShroud <= 1;
            if (!reserveLastStackForCommunio)
            {
                if (coneHits >= 3
                    && PickReplacement(frame, GrimReaping, Guillotine, native, forecast) is { } grimReaping
                    && CanReach(frame, grimReaping, target, distance is <= ConeRange))
                {
                    return GcdIntent(grimReaping, hostile);
                }

                if (HasStatus(frame, EnhancedCrossReapingStatus)
                    && PickReplacement(frame, CrossReaping, Gallows, native, forecast) is { } cross
                    && CanReach(frame, cross, target, withinMelee))
                {
                    return GcdIntent(cross, hostile);
                }

                if (HasStatus(frame, EnhancedVoidReapingStatus)
                    && PickReplacement(frame, VoidReaping, Gibbet, native, forecast) is { } @void
                    && CanReach(frame, @void, target, withinMelee))
                {
                    return GcdIntent(@void, hostile);
                }

                if (PickReplacement(frame, VoidReaping, Gibbet, native, forecast) is { } defaultVoid
                    && CanReach(frame, defaultVoid, target, withinMelee))
                {
                    return GcdIntent(defaultVoid, hostile);
                }

                if (PickReplacement(frame, CrossReaping, Gallows, native, forecast) is { } defaultCross
                    && CanReach(frame, defaultCross, target, withinMelee))
                {
                    return GcdIntent(defaultCross, hostile);
                }

                if (!frame.AoeDisabled
                    && PickReplacement(frame, GrimReaping, Guillotine, native, forecast) is { } fallbackGrim
                    && CanReach(frame, fallbackGrim, target, distance is <= ConeRange))
                {
                    return GcdIntent(fallbackGrim, hostile);
                }
            }

            return PickRangedFallback(frame, target, withinRanged, native, forecast, moving,
                allowHardcastHarpe: false, allowHarvestMoon: !packDying);
        }

        // 2. 处刑人连段（暴食 96+）：不可被其他战技打断，超距时仅允许远程魔法或等待，禁止穿透普通战技。
        if (HasStatus(frame, ExecutionerStatus))
        {
            if (PreferGuillotine(frame, level, withinMelee, coneHits)
                && PickReplacement(frame, ExecutionersGuillotine, Guillotine, native, forecast) is { } execGuillotine
                && CanReach(frame, execGuillotine, target, distance is <= ConeRange))
            {
                return GcdIntent(execGuillotine, hostile);
            }

            if (HasStatus(frame, EnhancedGallowsStatus)
                && PickReplacement(frame, ExecutionersGallows, Gallows, native, forecast) is { } execGallows
                && CanReach(frame, execGallows, target, withinMelee))
            {
                return GcdIntent(execGallows, hostile);
            }

            if (HasStatus(frame, EnhancedGibbetStatus)
                && PickReplacement(frame, ExecutionersGibbet, Gibbet, native, forecast) is { } execGibbet
                && CanReach(frame, execGibbet, target, withinMelee))
            {
                return GcdIntent(execGibbet, hostile);
            }

            if (PickReplacement(frame, ExecutionersGibbet, Gibbet, native, forecast) is { } defaultExecGibbet
                && CanReach(frame, defaultExecGibbet, target, withinMelee))
            {
                return GcdIntent(defaultExecGibbet, hostile);
            }

            if (PickReplacement(frame, ExecutionersGallows, Gallows, native, forecast) is { } defaultExecGallows
                && CanReach(frame, defaultExecGallows, target, withinMelee))
            {
                return GcdIntent(defaultExecGallows, hostile);
            }

            return PickReaverOutOfMeleeFallback(frame, target, hostile, distance, withinRanged, native, forecast,
                moving, packDying, nextGcdMs, ddRemaining, recentlyAppliedDd, fightRemainingMs);
        }

        // 3. 妖异之镰（隐匿/束缚挥割/76-95 暴食）：同样先泄完以免被普通战技顶掉，超距时禁止穿透普通战技。
        if (HasStatus(frame, SoulReaverStatus))
        {
            if (PreferGuillotine(frame, level, withinMelee, coneHits)
                && PickReplacement(frame, Guillotine, Guillotine, native, forecast) is { } guillotine
                && CanReach(frame, guillotine, target, distance is <= ConeRange))
            {
                return GcdIntent(guillotine, hostile);
            }

            if (HasStatus(frame, EnhancedGallowsStatus)
                && PickReplacement(frame, Gallows, Gallows, native, forecast) is { } gallows
                && CanReach(frame, gallows, target, withinMelee))
            {
                return GcdIntent(gallows, hostile);
            }

            if (HasStatus(frame, EnhancedGibbetStatus)
                && PickReplacement(frame, Gibbet, Gibbet, native, forecast) is { } gibbet
                && CanReach(frame, gibbet, target, withinMelee))
            {
                return GcdIntent(gibbet, hostile);
            }

            if (PickReplacement(frame, Gibbet, Gibbet, native, forecast) is { } defaultGibbet
                && CanReach(frame, defaultGibbet, target, withinMelee))
            {
                return GcdIntent(defaultGibbet, hostile);
            }

            if (PickReplacement(frame, Gallows, Gallows, native, forecast) is { } defaultGallows
                && CanReach(frame, defaultGallows, target, withinMelee))
            {
                return GcdIntent(defaultGallows, hostile);
            }

            return PickReaverOutOfMeleeFallback(frame, target, hostile, distance, withinRanged, native, forecast,
                moving, packDying, nextGcdMs, ddRemaining, recentlyAppliedDd, fightRemainingMs);
        }

        // 4. 完人（Lv100 1300 威力）：先确保死亡烙印+10%在身（若完人预备即将过期、残血小怪或远离无法补烙印则立即打出）
        var perfectioLeft = Remaining(frame, PerfectioParataStatus);
        if (perfectioLeft > nextGcdMs && !frame.AoeDisabled
            && (ddRemaining > 0 || recentlyAppliedDd || packDying || fightRemainingMs <= 4_000
                || perfectioLeft <= UrgentProcMs
                || PickDeathsDesign(frame, target, withinMelee, circleHits, native, forecast) is null)
            && PickReplacement(frame, Perfectio, Communio, native, forecast) is { } perfectio
            && CanReach(frame, perfectio, target, withinRanged))
        {
            return GcdIntent(perfectio, hostile);
        }

        // 5. 死亡烙印缺失或临期续期（停手/终战前若现有时长足以覆盖余量则跳过，4 人本残血小怪跳过）
        if (!packDying && !recentlyAppliedDd && ddRemaining <= DeathsDesignRefreshMs
            && ddRemaining < fightRemainingMs && fightRemainingMs > 3_500
            && downtimeInMs > ddRemaining
            && PickDeathsDesign(frame, target, withinMelee, circleHits, native, forecast) is { } urgentDd)
        {
            return GcdIntent(urgentDd, hostile);
        }

        // 6. 大丰收（Lv88+ 720–1000 威力 + 夜游魂衣预备 + 补完）
        if (HasStatus(frame, ImmortalSacrificeStatus) && !HasStatus(frame, BloodsownCircleStatus)
            && !frame.AoeDisabled
            && ReadyOnTarget(frame, PlentifulHarvest, target, distance is <= PlentifulLineRange, native, forecast))
        {
            return GcdIntent(PlentifulHarvest, hostile);
        }

        // 7. 爆发、魂衣或暴食前提前垫满死亡烙印（最大可延长至 60s，避免长连段中途断档；4 人本残血小怪跳过）。
        if (!packDying && !recentlyAppliedDd && ddRemaining < fightRemainingMs && fightRemainingMs > 8_000
            && downtimeInMs > 12_000
            && ((!frame.BurstDisabled && arcaneCircleCd <= 4_500 && ddRemaining <= 20_000)
                || (level >= EnshroudLevel && (gauge.Shroud >= ShroudCost || HasStatus(frame, IdealHostStatus)) && ddRemaining <= 12_000)
                || (level >= GluttonyLevel && !frame.AoeDisabled && GluttonyCooldown(frame) <= 2_500 && gauge.Soul >= SoulCost && ddRemaining <= 8_000))
            && PickDeathsDesign(frame, target, withinMelee, circleHits, native, forecast) is { } preBurstDd)
        {
            return GcdIntent(preBurstDd, hostile);
        }

        // 8. 收获月（800 威力瞬发）：爆发窗、双目标顺劈、终战/停手前或脱离近战时施放；始终以 Hostile 的 HarvestMoon 键校验与提交。
        if (!packDying && HasStatus(frame, SoulsowStatus) && !frame.AoeDisabled
            && (inBurst || fightEnding || downtimeSoon || !withinMelee || circleHits >= 2)
            && IsHarvestMoonReady(frame, native, forecast)
            && CanReach(frame, HarvestMoon, target, withinRanged))
        {
            return IntentBuild.Gcd(HarvestMoon.Key, hostile);
        }

        // 9. 灵魂切割 / 灵魂钐割（+50 灵魂）：防溢出同时在 2 分钟爆发前短暂留 1 层；4 人本小怪双充能满层/临溢出交 1 留 1。
        if (gauge.Soul <= SoulCap - SoulActionGain)
        {
            var useSoulScythe = level >= SoulScytheLevel && circleHits >= 3;
            var soulAction = FrameQuery.Action(frame, useSoulScythe ? SoulScythe.Key : SoulSlice.Key);
            var nearCap = NearChargeCap(soulAction, 6_000);
            var gluttonyNeedsSoul = level >= GluttonyLevel && !frame.AoeDisabled
                && FrameQuery.ActionReadySoon(frame, Gluttony.Key, 2_500)
                && gauge.Soul < SoulCost;
            var poolSoulCharge = !frame.BurstDisabled && !fightEnding && !downtimeSoon
                && !inBurst && arcaneCircleCd <= 15_000 && !nearCap && !gluttonyNeedsSoul;
            var saveTrashSoulCharge = saveTrashBurst && soulAction is { MaximumCharges: > 1 } && !nearCap;

            if (!poolSoulCharge && !saveTrashSoulCharge)
            {
                if (useSoulScythe && Ready(frame, SoulScythe, forecast: forecast))
                    return SelfGcd(SoulScythe);
                if (ReadyOnTarget(frame, SoulSlice, target, withinMelee, native, forecast))
                    return GcdIntent(SoulSlice, hostile);
            }
        }

        // 10. 常规 1-2-3 单体与 1-2 范围连击
        if (PickCombo(frame, level, target, withinMelee, circleHits, native, forecast) is { } comboAction)
            return GcdIntent(comboAction, hostile);

        // 11. 脱离近战范围或原生不可达时的远程填充
        return PickRangedFallback(frame, target, withinRanged, native, forecast, moving,
            allowHardcastHarpe: true, allowHarvestMoon: !packDying);
    }

    internal ResolverResult PickOgcd(ICombatFrame frame, EntitySnapshot? aimedAt = null, ICallbackContext? context = null)
    {
        if (frame.Encounter.InCombat != true || !TryState(frame, out var level, out var gauge))
            return ResolverResult.NoDecision;

        // 1. 浴血需要附近有可攻击的敌人。
        if (frame.AutoMitigationEnabled && FrameQuery.HpPercent(frame.Player) is <= 65
            && level >= BloodbathLevel && Ready(frame, Bloodbath) && HasNearbyHostile(frame))
            return SelfOgcd(Bloodbath);

        if (!TryAttackTarget(frame, aimedAt, out var target, out var native))
            return ResolverResult.NoDecision;

        _timeline.Refresh(timelineSource);
        var nowMs = TimelineNowMs(frame);
        var fightRemainingMs = _timeline.FightRemainingMs(nowMs);
        var downtimeInMs = _timeline.NextDowntimeInMs(nowMs);
        var fightEnding = fightRemainingMs <= FightEndDumpMs;
        var downtimeSoon = downtimeInMs is > 0 and <= DowntimeDumpMs;
        var downtimeBurstHold = downtimeInMs is > 0 and <= DowntimeBurstHoldMs;
        var timelineBurstHold = IsTimelineBurstHeld(nowMs, fightRemainingMs);

        var distance = FrameQuery.HitboxDistanceYalms(frame.Player, target);
        var withinGeometryMelee = distance is <= MeleeRange;
        var withinMelee = CanReach(frame, Slice, target, withinGeometryMelee);
        var withinRanged = distance is <= RangedRange;
        var hostile = ActionTarget.ForObjectId(target.ObjectId);
        var saveBurst = SettingQuery.ReadBoolOrDefault(context, ReaperSettings.DungeonSaveBurst, true);
        var pack = MeasureTrashCached(frame, target);
        var packDying = pack.IsDungeonTrash && saveBurst && pack.IsDyingPack();
        var circleHits = frame.AoeDisabled
            ? 0
            : TargetQuery.CountHostileInCircle(frame.Entities.Span, frame.Player.PositionYalms, CircleRadius);
        var coneHits = frame.AoeDisabled
            ? 0
            : CountHostileInCone(frame, target, ConeRange, ConeHalfAngleRadians);

        var arcaneCircleLeft = Remaining(frame, ArcaneCircleStatus);
        var allyRaidBuffLeft = ReadRaidBuffRemainingCached(frame, target.ObjectId);
        var inBurst = arcaneCircleLeft > 0
            || allyRaidBuffLeft > 0
            || _timeline.CurrentAllowedBurstEndMs(nowMs) is not null;
        var arcaneCircleCd = ArcaneCircleCooldown(frame);
        var ddRemaining = RemainingOnTarget(frame, target.ObjectId, DeathsDesignStatus);
        var enshrouded = HasStatus(frame, EnshroudedStatus);

        // 2. 夜游魂附体期间能力技：祭牲（Lv92+）、夜游魂切割/钐割（虚空魂 >= 2）、神秘环与爆发药
        if (enshrouded)
        {
            if (!frame.AoeDisabled && HasStatus(frame, OblatioStatus)
                && PickReplacement(frame, Sacrificium, Gluttony, native) is { } sacrificium
                && CanReach(frame, sacrificium, target, withinRanged))
            {
                return OgcdIntent(sacrificium, hostile);
            }

            if (gauge.VoidShroud >= VoidShroudCost)
            {
                if (coneHits >= 3
                    && PickReplacement(frame, LemuresScythe, GrimSwathe, native) is { } lemureScythe
                    && CanReach(frame, lemureScythe, target, distance is <= ConeRange))
                {
                    return OgcdIntent(lemureScythe, hostile);
                }

                if (PickReplacement(frame, LemuresSlice, BloodStalk, native) is { } lemureSlice
                    && CanReach(frame, lemureSlice, target, withinMelee))
                {
                    return OgcdIntent(lemureSlice, hostile);
                }
            }

            if (!frame.BurstDisabled && !packDying && !timelineBurstHold && !downtimeBurstHold
                && fightRemainingMs > 10_000 && level >= ArcaneCircleLevel
                && !PartyBuffOverlapQuery.HasOtherPartyMemberBuff(frame, ArcaneCircleStatus)
                && Ready(frame, ArcaneCircle))
            {
                return SelfOgcd(ArcaneCircle);
            }

            if (ShouldDrinkPotion(frame, target, withinMelee, arcaneCircleLeft, inBurst, context))
                return IntentBuild.Potion(Potion.Key);

            return ResolverResult.NoDecision;
        }

        // 3. 神秘环（120s 团辅）：死亡烙印就绪后开启，与队友双数分钟团辅同步（4 人本残血小怪保留）
        if (!frame.BurstDisabled && !packDying && !timelineBurstHold && !downtimeBurstHold
            && fightRemainingMs > 10_000 && (ddRemaining > 0 || fightEnding)
            && level >= ArcaneCircleLevel
            && !PartyBuffOverlapQuery.HasOtherPartyMemberBuff(frame, ArcaneCircleStatus)
            && Ready(frame, ArcaneCircle))
        {
            return SelfOgcd(ArcaneCircle);
        }

        // 4. 爆发药（可选设置）
        if (ShouldDrinkPotion(frame, target, withinMelee, arcaneCircleLeft, inBurst, context))
            return IntentBuild.Potion(Potion.Key);

        var hasReaverOrExecutioner = HasStatus(frame, SoulReaverStatus) || HasStatus(frame, ExecutionerStatus);
        var hasPerfectio = HasStatus(frame, PerfectioParataStatus);
        var nextAllowedBurst = _timeline.HasBurstWindows && !_timeline.IsBurstAllowed(nowMs)
            ? _timeline.NextAllowedBurstInMs(nowMs)
            : long.MaxValue;

        // 5. 夜游魂衣：不与妖异之镰/处刑人/完人预备冲突；支持团辅前 3.5s 提前进魂衣打双附体（4 人本残血小怪保留）。
        var idealHostExpiring = HasStatus(frame, IdealHostStatus) && Remaining(frame, IdealHostStatus) <= 6_000;
        if (!packDying && level >= EnshroudLevel && !hasReaverOrExecutioner && !hasPerfectio
            && (withinMelee || circleHits > 0)
            && (ddRemaining >= 9_000 || fightEnding || downtimeSoon || idealHostExpiring)
            && Ready(frame, Enshroud))
        {
            if (HasStatus(frame, IdealHostStatus))
                return SelfOgcd(Enshroud);

            if (gauge.Shroud >= ShroudCost)
            {
                var preBurstEnshroud = !frame.BurstDisabled && !timelineBurstHold && !downtimeBurstHold
                    && arcaneCircleCd is > 0 and <= 3_500 && ddRemaining >= 10_000
                    && !HasStatus(frame, BloodsownCircleStatus) && !HasStatus(frame, ImmortalSacrificeStatus);
                var poolShroudForBurst = !frame.BurstDisabled && !fightEnding && !downtimeSoon
                    && (arcaneCircleCd <= 22_000 || nextAllowedBurst <= 22_000);

                if (inBurst || preBurstEnshroud || fightEnding || downtimeSoon
                    || gauge.Shroud >= 80 || !poolShroudForBurst)
                {
                    return SelfOgcd(Enshroud);
                }
            }
        }

        // 6. 暴食（60s CD）：授予 2 层处刑人/妖异之镰，仅在近战或有效扇形目标范围内施放，避免远程触发后被勾刃顶掉（4 人本残血小怪保留）
        if (!packDying && level >= GluttonyLevel && !frame.AoeDisabled
            && !hasReaverOrExecutioner && !hasPerfectio && !HasStatus(frame, OblatioStatus)
            && (withinMelee || coneHits >= 3)
            && gauge.Soul >= SoulCost
            && (gauge.Shroud <= ShroudCap - 20 || fightEnding)
            && (ddRemaining >= 5_500 || fightEnding || downtimeSoon)
            && ReadyOnTarget(frame, Gluttony, target, withinRanged, native))
        {
            var holdForArcaneCircle = !frame.BurstDisabled && !inBurst && !fightEnding
                && arcaneCircleCd <= 2_500 && gauge.Soul < SoulCap;
            if (!holdForArcaneCircle && (!timelineBurstHold || inBurst || fightEnding || arcaneCircleCd > 10_000))
                return OgcdIntent(Gluttony, hostile);
        }

        // 7. 隐匿挥割 / 绞决爪 / 缢杀爪 / 束缚挥割：防止灵魂溢出并尽量对齐团辅
        if (level >= BloodStalkLevel && !hasReaverOrExecutioner && !hasPerfectio
            && gauge.Soul >= SoulCost
            && (gauge.Shroud <= ShroudCap - 10 || fightEnding)
            && (ddRemaining > 0 || fightEnding))
        {
            var gluttonyCd = GluttonyCooldown(frame);
            var gluttonySoon = level >= GluttonyLevel && !frame.AoeDisabled && gluttonyCd <= 4_500;
            var poolSoulForBurst = !frame.BurstDisabled && !fightEnding && !downtimeSoon
                && (arcaneCircleCd <= 18_000 || nextAllowedBurst <= 18_000);

            if ((!gluttonySoon || gauge.Soul >= SoulCap || fightEnding)
                && (gauge.Soul >= 90 || inBurst || fightEnding || downtimeSoon
                    || (gluttonyCd > 8_000 && (!poolSoulForBurst || gauge.Soul >= 80))))
            {
                var hasUnveiled = HasStatus(frame, EnhancedGibbetStatus) || HasStatus(frame, EnhancedGallowsStatus);
                if (coneHits >= (hasUnveiled ? 4 : 3)
                    && ReadyOnTarget(frame, GrimSwathe, target, distance is <= ConeRange, native))
                {
                    return OgcdIntent(GrimSwathe, hostile);
                }

                if (HasStatus(frame, EnhancedGallowsStatus)
                    && PickReplacement(frame, UnveiledGallows, BloodStalk, native) is { } unveiledGallows
                    && CanReach(frame, unveiledGallows, target, withinMelee))
                {
                    return OgcdIntent(unveiledGallows, hostile);
                }

                if (HasStatus(frame, EnhancedGibbetStatus)
                    && PickReplacement(frame, UnveiledGibbet, BloodStalk, native) is { } unveiledGibbet
                    && CanReach(frame, unveiledGibbet, target, withinMelee))
                {
                    return OgcdIntent(unveiledGibbet, hostile);
                }

                if (ReadyOnTarget(frame, BloodStalk, target, withinMelee, native))
                    return OgcdIntent(BloodStalk, hostile);
            }
        }

        return ResolverResult.NoDecision;
    }

    private static bool PreferGuillotine(ICombatFrame frame, byte level, bool withinMelee, int coneHits)
    {
        // 被迫离开近战时仍可用 8y 扇形消耗已有层数，避免被勾刃等普通战技取消。
        if (!withinMelee)
            return coneHits > 0;

        // 94 级起三目标断首为 600（处刑人 780），强化身位单体为 620（处刑人 820）。
        var enhanced = level >= PotencyMastery3Level
            && (HasStatus(frame, EnhancedGibbetStatus) || HasStatus(frame, EnhancedGallowsStatus));
        return coneHits >= (enhanced ? 4 : 3);
    }

    private static ActionCatalogEntry? PickDeathsDesign(
        ICombatFrame frame,
        EntitySnapshot target,
        bool withinMelee,
        int circleHits,
        ulong? native,
        bool forecast)
    {
        if (circleHits >= 3 && Ready(frame, WhorlOfDeath, forecast: forecast))
            return WhorlOfDeath;

        return ReadyOnTarget(frame, ShadowOfDeath, target, withinMelee, native, forecast)
            ? ShadowOfDeath
            : null;
    }

    private static ActionCatalogEntry? PickCombo(
        ICombatFrame frame,
        byte level,
        EntitySnapshot target,
        bool withinMelee,
        int circleHits,
        ulong? native,
        bool forecast)
    {
        var combo = frame.Player.Combo is { RemainingMs: > 0 } active ? active.LastActionId : 0;
        if (!frame.AoeDisabled && circleHits >= 2
            && combo == SpinningScytheId
            && Ready(frame, NightmareScythe, forecast: forecast))
        {
            return NightmareScythe;
        }

        var aoeComboThreshold = level >= PotencyMastery3Level ? 4 : level >= InfernalSliceLevel ? 3 : 2;
        if (!frame.AoeDisabled && circleHits >= aoeComboThreshold && Ready(frame, SpinningScythe, forecast: forecast))
            return SpinningScythe;

        if (combo == WaxingSliceId && ReadyOnTarget(frame, InfernalSlice, target, withinMelee, native, forecast))
            return InfernalSlice;

        if (combo == SliceId && ReadyOnTarget(frame, WaxingSlice, target, withinMelee, native, forecast))
            return WaxingSlice;

        return ReadyOnTarget(frame, Slice, target, withinMelee, native, forecast)
            ? Slice
            : null;
    }

    private static ResolverResult PickReaverOutOfMeleeFallback(
        ICombatFrame frame,
        EntitySnapshot target,
        ActionTarget hostile,
        float? distance,
        bool withinRanged,
        ulong? native,
        bool forecast,
        bool moving,
        bool packDying,
        long nextGcdMs,
        long ddRemaining,
        bool recentlyAppliedDd,
        long fightRemainingMs)
    {
        var perfectioLeft = Remaining(frame, PerfectioParataStatus);
        if (perfectioLeft > nextGcdMs && !frame.AoeDisabled
            && (ddRemaining > 0 || recentlyAppliedDd || packDying || fightRemainingMs <= 4_000 || perfectioLeft <= UrgentProcMs)
            && PickReplacement(frame, Perfectio, Communio, native, forecast) is { } perfectio
            && CanReach(frame, perfectio, target, withinRanged))
        {
            return GcdIntent(perfectio, hostile);
        }

        if (HasStatus(frame, ImmortalSacrificeStatus) && !HasStatus(frame, BloodsownCircleStatus)
            && !frame.AoeDisabled
            && ReadyOnTarget(frame, PlentifulHarvest, target, distance is <= PlentifulLineRange, native, forecast))
        {
            return GcdIntent(PlentifulHarvest, hostile);
        }

        return PickRangedFallback(frame, target, withinRanged, native, forecast, moving,
            allowHardcastHarpe: false, allowHarvestMoon: !packDying);
    }

    private static ResolverResult PickRangedFallback(
        ICombatFrame frame,
        EntitySnapshot target,
        bool withinRanged,
        ulong? native,
        bool forecast,
        bool moving,
        bool allowHardcastHarpe = true,
        bool allowHarvestMoon = true)
    {
        var hostile = ActionTarget.ForObjectId(target.ObjectId);
        if (allowHarvestMoon && HasStatus(frame, SoulsowStatus) && !frame.AoeDisabled
            && IsHarvestMoonReady(frame, native, forecast)
            && CanReach(frame, HarvestMoon, target, withinRanged))
        {
            return IntentBuild.Gcd(HarvestMoon.Key, hostile);
        }

        if ((!moving && allowHardcastHarpe || HasStatus(frame, EnhancedHarpeStatus))
            && ReadyOnTarget(frame, Harpe, target, withinRanged, native, forecast))
        {
            return GcdIntent(Harpe, hostile);
        }

        return ResolverResult.NoDecision;
    }

    private static bool IsHarvestMoonReady(ICombatFrame frame, ulong? native, bool forecast)
    {
        if (Ready(frame, HarvestMoon, native, forecast))
            return true;

        var soulsowState = FrameQuery.Action(frame, Soulsow.Key);
        if (ActionReadyQuery.TryReadyResolved(soulsowState, Soulsow, frame.AoeDisabled, out var current)
            && current == HarvestMoonId
            && ActionReadyQuery.AcceptsNativeTarget(soulsowState, native))
        {
            return true;
        }

        return forecast && ActionReadyQuery.TryReadyByResolved(
                soulsowState,
                Soulsow,
                Math.Max(0, frame.ExecutionWindow.GcdRemainingMs ?? 0),
                frame.AoeDisabled,
                out var future,
                native)
            && future == HarvestMoonId;
    }

    private static ActionCatalogEntry? PickReplacement(
        ICombatFrame frame,
        in ActionCatalogEntry replacement,
        in ActionCatalogEntry baseAction,
        ulong? native = null,
        bool forecast = false)
    {
        if (Ready(frame, replacement, native, forecast))
            return replacement;

        if (replacement.CanonicalId == baseAction.CanonicalId
            || replacement.TargetCompatibility != baseAction.TargetCompatibility)
        {
            return null;
        }

        var state = FrameQuery.Action(frame, baseAction.Key);
        if (ActionReadyQuery.TryReadyResolved(state, baseAction, frame.AoeDisabled, out var current)
            && current == replacement.CanonicalId
            && ActionReadyQuery.AcceptsNativeTarget(state, native))
        {
            return baseAction;
        }

        if (forecast && ActionReadyQuery.TryReadyByResolved(
                state,
                baseAction,
                Math.Max(0, frame.ExecutionWindow.GcdRemainingMs ?? 0),
                frame.AoeDisabled,
                out var future,
                native)
            && future == replacement.CanonicalId)
        {
            return baseAction;
        }

        return null;
    }

    private static bool ShouldDrinkPotion(
        ICombatFrame frame,
        EntitySnapshot target,
        bool withinMelee,
        long arcaneCircleLeft,
        bool inBurst,
        ICallbackContext? context) =>
        !frame.BurstDisabled
        && withinMelee
        && target is ({ IsBoss: true } or { IsDummy: true })
        && SettingQuery.ReadBoolOrDefault(context, ReaperSettings.Potion, false)
        && (arcaneCircleLeft > 12_000
            || (inBurst
                && frame.Encounter.CombatElapsedMs is >= 0 and { } ms
                && (ms % RaidBuffQuery.CycleMs) is <= 25_000 or >= 115_000))
        && FrameQuery.ActionReady(frame, Potion.Key);

    private static bool NearChargeCap(ActionStateSnapshot? action, long horizonMs) =>
        action is { CurrentCharges: { } charges, MaximumCharges: > 1 and { } max }
        && (charges >= max || charges == max - 1 && action.Value.NextChargeRemainingMs is > 0 and { } next && next <= horizonMs);

    private static int CountHostileInCone(ICombatFrame frame, EntitySnapshot target, float range, float halfAngleRadians)
    {
        if (frame.Player.PositionYalms is not { } origin || target.PositionYalms is not { } targetPos)
            return 0;

        var direction = targetPos - origin;
        var facing = direction.X != 0 || direction.Z != 0
            ? MathF.Atan2(direction.X, direction.Z)
            : frame.Player.FacingRadians ?? float.NaN;
        if (float.IsNaN(facing))
            return 0;

        var cone = new AoeCone(origin, facing, range, halfAngleRadians);
        var count = 0;
        foreach (ref readonly var entity in frame.Entities.Span)
        {
            if (TargetQuery.CanBeHitByAoe(entity) && cone.Contains(entity))
                count++;
        }

        return count;
    }

    private static bool HasNearbyHostile(ICombatFrame frame)
    {
        if (frame.Player.PositionYalms is not { } origin)
            return false;

        return TargetQuery.CountHostileInCircle(frame.Entities.Span, origin, CircleRadius) > 0;
    }

    private long TimelineNowMs(ICombatFrame frame)
    {
        if (frame.Encounter.InCombat != true)
            return 0;
        if (frame.Encounter.CombatElapsedMs is { } elapsed)
            return Math.Max(0, elapsed);

        return _combatStartSampledAtMs != long.MinValue
            ? Math.Max(0, frame.Header.SampledAtMs - _combatStartSampledAtMs)
            : 0;
    }

    private bool IsTimelineBurstHeld(long nowMs, long fightRemainingMs)
    {
        if (!_timeline.HasBurstWindows || _timeline.IsBurstAllowed(nowMs))
            return false;

        var nextIn = _timeline.NextAllowedBurstInMs(nowMs);
        return nextIn <= 35_000 && (fightRemainingMs == long.MaxValue || fightRemainingMs > nextIn + 10_000);
    }

    private static long ArcaneCircleCooldown(ICombatFrame frame) =>
        FrameQuery.Action(frame, ArcaneCircle.Key) is { IsUnlocked: true, CooldownRemainingMs: { } ms }
            ? ms
            : ArcaneCircleRecastMs;

    private static long GluttonyCooldown(ICombatFrame frame) =>
        FrameQuery.Action(frame, Gluttony.Key) is { IsUnlocked: true, CooldownRemainingMs: { } ms }
            ? ms
            : GluttonyRecastMs;

    internal static bool TryState(ICombatFrame frame, out byte level, out ReaperGauge gauge)
    {
        gauge = frame.JobGauge?.Reaper ?? default;
        return RoutineGuard.TryActiveLevel(frame, JobId.Reaper, MinLevel, MaxLevel, out level)
            && frame.JobGauge?.Reaper is not null;
    }

    internal static bool Ready(ICombatFrame frame, in ActionCatalogEntry action, ulong? native = null, bool forecast = false)
    {
        var state = FrameQuery.Action(frame, action.Key);
        if (ActionReadyQuery.TryReadyResolved(state, action, frame.AoeDisabled, out var current)
            && (action.RequiresReplacementResolution || current == action.CanonicalId)
            && ActionReadyQuery.AcceptsNativeTarget(state, native))
        {
            return true;
        }

        return forecast && ActionReadyQuery.TryReadyByResolved(
                state,
                action,
                Math.Max(0, frame.ExecutionWindow.GcdRemainingMs ?? 0),
                frame.AoeDisabled,
                out var future,
                native)
            && (action.RequiresReplacementResolution || future == action.CanonicalId);
    }

    private static bool ReadyOnTarget(
        ICombatFrame frame,
        in ActionCatalogEntry action,
        EntitySnapshot? target,
        bool withinRange,
        ulong? native = null,
        bool forecast = false) =>
        Ready(frame, action, native, forecast) && CanReach(frame, action, target, withinRange);

    private static bool CanReach(ICombatFrame frame, in ActionCatalogEntry action, EntitySnapshot? target, bool withinRange) =>
        action.TargetCompatibility == ActionTargetCompatibility.Self
        || (target is { } enemy
            && (enemy.IsHostile == true || FrameQuery.Action(frame, action.Key)?.NativeAcceptedTargetObjectId == enemy.ObjectId)
            && TargetQuery.CanReach(frame, action.Key, enemy.ObjectId, withinRange));

    private DungeonPackMetrics MeasureTrashCached(ICombatFrame frame, in EntitySnapshot target)
    {
        if (_trashCacheSampledAtMs == frame.Header.SampledAtMs
            && _trashCacheSessionId == frame.Header.RuntimeSessionId
            && _trashCacheTargetId == target.ObjectId
            && _trashCacheEntities.Equals(frame.Entities))
        {
            return _trashCacheValue;
        }

        var metrics = DungeonTrashQuery.Measure(frame, target);
        _trashCacheSampledAtMs = frame.Header.SampledAtMs;
        _trashCacheSessionId = frame.Header.RuntimeSessionId;
        _trashCacheTargetId = target.ObjectId;
        _trashCacheEntities = frame.Entities;
        _trashCacheValue = metrics;
        return metrics;
    }

    private long ReadRaidBuffRemainingCached(ICombatFrame frame, ulong targetObjectId)
    {
        if (_raidCacheSampledAtMs == frame.Header.SampledAtMs
            && _raidCacheSessionId == frame.Header.RuntimeSessionId
            && _raidCacheTargetId == targetObjectId
            && _raidCacheStatuses.Equals(frame.Statuses))
        {
            return _raidCacheRemainingMs;
        }

        var remaining = RaidBuffQuery.ActiveRemainingMs(frame, targetObjectId, excludePlayerSource: true);
        _raidCacheSampledAtMs = frame.Header.SampledAtMs;
        _raidCacheSessionId = frame.Header.RuntimeSessionId;
        _raidCacheTargetId = targetObjectId;
        _raidCacheStatuses = frame.Statuses;
        _raidCacheRemainingMs = remaining;
        return remaining;
    }

    private static bool TryAttackTarget(ICombatFrame frame, EntitySnapshot? aimedAt, out EntitySnapshot target, out ulong? native)
    {
        if (aimedAt is not { } candidate)
            return TargetQuery.TryAttackTarget(frame, out target, out native);

        target = candidate;
        native = candidate.IsHostile == true ? null : candidate.ObjectId;
        return true;
    }

    private static long GcdDuration(ICombatFrame frame) =>
        frame.ExecutionWindow.GcdDurationMs is > 0 and { } ms ? ms : 2_500;

    internal static bool HasStatus(ICombatFrame frame, uint statusId) =>
        FrameQuery.Status(frame, frame.Player.ObjectId, statusId) is { RemainingMs: null or > 0, SourceObjectId: var src }
        && src == frame.Player.ObjectId;

    private static long Remaining(ICombatFrame frame, uint statusId) =>
        FrameQuery.OwnedStatusRemaining(frame, frame.Player.ObjectId, statusId) ?? 0;

    private static long RemainingOnTarget(ICombatFrame frame, ulong targetObjectId, uint statusId) =>
        FrameQuery.OwnedStatusRemaining(frame, targetObjectId, statusId) ?? 0;

    private static ResolverResult GcdIntent(in ActionCatalogEntry action, ActionTarget hostile) =>
        IntentBuild.Gcd(action.Key, action.TargetCompatibility == ActionTargetCompatibility.Self ? ActionTarget.Self : hostile);

    private static ResolverResult SelfGcd(in ActionCatalogEntry action) =>
        IntentBuild.Gcd(action.Key, ActionTarget.Self);

    private static ResolverResult OgcdIntent(in ActionCatalogEntry action, ActionTarget hostile) =>
        IntentBuild.Ogcd(action.Key, target: action.TargetCompatibility == ActionTargetCompatibility.Self ? ActionTarget.Self : hostile);

    private static ResolverResult SelfOgcd(in ActionCatalogEntry action) =>
        IntentBuild.Ogcd(action.Key, target: ActionTarget.Self);
}

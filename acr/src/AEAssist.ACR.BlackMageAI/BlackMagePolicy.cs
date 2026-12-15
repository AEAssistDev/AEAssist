using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using static AEAssist4.Jobs.BlackMage.BlackMageActions;
using static AEAssist4.Jobs.BlackMage.BlackMageJobFacts;

namespace AEAssist.ACR.BlackMageAI;

/// <summary>国服 7.58 黑魔法师跨帧运行态、共享前瞻查询与 GCD/oGCD 入口调度。</summary>
internal sealed class BlackMagePolicy(ICombatTimeline? timelineSource = null)
{
    private const long TransposeEffectGraceMs = 800;
    private const long IceMpRestorePendingMs = 2_500;

    private readonly AcrTimelineView _timeline = new();
    private readonly MotionStateTracker _motion = new();
    private bool _inCombat;
    private long _combatStartSampledAtMs = long.MinValue;
    private byte _lastUmbralHearts;
    private uint? _lastCastActionId;
    private long _lastCastRemainingMs = long.MaxValue;
    private long _iceMpRestorePendingUntilMs = long.MinValue;
    private long _transposePendingUntilMs = long.MinValue;
    private FrameSliceMemo<EntitySnapshot, DungeonPackMetrics> _packMemo;
    private FrameSliceMemo<StatusSnapshot, long> _raidMemo;

    /// <summary>重置跨帧运行态与单帧缓存。</summary>
    public void Reset()
    {
        _timeline.Reset();
        _motion.Reset();
        _inCombat = false;
        _combatStartSampledAtMs = long.MinValue;
        _lastUmbralHearts = 0;
        _lastCastActionId = null;
        _lastCastRemainingMs = long.MaxValue;
        _iceMpRestorePendingUntilMs = long.MinValue;
        _transposePendingUntilMs = long.MinValue;
        _packMemo.Reset();
        _raidMemo.Reset();
    }

    /// <summary>在每帧更新时观测战斗状态、咏唱回蓝事件、移动防抖与时间轴。</summary>
    public void Observe(ICombatFrame frame)
    {
        _timeline.Refresh(timelineSource);
        var inCombat = frame.Encounter.InCombat == true;
        if (inCombat && !_inCombat)
            _combatStartSampledAtMs = frame.Header.SampledAtMs;
        else if (!inCombat)
            _combatStartSampledAtMs = long.MinValue;
        _inCombat = inCombat;

        var gauge = frame.JobGauge?.BlackMage;
        var nowMs = frame.Header.SampledAtMs;
        var mp = frame.Player.CurrentMp;
        var ui = gauge?.UmbralIceStacks ?? 0;
        var uh = gauge?.UmbralHearts ?? 0;
        if (gauge is not { InUmbralIce: true })
            _transposePendingUntilMs = long.MinValue;

        if (gauge is not { InUmbralIce: true } || ui < ElementStackCap || mp >= 9_000)
        {
            _iceMpRestorePendingUntilMs = long.MinValue;
        }
        else if ((uh >= UmbralHeartCap && _lastUmbralHearts < UmbralHeartCap)
            || (_lastCastActionId is { } prevCast
                && (prevCast == BlizzardIV.CanonicalId || prevCast == Freeze.CanonicalId)
                && frame.Player.IsCasting != true
                && _lastCastRemainingMs <= 500)
            || (frame.Player.IsCasting != true && HasIceMpRestoreEvent(frame)))
        {
            _iceMpRestorePendingUntilMs = nowMs + IceMpRestorePendingMs;
        }

        _lastUmbralHearts = uh;
        _lastCastActionId = frame.Player.IsCasting == true ? frame.Player.CastActionId : null;
        _lastCastRemainingMs = frame.Player.IsCasting == true
            ? frame.Player.CastRemainingMs ?? long.MaxValue
            : long.MaxValue;

        _motion.Observe(frame, TryAttackTarget(frame, null, out _, out _));
    }

    /// <summary>评估脱战拉怪前的星灵移位/灵极魂维持决策。</summary>
    public ResolverResult Pull(ICombatFrame frame, IResolverContext? context = null)
    {
        var result = PickPull(frame, context);
        TrackTransposePending(frame, in result);
        return result;
    }

    /// <summary>评估当前帧 GCD 动作。</summary>
    public ResolverResult Gcd(ICombatFrame frame, IResolverContext? context = null) =>
        Gcd(frame, context, out _);

    /// <summary>评估当前帧 GCD 动作并输出命中的稳定规则标识。</summary>
    public ResolverResult Gcd(ICombatFrame frame, IResolverContext? context, out string? matchedRuleId)
    {
        var result = TrySuggested(frame, ActionKind.Gcd, context, out var suggested, out matchedRuleId)
            ? suggested
            : PickGcd(frame, aimedAt: null, circleHits: null, forecast: false, context: context, ignoreWorldMaxCastTime: false, out matchedRuleId);
        TrackTransposePending(frame, in result);
        return result;
    }

    /// <summary>评估当前帧 oGCD 动作。</summary>
    public ResolverResult Ogcd(ICombatFrame frame, IResolverContext? context = null) =>
        Ogcd(frame, context, out _);

    /// <summary>评估当前帧 oGCD 动作并输出命中的稳定规则标识。</summary>
    public ResolverResult Ogcd(ICombatFrame frame, IResolverContext? context, out string? matchedRuleId)
    {
        var result = TrySuggested(frame, ActionKind.Ogcd, context, out var suggested, out matchedRuleId)
            ? suggested
            : PickOgcd(frame, aimedAt: null, circleHits: null, context: context, out matchedRuleId);
        TrackTransposePending(frame, in result);
        return result;
    }

    /// <summary>在不可正常织入但允许空闲能力技时评估脱战/移动空闲 oGCD 动作。</summary>
    public ResolverResult IdleOgcd(ICombatFrame frame, IResolverContext? context = null) =>
        IdleOgcd(frame, context, out _);

    /// <summary>在不可正常织入但允许空闲能力技时评估脱战/移动空闲 oGCD 动作并输出规则标识。</summary>
    public ResolverResult IdleOgcd(ICombatFrame frame, IResolverContext? context, out string? matchedRuleId)
    {
        var result = PickOgcd(frame, aimedAt: null, circleHits: null, context: context, out matchedRuleId);
        if (result.Outcome != ResolverOutcome.Execute || !result.Intent.AllowIdleOgcd)
        {
            matchedRuleId = null;
            return ResolverResult.NoDecision;
        }

        TrackTransposePending(frame, in result);
        return result;
    }

    /// <summary>路由 GCD 决策与目标前瞻评估至 <see cref="BlackMageGcdRules.Evaluate"/>。</summary>
    internal ResolverResult PickGcd(
        ICombatFrame frame,
        EntitySnapshot? aimedAt = null,
        int? circleHits = null,
        bool forecast = false,
        IResolverContext? context = null,
        bool ignoreWorldMaxCastTime = false) =>
        PickGcd(frame, aimedAt, circleHits, forecast, context, ignoreWorldMaxCastTime, out _);

    internal ResolverResult PickGcd(
        ICombatFrame frame,
        EntitySnapshot? aimedAt,
        int? circleHits,
        bool forecast,
        IResolverContext? context,
        bool ignoreWorldMaxCastTime,
        out string? matchedRuleId)
    {
        if ((!forecast && !frame.ExecutionWindow.CanSubmitGcd) || !TryState(frame, out var level, out var gauge))
        {
            matchedRuleId = null;
            return ResolverResult.NoDecision;
        }

        var ctx = new BlackMageContext(
            frame,
            context,
            this,
            level,
            in gauge,
            forecast,
            ignoreWorldMaxCastTime,
            isOgcd: false,
            aimedAt,
            circleHits);
        return BlackMageGcdRules.Evaluate(in ctx, out matchedRuleId);
    }

    /// <summary>路由 oGCD 决策与目标前瞻评估至 <see cref="BlackMageOgcdRules.Evaluate"/>。</summary>
    internal ResolverResult PickOgcd(
        ICombatFrame frame,
        EntitySnapshot? aimedAt = null,
        int? circleHits = null,
        IResolverContext? context = null) =>
        PickOgcd(frame, aimedAt, circleHits, context, out _);

    internal ResolverResult PickOgcd(
        ICombatFrame frame,
        EntitySnapshot? aimedAt,
        int? circleHits,
        IResolverContext? context,
        out string? matchedRuleId)
    {
        if (!TryState(frame, out var level, out var gauge))
        {
            matchedRuleId = null;
            return ResolverResult.NoDecision;
        }

        var ctx = new BlackMageContext(
            frame,
            context,
            this,
            level,
            in gauge,
            forecast: false,
            ignoreWorldMaxCastTime: false,
            isOgcd: true,
            aimedAt,
            circleHits);
        return BlackMageOgcdRules.Evaluate(in ctx, out matchedRuleId);
    }

    private void TrackTransposePending(ICombatFrame frame, in ResolverResult result)
    {
        if (result.Outcome == ResolverOutcome.Execute
            && result.Intent.ActionKey == Transpose.Key
            && frame.JobGauge?.BlackMage is { UmbralIceStacks: > 0 })
        {
            _transposePendingUntilMs = frame.Header.SampledAtMs + TransposeEffectGraceMs;
        }
    }

    private bool TrySuggested(
        ICombatFrame frame,
        ActionKind kind,
        IResolverContext? context,
        out ResolverResult result,
        out string? matchedRuleId)
    {
        result = ResolverResult.NoDecision;
        matchedRuleId = null;
        var advice = frame.AoeTargeting;
        if (frame.AoeDisabled || !advice.IsValid
            || TargetSelection.PhaseOf(frame) == TargetSelectionPhase.Countdown
            || FrameQuery.Action(frame, advice.ActionKey) is not { TargetCompatibility: ActionTargetCompatibility.Hostile }
            || !TargetSelection.TryFindEntity(frame, advice.ObjectId, out var candidate)
            || !BlackMageTargeting.CanAim(frame, candidate, advice.ActionKey))
            return false;

        var decision = kind == ActionKind.Gcd
            ? PickGcd(frame, candidate, circleHits: null, forecast: false, context: context, ignoreWorldMaxCastTime: false, out matchedRuleId)
            : PickOgcd(frame, candidate, circleHits: null, context: context, out matchedRuleId);
        if (decision.Outcome != ResolverOutcome.Execute || decision.Intent.ActionKey != advice.ActionKey)
        {
            matchedRuleId = null;
            return false;
        }

        result = ResolverResult.Execute(decision.Intent with { Target = ActionTarget.ForObjectId(advice.ObjectId) });
        return true;
    }

    private static ResolverResult PickPull(ICombatFrame frame, IResolverContext? context)
    {
        if (!TryState(frame, out var level, out var gauge)
            || frame.Encounter.InCombat == true
            || TargetSelection.PhaseOf(frame) == TargetSelectionPhase.Countdown
            || frame.Player.IsDead == true
            || frame.Encounter.IsBetweenAreas == true
            || frame.Encounter.DutyState == DutyState.Complete
            || !ReadBoolSetting(context, BlackMageSettings.AutoUmbralSoul))
            return ResolverResult.NoDecision;

        if (gauge.InAstralFire)
        {
            if ((level >= UmbralSoulLevel
                    || (level >= TransposeLevel && level < UmbralSoulLevel && frame.Player.CurrentMp < 9_000))
                && (frame.ExecutionWindow.CanSubmitOgcd || frame.ExecutionWindow.CanSubmitIdleOgcd)
                && Ready(frame, Transpose))
                return ResolverResult.Execute(IntentBuild.Ogcd(Transpose.Key, target: ActionTarget.Self).Intent with { AllowIdleOgcd = true });
        }

        if (gauge.InUmbralIce && level >= UmbralSoulLevel)
        {
            if ((gauge.UmbralIceStacks < ElementStackCap
                    || (level >= BlizzardIVLevel && gauge.UmbralHearts < UmbralHeartCap)
                    || frame.Player.CurrentMp < MaxMp)
                && frame.ExecutionWindow.CanSubmitGcd
                && Ready(frame, UmbralSoul))
                return IntentBuild.Gcd(UmbralSoul.Key, ActionTarget.Self);
        }

        return ResolverResult.NoDecision;
    }

    internal AcrTimelineView RefreshTimeline()
    {
        _timeline.Refresh(timelineSource);
        return _timeline;
    }

    internal long GetRaidBuffRemainingMs(ICombatFrame frame, ulong targetObjectId) =>
        FrameMemo.GetRaidBuffRemainingMs(ref _raidMemo, frame, targetObjectId, excludePlayerSource: true);

    internal long TargetLostDurationMs(ICombatFrame frame) => _motion.TargetLostDurationMs(frame);

    internal bool IsSettled(ICombatFrame frame, long durationMs) => _motion.IsSettled(frame, durationMs);

    internal bool IsIceMpPending(ICombatFrame frame, in BlackMageGauge gauge) =>
        gauge.UmbralIceStacks >= ElementStackCap
        && frame.Header.SampledAtMs <= _iceMpRestorePendingUntilMs;

    internal bool IsTransposeEffectPending(ICombatFrame frame, byte level, in BlackMageGauge gauge, bool iceMpPending)
    {
        if (!gauge.InUmbralIce)
            return false;
        if (frame.Header.SampledAtMs <= _transposePendingUntilMs)
            return true;
        return (gauge.UmbralIceStacks >= ElementStackCap || (level < BlizzardIIILevel && frame.Player.CurrentMp >= 9_000))
            && (frame.Player.CurrentMp >= 9_000 || iceMpPending)
            && FrameQuery.Action(frame, Transpose.Key) is { CooldownDurationMs: > 0, CooldownRemainingMs: > 0 } tr
            && tr.CooldownDurationMs - tr.CooldownRemainingMs <= TransposeEffectGraceMs;
    }

    internal void ComputeDungeonPackMetrics(
        ICombatFrame frame,
        in EntitySnapshot target,
        bool isDungeonTrash,
        bool saveBurst,
        out int aliveCombatEnemies,
        out int packAvgHpPercent,
        out int targetHpPercent,
        out bool hasHealthyPack,
        out bool packDying)
    {
        if (isDungeonTrash && saveBurst)
        {
            var metrics = MeasurePack(frame, in target);
            aliveCombatEnemies = metrics.AliveCombatEnemies;
            packAvgHpPercent = (int)metrics.PackAvgHpPercent;
            targetHpPercent = (int)metrics.TargetHpPercent;
            hasHealthyPack = (aliveCombatEnemies >= 3 && packAvgHpPercent >= 35)
                || (aliveCombatEnemies >= 2 && packAvgHpPercent >= 55)
                || (aliveCombatEnemies == 1 && targetHpPercent >= 65);
            packDying = !hasHealthyPack;
            return;
        }

        targetHpPercent = FrameQuery.HpPercent(target) ?? 100;
        aliveCombatEnemies = 1;
        packAvgHpPercent = 100;
        hasHealthyPack = true;
        packDying = false;
    }

    private DungeonPackMetrics MeasurePack(ICombatFrame frame, in EntitySnapshot target)
    {
        if (!DungeonTrashQuery.IsDungeonTrash(frame, in target))
            return new(false, 0, 100f, 100f);

        return FrameMemo.GetDungeonPack(ref _packMemo, frame, in target);
    }

    internal long TimelineNowMs(ICombatFrame frame)
    {
        if (frame.Encounter.InCombat != true)
            return 0;
        if (frame.Encounter.CombatElapsedMs is { } elapsed)
            return Math.Max(0, elapsed);
        return _combatStartSampledAtMs != long.MinValue
            ? Math.Max(0, frame.Header.SampledAtMs - _combatStartSampledAtMs)
            : 0;
    }

    internal bool IsTimelineBurstHeld(long nowMs, long fightRemainingMs)
    {
        if (!_timeline.HasBurstWindows || _timeline.IsBurstAllowed(nowMs))
            return false;
        var nextIn = _timeline.NextAllowedBurstInMs(nowMs);
        return nextIn <= 35_000 && (fightRemainingMs == long.MaxValue || fightRemainingMs > nextIn + 10_000);
    }

    /// <summary>读取布尔设置项；未配置时返回默认值。</summary>
    internal static bool ReadBoolSetting(ICallbackContext? context, string key, bool fallback = true) =>
        SettingQuery.ReadBoolOrDefault(context, key, fallback);

    /// <summary>校验当前帧职业、等级与黑魔法师量谱是否可用。</summary>
    internal static bool TryState(ICombatFrame frame, out byte level, out BlackMageGauge gauge)
    {
        gauge = frame.JobGauge?.BlackMage ?? default;
        return RoutineGuard.TryActiveLevel(frame, JobId.BlackMage, MinLevel, MaxLevel, out level)
            && frame.JobGauge?.BlackMage is not null;
    }

    /// <summary>统一检查技能就绪、AoE 禁用与原生目标准入（可选前瞻 GCD 窗）。</summary>
    internal static bool Ready(ICombatFrame frame, ActionCatalogEntry action, ulong? native = null, bool forecast = false)
    {
        var state = FrameQuery.Action(frame, action.Key);
        if (ActionReadyQuery.TryReadyResolved(state, action, frame.AoeDisabled, out var current)
            && current == action.CanonicalId && ActionReadyQuery.AcceptsNativeTarget(state, native))
            return true;
        return forecast && ActionReadyQuery.TryReadyByResolved(state, action,
            Math.Max(0, frame.ExecutionWindow.GcdRemainingMs ?? 0), frame.AoeDisabled, out var future, native)
            && future == action.CanonicalId;
    }

    internal static bool TryAttackTarget(ICombatFrame frame, EntitySnapshot? aimedAt, out EntitySnapshot target, out ulong? native)
    {
        if (aimedAt is not { } candidate)
        {
            if (!TargetQuery.TryAttackTarget(frame, out target, out native, AttackRange)
                || !TargetQuery.CanReach(frame, Blizzard.Key, target, AttackRange))
            {
                target = default;
                native = null;
                return false;
            }

            return true;
        }

        target = candidate;
        native = candidate.IsHostile == true ? null : candidate.ObjectId;
        return TargetQuery.CanReach(frame, Blizzard.Key, target, AttackRange);
    }

    internal static int CircleHits(ICombatFrame frame, in EntitySnapshot target, int? circleHits) =>
        frame.AoeDisabled ? 1 : circleHits ?? TargetQuery.CountHostileInCircle(frame.Entities.Span, target.PositionYalms, SplashRadius);

    internal static ActionCatalogEntry? ThunderFor(byte level, int hits)
    {
        if (hits >= 3 && level >= ThunderIILevel)
            return level >= HighThunderIILevel ? HighThunderII : level >= ThunderIVLevel ? ThunderIV : ThunderII;
        if (hits >= 2 && level >= ThunderIVLevel)
            return level >= HighThunderIILevel ? HighThunderII : ThunderIV;
        if (level >= HighThunderLevel)
            return HighThunder;
        if (level >= ThunderIIILevel)
            return ThunderIII;
        return level >= ThunderLevel ? Thunder : null;
    }

    internal static ActionCatalogEntry? PolyglotFor(byte level, bool cleave2)
    {
        if (cleave2 && level >= FoulLevel)
            return Foul;
        if (level >= XenoglossyLevel)
            return Xenoglossy;
        return level >= FoulLevel ? Foul : null;
    }

    internal static long ThunderDotRemainingMs(ICombatFrame frame, ulong targetId)
    {
        long best = 0;
        Check(frame, targetId, HighThunderStatus, ref best);
        Check(frame, targetId, ThunderIIIStatus, ref best);
        Check(frame, targetId, ThunderStatus, ref best);
        Check(frame, targetId, HighThunderIIStatus, ref best);
        Check(frame, targetId, ThunderIVStatus, ref best);
        Check(frame, targetId, ThunderIIStatus, ref best);
        return best;

        static void Check(ICombatFrame f, ulong tid, uint statusId, ref long currentMax)
        {
            if (FrameQuery.OwnedStatusRemaining(f, tid, statusId) is { } left && left > currentMax)
                currentMax = left;
        }
    }

    internal static bool HasStatus(ICombatFrame frame, uint status) =>
        FrameQuery.Status(frame, frame.Player.ObjectId, status) is { SourceObjectId: var source }
        && source == frame.Player.ObjectId;

    private static bool HasIceMpRestoreEvent(ICombatFrame frame)
    {
        var events = frame.Events.Events.Span;
        var playerId = frame.Player.ObjectId;
        for (var i = 0; i < events.Length; i++)
        {
            ref readonly var e = ref events[i];
            if (e.Kind == CombatEventKind.ActionEffect
                && e.ErrorCode == ErrorCode.None
                && e.ActorObjectId == playerId
                && (e.ActionId == BlizzardIV.CanonicalId || e.ActionId == Freeze.CanonicalId))
                return true;
        }
        return false;
    }
}

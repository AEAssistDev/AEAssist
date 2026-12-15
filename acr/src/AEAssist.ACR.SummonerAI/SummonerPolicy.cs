using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using static AEAssist4.Jobs.Summoner.SummonerActions;
using static AEAssist4.Jobs.Summoner.SummonerJobFacts;

namespace AEAssist.ACR.SummonerAI;

/// <summary>召唤师跨帧运行态、时间轴视图与公共帧查询；决策细节委托给 GCD/oGCD 优先级规则表。</summary>
internal sealed class SummonerPolicy(ICombatTimeline? timelineSource = null)
{
    internal const long FightEndDumpMs = 12_000;
    internal const long DowntimeDumpMs = 5_000;
    internal const long UrgentProcMs = 4_500;
    internal const long UrgentAttunementMs = 3_500;
    internal const long DemiDowntimeHoldMs = 8_500;

    private readonly AcrTimelineView _timeline = new();
    private bool _inCombat;
    private long _combatStartSampledAtMs = long.MinValue;
    private FrameSliceMemo<EntitySnapshot, DungeonPackMetrics> _packMemo;
    private FrameSliceMemo<StatusSnapshot, long> _raidMemo;

    internal AcrTimelineView Timeline => _timeline;

    public void Reset()
    {
        _timeline.Reset();
        _inCombat = false;
        _combatStartSampledAtMs = long.MinValue;
        _packMemo.Reset();
        _raidMemo.Reset();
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
    }

    public ResolverResult Gcd(ICombatFrame frame, ICallbackContext? context, out string? matchedRuleId) =>
        TrySuggested(frame, ActionKind.Gcd, context, out var suggested, out matchedRuleId)
            ? suggested
            : PickGcd(frame, out matchedRuleId, context: context);

    public ResolverResult Ogcd(ICombatFrame frame, ICallbackContext? context, out string? matchedRuleId) =>
        TrySuggested(frame, ActionKind.Ogcd, context, out var suggested, out matchedRuleId)
            ? suggested
            : PickOgcd(frame, out matchedRuleId, context: context);

    public ResolverResult IdleOgcd(ICombatFrame frame, ICallbackContext? context, out string? matchedRuleId)
    {
        var result = PickOgcd(frame, out matchedRuleId, context: context);
        if (result.Outcome == ResolverOutcome.Execute && result.Intent.AllowIdleOgcd)
            return result;
        matchedRuleId = null;
        return ResolverResult.NoDecision;
    }

    private bool TrySuggested(ICombatFrame frame, ActionKind kind, ICallbackContext? context,
        out ResolverResult result, out string? matchedRuleId)
    {
        result = ResolverResult.NoDecision;
        matchedRuleId = null;
        var advice = frame.AoeTargeting;
        if (frame.AoeDisabled || !advice.IsValid
            || TargetSelection.PhaseOf(frame) == TargetSelectionPhase.Countdown
            || FrameQuery.Action(frame, advice.ActionKey) is not { TargetCompatibility: ActionTargetCompatibility.Hostile }
            || !TargetSelection.TryFindEntity(frame, advice.ObjectId, out var candidate)
            || !SummonerTargeting.CanAim(frame, candidate, advice.ActionKey))
            return false;

        var decision = kind == ActionKind.Gcd
            ? PickGcd(frame, out var innerRuleId, candidate, context: context)
            : PickOgcd(frame, out innerRuleId, candidate, context: context);
        if (decision.Outcome != ResolverOutcome.Execute || decision.Intent.ActionKey != advice.ActionKey)
            return false;

        result = ResolverResult.Execute(decision.Intent with { Target = ActionTarget.ForObjectId(advice.ObjectId) });
        matchedRuleId = innerRuleId;
        return true;
    }

    internal ResolverResult PickGcd(ICombatFrame frame, out string? matchedRuleId, EntitySnapshot? aimedAt = null,
        int? circleHits5 = null, int? circleHits8 = null, bool forecast = false, ICallbackContext? context = null)
    {
        if ((!forecast && !frame.ExecutionWindow.CanSubmitGcd) || !TryState(frame, out var level, out var gauge))
        {
            matchedRuleId = null;
            return ResolverResult.NoDecision;
        }

        var ctx = SummonerContext.ForGcd(
            frame, this, level, gauge, aimedAt, circleHits5, circleHits8, forecast, context);
        return SummonerGcdRules.Evaluate(in ctx, out matchedRuleId);
    }

    internal ResolverResult PickOgcd(ICombatFrame frame, out string? matchedRuleId, EntitySnapshot? aimedAt = null,
        int? circleHits5 = null, int? circleHits8 = null, ICallbackContext? context = null)
    {
        if (!TryState(frame, out var level, out var gauge) || frame.Encounter.InCombat != true
            || !TryAttackTarget(frame, aimedAt, out var target, out var native))
        {
            matchedRuleId = null;
            return ResolverResult.NoDecision;
        }

        var ctx = SummonerContext.ForOgcd(
            frame, this, level, gauge, target, native, circleHits5, circleHits8, context);
        return SummonerOgcdRules.Evaluate(in ctx, out matchedRuleId);
    }

    internal void RefreshTimeline() => _timeline.Refresh(timelineSource);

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

    internal long EffectiveSearingLightCooldown(long rawSearingCd, long nowMs, long fightRemainingMs)
    {
        if (!IsTimelineBurstHeld(nowMs, fightRemainingMs))
            return rawSearingCd;
        return Math.Max(rawSearingCd, _timeline.NextAllowedBurstInMs(nowMs));
    }

    internal DungeonPackMetrics MeasurePack(ICombatFrame frame, in EntitySnapshot target)
    {
        if (!DungeonTrashQuery.IsDungeonTrash(frame, in target))
            return new(false, 0, 100f, 100f);

        return FrameMemo.GetDungeonPack(ref _packMemo, frame, in target);
    }

    internal long GetRaidBuffRemainingMs(ICombatFrame frame, ulong targetObjectId) =>
        FrameMemo.GetRaidBuffRemainingMs(ref _raidMemo, frame, targetObjectId, excludePlayerSource: true);

    internal static bool TryState(ICombatFrame frame, out byte level, out SummonerGauge gauge)
    {
        gauge = frame.JobGauge?.Summoner ?? default;
        return RoutineGuard.TryActiveLevel(frame, JobId.Summoner, MinLevel, MaxLevel, out level)
            && frame.JobGauge?.Summoner is not null;
    }

    internal static bool Ready(ICombatFrame frame, in ActionCatalogEntry action, ulong? native = null, bool forecast = false)
    {
        var state = FrameQuery.Action(frame, action.Key);
        if (ActionReadyQuery.TryReadyResolved(state, action, frame.AoeDisabled, out var current)
            && current == action.CanonicalId && ActionReadyQuery.AcceptsNativeTarget(state, native))
            return true;
        return forecast && ActionReadyQuery.TryReadyByResolved(state, action,
            Math.Max(0, frame.ExecutionWindow.GcdRemainingMs ?? 0), frame.AoeDisabled, out var future, native)
            && future == action.CanonicalId;
    }

    internal static bool TryReadyResolvedAny(ICombatFrame frame, in ActionCatalogEntry action, ulong? native, bool forecast, out uint resolvedId)
    {
        var state = FrameQuery.Action(frame, action.Key);
        if (ActionReadyQuery.TryReadyResolved(state, action, frame.AoeDisabled, out resolvedId)
            && ActionReadyQuery.AcceptsNativeTarget(state, native))
            return true;
        return forecast && ActionReadyQuery.TryReadyByResolved(state, action,
            Math.Max(0, frame.ExecutionWindow.GcdRemainingMs ?? 0), frame.AoeDisabled, out resolvedId, native);
    }

    internal static bool TryAttackTarget(ICombatFrame frame, EntitySnapshot? aimedAt, out EntitySnapshot target, out ulong? native)
    {
        if (aimedAt is not { } candidate)
        {
            if (!TargetQuery.TryAttackTarget(frame, out target, out native, AttackRange)
                || !TargetQuery.CanReach(frame, Ruin.Key, target.ObjectId,
                    FrameQuery.HitboxDistanceYalms(frame.Player, target) is not > AttackRange))
            {
                target = default;
                native = null;
                return false;
            }

            return true;
        }

        target = candidate;
        native = candidate.IsHostile == true ? null : candidate.ObjectId;
        return TargetQuery.CanReach(frame, Ruin.Key, target.ObjectId,
            FrameQuery.HitboxDistanceYalms(frame.Player, target) is not > AttackRange);
    }

    internal static bool IsDyingDungeonBoss(ICombatFrame frame, in EntitySnapshot target, in DungeonPackMetrics pack,
        long fightRemainingMs, bool saveBurst) =>
        saveBurst
        && frame.Encounter.IsDungeon == true
        && fightRemainingMs == long.MaxValue
        && target.IsDummy != true
        && !pack.IsDungeonTrash
        && FrameQuery.HpPercent(target) is <= 5;

    internal static bool CanReachMelee(ICombatFrame frame, in EntitySnapshot target) =>
        TargetQuery.CanReach(frame, CrimsonStrike.Key, target, MeleeRange);

    internal static int CircleHits(ICombatFrame frame, in EntitySnapshot target, float radius, int? presetHits) =>
        frame.AoeDisabled ? 1 : presetHits ?? TargetQuery.CountHostileInCircle(frame.Entities.Span, target.PositionYalms, radius);

    internal static long DemiCooldown(ICombatFrame frame)
    {
        if (FrameQuery.Action(frame, SummonSolarBahamut.Key) is { IsUnlocked: true, CooldownRemainingMs: { } solarMs })
            return Math.Max(0, solarMs);
        if (FrameQuery.Action(frame, SummonBahamut.Key) is { IsUnlocked: true, CooldownRemainingMs: { } bahamutMs })
            return Math.Max(0, bahamutMs);
        if (FrameQuery.Action(frame, DreadwyrmTrance.Key) is { IsUnlocked: true, CooldownRemainingMs: { } tranceMs })
            return Math.Max(0, tranceMs);
        if (FrameQuery.Action(frame, Aethercharge.Key) is { IsUnlocked: true, CooldownRemainingMs: { } chargeMs })
            return Math.Max(0, chargeMs);
        return DemiRecastMs;
    }

    internal static long SearingLightCooldown(ICombatFrame frame) =>
        FrameQuery.Action(frame, SearingLight.Key) is { IsUnlocked: true, CooldownRemainingMs: { } ms }
            ? ms : SearingLightRecastMs;

    internal static long Remaining(ICombatFrame frame, uint status) =>
        FrameQuery.OwnedStatusRemaining(frame, frame.Player.ObjectId, status) ?? 0;

    internal static bool HasStatus(ICombatFrame frame, uint status) =>
        FrameQuery.Status(frame, frame.Player.ObjectId, status) is { SourceObjectId: var source }
        && source == frame.Player.ObjectId;

    internal static ResolverResult SelfGcd(in ActionCatalogEntry action) => IntentBuild.Gcd(action.Key, ActionTarget.Self);
    internal static ResolverResult Hit(in ActionCatalogEntry action) => IntentBuild.Gcd(action.Key);
    internal static ResolverResult SelfOgcd(in ActionCatalogEntry action, bool allowIdle = false) =>
        ResolverResult.Execute(IntentBuild.Ogcd(action.Key, target: ActionTarget.Self).Intent with { AllowIdleOgcd = allowIdle });
    internal static ResolverResult Strike(in ActionCatalogEntry action) => IntentBuild.Ogcd(action.Key);
}

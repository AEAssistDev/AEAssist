using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using static AEAssist4.Jobs.Pictomancer.PictomancerActions;
using static AEAssist4.Jobs.Pictomancer.PictomancerJobFacts;

namespace AEAssist.ACR.PictomancerAI;

/// <summary>绘灵法师跨帧运行态、时间轴视图与公共帧查询；决策细节委托给 GCD/oGCD 优先级规则表。</summary>
internal sealed class PictomancerPolicy(ICombatTimeline? timelineSource = null)
{
    internal const long CreatureReserveMs = 28_000;
    internal const long PortraitReserveMs = 48_000;
    internal const long MadeenReserveMs = 72_000;
    internal const long WeaponReserveMs = 16_000;
    internal const long PaletteReserveMs = 12_000;
    internal const long OpeningWindowMs = 12_000;
    internal const long FightEndDumpMs = 12_000;
    internal const long DowntimeDumpMs = 4_500;
    internal const long UrgentProcMs = 4_500;
    internal const long TrashStarrySettledMs = 1_500;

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

    public ResolverResult Ogcd(ICombatFrame frame, ICallbackContext? context, MotionStateTracker? motion, out string? matchedRuleId) =>
        TrySuggested(frame, ActionKind.Ogcd, context, out var suggested, out matchedRuleId, motion)
            ? suggested
            : PickOgcd(frame, out matchedRuleId, context: context, motion: motion);

    public ResolverResult IdleOgcd(ICombatFrame frame, ICallbackContext? context, MotionStateTracker? motion, out string? matchedRuleId)
    {
        var result = PickOgcd(frame, out matchedRuleId, context: context, motion: motion);
        if (result.Outcome == ResolverOutcome.Execute && result.Intent.AllowIdleOgcd)
            return result;
        matchedRuleId = null;
        return ResolverResult.NoDecision;
    }

    private bool TrySuggested(ICombatFrame frame, ActionKind kind, ICallbackContext? context,
        out ResolverResult result, out string? matchedRuleId, MotionStateTracker? motion = null)
    {
        result = ResolverResult.NoDecision;
        matchedRuleId = null;
        var advice = frame.AoeTargeting;
        if (frame.AoeDisabled || !advice.IsValid
            || TargetSelection.PhaseOf(frame) == TargetSelectionPhase.Countdown
            || FrameQuery.Action(frame, advice.ActionKey) is not { TargetCompatibility: ActionTargetCompatibility.Hostile }
            || !TargetSelection.TryFindEntity(frame, advice.ObjectId, out var candidate)
            || !PictomancerTargeting.CanAim(frame, candidate, advice.ActionKey))
            return false;

        var decision = kind == ActionKind.Gcd
            ? PickGcd(frame, out matchedRuleId, candidate, context: context)
            : PickOgcd(frame, out matchedRuleId, candidate, context: context, motion: motion);
        if (decision.Outcome != ResolverOutcome.Execute || decision.Intent.ActionKey != advice.ActionKey)
        {
            matchedRuleId = null;
            return false;
        }

        result = ResolverResult.Execute(decision.Intent with { Target = ActionTarget.ForObjectId(advice.ObjectId) });
        return true;
    }

    internal ResolverResult PickGcd(ICombatFrame frame, out string? matchedRuleId, EntitySnapshot? aimedAt = null,
        int? circleHits = null, bool forecast = false, ICallbackContext? context = null)
    {
        if ((!forecast && !frame.ExecutionWindow.CanSubmitGcd) || !TryState(frame, out var level, out var gauge))
        {
            matchedRuleId = null;
            return ResolverResult.NoDecision;
        }

        var ctx = PictomancerContext.ForGcd(
            frame, this, level, gauge, aimedAt, circleHits, forecast, context);
        return PictomancerGcdRules.Evaluate(in ctx, out matchedRuleId);
    }

    internal ResolverResult PickOgcd(ICombatFrame frame, out string? matchedRuleId, EntitySnapshot? aimedAt = null,
        int? circleHits = null, ICallbackContext? context = null, MotionStateTracker? motion = null)
    {
        if (!TryState(frame, out var level, out var gauge) || frame.Encounter.InCombat != true
            || !TryAttackTarget(frame, aimedAt, out var target, out var native))
        {
            matchedRuleId = null;
            return ResolverResult.NoDecision;
        }

        var ctx = PictomancerContext.ForOgcd(
            frame, this, motion, level, gauge, target, native, circleHits, context);
        return PictomancerOgcdRules.Evaluate(in ctx, out matchedRuleId);
    }

    internal void RefreshTimeline() => _timeline.Refresh(timelineSource);

    internal static bool IsSettledForStarry(ICombatFrame frame, MotionStateTracker? motion) =>
        motion is not null
            ? motion.IsSettled(frame, TrashStarrySettledMs)
            : frame.Player.IsMoving != true;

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

    internal long EffectiveStarryCooldown(long rawStarryCd, long nowMs, long fightRemainingMs)
    {
        if (!IsTimelineBurstHeld(nowMs, fightRemainingMs))
            return rawStarryCd;
        return Math.Max(rawStarryCd, _timeline.NextAllowedBurstInMs(nowMs));
    }

    internal DungeonPackMetrics MeasurePack(ICombatFrame frame, in EntitySnapshot target)
    {
        if (!DungeonTrashQuery.IsDungeonTrash(frame, in target))
            return new(false, 0, 100f, 100f);

        return FrameMemo.GetDungeonPack(ref _packMemo, frame, in target);
    }

    internal long GetRaidBuffRemainingMs(ICombatFrame frame, ulong targetObjectId) =>
        FrameMemo.GetRaidBuffRemainingMs(ref _raidMemo, frame, targetObjectId, excludePlayerSource: true);

    internal static bool ReadBoolSetting(ICallbackContext? context, string key, bool fallback = true) =>
        SettingQuery.ReadBoolOrDefault(context, key, fallback);

    internal static bool HasAttackTarget(ICombatFrame frame) =>
        TryAttackTarget(frame, null, out _, out _);

    internal static bool TryState(ICombatFrame frame, out byte level, out PictomancerGauge gauge)
    {
        gauge = frame.JobGauge?.Pictomancer ?? default;
        return RoutineGuard.TryActiveLevel(frame, JobId.Pictomancer, MinLevel, MaxLevel, out level)
            && frame.JobGauge?.Pictomancer is not null;
    }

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
                || !TargetQuery.IsReachableOrUnknown(frame, Red.Key, target.ObjectId))
            {
                target = default;
                native = null;
                return false;
            }

            return true;
        }

        target = candidate;
        native = candidate.IsHostile == true ? null : candidate.ObjectId;
        return TargetQuery.CanReach(frame, Red.Key, target, AttackRange);
    }

    internal static int CircleHits(ICombatFrame frame, in EntitySnapshot target, int? circleHits) =>
        frame.AoeDisabled ? 1 : circleHits ?? TargetQuery.CountHostileInCircle(frame.Entities.Span, target.PositionYalms, SplashRadius);

    internal static ActionCatalogEntry? CreatureMotif(PictomancerGauge gauge, byte level)
    {
        if ((gauge.CanvasFlags & CreatureCanvas) != 0)
            return null;
        return NextCreature(gauge.CreatureFlags, level) switch
        {
            PictomancerCanvasFlags.Wing => WingMotif,
            PictomancerCanvasFlags.Claw => ClawMotif,
            PictomancerCanvasFlags.Maw => MawMotif,
            _ => PomMotif
        };
    }

    internal static ActionCatalogEntry? CreatureMuse(PictomancerCanvasFlags canvas) => (canvas & CreatureCanvas) switch
    {
        PictomancerCanvasFlags.Pom => PomMuse,
        PictomancerCanvasFlags.Wing => WingMuse,
        PictomancerCanvasFlags.Claw => ClawMuse,
        PictomancerCanvasFlags.Maw => MawMuse,
        _ => null
    };

    internal static ActionCatalogEntry NextCreatureMuse(PictomancerGauge gauge, byte level) =>
        NextCreature(gauge.CreatureFlags, level) switch
        {
            PictomancerCanvasFlags.Wing => WingMuse,
            PictomancerCanvasFlags.Claw => ClawMuse,
            PictomancerCanvasFlags.Maw => MawMuse,
            _ => PomMuse
        };

    internal static bool ShouldPaintCreature(ICombatFrame frame, PictomancerGauge gauge, byte level,
        long rawStarryCd, long starryCd, bool aoe, bool subtracting)
    {
        if (IsOpening(frame) && !frame.BurstDisabled && rawStarryCd == 0
            && CreatureMotif(gauge, level) == WingMotif)
            return true;
        var moon = NextCreatureMuse(gauge, level);
        var charges = FrameQuery.Action(frame, moon.Key);
        return WillCap(frame, moon, MotifRecastMs + SubtractiveRecastMs + NormalRecastMs)
            || !frame.BurstDisabled && starryCd <= CreatureReserveMs && charges?.CurrentCharges > 0
            || !subtracting && charges?.CurrentCharges >= (aoe ? 1 : 2);
    }

    internal static bool WillCap(ICombatFrame frame, ActionCatalogEntry muse, long withinMs) =>
        FrameQuery.Action(frame, muse.Key) is { CurrentCharges: { } current, MaximumCharges: { } maximum, NextChargeRemainingMs: var nextMs }
        && (current >= maximum || current == maximum - 1 && nextMs <= withinMs);

    internal static ActionCatalogEntry Color(ICombatFrame frame, byte level, bool aoe, bool subtracting)
    {
        var next = Math.Max(0, frame.ExecutionWindow.GcdRemainingMs ?? 0);
        if (level < 15)
            return level >= 5 && Remaining(frame, Hue) > next ? Green : Red;
        return (subtracting, aoe, Remaining(frame, HueTwo) > next, Remaining(frame, Hue) > next) switch
        {
            (false, false, true, _) => Blue,
            (false, false, _, true) => Green,
            (false, false, _, _) => Red,
            (false, true, true, _) => level >= AreaBlueLevel ? AreaBlue : Blue,
            (false, true, _, true) => level >= AreaGreenLevel ? AreaGreen : Green,
            (false, true, _, _) => level >= AreaRedLevel ? AreaRed : Red,
            (true, false, true, _) => Magenta,
            (true, false, _, true) => Yellow,
            (true, false, _, _) => Cyan,
            (true, true, true, _) => AreaMagenta,
            (true, true, _, true) => AreaYellow,
            _ => AreaCyan
        };
    }

    internal static ActionCatalogEntry? HammerSpell(ICombatFrame frame, byte level, long remaining, ulong? native, bool forecast)
    {
        if (remaining <= 0)
            return null;
        if (level >= HammerComboLevel)
        {
            if (forecast && FrameQuery.Status(frame, frame.Player.ObjectId, Hammer)?.Stacks is >= 1 and <= 3 and { } stacks)
            {
                var next = stacks switch { 1 => Polish, 2 => Brush, _ => Stamp };
                return Ready(frame, next, native, forecast: true) ? next : null;
            }
            if (Ready(frame, Polish, native))
                return Polish;
            if (Ready(frame, Brush, native))
                return Brush;
        }
        return Ready(frame, Stamp, native, forecast) ? Stamp : null;
    }

    internal static bool IsOpening(ICombatFrame frame) => frame.Encounter.CombatElapsedMs is >= 0 and < OpeningWindowMs;

    internal static long Remaining(ICombatFrame frame, uint status) =>
        FrameQuery.OwnedStatusRemaining(frame, frame.Player.ObjectId, status) ?? 0;

    // 国服减色混合与色调反转是无倒计时的状态，存在时剩余时间可以为 0。
    internal static bool HasStatus(ICombatFrame frame, uint status) =>
        FrameQuery.Status(frame, frame.Player.ObjectId, status) is { SourceObjectId: var source }
        && source == frame.Player.ObjectId;

    internal static long StarryCooldown(ICombatFrame frame) =>
        FrameQuery.Action(frame, StarryMuse.Key) is { IsUnlocked: true, CooldownRemainingMs: { } ms }
            ? ms : StarryRecastMs;

    internal static ResolverResult Paint(ActionCatalogEntry action) => IntentBuild.Gcd(action.Key, ActionTarget.Self);
    internal static ResolverResult Hit(ActionCatalogEntry action) => IntentBuild.Gcd(action.Key);
    internal static ResolverResult Ability(ActionCatalogEntry action, bool allowIdle = false) =>
        ResolverResult.Execute(IntentBuild.Ogcd(action.Key, target: ActionTarget.Self).Intent with { AllowIdleOgcd = allowIdle });
    internal static ResolverResult Strike(ActionCatalogEntry action) => IntentBuild.Ogcd(action.Key);
}

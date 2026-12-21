using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist4.ACR.Common;

/// <summary>
/// 全职业共享的只读时间轴视图：封装宿主 <see cref="ICombatTimeline"/>，按引用对比按需刷新，
/// 稳态热路径每帧零堆分配；统一提供终战倒计时、停手窗口、允许爆发窗口与 DoT 黑名单查询。
/// 传入当帧的 <see cref="Refresh(ICombatTimeline?, ICombatFrame?)"/> 还会按 Boss 血量斜率预测
/// 「血量阈值退场」转入停手阶段的时刻，供由血量触发的转场提前收尾。
/// </summary>
public sealed class AcrTimelineView
{
    private const TimelineWindowFlags UntargetableWindowMask =
        TimelineWindowFlags.Untargetable | TimelineWindowFlags.Invulnerable;

    private const TimelineWindowFlags DowntimeWindowMask =
        UntargetableWindowMask | TimelineWindowFlags.ActionLocked;

    // 血量阈值退场预测：阶段收尾由 hp-below 触发时，用近期 Boss 血量斜率估计转入停手阶段的时刻。
    private const long RetireSampleIntervalMs = 250;
    private const long RetireSampleWindowMs = 6_000;
    private const long RetireSlopeMinSpanMs = 1_200;
    private const long RetireEtaCapMs = 8_000;
    private const long RetireTargetDowntimeMaxOffsetMs = 5_000;
    private const long RetirePredictionStaleMs = 1_500;
    private const int RetireSampleCapacity = 32;

    private TimelineSchedule? _source;
    private CombatTimeline _timeline = CombatTimeline.Empty;
    private TimelinePhaseState _phaseState;
    private TimelineBurstState _liveBurstState;
    private (long StartMs, long EndMs)[] _effectiveAllowedBursts = [];
    private Dictionary<uint, TimelineEncounterEvent>? _globalCastEvents;
    private Dictionary<string, Dictionary<uint, TimelineEncounterEvent>?>? _phaseCastEvents;

    private readonly long[] _retireSampleAtMs = new long[RetireSampleCapacity];
    private readonly float[] _retireSampleHpPercent = new float[RetireSampleCapacity];
    private int _retireSampleCount;
    private long _lastRetireSampleAtMs = long.MinValue;
    private long _retireLastObservedMs = long.MinValue;
    private string? _retirePhaseId;
    private int _retirePhaseTransitionCount = -1;
    private bool _retireEdgeResolved;
    private bool _retireEdgeFound;
    private uint _retireEntityDataId;
    private uint _retireEntityNameId;
    private float _retireHpThresholdPercent;
    private long _retireDowntimeOffsetMs;
    private long _retireTimeGateMs;
    private TimelineWindowFlags _retireTargetWindowFlags;
    private bool _hasRetirePrediction;
    private long _retireDowntimeAtMs;

    /// <summary>当前时间轴是否包含有效的副本阶段或事件事实。</summary>
    public bool HasFacts => _timeline.HasFacts;

    /// <summary>时间轴是否包含至少一个扣除禁止窗后仍有效的允许爆发窗口。</summary>
    public bool HasBurstWindows => _liveBurstState.IsLive
        ? _liveBurstState.HasBurstWindows
        : _effectiveAllowedBursts.Length > 0;

    /// <summary>时间轴是否包含至少一个扣除禁止窗后仍有效的允许爆发窗口。</summary>
    public bool HasAllowedBurstWindows => HasBurstWindows;

    /// <summary>时间轴预计战斗结束时刻（毫秒，未声明时为 null）。</summary>
    public long? FightEndMs => _timeline.FightEndMs;

    /// <summary>按引用比较刷新时间轴视图；底层快照未变更时零分配直接返回。</summary>
    public void Refresh(ICombatTimeline? source)
    {
        Refresh(source, null);
    }

    /// <summary>
    /// 按引用比较刷新时间轴视图，并在传入当帧时额外用 Boss 血量估计「血量阈值退场」转入停手阶段的时刻，
    /// 让由血量触发的转场也能被 <see cref="NextDowntimeInMs"/> 提前看到。
    /// </summary>
    public void Refresh(ICombatTimeline? source, ICombatFrame? frame)
    {
        SetSchedule(source?.Current);
        var phaseState = source?.PhaseState ?? default;
        if (!string.Equals(phaseState.PhaseId, _phaseState.PhaseId, StringComparison.Ordinal)
            || phaseState.TransitionCount != _phaseState.TransitionCount)
        {
            ResetRetireState();
        }

        _phaseState = phaseState;
        _liveBurstState = source?.BurstState ?? default;
        if (frame is not null)
            ObserveRetireForecast(frame);
    }

    /// <summary>显式替换底层时间轴快照（传入 null 回退为空时间轴）。</summary>
    public void SetSchedule(TimelineSchedule? schedule)
    {
        if (ReferenceEquals(schedule, _source))
            return;

        _source = schedule;
        _phaseState = default;
        _liveBurstState = default;
        _timeline = CombatTimeline.FromSchedule(schedule);
        _effectiveAllowedBursts = BuildEffectiveAllowedBursts(_timeline.BurstWindows);
        _globalCastEvents = BuildCastEventMap(_timeline.Events);
        _phaseCastEvents = BuildPhaseCastEventMaps(_timeline.PhaseGraph);
        ResetRetireState();
    }

    /// <summary>重置时间轴视图状态。</summary>
    public void Reset()
    {
        _source = null;
        _timeline = CombatTimeline.Empty;
        _phaseState = default;
        _liveBurstState = default;
        _effectiveAllowedBursts = [];
        _globalCastEvents = null;
        _phaseCastEvents = null;
        ResetRetireState();
    }

    private void ResetRetireState()
    {
        _retireSampleCount = 0;
        _lastRetireSampleAtMs = long.MinValue;
        _retireLastObservedMs = long.MinValue;
        _retirePhaseId = null;
        _retirePhaseTransitionCount = -1;
        _retireEdgeResolved = false;
        _retireEdgeFound = false;
        _retireEntityDataId = 0;
        _retireEntityNameId = 0;
        _retireHpThresholdPercent = 0f;
        _retireDowntimeOffsetMs = 0;
        _retireTimeGateMs = 0;
        _retireTargetWindowFlags = TimelineWindowFlags.None;
        _hasRetirePrediction = false;
        _retireDowntimeAtMs = 0;
    }

    /// <summary>
    /// 用当帧事实推进血量阈值退场预测：只跟踪「当前阶段通过 hp-below 退场、且目标阶段入口即为停手窗」的转移边。
    /// 同一帧重复调用不会重复采样；换阶段/换轴/重置会丢弃旧样本。
    /// </summary>
    private void ObserveRetireForecast(ICombatFrame frame)
    {
        var phaseId = _phaseState.PhaseId;
        if (string.IsNullOrEmpty(phaseId))
        {
            if (_retirePhaseId is not null)
                ResetRetireState();
            else
                _hasRetirePrediction = false;
            return;
        }

        if (!string.Equals(phaseId, _retirePhaseId, StringComparison.Ordinal)
            || _phaseState.TransitionCount != _retirePhaseTransitionCount)
        {
            _retireSampleCount = 0;
            _lastRetireSampleAtMs = long.MinValue;
            _retireLastObservedMs = long.MinValue;
            _hasRetirePrediction = false;
            _retirePhaseId = phaseId;
            _retirePhaseTransitionCount = _phaseState.TransitionCount;
            _retireEdgeResolved = false;
        }

        if (!_retireEdgeResolved)
            ResolveRetireEdge();

        if (!_retireEdgeFound
            || frame.Encounter.InCombat != true
            || frame.Encounter.CombatElapsedMs is not { } nowMs
            || nowMs < 0)
        {
            _hasRetirePrediction = false;
            return;
        }

        if (nowMs == _retireLastObservedMs)
            return;
        _retireLastObservedMs = nowMs;

        if (!TryReadRetireEntity(frame, out var hpPercent, out var targetable))
        {
            _hasRetirePrediction = false;
            return;
        }

        if (targetable == false)
        {
            // 已不可选中：退场正在发生（或已发生），按最近 1ms 交出停手时刻。
            SetRetirePrediction(nowMs + Math.Max(1, RetireGateRemainingMs()));
            return;
        }

        if (nowMs == _lastRetireSampleAtMs && _retireSampleCount > 0)
            return;

        AppendRetireSample(nowMs, hpPercent);
        UpdateRetirePrediction(nowMs, hpPercent);
    }

    private void ResolveRetireEdge()
    {
        _retireEdgeResolved = true;
        _retireEdgeFound = false;
        if (_timeline.PhaseGraph is not { } graph)
            return;

        var current = FindPhase(graph, _phaseState.PhaseId);
        if (current is null)
            return;

        TimelinePhaseTransition? best = null;
        TimelinePhaseTrigger? bestHp = null;
        var bestPriority = int.MinValue;
        var transitions = current.Transitions;
        for (var t = 0; t < transitions.Count; t++)
        {
            var transition = transitions[t];
            if (best is not null && transition.Priority <= bestPriority)
                continue;

            var hp = FindHpThresholdTrigger(transition.Trigger);
            if (hp is null)
                continue;

            best = transition;
            bestHp = hp;
            bestPriority = transition.Priority;
        }

        if (best is null || bestHp is null)
            return;

        // 与阶段状态机同口径：取优先级最高的血量退场边，再看它的目标阶段是否入口即停手。
        var bestTarget = FindPhase(graph, best.TargetPhaseId);
        if (bestTarget is null
            || !TryGetEarliestDowntimeWindow(bestTarget, out var offsetMs, out var durationMs, out var flags))
        {
            return;
        }

        // 备用锚点会带着目标阶段已流逝的 entryOffset 入场：停手窗已整体错过的边不再参与预测。
        if (best.EntryOffsetMs >= offsetMs + durationMs)
            return;
        var effectiveOffsetMs = Math.Max(0L, offsetMs - best.EntryOffsetMs);
        if (effectiveOffsetMs > RetireTargetDowntimeMaxOffsetMs)
            return;

        _retireEdgeFound = true;
        _retireEntityDataId = bestHp.EntityDataId ?? 0;
        _retireEntityNameId = bestHp.BnpcNameId ?? 0;
        _retireHpThresholdPercent = bestHp.HpPercent;
        _retireDowntimeOffsetMs = effectiveOffsetMs;
        _retireTimeGateMs = FindTimeGateMs(best.Trigger);
        _retireTargetWindowFlags = flags;
    }

    private static TimelinePhase? FindPhase(TimelinePhaseGraph graph, string? phaseId)
    {
        if (string.IsNullOrEmpty(phaseId))
            return null;
        var phases = graph.Phases;
        for (var i = 0; i < phases.Count; i++)
        {
            if (string.Equals(phases[i].Id, phaseId, StringComparison.Ordinal))
                return phases[i];
        }
        return null;
    }

    private static long FindTimeGateMs(TimelinePhaseTrigger trigger)
    {
        if (trigger.Kind == TimelinePhaseTriggerKind.Time)
            return trigger.AtMs;
        if (trigger.Kind != TimelinePhaseTriggerKind.All)
            return 0;

        var max = 0L;
        var children = trigger.Children;
        for (var i = 0; i < children.Count; i++)
        {
            var atMs = FindTimeGateMs(children[i]);
            if (atMs > max)
                max = atMs;
        }

        return max;
    }

    private static TimelinePhaseTrigger? FindHpThresholdTrigger(TimelinePhaseTrigger trigger)
    {
        if (trigger.Kind == TimelinePhaseTriggerKind.HpBelow)
        {
            return trigger.EntityDataId is null && trigger.BnpcNameId is null ? null : trigger;
        }

        if (trigger.Kind != TimelinePhaseTriggerKind.All)
            return null;

        var children = trigger.Children;
        for (var i = 0; i < children.Count; i++)
        {
            var child = FindHpThresholdTrigger(children[i]);
            if (child is not null)
                return child;
        }

        return null;
    }

    private static bool TryGetEarliestDowntimeWindow(
        TimelinePhase phase, out long offsetMs, out long durationMs, out TimelineWindowFlags flags)
    {
        offsetMs = long.MaxValue;
        durationMs = 0;
        flags = TimelineWindowFlags.None;
        var windows = phase.Windows;
        for (var i = 0; i < windows.Count; i++)
        {
            var window = windows[i];
            if (window.TargetId is not null)
                continue;

            var windowFlags = window.Window;
            if ((windowFlags & TimelineWindowFlags.PlayerDead) != 0)
                windowFlags = (windowFlags & ~TimelineWindowFlags.PlayerDead) | TimelineWindowFlags.ActionLocked;
            if ((windowFlags & DowntimeWindowMask) == 0 || window.OffsetMs >= offsetMs)
                continue;

            offsetMs = window.OffsetMs;
            durationMs = window.DurationMs;
            flags = windowFlags & DowntimeWindowMask;
        }

        return offsetMs != long.MaxValue;
    }

    private bool TryReadRetireEntity(ICombatFrame frame, out float hpPercent, out bool? targetable)
    {
        hpPercent = 0f;
        targetable = null;
        var found = false;
        var entities = frame.Entities.Span;
        for (var i = 0; i < entities.Length; i++)
        {
            ref readonly var entity = ref entities[i];
            if (entity.IsDead == true
                || entity.CurrentHp is not { } currentHp
                || entity.MaxHp is not (> 0 and var maxHp))
            {
                continue;
            }

            if (_retireEntityDataId != 0)
            {
                if (entity.DataId != _retireEntityDataId)
                    continue;
            }
            else if (_retireEntityNameId != 0)
            {
                if (entity.BattleNpcNameId != _retireEntityNameId)
                    continue;
            }
            else if (entity.IsBoss != true)
            {
                continue;
            }

            var percent = (float)(currentHp * 100.0 / maxHp);
            if (found && percent >= hpPercent)
                continue;

            found = true;
            hpPercent = percent;
            targetable = entity.IsTargetable;
        }

        return found;
    }

    private void AppendRetireSample(long nowMs, float hpPercent)
    {
        if (_retireSampleCount > 0 && nowMs < _lastRetireSampleAtMs)
            _retireSampleCount = 0;

        if (_retireSampleCount > 0 && nowMs - _lastRetireSampleAtMs < RetireSampleIntervalMs)
            return;

        var drop = 0;
        while (drop < _retireSampleCount && nowMs - _retireSampleAtMs[drop] > RetireSampleWindowMs)
            drop++;
        if (drop > 0)
        {
            Array.Copy(_retireSampleAtMs, drop, _retireSampleAtMs, 0, _retireSampleCount - drop);
            Array.Copy(_retireSampleHpPercent, drop, _retireSampleHpPercent, 0, _retireSampleCount - drop);
            _retireSampleCount -= drop;
        }

        if (_retireSampleCount >= RetireSampleCapacity)
        {
            Array.Copy(_retireSampleAtMs, 1, _retireSampleAtMs, 0, RetireSampleCapacity - 1);
            Array.Copy(_retireSampleHpPercent, 1, _retireSampleHpPercent, 0, RetireSampleCapacity - 1);
            _retireSampleCount = RetireSampleCapacity - 1;
        }

        _retireSampleAtMs[_retireSampleCount] = nowMs;
        _retireSampleHpPercent[_retireSampleCount] = hpPercent;
        _retireSampleCount++;
        _lastRetireSampleAtMs = nowMs;
    }

    private void UpdateRetirePrediction(long nowMs, float hpPercent)
    {
        var gateRemainingMs = RetireGateRemainingMs();
        if (hpPercent <= _retireHpThresholdPercent)
        {
            SetRetirePrediction(nowMs + Math.Max(1, Math.Max(_retireDowntimeOffsetMs, gateRemainingMs)));
            return;
        }

        // 最小二乘拟合窗口内的血量斜率：避免单帧大伤害跳变或端点采样时机造成的斜率抖动。
        var count = _retireSampleCount;
        if (count < 2 || nowMs - _retireSampleAtMs[0] < RetireSlopeMinSpanMs)
        {
            _hasRetirePrediction = false;
            return;
        }

        double sumX = 0, sumY = 0;
        for (var i = 0; i < count; i++)
        {
            sumX += _retireSampleAtMs[i] - nowMs;
            sumY += _retireSampleHpPercent[i];
        }

        var meanX = sumX / count;
        var meanY = sumY / count;
        double sumXX = 0, sumXY = 0;
        for (var i = 0; i < count; i++)
        {
            var dx = (_retireSampleAtMs[i] - nowMs) - meanX;
            var dy = _retireSampleHpPercent[i] - meanY;
            sumXX += dx * dx;
            sumXY += dx * dy;
        }

        if (sumXX <= 0)
        {
            _hasRetirePrediction = false;
            return;
        }

        var slopePerMs = sumXY / sumXX;
        if (slopePerMs >= 0)
        {
            _hasRetirePrediction = false;
            return;
        }

        var remaining = hpPercent - _retireHpThresholdPercent;
        var etaMs = (long)Math.Ceiling(remaining / -slopePerMs) + _retireDowntimeOffsetMs;
        if (gateRemainingMs > etaMs)
            etaMs = gateRemainingMs;
        if (etaMs > RetireEtaCapMs)
        {
            _hasRetirePrediction = false;
            return;
        }

        SetRetirePrediction(nowMs + Math.Max(1, etaMs));
    }

    private long RetireGateRemainingMs() =>
        _retireTimeGateMs > 0 ? Math.Max(0L, _retireTimeGateMs - _phaseState.PhaseElapsedMs) : 0L;

    private void SetRetirePrediction(long atMs)
    {
        _hasRetirePrediction = true;
        _retireDowntimeAtMs = atMs;
    }

    /// <summary>计算距离预计战斗结束的剩余毫秒数（未声明时返回 <see cref="long.MaxValue"/>）。</summary>
    public long FightRemainingMs(long timelineNowMs) =>
        _timeline.FightEndMs is { } fightEnd ? Math.Max(0, fightEnd - timelineNowMs) : long.MaxValue;

    /// <summary>指定敌人 DataId 是否处于时间轴 DoT 黑名单中。</summary>
    public bool IsDotBlacklisted(uint dataId) => _timeline.IsDotBlacklisted(dataId);

    /// <summary>读取当前帧爆发状态（优先采用宿主按实时阶段结算的 <see cref="TimelineBurstState"/>，无实时流时回退静态快照）。</summary>
    public TimelineBurstState ReadBurstState(long timelineNowMs)
    {
        if (_liveBurstState.IsLive)
            return _liveBurstState;

        var staticAllow = _timeline.BurstAllowanceAt(timelineNowMs);
        if (staticAllow is null && _effectiveAllowedBursts.Length == 0)
            return TimelineBurstState.Empty;

        var spans = _effectiveAllowedBursts;
        if (staticAllow == true)
        {
            for (var i = 0; i < spans.Length; i++)
            {
                var span = spans[i];
                if (timelineNowMs >= span.StartMs && timelineNowMs < span.EndMs)
                {
                    return new TimelineBurstState(
                        true,
                        TimelineBurstPolicy.Allowed,
                        Math.Max(1L, span.EndMs - timelineNowMs),
                        0L,
                        Math.Max(0L, timelineNowMs - span.StartMs));
                }
            }

            return new TimelineBurstState(true, TimelineBurstPolicy.Allowed, 1L, 0L, 0L);
        }

        var nextIn = NextAllowedBurstInMsFromStatic(timelineNowMs);
        return new TimelineBurstState(
            spans.Length > 0,
            staticAllow == false ? TimelineBurstPolicy.Forbidden : TimelineBurstPolicy.Unspecified,
            0L,
            nextIn);
    }

    /// <summary>查询给定时间轴时刻是否允许爆发：true=允许，false=禁止或窗外，null=未声明。</summary>
    public bool? BurstAllowanceAt(long timelineNowMs)
    {
        if (_liveBurstState.IsLive)
        {
            return _liveBurstState.Policy switch
            {
                TimelineBurstPolicy.Allowed => true,
                TimelineBurstPolicy.Forbidden => false,
                _ => null,
            };
        }

        return _timeline.BurstAllowanceAt(timelineNowMs);
    }

    /// <summary>判断给定时刻是否允许开启爆发（未声明爆发窗时视为允许，含明确 <see cref="TimelineBurstMode.Allowed"/> 窗口）。</summary>
    public bool IsBurstAllowed(long timelineNowMs) => BurstAllowanceAt(timelineNowMs) != false;

    /// <summary>查询当前时刻是否处于不可选中、无敌或行动锁定窗口。</summary>
    public bool IsDowntimeAt(long timelineNowMs) =>
        IsInside(timelineNowMs, DowntimeWindowMask);

    private IReadOnlyList<TimelinePhaseScript> CurrentWindows()
    {
        if (_timeline.PhaseGraph is { } graph && _phaseState.PhaseId is { } id)
            for (var i = 0; i < graph.Phases.Count; i++)
                if (graph.Phases[i].Id == id)
                    return graph.Phases[i].Windows;
        return Array.Empty<TimelinePhaseScript>();
    }

    private bool IsInside(long timelineNowMs, TimelineWindowFlags mask) =>
        _timeline.IsInside(timelineNowMs, mask, in _phaseState);

    /// <summary>返回当前正在生效（已扣除禁止窗并合并相邻区间）的 <see cref="TimelineBurstMode.Allowed"/> 窗口起点；不在允许窗内时返回 null。</summary>
    public long? CurrentAllowedBurstStartMs(long timelineNowMs)
    {
        if (_liveBurstState.IsLive)
        {
            if (_liveBurstState.Policy != TimelineBurstPolicy.Allowed)
                return null;
            return _liveBurstState.WindowElapsedMs is { } el
                ? Math.Max(0L, timelineNowMs - el)
                : timelineNowMs;
        }

        var spans = _effectiveAllowedBursts;
        for (var i = 0; i < spans.Length; i++)
        {
            var span = spans[i];
            if (timelineNowMs >= span.StartMs && timelineNowMs < span.EndMs)
                return span.StartMs;
        }

        return null;
    }

    /// <summary>返回当前正在生效（已扣除禁止窗并合并相邻区间）的 <see cref="TimelineBurstMode.Allowed"/> 窗口结束时刻；不在允许窗内时返回 null。</summary>
    public long? CurrentAllowedBurstEndMs(long timelineNowMs)
    {
        if (_liveBurstState.IsLive)
        {
            return _liveBurstState.Policy == TimelineBurstPolicy.Allowed
                ? timelineNowMs + Math.Max(1L, _liveBurstState.WindowRemainingMs)
                : null;
        }

        var spans = _effectiveAllowedBursts;
        for (var i = 0; i < spans.Length; i++)
        {
            var span = spans[i];
            if (timelineNowMs >= span.StartMs && timelineNowMs < span.EndMs)
                return span.EndMs;
        }

        return null;
    }

    /// <summary>返回最近一次已开始（起点不晚于 <paramref name="timelineNowMs"/>）的 <see cref="TimelineBurstMode.Allowed"/> 窗口起点；无则返回 null。</summary>
    public long? LastAllowedBurstStartMs(long timelineNowMs)
    {
        if (CurrentAllowedBurstStartMs(timelineNowMs) is { } liveStart)
            return liveStart;

        var spans = _effectiveAllowedBursts;
        for (var i = spans.Length - 1; i >= 0; i--)
        {
            if (spans[i].StartMs <= timelineNowMs)
                return spans[i].StartMs;
        }

        return null;
    }

    internal int CountAllowedBurstsStartedBy(long timelineNowMs)
    {
        var count = 0;
        var spans = _effectiveAllowedBursts;
        for (var i = 0; i < spans.Length; i++)
        {
            if (spans[i].StartMs <= timelineNowMs)
                count++;
        }

        return count;
    }

    /// <summary>返回下一个尚未开始（含被禁止窗切分后的恢复段）的 <see cref="TimelineBurstMode.Allowed"/> 窗口起点；无则返回 null。</summary>
    public long? NextAllowedBurstStartMs(long timelineNowMs)
    {
        if (_liveBurstState.IsLive)
        {
            if (_liveBurstState.Policy == TimelineBurstPolicy.Allowed || _liveBurstState.NextWindowInMs == long.MaxValue)
                return null;
            return timelineNowMs + Math.Max(0L, _liveBurstState.NextWindowInMs);
        }

        var spans = _effectiveAllowedBursts;
        for (var i = 0; i < spans.Length; i++)
        {
            if (spans[i].StartMs > timelineNowMs)
                return spans[i].StartMs;
        }

        return null;
    }

    /// <summary>返回距离下一个尚未开始的允许爆发窗口的剩余毫秒数；无未来允许窗时返回 <see cref="long.MaxValue"/>。</summary>
    public long NextAllowedBurstInMs(long timelineNowMs)
    {
        if (_liveBurstState.IsLive)
            return _liveBurstState.Policy == TimelineBurstPolicy.Allowed ? 0L : _liveBurstState.NextWindowInMs;

        return NextAllowedBurstInMsFromStatic(timelineNowMs);
    }

    private long NextAllowedBurstInMsFromStatic(long timelineNowMs)
    {
        var spans = _effectiveAllowedBursts;
        for (var i = 0; i < spans.Length; i++)
        {
            if (spans[i].StartMs > timelineNowMs)
                return Math.Max(0L, spans[i].StartMs - timelineNowMs);
        }

        return long.MaxValue;
    }

    /// <summary>返回下一个即将进入的不可选中或无敌窗口起点；无则返回 null。</summary>
    public long? NextUntargetableStartMs(long timelineNowMs) =>
        NextWindowStartMs(timelineNowMs, UntargetableWindowMask);

    /// <summary>返回下一个即将进入的停手窗口（不可选中、无敌或行动锁定）起点；无则返回 null。</summary>
    public long? NextDowntimeStartMs(long timelineNowMs) =>
        NextWindowStartMs(timelineNowMs, DowntimeWindowMask);

    private long? NextWindowStartMs(long timelineNowMs, TimelineWindowFlags mask)
    {
        long? earliest = null;
        var windows = _timeline.Windows;
        for (var i = 0; i < windows.Count; i++)
        {
            var window = windows[i];
            var flags = window.Window;
            if ((flags & TimelineWindowFlags.PlayerDead) != 0)
                flags |= TimelineWindowFlags.ActionLocked;
            if ((flags & mask) == 0 || window.StartMs <= timelineNowMs)
                continue;
            if (earliest is null || window.StartMs < earliest.Value)
                earliest = window.StartMs;
        }

        var local = CurrentWindows();
        for (var i = 0; i < local.Count; i++)
        {
            var window = local[i];
            var delta = window.OffsetMs - _phaseState.PhaseElapsedMs;
            var flags = window.Window;
            if ((flags & TimelineWindowFlags.PlayerDead) != 0)
                flags |= TimelineWindowFlags.ActionLocked;
            if (window.TargetId is not null || delta <= 0 || timelineNowMs > long.MaxValue - delta
                || (flags & mask) == 0)
                continue;
            if (earliest is null || timelineNowMs + delta < earliest.Value)
                earliest = timelineNowMs + delta;
        }

        if (_hasRetirePrediction)
        {
            if (timelineNowMs > _retireDowntimeAtMs + RetirePredictionStaleMs)
            {
                _hasRetirePrediction = false;
            }
            else if ((mask & _retireTargetWindowFlags) != 0)
            {
                var predicted = Math.Max(timelineNowMs + 1, _retireDowntimeAtMs);
                if (earliest is null || predicted < earliest.Value)
                    earliest = predicted;
            }
        }

        return earliest;
    }

    /// <summary>返回距离下一个停手窗口（不可选中、无敌或行动锁定）的剩余毫秒数；若当前已在停手窗内返回 0，无未来停手窗返回 <see cref="long.MaxValue"/>。</summary>
    public long NextDowntimeInMs(long timelineNowMs)
    {
        if (IsDowntimeAt(timelineNowMs))
            return 0;

        return NextDowntimeStartMs(timelineNowMs) is { } start ? Math.Max(0, start - timelineNowMs) : long.MaxValue;
    }

    private static (long StartMs, long EndMs)[] BuildEffectiveAllowedBursts(IReadOnlyList<TimelineBurstWindow> windows)
    {
        if (windows.Count == 0)
            return [];

        var allowed = new List<(long StartMs, long EndMs)>();
        for (var i = 0; i < windows.Count; i++)
        {
            var w = windows[i];
            if (w.Mode == TimelineBurstMode.Allowed && w.EndMs > w.StartMs)
                allowed.Add((w.StartMs, w.EndMs));
        }

        if (allowed.Count == 0)
            return [];

        allowed.Sort(static (a, b) =>
        {
            var cmp = a.StartMs.CompareTo(b.StartMs);
            return cmp != 0 ? cmp : a.EndMs.CompareTo(b.EndMs);
        });

        var merged = new List<(long StartMs, long EndMs)>(allowed.Count) { allowed[0] };
        for (var i = 1; i < allowed.Count; i++)
        {
            var next = allowed[i];
            var last = merged[^1];
            if (next.StartMs <= last.EndMs)
                merged[^1] = (last.StartMs, Math.Max(last.EndMs, next.EndMs));
            else
                merged.Add(next);
        }

        for (var i = 0; i < windows.Count; i++)
        {
            var w = windows[i];
            if (w.Mode != TimelineBurstMode.Forbidden || w.EndMs <= w.StartMs)
                continue;

            var fStart = w.StartMs;
            var fEnd = w.EndMs;
            for (var j = 0; j < merged.Count; j++)
            {
                var cur = merged[j];
                if (fEnd <= cur.StartMs || fStart >= cur.EndMs)
                    continue;

                if (fStart <= cur.StartMs && fEnd >= cur.EndMs)
                {
                    merged.RemoveAt(j);
                    j--;
                }
                else if (fStart <= cur.StartMs)
                {
                    merged[j] = (fEnd, cur.EndMs);
                }
                else if (fEnd >= cur.EndMs)
                {
                    merged[j] = (cur.StartMs, fStart);
                }
                else
                {
                    merged[j] = (cur.StartMs, fStart);
                    merged.Insert(j + 1, (fEnd, cur.EndMs));
                    j++;
                }
            }

            if (merged.Count == 0)
                return [];
        }

        return merged.ToArray();
    }

    /// <summary>查询时间轴为特定目标声明的最早离场时刻（未知返回 null）。</summary>
    public long? TargetDespawnMs(uint dataId)
    {
        var targets = _timeline.Targets;
        for (var i = 0; i < targets.Count; i++)
        {
            var target = targets[i];
            if (target.DataId == dataId)
                return target.DespawnMs;
        }

        return null;
    }

    /// <summary>
    /// 查询距离下一个命中未到期的指定类别机制事件的剩余毫秒数（同时覆盖全局事件与当前激活阶段事件）；
    /// 未命中任何事件时返回 <see cref="long.MaxValue"/> 并将 <paramref name="nextEvent"/> 置为 null。
    /// </summary>
    public long NextEncounterEventInMs(
        long timelineNowMs,
        TimelineEventKindMask kinds,
        out TimelineEncounterEvent? nextEvent,
        TimelineEventSeverity minSeverity = TimelineEventSeverity.Low)
    {
        nextEvent = null;
        var bestRemaining = long.MaxValue;

        ScanEvents(_timeline.Events, timelineNowMs, kinds, minSeverity, ref bestRemaining, ref nextEvent);

        if (_timeline.PhaseGraph is { } graph && _phaseState.PhaseId is { } phaseId)
        {
            var phases = graph.Phases;
            for (var i = 0; i < phases.Count; i++)
            {
                var phase = phases[i];
                if (string.Equals(phase.Id, phaseId, StringComparison.Ordinal))
                {
                    ScanEvents(phase.Events, _phaseState.PhaseElapsedMs, kinds, minSeverity, ref bestRemaining, ref nextEvent);
                    break;
                }
            }
        }

        return bestRemaining;
    }

    /// <summary>按敌方动作 ID 在全局事件与当前阶段事件中查找匹配的机制定义（O(1) 零分配）。</summary>
    public bool TryMatchCastEvent(uint actionId, out TimelineEncounterEvent? matched)
    {
        matched = null;
        if (actionId == 0)
            return false;

        if (_globalCastEvents is not null && _globalCastEvents.TryGetValue(actionId, out matched))
            return true;

        if (_phaseCastEvents is not null
            && _phaseState.PhaseId is { } phaseId
            && _phaseCastEvents.TryGetValue(phaseId, out var phaseMap)
            && phaseMap is not null
            && phaseMap.TryGetValue(actionId, out matched))
        {
            return true;
        }

        return false;
    }

    private static Dictionary<uint, TimelineEncounterEvent>? BuildCastEventMap(IReadOnlyList<TimelineEncounterEvent> events)
    {
        if (events.Count == 0)
            return null;

        Dictionary<uint, TimelineEncounterEvent>? map = null;
        for (var i = 0; i < events.Count; i++)
        {
            var ev = events[i];
            if (ev.ActionId != 0)
            {
                map ??= new Dictionary<uint, TimelineEncounterEvent>(events.Count);
                map.TryAdd(ev.ActionId, ev);
            }

            var aliases = ev.ActionIds;
            for (var j = 0; j < aliases.Count; j++)
            {
                var alias = aliases[j];
                if (alias == 0)
                    continue;
                map ??= new Dictionary<uint, TimelineEncounterEvent>(events.Count);
                map.TryAdd(alias, ev);
            }
        }

        return map;
    }

    private static Dictionary<string, Dictionary<uint, TimelineEncounterEvent>?>? BuildPhaseCastEventMaps(TimelinePhaseGraph? graph)
    {
        if (graph is null || graph.Phases.Count == 0)
            return null;

        var phases = graph.Phases;
        Dictionary<string, Dictionary<uint, TimelineEncounterEvent>?>? phaseMaps = null;
        for (var i = 0; i < phases.Count; i++)
        {
            var phase = phases[i];
            var eventMap = BuildCastEventMap(phase.Events);
            if (eventMap is null && phaseMaps is null)
                continue;

            phaseMaps ??= new Dictionary<string, Dictionary<uint, TimelineEncounterEvent>?>(phases.Count, StringComparer.Ordinal);
            phaseMaps.TryAdd(phase.Id, eventMap);
        }

        return phaseMaps;
    }

    private static void ScanEvents(
        IReadOnlyList<TimelineEncounterEvent> events,
        long elapsedMs,
        TimelineEventKindMask kinds,
        TimelineEventSeverity minSeverity,
        ref long bestRemaining,
        ref TimelineEncounterEvent? bestEvent)
    {
        for (var i = 0; i < events.Count; i++)
        {
            var ev = events[i];
            if (ev.Severity < minSeverity || !MatchesKind(ev.Kind, kinds))
                continue;

            var remaining = ev.ImpactAtMs - elapsedMs;
            if (remaining < 0 || remaining >= bestRemaining)
                continue;

            bestRemaining = remaining;
            bestEvent = ev;
        }
    }

    private static bool MatchesKind(TimelineEncounterEventKind kind, TimelineEventKindMask mask) =>
        kind switch
        {
            TimelineEncounterEventKind.Raidwide => (mask & TimelineEventKindMask.Raidwide) != 0,
            TimelineEncounterEventKind.TankBuster => (mask & TimelineEventKindMask.TankBuster) != 0,
            TimelineEncounterEventKind.Bleed => (mask & TimelineEventKindMask.Bleed) != 0,
            TimelineEncounterEventKind.MultiHit => (mask & TimelineEventKindMask.MultiHit) != 0,
            TimelineEncounterEventKind.Knockback => (mask & TimelineEventKindMask.Knockback) != 0,
            TimelineEncounterEventKind.Stack => (mask & TimelineEventKindMask.Stack) != 0,
            TimelineEncounterEventKind.Spread => (mask & TimelineEventKindMask.Spread) != 0,
            TimelineEncounterEventKind.Enrage => (mask & TimelineEventKindMask.Enrage) != 0,
            TimelineEncounterEventKind.Mechanic => (mask & TimelineEventKindMask.Mechanic) != 0,
            _ => false
        };
}

/// <summary>用于零分配查询时间轴机制事件类别的位掩码。</summary>
[Flags]
public enum TimelineEventKindMask : ushort
{
    None = 0,
    Raidwide = 1 << 0,
    TankBuster = 1 << 1,
    Bleed = 1 << 2,
    MultiHit = 1 << 3,
    Knockback = 1 << 4,
    Stack = 1 << 5,
    Spread = 1 << 6,
    Enrage = 1 << 7,
    Mechanic = 1 << 8,
    MultiHitOrBleed = MultiHit | Bleed,
    PartyDamage = Raidwide | Bleed | MultiHit | Stack | Spread
}

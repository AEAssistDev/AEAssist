using AEAssist4.CombatRoutine;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Simulation;

namespace AEAssist4.CombatRoutine.Training;

/// <summary>
/// 世界 + 生产调度器 + 帧发布器，绑成一台可以分段推进的机器：每段推进 100ms，然后在同一份世界上求值若干次。
/// 这是推演时序的唯一实现（episode 走这里）：第二处再写一遍 `ExecutionHostState` 的拼装，
/// 会让"分支里的时序"与真实推演差几百毫秒，而那种偏差不会抛异常。
/// </summary>
public sealed class WorldFramePump
{
    private readonly IRotationCallbackHost _rotation;
    private readonly GcdCycleTracker _cycles = new();
    private readonly Action<CombatFrame> _pump;
    private Action<CombatFrame>? _onFrame;
    // 视线拒绝记忆：发布器与默认执行宿主共用同一份，否则训练器"被挡一次就不再选它"与生产不同口径。
    private readonly TargetRejectionMemory _rejections = new();

    /// <summary>在一个世界上装好调度器/发布器；世界可以是一个 `Fork()` 出来的分支。</summary>
    /// <param name="world">要推演的世界。</param>
    /// <param name="rotation">包的 rotation 回调宿主。</param>
    /// <param name="eventCapacity">帧里事件缓冲的容量。</param>
    /// <param name="executionHost">执行宿主；<c>null</c> = 用世界的标准实现 <see cref="WorldExecutionHost"/>。</param>
    public WorldFramePump(
        SimulatedCombatWorld world,
        IRotationCallbackHost rotation,
        int eventCapacity = 64,
        IActionExecutionHost? executionHost = null)
    {
        ArgumentNullException.ThrowIfNull(world);
        ArgumentNullException.ThrowIfNull(rotation);
        World = world;
        Publisher = new CombatFramePublisher(
            world, new TargetMemory(), eventCapacity: eventCapacity, declaredActions: CreateEntries(rotation.ActionCatalog), rejections: _rejections);
        Scheduler = new CombatScheduler(diagnosticsEnabled: false);
        Scheduler.InstallPublication(rotation);
        ExecutionHost = executionHost ?? new WorldExecutionHost(world, _rejections);
        _rotation = rotation;
        _pump = Pump;
    }

    /// <summary>被推演的世界（`Fork()` 出来的分支时，就是那个分支）。</summary>
    public SimulatedCombatWorld World { get; }

    /// <summary>这一段的帧发布器（与生产/模拟器同一份实现）。</summary>
    public CombatFramePublisher Publisher { get; }

    /// <summary>这一段的生产调度器——唯一提交路径。</summary>
    public CombatScheduler Scheduler { get; }

    /// <summary>
    /// 实际使用的执行宿主，默认是 <see cref="WorldExecutionHost"/>。类型是接口而不是具体类，
    /// 因为窗口关、<c>ValidateLive</c> 拒发、<c>Request</c> 返回 false 这三种提交失败用标准宿主一次也造不出来
    /// （世界要么能放、要么在 <c>Freeze</c> 阶段就被挡在动作表外面），只能靠替身。
    /// </summary>
    public IActionExecutionHost ExecutionHost { get; }

    /// <summary>
    /// 推进 <paramref name="durationMs"/> 并逐帧求值。<paramref name="onFrame"/> 在每帧的调度器执行之后调用；
    /// <paramref name="stop"/> 返回 true 时立刻停下并返回 false。<paramref name="afterAdvance"/> 在世界推进之后、
    /// 帧发布之前调用一次（参数 = 这一帧的 `SampledAtMs`）：扰动必须发生在策略看到这一帧之前，
    /// 否则它只改读数、不改决策；<c>null</c> = 与没有这个参数时逐位相同。
    /// </summary>
    public bool Run(
        int durationMs,
        int stepMs,
        int evaluationsPerStep,
        Action<CombatFrame>? onFrame = null,
        Func<bool>? stop = null,
        Action<long>? afterAdvance = null)
    {
        if (durationMs <= 0 || stepMs <= 0 || evaluationsPerStep <= 0)
            throw new ArgumentOutOfRangeException(nameof(durationMs), "Pump needs positive duration/step/evaluations.");

        _onFrame = onFrame;
        var steps = durationMs / stepMs;
        var timing = PumpTiming.Enabled;
        for (var step = 0; step < steps; step++)
        {
            if (stop is not null && stop())
                return false;
            // 计时分支放在循环外：关着时这一步与没有计时逐位相同。
            var advanceStamp = timing ? System.Diagnostics.Stopwatch.GetTimestamp() : 0L;
            World.Advance(stepMs);
            if (timing)
                PumpTiming.AddAdvance(advanceStamp);
            afterAdvance?.Invoke(World.MonotonicTimeMs);
            for (var evaluation = 0; evaluation < evaluationsPerStep; evaluation++)
                PublishOnce(timing);
        }

        return true;
    }

    /// <summary>
    /// 事件驱动推进：世界的每个停点（事件批、提前入队的出手、倒计时归零）之后求值一次，
    /// 另外用 <paramref name="stepMs"/> 给宿主一条"最迟多久必须再问策略一次"的决策栅格。
    /// 世界不按栅格推进——有事件时它会先停在事件上，栅格只决定下一次求值最晚在何时。
    /// 于是栅格对连续量（GCD 剩余、资源、DoT 剩余）是软阈值，最坏偏晚一格且只偏一侧；
    /// 对事件锚定的决策（GCD 就绪、<c>InputQueueOpen</c>、DoT 跳伤、buff 到期、计划边界）为零延迟，
    /// 靠提交时刻与 buff 窗边界取数的读数因此不受采样粒度污染。<paramref name="onStep"/> 收到距上一个停点的毫秒数。
    /// </summary>
    public bool RunEventDriven(
        int durationMs,
        int stepMs,
        Action<CombatFrame>? onFrame = null,
        Func<bool>? stop = null,
        Action<long>? afterAdvance = null,
        Action<long>? onStep = null)
    {
        if (durationMs <= 0 || stepMs <= 0)
            throw new ArgumentOutOfRangeException(nameof(durationMs), "Pump needs positive duration/step.");

        _onFrame = onFrame;
        var timing = PumpTiming.Enabled;
        var end = World.MonotonicTimeMs + durationMs;
        // 开打瞬间先结算当下这一毫秒的事件批再求值一次：起手动作必须能被提交，但同一时刻只有一批、只有一次求值。
        World.Advance(0);
        PublishOnce(timing);
        onStep?.Invoke(0);

        while (World.MonotonicTimeMs < end)
        {
            if (stop is not null && stop())
                return false;
            var before = World.MonotonicTimeMs;
            var horizon = Math.Min(end, before + stepMs);
            var advanceStamp = timing ? System.Diagnostics.Stopwatch.GetTimestamp() : 0L;
            var advanced = World.AdvanceToNextStop(horizon);
            if (!advanced)
                World.Advance(horizon - World.MonotonicTimeMs);
            if (timing)
                PumpTiming.AddAdvance(advanceStamp);
            afterAdvance?.Invoke(World.MonotonicTimeMs);
            PublishOnce(timing);
            onStep?.Invoke(World.MonotonicTimeMs - before);
        }

        return true;
    }

    // 计时用的三个瞬时值：`Pump` 里分别记"装宿主状态""调度器执行"与"逐帧回调"三段。
    private long _sampleTicks;
    private long _schedulerTicks;
    private long _frameTicks;

    // 一次求值：计时开着时把四段分别记到 `PumpTiming`。
    private void PublishOnce(bool timing)
    {
        if (!timing)
        {
            Publisher.TryPublish(_pump);
            return;
        }

        var publishStamp = System.Diagnostics.Stopwatch.GetTimestamp();
        _sampleTicks = 0L;
        _schedulerTicks = 0L;
        _frameTicks = 0L;
        Publisher.TryPublish(_pump);
        PumpTiming.AddPublish(publishStamp, _sampleTicks, _schedulerTicks, _frameTicks);
    }

    // 一帧的全部求值：输入与 `CombatRoutineService.RunFrame` 同一组；窗口计算与提交都在调度器里。
    private void Pump(CombatFrame frame)
    {
        if (PumpTiming.Enabled)
        {
            var sampleStamp = System.Diagnostics.Stopwatch.GetTimestamp();
            var timedState = CreateState(frame, World, _cycles);
            _sampleTicks = System.Diagnostics.Stopwatch.GetTimestamp() - sampleStamp;
            var schedulerStamp = System.Diagnostics.Stopwatch.GetTimestamp();
            Scheduler.ExecuteFrame(frame, timedState, ExecutionHost, _rotation, enabled: true, paused: false);
            _schedulerTicks = System.Diagnostics.Stopwatch.GetTimestamp() - schedulerStamp;
            var frameStamp = System.Diagnostics.Stopwatch.GetTimestamp();
            _onFrame?.Invoke(frame);
            _frameTicks = System.Diagnostics.Stopwatch.GetTimestamp() - frameStamp;
        }
        else
        {
            var state = CreateState(frame, World, _cycles);
            Scheduler.ExecuteFrame(frame, state, ExecutionHost, _rotation, enabled: true, paused: false);
            _onFrame?.Invoke(frame);
        }
    }

    // 一帧的宿主状态：从世界上现读 GCD 剩余/时长、动画锁、是否读条，再让 tracker 推进周期号。
    private static ExecutionHostState CreateState(CombatFrame frame, SimulatedCombatWorld world, GcdCycleTracker cycles)
    {
        var gcdRemaining = world.GetRemainingGCDMs();
        var gcdDuration = world.GetGCDDurationMs();
        return new ExecutionHostState(
            frame.Header.SampledAtMs,
            frame.Player.ObjectId,
            gcdRemaining,
            gcdDuration,
            world.AnimationLock,
            world.CurrentCastingActionId() != 0,
            GcdCycle: cycles.Advance(frame.Header.SampledAtMs, gcdRemaining, gcdDuration));
    }

    // 包声明的动作表 → 发布器的采样条目（发布器自己会稳定排序）。
    private static ActionSamplerEntry[] CreateEntries(ActionCatalog catalog)
    {
        var entries = new ActionSamplerEntry[catalog.Entries.Count];
        for (var index = 0; index < entries.Length; index++)
        {
            var entry = catalog.Entries[index];
            entries[index] = new ActionSamplerEntry(
                entry.Key, entry.CanonicalId, (byte)entry.Kind, (byte)entry.TargetCompatibility,
                entry.RequiresReplacementResolution);
        }

        return entries;
    }
}

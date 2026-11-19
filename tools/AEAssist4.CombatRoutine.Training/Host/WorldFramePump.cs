using AEAssist4.CombatRoutine;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Simulation;

namespace AEAssist4.CombatRoutine.Training;

/// <summary>
/// 世界 + 生产调度器 + 帧发布器，绑成一台可以分段推进的机器：每段推进 100ms，
/// 然后在同一份世界上求值若干次（两次之间世界不演化）。
/// <para>
/// 这是推演时序的唯一实现：episode（<see cref="BardEpisodeRunner"/>）走这里。
/// 第二处再写一遍 <c>ExecutionHostState</c> 的拼装，就会让"分支里的时序"与真实推演在几百毫秒上对不上，
/// 而那种偏差不会抛异常。
/// </para>
/// </summary>
public sealed class WorldFramePump
{
    private readonly IRotationCallbackHost _rotation;
    private readonly GcdCycleTracker _cycles = new();
    private readonly Action<CombatFrame> _pump;
    private Action<CombatFrame>? _onFrame;
    // 视线拒绝记忆：发布器与默认执行宿主共用同一份，否则训练器"被挡一次就不再选它"与生产不同口径。
    private readonly TargetRejectionMemory _rejections = new();

    /// <summary>在一个世界上装好调度器/发布器。世界可以是一个 `Fork()` 出来的分支。</summary>
    /// <param name="world">要推演的世界。</param>
    /// <param name="rotation">包的 rotation 回调宿主。</param>
    /// <param name="eventCapacity">帧里事件缓冲的容量。</param>
    /// <param name="executionHost">
    /// 执行宿主；null = 用世界的标准实现 <see cref="WorldExecutionHost"/>。
    ///
    /// <para>
    /// 存在的理由是拒绝路径只有在这里才走得到：窗口关、`ValidateLive` 拒发、
    /// `Request` 返回 false 三种提交失败，用标准宿主一次也造不出来（世界要么能放、要么
    /// 在 `Freeze` 阶段就被挡在动作表外面）。验收 1 要钉的正是那三条，所以宿主必须可换。
    /// </para>
    /// </param>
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

    /// <summary>视线拒绝记忆（发布器与默认执行宿主共用同一份；换自定义执行宿主时不参与）。</summary>
    public TargetRejectionMemory Rejections => _rejections;

    /// <summary>这一段的生产调度器——唯一提交路径。</summary>
    public CombatScheduler Scheduler { get; }

    /// <summary>
    /// 实际使用的执行宿主。默认是世界的标准实现；构造时传入替身时就是那个替身。
    ///
    /// <para>
    /// 类型是接口而不是 <see cref="WorldExecutionHost"/>：验收 1 的三种拒绝路径要靠替身
    /// 才造得出来（见构造函数的 <c>executionHost</c> 参数）。
    /// </para>
    /// </summary>
    public IActionExecutionHost ExecutionHost { get; }

    /// <summary>
    /// 推进 <paramref name="durationMs"/> 并逐帧求值。`onFrame` 在每帧的调度器执行之后调用
    /// （episode 用它做诊断/采样）；`stop` 返回 true 时立刻停下并返回 false（rollout 的硬预算用它）。
    /// <paramref name="afterAdvance"/> 在世界推进之后、帧发布之前调用一次（参数 = 世界的
    /// `MonotonicTimeMs`，即这一帧的 `SampledAtMs`）：配对扰动在这里落地——扰动必须发生在策略
    /// 看到这一帧之前，否则它只改读数、不改决策。null = 与没有这个参数时逐位相同。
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
            // 计时分支放在循环外：关着时这一步与没有计时逐位相同（只是少了一个 `if`）。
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
    /// 另外用 <paramref name="stepMs"/> 给宿主一条"最迟多久必须再问策略一次"的决策栅格
    /// （策略只会在被问到时出手；没有世界事件的时段一样要给它机会）。世界本身不按栅格推进：
    /// 栅格只决定"下一次求值最晚在什么时候"，两者之间有事件时世界会先停在事件上。
    /// <para>
    /// 因此栅格的意义对两类量不同：**对连续量是软阈值**——GCD 剩余、资源、DoT 剩余这类读数
    /// 最坏比事件时刻偏晚一格且只偏一侧；**对事件锚定的决策为零延迟**——GCD 就绪、
    /// <c>InputQueueOpen</c>、DoT 跳伤、buff 到期、计划边界本身就是停点，策略在整点被问到。
    /// 靠动作提交时刻与 buff 窗边界取数的读数（`first-use-offset`、`own-buff-align-share`）
    /// 因此不受 `stepMs` 污染，不能把它们的变化归因于采样粒度。
    /// </para>
    /// <paramref name="onStep"/> 收到"距上一个停点过了多少毫秒"，供按时间累加的读数使用。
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
        // 开打瞬间先把当下这一毫秒的事件批结算掉（时间轴与目标段从 0 起），再求值一次：
        // 起手动作必须能被提交，但同一时刻只能有一批、只有一次求值。
        World.Advance(0);
        PublishOnce(timing);
        onStep?.Invoke(0);

        while (World.MonotonicTimeMs < end)
        {
            if (stop is not null && stop())
                return false;
            var before = World.MonotonicTimeMs;
            var horizon = Math.Min(end, before + stepMs);
            // 计时分支放在循环外：关着时这一步与没有计时逐位相同（只是少了一个 `if`）。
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

    // 一次求值：计时开着时把"整段 / 装状态 / 调度器 / 逐帧回调"四段分别记到 `PumpTiming`。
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

    // 一帧的全部求值：执行宿主状态从世界现读，与 `CombatRoutineService.RunFrame` 同一组输入
    // （GCD 剩余/时长、动画锁、是否读条、GCD 周期号）。窗口计算与提交都在调度器里。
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
    // 与 `CombatRoutineService.RunFrame` 同一组输入（窗口计算与提交都在调度器里）。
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

    // 包声明的动作表 → 发布器的采样条目（顺序即声明顺序，发布器自己会稳定排序）。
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

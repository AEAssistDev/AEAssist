using AEAssist.ACR.BardAI;
using AEAssist.ACR.BardAI.Ai;
using AEAssist4.CombatRoutine;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Simulation;

namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// 世界 + 生产调度器 + 帧发布器，绑成一台**可以分段推进**的机器：每段推进 100ms，
/// 然后在同一份世界上求值若干次（两次之间世界不演化）。
/// <para>
/// 这是推演时序的**唯一实现**：episode（<see cref="BardEpisodeRunner"/>）走这里。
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

    /// <summary>在一个世界上装好调度器/发布器。世界可以是一个 `Fork()` 出来的分支。</summary>
    public WorldFramePump(SimulatedCombatWorld world, IRotationCallbackHost rotation, int eventCapacity = 64)
    {
        ArgumentNullException.ThrowIfNull(world);
        ArgumentNullException.ThrowIfNull(rotation);
        World = world;
        Publisher = new CombatFramePublisher(
            world, new TargetMemory(), eventCapacity: eventCapacity, declaredActions: CreateEntries());
        Scheduler = new CombatScheduler(diagnosticsEnabled: false);
        Scheduler.InstallPublication(rotation);
        ExecutionHost = new WorldExecutionHost(world);
        _rotation = rotation;
        _pump = Pump;
    }

    /// <summary>被推演的世界（`Fork()` 出来的分支时，就是那个分支）。</summary>
    public SimulatedCombatWorld World { get; }

    /// <summary>这一段的帧发布器（与生产/模拟器同一份实现）。</summary>
    public CombatFramePublisher Publisher { get; }

    /// <summary>这一段的生产调度器——**唯一提交路径**。</summary>
    public CombatScheduler Scheduler { get; }

    /// <summary>把契约目标翻译成世界对象 id 的执行宿主。</summary>
    public WorldExecutionHost ExecutionHost { get; }

    /// <summary>
    /// 推进 <paramref name="durationMs"/> 并逐帧求值。`onFrame` 在每帧的调度器执行**之后**调用
    /// （episode 用它做诊断/采样）；`stop` 返回 true 时立刻停下并返回 false（rollout 的硬预算用它）。
    /// <paramref name="afterAdvance"/> 在世界推进**之后、帧发布之前**调用一次（参数 = 世界的
    /// `MonotonicTimeMs`，即这一帧的 `SampledAtMs`）：D3 的配对扰动在这里落地——扰动必须发生在策略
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
        for (var step = 0; step < steps; step++)
        {
            if (stop is not null && stop())
                return false;
            World.Advance(stepMs);
            afterAdvance?.Invoke(World.MonotonicTimeMs);
            for (var evaluation = 0; evaluation < evaluationsPerStep; evaluation++)
                Publisher.TryPublish(_pump);
        }

        return true;
    }

    // 一帧的全部求值：执行宿主状态从世界现读，与 `CombatRoutineService.RunFrame` 同一组输入
    // （GCD 剩余/时长、动画锁、是否读条、GCD 周期号）。窗口计算与提交都在调度器里。
    private void Pump(CombatFrame frame)
    {
        var state = CreateState(frame, World, _cycles);
        Scheduler.ExecuteFrame(frame, state, ExecutionHost, _rotation, enabled: true, paused: false);
        _onFrame?.Invoke(frame);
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
    private static ActionSamplerEntry[] CreateEntries()
    {
        var entries = new ActionSamplerEntry[BardActions.Catalog.Entries.Count];
        for (var index = 0; index < entries.Length; index++)
        {
            var entry = BardActions.Catalog.Entries[index];
            entries[index] = new ActionSamplerEntry(
                entry.Key, entry.CanonicalId, (byte)entry.Kind, (byte)entry.TargetCompatibility,
                entry.RequiresReplacementResolution);
        }

        return entries;
    }
}
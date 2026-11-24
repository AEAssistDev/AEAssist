using System.Diagnostics;

namespace AEAssist4.CombatRoutine.Training;

/// <summary>
/// <see cref="WorldFramePump"/> 的分项计时（纯诊断）：把每一步拆成"世界推进"与"同帧求值"，
/// 再把求值拆成"帧采样/装宿主状态"与"调度器执行"。只在 <see cref="Enabled"/> 为真时生效
/// （训练器用环境变量 <c>AEASSIST_PERF=1</c> 打开）；关着时每个计时点只多一次布尔判断，不读时钟、不影响读数。
/// 累加器每线程一份：副本级并行后各副本在自己的线程跑，全局累加器会被踩，串行下与全局相同。
/// </summary>
public static class PumpTiming
{
    [ThreadStatic] private static long _advanceTicks;
    [ThreadStatic] private static long _publishTicks;
    [ThreadStatic] private static long _sampleTicks;
    [ThreadStatic] private static long _schedulerTicks;
    [ThreadStatic] private static long _frameTicks;
    [ThreadStatic] private static long _evaluations;

    /// <summary>是否计时，默认关；全局开关，打开后每个线程各自累计自己那份。</summary>
    public static bool Enabled { get; set; }

    /// <summary>当前线程累计的"世界推进"刻度。</summary>
    public static long AdvanceTicks => _advanceTicks;

    /// <summary>当前线程累计的"一次求值"刻度（含帧采样与调度器执行）。</summary>
    public static long PublishTicks => _publishTicks;

    /// <summary>"帧采样 + 装宿主状态"刻度，<see cref="PublishTicks"/> 的子集。</summary>
    public static long SampleTicks => _sampleTicks;

    /// <summary>"调度器执行"刻度，<see cref="PublishTicks"/> 的子集。</summary>
    public static long SchedulerTicks => _schedulerTicks;

    /// <summary>"逐帧回调"刻度，<see cref="PublishTicks"/> 的子集。</summary>
    public static long FrameTicks => _frameTicks;

    /// <summary>当前线程的求值次数。</summary>
    public static long Evaluations => _evaluations;

    /// <summary>把当前线程的累计值清零。</summary>
    public static void Reset()
    {
        _advanceTicks = 0L;
        _publishTicks = 0L;
        _sampleTicks = 0L;
        _schedulerTicks = 0L;
        _frameTicks = 0L;
        _evaluations = 0L;
    }

    /// <summary>累计一段"世界推进"。</summary>
    public static void AddAdvance(long stamp)
    {
        if (stamp != 0L)
            _advanceTicks += Stopwatch.GetTimestamp() - stamp;
    }

    /// <summary>累计一次求值（三段都是 <see cref="PublishTicks"/> 的子集）。</summary>
    public static void AddPublish(long stamp, long sample, long scheduler, long frame)
    {
        if (stamp != 0L)
            _publishTicks += Stopwatch.GetTimestamp() - stamp;
        _sampleTicks += sample;
        _schedulerTicks += scheduler;
        _frameTicks += frame;
        _evaluations++;
    }
}

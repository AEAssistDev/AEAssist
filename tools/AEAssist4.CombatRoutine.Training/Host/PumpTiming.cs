using System.Diagnostics;

namespace AEAssist4.CombatRoutine.Training;

/// <summary>
/// <see cref="WorldFramePump"/> 内的分项计时（纯诊断）：把每一步拆成"世界推进"与"同帧求值"，
/// 再把求值拆成"帧采样/装宿主状态"与"调度器执行"。
///
/// <para>
/// 只在调用方把 <see cref="Enabled"/> 置真时生效（训练器的 <c>eval scenario</c> 用环境变量
/// <c>AEASSIST_PERF=1</c> 打开）。关着时每个计时点只多一次布尔判断与一个 <c>if</c>，
/// 不读时钟、不改任何读数、不影响报告——它记的是时间，不是状态。
/// </para>
/// <para>
/// 为什么放在这一层：这三段的分界线只有 <see cref="WorldFramePump"/> 自己划得准。
/// 在外面按"整段墙钟"估，会把"世界推进"和"策略求值"混成一个数，而优化它们的手段完全不同。
/// </para>
/// <para>
/// 累加器是**每线程一份**（<see cref="ThreadStaticAttribute"/>）：副本级并行后每个副本在各自线程上跑，
/// 全局累加器会被多线程互相踩（丢计数、撕裂读），而"每副本一份"正好对应调用方"每个副本跑完就把
/// 自己那份并进阶段表"的用法。串行下只有一个线程，行为与全局累加器完全相同。
/// </para>
/// </summary>
public static class PumpTiming
{
    [ThreadStatic] private static long _advanceTicks;
    [ThreadStatic] private static long _publishTicks;
    [ThreadStatic] private static long _sampleTicks;
    [ThreadStatic] private static long _schedulerTicks;
    [ThreadStatic] private static long _frameTicks;
    [ThreadStatic] private static long _evaluations;

    /// <summary>是否计时。默认关。全局开关：打开后每个线程各自累计自己那份。</summary>
    public static bool Enabled { get; set; }

    /// <summary>当前线程累计的"世界推进"计时器刻度。</summary>
    public static long AdvanceTicks => _advanceTicks;

    /// <summary>当前线程累计的"一次求值"刻度（含帧采样与调度器执行）。</summary>
    public static long PublishTicks => _publishTicks;

    /// <summary>当前线程累计的"帧采样 + 装宿主状态"刻度（<see cref="PublishTicks"/> 的子集）。</summary>
    public static long SampleTicks => _sampleTicks;

    /// <summary>当前线程累计的"调度器执行"刻度（<see cref="PublishTicks"/> 的子集）。</summary>
    public static long SchedulerTicks => _schedulerTicks;

    /// <summary>当前线程累计的"逐帧回调"刻度（<see cref="PublishTicks"/> 的子集）。</summary>
    public static long FrameTicks => _frameTicks;

    /// <summary>当前线程的求值次数。</summary>
    public static long Evaluations => _evaluations;

    /// <summary>把当前线程的累计值清零（每一轮重新计时前调用）。</summary>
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

    /// <summary>累计一次求值（<paramref name="sample"/> 是帧采样段，<paramref name="scheduler"/> 是调度器段，
    /// <paramref name="frame"/> 是逐帧回调段；三者都是 <see cref="PublishTicks"/> 的子集）。</summary>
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

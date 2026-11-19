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
/// </summary>
public static class PumpTiming
{
    /// <summary>是否计时。默认关。</summary>
    public static bool Enabled { get; set; }

    /// <summary>"世界推进"累计计时器刻度。</summary>
    public static long AdvanceTicks { get; private set; }

    /// <summary>"一次求值"累计刻度（含帧采样与调度器执行）。</summary>
    public static long PublishTicks { get; private set; }

    /// <summary>"帧采样 + 装宿主状态"累计刻度（<see cref="PublishTicks"/> 的子集）。</summary>
    public static long SampleTicks { get; private set; }

    /// <summary>"调度器执行"累计刻度（<see cref="PublishTicks"/> 的子集）。</summary>
    public static long SchedulerTicks { get; private set; }

    /// <summary>"逐帧回调"累计刻度（<see cref="PublishTicks"/> 的子集）。</summary>
    public static long FrameTicks { get; private set; }

    /// <summary>求值次数。</summary>
    public static long Evaluations { get; private set; }

    /// <summary>把累计值清零（每一轮重新计时前调用）。</summary>
    public static void Reset()
    {
        AdvanceTicks = 0L;
        PublishTicks = 0L;
        SampleTicks = 0L;
        SchedulerTicks = 0L;
        FrameTicks = 0L;
        Evaluations = 0L;
    }

    /// <summary>累计一段"世界推进"。</summary>
    public static void AddAdvance(long stamp)
    {
        if (stamp != 0L)
            AdvanceTicks += Stopwatch.GetTimestamp() - stamp;
    }

    /// <summary>累计一次求值（<paramref name="sample"/> 是帧采样段，<paramref name="scheduler"/> 是调度器段，
    /// <paramref name="frame"/> 是逐帧回调段；三者都是 <see cref="PublishTicks"/> 的子集）。</summary>
    public static void AddPublish(long stamp, long sample, long scheduler, long frame)
    {
        if (stamp != 0L)
            PublishTicks += Stopwatch.GetTimestamp() - stamp;
        if (sample != 0L)
            SampleTicks += sample;
        if (scheduler != 0L)
            SchedulerTicks += scheduler;
        if (frame != 0L)
            FrameTicks += frame;
        Evaluations++;
    }
}

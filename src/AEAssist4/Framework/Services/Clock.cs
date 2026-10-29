using System.Diagnostics;
using AEAssist4.Framework.Di;

namespace AEAssist4.Framework.Services;

// IClock 的唯一实现。底层用 Stopwatch（Windows 上是 QPC）：无锁、亚微秒分辨率、
// 不受系统睡眠之外的墙上时钟调整影响；`Environment.TickCount64` 只有 15.6ms 粒度，做 ms 级
// 定时器时会让"等 1ms"实际等到一个帧边界。
//
// 单例、无状态、线程安全：TimerManager 在框架线程上调，RenderProcess 的监控可能来自别的线程，
// Stopwatch 的读取本身是安全的。
//
// **本类是全仓唯一允许直接取时间的地方**（AEAS0008 按类型白名单放行它）。
[Service(typeof(IClock))]
internal sealed class Clock : IClock
{
    private readonly Stopwatch _stopwatch = Stopwatch.StartNew();

    public long ElapsedMs => _stopwatch.ElapsedMilliseconds;

    public long ElapsedMicroseconds => MicrosecondsOf(_stopwatch.ElapsedTicks, Stopwatch.Frequency);

    // ticks -> 微秒，**必须**先除后取余，不能写成 `ticks * 1_000_000 / frequency`。
    //
    // 朴素式在 uptime 约 10.68 天（10MHz QPC）时越过 long 上限：乘积从 +9.22e18 翻成 -9.22e18，
    // 再经过约 10.67 天（乘积回到 2^64）才回到 0。这段区间读数是负数，但**仍然单调**，
    // 所以不会出现"永久算错"；真正被破坏的只有"一条 PlanDeadline 的构造与判定恰好跨过那次翻转"。
    // 但那已经足够让一次搜索拿到一个荒谬的剩余预算，而错的是**算术**、不是策略——
    // 这种错没有任何读数能暴露它，只能不给它机会。
    //
    // 先除后取余的代价是丢掉 sub-tick 的余数精度（整除截断两次），在 QPC 频率下是 1e-7 量级，
    // 相对于"一帧几毫秒的预算"完全无关。
    internal static long MicrosecondsOf(long ticks, long frequency)
    {
        if (frequency <= 0) return 0;
        return (ticks / frequency) * 1_000_000L + (ticks % frequency) * 1_000_000L / frequency;
    }
}

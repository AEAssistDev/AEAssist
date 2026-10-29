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
    // 再经过约 10.67 天（乘积回到 2^64）才回到 0。翻过去的那一刻读数**不再单调**：过界的下一
    // tick 就让它从 +9.22e18 掉到 -9.22e18（10MHz 下是一次约 1.8e12 微秒的倒退），之后才逐 tick
    // 回升到 0。
    //
    // 后果不是"只破坏跨过翻转的那一次判定"，而是**整段负区间**：`PlanDeadline.RemainingMicroseconds`
    // 算的是"截止 - 现在"，于是一条在翻转**之前**构造的预算，在整个约 10.67 天里都会报出
    // 约 2×9.22e18 的正剩余，`IsExpired` 恒为假 —— 正是这次改动要消灭的那个病。
    // （在负区间**之内**构造的预算不受影响：那一段自身仍单调递增，差值正常。）
    //
    // 错的是**算术**、不是策略，所以没有任何读数能暴露它，只能不给它机会。
    //
    // 先除后取余的代价是丢两次整除的余数：绝对值上界 < 1 微秒（`(ticks % frequency) * 1_000_000
    // / frequency` 的小数部分），相对"一帧几毫秒的预算"完全无关。
    internal static long MicrosecondsOf(long ticks, long frequency)
    {
        if (frequency <= 0) return 0;
        return (ticks / frequency) * 1_000_000L + (ticks % frequency) * 1_000_000L / frequency;
    }
}

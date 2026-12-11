using System.Diagnostics;
using AEAssist4.Framework.Di;

namespace AEAssist4.Framework.Services;

// IClock 与 IComputeClock 的唯一实现（AEAS0008 白名单），基于单调 Stopwatch。
// 两个接口共享同一 Stopwatch 以保证同源：IClock 在模拟环境会被替换为虚拟时钟，而 IComputeClock 始终使用真实单调时间供搜索预算使用。
// 在 ServiceRegistrar.AddCore 中显式将同一单例映射到两个接口。
[Service]
public sealed class Clock : IClock, IComputeClock
{
    private readonly Stopwatch _stopwatch = Stopwatch.StartNew();

    public long ElapsedMs => _stopwatch.ElapsedMilliseconds;

    public long ElapsedMicroseconds => MicrosecondsOf(_stopwatch.ElapsedTicks, Stopwatch.Frequency);

    // ticks -> 微秒：必须先整除再取余累加，不能写成朴素式 `ticks * 1_000_000 / frequency`，
    // 后者乘积会在约 10.6 天（10MHz 下）溢出 long.MaxValue 导致负数与差值失真。
    public static long MicrosecondsOf(long ticks, long frequency)
    {
        if (frequency <= 0) return 0;
        return (ticks / frequency) * 1_000_000L + (ticks % frequency) * 1_000_000L / frequency;
    }
}

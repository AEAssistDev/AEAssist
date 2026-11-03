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
//
// **它同时以两个服务身份活着，而这两个身份的可替换性不同**：
//   · `IClock` 是**环境时基**，模拟器会把它整体换成只随 `world.Advance()` 前进的虚拟时钟
//     （`SimulatorEnvironment.Face` 里 `IClock` 那一行）——对帧时间轴那是对的；
//   · `IComputeClock` 是**计算预算**，任何环境都不替换。
// 两个问题必须由两个服务回答，不能挤进一个：一次 `PlanDeadlineSearch.Run` 内部，
// 虚拟时钟读数恒为常量 ⇒ `PlanDeadline.IsExpired` 恒假 ⇒ `Deadline` 这一档结构上不可达，
// 搜索会把前沿吃穿才回来，而读数表现为 `stop=Exhausted`，与"问题很小、一帧就搜完"完全同形。
//
// 两个身份从**同一个** `Stopwatch` 出来：它们问的是不同的问题（"现在几点"与"还能算多久"），
// 但答案必须同源，否则一次搜索的预算会在两个时基之间来回换算。
//
// 注册见 `ServiceRegistrar.AddCore`：这里只标无参 `[Service]`（生成 `AddSingleton<Clock>()`），
// 两个接口映射在组合根里显式写出——因为 `[Service(typeof(X))]` 只表达**一个**服务类型。
[Service]
internal sealed class Clock : IClock, IComputeClock
{
    private readonly Stopwatch _stopwatch = Stopwatch.StartNew();

    public long ElapsedMs => _stopwatch.ElapsedMilliseconds;

    public long ElapsedMicroseconds => MicrosecondsOf(_stopwatch.ElapsedTicks, Stopwatch.Frequency);

    // ticks -> 微秒：必须先整除再取余累加，不能写成朴素式 `ticks * 1_000_000 / frequency`，
    // 后者乘积会在约 10.6 天（10MHz 下）溢出 long.MaxValue 导致负数与差值失真。
    internal static long MicrosecondsOf(long ticks, long frequency)
    {
        if (frequency <= 0) return 0;
        return (ticks / frequency) * 1_000_000L + (ticks % frequency) * 1_000_000L / frequency;
    }
}

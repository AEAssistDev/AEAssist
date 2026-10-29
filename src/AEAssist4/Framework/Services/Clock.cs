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
    // 朴素式每 2^64 / 1_000_000 个 tick 重复一次，在 10MHz（本机 `Stopwatch.Frequency`）下
    // 这个周期是 18 446 744 073 709 tick ≈ 21.35 天。第一次越界在 tick 9 223 372 036 854（≈10.675 天），
    // 那一刻乘积越过 long.MaxValue，读数从 +922 337 203 685 直接掉到 -922 337 203 685
    // （一次约 1.844674407370e12 微秒的倒退），随后逐 tick 回升到 0，再在 21.35 天那一格跳回 +
    // ——**这是锯齿，不是"变成负数之后慢慢恢复"**。过了第一个周期也不会自己好，每 21.35 天复发，
    // 直到进程重启。
    //
    // 实际后果分两种，别混：
    //   · 一次判定里 deadline 与 now 落在锯齿的**同一段**：斜率仍然是 1，`截止 - 现在` 是对的，
    //     只是两边都偏了一个常数，相减抵消。
    //   · 落在**翻转两边**：差值被夸大。实测一条在 10.6 天构造、预算 5000 微秒的 deadline，
    //     在 10.7 天读到 `remaining = 1 836 034 407 870` 微秒 ≈ 21.25 天，`IsExpired` 恒为假
    //     ——正是这次改动要消灭的那个病。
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

using AEAssist4.Config;
using AEAssist4.Framework.Di;
using AEAssist4.Framework.Lifecycle;
using AEAssist4.Framework.Log;

namespace AEAssist4.Framework.Services;

// 延时任务管理器：基于最小堆的定时器，按框架更新驱动。
//
// **整条路径单线程，只跑在框架线程上**：`Wait` 在框架线程调，到期在框架线程的
// `OnFrameworkUpdate` 里判，续体就在到期那一帧内、于框架线程上同步跑完。所以这里没有锁，
// 也不该有——"求值 IsCompleted"与"登记续体"在同一线程上插不进别的代码，竞争没有发生的地方。
//
// 跨线程调用是**误用**，不是可以宽容的场景：`Wait` 与续体登记各有一道框架线程检查，违反了
// 当场抛（见 `TimerDelayAwaiter.Register` 的注释）。不检查的后果不是崩，是静默丢定时器——
// 这个 `PriorityQueue` 不是线程安全的，并发 Enqueue/Dequeue 会丢条目或损坏堆。
//
// 代价是续体在本帧内联执行：写长了会拖住本帧后续阶段（CombatRoutine 优先级 5、ModuleUpdate 6）。
// 所以等待方在续体里只做该做的那点事，别顺手塞耗时逻辑。
//
// 老仓（`AEAssist/Core/Coroutine.cs`）是同一个模型——`WaitAsync` + `Dictionary` + 每帧 `Update`，
// 全文零同步原语，51 个调用点。这里换成最小堆只是把到期判定从 O(n) 降到 O(log n)，模型没变。
[Service]
public class TimerManager : IDisposable, IFrameworkUpdate
{
    int IFrameworkUpdate.Priority => UpdatePriorities.Timer;
    private readonly PriorityQueue<TimerEntry, long> _heap = new();
    private readonly FrameworkDispatcher _dispatcher;
    private readonly IClock _clock;
    private long _nextDeadline = long.MaxValue;
    private bool _disposed;

    public TimerManager(IClock clock, FrameworkDispatcher dispatcher)
    {
        _clock = clock;
        _dispatcher = dispatcher;
    }

    // 释放时不再检查框架线程：`App.Shutdown` 先摘掉 `IFramework.Update` 订阅（`App.cs:109`）
    // 再释放容器（`App.cs:118`），走到这里时到期路径已经不会被驱动了——这里是单线程模型里
    // 唯一一个"不在框架线程上也无所谓"的入口，而那个无所谓由调用顺序保证。
    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        while (_heap.TryDequeue(out var entry, out _))
            entry.Cancel();
    }

    public TimerDelay Wait(int milliseconds)
    {
        _dispatcher.EnsureFrameworkThread();
        if (_disposed)
            return new TimerDelay(TimerEntry.Cancelled, _dispatcher);
        if (milliseconds <= 0)
            return new TimerDelay(TimerEntry.Completed, _dispatcher);

        var entry = new TimerEntry(_clock.ElapsedMs + milliseconds);
        _heap.Enqueue(entry, entry.Deadline);
        if (entry.Deadline < _nextDeadline)
            _nextDeadline = entry.Deadline;
        return new TimerDelay(entry, _dispatcher);
    }

    public void OnFrameworkUpdate()
    {
        var now = _clock.ElapsedMs;
        if (now < _nextDeadline) return;

        while (_heap.TryPeek(out var entry, out var deadline) && deadline <= now)
        {
            _heap.Dequeue();
            // 续体在这里同步执行（就在框架线程、就在本帧）。异常兜住：等待方的续体出问题
            // 不能带走定时器堆的推进，否则后面积压的定时器会一起卡住。
            try
            {
                entry.Complete();
            }
            catch (Exception ex)
            {
                CoreLogger.Error($"TimerManager continuation threw: {ex}");
            }
        }

        _nextDeadline = _heap.TryPeek(out _, out var nextDeadline) ? nextDeadline : long.MaxValue;
    }
}

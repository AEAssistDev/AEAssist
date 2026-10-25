using System.Runtime.CompilerServices;

namespace AEAssist4.Framework.Services;

// 一次定时等待的握手对象：await 它时，续体被交给**定时器堆**，由框架线程的到期路径同步调用。
//
// 和 FrameworkThreadHandoff 是同一个道理：不用 TaskCompletionSource，因为"TCS 会在完成线程上
// 内联跑续体"只是默认、不是保证。定时器唯一的存在理由就是"过一会儿回到框架线程"，把这条
// 承诺建在一个默认行为上，等于把唯一的用途交给运气。
//
// 和不走 TCS 的那个版本一样，这里也不经过 Task：`GetAwaiter()` 返回的 awaiter 把状态机的
// MoveNext 直接登记到条目上，`TimerManager.OnFrameworkUpdate` 在到期那一帧同步调用它。
//
// **没有锁，因为整条路径是单线程的**：`Wait` 在框架线程调，登记发生在 await 的那个线程上
// （受 `Register` 里的检查约束，也是框架线程），完成同样在框架线程。同一线程上，状态机
// "求值 IsCompleted" 与"调 UnsafeOnCompleted"之间插不进任何别的代码，所以那个曾经需要锁
// 保护的窗口不存在——不是"少一把锁"，是这类竞争在构造上就没有发生的地方。
public readonly struct TimerDelay
{
    private readonly TimerEntry? _entry;
    private readonly FrameworkDispatcher? _dispatcher;

    internal TimerDelay(TimerEntry? entry, FrameworkDispatcher? dispatcher)
    {
        _entry = entry;
        _dispatcher = dispatcher;
    }

    public TimerDelayAwaiter GetAwaiter() => new(_entry, _dispatcher);
}

// awaiter：已到期/已取消就同步完成；否则把续体登记进条目。
public readonly struct TimerDelayAwaiter : ICriticalNotifyCompletion
{
    private readonly TimerEntry? _entry;
    private readonly FrameworkDispatcher? _dispatcher;

    internal TimerDelayAwaiter(TimerEntry? entry, FrameworkDispatcher? dispatcher)
    {
        _entry = entry;
        _dispatcher = dispatcher;
    }

    public bool IsCompleted => _entry is null || _entry.IsCompleted;

    // 取消（TimerManager 被释放）要按 await 的常规语义抛出，等待方才能发现这次等待没成功。
    public void GetResult() => _entry?.ThrowIfCancelled();

    public void OnCompleted(Action continuation) => Register(continuation);

    public void UnsafeOnCompleted(Action continuation) => Register(continuation);

    private void Register(Action continuation)
    {
        // _entry 与 _dispatcher 总是成对构造；default(TimerDelay) 两个都是 null，而那时的
        // IsCompleted 恒真，状态机根本不会走到登记这一步。留着这道检查是为了手工调
        // OnCompleted 的调用方，不是 await 路径。
        if (_entry is null)
            throw new InvalidOperationException("TimerDelay must come from TimerManager.Wait.");

        // 登记发生在 await 的那个线程上。定时器整条路径单线程：跨线程登记会让 `_continuation`
        // 与框架线程的到期路径互相看不见——要么续体被后来的 Complete 读到 null（等待方永远
        // 挂起，没有日志也没有异常），要么两边同时写同一个字段。两种都不报错、不崩，所以
        // 在这里当场抛，把"忘了 SwitchToFrameworkThread"变成一条带线程 id 的明确异常。
        _dispatcher!.EnsureFrameworkThread();
        _entry.SetContinuation(continuation);
    }
}

// 定时器堆里的单个条目，同时承载"等待方登记的续体"。
//
// 无锁：登记与完成都只发生在框架线程上（登记由 `TimerDelayAwaiter.Register` 的检查把关，
// 完成走 `TimerManager.OnFrameworkUpdate` 与 `Dispose`）。
internal sealed class TimerEntry
{
    // 两个共用实例：`Wait(≤0)` 立即完成，`Wait` 撞上已释放立即取消。它们不持有续体
    // （IsCompleted 恒真，状态机不会走到登记那一步）。
    internal static readonly TimerEntry Completed = new(long.MinValue, finished: true, cancelled: false);
    internal static readonly TimerEntry Cancelled = new(long.MinValue, finished: true, cancelled: true);

    private Action? _continuation;
    private bool _finished;
    private bool _cancelled;

    private TimerEntry(long deadline, bool finished, bool cancelled)
    {
        Deadline = deadline;
        _finished = finished;
        _cancelled = cancelled;
    }

    internal TimerEntry(long deadline) : this(deadline, finished: false, cancelled: false) { }

    internal long Deadline { get; }

    internal bool IsCompleted => _finished;

    internal void ThrowIfCancelled()
    {
        if (_cancelled)
            throw new TaskCanceledException("The wait was cancelled because TimerManager was disposed.");
    }

    // 等待方登记续体：框架线程，且此刻必定还没完成（`IsCompleted` 刚在同一线程上求值过 false，
    // 中间插不进到期路径）。所以这里既不需要锁，也不需要"已到期就地续下去"那个分支。
    internal void SetContinuation(Action continuation) => _continuation = continuation;

    // 到期：框架线程的到期路径调用，续体就在这里、就在本帧内同步跑完。
    internal void Complete() => Finish(cancelled: false);

    // 取消：TimerManager 释放时调用，等待方拿到 TaskCanceledException。
    internal void Cancel() => Finish(cancelled: true);

    private void Finish(bool cancelled)
    {
        if (_finished) return;
        _finished = true;
        _cancelled = cancelled;
        var continuation = _continuation;
        _continuation = null;
        continuation?.Invoke();
    }
}

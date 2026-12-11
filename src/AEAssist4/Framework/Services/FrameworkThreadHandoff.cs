using System.Runtime.CompilerServices;

namespace AEAssist4.Framework.Services;

// 切回框架线程的 awaitable：直接将状态机续体投递到 FrameworkDispatcher 队列，
// 由排空帧同步调用，确保续体一定在框架线程继续执行（不依赖 TaskCompletionSource 内联）。
public readonly struct FrameworkThreadHandoff
{
    private readonly FrameworkDispatcher _dispatcher;

    internal FrameworkThreadHandoff(FrameworkDispatcher dispatcher) => _dispatcher = dispatcher;

    public FrameworkThreadHandoffAwaiter GetAwaiter() => new(_dispatcher);
}

// awaiter：已在线程上就同步完成、零跳转；否则把续体交给 Post。
public readonly struct FrameworkThreadHandoffAwaiter : ICriticalNotifyCompletion
{
    private readonly FrameworkDispatcher? _dispatcher;

    internal FrameworkThreadHandoffAwaiter(FrameworkDispatcher? dispatcher) => _dispatcher = dispatcher;

    // 已经在线程上时直接内联完成，连队列都不碰。default(FrameworkThreadHandoff) 也走这条
    // （结构体总有默认值），当作“没什么要交接的”而不是崩在没人用的路径上。
    public bool IsCompleted => _dispatcher is null || _dispatcher.IsFrameworkThread;

    public void GetResult() { }

    public void OnCompleted(Action continuation) => HandOff(continuation);

    public void UnsafeOnCompleted(Action continuation) => HandOff(continuation);

    // “交接”本身：续体进了队列才轮到框架线程，而排空线程是同步调用它的。
    private void HandOff(Action continuation)
    {
        if (_dispatcher is null)
            throw new InvalidOperationException("FrameworkThreadHandoff must come from FrameworkDispatcher.SwitchToFrameworkThread().");
        _dispatcher.Post(continuation);
    }
}

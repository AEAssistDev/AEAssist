using System.Runtime.CompilerServices;

namespace AEAssist4.Framework.Services;

// 一次“切回框架线程”的握手：await 它时，续体被**直接交给**框架线程，而不是扔给 Task 的续体调度。
//
// 为什么不用 TaskCompletionSource：TCS 默认在完成线程上内联跑续体，但那只是默认、不是保证——
// 续体可能被丢回线程池（调度器的决定、栈深保护都算）。于是 `await SwitchToFrameworkThread()`
// 之后的代码偶尔跑在**线程池线程**上：不报错、不崩，只是静默违背这个 API 唯一的承诺。
// 实测旧实现的测试 25 次里失败 2 次（`FrameworkThreadingTests.SwitchToFrameworkThreadMarshalsFromAnotherThread`
// 的 Expected: 7, Actual: 8），失败现场只有线程 id 变了，其余一切照旧。
//
// 自定义 awaiter 把承诺变成机制：`OnCompleted` 收到的续体就是状态机的 MoveNext，我们直接
// 塞进投递队列；框架线程排空时**同步调用**它（`FrameworkDispatcher.OnFrameworkUpdate` 里
// 就是裸的 `action()`），续体于是在框架线程上、在到期那一帧内继续。这里不经过 Task，
// 也就没有“续体跑在哪”这件事需要祈祷。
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

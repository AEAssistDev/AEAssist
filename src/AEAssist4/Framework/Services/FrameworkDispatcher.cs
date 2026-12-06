using System.Collections.Concurrent;
using AEAssist4.Config;
using AEAssist4.Framework.Di;
using AEAssist4.Framework.Lifecycle;
using AEAssist4.Framework.Log;

using System.Diagnostics.CodeAnalysis;
namespace AEAssist4.Framework.Services;

// 框架线程调度器：把工作投递到框架线程，并在每帧排空。
//
// 这里刻意**不是** SynchronizationContext，也刻意**不安装**成当前线程的上下文：
// 那样所有裸 await 的续体都会被捕获回这个队列，而队列只在每帧由 App.OnFrameworkUpdate 排空——
// 一旦框架线程上有同步等待（ACR 热重载的 GetAwaiter().GetResult() 就是），排空线程正卡在等待里，
// 死锁。所以只有最朴素的形态：想回框架线程就显式调 Post 或 SwitchToFrameworkThread，
// await 一律不捕获（CA2007 强制）。
[Service]
[SuppressMessage("AEAssist4", "AEAS0011",
    Justification = "Post enqueues from any thread into one queue; the framework thread drains it each frame.")]
public sealed class FrameworkDispatcher : IFrameworkUpdate
{
    int IFrameworkUpdate.Priority => UpdatePriorities.SyncContextDrain;

    private readonly ConcurrentQueue<Action> _pending = new();

    // 用 -1 而不是 0：0 是个不存在的托管线程 id，若误用会导致“所有线程都不是框架线程”
    // 这种安静的错误。未标记就直接拒绝调度，把配置遗漏暴露成明确的异常。
    private int _frameworkThreadId = -1;

    public bool IsFrameworkThread => Environment.CurrentManagedThreadId == Volatile.Read(ref _frameworkThreadId);

    // 由 App.Initialize 在框架线程上显式标记。不在构造函数里隐式捕获——实例第一次
    // 被解析的线程未必就是框架线程，那样记下的 id 会是错的。
    public void MarkFrameworkThread() => Volatile.Write(ref _frameworkThreadId, Environment.CurrentManagedThreadId);

    // 永远入队，永不内联：调用方已在线程上与否由调用方判断（IsFrameworkThread），
    // 否则“投递到框架线程”会在最需要它的场景下悄悄跑在当前线程。
    public void Post(Action action)
    {
        EnsureMarked();
        _pending.Enqueue(action);
    }

    // 未标记就同步抛，而不是等某个 await 点上才异步失败——配置漏了要当场看见。
    private void EnsureMarked()
    {
        if (Volatile.Read(ref _frameworkThreadId) < 0)
            throw new InvalidOperationException("FrameworkDispatcher.MarkFrameworkThread() has not been called; cannot post to the framework thread.");
    }

    public void EnsureFrameworkThread()
    {
        if (!IsFrameworkThread)
            throw new InvalidOperationException($"Must be called on the framework thread (current thread {Environment.CurrentManagedThreadId}).");
    }

    // await 形式的“切回框架线程”。交接走 FrameworkThreadHandoff 的自定义 awaiter：
    // 续体直接进队列，由排空线程同步调用，所以**保证**在框架线程上继续，不依赖
    // “Task 续体会被内联”这个只是默认、不是保证的行为。
    public FrameworkThreadHandoff SwitchToFrameworkThread()
    {
        EnsureMarked();
        return new FrameworkThreadHandoff(this);
    }

    // 单帧排空上限：防止回调内重入 Post 或突发洪峰在同一帧无限循环卡死游戏线程。
    private const int MaxCallbacksPerFrame = 128;

    public void OnFrameworkUpdate()
    {
        if (_pending.IsEmpty)
            return;

        // 按进入本帧时的队列快照数量与固定上限取较小值截断排空；回调内新投递的工作留待下一帧。
        var remaining = Math.Min(Math.Max(_pending.Count, 1), MaxCallbacksPerFrame);
        while (remaining-- > 0 && _pending.TryDequeue(out var action))
        {
            // 单个回调抛异常不能带走本帧其余工作：它会冒泡出 App.OnFrameworkUpdate，
            // 导致同帧所有后续 IFrameworkUpdate 被跳过，而且掉队的项永久留在队列里。
            try
            {
                action();
            }
            catch (Exception ex)
            {
                CoreLogger.Error($"FrameworkDispatcher posted callback threw: {ex}");
            }
        }
    }
}

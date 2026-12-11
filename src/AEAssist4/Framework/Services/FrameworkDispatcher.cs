using System.Collections.Concurrent;
using AEAssist4.Config;
using AEAssist4.Framework.Di;
using AEAssist4.Framework.Lifecycle;
using AEAssist4.Framework.Log;

using System.Diagnostics.CodeAnalysis;
namespace AEAssist4.Framework.Services;

// 框架线程调度器：将工作投递到框架线程并在每帧排空。
// 刻意不安装 SynchronizationContext，避免裸 await 续体被捕获进每帧排空队列而在同步等待时死锁；
// 需切回框架线程时显式调用 Post 或 SwitchToFrameworkThread。
[Service]
[SuppressMessage("AEAssist4", "AEAS0011",
    Justification = "Post enqueues from any thread into one queue; the framework thread drains it each frame.")]
public sealed class FrameworkDispatcher : IFrameworkUpdate
{
    int IFrameworkUpdate.Priority => UpdatePriorities.SyncContextDrain;

    private readonly ConcurrentQueue<Action> _pending = new();

    // 用 -1 表示未标记（避免 0 与某些托管 id 判断混淆），未标记时直接抛异常暴露配置遗漏。
    private int _frameworkThreadId = -1;

    public bool IsFrameworkThread => Environment.CurrentManagedThreadId == Volatile.Read(ref _frameworkThreadId);

    // 由 App.Initialize 在框架线程显式标记（构造时所在线程未必是框架线程）。
    public void MarkFrameworkThread() => Volatile.Write(ref _frameworkThreadId, Environment.CurrentManagedThreadId);

    // 始终入队而不内联，保证调用语义一致。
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

    // await 切回框架线程：走 FrameworkThreadHandoff 将续体直接入队并在排空帧同步执行。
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

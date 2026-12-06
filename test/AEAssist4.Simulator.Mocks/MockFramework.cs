using System.Collections.Concurrent;
using AEAssist4.Framework.Services;
using Dalamud.Plugin.Services;
using Dalamud.Utility;

namespace AEAssist4.Simulator.DalamudMock;

// IFramework 的模拟实现。
//
// RunOnFrameworkThread / IsInFrameworkUpdateThread 不能内联成"直接在调用线程上执行、恒定返回 true"：
// 那样“依赖下载在后台线程完成，DX/WndProc 必须回到框架线程执行”这类真实调用
// （InGameBrowserService 有 5 处）会悄悄跑在后台线程上——模拟器给出的结论就不作数了。
// 所以按 Dalamud 的语义来：已在线程上则内联，否则排进队列、由下一帧的 TriggerFrame 在框架线程上执行。
//
// 时间读数（LastUpdate / UpdateDelta）由模拟战斗世界的虚拟时钟供给，不再读 `DateTime.Now`、
// 也不再硬编码 16ms——模拟进程里因此只剩一个时基。`LastUpdate` 的起点取 Unix 纪元这个固定常量：
// 它是虚拟时间，不是"现在几点"，任何地方都不该拿它去和墙钟比。
public class MockFramework(IClock clock) : IFramework
{
    private readonly ConcurrentQueue<Action> _posted = new();
    private readonly int _frameworkThreadId = Environment.CurrentManagedThreadId;
    private long _lastUpdateMs;
    private TimeSpan _updateDelta;

    public event IFramework.OnUpdateDelegate? Update;

    // 这个实例一共被推了多少帧。它存在的唯一理由是把"一步推几次"变成可断言的：
    // `CombatRunCheck.EvaluationsPerStep` 是那条不变量的定义，这里是对它的计数。
    // 少了这个计数，"有人在窗口的每帧钩子里又补推一次"就只能靠读代码发现——计数类基线看不见它：
    // 每步 3 次求值与 2 次读数逐字相同（饱和）。窗口与无头两条路径推的是同一个实例，
    // 所以它的增量就是推演实际求值的次数。
    public int FrameCount { get; private set; }

    public bool IsInFrameworkUpdateThread => Environment.CurrentManagedThreadId == _frameworkThreadId;
    public bool IsFrameworkUnloading => false;
    public DateTime LastUpdate => DateTime.UnixEpoch.AddMilliseconds(clock.ElapsedMs);
    // 虚拟时钟没有时区概念，本地与 UTC 是同一个读数。
    public DateTime LastUpdateUTC => LastUpdate;
    // 上一帧到这一帧之间模拟时间走了多少，不是墙钟走了多少。
    public TimeSpan UpdateDelta => _updateDelta;

    public void TriggerFrame()
    {
        FrameCount++;
        var elapsedMs = clock.ElapsedMs;
        _updateDelta = TimeSpan.FromMilliseconds(Math.Max(0, elapsedMs - _lastUpdateMs));
        _lastUpdateMs = elapsedMs;

        // 先清投递队列、再发 Update：投递进来的工作在框架线程上、于本帧 Update 之前执行。
        // 回调内部都自带 try/catch（异常写回各自的 TCS），所以这里不需要额外兜。
        while (_posted.TryDequeue(out var action))
            action();
        Update?.Invoke(this);
    }

    public IDebouncer CreateDebouncer(TimeSpan delay, Action action) => new MockDebouncer(delay, action);

    public Task DelayTicks(long numTicks, CancellationToken cancellationToken) => Task.Delay(TimeSpan.FromMilliseconds(numTicks * 16), cancellationToken);

    public TaskFactory GetTaskFactory() => Task.Factory;

    public Task Run(Action action, CancellationToken cancellationToken) => Task.Run(action, cancellationToken);
    public Task<T> Run<T>(Func<T> action, CancellationToken cancellationToken) => Task.Run(action, cancellationToken);
    public Task Run(Func<Task> action, CancellationToken cancellationToken) => Task.Run(action, cancellationToken);
    public Task<T> Run<T>(Func<Task<T>> action, CancellationToken cancellationToken) => Task.Run(action, cancellationToken);

    // 已经在线程上就地跑（Dalamud 同样如此，避免无谓的排队）；否则排到下一帧。
    public Task RunOnFrameworkThread(Action action)
    {
        if (IsInFrameworkUpdateThread) { action(); return Task.CompletedTask; }

        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _posted.Enqueue(() =>
        {
            try { action(); completion.TrySetResult(); }
            catch (Exception ex) { completion.TrySetException(ex); }
        });
        return completion.Task;
    }

    public Task<T> RunOnFrameworkThread<T>(Func<T> func)
    {
        if (IsInFrameworkUpdateThread) return Task.FromResult(func());

        var completion = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        _posted.Enqueue(() =>
        {
            try { completion.TrySetResult(func()); }
            catch (Exception ex) { completion.TrySetException(ex); }
        });
        return completion.Task;
    }

    public Task RunOnFrameworkThread(Func<Task> func)
    {
        if (IsInFrameworkUpdateThread) return func();

        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _posted.Enqueue(() => _ = Complete(func, completion));
        return completion.Task;
    }

    public Task<T> RunOnFrameworkThread<T>(Func<Task<T>> func)
    {
        if (IsInFrameworkUpdateThread) return func();

        var completion = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        _posted.Enqueue(() => _ = Complete(func, completion));
        return completion.Task;
    }

    // 延迟后投递到框架线程。真实 Dalamud 按 tick 计数；模拟器只保证我们真正依赖的两点
    // ——延迟、以及在框架线程上执行——tick 精度在这里没有意义。
    public async Task RunOnTick(Action action, TimeSpan delay, int delayTicks, CancellationToken cancellationToken)
    {
        await Task.Delay(delay, cancellationToken).ConfigureAwait(false);
        await RunOnFrameworkThread(action).ConfigureAwait(false);
    }

    public async Task RunOnTick(Func<Task> func, TimeSpan delay, int delayTicks, CancellationToken cancellationToken)
    {
        await Task.Delay(delay, cancellationToken).ConfigureAwait(false);
        await RunOnFrameworkThread(func).ConfigureAwait(false);
    }

    public async Task<T> RunOnTick<T>(Func<T> func, TimeSpan delay, int delayTicks, CancellationToken cancellationToken)
    {
        await Task.Delay(delay, cancellationToken).ConfigureAwait(false);
        return await RunOnFrameworkThread(func).ConfigureAwait(false);
    }

    public async Task<T> RunOnTick<T>(Func<Task<T>> func, TimeSpan delay, int delayTicks, CancellationToken cancellationToken)
    {
        await Task.Delay(delay, cancellationToken).ConfigureAwait(false);
        return await RunOnFrameworkThread(func).ConfigureAwait(false);
    }

    private static async Task Complete(Func<Task> func, TaskCompletionSource completion)
    {
        try { await func().ConfigureAwait(false); completion.TrySetResult(); }
        catch (Exception ex) { completion.TrySetException(ex); }
    }

    private static async Task Complete<T>(Func<Task<T>> func, TaskCompletionSource<T> completion)
    {
        try { completion.TrySetResult(await func().ConfigureAwait(false)); }
        catch (Exception ex) { completion.TrySetException(ex); }
    }
}

using System.Diagnostics;
using System.Reflection;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Framework.Async;
using AEAssist4.Framework.Localization;
using AEAssist4.Framework.Modules;
using AEAssist4.Framework.Services;
using AEAssist4.Simulator.DalamudMock;
using Xunit;
using AEAssist4.CombatRoutine.Ui;
using AEAssist4.Framework.Windows;

namespace AEAssist4.CombatRoutine.Tests;

// 框架线程模型的门禁。
//
// 这些测试存在的理由：原来那套“靠 ambient SynchronizationContext 把续体带回框架线程”的写法，
// 一旦链上有人漏写 ConfigureAwait(false) 就会死锁——而**普通单元测试永远测不出来**，因为测试
// 不装同步上下文，续体天然落在线程池。所以那个死锁能潜伏两个多月。这里补的就是那块空白：
// 用记账上下文把“到底有没有捕获”变成可断言的事实。
public sealed class FrameworkThreadingTests
{
    [Fact]
    public async Task ContextFreeTaskDoesNotCaptureTheAmbientSynchronizationContext()
    {
        var ambient = new CountingSynchronizationContext();
        var previous = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(ambient);
        try
        {
            // 这条用例测的正是"续体落回哪个上下文"，所以它自己必须**在同一个上下文下**等完。
            await RunCaptureChecks(ambient);
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(previous);
        }
    }

    private static async Task RunCaptureChecks(CountingSynchronizationContext ambient)
    {
        // 对照组：普通 Task 不写 ConfigureAwait(false) 时确实会被捕获。
        // 先证明探针有效，否则下面那条断言即使通过也说明不了什么。
        var beforePlain = ambient.PostCount;
        await PlainDelay();
        Assert.True(ambient.PostCount > beforePlain, "the counting context failed to observe a capture, so the next assertion proves nothing");

        // 被测：ContextFreeTask 的调用方怎么写都不捕获。
        var before = ambient.PostCount;
        await DelayThroughContextFreeTask();
        Assert.Equal(before, ambient.PostCount);
    }

    [Fact]
    public void DispatcherPostBeforeMarkingTheFrameworkThreadThrows()
    {
        var dispatcher = new FrameworkDispatcher();
        Assert.Throws<InvalidOperationException>(() => dispatcher.Post(() => { }));
    }

    [Fact]
    public async Task DispatcherPostNeverRunsInlineOnTheCallingThread()
    {
        var dispatcher = new FrameworkDispatcher();
        dispatcher.MarkFrameworkThread();

        var ranOn = 0;
        await Task.Run(() => dispatcher.Post(() => ranOn = Environment.CurrentManagedThreadId), TestContext.Current.CancellationToken);

        // 跨线程 Post 就地执行是错的：那正是旧 ThreadHelper.Post 的坑，它让"投递到主线程"在
        // 最需要它的场景下跑在调用线程上。
        Assert.Equal(0, ranOn);

        // **"框架线程"必须在 `await` 之后重新指认，不能拿方法开头那个 id 当参照物。**
        // 这条测试改成 `async` 之前是一句同步的 `Task.Wait`，那时"当前线程"从头到尾是同一条；
        // 成了 async 之后，续体由 xUnit 的同步上下文排队再跑，**落在哪条线程上不由测试决定**
        // （实测落在过另一条池线程上，于是"投递真的跑在框架线程上"这条断言莫名其妙地红）。
        // 这也是一条值得记住的反面教材：async 方法里"当前线程"不是一个能跨 `await` 持有的值。
        var frameworkThread = Environment.CurrentManagedThreadId;
        dispatcher.MarkFrameworkThread();

        dispatcher.OnFrameworkUpdate();
        Assert.Equal(frameworkThread, ranOn);
    }

    [Fact]
    public void DispatcherDrainSurvivesAFailingCallback()
    {
        var dispatcher = new FrameworkDispatcher();
        dispatcher.MarkFrameworkThread();

        var ran = new List<string>();
        dispatcher.Post(() => { ran.Add("first"); throw new InvalidOperationException("boom"); });
        dispatcher.Post(() => ran.Add("second"));

        dispatcher.OnFrameworkUpdate();

        // 一个回调抛异常不能带走同批其余工作，也不能冒泡出去把本帧后续 IFrameworkUpdate 全跳过。
        Assert.Equal(["first", "second"], ran);
    }

    [Fact]
    public void SwitchToFrameworkThreadCompletesInlineWhenAlreadyOnTheFrameworkThread()
    {
        var dispatcher = new FrameworkDispatcher();
        dispatcher.MarkFrameworkThread();

        Assert.True(dispatcher.SwitchToFrameworkThread().GetAwaiter().IsCompleted);
    }

    [Fact]
    public void SwitchToFrameworkThreadThrowsBeforeMarkingTheFrameworkThread()
    {
        var dispatcher = new FrameworkDispatcher();

        // 和 Post 同口径：漏标记要当场抛，别把它推成某个 await 点上的异步失败。
        Assert.Throws<InvalidOperationException>(() => dispatcher.SwitchToFrameworkThread());
    }

    [Fact]
    public void SwitchToFrameworkThreadWaitsForTheDrainInsteadOfCompletingOnItsOwn()
    {
        var dispatcher = new FrameworkDispatcher();
        dispatcher.MarkFrameworkThread();

        var awaited = Task.Run(() => SwitchThenReportThread(dispatcher));
        Thread.Sleep(50);
        Assert.False(awaited.IsCompleted, "交接没经队列：续体在排空之前就自己跑完了");

        PumpUntil(dispatcher, () => awaited.IsCompleted);
        Assert.True(awaited.IsCompleted, "SwitchToFrameworkThread never completed while the framework thread was pumping");
    }

    [Fact]
    public async Task SwitchToFrameworkThreadMarshalsFromAnotherThread()
    {
        var dispatcher = new FrameworkDispatcher();
        dispatcher.MarkFrameworkThread();
        var frameworkThread = Environment.CurrentManagedThreadId;

        // 跑多轮而不是一轮：旧实现（TCS + “续体会被内联”的假设）大约 8% 的交接会把续体丢回
        // 线程池，单轮测试要靠运气才抓得到。20 轮的检出率约八成，耗时只有几十毫秒。
        for (var round = 0; round < 20; round++)
        {
            var awaited = Task.Run(() => SwitchThenReportThread(dispatcher));
            PumpUntil(dispatcher, () => awaited.IsCompleted);

            Assert.True(awaited.IsCompleted, $"round {round}: SwitchToFrameworkThread never completed while the framework thread was pumping");

            // `PumpUntil` 已经保证 `IsCompleted`，所以这一次 `await` 是同步完成的；
            // 用它而不是 `.Result`，是因为同步阻塞读会让这个"测线程交接"的用例本身也依赖线程池。
            var landedOn = await awaited;
            Assert.True(landedOn == frameworkThread, $"round {round}: continuation resumed on thread {landedOn}, not the framework thread {frameworkThread}");
        }
    }

    // 单线程契约：注册只能在框架线程上做。下面两条钉的是"违反了会当场抛"，
    // 而不是"能不能跑"——因为这个 `PriorityQueue` 不是线程安全的，不抛的后果是静默丢
    // 定时器或损坏堆，既没有日志也没有异常。
    [Fact]
    public void TimerManagerWaitFromAnotherThreadThrows()
    {
        var timers = NewTimers();

        var exception = RunOnAnotherThread(() => timers.Wait(100));

        Assert.IsType<InvalidOperationException>(exception);
    }

    [Fact]
    public void TimerManagerRegistrationFromAnotherThreadThrows()
    {
        var timers = NewTimers();
        // Wait 本身在框架线程上，没问题；出问题的是"续体在哪个线程上登记"。
        var delay = timers.Wait(1_000);

        // 直接走 awaiter 而不是 await 状态机：要断言的就是登记这一步。
        var exception = RunOnAnotherThread(() => delay.GetAwaiter().UnsafeOnCompleted(() => { }));

        Assert.IsType<InvalidOperationException>(exception);
    }

    [Fact]
    public void TimerManagerDeadlineIsMeasuredFromRegistration()
    {
        var clock = new FakeClock();
        var timers = NewTimers(clock);
        var frameworkThread = Environment.CurrentManagedThreadId;
        var resumedOn = 0;

        // async 方法在第一个真 await 之前是同步跑的，所以登记就落在这个测试线程上——也就是被
        // 标记成框架线程的那条线程。返回的 Task 刻意丢着不看：这条钉的是"续体在到期那次调用里
        // 跑完、且没有换线程"，不是"等待方最终完成"。
        _ = ResumeAfterDelay(timers, 150, () => resumedOn = Environment.CurrentManagedThreadId);

        // deadline 是登记那一刻的读数加 150（`TimerManager.cs:41`），差一毫秒都不能提前到期。
        clock.Advance(149);
        timers.OnFrameworkUpdate();
        Assert.Equal(0, resumedOn);

        clock.Advance(1);
        timers.OnFrameworkUpdate();

        // 到期那次排空返回时续体必须已经跑完——这是"就在到期的那一帧内"的字面意思。
        Assert.Equal(frameworkThread, resumedOn);
    }

    [Fact]
    public void TimerManagerCancelsPendingWaitsOnDispose()
    {
        var timers = NewTimers();
        string? outcome = null;

        _ = AwaitThenRecord(timers, value => outcome = value);
        Assert.Null(outcome);

        timers.Dispose();

        // 取消的续体在 Dispose 里同步跑完，所以这里既不用等也不用 sleep。
        Assert.Equal("cancelled", outcome);
    }

    [Fact]
    public void TimerManagerWaitAfterDisposeIsCancelled()
    {
        var timers = NewTimers();
        timers.Dispose();

        // 已释放时 Wait 给的是"已完成但已取消"的条目：IsCompleted 恒真，状态机直接调 GetResult。
        Assert.Throws<TaskCanceledException>(() => timers.Wait(10).GetAwaiter().GetResult());
    }

    // 测试用可控时钟：只服务 TimerManager 的截止时间比较。
    private sealed class FakeClock : IClock
    {
        private long _elapsedMs;
        public long ElapsedMs => Volatile.Read(ref _elapsedMs);

        // 与 VirtualClock 同口径：毫秒推导，1ms 粒度。
        public long ElapsedMicroseconds => Volatile.Read(ref _elapsedMs) * 1_000L;

        public void Advance(long milliseconds) => Interlocked.Add(ref _elapsedMs, milliseconds);
    }

    // 端到端那一条：ACR 重载会在框架线程上同步等待整条会话释放链
    // （RotationManager 的 GetAwaiter().GetResult()），而重载时"恰好有未落盘的设置写入"
    // 正是原死锁的触发条件。这里把那个场景原样搬进测试：一边制造在途写入，一边在一个
    // **只入队、永不排空**的上下文上阻塞等待——旧写法会在这里永久卡死。
    [Fact]
    public async Task SessionDisposeWithAnInFlightWriteCompletesUnderANeverDrainingContext()
    {
        using var directory = new TemporaryDirectory();
        var service = new RotationUiService();
        var session = service.CreateSession(
            new(new("package"), new("rotation")), PackageSessionKey.Create("threading"), directory.Path,
            Definition(), new HashSet<string> { "command" });

        // 堆一批写入，确保释放那一刻写循环确实还在跑（这正是触发条件）。
        for (var index = 0; index < 200; index++)
            Assert.True(session.SetControl("enabled", SettingValue.FromBool(index % 2 == 0)));

        var blocked = Task.Run(() =>
        {
            SynchronizationContext.SetSynchronizationContext(new NeverDrainingSynchronizationContext());
            session.DisposeAsync().AsTask().GetAwaiter().GetResult();
        }, TestContext.Current.CancellationToken);

        // `WaitAsync` 超时会抛 `TimeoutException` 而不是返回 false，所以判据写成 catch——
        // 语义与原来的 `blocked.Wait(15s) == false` 一致：**卡住就是失败**。
        try
        {
            await blocked.WaitAsync(TimeSpan.FromSeconds(15), TestContext.Current.CancellationToken);
        }
        catch (TimeoutException)
        {
            Assert.Fail("session dispose deadlocked: a continuation waited for a synchronization context that is never drained");
        }
    }

    // ---- 辅助 ----

    private static RotationUi Definition() =>
        new(
            [new("enabled", "demo.enabled", UiControlKind.Toggle, SettingValue.FromBool(true))],
            [new("mode", "demo.mode", UiControlKind.Select, SettingValue.FromOptionKey("a"), [new("a", "demo.a")])],
            [new("command", "demo.command", new(65, Control: true), new(BindingKind.Command, "command"), Priority: 5)]);

    private static async Task PlainDelay() => await Task.Delay(1).ConfigureAwait(false);

    private static async ContextFreeTask DelayThroughContextFreeTask() => await Task.Delay(1).ConfigureAwait(false);

    private static async Task<int> SwitchThenReportThread(FrameworkDispatcher dispatcher)
    {
        await Task.Yield();
        await dispatcher.SwitchToFrameworkThread();
        return Environment.CurrentManagedThreadId;
    }

    // 单线程定时器：注册与到期都必须在这条被标记成"框架线程"的线程上。测试直接在测试线程上
    // 标记，整条路径于是就是单线程的——那也正是它不需要锁的原因。
    private static TimerManager NewTimers(IClock? clock = null)
    {
        var dispatcher = new FrameworkDispatcher();
        dispatcher.MarkFrameworkThread();
        return new TimerManager(clock ?? new FakeClock(), dispatcher);
    }

    // 在一条**明确不是**框架线程的线程上跑一段代码，把可能抛出的异常带回来。
    //
    // 刻意不用 `Task.Run`：它的工作项由线程池调度，而线程池有权把工作项派回调用方所在的池
    // 线程（`Task.Run` 以 preferLocal 入队，xUnit 的测试线程本身就是池线程）。实测这么写过
    // 一次，工作项跑在了被标记成框架线程的那条线程上，断言因此变成假阴性——测"另一条线程"
    // 的用例不能把"另一条线程"这件事交给调度器决定。
    private static Exception? RunOnAnotherThread(Action action)
    {
        Exception? captured = null;
        var thread = new Thread(() =>
        {
            captured = Record.Exception(action);
        });

        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(5)), "辅助线程没有在 5 秒内结束");
        return captured;
    }

    // 在框架线程上登记一次定时等待，到期时回调。async 方法在第一个真 await 之前同步跑，
    // 所以调用它的那一刻登记就发生了。
    private static async Task ResumeAfterDelay(TimerManager timers, int milliseconds, Action onResumed)
    {
        await timers.Wait(milliseconds);
        onResumed();
    }

    private static async Task AwaitThenRecord(TimerManager timers, Action<string> record)
    {
        try
        {
            await timers.Wait(1_000);
            record("completed");
        }
        catch (TaskCanceledException)
        {
            record("cancelled");
        }
    }

    private static void PumpUntil(FrameworkDispatcher dispatcher, Func<bool> done) => PumpUntil(done, dispatcher.OnFrameworkUpdate);

    private static void PumpUntil(Func<bool> done, Action pump)
    {
        var spin = Stopwatch.StartNew();
        while (!done() && spin.ElapsedMilliseconds < 5_000)
        {
            pump();
            Thread.Sleep(1);
        }
    }

    // 模拟旧框架线程：Post 只入队，谁都不排空它。任何捕获到这个上下文的续体都会永远等下去。
    private sealed class NeverDrainingSynchronizationContext : SynchronizationContext
    {
        public override void Post(SendOrPostCallback d, object? state) { }
    }

    // 记账用上下文：只做一件事——数 Post 被调用了几次，然后就地执行以免测试挂住。
    private sealed class CountingSynchronizationContext : SynchronizationContext
    {
        private int _posts;

        public int PostCount => Volatile.Read(ref _posts);

        public override void Post(SendOrPostCallback d, object? state)
        {
            Interlocked.Increment(ref _posts);
            d(state);
        }
    }
}

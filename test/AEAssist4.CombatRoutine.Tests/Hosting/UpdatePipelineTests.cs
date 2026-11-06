using AEAssist4.Framework.Di;
using AEAssist4.Framework.Lifecycle;
using AEAssist4.Simulation;
using AEAssist4.Simulator.DalamudMock;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

// Update 管线：App 按接口收集每帧服务，注册处必须跟上。
public sealed class UpdatePipelineTests
{
    // App 靠 GetServices<IFrameworkUpdate>() 收集每帧服务。注册由 ServiceRegistrationGenerator
    // 对每个实现了 IFrameworkUpdate 的 [Service] 类自动补上——所以这里断言的是"生成器的覆盖是完整的"：
    // 任何新增的每帧服务只要标了 [Service]，就应当出现在管线里。
    //
    // 这条最容易断：7 个实现里只有 2 个注册成了 IFrameworkUpdate 时，另外 5 个的 OnFrameworkUpdate
    // 从不执行。漏掉的类不报错——FrameworkDispatcher 的投递队列因此永不排空，从非框架线程
    // await SwitchToFrameworkThread() 会一直等下去。分析器 AEAS0006 挡不住这个：
    // 它查的是"有没有标 [Service]"，不是"注册成了哪个接口"。
    //
    // 这里必须真解析容器、拿实例的类型来比对。不能看 ServiceDescriptor.ImplementationType——
    // 为了不构造出第二个实例，注册一律走"工厂解析已注册单例"的形式，而带工厂的重载不记录实现类型，
    // 读出来恒为 null。
    [Fact]
    public void EveryFrameworkUpdateImplementationIsRegisteredAsFrameworkUpdate()
    {
        var services = new ServiceCollection();
        services.AddSingleton<IDalamudHost>(new MockDalamudHost(new SimulatedCombatWorld()));
        ServiceRegistrar.Register(services);

        using var provider = services.BuildServiceProvider();
        var registered = provider.GetServices<IFrameworkUpdate>().Select(update => update.GetType()).ToHashSet();

        var implementations = typeof(App).Assembly
            .GetTypes()
            .Where(type => !type.IsAbstract && !type.IsInterface && typeof(IFrameworkUpdate).IsAssignableFrom(type))
            .ToHashSet();

        Assert.NotEmpty(implementations);
        Assert.DoesNotContain(implementations, type => !registered.Contains(type));
    }

    // 每帧链的失败隔离：一个服务抛异常不许带走本帧其余服务。
    //
    // 抽出来的 `App.RunUpdates` 就是为了这条能被断言——`App` 是静态门面，为测试把它 Initialize 起来
    // 会订阅 `IFramework.Update`、装 `CoreLogger`，而 xUnit 并行跑测试类，那种测试会互相污染。
    [Fact]
    public void AFailingFrameworkUpdateDoesNotSkipTheRest()
    {
        var calls = new List<string>();
        var updates = new IFrameworkUpdate[]
        {
            new RecordingUpdate("first", priority: 1, calls),
            new RecordingUpdate("boom", priority: 3, calls, throws: true),
            new RecordingUpdate("last", priority: 5, calls)
        };
        var failures = new List<(IFrameworkUpdate Update, Exception Error)>();

        App.RunUpdates(updates, (update, error) => failures.Add((update, error)));

        // 抛异常的那个之后的那一个照跑，顺序也不变。
        Assert.Equal(["first", "boom", "last"], calls);
        // 失败带得出是哪个服务、失败内容是什么——否则隔离就成了静默吞掉。
        var failure = Assert.Single(failures);
        Assert.Same(updates[1], failure.Update);
        Assert.IsType<InvalidOperationException>(failure.Error);
    }

    // 环境声明排除：只剔除被声明的那个，其余照旧，顺序不受影响。
    [Fact]
    public void SuppressedUpdatesAreExcludedAndNothingElseIs()
    {
        var kept = new KeptUpdate([]);
        var dropped = new DroppedUpdate([]);
        var later = new LaterUpdate([]);
        IFrameworkUpdate[] updates = [kept, dropped, later];

        var collected = App.CollectUpdates(updates, [new Suppression(typeof(DroppedUpdate), "unit test")]);

        Assert.Equal<IFrameworkUpdate[]>([dropped, kept, later], App.CollectUpdates(updates, []));
        Assert.Equal<IFrameworkUpdate[]>([kept, later], collected);
    }

    private sealed record Suppression(Type ServiceType, string Why) : IFrameworkUpdateSuppression;

    // 记下"这一帧我被调到了"，可选地在记完之后抛。
    private class RecordingUpdate(string name, int priority, List<string> calls, bool throws = false)
        : IFrameworkUpdate
    {
        public int Priority => priority;

        public void OnFrameworkUpdate()
        {
            calls.Add(name);
            if (throws) throw new InvalidOperationException($"{name} failed");
        }
    }

    // 排除按**类型**匹配，所以这三个必须各自是不同的类型——共用一个类会把三个一起排除掉。
    private sealed class KeptUpdate(List<string> calls) : RecordingUpdate("kept", 5, calls);
    private sealed class DroppedUpdate(List<string> calls) : RecordingUpdate("dropped", 3, calls);
    private sealed class LaterUpdate(List<string> calls) : RecordingUpdate("later", 7, calls);
}

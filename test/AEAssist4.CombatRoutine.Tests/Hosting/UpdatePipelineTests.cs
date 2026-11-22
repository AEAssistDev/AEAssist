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

    // 排除按类型匹配，所以这三个必须各自是不同的类型——共用一个类会把三个一起排除掉。
    private sealed class KeptUpdate(List<string> calls) : RecordingUpdate("kept", 5, calls);
    private sealed class DroppedUpdate(List<string> calls) : RecordingUpdate("dropped", 3, calls);
    private sealed class LaterUpdate(List<string> calls) : RecordingUpdate("later", 7, calls);
}
